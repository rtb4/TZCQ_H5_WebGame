using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 星空古路（客户端 StarrySys，系统号 142 = PackageID.Starry）的星域列表、个人次数、探索与领奖。
/// 客户端协议依据 9589ea2b96...js 内的 pbjs 定义：
/// s2cAllRealmInfo field1 repeated starlitTrailRealmProto；
/// s2cStarlitRoleInfo field1 count / 2 time / 3 realmType / 4 rallyCd / 5 repeated keyValueProto；
/// s2cRealmInfo field1 starlitTrailRealmProto；c2sReqExploreRealm field1 index / 2 isUseItem；
/// c2sReqGetRealmReward 无字段；s2cRealmRewardInfo field1 realmType / 2 rewardType /
/// 3 repeated rewardProto / 4 repeated starlitTrailRealmLogProto。
/// 客户端 StarryPanel 只用 realmType 判定“有奖励可领”，点称号栏就发 142/7。
/// </summary>
public sealed partial class NetworkEngine
{
    /// <summary>绑定星空古路的星域列表、个人状态、探索、领奖与协助列表。</summary>
    private void RegisterStarryTrailHandlers()
    {
        RegisterBinary(StarryTrailHelper.SystemId, 1, SendStarryRealmsAsync);
        RegisterBinary(StarryTrailHelper.SystemId, 3, SendStarryRoleAsync);
        RegisterBinary(StarryTrailHelper.SystemId, 4, ExploreStarryRealmAsync);
        // 142/7 是面板称号栏（有奖励可领时）与领奖窗口发出的 c2sReqGetRealmReward。
        // 不注册时客户端收不到 s2cRealmRewardInfo，StarryGetRewardWin 永远打不开，表现为“点领奖没反应”。
        RegisterBinary(StarryTrailHelper.SystemId, 7, ClaimStarryRewardAsync);
        // 10 是协助申请列表（登录后持有星域时客户端会主动拉一次），没有真实求助关系时回空列表。
        RegisterBinary(StarryTrailHelper.SystemId, 10,
            (session, _) => SendAsync(session, StarryTrailHelper.SystemId, 10, []));
        // 13/14/15/16 是秘境/掉落/全服/个人记录，面板历史事件与掉落详情直接读；
        // 不注册时点这两个按钮发出的包被丢弃，界面只表现为“点了没反应”。
        // 本地没有历史采集，统一回空数组，客户端 postXxxLog 收到空列表后会正常收口。
        RegisterBinary(StarryTrailHelper.SystemId, 13,
            (session, _) => SendAsync(session, StarryTrailHelper.SystemId, 13, []));
        RegisterBinary(StarryTrailHelper.SystemId, 14,
            (session, _) => SendAsync(session, StarryTrailHelper.SystemId, 14, []));
        RegisterBinary(StarryTrailHelper.SystemId, 15,
            (session, _) => SendAsync(session, StarryTrailHelper.SystemId, 15, []));
        RegisterBinary(StarryTrailHelper.SystemId, 16,
            (session, _) => SendAsync(session, StarryTrailHelper.SystemId, 16, []));
    }

    /// <summary>
    /// 登录补推星空古路的星域列表与个人次数。
    /// 客户端 StarrySys 只 regPb、从不主动请求 142/1 和 142/3，
    /// 服务端不发就是 starryList 为空、count 为 0：面板显示 13 个空槽位加“剩余次数 0/5、休整中”。
    /// </summary>
    /// <param name="session">当前会话。</param><param name="role">权威角色。</param>
    /// <returns>142/1 与 142/3 发送完成的任务。</returns>
    private async Task SendStarryStateAsync(ClientSession session, RoleInfo role)
    {
        await SendStarryRealmsAsync(session, []);
        await SendStarryRoleAsync(session, []);
    }

