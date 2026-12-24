using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 三套「充值礼包」面板的下行状态：限时礼包(S27/64)、无忧礼包(S27/42)、特权礼包(S27/100)。
/// 这三条都是只有下行、没有查询的推送——服务端不发，客户端面板连数据对象都不建，
/// 表现就是「活动里能点，但面板里什么都没有」或干脆没有入口。
/// </summary>
internal static class GiftPanelStateHelper
{
    /// <summary>本地服的展示时长（秒）。原服由活动窗口给定，本服配置里没有起止时间，按固定 7 天倒计时下发。</summary>
    private const int PanelSeconds = 7 * 86400;

    /// <summary>按业务表已购次数统计：键形如 misc-recharge:{type}:{payId}:{param}:{index}，param 就是业务行编号。</summary>
    /// <param name="role">角色事实。</param><param name="type">直购业务类型。</param><param name="id">业务行编号。</param>
    /// <returns>已购次数。</returns>
    private static int Bought(RoleInfo role, int type, int id)
    {
        string prefix = $"misc-recharge:{type}:";
        string wanted = id.ToString(CultureInfo.InvariantCulture);
        int total = 0;
        foreach (KeyValuePair<string, int> counter in role.Game.Counters)
        {
            if (counter.Value <= 0 || !counter.Key.StartsWith(prefix, StringComparison.Ordinal))
                continue;
            string[] parts = counter.Key.Split(':');
            // parts = [misc-recharge, type, payId, param, index]
            if (parts.Length < 5 || parts[3] != wanted)
                continue;
            total += counter.Value;
        }
        return total;
    }

    /// <summary>限时礼包列表(S27/64)：int 服务器时间、int 条数，每条 int 礼包编号、int 已购次数、int 结束时间。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param>
    /// <returns>可直接发送的正文。</returns>
    public static byte[] TimeLimitBody(RoleInfo role, GameConfig config)
    {
        int now = checked((int)DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        List<(int Id, int Bought)> gifts = [];
        foreach (JsonProperty property in config.Table("TimeLimitGiftConfig").EnumerateObject())
        {
            if (property.Value.ValueKind != JsonValueKind.Object)
                continue;
            int id = RechargePurchaseHelper.Int(property.Value, "id");
            if (id <= 0)
                id = int.Parse(property.Name, CultureInfo.InvariantCulture);
            int limit = Math.Max(1, RechargePurchaseHelper.Int(property.Value, "limitTimes"));
            int bought = Bought(role, MiscRechargeGiftHelper.ContinuityGift, id);
            // 限购仍然严格：买满的档位直接不下发，面板里就不会出现能点却必被拒的卡片。
            if (bought >= limit)
                continue;
            // 整表 openday=999 是老服返利档；本服按「配置有档即展示」处理，否则开服26天永远空面板。
            gifts.Add((id, bought));
        }
        using GameByteWriter writer = new();
        writer.Int(now);
        writer.Int(gifts.Count);
        foreach ((int id, int bought) in gifts)
        {
            writer.Int(id);
            writer.Int(bought);
            writer.Int(now + PanelSeconds);
        }
        return writer.ToArray();
    }

    /// <summary>按「类型 + 支付编号」汇总已购次数，忽略 param/index 段。</summary>
    /// <remarks>
    /// 无忧礼包(16)客户端购买时不带档位参数，记账键是 misc-recharge:16:319:0:1，
    /// param 段为 0；若拿业务表 id 去比 param 段，已购永远统计成 0，面板买完仍显示可买。
    /// </remarks>
    /// <param name="role">角色事实。</param><param name="type">直购业务类型。</param><param name="payId">支付编号。</param>
    /// <returns>已购次数。</returns>
    private static int BoughtByPayId(RoleInfo role, int type, int payId)
    {
        string prefix = $"misc-recharge:{type}:{payId}:";
        int total = 0;
        foreach (KeyValuePair<string, int> counter in role.Game.Counters)
            if (counter.Value > 0 && counter.Key.StartsWith(prefix, StringComparison.Ordinal))
                total += counter.Value;
        return total;
    }

    /// <summary>无忧礼包(S27/42)：uint 当前礼包编号、uint 是否已购、uint 结束时间；isOpen 只认结束时间大于当前。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param>
    /// <returns>可直接发送的正文。</returns>
    public static byte[] EasyGiftBody(RoleInfo role, GameConfig config)
    {
        int now = checked((int)DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        int id = 0;
        int payId = 0;
        foreach (JsonProperty property in config.Table("EasyGiftConfig").EnumerateObject())
        {
            if (property.Value.ValueKind != JsonValueKind.Object)
                continue;
            id = RechargePurchaseHelper.Int(property.Value, "id");
            payId = RechargePurchaseHelper.Int(property.Value, "payId");
            break;
        }
        int bought = id > 0 && payId > 0 &&
            BoughtByPayId(role, MiscRechargeGiftHelper.EasyGift, payId) > 0 ? 1 : 0;
        using GameByteWriter writer = new();
        writer.Int(id);
        writer.Int(bought);
        writer.Int(id > 0 ? now + PanelSeconds : 0);
        return writer.ToArray();
    }

    /// <summary>特权礼包(S27/100，protobuf s2cTeQuanGiftInfo)：round=1、isBuy=3，teQuanRewards 可省略。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param>
    /// <returns>protobuf 正文。</returns>
    public static byte[] PrivilegeGiftBody(RoleInfo role, GameConfig config)
    {
        (int round, int bought) = PrivilegeRound(role, config);
        using GameByteWriter writer = new();
        // varint 编码：字段1 tag=0x08、字段3 tag=0x18；轮次 1~2、已购 0~1 都只占一个字节。
        if (round is > 0 and < 128)
        {
            writer.Byte(0x08);
            writer.Byte((byte)round);
            writer.Byte(0x18);
            writer.Byte((byte)bought);
        }
        return writer.ToArray();
    }

    /// <summary>按轮次顺序取「当前应展示」的一轮：第一个没买的轮次；全买完则停在最后一轮并标记已购。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param>
    /// <returns>轮次与是否已购。</returns>
    private static (int Round, int Bought) PrivilegeRound(RoleInfo role, GameConfig config)
    {
        int last = 0;
        int lastBought = 0;
        foreach (JsonProperty property in config.Table("TeQuanGiftConfig").EnumerateObject())
        {
            if (property.Value.ValueKind != JsonValueKind.Object)
                continue;
            int round = RechargePurchaseHelper.Int(property.Value, "round");
            if (round <= 0 || round > 127)
                continue;
            int bought = Bought(role, MiscRechargeGiftHelper.PrivilegeGift, round) > 0 ? 1 : 0;
            if (bought == 0)
                return (round, 0);
            if (round > last)
            {
                last = round;
                lastBought = 1;
            }
        }
        return (last, lastBought);
    }
}
