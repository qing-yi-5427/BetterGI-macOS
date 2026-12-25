using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Mac.Services;
using System.Text.Json;
using System.Text.RegularExpressions;
using BetterGenshinImpact.GameTask.AutoDomain;
using BetterGenshinImpact.GameTask.Common.Element.Assets;
using BetterGenshinImpact.GameTask.Common.Resin;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.Mac.Platform;

internal static partial class Lab {
 /// <summary>使用主仓的次数选择、战斗、复核和领取逻辑。禁用其他树脂与自动分解。</summary>
 static AutoDomainParam DomainOptions(DomainPlan plan,DomainChoice choice,int count,int? budget=null){
   Need(choice.Mode!="stop","停止不是有效的挑战目标");
   Need(count is >0 and <=10,"秘境次数越界");
   var p=new AutoDomainParam(count,ValidateTeamFile(TeamPath,true)){
      PartyName="",
      TrainingGuideRewardFailureBudgetEnabled=false, TrainingGuideFallbackDomainName="",
      TrainingGuideLowARAdaptationEnabled=false, AutoArtifactSalvage=false,AutoEat=false,
      RewardRecognitionEnabled=true,TargetItems=[],
      RewardOpened=DomainOpened, RewardPage=DomainPage,
      // AutoDomainTask 的循环上限包含首次执行。只进一次流程，挑战次数仍由树脂预算限制。
      ReviveRetryCount=1,
      // PlayCover 横移时会带动镜头。短按并重新识别，不持续按住方向键。
      OnRewardPrompt=n=>Console.WriteLine($"秘境交互 石化古树，本段已记账 {n} 次"),
      ShortMovement=true,LeftRightMoveTimes=1,
      ResinUsage=DailyUsage(plan,count,budget??count*20)
   };
   DomainCatalog.Apply(p,plan,choice);
   p.ResolveResinUsage();
   var r=p.ResinUsage;
   Need(r.Validate(AutoDomainTask.ResinCapability)==null&&r.Allowed.Original&&!r.Allowed.Condensed&&
     !r.Allowed.Fragile&&!r.Allowed.Transient&&r.OriginalTier==(plan.PreferOriginal40?OriginalResinTier.Prefer40:OriginalResinTier.Only20)&&
     r.OriginalBudget==(budget??count*20)&&
     r.Mode==ResinUsageMode.RunCount&&r.RunCount==count,"拒绝未限制的树脂设置");
   return p;
 }

 /// <summary>不允许在天赋入口未开放、库存读数不全时转刷圣遗物。</summary>
 static bool FamiliesReady(AutoDomainParam p)=>p.AllowedTalentFamilies.Count>0 && p.VerifiedCompleteFamilies.SetEquals(p.AllowedTalentFamilies);

 /// <summary>将保留量从可用点数扣除。次数是实际领奖上限，不能用它推算已消耗树脂。</summary>
 static int Spendable(int resin,int reserve){
    Need(resin is >=0 and <=200 && reserve is >=0 and <=200,"树脂余额或保留量无效");
    return Math.Max(0,resin-reserve)/20*20;
 }

 /// <summary>主目标、备选和幽境只允许使用原粹。每段携带实际可用点数和剩余次数两种上限。</summary>
 static ResinUsage DailyUsage(DomainPlan plan,int count,int budget)=>new(){
    Mode=ResinUsageMode.RunCount,RunCount=count,Allowed=new(){Original=true},
    OriginalTier=plan.PreferOriginal40?OriginalResinTier.Prefer40:OriginalResinTier.Only20,
    OriginalBudget=budget
 };

 /// <summary>只接受预算内可由 20/40 档构成的回执，不将奖励份数当作场次。</summary>
 static bool ValidDailyCost(ResinUsage usage,ResinUsageReport report){
    int n=report.ClaimCount, cost=report.Consumed.Original;
    return report.Mode==ResinUsageMode.RunCount && n>=0 && n<=usage.RunCount &&
       report.Claims.Original==n && cost%20==0 && cost>=20*n && cost<=usage.OriginalBudget &&
       cost<=n*(usage.OriginalTier==OriginalResinTier.Only20?20:40) &&
       report.Consumed.Condensed==0 && report.Consumed.Transient==0 && report.Consumed.Fragile==0;
 }

 /// <summary>以最低档计算最多可能的领奖次数。实际停止由已消费点数和次数共同决定。</summary>
 static int Capacity(int resin,int reserve,int cap)=>Math.Min(Math.Max(0,resin-reserve)/20,cap==0?10:cap);

