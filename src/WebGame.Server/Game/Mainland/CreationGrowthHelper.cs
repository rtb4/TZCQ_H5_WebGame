using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>创世、灭界神境、天赋及创灭神装成长的分支资格和配置来源。</summary>
internal static class CreationGrowthHelper
{
    /// <summary>判断分支是否已由传承选择解锁；同修同时解锁两条成长线。</summary>
    /// <param name="role">角色成长事实。</param><param name="id">1创世或2灭界。</param>
    /// <returns>分支已解锁时为真。</returns>
    internal static bool IsBranchUnlocked(RoleInfo role, int id)
    {
        int choice = role.Game.Counters.GetValueOrDefault("mainland:choice");
        return id is 1 or 2 && (choice == 3 || choice == id);
    }

    /// <summary>判断当前等级是否参与战斗及属性，不将未选择分支的零级初始属性提前生效。</summary>
    /// <param name="role">角色成长事实。</param><param name="type">257至261成长类型。</param>
    /// <param name="id">准确分支编号。</param><returns>该分支当前贡献已激活时为真。</returns>
    internal static bool IsActive(RoleInfo role, int type, int id) => type switch
    {
        257 => IsBranchUnlocked(role, id),
        258 => IsBranchUnlocked(role, 1) && LevelGrowthHelper.Level(role, type, id) > 0,
        259 => IsBranchUnlocked(role, 2) && LevelGrowthHelper.Level(role, type, id) > 0,
        260 or 261 => LevelGrowthHelper.Level(role, type, id) > 0 &&
            role.Game.OpenSystems.Contains(1079),
        _ => false
    };

    /// <summary>按固定神装部位核对成长属性是否有效，卸装不删等级但停止属性贡献。</summary>
    /// <param name="role">角色穿戴事实。</param><param name="config">固定配置。</param>
    /// <param name="type">257至261。</param><param name="id">准确分支。</param>
    /// <returns>真实激活且穿戴条件满足时为真。</returns>
    internal static bool IsActive(RoleInfo role, GameConfig config, int type, int id)
    {
        if (!IsActive(role, type, id))
            return false;
        if (type is not (260 or 261))
            return true;
        JsonElement current = LevelGrowthHelper.Current(role, config, type, id);
        int position = TaskConfigCache.Int(current, "posLimit");
        return IsBranchUnlocked(role, EquipBranch(config, type, id)) &&
            config.Table("DualWorldEquipPosConfig").TryGetProperty(
                position.ToString(CultureInfo.InvariantCulture), out JsonElement slot) &&
            role.Game.Items.Any(item => item.EquipSlot == position && item.Count == 1 &&
                item.ItemId == TaskConfigCache.Int(slot, "equipItemId"));
    }

    /// <summary>验证成长分支、前置层级、对应传承与当前神装穿戴，不依赖展示预览。</summary>
    /// <param name="role">候选角色。</param><param name="config">固定配置。</param>
    /// <param name="type">257神境、258/259天赋或260/261神装成长。</param><param name="id">准确分支编号。</param>
    internal static void RequireGrowth(RoleInfo role, GameConfig config, int type, int id)
    {
        if (type is < 257 or > 261 || !LevelGrowthHelper.Branches(config, type)
                .TryGetProperty(id.ToString(CultureInfo.InvariantCulture), out _))
            throw new GameplayException("创灭成长分支不存在。");
        if (!role.Game.OpenSystems.Contains(1070))
            throw new GameplayException("创世灭界系统尚未开放。");
        int branch = type switch
        {
            257 => id,
            258 => 1,
            259 => 2,
            260 or 261 => EquipBranch(config, type, id),
            _ => 0
        };
        if (!IsBranchUnlocked(role, branch))
            throw new GameplayException("该创灭传承分支尚未解锁。");

        JsonElement current = LevelGrowthHelper.Current(role, config, type, id);
        if (current.TryGetProperty("levelTypeLimit", out JsonElement requirements))
            foreach (JsonElement requirement in requirements.EnumerateArray())
                if (requirement.ValueKind != JsonValueKind.Array || requirement.GetArrayLength() != 3 ||
                    LevelGrowthHelper.Level(role, requirement[0].GetInt32(), requirement[1].GetInt32()) <
                        requirement[2].GetInt32())
                    throw new GameplayException("尚未达到该创灭成长的前置境界。");

        if (type is 260 or 261)
            CreationEquipmentHelper.RequireGrowth(role, config, type, id);
    }

    /// <summary>汇总当前选择分支、已激活天赋及部位成长的真实属性配置。</summary>
    /// <param name="role">角色成长事实。</param><param name="config">固定配置。</param>
    /// <returns>当前等级配置属性；每级替换上一等级，不做历史累加。</returns>
    internal static IEnumerable<KeyValuePair<int, double>> Attributes(RoleInfo role, GameConfig config)
    {
        foreach (int type in new[] { 257, 258, 259, 260, 261 })
            foreach (JsonProperty branch in LevelGrowthHelper.Branches(config, type).EnumerateObject())
            {
                int id = int.Parse(branch.Name, CultureInfo.InvariantCulture);
                if (!IsActive(role, config, type, id))
                    continue;
                JsonElement entry = LevelGrowthHelper.Current(role, config, type, id);
                foreach (KeyValuePair<int, double> attribute in LevelGrowthHelper.Attributes(role, entry))
                    yield return attribute;
                // 两条首天赋的188%仅出现在当前UI说明；各自是独立百分比来源，不能合并取整。
                if (type is 258 or 259 && id == 1)
                {
                    yield return new(54, 18800);
                    yield return new(60, 18800);
                    yield return new(181, 18800);
                }
            }
    }

    /// <summary>通过神装部位映射取得创世或灭界分支，不依据物品名称猜测。</summary>
    /// <param name="config">固定部位配置。</param><param name="type">260或261。</param>
    /// <param name="id">成长分支号。</param><returns>对应传承1或2。</returns>
    private static int EquipBranch(GameConfig config, int type, int id)
    {
        string field = type == 260 ? "upLv" : "upQuality";
        foreach (JsonProperty position in config.Table("DualWorldEquipPosConfig").EnumerateObject())
        {
            JsonElement growth = position.Value.GetProperty(field);
            if (growth.GetProperty("type").GetInt32() == type && growth.GetProperty("id").GetInt32() == id)
                return TaskConfigCache.Int(position.Value, "type");
        }
        return 0;
    }
}
