using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>按加官进爵真实配置管理永久激活事实；普通属性和特殊能力仅取最高已激活档。</summary>
internal static class OfficeHelper
{
    internal const string ActivePrefix = "office:active:";
    internal const int MaximumIndex = 16;

    // 来源为EnnoblementUpConfig各档specDesc；651是神器爆率，不能代替精英再爆概率。
    private static readonly int[] RepeatDropChances =
        [0, 300, 400, 500, 600, 700, 900, 1100, 1300, 1500, 1700, 1900, 2100, 2300, 2500, 2700, 3000];

    /// <summary>读取指定官职的真实激活事实，不因更高官职已激活而补造低档事实。</summary>
    /// <param name="role">候选或已提交的角色。</param>
    /// <param name="index">官职配置编号1至16。</param>
    /// <returns>指定档已经永久激活时为真。</returns>
    internal static bool IsActive(RoleInfo role, int index) =>
        index is >= 1 and <= MaximumIndex &&
        role.Game.Counters.GetValueOrDefault(ActivePrefix + index.ToString(CultureInfo.InvariantCulture)) == 1;

    /// <summary>从当前真实激活集合计算唯一生效官职，不自动激活任何档位。</summary>
    /// <param name="role">角色持久事实。</param>
    /// <param name="config">固定客户端官职配置。</param>
    /// <returns>最高已激活配置编号；尚未激活返回零。</returns>
    internal static int Highest(RoleInfo role, GameConfig config)
    {
        for (int index = MaximumIndex; index >= 1; index--)
            if (IsActive(role, index) &&
                config.Table("EnnoblementUpConfig").TryGetProperty(
                    index.ToString(CultureInfo.InvariantCulture), out _))
                return index;
        return 0;
    }

    /// <summary>在候选内完成资格校验、一次性发奖和激活，任一步失败由外层整体丢弃。</summary>
    /// <param name="role">独立经济候选。</param>
    /// <param name="config">固定官职目录与奖励目录。</param>
    /// <param name="index">客户端选择的准确官职编号。</param>
    /// <returns>本次新激活返回真；已激活的重复操作返回假。</returns>
    internal static bool Activate(RoleInfo role, GameConfig config, int index)
    {
        JsonElement entry = Entry(config, index);
        if (IsActive(role, index))
            return false;
        if (!role.Game.OpenSystems.Contains(910))
            throw new GameplayException("加官进爵尚未开放。");
        // allRmb在本服没有外部支付事实；黄金购买计入card，普通充值卡item不计入官职门槛。
        if (role.Game.Recharge.TotalCardAmount < entry.GetProperty("recharge").GetInt64())
            throw new GameplayException("游戏真充额度尚未达到该官职要求。");
        RewardHelper.Apply(role, config, RewardHelper.Read(entry.GetProperty("rewards")));
        role.Game.Counters[ActivePrefix + index.ToString(CultureInfo.InvariantCulture)] = 1;
        return true;
    }

    /// <summary>仅输出最高官职的普通属性，category2特殊编号不得进入战斗面板。</summary>
    /// <param name="role">角色真实激活事实。</param>
    /// <param name="config">固定官职配置。</param>
    /// <returns>待统一属性层重建的普通属性来源。</returns>
    internal static IEnumerable<KeyValuePair<int, double>> Attributes(RoleInfo role, GameConfig config)
    {
        int index = Highest(role, config);
        if (index == 0)
            yield break;
        foreach (JsonElement attribute in Entry(config, index).GetProperty("attrs").EnumerateArray())
            if (CombatEffectHelper.Number(attribute, "category") != 2)
                yield return new(attribute.GetProperty("type").GetInt32(),
                    attribute.GetProperty("value").GetDouble());
    }

    /// <summary>仅输出最高官职的特殊属性，供原生0/62和实际功能共用同一来源。</summary>
    /// <param name="role">角色激活事实。</param>
    /// <param name="config">固定官职属性目录。</param>
    /// <returns>特殊属性编号及万分比或整数配置值。</returns>
    internal static Dictionary<int, int> SpecialAttributes(RoleInfo role, GameConfig config)
    {
        Dictionary<int, int> result = [];
        int index = Highest(role, config);
        if (index == 0)
            return result;
        foreach (JsonElement attribute in Entry(config, index).GetProperty("attrs").EnumerateArray())
        {
            if (CombatEffectHelper.Number(attribute, "category") != 2)
                continue;
            int type = attribute.GetProperty("type").GetInt32();
            result[type] = checked(result.GetValueOrDefault(type) + attribute.GetProperty("value").GetInt32());
        }
        return result;
    }

    /// <summary>读取最高官职的普通回收元宝加成，不能放大道具及额外特权奖励。</summary>
    /// <param name="role">正在结算回收的真实候选。</param>
    /// <param name="config">固定官职目录。</param>
    /// <returns>特殊属性12的非负万分比。</returns>
    internal static int RecyclingBonus(RoleInfo role, GameConfig config) =>
        Math.Max(0, SpecialAttributes(role, config).GetValueOrDefault(12));

