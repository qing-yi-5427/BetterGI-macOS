using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.AutoDomain;
using BetterGenshinImpact.Mac.Services;

namespace BetterGenshinImpact.Mac.Views;

/// <summary>独立任务卡片列表。界面只收集参数，任务执行和校验留在服务层。</summary>
internal sealed class SoloPanel : StackPanel
{
    private readonly MacSoloSettings _settings;
    private readonly AllConfig _config;
    private readonly Func<MacSoloPlan,Task<string>> _run;
    private readonly Func<bool> _occupied;
    private readonly List<(SoloCard Card, Border Row)> _rows = [];
    private readonly List<Button> _starts = [];
    private readonly TextBlock _status = Text("");
    private readonly TextBlock _count = Text("");
    private readonly TextBox _filter = new() { Watermark = "搜索独立任务", MinWidth = 130 };
    private bool _running;
    private string? _runningId;

    /// <summary>连接客户端与一条龙的互斥状态。</summary>
    internal SoloPanel(MacEngineService engine, DailyClient daily)
        : this(engine.Config, new MacSoloSettings(Path.Combine(DailyClient.Root, "solo.json")),
            engine.RunCardAsync, () => daily.Running || engine.IsBusy)
    {
        daily.Changed += RefreshButtons;
        engine.StateChanged += () => Dispatcher.UIThread.Post(RefreshButtons);
    }

    /// <summary>可独立装载页面，测试时注入无输入的执行通道。</summary>
    internal SoloPanel(AllConfig config, MacSoloSettings settings, Func<MacSoloPlan,Task<string>> run, Func<bool> occupied)
    {
        Spacing = 8;
        _config = config;
        _settings = settings;
        _run = run;
        _occupied = occupied;
        var search = GridFor("*,Auto,Auto");
        var clear = new Button { Content = "清空" };
        clear.Click += (_, _) => _filter.Text = "";
        Put(search, _filter, 0);
        Put(search, clear, 1);
        Put(search, _count, 2);
        Children.Add(search);
        _status.IsVisible = false;
        Children.Add(_status);
        Dictionary<string, Dictionary<string,string>> saved = [];
        try { saved = settings.Load(); }
        catch (Exception ex) { Notice(_status, "无法读取独立任务设置 · " + ex.Message); }
        try
        {
            foreach (var card in MacSoloCatalog.Create(config))
            {
                var row = BuildCard(card, saved.GetValueOrDefault(card.Id) ?? []);
                _rows.Add((card, row));
                Children.Add(row);
            }
        }
        catch (Exception ex) { Notice(_status, "加载任务失败 · " + ex.Message); }
        _filter.TextChanged += (_, _) => Filter();
        Filter();
        RefreshButtons();
    }

    /// <summary>只改变可见性，搜索不丢弃未保存的编辑。</summary>
    private void Filter()
    {
        var q = _filter.Text?.Trim() ?? "";
        var found = 0;
        foreach (var (card, row) in _rows)
        {
            var match = (card.Title + " " + card.Hint + " " + card.Id).Contains(q, StringComparison.OrdinalIgnoreCase);
            row.IsVisible = match || card.Id == _runningId;
            if (match) found++;
        }
        _count.Text = q == "" ? $"共 {_rows.Count} 项" : $"匹配 {found} 项";
    }

    /// <summary>执行期间保持停止按钮可用，其余启动按钮互斥。</summary>
    private void RefreshButtons()
    {
        var enable = !_running && !_occupied();
        foreach (var button in _starts) button.IsEnabled = enable;
    }

    /// <summary>任务标题与描述支持窄窗口换行。</summary>
    private static TextBlock Text(string content, bool title = false) => new()
    {
        Text = content, FontSize = title ? 15 : 13, FontWeight = title ? FontWeight.SemiBold : FontWeight.Normal,
        VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap,
        Opacity = title ? 1 : .81
    };

    /// <summary>栅格公共间距。</summary>
    private static Grid GridFor(string columns) => new() { ColumnDefinitions = new ColumnDefinitions(columns), ColumnSpacing = 12 };

