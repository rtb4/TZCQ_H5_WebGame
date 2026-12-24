using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 终极武器/铠甲宝箱（10727/10728）的服务端抽取分流。
/// 客户端原文为“使用后可随机获得一件35~70阶的武器/铠甲，最高可获得【玄冥】系列”，
/// 真实掉落由本地抽奖界面按 useArg.dropId 计算，服务端没有对应掉落权重表。
/// 这里按 ItemConfig 的 itemRank 与编号规律解析全部候选（1000RR1 武器 / 1000RR2 铠甲），
/// 在说明明确给出的 35~70 阶区间内等概率抽取一件，最高档即 awardPreview 的 70 阶。
/// </summary>
internal sealed partial class ItemUseHelper
{
    private const int UltimateBoxMinRank = 35;
    private const int UltimateBoxMaxRank = 70;

    /// <summary>识别终极武器/铠甲宝箱。true 的 id 才会进入抽取。</summary>
    internal static bool IsUltimateBox(int itemId) => itemId is 10727 or 10728;

    /// <summary>
    /// 按宝箱类型为每个箱子抽取一件对应部位的装备，写入 context.Rewards。
    /// 候选编号从 ItemConfig 按 itemRank 与末位部位标记校验，必须使用真实存在的配置编号，
    /// 不按字符串拼接虚构道具；找不到任何候选时抛业务异常并保留物品。
    /// </summary>
    private void UseUltimateBox(ItemUseContext context)
    {
        int suffix = context.Request.ItemId == 10727 ? 1 : 2;   // 1=武器（斩），2=铠甲（流风·甲）
        JsonElement items = config.Table("ItemConfig");
        List<int> candidates = [];
        for (int rank = UltimateBoxMinRank; rank <= UltimateBoxMaxRank; rank++)
        {
            // 真实编号规律：35阶=1000351/1000352，70阶=1000701/1000702（1000000 + 阶数*10 + 部位）。
            int id = 1000000 + rank * 10 + suffix;
            if (items.TryGetProperty(id.ToString(CultureInfo.InvariantCulture), out JsonElement entry) &&
                entry.ValueKind == JsonValueKind.Object &&
                entry.TryGetProperty("itemRank", out JsonElement rankValue) &&
                rankValue.TryInt32(out int actualRank) && actualRank == rank)
                candidates.Add(id);
        }
        if (candidates.Count == 0)
            throw new GameplayException("终极宝箱的装备候选配置缺失，物品已保留。");
        for (int index = 0; index < context.Request.Count; index++)
            context.Rewards.Add(new RewardInfo(1, candidates[Random.Shared.Next(candidates.Count)], 1));
    }
}
