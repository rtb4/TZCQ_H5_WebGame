using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Threading.Channels;

namespace WebGame.Server;

/// <summary>保存真人连接或离线机器人的准确身份及顺序执行状态。</summary>
internal sealed class ClientSession
{
    public Guid Id { get; } = Guid.NewGuid();
    public WebSocket? Socket { get; }
    /// <summary>无WebSocket的离线机器人；仅跳过个人发包，仍参与正常场景广播。</summary>
    public bool IsOfflineRobot { get; }
    /// <summary>离线池会话代数，与准确会话引用共同隔离迟到的旧机器人。</summary>
    public long Generation { get; set; }
    /// <summary>保证网络退出、机器人终止及真人接管只执行一次清理。</summary>
    public SemaphoreSlim EndGate { get; } = new(1, 1);
    public CancellationTokenSource InputStop { get; } = new();
    /// <summary>战斗与业务响应按入队顺序写入WebSocket，避免调用方持玩法锁等待慢接收端。</summary>
    public Channel<byte[]> OutboundPackets { get; } = Channel.CreateBounded<byte[]>(
        new BoundedChannelOptions(512)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false
        });
    /// <summary>单独消费出站队列的网络发送任务。</summary>
    public Task OutboundTask { get; set; } = Task.CompletedTask;
    /// <summary>按序缓冲已校验业务请求；满载时收包端背压，不静默丢弃技能或战斗请求。</summary>
    public Channel<GamePacket> InboundPackets { get; } = Channel.CreateBounded<GamePacket>(
        new BoundedChannelOptions(256)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = true
        });
    /// <summary>单消费者按客户端序号顺序处理认证与业务包。</summary>
    public Task InboundTask { get; set; } = Task.CompletedTask;
    public TaskCompletionSource Completed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public HashSet<int> UnknownMessages { get; } = [];
    public int AccountId { get; set; }
    public string Account { get; set; } = "";
    public long ActorId { get; set; }
    public uint Key { get; set; }
    public uint? LastSequence { get; set; }
    public bool Ready { get; set; }
    public bool Superseded { get; set; }
    /// <summary>已入图的副本、地图和个人归属组合，离场使用原归属撤销成员；公开地图归属为零。</summary>
    public (int InstanceId, int MapId, long OwnerActorId) SceneKey { get; set; }
    public long LastMoveAt { get; set; }
    /// <summary>封神圣界通关后等待客户端结算窗口的截止时间；仅本连接有效。</summary>
    public long SacredAutoExitAt { get; set; }
    /// <summary>九重天劫成功或失败结算后等待客户端结算窗口的兜底退出截止时间；仅本连接有效。</summary>
    public long MainlandTrialAutoExitAt { get; set; }
    public long LoginAt { get; set; }
    public string? PendingTicket { get; set; }
    public MovementState? Movement { get; set; }
    /// <summary>连续合法移动的起始毫秒；短段衔接允许一个实例时钟的网络间隔。</summary>
    public long ContinuousMoveStartedAt { get; set; }
    /// <summary>最近一段合法移动的预计终止毫秒，不以在线时长替代连续移动。</summary>
    public long ContinuousMoveEndsAt { get; set; }
    public PeriodicTimer? RoleTimer { get; set; }
    public Task RoleTimerTask { get; set; } = Task.CompletedTask;
    public long RoleTimerTicks { get; set; }
    /// <summary>本次准确连接创建的技能执行实例，由账号门保护；不随角色快照共享或写入JSON。</summary>
    public List<SkillCastRuntime> SkillExecutions { get; } = [];
    /// <summary>最近向本连接同步使用次数的UTC+8业务日，仅用于跨日刷新客户端缓存。</summary>
    public int ItemUseCountDaySent { get; set; }
    /// <summary>本连接最近同步的上海个人开服日，跨日由自身玩家时钟刷新客户端日历与活动列表。</summary>
    public int ServerOpenDaySent { get; set; } = -1;
    /// <summary>本连接最近同步的每日限次活动 43 号（岁典夺宝）状态与开放窗口结束秒，变化时由角色时钟主动推送。</summary>
    public int DailyLimitBackEarthState { get; set; } = -1;
    public int DailyLimitBackEarthEndTime { get; set; } = -1;
    /// <summary>本连接最近同步的每日限次活动 40 号（荡妖除魔）状态与结束/下次开启秒，-1 表示未下发。</summary>
    public int DailyLimitCrossTowerState { get; set; } = -1;
    public int DailyLimitCrossTowerEndTime { get; set; } = -1;
    /// <summary>本连接最近同步的活动 40 下次开启 Unix 毫秒；wait 状态按剩余秒数下发时用它避免每秒重复推送。</summary>
    public long DailyLimitCrossTowerNextStart { get; set; } = -1;
    /// <summary>本连接最近收到的有效自动回收模式，特权到期时由角色自身秒事件关闭。</summary>
    public int AutoRecycleSent { get; set; } = -1;
    /// <summary>本连接最近一次成功回收的批次签名（容器/排序/参数与排序后的UID位型），用于忽略客户端自动回收重发；空表示无。</summary>
    /// <remarks>UID由服务端单调分配永不复用且同连接会话固定，因此同一签名只需在本次连接内记住。</remarks>
    public string? LastRecycleBatch { get; set; }
    /// <summary>
    /// 本连接最近成功完成的按编号自动使用请求签名（itemId:count:bagType:selection）。
    /// 客户端 UserBag.checkAllAutoUse 收到物品变更后会对 autoUse 道具重复发送同一批 C3/8 请求；
    /// 仅当签名已成功且角色当前已无该物品时静默忽略，重新获得同批物品后仍正常执行使用。
    /// </summary>
    public HashSet<string> AutoUseRequestKeys { get; } = new(StringComparer.Ordinal);
    /// <summary>本连接最近收到的有效自动熔炼模式，不额外创建业务计时器。</summary>
    public int AutoSmeltSent { get; set; } = -1;
    /// <summary>
    /// 神剑塔采集物(1/81)的延后下发时刻（Environment.TickCount64 毫秒）。
    /// 客户端的 CollectionCC.initLogin 会先 clean 一次采集表，登录包最前面发的采集物会被清掉，
    /// 必须等客户端初始化和入场完成后再补一包，否则塔上有怪却没有那把剑。
    /// </summary>
    public long SwordTowerCollectionPushAt { get; set; }

    /// <summary>
    /// 本连接最近一次下发的岁典夺宝通道开启态（1 在通道内、0 不在、-1 未发）。
    /// 通道只在 16:00-16:30 与 21:00-21:30 开放，不补推的话登录跨过整点后
    /// 客户端 getActFbOpen() 仍停在旧状态，按钮会一直弹「活动未开启」。
    /// </summary>
    public int ReliveChannelOpenSent { get; set; } = -1;

    /// <summary>
    /// 万界争锋城池采集物(1/81)的延后下发时刻（Environment.TickCount64 毫秒）与已下发场景键。
    /// 城池里的战备物资、皇帝雕像必须走 CollectionCC 才是可点击的采集物，同理要等客户端初始化完成。
    /// </summary>
    public long CountryWarCollectionPushAt { get; set; }

    /// <summary>最近一次已下发城池采集物的场景键（副本号×100000+场景号），换城或重进时重新下发。</summary>
    public long CountryWarCollectionScene { get; set; }

    /// <summary>
    /// 腾龙遗迹活动状态(133/40)与场景(133/41)的延后补推时刻（Environment.TickCount64 毫秒）。
    /// 客户端 WastelandAbyssCC 只注册不请求状态，登录包里那一包若早于模块就绪就丢了，
    /// 「前往」会一直判“活动暂未开启”、连台子面板都打不开，因此入场后再补一包。
    /// </summary>
    public long WastelandStatePushAt { get; set; }

    /// <summary>
    /// 刺探情报状态(133/1)与区服列表(133/57)的延后补推时刻（Environment.TickCount64 毫秒）。
    /// 客户端 KfAtkDefCC 只在登录时被动收包，这一包若早于模块就绪就丢了，
    /// spyData 一直是 undefined，点“刺探情报员”打开的面板读不到数据、什么都不显示。
    /// </summary>
    public long CrossSpyStatePushAt { get; set; }

    /// <summary>
    /// 上古神龙/屠龙圣皇面板状态(133/76)的延后补推时刻（Environment.TickCount64 毫秒）。
    /// 客户端 KFSlayDragonHolyPanel 完全被动收包，登录那一包若早于 KfAtkDefCC 就绪就丢了，
    /// 面板五格会停在 initLogin 的空态（中间一直是“虚位以待”、没有最高伤害）。
    /// </summary>
    public long SlayDragonHolyPushAt { get; set; }

    /// <summary>
    /// 世界BOSS复生快照(80/169)的延后补推时刻（Environment.TickCount64 毫秒）。
    /// 客户端 FbCC 只注册下行、从不请求，登录那一包若早于模块就绪就丢了，
    /// 面板两行「复活倒计时」会一直停在皮肤默认文本 00:00:00。
    /// </summary>
    public long WorldBossStatePushAt { get; set; }

    private readonly object notificationSync = new();
    private Task notificationTail = Task.CompletedTask;

    /// <summary>绑定已由 HTTP 升级得到的 WebSocket。</summary>
    /// <param name="socket">当前连接专用的 WebSocket。</param>
    public ClientSession(WebSocket socket) => Socket = socket;

    /// <summary>创建不接收网络输入的离线机器人；账号与代数由池准入在账号门内绑定。</summary>
    public ClientSession() => IsOfflineRobot = true;

    /// <summary>按会话顺序排队玩法差分通知，让击杀/拾取通知不占用账号门且不与其他差分乱序。</summary>
    /// <param name="job">需要顺序执行的通知任务。</param>
    /// <returns>当前排队任务完成信号。</returns>
    public Task EnqueueNotification(Func<Task> job)
    {
        lock (notificationSync)
        {
            Task previous = notificationTail;
            notificationTail = RunQueuedNotificationAsync(previous, job);
            return notificationTail;
        }
    }

    /// <summary>串行等待前一个通知后让出账号门线程再执行当前差分。</summary>
    /// <param name="previous">前一个排队任务。</param>
    /// <param name="job">当前通知任务。</param>
    /// <returns>当前通知完成信号。</returns>
    private static async Task RunQueuedNotificationAsync(Task previous, Func<Task> job)
    {
        try
        {
            await previous.ConfigureAwait(false);
        }
        catch
        {
            // 前一个通知失败不能阻断后续差分，错误由发起方记录。
        }
        // 先让出当前线程，保证业务处理器可以释放账号门并回复战斗请求。
        await Task.Yield();
        await job().ConfigureAwait(false);
    }

    /// <summary>统一撤销当前实例准入并取消后续输入及决策，真人连接同时中断网络等待。</summary>
    public void Cancel()
    {
        // 已读取但尚未取得账号门的请求也必须失效，不能只取消下一次Socket接收。
        Superseded = true;
        InputStop.Cancel();
        try { Socket?.Abort(); }
        catch (ObjectDisposedException) { }
    }
}

/// <summary>记录一段已校验移动的起点、终点和服务端单调时间。</summary>
internal sealed record MovementState(int FromX, int FromY, int ToX, int ToY, int Type,
    long StartedAt, int Duration);
