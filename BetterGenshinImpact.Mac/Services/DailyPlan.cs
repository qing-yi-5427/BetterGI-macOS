using System;
using System.Globalization;
using System.Linq;

namespace BetterGenshinImpact.Mac.Services;

/// <summary>本地一条龙时刻表。始终使用北京时间，修改设置不追溯已过的时段。</summary>
public sealed record DailyPlan(bool Enabled, string Morning, string Evening, DateTimeOffset Since)
{
    /// <summary>取当前北京时间。</summary>
    public static DateTimeOffset Now => DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8));

    /// <summary>两个有效且不同的时间点。</summary>
    public bool Valid => Parse(Morning, out var am) && Parse(Evening, out var pm) && am < pm;

    /// <summary>仅接受 24 小时制的小时与分钟。</summary>
    private static bool Parse(string text, out TimeOnly value) =>
        TimeOnly.TryParseExact(text, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out value);

    /// <summary>返回最近一次和下一次触发时间。</summary>
    public (DateTimeOffset Last, DateTimeOffset Next) Around(DateTimeOffset now)
    {
        if (!Valid) throw new InvalidOperationException("定时时间无效");
        var day = new DateTimeOffset(now.Date, now.Offset);
        Parse(Morning, out var am);
        Parse(Evening, out var pm);
        var first = day.Add(am.ToTimeSpan());
        var second = day.Add(pm.ToTimeSpan());
        if (now < first) return (second.AddDays(-1), first);
        return now < second ? (first, second) : (second, first.AddDays(1));
    }

    /// <summary>旧时段交给执行器检查是否已超时，超时仅报告。</summary>
    public string? Due(DateTimeOffset now)
    {
        if (!Enabled || !Valid) return null;
        var last = Around(now).Last;
        return last < Since ? null : last.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture);
    }
}
