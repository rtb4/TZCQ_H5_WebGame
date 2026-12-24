using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>万界争锋招募：按CountryWarDrawConfig扣费，按CountryWarDrawShowConfig的展示池等概率抽取。</summary>
internal static class CountryWarDrawHelper
{
    /// <summary>本人招募记录上限，避免存档无限增长。</summary>
    private const int MaximumLogs = 50;

    /// <summary>高级池单抽概率，type2按品质三档更常见；保底由specDrop.count控制。</summary>
    private const int AdvancedPermille = 120;

    /// <summary>登记本次获得的武将，供handler按way=0补发143/8。</summary>
    public sealed record DrawOutcome(
        Protocol.s2cCountryWarDrawResult Result, List<Protocol.countryWarGeneralProto> Generals);

    /// <summary>读取招募状态。</summary>
    /// <param name="role">候选角色。</param><returns>招募存档状态。</returns>
    public static CountryWarDrawStateInfo Ensure(RoleInfo role) => role.Game.CountryWarDraw;

    /// <summary>组装招募信息：累计次数、已领档位与跳过动画标记。</summary>
    /// <param name="role">权威角色或候选。</param><param name="config">固定配置。</param>
    /// <returns>143/2的响应主体。</returns>
    public static Protocol.s2cCountryWarDrawInfo Info(RoleInfo role, GameConfig config)
    {
        CountryWarDrawStateInfo state = Ensure(role);
        Protocol.s2cCountryWarDrawInfo response = new() { DrawFlag = 0 };
        foreach (KeyValuePair<int, int> pair in state.DrawCount.OrderBy(item => item.Key))
            response.DrawCount.Add(new Protocol.countryWarKeyValueProto { Key = pair.Key, Value = pair.Value });
        foreach (IGrouping<int, int> group in state.ReachClaimed.Order()
                     .GroupBy(value => value / 10000))
        {
            Protocol.countryWarKeyIntArrayProto row = new() { Key = group.Key };
            foreach (int value in group.Order()) row.Array.Add(value % 10000);
            response.ReachFlag.Add(row);
        }
        foreach (KeyValuePair<int, int> pair in state.TotalCount.OrderBy(item => item.Key))
            response.TotalCount.Add(new Protocol.countryWarKeyValueProto { Key = pair.Key, Value = pair.Value });
        return response;
    }

    /// <summary>跳过动画标记，键为档位、值为0/1。</summary>
    /// <param name="role">权威角色或候选。</param><returns>143/6的响应主体。</returns>
    public static Protocol.s2cCountryWarDrawJump Jump(RoleInfo role)
    {
        CountryWarDrawStateInfo state = Ensure(role);
        Protocol.s2cCountryWarDrawJump response = new();
        foreach (KeyValuePair<int, int> pair in state.JumpState.OrderBy(item => item.Key))
            response.JumpState.Add(new Protocol.countryWarKeyValueProto { Key = pair.Key, Value = pair.Value });
        return response;
    }

    /// <summary>保存跳过动画标记。</summary>
    /// <param name="role">独立候选角色。</param><param name="type">招募档位。</param><param name="state">零或一。</param>
    public static void SetJump(RoleInfo role, int type, int state)
    {
        if (type is < 0 or > 1000 || state is < 0 or > 1)
            throw new GameplayException("招募跳过标记无效。");
        Ensure(role).JumpState[type] = state;
    }