 /// <summary>模拟从手册预算到回执的实际选档，覆盖旧配置、保留量、次数、尾场及材料需求。</summary>
 static void TestDailyTiers(){
   var plan=JsonSerializer.Deserialize<DomainPlan>("{}");
   Need(plan.PreferOriginal40,"旧配置必须自动启用优先40");
   int[] Sim(int before,int reserve=0,int cap=0,bool prefer=true,int? demand=null,bool downgrade=false){
     plan.PreferOriginal40=prefer;
     int count=Capacity(before,reserve,cap);
     if(count==0)return [];
     var usage=DailyUsage(plan,count,Spendable(before,reserve));
     var selector=new ResinClaimSelector(usage,AutoDomainTask.ResinCapability);
     var claims=new List<int>();
     while(!selector.IsTargetReached){
       int cost=selector.NextOriginalCost(demand);
       if(cost==0)break;
       if(downgrade)cost=20;
       selector.RecordClaim(ResinKind.Original,cost);
       claims.Add(cost);
       demand-=cost;
     }
     var report=selector.BuildReport(ResinStopReason.TargetReached);
     Need(ValidDailyCost(usage,report)&&report.Consumed.Original==claims.Sum()&&report.ClaimCount==claims.Count,"点数或次数异常");
     return claims.ToArray();
   }
   Need(Sim(129).SequenceEqual(new[]{40,40,40})&&Sim(110).SequenceEqual(new[]{40,40,20}),"双倍和尾场错误");
   Need(Sim(39).SequenceEqual(new[]{20})&&Sim(40).SequenceEqual(new[]{40})&&Sim(19).Length==0,"档位边界错误");
   Need(Sim(80,21).SequenceEqual(new[]{40})&&Sim(100,40).SequenceEqual(new[]{40,20})&&Sim(39,20).Length==0,"未保留树脂");
   Need(Sim(200,cap:2).SequenceEqual(new[]{40,40})&&Sim(60,prefer:false).SequenceEqual(new[]{20,20,20}),"挑战上限或20档异常");
   Need(Sim(100,demand:20).SequenceEqual(new[]{20})&&Sim(120,demand:60).SequenceEqual(new[]{40,20}),"培养尾场超刷");
   Need(Sim(80,downgrade:true).SequenceEqual(new[]{20,20,20,20}),"退档后过早停止");
   Need(ResinRewardPrompt.ConfirmedOriginalTier("原粹树脂×40使用")==40 &&
        ResinRewardPrompt.ConfirmedOriginalTier("原粹树脂20使用")==20 &&
        ResinRewardPrompt.ConfirmedOriginalTier("原粹树脂20/40使用")==null &&
        ResinRewardPrompt.ConfirmedOriginalTier("原粹树脂120使用")==null,"档位识别保护失败");
   Need(VerifiedDomainCost(129,10,120,TimeSpan.FromMinutes(6))&&!VerifiedDomainCost(129,30,120,TimeSpan.FromMinutes(6)),"自然恢复校验错误");
   Console.WriteLine("双倍、尾场、保留量、次数、培养需求与回执校验通过");
 }

