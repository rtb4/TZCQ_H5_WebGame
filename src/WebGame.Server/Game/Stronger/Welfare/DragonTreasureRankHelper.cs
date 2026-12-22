using System.Text.Json;

namespace WebGame.Server;

/// <summary>龙宫48/1313每日层数排行的角色事实、门槛名次与固定25/3编码。</summary>
internal static class DragonTreasureRankHelper
{
    private const string Prefix = "stronger:dragon-rank:";
    private const int RankType = 1015;

    /// <summary>记录一次探宝后的每日最高层和累计次数，避免次日清理覆盖前一日事实。</summary>
    /// <param name="role">本次探宝的独立角色候选。</param>
    /// <param name="activityId">关联排行活动48或1313。</param>
    /// <param name="sourceId">产生层数的探宝活动46或1311。</param>
    internal static void RecordDraw(RoleInfo role, int activityId, int sourceId)
    {
        int day = role.Game.Counters.GetValueOrDefault(StrongerActivityHelper.Prefix + "day");
        int layer = Math.Max(1, role.Game.Counters.GetValueOrDefault(
            StrongerActivityHelper.Prefix + sourceId + ":layer"));
        int draws = role.Game.Counters.GetValueOrDefault(StrongerActivityHelper.Prefix + sourceId + ":times");
        string key = Prefix + activityId + ":" + day;
        role.Game.Counters[key + ":layer"] = Math.Max(layer,
            role.Game.Counters.GetValueOrDefault(key + ":layer"));
        role.Game.Counters[key + ":draws"] = Math.Max(draws,
            role.Game.Counters.GetValueOrDefault(key + ":draws"));
    }

    /// <summary>按客户端门槛将有效角色稳定排序并为其分配可达到的配置名次。</summary>
    /// <param name="roles">包含在线缓存覆盖的本服完整角色集合。</param>
    /// <param name="config">固定活动门槛配置。</param>
    /// <param name="activityId">48或1313。</param>
    /// <param name="day">UTC+8业务日，已结束日期的事实不会再随新日开格变化。</param>
    /// <returns>达到上榜门槛的至多十个角色；未达高档门槛的名次保留空位。</returns>
    internal static (RoleInfo Role, int Rank, int Layer)[] BuildRank(
        IEnumerable<RoleInfo> roles, GameConfig config, int activityId, int day)
    {
        string key = Prefix + activityId + ":" + day;
        JsonElement[] entries = config.Entry("ActivityType4Config", activityId)
            .EnumerateObject().Select(property => property.Value)
            .OrderBy(rule => rule.GetProperty("ranking").GetInt32()).ToArray();
        var candidates = roles.Select(role => (
                Role: role,
                Layer: role.Game.Counters.GetValueOrDefault(key + ":layer"),
                Draws: role.Game.Counters.GetValueOrDefault(key + ":draws")))
            .Where(entry => entry.Layer > 0)
            .OrderByDescending(entry => entry.Layer)
            .ThenByDescending(entry => entry.Draws)
            .ThenBy(entry => entry.Role.ActorId);
        List<(RoleInfo Role, int Rank, int Layer)> result = [];
        int slot = 0;
        foreach (var candidate in candidates)
        {
            // 门槛未满足则让该名次空缺；每个合法名次至多分配一人，不能多人领同一档。
            while (slot < entries.Length &&
                   candidate.Layer < entries[slot].GetProperty("value").GetInt32())
                slot++;
            if (slot == entries.Length) break;
            result.Add((candidate.Role, entries[slot++].GetProperty("ranking").GetInt32(), candidate.Layer));
        }
        return result.ToArray();
    }

    /// <summary>列出角色已结束但未发奖的活动日；历史层数不随领取删除，以保证离线榜单稳定。</summary>
    /// <param name="role">权威角色快照。</param><param name="activityId">48或1313。</param>
    /// <returns>从早到晚的待结算业务日。</returns>
    internal static int[] PendingDays(RoleInfo role, int activityId)
    {
        string prefix = Prefix + activityId + ":";
        return role.Game.Counters.Keys.Where(key =>
                key.StartsWith(prefix, StringComparison.Ordinal) && key.EndsWith(":layer", StringComparison.Ordinal))
            .Select(key => key.Substring(prefix.Length, key.Length - prefix.Length - ":layer".Length))
            .Select(text => int.TryParse(text, out int day) ? day : 0)
            .Where(day => day > 0 && day < ItemUseCountHelper.CurrentDay() &&
                          !role.Game.Claims.Contains(Prefix + activityId + ":" + day + ":settled"))
            .Order()
            .ToArray();
    }

