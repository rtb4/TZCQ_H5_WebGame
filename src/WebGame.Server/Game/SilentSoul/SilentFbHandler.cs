using System.Text.Json;
using Google.Protobuf;

namespace WebGame.Server;

/// <summary>
/// 剑魂秘境入口、扫荡与结算。请求号取自固定客户端系统61：
/// 2挑战、3扫荡、8扫荡回收；状态为1信息、3结果、4剩余怪物数。
/// </summary>
public sealed partial class NetworkEngine
{
    /// <summary>本次已推送结果的挑战编号，避免同一挑战重复打开结算窗口。</summary>
    private readonly HashSet<long> silentFbResultsSent = [];
    /// <summary>保护结果去重集合的简短同步锁。</summary>
    private readonly object silentFbResultLock = new();

    /// <summary>绑定剑魂秘境的挑战、扫荡与回收请求。</summary>
    private void RegisterSilentFbHandlers()
    {
        RegisterProtobuf(61, 2, SilentFbProtocol.c2sSilentFbChallenge.Parser,
            ChallengeSilentFbAsync, rejectUnknownFields: true);
        RegisterProtobuf(61, 3, SilentFbProtocol.c2sSilentFbSweep.Parser,
            SweepSilentFbAsync, rejectUnknownFields: true);
        RegisterProtobuf(61, 8, SilentFbProtocol.c2sSilentRewardRecycles.Parser,
            RecycleSilentFbAsync, rejectUnknownFields: true);
    }

    /// <summary>处理一层挑战：复验条件与次数后按个人副本传送并建立整层实体。</summary>
    /// <param name="session">持账号门的会话。</param><param name="request">准确层号。</param>
    /// <returns>入场、状态与怪物数下发完成的任务。</returns>
    private async Task ChallengeSilentFbAsync(ClientSession session, SilentFbProtocol.c2sSilentFbChallenge request)
    {
        if (MainlandTrialIsActive(session))
            throw new GameplayException("渡劫期间不能进入剑魂秘境。");
        int layer = request.Layer;
        RoleInfo role = roles.Get(session);
        if (role.Hp <= 0)
            throw new GameplayException("角色死亡后不能挑战剑魂秘境。");
        JsonElement entry = SilentFbHelper.Entry(config, layer);
        int instance = SilentFbHelper.Instance(layer);
        if (!config.IsOpenMap(instance, instance))
            throw new GameplayException("该剑魂秘境尚未开放。");
        RequireSilentFbAccess(role, entry, layer);
        SceneInfo map = config.GetMap(instance, instance);
        int returnInstance = role.InstanceId, returnScene = role.MapId;
        await CommitGameplayAsync(session, candidate =>
        {
            // 保存候选上重算，避免连续点击或跨日瞬间绕过次数与条件。
            RequireSilentFbAccess(candidate, entry, layer);
            bool free = CombatEffectHelper.Number(entry, "free") == 1 &&
                !SilentFbHelper.Passed(candidate, layer);
            SilentFbHelper.Begin(candidate, layer, !free);
            candidate.Game.Counters[SilentFbHelper.ReturnInstanceKey] = returnInstance;
            candidate.Game.Counters[SilentFbHelper.ReturnSceneKey] = returnScene;
        });
        // 内部来源的层条件已在候选上复验，传送只承担落点与场景切换。
        await TransferSceneAsync(session, map, false, SilentFbHelper.Landing(config, map));
        await SendSilentFbStateAsync(session, roles.Get(session));
        await SendSilentFbMonsterCountAsync(session, roles.Get(session));
    }

    /// <summary>核对层配置声明的条件与当日次数；首次免费层不占用次数。</summary>
    /// <param name="role">权威角色或保存候选。</param><param name="entry">层配置。</param><param name="layer">层号。</param>
    private void RequireSilentFbAccess(RoleInfo role, JsonElement entry, int layer)
    {
        if (entry.TryGetProperty("cond", out JsonElement conditions))
            GameplayConditionHelper.Require(role, config, conditions);
        bool free = CombatEffectHelper.Number(entry, "free") == 1 && !SilentFbHelper.Passed(role, layer);
        if (!free && SilentFbHelper.Used(role) >= SilentFbHelper.DailyLimit(role, config))
            throw new GameplayException("今日剑魂秘境挑战次数不足。");
    }

