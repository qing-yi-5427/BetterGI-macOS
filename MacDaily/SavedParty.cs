#nullable enable
using System.Text.Json;
using BetterGenshinImpact.Core.Recognition.OCR;
using OpenCvSharp;

/// <summary>只使用游戏已保存的四人队伍，不编辑编队、角色或装备。</summary>
internal static partial class Lab
{
    /// <summary>记录实际切换前的队伍和翻页数，异常退出后也能核对。</summary>
    sealed record PartyReturn(string[] Original, string[] Goal, int Steps);

    /// <summary>界面状态和按游戏站位顺序读出的四个名字。</summary>
    sealed record PartyPage(bool Active, string[] Names);

    /// <summary>跨阶段共享，和主程序的用户配置分开存储。</summary>
    static string ReturnFile => Path.Combine(root, "logs", "party-return.json");

    /// <summary>不允许空位、重复角色或超出游戏队伍上限的记录。</summary>
    static bool ValidRoster(string[] names) => names is { Length: 4 }
        && names.Distinct().Count() == 4
        && names.All(n => !string.IsNullOrWhiteSpace(n) && n.Length <= 30 && n.All(char.IsLetterOrDigit));

    /// <summary>任何未完成的切队都需要先核验原记录和当前配置。</summary>
    static PartyReturn ReadReturn()
    {
        var saved = JsonSerializer.Deserialize<PartyReturn>(File.ReadAllText(ReturnFile));
        Need(saved != null && ValidRoster(saved.Original) && ValidRoster(saved.Goal)
             && !saved.Original.SequenceEqual(saved.Goal) && saved.Steps is >= 1 and <= 26,
             "上一次切队记录不完整，未修改出战队伍");
        return saved!;
    }