    /// <summary>在独立角色候选中发放已结束日奖励并记录领取位，保存失败时整体回滚。</summary>
    /// <param name="role">独立角色候选。</param><param name="config">真实奖励配置。</param>
    /// <param name="activityId">48或1313。</param><param name="day">已结束的业务日。</param>
    /// <param name="rows">包含离线角色的该日完整排名。</param>
    internal static void Settle(RoleInfo role, GameConfig config, int activityId, int day,
        (RoleInfo Role, int Rank, int Layer)[] rows)
    {
        if (day >= ItemUseCountHelper.CurrentDay())
            throw new GameplayException("当日龙宫排行尚未结束。");
        string claim = Prefix + activityId + ":" + day + ":settled";
        if (role.Game.Claims.Contains(claim)) return;
        var own = rows.FirstOrDefault(row => row.Role.ActorId == role.ActorId);
        JsonElement special = config.Entry("ActivityType4_1Config", activityId)
            .GetProperty("specRank");
        int draws = role.Game.Counters.GetValueOrDefault(Prefix + activityId + ":" + day + ":draws");
        // 当前有效皮肤承诺满800次无视排名必得第一名奖励；同日只发较高的一份。
        int rewardRank = draws >= special.GetProperty("val").GetInt32()
            ? special.GetProperty("rank").GetInt32() : own.Rank;
        if (rewardRank > 0)
        {
            JsonElement rule = config.Entry("ActivityType4Config", activityId)
                .GetProperty(rewardRank.ToString());
            RewardInfo[] rewards = RewardHelper.Read(rule.GetProperty("rewards"));
            // 排行结算在登录/跨日后台触发，玩家当时背包可能已满；原来直接Apply到背包时
            // 满包会抛“背包空间不足”并放弃该日奖励，表现为“排行奖励不发送邮件/收不到”。
            // 改为系统邮件投递：投递键保证同一日只发一次，邮件附件允许溢出且不占背包。
            MailHelper.Add(role, config, claim + ":mail", "龙宫秘宝排行奖励",
                $"龙宫秘宝第{day}日排行第{rewardRank}名奖励", rewards);
        }
        role.Game.Claims.Add(claim);
    }

    /// <summary>编码固定S25/3榜单响应，字段次序取自ActivityType4CC与DabiaoData。</summary>
    /// <param name="writer">目标正文。</param><param name="rows">已按客户端名次排序的榜单。</param>
    /// <param name="self">请求角色。</param><param name="activityId">48或1313。</param>
    /// <param name="day">与榜单计算相同的UTC+8业务日。</param>
    internal static void WriteResponse(GameByteWriter writer,
        (RoleInfo Role, int Rank, int Layer)[] rows, RoleInfo self, int activityId, int day)
    {
        int selfRank = rows.FirstOrDefault(row => row.Role.ActorId == self.ActorId).Rank;
        int selfLayer = self.Game.Counters.GetValueOrDefault(
            Prefix + activityId + ":" + day + ":layer");
        writer.Int(1);
        writer.Int(selfRank);
        writer.Int(selfLayer);
        writer.Int(RankType);
        writer.Int(rows.Length);
        foreach ((RoleInfo role, int rank, int layer) in rows)
        {
            writer.Short(checked((short)rank));
            writer.Double(role.ActorId);
            writer.String(role.Name);
            writer.Int(role.Level);
            writer.Int(role.Game.RebirthLevel + role.Game.ExtraRebirthLevel);
            writer.String("");
            writer.Int(layer);
            writer.Int(role.Sex);
            writer.Int(role.Job);
            writer.Int(role.ServerId);
            writer.Int(AscensionHelper.TotalLevel(role));
        }
    }
}
