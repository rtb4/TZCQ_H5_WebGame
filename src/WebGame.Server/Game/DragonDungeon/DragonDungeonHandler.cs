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
        if (MainlandTrialIsActive(session))
            throw new GameplayException("渡劫期间不能进入其他副本。");
        (int kind, int index) = DragonTwoInts(body);
        RoleInfo role = roles.Get(session);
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
        attempt.RewardRounds = DragonDungeonHelper.DharmaRounds(role, config);
        await TransferDragonDungeonAsync(session, map, candidate =>
        {
            RequireDragonDungeonAdmission(candidate);
            RequireDragonDungeonSystem(candidate, fbId);
            RequirePersonalDharmaConditions(candidate, entry);
            // 双倍只放大奖励轮数，不放大一份真实门票成本。
            RewardHelper.Consume(candidate, config, FlyingSwordAdventureHelper.AdjustEntryCosts(
                candidate, config, fbId, RewardHelper.Read(entry.GetProperty("costs"))));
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
            foreach (JsonProperty point in config.Table("DragonSoulFbBossConfig")
                         .GetProperty(request.Layer.ToString()).EnumerateObject())
                drops.AddRange(DragonDungeonHelper.RollMonsterRewards(candidate, config,
                    point.Value.GetProperty("monsterId").GetInt32()));
            // 只发实际通关奖励及各只怪物的本地独立抽取结果，bossReward预览不重复入账。
            RewardHelper.Apply(candidate, config, RewardHelper.Read(entry.GetProperty("passReward")).Concat(drops));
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
        if (systemId != 996)
            throw new GameplayException("该系统点击功能尚未接通。");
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

    /// <summary>按GameLogic.doUpdateClickState的条数及编号、状态布局发送真实点击事实。</summary>
    /// <param name="session">接收状态的会话。</param><param name="role">已提交角色。</param>
    /// <returns>原生S0/66发送完成任务。</returns>
    private Task SendDragonDungeonSystemClickStateAsync(ClientSession session, RoleInfo role)
    {
        // 只恢复本期已实现的996；不把未知点击系统批量标成已完成。
        bool unlocked = role.Game.Claims.Contains(DragonDungeonHelper.AncestralBossClaim);
        return SendAsync(session, 0, 66, Integers(1, 996, unlocked ? 1 : 0));
    }

    /// <summary>个人档位使用自身准确条件，不以共享地图的普通档条件替代高级档资格。</summary>
    /// <param name="role">当前角色或保存候选。</param><param name="entry">PersonalFbConfig条目。</param>
    private void RequirePersonalDharmaConditions(RoleInfo role, JsonElement entry)
    {
        if (!entry.TryGetProperty("cond", out JsonElement groups) ||
            groups.ValueKind != JsonValueKind.Array || groups.GetArrayLength() == 0 ||
            !groups.EnumerateArray().Any(group => GameplayConditionHelper.Satisfied(role, config, group)))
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
                candidate.InstanceId = target.InstanceId;
                candidate.MapId = target.SceneId;
                candidate.X = x; candidate.Y = y; candidate.Direction = 0;
                MainlandHelper.OnMapEntered(candidate, config);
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
        after = roles.Get(session);
        try
        {
            await EnterSceneAsync(session, after);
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
                config.Table("NewLeadBossConfig").GetProperty("3").EnumerateObject()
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
        else
            rewards.AddRange(DragonDungeonHelper.RollMonsterRewards(candidate, config, monster.Spawn.MonsterId));
        if (personal)
        {
            attempt!.Rewards.AddRange(rewards);
            int expected = attempt.Kind == 73 ? config.Table("DragonSoulFbBossConfig")
                .GetProperty(attempt.Index.ToString()).EnumerateObject().Count() : 1;
            if (attempt.Killed.Count >= expected)
            {
                attempt.Completed = true;
                if (attempt.Kind == 73)
                {
                    JsonElement entry = DragonDungeonHelper.Soul(config, attempt.Index);
                    rewards.AddRange(RewardHelper.Read(entry.GetProperty("passReward")));
                    candidate.Game.DragonDungeons.SoulCleared.Add(attempt.Index);
                    if (completedAt - attempt.StartedAt <=
                        CombatEffectHelper.Number(entry, "passTime", 900) * 1000L)
                        candidate.Game.DragonDungeons.SoulSweepUnlocked.Add(attempt.Index);
                }
            }
        }
        // 副本直接入包与死亡事实同次提交，统一地物生成必须跳过本模块防止双发。
        RewardHelper.Apply(candidate, config, rewards);
    }

    /// <summary>严格解析仅包含两个int的客户端请求，拒绝多余参数。</summary>
    /// <param name="body">固定8字节正文。</param><returns>两个有符号整数。</returns>
    private static (int First, int Second) DragonTwoInts(byte[] body)
    {
        if (body.Length != 8) throw new InvalidDataException("副本请求必须包含两个int。");
        return (BinaryPrimitives.ReadInt32LittleEndian(body),
            BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4)));
    }
}
