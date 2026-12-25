using BetterGenshinImpact.GameTask.Common.Element.Assets;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Recognition.OCR;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using BetterGenshinImpact.Mac.Platform;
using OpenCvSharp;
using Vanara.PInvoke;
using System.Text.RegularExpressions;

/// <summary>国服 PlayCover 1920x1080 的一条龙输入与验证。</summary>
internal static partial class Lab {
 /// <summary>当前游戏输入通道。</summary>
 static IInputChannel ctl;
 /// <summary>排除底部账号标识。</summary>
 static Mat Shot(){
   Guard();
   using var f=game.Capture.Capture()!;
   using var m=new Mat(f.Frame,new Rect(0,0,1920,1044));
   return m.Clone();
 }
 /// <summary>统一坐标和文字。</summary>
 static string Read(Mat m) => string.Join(" ",OcrFactory.Paddle.OcrResult(m).Regions.Where(r=>r.Score>0.5).Select(r=>$"{(int)r.Rect.Center.X/2},{(int)r.Rect.Center.Y/2}:{r.Text.Replace(" ","")}"));
 /// <summary>保存经核对的场景样本。</summary>
 static string See(string name){
   using var m=Shot();
   Cv2.ImWrite(root+"/ref/"+name+".jpg",m);
   var str=Read(m);Console.WriteLine(name+" "+str);return str;
 }
 /// <summary>单次按键，窗口归属异常或被切到前台时立即停止。</summary>
 static void K(string key,int delay=900,int ms=155){
   Guard();
   var v=Enum.Parse<User32.VK>("VK_"+key);
   ctl.Keyboard.KeyDown(v);try{Thread.Sleep(ms);}finally{ctl.Keyboard.KeyUp(v);}
   Thread.Sleep(delay);
 }
 /// <summary>窗口内点击，先移动并等待光标稳定。</summary>
 static void T(int x,int y,int delay=850){
   Guard(); if(x<1||x>958||y<1||y>539)throw new ArgumentOutOfRangeException();
   var local=privateInput??throw new InvalidOperationException("日常点击缺少专用通道");
   game.GameRegion1080PPosMove(2*x,2*y);
   Thread.Sleep(390);Guard();
   var point=local.Send(0);
   Need(Math.Abs(point.x-2*x)<=2 && Math.Abs(point.y-2*y)<=2 && (point.flags&14)==6,
        "游戏内指针与目标不一致或已切换到视角模式，已取消点击");
   ctl.Mouse.LeftButtonDown().Sleep(155).LeftButtonUp();
   Thread.Sleep(delay);
 }
 /// <summary>只在匹配原始场景时继续。</summary>
 /// <summary>读取经监督程序验证的任务选项，独立入口保留原默认值。</summary>
 static bool Option(string name)=>Environment.GetEnvironmentVariable("BGI_"+name)!="0";
 static void Need(bool ok,string reason){if(!ok)throw new InvalidOperationException(reason);}
 /// <summary>匹配当前大世界。</summary>
 static bool MainUI()=>Bv.WhichGameUi(game)==GameUiCategory.Main;
 /// <summary>仅绑定当前原神进程的后台通道可以执行日常。</summary>
 static int Go(string step,IInputBackend input){
   Need(input is LocalInput && ReferenceEquals(input,privateInput),"日常未连接本轮原神进程");
   ctl=input.Background;
   try{
     switch(step){
       case "resin":Resin(input);break;
       case "burst":PlannedBurst(input);break;
       case "domain":PlannedDomain(input);break;
       case "loot":Loot();break;
       case "heal":Heal();break;
       case "searesume":Sea();break;
       case "observe":See("Now");break;
       case "mail":ClaimMail();break;
       case "potstart":PotStart();break;
       case "potspawn":House();break;
       case "potclaim":ClaimPot();break;
       case "pot":Pot();break;
       case "mond":Region("蒙德");break;
       case "rewards":Rewards();break;
       case "guildtp":GuildTp();break;
       case "pass":Pass();break;
       case "artifact":
         var plan=Settings("自动秘境").DomainPlan;
         var source=plan.Resolve(DateTimeOffset.UtcNow);
         var target=source.Planning?plan.Fallback:source;
         Need(target.Mode=="artifact","没有配置圣遗物推荐路线");
         Route(Artifact(target.Domain));break;
       case "boss":Guide();if(ReadBossGoal(out _)==null)Back();else Sea();break;
       case "back":Back();break;
       case "stock":StockCheck();break;
       case "guildhere":Guild(false,true);break;
       case "hereclaim":Guild(true,true);break;
       case "guild":Guild(false);break;
       case "atdesk":Button(Kate(),"探索派遣",635,125,900,399,1420);Expedition();break;
       case "exp":Expedition();break;
       case "walk":WalkGuild();break;
       case "ready":Ready();break;
       case "restoreparty":RestoreParty();break;
       case "endcheck":
         Need(!File.Exists(PendingFile),"仍有未核实的首领结算");
         if(!MainUI()){
           using var title=Shot();var prompt=Read(title);
           Need(prompt.Contains("适龄提示") && Find(prompt,"点击进入",out _,out _,405,480,552,519)
                && !prompt.Contains("确认") && !prompt.Contains("验证码"),"退出前未识别到安全场景");
           Console.WriteLine("退出前已核实登录入口");break;
         }
         CheckTeam();var last=Page("EndWorld");
         Need(!Profile.BossRoutes.Any(r=>last.Contains(r.Name))&&!last.Contains("征讨之花"),"仍在首领现场");
         break;
       case "recover":Recover();break;
       case "commission":CheckDaily();break;
       case "guildclaim":Guild(true);break;
       case "guildbonus":Guild(true,dispatch:false);break;

       default:throw new ArgumentException("未知任务");
     }
     Console.WriteLine("阶段完成 "+step);return 0;
   }catch(Exception ex){Console.WriteLine("STOP "+ex.Message);return 11;}
 }
 /// <summary>查找固定区域内的文字按钮，禁止点到同名说明。</summary>
 static bool Find(string s,string word,out int x,out int y,int x0=0,int y0=0,int x1=960,int y1=522){
   foreach(Match m in Regex.Matches(s,@"(\d+),(\d+):([^ ]+)")){
     x=int.Parse(m.Groups[1].Value);y=int.Parse(m.Groups[2].Value);
     if(m.Groups[3].Value.Contains(word)&&x>=x0&&x<=x1&&y>=y0&&y<=y1)return true;
   }
   x=y=-1;return false;
 }
 /// <summary>等待动作完成，记录最后一帧供复核。</summary>
 static string Page(string tag,params string[] words){
   string s="";
   for(int n=0;n<4;n++){
     using var m=Shot();s=Read(m);
     if(words.All(w=>s.Contains(w))||n==3){
       Cv2.ImWrite(root+"/ref/"+tag+".jpg",m);
       Need(words.All(w=>s.Contains(w)),tag+" 未匹配 "+string.Join("/",words)+" "+s[..Math.Min(s.Length,230)]);
       PageProof(tag,s,m);
       Console.WriteLine("确认 "+tag+" "+string.Join("/",words));return s;
     }
     Thread.Sleep(620);
   }
   throw new Exception(tag);
 }
 /// <summary>仅点击识别到的文字按钮。</summary>
 static void Button(string s,string word,int x0,int y0,int x1=960,int y1=522,int delay=870){
   Need(Find(s,word,out int x,out int y,x0,y0,x1,y1),"未找到按钮 "+word);
   T(x,y,delay);
 }
 /// <summary>限制模板匹配的区域与阈值。</summary>
 static (int x,int y) Icon(string name,int x,int y,int half,int reach,double threshold=.8){
   using var pic=Shot();using var src=Cv2.ImRead(Path.Combine(root,"templates",name+".jpg"));
   Need(!src.Empty()&&src.Width==1920&&src.Height==1080,"请检查本地识别模板 "+name);
   using var tpl=new Mat(src,new Rect((x-half)*2,(y-half)*2,4*half,4*half));
   using var region=new Mat(pic,new Rect((x-reach)*2,(y-reach)*2,4*reach,4*reach));
   using var result=region.MatchTemplate(tpl,TemplateMatchModes.CCoeffNormed);
   result.MinMaxLoc(out _,out var max,out _,out var pos);
   Need(max>=threshold,$"{name} 模板置信度不足 {max:F2}");
   return (x-reach+pos.X/2+half,y-reach+pos.Y/2+half);
 }
 /// <summary>确认已返回可操作的大世界。</summary>
 static void World(int pause=0){
   Thread.Sleep(pause);
   for(int i=0;i<75;i++){Guard();if(MainUI()){Thread.Sleep(460);return;}Thread.Sleep(550);}
   throw new Exception("等待主界面超时");
 }
 /// <summary>大地图选择区域。</summary>
 static void Region(string label){
   Need(MainUI(),"起始界面不符");K("M",1100);
   Need(Bv.WhichGameUi(game)==GameUiCategory.BigMap,"打开地图失败");
   T(913,505);var reg=Page("Areas","蒙德","尘歌壶");
   Button(reg,label,646,46,946,480,1400);
 }
 /// <summary>传送至妙香林宅邸。</summary>
 static void PotStart(){Region("尘歌壶");House();}
 /// <summary>同位置有两个图标，以宅邸为准。</summary>
 static void House(){
   Page("PotMap","妙香林","洞天仙力");
   // 使用 BetterGI 公共宅邸模板，不分发个人游戏画面。
   using(var area=game.CaptureToRectArea()){
      using var icon=area.Find(ElementRecognition.Get("SereniteaPotHome",area));
      Need(icon.IsExist(),"未定位到宅邸图标，停止传送");
      T((icon.X+icon.Width/2)/2,(icon.Y+icon.Height/2)/2);
   }
   var choice=Page("PotChoice","宅邸");
   Button(choice,"宅邸",620,170);
   var tp=Page("PotTP","妙香林","洞天仙力","传送");
   Button(tp,"传送",778,487,912,520,2600);World(1800);
   Console.WriteLine("已到宅邸");
 }
 /// <summary>对话首句结束后才点显式文字选项。</summary>
 static string Talk(string name,string word,string tag){
   var s=Page(tag,name);
   for(int i=0;i<5&&!s.Contains(word);i++){
     Need(Bv.WhichGameUi(game)==GameUiCategory.Talk && !s.Contains("再见"),"无法确认对话");
     T(477,465,930);s=Page(tag,name);
   }
   Need(s.Contains(word),"未识别 "+word);return s;
 }
 /// <summary>结束选项对话，确认回到游戏。</summary>
 static void Goodbye(string name){
   var s=Talk(name,"再见","Bye"+name);
   Button(s,"再见",633,244,909,446,1100);
   for(int i=0;i<5&&!MainUI();i++){
     if(Bv.WhichGameUi(game)==GameUiCategory.Talk)T(476,464);else Thread.Sleep(800);
   }
   World();
 }
 /// <summary>进入妙香林并定向寻找阿圆。</summary>
 static void Pot(){
   PotStart();K("D",680,1450);
   var s=Page("Tubby","阿圆");
   Need(Find(s,"阿圆",out _,out _,570,202,755,323),"阿圆不在交互区");
   K("F",1850);
   var menu=Talk("阿圆","信任等阶","TubbyTalk");
   Button(menu,"信任等阶",625,125,860,338,1550);
   ClaimPot();
 }
 /// <summary>读取宝钱余额与存量，未能读出时不宣告到账。</summary>
 static (int wallet,int bank) Balance(string s){
   var a=Regex.Match(s,@"8\d\d,2\d:(\d+)(?: |$)");
   var b=Regex.Match(s,@"5\d\d,42\d:(\d+)/2400");
   Need(a.Success,"宝钱余额不可读");
   if(!b.Success){
     using var view=Shot();
     using var label=new Mat(view,new Rect(980,828,210,50));
     var line=OcrFactory.Paddle.OcrWithoutDetector(label);
     Need(!Regex.IsMatch(line,@"\d{2,}|/"),"复查宝钱读数 "+line);
     Need(s.Contains("信任等阶")&&s.Contains("等阶奖励"),"未进入壶灵详情");
     return(int.Parse(a.Groups[1].Value),0);
   }
   return(int.Parse(a.Groups[1].Value),int.Parse(b.Groups[1].Value));
 }
 /// <summary>仅收取好感与洞天宝钱。</summary>
 static void ClaimPot(){
   var s=Page("BeforePot","信任等阶","入驻同伴","妙香林","等阶奖励");
   var (wallet,bank)=Option("Coins")?Balance(s):(0,0);
   Console.WriteLine($"宝钱 {wallet} 待领取 {bank}");
   if(Option("Friendship")){
     T(907,357,760);
     var love=Page("Companion");
     if(love.Contains("洞天赠礼")&&love.Contains("存储上限")){
       Console.WriteLine("好感暂无可领取");K("ESCAPE");
     }else{
       Thread.Sleep(1820); Console.WriteLine("已点击好感，检查赠礼状态");
       Page("CheckLove","入驻同伴","等阶奖励");
       T(907,357,850);
       var status=Page("LoveEmpty","洞天赠礼");
       Console.WriteLine("好感检查已返回赠礼说明");K("ESCAPE");
     }
     var after=Page("AfterLove","入驻同伴","等阶奖励");

   }
   if(Option("Coins")){
     if(bank>0){
       T(541,454,1050);var coins=See("Coins");
       if(coins.Contains("获得")||coins.Contains("点击空白")) T(470,474,920);
     }
     Thread.Sleep(1100);var end=Page("AfterPot","入驻同伴","等阶奖励");
     var total=Balance(end);
     Need(total.wallet==wallet+bank && total.bank==0,"宝钱未核实");
     Console.WriteLine($"洞天宝钱 +{bank} 余额 {total.wallet}");

   }
   K("ESCAPE",1250);Goodbye("阿圆");
 }

