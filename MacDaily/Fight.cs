using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.GameTask.AutoFight;
using BetterGenshinImpact.GameTask.AutoFight.Model;
using BetterGenshinImpact.Mac.Platform;
using Vanara.PInvoke;
using OpenCvSharp;
internal static partial class Lab {
 static int SeaBar(Mat m){
   int best=0;
   for(int y=83;y<94;y+=2){
     int n=0;
     for(int x=722;x<1200;x+=2){
       var c=m.At<Vec3b>(y,x);
       if(c.Item2>145 && c.Item2-c.Item1>48 && c.Item2-c.Item0>62)n++;
     }
     best=Math.Max(n,best);
   }
   return best;
 }
 sealed class SafeBattle(IInputBackend native,CancellationToken token):InputChannelBase,IInputBackend{
   public IInputChannel Foreground=>this;
   public IInputChannel Background=>this;
   public InputBackendKind Kind=>InputBackendKind.Win32;
   public void Dispose()=>native.ReleaseAll();
   // 跟随 AutoFightTask 的实际切人按键。在主攻位站场阶段进行短距离侧闪。
   long mainSince;
   public long MainSince=>Interlocked.Read(ref mainSince);
   void Check(){token.ThrowIfCancellationRequested();Guard();}
   protected override void OnKeyDown(User32.VK k){Check();
      if(Team.Value.MainSlot>0 && (int)k==(int)User32.VK.VK_1+Team.Value.MainSlot-1)Interlocked.Exchange(ref mainSince,Environment.TickCount64);
      else if(k==User32.VK.VK_1 || k==User32.VK.VK_2 || k==User32.VK.VK_3 || k==User32.VK.VK_4 || k==User32.VK.VK_ESCAPE || k==User32.VK.VK_M)
          Interlocked.Exchange(ref mainSince,0);
      Console.WriteLine("BGI "+k);native.Background.Keyboard.KeyDown(k);}
   protected override void OnKeyUp(User32.VK k)=>native.Background.Keyboard.KeyUp(k);
   protected override void OnKeyPress(User32.VK k){OnKeyDown(k);try{Thread.Sleep(105);}finally{OnKeyUp(k);}}
   protected override void OnMouseButton(InputMouseButton b,bool down){
     Need(b==InputMouseButton.Left,"非普攻操作");
     if(down){Check();native.Background.Mouse.LeftButtonDown();}else native.Background.Mouse.LeftButtonUp();
   }
   protected override void OnMouseClick(InputMouseButton b){OnMouseButton(b,true);try{Thread.Sleep(75);}finally{OnMouseButton(b,false);}}
   protected override void OnMoveBy(int x,int y)=>throw new Exception("禁止移出窗口");
   protected override void OnMoveTo(double x,double y)=>throw new Exception("战斗不点击菜单");
   protected override void OnScroll(int n)=>throw new Exception("战斗不滚动");
 }
 /// <summary>领取类任务不依赖配队，战斗前仍需精确核对实际四个站位。</summary>
 static bool NeedsTeam => Profile.TaskOrder.Any(id=>Profile.TaskEnabledList[id] &&
        Profile.TaskDefinitions[id] is "自动首领讨伐" or "自动秘境");
 /// <summary>不放宽首领或秘境的队伍保护。</summary>
 static void CheckTeam(){
    if(NeedsTeam) PartyRoster(true);
 }
 /// <summary>读取真实头像，首尾识别要求连续两帧四个站位完全相同。</summary>
 static string[] PartyRoster(bool requireTraining){
   Need(string.IsNullOrEmpty(cfg.AutoFightConfig.TeamNames),"存在手填队伍，不能验证真实站位");
   string[] previous=[];
   for(int attempt=0;attempt<8;attempt++){
     Guard();
     using var team=new CombatScenes(game,cfg);
     using var cap=game.Capture.Capture()!;
     using var frame=new BetterGenshinImpact.GameTask.CaptureContent(cap.Frame.Clone(),1,50,game.SystemInfo);
     bool ready=team.InitializeTeam(frame.CaptureRectArea).CheckTeamInitialized();
     var actual=team.GetAvatars().Select(a=>a.Name).ToArray();
     if(ready && actual.Length==4 && actual.Distinct().Count()==4){
        if(requireTraining && actual.SequenceEqual(Slots))return actual;
        if(!requireTraining && actual.SequenceEqual(previous))return actual;
        previous=actual;
     }else previous=[];
     Thread.Sleep(470);
   }
   throw new InvalidOperationException("未确认队伍四个位置，保留队伍和装备");
 }
 static void VerifyWorld(string tag){
   World();CheckTeam();Page(tag);
 }
 /// <summary>按本地配置的时间窗口侧闪，不预设队伍、站场角色或连招。</summary>
 static int DodgeWindow(long elapsed) {
   var times=Team.Value.DodgeMs ?? [];
   return Array.FindLastIndex(times,t=>elapsed>=t && elapsed<t+800)+1;
 }
 static void Sidestep(int phase){
   Guard();
   var way=phase%2==1?User32.VK.VK_A:User32.VK.VK_D;
   ctl.Keyboard.KeyDown(way);
   try{Thread.Sleep(55);K("SHIFT",65,110);}
   finally{ctl.Keyboard.KeyUp(way);}
   Console.WriteLine("主攻位站场侧闪 "+phase);
 }
 static void Combat(IInputBackend input){
   CheckTeam();
   var path=ValidateTeamFile(TeamPath,true);
   var param=new AutoFightParam(path,cfg.AutoFightConfig){
     Timeout=215,PickDropsAfterFightEnabled=false,KazuhaPickupEnabled=false,EnableCombatTargeting=false,
     BurstEnabled=true,CheckBeforeBurst=false,FightFinishDetectEnabled=false,BattleThresholdForLoot=9,
     ActionSchedulerByCd="",GuardianAvatar="",FinishDetectConfig=new()};
   var ms=Boss.EngageMs;K("A",100,ms[0]);K("W",500,ms[1]);
   Page("SeaEngage",Boss.Name);
   K("D",100,ms[2]);K("W",180,ms[3]);
   using var cancel=new CancellationTokenSource(225000);
   using var channel=new SafeBattle(input,cancel.Token);
   InputHub.Attach(channel);
   var progress=new Progress();long lastSwitch=0;int dodged=0;
   try{
     Console.WriteLine("BetterGI AutoFightTask");
     var battle=new AutoFightTask(game,cfg).RunAsync(param,cancel.Token);
     try{
       for(int i=0;!battle.IsCompleted&&!cancel.IsCancellationRequested;i++){
          using var m=Shot();
          var bar=SeaBar(m);
          if(i%5==0){
             if(channel.MainSince!=0)Cv2.ImWrite(root+"/ref/OnField"+(i/5%10)+".jpg",m);
             Console.WriteLine($"战斗 {i} 血条 {bar}/239");
             Cv2.ImWrite(root+"/ref/Fight"+(i/5%4)+".jpg",m);
          }
          bool advance=progress.Advance(bar);
          long since=channel.MainSince;
          if(since!=lastSwitch){lastSwitch=since;dodged=0;}
          int phase=since==0 ? 0 : DodgeWindow(Environment.TickCount64-since);
          if(phase>dodged && bar>2 && !battle.IsCompleted && MainUI() && since==channel.MainSince){
            Sidestep(phase);dodged=phase;
          }else if(advance && !battle.IsCompleted && MainUI()){
            Console.WriteLine("首领血量停滞，向前接近");
            K("W",140,850);
          }
          if(progress.Missing>=8 && progress.Seen && MainUI() && !Read(m).Contains(Boss.Name))break;
          Thread.Sleep(445);
       }
     }finally{
       cancel.Cancel();
       try{Console.WriteLine(battle.GetAwaiter().GetResult());}
       catch(OperationCanceledException){}
       catch(BetterGenshinImpact.GameTask.AutoGeniusInvokation.Exception.NormalEndException e)
         when(e.Message=="取消自动任务" && cancel.IsCancellationRequested){
            Console.WriteLine("AutoFight 已收尾，核对结束场景");
       }
     }
   }finally{input.ReleaseAll();InputHub.Attach(input);}
   var end=Page("FightEnd");
   if(end.Contains(Boss.Name) && MainUI()){K("M",1100);throw new Exception("仍在战斗，已尝试打开地图暂停");}
   Need(progress.Seen && progress.Missing>=8 && !end.Contains(Boss.Name)&&MainUI(),"战斗尚未确认结束");
   Console.WriteLine("血条消失，等待核对征讨之花");
 }
}
