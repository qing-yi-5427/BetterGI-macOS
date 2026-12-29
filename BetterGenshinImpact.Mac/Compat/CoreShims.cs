using BetterGenshinImpact.Core.Config;
using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Mac.Platform;
using OpenCvSharp;

namespace BetterGenshinImpact.Core.Input.Backends.Win32
{
    public sealed class Win32InputBackend : IInputBackend
    {
        private readonly MacInputBackend _inner;
        public Win32InputBackend(nint hWnd = 0) => _inner = new MacInputBackend(hWnd);
        public InputBackendKind Kind => _inner.Kind;
        public IInputChannel Foreground => _inner.Foreground;
        public IInputChannel Background => _inner.Background;
        public void ReleaseAll() => _inner.ReleaseAll();
        public void Dispose() => _inner.Dispose();
    }
}

namespace BetterGenshinImpact.Core.Recognition.ONNX
{
    public interface IInferenceDeviceDiscovery
    {
        IReadOnlyList<InferenceDeviceInfo> GetDevices(InferenceDeviceType engine, string runtimeDirectory);
    }

    public sealed class InferenceDeviceDiscovery : IInferenceDeviceDiscovery
    {
        public IReadOnlyList<InferenceDeviceInfo> GetDevices(InferenceDeviceType engine, string runtimeDirectory) => engine switch
        {
            InferenceDeviceType.Cpu => [ResolvedInferenceRuntime.CpuDevice],
            _ => [],
        };
    }
}

namespace BetterGenshinImpact.Service
{
    public sealed class OverlayMetricsService
    {
        public static OverlayMetricsService Instance { get; } = new();
        public bool IsEnabled => false;
        public void RecordCaptureFrame(double elapsedMs = 0) { }
        public void RecordTriggerTick(string name, double elapsedMs) { }
        public void RecordSkippedTick(string? reason = null) { }
        public void RecordDispatcherTick(object? a = null, object? b = null, object? c = null) { }
        public void UpdateFps(double fps) { }
        public void SetGameWindow(object? window) { }
        public void Reset() { }
    }

    public sealed class PictureInPictureService
    {
        public static PictureInPictureService Instance { get; } = new();
        public static bool IsManuallyClosed => true;
        public static void Show() { }
        public static void Hide(bool resetManual = false) { }
        public static void Pause() { }
        public static void Resume() { }
        public static void Update(object? frame = null) { }
    }

    public sealed class WindowsNotificationSuppressionService
    {
        public static WindowsNotificationSuppressionService Instance { get; } = new();
        public IDisposable Suppress() => new NoOpDisposable();
        public IDisposable? TrySuppressForSoloTask(string? taskName = null) => new NoOpDisposable();
        private sealed class NoOpDisposable : IDisposable { public void Dispose() { } }
    }
}

namespace BetterGenshinImpact.Service.Instance
{
    public enum BetterGiInstanceType { Primary, ChildSession, WebView }

    public sealed class InstanceContext
    {
        public BetterGiInstanceType InstanceType { get; set; } = BetterGiInstanceType.Primary;
        public string InstanceKey { get; set; } = "primary";
        public bool IsPrimary => InstanceType == BetterGiInstanceType.Primary;
        public bool IsRoot => IsPrimary;
    }

    public sealed class InstanceBootstrap
    {
        public static InstanceBootstrap Current { get; } = new();
        public InstanceContext Context { get; } = new();
    }
}

namespace BetterGenshinImpact.GameTask.Runtime.WebPage
{
    public sealed class WebPageRuntimeProvider : IGameRuntimeProvider
    {
        public GameRuntimeKind Kind => GameRuntimeKind.WebPage;
        public Func<Task>? StopCaptureBeforeCloseAsync { get; set; }
        public Task<GameRuntime?> AcquireAsync(CancellationToken ct) => Task.FromResult<GameRuntime?>(null);
        public void CloseGame(GameRuntime? current) { }
    }
}

namespace BetterGenshinImpact.GameTask.SkillCd
{
    public static class SkillCdOverlayRenderer
    {
        public static void Render(object? a = null, object? b = null) { }
        public static void Update(object? a = null, object? b = null, object? c = null, object? d = null) { }
        public static void Clear() { }
    }
}

