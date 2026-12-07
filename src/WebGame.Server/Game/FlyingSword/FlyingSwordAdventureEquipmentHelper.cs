using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>奇遇装备基础倍率和真实地图门票优惠，沿现有穿戴及入图候选执行。</summary>
internal static partial class FlyingSwordAdventureHelper
{
    /// <summary>读取ItemDescConfig准确位置，不从物品名称或编号算法猜装备类别。</summary>
    /// <param name="config">固定配置。</param><param name="id">真实物品。</param>
    /// <returns>配置第一穿戴位置。</returns>
    private static int ItemPosition(GameConfig config, int id)
    {
        JsonElement item = Row(config, "ItemConfig", id);
        JsonElement desc = Row(config, "ItemDescConfig", item.GetProperty("descIndex").GetInt32());
        return desc.TryGetProperty("pos", out var positions) && positions.GetArrayLength() > 0
            ? positions[0].GetInt32() : -1;
    }

    /// <summary>按客户端装备基础倍率字段确认目标装备所属系列。</summary>
    /// <param name="config">固定配置。</param><param name="position">真实穿戴位置。</param>
    /// <returns>对应倍率属性编号，未知为零。</returns>
    private static int EquipmentRateType(GameConfig config, int position)
    {
        if (!config.Table("EquipTypeConfig").TryGetProperty(
                position.ToString(CultureInfo.InvariantCulture), out var row) ||
            !row.TryGetProperty("baseRateAttr", out var rates)) return 0;
        return rates.EnumerateArray().Select(value => value.GetInt32())
            .FirstOrDefault(type => type is 793 or 794 or 653 or 795);
    }

    /// <summary>根据当前穿戴实例提供一次装备基础属性倍率，卸下不保留历史额外加成。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param>
    /// <param name="position">本件装备穿戴位置。</param><returns>只应用于baseAttr的倍率。</returns>
    internal static double EquipmentMultiplier(RoleInfo role, GameConfig config, int position)
    {
        int type = EquipmentRateType(config, position);
        int adventure = type switch { 793 => 39, 794 => 40, 653 => 41, 795 => 42, _ => 0 };
        if (adventure == 0 || !Has(role, adventure)) return 1;
        int count = role.Game.Items.Count(item => item.EquipSlot >= 0 &&
            EquipmentRateType(config, item.EquipSlot) == type);
        return 1 + count * (type is 793 or 794 ? .05 : .1);
    }

    /// <summary>将12种普通系列、6种盘古系列的当前穿戴数量映射到现代成长展示。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param>
    /// <param name="index">39至74任务索引。</param><returns>当前该类别穿戴数。</returns>
    private static long EquipmentTaskCount(RoleInfo role, GameConfig config, int index)
    {
        _ = config;
        int[][] positions = index switch
        {
            >= 39 and <= 50 =>
                [[684], [685], [686], [687], [688, 689], [690, 691], [692], [693], [694], [695], [696], [121]],
            >= 51 and <= 62 =>
                [[1082], [1083], [1076], [1077], [1078, 1079], [1080, 1081], [1084], [1085], [1086], [1087], [1088], [1089]],
            >= 63 and <= 68 => [[719], [720], [721], [722], [723], [724]],
            >= 69 and <= 74 => [[725], [726], [727], [728], [729], [730]],
            _ => []
        };
        if (positions.Length == 0) return 0;
        int start = index < 51 ? 39 : index < 63 ? 51 : index < 69 ? 63 : 69;
        return role.Game.Items.Count(item => positions[index - start].Contains(item.EquipSlot));
    }

    /// <summary>在入图保存候选内应用西游灵符半价和盘古门票概率返还；预览不抽随机。</summary>
    /// <param name="role">角色候选。</param><param name="config">固定配置。</param>
    /// <param name="instanceId">目标副本编号。</param><param name="costs">已选定的真实入图成本。</param>
    /// <param name="consumeCosts">实际提交才可抽返还结果。</param>
    /// <returns>本次实际扣除成本，随机免扣等价同次消费后返还。</returns>
    internal static RewardInfo[] AdjustEntryCosts(RoleInfo role, GameConfig config, int instanceId,
        IEnumerable<RewardInfo> costs, bool consumeCosts = true)
    {
        RewardInfo[] result = costs.ToArray();
        bool west = Row(config, "AccHighClassConfig", 1).GetProperty("maps").EnumerateArray()
            .Any(map => map[0].GetInt32() == instanceId);
        if (west && Has(role, 28))
            result = result.Select(cost => cost.Type == 0 && cost.Id == 33
                ? cost with { Count = Math.Max(1, cost.Count / 2) } : cost).ToArray();
        bool pangu = config.Table("FairylandFbConfig").TryGetProperty(
            instanceId.ToString(CultureInfo.InvariantCulture), out _);
        if (consumeCosts && pangu && Has(role, 29) && result.Any(cost => cost.Type == 1))
        {
            // 先按原票校验足额，不能让无票玩家通过反复请求试抽免费入场。
            foreach (var group in result.Where(cost => cost.Type == 1).GroupBy(cost => cost.Id))
                if (ItemAmount(role, group.Key) < group.Sum(cost => cost.Count))
                    throw new GameplayException("进入盘古地图的门票不足。");
            if (Random.Shared.Next(100) < Rules.GetProperty("unknownEffectRate").GetInt32())
                result = result.Where(cost => cost.Type != 1).ToArray();
        }
        return result;
    }
}
