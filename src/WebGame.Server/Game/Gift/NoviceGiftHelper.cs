using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>按MiscConfig及主会话80/112管理角色级开服礼包，不在出生时自动发奖。</summary>
internal static class NoviceGiftHelper
{
    internal const int SystemId = 1054;
    internal const int TaskId = 100001;

    /// <summary>按固定开服条件开放送福小仙，使初始真实成就任务能够分配。</summary>
    /// <param name="role">建角或登录初始化的独立角色。</param><param name="config">固定配置。</param>
    public static void Initialize(RoleInfo role, GameConfig config)
    {
        JsonElement system = config.Table("OpenSystemConfig").GetProperty(
            SystemId.ToString(CultureInfo.InvariantCulture));
        if (role.Level >= system.GetProperty("openlevel").GetInt32())
            role.Game.OpenSystems.Add(SystemId);
    }

    /// <summary>生成与真实1基礼包编号一致的稳定领取键。</summary>
    /// <param name="index">MiscConfig.openGift的1基编号。</param><returns>角色聚合内的防重键。</returns>
    public static string ClaimKey(int index) => "novice-gift:" + index.ToString(CultureInfo.InvariantCulture);

    /// <summary>由持久领取事实构造位1至3，不把三个编号误当作0基数组位。</summary>
    /// <param name="role">权威角色。</param><param name="config">固定礼包列表。</param>
    /// <returns>三个礼包全领时为14的位图。</returns>
    public static int Mask(RoleInfo role, GameConfig config)
    {
        int count = config.Table("MiscConfig").GetProperty("openGift").GetArrayLength();
        if (count != 3)
            throw new InvalidDataException("送福小仙礼包配置与固定三礼包协议不符。");
        int mask = 0;
        for (int index = 1; index <= count; index++)
            if (role.Game.Claims.Contains(ClaimKey(index)))
                mask |= 1 << index;
        return mask;
    }

    /// <summary>统计真实完成的礼包数量，任务进度不接受客户端自报或重复事件累计。</summary>
    /// <param name="role">权威角色。</param><param name="config">固定礼包列表。</param>
    /// <returns>已持久领取的0至3项数量。</returns>
    public static int ClaimedCount(RoleInfo role, GameConfig config) =>
        System.Numerics.BitOperations.PopCount((uint)Mask(role, config));

    /// <summary>校验编号及兑换码，在同一事务候选内发奖并记录防重事实。</summary>
    /// <param name="role">独立事务候选。</param><param name="config">固定礼包、职业与性别配置。</param>
    /// <param name="index">1至3的礼包编号。</param><param name="code">客户端输入的原始兑换码。</param>
    /// <exception cref="GameplayException">编号、兑换码、角色资格或背包容量无效。</exception>
    public static void Claim(RoleInfo role, GameConfig config, int index, string code)
    {
        JsonElement misc = config.Table("MiscConfig");
        JsonElement codes = misc.GetProperty("openGiftCost");
        JsonElement gifts = misc.GetProperty("openGift");
        if (index < 1 || index > codes.GetArrayLength() || index > gifts.GetArrayLength() ||
            !string.Equals(code, codes[index - 1].GetString(), StringComparison.Ordinal))
            throw new GameplayException("礼包编号或兑换码不正确。");
        if (!role.Game.OpenSystems.Contains(SystemId))
            throw new GameplayException("送福小仙礼包尚未开放。");
        if (role.Game.Claims.Contains(ClaimKey(index)))
            return;

        // 奖励与领取事实只改候选，任何一项失败由外层聚合事务整体丢弃。
        RewardInfo[] rewards = Rewards(role, config, gifts[index - 1]);
        if (rewards.Length == 0)
            throw new InvalidDataException("当前职业没有对应的送福小仙奖励。");
        RewardHelper.Apply(role, config, rewards, bind: false);
        role.Game.Claims.Add(ClaimKey(index));
    }

    /// <summary>按客户端基础职业及严格性别过滤；外观预览项由真实映射展开。</summary>
    /// <param name="role">未转职的主角色。</param><param name="config">固定奖励映射。</param>
    /// <param name="entries">单组原始奖励。</param><returns>可实际入包的奖励。</returns>
    private static RewardInfo[] Rewards(RoleInfo role, GameConfig config, JsonElement entries)
    {
        List<RewardInfo> result = [];
        foreach (JsonElement entry in entries.EnumerateArray())
        {
            if (entry.TryGetProperty("job", out JsonElement job) && job.GetInt32() != 0 &&
                job.GetInt32() != role.Job ||
                entry.TryGetProperty("sex", out JsonElement sex) && sex.ValueKind != JsonValueKind.Null &&
                sex.GetInt32() != role.Sex)
                continue;
            int type = entry.GetProperty("type").GetInt32();
            int id = entry.GetProperty("id").GetInt32();
            long count = entry.GetProperty("count").GetInt64();
            if (type == 1 && id == 100032)
            {
                // 主会话2787/2788：该项为预览，实际发两件通用外观；配置未提供展开表。
                // 两件均无职业/性别限制；法道独立领取样本仍列为证据缺口。
                foreach (int appearance in new[] { 381229, 381337 })
                {
                    JsonElement item = BagHelper.ItemConfig(config, appearance);
                    if (item.TryGetProperty("job", out _) || item.TryGetProperty("sex", out _) ||
                        item.TryGetProperty("properyLimit", out _))
                        throw new InvalidDataException("礼包实录外观出现未确认的职业或性别条件。");
                    result.Add(new RewardInfo(1, appearance, count));
                }
                continue;
            }
            result.Add(new RewardInfo(type, id, count));
        }
        return result.ToArray();
    }
}
