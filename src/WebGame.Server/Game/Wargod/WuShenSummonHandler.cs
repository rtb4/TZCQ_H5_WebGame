using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 武神出战（26/5 出战、26/2 上阵、26/1 面板）到真实战斗实体的桥接。
/// 客户端把武神当“宠物实体”渲染：Pet 的 configId 命中 SummonArrayConfig[id].monsterId 时
/// 会走 drawWuShenLine / getWuShenIdByMonsterId 这一套武神表现，所以服务端必须真的在场景里
/// 生成一只模板为该 monsterId 的召唤物，而不是只在面板里记状态。
/// 这里复用既有技能召唤框架（SkillSummonHandler）：实体有独立生命、技能池与 AI，
/// 主动攻击当前场景怪物、跟随主人跨图，随主人的 100 毫秒调度推进。
/// </summary>
public sealed partial class NetworkEngine
{
    /// <summary>武神召唤的来源组基数：260000 + 战位号，保证两个战位互不替换。</summary>
    private const int WuShenSummonGroupBase = 260000;

    /// <summary>武神继承主角常驻面板的比例，对应 SummonArrayConfig.inheritDes「继承主角：20%」。</summary>
    private const double WuShenInheritRate = 0.2;

    /// <summary>按战位取当前属于该连接、尚未移除的武神实体。</summary>
    /// <param name="session">准确连接。</param><param name="pos">战位号。</param>
    /// <returns>实体；没有时为空。</returns>
    private SkillSummonInfo? FindWuShenSummon(ClientSession session, int pos) =>
        ownerSkillSummons.TryGetValue(session.Id, out var owned)
            ? owned.Values.FirstOrDefault(value => !value.Removed &&
                value.SourceGroup == WuShenSummonGroupBase + pos)
            : null;

    /// <summary>
    /// 后台对齐场景实体：上阵/出战回包必须立刻发出，不能被实体同步拖住
    /// （26/2 曾因此卡到 30~64 秒才回包，客户端表现为「点替换没反应」）。
    /// 后台任务自己按账号门顺序取门，不阻塞请求线程。
    /// </summary>
    /// <param name="session">准确连接。</param>
    internal void QueueWuShenSummonSync(ClientSession session)
    {
        _ = Task.Run(async () =>
        {
            long startedAt = Environment.TickCount64;
            try
            {
                await SyncWuShenSummonsAsync(session);
            }
            catch (Exception error)
            {
                UIMessage.SendLogger($"武神出战后台同步失败：{error.Message}");
            }
            long elapsed = Environment.TickCount64 - startedAt;
            if (elapsed >= 500)
                UIMessage.SendLogger($"武神出战后台同步耗时 {elapsed}ms。");
        });
    }

    /// <summary>
    /// 让场景里的武神实体与「上阵 + 出战」事实对齐：该出战的补齐实体、不该出战的移除、
    /// 换了武神或星级变了的重建。幂等，可在面板刷新、上阵、出战、进图后重复调用。
    /// </summary>
    /// <param name="session">准确连接。</param>
    /// <returns>实体增删与同步完成的任务。</returns>
    internal async Task SyncWuShenSummonsAsync(ClientSession session)
    {
        if (!IsCombatOwner(session))
            return;
        long syncStartedAt = Environment.TickCount64;
        try
        {
            await WithSkillSceneAsync(session, async (role, peers) =>
            {
                foreach (int pos in WuShenDeployHelper.Positions(config))
                {
                    int id = WuShenDeployHelper.Deployed(role, pos);
                    bool wanted = id > 0 && WuShenDeployHelper.Called(role, pos) > 0;
                    SkillSummonInfo? existing = FindWuShenSummon(session, pos);
                    if (!wanted)
                    {
                        if (existing is not null)
                            await RemoveSkillSummonOwnedAsync(existing, true);
                        continue;
                    }
                    int level = WuShenStarUpHelper.Level(role, id);
                    if (existing is not null && existing.TemplateId == WuShenTemplate(config, id) &&
                        existing.SummonStar == level)
                        continue;
                    if (existing is not null)
                        await RemoveSkillSummonOwnedAsync(existing, true);
                    long spawnStartedAt = Environment.TickCount64;
                    await SpawnWuShenSummonOwnedAsync(session, role, peers, pos, id, level);
                    long spawnMs = Environment.TickCount64 - spawnStartedAt;
                    if (spawnMs >= 500)
                        UIMessage.SendLogger($"武神实体生成耗时 {spawnMs}ms：战位{pos} 武神{id} 星级{level}。");
                }
            });
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            // 实体生成失败不能连带吞掉上阵/出战的正常回包，只留一条日志供排查。
            UIMessage.SendLogger($"武神出战同步失败：{error.Message}");
        }
        long syncMs = Environment.TickCount64 - syncStartedAt;
        if (syncMs >= 500)
            UIMessage.SendLogger($"武神出战同步耗时 {syncMs}ms（含取门）。");
    }

