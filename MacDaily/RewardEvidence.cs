using OpenCvSharp;
using System.Text.Json;
using System.Text.RegularExpressions;

internal static partial class Lab {
 // 通知仅写入本轮私有目录。不依赖可覆盖的 ref 文件，也不保存完整游戏窗口。
 static readonly string ReportKey=Environment.GetEnvironmentVariable("BGI_REPORT_KEY")??"";
 static readonly bool ReportEnabled=Regex.IsMatch(ReportKey,@"\A[0-9]{8}-[0-9]{6}\z");
 static string RewardFolder=>Path.Combine(root,"logs","proof",ReportKey);
 static string domainRound="";
 /// <summary>同一执行进程可能多次打开同一手册页，按结算顺序标识余额。</summary>
 static bool checkingRewardBalance;
 /// <summary>仅接受手册右上角唯一的原粹树脂读数。忽略同屏的材料、浓缩树脂和地图标记。</summary>
 static int HandbookBalance(string text){
   var hits=Regex.Matches(text,@"(?:^| )(\d+),(\d+):(\d{1,3})/200(?= |$)")
       .Cast<Match>().Where(m=>int.Parse(m.Groups[1].Value) is >=690 and <=758 &&
          int.Parse(m.Groups[2].Value) is >=96 and <=120).ToArray();
   if(hits.Length!=1)return -1;
   int amount=int.Parse(hits[0].Groups[3].Value);
   return amount<=200 ? amount : -1;
 }


 static string NewProofId()=>DateTime.UtcNow.Ticks.ToString("D19");

