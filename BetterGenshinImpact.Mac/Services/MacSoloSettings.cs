using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace BetterGenshinImpact.Mac.Services;

/// <summary>独立任务偏好按主仓 ID 分开保存，不接触一条龙任务快照。</summary>
internal sealed class MacSoloSettings(string file)
{
    // 只允许写入已声明的持久化字段，禁止落盘密钥及兑换码。
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>文件无法解析时保留原件，提示用户检查。</summary>
    public Dictionary<string, Dictionary<string, string>> Load()
    {
        if (!File.Exists(file)) return [];
        var data = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(File.ReadAllText(file));
        if (data == null || data.Values.Any(v => v == null || v.Values.Any(x => x == null)))
            throw new InvalidDataException("独立任务设置格式错误，请检查 solo.json");
        return data;
    }

    /// <summary>每次只替换本卡片，按相同目录中的临时文件原子写入。</summary>
    public void Save(SoloCard card, IReadOnlyDictionary<string,string> values)
    {
        var safe = new Dictionary<string,string>();
        foreach (var field in card.Fields.Where(f => !f.Temporary))
        {
            var value = values[field.Key].Trim();
            field.Validate(value);
            if (field.Key == "endpoint" && value.Length > 0 &&
                (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") ||
                    uri.UserInfo != "" || uri.Query != "" || uri.Fragment != ""))
                throw new InvalidDataException("服务地址仅支持不含账号、密钥和查询参数的 HTTP 或 HTTPS 地址");
            safe.Add(field.Key, value);
        }
        var all = Load();
        all[card.Id] = safe;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var tmp = file + "." + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(tmp, JsonSerializer.Serialize(all, Options));
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(tmp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            File.Move(tmp, file, true);
        }
        finally { File.Delete(tmp); }
    }
}
