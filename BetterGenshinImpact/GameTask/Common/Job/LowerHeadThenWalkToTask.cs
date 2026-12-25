using BetterGenshinImpact.Core.Input;
using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.Core.Recognition.OCR;
using BetterGenshinImpact.Core.Simulator.Extensions;
using BetterGenshinImpact.GameTask.AutoPick.Assets;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Helpers;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using Vanara.PInvoke;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask.Common.Job;

/// <summary>
/// 低头找指定图标
/// </summary>
public class LowerHeadThenWalkToTask
{
    /// <summary>
    /// 本次运行使用的运行环境
    /// </summary>
    private readonly GameRuntime _runtime;

    private Rect CaptureRect => _runtime.SystemInfo.ScaleMax1080PCaptureRect;

    private double AssetScale => _runtime.SystemInfo.AssetScale;

    private readonly RecognitionObject _trackPoint;

    private int _timeoutMilliseconds;


    /// <summary>
    /// 创建低头找指定图标任务
    /// </summary>
    /// <param name="runtime">本次运行使用的运行环境</param>
    /// <param name="targetMatName">目标图标素材名</param>
    /// <param name="timeoutMilliseconds">追踪超时时间（毫秒）</param>
    public LowerHeadThenWalkToTask(GameRuntime runtime, string targetMatName, int timeoutMilliseconds = 30000)
    {
        _runtime = runtime;
        _timeoutMilliseconds = timeoutMilliseconds;
        _trackPoint = new RecognitionObject
        {
            Name = "TrackPoint",
            RecognitionType = RecognitionTypes.TemplateMatch,
            TemplateImageMat = GameTaskManager.LoadAssetImage(@"Common\Element", targetMatName, runtime.SystemInfo),
            RegionOfInterest = new Rect((int)(300 * AssetScale), 0, CaptureRect.Width - (int)(600 * AssetScale), CaptureRect.Height),
            Threshold = 0.6,
            DrawOnWindow = true
        }.InitTemplate();
    }

#if MACOS
    /// <summary>幽境战后固定俯视，按宝箱相对方向短移。PlayCover 转动镜头有延迟，不依赖准星恰好越过目标。</summary>
    internal async Task<bool> ApproachRewardAsync(CancellationToken ct)
    {
        var timer = Stopwatch.StartNew();
        var lost = 0;
        for (int i = 0; i < 48 && timer.ElapsedMilliseconds < _timeoutMilliseconds; ++i)
        {
            ct.ThrowIfCancellationRequested();
            if (i < 3)
                InputHub.Foreground.Mouse.MoveMouseBy(0, 800);
            await _runtime.Delay(i < 3 ? 350 : 175, ct);
            using var frame = _runtime.CaptureToRectArea();
            var prompt = Bv.FindFKeyText(frame);
            if (prompt.Contains("激活") || prompt.Contains("地脉之花")) return true;
            if (i < 2) continue;
            using var point = frame.Find(_trackPoint);
            if (point.IsEmpty())
            {
                if (++lost >= 10) break;
                if (lost == 3 || lost == 6) InputHub.Foreground.Mouse.MoveMouseBy(100, 800);
                continue;
            }
            lost = 0;
            var dx = point.X + point.Width / 2 - frame.Width / 2;
            var dy = point.Y + point.Height / 2 - frame.Height / 2;
            int ax = Math.Abs(dx), ay = Math.Abs(dy);
            if (Math.Max(ax, ay) < 32 * AssetScale) continue;
            var vertical = dy > 0 ? GIActions.MoveBackward : GIActions.MoveForward;
            var horizontal = dx > 0 ? GIActions.MoveRight : GIActions.MoveLeft;
            var forward = ay * 2 >= ax;
            var strafe = ax * 2 >= ay;
            try
            {
                if (forward) InputHub.Foreground.SimulateAction(vertical, KeyType.KeyDown);
                if (strafe) InputHub.Foreground.SimulateAction(horizontal, KeyType.KeyDown);
                await _runtime.Delay(Math.Max(ax, ay) > 235 * AssetScale ? 420 : 175, ct);
            }
            finally
            {
                if (forward) InputHub.Foreground.SimulateAction(vertical, KeyType.KeyUp);
                if (strafe) InputHub.Foreground.SimulateAction(horizontal, KeyType.KeyUp);
            }
        }
        return false;
    }
#endif

