using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 开服第4天起开放的特权专场（type65，活动373，终身限购，客户端 OSATarget65Panel2）。
/// 配置 ActivityType65Config[373] 为五档：1号免费大奖（allPayId=319，preIndex 要求 2..5 档均 total 达成）与
/// 2..5 号付费档（payId=313/314/309/202，各 totalCnt=1）；付费单档经 Recharge.showReCharge(payId,1,373000+index)
/// 购买，合集经 showReCharge(319,1,373000) 一次补齐全档并含免费大奖；逐档买完后按钮走 C25/2 领取 1 号免费大奖。
/// S25/7 正文与 ActivityType65Data.init 对齐：int 档数 + 每档(int index, int dayBuy, int totalBuy) + int isAllPay + int condBuyPos。
/// </summary>
internal static class PrivilegeSpecialHelper
{
    /// <summary>特权专场活动编号（ActivityConfig.startTime=3-0:0 / endTime=10-0:0，个人第4~11天开放）。</summary>
    public const int ActivityId = 373;

    /// <summary>是否为已核实的特权专场活动。</summary>
    public static bool IsSupported(int id) => id == ActivityId;

    /// <summary>读取按档号排序的五档配置并校验与客户端面板同构的固定字段结构。</summary>
    /// <param name="config">固定配置。</param><param name="id">活动编号。</param><returns>一至五档配置行。</returns>
    private static JsonElement[] Rows(GameConfig config, int id)
    {
        if (!IsSupported(id))
            throw new GameplayException("特权专场活动不存在。");
        JsonElement[] rows = RechargePurchaseHelper.Row(config, "ActivityType65Config", id)
            .EnumerateObject().Select(property => property.Value)
            .OrderBy(row => Int(row, "index")).ToArray();
        if (rows.Length != 5)
            throw new InvalidDataException("特权专场礼包配置档数无效。");
        for (int offset = 0; offset < rows.Length; offset++)
        {
            JsonElement row = rows[offset];
            if (Int(row, "id") != id || Int(row, "index") != offset + 1 || Int(row, "totalCnt") != 1 ||
                Int(row, "rewardLoop") != 1 || Int(row, "dailyCnt") != 0 ||
                row.TryGetProperty("cond", out _) || row.TryGetProperty("condRewards", out _) ||
                row.TryGetProperty("condAllPayRewards", out _))
                throw new InvalidDataException("特权专场包含尚未核实的礼包配置结构。");
            if (!row.TryGetProperty("rewards", out JsonElement rewards) ||
                rewards.ValueKind != JsonValueKind.Object ||
                !rewards.TryGetProperty("1", out JsonElement first) || first.ValueKind != JsonValueKind.Array ||
                first.GetArrayLength() == 0)
                throw new InvalidDataException("特权专场礼包缺少奖励配置。");
        }
        JsonElement free = rows[0];
        if (Int(free, "allPayId") != 319 || free.TryGetProperty("payId", out _) ||
            !free.TryGetProperty("preIndex", out JsonElement preIndex) || preIndex.ValueKind != JsonValueKind.Array ||
            preIndex.GetArrayLength() != 1 || preIndex[0].ValueKind != JsonValueKind.Array ||
            preIndex[0].GetArrayLength() != 4)
            throw new InvalidDataException("特权专场免费大奖配置结构无效。");
        for (int index = 2; index <= 5; index++)
        {
            JsonElement row = rows[index - 1];
            if (row.TryGetProperty("allPayId", out _) || !row.TryGetProperty("payId", out JsonElement payId) ||
                payId.ValueKind != JsonValueKind.Object || RechargePurchaseHelper.Int(payId, "1") <= 0)
                throw new InvalidDataException("特权专场付费档缺少支付编号。");
        }
        return rows;
    }

    /// <summary>读取可选整数配置。</summary><param name="row">配置行。</param><param name="name">字段。</param>
    /// <returns>整数，缺席为零。</returns>
    private static int Int(JsonElement row, string name) => RechargePurchaseHelper.Int(row, name);

    /// <summary>读取长期累计购买事实。</summary>
    private static int Total(RoleInfo role, int index) =>
        role.Game.Activities.Progress.GetValueOrDefault($"{ActivityId}:{index}:total");

    /// <summary>客户端 ActivityType65Data.getPreBo 读取的已购位；本活动终身限购，与 total 同步。</summary>
    private static int Daily(RoleInfo role, int index) =>
        role.Game.Activities.Progress.GetValueOrDefault($"{ActivityId}:{index}:daily");

    /// <summary>免费大奖（1号档）或合集是否已领取。</summary>
    private static bool AllClaimed(RoleInfo role) =>
        role.Game.Activities.Progress.GetValueOrDefault($"{ActivityId}:all") != 0;

    /// <summary>解析真实支付编号：0号合集取一档 allPayId；2..5 单档取各自 payId.1；免费1号档不可付费购买。</summary>
    /// <param name="config">固定配置。</param><param name="index">零号合集、二至五付费档。</param>
    /// <returns>支付编号，非法档位为零。</returns>
    public static int PayId(GameConfig config, int index)
    {
        JsonElement[] rows = Rows(config, ActivityId);
        if (index == 0)
            return Int(rows[0], "allPayId");
        if (index is >= 2 and <= 5)
            return Int(rows[index - 1].GetProperty("payId"), "1");
        return 0;
    }