    /// <summary>下发 13 个星域节点，避免面板出现整排空槽位。</summary>
    /// <param name="session">当前会话。</param><param name="body">客户端正文，未使用。</param>
    /// <returns>142/1 发送完成的任务。</returns>
    private Task SendStarryRealmsAsync(ClientSession session, byte[] body)
    {
        RoleInfo role = roles.Get(session);
        return SendAsync(session, StarryTrailHelper.SystemId, 1, PacketHelper.Write(output =>
        {
            foreach (int index in StarryTrailHelper.Nodes(config))
                PacketHelper.Nested(output, 1, StarryTrailHelper.NodeBody(role, config, index));
        }));
    }

    /// <summary>下发个人剩余次数、恢复相关时间与当前可领奖的星域。</summary>
    /// <param name="session">当前会话。</param><param name="body">客户端正文，未使用。</param>
    /// <returns>142/3 发送完成的任务。</returns>
    private Task SendStarryRoleAsync(ClientSession session, byte[] body)
    {
        RoleInfo role = roles.Get(session);
        (int left, int realmType, int rallyCd) = StarryTrailHelper.State(role, config);
        return SendAsync(session, StarryTrailHelper.SystemId, 3, PacketHelper.Write(output =>
        {
            PacketHelper.Int(output, 1, left);
            PacketHelper.Int(output, 2, 0);
            PacketHelper.Int(output, 3, realmType);
            PacketHelper.Int(output, 4, rallyCd);
        }));
    }

    /// <summary>
    /// 处理一次星域探索：核对次数、登记本次星域与结束时刻，奖励改由 142/7 领取。
    /// 注意鸿蒙祖地（realmType 4）的 costCount 配置为 0，即“不消耗探索次数”，
    /// 过去用 cost &lt;= 0 直接抛“该星域暂不支持探索”，把这一档星域整条堵死。
    /// </summary>
    /// <param name="session">当前会话。</param><param name="body">c2sReqExploreRealm 正文。</param>
    /// <returns>142/4 处理完成的任务。</returns>
    private async Task ExploreStarryRealmAsync(ClientSession session, byte[] body)
    {
        Dictionary<int, object> fields = PacketHelper.Read(body);
        int index = PacketHelper.Int(fields, 1);
        // isUseItem=1 表示勾选「幻境星引」，把枯寂荒原演化为太初幻境（cfgType=3）。
        int useItem = PacketHelper.Int(fields, 2);
        if (!StarryTrailHelper.Nodes(config).Contains(index))
            throw new GameplayException("星域编号无效。");
        RoleInfo before = roles.Get(session);
        int realmType = useItem != 0
            ? StarryTrailHelper.GuideRealm(config) : StarryTrailHelper.RealmType(index);
        if (!StarryTrailHelper.Configured(config, realmType))
            throw new GameplayException("该星域暂不支持探索。");
        int cost = StarryTrailHelper.Cost(config, realmType);
        (int left, int pending, _) = StarryTrailHelper.State(before, config);
        if (pending > 0)
            throw new GameplayException("上一次探索的奖励尚未领取。");
        if (cost > 0 && left < cost)
            throw new GameplayException("今日探索次数不足。");
        int guideItem = StarryTrailHelper.GuideItemId(config);
        if (useItem != 0 && RewardHelper.Available(before, config, guideItem) < 1)
            throw new GameplayException("幻境星引数量不足。");
        int endTime = StarryTrailHelper.EndTime(config, realmType);
        RoleInfo after = await CommitGameplayAsync(session, candidate =>
        {
            if (useItem != 0)
                RewardHelper.Consume(candidate, config, [new RewardInfo(1, guideItem, 1)]);
            StarryTrailHelper.Consume(candidate, cost);
            StarryTrailHelper.Remember(candidate, index, realmType, endTime);
        });
        await SendItemChangesAsync(session, before, after);
        await SendAsync(session, StarryTrailHelper.SystemId, 2, PacketHelper.Write(output =>
            PacketHelper.Nested(output, 1, StarryTrailHelper.NodeBody(after, config, index))));
        // 领奖状态由 realmType 承载，探索成功后必须补一次 142/3，称号栏才会变成“可领奖”。
        await SendStarryRoleAsync(session, []);
    }

