using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 跨服推塔（客户端 CrossTowerCC，系统号 94 = PackageID.CrossTower）的本地单服实现。
/// 原版是跨区报名 + 各区服比拼最高层的活动，本服没有第二个区服可比，这里按“单人推塔”接通：
/// 报名后进本层副本，杀掉本层 BOSS 就把层数推进一级，并下发 94/6 让客户端弹“进入下一层”并自动传送。
/// 下行全部是 Protobuf：94/1 field1层数 field2报名标记 field3本层排名奖励 field4区服奖励 field5天眷之人；
/// 94/2 为区服排行（本服无对手，下发空列表）；94/6 field1下一层 field2奖励(rewardProto:1type 2id 3count)。
/// </summary>
public sealed partial class NetworkEngine
{
    /// <summary>镇魔塔内的累计伤害（内存记账）：区服榜“伤害排行”右上角 HUD 读取，重启后归零。</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<long, double> pushTowerHurt = new();

    /// <summary>镇魔塔层副本号集合，避免每次受击都遍历 600 条层配置。</summary>
    private HashSet<int>? pushTowerInstances;

    /// <summary>本服镇魔塔层副本号集合（懒建，读 CrossPushTowerFbConfig 的 fbId）。</summary>
    private HashSet<int> PushTowerInstances => pushTowerInstances ??=
        [.. config.Table("CrossPushTowerFbConfig").EnumerateObject()
            .Select(entry => entry.Value.TryGetProperty("fbId", out JsonElement fb) &&
                fb.TryGetInt32(out int fbId) ? fbId : 0)
            .Where(id => id > 0)];

    /// <summary>把一次命中伤害记到镇魔塔伤害榜；只统计塔内怪物，其他地图不记账。</summary>
    /// <param name="actorId">出手角色。</param><param name="damage">本次实际伤害。</param>
    /// <param name="instanceId">目标所在副本。</param>
    internal void AccumulatePushTowerHurt(long actorId, double damage, int instanceId)
    {
        if (damage <= 0 || actorId <= 0 || !PushTowerInstances.Contains(instanceId))
            return;
        pushTowerHurt.AddOrUpdate(actorId, damage, (_, value) => value + damage);
    }

    /// <summary>读取某角色在镇魔塔内的累计伤害，用于排行下发。</summary>
    /// <param name="actorId">角色编号。</param>
    /// <returns>累计伤害，未参与为 0。</returns>
    internal double PushTowerHurtOf(long actorId) => pushTowerHurt.GetValueOrDefault(actorId);

    /// <summary>绑定跨服推塔的角色信息、区服排行与报名入口。</summary>
    private void RegisterPushTowerHandlers()
    {
        // CrossTowerCC: sendPlayerInfo→sendPb(1,{})、sendCrossServerRank→sendPb(2,{})、sendJoinPlay→sendPb(5,{})
        RegisterEmpty(PushTowerHelper.SystemId, 1, SendPushTowerRoleInfoAsync);
        RegisterEmpty(PushTowerHelper.SystemId, 2, SendPushTowerSrvRankAsync);
        RegisterEmpty(PushTowerHelper.SystemId, 5, SignUpPushTowerAsync);
        // sendMyRankReward→3、sendMyServerReward→4、sendOpenBox{index,count,param}→7、sendGetRollReward→10
        // 这四条此前没有注册，面板上“领取层数奖励/领取区服奖励/开屠魔宝箱/领天眷奖励”点了全部无反应。
        RegisterEmpty(PushTowerHelper.SystemId, 3, ClaimPushTowerLayerRankAsync);
        RegisterEmpty(PushTowerHelper.SystemId, 4, ClaimPushTowerServerRankAsync);
        RegisterBinary(PushTowerHelper.SystemId, 7, OpenPushTowerBoxAsync);
        RegisterEmpty(PushTowerHelper.SystemId, 10, ClaimPushTowerRollRewardAsync);
    }

