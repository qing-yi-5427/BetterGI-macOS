using BetterGenshinImpact.GameTask.AutoPathing.Model;
using Avalonia;
using BetterGenshinImpact.GameTask.AutoPathing;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Skia;
using BetterGenshinImpact.GameTask;
using Avalonia.Interactivity;
using FluentAvalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BetterGenshinImpact;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Mask;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.GameTask.Model;
using BetterGenshinImpact.GameTask.AutoArtifactSalvage;
using BetterGenshinImpact.GameTask.AutoDomain;
using BetterGenshinImpact.GameTask.I18n;
using BetterGenshinImpact.GameTask.AutoFight;
using BetterGenshinImpact.GameTask.AutoFight.Script;
using BetterGenshinImpact.GameTask.AutoGeniusInvokation;
using BetterGenshinImpact.GameTask.AutoMusicGame;
using BetterGenshinImpact.GameTask.Common.Job;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.GameTask.SoloTask.Execution;
using BetterGenshinImpact.GameTask.UseRedeemCode;
using BetterGenshinImpact.Mac.Platform;
using BetterGenshinImpact.Mac.Services;
using BetterGenshinImpact.Mac.Views;
using Microsoft.Extensions.DependencyInjection;

// 只装载控件、构造参数与临时配置。整个测试没有输入后端，不连接游戏或模型。
var appPath = Path.GetFullPath(args.Single());
var packagedDecks = Path.GetFullPath(Path.Combine(appPath, "../Resources/Defaults/User/AutoGeniusInvokation"));
var priorDirectory = Directory.GetCurrentDirectory();
var scratch = Directory.CreateTempSubdirectory("bettergi-storage-");
MacClientStorage.Initialize(appPath, scratch.FullName);
var sentinel = Global.Absolute(@"User\config.json");
File.WriteAllText(sentinel, "{}");
MacClientStorage.Initialize(appPath, scratch.FullName);
if (File.ReadAllText(sentinel) != "{}" || !sentinel.StartsWith(scratch.FullName + "/") ||
    !Global.Absolute("log").StartsWith(scratch.FullName + "/") ||
    !Global.Absolute("Assets").StartsWith(appPath + "/"))
    throw new InvalidOperationException("客户端数据和资源路径检查失败");
AppBuilder.Configure<Application>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
Application.Current!.Styles.Add(new FluentAvaloniaTheme());
var config = new AllConfig();
// BaseTaskParam 从进程全局取游戏语言。仅注入测试对象，避免读取或写回真实配置。
typeof(BetterGenshinImpact.Service.ConfigService).GetProperty("Config")!.SetValue(null, config);
App.ServiceProvider = new ServiceCollection().AddLogging().AddSingleton(config).AddSingleton(GameTextService.Instance).BuildServiceProvider();
var file = Path.Combine(scratch.FullName, "solo.json");
var settings = new MacSoloSettings(file);
var checkedCount = 0;

void Check(bool condition, string label)
{
    if (!condition) throw new Exception(label);
    checkedCount++;
}

void Reject(Action action, string name)
{
    try { action(); }
    catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException) { checkedCount++; return; }
    throw new Exception("校验未生效 " + name);
}

