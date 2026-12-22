using System.Buffers.Binary;
using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 沙城一族（客户端 GuildCrossBattleCC / GuildCrossBattleNewCC，系统号 130 = PackageID.GuildCrossBattle）。
/// 原版是跨服八区一起攻沙：报名→进「跨服盟重」的 206001 战场打皇旗与守卫刷积分→按 GuildCrossBattleReachConfig
/// 分档领奖，另有捐献榜由「开启捐沙」解锁。本服只有一个区，服务端此前对 130 零注册，面板一开就空，
/// 战场也进不去。这里按单区口径把它做成可实战：
/// 报名后直接送进 210009/206001，战场内刷出皇旗(343001)与弓箭守卫(343004)，击杀按 GuildCrossBaseConfig.monsterPoint
/// 计分，分数进角色存档，可领 130/15 的积分档奖励；捐献榜 130/41 与「开启捐沙」130/42、捐献 130/43 一并落地。
/// 正文分两类：21/9/14/15/16/4/13 是客户端自定义二进制，41/42/43/44 是 Protobuf。
/// </summary>
public sealed partial class NetworkEngine
{
    /// <summary>PackageID.GuildCrossBattle：沙城争霸 + 沙城捐献。</summary>
    private const byte GuildCrossBattleSystemId = 130;

    /// <summary>战场副本与场景：InstanceConfig 210009「跨服盟重」的唯一场景。</summary>
    private const int GuildCrossBattleFbId = 210009;
    private const int GuildCrossBattleSceneId = 206001;

    /// <summary>战场落点与皇旗坐标，均取自 GuildCrossBaseConfig.enterPos / field.pos。</summary>
    private const int GuildCrossBattleEnterX = 617;
    private const int GuildCrossBattleEnterY = 269;
    private const int GuildCrossBattleFlagX = 629;
    private const int GuildCrossBattleFlagY = 283;

    /// <summary>皇旗与弓箭守卫的怪物编号（GuildCrossBaseConfig.field.monId 与 monsterPoint 的键）。</summary>
    private const int GuildCrossBattleFlagMonster = 343001;
    private const int GuildCrossBattleGuardMonster = 343004;
    private const int GuildCrossBattleTaoistMonster = 343002;
    private const int GuildCrossBattleMageMonster = 343003;

    /// <summary>个人积分与捐献累计的存档键。</summary>
    private const string GuildCrossBattleScoreKey = "gcb:score";
    private const string GuildCrossBattleClaimKey = "gcb:claim";
    private const string GuildCrossBattleDonateKey = "gcb:donate";
    private const string GuildCrossBattleActiveKey = "gcb:active";

    /// <summary>绑定沙城一族的全部入口。</summary>
    private void RegisterGuildCrossBattleHandlers()
    {
        // 报名并进战场：GuildCrossBattleCC.sendJoinGuildCross = sendBaseProto(3)。
        RegisterBinary(GuildCrossBattleSystemId, 3, JoinGuildCrossBattleAsync);
        RegisterBinary(GuildCrossBattleSystemId, 4, SendGuildCrossDailyAsync);
        RegisterBinary(GuildCrossBattleSystemId, 13, SendGuildCrossCityAsync);
        RegisterBinary(GuildCrossBattleSystemId, 14, SendGuildCrossProvisionAsync);
        RegisterBinary(GuildCrossBattleSystemId, 15, ClaimGuildCrossPersonScoreAsync);
        RegisterBinary(GuildCrossBattleSystemId, 16, ClaimGuildCrossGuildScoreAsync);
        RegisterBinary(GuildCrossBattleSystemId, 21, SendGuildCrossRankAsync);
        RegisterBinary(GuildCrossBattleSystemId, 41, SendGuildCrossDonateRankAsync);
        RegisterBinary(GuildCrossBattleSystemId, 42, ActivateGuildCrossDonateAsync);
        RegisterBinary(GuildCrossBattleSystemId, 43, DonateGuildCrossAsync);
        RegisterBinary(GuildCrossBattleSystemId, 44, SendGuildCrossAllocAsync);
        // 战场内点位传送：GuildCrossNpcWin / 各面板按钮 → GuildCrossBattleNewCC.sendGotoPos = sendInts(37, type)。
        RegisterBinary(GuildCrossBattleSystemId, 37, GotoGuildCrossPosAsync);
        // 旗状态回报：130/38 是客户端上报是否在城内区域，服务端回 40 让旗与按钮状态同步。
        RegisterBinary(GuildCrossBattleSystemId, 38, SendGuildCrossFlagAsync);
        // 新版面板（GuildCrossBattleNewCC）：25 是「进入沙城」按钮，28 拉个人积分与领奖状态。
        RegisterBinary(GuildCrossBattleSystemId, 25, EnterGuildCrossBattleNewAsync);
        RegisterBinary(GuildCrossBattleSystemId, 28, SendGuildCrossNewScoreAsync);
        // 130/27 战场双方信息：单区无对手，给一个空行（行会编号0、空名、安全时间0、两个标志0）。
        RegisterBinary(GuildCrossBattleSystemId, 27, (session, _) =>
        {
            using GameByteWriter writer = new();
            writer.Double(0);
            writer.String(string.Empty);
            writer.Int(0);
            writer.Int(0);
            writer.Int(0);
            return SendAsync(session, GuildCrossBattleSystemId, 27, writer.ToArray());
        });
        RegisterBinary(GuildCrossBattleSystemId, 36, (session, _) => SendAsync(session,
            GuildCrossBattleSystemId, 36, CrossPlayHelper.Ints(1)));
    }