    /// <summary>领取层数排名奖励；本服单人推塔固定按第 1 名档结算，一期只发一次。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>保存与 94/1 回推完成的任务。</returns>
    private async Task ClaimPushTowerLayerRankAsync(ClientSession session)
    {
        RoleInfo before = roles.Get(session);
        if (!PushTowerHelper.Signed(before))
            throw new GameplayException("请先报名参加跨服推塔。");
        if (PushTowerHelper.LayerRankClaimed(before))
            throw new GameplayException("本层数排名奖励已领取。");
        RewardInfo[] rewards = PushTowerHelper.LayerRankRewards(config);
        RoleInfo after = await CommitGameplayAsync(session, candidate =>
        {
            RewardHelper.Apply(candidate, config, rewards);
            candidate.Game.Counters[PushTowerHelper.LayerRankKey] = 1;
        });
        await SendItemChangesAsync(session, before, after);
        await SendPushTowerRoleInfoAsync(session);
    }

    /// <summary>领取区服排名奖励；本服只有一个区服，按第 1 名档结算，一期只发一次。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>保存与 94/1 回推完成的任务。</returns>
    private async Task ClaimPushTowerServerRankAsync(ClientSession session)
    {
        RoleInfo before = roles.Get(session);
        if (!PushTowerHelper.Signed(before))
            throw new GameplayException("请先报名参加跨服推塔。");
        if (PushTowerHelper.ServerRankClaimed(before))
            throw new GameplayException("本区服排名奖励已领取。");
        RewardInfo[] rewards = PushTowerHelper.ServerRankRewards(config);
        RoleInfo after = await CommitGameplayAsync(session, candidate =>
        {
            RewardHelper.Apply(candidate, config, rewards);
            candidate.Game.Counters[PushTowerHelper.ServerRankKey] = 1;
        });
        await SendItemChangesAsync(session, before, after);
        await SendPushTowerRoleInfoAsync(session);
    }

    /// <summary>领取天眷之人（最高点/最低点）奖励；单人推塔时两点都是本人，各发一次。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>保存与 94/1 回推完成的任务。</returns>
    private async Task ClaimPushTowerRollRewardAsync(ClientSession session)
    {
        RoleInfo before = roles.Get(session);
        if (!PushTowerHelper.Signed(before))
            throw new GameplayException("请先报名参加跨服推塔。");
        bool high = !PushTowerHelper.RollHighClaimed(before);
        bool low = !PushTowerHelper.RollLowClaimed(before);
        if (!high && !low)
            throw new GameplayException("本次天眷奖励已领取。");
        RewardInfo[] rewards = [.. (high ? PushTowerHelper.HighRollRewards(config) : []),
            .. (low ? PushTowerHelper.LowRollRewards(config) : [])];
        RoleInfo after = await CommitGameplayAsync(session, candidate =>
        {
            RewardHelper.Apply(candidate, config, rewards);
            candidate.Game.Counters[PushTowerHelper.RollHighKey] = 1;
            candidate.Game.Counters[PushTowerHelper.RollLowKey] = 1;
        });
        await SendItemChangesAsync(session, before, after);
        await SendPushTowerRoleInfoAsync(session);
    }

    /// <summary>开启屠魔宝箱：按 CrossPushTowerBoxConfig 扣钥匙并发放该档奖励。</summary>
    /// <param name="session">持账号门的会话。</param><param name="body">c2s 正文：index、count、param。</param>
    /// <returns>94/8 回执与背包同步完成的任务。</returns>
    private async Task OpenPushTowerBoxAsync(ClientSession session, byte[] body)
    {
        Dictionary<int, object> fields = PacketHelper.Read(body);
        int index = PacketHelper.Int(fields, 1);
        int count = PacketHelper.Int(fields, 2);
        int param = PacketHelper.Int(fields, 3);
        if (count <= 0)
            count = 1;
        if (count > 100)
            throw new GameplayException("单次开箱数量过大。");
        RewardInfo cost = PushTowerHelper.BoxCost(config, index);
        if (cost.Count <= 0 || PushTowerHelper.DropGroup(index).Length == 0)
            throw new GameplayException("该屠魔宝箱尚未配置。");
        RewardInfo[] total = [cost with { Count = checked(cost.Count * count) }];
        RoleInfo before = roles.Get(session);
        List<RewardInfo> gained = [];
        RoleInfo after = await CommitGameplayAsync(session, candidate =>
        {
            RewardHelper.Consume(candidate, config, total);
            for (int take = 0; take < count; take++)
            {
                RewardInfo drop = PushTowerHelper.RollDrop(index);
                RewardHelper.Apply(candidate, config, [drop]);
                gained.Add(drop);
            }
        });
        await SendItemChangesAsync(session, before, after);
        await SendAsync(session, PushTowerHelper.SystemId, 8, PacketHelper.Write(output =>
        {
            PacketHelper.Int(output, 1, index);
            foreach (RewardInfo reward in gained)
                PacketHelper.Nested(output, 2, PacketHelper.Write(inner =>
                {
                    PacketHelper.Int(inner, 1, reward.Type);
                    PacketHelper.Int(inner, 2, reward.Id);
                    PacketHelper.Int(inner, 3, (int)reward.Count);
                }));
            PacketHelper.Int(output, 3, count);
            PacketHelper.Int(output, 4, param);
        }));
        await SendPushTowerRoleInfoAsync(session);
    }

