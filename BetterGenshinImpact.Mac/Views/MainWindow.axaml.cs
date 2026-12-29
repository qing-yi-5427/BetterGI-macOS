using BetterGenshinImpact.Core.Config;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using BetterGenshinImpact.Core.Script.Dependence.Model.TimerConfig;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.AutoPathing;
using BetterGenshinImpact.GameTask.AutoPick;
using BetterGenshinImpact.Mac.Platform;
using BetterGenshinImpact.Mac.Services;
using FluentAvalonia.UI.Controls;
using Microsoft.Extensions.Logging;

namespace BetterGenshinImpact.Mac.Views;

public partial class MainWindow : Window
{
    private readonly MacEngineService _engine;
    private readonly ILogger<MainWindow> _logger;
    private readonly List<BgiMacWindowInfo> _windowList = [];
    private bool _syncingToggles;

    public MainWindow()
    {
        InitializeComponent();
        RouteTravelOptions.Initialize(RouteTravel);

        _engine = App.GetService<MacEngineService>()!;
        _logger = App.GetLogger<MainWindow>();

        Daily = new DailyClient(_engine);
        MacRedemptionClipboard.Resolve = () => TopLevel.GetTopLevel(this)?.Clipboard;
        var editor = new FlowEditor(Daily, SlotBindings);
        FlowHost.Children.Add(editor);
        Daily.Changed += RefreshDaily;
        Daily.Changed += () => { if (Daily.Running) editor.Refresh(); };
        OdEnabled.IsChecked = Daily.Plan.Enabled;
        OdFirst.Text = Daily.Plan.Morning;
        OdSecond.Text = Daily.Plan.Evening;
        RefreshDaily();
        LogItemsControl.ItemsSource = UiLogSink.Instance.Entries;
        UiLogSink.Instance.LogAppended += () =>
        {
            Dispatcher.UIThread.Post(() => LogScrollViewer.ScrollToEnd());
        };

        _engine.StateChanged += () => Dispatcher.UIThread.Post(RefreshUiState);

        Loaded += (_, _) =>
        {
            LoadConfigToUi();
            RefreshWindowList();
            RefreshPathingFiles();
            RefreshUiState();
        };

        Closed += (_, _) =>
        {
            _engine.Dispose();
        };
    }

    private void LoadConfigToUi()
    {
        _syncingToggles = true;
        try
        {
            var cfg = _engine.Config;
            ToggleAutoPick.IsChecked = cfg.AutoPickConfig.Enabled;
            PickModeCombo.SelectedIndex = cfg.AutoPickConfig.Mode == BetterGenshinImpact.GameTask.AutoPick.AutoPickMode.Whitelist ? 1 : 0;
            ToggleScrollPick.IsChecked = cfg.AutoPickConfig.ScrollPickEnabled;
            RefreshScrollPickRow();
            GameLangCombo.SelectedIndex = cfg.OtherConfig.GameCultureInfoName switch
            {
                "zh-Hant" => 1,
                "en" => 2,
                _ => 0,
            };
            ToggleAutoSkip.IsChecked = cfg.AutoSkipConfig.Enabled;
            ChatOptionCombo.SelectedIndex = cfg.AutoSkipConfig.ClickChatOption switch
            {
                "优先选择最后一个选项" => 1,
                "随机选择选项" => 2,
                "不选择选项" => 3,
                _ => 0,
            };
            ToggleQuickTeleport.IsChecked = cfg.QuickTeleportConfig.Enabled;
            ToggleAutoFishing.IsChecked = cfg.AutoFishingConfig.Enabled;
            ToggleAutoEat.IsChecked = cfg.AutoEatConfig.Enabled;

            if (!string.IsNullOrWhiteSpace(cfg.GenshinStartConfig.InstallPath))
            {
                PlayCoverPathBox.Text = cfg.GenshinStartConfig.InstallPath;
            }
            else
            {
                var detected = _engine.DetectInstalledPlayCoverApps();
                if (detected.Count > 0)
                {
                    PlayCoverPathBox.Text = detected[0];
                }
            }
        }
        finally
        {
            _syncingToggles = false;
        }
    }