    /// <summary>执行出战动作之前原子提交，不覆盖其他轮次的恢复记录。</summary>
    static void RecordReturn(PartyReturn saved)
    {
        string temp = ReturnFile + "." + Guid.NewGuid() + ".tmp";
        try
        {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(file, saved);
                file.Flush(true);
            }
            File.Move(temp, ReturnFile);
        }
        finally { File.Delete(temp); }
    }

    /// <summary>重新读取队伍配置，防止预览期间计划已经改变。</summary>
    static void CheckSwitchSetting(string[] goal)
    {
        var settings = JsonSerializer.Deserialize<TeamConfig>(File.ReadAllText(TeamFile));
        Need(settings?.SwitchSavedParty == true && ValidRoster(settings.Slots) && settings.Slots.SequenceEqual(goal),
             "未启用临时切队或队伍配置已变化，停止切换");
    }

    /// <summary>实际四人不一致时，只有明确启用的战斗方案才可以预览已保存的队伍。</summary>
    static void PrepareParty()
    {
        if (!NeedsTeam && !File.Exists(ReturnFile)) return;
        if (!File.Exists(ReturnFile) && !Team.Value.SwitchSavedParty)
        {
            CheckTeam();
            return;
        }
        var current = PartyRoster(false);
        Need(ValidRoster(current), "未能核实原队四个站位");
        if (File.Exists(ReturnFile))
        {
            var saved = ReadReturn();
            if (current.SequenceEqual(saved.Original))
                File.Delete(ReturnFile);
            else
            {
                CheckSwitchSetting(saved.Goal);
                Need(current.SequenceEqual(saved.Goal), "当前出战队伍与上次记录不符，未切队");
                Console.WriteLine("已核实上次切队记录，结束时恢复原队");
                if (!NeedsTeam) RestoreParty();
                return;
            }
        }
        if (!NeedsTeam || current.SequenceEqual(Slots)) return;
        CheckSwitchSetting(Slots);
        FixedStrategy();
        SwitchParty(new PartyReturn(current, Slots, 0), false);
        Need(PartyRoster(false).SequenceEqual(Slots), "未核实切队后四人站位，禁止继续战斗");
        Console.WriteLine("已临时切到已保存的培养队");
    }

    /// <summary>先核对培养队，再按相反方向和相同页数查找原队。</summary>
    static void RestoreParty()
    {
        if (!File.Exists(ReturnFile)) return;
        World();
        var saved = ReadReturn();
        var current = PartyRoster(false);
        if (!current.SequenceEqual(saved.Original))
        {
            CheckSwitchSetting(saved.Goal);
            Need(current.SequenceEqual(saved.Goal), "出战阵容与未完成的切队记录不符，已保留记录");
            SwitchParty(saved, true);
            Need(PartyRoster(false).SequenceEqual(saved.Original), "未核实恢复原队，请检查游戏");
        }
        File.Delete(ReturnFile);
        Console.WriteLine("已通过大世界四个头像核实恢复原队");
    }

    /// <summary>仅在指定区域识别整词，绝不使用相似度或名字子串。</summary>
    static HashSet<string> PartyWords(Mat image, Rect area, double scale = 1.65)
    {
        using var crop = new Mat(image, area);
        using var enlarged = new Mat();
        Cv2.Resize(crop, enlarged, new Size(), scale, scale, InterpolationFlags.Cubic);
        return OcrFactory.Paddle.OcrResult(enlarged).Regions.Where(r => r.Score > .5)
            .Select(r => r.Text.Replace(" ", "")).ToHashSet();
    }

    /// <summary>同时检查标题、固定按钮、状态和四个位置。名字缺失时只能继续浏览。</summary>
    static PartyPage? ReadPartyPage(Mat frame, PartyReturn saved)
    {
        if (!PartyWords(frame, new Rect(0, 0, 315, 125)).Contains("队伍配置") ||
            !PartyWords(frame, new Rect(1150, 957, 365, 113)).Contains("快速编队")) return null;
        var action = PartyWords(frame, new Rect(1550, 957, 308, 95));
        if (action.Contains("已出战") == action.Contains("出战")) return null;
        int[] left = [340, 662, 1004, 1320];
        int[] widths = [220, 234, 240, 240];
        int[] centers = [460, 800, 1130, 1460];
        var names = new string[4];
        for (int i = 0; i < 4; i++)
        {
            var words = PartyWords(frame, new Rect(left[i], 235, widths[i], 131));
            var possible = new HashSet<string> {saved.Original[i], saved.Goal[i]};
            if (!possible.Overlaps(words))
                words = PartyWords(frame, new Rect(centers[i] - 143, 125, 286, 331), 1.8);
            possible.IntersectWith(words);
            names[i] = possible.Count == 1 ? possible.Single() : "";
        }
        return new PartyPage(action.Contains("已出战"), names);
    }

    /// <summary>只有同一游戏窗口处于菜单交互模式时才采样。</summary>
    static PartyPage WaitPartyPage(PartyReturn saved)
    {
        long deadline = Environment.TickCount64 + 7500;
        while (Environment.TickCount64 < deadline)
        {
            Thread.Sleep(180);
            Guard();
            if ((privateInput.Send(0).flags & 15) != 7) continue;
            using var frame = privateInput.Frame();
            var page = ReadPartyPage(frame, saved);
            if (page != null) return page;
        }
        throw new InvalidOperationException("未识别到队伍配置和出战按钮，停止切换");
    }

    /// <summary>核对两次当前队伍和两次候选队伍，只提交一次出战操作。</summary>
    static void SwitchParty(PartyReturn saved, bool restore)
    {
        Guard();
        CheckSwitchSetting(saved.Goal);
        Need(MainUI() && (privateInput.Send(0).flags & 8) != 0, "切队前不在大世界");
        var start = restore ? saved.Goal : saved.Original;
        var target = restore ? saved.Original : saved.Goal;
        K("L", 2550);
        for (int i = 0; i < 2; i++)
        {
            var first = WaitPartyPage(saved);
            Need(first.Active && first.Names.SequenceEqual(start), "当前队伍与大世界头像不符");
        }
        int limit = restore ? saved.Steps : 26;
        for (int n = 1; n <= limit; n++)
        {
            T(restore ? 36 : 923, 270, 950);
            var page = WaitPartyPage(saved);
            Need(!page.Active, "已经回到当前队伍，未找到匹配的已保存队伍");
            if ((restore && n != limit) || !page.Names.SequenceEqual(target)) continue;
            var again = WaitPartyPage(saved);
            Need(!again.Active && again.Names.SequenceEqual(target), "候选队伍已变化，未出战");
            CheckSwitchSetting(saved.Goal);
            if (!restore) RecordReturn(saved with { Steps = n });
            T(842, 511, 1700);
            if ((privateInput.Send(0).flags & 15) == 7)
            {
                var active = WaitPartyPage(saved);
                Need(active.Active && active.Names.SequenceEqual(target), "未能确定出战结果，不重试");
                K("ESCAPE", 1450);
            }
            Need(MainUI() && (privateInput.Send(0).flags & 8) != 0, "切队后未回到大世界");
            return;
        }
        throw new InvalidOperationException("没有找到站位完全一致的已保存队伍");
    }
}
