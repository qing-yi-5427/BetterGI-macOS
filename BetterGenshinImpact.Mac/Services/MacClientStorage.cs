using System;
using System.IO;
using BetterGenshinImpact.Core.Config;

namespace BetterGenshinImpact.Mac.Services;

/// <summary>资源在只读程序包中，客户端数据由当前用户独立持有。</summary>
internal static class MacClientStorage
{
    /// <summary>只在首次启动时初始化范例。迁移过的目录以及用户主动删除的范例都保持原样。</summary>
    internal static void Initialize(string binaries, string data)
    {
        Directory.CreateDirectory(data);
        Global.StartUpPath = data;
        Global.ResourcePath = binaries;
        Directory.SetCurrentDirectory(data);
        var user = Global.Absolute("User");
        if (Directory.Exists(user)) return;

        var defaults = Path.GetFullPath(Path.Combine(binaries, "../Resources/Defaults/User"));
        // 直接运行开发输出时不导入 bin 中可能遗留的个人数据。
        var staging = Path.Combine(data, ".defaults-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            if (Directory.Exists(defaults))
            {
                foreach (var file in Directory.EnumerateFiles(defaults, "*", SearchOption.AllDirectories))
                {
                    var relative = Path.GetRelativePath(defaults, file);
                    if (relative.Equals("config.json", StringComparison.OrdinalIgnoreCase)) continue;
                    var copy = Path.Combine(staging, relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                    File.Copy(file, copy);
                }
            }
            Directory.Move(staging, user);
        }
        finally
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, true);
        }
    }
}
