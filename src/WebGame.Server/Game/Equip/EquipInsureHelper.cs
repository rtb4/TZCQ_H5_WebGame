using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 装备投保（OpenSystemConfig[923] / CustomWinConf[1/12] NewInsurePanel / NewInsureCC）：
/// C4/125 投保（首次免费或消耗追魂玉/流通灵符）、C4/126 自动续保开关，以及成就 type413（270000 装备投保）。
/// </summary>
internal static class EquipInsureHelper
{
    /// <summary>OpenSystemConfig[923] 装备投保：openlevel=0/openday=1/propLimitInfo 大陆>=10/taskLimit 进入第10大陆。</summary>
    internal const int SystemId = 923;

    /// <summary>AchievementTaskConfig[132] 270000 装备投保的 type 枚举值（客户端按服务端下发 state/value 展示）。</summary>
    internal const int TaskType = 413;

    /// <summary>装备投保成功一次的任务事件/绝对进度类别。</summary>
    internal const string TaskEventKind = "equip-insure";

    /// <summary>累计真实成功投保次数（含免费投保），供 type413 任务按绝对事实重算。</summary>
    internal const string CounterKey = "equip-insure:count";

    /// <summary>判断槽位是否在 EquipTypeConfig 声明 insure=1（共 0..9/117/118/120 十三个部位）。</summary>
    /// <param name="config">固定客户端配置。</param><param name="pos">装备槽位。</param>
    /// <returns>该部位允许装备投保时为真。</returns>
    internal static bool IsInsurableSlot(GameConfig config, int pos) =>
        config.Table("EquipTypeConfig").TryGetProperty(pos.ToString(CultureInfo.InvariantCulture),
            out JsonElement slot) &&
        slot.TryGetProperty("insure", out JsonElement insure) && insure.ValueKind == JsonValueKind.Number &&
        insure.GetInt32() == 1;

    /// <summary>读取槽位配置，调用方已确认槽位存在。</summary>
    /// <param name="config">固定客户端配置。</param><param name="pos">装备槽位。</param>
    /// <returns>EquipTypeConfig 条目。</returns>
    private static JsonElement SlotConfig(GameConfig config, int pos) =>
        config.Table("EquipTypeConfig").GetProperty(pos.ToString(CultureInfo.InvariantCulture));

    /// <summary>读取 insuranceCost 的两套消耗方案：方案0 追魂玉，方案1 流通灵符（MoneyConfig[2]）。</summary>
    /// <param name="config">固定客户端配置。</param><param name="pos">装备槽位。</param>
    /// <returns>按配置顺序排列的消耗方案；未配置时为空。</returns>
    private static RewardInfo[][] CostPlans(GameConfig config, int pos)
    {
        JsonElement slot = SlotConfig(config, pos);
        if (!slot.TryGetProperty("insuranceCost", out JsonElement plans) || plans.ValueKind != JsonValueKind.Array)
            return [];
        return plans.EnumerateArray().Where(plan => plan.ValueKind == JsonValueKind.Array)
            .Select(RewardHelper.Read).ToArray();
    }

    /// <summary>核对一套消耗是否足够（与客户端 iBag.isConsumeEnough 相同资源口径）。</summary>
    /// <param name="role">权威角色。</param><param name="config">固定客户端配置。</param><param name="costs">消耗项。</param>
    /// <returns>全部资源均足够时为真。</returns>
    private static bool HasEnough(RoleInfo role, GameConfig config, IEnumerable<RewardInfo> costs)
    {
        foreach (RewardInfo cost in costs)
        {
            if (cost.Count <= 0)
                return false;
            if (cost.Type == 1)
            {
                if (!config.Table("ItemConfig").TryGetProperty(cost.Id.ToString(CultureInfo.InvariantCulture), out _))
                    return false;
                long owned = role.Game.Items.Where(item => item.EquipSlot < 0 &&
                    item.BagType is 1 or 8 or 20 && item.ItemId == cost.Id).Sum(item => (long)item.Count);
                if (owned < cost.Count)
                    return false;
            }
            else if (cost.Type == 0 && cost.Id != 0)
            {
                if ((role.Game.Currencies.FirstOrDefault(item => item.Type == cost.Id)?.Amount ?? 0) < cost.Count)
                    return false;
            }
            else
                return false;
        }
        return true;
    }

