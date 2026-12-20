using System;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.Mac.Services;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using Vanara.PInvoke;

namespace BetterGenshinImpact.GameTask.AutoMusicGame;

public partial class AutoMusicGameConfig
{
    /// <summary>仅用于本次运行，默认使用免费「轻漾涟漪」的垂直六键样式。</summary>
    internal bool UseClassicColors { get; set; }
    /// <summary>每个难度演奏的曲目上限，0 表示整张专辑。</summary>
    internal int TrackLimit { get; set; }
}

/// <summary>在真实演奏界面识别六条竖直音轨，结算或失焦时释放所有按键。</summary>
internal static class PlayCoverMusic
{
    private static readonly User32.VK[] Keys = [User32.VK.VK_A, User32.VK.VK_S, User32.VK.VK_D,
        User32.VK.VK_J, User32.VK.VK_K, User32.VK.VK_L];
    private static readonly int[] Centers = [418, 635, 851, 1069, 1285, 1501];
    private static readonly int[] ClassicCenters = [417, 628, 844, 1061, 1277, 1493];
    private static readonly int[] Samples = [-24, -16, 16, 24];

    /// <summary>色块中心有星形高光，在两侧各取两个点，排除轨道、发光动画和暗色背景。</summary>
    internal static int Note(Mat image, int center)
    {
        int gold = 0, purple = 0, sustained = 0;
        foreach (int offset in Samples)
        {
            var color = image.At<Vec3b>(903, center + offset);
            int b = color.Item0, g = color.Item1, r = color.Item2;
            var light = image.At<Vec3b>(913, center + offset);
            // 短音在判定线采样，避免上方的金色回响动画重复触发。长音保留提前量。
            if (light.Item2 > 211 && light.Item1 is >= 156 and <= 222 && light.Item0 < 142 &&
                light.Item2 - light.Item0 > 90) gold++;
            if (light.Item0 > 229 && light.Item1 is >= 146 and <= 195 && light.Item2 is >= 180 and <= 221)
                sustained++;
            if (b > 215 && g is >= 102 and <= 158 && r is >= 124 and <= 176 && r > g && b - r > 70) purple++;
        }
        return purple >= 3 ? 2 : gold >= 3 ? 1 : sustained >= 2 ? 3 : 0;
    }

    /// <summary>紫色头部按下，浅紫色判定环消失时松开，避免把持续发光或连线识别为新音符。</summary>
    internal sealed class Lane
    {
        private int _last;
        private long _edge, _lastLight;
        internal bool Held { get; private set; }

        /// <summary>金色短按后自动松开，长音丢失尾部也不会无限按住。</summary>
        internal bool Update(int note, long now, bool classic)
        {
            bool before = Held;
            if (classic)
            {
                if (note != 0 && !Held) { Held = true; _edge = now; }
                if (note == 0 && now - _edge >= 80) Held = false;
                return before != Held;
            }
            if (Held)
            {
                if (!_short && note == 3) _lastLight = now;
                if (_short) Held = now - _edge < 76;
                else if (_lastLight > _edge) Held = now - _lastLight < 38;
                else Held = now - _edge < 680;
                if (!Held) _edge = now;
            }
            else if (note is 1 or 2 && note != _last && now - _edge > 35)
            {
                Held = true;
                _edge = now;
                _short = note == 1;
            }
            _last = note;
            return before != Held;
        }
        private bool _short;
    }

