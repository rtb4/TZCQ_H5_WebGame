using System.Buffers.Binary;
using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 神剑塔（客户端 SwordTowerCC，系统号 51 = PackageID.SwordTower）以及每日限时活动列表
/// （系统号 125 = PackageID.DailyLimitActivity）里神剑塔活动（DailyLimitActivityConfig[33]）的开启状态。
/// </summary>
/// <remarks>
/// 实机问题：点神剑塔的「前往挑战」弹“活动未开启”。链路是 MapJumpTipWin.onGo →
/// SwordTowerCC.checkEnter(fbId) 首句 if(!this.isOpen) 就 TipsCenter(Lang.SwordTower2 = “活动未开启”)；
/// isOpen 只由服务端 51/2 赋值，本服从未发过 51 号任何消息，于是恒为 undefined、按钮永远不通。
/// 另外 NPC 92371（神剑塔）带 limitActIds:[33]，点 NPC 的那条路还要 DailyLimitActivityCC.getState(33)
/// 等于“进行中”，而 125/1 同样从未下发，表现是“活动尚未开启”。
/// 客户端 51 号没有 up 包，只有三个下行：1 = [层副本号, 积分, 是否已拔剑]、2 = [是否开启]、
/// 3 = [当前积分]（只用来飘“获得积分：N”）。升层判定在客户端：
/// score 与 SwordTowerFbConfig[目标层].score 比对，所以服务端只要如实累计积分并回推即可。
/// </remarks>
public sealed partial class NetworkEngine
{
    /// <summary>神剑塔系统号（PackageID.SwordTower）。</summary>
    private const byte SwordTowerSystemId = 51;

    /// <summary>每日限时活动系统号（PackageID.DailyLimitActivity）。</summary>
    private const byte DailyLimitActivitySystemId = 125;

    /// <summary>DailyLimitActivityConfig 里神剑塔的活动编号。</summary>
    private const int SwordTowerActivityId = 33;

    /// <summary>DailyLimitActivityConfig 里荡妖除魔/跨服推塔的活动编号（客户端 DailyLimitActivityId.CrossTower）。</summary>
    private const int CrossTowerActivityId = 40;

    /// <summary>DailyLimitActivityConfig 里西游界-天庭的活动编号（XiYouRealmConfig.limitActId）。</summary>
    private const int WestJourneyActivityId = 37;

    /// <summary>登记神剑塔与每日限时活动的处理器。</summary>
    private void RegisterSwordTowerHandlers()
    {
        // 51/1 是状态推送，客户端在 regNetMsg(1) 里给 layer/score/hasSword 赋值，登录必须主动发一包。
        RegisterBinary(SwordTowerSystemId, 1, SendSwordTowerInfoAsync);
        // 125/3 是客户端点“下一个活动”时上报的活动编号（sendNextActOpenTime），本服没有排期表，
        // 只做空操作接收，避免刷“尚未实现”。状态已由 125/1 全部按“进行中”下发。
        RegisterBinary(DailyLimitActivitySystemId, 3, (session, body) => Task.CompletedTask);
    }

    /// <summary>下发神剑塔当前层、积分与拔剑事实（51/1）。</summary>
    /// <param name="session">当前会话。</param><param name="body">客户端正文，未使用。</param>
    /// <returns>51/1 发送完成的任务。</returns>
    private Task SendSwordTowerInfoAsync(ClientSession session, byte[] body)
    {
        (int layer, int score, int sword) = SwordTowerHelper.State(roles.Peek(session), config);
        return SendAsync(session, SwordTowerSystemId, 1, SwordTowerHelper.Ints([layer, score, sword]));
    }

    /// <summary>登录时下发神剑塔开启态、层数与积分，并顺带把每日限时活动列表里的神剑塔标成进行中。</summary>
    /// <param name="session">当前会话。</param><param name="role">角色快照。</param>
    /// <returns>两包发送完成的任务。</returns>
    private async Task SendSwordTowerStateAsync(ClientSession session, RoleInfo role)
    {
        // 先折算历史遗留的 120003 积分道具（之前当掉落入包，格子被塞满），再按最终积分下发。
        await AbsorbStraySwordTowerScoreAsync(session);
        (int layer, int score, int sword) = SwordTowerHelper.State(roles.Peek(session), config);
        await SendAsync(session, SwordTowerSystemId, 1, SwordTowerHelper.Ints([layer, score, sword]));
        // 51/2 = 活动是否开启。官服是每日 19:25-19:55（SwordTowerBaseConfig.timeStr）的限时活动，
        // 本服没有定时开关活动的调度器，按“始终开启”下发，否则非活动时段整条挑战入口都被客户端拦住。
        await SendAsync(session, SwordTowerSystemId, 2, SwordTowerHelper.Ints([1]));
        await SendDailyLimitActivityStateAsync(session);
        // 掉线重登时人还在塔里，采集物不会因为重进地图而重发，必须按当前层补齐一次。
        // 但要延后：CollectionCC.initLogin 会先 clean 一次采集表，登录包里立刻发会被清掉。
        ScheduleSwordTowerCollection(session);
    }