    /// <summary>放置栅格项。</summary>
    private static void Put(Grid grid, Control control, int column)
    {
        Grid.SetColumn(control, column);
        grid.Children.Add(control);
    }

    /// <summary>就地展示反馈，即使收起日志也能看到任务结果。</summary>
    private static void Notice(TextBlock target, string message)
    {
        target.Text = message;
        target.IsVisible = message.Length != 0;
    }

    /// <summary>创建输入控件，选项被移除时保持未选中，禁止静默改变目标。</summary>
    private static Control Editor(SoloField f, string value)
    {
        return f.Kind switch
        {
            SoloInput.Options => new ComboBox { ItemsSource = f.Choices, SelectedItem = value, HorizontalAlignment = HorizontalAlignment.Stretch },
            SoloInput.Toggle => new CheckBox { IsChecked = value == "true" },
            _ => new TextBox
            {
                Text = value, AcceptsReturn = f.Kind is SoloInput.Lines or SoloInput.Codes,
                MinHeight = f.Kind is SoloInput.Lines or SoloInput.Codes ? 76 : 30,
                MaxHeight = 175, TextWrapping = f.Kind is SoloInput.Lines or SoloInput.Codes ? TextWrapping.Wrap : TextWrapping.NoWrap,
                PasswordChar = f.Kind == SoloInput.Secret ? '●' : '\0',
                Watermark = f.Kind == SoloInput.Number ? $"{f.Min} – {f.Max}" : f.Key switch
                {
                    "script" => "用 ArtifactStat 判断，并给 Output 赋布尔值",
                    "codes" => "每行输入一个兑换码",
                    "team" => "当前队伍",
                    "endpoint" => "兼容服务地址",
                    "sets" => "留空不限套装",
                    _ => ""
                }
            }
        };
    }

    /// <summary>读取当前控件值，布局不影响控件中保留的草稿。</summary>
    private static string Value(Control control) => control switch
    {
        TextBox box => box.Text ?? "",
        ComboBox list => list.SelectedItem?.ToString() ?? "",
        CheckBox toggle => toggle.IsChecked == true ? "true" : "false",
        _ => throw new InvalidOperationException("不支持的任务参数")
    };

    /// <summary>创建独立卡片。展开、保存和执行均关联稳定任务 ID。</summary>
    private Border BuildCard(SoloCard card, Dictionary<string,string> saved)
    {
        var outer = new StackPanel { Spacing = 10 };
        var border = new Border
        {
            Child = outer, Padding = new Thickness(14,13), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1)
        };
        border.Bind(Border.BackgroundProperty, border.GetResourceObservable("CardBackgroundFillColorDefaultBrush"));
        border.Bind(Border.BorderBrushProperty, border.GetResourceObservable("CardStrokeColorDefaultBrush"));
        AutomationProperties.SetAutomationId(border, "Solo_" + card.Id);

