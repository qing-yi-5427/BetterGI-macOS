using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia.Threading;
using Microsoft.Extensions.Logging;

namespace BetterGenshinImpact.Mac.Services;

/// <summary>由 BetterGI 持有时刻表，只在检查或执行一轮时启动无窗口子进程。</summary>
public sealed class DailyClient
{
    /// <summary>与只读检查和运行记录共用的用户目录。</summary>
    public static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library/Application Support/BetterGI-Daily");
    private static readonly string Config = Path.Combine(Root, "client.json");
    private static readonly string FlowFile = Path.Combine(Root, "flows.json");
    public OneDragonPlans? Plans { get; private set; }

    /// <summary>从磁盘重新载入，仅在启动时允许初始化新配置。</summary>
    public void ReloadFlows()
    {
        if (!File.Exists(FlowFile)) throw new InvalidDataException("找不到 flows.json，已阻止运行");
        Plans = OneDragonPlans.Load(FlowFile);
    }

    /// <summary>所有编辑在副本上完成，写盘失败时保持原配置。</summary>
    public void EditFlow(Action<OneDragonPlans> edit)
    {
        if (Plans == null) throw new InvalidDataException("无法读取流程配置");
        var previous = Plans;
        ReloadFlows();
        if (JsonSerializer.Serialize(previous) != JsonSerializer.Serialize(Plans))
            throw new InvalidOperationException("配置文件已在外部修改，已重新加载，请核对后再编辑");
        var next = OneDragonPlans.Clone(previous);
        edit(next);
        next.Save(FlowFile);
        Plans = next;
    }