try
{
    // 加载真实路线所用的字段名。移动方式丢失会导致赶路技能始终无法触发。
    var routeJson = """
        {"info":{"bgi_version":"0.40.0"}, "positions":[
            {"move_mode":"dash","action_params":"a"},
            {"moveMode":"run","actionParams":"b"},
            {}, // 默认步行
        ]}
        """;
    var parsedRoute = PathingTask.BuildFromJson(routeJson);
    Check(parsedRoute.Info.BgiVersion == "0.40.0", "识别主仓路线版本");
    Check(parsedRoute.Positions[0] is { MoveMode: "dash", ActionParams: "a" }, "读取主仓移动方式及动作参数");
    Check(parsedRoute.Positions[1] is { MoveMode: "run", ActionParams: "b" }, "读取旧版移动方式及动作参数");
    Check(parsedRoute.Positions[2].MoveMode == "walk", "未指定时采用步行");
    var savedRoute = System.Text.Json.JsonSerializer.Serialize(parsedRoute, PathRecorder.JsonOptions);
    Check(savedRoute.Contains("\"move_mode\"") && !savedRoute.Contains("\"moveMode\""), "仅写入主仓字段");
    // 手动赶路选择必须跟随主仓，且不跨窗口启用。
    var travel = new ComboBox();
    RouteTravelOptions.Initialize(travel);
    Check(RouteTravelOptions.Selection(travel) == "", "普通移动默认不放技能");
    foreach (var name in new[] { "自动", "安娜丝塔夏" })
    {
        travel.SelectedItem = name;
        Check(RouteTravelOptions.Selection(travel) == name, "赶路角色选择 " + name);
    }
    travel.SelectedIndex = -1;
    Check(RouteTravelOptions.Selection(travel) == "", "取消赶路角色");
    var another = new ComboBox();
    RouteTravelOptions.Initialize(another);
    Check(another.SelectedIndex == 0, "新窗口不沿用手动赶路");
    Check(PathExecutor.ClassifyAnastasyaIcon(.86, .23) == PathExecutor.AnastasyaESkillIconState.Normal, "赶路普通图标");
    Check(PathExecutor.ClassifyAnastasyaIcon(.35, .93) == PathExecutor.AnastasyaESkillIconState.Transformed, "赶路变身图标");
    foreach (var (normal, transformed) in new[] { (.7, .3), (.8, .8), (double.NaN, .9), (.2, double.PositiveInfinity) })
        Check(PathExecutor.ClassifyAnastasyaIcon(normal, transformed) == PathExecutor.AnastasyaESkillIconState.Unknown, "不明确图标不切换");
    var cards = MacSoloCatalog.Create(config);
    var plans = new List<MacSoloPlan>();
    Check(cards.Length == 19, "卡片数");
    foreach (var card in cards)
    {
        Console.WriteLine("检查 " + card.Id);
        var v = card.Fields.ToDictionary(f => f.Key, f => f.Initial);
        if (card.Id == "auto_combo_build")
        {
            v["endpoint"] = "http://127.0.0.1:8080"; v["key"] = "secret-test"; v["model"] = "offline";
            Reject(() => MacSoloPlan.Create(card, v, config, true), "没有行为树");
        }
        if (card.Id == "redeem_code") v["codes"] = "DEMO123\n demo123 \r\nXYZ789";
        var plan = MacSoloPlan.Create(card, v, config);
        plans.Add(plan);
        Check(plan.Task.TaskId == card.Id && plan.Task.ParamType.IsInstanceOfType(plan.Parameter), "任务映射");
        settings.Save(card, v);
        if (v.TryGetValue("resin", out var original))
        {
            foreach (var tier in card.Fields.Single(f => f.Key == "resin").Choices!)
            {
                v["resin"] = tier;
                Check(MacSoloPlan.Create(card,v,config).Task.TaskId == card.Id, "树脂档位");
            }
            v["resin"] = original;
        }
        switch (card.Id)
        {
            case "auto_domain":
                var param = (AutoDomainParam)plan.Parameter;
                Check(param.ResinUsage.RunCount == 1 && !param.ResinUsage.Allowed.Condensed && !param.AutoArtifactSalvage, "树脂上限");
                v["domain"] = MacSoloCatalog.Stock;
                Reject(() => MacSoloPlan.Create(card,v,config), "未选择材料不能刷");
                v["material"] = DomainCatalog.Items.First().Name;
                v["stock"] = "56"; v["fallback"] = DomainCatalog.Dungeons.First(d => d.Kind == "圣遗物").Name;
                v["rounds"] = "3";
                var stock = (AutoDomainParam)MacSoloPlan.Create(card,v,config).Parameter;
                Check(stock.TrainingGuideCalculateRunsEnabled && stock.TrainingTargetsJson!.Contains("56") &&
                    stock.TrainingGuideFallbackDomainName == v["fallback"] && stock.DomainRoundNum == 3, "指定库存目标和备选秘境");
                foreach (var dungeon in DomainCatalog.Dungeons)
                {
                    v["domain"] = dungeon.Name;
                    var fixedDomain = (AutoDomainParam)MacSoloPlan.Create(card,v,config).Parameter;
                    Check(fixedDomain.DomainName == dungeon.Name && fixedDomain.TrainingTargetsJson == null &&
                        fixedDomain.TrainingGuideFallbackDomainName == "", "手动秘境不能继承培养目标");
                }
                v["domain"] = MacSoloCatalog.CurrentGate;
                Check(((AutoDomainParam)MacSoloPlan.Create(card,v,config).Parameter).DomainName == "", "原地开始");
                v["rounds"] = "0";
                Reject(() => MacSoloPlan.Create(card,v,config), "零次");
                v["rounds"] = "2"; v["strategy"] = "../missing";
                Reject(() => MacSoloPlan.Create(card,v,config), "策略白名单");
                break;
            case "auto_fishing":
                v["cast"] = "30"; v["timeout"] = "20";
                Reject(() => MacSoloPlan.Create(card,v,config), "抛竿超时");
                break;
            case "auto_artifact_salvage":
                Check(plan.Parameter is AutoArtifactSalvageTaskParam { Star: 1, JavaScript: null }, "默认不含五星");
                v["five"] = "true";
                Reject(() => MacSoloPlan.Create(card,v,config), "缺少五星规则");
                v["script"] = "Output = false";
                Check(MacSoloPlan.Create(card,v,config).Parameter is AutoArtifactSalvageTaskParam { RecognitionFailurePolicy: RecognitionFailurePolicy.Abort }, "识别失败停止");
                break;
            case "auto_music_game":
                v["mode"] = "整张专辑";
                var album = MacSoloPlan.Create(card,v,config);
                Check(album.Task.TaskId == "auto_album" && album.Config.AutoMusicGameConfig.UseCapturePipeline
                    && !ReferenceEquals(album.Config.AutoMusicGameConfig, config.AutoMusicGameConfig), "专辑及隔离配置");
                Check(!album.Config.AutoMusicGameConfig.UseClassicColors && album.Config.AutoMusicGameConfig.TrackLimit == 0, "默认样式和曲目范围");
                v["theme"] = "疏影引蝶映梅红"; v["tracks"] = "1";
                var shortAlbum = MacSoloPlan.Create(card, v, config);
                Check(shortAlbum.Config.AutoMusicGameConfig.UseClassicColors && shortAlbum.Config.AutoMusicGameConfig.TrackLimit == 1, "自定义主题和曲目数量");
                plans.Add(album);
                break;
            case "redeem_code":
                Check(((UseRedemptionCodeParam)plan.Parameter).Codes.Count == 2, "去重");
                v["codes"] = "意外内容";
                Reject(() => MacSoloPlan.Create(card,v,config), "格式");
                break;
            case "auto_combo_build":
                Check(plan.Config.AutoComboBuildConfig.ApiKey == "secret-test" && config.AutoComboBuildConfig.ApiKey != "secret-test", "密钥隔离");
                v["provider"] = "发鱼站";
                Check(MacSoloPlan.Create(card,v,config).Config.AutoComboBuildConfig.ApiKey == "", "切换服务");
                break;
        }
    }
    // 使用与客户端相同的描述符和工厂，捕获器保持未启动，输入后端拒绝任何操作。
    var fake = new OfflineWindow();
    var mask = new NoOpMaskWindowDrawingBoard();
    using var runtime = new GameRuntime(GameRuntimeKind.Win32Window, fake, new ScreenCaptureKitGameCapture(),
        new NoInput(), new SystemInfo(fake.Viewport, mask), mask, new NoOpMaskWindowMapState());
    Check(GameTaskManager.CreateTriggers(runtime,config).Count > 0, "构造截屏触发器");
    InputFeedbackReplay.Verify(runtime, config, Check);
    ScrollPickReplay.Verify(runtime, Check);
    foreach (var plan in plans)
    {
        Console.WriteLine("构造 " + plan.Task.TaskId);
        var instance = plan.Task.CreateTask(App.ServiceProvider, runtime, plan.Config);
        Check(instance.GetType() == plan.Task.TaskType, "主仓任务工厂");
    }
    // 测试主仓实际解析器以及 macOS 的 V8 运行库。仅在合成样本上判断，不操作背包。
    var fightPlan = plans.Single(p => p.Parameter is AutoFightParam);
    Check(CombatScriptParser.ReadAndParse(((AutoFightParam)fightPlan.Parameter).CombatStrategyPath) != null, "解析本地战斗包");
    var duel = plans.Single(p => p.Parameter is GeniusInvokationTaskParam);
    var controller = new GeniusInvokationControl(runtime,duel.Config);
    foreach (var deck in cards[0].Fields.Single(f => f.Key == "deck").Choices!)
    {
        var script = File.ReadAllText(Directory.Exists(packagedDecks)
            ? Global.Absolute("User/AutoGeniusInvokation/" + deck)
            : Path.Combine(appPath, "User/AutoGeniusInvokation", deck));
        Check(ScriptParser.Parse(runtime,duel.Config,controller,script) != null, "解析牌组 " + deck);
    }
    Check(RecognitionAssets.Get("AutoGeniusInvokation", "ConfirmButton", runtime.SystemInfo) != null, "牌组子目录模板");
    const string slots = "角色1=甲|水\n角色2=乙|风\n角色3=丙|风\n甲 使用 技能2";
    Check(MacSoloPlan.ArrangeDeck(slots, "312") == "角色2=甲|水\n角色3=乙|风\n角色1=丙|风\n甲 使用 技能2", "变更牌位不改行动");
    Reject(() => MacSoloPlan.ArrangeDeck(slots, "111"), "不接受重复牌位");
    Reject(() => MacSoloPlan.ArrangeDeck("角色1=甲", "132"), "不完整牌组");
    Check(GoToCraftingBenchTask.SafeCraftCount(199, 0, 140, 5) == 0, "指定数量仍保留树脂");
    Check(GoToCraftingBenchTask.SafeCraftCount(200, 0, 140, 5) == 1, "保留值恰好等于余量");
    Check(GoToCraftingBenchTask.SafeCraftCount(200, 4, 0, 3) == 1, "浓缩数量上限");
    Check(GoToCraftingBenchTask.SafeCraftCount(200, 0, 0, 1) == 1, "合成份数上限");
    Reject(() => GoToCraftingBenchTask.SafeCraftCount(-1, 0, 0, 1), "缺少原粹读数");
    Reject(() => GoToCraftingBenchTask.SafeCraftCount(100, -1, 0, 1), "缺少浓缩读数");
    using (var image = new OpenCvSharp.Mat(1080, 1920, OpenCvSharp.MatType.CV_8UC3, OpenCvSharp.Scalar.All(0)))
    {
        void Paint(int y, OpenCvSharp.Scalar color) => OpenCvSharp.Cv2.Rectangle(image, new OpenCvSharp.Rect(390, y, 60, 2), color, -1);
        Paint(903, new(65,190,235));
        Check(PlayCoverMusic.Note(image,418) == 0, "上方金色余光不触发");
        Paint(913, new(65,190,235));
        Check(PlayCoverMusic.Note(image,418) == 1, "判定线金色短音");
        Paint(903, new(239,115,158));
        Check(PlayCoverMusic.Note(image,418) == 2, "长音头部优先");
        Paint(903, new(12,55,88));
        Paint(913, new(240,150,190));
        Check(PlayCoverMusic.Note(image,418) == 3, "长音持续发光");
    }
    using (var table = new OpenCvSharp.Mat(1080,1920,OpenCvSharp.MatType.CV_8UC1,OpenCvSharp.Scalar.All(108)))
    {
        Check(!MacSoloScene.HasExpandedHand(table), "手牌收起时不拖牌");
        OpenCvSharp.Cv2.Rectangle(table, new OpenCvSharp.Rect(1100,907,90,66), OpenCvSharp.Scalar.All(246), -1);
        Check(MacSoloScene.HasExpandedHand(table), "展开牌面覆盖桌面空隙");
    }
    using (var rack = new OpenCvSharp.Mat(1080,1920,OpenCvSharp.MatType.CV_8UC3, OpenCvSharp.Scalar.All(100)))
    {
        Check(MacSoloScene.FoldedCardCount(rack) == null, "无边框不推测手牌数");
        foreach (var count in Enumerable.Range(1,10))
        {
            rack.SetTo(OpenCvSharp.Scalar.All(100));
            var x = 960 + (int)Math.Round((count + 1) * 42.5);
            var frameColor = new OpenCvSharp.Scalar(170,213,230);
            OpenCvSharp.Cv2.Line(rack, 960, 973, x, 973, frameColor, 5);
            OpenCvSharp.Cv2.Line(rack, x, 973, x, 1025, frameColor, 5);
            Check(MacSoloScene.FoldedCardCount(rack) == count, $"校正 {count} 张牌");
        }
    }
    int reads = 0;
    Check(MacGameWindow.CheckOwner(45, () => ++reads == 1 ? null : 45) && reads == 2, "短暂未取得窗口后恢复");
    reads = 0;
    Check(!MacGameWindow.CheckOwner(45, () => ++reads == 1 ? 46 : 45) && reads == 1, "窗口被其他进程复用立即停止");
    reads = 0;
    Check(!MacGameWindow.CheckOwner(45, () => { reads++; return null; }) && reads == 4, "持续丢失窗口停止");
    Check(AutoFightTask.IsYellow(240, 226, 114), "PlayCover 实测编队黄条");
    Check(AutoFightTask.IsYellow(255, 225, 85), "原始编队进度色");
    Check(!AutoFightTask.IsYellow(255, 255, 255) && !AutoFightTask.IsYellow(245, 194, 90) &&
          !AutoFightTask.IsYellow(201, 222, 114) && !AutoFightTask.IsYellow(230, 212, 130), "编队进度条排除白色、橙色和浅色背景");
    string[] demoTeam = ["琴", "砂糖", "莫娜", "迪卢克"];
    var scriptInput = System.Text.Json.JsonSerializer.Serialize(new
    {
        File = "sample.txt", Slots = demoTeam, Strategy = string.Join("\n", demoTeam.Select(name => name + " e"))
    });
    var teamScript = DailyTeamScript.Parse(scriptInput);
    var regular = CombatScriptParser.ParseContext("琴 e");
    var autoScripts = new CombatScriptBag(regular) { DailyTeam = teamScript };
    Check(autoScripts.SelectCombatScript(demoTeam.Reverse().ToArray()).Script == teamScript, "仅按整队匹配一条龙战斗配置");
    Check(autoScripts.SelectCombatScript(["琴","砂糖","莫娜","钟离"]).Script == regular, "部分重合不得命中一条龙战斗配置");
    Reject(() => DailyTeamScript.Parse(scriptInput.Replace("sample.txt", "../sample.txt")), "一条龙队伍名称越界");
    Reject(() => DailyTeamScript.Parse(scriptInput.Replace(" e", " invalid_command")), "无效战斗配置");
    var preview = BetterGenshinImpact.ViewModel.Windows.AutoComboTreeViewModel.Instance;
    preview.LatestTreeAscii = preview.LatestFallbackTreeAscii = "preview";
    BetterGenshinImpact.ViewModel.Windows.AutoComboTreeViewModel.Instance.Clear();
    Check(preview.LatestTreeAscii == null && preview.LatestFallbackTreeAscii == null, "连招重新构建前清理主树和兜底树");
    var skillVm = BetterGenshinImpact.ViewModel.Windows.ESkillClassifyViewModel.Instance;
    int updates = 0;
    System.ComponentModel.PropertyChangedEventHandler changed = (_, e) => { if (e.PropertyName == "Result") updates++; };
    skillVm.PropertyChanged += changed;
    skillVm.Result = new();
    skillVm.Clear();
    skillVm.PropertyChanged -= changed;
    Check(updates == 2 && skillVm.Result == null, "连招可订阅和清除技能状态");
    var lane = new PlayCoverMusic.Lane();
    Check(lane.Update(2,1000,false) && lane.Held, "长音按下");
    Check(!lane.Update(0,1120,false) && lane.Held, "长音首段白光");
    Check(!lane.Update(3,1400,false) && !lane.Update(3,4400,false) && lane.Held, "持续长按");
    Check(!lane.Update(0,4420,false) && lane.Update(0,4460,false) && !lane.Held, "长音消失后释放");
    Check(lane.Update(1,4800,false) && !lane.Update(1,4830,false) && lane.Update(0,4890,false) && !lane.Held, "短音单次触发");

    var artifact = new ArtifactStat("样本",new ArtifactAffix(ArtifactAffixType.ATK,10),[],3);
    Check(Task.Run(() => AutoArtifactSalvageTask.IsMatchJavaScript(artifact, "Output = ArtifactStat.Level === 3")).GetAwaiter().GetResult(), "五星脚本匹配");
    Check(!Task.Run(() => AutoArtifactSalvageTask.IsMatchJavaScript(artifact, "Output = false")).GetAwaiter().GetResult(), "五星脚本不匹配");
    Check(plans.Select(p => p.Task.TaskId).Distinct().Count() == 20, "任务覆盖");
    Check(!File.ReadAllText(file).Contains("secret-test") && !File.ReadAllText(file).Contains("DEMO123"), "临时输入不落盘");
    Check(MacEngineService.Describe(new() { Outcome = SoloTaskRunOutcome.Completed, TaskResult = (SoloTaskResult<NoData>)SoloTaskResult.Partial("a","b") }) == "部分完成 · b", "部分完成");
    Check(MacEngineService.Describe(new() { Outcome = SoloTaskRunOutcome.Cancelled }) == "已停止", "已停止");
    Check(MacEngineService.Describe(new() { Outcome = SoloTaskRunOutcome.Completed }).Contains("未核实"), "结束未核实");

    // 无活动显示器时等待，已就绪的显示器不请求唤醒；迟到的虚拟显示器同样适用。
    var waits = 0;
    var wakes = 0;
    MacStartupDisplay.WaitForScreen(() => true, () => true, () => wakes++, _ => waits++);
    Check(waits == 0 && wakes == 0, "正常启动不改变电源状态");
    MacStartupDisplay.WaitForScreen(() => waits >= 4, () => waits >= 1, () => wakes++, _ => waits++);
    Check(waits == 4 && wakes == 1, "设备休眠时最多唤醒一次");
    waits = wakes = 0;
    MacStartupDisplay.WaitForScreen(() => waits >= 2, () => false, () => wakes++, _ => waits++);
    Check(waits == 2 && wakes == 0, "没有接入显示器时不请求唤醒");

    // 同样的逻辑坐标应被映射到真实内容区，Retina、普通屏、负原点副屏一致。
    foreach (var scale in new[] { 1d, 2d })
    {
        var info = new BgiMacWindowInfo { X = -1300, Y = 10, Width = 1280, Height = 748, ContentOffsetY = 28, BackingScale = scale };
        Check(MacGameWindow.MapPoint(info,960,540) == (-660d,398d), "屏幕坐标");
        Reject(() => MacGameWindow.MapPoint(info,1920,1080), "边界");
        info.Height = 900;
        Reject(() => MacGameWindow.MapPoint(info,1,1), "窗口变化");
    }

    // 真实 Avalonia 控件，执行入口仅记录计划。
    var calls = new List<string>();
    var busy = false;
    var panel = new SoloPanel(config, settings, plan => { calls.Add(plan.Task.TaskId); return Task.FromResult("离线"); }, () => busy);
    var window = new Window { Width = 624, Height = 720, Content = new ScrollViewer { Content = panel } };
    window.Show();
    Dispatcher.UIThread.RunJobs();
    var capture = Environment.GetEnvironmentVariable("SOLO_PREVIEW");
    if (!string.IsNullOrWhiteSpace(capture)) window.CaptureRenderedFrame()!.Save(capture);
    var controls = panel.GetVisualDescendants().OfType<Control>().ToArray();
    T ById<T>(string id) where T : Control => controls.OfType<T>().Single(c => AutomationProperties.GetAutomationId(c) == id);
    void Click(string id)
    {
        ById<Button>(id).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }
    Check(panel.Children.Count == 21, "控件加载 " + string.Join(" ", panel.Children.OfType<TextBlock>().Select(t => t.Text)));
    foreach (var card in cards)
    {
        Click("Expand_" + card.Id);
        Check(ById<Button>("Run_" + card.Id).IsEnabled, card.Id);
        var row = ById<Border>("Solo_" + card.Id);
        Check(row.Bounds.Width > 500 && row.Bounds.Height > 65, "布局 " + card.Id);
        foreach (var field in card.Fields.Where(f => f.Kind == SoloInput.Options))
            Check(ById<ComboBox>(card.Id + "_" + field.Key).SelectedIndex >= 0, card.Id + field.Key);
        Click("Expand_" + card.Id);
    }
    // 取消确认时不会把会消耗资源的任务交给执行器。
    if (!string.IsNullOrWhiteSpace(capture))
    {
        var search = controls.OfType<TextBox>().Single(t => t.Watermark == "搜索独立任务");
        search.Text = "自动秘境";
        Dispatcher.UIThread.RunJobs();
        Click("Expand_auto_domain");
        ById<ComboBox>("auto_domain_domain").SelectedItem = MacSoloCatalog.Stock;
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame()!.Save(Path.ChangeExtension(capture, "domain.png"));
        ById<ComboBox>("auto_domain_domain").SelectedIndex = 0;
        Click("Expand_auto_domain");
        search.Text = "";
        Dispatcher.UIThread.RunJobs();
    }
    Click("Run_auto_artifact_salvage");
    Check(window.OwnedWindows.Count == 1, "确认分解");
    window.OwnedWindows.Single().Close(false);
    Dispatcher.UIThread.RunJobs();
    Check(calls.Count == 0, "拒绝不可撤销操作");
    Click("Expand_auto_domain");
    ById<TextBox>("auto_domain_rounds").Text = "3";
    Click("Save_auto_domain");
    Check(settings.Load()["auto_domain"]["rounds"] == "3", "编辑并保存");
    var filter = controls.OfType<TextBox>().Single(t => t.Watermark == "搜索独立任务");
    filter.Text = "烹饪";
    Dispatcher.UIThread.RunJobs();
    Check(panel.Children.OfType<Border>().Count(b => b.IsVisible) == 1, "搜索");
    busy = true;
    Click("Run_auto_cook");
    Check(calls.Count == 0, "互斥");
    busy = false;
    Click("Run_auto_cook");
    Check(calls.SequenceEqual(["auto_cook"]), "启动");
    window.Close();
    File.WriteAllText(file,"{");
    try { settings.Save(cards[0], cards[0].Fields.ToDictionary(f => f.Key, f => f.Initial)); } catch (System.Text.Json.JsonException) { }
    Check(File.ReadAllText(file) == "{", "损坏配置保留");
    Console.WriteLine($"通过 {checkedCount} 项断言，{cards.Length} 张卡片，{plans.Count} 种任务。");
}
finally { Directory.SetCurrentDirectory(priorDirectory); scratch.Delete(true); }


/// <summary>不对应任何真实游戏进程的测试窗口。</summary>
sealed class OfflineWindow : IGameWindow
{
    public nint Handle => 0;
    public int ProcessId => 0;
    public GameViewport Viewport => new(new Vanara.PInvoke.RECT(0,0,1920,1080),1);
    public bool IsAlive => false;
    public bool IsForeground => false;
    public bool IsMinimized => false;
    public bool RequiresForeground => true;
    public void Activate() => throw new InvalidOperationException();
    public event EventHandler? ViewportChanged { add { } remove { } }
    public void Dispose() { }
}

/// <summary>构造任务不得发送任何键盘鼠标输入。</summary>
sealed class NoInput : IInputBackend
{
    public InputBackendKind Kind => InputBackendKind.Win32;
    public IInputChannel Foreground => throw new InvalidOperationException();
    public IInputChannel Background => throw new InvalidOperationException();
    public void ReleaseAll() { }
    public void Dispose() { }
}
