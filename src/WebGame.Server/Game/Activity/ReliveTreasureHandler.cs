using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 岁典夺宝（每日限时活动 43 = DailyLimitActivityId.BackEarth / 44 = BackEarth2，
/// 副本与场景同为 30000）的通道开启态与秘境 BOSS 状态下发。
/// </summary>
/// <remarks>
/// 实机问题：面板上「通道持续时间：00:10:35」在走，点「进入秘境」却弹「活动未开启」。
/// 两条判断完全不同源：
/// 1) 通道倒计时由客户端 ActivityType36Panel.updateStateLab 自己算，读的是
///    ReliveSysFbBase.openTime（16:00-16:30、21:00-21:30），与服务器无关；
/// 2) 按钮走 ActivityType36CC.getActFbOpen()，它只认
///    DailyLimitActivityCC.getActivity(43|44).state == DailyLimitActivityStateType.ing，
///    而服务端 125/1 只登记了 33/40/37，43/44 从来没有下发，
///    于是 state 恒 undefined，按钮恒弹 Lang.kfGuildCross19「活动未开启」。
/// 同时 32/101（重返地球 BOSS 状态）、32/102（死亡怪数）从未应答，
/// 导航面板刷「尚未实现 32/101」，NavBackEarthFbItem 也拿不到 backEarthFbBoss，
/// 无法区分「可挑战 / 已击杀 / 未出生」。
/// </remarks>
public sealed partial class NetworkEngine
{
    /// <summary>BOSS 总览系统号（PackageID.ZsBoss）。</summary>
    private const byte ZsBossSystemId = 32;

    /// <summary>DailyLimitActivityConfig 里岁典夺宝（重返地球）的活动号。</summary>
    private const int ReliveTreasureActivityId = 43;

    /// <summary>DailyLimitActivityConfig 里重返地球的备用活动号（客户端 43 缺失时回落到 44）。</summary>
    private const int ReliveTreasureBackupActivityId = 44;

    /// <summary>客户端 BackEarthType：已击杀。</summary>
    private const int ReliveBossDeath = 0;

    /// <summary>客户端 BackEarthType：可挑战。</summary>
    private const int ReliveBossAlive = 1;

    /// <summary>客户端 BackEarthType：未出生。</summary>
    private const int ReliveBossUnborn = 2;

    /// <summary>登记岁典夺宝秘境相关的下行请求（32/101、32/102、32/103）。</summary>
    private void RegisterReliveTreasureHandlers()
    {
        // nav 面板 addEvents 时发 101 拉 BOSS 状态，登录/换图也要能答。
        RegisterEmpty(ZsBossSystemId, 101, SendReliveBossStatesAsync);
        // DailyLimitActivityModel 收到 43 进入进行中会调 sendBackEarthFbBossNum()（空正文 102），
        // 官方回的是「死亡怪数」，只被红点用非零判断，这里如实回 0（秘境未击杀任何怪）。
        RegisterEmpty(ZsBossSystemId, 102, SendReliveMonsterDeathAsync);
        // 103 = 重返地球跨服跳转，本服单服承载，收下即完成，避免刷“尚未实现”。
        RegisterEmpty(ZsBossSystemId, 103, _ => Task.CompletedTask);
    }

    /// <summary>下发秘境里八只 BOSS 的状态（32/101：数量 + 逐条 (BOSS号, 状态)）。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>32/101 发送完成的任务。</returns>
    private async Task SendReliveBossStatesAsync(ClientSession session)
    {
        RoleInfo role = roles.Peek(session);
        long owner = SceneOwnerActorId(role);
        int[] bossIds = ReliveTreasureHelper.BossIds(config);
        List<int> values = [bossIds.Length];
        // 读刷新列表要和场景时钟串行，避免时钟正在重建列表时读到半成品。
        SemaphoreSlim scene = CombatGate(ReliveTreasureHelper.FbId, ReliveTreasureHelper.SceneId, owner);
        await scene.WaitAsync();
        try
        {
            foreach (int bossId in bossIds)
            {
                values.Add(bossId);
                values.Add(ReliveBossState(owner, bossId));
            }
        }
        finally { scene.Release(); }
        await SendAsync(session, ZsBossSystemId, 101, SwordTowerHelper.Ints([.. values]));
    }

    /// <summary>按当前场景里的怪物事实换算单只 BOSS 的客户端状态。</summary>
    /// <param name="ownerActorId">场景归属角色（公共地图为零）。</param>
    /// <param name="bossId">怪物模板号。</param>
    /// <returns>0 已击杀、1 可挑战、2 未出生。</returns>
    private int ReliveBossState(long ownerActorId, int bossId)
    {
        if (!monsters.TryGetValue((ReliveTreasureHelper.FbId, ReliveTreasureHelper.SceneId, ownerActorId),
                out List<MonsterInfo>? list))
            return ReliveBossUnborn;
        bool placed = false, alive = false;
        foreach (MonsterInfo monster in list)
        {
            if (monster.Spawn.MonsterId != bossId)
                continue;
            placed = true;
            if (monster.Hp > 0 && !monster.Removed)
                alive = true;
        }
        if (!placed)
            return ReliveBossUnborn;
        return alive ? ReliveBossAlive : ReliveBossDeath;
    }

