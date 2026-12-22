using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>五行礼包购买、抽奖及额外奖励执行器；操作均修改外层候选角色。</summary>
internal static class FiveElementsGiftHelper
{
    /// <summary>校验礼包组、开放系统及已恢复的生命周期，拒绝操作未开放组。</summary>
    /// <param name="role">角色候选。</param><param name="config">固定客户端配置。</param>
    /// <param name="groupId">礼包组号1至4。</param><returns>礼包组配置。</returns>
    private static JsonElement RequireGroup(RoleInfo role, GameConfig config, int groupId)
    {
        if (role.PersonalOpenDay <= 0 || groupId is < 1 or > 4 ||
            !config.Table("FiveElementsGiftConfig").TryGetProperty(Key(groupId), out JsonElement gifts) ||
            gifts.ValueKind != JsonValueKind.Object ||
            !config.Table("FiveElementsTypeConfig").TryGetProperty(Key(groupId), out JsonElement type))
            throw new GameplayException("五行礼包尚未开放。");
        int requiredSystem = type.TryGetProperty("openId", out JsonElement openId)
            ? openId.GetInt32() : 642;
        if (!role.Game.OpenSystems.Contains(requiredSystem))
            throw new GameplayException("当前五行礼包组尚未开放。");
        FiveElementsGiftGroupStateInfo state = ReadState(role, groupId);
        if (state.EndTime < 0 ||
            state.EndTime > 0 && state.EndTime <= DateTimeOffset.UtcNow.ToUnixTimeSeconds())
            throw new GameplayException("当前礼包组未开放或已结束。");
        return gifts;
    }

    /// <summary>识别type24五行/灭霸礼包档：param=1000*组号+档位，合购档位为0。</summary>
    /// <param name="config">固定配置。</param><param name="type">充值类型。</param>
    /// <param name="param">业务参数。</param><param name="payId">支付编号。</param>
    /// <returns>三元组与本组档位配置的支付编号一致时为真。</returns>
    public static bool IsProduct(GameConfig config, int type, int param, int payId)
    {
        if (type != 24 || param <= 0)
            return false;
        int groupId = param / 1000;
        int index = param % 1000;
        if (groupId is < 1 or > 4 ||
            !config.Table("FiveElementsTypeConfig").TryGetProperty(Key(groupId), out JsonElement typeRow))
            return false;
        if (index == 0)
            return Int(typeRow, "bundleId") == payId;
        if (index < 1 ||
            !config.Table("FiveElementsGiftConfig").TryGetProperty(Key(groupId), out JsonElement gifts) ||
            gifts.ValueKind != JsonValueKind.Object ||
            !gifts.TryGetProperty(Key(index), out JsonElement entry))
            return false;
        return Int(entry, "index") == index && Int(entry, "payId") == payId;
    }

    /// <summary>购买buyType为1或2的档位，配置奖励、消耗、次数和终身购买位同候选保存。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">礼包及奖励配置。</param>
    /// <param name="groupId">礼包组号。</param><param name="index">配置档位序号。</param>
    public static void BuyWithCurrency(RoleInfo role, GameConfig config, int groupId, int index)
    {
        JsonElement gifts = RequireGroup(role, config, groupId);
        JsonElement entry = Entry(gifts, index);
        int buyType = Int(entry, "buyType");
        if (buyType is not (1 or 2))
            throw new GameplayException("该五行礼包档位需通过充值购买。");
        FiveElementsGiftGroupStateInfo state = State(role, groupId);
        RequireUnpurchased(state, index);
        if (buyType == 2)
            RewardHelper.Consume(role, config, RewardHelper.Read(entry.GetProperty("cost")));
        DeliverGift(role, config, state, index, entry);
        UpdateExtraReward(state, gifts, config.Table("FiveElementsTypeConfig").GetProperty(Key(groupId)));
    }

