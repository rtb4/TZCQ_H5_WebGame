using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>按固定道具和实录分别记录普通累充、游戏真充；不创建外部支付流水。</summary>
internal static class RechargeHelper
{
    /// <summary>将已扣除抵扣道具的实际购买元数计入游戏真充及当天黄金购物，不伪造外部支付流水。</summary>
    /// <param name="role">扣费和奖励所在的独立候选。</param><param name="config">固定充值单位配置。</param>
    /// <param name="rmb">商品实付正整数元数。</param>
    public static void AddPurchaseReal(RoleInfo role, GameConfig config, long rmb)
    {
        int ratio = config.Table("ChongZhiBaseConfig").GetProperty("rechargeRatio").GetInt32();
        if (ratio <= 0 || rmb <= 0 || rmb > int.MaxValue / ratio)
            throw new GameplayException("本次购买超过可同步的真充额度。");
        // 与已有270331复用card账本，返利及任务按已提交的真实游戏额度推进。
        Add(role.Game.Recharge, rmb * ratio, true);
        // 充值排行(type67)按元宝口径同步累计到当前进行的期次。
        ActivityType67Helper.Accrue(role, config, rmb * ratio);
        // 所有真实黄金抵扣购物统一记日账；使用充值额度道具走Add，不会在这里补入资格。
        AddGoldShopping(role, config, rmb);
        // 开服活动"每日充值"的mRecNum与MultiDayRechargeConfig.num同为元宝(元的千倍)，
        // 以前直接传元数会让98元只显示98，永远小于500元宝的第一档而“没有领取次数”。
        MultiDayRechargeHelper.Add(role, checked(rmb * ratio));
    }

    /// <summary>
    /// 按面板声明的真充额度直接记入游戏真充（十倍充值等“配置额度≠实付元”的口径）。
    /// 实付元仍用于当日黄金购物账，不经 rechargeRatio 二次换算。
    /// </summary>
    /// <param name="role">扣费和奖励所在的独立候选。</param><param name="config">固定充值单位配置。</param>
    /// <param name="amount">配置声明的真充额度（元宝口径）。</param><param name="rmb">商品实付正整数元数。</param>
    public static void AddDeclaredReal(RoleInfo role, GameConfig config, long amount, long rmb)
    {
        if (amount <= 0 || amount > BagHelper.MaximumExactInteger)
            throw new GameplayException("本次购买超过可同步的真充额度。");
        Add(role.Game.Recharge, amount, true);
        ActivityType67Helper.Accrue(role, config, amount);
        AddGoldShopping(role, config, rmb);
        MultiDayRechargeHelper.Add(role, amount);
    }

    /// <summary>记录有效黄金抵扣购物的当日金额，和商品抵扣、奖励及去重凭据同候选保存。</summary>
    /// <param name="role">已在同一候选中完成黄金商品购买的角色。</param>
    /// <param name="config">提供真充单位比例的固定配置。</param><param name="rmb">商品实际配置金额。</param>
    private static void AddGoldShopping(RoleInfo role, GameConfig config, long rmb)
    {
        int ratio = config.Table("ChongZhiBaseConfig").GetProperty("rechargeRatio").GetInt32();
        if (ratio <= 0 || rmb <= 0 || rmb > int.MaxValue / ratio)
            throw new GameplayException("黄金购物金额超过当日活动可同步范围。");
        long gain = rmb * ratio;
        RechargeInfo state = role.Game.Recharge;
        int today = DayStamp();
        long previous = state.GoldShoppingDayStamp == today ? state.DayGoldShoppingAmount : 0;
        if (gain > BagHelper.MaximumExactInteger - previous)
            throw new GameplayException("黄金购物当日累计超过活动协议范围。");
        // 仅黄金购物专属账本递增；270331、普通充值卡和历史总额均不影响财神日签资格。
        state.GoldShoppingDayStamp = today;
        state.DayGoldShoppingAmount = checked(previous + gain);
    }

