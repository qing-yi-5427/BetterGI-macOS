using System;
using System.Linq;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using BetterGenshinImpact.Mac.Services;

namespace BetterGenshinImpact.Mac.Views;

/// <summary>单项自动秘境编辑器。所有更改先保留在草稿中，取消不影响下一轮。</summary>
internal sealed class DomainEditor : Window
{
    private readonly MacFlow _flow;
    private readonly DomainPlan _draft;
    private readonly StackPanel _body = new() { Spacing = 14 };
    private readonly TextBlock _status = Text("");
    private readonly Action<DomainPlan> _save;
    private readonly Button[] _tabs = new Button[8];
    private int _day = -1;
    private static readonly string[] Days = ["每日默认", "周一", "周二", "周三", "周四", "周五", "周六", "周日"];
    private static readonly Dictionary<string,string> Modes = new()
    {
        ["talent"]="按培养计划筛选天赋材料", ["guide"]="跟随游戏培养计划", ["fixed"]="指定秘境",
        ["stock"]="指定材料和目标库存", ["artifact"]="按角色圣遗物推荐刷取", ["stop"]="停止，保留剩余树脂"
    };
    private static readonly IBrush Outline = new SolidColorBrush(Color.Parse("#28808080"));

    /// <summary>使用同一张窗口编辑默认、按周覆盖和完成后的分支。</summary>
    public DomainEditor(MacFlow flow, DomainPlan plan, Action<DomainPlan> save)
    {
        _flow = flow;
        _draft = OneDragonPlans.Clone(plan);
        _save = save;
        Title = "自动秘境设置 · BetterGI";
        Width = 734; Height = 745; MinWidth = 664; MinHeight = 540;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Margin = new Thickness(22,20,22,18), RowSpacing = 14 };
        var header = new StackPanel { Spacing = 10 };
        header.Children.Add(Pair(Text("秘境刷取设置", 21), Hint("国服  ·  每日 04:00 切换")));
        var tabs = new Grid { ColumnDefinitions = new ColumnDefinitions("1.36*,*,*,*,*,*,*,*"), ColumnSpacing = 5 };
        for (int i = 0; i < _tabs.Length; i++)
        {
            int index = i;
            var b = _tabs[i] = ButtonFor(Days[i], () => { _day = index - 1; Render(); });
            b.HorizontalAlignment = HorizontalAlignment.Stretch;
            b.HorizontalContentAlignment = HorizontalAlignment.Center;
            Grid.SetColumn(b, i);
            tabs.Children.Add(b);
        }
        header.Children.Add(tabs);
        header.Children.Add(Hint("可按星期单独设置。前置条件只检查库存，首领讨伐由任务列表单独控制。"));
        grid.Children.Add(header);
        var scroller = new ScrollViewer { Content = _body };
        Grid.SetRow(scroller, 1);
        grid.Children.Add(scroller);
        var confirm = ButtonFor("保存秘境设置", Save);
        confirm.Classes.Add("accent");
        var footer = Pair(_status, Row(ButtonFor("取消", Close), confirm));
        Grid.SetRow(footer, 2);
        grid.Children.Add(footer);
        Content = grid;
        Render();
    }

    /// <summary>按当前日期和模式生成关联字段。</summary>
    private void Render()
    {
        _body.Children.Clear();
        for (var i = 0; i < _tabs.Length; i++)
        {
            _tabs[i].Classes.Set("accent", i == _day + 1);
            _tabs[i].Content = Days[i] + (_draft.Weekly.ContainsKey(i-1) ? " ·" : "");
        }
        var primary = Section(_day < 0 ? "每日刷取" : Days[_day+1]+"刷取");
        var inherit = _day >= 0 && !_draft.Weekly.ContainsKey(_day);
        if (_day >= 0)
        {
            primary.Children.Add(Check("沿用每日默认", inherit, enabled =>
            {
                if (enabled) _draft.Weekly.Remove(_day);
                else _draft.Weekly[_day] = OneDragonPlans.Clone(_draft.Default);
                Render();
            }));
        }
        var entry = _draft.Weekly.GetValueOrDefault(_day) ?? _draft.Default;
        if (inherit) primary.Children.Add(Text("当前沿用  ·  " + entry.Description));
        else
        {
            Source(primary, entry, false);
            var bosses = _flow.TaskOrder.Where(id => _flow.TaskDefinitions[id] == "自动首领讨伐" &&
                _flow.Options[id].BossRoute != "").ToArray();
            if (bosses.Length > 0)
            {
                var labels = bosses.Select(id => $"任务 {_flow.TaskOrder.IndexOf(id)+1} · {_flow.ResolveBoss(id).Material} × {_flow.Options[id].BossTarget}");
                primary.Children.Add(Field("前置条件", Select(labels.Prepend("无").ToArray(),
                    Array.IndexOf(bosses, entry.BossTaskId)+1, i => entry.BossTaskId = i == 0 ? "" : bosses[i-1])));
            }
        }
        var resin = Section("原粹树脂");
        resin.Children.Add(Field("领奖档位", Select(["优先 40 点，余量用 20 点", "只用 20 点"], _draft.PreferOriginal40 ? 0 : 1,
            index => _draft.PreferOriginal40 = index == 0)));
        resin.Children.Add(Hint("普通秘境、备选和幽境危战共用。先扣除保留树脂，培养只差一份时用 20 点。双倍领奖计为一场。"));
        var events = Section("幽境危战 · 困难");
        events.Children.Add(Check("紊乱爆发期优先挑战，暂停首领和培养刷本", _draft.PrioritizeStygianBurst,
            enabled => { _draft.PrioritizeStygianBurst = enabled; Render(); }));
        if (_draft.PrioritizeStygianBurst)
        {
            events.Children.Add(Field("挑战首领", Select(["第 1 位", "第 2 位", "第 3 位"], _draft.StygianBoss - 1,
                index => _draft.StygianBoss = index + 1)));
            events.Children.Add(Hint("每轮先查看活动页。爆发期结束后恢复原计划。难度或状态不明时暂停消耗树脂。多项开启时以第一项为准。"));
        }
        if (entry.Planning)
        {
            var after = Section("培养完成后");
            Source(after, _draft.Fallback, true);
            after.Children.Add(Hint(entry.Mode == "talent"
                ? "所选材料都确认够用后才切换。入口未开放或库存不明时保留树脂。"
                : entry.Mode == "stock" ? "库存达标后才切换。未开放或无法核实库存时停止。"
                : "按提升指南选择可刷材料。计划已完成或确认无可刷秘境时切换，识别失败时停止。"));
            var pref = Section("刷取偏好");
            pref.Children.Add(Field("刷取方式", Select(["适量刷取，考虑合成收益", "充分刷取，直到需求满足"], _draft.Preference, i =>
            {
                _draft.Preference = i;
                Render();
            })));
            if (_draft.Preference == 0)
                pref.Children.Add(Field("合成收益预留", Select(Enumerable.Range(0,21).Select(i => i+"%").ToArray(),
                    _draft.ReservePercent, v => _draft.ReservePercent = v)));
            pref.Children.Add(Hint("完成后操作与刷取偏好由本任务各日期共用。主目标和备选共用本任务的次数及树脂预算。"));
        }
        else _body.Children.Add(Hint("指定秘境直接刷取，不会转去备选。其他日期的培养设置仍保留。"));
        _status.ClearValue(ForegroundProperty);
        _status.Text = "今天  ·  " + _draft.Resolve(DailyPlan.Now).Description;
    }

    /// <summary>统一编辑来源与备选。备选不能递归进入培养计划。</summary>
    private void Source(StackPanel host, DomainChoice item, bool fallback)
    {
        var modes = (fallback ? new[]{"stop","fixed","stock"} : new[]{"guide","talent","fixed","stock"}).ToList();
        if (_flow.ArtifactRoutes.Count > 0) modes.Add("artifact");
        host.Children.Add(Field(fallback ? "剩余树脂" : "秘境来源",
            Select(modes.Select(k => Modes[k]).ToArray(), modes.IndexOf(item.Mode), index =>
            {
                item.Mode = modes[index];
                item.Domain = item.Material = "";
                item.Target = item.Reward = 0;
                item.Families = [];
                Render();
            })));
        switch (item.Mode)
        {
            case "talent":
                var names = DomainCatalog.Items.Where(m => !m.Weapon).Select(m => m.Domain).Distinct().ToArray();
                host.Children.Add(Field("天赋秘境", Select(names, Array.IndexOf(names, item.Domain), i =>
                {
                    item.Domain = names[i];
                    item.Families = [];
                    Render();
                })));
                var families = DomainCatalog.Items.Where(m => !m.Weapon && m.Domain == item.Domain)
                    .Select(m => m.Family).Distinct().ToArray();
                if (families.Length > 0)
                    host.Children.Add(Field("材料系列", Row(families.Select(f =>
                        Check(f, item.Families.Contains(f), on =>
                        {
                            item.Families = on ? item.Families.Append(f).Distinct().ToArray() :
                                item.Families.Where(v => v != f).ToArray();
                        })).ToArray())));
                break;
            case "guide":
                host.Children.Add(Hint("读取游戏内提升指南中的天赋和武器材料需求，按库存自动计算次数。"));
                break;
            case "fixed":
                PickDomain(host, item);
                break;
            case "stock":
                PickStock(host, item);
                break;
            case "artifact":
                var routes = _flow.ArtifactRoutes;
                host.Children.Add(Field("推荐路线", Select(routes.Select(r => $"{r.Character} · {r.Material} / {r.Name}").ToArray(),
                    routes.FindIndex(r => r.Name == item.Domain), i => item.Domain = routes[i].Name)));
                break;
        }
    }

    /// <summary>用主仓传送点和奖励表构建可选项，不在客户端写死副本名单。</summary>
    private void PickDomain(StackPanel host, DomainChoice item)
    {
        var options = DomainCatalog.Dungeons.ToArray();
        var i = Array.FindIndex(options, d => d.Name == item.Domain);
        string Caption(DomainCatalog.Dungeon d) => $"{d.Kind}  ·  {d.Country}  /  {d.Name}";
        host.Children.Add(Field("选择秘境", Select(options.Select(Caption).ToArray(), i, k =>
        {
            item.Domain = options[k].Name;
            item.Reward = 0;
            Render();
        })));
        if (i < 0) return;
        var d = options[i];
        if (d.Rewards.Length > 0) host.Children.Add(Hint("可获奖励  ·  " + string.Join("、", d.Rewards)));
        if (d.Kind == "圣遗物") return;
        host.Children.Add(Field("全开奖励", Select(["沿用游戏默认", "第 1 项", "第 2 项", "第 3 项"],
            item.Reward, k => item.Reward = k)));
        host.Children.Add(Hint("序号仅在周日或限时全开时生效，平日按当天开放的奖励刷取。要限定具体材料，请选「指定材料和目标库存」。"));
    }

    /// <summary>材料先按天赋或武器的秘境缩小范围，再选完整名称和目标库存。</summary>
    private void PickStock(StackPanel host, DomainChoice item)
    {
        var options = DomainCatalog.Items;
        var dungeons = DomainCatalog.Dungeons.Where(d => options.Any(o => o.Domain == d.Name)).ToArray();
        var material = options.FirstOrDefault(x => x.Name == item.Material);
        var source = material?.Domain ?? item.Domain;
        if (material == null && item.Material != "") item.Material = "";
        var ix = Array.FindIndex(dungeons, d => d.Name == source);
        host.Children.Add(Field("材料来源", Select(dungeons.Select(d => $"{d.Kind}  ·  {d.Country}  /  {d.Name}").ToArray(), ix, k =>
        {
            item.Domain = dungeons[k].Name;
            item.Material = "";
            item.Target = 0;
            Render();
        })));
        if (ix < 0) return;
        var names = options.Where(x => x.Domain == source).Select(x => x.Name).ToArray();
        host.Children.Add(Field("完整材料名", Select(names, Array.IndexOf(names, item.Material), k =>
        {
            item.Material = names[k];
        })));
        var amount = new TextBox { Text = item.Target > 0 ? item.Target.ToString() : "", Watermark = "请输入 1 到 99999", MaxLength = 5 };
        amount.TextChanged += (_, _) => item.Target = int.TryParse(amount.Text, out var n) ? n : 0;
        host.Children.Add(Field("目标库存", amount));
        host.Children.Add(Hint("填写想拥有的总数，已有数量会扣除。需要多种材料时可复制自动秘境任务分别设置。"));
    }

    /// <summary>一次性校验全部周计划，避免跨日期误刷。</summary>
    private void Save()
    {
        try
        {
            void Verify(DomainChoice choice, string label, bool fallback)
            {
                try { DomainCatalog.Validate(choice, fallback); }
                catch (Exception ex) { throw new InvalidOperationException(label + " · " + ex.Message); }
            }
            Verify(_draft.Default, "每日默认", false);
            foreach (var (day, item) in _draft.Weekly) Verify(item, Days[day + 1], false);
            Verify(_draft.Fallback, "完成后", true);
            _draft.Validate();
            _save(_draft);
            Close();
        }
        catch (Exception ex) { _status.Text = ex.Message; _status.Foreground = Brushes.IndianRed; }
    }

    /// <summary>分组容器。</summary>
    private StackPanel Section(string title)
    {
        var body = new StackPanel { Spacing = 9 };
        body.Children.Add(Text(title, 16));
        _body.Children.Add(new Border { Child = body, Padding = new Thickness(16,12),
            BorderBrush = Outline, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9) });
        return body;
    }

    private static TextBlock Text(string text, int size = 13) => new()
    {
        Text = text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center,
        FontSize = size, FontWeight = size > 14 ? FontWeight.SemiBold : FontWeight.Normal
    };
    private static TextBlock Hint(string s) { var text = Text(s); text.Opacity = .73; return text; }
    private static Grid Field(string label, Control input) => GridPair(Text(label), input, "108,*");
    private static Grid Pair(Control left, Control right) => GridPair(left, right, "*,Auto");
    private static Grid GridPair(Control left, Control right, string columns)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(columns), ColumnSpacing = 10 };
        Grid.SetColumn(right, 1);
        grid.Children.Add(left);
        grid.Children.Add(right);
        return grid;
    }
    private static StackPanel Row(params Control[] controls)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var c in controls) row.Children.Add(c);
        return row;
    }
    private static Button ButtonFor(string text, Action action)
    {
        var b = new Button { Content = text };
        b.Click += (_,_) => action();
        return b;
    }
    private static CheckBox Check(string text, bool value, Action<bool> update)
    {
        var c = new CheckBox { Content = text, IsChecked = value, MinHeight = 28 };
        c.Click += (_,_) => update(c.IsChecked == true);
        return c;
    }
    private static ComboBox Select(string[] names, int index, Action<int> change)
    {
        var c = new ComboBox { ItemsSource = names, SelectedIndex = index, PlaceholderText = "请选择",
            HorizontalAlignment = HorizontalAlignment.Stretch, MaxDropDownHeight = 315 };
        c.SelectionChanged += (_,_) =>
        {
            if (c.SelectedIndex >= 0 && c.SelectedIndex != index)
            {
                index = c.SelectedIndex;
                change(index);
            }
        };
        return c;
    }
}
