using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BetterGenshinImpact.Mac.Services;

/// <summary>Mac 已实现的任务参数，始终随任务 ID 移动。</summary>
public sealed class MacTaskSettings
{
    public bool Coins { get; set; } = true;
    public bool Friendship { get; set; } = true;
    public bool DailyBonus { get; set; } = true;
    public bool WaitForExpedition { get; set; } = true;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DomainPlan? DomainPlan { get; set; }
    public string BossRoute { get; set; } = "";
    public int BossTarget { get; set; }
    public string[] BookChoices { get; set; } = [];
    public bool PassPoints { get; set; } = true;
    public bool PassRewards { get; set; } = true;
    public int AutoBossRunCount { get; set; }
    public int MinResinToKeep { get; set; }
}

/// <summary>沿用 Windows OneDragonFlowConfig 的按 ID 存储方式，单独保存 PlayCover 参数。</summary>
public sealed class MacFlow
{
    public static readonly string[] Names = ["领取邮件", "领取尘歌壶奖励", "自动首领讨伐", "自动秘境", "领取每日奖励", "探索派遣", "领取纪行奖励"];
    public string Name { get; set; } = "日常任务";
    public List<GuideRoute> BossRoutes { get; set; } = [];
    public List<GuideRoute> ArtifactRoutes { get; set; } = [];
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string NextTaskId { get; set; } = "";
    public Dictionary<string, bool> TaskEnabledList { get; set; } = new();
    public List<string> TaskOrder { get; set; } = [];
    public Dictionary<string, string> TaskDefinitions { get; set; } = new();
    public Dictionary<string, MacTaskSettings> Options { get; set; } = new();
    public bool ExitGame { get; set; } = true;
    public bool Notify { get; set; } = false;

    /// <summary>仅首次创建和显式恢复时使用预设顺序。</summary>
    public static MacFlow Preset()
    {
        var flow = new MacFlow();
        foreach (var name in Names) flow.Add(name);
        return flow;
    }

    /// <summary>同名任务也保留独立参数。</summary>
    public string Add(string name, string? copy = null)
    {
        if (!Names.Contains(name) || TaskOrder.Count >= 32) throw new ArgumentException("最多添加 32 项任务");
        var id = Guid.NewGuid().ToString();
        TaskOrder.Insert(copy == null ? TaskOrder.Count : TaskOrder.IndexOf(copy) + 1, id);
        TaskDefinitions[id] = name;
        TaskEnabledList[id] = copy == null ? name is not ("自动首领讨伐" or "自动秘境") : TaskEnabledList[copy];
        Options[id] = copy == null ? new() : OneDragonPlans.Clone(Options[copy]);
        if (copy == null && name == "自动秘境") Options[id].DomainPlan = new();
        return id;
    }

    /// <summary>删除当前任务及一次性起点。</summary>
    public void Remove(string id)
    {
        TaskOrder.Remove(id);
        TaskDefinitions.Remove(id);
        TaskEnabledList.Remove(id);
        Options.Remove(id);
        if (id == NextTaskId) NextTaskId = "";
    }

    /// <summary>共用一个排序入口，支持拖动、右键和箭头。</summary>
    public void Move(string id, int index)
    {
        if (index < 0 || index >= TaskOrder.Count || !TaskOrder.Remove(id)) return;
        TaskOrder.Insert(index, id);
    }

    public GuideRoute ResolveBoss(string id)
    {
        if (TaskDefinitions.GetValueOrDefault(id) != "自动首领讨伐" ||
            !Options.TryGetValue(id, out var op) || op.BossTarget is < 1 or > 99999 ||
            BossRoutes.FirstOrDefault(r => r.Name == op.BossRoute) is not { } route)
            throw new InvalidDataException("请设置首领路线和目标库存。删除任务前请先解除秘境的前置条件");
        return route;
    }

