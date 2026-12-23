namespace WebGame.Server;

/// <summary>
/// 武道之巅（客户端 TopMartialGodCC，系统号 50 = PackageID.FBPlayer）的楼层状态。
/// 客户端面板读 cc.enterTimes / cc.todayCostCount 显示“今日次数”，读 cc.playerCount 显示“地图人数”；
/// 服务端此前完全不响应 50/5 与 50/26，两者一直是 undefined，表现为“次数为空、人数 undefined”。
/// 下行均为 Protobuf 正文：50/5 field1=剩余次数 field2=今日已用；
/// 50/26 field1=副本号 field2=该层在线人数；50/6/7/8/9 为同类状态，缺失时按零下发避免面板再报 undefined。
/// </summary>
public sealed partial class NetworkEngine
{
    /// <summary>绑定武道之巅的次数、人数与楼层状态查询。</summary>
    private void RegisterWarGodPeakHandlers()
    {
        // TopMartialGodCC: sendPb(5,{})、sendPb(6,{})、sendPb(7,{})、sendPb(8,{})、sendPb(9,{})
        RegisterEmpty(WarGodPeakHelper.SystemId, 5, session => SendWarGodPeakTimesAsync(session));
        // 50/6 field1=神牌刷新时刻：客户端 TopMartialGodPanel.updatePeakInfoTimer 用 timeDiff(updateTime)
        // 判定「距下次刷新」或「已刷新保留中」，恒 0 时两个分支都不成立，面板只能反复请求，
        // 表现为「神牌不刷新」。
        RegisterEmpty(WarGodPeakHelper.SystemId, 6, session => SendWarGodPeakRefreshTimeAsync(session));
        RegisterEmpty(WarGodPeakHelper.SystemId, 7, session => SendWarGodPeakScalarAsync(session, 7));
        RegisterEmpty(WarGodPeakHelper.SystemId, 8, session => SendWarGodPeakScalarAsync(session, 8));
        // 50/9 field1=我的最高神牌等级（WarGodPeakStele 1~4），给面板「本人峰阶」用。
        RegisterEmpty(WarGodPeakHelper.SystemId, 9, session => SendWarGodPeakMyPeakAsync(session));
        // sendPb(26,{fbId})：只关心“当前这层有多少人”，人数按角色所在副本统计。
        RegisterBinary(WarGodPeakHelper.SystemId, 26, SendWarGodPeakPlayerCountAsync);
        // sendPb(4,{fbId})：本层各台 BOSS 的通关状态，缺失时客户端面板一直为空。
        RegisterBinary(WarGodPeakHelper.SystemId, 4, SendWarGodPeakFbInfoAsync);
    }

    /// <summary>下发某副本内每台 BOSS 的通关状态，按真实击杀记录回包。</summary>
    /// <param name="session">当前会话。</param><param name="body">客户端 50/4 正文，携带 fbId。</param>
    /// <returns>50/4 发送完成的任务。</returns>
    private Task SendWarGodPeakFbInfoAsync(ClientSession session, byte[] body)
    {
        RoleInfo role = roles.Peek(session);
        int fbId = WarGodPeakHelper.RequestedFloor(body, role.InstanceId);
        return SendWarGodPeakFbInfoAsync(session, role, fbId);
    }

