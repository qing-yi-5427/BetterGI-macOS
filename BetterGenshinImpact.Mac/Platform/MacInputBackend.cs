using System;
using System.Threading;
using BetterGenshinImpact.Core.Input;
using Vanara.PInvoke;

namespace BetterGenshinImpact.Mac.Platform;

/// <summary>
/// macOS CGEvent input backend for PlayCover Genshin Impact (with native keyboard/mouse plugin).
/// Supports keyboard, mouse clicks, absolute positioning, scroll wheel, and relative camera delta (MoveMouseBy).
/// </summary>
public sealed class MacInputBackend : IInputBackend
{
    private readonly MacInputChannel _channel;

    public MacInputBackend(nint windowId)
    {
        _channel = new MacInputChannel((uint)windowId);
    }

    /// <summary>由采用独立识别分辨率的任务将桌面像素映射为窗口内的实际逻辑点。</summary>
    public MacInputBackend(nint windowId, Func<double, double, (double X, double Y)> mapPixels)
    {
        _channel = new MacInputChannel((uint)windowId, mapPixels);
    }

    public InputBackendKind Kind => InputBackendKind.Win32;

    public IInputChannel Foreground => _channel;

    public IInputChannel Background => _channel;

    public void ReleaseAll() => _channel.ReleaseAll();

    public void Dispose()
    {
        _channel.ReleaseAll();
    }
}

internal sealed class MacInputChannel : InputChannelBase
{
    private readonly uint _windowId;
    private double _lastScreenX = double.NaN;
    private double _lastScreenY = double.NaN;
    private bool _leftButtonDown;
    private bool _rightButtonDown;

    // 仅在调用方将截帧归一化时使用自定义映射。
    private readonly Func<double, double, (double X, double Y)>? _mapPixels;

    public MacInputChannel(uint windowId, Func<double, double, (double X, double Y)>? mapPixels = null)
    {
        _windowId = windowId;
        _mapPixels = mapPixels;
    }

    protected override void OnKeyDown(User32.VK key)
    {
        if (MacKeyMap.IsMouseVk(key, out int btn))
        {
            OnMouseButton((InputMouseButton)btn, true);
            return;
        }

        if (MacKeyMap.TryToMacKeyCode(key, out ushort code))
        {
            MacNative.bgi_mac_key_event(code, 1, 0);
        }
    }

    protected override void OnKeyUp(User32.VK key)
    {
        if (MacKeyMap.IsMouseVk(key, out int btn))
        {
            OnMouseButton((InputMouseButton)btn, false);
            return;
        }

        if (MacKeyMap.TryToMacKeyCode(key, out ushort code))
        {
            MacNative.bgi_mac_key_event(code, 0, 0);
        }
    }

    protected override void OnKeyPress(User32.VK key)
    {
        OnKeyDown(key);
        Thread.Sleep(20);
        OnKeyUp(key);
    }

    protected override void OnMouseButton(InputMouseButton button, bool down)
    {
        int btnIndex = button switch
        {
            InputMouseButton.Left => 0,
            InputMouseButton.Right => 1,
            InputMouseButton.Middle => 2,
            InputMouseButton.X1 => 3,
            InputMouseButton.X2 => 4,
            _ => 0,
        };

        if (btnIndex == 0) _leftButtonDown = down;
        if (btnIndex == 1) _rightButtonDown = down;

        double x = double.IsNaN(_lastScreenX) ? -2e6 : _lastScreenX;
        double y = double.IsNaN(_lastScreenY) ? -2e6 : _lastScreenY;
        MacNative.bgi_mac_mouse_button(x, y, btnIndex, down ? 1 : 0, 1);
    }

    protected override void OnMouseClick(InputMouseButton button)
    {
        OnMouseButton(button, true);
        Thread.Sleep(25);
        OnMouseButton(button, false);
    }

    protected override void OnMoveBy(int dx, int dy)
    {
        // PlayCover keyboard/mouse plugin reads CGMouseEventDeltaX/Y for 3D camera rotation.
        MacNative.bgi_mac_mouse_move_relative(dx, dy, _leftButtonDown ? 1 : 0, _rightButtonDown ? 1 : 0);
        // 拖动后的抬起或下一次点击跟随新位置，不能回到上次绝对定位点。
        _lastScreenX = _lastScreenY = double.NaN;
    }

    protected override void OnMoveTo(double absX, double absY)
    {
        if (_mapPixels != null)
        {
            // 反解 DesktopRegion 的归一化。副屏的原点和缩放由窗口映射决定。
            var size = Helpers.PrimaryScreen.WorkingArea;
            var point = _mapPixels(absX * size.Width / 65535.0, absY * size.Height / 65535.0);
            _lastScreenX = point.X;
            _lastScreenY = point.Y;
            MacNative.bgi_mac_mouse_move(point.X, point.Y);
            return;
        }
        // BetterGI normalizes absX/absY to [0..65535] over the primary display.
        // Convert directly to macOS logical screen points (backingScale cancels out!).
        MacNative.bgi_mac_get_main_screen_info(out double logicalW, out double logicalH, out _);
        double screenX = (absX / 65535.0) * logicalW;
        double screenY = (absY / 65535.0) * logicalH;
        _lastScreenX = screenX;
        _lastScreenY = screenY;
        MacNative.bgi_mac_mouse_move(screenX, screenY);
    }

    protected override void OnScroll(int clicks)
    {
        MacNative.bgi_mac_mouse_scroll(clicks, 0);
    }
}
