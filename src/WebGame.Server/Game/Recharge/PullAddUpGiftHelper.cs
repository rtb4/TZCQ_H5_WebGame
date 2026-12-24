using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// RechargePullConf 直购但真实奖励在 AddUpConfig 的礼包：神光之躯/天使契约(54)、
/// 弑神之力/恶魔契约(55)、亿倍返利(59)、武王好礼/周易占卜重置(61)，
/// 以及本轮接通的军神出征(64)、修真·天道飞升(68)、修假·逆转天道(69)、
/// 寒冰血脉·冰渊伟力(75)、神龙禁地·装备赞助(100)、武神·武道飞升(101)。
/// 这些档在 RechargePullConf 只声明 payId/params，走通用直购只发元宝，
/// 表现为"契约/武王无法购买"（客户端读不到AddUp购买态）与"亿倍返利只给元宝"。
/// 与不灭之炎(94)、幸运金锤(57)同构：type12、param=组号*10000+档位，奖励取AddUpConfig.reward。
/// </summary>
internal static class PullAddUpGiftHelper
{
    /// <summary>已接通的 AddUp 直购组号。</summary>
    /// <remarks>
    /// 64=军神出征礼包(640001)、68=天道飞升礼包(680001)、69=逆转天道礼包(690001)、
    /// 75=冰渊伟力礼包(750001)、100=装备赞助礼包(1000002，第2档)、101=武神/武道飞升礼包(1010001)、
    /// 前四组与后两组都只有单档，100是唯一带第2档的组，因此档位不再限定为1。
    /// 50=筋斗云直升(500001 快人一步98元 / 500002 遥遥领先328元)：AddUpBaseConfig[50].onlyOne=1，
    /// 两档只能二选一，奖励分别为 AddUpConfig[50][1] 与 [50][2]；未接通前只发元宝。
    /// 102=武神至尊宝(1020001，1998元，客户端 WuShenGiftWin2)：
    /// 面板「至尊宝」直接读 AddUpConfig[102][1]，奖励为 83097 神〤至尊宝召唤卡、83016 武神出战位、
    /// 270330 充值卡×20、382700 武道之巅社交装扮、灵符1998万；不接通时走通用直购只发元宝。
    /// 114=飞升·符文豪礼(1140001~1140005，328/648/998/1998/2998元)：
    /// 面板 AscensionRuneGiftWin.updateBuy 直接读 RechargeRewardSys.dataMap[114] 与
    /// AddUpConfig[114][档]，两者缺一就把购买按钮和价格一起隐藏，表现为「符文豪礼没有购买按钮」。
    /// </remarks>
    private static readonly int[] Groups = [50, 54, 55, 59, 61, 64, 68, 69, 75, 100, 101, 102, 114];

    /// <summary>【神龙秘境】特权卡号（ItemConfig 301200 的 useArg，specAttr 236 的唯一来源）。</summary>
    private const int ShenlongEntryPrivilege = 410;

    private static string Key(int group, int index) =>
        $"addup-pull:{group.ToString(CultureInfo.InvariantCulture)}:{index.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>识别本 Helper 接通的直购商品：type12 且 param 的组号在接通清单内。</summary>
    internal static bool IsProduct(int type, int param) =>
        type == 12 && param > 0 && param % 10000 >= 1 && Groups.Contains(param / 10000);

    /// <summary>由 param 还原 AddUp 组号与档位。</summary>
    internal static int Group(int param) => param / 10000;

    /// <summary>由 param 还原档位（接通的组里只有装备赞助带第2档）。</summary>
    internal static int Index(int param) => param % 10000;

    /// <summary>已接通的组号清单，供27/40查询与购买回执枚举。</summary>
    internal static IReadOnlyList<int> SupportedGroups => Groups;

    /// <summary>判断某个 AddUp 组号是否由本 Helper 承载。</summary>
    /// <param name="group">AddUp 组号。</param><returns>属于接通清单时为真。</returns>
    internal static bool IsGroup(int group) => Groups.Contains(group);