    /// <summary>
    /// 下发 18/1 的 27 号榜（跨服推塔伤害榜）。条目结构为 RankDataCrossTower：
    /// 名次(short)、角色编号(double)、名字(string)、伤害(double)，整包尾随本人名次(short)。
    /// 塔内左上角那排排行与名字、以及“伤害排行”页都读这一包。
    /// </summary>
    /// <param name="session">当前会话。</param>
    /// <returns>18/1 发送完成的任务。</returns>
    internal async Task SendPushTowerRankAsync(ClientSession session)
    {
        RoleInfo self = roles.Get(session);
        RoleInfo[] all = await ReadRankingRolesAsync();
        RoleInfo[] ordered = [.. all.OrderByDescending(role => PushTowerHurtOf(role.ActorId))
            .ThenBy(role => role.ActorId).Take(20)];
        int selfPos = Array.FindIndex(ordered, role => role.ActorId == self.ActorId) + 1;
        using GameByteWriter writer = new();
        writer.Short(27);
        writer.Short((short)ordered.Length);
        for (int index = 0; index < ordered.Length; index++)
        {
            RoleInfo role = ordered[index];
            writer.Short((short)(index + 1));
            writer.Double(role.ActorId);
            writer.String(role.Name);
            writer.Double(PushTowerHurtOf(role.ActorId));
        }
        writer.Short((short)selfPos);
        await SendAsync(session, 18, 1, writer.ToArray());
    }

    /// <summary>下发当前层数、报名标记、已领标记与天眷之人（最高点/最低点）信息。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>94/1 发送完成的任务。</returns>
    private Task SendPushTowerRoleInfoAsync(ClientSession session)
    {
        RoleInfo role = roles.Get(session);
        int layer = PushTowerHelper.Layer(role);
        int sign = PushTowerHelper.Signed(role) ? 1 : 0;
        int layerRank = PushTowerHelper.LayerRankClaimed(role) ? 1 : 0;
        int serverRank = PushTowerHelper.ServerRankClaimed(role) ? 1 : 0;
        int highGet = PushTowerHelper.RollHighClaimed(role) ? 1 : 0;
        int lowGet = PushTowerHelper.RollLowClaimed(role) ? 1 : 0;
        // 天眷之人的“点数”就是每 5 层投出的那一次点数；没投过点时为 0（客户端显示“点数：？？？”）。
        int dice = PushTowerHelper.Dice(role);
        return SendAsync(session, PushTowerHelper.SystemId, 1, PacketHelper.Write(output =>
        {
            PacketHelper.Int(output, 1, layer);
            PacketHelper.Int(output, 2, sign);
            PacketHelper.Int(output, 3, layerRank);
            PacketHelper.Int(output, 4, serverRank);
            // 天眷之人按单人推塔口径指向本人：最高点与最低点都由自己占住，面板才有“可领取”红点。
            PacketHelper.Double(output, 5, sign == 1 ? role.ActorId : 0);
            foreach ((int field, int gotten) in new[] { (6, highGet), (7, lowGet) })
                PacketHelper.Nested(output, field, PacketHelper.Write(inner =>
                {
                    PacketHelper.Double(inner, 1, sign == 1 ? role.ActorId : 0);
                    PacketHelper.Int(inner, 2, role.Job);
                    PacketHelper.Int(inner, 3, sign == 1 ? dice : 0);
                    PacketHelper.Text(inner, 4, sign == 1 ? role.Name : string.Empty);
                    PacketHelper.Int(inner, 5, gotten);
                }));
        }));
    }