    /// <summary>领取上一次探索的星域奖励，并用 s2cRealmRewardInfo 打开领奖窗口。</summary>
    /// <param name="session">当前会话。</param><param name="body">c2sReqGetRealmReward 正文，无字段。</param>
    /// <returns>142/7 处理完成的任务。</returns>
    private async Task ClaimStarryRewardAsync(ClientSession session, byte[] body)
    {
        RoleInfo before = roles.Get(session);
        if (!StarryTrailHelper.Pending(before, out int realmType, out int index))
            throw new GameplayException("当前没有可领取的星域奖励。");
        RewardInfo[] rewards = StarryTrailHelper.RollRewards(config, realmType);
        if (rewards.Length == 0)
            throw new GameplayException("该星域奖励尚未配置。");
        RoleInfo after = await CommitGameplayAsync(session, candidate =>
        {
            StarryTrailHelper.ClearPending(candidate, index);
            RewardHelper.Apply(candidate, config, rewards);
        });
        await SendItemChangesAsync(session, before, after);
        await SendAsync(session, StarryTrailHelper.SystemId, 7, PacketHelper.Write(output =>
        {
            PacketHelper.Int(output, 1, realmType);
            PacketHelper.Int(output, 2, 0);
            foreach (RewardInfo reward in rewards)
                PacketHelper.Nested(output, 3, RewardBody(reward));
        }));
        await SendStarryRoleAsync(session, []);
    }
}

/// <summary>星空古路的配置读取、次数事实与奖励抽取。</summary>
internal static class StarryTrailHelper
{
    /// <summary>PackageID.Starry。</summary>
    internal const byte SystemId = 142;

    private const string DayKey = "starry:day";
    private const string UsedKey = "starry:used";
    private const string PendingRealmKey = "starry:pending:realm";
    private const string PendingIndexKey = "starry:pending:index";
    private const string NodeKeyPrefix = "starry:node:";
    private const string GuideDayKey = "starry:guide:day";
    private const string GuideDefaultItem = "450113";

    /// <summary>星域节点编号 1..realmCount（13）。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>可探索的节点编号。</returns>
    internal static int[] Nodes(GameConfig config) =>
        Enumerable.Range(1, Math.Max(1, Number(config.Table("StarlitTrailBaseConfig"), "realmCount", 13))).ToArray();

    /// <summary>节点所属星域类型；四个星域均分十三个节点。</summary>
    /// <param name="index">节点编号。</param>
    /// <returns>1~4 的星域类型。</returns>
    internal static int RealmType(int index) => Math.Clamp(1 + (index - 1) * 4 / 13, 1, 4);

    /// <summary>幻境星引演化的星域类型（StarlitTrailBaseConfig.cfgType）。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>勾选星引后探索的星域类型。</returns>
    internal static int GuideRealm(GameConfig config) =>
        Math.Clamp(Number(config.Table("StarlitTrailBaseConfig"), "cfgType", 3), 1, 13);

    /// <summary>幻境星引道具编号（StarlitTrailBaseConfig.itemId）。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>星引道具编号。</returns>
    internal static int GuideItemId(GameConfig config) =>
        Number(config.Table("StarlitTrailBaseConfig"), "itemId", int.Parse(GuideDefaultItem, CultureInfo.InvariantCulture));

    /// <summary>每日探索次数上限（StarlitTrailBaseConfig.maxCount）。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>上限次数。</returns>
    internal static int DailyLimit(GameConfig config) =>
        Math.Max(0, Number(config.Table("StarlitTrailBaseConfig"), "maxCount", 5));

    /// <summary>单次探索消耗次数（StarlitTrailRealmConfig.costCount）；0 表示该档不消耗次数。</summary>
    /// <param name="config">固定客户端配置。</param><param name="realmType">星域类型。</param>
    /// <returns>消耗次数，无配置时为零。</returns>
    internal static int Cost(GameConfig config, int realmType) =>
        Realm(config, realmType) is JsonElement realm ? Math.Max(0, Number(realm, "costCount", 0)) : 0;

