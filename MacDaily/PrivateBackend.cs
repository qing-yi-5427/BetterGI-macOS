#nullable enable
using System.Net.Sockets;
using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Mac.Platform;
using Vanara.PInvoke;

internal static partial class Lab
{
    // 沿用 MacGameWindow 的窗口状态读取，不能执行前置窗口操作。
    sealed class LocalWindow(MacGameWindow real) : IGameWindow
    {
        public nint Handle => real.Handle;
        public int ProcessId => real.ProcessId;
        public GameViewport Viewport => DailyCapture.Viewport;
        public bool IsAlive => real.IsAlive;
        public bool IsForeground => real.IsForeground;
        public bool IsMinimized => real.IsMinimized;
        public bool RequiresForeground => false;
        public void Activate() => Guard();
        public event EventHandler? ViewportChanged
        {
            add => real.ViewportChanged += value;
            remove => real.ViewportChanged -= value;
        }
        public void Dispose() => real.Dispose();
    }

    // 仅接受父进程传下来的匿名套接字。无桌面事件、全局鼠标坐标或网络监听。
    sealed class LocalInput : InputChannelBase, IInputBackend
    {
        readonly NetworkStream stream;
        readonly BinaryReader reader;
        readonly BinaryWriter writer;
        readonly object gate = new();
        bool closed;
        public IInputChannel Foreground => this;
        public IInputChannel Background => this;
        public InputBackendKind Kind => InputBackendKind.Win32;

        /// <summary>接管父进程为当前阶段传入的本地连接。</summary>
        public LocalInput(int fd)
        {
            if (fd < 3) throw new ArgumentOutOfRangeException(nameof(fd));
            var socket = new Socket(new SafeSocketHandle((nint)fd, ownsHandle:true));
            if (socket.AddressFamily != AddressFamily.Unix) throw new IOException("需要本地通信通道");
            stream = new NetworkStream(socket, ownsSocket:true) { ReadTimeout = 160000, WriteTimeout = 2500 };
            reader = new BinaryReader(stream);
            writer = new BinaryWriter(stream);
        }

        /// <summary>按顺序发送一条请求，必须收到状态回执才继续。</summary>
        public (int flags, int x, int y) Send(int op, int a=0, int b=0)
        {
            lock (gate)
            {
                if (closed) throw new ObjectDisposedException("LocalInput");
                writer.Write(op);
                writer.Write(a);
                writer.Write(b);
                writer.Flush();
                var rc = reader.ReadInt32();
                if (rc != 0) throw new IOException("后台会话已拒绝此指令");
                return (reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32());
            }
        }

        // 同一游戏全程复用一个 ScreenCaptureKit 流，按需向本地启动器索取最新图像。
        readonly byte[] pixels = new byte[1920*1080*3];
        public OpenCvSharp.Mat Frame()
        {
            lock (gate)
            {
                Send(10);
                stream.ReadExactly(pixels);
                var image = new OpenCvSharp.Mat(1080,1920,OpenCvSharp.MatType.CV_8UC3);
                System.Runtime.InteropServices.Marshal.Copy(pixels,0,image.Data,pixels.Length);
                return image;
            }
        }

        /// <summary>把助手虚拟键值映射到插件约定的游戏键值。</summary>
        static int Key(User32.VK key) => (int)key switch {
            >= 65 and <= 90 => (int)key + 32,
            >= 48 and <= 57 or 8 or 9 or 13 or 27 or 32 => (int)key,
            >= 112 and <= 123 => (int)key + 170,
            16 or 160 => 304, 161 => 303, 17 or 162 => 306, 163 => 305,
            18 or 164 => 308, 165 => 307, 37 => 276, 38 => 273, 39 => 275, 40 => 274,
            187 => 61, 189 => 45, 188 => 44, 190 => 46, 191 => 47, 192 => 96,
            _ => throw new NotSupportedException("未映射的游戏键 " + key)
        };

        /// <summary>将鼠标键分派到对应的游戏内按钮。</summary>
        void KeyChange(User32.VK key, bool down)
        {
            if (TryGetMouseButton(key, out var button)) OnMouseButton(button, down);
            else Send(1, Key(key), down ? 1 : 0);
        }

        protected override void OnKeyDown(User32.VK key) => KeyChange(key, true);
        protected override void OnKeyUp(User32.VK key) => KeyChange(key, false);
        protected override void OnKeyPress(User32.VK key) {
            OnKeyDown(key);
            try { Thread.Sleep(115); } finally { OnKeyUp(key); }
        }
        protected override void OnMouseButton(InputMouseButton button, bool down) {
            int index = button switch {
                InputMouseButton.Left => 0, InputMouseButton.Right => 1,
                InputMouseButton.Middle => 2, _ => throw new NotSupportedException("不支持此鼠标按钮")
            };
            Send(2, index, down ? 1 : 0);
        }
        protected override void OnMouseClick(InputMouseButton button) {
            OnMouseButton(button, true);
            try { Thread.Sleep(110); } finally { OnMouseButton(button, false); }
        }
        protected override void OnMoveBy(int dx, int dy) => Send(4, dx, dy);

        protected override void OnMoveTo(double x, double y)
        {
            // 仅反解 BetterGI 统一接口的坐标归一化，不叠加窗口的桌面位置。
            var size = BetterGenshinImpact.Helpers.PrimaryScreen.WorkingArea;
            Move((int)Math.Round(x * size.Width / 65535d), (int)Math.Round(y * size.Height / 65535d));
        }

        /// <summary>移动后核实游戏光标位置，绝不改动桌面指针。</summary>
        public void Move(int x, int y)
        {
            if (x < 0 || y < 0 || x >= 1920 || y >= 1080) throw new ArgumentOutOfRangeException();
            var result = Send(3, x, y);
            if (result.x != x || result.y != y) throw new IOException("游戏内指针回读不符");
        }

        protected override void OnScroll(int clicks) => Send(5, 0, checked(clicks * 10));
        public override void ReleaseAll()
        {
            lock (gate)
            {
                if (closed) return;
                TakePressedKeys();
                Send(6);
            }
        }
        public void Dispose()
        {
            lock (gate)
            {
                if (closed) return;
                try { ReleaseAll(); }
                catch (IOException) { /* 对端断开时，由本进程之外的插件看门狗松键。 */ }
                finally { closed = true; stream.Dispose(); }
            }
        }
    }
}
