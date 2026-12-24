using System.Globalization;
using System.Text.Json;
using Google.Protobuf;
using WebGame.Server.SilentFbProtocol;

namespace WebGame.Server;

/// <summary>
/// 剑魂秘境（PackageID.SilentFb=61）协议入口：
/// C61/2 挑战进入副本、C61/3 扫荡、C61/8 自动回收/熔炼结算；S61/1 信息、S61/4 剩余怪物数、S61/8 扫荡结果。
/// 对齐主包 630994 SilentFbCC / 214683 SilentFbPanel / 816355 SilentFbResultWin；S61/3 通关结算已注册；
/// 61/5/6/7 与 S61/5 沉默首爆由 SilentFirstHandler.cs 注册（r197）；r214 扫荡接入 SpecialAttr(505) 双爆（每只怪两轮抽取）；
/// r216 接入特权 305/306（item 21245/21246 沉默秘境送灵符/送材料）扫荡与真实通关结算额外奖励（33×100000 / 300014×30）。
/// </summary>
public sealed partial class NetworkEngine
{
    /// <summary>登记 C61/2、C61/3、C61/8（客户端 sendChallenge 发 2/3，收到 S61/8 后自动发 8）。</summary>
    private void RegisterSilentFbHandlers()
    {
        RegisterProtobuf(SilentFbHelper.PackageId, 2, c2sSilentFbChallenge.Parser,
            ChallengeSilentFbAsync, rejectUnknownFields: true);
        RegisterProtobuf(SilentFbHelper.PackageId, 3, c2sSilentFbSweep.Parser,
            SweepSilentFbAsync, rejectUnknownFields: true);
        RegisterProtobuf(SilentFbHelper.PackageId, 8, c2sSilentRewardRecycles.Parser,
            SilentFbRewardRecyclesAsync, rejectUnknownFields: true);
    }

    /// <summary>
    /// C61/2 挑战：校验层号、进入条件、每日次数（首次免费层除外），在切图事务内扣次并记录进入层，
    /// 由 TransferSceneAsync→EnterSceneAsync 推送 S61/1 与 S61/4（初始怪物数）。
    /// </summary>
    /// <param name="session">持账号门的会话。</param>
    /// <param name="request">仅含层号的挑战请求。</param>
    /// <returns>入场切图与保存完成任务。</returns>
    private async Task ChallengeSilentFbAsync(ClientSession session, c2sSilentFbChallenge request)
    {
        if (MainlandTrialIsActive(session))
            throw new GameplayException("渡劫期间不能进入其他副本。");
        RoleInfo role = roles.Get(session);
        if (role.Hp <= 0)
            throw new GameplayException("角色死亡后不能挑战副本。");
        int layer = request.Layer;
        if (!SilentFbHelper.TryLayer(config, layer, out JsonElement entry, out int fbId))
            throw new GameplayException("秘境层数配置不存在。");
        if (!SilentFbHelper.CanChallenge(role, config, layer, out string tip))
            throw new GameplayException(tip);
        if (!SilentFbHelper.IsFreeFirst(role, config, layer, entry) && SilentFbHelper.RemainCount(role, config) <= 0)
            throw new GameplayException("今日挑战次数已用完");
        SceneInfo target = config.GetMap(fbId, fbId);
        if (!SilentFbHelper.IsMap(config, target.InstanceId, target.SceneId))
            throw new GameplayException("剑魂秘境地图尚未开放。");
        bool freeUsed = false;
        await TransferSceneAsync(session, target, false, null, candidate =>
        {
            if (!SilentFbHelper.TryLayer(config, layer, out JsonElement row, out _))
                throw new GameplayException("秘境层数配置不存在。");
            if (!SilentFbHelper.CanChallenge(candidate, config, layer, out string blocked))
                throw new GameplayException(string.IsNullOrWhiteSpace(blocked) ? "尚未满足该层秘境的进入条件。" : blocked);
            freeUsed = SilentFbHelper.ConsumeAttempt(candidate, config, layer, row);
            // 进入 36801..36810 的 OnMapEntered（重置本轮击杀/记录进入时刻）由 TransferSceneAsync 统一切图事务处理。
        });
        RoleInfo after = roles.Get(session);
        UIMessage.SendLogger(
            $"剑魂秘境挑战：角色{after.ActorId} 进入第{layer}层（{fbId}） {(freeUsed ? "首次免费" : "消耗次数1")} " +
            $"今日已用{SilentFbHelper.DoneToday(after)} 剩余{SilentFbHelper.RemainCount(after, config)}（r191 C61/2）");
    }

