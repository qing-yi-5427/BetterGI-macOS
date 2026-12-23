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
 static AutoDomainParam DomainOptions(DomainPlan plan,DomainChoice choice,int count){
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
      ResinUsage=new ResinUsage{Mode=ResinUsageMode.RunCount,RunCount=count,
         Allowed=new(){Original=true},OriginalTier=OriginalResinTier.Only20}
   };
   DomainCatalog.Apply(p,plan,choice);
   p.ResolveResinUsage();
   var r=p.ResinUsage;
   Need(r.Validate(AutoDomainTask.ResinCapability)==null&&r.Allowed.Original&&!r.Allowed.Condensed&&
     !r.Allowed.Fragile&&!r.Allowed.Transient&&r.OriginalTier==OriginalResinTier.Only20&&
     r.Mode==ResinUsageMode.RunCount&&r.RunCount==count,"拒绝未限制的树脂设置");
   return p;
 }

 /// <summary>不允许在天赋入口未开放、库存读数不全时转刷圣遗物。</summary>
 static bool FamiliesReady(AutoDomainParam p)=>p.AllowedTalentFamilies.Count>0 && p.VerifiedCompleteFamilies.SetEquals(p.AllowedTalentFamilies);

 /// <summary>根据本轮剩余树脂和每项保留数计算安全上限。</summary>
 static int Capacity(int resin,int reserve,int cap)=>Math.Min(Math.Max(0,resin-reserve)/20,cap==0?10:cap);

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
   Console.WriteLine("主仓自动秘境、自选天赋、备选前置核验、原粹20及次数限制通过");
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
     Need(r.ClaimCount<=options.DomainRoundNum && r.Claims.Original==r.ClaimCount &&
          r.Consumed.Original==20*r.ClaimCount && r.Consumed.Condensed==0 &&
          r.Consumed.Transient==0 && r.Consumed.Fragile==0,"秘境树脂结算异常");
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

 /// <summary>不绑定角色时，直接读取手册秘境页右上角树脂，避免依赖培养角色仍在列表。</summary>
 static int BookResin(){
   World();K("F1",1240);var book=Page("BudgetBook","委托","秘境");
   Button(book,"秘境",118,198,182,247);
   var domains=Page("BudgetDomains","秘境","圣遗物");
   int Amount(string text){
     var m=Regex.Match(text,@"7\d\d,1[01]\d:(\d{1,3})/200\b");
     return m.Success?int.Parse(m.Groups[1].Value):-1;
   }
   int amount=Amount(domains);
   if(amount<0)amount=Amount(Page("BudgetRetry","秘境","圣遗物"));
   Need(amount is >=0 and <=200,"手册树脂无法核实");
   var previous=Amount(book);
   Need(previous<0||amount-previous is 0 or 1,"手册树脂读数不一致");
   Back();Console.WriteLine($"秘境树脂余额 {amount}/200");
   return amount;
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
   var primary=DomainOptions(plan,first,budget);
   var remaining=budget-Run(primary,first);
   if(!CanFollow(plan,first,primary,remaining)){
      if(first.Mode=="talent"&&remaining>0&&plan.Fallback.Mode!="stop"&&!FamiliesReady(primary))
         Console.WriteLine("天赋入口或库存未完全核清");
      return;
   }
   var count=Capacity(before,reserve,remaining);
   if(count>0)Run(DomainOptions(plan,plan.Fallback,count),plan.Fallback);
 }
}