    private static readonly string Runs = Path.Combine(Root, "runs");
    private static readonly string Tool = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../Resources/Daily/client_run.py"));
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(10) };
    private readonly ILogger<DailyClient> _logger = App.GetLogger<DailyClient>();
    private readonly MacEngineService _engine;
    private string? _attempted;
    private string? _active;
    private bool _probing;

    /// <summary>配置文件缺失或损坏时先停用调度，不推测用户设置。</summary>
    public DailyClient(MacEngineService engine)
    {
        _engine = engine;
        Directory.CreateDirectory(Runs);
        try
        {
            Plans = OneDragonPlans.Load(FlowFile);
            if (File.Exists(Config))
            {
                Plan = JsonSerializer.Deserialize<DailyPlan>(File.ReadAllText(Config)) is { Valid: true } p
                    ? p : throw new InvalidDataException();
            }
            var recent = Directory.EnumerateFiles(Runs, "*.json").OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
            if (recent != null) Result = Describe(Path.GetFileNameWithoutExtension(recent));
        }
        catch (Exception ex) { Result = "读取设置或记录失败，请核对"; _logger.LogError(ex, "读取一条龙设置失败"); }
        _timer.Tick += (_, _) => Tick();
    }

    /// <summary>持久化时刻表。</summary>
    public DailyPlan Plan { get; private set; } = new(false, "08:00", "18:00", DailyPlan.Now);
    /// <summary>正在执行或检查当轮任务。</summary>
    public bool Running => _active != null;
    /// <summary>本轮状态。</summary>
    public string Result { get; private set; } = "暂无客户端运行记录";
    /// <summary>权限与 QQ 配置的只读检查。</summary>
    public string Health { get; private set; } = "正在检查运行环境…";
    /// <summary>界面与菜单栏使用同一状态。</summary>
    public string Next => !Plan.Enabled ? "定时已暂停" : "下次运行  " + Plan.Around(DailyPlan.Now).Next.ToString("MM 月 dd 日  HH:mm");
    /// <summary>状态变化发生在主线程。</summary>
    public event Action? Changed;

    /// <summary>不要求主窗口可见。</summary>
    public void Start()
    {
        _timer.Start();
        Tick();
        _ = ProbeAsync();
    }

    /// <summary>用原子替换保存。保存相同时段不会跳过或重复当轮。</summary>
    public void Save(bool enabled, string first, string second)
    {
        var next = new DailyPlan(enabled, first.Trim(), second.Trim(), DailyPlan.Now);
        if (!next.Valid) throw new ArgumentException("请使用 HH:mm 格式，早间时间须早于晚间");
        if (next with { Since = Plan.Since } == Plan && File.Exists(Config)) return;
        File.WriteAllText(Config + ".new", JsonSerializer.Serialize(next));
        File.Move(Config + ".new", Config, true);
        Plan = next;
        Changed?.Invoke();
    }

    /// <summary>检查最近一个时段。磁盘上的原子占位可防止应用重启后重复执行。</summary>
    private void Tick()
    {
        if (Running || Plan.Due(DailyPlan.Now) is not { } id || id == _attempted) return;
        _attempted = id;
        if (File.Exists(Path.Combine(Runs, id + ".json"))) return;
        _ = LaunchAsync(id, (_engine.IsAttached || _engine.IsBusy) ? "--attached" : "--scheduled");
    }

    /// <summary>手动入口与定时共用任务，已有交互式截屏时拒绝并发。</summary>
    public Task RunNowAsync()
    {
        if (Running) return Task.CompletedTask;
        if (_engine.IsAttached || _engine.IsBusy) throw new InvalidOperationException("请先停止客户端截屏和独立任务");
        return LaunchAsync(DailyPlan.Now.ToString("yyyyMMdd-HHmmss'-manual'", CultureInfo.InvariantCulture), "--manual");
    }

    /// <summary>请求在阶段边界停止，避免在树脂结算中间撤销任务。</summary>
    public void RequestStop()
    {
        if (_active == null) return;
        File.WriteAllText(Path.Combine(Runs, _active + ".stop"), "");
        Result = "已请求停止，等待当前阶段安全结束";
        Changed?.Invoke();
    }

    /// <summary>子进程直接继承 BetterGI 的图形会话，不调用终端。</summary>
    private static async Task<(int Code, string Text)> InvokeAsync(string? flow, params string[] args)
    {
        var info = new ProcessStartInfo("/usr/bin/python3")
        {
            WorkingDirectory = Root, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        info.Environment["LANG"] = "en_US.UTF-8";
        if (flow != null) info.Environment["BGI_FLOW"] = flow;
        info.ArgumentList.Add("-I");
        info.ArgumentList.Add("-B");
        info.ArgumentList.Add("-u");
        info.ArgumentList.Add(Tool);
        foreach (var arg in args) info.ArgumentList.Add(arg);
        using var child = Process.Start(info) ?? throw new InvalidOperationException();
        var output = child.StandardOutput.ReadToEndAsync();
        var errors = child.StandardError.ReadToEndAsync();
        await child.WaitForExitAsync();
        await errors;
        return (child.ExitCode, await output);
    }

    /// <summary>验证实际执行上下文。既不进入游戏也不向 QQ 发消息。</summary>
    public async Task ProbeAsync()
    {
        if (_probing || Running) return;
        _probing = true;
        try
        {
            var (_, text) = await InvokeAsync(null, "--check");
            using var doc = JsonDocument.Parse(text);
            bool Ok(string key) => doc.RootElement.TryGetProperty(key, out var prop) && prop.ValueKind == JsonValueKind.True;
            Health = (Ok("screen") && _engine.HasScreenCapturePermission ? "录屏已授权" : "需授权录屏")
                + (Ok("plugin") ? "  ·  后台键鼠就绪" : "  ·  检查双模式插件和游戏安装")
                + (Ok("runner") ? "  ·  任务就绪" : "  ·  任务不可用")
                + (Ok("qq") ? "  ·  QQ 已配置" : "  ·  QQ 未配置（可选）");
            if (doc.RootElement.TryGetProperty("error", out _)) Health = "无法检查环境，请核对一条龙运行环境和应用权限";
        }
        catch (Exception ex) { Health = "自检未完成，请查看日志"; _logger.LogError(ex, "一条龙自检失败"); }
        finally { _probing = false; Changed?.Invoke(); }
    }

    /// <summary>从本轮独立记录读取退出和回执结果。</summary>
    private static string Describe(string id)
    {
        var path = Path.Combine(Runs, id + ".json");
        if (!File.Exists(path)) return "未生成运行记录，请检查本机日志";
        using var record = JsonDocument.Parse(File.ReadAllText(path));
        var data = record.RootElement;
        string? Get(string k) => data.TryGetProperty(k, out var v) ? v.ToString() : null;
        var label = DateTimeOffset.TryParse(Get("started"), out var time) ? time.ToString("MM/dd HH:mm") : id;
        var issue = Get("issue");
        if (!string.IsNullOrEmpty(issue)) return label + "  ·  " + issue;
        if (Get("ended") == null) return label + "  ·  未确认结束，请检查记录";
        return label + "  ·  " + (Get("closed") == "True" ? "游戏已退出" : "按配置保留游戏") + "，" + Get("receipt");
    }

    /// <summary>保留调度状态，等待监督程序自身的退出核验、推送与异常诊断。</summary>
    private async Task LaunchAsync(string id, string mode)
    {
        var slot = mode == "--manual" ? null : id.EndsWith(Plan.Morning.Replace(":", "")) ? "am" : "pm";
        string snapshot;
        try
        {
            ReloadFlows();
            var selected = Plans!.Resolve(slot);
            foreach (var task in selected.TaskOrder.Where(k => selected.TaskEnabledList[k]))
                if (selected.Options[task].DomainPlan is { } domain)
                {
                    DomainCatalog.Validate(domain.Resolve(DailyPlan.Now), false);
                    DomainCatalog.Validate(domain.Fallback, true);
                }
            snapshot = Plans?.Snapshot(slot, FlowFile) ?? throw new InvalidDataException("任务配置不可用");
        }
        catch (Exception ex)
        {
            Result = "未启动 · " + ex.Message;
            Changed?.Invoke();
            _logger.LogWarning("一条龙未启动 {Reason}", ex.Message);
            return;
        }
        _active = id;
        Result = "正在后台执行一条龙  ·  " + id;
        Changed?.Invoke();
        try
        {
            _logger.LogInformation("启动完整一条龙 {RunId}", id);
            var (code, _) = await InvokeAsync(snapshot, mode, id);
            Result = Describe(id);
            _logger.LogInformation("一条龙结束 {Code} {Result}", code, Result);
        }
        catch (Exception ex) { Result = "启动异常，请检查运行记录"; _logger.LogError(ex, "执行一条龙失败"); }
        finally { _active = null; Changed?.Invoke(); }
    }
}
