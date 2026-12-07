namespace WebGame.Server;

/// <summary>角色保存前已持久化的首位预留凭据，不跨角色保存持有玩法门。</summary>
internal sealed class FirstAchievementReservation
{
    /// <summary>空键表示本次提交未改变公共首位事实。</summary>
    internal string Key = "";
    /// <summary>预留涉及的角色，恢复时严格读取其权威行。</summary>
    internal long ActorId;
}