    /// <summary>
    /// 把背包/乾坤袋里已经存在的 120003「神剑塔积分」折算成塔内积分并移除。
    /// 之前它作为普通掉落进包，实机表现为积分不涨、格子被占；数量等值折算不回收价值。
    /// </summary>
    /// <param name="session">当前连接。</param>
    /// <returns>折算提交完成的任务。</returns>
    private async Task AbsorbStraySwordTowerScoreAsync(ClientSession session)
    {
        RoleInfo current = roles.Peek(session);
        if (!current.Game.Items.Any(item => item.ItemId == SwordTowerHelper.ScoreItemId && item.EquipSlot < 0))
            return;
        int absorbed = 0;
        await CommitGameplayAsync(session, role =>
        {
            // 同一事务内扣格加积分，避免半途失败留下“扣了物没给分”的候选。
            foreach (ItemInfo item in role.Game.Items
                         .Where(value => value.ItemId == SwordTowerHelper.ScoreItemId && value.EquipSlot < 0)
                         .ToArray())
            {
                int count = Math.Max(0, item.Count);
                if (count == 0)
                    continue;
                BagHelper.Remove(role, item.Uid, count);
                absorbed += count;
            }
            SwordTowerHelper.AddScore(role, absorbed);
        });
        if (absorbed > 0)
            UIMessage.SendLogger($"神剑塔：角色{current.ActorId} 背包积分道具 {absorbed} 折算为塔内积分。");
    }

    /// <summary>
    /// 下发每日限时活动列表（125/1）：正文为 数量 + 逐条 (活动号, 状态, 结束时刻)。
    /// 状态 1 = 进行中、2 = 等待、3 = 已结束。这里登记神剑塔(33)与荡妖除魔(40)两条：
    /// 荡妖除魔面板的 CrossTowerCC.isOpen 只认 DailyLimitActivityId.CrossTower=40 处于进行中，
    /// 少这一条整块跨服推塔/荡妖除魔入口都被客户端判成未开启，点报名没有任何下行请求。
    /// </summary>
    /// <param name="session">当前会话。</param><returns>125/1 发送完成的任务。</returns>
    private Task SendDailyLimitActivityStateAsync(ClientSession session)
    {
        int window = SwordTowerHelper.WindowSeconds(config);
        int endTime = checked((int)DateTimeOffset.UtcNow.ToUnixTimeSeconds() + window);
        // 37 = 西游界-天庭：WestJourneyPanel 的“前往”先看 WestJourneyCC.westJourneyIsNotOpen()，
        // 它读 XiYouRealmConfig.limitActId=37 的活动状态；不报这条就恒弹“未达到开启时间”。
        List<int> values =
        [
            SwordTowerActivityId, 1, endTime,
            CrossTowerActivityId, 1, endTime,
            WestJourneyActivityId, 1, endTime
        ];
        // 43/44 = 岁典夺宝（重返地球）：ActivityType36CC.getActFbOpen() 只认这两条里
        // 任一 state 等于“进行中”，缺了它「进入秘境」按钮恒弹“活动未开启”，
        // 而面板的「通道持续时间」是按 ReliveSysFbBase.openTime 自己算的，于是两边打架。
        // 通道外报 2（等待），时间戳给下一段开启时刻，免得 16:30 之后还能进场。
        (bool open, int epoch) = ReliveTreasureHelper.Channel(config, DateTimeOffset.UtcNow);
        int state = open ? 1 : 2;
        session.ReliveChannelOpenSent = open ? 1 : 0;
        values.AddRange([ReliveTreasureActivityId, state, epoch,
            ReliveTreasureBackupActivityId, state, epoch]);
        values.Insert(0, values.Count / 3);
        return SendAsync(session, DailyLimitActivitySystemId, 1, SwordTowerHelper.Ints([.. values]));
    }

