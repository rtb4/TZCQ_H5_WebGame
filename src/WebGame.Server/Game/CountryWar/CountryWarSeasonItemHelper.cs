namespace WebGame.Server;

/// <summary>国战赛季物品的精确范围及来源季清理。</summary>
internal static partial class CountryWarHelper
{
    /// <summary>只匹配固定ItemConfig中cwsItem=1的107项，永久声望、称号及开天材料不在此列。</summary>
    /// <param name="itemId">物品模板。</param><returns>属于玩法专属清理名单。</returns>
    public static bool IsSeasonItem(int itemId) => itemId is >= 750001 and <= 750010 or >= 750012 and <= 750040 or
        >= 750047 and <= 750048 or >= 751001 and <= 751033 or >= 751101 and <= 751133;

    /// <summary>只清理准确旧赛季来源的专属实例及未领取附件，在同一角色行内提交。</summary>
    /// <param name="role">角色候选。</param><param name="config">物品及邮箱配置。</param><param name="season">已冻结末日快照的旧赛季。</param>
    public static void ExpireSeasonItems(RoleInfo role, GameConfig config, int season)
    {
        if (season <= 0) throw new InvalidDataException("国战清理赛季无效。");
        // 背包、乾坤袋、仓库共用Items；穿戴外观和永久激活事实不属于这些专属消耗道具。
        role.Game.Items.RemoveAll(item => item.CountryWarSeason == season && IsSeasonItem(item.ItemId));
        role.Game.OfflineHangup.Items.RemoveAll(item => item.CountryWarSeason == season && IsSeasonItem(item.ItemId));
        MailHelper.ExpireCountryWarItems(role, config, season);
    }
}