    /// <summary>等待演奏暂停图标，读取结算提示，不在菜单、首次校准弹窗或大世界发按键。</summary>
    internal static async Task<SoloTaskResult<NoData>> Play(GameRuntime runtime, bool classic, CancellationToken ct)
    {
        var logger = App.GetLogger<AutoMusicGameTask>();
        var lanes = new Lane[6];
        for (int i = 0; i < lanes.Length; i++) lanes[i] = new Lane();
        long start = Environment.TickCount64, lastSeen = start, nextCheck = 0;
        bool playing = false, started = false;
        int down = 0, holds = 0;
        try
        {
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                using var frame = runtime.CaptureToRectArea();
                long now = Environment.TickCount64;
                if (now >= nextCheck)
                {
                    if (!runtime.IsOperable()) return SoloTaskResult.Failed(SoloTaskReasons.PageNotReached, "原神失去焦点，已停止演奏。");
                    using var pause = frame.Find(RecognitionAssets.Get("AutoMusicGame", "BtnPause", frame));
                    playing = pause.IsExist();
                    if (playing)
                    {
                        lastSeen = now;
                        if (!started) logger.LogInformation("已确认六键演奏画面");
                        started = true;
                    }
                    else
                    {
                        InputHub.ReleaseAll();
                        for (int i = 0; i < lanes.Length; i++) lanes[i] = new Lane();
                        if (started)
                        {
                            using var list = frame.Find(RecognitionAssets.Get("AutoMusicGame", "BtnList", frame));
                            if (list.IsExist() || (now - lastSeen > 900 && AtResult(frame.SrcMat)))
                            {
                                string result = MacSoloScene.Read(frame.SrcMat, new Rect(1000, 368, 583, 256));
                                string summary = $"已到演奏结算，按键 {down} 次，长音 {holds} 次。";
                                logger.LogInformation("{Result} {Summary}", summary, result);
                                if (down == 0) return SoloTaskResult.Failed(SoloTaskReasons.PageNotReached, "未命中音符，请核对样式与键位。");
                                return SoloTaskResult.Unverified(summary + result);
                            }
                        }
                        if (now - lastSeen >= 12000)
                            return SoloTaskResult.Failed(SoloTaskReasons.PageNotReached, started
                                ? "未找到演奏或结算画面，已释放按键。" : "请在垂直六键演奏开始时启动，或在主题专辑页使用专辑模式。");
                    }
                    nextCheck = now + (playing ? 300 : 165);
                }
                if (playing)
                {
                    var image = frame.SrcMat;
                    if (image.Width != 1920 || image.Height != 1080) throw new InvalidOperationException("音轨画面尺寸已变化。");
                    for (int i = 0; i < lanes.Length; i++)
                    {
                        int note = classic ? (image.At<Vec3b>(921, ClassicCenters[i]).Item0 < 220 ? 1 : 0) : Note(image, Centers[i]);
                        if (!lanes[i].Update(note, now, classic)) continue;
                        logger.LogTrace("音符 {Time} {Column} {Type} {Down}", now - start, i, note, lanes[i].Held);
                        if (lanes[i].Held)
                        {
                            InputHub.Foreground.Keyboard.KeyDown(Keys[i]);
                            down++;
                            if (note == 2) holds++;
                        }
                        else InputHub.Foreground.Keyboard.KeyUp(Keys[i]);
                    }
                }
                await Task.Delay(playing ? 6 : 85, ct);
            }
        }
        finally
        {
            InputHub.ReleaseAll();
        }
    }
    /// <summary>仅接受实际主题专辑的单曲标题，排除首页、通用歌单与编辑页。</summary>
    internal static string CurrentTrack(GameRuntime runtime)
    {
        using var area = runtime.CaptureToRectArea();
        string title = MacSoloScene.Read(area.SrcMat, new Rect(360, 284, 658, 86));
        if (title.Length == 0 || !MacSoloScene.Read(area.SrcMat, new Rect(1540, 972, 371, 100)).Contains("前往演奏"))
            throw new InvalidOperationException("未识别到专辑曲目与前往演奏按钮。");
        return title;
    }

    /// <summary>仅点单人演奏并确认难度页。首次校准提示仅选择继续，不修改延迟设置。</summary>
    internal static async Task StartSong(GameRuntime runtime, int x, int y, CancellationToken ct)
    {
        runtime.GameRegion1080PPosClick(1700, 1018);
        await runtime.Delay(1050, ct);
        using var difficulty = runtime.CaptureToRectArea();
        if (!MacSoloScene.Read(difficulty.SrcMat, new Rect(975, 973, 356, 103)).Contains("开始演奏"))
            throw new InvalidOperationException("未确认单人演奏入口，未继续。");
        runtime.GameRegion1080PPosClick(x, y);
        await runtime.Delay(420, ct);
        runtime.GameRegion1080PPosClick(1140, 1016);
        await runtime.Delay(1100, ct);
        using var modal = runtime.CaptureToRectArea();
        var text = MacSoloScene.Read(modal.SrcMat, new Rect(508, 433, 902, 398));
        if (text.Contains("首次开启") && text.Contains("前往演奏") && text.Contains("校准"))
        {
            runtime.GameRegion1080PPosClick(749, 753);
            await runtime.Delay(650, ct);
        }
    }

    /// <summary>单独核对选择乐曲，避免把再次演奏当成返回。</summary>
    internal static bool AtResult(Mat frame) =>
        MacSoloScene.Read(frame, new Rect(1180, 970, 404, 109)).Contains("选择乐曲") &&
        MacSoloScene.Read(frame, new Rect(985, 347, 417, 300)).Contains("演奏完成率");

    /// <summary>确认结算后回到主题专辑，超时不启动下一首。</summary>
    internal static async Task BackToAlbum(GameRuntime runtime, CancellationToken ct)
    {
        using var result = runtime.CaptureToRectArea();
        if (!AtResult(result.SrcMat)) throw new InvalidOperationException("结算页面已变化，未切换曲目。");
        runtime.GameRegion1080PPosClick(1400, 1017);
        await runtime.Delay(1800, ct);
        CurrentTrack(runtime);
    }
}