 /// <summary>无游戏的战斗参数回归检查。</summary>
 static void TestDomainPlan(){
   var plan=new DomainPlan();
   Need(plan.Default.Mode=="guide"&&plan.Fallback.Mode=="stop","默认方案不应带有个人目标");
   var talent=DomainCatalog.Items.First(m=>!m.Weapon);
   var rule=new DomainChoice{Mode="talent",Domain=talent.Domain,Families=[talent.Family]};
   var p=DomainOptions(plan,rule,2);
   Need(p.ShortMovement&&p.LeftRightMoveTimes==1&&p.ReviveRetryCount==1&&p.DomainRoundNum==2&&p.ResinUsage.RunCount==2,"秘境必须允许首次执行、禁止额外重试并保留挑战预算");
   Need(p.AllowedTalentFamilies.SetEquals(rule.Families)&&!FamiliesReady(p)&&p.TrainingGuideCalculateRunsEnabled,"培养约束错误");
   p.VerifiedCompleteFamilies.Add(talent.Family);
   Need(FamiliesReady(p),"天赋库存核对错误");
   var a=DomainOptions(plan,new(){Mode="artifact",Domain="测试秘境"},1);
   Need(a.DomainName==""&&!a.AutoArtifactSalvage&&a.CombatStrategyPath==p.CombatStrategyPath,"圣遗物入口或策略异常");
   Need(Capacity(39,20,0)==0&&Capacity(200,0,2)==2&&Capacity(200,20,0)==9,"秘境树脂预算");
   var guide=DomainOptions(plan,new(){Mode="guide"},1);
   Need(guide.DomainName==AutoDomainTask.TrainingGuideOption&&guide.AllowedTalentDomain==null&&guide.TrainingTargetsJson==null,"完整培养计划受旧名单限制");
   foreach(var target in DomainCatalog.Items)
      DomainCatalog.Validate(new(){Mode="stock",Material=target.Name,Target=11},false);
   foreach(var dest in DomainCatalog.Dungeons)
      DomainCatalog.Validate(new(){Mode="fixed",Domain=dest.Name,Reward=dest.Kind=="圣遗物"?0:2},true);
   var stock=DomainOptions(plan,new(){Mode="stock",Material=talent.Name,Target=18},1);
   Need(stock.TrainingTargetsJson!=null&&stock.TrainingTargetsJson.Contains("18")&&stock.AllowedTalentDomain==null,"材料库存目标错误");
   var fixedRun=DomainOptions(plan,new(){Mode="fixed",Domain=talent.Domain,Reward=3},3);
   Need(fixedRun.DomainName==talent.Domain&&fixedRun.SundaySelectedValue=="3"&&!fixedRun.TrainingGuideCalculateRunsEnabled,"指定秘境错误");
   plan.Fallback=new(){Mode="fixed",Domain=talent.Domain};
   Need(!CanFollow(plan,rule,p,1),"未确认培养完成时不能转刷");
   p.GuideFinished=true;
   Need(CanFollow(plan,rule,p,1)&&!CanFollow(plan,rule,p,0)&&!CanFollow(plan,new(){Mode="fixed"},p,2),"备选条件错误");
   Need(!CanFollow(new DomainPlan(),rule,p,1),"停刷配置错误");
   if(Environment.GetEnvironmentVariable("BGI_FLOW")!=null){
      Profile.Validate();
      foreach(var op in Profile.Options.Values){
         if(op.DomainPlan is not {} d)continue;
         foreach(var item in d.Weekly.Values.Append(d.Default).Append(d.Fallback)){
            DomainCatalog.Validate(item,item==d.Fallback);
            if(item.Mode=="stop")continue;
            var options=DomainOptions(d,item,1);
            if(item.BossTaskId!=""){
               checkedBoss=item.BossTaskId;
               Console.WriteLine($"库存条件 {Boss.Character} {Boss.Material} {Goal}");
               checkedBoss=null;
            }
            if(item.Mode=="artifact")Console.WriteLine("推荐 "+Artifact(item.Domain).Character);
            Console.WriteLine("实际参数 "+item.Description+" "+options.AllowedTalentDomain+" "+string.Join(",",options.AllowedTalentFamilies));
         }
      }
   }
   Console.WriteLine($"可选秘境 {DomainCatalog.Dungeons.Count}，可选库存材料 {DomainCatalog.Items.Count}，默认、指定、库存及备选验证通过");
   Console.WriteLine("主仓自动秘境、自选天赋、备选前置核验、原粹档位及次数限制通过");
 }

 /// <summary>只在已绑定的后台会话中运行原生秘境，窗口状态变化即取消。</summary>
 static ResinUsageReport RunNativeDomain(AutoDomainParam options,IInputBackend input){
   Guard();
   using var cancel=new CancellationTokenSource(TimeSpan.FromMinutes(24));
   var job=new AutoDomainTask(game,cfg).RunAsync(options,cancel.Token);
   try{
     while(!job.IsCompleted){
       Guard();
       cancel.Token.ThrowIfCancellationRequested();
       Thread.Sleep(155);
     }
     var result=job.GetAwaiter().GetResult();
     Need(result.Kind==SoloTaskResultKind.Succeeded && result.Data!=null,"秘境未确认完成 "+result.Kind);
     var r=result.Data!.Resin;
     Need(ValidDailyCost(options.ResinUsage,r) && r.ClaimCount<=options.DomainRoundNum,"秘境树脂结算异常");
     return r;
   }finally{
     cancel.Cancel();
     try{job.Wait(2500);}catch(AggregateException){}
     input.ReleaseAll();
   }
 }

 /// <summary>备选只执行一次。筛选天赋时必须核清所选的全部系列。</summary>
 static bool CanFollow(DomainPlan plan,DomainChoice choice,AutoDomainParam actual,int left)
    =>left>0&&choice.Planning&&plan.Fallback.Mode!="stop"&&actual.GuideFinished&&
      (choice.Mode!="talent"||FamiliesReady(actual));

