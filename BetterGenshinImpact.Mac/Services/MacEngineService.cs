using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.GameTask.SoloTask.Execution;
using BetterGenshinImpact.Mac.Platform;
using BetterGenshinImpact.Service.Interface;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using Vanara.PInvoke;

namespace BetterGenshinImpact.Mac.Services;

/// <summary>
/// Central macOS engine coordinator connecting BetterGI's GameRuntimeService,
/// TaskTriggerDispatcher, TaskRunner, and MacHotkeyService to the Avalonia UI.
/// </summary>
public sealed class MacEngineService : IDisposable
{
    private readonly IConfigService _configService;
    private readonly GameRuntimeService _runtimeService;
    private readonly MacHotkeyService _hotkeyService;
    private readonly ILogger<MacEngineService> _logger;
    private CancellationTokenSource? _activeTaskCts;

    public MacEngineService(
        IConfigService configService,
        GameRuntimeService runtimeService,
        MacHotkeyService hotkeyService,
        ILogger<MacEngineService> logger)
    {
        _configService = configService;
        _runtimeService = runtimeService;
        _hotkeyService = hotkeyService;
        _logger = logger;
    }

    public AllConfig Config => _configService.Get();

    public bool IsAttached => _runtimeService.Current is not null;

    public GameRuntime? CurrentRuntime => _runtimeService.Current;

    public bool HasScreenCapturePermission => MacNative.bgi_mac_has_screen_capture_permission() != 0;

    public bool HasAccessibilityPermission => MacNative.bgi_mac_has_accessibility_permission() != 0;

    public bool IsHotkeyTapRunning => _hotkeyService.IsRunning;

    public event Action? StateChanged;

    public void RequestScreenCapturePermission()
    {
        MacNative.bgi_mac_request_screen_capture_permission();
        _logger.LogInformation("已请求 macOS 录屏权限，请在「系统设置 → 隐私与安全性 → 录屏与系统录音」中勾选本应用并重启。");
        StateChanged?.Invoke();
    }

    public void RequestAccessibilityPermission()
    {
        MacNative.bgi_mac_request_accessibility_permission();
        _logger.LogInformation("已请求 macOS 辅助功能权限，请在「系统设置 → 隐私与安全性 → 辅助功能」中勾选本应用。");
        StateChanged?.Invoke();
    }

    public List<BgiMacWindowInfo> ListAvailableWindows()
    {
        var buf = new BgiMacWindowInfo[64];
        int count = MacNative.bgi_mac_list_windows(buf, buf.Length);
        var result = new List<BgiMacWindowInfo>(count);
        for (int i = 0; i < count; i++)
        {
            result.Add(buf[i]);
        }
        return result;
    }

    public bool TryDetectPlayCoverGenshin(out BgiMacWindowInfo info)
    {
        return MacNative.bgi_mac_find_genshin_window(null, out info) != 0;
    }

    public List<string> DetectInstalledPlayCoverApps()
    {
        var list = new List<string>();
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string[] candidates =
        [
            Path.Combine(home, "Library/Containers/io.playcover.PlayCover/Applications/com.miHoYo.GenshinImpact.app"),
            Path.Combine(home, "Library/Containers/io.playcover.PlayCover/Applications/com.miHoYo.Yuanshen.app"),
        ];
        foreach (var c in candidates)
        {
            if (Directory.Exists(c)) list.Add(c);
        }
        return list;
    }

