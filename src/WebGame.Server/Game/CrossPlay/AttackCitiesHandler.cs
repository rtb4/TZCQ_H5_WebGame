using System.Buffers.Binary;
using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 攻城夺宝（41）协议入口。面板是跨服攻城的"看板"：城市/据点/星数/宝箱/奖励全走 41 号消息，
/// 本服单区单人，把"我方行会"填满、据点按配置摊开、挑战即结算发奖。
/// </summary>
public sealed partial class NetworkEngine
{
    /// <summary>注册攻城夺宝依赖的消息。</summary>
    private void RegisterAttackCitiesHandlers()
    {
        RegisterBinary(AttackCitiesHelper.SystemId, 1, SendAttackCitiesLastAsync);
        RegisterBinary(AttackCitiesHelper.SystemId, 2, SendAttackCitiesReportAsync);
        RegisterBinary(AttackCitiesHelper.SystemId, 3, SendAttackCitiesCityAsync);
        RegisterBinary(AttackCitiesHelper.SystemId, 4, SendAttackCitiesSiteAsync);
        RegisterBinary(AttackCitiesHelper.SystemId, 5, AttackCitiesChallengeAsync);
        RegisterBinary(AttackCitiesHelper.SystemId, 9, AttackCitiesTreasuryAsync);
        RegisterBinary(AttackCitiesHelper.SystemId, 10, (session, body) => SendAttackCitiesStateAsync(session, body));
        RegisterBinary(AttackCitiesHelper.SystemId, 11, AttackCitiesSignAsync);
        RegisterBinary(AttackCitiesHelper.SystemId, 13, AttackCitiesCityRewardAsync);
        RegisterBinary(AttackCitiesHelper.SystemId, 14, SendAttackCitiesLastAsync);
    }

    /// <summary>活动状态（41/10）最近一次推送时刻，防止 41/3 与 41/10 互相触发成回环。</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<long, long> AttackCitiesStateTick = new();

    /// <summary>每个角色最近一次查看的据点行会号（结算后重推据点要沿用，否则面板不认）。</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<long, long> AttackCitiesSiteGuild = new();

    /// <summary>活动剩余时长（秒）：面板倒计时。</summary>
    private const int AttackCitiesDurationSeconds = 1800;

    /// <summary>41/10 活动状态：attackTime/isOpen/openTime/endTime/signState/isJoin/isLainfuOpen + recoverTime。</summary>
    /// <param name="session">当前会话。</param><param name="body">空正文。</param>
    /// <param name="force">true 时跳过节流强制推送（挑战结算后要立刻把进攻次数刷下去）。</param>
    /// <returns>发送完成的任务。</returns>
    private async Task SendAttackCitiesStateAsync(ClientSession session, byte[] body, bool force = false)
    {
        if (force)
            AttackCitiesStateTick[session.ActorId] = Environment.TickCount64;
        RoleInfo role = roles.Get(session);
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        string signKey = AttackCitiesHelper.SignKeyPrefix + AttackCitiesHelper.Today();
        // 本服单区：进面板即视为已报名（并补发一次报名奖励）。
        // 不这样做的话面板会停在"本次未报名参与活动"且报名按钮被隐藏，等于死路。
        if (role.Game.Counters.GetValueOrDefault(signKey) == 0)
        {
            await GrantAttackCitiesAsync(session, signKey,
                AttackCitiesHelper.Rewards(config.Table("GuildAtkDefBaseConfig"), "signUpReward"), "报名");
            role = roles.Get(session);
        }
        using GameByteWriter writer = new();
        // attackTime 是"已用进攻次数"，客户端 getCanAttackCount = atkCount - attackTime；
        // 首发必须给 0（这里按当天真实消耗回），否则面板"进攻次数"直接显示 0 次、据点全不可打。
        writer.Int((int)Math.Max(0, role.Game.Counters.GetValueOrDefault(AttackCitiesHelper.AtkKeyPrefix + AttackCitiesHelper.Today())));
        writer.Int(1);
        writer.Int((int)(now - 60));
        writer.Int((int)(now + AttackCitiesDurationSeconds));
        writer.Int(1);
        writer.Int(1);
        // isLainfuOpen 必须非 0，否则面板整页停在"未开启"。
        writer.Int(1);
        writer.Double(0);
        await SendAsync(session, AttackCitiesHelper.SystemId, 10, writer.ToArray());
    }

