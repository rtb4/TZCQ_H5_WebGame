using System.Security.Cryptography;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>幸运金猪、龙宫秘宝和其目标/兑换共用的角色日事实。</summary>
internal static class StrongerActivityHelper
{
    internal static readonly int[] Ids = [42, 43, 46, 47, 48, 50, 1311, 1312, 1313];
    internal const string Prefix = "stronger:welfare:";

    /// <summary>只开放当前角色已解锁且满足起始个人日的福利，避免重复版本同时计奖。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定活动配置。</param><param name="id">活动编号。</param>
    /// <returns>当前可见且可操作。</returns>
    internal static bool IsOpen(RoleInfo role, GameConfig config, int id)
    {
        if (!Ids.Contains(id) || !config.TryEntry("ActivityConfig", id, out JsonElement rule) ||
            !role.Game.OpenSystems.Contains(rule.GetProperty("openLevel").GetInt32())) return false;
        // 配置中1311/1312/1313与46/47/48共用同一组按钮皮肤、排序和面板：
        // 两组同时下发会让客户端渲染两个“龙宫探宝”和两个“每日排行”。
        // 本地存档与既有进度均在46/47/48上，故131x只作为备用编号保留，不向客户端开放。
        if (id is 1311 or 1312 or 1313) return false;
        // 两份金猪分别对应前期与18日档，按个人开服日二选一，避免同时显示两个入口。
        if (id == 42 && role.PersonalOpenDay >= 19 || id == 43 && role.PersonalOpenDay < 19) return false;
        string start = rule.GetProperty("startTime").GetString() ?? "0-0:0";
        return int.TryParse(start.Split('-')[0], out int offset) && role.PersonalOpenDay > offset;
    }

