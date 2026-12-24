using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 五域争霸（客户端 FiveRegionCC，系统号 67）的本服承载口径。
/// 原版是五个区的服间混战：每轮按战力分配东西两座战场（31201/31202），
/// 场内 10 只 BOSS 被某个区占领后按 points1 记分。本服只有一个区，
/// 因此把每张图都当作本方占领的公共战场：BOSS 固定按 FiveRegionBossConfig.refreshPos 刷出、
/// 击杀按 points1 记分、bigReward 按开服天数分段真发，占领与排行都记在本方区服号上。
/// 客户端协议是 proto2 手写二进制（见 Game\Net\ProtoBody.cs），缺 required 字段会抛 ProtocolError。
/// </summary>
internal static class FiveRegionHelper
{
    /// <summary>系统号。</summary>
    public const int SystemId = 67;

    /// <summary>五域的五座战场副本，与 InstanceConfig 31201~31205 一一对应。</summary>
    public static readonly int[] FbIds = [31201, 31202, 31203, 31204, 31205];

    /// <summary>灵气道具（FiveRegionBaseConfig.spiritPowerItem）与自动回复道具。</summary>
    public const int SpiritItem = 11141;
    public const int SpiritRecoverItem = 11142;

    /// <summary>BOSS 模板号区间：31201 是 782001~782010，依次到 31205 的 782041~782050。</summary>
    public const int BossFirst = 782001;
    public const int BossLast = 782050;

    /// <summary>活动积分（跨轮累计）。</summary>
    public const string ScoreKey = "fr:score";
    /// <summary>本轮是否已报名。</summary>
    public const string SignUpKey = "fr:signup";
    /// <summary>灵气值。</summary>
    public const string SpiritualKey = "fr:spiritual";
    /// <summary>积分奖励领取位图（旧口径：1&lt;&lt;(index-1)，仅作兼容读取）。</summary>
    public const string RewardKey = "fr:reward";
    /// <summary>
    /// 积分奖励领取位图（新口径：1&lt;&lt;index）。客户端 updatePointAwardGotMap 用的是
    /// <c>bitIsOne(rewardMark, 档位号)</c>，档位号从 1 起，所以第 n 档必须落在第 n 位。
    /// 旧键写的是第 n-1 位，读的时候统一左移一位并进来，避免已领的档位被判成未领而反复请求。
    /// </summary>
    public const string RewardKeyV2 = "fr:reward2";
    /// <summary>免费灵气领取次数。</summary>
    public const string FreeKey = "fr:free";
    /// <summary>客户端引导位（67/8 上报）。</summary>
    public const string ClientMarkKey = "fr:clientmark";
    /// <summary>当日引导位（67/16 上报）。</summary>
    public const string DayMarkKey = "fr:daymark";
    /// <summary>礼包购买次数（67 面板的限购口径）。</summary>
    public const string GiftKey = "fr:gift";
    /// <summary>最近一轮已结算占图奖励的轮次，避免同一轮重复领取。</summary>
    public const string BoxRoundKey = "fr:box-round";

    /// <summary>每轮比赛开始的整点（FiveRegionBaseConfig.matchStartTime）。</summary>
    private static readonly int[] MatchHours = [12, 16, 21];

    /// <summary>该副本号是否属于五域战场。</summary>
    /// <param name="instanceId">副本号。</param>
    /// <returns>属于五域返回 true。</returns>
    public static bool IsMap(int instanceId) => instanceId is >= 31201 and <= 31205;

    /// <summary>战场副本对应的场景号（31201 → 31101）。</summary>
    /// <param name="fbId">战场副本号。</param>
    /// <returns>场景号。</returns>
    public static int SceneOf(int fbId) => fbId - 100;

    /// <summary>BOSS 模板号属于五域。</summary>
    /// <param name="monsterId">怪物模板号。</param>
    /// <returns>属于五域返回 true。</returns>
    public static bool IsBoss(int monsterId) => monsterId is >= BossFirst and <= BossLast;

    /// <summary>BOSS 所在的战场副本号。</summary>
    /// <param name="monsterId">怪物模板号。</param>
    /// <returns>副本号；非五域 BOSS 返回 0。</returns>
    public static int FbOfBoss(int monsterId) =>
        IsBoss(monsterId) ? 31201 + (monsterId - BossFirst) / 10 : 0;