    /// <summary>读取并核对 AddUpConfig 档位，组号、档位与 payId 必须与客户端请求自洽。</summary>
    internal static JsonElement Row(GameConfig config, int group, int index, int payId)
    {
        JsonElement table = config.Table("AddUpConfig");
        if (!table.TryGetProperty(group.ToString(CultureInfo.InvariantCulture), out JsonElement gifts) ||
            !gifts.TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out JsonElement row) ||
            RechargePurchaseHelper.Int(row, "type") != group ||
            RechargePurchaseHelper.Int(row, "payId") != payId)
            throw new GameplayException("直购礼包档位不存在或与支付编号不符。");
        return row;
    }

    /// <summary>购买前核对：非不限购档位不允许重复购买；二选一组不允许两档都买；不套用未接入的表现属性条件。</summary>
    internal static void Validate(RoleInfo role, GameConfig config, int group, int index, int payId)
    {
        JsonElement row = Row(config, group, index, payId);
        if (RechargePurchaseHelper.Int(row, "noLimit") <= 0 &&
            role.Game.Counters.GetValueOrDefault(Key(group, index)) != 0)
            throw new GameplayException("该直购礼包已购买。");
        // 组50（法象赞助/筋斗云直升）、组100（装备赞助）在 AddUpBaseConfig 标了 onlyOne=1，
        // 面板底部也写明"以上两个礼包，只能二选一"；原来只校验自身档位，玩家能把98和328都买下来。
        if (RechargePurchaseHelper.Int(row, "noLimit") <= 0 &&
            config.TryEntry("AddUpBaseConfig", group, out JsonElement baseRow) &&
            RechargePurchaseHelper.Int(baseRow, "onlyOne") > 0 &&
            config.TryEntry("AddUpConfig", group, out JsonElement gifts))
        {
            foreach (JsonProperty gift in gifts.EnumerateObject())
            {
                if (!int.TryParse(gift.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int other) ||
                    other == index)
                    continue;
                if (role.Game.Counters.GetValueOrDefault(Key(group, other)) != 0)
                    throw new GameplayException("该礼包两档只能二选一，已购买另一档。");
            }
        }
    }

    /// <summary>枚举某组的每一档及其购买态，供 27/40 按档下发 buyMap/getMap。</summary>
    /// <param name="role">权威角色。</param><param name="config">固定配置。</param><param name="group">AddUp 组号。</param>
    /// <returns>按档位升序排列的(index, 是否已购)。</returns>
    internal static (int Index, bool Bought)[] State(RoleInfo role, GameConfig config, int group)
    {
        if (!config.TryEntry("AddUpConfig", group, out JsonElement gifts) ||
            gifts.ValueKind != JsonValueKind.Object)
            return [];
        List<(int Index, bool Bought)> states = [];
        foreach (JsonProperty gift in gifts.EnumerateObject())
            if (int.TryParse(gift.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int index))
                states.Add((index, Bought(role, config, group, index)));
        states.Sort((left, right) => left.Index.CompareTo(right.Index));
        return states.ToArray();
    }

    /// <summary>在同一候选内发放 AddUpConfig 真实奖励并记录购买事实。</summary>
    internal static void Buy(RoleInfo role, GameConfig config, int group, int index, int payId)
    {
        Validate(role, config, group, index, payId);
        JsonElement row = Row(config, group, index, payId);
        if (!row.TryGetProperty("reward", out JsonElement reward) ||
            reward.ValueKind != JsonValueKind.Array || reward.GetArrayLength() == 0)
            throw new InvalidDataException("直购礼包缺少奖励配置。");
        RewardInfo[] rewards = RechargePurchaseHelper.ReadRewards(role, reward);
        if (rewards.Length == 0)
            throw new InvalidDataException("直购礼包奖励为空。");
        RewardHelper.Apply(role, config, rewards);
        role.Game.Counters[Key(group, index)] = 1;
        // 组61「武王好礼」即周易占卜重置礼包：购买后必须立即把占卜切到新一轮，
        // 否则客户端只看到"已购买"却仍停在抽满的旧轮，表现为"不进入下一轮"。
        if (group == 61)
            ZyDivinationHelper.ResetRoundAfterGift(role, config);
        // 组100「装备赞助」两档改的是两个不同特权：98档(索引1)发301200→TeQuanConfig[410]
        // →specialAttr 236(dragonStEnter)，648档(索引2)发301201→411→237(不朽加码)。
        // 神龙秘境入口只认 236，而客户端 ShenlongjindiPanel.updateActBtn 与
        // SljdPersonalFbEnterWin 都用 RechargeRewardSys.isBuyOneGift(100)（任一族已买即为真）
        // 来隐藏"购买特权"按钮：先买648档就会既进不去、也再买不到98档。
        // 这里按"648档同为神龙秘境赞助"补齐入场特权，避免玩家被永久锁在门外。
        if (group == 100 && index == 2 && !PrivilegeHelper.HasActive(role, ShenlongEntryPrivilege))
            PrivilegeHelper.ActivateTimed(role, config, ShenlongEntryPrivilege, 0, 1);
    }

    /// <summary>读取客户端 27/40 需要的购买状态；不限购档恒为未购买。</summary>
    internal static bool Bought(RoleInfo role, GameConfig config, int group, int index)
    {
        if (config.TryEntry("AddUpConfig", group, out JsonElement gifts) &&
            gifts.TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out JsonElement row) &&
            RechargePurchaseHelper.Int(row, "noLimit") > 0)
            return false;
        return role.Game.Counters.GetValueOrDefault(Key(group, index)) != 0;
    }

    /// <summary>
    /// 登录补齐：已买装备赞助648档（组100第2档）而缺入场特权的角色，补上410。
    /// 该档在旧逻辑下发完301201后，客户端因 isBuyOneGift(100) 为真隐藏了98档购买按钮，
    /// 玩家既进不了神龙秘境也再买不到301200，必须靠这条幂等补齐解开。
    /// </summary>
    /// <param name="role">登录中的权威角色。</param><param name="config">固定配置。</param>
    internal static void EnsureShenlongEntry(RoleInfo role, GameConfig config)
    {
        if (role.Game.Counters.GetValueOrDefault(Key(100, 2)) == 0 ||
            PrivilegeHelper.HasActive(role, ShenlongEntryPrivilege))
            return;
        PrivilegeHelper.ActivateTimed(role, config, ShenlongEntryPrivilege, 0, 1);
    }
}
