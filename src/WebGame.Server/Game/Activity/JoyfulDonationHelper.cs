using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>欢庆周年·庆典献礼（活动8888/type72）与全服进度（活动8893/type22）的捐赠、领奖及状态编码。</summary>
internal static class JoyfulDonationHelper
{
    /// <summary>庆典献礼活动号。</summary>
    public const int DonationId = 8888;

    /// <summary>关联全服进度活动号。</summary>
    public const int ProgressId = 8893;

    private const string DonatedKey = "act8888:donated";

    /// <summary>处理庆典献礼捐赠：消耗庆典礼盒道具并把数量累计到个人进度。</summary>
    /// <param name="role">已提交的候选角色。</param><param name="config">固定配置。</param>
    /// <param name="id">活动号，必须为8888。</param><param name="count">本次捐赠的庆典礼盒数量。</param>
    public static void Donate(RoleInfo role, GameConfig config, int id, int count)
    {
        if (id != DonationId)
            throw new GameplayException("庆典献礼活动编号无效。");
        if (!ActivityHelper.IsOpen(role, config, id))
            throw new GameplayException("该活动尚未开放。");
        if (count is < 1 or > 1000)
            throw new GameplayException("捐赠数量无效。");
        JsonElement first = Row(config, DonationId, 1);
        JsonElement cost = first.GetProperty("cost")[0];
        int costType = cost.GetProperty("type").GetInt32();
        int costId = cost.GetProperty("id").GetInt32();
        long unit = cost.GetProperty("count").GetInt64();
        if (unit <= 0)
            throw new InvalidDataException("庆典献礼消耗配置无效。");
        // 客户端传入的是一次捐赠的庆典礼盒数量（上限为第一档count），按单位消耗配置扣除背包道具。
        RewardHelper.Consume(role, config, [new RewardInfo(costType, costId, checked(unit * count))]);
        long next = (long)role.Game.Counters.GetValueOrDefault(DonatedKey) + count;
        if (next > int.MaxValue)
            throw new GameplayException("累计捐赠数量超出协议范围。");
        role.Game.Counters[DonatedKey] = (int)next;
    }

    /// <summary>领取庆典献礼档位奖励：循环档可反复领取，普通档仅一次。</summary>
    /// <param name="role">已提交的候选角色。</param><param name="config">固定配置。</param>
    /// <param name="id">活动号，必须为8888。</param><param name="index">档位编号。</param>
    public static void ClaimTarget(RoleInfo role, GameConfig config, int id, int index)
    {
        if (id != DonationId)
            throw new GameplayException("庆典献礼活动编号无效。");
        if (!ActivityHelper.IsOpen(role, config, id))
            throw new GameplayException("该活动尚未开放。");
        JsonElement rule = Row(config, DonationId, index);
        int count = rule.GetProperty("count").GetInt32();
        bool loop = rule.TryGetProperty("isLoop", out JsonElement loopValue) &&
            loopValue.ValueKind == JsonValueKind.Number && loopValue.GetInt32() != 0;
        int donated = role.Game.Counters.GetValueOrDefault(DonatedKey);
        string gotKey = GotKey(id, index);
        int have = Math.Max(0, role.Game.Counters.GetValueOrDefault(gotKey));
        bool available = loop
            ? (long)donated >= (long)(have + 1) * count
            : have == 0 && donated >= count;
        if (!available)
            throw new GameplayException("捐赠数量不足或奖励已经领取。");
        RewardHelper.Apply(role, config, RewardHelper.Read(rule.GetProperty("reward")));
        role.Game.Counters[gotKey] = loop ? have + 1 : 1;
    }

