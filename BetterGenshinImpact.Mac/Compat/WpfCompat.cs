using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using BetterGenshinImpact.Core.Mask;
using Microsoft.Extensions.Logging;

namespace System.Windows
{
    public struct Point : IEquatable<Point>
    {
        public double X { get; set; }
        public double Y { get; set; }
        public Point(double x, double y) { X = x; Y = y; }
        public readonly bool Equals(Point other) => X.Equals(other.X) && Y.Equals(other.Y);
        public override readonly bool Equals(object? obj) => obj is Point p && Equals(p);
        public override readonly int GetHashCode() => HashCode.Combine(X, Y);
        public static bool operator ==(Point a, Point b) => a.Equals(b);
        public static bool operator !=(Point a, Point b) => !a.Equals(b);
    }

    public struct Size : IEquatable<Size>
    {
        public double Width { get; set; }
        public double Height { get; set; }
        public Size(double w, double h) { Width = w; Height = h; }
        public readonly bool Equals(Size other) => Width.Equals(other.Width) && Height.Equals(other.Height);
        public override readonly bool Equals(object? obj) => obj is Size s && Equals(s);
        public override readonly int GetHashCode() => HashCode.Combine(Width, Height);
        public static bool operator ==(Size a, Size b) => a.Equals(b);
        public static bool operator !=(Size a, Size b) => !a.Equals(b);
    }

    public struct Rect : IEquatable<Rect>
    {
        public double X { get; set; }
        public double Y { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }
        public readonly double Left => X;
        public readonly double Top => Y;
        public readonly double Right => X + Width;
        public readonly double Bottom => Y + Height;
        public readonly bool IsEmpty => Width <= 0 || Height <= 0;
        /// <summary>技能冷却布局使用的左上角。</summary>
        public readonly Point TopLeft => new(X, Y);
        /// <summary>与 WPF 的原地矩形并集一致。</summary>
        public void Union(Rect other)
        {
            if (other.IsEmpty) return;
            if (IsEmpty) { this = other; return; }
            double x = Math.Min(X, other.X), y = Math.Min(Y, other.Y);
            this = new Rect(x, y, Math.Max(Right, other.Right) - x, Math.Max(Bottom, other.Bottom) - y);
        }
        public static Rect Empty => new(0, 0, 0, 0);

        public Rect(double x, double y, double width, double height)
        {
            X = x; Y = y; Width = width; Height = height;
        }

        public Rect(Point p1, Point p2)
        {
            X = Math.Min(p1.X, p2.X);
            Y = Math.Min(p1.Y, p2.Y);
            Width = Math.Abs(p2.X - p1.X);
            Height = Math.Abs(p2.Y - p1.Y);
        }

        public readonly bool Contains(Point p) => p.X >= X && p.X <= Right && p.Y >= Y && p.Y <= Bottom;
        public readonly bool Equals(Rect other) => X.Equals(other.X) && Y.Equals(other.Y) && Width.Equals(other.Width) && Height.Equals(other.Height);
        public override readonly bool Equals(object? obj) => obj is Rect r && Equals(r);
        public override readonly int GetHashCode() => HashCode.Combine(X, Y, Width, Height);
        public static bool operator ==(Rect a, Rect b) => a.Equals(b);
        public static bool operator !=(Rect a, Rect b) => !a.Equals(b);
    }

    public enum Visibility
    {
        Visible = 0,
        Hidden = 1,
        Collapsed = 2,
    }

    public enum MessageBoxResult
    {
        None = 0,
        OK = 1,
        Cancel = 2,
        Yes = 6,
        No = 7,
    }

    public enum WindowState
    {
        Normal = 0,
        Minimized = 1,
        Maximized = 2,
    }

    public static class Clipboard
    {
        public static string GetText() => string.Empty;
        public static void SetText(string text) { }
        public static void Clear() { }
        public static void SetDataObject(object data, bool copy = false) { }
    }
}