    /// <summary>
    /// 下发区服排行（94/2）：正文为一条 serverRank{serverId,serverName,rank,layer,legendaryUid,legendaryName}。
    /// 本服只有一个区服，就按“本服第 1 名、神王为本角色、层数为当前层”下发，
    /// 面板的区服榜不再是一片空白（缺这一包时四个名次格全是“虚位以待/0层”）。
    /// </summary>
    /// <param name="session">当前会话。</param>
    /// <returns>94/2 发送完成的任务。</returns>
    private Task SendPushTowerSrvRankAsync(ClientSession session)
    {
        RoleInfo role = roles.Get(session);
        int layer = PushTowerHelper.Layer(role);
        int serverId = role.ServerId;
        string serverName = settings.ServerName;
        return SendAsync(session, PushTowerHelper.SystemId, 2, PacketHelper.Write(output =>
        {
            if (!PushTowerHelper.Signed(role))
                return;
            PacketHelper.Nested(output, 1, PacketHelper.Write(inner =>
            {
                PacketHelper.Int(inner, 1, serverId);
                PacketHelper.Text(inner, 2, serverName);
                PacketHelper.Int(inner, 3, 1);
                PacketHelper.Int(inner, 4, layer);
                PacketHelper.Double(inner, 5, role.ActorId);
                PacketHelper.Text(inner, 6, role.Name);
            }));
        }));
    }

    /// <summary>
    /// 进镇魔塔前把这一层的怪对齐成“只有本层那一只 BOSS”。
    /// CrossPushTowerFbConfig 里一个 fbId 被多层的层号共用（如 261506 = 第 6/106/206…层），
    /// InstanceConfig.minMapShowIds 因此列出了共用该实例的 30 层各自的 BOSS；原服只刷当前这一层，
    /// 照 30 条全刷会变成一地图 30 只同名怪。
    /// </summary>
    /// <param name="role">已落位的角色事实。</param>
    internal void AlignPushTowerLayerSpawn(RoleInfo role)
    {
        if (!PushTowerHelper.IsTowerInstance(config, role.InstanceId))
            return;
        SceneInfo map = config.GetMap(role.InstanceId, role.MapId);
        int layer = PushTowerHelper.Layer(role);
        if (!PushTowerHelper.LayerBoss(config, role.InstanceId, layer, out int bossId, out int posX, out int posY))
            return;
        if (map.Spawns.Any(spawn => spawn.MonsterId == bossId && spawn.Key.StartsWith("pushtower:", StringComparison.Ordinal)))
            return;
        map.Spawns.RemoveAll(spawn => spawn.SourceKind == "local-highland-seed" &&
            spawn.Source == $"InstanceConfig/{role.InstanceId}/minMapShowIds");
        (int x, int y) = map.IsWalkable(posX, posY) ? (posX, posY) : MapEntryHelper.RandomEntry(map);
        map.Spawns.Add(new MonsterSpawn(bossId, x, y, 0)
        {
            Key = $"pushtower:{role.InstanceId}:{layer}",
            Source = $"CrossPushTowerFbConfig/{layer}",
            SourceKind = "client-config",
            Count = 1,
            RespawnSeconds = 180
        });
    }

    /// <summary>报名参加推塔；报名只置标记，层数沿用存档，重复报名不重复计。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>报名保存与 94/1 回推完成的任务。</returns>
    private async Task SignUpPushTowerAsync(ClientSession session)
    {
        await CommitGameplayAsync(session, candidate =>
            candidate.Game.Counters[PushTowerHelper.SignKey] = 1);
        await SendPushTowerRoleInfoAsync(session);
    }

