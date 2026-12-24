using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 热血神剑（273500~273505）的品阶锻造与终极幻武激活。
/// </summary>
/// <remarks>
/// ItemConfig 里五块「热血神玉」（275004/275000/275001/275002/275003）的 useType 都是 0，
/// 说明文案是“在[合成]提升品阶”，但 ComposeConfig/ComposeTabConfig/ItemComposeUidConfig
/// 三张合成表都没有这条配方，客户端因此只会把玉当材料，按使用没有任何反应。
/// 这里按 ItemConfig 描述给出的唯一升级链在服务端落地：消耗一颗玉，把背包/身上的
/// 低一阶神剑就地改成高一阶；273505 终极再走装扮 16（[幻武]热血神剑·终极）激活。
/// </remarks>
internal static class BloodSwordHelper
{
    /// <summary>终极品阶神剑的道具号。</summary>
    public const int FinalSwordId = 273505;

    /// <summary>ZhuangBanId 里 [幻武]热血神剑·终极 的装扮编号。</summary>
    private const int FinalDressId = 16;

    /// <summary>热血神玉 → (需持有的低阶剑, 锻造后的高阶剑)。</summary>
    private static readonly (int Jade, int From, int To)[] Chain =
    [
        (275004, 273501, 273500),
        (275000, 273500, 273502),
        (275001, 273502, 273503),
        (275002, 273503, 273504),
        (275003, 273504, 273505)
    ];

    /// <summary>是否为五块热血神玉之一。</summary>
    /// <param name="itemId">道具编号。</param>
    public static bool IsJade(int itemId) => Chain.Any(step => step.Jade == itemId);

    /// <summary>是否为链条里还能继续升阶的神剑本体（273501~273504）。</summary>
    /// <param name="itemId">道具编号。</param>
    public static bool IsSword(int itemId) => Chain.Any(step => step.From == itemId);

    /// <summary>双击神剑本体：扣对应热血神玉，产出高一阶；末阶直接折成幻武。</summary>
    /// <param name="role">事务内候选角色。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="swordId">被双击的神剑编号。</param>
    /// <param name="count">本次使用数量，只允许一把。</param>
    public static void ForgeBySword(RoleInfo role, GameConfig config, int swordId, int count)
    {
        if (count != 1)
            throw new GameplayException("热血神剑一次只能锻造一阶，物品已保留。");
        (int Jade, int From, int To) step = Chain.FirstOrDefault(value => value.From == swordId);
        if (step.Jade == 0)
            throw new GameplayException("该神剑已到最高品阶，物品已保留。");
        // 被点的这把剑已由ItemUseHelper.Use在效果前扣除，这里只扣玉并给出高一阶产物。
        long jade = role.Game.Items.Where(item => item.ItemId == step.Jade)
            .Sum(item => (long)item.Count);
        if (jade < 1)
            throw new GameplayException($"锻造{Name(config, step.From)}需要{Name(config, step.Jade)}，物品已保留。");
        RewardHelper.Consume(role, config, [new RewardInfo(1, step.Jade, 1)]);
        if (step.To == FinalSwordId)
        {
            // 终极不再产出可装备武器，直接点亮幻武16。
            DressHelper.Activate(role, config, FinalDressId, sourceItemId: 0, sourceConsumed: true);
            EnsureWorn(role);
            UIMessage.SendLogger($"热血神剑点击锻造：{step.From}→终极幻武{FinalDressId} 玉={step.Jade}");
            return;
        }
        RewardHelper.Apply(role, config, [new RewardInfo(1, step.To, 1)]);
        UIMessage.SendLogger($"热血神剑点击锻造：{step.From}→{step.To} 玉={step.Jade}");
    }

    /// <summary>按配置文案锻造一阶：扣一颗玉，把已有神剑就地提升。</summary>
    /// <param name="role">事务内候选角色。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="entry">热血神玉的 ItemConfig 原始项。</param>
    /// <param name="count">本次使用数量，只允许一颗。</param>
    /// <exception cref="GameplayException">链条方向、数量或持有神剑不满足时保留全部物品。</exception>
    public static void Forge(RoleInfo role, GameConfig config, JsonElement entry, int count)
    {
        int jadeId = entry.GetProperty("id").GetInt32();
        (int Jade, int From, int To) step = Chain.FirstOrDefault(value => value.Jade == jadeId);
        if (step.Jade == 0)
            throw new GameplayException("该热血神玉的锻造方向未确认，物品已保留。");
        if (count != 1)
            throw new GameplayException("热血神玉一次只能锻造一阶，物品已保留。");
        // 源玉已由ItemUseHelper.Use在调用效果前扣除，这里不能再扣一次，否则整批回滚成“道具不足”。
        ItemInfo? sword = role.Game.Items.FirstOrDefault(item => item.ItemId == step.From);
        if (sword is null)
        {
            // 低阶剑本身只有首充(FirstRechargeRewardConfig[1])一条产出线，买过玉却没有剑的
            // 角色会卡在第一步。这里让玉直接兑出对应品阶的剑，保证“有玉必可用”。
            RewardHelper.Apply(role, config, [new RewardInfo(1, step.To, 1)]);
            UIMessage.SendLogger($"热血神剑补发：无{step.From}，玉{jadeId}直接发放{step.To}");
            return;
        }
        if (sword.Count != 1)
            throw new GameplayException("神剑数量异常，物品已保留。");
        // 最后一步不再产出可装备的273505：ItemConfig说明是“在[装扮]-[幻武]激活”，
        // 直接点亮幻武16并把身上/背包里的八卦剑收走，避免玩家得到一把可穿戴的终极武器。
        if (step.To == FinalSwordId)
        {
            ActivateFromSword(role, config, sword);
            UIMessage.SendLogger($"热血神剑锻造：{step.From}→终极幻武{FinalDressId} 玉={jadeId}");
            return;
        }
        // 就地改阶而不是换新实例：保留原实例的孔位/星级/绑定等附属状态，客户端只看到品阶变化。
        sword.ItemId = step.To;
        UIMessage.SendLogger($"热血神剑锻造：{step.From}→{step.To} uid={sword.Uid} 玉={jadeId}");
    }