    /// <summary>
    /// 新版面板「进入沙城」（130/25）：先回 <see cref="GuildCrossBattleNewCC"/> 要的战场基础信息，
    /// 再把人送进 210009/206001 的皇宫中心，解决点进入没反应、皇宫进不去的问题。
    /// </summary>
    /// <param name="session">当前会话。</param>
    /// <param name="body">130/25 正文（空）。</param>
    /// <returns>入图与回推完成的任务。</returns>
    private async Task EnterGuildCrossBattleNewAsync(ClientSession session, byte[] body)
    {
        RoleInfo role = roles.Get(session);
        await SendGuildCrossBaseInfoAsync(session);
        SceneInfo target = config.GetMap(GuildCrossBattleFbId, GuildCrossBattleSceneId);
        EnsureGuildCrossBattleSpawns(target, config);
        (int x, int y) = StepHallPoint(config);
        UIMessage.SendLogger($"沙城争霸：130/25 进入沙城（当前副本{role.InstanceId}），落点 {x},{y}。");
        if (role.InstanceId != GuildCrossBattleFbId || role.MapId != GuildCrossBattleSceneId ||
            Math.Abs(role.X - x) > 2 || Math.Abs(role.Y - y) > 2)
            await TransferSceneAsync(session, target, false, (x, y));
        await SendGuildCrossNewScoreAsync(session, []);
    }

    /// <summary>战场基础信息（130/25 的响应体）：分数、领奖位、开启状态、行会名与旗色都按单区给真实值。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>130/25 发送完成的任务。</returns>
    private Task SendGuildCrossBaseInfoAsync(ClientSession session)
    {
        RoleInfo role = roles.Get(session);
        long score = role.Game.Counters.GetValueOrDefault(GuildCrossBattleScoreKey);
        int clamp = score > int.MaxValue ? int.MaxValue : (int)score;
        int claimed = (int)role.Game.Counters.GetValueOrDefault(GuildCrossBattleClaimKey);
        int openUntil = (int)(DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 1800);
        using GameByteWriter writer = new();
        writer.Int(clamp);
        writer.Int(claimed);
        writer.Int(1);
        writer.Int(openUntil);
        writer.Int(1);
        writer.Int(1);
        writer.Double(role.Game.Guild.GuildId);
        writer.String(role.Game.Guild.GuildName ?? string.Empty);
        // 旗色三件套：背景、颜色、图标，单区统一给 0。
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        // 参战成员表与积分表：单区就一个人，不额外伪造成员。
        writer.Int(0);
        writer.Int(0);
        return SendAsync(session, GuildCrossBattleSystemId, 25, writer.ToArray());
    }