    /// <summary>
    /// 本层 BOSS 真实死亡时推进层数：发本层配置奖励，写下一层，再推 94/6。
    /// 只有击杀目标同时匹配该副本的 fbId 与 bossId 才生效，避免普通小怪误推进。
    /// </summary>
    /// <param name="session">击杀者会话。</param><param name="instanceId">目标所在副本。</param>
    /// <param name="monsterId">目标怪物编号。</param>
    /// <returns>推进与下发完成的任务。</returns>
    internal async Task PushTowerBossKilledAsync(ClientSession session, int instanceId, int monsterId)
    {
        if (!PushTowerHelper.MatchBoss(config, instanceId, monsterId, out int layer, out RewardInfo[] rewards))
            return;
        int nextLayer = layer + 1;
        if (!PushTowerHelper.HasLayer(config, nextLayer))
            return;
        // 每通过 5 层（第 5/10/15…层打完，进入第 6/11/16…层）投一次点：点数计入“天眷之人”的最高点/最低点，
        // 并把两档领取标记清零，让本次投点对应的天眷奖励可以再领。
        int dice = nextLayer > 1 && (nextLayer - 1) % 5 == 0 ? Random.Shared.Next(1, 7) : 0;
        await CommitGameplayAsync(session, candidate =>
        {
            RewardHelper.Apply(candidate, config, rewards);
            candidate.Game.Counters[PushTowerHelper.LayerKey] = nextLayer;
            if (dice > 0)
            {
                candidate.Game.Counters[PushTowerHelper.DiceKey] = dice;
                candidate.Game.Counters[PushTowerHelper.RollHighKey] = 0;
                candidate.Game.Counters[PushTowerHelper.RollLowKey] = 0;
            }
        });
        await SendAsync(session, PushTowerHelper.SystemId, 6, PacketHelper.Write(output =>
        {
            PacketHelper.Int(output, 1, nextLayer);
            foreach (RewardInfo reward in rewards)
                PacketHelper.Nested(output, 2, PacketHelper.Write(inner =>
                {
                    PacketHelper.Int(inner, 1, reward.Type);
                    PacketHelper.Int(inner, 2, reward.Id);
                    PacketHelper.Int(inner, 3, (int)reward.Count);
                }));
        }));
        // 投点后补一包 94/1，天眷之人页签立刻显示新点数；客户端随后会弹出投点界面。
        if (dice > 0)
            await SendPushTowerRoleInfoAsync(session);
    }
}

/// <summary>跨服推塔的层数与副本映射，全部读客户端 CrossPushTowerFbConfig。</summary>
internal static class PushTowerHelper
{
    /// <summary>PackageID.CrossTower。</summary>
    internal const byte SystemId = 94;

    /// <summary>当前层数计数键。</summary>
    internal const string LayerKey = "pushtower:layer";

    /// <summary>报名标记计数键。</summary>
    internal const string SignKey = "pushtower:sign";

    /// <summary>最近一次投点结果（1~6）。</summary>
    internal const string DiceKey = "pushtower:dice";

    /// <summary>读取本次投出的点数；未投点为 0。</summary>
    /// <param name="role">角色事实。</param>
    /// <returns>点数。</returns>
    internal static int Dice(RoleInfo role) => role.Game.Counters.GetValueOrDefault(DiceKey);

    private const string Table = "CrossPushTowerFbConfig";

    /// <summary>
    /// 读取某一层在指定实例里的 BOSS 与出厂坐标。
    /// 同一 fbId 会被多层的层号共用，所以还要核对这一层的 fbId 是否就是当前实例，
    /// 否则站在别的层副本里会把不相干的 BOSS 刷出来。
    /// </summary>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="instanceId">当前所在地副本号。</param>
    /// <param name="layer">当前层号。</param>
    /// <param name="bossId">该层 BOSS 编号。</param>
    /// <param name="posX">配置出厂横坐标。</param>
    /// <param name="posY">配置出厂纵坐标。</param>
    /// <returns>该层确实属于此实例时为真。</returns>
    internal static bool LayerBoss(GameConfig config, int instanceId, int layer,
        out int bossId, out int posX, out int posY)
    {
        bossId = 0;
        posX = 0;
        posY = 0;
        if (layer <= 0 || !config.Table(Table).TryGetProperty(
                layer.ToString(CultureInfo.InvariantCulture), out JsonElement conf) ||
            conf.ValueKind != JsonValueKind.Object)
            return false;
        if (!conf.TryGetProperty("fbId", out JsonElement fb) || !fb.TryGetInt32(out int fbId) ||
            fbId != instanceId)
            return false;
        if (!conf.TryGetProperty("bossId", out JsonElement boss) || !boss.TryGetInt32(out bossId))
            return false;
        if (conf.TryGetProperty("posX", out JsonElement px) && px.TryGetInt32(out int x))
            posX = x;
        if (conf.TryGetProperty("posY", out JsonElement py) && py.TryGetInt32(out int y))
            posY = y;
        return bossId > 0;
    }

