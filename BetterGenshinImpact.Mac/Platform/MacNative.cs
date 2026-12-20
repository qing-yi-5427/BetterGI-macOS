using System;
using System.Runtime.InteropServices;
using System.Text;

namespace BetterGenshinImpact.Mac.Platform;

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
public unsafe struct BgiMacWindowInfo
{
    public uint WindowId;
    public int Pid;
    public double X;
    public double Y;
    public double Width;
    public double Height;
    public double BackingScale;
    public int ContentOffsetY;
    public int IsOnScreen;
    public fixed byte OwnerNameBytes[256];
    public fixed byte WindowTitleBytes[256];
    public fixed byte BundleIdBytes[256];

    public string OwnerName
    {
        get
        {
            fixed (byte* p = OwnerNameBytes)
                return ReadUtf8(p, 256);
        }
    }

    public string WindowTitle
    {
        get
        {
            fixed (byte* p = WindowTitleBytes)
                return ReadUtf8(p, 256);
        }
    }

    public string BundleId
    {
        get
        {
            fixed (byte* p = BundleIdBytes)
                return ReadUtf8(p, 256);
        }
    }

    private static string ReadUtf8(byte* ptr, int maxLen)
    {
        int len = 0;
        while (len < maxLen && ptr[len] != 0) len++;
        return len == 0 ? string.Empty : Encoding.UTF8.GetString(ptr, len);
    }
}

[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
public delegate void BgiMacHotkeyCallback(ushort keyCode, ulong modifiers, int isDown);

public static partial class MacNative
{
    private const string LibName = "libBgiMacNative.dylib";

    /// <summary>将本机事件投递限定到当前绑定的原神窗口。</summary>
    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void bgi_mac_bind_input_window(uint windowId);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int bgi_mac_get_main_screen_info(out double outLogicalW, out double outLogicalH, out double outScale);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int bgi_mac_has_screen_capture_permission();

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int bgi_mac_request_screen_capture_permission();

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int bgi_mac_has_accessibility_permission();

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int bgi_mac_request_accessibility_permission();

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int bgi_mac_find_genshin_window([MarshalAs(UnmanagedType.LPUTF8Str)] string? customProcessName, out BgiMacWindowInfo outInfo);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int bgi_mac_get_window_info(uint windowId, out BgiMacWindowInfo outInfo);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int bgi_mac_list_windows([Out] BgiMacWindowInfo[] outList, int maxCount);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int bgi_mac_is_window_alive(uint windowId);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int bgi_mac_is_window_foreground(uint windowId);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int bgi_mac_is_window_minimized(uint windowId);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int bgi_mac_activate_window(uint windowId);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int bgi_mac_get_frontmost_process_name(byte[] outBuf, int bufSize);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int bgi_mac_launch_app([MarshalAs(UnmanagedType.LPUTF8Str)] string appPath);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int bgi_mac_terminate_pid(int pid);

    // ScreenCaptureKit
    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint bgi_mac_capture_create(uint windowId, int targetFps, int cropTitleBar);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int bgi_mac_capture_start(nint handle);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int bgi_mac_capture_get_frame_size(nint handle, out int outWidth, out int outHeight);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int bgi_mac_capture_get_frame(nint handle, nint outBgra, int maxBytes, out int outWidth, out int outHeight, out int outStride);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern void bgi_mac_capture_stop(nint handle);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern void bgi_mac_capture_destroy(nint handle);

    // CGEvent Input
    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern void bgi_mac_key_event(ushort keyCode, int isDown, ulong flags);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern void bgi_mac_get_mouse_position(out double outX, out double outY);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern void bgi_mac_mouse_move(double screenX, double screenY);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern void bgi_mac_mouse_move_relative(int dx, int dy, int leftButtonDown, int rightButtonDown);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern void bgi_mac_mouse_button(double screenX, double screenY, int button, int isDown, int clickCount);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern void bgi_mac_mouse_scroll(int deltaY, int deltaX);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int bgi_mac_is_key_down(ushort keyCode);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int bgi_mac_is_mouse_button_down(int button);

    // Global Hotkeys
    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint bgi_mac_hotkey_tap_start(BgiMacHotkeyCallback callback);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern void bgi_mac_hotkey_tap_stop(nint handle);

    public static string GetFrontmostProcessName()
    {
        var buf = new byte[256];
        if (bgi_mac_get_frontmost_process_name(buf, buf.Length) == 0)
            return string.Empty;
        int len = Array.IndexOf(buf, (byte)0);
        if (len < 0) len = buf.Length;
        return Encoding.UTF8.GetString(buf, 0, len);
    }
}