    /// <summary>新版个人积分（130/28）：分数与已领位图。</summary>
    /// <param name="session">当前会话。</param>
    /// <param name="body">130/28 正文。</param>
    /// <returns>130/28 发送完成的任务。</returns>
    private Task SendGuildCrossNewScoreAsync(ClientSession session, byte[] body)
    {
        RoleInfo role = roles.Get(session);
        long score = role.Game.Counters.GetValueOrDefault(GuildCrossBattleScoreKey);
        int clamp = score > int.MaxValue ? int.MaxValue : (int)score;
        int claimed = (int)role.Game.Counters.GetValueOrDefault(GuildCrossBattleClaimKey);
        return SendAsync(session, GuildCrossBattleSystemId, 28, CrossPlayHelper.Ints(clamp, claimed));
    }

    /// <summary>
    /// 战场内点位传送（130/37）：类型取自 GuildCrossEnterType——1 主入口、2 城门、3 复活点、4 左侧、5 右侧。
    /// 坐标全部读 GuildCrossBaseConfig 的 enterPos / areaPos / rebornPos，和客户端画在同一张 210009/206001 上。
    /// </summary>
    /// <param name="session">当前会话。</param>
    /// <param name="body">130/37 正文：4 字节小端传送类型。</param>
    /// <returns>入图与状态回推完成的任务。</returns>
    private async Task GotoGuildCrossPosAsync(ClientSession session, byte[] body)
    {
        RoleInfo role = roles.Get(session);
        int type = body.Length >= 4 ? BinaryPrimitives.ReadInt32LittleEndian(body) : 1;
        (int x, int y) = GuildCrossTeleportPoint(type);
        SceneInfo target = config.GetMap(GuildCrossBattleFbId, GuildCrossBattleSceneId);
        EnsureGuildCrossBattleSpawns(target, config);
        if (!target.IsWalkable(x, y))
            (x, y) = MapEntryHelper.RandomEntry(target);
        UIMessage.SendLogger($"沙城争霸：{role.Name} 点位传送 type={type} → {x},{y}。");
        await TransferSceneAsync(session, target, false, (x, y));
        await SendGuildCrossFlagAsync(session, []);
    }

    /// <summary>按传送类型取坐标：读不到配置就退回 enterPos，绝不让按钮点了没反应。</summary>
    /// <param name="type">GuildCrossEnterType：1 主入口 / 2 城门 / 3 复活点 / 4 左侧 / 5 右侧。</param>
    /// <returns>目标坐标。</returns>
    private (int X, int Y) GuildCrossTeleportPoint(int type)
    {
        JsonElement baseConfig = config.Table("GuildCrossBaseConfig");
        int x = GuildCrossBattleEnterX, y = GuildCrossBattleEnterY;
        switch (type)
        {
            case 3 when baseConfig.TryGetProperty("rebornPos", out JsonElement reborn) &&
                        reborn.ValueKind == JsonValueKind.Array && reborn.GetArrayLength() >= 3:
                // rebornPos = [场景, X, Y]
                x = reborn[1].GetInt32();
                y = reborn[2].GetInt32();
                break;
            case 2 or 4 or 5 when baseConfig.TryGetProperty("areaPos", out JsonElement area) &&
                                   area.ValueKind == JsonValueKind.Array:
                // areaPos 四点按「下、左、上、右」排列：城门=下，左侧=左，右侧=右。
                int index = type == 2 ? 0 : type == 4 ? 1 : 3;
                if (area.GetArrayLength() > index)
                {
                    x = area[index].GetProperty("posX").GetInt32();
                    y = area[index].GetProperty("posY").GetInt32();
                }
                break;
            default:
                if (baseConfig.TryGetProperty("enterPos", out JsonElement enter) &&
                    enter.ValueKind == JsonValueKind.Array && enter.GetArrayLength() >= 2)
                {
                    x = enter[0].GetInt32();
                    y = enter[1].GetInt32();
                }
                break;
        }
        return (x, y);
    }

    /// <summary>旗状态（130/40）：1 表示已在城内区域，客户端据此切换皇旗与按钮。</summary>
    /// <param name="session">当前会话。</param>
    /// <param name="body">130/38 正文：客户端上报的 0/1。</param>
    /// <returns>130/40 发送完成的任务。</returns>
    private Task SendGuildCrossFlagAsync(ClientSession session, byte[] body)
    {
        int inArea = body.Length >= 4 ? BinaryPrimitives.ReadInt32LittleEndian(body) : 0;
        return SendAsync(session, GuildCrossBattleSystemId, 40, CrossPlayHelper.Ints(inArea));
    }