 /// <summary>所有图片在游戏进程内先裁切。保存失败不改变执行流程和树脂结算。</summary>
 static void Proof(Mat m,string kind,Rect rect,string id=null,Dictionary<string,int> items=null){
   if(!ReportEnabled||m.Width!=1920||m.Height<1044||rect.Bottom>1000)return;
   try{
     Directory.CreateDirectory(RewardFolder);
     var path=Path.Combine(RewardFolder,(id??NewProofId())+"-"+kind);
     using var region=new Mat(m,rect);
     if(!File.Exists(path+".jpg"))Cv2.ImWrite(path+".jpg",region);
     if(items!=null&&items.Count>0)
        File.WriteAllText(path+".json",JsonSerializer.Serialize(items));
   }catch(Exception){Console.WriteLine("通知截图未留存 "+kind);}
 }
 /// <summary>退出按钮已定位，此时只截奖励卡片带，避免识别器不可用时连截图也丢失。</summary>
 static void DomainOpened(Mat m){
   domainRound=NewProofId();
   Proof(m,"domain1",new Rect(220,424,1480,228),domainRound);
 }
 /// <summary>只记录主仓已判重的真实物品数量，不接收目标、估算数量或原始 OCR。</summary>
 static void DomainPage(Mat m,int page,Dictionary<string,int> items){
   if(!ReportEnabled||domainRound.Length==0||page<1||page>3)return;
   var known=items.Where(p=>p.Value is >0 and <=999999 && Regex.IsMatch(p.Key,@"\A[「」·『』\u4e00-\u9fff]{1,32}\z"))
     .ToDictionary(p=>p.Key,p=>p.Value);
   Proof(m,"domain"+page,new Rect(220,424,1480,228),domainRound,known);
 }
 /// <summary>只配对卡片下方名称与同列数量，排除按钮、账号和其他识别文本。</summary>
 static Dictionary<string,int> PopupItems(string s,int offset=0){
   var points=Regex.Matches(s,@"(?:^| )(\d+),(\d+):([^ ]+)").Cast<Match>()
     .Select(m=>(x:int.Parse(m.Groups[1].Value),y:int.Parse(m.Groups[2].Value)+offset,text:m.Groups[3].Value)).ToArray();
   var allowed=new HashSet<string>{"原石","好感经验","冒险阅历","摩拉","精锻用魔矿","精锻用良矿","精锻用杂矿","大英雄的经验","冒险家的经验","流浪者的经验","脆弱树脂","纠缠之缘","相遇之缘","祝圣精华","祝圣油膏"};
   var result=new Dictionary<string,int>();
   foreach(var p in points.Where(p=>p.y is >=250 and <=352 && allowed.Contains(p.text))){
     var n=points.Where(a=>Math.Abs(a.x-p.x)<16 && p.y-a.y is >=9 and <=27 && Regex.IsMatch(a.text,@"^[1-9]\d{0,5}$")).ToList();
     if(n.Count==1)result[p.text]=result.GetValueOrDefault(p.text)+int.Parse(n[0].text);
   }
   return result;
 }
 /// <summary>邮箱只取弹窗内逐张物品卡，卡间和周围可能透出的正文不入图。</summary>
 static void MailProof(Mat frame){
   if(!ReportEnabled)return;
   try{
     using var clean=new Mat(frame.Size(),frame.Type(),new Scalar(47,42,38,255));
     using var band=new Mat(frame,new Rect(215,360,1490,366));
     using var mask=new Mat();
     Cv2.InRange(band,new Scalar(161,177,186,0),new Scalar(248,253,255,255),mask);
     using var kernel=Cv2.GetStructuringElement(MorphShapes.Rect,new Size(37,5));
     using var close=Cv2.GetStructuringElement(MorphShapes.Rect,new Size(9,3));
     Cv2.MorphologyEx(mask,mask,MorphTypes.Close,close);
     Cv2.MorphologyEx(mask,mask,MorphTypes.Open,kernel);
     Cv2.FindContours(mask,out Point[][] contours,out _,RetrievalModes.External,ContourApproximationModes.ApproxSimple);
     var cards=contours.Select(c=>Cv2.BoundingRect(c)).Where(r=>r.Width is >=109 and <=136 && r.Height is >=16 and <=51)
       .Select(r=>new Rect(215+r.X,360+r.Y-123,r.Width,123+r.Height)).OrderBy(r=>r.X).ToArray();
     if(cards.Length==0||cards.Length>11)return;
     if(cards.Any(c=>c.Top<285||c.Bottom>739))return;
     foreach(var r in cards){
       using var src=new Mat(frame,r);using var dst=new Mat(clean,r);src.CopyTo(dst);
     }
     int top=cards.Min(r=>r.Y)-6;
     var crop=new Rect(cards[0].X-6,top,cards.Max(r=>r.Right)-cards[0].X+12,cards.Max(r=>r.Bottom)-top+6);
     var id=NewProofId();
     Proof(clean,"mail",crop,id);
     // 只读卡片数字和标签所在的窄带，不记录 OCR 原文。
     try{
       var labels=ReadStrip(frame,crop.X,540,crop.Width,113);
       var items=PopupItems(labels,270);
       if(items.Count>0){
          var file=Path.Combine(RewardFolder,id+"-mail.jpg");
          File.WriteAllText(Path.ChangeExtension(file,".json"),JsonSerializer.Serialize(items));
       }
     }catch(Exception){}
   }catch(Exception){Console.WriteLine("邮件卡片未留存");}
 }
 /// <summary>仅从已识别的场景中摘取回执。不得着眼文件名直接转发历史截图。</summary>
 static void PageProof(string tag,string s,Mat m){
   if(!ReportEnabled)return;
   try{
     if(tag.StartsWith("EventBudget")&&HandbookBalance(s)>=0)
       Proof(m,"eventbefore",new Rect(1321,185,211,69));
     if((tag=="Domains"||tag.StartsWith("BudgetDomains"))&&HandbookBalance(s)>=0)
       Proof(m,checkingRewardBalance?"after":"before",new Rect(1321,185,211,69));
     if((tag=="Daily"||tag=="DailyChecked"||tag.StartsWith("DailyReview"))&&s.Contains("每日委托奖励"))
       Proof(m,"progress",new Rect(382,327,350,117));
     if(tag=="BeforePot"||tag=="AfterPot"){
       Proof(m,tag=="BeforePot"?"wallet":"coins",new Rect(1554,13,183,63));
       if(tag=="AfterPot")Proof(m,"pot",new Rect(216,136,744,696));
     }
     if(tag=="LoveEmpty"&&s.Contains("洞天赠礼"))Proof(m,"love",new Rect(505,254,910,215));
     if(tag=="DispatchReward"&&s.Contains("派遣"))Proof(m,"dispatch",new Rect(485,134,963,803));
     if(tag=="纪行任务Receipt"&&s.Contains("今日任务"))Proof(m,"pass",new Rect(418,309,1334,543));
     if(tag=="纪行任务Verified"&&s.Contains("今日任务")){
       var info=new Dictionary<string,int>();
       var lv=Regex.Match(s,@"纪行等级(\d{1,2})\b");
       var xp=Regex.Match(s,@"纪行经验(\d{1,3})/1000\b");
       if(lv.Success)info["等级"]=int.Parse(lv.Groups[1].Value);
       if(xp.Success)info["进度"]=int.Parse(xp.Groups[1].Value);
       Proof(m,"passbar",new Rect(128,207,674,79),items:info);
     }
     if(!s.Contains("获得")||s.Contains("请选择"))return;
     string k=tag switch{
       "DailyResult"=>"daily","SeaLoot"=>"boss","等级奖励Receipt" or "BookReceipt"=>"level",
       _ when tag.StartsWith("CommissionClaim")&&s.Contains("空白")=>"guild",_=>null};
     if(k==null)return;
     var items=PopupItems(s);
     // 只检测数量和名称窄带，避免全屏 OCR 漏掉个位数或混入背景数字。
     foreach(var pair in PopupItems(ReadStrip(m,540,540,843,113),270))
       items.TryAdd(pair.Key,pair.Value);
     var span=Regex.Matches(s,@"(?:^| )(\d+),(\d+):[1-9]\d{0,5}(?= |$)").Cast<Match>()
       .Where(a=>int.Parse(a.Groups[2].Value) is >=264 and <=309)
       .Select(a=>Math.Abs(2*int.Parse(a.Groups[1].Value)-960)).ToList();
     int w=span.Count==0||k=="boss"?750:Math.Clamp(span.Max()+120,202,750);
     Proof(m,k,new Rect(960-w,388,w*2,267),items:items);
   }catch(Exception){Console.WriteLine("奖励图片识别未完成");}
 }
}
