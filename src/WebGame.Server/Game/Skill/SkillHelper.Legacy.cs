using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>转职遗典依据awardPreview与当前分支技能成本兑换，不能直接伪造学习。</summary>
internal static partial class SkillHelper
{
    /// <summary>识别赞助发放的三职业三档遗典。</summary>
    /// <param name="id">物品编号。</param><returns>已核对遗典时为true。</returns>
    public static bool IsLegacyBook(int id) => id is >= 600006 and <= 600014;

    /// <summary>转职后只兑换唯一匹配当前job/subJob的预览职业书，技能仍由2/45学习。</summary>
    /// <param name="role">已经扣除源遗典的独立候选。</param><param name="config">固定配置。</param>
    /// <param name="item">遗典原始项。</param><param name="count">使用数量。</param>
    /// <returns>唯一对应分支职业书奖励。</returns>
    public static RewardInfo[] ExchangeLegacyBook(RoleInfo role, GameConfig config, JsonElement item, int count)
    {
        int itemId = item.GetProperty("id").GetInt32();
        if (!IsLegacyBook(itemId) || role.Game.SubJob == 0 || count < 1)
            throw new GameplayException("请先完成职业转职，遗典已保留。");
        HashSet<int> previews = RewardHelper.Read(item.GetProperty("awardPreview"))
            .Where(value => value.Type == 1 && value.Count == 1).Select(value => value.Id).ToHashSet();
        HashSet<int> matches = [];
        foreach (JsonProperty index in config.Table("SkillLevelConfig").EnumerateObject())
        {
            int slot = int.Parse(index.Name, CultureInfo.InvariantCulture);
            if (!TryLevelConfig(config, slot, 1, role.Job, role.Game.SubJob, out JsonElement skill) ||
                !skill.TryGetProperty("cost", out JsonElement costs))
                continue;
            foreach (RewardInfo cost in RewardHelper.Read(costs))
                if (cost.Type == 1 && cost.Count == 1 && previews.Contains(cost.Id))
                    matches.Add(cost.Id);
        }
        if (matches.Count != 1)
            throw new GameplayException("遗典没有唯一匹配当前职业的兑换配置，物品已保留。");
        return [new RewardInfo(1, matches.Single(), count)];
    }
}