    /// <summary>按明确UI概率提供精英额外掉落判定输入，不包含普通BOSS或至尊怪。</summary>
    /// <param name="role">真实掉落归属角色。</param>
    /// <param name="config">固定官职目录。</param>
    /// <param name="monsterType">MonstersConfig.type；11为客户端mtElite。</param>
    /// <returns>万分比概率，非精英或无官职时为零。</returns>
    internal static int AdditionalDropChance(RoleInfo role, GameConfig config, int monsterType) =>
        monsterType == 11 ? RepeatDropChances[Highest(role, config)] : 0;

    /// <summary>读取神器类别候选的官职爆率，不扩展怪物掉落表或其他物品类别。</summary>
    /// <param name="role">真实击杀归属角色。</param><param name="config">固定物品描述目录。</param>
    /// <param name="itemId">当前已配置掉落的物品编号。</param><returns>神器候选增加的小数概率倍率。</returns>
    internal static double ArtifactDropBonus(RoleInfo role, GameConfig config, int itemId)
    {
        if (!config.Table("ItemConfig").TryGetProperty(
                itemId.ToString(CultureInfo.InvariantCulture), out JsonElement item) ||
            !item.TryGetProperty("descIndex", out JsonElement descriptionId) ||
            !config.Table("ItemDescConfig").TryGetProperty(descriptionId.ToString(), out JsonElement description) ||
            CombatEffectHelper.Number(description, "type") != 91)
            return 0;
        return Math.Max(0, role.Game.Attributes.GetValueOrDefault(651)) / 10000d;
    }

    /// <summary>按最高官职自身的至尊或精英属性判定低血斩杀，不读其他来源的同编号属性。</summary>
    /// <param name="role">真实角色来源。</param>
    /// <param name="config">固定官职目录。</param>
    /// <param name="monsterType">24为至尊，11为精英；其他类型没有官职斩杀。</param>
    /// <param name="hp">本次主动命中前目标当前生命。</param>
    /// <param name="maximumHp">目标权威生命上限。</param>
    /// <returns>严格低于阈值且概率命中时为真；伤害许可仍由调用方验证。</returns>
    internal static bool TryExecute(RoleInfo role, GameConfig config, int monsterType,
        decimal hp, decimal maximumHp)
    {
        if (monsterType is not (24 or 11) || hp <= 0 || maximumHp <= 0)
            return false;
        int index = Highest(role, config);
        if (index == 0)
            return false;
        int thresholdType = monsterType == 24 ? 174 : 176;
        int chanceType = thresholdType + 1;
        JsonElement attributes = Entry(config, index).GetProperty("attrs");
        int threshold = 0, chance = 0;
        foreach (JsonElement attribute in attributes.EnumerateArray())
        {
            if (CombatEffectHelper.Number(attribute, "category") == 2)
                continue;
            int type = attribute.GetProperty("type").GetInt32();
            if (type == thresholdType)
                threshold = attribute.GetProperty("value").GetInt32();
            else if (type == chanceType)
                chance = attribute.GetProperty("value").GetInt32();
        }
        // 先做无溢出生命比例比较；“低于”不包含恰好等于阈值的边界。
        return threshold > 0 && chance > 0 &&
            hp / maximumHp < Math.Clamp(threshold, 0, 10000) / 10000m &&
            Random.Shared.Next(10000) < Math.Clamp(chance, 0, 10000);
    }

    /// <summary>拒绝损坏或伪造的激活事实，不把未知编号默认为有效官职。</summary>
    /// <param name="role">待加载或保存的角色。</param>
    /// <param name="config">固定官职配置。</param>
    /// <exception cref="InvalidDataException">激活键、状态或对应配置无效。</exception>
    internal static void Validate(RoleInfo role, GameConfig config)
    {
        foreach ((string key, int value) in role.Game.Counters)
        {
            if (!key.StartsWith(ActivePrefix, StringComparison.Ordinal))
                continue;
            if (!int.TryParse(key.AsSpan(ActivePrefix.Length), NumberStyles.None,
                    CultureInfo.InvariantCulture, out int index) ||
                index is < 1 or > MaximumIndex || value != 1 ||
                key != ActivePrefix + index.ToString(CultureInfo.InvariantCulture) ||
                !config.Table("EnnoblementUpConfig").TryGetProperty(
                    index.ToString(CultureInfo.InvariantCulture), out _))
                throw new InvalidDataException("加官进爵激活事实无效。");
        }
    }

    /// <summary>查找准确官职配置并拒绝客户端伪造编号。</summary>
    /// <param name="config">固定官职目录。</param>
    /// <param name="index">官职编号。</param>
    /// <returns>对应只读配置行。</returns>
    private static JsonElement Entry(GameConfig config, int index)
    {
        if (index is < 1 or > MaximumIndex ||
            !config.Table("EnnoblementUpConfig").TryGetProperty(
                index.ToString(CultureInfo.InvariantCulture), out JsonElement entry))
            throw new GameplayException("官职配置不存在。");
        return entry;
    }
}
