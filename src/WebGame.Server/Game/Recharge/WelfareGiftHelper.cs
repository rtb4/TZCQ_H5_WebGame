using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>通关特权礼包（RechargeWelfareGiftConfig[1]，RechargeType 25 / payId 17）的权威事实。</summary>
/// <remarks>客户端RechargeWelfareGiftWin已购买判定是welfareGiftMap[1].getCnt&gt;0，
/// 场景MapEnterCondType.passPrivilege(53)遍历同一字典；购买事实、奖励与无限传送特权必须同候选提交。</remarks>
internal static class WelfareGiftHelper
{
    /// <summary>客户端RechargeType.rechargeWelfareGift，showReCharge的type与C27/110的rechargeType。</summary>
    public const int RechargeType = 25;

    /// <summary>RechargeWelfareGiftConfig唯一档位，同时是btn1的param与C27/96的档位。</summary>
    public const int Index = 1;

    /// <summary>RechargeWelfareGiftConfig[1].openId，决定客户端通关特权入口是否显示。</summary>
    public const int SystemId = 651;

    /// <summary>无限传送戒指270227的useArg，TeQuanConfig[66].specAttr为transferScene(34)。</summary>
    public const int TransferPrivilegeId = 66;

    private const string CounterKey = "recharge:welfare-gift:1";
    private const string TimeKey = "recharge:welfare-gift:1:open";

    /// <summary>识别直购检查(C27/110)和确认(C3/19)中的通关特权商品。</summary>
    public static bool IsProduct(int type, int param) => type == RechargeType && param == Index;

    /// <summary>读取客户端welfareGiftMap[1].getCnt对应的已购买次数。</summary>
    public static int Count(RoleInfo role) => role.Game.Counters.GetValueOrDefault(CounterKey);

    /// <summary>通关特权是否已激活，供MapEnterCondType.passPrivilege与入口判定使用。</summary>
    public static bool Bought(RoleInfo role) => Count(role) > 0;

    /// <summary>购买时间，随S27/96、S27/97下发openTime。</summary>
    public static int OpenedAt(RoleInfo role) => role.Game.Counters.GetValueOrDefault(TimeKey);

    /// <summary>直购检查：档位配置一致且未超过限购，不在这里预扣或写事实。</summary>
    public static void Validate(RoleInfo role, GameConfig config)
    {
        JsonElement row = RechargePurchaseHelper.Row(config, "RechargeWelfareGiftConfig", Index);
        int limit = RechargePurchaseHelper.Int(row, "countLimit");
        if (limit <= 0 || RechargePurchaseHelper.Int(row, "openId") != SystemId)
            throw new GameplayException("通关特权配置无效。");
        if (Count(role) >= limit)
            throw new GameplayException("通关特权已经购买。");
    }

    /// <summary>在同一事务候选内发放全组奖励、激活无限传送并记录购买事实。</summary>
    /// <remarks>客户端无限传送由iEntity.checkSpAttr(SpecialAttrType.transferScene=34)判定；
    /// 该属性来自TeQuanConfig[66].specAttr，购买即激活，不要求玩家再手动使用270227戒指。</remarks>
    public static void Grant(RoleInfo role, GameConfig config)
    {
        Validate(role, config);
        JsonElement row = RechargePurchaseHelper.Row(config, "RechargeWelfareGiftConfig", Index);
        RewardHelper.Apply(role, config,
            RechargePurchaseHelper.ReadRewards(role, row.GetProperty("rewards")));
        if (!PrivilegeHelper.HasActive(role, TransferPrivilegeId))
            PrivilegeHelper.ActivateTimed(role, config, TransferPrivilegeId, 0, 1);
        role.Game.Counters[CounterKey] = Count(role) + 1;
        role.Game.Counters[TimeKey] = (int)Math.Min(
            DateTimeOffset.UtcNow.ToUnixTimeSeconds(), int.MaxValue);
    }

    /// <summary>按RechargeWelfareGiftConfig枚举客户端welfareGiftMap，未购买档位保持零。</summary>
    /// <returns>每条(type, openTime, getCnt)，与RechargeWelfareGiftData.readInts(3)一致。</returns>
    public static (int Type, int OpenedAt, int Count)[] State(RoleInfo role, GameConfig config)
    {
        List<(int Type, int OpenedAt, int Count)> states = [];
        foreach (JsonProperty property in config.Table("RechargeWelfareGiftConfig").EnumerateObject())
        {
            if (!int.TryParse(property.Name, NumberStyles.None, CultureInfo.InvariantCulture, out int type))
                continue;
            states.Add((type, type == Index ? OpenedAt(role) : 0, type == Index ? Count(role) : 0));
        }
        return states.ToArray();
    }
}