    /// <summary>
    /// 报名参加沙城争霸：不设跨服门槛，报名即把人送进战场，并确保战场里已经刷出皇旗与守卫。
    /// </summary>
    /// <param name="session">当前会话。</param>
    /// <param name="body">130/3 正文（客户端只发消息号，无字段）。</param>
    /// <returns>入图与状态回推完成的任务。</returns>
    private async Task JoinGuildCrossBattleAsync(ClientSession session, byte[] body)
    {
        RoleInfo role = roles.Get(session);
        SceneInfo target = config.GetMap(GuildCrossBattleFbId, GuildCrossBattleSceneId);
        EnsureGuildCrossBattleSpawns(target, config);
        UIMessage.SendLogger($"沙城争霸：收到 130/3 报名，把 {role.Name} 送进 {GuildCrossBattleFbId}/{GuildCrossBattleSceneId}。");
        await TransferSceneAsync(session, target, false, (GuildCrossBattleEnterX, GuildCrossBattleEnterY));
        await SendGuildCrossScoreAsync(session);
        await SendGuildCrossRankAsync(session, []);
    }

    /// <summary>
    /// 战场刷怪：原服只在这一张图上刷一面皇旗和一圈弓箭守卫，本服照同口径补出来。
    /// 守卫与宫廷道士/法师全部按 GuildCrossBaseConfig.randomTransPos 的城内散点落地，
    /// 不再整图随机，避免「怪没刷在沙城里」。已刷过（gcb: 前缀存在）就只补缺的种类。
    /// </summary>
    /// <param name="map">210009/206001 场景。</param>
    /// <param name="config">固定配置，用于取城内散点。</param>
    /// <returns>本次补上的刷新点数量。</returns>
    private static int EnsureGuildCrossBattleSpawns(SceneInfo map, GameConfig config)
    {
        List<(int X, int Y)> spots = GuildCrossCitySpots(config);
        if (spots.Count == 0)
            return 0;
        bool hasFlag = map.Spawns.Any(spawn => string.Equals(spawn.Key, "gcb:flag", StringComparison.Ordinal));
        int added = 0;
        if (!hasFlag)
        {
            (int flagX, int flagY) = map.IsWalkable(GuildCrossBattleFlagX, GuildCrossBattleFlagY)
                ? (GuildCrossBattleFlagX, GuildCrossBattleFlagY)
                : spots[0];
            map.Spawns.Add(new MonsterSpawn(GuildCrossBattleFlagMonster, flagX, flagY, 0)
            {
                Key = "gcb:flag",
                Source = "GuildCrossBaseConfig/field",
                SourceKind = "client-config",
                Count = 1,
                RespawnSeconds = 60
            });
            added++;
        }
        added += AddGuildCrossCitySpawns(map, spots, GuildCrossBattleGuardMonster, "guard", 12, 30);
        // 210009 的 minMapShowIds 还列了两只宫廷守卫，这里按城内点补上，让沙城不是空城。
        added += AddGuildCrossCitySpawns(map, spots, GuildCrossBattleTaoistMonster, "taoist", 3, 45);
        added += AddGuildCrossCitySpawns(map, spots, GuildCrossBattleMageMonster, "mage", 3, 45);
        if (added > 0)
            UIMessage.SendLogger($"沙城争霸：战场补刷 {added} 个刷新点，城内散点 {spots.Count} 个。");
        return added;
    }

    /// <summary>取皇宫中心落点：GuildCrossBaseConfig.rebornPos，缺配置时退回硬编码 687,323。</summary>
    /// <param name="config">固定配置。</param>
    /// <returns>皇宫内的可通行中心坐标。</returns>
    private static (int X, int Y) StepHallPoint(GameConfig config)
    {
        JsonElement baseConfig = config.Table("GuildCrossBaseConfig");
        if (baseConfig.TryGetProperty("rebornPos", out JsonElement reborn) &&
            reborn.ValueKind == JsonValueKind.Array && reborn.GetArrayLength() >= 3)
            return (reborn[1].GetInt32(), reborn[2].GetInt32());
        return (687, 323);
    }

