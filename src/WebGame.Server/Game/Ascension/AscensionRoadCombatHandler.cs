using System.Text.Json;

namespace WebGame.Server;

/// <summary>按本次挑战和真实实体来源核验飞升神命伤害，不将客户端AI标签当成战斗授权。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>确认伤害来自本次已授予的创灭技能、对应地物或专属神兽。</summary>
    /// <param name="owner">已经持账号门的准确主人。</param><param name="skill">实际结算技能。</param>
    /// <param name="sourceHandle">真实施法实体；零沿用主人句柄。</param>
    /// <returns>本次挑战允许直接扣除神命时为真；普通分身和宝宝不继承此资格。</returns>
    private bool IsAuthorizedAscensionRoadDamage(ClientSession owner, int skill, long sourceHandle)
    {
        RoleInfo role = roles.Get(owner);
        AscensionRoadChallengeState? challenge = role.Game.AscensionRoad.Challenge;
        if (challenge is null || challenge.CandidateWave != 0 || role.Hp <= 0 ||
            !AscensionRoadHelper.IsMap(config, role.InstanceId, role.MapId) ||
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() >= challenge.DeadlineUnixMilliseconds)
            return false;
        HashSet<int> granted = AscensionRoadHelper.SkillIds(role, config).ToHashSet();
        if (sourceHandle == 0 || sourceHandle == EntityHandle(role))
            return granted.Contains(skill) && config.Table("SkillsConfig").TryGetProperty(skill.ToString(),
                out JsonElement entry) && (CombatEffectHelper.Number(entry, "calcType", 1) == 16 ||
                    AscensionRoadSkillHelper.Kind(skill) > 0);
        if (skillFieldSources.TryGetValue(sourceHandle, out SkillFieldInfo? field))
            return ReferenceEquals(field.Owner, owner) && field.Context.SkillId == skill &&
                granted.Contains(skill) && AscensionRoadSkillHelper.Kind(skill) == 2 &&
                field.Context.Source.Game.AscensionRoad.Challenge?.StartedAtUnixMilliseconds ==
                    challenge.StartedAtUnixMilliseconds;
        // 火墙消失后已附着的毒仍补算有效期内周期；资格来自本轮真实脉冲，不能依赖地物还存活。
        if (granted.Contains(skill) && AscensionRoadSkillHelper.Kind(skill) == 2 &&
            ascensionRoadPulses.TryGetValue(owner, out List<AscensionRoadPulse>? pulses) &&
            pulses.Any(pulse => pulse.Kind == 3 && pulse.Context.SourceHandle == sourceHandle &&
                pulse.Context.SkillId == skill &&
                pulse.Context.Source.Game.AscensionRoad.Challenge?.StartedAtUnixMilliseconds ==
                    challenge.StartedAtUnixMilliseconds))
            return true;
        // 164为真实神兽攻击，165为死亡契约；必须绑定本轮163来源，不能借主人常驻属性冒用。
        return TryGetSkillSummon(sourceHandle, out SkillSummonInfo? summon) && summon is not null &&
            !summon.Removed && ReferenceEquals(summon.Owner, owner) && summon.SourceGroup == 16301001 &&
            summon.SceneOwnerActorId == role.ActorId && granted.Contains(summon.RootSkillId) &&
            summon.Snapshot.Game.AscensionRoad.Challenge?.StartedAtUnixMilliseconds ==
                challenge.StartedAtUnixMilliseconds &&
            (skill == 16501001 || skill is >= 16401001 and <= 16408001 &&
                skill % 1000 == 1 && summon.Skills.Contains(skill));
    }
}
