using System.Security.Cryptography;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>开荒宝库·翻翻乐（SmallFunc80 PB228/229/230）；只在角色候选内翻牌、扣券、结算与记录。</summary>
internal static class SnFlippingFunHelper
{
    public const int OpenId = 1156;
    private const int CardCount = 9;
    private const int TargetPoints = 15;
    private const int DefaultRecordCount = 15;

    /// <summary>客户端 KaiHuangBaoKuFanFanLeCC.isOpen 使用 SNFlippingFunBaseConfig.openId=1156。</summary>
    public static bool IsOpen(RoleInfo role) => role.Game.OpenSystems.Contains(OpenId);

    /// <summary>查询状态时清除上一已结算局，未结算局始终保留。</summary>
    public static bool ResetSettled(RoleInfo role)
    {
        SnFlippingFunStateInfo state = role.Game.SnFlippingFun;
        if (!state.Settled) return false;
        state.Points = new int[CardCount];
        state.Deck = [];
        state.Settled = false;
        state.AwaitingSettlement = false;
        state.RewardId = 0;
        return true;
    }

    /// <summary>校验牌位后翻出冻结牌序的下一值；首次翻牌才支付 421110 开荒抽奖券并生成整局牌序。</summary>
    public static int Flip(RoleInfo role, GameConfig config, int index)
    {
        RequireOpen(role);
        SnFlippingFunStateInfo state = role.Game.SnFlippingFun;
        if (index is < 1 or > CardCount) throw new GameplayException("翻牌位置无效。");
        // 同牌位重复请求只恢复原值，不能再扣抽奖券或重新抽牌。
        if (state.Points[index - 1] > 0) return state.Points[index - 1];
        if (state.Settled) ResetSettled(role);
        if (state.AwaitingSettlement || state.Points.Sum() >= TargetPoints)
            throw new GameplayException("请先完成当前牌局的结算。");
        if (state.Deck.Length == 0)
        {
            JsonElement baseRule = BaseRule(config);
            RewardHelper.Consume(role, config, RewardHelper.Read(baseRule.GetProperty("costs")));
            state.Round = checked(state.Round + 1);
            state.Deck = CreateDeck();
        }
        int count = state.Points.Count(value => value > 0);
        state.Points[index - 1] = state.Deck[count];
        state.AwaitingSettlement = state.Points.Sum() >= TargetPoints;
        return state.Points[index - 1];
    }

    /// <summary>达到或超过十五点后自动发奖；背包不足时保留待结算，不丢失已翻牌面。</summary>
    public static bool TryAutoSettle(RoleInfo role, GameConfig config)
    {
        SnFlippingFunStateInfo state = role.Game.SnFlippingFun;
        if (!state.AwaitingSettlement || state.Settled) return false;
        RoleInfo rewardCandidate = role.Clone();
        try { Settle(rewardCandidate, config); }
        catch (GameplayException ex) when (ex.Message == "背包空间不足。") { return false; }
        role.Game = rewardCandidate.Game;
        return true;
    }

    /// <summary>按最终点数匹配 SNFlippingFunRewardConfig 唯一档位发奖并写入最近发奖记录。</summary>
    public static void Settle(RoleInfo role, GameConfig config)
    {
        RequireOpen(role);
        SnFlippingFunStateInfo state = role.Game.SnFlippingFun;
        if (state.Settled) return;
        if (state.Deck.Length == 0 || state.Points.All(value => value == 0))
            throw new GameplayException("请先翻开一张牌。");
        int sum = state.Points.Sum();
        JsonElement reward = MatchReward(config, sum);
        RewardHelper.Apply(role, config, RewardHelper.Read(reward.GetProperty("rewards")));
        int rewardId = Number(reward, "id");
        state.RewardId = rewardId;
        state.Settled = true;
        state.AwaitingSettlement = false;
        state.DrawCount = checked(state.DrawCount + 1);
        AppendRecord(role, config, state, sum, rewardId);
    }

    /// <summary>PB228 状态：status1 表示已结算；开放系统总是带九张牌值，让客户端 postPokerValue 可写回牌面。</summary>
    public static FlippingFunProtocol.s2cSNFlippingFunInfo BuildState(RoleInfo role)
    {
        SnFlippingFunStateInfo state = role.Game.SnFlippingFun;
        FlippingFunProtocol.s2cSNFlippingFunInfo response = new()
        {
            Status = state.Settled ? 1 : 0,
            PointSum = state.Points.Sum(),
            DrawCount = state.DrawCount
        };
        response.Points.Add(state.Points);
        return response;
    }

