using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 次元矿脉（客户端 DimensionLodeCC，复用系统号 49 = PackageID.Mine）的矿工雇佣、基础数据与日志。
/// 客户端之前在 49/8 上发 c2sCrossStartOre{lv} 等回包，服务端只登记了 49/1、49/2，点击雇佣没有任何反应。
/// 协议依据 9589ea2b96...js 内的 pbjs 定义：
/// s2cCrossOre 1 oerInfo(repeated crossOreInfoProto) / 2 doubleFlag；s2cCrossOreLog 1 log；
/// c2sCrossStartOre 1 lv；s2cCrossOreInfo 1 ore / 2 plunder / 3 help；
/// s2cCrossOreResult 1 workerLv / 2 reward / 3 revenge / 4 specAttr。
/// </summary>
public sealed partial class NetworkEngine
{
    /// <summary>绑定次元矿脉的矿脉总览、日志、雇佣与掠夺请求。</summary>
    private void RegisterOreHireHandlers()
    {
        RegisterBinary(OreHireHelper.SystemId, 6, SendOreBaseAsync);
        RegisterBinary(OreHireHelper.SystemId, 7, SendOreLogAsync);
        RegisterBinary(OreHireHelper.SystemId, 8, HireOreWorkerAsync);
        // 49/9 上行是 c2sCrossOreLoot{aid}：点"掠夺"就发这一条，原来没注册，点了完全没反应。
        RegisterBinary(OreHireHelper.SystemId, 9, LootOreAsync);
    }

    /// <summary>回矿脉里的矿工列表：本服没有真实跨服对手，放两个可掠夺的机器人。</summary>
    /// <remarks>客户端掠夺页（DimensionLodeLootPanel）直接读这份 oerInfo，过滤条件是
    /// 「aid>100 且 结束时间距今不足 lootTimeLimit(60s)」就丢弃，所以机器人编号必须大于 100、
    /// 结束时间必须在未来至少 60 秒之后；写成过去时间会让掠夺页显示「暂无矿工在采矿」。</remarks>
    /// <param name="session">当前会话。</param><param name="body">客户端正文，未使用。</param>
    /// <returns>49/6 发送完成的任务。</returns>
    private Task SendOreBaseAsync(ClientSession session, byte[] body)
    {
        RoleInfo role = roles.Get(session);
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        // 结束时间要给在未来，客户端只保留「还能挖 lootTimeLimit 秒以上」的矿工。
        long robotEndTime = now + OreHireHelper.RobotMiningSeconds;
        int plunderCnt = OreHireHelper.PlunderCnt(config);
        return SendAsync(session, OreHireHelper.SystemId, 6, PacketHelper.Write(output =>
        {
            foreach (OreHireHelper.Robot robot in OreHireHelper.Robots(config))
            {
                bool plundered = OreHireHelper.RobotPlundered(role, robot.Aid);
                PacketHelper.Nested(output, 1, PacketHelper.Write(info =>
                {
                    PacketHelper.Int(info, 1, robot.Level);
                    PacketHelper.Int(info, 2, 0);
                    PacketHelper.Double(info, 3, robotEndTime);
                    PacketHelper.Int(info, 4, robot.X);
                    PacketHelper.Int(info, 5, robot.Y);
                    PacketHelper.Text(info, 6, robot.Name);
                    PacketHelper.Double(info, 7, robot.Aid);
                    PacketHelper.Int(info, 8, settings.ServerId);
                    PacketHelper.Int(info, 9, 0);
                    PacketHelper.Text(info, 10, string.Empty);
                    PacketHelper.Double(info, 11, 0);
                    PacketHelper.Int(info, 12, 0);
                    if (plundered)
                    {
                        // plunderer 里记上"我已经掠夺过这个矿工"：客户端按 plunderCnt 比对次数，
                        // 打满才会把这一行置灰并拒绝重复点，所以这里直接写满额。
                        PacketHelper.Nested(info, 13, PacketHelper.Write(entry =>
                        {
                            PacketHelper.Double(entry, 1, role.ActorId);
                            PacketHelper.Int(entry, 2, settings.ServerId);
                            PacketHelper.Text(entry, 3, role.Name ?? string.Empty);
                            PacketHelper.Int(entry, 4, plunderCnt);
                        }));
                    }
                    PacketHelper.Int(info, 14, 0);
                }));
            }
            PacketHelper.Int(output, 2, 0);
        }));
    }

