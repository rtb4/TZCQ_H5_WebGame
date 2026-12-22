using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 荒古宝阁「荒古特惠」页签（客户端 ReXueShopPanel，每个档位买按钮走
/// Recharge.showReCharge(payId, RechargeType.ReXueShop=32, index)）的本地购买。
/// 原服这八档全部是人民币直购，本服没有支付通道，因此沿用与跨服战令、每日必买一致的
/// “黄金抵扣”规则：价格取 RechargeListConfig[payId].rmb，1 黄金抵 1 元，
/// 由 RechargePurchaseHelper 统一做单币足额扣除。发货内容取 HolyEquipDrawShopConfig，
/// 其中 1~7 档都含“荒古·探宝令 82204”，这正是「道具抽奖」的消耗品来源（原服正是靠这页补令）。
/// 已购次数按“期次+档位”记在 Counters（holy:shop:期次:档位），与面板 buyLimit 对应。
/// </summary>
internal static class HolyEquipShopHelper
{
    /// <summary>客户端 RechargeType.ReXueShop。</summary>
    internal const int RechargeType = 32;

    /// <summary>已购次数的存档键前缀，期次进键，换期自动归零。</summary>
    private const string BoughtPrefix = "holy:shop:";

    /// <summary>识别荒古特惠礼包购买；param 即档位号，档位号从 1 开始。</summary>
    /// <param name="type">充值类型。</param><param name="param">档位号。</param>
    /// <returns>属于本业务。</returns>
    internal static bool IsProduct(int type, int param) => type == RechargeType && param >= 1;

    /// <summary>核对支付编号与档位一致，并返回档位配置。</summary>
    /// <param name="role">角色事实（用于取当前期次）。</param><param name="config">固定客户端配置。</param>
    /// <param name="payId">客户端传入的支付编号。</param><param name="index">档位号。</param>
    /// <returns>该档位配置对象。</returns>
    internal static JsonElement Resolve(RoleInfo role, GameConfig config, int payId, int index)
    {
        int round = HolyEquipDrawHelper.Read(role, config).Round;
        JsonElement row = Row(config, round, index)
            ?? throw new GameplayException("荒古特惠礼包档位不存在。");
        if (Number(row, "payId", 0) != payId)
            throw new GameplayException("荒古特惠礼包与支付编号不匹配。");
        if (Goods(row).Length == 0)
            throw new GameplayException("荒古特惠礼包奖励配置为空。");
        return row;
    }

    /// <summary>按当前期次核对限购余量，重复购买直接拒绝。</summary>
    /// <param name="role">权威角色或独立候选。</param><param name="config">固定客户端配置。</param>
    /// <param name="product">已检查的商品。</param>
    internal static void Validate(RoleInfo role, GameConfig config, RechargePurchaseProduct product)
    {
        JsonElement row = Resolve(role, config, product.PayId, product.Index);
        int limit = Number(row, "buyLimit", 0);
        if (limit > 0 && Bought(role, HolyEquipDrawHelper.Read(role, config).Round, product.Index) >= limit)
            throw new GameplayException("该档荒古特惠礼包本期已售完。");
    }

    /// <summary>发放荒古特惠礼包内容并累计已购次数。</summary>
    /// <param name="role">事务内的角色候选。</param><param name="config">固定客户端配置。</param>
    /// <param name="product">已检查的商品。</param>
    internal static void Buy(RoleInfo role, GameConfig config, RechargePurchaseProduct product)
    {
        JsonElement row = Resolve(role, config, product.PayId, product.Index);
        RewardHelper.Apply(role, config, Goods(row));
        int round = HolyEquipDrawHelper.Read(role, config).Round;
        role.Game.Counters[BoughtPrefix + round.ToString(CultureInfo.InvariantCulture) + ":" +
            product.Index.ToString(CultureInfo.InvariantCulture)] =
            Bought(role, round, product.Index) + 1;
    }

    /// <summary>编码 82/8 的已购次数表（key=档位、value=已购次数），面板据此显示“限购 x/y”。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定客户端配置。</param>
    /// <returns>s2cHolyEquipDrawStore 正文。</returns>
    internal static byte[] ShopBody(RoleInfo role, GameConfig config)
    {
        int round = HolyEquipDrawHelper.Read(role, config).Round;
        return PacketHelper.Write(output =>
        {
            foreach (int index in Indexes(config, round))
            {
                int count = Bought(role, round, index);
                if (count <= 0)
                    continue;
                byte[] entry = PacketHelper.Write(body =>
                {
                    PacketHelper.Int(body, 1, index);
                    PacketHelper.Int(body, 2, count);
                });
                PacketHelper.Nested(output, 1, entry);
            }
        });
    }

    /// <summary>读取某期已购次数。</summary>
    /// <param name="role">角色事实。</param><param name="round">期次。</param><param name="index">档位号。</param>
    /// <returns>已购次数。</returns>
    private static int Bought(RoleInfo role, int round, int index) =>
        Math.Max(0, role.Game.Counters.GetValueOrDefault(BoughtPrefix +
            round.ToString(CultureInfo.InvariantCulture) + ":" + index.ToString(CultureInfo.InvariantCulture)));

    /// <summary>把档位的 goods 数组转成奖励项。</summary>
    /// <param name="row">档位配置对象。</param>
    /// <returns>奖励列表。</returns>
    private static RewardInfo[] Goods(JsonElement row) =>
        row.TryGetProperty("goods", out JsonElement goods) && goods.ValueKind == JsonValueKind.Array
            ? RewardHelper.Read(goods)
            : [];

    /// <summary>读取某期某个档位。</summary>
    /// <param name="config">固定客户端配置。</param><param name="round">期次。</param><param name="index">档位号。</param>
    /// <returns>档位对象，缺失时为空。</returns>
    private static JsonElement? Row(GameConfig config, int round, int index)
    {
        JsonElement table = config.Table("HolyEquipDrawShopConfig");
        if (table.ValueKind != JsonValueKind.Object ||
            !table.TryGetProperty(round.ToString(CultureInfo.InvariantCulture), out JsonElement pool) ||
            pool.ValueKind != JsonValueKind.Object ||
            !pool.TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out JsonElement row) ||
            row.ValueKind != JsonValueKind.Object)
            return null;
        return row;
    }

    /// <summary>列出某期所有档位号。</summary>
    /// <param name="config">固定客户端配置。</param><param name="round">期次。</param>
    /// <returns>升序档位号。</returns>
    private static IEnumerable<int> Indexes(GameConfig config, int round)
    {
        JsonElement table = config.Table("HolyEquipDrawShopConfig");
        if (table.ValueKind != JsonValueKind.Object ||
            !table.TryGetProperty(round.ToString(CultureInfo.InvariantCulture), out JsonElement pool) ||
            pool.ValueKind != JsonValueKind.Object)
            yield break;
        foreach (JsonProperty slot in pool.EnumerateObject()
            .OrderBy(entry => int.TryParse(entry.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : 0))
        {
            if (int.TryParse(slot.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int index))
                yield return index;
        }
    }

    /// <summary>读取对象字段中的整数。</summary>
    /// <param name="entry">配置对象。</param><param name="field">字段名。</param><param name="fallback">缺失默认值。</param>
    /// <returns>整数配置值。</returns>
    private static int Number(JsonElement entry, string field, int fallback) =>
        entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty(field, out JsonElement value) &&
        value.TryInt32(out int number) ? number : fallback;
}
