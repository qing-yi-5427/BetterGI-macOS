using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Threading;

namespace BetterGenshinImpact.Mac.Platform;

/// <summary>按本次任务借用剪贴板。用户已复制其他内容时绝不清空。</summary>
internal sealed class MacRedemptionClipboard
{
    /// <summary>从实际的客户端窗口取得剪贴板，兼容菜单栏启动。</summary>
    internal static Func<IClipboard?>? Resolve { get; set; }
    private string? _lastCode;

    /// <summary>先等待系统剪贴板写入成功，再允许游戏内的粘贴操作。</summary>
    internal async Task WriteAsync(string code)
    {
        await Dispatcher.UIThread.InvokeAsync(async () =>
        {
            var clipboard = Resolve?.Invoke() ?? throw new InvalidOperationException("无法访问系统剪贴板");
            await clipboard.SetTextAsync(code);
            _lastCode = code;
            if (await clipboard.TryGetTextAsync() != code)
                throw new InvalidOperationException("剪贴板内容发生变化，已停止兑换");
        });
    }

    /// <summary>只有剪贴板仍为本任务最后一条兑换码时才清除。</summary>
    internal async Task ClearOwnAsync()
    {
        if (_lastCode == null) return;
        await Dispatcher.UIThread.InvokeAsync(async () =>
        {
            if (Resolve?.Invoke() is { } clipboard && await clipboard.TryGetTextAsync() == _lastCode)
                await clipboard.ClearAsync();
        });
    }
}
