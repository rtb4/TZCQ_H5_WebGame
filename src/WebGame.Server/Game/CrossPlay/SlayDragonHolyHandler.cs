using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 屠龙圣皇 / 上古神龙面板（客户端 KFSlayDragonHolyPanel，系统号 133 消息 76）。
/// 面板的五格完全由服务端主动下发的 133/76 填充：state 决定“已刷新/16点刷新”，
/// 归属者决定中间那块“虚位以待”还是显示玩家名，huntRankList[0] 决定“最高伤害”。
/// 服务端原来对 76 零注册、登录也不推，客户端 initLogin 只把五格填成 state=0、huntRankList=[]，
/// 所以面板永远是“虚位以待 + 没有最高伤害”，看起来像功能没做。
/// 这里按 DemonsBossShowConfig/1~5 逐格下发真实状态，并在击杀神龙后记录归属与最高伤害。
/// </summary>
public sealed partial class NetworkEngine
{
    /// <summary>133/76 上古神龙状态下行。</summary>
    private const int SlayDragonHolyInfoMsg = 76;

    /// <summary>上古神龙的归属与最高伤害记账；按怪物模板号索引。</summary>
    private sealed class SlayDragonHolyRecord
    {
        /// <summary>当前归属者（击杀神龙的角色）。</summary>
        public long BelongActorId;

        /// <summary>归属者名字，面板中间显示；为空时客户端显示“虚位以待”。</summary>
        public string BelongName = "";

        /// <summary>归属行会名，本服无行会固定空串。</summary>
        public string BelongGuild = "";

        /// <summary>最高伤害玩家角色ID。</summary>
        public long TopActorId;

        /// <summary>最高伤害玩家名字。</summary>
        public string TopName = "";

        /// <summary>最高伤害数值，取该龙的满血量作为一轮总伤害。</summary>
        public double TopHunt;
    }

    /// <summary>神龙归属记账：同一只龙只保留最近一次击杀的归属与最高伤害。</summary>
    private readonly ConcurrentDictionary<int, SlayDragonHolyRecord> slayDragonHoly = new();

    /// <summary>
    /// 记录一次神龙击杀：击杀者成为该龙的归属者，并按满血量记为其一轮总伤害（最高伤害）。
    /// </summary>
    /// <param name="monsterId">被击杀的神龙模板号（39301~39305 才记账）。</param>
    /// <param name="killer">击杀结算角色。</param>
    /// <param name="hpMax">该龙满血量。</param>
    internal void RecordSlayDragonHolyKill(int monsterId, RoleInfo killer, decimal hpMax)
    {
        if (!SlayDragonFieldHelper.IsDragonBoss(monsterId))
            return;
        SlayDragonHolyRecord record = slayDragonHoly.GetOrAdd(monsterId, _ => new SlayDragonHolyRecord());
        record.BelongActorId = killer.ActorId;
        record.BelongName = killer.Name;
        record.BelongGuild = "";
        record.TopActorId = killer.ActorId;
        record.TopName = killer.Name;
        record.TopHunt = (double)hpMax;
    }

    /// <summary>
    /// 下发 133/76：按 DemonsBossShowConfig/1~5 逐格推一条，状态取屠龙战场里该龙实体是否存活。
    /// </summary>
    /// <param name="session">当前会话。</param>
    /// <param name="sceneGateHeld">
    /// 调用方是否已经持有 187001/26001/0 的战斗门。战斗结算路径本身就是持门进入的，
    /// 这里再取一次同一把非重入门会造成自我死锁（攻击请求永不返回、客户端卡死在最后一帧血量）。
    /// </param>
    /// <returns>全部五格推送完成的任务。</returns>
    internal async Task SendSlayDragonHolyStateAsync(ClientSession session, bool sceneGateHeld = false)
    {
        RoleInfo role = roles.Get(session);
        Dictionary<int, (double Handle, double Hp)> alive = [];
        SemaphoreSlim gate = CombatGate(187001, 26001, 0);
        // 未持门时最多等 3 秒：万一别处还有同类重入，宁可少推一包也不能把账号门一起锁死。
        bool acquired = true;
        if (!sceneGateHeld)
            acquired = await gate.WaitAsync(TimeSpan.FromSeconds(3));
        if (!acquired)
        {
            UIMessage.SendLogger($"上古神龙：133/76 取场景门超时，跳过本次面板刷新（{role.Name}）。");
            return;
        }
        try
        {
            if (monsters.TryGetValue((187001, 26001, 0), out List<MonsterInfo>? entries))
            {
                foreach (MonsterInfo entity in entries)
                {
                    if (entity.Removed || entity.Hp <= 0)
                        continue;
                    if (!SlayDragonFieldHelper.IsDragonBoss(entity.Spawn.MonsterId))
                        continue;
                    alive[entity.Spawn.MonsterId] = ((double)entity.Handle, (double)entity.Hp);
                }
            }
        }
        finally
        {
            if (!sceneGateHeld)
                gate.Release();
        }
        JsonElement table = config.Table("DemonsBossShowConfig");
        for (int index = 1; index <= 5; index++)
        {
            if (!table.TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out JsonElement show) ||
                show.ValueKind != JsonValueKind.Object ||
                !show.TryGetProperty("monIds", out JsonElement mon) || mon.ValueKind != JsonValueKind.Number)
                continue;
            int monsterId = mon.GetInt32();
            if (monsterId <= 0)
                continue;
            alive.TryGetValue(monsterId, out (double Handle, double Hp) live);
            slayDragonHoly.TryGetValue(monsterId, out SlayDragonHolyRecord? record);
            // 归属记录是“上一轮谁打死的”，本轮被击杀后到下次刷新前归属保持，state 由实体存活判定。
            using GameByteWriter writer = new();
            writer.Int(index);
            writer.Int(live.Handle > 0 ? 1 : 0);
            writer.Int(monsterId);
            writer.Int(role.ServerId);
            writer.Double(live.Handle);
            writer.String(record?.BelongGuild ?? "");
            writer.String(record?.BelongName ?? "");
            writer.Double(record?.BelongActorId ?? 0);
            bool hasRank = record is { TopActorId: > 0 } && record.TopHunt > 0;
            writer.Int(hasRank ? 1 : 0);
            if (hasRank)
            {
                writer.Double(record!.TopActorId);
                writer.String(record.TopName);
                writer.Int(role.ServerId);
                writer.Double(record.TopHunt);
            }
            // playerList（场内角色）留空：面板只用它判断“我在场内”，不参与显示。
            writer.Int(0);
            await SendAsync(session, SlayDragonFieldHelper.SystemId, SlayDragonHolyInfoMsg, writer.ToArray());
        }
    }

    /// <summary>
    /// 登录后约1.5秒补推 133/76。客户端 KfAtkDefCC 只被动收包，
    /// 登录那一包若早于模块就绪就被丢掉，面板五格会停在 initLogin 的 state=0 空态。
    /// </summary>
    /// <param name="session">当前会话。</param>
    /// <returns>补推完成的任务。</returns>
    private async Task AdvanceSlayDragonHolyStateAsync(ClientSession session)
    {
        long due = session.SlayDragonHolyPushAt;
        if (due == 0 || Environment.TickCount64 < due)
            return;
        session.SlayDragonHolyPushAt = 0;
        await SendSlayDragonHolyStateAsync(session);
    }
}