    /// <summary>回秘境死亡怪数（32/102，单个整数）；没有结算口径，恒 0 以免误点红点。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>32/102 发送完成的任务。</returns>
    private Task SendReliveMonsterDeathAsync(ClientSession session) =>
        SendAsync(session, ZsBossSystemId, 102, SwordTowerHelper.Ints([0]));

    /// <summary>
    /// 角色时钟：通道开启/关闭的瞬间补推 125/1，否则登录时不在通道内的话，
    /// 到 16:00 按钮仍然是「活动未开启」，必须重登才生效。
    /// </summary>
    /// <param name="session">当前会话。</param>
    /// <returns>125/1（必要时含 32/101）发送完成的任务。</returns>
    private async Task AdvanceReliveTreasureChannelAsync(ClientSession session)
    {
        (bool open, _) = ReliveTreasureHelper.Channel(config, DateTimeOffset.UtcNow);
        int flag = open ? 1 : 0;
        if (session.ReliveChannelOpenSent == flag)
            return;
        session.ReliveChannelOpenSent = flag;
        await SendDailyLimitActivityStateAsync(session);
        if (open)
            await SendReliveBossStatesAsync(session);
    }
}

/// <summary>岁典夺宝的通道时间、BOSS 名单与副本号读取。</summary>
internal static class ReliveTreasureHelper
{
    /// <summary>岁典夺宝秘境副本号（InstanceConfig[30000]）。</summary>
    internal const int FbId = 30000;

    /// <summary>岁典夺宝秘境场景号（ScenesConfig[30000]，map30323）。</summary>
    internal const int SceneId = 30000;

    /// <summary>客户端本地时区偏移；客户端按浏览器本地时间（UTC+8）取 16 点/21 点。</summary>
    private static readonly TimeSpan LocalOffset = TimeSpan.FromHours(8);

    /// <summary>岁典夺宝 BOSS 的本地生命上限：模板 9 亿是给整轮几十个区合砍的，单人本服一分钟内收一只。</summary>
    internal const decimal BossHpCap = 30_000_000m;

    /// <summary>是否岁典夺宝秘境（副本与场景同为 30000）。</summary>
    /// <param name="instanceId">副本号。</param><param name="sceneId">场景号。</param>
    /// <returns>是秘境时为真。</returns>
    internal static bool IsMap(int instanceId, int sceneId) => instanceId == FbId && sceneId == SceneId;