    /// <summary>
    /// C61/3 扫荡：复验层/条件/扫荡特权 SpecialAttr(85) 与次数后，一次事务内消费资格并按该层
    /// passReward 与每只配置怪物 RollMonsterRewards 实际发放奖励，保存成功后推送 S61/8 与 S61/1。
    /// </summary>
    /// <param name="session">持账号门的会话。</param>
    /// <param name="request">含必需层号的扫荡请求。</param>
    /// <returns>发奖、S61/8/S61/1 推送与日志任务。</returns>
    private async Task SweepSilentFbAsync(ClientSession session, c2sSilentFbSweep request)
    {
        if (MainlandTrialIsActive(session))
            throw new GameplayException("渡劫期间不能扫荡副本。");
        int layer = request.Layer;
        RoleInfo before = roles.Get(session);
        List<RewardInfo> applied = [];
        Dictionary<int, int> killed = [];
        List<RewardInfo> bonusUsed = [];
        bool freeUsed = false;
        bool doubleDropUsed = false;
        RoleInfo after = await CommitGameplayAsync(session, candidate =>
        {
            applied.Clear();
            killed.Clear();
            bonusUsed.Clear();
            if (!SilentFbHelper.TryLayer(config, layer, out JsonElement entry, out _))
                throw new GameplayException("秘境层数配置不存在。");
            if (!SilentFbHelper.CanChallenge(candidate, config, layer, out string tip))
                throw new GameplayException(tip);
            if (!SilentFbHelper.IsSweepEntitled(candidate, config))
                throw new GameplayException("扫荡特权尚未生效。");
            freeUsed = SilentFbHelper.ConsumeAttempt(candidate, config, layer, entry);
            List<RewardInfo> rewards = [];
            if (entry.TryGetProperty("passReward", out JsonElement pass) && pass.ValueKind == JsonValueKind.Array)
                rewards.AddRange(RewardHelper.Read(pass));
            // r214 沉默秘境双爆：SpecialAttr(505) 生效时扫荡每只配置怪物执行两轮 RollMonsterRewards（击杀模板计数仍按点位一次）。
            bool doubleDrop = SilentFbHelper.DoubleDropActive(candidate, config);
            doubleDropUsed = doubleDrop;
            int rewardRounds = doubleDrop ? 2 : 1;
            foreach (int monsterId in SilentFbHelper.MonsterIds(config, layer))
            {
                killed[monsterId] = killed.GetValueOrDefault(monsterId) + 1;
                for (int round = 0; round < rewardRounds; round++)
                    rewards.AddRange(DragonDungeonHelper.RollMonsterRewards(candidate, config, monsterId));
            }
            // r216 特权 305/306 额外奖励：每次扫荡追加一次（不随双爆轮数翻倍），与基础奖励同事务入账。
            List<RewardInfo> bonus = SilentFbHelper.PrivilegeBonusRewards(candidate, config);
            bonusUsed.AddRange(bonus);
            rewards.AddRange(bonus);
            // 扫荡按每只怪物 RollMonsterRewards 抽取首爆装备时登记沉默首爆（r197）。
            RewardHelper.Apply(candidate, config, rewards, monsterDrop: true);
            applied.AddRange(rewards);
        });
        s2cSilentSweepResult result = new() { Layer = layer };
        foreach (IGrouping<int, RewardInfo> group in applied.Where(value => value.Type == 0 && value.Id != 0).GroupBy(value => value.Id))
            result.Currency.Add(new KeyValueIntDouble { Key = group.Key, Value = group.Sum(value => (double)value.Count) });
        foreach (IGrouping<int, RewardInfo> group in applied.Where(value => value.Type == 1).GroupBy(value => value.Id))
            result.Items.Add(new KeyValueIntDouble { Key = group.Key, Value = group.Sum(value => (double)value.Count) });
        foreach ((int monsterId, int count) in killed.OrderBy(pair => pair.Key))
            result.Monsters.Add(new KeyValueProto { Key = monsterId, Value = count });
        await SendAsync(session, SilentFbHelper.PackageId, 8, result.ToByteArray());
        await SendSilentFbStateAsync(session, after);
        string bonusText = bonusUsed.Count == 0 ? "无"
            : string.Join("、", bonusUsed.Select(item => $"{item.Type}:{item.Id}x{item.Count}"));
        UIMessage.SendLogger(
            $"剑魂秘境扫荡：角色{after.ActorId} 第{layer}层 {(freeUsed ? "首次免费" : "消耗次数1")} " +
            $"击杀模板{killed.Count}种 货币{result.Currency.Count}项 物品{result.Items.Count}项 " +
            $"双爆{(doubleDropUsed ? "开启" : "关闭")} 掉落轮数{(doubleDropUsed ? 2 : 1)} " +
            $"额外特权[{bonusText}] 今日已用{SilentFbHelper.DoneToday(after)} " +
            $"剩余{SilentFbHelper.RemainCount(after, config)}（r191 C61/3 r214 双爆 r216 特权305/306）");
    }

