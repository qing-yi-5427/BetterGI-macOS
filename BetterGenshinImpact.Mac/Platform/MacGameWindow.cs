using System;
using System.Threading;
using BetterGenshinImpact.GameTask.Runtime;
using Vanara.PInvoke;

namespace BetterGenshinImpact.Mac.Platform;

/// <summary>
/// macOS PlayCover Genshin Impact window implementation of <see cref="IGameWindow"/>.
/// Handle stores the macOS CGWindowID.
/// </summary>
public sealed class MacGameWindow : IGameWindow
{
    private readonly uint _windowId;
    private readonly Timer _viewportTimer;
    private GameViewport _lastViewport;
    private bool _disposed;
    // 仅在 GUI 运行环境中启用，原始截帧和一条龙保留原有契约。
    private readonly bool _normalize;

    public MacGameWindow(nint windowId) : this(windowId, false) { }

    /// <summary>创建使用与截帧一致坐标系的窗口。</summary>
    internal MacGameWindow(nint windowId, bool normalize)
    {
        _normalize = normalize;
        _windowId = (uint)windowId;
        if (MacNative.bgi_mac_get_window_info(_windowId, out var info) == 0)
        {
            throw new InvalidOperationException($"无法获取 macOS 窗口信息 (CGWindowID={_windowId})");
        }

        ProcessId = info.Pid;
        ProcessName = string.IsNullOrWhiteSpace(info.OwnerName) ? "GenshinImpact" : info.OwnerName;
        BundleId = info.BundleId;
        _lastViewport = BuildViewport(info);

        _viewportTimer = new Timer(PollViewport, null, 500, 500);
    }

    public nint Handle => (nint)_windowId;

    public int ProcessId { get; }

    public string ProcessName { get; }

    public string BundleId { get; }

    public GameViewport Viewport
    {
        get
        {
            if (MacNative.bgi_mac_get_window_info(_windowId, out var info) != 0)
            {
                _lastViewport = BuildViewport(info);
            }
            return _lastViewport;
        }
    }

    /// <summary>系统短暂查不到窗口时重新查询。绝不复用旧的前台状态或把不同进程当成原来的游戏。</summary>
    public bool IsAlive => !_disposed && CheckOwner(ProcessId, WindowOwner);

    /// <summary>读取原窗口当前的进程号，丢失或退出时返回空值。</summary>
    private int? WindowOwner()
    {
        if (_disposed || MacNative.bgi_mac_get_window_info(_windowId, out var info) == 0) return null;
        if (info.Pid != ProcessId) return info.Pid;
        return MacNative.bgi_mac_is_window_alive(_windowId) != 0 ? info.Pid : null;
    }

    /// <summary>只对缺失的查询结果短暂重试，持续缺失或窗口被复用时停止。</summary>
    internal static bool CheckOwner(int expected, Func<int?> query)
    {
        if (expected <= 0) return false;
        for (var i = 0; i < 4; i++)
        {
            if (i > 0) Thread.Sleep(30 * i);
            var pid = query();
            if (pid.HasValue) return pid == expected;
        }
        return false;
    }

    public bool IsForeground => MacNative.bgi_mac_is_window_foreground(_windowId) != 0;

    public bool IsMinimized => MacNative.bgi_mac_is_window_minimized(_windowId) != 0;

    public bool RequiresForeground => true;

    public event EventHandler? ViewportChanged;

    public void Activate()
    {
        MacNative.bgi_mac_activate_window(_windowId);
    }

    /// <summary>只对标准游戏比例归一化，排除标题栏和载入时未稳定的画面。</summary>
    internal static bool StandardContent(BgiMacWindowInfo info) =>
        info.Width > 0 && info.Height > info.ContentOffsetY && info.BackingScale > 0 &&
        Math.Abs(info.Height - info.ContentOffsetY - info.Width * 9 / 16) <= 1;

    /// <summary>把游戏内识别点映射到游戏当前所在屏幕的逻辑坐标，支持负原点副屏。</summary>
    internal static (double X, double Y) MapPoint(BgiMacWindowInfo info, double x, double y)
    {
        if (!StandardContent(info) || !(x >= 0 && x < 1920 && y >= 0 && y < 1080))
            throw new InvalidOperationException("游戏内容坐标越界");
        return (info.X + x * info.Width / 1920, info.Y + info.ContentOffsetY + y * (info.Height - info.ContentOffsetY) / 1080);
    }

    /// <summary>识别和输入共用同一窗口快照。</summary>
    private GameViewport BuildViewport(BgiMacWindowInfo info)
    {
        if (_normalize && StandardContent(info)) return new GameViewport(new RECT(0, 0, 1920, 1080), 1);

        double scale = info.BackingScale > 0 ? info.BackingScale : 1.0;
        double contentY = info.Y + info.ContentOffsetY;
        double contentH = Math.Max(1.0, info.Height - info.ContentOffsetY);

        int left = (int)Math.Round(info.X * scale);
        int top = (int)Math.Round(contentY * scale);
        int width = (int)Math.Round(info.Width * scale);
        int height = (int)Math.Round(contentH * scale);

        return new GameViewport(new RECT(left, top, left + width, top + height), (float)scale);
    }

    private void PollViewport(object? state)
    {
        if (_disposed) return;
        if (MacNative.bgi_mac_get_window_info(_windowId, out var info) == 0) return;

        var current = BuildViewport(info);
        if (current != _lastViewport)
        {
            _lastViewport = current;
            ViewportChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _viewportTimer.Dispose();
    }
}
