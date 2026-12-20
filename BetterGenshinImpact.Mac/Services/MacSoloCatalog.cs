using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.AutoBoss;
using BetterGenshinImpact.GameTask.AutoDomain;
using BetterGenshinImpact.GameTask.AutoFight.Strategy;
using BetterGenshinImpact.GameTask.SoloTask;

namespace BetterGenshinImpact.Mac.Services;

/// <summary>独立任务编辑器的输入种类。临时输入不写入用户配置。</summary>
internal enum SoloInput { Text, Options, Number, Toggle, Lines, Secret, Codes }

/// <summary>控件与执行前校验共用的参数约束。</summary>
internal sealed record SoloField(string Key, string Label, string Initial = "", SoloInput Kind = SoloInput.Text,
    string[]? Choices = null, int Min = 0, int Max = 0)
{
    /// <summary>兑换码和密钥只随一次运行传递。</summary>
    public bool Temporary => Kind is SoloInput.Secret or SoloInput.Codes;

    /// <summary>不允许过期选项、无效次数或空策略被悄悄替换。</summary>
    public void Validate(string value)
    {
        if (Kind == SoloInput.Options && !(Choices?.Contains(value) ?? false))
            throw new InvalidDataException($"请重新选择{Label}");
        if (Kind == SoloInput.Number && (!int.TryParse(value, out var n) || n < Min || n > Max))
            throw new InvalidDataException($"{Label}应为 {Min} 至 {Max} 的整数");
        if (Kind == SoloInput.Toggle && value is not ("true" or "false"))
            throw new InvalidDataException($"请检查{Label}");
    }
}

/// <summary>卡片只保存展示信息，执行时按主仓任务 ID 查找实现。</summary>
internal sealed record SoloCard(string Id, string Title, string Hint, string Icon, params SoloField[] Fields);

/// <summary>将主仓已注册的独立任务映射到 macOS 编辑器，不引用一条龙的培养方案。</summary>
internal static class MacSoloCatalog
{
    // 这些是选择方式，所有具体材料和秘境均取自主仓资源。
    public const string Stock = "按材料目标库存";
    public const string CurrentGate = "从当前秘境入口开始";
    public const string Stop = "停止刷取";
    public const string AllowCrafting = "适量刷取，预留合成收益";

    /// <summary>与主仓共享任务描述、构造器和运行参数类型。</summary>
    public static readonly SoloTaskRegistry Registry = new([typeof(SoloTaskRegistry).Assembly]);

    /// <summary>从本机已安装的策略目录生成选项。</summary>
    private static string[] Scripts(string directory)
    {
        var root = Global.Absolute("User/" + directory);
        return Directory.Exists(root) ? Directory.EnumerateFiles(root, "*.txt", SearchOption.AllDirectories)
            .Select(p => Path.GetRelativePath(root, p)).Order(StringComparer.Ordinal).ToArray() : [];
    }

    /// <summary>协会及合成台的国家必须具有随客户端分发的路线。</summary>
    private static string[] Countries(string kind)
    {
        var root = Global.Absolute("GameTask/Common/Element/Assets/Json");
        return Directory.Exists(root) ? Directory.EnumerateFiles(root, kind + "_*.json")
            .Select(p => Path.GetFileNameWithoutExtension(p)[(kind.Length + 1)..]).Order().ToArray() : [];
    }

    /// <summary>只列出安装包实际包含路线的区域。</summary>
    private static string[] LeyLineCountries()
    {
        var file = Global.Absolute("GameTask/AutoLeyLineOutcrop/Assets/config.json");
        if (!File.Exists(file)) return [];
        try
        {
            using var data = JsonDocument.Parse(File.ReadAllText(file));
            if (!data.RootElement.TryGetProperty("leyLinePositions", out var positions) || positions.ValueKind != JsonValueKind.Object)
                return [];
            return positions.EnumerateObject().Where(x => x.Value.ValueKind == JsonValueKind.Array && x.Value.GetArrayLength() > 0)
                .Select(x => x.Name).Order().ToArray();
        }
        catch (Exception e) when (e is JsonException or IOException or InvalidOperationException) { return []; }
    }

    /// <summary>下拉选项的默认值必须来自当前资源。</summary>
    private static SoloField Pick(string key, string label, string[] items, string? first = null) =>
        new(key, label, first != null && items.Contains(first) ? first : items.FirstOrDefault() ?? "", SoloInput.Options, items);

    /// <summary>整数编辑器。</summary>
    private static SoloField Number(string key, string label, int initial, int min, int max) =>
        new(key, label, initial.ToString(), SoloInput.Number, Min: min, Max: max);