    /// <summary>
    /// C61/8 自动回收/熔炼结算：客户端收到 S61/8 后自动回发 RecycleCC 逐项回收选择与 SmeltCC 类别熔炼选择；
    /// 事务内校验已选/数量/配置并按主背包优先、UID 降序 LIFO 扣物，复用 RecycleHelper.Apply 与 SmeltHelper.Apply
    /// 真实发奖；成功由 NotifyGameplayAsync 同步背包/货币并写 r196 日志。空选择直接忽略，非法请求回滚并提示。
    /// </summary>
    /// <param name="session">持账号门的当前会话。</param>
    /// <param name="request">回收入口（recycles）与熔炼（smelts）的 itemId→count 列表。</param>
    /// <returns>事务提交与日志记录完成的任务。</returns>
    private async Task SilentFbRewardRecyclesAsync(ClientSession session, c2sSilentRewardRecycles request)
    {
        if (request.Recycles.Count == 0 && request.Smelts.Count == 0) return;
        SilentFbHelper.SilentFbRecycleResult? result = null;
        await CommitGameplayAsync(session, candidate =>
            result = SilentFbHelper.ApplyRewardRecycles(candidate, config, request));
        RoleInfo after = roles.Get(session);
        SilentFbHelper.SilentFbRecycleResult settled = result!;
        static string Format(IEnumerable<RewardInfo> rewards) =>
            string.Join("/", rewards.Select(reward => $"{reward.Type}:{reward.Id}x{reward.Count}"));
        UIMessage.SendLogger(
            $"剑魂秘境回收结算：角色{after.ActorId} 回收{settled.RecycleItems}种{settled.RecycleCount}件 " +
            $"基础[{(settled.RecycleRewards.Length == 0 ? "无" : Format(settled.RecycleRewards))}] " +
            $"额外[{(settled.RecycleAdditionalRewards.Length == 0 ? "无" : Format(settled.RecycleAdditionalRewards))}] " +
            $"熔炼{settled.SmeltItems}种{settled.SmeltCount}件 产出[{(settled.SmeltRewards.Length == 0 ? "无" : Format(settled.SmeltRewards))}]（r196 C61/8 结算）");
    }

    /// <summary>进入场景后推送 S61/1 信息（今日已用/已挑战层）；位于 36801..36810 时补发 S61/4 剩余怪物数与 S1/13 挑战倒计时。</summary>
    /// <param name="session">当前就绪会话。</param>
    /// <param name="role">已完成入场的角色快照。</param>
    /// <returns>S61/1（及副本内 S61/4/S1/13）发送任务。</returns>
    private async Task SendSilentFbStateAsync(ClientSession session, RoleInfo role)
    {
        await SendAsync(session, SilentFbHelper.PackageId, 1, SilentFbHelper.Info(role, config).ToByteArray());
        if (SilentFbHelper.IsMap(config, role.InstanceId, role.MapId))
        {
            int layer = SilentFbHelper.LayerOf(config, role.InstanceId);
            s2cSilentFbMonsterCount count = new()
            {
                MonsterCount = SilentFbHelper.RemainingCount(role, config, layer)
            };
            await SendAsync(session, SilentFbHelper.PackageId, 4, count.ToByteArray());
            await SendSilentFbTimeAsync(session, role);
        }
    }