    /// <summary>该实例是否属于镇魔塔（跨服推塔层副本）。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="instanceId">副本号。</param>
    /// <returns>属于推塔层时为真。</returns>
    internal static bool IsTowerInstance(GameConfig config, int instanceId) =>
        instanceId > 0 && config.Table(Table).EnumerateObject().Any(entry =>
            entry.Value.TryGetProperty("fbId", out JsonElement fb) &&
            fb.TryGetInt32(out int fbId) && fbId == instanceId);

    /// <summary>层数排名奖励领取标记。</summary>
    internal const string LayerRankKey = "pushtower:layerrank";

    /// <summary>区服排名奖励领取标记。</summary>
    internal const string ServerRankKey = "pushtower:srvrank";

    /// <summary>最高点（天眷第一）奖励领取标记。</summary>
    internal const string RollHighKey = "pushtower:rollhigh";

    /// <summary>最低点（天眷末位）奖励领取标记。</summary>
    internal const string RollLowKey = "pushtower:rolllow";

    /// <summary>层数排名奖励是否已领。</summary>
    /// <param name="role">角色事实。</param><returns>已领为真。</returns>
    internal static bool LayerRankClaimed(RoleInfo role) =>
        role.Game.Counters.GetValueOrDefault(LayerRankKey) > 0;

    /// <summary>区服排名奖励是否已领。</summary>
    /// <param name="role">角色事实。</param><returns>已领为真。</returns>
    internal static bool ServerRankClaimed(RoleInfo role) =>
        role.Game.Counters.GetValueOrDefault(ServerRankKey) > 0;

    /// <summary>最高点奖励是否已领。</summary>
    /// <param name="role">角色事实。</param><returns>已领为真。</returns>
    internal static bool RollHighClaimed(RoleInfo role) =>
        role.Game.Counters.GetValueOrDefault(RollHighKey) > 0;

    /// <summary>最低点奖励是否已领。</summary>
    /// <param name="role">角色事实。</param><returns>已领为真。</returns>
    internal static bool RollLowClaimed(RoleInfo role) =>
        role.Game.Counters.GetValueOrDefault(RollLowKey) > 0;

    /// <summary>读取第 1 名档的层数排名奖励。</summary>
    /// <param name="config">固定客户端配置。</param><returns>奖励列表，缺配置时为空。</returns>
    internal static RewardInfo[] LayerRankRewards(GameConfig config) =>
        TierRewards(config, "CrossPushTowerLayerRankConfig", 1);

    /// <summary>读取第 1 名档的区服排名奖励。</summary>
    /// <param name="config">固定客户端配置。</param><returns>奖励列表，缺配置时为空。</returns>
    internal static RewardInfo[] ServerRankRewards(GameConfig config) =>
        TierRewards(config, "CrossPushTowerRankConfig", 1);

    /// <summary>读取最高点奖励。</summary>
    /// <param name="config">固定客户端配置。</param><returns>奖励列表，缺配置时为空。</returns>
    internal static RewardInfo[] HighRollRewards(GameConfig config) =>
        BaseRewards(config, "highRollRewards");

    /// <summary>读取最低点奖励。</summary>
    /// <param name="config">固定客户端配置。</param><returns>奖励列表，缺配置时为空。</returns>
    internal static RewardInfo[] LowRollRewards(GameConfig config) =>
        BaseRewards(config, "lowRollRewards");

    /// <summary>读取屠魔宝箱的单次消耗。</summary>
    /// <param name="config">固定客户端配置。</param><param name="index">宝箱档位。</param>
    /// <returns>单次消耗；缺配置时返回零消耗。</returns>
    internal static RewardInfo BoxCost(GameConfig config, int index)
    {
        JsonElement table = config.Table("CrossPushTowerBoxConfig");
        if (index <= 0 || !table.TryGetProperty(index.ToString(CultureInfo.InvariantCulture),
                out JsonElement box) || box.ValueKind != JsonValueKind.Object)
            return new RewardInfo(0, 0, 0);
        return box.TryGetProperty("cost", out JsonElement value)
            ? new RewardInfo(CombatEffectHelper.Number(value, "type"),
                CombatEffectHelper.Number(value, "id"), CombatEffectHelper.Number(value, "count"))
            : new RewardInfo(0, 0, 0);
    }

