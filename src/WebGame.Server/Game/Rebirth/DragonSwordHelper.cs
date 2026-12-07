namespace WebGame.Server;

/// <summary>剑修境界面板中独立于等级属性表的永久属性、分身与被动解锁条件。</summary>
internal static class DragonSwordHelper
{
    /// <summary>读取当前最高剑修分身术里程碑，不同时保留低阶技能编号。</summary>
    /// <param name="role">具有剑修等级事实的角色。</param>
    /// <returns>已解锁的最高阶分身技能；尚未达到24级时为零。</returns>
    internal static int CloneSkillId(RoleInfo role)
    {
        int level = LevelGrowthHelper.Level(role, 155, 1);
        // NewSilenceSwordPanel按境界点亮的三个档位属于替换关系，不累计授予旧分身。
        return level >= 30 ? 20150002 : level >= 27 ? 20150001 : level >= 24 ? 20150000 : 0;
    }

    /// <summary>验证剑修UI被动技能是否已到对应境界门槛。</summary>
    /// <param name="role">角色等级事实。</param><param name="skillId">准确技能编号。</param>
    /// <returns>技能属于剑修里程碑且已经解锁时为真。</returns>
    internal static bool IsPassiveUnlocked(RoleInfo role, int skillId)
    {
        int level = LevelGrowthHelper.Level(role, 155, 1);
        return skillId switch
        {
            53090001 => level >= 33,
            53090002 => level >= 36,
            53090003 => level >= 39,
            53090004 => level >= 42,
            _ => false
        };
    }

    /// <summary>读取已解锁的剑修UI永久属性，不把预览等级提前计入面板。</summary>
    /// <param name="role">具有剑修等级事实的角色。</param>
    /// <returns>按UI说明独立结算的原始百分比属性。</returns>
    internal static KeyValuePair<int, double>[] GetAttributes(RoleInfo role)
    {
        int level = LevelGrowthHelper.Level(role, 155, 1);
        List<KeyValuePair<int, double>> attributes = [];

        // 剑修面板里程碑奖励未写入LevelTemplate155.attrs，按已达等级单独保留来源。
        if (level >= 6)
            attributes.Add(new(69, 5000));
        if (level >= 12)
            attributes.Add(new(54, 5000));
        if (level >= 18)
            attributes.Add(new(60, 5000));
        if (level >= 21)
            attributes.Add(new(181, 5000));
        if (level >= 45)
        {
            attributes.Add(new(208, 2000));
            attributes.Add(new(200, 5000));
        }
        return attributes.ToArray();
    }
}
