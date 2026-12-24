using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 冠名特权（客户端 ChampionGiftConfig / ChampionGiftCC）的服务端结算。
/// </summary>
/// <remarks>
/// 协议全部走小功能 80：服务端推 123 全量状态，客户端用 124 开通、125 领最终奖励。
/// <para>
/// 每档配置三种互斥方式：
/// way1/way3 是消耗数组（way1 灵符 33，way3 荣誉冠名卡 270305），
/// way2 是数字，含义是累计充值门槛（与 RechargeInfo.TotalItemAmount 同口径，元的千倍）。
/// 客户端 onBtnBuy 对数字型方式先比较 realRecharge，再发 124，因此 27/32 里的
/// realRecharge 必须回填真实累计额度，否则三种方式永远停在“去充值”而无法激活。
/// </para>
/// </remarks>
internal static class ChampionGiftHelper
{
    /// <summary>读取配置中的全部档位编号，按升序输出。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>档位编号数组。</returns>
    public static int[] Ids(GameConfig config) =>
        config.Table("ChampionGiftConfig").EnumerateObject()
            .Select(pair => int.Parse(pair.Name, CultureInfo.InvariantCulture))
            .Order().ToArray();

    /// <summary>按指定方式开通一档冠名特权，扣费与发奖在同一候选内完成。</summary>
    /// <param name="role">未提交的独立候选。</param><param name="config">固定客户端配置。</param>
    /// <param name="id">档位编号。</param><param name="way">一灵符、二累计充值、三冠名卡。</param>
    public static void Buy(RoleInfo role, GameConfig config, int id, int way)
    {
        if (way is < 1 or > 3)
            throw new GameplayException("冠名特权开通方式无效。");
        JsonElement table = config.Table("ChampionGiftConfig");
        if (!table.TryGetProperty(id.ToString(CultureInfo.InvariantCulture), out JsonElement gift) ||
            gift.ValueKind != JsonValueKind.Object)
            throw new GameplayException("冠名特权档位不存在。");

        ChampionGiftStateInfo state = role.Game.ChampionGift;
        if (state.Ways.ContainsKey(id))
            throw new GameplayException("该档冠名特权已经开通。");

        string field = "way" + way.ToString(CultureInfo.InvariantCulture);
        if (!gift.TryGetProperty(field, out JsonElement cost))
            throw new GameplayException("冠名特权该开通方式尚未配置。");

        if (cost.ValueKind == JsonValueKind.Number)
        {
            // 数字型方式是累计充值门槛，不是可扣除资源；比对的是历史累计充值额度。
            if (!cost.TryInt64(out long threshold) || threshold <= 0)
                throw new InvalidDataException("冠名特权累计充值门槛配置无效。");
            if (role.Game.Recharge.TotalItemAmount < threshold)
                throw new GameplayException("累计充值额度不足，无法用该方式开通冠名特权。");
        }
        else
        {
            RewardInfo[] costs = ReadRewards(cost);
            if (costs.Length == 0)
                throw new InvalidDataException("冠名特权开通消耗配置为空。");
            RewardHelper.Consume(role, config, costs);
        }

        if (!gift.TryGetProperty("rewards", out JsonElement rewards))
            throw new InvalidDataException("冠名特权奖励配置缺失。");
        RewardHelper.Apply(role, config, ReadRewards(rewards));
        state.Ways[id] = way;
    }

    /// <summary>三档全部开通后领取最终奖励。</summary>
    /// <param name="role">未提交的独立候选。</param><param name="config">固定客户端配置。</param>
    public static void ClaimFinal(RoleInfo role, GameConfig config)
    {
        ChampionGiftStateInfo state = role.Game.ChampionGift;
        if (state.FinalClaimed)
            throw new GameplayException("冠名特权最终奖励已经领取。");
        if (Ids(config).Any(id => !state.Ways.ContainsKey(id)))
            throw new GameplayException("三档冠名特权全部开通后才能领取最终奖励。");
        // 最终奖励本身没有独立道具配置，客户端只是点亮最终档并播放特效；
        // 这里只记录领取事实，不再凭空发物。
        state.FinalClaimed = true;
    }

    /// <summary>把状态编码进 80/123：最终领取位、档数、每档「编号+方式」。</summary>
    /// <param name="role">角色快照。</param><param name="config">固定客户端配置。</param>
    /// <param name="writer">目标写入器。</param>
    public static void WriteState(RoleInfo role, GameConfig config, GameByteWriter writer)
    {
        ChampionGiftStateInfo state = role.Game.ChampionGift;
        writer.Int(state.FinalClaimed ? 1 : 0);
        int[] ids = Ids(config);
        writer.Int(ids.Length);
        foreach (int id in ids)
        {
            writer.Int(id);
            writer.Int(state.Ways.GetValueOrDefault(id));
        }
    }

    /// <summary>解析配置里的奖励或消耗数组，type 零为货币、一为道具。</summary>
    /// <param name="node">数组节点。</param><param name="fallback">缺省数组。</param>
    /// <returns>奖励条目数组。</returns>
    private static RewardInfo[] ReadRewards(JsonElement node)
    {
        if (node.ValueKind != JsonValueKind.Array)
            return [];
        List<RewardInfo> rewards = [];
        foreach (JsonElement entry in node.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object ||
                !entry.TryGetProperty("id", out JsonElement id) || !id.TryInt32(out int rewardId) ||
                !entry.TryGetProperty("count", out JsonElement count) || !count.TryInt64(out long amount) ||
                amount <= 0)
                throw new InvalidDataException("冠名特权奖励条目结构无效。");
            int type = entry.TryGetProperty("type", out JsonElement kind) && kind.TryInt32(out int value) ? value : 1;
            rewards.Add(new RewardInfo(type, rewardId, amount));
        }
        return [.. rewards];
    }
}
