using System;
using System.Collections.Generic;
using System.Threading;
using Fischless.GameCapture;
using OpenCvSharp;
using Vanara.PInvoke;

namespace BetterGenshinImpact.Mac.Platform;

/// <summary>
/// High-FPS macOS window capture backed by ScreenCaptureKit (SCStream).
/// Captures the PlayCover Genshin Impact window directly into BGRA OpenCvSharp Mat frames.
/// </summary>
public sealed class ScreenCaptureKitGameCapture : IGameCapture
{
    // 桌面独立任务与共享模板都使用 1080p 坐标系。
    internal bool NormalizeContent { get; init; }
    private nint _nativeHandle;
    private uint _windowId;
    private volatile bool _isCapturing;
    private bool _disposed;

    public bool IsCapturing => _isCapturing;

    public void Start(nint hWnd, Dictionary<string, object>? settings = null)
    {
        Stop();
        _windowId = (uint)hWnd;
        if (_windowId == 0)
        {
            throw new ArgumentException("无效的 macOS 窗口 ID (CGWindowID = 0)");
        }

        int targetFps = 30;
        if (settings != null && settings.TryGetValue("fps", out var fpsObj) && fpsObj is int fps && fps > 0)
        {
            targetFps = fps;
        }

        _nativeHandle = MacNative.bgi_mac_capture_create(_windowId, targetFps, cropTitleBar: 1);
        if (_nativeHandle == 0)
        {
            throw new InvalidOperationException("无法创建 macOS ScreenCaptureKit 截图会话");
        }

        if (MacNative.bgi_mac_capture_start(_nativeHandle) == 0)
        {
            MacNative.bgi_mac_capture_destroy(_nativeHandle);
            _nativeHandle = 0;
            throw new InvalidOperationException(
                "启动 ScreenCaptureKit 截图失败。请在「系统设置 → 隐私与安全性 → 录屏与系统录音」中授予本应用权限。");
        }

        _isCapturing = true;

        // Wait briefly (up to 1.5s) for the first frame to arrive from SCStream
        for (int i = 0; i < 30; i++)
        {
            if (MacNative.bgi_mac_capture_get_frame_size(_nativeHandle, out int w, out int h) != 0 && w > 0 && h > 0)
            {
                break;
            }
            Thread.Sleep(50);
        }
    }

    public GameCaptureFrame? Capture()
    {
        if (!_isCapturing || _nativeHandle == 0)
        {
            return null;
        }

        if (MacNative.bgi_mac_capture_get_frame_size(_nativeHandle, out int w, out int h) == 0 || w <= 0 || h <= 0)
        {
            return null;
        }

        var mat = new Mat(h, w, MatType.CV_8UC4);
        int maxBytes = w * h * 4;
        int ret = MacNative.bgi_mac_capture_get_frame(_nativeHandle, mat.Data, maxBytes, out int actualW, out int actualH, out _);
        if (ret == -1 && actualW > 0 && actualH > 0)
        {
            mat.Dispose();
            mat = new Mat(actualH, actualW, MatType.CV_8UC4);
            ret = MacNative.bgi_mac_capture_get_frame(_nativeHandle, mat.Data, actualW * actualH * 4, out actualW, out actualH, out _);
        }

        if (ret <= 0)
        {
            mat.Dispose();
            return null;
        }

        // Convert BGRA (CV_8UC4) -> BGR (CV_8UC3) to match Windows BitBlt/WGC capture output
        // required by BetterGI's OpenCV template matching & OCR pipeline!
        var bgr = new Mat();
        Cv2.CvtColor(mat, bgr, ColorConversionCodes.BGRA2BGR);
        mat.Dispose();

        RECT? captureRect = null;
        if (MacNative.bgi_mac_get_window_info(_windowId, out var info) != 0)
        {
            if (NormalizeContent)
            {
                if (!MacGameWindow.StandardContent(info) ||
                    Math.Abs(info.Width * info.BackingScale - actualW) > 1 ||
                    Math.Abs((info.Height - info.ContentOffsetY) * info.BackingScale - actualH) > 1)
                {
                    bgr.Dispose();
                    throw new InvalidOperationException("窗口已变化，请重新连接原神");
                }
                if (actualW != 1920 || actualH != 1080)
                {
                    using var original = bgr;
                    bgr = original.Resize(new Size(1920, 1080), 0, 0,
                        actualW > 1920 ? InterpolationFlags.Area : InterpolationFlags.Cubic);
                }
                return new GameCaptureFrame(bgr, new RECT(0, 0, 1920, 1080));
            }
            double scale = info.BackingScale > 0 ? info.BackingScale : 1.0;
            int left = (int)Math.Round(info.X * scale);
            int top = (int)Math.Round((info.Y + info.ContentOffsetY) * scale);
            captureRect = new RECT(left, top, left + actualW, top + actualH);
        }

        return new GameCaptureFrame(bgr, captureRect);
    }

    public void Stop()
    {
        _isCapturing = false;
        if (_nativeHandle != 0)
        {
            MacNative.bgi_mac_capture_stop(_nativeHandle);
            MacNative.bgi_mac_capture_destroy(_nativeHandle);
            _nativeHandle = 0;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
    }
}
