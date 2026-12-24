using System.Security.Cryptography;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>只在角色候选内处理翻牌、奖励与保底，不执行网络、存储或定时任务。</summary>
internal static class FlippingFunHelper
{
    /// <summary>读取已授权的本地福运及额外宝箱概率，缺失配置不能退回隐藏默认值。</summary>
    /// <param name="config">宿主固定配置。</param><returns>本地翻牌规则。</returns>
    private static JsonElement Rules(GameConfig config) => config.RedPacketRules.GetProperty("flippingFun");

    /// <summary>查询或显式开始下一局前清除已结算牌面，未结算局始终保留。</summary>
    /// <param name="role">独立候选。</param><returns>是否清除了已结算局。</returns>
    public static bool ResetSettled(RoleInfo role)
    {
        if (!role.Game.FlippingFun.Settled) return false;
        FlippingFunStateInfo state = role.Game.FlippingFun;
        state.Points = new int[9];
        state.Deck = [];
        state.Settled = false;
        state.AwaitingSettlement = false;
        state.Guaranteed = false;
        state.RewardId = 0;
        return true;
    }

    /// <summary>校验牌位后翻出已冻结序列的下一值，首次翻牌才支付整局开局成本。</summary>
    /// <param name="role">候选角色。</param><param name="config">九张牌及开局成本配置。</param>
    /// <param name="index">客户端一基牌位。</param><returns>已保存或本次抽中的牌值。</returns>
    public static int Flip(RoleInfo role, GameConfig config, int index)
    {
        RequireOpen(role, config);
        FlippingFunStateInfo state = role.Game.FlippingFun;
        if (index is < 1 or > 9) throw new GameplayException("翻牌位置无效。");
        // 同牌位重复请求只恢复原值，不能再扣物品或重新抽值。
        if (state.Points[index - 1] > 0) return state.Points[index - 1];
        // 已领奖的牌局在再次翻牌时直接开新局，避免客户端未重新查询状态就永久提示先结算。
        if (state.Settled)
            ResetSettled(role);
        if (state.AwaitingSettlement || state.Points.Sum() >= 15)
            throw new GameplayException("请先完成当前牌局的结算。");
        if (state.Deck.Length == 0)
        {
            JsonElement baseRule = config.Table("FlippingFunBaseConfig");
            if (baseRule.GetProperty("openId").GetInt32() != 1092 ||
                baseRule.GetProperty("cardCount").GetInt32() != 9 ||
                baseRule.GetProperty("points").GetInt32() != 15 ||
                baseRule.GetProperty("blessingLimit").GetInt32() != Rules(config).GetProperty("blessingLimit").GetInt32())
                throw new InvalidDataException("翻翻乐固定客户端配置不一致。");
            RewardHelper.Consume(role, config, RewardHelper.Read(baseRule.GetProperty("costs")));
            state.Round = checked(state.Round + 1);
            state.Guaranteed = state.Blessing >= Rules(config).GetProperty("blessingLimit").GetInt32();
            if (state.Guaranteed) state.Blessing = 0;
            state.Deck = CreateDeck(state.Guaranteed);
        }
        int count = state.Points.Count(value => value > 0);
        state.Points[index - 1] = state.Deck[count];
        state.AwaitingSettlement = state.Points.Sum() >= 15;
        return state.Points[index - 1];
    }

    /// <summary>保存前尝试自动结算；容量不足仍提交消费和已翻牌事实，重登可继续原局领奖。</summary>
    /// <param name="role">拥有已翻结果的候选。</param><param name="config">奖励配置。</param>
    /// <returns>本次是否成功自动发奖。</returns>
    public static bool TryAutoSettle(RoleInfo role, GameConfig config)
    {
        if (!role.Game.FlippingFun.AwaitingSettlement || role.Game.FlippingFun.Settled) return false;
        // 奖励先在更内层快照验证容量，失败不留下部分道具或货币。
        RoleInfo rewardCandidate = role.Clone();
        try { Settle(rewardCandidate, config); }
        catch (GameplayException ex) when (ex.Message == "背包空间不足。") { return false; }
        role.Game = rewardCandidate.Game;
        return true;
    }

