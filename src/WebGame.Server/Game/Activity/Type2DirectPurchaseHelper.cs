using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>沙城礼包（活动1188/type2，showType=18直购）的档位状态编码、限购与支付后发奖；支付与记账由充值逻辑完成。</summary>
internal static class Type2DirectPurchaseHelper
{
    /// <summary>当前适配的活动号。</summary>
    public const int ActivityId = 1188;

    /// <summary>判断活动是否由本助手处理。</summary>
    /// <param name="id">活动号。</param>
    /// <returns>匹配1188时为true。</returns>
    public static bool IsSupported(int id) => id == ActivityId;

    private static JsonElement Rows(GameConfig config, int id) =>
        config.Table("ActivityType2Config").GetProperty(id.ToString(CultureInfo.InvariantCulture));

    private static int Int(JsonElement row, string name) =>
        row.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number &&
        value.TryGetInt32(out int result) ? result : 0;

    private static int Today() =>
        int.Parse(DateTime.UtcNow.AddHours(8).ToString("yyyyMMdd", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    /// <summary>跨日后把各档当日购买次数清零，不覆盖终身购买次数。</summary>
    private static void NormalizeDay(RoleInfo role, GameConfig config, int id)
    {
        int today = Today();
        Dictionary<string, int> progress = role.Game.Activities.Progress;
        if (progress.GetValueOrDefault($"{id}:day") == today)
            return;
        foreach (JsonProperty pair in Rows(config, id).EnumerateObject())
        {
            int index = pair.Value.GetProperty("index").GetInt32();
            progress[$"{id}:{index}:daily"] = 0;
        }
        progress[$"{id}:day"] = today;
    }

    /// <summary>校验1188直购档位：活动开放、档位存在、支付档号一致及终身/当日限购。</summary>
    /// <param name="role">候选角色。</param><param name="config">固定配置。</param><param name="product">已解析的直购商品。</param>
    public static void ValidateDirect(RoleInfo role, GameConfig config, RechargePurchaseProduct product)
    {
        int id = product.Param / 1000, index = product.Param % 1000;
        if (!IsSupported(id) || !ActivityHelper.IsOpen(role, config, id))
            throw new GameplayException("沙城礼包活动尚未开放。");
        if (index <= 0 || !Rows(config, id).TryGetProperty(index.ToString(CultureInfo.InvariantCulture),
                out JsonElement row) || row.ValueKind != JsonValueKind.Object)
            throw new GameplayException("沙城礼包档位不存在。");
        if (!row.TryGetProperty("payId", out JsonElement payId) || payId.ValueKind != JsonValueKind.Number ||
            payId.GetInt32() != product.PayId || product.PayId <= 0)
            throw new GameplayException("沙城礼包直购档位与支付档不匹配。");
        NormalizeDay(role, config, id);
        Dictionary<string, int> progress = role.Game.Activities.Progress;
        int lifetimeLimit = Int(row, "count");
        if (lifetimeLimit > 0 && progress.GetValueOrDefault($"{id}:{index}:total") >= lifetimeLimit)
            throw new GameplayException("沙城礼包该档位限购次数已达上限。");
        int dailyLimit = Int(row, "dayCount");
        if (dailyLimit > 0 && progress.GetValueOrDefault($"{id}:{index}:daily") >= dailyLimit)
            throw new GameplayException("沙城礼包该档位今日购买次数已达上限。");
    }

    /// <summary>按客户端filterAwardByJobAndSex规则发放当前职业与性别奖励，并累计终身/当日购买次数。</summary>
    /// <param name="role">候选角色。</param><param name="config">固定配置。</param><param name="product">已通过支付检查的直购商品。</param>
    public static void BuyDirect(RoleInfo role, GameConfig config, RechargePurchaseProduct product)
    {
        int id = product.Param / 1000, index = product.Param % 1000;
        ValidateDirect(role, config, product);
        JsonElement row = Rows(config, id).GetProperty(index.ToString(CultureInfo.InvariantCulture));
        if (!row.TryGetProperty("rewards", out JsonElement rewards) || rewards.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("沙城礼包奖励配置无效。");
        RewardInfo[] granted = RechargePurchaseHelper.ReadRewards(role, rewards);
        if (granted.Length == 0)
            throw new GameplayException("沙城礼包没有适用于当前职业的奖励。");
        RewardHelper.Apply(role, config, granted);
        Dictionary<string, int> progress = role.Game.Activities.Progress;
        string totalKey = $"{id}:{index}:total";
        progress[totalKey] = progress.GetValueOrDefault(totalKey) + 1;
        if (row.TryGetProperty("dayCount", out _))
        {
            string dailyKey = $"{id}:{index}:daily";
            progress[dailyKey] = progress.GetValueOrDefault(dailyKey) + 1;
        }
    }

    /// <summary>编码S25/7 type2完整状态：档数short + 每档（lifetime, serverBuy, areaBuy, areabuyReward, bargain, daily, guildBuy）+ sumRMB + trueByIndex。</summary>
    /// <param name="writer">S25/7负载写入器。</param><param name="role">角色状态。</param><param name="config">固定配置。</param><param name="id">活动号。</param>
    public static void WriteState(GameByteWriter writer, RoleInfo role, GameConfig config, int id)
    {
        JsonElement[] rows = Rows(config, id).EnumerateObject().Select(pair => pair.Value)
            .OrderBy(row => row.GetProperty("index").GetInt32()).ToArray();
        NormalizeDay(role, config, id);
        writer.Short((short)rows.Length);
        for (int position = 0; position < rows.Length; position++)
        {
            JsonElement row = rows[position];
            int index = row.GetProperty("index").GetInt32();
            // 客户端init按循环序号1..count写入定长数组，档位index必须连续一基排列。
            if (index != position + 1)
                throw new InvalidDataException("沙城礼包档位编号不连续。");
            writer.Int(role.Game.Activities.Progress.GetValueOrDefault($"{id}:{index}:total"));
            writer.Int(0); // serverBuyData
            writer.Int(0); // areaBuyData
            writer.Int(0); // areabuyReward
            writer.Int(0); // bargainData
            writer.Int(role.Game.Activities.Progress.GetValueOrDefault($"{id}:{index}:daily"));
            writer.Int(0); // guildBuyData
        }
        writer.Int(0); // sumRMB
        writer.Int(0); // trueByIndex
    }
}