    /// <summary>读取当天游戏内黄金购物金额，历史日账和其他真充来源一律返回零。</summary>
    /// <param name="role">角色候选或已提交状态。</param><returns>当日黄金购物额度。</returns>
    public static long DayGoldShoppingAmount(RoleInfo role) =>
        role.Game.Recharge.GoldShoppingDayStamp == DayStamp()
            ? role.Game.Recharge.DayGoldShoppingAmount : 0;

    /// <summary>识别客户端155描述下的普通充值卡，避免落入随机礼包分支。</summary>
    /// <param name="entry">固定客户端物品配置。</param>
    /// <returns>配置包含普通充值卡的明确分类和金额字段时为true。</returns>
    public static bool IsRechargeCard(JsonElement entry) =>
        entry.TryGetProperty("useType", out JsonElement type) && type.GetInt32() == 1 &&
        entry.TryGetProperty("descIndex", out JsonElement description) && description.GetInt32() == 155 &&
        entry.TryGetProperty("useArg", out JsonElement argument) && argument.ValueKind == JsonValueKind.Object &&
        argument.TryGetProperty("rmb", out _) && argument.TryGetProperty("recharge", out _);

    /// <summary>识别可复用主背包批量使用参数的充值道具，不放宽其他物品的角色参数。</summary>
    /// <param name="entry">固定客户端物品配置。</param><returns>普通充值卡或已确认270331时为true。</returns>
    public static bool IsRechargeItem(JsonElement entry) => IsRechargeCard(entry) ||
        entry.GetProperty("id").GetInt32() == 270331 &&
        entry.TryGetProperty("useType", out JsonElement type) && type.GetInt32() == 63;

    /// <summary>使用普通充值卡增加累充，并返回由外层统一发放的货币33灵符。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">含充值单位的固定客户端配置。</param>
    /// <param name="entry">155描述下的充值卡配置。</param><param name="count">本批数量。</param>
    /// <returns>与充值事实在同一候选内结算的灵符奖励。</returns>
    public static RewardInfo[] UseRechargeCard(RoleInfo role, GameConfig config, JsonElement entry, int count)
    {
        if (!IsRechargeCard(entry) || count < 1)
            throw new GameplayException("该充值卡效果尚未确认，物品已保留。");
        JsonElement argument = entry.GetProperty("useArg");
        string name = entry.GetProperty("name").GetString() ?? "";
        string description = entry.GetProperty("desc").GetString() ?? "";
        long rmb = argument.GetProperty("rmb").GetInt64();
        long amount = argument.GetProperty("recharge").GetInt64();
        int ratio = config.Table("ChongZhiBaseConfig").GetProperty("rechargeRatio").GetInt32();
        // dropId仅作原始配置引用；没有据其编造额外随机产物，实录明确只加货币33和item类累充。
        if (!name.Contains("充值", StringComparison.Ordinal) ||
            !description.Contains("灵符", StringComparison.Ordinal) ||
            !description.Contains("累充", StringComparison.Ordinal) ||
            ratio <= 0 || rmb <= 0 || amount != checked(rmb * ratio) ||
            argument.GetProperty("dropId").GetInt32() <= 0 ||
            argument.GetProperty("useGrid").GetInt32() != 0 ||
            argument.EnumerateObject().Any(field => field.Name is not ("dropId" or "rmb" or "recharge" or "useGrid")))
            throw new GameplayException("该充值卡含有未恢复的附加规则，物品已保留。");
        long gain = checked(amount * count);
        Add(role.Game.Recharge, gain, false);
        ActivityType67Helper.Accrue(role, config, gain);
        // 充值卡面值同样是元宝(元的千倍)，与直购共用同一本日累计。
        MultiDayRechargeHelper.Add(role, gain);
        return [new RewardInfo(0, 33, gain)];
    }