    /// <summary>判断该星域类型是否真的有配置条目。</summary>
    /// <param name="config">固定客户端配置。</param><param name="realmType">星域类型。</param>
    /// <returns>配置存在时为真。</returns>
    internal static bool Configured(GameConfig config, int realmType) => Realm(config, realmType) is not null;

    /// <summary>读取今日剩余次数与当前可领奖的星域。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定客户端配置。</param>
    /// <returns>剩余次数、可领奖星域类型（0 表示没有待领）、集结冷却。</returns>
    internal static (int Left, int RealmType, int RallyCd) State(RoleInfo role, GameConfig config)
    {
        int today = ItemUseCountHelper.CurrentDay();
        int used = role.Game.Counters.GetValueOrDefault(DayKey) == today
            ? Math.Max(0, role.Game.Counters.GetValueOrDefault(UsedKey)) : 0;
        int realmType = Math.Clamp(role.Game.Counters.GetValueOrDefault(PendingRealmKey), 0, 13);
        return (Math.Max(0, DailyLimit(config) - used), realmType, 0);
    }

    /// <summary>读取待领取的星域与节点；没有待领时返回假。</summary>
    /// <param name="role">角色事实。</param><param name="realmType">待领取星域类型。</param>
    /// <param name="index">待领取节点编号。</param><returns>存在待领取奖励时为真。</returns>
    internal static bool Pending(RoleInfo role, out int realmType, out int index)
    {
        realmType = Math.Clamp(role.Game.Counters.GetValueOrDefault(PendingRealmKey), 0, 13);
        index = Math.Max(0, role.Game.Counters.GetValueOrDefault(PendingIndexKey));
        return realmType > 0 && index > 0;
    }

    /// <summary>扣除探索次数并登记当日事实。</summary>
    /// <param name="role">事务内的角色候选。</param><param name="cost">本次消耗次数。</param>
    internal static void Consume(RoleInfo role, int cost)
    {
        int today = ItemUseCountHelper.CurrentDay();
        int used = role.Game.Counters.GetValueOrDefault(DayKey) == today
            ? Math.Max(0, role.Game.Counters.GetValueOrDefault(UsedKey)) : 0;
        role.Game.Counters[DayKey] = today;
        role.Game.Counters[UsedKey] = used + Math.Max(0, cost);
    }

    /// <summary>登记本次探索的节点、星域与结束时刻；奖励在领奖时结算。</summary>
    /// <param name="role">事务内的角色候选。</param><param name="index">节点编号。</param>
    /// <param name="realmType">星域类型。</param><param name="endTime">结束时刻（Unix 秒）。</param>
    internal static void Remember(RoleInfo role, int index, int realmType, int endTime)
    {
        role.Game.Counters[PendingRealmKey] = realmType;
        role.Game.Counters[PendingIndexKey] = index;
        role.Game.Counters[$"{NodeKeyPrefix}{index}"] = endTime;
    }

    /// <summary>领奖后清空待领取事实与该节点的探索时刻。</summary>
    /// <param name="role">事务内的角色候选。</param><param name="index">已结算的节点编号。</param>
    internal static void ClearPending(RoleInfo role, int index)
    {
        role.Game.Counters[PendingRealmKey] = 0;
        role.Game.Counters[PendingIndexKey] = 0;
        role.Game.Counters.Remove($"{NodeKeyPrefix}{index}");
    }