    /// <summary>按种类补刷指定数量，已存在的序号跳过，保证重复进入不会叠加。</summary>
    /// <param name="map">战场场景。</param>
    /// <param name="spots">城内可通行散点。</param>
    /// <param name="monsterId">怪物编号。</param>
    /// <param name="tag">刷新点键后缀。</param>
    /// <param name="count">需要存在的数量。</param>
    /// <param name="respawnSeconds">复生间隔。</param>
    /// <returns>本次补上的数量。</returns>
    private static int AddGuildCrossCitySpawns(SceneInfo map, List<(int X, int Y)> spots, int monsterId,
        string tag, int count, int respawnSeconds)
    {
        int added = 0;
        for (int index = 0; index < count; index++)
        {
            string key = $"gcb:{tag}:{index}";
            if (map.Spawns.Any(spawn => string.Equals(spawn.Key, key, StringComparison.Ordinal)))
                continue;
            (int x, int y) = spots[(index + tag.Length * 5) % spots.Count];
            map.Spawns.Add(new MonsterSpawn(monsterId, x, y, 0)
            {
                Key = key,
                Source = "GuildCrossBaseConfig/randomTransPos",
                SourceKind = "client-config",
                Count = 1,
                RespawnSeconds = respawnSeconds
            });
            added++;
        }
        return added;
    }

