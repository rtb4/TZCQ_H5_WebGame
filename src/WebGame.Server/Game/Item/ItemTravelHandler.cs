using System.Text.Json;

namespace WebGame.Server;

/// <summary>将旅行道具的扣除和最终落点放在同一角色提交中，场景通知沿用既有入离场链。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>持账号门执行旅行；提交失败恢复原场景及临时效果，成功后清理旧效果并按目标模式入场。</summary>
    /// <param name="session">已入图且持有账号门的准确角色所有者。</param>
    /// <param name="request">由3/8或3/14解码的统一使用请求，不在此重复扣除物品。</param>
    /// <returns>角色、道具、场景及背包同步全部完成的任务。</returns>
    private async Task UseTravelItemAsync(ClientSession session, ItemUseRequest request)
    {
        RoleInfo before = roles.Get(session);
        await LeaveSceneAsync(session, preserveFollowers: true);
        RoleInfo after;
        try
        {
            // 位置和物品由同一候选保存；保存失败不会出现已扣石头却仍留在旧图的状态。
            after = await CommitGameplayAsync(session, candidate =>
            {
                itemUses.Use(candidate, request);
                // 原地随机仍沿原场景生命周期，只有实际跨图才移除切图来源。
                if (candidate.InstanceId != before.InstanceId || candidate.MapId != before.MapId)
                    BuffHelper.RemoveOnMapChange(candidate);
            });
        }
        catch (SaveUncertainException)
        {
            // 结果未确认时不重新实例化旧图，交给既有冻结及重载流程处理。
            throw;
        }
        catch
        {
            try { await EnterSceneAsync(session, before); }
            catch
            {
                // 恢复消息失败后关闭准确连接，由清理链撤销可能已经登记的场景成员。
                session.Cancel();
            }
            throw;
        }
        try
        {
            // 只有已成功扣物并保存落点的旅行才清理临时效果，失败请求不能借回城入口免费清毒。
            await CleanupDragonDungeonAsync(session);
            await CleanupStrongerTreasureAsync(session);
            await CleanupAscensionRoadAsync(session);
            CleanupMainlandTrial(session);
            await ClearRoleCombatEffectsAsync(session);
            after = roles.Get(session);
            await EnterSceneAsync(session, after);
            await SendPkModeAsync(session, after);
            await SendBasicSkillsAsync(session, after);
            // 离场期间Ready=false，提交入口没有推送背包差异，因此重新发送权威容器和次数。
            await SendInventoryAsync(session, after);
            await SendItemUseCountsAsync(session, after);
            // 旅行道具同样产生使用事件，离场期间跳过的任务通知在入场后补发。
            await SendTasksAsync(session, after);
        }
        catch
        {
            // 数据已提交，不能用旧快照补偿；重登将恢复已保存的落点及道具数量。
            session.Cancel();
            throw;
        }
    }
}