    /// <summary>
    /// 幻境星引在官服的唯一产出是「每日必买」（GainItemConfig[2243] → 活动 2404），本服那条是真实付费档，
    /// 测试环境拿不到；星引断供时 StarryInvadeWin 的勾选框会整块隐藏（checkBox.visible=拥有量&gt;0），
    /// 玩家表现为“幻境星引的专属星域点不动”。这里改为每天登录补 1 张，用日键防重、跨天自然恢复供给。
    /// </summary>
    /// <param name="role">事务内的角色候选。</param><param name="config">固定客户端配置。</param>
    /// <returns>本次补发的星引数量，当日已发过时为 0。</returns>
    internal static int EnsureGuide(RoleInfo role, GameConfig config)
    {
        int today = int.Parse(DateTime.UtcNow.AddHours(8).ToString("yyyyMMdd", CultureInfo.InvariantCulture),
            CultureInfo.InvariantCulture);
        if (role.Game.Counters.GetValueOrDefault(GuideDayKey) == today)
            return 0;
        // 背包满时不能抛异常：登录补发属于附加福利，抛出去会整次入场失败（“背包空间不足”卡登录）。
        // 放不下就今天先跳过，不写日键，玩家清包后下次登录或跨天再补。
        int itemId = GuideItemId(config);
        if (!BagHelper.CanReceive(role, config, new ItemInfo { ItemId = itemId, Count = 1 }, 1))
        {
            UIMessage.SendLogger($"星空古路：背包已满，幻境星引今日补发延后。");
            return 0;
        }
        RewardHelper.Apply(role, config, [new RewardInfo(1, itemId, 1)]);
        role.Game.Counters[GuideDayKey] = today;
        return 1;
    }

    /// <summary>
    /// 按配置的持续时长换算结束时刻。
    /// </summary>
    /// <param name="config">固定客户端配置。</param><param name="realmType">星域类型。</param>
    /// <returns>Unix 秒结束时刻。</returns>
    internal static int EndTime(GameConfig config, int realmType)
    {
        int seconds = Realm(config, realmType) is JsonElement realm
            ? Math.Max(60, Number(realm, "takeTime", 1800)) : 1800;
        return checked((int)DateTimeOffset.UtcNow.ToUnixTimeSeconds() + seconds);
    }

    /// <summary>
    /// 抽取该星域的探索奖励。原实现固定读取 explorerAward["0"]，四个星域共用同一池，
    /// 结果永远只出青苍3阶（450003/450052），4阶与星髓完全看不到。现按星域档位取池：
    /// realmType 1~4 依次取第 0~3 档。另外青苍系星纹（450000+家族*10+阶，家族 0=青苍 1=潮汐
    /// 2=玄夜 3=坤岳 4=恒时）原配置只有青苍一个家族，其余四族在整包里没有任何产出点，
    /// 这里按同阶随机换家族，让五个家族的星纹都有机会出。
    /// </summary>
    /// <param name="config">固定客户端配置。</param><param name="realmType">星域类型。</param>
    /// <returns>可直接交给 RewardHelper 的奖励列表。</returns>
    internal static RewardInfo[] RollRewards(GameConfig config, int realmType)
    {
        if (Realm(config, realmType) is not JsonElement realm ||
            !realm.TryGetProperty("explorerAward", out JsonElement award) ||
            award.ValueKind != JsonValueKind.Object)
            return [];
        string tier = Math.Clamp(realmType - 1, 0, 4).ToString(CultureInfo.InvariantCulture);
        JsonElement group = award.TryGetProperty(tier, out JsonElement graded) ? graded :
            award.TryGetProperty("0", out JsonElement zero) ? zero :
            award.EnumerateObject().Select(entry => entry.Value).FirstOrDefault();
        if (group.ValueKind != JsonValueKind.Array || group.GetArrayLength() == 0)
            return [];
        List<RewardInfo> rewards = [];
        int picks = Math.Min(2, group.GetArrayLength());
        for (int take = 0; take < picks; take++)
        {
            JsonElement item = group[Random.Shared.Next(group.GetArrayLength())];
            if (!item.TryGetProperty("type", out JsonElement type) || !type.TryInt32(out int kind) ||
                !item.TryGetProperty("id", out JsonElement id) || !id.TryInt32(out int itemId) ||
                !item.TryGetProperty("count", out JsonElement count) || !count.TryInt32(out int amount) ||
                amount is < 1 or > 1000)
                continue;
            rewards.Add(new RewardInfo(kind, VaryStarPattern(itemId), amount));
        }
        return [.. rewards];
    }