    /// <summary>取 GuildCrossBaseConfig.randomTransPos 里在 206001 上确实可通行的城内散点。</summary>
    /// <param name="config">固定配置。</param>
    /// <returns>城内散点集合，缺失配置时退回入口与皇宫中心。</returns>
    private static List<(int X, int Y)> GuildCrossCitySpots(GameConfig config)
    {
        List<(int X, int Y)> spots = [];
        SceneInfo? map = config.GetMap(GuildCrossBattleFbId, GuildCrossBattleSceneId);
        JsonElement points = config.Table("GuildCrossBaseConfig").TryGetProperty("randomTransPos", out JsonElement list)
            ? list : default;
        if (points.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in points.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Array || item.GetArrayLength() < 2)
                    continue;
                int x = item[0].GetInt32();
                int y = item[1].GetInt32();
                if (map is not null && !map.IsWalkable(x, y))
                    continue;
                spots.Add((x, y));
            }
        }
        if (spots.Count == 0)
            spots.Add((GuildCrossBattleEnterX, GuildCrossBattleEnterY));
        return spots;
    }

    /// <summary>
    /// 战场击杀计分：只有 210009 场景里的皇旗与守卫算分，分值取 GuildCrossBaseConfig.monsterPoint。
    /// 由 CombatAttackHandler 的真实击杀入口调用，和死亡事实同一次落库。
    /// </summary>
    /// <param name="role">击杀者角色。</param>
    /// <param name="config">固定配置。</param>
    /// <param name="instanceId">目标所在副本。</param>
    /// <param name="monsterId">被击杀怪物编号。</param>
    /// <returns>本次新增积分，非沙城战场返回 0。</returns>
    internal static int ApplyGuildCrossBattleKill(RoleInfo role, GameConfig config, int instanceId, int monsterId)
    {
        if (instanceId != GuildCrossBattleFbId)
            return 0;
        int points = GuildCrossBattleMonsterPoint(config, monsterId);
        if (points <= 0)
            return 0;
        role.Game.Counters[GuildCrossBattleScoreKey] =
            role.Game.Counters.GetValueOrDefault(GuildCrossBattleScoreKey) + points;
        return points;
    }

    /// <summary>按 GuildCrossBaseConfig.monsterPoint 取某只怪的积分，键是怪物编号的字符串形式。</summary>
    /// <param name="config">固定配置。</param>
    /// <param name="monsterId">怪物编号。</param>
    /// <returns>积分，未配置为 0。</returns>
    private static int GuildCrossBattleMonsterPoint(GameConfig config, int monsterId)
    {
        if (!config.Table("GuildCrossBaseConfig").TryGetProperty("monsterPoint", out JsonElement points))
            return 0;
        return points.TryGetProperty(monsterId.ToString(CultureInfo.InvariantCulture), out JsonElement value) &&
            value.TryGetInt32(out int parsed) ? parsed : 0;
    }

    /// <summary>个人与行会积分：分数取自归档计数，领取位图按档位序号记位。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>130/9 发送完成的任务。</returns>
    private Task SendGuildCrossScoreAsync(ClientSession session)
    {
        RoleInfo role = roles.Get(session);
        long score = role.Game.Counters.GetValueOrDefault(GuildCrossBattleScoreKey);
        int claimed = (int)role.Game.Counters.GetValueOrDefault(GuildCrossBattleClaimKey);
        int clamp = score > int.MaxValue ? int.MaxValue : (int)score;
        return SendAsync(session, GuildCrossBattleSystemId, 9, CrossPlayHelper.Ints(clamp, claimed, clamp, 0));
    }

    /// <summary>
    /// 领取个人积分档奖励（130/15）：正文是本机 4 字节小端档位序号，对应 GuildCrossBattleReachConfig 的键。
    /// </summary>
    /// <param name="session">当前会话。</param>
    /// <param name="body">130/15 正文。</param>
    /// <returns>发奖与回推完成的任务。</returns>
    private async Task ClaimGuildCrossPersonScoreAsync(ClientSession session, byte[] body)
    {
        RoleInfo role = roles.Get(session);
        if (body.Length < 4)
            throw new GameplayException("积分领奖请求不完整。");
        int index = BinaryPrimitives.ReadInt32LittleEndian(body);
        if (!config.TryEntry("GuildCrossBattleReachConfig", index, out JsonElement tier))
            throw new GameplayException("没有这一档积分奖励。");
        long score = role.Game.Counters.GetValueOrDefault(GuildCrossBattleScoreKey);
        int need = tier.TryGetProperty("score", out JsonElement scoreValue) ? scoreValue.GetInt32() : 0;
        if (score < need)
            throw new GameplayException($"战场积分不足，需要 {need} 分。");
        int claimed = (int)role.Game.Counters.GetValueOrDefault(GuildCrossBattleClaimKey);
        if ((claimed & (1 << (index - 1))) != 0)
            throw new GameplayException("这一档积分奖励已经领过了。");
        RewardInfo[] rewards = RewardHelper.Read(tier.GetProperty("rewards"));
        await CommitGameplayAsync(session, candidate =>
        {
            candidate.Game.Counters[GuildCrossBattleClaimKey] =
                candidate.Game.Counters.GetValueOrDefault(GuildCrossBattleClaimKey) | (1 << (index - 1));
            RewardHelper.Apply(candidate, config, rewards);
        });
        UIMessage.SendLogger($"沙城争霸：领取第 {index} 档积分奖励（需要 {need} 分）。");
        await SendGuildCrossScoreAsync(session);
    }

    /// <summary>行会积分档奖励：单区单角色即本会，档位与个人档位同表，领取后回推积分。</summary>
    /// <param name="session">当前会话。</param>
    /// <param name="body">130/16 正文。</param>
    /// <returns>发奖与回推完成的任务。</returns>
    private async Task ClaimGuildCrossGuildScoreAsync(ClientSession session, byte[] body)
    {
        RoleInfo role = roles.Get(session);
        if (body.Length >= 4)
        {
            int index = BinaryPrimitives.ReadInt32LittleEndian(body);
            if (config.TryEntry("GuildCrossBattleScoreRewardConfig", 1, out JsonElement table) &&
                table.TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out JsonElement tier))
            {
                RewardInfo[] rewards = RewardHelper.Read(tier.GetProperty("rewards"));
                await CommitGameplayAsync(session, candidate => RewardHelper.Apply(candidate, config, rewards));
                UIMessage.SendLogger($"沙城争霸：领取行会榜第 {index} 档奖励。");
            }
        }
        await SendGuildCrossScoreAsync(session);
    }

    /// <summary>每日奖励位：恒无，客户端按 0 档显示未领。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>130/4 发送完成的任务。</returns>
    private Task SendGuildCrossDailyAsync(ClientSession session, byte[] body) =>
        SendAsync(session, GuildCrossBattleSystemId, 4, CrossPlayHelper.Ints(0, 0));

    /// <summary>城池归属：单区无他服争夺，归属为本服本会，保护时间给配置值。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>130/13 发送完成的任务。</returns>
    private Task SendGuildCrossCityAsync(ClientSession session, byte[] body)
    {
        RoleInfo role = roles.Get(session);
        using GameByteWriter writer = new();
        writer.String(role.Game.Guild.GuildName);
        writer.Int(0);
        return SendAsync(session, GuildCrossBattleSystemId, 13, writer.ToArray());
    }

    /// <summary>捐献档位数量：未捐过就为 0，位图 0 表示没有可领档位。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>130/14 发送完成的任务。</returns>
    private Task SendGuildCrossProvisionAsync(ClientSession session, byte[] body)
    {
        RoleInfo role = roles.Get(session);
        long donate = role.Game.Counters.GetValueOrDefault(GuildCrossBattleDonateKey);
        int count = donate > int.MaxValue ? int.MaxValue : (int)donate;
        return SendAsync(session, GuildCrossBattleSystemId, 14, CrossPlayHelper.Ints(count, 0));
    }

    /// <summary>帮会争霸榜（130/21）：本服只有自己一行，名次 1，分数取战场积分。</summary>
    /// <param name="session">当前会话。</param>
    /// <param name="body">130/21 正文。</param>
    /// <returns>130/21 发送完成的任务。</returns>
    private Task SendGuildCrossRankAsync(ClientSession session, byte[] body)
    {
        RoleInfo role = roles.Get(session);
        long score = role.Game.Counters.GetValueOrDefault(GuildCrossBattleScoreKey);
        int clamp = score > int.MaxValue ? int.MaxValue : (int)score;
        string name = string.IsNullOrEmpty(role.Game.Guild.GuildName)
            ? role.Name
            : role.Game.Guild.GuildName;
        // 客户端 CrossGuildBattleRankData.parse：int 行数 → (int 名次, string 帮会名, int 积分)。
        using GameByteWriter writer = new();
        writer.Int(1);
        writer.Int(1);
        writer.String(name);
        writer.Int(clamp);
        return SendAsync(session, GuildCrossBattleSystemId, 21, writer.ToArray());
    }

    /// <summary>
    /// 捐献榜（130/41，Protobuf）：flag=是否已开启捐沙，rank 为捐献名次，param 是累计捐献灵符。
    /// </summary>
    /// <param name="session">当前会话。</param>
    /// <param name="body">130/41 正文（空）。</param>
    /// <returns>130/41 发送完成的任务。</returns>
    private Task SendGuildCrossDonateRankAsync(ClientSession session, byte[] body)
    {
        RoleInfo role = roles.Get(session);
        bool active = role.Game.Counters.GetValueOrDefault(GuildCrossBattleActiveKey) != 0;
        long donate = role.Game.Counters.GetValueOrDefault(GuildCrossBattleDonateKey);
        int param = donate > int.MaxValue ? int.MaxValue : (int)donate;
        byte[] rankRow = PacketHelper.Write(row =>
        {
            PacketHelper.Int(row, 1, 1);
            PacketHelper.Double(row, 2, role.ActorId);
            PacketHelper.Text(row, 3, role.Name);
            PacketHelper.Int(row, 4, param);
        });
        return SendAsync(session, GuildCrossBattleSystemId, 41, PacketHelper.Write(output =>
        {
            PacketHelper.Int(output, 1, active ? 1 : 0);
            PacketHelper.Nested(output, 2, rankRow);
        }));
    }

    /// <summary>
    /// 开启捐沙（130/42）：type=1 走今日累充，本服不接充值，直接视为达标；type=2 消耗 mode2 的灵符。
    /// </summary>
    /// <param name="session">当前会话。</param>
    /// <param name="body">130/42 正文（Protobuf，字段 1 = type）。</param>
    /// <returns>解锁与回推完成的任务。</returns>
    private async Task ActivateGuildCrossDonateAsync(ClientSession session, byte[] body)
    {
        RoleInfo role = roles.Get(session);
        if (role.Game.Counters.GetValueOrDefault(GuildCrossBattleActiveKey) != 0)
            throw new GameplayException("捐沙已经开启了。");
        Dictionary<int, object> request = PacketHelper.Read(body);
        int type = PacketHelper.Int(request, 1);
        RewardInfo[] cost = type == 2 ? GuildCrossDonateCost() : [];
        if (cost.Length != 0)
        {
            foreach (RewardInfo item in cost)
            {
                if (RewardHelper.Available(role, config, item.Id) < item.Count)
                    throw new GameplayException("灵符不足，无法开启捐沙。");
            }
        }
        await CommitGameplayAsync(session, candidate =>
        {
            if (cost.Length != 0)
                RewardHelper.Consume(candidate, config, cost);
            candidate.Game.Counters[GuildCrossBattleActiveKey] = 1;
        });
        UIMessage.SendLogger($"沙城捐献：开启捐沙（type={type}）。");
        await SendGuildCrossDonateRankAsync(session, []);
    }

    /// <summary>取 GuildCrossBaseConfig.mode2 的开启成本，缺失时退回 660000 灵符。</summary>
    /// <returns>开启捐沙的消耗项。</returns>
    private RewardInfo[] GuildCrossDonateCost()
    {
        if (!config.Table("GuildCrossBaseConfig").TryGetProperty("mode2", out JsonElement mode) ||
            mode.ValueKind != JsonValueKind.Array)
            return [new RewardInfo(0, 33, 660000)];
        RewardInfo[] items = RewardHelper.Read(mode);
        return items.Length == 0 ? [new RewardInfo(0, 33, 660000)] : items;
    }

    /// <summary>捐献（130/43）：正文 pb 字段 1 是灵符数，扣灵符换捐献额，刷新捐献榜。</summary>
    /// <param name="session">当前会话。</param>
    /// <param name="body">130/43 正文。</param>
    /// <returns>扣款与回推完成的任务。</returns>
    private async Task DonateGuildCrossAsync(ClientSession session, byte[] body)
    {
        RoleInfo role = roles.Get(session);
        if (role.Game.Counters.GetValueOrDefault(GuildCrossBattleActiveKey) == 0)
            throw new GameplayException("捐沙还没开启，先开启捐沙。");
        Dictionary<int, object> request = PacketHelper.Read(body);
        int amount = PacketHelper.Int(request, 1);
        if (amount < 0)
            throw new GameplayException("捐献数量不合法。");
        if (amount > 0 && RewardHelper.Available(role, config, 33) < amount)
            throw new GameplayException("灵符不足。");
        await CommitGameplayAsync(session, candidate =>
        {
            if (amount > 0)
                RewardHelper.Consume(candidate, config, [new RewardInfo(0, 33, amount)]);
            candidate.Game.Counters[GuildCrossBattleDonateKey] =
                candidate.Game.Counters.GetValueOrDefault(GuildCrossBattleDonateKey) + amount;
        });
        UIMessage.SendLogger($"沙城捐献：{role.Name} 捐献 {amount} 灵符。");
        await SendGuildCrossDonateRankAsync(session, []);
    }

    /// <summary>名额分配（130/44，Protobuf）：单区无人可分配，回一个空表。</summary>
    /// <param name="session">当前会话。</param>
    /// <param name="body">130/44 正文。</param>
    /// <returns>130/44 发送完成的任务。</returns>
    private Task SendGuildCrossAllocAsync(ClientSession session, byte[] body) =>
        SendAsync(session, GuildCrossBattleSystemId, 44, PacketHelper.Write(output =>
        {
            PacketHelper.Double(output, 1, 0);
            PacketHelper.Int(output, 2, 0);
        }));
}

/// <summary>沙城一族的本地口径常量，供刷怪生命缩放与战场判定共用。</summary>
internal static class GuildCrossBattleHelper
{
    /// <summary>战场副本：InstanceConfig 210009「跨服盟重」。</summary>
    internal const int BattleInstance = 210009;

    /// <summary>皇旗怪物编号（GuildCrossBaseConfig.field.monId）。</summary>
    internal const int FlagMonster = 343001;

    /// <summary>
    /// 皇旗本地生命上限。模板给的是八区几百人共砍的 9000 万，单角色要砍很久，
    /// 这里压到 300 万，和弓箭守卫的 125 万同量级，单人能在几十秒内破旗。
    /// </summary>
    internal const decimal FlagHpCap = 3_000_000m;

    /// <summary>是否沙城战场副本。</summary>
    /// <param name="instanceId">副本编号。</param>
    /// <returns>是战场副本时为真。</returns>
    internal static bool IsBattleMap(int instanceId) => instanceId == BattleInstance;
}


