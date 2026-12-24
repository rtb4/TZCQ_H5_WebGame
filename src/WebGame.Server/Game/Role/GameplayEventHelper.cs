namespace WebGame.Server;

/// <summary>将已经成功发生的角色事件交给任务、活动和图鉴，不直接保存或发送网络消息。</summary>
internal static class GameplayEventHelper
{
    /// <summary>在同一候选快照中登记真实事件，奖励失败时所有关联事实一起丢弃。</summary>
    /// <param name="role">尚未提交的角色候选。</param><param name="config">固定客户端配置。</param>
    /// <param name="gameEvent">已经通过归属、数量及业务条件验证的事件。</param>
    public static void OnEvent(RoleInfo role, GameConfig config, GameplayEvent gameEvent)
    {
        if (gameEvent.Count <= 0)
            return;
        TaskHelper.OnEvent(role, config, gameEvent);
        ActivityHelper.OnEvent(role, config, gameEvent);
        RedPacketHelper.OnEvent(role, config, gameEvent);
        RedPacketActivityHelper.OnEvent(role, config, gameEvent);
        FlyingSwordHelper.OnEvent(role, config, gameEvent);
        FlyingSwordAdventureHelper.OnEvent(role, config, gameEvent);
        FirstAchievementHelper.OnEvent(role, config, gameEvent);
        DressHelper.OnEvent(role, config, gameEvent);
        TitleHelper.OnEvent(role, config, gameEvent);
        TaoistDemonHelper.OnEvent(role, gameEvent);
        // 图鉴是获得历史，不能在卸下、丢弃、消费或登录时从当前背包重新推导。
        if (gameEvent.Kind == "item-gain")
            EquipCollectionHelper.OnItemGained(role, config, gameEvent.Id);
    }

    /// <summary>重新核对绝对进度和已支持系统的开启条件，不能凭事件次数累加等级或转生。</summary>
    /// <param name="role">登录、建角或玩法变更中的独立候选。</param><param name="config">固定配置。</param>
    public static void Refresh(RoleInfo role, GameConfig config)
    {
        // 先固定赛期和每日任务周期，再由任务框架核对进度与领取状态。
        CountryWarPassHelper.Ensure(role, config);
        ImperiumBattlePassHelper.Ensure(role, config);
        // 皇图霸业阵营：赛季内按 ActorId 权威分配 campId 1..16 与赛区 zoneId=ServerId，写入角色存档供 147/1 下发。
        ImperiumCampHelper.Ensure(role, config);
        // 皇图霸业兵力：赛季切换与 UTC+8 跨日时重置今日派兵累计，供 147/1 与 126 悬赏 462 读取一致事实。
        ImperiumTroopsHelper.Ensure(role, config);
        role.Game.EngravingExtraLevel = MainlandEngravingHelper.ExtraLevels(role, config);
        AscensionHelper.Refresh(role, config);
        TaskHelper.Refresh(role, config);
        HashSet<int> previousSystems = [.. role.Game.OpenSystems];
        GameplaySystemHelper.Refresh(role, config);
        // 本次重算刚开启的系统任务立即分配；任务状态刷新不产生额外领取或奖励副作用。
        if (!previousSystems.SetEquals(role.Game.OpenSystems))
            TaskHelper.Refresh(role, config);
        ActivityHelper.Refresh(role, config);
        RedPacketHelper.Refresh(role, config);
        RedPacketActivityHelper.Refresh(role, config);
        FlyingSwordHelper.Refresh(role, config);
        FlyingSwordAdventureHelper.Refresh(role, config);
        DressHelper.Refresh(role, config);
        TitleHelper.Refresh(role, config);
    }
}
