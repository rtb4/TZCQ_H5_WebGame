using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 个人武神殿（PackageID 104，客户端 SingleValhallaCC）的本服承载口径。
/// 原版是每周跨服个人赛：报名→海选→精英赛（96/128/64/32）→神威赛（16/8）→巅峰 4 人，
/// 每轮 4 人同场厮杀、可押注助威、按名次发奖。本服只有一区，跨服对手不存在，
/// 因此这里的口径是：报名常开、赛程停在「报名」阶段，各轮对阵表与排行回空列表，
/// 报名奖励与种子奖励按 MartialGodBaseConfig 的 applyReward / seedReward 真发，不伪造赛果。
/// 协议同样是客户端 GameByteArray 顺序读写（小端），写方法复用 ValhallaHelper。
/// </summary>
internal static class SingleValhallaHelper
{
    /// <summary>系统号（PackageID.SingleValhalla = 104，与开放系统表里的 441 不是一套编号）。</summary>
    public const int SystemId = 104;

    /// <summary>报名态：0 未报名，非 0 已报名（客户端 sendRegister 用 registerState&gt;0 判「已报名」）。</summary>
    public const int Registered = 1;

    /// <summary>任务态「已领取」，客户端 getTipsByState 会拦成「奖励已领取」。</summary>
    public const int TaskYetGet = 2;

    /// <summary>是否已报名个人武神殿。</summary>
    public const string SignUpKey = "single-valhalla:signup";

    /// <summary>报名奖励领取标记。</summary>
    public const string ApplyKey = "single-valhalla:apply";

    /// <summary>种子奖励领取标记。</summary>
    public const string SeedKey = "single-valhalla:seed";

    /// <summary>读配置里的报名等级门槛（applyCond.lv），缺省 0 表示不拦。</summary>
    /// <param name="config">固定配置。</param>
    /// <returns>等级门槛。</returns>
    public static int NeedLevel(GameConfig config)
    {
        JsonElement table = config.Table("MartialGodBaseConfig");
        return table.TryGetProperty("applyCond", out JsonElement cond) &&
            cond.TryGetProperty("lv", out JsonElement lv) && lv.TryGetInt32(out int need) ? need : 0;
    }

    /// <summary>把 {id,type,count} 的奖励配置转成 RewardInfo 列表。</summary>
    /// <param name="config">固定配置。</param>
    /// <param name="key">applyReward / seedReward。</param>
    /// <returns>奖励列表，缺失时为空。</returns>
    public static List<RewardInfo> Rewards(GameConfig config, string key)
    {
        List<RewardInfo> rewards = [];
        JsonElement table = config.Table("MartialGodBaseConfig");
        if (!table.TryGetProperty(key, out JsonElement list) || list.ValueKind != JsonValueKind.Array)
            return rewards;
        foreach (JsonElement entry in list.EnumerateArray())
        {
            if (!entry.TryGetProperty("id", out JsonElement id) || !id.TryGetInt32(out int itemId)) continue;
            int type = entry.TryGetProperty("type", out JsonElement kind) && kind.TryGetInt32(out int t) ? t : 1;
            int count = entry.TryGetProperty("count", out JsonElement num) && num.TryGetInt32(out int c) ? c : 1;
            rewards.Add(new RewardInfo(type, itemId, count));
        }
        return rewards;
    }

    /// <summary>读取请求正文里的第一个小端 int（各轮查询会把轮次带上来）。</summary>
    /// <param name="body">请求正文。</param><param name="fallback">缺省值。</param>
    /// <returns>轮次。</returns>
    public static int FirstInt(byte[] body, int fallback) =>
        body.Length >= 4 ? BinaryPrimitives.ReadInt32LittleEndian(body) : fallback;
}