    /// <summary>计数器取值。</summary>
    /// <param name="role">角色快照。</param><param name="key">计数键。</param>
    /// <returns>当前值，缺失为 0。</returns>
    public static int Count(RoleInfo role, string key) => role.Game.Counters.GetValueOrDefault(key);

    /// <summary>五域灵力上限（FiveRegionBaseConfig.maxSpiritPower，配表为 700）。</summary>
    /// <param name="config">固定配置。</param>
    /// <returns>上限值；配表缺失时按 700。</returns>
    public static int MaxSpiritual(GameConfig config) =>
        config.Table("FiveRegionBaseConfig").TryGetProperty("maxSpiritPower", out JsonElement max) &&
        max.TryGetInt32(out int value) && value > 0 ? value : 700;

    /// <summary>
    /// 增加灵力（「真灵宝瓶」11142 的 useType=91 效果），超过上限的部分直接丢弃。
    /// 客户端红点用 showYellowRp：灵力已满时不再提示可使用，与这里截断语义一致。
    /// </summary>
    /// <param name="role">角色快照。</param><param name="config">固定配置。</param>
    /// <param name="amount">本次想增加的灵力点。</param>
    /// <returns>实际增加的点数。</returns>
    public static int AddSpiritual(RoleInfo role, GameConfig config, int amount)
    {
        if (amount <= 0)
            return 0;
        int max = MaxSpiritual(config);
        int current = Math.Clamp(Count(role, SpiritualKey), 0, max);
        int next = Math.Min(max, current + amount);
        role.Game.Counters[SpiritualKey] = next;
        return next - current;
    }

    /// <summary>本轮轮次：按开服天数×每日三场推进，最少为 1，最多 3。</summary>
    /// <param name="role">角色快照。</param>
    /// <returns>1~3 的轮次。</returns>
    public static int Round(RoleInfo role)
    {
        int day = Math.Max(1, role.PersonalOpenDay);
        return Math.Clamp((day - 1) % 3 + 1, 1, 3);
    }

    /// <summary>
    /// 该场景的 BOSS 刷新点：按 FiveRegionBossConfig 的 refreshPos 固定坐标各刷一只。
    /// 原服由跨服进程按轮次创建，本服在第一次进图时幂等注入，复生时间取 180 秒。
    /// </summary>
    /// <param name="config">固定配置。</param><param name="fbId">战场副本号。</param>
    /// <returns>刷新点列表；配置缺失时为空。</returns>
    public static List<MonsterSpawn> Spawns(GameConfig config, int fbId)
    {
        List<MonsterSpawn> list = [];
        if (!config.TryEntry("FiveRegionBossConfig", fbId,
                out JsonElement zone) || zone.ValueKind != JsonValueKind.Object)
            return list;
        foreach (JsonProperty boss in zone.EnumerateObject())
        {
            if (!int.TryParse(boss.Name, out int monsterId) || boss.Value.ValueKind != JsonValueKind.Object)
                continue;
            if (!boss.Value.TryGetProperty("refreshPos", out JsonElement pos) ||
                pos.ValueKind != JsonValueKind.Array || pos.GetArrayLength() < 2)
                continue;
            int x = pos[0].GetInt32(), y = pos[1].GetInt32();
            list.Add(new MonsterSpawn(monsterId, x, y, 0)
            {
                Key = SpawnKey(fbId, monsterId),
                Source = "FiveRegionBossConfig/refreshPos",
                SourceKind = "client-config",
                Count = 1,
                RespawnSeconds = 180
            });
        }
        return list;
    }

    /// <summary>刷新点稳定键。</summary>
    /// <param name="fbId">战场副本号。</param><param name="monsterId">怪物模板号。</param>
    /// <returns>键。</returns>
    public static string SpawnKey(int fbId, int monsterId) =>
        "fr:" + fbId.ToString(CultureInfo.InvariantCulture) + ":" +
        monsterId.ToString(CultureInfo.InvariantCulture);

    /// <summary>击杀该 BOSS 记的对抗积分（FiveRegionBossConfig.points1）。</summary>
    /// <param name="config">固定配置。</param><param name="fbId">战场副本号。</param><param name="monsterId">怪物模板号。</param>
    /// <returns>积分，缺失为 0。</returns>
    public static int Points(GameConfig config, int fbId, int monsterId) =>
        Node(config, fbId, monsterId) is { } node && node.TryGetProperty("points1", out JsonElement value) &&
        value.ValueKind == JsonValueKind.Number ? value.GetInt32() : 0;

