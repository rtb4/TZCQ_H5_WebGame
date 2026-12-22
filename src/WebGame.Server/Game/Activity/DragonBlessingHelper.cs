using System.Globalization;
using System.Text.Json;
using Google.Protobuf;

namespace WebGame.Server;

/// <summary>
/// 火龙赐福（PackageID.SmallFunc = 80，协议 11/12/13/14）的取数与事实口径。
/// 普通、高级两条赐福线每天各可用一次，消耗 320003 火龙仙契 / 320004 火龙神契；
/// 赐福结果落在 DragonBlessingConfig 的 1~10 品，普通随机 1~10 品、高级必得 3 品以上，
/// 品级决定当天的火龙属性与一次性奖励。累计赐福次数达 DragonBlessingReachConfig 门槛可领达标礼，
/// 次数不够时可用 270092 补签（补签只加次数，不再抽品级）。
/// 所有事实只存在 Counters 里：品级按天记，次数与达标礼按轮次（30 天一档）记。
/// </summary>
internal static class DragonBlessingHelper
{
    /// <summary>PackageID.SmallFunc：火龙赐福挂在公共小功能模块下。</summary>
    internal const int SystemId = 80;

    /// <summary>c2s 赐福（请求体 type=1 普通 / 2 高级）。</summary>
    internal const int BlessMsg = 11;

    /// <summary>c2s 领累计达标礼（index）。</summary>
    internal const int ReachMsg = 12;

    /// <summary>c2s 补签（空正文）。</summary>
    internal const int ResignMsg = 13;

    /// <summary>s2c 赐福结果（type + 品级 index）。</summary>
    internal const int ResultMsg = 14;

    /// <summary>每轮天数：DragonBlessingRoundConfig 的三轮各 30 天。</summary>
    private const int RoundDays = 30;

    /// <summary>普通赐福的品级上限，配置固定 1~10 品。</summary>
    private const int MaxIndex = 10;

    /// <summary>高级赐福的保底品级。</summary>
    private const int AdvanceFloor = 3;

    /// <summary>配置里补签收的绑定黄金。</summary>
    private const int BoundGoldId = 270092;

    /// <summary>本地服用来顶替绑定黄金的普通黄金。</summary>
    private const int GoldId = 270085;

    /// <summary>累计赐福次数键（按轮次）。</summary>
    /// <param name="round">轮次。</param>
    /// <returns>计数键。</returns>
    private static string CountKey(int round) =>
        "dbless:count:" + round.ToString(CultureInfo.InvariantCulture);

    /// <summary>已用补签次数键（按轮次）。</summary>
    /// <param name="round">轮次。</param>
    /// <returns>计数键。</returns>
    private static string ResignKey(int round) =>
        "dbless:resign:" + round.ToString(CultureInfo.InvariantCulture);

    /// <summary>达标礼领取位图键（按轮次，第 index 档对应第 index-1 位）。</summary>
    /// <param name="round">轮次。</param>
    /// <returns>计数键。</returns>
    private static string ReachKey(int round) =>
        "dbless:reach:" + round.ToString(CultureInfo.InvariantCulture);

    /// <summary>当日赐福品级键：品级只对当天有效，跨天自然失效。</summary>
    /// <param name="type">1 普通、2 高级。</param>
    /// <param name="day">UTC+8 日号。</param>
    /// <returns>计数键。</returns>
    private static string TypeKey(int type, int day) =>
        "dbless:type:" + type.ToString(CultureInfo.InvariantCulture) + ":" +
        day.ToString(CultureInfo.InvariantCulture);

    /// <summary>当天的品级计数键（供提交时写入）。</summary>
    /// <param name="type">1 普通、2 高级。</param>
    /// <returns>计数键。</returns>
    internal static string KeyOf(int type) => TypeKey(type, ItemUseCountHelper.CurrentDay());

    /// <summary>本轮累计次数键（供提交时写入）。</summary>
    /// <param name="round">轮次。</param>
    /// <returns>计数键。</returns>
    internal static string RoundKeyOf(int round) => CountKey(round);

    /// <summary>本轮补签已用次数键。</summary>
    /// <param name="round">轮次。</param>
    /// <returns>计数键。</returns>
    internal static string ResignKeyOf(int round) => ResignKey(round);

    /// <summary>本轮达标礼位图键。</summary>
    /// <param name="round">轮次。</param>
    /// <returns>计数键。</returns>
    internal static string ReachStateKeyOf(int round) => ReachKey(round);

    /// <summary>当前轮次：开服第 1~30 天为第 1 轮，依此类推，最多 3 轮。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>1~3。</returns>
    internal static int Round(GameConfig config) =>
        Math.Clamp(1 + (Math.Max(0, config.ServerOpenDay) - 1) / RoundDays, 1, 3);