    /// <summary>
    /// 下发 S1/13（Guanqia.postFbTime）：[fbId, 剩余秒数, 进入时刻]，对齐 UserFb.postFbTime 的
    /// record[fbId]=serverTime+1000*剩余秒数 与 NavSilentFbView 的“剩余挑战时间：$$”显示。
    /// </summary>
    private Task SendSilentFbTimeAsync(ClientSession session, RoleInfo role) =>
        SendAsync(session, 1, 13, Integers(role.InstanceId,
            SilentFbHelper.RemainingSeconds(config, role), checked((int)SilentFbHelper.EnterAt(role))));

    /// <summary>离开剑魂秘境时下发该副本剩余时间 0，清除客户端 iFb.record[fbId] 倒计时记录。</summary>
    private Task ClearSilentFbTimeAsync(ClientSession session, int fbId) =>
        SendAsync(session, 1, 13, Integers(fbId, 0, 0));

    /// <summary>
    /// 真实击杀后推送：S61/4 剩余怪物数；通关时（剩余 0）推送 S61/3 {success=1,layer,rewards=passReward,monsters}
    /// 并记录 r194 日志。客户端 postSilentFbResult 置 challengeMap[layer]=1 并打开 SilentFbResultWin。
    /// </summary>
    /// <param name="session">持账号门的击杀会话。</param>
    /// <param name="role">已提交击杀进度的角色快照。</param>
    /// <param name="result">候选内计算的击杀结果。</param>
    private async Task SendSilentFbKillAsync(ClientSession session, RoleInfo role,
        SilentFbHelper.SilentFbKillResult result)
    {
        await SendAsync(session, SilentFbHelper.PackageId, 4,
            new s2cSilentFbMonsterCount { MonsterCount = result.Remaining }.ToByteArray());
        if (!result.Completed)
        {
            UIMessage.SendLogger(
                $"剑魂秘境击杀：角色{role.ActorId} 第{result.Layer}层 剩余怪物{result.Remaining}只（r194 击杀计数）");
            return;
        }
        s2cSilentFbResult packet = new() { Success = 1, Layer = result.Layer };
        foreach (RewardInfo reward in result.Rewards)
            packet.Rewards.Add(new RewardProto
            {
                Type = reward.Type, Id = reward.Id, Count = checked((int)reward.Count)
            });
        packet.Monsters.AddRange(result.Monsters);
        await SendAsync(session, SilentFbHelper.PackageId, 3, packet.ToByteArray());
        await SendAsync(session, SilentFbHelper.PackageId, 1, SilentFbHelper.Info(role, config).ToByteArray());
        string bonusText = result.BonusRewards.Length == 0 ? "无"
            : string.Join("、", result.BonusRewards.Select(item => $"{item.Type}:{item.Id}x{item.Count}"));
        UIMessage.SendLogger(
            $"剑魂秘境通关：角色{role.ActorId} 第{result.Layer}层 击杀模板{result.Monsters.Length}种 " +
            $"通关奖励{result.Rewards.Length}项 额外特权[{bonusText}]（r194 S61/3 通关结算 r216 特权305/306）");
    }

    /// <summary>
    /// 每秒检查剑魂秘境挑战倒计时（InstanceConfig.remainTime=5→300 秒，测试环境变量可覆盖）；
    /// 到期强制传回盟重省 50003/7003（死亡按主城复活恢复血蓝）并清理本轮状态、个人怪物与客户端 S1/13 记录。
    /// </summary>
    /// <param name="session">持账号门的在线会话。</param>
    /// <returns>到期强制离场或无事返回的任务。</returns>
    private async Task AdvanceSilentFbAsync(ClientSession session)
    {
        RoleInfo role = roles.Peek(session);
        if (!SilentFbHelper.IsMap(config, role.InstanceId, role.MapId)) return;
        if (session.RoleTimerTicks % 10 != 0) return;
        if (!SilentFbHelper.IsExpired(role, config)) return;
        long actorId = role.ActorId;
        await TransferDragonDungeonAsync(session, config.GetMap(50003, 7003), candidate =>
        {
            SilentFbHelper.ClearRun(candidate);
            if (candidate.Hp <= 0)
            {
                candidate.Hp = candidate.HpMax;
                candidate.Mp = candidate.MpMax;
            }
        });
        UIMessage.SendLogger($"剑魂秘境强制离场：角色{actorId} 挑战倒计时到期，已返回盟重省（r194 倒计时离场）");
    }

