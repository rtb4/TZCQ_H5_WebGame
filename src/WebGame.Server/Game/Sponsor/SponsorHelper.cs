using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>白嫖赞助持久状态；付费军神不在本模块自动激活。</summary>
public sealed class SponsorStateInfo
{
    /// <summary>已经激活的前五档赞助编号。</summary>
    public HashSet<int> Active = [];

    /// <summary>复制激活事实，候选奖励失败不影响在线状态。</summary>
    /// <returns>独立状态副本。</returns>
    public SponsorStateInfo Clone() => new() { Active = [.. Active] };

    /// <summary>拒绝不属于本轮前五档的存档事实，不静默激活付费军神。</summary>
    public void Validate()
    {
        if (Active is null || Active.Any(index => index is < 1 or > 5))
            throw new InvalidDataException("赞助存档包含无效档位。");
    }
}

/// <summary>以FreeSponsorConfig和真实职业分支执行赞助成本、奖励及重复卡回收。</summary>
internal static class SponsorHelper
{
    /// <summary>检查前五档的持久激活事实。</summary>
    /// <param name="role">角色候选或已提交快照。</param><param name="index">赞助档位。</param>
    /// <returns>该档已激活时为true。</returns>
    public static bool IsActive(RoleInfo role, int index) => role.Game.Sponsor.Active.Contains(index);

    /// <summary>按27/95灵符入口激活一档；同一候选内扣费发奖。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定配置。</param>
    /// <param name="index">前五档编号。</param>
    public static void ActivateByCurrency(RoleInfo role, GameConfig config, int index)
    {
        JsonElement entry = Entry(config, index);
        if (IsActive(role, index))
            throw new GameplayException("该赞助已经激活。");
        RewardHelper.Consume(role, config, RewardHelper.Read(entry.GetProperty("cost")));
        Activate(role, config, index);
    }

    /// <summary>按27/98卡入口消费准确的单卡或全卡，已激活单卡兑现配置回收奖励。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定配置。</param>
    /// <param name="type">一为单卡，二为全卡。</param><param name="index">单卡的赞助档位。</param>
    public static void ActivateByCard(RoleInfo role, GameConfig config, int type, int index)
    {
        int itemId = type == 1 ? SingleCard(config, index) :
            type == 2 ? 12026 : throw new GameplayException("赞助激活方式无效。");
        BagHelper.RemoveById(role, itemId, 1);
        UseConsumedCard(role, config, itemId, 1);
        GameplayEventHelper.OnEvent(role, config, new GameplayEvent("item-use", itemId, 1, role.MapId));
    }

    /// <summary>识别专属赞助卡，供道具通用入口在消费前选择准确效果。</summary>
    /// <param name="itemId">客户端物品编号。</param><returns>前五档卡或全赞助卡时为true。</returns>
    public static bool IsCard(int itemId) => itemId is >= 12021 and <= 12026;

    /// <summary>执行已经由通用入口扣除的赞助卡，不再次扣物；全卡只补未开启档位。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定配置。</param>
    /// <param name="itemId">真实赞助卡编号。</param><param name="count">本批数量。</param>
    public static void UseConsumedCard(RoleInfo role, GameConfig config, int itemId, int count)
    {
        if (!IsCard(itemId) || count != 1)
            throw new GameplayException("请逐张使用赞助卡，物品已保留。");
        if (itemId == 12026)
        {
            bool complete = Enumerable.Range(1, 5).All(index => IsActive(role, index));
            if (complete)
                RewardHelper.Apply(role, config, RewardHelper.Read(
                    BagHelper.ItemConfig(config, itemId).GetProperty("useArg")));
            else
                foreach (int index in Enumerable.Range(1, 5).Where(index => !IsActive(role, index)))
                    Activate(role, config, index);
            return;
        }
        int tier = itemId - 12020;
        if (SingleCard(config, tier) != itemId)
            throw new GameplayException("赞助卡与固定配置不符，物品已保留。");
        if (IsActive(role, tier))
            RewardHelper.Apply(role, config, RewardHelper.Read(
                BagHelper.ItemConfig(config, itemId).GetProperty("useArg")));
        else
            Activate(role, config, tier);
    }

    /// <summary>按客户端getRewardJobArr精确筛选基础职业、通用及当前转职奖励。</summary>
    /// <param name="role">候选角色。</param><param name="source">原始带job/sex奖励数组。</param>
    /// <returns>不含其他职业书的真实奖励。</returns>
    public static RewardInfo[] FilterRewards(RoleInfo role, JsonElement source)
    {
        int branch = role.Job * 100 + role.Game.SubJob;
        return source.EnumerateArray().Where(row =>
                (!row.TryGetProperty("job", out JsonElement job) ||
                 job.GetInt32() == 0 || job.GetInt32() == role.Job || job.GetInt32() == branch) &&
                (!row.TryGetProperty("sex", out JsonElement sex) || sex.GetInt32() == role.Sex))
            .Select(row => new RewardInfo(row.GetProperty("type").GetInt32(),
                row.GetProperty("id").GetInt32(), row.GetProperty("count").GetInt64())).ToArray();
    }