    /// <summary>扫荡已通关层：复验特权与次数后按真实怪物奖励抽取并下发原生结果。</summary>
    /// <param name="session">持账号门的会话。</param><param name="request">准确层号。</param>
    /// <returns>奖励入包与S61/8下发完成的任务。</returns>
    private async Task SweepSilentFbAsync(ClientSession session, SilentFbProtocol.c2sSilentFbSweep request)
    {
        if (MainlandTrialIsActive(session))
            throw new GameplayException("渡劫期间不能扫荡剑魂秘境。");
        int layer = request.Layer;
        JsonElement entry = SilentFbHelper.Entry(config, layer);
        List<RewardInfo> drops = [];
        RoleInfo after = await CommitGameplayAsync(session, candidate =>
        {
            if (candidate.Hp <= 0)
                throw new GameplayException("角色死亡后不能扫荡剑魂秘境。");
            if (!SilentFbHelper.Passed(candidate, layer))
                throw new GameplayException("该层尚未通关，无法扫荡。");
            if (!SilentFbHelper.CanSweep(candidate, config))
                throw new GameplayException("扫荡特权尚未激活。");
            if (SilentFbHelper.Used(candidate) >= SilentFbHelper.DailyLimit(candidate, config))
                throw new GameplayException("今日剑魂秘境挑战次数不足。");
            SilentFbHelper.RefreshDay(candidate);
            candidate.Game.Counters[SilentFbHelper.UsedKey] =
                candidate.Game.Counters.GetValueOrDefault(SilentFbHelper.UsedKey) + 1;
            foreach (int monsterId in SilentFbHelper.MonsterIds(config, layer))
                drops.AddRange(DragonDungeonHelper.RollMonsterRewards(candidate, config, monsterId));
            RewardHelper.Apply(candidate, config,
                RewardHelper.Read(entry.GetProperty("passReward")).Concat(drops));
        });
        await SendSilentFbStateAsync(session, after);
        await SendSilentSweepResultAsync(session, layer,
            RewardHelper.Read(entry.GetProperty("passReward")).Concat(drops).ToArray());
    }

    /// <summary>接受扫荡后的原生回收清单；服务端已按真实奖励入包，不重复扣除或发放。</summary>
    /// <param name="session">会话。</param><param name="request">回收与熔炼清单。</param>
    /// <returns>完成的任务。</returns>
    private Task RecycleSilentFbAsync(ClientSession session, SilentFbProtocol.c2sSilentRewardRecycles request)
    {
        // 客户端在结果窗口展示后请求回收；回收由统一背包回收规则处理，此处只确认连接仍有效。
        _ = session;
        _ = request;
        return Task.CompletedTask;
    }

    /// <summary>下发当日已用次数与已通关层，客户端据此计算剩余次数并显示免费层。</summary>
    /// <param name="session">会话。</param><param name="role">已保存角色。</param>
    /// <returns>发送完成的任务。</returns>
    private Task SendSilentFbStateAsync(ClientSession session, RoleInfo role)
    {
        SilentFbProtocol.s2cSilentFbInfo info = new() { Count = SilentFbHelper.Used(role) };
        for (int layer = 1; layer <= 10; layer++)
            if (SilentFbHelper.Passed(role, layer))
                info.Challenge.Add(new SilentFbProtocol.keyValueProto { Key = layer, Value = 1 });
        return SendAsync(session, SilentFbHelper.SystemId, 1, info.ToByteArray());
    }

    /// <summary>下发当前层的剩余怪物数量。</summary>
    /// <param name="session">会话。</param><param name="role">已保存角色。</param>
    /// <returns>发送完成的任务。</returns>
    private Task SendSilentFbMonsterCountAsync(ClientSession session, RoleInfo role)
    {
        int layer = SilentFbHelper.ActiveLayer(role);
        int remaining = layer == 0 ? 0 :
            Math.Max(0, SilentFbHelper.Total(config, layer) - SilentFbHelper.Killed(role));
        return SendAsync(session, SilentFbHelper.SystemId, 4,
            new SilentFbProtocol.s2cSilentFbMonsterCount { MonsterCount = remaining }.ToByteArray());
    }

