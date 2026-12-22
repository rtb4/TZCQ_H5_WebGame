using System.Globalization;
using System.Numerics;

namespace WebGame.Server;

/// <summary>
/// 神龙启示录（taskType 99/100）里那些“按角色已有玩法事实取值”的任务。
/// 这些任务的完成条件不是一次性事件，而是当前状态：砸金猪累计次数、五绝等级、仙阶、
/// 称号等级、占卜次数、成长总等级等。集中放在这里，TaskConfigCache 只判“有没有事实源”，
/// TaskHelper.Refresh 只取当前值，避免每个类型在分类表里再散一份映射。
/// </summary>
internal static class TaskFactHelper
{
    /// <summary>该任务类型是否已有可核对的角色事实。</summary>
    /// <param name="type">SystemTypeTaskConfig.type。</param>
    /// <returns>已接入时为真。</returns>
    internal static bool Supports(int type) => type is
        // 砸金猪累计次数（stronger:pig:total）
        351 or
        // 龙神聚灵总等级（level-system:220 全分支和）
        229 or
        // 五绝通神各系等级（five-supreme:{index}）
        399 or
        // 九重天劫仙阶（heaven-trial:level）
        397 or
        // 任意超值称号激活（stronger:title:{index}）
        393 or
        // 周易占卜做过一次（zy-divination:draws:*）
        419 or
        // 激活任意美女图鉴（atlas:1:{id}）
        416 or
        // 龙神装备穿戴：囚牛/睚眦面甲、囚牛一套首饰、狻猊首饰总阶级
        24 or 318 or 248 or
        // 龙神珍宝镶嵌总等级、已激活孔位数
        408 or 411;

    /// <summary>取任务当前进度值（未封顶，由调用方按 target 收敛）。</summary>
    /// <param name="role">事务候选或已提交角色。</param>
    /// <param name="config">固定配置。</param>
    /// <param name="type">任务类型。</param>
    /// <param name="ids">param 解析出的整数参数。</param>
    /// <param name="target">任务目标值，部分类型用它表示分支数量。</param>
    /// <returns>当前进度；没有事实源时为0。</returns>
    internal static int Value(RoleInfo role, GameConfig config, int type, int[] ids, int target) => type switch
    {
        351 => Math.Max(0, role.Game.Counters.GetValueOrDefault("stronger:pig:total")),
        229 => GrowthTypeTotal(role, ids),
        399 => FiveSupremeReached(role, config, ids, target),
        397 => Math.Max(0, role.Game.Counters.GetValueOrDefault("heaven-trial:level")),
        393 => ids.Count(index => StrongerGrowthHelper.TitleLevel(role, index) > 0),
        419 => DivinationStarted(role),
        416 => ids.Count(id => StrongerAtlasHelper.Level(role, id) > 0),
        24 or 318 => DragonWorn(role, ids),
        248 => DragonWornRank(role, config, ids),
        408 => InlayRankTotal(role, config),
        411 => InlayFilled(role, config),
        _ => 0
    };

    /// <summary>龙神装备位里已穿戴的件数；param 是 DragonSonTypeConfig.poss 的槽位号。</summary>
    /// <param name="role">角色事实。</param><param name="ids">龙神装备槽位列表。</param>
    /// <returns>已穿戴的槽位数。</returns>
    private static int DragonWorn(RoleInfo role, int[] ids) =>
        ids.Count(slot => role.Game.Items.Any(item => item.EquipSlot == slot));

    /// <summary>龙神首饰总阶级；按槽位内穿戴物品的 itemRank（即N阶）求和。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param><param name="ids">首饰槽位列表。</param>
    /// <returns>阶级之和。</returns>
    private static int DragonWornRank(RoleInfo role, GameConfig config, int[] ids)
    {
        int total = 0;
        foreach (int slot in ids)
            foreach (var item in role.Game.Items.Where(item => item.EquipSlot == slot))
                total += Math.Max(0, CombatEffectHelper.Number(BagHelper.ItemConfig(config, item.ItemId), "itemRank"));
        return total;
    }

    /// <summary>龙神珍宝镶嵌的总等级；珍宝 itemRank 就是“N级”。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param>
    /// <returns>已镶嵌珍宝等级之和。</returns>
    private static int InlayRankTotal(RoleInfo role, GameConfig config)
    {
        int total = 0;
        foreach (int pos in DragonSonInlayHelper.Positions(config))
        {
            int inlaid = DragonSonInlayHelper.Inlaid(role, pos);
            if (inlaid > 0)
                total += Math.Max(0, CombatEffectHelper.Number(BagHelper.ItemConfig(config, inlaid), "itemRank"));
        }
        return total;
    }

    /// <summary>已镶嵌珍宝的孔位数量。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param>
    /// <returns>非空孔位数。</returns>
    private static int InlayFilled(RoleInfo role, GameConfig config) =>
        DragonSonInlayHelper.Positions(config).Count(pos => DragonSonInlayHelper.Inlaid(role, pos) > 0);

    /// <summary>某一成长类型下全部当前等级之和；param 缺省或分支不存在时为零。</summary>
    /// <param name="role">角色事实。</param><param name="ids">param 列表，首元素是成长 type。</param>
    /// <returns>等级之和。</returns>
    private static int GrowthTypeTotal(RoleInfo role, int[] ids)
    {
        if (ids.Length == 0 || ids[0] <= 0) return 0;
        string prefix = "level-system:" + ids[0].ToString(CultureInfo.InvariantCulture) + ":";
        return role.Game.Counters
            .Where(pair => pair.Key.StartsWith(prefix, StringComparison.Ordinal))
            .Sum(pair => Math.Max(0, pair.Value));
    }

    /// <summary>五绝分支里达到目标等级的支数；param 首元素是目标等级，未给出时按18级。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param>
    /// <param name="ids">param 列表。</param><param name="target">需要的支数。</param>
    /// <returns>已达标的支数。</returns>
    private static int FiveSupremeReached(RoleInfo role, GameConfig config, int[] ids, int target)
    {
        int need = ids.Length > 0 && ids[0] > 0 ? ids[0] : 18;
        int count = 0;
        foreach (var branch in config.Table("FiveSupremeLevelConfig").EnumerateObject())
            if (role.Game.Counters.GetValueOrDefault($"five-supreme:{branch.Name}") >= need) count++;
        return Math.Min(Math.Max(0, target), count);
    }

    /// <summary>是否至少完成过一次周易占卜；按已抽签位图统计，跨周期不清零历史。</summary>
    /// <param name="role">角色事实。</param>
    /// <returns>抽过任意一签为1，否则0。</returns>
    private static int DivinationStarted(RoleInfo role)
    {
        string prefix = ZyDivinationHelper.Prefix + "draws:";
        foreach (var pair in role.Game.Counters)
            if (pair.Key.StartsWith(prefix, StringComparison.Ordinal) &&
                BitOperations.PopCount((uint)Math.Max(0, pair.Value)) > 0)
                return 1;
        return 0;
    }
}
