using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>开服特惠/火龙助力（type65，活动1/174）的状态与购买。</summary>
internal static class Type65Helper
{
    public static bool IsSupported(int id) => id is 1 or 174;

    private static int Today() => int.Parse(DateTime.UtcNow.AddHours(8).ToString("yyyyMMdd", CultureInfo.InvariantCulture),
        CultureInfo.InvariantCulture);
    private static int Int(JsonElement row, string name) => row.TryGetProperty(name, out JsonElement value) &&
        value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int result) ? result : 0;
    private static int DayBuy(RoleInfo role, int id, int index) =>
        role.Game.Counters.GetValueOrDefault($"t65:{id}:{index}:day") == Today()
            ? role.Game.Counters.GetValueOrDefault($"t65:{id}:{index}:dayBuy") : 0;
    private static int TotalBuy(RoleInfo role, int id, int index) =>
        role.Game.Counters.GetValueOrDefault($"t65:{id}:{index}:total");
    private static JsonElement Rows(GameConfig config, int id) =>
        config.Table("ActivityType65Config").GetProperty(id.ToString(CultureInfo.InvariantCulture));

    /// <summary>复刻客户端getRewardIndex：按已购次数/当日次数与rewardLoop在rewards键间循环定位奖励槽。</summary>
    private static int Slot(RoleInfo role, JsonElement row, int id, int index)
    {
        int total = TotalBuy(role, id, index), day = DayBuy(role, id, index);
        int dailyCnt = Int(row, "dailyCnt"), rewardLoop = Int(row, "rewardLoop");
        int l = dailyCnt > 1 ? day - 1 : day;
        int p = total - l;
        int c = dailyCnt != 0 && dailyCnt - day != 0 ? total : p;
        int d = rewardLoop;
        int h = c - d;
        if (h < 0) return c + 1;
        int u = d;
        if (!row.TryGetProperty("rewards", out JsonElement rewards) || rewards.ValueKind != JsonValueKind.Object)
            return d;
        while (h >= 0)
        {
            h--;
            u++;
            if (!rewards.TryGetProperty(u.ToString(CultureInfo.InvariantCulture), out _)) u = d;
        }
        return u;
    }

    private static RewardInfo[] ReadSlot(JsonElement row, string field, int slot)
    {
        if (!row.TryGetProperty(field, out JsonElement map) || map.ValueKind != JsonValueKind.Object) return [];
        if (!map.TryGetProperty(slot.ToString(CultureInfo.InvariantCulture), out JsonElement value) ||
            value.ValueKind != JsonValueKind.Array)
            return [];
        return RewardHelper.Read(value);
    }

    private static int PayIdAt(JsonElement row, int slot)
    {
        if (!row.TryGetProperty("payId", out JsonElement map) || map.ValueKind != JsonValueKind.Object) return 0;
        return map.TryGetProperty(slot.ToString(CultureInfo.InvariantCulture), out JsonElement value) &&
            value.ValueKind == JsonValueKind.Number ? value.GetInt32() : 0;
    }

    public static void WriteState(GameByteWriter writer, RoleInfo role, GameConfig config, int id)
    {
        JsonElement[] rows = Rows(config, id).EnumerateObject().Select(pair => pair.Value)
            .OrderBy(row => Int(row, "index")).ToArray();
        writer.Int(rows.Length);
        foreach (JsonElement row in rows)
        {
            int index = Int(row, "index");
            writer.Int(index);
            writer.Int(DayBuy(role, id, index));
            writer.Int(TotalBuy(role, id, index));
        }
        writer.Int(0); // isAllPay
        writer.Int(0); // condBuyPos
    }

    /// <summary>按当前已购次数返回档位对应轮次的直购支付档号（0表示非直购档）。</summary>
    public static int CurrentPayId(RoleInfo role, GameConfig config, int id, int index)
    {
        if (!IsSupported(id) || !Rows(config, id).TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out JsonElement row))
            return 0;
        return PayIdAt(row, Slot(role, row, id, index));
    }

    /// <summary>校验直购档支付档号与每日/总次数限制。</summary>
    public static void ValidateDirect(RoleInfo role, GameConfig config, int param, int payId)
    {
        int id = param / 1000, index = param % 1000;
        if (!IsSupported(id) || !ActivityHelper.IsOpen(role, config, id))
            throw new GameplayException("该活动尚未开放。");
        if (index <= 0 || !Rows(config, id).TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out JsonElement row))
            throw new GameplayException("该档位不存在。");
        int slot = Slot(role, row, id, index);
        if (PayIdAt(row, slot) != payId || payId <= 0)
            throw new GameplayException("活动直购档位与支付档不匹配。");
        int dailyCnt = Int(row, "dailyCnt"), totalCnt = Int(row, "totalCnt");
        if (dailyCnt > 0 && DayBuy(role, id, index) >= dailyCnt)
            throw new GameplayException("今日购买次数已达上限。");
        if (totalCnt > 0 && TotalBuy(role, id, index) >= totalCnt)
            throw new GameplayException("该礼包购买次数已达上限。");
    }

    /// <summary>执行直购档发放奖励并累计次数（支付与记账由充值逻辑完成）。</summary>
    public static void BuyDirect(RoleInfo role, GameConfig config, int param)
    {
        int id = param / 1000, index = param % 1000;
        if (!IsSupported(id) || !ActivityHelper.IsOpen(role, config, id) ||
            !Rows(config, id).TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out JsonElement row))
            throw new GameplayException("该活动直购档位无效。");
        int slot = Slot(role, row, id, index);
        int dailyCnt = Int(row, "dailyCnt"), totalCnt = Int(row, "totalCnt");
        int day = DayBuy(role, id, index), total = TotalBuy(role, id, index);
        if (dailyCnt > 0 && day >= dailyCnt) throw new GameplayException("今日购买次数已达上限。");
        if (totalCnt > 0 && total >= totalCnt) throw new GameplayException("该礼包购买次数已达上限。");
        RewardInfo[] rewards = ReadSlot(row, "rewards", slot);
        if (rewards.Length > 0) RewardHelper.Apply(role, config, rewards);
        if (role.Game.Counters.GetValueOrDefault($"t65:{id}:{index}:day") != Today())
            role.Game.Counters[$"t65:{id}:{index}:dayBuy"] = 0;
        role.Game.Counters[$"t65:{id}:{index}:day"] = Today();
        role.Game.Counters[$"t65:{id}:{index}:dayBuy"] = day + 1;
        role.Game.Counters[$"t65:{id}:{index}:total"] = total + 1;
    }

    public static void ClaimC25(RoleInfo role, GameConfig config, int id, int index)
    {
        if (!IsSupported(id) || !ActivityHelper.IsOpen(role, config, id))
            throw new GameplayException("该活动尚未开放。");
        if (index <= 0 || !Rows(config, id).TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out JsonElement row))
            throw new GameplayException("该档位不存在。");
        int slot = Slot(role, row, id, index);
        if (PayIdAt(row, slot) > 0)
            throw new GameplayException("该档位需通过充值直购购买。");
        int dailyCnt = Int(row, "dailyCnt"), totalCnt = Int(row, "totalCnt");
        int day = DayBuy(role, id, index), total = TotalBuy(role, id, index);
        if (dailyCnt > 0 && day >= dailyCnt) throw new GameplayException("今日购买次数已达上限。");
        if (totalCnt > 0 && total >= totalCnt) throw new GameplayException("该礼包购买次数已达上限。");
        RewardInfo[] costs = ReadSlot(row, "cost", slot);
        if (costs.Length > 0) RewardHelper.Consume(role, config, costs);
        RewardInfo[] rewards = ReadSlot(row, "rewards", slot);
        if (rewards.Length > 0) RewardHelper.Apply(role, config, rewards);
        if (role.Game.Counters.GetValueOrDefault($"t65:{id}:{index}:day") != Today())
            role.Game.Counters[$"t65:{id}:{index}:dayBuy"] = 0;
        role.Game.Counters[$"t65:{id}:{index}:day"] = Today();
        role.Game.Counters[$"t65:{id}:{index}:dayBuy"] = day + 1;
        role.Game.Counters[$"t65:{id}:{index}:total"] = total + 1;
    }
}

