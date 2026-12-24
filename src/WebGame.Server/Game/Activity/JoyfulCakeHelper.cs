using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 欢庆周年·惊喜蛋糕（活动8890/type37）：按客户端 OSATarget37Panel4/Panel6 协议分两阶段结算。
/// 第一次C25/2（预选）只从本轮未抽中的格子随机选定getIndex并置state=1，推送一次S25/7后客户端自动发第二次C25/2；
/// 第二次C25/2（确认）才扣首抽免费次数或惊喜彩蛋、发本轮配置格奖励、写hasGetIndexs并置state=0。
/// 每轮24格无放回抽取，当本轮show=1的8个奖励格全部抽中后turnCounts+1、清空本轮记录进入下一轮，共24轮。
/// </summary>
internal static class JoyfulCakeHelper
{
    /// <summary>活动编号。</summary>
    public const int ActivityId = 8890;
    private const string Prefix = "act8890:";
    private const string TurnKey = Prefix + "turn";
    private const string IndexKey = Prefix + "index";
    private const string StateKey = Prefix + "state";
    private const string FreeKey = Prefix + "free";

    private static string GotKey(int index) => Prefix + "got:" + index;

    /// <summary>执行一次预选或确认抽奖；返回true表示已确认发奖，false表示仅预选待确认。</summary>
    /// <param name="role">事务候选角色。</param><param name="config">固定配置。</param>
    /// <param name="round">客户端发送的当前轮次（1至24），零或与服务端进度不一致时拒绝。</param>
    public static bool Draw(RoleInfo role, GameConfig config, short round)
    {
        JsonElement rounds = config.Table("ActivityType37Config").GetProperty(ActivityId.ToString(CultureInfo.InvariantCulture));
        int totalRounds = 0;
        while (rounds.TryGetProperty((totalRounds + 1).ToString(CultureInfo.InvariantCulture), out _))
            totalRounds++;
        if (totalRounds <= 0)
            throw new InvalidDataException("惊喜蛋糕活动轮次配置缺失。");
        int turn = Math.Max(0, role.Game.Counters.GetValueOrDefault(TurnKey));
        if (turn >= totalRounds)
            throw new GameplayException("奖励已抽完！！！");
        int currentRound = turn + 1;
        if (round != 0 && round != currentRound)
            throw new GameplayException("惊喜蛋糕轮次与服务端进度不一致，请重新打开活动。");
        JsonElement cfg = rounds.GetProperty(currentRound.ToString(CultureInfo.InvariantCulture));
        JsonElement info = cfg.GetProperty("info");
        int total = info.GetArrayLength();
        int state = role.Game.Counters.GetValueOrDefault(StateKey);
        if (state == 1)
        {
            // 确认阶段：使用预选阶段留下的getIndex发奖，避免二次随机。
            int chosen = role.Game.Counters.GetValueOrDefault(IndexKey);
            if (chosen < 1 || chosen > total ||
                role.Game.Counters.GetValueOrDefault(GotKey(chosen)) != 0)
            {
                role.Game.Counters[StateKey] = 0;
                throw new GameplayException("惊喜蛋糕抽奖结果无效，请重新打开活动。");
            }
            ConsumeTurn(role, config, rounds, cfg);
            RewardHelper.Apply(role, config, [ReadReward(info[chosen - 1])]);
            role.Game.Counters[GotKey(chosen)] = 1;
            role.Game.Counters[StateKey] = 0;
            role.Game.Counters[TurnKey] = turn;
            // 本轮show=1的格子全部获得后完成本轮，进入下一轮并清空本轮已选记录。
            bool roundDone = true;
            for (int index = 0; index < total; index++)
            {
                if (info[index].TryGetProperty("show", out JsonElement show) && show.GetInt32() == 1 &&
                    role.Game.Counters.GetValueOrDefault(GotKey(index + 1)) == 0)
                {
                    roundDone = false;
                    break;
                }
            }
            if (roundDone)
            {
                role.Game.Counters[TurnKey] = turn + 1;
                for (int index = 1; index <= total; index++)
                    role.Game.Counters.Remove(GotKey(index));
            }
            return true;
        }
        // 预选阶段：只选定本轮尚未获得的格子并置state=1，不扣费不发奖。
        CheckCanDraw(role, config, rounds, cfg);
        List<int> remaining = [];
        for (int index = 1; index <= total; index++)
            if (role.Game.Counters.GetValueOrDefault(GotKey(index)) == 0)
                remaining.Add(index);
        if (remaining.Count == 0)
            throw new GameplayException("本轮奖励已全部抽取，请重新打开活动。");
        int chosenIndex = remaining[RandomNumberGenerator.GetInt32(remaining.Count)];
        role.Game.Counters[IndexKey] = chosenIndex;
        role.Game.Counters[StateKey] = 1;
        return false;
    }