    /// <summary>按武神配置生成一只真实的场景实体；调用方已持账号门与战斗场景门。</summary>
    /// <param name="session">准确连接。</param><param name="role">主人当前快照。</param>
    /// <param name="peers">同场景已锁角色。</param><param name="pos">战位号。</param>
    /// <param name="id">武神编号。</param><param name="level">当前星级。</param>
    /// <returns>实体创建与广播完成的任务。</returns>
    private async Task SpawnWuShenSummonOwnedAsync(ClientSession session, RoleInfo role,
        ClientSession[] peers, int pos, int id, int level)
    {
        int templateId = WuShenTemplate(config, id);
        if (templateId <= 0)
            return;
        SkillAction action = new()
        {
            Kind = SkillActionKind.Summon,
            SkillId = WuShenSummonGroupBase + pos,
            SummonTemplateId = templateId,
            SummonSourceGroup = WuShenSummonGroupBase + pos,
            Count = 1,
            MaximumOwnedCount = 1,
            // 0 表示不限时：武神跟着「出战」状态存在，召回由同步逻辑移除。
            DurationMilliseconds = 0,
            AttributeRate = WuShenInheritRate,
            CuttingRate = 0,
            DamageRate = 1
        };
        await CreateSkillSummonsAsync(session, role, action, peers);
        SkillSummonInfo? summon = FindWuShenSummon(session, pos);
        if (summon is null)
            return;
        // 道士宝宝之外也要跨图随行：武神是面板上的常驻战力，不是一次性技能召唤。
        summon.FollowsOwner = true;
        summon.SummonStar = Math.Max(1, level);
        ApplyWuShenBattleAttributes(summon, id, summon.SummonStar);
    }

    /// <summary>
    /// 用 SummonStarUpConfig[武神][星级].battleAttr 覆盖该实体自己的战斗面板。
    /// 配置里 battleAttr 是武神本体参战数值（179/180 攻击、2 生命、14/15 防御…），
    /// 与给主角的收集属性 attr 是两张表，这里只取战斗那张，保证随星级成长。
    /// </summary>
    /// <param name="summon">刚创建的实体。</param><param name="id">武神编号。</param><param name="level">星级。</param>
    private void ApplyWuShenBattleAttributes(SkillSummonInfo summon, int id, int level)
    {
        if (!config.TryEntry("SummonStarUpConfig", id,
                out JsonElement levels) || levels.ValueKind != JsonValueKind.Object)
            return;
        if (!levels.TryGetProperty(Math.Max(1, level).ToString(CultureInfo.InvariantCulture),
                out JsonElement row) || row.ValueKind != JsonValueKind.Object ||
            !row.TryGetProperty("battleAttr", out JsonElement attributes) ||
            attributes.ValueKind != JsonValueKind.Array)
            return;
        foreach (JsonElement attribute in attributes.EnumerateArray())
        {
            if (attribute.ValueKind != JsonValueKind.Object ||
                !attribute.TryGetProperty("type", out JsonElement typeValue) ||
                !attribute.TryGetProperty("value", out JsonElement amount))
                continue;
            int type = typeValue.GetInt32();
            if (type <= 0)
                continue;
            double value = Math.Max(0, Math.Truncate(amount.GetDouble()));
            summon.Snapshot.Game.Attributes[type] = value;
            summon.BaseAttributes[type] = value;
        }
        NormalizeSkillSummonAttributes(summon.Snapshot.Game.Attributes);
        summon.Snapshot.AttributeLayers.WithoutBuff = new(summon.Snapshot.Game.Attributes);
        summon.HpMax = Math.Max(1, (decimal)summon.Snapshot.Game.Attributes[2]);
        summon.Hp = summon.HpMax;
        summon.Snapshot.HpMax = (long)summon.HpMax;
        summon.Snapshot.Hp = (long)summon.Hp;
    }

    /// <summary>取武神对应的场景模板号（SummonArrayConfig[id].monsterId）。</summary>
    /// <param name="config">固定配置。</param><param name="id">武神编号。</param>
    /// <returns>模板号；未配置时为 0。</returns>
    private static int WuShenTemplate(GameConfig config, int id)
    {
        if (!config.TryEntry("SummonArrayConfig", id,
                out JsonElement row) || row.ValueKind != JsonValueKind.Object ||
            !row.TryGetProperty("monsterId", out JsonElement value) || value.ValueKind != JsonValueKind.Number)
            return 0;
        return value.TryGetInt32(out int number) ? number : (int)value.GetDouble();
    }
}
