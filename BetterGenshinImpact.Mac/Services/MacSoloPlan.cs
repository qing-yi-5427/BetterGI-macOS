using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.AutoArtifactSalvage;
using BetterGenshinImpact.GameTask.AutoBoss;
using BetterGenshinImpact.GameTask.AutoCombo.ComboBuild;
using BetterGenshinImpact.GameTask.AutoCombo.ComboRun;
using BetterGenshinImpact.GameTask.AutoDomain;
using BetterGenshinImpact.GameTask.AutoFight;
using BetterGenshinImpact.GameTask.AutoFight.Strategy;
using BetterGenshinImpact.GameTask.AutoFishing;
using BetterGenshinImpact.GameTask.AutoGeniusInvokation;
using BetterGenshinImpact.GameTask.AutoLeyLineOutcrop;
using BetterGenshinImpact.GameTask.AutoMusicGame;
using BetterGenshinImpact.GameTask.AutoStygianOnslaught;
using BetterGenshinImpact.GameTask.AutoWood;
using BetterGenshinImpact.GameTask.Common.Job;
using BetterGenshinImpact.GameTask.Common.Resin;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.GameTask.SoloTask.Execution;
using BetterGenshinImpact.GameTask.UseRedeemCode;
using Microsoft.ClearScript.V8;

namespace BetterGenshinImpact.Mac.Services;

/// <summary>单次运行的参数快照。任务实例始终由主仓在绑定游戏后创建。</summary>
internal sealed record MacSoloPlan(SoloTaskDescriptor Task, object Parameter, AllConfig Config, bool ComboTest)
{
    /// <summary>仅对本轮文本重新编号，不改牌组、原策略文件或按角色名称引用的行动。</summary>
    internal static string ArrangeDeck(string text, string order)
    {
        if (order == "123") return text;
        if (order.Length != 3 || !order.Order().SequenceEqual("123"))
            throw new InvalidDataException("角色顺序需要包含 1、2、3 各一次。");
        var assigned = new HashSet<char>();
        var result = Regex.Replace(text, @"(?m)^([ \t]*角色[ \t]*)([123])(?=[ \t]*=)", m =>
        {
            var index = m.Groups[2].Value[0];
            if (!assigned.Add(index)) throw new InvalidDataException("策略的角色编号重复。");
            return m.Groups[1].Value + (order.IndexOf(index) + 1);
        });
        if (assigned.Count != 3) throw new InvalidDataException("此策略没有完整的角色定义，无法调整顺序。");
        return result;
    }

    /// <summary>连招测试只消费上次成功构建的行为树，不发送新请求。</summary>
    public async Task<SoloTaskRunResult> Execute(CancellationToken token)
    {
        var runner = new TaskRunner();
        if (ComboTest)
        {
            var session = AutoComboRuntime.Session ?? throw new InvalidOperationException("请先构建连招");
            return await runner.RunSoloTaskAsync(rt => new AutoComboRunTask(rt, Config, session),
                new AutoFightParam { FightFinishDetectEnabled = true }, requestToken: token);
        }
        if (Task.TaskId == AutoComboBuildTask.TaskId) AutoComboRuntime.Session = null;
        return await runner.RunSoloTaskAsync(Task, Parameter, config: Config, requestToken: token);
    }

    /// <summary>仅使用明确允许的树脂。不在独立任务中自动补充树脂。</summary>
    private static ResinUsage Usage(int rounds, string choice, ResinUsageCapability capability)
    {
        var usage = new ResinUsage
        {
            Mode = ResinUsageMode.RunCount, RunCount = rounds,
            Allowed = new() { Original = choice != "仅浓缩", Condensed = choice is "仅浓缩" or "浓缩和原粹" },
            OriginalTier = choice switch
            {
                "仅原粹 · 20 点" or "浓缩和原粹" => OriginalResinTier.Only20,
                "仅原粹 · 优先 40 点" => OriginalResinTier.Prefer40,
                _ => OriginalResinTier.Default
            }
        };
        if (usage.Validate(capability) is { } error) throw new InvalidDataException(error.ToString());
        return usage;
    }