    public async Task<bool> Start(CancellationToken ct)
    {
        using var initialCapture = _runtime.CaptureToRectArea();
        if (initialCapture.Find(_trackPoint).IsEmpty())
        {
            // 第一次未识别到：低头转动一次视角后重试。
            // 被遮挡（如战斗准备交互框）的追踪点图标在视角变动后可能露出，主动低头转动比等待自动缩放更省时
            Logger.LogInformation("未找到追踪点，低头转动视角后重试");
            InputHub.Foreground.Mouse.MoveMouseBy(0, 800); // 低头（保证俯视角）
            await _runtime.Delay(500, ct);

            using var retryCapture = _runtime.CaptureToRectArea();
            if (retryCapture.Find(_trackPoint).IsEmpty())
            {
                Logger.LogInformation("未找到追踪点，停止任务");
                throw new Exception("未找到追踪点");
            }

            return await MakeTrackPointDirectlyAbove(ct);
        }

        return await MakeTrackPointDirectlyAbove(ct);
    }

    private async Task<bool> MakeTrackPointDirectlyAbove(CancellationToken ct)
    {
        try
        {
            double dpi = _runtime.SystemInfo.DpiScale;
            var startTime = DateTime.Now;
            int prevMoveX = 0;
            while (!ct.IsCancellationRequested)
            {
                using var ra = _runtime.CaptureToRectArea();
                var trackPointRa = ra.Find(_trackPoint);
                if (trackPointRa.IsExist())
                {
                    // 使追踪点位于俯视角上方
                    var centerY = trackPointRa.Y + trackPointRa.Height / 2;
                    if (centerY > CaptureRect.Height / 2)
                    {
                        InputHub.Foreground.Mouse.MoveMouseBy(-50, 0);
                        InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyUp);

                        Debug.WriteLine("使追踪点位于俯视角上方");
                        continue;
                    }

                    // 调整方向
                    var centerX = trackPointRa.X + trackPointRa.Width / 2;
                    var moveX = (int)((centerX - CaptureRect.Width / 2.0) / 8 / dpi);
                    moveX = moveX switch
                    {
                        >= 10 and < 50 => 80 + moveX,
                        > -50 and <= -10 => -80 + moveX,
                        > 0 and < 10 => 10 + moveX,
                        > -10 and < 0 => -10 + moveX,
                        _ => moveX
                    };
                    if (moveX != 0)
                    {
                        InputHub.Foreground.Mouse.MoveMouseBy(moveX, 0);
                        Debug.WriteLine("调整方向:" + moveX);
                    }

                    if (moveX == 0 || prevMoveX * moveX < 0)
                    {
                        InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyDown);
                    }
                    else
                    {
                        InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyUp);
                    }

                    // 识别F
                    var text = Bv.FindFKeyText(ra);
                    if (!string.IsNullOrEmpty(text) && text.Contains("激活"))
                    {
                        Logger.LogInformation("追踪：识别到[{Msg}]", text);
                        InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyUp);
                        return true;
                    }

                    prevMoveX = moveX;
                }
                else
                {
                    // 随机移动
                    Logger.LogInformation("未找到追踪目标");
                }

                if (DateTime.Now - startTime > TimeSpan.FromMilliseconds(_timeoutMilliseconds))
                {
                    Logger.LogInformation("追踪超时");
                    return false;
                }

                InputHub.Foreground.Mouse.MoveMouseBy(0, 800); // 保证俯视角（低头）
                await _runtime.Delay(100, ct);
            }

            return false;
        }
        finally
        {
            InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyUp);
            _runtime.MaskWindowDrawingBoard.ClearAll();
        }
    }
}