/// <summary>
/// 零元购（type40，活动16/175/1606/1302）的状态与协议。
/// 客户端 ActivityType40Data.init 解析 S25/7：record/extAward/rechargeRank/backRecord + backTimeMap + dayRewardMap + freeTaskMap；
/// C25/2 动作 action=2 扣 costs 购买、action=1 为 isFreeKeepRp=1 档位免费任务完成后的免费领取（不扣 costs）；
/// 购买只发 rewards，首档 gift 在全部档买完后由 send40Award(C25/31) 领取并写 extAward，
/// mailRewards 到期后由 send40BackAward(C25/41) 领取并写 backRecord 位（窗口外未领返还时活动仍保持 isOpen，
/// 对齐客户端 ActivityType40Data.isOpen 的返还例外）。
/// </summary>
internal static class Type40Helper
{
    public static bool IsSupported(int id) => id is 1606 or 1302 or 16 or 175;
    private static JsonElement Rows(GameConfig config, int id) =>
        config.Table("ActivityType40Config").GetProperty(id.ToString(CultureInfo.InvariantCulture));
    private static int Int(JsonElement row, string name) => row.TryGetProperty(name, out JsonElement value) &&
        value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int result) ? result : 0;
    private static JsonElement[] Ordered(GameConfig config, int id) => Rows(config, id).EnumerateObject()
        .Select(pair => pair.Value).OrderBy(row => Int(row, "index")).ToArray();
    private static bool TryRow(GameConfig config, int id, int index, out JsonElement row)
    {
        row = default;
        return index > 0 && Rows(config, id).TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out row) &&
            row.ValueKind == JsonValueKind.Object;
    }
    private static bool HasRewards(JsonElement row, string field) =>
        row.TryGetProperty(field, out JsonElement value) && value.ValueKind == JsonValueKind.Array &&
        value.GetArrayLength() > 0;
    private static int Record(RoleInfo role, int id) => role.Game.Counters.GetValueOrDefault($"act40:record:{id}");
    private static int BackRecord(RoleInfo role, int id) => role.Game.Counters.GetValueOrDefault($"act40:back:{id}");
    private static bool ExtAwarded(RoleInfo role, int id) => role.Game.Counters.GetValueOrDefault($"act40:ext:{id}") != 0;
    private static int BuyTime(RoleInfo role, int id, int index) => role.Game.Counters.GetValueOrDefault($"act40:buy:{id}:{index}");

    /// <summary>当前为活动开始后的第几天（一基，窗口结束后继续累计，用于 actDay 返还到期判断）。</summary>
    private static int CurrentDay(RoleInfo role, GameConfig config, int id)
    {
        (int start, int _) = ActivityHelper.Times(role, config, id);
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        return Math.Max(1, checked((int)((now - start) / 86400)) + 1);
    }

    /// <summary>固定时间窗内可购买/免费领取（活动结束后只保留返还领取入口）。</summary>
    private static bool InWindow(RoleInfo role, GameConfig config, int id)
    {
        (int start, int end) = ActivityHelper.Times(role, config, id);
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        return now >= start && now < end;
    }

    /// <summary>已购买但尚未领取 mailRewards 的档位：客户端 isOpen 对这类档位在窗口结束后仍返回 true。</summary>
    public static bool HasPendingReturn(RoleInfo role, GameConfig config, int id)
    {
        if (!IsSupported(id)) return false;
        int record = Record(role, id), back = BackRecord(role, id);
        foreach (JsonElement row in Ordered(config, id))
        {
            int bit = 1 << (Int(row, "index") - 1);
            if ((record & bit) != 0 && (back & bit) == 0 && HasRewards(row, "mailRewards")) return true;
        }
        return false;
    }

    /// <summary>按客户端 getBackDay / serverOpenTime 口径判断返还是否到期。</summary>
    private static bool ReturnReady(RoleInfo role, GameConfig config, int id, JsonElement row)
    {
        int actDay = Int(row, "actDay"), buyDay = Int(row, "buyDay");
        int total = actDay > 0 ? actDay : buyDay;
        if (total > 0)
            return CurrentDay(role, config, id) >= total;
        int openSeconds = Int(row, "serverOpenTime");
        if (openSeconds <= 0) return false;
        long ready = checked(config.ServerOpenTime.ToUnixTimeSeconds() + openSeconds);
        return DateTimeOffset.UtcNow.ToUnixTimeSeconds() >= ready;
    }

    public static void WriteState(GameByteWriter writer, RoleInfo role, GameConfig config, int id)
    {
        JsonElement[] rows = Ordered(config, id);
        int record = Record(role, id), back = BackRecord(role, id);
        writer.Int(record);
        writer.Int(ExtAwarded(role, id) ? 1 : 0); // extAward
        writer.Int(0); // rechargeRank
        writer.Int(back);
        JsonElement[] pending = rows.Where(row =>
        {
            int bit = 1 << (Int(row, "index") - 1);
            return (record & bit) != 0 && (back & bit) == 0;
        }).ToArray();
        writer.Int(pending.Length); // backCount
        int day = CurrentDay(role, config, id);
        foreach (JsonElement row in pending)
        {
            int index = Int(row, "index");
            writer.Int(index);
            writer.Int(BuyTime(role, id, index));
            writer.Int(day); // getDay：当前活动天数，客户端 getBackDay = actDay - getDay
        }
        writer.Int(0); // dayCount（四个活动均无 everyDayRewards）
        writer.Int(rows.Length);
        foreach (JsonElement row in rows)
        {
            writer.Int(Int(row, "index"));
            writer.Int(1); // freeTask：本地视任务已完成
            writer.Int(0); // proTask
        }
    }

    /// <summary>处理 C25/2 零元购购买/免费领取：action=1 免费任务领取、action=2 扣 costs 购买。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定配置。</param>
    /// <param name="id">活动编号。</param><param name="index">配置档位。</param><param name="action">客户端动作：1/2。</param>
    public static void BuyC25(RoleInfo role, GameConfig config, int id, int index, int action)
    {
        if (!IsSupported(id) || !ActivityHelper.IsOpen(role, config, id))
            throw new GameplayException("该活动尚未开放。");
        if (!InWindow(role, config, id))
            throw new GameplayException("该活动已经结束，无法购买。");
        if (!TryRow(config, id, index, out JsonElement row))
            throw new GameplayException("该档位不存在。");
        if (action is not (1 or 2))
            throw new GameplayException("零元购操作类型无效。");
        int bit = 1 << (index - 1), record = Record(role, id);
        if ((record & bit) != 0) throw new GameplayException("该档位已购买。");
        if (action == 1)
        {
            // 对齐客户端 OSATarget40Item.onBtnTouchEvent：仅 isFreeKeepRp=1 且配置 tasktype 的档位在免费任务完成后发送 action=1。
            if (Int(row, "isFreeKeepRp") != 1 || !row.TryGetProperty("tasktype", out _))
                throw new GameplayException("该档位不支持免费领取。");
        }
        else
        {
            if (!row.TryGetProperty("costs", out JsonElement costs) || costs.ValueKind != JsonValueKind.Array)
                throw new GameplayException("该档位配置不支持购买。");
            RewardHelper.Consume(role, config, RewardHelper.Read(costs));
        }
        // 购买只发 rewards；首档 gift 全部买完后由 C25/31 领取，mailRewards 到期后由 C25/41 领取。
        if (row.TryGetProperty("rewards", out JsonElement rewards) && rewards.ValueKind == JsonValueKind.Array &&
            rewards.GetArrayLength() > 0)
            RewardHelper.Apply(role, config, RewardHelper.Read(rewards));
        role.Game.Counters[$"act40:record:{id}"] = record | bit;
        role.Game.Counters[$"act40:buy:{id}:{index}"] = checked((int)DateTimeOffset.UtcNow.ToUnixTimeSeconds());
    }

    /// <summary>处理 C25/31 额外奖励：全部档位购买后领取首档 gift，写 extAward 标志。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定配置。</param><param name="id">活动编号。</param>
    public static void ClaimExt(RoleInfo role, GameConfig config, int id)
    {
        if (!IsSupported(id) || !ActivityHelper.IsOpen(role, config, id))
            throw new GameplayException("该活动尚未开放。");
        JsonElement[] rows = Ordered(config, id);
        int record = Record(role, id);
        foreach (JsonElement row in rows)
            if ((record & (1 << (Int(row, "index") - 1))) == 0)
                throw new GameplayException("请先购买全部档位。");
        if (ExtAwarded(role, id))
            throw new GameplayException("额外奖励已经领取。");
        if (!HasRewards(rows[0], "gift"))
            throw new GameplayException("该活动没有额外奖励。");
        RewardHelper.Apply(role, config, RewardHelper.Read(rows[0].GetProperty("gift")));
        role.Game.Counters[$"act40:ext:{id}"] = 1;
    }

    /// <summary>处理 C25/41 返还灵符领取：已购档位到期后按 backRecord 位发放 mailRewards。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定配置。</param>
    /// <param name="id">活动编号。</param><param name="index">配置档位。</param>
    public static void ClaimBack(RoleInfo role, GameConfig config, int id, int index)
    {
        if (!IsSupported(id) || !ActivityHelper.IsOpen(role, config, id))
            throw new GameplayException("该活动尚未开放。");
        if (!TryRow(config, id, index, out JsonElement row))
            throw new GameplayException("该档位不存在。");
        int bit = 1 << (index - 1), record = Record(role, id), back = BackRecord(role, id);
        if ((record & bit) == 0)
            throw new GameplayException("请先购买该档位。");
        if ((back & bit) != 0)
            throw new GameplayException("该档位返还灵符已经领取。");
        if (!HasRewards(row, "mailRewards"))
            throw new GameplayException("该档位没有可领取的返还奖励。");
        if (!ReturnReady(role, config, id, row))
            throw new GameplayException("返还灵符尚未到领取时间。");
        RewardHelper.Apply(role, config, RewardHelper.Read(row.GetProperty("mailRewards")));
        role.Game.Counters[$"act40:back:{id}"] = back | bit;
    }
}

