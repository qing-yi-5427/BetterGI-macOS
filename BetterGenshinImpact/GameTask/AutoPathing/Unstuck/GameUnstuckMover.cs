using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Simulator.Extensions;
using BetterGenshinImpact.GameTask.AutoPathing.Model;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Runtime;
using OpenCvSharp;

namespace BetterGenshinImpact.GameTask.AutoPathing.Unstuck;

/// <summary>
/// 用截图、小地图定位和模拟按键实现脱困所需的游戏操作
/// </summary>
/// <param name="runtime">本次运行使用的运行环境</param>
/// <param name="rotateTask">视角旋转</param>
/// <param name="waypoint">当前路径点</param>
/// <param name="clock">不含暂停时长的计时器</param>
/// <param name="toTrackPoint">把地图图像坐标换算成脱困使用的坐标</param>
/// <param name="isSwimming">判断是否在游泳</param>
/// <param name="onFrame">每次截图后的检查，满足结束条件时抛出异常</param>
/// <param name="ct">取消令牌</param>
public sealed class GameUnstuckMover(
    GameRuntime runtime,
    CameraRotateTask rotateTask,
    WaypointForTrack waypoint,
    Stopwatch clock,
    Func<Point2f, Point2f?> toTrackPoint,
    Func<ImageRegion, bool> isSwimming,
    Action<ImageRegion> onFrame,
    CancellationToken ct) : IUnstuckMover, IDisposable
{
    /// <summary>最近一次观察的截图，微调朝向时复用</summary>
    private ImageRegion? _screen;

    /// <inheritdoc />
    public TimeSpan Elapsed => clock.Elapsed;

    /// <inheritdoc />
    public UnstuckSample Observe()
    {
        _screen?.Dispose();
        _screen = runtime.CaptureToRectArea();
        onFrame(_screen);

        var position = Navigation.GetPosition(_screen, waypoint.MapName, waypoint.MapMatchMethod);
        return new UnstuckSample(
            toTrackPoint(position),
            Bv.GetMotionStatus(_screen),
            isSwimming(_screen),
            position != default && Navigation.GetDistance(waypoint, position) < PathExecutor.ArriveDistance);
    }

    /// <inheritdoc />
    public Task TurnToAsync(float orientation) => rotateTask.WaitUntilRotatedTo((int)orientation, 5, 30);

    /// <inheritdoc />
    public void Steer(float orientation)
    {
        if (_screen != null)
        {
            rotateTask.RotateToApproach(orientation, _screen);
        }
    }

    /// <inheritdoc />
    public void SetForward(bool pressed) => SetKey(GIActions.MoveForward, pressed);

    /// <inheritdoc />
    public void SetBackward(bool pressed) => SetKey(GIActions.MoveBackward, pressed);

    /// <inheritdoc />
    public void Jump() => ActiveChannel().SimulateAction(GIActions.Jump);

    /// <inheritdoc />
    public void Drop() => ActiveChannel().SimulateAction(GIActions.Drop);

    /// <inheritdoc />
    public Task WaitAsync(int milliseconds) => runtime.Delay(milliseconds, ct);

    /// <inheritdoc />
    public void Dispose() => _screen?.Dispose();

    /// <summary>新动作只能送往本次任务的运行环境。取消或失焦时仍允许在原通道松键。</summary>
    private IInputChannel ActiveChannel()
    {
        ct.ThrowIfCancellationRequested();
#if MACOS
        var window = runtime.Window;
        if (runtime.IsStopping || !ReferenceEquals(runtime.Input, InputHub.Backend) ||
            !window.IsAlive || window.IsMinimized || (window.RequiresForeground && !window.IsForeground))
            throw new OperationCanceledException("地图追踪已停止或原神窗口已切换", ct);
#endif
        return runtime.Input.Foreground;
    }

    /// <summary>按下或松开按键。暂停会松开按键，因此按下前读取实际状态；松开时总是发送，确保不会漏掉</summary>
    /// <param name="action">动作</param>
    /// <param name="pressed">是否按下</param>
    private void SetKey(GIActions action, bool pressed)
    {
        if (!pressed)
        {
            runtime.Input.Foreground.SimulateAction(action, KeyType.KeyUp);
        }
        else if (!ActiveChannel().IsKeyDown(action.ToActionKey().ToVK()))
        {
            ActiveChannel().SimulateAction(action, KeyType.KeyDown);
        }
    }
}