        var header = GridFor("26,*,Auto,Auto");
        Put(header, SoloIcons.Draw(card.Icon), 0);
        var labels = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        labels.Children.Add(Text(card.Title, true));
        labels.Children.Add(Text(card.Hint));
        Put(header, labels, 1);
        var start = new Button { Content = card.Id == "auto_combo_build" ? "构建" : "启动", VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetAutomationId(start, "Run_" + card.Id);
        _starts.Add(start);
        Put(header, start, 2);
        var more = new Button { Content = "⌄", FontSize = 17, Width = 34, VerticalAlignment = VerticalAlignment.Center,
            HorizontalContentAlignment = HorizontalAlignment.Center, BorderThickness = new Thickness(0), Background = Brushes.Transparent };
        AutomationProperties.SetName(more, "设置" + card.Title);
        AutomationProperties.SetAutomationId(more, "Expand_" + card.Id);
        ToolTip.SetTip(more, "展开或收起设置");
        Put(header, more, 3);
        outer.Children.Add(header);
        var form = new StackPanel { Spacing = 8, IsVisible = false, Margin = new Thickness(6,2,6,2) };
        var hint = Text("");
        hint.IsVisible = false;
        outer.Children.Add(form);
        outer.Children.Add(hint);
        var inputs = new Dictionary<string, Control>();
        var fields = new Dictionary<string, Grid>();
        foreach (var f in card.Fields)
        {
            var field = GridFor("145,*");
            var editor = Editor(f, f.Temporary ? "" : saved.GetValueOrDefault(f.Key, f.Initial));
            AutomationProperties.SetName(editor, f.Label);
            AutomationProperties.SetAutomationId(editor, card.Id + "_" + f.Key);
            Put(field, Text(f.Label), 0);
            Put(field, editor, 1);
            inputs.Add(f.Key, editor);
            fields.Add(f.Key, field);
            form.Children.Add(field);
        }
        // 只展示当前模式的额外参数，不丢弃改动。
        void UpdateFields()
        {
            if (card.Id == "auto_artifact_salvage")
                foreach (var key in new[] { "sets", "max", "script" }) fields[key].IsVisible = Value(inputs["five"]) == "true";
            if (card.Id == "auto_music_game")
                fields["difficulty"].IsVisible = fields["canorus"].IsVisible = Value(inputs["mode"]) == "整张专辑";
            if (card.Id == "auto_combo_build")
                fields["endpoint"].IsVisible = fields["key"].IsVisible = Value(inputs["provider"]) != "发鱼站";
            if (card.Id == "auto_fight")
                foreach (var key in new[] { "hold", "skip", "burst" })
                    fields[key].IsVisible = Value(inputs["guardian"]) != "不指定";
            if (card.Id == "auto_wood") fields["limit"].IsVisible = Value(inputs["ocr"]) == "true";
            if (inputs.ContainsKey("loot")) fields["pickTime"].IsVisible = Value(inputs["loot"]) == "true";
            if (card.Id == "auto_domain")
            {
                bool Multiple(string key) => DomainCatalog.Dungeons.Any(x => x.Name == Value(inputs[key]) && x.Kind != "圣遗物");
                var source = Value(inputs["domain"]);
                var planning = source == AutoDomainTask.TrainingGuideOption || source == MacSoloCatalog.Stock;
                fields["material"].IsVisible = fields["stock"].IsVisible = source == MacSoloCatalog.Stock;
                fields["sunday"].IsVisible = Multiple("domain");
                fields["fallback"].IsVisible = fields["preference"].IsVisible = planning;
                fields["reserve"].IsVisible = planning && Value(inputs["preference"]) == MacSoloCatalog.AllowCrafting;
                fields["nextSunday"].IsVisible = planning && Multiple("fallback");
            }
        }
        foreach (var box in inputs.Values.OfType<ComboBox>()) box.SelectionChanged += (_, _) => UpdateFields();
        foreach (var toggle in inputs.Values.OfType<CheckBox>()) toggle.IsCheckedChanged += (_, _) => UpdateFields();
        UpdateFields();
        Dictionary<string,string> Values() => inputs.ToDictionary(x => x.Key, x => Value(x.Value));
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        if (card.Fields.Any(f => !f.Temporary))
        {
            var save = new Button { Content = "保存设置" };
            AutomationProperties.SetAutomationId(save, "Save_" + card.Id);
            save.Click += (_, _) =>
            {
                try { _settings.Save(card, Values()); Notice(hint, "设置已保存"); }
                catch (Exception ex) { Notice(hint, ex.Message); }
            };
            buttons.Children.Add(save);
        }
        if (card.Id == "auto_combo_build")
        {
            var test = new Button { Content = "测试运行" };
            test.Click += async (_, _) => await Run(true);
            _starts.Add(test);
            buttons.Children.Add(test);
        }
        if (card.Fields.Length == 0) form.Children.Add(Text("此任务无需设置。请在游戏内准备好相应界面后启动。"));
        if (buttons.Children.Count > 0) form.Children.Add(buttons);
        more.Click += (_, _) => Expand(!form.IsVisible);
        void Expand(bool open)
        {
            form.IsVisible = open;
            more.Content = open ? "⌃" : "⌄";
        }
        start.Click += async (_, _) => await Run(false);
        async Task Run(bool test)
        {
            if (_running || _occupied()) { Notice(hint, "请先停止当前任务"); return; }
            _running = true;
            _runningId = card.Id;
            RefreshButtons();
            try
            {
                var values = Values();
                var plan = MacSoloPlan.Create(card, values, _config, test);
                if (!test && Confirmation(card.Id, values) is { } text)
                {
                    if (TopLevel.GetTopLevel(this) is not Window owner || !await Confirm(owner, card.Title, text)) return;
                }
                if (_occupied()) { Notice(hint, "其他任务已开始，本次未执行"); return; }
                foreach (var field in card.Fields.Where(f => f.Temporary))
                    ((TextBox)inputs[field.Key]).Text = "";
                Notice(hint, "运行中 · 按 F11 停止");
                var result = await _run(plan);
                Notice(hint, result);
            }
            catch (Exception ex)
            {
                Expand(true);
                Notice(hint, ex.Message);
            }
            finally
            {
                _runningId = null;
                _running = false;
                RefreshButtons();
                Filter();
            }
        }
        return border;
    }