    private void RefreshUiState()
    {
        SoloStop.IsEnabled = _engine.IsBusy && !Daily.Running;
        OdRun.IsEnabled = OdCheck.IsEnabled = !Daily.Running && !_engine.IsBusy;
        bool attached = _engine.IsAttached;
        StartStopButton.IsEnabled = !Daily.Running && !_engine.IsBusy;
        StartStopButton.Content = attached ? "停止截屏" : "启动截屏";

        if (attached && _engine.CurrentRuntime is { } rt)
        {
            StatusBadgeText.Text = $"已连接 ({rt.Window.Viewport.Width}x{rt.Window.Viewport.Height})";
            StatusBadge.Background = new SolidColorBrush(Color.Parse("#2E7D32"));
        }
        else
        {
            StatusBadgeText.Text = "未连接原神";
            StatusBadge.Background = new SolidColorBrush(Color.Parse("#44666666"));
        }

        ScreenPermText.Text = _engine.HasScreenCapturePermission
            ? "录屏与系统录音权限：已授权 ✓"
            : "录屏与系统录音权限：未授权（请点击右侧按钮）";

        AccessPermText.Text = _engine.HasAccessibilityPermission
            ? "辅助功能权限：已授权 ✓"
            : "辅助功能权限：未授权（请点击右侧按钮）";

        if (_engine.TryDetectPlayCoverGenshin(out var info))
        {
            DetectedGameText.Text = $"已检测到 PlayCover 原神：{info.OwnerName} ({info.BundleId}) — 窗口 {info.Width:F0}x{info.Height:F0} ({info.BackingScale:F0}x Retina)";
        }
        else
        {
            var apps = _engine.DetectInstalledPlayCoverApps();
            DetectedGameText.Text = apps.Count > 0
                ? $"未检测到运行中的原神窗口，已找到本机 PlayCover 应用 ({apps.Count} 个)，可点击「启动 PlayCover 原神」。"
                : "未检测到运行中的 PlayCover 原神窗口，请先启动原神。";
        }
    }

    private void RefreshWindowList()
    {
        _windowList.Clear();
        _windowList.AddRange(_engine.ListAvailableWindows());

        var items = new List<string> { "自动检测 PlayCover 原神" };
        foreach (var w in _windowList)
        {
            var title = string.IsNullOrWhiteSpace(w.WindowTitle) ? w.OwnerName : $"{w.OwnerName} - {w.WindowTitle}";
            items.Add($"[{w.WindowId}] {title} ({w.Width:F0}x{w.Height:F0})");
        }
        WindowPickerCombo.ItemsSource = items;
        WindowPickerCombo.SelectedIndex = 0;
    }

    private void RefreshPathingFiles()
    {
        var dir = Path.Combine(Global.Absolute("User"), "AutoPathing");
        if (!Directory.Exists(dir))
        {
            PathingFilesList.ItemsSource = Array.Empty<string>();
            return;
        }
        var files = Directory.GetFiles(dir, "*.json", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(dir, f))
            .OrderBy(f => f)
            .ToList();
        PathingFilesList.ItemsSource = files;
    }

    private void OnNavSelectionChanged(object? sender, FANavigationViewSelectionChangedEventArgs e)
    {
        if (PageHome is null || e.SelectedItem is not FANavigationViewItem item) return;
        PageScroll?.ScrollToHome();
        var tag = item.Tag?.ToString();

        PageHome.IsVisible = tag == "home";
        PageTriggers.IsVisible = tag == "triggers";
        PageSoloTasks.IsVisible = tag == "solotasks";
        // 后台启动不扫描脚本和秘境资源，首次打开独立任务时再装载。
        if (PageSoloTasks.IsVisible && SoloHost.Children.Count == 0)
            SoloHost.Children.Add(new SoloPanel(_engine, Daily));
        PageOneDragon.IsVisible = tag == "onedragon";
        PageAutomation.IsVisible = tag == "automation";
        PageHotkeys.IsVisible = tag == "hotkeys";
        PageSettings.IsVisible = tag == "settings";
    }