    /// <summary>回空日志列表。</summary>
    /// <param name="session">当前会话。</param><param name="body">客户端正文，未使用。</param>
    /// <returns>49/7 发送完成的任务。</returns>
    private Task SendOreLogAsync(ClientSession session, byte[] body) =>
        SendAsync(session, OreHireHelper.SystemId, 7, PacketHelper.Write(_ => { }));

    /// <summary>处理一次矿工雇佣：核对每日次数与消耗，发放该品级奖励并回推剩余次数。</summary>
    /// <param name="session">当前会话。</param><param name="body">c2sCrossStartOre 正文。</param>
    /// <returns>49/8 与 49/14 发送完成的任务。</returns>
    private async Task HireOreWorkerAsync(ClientSession session, byte[] body)
    {
        Dictionary<int, object> fields = PacketHelper.Read(body);
        int level = PacketHelper.Int(fields, 1);
        RoleInfo before = roles.Get(session);
        int used = OreHireHelper.Used(before);
        if (used >= OreHireHelper.DailyLimit(config))
            throw new GameplayException("今日采矿次数已用完。");
        if (OreHireHelper.Worker(config, level) is not JsonElement)
            throw new GameplayException("该矿工品级尚未开放。");
        RewardInfo[] costs = OreHireHelper.Cost(config, level);
        RewardInfo[] rewards = OreHireHelper.Rewards(config, level);
        if (rewards.Length == 0)
            throw new GameplayException("该矿工品级没有奖励配置。");
        if (costs.Any(cost => cost.Type == 0 &&
            RewardHelper.Available(before, config, cost.Id) < cost.Count))
            throw new GameplayException("雇佣所需货币不足。");
        await CommitGameplayAsync(session, role =>
        {
            if (costs.Length > 0)
                RewardHelper.Consume(role, config, costs);
            RewardHelper.Apply(role, config, rewards);
            OreHireHelper.Mark(role);
        });
        await SendAsync(session, OreHireHelper.SystemId, 14, PacketHelper.Write(output =>
        {
            PacketHelper.Int(output, 1, level);
            foreach (RewardInfo reward in rewards)
                PacketHelper.Nested(output, 2, RewardBody(reward));
            PacketHelper.Int(output, 4, 0);
        }));
        RoleInfo after = roles.Get(session);
        await SendOreTimesAsync(session, after);
    }

    /// <summary>回 49/8 次数：客户端自己算"上限−已用"，所以这里必须发已用次数。</summary>
    /// <remarks>DimensionLodeCC.postTimesInfo 把三个字段直接存成 hireTimes/lootTimes/helpTimes，
    /// 面板显示的是 oreLimit-hireTimes、plunderLimit-lootTimes，并且 isHaveLootTimes 也按"已用&lt;上限"判断。
    /// 之前发的是剩余次数，界面就成了"挖了3次还显示3/3"。</remarks>
    /// <param name="session">当前会话。</param><param name="role">已提交角色。</param>
    /// <returns>49/8 发送完成的任务。</returns>
    private Task SendOreTimesAsync(ClientSession session, RoleInfo role) =>
        SendAsync(session, OreHireHelper.SystemId, 8, PacketHelper.Write(output =>
        {
            PacketHelper.Int(output, 1, OreHireHelper.Used(role));
            PacketHelper.Int(output, 2, OreHireHelper.PlunderUsed(role));
            PacketHelper.Int(output, 3, OreHireHelper.HelpLimit(config));
        }));

