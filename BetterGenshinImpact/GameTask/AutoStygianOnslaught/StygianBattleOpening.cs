using System;
using System.Threading;
using System.Threading.Tasks;

namespace BetterGenshinImpact.GameTask.AutoStygianOnslaught;

/// <summary>幽境危战首场及连续挑战的开场时序。队伍栏出现前不允许移动。</summary>
internal static class StygianBattleOpening
{
    /// <summary>等待队伍栏和倒计时，再由运行环境负责按下、保持和释放前进键。</summary>
    internal static async Task RunAsync(Func<bool> partyVisible, Func<int, CancellationToken, Task> delay,
        Func<int, CancellationToken, Task> advance, CancellationToken token)
    {
        for (var attempt = 0; attempt < 50; attempt++)
        {
            token.ThrowIfCancellationRequested();
            await delay(200, token);
            if (!partyVisible()) continue;

            await delay(2000, token);
            token.ThrowIfCancellationRequested();
            await advance(1200, token);
            return;
        }

        throw new TimeoutException("等待幽境队伍栏超时，未执行开场移动或战斗策略");
    }
}
