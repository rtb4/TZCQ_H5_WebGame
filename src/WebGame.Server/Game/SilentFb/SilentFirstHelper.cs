using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using WebGame.Server.SilentFbProtocol;

namespace WebGame.Server;

/// <summary>
/// 沉默首爆（SilentFirst，PackageID.SilentFb=61，主包 109031 SilenceFirstCC / 230294 SilenceFirstTipsWin /
/// 728947 SilencePersonalFirstPanel / 38341 SilenceServerFirstPanel / 756147 SilenceFreeloadGoldPanel /
/// 804489 SilenceFreeloadGoldItem）：
/// 击杀怪物掉落首爆装备时登记个人首爆（每人每项一次，可领 SilentFirstConfig.rewards）与全服首爆
/// （每项前 limit=5 名，可领 SilentFirstGlobalConfig.rewards）；个人首爆装备可按 SilentFirstRecycleConfig
/// 回收换绑定黄金 270092（每项一次，累计不超过 SilentFirstBaseConfig.goldLimit=3000）。
/// 个人状态/回收次数/已用黄金额度存角色 Counters；全服首爆名单存 SilentFirstPublicInfo 公共实体。
/// </summary>
internal static class SilentFirstHelper
{
    internal const int SystemTypeId = 855;
    internal const int PackageId = SilentFbHelper.PackageId;
    internal const string PlayerPrefix = "silent-first:player:";
    internal const string RecyclePrefix = "silent-first:recycle:";
    internal const string GoldUsedKey = "silent-first:gold-used";
    internal const string RevKey = "silent-first:rev";
    internal const string TestDropEnv = "WEBGAME_SILENTFIRST_TEST_DROP";
    private static readonly ConditionalWeakTable<GameConfig, SilentFirstPublicState> publicStates = new();

    /// <summary>新宿主接入玩家前从本服数据库重新恢复全服首爆名单公共实体</summary>
    /// <param name="config">当前宿主配置</param><param name="serverId">当前服务器编号</param>
    public static void Initialize(GameConfig config, int serverId)
    {
        SilentFirstPublicState restored = new(serverId);
        publicStates.Remove(config);
        publicStates.Add(config, restored);
    }

    /// <summary>取得本宿主沉默首爆公共名单；缺少初始化直接失败</summary>
    /// <param name="config">宿主配置</param><returns>公共状态服务</returns>
    public static SilentFirstPublicState PublicState(GameConfig config) =>
        publicStates.TryGetValue(config, out SilentFirstPublicState? state) ? state :
            throw new InvalidOperationException("沉默首爆公共状态尚未初始化。");

    /// <summary>测试夹具开关：仅在测试进程显式设置 WEBGAME_SILENTFIRST_TEST_DROP（下划线分隔 itemId）时让指定首爆装备必掉，正式运行不设置</summary>
    internal static bool ForceTestDrop(GameConfig config, int itemId)
    {
        string? env = Environment.GetEnvironmentVariable(TestDropEnv);
        if (string.IsNullOrWhiteSpace(env) || !IsFirstItem(config, itemId)) return false;
        foreach (string part in env.Split('_'))
            if (int.TryParse(part.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) && id == itemId)
                return true;
        return false;
    }