namespace System.Windows.Media
{
    public enum Stretch
    {
        None = 0,
        Fill = 1,
        Uniform = 2,
        UniformToFill = 3,
    }

    public struct Color : IEquatable<Color>
    {
        public byte A { get; set; }
        public byte R { get; set; }
        public byte G { get; set; }
        public byte B { get; set; }

        public static Color FromArgb(byte a, byte r, byte g, byte b) => new() { A = a, R = r, G = g, B = b };
        public static Color FromRgb(byte r, byte g, byte b) => new() { A = 255, R = r, G = g, B = b };
        public readonly bool Equals(Color other) => A == other.A && R == other.R && G == other.G && B == other.B;
        public override readonly bool Equals(object? obj) => obj is Color c && Equals(c);
        public override readonly int GetHashCode() => HashCode.Combine(A, R, G, B);
        public static bool operator ==(Color a, Color b) => a.Equals(b);
        public static bool operator !=(Color a, Color b) => !a.Equals(b);
    }

    public static class Colors
    {
        public static Color Transparent => Color.FromArgb(0, 0, 0, 0);
        public static Color White => Color.FromRgb(255, 255, 255);
        public static Color Black => Color.FromRgb(0, 0, 0);
        public static Color Red => Color.FromRgb(255, 0, 0);
        public static Color Green => Color.FromRgb(0, 128, 0);
        public static Color Blue => Color.FromRgb(0, 0, 255);
        public static Color Yellow => Color.FromRgb(255, 255, 0);
        public static Color Orange => Color.FromRgb(255, 165, 0);
        public static Color Cyan => Color.FromRgb(0, 255, 255);
    }

    public class Brush { }
    public sealed class SolidColorBrush : Brush
    {
        public Color Color { get; set; }
        public SolidColorBrush() { }
        public SolidColorBrush(Color color) => Color = color;
    }

    public static class Brushes
    {
        public static SolidColorBrush Transparent { get; } = new(Colors.Transparent);
        public static SolidColorBrush White { get; } = new(Colors.White);
        public static SolidColorBrush Black { get; } = new(Colors.Black);
        public static SolidColorBrush Red { get; } = new(Colors.Red);
        public static SolidColorBrush Green { get; } = new(Colors.Green);
        public static SolidColorBrush Blue { get; } = new(Colors.Blue);
        public static SolidColorBrush Yellow { get; } = new(Colors.Yellow);
        public static SolidColorBrush Orange { get; } = new(Colors.Orange);
    }
}

namespace Wpf.Ui.Controls
{
    public enum WindowBackdropType
    {
        None = 0,
        Auto = 1,
        Mica = 2,
        Acrylic = 3,
        Tabbed = 4,
    }

    public enum SymbolRegular
    {
        None = 0,
    }

    public class TextBox { }
}

namespace Wpf.Ui.Violeta.Controls
{
    public static class Toast
    {
        public static event Action<string, string>? ToastRaised;

        public static void Information(string message, string? title = null) => Raise("Info", message, title);
        public static void Success(string message, string? title = null) => Raise("Success", message, title);
        public static void Warning(string message, string? title = null) => Raise("Warning", message, title);
        public static void Error(string message, string? title = null) => Raise("Error", message, title);

        private static void Raise(string level, string message, string? title)
        {
            var text = string.IsNullOrEmpty(title) ? message : $"{title}: {message}";
            ToastRaised?.Invoke(level, text);
        }
    }
}

namespace BetterGenshinImpact.View.Windows
{
    public static class ThemedMessageBox
    {
        public static event Action<string, string, string>? MessageRaised;

        public static Task<System.Windows.MessageBoxResult> ErrorAsync(string message, string title = "错误")
        {
            MessageRaised?.Invoke("Error", title, message);
            return Task.FromResult(System.Windows.MessageBoxResult.OK);
        }

