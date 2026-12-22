using System.Security.Cryptography;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>龙族宝箱、高级龙族宝箱与随机兵器宝箱的抽取口径，概率直接来自道具说明文。</summary>
internal sealed partial class ItemUseHelper
{
    /// <summary>龙族宝箱道具号。</summary>
    private const int DragonChestId = 100011;

    /// <summary>高级龙族宝箱道具号。</summary>
    private const int HighDragonChestId = 100012;

    /// <summary>随机兵器宝箱道具号（归属行会拍卖档的产物，说明为 70/15/10/5 四档兵器）。</summary>
    private const int RandomWeaponChestId = 100010;

    /// <summary>
    /// 按说明档位逐件抽取：龙族宝箱 5%随机圣兵、15%随机神兵、30%随机灵兵、50%兵器碎片；
    /// 高级龙族宝箱 5%随机帝兵、10%随机圣兵、15%随机神兵、20%随机灵兵、50%兵器碎片×3。
    /// 命中后落地成对应的随机兵器箱(100006~100009)或碎片，再由它们各自开箱，与说明的层级一致。
    /// </summary>
    /// <param name="itemId">龙族宝箱或高级龙族宝箱编号。</param>
    /// <param name="count">本次使用的箱子数量。</param>
    /// <returns>合并数量后的奖励。</returns>
    internal static RewardInfo[] DragonChestRewards(int itemId, int count)
    {
        // 权重与件数一一对应 ItemConfig.desc 里展示给玩家的百分比，不做额外放大。
        (int Item, int Weight, int Amount)[] table = itemId switch
        {
            DragonChestId => [(100008, 5, 1), (100007, 15, 1), (100006, 30, 1), (100013, 50, 1)],
            HighDragonChestId => [(100009, 5, 1), (100008, 10, 1), (100007, 15, 1), (100006, 20, 1),
                (100013, 50, 3)],
            RandomWeaponChestId => [(100009, 5, 1), (100008, 10, 1), (100007, 15, 1), (100006, 70, 1)],
            _ => []
        };
        if (table.Length == 0 || count <= 0)
            return [];
        int total = 0;
        foreach ((int _, int weight, int _) in table)
            total += weight;
        Dictionary<int, int> gained = [];
        for (int index = 0; index < count; index++)
        {
            int roll = RandomNumberGenerator.GetInt32(total);
            foreach ((int item, int weight, int amount) in table)
            {
                if (roll >= weight)
                {
                    roll -= weight;
                    continue;
                }
                gained[item] = gained.GetValueOrDefault(item) + amount;
                break;
            }
        }
        return [.. gained.Select(pair => new RewardInfo(1, pair.Key, pair.Value))];
    }

    /// <summary>龙族宝箱系列的统一入口，非这三件道具时返回false交给原分支。</summary>
    /// <param name="context">已通过入口校验的道具上下文。</param>
    /// <returns>识别为龙族宝箱并已抽取时为true。</returns>
    private bool TryUseDragonChest(ItemUseContext context)
    {
        if (context.Request.ItemId is not (DragonChestId or HighDragonChestId or RandomWeaponChestId))
            return false;
        // 配置表里这两件道具的说明与 awardPreview 必须真实存在，避免发到不存在的产物。
        if (!context.Entry.TryGetProperty("awardPreview", out JsonElement preview) ||
            preview.ValueKind != JsonValueKind.Array)
            return false;
        RewardInfo[] rewards = DragonChestRewards(context.Request.ItemId, context.Request.Count);
        if (rewards.Length == 0)
            return false;
        context.Rewards.AddRange(rewards);
        return true;
    }
}