    /// <summary>执行一次或十次招募：先扣费，再逐次按池抽取并入账。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定配置。</param>
    /// <param name="type">CountryWarDrawConfig的档位。</param><param name="costType">零用costItem，一用costTemp。</param>
    /// <param name="count">costCount的键，例如1或10。</param>
    /// <returns>结果与本次新增武将。</returns>
    public static DrawOutcome Draw(RoleInfo role, GameConfig config, int type, int costType, int count)
    {
        int story = CountryWarGeneralHelper.Plan(role);
        JsonElement row = DrawRow(config, story, type);
        JsonElement costCount = row.TryGetProperty("costCount", out JsonElement counts) ? counts : default;
        if (costCount.ValueKind != JsonValueKind.Object ||
            !costCount.TryGetProperty(count.ToString(CultureInfo.InvariantCulture), out JsonElement times))
            throw new GameplayException("该招募档位不支持此次抽卡数量。");
        int multiplier = times.GetInt32();
        if (multiplier <= 0 || multiplier > 100)
            throw new GameplayException("招募次数无效。");
        JsonElement cost = costType == 1 && row.TryGetProperty("costTemp", out JsonElement temp)
            ? temp
            : row.GetProperty("costItem");
        RewardHelper.Consume(role, config,
        [
            new RewardInfo(cost.GetProperty("type").GetInt32(), cost.GetProperty("id").GetInt32(),
                (long)cost.GetProperty("count").GetInt64() * multiplier)
        ]);

        CountryWarDrawStateInfo state = Ensure(role);
        Protocol.s2cCountryWarDrawResult result = new() { Type = type, Count = multiplier };
        List<Protocol.countryWarGeneralProto> generals = [];
        JsonElement normal = Pool(config, story, type, 1);
        JsonElement advanced = Pool(config, story, type, 2);
        int guaranteed = Guarantee(row);
        for (int index = 0; index < multiplier; index++)
        {
            state.DrawCount[type] = state.DrawCount.GetValueOrDefault(type) + 1;
            state.TotalCount[type] = state.TotalCount.GetValueOrDefault(type) + 1;
            bool advancedDraw = advanced.ValueKind == JsonValueKind.Array && advanced.GetArrayLength() > 0 &&
                (guaranteed > 0 && state.TotalCount[type] % guaranteed == 0 ||
                 Random.Shared.Next(1000) < AdvancedPermille);
            JsonElement pool = advancedDraw ? advanced : normal;
            if (pool.ValueKind != JsonValueKind.Array || pool.GetArrayLength() == 0)
                throw new GameplayException("招募奖池配置为空。");
            JsonElement pick = pool[Random.Shared.Next(pool.GetArrayLength())];
            int itemId = pick.GetProperty("id").GetInt32();
            int itemCount = pick.TryGetProperty("count", out JsonElement amount) ? Math.Max(1, amount.GetInt32()) : 1;
            int rewardCount = Convert(role, config, story, itemId, itemCount, generals, index);
            result.Rewards.Add(new Protocol.countryWarRewardProto { Type = 1, Id = itemId, Count = rewardCount });
            AddLog(role, state, type, itemId, rewardCount);
        }
        return new DrawOutcome(result, generals);
    }

    /// <summary>把抽中物品入账：武将整卡首次直接登记武将，重复则转碎片，其余按实物发放。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定配置。</param>
    /// <param name="story">剧本号。</param><param name="itemId">抽中的物品编号。</param>
    /// <param name="count">数量。</param><param name="generals">本次新增武将收集器，供handler补发143/8。</param>
    /// <param name="sequence">本次抽卡内的第几次，用于邮件投递键去重。</param>
    /// <returns>客户端应看到的数量，重复整卡转碎片时为零。</returns>
    private static int Convert(RoleInfo role, GameConfig config, int story, int itemId, int count,
        List<Protocol.countryWarGeneralProto> generals, int sequence)
    {
        _ = story;
        JsonElement item = BagHelper.ItemConfig(config, itemId);
        int useType = item.TryGetProperty("useType", out JsonElement kind) ? kind.GetInt32() : 0;
        JsonElement argument = item.TryGetProperty("useArg", out JsonElement arg) ? arg : default;
        JsonElement shards = argument.ValueKind == JsonValueKind.Object &&
            argument.TryGetProperty("rewards", out JsonElement reward) ? reward : default;
        // 只有带 rewards 的整卡才代表“获得武将”；碎片本身就是实物，直接进背包。
        bool isWholeCard = useType == 93 && shards.ValueKind == JsonValueKind.Array && shards.GetArrayLength() > 0;
        if (!isWholeCard)
        {
            Deliver(role, config, [new RewardInfo(1, itemId, count)], role.Game.CountryWar.Season,
                $"country-war:draw-mail:{role.ActorId}:{itemId}:{sequence}");
            return count;
        }
        int id = argument.GetProperty("generalId").GetInt32();
        int planId = argument.GetProperty("plan").GetInt32();
        bool granted = false;
        for (int index = 0; index < count; index++)
        {
            if (!granted && CountryWarGeneralHelper.Grant(role, config, planId, id))
            {
                granted = true;
                continue;
            }
            Deliver(role, config, RewardHelper.Read(shards), role.Game.CountryWar.Season,
                $"country-war:draw-mail:{role.ActorId}:{itemId}:{sequence}:{index}");
        }
        if (granted)
            generals.Add(new Protocol.countryWarGeneralProto { Id = id, Star = 1, Level = 0, IsGet = 0 });
        return granted ? count : 0;
    }