    /// <summary>原生 C1/4 退出副本：位于 36801..36810 时返回盟重省并清理本轮状态/怪物，返回是否接管。</summary>
    /// <param name="session">持账号门的会话。</param>
    /// <returns>是否属于剑魂秘境退出。</returns>
    private async Task<bool> TryExitSilentFbAsync(ClientSession session)
    {
        RoleInfo before = roles.Get(session);
        if (!SilentFbHelper.IsMap(config, before.InstanceId, before.MapId)) return false;
        await TransferDragonDungeonAsync(session, config.GetMap(50003, 7003), candidate =>
        {
            SilentFbHelper.ClearRun(candidate);
            if (candidate.Hp <= 0)
            {
                candidate.Hp = candidate.HpMax;
                candidate.Mp = candidate.MpMax;
            }
        });
        UIMessage.SendLogger($"剑魂秘境退出：角色{before.ActorId} 经原生退出返回盟重省（r194 C1/4）");
        return true;
    }

    /// <summary>普通切图/专属切图离开剑魂秘境后：清理该角色个人副本怪物（本轮状态已在切图事务清理，S1/13 由切图末尾清除）。</summary>
    /// <param name="session">持账号门的会话。</param><param name="before">切图前角色快照。</param>
    private async Task CleanupSilentFbAsync(ClientSession session, RoleInfo before)
    {
        if (!SilentFbHelper.IsMap(config, before.InstanceId, before.MapId)) return;
        RoleInfo? after = roles.Find(session.ActorId);
        if (after is not null && after.InstanceId == before.InstanceId && after.MapId == before.MapId) return;
        await RemoveSilentFbRuntimeAsync(before.ActorId, before.InstanceId, before.MapId);
    }

    /// <summary>在账号门到场景门顺序内摘除本角色剑魂秘境个人怪物，不影响其他角色实例。</summary>
    private async Task RemoveSilentFbRuntimeAsync(long actorId, int instanceId, int sceneId)
    {
        SemaphoreSlim gate = CombatGate(instanceId, sceneId, actorId);
        await gate.WaitAsync();
        try
        {
            if (!monsters.TryRemove((instanceId, sceneId, actorId), out List<MonsterInfo>? list)) return;
            foreach (MonsterInfo monster in list)
            {
                monster.Removed = true;
                monster.Combat.Effects.Clear();
                foreach (GroundItemInfo drop in monster.Drops) RemoveGroundItem(drop.Uid);
                monster.Drops.Clear();
            }
        }
        finally { gate.Release(); }
    }

    /// <summary>登录归一化：秘境位置若超时/缺少本轮进入状态则回盟重省并清理；有效挑战保留位置以恢复剩余怪物。</summary>
    /// <param name="role">发布前可修改的登录候选。</param>
    private void NormalizeSilentFbLogin(RoleInfo role)
    {
        if (!SilentFbHelper.IsMap(config, role.InstanceId, role.MapId))
        {
            if (SilentFbHelper.EnterAt(role) > 0 || role.Game.Counters.ContainsKey(SilentFbHelper.EnterLayerKey) ||
                role.Game.Counters.Keys.Any(key => key.StartsWith(SilentFbHelper.KillPrefix, StringComparison.Ordinal) ||
                    key.StartsWith(SilentFbHelper.PassedPrefix, StringComparison.Ordinal)))
                SilentFbHelper.ClearRun(role);
            return;
        }
        int layer = SilentFbHelper.LayerOf(config, role.InstanceId);
        if (SilentFbHelper.InCurrentRun(role, config, layer) && !SilentFbHelper.IsExpired(role, config))
            return;
        SceneInfo town = config.GetMap(50003, 7003);
        (int ax, int ay) = DragonDungeonHelper.Anchor(town);
        (int x, int y) = DragonDungeonHelper.Nearest(town, ax, ay);
        role.InstanceId = town.InstanceId;
        role.MapId = town.SceneId;
        role.X = x; role.Y = y; role.Direction = 0;
        SilentFbHelper.ClearRun(role);
    }
}
