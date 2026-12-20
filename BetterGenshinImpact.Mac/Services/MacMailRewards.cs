using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Recognition.OCR;
using BetterGenshinImpact.Core.Simulator.Extensions;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.GameTask.SoloTask;
using OpenCvSharp;
using Vanara.PInvoke;

namespace BetterGenshinImpact.GameTask.Common.Job;

/// <summary>国服 PlayCover 邮箱。只读取工具栏和领取反馈，不记录信件内容。</summary>
internal static class MacMailRewards
{
    /// <summary>仅使用指定范围内有置信度的提示文字。</summary>
    private static string Text(Mat image, Rect roi)
    {
        using var region = new Mat(image, roi);
        return string.Concat(OcrFactory.Paddle.OcrResult(region).Regions.Where(r => r.Score > .50)
            .Select(r => r.Text.Replace(" ", "")));
    }

    /// <summary>信封只匹配主体，未读标记消失时仍可检查附件。</summary>
    private static bool Locate(Mat image, Rect bounds, Mat template, double threshold, out Point center)
    {
        using var roi = new Mat(image, bounds);
        using var match = roi.MatchTemplate(template, TemplateMatchModes.CCoeffNormed);
        match.MinMaxLoc(out _, out double score, out _, out Point pt);
        center = new Point(bounds.X + pt.X + template.Width / 2, bounds.Y + pt.Y + template.Height / 2);
        return score >= threshold;
    }

    /// <summary>匹配邮箱标题和顶部操作，避免把其他页面中的领取当成邮件。</summary>
    private static bool Inbox(Mat frame)
    {
        var title = Text(frame, new Rect(0, 0, 1920, 103));
        return (title.Contains("邮箱") || title.Contains("邮件数")) && title.Contains("邮件珍藏盒");
    }

    /// <summary>区分已领完和本次领取，两者都要求有游戏反馈。未收到回执时不重试。</summary>
    internal static async Task<SoloTaskResult<NoData>> ClaimAsync(GameRuntime runtime, ReturnMainUiTask back, CancellationToken ct)
    {
        if (runtime.SystemInfo.GameScreenSize.Width != 1920 || runtime.SystemInfo.GameScreenSize.Height != 1080)
            return SoloTaskResult.Unverified("未取得标准化游戏画面，未点击邮件。");
        try
        {
            await runtime.Delay(200, ct);
            InputHub.Background.SimulateAction(GIActions.OpenPaimonMenu);
            await runtime.Delay(1550, ct);
            using var menu = runtime.CaptureToRectArea();
            using var icon = GameTaskManager.LoadAssetImage("Common/Element", "esc_mail_reward.png", 1920, 1080);
            using var envelope = new Mat(icon, new Rect(8, 27, 52, 41));
            if (!Locate(menu.SrcMat, new Rect(0, 536, 96, 150), envelope, .88, out var at))
                return SoloTaskResult.Unverified("未识别到派蒙菜单中的信封，未领取。");
            runtime.GameRegion1080PPosClick(at.X, at.Y);
            await runtime.Delay(1600, ct);
            using var mail = runtime.CaptureToRectArea();
            using var collect = GameTaskManager.LoadAssetImage("Common/Element", "collect.png", 1920, 1080);
            if (!Inbox(mail.SrcMat) ||
                !Locate(mail.SrcMat, new Rect(78, 950, 116, 92), collect, .85, out _) ||
                !Text(mail.SrcMat, new Rect(0, 946, 370, 96)).Contains("全部领取"))
                return SoloTaskResult.Unverified("未同时确认邮箱与全部领取按钮，未提交。");
            runtime.GameRegion1080PPosClick(252, 994);
            await runtime.Delay(240, ct);
            for (int i = 0; i < 9; i++)
            {
                using var feedback = runtime.CaptureToRectArea();
                var image = feedback.SrcMat;
                if (Text(image, new Rect(460, 450, 1000, 180)).Contains("邮箱内附件已全部领取完毕"))
                    return SoloTaskResult.Success("邮件附件此前已全部领取。");
                if (Text(image, new Rect(640, 100, 640, 340)).Contains("获得") &&
                    Text(image, new Rect(640, 666, 640, 374)).Contains("空白区域"))
                {
                    InputHub.Background.Keyboard.KeyPress(User32.VK.VK_ESCAPE);
                    await runtime.Delay(1100, ct);
                    using var after = runtime.CaptureToRectArea();
                    if (Inbox(after.SrcMat)) return SoloTaskResult.Success("已领取邮件附件，已核对奖励弹窗。");
                    break;
                }
                await runtime.Delay(185, ct);
            }
            return SoloTaskResult.Unverified("已提交全部领取，未核实邮件回执，未重复提交。");
        }
        finally
        {
            if (!ct.IsCancellationRequested) await back.Start(ct);
        }
    }
}
