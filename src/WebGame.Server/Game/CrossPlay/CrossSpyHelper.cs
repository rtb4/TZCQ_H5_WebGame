using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 跨服刺探情报（客户端 KfAtkDefCC，系统号 133 下的 1/2/4/5 四个消息）的本地口径。
/// 原版要去别的战区点雕像刺探、交付后领奖；本服只有一个区，所以情报目标固定为本服自己，
/// 取数仍按 CADSpyConfig 的四档品质、每日次数与 openDay 奖励组，不伪造跨服玩家。
/// 正文全是客户端自定义二进制（int/double/string），不是 Protobuf。
/// </summary>
internal static class CrossSpyHelper
{
    /// <summary>PackageID.KfAtkDef。</summary>
    internal const int SystemId = 133;

    /// <summary>双向：上行 (type,param) 请求，下行情报状态。</summary>
    internal const int InfoMsg = 1;

    /// <summary>雕像列表，客户端进图后请求。</summary>
    internal const int StatueMsg = 2;

    /// <summary>刷新结果的单 int 回包，只用来播特效。</summary>
    internal const int RefreshMsg = 4;

    /// <summary>目标名次回包。</summary>
    internal const int RankMsg = 5;

    /// <summary>参战区服列表，客户端只用它判断“是不是单服”。</summary>
    internal const int TopListMsg = 57;

    /// <summary>PackageID.Guanqia，结算奖励弹窗走这里。</summary>
    internal const int AwardSystemId = 1;

    /// <summary>1/75 doAwardResult。</summary>
    internal const int AwardMessageId = 75;

    /// <summary>ResultAwardType.KfSpyAcpAndSmt，对应 KfSpyAcpAndSmtAwardWin。</summary>
    internal const int AwardResultType = 32;

    /// <summary>未接取任务。</summary>
    internal const int StateNone = 0;

    /// <summary>已接取、还没出情报。</summary>
    internal const int StateAccepted = 1;

    /// <summary>情报已就绪，可刷新或前往刺探。</summary>
    internal const int StateReady = 2;

    /// <summary>已刺探，可交付。</summary>
    internal const int StateSpied = 3;

    /// <summary>次数字段键：已接取任务数。</summary>
    internal const string UsedKey = "spy:used";

    /// <summary>状态字段键。</summary>
    internal const string StateKey = "spy:state";

    /// <summary>当前情报品质键。</summary>
    internal const string GradeKey = "spy:grade";

    /// <summary>目标雕像序号键（1~3）。</summary>
    internal const string StatueKey = "spy:statue";

    /// <summary>日切键，跨天把次数与情报清零。</summary>
    internal const string DayKey = "spy:day";

    /// <summary>四档品质的抽中权重，红色情报最低，和客户端 isHighest 保持同一档序。</summary>
    private static readonly int[] Weights = [45, 30, 18, 7];

    /// <summary>跨天时把刺探事实清空：次数、状态、品质与雕像都不跨日保留。</summary>
    /// <param name="role">权威角色。</param>
    internal static void ResetIfNewDay(RoleInfo role)
    {
        int day = ItemUseCountHelper.CurrentDay();
        if (role.Game.Counters.GetValueOrDefault(DayKey) == day) return;
        role.Game.Counters[DayKey] = day;
        role.Game.Counters[UsedKey] = 0;
        role.Game.Counters[StateKey] = StateNone;
        role.Game.Counters[GradeKey] = 0;
        role.Game.Counters[StatueKey] = 0;
    }

    /// <summary>今天已接取次数。</summary>
    /// <param name="role">权威角色。</param>
    /// <returns>次数。</returns>
    internal static int Used(RoleInfo role) => Math.Max(0, role.Game.Counters.GetValueOrDefault(UsedKey));

    /// <summary>当前状态。</summary>
    /// <param name="role">权威角色。</param>
    /// <returns>0~3。</returns>
    internal static int State(RoleInfo role) =>
        Math.Clamp(role.Game.Counters.GetValueOrDefault(StateKey), StateNone, StateSpied);

    /// <summary>当前情报品质，没有情报时为 0。</summary>
    /// <param name="role">权威角色。</param>
    /// <returns>1~4。</returns>
    internal static int Grade(RoleInfo role) => Math.Clamp(role.Game.Counters.GetValueOrDefault(GradeKey), 0, 4);

    /// <summary>当日可接取次数：CrossAtkDefBaseConfig.spyCount，缺失按 2。</summary>
    /// <param name="config">固定配置。</param>
    /// <returns>上限。</returns>
    internal static int Limit(GameConfig config)
    {
        JsonElement table = config.Table("CrossAtkDefBaseConfig");
        return table.ValueKind == JsonValueKind.Object && table.TryGetProperty("spyCount", out JsonElement value) &&
            value.ValueKind == JsonValueKind.Number
            ? Math.Max(1, value.GetInt32()) : 2;
    }

    /// <summary>按权重抽一档情报品质。</summary>
    /// <returns>1~4。</returns>
    internal static int RollGrade()
    {
        int total = Weights.Sum();
        int point = Random.Shared.Next(total);
        for (int index = 0; index < Weights.Length; index++)
        {
            if (point < Weights[index]) return index + 1;
            point -= Weights[index];
        }
        return 1;
    }

