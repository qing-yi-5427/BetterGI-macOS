using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using BetterGenshinImpact.Mac.Services;

namespace BetterGenshinImpact.Mac.Views;

/// <summary>按 ID 维护任务列表和选中项。编辑只影响下一轮执行。</summary>
internal sealed class FlowEditor : StackPanel
{
    private readonly DailyClient _daily;
    private readonly StackPanel _bindings;
    private string? _selected;
    private readonly TextBlock _error = Label("");
    private OneDragonPlans Plans => _daily.Plans!;
    private MacFlow Flow => Plans.Current;
    private static readonly IBrush Selection = new SolidColorBrush(Color.Parse("#202782E8"));

    /// <summary>加载当前选中配置。</summary>
    public FlowEditor(DailyClient daily, StackPanel bindings)
    {
        _daily = daily;
        _bindings = bindings;
        Spacing = 10;
        Refresh();
    }

    /// <summary>排版辅助。</summary>
    private static TextBlock Label(string text, bool title = false) => new()
    {
        Text = text, FontSize = title ? 15 : 13, TextWrapping = TextWrapping.Wrap,
        FontWeight = title ? FontWeight.SemiBold : FontWeight.Normal,
        VerticalAlignment = VerticalAlignment.Center
    };

    /// <summary>水平按钮组。</summary>
    private static StackPanel Row(params Control[] controls)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        foreach (var c in controls) row.Children.Add(c);
        return row;
    }

    /// <summary>左右排列，左侧自适应。</summary>
    private static Grid Pair(Control left, Control right)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 6 };
        Grid.SetColumn(right, 1);
        grid.Children.Add(left);
        grid.Children.Add(right);
        return grid;
    }

    /// <summary>响应一个明确动作。</summary>
    private static Button Btn(string text, Action action, string? hint = null)
    {
        var b = new Button { Content = text, Padding = new Thickness(9, 4), FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center, MinWidth = 28 };
        if (hint != null) ToolTip.SetTip(b, hint);
        b.Click += (_, _) => action();
        return b;
    }

    /// <summary>只提交真实的状态变化。</summary>
    private static CheckBox Check(string text, bool value, Action<bool> change)
    {
        var box = new CheckBox { Content = text, IsChecked = value, FontSize = 13, MinHeight = 30 };
        box.Click += (_, _) => change(box.IsChecked == true);
        return box;
    }

    /// <summary>下拉选项使用固定索引映射，避免同名任务串改。</summary>
    private static ComboBox Choices(string[] labels, int index, Action<int> change)
    {
        var c = new ComboBox { ItemsSource = labels, SelectedIndex = index, HorizontalAlignment = HorizontalAlignment.Stretch, FontSize = 13 };
        c.SelectionChanged += (_, _) =>
        {
            if (c.SelectedIndex >= 0 && c.SelectedIndex != index) change(c.SelectedIndex);
        };
        return c;
    }

    /// <summary>应用单次原子编辑并反馈验证错误。</summary>
    private void Edit(Action<OneDragonPlans> op)
    {
        string? error = null;
        try { _daily.EditFlow(op); }
        catch (Exception ex) { error = ex.Message; }
        Refresh();
        if (error != null) { _error.Text = error; _error.IsVisible = true; }
    }

    /// <summary>为新建、复制、改名和删除提供显式确认。</summary>
    private void ProfilePrompt(string command)
    {
        Refresh();
        var target = Flow.Id;
        var text = new TextBox { Text = command switch { "新建" => "", "复制" => Flow.Name + " 副本", _ => Flow.Name },
            MaxLength = 25, Watermark = "配置名称" };
        var delete = command == "删除";
        var panel = Pair(delete ? Label("删除配置「" + Flow.Name + "」？") : text,
            Row(Btn("确认" + command, () => Edit(all =>
            {
                var current = all.Profiles.Single(p => p.Id == target);
                var name = text.Text?.Trim() ?? "";
                if (delete)
                {
                    if (all.Profiles.Count == 1) throw new InvalidOperationException("至少保留一套配置");
                    if (all.Morning == target || all.Evening == target) throw new InvalidOperationException("请先更改早晚定时绑定");
                    all.Profiles.Remove(current);
                    all.Selected = all.Profiles.First().Id;
                }
                else if (command == "改名") current.Name = name;
                else
                {
                    var p = command == "新建" ? MacFlow.Preset() : OneDragonPlans.Clone(current);
                    p.Name = name;
                    p.Id = Guid.NewGuid().ToString();
                    p.NextTaskId = "";
                    all.Profiles.Add(p);
                    all.Selected = p.Id;
                }
            })), Btn("取消", Refresh)));
        Children.Insert(1, panel);
        if (!delete) { text.Focus(); text.SelectAll(); }
    }

    /// <summary>绘制配置、任务列表、详情和时段绑定。</summary>
    public void Refresh()
    {
        Children.Clear();
        _bindings.Children.Clear();
        if (_daily.Plans == null) { Children.Add(Label("流程配置读取失败，已阻止自动执行。")); return; }
        _error.IsVisible = false;
        var p = Flow;
        var profiles = Plans.Profiles;
        var names = profiles.Select(f => f.Name).ToArray();
        var selector = Choices(names, profiles.IndexOf(p), i => Edit(s => s.Selected = profiles[i].Id));
        var tools = Row();
        foreach (var cmd in new[] { "新建", "复制", "改名", "删除" })
            tools.Children.Add(Btn(cmd, () => ProfilePrompt(cmd), cmd + "配置"));
        tools.Children.Add(Btn("重载", () =>
        {
            try { _daily.ReloadFlows(); Refresh(); }
            catch (Exception ex) { _error.Text = ex.Message; _error.IsVisible = true; }
        }, "从 flows.json 重新加载配置"));
        Children.Add(Pair(selector, tools));
        Children.Add(_error);
        var add = new ComboBox { ItemsSource = MacFlow.Names, PlaceholderText = "＋ 添加任务", MinWidth = 120, FontSize = 13 };
        add.SelectionChanged += (_, _) =>
        {
            if (add.SelectedItem is string name) Edit(all => _selected = all.Current.Add(name));
        };
        var summary = Label($"任务列表   {p.TaskEnabledList.Values.Count(v => v)} / {p.TaskOrder.Count}", true);
        var domains = p.TaskOrder.Where(k => p.TaskDefinitions[k] == "自动秘境").ToArray();
        Children.Add(Pair(summary, domains.Length == 1
            ? Row(Btn("秘境设置", () => OpenDomain(domains[0])), add) : add));
        if (_selected == null || !p.TaskOrder.Contains(_selected)) _selected = p.TaskOrder.FirstOrDefault();
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 12 };
        var list = new StackPanel { Spacing = 3 };
        var scroll = new ScrollViewer { Content = list, MaxHeight = 312 };
        grid.Children.Add(scroll);
        foreach (var id in p.TaskOrder) AddRow(list, id);
        if (_selected is { } selected)
        {
            var detail = Options(selected);
            Grid.SetColumn(detail, 1);
            grid.Children.Add(detail);
        }
        Children.Add(grid);
        if (!p.TaskEnabledList.Values.Any(v => v))
            Children.Add(Label("当前配置没有启用的任务，手动和定时均不会启动游戏。"));
        if (p.NextTaskId != "")
            Children.Add(Pair(Label("下一轮从「" + p.TaskDefinitions[p.NextTaskId] + "」开始"), Btn("取消起点", () => Edit(s => s.Current.NextTaskId = ""))));
        Children.Add(Row(Check("完成后退出原神", p.ExitGame, v => Edit(s => s.Current.ExitGame = v)),
            Check("QQ 结果推送", p.Notify, v => Edit(s => s.Current.Notify = v))));
        var tip = Label("拖动左侧手柄排序，右键管理任务。配置自动保存，下一轮生效。");
        tip.Opacity = .74;
        Children.Add(tip);
        var ids = profiles.Select(f => f.Id).Prepend("").ToArray();
        var labels = names.Prepend("跟随当前配置").ToArray();
        var am = Choices(labels, Array.IndexOf(ids, Plans.Morning), i => Edit(s => s.Morning = ids[i]));
        var pm = Choices(labels, Array.IndexOf(ids, Plans.Evening), i => Edit(s => s.Evening = ids[i]));
        am.Width = pm.Width = 146;
        _bindings.Children.Add(Row(Label("早间"), am, Label("  晚间"), pm));
    }

    /// <summary>任务可拖动，也可通过方向按钮和上下文菜单编辑。</summary>
    private void AddRow(StackPanel list, string id)
    {
        var flow = Flow;
        var order = flow.TaskOrder;
        var pos = order.IndexOf(id);
        string name = flow.TaskDefinitions[id];
        var handle = Label(" ⠿ ");
        handle.Cursor = new Cursor(StandardCursorType.SizeAll);
        var box = Check("", flow.TaskEnabledList[id], v => Edit(s =>
        {
            s.Current.TaskEnabledList[id] = v;
            if (!v && s.Current.NextTaskId == id) s.Current.NextTaskId = "";
            _selected = id;
        }));
        box.Width = 24;
        ToolTip.SetTip(box, "启用或停用" + name);
        var label = Label((id == flow.NextTaskId ? "▶ " : "") + name);
        label.Opacity = flow.TaskEnabledList[id] ? 1 : .6;
        var row = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(3, 4),
            Background = id == _selected ? Selection : Brushes.Transparent,
            Child = Row(handle, box, label) };
        row.PointerPressed += (_, e) =>
        {
            if (!e.Handled && e.GetCurrentPoint(row).Properties.IsLeftButtonPressed && _selected != id)
            { _selected = id; Refresh(); e.Handled = true; }
        };
        var dragging = false;
        int Target(PointerEventArgs e) => Math.Clamp((int)(e.GetPosition(list).Y / (row.Bounds.Height + list.Spacing)), 0, order.Count - 1);
        handle.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(handle).Properties.IsLeftButtonPressed) return;
            dragging = true;
            e.Pointer.Capture(handle);
            e.Handled = true;
        };
        handle.PointerMoved += (_, e) =>
        {
            if (!dragging) return;
            var at = Target(e);
            for (var k = 0; k < list.Children.Count; k++)
                ((Border)list.Children[k]).Background = k == at ? Selection : Brushes.Transparent;
        };
        handle.PointerReleased += (_, e) =>
        {
            if (!dragging) return;
            var to = Target(e);
            dragging = false;
            e.Pointer.Capture(null);
            _selected = id;
            if (pos == to) Refresh(); else Edit(s => s.Current.Move(id, to));
            e.Handled = true;
        };
        var menu = new ContextMenu();
        foreach (var (title, work) in Commands(id))
        {
            var item = new MenuItem { Header = title };
            item.Click += (_, _) => work();
            menu.Items.Add(item);
        }
        row.ContextMenu = menu;
        list.Children.Add(row);
    }

    /// <summary>将保存结果写回点选的任务，取消时丢弃草稿。</summary>
    private async void OpenDomain(string id)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner) return;
        try
        {
            var profile = Flow.Id;
            var op = Flow.Options[id];
            var editor = new DomainEditor(Flow, op.DomainPlan ?? new(), draft =>
                _daily.EditFlow(all => all.Profiles.Single(p => p.Id == profile).Options[id].DomainPlan = draft));
            await editor.ShowDialog(owner);
            _selected = id;
            Refresh();
        }
        catch (Exception ex) { _error.Text = ex.Message; _error.IsVisible = true; }
    }

    /// <summary>详情和右键菜单使用完全相同的操作。</summary>
    private IEnumerable<(string, Action)> Commands(string id)
    {
        var pos = Flow.TaskOrder.IndexOf(id);
        yield return ("上移", () => Edit(s => s.Current.Move(id, pos - 1)));
        yield return ("下移", () => Edit(s => s.Current.Move(id, pos + 1)));
        yield return ("复制任务", () => Edit(s => _selected = s.Current.Add(s.Current.TaskDefinitions[id], id)));
        yield return ("删除任务", () => Edit(s => s.Current.Remove(id)));
        yield return (Flow.NextTaskId == id ? "取消起点" : "从此执行", () => Edit(s =>
        {
            s.Current.TaskEnabledList[id] = true;
            s.Current.NextTaskId = s.Current.NextTaskId == id ? "" : id;
        }));
    }

    /// <summary>只展示已接通的任务参数，不向游戏传递任意命令。</summary>
    private StackPanel Options(string id)
    {
        var details = new StackPanel { Spacing = 6 };
        var op = Flow.Options[id];
        string name = Flow.TaskDefinitions[id];
        details.Children.Add(Label(name, true));
        void Add(string text, bool value, Action<MacTaskSettings, bool> setter) =>
            details.Children.Add(Check(text, value, v => Edit(s => setter(s.Current.Options[id], v))));
        switch (name)
        {
            case "领取邮件":
                details.Children.Add(Label("打开邮箱并领取全部附件。仅核对领取结果，不删除邮件。"));
                break;
            case "领取尘歌壶奖励":
                Add("收取洞天宝钱", op.Coins, (o,v) => o.Coins = v);
                Add("收取同伴好感", op.Friendship, (o,v) => o.Friendship = v);
                break;
            case "自动秘境":
            case "自动首领讨伐":
                var domain = name == "自动秘境";
                var plan = op.DomainPlan ?? new DomainPlan();
                var choice = plan.Resolve(DailyPlan.Now);
                if (domain) details.Children.Add(Label("今天 · " + choice.Description));
                else if (Flow.BossRoutes.Count == 0)
                    details.Children.Add(Label("尚未配置首领路线。可在此方案的 flows.json 中添加 BossRoutes。"));
                else
                {
                    var routes = Flow.BossRoutes;
                    var pick = Choices(routes.Select(r => r.Name + " · " + r.Material).ToArray(),
                        routes.FindIndex(r => r.Name == op.BossRoute), _ => { });
                    pick.PlaceholderText = "选择首领路线";
                    details.Children.Add(pick);
                    var target = new TextBox { Width = 66, MaxLength = 5, Text = op.BossTarget > 0 ? op.BossTarget.ToString() : "" };
                    details.Children.Add(Row(Label("目标库存"), target, Btn("保存目标", () => Edit(s =>
                    {
                        if (pick.SelectedIndex < 0 || !int.TryParse(target.Text, out var value) || value is < 1 or > 99999)
                            throw new ArgumentException("请选择路线并填写有效目标库存");
                        var task = s.Current.Options[id];
                        task.BossRoute = routes[pick.SelectedIndex].Name;
                        task.BossTarget = value;
                    }))));
                }
                var rounds = Choices(["按缺口", "1 次", "2 次", "3 次", "4 次", "5 次"], op.AutoBossRunCount, i => Edit(s => s.Current.Options[id].AutoBossRunCount = i));
                details.Children.Add(Pair(Label("次数上限"), rounds));
                var reserve = new TextBox { Text = op.MinResinToKeep.ToString(), Width = 54, MaxLength = 3 };
                details.Children.Add(Row(Label("保留树脂"), reserve, Btn("设置", () => Edit(s =>
                {
                    if (!int.TryParse(reserve.Text, out var value)) throw new ArgumentException("请输入 0 到 200");
                    s.Current.Options[id].MinResinToKeep = value;
                }))));
                if (domain)
                {
                    if (choice.Planning) details.Children.Add(Label("完成后 · " + plan.Fallback.Description));
                    details.Children.Add(Btn("配置此秘境", () => OpenDomain(id)));
                }
                else details.Children.Add(Label("每次挑战消耗 40 原粹树脂"));
                break;
            case "领取每日奖励":
                details.Children.Add(Label("核对委托进度并领取可用历练奖励。"));
                Add("完成后领取协会奖励", op.DailyBonus, (o,v) => o.DailyBonus = v);
                break;
            case "探索派遣":
                details.Children.Add(Label("只收已完成队伍，原队重派，不召回。"));
                Add("即将完成时等待约 3 分钟", op.WaitForExpedition, (o,v) => o.WaitForExpedition = v);
                break;
            case "领取纪行奖励":
                Add("领取纪行任务经验", op.PassPoints, (o,v) => o.PassPoints = v);
                Add("领取纪行等级奖励", op.PassRewards, (o,v) => o.PassRewards = v);
                break;
        }
        var commands = Commands(id).ToArray();
        var buttons = Row();
        for (var i = 0; i < 4; i++)
        {
            var item = commands[i];
            var b = Btn(new[] { "↑", "↓", "复制", "删除" }[i], item.Item2, item.Item1);
            if (i == 0) b.IsEnabled = id != Flow.TaskOrder.First();
            if (i == 1) b.IsEnabled = id != Flow.TaskOrder.Last();
            buttons.Children.Add(b);
        }
        details.Children.Add(buttons);
        details.Children.Add(Btn(commands[4].Item1, commands[4].Item2, "仅下一轮生效"));
        return details;
    }
}
