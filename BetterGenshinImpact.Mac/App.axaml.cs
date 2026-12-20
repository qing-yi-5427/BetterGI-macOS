using System;
using System.IO;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;
using BetterGenshinImpact.Mac.Services;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using BetterGenshinImpact.Mac.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BetterGenshinImpact;

/// <summary>
/// Avalonia Application entry for macOS. Also exposes BetterGI's static service locator
/// (<see cref="GetService{T}"/> and <see cref="GetLogger{T}"/>) expected by BetterGI core modules.
/// </summary>
public partial class App : Application
{
    public static IServiceProvider ServiceProvider { get; internal set; } = null!;

    public static T? GetService<T>() where T : class
        => ServiceProvider?.GetService<T>();

    public static object? GetService(Type type)
        => ServiceProvider?.GetService(type);

    public static ILogger<T> GetLogger<T>()
        => ServiceProvider?.GetService<ILogger<T>>()
           ?? LoggerFactory.Create(_ => { }).CreateLogger<T>();

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            UiLogSink.Instance.StartOnUiThread();
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var window = new MainWindow();
            var background = desktop.Args?.Contains("--background") == true;
            if (!background) desktop.MainWindow = window;
            var schedule = new NativeMenuItem(window.Daily.Next) { IsEnabled = false };
            var show = new NativeMenuItem("打开一条龙");
            var engine = ServiceProvider.GetRequiredService<MacEngineService>();
            var solo = new NativeMenuItem("打开独立任务");
            var stopSolo = new NativeMenuItem("停止独立任务") { IsEnabled = false };
            var stop = new NativeMenuItem("安全停止本轮") { IsEnabled = false };
            var exit = new NativeMenuItem("退出 BetterGI");
            var menu = new NativeMenu { Items = { schedule, show, stop, new NativeMenuItemSeparator(), solo, stopSolo, new NativeMenuItemSeparator(), exit } };
            using var icon = AssetLoader.Open(new Uri("avares://BetterGI.Mac/Assets/logo.png"));
            var tray = new TrayIcon { Icon = new WindowIcon(icon), Menu = menu, ToolTipText = "BetterGI", IsVisible = true };
            TrayIcon.SetIcons(this, new TrayIcons { tray });
            show.Click += (_, _) => window.ShowDaily();
            solo.Click += (_, _) => window.ShowSolo();
            stopSolo.Click += (_, _) => { if (engine.IsBusy) engine.StopCurrentTask(); };
            stop.Click += (_, _) =>
            {
                try { window.Daily.RequestStop(); }
                catch (IOException) { window.ShowDaily(); }
            };
            // 两种停止请求分别交给各自的执行器，清理完毕之前不退出宿主进程。
            void RefreshMenu()
            {
                schedule.Header = window.Daily.Running ? "一条龙运行中" : window.Daily.Next;
                stop.IsEnabled = window.Daily.Running;
                stopSolo.IsEnabled = engine.IsBusy;
                exit.IsEnabled = !window.Daily.Running && !engine.IsBusy;
            }
            window.Daily.Changed += RefreshMenu;
            engine.StateChanged += () => Dispatcher.UIThread.Post(RefreshMenu);
            window.Closing += (_, e) =>
            {
                if (e.CloseReason is WindowCloseReason.WindowClosing or WindowCloseReason.Undefined)
                {
                    e.Cancel = true;
                    window.Hide();
                }
            };
            desktop.ShutdownRequested += (_, e) =>
            {
                if (!window.Daily.Running && !engine.IsBusy) return;
                e.Cancel = true;
                if (engine.IsBusy) window.ShowSolo();
                else window.ShowDaily();
            };
            exit.Click += (_, _) => { if (!window.Daily.Running && !engine.IsBusy) desktop.Shutdown(); };
            desktop.Exit += (_, _) => tray.Dispose();
            if (this.TryGetFeature<IActivatableLifetime>() is { } lifetime)
                lifetime.Activated += (_, e) =>
                {
                    if (e.Kind == ActivationKind.Reopen) window.ShowDaily();
                };
            Dispatcher.UIThread.Post(() =>
            {
                window.Daily.Start();
                if (desktop.Args?.Contains("--daily") == true) window.ShowDaily();
            });
        }

        base.OnFrameworkInitializationCompleted();
    }
}