namespace BetterGenshinImpact.Core.Script
{
    public sealed class ScriptRepoUpdater
    {
        public static ScriptRepoUpdater Instance { get; } = new();
        public static string CenterRepoPath => Path.Combine(Global.Absolute("User"), "JsScript");
        public static string ScriptUpdateBackupPath => Path.Combine(Global.Absolute("User"), "Backup");
        public static string BackupPath => ScriptUpdateBackupPath;
        public static Dictionary<string, string> RepoChannels { get; } = new();
        public static bool IsUpdating => false;
        public static Task<bool> UpdateAsync(CancellationToken ct = default) => Task.FromResult(false);
        public Task<bool> AutoUpdateAsync(CancellationToken ct = default) => Task.FromResult(false);
        public Task WaitForAutoUpdateAsync(CancellationToken ct = default) => Task.CompletedTask;
    }
}

namespace BetterGenshinImpact.Core.Script.Dependence
{
    public sealed class KeyMouseHook : IDisposable
    {
        public KeyMouseHook(object? arg = null) { }
        public void Dispose() { }
    }

    public sealed class HtmlMask : IDisposable
    {
        public HtmlMask(object? arg = null) { }
        public void Dispose() { }
    }

    public static class Clipboard
    {
        public static string GetText() => string.Empty;
        public static void SetText(string text) { }
        public static void Clear() { }
        public static void SetDataObject(object data, bool copy = false) { }
    }
}

namespace BetterGenshinImpact.GameTask
{
    public static class HtmlMaskWindow
    {
        public static void CloseIfExists() { }
        public static void CloseAll() { }
        public static void Hide() { }
        public static void Close() { }
    }
}

namespace BetterGenshinImpact.View.Windows
{
    public static class HtmlMaskWindow
    {
        public static void CloseIfExists() { }
        public static void CloseAll() { }
        public static void Hide() { }
        public static void Close() { }
    }
}

namespace BetterGenshinImpact.Core.Recorder
{
    public static class KeyMouseRecorder
    {
        public static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = true,
        };
    }

    public static class KeyMouseMacroPlayer
    {
        public static Task PlayMacro(string json, CancellationToken ct = default, bool isScript = false) => Task.CompletedTask;
        public static Task PlayMacro(string json, GameRuntime runtime, CancellationToken ct = default, bool isScript = false) => Task.CompletedTask;
        public static Task PlayMacro(GameRuntime runtime, object? events, CancellationToken ct = default) => Task.CompletedTask;
        public static Task PlayMacro(object? script, CancellationToken ct = default) => Task.CompletedTask;
        public static Task PlayMacro(object? script, object? a, object? b, object? c) => Task.CompletedTask;
    }
}

namespace BetterGenshinImpact.GameTask.AutoPathing
{
    public static class PathRecorder
    {
        /// <summary>读写主仓路线，同时兼容旧版 macOS 导出的驼峰字段。</summary>
        public static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            WriteIndented = true,
            TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { AddLegacyNames } }
        };

        /// <summary>旧字段只参与反序列化，避免保存时重复写入两套名称。</summary>
        private static void AddLegacyNames(JsonTypeInfo type)
        {
            if (type.Kind != JsonTypeInfoKind.Object || type.Type.Namespace != typeof(Model.Waypoint).Namespace)
                return;
            foreach (var field in type.Properties.ToArray())
            {
                if (field.Set == null || field.AttributeProvider is not PropertyInfo property) continue;
                var name = JsonNamingPolicy.CamelCase.ConvertName(property.Name);
                if (name == field.Name || type.Properties.Any(p => p.Name == name)) continue;
                var alias = type.CreateJsonPropertyInfo(field.PropertyType, name);
                alias.Set = field.Set;
                type.Properties.Add(alias);
            }
        }

        public static bool IsRecording => false;
        public static void Start() { }
        public static void Stop() { }
    }
}

namespace BetterGenshinImpact.Model
{
    public class OneDragonTaskItem
    {
        public string Name { get; set; } = string.Empty;
        public bool IsEnabled { get; set; }
    }

    public class SettingItem
    {
        public string Name { get; set; } = string.Empty;
        public string Type { get; set; } = string.Empty;
        public string Label { get; set; } = string.Empty;
        public object? Default { get; set; }
        public List<string>? Options { get; set; }
        public System.Windows.Controls.Control ToControl(Dictionary<string, object>? map = null) => new();
    }

    public sealed class HookState { public bool IsPressed { get; set; } }

    public static class MouseHook
    {
        public static Dictionary<System.Windows.Forms.MouseButtons, HookState> AllMouseHooks { get; } = new();
        public static event EventHandler? MouseDown;
        public static event EventHandler? MouseUp;
        public static void ClearAll() { }
    }

