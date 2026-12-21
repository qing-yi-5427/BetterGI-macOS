#nullable enable
using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Mask;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.Model;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Mac.Platform;
using System.Runtime.InteropServices;

/// <summary>每个阶段只持有一轮中的一个匿名通道，底层的游戏和截图由监督程序持有。</summary>
internal static partial class Lab
{
    /// <summary>1920×1080 单窗口捕获。父进程校验当前 PID、尺寸和采集时间。</summary>
    sealed class BoundCapture : Fischless.GameCapture.IGameCapture
    {
        public bool IsCapturing {get; private set;}
        public void Start(nint handle, Dictionary<string,object>? settings=null) {
            if (handle != (nint)w.WindowId) throw new InvalidOperationException("原神窗口不匹配");
            IsCapturing = true;
        }
        public Fischless.GameCapture.GameCaptureFrame Capture() {
            if (!IsCapturing) throw new IOException("原神窗口流已停止");
            return new Fischless.GameCapture.GameCaptureFrame(privateInput.Frame(), DailyCapture.Viewport.ScreenRect);
        }
        public void Stop() => IsCapturing = false;
        public void Dispose() => Stop();
    }

    /// <summary>建立完整日常使用的后台运行环境。缺少通道、进程或窗口时直接停止。</summary>
    static int RunPrivate(string step)
    {
        var id = uint.Parse(Environment.GetEnvironmentVariable("MHY_GI_WINDOW")!);
        var pid = int.Parse(Environment.GetEnvironmentVariable("MHY_GI_PID")!);
        var fd = int.Parse(Environment.GetEnvironmentVariable("MHY_GI_FD")!);
        var library = Path.Combine(AppContext.BaseDirectory, "libBgiWindowOnly.dylib");
        NativeLibrary.SetDllImportResolver(typeof(MacNative).Assembly, (name,a,b) =>
            name=="libBgiMacNative.dylib" ? NativeLibrary.Load(library) : 0);
        if (MacNative.bgi_mac_get_window_info(id, out w)==0 || w.Pid!=pid ||
            w.BundleId!="com.miHoYo.Yuanshen" || w.WindowTitle!="原神" || !IsGameContent(w))
            throw new InvalidOperationException("window changed，原神窗口绑定失败");
        using var bridge = privateInput = new LocalInput(fd);
        bridge.Send(0);
        InputHub.Attach(bridge);
        using var sp = Init();
        using var win = new LocalWindow(new MacGameWindow((nint)id));
        using var cap = new BoundCapture();
        var board = new NoOpMaskWindowDrawingBoard();
        var info = new SystemInfo(DailyCapture.Viewport,board);
        cap.Start(win.Handle);
        using var runtime = game = new GameRuntime(GameRuntimeKind.Win32Window, win, cap, bridge, info,
            board, new NoOpMaskWindowMapState());
        Guard();
        try { return Go(step, bridge); }
        finally { bridge.ReleaseAll(); InputHub.Attach(dry); }
    }
}
