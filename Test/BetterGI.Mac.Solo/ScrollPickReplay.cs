using BetterGenshinImpact;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Mask;
using BetterGenshinImpact.Service;
using System.Text.Json;
using BetterGenshinImpact.Core.Plugins;
using BetterGenshinImpact.Core.Plugins.Pluggables;
using BetterGenshinImpact.Core.Recognition.OCR;
using BetterGenshinImpact.Core.Script.Dependence.Model.TimerConfig;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.AutoPick;
using BetterGenshinImpact.GameTask.Runtime;
using Microsoft.Extensions.DependencyInjection;
using OpenCvSharp;
using Vanara.PInvoke;

/// <summary>合成选项框，走完整触发器和模板匹配。只替换 OCR 输出和输入通道。</summary>
internal static class ScrollPickReplay
{
    /// <summary>验证滚动与按键分帧、重识别、名单和触发器开关。</summary>
    internal static void Verify(GameRuntime runtime, Action<bool,string> check)
    {
        var config = new AllConfig();
        config.AutoPickConfig.Enabled = true;
        config.AutoPickConfig.Mode = AutoPickMode.Whitelist;
        config.PluginConfig.Selections.Add(new() { PluggableId = "ocr", ImplementationId = "builtin.replay" });
        var registry = new PluggableRegistry([typeof(App).Assembly, typeof(ScrollPickReplay).Assembly], config.PluginConfig);
        var script = new ReplayFrame();
        using var services = new ServiceCollection().AddLogging().AddSingleton(registry).AddSingleton(script)
            .AddSingleton(config).AddSingleton(OverlayMetricsService.Instance)
            .AddSingleton<IMaskWindowHost, NoOpMaskWindowHost>().AddSingleton<TaskTriggerDispatcher>()
            .BuildServiceProvider();
        var oldServices = App.ServiceProvider;
        var input = new RecordedInput();
        using var key = Cv2.ImRead(Global.Absolute("GameTask/AutoPick/Assets/1920x1080/F.png"));
        using var settings = Cv2.ImRead(Global.Absolute("GameTask/AutoPick/Assets/1920x1080/icon_settings.png"));
        var index = 0;
        try
        {
            App.ServiceProvider = services;
            InputHub.Attach(input);
            // 末字的细笔画会在形态学腐蚀后消失，送给模型的原图仍应包含它。
            using var thin = new Mat(32,285,MatType.CV_8UC3,Scalar.Black);
            Cv2.Rectangle(thin,new Rect(2,5,30,18),Scalar.White,-1);
            Cv2.Line(thin,new Point(52,5),new Point(52,22),Scalar.White);
            using var cropped = AutoPickTrigger.CropText(thin, scrollPick: true);
            check(cropped is { Width: > 52 } && cropped.At<Vec3b>(10,52).Item0 == 255, "保留细笔画末字");
            var trigger = new AutoPickTrigger(runtime, config);
            var options = new AutoPickExternalConfig { ScrollPick = true };
            // 以中心行为原点，文字块的位置与触发器读取范围一致。
            void Frame(int row, string text, int? other = null, bool wheel = true, bool showKey = true, bool excluded = false)
            {
                int y = 540 - key.Rows / 2 + row * 72;
                var image = new Mat(1080,1920,MatType.CV_8UC3,Scalar.All(10));
                using var content = new CaptureContent(image, ++index, 60, runtime.SystemInfo);
                if (showKey)
                {
                    using var target = image[new Rect(1100,y,key.Width,key.Height)];
                    key.CopyTo(target);
                }
                if (excluded)
                {
                    using var target = image[new Rect(1160,y,settings.Width,settings.Height)];
                    settings.CopyTo(target);
                }
                if (wheel)
                {
                    image.Set(537,1062,new Vec3b(44,233,255));
                    foreach (int line in new[] {524,554}) image.Set(line,1062,new Vec3b(255,255,255));
                }
                Cv2.Rectangle(image,new Rect(1218,y+5,50,16),Scalar.White,-1);
                if (other is int offset) Cv2.Rectangle(image,new Rect(1218,y+5+72*offset,50,16),Scalar.White,-1);
                script.Current = text;
                trigger.OnCapture(content);
            }

            // 使用实际归一化色值构造轮芯，单点高光或缺少箭头都不能触发滚动。
            using (var pixels = new Mat(1080, 1920, MatType.CV_8UC3, Scalar.All(0)))
            using (var sample = new CaptureContent(pixels, 1, 60, runtime.SystemInfo))
            {
                foreach (int y in new[] { 524, 554 }) pixels.Set(y, 1062, new Vec3b(255, 255, 255));
                pixels.Set(537, 1062, new Vec3b(84, 232, 249));
                check(!AutoPickTrigger.HasScrollIcon(sample.CaptureRectArea, 1), "单点高光不触发滚轮");
                foreach (int y in new[] { 535, 539 }) pixels.Set(y, 1062, new Vec3b(85, 234, 248));
                check(AutoPickTrigger.HasScrollIcon(sample.CaptureRectArea, 1), "缩放后的滚轮图标");
                pixels.Set(554, 1062, new Vec3b(0, 0, 0));
                check(!AutoPickTrigger.HasScrollIcon(sample.CaptureRectArea, 1), "缺失下箭头时不滚动");
            }

            trigger.OnEnabled(options);
            Frame(0,"测试未列物品",1,wheel:false);
            Frame(0,"测试未列物品",1,showKey:false);
            Frame(0,"薄荷",excluded:true);
            check(input.Events.Count == 0,"单选、未确认拾取键及设置图标均不操作");
            trigger.OnEnabled(options);
            Frame(0,"测试未列物品",1);
            check(input.Events.SequenceEqual(["-1"]),"下滚一格后不可立即拾取");
            Frame(1,"测试未列物品");
            check(input.Events.SequenceEqual(["-1"]),"目标变更不盲按");
            Frame(1,"薄荷");
            check(input.Events.SequenceEqual(["-1","F"]),"到位后重新核对白名单");
            trigger.OnEnabled(options);
            Frame(0,"测试未列物品",-2);
            Frame(-1,"测试未列物品",-1,wheel:false);
            check(input.Events.SequenceEqual(["-1","F","1"]),"中途失去滚轮图标时取消剩余滚动");
            config.AutoPickConfig.Mode = AutoPickMode.Blacklist;
            Frame(0,"薄荷");
            config.AutoPickConfig.Mode = AutoPickMode.Whitelist;
            config.AutoPickConfig.Enabled = false;
            Frame(0,"薄荷");
            config.AutoPickConfig.Enabled = true;
            using var stop = new CancellationTokenSource();
            trigger.OnEnabled(new AutoPickExternalConfig { ScrollPick = true, RouteCancellation = stop.Token });
            script.AfterRecognition = stop.Cancel;
            Frame(0,"薄荷");
            check(stop.IsCancellationRequested && input.Events.Count == 3,"路线在识别期间结束不再按键");
            script.AfterRecognition = null;
            trigger.OnDisabled();
            trigger.OnEnabled(null);
            Frame(0,"测试未列物品",1);
            check(input.Events.Count == 3,"关闭或切换模式不误拾，普通实时拾取不滚动选行");
            Frame(0,"薄荷");
            check(input.Events.Last() == "F","普通白名单拾取仍可使用");

            // 实时开关不改变任务借用的拾取行为，且不能覆盖路线的取消信号。
            input.Events.Clear();
            var pick = config.AutoPickConfig;
            check(!pick.ScrollPickEnabled && JsonSerializer.Deserialize<AutoPickConfig>("{}") is { ScrollPickEnabled: false },
                "新旧配置均默认关闭滚轮拾取");
            pick.ScrollPickEnabled = true;
            check(JsonSerializer.Deserialize<AutoPickConfig>(JsonSerializer.Serialize(pick)) is { ScrollPickEnabled: true },
                "滚轮拾取偏好可保存");
            var dispatcher = TaskTriggerDispatcher.Instance();
            dispatcher.BeginTask();
            Frame(0,"测试未列物品",1);
            dispatcher.EndTask();
            trigger.OnEnabled(new AutoPickExternalConfig { ScrollPick = true, RouteCancellation = stop.Token });
            Frame(0,"薄荷");
            trigger.OnEnabled(null);
            Frame(0,"测试未列物品",1,wheel:false);
            Frame(0,"测试未列物品",1,showKey:false);
            Frame(0,"薄荷",excluded:true);
            check(input.Events.Count == 0,"实时开关不接管任务、已取消路线、单选或机关");
            Frame(0,"测试未列物品",1);
            Frame(1,"薄荷");
            check(input.Events.SequenceEqual(["-1","F"]),"实时触发选行后复核再拾取");
            input.Events.Clear();
            trigger.OnEnabled(null);
            script.AfterRecognition = () => pick.ScrollPickEnabled = false;
            Frame(0,"薄荷");
            script.AfterRecognition = null;
            check(!pick.ScrollPickEnabled && input.Events.Count == 0,"识别期间关闭开关不再按键");
            pick.ScrollPickEnabled = true;
            Frame(0,"测试未列物品",-2);
            pick.ScrollPickEnabled = false;
            Frame(-1,"测试未列物品");
            pick.ScrollPickEnabled = true;
            Frame(-1,"测试未列物品");
            check(input.Events.SequenceEqual(["1"]),"重新启用时丢弃之前未发送的滚动");
            pick.Mode = AutoPickMode.Blacklist;
            Frame(0,"测试未列物品",1);
            check(input.Events.All(x => x != "-1"),"黑名单模式不滚动选行");
        }
        finally
        {
            App.ServiceProvider = oldServices;
            InputHub.Attach(new NoInput());
        }
    }
}