    /// <summary>41/3 城池数据：本服单行会占据全部 6 座城，宝箱与玩家列表留空。</summary>
    /// <param name="session">当前会话。</param><param name="body">空正文。</param>
    /// <returns>发送完成的任务。</returns>
    private async Task SendAttackCitiesCityAsync(ClientSession session, byte[] body)
    {
        // 面板先问 3（城池数据），但 isLainfuOpen 只有 41/10 会带；不先补一份状态，
        // 整页就停在"次元混乱中，敬请期待"。
        // 41/10 又会让客户端回头再问一次 3，这里用 2 秒节流避免自己把自己打回环。
        long nowTick = Environment.TickCount64;
        long last = AttackCitiesStateTick.GetValueOrDefault(session.ActorId);
        if (nowTick - last > 2000)
        {
            AttackCitiesStateTick[session.ActorId] = nowTick;
            await SendAttackCitiesStateAsync(session, []);
        }
        RoleInfo role = roles.Get(session);
        (long id, string name) = ContendersGuild(role);
        List<AttackCitiesHelper.CityRow> cities = AttackCitiesHelper.Cities(config);
        long totalStars = 0;
        foreach (AttackCitiesHelper.CityRow city in cities)
            foreach (int siteId in city.Sites)
                totalStars += AttackCitiesHelper.RemainingStars(role, config, city.Id, siteId);
        using GameByteWriter writer = new();
        // 必须回两条行会：面板的"我方/敌方"对比靠 resolveAttackGuildPair 各取一条，
        // 只回一条时敌方那条没有 cityMap，updateSideGuildInfo 会直接抛异常。
        writer.Int(2);
        // 我方城池本服不会丢，恒按"满据点"下发；敌方那条的已破据点数跟我们的战果走，
        // 这样打下一个据点后，敌方城池的"未攻破 (x/y)"才会递减。
        WriteAttackCitiesGuild(writer, role, id, name, cities, totalStars, false);
        WriteAttackCitiesGuild(writer, role, FakeEnemyGuildId, "跨服行会", cities, 0, true);        await SendAsync(session, AttackCitiesHelper.SystemId, 3, writer.ToArray());
    }

    /// <summary>敌方占位行会编号（本服没有真正的跨服对手）。</summary>
    private const long FakeEnemyGuildId = 7100000001;

    /// <summary>写一条参战行会：编号、名字、服号、积分，然后按城写据点统计。</summary>
    /// <param name="writer">正文写入器。</param><param name="role">角色快照。</param>
    /// <param name="guildId">行会编号。</param><param name="guildName">行会名。</param>
    /// <param name="cities">城池列表。</param><param name="score">行会积分。</param>
    /// <param name="useRoleProgress">true 表示这条行会的已破据点按角色真实战果算（占位敌方用）。</param>
    private void WriteAttackCitiesGuild(GameByteWriter writer, RoleInfo role, long guildId, string guildName,
        List<AttackCitiesHelper.CityRow> cities, long score, bool useRoleProgress)
    {
        writer.Double(guildId);
        writer.String(guildName);
        writer.Int(settings.ServerId);
        writer.Int((int)Math.Min(int.MaxValue, score));
        writer.Int(cities.Count);
        int killStar = IntConfig("GuildAtkDefBaseConfig", "killStar", 2);
        foreach (AttackCitiesHelper.CityRow city in cities)
        {
            // rbNum 只数"非怪物位"的据点（客户端 getCityJuDianCount = 玩家位总数 - rbNum），
            // 写成全部据点会让面板出现负数；mbNum 是已击杀怪物数。
            // 判定口径必须跟客户端一致：剩余星数 <= killStar 才算"已攻破"，
            // 用 <=0 的话打剩 1~2 星时外面仍是满进度、红点也不消失。
            int broken = 0;
            if (useRoleProgress)
                foreach (int siteId in city.Sites)
                {
                    JsonElement site = AttackCitiesHelper.SiteRow(config, siteId);
                    if (AttackCitiesHelper.Int(site, "flag", 1) == 2)
                        continue;
                    if (AttackCitiesHelper.RemainingStars(role, config, city.Id, siteId) <= killStar)
                        broken++;
                }
            // 宝箱领过就把角色号写进 capRewardAids，客户端据此关掉城池宝箱红点。
            string cityKey = AttackCitiesHelper.CityKeyPrefix + city.Id.ToString(CultureInfo.InvariantCulture) +
                ":" + AttackCitiesHelper.Today();
            bool claimed = role.Game.Counters.GetValueOrDefault(cityKey) != 0;
            writer.Int(city.Id);
            writer.Int(broken);
            writer.Int(0);
            // bxDatas 列表留空
            writer.Int(0);
            writer.Int(claimed ? 1 : 0);
            if (claimed)
                writer.Double(role.ActorId);
            writer.Int(0);
        }
    }