    /// <summary>击杀大 BOSS 的掉落大奖，按开服天数选分段（bigReward.openDay）。</summary>
    /// <param name="config">固定配置。</param><param name="fbId">战场副本号。</param>
    /// <param name="monsterId">怪物模板号。</param><param name="openDay">角色开服天数。</param>
    /// <returns>奖励列表，缺失时为空。</returns>
    public static IReadOnlyList<RewardInfo> BossRewards(GameConfig config, int fbId, int monsterId, int openDay) =>
        Node(config, fbId, monsterId) is { } node &&
        node.TryGetProperty("bigReward", out JsonElement segments)
            ? PickByOpenDay(segments, openDay)
            : [];

    /// <summary>积分档奖励（FiveRegionPointsConfig.index.regionType）。</summary>
    /// <param name="config">固定配置。</param><param name="index">1-based 档位号。</param><param name="openDay">角色开服天数。</param>
    /// <returns>奖励列表；档位不存在时为空。</returns>
    public static IReadOnlyList<RewardInfo> PointRewards(GameConfig config, int index, int openDay)
    {
        if (!config.TryEntry("FiveRegionPointsConfig", index,
                out JsonElement tier) || tier.ValueKind != JsonValueKind.Object ||
            !tier.TryGetProperty("regionType", out JsonElement segments))
            return [];
        return PickByOpenDay(segments, openDay);
    }

    /// <summary>
    /// 积分档领取位图的统一读法：客户端按 bit(n) 判断第 n 档是否已领，
    /// 旧键 fr:reward 记的是 bit(n-1)，左移一位后与新键 fr:reward2 并起来使用。
    /// </summary>
    /// <param name="role">角色快照。</param>
    /// <returns>合并后的位图。</returns>
    public static int RewardMark(RoleInfo role) =>
        (Count(role, RewardKey) << 1) | Count(role, RewardKeyV2);

    /// <summary>积分档需要的积分数（needPoints）。</summary>
    /// <param name="config">固定配置。</param><param name="index">1-based 档位号。</param>
    /// <returns>门槛积分，缺失为 int.MaxValue。</returns>
    public static int NeedPoints(GameConfig config, int index) =>
        config.TryEntry("FiveRegionPointsConfig", index,
            out JsonElement tier) && tier.ValueKind == JsonValueKind.Object &&
        tier.TryGetProperty("needPoints", out JsonElement value) && value.ValueKind == JsonValueKind.Number
            ? value.GetInt32() : int.MaxValue;

    /// <summary>占领单座战场的本轮结算奖励（FiveRegionFuBenConfig.regionReward）。</summary>
    /// <param name="config">固定配置。</param><param name="fbId">战场副本号。</param><param name="openDay">角色开服天数。</param>
    /// <returns>奖励列表，缺失时为空。</returns>
    public static IReadOnlyList<RewardInfo> RegionRewards(GameConfig config, int fbId, int openDay) =>
        config.TryEntry("FiveRegionFuBenConfig", fbId,
            out JsonElement zone) && zone.ValueKind == JsonValueKind.Object &&
        zone.TryGetProperty("regionReward", out JsonElement segments)
            ? PickByOpenDay(segments, openDay)
            : [];

    /// <summary>积分档总数。</summary>
    /// <param name="config">固定配置。</param>
    /// <returns>档位数量。</returns>
    public static int PointTierCount(GameConfig config) =>
        config.Table("FiveRegionPointsConfig").EnumerateObject().Count();

    /// <summary>按开服天数在 openDay 分段里挑一组奖励。</summary>
    /// <param name="segments">带 openDay 的分段数组。</param>
    /// <param name="openDay">角色开服天数。</param>
    /// <returns>命中的奖励；都不命中时取第一段非空。</returns>
    private static IReadOnlyList<RewardInfo> PickByOpenDay(JsonElement segments, int openDay)
    {
        if (segments.ValueKind != JsonValueKind.Array)
            return [];
        JsonElement fallback = default;
        bool hasFallback = false;
        foreach (JsonElement segment in segments.EnumerateArray())
        {
            if (segment.ValueKind != JsonValueKind.Object ||
                !segment.TryGetProperty("rewards", out JsonElement rewards) ||
                rewards.ValueKind != JsonValueKind.Array)
                continue;
            if (!hasFallback) { fallback = rewards; hasFallback = true; }
            if (!segment.TryGetProperty("openDay", out JsonElement range) ||
                range.ValueKind != JsonValueKind.Array || range.GetArrayLength() < 2)
                continue;
            if (openDay >= range[0].GetInt32() && openDay <= range[1].GetInt32())
                return RewardHelper.Read(rewards);
        }
        return hasFallback ? RewardHelper.Read(fallback) : [];
    }

