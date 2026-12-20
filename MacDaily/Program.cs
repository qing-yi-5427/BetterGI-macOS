using BetterGenshinImpact;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Mask;
using BetterGenshinImpact.Core.Recognition.ONNX;
using BetterGenshinImpact.Core.Recognition.OCR;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.Model;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using BetterGenshinImpact.GameTask.AutoFight.Model;
using BetterGenshinImpact.Mac.Platform;
using BetterGenshinImpact.Service;
using BetterGenshinImpact.Service.Interface;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using OpenCvSharp;
using Vanara.PInvoke;
using System.Reflection;
using System.Text.Json;
/// <summary>独立加载助手组件。所有触发器复测使用纯记录输入通道。</summary>
internal static partial class Lab {
 static string root=Environment.GetEnvironmentVariable("BGI_STATE") ?? throw new InvalidOperationException("缺少一条龙运行目录");
 static AllConfig cfg=null!;
 static Dry dry=new();
 static BgiMacWindowInfo w;
 static GameRuntime game=null!;
 /// <summary>检测应用与窗口前台状态，防止向切换后的应用发送输入。</summary>
 static void Guard(){
   if(!game.Window.IsForeground||!game.Window.IsAlive||game.Window.IsMinimized||
     MacNative.bgi_mac_find_genshin_window(null,out var now)==0||!SameContent(w,now)||
     MacNative.bgi_mac_has_accessibility_permission()==0)throw new Exception("window changed");
 }
 /// <summary>用复制的配置和助手资源构建本地服务。</summary>
 static ServiceProvider Init() {
   Global.StartUpPath=Environment.CurrentDirectory;
   var services=new ServiceCollection();
   services.AddLogging(b=>b.AddSimpleConsole().AddFilter("BetterGenshinImpact.GameTask.AutoDomain",Microsoft.Extensions.Logging.LogLevel.Information).SetMinimumLevel(Microsoft.Extensions.Logging.LogLevel.Warning));
   var configService=new ConfigService();
   var allConfig=cfg=configService.Get();
   // 与主仓共用国服日切和秘境开放时间计算。
   var serverClock=new BetterGenshinImpact.Helpers.ServerTimeProvider(TimeProvider.System,allConfig);
   services.AddSingleton<BetterGenshinImpact.Helpers.IServerTimeProvider>(serverClock);
   BetterGenshinImpact.Helpers.ServerTimeHelper.Initialize(serverClock);
   allConfig.HardwareAccelerationConfig ??=new();
   allConfig.HardwareAccelerationConfig.InferenceDevice=InferenceDeviceType.Cpu;
   allConfig.PluginConfig ??=new();
   services.AddSingleton<IConfigService>(configService);
   services.AddSingleton(configService);
   services.AddSingleton(allConfig);
   services.AddSingleton(BetterGenshinImpact.GameTask.I18n.GameTextService.Instance);
   services.AddSingleton<BetterGenshinImpact.Service.OverlayMetricsService>(BetterGenshinImpact.Service.OverlayMetricsService.Instance);
   services.AddSingleton<BetterGenshinImpact.Service.TaskStopService>();
   services.AddSingleton<BetterGenshinImpact.GameTask.TaskTriggerDispatcher>();
            var inferenceStartupStatus = BetterGenshinImpact.Core.Recognition.ONNX.InferenceRuntimeService.PrepareStartup(
                allConfig.HardwareAccelerationConfig, isMainInstance: true);
            services.AddSingleton(inferenceStartupStatus);
            var onnxRuntimeLoader = new BetterGenshinImpact.Core.Recognition.ONNX.OnnxRuntimeLoader(
                allConfig.HardwareAccelerationConfig, Environment.GetEnvironmentVariable("DYLD_LIBRARY_PATH")!);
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
            services.AddTransient(sp => (BgiOnnxSessionFactory)Activator.CreateInstance(typeof(BgiOnnxSessionFactory), BindingFlags.NonPublic|BindingFlags.Instance,null,[NullLogger<BgiOnnxFactory>.Instance, sp.GetRequiredService<InferenceRuntimeService>().Current],null)!);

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
   var sp=services.BuildServiceProvider();
   typeof(App).GetProperty("ServiceProvider")!.SetValue(null,sp);
   sp.GetRequiredService<InferenceRuntimeService>().InitializeAsync().GetAwaiter().GetResult();
   return sp;
 }
 /// <summary>以当前国服游戏窗口尺寸约束各项测试。</summary>
 [System.Runtime.InteropServices.DllImport("libSystem.B.dylib",EntryPoint="_exit")]
 static extern void ExitAfterCleanup(int status);
 /// <summary>正常清理完成后退出，避免原生推理库在进程终止时重复析构。</summary>
 static int Main(string[] args) {
   var result=Run(args);
   Console.Out.Flush();
   Console.Error.Flush();
   if(result==0 && OperatingSystem.IsMacOS())ExitAfterCleanup(0);
   return result;
 }
 /// <summary>独立执行一项任务或离线测试。</summary>
 static int Run(string[] args) {
  try {
   // 离线检查不连接游戏、不发送按键，也不读用户队伍。
   if(args is ["--self-test"]){
     TestViewport();
     MailTest();
     Need(Capacity(39,20,0)==0 && Capacity(200,0,2)==2, "树脂保留量校验失败");
     Console.WriteLine("离线检查通过");
     return 0;
   }
   if(MacNative.bgi_mac_find_genshin_window(null,out w)==0||w.BundleId!="com.miHoYo.Yuanshen"||w.WindowTitle!="原神")return 2;
   using var sp=Init();
   using var win=new MacGameWindow((nint)w.WindowId);
   if(!IsGameContent(w)){Console.WriteLine("等待可见的 16:9 原神内容区域");return 3;}
   using var cap=new DailyCapture(w);
   var board=new NoOpMaskWindowDrawingBoard();
   var info=new SystemInfo(DailyCapture.Viewport,board);
   Console.WriteLine($"screen={info.DisplaySize} size={info.GameScreenSize.Width}x{info.GameScreenSize.Height} scale={info.DpiScale} foreground={win.IsForeground}");
   Console.WriteLine($"窗口内容 {w.Width}×{w.Height-w.ContentOffsetY}，屏幕缩放 {w.BackingScale}");
   cap.Start(win.Handle);
   InputHub.Attach(dry);
   using var runtime=game=new GameRuntime(GameRuntimeKind.Win32Window,win,cap,dry,info,board,new NoOpMaskWindowMapState());
   using var frame=cap.Capture();
   if(frame==null)return 3;
   Console.WriteLine($"owner={win.ProcessName} activeProcess={SystemControl.GetActiveProcessName()} operable={BetterGenshinImpact.GameTask.Common.GameRuntimeExtensions.IsOperable(game)}");
   if(args.Length==2 && args[0]=="daily"){
       if(!win.IsForeground)return 2;
       Guard();
       using var input=new MacInputBackend((nint)w.WindowId,MapInput);
       InputHub.Attach(input);
       try {return Go(args[1],input);} finally{input.ReleaseAll();InputHub.Attach(dry);}
   }
   return 12;
  }catch(Exception e){Console.Error.WriteLine(e.Message);return 10;}
  finally {if(args is not ["--self-test"])Microsoft.ML.OnnxRuntime.OrtEnv.Instance().Dispose();}
 }
}