    /// <summary>按副本号编码 50/4：field1 副本号，field2 重复 {index,type}。</summary>
    /// <param name="session">目标会话。</param><param name="role">角色事实。</param><param name="fbId">副本号。</param>
    /// <returns>发送完成的任务。</returns>
    private Task SendWarGodPeakFbInfoAsync(ClientSession session, RoleInfo role, int fbId)
    {
        IReadOnlyList<(int Index, int Type)> stages = WarGodPeakHelper.FbStages(
            role, config, fbId, DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8)));
        UIMessage.SendLogger($"武道之巅 50/4 fbId={fbId} 台位={stages.Count} 神牌等级=[{string.Join(',', stages.Select(stage => stage.Index + ":" + stage.Type))}]。");
        return SendAsync(session, WarGodPeakHelper.SystemId, 4, PacketHelper.Write(output =>
        {
            PacketHelper.Int(output, 1, fbId);
            foreach ((int index, int type) in stages)
                PacketHelper.Nested(output, 2, PacketHelper.Write(inner =>
                {
                    PacketHelper.Int(inner, 1, index);
                    PacketHelper.Int(inner, 2, type);
                }));
        }));
    }

    /// <summary>武道之巅某台 BOSS 真实死亡时记录通关台号，并按配置发放该台奖励。</summary>
    /// <param name="session">击杀者会话。</param><param name="instanceId">目标所在副本。</param>
    /// <param name="monsterId">目标怪物编号。</param>
    /// <returns>记录与回推完成的任务。</returns>
    internal async Task WarGodPeakFbBossKilledAsync(ClientSession session, int instanceId, int monsterId)
    {
        if (!WarGodPeakHelper.MatchBoss(config, instanceId, monsterId, out int index, out RewardInfo[] rewards))
            return;
        RoleInfo before = roles.Peek(session);
        if (WarGodPeakHelper.Cleared(before, instanceId, index))
            return;
        await CommitGameplayAsync(session, candidate =>
        {
            RewardHelper.Apply(candidate, config, rewards);
            // 每台只记自己的通关事实，避免同层第 2~5 台被第 1 台的记录挡掉。
            candidate.Game.Counters[WarGodPeakHelper.ClearedKey(instanceId, index)] = 1;
        });
        await SendWarGodPeakFbInfoAsync(session, roles.Peek(session), instanceId);
    }

    /// <summary>下发神牌刷新时刻（50/6）。</summary>
    /// <remarks>
    /// 客户端 updatePeakInfoTimer 只有两种可用状态：timeDiff(time)≥0 显示「距下次刷新」，
    /// 或 time+keepTime 仍在未来时显示「已刷新，保留中」并带最高神牌名。
    /// 因此保留期内回「最近一次刷新时刻」，保留期外回「下一次刷新时刻」，两段永远落在未来或保留窗口内，
    /// 面板才会每秒走动并跟着整点变化；恒 0 会让它每次都走进 sendTopMartialGodUpdateTime 的兜底分支。
    /// </remarks>
    /// <param name="session">当前会话。</param>
    /// <returns>50/6 发送完成的任务。</returns>
    private Task SendWarGodPeakRefreshTimeAsync(ClientSession session)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8));
        int time = checked((int)WarGodPeakHelper.RefreshTimeForClient(config, now).ToUnixTimeSeconds());
        UIMessage.SendLogger($"武道之巅 50/6 刷新时刻={DateTimeOffset.FromUnixTimeSeconds(time).ToOffset(TimeSpan.FromHours(8)):MM-dd HH:mm:ss}" +
            $"（整点表[{string.Join(',', WarGodPeakHelper.RefreshHours(config))}]，保留{WarGodPeakHelper.KeepTime(config)}秒）。");
        return SendAsync(session, WarGodPeakHelper.SystemId, 6,
            PacketHelper.Write(output => PacketHelper.Int(output, 1, time)));
    }

    /// <summary>下发角色当前最高神牌等级（50/9）。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>50/9 发送完成的任务。</returns>
    private Task SendWarGodPeakMyPeakAsync(ClientSession session)
    {
        RoleInfo role = roles.Peek(session);
        int type = WarGodPeakHelper.MyPeakType(role, config, DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8)));
        return SendAsync(session, WarGodPeakHelper.SystemId, 9,
            PacketHelper.Write(output => PacketHelper.Int(output, 1, type)));
    }

    /// <summary>下发今日剩余次数与已用次数。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>50/5 发送完成的任务。</returns>
    private Task SendWarGodPeakTimesAsync(ClientSession session)
    {
        RoleInfo role = roles.Peek(session);
        (int left, int used) = WarGodPeakHelper.Times(role, config);
        return SendAsync(session, WarGodPeakHelper.SystemId, 5, PacketHelper.Write(output =>
        {
            PacketHelper.Int(output, 1, left);
            PacketHelper.Int(output, 2, used);
        }));
    }

    /// <summary>下发连续的零值状态，避免面板读取未下发的字段时抛 TypeError。</summary>
    /// <param name="session">当前会话。</param><param name="message">6更新时刻/7武道神意/8归属次数/9我的峰阶。</param>
    /// <returns>对应下行发送完成的任务。</returns>
    private Task SendWarGodPeakScalarAsync(ClientSession session, byte message) =>
        SendAsync(session, WarGodPeakHelper.SystemId, message,
            PacketHelper.Write(output => PacketHelper.Int(output, 1, 0)));

    /// <summary>按角色当前所在副本统计该层在线人数并回包。</summary>
    /// <param name="session">当前会话。</param><param name="body">客户端 50/26 正文，可能携带 fbId。</param>
    /// <returns>50/26 发送完成的任务。</returns>
    private Task SendWarGodPeakPlayerCountAsync(ClientSession session, byte[] body)
    {
        RoleInfo role = roles.Peek(session);
        int instanceId = WarGodPeakHelper.RequestedFloor(body, role.InstanceId);
        int count = GetOnlineRoles().Count(item => item.InstanceId == instanceId);
        // 自己一定在场景内；统计口径取不到时至少显示1，避免面板显示0人。
        if (count <= 0)
            count = role.InstanceId == instanceId ? 1 : 0;
        return SendAsync(session, WarGodPeakHelper.SystemId, 26, PacketHelper.Write(output =>
        {
            PacketHelper.Int(output, 1, instanceId);
            PacketHelper.Int(output, 2, count);
        }));
    }
}

