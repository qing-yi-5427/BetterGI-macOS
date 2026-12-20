#nullable enable
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Mac.Platform;
using Fischless.GameCapture;
using OpenCvSharp;
using Vanara.PInvoke;

/// <summary>一条龙识别使用固定坐标系，所有输入按本次绑定的实际内容区域反向换算。</summary>
internal static partial class Lab {
 /// <summary>忽略标题栏，允许窗口按逻辑点取整产生的 1 点误差。</summary>
 static bool IsGameContent(BgiMacWindowInfo window) =>
    window.IsOnScreen!=0 && window.BackingScale>0 && window.Width>0 &&
    window.ContentOffsetY>=0 && window.Height>window.ContentOffsetY &&
    Math.Abs(window.Height-window.ContentOffsetY-window.Width*9/16)<=1;

 /// <summary>切屏、移动、调整缩放时必须重新绑定后才可继续输入。</summary>
 static bool SameContent(BgiMacWindowInfo a,BgiMacWindowInfo b) =>
    IsGameContent(b) && a.WindowId==b.WindowId && a.Pid==b.Pid &&
    a.X==b.X && a.Y==b.Y && a.Width==b.Width && a.Height==b.Height &&
    a.ContentOffsetY==b.ContentOffsetY && a.BackingScale==b.BackingScale;

 /// <summary>只映射内容区域，支持左侧副屏的负坐标。</summary>
 static (double X,double Y) ContentPoint(BgiMacWindowInfo window,double x,double y){
    if(!(x>=0 && x<1920 && y>=0 && y<1080)) throw new ArgumentOutOfRangeException("游戏内容区域外的坐标");
    return (window.X+x*window.Width/1920,
            window.Y+window.ContentOffsetY+y*(window.Height-window.ContentOffsetY)/1080);
 }

 /// <summary>鼠标移动前复查前台进程和窗口。</summary>
 static (double X,double Y) MapInput(double x,double y){
    Guard();
    return ContentPoint(w,x,y);
 }

 /// <summary>将 ScreenCaptureKit 的真实窗口帧转换至任务识别空间，原始画面与绑定不符时禁止使用。</summary>
 sealed class DailyCapture(BgiMacWindowInfo window) : IGameCapture {
    // 捕获指定窗口，避免读取其他显示器或桌面。
    readonly ScreenCaptureKitGameCapture _source=new();
    /// <summary>任务识别视口的原点即游戏内容左上角。</summary>
    public static GameViewport Viewport=>new(new RECT(0,0,1920,1080),1);
    /// <summary>底层流状态。</summary>
    public bool IsCapturing=>_source.IsCapturing;
    /// <summary>启动窗口捕获。</summary>
    public void Start(nint handle,Dictionary<string,object>? settings=null)=>_source.Start(handle,settings);
    /// <summary>停止窗口捕获。</summary>
    public void Stop()=>_source.Stop();
    /// <summary>释放流。</summary>
    public void Dispose()=>_source.Dispose();
    /// <summary>1920 × 1080 时复用帧数据，其他尺寸根据像素密度缩放。</summary>
    public static GameCaptureFrame ConvertFrame(BgiMacWindowInfo win,Mat pixels){
       if(!IsGameContent(win)||pixels.Empty()||
          Math.Abs(pixels.Width-win.Width*win.BackingScale)>1 ||
          Math.Abs(pixels.Height-(win.Height-win.ContentOffsetY)*win.BackingScale)>1)
          throw new InvalidOperationException("window changed，窗口与实际捕获帧不符");
       var image=pixels.Width==1920&&pixels.Height==1080
          ? new Mat(pixels,new Rect(0,0,1920,1080))
          : pixels.Resize(new Size(1920,1080),0,0,pixels.Width>1920?InterpolationFlags.Area:InterpolationFlags.Cubic);
       return new GameCaptureFrame(image,Viewport.ScreenRect);
    }
    /// <summary>全流程共用归一化帧，包括战斗和秘境中的连续识别。</summary>
    public GameCaptureFrame? Capture(){
       using var raw=_source.Capture();
       return raw==null?null:ConvertFrame(window,raw.Frame);
    }
 }
}