    /// <summary>读取本轮配置格的标准奖励。</summary>
    private static RewardInfo ReadReward(JsonElement cell)
    {
        JsonElement item = cell.GetProperty("item");
        return new RewardInfo(item.GetProperty("type").GetInt32(), item.GetProperty("id").GetInt32(),
            item.GetProperty("count").GetInt64());
    }

    /// <summary>与客户端canReward一致：首抽免费，否则校验充值门槛与惊喜彩蛋数量。</summary>
    private static void CheckCanDraw(RoleInfo role, GameConfig config, JsonElement rounds, JsonElement cfg)
    {
        if (role.Game.Counters.GetValueOrDefault(FreeKey) < FreeLimit(rounds))
            return;
        int recharge = cfg.TryGetProperty("recharge", out JsonElement rawRecharge) ? rawRecharge.GetInt32() : 0;
        if (RechargeNum(role) < recharge)
            throw new GameplayException("再充值后可抽奖。");
        var consume = ReadConsume(cfg);
        if (consume is null)
            return;
        long owned = role.Game.Items.Where(item => item.EquipSlot < 0 &&
                item.BagType is 1 or 8 or 20 && item.ItemId == consume.Value.Id)
            .Sum(item => (long)item.Count);
        if (owned < consume.Value.Count)
            throw new GameplayException("惊喜彩蛋不足，无法抽奖。");
    }

    /// <summary>确认阶段真正消耗一次抽奖机会：首抽写freeCnt=1，其余扣除本轮consume道具。</summary>
    private static void ConsumeTurn(RoleInfo role, GameConfig config, JsonElement rounds, JsonElement cfg)
    {
        int free = role.Game.Counters.GetValueOrDefault(FreeKey);
        if (free < FreeLimit(rounds))
        {
            role.Game.Counters[FreeKey] = free + 1;
            return;
        }
        int recharge = cfg.TryGetProperty("recharge", out JsonElement rawRecharge) ? rawRecharge.GetInt32() : 0;
        if (RechargeNum(role) < recharge)
            throw new GameplayException("再充值后可抽奖。");
        var consume = ReadConsume(cfg) ?? throw new InvalidDataException("惊喜蛋糕消耗配置缺失。");
        RewardHelper.Consume(role, config,
            [new RewardInfo(consume.Type, consume.Id, consume.Count)]);
    }

    /// <summary>首抽免费次数来自第1轮配置free，仅整期一次。</summary>
    private static int FreeLimit(JsonElement rounds) =>
        rounds.GetProperty("1").TryGetProperty("free", out JsonElement free) ? free.GetInt32() : 0;

    /// <summary>读取当前轮consume字段(type/id/count)；没有消耗时为空。</summary>
    private static (int Type, int Id, long Count)? ReadConsume(JsonElement cfg)
    {
        if (!cfg.TryGetProperty("consume", out JsonElement consume) ||
            consume.ValueKind != JsonValueKind.Object)
            return null;
        int type = consume.GetProperty("type").GetInt32();
        int id = consume.GetProperty("id").GetInt32();
        long count = consume.GetProperty("count").GetInt64();
        return count > 0 ? (type, id, count) : null;
    }

    /// <summary>与客户端rechargeNum一致：累计充值卡金额换算到千分之一元。</summary>
    private static int RechargeNum(RoleInfo role) =>
        (int)Math.Min(int.MaxValue, Math.Max(0, role.Game.Recharge.TotalCardAmount / 1000));

    /// <summary>按ActivityType37Data.init写入state：5个int、本轮已获得格数及索引清单。</summary>
    /// <param name="data">当前S25/7 payload写入器。</param><param name="role">已保存角色。</param>
    /// <param name="config">固定配置。</param>
    public static void WriteState(GameByteWriter data, RoleInfo role, GameConfig config)
    {
        JsonElement info = config.Table("ActivityType37Config").GetProperty(ActivityId.ToString(CultureInfo.InvariantCulture))
            .GetProperty("1").GetProperty("info");
        int total = info.GetArrayLength();
        List<int> got = [];
        for (int index = 1; index <= total; index++)
            if (role.Game.Counters.GetValueOrDefault(GotKey(index)) != 0)
                got.Add(index);
        data.Int(Math.Max(0, role.Game.Counters.GetValueOrDefault(TurnKey)));
        data.Int(RechargeNum(role));
        data.Int(role.Game.Counters.GetValueOrDefault(IndexKey));
        data.Int(role.Game.Counters.GetValueOrDefault(StateKey));
        data.Int(role.Game.Counters.GetValueOrDefault(FreeKey));
        data.Int(got.Count);
        foreach (int index in got) data.Int(index);
    }
}