    public async Task<bool> StartOrAttachAsync(nint? specificWindowId = null, CancellationToken ct = default)
    {
        try
        {
            if (IsAttached)
            {
                _logger.LogInformation("当前已附着到游戏窗口。");
                return true;
            }

            if (specificWindowId is > 0 && App.GetService<IGameRuntimeProvider>() is MacRuntimeProvider macProvider)
            {
                var rt = macProvider.AttachTo(specificWindowId.Value);
                if (!_runtimeService.Start(rt))
                {
                    StateChanged?.Invoke();
                    return false;
                }
            }
            else
            {
                var rt = await _runtimeService.StartAsync(ct);
                if (rt is null)
                {
                    StateChanged?.Invoke();
                    return false;
                }
            }

            // Start global hotkey tap (F11 to stop running tasks)
            if (!_hotkeyService.IsRunning && HasAccessibilityPermission)
            {
                if (_hotkeyService.Start())
                {
                    _hotkeyService.Register(User32.VK.VK_F11, 0, StopCurrentTask);
                    _logger.LogInformation("macOS 全局热键已启用（按 F11 可随时停止当前任务）。");
                }
            }

            _logger.LogInformation("BetterGI 截屏与实时触发器已启动！");
            StateChanged?.Invoke();
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "启动/附着 PlayCover 原神失败");
            StateChanged?.Invoke();
            return false;
        }
    }

    public async void StopAndDetach()
    {
        try
        {
            StopCurrentTask();
            await _runtimeService.StopAsync();
            _logger.LogInformation("已停止截屏并断开 PlayCover 原神连接。");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "停止截屏时发生错误");
        }
        finally
        {
            StateChanged?.Invoke();
        }
    }

    public Bitmap? CapturePreviewBitmap()
    {
        var rt = _runtimeService.Current;
        if (rt is null) return null;

        using var frame = rt.Capture.Capture();
        if (frame is null || frame.Frame.Empty()) return null;

        using var bgr = frame.Frame.Channels() == 4
            ? frame.Frame.CvtColor(ColorConversionCodes.BGRA2BGR)
            : frame.Frame.Clone();

        Cv2.ImEncode(".png", bgr, out var pngBytes);
        using var ms = new MemoryStream(pngBytes);
        return new Bitmap(ms);
    }

    /// <summary>地图追踪和独立任务共用同一执行槽，直到主仓结束清理才能再次启动。</summary>
    public bool IsBusy => _activeTaskCts != null;

    /// <summary>显示真实的业务结果。主仓的 Completed 仅代表任务正常返回。</summary>
    internal static string Describe(SoloTaskRunResult result)
    {
        var label = result.Outcome switch
        {
            SoloTaskRunOutcome.Cancelled => "已停止",
            SoloTaskRunOutcome.Faulted => "运行异常",
            SoloTaskRunOutcome.Rejected => "未启动",
            _ => result.TaskResult?.Kind switch
            {
                SoloTaskResultKind.Succeeded => "已完成",
                SoloTaskResultKind.Failed => "执行失败",
                SoloTaskResultKind.Partial => "部分完成",
                SoloTaskResultKind.Skipped => "已跳过",
                _ => "已结束，结果未核实"
            }
        };
        var detail = result.ErrorMessage ?? result.TaskResult?.Message;
        return string.IsNullOrWhiteSpace(detail) ? label : $"{label} · {detail}";
    }

    /// <summary>只连接已打开的原神。自动连接的会话在结束后释放，保留用户手动启动的截屏。</summary>
    internal Task<string> RunCardAsync(MacSoloPlan plan) =>
        RunExclusiveAsync(plan.ComboTest ? "测试连招" : plan.Task.DisplayName, plan.Execute, true);

    /// <summary>地图追踪沿用原入口，禁止抢占正在运行的任务。</summary>
    public async void RunSoloTaskAsync(string taskName, Func<GameRuntime, CancellationToken, Task> taskBody)
    {
        try
        {
            await RunExclusiveAsync(taskName, ct => new TaskRunner().RunCurrentWithResultAsync(
                taskBody, waitForMainUi: false, requestToken: ct, taskName: taskName), false);
        }
        catch (Exception ex) { _logger.LogWarning("地图追踪未能运行 · {Reason}", ex.Message); }
    }

    /// <summary>获取当前游戏和截图通道，等待取消、清理输入及释放会话。</summary>
    private async Task<string> RunExclusiveAsync(string name, Func<CancellationToken, Task<SoloTaskRunResult>> run, bool attach)
    {
        using var stop = new CancellationTokenSource();
        if (Interlocked.CompareExchange(ref _activeTaskCts, stop, null) != null)
            throw new InvalidOperationException("已有任务正在运行");
        var attachedHere = false;
        try
        {
            StateChanged?.Invoke();
            if (!HasAccessibilityPermission || !HasScreenCapturePermission)
                throw new InvalidOperationException("请先在启动页检查录屏和辅助功能权限");
            if (!IsAttached)
            {
                if (!attach || !TryDetectPlayCoverGenshin(out var info) || info.IsOnScreen == 0 ||
                    info.BundleId is not ("com.miHoYo.Yuanshen" or "com.miHoYo.GenshinImpact"))
                    throw new InvalidOperationException("请先打开 PlayCover 原神，进入任务所需的游戏界面");
                if (!await StartOrAttachAsync((nint)info.WindowId, stop.Token))
                    throw new InvalidOperationException("未能连接原神，请检查启动页和日志");
                attachedHere = true;
            }

            if (CurrentRuntime?.Window is not MacGameWindow window || !window.IsAlive || window.IsMinimized ||
                window.BundleId is not ("com.miHoYo.Yuanshen" or "com.miHoYo.GenshinImpact"))
                throw new InvalidOperationException("当前连接不是可见的原神窗口");
            window.Activate();
            await Task.Delay(400, stop.Token);
            if (!window.IsForeground) throw new InvalidOperationException("原神未在前台，已停止");
            _logger.LogInformation("开始执行 · {Task}", name);
            var result = await run(stop.Token);
            var message = Describe(result);
            _logger.LogInformation("{Task} · {Result}", name, message);
            return message;
        }
        catch (OperationCanceledException) { return "已停止"; }
        finally
        {
            try
            {
                if (attachedHere) await _runtimeService.StopAsync();
            }
            finally
            {
                Interlocked.CompareExchange(ref _activeTaskCts, null, stop);
                StateChanged?.Invoke();
            }
        }
    }

    public void StopCurrentTask()
    {
        if (_activeTaskCts is { IsCancellationRequested: false } active)
        {
            try { active.Cancel(); }
            catch (ObjectDisposedException) { return; }
            _logger.LogInformation("已发送停止信号给当前运行的任务。");
        }
        App.GetService<BetterGenshinImpact.Service.TaskStopService>()?.StopAll(default);
    }

    public void SaveConfig()
    {
        _configService.Save();
    }

    private int _disposed;

    /// <summary>关窗和容器清理都可能请求释放运行环境。</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        StopAndDetach();
        _hotkeyService.Dispose();
    }
}