    /// <summary>
    /// 塔内击杀后刷新神剑塔状态并推送积分飘字。
    /// 客户端 SwordTowerCC 的 score 只在 51/1 里赋值（51/3 仅用来飘“获得积分：N”），
    /// 所以只发 51/3 面板积分永远不变、下一层判定也用旧值，必须两条一起发。
    /// </summary>
    /// <param name="session">当前会话。</param><param name="score">累加后的积分。</param>
    /// <returns>两包发送完成的任务。</returns>
    private async Task SendSwordTowerScoreAsync(ClientSession session, int score)
    {
        (int layer, int current, int sword) = SwordTowerHelper.State(roles.Peek(session), config);
        await SendAsync(session, SwordTowerSystemId, 1,
            SwordTowerHelper.Ints([layer, Math.Max(current, score), sword]));
        await SendAsync(session, SwordTowerSystemId, 3, SwordTowerHelper.Ints([score]));
        UIMessage.SendLogger($"神剑塔：{layer}层击杀积分 → {Math.Max(current, score)}（拔剑 {sword}）。");
    }

    /// <summary>进入某一层后登记层号并回推 51/1，让面板层数与积分显示跟着换层走。</summary>
    /// <param name="session">当前会话。</param><param name="instanceId">刚进入的塔层副本号。</param>
    /// <returns>51/1 与采集物下发完成的任务。</returns>
    private async Task EnterSwordTowerLayerAsync(ClientSession session, int instanceId)
    {
        RoleInfo role = roles.Update(session, candidate => SwordTowerHelper.EnterLayer(candidate, config, instanceId));
        (int layer, int score, int sword) = SwordTowerHelper.State(role, config);
        await SendAsync(session, SwordTowerSystemId, 1, SwordTowerHelper.Ints([layer, score, sword]));
        ScheduleSwordTowerCollection(session);
    }

    /// <summary>登记一次延后的采集物下发，由角色时钟在约1.5秒后执行，避开客户端登录清理。</summary>
    /// <param name="session">当前会话。</param>
    private static void ScheduleSwordTowerCollection(ClientSession session) =>
        session.SwordTowerCollectionPushAt = Environment.TickCount64 + 1500;

    /// <summary>角色时钟回调：到点后按当前所在层补发采集物（十层放剑，其余层清空）。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>1/83 与 1/81 发送完成的任务。</returns>
    private async Task AdvanceSwordTowerCollectionAsync(ClientSession session)
    {
        long due = session.SwordTowerCollectionPushAt;
        if (due == 0 || Environment.TickCount64 < due)
            return;
        session.SwordTowerCollectionPushAt = 0;
        RoleInfo role = roles.Peek(session);
        if (role.InstanceId == 0)
            return;
        await SendSwordTowerCollectionAsync(session, role.InstanceId);
    }

    /// <summary>
    /// 按当前层下发采集物（CollectionCC，系统号 1）：神剑塔第十层放一把火龙神剑，其余层清空。
    /// 客户端的 collectionMap 只在登录时 clean，换层不会自己清，所以每次先按固定 uid 删一次再发，
    /// 否则跨层会残留上一层的剑（十层共用同一张 map10286，坐标相同会直接叠出来）。
    /// </summary>
    /// <param name="session">当前会话。</param><param name="instanceId">当前所在副本号。</param>
    /// <returns>1/83 与 1/81 发送完成的任务。</returns>
    private async Task SendSwordTowerCollectionAsync(ClientSession session, int instanceId)
    {
        await SendAsync(session, SwordTowerHelper.CollectionSystemId, 83,
            SwordTowerHelper.Ints([SwordTowerHelper.SwordUid]));
        if (instanceId != SwordTowerHelper.SwordLayer(config) ||
            config.SwordTowerSwordSlot is not (int x, int y) || config.SwordTowerSwordMonsterId == 0)
            return;
        await SendAsync(session, SwordTowerHelper.CollectionSystemId, 81,
            SwordTowerHelper.Ints([1, SwordTowerHelper.SwordUid, config.SwordTowerSwordMonsterId, x, y]));
        UIMessage.SendLogger($"神剑塔：下发第九/十层采集物 {config.SwordTowerSwordMonsterId}@{x},{y}" +
            $"（角色{roles.Peek(session).ActorId}，副本{instanceId}）。");
    }
}