    /// <summary>使用270331增加游戏真充card分类，日界沿用本服UTC+8日历。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定配置，保留统一效果接口。</param>
    /// <param name="entry">类型63原始道具项。</param><param name="count">本批数量。</param>
    public static void UseItem(RoleInfo role, GameConfig config, JsonElement entry, int count)
    {
        _ = config;
        if (entry.GetProperty("id").GetInt32() != 270331 || count < 1)
            throw new GameplayException("该充值额度道具尚未确认，物品已保留。");
        int amount = entry.GetProperty("useArg").GetInt32();
        if (amount <= 0)
            throw new GameplayException("充值额度无效，物品已保留。");
        // 主会话25975的第二、第六double增加，不能把“道具获得”误写成第三、第七item分类。
        long gain = checked((long)amount * count);
        Add(role.Game.Recharge, gain, true);
        ActivityType67Helper.Accrue(role, config, gain);
        MultiDayRechargeHelper.Add(role, gain);
    }

    /// <summary>读取当天普通充值卡额度，跨日查询不修改已保存事实。</summary>
    /// <param name="role">已提交角色。</param><returns>本服当天的道具充值额度。</returns>
    public static long DayAmount(RoleInfo role) =>
        role.Game.Recharge.ItemDayStamp == DayStamp() ? role.Game.Recharge.DayItemAmount : 0;

    /// <summary>读取当天游戏真充，活动73按客户端dayRmb加dayRmbCard口径检查。</summary>
    /// <param name="role">候选或已提交角色。</param><returns>本服当天已确认的游戏真充额度。</returns>
    public static long DayRealAmount(RoleInfo role) =>
        role.Game.Recharge.CardDayStamp == DayStamp() ? role.Game.Recharge.DayCardAmount : 0;

    /// <summary>按个人开服日和已发面值计算终身福利，读取不重置账本或代领当天奖励。</summary>
    /// <param name="role">权威角色或尚未提交的独立候选。</param>
    /// <param name="config">包含RealRechargeConfig的固定客户端配置。</param>
    /// <returns>个人日、当前最高档、每日返利面值元、今日领取标记及可补领面值元。</returns>
    public static (int Day, int Tier, int DailyAmount, bool TodayClaimed, int PendingAmount)
        GetRealRebateState(RoleInfo role, GameConfig config)
    {
        int day = role.PersonalOpenDay;
        RechargeInfo recharge = role.Game.Recharge;
        if (recharge.TotalCardAmount > int.MaxValue || recharge.RealBackfillPaidAmount < 0 ||
            recharge.RealClaimDay < 0)
            throw new InvalidDataException("终身福利账本超出客户端协议范围。");
        JsonElement tier = FindRealRebateTier(role, config);
        int index = tier.ValueKind == JsonValueKind.Undefined ? 0 : tier.GetProperty("index").GetInt32();
        int daily = index == 0 ? 0 : tier.GetProperty("rmb").GetInt32();
        bool claimed = day > 0 && recharge.RealClaimDay == day;
        // 已发总面值包含日领和补领；当天未领取时只补昨日以前的份额，升级后已领当天则补差。
        long eligibleDays = Math.Max(0L, (long)day - 1) + (claimed ? 1 : 0);
        long pending = Math.Max(0, checked(eligibleDays * daily - recharge.RealBackfillPaidAmount));
        return (day, index, daily, claimed, checked((int)pending));
    }

    /// <summary>在候选内领取当前最高档的当日充值卡，重复请求不再发奖。</summary>
    /// <param name="role">由账号门保护、失败时整体丢弃的候选角色。</param>
    /// <param name="config">固定客户端档位与物品配置。</param>
    /// <returns>实际发奖时为true；当日已经领取时为false。</returns>
    public static bool ClaimRealDaily(RoleInfo role, GameConfig config)
    {
        var state = GetRealRebateState(role, config);
        if (state.Day <= 0 || state.Tier <= 0)
            throw new GameplayException("真实充值额度尚未达到终身福利领取条件。");
        if (state.TodayClaimed)
            return false;
        JsonElement tier = config.Entry("RealRechargeConfig", state.Tier);
        // 奖励实物及日领事实在同一候选内变更；背包不足或保存失败不会消耗资格。
        RewardHelper.Apply(role, config, RewardHelper.Read(tier.GetProperty("rewards")));
        role.Game.Recharge.RealClaimDay = state.Day;
        role.Game.Recharge.RealBackfillPaidAmount =
            checked(role.Game.Recharge.RealBackfillPaidAmount + state.DailyAmount);
        return true;
    }