    /// <summary>取某个 BOSS 的配置节点。</summary>
    /// <param name="config">固定配置。</param><param name="fbId">战场副本号。</param><param name="monsterId">怪物模板号。</param>
    /// <returns>配置节点；缺失为 null。</returns>
    private static JsonElement? Node(GameConfig config, int fbId, int monsterId)
    {
        if (!config.TryEntry("FiveRegionBossConfig", fbId,
                out JsonElement zone) || zone.ValueKind != JsonValueKind.Object ||
            !zone.TryGetProperty(monsterId.ToString(CultureInfo.InvariantCulture), out JsonElement node) ||
            node.ValueKind != JsonValueKind.Object)
            return null;
        return node;
    }

    /// <summary>67/1 s2cFRZoneInfo：报名列表、报名标记、报名截止时刻与阶段开关。</summary>
    /// <param name="role">角色快照。</param><param name="settings">服务端设置（区服号与区服名）。</param>
    /// <param name="signed">本轮是否已报名。</param><param name="closeTime">报名截止时刻（秒）。</param>
    /// <returns>正文。</returns>
    public static byte[] ZoneInfoPacket(RoleInfo role, ServerSettings settings, bool signed, double closeTime)
    {
        List<byte> body = [];
        List<byte> server = [];
        ProtoBody.WriteString(server, 1, settings.ServerName);
        ProtoBody.WriteDouble(server, 2, RoleAttrHelper.GetPower(role));
        ProtoBody.WriteInt32(server, 3, 1);
        ProtoBody.WriteInt32(server, 4, settings.ServerId);
        ProtoBody.WriteInt32(server, 5, 0);
        ProtoBody.WriteMessage(body, 1, [.. server]);
        ProtoBody.WriteBool(body, 2, signed);
        ProtoBody.WriteDouble(body, 3, closeTime);
        ProtoBody.WriteBool(body, 4, signed);
        return [.. body];
    }

