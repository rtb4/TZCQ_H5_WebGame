using System.Globalization;

namespace WebGame.Server;

/// <summary>
/// 个人武神殿（104）的本服「可实战」口径：没有跨服对手，就用机器人补满海选 16 人、精英 4 组，
/// 并把集结地（26011/260005）当成擂台——击杀场内的陪练机器人即记为战绩，3 杀即本轮获胜。
/// 客户端 enterMassScene 自己会传送到 MartialGodBaseConfig.preFbId，
/// 所以 104/8 只需回 isInFight 与击杀计数，不需要服务端再推传送。
/// </summary>
internal static class SingleValhallaBots
{
    /// <summary>集结地副本（MartialGodBaseConfig.preFbId）。</summary>
    public const int ArenaInstance = 26011;

    /// <summary>集结地场景（InstanceConfig[26011].scenes[0]）。</summary>
    public const int ArenaScene = 260005;

    /// <summary>陪练机器人用的怪物模板（『26阶』法象BOSS，人形、血量低）。</summary>
    public const int BotMonster = 150126;

    /// <summary>本场击杀计数。</summary>
    public const string KillKey = "single-valhalla:kills";

    /// <summary>本轮是否已判胜（3 杀）。</summary>
    public const string RoundWinKey = "single-valhalla:round-win";

    /// <summary>海选赛段（SingleValhallaMatchingType.prom96）。</summary>
    public const int StageAudition = 1;

    /// <summary>一个机器人：编号、名字、行会、等级、积分。</summary>
    public readonly record struct Bot(long Id, string Name, string Guild, int Level, int Score);

    /// <summary>15 个机器人，配合玩家正好 16 人、4 组。</summary>
    public static readonly Bot[] Roster =
    [
        new(8600000001L, "剑无痕", "逍遥会", 30400, 1860),
        new(8600000002L, "醉卧沙场", "逍遥会", 30120, 1740),
        new(8600000003L, "孤影随风", "铁血盟", 29880, 1655),
        new(8600000004L, "听雪", "铁血盟", 29640, 1580),
        new(8600000005L, "断刃", "散人", 29300, 1490),
        new(8600000006L, "南风知我意", "逍遥会", 28960, 1425),
        new(8600000007L, "白衣渡江", "散人", 28620, 1350),
        new(8600000008L, "千山暮雪", "铁血盟", 28300, 1280),
        new(8600000009L, "长歌", "散人", 27960, 1195),
        new(8600000010L, "北冥", "逍遥会", 27620, 1120),
        new(8600000011L, "烬", "散人", 27280, 1040),
        new(8600000012L, "青衫", "铁血盟", 26940, 965),
        new(8600000013L, "逐月", "散人", 26600, 890),
        new(8600000014L, "踏歌行", "逍遥会", 26260, 815),
        new(8600000015L, "无名", "散人", 25920, 740)
    ];

    /// <summary>是否本服的擂台副本。</summary>
    /// <param name="instanceId">副本号。</param>
    /// <returns>是集结地返回 true。</returns>
    public static bool IsArena(int instanceId) => instanceId == ArenaInstance;
}