/// <summary>神剑塔的层号、积分与拔剑事实读取，以及按层杀怪积分累计。</summary>
internal static class SwordTowerHelper
{
    private const string DayKey = "swordtower:day";
    private const string LayerKey = "swordtower:layer";
    private const string ScoreKey = "swordtower:score";
    private const string SwordKey = "swordtower:sword";

    /// <summary>PackageID.Guanqia：采集物 CollectionCC 与副本 UserFb 共用系统号 1。</summary>
    internal const byte CollectionSystemId = 1;

    /// <summary>第十层火龙神剑的采集物编号；全服只有一把，固定在十层复用同一个 uid。</summary>
    internal const int SwordUid = 3801001;

    /// <summary>拔剑读条秒数；客户端只会把曲柄拖到 endTime，不会因为耗时长跳过校验。</summary>
    internal const int SwordCollectSeconds = 3;

    /// <summary>神剑塔积分道具编号（ItemConfig[120003]「神剑塔积分」）。</summary>
    /// <remarks>怪物 award 里的这一项就是积分本体，落地成道具会让积分不涨、背包被占。</remarks>
    internal const int ScoreItemId = 120003;

    /// <summary>掉线兜底：拔剑奖励写死的模板（SwordTowerBaseConfig.bestReward 的实测值）。</summary>
    private const int DefaultSwordRewardId = 381302;

    /// <summary>神剑塔最高一层的副本号（SwordTowerBaseConfig.fbList 最后一层，38010）。</summary>
    /// <param name="config">固定客户端配置。</param><returns>最高层副本号；无配置时为 0。</returns>
    internal static int SwordLayer(GameConfig config)
    {
        int[] layers = Layers(config);
        return layers.Length == 0 ? 0 : layers[^1];
    }

    /// <summary>神剑塔全部层副本号（SwordTowerBaseConfig.fbList，38001~38010）。</summary>
    /// <param name="config">固定客户端配置。</param><returns>层副本号数组。</returns>
    internal static int[] Layers(GameConfig config)
    {
        if (!config.Table("SwordTowerBaseConfig").TryGetProperty("fbList", out JsonElement list) ||
            list.ValueKind != JsonValueKind.Array)
            return [];
        List<int> ids = [];
        foreach (JsonElement value in list.EnumerateArray())
            if (value.TryInt32(out int id) && id > 0)
                ids.Add(id);
        return [.. ids];
    }

    /// <summary>是否属于神剑塔的任一层。</summary>
    /// <param name="config">固定客户端配置。</param><param name="instanceId">副本编号。</param>
    /// <returns>是该塔层时为真。</returns>
    internal static bool IsMap(GameConfig config, int instanceId) => Layers(config).Contains(instanceId);

    /// <summary>单次活动时长（SwordTowerBaseConfig.time，单位秒），用于 125/1 的结束时刻。</summary>
    /// <param name="config">固定客户端配置。</param><returns>持续秒数，缺配置时按 1800。</returns>
    internal static int WindowSeconds(GameConfig config) =>
        Math.Max(60, Number(config.Table("SwordTowerBaseConfig"), "time", 1800));

    /// <summary>
    /// 当前层号、积分与是否已拔剑；跨天自动按零处理。
    /// 这里的层号是 fbList 的 1-based 序号，不是副本号：客户端 updateView 直接把它拼成“当前层数：N层”，
    /// 并用 fbList[N] 取下一层（1层=38001，所以1层时下一层正好是 fbList[1]=38002），
    /// 发副本号会显示成“38001层”，而且 N≥10 会立刻误判成“前往拔剑”。
    /// </summary>
    /// <param name="role">角色快照。</param><param name="config">固定客户端配置。</param>
    /// <returns>层号（1~10）、积分、拔剑标记（1/0）。</returns>
    internal static (int Layer, int Score, int Sword) State(RoleInfo role, GameConfig config)
    {
        int today = Today();
        if (role.Game.Counters.GetValueOrDefault(DayKey) != today)
            return (1, 0, 0);
        int layer = LayerNumber(config, role.Game.Counters.GetValueOrDefault(LayerKey));
        return (layer, Math.Max(0, role.Game.Counters.GetValueOrDefault(ScoreKey)),
            role.Game.Counters.GetValueOrDefault(SwordKey) > 0 ? 1 : 0);
    }