    /// <summary>67/17 s2cFRBaseInfo：礼包/免费灵气时间窗与阶段状态。</summary>
    /// <param name="settings">服务端设置。</param>
    /// <param name="round">当前轮次。</param><param name="open">是否处于开战阶段。</param>
    /// <returns>正文。</returns>
    public static byte[] BaseInfoPacket(ServerSettings settings, int round, bool open)
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        List<byte> body = [];
        ProtoBody.WriteDouble(body, 1, Math.Max(0, settings.OpenTime.ToUnixTimeSeconds()));
        ProtoBody.WriteDouble(body, 2, now + 86400);
        ProtoBody.WriteDouble(body, 3, 0);
        ProtoBody.WriteDouble(body, 4, now + 86400);
        ProtoBody.WriteBool(body, 5, open);
        ProtoBody.WriteInt32(body, 6, 1);
        ProtoBody.WriteInt32(body, 7, round);
        return [.. body];
    }

    /// <summary>67/4 s2cFRPalyerInfo：灵气、积分、领奖位图与各种限购计数。</summary>
    /// <param name="role">角色快照。</param><param name="round">当前轮次。</param><param name="boxMark">已领占图奖励的位图。</param>
    /// <returns>正文。</returns>
    public static byte[] PlayerInfoPacket(RoleInfo role, int round, int boxMark)
    {
        List<byte> body = [];
        ProtoBody.WriteInt32(body, 1, Count(role, SpiritualKey));
        ProtoBody.WriteInt32(body, 2, Count(role, ScoreKey));
        ProtoBody.WriteInt32(body, 3, RewardMark(role));
        ProtoBody.WriteInt32(body, 4, Count(role, GiftKey));
        ProtoBody.WriteInt32(body, 5, Count(role, FreeKey));
        ProtoBody.WriteInt32(body, 6, Count(role, ClientMarkKey));
        ProtoBody.WriteInt32(body, 8, Count(role, DayMarkKey));
        if (boxMark != 0)
        {
            List<byte> pair = [];
            ProtoBody.WriteInt32(pair, 1, round);
            ProtoBody.WriteInt32(pair, 2, boxMark);
            ProtoBody.WriteMessage(body, 7, [.. pair]);
        }
        return [.. body];
    }

    /// <summary>67/3 s2cFBSceneData：按战场汇总存活 BOSS、归属与比分。</summary>
    /// <param name="scenes">各战场的快照。</param>
    /// <returns>正文。</returns>
    public static byte[] SceneDataPacket(IReadOnlyList<FiveRegionScene> scenes)
    {
        List<byte> group = [];
        ProtoBody.WriteInt32(group, 1, 1);
        foreach (FiveRegionScene scene in scenes)
            ProtoBody.WriteMessage(group, 2, ScenePacket(scene));
        List<byte> body = [];
        ProtoBody.WriteMessage(body, 1, [.. group]);
        return [.. body];
    }

    /// <summary>单个战场的场景消息。</summary>
    /// <param name="scene">战场快照。</param>
    /// <returns>正文。</returns>
    public static byte[] ScenePacket(FiveRegionScene scene)
    {
        List<byte> body = [];
        ProtoBody.WriteInt32(body, 1, scene.FbId);
        ProtoBody.WriteInt32(body, 2, scene.LiveMonster);
        ProtoBody.WriteDouble(body, 3, scene.BelongSid);
        ProtoBody.WriteString(body, 4, scene.BelongName);
        foreach (FiveRegionServerRow row in scene.Players)
        {
            List<byte> pair = [];
            ProtoBody.WriteInt32(pair, 1, row.Sid);
            ProtoBody.WriteInt32(pair, 2, row.Value);
            ProtoBody.WriteMessage(body, 5, [.. pair]);
        }
        foreach (FiveRegionMonsterRow row in scene.Monsters)
        {
            List<byte> mon = [];
            ProtoBody.WriteInt32(mon, 1, row.MonsterId);
            ProtoBody.WriteBool(mon, 2, row.Alive);
            ProtoBody.WriteDouble(mon, 3, row.CreateTime);
            ProtoBody.WriteDouble(mon, 4, row.Aid);
            ProtoBody.WriteString(mon, 5, row.ActorName);
            ProtoBody.WriteInt32(mon, 6, row.Sid);
            ProtoBody.WriteString(mon, 7, row.ServerName);
            ProtoBody.WriteMessage(body, 6, [.. mon]);
        }
        foreach (FiveRegionServerRow row in scene.Scores)
        {
            List<byte> score = [];
            ProtoBody.WriteInt32(score, 1, row.Sid);
            ProtoBody.WriteString(score, 2, row.Name);
            ProtoBody.WriteInt32(score, 3, row.Value);
            ProtoBody.WriteMessage(body, 7, [.. score]);
        }
        ProtoBody.WriteBool(body, 8, scene.Occupy);
        return [.. body];
    }

    /// <summary>67/6 s2cFRZoneTopMapIfno：五个战区的区服分布与当前轮次。</summary>
    /// <param name="settings">服务端设置。</param><param name="round">当前轮次。</param><param name="score">本方比分。</param>
    /// <returns>正文。</returns>
    public static byte[] TopMapPacket(ServerSettings settings, int round, int score)
    {
        List<byte> body = [];
        // 单区自成一档：五个战区都把本方区服列在第一位，客户端据此得到 myInitScene=allocFbId[0]=31201。
        for (int level = 1; level <= 5; level++)
        {
            List<byte> zone = [];
            ProtoBody.WriteInt32(zone, 1, level);
            List<byte> server = [];
            ProtoBody.WriteInt32(server, 1, settings.ServerId);
            ProtoBody.WriteString(server, 2, settings.ServerName);
            ProtoBody.WriteInt32(server, 3, score);
            ProtoBody.WriteInt32(server, 4, 0);
            ProtoBody.WriteMessage(zone, 2, [.. server]);
            ProtoBody.WriteInt32(zone, 3, level == 1 ? settings.ServerId : 0);
            ProtoBody.WriteMessage(body, 1, [.. zone]);
        }
        ProtoBody.WriteInt32(body, 2, round);
        return [.. body];
    }

    /// <summary>67/14 s2cFRFbMon：某战场里还活着的 BOSS 模板号。</summary>
    /// <param name="fbId">战场副本号。</param><param name="alive">存活 BOSS 列表。</param>
    /// <returns>正文。</returns>
    public static byte[] FbMonPacket(int fbId, IReadOnlyList<int> alive)
    {
        List<byte> body = [];
        foreach (int monsterId in alive)
            ProtoBody.WriteInt32(body, 1, monsterId);
        ProtoBody.WriteInt32(body, 2, fbId);
        return [.. body];
    }

    /// <summary>67/11 s2cFRMonsterHp：场内 BOSS 的血量百分比。</summary>
    /// <param name="rows">(fbId, monId, hp, maxHp)。</param>
    /// <returns>正文。</returns>
    public static byte[] MonsterHpPacket(IReadOnlyList<(int FbId, int MonsterId, double Hp, double MaxHp)> rows)
    {
        List<byte> body = [];
        foreach ((int fbId, int monsterId, double hp, double maxHp) in rows)
        {
            List<byte> row = [];
            ProtoBody.WriteInt32(row, 1, fbId);
            ProtoBody.WriteInt32(row, 2, monsterId);
            ProtoBody.WriteDouble(row, 3, hp);
            ProtoBody.WriteDouble(row, 4, maxHp);
            ProtoBody.WriteMessage(body, 1, [.. row]);
        }
        return [.. body];
    }

    /// <summary>67/7 s2cFRMonDiePanel：BOSS 被击杀的结算弹窗。</summary>
    /// <param name="settings">服务端设置。</param><param name="fbId">战场副本号。</param><param name="monsterId">BOSS 模板号。</param>
    /// <param name="actorName">最后一击角色名。</param><param name="rewards">发放的奖励。</param>
    /// <returns>正文。</returns>
    public static byte[] DiePanelPacket(ServerSettings settings, int fbId, int monsterId,
        string actorName, IReadOnlyList<RewardInfo> rewards)
    {
        List<byte> body = [];
        ProtoBody.WriteString(body, 1, settings.ServerName);
        ProtoBody.WriteInt32(body, 2, settings.ServerId);
        ProtoBody.WriteString(body, 3, actorName);
        ProtoBody.WriteInt32(body, 4, 1);
        foreach (RewardInfo reward in rewards)
        {
            List<byte> item = [];
            ProtoBody.WriteInt32(item, 1, reward.Type);
            ProtoBody.WriteInt32(item, 2, reward.Id);
            ProtoBody.WriteInt32(item, 3, (int)Math.Clamp(reward.Count, 0, int.MaxValue));
            ProtoBody.WriteMessage(body, 5, [.. item]);
        }
        ProtoBody.WriteInt32(body, 6, monsterId);
        ProtoBody.WriteInt32(body, 7, fbId);
        return [.. body];
    }
}