 /// <summary>在两个独立画面交叉读取余额，只允许期间自然恢复一点。失败也不重新进本。</summary>
 static int BookResin(bool probe=false){
   World();K("F1",1240);var book=Page("BudgetBook","委托","秘境");
   int previous=HandbookBalance(book);
   Button(book,"秘境",118,198,182,247);
   int amount=-1;
   for(int i=0;i<3;i++){
      if(i>0)Thread.Sleep(550);
      var text=Page((probe?"EventBudget":"BudgetDomains")+i,"秘境","圣遗物");
      int candidate=HandbookBalance(text);
      if(candidate<0)continue;
      if(previous>=0 && candidate-previous is 0 or 1){amount=candidate;break;}
      if(previous>=0)Console.WriteLine("手册树脂读数不一致，重新取样");
      previous=candidate;
   }
   // 已定位到手册，先返回大世界再报告核验结果，避免因读数失败滞留在菜单。
   Back();
   Need(amount>=0,"手册树脂余额无法交叉核实，禁止重复挑战");
   if(!probe)Console.WriteLine($"秘境树脂余额 {amount}/200");
   return amount;
 }

 /// <summary>结算差额只接受与原生回执及经过时间一致的自然恢复量。</summary>
 static bool VerifiedDomainCost(int before,int after,int cost,TimeSpan duration){
   if(before is <0 or >200 || after is <0 or >200 || cost<0 || cost%20!=0 || duration<TimeSpan.Zero)return false;
   int recovered=after-before+cost;
   return recovered>=0 && recovered<=Math.Ceiling(duration.TotalMinutes/8);
 }

 /// <summary>从任务快照解析工作日，主目标与备选共同遵守次数和原粹预算。</summary>
 static void PlannedDomain(IInputBackend input){
   var settings=Settings("自动秘境");
   var plan=settings.DomainPlan??throw new InvalidDataException("未配置秘境");
   plan.Validate();
   var first=plan.Resolve(DateTimeOffset.UtcNow);
   checkedBoss=first.BossTaskId==""?null:first.BossTaskId;
   DomainCatalog.Validate(first,false);
   DomainCatalog.Validate(plan.Fallback,true);
   Need(!File.Exists(PendingFile),"存在未结算的首领领取");
   var cap=settings.AutoBossRunCount;
   var reserve=settings.MinResinToKeep;
   Need(cap is >=0 and <=5 && reserve is >=0 and <=200,"非法预算");
   int ReadStock(){
     World();CheckTeam();
     if(first.BossTaskId=="")return BookResin();
     Guide();var stock=ReadBossGoal(out var balance);Back();
     if(stock is not {} live)return balance;
     Need(live.resin is >=0 and <=200,"树脂读数异常");
     if(live.owned<Goal){Console.WriteLine("秘境等待突破目标");return -1;}
     return live.resin;
   }
   checkingRewardBalance=false;
   int before=ReadStock();
   var budget=Capacity(before,reserve,cap);
   if(budget==0){
     if(before>=0)Console.WriteLine("秘境可用树脂不足20");
     return;
   }
   int Run(AutoDomainParam p,DomainChoice target){
     Console.WriteLine("秘境目标 "+target.Description);
     if(target.Mode=="artifact")Route(Artifact(target.Domain));
     var start=DateTime.UtcNow;
     var report=RunNativeDomain(p,input);
     var amount=report.Consumed.Original;
     Console.WriteLine($"秘境原生回执 {report.ClaimCount}次 消耗 {amount} 结算前 {before}");
     checkingRewardBalance=true;
     var after=ReadStock();
     int recovered=after-before+amount;
     Need(after>=0&&recovered>=0&&recovered<=Math.Ceiling((DateTime.UtcNow-start).TotalMinutes/8),"秘境树脂差额未核实");
     string kind=target.Mode switch{"talent"=>"天赋","artifact"=>"圣遗物","guide"=>"培养","stock"=>"材料",_=>"指定"};
     Console.WriteLine($"已核实秘境 {kind} {report.ClaimCount}次 消耗 {amount}");
     before=after;
     return report.ClaimCount;
   }
   var primary=DomainOptions(plan,first,budget,Spendable(before,reserve));
   var remaining=budget-Run(primary,first);
   if(!CanFollow(plan,first,primary,remaining)){
      if(first.Mode=="talent"&&remaining>0&&plan.Fallback.Mode!="stop"&&!FamiliesReady(primary))
         Console.WriteLine("天赋入口或库存未完全核清");
      return;
   }
   var count=Capacity(before,reserve,remaining);
   if(count>0)Run(DomainOptions(plan,plan.Fallback,count,Spendable(before,reserve)),plan.Fallback);
 }
}