 /// <summary>领取有明确文案的一键奖励，禁止购买和代选。</summary>
 static string ClaimAll(string s,string tag,string anchor){
   foreach(var label in new[]{"一键领取","全部领取"}){
     if(!Find(s,label,out var x,out var y,655,420))continue;
     T(x,y,2550);var r=Page(tag+"Receipt");
     if(tag=="等级奖励"&&r.Contains("请选择获得的奖励")&&r.Contains("天赋培养材料"))r=PickBook(r);
     Need(!r.Contains("请选择")&&!r.Contains("取消"),"存在待选奖励");
     if(r.Contains("获得")||r.Contains("点击空白"))T(466,487);
     var result=Page(tag+"Verified",anchor);
     Need(!Find(result,label,out _,out _,655,420),"领取按钮仍在");
     Console.WriteLine(tag+" 已领取，按钮消失");return result;
   }
   Console.WriteLine(tag+" 无一键领取按钮");return s;
 }
 /// <summary>先领纪行点数，再检查等级奖励。</summary>
 static void Pass(){
   World();K("F4",1250);Page("PassStart","纪行");
   if(Option("PassPoints")){
     T(480,23);var tasks=Page("PassTasks","今日任务","本周任务");
     var verified=ClaimAll(tasks,"纪行任务","今日任务");
     int Exp(string line){
        var m=Regex.Match(line,@"纪行经验(\d{1,3})/1000\b");
        return m.Success?int.Parse(m.Groups[1].Value):-1;
     }
     var from=Exp(tasks);var to=Exp(verified);
     if(from>=0 && to>from)Console.WriteLine($"纪行经验 +{to-from}");

   }
   if(Option("PassRewards")){
     T(431,23,1200);var levels=Page("PassLevels","纪行等级","大地纪行");
     ClaimAll(levels,"等级奖励","大地纪行");

   }
   K("ESCAPE",1100);World();
 }
 /// <summary>检查历练点与委托总奖励。</summary>
 static bool Commission(){
   World();K("F1",1200);var book=Page("Book","委托","秘境");
   Button(book,"委托",112,144,175,199);var s=Page("Daily","每日委托奖励","历练点");
   if(!s.Contains("4/4") && !s.Contains("今日奖励已领取") && ClaimIcon()){
     var popup=Page("DailyResult");
     if(popup.Contains("获得") && Find(popup,"原石",out int px,out int py,100,240,835,365)){
       var amount=Regex.Match(popup,@"(\d+),(\d+):(10|20|30|40)\b");
       if(amount.Success && Math.Abs(int.Parse(amount.Groups[1].Value)-px)<15 &&
          py-int.Parse(amount.Groups[2].Value) is >=10 and <=26)
         Console.WriteLine("历练奖励 原石 +"+amount.Groups[3].Value);
     }
     if(popup.Contains("获得")||popup.Contains("点击空白"))T(460,479);
     s=Page("DailyChecked","每日委托奖励");
   }
   var progress=Regex.Match(s,@"(?:3[2-7]\d),1[6-9]\d:([0-4]/4)\b");
   Console.WriteLine("委托 "+(progress.Success?progress.Groups[1].Value:s.Contains("4/4")?"4/4":"未完成或未识别")+" "+(s.Contains("今日奖励已领取")?"今日奖励已领取":"待协会核对"));
   K("ESCAPE",1080);World();
   return s.Contains("4/4") && !s.Contains("今日奖励已领取");
 }
 /// <summary>分项实机核验。</summary>
 static void Rewards(){Commission();Pass();}
 /// <summary>通过地区页锁定蒙德城内的东侧锚点。</summary>
 static void Heal(){
   Guard();
   if(MainUI())K("M",1250);
   Need(Bv.WhichGameUi(game)==GameUiCategory.BigMap,"未在地图");
   T(913,505);var reg=Page("HealAreas","蒙德","尘歌壶");
   Button(reg,"蒙德",646,46,946,480,1500);
   var h=Page("HealMap","蒙德城","风起地");
   Need(Find(h,"风起地",out int hx,out int hy,521,320,710,453),"未定位风起地");T(hx,hy+25,1000);
   var tp=Page("HealPos","七天神像","风起地");
   Button(tp,"传送",780,483,910,518,3400);World(1200);
   K("S",5300,740);K("1",1800);
   VerifyWorld("StatueEnd");
   Console.WriteLine("风起地七天神像恢复");
 }
 static void GuildTp(){
   Region("蒙德");
   var map=Page("Mond","蒙德城");
   T(480,270);
   var choice=Page("MondChoice","传送锚点");
   if(!choice.Contains("奇怪装置"))Button(choice,"传送锚点",620,128,842,479);
   var tp=Page("MondTP","蒙德城","传送锚点");
   Button(tp,"传送",780,483,910,518,3100);World(1300);
   VerifyWorld("GuildStart");
 }
 /// <summary>从任一手册页切入个人提升指南。</summary>
 static void Guide(){
   World(); K("F1",1240);var book=Page("GuideBook","委托","秘境");
   Button(book,"秘境",118,198,182,247);
   var domains=Page("Domains","秘境","圣遗物");
   if(!Find(domains,"提升指南",out _,out _,637,383,840,461)){
      T(249,118);domains=Page("Training","提升指南");
   }
   Button(domains,"提升指南",650,380,838,464,1250);
   Page("GuideStart","角色等级","角色天赋");
 }
 /// <summary>通过已验证的角色头像定位，再以右侧官方名称复核。</summary>
 static string Character(BetterGenshinImpact.Mac.Services.GuideRoute route,bool boss){
   return Character(route,boss,out _,out _);
 }
 static string Character(BetterGenshinImpact.Mac.Services.GuideRoute route,bool boss,out int x,out int y){
   var name=route.Character;
   using var face=Cv2.ImRead(Path.Combine(root,"templates",route.Portrait+".jpg"));
   using var tile=new Mat(face,new Rect(route.X,route.Y,86,84));
   using var m=Shot();using var candidates=new Mat(m,new Rect(34,90,562,843));
   using var scores=candidates.MatchTemplate(tile,TemplateMatchModes.CCoeffNormed);
   scores.MinMaxLoc(out _,out var max,out _,out var pos);
   Need(max>.80,$"未找到{name}头像 {max:F2}");
   x=(pos.X+34+43)/2;y=(pos.Y+90+42)/2;
   T(x,y);
   var s=Page("Selected",name,"角色等级");
   if(!boss){T(700,131);return Page("Artifacts",name,route.Material);}
   for(int attempt=0;attempt<3;attempt++){
      Need(Find(s,name,out _,out _,344,50,540,85)&&Find(s,"角色等级",out _,out _,365,117,450,144),
           "提升指南的角色或等级标签变化");
      T(attempt==0?406:443,131,1280);
      using var tabFrame=Shot();
      s=Read(tabFrame);
      if(ActiveLevel(tabFrame,s,name)){
         Cv2.ImWrite(root+"/ref/Level.jpg",tabFrame);
         Console.WriteLine("确认角色等级页已选中 "+name);return s;
      }
      Console.WriteLine("尚未选中角色等级页，第"+(attempt+1)+"次");
   }
   throw new InvalidOperationException("角色等级页未选中，不点击材料");
 }
 // 标签标题一直存在。选中的标签两侧为白底，只有内容和选中状态一致才允许读取材料。
 static bool ActiveLevel(Mat m,string text,string name){
    if(!Find(text,name,out _,out _,344,50,540,85) ||
       !Find(text,"角色等级",out _,out _,365,117,450,144) ||
       text.Contains("推荐提升天赋等级"))return false;
    using var right=new Mat(m,new Rect(875,252,40,22));
    using var left=new Mat(m,new Rect(686,252,35,22));
    static bool White(Mat roi){
      var avg=Cv2.Mean(roi);
      return Math.Min(avg.Val0,Math.Min(avg.Val1,avg.Val2))>240;
    }
    return White(right)&&White(left);
 }
 // 仅当目标角色、对应头像下方的等级和等级页完成提示同时吻合，才能确认无需再突破。
 static int? FinishedLevel(string text,string name,int x,int y){
   if(!Find(text,name,out _,out _,344,50,540,85) ||
      !Find(text,"角色等级",out _,out _,365,117,450,144) ||
      !Find(text,"角色等级方面暂无可提升事项",out _,out _,530,288,735,350))return null;
   var level=Regex.Matches(text,@"(?:^| )(\d+),(\d+):Lv\.(9\d|100)(?= |$)").Cast<Match>()
       .Any(m=>Math.Abs(int.Parse(m.Groups[1].Value)-x)<=18 &&
           int.Parse(m.Groups[2].Value)-y is >=24 and <=53);
   var a=Regex.Match(text,@"(?:^| )8\d\d,2\d:(\d{1,3})/200\b");
   return level && a.Success && int.Parse(a.Groups[1].Value)<=200 ? int.Parse(a.Groups[1].Value) : null;
 }
 // 完成突破不表示背包里还存着目标数量。结算核对仍须读真实库存。
 static (int resin,int owned)? ReadBossGoal(out int balance){
   var s=Character(Boss,true,out int x,out int y);
   if(FinishedLevel(s,Boss.Character,x,y) is int amount){
     Need(!File.Exists(PendingFile),"上次首领结算未核清");
     balance=amount;
     Console.WriteLine($"原粹树脂 {balance}/200");
     Console.WriteLine($"已核实角色无需突破 {Boss.Character}");
     return null;
   }
   Need(!s.Contains("暂无可提升事项"),"无提升事项，但未能核实角色等级，停止本次培养");
   var live=CountBoss(s);balance=live.resin;return live;
 }
 /// <summary>动态读取角色突破素材与树脂，避免使用上次库存。</summary>
 static (int resin,int owned) CountBoss(string s){
   var a=Regex.Match(s,@"8\d\d,2\d:(\d+)/200\b");
   if(!a.Success) a=Regex.Match(Page("LevelRetry",Boss.Character),@"8\d\d,2\d:(\d+)/200\b");
   T(374,366);
   var popup=Page("BossStock",Boss.Material,Boss.Name);
   var b=Regex.Match(popup,@"培养需求(\d{1,5})/[1-9]\d{0,4}\b");
   K("ESCAPE",790);
   Page("CheckedLevel",Boss.Character,Boss.Name);
   Need(a.Success&&b.Success,"未能识别首领存量");
   var state=(int.Parse(a.Groups[1].Value),int.Parse(b.Groups[1].Value));
   Console.WriteLine($"原粹树脂 {state.Item1}/200，{Boss.Character} · {Boss.Material} {state.Item2}/{Goal}");
   return state;
 }
 /// <summary>回到大世界，不确认任何弹窗。</summary>
 static void Back(){
   for(int i=0;i<5&&!MainUI();i++){K("ESCAPE",1280);}
   World();
 }
 /// <summary>从大世界读当前状态。</summary>
 static void StockCheck(){
   Guide();var stock=ReadBossGoal(out _);Back();
   if(stock is not {} live)return;
   if(live.owned<Goal&&live.resin<40)Console.WriteLine("保留树脂等待"+Boss.Name);
   else Console.WriteLine("库存查询结束");
 }
 /// <summary>使用游戏当前版本提供的传送点与追踪入口；不点击地脉花。</summary>
 static void Route(BetterGenshinImpact.Mac.Services.GuideRoute route){
   Guide();var s=Character(route,false);
   Need(s.Contains(route.Character)&&s.Contains(route.Material),"秘境来源变化");
   T(896,310,1400);
   var tp=Page("ArtifactTP",route.Name,route.Material,"消耗20");
   Button(tp,"传送",781,480,906,521,3700);
   World(1500);Page("ArtifactLanding","Lv.");
   foreach(int duration in route.WalkMs)K("W",680,duration);
   Page("ArtifactDoor",route.Name);
   Console.WriteLine(route.Name+"到达，未挑战");
 }