    /// <summary>按行整理输入，拒绝不符合兑换码格式的多余内容。</summary>
    private static UseRedemptionCodeParam Redeem(string input)
    {
        var codes = input.Split(['\r','\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (codes.Count == 0 || codes.Any(c => !Regex.IsMatch(c, "^[A-Za-z0-9]+$")))
            throw new InvalidDataException("请输入兑换码，每行一条，仅限字母和数字");
        return new UseRedemptionCodeParam { Codes = codes };
    }

    /// <summary>只有显式开启并提供规则时才进入五星筛选，识别异常立即终止。</summary>
    private static AutoArtifactSalvageTaskParam Artifact(int star, bool five, string script, string sets, int max)
    {
        if (five && !Regex.IsMatch(script, @"\bOutput\s*=(?!=)"))
            throw new InvalidDataException("五星筛选须填写 JavaScript 规则，并将布尔结果赋给 Output");
        if (five)
        {
            // 先检查本机 V8 及脚本语法，不执行脚本，不在快速分解后才发现语法错误。
            using var engine = new V8ScriptEngine(V8ScriptEngineFlags.UseCaseInsensitiveMemberBinding | V8ScriptEngineFlags.DisableGlobalMembers);
            using var compiled = engine.Compile(script);
        }
        return new AutoArtifactSalvageTaskParam(star, five ? script : null, five ? sets : null, five ? max : null, RecognitionFailurePolicy.Abort);
    }

    /// <summary>只有多种奖励的秘境才使用全开放日序号。</summary>
    private static DomainChoice FixedDomain(string name, int reward) => new()
    {
        Mode = "fixed", Domain = name,
        Reward = DomainCatalog.Dungeons.Any(d => d.Name == name && d.Kind == "圣遗物") ? 0 : reward
    };

    /// <summary>从卡片值生成主仓参数，不修改全局策略、推送或定时方案。</summary>
    public static MacSoloPlan Create(SoloCard card, IReadOnlyDictionary<string,string> values, AllConfig config, bool test = false)
    {
        string V(string key) => values[key].Trim();
        bool On(string key) => V(key) == "true";
        int N(string key) => int.Parse(V(key));
        string Strategy()
        {
            var strategy = CombatStrategyResolver.Parse(V("strategy"));
            if (!strategy.Exists) throw new InvalidDataException("未找到战斗策略，请重新选择");
            return strategy.Path;
        }
        if (test && (card.Id != "auto_combo_build" || AutoComboRuntime.Session == null))
            throw new InvalidOperationException("请先构建连招");
        foreach (var field in card.Fields) field.Validate(V(field.Key));
        var id = card.Id;
        if (id == "auto_music_game")
        {
            if (V("mode") == "整张专辑") id = "auto_album";
            config = config.ForMusic(V("difficulty"), On("canorus"));
            config.AutoMusicGameConfig.UseClassicColors = V("theme") == "疏影引蝶映梅红";
            config.AutoMusicGameConfig.TrackLimit = N("tracks");
        }
        if (id == "auto_combo_build" && !test)
        {
            var provider = V("provider") switch
            {
                "Anthropic" => AutoComboLlmProvider.Anthropic, "发鱼站" => AutoComboLlmProvider.FishRelief,
                _ => AutoComboLlmProvider.OpenAiCompatible
            };
            var endpoint = AutoComboLlmEndpoint.Resolve(V("endpoint"), provider, out var loopback);
            if (endpoint is { } uri && (uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0))
                throw new InvalidDataException("服务地址不能包含账号、密钥或查询参数");
            if (V("key").Length == 0 && AutoComboLlmEndpoint.RequiresApiKey(provider, loopback))
                throw new InvalidDataException("请填写模型服务的 API 密钥");
            var managed = provider == AutoComboLlmProvider.FishRelief;
            config = config.ForCombo(provider, managed ? "" : V("endpoint"), V("model"), managed ? "" : V("key"), V("prompt"));
        }
        var descriptor = MacSoloCatalog.Registry.Get(id);
        object param;
        switch (id)
        {
            case "auto_genius_invokation":
                config = config.ForDuel(N("delay"));
                param = new GeniusInvokationTaskParam(ArrangeDeck(File.ReadAllText(Global.Absolute("User/AutoGeniusInvokation/" + V("deck"))), V("order")));
                break;
            case "auto_wood":
                config = config.ForWood(N("delay"), On("teapot"), On("ocr"));
                param = new WoodTaskParam(N("rounds"), N("limit"));
                break;
            case "auto_cook":
                config = config.ForCook(N("interval"), On("stop"));
                param = descriptor.CreateDefaultParam();
                break;
            case "auto_fishing":
                if (N("cast") > N("timeout")) throw new InvalidDataException("抛竿超时不能大于总时限");
                param = new AutoFishingTaskParam(N("timeout"), N("cast"), V("time") switch
                {
                    "全天" => FishingTimePolicy.All, "白天" => FishingTimePolicy.Daytime,
                    "夜晚" => FishingTimePolicy.Nighttime, _ => FishingTimePolicy.DontChange
                }, false, null);
                break;
            case "auto_fight":
                param = new AutoFightParam(Strategy(), config.AutoFightConfig)
                {
                    Timeout = N("timeout"), FightFinishDetectEnabled = On("detect"), PickDropsAfterFightEnabled = On("loot"),
                    GuardianAvatar = V("guardian") == "不指定" ? "" : V("guardian"),
                    GuardianAvatarHold = On("hold"), GuardianCombatSkip = On("skip"),
                    EnableCombatTargeting = On("target"), BurstEnabled = On("burst"), PickDropsAfterFightSeconds = N("pickTime")
                };
                break;
            case "auto_domain":
                if (V("domain") == MacSoloCatalog.Stock && !DomainCatalog.Items.Any(m => m.Name == V("material")))
                    throw new InvalidDataException("请选择需要刷取的材料");
                var domain = new AutoDomainParam(Strategy())
                {
                    PartyName = V("team"), ReviveRetryCount = N("retry"), FightEndDelay = N("wait"),
                    DomainRoundNum = N("rounds"), ResinUsage = Usage(N("rounds"), V("resin"), ResinCapabilities.Domain),
                    AutoArtifactSalvage = false, ShortMovement = On("short"), LeftRightMoveTimes = On("short") ? 1 : 3,
                    RewardRecognitionEnabled = On("reward")
                };
                // 和一条龙共用主仓库存解析及手动秘境校验。独立运行不引用任何定时计划。
                if (V("domain") != MacSoloCatalog.CurrentGate)
                {
                    var choice = V("domain") switch
                    {
                        AutoDomainTask.TrainingGuideOption => new DomainChoice(),
                        MacSoloCatalog.Stock => new DomainChoice { Mode = "stock", Material = V("material"), Target = N("stock") },
                        _ => FixedDomain(V("domain"), N("sunday"))
                    };
                    DomainCatalog.Validate(choice, false);
                    DomainCatalog.Apply(domain, new DomainPlan
                    {
                        Preference = V("preference") == MacSoloCatalog.AllowCrafting ? 0 : 1, ReservePercent = N("reserve")
                    }, choice);
                    domain.TrainingGuideRewardRecognitionEnabled = choice.Planning && On("reward");
                    if (choice.Planning && V("fallback") != MacSoloCatalog.Stop)
                    {
                        var next = FixedDomain(V("fallback"), N("nextSunday"));
                        DomainCatalog.Validate(next, true);
                        domain.TrainingGuideFallbackDomainName = next.Domain;
                        domain.TrainingGuideFallbackSundaySelectedValue = next.Reward.ToString();
                    }
                }
                param = domain;
                break;
            case "auto_boss":
                var boss = AutoBossParam.CreateWithoutDefaultConfig(Strategy());
                boss.BossName = V("boss");
                boss.TeamName = V("team");
                boss.Timeout = N("timeout");
                boss.ReviveRetryCount = N("retry");
                boss.RewardRecognitionEnabled = On("reward");
                boss.ReturnToStatueAfterEachRound = On("heal");
                boss.ResinUsage = Usage(N("rounds"), "仅原粹", ResinCapabilities.Boss);
                param = boss;
                break;
            case "auto_stygian_onslaught":
                param = new AutoStygianOnslaughtParam(new AutoStygianOnslaughtConfig { StrategyName = V("strategy") })
                {
                    BossNum = N("boss"), CombatScriptBagPath = Strategy(), FightTeamName = V("team"),
                    AutoArtifactSalvage = false,
                    ResinUsage = Usage(N("rounds"), V("resin"), ResinCapabilities.StygianOnslaught)
                };
                break;
            case "auto_ley_line_outcrop":
                _ = Strategy();
                if (V("team") == "" && V("friendship") != "") throw new InvalidDataException("设置好感队伍时也要填写战斗队伍");
                param = new AutoLeyLineOutcropParam(new AutoLeyLineOutcropConfig())
                {
                    Country = V("country"), LeyLineOutcropType = V("flower"), Team = V("team"), Timeout = N("timeout"),
                    FightConfig = new() { StrategyName = V("strategy"), Timeout = N("timeout") },
                    FriendshipTeam = V("friendship"), ScanDropsAfterRewardSeconds = N("pickTime"),
                    ScanDropsAfterRewardEnabled = On("loot"), IsGoToSynthesizer = false,
                    ResinUsage = Usage(N("rounds"), V("resin"), ResinCapabilities.LeyLineOutcrop)
                };
                break;
            case "auto_artifact_salvage":
                param = Artifact(N("stars"), On("five"), V("script"), V("sets"), N("max"));
                break;
            case "redeem_code":
                param = Redeem(V("codes"));
                break;
            case "claim_daily_rewards":
                param = new DailyRewardsParam { Country = V("country"), PartyName = V("team") };
                break;
            case "serenitea_pot_rewards":
                param = new SereniteaPotParam { TeleportType = V("teleport"), SecretTreasureObjects = [] };
                break;
            case "craft_condensed_resin":
                param = new CraftCondensedResinParam { Country = V("country"), MinResinToKeep = N("reserve"), CraftCount = N("count") };
                break;
            default:
                param = descriptor.CreateDefaultParam();
                break;
        }
        if (!descriptor.ParamType.IsInstanceOfType(param)) throw new InvalidOperationException("任务参数类型与主仓不一致");
        return new MacSoloPlan(descriptor, param, config, test);
    }
}
