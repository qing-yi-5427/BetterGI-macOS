using System;
using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Threading;
using Serilog.Core;
using Serilog.Events;

namespace BetterGenshinImpact.Mac.Services;

public sealed record LogEntryItem(string Timestamp, string Level, string Message, IBrush LevelBrush);

/// <summary>
/// Thread-safe Serilog sink that streams live logs into the Avalonia UI log panel.
/// </summary>
public sealed class UiLogSink : ILogEventSink
{
    public static UiLogSink Instance { get; } = new();

    private const int MaxEntries = 600;
    private readonly ConcurrentQueue<LogEntryItem> _pending = new();
    private int _flushScheduled;
    private volatile bool _ready;

    /// <summary>等 Avalonia 建好主线程调度器再投递，避免后台初始化日志抢先创建调度器。</summary>
    public void StartOnUiThread()
    {
        _ready = true;
        FlushOnUiThread();
    }

    public ObservableCollection<LogEntryItem> Entries { get; } = [];

    public event Action? LogAppended;

    public void Emit(LogEvent logEvent)
    {
        var levelStr = logEvent.Level switch
        {
            LogEventLevel.Verbose => "VRB",
            LogEventLevel.Debug => "DBG",
            LogEventLevel.Information => "INF",
            LogEventLevel.Warning => "WRN",
            LogEventLevel.Error => "ERR",
            LogEventLevel.Fatal => "FTL",
            _ => "INF",
        };

        var brush = logEvent.Level switch
        {
            LogEventLevel.Warning => Brushes.Orange,
            LogEventLevel.Error or LogEventLevel.Fatal => Brushes.IndianRed,
            LogEventLevel.Debug or LogEventLevel.Verbose => Brushes.Gray,
            _ => Brushes.MediumSeaGreen,
        };

        var msg = logEvent.RenderMessage();
        if (logEvent.Exception != null)
        {
            msg += $"\n{logEvent.Exception.GetType().Name}: {logEvent.Exception.Message}";
        }

        _pending.Enqueue(new LogEntryItem(
            logEvent.Timestamp.ToString("HH:mm:ss"),
            levelStr,
            msg,
            brush));

        if (_ready && System.Threading.Interlocked.Exchange(ref _flushScheduled, 1) == 0)
        {
            Dispatcher.UIThread.Post(FlushOnUiThread);
        }
    }

    private void FlushOnUiThread()
    {
        System.Threading.Interlocked.Exchange(ref _flushScheduled, 0);
        bool added = false;
        while (_pending.TryDequeue(out var item))
        {
            Entries.Add(item);
            added = true;
            if (Entries.Count > MaxEntries)
            {
                Entries.RemoveAt(0);
            }
        }
        if (added)
        {
            LogAppended?.Invoke();
        }
    }

    public void Clear()
    {
        Dispatcher.UIThread.Post(() => Entries.Clear());
    }
}