/// <summary>按明确的四种旅行石配置计算目标，只修改调用方的独立角色候选。</summary>
internal static class ItemTravelHelper
{
    /// <summary>核对地图限制后设置回城或随机落点，不负责物品扣除、保存和网络发送。</summary>
    /// <param name="role">事务内的独立角色候选。</param>
    /// <param name="config">已经加载地图阻挡的固定客户端配置。</param>
    /// <param name="entry">真实ItemConfig，当前只接通300001、300002、300023和300024。</param>
    /// <param name="count">单次必须为一，防止一个传送请求浪费多颗消耗品。</param>
    /// <exception cref="GameplayException">角色死亡、地图禁止、未知变体或无有效目的地时保留原状态。</exception>
    public static void Apply(RoleInfo role, GameConfig config, JsonElement entry, int count)
    {
        if (count != 1 || role.Hp <= 0)
            throw new GameplayException("旅行石每次只能使用一个，死亡后请使用免费回城。");
        int id = entry.GetProperty("id").GetInt32();
        JsonElement baseConfig = config.Table("SceneBaseConfig");
        bool random = IsConfiguredItem(baseConfig, "randomStone", id) ||
            IsConfiguredItem(baseConfig, "randomStoneInfinite", id);
        bool city = IsConfiguredItem(baseConfig, "backCityStone", id) ||
            IsConfiguredItem(baseConfig, "backCityStoneInfinite", id);
        if (id is not (300001 or 300002 or 300023 or 300024) || !random && !city ||
            entry.GetProperty("useType").GetInt32() != 28)
            throw new GameplayException("该旅行道具的目标规则尚未接通，物品已保留。");

        SceneInfo source = config.GetMap(role.InstanceId, role.MapId);
        string restriction = random ? "transferLimit" : "backCityLimit";
        if (source.Definition.TryGetProperty(restriction, out JsonElement limit) &&
            (limit.ValueKind != JsonValueKind.Number || !limit.TryGetInt32(out int forbidden) ||
             forbidden != 0))
            throw new GameplayException(random ? "当前地图禁止随机传送。" : "当前地图禁止使用回城石。");

        if (random)
        {
            // 零副本、零场景表示当前地图内随机，不解释成默认出生场景。
            if (!entry.TryGetProperty("useArg", out JsonElement argument) ||
                argument.ValueKind != JsonValueKind.Object ||
                argument.GetProperty("sceneId").GetInt32() != 0 ||
                argument.GetProperty("fubenId").GetInt32() != 0)
                throw new GameplayException("该随机石的目标配置尚未接通，物品已保留。");
            (role.X, role.Y) = RandomPosition(source, role.X, role.Y);
        }
        else
        {
            // 主会话80106→80131及143041→143064，普通回城石均回到盟重的这一实录落点。
            if (!config.IsOpenMap(50003, 7003))
                throw new GameplayException("回城地图尚未载入，物品已保留。");
            SceneInfo target = config.GetMap(50003, 7003);
            if (!target.IsWalkable(324, 329))
                throw new GameplayException("回城落点不在可通行网格，物品已保留。");
            role.InstanceId = target.InstanceId;
            role.MapId = target.SceneId;
            role.X = 324;
            role.Y = 329;
        }
        role.Direction = 0;
    }

    /// <summary>核对SceneBaseConfig中的明确编号，防止按名称把其他特殊传送道具混入普通入口。</summary>
    /// <param name="config">固定SceneBaseConfig对象。</param><param name="field">已确认的四个字段之一。</param>
    /// <param name="itemId">待使用的道具编号。</param><returns>配置字段恰好指向该道具时返回true。</returns>
    private static bool IsConfiguredItem(JsonElement config, string field, int itemId) =>
        config.TryGetProperty(field, out JsonElement value) && value.TryGetInt32(out int id) && id == itemId;

    /// <summary>在实际地图边界内抽取不同的可通行格，设工作量上限，失败不代用阻挡或越界坐标。</summary>
    /// <param name="map">当前场景共享的只读阻挡。</param><param name="currentX">当前横坐标。</param>
    /// <param name="currentY">当前纵坐标。</param><returns>可通行且不同于当前位置的网格坐标。</returns>
    /// <exception cref="GameplayException">地图无尺寸或限定次数内没有找到有效格时拒绝本次使用。</exception>
    private static (int X, int Y) RandomPosition(SceneInfo map, int currentX, int currentY)
    {
        if (map.Columns <= 0 || map.Rows <= 0)
            throw new GameplayException("当前地图没有有效的随机传送范围，物品已保留。");
        // 本地规则：矩形网格均匀抽样后拒绝阻挡；原服随机落点分布没有实录依据。
        for (int attempt = 0; attempt < 4096; attempt++)
        {
            int x = Random.Shared.Next(map.Columns), y = Random.Shared.Next(map.Rows);
            if ((x != currentX || y != currentY) && map.IsWalkable(x, y))
                return (x, y);
        }
        throw new GameplayException("暂未找到可通行的随机落点，请重试，物品已保留。");
    }
}
