using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 帝器「觉醒赞助」礼包（客户端 DiqiAwakeGiftPanel，RechargeRewardSys 的 AddUp103，面板 type=103）。
/// 两档真实配置都在 AddUpConfig[103]：
/// 1 档 payId=1013（98元）→ 301205 源气爆率特权、3100002 合道之砺·2觉×6、
///   3100001 成道之基·1觉×40、3100052 1阶帝器自选箱×2、270329 500元充值卡；
/// 2 档 payId=311（328元）→ 3100003 超脱之证·3觉×4、3100002×12、3100001×80、
///   3100052×4、270374 3280元充值卡、13403 天师道符×40。
/// 客户端点按钮走 getReward(103, id) → showReCharge(payId, addUpRecharge=12, 10000*103+id)，
/// 服务端原先没有 type12/param103000x 分支，会落进 RechargePullConf 通用直购只按 yb 发元宝。
/// </summary>
internal static class DiqiAwakeGiftHelper
{
    /// <summary>AddUp 组号（客户端 this.type = 103）。</summary>
    public const int GiftType = 103;

    /// <summary>客户端 RechargeType.addUpRecharge。</summary>
    public const int RechargeType = 12;

    /// <summary>最低档位。</summary>
    public const int MinIndex = 1;

    /// <summary>最高档位。</summary>
    public const int MaxIndex = 2;

    /// <summary>购买事实键，每档独立限购一次。</summary>
    /// <param name="index">档位。</param><returns>存档计数键。</returns>
    private static string Key(int index) => $"addup:{GiftType}:{index}";

    /// <summary>从业务参数取出档位（param = 10000*103 + 档位）。</summary>
    /// <param name="param">业务参数。</param><returns>档位编号。</returns>
    public static int Index(int param) => param % 10000;

    /// <summary>是否本礼包的商品元组（type12 + 1030001/1030002）。</summary>
    /// <param name="type">充值类型。</param><param name="param">业务参数。</param>
    /// <returns>命中返回 true。</returns>
    public static bool IsProduct(int type, int param) =>
        type == RechargeType && param / 10000 == GiftType && param % 10000 is >= MinIndex and <= MaxIndex;

    /// <summary>读取 AddUpConfig[103][index] 配置行。</summary>
    /// <param name="config">固定配置。</param><param name="index">档位。</param>
    /// <returns>配置对象。</returns>
    private static JsonElement Row(GameConfig config, int index) => config.Entry("AddUpConfig", GiftType)
        .GetProperty(index.ToString(CultureInfo.InvariantCulture));

    /// <summary>该档支付编号（1 档 1013 / 2 档 311）。</summary>
    /// <param name="config">固定配置。</param><param name="index">档位。</param>
    /// <returns>RechargeListConfig 编号。</returns>
    public static int PayId(GameConfig config, int index) =>
        Row(config, index).GetProperty("payId").GetInt32();

    /// <summary>该档是否已经买过。</summary>
    /// <param name="role">角色事实。</param><param name="index">档位。</param>
    /// <returns>已购买返回 true。</returns>
    public static bool Bought(RoleInfo role, int index) =>
        role.Game.Counters.GetValueOrDefault(Key(index)) != 0;

    /// <summary>核对档位、支付编号与限购一次。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param>
    /// <param name="index">档位。</param><param name="payId">支付编号。</param>
    public static void Validate(RoleInfo role, GameConfig config, int index, int payId)
    {
        if (index is < MinIndex or > MaxIndex)
            throw new GameplayException("帝器觉醒礼包档位无效。");
        if (payId != PayId(config, index))
            throw new GameplayException("帝器觉醒礼包支付编号不匹配。");
        if (Bought(role, index))
            throw new GameplayException("帝器觉醒礼包该档已购买。");
    }

    /// <summary>解析商品：价格取 RechargeListConfig 的 rmb，奖励只在 AddUpConfig 里。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param>
    /// <param name="payId">支付编号。</param><param name="type">充值类型。</param><param name="param">业务参数。</param>
    /// <returns>可结算商品。</returns>
    public static RechargePurchaseProduct Resolve(RoleInfo role, GameConfig config, int payId, int type, int param)
    {
        int index = Index(param);
        Validate(role, config, index, payId);
        JsonElement price = RechargePurchaseHelper.Row(config, "RechargeListConfig", payId);
        return new RechargePurchaseProduct(payId, type, param, index, price.GetProperty("rmb").GetInt64());
    }

    /// <summary>发放该档真实奖励并写入购买事实。</summary>
    /// <param name="role">候选角色。</param><param name="config">固定配置。</param><param name="index">档位。</param>
    public static void Buy(RoleInfo role, GameConfig config, int index)
    {
        Validate(role, config, index, PayId(config, index));
        JsonElement row = Row(config, index);
        if (!row.TryGetProperty("reward", out JsonElement reward) ||
            reward.ValueKind != JsonValueKind.Array || reward.GetArrayLength() == 0)
            throw new InvalidDataException("帝器觉醒礼包缺少奖励配置。");
        RewardInfo[] rewards = RechargePurchaseHelper.ReadRewards(role, reward);
        if (rewards.Length == 0)
            throw new InvalidDataException("帝器觉醒礼包奖励为空。");
        RewardHelper.Apply(role, config, rewards);
        role.Game.Counters[Key(index)] = 1;
    }

    /// <summary>构造 S27/40 的 RechargeRewardData：七int头 + 购买/领取/时间三个字典。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param>
    /// <returns>27/40 正文。</returns>
    public static byte[] StateBody(RoleInfo role, GameConfig config)
    {
        using GameByteWriter writer = new();
        // 七int头：type、recharge、time、startTime、endTime、freeStatus、购买字典长度。
        writer.Int(GiftType);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        int bought = 0;
        for (int index = MinIndex; index <= MaxIndex; index++)
            if (Bought(role, index))
                bought++;
        writer.Int(bought);
        for (int index = MinIndex; index <= MaxIndex; index++)
        {
            if (!Bought(role, index))
                continue;
            writer.Int(index);
            writer.Int(1);
        }
        writer.Int(0); // 领取字典
        writer.Int(0); // 购买时间字典
        return writer.ToArray();
    }
}