 /// <summary>首领手册和传送追踪两次核对。</summary>
 static void Sea(){
   Page("SeaLevel",Boss.Character,Boss.Name);
   T(894,370,1240);var target=Page("BossPage",Boss.Name,"需求角色");
   if(target.Contains("停止追踪")){
     Button(target,"停止追踪",620,375,810,475);
     target=Page("BossReady",Boss.Name,"前往");
   }
   Button(target,"前往",623,375,799,472,1400);
   var tp=Page("Sea",Boss.Name,"传送并追踪","消耗40");
   Button(tp,"传送并追踪",781,480,906,521,4100);World(1600);VerifyWorld("BossLanding");
   Approach();
 }
 static void Approach(){
   Icon(Boss.StartMarker,84,62,31,49,.70);
   var walk=Boss.WalkMs;
   for(int i=0;i<walk.Length;i++)K("W",i==0?640:i==walk.Length-1?650:100,walk[i]);
   VerifyWorld("SeaReached");
   Icon(Boss.EndMarker,84,62,31,49,.64);
   Console.WriteLine(Boss.Name+"场边已确认");
 }
 /// <summary>固定一号位角色，避免移速差异。蒙德城跨过锚点前的围栏。</summary>
 static void WalkGuild(){
   World();K("1",820);
   K("W",660,1560);
   Guard();
   ctl.Keyboard.KeyDown(User32.VK.VK_W);
   try{Thread.Sleep(290);K("SPACE",2850,145);}finally{ctl.Keyboard.KeyUp(User32.VK.VK_W);}
   Thread.Sleep(710);Need(MainUI(),"越过围栏后游戏状态异常");
   K("W",710,3500);K("W",690,3250);
   K("A",108,650);K("W",700,2050);
   K("D",740,1070);
   for(int i=0;i<6;i++){
      var s=Page("Front"+i);
      if(Find(s,"凯瑟琳",out _,out _,593,236,756,313)){Console.WriteLine("已到凯瑟琳交互区");return;}
      Need(MainUI(),"协会接近异常");
      if(Find(s,"凯瑟琳",out int x,out _,48,62,924,266)||Find(s,"接待员",out x,out _,48,64,924,266)){
        if(x<340)K("A",670,Math.Clamp((480-x)*2,230,680));
        else if(x>636)K("D",670,Math.Clamp((x-480)*2,230,655));
        else K("W",600,425);
      }else if(i<2){
         // 在接待员右侧有可攀爬的门框，先松手，再横移回柜台。
         K("X",600);K("A",720,i==0?1060:460);
      }
      else throw new Exception("未定位凯瑟琳");
   }
   throw new Exception("未接近凯瑟琳");
 }
 /// <summary>已确认到达接待员后才开始对话。</summary>
 static string Kate(){
   var s=Page("Kate","凯瑟琳");
   Need(Find(s,"凯瑟琳",out _,out _,581,226,758,316),"交互对象不匹配");
   K("F",2030);return Talk("凯瑟琳","探索派遣","GuildMenu");
 }
 /// <summary>只在每日奖励尚未领取时走凯瑟琳奖励分支。</summary>
 static void Guild(bool claim,bool here=false,bool dispatch=true){
   if(!here)GuildTp();
   // 传送前已核对蒙德城锚点，对话前还会识别凯瑟琳。自定义小地图校验可选。
   if(File.Exists(Path.Combine(root,"templates","GuildSpawn.jpg")))Icon("GuildSpawn",84,62,29,43,.66);
   WalkGuild();var menu=Kate();
   if(claim){
     Button(menu,"每日委托",632,100,889,350,1860);
     for(int n=0;n<12&&!MainUI();n++){
       var page=Page("CommissionClaim"+n);
       if(page.Contains("取消")||page.Contains("购买"))throw new Exception("委托存在未识别的选择");
       if(page.Contains("探索派遣")){Goodbye("凯瑟琳");break;}
       if(page.Contains("获得")||page.Contains("点击空白"))T(465,477);
       else if(page.Contains("凯瑟琳"))T(480,482);
       else Thread.Sleep(780);
     }
     World();if(!dispatch)return;menu=Kate();
   }
   Button(menu,"探索派遣",635,125,900,399,1420);
   Expedition();
 }
 /// <summary>只收已完成队伍，再次派遣沿用游戏原来的配置，不触碰召回。</summary>
 static void Expedition(){
   var s=Page("Dispatch","探索派遣","派遣限制");
   var right=Regex.Match(s,@"派遣限制\d/5");var remain=Regex.Match(s,@"\d+小时\d+分钟");
   Console.WriteLine(right.Value+" "+remain.Value);
   // 已进入派遣页且距完成不足三分钟时，在原页等待一次，避免为最后几秒再跑一整轮。
   if(Option("WaitForExpedition")&&Regex.IsMatch(s,@"(?<!\d)0小时0?[012]分钟")&&!s.Contains("全部领取")&&!s.Contains("一键领取")){
     Console.WriteLine("本队即将完成，等候结算");
     for(int i=0;i<25;i++){
       Thread.Sleep(7700);Guard();
       s=Page("DispatchReady","派遣限制");
       if(s.Contains("全部领取")||s.Contains("一键领取")||s.Contains("探险完成")) break;
     }
   }
   if(Find(s,"全部领取",out int x,out int y,28,465,275,521)||Find(s,"一键领取",out x,out y,28,465,275,521)){
     T(x,y,1530);var result=Page("DispatchReward");
     Console.WriteLine("已点击全部领取，核验派遣结算");
     Need(result.Contains("派遣"),"结算后没有重派按钮");
     var button=result.Contains("再次派遣")?"再次派遣":"重新派遣";
     Button(result,button,38,305,946,521,1840);
     var end=Page("Dispatched","派遣限制","5/5");
     Need(!end.Contains("全部领取")&&!end.Contains("一键领取"),"重派后仍有未收取");
     Console.WriteLine("派遣领取与重派已核对 5/5");
   }else{
     Need(s.Contains("5/5") && !s.Contains("完成") && (s.Contains("探险中")||s.Contains("小时")),"无法核实派遣状态");
     Console.WriteLine("5/5 正在探索，不召回");
   }
   K("ESCAPE",1500);World();
 }
 /// <summary>仅处理已登录游戏的入口和资源更新通知，绝不操作账户选择。</summary>
 static bool Hud(string s)=>s.Contains("Lv.")||Regex.IsMatch(s,@"4\d\d,50\d:\d+/\d{4,6}");
 static void Ready(){
   bool blessing=false, receipt=false; int entries=0, blank=0, titles=0;
   for(int i=0;i<48;i++){
     Guard();
     using var m=Shot();var s=Read(m);
     if(i%6==0)Console.WriteLine($"载入检查 {i+1}，识别文本长度 {s.Length}，进入尝试 {entries}");
     if(s.Length==0)blank++;else blank=0;
     if(blank>=12 && entries==0 && !blessing && !receipt)
        throw new Exception("启动阶段持续空帧，尚无进入操作");
     if(MainUI()&&Hud(s)){PrepareParty();
       Console.WriteLine("已确认进入大世界");return;
     }
     if(Regex.IsMatch(s, "验证码|手机号|选择账号|确认购买|重新登录|更新通知|实名认证|用户协议"))
        throw new InvalidOperationException("请先手动处理游戏登录、更新或确认弹窗");
     if(!blessing && !s.Contains("购买") && !s.Contains("续费") &&
        Regex.IsMatch(s,@"剩余[0-9]+天") &&
        Find(s,"点击领取今日空月祝福奖励",out int bx,out int by,395,390,565,470)){
       Cv2.ImWrite(root+"/ref/Blessing.jpg",m);
       blessing=true;Console.WriteLine("已识别今日空月祝福，领取现有奖励");
       T(bx,by,1650);continue;
     }
     if(!receipt && Find(s,"获得",out _,out _,426,143,540,196) &&
        Regex.IsMatch(s,@"4[5-9]\d,2[5-8]\d:90\b") &&
        !s.Contains("购买") && !s.Contains("续费") &&
        Find(s,"空白",out int rx,out int ry,350,400,610,520)){
       if(File.Exists(Path.Combine(root,"templates","Blessing90.jpg")))Icon("Blessing90",480,232,22,31,.90);
       else Need(blessing,"仅在已识别空月祝福后确认本次领取");
       Proof(m,"blessing",new Rect(813,318,294,319));
       Cv2.ImWrite(root+"/ref/BlessingResult.jpg",m);
       receipt=true;Console.WriteLine("已确认原石结算 "+(Regex.IsMatch(s,@"\b90\b")?"90":"数量待看图"));
       T(rx,ry,1380);continue;
     }
     if(s.Contains("适龄提示") && !s.Contains("确认") &&
        Find(s,"点击进入",out int x,out int y,405,480,552,519) && (privateInput.Send(0).flags&15)==7){
       if(++titles>=2 && entries==0){
          entries++;
          Console.WriteLine("已两次识别到点击进入");
          T(x,y,5100);continue;
       }
     }else titles=0;
     Thread.Sleep(1420);
   }
   throw new Exception("游戏载入超时");
 }
 /// <summary>通过助手内置图标识别可领取的历练点。</summary>
 static bool ClaimIcon(){
   using var im=Shot();
   using var roi=new Mat(im,new Rect(733,655,880,210));
   using var tpl=Cv2.ImRead("GameTask/Common/Element/Assets/1920x1080/btn_claim_encounter_points_rewards.png");
   using var res=roi.MatchTemplate(tpl,TemplateMatchModes.CCoeffNormed);
   res.MinMaxLoc(out _,out double max,out _,out var loc);
   if(max<.86)return false;
   T((733+loc.X+tpl.Width/2)/2,(655+loc.Y+tpl.Height/2)/2,1340);return true;
 }
 /// <summary>分开记录今日已领和仍需前往协会的情况。</summary>
 static void CheckDaily(){ if(Commission())Console.WriteLine("待协会领取"); }
 /// <summary>只从已识别的菜单返回；不点击确认、召回或付费界面。</summary>
 static void Recover(){
   for(int i=0;i<6;i++){
     using var im=Shot();var s=Read(im);
     if(MainUI()&&Hud(s))return;
     if(Environment.GetEnvironmentVariable("BGI_BURST_RECOVERY")=="1" && TryLeaveBurst(s))continue;
     if(s.Contains("确认") && s.Contains("取消"))break;
     if(Bv.WhichGameUi(game)==GameUiCategory.Talk && s.Contains("阿圆")){Goodbye("阿圆");return;}
     if(Bv.WhichGameUi(game)==GameUiCategory.Talk && s.Contains("凯瑟琳")){Goodbye("凯瑟琳");return;}
     if(Bv.WhichGameUi(game)==GameUiCategory.BigMap||new[]{"纪行等级","提升指南","历练点","等阶奖励","洞天赠礼","每日委托奖励","派遣限制","冒险之证"}.Any(s.Contains)||Profile.BossRoutes.Any(r=>s.Contains(r.Material))){
       K("ESCAPE",1320);continue;
     }
     Thread.Sleep(780);
   }
   throw new Exception("无法安全返回主界面");
 }
 /// <summary>只按当前纪行任务配置选择仍有培养需求的天赋书。</summary>
 static string PickBook(string s){
   Need(s.Contains("天赋培养材料")&&s.Contains("请选择获得的奖励"),"未匹配天赋自选");
   foreach(var item in Settings("领取纪行奖励").BookChoices){
     var book=BetterGenshinImpact.Mac.Services.DomainCatalog.Items.SingleOrDefault(i=>!i.Weapon&&i.Name==item);
     if(book==null)continue;
     if(!Find(s,book.Family,out int x,out int y,363,195,535,225))continue;
     T(x,y-32,920);var detail=Page("BookChoice","请选择获得的奖励");
     var q=Regex.Match(detail,@"培养需求(\d+)/(\d+)");
     if(!Find(detail,item,out _,out _,570,133,754,165)||!q.Success||int.Parse(q.Groups[1].Value)>=int.Parse(q.Groups[2].Value))continue;
     Console.WriteLine("自选 "+item+" "+q.Value);
     Button(detail,"领取",537,415,663,471,1640);
     return Page("BookReceipt");
   }
   Button(s,"取消",301,409,468,470);
   throw new Exception("未匹配培养目标的自选奖励，已保留");
 }
}