    /// <summary>一次补齐个人开服以来所有漏领和升档差额，不改变当天日领资格。</summary>
    /// <param name="role">由账号门保护、失败时整体丢弃的候选角色。</param>
    /// <param name="config">固定客户端面值拆分及物品配置。</param>
    /// <returns>实际补发时为true；当前没有欠领时为false。</returns>
    public static bool ClaimRealBackfill(RoleInfo role, GameConfig config)
    {
        var state = GetRealRebateState(role, config);
        if (state.PendingAmount == 0)
            return false;
        long remaining = state.PendingAmount;
        List<RewardInfo> rewards = [];
        // 沿用客户端getRealRewardArr的大面值优先拆分，不能把补领总元数误当成10元卡数量。
        foreach (JsonElement item in config.Table("RealRechargeBaseConfig").GetProperty("items")
                     .EnumerateArray().OrderByDescending(item => item[0].GetInt32()))
        {
            int face = item[0].GetInt32();
            int itemId = item[1].GetInt32();
            if (face <= 0)
                throw new InvalidDataException("终身福利充值卡面值无效。");
            long count = remaining / face;
            if (count == 0)
                continue;
            rewards.Add(new RewardInfo(1, itemId, count));
            remaining %= face;
        }
        if (remaining != 0)
            throw new InvalidDataException("终身福利欠领面值无法由固定配置完整拆分。");
        RewardHelper.Apply(role, config, rewards);
        role.Game.Recharge.RealBackfillPaidAmount =
            checked(role.Game.Recharge.RealBackfillPaidAmount + state.PendingAmount);
        return true;
    }

    /// <summary>从固定档位选择实际真充已达到的最高档，普通充值卡累充不参与解锁。</summary>
    /// <param name="role">含分类真充累计的角色。</param><param name="config">固定客户端档位配置。</param>
    /// <returns>已达成的最高档；没有达标项时为Undefined节点。</returns>
    private static JsonElement FindRealRebateTier(RoleInfo role, GameConfig config)
    {
        JsonElement selected = default;
        long selectedThreshold = -1;
        foreach (JsonProperty property in config.Table("RealRechargeConfig").EnumerateObject())
        {
            JsonElement entry = property.Value;
            long threshold = entry.GetProperty("recharge").GetInt64();
            int index = entry.GetProperty("index").GetInt32();
            int daily = entry.GetProperty("rmb").GetInt32();
            if (threshold <= 0 || index <= 0 || daily <= 0 ||
                property.Name != index.ToString(CultureInfo.InvariantCulture))
                throw new InvalidDataException("终身福利档位配置无效。");
            if (threshold <= role.Game.Recharge.TotalCardAmount && threshold > selectedThreshold)
            {
                selected = entry;
                selectedThreshold = threshold;
            }
        }
        return selected;
    }

    /// <summary>在单个候选内累计正确分类，先检查协议精度，再修改日期和金额。</summary>
    /// <param name="state">角色独立充值事实。</param><param name="gain">正数内部金额。</param>
    /// <param name="real">true为游戏真充card，false为普通累充item。</param>
    private static void Add(RechargeInfo state, long gain, bool real)
    {
        int today = DayStamp();
        long total = real ? state.TotalCardAmount : state.TotalItemAmount;
        if (gain <= 0 || gain > BagHelper.MaximumExactInteger - state.TotalItemAmount - state.TotalCardAmount)
            throw new GameplayException("充值累计超出客户端可同步范围，物品已保留。");
        // S27/66读取真实int金额；不能只满足S27/75的double范围后再截断福利面板。
        if (real && gain > int.MaxValue - state.TotalCardAmount)
            throw new GameplayException("真实充值累计超出终身福利协议范围，物品已保留。");
        long previousDay = real
            ? state.CardDayStamp == today ? state.DayCardAmount : 0
            : state.ItemDayStamp == today ? state.DayItemAmount : 0;
        if (real)
        {
            state.CardDayStamp = today;
            state.DayCardAmount = checked(previousDay + gain);
            state.TotalCardAmount = checked(total + gain);
        }
        else
        {
            state.ItemDayStamp = today;
            state.DayItemAmount = checked(previousDay + gain);
            state.TotalItemAmount = checked(total + gain);
        }
    }