/// <summary>幸运女神（type35，活动1813）：每日开奖号码、玩家号码、记录与奖档发放。</summary>
internal static class Type35Helper
{
    public const int ActivityId = 1813;
    public static bool IsSupported(int id) => id == ActivityId;
    private static int Today() => int.Parse(DateTime.UtcNow.AddHours(8).ToString("yyyyMMdd", CultureInfo.InvariantCulture),
        CultureInfo.InvariantCulture);
    private static int DrawCount(GameConfig config) =>
        Math.Max(1, config.Table("ActivityType35_1Config").GetProperty(ActivityId.ToString(CultureInfo.InvariantCulture))
            .GetProperty("drawCnt").GetInt32());
    private static int[] RandomNumbers(int count)
    {
        List<int> pool = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9];
        List<int> result = [];
        for (int i = 0; i < count && pool.Count > 0; i++)
        {
            int pick = RandomNumberGenerator.GetInt32(pool.Count);
            result.Add(pool[pick]);
            pool.RemoveAt(pick);
        }
        return result.ToArray();
    }
    private static int[] ReadArray(RoleInfo role, string prefix)
    {
        int count = role.Game.Counters.GetValueOrDefault("act35:count");
        List<int> list = [];
        for (int i = 0; i < count; i++)
        {
            int value = role.Game.Counters.GetValueOrDefault($"{prefix}{i}", -1);
            if (value >= 0) list.Add(value);
        }
        return list.ToArray();
    }
    private static void WriteArray(RoleInfo role, string prefix, int[] values)
    {
        int count = Math.Max(role.Game.Counters.GetValueOrDefault("act35:count"), values.Length);
        role.Game.Counters["act35:count"] = count;
        for (int i = 0; i < count; i++)
            role.Game.Counters[$"{prefix}{i}"] = i < values.Length ? values[i] : -1;
    }

    public static void Normalize(RoleInfo role, GameConfig config)
    {
        int drawCnt = DrawCount(config);
        if (role.Game.Counters.GetValueOrDefault("act35:day") == Today() &&
            role.Game.Counters.GetValueOrDefault("act35:count") >= drawCnt)
            return;
        int[] previousDraw = ReadArray(role, "act35:draw:");
        int[] last = previousDraw.Length > 0 ? previousDraw : RandomNumbers(drawCnt);
        WriteArray(role, "act35:last:", last);
        WriteArray(role, "act35:draw:", Enumerable.Repeat(-1, drawCnt).ToArray());
        WriteArray(role, "act35:has:", RandomNumbers(drawCnt));
        role.Game.Counters["act35:day"] = Today();
        role.Game.Counters["act35:receive"] = 0;
        role.Game.Counters["act35:recordTime"] = 0;
        role.Game.Counters["act35:hits"] = 0;
    }

    public static void WriteState(GameByteWriter writer, RoleInfo role, GameConfig config, int id)
    {
        Normalize(role, config);
        int[] last = ReadArray(role, "act35:last:");
        writer.Int(last.Length);
        foreach (int value in last) writer.Int(value);
        writer.Int(role.Game.Counters.GetValueOrDefault("act35:receive") != 0 ? 1 : 0);
        int[] has = ReadArray(role, "act35:has:");
        writer.Int(has.Length);
        foreach (int value in has) writer.Int(value);
    }

    public static int[] Draw(RoleInfo role, GameConfig config, int id)
    {
        if (!IsSupported(id) || !ActivityHelper.IsOpen(role, config, id))
            throw new GameplayException("该活动尚未开放。");
        Normalize(role, config);
        if (role.Game.Counters.GetValueOrDefault("act35:receive") != 0)
            return [];
        int drawCnt = DrawCount(config);
        int[] draw = RandomNumbers(drawCnt);
        int[] has = ReadArray(role, "act35:has:");
        int hits = draw.Count(has.Contains);
        WriteArray(role, "act35:draw:", draw);
        role.Game.Counters["act35:receive"] = 1;
        role.Game.Counters["act35:recordTime"] = checked((int)DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        role.Game.Counters["act35:hits"] = hits;
        if (config.Table("ActivityType35_2Config").TryGetProperty(id.ToString(CultureInfo.InvariantCulture),
                out JsonElement tiers))
        {
            JsonElement? chosen = null;
            foreach (JsonProperty tier in tiers.EnumerateObject())
            {
                if (tier.Value.ValueKind != JsonValueKind.Object) continue;
                int awardNum = tier.Value.GetProperty("awardNum").GetInt32();
                if (awardNum == hits) { chosen = tier.Value; break; }
                if (awardNum < hits) chosen = tier.Value;
            }
            if (chosen is JsonElement award && award.TryGetProperty("awards", out JsonElement awards) &&
                awards.ValueKind == JsonValueKind.Array)
                RewardHelper.Apply(role, config, RewardHelper.Read(awards));
        }
        return draw;
    }

    public static void WriteRecords(GameByteWriter writer, RoleInfo role, GameConfig config, int id)
    {
        Normalize(role, config);
        writer.Int(id);
        int time = role.Game.Counters.GetValueOrDefault("act35:recordTime");
        int[] draw = ReadArray(role, "act35:draw:");
        if (role.Game.Counters.GetValueOrDefault("act35:receive") == 0 || time <= 0 || draw.Length == 0)
        {
            writer.Int(0);
            return;
        }
        writer.Int(1);
        writer.Int(time);
        writer.Int(draw.Length);
        foreach (int value in draw) writer.Int(value);
        writer.Int(1);
        writer.String(role.Name);
        writer.Int(role.Game.Counters.GetValueOrDefault("act35:hits"));
    }
}