        public static Task<System.Windows.MessageBoxResult> WarningAsync(string message, string title = "警告")
        {
            MessageRaised?.Invoke("Warning", title, message);
            return Task.FromResult(System.Windows.MessageBoxResult.OK);
        }

        public static Task<System.Windows.MessageBoxResult> InformationAsync(string message, string title = "提示")
        {
            MessageRaised?.Invoke("Info", title, message);
            return Task.FromResult(System.Windows.MessageBoxResult.OK);
        }

        public static Task<System.Windows.MessageBoxResult> QuestionAsync(string message, string title = "确认")
        {
            MessageRaised?.Invoke("Question", title, message);
            return Task.FromResult(System.Windows.MessageBoxResult.Yes);
        }

        public static System.Windows.MessageBoxResult Error(string message, string title = "错误")
        {
            MessageRaised?.Invoke("Error", title, message);
            return System.Windows.MessageBoxResult.OK;
        }

        public static System.Windows.MessageBoxResult Information(string message, string title = "提示")
        {
            MessageRaised?.Invoke("Info", title, message);
            return System.Windows.MessageBoxResult.OK;
        }

        public static System.Windows.MessageBoxResult Warning(string message, string title = "警告")
        {
            MessageRaised?.Invoke("Warning", title, message);
            return System.Windows.MessageBoxResult.OK;
        }
    }
}

namespace BetterGenshinImpact.Helpers
{
    public static class UIDispatcherHelper
    {
        public static void Invoke(Action action)
        {
            if (Dispatcher.UIThread.CheckAccess())
            {
                action();
            }
            else
            {
                Dispatcher.UIThread.Invoke(action);
            }
        }

        public static T Invoke<T>(Func<T> func)
        {
            if (Dispatcher.UIThread.CheckAccess())
            {
                return func();
            }
            return Dispatcher.UIThread.Invoke(func);
        }

        public static Task InvokeAsync(Action action) => Dispatcher.UIThread.InvokeAsync(action).GetTask();

        public static Task<T> InvokeAsync<T>(Func<T> func) => Dispatcher.UIThread.InvokeAsync(func).GetTask();

        public static void BeginInvoke(Action action) => Dispatcher.UIThread.Post(action);
    }

    public static class PrimaryScreen
    {
        public static System.Drawing.Size WorkingArea
        {
            get
            {
                BetterGenshinImpact.Mac.Platform.MacNative.bgi_mac_get_main_screen_info(
                    out double w, out double h, out double scale);
                if (scale <= 0) scale = 1.0;
                return new System.Drawing.Size((int)Math.Round(w * scale), (int)Math.Round(h * scale));
            }
        }

        public static double ScaleX
        {
            get
            {
                BetterGenshinImpact.Mac.Platform.MacNative.bgi_mac_get_main_screen_info(
                    out _, out _, out double scale);
                return scale > 0 ? scale : 1.0;
            }
        }

        public static double ScaleY => ScaleX;
    }
}

namespace BetterGenshinImpact.Core.Mask
{
    public sealed class NoOpMaskWindowDrawingBoard : IMaskWindowDrawingBoard
    {
        public void Set(MaskWindowDrawingGroup group, IReadOnlyList<MaskWindowDrawingShape>? shapes) { }
        public void Clear(MaskWindowDrawingGroup group) { }
        public void ClearAll() { }
    }

    public sealed class NoOpMaskWindowMapState : IMaskWindowMapState
    {
        public void Update(bool? isInBigMap = null, System.Windows.Rect? bigMapViewport = null, System.Windows.Rect? miniMapViewport = null) { }
        public void Reset() { }
    }

    public sealed class NoOpMaskWindowHost : IMaskWindowHost
    {
        public MaskWindowState State => new(false, default);
        public event EventHandler<MaskWindowState>? StateChanged;
        public void Attach(nint gameHandle) { }
        public void Detach() { }
        public void Close() { }
        public void ReportGameWindow(GameWindowState state) { }
    }
}