    /// <summary>读取可选整数，缺失或类型不符时返回回退值</summary>
    internal static int Int(JsonElement node, string name, int fallback = 0) =>
        node.ValueKind == JsonValueKind.Object && node.TryGetProperty(name, out JsonElement value) &&
        value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number) ? number : fallback;

    /// <summary>SilentFirstBaseConfig 原始配置</summary>
    internal static JsonElement BaseConfig(GameConfig config) => config.Table("SilentFirstBaseConfig");

    /// <summary>免费黄金（绑定黄金）累计上限 SilentFirstBaseConfig.goldLimit=3000</summary>
    internal static int GoldLimit(GameConfig config) => Int(BaseConfig(config), "goldLimit", 0);

    /// <summary>免费黄金物品编号 SilentFirstBaseConfig.goldId=270092（绑定黄金）</summary>
    internal static int GoldId(GameConfig config) => Int(BaseConfig(config), "goldId", 0);

    /// <summary>SilentFirstBaseConfig.openDay=4（客户端 isSysOpen 的开服日门槛）</summary>
    internal static int OpenDay(GameConfig config) => Int(BaseConfig(config), "openDay", 0);

    /// <summary>SilentFirstBaseConfig.openMainland=10（客户端 isSysOpen 的大陆门槛）</summary>
    internal static int OpenMainland(GameConfig config) => Int(BaseConfig(config), "openMainland", 0);

    /// <summary>按表名升序读取整数配置键（仅返回可解析的正整数键）</summary>
    internal static int[] Ids(GameConfig config, string table)
    {
        JsonElement node = config.Table(table);
        if (node.ValueKind != JsonValueKind.Object) return [];
        List<int> result = [];
        foreach (JsonProperty pair in node.EnumerateObject())
            if (int.TryParse(pair.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) && id > 0 &&
                pair.Value.ValueKind == JsonValueKind.Object)
                result.Add(id);
        result.Sort();
        return result.ToArray();
    }

    /// <summary>读取配置行的奖励数组与 limit（缺失 limit 时回退 fallbackLimit）</summary>
    internal static bool TryRewards(GameConfig config, string table, int itemId,
        out int limit, out RewardInfo[] rewards, int fallbackLimit = 1)
    {
        limit = fallbackLimit;
        rewards = [];
        JsonElement root = config.Table(table);
        if (root.ValueKind != JsonValueKind.Object || itemId <= 0 ||
            !root.TryGetProperty(itemId.ToString(CultureInfo.InvariantCulture), out JsonElement row) ||
            row.ValueKind != JsonValueKind.Object)
            return false;
        limit = Int(row, "limit", fallbackLimit);
        if (!row.TryGetProperty("rewards", out JsonElement list) || list.ValueKind != JsonValueKind.Array)
            return false;
        rewards = RewardHelper.Read(list);
        return rewards.Length > 0;
    }

    /// <summary>个人首爆项配置：SilentFirstConfig[2050101..2050110].rewards</summary>
    internal static bool TryPersonal(GameConfig config, int itemId, out RewardInfo[] rewards) =>
        TryRewards(config, "SilentFirstConfig", itemId, out _, out rewards, 1);

    /// <summary>全服首爆项配置：SilentFirstGlobalConfig[2040501..2041303]（limit=5 + rewards）</summary>
    internal static bool TryGlobal(GameConfig config, int itemId, out int limit, out RewardInfo[] rewards) =>
        TryRewards(config, "SilentFirstGlobalConfig", itemId, out limit, out rewards, 5);

    /// <summary>首爆回收项配置：SilentFirstRecycleConfig[2050101..2050110]（limit=1 + 270092×N）</summary>
    internal static bool TryRecycle(GameConfig config, int itemId, out int limit, out RewardInfo[] rewards) =>
        TryRewards(config, "SilentFirstRecycleConfig", itemId, out limit, out rewards, 1);

    /// <summary>指定物品是否为个人首爆或全服首爆项（首爆装备）</summary>
    internal static bool IsFirstItem(GameConfig config, int itemId) =>
        itemId > 0 && (TryPersonal(config, itemId, out _) || TryGlobal(config, itemId, out _, out _));

    /// <summary>角色是否已开放沉默首爆系统（服务端 OpenSystems 含 855；客户端 isSysOpen 另查开服日/大陆门槛）</summary>
    internal static bool IsOpen(RoleInfo role, GameConfig config) =>
        role.Game.OpenSystems.Contains(SystemTypeId);

    /// <summary>个人首爆状态：0=未达成，1=可领取，2=已领取（Counters silent-first:player:{itemId}）</summary>
    internal static int PlayerState(RoleInfo role, int itemId) =>
        role.Game.Counters.GetValueOrDefault(PlayerPrefix + itemId.ToString(CultureInfo.InvariantCulture));

    /// <summary>首爆回收累计次数（Counters silent-first:recycle:{itemId}）</summary>
    internal static int RecycleCount(RoleInfo role, int itemId) =>
        role.Game.Counters.GetValueOrDefault(RecyclePrefix + itemId.ToString(CultureInfo.InvariantCulture));

    /// <summary>已累计兑换的免费黄金额度（S61/5 giveLeft；客户端 freeloadGold=t.giveLeft，剩余=goldLimit-已用）</summary>
    internal static int GoldUsed(RoleInfo role) => role.Game.Counters.GetValueOrDefault(GoldUsedKey);

    /// <summary>状态版本号：触发/领取/回收变更时递增，事务通知据此推送 S61/5</summary>
    internal static int Revision(RoleInfo role) => role.Game.Counters.GetValueOrDefault(RevKey);

    /// <summary>递增状态版本号，保证 NotifyGameplayAsync 识别本次首爆状态变化</summary>
    internal static void BumpRevision(RoleInfo role)
    {
        int next = role.Game.Counters.GetValueOrDefault(RevKey) + 1;
        if (next <= 0) next = 1;
        role.Game.Counters[RevKey] = next;
    }

    /// <summary>
    /// 怪物掉落首爆装备进入角色时登记：个人首爆首次获得置 1（可领），全服首爆前 limit 名加入公共名单；
    /// 仅由怪物掉落奖励路径（RewardHelper.Apply monsterDrop=true）调用，礼包/合成/普通发奖不登记。
    /// </summary>
    /// <param name="role">事务内独立候选角色</param>
    /// <param name="config">固定配置</param><param name="itemId">获得的物品编号</param>
    internal static void OnItemsGranted(RoleInfo role, GameConfig config, int itemId)
    {
        if (itemId <= 0) return;
        bool personal = TryPersonal(config, itemId, out _);
        bool global = TryGlobal(config, itemId, out int limit, out _);
        if (!personal && !global) return;
        bool changed = false;
        if (personal && PlayerState(role, itemId) == 0)
        {
            role.Game.Counters[PlayerPrefix + itemId.ToString(CultureInfo.InvariantCulture)] = 1;
            changed = true;
        }
        if (global)
        {
            SilentFirstPublicState.JoinResult joined =
                PublicState(config).EnsureMember(itemId, role.ActorId, role.Name, limit);
            if (joined.Added) changed = true;
        }
        if (changed) BumpRevision(role);
    }

    /// <summary>构造 S61/5 沉默首爆全量信息：openFlag、带玩家名单的全服项、个人状态、回收次数、已用黄金额度</summary>
    internal static s2cSilentFirstInfo Info(RoleInfo role, GameConfig config)
    {
        s2cSilentFirstInfo packet = new()
        {
            OpenFlag = IsOpen(role, config),
            GiveLeft = GoldUsed(role)
        };
        foreach (IGrouping<int, SilentFirstPublicState.GlobalMember> group in
                 PublicState(config).Snapshot().GroupBy(value => value.ItemId))
        {
            SilentFirstGlobalProto row = new() { FirstItemId = group.Key };
            foreach (SilentFirstPublicState.GlobalMember member in group)
                row.PlayerInfo.Add(new SilentFirstGlobalPlayerProto
                {
                    Aid = member.ActorId, Name = member.Name ?? "", Status = member.Status != 0
                });
            packet.SilentFirstGlobal.Add(row);
        }
        foreach (int itemId in Ids(config, "SilentFirstConfig"))
        {
            int state = PlayerState(role, itemId);
            if (state > 0) packet.Player.Add(new KeyValueProto { Key = itemId, Value = state });
        }
        foreach (int itemId in Ids(config, "SilentFirstRecycleConfig"))
        {
            int count = RecycleCount(role, itemId);
            if (count > 0) packet.Recycle.Add(new KeyValueProto { Key = itemId, Value = count });
        }
        return packet;
    }

    /// <summary>
    /// C61/6 个人首爆领奖：事务内校验 player[itemId]==1，置 2 并发放 SilentFirstConfig.rewards。
    /// </summary>
    /// <returns>本次发放的奖励</returns>
    internal static RewardInfo[] ClaimPersonal(RoleInfo candidate, GameConfig config, int itemId)
    {
        if (!TryPersonal(config, itemId, out RewardInfo[] rewards))
            throw new GameplayException("个人首爆配置不存在。");
        int state = PlayerState(candidate, itemId);
        if (state == 0) throw new GameplayException("尚未达成该个人首爆。");
        if (state == 2) throw new GameplayException("该个人首爆奖励已领取。");
        candidate.Game.Counters[PlayerPrefix + itemId.ToString(CultureInfo.InvariantCulture)] = 2;
        RewardHelper.Apply(candidate, config, rewards);
        BumpRevision(candidate);
        return rewards;
    }

    /// <summary>
    /// C61/5 全服首爆领奖：校验名次/角色/未领取后发 SilentFirstGlobalConfig.rewards，
    /// 最后在公共 Gate 内标记 status=1 并发布公共实体；公共失败抛异常使角色候选回滚。
    /// </summary>
    /// <returns>本次发放的奖励</returns>
    internal static RewardInfo[] ClaimGlobal(RoleInfo candidate, GameConfig config, int itemId, int index)
    {
        if (!TryGlobal(config, itemId, out _, out RewardInfo[] rewards))
            throw new GameplayException("全服首爆配置不存在。");
        SilentFirstPublicState store = PublicState(config);
        store.ValidateClaim(itemId, index, candidate.ActorId);
        RewardHelper.Apply(candidate, config, rewards);
        store.Claim(itemId, index, candidate.ActorId);
        BumpRevision(candidate);
        return rewards;
    }

    /// <summary>
    /// C61/7 首爆装备回收：校验配置/每项回收次数上限/累计额度/背包未穿戴装备后扣除 1 件，
    /// 累加回收次数与已用黄金额度并发放绑定黄金 270092×N（与 SilentFirstRecycleConfig.rewards 一致）。
    /// </summary>
    /// <returns>本次发放的奖励</returns>
    internal static RewardInfo[] Recycle(RoleInfo candidate, GameConfig config, int recycleItemId)
    {
        if (!TryRecycle(config, recycleItemId, out int limit, out RewardInfo[] rewards))
            throw new GameplayException("首爆回收配置不存在。");
        int used = RecycleCount(candidate, recycleItemId);
        if (used >= limit) throw new GameplayException("该首爆装备已达到回收上限。");
        int goldId = GoldId(config);
        long goldAdd = rewards.Where(value => value.Type == 1 && value.Id == goldId).Sum(value => value.Count);
        if (goldAdd <= 0) throw new GameplayException("首爆回收奖励配置无效。");
        int goldUsed = GoldUsed(candidate);
        int goldLimit = GoldLimit(config);
        if ((long)goldUsed + goldAdd > goldLimit)
            throw new GameplayException("免费黄金额度不足。");
        _ = BagHelper.ItemConfig(config, recycleItemId);
        long held = candidate.Game.Items.Where(item => item.ItemId == recycleItemId &&
                item.EquipSlot < 0 && item.BagType is 1 or 8 or 20).Sum(item => (long)item.Count);
        if (held < 1) throw new GameplayException("未持有可回收的首爆装备。");
        BagHelper.RemoveById(candidate, recycleItemId, 1);
        candidate.Game.Counters[RecyclePrefix + recycleItemId.ToString(CultureInfo.InvariantCulture)] = used + 1;
        candidate.Game.Counters[GoldUsedKey] = checked(goldUsed + (int)goldAdd);
        RewardHelper.Apply(candidate, config, rewards);
        BumpRevision(candidate);
        return rewards;
    }

    /// <summary>只读诊断：沉默首爆协议/配置/规则/限制与验证证据</summary>
    internal static object Status(GameConfig config)
    {
        object[] personal = Ids(config, "SilentFirstConfig").Select(id =>
        {
            TryPersonal(config, id, out RewardInfo[] rewards);
            return (object)new
            {
                id, rewards = rewards.Select(value => new { type = value.Type, id = value.Id, count = value.Count }).ToArray()
            };
        }).ToArray();
        object[] global = Ids(config, "SilentFirstGlobalConfig").Select(id =>
        {
            TryGlobal(config, id, out int limit, out RewardInfo[] rewards);
            return (object)new
            {
                id, limit, rewards = rewards.Select(value => new { type = value.Type, id = value.Id, count = value.Count }).ToArray()
            };
        }).ToArray();
        object[] recycle = Ids(config, "SilentFirstRecycleConfig").Select(id =>
        {
            TryRecycle(config, id, out int limit, out RewardInfo[] rewards);
            return (object)new
            {
                id, limit, rewards = rewards.Select(value => new { type = value.Type, id = value.Id, count = value.Count }).ToArray()
            };
        }).ToArray();
        return new
        {
            systemId = SystemTypeId,
            openSystemId = SystemTypeId,
            packageId = "PackageID.SilentFb",
            packageValue = PackageId,
            displayName = "沉默首爆",
            implemented = true,
            protocols = new
            {
                c2s = new[] { 2, 3, 5, 6, 7, 8 },
                s2c = new[] { 1, 3, 4, 5, 8 },
                implementedC2s = new[] { 2, 3, 5, 6, 7, 8 },
                notImplementedC2s = Array.Empty<int>(),
                implementedS2c = new[] { 1, 3, 4, 5, 8 },
                notImplementedS2c = Array.Empty<int>(),
                firstSystem = new
                {
                    c2s = new[] { 5, 6, 7 },
                    s2c = new[] { 5 },
                    note = "61/5 全服首爆领奖 C61/5{itemId,index}；61/6 个人首爆领奖 C61/6{itemId}；61/7 首爆装备回收 C61/7{recycleItemId}；S61/5{silentFirstGlobal[{firstItemId,playerInfo[{aid,name,status}]}],player,recycle,giveLeft}；playerInfo.status=true 表示可领取（未领取），领取后 false，对齐主包 getServerFirstState/isServerFirstCanGet"
                }
            },
            baseConfig = new
            {
                goldLimit = GoldLimit(config),
                goldId = GoldId(config),
                openDay = OpenDay(config),
                openMainland = OpenMainland(config),
                systemTypeId = SystemTypeId,
                testDropEnv = TestDropEnv
            },
            config = new
            {
                personalCount = personal.Length,
                globalCount = global.Length,
                recycleCount = recycle.Length,
                personal,
                global,
                recycle,
                giveLeftRule = "S61/5 giveLeft 对齐客户端 SilenceFirstCC.postInfo：freeloadGold=t.giveLeft，getFreeloadGoldRemain()=max(goldLimit-freeloadGold,0)，故下发已累计兑换的免费黄金额度（0..goldLimit）",
                triggerRule = "仅怪物掉落奖励路径（RewardHelper.Apply monsterDrop=true：普通地图怪物掉落地物拾取、副本/法象/扫荡怪物奖励）返回首爆装备 id 时登记；礼包/合成/任务/普通发奖不登记"
            },
            rules = new Dictionary<string, string>
            {
                ["open"] = "openFlag=角色 OpenSystems 含 855（OpenSystemConfig[855] 沉默首爆 openlevel=1/openday=1；r197 加入 GameplaySystemHelper.required 白名单）；客户端 SilenceFirstCC.isSysOpen() 另按 SilentFirstBaseConfig.openDay=4 或大陆>=10 判定入口",
                ["trigger"] = "怪物掉落奖励含 SilentFirstConfig 2050101..2050110（个人首爆，剑神装备）或 SilentFirstGlobalConfig 2040501..2041303（全服首爆，剑仙装备）时登记；扫荡/副本直接发奖传 monsterDrop=true，地面怪物掉落拾取走模板奖励分支传 monsterDrop=true，玩家丢地 payload 实例不经过该分支",
                ["personal"] = "C61/6{itemId}：校验 player[itemId]==1 → 置 2 并发放 SilentFirstConfig.rewards（300014×500..5000）；未达成/已领取/配置不存在拒绝",
                ["global"] = "C61/5{itemId,index}：校验名次 1..count、对应角色为当前角色且 status=true（可领取）→ 发 SilentFirstGlobalConfig.rewards（元宝 33×300000..8000000）并在公共 Gate 内置 status=false（已领取）保存 SilentFirstPublicInfo；每项 limit=5，满员后新角色不再上榜（客户端 noAward）。注意协议 status=true=可领取，与客户端 getServerFirstState（status?canGet:got）和 isServerFirstCanGet 一致",
                ["recycle"] = "C61/7{recycleItemId}：校验 SilentFirstRecycleConfig（2050101..2050110，limit=1，奖励物品 type=1 id=270092 绑定黄金×20..200）、未达回收上限、未用额度+本次<=goldLimit=3000、背包未穿戴数量>=1 → 扣 1 件、回收次数+1、已用额度+奖励数、RewardHelper.Apply 发 270092×N 入包（绑定黄金为物品非货币）",
                ["giveLeft"] = "S61/5.giveLeft=Counters silent-first:gold-used（已累计兑换的免费黄金额度），客户端 freeloadGold=t.giveLeft → getFreeloadGoldRemain=goldLimit-giveLeft",
                ["revision"] = "Counters silent-first:rev 记录首爆状态版本；RewardHelper 触发与 C61/5/6/7 领取回收后递增，NotifyGameplayAsync 检测变化推送 S61/5；登录/切图 EnterSceneAsync 无条件推送"
            },
            notImplemented = new[]
            {
                "S61/5 仅在登录/切图及本次角色首爆状态变化时推送，未实现跨在线角色实时广播榜单其他玩家变化（重登/切图后刷新）",
                "真实怪物地面掉落拾取首爆登记已接入 RewardHelper monsterDrop=true，但本轮静音无头实测覆盖扫荡/副本奖励入口，未单独实测地面拾取首爆；验证环境使用 WEBGAME_SILENTFIRST_TEST_DROP 让指定首爆装备必掉"
            },
            onlineBasis = "本地 1460 decoded-config：SilentFirstBaseConfig（goldLimit=3000/openDay=4/openMainland=10/goldId=270092）、SilentFirstConfig 10 项个人首爆（2050101..2050110，300014×N）、SilentFirstGlobalConfig 27 项全服首爆（2040501..2041303，limit=5，33元宝×N）、SilentFirstRecycleConfig 10 项回收（type=1 id=270092×20..200，limit=1；270092 ItemConfig 名=绑定黄金，属于物品非货币）、MonstersConfig 48 只剑神/剑仙/剑魂怪物 award 含首爆装备；双端同版本主包 109031 SilenceFirstCC（regPb(5) postInfo、sendServerFirstGetAward/itemId+index→C61/5、sendPersonalFirstGetAward/itemId→C61/6、sendFreeloadExchange/recycleItemId→C61/7、getServerFirstState（自己 status=true→canGet=1，false→got=4）、isServerFirstCanGet（自己 status=true 且未领人数<limit 才可领）、getPersonalFirstState、getFreeloadGoldState、getFreeloadGoldRemain）、230294 SilenceFirstTipsWin、728947 SilentPersonalFirstPanel、38341 SilenceServerFirstPanel、804489 SilenceFreeloadGoldItem；主包 protobuf 定义 c2sSilentFirstReqGlobal{itemId=1,index=2}、c2sSilentFirstReqPlayer{itemId=1}、c2sSilentFirstRecycle{recycleItemId=1}、s2cSilentFirstInfo{openFlag=1,silentFirstGlobal=2,player=3,recycle=4,giveLeft=5}、silentFirstGlobalProto{firstItemId=1,playerInfo=2}、silentFirstGlobalPlayerProto{aid=1,name=2,status=3}；未登录线上 9377 抓包",
            verification = "round 197 静音无头 Edge（--mute-audio）与 DB 实测：见 analysis/9377/silentfirst-r197-verification-20261223.json"
        };
    }
}
