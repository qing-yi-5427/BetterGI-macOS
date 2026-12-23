using OpenCvSharp;
internal static partial class Lab {
 static void OpenInbox(){
   using var m=Shot();
   using var badge=Cv2.ImRead("GameTask/Common/Element/Assets/1920x1080/esc_mail_reward.png");
   // 主仓图标包含右上角的未读标记。只匹配信封本体，两种状态都要进邮箱。
   using var tpl=new Mat(badge,new Rect(8,27,52,41));
   using var roi=new Mat(m,new Rect(0,536,96,150));
   using var match=roi.MatchTemplate(tpl,TemplateMatchModes.CCoeffNormed);
   match.MinMaxLoc(out _,out var score,out _,out var pt);
   Console.WriteLine($"邮件信封匹配 {score:F3}");
   Need(score>.88,"派蒙菜单未核实邮件入口");
   T((pt.X+tpl.Width/2)/2,(536+pt.Y+tpl.Height/2)/2,1600);
 }
 static string ReadStrip(Mat m,int x,int y,int width,int height){
   using var region=new Mat(m,new Rect(x,y,width,height));
   return Read(region);
 }
 // 只检测工具栏和反馈，绝不把信件、收件人或正文写入日志。
 static bool IsInbox(string title)=>
   (title.Contains("邮箱")||title.Contains("邮件数"))&&title.Contains("邮件珍藏盒");
 static bool MailButton(Mat m,out int cx,out int cy){
   cx=cy=0;
   if(!IsInbox(ReadStrip(m,0,0,1920,103)))return false;
   var bottom=ReadStrip(m,0,946,370,96);
   using var icon=Cv2.ImRead("GameTask/Common/Element/Assets/1920x1080/collect.png");
   using var roi=new Mat(m,new Rect(78,950,116,92));
   using var match=roi.MatchTemplate(icon,TemplateMatchModes.CCoeffNormed);
   match.MinMaxLoc(out _,out var score,out _,out var pt);
   if(score<.85||!Find(bottom,"全部领取",out int x,out int y,90,2,167,47))return false;
   cx=x;cy=473+y;
   return Math.Abs((950+pt.Y+icon.Rows/2)/2-cy)<14;
 }
 static bool MailEmpty(string text)=>Find(text,"邮箱内附件已全部领取完毕",out _,out _,174,18,326,70);
 static bool MailObtained(string heading,string prompt)=>
   Find(heading,"获得",out _,out _,102,8,215,168)&&
   Find(prompt,"空白",out _,out _,52,12,273,184);
 static void ClaimMail(){
   World();K("ESCAPE",1550);
   try{
     OpenInbox();
     using var m=Shot();
     Need(MailButton(m,out int x,out int y),"邮箱与全部领取未同时定位");
     T(x,y,270);
     for(int i=0;i<9;i++){
       using var frame=Shot();
       if(MailEmpty(ReadStrip(frame,460,450,1000,180))){
         Console.WriteLine("邮件附件此前已全部领取");return;
       }
       if(MailObtained(ReadStrip(frame,640,100,640,340),ReadStrip(frame,640,666,640,374))){
         MailProof(frame);
         K("ESCAPE",1100);
         using var after=Shot();
         Need(IsInbox(ReadStrip(after,0,0,1920,103)),"已见邮件奖励，未确认返回邮箱");
         Console.WriteLine("邮件附件已领取，已核对奖励弹窗");return;
       }
       Thread.Sleep(195);
     }
     throw new InvalidOperationException("邮件领取结果未核实，不重复提交");
   }finally{ Back(); }
 }
 static void MailTest(){
   Need(MailEmpty("249,45:您的邮箱内附件已全部领取完毕")&&!MailEmpty("249,45:全部领取")&&
        !MailEmpty("34,22:您的邮箱内附件已全部领取完毕"),"邮件状态识别");
   Need(MailObtained("160,134:获得","162,76:点击空白区域继续")&&
       !MailObtained("160,134:获得","")&&!MailObtained("160,134:邮箱","162,76:点击空白区域继续"),"邮件回执识别");
   Console.WriteLine("邮件空状态、领取回执与误判保护通过");
 }
}