    /// <summary>把终极神剑激活为装扮 16（幻武），并消耗这把剑。</summary>
    /// <param name="role">事务内候选角色。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="count">本次使用数量，只允许一把。</param>
    public static void ActivateFinal(RoleInfo role, GameConfig config, int count)
    {
        if (count != 1)
            throw new GameplayException("热血神剑·终极一次只能激活一把。");
        if (DressHelper.IsActive(role, FinalDressId))
            throw new GameplayException("热血神剑·终极已经激活。");
        // 剑本身就是激活来源，不再要求装扮表里的 cost（270506 是首充礼包那条线的材料）。
        // 源剑已由ItemUseHelper在调用效果前扣除，此处只记录激活事实。
        // 剑的ItemConfig没有useArg，DressHelper的“物品与装扮编号匹配”校验会拒绝声明来源；
        // 来源剑已由本方法自己收走，这里以sourceConsumed=true且不声明来源的方式点亮。
        DressHelper.Activate(role, config, FinalDressId, sourceItemId: 0, sourceConsumed: true);
        EnsureWorn(role);
        UIMessage.SendLogger($"热血神剑·终极激活：装扮{FinalDressId}");
    }

    /// <summary>把一把已持有的剑折成幻武：点亮装扮16并收走这把剑。</summary>
    /// <param name="role">事务内候选角色。</param>
    /// <param name="config">固定配置。</param>
    /// <param name="sword">被消耗的剑实例，可能正穿在身上。</param>
    private static void ActivateFromSword(RoleInfo role, GameConfig config, ItemInfo sword)
    {
        // 剑的ItemConfig没有useArg，DressHelper的“物品与装扮编号匹配”校验会拒绝声明来源；
        // 来源剑已由本方法自己收走，这里以sourceConsumed=true且不声明来源的方式点亮。
        if (!DressHelper.IsActive(role, FinalDressId))
            DressHelper.Activate(role, config, FinalDressId, sourceItemId: 0, sourceConsumed: true);
        // 穿在身上的剑先退回背包位再按库存删除，避免留下EquipSlot与Index互相矛盾的实例。
        int itemId = sword.ItemId;
        if (sword.EquipSlot >= 0)
            sword.EquipSlot = -1;
        BagHelper.RemoveById(role, itemId, 1);
        EnsureWorn(role);
    }

    /// <summary>武器外观位还空着就自动幻化，避免激活后玩家看不到剑形。</summary>
    /// <param name="role">事务内候选角色。</param>
    private static void EnsureWorn(RoleInfo role)
    {
        // 装扮16的pos=2且没有autowear，若玩家已有其他幻武就不抢位。
        if (role.Game.Dress.WornByPosition.GetValueOrDefault(2) == 0 &&
            role.Game.Dress.Activated.ContainsKey(FinalDressId))
            role.Game.Dress.WornByPosition[2] = FinalDressId;
    }

    /// <summary>登录清账：历史上已经发到背包/身上的终极剑一律折成幻武16，不再保留可穿戴武器。</summary>
    /// <param name="role">登录候选角色。</param>
    /// <param name="config">固定配置。</param>
    public static void NormalizeFinalSword(RoleInfo role, GameConfig config)
    {
        ItemInfo[] swords = role.Game.Items.Where(item => item.ItemId == FinalSwordId).ToArray();
        if (swords.Length == 0)
            return;
        // 剑的ItemConfig没有useArg，DressHelper的“物品与装扮编号匹配”校验会拒绝声明来源；
        // 来源剑由本方法下方的RemoveById收走，这里以sourceConsumed=true且不声明来源的方式点亮。
        if (!DressHelper.IsActive(role, FinalDressId))
            DressHelper.Activate(role, config, FinalDressId, sourceItemId: 0, sourceConsumed: true);
        foreach (ItemInfo sword in swords)
            if (sword.EquipSlot >= 0)
                sword.EquipSlot = -1;
        BagHelper.RemoveById(role, FinalSwordId, swords.Sum(sword => sword.Count));
        EnsureWorn(role);
        UIMessage.SendLogger($"热血神剑终极折为幻武：角色{role.ActorId} 装扮{FinalDressId} 收走{swords.Length}把");
    }

    /// <summary>读取道具名用于报错，缺配置时退回编号。</summary>
    /// <param name="config">固定配置。</param>
    /// <param name="itemId">道具编号。</param>
    private static string Name(GameConfig config, int itemId) =>
        BagHelper.ItemConfig(config, itemId).TryGetProperty("name", out JsonElement name) &&
        name.ValueKind == JsonValueKind.String
            ? name.GetString() ?? itemId.ToString()
            : itemId.ToString();

}
