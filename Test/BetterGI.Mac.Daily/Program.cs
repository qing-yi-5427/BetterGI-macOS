using BetterGenshinImpact.GameTask.AutoStygianOnslaught;
using BetterGenshinImpact.Mac.Services;
using System.Text.Json;

// 只验证客户端实际使用的时刻表，无游戏、网络或 GUI 依赖。
var now = new DateTimeOffset(2024, 1, 6, 10, 0, 0, TimeSpan.FromHours(8));
var plan = new DailyPlan(true, "08:00", "18:00", now);
var eve = now.Date.AddHours(18);
var start = new DateTimeOffset(eve, now.Offset);
var am = start.AddHours(14);
bool[] tests = [
    plan.Valid,
    plan.Due(now) == null,
    plan.Due(start.AddSeconds(-1)) == null,
    plan.Around(now).Next == start,
    plan.Due(start) == "20240106-1800",
    plan.Around(start).Next == am,
    plan.Due(am.AddSeconds(-1)) == "20240106-1800",
    plan.Due(am) == "20240107-0800",
    (plan with { Enabled = false }).Due(am) == null,
    !(plan with { Morning = "9:60" }).Valid,
    !(plan with { Morning = "18:00" }).Valid,
    !(plan with { Evening = "04:00" }).Valid,
    JsonSerializer.Deserialize<DailyPlan>(JsonSerializer.Serialize(plan)) == plan
];
for (int i = 0; i < tests.Length; i++)
    if (!tests[i]) throw new Exception($"检查 {i + 1} 未通过");
Console.WriteLine($"通过 {tests.Length} 项客户端时刻表检查");

// 迁移、任务 ID、排序、配置隔离、跨轮持久化和一次性起点。
var temp = Directory.CreateTempSubdirectory();
try
{
    string file = Path.Combine(temp.FullName, "flows.json");
    var plans = OneDragonPlans.Load(file);
    var active = plans.Current;
    if (active.TaskOrder.Count != 7 || active.TaskDefinitions[active.TaskOrder[0]] != "领取邮件" || active.TaskOrder.Any(k => active.TaskEnabledList[k] != (active.TaskDefinitions[k] is not ("自动首领讨伐" or "自动秘境")))) throw new Exception("迁移失败");
    var initial = plans.Snapshot(null, file);
    if (args.Length == 1) File.WriteAllText(args[0], initial);
    var first = active.TaskOrder[0];
    var extra = active.Add(active.TaskDefinitions[first], first);
    active.Options[extra].Coins = false;
    active.Move(extra, 4);
    active.NextTaskId = extra;
    active.TaskEnabledList[first] = false;
    var other = MacFlow.Preset();
    other.Name = "晚间";
    plans.Evening = other.Id;
    plans.Profiles.Add(other);
    plans.Save(file);
    var reload = OneDragonPlans.Load(file);
    if (reload.Resolve("pm").Id != other.Id || reload.Resolve("am").Id != active.Id) throw new Exception("时段绑定失败");
    if (reload.Current.TaskOrder[4] != extra || !reload.Current.Options[first].Coins ||
        reload.Current.Options[extra].Coins || reload.Current.TaskEnabledList[first]) throw new Exception("配置串改");
    var one = JsonSerializer.Deserialize<MacFlow>(reload.Snapshot("am", file))!;
    if (one.NextTaskId != extra || OneDragonPlans.Load(file).Current.NextTaskId != "") throw new Exception("一次性起点错误");
    reload.Current.Remove(extra);
    reload.Save(file);
    if (reload.Current.TaskOrder.Contains(extra)) throw new Exception("删除失败");
    foreach (var id in reload.Current.TaskOrder) reload.Current.TaskEnabledList[id] = false;
    try { reload.Snapshot(null, file); throw new Exception("空配置未拦截"); }
    catch (InvalidOperationException) { }
    Console.WriteLine("迁移、重复任务、排序、早晚绑定、持久化、单次起点、删除及空配置检查通过");
}
finally { temp.Delete(true); }

// 北京时间 04:00 日切，周覆盖只影响当天，旧配置不丢失。
var rule = new DomainPlan();
var monday = new DateTimeOffset(2024,1,8,4,0,0,TimeSpan.FromHours(8));
rule.Weekly[0] = new DomainChoice { Mode="fixed", Domain="测试秘境", Reward=3 };
rule.Fallback = new DomainChoice { Mode="stock", Material="模拟材料", Target=21 };
rule.Validate();
if (rule.Resolve(monday.AddSeconds(-1)).Mode != "guide" || rule.Resolve(monday.ToUniversalTime()).Reward != 3 ||
    rule.Resolve(monday.AddDays(1)).Mode != "guide" || new DomainPlan().Fallback.Mode != "stop")
    throw new Exception("日切或原始设置错误");
