using System;
using System.Linq;
using Avalonia.Controls;
using BetterGenshinImpact.Core.Config;

namespace BetterGenshinImpact.Mac.Views;

/// <summary>只在当前窗口保留选择。跟随主仓赶路列表，不写入队伍或一条龙设置。</summary>
internal static class RouteTravelOptions
{
    /// <summary>列表首项是普通移动，其余选项直接取自路线配置。</summary>
    public static void Initialize(ComboBox picker)
    {
        picker.ItemsSource = new PathingPartyConfig().HurryOnAvatarList
            .Where(s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.Ordinal)
            .Prepend("不使用技能").ToArray();
        picker.SelectedIndex = 0;
    }

    /// <summary>未选、默认项或未知项均不启用赶路技能。</summary>
    public static string Selection(ComboBox picker) =>
        picker.SelectedIndex > 0 && picker.SelectedItem is string name &&
        new PathingPartyConfig().HurryOnAvatarList.Contains(name) ? name : string.Empty;
}