    /// <summary>未开放时按线上只读观测返回空状态（status0/pointSum0/drawCount 保留累计）。</summary>
    public static FlippingFunProtocol.s2cSNFlippingFunInfo BuildEmpty()
    {
        return new FlippingFunProtocol.s2cSNFlippingFunInfo { Status = 0, PointSum = 0, DrawCount = 0 };
    }

    private static void RequireOpen(RoleInfo role)
    {
        if (!IsOpen(role)) throw new GameplayException("开荒宝库翻翻乐尚未开放。");
    }

    /// <summary>核对 1460/9377 固定 SNFlippingFunBaseConfig，缺失或改动时拒绝运行。</summary>
    private static JsonElement BaseRule(GameConfig config)
    {
        JsonElement baseRule = config.Table("SNFlippingFunBaseConfig");
        if (Number(baseRule, "openId") != OpenId || Number(baseRule, "cardCount") != CardCount ||
            Number(baseRule, "points") != TargetPoints ||
            !baseRule.TryGetProperty("costs", out JsonElement costs) || costs.ValueKind != JsonValueKind.Array ||
            costs.GetArrayLength() == 0)
            throw new InvalidDataException("开荒宝库翻翻乐固定客户端配置不一致。");
        return baseRule;
    }

    /// <summary>按 pointRange 匹配唯一结算档位；配置不完整时停止发奖。</summary>
    private static JsonElement MatchReward(GameConfig config, int sum)
    {
        JsonElement table = config.Table("SNFlippingFunRewardConfig");
        JsonElement? found = null;
        foreach (JsonProperty pair in table.EnumerateObject())
        {
            JsonElement row = pair.Value;
            if (!row.TryGetProperty("pointRange", out JsonElement range) || range.ValueKind != JsonValueKind.Array ||
                range.GetArrayLength() != 2)
                continue;
            if (range[0].GetInt32() <= sum && range[1].GetInt32() >= sum)
            {
                if (found is not null) throw new InvalidDataException("开荒宝库翻翻乐点数匹配到多个奖励档位。");
                found = row;
            }
        }
        if (found is null || !found.Value.TryGetProperty("rewards", out JsonElement rewards) ||
            rewards.ValueKind != JsonValueKind.Array || rewards.GetArrayLength() == 0)
            throw new InvalidDataException("开荒宝库翻翻乐点数没有对应的固定奖励档位。");
        return found.Value;
    }

    /// <summary>记录最近最多 recordCount 条真实发奖；文本由配置 rmbDesc/物品名生成，客户端直接显示。</summary>
    private static void AppendRecord(RoleInfo role, GameConfig config, SnFlippingFunStateInfo state,
        int sum, int rewardId)
    {
        string rewardName = RewardName(config, rewardId);
        string actorName = string.IsNullOrWhiteSpace(role.Name) ? "勇士" : role.Name;
        state.Records.Insert(0, new SnFlippingFunRecordInfo
        {
            Time = checked((int)DateTimeOffset.UtcNow.ToUnixTimeSeconds()),
            Sum = sum,
            RewardId = rewardId,
            Text = $"{actorName}翻到{sum}点，获得{rewardName}！"
        });
        int limit = RecordLimit(config);
        if (state.Records.Count > limit) state.Records.RemoveRange(limit, state.Records.Count - limit);
    }

    private static string RewardName(GameConfig config, int rewardId)
    {
        JsonElement table = config.Table("SNFlippingFunRewardConfig");
        if (table.TryGetProperty(rewardId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                out JsonElement row) && row.TryGetProperty("rmbDesc", out JsonElement desc) &&
            desc.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(desc.GetString()))
            return desc.GetString()!;
        return "开荒奖励";
    }

    private static int RecordLimit(GameConfig config)
    {
        JsonElement baseRule = config.Table("SNFlippingFunBaseConfig");
        int limit = baseRule.TryGetProperty("recordCount", out JsonElement value) &&
                    value.ValueKind == JsonValueKind.Number ? value.GetInt32() : DefaultRecordCount;
        return Math.Clamp(limit, 1, DefaultRecordCount);
    }

    private static int Number(JsonElement value, string name) =>
        value.TryGetProperty(name, out JsonElement field) && field.ValueKind == JsonValueKind.Number
            ? field.GetInt32() : 0;

    /// <summary>均匀洗牌生成 1..9 不重复牌序（无客户端可见保底字段，保持真实随机）。</summary>
    private static int[] CreateDeck()
    {
        int[] cards = Enumerable.Range(1, CardCount).ToArray();
        RandomNumberGenerator.Shuffle(cards.AsSpan());
        return cards;
    }
}