    /// <summary>
    /// 屠魔宝箱的掉落组。配置里的 dropId(11311/11321…) 指向原服服务端的权重掉落表，
    /// 客户端下发包里没有这张表（1361 张解密表中查无该键），因此这里按档位还原成
    /// "一次开箱从组内随机一件"的加权口径；配置 reward 里的 270322/270327 两张充值卡是占位，不入池。
    /// </summary>
    /// <param name="index">宝箱档位 1~7。</param>
    /// <returns>加权掉落项；未配置档位为空。</returns>
    internal static (RewardInfo Item, int Weight)[] DropGroup(int index) => index switch
    {
        // 魔兵宝箱：主产出是往上的钥匙链（63~66 为大头，67 少量起步），配材料与元宝垫底。
        1 => [
            (new RewardInfo(0, 63, 5), 28),
            (new RewardInfo(0, 64, 5), 20),
            (new RewardInfo(0, 65, 5), 12),
            (new RewardInfo(0, 66, 5), 7),
            (new RewardInfo(0, 67, 2), 5),
            (new RewardInfo(0, 33, 20000), 16),
            (new RewardInfo(1, 12029, 2), 10)],
        // 魔将宝箱。
        2 => [
            (new RewardInfo(1, 380302, 1), 4),
            (new RewardInfo(1, 300029, 2), 16),
            (new RewardInfo(1, 300028, 2), 16),
            (new RewardInfo(1, 12028, 2), 18),
            (new RewardInfo(1, 12029, 4), 22),
            (new RewardInfo(0, 33, 200000), 12),
            (new RewardInfo(0, 67, 5), 8)],
        // 魔王宝箱。
        3 => [
            (new RewardInfo(1, 381369, 1), 4),
            (new RewardInfo(1, 300029, 2), 14),
            (new RewardInfo(1, 300028, 2), 14),
            (new RewardInfo(1, 2010101, 1), 4),
            (new RewardInfo(1, 12028, 2), 22),
            (new RewardInfo(1, 12029, 4), 30),
            (new RewardInfo(0, 67, 10), 10)],
        // 魔君宝箱。
        4 => [
            (new RewardInfo(1, 382042, 1), 4),
            (new RewardInfo(1, 300029, 4), 14),
            (new RewardInfo(1, 300028, 4), 14),
            (new RewardInfo(1, 361101, 1), 4),
            (new RewardInfo(1, 12028, 4), 22),
            (new RewardInfo(1, 12029, 8), 30),
            (new RewardInfo(0, 67, 20), 12)],
        // 魔帅宝箱：开始出魔祖钥匙。
        5 => [
            (new RewardInfo(1, 380303, 1), 4),
            (new RewardInfo(1, 300029, 8), 14),
            (new RewardInfo(1, 300028, 8), 14),
            (new RewardInfo(1, 10756, 1), 6),
            (new RewardInfo(1, 12028, 8), 20),
            (new RewardInfo(1, 12029, 16), 26),
            (new RewardInfo(0, 67, 30), 10),
            (new RewardInfo(0, 68, 10), 6)],
        // 魔皇宝箱。
        6 => [
            (new RewardInfo(1, 381370, 1), 4),
            (new RewardInfo(1, 2010101, 1), 6),
            (new RewardInfo(1, 10757, 1), 6),
            (new RewardInfo(1, 361201, 1), 4),
            (new RewardInfo(1, 202000, 10), 34),
            (new RewardInfo(1, 201000, 10), 34),
            (new RewardInfo(0, 68, 20), 12)],
        // 魔祖宝箱。
        7 => [
            (new RewardInfo(1, 382043, 1), 4),
            (new RewardInfo(1, 10757, 1), 8),
            (new RewardInfo(1, 2010101, 1), 6),
            (new RewardInfo(1, 361201, 1), 4),
            (new RewardInfo(1, 10081, 10), 34),
            (new RewardInfo(1, 201000, 20), 34),
            (new RewardInfo(0, 68, 40), 10)],
        _ => []
    };