    /// <summary>推送通关结果窗口，奖励为配置声明的已入包资源。</summary>
    /// <param name="session">会话。</param><param name="layer">层号。</param>
    /// <returns>发送完成的任务。</returns>
    private async Task SendSilentFbResultAsync(ClientSession session, int layer)
    {
        SilentFbProtocol.s2cSilentFbResult result = new() { Success = 1, Layer = layer };
        foreach (RewardInfo reward in SilentFbHelper.PassRewards(config, layer))
            result.Rewards.Add(new SilentFbProtocol.rewardProto
            {
                Type = (int)reward.Type, Id = (int)reward.Id, Count = (int)reward.Count
            });
        foreach (int monsterId in SilentFbHelper.MonsterIds(config, layer))
            result.Monsters.Add(new SilentFbProtocol.keyValueProto { Key = monsterId, Value = 1 });
        await SendAsync(session, SilentFbHelper.SystemId, 3, result.ToByteArray());
    }

    /// <summary>推送扫荡结果，货币与道具分别按原生字段下发。</summary>
    /// <param name="session">会话。</param><param name="layer">层号。</param>
    /// <param name="rewards">本次真实入包资源。</param>
    /// <returns>发送完成的任务。</returns>
    private async Task SendSilentSweepResultAsync(ClientSession session, int layer, IReadOnlyList<RewardInfo> rewards)
    {
        SilentFbProtocol.s2cSilentSweepResult result = new() { Layer = layer };
        foreach (IGrouping<(long Type, long Id), RewardInfo> group in rewards.GroupBy(
                     reward => (reward.Type, reward.Id)))
        {
            SilentFbProtocol.keyValueIntDouble row = new()
            {
                Key = (int)group.Key.Id, Value = group.Sum(reward => reward.Count)
            };
            if (group.Key.Type == 0)
                result.Currency.Add(row);
            else
                result.Items.Add(row);
        }
        foreach (int monsterId in SilentFbHelper.MonsterIds(config, layer))
            result.Monsters.Add(new SilentFbProtocol.keyValueProto { Key = monsterId, Value = 1 });
        await SendAsync(session, SilentFbHelper.SystemId, 8, result.ToByteArray());
    }

    /// <summary>角色时钟推进秘境：同步剩余怪物数，通关后推送结果并送回原地图。</summary>
    /// <param name="session">已持账号门的会话。</param>
    /// <returns>必要下发与离场完成的任务。</returns>
    private async Task AdvanceSilentFbAsync(ClientSession session)
    {
        RoleInfo role = roles.Peek(session);
        int layer = SilentFbHelper.ActiveLayer(role);
        if (layer == 0) return;
        if (!SilentFbHelper.IsMap(role.InstanceId, role.MapId))
        {
            // 普通切图离开秘境后释放本次进度，不消耗或补发任何奖励。
            await CommitGameplayAsync(session, candidate => SilentFbHelper.End(candidate));
            await SendSilentFbStateAsync(session, roles.Get(session));
            return;
        }
        if (role.Game.Counters.GetValueOrDefault(SilentFbHelper.DoneKey) == 0)
        {
            if (session.RoleTimerTicks % 10 == 0)
                await SendSilentFbMonsterCountAsync(session, role);
            return;
        }
        int claim = role.Game.Counters.GetValueOrDefault(SilentFbHelper.ClaimKey);
        bool send;
        lock (silentFbResultLock) send = silentFbResultsSent.Add(claim);
        if (send)
            await SendSilentFbResultAsync(session, layer);
        SceneInfo target = ReturnSilentFbMap(role);
        await TransferSceneAsync(session, target, false, null);
        RoleInfo after = await CommitGameplayAsync(session, candidate =>
        {
            SilentFbHelper.End(candidate);
            // 通关后按主城复活规则补满，避免留在已重建的秘境实例里。
            candidate.Hp = candidate.HpMax;
            candidate.Mp = candidate.MpMax;
        });
        lock (silentFbResultLock) silentFbResultsSent.Remove(claim);
        await SendSilentFbStateAsync(session, after);
        await SendSilentFbMonsterCountAsync(session, after);
    }

