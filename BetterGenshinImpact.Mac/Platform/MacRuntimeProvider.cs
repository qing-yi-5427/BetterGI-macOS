using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Mask;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.Model;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Service.Interface;
using BetterGenshinImpact.View.Windows;
using Fischless.GameCapture;
using Microsoft.Extensions.Logging;

namespace BetterGenshinImpact.Mac.Platform;

/// <summary>
/// macOS PlayCover Genshin Impact runtime provider.
/// Finds or launches PlayCover's GenshinImpact / Yuanshen app and attaches ScreenCaptureKit + CGEvent.
/// </summary>
public sealed class MacRuntimeProvider(
    IConfigService configService,
    IMaskWindowDrawingBoard maskWindowDrawingBoard,
    IMaskWindowMapState maskWindowMapState,
    ILogger<MacRuntimeProvider> logger)
    : IGameRuntimeProvider
{
    public GameRuntimeKind Kind => GameRuntimeKind.Win32Window;

    public async Task<GameRuntime?> AcquireAsync(CancellationToken ct)
    {
        if (MacNative.bgi_mac_has_screen_capture_permission() == 0)
        {
            MacNative.bgi_mac_request_screen_capture_permission();
            logger.LogWarning("缺少「录屏与系统录音」权限，请在系统设置中授权后重试。");
        }

        if (MacNative.bgi_mac_has_accessibility_permission() == 0)
        {
            MacNative.bgi_mac_request_accessibility_permission();
            logger.LogWarning("缺少「辅助功能」权限，键鼠控制需要在系统设置中授权。");
        }

        var config = configService.Get();
        var hWnd = SystemControl.FindGenshinImpactHandle();
        if (hWnd == IntPtr.Zero)
        {
            var startConfig = config.GenshinStartConfig;
            if (startConfig.LinkedStartEnabled)
            {
                var appPath = ResolvePlayCoverAppPath(startConfig.InstallPath);
                if (string.IsNullOrEmpty(appPath))
                {
                    await ThemedMessageBox.ErrorAsync("未找到 PlayCover 原神应用，请先手动启动原神或在设置中指定 .app 路径。");
                    return null;
                }

                hWnd = await SystemControl.StartFromLocalAsync(appPath);
            }

            if (hWnd == IntPtr.Zero)
            {
                await ThemedMessageBox.ErrorAsync("未找到 PlayCover 原神窗口，请先启动原神！");
                return null;
            }
        }

        ct.ThrowIfCancellationRequested();
        return AttachTo(hWnd);
    }

    public GameRuntime AttachTo(nint hWnd)
    {
        if (MacNative.bgi_mac_get_window_info((uint)hWnd, out var info) == 0 ||
            info.BundleId is not ("com.miHoYo.Yuanshen" or "com.miHoYo.GenshinImpact"))
            throw new InvalidOperationException("请连接原神的游戏窗口");
        SystemControl.ActivateWindow(hWnd);
        var standard = MacGameWindow.StandardContent(info);
        var window = new MacGameWindow(hWnd, standard);
        IGameCapture? capture = null;
        try
        {
            if (window.IsMinimized)
            {
                throw new ArgumentException("游戏窗口不能最小化，请保持 PlayCover 原神窗口可见。");
            }

            var systemInfo = new SystemInfo(window.Viewport, maskWindowDrawingBoard);
            var config = configService.Get();
            capture = new ScreenCaptureKitGameCapture { NormalizeContent = standard };
            capture.Start(hWnd, GameCaptureSettings.From(config));

            logger.LogInformation(
                "已附着 PlayCover 原神窗口: {Name} (WindowID={WinId}, PID={Pid}, 画面={W}x{H}, Scale={Scale:F1}x)",
                window.ProcessName, window.Handle, window.ProcessId,
                window.Viewport.Width, window.Viewport.Height, window.Viewport.DpiScale);

            // 非标准比例仍沿用已有的原生截屏逻辑。常规 PlayCover 窗口在独立任务中按内容区反算输入。
            MacNative.bgi_mac_bind_input_window((uint)hWnd);
            (double X, double Y) Map(double x, double y)
            {
                if (!window.IsForeground || MacNative.bgi_mac_get_window_info((uint)hWnd, out var current) == 0 ||
                    current.IsOnScreen == 0 || current.Pid != window.ProcessId)
                    throw new InvalidOperationException("原神窗口不可操作");
                return MacGameWindow.MapPoint(current, x, y);
            }
            return new GameRuntime(
                Kind,
                window,
                capture,
                standard ? new MacInputBackend(hWnd, Map) : new MacInputBackend(hWnd),
                systemInfo,
                maskWindowDrawingBoard,
                maskWindowMapState);
        }
        catch
        {
            capture?.Dispose();
            window.Dispose();
            throw;
        }
    }

    public void CloseGame(GameRuntime? current)
    {
        if (current?.Window is { ProcessId: > 0 } w)
        {
            MacNative.bgi_mac_terminate_pid(w.ProcessId);
        }
    }

    public static string? ResolvePlayCoverAppPath(string? configuredPath)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath) && Directory.Exists(configuredPath))
        {
            return configuredPath;
        }

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string[] candidates =
        [
            Path.Combine(home, "Library/Containers/io.playcover.PlayCover/Applications/com.miHoYo.GenshinImpact.app"),
            Path.Combine(home, "Library/Containers/io.playcover.PlayCover/Applications/com.miHoYo.Yuanshen.app"),
            Path.Combine(home, "Applications/GenshinImpact.app"),
            Path.Combine(home, "Applications/Yuanshen.app"),
        ];

        foreach (var path in candidates)
        {
            if (Directory.Exists(path))
            {
                return path;
            }
        }

        return null;
    }
}