    /// <summary>核对活动开放、档位未购、合集剩余价格与单档终身限购（购买检查与最终确认共用）。</summary>
    /// <param name="role">权威角色或独立候选。</param><param name="config">固定配置。</param>
    /// <param name="id">活动编号。</param><param name="index">零号合集或二至五付费档。</param>
    public static void ValidatePurchase(RoleInfo role, GameConfig config, int id, int index)
    {
        if (!IsSupported(id))
            throw new GameplayException("特权专场活动不存在。");
        if (!ActivityHelper.IsOpen(role, config, id))
            throw new GameplayException("特权专场尚未开放。");
        JsonElement[] rows = Rows(config, id);
        if (index == 0)
        {
            if (AllClaimed(role))
                throw new GameplayException("特权专场礼包已经领取。");
            JsonElement[] pending = rows.Skip(1).Where(row => Total(role, Int(row, "index")) == 0).ToArray();
            if (pending.Length == 0)
                throw new GameplayException("各档礼包已购买，请领取免费大奖。");
            long remaining = 0;
            foreach (JsonElement row in pending)
                remaining = checked(remaining + RechargePurchaseHelper.Row(config, "RechargeListConfig",
                    Int(row.GetProperty("payId"), "1")).GetProperty("rmb").GetInt64());
            long bundle = RechargePurchaseHelper.Row(config, "RechargeListConfig",
                Int(rows[0], "allPayId")).GetProperty("rmb").GetInt64();
            if (remaining < bundle)
                throw new GameplayException("剩余礼包总价低于合集价格，请单独购买。");
            return;
        }
        if (index is < 2 or > 5)
            throw new GameplayException("特权专场档位不存在或免费大奖不能直接购买。");
        if (Total(role, index) != 0 || Daily(role, index) != 0)
            throw new GameplayException("该永久礼包已经购买。");
    }

    /// <summary>同一候选完成支付后交付单档奖励；合集一次补齐所有未购付费档并含免费大奖。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定配置。</param><param name="product">已核对商品。</param>
    public static void Buy(RoleInfo role, GameConfig config, RechargePurchaseProduct product)
    {
        if (product.Type != 1 || product.Param / 1000 != ActivityId)
            throw new GameplayException("特权专场购买参数无效。");
        int index = product.Index;
        ValidatePurchase(role, config, ActivityId, index);
        JsonElement[] rows = Rows(config, ActivityId);
        List<RewardInfo> rewards = [];
        if (index == 0)
        {
            foreach (JsonElement row in rows.Skip(1).Where(row => Total(role, Int(row, "index")) == 0))
                rewards.AddRange(RechargePurchaseHelper.ReadRewards(role, row.GetProperty("rewards").GetProperty("1")));
            rewards.AddRange(RechargePurchaseHelper.ReadRewards(role, rows[0].GetProperty("rewards").GetProperty("1")));
            RewardHelper.Apply(role, config, rewards);
            for (int rowIndex = 1; rowIndex <= 5; rowIndex++)
            {
                role.Game.Activities.Progress[$"{ActivityId}:{rowIndex}:daily"] = 1;
                role.Game.Activities.Progress[$"{ActivityId}:{rowIndex}:total"] = 1;
            }
            role.Game.Activities.Progress[$"{ActivityId}:all"] = 1;
            return;
        }
        rewards.AddRange(RechargePurchaseHelper.ReadRewards(role, rows[index - 1].GetProperty("rewards").GetProperty("1")));
        RewardHelper.Apply(role, config, rewards);
        role.Game.Activities.Progress[$"{ActivityId}:{index}:daily"] = 1;
        role.Game.Activities.Progress[$"{ActivityId}:{index}:total"] = 1;
    }

    /// <summary>逐档购买全部付费档后领取一号免费大奖；已经领取时静默幂等返回。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定配置。</param>
    /// <param name="id">活动编号。</param><param name="giftIndex">客户端 OSATarget65Panel2 传入的一号免费档。</param>
    public static void Claim(RoleInfo role, GameConfig config, int id, int giftIndex)
    {
        if (!IsSupported(id) || !ActivityHelper.IsOpen(role, config, id))
            throw new GameplayException("特权专场尚未开放。");
        JsonElement[] rows = Rows(config, id);
        if (giftIndex != 1)
            throw new GameplayException("特权专场免费大奖档位无效。");
        if (AllClaimed(role))
            return;
        if (rows.Skip(1).Any(row => Total(role, Int(row, "index")) == 0))
            throw new GameplayException("请先购买全部特惠礼包。");
        RewardHelper.Apply(role, config, RechargePurchaseHelper.ReadRewards(role,
            rows[0].GetProperty("rewards").GetProperty("1")));
        role.Game.Activities.Progress[$"{ActivityId}:1:daily"] = 1;
        role.Game.Activities.Progress[$"{ActivityId}:1:total"] = 1;
        role.Game.Activities.Progress[$"{ActivityId}:all"] = 1;
    }

    /// <summary>编码 S25/7 type65 正文：档数、每档(index, dayBuy, totalBuy)、isAllPay 与 condBuyPos。</summary>
    /// <param name="role">已提交角色。</param><param name="config">固定配置。</param>
    /// <param name="id">活动编号。</param><param name="writer">响应写入器。</param>
    public static void WriteState(RoleInfo role, GameConfig config, int id, GameByteWriter writer)
    {
        JsonElement[] rows = Rows(config, id);
        writer.Int(rows.Length);
        foreach (JsonElement row in rows)
        {
            int index = Int(row, "index");
            writer.Int(index);
            writer.Int(Daily(role, index) != 0 ? 1 : 0);
            writer.Int(Total(role, index) != 0 ? 1 : 0);
        }
        writer.Int(AllClaimed(role) ? 1 : 0);
        writer.Int(0);
    }
}
