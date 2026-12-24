using System.Buffers.Binary;
using System.Text.Json;
using Google.Protobuf;

namespace WebGame.Server;

/// <summary>复用账号门、统一技能战斗和整角色保存的火龙关联副本入口。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>保存已通知结果的本次挑战，避免同一在线时钟重复打开结算窗口。</summary>
    private readonly HashSet<string> dragonDungeonResultsSent = [];

    /// <summary>绑定已确认的真实查询、个人副本入口和龙魂殿强类型请求。</summary>
    private void RegisterDragonDungeonHandlers()
    {
        RegisterBinary(32, 57, QueryNewLeadBossListAsync);
        RegisterBinary(0, 19, SaveDragonClientSettingAsync);
        RegisterBinary(0, 66, UnlockAncestralBossAsync);
        RegisterBinary(1, 155, QueryDragonMonsterCountsAsync);
        RegisterBinary(1, 177, QueryDharmaBossBelongAsync);
        RegisterBinary(1, 102, EnterPersonalDharmaAsync);
        RegisterEmpty(1, 4, ExitDragonDungeonAsync);
        RegisterProtobuf(50, 30, DragonProtocol.c2sDragonSoulFbChallenge.Parser,
            ChallengeDragonSoulAsync, rejectUnknownFields: true);
        RegisterProtobuf(50, 32, DragonProtocol.c2sDragonSoulFbSweep.Parser,
            SweepDragonSoulAsync, rejectUnknownFields: true);
    }

    /// <summary>在原1/68地图入口前处理本批公共地图，私有副本必须使用各自带成本的入口。</summary>
    /// <param name="session">持账号门的准确会话。</param><param name="target">固定地图。</param>
    /// <param name="conditionIndex">客户端条件组号。</param><returns>是否已经接管该地图。</returns>
    private async Task<bool> TryEnterDragonDungeonMapAsync(ClientSession session, SceneInfo target, int conditionIndex)
    {
        if (!DragonDungeonHelper.IsMap(target.InstanceId, target.SceneId)) return false;
        if (DragonDungeonHelper.IsPrivateMap(target.InstanceId, target.SceneId))
            throw new GameplayException("个人副本请通过挑战按钮进入。");
        RoleInfo role = roles.Get(session);
        // 始祖公共层先按当前真实穿戴补记解锁事实，否则穿齐八件、始祖之力达标也只能被
        // “请先集齐八件并完成解锁”挡住——原服那条跳转只发一次，面板没回执就永远补不回来。
        if (target.InstanceId is >= 403016 and <= 403024)
            role = await EnsureAncestralBossUnlockAsync(session);
        RequireDragonDungeonSystem(role, target.InstanceId);
        MapEntryHelper.ValidateDragonEntry(config, role, target, conditionIndex);
        if (role.InstanceId == target.InstanceId && role.MapId == target.SceneId) return true;
        await TransferDragonDungeonAsync(session, target, null);
        return true;
    }

    /// <summary>接收普通/高级个人法象的两个int请求，服务端独立核实门票和次数。</summary>
    /// <param name="session">持账号门的会话。</param><param name="body">type与档位。</param>
    /// <returns>带独立场景归属的挑战入场任务。</returns>
    private async Task EnterPersonalDharmaAsync(ClientSession session, byte[] body)
    {
        try
        {
            await EnterPersonalDharmaCoreAsync(session, body);
        }
        catch (Exception ex) when (ex is not GameplayException)
        {
            // 1/102 是通用个人副本入口，查表缺键时只有异常类型无法定位到具体表项；留完整调用栈。
            UIMessage.SendLogger($"个人副本入场异常 {ex.GetType().Name}：{ex.Message}；{ex.StackTrace}");
            throw;
        }
    }

    /// <summary>个人副本入场的实际实现，供外层附加诊断日志。</summary>
    /// <param name="session">持账号门的会话。</param><param name="body">type与档位。</param>
    /// <returns>挑战入场完成的提交任务。</returns>
    private async Task EnterPersonalDharmaCoreAsync(ClientSession session, byte[] body)
    {
        if (MainlandTrialIsActive(session))
            throw new GameplayException("渡劫期间不能进入其他副本。");
        // 客户端 sendEnterPersonalFb(t,e,i) 用 writeInts 发三个int（12字节），旧版仅要求两个int。
        // 三个int之中哪个是 type(10/11)、哪个是档位并不由本服约定，直接从请求里扫描
        // 能命中 PersonalFbConfig 的 type/index 相邻组合，避免猜错位置报“类型或档位无效”。
        if (body.Length is < 8 or > 16 || body.Length % 4 != 0)
            throw new InvalidDataException("个人法象请求长度无效。");
        int[] words = Enumerable.Range(0, body.Length / 4)
            .Select(offset => BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(offset * 4))).ToArray();
        (int kind, int index) = FindPersonalDharma(words) ??
            throw new GameplayException("个人法象BOSS类型或档位无效。");
        RoleInfo role = roles.Get(session);
        // 万兽秘卷与火龙个人法象共用1/102：必须先在这里分流，否则会被火龙存档门槛
        // 拦成“火龙个人挑战存档无效”，实机表现为原地闪一下进不去万兽秘境。
        if (kind == BeastSecretRealmKind)
        {
            await EnterBeastSecretRealmAsync(session, index);
            return;
        }
        RequireDragonDungeonAdmission(role);
        JsonElement entry = DragonDungeonHelper.Personal(config, kind, index);
        int fbId = entry.GetProperty("fbId").GetInt32();
        SceneInfo map = config.GetMap(fbId, fbId);
        RequireDragonDungeonSystem(role, fbId);
        RequirePersonalDharmaConditions(role, entry);
        MapEntryHelper.ValidateDragonEntry(config, role, map, 0);
        if (kind == 10 && DragonDungeonHelper.DharmaRemaining(role, config) == 0)
            throw new GameplayException("今日法象BOSS奖励次数不足。");
        DragonDungeonAttemptInfo attempt = NewDragonAttempt(role, kind, index, map);
        UIMessage.SendLogger($"个人副本入场 kind={kind} index={index} fbId={fbId} " +
            $"expires={attempt.ExpiresAt}");
        attempt.RewardRounds = DragonDungeonHelper.DharmaRounds(role, config);
        await TransferDragonDungeonAsync(session, map, candidate =>
        {
            RequireDragonDungeonAdmission(candidate);
            RequireDragonDungeonSystem(candidate, fbId);
            RequirePersonalDharmaConditions(candidate, entry);
            // 修罗神（type 12，fbId 304001~304006）的配置条目只有 fbId/type/index/rewards/cond/safeDesc，
            // 没有 costs 字段；过去直接 GetProperty("costs") 抛 KeyNotFoundException，
            // 客户端表现就是点「前往挑战」原地闪一下、日志“请求处理失败 1/102：KeyNotFoundException”。
            // 无成本档按免费入场处理，其余仍按配置真实扣费。
            RewardInfo[] entryCosts = entry.TryGetProperty("costs", out JsonElement costNode)
                ? RewardHelper.Read(costNode) : [];
            if (entryCosts.Length > 0)
                RewardHelper.Consume(candidate, config, FlyingSwordAdventureHelper.AdjustEntryCosts(
                    candidate, config, fbId, entryCosts));
            candidate.Game.DragonDungeons.Active = attempt.Clone();
        });
        await SendDragonDungeonStateAsync(session, roles.Get(session));
    }

    /// <summary>从真实强类型请求发起龙魂殿挑战，首次免费入场和日次数与挑战同次保存。</summary>
    /// <param name="session">持账号门的会话。</param><param name="request">仅含准确层号。</param>
    /// <returns>挑战入场完成任务。</returns>
    private async Task ChallengeDragonSoulAsync(ClientSession session, DragonProtocol.c2sDragonSoulFbChallenge request)
    {
        if (MainlandTrialIsActive(session))
            throw new GameplayException("渡劫期间不能进入其他副本。");
        RoleInfo role = roles.Get(session);
        RequireDragonDungeonAdmission(role);
        JsonElement entry = DragonDungeonHelper.Soul(config, request.Layer);
        int fbId = entry.GetProperty("fbId").GetInt32();
        SceneInfo map = config.GetMap(fbId, fbId);
        RequireDragonDungeonSystem(role, fbId);
        MapEntryHelper.ValidateDragonEntry(config, role, map, 0);
        DragonDungeonAttemptInfo attempt = NewDragonAttempt(role, 73, request.Layer, map);
        await TransferDragonDungeonAsync(session, map, candidate =>
        {
            RequireDragonDungeonAdmission(candidate);
            RequireDragonDungeonSystem(candidate, fbId);
            ConsumeDragonSoulAttempt(candidate, entry);
            candidate.Game.DragonDungeons.Active = attempt.Clone();
        });
        await SendDragonDungeonStateAsync(session, roles.Get(session));
        await SendDragonSoulMonsterCountsAsync(session, roles.Get(session));
    }

    /// <summary>扫荡复验当前入口、首通和特权，一次保存内消费次数并实际抽取各怪奖励。</summary>
    /// <param name="session">持账号门的会话。</param><param name="request">准确层号。</param>
    /// <returns>已提交奖励及结果通知任务。</returns>
    private async Task SweepDragonSoulAsync(ClientSession session, DragonProtocol.c2sDragonSoulFbSweep request)
    {
        if (MainlandTrialIsActive(session))
            throw new GameplayException("渡劫期间不能扫荡副本。");
        RoleInfo role = roles.Get(session);
        RequireDragonDungeonAdmission(role);
        JsonElement entry = DragonDungeonHelper.Soul(config, request.Layer);
        int fbId = entry.GetProperty("fbId").GetInt32();
        RequireDragonDungeonSystem(role, fbId);
        MapEntryHelper.ValidateDragonEntry(config, role, config.GetMap(fbId, fbId), 0);
        List<RewardInfo> drops = [];
        RoleInfo after = await CommitGameplayAsync(session, candidate =>
        {
            RequireDragonDungeonAdmission(candidate);
            RequireDragonDungeonSystem(candidate, fbId);
            if (!candidate.Game.DragonDungeons.SoulSweepUnlocked.Contains(request.Layer) ||
                !HasDragonSoulSweepPrivilege(candidate))
                throw new GameplayException("尚未在15分钟内通关该层或智能辅助特权无效。");
            ConsumeDragonSoulAttempt(candidate, entry);
            foreach (JsonProperty point in config.Entry("DragonSoulFbBossConfig", request.Layer).EnumerateObject())
                drops.AddRange(DragonDungeonHelper.RollMonsterRewards(candidate, config,
                    point.Value.GetProperty("monsterId").GetInt32()));
            // 只发实际通关奖励及各只怪物的本地独立抽取结果，bossReward预览不重复入账；
            // 通关奖励不发首爆，只有怪物抽取结果 monsterDrop=true 登记沉默首爆（r197）。
            RewardHelper.Apply(candidate, config, RewardHelper.Read(entry.GetProperty("passReward")));
            RewardHelper.Apply(candidate, config, drops, monsterDrop: true);
        });
        await SendDragonDungeonStateAsync(session, after);
        await SendDragonSoulResultAsync(session, request.Layer, drops, true, true);
    }

    /// <summary>创建独立挑战编号及20分钟截止，不将15分钟扫荡门槛误用为强退时间。</summary>
    /// <param name="role">入场前角色。</param><param name="kind">个人副本类型。</param>
    /// <param name="index">层或档号。</param><param name="map">目标场景。</param>
    /// <returns>尚未发布的挑战事实。</returns>
    private static DragonDungeonAttemptInfo NewDragonAttempt(RoleInfo role, int kind, int index, SceneInfo map)
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        return new DragonDungeonAttemptInfo
        {
            Id = Guid.NewGuid().ToString("N"), Kind = kind, Index = index,
            InstanceId = map.InstanceId, SceneId = map.SceneId,
            ReturnInstanceId = role.InstanceId, ReturnSceneId = role.MapId,
            StartedAt = now, ExpiresAt = checked(now + 20 * 60 * 1000L)
        };
    }

    /// <summary>拒绝死亡角色及正在挑战的重复入场，避免重复扣费或重建怪物刷取奖励。</summary>
    /// <param name="role">真实角色。</param>
    private static void RequireDragonDungeonAdmission(RoleInfo role)
    {
        if (role.Hp <= 0) throw new GameplayException("角色死亡后不能挑战副本。");
        if (role.Game.DragonDungeons.Active is not null ||
            DragonDungeonHelper.IsPrivateMap(role.InstanceId, role.MapId))
            throw new GameplayException("请先结束当前个人副本。");
    }

    /// <summary>按准确系统入口核对当前已开启资格，防止绕过UI直接发挑战请求。</summary>
    /// <param name="role">权威角色或保存候选。</param><param name="instanceId">目标副本编号。</param>
    private static void RequireDragonDungeonSystem(RoleInfo role, int instanceId)
    {
        int system = instanceId is >= 31701 and <= 31710 ? 1097 :
            instanceId is >= 31711 and <= 31716 ? 1098 : 656;
        if (!role.Game.OpenSystems.Contains(system))
            throw new GameplayException("该火龙玩法系统尚未开放。");
        // 始祖之力达到入场门槛不能代替首次集齐八件后确认的解锁事实。
        if (instanceId is >= 403016 and <= 403024 &&
            !role.Game.Claims.Contains(DragonDungeonHelper.AncestralBossClaim))
            throw new GameplayException("请先集齐始祖法象八件装备并完成BOSS解锁。");
    }

    /// <summary>按真实系统点击协议完成始祖法象BOSS解锁，重复点击只恢复已保存状态。</summary>
    /// <param name="session">持有账号门的当前角色会话。</param><param name="body">系统编号996的单个int。</param>
    /// <returns>角色保存与原生状态同步完成任务。</returns>
    private async Task UnlockAncestralBossAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4)
            throw new InvalidDataException("系统点击请求长度无效。");
        int systemId = BinaryPrimitives.ReadInt32LittleEndian(body);
        // 0/66 是客户端 GameLogic.doUpdateClickState 的通用“系统点击”回执，除始祖法象996外，
        // 各玩法面板都会用它上报某个入口已被点击（红点/引导）。旧实现只放行996，其余一律抛
        // “该系统点击功能尚未接通”，玩家表现为面板点了没反应。这里对 OpenSystemConfig 内任意
        // 系统号都按“已点击且系统已开放”处理，重复点击幂等。
        if (systemId != 996)
        {
            RoleInfo clicked = roles.Get(session);
            bool registered = config.TryEntry("OpenSystemConfig", systemId, out _);
            // 145飞升法身 / 146飞升之路 没有 OpenSystemConfig 条目，但合道飞升面板点"飞升"会把
            // 1133/146/145 三个系统一起上报。旧实现遇到未登记的 146 直接抛异常，整条请求失败，
            // AscensionTaskWin 等不到 0/83 就停在"飞升成功"画面上，五个入口全部点不动。
            bool ascensionEntry = systemId is 145 or 146;
            if (!registered && !ascensionEntry)
            {
                await SendAsync(session, 0, 66, Integers(1, systemId, 1));
                return;
            }
            bool alreadyOpen = clicked.Game.OpenSystems.Contains(systemId);
            if (!alreadyOpen)
                await CommitGameplayAsync(session, candidate =>
                {
                    candidate.Game.OpenSystems.Add(systemId);
                    // 飞升系入口由玩家在合道飞升面板点“飞升”时一次性上报（1133/146/145），
                    // 这几项没有可校验的本地条件，必须留一条点击事实；否则刷新开启列表时
                    // 会被配置门槛重新判定掉，玩家会看到“飞升成功但飞升面板又没了”。
                    if (systemId is 145 or 146 or 1120 or 1133 or 1137)
                        candidate.Game.Claims.Add("system-click:" + systemId);
                });
            RoleInfo after = roles.Get(session);
            // 原生顺序：先补全量开放列表(0/68)，再确认点击(0/40)并推单个开放(0/83)。
            // AscensionTaskWin 监听的就是 0/83，缺它面板不会关闭；重复点击也要补推，
            // 否则客户端本地 serverOpenList 一旦缺项就永远认为该玩法没开放。
            await SendAsync(session, 0, 68, Integers(new[] { after.Game.OpenSystems.Count }
                .Concat(after.Game.OpenSystems.Order()).ToArray()));
            await SendAsync(session, 0, 40, Integers(systemId));
            await SendAsync(session, 0, 83, Integers(systemId));
            if (!alreadyOpen)
                UIMessage.SendLogger($"系统点击开放 {systemId}（角色 {after.Name}）。");
            await SendAsync(session, 0, 66, Integers(1, systemId, 1));
            return;
        }
        RoleInfo role = roles.Get(session);
        // 原UI会乐观置1；先恢复已持久化事实，使校验或保存失败也不会留下虚假解锁。
        await SendDragonDungeonSystemClickStateAsync(session, role);
        if (!role.Game.Claims.Contains(DragonDungeonHelper.AncestralBossClaim))
            role = await CommitGameplayAsync(session, candidate =>
            {
                // 在保存候选上复验当前系统和真实八件穿戴，不接受背包持有或UI预览。
                if (!candidate.Game.OpenSystems.Contains(996))
                    throw new GameplayException("始祖法象BOSS系统尚未开放。");
                if (!DragonAncestralHelper.HasFullSet(candidate, config))
                    throw new GameplayException("请先穿戴全部八件始祖法象装备。");
                candidate.Game.Claims.Add(DragonDungeonHelper.AncestralBossClaim);
            });
        await SendDragonDungeonSystemClickStateAsync(session, role);
    }

    /// <summary>穿齐八件始祖法象且系统996已开时补记解锁事实。</summary>
    /// <remarks>
    /// 原服由始祖面板首次进入时的确认按钮回执(0/66 996)写入解锁；本服若因面板未回执、
    /// 旧档迁移或重登丢了这条事实，玩家八件在身、始祖之力达标仍会被入场校验拒绝，
    /// 表现为“文字条件全满足但点前往讨伐进不去”。这里在登录与入场前按真实穿戴幂等补记。
    /// </remarks>
    /// <param name="session">持账号门的当前会话。</param><returns>补记后的角色快照。</returns>
    private async Task<RoleInfo> EnsureAncestralBossUnlockAsync(ClientSession session)
    {
        RoleInfo role = roles.Get(session);
        if (role.Game.Claims.Contains(DragonDungeonHelper.AncestralBossClaim))
            return role;
        if (!role.Game.OpenSystems.Contains(996) || !DragonAncestralHelper.HasFullSet(role, config))
            return role;
        role = await CommitGameplayAsync(session, candidate =>
        {
            // 保存候选上复验，避免中途脱装或系统关闭时写入虚假解锁。
            if (!candidate.Game.OpenSystems.Contains(996)) return;
            if (!DragonAncestralHelper.HasFullSet(candidate, config)) return;
            candidate.Game.Claims.Add(DragonDungeonHelper.AncestralBossClaim);
        });
        if (role.Game.Claims.Contains(DragonDungeonHelper.AncestralBossClaim))
            UIMessage.SendLogger($"始祖法象BOSS自动解锁：角色{role.ActorId} 已穿戴八件，补记解锁事实。");
        return role;
    }

    /// <summary>按GameLogic.doUpdateClickState的条数及编号、状态布局发送真实点击事实。</summary>    /// <param name="session">接收状态的会话。</param><param name="role">已提交角色。</param>
    /// <returns>原生S0/66发送完成任务。</returns>
    private Task SendDragonDungeonSystemClickStateAsync(ClientSession session, RoleInfo role)
    {
        // 只恢复本期已实现的996；不把未知点击系统批量标成已完成。
        bool unlocked = role.Game.Claims.Contains(DragonDungeonHelper.AncestralBossClaim);
        return SendAsync(session, 0, 66, Integers(1, 996, unlocked ? 1 : 0));
    }

    /// <summary>个人档位使用自身准确条件，不以共享地图的普通档条件替代高级档资格。</summary>
    /// <remarks>
    /// 门票类个人副本（神龙幻境type18等）没有 cond，入场门槛就是 costs 中明确要求的门票，
    /// 该成本在 TransferDragonDungeonAsync 的 admit 里真实扣除；没有 cond 时不额外拒绝。
    /// </remarks>
    /// <param name="role">当前角色或保存候选。</param><param name="entry">PersonalFbConfig条目。</param>
    private void RequirePersonalDharmaConditions(RoleInfo role, JsonElement entry)
    {
        if (!entry.TryGetProperty("cond", out JsonElement groups) ||
            groups.ValueKind != JsonValueKind.Array || groups.GetArrayLength() == 0)
            return;
        if (!groups.EnumerateArray().Any(group => GameplayConditionHelper.Satisfied(role, config, group)))
            throw new GameplayException("尚未满足该档个人法象的挑战条件。");
    }

    /// <summary>每层仅首次入场可按配置免费，后续挑战及扫荡消费每日次数。</summary>
    /// <param name="role">候选角色。</param><param name="entry">龙魂层配置。</param>
    private void ConsumeDragonSoulAttempt(RoleInfo role, JsonElement entry)
    {
        DragonDungeonStateInfo state = role.Game.DragonDungeons;
        DragonDungeonHelper.RefreshDay(state);
        int layer = entry.GetProperty("layer").GetInt32();
        bool free = CombatEffectHelper.Number(entry, "free") != 0 &&
            !state.SoulCleared.Contains(layer) && !state.SoulFreeAttemptsUsed.Contains(layer);
        if (free)
        {
            // 免费机会与本次入场一起提交，退出或只击杀部分怪物不能重建免费实例。
            state.SoulFreeAttemptsUsed.Add(layer);
            return;
        }
        // 刷新日键后直接比较同一候选计数，避免第二次读时钟跨午夜而漏记新日消耗。
        if (state.SoulUsed >= CombatEffectHelper.Number(config.Table("DragonSoulFbBaseConfig"), "count", 1))
            throw new GameplayException("今日天道龙魂殿挑战次数不足。");
        state.SoulUsed++;
    }

    /// <summary>查询当前固定配置要求的扫荡特权，不依据UI文字猜其他特权编号。</summary>
    /// <param name="role">当前角色。</param><returns>是否仍有有效特权。</returns>
    private bool HasDragonSoulSweepPrivilege(RoleInfo role) =>
        PrivilegeHelper.SpecialAttributes(role, config).GetValueOrDefault(
            config.Table("DragonSoulFbBaseConfig").GetProperty("specAttr").GetInt32()) > 0;

    /// <summary>将扣费、挑战事实与目标位置一起保存，入场后补发离场期间跳过的玩法差异。</summary>
    /// <param name="session">持账号门的准确会话。</param><param name="target">目标地图。</param>
    /// <param name="admit">仅修改候选的扣费与挑战初始化，公开传送为空。</param>
    /// <param name="landing">真实传送门指定的精确落点；为空时沿用地图出生点附近合法位置。</param>
    /// <returns>保存及实体入场完成任务。</returns>
    private async Task TransferDragonDungeonAsync(ClientSession session, SceneInfo target, Action<RoleInfo>? admit,
        (int X, int Y)? landing = null)
    {
        // 专属挑战入口也必须遵守天劫禁传送，不能绕过普通1/68的限制。
        if (MainlandTrialIsActive(session))
            throw new GameplayException("渡劫期间不能传送。");
        RoleInfo before = roles.Get(session);
        (int ax, int ay) = DragonDungeonHelper.Anchor(target);
        if (landing is { } exact && !target.IsWalkable(exact.X, exact.Y))
            throw new GameplayException("传送门目标落点不可通行。");
        (int x, int y) = landing ?? DragonDungeonHelper.Nearest(target, ax, ay);
        await LeaveSceneAsync(session, preserveFollowers: true);
        RoleInfo after;
        try
        {
            after = await CommitGameplayAsync(session, candidate =>
            {
                admit?.Invoke(candidate);
                if (candidate.Game.DragonDungeons.Active is DragonDungeonAttemptInfo active &&
                    (active.InstanceId != target.InstanceId || active.SceneId != target.SceneId))
                    candidate.Game.DragonDungeons.Active = null;
                int previousInstance = candidate.InstanceId;
                int previousMap = candidate.MapId;
                candidate.InstanceId = target.InstanceId;
                candidate.MapId = target.SceneId;
                candidate.X = x; candidate.Y = y; candidate.Direction = 0;
                MainlandHelper.OnMapEntered(candidate, config);
                // 剑魂秘境（SilentFb=61）：进入时重置本轮击杀并记录进入时刻；离开（退出/到期强制离场）时清理本轮状态。
                if (SilentFbHelper.IsMap(config, candidate.InstanceId, candidate.MapId))
                    SilentFbHelper.OnMapEntered(candidate, config);
                else if (SilentFbHelper.IsMap(config, previousInstance, previousMap))
                    SilentFbHelper.ClearRun(candidate);
                // 岁典夺宝：统一维护进入时刻标记，离开该副本时清除，防止重登残留旧倒计时。
                if (ReliveSysFbHelper.IsMap(candidate.InstanceId, candidate.MapId))
                    ReliveSysFbHelper.MarkEntry(candidate);
                else
                    ReliveSysFbHelper.ClearEntry(candidate);
                // 与普通切图相同，仅清场景临时状态，保留仍有效技能冷却与随行宝宝。
                BuffHelper.RemoveOnMapChange(candidate);
                candidate.Combat.Effects.Clear();
                candidate.Combat.UiProtections.Clear();
                candidate.Combat.ShieldSlows.Clear();
                candidate.Combat.Stronger = new();
                candidate.Combat.Resources[866] = 0;
                candidate.Combat.InstanceId = 0;
                candidate.Combat.MapId = 0;
            });
        }
        catch (SaveUncertainException) { throw; }
        catch
        {
            await EnterSceneAsync(session, before);
            throw;
        }
        if (before.Game.DragonDungeons.Active is DragonDungeonAttemptInfo previous &&
            after.Game.DragonDungeons.Active?.Id != previous.Id)
            await RemoveDragonDungeonRuntimeAsync(before.ActorId, previous);
        await CleanupStrongerTreasureAsync(session);
        await CleanupAscensionRoadAsync(session);
        await CleanupSilentFbAsync(session, before);
        // 离开镇魔塔公共场景（2615xx/36900）且场景已无其他在线成员时清理当前层 BOSS 与掉落。
        await CleanupCrossTowerAsync(session, before);
        after = roles.Get(session);
        try
        {
            await EnterSceneAsync(session, after);
            // 岁典夺宝强制离场/副本互传离开时清理客户端 S1/13 原生倒计时记录。
            if (ReliveSysFbHelper.IsMap(before.InstanceId, before.MapId) &&
                !ReliveSysFbHelper.IsMap(after.InstanceId, after.MapId))
                await ClearReliveSysFbTimeAsync(session);
            // 剑魂秘境退出/到期强制离场时清除客户端 iFb.record[fbId] 倒计时记录。
            if (SilentFbHelper.IsMap(config, before.InstanceId, before.MapId) &&
                !SilentFbHelper.IsMap(config, after.InstanceId, after.MapId))
                await ClearSilentFbTimeAsync(session, before.InstanceId);
            await SendPkModeAsync(session, after);
            await SendBasicSkillsAsync(session, after);
            // 离场保存时Ready=false；门票、货币、成长及任务必须在新实体创建后同步。
            await NotifyGameplayAsync(session, before, after);
            if (after.Game.DragonDungeons.Active is DragonDungeonAttemptInfo attempt &&
                attempt.InstanceId == after.InstanceId && attempt.SceneId == after.MapId)
                await SendAsync(session, 1, 13, Integers(after.InstanceId,
                    Math.Max(0, (int)((attempt.ExpiresAt - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) / 1000)),
                    checked((int)(attempt.StartedAt / 1000))));
        }
        catch
        {
            // 新位置已经保存，通知失败只能断开重登，不能把旧场景当成回滚结果继续使用。
            session.Cancel();
            throw;
        }
    }

    /// <summary>在原死亡事务内应用副本奖励与击杀事实，提交失败不会先扣次数或提前隐藏怪物。</summary>
    /// <param name="candidate">真实归属角色的独立候选。</param><param name="monster">准确死亡实例。</param>
    private void ApplyDragonDungeonMonsterKill(RoleInfo candidate, MonsterInfo monster)
    {
        if (!DragonDungeonHelper.IsMap(monster.InstanceId, monster.SceneId)) return;
        if (monster.SceneOwnerActorId != 0 && monster.SceneOwnerActorId != candidate.ActorId)
            throw new GameplayException("不能结算其他角色的个人副本。");
        DragonDungeonAttemptInfo? attempt = candidate.Game.DragonDungeons.Active;
        bool personal = DragonDungeonHelper.IsPrivateMap(monster.InstanceId, monster.SceneId);
        if (personal && (attempt is null || attempt.InstanceId != monster.InstanceId ||
                        attempt.SceneId != monster.SceneId || attempt.Completed ||
                        monster.SceneOwnerActorId != candidate.ActorId))
            throw new GameplayException("个人副本挑战已经结束。");
        // 扣血入口先校验期限；处理过程中跨过截止时只跳过奖励，不抛异常回滚已确认的死亡。
        long completedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (personal && attempt!.ExpiresAt <= completedAt)
            return;
        if (personal && !attempt!.Killed.Add(monster.Spawn.Key)) return;
        List<RewardInfo> rewards = [];
        if (DragonDungeonHelper.IsDharmaPublic(monster.InstanceId) ||
            personal && attempt?.Kind is 10 or 11)
        {
            int index = personal ? attempt!.Index :
                config.Entry("NewLeadBossConfig", 3).EnumerateObject()
                    .Select(value => value.Value).Single(value =>
                        value.GetProperty("scene")[0][0].GetInt32() == monster.InstanceId)
                    .GetProperty("index").GetInt32();
            // 公共奖励次数用尽仍可击杀，但不再发放重复奖励；高级个人不扣奖励次数。
            if (!personal && DragonDungeonHelper.DharmaRemaining(candidate, config) == 0) return;
            int rounds = personal ? attempt!.RewardRounds : DragonDungeonHelper.DharmaRounds(candidate, config);
            rewards.AddRange(DragonDungeonHelper.ConsumeDharma(candidate, config,
                !personal || attempt!.Kind != 11, rounds));
            rewards.AddRange(DragonDungeonHelper.DharmaRewards(config, index, rounds));
            rewards.AddRange(DragonDungeonHelper.DharmaRandomRewards(candidate, config, index,
                monster.Spawn.MonsterId, rounds));
        }
        // 门票个人副本（神龙幻境18等）的 BOSS award 只是通关奖励的占位（数量全写1），
        // 照普通掉落发就会变成“打完全部奖励各1个”，真实数量在完成时按 rewards 发放。
        // 天道龙魂殿（Kind 73）没有 PersonalFbConfig[73] 档：把它也送进 AwardIsPlaceholder
        // 会查表抛「个人法象BOSS类型或档位无效。」，实机就是龙息启天门每次普攻都被拒绝；
        // 龙魂殿奖励走 DragonSoulFbConfig.passReward，这里直接按真实怪物掉落处理。
        else if (!(personal && attempt is not null && attempt.Kind != 73 &&
                   DragonDungeonHelper.AwardIsPlaceholder(config, attempt.Kind, attempt.Index,
                       monster.Spawn.MonsterId)))
            rewards.AddRange(DragonDungeonHelper.RollMonsterRewards(candidate, config, monster.Spawn.MonsterId));
        if (personal)
        {
            attempt!.Rewards.AddRange(rewards);
            int expected = attempt.Kind == 73 ? config.Entry("DragonSoulFbBossConfig", attempt.Index).EnumerateObject().Count() : 1;
            if (attempt.Killed.Count >= expected)
            {
                attempt.Completed = true;
                UIMessage.SendLogger($"个人副本完成 kind={attempt.Kind} index={attempt.Index} " +
                    $"击杀={attempt.Killed.Count}/{expected} 怪物={monster.Spawn.MonsterId}");
                if (attempt.Kind == 73)
                {
                    JsonElement entry = DragonDungeonHelper.Soul(config, attempt.Index);
                    rewards.AddRange(RewardHelper.Read(entry.GetProperty("passReward")));
                    candidate.Game.DragonDungeons.SoulCleared.Add(attempt.Index);
                    if (completedAt - attempt.StartedAt <=
                        CombatEffectHelper.Number(entry, "passTime", 900) * 1000L)
                        candidate.Game.DragonDungeons.SoulSweepUnlocked.Add(attempt.Index);
                }
                else
                {
                    // 修罗神(12)、神龙幻境(18)、多BOSS(19)、盘古个人BOSS(20) 的通关奖励都配在
                    // PersonalFbConfig 条目的 rewards 字段（不是龙魂殿那种 passReward），
                    // range 为随机数量区间；过去只有 12 发这里，18/19/20 完全没发，
                    // 神龙幻境因此只落在 BOSS 占位 award 上，结算数量全是1个。
                    RewardInfo[] personalPass =
                        DragonDungeonHelper.PersonalRewards(config, attempt.Kind, attempt.Index);
                    rewards.AddRange(personalPass);
                    attempt.Rewards.AddRange(personalPass);
                }
            }
        }
        // 副本直接入包与死亡事实同次提交，统一地物生成必须跳过本模块防止双发。
        // 法象犒赏1702（type7）：真实法象BOSS归属击杀推进进度（公共法象有剩余次数或个人法象 kind10/11 已成功结算）。
        if (DragonDungeonHelper.IsDharmaPublic(monster.InstanceId) ||
            personal && attempt?.Kind is 10 or 11)
            ActivityHelper.OnDharmaBossOwner(candidate, config, monster.Spawn.MonsterId);
        // 副本怪物奖励与通关奖励统一发放入包；当前通关奖励不含首爆装备，monsterDrop=true 登记首爆（r197）。
        RewardHelper.Apply(candidate, config, rewards, monsterDrop: true);
    }

    /// <summary>严格解析仅包含两个int的客户端请求，拒绝多余参数。</summary>
    /// <param name="body">固定8字节正文。</param><returns>两个有符号整数。</returns>
    /// <summary>从请求的若干int中找出命中个人副本配置的type/index组合。</summary>
    /// <remarks>
    /// 1/102 是通用个人副本入口：法象10/11、神龙幻境门票18、多BOSS门票19、盘古个人BOSS20
    /// 都以 (type, index) 发送。客户端 sendEnterSingleFb 通常只发两个int，旧版 sendEnterPersonalFb
    /// 发三个int，故按所有int两两组合扫描；优先命中法象10/11 以保持既有奖励次数语义，
    /// 再按请求中的先后顺序匹配其它合法 PersonalFbConfig 档位。
    /// 必须要求该档存在 fbId：type2/9 等只有占位 index，不代表可进入的个人副本。
    /// </remarks>
    /// <param name="words">请求正文按小端int拆解。</param><returns>首个合法组合，未命中为null。</returns>
    private (int Kind, int Index)? FindPersonalDharma(int[] words)
    {
        System.Text.Json.JsonElement table = config.Table("PersonalFbConfig");
        List<(int Kind, int Index)> candidates = [];
        foreach (int type in words)
        {
            if (type <= 0 || !table.TryGetProperty(
                    type.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    out System.Text.Json.JsonElement group) ||
                group.ValueKind != System.Text.Json.JsonValueKind.Object)
                continue;
            foreach (int index in words)
            {
                if (index <= 0 || index == type ||
                    !group.TryGetProperty(index.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        out System.Text.Json.JsonElement entry) ||
                    entry.ValueKind != System.Text.Json.JsonValueKind.Object ||
                    !entry.TryGetProperty("fbId", out System.Text.Json.JsonElement fbId) ||
                    !fbId.TryInt32(out int mapId) || mapId <= 0)
                    continue;
                candidates.Add((type, index));
            }
        }
        // 法象10/11沿用旧语义优先；其余按请求WORD顺序，保持第一个类型为主入口。
        return candidates.FirstOrDefault(pair => pair.Kind is 10 or 11) is var dharma && dharma.Kind != 0
            ? dharma
            : candidates.FirstOrDefault();
    }

    private static (int First, int Second) DragonTwoInts(byte[] body)
    {
        if (body.Length != 8) throw new InvalidDataException("副本请求必须包含两个int。");
        return (BinaryPrimitives.ReadInt32LittleEndian(body),
            BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4)));
    }
}