    /// <summary>完成充值type24的单档或合购，严格按已确认商品参数发放未购配置奖励。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">礼包及支付配置。</param>
    /// <param name="product">确认时建立的准确充值商品。</param>
    public static void BuyRecharge(RoleInfo role, GameConfig config, RechargePurchaseProduct product)
    {
        int groupId = product.Param / 1000;
        int index = product.Param % 1000;
        JsonElement gifts = RequireGroup(role, config, groupId);
        FiveElementsGiftGroupStateInfo state = State(role, groupId);
        if (index > 0)
        {
            JsonElement entry = Entry(gifts, index);
            if (Int(entry, "buyType") != 3 || Int(entry, "payId") != product.PayId)
                throw new GameplayException("五行礼包档位与支付编号不匹配。");
            RequireUnpurchased(state, index);
            DeliverGift(role, config, state, index, entry);
        }
        else
        {
            JsonElement type = config.Table("FiveElementsTypeConfig").GetProperty(Key(groupId));
            if (Int(type, "bundleId") != product.PayId)
                throw new GameplayException("五行礼包合购与支付编号不匹配。");
            JsonElement[] entries = gifts.EnumerateObject().Select(pair => pair.Value)
                .Where(entry => !state.Purchased.ContainsKey(Int(entry, "index"))).ToArray();
            // 合购涵盖全部未购档；资格价格只累计未购付费档，与客户端检查一致。
            long remainingPrice = entries.Where(entry => Int(entry, "buyType") == 3).Sum(entry =>
            {
                int payId = Int(entry, "payId");
                if (payId <= 0)
                    throw new InvalidDataException("五行礼包付费档缺少支付编号。");
                return RechargePurchaseHelper.Row(config, "RechargeListConfig", payId)
                    .GetProperty("rmb").GetInt64();
            });
            if (entries.Length == 0 || remainingPrice < product.Rmb)
                throw new GameplayException("五行礼包合购资格已变化或全部档位已购买。");
            foreach (JsonElement entry in entries)
            {
                int entryIndex = Int(entry, "index");
                DeliverGift(role, config, state, entryIndex, entry);
            }
        }
        UpdateExtraReward(state, gifts, config.Table("FiveElementsTypeConfig").GetProperty(Key(groupId)));
    }

    /// <summary>在充值确认前验证档位或合购资格，避免建立无法兑现的支付意图。</summary>
    /// <param name="role">权威角色快照。</param><param name="config">礼包及价格配置。</param>
    /// <param name="product">候选充值商品。</param>
    public static void ValidateRecharge(RoleInfo role, GameConfig config, RechargePurchaseProduct product)
    {
        int groupId = product.Param / 1000;
        int index = product.Param % 1000;
        JsonElement gifts = RequireGroup(role, config, groupId);
        FiveElementsGiftGroupStateInfo state = ReadState(role, groupId);
        if (index > 0)
        {
            JsonElement entry = Entry(gifts, index);
            if (Int(entry, "buyType") != 3 || Int(entry, "payId") != product.PayId ||
                state.Purchased.ContainsKey(index))
                throw new GameplayException("该五行礼包档位无效或已经购买。");
            return;
        }
        JsonElement type = config.Table("FiveElementsTypeConfig").GetProperty(Key(groupId));
        if (Int(type, "bundleId") != product.PayId)
            throw new GameplayException("五行礼包合购与支付编号不匹配。");
        JsonElement[] entries = gifts.EnumerateObject().Select(pair => pair.Value)
            .Where(entry => Int(entry, "buyType") == 3 &&
                !state.Purchased.ContainsKey(Int(entry, "index"))).ToArray();
        long remainingPrice = entries.Sum(entry =>
        {
            int payId = Int(entry, "payId");
            if (payId <= 0)
                throw new InvalidDataException("五行礼包付费档缺少支付编号。");
            return RechargePurchaseHelper.Row(config, "RechargeListConfig", payId)
                .GetProperty("rmb").GetInt64();
        });
        if (entries.Length == 0 || remainingPrice < product.Rmb)
            throw new GameplayException("五行礼包合购资格不足或档位已全部购买。");
    }