/// <summary>武道之巅的每日次数事实：次数取 WarGodPeakBaseConfig.dayCount，按UTC+8自然日重置。</summary>
internal static class WarGodPeakHelper
{
    /// <summary>PackageID.FBPlayer。</summary>
    internal const byte SystemId = 50;

    private const string DayKey = "wargod:day";
    private const string UsedKey = "wargod:used";

    /// <summary>每日可进入次数，缺省三次。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>WarGodPeakBaseConfig.dayCount。</returns>
    internal static int DailyLimit(GameConfig config) =>
        config.Table("WarGodPeakBaseConfig").TryGetProperty("dayCount", out System.Text.Json.JsonElement value) &&
        value.TryGetInt32(out int count) ? Math.Max(0, count) : 3;

    /// <summary>读取今日已用次数，跨日按零处理。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定客户端配置。</param>
    /// <returns>剩余次数与今日已用次数。</returns>
    internal static (int Left, int Used) Times(RoleInfo role, GameConfig config)
    {
        int today = ItemUseCountHelper.CurrentDay();
        int used = role.Game.Counters.GetValueOrDefault(DayKey) == today
            ? Math.Max(0, role.Game.Counters.GetValueOrDefault(UsedKey)) : 0;
        return (Math.Max(0, DailyLimit(config) - used), used);
    }

    /// <summary>从 50/26 请求正文取 fbId；缺失或非法时退回角色所在副本。</summary>
    /// <param name="body">Protobuf 正文。</param><param name="fallback">角色所在副本号。</param>
    /// <returns>要统计的副本号。</returns>
    internal static int RequestedFloor(byte[] body, int fallback)
    {
        if (body.Length > 0)
        {
            try
            {
                int fbId = PacketHelper.Int(PacketHelper.Read(body, new HashSet<int>()), 1);
                if (fbId > 0) return fbId;
            }
            catch (InvalidDataException) { }
        }
        return fallback;
    }

    private const string Table = "WarGodPeakFb";