/// <summary>个人武神殿·本服擂台与机器人名单的协议实现。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>报名人数：机器人 15 + 玩家本人。</summary>
    private const int AuditionSize = 16;

    /// <summary>每组 4 人。</summary>
    private const int GroupSize = 4;

    /// <summary>一轮判胜所需的击杀数。</summary>
    private const int KillToWin = 3;

    /// <summary>写一条 SingleValhallaGrpData（ints(9) + double + 3 个 string）。</summary>
    /// <param name="body">目标正文。</param><param name="grpId">组号。</param><param name="score">积分。</param>
    /// <param name="win">胜场。</param><param name="lose">负场。</param><param name="upFlag">晋级标记。</param>
    /// <param name="winState">本场胜负态。</param><param name="actorId">角色编号。</param>
    /// <param name="name">名字。</param><param name="guild">行会名。</param><param name="level">等级。</param>
    private void WriteSingleValhallaGroup(List<byte> body, int grpId, int score, int win, int lose,
        int upFlag, int winState, long actorId, string name, string guild, int level)
    {
        ValhallaHelper.Int(body, SingleValhallaBots.StageAudition);
        ValhallaHelper.Int(body, grpId);
        ValhallaHelper.Int(body, settings.ServerId);
        ValhallaHelper.Int(body, score);
        ValhallaHelper.Int(body, win);
        ValhallaHelper.Int(body, lose);
        ValhallaHelper.Int(body, upFlag);
        ValhallaHelper.Int(body, winState);
        ValhallaHelper.Int(body, level);
        ValhallaHelper.Double(body, actorId);
        ValhallaHelper.String(body, name);
        ValhallaHelper.String(body, guild);
        ValhallaHelper.String(body, settings.ServerName + "·" + settings.ServerId.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>玩家在本场的胜负记录，用于海选列表的积分与胜负列。</summary>
    /// <param name="role">角色快照。</param><returns>(胜, 负, 晋级标记)。</returns>
    private (int Win, int Lose, int Up) SingleValhallaRecord(RoleInfo role)
    {
        int kills = ValhallaHelper.Count(role, SingleValhallaBots.KillKey);
        int win = ValhallaHelper.Count(role, SingleValhallaBots.RoundWinKey) != 0 ? 1 : 0;
        return (win, win == 0 && kills > 0 ? 1 : 0, win);
    }

    /// <summary>
    /// 写一条 SingleValhallaAuditionData（104/2 海选专用，不是 GrpData）：
    /// string 服名 → string 角色名 → int 等级 → string 行会名 → double 角色编号 → byte 标记（1=自己）。
    /// </summary>
    /// <param name="body">目标正文。</param><param name="name">角色名。</param><param name="guild">行会名。</param>
    /// <param name="level">等级。</param><param name="actorId">角色编号。</param><param name="self">是否本人。</param>
    private void WriteSingleValhallaAudition(List<byte> body, string name, string guild, int level,
        long actorId, bool self)
    {
        ValhallaHelper.String(body, settings.ServerName + "·" + settings.ServerId.ToString(CultureInfo.InvariantCulture));
        ValhallaHelper.String(body, name);
        ValhallaHelper.Int(body, level);
        ValhallaHelper.String(body, guild);
        ValhallaHelper.Double(body, actorId);
        body.Add(self ? (byte)1 : (byte)0);
    }

    /// <summary>104/2 的 16 人名单：本人 + 15 个机器人，按客户端的 AuditionData 结构逐条写。</summary>
    /// <param name="body">目标正文。</param><param name="role">当前角色。</param>
    private void WriteSingleValhallaAuditionRoster(List<byte> body, RoleInfo role)
    {
        ValhallaHelper.Int(body, AuditionSize);
        WriteSingleValhallaAudition(body, role.Name, GuildNameOf(role), role.Level, role.ActorId, self: true);
        foreach (SingleValhallaBots.Bot bot in SingleValhallaBots.Roster)
            WriteSingleValhallaAudition(body, bot.Name, bot.Guild, bot.Level, bot.Id, self: false);
    }

    /// <summary>把 16 人（玩家 + 15 机器人）按 4 人一组写进正文。</summary>
    /// <param name="body">目标正文。</param><param name="role">当前角色。</param>
    private void WriteSingleValhallaRoster(List<byte> body, RoleInfo role)
    {
        (int win, int lose, int up) = SingleValhallaRecord(role);
        ValhallaHelper.Int(body, AuditionSize);
        WriteSingleValhallaGroup(body, 1, SingleValhallaScore(role), win, lose, up, win, role.ActorId,
            role.Name, GuildNameOf(role), role.Level);
        for (int index = 0; index < SingleValhallaBots.Roster.Length; index++)
        {
            SingleValhallaBots.Bot bot = SingleValhallaBots.Roster[index];
            WriteSingleValhallaGroup(body, (index + 1) / GroupSize + 1, bot.Score, 0, 0, 0, 0,
                bot.Id, bot.Name, bot.Guild, bot.Level);
        }
    }

    /// <summary>玩家积分 = 击杀数 × 200。</summary>
    /// <param name="role">角色快照。</param><returns>积分。</returns>
    private static int SingleValhallaScore(RoleInfo role) =>
        ValhallaHelper.Count(role, SingleValhallaBots.KillKey) * 200;

    /// <summary>取角色所在行会名，没有则为散人。</summary>
    /// <param name="role">角色快照。</param><returns>行会名。</returns>
    private string GuildNameOf(RoleInfo role) => guildStore.ByRole(role.ActorId)?.Name ?? "散人";

    /// <summary>104/2 海选分组：赛段 + 16 人。</summary>
    /// <param name="session">当前会话。</param><param name="body">请求正文（赛段）。</param>
    /// <returns>发送完成的任务。</returns>
    private async Task SendSingleValhallaAuditionRosterAsync(ClientSession session, byte[] body)
    {
        await EnsureSingleValhallaInfoAsync(session);
        RoleInfo role = roles.Get(session);
        List<byte> output = [];
        ValhallaHelper.Int(output, SingleValhallaHelper.FirstInt(body, SingleValhallaBots.StageAudition));
        WriteSingleValhallaAuditionRoster(output, role);
        await SendAsync(session, SingleValhallaHelper.SystemId, 2, [.. output]);
    }

    /// <summary>104/4 精英赛第一轮：轮次 + 4 组对阵（机器人补满）。</summary>
    /// <param name="session">当前会话。</param><param name="body">请求正文（轮次）。</param>
    /// <returns>发送完成的任务。</returns>
    private async Task SendSingleValhallaFirstRoundRosterAsync(ClientSession session, byte[] body)
    {
        await EnsureSingleValhallaInfoAsync(session);
        RoleInfo role = roles.Get(session);
        List<byte> output = [];
        ValhallaHelper.Int(output, SingleValhallaHelper.FirstInt(body, 1));
        WriteSingleValhallaRoster(output, role);
        await SendAsync(session, SingleValhallaHelper.SystemId, 4, [.. output]);
    }

    /// <summary>104/10 海选积分：开始时刻 + 16 人积分（玩家按击杀实时变化）。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>发送完成的任务。</returns>
    private async Task SendSingleValhallaScoreBoardAsync(ClientSession session)
    {
        RoleInfo role = roles.Get(session);
        List<byte> body = [];
        ValhallaHelper.Int(body, (int)DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        ValhallaHelper.Int(body, AuditionSize);
        ValhallaHelper.Double(body, role.ActorId);
        ValhallaHelper.String(body, role.Name);
        ValhallaHelper.Int(body, SingleValhallaScore(role));
        foreach (SingleValhallaBots.Bot bot in SingleValhallaBots.Roster)
        {
            ValhallaHelper.Double(body, bot.Id);
            ValhallaHelper.String(body, bot.Name);
            ValhallaHelper.Int(body, bot.Score);
        }
        await SendAsync(session, SingleValhallaHelper.SystemId, 10, [.. body]);
    }

    /// <summary>104/20 当前排行：按积分降序把 16 人排出来。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>发送完成的任务。</returns>
    private async Task SendSingleValhallaRankBoardAsync(ClientSession session)
    {
        RoleInfo role = roles.Get(session);
        var order = SingleValhallaBots.Roster
            .Select(bot => (bot.Id, bot.Name, bot.Score))
            .Append((Id: role.ActorId, Name: role.Name, Score: SingleValhallaScore(role)))
            .OrderByDescending(entry => entry.Score)
            .ToArray();
        List<byte> body = [];
        ValhallaHelper.Int(body, order.Length);
        for (int index = 0; index < order.Length; index++)
        {
            ValhallaHelper.Int(body, settings.ServerId);
            ValhallaHelper.Double(body, order[index].Item1);
            ValhallaHelper.String(body, order[index].Item2);
            ValhallaHelper.Int(body, index + 1);
        }
        await SendAsync(session, SingleValhallaHelper.SystemId, 20, [.. body]);
    }

    /// <summary>104/31 海选进度：结束时刻 + 开启态。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>发送完成的任务。</returns>
    private async Task SendSingleValhallaAuditionProgressAsync(ClientSession session)
    {
        List<byte> body = [];
        ValhallaHelper.Double(body, DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 1800);
        ValhallaHelper.Int(body, 1);
        await SendAsync(session, SingleValhallaHelper.SystemId, 31, [.. body]);
    }

    /// <summary>104/8 进入赛场：清空本场击杀并把人送进集结地。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>发送完成的任务。</returns>
    private Task StartSingleValhallaArenaAsync(ClientSession session) =>
        StartSingleValhallaArenaAsync(session, transfer: true);

    /// <summary>
    /// 本服单人可实战：进赛场不再要求先点报名，未报名时按报名态补齐，
    /// 避免玩家在面板上绕一圈仍进不去（名单、奖励结算都按报名态运行）。
    /// </summary>
    /// <param name="session">当前会话。</param>
    /// <returns>补齐后的角色快照。</returns>
    private async Task<RoleInfo> EnsureSingleValhallaSignedUpAsync(ClientSession session)
    {
        RoleInfo role = roles.Get(session);
        if (ValhallaHelper.Count(role, SingleValhallaHelper.SignUpKey) != 0)
            return role;
        role = await CommitGameplayAsync(session, candidate =>
        {
            if (candidate.Game.Counters[SingleValhallaHelper.SignUpKey] == 0)
                candidate.Game.Counters[SingleValhallaHelper.SignUpKey] = SingleValhallaHelper.Registered;
        }, notify: false);
        UIMessage.SendLogger($"武神殿·个人：{role.Name} 未报名，进赛场前自动补报名。");
        return role;
    }

    /// <summary>
    /// 1/68 赛场集结入口：客户端只发通用切图，服务端放行后再补 104/14 开打状态。
    /// </summary>
    /// <param name="session">当前会话。</param><param name="instance">目标副本。</param><param name="scene">目标场景。</param>
    /// <returns>属于本模块并已处理为真。</returns>
    private async Task<bool> TryEnterSingleValhallaArenaAsync(ClientSession session, int instance, int scene)
    {
        if (!SingleValhallaBots.IsArena(instance))
            return false;
        RoleInfo role = await EnsureSingleValhallaSignedUpAsync(session);
        SceneInfo target = config.GetMap(instance, scene);
        if (role.InstanceId == target.InstanceId && role.MapId == target.SceneId)
            await EnterSceneAsync(session, role);
        else
            await TransferSceneAsync(session, target, revive: false);
        await StartSingleValhallaArenaAsync(session, transfer: false);
        return true;
    }

    /// <summary>清空本场战绩、必要时切图，然后回推 isInFight、击杀数与海选进度。</summary>
    /// <param name="session">当前会话。</param><param name="transfer">是否由本方法负责切图。</param>
    /// <returns>发送完成的任务。</returns>
    private async Task StartSingleValhallaArenaAsync(ClientSession session, bool transfer)
    {
        RoleInfo role = await EnsureSingleValhallaSignedUpAsync(session);
        role = await CommitGameplayAsync(session, candidate =>
        {
            candidate.Game.Counters[SingleValhallaBots.KillKey] = 0;
            candidate.Game.Counters[SingleValhallaBots.RoundWinKey] = 0;
        }, notify: false);
        if (transfer)
        {
            // 原服的「赛场集结」靠服务端把人送进 MartialGodBaseConfig.preFbId；
            // 只回 104/14 不会切图，客户端表现就是「点了没反应」。
            SceneInfo arena = config.GetMap(SingleValhallaBots.ArenaInstance, SingleValhallaBots.ArenaScene);
            if (role.InstanceId != arena.InstanceId || role.MapId != arena.SceneId)
                await TransferSceneAsync(session, arena, revive: false);
            else
                await EnterSceneAsync(session, role);
        }
        List<byte> state = [];
        ValhallaHelper.Int(state, 1);
        ValhallaHelper.Double(state, DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 300);
        await SendAsync(session, SingleValhallaHelper.SystemId, 14, [.. state]);
        await SendSingleValhallaKillInfoAsync(session, role);
        await SendSingleValhallaAuditionProgressAsync(session);
        UIMessage.SendLogger($"武神殿·个人：{role.Name} 进入集结地 26011/260005。");
    }

    /// <summary>104/22 我的击杀 / 阵亡数。</summary>
    /// <param name="session">当前会话。</param><param name="role">角色快照。</param>
    /// <returns>发送完成的任务。</returns>
    private async Task SendSingleValhallaKillInfoAsync(ClientSession session, RoleInfo role)
    {
        List<byte> body = [];
        ValhallaHelper.Int(body, ValhallaHelper.Count(role, SingleValhallaBots.KillKey));
        ValhallaHelper.Int(body, 0);
        await SendAsync(session, SingleValhallaHelper.SystemId, 22, [.. body]);
    }

    /// <summary>擂台里的陪练机器人死亡：累加击杀，3 杀即判本轮获胜并回推结果。</summary>
    /// <param name="session">当前会话。</param><param name="instanceId">副本号。</param>
    /// <param name="sceneId">场景号。</param><param name="monsterId">怪物模板号。</param>
    /// <returns>推送完成的任务。</returns>
    private async Task SingleValhallaBotDefeatedAsync(ClientSession session, int instanceId, int sceneId, int monsterId)
    {
        if (!SingleValhallaBots.IsArena(instanceId) || monsterId != SingleValhallaBots.BotMonster)
            return;
        RoleInfo role = roles.Get(session);
        int kills = ValhallaHelper.Count(role, SingleValhallaBots.KillKey) + 1;
        bool won = kills >= KillToWin;
        role = await CommitGameplayAsync(session, candidate =>
        {
            candidate.Game.Counters[SingleValhallaBots.KillKey] = kills;
            if (won) candidate.Game.Counters[SingleValhallaBots.RoundWinKey] = 1;
        }, notify: false);
        await SendSingleValhallaKillInfoAsync(session, role);
        if (!won)
            return;
        List<byte> result = [];
        ValhallaHelper.Int(result, 1);
        await SendAsync(session, SingleValhallaHelper.SystemId, 12, [.. result]);
        List<byte> state = [];
        ValhallaHelper.Int(state, 0);
        ValhallaHelper.Double(state, 0);
        await SendAsync(session, SingleValhallaHelper.SystemId, 14, [.. state]);
        await SendSingleValhallaAuditionProgressAsync(session);
        UIMessage.SendLogger($"武神殿·个人：{role.Name} 本场 {kills} 杀，判定本轮获胜。");
    }
}