    /// <summary>按掉落组权重抽一件。</summary>
    /// <param name="index">宝箱档位。</param><returns>抽中的奖励；空组返回零奖励。</returns>
    internal static RewardInfo RollDrop(int index)
    {
        (RewardInfo Item, int Weight)[] group = DropGroup(index);
        if (group.Length == 0)
            return new RewardInfo(0, 0, 0);
        int total = 0;
        foreach ((RewardInfo _, int weight) in group)
            total += Math.Max(0, weight);
        if (total <= 0)
            return group[0].Item;
        int pick = Random.Shared.Next(total);
        foreach ((RewardInfo item, int weight) in group)
        {
            pick -= Math.Max(0, weight);
            if (pick < 0)
                return item;
        }
        return group[^1].Item;
    }

    /// <summary>按档位读取某张排名奖励表。</summary>
    /// <param name="config">固定客户端配置。</param><param name="table">表名。</param><param name="index">档位。</param>
    /// <returns>该档奖励列表。</returns>
    private static RewardInfo[] TierRewards(GameConfig config, string table, int index)
    {
        JsonElement root = config.Table(table);
        if (!root.TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out JsonElement tier) ||
            !tier.TryGetProperty("rewards", out JsonElement rewards))
            return [];
        return RewardHelper.Read(rewards);
    }

    /// <summary>从 CrossPushTowerBaseConfig 读一个奖励数组。</summary>
    /// <param name="config">固定客户端配置。</param><param name="field">字段名。</param>
    /// <returns>奖励列表。</returns>
    private static RewardInfo[] BaseRewards(GameConfig config, string field) =>
        config.Table("CrossPushTowerBaseConfig").TryGetProperty(field, out JsonElement value) &&
        value.ValueKind == JsonValueKind.Array ? RewardHelper.Read(value) : [];

    /// <summary>读取当前层数；未参加过从第一层开始。</summary>
    /// <param name="role">角色事实。</param>
    /// <returns>合法层数。</returns>
    internal static int Layer(RoleInfo role) =>
        Math.Max(1, role.Game.Counters.GetValueOrDefault(LayerKey));

    /// <summary>是否已报名本活动。</summary>
    /// <param name="role">角色事实。</param>
    /// <returns>报名过为真。</returns>
    internal static bool Signed(RoleInfo role) =>
        role.Game.Counters.GetValueOrDefault(SignKey) > 0;

    /// <summary>判断配置里是否存在该层。</summary>
    /// <param name="config">固定客户端配置。</param><param name="layer">层数。</param>
    /// <returns>存在为真。</returns>
    internal static bool HasLayer(GameConfig config, int layer) =>
        layer > 0 && config.Table(Table).TryGetProperty(
            layer.ToString(CultureInfo.InvariantCulture), out _);

    /// <summary>按副本号找到层配置，并校验怪物确实为该层 BOSS。</summary>
    /// <param name="config">固定客户端配置。</param><param name="instanceId">副本号。</param>
    /// <param name="monsterId">怪物编号。</param><param name="layer">命中的层数。</param>
    /// <param name="rewards">该层配置奖励。</param>
    /// <returns>命中该层 BOSS 时为真。</returns>
    internal static bool MatchBoss(GameConfig config, int instanceId, int monsterId,
        out int layer, out RewardInfo[] rewards)
    {
        layer = 0;
        rewards = [];
        if (instanceId <= 0 || monsterId <= 0)
            return false;
        foreach (JsonProperty entry in config.Table(Table).EnumerateObject())
        {
            if (!entry.Value.TryGetProperty("fbId", out JsonElement fbId) ||
                !fbId.TryGetInt32(out int fb) || fb != instanceId)
                continue;
            if (!entry.Value.TryGetProperty("bossId", out JsonElement boss) ||
                !boss.TryGetInt32(out int bossId) || bossId != monsterId)
                return false;
            layer = entry.Value.TryGetProperty("layer", out JsonElement lv) && lv.TryGetInt32(out int value)
                ? Math.Max(1, value) : 1;
            rewards = entry.Value.TryGetProperty("reward", out JsonElement reward)
                ? RewardHelper.Read(reward) : [];
            return true;
        }
        return false;
    }
}