    private async void OnStartStopClick(object? sender, RoutedEventArgs e)
    {
        if (_engine.IsAttached)
        {
            _engine.StopAndDetach();
            return;
        }

        nint? specificId = null;
        if (WindowPickerCombo.SelectedIndex > 0 && WindowPickerCombo.SelectedIndex - 1 < _windowList.Count)
        {
            specificId = (nint)_windowList[WindowPickerCombo.SelectedIndex - 1].WindowId;
        }

        StartStopButton.IsEnabled = false;
        try
        {
            await _engine.StartOrAttachAsync(specificId);
        }
        finally
        {
            StartStopButton.IsEnabled = true;
            RefreshUiState();
        }
    }

    private void OnRefreshWindowClick(object? sender, RoutedEventArgs e)
    {
        RefreshWindowList();
        RefreshUiState();
    }

    private async void OnLaunchPlayCoverClick(object? sender, RoutedEventArgs e)
    {
        var path = PlayCoverPathBox.Text;
        var resolved = MacRuntimeProvider.ResolvePlayCoverAppPath(path);
        if (string.IsNullOrEmpty(resolved))
        {
            _logger.LogWarning("未找到 PlayCover 原神 .app，请先在「设置」中配置路径。");
            return;
        }
        _logger.LogInformation("正在启动 PlayCover 原神：{Path}", resolved);
        await GameTask.SystemControl.StartFromLocalAsync(resolved);
        RefreshWindowList();
        RefreshUiState();
    }

    private void OnPreviewCaptureClick(object? sender, RoutedEventArgs e)
    {
        if (!_engine.IsAttached)
        {
            _logger.LogWarning("请先点击「启动截屏」连接到 PlayCover 原神。");
            return;
        }

        var bmp = _engine.CapturePreviewBitmap();
        if (bmp != null)
        {
            CapturePreviewImage.Source = bmp;
            PreviewTitleText.Text = $"截屏预览 ({bmp.PixelSize.Width}x{bmp.PixelSize.Height})";
            PreviewCard.IsVisible = true;
            _logger.LogInformation("截屏测试成功：{W}x{H}", bmp.PixelSize.Width, bmp.PixelSize.Height);
        }
        else
        {
            _logger.LogWarning("未获取到有效画面帧，请确认录屏权限已开启且原神窗口未最小化。");
        }
    }

    private void OnClosePreviewClick(object? sender, RoutedEventArgs e)
    {
        PreviewCard.IsVisible = false;
        CapturePreviewImage.Source = null;
    }

    private void OnRequestScreenPermClick(object? sender, RoutedEventArgs e) => _engine.RequestScreenCapturePermission();

    private void OnRequestAccessPermClick(object? sender, RoutedEventArgs e) => _engine.RequestAccessibilityPermission();

    private void OnTriggerToggleChanged(object? sender, RoutedEventArgs e)
    {
        if (_syncingToggles) return;
        var cfg = _engine.Config;
        cfg.AutoPickConfig.Enabled = ToggleAutoPick.IsChecked == true;
        cfg.AutoPickConfig.ScrollPickEnabled = ToggleScrollPick.IsChecked == true;
        RefreshScrollPickRow();
        cfg.AutoSkipConfig.Enabled = ToggleAutoSkip.IsChecked == true;
        cfg.QuickTeleportConfig.Enabled = ToggleQuickTeleport.IsChecked == true;
        cfg.AutoFishingConfig.Enabled = ToggleAutoFishing.IsChecked == true;
        cfg.AutoEatConfig.Enabled = ToggleAutoEat.IsChecked == true;
        _engine.SaveConfig();
        _logger.LogInformation("已更新实时触发器配置。");
    }

    /// <summary>保留用户选择，黑名单模式下隐藏开关，关闭自动拾取时禁用开关。</summary>
    private void RefreshScrollPickRow()
    {
        ScrollPickRow.IsVisible = PickModeCombo.SelectedIndex == 1;
        ToggleScrollPick.IsEnabled = ToggleAutoPick.IsChecked == true;
    }