    /// <summary>41/4 据点数据：正文是 (double 行会编号, int 城池编号)，回该城全部据点。</summary>
    /// <param name="session">当前会话。</param><param name="body">41/4 正文。</param>
    /// <returns>发送完成的任务。</returns>
    private async Task SendAttackCitiesSiteAsync(ClientSession session, byte[] body)
    {
        RoleInfo role = roles.Get(session);
        // 客户端 sendCacSiteInfo 先 writeDouble(行会号) 再 writeInt(城池号)；
        // 行会号必须原样回给客户端，否则面板拿 siteGuildId 对不上就不弹据点半屏。
        long requestGuildId = body.Length >= 8 ? (long)BitConverter.ToDouble(body, 0) : 0;
        int cityId = body.Length >= 12 ? BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(8)) : 0;
        if (cityId <= 0 && body.Length >= 4)
            cityId = BinaryPrimitives.ReadInt32LittleEndian(body);
        AttackCitiesHelper.CityRow? city = null;
        foreach (AttackCitiesHelper.CityRow row in AttackCitiesHelper.Cities(config))
        {
            if (row.Id != cityId)
                continue;
            city = row;
            break;
        }
        (long guildId, string guildName) = ContendersGuild(role);
        if (requestGuildId != 0)
            AttackCitiesSiteGuild[session.ActorId] = requestGuildId;
        bool enemyCity = requestGuildId != 0 && requestGuildId != guildId;
        string ownerName = enemyCity ? "跨服行会" : guildName;
        UIMessage.SendLogger($"攻城夺宝：41/4 据点请求 guild={requestGuildId} city={cityId} 命中城={city?.Id ?? 0} 据点数={city?.Sites.Count ?? 0}");
        using GameByteWriter writer = new();
        writer.Double(requestGuildId != 0 ? requestGuildId : guildId);
        writer.Int(city?.Id ?? 0);
        writer.Int(city?.Sites.Count ?? 0);
        foreach (int siteId in city?.Sites ?? [])
        {
            JsonElement site = AttackCitiesHelper.SiteRow(config, siteId);
            int monsterId = AttackCitiesHelper.Int(site, "monsterId", 0);
            int stars = AttackCitiesHelper.RemainingStars(role, config, city?.Id ?? 0, siteId);
            // 战神/守卫位显示占领行会名；怪物位显示怪物名。
            string name = monsterId > 0 ? AttackCitiesHelper.MonsterName(config, monsterId) : ownerName;
            // atkTime 在怪物位是"已打掉的进度"（面板按 (count-atkTime)/count 显示百分比），
            // 给 0 表示满血；玩家位给 0 即可。
            writer.Int(siteId);
            writer.Int(stars);
            writer.Int(0);
            writer.Int(0);
            writer.Int(0);
            writer.Int(0);
            writer.Int(0);
            writer.Double(0);
            writer.String(name);
            // atkName 是"击破者"，已击破（剩余星数 <= killStar）的据点填真实角色名，
            // 否则客户端会显示占位文案"玩家名字七个字"。
            writer.String(stars <= IntConfig("GuildAtkDefBaseConfig", "killStar", 2) ? role.Name : string.Empty);
        }
        // 据点宝箱跟城池宝箱是两套：这里的宝箱是地图上的"据点宝箱"，
        // 领取状态另用 ac:sbox 键，不能被城池宝箱（ac:city）的领取状态带偏。
        string boxKey = AttackCitiesHelper.SiteBoxKeyPrefix + (city?.Id ?? 0).ToString(CultureInfo.InvariantCulture) +
            ":" + AttackCitiesHelper.Today();
        bool claimed = role.Game.Counters.GetValueOrDefault(boxKey) != 0;
        List<int> boxIds = city is null ? [] : AttackCitiesHelper.BoxIds(config, city.Value.Id);
        writer.Int(boxIds.Count);
        foreach (int boxId in boxIds)
        {
            writer.Int(boxId);
            writer.Int(claimed ? 1 : 0);
            if (claimed)
                writer.Double(role.ActorId);
        }
        await SendAsync(session, AttackCitiesHelper.SystemId, 4, writer.ToArray());
    }

    /// <summary>41/5 挑战：正文是 ints(城池号, 据点号, ...)，直接按配置结算胜负与发奖。</summary>
    /// <param name="session">当前会话。</param><param name="body">41/5 正文。</param>
    /// <returns>结算与回推完成的任务。</returns>
    private async Task AttackCitiesChallengeAsync(ClientSession session, byte[] body)
    {
        int cityId = body.Length >= 4 ? BinaryPrimitives.ReadInt32LittleEndian(body) : 0;
        int siteId = body.Length >= 8 ? BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4)) : 0;
        if (cityId <= 0 || siteId <= 0)
            return;
        RoleInfo role = roles.Get(session);
        // 进攻次数上限按当天累计消耗算，超了就拒绝（客户端自己的倒计时不可靠）。
        string atkKey = AttackCitiesHelper.AtkKeyPrefix + AttackCitiesHelper.Today();
        int atkLimit = IntConfig("GuildAtkDefBaseConfig", "atkCount", 3);
        int atkUsed = (int)role.Game.Counters.GetValueOrDefault(atkKey);
        if (atkLimit > 0 && atkUsed >= atkLimit)
        {
            UIMessage.SendLogger($"攻城夺宝：{role.Name} 进攻次数已用尽 {atkUsed}/{atkLimit}，拒绝挑战城池 {cityId} 据点 {siteId}。");
            return;
        }
        int remain = AttackCitiesHelper.RemainingStars(role, config, cityId, siteId);
        JsonElement site = AttackCitiesHelper.SiteRow(config, siteId);
        List<RewardInfo> rewards = remain > 0
            ? AttackCitiesHelper.Rewards(site, "award")
            : AttackCitiesHelper.Rewards(site, "failAward");
        bool win = remain > 0;
        // 一次进攻直接打穿一个据点：私服不做多星车轮战，打完就归零，
        // 否则每个据点要连打两三次才计入"已攻破"。
        await CommitGameplayAsync(session, candidate =>
        {
            if (win)
                candidate.Game.Counters[AttackCitiesHelper.StarKey(cityId, siteId)] = 0;
            candidate.Game.Counters[atkKey] = candidate.Game.Counters.GetValueOrDefault(atkKey) + 1;
            if (rewards.Count != 0)
                RewardHelper.Apply(candidate, config, rewards);
        });
        RoleInfo after = roles.Get(session);
        UIMessage.SendLogger($"攻城夺宝：{after.Name} 挑战城池 {cityId} 据点 {siteId}，" +
            $"{(win ? "胜利" : "失败")} {rewards.Count} 项奖励，今日已用 {atkUsed + 1}/{atkLimit} 次。");
        await SendAttackCitiesResultAsync(session, win, rewards);
        // 全图据点全部攻破 → 补发一次"胜利奖励"并弹结算窗。
        List<RewardInfo> winRewards = await GrantAttackCitiesAllBrokenAsync(session);
        if (winRewards.Count != 0)
            await SendAttackCitiesResultAsync(session, true, winRewards);
        await SendAttackCitiesSiteAsync(session, BuildCityBody(cityId, AttackCitiesSiteGuild.GetValueOrDefault(session.ActorId)));
        await SendAttackCitiesCityAsync(session, []);
        await SendAttackCitiesStateAsync(session, [], true);
    }

    /// <summary>六座城的玩家位据点全部攻破时，发一次活动胜利奖励（每天一次）。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>本次实际发放的奖励；未全破或已领过返回空列表。</returns>
    private async Task<List<RewardInfo>> GrantAttackCitiesAllBrokenAsync(ClientSession session)
    {
        RoleInfo role = roles.Get(session);
        int killStar = IntConfig("GuildAtkDefBaseConfig", "killStar", 2);
        foreach (AttackCitiesHelper.CityRow city in AttackCitiesHelper.Cities(config))
            foreach (int siteId in city.Sites)
            {
                JsonElement site = AttackCitiesHelper.SiteRow(config, siteId);
                if (AttackCitiesHelper.Int(site, "flag", 1) == 2)
                    continue;
                if (AttackCitiesHelper.RemainingStars(role, config, city.Id, siteId) > killStar)
                    return [];
            }
        string winKey = AttackCitiesHelper.WinKeyPrefix + AttackCitiesHelper.Today();
        if (role.Game.Counters.GetValueOrDefault(winKey) != 0)
            return [];
        List<RewardInfo> rewards = AttackCitiesHelper.Rewards(config.Table("GuildAtkDefBaseConfig"), "winReward");
        await CommitGameplayAsync(session, candidate =>
        {
            candidate.Game.Counters[winKey] = 1;
            if (rewards.Count != 0)
                RewardHelper.Apply(candidate, config, rewards);
        });
        UIMessage.SendLogger($"攻城夺宝：{role.Name} 攻破全部城池，结算胜利奖励 {rewards.Count} 项。");
        return rewards;
    }

    /// <summary>拼一份只有城池号的最小 41/4 正文，用于结算后刷新据点列表。</summary>
    /// <param name="cityId">城池编号。</param>
    /// <param name="guildId">据点面板当前查看的行会号（客户端要比对它才刷新）。</param>
    /// <returns>12 字节小端正文。</returns>
    private static byte[] BuildCityBody(int cityId, long guildId = 0)
    {
        byte[] body = new byte[12];
        BinaryPrimitives.WriteInt64LittleEndian(body, BitConverter.DoubleToInt64Bits(guildId));
        BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(8), cityId);
        return body;
    }

    /// <summary>41/8 战斗结果：ints(5) + 提示字符串 + 名次变化 + 奖励列表。</summary>
    /// <param name="session">当前会话。</param><param name="win">是否胜利。</param><param name="rewards">奖励。</param>
    /// <returns>发送完成的任务。</returns>
    private Task SendAttackCitiesResultAsync(ClientSession session, bool win, List<RewardInfo> rewards)
    {
        using GameByteWriter writer = new();
        writer.Int(0);
        writer.Int(0);
        writer.Int(win ? 1 : 0);
        writer.Int(0);
        // isPK=0：非跨服匹配，结果窗走普通胜负样式。
        writer.Int(0);
        writer.String(string.Empty);
        writer.Int(0);
        writer.Int(rewards.Count);
        foreach (RewardInfo reward in rewards)
        {
            writer.Int(reward.Type);
            writer.Int(reward.Id);
            writer.Int((int)reward.Count);
        }
        return SendAsync(session, AttackCitiesHelper.SystemId, 8, writer.ToArray());
    }

    /// <summary>41/9 宝箱：本服直接按城池奖励发一次（当日一次）。</summary>
    /// <param name="session">当前会话。</param><param name="body">41/9 正文（城池号, 宝箱号）。</param>
    /// <returns>发奖与回推完成的任务。</returns>
    private async Task AttackCitiesTreasuryAsync(ClientSession session, byte[] body)
    {
        int cityId = body.Length >= 4 ? BinaryPrimitives.ReadInt32LittleEndian(body) : 0;
        if (cityId <= 0)
            return;
        await GrantAttackCitiesAsync(session, AttackCitiesHelper.SiteBoxKeyPrefix +
            cityId.ToString(CultureInfo.InvariantCulture) + ":" + AttackCitiesHelper.Today(),
            AttackCitiesHelper.Rewards(CityRow(cityId), "cityRewards"), "据点宝箱");
        await SendAttackCitiesCityAsync(session, []);
    }

    /// <summary>41/11 报名：当日一次，发报名奖励。</summary>
    /// <param name="session">当前会话。</param><param name="body">空正文。</param>
    /// <returns>发奖与状态回推完成的任务。</returns>
    private async Task AttackCitiesSignAsync(ClientSession session, byte[] body)
    {
        await GrantAttackCitiesAsync(session, AttackCitiesHelper.SignKeyPrefix + AttackCitiesHelper.Today(),
            AttackCitiesHelper.Rewards(config.Table("GuildAtkDefBaseConfig"), "signUpReward"), "报名");
        await SendAttackCitiesStateAsync(session, []);
    }

    /// <summary>41/13 城池奖励：正文是城池号，当日一次。</summary>
    /// <param name="session">当前会话。</param><param name="body">41/13 正文。</param>
    /// <returns>发奖与回推完成的任务。</returns>
    private async Task AttackCitiesCityRewardAsync(ClientSession session, byte[] body)
    {
        int cityId = body.Length >= 4 ? BinaryPrimitives.ReadInt32LittleEndian(body) : 0;
        if (cityId <= 0)
            return;
        await GrantAttackCitiesAsync(session, AttackCitiesHelper.CityKeyPrefix + cityId.ToString(CultureInfo.InvariantCulture) +
            ":" + AttackCitiesHelper.Today(), AttackCitiesHelper.Rewards(CityRow(cityId), "cityRewards"), "城池奖励");
        await SendAttackCitiesCityAsync(session, []);
    }

    /// <summary>最近的战绩：本服没有跨服对手，回一份空战绩避免面板停在旧数据。</summary>
    /// <param name="session">当前会话。</param><param name="body">空正文。</param>
    /// <returns>发送完成的任务。</returns>
    private Task SendAttackCitiesLastAsync(ClientSession session, byte[] body)
    {
        (long guildId, string guildName) = ContendersGuild(roles.Get(session));
        using GameByteWriter writer = new();
        writer.String(string.Empty);
        writer.Int(0);
        writer.String(guildName);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        return SendAsync(session, AttackCitiesHelper.SystemId, 1, writer.ToArray());
    }

    /// <summary>战报：空表。</summary>
    /// <param name="session">当前会话。</param><param name="body">空正文。</param>
    /// <returns>发送完成的任务。</returns>
    private Task SendAttackCitiesReportAsync(ClientSession session, byte[] body) =>
        SendAsync(session, AttackCitiesHelper.SystemId, 2, CrossPlayHelper.Ints(0));

    /// <summary>按当日键发一次奖励，已领过直接跳过。</summary>
    /// <param name="session">当前会话。</param><param name="key">领取键。</param>
    /// <param name="rewards">奖励。</param><param name="label">日志标签。</param>
    /// <returns>提交完成的任务。</returns>
    private async Task GrantAttackCitiesAsync(ClientSession session, string key, List<RewardInfo> rewards, string label)
    {
        if (roles.Get(session).Game.Counters.GetValueOrDefault(key) != 0 || rewards.Count == 0)
            return;
        RoleInfo role = await CommitGameplayAsync(session, candidate =>
        {
            candidate.Game.Counters[key] = 1;
            RewardHelper.Apply(candidate, config, rewards);
        });
        UIMessage.SendLogger($"攻城夺宝：{role.Name} 领取{label}，共 {rewards.Count} 项。");
    }

    /// <summary>取某座城的配置行。</summary>
    /// <param name="cityId">城池编号。</param>
    /// <returns>配置行。</returns>
    private JsonElement CityRow(int cityId)
    {
        JsonElement table = config.Table("GuildAtkDefCityConfig");
        return table.ValueKind == JsonValueKind.Object &&
               table.TryGetProperty(cityId.ToString(CultureInfo.InvariantCulture), out JsonElement row)
            ? row
            : default;
    }

    /// <summary>读基础表里的整数字段。</summary>
    /// <param name="table">表名。</param><param name="name">字段名。</param><param name="fallback">默认值。</param>
    /// <returns>字段值。</returns>
    private int IntConfig(string table, string name, int fallback) =>
        AttackCitiesHelper.Int(config.Table(table), name, fallback);
}
