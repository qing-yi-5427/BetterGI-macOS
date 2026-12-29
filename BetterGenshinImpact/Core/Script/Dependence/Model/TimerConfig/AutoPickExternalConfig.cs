using System.Threading;

namespace BetterGenshinImpact.Core.Script.Dependence.Model.TimerConfig;

public class AutoPickExternalConfig
{

    // 需要F的文本（对话、拾取）
    public string[] TextList { get; set; } = [];

    // 无视文本和图标遇到F就点击
    public bool ForceInteraction { get; set; } = false;

    /// <summary>
    /// 当前行不该拾取时，用滚轮选中列表里的白名单物品再拾取。只在白名单模式下生效
    /// </summary>
    public bool ScrollPick { get; set; } = false;

    /// <summary>路线退出时停止已经进入识别阶段的滚轮拾取，不参与脚本配置序列化。</summary>
    internal CancellationToken RouteCancellation { get; init; }
}
