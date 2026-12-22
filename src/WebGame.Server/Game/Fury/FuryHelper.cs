using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 狂暴之力（原生 FuryCC，系统号 7）：按 ViolentLevelConfig 逐档激活，档位保存在角色 Counters。
/// C7/20 携带目标档位与成本来源，S7/22 下发已购档位；属性由统一面板从当前档位重建，不叠历史档。
/// </summary>
internal static class FuryHelper
{
    private const string LevelKey = "fury:level";

    /// <summary>已激活的最高档位；零表示尚未激活。</summary>
    public static int Level(RoleInfo role) => Math.Clamp(role.Game.Counters.GetValueOrDefault(LevelKey), 0, 3);

    /// <summary>读取固定档位配置，档位不存在时阻止激活而不是猜配置。</summary>
    private static JsonElement Row(GameConfig config, int level) =>
        config.Entry("ViolentLevelConfig", level);

    /// <summary>C7/20：按客户端选择的成本来源购买指定档位，只推进到更高档。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定客户端配置。</param>
    /// <param name="level">目标档位1..3。</param>
    /// <param name="costMode">2表示优先使用 costs2 道具，1表示使用 costs。</param>
    public static void Buy(RoleInfo role, GameConfig config, int level, int costMode)
    {
        int current = Level(role);
        if (level is < 1 or > 3)
            throw new GameplayException("狂暴之力档位无效。");
        if (level <= current)
            throw new GameplayException("该档狂暴之力已经激活。");
        JsonElement row = Row(config, level);
        // 客户端 FuryItem.onBuy 在持有 costs2 道具时传2，否则传1；服务端按同一事实扣费。
        string field = costMode == 2 && row.TryGetProperty("costs2", out _) ? "costs2" : "costs";
        if (!row.TryGetProperty(field, out JsonElement costs))
            throw new GameplayException("狂暴之力的激活成本无效。");
        RewardInfo[] required = RewardHelper.Read(costs);
        if (required.Length == 0)
            throw new GameplayException("狂暴之力的激活成本无效。");
        // 先验证并扣除成本，再在聚合事务内推进档位；任一失败整个候选被丢弃。
        RewardHelper.Consume(role, config, required);
        role.Game.Counters[LevelKey] = level;
    }

    /// <summary>当前档位的常驻属性来源；档位为替换式成长，低档属性不重复叠加。</summary>
    /// <remarks>specAttrs 带有 category（专属战斗效果），不属于普通面板属性，本模块不擅自展开。</remarks>
    public static KeyValuePair<int, double>[] Attributes(RoleInfo role, GameConfig config)
    {
        int level = Level(role);
        if (level <= 0)
            return [];
        JsonElement row = Row(config, level);
        if (!row.TryGetProperty("attrs", out JsonElement rows) || rows.ValueKind != JsonValueKind.Array)
            return [];
        List<KeyValuePair<int, double>> result = [];
        foreach (JsonElement attribute in rows.EnumerateArray())
            result.Add(new(attribute.GetProperty("type").GetInt32(),
                attribute.GetProperty("value").GetDouble()));
        return result.ToArray();
    }

    /// <summary>S7/22 的权威状态：仅已购档位一个整数。</summary>
    public static int[] State(RoleInfo role) => [Level(role)];
}
