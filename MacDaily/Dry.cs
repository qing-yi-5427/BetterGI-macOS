using BetterGenshinImpact.Core.Input;
using Vanara.PInvoke;
/// <summary>只记录触发器的输出，禁止向游戏发送事件。</summary>
sealed class Dry : InputChannelBase, IInputBackend {
    public List<string> Events = new();
    public CancellationTokenSource Stop {get;set;}
    private void Record(string s) {Events.Add(s); Stop?.Cancel();}
    public IInputChannel Foreground => this;
    public IInputChannel Background => this;
    public InputBackendKind Kind => InputBackendKind.Win32;
    public void Dispose() => ReleaseAll();
    protected override void OnKeyDown(User32.VK key) => Record("down "+key);
    protected override void OnKeyUp(User32.VK key) => Record("up "+key);
    protected override void OnMouseButton(InputMouseButton b, bool down) => Record($"{b} {down}");
    protected override void OnMoveBy(int x,int y) => Record($"move {x},{y}");
    protected override void OnMoveTo(double x,double y) => Record($"to {x},{y}");
    protected override void OnScroll(int n) => Record("scroll "+n);
}
