using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using BetterGenshinImpact.GameTask.AutoDomain;
using BetterGenshinImpact.GameTask.AutoDomain.TrainingGuide;
using BetterGenshinImpact.GameTask.Common.Element.Assets;

namespace BetterGenshinImpact.Mac.Services;

/// <summary>编辑器与一条龙共用主仓传送表、材料家族和库存计划解析器。</summary>
public static class DomainCatalog
{
    public sealed record Dungeon(string Name, string Country, string Kind, string[] Rewards);
    public sealed record Item(string Name, string Domain, string Family, bool Weapon);

    /// <summary>限定主仓可传送的三种常规秘境，排除周本和一次性挑战。</summary>
    public static IReadOnlyList<Dungeon> Dungeons { get; } = MapLazyAssets.Get().DomainPositionMap.Values
        .Where(x => !string.IsNullOrWhiteSpace(x.Name) && x.Type is "MasteryDomain" or "ForgeryDomain" or "BlessDomain")
        .Select(x => new Dungeon(x.Name!, x.Country ?? "", x.Type switch
        { "MasteryDomain" => "天赋", "ForgeryDomain" => "武器", _ => "圣遗物" }, x.Rewards ?? []))
        .OrderBy(x => x.Kind).ThenBy(x => x.Country).ThenBy(x => x.Name).ToArray();

    /// <summary>材料名称由主仓目录提供，要求家族和秘境能唯一定位。</summary>
    public static IReadOnlyList<Item> Items { get; } =
        (from material in TrainingGuideMaterialCatalog.Materials
         join entry in TrainingGuideEntryCatalog.Entries on new { material.Family, material.IsWeapon } equals new { entry.Family, entry.IsWeapon }
         where Dungeons.Any(d => d.Name == entry.Domain)
         select new Item(material.Name, entry.Domain, material.Family, material.IsWeapon)).Distinct().ToArray();

    /// <summary>主仓使用目标库存总量，不把目标值当作追加数量。</summary>
    public static string Targets(DomainChoice choice)
    {
        var json = JsonSerializer.Serialize(new[] { new { material = choice.Material, target = choice.Target } });
        TrainingGuideCustomTargets.Parse(json);
        return json;
    }

    /// <summary>拒绝未知名称、错误奖励序号与找不到入口的库存目标。</summary>
    public static void Validate(DomainChoice choice, bool fallback)
    {
        choice.Validate(fallback);
        if (choice.Mode == "talent" && choice.Families.Any(f =>
                !Items.Any(x => x.Domain == choice.Domain && !x.Weapon && x.Family == f)))
            throw new InvalidDataException("天赋材料与所选秘境不匹配");
        if (choice.Mode == "fixed")
        {
            var dungeon = Dungeons.FirstOrDefault(x => x.Name == choice.Domain);
            if (dungeon == null || dungeon.Kind == "圣遗物" && choice.Reward != 0)
                throw new InvalidDataException("无法定位所选秘境或奖励序号无效");
        }
        if (choice.Mode == "stock")
        {
            if (!Items.Any(m => m.Name == choice.Material)) throw new InvalidDataException("未找到该材料的秘境");
            Targets(choice);
        }
    }

    /// <summary>应用所有可变参数，不从其他任务继承地图、目标或替补。</summary>
    public static void Apply(AutoDomainParam p, DomainPlan plan, DomainChoice choice)
    {
        p.DomainName = choice.Planning ? AutoDomainTask.TrainingGuideOption : choice.Mode == "fixed" ? choice.Domain : "";
        p.SundaySelectedValue = choice.Reward.ToString();
        p.TrainingGuideCalculateRunsEnabled = choice.Planning;
        p.TrainingGuideRewardRecognitionEnabled = choice.Planning;
        p.TrainingGuideRunPreference = plan.Preference;
        p.TrainingGuideCraftingBonusReservePercent = plan.ReservePercent;
        p.TrainingGuideFallbackDomainName = "";
        p.TrainingGuideFallbackSundaySelectedValue = "";
        p.TrainingTargetsJson = null;
        p.AllowedTalentDomain = choice.Mode == "talent" ? choice.Domain : null;
        p.AllowedTalentFamilies = choice.Mode == "talent" ? choice.Families.ToHashSet() : [];
        if (choice.Mode == "stock") p.SetTrainingTargets(Targets(choice));
    }
}