    /// <summary>处理一次掠夺：扣一次掠夺次数，按目标矿工品级发 successRewards，并回战报。</summary>
    /// <remarks>客户端点击后只发 c2sCrossOreLoot{aid}，战报窗由 49/13（s2cCrossOreWarResult）打开，
    /// 奖励在服务端直接入包；战报打开后还要重推 49/8 与 49/6，剩余次数和"已掠夺"标记才会刷新。</remarks>
    /// <param name="session">当前会话。</param><param name="body">c2sCrossOreLoot 正文。</param>
    /// <returns>49/13、49/8、49/6 发送完成的任务。</returns>
    private async Task LootOreAsync(ClientSession session, byte[] body)
    {
        Dictionary<int, object> fields = PacketHelper.Read(body);
        long aid = (long)Math.Round(PacketHelper.Double(fields, 1));
        RoleInfo before = roles.Get(session);
        if (OreHireHelper.PlunderUsed(before) >= OreHireHelper.PlunderLimit(config))
            throw new GameplayException("今日掠夺次数已用完。");
        if (OreHireHelper.RobotOf(config, aid) is not OreHireHelper.Robot robot)
            throw new GameplayException("该矿工不在可掠夺列表里。");
        if (OreHireHelper.RobotPlundered(before, robot.Aid))
            throw new GameplayException("已掠夺过该矿工。");
        RewardInfo[] rewards = OreHireHelper.LootRewards(config, robot.Level);
        if (rewards.Length == 0)
            throw new GameplayException("该矿工没有掠夺奖励配置。");
        await CommitGameplayAsync(session, role =>
        {
            RewardHelper.Apply(role, config, rewards);
            OreHireHelper.MarkPlunder(role, robot.Aid);
        });
        RoleInfo after = roles.Get(session);
        UIMessage.SendLogger($"次元矿脉：{after.Name} 掠夺 {robot.Name}（品级 {robot.Level}），发放 {rewards.Length} 项，" +
            $"今日已掠夺 {OreHireHelper.PlunderUsed(after)}/{OreHireHelper.PlunderLimit(config)} 次。");
        await SendAsync(session, OreHireHelper.SystemId, 13, PacketHelper.Write(output =>
        {
            PacketHelper.Int(output, 1, 1);
            PacketHelper.Int(output, 2, 1);
            PacketHelper.Text(output, 3, robot.Name);
            PacketHelper.Int(output, 4, robot.Level);
            PacketHelper.Int(output, 5, 0);
        }));
        await SendOreTimesAsync(session, after);
        await SendOreBaseAsync(session, []);
    }

    /// <summary>编码单个奖励项，供 s2cCrossOreResult.reward 使用。</summary>
    /// <param name="reward">奖励项。</param>
    /// <returns>rewardProto 正文。</returns>
    private static byte[] RewardBody(RewardInfo reward) => PacketHelper.Write(output =>
    {
        PacketHelper.Int(output, 1, reward.Type);
        PacketHelper.Int(output, 2, reward.Id);
        PacketHelper.Int(output, 3, checked((int)Math.Clamp(reward.Count, 0, int.MaxValue)));
    });
}

/// <summary>次元矿脉的配置读取与每日次数事实。</summary>
internal static class OreHireHelper
{
    /// <summary>PackageID.Mine。</summary>
    internal const byte SystemId = 49;

    /// <summary>机器人矿工的结束时间距现在多少秒：必须大于 lootTimeLimit(60s) 才会出现在掠夺页。</summary>
    internal const int RobotMiningSeconds = 3600;

    /// <summary>同一个掠夺者最多能掠夺同一台矿工几次（OreBaseConfig.plunderCnt）。</summary>
    /// <param name="config">固定配置。</param>
    /// <returns>次数，默认 2。</returns>
    internal static int PlunderCnt(GameConfig config) =>
        Math.Max(1, Number(config.Table("OreBaseConfig"), "plunderCnt", 2));

    private const string DayKey = "ore:day";
    private const string UsedKey = "ore:used";
    private const string PlunderDayKey = "ore:pday";
    private const string PlunderUsedKey = "ore:pused";
    private const string RobotClaimPrefix = "ore:pr:";

    /// <summary>一个可掠夺的机器人矿工：编号、品级、展示名、所在格。</summary>
    /// <param name="Aid">虚拟角色编号，必须大于 100，否则客户端掠夺页会把这条过滤掉。</param>
    /// <param name="Level">矿工品级，对应 CrossOerConfig 的键。</param>
    /// <param name="Name">展示名。</param>
    /// <param name="X">矿脉场景 X。</param>
    /// <param name="Y">矿脉场景 Y。</param>
    internal readonly record struct Robot(long Aid, int Level, string Name, int X, int Y);