    /// <summary>某台是否已由本角色击杀领奖。</summary>
    /// <param name="role">角色事实。</param><param name="fbId">副本号。</param><param name="index">台号。</param>
    /// <returns>已击杀过该台时为真。</returns>
    internal static bool Cleared(RoleInfo role, int fbId, int index) =>
        fbId > 0 && index > 0 && role.Game.Counters.GetValueOrDefault(ClearedKey(fbId, index)) > 0;

    /// <summary>单台通关事实的计数键。</summary>
    /// <param name="fbId">副本号。</param><param name="index">台号。</param><returns>计数器键。</returns>
    internal static string ClearedKey(int fbId, int index) =>
        "wargod:fb:" + fbId.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" +
        index.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>读取某副本的台位配置：WarGodPeakFb 是「副本号 → 台号 → 台位」两层表。</summary>
    /// <param name="config">固定客户端配置。</param><param name="fbId">副本号。</param>
    /// <returns>该层的台位行，缺失时为空枚举。</returns>
    internal static IEnumerable<(int Index, int MonId, int X, int Y)> Stages(GameConfig config, int fbId)
    {
        // 旧实现只遍历外层，直接在外层行上找 fbId/index，于是永远匹配不到任何台位，
        // 50/4 一直是空列表、击杀也从不发奖；这里必须下钻一层到「台号 → 台位」。
        if (fbId <= 0 ||
            !config.Table(Table).TryGetProperty(
                fbId.ToString(System.Globalization.CultureInfo.InvariantCulture), out System.Text.Json.JsonElement floor) ||
            floor.ValueKind != System.Text.Json.JsonValueKind.Object)
            yield break;
        foreach (System.Text.Json.JsonProperty stage in floor.EnumerateObject())
        {
            if (stage.Value.ValueKind != System.Text.Json.JsonValueKind.Object)
                continue;
            int index = stage.Value.TryGetProperty("index", out System.Text.Json.JsonElement idx) &&
                idx.TryGetInt32(out int parsed) ? parsed : 0;
            if (index <= 0)
                continue;
            int monId = stage.Value.TryGetProperty("monId", out System.Text.Json.JsonElement mon) &&
                mon.TryGetInt32(out int mid) ? mid : 0;
            int x = 0, y = 0;
            if (stage.Value.TryGetProperty("pos", out System.Text.Json.JsonElement pos) &&
                pos.ValueKind == System.Text.Json.JsonValueKind.Array && pos.GetArrayLength() >= 2)
            {
                int[] pair = [.. pos.EnumerateArray().Where(value => value.ValueKind == System.Text.Json.JsonValueKind.Number)
                    .Select(value => value.GetInt32())];
                if (pair.Length >= 2) { x = pair[0]; y = pair[1]; }
            }
            yield return (index, monId, x, y);
        }
    }

    /// <summary>按配置列出该副本每台的 {台号, 神牌等级}，等级取 WarGodPeakStele 的 1~4。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定客户端配置。</param><param name="fbId">副本号。</param>
    /// <param name="now">当前 UTC+8 时刻，用于按刷新窗口取神牌等级。</param>
    /// <returns>按台号升序的状态表。</returns>
    internal static IReadOnlyList<(int Index, int Type)> FbStages(RoleInfo role, GameConfig config, int fbId,
        DateTimeOffset now)
    {
        List<(int Index, int Type)> stages = [];
        foreach ((int index, int _, int _, int _) in Stages(config, fbId))
            stages.Add((index, SteleType(config, fbId, index, now)));
        stages.Sort((left, right) => left.Index.CompareTo(right.Index));
        return stages;
    }