    /// <summary>使用下一抽配置的itemWeight抽取一项，同候选扣次数、保存命中并发奖。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定抽奖配置。</param>
    /// <param name="groupId">礼包组号。</param>
    public static void Lottery(RoleInfo role, GameConfig config, int groupId)
    {
        _ = RequireGroup(role, config, groupId);
        FiveElementsGiftGroupStateInfo state = State(role, groupId);
        if (state.LotteryTime <= 0)
            throw new GameplayException("五行礼包抽奖次数不足。");
        DrawOnce(role, config, groupId, state);
    }

    /// <summary>按配置权重生成并发放一次奖励，记录消费次数和客户端结果索引。</summary>
    /// <param name="role">独立角色候选。</param><param name="config">固定配置。</param>
    /// <param name="groupId">礼包组号。</param><param name="state">本组候选状态。</param>
    private static void DrawOnce(RoleInfo role, GameConfig config, int groupId,
        FiveElementsGiftGroupStateInfo state)
    {
        // 每档终身仅提供一次抽奖，配置行号按本组已完成抽数推进，不反复使用首行权重。
        int drawIndex = checked(state.LotteryIndexHistory.Count + 1);
        if (!config.Table("FiveElementsDrawConfig").GetProperty(Key(groupId))
            .TryGetProperty(Key(drawIndex), out JsonElement entry) ||
            Int(entry, "type") != groupId || Int(entry, "index") != drawIndex)
            throw new InvalidDataException("五行礼包下一抽配置无效。");
        JsonElement draw = entry.GetProperty("itemWeight");
        JsonElement[] weighted = draw.EnumerateArray().ToArray();
        long total = weighted.Sum(row => Int(row, "value"));
        if (total <= 0 || weighted.Any(row => Int(row, "value") < 0))
            throw new InvalidDataException("五行礼包抽奖权重无效。");
        long roll = Random.Shared.NextInt64(total);
        JsonElement selected = default;
        int selectedIndex = 0, position = 0;
        foreach (JsonElement row in weighted)
        {
            position++;
            roll -= Int(row, "value");
            if (roll < 0)
            {
                selected = row.GetProperty("item");
                selectedIndex = position;
                break;
            }
        }
        if (selected.ValueKind == JsonValueKind.Undefined)
            throw new InvalidDataException("五行礼包抽奖权重未覆盖抽取结果。");
        RewardInfo reward = new(selected.GetProperty("type").GetInt32(),
            selected.GetProperty("id").GetInt32(), selected.GetProperty("count").GetInt64());
        RewardHelper.Apply(role, config, [reward]);
        state.LotteryTime--;
        state.LotteryIndexHistory.Add(selectedIndex);
    }

    /// <summary>领取全部购买后的配置额外奖励，领取位与奖励在同一候选保存。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">礼包配置。</param>
    /// <param name="groupId">礼包组号。</param>
    public static void ClaimExtraReward(RoleInfo role, GameConfig config, int groupId)
    {
        JsonElement gifts = RequireGroup(role, config, groupId);
        JsonElement type = config.Table("FiveElementsTypeConfig").GetProperty(Key(groupId));
        FiveElementsGiftGroupStateInfo state = State(role, groupId);
        UpdateExtraReward(state, gifts, type);
        if (state.ExtraRewardState != 1 || !type.TryGetProperty("bundleExtReward", out JsonElement rewards))
            throw new GameplayException("五行礼包额外奖励尚未开放或已经领取。");
        RewardHelper.Apply(role, config, RechargePurchaseHelper.ReadRewards(role, rewards));
        state.ExtraRewardState = 2;
    }

    /// <summary>构建单组客户端状态；缺少状态时返回未初始化的生命周期状态。</summary>
    /// <param name="role">角色快照。</param><param name="groupId">礼包组号。</param>
    /// <returns>候选中单组状态。</returns>
    public static FiveElementsGiftGroupStateInfo State(RoleInfo role, int groupId)
    {
        if (!role.Game.FiveElementsGift.Groups.TryGetValue(groupId, out FiveElementsGiftGroupStateInfo? state))
        {
            state = NewGroupState(groupId);
            role.Game.FiveElementsGift.Groups.Add(groupId, state);
        }
        return Normalize(groupId, state);
    }