/// <summary>五域战场里一行区服数据（人数或比分）。</summary>
/// <param name="Sid">区服号。</param><param name="Name">区服名。</param><param name="Value">人数或比分。</param>
internal sealed record FiveRegionServerRow(int Sid, string Name, int Value);

/// <summary>五域战场里一只 BOSS 的存活状态。</summary>
/// <param name="MonsterId">模板号。</param><param name="Alive">是否存活。</param>
/// <param name="CreateTime">生成时刻（秒）。</param><param name="Aid">归属角色。</param>
/// <param name="ActorName">归属角色名。</param><param name="Sid">区服号。</param><param name="ServerName">区服名。</param>
internal sealed record FiveRegionMonsterRow(int MonsterId, bool Alive, double CreateTime, double Aid,
    string ActorName, int Sid, string ServerName);

/// <summary>一座五域战场的快照，供 67/3 编码使用。</summary>
/// <param name="FbId">战场副本号。</param><param name="LiveMonster">存活 BOSS 数。</param>
/// <param name="BelongSid">占领区服；0 表示无人占领。</param><param name="BelongName">占领区服名。</param>
/// <param name="Occupy">本方是否占领。</param><param name="Players">各服在场人数。</param>
/// <param name="Monsters">BOSS 状态。</param><param name="Scores">各服比分。</param>
internal sealed record FiveRegionScene(int FbId, int LiveMonster, int BelongSid, string BelongName, bool Occupy,
    IReadOnlyList<FiveRegionServerRow> Players, IReadOnlyList<FiveRegionMonsterRow> Monsters,
    IReadOnlyList<FiveRegionServerRow> Scores);