    /// <summary>读取神牌刷新整点表 WarGodPeakBaseConfig.refreshTime（形如 [[0,0],[1,0],…]）。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>升序小时表；配置缺失时为空。</returns>
    internal static IReadOnlyList<int> RefreshHours(GameConfig config)
    {
        List<int> hours = [];
        if (!config.Table("WarGodPeakBaseConfig").TryGetProperty("refreshTime", out System.Text.Json.JsonElement rows) ||
            rows.ValueKind != System.Text.Json.JsonValueKind.Array)
            return hours;
        foreach (System.Text.Json.JsonElement row in rows.EnumerateArray())
        {
            if (row.ValueKind == System.Text.Json.JsonValueKind.Array)
            {
                foreach (System.Text.Json.JsonElement cell in row.EnumerateArray())
                {
                    if (cell.ValueKind == System.Text.Json.JsonValueKind.Number && cell.TryGetInt32(out int hour) &&
                        hour is >= 0 and <= 23)
                    {
                        hours.Add(hour);
                        break;
                    }
                }
            }
            else if (row.ValueKind == System.Text.Json.JsonValueKind.Number && row.TryGetInt32(out int single) &&
                single is >= 0 and <= 23)
                hours.Add(single);
        }
        return [.. hours.Distinct().Order()];
    }

    /// <summary>神牌刷新后的保留秒数 WarGodPeakBaseConfig.keepTime（缺省 1800）。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>保留秒数。</returns>
    internal static int KeepTime(GameConfig config) =>
        config.Table("WarGodPeakBaseConfig").TryGetProperty("keepTime", out System.Text.Json.JsonElement value) &&
        value.TryGetInt32(out int keep) && keep > 0 ? keep : 1800;

    /// <summary>最近一次已经过的刷新整点。</summary>
    /// <param name="hours">刷新小时表。</param><param name="now">当前 UTC+8 时刻。</param>
    /// <returns>最近刷新时刻。</returns>
    internal static DateTimeOffset LastRefreshPoint(IReadOnlyList<int> hours, DateTimeOffset now)
    {
        DateTimeOffset best = now.Date.AddDays(-1).AddHours(23);
        if (hours.Count == 0) hours = [0];
        foreach (int hour in hours)
        {
            DateTimeOffset candidate = new(now.Date.AddHours(hour), now.Offset);
            if (candidate <= now && candidate > best) best = candidate;
        }
        return best;
    }

    /// <summary>下一次刷新整点。</summary>
    /// <param name="hours">刷新小时表。</param><param name="now">当前 UTC+8 时刻。</param>
    /// <returns>下一次刷新时刻。</returns>
    internal static DateTimeOffset NextRefreshPoint(IReadOnlyList<int> hours, DateTimeOffset now)
    {
        if (hours.Count == 0) hours = [0];
        DateTimeOffset best = DateTimeOffset.MaxValue;
        foreach (int hour in hours)
        {
            DateTimeOffset candidate = new(now.Date.AddHours(hour), now.Offset);
            if (candidate <= now) candidate = candidate.AddDays(1);
            if (candidate < best) best = candidate;
        }
        return best;
    }

    /// <summary>按客户端 50/6 的两段语义给出神牌刷新时刻。</summary>
    /// <param name="config">固定客户端配置。</param><param name="now">当前 UTC+8 时刻。</param>
    /// <returns>保留期内为最近刷新时刻，否则为下一次刷新时刻。</returns>
    internal static DateTimeOffset RefreshTimeForClient(GameConfig config, DateTimeOffset now)
    {
        IReadOnlyList<int> hours = RefreshHours(config);
        DateTimeOffset last = LastRefreshPoint(hours, now);
        return (now - last).TotalSeconds < KeepTime(config) ? last : NextRefreshPoint(hours, now);
    }

