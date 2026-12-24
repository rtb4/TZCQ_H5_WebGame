using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>合并 local-20261222 分支新增的直升道具识别与使用。</summary>
internal static partial class LevelGrowthHelper
{
    internal static bool IsJumpItem(JsonElement entry)
    {
        if (CombatEffectHelper.Number(entry, "useType") != 6 ||
            !entry.TryGetProperty("useArg", out JsonElement arguments) ||
            arguments.ValueKind != JsonValueKind.Array || arguments.GetArrayLength() != 1 ||
            arguments[0].ValueKind != JsonValueKind.Array || arguments[0].GetArrayLength() != 3)
            return false;
        int type = arguments[0][0].GetInt32();
        return type != 2 && Types.Contains(type) && arguments[0][1].GetInt32() > 0 &&
            arguments[0][2].GetInt32() > 0;
    }

    internal static void ForceLevel(RoleInfo role, GameConfig config, int type, int branch, int level)
    {
        if (!Types.Contains(type) ||
            !Branches(config, type).TryGetProperty(branch.ToString(CultureInfo.InvariantCulture),
                out JsonElement levels) ||
            !levels.TryGetProperty(level.ToString(CultureInfo.InvariantCulture), out _))
            throw new GameplayException("该直升档位超出成长配置，物品已保留。");
        if (Systems.TryGetValue(type, out int system) && !role.Game.OpenSystems.Contains(system))
            throw new GameplayException("该成长系统尚未开启。");
        role.Game.Counters[$"level-system:{type}:{branch}"] = level;
        GameplayEventHelper.OnEvent(role, config, new GameplayEvent("level-growth", type, 1, role.MapId));
    }

    internal static void UseJumpItem(RoleInfo role, GameConfig config, JsonElement entry, int count)
    {
        if (count != 1 || !IsJumpItem(entry))
            throw new GameplayException("该直升道具的目标成长或使用数量无效，物品已保留。");
        JsonElement target = entry.GetProperty("useArg")[0];
        int type = target[0].GetInt32(), id = target[1].GetInt32(), level = target[2].GetInt32();
        if (!Branches(config, type).TryGetProperty(id.ToString(CultureInfo.InvariantCulture),
                out JsonElement levels) ||
            !levels.TryGetProperty(level.ToString(CultureInfo.InvariantCulture), out _))
            throw new GameplayException("该直升档位超出成长配置，物品已保留。");
        JsonElement baseConfig = config.Entry("LevelTypeBaseConfig", type);
        int sysLimit = CombatEffectHelper.Number(baseConfig, "sysLimit");
        if (Systems.TryGetValue(type, out int system) && !role.Game.OpenSystems.Contains(system) ||
            sysLimit > 0 && !role.Game.OpenSystems.Contains(sysLimit))
            throw new GameplayException("该成长系统尚未开启。");
        if (baseConfig.TryGetProperty("unLockLimit", out JsonElement unlock))
            RequireLevels(role, unlock);
        if (entry.TryGetProperty("cond", out JsonElement conditions))
            GameplayConditionHelper.Require(role, config, conditions);
        int totalLimit = CombatEffectHelper.Number(baseConfig, "totalLvLimit");
        if (totalLimit > 0 && level > totalLimit)
            throw new GameplayException("该直升档位超过成长总上限，物品已保留。");
        if (Level(role, type, id) >= level)
        {
            RewardInfo[] compensation = [];
            if (entry.TryGetProperty("secRecycleRewards", out JsonElement secondary) &&
                secondary.ValueKind == JsonValueKind.Array && secondary.GetArrayLength() > 0)
                compensation = RewardHelper.Read(secondary);
            else if (entry.TryGetProperty("recycleRewards", out JsonElement recycle) &&
                recycle.ValueKind == JsonValueKind.Array && recycle.GetArrayLength() > 0)
                compensation = RewardHelper.Read(recycle);
            if (compensation.Length == 0)
                throw new GameplayException("当前等阶已达到该直升档位，物品已保留。");
            RewardHelper.Apply(role, config, compensation);
            GameplayEventHelper.OnEvent(role, config, new GameplayEvent("item-jump-compensate", type, 1, role.MapId));
            return;
        }
        role.Game.Counters[$"level-system:{type}:{id}"] = level;
        GameplayEventHelper.OnEvent(role, config, new GameplayEvent("level-growth", type, 1, role.MapId));
    }
}