    /// <summary>
    /// 与客户端 NewInsureCC.getCost 同口径选择本次投保消耗：
    /// 个人开服日达到 EquipTypeBaseConfig.insureTime（32）时同时消耗两套方案；
    /// 否则方案0（追魂玉）足够时用方案0，不足时回退方案1（流通灵符）。
    /// </summary>
    /// <param name="role">权威角色。</param><param name="config">固定客户端配置。</param><param name="pos">装备槽位。</param>
    /// <returns>本次实际需要扣除的消耗列表。</returns>
    private static RewardInfo[] SelectedCosts(RoleInfo role, GameConfig config, int pos)
    {
        RewardInfo[][] plans = CostPlans(config, pos);
        if (plans.Length == 0)
            return [];
        int insureTime = TaskConfigCache.Int(config.Table("EquipTypeBaseConfig"), "insureTime");
        if (role.PersonalOpenDay >= insureTime)
            return plans.SelectMany(plan => plan).ToArray();
        if (plans[0].Length > 0 && HasEnough(role, config, plans[0]))
            return plans[0];
        return plans.Length > 1 ? plans[1] : plans[0];
    }

    /// <summary>
    /// C4/125 装备投保：校验部位/已穿戴/未投保；insuranceFF=1 且 insureFlag=0 首次免费，
    /// 否则按客户端规则扣除追魂玉或流通灵符；成功后置 Insured/InsureFlag 并累计投保次数。
    /// </summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定客户端配置。</param><param name="pos">装备槽位。</param>
    internal static void Insure(RoleInfo role, GameConfig config, int pos)
    {
        if (!IsInsurableSlot(config, pos))
            throw new GameplayException("该装备部位无法投保。");
        ItemInfo? item = role.Game.Items.SingleOrDefault(value => value.EquipSlot == pos);
        if (item is null)
            throw new GameplayException("请先穿戴装备。");
        if (item.Insured)
            throw new GameplayException("此部位已处于保护中");
        JsonElement slot = SlotConfig(config, pos);
        bool free = TaskConfigCache.Int(slot, "insuranceFF") == 1 && !item.InsureFlag;
        if (!free)
        {
            RewardInfo[] costs = SelectedCosts(role, config, pos);
            if (costs.Length == 0)
                throw new GameplayException("该装备部位没有配置投保消耗。");
            RewardHelper.Consume(role, config, costs);
        }
        item.Insured = true;
        item.InsureFlag = true;
        role.Game.Counters[CounterKey] = role.Game.Counters.GetValueOrDefault(CounterKey) + 1;
        GameplayEventHelper.OnEvent(role, config, new GameplayEvent(TaskEventKind, pos, 1, role.MapId));
    }

    /// <summary>C4/126 自动续保开关：仅已投保装备可设置 0/1，写入实例并由 127/12 同步 insureFlag/isAutoInsure。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定客户端配置。</param>
    /// <param name="pos">装备槽位。</param><param name="autoRenew">1 开启，0 关闭。</param>
    internal static void SetAutoRenew(RoleInfo role, GameConfig config, int pos, int autoRenew)
    {
        if (!IsInsurableSlot(config, pos))
            throw new GameplayException("该装备部位无法投保。");
        if (autoRenew is not (0 or 1))
            throw new GameplayException("自动续保状态无效。");
        ItemInfo? item = role.Game.Items.SingleOrDefault(value => value.EquipSlot == pos);
        if (item is null)
            throw new GameplayException("请先穿戴装备。");
        if (!item.Insured)
            throw new GameplayException("投保成功后可勾选自动续保");
        item.AutoInsure = autoRenew == 1;
    }
}