    /// <summary>只读取得客户端状态；无状态角色不会因查询而修改运行时对象。</summary>
    /// <param name="role">权威角色快照。</param><param name="groupId">礼包组号。</param>
    /// <returns>已提交状态或未初始化默认值。</returns>
    public static FiveElementsGiftGroupStateInfo ReadState(RoleInfo role, int groupId) =>
        role.Game.FiveElementsGift.Groups.TryGetValue(groupId, out FiveElementsGiftGroupStateInfo? state)
            ? Normalize(groupId, state) : NewGroupState(groupId);

    /// <summary>五行(1)与灭霸手套(2)礼包在本地单服按常开处理，旧档里的-1在此就地升到0。</summary>
    /// <param name="groupId">礼包组号。</param><param name="state">组状态。</param>
    /// <returns>同一实例。</returns>
    private static FiveElementsGiftGroupStateInfo Normalize(int groupId, FiveElementsGiftGroupStateInfo state)
    {
        if (groupId is 1 or 2 && state.EndTime < 0)
            state.EndTime = 0;
        return state;
    }

    /// <summary>新建准确组默认状态；五行(1)与灭霸手套(2)常开，其余灭霸组缺少生命周期事实时保持关闭。</summary>
    /// <param name="groupId">客户端礼包组号。</param><returns>独立未购买状态。</returns>
    private static FiveElementsGiftGroupStateInfo NewGroupState(int groupId) => new()
    {
        EndTime = groupId is 1 or 2 ? 0 : -1
    };

    /// <summary>将配置档位奖励和抽奖次数作为不可分割的购买事实提交到候选。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定配置。</param>
    /// <param name="state">当前组状态。</param><param name="index">档位序号。</param>
    /// <param name="entry">档位配置。</param>
    private static void DeliverGift(RoleInfo role, GameConfig config, FiveElementsGiftGroupStateInfo state,
        int index, JsonElement entry)
    {
        RewardHelper.Apply(role, config, RechargePurchaseHelper.ReadRewards(role, entry.GetProperty("rewards")));
        state.LotteryTime = checked(state.LotteryTime + 1);
        state.Purchased.Add(index, 1);
    }

    /// <summary>同步组内满购后可领取的额外奖励状态。</summary>
    /// <param name="state">单组候选状态。</param><param name="gifts">本组礼包档位配置。</param>
    /// <param name="type">本组额外奖励配置。</param>
    private static void UpdateExtraReward(FiveElementsGiftGroupStateInfo state, JsonElement gifts, JsonElement type)
    {
        if (state.ExtraRewardState == 0 && type.TryGetProperty("bundleExtReward", out _) &&
            state.Purchased.Count == gifts.EnumerateObject().Count())
            state.ExtraRewardState = 1;
    }

    /// <summary>拒绝重复购买已经永久完成的档位。</summary>
    /// <param name="state">礼包状态。</param><param name="index">准确档位号。</param>
    private static void RequireUnpurchased(FiveElementsGiftGroupStateInfo state, int index)
    {
        if (state.Purchased.ContainsKey(index))
            throw new GameplayException("该五行礼包档位已经购买。");
    }

    /// <summary>读取礼包配置中的一基档位。</summary>
    /// <param name="gifts">礼包组配置。</param><param name="index">档位号。</param>
    /// <returns>完整档位配置。</returns>
    private static JsonElement Entry(JsonElement gifts, int index)
    {
        if (index < 1 || !gifts.TryGetProperty(Key(index), out JsonElement entry) ||
            Int(entry, "index") != index)
            throw new GameplayException("五行礼包档位无效。");
        return entry;
    }

    /// <summary>使用不变文化解析配置编号，避免区域格式改变业务键。</summary>
    /// <param name="value">整数。</param><returns>不变文化数字字符串。</returns>
    private static string Key(int value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>读取可选整数配置字段。</summary>
    /// <param name="entry">配置对象。</param><param name="name">字段名称。</param>
    /// <returns>缺失时为零。</returns>
    private static int Int(JsonElement entry, string name) =>
        entry.TryGetProperty(name, out JsonElement value) ? value.GetInt32() : 0;
}
