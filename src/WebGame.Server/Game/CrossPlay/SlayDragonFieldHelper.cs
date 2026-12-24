using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 屠龙战场/诸天战场的上古神龙（39301~39305）击杀结算口径。
/// 原服这五只龙不是按 MonstersConfig.award 掉地物的普通怪，而是诸天主宰BOSS：
/// 击杀时战场内玩家必得参与奖（DemonsBossBaseConfig.rawardShow1）、伤害最高者得排名奖
/// （rawardShow3）、BOSS 血量到 50% 时全场幸运ROLL点（rawardShow4，对应 hpDrop 50），
/// 归属行会另得拍卖奖励（rawardShow2）。本地无跨服与行会，归属行会那一档改成直接进包，
/// 由击杀者本人领取，共四档全发。
/// </summary>
internal static class SlayDragonFieldHelper
{
    /// <summary>PackageID.KfAtkDef，客户端 KfAtkDefCC 的屠龙消息组。</summary>
    internal const int SystemId = 133;

    /// <summary>击杀结算回包，客户端 postWastelandResult 会弹 KFSlayDragonHolyResultWin。</summary>
    internal const int ResultMsg = 58;

    /// <summary>KfAttackWarBossResultType.join，结算窗按“参与奖励”配色。</summary>
    internal const int ResultTypeJoin = 2;

    /// <summary>诸天战场（187000/26000）与屠龙战场（187001/26001）。</summary>
    /// <param name="instanceId">副本编号。</param><param name="sceneId">场景编号。</param>
    /// <returns>属于神龙战场时为真。</returns>
    internal static bool IsDragonScene(int instanceId, int sceneId) =>
        (instanceId, sceneId) is (187000, 26000) or (187001, 26001);

    /// <summary>五只神龙：39301 无相应龙、39302 焚宇烛龙、39303 太初祖龙、39304 归墟青龙、39305 寂灭虚龙。</summary>
    /// <param name="monsterId">怪物模板编号。</param><returns>是神龙BOSS时为真。</returns>
    internal static bool IsDragonBoss(int monsterId) => monsterId is >= 39301 and <= 39305;

    /// <summary>按开服天数在 DemonsBossBaseConfig 的档位表里取第一档可用奖励，对应客户端 filterAwardByDay。</summary>
    /// <param name="config">固定客户端配置。</param><param name="key">rawardShow1/2/3/4。</param>
    /// <returns>当前开服天数生效的奖励；没有可用档位时为空。</returns>
    internal static RewardInfo[] ShowRewards(GameConfig config, string key)
    {
        JsonElement table = config.Table("DemonsBossBaseConfig");
        if (!table.TryGetProperty(key, out JsonElement rows) || rows.ValueKind != JsonValueKind.Array)
            return [];
        int day = Math.Max(1, config.ServerOpenDay);
        foreach (JsonElement row in rows.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object)
                continue;
            if (row.TryGetProperty("openDay", out JsonElement days) && days.ValueKind == JsonValueKind.Array &&
                days.GetArrayLength() >= 2 &&
                (days[0].GetInt32() > day || days[1].GetInt32() < day))
                continue;
            return row.TryGetProperty("rewards", out JsonElement rewards) ? RewardHelper.Read(rewards) : [];
        }
        return [];
    }

    /// <summary>参与奖：击杀时战场内玩家必得一份。</summary>
    /// <param name="config">固定客户端配置。</param><returns>奖励列表。</returns>
    internal static RewardInfo[] JoinRewards(GameConfig config) => ShowRewards(config, "rawardShow1");

    /// <summary>伤害排名奖：排名第一者一份。</summary>
    /// <param name="config">固定客户端配置。</param><returns>奖励列表。</returns>
    internal static RewardInfo[] RankRewards(GameConfig config) => ShowRewards(config, "rawardShow3");

    /// <summary>血量 50% 的幸运ROLL点奖励。</summary>
    /// <param name="config">固定客户端配置。</param><returns>奖励列表。</returns>
    internal static RewardInfo[] RollRewards(GameConfig config) => ShowRewards(config, "rawardShow4");

    /// <summary>
    /// 归属行会拍卖档（rawardShow2）：原服上架行会拍卖、由出价者拍得，
    /// 本地单服没有行会与拍卖行，改为击杀时直接进击杀者背包，物品条目与配置一致。
    /// </summary>
    /// <param name="config">固定客户端配置。</param><returns>奖励列表。</returns>
    internal static RewardInfo[] OwnerRewards(GameConfig config) => ShowRewards(config, "rawardShow2");

    /// <summary>读取怪物模板上的显示名，用于结算窗标题与日志。</summary>
    /// <param name="config">固定客户端配置。</param><param name="monsterId">怪物模板编号。</param>
    /// <returns>去色码后的名字；缺失时用编号。</returns>
    internal static string BossName(GameConfig config, int monsterId)
    {
        string key = monsterId.ToString(CultureInfo.InvariantCulture);
        if (!config.Table("MonstersConfig").TryGetProperty(key, out JsonElement monster) ||
            !monster.TryGetProperty("name", out JsonElement name) || name.ValueKind != JsonValueKind.String)
            return key;
        return StripColor(name.GetString() ?? key);
    }

    /// <summary>去掉客户端颜色码 |C:0x..&amp;T: 前缀，日志与结算窗标题只保留纯文本。</summary>
    /// <param name="text">原始名字。</param><returns>纯文本名字。</returns>
    private static string StripColor(string text)
    {
        int marker = text.IndexOf("&T:", StringComparison.Ordinal);
        return marker >= 0 ? text[(marker + 3)..] : text;
    }

    /// <summary>
    /// 133/58 正文，对应客户端 postWastelandResult：
    /// int 结算类型、4 个 string（说明、区服名、玩家名、行会名）、int 排名、int 区服号、
    /// 奖励条数与逐条 (type,id,count)、行会拍卖件数（本服无行会固定 0）。
    /// </summary>
    /// <param name="config">固定客户端配置。</param><param name="role">领奖角色。</param>
    /// <param name="monsterId">被击杀的神龙模板编号。</param><param name="rewards">本次已发放的奖励。</param>
    /// <returns>正文字节。</returns>
    internal static byte[] ResultBody(GameConfig config, RoleInfo role, int monsterId,
        IReadOnlyCollection<RewardInfo> rewards)
    {
        using GameByteWriter writer = new();
        writer.Int(ResultTypeJoin);
        writer.String("击杀" + BossName(config, monsterId));
        writer.String("本服");
        writer.String(role.Name);
        writer.String("");
        writer.Int(1);
        writer.Int(role.ServerId);
        writer.Int(rewards.Count);
        foreach (RewardInfo reward in rewards)
        {
            writer.Int(reward.Type);
            writer.Int(reward.Id);
            writer.Int(checked((int)reward.Count));
        }
        writer.Int(0);
        return writer.ToArray();
    }
}