    /// <summary>本轮开始时刻，作为 80/11 的 openTime 下发给客户端。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="round">轮次。</param>
    /// <returns>-</returns>
    internal static DateTimeOffset RoundStart(GameConfig config, int round)
    {
        TimeSpan offset = TimeSpan.FromHours(8);
        DateTimeOffset open = config.ServerOpenTime.ToOffset(offset);
        return new DateTimeOffset(open.Date.AddDays((round - 1) * RoundDays), offset);
    }

    /// <summary>读当日已赐福的品级；0 表示今天还没赐福或已跨天。</summary>
    /// <param name="role">角色事实。</param>
    /// <param name="type">1 普通、2 高级。</param>
    /// <returns>1~10 或 0。</returns>
    internal static int BlessIndex(RoleInfo role, int type)
    {
        int index = role.Game.Counters.GetValueOrDefault(TypeKey(type, ItemUseCountHelper.CurrentDay()));
        return index is > 0 and <= MaxIndex ? index : 0;
    }

    /// <summary>本轮累计赐福次数。</summary>
    /// <param name="role">角色事实。</param>
    /// <param name="round">轮次。</param>
    /// <returns>次数。</returns>
    internal static int Count(RoleInfo role, int round) =>
        Math.Max(0, role.Game.Counters.GetValueOrDefault(CountKey(round)));

    /// <summary>本轮已用补签次数。</summary>
    /// <param name="role">角色事实。</param>
    /// <param name="round">轮次。</param>
    /// <returns>次数。</returns>
    internal static int UsedResign(RoleInfo role, int round) =>
        Math.Max(0, role.Game.Counters.GetValueOrDefault(ResignKey(round)));

    /// <summary>本轮达标礼已领位图。</summary>
    /// <param name="role">角色事实。</param>
    /// <param name="round">轮次。</param>
    /// <returns>位图。</returns>
    internal static int ReachState(RoleInfo role, int round) =>
        role.Game.Counters.GetValueOrDefault(ReachKey(round));

    /// <summary>补签总次数上限：ReSignConfig 的 signCount 上界（第 1 轮 30，第 2/3 轮 60）。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="round">轮次。</param>
    /// <returns>上限，缺失时为 0。</returns>
    internal static int ResignLimit(GameConfig config, int round)
    {
        JsonElement table = config.Table("DragonBlessingReSignConfig");
        if (!table.TryGetProperty(round.ToString(CultureInfo.InvariantCulture), out JsonElement group))
            return 0;
        int limit = 0;
        foreach (JsonProperty row in group.EnumerateObject())
            if (row.Value.TryGetProperty("signCount", out JsonElement range) &&
                range.ValueKind == JsonValueKind.Array && range.GetArrayLength() >= 2)
                limit = Math.Max(limit, range[1].GetInt32());
        return limit;
    }

    /// <summary>按已用补签次数取下一次补签的价格。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="round">轮次。</param>
    /// <param name="used">已用补签次数。</param>
    /// <returns>消耗项；没有可用档位时为空。</returns>
    internal static RewardInfo[] ResignCost(GameConfig config, int round, int used)
    {
        JsonElement table = config.Table("DragonBlessingReSignConfig");
        if (!table.TryGetProperty(round.ToString(CultureInfo.InvariantCulture), out JsonElement group))
            return [];
        int next = checked(used + 1);
        foreach (JsonProperty row in group.EnumerateObject())
        {
            if (!row.Value.TryGetProperty("signCount", out JsonElement range) ||
                range.ValueKind != JsonValueKind.Array || range.GetArrayLength() < 2)
                continue;
            if (next < range[0].GetInt32() || next > range[1].GetInt32())
                continue;
            if (!row.Value.TryGetProperty("cost", out JsonElement cost))
                return [];
            // 原服补签收 270092 绑定黄金，本地服没有任何绑定黄金产出源（原服由充值返利发放），
            // 直接照抄会让补签永远提示“道具数量不足”。改用等数量的 270085 黄金结算。
            return RewardHelper.Read(cost)
                .Select(value => value.Type == 1 && value.Id == BoundGoldId
                    ? value with { Id = GoldId } : value)
                .ToArray();
        }
        return [];
    }

    /// <summary>抽一个品级：普通 1~10，高级 3~10。</summary>
    /// <param name="type">1 普通、2 高级。</param>
    /// <returns>品级。</returns>
    internal static int Roll(int type) =>
        type == 2 ? Random.Shared.Next(AdvanceFloor, MaxIndex + 1) : Random.Shared.Next(1, MaxIndex + 1);

