using BetterGenshinImpact.GameTask.AutoMusicGame;
using BetterGenshinImpact.GameTask.AutoCombo.ComboBuild;

namespace BetterGenshinImpact.Core.Config;

public partial class AllConfig
{
    /// <summary>七圣召唤的额外操作延时只作用于本次牌局。</summary>
    internal AllConfig ForDuel(int delay)
    {
        var copy = (AllConfig)MemberwiseClone();
        copy.AutoGeniusInvokationConfig = new()
        {
            SleepDelay = delay, DefaultCharacterCardRects = AutoGeniusInvokationConfig.DefaultCharacterCardRects,
            ActiveCharacterCardSpace = AutoGeniusInvokationConfig.ActiveCharacterCardSpace
        };
        return copy;
    }

    /// <summary>伐木识别失败时主仓可能自动关闭统计，只影响此次配置。</summary>
    internal AllConfig ForWood(int delay, bool teapot, bool ocr)
    {
        var copy = (AllConfig)MemberwiseClone();
        copy.AutoWoodConfig = new() { AfterZSleepDelay = delay, UseWonderlandRefresh = teapot, WoodCountOcrEnabled = ocr };
        return copy;
    }

    /// <summary>手动烹饪的画面采样和停止条件。</summary>
    internal AllConfig ForCook(int milliseconds, bool stop)
    {
        var copy = (AllConfig)MemberwiseClone();
        copy.AutoCookConfig = new() { CheckIntervalMs = milliseconds, StopTaskWhenRecoverButtonDetected = stop };
        return copy;
    }

    /// <summary>音游始终从 ScreenCaptureKit 采样，单次演奏设置不回写其他任务。</summary>
    internal AllConfig ForMusic(string difficulty, bool canorus)
    {
        var copy = (AllConfig)MemberwiseClone();
        copy.AutoMusicGameConfig = new AutoMusicGameConfig { MusicLevel = difficulty, MustCanorusLevel = canorus, UseCapturePipeline = true };
        return copy;
    }

    /// <summary>模型密钥只存在于本次构建的配置中，避免全局配置保存时写入磁盘。</summary>
    internal AllConfig ForCombo(string provider, string endpoint, string model, string apiKey, string prompt)
    {
        var copy = (AllConfig)MemberwiseClone();
        copy.AutoComboBuildConfig = new AutoComboBuildConfig
        {
            Provider = provider, PlanningLlmEndpoint = endpoint, ModelName = model, ApiKey = apiKey, ExtraPrompt = prompt,
            MainPrompt = AutoComboBuildConfig.MainPrompt, FallbackPrompt = AutoComboBuildConfig.FallbackPrompt,
            AvatarDescriptionOverrides = AutoComboBuildConfig.AvatarDescriptionOverrides
        };
        return copy;
    }
}
