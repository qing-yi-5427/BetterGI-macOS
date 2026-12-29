using System;
using System.IO;
using Avalonia;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Core.Mask;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Mac.Platform;
using BetterGenshinImpact.Mac.Services;
using BetterGenshinImpact.Service;
using BetterGenshinImpact.Service.Interface;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog;

namespace BetterGenshinImpact.Mac;

public static class Program
{
    [System.Runtime.InteropServices.DllImport("libSystem.B.dylib", EntryPoint = "_exit")]
    private static extern void ExitAfterCleanup(int status);

    [STAThread]
    public static int Main(string[] args)
    {
        var result = RunClient(args);
        // 当前依赖组合在 Darwin 的 __cxa_finalize_ranges 阶段会触发 SIGABRT。
        // 仅在应用正常退出、托盘和运行环境释放、日志落盘及实例锁归还后绕过原生退出钩子。
        if (result == 0 && OperatingSystem.IsMacOS()) ExitAfterCleanup(0);
        return result;
    }

    /// <summary>运行桌面应用。异常和非零退出码继续交由运行时报告。</summary>
    private static int RunClient(string[] args)
    {
        // 即使从多个入口同时打开，也只允许一个客户端持有定时计划。
        Directory.CreateDirectory(DailyClient.Root);
        using var instance = TryOwnClient();
        if (instance == null) return 0;

        MacClientStorage.Initialize(AppContext.BaseDirectory,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Library", "Application Support", "BetterGI"));
        var logDir = Global.Absolute("log");
        Directory.CreateDirectory(logDir);

        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .WriteTo.Console()
            .WriteTo.File(Path.Combine(logDir, "better-genshin-impact-.log"), rollingInterval: RollingInterval.Day)
            .WriteTo.Sink(UiLogSink.Instance)
            .CreateLogger();

        try
        {
            var services = new ServiceCollection();
            services.AddLogging(b =>
            {
                b.ClearProviders();
                b.AddSerilog(Log.Logger, dispose: false);
            });

            // Core services required by BetterGI engine & GameRuntimeService
            var configService = new ConfigService();
            var allConfig = configService.Get();
            allConfig.HardwareAccelerationConfig ??= new();
            // macOS uses Apple Silicon ONNX Runtime (CPU / CoreML); disable Windows DirectML
            allConfig.HardwareAccelerationConfig.InferenceDevice =
                BetterGenshinImpact.Core.Recognition.ONNX.InferenceDeviceType.Cpu;
            allConfig.PluginConfig ??= new();

            services.AddSingleton<IConfigService>(configService);
            services.AddSingleton(configService);
            services.AddSingleton(allConfig);
            // 主仓月卡、日切和秘境开放判断共用同一服务器时钟。
            var serverClock = new ServerTimeProvider(TimeProvider.System, allConfig);
            services.AddSingleton<IServerTimeProvider>(serverClock);
            ServerTimeHelper.Initialize(serverClock);
            services.AddSingleton(BetterGenshinImpact.Service.Instance.InstanceBootstrap.Current);
            services.AddSingleton(BetterGenshinImpact.Service.OverlayMetricsService.Instance);
            services.AddSingleton(BetterGenshinImpact.Service.WindowsNotificationSuppressionService.Instance);
            services.AddSingleton(BetterGenshinImpact.GameTask.I18n.GameTextService.Instance);
            services.AddSingleton<BetterGenshinImpact.Service.TaskStopService>();
            services.AddSingleton<BetterGenshinImpact.GameTask.TaskTriggerDispatcher>();

            // ONNX Runtime & Pluggable OCR (PP-OCRv6) + Teleport Factory
            var inferenceStartupStatus = BetterGenshinImpact.Core.Recognition.ONNX.InferenceRuntimeService.PrepareStartup(
                allConfig.HardwareAccelerationConfig, isMainInstance: true);
            services.AddSingleton(inferenceStartupStatus);
            var onnxRuntimeLoader = new BetterGenshinImpact.Core.Recognition.ONNX.OnnxRuntimeLoader(
                allConfig.HardwareAccelerationConfig, AppContext.BaseDirectory);
            services.AddSingleton(onnxRuntimeLoader);
            services.AddSingleton<BetterGenshinImpact.Core.Recognition.ONNX.IOnnxRuntimeSelection>(onnxRuntimeLoader);
            services.AddSingleton<BetterGenshinImpact.Core.Recognition.ONNX.IInferenceDeviceDiscovery, BetterGenshinImpact.Core.Recognition.ONNX.InferenceDeviceDiscovery>();
            services.AddSingleton<BetterGenshinImpact.Core.Recognition.ONNX.IInferenceBenchmarkLeaseProvider>(sp =>
                new BetterGenshinImpact.Core.Recognition.ONNX.InferenceBenchmarkCoordinator(
                    BetterGenshinImpact.GameTask.Common.TaskControl.TaskSemaphore,
                    () => sp.GetRequiredService<BetterGenshinImpact.GameTask.TaskTriggerDispatcher>().PauseForInference()));
            services.AddSingleton<BetterGenshinImpact.Core.Recognition.ONNX.InferenceModelDiagnostics>();
            services.AddSingleton<BetterGenshinImpact.Core.Recognition.ONNX.IInferenceModelDiagnostics>(
                sp => sp.GetRequiredService<BetterGenshinImpact.Core.Recognition.ONNX.InferenceModelDiagnostics>());
            services.AddSingleton<BetterGenshinImpact.Core.Recognition.ONNX.InferenceRuntimeService>();
            services.AddSingleton<BetterGenshinImpact.Core.Recognition.ONNX.BgiOnnxFactory>();
            services.AddTransient(sp => sp.GetRequiredService<BetterGenshinImpact.Core.Recognition.ONNX.BgiOnnxFactory>().ForCurrentRuntime());

            var pluggables = new BetterGenshinImpact.Core.Plugins.Pluggables.PluggableRegistry(
                [typeof(App).Assembly], allConfig.PluginConfig);
            services.AddSingleton(pluggables);
            pluggables.RegisterProxies(services);
            services.AddSingleton<BetterGenshinImpact.Core.Recognition.OCR.OcrFactory>();

            services.AddSingleton<IMaskWindowDrawingBoard, NoOpMaskWindowDrawingBoard>();
            services.AddSingleton<IMaskWindowMapState, NoOpMaskWindowMapState>();
            services.AddSingleton<IMaskWindowHost, NoOpMaskWindowHost>();
            services.AddSingleton<IGameRuntimeProvider, MacRuntimeProvider>();
            services.AddSingleton<GameRuntimeService>();
            services.AddSingleton<MacHotkeyService>();
            services.AddSingleton<MacEngineService>();

            // 正常退出时先释放运行环境和推理会话，再结束日志服务。
            using var provider = services.BuildServiceProvider();
            App.ServiceProvider = provider;

            var logger = App.GetLogger<MacEngineService>();
            logger.LogInformation("BetterGI for macOS (PlayCover Edition) 启动中...");

            // Initialize ONNX Runtime (CPU) before any triggers or OCR run
            var inferenceRuntime = App.ServiceProvider.GetRequiredService<BetterGenshinImpact.Core.Recognition.ONNX.InferenceRuntimeService>();
            inferenceRuntime.InitializeAsync().GetAwaiter().GetResult();
            _ = BetterGenshinImpact.Core.Recognition.OCR.OcrFactory.Paddle;
            logger.LogInformation("ONNX 推理运行时与 PP-OCRv6 初始化完成（Apple Silicon CPU）。");

            MacStartupDisplay.Prepare();
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "BetterGI macOS 发生未处理异常");
            throw;
        }
        finally
        {
            Log.CloseAndFlush();
        }
    }

    /// <summary>进程结束时由系统释放文件锁，重启无需清理标记。</summary>
    private static FileStream? TryOwnClient()
    {
        try { return File.Open(Path.Combine(DailyClient.Root, "client.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException) { return null; }
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