    /// <summary>取某一档情报的配置节点。</summary>
    /// <param name="config">固定配置。</param>
    /// <param name="grade">1~4。</param>
    /// <returns>配置节点；缺失为空。</returns>
    internal static JsonElement GradeConfig(GameConfig config, int grade)
    {
        JsonElement table = config.Table("CADSpyConfig");
        return table.ValueKind == JsonValueKind.Object &&
            table.TryGetProperty(grade.ToString(CultureInfo.InvariantCulture), out JsonElement row)
            ? row : default;
    }

    /// <summary>读某一档的消耗组（cost=一键刺探，upCost=刷新情报）。</summary>
    /// <param name="config">固定配置。</param>
    /// <param name="grade">1~4。</param>
    /// <param name="field">配置字段名。</param>
    /// <returns>消耗项；未配置时为空。</returns>
    internal static RewardInfo[] Cost(GameConfig config, int grade, string field)
    {
        JsonElement row = GradeConfig(config, grade);
        return row.ValueKind == JsonValueKind.Object && row.TryGetProperty(field, out JsonElement cost) &&
            cost.ValueKind == JsonValueKind.Array
            ? RewardHelper.Read(cost) : [];
    }

    /// <summary>按开服天数选该档情报的奖励组。</summary>
    /// <param name="config">固定配置。</param>
    /// <param name="grade">1~4。</param>
    /// <returns>奖励项；没有匹配段时为空。</returns>
    internal static RewardInfo[] Rewards(GameConfig config, int grade)
    {
        JsonElement row = GradeConfig(config, grade);
        if (row.ValueKind != JsonValueKind.Object ||
            !row.TryGetProperty("rewards", out JsonElement groups) || groups.ValueKind != JsonValueKind.Array)
            return [];
        int day = Math.Max(1, config.ServerOpenDay);
        foreach (JsonElement group in groups.EnumerateArray())
        {
            if (!group.TryGetProperty("openDay", out JsonElement range) || range.ValueKind != JsonValueKind.Array ||
                range.GetArrayLength() < 2)
                continue;
            if (day < range[0].GetInt32() || day > range[1].GetInt32()) continue;
            return group.TryGetProperty("rewards", out JsonElement list) ? RewardHelper.Read(list) : [];
        }
        return [];
    }

    /// <summary>133/1 下行正文：spyTime、state、targetSrvId、targetStatueIndex、spyId、rankType、targetPlayerId、targetName、jobPower。</summary>
    /// <param name="role">权威角色。</param>
    /// <param name="config">固定配置。</param>
    /// <returns>正文字节。</returns>
    internal static byte[] InfoBody(RoleInfo role, GameConfig config)
    {
        ResetIfNewDay(role);
        int grade = Grade(role);
        int state = State(role);
        int statue = Math.Clamp(role.Game.Counters.GetValueOrDefault(StatueKey), 0, 3);
        if (state >= StateReady && statue == 0) statue = 1;
        using GameByteWriter writer = new();
        // 客户端用 leftSpyMaxTime - spyTime 判断今天还能不能领（<=0 直接不发 getTask），
        // 历史坏账（实测 522/2）会把这个值压成负数导致“领取任务”点了没反应，超上限按 0 报。
        int usedToday = Used(role);
        writer.Int(usedToday > Limit(config) ? 0 : usedToday);
        writer.Int(state);
        writer.Int(role.ServerId);
        writer.Int(statue);
        writer.Int(grade);
        writer.Int(1);
        writer.Double(role.ActorId);
        writer.String(role.Name);
        writer.Double(RoleAttrHelper.GetPower(role));
        return writer.ToArray();
    }

    /// <summary>133/57 正文：参战区服条数与每条的 (srvId, name, actId)。</summary>
    /// <param name="role">权威角色。</param>
    /// <returns>正文字节。</returns>
    internal static byte[] TopListBody(RoleInfo role)
    {
        using GameByteWriter writer = new();
        writer.Int(1);
        writer.Int(role.ServerId);
        writer.String(role.Name + "·本服");
        writer.Double(0);
        return writer.ToArray();
    }

    /// <summary>1/75 正文：结果类型、成功位、奖励条数，逐条 (type, id, count)。</summary>
    /// <remarks>
    /// 客户端 GuanqiaCC.doAwardResult 逐条 readInts(3) 后按 RewardData.create(ints[1], ints[2], ints[0])
    /// 组装，即三元组顺序是 type、id、count；写成 id、count、type 会让结算弹窗显示成一堆错道具。
    /// </remarks>
    /// <param name="rewards">本次发放的奖励。</param>
    /// <returns>正文字节。</returns>
    internal static byte[] AwardBody(IEnumerable<RewardInfo> rewards)
    {
        RewardInfo[] list = rewards.Where(item => item.Count > 0).ToArray();
        using GameByteWriter writer = new();
        writer.Int(AwardResultType);
        writer.Int(1);
        writer.Int(list.Length);
        foreach (RewardInfo reward in list)
        {
            writer.Int(reward.Type);
            writer.Int(reward.Id);
            writer.Int(checked((int)reward.Count));
        }
        return writer.ToArray();
    }
}
