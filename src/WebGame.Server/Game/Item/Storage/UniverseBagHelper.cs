using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>乾坤袋复用227成长事实，集中解释容量与可收纳道具条件。</summary>
internal static class UniverseBagHelper
{
    internal const int GrowthType = 227;
    internal const string GuideKey = "bag:universe-guide";

    /// <summary>读取乾坤袋当前等级，不创建独立的第二份成长存档。</summary>
    /// <param name="role">候选或已提交角色。</param><returns>当前227/1等级。</returns>
    internal static int Level(RoleInfo role) => LevelGrowthHelper.Level(role, GrowthType, 1);

    /// <summary>读取当前成长配置，拒绝越界等级而非将损坏事实当作未激活。</summary>
    /// <param name="role">拥有成长事实的角色。</param><param name="config">固定客户端配置。</param>
    /// <returns>当前层配置，包括真实普通与特殊属性。</returns>
    internal static JsonElement Current(RoleInfo role, GameConfig config)
    {
        if (!config.Table("LevelTemplate227").GetProperty("227").GetProperty("1")
                .TryGetProperty(Level(role).ToString(CultureInfo.InvariantCulture), out JsonElement current))
            throw new InvalidDataException("乾坤袋等级超出当前配置。");
        return current;
    }

    /// <summary>按当前层特殊属性541读取容量，未激活时没有可用格。</summary>
    /// <param name="role">候选或已提交角色。</param><param name="config">固定客户端配置。</param>
    /// <returns>当前实际可用格数。</returns>
    internal static int Capacity(RoleInfo role, GameConfig config)
    {
        JsonElement current = Current(role, config);
        if (Level(role) <= 0 || !current.TryGetProperty("specAttr", out JsonElement attributes))
            return 0;
        return attributes.EnumerateArray().Where(row => CombatEffectHelper.Number(row, "type") == 541)
            .Sum(row => CombatEffectHelper.Number(row, "value"));
    }

    /// <summary>核对道具明确的ringLv收纳门槛，不按名称猜测收纳类别。</summary>
    /// <param name="role">角色乾坤袋等级事实。</param><param name="config">固定物品及成长配置。</param>
    /// <param name="itemId">真实物品配置编号。</param><returns>已激活且满足收纳门槛时为真。</returns>
    internal static bool CanStore(RoleInfo role, GameConfig config, int itemId)
    {
        int required = CombatEffectHelper.Number(BagHelper.ItemConfig(config, itemId), "ringLv");
        return required > 0 && Level(role) >= required && Capacity(role, config) > 0;
    }

    /// <summary>校验乾坤袋升级专属参数，成本与等级推进继续交给通用成长处理。</summary>
    /// <param name="role">事务候选角色。</param><param name="config">固定配置。</param>
    /// <param name="id">唯一分支一。</param><param name="costType">唯一cost1消耗方式。</param>
    internal static void RequireUpgrade(RoleInfo role, GameConfig config, int id, int costType)
    {
        if (id != 1 || costType != 1 || !role.Game.OpenSystems.Contains(974))
            throw new GameplayException("乾坤袋尚未开启或升级参数无效。");
        _ = Current(role, config);
    }
}
