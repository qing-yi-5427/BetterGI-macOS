using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Mac.Platform;
using BetterGenshinImpact.Service;
using BetterGenshinImpact.View.Windows;
using Vanara.PInvoke;

namespace BetterGenshinImpact.GameTask;

/// <summary>
/// macOS PlayCover implementation of <see cref="SystemControl"/>.
/// </summary>
public class SystemControl
{
    private static AllConfig? Config => ConfigService.Config;

    public static List<string> GetGenshinGameProcessNameList(IGameWindow? boundWindow)
    {
        if (boundWindow is MacGameWindow macWin)
        {
            return [macWin.ProcessName];
        }

        List<string> list = ["GenshinImpact", "Yuanshen", "YuanShen", "原神", "Genshin Impact"];
        try
        {
            var installPath = Config?.GenshinStartConfig.InstallPath;
            if (!string.IsNullOrEmpty(installPath))
            {
                var customName = Path.GetFileNameWithoutExtension(installPath);
                if (!string.IsNullOrEmpty(customName) && !list.Contains(customName))
                {
                    list.Add(customName);
                }
            }
        }
        catch { /* ignore */ }

        return list;
    }

    public static nint FindGenshinImpactHandle()
    {
        string? custom = null;
        try
        {
            var installPath = Config?.GenshinStartConfig.InstallPath;
            if (!string.IsNullOrEmpty(installPath))
            {
                custom = Path.GetFileNameWithoutExtension(installPath);
            }
        }
        catch { /* ignore */ }

        if (MacNative.bgi_mac_find_genshin_window(custom, out var info) != 0)
        {
            return (nint)info.WindowId;
        }
        return IntPtr.Zero;
    }

    public static async Task<nint> StartFromLocalAsync(string path)
    {
        var appPath = MacRuntimeProvider.ResolvePlayCoverAppPath(path);
        if (string.IsNullOrEmpty(appPath))
        {
            await ThemedMessageBox.ErrorAsync($"PlayCover 原神路径 {path} 不存在，请先检查 PlayCover 安装路径。");
            return IntPtr.Zero;
        }

        if (MacNative.bgi_mac_launch_app(appPath) == 0)
        {
            await ThemedMessageBox.ErrorAsync($"启动 PlayCover 原神失败：{appPath}");
            return IntPtr.Zero;
        }

        for (int i = 0; i < 15; i++)
        {
            var handle = FindGenshinImpactHandle();
            if (handle != 0)
            {
                await Task.Delay(2000);
                return FindGenshinImpactHandle();
            }
            await Task.Delay(1500);
        }

        return FindGenshinImpactHandle();
    }

    public static string GetActiveByProcess() => GetActiveProcessName() ?? "Unknown";

    public static string? GetActiveProcessName()
    {
        var name = MacNative.GetFrontmostProcessName();
        return string.IsNullOrEmpty(name) ? null : name;
    }

    public static bool IsGameForeground(IGameWindow? window)
    {
        if (window is not null)
        {
            return window.IsForeground;
        }

        var name = GetActiveProcessName();
        if (string.IsNullOrEmpty(name)) return false;

        foreach (var candidate in GetGenshinGameProcessNameList(null))
        {
            if (string.Equals(name, candidate, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    public static bool IsGenshinImpactActive() => IsGameForeground(null);

    public static bool IsGenshinImpactActiveByProcessName() => IsGameForeground(null);

    public static void ActivateWindow(nint hWnd)
    {
        if (hWnd != 0)
        {
            MacNative.bgi_mac_activate_window((uint)hWnd);
        }
    }

    public static void ActivateWindow()
    {
        var hWnd = FindGenshinImpactHandle();
        if (hWnd != 0)
        {
            ActivateWindow(hWnd);
        }
    }

    public static void FocusWindow(nint hWnd) => ActivateWindow(hWnd);

    public static void MinimizeAndActivateWindow(nint hWnd) => ActivateWindow(hWnd);

    public static RECT GetCaptureRect(nint hWnd)
    {
        return User32.GetWindowRect(hWnd, out var rect) ? rect : RECT.Empty;
    }

    /// <summary>游戏任务判定分辨率时使用与归一化窗口捕获相同的内容区域。</summary>
    public static RECT GetGameScreenRect(nint hWnd) =>
        MacNative.bgi_mac_get_window_info((uint)hWnd, out var info) != 0 && MacGameWindow.StandardContent(info)
            ? new RECT(0, 0, 1920, 1080) : GetCaptureRect(hWnd);

    public static Process? GetProcessByHandle(nint hWnd)
    {
        if (MacNative.bgi_mac_get_window_info((uint)hWnd, out var info) != 0 && info.Pid > 0)
        {
            try { return Process.GetProcessById(info.Pid); } catch { return null; }
        }
        return null;
    }

    public static void CloseGameProcesses(IGameWindow? boundWindow)
    {
        if (boundWindow is { ProcessId: > 0 } w)
        {
            MacNative.bgi_mac_terminate_pid(w.ProcessId);
        }
    }

    public static void CloseGame()
    {
        var hWnd = FindGenshinImpactHandle();
        if (hWnd != 0 && MacNative.bgi_mac_get_window_info((uint)hWnd, out var info) != 0 && info.Pid > 0)
        {
            MacNative.bgi_mac_terminate_pid(info.Pid);
        }
    }

    public static void StartProcess(string fileName, string? arguments = null)
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments ?? string.Empty,
            UseShellExecute = true,
        });
    }
}