    /// <summary>保留前两档实录证实的赞助切割来源，职业UI永久属性统一由技能模块重建。</summary>
    /// <param name="role">角色快照。</param><param name="config">固定配置。</param>
    /// <returns>按档位排列的切割原始来源。</returns>
    public static KeyValuePair<int, double>[] SkillAttributes(RoleInfo role, GameConfig config)
    {
        List<KeyValuePair<int, double>> result = [];
        // 主会话前两档分别在槽5、6学习成功后出现68增量，而非卡激活时。
        foreach ((int tier, int slot) in new[] { (1, 5), (2, 6) })
        {
            if (!IsActive(role, tier) || !role.Game.Skills.TryGetValue(slot, out RoleSkillInfo? skill) ||
                skill.Level <= 0)
                continue;
            foreach (JsonElement row in Entry(config, tier).GetProperty("attrs").GetProperty("0").EnumerateArray())
                if (row.GetProperty("type").GetInt32() == 68)
                    result.Add(new(68, row.GetProperty("value").GetDouble()));
        }
        return result.ToArray();
    }

    /// <summary>
    /// 补齐已激活档位应发但缺失的职业技能书。赞助档1~5 分别对应黄金/钻石/王者/至尊/传奇
    /// 职业神技书（FreeSponsorConfig 的 job 奖励），激活事实存在而书没到手时技能永远学不了，
    /// 这里按“未学会该技能且背包没有这本书”幂等补一张，不重复发放其他档位奖励。
    /// </summary>
    /// <param name="role">事务候选或登录时克隆的角色。</param><param name="config">固定配置。</param>
    /// <returns>本次补发的技能书数量。</returns>
    public static int BackfillSkillBooks(RoleInfo role, GameConfig config)
    {
        int granted = 0;
        foreach (int index in role.Game.Sponsor.Active.Order())
        {
            if (!config.TryEntry("FreeSponsorConfig", index, out JsonElement entry) ||
                !entry.TryGetProperty("rewards", out JsonElement rewards) ||
                rewards.ValueKind != JsonValueKind.Array)
                continue;
            foreach (RewardInfo reward in FilterRewards(role, rewards))
            {
                if (reward.Type != 1) continue;
                int slot = SkillHelper.BookSlot(config, reward.Id);
                if (slot <= 0) continue;
                if (role.Game.Skills.TryGetValue(slot, out RoleSkillInfo? learned) && learned.Level > 0) continue;
                if (role.Game.Items.Any(item => item.ItemId == reward.Id && item.Count > 0)) continue;
                RewardHelper.Apply(role, config, [new RewardInfo(1, reward.Id, 1)]);
                granted++;
                UIMessage.SendLogger($"赞助档{index}补发职业技能书{reward.Id}（技能位{slot}）");
            }
        }
        return granted;
    }

    /// <summary>记录激活后发放职业过滤奖励；属性不得直接复制展示清单造成技能双算。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定配置。</param><param name="index">赞助档位。</param>
    private static void Activate(RoleInfo role, GameConfig config, int index)
    {
        JsonElement entry = Entry(config, index);
        if (!role.Game.Sponsor.Active.Add(index))
            throw new GameplayException("该赞助已经激活。");
        RewardHelper.Apply(role, config, FilterRewards(role, entry.GetProperty("rewards")));
    }

    /// <summary>读取前五档准确配置，不开放军神付费入口。</summary>
    /// <param name="config">固定配置。</param><param name="index">赞助档位。</param><returns>准确配置项。</returns>
    private static JsonElement Entry(GameConfig config, int index) =>
        index is >= 1 and <= 5 ? config.Entry("FreeSponsorConfig", index) :
            throw new GameplayException("该赞助档位尚未开放。");

    /// <summary>读取唯一配置卡消耗，拒绝将任意道具当赞助卡。</summary>
    /// <param name="config">固定配置。</param><param name="index">赞助档位。</param><returns>单卡物品编号。</returns>
    private static int SingleCard(GameConfig config, int index)
    {
        RewardInfo[] costs = RewardHelper.Read(Entry(config, index).GetProperty("freeCost"));
        if (costs.Length != 1 || costs[0].Type != 1 || costs[0].Count != 1)
            throw new GameplayException("赞助卡成本配置未恢复。");
        return costs[0].Id;
    }
}