    /// <summary>计算通关后的返回地图：优先入场前公开地图，否则回到主城。</summary>
    /// <param name="role">当前角色。</param>
    /// <returns>已开放的返回场景。</returns>
    private SceneInfo ReturnSilentFbMap(RoleInfo role)
    {
        int instance = role.Game.Counters.GetValueOrDefault(SilentFbHelper.ReturnInstanceKey);
        int scene = role.Game.Counters.GetValueOrDefault(SilentFbHelper.ReturnSceneKey);
        if (instance > 0 && scene > 0 && config.IsOpenMap(instance, scene) &&
            !SilentFbHelper.IsMap(instance, scene))
            return config.GetMap(instance, scene);
        return config.GetMap(50003, 7003);
    }

    /// <summary>处理原生退出副本：在秘境中时结束挑战并送回原地图。</summary>
    /// <param name="session">会话。</param><returns>属于本模块并已完成离场时为真。</returns>
    private async Task<bool> TryExitSilentFbAsync(ClientSession session)
    {
        RoleInfo role = roles.Get(session);
        if (SilentFbHelper.ActiveLayer(role) == 0 && !SilentFbHelper.IsMap(role.InstanceId, role.MapId))
            return false;
        SceneInfo target = ReturnSilentFbMap(role);
        await TransferSceneAsync(session, target, false, null);
        RoleInfo after = await CommitGameplayAsync(session, SilentFbHelper.End);
        await SendSilentFbStateAsync(session, after);
        await SendSilentFbMonsterCountAsync(session, after);
        return true;
    }

    /// <summary>登录归一化：秘境实例不持久保留，重登统一回到原地图或主城。</summary>
    /// <param name="role">登录候选角色。</param>
    internal void NormalizeSilentFbLogin(RoleInfo role)
    {
        int layer = SilentFbHelper.ActiveLayer(role);
        if (layer == 0 && !SilentFbHelper.IsMap(role.InstanceId, role.MapId)) return;
        SceneInfo target = ReturnSilentFbMap(role);
        role.InstanceId = target.InstanceId;
        role.MapId = target.SceneId;
        (role.X, role.Y) = SilentFbHelper.Landing(config, target);
        role.Direction = 0;
        SilentFbHelper.End(role);
    }

    /// <summary>把一次已确认死亡转交给秘境进度，公共地图直接忽略。</summary>
    /// <param name="candidate">击杀者角色候选。</param><param name="monster">已确认死亡的实体。</param>
    private void ApplySilentFbKill(RoleInfo candidate, MonsterInfo monster) =>
        SilentFbHelper.ApplyKill(candidate, config, monster.InstanceId, monster.SceneId,
            monster.SceneOwnerActorId, monster.Spawn.Key);

    /// <summary>秘境是个人副本：只有挑战者本人取得场景归属与独占怪物。</summary>
    /// <param name="role">角色事实。</param>
    /// <returns>归属角色标识；不在秘境时为零。</returns>
    internal long SilentFbOwnerActorId(RoleInfo role) =>
        SilentFbHelper.ActiveLayer(role) > 0 && SilentFbHelper.IsMap(role.InstanceId, role.MapId)
            ? role.ActorId : 0;

    /// <summary>离开秘境后移除本角色的整层运行实例，不再保留已完成或已放弃的怪物。</summary>
    /// <param name="session">持账号门的会话。</param>
    /// <returns>运行实例清理完成的任务。</returns>
    private async Task CleanupSilentFbAsync(ClientSession session)
    {
        RoleInfo? role = roles.Find(session.ActorId);
        int layer = role is null ? 0 : SilentFbHelper.ActiveLayer(role);
        if (role is null || layer == 0) return;
        int instance = SilentFbHelper.Instance(layer);
        if (role.InstanceId == instance && role.MapId == instance) return;
        SemaphoreSlim gate = CombatGate(instance, instance, role.ActorId);
        await gate.WaitAsync();
        try
        {
            if (!monsters.TryRemove((instance, instance, role.ActorId), out List<MonsterInfo>? list)) return;
            foreach (MonsterInfo monster in list)
            {
                // 共享场景调度器下个回调看到Removed后跳过，不再生成攻击或掉落。
                monster.Removed = true;
                monster.Combat.Effects.Clear();
                foreach (GroundItemInfo item in monster.Drops) RemoveGroundItem(item.Uid);
                monster.Drops.Clear();
            }
        }
        finally { gate.Release(); }
    }
}