    private void OnPickModeChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncingToggles || PickModeCombo is null || _engine is null) return;
        var mode = PickModeCombo.SelectedIndex == 1
            ? BetterGenshinImpact.GameTask.AutoPick.AutoPickMode.Whitelist
            : BetterGenshinImpact.GameTask.AutoPick.AutoPickMode.Blacklist;
        _engine.Config.AutoPickConfig.Mode = mode;
        RefreshScrollPickRow();
        _engine.SaveConfig();
        _logger.LogInformation("自动拾取模式已切换为：{Mode}", mode);
    }

    private void OnChatOptionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncingToggles || ChatOptionCombo is null || _engine is null) return;
        var opt = ChatOptionCombo.SelectedIndex switch
        {
            1 => "优先选择最后一个选项",
            2 => "随机选择选项",
            3 => "不选择选项",
            _ => "优先选择第一个选项",
        };
        _engine.Config.AutoSkipConfig.ClickChatOption = opt;
        _engine.SaveConfig();
        _logger.LogInformation("自动剧情选项策略已切换为：{Opt}", opt);
    }

    private void OnGameLangChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncingToggles || GameLangCombo is null || _engine is null) return;
        var lang = GameLangCombo.SelectedIndex switch
        {
            1 => "zh-Hant",
            2 => "en",
            _ => "zh-Hans",
        };
        _engine.Config.OtherConfig.GameCultureInfoName = lang;
        _engine.SaveConfig();
        _logger.LogInformation("游戏语言已切换为：{Lang}", lang);
    }

    /// <summary>应用生命周期和一条龙页面共用的任务服务。</summary>
    public DailyClient Daily { get; }

    /// <summary>刷新状态，不覆盖尚未保存的输入。</summary>
    private void RefreshDaily()
    {
        OdRun.IsEnabled = OdCheck.IsEnabled = StartStopButton.IsEnabled = !Daily.Running && !_engine.IsBusy;
        OdStop.IsVisible = Daily.Running;
        OdNext.Text = Daily.Next;
        OdResult.Text = Daily.Result;
        OdHealth.Text = Daily.Health;
    }

    /// <summary>在一条龙面板显示保存结果或异常。</summary>
    private void DailyMessage(string message)
    {
        OdMessage.Text = message;
        OdMessage.IsVisible = !string.IsNullOrEmpty(message);
    }

    /// <summary>写入时刻表并立即生效。</summary>
    private void OnSaveDaily(object? sender, RoutedEventArgs e)
    {
        try
        {
            Daily.Save(OdEnabled.IsChecked == true, OdFirst.Text ?? "", OdSecond.Text ?? "");
            DailyMessage(Daily.Plan.Enabled ? "已保存，定时运行已启用" : "已保存，定时运行已暂停");
        }
        catch (Exception ex) { DailyMessage(ex.Message); }
    }

    /// <summary>使用同一套一条龙执行器手动运行。</summary>
    private async void OnRunOneDragonClick(object? sender, RoutedEventArgs e)
    {
        try { DailyMessage(""); await Daily.RunNowAsync(); }
        catch (Exception ex) { DailyMessage(ex.Message); }
    }

    /// <summary>无需启动游戏即可复查权限。</summary>
    private async void OnCheckDaily(object? sender, RoutedEventArgs e)
    {
        OdCheck.IsEnabled = false;
        await Daily.ProbeAsync();
    }

    /// <summary>在访达打开运行记录。</summary>
    private void OnOpenRuns(object? sender, RoutedEventArgs e)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("/usr/bin/open")
            { ArgumentList = { Path.Combine(DailyClient.Root, "runs") }, UseShellExecute = false }); }
        catch (Exception ex) { DailyMessage(ex.Message); }
    }

    /// <summary>隐藏主窗口，时钟仍归本应用持有。</summary>
    private void OnHideClient(object? sender, RoutedEventArgs e) => Hide();

    /// <summary>从菜单栏恢复窗口并进入一条龙页面。</summary>
    public void ShowDaily() => ShowPage("onedragon");

    /// <summary>从后台直接回到独立任务，不触发任务。</summary>
    public void ShowSolo() => ShowPage("solotasks");

    /// <summary>共用主窗口，保留未保存的编辑。</summary>
    private void ShowPage(string page)
    {
        if (!IsVisible) Show();
        WindowState = WindowState.Normal;
        RootNav.SelectedItem = RootNav.MenuItems.OfType<FANavigationViewItem>().First(x => x.Tag?.ToString() == page);
        Activate();
    }

    private void OnRefreshPathingClick(object? sender, RoutedEventArgs e) => RefreshPathingFiles();

    private void OnRunSelectedPathingClick(object? sender, RoutedEventArgs e)
    {
        if (PathingFilesList.SelectedItem is not string relPath)
        {
            _logger.LogWarning("请先选择一条地图追踪路线 (.json)。");
            return;
        }
        var fullPath = Path.Combine(Global.Absolute("User"), "AutoPathing", relPath);
        // 在界面线程取得本次路线的选择，运行中更改只影响下一条路线。
        var travel = RouteTravelOptions.Selection(RouteTravel);
        // 仅在用户明确选择时为这条路线借用拾取触发器。进入任务后不再访问 UI。
        var scrollPick = PathingScrollPick.IsChecked == true;
        if (scrollPick && _engine.Config.AutoPickConfig is not { Enabled: true, Mode: AutoPickMode.Whitelist })
        {
            _logger.LogWarning("请在实时触发中开启自动拾取并选择白名单模式，或取消路线滚轮拾取。");
            return;
        }
        _engine.RunSoloTaskAsync($"地图追踪: {relPath}", async (rt, ct) =>
        {
            var task = BetterGenshinImpact.GameTask.AutoPathing.Model.PathingTask.BuildFromFilePath(fullPath);
            ct.ThrowIfCancellationRequested();
            using var route = scrollPick ? CancellationTokenSource.CreateLinkedTokenSource(ct) : null;
            using var pickup = route == null ? null : TaskTriggerDispatcher.Instance().AddTrigger("AutoPick",
                new AutoPickExternalConfig { ScrollPick = true, RouteCancellation = route.Token });
            try
            {
                await new PathExecutor(rt, _engine.Config, ct) { RouteHurryOnAvatar = travel }.Pathing(task);
            }
            finally
            {
                // 释放租约只能阻止新帧，仍在处理的帧也必须停止发送输入。
                route?.Cancel();
            }
        });
    }

    /// <summary>独立任务页的停止不转发给一条龙。</summary>
    private void OnStopSoloClick(object? sender, RoutedEventArgs e)
    {
        if (_engine.IsBusy && !Daily.Running) _engine.StopCurrentTask();
    }

    private void OnStopTaskClick(object? sender, RoutedEventArgs e)
    {
        if (!Daily.Running) { _engine.StopCurrentTask(); return; }
        try { Daily.RequestStop(); }
        catch (Exception ex) { DailyMessage(ex.Message); }
    }

    private void OnAutoFillPlayCoverPathClick(object? sender, RoutedEventArgs e)
    {
        var apps = _engine.DetectInstalledPlayCoverApps();
        if (apps.Count > 0)
        {
            PlayCoverPathBox.Text = apps[0];
            _logger.LogInformation("已自动填入 PlayCover 原神路径：{Path}", apps[0]);
        }
        else
        {
            _logger.LogWarning("未在默认 PlayCover 目录找到原神 .app。");
        }
    }

    private void OnSaveSettingsClick(object? sender, RoutedEventArgs e)
    {
        _engine.Config.GenshinStartConfig.InstallPath = PlayCoverPathBox.Text ?? string.Empty;
        _engine.SaveConfig();
        _logger.LogInformation("设置已保存。");
    }

    private void OnThemeChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (ThemeCombo is null || Application.Current is null) return;
        Application.Current.RequestedThemeVariant = ThemeCombo.SelectedIndex switch
        {
            1 => ThemeVariant.Dark,
            2 => ThemeVariant.Light,
            _ => ThemeVariant.Default,
        };
    }

    private void OnToggleLogClick(object? sender, RoutedEventArgs e)
    {
        LogDrawer.IsVisible = !LogDrawer.IsVisible;
    }

    private async void OnCopyLogClick(object? sender, RoutedEventArgs e)
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is null) return;
        var text = string.Join(Environment.NewLine,
            UiLogSink.Instance.Entries.Select(x => $"{x.Timestamp} {x.Level} {x.Message}"));
        await clipboard.SetTextAsync(text);
    }

    private void OnClearLogClick(object? sender, RoutedEventArgs e)
    {
        UiLogSink.Instance.Clear();
    }
}