    /// <summary>取某一品的赐福配置。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="index">品级。</param>
    /// <returns>配置节点；不存在时为空。</returns>
    internal static JsonElement? Config(GameConfig config, int index)
    {
        JsonElement table = config.Table("DragonBlessingConfig");
        return table.TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out JsonElement row) ? row : null;
    }

    /// <summary>取某一品的赐福奖励。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="index">品级。</param>
    /// <returns>奖励项。</returns>
    internal static RewardInfo[] Rewards(GameConfig config, int index) =>
        Config(config, index) is JsonElement row && row.TryGetProperty("rewards", out JsonElement rewards)
            ? RewardHelper.Read(rewards) : [];

    /// <summary>取本轮某一档累计达标礼。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="round">轮次。</param>
    /// <param name="index">档位。</param>
    /// <returns>门槛次数与奖励；不存在时门槛为 -1。</returns>
    internal static (int Count, RewardInfo[] Rewards) Reach(GameConfig config, int round, int index)
    {
        JsonElement table = config.Table("DragonBlessingReachConfig");
        if (!table.TryGetProperty(round.ToString(CultureInfo.InvariantCulture), out JsonElement group) ||
            !group.TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out JsonElement row))
            return (-1, []);
        int need = row.TryGetProperty("count", out JsonElement value) ? value.GetInt32() : -1;
        RewardInfo[] rewards = row.TryGetProperty("rewards", out JsonElement list) ? RewardHelper.Read(list) : [];
        return (need, rewards);
    }

    /// <summary>当天有效的赐福品级属性；只取 attrs，specAttr 需要客户端特殊属性映射，本服暂不计入。</summary>
    /// <param name="role">角色事实。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>属性项。</returns>
    internal static IEnumerable<(int Type, double Value)> Attributes(RoleInfo role, GameConfig config)
    {
        for (int type = 1; type <= 2; type++)
        {
            int index = BlessIndex(role, type);
            if (index <= 0 || Config(config, index) is not JsonElement row ||
                !row.TryGetProperty("attrs", out JsonElement attrs) ||
                attrs.ValueKind != JsonValueKind.Array)
                continue;
            foreach (JsonElement attr in attrs.EnumerateArray())
            {
                if (!attr.TryGetProperty("type", out JsonElement kind) || !kind.TryGetInt32(out int attrType) ||
                    !attr.TryGetProperty("value", out JsonElement amount) || !amount.TryGetDouble(out double value))
                    continue;
                if (attrType > 0 && value != 0)
                    yield return (attrType, value);
            }
        }
    }

    /// <summary>80/11 正文：开轮时间、累计次数、补签上限与已用次数、轮次、当天品级、已领达标档位。</summary>
    /// <param name="role">角色事实。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>s2cDragonBlessingInfo 正文。</returns>
    internal static byte[] InfoBody(RoleInfo role, GameConfig config)
    {
        int round = Round(config);
        int state = ReachState(role, round);
        return PacketHelper.Write(output =>
        {
            PacketHelper.Int(output, 1, checked((int)RoundStart(config, round).ToUnixTimeSeconds()));
            PacketHelper.Int(output, 2, Count(role, round));
            PacketHelper.Int(output, 3, ResignLimit(config, round));
            PacketHelper.Int(output, 4, UsedResign(role, round));
            PacketHelper.Int(output, 5, round);
            for (int type = 1; type <= 2; type++)
            {
                int index = BlessIndex(role, type);
                if (index <= 0)
                    continue;
                PacketHelper.Nested(output, 6, PacketHelper.Write(inner =>
                {
                    PacketHelper.Int(inner, 1, type);
                    PacketHelper.Int(inner, 2, index);
                }));
            }
            // reachIndex 客户端两种 wire 都接受：这里按非压缩的逐项 varint 写。
            for (int index = 1; index <= 31; index++)
                if ((state & (1 << (index - 1))) != 0)
                    PacketHelper.Int(output, 7, index);
        });
    }

    /// <summary>80/14 正文：刚抽到的赐福结果。</summary>
    /// <param name="type">1 普通、2 高级。</param>
    /// <param name="index">品级。</param>
    /// <returns>s2cDragonBlessingResult 正文。</returns>
    internal static byte[] ResultBody(int type, int index) => PacketHelper.Write(output =>
    {
        PacketHelper.Int(output, 1, type);
        PacketHelper.Int(output, 2, index);
    });

    /// <summary>读请求体里的第一个 int 字段（80/11、80/12 的 type/index）。</summary>
    /// <param name="body">请求正文。</param>
    /// <returns>字段值；缺失时为 0。</returns>
    internal static int ReadInt(byte[] body)
    {
        if (body.Length == 0)
            return 0;
        CodedInputStream input = new(body);
        while (!input.IsAtEnd)
        {
            uint tag = input.ReadTag();
            if ((tag >> 3) == 1)
                return input.ReadInt32();
            input.SkipLastField();
        }
        return 0;
    }

    /// <summary>该档累计达标礼是否已领。</summary>
    /// <param name="role">角色事实。</param>
    /// <param name="round">轮次。</param>
    /// <param name="index">档位。</param>
    /// <returns>已领为真。</returns>
    internal static bool ReachClaimed(RoleInfo role, int round, int index) =>
        index is > 0 and <= 31 && (ReachState(role, round) & (1 << (index - 1))) != 0;
}