    /// <summary>台位上的神牌等级：每个刷新窗口确定一次，越深楼层最低品质越高。</summary>
    /// <remarks>
    /// 面板 TopMartialGodBossItem 直接用 WarGodPeakStele[type] 取「武碑/造化武碑/鸿蒙武碑」的爆率配色，
    /// 旧实现把 type 当成「是否已通关」只发 0/1，0 在 WarGodPeakStele 里不存在，5 个台位于是
    /// 全部落到兜底文案并显示成同一张牌子。这里改为真正的 1~4 级，并按 WarGodPeakFbBase.floor
    /// 限制下限（1~2 层 1 级起、3~4 层 2 级起、5~6 层 3 级起），每个整点刷新窗口重算一次。
    /// </remarks>
    /// <param name="config">固定客户端配置。</param><param name="fbId">副本号。</param>
    /// <param name="index">台号。</param><param name="now">当前 UTC+8 时刻。</param>
    /// <returns>1~4 的神牌等级。</returns>
    internal static int SteleType(GameConfig config, int fbId, int index, DateTimeOffset now)
    {
        IReadOnlyList<int> hours = RefreshHours(config);
        if (hours.Count == 0)
            return 1;
        DateTimeOffset point = LastRefreshPoint(hours, now);
        int floor = 1;
        if (config.TryEntry("WarGodPeakFbBase", fbId, out System.Text.Json.JsonElement row) &&
            row.TryGetProperty("floor", out System.Text.Json.JsonElement value) && value.TryGetInt32(out int parsed))
            floor = Math.Clamp(parsed, 1, 6);
        int minimum = floor <= 2 ? 1 : floor <= 4 ? 2 : 3;
        ulong seed = unchecked((ulong)(uint)fbId * 2654435761UL) ^
            unchecked((ulong)(uint)index * 40503UL) ^
            unchecked((ulong)point.ToUnixTimeSeconds());
        seed ^= seed >> 33;
        seed *= 0xff51afd7ed558ccdUL;
        seed ^= seed >> 29;
        int span = 4 - minimum + 1;
        return minimum + (int)(seed % (ulong)span);
    }

    /// <summary>角色当前最高神牌等级（50/9），取所有楼层所有台位的最大等级。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定客户端配置。</param>
    /// <param name="now">当前 UTC+8 时刻。</param><returns>最高神牌等级，0 表示没有台位。</returns>
    internal static int MyPeakType(RoleInfo role, GameConfig config, DateTimeOffset now)
    {
        int peak = 0;
        foreach (System.Text.Json.JsonProperty floor in config.Table(Table).EnumerateObject())
        {
            if (!floor.Value.TryGetProperty("1", out _) ||
                !int.TryParse(floor.Name, out int fbId))
                continue;
            foreach ((int index, int _, int _, int _) in Stages(config, fbId))
                peak = Math.Max(peak, SteleType(config, fbId, index, now));
        }
        return peak;
    }

    /// <summary>按副本号与怪物号找到台配置，并取该台奖励。</summary>
    /// <param name="config">固定客户端配置。</param><param name="instanceId">副本号。</param>
    /// <param name="monsterId">怪物编号。</param><param name="index">命中的台号。</param>
    /// <param name="rewards">该台配置奖励。</param><returns>命中该台 BOSS 时为真。</returns>
    internal static bool MatchBoss(GameConfig config, int instanceId, int monsterId,
        out int index, out RewardInfo[] rewards)
    {
        index = 0;
        rewards = [];
        if (instanceId <= 0 || monsterId <= 0)
            return false;
        if (!config.Table(Table).TryGetProperty(
                instanceId.ToString(System.Globalization.CultureInfo.InvariantCulture), out System.Text.Json.JsonElement floor) ||
            floor.ValueKind != System.Text.Json.JsonValueKind.Object)
            return false;
        foreach (System.Text.Json.JsonProperty stage in floor.EnumerateObject())
        {
            System.Text.Json.JsonElement value = stage.Value;
            if (value.ValueKind != System.Text.Json.JsonValueKind.Object)
                continue;
            if (!value.TryGetProperty("monId", out System.Text.Json.JsonElement mon) ||
                !mon.TryGetInt32(out int monId) || monId != monsterId)
                continue;
            index = value.TryGetProperty("index", out System.Text.Json.JsonElement idx) &&
                idx.TryGetInt32(out int parsed) ? Math.Max(1, parsed) : 1;
            rewards = value.TryGetProperty("reward", out System.Text.Json.JsonElement reward)
                ? RewardHelper.Read(reward) : [];
            return true;
        }
        return false;
    }
}