    /// <summary>
    /// 秘境的八只 BOSS 刷新点：坐标取 ReliveSysFbBase.bossInfos 的 boosScenePos
    /// （第一排 273001@123,150；第二排 273002@56,84 / 273003@187,212 / 273004@177,89）；
    /// 第二阶段的 273005~273008 配置里没有坐标，按离第一排最近的可通行空格补齐，
    /// 否则整张图一只怪都刷不出来（客户端却按本地配置画满 BOSS，点上去没有任何反应）。
    /// </summary>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="map">准确副本场景。</param>
    /// <returns>该场景的固定刷新点。</returns>
    internal static IReadOnlyList<MonsterSpawn> Spawns(GameConfig config, SceneInfo map)
    {
        if (config.Table("ReliveSysFbBase") is not { ValueKind: JsonValueKind.Object } table ||
            !table.TryGetProperty("bossInfos", out JsonElement rows) || rows.ValueKind != JsonValueKind.Array)
            return [];
        List<(int Id, int X, int Y)> places = [];
        foreach (JsonElement row in rows.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Array)
                continue;
            foreach (JsonElement boss in row.EnumerateArray())
            {
                if (boss.ValueKind != JsonValueKind.Object ||
                    !boss.TryGetProperty("bossId", out JsonElement idValue) || !idValue.TryInt32(out int id) || id <= 0)
                    continue;
                bool positioned = TryPosition(boss, out int x, out int y);
                places.Add(positioned ? (id, x, y) : (id, 123, 150));
            }
        }
        if (places.Count == 0)
            return [];
        List<(int X, int Y)> reachable = MonsterWarrantHelper.ReachableMapCells(map);
        HashSet<(int X, int Y)> used = [];
        List<MonsterSpawn> result = [];
        foreach ((int id, int x, int y) in places)
        {
            int pointX = x, pointY = y;
            if (!map.IsWalkable(pointX, pointY) || used.Contains((pointX, pointY)))
            {
                (int X, int Y)? near = null;
                long best = long.MaxValue;
                foreach ((int X, int Y) cell in reachable)
                {
                    if (used.Contains(cell))
                        continue;
                    long distance = (long)(cell.X - x) * (cell.X - x) + (long)(cell.Y - y) * (cell.Y - y);
                    if (distance >= best)
                        continue;
                    best = distance; near = cell;
                }
                if (near is not (int nearX, int nearY))
                    continue;
                pointX = nearX; pointY = nearY;
            }
            used.Add((pointX, pointY));
            // 单场秘境只维持 30 分钟，BOSS 不设复活（RespawnSeconds = 0）。
            result.Add(new MonsterSpawn(id, pointX, pointY, 0)
            {
                Key = $"relive-treasure:{id}", Source = "ReliveSysFbBase/bossInfos",
                SourceKind = "local-relive-treasure-boss", RespawnSeconds = 0
            });
        }
        return result;
    }

    /// <summary>读取 boosScenePos 的 [x, y]；配置缺失或结构不符时为假。</summary>
    /// <param name="boss">单只 BOSS 的配置行。</param>
    /// <param name="x">横坐标。</param><param name="y">纵坐标。</param>
    /// <returns>取到合法坐标时为真。</returns>
    private static bool TryPosition(JsonElement boss, out int x, out int y)
    {
        x = 0; y = 0;
        if (!boss.TryGetProperty("boosScenePos", out JsonElement position) ||
            position.ValueKind != JsonValueKind.Array || position.GetArrayLength() < 2 ||
            !position[0].TryInt32(out x) || !position[1].TryInt32(out y))
            return false;
        return true;
    }

    /// <summary>
    /// 读取八只 BOSS 的模板号：bossId 主列表 + bossInfos 各分组里的 bossId，去重保序。
    /// </summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>BOSS 模板号数组；缺配置时为空数组。</returns>
    internal static int[] BossIds(GameConfig config)
    {
        if (config.Table("ReliveSysFbBase") is not { ValueKind: JsonValueKind.Object } table)
            return [];
        List<int> ids = [];
        if (table.TryGetProperty("bossId", out JsonElement bosses) && bosses.ValueKind == JsonValueKind.Array)
            foreach (JsonElement boss in bosses.EnumerateArray())
                if (boss.TryInt32(out int id) && id > 0 && !ids.Contains(id))
                    ids.Add(id);
        if (table.TryGetProperty("bossInfos", out JsonElement groups) && groups.ValueKind == JsonValueKind.Array)
            foreach (JsonElement group in groups.EnumerateArray())
            {
                if (group.ValueKind != JsonValueKind.Array)
                    continue;
                foreach (JsonElement boss in group.EnumerateArray())
                {
                    if (boss.ValueKind != JsonValueKind.Object ||
                        !boss.TryGetProperty("bossId", out JsonElement value) ||
                        !value.TryInt32(out int id) || id <= 0 || ids.Contains(id))
                        continue;
                    ids.Add(id);
                }
            }
        return [.. ids];
    }

    /// <summary>
    /// 当前是否处在通道内，以及对应的时间戳：开启时是本段结束时刻，未开启时是下一段开始时刻。
    /// 官方 openTime 为 16:00-16:30 与 21:00-21:30，秘境单段维持 30 分钟（fbTime 1800）。
    /// </summary>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="now">当前时刻。</param>
    /// <returns>开启标志与时间戳秒。</returns>
    internal static (bool Open, int Epoch) Channel(GameConfig config, DateTimeOffset now)
    {
        int epochNow = checked((int)now.ToUnixTimeSeconds());
        int seconds = (int)now.ToOffset(LocalOffset).TimeOfDay.TotalSeconds;
        if (config.Table("ReliveSysFbBase") is not { ValueKind: JsonValueKind.Object } table ||
            !table.TryGetProperty("openTime", out JsonElement windows) ||
            windows.ValueKind != JsonValueKind.Array)
            return (false, epochNow);
        int nextStart = int.MaxValue;
        foreach (JsonElement window in windows.EnumerateArray())
        {
            int start = SecondsOfDay(window, "openTime");
            int end = SecondsOfDay(window, "endTime");
            if (start < 0 || end <= start)
                continue;
            if (seconds >= start && seconds < end)
                return (true, epochNow + (end - seconds));
            int advance = (start - seconds + 86400) % 86400;
            if (advance == 0)
                advance = 86400;
            nextStart = Math.Min(nextStart, epochNow + advance);
        }
        return (false, nextStart == int.MaxValue ? epochNow : nextStart);
    }

    /// <summary>把 {hour,min,sec} 结构换算成当天秒数；缺失字段按 0 处理。</summary>
    /// <param name="window">单个通道配置。</param>
    /// <param name="name">字段名，openTime 或 endTime。</param>
    /// <returns>当天秒数；结构不合法时为 -1。</returns>
    private static int SecondsOfDay(JsonElement window, string name)
    {
        if (window.ValueKind != JsonValueKind.Object ||
            !window.TryGetProperty(name, out JsonElement clock) || clock.ValueKind != JsonValueKind.Object)
            return -1;
        int hour = Field(clock, "hour"), minute = Field(clock, "min"), second = Field(clock, "sec");
        if (hour < 0 || hour > 23)
            return -1;
        return hour * 3600 + Math.Clamp(minute, 0, 59) * 60 + Math.Clamp(second, 0, 59);
    }

    /// <summary>读取可选的整数字段；缺失返回 0。</summary>
    /// <param name="value">配置对象。</param>
    /// <param name="name">字段名。</param>
    /// <returns>字段整数。</returns>
    private static int Field(JsonElement value, string name) =>
        value.TryGetProperty(name, out JsonElement property) && property.TryInt32(out int result) ? result : 0;
}