    /// <summary>开关编辑器。</summary>
    private static SoloField Toggle(string key, string label, bool initial = false) =>
        new(key, label, initial ? "true" : "false", SoloInput.Toggle);

    /// <summary>按独立任务页的顺序加载卡片。单曲与专辑共用一张卡片。</summary>
    public static SoloCard[] Create(AllConfig config)
    {
        var strategies = Scripts("AutoFight");
        var fight = Pick("strategy", "战斗策略", [CombatStrategyResolver.AutoSelectName, ..strategies], config.AutoFightConfig.StrategyName);
        var team = new SoloField("team", "队伍名称（留空沿用）");
        var runs = Number("rounds", "最多领奖次数", 1, 1, 99);
        var resin = Pick("resin", "树脂选择", ["仅原粹 · 20 点", "仅原粹 · 优先 40 点", "仅浓缩", "浓缩和原粹"]);
        var combo = config.AutoComboBuildConfig;
        var domains = DomainCatalog.Dungeons.Select(x => x.Name).Distinct().ToArray();
        return [
            new("auto_genius_invokation", "自动七圣召唤", "在 NPC 对局选择起始手牌时运行。按牌组从左到右填写对应的策略角色编号。", "cards",
                Pick("deck", "对局策略", Scripts("AutoGeniusInvokation"), config.AutoGeniusInvokationConfig.StrategyName + ".txt"),
                Pick("order", "从左到右的策略角色编号", ["123","132","213","231","312","321"]),
                Number("delay", "额外延时（毫秒）", 0, 0, 5000)),
            new("auto_wood", "自动伐木", "装备「王树瑞佑」，在树木旁启动。可用尘歌壶或重登刷新。", "tree",
                Number("rounds", "循环轮数", 1, 1, 9999), Toggle("teapot", "进出尘歌壶刷新", true),
                Number("delay", "使用道具后延时（毫秒）", 0, 0, 30000),
                Toggle("ocr", "统计木材数量"), Number("limit", "每日木材上限", 9999, 1, 9999)),
            new("auto_fight", "自动战斗", "在当前地点执行选定的战斗策略。", "fight", fight,
                Number("timeout", "战斗超时（秒）", 120, 10, 3600), Toggle("detect", "检测战斗结束", true), Toggle("target", "自动索敌", config.AutoFightConfig.EnableCombatTargeting),
                Pick("guardian", "盾奶位", ["不指定","1","2","3","4"], config.AutoFightConfig.GuardianAvatar),
                Toggle("hold", "盾奶位长按战技", config.AutoFightConfig.GuardianAvatarHold),
                Toggle("skip", "盾奶位跳过常规轮转", config.AutoFightConfig.GuardianCombatSkip),
                Toggle("burst", "盾奶位使用元素爆发", config.AutoFightConfig.BurstEnabled), Toggle("loot", "战斗结束后拾取掉落物"),
                Number("pickTime", "拾取时长（秒）", 15, 1, 300)),
            new("auto_domain", "自动秘境", "按提升指南或指定秘境刷取。可限制领奖次数和树脂种类。", "domain",
                Pick("domain", "秘境来源", [AutoDomainTask.TrainingGuideOption, Stock, CurrentGate, ..domains], config.AutoDomainConfig.DomainName),
                Pick("sunday", "全开放日奖励序号", ["1","2","3"]),
                Pick("material", "目标材料", ["请选择材料", ..DomainCatalog.Items.Select(m => m.Name).Distinct().Order()]),
                Number("stock", "目标库存总量", 1, 1, 99999),
                Pick("preference", "培养刷取偏好", ["充分刷取，直到需求满足", AllowCrafting]),
                Number("reserve", "合成预留（%）", 10, 0, 20),
                Pick("fallback", "目标完成后", [Stop, ..domains]),
                Pick("nextSunday", "备选奖励序号", ["1","2","3"]), fight, team, runs, resin,
                Number("retry", "复活重试次数", 3, 0, 10), Number("wait", "战斗后等待（秒）", 5, 0, 60),
                Toggle("reward", "识别结算奖励", true), Toggle("short", "小步对准古树", true)),
            new("auto_boss", "自动首领讨伐", "传送到首领附近，战斗并用原粹树脂领奖。", "boss",
                Pick("boss", "讨伐目标", AutoBossData.SupportedBossNames.ToArray(), config.AutoBossConfig.BossName),
                fight, team, runs, Number("timeout", "战斗超时（秒）", 240, 30, 3600), Toggle("heal", "每轮后返回神像"),
                Number("retry", "复活重试次数", 3, 0, 10), Toggle("reward", "识别结算奖励", true)),
            new("auto_stygian_onslaught", "自动幽境危战", "活动开放期间，选择首领并自动挑战。", "stygian",
                Pick("boss", "首领编号", ["1","2","3"]), fight, team, runs, resin),
            new("auto_fishing", "全自动钓鱼（单个鱼塘）", "请收起跟宠，在出现钓鱼交互提示的位置启动。", "fish",
                Pick("time", "钓鱼时段", ["全天","白天","夜晚","不调时间"]),
                Number("timeout", "总时限（秒）", 300, 15, 7200), Number("cast", "抛竿超时（秒）", 15, 1, 300)),
            new("auto_ley_line_outcrop", "自动地脉花", "按地区寻找地脉花，战斗并领取经验书或摩拉。", "flower",
                Pick("country", "地区", LeyLineCountries(), "蒙德"),
                Pick("flower", "地脉花类型", ["启示之花","藏金之花"]), fight, team, runs, resin,
                new("friendship", "好感队伍（可选）"), Number("timeout", "战斗超时（秒）", 120, 15, 3600),
                Toggle("loot", "领奖后扫描掉落物"), Number("pickTime", "扫描时长（秒）", 12, 1, 300)),
            new("auto_music_game", "自动千音雅集", "选择游戏当前的垂直六键样式（A S D J K L）。单曲在演奏开始时启动，专辑在主题专辑页启动。", "music",
                Pick("mode", "演奏模式", ["单曲","整张专辑"]), Pick("difficulty", "专辑难度", ["普通","困难","大师","传说","所有"]),
                Pick("theme", "界面样式", ["轻漾涟漪","疏影引蝶映梅红"]), Number("tracks", "每个难度最多演奏（0 为全部）", 0, 0, 99), Toggle("canorus", "专辑要求大音天籁")),
            new("auto_cook", "自动烹饪", "在手动烹饪界面启动，自动判断结束时机。", "cook",
                Number("interval", "检测间隔（毫秒）", 10, 1, 1000), Toggle("stop", "出现自动烹饪时停止", true)),
            new("auto_combo_build", "自动连招（实验）", "识别队伍，将角色资料发给所选模型生成行为树。构建成功后可测试运行。", "combo",
                Pick("provider", "模型接口", ["OpenAI 兼容","Anthropic","发鱼站"], combo.Provider switch { "anthropic" => "Anthropic", "fishrelief" => "发鱼站", _ => "OpenAI 兼容" }),
                new("endpoint", "服务地址"), new("model", "模型名称", combo.ModelName),
                new("key", "API 密钥（仅本次）", Kind: SoloInput.Secret), new("prompt", "额外要求", Kind: SoloInput.Lines)),
            new("auto_artifact_salvage", "自动分解圣遗物", "低星将直接分解。五星按规则筛选，最后由你复核并手动分解。", "artifact",
                Pick("stars", "快速分解星级上限", ["1","2","3","4"]), Toggle("five", "额外筛选五星圣遗物"),
                new("sets", "五星套装筛选"), Number("max", "五星检查上限", 10, 1, 1000),
                new("script", "五星 JavaScript 规则", Kind: SoloInput.Lines)),
            new("redeem_code", "自动使用兑换码", "每行一个，自动去重。使用系统剪贴板，兑换码不保存到配置。", "ticket",
                new SoloField("codes", "兑换码（仅本次）", Kind: SoloInput.Codes)),
            new("claim_mail", "领取邮件", "领取当前邮箱内可领取的附件。", "mail"),
            new("claim_encounter_points", "领取历练点", "在冒险之证中领取可用的历练点奖励。", "book"),
            new("claim_daily_rewards", "领取每日奖励", "前往冒险家协会领取每日奖励并处理派遣。", "gift",
                Pick("country", "协会所在地", Countries("冒险家协会"), "蒙德"), team),
            new("serenitea_pot_rewards", "尘歌壶一键收取", "收取洞天宝钱和好感，不购买物品。", "pot",
                Pick("teleport", "进入方式", ["地图传送","背包道具"])),
            new("claim_battle_pass", "领取纪行", "检查并领取纪行任务和等级奖励。", "book"),
            new("craft_condensed_resin", "合成浓缩树脂", "前往合成台，按数量与原粹树脂保留值合成。", "craft",
                Pick("country", "合成台所在地", Countries("合成台"), "枫丹"), Number("count", "合成数量", 1, 1, 5),
                Number("reserve", "保留原粹树脂", 0, 0, 200))
        ];
    }
}