    public static class KeyboardHook
    {
        public static Dictionary<System.Windows.Forms.Keys, HookState> AllKeyboardHooks { get; } = new();
        public static event EventHandler? KeyDown;
        public static event EventHandler? KeyUp;
        public static void ClearAll() { }
    }
}

namespace BetterGenshinImpact.GameTask.AutoSkip.Audio
{
    public sealed class ProcessLoopbackAudioCapture : IDisposable
    {
        public ProcessLoopbackAudioCapture(int pid = 0) { }
        public void Start() { }
        public void Stop() { }
        public void DiscardAvailableSamples() { }
        public int ReadAvailableSamples(List<float> buffer) => 0;
        public void Dispose() { }
    }
}

namespace BetterGenshinImpact.GameTask.AutoSkip
{
    public static class OverlayStyleHelper
    {
        public static void Apply(object? obj = null) { }
        public static void SetTheme(object? obj = null) { }
        public static void ApplyTextStyle(object? a = null, object? b = null) { }
        public static void ApplyBorderStyle(object? a = null, object? b = null) { }
        /// <summary>使用当前平台的颜色解析器处理主仓的遮罩样式。</summary>
        public static System.Windows.Media.Color ParseColorOrDefault(string? value, System.Windows.Media.Color fallback)
        {
            if (!Avalonia.Media.Color.TryParse(value, out var color)) return fallback;
            return System.Windows.Media.Color.FromArgb(color.A, color.R, color.G, color.B);
        }
        public static System.Windows.Media.Color? ParseRgbaHexColor(string? hex) => null;
    }
}

namespace BetterGenshinImpact.Core.Recognition
{
    public static class RecognitionColorExtensions
    {
        public static Scalar ToScalar(this System.Drawing.Color c) => new(c.B, c.G, c.R, c.A);
        public static Scalar ToScalar(this System.Windows.Media.Color c) => new(c.B, c.G, c.R, c.A);
    }
}

namespace BetterGenshinImpact.Helpers
{
    public static class OsVersionHelper
    {
        public static bool IsWindows10_1903_OrGreater => false;
        public static bool IsWindows11_OrGreater => false;
        public static bool IsWindows11_22523_OrGreater => false;
    }

    public static class OverlayStyleHelper
    {
        public static void Apply(object? obj = null) { }
        public static void SetTheme(object? obj = null) { }
    }

    public static class RuntimeHelper
    {
        public static bool IsElevated => true;
        public static bool IsDebuggerAttached => System.Diagnostics.Debugger.IsAttached;
        public static string GetAppVersion() => "0.67.2-mac.1";
    }

    public static class DeviceIdHelper
    {
        public static string DeviceId => Environment.MachineName;
    }

    public static class MacColorAndEnumerableExtensions
    {
        public static Scalar ToScalar(this System.Drawing.Color c) => new(c.B, c.G, c.R, c.A);
        public static Scalar ToScalar(this System.Windows.Media.Color c) => new(c.B, c.G, c.R, c.A);
        public static IEnumerable<T> WhereNotNull<T>(this IEnumerable<T?> source) where T : class
            => source.Where(x => x is not null)!;
    }
}

namespace BetterGenshinImpact.Helpers.Ui
{
    public static class WindowHelper { }
}

namespace OpenCvSharp.Extensions
{
    public static class BitmapConverter
    {
        public static System.Drawing.Bitmap? ToBitmap(this OpenCvSharp.Mat mat) => null;
    }
}

namespace BetterGenshinImpact.View.Pages.SoloTaskSettings
{
    public sealed class AutoDomainSettingsView { }
    public sealed class AutoBossSettingsView { }
    public sealed class AutoLeyLineOutcropSettingsView { }
    public sealed class AutoStygianOnslaughtSettingsView { }
    public sealed class ClaimDailyRewardsSettingsView { }
    public sealed class CraftCondensedResinSettingsView { }
    public sealed class SereniteaPotSettingsView { }
}

namespace BetterGenshinImpact.ViewModel.SoloTaskSettings
{
    public sealed class AutoDomainSettingsViewModel { }
    public sealed class AutoBossSettingsViewModel { }
    public sealed class AutoLeyLineOutcropSettingsViewModel { }
    public sealed class AutoStygianOnslaughtSettingsViewModel { }
    public sealed class ClaimDailyRewardsSettingsViewModel { }
    public sealed class CraftCondensedResinSettingsViewModel { }
    public sealed class SereniteaPotSettingsViewModel { }
}