    /// <summary>青苍系星纹按同阶随机换到五个家族之一，非青苍星纹原样返回。</summary>
    /// <param name="itemId">配置里的奖励编号。</param><returns>换家族后的奖励编号。</returns>
    private static int VaryStarPattern(int itemId)
    {
        int offset = itemId - 450000;
        if (offset is < 3 or > 45)
            return itemId;
        int family = offset / 10, grade = offset % 10;
        if (family != 0 || grade is < 3 or > 5)
            return itemId;
        return 450000 + Random.Shared.Next(0, 5) * 10 + grade;
    }

    /// <summary>编码一个 starlitTrailRealmProto；九项必填字段全部显式写入。</summary>
    /// <param name="role">角色事实，用于回填归属。</param><param name="config">固定客户端配置。</param>
    /// <param name="index">节点编号。</param>
    /// <returns>嵌套消息正文。</returns>
    internal static byte[] NodeBody(RoleInfo role, GameConfig config, int index)
    {
        int realmType = RealmType(index);
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        int stored = role.Game.Counters.GetValueOrDefault($"{NodeKeyPrefix}{index}");
        int endTime = stored > now ? stored : 0;
        // 客户端 StarryInvadeWin.updateView 只看 info.flushTime：>0 就把「开始探索」按钮整块隐藏、
        // 换成“距下次刷新”倒计时，于是点进任何星域都表现为“无法探索”。官服 flushTime 只在星域
        // 处于刷新冷却（被探索完等下一次刷新）时才有值，空闲星域恒为 0；本服不设冷却，必须发 0。
        int flushTime = 0;
        return PacketHelper.Write(output =>
        {
            PacketHelper.Int(output, 1, index);
            PacketHelper.Int(output, 2, realmType);
            PacketHelper.Int(output, 3, endTime);
            PacketHelper.Int(output, 4, flushTime);
            PacketHelper.Int(output, 5, 0);
            PacketHelper.Nested(output, 6, OwnerBody());
            PacketHelper.Int(output, 8, 0);
            PacketHelper.Int(output, 9, 0);
        });
    }

    /// <summary>编码无人占领的归属对象；九个必填字段全部显式写入零值。</summary>
    /// <returns>starlitTrailRealmRoleProto 正文。</returns>
    private static byte[] OwnerBody() => PacketHelper.Write(output =>
    {
        PacketHelper.Double(output, 1, 0);
        PacketHelper.Int(output, 2, 0);
        PacketHelper.Text(output, 3, string.Empty);
        PacketHelper.Text(output, 4, string.Empty);
        PacketHelper.Double(output, 5, 0);
        PacketHelper.Int(output, 6, 0);
        PacketHelper.Int(output, 7, 0);
        PacketHelper.Int(output, 8, 0);
        PacketHelper.Int(output, 9, 0);
    });

    /// <summary>读取星域配置条目。</summary>
    /// <param name="config">固定客户端配置。</param><param name="realmType">星域类型。</param>
    /// <returns>配置条目；缺失时为空。</returns>
    private static JsonElement? Realm(GameConfig config, int realmType)
    {
        JsonElement table = config.Table("StarlitTrailRealmConfig");
        return table.ValueKind == JsonValueKind.Object &&
            table.TryGetProperty(realmType.ToString(CultureInfo.InvariantCulture), out JsonElement realm) &&
            realm.ValueKind == JsonValueKind.Object ? realm : null;
    }

    /// <summary>读取对象字段中的整数。</summary>
    /// <param name="entry">配置对象。</param><param name="field">字段名。</param><param name="fallback">缺失默认值。</param>
    /// <returns>整数配置值。</returns>
    private static int Number(JsonElement entry, string field, int fallback) =>
        entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty(field, out JsonElement value) &&
        value.TryInt32(out int number) ? number : fallback;
}