    /// <summary>副本号换算成客户端使用的1-based层号；不在 fbList 里时按第一层处理。</summary>
    /// <param name="config">固定客户端配置。</param><param name="instanceId">层副本号。</param>
    /// <returns>1~10 的层号。</returns>
    internal static int LayerNumber(GameConfig config, int instanceId)
    {
        int index = Array.IndexOf(Layers(config), instanceId);
        return index < 0 ? 1 : index + 1;
    }

    /// <summary>当天是否已经拔过剑（拔剑即视为通关，客户端据此禁止二次拔剑）。</summary>
    /// <param name="role">角色事实。</param><returns>今天已拔剑时为真。</returns>
    internal static bool HasSword(RoleInfo role) =>
        role.Game.Counters.GetValueOrDefault(DayKey) == Today() &&
        role.Game.Counters.GetValueOrDefault(SwordKey) > 0;

    /// <summary>登记拔剑成功；跨天前的旧积分保留，只置拔剑标记。</summary>
    /// <param name="role">事务内的角色候选。</param>
    internal static void MarkSword(RoleInfo role)
    {
        ResetDay(role);
        role.Game.Counters[SwordKey] = 1;
    }

    /// <summary>
    /// 拔剑奖励：读 SwordTowerBaseConfig.bestReward（{id:381302,type:1,count:1} = 火龙神剑），
    /// 配置缺失时回落到写死的同一件道具，避免拔完剑什么都不给。
    /// </summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>可直接交给 RewardHelper 的奖励列表。</returns>
    internal static RewardInfo[] SwordRewards(GameConfig config)
    {
        if (!config.Table("SwordTowerBaseConfig").TryGetProperty("bestReward", out JsonElement award) ||
            award.ValueKind != JsonValueKind.Array)
            return [new RewardInfo(1, DefaultSwordRewardId, 1)];
        List<RewardInfo> rewards = [];
        foreach (JsonElement item in award.EnumerateArray())
        {
            if (!item.TryGetProperty("type", out JsonElement type) || !type.TryInt32(out int kind) ||
                !item.TryGetProperty("id", out JsonElement id) || !id.TryInt32(out int itemId) ||
                !item.TryGetProperty("count", out JsonElement count) || !count.TryInt32(out int amount) ||
                itemId <= 0 || amount <= 0)
                continue;
            rewards.Add(new RewardInfo(kind, itemId, amount));
        }
        return rewards.Count > 0 ? [.. rewards] : [new RewardInfo(1, DefaultSwordRewardId, 1)];
    }

    /// <summary>读取裸小端正文里的第一个整数；正文为空时返回0。</summary>
    /// <param name="body">客户端正文。</param><returns>第一个 int32。</returns>
    internal static int FirstInt(byte[] body) =>
        body.Length >= 4 ? BinaryPrimitives.ReadInt32LittleEndian(body) : 0;

    /// <summary>进入某一层时登记层号，并把跨天的旧积分清掉。</summary>
    /// <param name="role">事务内的角色候选。</param><param name="config">固定客户端配置。</param>
    /// <param name="instanceId">刚进入的层副本号。</param>
    internal static void EnterLayer(RoleInfo role, GameConfig config, int instanceId)
    {
        if (!IsMap(config, instanceId))
            return;
        ResetDay(role);
        role.Game.Counters[LayerKey] = instanceId;
    }

    /// <summary>
    /// 塔内击杀一只怪：把 MonstersConfig.award 里的 120003「神剑塔积分」数量计入积分。
    /// 原服这一项就是积分本体（层1 8、层2 50 … 层9 25000，正好卡住 40/200/…/50000 的门槛），
    /// 之前当普通掉落落地，结果积分不涨、背包被积分道具塞满；怪物没配这项时回落到 killScore。
    /// 不在塔内时返回 null，调用方据此决定是否回推积分。
    /// </summary>
    /// <param name="role">事务内的角色候选。</param><param name="config">固定客户端配置。</param>
    /// <param name="instanceId">怪物所在副本号。</param><param name="monsterId">怪物模板号。</param>
    /// <returns>累加后的积分；不在塔内为 null。</returns>
    internal static int? ApplyKill(RoleInfo role, GameConfig config, int instanceId, int monsterId)
    {
        if (!IsMap(config, instanceId))
            return null;
        ResetDay(role);
        role.Game.Counters[LayerKey] = instanceId;
        int gained = AwardScore(config, monsterId);
        if (gained == 0 &&
            config.TryEntry("SwordTowerFbConfig", instanceId, out JsonElement layer) &&
            layer.ValueKind == JsonValueKind.Object)
            gained = Math.Max(0, Number(layer, "killScore", 0));
        if (gained == 0)
            return null;
        int score = role.Game.Counters.GetValueOrDefault(ScoreKey) + gained;
        role.Game.Counters[ScoreKey] = score;
        return score;
    }