namespace BetterGenshinImpact.ViewModel.Pages
{
    public sealed class HomePageViewModel { }
    public sealed class ScriptControlViewModel { }
    public sealed class TriggerSettingsPageViewModel { }
    public sealed class OneDragonFlowViewModel { }
    public sealed class MapPathingViewModel
    {
        public static string PathJsonPath => Path.Combine(Global.Absolute("User"), "AutoPathing");
    }
    public sealed class TaskSettingsPageViewModel
    {
        public int AutoWoodRoundNum { get; set; } = 1;
        public int AutoWoodDailyMaxCount { get; set; } = 2000;
        public bool SaveScreenshotOnKeyTick { get; set; }
        public bool GetTcgStrategy(out string strategy) { strategy = string.Empty; return false; }
        public bool GetFightStrategy(out string strategy) { strategy = string.Empty; return false; }
        public bool GetFightStrategy(string? name, out string strategy) { strategy = name ?? string.Empty; return !string.IsNullOrEmpty(strategy); }
    }
    public sealed class KeyBindingsSettingsPageViewModel
    {
        public static void Refresh() { }
        public static Vanara.PInvoke.User32.VK MappingKey(Vanara.PInvoke.User32.VK vk) => vk;
        public static BetterGenshinImpact.Core.Config.KeyId MappingKey(BetterGenshinImpact.Core.Config.KeyId keyId) => keyId;
    }
}

namespace BetterGenshinImpact.ViewModel.Windows
{
    public sealed class ESkillClassifyResult
    {
        public BetterGenshinImpact.GameTask.AutoFight.Model.SkillCdState State { get; set; }
        public string? Code { get; set; }
        public string? AvatarName { get; set; }
        public System.Windows.Rect ClassifyRect { get; set; }
        public System.Windows.Point TextPosition { get; set; }
        public string? Label { get; set; }
        public float Confidence { get; set; }
        public bool IsReady { get; set; }
    }

    public sealed class ESkillClassifyViewModel : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;
        /// <summary>技能识别与连招任务共同使用的状态，生命周期与客户端一致。</summary>
        public static ESkillClassifyViewModel Instance { get; } = new();
        private ESkillClassifyResult? _result;
        public ESkillClassifyResult? Result
        {
            get => _result;
            set
            {
                if (ReferenceEquals(value, _result)) return;
                _result = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Result)));
            }
        }
        public static void AddSample(object? a = null, object? b = null, object? c = null) { }
        public void Add(object? a = null) { }
        public void Update(object? a = null) { }
        public void Clear() => Result = null;
    }

    public sealed class AutoComboTreeViewModel
    {
        /// <summary>构建和运行共享同一个预览。主仓即使没有悬浮窗也会直接访问该实例。</summary>
        public static AutoComboTreeViewModel Instance { get; } = new();
        public string? LatestTreeAscii { get; set; }
        public string? LatestFallbackTreeAscii { get; set; }
        public void Update(object? a = null) { }
        public void SetTree(object? a = null) { }
        public void Refresh(object? a = null) { }
        /// <summary>清空上一轮的主树及兜底树，避免误用之前的预览。</summary>
        public void Clear()
        {
            LatestTreeAscii = null;
            LatestFallbackTreeAscii = null;
        }
    }
}

namespace BetterGenshinImpact.GameTask.AutoCombo
{
    public sealed class AutoComboTreeWindowService
    {
        public static AutoComboTreeWindowService Instance { get; } = new();
        public void Show(object? a = null) { }
        public void Hide() { }
        public void Refresh(object? a = null) { }
    }
}

namespace BetterGenshinImpact.Service.Notification
{
    public sealed class NotificationService
    {
        private static readonly NotificationService _inst = new();
        public static NotificationService Instance() => _inst;
        public void RefreshAllNotifiers() { }
        public void RefreshNotifiers() { }
    }
}

namespace BetterGenshinImpact.Service.Notification.Model
{
    public sealed class DomainNotificationData
    {
        public DomainNotificationData(params object?[] args) { }
        public static DomainNotificationData CreateSuccess(params object?[] args) => new(args);
        public void Send() { }
    }
}

namespace BetterGenshinImpact.Genshin.Settings
{
    public enum VK2 { None = 0, VK_NUMPAD_ENTER = 0x10D }
}

namespace Fischless.GameCapture.Graphics { }
namespace Windows.Networking.PushNotifications { }

