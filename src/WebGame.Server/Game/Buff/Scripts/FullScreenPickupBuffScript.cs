namespace WebGame.Server;

/// <summary>仅授予全屏拾取能力，不自行扫描或拾取地面物品。</summary>
internal sealed class FullScreenPickupBuffScript : BuffScript
{
    /// <summary>返回能力标记，拾取执行仍由现有场景流程负责。</summary>
    /// <param name="buff">全屏拾取Buff事实。</param>
    /// <returns>仅包含全屏拾取开关的贡献。</returns>
    public override BuffContribution Contribute(BuffInfo buff) =>
        new() { FullScreenPickup = true };
}