/// <summary>个人武神殿（104）的协议入口。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>已推送过匹配信息的会话（客户端只在登录时推它，本服改为首次打开时补推一次）。</summary>
    private readonly ConcurrentDictionary<Guid, byte> singleValhallaInfoSent = new();

    /// <summary>注册 104 的入口。</summary>
    private void RegisterSingleValhallaHandlers()
    {
        RegisterEmpty(SingleValhallaHelper.SystemId, 1, SignUpSingleValhallaAsync);
        RegisterBinary(SingleValhallaHelper.SystemId, 2, SendSingleValhallaAuditionRosterAsync);
        RegisterBinary(SingleValhallaHelper.SystemId, 4, SendSingleValhallaFirstRoundRosterAsync);
        RegisterEmpty(SingleValhallaHelper.SystemId, 5, SendSingleValhallaSecondRoundAsync);
        RegisterEmpty(SingleValhallaHelper.SystemId, 6, SendSingleValhallaLastRoundAsync);
        RegisterBinary(SingleValhallaHelper.SystemId, 7, VoteSingleValhallaAsync);
        RegisterEmpty(SingleValhallaHelper.SystemId, 8, StartSingleValhallaArenaAsync);
        RegisterBinary(SingleValhallaHelper.SystemId, 9, WatchSingleValhallaAsync);
        RegisterEmpty(SingleValhallaHelper.SystemId, 10, SendSingleValhallaScoreBoardAsync);
        RegisterEmpty(SingleValhallaHelper.SystemId, 11, SendSingleValhallaAuditionEndAsync);
        RegisterBinary(SingleValhallaHelper.SystemId, 15, SendSingleValhallaFightingAsync);
        RegisterEmpty(SingleValhallaHelper.SystemId, 16, ClaimSingleValhallaApplyAsync);
        RegisterEmpty(SingleValhallaHelper.SystemId, 17, ClaimSingleValhallaSeedAsync);
        RegisterBinary(SingleValhallaHelper.SystemId, 19, SendSingleValhallaBetAsync);
        RegisterEmpty(SingleValhallaHelper.SystemId, 20, SendSingleValhallaRankBoardAsync);
        RegisterEmpty(SingleValhallaHelper.SystemId, 21, ClaimSingleValhallaRankDayAsync);
    }

    /// <summary>104/1：客户端既用它报名，也由服务端下发匹配信息；本服两者合一。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>提交与回推完成的任务。</returns>
    private async Task SignUpSingleValhallaAsync(ClientSession session)
    {
        RoleInfo role = roles.Get(session);
        int need = SingleValhallaHelper.NeedLevel(config);
        if (need > 0 && role.Level < need)
            throw new GameplayException($"武神殿·个人需要 {need} 级才能报名，当前 {role.Level} 级。");
        if (ValhallaHelper.Count(role, SingleValhallaHelper.SignUpKey) == 0)
        {
            role = await CommitGameplayAsync(session, candidate =>
                candidate.Game.Counters[SingleValhallaHelper.SignUpKey] = SingleValhallaHelper.Registered,
                notify: false);
            UIMessage.SendLogger($"武神殿·个人：{role.Name} 已报名个人武神殿。");
        }
        singleValhallaInfoSent[session.Id] = 1;
        await SendSingleValhallaInfoAsync(session);
        await SendSingleValhallaRankBoardAsync(session);
        await SendSingleValhallaAuditionRosterAsync(session, []);
    }

    /// <summary>推送一次匹配信息（每个会话只在首次进入时补推，避免重复刷新界面）。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>补推完成的任务。</returns>
    private async Task EnsureSingleValhallaInfoAsync(ClientSession session)
    {
        if (singleValhallaInfoSent.TryAdd(session.Id, 1))
            await SendSingleValhallaInfoAsync(session);
    }

    /// <summary>
    /// 104/1 匹配信息：ints(5)[赛段, 我的场次, 报名态, 报名奖励态, 种子奖励态]
    /// + ints(6)[剩余助威, 年, 月, 活动开启, 弹幕奖励态, 上届战区] + int 助威列表长度 + doubles。
    /// </summary>
    /// <param name="session">当前会话。</param>
    /// <returns>发送完成的任务。</returns>
    private Task SendSingleValhallaInfoAsync(ClientSession session)
    {
        RoleInfo role = roles.Get(session);
        bool signed = ValhallaHelper.Count(role, SingleValhallaHelper.SignUpKey) != 0;
        int applyState = ValhallaHelper.Count(role, SingleValhallaHelper.ApplyKey) != 0
            ? SingleValhallaHelper.TaskYetGet : 0;
        int seedState = ValhallaHelper.Count(role, SingleValhallaHelper.SeedKey) != 0
            ? SingleValhallaHelper.TaskYetGet : 0;
        DateTime now = DateTime.Now;
        List<byte> body = [];
        ValhallaHelper.Int(body, SingleValhallaBots.StageAudition); // 赛段：海选（有机器人对手，可直接开打）
        ValhallaHelper.Int(body, 1);                       // 我的场次
        ValhallaHelper.Int(body, signed ? 1 : 0);          // 报名态
        ValhallaHelper.Int(body, applyState);
        ValhallaHelper.Int(body, seedState);
        ValhallaHelper.Int(body, 0);                       // 剩余助威次数
        ValhallaHelper.Int(body, now.Year);
        ValhallaHelper.Int(body, now.Month);
        ValhallaHelper.Int(body, 1);                       // 活动开启
        ValhallaHelper.Int(body, 0);
        ValhallaHelper.Int(body, 1);
        ValhallaHelper.Int(body, 0);                       // 助威列表为空
        return SendAsync(session, SingleValhallaHelper.SystemId, 1, [.. body]);
    }

    /// <summary>104/5 精英赛第二轮：0 条。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>发送完成的任务。</returns>
    private async Task SendSingleValhallaSecondRoundAsync(ClientSession session)
    {
        await EnsureSingleValhallaInfoAsync(session);
        List<byte> body = [];
        ValhallaHelper.Int(body, 0);
        await SendAsync(session, SingleValhallaHelper.SystemId, 5, [.. body]);
    }

    /// <summary>104/6 决赛轮：0 条。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>发送完成的任务。</returns>
    private async Task SendSingleValhallaLastRoundAsync(ClientSession session)
    {
        await EnsureSingleValhallaInfoAsync(session);
        List<byte> body = [];
        ValhallaHelper.Int(body, 0);
        await SendAsync(session, SingleValhallaHelper.SystemId, 6, [.. body]);
    }

    /// <summary>104/7 助威投票：本服没有跨服对手，直接提示不消耗道具。</summary>
    /// <param name="session">当前会话。</param><param name="body">请求正文（被助威角色）。</param>
    /// <returns>完成的任务。</returns>
    private Task VoteSingleValhallaAsync(ClientSession session, byte[] body)
    {
        UIMessage.SendLogger("武神殿·个人：本服无跨服对手，助威投票不可用。");
        return Task.CompletedTask;
    }

    /// <summary>104/9 观战：无对阵可看，忽略。</summary>
    /// <param name="session">当前会话。</param><param name="body">请求正文。</param>
    /// <returns>完成的任务。</returns>
    private Task WatchSingleValhallaAsync(ClientSession session, byte[] body) => Task.CompletedTask;

    /// <summary>104/11 海选结算：0 条。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>发送完成的任务。</returns>
    private async Task SendSingleValhallaAuditionEndAsync(ClientSession session)
    {
        List<byte> body = [];
        ValhallaHelper.Int(body, 0);
        await SendAsync(session, SingleValhallaHelper.SystemId, 11, [.. body]);
    }

    /// <summary>104/15 对战信息：回 [组号, 场次, 0 场]。</summary>
    /// <param name="session">当前会话。</param><param name="body">请求正文（组号、场次）。</param>
    /// <returns>发送完成的任务。</returns>
    private async Task SendSingleValhallaFightingAsync(ClientSession session, byte[] body)
    {
        int group = SingleValhallaHelper.FirstInt(body, 1);
        int round = body.Length >= 8 ? BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4)) : 1;
        List<byte> output = [];
        ValhallaHelper.Int(output, group);
        ValhallaHelper.Int(output, round);
        ValhallaHelper.Int(output, 0);
        await SendAsync(session, SingleValhallaHelper.SystemId, 15, [.. output]);
    }

    /// <summary>104/16 领取报名奖励：按 MartialGodBaseConfig.applyReward 真发。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>提交与回推完成的任务。</returns>
    private async Task ClaimSingleValhallaApplyAsync(ClientSession session)
    {
        RoleInfo role = roles.Get(session);
        if (ValhallaHelper.Count(role, SingleValhallaHelper.SignUpKey) == 0)
            throw new GameplayException("请先报名个人武神殿，再来领取报名奖励。");
        if (ValhallaHelper.Count(role, SingleValhallaHelper.ApplyKey) != 0)
            throw new GameplayException("报名奖励已经领取过了。");
        role = await CommitGameplayAsync(session, candidate =>
        {
            candidate.Game.Counters[SingleValhallaHelper.ApplyKey] = 1;
            RewardHelper.Apply(candidate, config, SingleValhallaHelper.Rewards(config, "applyReward"));
        }, notify: true);
        UIMessage.SendLogger($"武神殿·个人：{role.Name} 领取报名奖励。");
        await SendSingleValhallaInfoAsync(session);
    }

    /// <summary>104/17 领取种子奖励：按 MartialGodBaseConfig.seedReward 真发。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>提交与回推完成的任务。</returns>
    private async Task ClaimSingleValhallaSeedAsync(ClientSession session)
    {
        RoleInfo role = roles.Get(session);
        if (ValhallaHelper.Count(role, SingleValhallaHelper.SignUpKey) == 0)
            throw new GameplayException("请先报名个人武神殿，再来领取种子奖励。");
        if (ValhallaHelper.Count(role, SingleValhallaHelper.SeedKey) != 0)
            throw new GameplayException("种子奖励已经领取过了。");
        role = await CommitGameplayAsync(session, candidate =>
        {
            candidate.Game.Counters[SingleValhallaHelper.SeedKey] = 1;
            RewardHelper.Apply(candidate, config, SingleValhallaHelper.Rewards(config, "seedReward"));
        }, notify: true);
        UIMessage.SendLogger($"武神殿·个人：{role.Name} 领取种子奖励。");
        await SendSingleValhallaInfoAsync(session);
    }

    /// <summary>104/19 押注信息：0 条。</summary>
    /// <param name="session">当前会话。</param><param name="body">请求正文。</param>
    /// <returns>发送完成的任务。</returns>
    private async Task SendSingleValhallaBetAsync(ClientSession session, byte[] body)
    {
        List<byte> output = [];
        ValhallaHelper.Int(output, 0);
        await SendAsync(session, SingleValhallaHelper.SystemId, 19, [.. output]);
    }

    /// <summary>104/21 排行日奖励：没有名次可领，回 0。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>发送完成的任务。</returns>
    private async Task ClaimSingleValhallaRankDayAsync(ClientSession session)
    {
        List<byte> body = [];
        ValhallaHelper.Int(body, 0);
        await SendAsync(session, SingleValhallaHelper.SystemId, 21, [.. body]);
    }
}