    /// <summary>
    /// 实物奖励优先入包；主背包格数不够时原样寄到邮箱。
    /// 招募是玩家已付费的抽取，不能因为格子满就整单失败（240格主背包在长时间测试号上必然塞满）。
    /// </summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定配置。</param>
    /// <param name="rewards">本次实物奖励。</param><param name="season">国战赛季，邮件附件沿用原赛季。</param>
    /// <param name="deliveryKey">本次投递的唯一键。</param>
    private static void Deliver(RoleInfo role, GameConfig config, RewardInfo[] rewards, int season, string deliveryKey)
    {
        bool fits = rewards.All(reward => reward.Type != 1 || reward.Count > int.MaxValue ||
            BagHelper.CanReceive(role, config,
                new ItemInfo { ItemId = reward.Id, Count = (int)reward.Count }, 1));
        if (fits)
        {
            RewardHelper.Apply(role, config, rewards, countryWarSeason: season);
            return;
        }
        MailHelper.Add(role, config, deliveryKey, "万界争锋招募奖励",
            "主背包已满，本次招募获得的物品已寄存在邮件中，清理背包后领取即可。", rewards, season);
    }

    /// <summary>领取累计招募奖励，按累计次数与配置count核对。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定配置。</param>
    /// <param name="type">招募档位。</param><param name="index">累计奖励档位。</param>
    public static void ClaimReach(RoleInfo role, GameConfig config, int type, int index)
    {
        int story = CountryWarGeneralHelper.Plan(role);
        JsonElement plans = config.Table("CountryWarDrawReachConfig");
        if (!plans.TryGetProperty(story.ToString(CultureInfo.InvariantCulture), out JsonElement types) ||
            !types.TryGetProperty(type.ToString(CultureInfo.InvariantCulture), out JsonElement rows) ||
            !rows.TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out JsonElement row))
            throw new GameplayException("该累计招募奖励不存在。");
        CountryWarDrawStateInfo state = Ensure(role);
        int key = type * 10000 + index;
        if (state.ReachClaimed.Contains(key))
            throw new GameplayException("该累计招募奖励已经领取。");
        int need = row.TryGetProperty("count", out JsonElement count) ? count.GetInt32() : 0;
        if (need <= 0 || state.TotalCount.GetValueOrDefault(type) < need)
            throw new GameplayException("累计招募次数不足。");
        if (row.TryGetProperty("rewards", out JsonElement rewards) && rewards.ValueKind == JsonValueKind.Array &&
            rewards.GetArrayLength() > 0)
            Deliver(role, config, RewardHelper.Read(rewards), role.Game.CountryWar.Season,
                $"country-war:reach-mail:{role.ActorId}:{type}:{index}");
        state.ReachClaimed.Add(key);
    }

    /// <summary>记录一条本人招募日志，超出上限丢弃最旧条目。</summary>
    private static void AddLog(RoleInfo role, CountryWarDrawStateInfo state, int type, int itemId, int count)
    {
        state.Logs.Add(new CountryWarDrawLogInfo
        {
            Time = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            ActorName = role.Name,
            Type = type,
            ItemId = itemId,
            Count = count
        });
        while (state.Logs.Count > MaximumLogs)
            state.Logs.RemoveAt(0);
    }

    /// <summary>读取招募档位配置行。</summary>
    private static JsonElement DrawRow(GameConfig config, int story, int type)
    {
        JsonElement plans = config.Table("CountryWarDrawConfig");
        if (!plans.TryGetProperty(story.ToString(CultureInfo.InvariantCulture), out JsonElement types) ||
            !types.TryGetProperty(type.ToString(CultureInfo.InvariantCulture), out JsonElement row))
            throw new GameplayException("该招募档位尚未开放。");
        return row;
    }

    /// <summary>读取展示池itemArr，index=1为普通池、2为高级池。</summary>
    private static JsonElement Pool(GameConfig config, int story, int type, int index)
    {
        JsonElement plans = config.Table("CountryWarDrawShowConfig");
        if (!plans.TryGetProperty(story.ToString(CultureInfo.InvariantCulture), out JsonElement types) ||
            !types.TryGetProperty(type.ToString(CultureInfo.InvariantCulture), out JsonElement indexes) ||
            !indexes.TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out JsonElement row) ||
            !row.TryGetProperty("itemArr", out JsonElement items))
            return default;
        return items;
    }

    /// <summary>读取specDrop保底次数，缺失时为零表示不保底。</summary>
    private static int Guarantee(JsonElement row) =>
        row.TryGetProperty("specDrop", out JsonElement spec) && spec.TryGetProperty("count", out JsonElement count)
            ? Math.Max(0, count.GetInt32())
            : 0;
}
