using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 寻龙大典「寻龙特权」三档礼包（客户端 KFSlayDragonSeekPanel → KillDragonPrivilegeGiftWin）。
/// CrossDigTreasureBaseConfig.privilegeTypeArr=[76,77,78]，三档的 payId 与真实奖励都在 AddUpConfig[76|77|78][1]，
/// 购买走 addUpRecharge(type12, param=10000*组号+1)，即 760001/770001/780001。
/// 本地服此前没有任何 76/77/78 的 type12 分支，点「98元购买」直接被拒，
/// 表现就是「寻龙特权」「龙子珍宝」五个格子永远是未激活、也进不了购买列表。
/// </summary>
internal static class DragonPrivilegeGiftHelper
{
    /// <summary>客户端 RechargeType.addUpRecharge。</summary>
    public const int RechargeType = 12;

    /// <summary>CrossDigTreasureBaseConfig.privilegeTypeArr 的三个礼包组。</summary>
    public static readonly int[] Groups = [76, 77, 78];

    private const string KeyPrefix = "addup-dragon:";

    private static string Key(int group) => KeyPrefix + group.ToString(CultureInfo.InvariantCulture);

    /// <summary>识别 addUpRecharge 中的寻龙特权礼包：type12、param=760001/770001/780001。</summary>
    public static bool IsProduct(int type, int param) =>
        type == RechargeType && Array.IndexOf(Groups, param / 10000) >= 0 && param % 10000 == 1;

    /// <summary>从原生 param 中取礼包组号。</summary>
    public static int Group(int param) => param / 10000;

    /// <summary>每组只有一档，档位索引固定为 1。</summary>
    public const int Index = 1;

    /// <summary>读取准确的礼包档位配置；缺组或缺档不降级为默认商品。</summary>
    private static JsonElement Row(GameConfig config, int group)
    {
        JsonElement table = config.Table("AddUpConfig");
        if (!table.TryGetProperty(group.ToString(CultureInfo.InvariantCulture), out JsonElement gifts) ||
            !gifts.TryGetProperty(Index.ToString(CultureInfo.InvariantCulture), out JsonElement row) ||
            RechargePurchaseHelper.Int(row, "type") != group ||
            RechargePurchaseHelper.Int(row, "id") != Index)
            throw new GameplayException("寻龙特权礼包档位不存在。");
        return row;
    }

    /// <summary>购买前核对支付编号与重复购买，不修改角色。</summary>
    public static void Validate(RoleInfo role, GameConfig config, int group, int payId)
    {
        JsonElement row = Row(config, group);
        if (RechargePurchaseHelper.Int(row, "payId") != payId)
            throw new GameplayException("寻龙特权礼包与支付编号不匹配。");
        if (role.Game.Counters.GetValueOrDefault(Key(group)) != 0)
            throw new GameplayException("该寻龙特权礼包已经购买。");
    }

    /// <summary>在同一候选内发放 AddUpConfig[组][1].reward 全部奖励并记下购买事实。</summary>
    public static void Buy(RoleInfo role, GameConfig config, int group, int payId)
    {
        Validate(role, config, group, payId);
        JsonElement row = Row(config, group);
        if (!row.TryGetProperty("reward", out JsonElement rewards) || rewards.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("寻龙特权礼包缺少奖励配置。");
        List<RewardInfo> list = [];
        foreach (RewardInfo reward in RechargePurchaseHelper.ReadRewards(role, rewards))
        {
            // 配置的 type0 里既有真货币(33 灵符)，也有按物品发放的券，按实物入包。
            if (reward.Type == 0 && reward.Id > 0 &&
                !config.TryEntry("MoneyConfig", reward.Id, out _) &&
                config.TryEntry("ItemConfig", reward.Id, out _))
                list.Add(new RewardInfo(1, reward.Id, reward.Count));
            else
                list.Add(reward);
        }
        if (list.Count == 0)
            throw new InvalidDataException("寻龙特权礼包奖励为空。");
        RewardHelper.Apply(role, config, list);
        role.Game.Counters[Key(group)] = 1;
    }

    /// <summary>编码 S27/40 的 RechargeRewardData：七 int 头 + 购买字典 + 领取字典 + 购买时间字典。</summary>
    public static byte[] StateBody(RoleInfo role, GameConfig config, int group)
    {
        _ = config;
        bool bought = role.Game.Counters.GetValueOrDefault(Key(group)) != 0;
        using GameByteWriter writer = new();
        writer.Int(group);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        writer.Int(bought ? 1 : 0);
        if (bought) { writer.Int(Index); writer.Int(1); }
        writer.Int(bought ? 1 : 0);
        if (bought) { writer.Int(Index); writer.Int(1); }
        writer.Int(0);
        return writer.ToArray();
    }
}