    /// <summary>检查持久化数据，遇到无法识别的任务直接停用。</summary>
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Name) || Name.Length > 25 || !Guid.TryParse(Id, out _) ||
            TaskOrder.Count > 32 || TaskOrder.Distinct().Count() != TaskOrder.Count ||
            TaskDefinitions.Count != TaskOrder.Count || TaskEnabledList.Count != TaskOrder.Count ||
            Options.Count != TaskOrder.Count || NextTaskId != "" && !TaskEnabledList.GetValueOrDefault(NextTaskId))
            throw new InvalidDataException("流程名称、任务列表或起点无效");
        foreach (var route in BossRoutes) route.Validate(true);
        foreach (var route in ArtifactRoutes) route.Validate(false);
        if (BossRoutes.Select(r => r.Name).Distinct().Count() != BossRoutes.Count ||
            ArtifactRoutes.Select(r => r.Name).Distinct().Count() != ArtifactRoutes.Count)
            throw new InvalidDataException("路线名称重复");
        foreach (var id in TaskOrder)
        {
            if (!Guid.TryParse(id, out _) || !Names.Contains(TaskDefinitions[id]) || !TaskEnabledList.ContainsKey(id))
                throw new InvalidDataException("存在未支持的任务");
            var op = Options[id];
            if (op.BookChoices.Any(s => string.IsNullOrWhiteSpace(s) || s.Length > 48))
                throw new InvalidDataException("纪行自选材料无效");
            if (TaskDefinitions[id] == "自动首领讨伐" && (TaskEnabledList[id] || op.BossRoute != ""))
                ResolveBoss(id);
            if (TaskDefinitions[id] == "自动秘境" && TaskEnabledList[id] && op.DomainPlan == null)
                throw new InvalidDataException("请先保存秘境设置");
            if (op.DomainPlan is { } plan)
            {
                plan.Validate();
                foreach (var choice in plan.Weekly.Values.Append(plan.Default).Append(plan.Fallback))
                {
                    if (choice.BossTaskId != "") ResolveBoss(choice.BossTaskId);
                    if (choice.Mode == "artifact" && !ArtifactRoutes.Any(r => r.Name == choice.Domain))
                        throw new InvalidDataException("找不到所选的圣遗物推荐路线");
                }
            }
            if ((!op.Coins && !op.Friendship) || (!op.PassPoints && !op.PassRewards) ||
                op.AutoBossRunCount is < 0 or > 5 || op.MinResinToKeep is < 0 or > 200)
                throw new InvalidDataException("每个任务至少保留一个子项，树脂保留量为 0 到 200");
        }
    }
}

/// <summary>多套方案与早晚绑定。所有编辑经副本验证后原子保存。</summary>
public sealed class OneDragonPlans
{
    public List<MacFlow> Profiles { get; set; } = [];
    public string Selected { get; set; } = "";
    public string Morning { get; set; } = "";
    public string Evening { get; set; } = "";
    [JsonIgnore] public MacFlow Current => Profiles.Single(p => p.Id == Selected);

    /// <summary>按值拷贝，避免修改影响已启动的任务。</summary>
    public static T Clone<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value))!;

    /// <summary>首次启动只启用非树脂任务。</summary>
    public static OneDragonPlans Load(string path)
    {
        if (!File.Exists(path))
        {
            var flow = MacFlow.Preset();
            var initial = new OneDragonPlans { Selected = flow.Id, Profiles = [flow] };
            initial.Save(path);
            return initial;
        }
        var plans = JsonSerializer.Deserialize<OneDragonPlans>(File.ReadAllText(path)) ?? throw new InvalidDataException();
        plans.Validate();
        return plans;
    }

    /// <summary>保证早晚计划不会误用已删除的配置。</summary>
    private void Validate()
    {
        foreach (var p in Profiles) p.Validate();
        if (Profiles.Count == 0 || Profiles.Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != Profiles.Count ||
            Profiles.Select(p => p.Id).Distinct().Count() != Profiles.Count ||
            !Profiles.Any(p => p.Id == Selected) ||
            new[] { Morning, Evening }.Any(id => id != "" && !Profiles.Any(p => p.Id == id)))
            throw new InvalidDataException("配置名称重复或定时方案不存在");
    }

    /// <summary>仅在写入成功后替换现有方案。</summary>
    public void Save(string path)
    {
        Validate();
        File.WriteAllText(path + ".new", JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.Create(System.Text.Unicode.UnicodeRanges.All) }));
        File.Move(path + ".new", path, true);
    }

    /// <summary>运行时取选中方案或时段绑定的配置。</summary>
    public MacFlow Resolve(string? slot)
    {
        var id = slot == "am" ? Morning : slot == "pm" ? Evening : "";
        return id == "" ? Current : Profiles.Single(p => p.Id == id);
    }

    /// <summary>生成有界的执行快照，起点只影响下一轮。</summary>
    public string Snapshot(string? slot, string path)
    {
        var p = Resolve(slot);
        p.Validate();
        if (!p.TaskEnabledList.Values.Any(x => x)) throw new InvalidOperationException("当前配置没有启用的任务");
        var snapshot = JsonSerializer.Serialize(p);
        if (p.NextTaskId != "")
        {
            var first = p.NextTaskId;
            p.NextTaskId = "";
            try { Save(path); }
            catch { p.NextTaskId = first; throw; }
        }
        return snapshot;
    }
}
