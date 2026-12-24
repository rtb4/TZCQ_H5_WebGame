using System.Buffers.Binary;
using Google.Protobuf;

namespace WebGame.Server;

/// <summary>排行榜18号系统：18/1等为顺序二进制，18/14为protobuf，逐项对照固定客户端Ranking模块。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>客户端RankType取值，仅登记本服已能提供数据的类型。</summary>
    private static class RankType
    {
        /// <summary>主角等级榜。</summary>
        public const int MainLevel = 1;

        /// <summary>英雄等级榜；本服无英雄实体，返回空榜。</summary>
        public const int HeroLevel = 2;

        /// <summary>主角攻击榜。</summary>
        public const int MainAtk = 3;

        /// <summary>英雄攻击榜。</summary>
        public const int HeroAtk = 4;

        /// <summary>主角魔法榜。</summary>
        public const int MainMpAtk = 5;

        /// <summary>英雄魔法榜。</summary>
        public const int HeroMpAtk = 6;

        /// <summary>主角道术榜。</summary>
        public const int MainMagic = 7;

        /// <summary>英雄道术榜。</summary>
        public const int HeroMagic = 8;

        /// <summary>跨服推塔（荡妖除魔）伤害榜；塔内左上角 HUD 与“伤害排行”页读取。</summary>
        public const int CrossTower = 27;

        /// <summary>火龙之心榜：客户端页签写「火龙之心」，榜单值取装备合成 34 族（火龙之心阶位）。</summary>
        public const int BoundaryPosLv = 15;
    }

    /// <summary>注册排行请求；点赞与鲜花只做协议占位，不伪造奖励。</summary>
    private void RegisterRankingHandlers()
    {
        RegisterBinary(18, 1, HandleRankListAsync);
        RegisterBinary(18, 2, HandleRankPraiseListAsync);
        RegisterBinary(18, 3, HandleRankPraiseAsync);
        RegisterEmpty(18, 14, HandleBestPlayerAsync);
        RegisterEmpty(18, 15, HandleLikeInfoAsync);
        RegisterBinary(18, 16, HandleLikeAsync);
    }

    /// <summary>按客户端类型给出参与排行的角色集合；英雄榜没有对应实体，返回空。</summary>
    /// <param name="rankType">客户端RankType。</param>
    /// <param name="all">全量角色快照。</param>
    /// <returns>排序后的角色序列。</returns>
    private static IEnumerable<RoleInfo> RankCandidates(int rankType, RoleInfo[] all) => rankType switch
    {
        RankType.MainLevel => all.OrderByDescending(role => role.Level).ThenBy(role => role.ActorId),
        RankType.MainAtk or RankType.MainMpAtk or RankType.MainMagic =>
            all.OrderByDescending(role => RankValue(role, rankType)).ThenBy(role => role.ActorId),
        _ => []
    };

    /// <summary>读取排名字段数值：等级榜取等级，攻/魔/道取职业对应上限。</summary>
    /// <param name="role">角色快照。</param>
    /// <param name="rankType">客户端RankType。</param>
    /// <returns>排序与展示用数值。</returns>
    private static double RankValue(RoleInfo role, int rankType) => rankType switch
    {
        RankType.MainAtk or RankType.HeroAtk => role.Game.Attributes.GetValueOrDefault(5),
        RankType.MainMpAtk or RankType.HeroMpAtk => role.Game.Attributes.GetValueOrDefault(7),
        RankType.MainMagic or RankType.HeroMagic => role.Game.Attributes.GetValueOrDefault(9),
        _ => role.Level
    };

    /// <summary>处理S18/1榜单请求，按客户端子类型下发对应结构。</summary>
    /// <param name="session">当前会话。</param><param name="body">两字节小端RankType。</param>
    /// <returns>处理任务。</returns>
    private async Task HandleRankListAsync(ClientSession session, byte[] body)
    {
        if (body.Length < 2)
            throw new InvalidDataException("排行榜请求缺少类型。");
        int rankType = BinaryPrimitives.ReadInt16LittleEndian(body);
        // 27 号是跨服推塔的伤害榜，条目结构与通用榜不同（见 RankDataCrossTower：pos/id/player/hurt），
        // 走通用写法客户端会把名字读成乱码、hurt 读出 0，塔内左上角只剩一排“虚位以待”。
        if (rankType == RankType.CrossTower)
        {
            await SendPushTowerRankAsync(session);
            return;
        }
        RoleInfo self = roles.Get(session);
        RoleInfo[] all = await ReadRankingRolesAsync();
        // 火龙之心榜按装备合成 34 族阶位排；没合过的角色不进榜（客户端那列显示“X阶”，0 阶上榜没有意义）。
        RoleInfo[] ordered = rankType == RankType.BoundaryPosLv
            ? [.. all
                .Select(role => (Role: role, Stage: FireDragonChainHelper.HeartLevel(role, config)))
                .Where(entry => entry.Stage > 0)
                .OrderByDescending(entry => entry.Stage)
                .ThenBy(entry => entry.Role.ActorId)
                .Take(100)
                .Select(entry => entry.Role)]
            : RankCandidates(rankType, all).Take(100).ToArray();
        int selfPos = Array.FindIndex(ordered, role => role.ActorId == self.ActorId) + 1;
        using GameByteWriter writer = new();
        writer.Short((short)rankType);
        writer.Short((short)ordered.Length);
        bool levelStyle = rankType is RankType.MainLevel;
        for (int index = 0; index < ordered.Length; index++)
        {
            RoleInfo role = ordered[index];
            writer.Short((short)(index + 1));
            writer.Double(role.ActorId);
            writer.String(role.Name);
            if (levelStyle)
            {
                writer.Int(role.Level);
                writer.Int(role.Job);
                writer.Int(0);
                writer.Int(0);
                writer.Int(0);
                writer.Int(0);
                writer.Int(0);
                writer.String(role.Game.Guild.GuildName ?? "");
                writer.Int(0);
                writer.Int(0);
                writer.Int(0);
                continue;
            }
            writer.Int(role.Level);
            writer.Int(0);
            writer.Int(role.ServerId);
            writer.Int(0);
            writer.String(role.Game.Guild.GuildName ?? "");
            writer.Double(rankType == RankType.BoundaryPosLv
                ? FireDragonChainHelper.HeartLevel(role, config)
                : RankValue(role, rankType));
            if (rankType is RankType.MainAtk or RankType.MainMpAtk or RankType.MainMagic or RankType.BoundaryPosLv)
            {
                writer.Int(0);
                writer.Int(0);
                writer.Int(0);
                writer.Int(0);
                writer.Int(0);
                writer.Int(0);
            }
        }
        writer.Short((short)selfPos);
        await SendAsync(session, 18, 1, writer.ToArray());
    }

    /// <summary>处理S18/2点赞列表请求；未接入点赞数据时下发空表，不返回他人次数。</summary>
    /// <param name="session">当前会话。</param><param name="body">两字节RankType。</param>
    /// <returns>处理任务。</returns>
    private async Task HandleRankPraiseListAsync(ClientSession session, byte[] body)
    {
        int rankType = body.Length >= 2 ? BinaryPrimitives.ReadInt16LittleEndian(body) : 0;
        using GameByteWriter writer = new();
        writer.Int(rankType);
        writer.Int(0);
        await SendAsync(session, 18, 2, writer.ToArray());
    }

    /// <summary>处理S18/3点赞；当前只回显空点赞表，避免客户端报错。</summary>
    /// <param name="session">当前会话。</param><param name="body">类型与目标编号。</param>
    /// <returns>处理任务。</returns>
    private async Task HandleRankPraiseAsync(ClientSession session, byte[] body)
    {
        int rankType = body.Length >= 4 ? BinaryPrimitives.ReadInt32LittleEndian(body) : 0;
        using GameByteWriter writer = new();
        writer.Int(rankType);
        writer.Int(0);
        await SendAsync(session, 18, 2, writer.ToArray());
    }

    /// <summary>处理S18/14最佳玩家请求，下发当前最高战力角色名。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>处理任务。</returns>
    private async Task HandleBestPlayerAsync(ClientSession session)
    {
        RoleInfo[] all = await ReadRankingRolesAsync();
        RoleInfo? best = all.OrderByDescending(RoleAttrHelper.GetPower).FirstOrDefault();
        RankingProtocol.s2cBestPlayerData response = new() { Name = best?.Name ?? "" };
        await SendAsync(session, 18, 14, response.ToByteArray());
    }

    /// <summary>处理S18/15人气点赞信息；本服未接入人气数据，下发空表。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>处理任务。</returns>
    private async Task HandleLikeInfoAsync(ClientSession session)
    {
        using GameByteWriter writer = new();
        writer.Int(0);
        await SendAsync(session, 18, 15, writer.ToArray());
    }

    /// <summary>处理S18/16点赞他人，回显空表以满足客户端刷新。</summary>
    /// <param name="session">当前会话。</param><param name="body">目标编号与次数。</param>
    /// <returns>处理任务。</returns>
    private async Task HandleLikeAsync(ClientSession session, byte[] body)
    {
        using GameByteWriter writer = new();
        writer.Int(0);
        await SendAsync(session, 18, 16, writer.ToArray());
    }
}
