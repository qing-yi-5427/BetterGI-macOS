using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.GameTask.AutoStygianOnslaught;
using BetterGenshinImpact.GameTask.Common.Resin;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.Mac.Services;

internal static partial class Lab {
 /// <summary>活动与常规刷本共用上限和当前队伍。只允许预算内的 20 或 40 点原粹树脂。</summary>
 static AutoStygianOnslaughtParam BurstOptions(DomainPlan plan,int count,int budget){
   Need(plan.PrioritizeStygianBurst && plan.StygianBoss is >=1 and <=3 && count is >=1 and <=10,"危战参数无效");
   var scripts=Path.GetDirectoryName(ValidateTeamFile(TeamPath,true));
   var p=new AutoStygianOnslaughtParam(scripts){
      BurstOnly=true,BossNum=plan.StygianBoss,FightTeamName="",AutoArtifactSalvage=false,DirePrestigeTarget=0,
      ResinUsage=DailyUsage(plan,count,budget),
      RewardOpened=DomainOpened
   };
   Need(p.ResinUsage.Validate(AutoStygianOnslaughtTask.ResinCapability)==null,"危战预算无效");
   return p;
 }

 /// <summary>只有明确未上架或爆发期不在进行中才恢复培养。活动状态不明、扣费不明均不尝试其他消费。</summary>
 static void PlannedBurst(IInputBackend input){
   var settings=Settings("自动秘境");
   var plan=settings.DomainPlan;
   Need(plan!=null&&plan.PrioritizeStygianBurst,"未开启活动优先");
   Need(!File.Exists(PendingFile),"存在未结算的首领领取");
   World();CheckTeam();
   int before=BookResin(true);
   int count=Capacity(before,settings.MinResinToKeep,settings.AutoBossRunCount);
   if(count==0){
     Console.WriteLine($"原粹树脂 {before}/200");
     Console.WriteLine("秘境可用树脂不足20");
     Console.WriteLine("本轮暂停培养");
     return;
   }
   var p=BurstOptions(plan,count,Spendable(before,settings.MinResinToKeep));
   bool active=false;
   p.BurstConfirmed=()=>{
     active=true;
     Console.WriteLine($"原粹树脂 {before}/200");
     Console.WriteLine($"秘境目标 幽境危战 · 紊乱爆发期 · 困难 · 首领 {p.BossNum}");
   };
   var started=DateTime.UtcNow;
   using var cancel=new CancellationTokenSource(TimeSpan.FromMinutes(32));
   var job=new AutoStygianOnslaughtTask(game,cfg).RunAsync(p,cancel.Token);
   try{
     while(!job.IsCompleted){
       Guard();cancel.Token.ThrowIfCancellationRequested();Thread.Sleep(155);
     }
     var result=job.GetAwaiter().GetResult();
     if(!active && result.Kind==SoloTaskResultKind.Skipped &&
        result.ReasonCode is AutoStygianOnslaughtTask.EventEndedReason or "event_not_listed"){
       World();CheckTeam();
       Console.WriteLine("非紊乱爆发期，按原计划执行");
       return;
     }
     Need(active && result.Data!=null,"危战未核实 "+result.Kind);
     var r=result.Data.Resin;
     Console.WriteLine($"秘境原生回执 {r.ClaimCount}次 消耗 {r.Consumed.Original} 结算前 {before}");
     Need(result.Kind==SoloTaskResultKind.Succeeded && ValidDailyCost(p.ResinUsage,r) && r.ClaimCount>0 &&
       (r.ClaimCount==count || r.Consumed.Original==p.ResinUsage.OriginalBudget),"危战领奖次数或树脂类型未核实");
     World();CheckTeam();
     checkingRewardBalance=true;
     var after=BookResin();
     Need(VerifiedDomainCost(before,after,r.Consumed.Original,DateTime.UtcNow-started),"危战树脂余额不符，不重复领奖");
     Console.WriteLine($"已核实秘境 幽境危战 {r.ClaimCount}次 消耗 {r.Consumed.Original}");
     Console.WriteLine("本轮暂停培养");
   }finally{
     cancel.Cancel();
     try{job.Wait(2500);}catch(AggregateException){}
     input.ReleaseAll();
   }
 }

 // 仅在计时中的战场或已核实的挑战退出对话框操作。未知界面、领奖和树脂提示留在原处。
 static bool leavingBurst;
 static int exitAttempts;
 static bool BurstInProgress(string text) =>
   Find(text,"/600秒",out _,out _,0,45,230,205) && text.Contains("完成战斗") && text.Contains("最佳记录");
 static bool BurstLobby(string text) =>
   (Find(text,"全部战斗",out _,out _,0,55,205,178)||Find(text,"完成全部",out _,out _,0,55,205,178)) &&
   Find(text,"战场",out _,out _,0,75,195,229);
 static bool TryLeaveBurst(string text){
   if(text.Contains("树脂")||text.Contains("领取")||text.Contains("使用原粹"))return false;
   if(text.Contains("战斗失败")&&text.Contains("再次挑战")&&Find(text,"返回",out int bx,out int by,175,356,510,522)){
     leavingBurst=true;T(bx,by,2700);return true;
   }
   if(BurstLobby(text)&&!text.Contains("取消")&&!text.Contains("退出")){
      Need(++exitAttempts<=3,"幽境大厅退出未生效");
      Console.WriteLine("识别到幽境战场大厅，返回大世界");
      leavingBurst=true;K("ESCAPE",1150);return true;
   }
   if(!leavingBurst){
     if(!Find(text,"秒内完成战斗",out _,out _,0,45,230,205) && !text.Contains("/600秒"))return false;
     leavingBurst=true;
     Console.WriteLine("确认幽境限时战斗，尝试返回大世界");
     K("ESCAPE",1100);return true;
   }
   foreach(var word in new[]{"退出秘境","离开秘境","退出幽境","退出挑战","离开挑战","结束挑战","放弃挑战","中断挑战","返回大世界"}){
      if(Find(text,word,out int x,out int y,100,248,870,520)){T(x,y,1900);return true;}
   }
   if((text.Contains("退出")||text.Contains("离开")||text.Contains("放弃")) &&
       (text.Contains("挑战")||text.Contains("秘境")||text.Contains("战斗")) &&
       text.Contains("取消") && Find(text,"确认",out int a,out int b,315,252,788,448)){
       T(a,b,2200);return true;
   }
   if(text.Contains("继续挑战")&&Find(text,"退出",out int c,out int e,120,233,840,522)){
       T(c,e,2000);return true;
   }
   if(text.Contains("幽境危战")&&(text.Contains("挑战目标")||text.Contains("战场"))){K("ESCAPE",1250);return true;}
   if(text.Contains("挑战")&&text.Contains("激活")){K("ESCAPE",1250);return true;}
   return false;
 }
}