    /// <summary>把一批积分加进当天累计（折算历史遗留积分道具时复用同一键与跨天清零规则）。</summary>
    /// <param name="role">事务内的角色候选。</param><param name="amount">要加的积分。</param>
    internal static void AddScore(RoleInfo role, int amount)
    {
        if (amount <= 0)
            return;
        ResetDay(role);
        role.Game.Counters[ScoreKey] = role.Game.Counters.GetValueOrDefault(ScoreKey) + amount;
    }

    /// <summary>读取怪物 award 里 120003 的数量合计，即这次击杀应得的塔内积分。</summary>
    /// <param name="config">固定客户端配置。</param><param name="monsterId">怪物模板号。</param>
    /// <returns>积分数量；未配置时为 0。</returns>
    internal static int AwardScore(GameConfig config, int monsterId)
    {
        if (monsterId <= 0 || !config.TryEntry("MonstersConfig", monsterId, out JsonElement monster) ||
            !monster.TryGetProperty("award", out JsonElement awards) || awards.ValueKind != JsonValueKind.Array)
            return 0;
        long total = 0;
        foreach (JsonElement award in awards.EnumerateArray())
        {
            if (award.ValueKind != JsonValueKind.Object ||
                !award.TryGetProperty("type", out JsonElement type) || !type.TryInt32(out int kind) || kind != 1 ||
                !award.TryGetProperty("id", out JsonElement id) || !id.TryInt32(out int itemId) ||
                itemId != ScoreItemId ||
                !award.TryGetProperty("count", out JsonElement count) || !count.TryInt32(out int amount))
                continue;
            total += Math.Max(0, amount);
        }
        return total > int.MaxValue ? int.MaxValue : (int)total;
    }

    /// <summary>第一层副本号（客户端 SwordTowerBaseConfig.fbList[0]）。</summary>
    /// <param name="config">固定客户端配置。</param><returns>层副本号；无配置时为 0。</returns>
    internal static int DefaultLayer(GameConfig config)
    {
        int[] layers = Layers(config);
        return layers.Length == 0 ? 0 : layers[0];
    }

    /// <summary>把整数序列编成裸小端正文，与客户端 readInts 同构。</summary>
    /// <param name="values">整数序列。</param><returns>正文。</returns>
    internal static byte[] Ints(int[] values)
    {
        byte[] body = new byte[values.Length * 4];
        for (int index = 0; index < values.Length; index++)
            BinaryPrimitives.TryWriteInt32LittleEndian(body.AsSpan(index * 4), values[index]);
        return body;
    }

    /// <summary>按 UTC+8 的日键清零层号、积分与拔剑事实，保证活动每天重新开始。</summary>
    /// <param name="role">事务内的角色候选。</param>
    private static void ResetDay(RoleInfo role)
    {
        int today = Today();
        if (role.Game.Counters.GetValueOrDefault(DayKey) == today)
            return;
        role.Game.Counters[DayKey] = today;
        role.Game.Counters[ScoreKey] = 0;
        role.Game.Counters[SwordKey] = 0;
        role.Game.Counters.Remove(LayerKey);
    }

    /// <summary>UTC+8 当天日期键（yyyyMMdd）。</summary>
    /// <returns>日键。</returns>
    private static int Today() => int.Parse(
        DateTime.UtcNow.AddHours(8).ToString("yyyyMMdd", CultureInfo.InvariantCulture),
        CultureInfo.InvariantCulture);

    /// <summary>读取可选配置整数；缺失字段返回给出的默认值。</summary>
    /// <param name="value">配置对象。</param><param name="name">字段名。</param><param name="fallback">默认值。</param>
    /// <returns>整数。</returns>
    private static int Number(JsonElement value, string name, int fallback) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out JsonElement property) &&
        property.TryInt32(out int result) ? result : fallback;
}