    /// <summary>每次显式确认会消耗资源的手动操作，保存设置不会触发执行。</summary>
    private static string? Confirmation(string id, Dictionary<string,string> v) => id switch
    {
        "auto_combo_build" => $"将把当前队伍的角色资料和额外要求发送至{v["provider"]}服务" +
            (v["provider"] != "发鱼站" && v["endpoint"] != "" ? $"（{new Uri(v["endpoint"]).Host}）" : "") +
            "，用于生成连招。确认继续？",
        "auto_artifact_salvage" => $"将快速分解 {v["stars"]} 星及以下圣遗物。" +
            (v["five"] == "true" ? $"还会按脚本筛选最多 {v["max"]} 件五星圣遗物，五星仅勾选，需你复核后手动分解。" : "不处理五星。") + "分解无法撤销。",
        "auto_domain" => $"{v["domain"]}" +
            (v["domain"] == MacSoloCatalog.Stock ? $" · {v["material"]}目标库存 {v["stock"]}" : "") +
            (v["domain"] == MacSoloCatalog.Stock || v["domain"] == AutoDomainTask.TrainingGuideOption ? $"，完成后{v["fallback"]}" : "") +
            $"。{v["resin"]}，共用最多 {v["rounds"]} 次领奖额度。不使用脆弱或须臾树脂。",
        "auto_stygian_onslaught" or "auto_ley_line_outcrop" =>
            $"{v["resin"]}，最多领奖 {v["rounds"]} 次。不使用脆弱或须臾树脂。",
        "auto_boss" => $"将讨伐{v["boss"]}，最多用原粹树脂领奖 {v["rounds"]} 次。",
        "craft_condensed_resin" => $"将消耗原粹树脂和晶核，至少保留 {v["reserve"]} 点原粹树脂，合成最多 {v["count"]} 个浓缩树脂。",
        "redeem_code" => "会用兑换码覆盖当前剪贴板并在游戏内提交，原剪贴板内容不会恢复。",
        _ => null
    };

    /// <summary>取消为默认焦点，关窗不执行。</summary>
    private static Task<bool> Confirm(Window owner, string title, string message)
    {
        var dialog = new Window { Title = title, Width = 418, SizeToContent = SizeToContent.Height, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var body = new StackPanel { Margin = new Thickness(22), Spacing = 20 };
        body.Children.Add(Text(message));
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = "取消", IsCancel = true };
        var accept = new Button { Content = "确认执行" };
        cancel.Click += (_, _) => dialog.Close(false);
        accept.Click += (_, _) => dialog.Close(true);
        actions.Children.Add(cancel);
        actions.Children.Add(accept);
        body.Children.Add(actions);
        dialog.Content = body;
        dialog.Opened += (_, _) => cancel.Focus();
        return dialog.ShowDialog<bool>(owner);
    }
}