    /// <summary>按牌面结算一次；福运局提前结算时自动补足剩余保底牌至十五分。</summary>
    /// <param name="role">经济候选。</param><param name="config">固定奖励及本地保底规则。</param>
    public static void Settle(RoleInfo role, GameConfig config)
    {
        RequireOpen(role, config);
        FlippingFunStateInfo state = role.Game.FlippingFun;
        if (state.Settled) return;
        if (state.Deck.Length == 0 || state.Points.All(value => value == 0))
            throw new GameplayException("请先翻开一张牌。");
        if (state.Guaranteed)
        {
            // 保底局在玩家提前收手时也兑现十五分，不让早结算吞掉已消耗的福运。
            while (state.Points.Sum() < 15)
            {
                int count = state.Points.Count(value => value > 0);
                int slot = Array.FindIndex(state.Points, value => value == 0);
                state.Points[slot] = state.Deck[count];
            }
        }
        int sum = state.Points.Sum();
        JsonElement[] matches = config.Table("FlippingFunRewardConfig").EnumerateObject()
            .Select(pair => pair.Value).Where(row =>
                row.GetProperty("pointRange")[0].GetInt32() <= sum &&
                row.GetProperty("pointRange")[1].GetInt32() >= sum).ToArray();
        if (matches.Length != 1)
            throw new InvalidDataException("翻翻乐点数没有对应的固定奖励档位。");
        JsonElement reward = matches[0];
        RewardHelper.Apply(role, config, RewardHelper.Read(reward.GetProperty("rewards")));
        state.RewardId = reward.GetProperty("id").GetInt32();
        state.Settled = true;
        state.AwaitingSettlement = false;
        if (sum == 15) state.Blessing = 0;
        else state.Blessing = Math.Min(Rules(config).GetProperty("blessingLimit").GetInt32(),
            checked(state.Blessing + Rules(config).GetProperty("blessingPerMiss").GetInt32()));
    }

    /// <summary>原道具使用入口已扣12060，固定保底与额外5%奖励一起加入同一候选发奖列表。</summary>
    /// <param name="config">固定物品描述及明确本地概率。</param><param name="entry">12060真实配置。</param>
    /// <param name="count">外层已验证和扣除的数量。</param><returns>真实保底及额外随机奖。</returns>
    public static RewardInfo[] BoxRewards(GameConfig config, JsonElement entry, int count)
    {
        int itemId = entry.TryGetProperty("id", out JsonElement idValue) &&
            idValue.TryGetInt32(out int id) ? id : 0;
        // 红金浮雕宝箱(72005)、雪星银铸宝箱(72006)与龙族宝箱(100011)同样配置为 useType=48；
        // 其说明为逐行概率且与 awardPreview 一一对应，交由概率宝箱规则独立处理，不影响翻翻乐保底与额外概率。
        if (itemId is 72005 or 72006 or 100011)
            return ProbabilityBoxHelper.Resolve(config, entry, count);
        if (itemId != 12060 || count <= 0 ||
            entry.GetProperty("useType").GetInt32() != 48 || entry.GetProperty("useArg").GetInt32() != 53)
            throw new GameplayException("翻翻乐宝箱配置无效。");
        RewardInfo[] preview = RewardHelper.Read(entry.GetProperty("awardPreview"));
        if (!preview.Contains(new RewardInfo(1, 10572, 20)) ||
            !preview.Contains(new RewardInfo(1, 12056, 1)) ||
            !preview.Contains(new RewardInfo(1, 12054, 1)))
            throw new InvalidDataException("翻翻乐宝箱保底与固定配置不一致。");
        int extras = 0;
        int chance = Rules(config).GetProperty("boxExtraChanceBps").GetInt32();
        if (chance is < 0 or > 10000)
            throw new InvalidDataException("翻翻乐宝箱额外奖励概率超出万分比范围。");
        for (int index = 0; index < count; index++)
            if (RandomNumberGenerator.GetInt32(10000) < chance) extras++;
        List<RewardInfo> rewards = [new(1, 10572, checked(20L * count)), new(1, 12056, count)];
        if (extras > 0) rewards.Add(new RewardInfo(1, 12054, extras));
        return rewards.ToArray();
    }

    /// <summary>均匀洗牌；福运局先均匀选择合计十五的子集，再随机排列该前缀及余牌。</summary>
    /// <param name="guaranteed">是否要在本局兑现十五分。</param><returns>不重复的1..9抽值序列。</returns>
    private static int[] CreateDeck(bool guaranteed)
    {
        int[] cards = Enumerable.Range(1, 9).ToArray();
        if (!guaranteed) { RandomNumberGenerator.Shuffle(cards.AsSpan()); return cards; }
        int[] subsets = Enumerable.Range(1, 511)
            .Where(mask => cards.Where(value => (mask & (1 << (value - 1))) != 0).Sum() == 15).ToArray();
        int selected = subsets[RandomNumberGenerator.GetInt32(subsets.Length)];
        int[] prefix = cards.Where(value => (selected & (1 << (value - 1))) != 0).ToArray();
        int[] suffix = cards.Where(value => (selected & (1 << (value - 1))) == 0).ToArray();
        RandomNumberGenerator.Shuffle(prefix.AsSpan());
        RandomNumberGenerator.Shuffle(suffix.AsSpan());
        return [.. prefix, .. suffix];
    }

    /// <summary>校验固定客户端系统编号及角色已开启的系统入口。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定翻翻乐配置。</param>
    private static void RequireOpen(RoleInfo role, GameConfig config)
    {
        int openId = config.Table("FlippingFunBaseConfig").GetProperty("openId").GetInt32();
        if (openId != 1092)
            throw new InvalidDataException("翻翻乐固定系统编号不一致。");
        if (!role.Game.OpenSystems.Contains(openId)) throw new GameplayException("翻翻乐尚未开放。");
    }
}