/// <summary>测试和识别代理共享的本帧文字。</summary>
public sealed class ReplayFrame
{
    /// <summary>由每一帧单独指定选中内容。</summary>
    public string Current { get; set; } = "";
    /// <summary>模拟 OCR 尚未返回时用户取消路线。</summary>
    public Action? AfterRecognition { get; set; }
}

/// <summary>模拟选中行文字，其他有文字的行均返回白名单物品。</summary>
[PluggableImpl("replay", "回放")]
public sealed class ReplayOcr(ReplayFrame frame) : IOcrService
{
    /// <inheritdoc/>
    public string Ocr(Mat mat) => OcrWithoutDetector(mat);
    /// <inheritdoc/>
    public string OcrWithoutDetector(Mat mat)
    {
        frame.AfterRecognition?.Invoke();
        return frame.Current;
    }
    /// <inheritdoc/>
    public OcrRecognizerResult OcrResultWithoutDetector(Mat mat) => new(frame.Current,1);
    /// <inheritdoc/>
    public OcrRecognizerResult[] OcrResultLinesWithoutDetector(Mat[] lines) => lines.Select(_ => new OcrRecognizerResult("薄荷",1)).ToArray();
    /// <inheritdoc/>
    public OcrResult OcrResult(Mat mat) => throw new NotSupportedException();
}