    /// <summary>本服固定投放的两个可掠夺机器人（单区没有真实跨服对手）。</summary>
    /// <param name="config">固定配置。</param>
    /// <returns>机器人列表，最多 plunderWorkerLimit 个。</returns>
    internal static Robot[] Robots(GameConfig config)
    {
        // 位置取 OreBaseConfig.pos 的末尾几格，避开出生点，站上去也不影响别的玩法。
        JsonElement oreBase = config.Table("OreBaseConfig");
        JsonElement[] positions = oreBase.ValueKind == JsonValueKind.Object &&
            oreBase.TryGetProperty("pos", out JsonElement pos) && pos.ValueKind == JsonValueKind.Array
            ? pos.EnumerateArray().ToArray()
            : [];
        int index = 0;
        List<Robot> list = [];
        foreach ((long aid, int level, string name) in new (long, int, string)[]
                 {
                     (910000001L, 2, "采矿机器人·甲"),
                     (910000002L, 1, "采矿机器人·乙")
                 })
        {
            int x = 12 + index * 3, y = 10 + index * 2;
            if (positions.Length > 0)
            {
                JsonElement row = positions[Math.Min(index, positions.Length - 1)];
                if (row.ValueKind == JsonValueKind.Array && row.GetArrayLength() >= 2)
                {
                    x = row[0].GetInt32();
                    y = row[1].GetInt32();
                }
            }
            list.Add(new Robot(aid, level, name, x, y));
            index++;
        }
        return list.ToArray();
    }

    /// <summary>按编号找机器人。</summary>
    /// <param name="config">固定配置。</param><param name="aid">角色编号。</param>
    /// <returns>找到返回机器人，否则 null。</returns>
    internal static Robot? RobotOf(GameConfig config, long aid)
    {
        foreach (Robot robot in Robots(config))
        {
            if (robot.Aid == aid)
                return robot;
        }
        return null;
    }

    /// <summary>今日已用掠夺次数。</summary>
    /// <param name="role">角色事实。</param>
    /// <returns>已用次数。</returns>
    internal static int PlunderUsed(RoleInfo role)
    {
        int today = ItemUseCountHelper.CurrentDay();
        return role.Game.Counters.GetValueOrDefault(PlunderDayKey) == today
            ? Math.Max(0, role.Game.Counters.GetValueOrDefault(PlunderUsedKey)) : 0;
    }

    /// <summary>该机器人今天是否已被本人掠夺过。</summary>
    /// <param name="role">角色事实。</param><param name="aid">机器人编号。</param>
    /// <returns>已掠夺返回 true。</returns>
    internal static bool RobotPlundered(RoleInfo role, long aid)
    {
        int today = ItemUseCountHelper.CurrentDay();
        return role.Game.Counters.GetValueOrDefault(
            RobotClaimPrefix + aid.ToString(CultureInfo.InvariantCulture)) == today;
    }

    /// <summary>记录一次掠宊：累计当日次数并标记该机器人已掠夺。</summary>
    /// <param name="role">事务内的角色候选。</param><param name="aid">机器人编号。</param>
    internal static void MarkPlunder(RoleInfo role, long aid)
    {
        int today = ItemUseCountHelper.CurrentDay();
        int used = PlunderUsed(role);
        role.Game.Counters[PlunderDayKey] = today;
        role.Game.Counters[PlunderUsedKey] = used + 1;
        role.Game.Counters[RobotClaimPrefix + aid.ToString(CultureInfo.InvariantCulture)] = today;
    }

    /// <summary>掠夺奖励（CrossOerConfig[lv].successRewards 的首档），缺失时回落雇佣奖励。</summary>
    /// <param name="config">固定配置。</param><param name="level">矿工品级。</param>
    /// <returns>奖励列表。</returns>
    internal static RewardInfo[] LootRewards(GameConfig config, int level)
    {
        RewardInfo[] rewards = Group(config, level, "successRewards");
        return rewards.Length != 0 ? rewards : Rewards(config, level);
    }

