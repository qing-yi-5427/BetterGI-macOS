using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.AutoFight.Script;
using Microsoft.Extensions.Logging;

namespace BetterGenshinImpact.Mac.Services;

/// <summary>独立任务自动匹配时读取当前用户的一条龙策略，不向程序包写入个人队伍。</summary>
internal static class DailyTeamScript
{
    private sealed record Settings(string File, string[] Slots, string Strategy);

    /// <summary>限默认自动匹配目录。显式指定的文件和子目录保持原有含义。</summary>
    internal static CombatScript? Load(string directory)
    {
        var root = Path.GetFullPath(Global.Absolute("User/AutoFight"));
        if (Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)) != Path.TrimEndingDirectorySeparator(root))
            return null;
        var path = Path.Combine(DailyClient.Root, "team.json");
        if (!File.Exists(path)) return null;
        try
        {
            return Parse(File.ReadAllText(path));
        }
        catch (Exception ex)
        {
            App.GetLogger<CombatScriptBag>().LogWarning("无法载入一条龙配队策略，保留本地脚本匹配。原因 {Reason}", ex.GetType().Name);
            return null;
        }
    }

    /// <summary>仅接受匹配四名队员的策略。文件名用于日志展示，不用作文件路径。</summary>
    internal static CombatScript Parse(string json)
    {
        var value = JsonSerializer.Deserialize<Settings>(json);
        if (value?.Slots is not { Length: 4 } || value.Slots.Any(string.IsNullOrWhiteSpace) ||
            value.Slots.Distinct(StringComparer.Ordinal).Count() != 4 || string.IsNullOrWhiteSpace(value.Strategy) ||
            string.IsNullOrWhiteSpace(value.File) || Path.GetFileName(value.File) != value.File ||
            !value.File.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("一条龙队伍配置不完整");
        CombatScript script;
        try { script = CombatScriptParser.ParseContext(value.Strategy); }
        catch (ArgumentException ex) { throw new InvalidDataException("一条龙战斗指令无效", ex); }
        if (script.CombatCommands.Count == 0 || !script.AvatarNames.SetEquals(value.Slots))
            throw new InvalidDataException("配队与战斗指令不一致");
        script.Name = "一条龙 · " + Path.GetFileNameWithoutExtension(value.File);
        return script;
    }
}
