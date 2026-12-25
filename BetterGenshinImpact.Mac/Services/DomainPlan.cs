using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;

namespace BetterGenshinImpact.Mac.Services;

/// <summary>由用户配置提供的提升指南定位信息。模板只能取自本地资源目录。</summary>
public sealed class GuideRoute
{
    public string Character { get; set; } = "";
    public string Name { get; set; } = "";
    public string Material { get; set; } = "";
    public string Portrait { get; set; } = "";
    public int X { get; set; }
    public int Y { get; set; }
    public string StartMarker { get; set; } = "";
    public string EndMarker { get; set; } = "";
    public int[] WalkMs { get; set; } = [];
    public int[] EngageMs { get; set; } = [];

    public void Validate(bool boss)
    {
        static bool Asset(string s) => s.Length is > 0 and <= 64 && s.All(c => char.IsLetterOrDigit(c) || c is '-' or '_');
        static bool Label(string s) => s.Length is > 0 and <= 32 && !s.Any(char.IsControl) && !string.IsNullOrWhiteSpace(s);
        if (!Label(Character) || !Label(Name) || !Label(Material) || !Asset(Portrait) ||
            X is < 0 or > 1834 || Y is < 0 or > 960 ||
            WalkMs.Length is < 1 or > 10 || WalkMs.Any(t => t is < 1 or > 5000) ||
            (boss && (!Asset(StartMarker) || !Asset(EndMarker) || EngageMs.Length != 4 ||
                      EngageMs.Any(t => t is < 1 or > 5000))))
            throw new InvalidDataException("提升指南路线参数无效");
    }
}

public sealed class DomainChoice
{
    public string Mode { get; set; } = "guide";
    public string Domain { get; set; } = "";
    public int Reward { get; set; }
    public string Material { get; set; } = "";
    public int Target { get; set; }
    public string BossTaskId { get; set; } = "";
    public string[] Families { get; set; } = [];
    [JsonIgnore] public bool Planning => Mode is "guide" or "talent" or "stock";
    [JsonIgnore] public string Description => Mode switch
    {
        "talent" => Domain + " · " + string.Join("、", Families),
        "guide" => "跟随游戏培养计划",
        "fixed" => Domain + (Reward > 0 ? $" · 全开第 {Reward} 项" : ""),
        "stock" => $"{Material} × {Target}",
        "artifact" => Domain + " · 圣遗物推荐",
        _ => "停止刷取"
    };

    public void Validate(bool fallback)
    {
        if (Mode is not ("talent" or "guide" or "fixed" or "stock" or "artifact" or "stop") ||
            fallback && (Mode is "guide" or "talent" || BossTaskId != "") || !fallback && Mode == "stop" ||
            Reward is < 0 or > 3 || Mode is ("fixed" or "talent" or "artifact") && string.IsNullOrWhiteSpace(Domain) ||
            Mode == "talent" && (Families.Length == 0 || Families.Distinct().Count() != Families.Length || Families.Any(string.IsNullOrWhiteSpace)) ||
            Mode == "stock" && (string.IsNullOrWhiteSpace(Material) || Target is < 1 or > 99999))
            throw new InvalidDataException("请选好秘境或材料，并填写有效的目标库存");
    }
}
/// <summary>每个任务独立的每日计划、按周覆盖和目标完成后操作。</summary>
public sealed class DomainPlan
{
    public DomainChoice Default { get; set; } = new();
    public DomainChoice Fallback { get; set; } = new() { Mode = "stop" };
    /// <summary>普通秘境、备选和幽境共用的原粹树脂档位。旧配置默认优先双倍。</summary>
    public bool PreferOriginal40 { get; set; } = true;
    /// <summary>在首个树脂任务前检查活动，仅紊乱爆发期抢占本轮培养预算。</summary>
    public bool PrioritizeStygianBurst { get; set; }
    /// <summary>常规挑战困难难度的首领位置。</summary>
    public int StygianBoss { get; set; } = 1;
    public int Preference { get; set; } = 1;
    public int ReservePercent { get; set; } = 10;
    public Dictionary<int, DomainChoice> Weekly { get; set; } = new();

    /// <summary>国服日切时间为北京时间 04:00，周一到周日依次为 0 到 6。</summary>
    public static int GameDay(DateTimeOffset timestamp) =>
        ((int)timestamp.ToOffset(TimeSpan.FromHours(8)).AddHours(-4).DayOfWeek + 6) % 7;

    /// <summary>没有单独配置的日期沿用默认规则。</summary>
    public DomainChoice Resolve(DateTimeOffset timestamp) => Weekly.GetValueOrDefault(GameDay(timestamp)) ?? Default;


    /// <summary>校验整周的所有条目。</summary>
    public void Validate()
    {
        if (StygianBoss is < 1 or > 3) throw new InvalidDataException("幽境危战首领序号应为 1 到 3");
        Default.Validate(false);
        Fallback.Validate(true);
        if (Preference is < 0 or > 1 || ReservePercent is < 0 or > 20)
            throw new InvalidDataException("合成收益预留应在 0 到 20% 之间");
        foreach (var (day, entry) in Weekly)
        {
            if (day is < 0 or > 6) throw new InvalidDataException("无效的星期");
            entry.Validate(false);
        }
    }
}