    /// <summary>取得当天UTC+8零点与下一零点，供timeType3的每日玩法使用。</summary>
    /// <returns>可编码的Unix秒时间窗。</returns>
    internal static (int Start, int End) Times()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8));
        DateTimeOffset start = new(now.Date, now.Offset);
        return (checked((int)start.ToUnixTimeSeconds()), checked((int)start.AddDays(1).ToUnixTimeSeconds()));
    }

    /// <summary>读取当前业务日的计数，跨日不显示上日进度。</summary>
    /// <param name="role">角色。</param><param name="key">福利内部键。</param><returns>当前日计数。</returns>
    internal static int Read(RoleInfo role, string key) =>
        role.Game.Counters.GetValueOrDefault(Prefix + "day") == ItemUseCountHelper.CurrentDay()
            ? role.Game.Counters.GetValueOrDefault(Prefix + key) : 0;

    /// <summary>跨日统一清层数、金猪位置及龙鳞罗盘，保留永久兑换事实。</summary>
    /// <param name="role">未发布候选。</param>
    /// <returns>本次确实删除了零点失效的龙鳞罗盘时为真，调用方需补一次背包差分。</returns>
    internal static bool NormalizeDay(RoleInfo role)
    {
        int previous = role.Game.Counters.GetValueOrDefault(Prefix + "day");
        int day = ItemUseCountHelper.CurrentDay();
        if (previous == day) return false;
        foreach (string key in role.Game.Counters.Keys.Where(k => k.StartsWith(Prefix, StringComparison.Ordinal)).ToArray())
            role.Game.Counters.Remove(key);
        // 首次接入不清空当天获得的罗盘；真正跨日才兑现UI的到零点失效。
        int removed = previous != 0
            ? role.Game.Items.RemoveAll(i => i.ItemId == 360000 && i.EquipSlot < 0) : 0;
        role.Game.Counters[Prefix + "day"] = day;
        return removed > 0;
    }

    /// <summary>消费当前步锤数后抽取尚未出现的奖励，类别概率按UI归一。</summary>
    /// <param name="role">独立快照。</param><param name="config">固定配置。</param>
    /// <param name="id">42或43。</param><param name="box">点击的1..12位置。</param>
    internal static void DrawPig(RoleInfo role, GameConfig config, int id, int box)
    {
        RequireOpen(role, config, id);
        NormalizeDay(role);
        int times = Read(role, id + ":times");
        if (id is not (42 or 43) || box is < 1 or > 12 || times >= 12 || Read(role, id + ":box:" + box) != 0)
            throw new GameplayException("该金猪位置已打开或今日十二次已经抽完。");
        JsonElement rule = config.Entry("ActivityType54Config", id).GetProperty("1")
            .GetProperty((times + 1).ToString());
        RewardHelper.Consume(role, config, RewardHelper.Read(rule.GetProperty("cost")));
        JsonElement[] prizes = rule.GetProperty("reward").EnumerateArray().ToArray();
        int[][] groups = [[0, 5], [6, 11], [2, 3, 9, 10], [1, 4, 7, 8]];
        int[] groupWeights = [50, 410, 2340, 7200];
        HashSet<int> used = Enumerable.Range(1, 12).Select(i => Read(role, id + ":box:" + i) - 1)
            .Where(i => i >= 0).ToHashSet();
        List<(int Index, int Weight)> choices = [];
        for (int g = 0; g < groups.Length; g++)
        {
            int[] remaining = groups[g].Where(i => !used.Contains(i)).ToArray();
            foreach (int i in remaining) choices.Add((i, groupWeights[g] * 12 / remaining.Length));
        }
        int roll = RandomNumberGenerator.GetInt32(choices.Sum(c => c.Weight));
        int chosen = 0;
        while (roll >= choices[chosen].Weight) roll -= choices[chosen++].Weight;
        int rewardIndex = choices[chosen].Index;
        RewardHelper.Apply(role, config, [DivineBlessingHelper.ReadReward(prizes[rewardIndex].GetProperty("item"))]);
        role.Game.Counters[Prefix + id + ":times"] = times + 1;
        role.Game.Counters[Prefix + id + ":box:" + box] = rewardIndex + 1;
        role.Game.Counters["stronger:pig:total"] = checked(role.Game.Counters.GetValueOrDefault("stronger:pig:total") + 1);
    }

    /// <summary>扣一次罗盘后按UI分类抽取；缺失层奖数量采用明确记录的本服逐层数值。</summary>
    /// <param name="role">独立角色快照。</param><param name="config">固定配置。</param>
    /// <param name="id">46或1311。</param><param name="box">本层未打开格子。</param>
    /// <returns>本次跨日清除了零点失效罗盘时为真，调用方需向客户端补背包差分。</returns>
    internal static bool DrawDragon(RoleInfo role, GameConfig config, int id, int box)
    {
        RequireOpen(role, config, id);
        bool compassExpired = NormalizeDay(role);
        if (id is not (46 or 1311)) throw new GameplayException("龙宫活动编号无效。");
        JsonElement rule = config.Entry("ActivityType64_1Config", id);
        int boxes = rule.GetProperty("rewardCnt").GetInt32();
        if (box < 1 || box > boxes || Read(role, id + ":box:" + box + ":id") != 0)
            throw new GameplayException("龙宫格子不存在或已打开。");
        RewardHelper.Consume(role, config, RewardHelper.Read(rule.GetProperty("cost")));
        int layer = Math.Max(1, Read(role, id + ":layer"));
        int roll = RandomNumberGenerator.GetInt32(100);
        if (roll < 7)
        {
            // 下层事件清空格子，保留当天累计次数，客户端按层数变化播放下层表现。
            ClearDragonBoard(role, id);
            role.Game.Counters[Prefix + id + ":layer"] = checked(layer + 1);
        }
        else
        {
            int item = roll < 21 ? 360100 : roll < 45 ? (RandomNumberGenerator.GetInt32(2) == 0 ? 201000 : 202000) :
                roll < 75 ? (RandomNumberGenerator.GetInt32(2) == 0 ? 12028 : 12029) : roll < 91 ? 320238 :
                roll < 97 ? 283001 : 330201;
            int quantity = item is 360100 or 201000 or 202000 or 12028 or 12029 ? layer : 1;
            RewardHelper.Apply(role, config, [new RewardInfo(1, item, quantity)]);
            role.Game.Counters[Prefix + id + ":box:" + box + ":id"] = item;
            role.Game.Counters[Prefix + id + ":box:" + box + ":count"] = quantity;
            role.Game.Counters[Prefix + id + ":layer"] = layer;
            // 本地补缺：满盘不额外抽奖、不强制晋层；本次已付费奖励先入账，再清盘供下一次付费抽取。
            if (Enumerable.Range(1, boxes).All(index =>
                    Read(role, id + ":box:" + index + ":id") > 0))
                ClearDragonBoard(role, id);
        }
        role.Game.Counters[Prefix + id + ":times"] = checked(Read(role, id + ":times") + 1);
        // 将已支付抽取的层数和次数同时归档到独立排行事实，跨日清理只影响面板状态。
        DragonTreasureRankHelper.RecordDraw(role, id == 46 ? 48 : 1313, id);
        return compassExpired;
    }

    /// <summary>只清当前龙宫盘面；层数、已付费次数、历史排行及领奖事实均保留。</summary>
    /// <param name="role">与本次消耗和奖励同次保存的候选。</param>
    /// <param name="id">准确龙宫活动编号。</param>
    private static void ClearDragonBoard(RoleInfo role, int id)
    {
        string prefix = Prefix + id + ":box:";
        foreach (string key in role.Game.Counters.Keys.Where(key =>
                     key.StartsWith(prefix, StringComparison.Ordinal)).ToArray())
            role.Game.Counters.Remove(key);
    }

    /// <summary>领取龙宫每日层目标，真实奖励与日领取位同时提交。</summary>
    /// <param name="role">独立角色快照。</param><param name="config">固定配置。</param>
    /// <param name="id">47或1312。</param><param name="index">真实配置序号。</param>
    internal static void ClaimDragonTarget(RoleInfo role, GameConfig config, int id, int index)
    {
        RequireOpen(role, config, id);
        NormalizeDay(role);
        if (id is not (47 or 1312) || !config.Entry("ActivityType7Config", id)
            .TryGetProperty(index.ToString(), out JsonElement rule)) throw new GameplayException("龙宫目标不存在。");
        int source = rule.GetProperty("param").GetInt32();
        if (Read(role, source + ":layer") < rule.GetProperty("target").GetInt32() || Read(role, id + ":claim:" + index) != 0)
            throw new GameplayException("龙宫层数不足或奖励已领取。");
        RewardHelper.Apply(role, config, RewardHelper.Read(rule.GetProperty("reward")));
        role.Game.Counters[Prefix + id + ":claim:" + index] = 1;
    }

    /// <summary>只允许服务器当前开启的福利操作。</summary>
    /// <param name="role">角色。</param><param name="config">固定配置。</param><param name="id">活动编号。</param>
    internal static void RequireOpen(RoleInfo role, GameConfig config, int id)
    {
        if (!IsOpen(role, config, id)) throw new GameplayException("该福利当前尚未开放。");
    }

    /// <summary>编码活动正文，字段严格沿54、64、7的客户端读取顺序。</summary>
    /// <param name="role">已保存角色。</param><param name="config">固定配置。</param><param name="id">活动编号。</param>
    /// <param name="data">即将封装的正文。</param><returns>原生活动类型。</returns>
    internal static short WriteState(RoleInfo role, GameConfig config, int id, GameByteWriter data)
    {
        if (id is 42 or 43)
        {
            data.Int(1); data.Int(Read(role, id + ":times"));
            int[] opened = Enumerable.Range(1, 12).Where(i => Read(role, id + ":box:" + i) > 0).ToArray();
            data.Int(opened.Length);
            foreach (int i in opened) { data.Int(i); data.Int(Read(role, id + ":box:" + i)); }
            return 54;
        }
        if (id is 46 or 1311)
        {
            data.Int(Read(role, id + ":times")); data.Int(Math.Max(1, Read(role, id + ":layer")));
            int[] opened = Enumerable.Range(1, 24).Where(i => Read(role, id + ":box:" + i + ":id") > 0).ToArray();
            data.Int(opened.Length);
            foreach (int i in opened)
            {
                data.Int(i); data.Int(1); data.Int(Read(role, id + ":box:" + i + ":id"));
                data.Int(Read(role, id + ":box:" + i + ":count"));
            }
            return 64;
        }
        if (id is 47 or 1312)
        {
            JsonElement[] rules = config.Entry("ActivityType7Config", id).EnumerateObject()
                .Select(p => p.Value).OrderBy(p => p.GetProperty("index").GetInt32()).ToArray();
            data.Int(0); data.Int(rules.Length);
            foreach (JsonElement rule in rules)
            {
                int index = rule.GetProperty("index").GetInt32();
                int progress = Read(role, rule.GetProperty("param").GetInt32() + ":layer");
                data.Int(index); data.Int(Math.Min(progress, rule.GetProperty("target").GetInt32()));
                data.Int(Read(role, id + ":claim:" + index)); data.Int(-1);
                data.Int(progress >= rule.GetProperty("target").GetInt32() ? 1 : 0);
            }
            data.Int(0); data.Int(0);
            return 7;
        }
        if (id == 50)
        {
            JsonElement[] rules = config.Entry("ActivityType43Config", 50).EnumerateObject().Select(p => p.Value).ToArray();
            data.Int(rules.Length);
            foreach (JsonElement rule in rules)
            {
                int index = rule.GetProperty("index").GetInt32();
                int used = rule.GetProperty("limit").GetProperty("type").GetInt32() == 1
                    ? role.Game.Counters.GetValueOrDefault("stronger:dragon-shop:" + index) : Read(role, "shop:" + index);
                data.Int(index); data.Int(Math.Max(0, rule.GetProperty("limit").GetProperty("count").GetInt32() - used));
            }
            return 43;
        }
        data.Int(0);
        return 4;
    }
}
