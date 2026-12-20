using OpenCvSharp;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Mac.Platform;
/// <summary>仅使用离线画面和截获坐标，不发送任何系统输入。</summary>
internal static partial class Lab {
 /// <summary>检验帧、OCR 和点击在不同缩放与屏幕排列下使用同一坐标系。</summary>
 static void TestViewport(){
   var desktop=PrimaryScreen.WorkingArea;
   using var sample=new Mat(1080,1920,MatType.CV_8UC3,Scalar.Black);
   Cv2.Circle(sample,new Point(1350,288),32,Scalar.White,-1);
   foreach(var (scale,width,left,top,title) in new[]{
      (1.0,960,0,44,28),(2.0,960,875,30,28),(1.0,1920,-1920,0,0),
      (1.5,1280,-1320,32,28),(2.0,1440,1920,-900,0),(1.0,1366,0,0,0)}){
      var win=new BgiMacWindowInfo{WindowId=41,Pid=110,X=left,Y=top,Width=width,
         Height=Math.Round(width*9d/16)+title,ContentOffsetY=title,BackingScale=scale,IsOnScreen=1};
      Need(SameContent(win,win),"合法的游戏区域未识别");
      using var raw=sample.Resize(new Size((int)Math.Round(width*scale),(int)Math.Round((win.Height-title)*scale)));
      using var normalized=DailyCapture.ConvertFrame(win,raw);
      Need(normalized.Frame.Size()==sample.Size()&&normalized.Frame.At<Vec3b>(288,1350).Item0>245,"归一化帧与原图错位");
      // 在原生移动前终止，验证真正的输入适配器而不移动光标。
      bool captured=false;
      using var backend=new MacInputBackend(0,(x,y)=>{
         var pt=ContentPoint(win,x,y);
         Need(Math.Abs(pt.X-left-width*1350d/1920)<.001&&
              Math.Abs(pt.Y-top-title-(win.Height-title)*288/1080)<.001,"窗口映射偏移");
         captured=true;throw new OperationCanceledException();
      });
      try{backend.Foreground.Mouse.MoveMouseTo(1350d*65535/desktop.Width,288d*65535/desktop.Height);}
      catch(OperationCanceledException)when(captured){}
      Need(captured,"未进入窗口映射");
      var changed=win;changed.X+=1;Need(!SameContent(win,changed),"未检测到游戏移动");
      changed=win;changed.BackingScale+=.5;Need(!SameContent(win,changed),"未检测到缩放变化");
      changed=win;changed.IsOnScreen=0;Need(!SameContent(win,changed),"未检测到窗口不可见");
      changed=win;changed.Height+=90;Need(!IsGameContent(changed),"未阻止错误比例");
      changed=win;changed.BackingScale*=2;
      bool rejected=false;
      try{using var invalid=DailyCapture.ConvertFrame(changed,raw);}catch(InvalidOperationException){rejected=true;}
      Need(rejected,"未拦截帧尺寸不符");
   }
   Console.WriteLine("六组窗口帧和输入映射、跨屏偏移及窗口变化保护通过");
 }
}