/// <summary>只记录滚轮和拾取键，拒绝其他类型的输入。</summary>
internal sealed class RecordedInput : InputChannelBase, IInputBackend
{
    /// <summary>按发生顺序记录。</summary>
    internal List<string> Events { get; } = [];
    /// <inheritdoc/>
    public InputBackendKind Kind => InputBackendKind.Win32;
    /// <inheritdoc/>
    public IInputChannel Foreground => this;
    /// <inheritdoc/>
    public IInputChannel Background => throw new NotSupportedException();
    /// <inheritdoc/>
    protected override void OnScroll(int clicks) => Events.Add(clicks.ToString());
    /// <inheritdoc/>
    protected override void OnKeyDown(User32.VK key) => Events.Add(key == User32.VK.VK_F ? "F" : throw new NotSupportedException());
    /// <inheritdoc/>
    protected override void OnKeyUp(User32.VK key) { }
    /// <inheritdoc/>
    protected override void OnMouseButton(InputMouseButton button, bool down) => throw new NotSupportedException();
    /// <inheritdoc/>
    protected override void OnMoveBy(int dx, int dy) => throw new NotSupportedException();
    /// <inheritdoc/>
    protected override void OnMoveTo(double absX, double absY) => throw new NotSupportedException();
    /// <inheritdoc/>
    public void Dispose() { }
}
