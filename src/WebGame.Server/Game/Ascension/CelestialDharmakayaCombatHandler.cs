using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>法身形态根效果的独立登记；普通伤害、负面与被动继续走统一原子战斗路径。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>只接管真实法身type26根，unionBuff是清理目录，不能把敌方减防和伤害施给自己。</summary>
    /// <param name="owner">已持账号和场景门的施法者。</param><param name="context">权威施法快照。</param>
    /// <param name="target">当前实际效果目标。</param><param name="id">准确效果号。</param>
    /// <returns>此效果由法身模块处理时为真，包括资格已失效的拒绝。</returns>
    private async Task<bool> TryApplyCelestialFormAsync(ClientSession owner, SkillContext context,
        SkillTarget target, int id)
    {
        if (!CelestialDharmakayaCombatHelper.IsSkill(config, context.SkillId) ||
            !config.Table("EffectsConfig").TryGetProperty(id.ToString(CultureInfo.InvariantCulture),
                out JsonElement definition) || CombatEffectHelper.Number(definition, "type") != 26)
            return false;
        RoleInfo role = roles.Get(owner);
        if (!ReferenceEquals(target.Session, owner) || context.SourceHandle != EntityHandle(role) || role.Hp <= 0 ||
            !CelestialDharmakayaHelper.SkillIds(role, config).Contains(context.SkillId) ||
            CelestialDharmakayaCombatHelper.FormEffect(role, config, context.Now) is not null)
            return true;
        CombatEffectInfo root = CreateCombatEffect(role, context.SkillId, id, context.Now, context.SourceHandle);
        root.ClientDeadlineUnixMilliseconds = checked(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() +
            Math.Max(0, root.ExpiresAt - Environment.TickCount64));
        int group = CombatEffectHelper.Number(definition, "group", id);
        int old = 0;
        List<int> removed = [];
        RoleInfo after = roles.Update(owner, candidate =>
        {
            candidate.Combat.InstanceId = candidate.InstanceId;
            candidate.Combat.MapId = candidate.MapId;
            // 所有法身共用真实形态组；已结束根不能让新形态继承旧被动。
            foreach ((int key, CombatEffectInfo effect) in candidate.Combat.Effects
                         .Where(pair => pair.Value.ParentGroup == group).ToArray())
            {
                removed.Add(effect.Id);
                candidate.Combat.Effects.Remove(key);
            }
            StoreCombatEffect(candidate.Combat, definition, root, out old, candidate.Game.Attributes, candidate.Job);
            RoleAttrHelper.Recalculate(candidate, config);
        });
        if (old != 0)
            await BroadcastCombatAsync(after, 2, 3, RemoveCombatEffect(EntityHandle(after), old));
        foreach (int effect in removed.Distinct())
            await BroadcastCombatAsync(after, 2, 3, RemoveCombatEffect(EntityHandle(after), effect));
        await BroadcastCombatAsync(after, 2, 2, AddCombatEffect(EntityHandle(after), id, context.SourceHandle));
        await SendCelestialFormStateAsync(owner);
        return true;
    }

    /// <summary>统一同步法身开始及结束表现；调用前应已完成角色运行态变更。</summary>
    /// <param name="session">准确角色会话。</param><returns>原生0/42实体表现同步任务。</returns>
    private Task SendCelestialFormStateAsync(ClientSession session)
    {
        RoleInfo role = roles.Get(session);
        return BroadcastCombatAsync(role, 0, 42, PropertyState(role));
    }
}