namespace System.IO
{
    public class FileFormatException : FormatException
    {
        public FileFormatException() { }
        public FileFormatException(string message) : base(message) { }
        public FileFormatException(string message, Exception inner) : base(message, inner) { }
    }
}

namespace System.Windows.Controls
{
    public enum ScrollBarVisibility { Disabled, Auto, Hidden, Visible }

    public class Control
    {
        public object? Content { get; set; }
        public double MaxHeight { get; set; }
        public double Height { get; set; }
        public System.Windows.Thickness Margin { get; set; }
    }
    public class UserControl : Control { }
    public class RichTextBox : Control { }
    public class ScrollViewer : Control
    {
        public ScrollBarVisibility VerticalScrollBarVisibility { get; set; }
    }
    public class StackPanel : Control
    {
        public List<Control> Children { get; } = [];
    }
}

namespace System.Windows.Threading
{
    public enum DispatcherPriority
    {
        Normal = 9,
        Background = 4,
        Loaded = 6,
        Render = 7,
        Send = 10,
    }

    public sealed class DispatcherOperation
    {
        public Task Task { get; }
        public DispatcherOperation(Task task) => Task = task;
        public bool Abort() => false;
    }

    public sealed class DispatcherOperation<T>
    {
        public Task<T> Task { get; }
        public DispatcherOperation(Task<T> task) => Task = task;
        public bool Abort() => false;
    }

    public sealed class Dispatcher
    {
        public bool HasShutdownStarted => false;
        public bool HasShutdownFinished => false;
        public bool CheckAccess() => Avalonia.Threading.Dispatcher.UIThread.CheckAccess();
        public void VerifyAccess() { }
        public void Invoke(Action action) => Avalonia.Threading.Dispatcher.UIThread.Invoke(action);
        public void Invoke(Action action, DispatcherPriority priority, CancellationToken ct = default, TimeSpan timeout = default)
            => Avalonia.Threading.Dispatcher.UIThread.Invoke(action);
        public T Invoke<T>(Func<T> func) => Avalonia.Threading.Dispatcher.UIThread.Invoke(func);
        public T Invoke<T>(Func<T> func, DispatcherPriority priority, CancellationToken ct = default, TimeSpan timeout = default)
            => Avalonia.Threading.Dispatcher.UIThread.Invoke(func);
        public DispatcherOperation InvokeAsync(Action action, DispatcherPriority priority = DispatcherPriority.Normal)
            => new(Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(action).GetTask());
        public DispatcherOperation<T> InvokeAsync<T>(Func<T> func, DispatcherPriority priority = DispatcherPriority.Normal)
            => new(Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(func).GetTask());
        public void BeginInvoke(Action action) => Avalonia.Threading.Dispatcher.UIThread.Post(action);
    }

    public sealed class DispatcherTimer
    {
        public TimeSpan Interval { get; set; }
        public event EventHandler? Tick;
        public void Start() { }
        public void Stop() { }
    }
}

namespace System.Windows.Media
{
    public static class ColorConverter
    {
        public static object ConvertFromString(string hex) => Colors.White;
    }
}

namespace System.Windows.Media.Imaging
{
    public class WriteableBitmap : System.Windows.Media.BitmapSource { }
}

namespace System.Windows.Resources
{
    public class StreamResourceInfo { public System.IO.Stream? Stream { get; set; } }
}

namespace System.Windows.Interop
{
    public sealed class WindowInteropHelper
    {
        public WindowInteropHelper(object? window) { }
        public nint Handle => 0;
    }
}

namespace System.Windows
{
    public struct Thickness
    {
        public double Left, Top, Right, Bottom;
        public Thickness(double uniform) { Left = Top = Right = Bottom = uniform; }
        public Thickness(double left, double top, double right, double bottom) { Left = left; Top = top; Right = right; Bottom = bottom; }
    }

    public class FrameworkElement { }
    public class FrameworkElementFactory
    {
        public FrameworkElementFactory(Type type) { }
    }
    public class DataTemplate
    {
        public DataTemplate() { }
        public DataTemplate(object dataType) { }
        public FrameworkElementFactory? VisualTree { get; set; }
        public void Seal() { }
    }
    public class DataTemplateKey
    {
        public DataTemplateKey(object dataType) { }
    }
    public class ResourceDictionary : Hashtable { }

    public class Application
    {
        public static Application Current { get; } = new();
        public System.Windows.Threading.Dispatcher Dispatcher { get; } = new();
        public ResourceDictionary Resources { get; } = new();
    }
}
