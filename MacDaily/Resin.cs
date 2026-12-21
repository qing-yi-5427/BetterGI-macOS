using BetterGenshinImpact.Core.Input;
using OpenCvSharp;
using BetterGenshinImpact.Mac.Platform;
using System.Text.Json;
internal static partial class Lab {
 static void Loot(){
    var result=Page("SeaLoot","获得",Boss.Material,"空白");
    Console.WriteLine("首领掉落 "+result);
    Button(result,"空白",357,434,580,516,1340);
    World();
 }
 // 结算按钮只提交一次。程序被中断时下次必须重新读库存核对。
 sealed record Pending(int Resin,int Owned,DateTimeOffset Submitted,string Item);
 static string PendingFile=>Path.Combine(root,"logs","sea-pending.json");
 static string PaymentItem(string path)=>path==PendingFile ? Boss.Name+"|"+Boss.Material : "test";
 static void MarkPayment(string path,(int resin,int owned) live){
    using var f=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
    JsonSerializer.Serialize(f,new Pending(live.resin,live.owned,DateTimeOffset.UtcNow,PaymentItem(path)));
    f.Flush(true);
 }
 static bool Reconcile(string path,(int resin,int owned) live){
    if(!File.Exists(path))return false;
    var before=JsonSerializer.Deserialize<Pending>(File.ReadAllText(path))!;
    var age=DateTimeOffset.UtcNow-before.Submitted;
    Need(before.Item==PaymentItem(path) && age.TotalMinutes is >=0 and <=8 && VerifiedReward((before.Resin,before.Owned),live),
         "上次结算未核清，不再提交。请核对 sea-pending.json 和本轮库存");
    File.Delete(path);
    return true;
 }
 static void Flower((int resin,int owned) live){
   using var tpl=Cv2.ImRead("GameTask/AutoBoss/Assets/1920x1080/box.png");
   for(int i=0;i<20;i++){
     using var im=Shot();var s=Read(im);
     Cv2.ImWrite(root+"/ref/Flower.jpg",im);
     if(Find(s,"接触征讨之花",out _,out _,582,142,786,370)){
        Need(MainUI(),"请确认交互菜单");K("F",1360);
        var dialog=Page("SeaPay","使用原粹树脂","40");
        Console.WriteLine("结算核验 "+dialog);
        Need(OriginalOnly(dialog),"未确认原粹树脂用量");
        MarkPayment(PendingFile,live);
        Console.WriteLine("本次提交 40 原粹树脂，等待核对");
        Button(dialog,"使用原粹树脂",419,354,553,402,2900);
        Loot();return;
     }
     Need(MainUI()&&!s.Contains(Boss.Name),"非战后场景");
     using var roi=new Mat(im,new Rect(290,80,1340,850));
     using var scores=roi.MatchTemplate(tpl,TemplateMatchModes.CCoeffNormed);
     scores.MinMaxLoc(out _,out double max,out _,out var pos);
     int x=290+pos.X+tpl.Width/2,y=80+pos.Y+tpl.Height/2;
     Console.WriteLine($"征讨之花 {max:F2} ({x},{y})");
     if(max<.69){if(i>=4)break; Thread.Sleep(700);continue;}
     if(Math.Abs(x-960)>155)K(x<960?"A":"D",360,Math.Clamp(Math.Abs(x-960)/2,145,490));
     else K(y>600?"S":"W",350,335);
   }
   throw new Exception("征讨之花未确认");
 }

 static void Resin(IInputBackend input){
   World();K("1",850);
   Guide();
   if(ReadBossGoal(out _) is not {} live){Back();return;}
   Need(live.resin is >=0 and <=200,"树脂读数异常");
   if(Reconcile(PendingFile,live))Console.WriteLine("已从最新库存核实上次中断的首领结算");
   int revives=0, relocations=0;
   var settings=Settings("自动首领讨伐");
   var limit=settings.AutoBossRunCount;
   var reserve=settings.MinResinToKeep;
   Need(limit is >=0 and <=5 && reserve is >=0 and <=200,"培养参数异常");
   for(int n=1;NeedBoss(live,Goal);n++){
     if((limit>0&&n>limit)||live.resin-40<reserve){
       Back(); Console.WriteLine("已达到配置的次数或树脂保留量"); return;
     }
     Need(n<=5 && live.resin<=200,"树脂读数异常");
     ValidateTeamFile(TeamPath,true);
     Console.WriteLine($"首领目标 {Boss.Character} · {Boss.Name} 第{n}次");
     try{Sea();}
     catch(InvalidOperationException ex) when(relocations==0 &&
         (ex.Message.StartsWith(Boss.EndMarker+" 模板")||ex.Message.StartsWith(Boss.StartMarker+" 模板"))){
       // 仅在尚未进场且确认大世界时重定位，绝不重试结算。
       Guard();using var m=Shot();
       Need(MainUI() && !Read(m).Contains(Boss.Name),"无法安全重定位");
       CheckTeam();relocations++;
       Console.WriteLine("落点未匹配，重新定位一次");
       Guide();var refreshed=CountBoss(Character(Boss,true));
       Need(refreshed.owned==live.owned&&refreshed.resin>=live.resin,"重定位后库存变动");
       live=refreshed;n--;continue;
     }
     try{Combat(input);}
     catch(Exception ex) when(ex.Message.Contains("检测到复苏界面")){
       Thread.Sleep(1100);Heal();
       Guide();var refreshed=CountBoss(Character(Boss,true));
       Need(!File.Exists(PendingFile)&&refreshed.owned==live.owned&&refreshed.resin>=live.resin,"恢复后库存变动");
       if(++revives>1){
         Back();VerifyWorld("RecoveryEnd");
         Console.WriteLine("首领未完成，已恢复并核实本次未扣费");
         return;
       }
       live=refreshed;n--;continue;
     }
     Flower(live);
     // 先离开会刷新的战斗圈，避免在核对库存期间重新开战。
     Heal();
     Guide();var check=CountBoss(Character(Boss,true));
     Need(VerifiedReward(live,check)&&Reconcile(PendingFile,check),"树脂与材料未能交叉验证，停止后续消耗");
     Console.WriteLine($"已验证 原粹树脂 -40 {Boss.Material} +{check.owned-live.owned}，现有 {check.owned}/{Goal}");
     foreach(var name in new[]{"SeaPay","SeaLoot","BossStock","FightEnd"})
       File.Copy(root+"/ref/"+name+".jpg",root+"/logs/"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+name+".jpg",true);
     live=check;
   }
   Back();
   if(live.owned>=Goal){Console.WriteLine("首领材料已够");return;}
   Console.WriteLine("可用树脂不足下一轮，保留 "+live.resin);
 }
}
