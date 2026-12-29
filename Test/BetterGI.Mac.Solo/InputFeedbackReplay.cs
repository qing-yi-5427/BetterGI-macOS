using BetterGenshinImpact;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.QuickTeleport;
using BetterGenshinImpact.GameTask.Runtime;
using OpenCvSharp;
using Vanara.PInvoke;

/// <summary>只向虚拟输入通道发送确认键。</summary>
internal static class InputFeedbackReplay
{
    /// <summary>验证传送按钮位置和重复帧。</summary>
    internal static void Verify(GameRuntime runtime, AllConfig config, Action<bool, string> check)
    {
        var input = new ConfirmOnlyInput();
        try
        {
            InputHub.Attach(input);
            var trigger = new QuickTeleportTrigger(runtime, config);
            using var button = Cv2.ImRead(Global.Absolute("GameTask/QuickTeleport/Assets/1920x1080/GoTeleport.png"));
            bool Frame(int x)
            {
                var mat = new Mat(1080, 1920, MatType.CV_8UC3, Scalar.All(42));
                using var frame = new CaptureContent(mat, 1, 60, runtime.SystemInfo);
                using var roi = mat[new Rect(x, 995, button.Width, button.Height)];
                button.CopyTo(roi);
                return trigger.CheckTeleportButton(frame.CaptureRectArea);
            }
            check(!Frame(700) && input.Events.Count == 0, "范围外相同图标不触发");
            check(Frame(1460) && input.Events.SequenceEqual(["F"]), "只按 F 确认");
            check(Frame(1460) && input.Events.Count == 1, "重复帧不连按");
        }
        finally
        {
            InputHub.Attach(new NoInput());
        }
    }
}

/// <summary>拒绝鼠标移动、点击与非确认键。</summary>
internal sealed class ConfirmOnlyInput : InputChannelBase, IInputBackend
{
    /// <summary>按发生顺序记录。</summary>
    internal List<string> Events { get; } = [];
    /// <inheritdoc/>
    public InputBackendKind Kind => InputBackendKind.Win32;
    /// <inheritdoc/>
    public IInputChannel Foreground => this;
    /// <inheritdoc/>
    public IInputChannel Background => throw new NotSupportedException();
    /// <inheritdoc/>
    protected override void OnScroll(int clicks) => throw new NotSupportedException();
    /// <inheritdoc/>
    protected override void OnKeyDown(User32.VK key) => Events.Add(key == User32.VK.VK_F ? "F" : throw new NotSupportedException());
    /// <inheritdoc/>
    protected override void OnKeyUp(User32.VK key) { }
    /// <inheritdoc/>
    protected override void OnMouseButton(InputMouseButton button, bool down) => throw new NotSupportedException();
    /// <inheritdoc/>
    protected override void OnMoveBy(int dx, int dy) => throw new NotSupportedException();
    /// <inheritdoc/>
    protected override void OnMoveTo(double absX, double absY) => throw new NotSupportedException();
    /// <inheritdoc/>
    public void Dispose() { }
}