    /// <summary>识别十倍充值档位随附的「N元充值」额度券（270351~270358）：只有文案、没有useType/useArg。</summary>
    /// <param name="config">固定客户端配置。</param><param name="entry">固定客户端物品配置。</param>
    /// <returns>能按 TenfoldRechargeConfig 核对到面值时返回 true。</returns>
    public static bool IsRechargeQuota(GameConfig config, JsonElement entry) =>
        entry.TryGetProperty("id", out JsonElement id) && id.TryInt32(out int value) &&
        QuotaFace(config, value) > 0;

    /// <summary>按十倍充值档位计算额度券面值（元宝口径，1元=1000）。</summary>
    /// <remarks>
    /// TenfoldRechargeConfig 每档 smallGift 首项就是该档的「N元充值」券，支付行走 itemId；
    /// 面板「N元充值」= yb×10 元宝，与 TenfoldRechargeHelper.Buy 记真充的口径完全一致。
    /// </remarks>
    /// <param name="config">固定客户端配置。</param><param name="itemId">待核对的券编号。</param>
    /// <returns>面值元宝；不属于该族时返回0。</returns>
    private static long QuotaFace(GameConfig config, int itemId)
    {
        if (itemId <= 0) return 0;
        foreach (JsonProperty tier in config.Table("TenfoldRechargeConfig").EnumerateObject())
        {
            if (!tier.Value.TryGetProperty("smallGift", out JsonElement gifts) ||
                gifts.ValueKind != JsonValueKind.Array || gifts.GetArrayLength() == 0 ||
                !gifts[0].TryGetProperty("id", out JsonElement first) || !first.TryInt32(out int id) ||
                id != itemId ||
                !tier.Value.TryGetProperty("itemId", out JsonElement pay) || !pay.TryInt32(out int payId) ||
                !config.TryEntry("RechargeListConfig", payId, out JsonElement row) ||
                !row.TryGetProperty("yb", out JsonElement yb) || !yb.TryInt64(out long amount))
                continue;
            // 「N元充值」= yb×10 元宝（1元=1000），与十倍充值的真充口径一致。
            return amount > 0 && amount <= BagHelper.MaximumExactInteger / 10 ? amount * 10 : 0;
        }
        return 0;
    }

    /// <summary>使用「N元充值」额度券：按面值累计普通累充额度（item分类），不额外发灵符。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定客户端配置。</param>
    /// <param name="entry">额度券配置。</param><param name="count">本批数量。</param>
    public static void UseRechargeQuota(RoleInfo role, GameConfig config, JsonElement entry, int count)
    {
        if (!entry.TryGetProperty("id", out JsonElement id) || !id.TryInt32(out int itemId) || count < 1)
            throw new GameplayException("该充值额度券效果尚未确认，物品已保留。");
        long face = QuotaFace(config, itemId);
        if (face <= 0)
            throw new GameplayException("该充值额度券面值无法核对，物品已保留。");
        long gain = checked(face * count);
        // 普通累充额度走item分类，和真充card分类分开记账，不与十倍充值购买时的真充重复。
        Add(role.Game.Recharge, gain, false);
        ActivityType67Helper.Accrue(role, config, gain);
        MultiDayRechargeHelper.Add(role, gain);
    }

    /// <summary>构造本服UTC+8日键，与服务端开服日期采用同一日界。</summary>
    /// <returns>YYYYMMDD整数。</returns>
    internal static int DayStamp()
    {
        DateTime date = DateTime.UtcNow.AddHours(8);
        return date.Year * 10000 + date.Month * 100 + date.Day;
    }
}
