using System.Linq;
using BetterGenshinImpact.Core.Recognition.OCR;
using OpenCvSharp;

namespace BetterGenshinImpact.Mac.Services;

/// <summary>检查 PlayCover 归一化画面中的局部提示，未确认任务场景时禁止发送操作。</summary>
internal static class MacSoloScene
{
    /// <summary>读取指定的 1080p 区域，排除非标准画面的错位交互。</summary>
    internal static string Read(Mat image, Rect roi)
    {
        if (image.Width != 1920 || image.Height != 1080) return "";
        using var section = new Mat(image, roi);
        return string.Join(" ", OcrFactory.Paddle.OcrResult(section).Regions
            .Where(t => t.Score >= .55).Select(t => t.Text.Replace(" ", "")));
    }

    /// <summary>限定在角色右侧交互栏，排除任务提示和路人对白。</summary>
    internal static bool HasFishingPrompt(Mat image) =>
        Read(image, new Rect(1165, 410, 380, 270)).Split(' ').Any(t => t is "钓鱼" or "开始钓鱼" or "Fishing");

    /// <summary>用收拢牌列最右一张的金色上沿与右沿校正额外摸牌。边框不完整时保留策略估计值。</summary>
    internal static int? FoldedCardCount(Mat image)
    {
        if (image.Width != 1920 || image.Height != 1080 || image.Channels() != 3) return null;
        using var corner = new Mat(image, new Rect(960, 936, 510, 94));
        using var mask = new Mat();
        Cv2.InRange(corner, new Scalar(154, 194, 209), Scalar.All(255), mask);
        // 一张牌宽约 170 像素，每多一张，右沿向右移动四分之一张牌宽。
        for (var count = 10; count >= 1; --count)
        {
            var right = (int)System.Math.Round((count + 1) * 42.5);
            using var top = new Mat(mask, new Rect(right - 55, 30, 43, 12));
            using var side = new Mat(mask, new Rect(right - 7, 49, 14, 40));
            using var outside = new Mat(mask, new Rect(right + 10, 30, 18, 12));
            using var above = new Mat(mask, new Rect(right - 60, 0, 70, 23));
            if (Cv2.CountNonZero(above) < 25 && Cv2.CountNonZero(top) >= 105 && Cv2.CountNonZero(side) >= 86 &&
                Cv2.CountNonZero(outside) < 28) return count;
        }
        return null;
    }

    /// <summary>手牌收起时，角色下沿与牌顶之间只剩桌面。展开时此区域由牌面覆盖。</summary>
    internal static bool HasExpandedHand(Mat grey)
    {
        if (grey.Width != 1920 || grey.Height != 1080 || grey.Channels() != 1) return false;
        using var strip = new Mat(grey, new Rect(1035, 928, 184, 30));
        Cv2.MeanStdDev(strip, out _, out Scalar deviation);
        return deviation.Val0 > 16;
    }

    /// <summary>对局起手可显示换牌提示或起始手牌标题。</summary>
    internal static bool HasOpeningHand(Mat image)
    {
        var title = Read(image, new Rect(240, 10, 1440, 370));
        return title.Contains("手牌") || title.Contains("换牌") || title.Contains("替换")
            || title.Contains("StartingHand") || title.Contains("SelectCard");
    }
}
