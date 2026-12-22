using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 万兽秘境：秘卷(710000/710001/710002)在背包里没有 useType，客户端点“使用”打开的是
/// PersonalFbUseConfirmWin，确认后走 FbSys.sendEnterSingleFb(type,index) → 1/102，
/// 与火龙个人法象共用同一消息号。此前整条请求落到火龙分支，被“火龙个人挑战存档无效”
/// 挡回，实机表现为“原地闪一下，进不去万兽秘境”。
/// 这里按 PersonalFbConfig[14][1~3] 的 fbId(31001/31002/31003) 完成扣卷与切图。
/// </summary>
public sealed partial class NetworkEngine
{
    /// <summary>PersonalFbConfig 中万兽秘卷对应的业务类型。</summary>
    private const int BeastSecretRealmKind = 14;

    /// <summary>扣除秘卷并把角色送入对应倍率的万兽秘境，落点、扣卷与入场同一次提交。</summary>
    /// <param name="session">持有账号门的准确会话。</param>
    /// <param name="index">PersonalFbConfig[14] 的档位：1=10倍、2=40倍、3=100倍。</param>
    /// <returns>切图与背包同步完成的任务。</returns>
    private async Task EnterBeastSecretRealmAsync(ClientSession session, int index)
    {
        JsonElement table = config.Table("PersonalFbConfig");
        if (!table.TryGetProperty(BeastSecretRealmKind.ToString(
                System.Globalization.CultureInfo.InvariantCulture), out JsonElement group) ||
            group.ValueKind != JsonValueKind.Object ||
            !group.TryGetProperty(index.ToString(System.Globalization.CultureInfo.InvariantCulture),
                out JsonElement entry) || entry.ValueKind != JsonValueKind.Object)
            throw new GameplayException("万兽秘境的档位配置缺失，物品已保留。");
        int fbId = entry.GetProperty("fbId").GetInt32();
        UIMessage.SendLogger($"万兽秘境：收到 1/102 入口 档位{index} 实例{fbId}。");
        SceneInfo map = config.GetMap(fbId, fbId);
        (int x, int y) = MapEntryHelper.RandomEntry(map);
        if (!map.IsWalkable(x, y))
            throw new GameplayException("万兽秘境的入口落点不可通行，物品已保留。");
        RewardInfo[] costs = entry.TryGetProperty("costs", out JsonElement cost) &&
            cost.ValueKind == JsonValueKind.Array ? RewardHelper.Read(cost) : [];
        RoleInfo before = roles.Get(session);
        // 先离场，旧场景实体不能在切图提交期间继续存在。
        await LeaveSceneAsync(session, preserveFollowers: true);
        RoleInfo after;
        try
        {
            after = await CommitGameplayAsync(session, candidate =>
            {
                RewardHelper.Consume(candidate, config, costs);
                candidate.InstanceId = map.InstanceId;
                candidate.MapId = map.SceneId;
                candidate.X = x;
                candidate.Y = y;
                candidate.Direction = 0;
                BuffHelper.RemoveOnMapChange(candidate);
                candidate.Combat.Effects.Clear();
                candidate.Combat.InstanceId = 0;
                candidate.Combat.MapId = 0;
                RoleAttrHelper.Recalculate(candidate, config);
            });
        }
        catch (SaveUncertainException)
        {
            throw;
        }
        catch
        {
            try { await EnterSceneAsync(session, before); }
            catch { session.Cancel(); }
            throw;
        }
        try
        {
            await CleanupDragonDungeonAsync(session);
            await CleanupStrongerTreasureAsync(session);
            await CleanupAscensionRoadAsync(session);
            CleanupMainlandTrial(session);
            after = roles.Get(session);
            await EnterSceneAsync(session, after);
            await SendPkModeAsync(session, after);
            await SendBasicSkillsAsync(session, after);
            await SendInventoryAsync(session, after);
            await SendItemUseCountsAsync(session, after);
            await SendTasksAsync(session, after);
            UIMessage.SendLogger($"万兽秘境：入场完成 {after.InstanceId}/{after.MapId} ({after.X},{after.Y})。");
        }
        catch
        {
            // 数据已提交，不能用旧快照补偿；重登会恢复已保存的落点与秘卷数量。
            session.Cancel();
            throw;
        }
    }
}