    /// <summary>每日采矿次数上限（OreBaseConfig.oreLimit）。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>次数上限。</returns>
    internal static int DailyLimit(GameConfig config) =>
        Math.Max(1, Number(config.Table("OreBaseConfig"), "oreLimit", 3));

    /// <summary>每日掠夺次数上限（OreBaseConfig.plunderLimit）。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>次数上限。</returns>
    internal static int PlunderLimit(GameConfig config) =>
        Math.Max(0, Number(config.Table("OreBaseConfig"), "plunderLimit", 2));

    /// <summary>每日帮助复仇次数上限（OreBaseConfig.helpLimit）。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>次数上限。</returns>
    internal static int HelpLimit(GameConfig config) =>
        Math.Max(0, Number(config.Table("OreBaseConfig"), "helpLimit", 3));

    /// <summary>读取今日已用采矿次数。</summary>
    /// <param name="role">角色事实。</param>
    /// <returns>已用次数。</returns>
    internal static int Used(RoleInfo role)
    {
        int today = ItemUseCountHelper.CurrentDay();
        return role.Game.Counters.GetValueOrDefault(DayKey) == today
            ? Math.Max(0, role.Game.Counters.GetValueOrDefault(UsedKey)) : 0;
    }

    /// <summary>记录一次采矿，跨自然日自动归零。</summary>
    /// <param name="role">事务内的角色候选。</param>
    internal static void Mark(RoleInfo role)
    {
        int today = ItemUseCountHelper.CurrentDay();
        int used = Used(role);
        role.Game.Counters[DayKey] = today;
        role.Game.Counters[UsedKey] = used + 1;
    }

    /// <summary>读取矿工品级配置。</summary>
    /// <param name="config">固定客户端配置。</param><param name="level">品级。</param>
    /// <returns>配置条目；缺失时为空。</returns>
    internal static JsonElement? Worker(GameConfig config, int level)
    {
        JsonElement table = config.Table("CrossOerConfig");
        if (level <= 0 || table.ValueKind != JsonValueKind.Object ||
            !table.TryGetProperty(level.ToString(CultureInfo.InvariantCulture), out JsonElement entry) ||
            entry.ValueKind != JsonValueKind.Object)
            return null;
        return entry;
    }

    /// <summary>读取雇佣消耗（CrossOerConfig.cost 的首档）。</summary>
    /// <param name="config">固定客户端配置。</param><param name="level">品级。</param>
    /// <returns>消耗列表。</returns>
    internal static RewardInfo[] Cost(GameConfig config, int level) => Group(config, level, "cost");

    /// <summary>读取雇佣奖励（CrossOerConfig.rewards 的首档）。</summary>
    /// <param name="config">固定客户端配置。</param><param name="level">品级。</param>
    /// <returns>奖励列表。</returns>
    internal static RewardInfo[] Rewards(GameConfig config, int level) => Group(config, level, "rewards");

    /// <summary>读取按开放天数分档的配置组，取首档奖励。</summary>
    /// <param name="config">固定客户端配置。</param><param name="level">品级。</param>
    /// <param name="field">字段名。</param>
    /// <returns>奖励列表。</returns>
    private static RewardInfo[] Group(GameConfig config, int level, string field)
    {
        if (Worker(config, level) is not JsonElement entry ||
            !entry.TryGetProperty(field, out JsonElement groups) ||
            groups.ValueKind != JsonValueKind.Array)
            return [];
        foreach (JsonElement group in groups.EnumerateArray())
        {
            if (group.ValueKind == JsonValueKind.Object &&
                group.TryGetProperty("rewards", out JsonElement rewards) &&
                rewards.ValueKind == JsonValueKind.Array)
                return RewardHelper.Read(rewards);
        }
        return [];
    }

    /// <summary>读取对象字段中的整数。</summary>
    /// <param name="entry">配置对象。</param><param name="field">字段名。</param><param name="fallback">缺失默认值。</param>
    /// <returns>整数配置值。</returns>
    private static int Number(JsonElement entry, string field, int fallback) =>
        entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty(field, out JsonElement value) &&
        value.TryInt32(out int number) ? number : fallback;
}