    /// <summary>编码S25/7 type72状态：累计捐赠数与已领取档位次数表。</summary>
    /// <param name="writer">S25/7负载写入器。</param><param name="role">角色状态。</param><param name="config">固定配置。</param>
    public static void WriteState(GameByteWriter writer, RoleInfo role, GameConfig config)
    {
        writer.Int(role.Game.Counters.GetValueOrDefault(DonatedKey));
        int[] claimed = config.Table("ActivityType72Config").GetProperty(DonationId.ToString(CultureInfo.InvariantCulture))
            .EnumerateObject()
            .Select(pair => int.TryParse(pair.Name, NumberStyles.None, CultureInfo.InvariantCulture, out int index) ? index : 0)
            .Where(index => index > 0 && role.Game.Counters.GetValueOrDefault(GotKey(DonationId, index)) > 0)
            .OrderBy(index => index).ToArray();
        writer.Int(claimed.Length);
        foreach (int index in claimed)
        {
            writer.Int(index);
            writer.Int(role.Game.Counters.GetValueOrDefault(GotKey(DonationId, index)));
        }
    }

    /// <summary>本地全服进度按角色累计捐赠数量投影，便于单服展示与领奖。</summary>
    /// <param name="role">角色状态。</param><returns>全服累计进度。</returns>
    public static int ProgressNum(RoleInfo role) => role.Game.Counters.GetValueOrDefault(DonatedKey);

    /// <summary>领取全服进度档位奖励：需达到目标且未领取。</summary>
    /// <param name="role">已提交的候选角色。</param><param name="config">固定配置。</param>
    /// <param name="id">活动号，必须为8893。</param><param name="index">档位编号。</param>
    public static void ClaimProgress(RoleInfo role, GameConfig config, int id, int index)
    {
        if (id != ProgressId)
            throw new GameplayException("全服进度活动编号无效。");
        if (!ActivityHelper.IsOpen(role, config, id))
            throw new GameplayException("该活动尚未开放。");
        if (index <= 0 ||
            !config.Table("ActivityType22Config").GetProperty(ProgressId.ToString(CultureInfo.InvariantCulture))
                .TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out JsonElement rule))
            throw new GameplayException("全服进度奖励档位不存在。");
        int target = rule.GetProperty("target").GetInt32();
        string gotKey = GotKey(ProgressId, index);
        if (role.Game.Counters.GetValueOrDefault(gotKey) != 0 || ProgressNum(role) < target)
            throw new GameplayException("全服进度尚未达到或奖励已经领取。");
        RewardHelper.Apply(role, config, RewardHelper.Read(rule.GetProperty("reward")));
        role.Game.Counters[gotKey] = 1;
    }

    /// <summary>编码S25/7 type22状态：按档位输出进度值与领取标志。</summary>
    /// <param name="writer">S25/7负载写入器。</param><param name="role">角色状态。</param><param name="config">固定配置。</param>
    public static void WriteProgressState(GameByteWriter writer, RoleInfo role, GameConfig config)
    {
        JsonElement entries = config.Table("ActivityType22Config").GetProperty(ProgressId.ToString(CultureInfo.InvariantCulture));
        JsonElement[] ordered = entries.EnumerateObject().Select(pair => pair.Value)
            .OrderBy(item => item.GetProperty("index").GetInt32()).ToArray();
        int num = ProgressNum(role);
        writer.Int(ordered.Length);
        foreach (JsonElement item in ordered)
        {
            int index = item.GetProperty("index").GetInt32();
            writer.Int(index);
            writer.Int(num);
            writer.Int(role.Game.Counters.GetValueOrDefault(GotKey(ProgressId, index)) != 0 ? 1 : 0);
        }
    }

    /// <summary>读取指定活动档位配置，不存在时拒绝。</summary>
    /// <param name="config">固定配置。</param><param name="id">活动号。</param><param name="index">档位编号。</param>
    /// <returns>档位配置节点。</returns>
    private static JsonElement Row(GameConfig config, int id, int index)
    {
        if (index <= 0 ||
            !config.Table("ActivityType72Config").TryGetProperty(id.ToString(CultureInfo.InvariantCulture), out JsonElement entries) ||
            !entries.TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out JsonElement rule))
            throw new GameplayException("庆典献礼档位不存在。");
        return rule;
    }

    /// <summary>生成已领取计数的持久化键。</summary>
    /// <param name="id">活动号。</param><param name="index">档位编号。</param>
    /// <returns>角色Counters键。</returns>
    private static string GotKey(int id, int index) => $"act{id}:got:{index}";
}