var domainFlow = MacFlow.Preset();
var domainId = domainFlow.TaskOrder.Single(k => domainFlow.TaskDefinitions[k]=="自动秘境");
domainFlow.Options[domainId].DomainPlan=rule;
var copyId=domainFlow.Add("自动秘境",domainId);
domainFlow.Options[copyId].DomainPlan!.Weekly.Clear();
var checkedFlow=OneDragonPlans.Clone(domainFlow);
checkedFlow.Validate();
if (checkedFlow.Options[domainId].DomainPlan!.Weekly[0].Reward!=3 ||
    checkedFlow.Options[copyId].DomainPlan!.Weekly.Count!=0 ||
    checkedFlow.Options[domainId].DomainPlan!.Fallback.Target!=21) throw new Exception("秘境参数串改");
if(args.Length==1)File.WriteAllText(args[0]+".domain",JsonSerializer.Serialize(checkedFlow));
foreach(var invalid in new DomainChoice[]{ new(){ Mode="fixed" },new(){Mode="stock",Material="空",Target=0},
    new(){ Mode="stop" }, new(){ Mode="guide",Reward=4}, new(){Mode="unknown"}})
{
    try{ invalid.Validate(false);throw new Exception("未拒绝非法配置"); }catch(InvalidDataException){}
}
Console.WriteLine("日切、早晚任务隔离、库存目标、指定奖励、禁用备选和非法参数检查通过");

// 目标只来自当前配置。引用的首领任务必须可解析，禁用它也不能意外解除库存条件。
var sample=MacFlow.Preset();
var boss=sample.TaskOrder.Single(id=>sample.TaskDefinitions[id]=="自动首领讨伐");
var dungeon=sample.TaskOrder.Single(id=>sample.TaskDefinitions[id]=="自动秘境");
var setup=sample.Options[dungeon].DomainPlan!;
if (sample.Notify || sample.TaskEnabledList[boss] || sample.TaskEnabledList[dungeon] || setup.Default.BossTaskId!="" ||
    sample.BossRoutes.Count+sample.ArtifactRoutes.Count!=0 || setup.Fallback.Mode!="stop")
    throw new Exception("新建配置继承了个人目标");
sample.BossRoutes.Add(new GuideRoute { Character="甲", Name="测试首领", Material="测试掉落", Portrait="Test",
    StartMarker="Start", EndMarker="End", WalkMs=[500], EngageMs=[100,100,100,100] });
sample.Options[boss].BossRoute="测试首领";
sample.Options[boss].BossTarget=9;
sample.TaskEnabledList[dungeon]=true;
setup.Default=new DomainChoice { Mode="talent", Domain="测试秘境", Families=["测试系列"], BossTaskId=boss };
sample.Validate();
var duplicate=OneDragonPlans.Clone(sample);
duplicate.Options[boss].BossTarget=37;
duplicate.Validate();
if (sample.Options[boss].BossTarget!=9 || duplicate.ResolveBoss(boss).Material!="测试掉落")
    throw new Exception("副本覆盖了原方案");
duplicate.Remove(boss);
try { duplicate.Validate(); throw new Exception("失效的任务引用应阻止运行"); } catch (InvalidDataException) {}
setup.Default.Families=[];
try { sample.Validate(); throw new Exception("空系列不能变成刷全部"); } catch (InvalidDataException) {}
Console.WriteLine("空白配置、前置条件、目标隔离、无效引用与空系列检查通过");

// 用户移除邮件任务后，重载不应再自动添加。
var mailTest = MacFlow.Preset();
var mailId = mailTest.TaskOrder.Single(id => mailTest.TaskDefinitions[id]=="领取邮件");
mailTest.Remove(mailId);
var reloaded = OneDragonPlans.Clone(mailTest);
reloaded.Validate();
if (reloaded.TaskDefinitions.ContainsValue("领取邮件")) throw new Exception("邮件开关没有保留");
Console.WriteLine("邮件任务默认启用、删除与重新加载通过");

// 两场独立进入，模拟过场、超时和倒计时内取消，不发送任何游戏输入。
foreach (var frames in new[] { 1, 4, 50, 51, -1 })
{
    using var stop = new CancellationTokenSource();
    var waits = new List<int>();
    var moves = new List<int>();
    int seen = 0;
    Task Wait(int ms, CancellationToken token)
    {
        waits.Add(ms);
        if (frames < 0 && ms == 2000) stop.Cancel();
        return Task.CompletedTask;
    }
    try
    {
        await StygianBattleOpening.RunAsync(() => ++seen >= frames, Wait,
            (ms, token) => { moves.Add(ms); return Task.CompletedTask; }, stop.Token);
        if (frames is < 1 or > 50 || seen != frames || !moves.SequenceEqual(new[] { 1200 }) ||
            !waits.SequenceEqual(Enumerable.Repeat(200, frames).Append(2000)))
            throw new Exception("幽境开场顺序或时长错误");
    }
    catch (TimeoutException) when (frames == 51 && seen == 50 && moves.Count == 0) { }
    catch (OperationCanceledException) when (frames == -1 && stop.IsCancellationRequested && moves.Count == 0) { }
}
Console.WriteLine("幽境首场、连续过场、最后一帧、超时及取消保护通过");
