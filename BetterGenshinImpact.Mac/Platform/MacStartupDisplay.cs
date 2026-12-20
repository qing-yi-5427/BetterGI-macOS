using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using Serilog;

namespace BetterGenshinImpact.Mac.Platform;

/// <summary>无活动显示器时 Avalonia 的 macOS 渲染时钟会在创建菜单栏之前失败。</summary>
internal static class MacStartupDisplay
{
    private const string CoreGraphics = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";

    /// <summary>从系统获取任一活动显示器，原生、虚拟、镜像显示器不按名称区分。</summary>
    [DllImport(CoreGraphics)]
    private static extern int CGGetActiveDisplayList(uint capacity, out uint display, out uint count);

    /// <summary>仅在系统有显示器连接时请求一次短暂唤醒。</summary>
    [DllImport(CoreGraphics)]
    private static extern int CGGetOnlineDisplayList(uint capacity, out uint display, out uint count);

    /// <summary>只在初始化图形框架前检查，已有可用显示器时不改变电源状态。</summary>
    internal static void Prepare() => WaitForScreen(
        () => CGGetActiveDisplayList(1, out _, out var count) == 0 && count > 0,
        () => CGGetOnlineDisplayList(1, out _, out var count) == 0 && count > 0,
        WakeOnce, Thread.Sleep);

    /// <summary>与一条龙的显示器唤醒策略一致，不切换屏幕或更改锁屏设置。</summary>
    private static void WakeOnce()
    {
        try
        {
            using var request = Process.Start(new ProcessStartInfo("/usr/bin/caffeinate")
            {
                UseShellExecute = false, CreateNoWindow = true, ArgumentList = { "-du", "-t", "4" }
            });
        }
        catch (Exception ex) { Log.Warning(ex, "未能请求唤醒显示器，等待图形会话恢复"); }
    }

    /// <summary>主线程尚未启动图形循环，此时只等待系统有活动显示器，不反复唤醒。</summary>
    internal static void WaitForScreen(Func<bool> active, Func<bool> online, Action wake, Action<int> delay)
    {
        if (active()) return;
        Log.Information("等待可用的图形会话后再初始化客户端");
        var requested = false;
        do
        {
            if (!requested && online())
            {
                requested = true;
                wake();
            }
            delay(1000);
        } while (!active());
        Log.Information("显示器已就绪，继续初始化客户端");
    }
}
