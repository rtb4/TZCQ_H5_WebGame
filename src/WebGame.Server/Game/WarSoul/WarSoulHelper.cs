using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 战魂（WarSoulFurnaceCC，SmallFunc80 PB217/218/219/222）：系统 1095 下的六个战魂技能孔位熔炼、
/// 满槽唤醒、神念收集位图与全量/单条状态下发；战意点与战魂战斗由后续轮次接入。
/// </summary>
internal static class WarSoulHelper
{
    /// <summary>OpenSystemConfig[1095] 献祭魔鼎（WarSoulFurnaceBaseConfig.sysOpenId）。</summary>
    public const int SystemId = WarSoulTaskHelper.SystemId;

    /// <summary>WarSoulFurnaceConfig 1..6 与 sacrificeItems 六神念；PB222 位图使用 bit(1..6)。</summary>
    public const int SoulCount = 6;

    /// <summary>客户端 WarSoulFurnaceBaseConfig.sacrificeItems 数量为 6，标记位 bit1..bit6。</summary>
    public const int MarkMask = 0x7E;

    /// <summary>客户端 canOpenPanel 的系统门槛；系统开放由 GameplaySystemHelper 按 taskLimitOr 重算。</summary>
    public static bool IsOpen(RoleInfo role) => role.Game.OpenSystems.Contains(SystemId);

    /// <summary>校验战魂系统已开放；C80/217/218/219/222 与登录推送均以此为前提。</summary>
    public static void RequireOpen(RoleInfo role)
    {
        if (!IsOpen(role)) throw new GameplayException("战魂系统尚未开放。");
    }

    /// <summary>PB217 全量状态：curSoulId/skillCd 与配置内全部 1..6 战魂的孔位、战意、冷却。</summary>
    public static WarSoulProtocol.s2cWarSoulInfo BuildInfo(RoleInfo role, GameConfig config)
    {
        WarSoulStateInfo state = role.Game.WarSoul;
        WarSoulProtocol.s2cWarSoulInfo response = new()
        {
            CurSoulId = state.CurSoulId,
            SkillCd = state.PublicSkillCd
        };
        for (int soulId = 1; soulId <= SoulCount; soulId++)
        {
            if (!TrySoulConfig(config, soulId, out _))
                continue;
            response.SoulList.Add(BuildSoul(role, config, soulId));
        }
        return response;
    }

    /// <summary>PB218 单魂信息：该战魂 id、已放技能孔位 key/value、战意与冷却。</summary>
    public static WarSoulProtocol.s2cWarSoulSingleInfo BuildSingle(RoleInfo role, GameConfig config, int soulId) =>
        new() { SoulInfo = BuildSoul(role, config, soulId) };

    /// <summary>PB222 神念收集位图（bit1..bit6）。</summary>
    public static WarSoulProtocol.s2cWarSoulMark BuildMark(RoleInfo role) =>
        new() { Mark = role.Game.WarSoul.CollectMark };

    /// <summary>构造单个战魂的 PB217/218 子消息；未投入技能的魂下发空列表与冷却 0。</summary>
    public static WarSoulProtocol.warSoulInfoProto BuildSoul(RoleInfo role, GameConfig config, int soulId)
    {
        WarSoulSoulStateInfo? soul = role.Game.WarSoul.Souls.GetValueOrDefault(soulId);
        WarSoulProtocol.warSoulInfoProto response = new()
        {
            Id = soulId,
            SkillCountDown = soul?.SkillCountDown ?? 0
        };
        if (soul is null)
            return response;
        foreach (KeyValuePair<int, int> pair in soul.SlotSkills.OrderBy(pair => pair.Key))
            response.SlotSkills.Add(new WarSoulProtocol.keyValueProto { Key = pair.Key, Value = pair.Value });
        foreach (KeyValuePair<int, int> pair in soul.WarSpirit.OrderBy(pair => pair.Key))
            response.WarSpirit.Add(new WarSoulProtocol.keyValueProto { Key = pair.Key, Value = pair.Value });
        return response;
    }

    /// <summary>
    /// C80/218 唤醒：客户端 onWakeBtn 仅在选中魂 isFull（有效技能数 &gt;= maxWarSpirit）时发送；
    /// 客户端允许已唤醒一个战魂后改唤醒另一个满槽战魂，因此始终以最新满槽唤醒覆盖 curSoulId。
    /// </summary>
    public static void Wake(RoleInfo role, GameConfig config, int soulId)
    {
        RequireOpen(role);
        int slots = RequireSoulSlots(config, soulId);
        if (ValidSkillCount(role, soulId) < slots)
            throw new GameplayException("请先投入用于熔炼的技能。");
        WarSoulStateInfo state = role.Game.WarSoul;
        state.CurSoulId = soulId;
        if (state.Souls.TryGetValue(soulId, out WarSoulSoulStateInfo? soul))
            soul.SkillCountDown = 0;
    }

    /// <summary>
    /// C80/219 放入/卸下技能：skillId=0 清空该孔位；否则校验配置、condSkillId、已学技能、高级替代与同魂去重。
    /// 目标孔位已有其他技能时按客户端拖拽语义直接替换。
    /// </summary>
    public static void SlotSkill(RoleInfo role, GameConfig config, int soulId, int pos, int skillId)
    {
        RequireOpen(role);
        int maxSlots = RequireSoulSlots(config, soulId);
        if (pos < 1 || pos > maxSlots)
            throw new GameplayException("技能孔位无效。");
        WarSoulStateInfo state = role.Game.WarSoul;
        if (skillId == 0)
        {
            if (state.Souls.TryGetValue(soulId, out WarSoulSoulStateInfo? existing))
                existing.SlotSkills.Remove(pos);
            return;
        }
        JsonElement skill = RequireSkillConfig(config, skillId);
        if (!SoulAcceptsSkill(config, soulId, skillId))
            throw new GameplayException("该战魂无法使用此技能。");
        // 客户端 isSkillJobLocked/isSkillLearned 的数据源是 RoleSkillCC.skillMap（按当前职业/转职取 SkillLevelConfig[1]）。
        if (!IsSkillLearned(role, config, skillId))
            throw new GameplayException("尚未学习该技能。");
        // 客户端 isSkillLimitMatch：学会高级技能后低级技能不再显示；isGod 技能必须已学（已学检查已覆盖）。
        int limitSkill = Number(skill, "limitSkill");
        if (limitSkill > 0 && IsSkillLearned(role, config, limitSkill))
            throw new GameplayException("该战魂无法使用此技能。");
        if (role.Game.SubJob == 0 && Number(skill, "jobShow") == 1)
            throw new GameplayException("该战魂无法使用此技能。");
        if (!state.Souls.TryGetValue(soulId, out WarSoulSoulStateInfo? soul))
        {
            soul = new WarSoulSoulStateInfo();
            state.Souls[soulId] = soul;
        }
        if (soul.SlotSkills.Any(pair => pair.Key != pos && pair.Value == skillId))
            throw new GameplayException("该技能已放入孔位。");
        soul.SlotSkills[pos] = skillId;
    }

    /// <summary>
    /// C80/222 神念标记：客户端 WarSoulInlayWin 收集动画结束逐位发送 idx 1..6，
    /// 记录为 bit(idx)=1&lt;&lt;idx 的持久收藏位图；重复发送幂等，返回是否新置位。
    /// </summary>
    public static bool Mark(RoleInfo role, int idx)
    {
        RequireOpen(role);
        if (idx < 1 || idx > SoulCount)
            throw new GameplayException("神念标记无效。");
        int bit = 1 << idx;
        if ((role.Game.WarSoul.CollectMark & bit) != 0)
            return false;
        role.Game.WarSoul.CollectMark |= bit;
        return true;
    }

    /// <summary>客户端 RoleSkillCC.isSkillLearned：角色已学技能槽按职业/转职在 1 级配置上的 skill/godskill 清单包含该技能。</summary>
    public static bool IsSkillLearned(RoleInfo role, GameConfig config, int skillId)
    {
        if (skillId <= 0)
            return false;
        foreach (RoleSkillInfo learned in role.Game.Skills.Values)
        {
            if (learned.Level <= 0)
                continue;
            if (!SkillHelper.TryLevelConfig(config, learned.Index, 1, role.Job, role.Game.SubJob,
                    out JsonElement entry))
                continue;
            JsonElement ids = default;
            bool god = learned.IsGod > 0 && entry.TryGetProperty("godskill", out ids) &&
                       ids.ValueKind == JsonValueKind.Array && ids.GetArrayLength() > 0;
            if (!god && !entry.TryGetProperty("skill", out ids))
                continue;
            if (ids.ValueKind != JsonValueKind.Array)
                continue;
            foreach (JsonElement id in ids.EnumerateArray())
                if (id.ValueKind == JsonValueKind.Number && id.TryGetInt32(out int value) && value == skillId)
                    return true;
        }
        return false;
    }

    /// <summary>返回已投入的有效技能数量；客户端 getValidSkillCount 统计 slotSkills 中值大于 0 的项。</summary>
    public static int ValidSkillCount(RoleInfo role, int soulId) =>
        role.Game.WarSoul.Souls.TryGetValue(soulId, out WarSoulSoulStateInfo? soul)
            ? soul.SlotSkills.Values.Count(value => value > 0)
            : 0;

    /// <summary>读取 WarSoulFurnaceConfig[soulId]；编号必须为 1..6、id 一致且 maxWarSpirit 在 1..7。</summary>
    private static bool TrySoulConfig(GameConfig config, int soulId, out int maxSlots)
    {
        maxSlots = 0;
        if (soulId < 1 || soulId > SoulCount ||
            !config.TryEntry("WarSoulFurnaceConfig", soulId, out JsonElement cfg) ||
            Number(cfg, "id") != soulId)
            return false;
        maxSlots = Number(cfg, "maxWarSpirit");
        return maxSlots is >= 1 and <= 7;
    }

    /// <summary>校验战魂编号/配置并返回该魂孔位数（1..6 对应 3/3/5/5/7/7）。</summary>
    private static int RequireSoulSlots(GameConfig config, int soulId)
    {
        if (soulId < 1 || soulId > SoulCount)
            throw new GameplayException("战魂编号无效。");
        if (!TrySoulConfig(config, soulId, out int maxSlots))
            throw new InvalidDataException($"战魂 {soulId} 的固定客户端配置缺失或孔位数无效。");
        return maxSlots;
    }

    /// <summary>读取并核对 WarSoulSkillConfig[skillId] 的固定技能配置。</summary>
    private static JsonElement RequireSkillConfig(GameConfig config, int skillId)
    {
        if (skillId <= 0 || !config.TryEntry("WarSoulSkillConfig", skillId, out JsonElement skill) ||
            Number(skill, "id") != skillId)
            throw new GameplayException("该技能无法放入战魂。");
        return skill;
    }

    /// <summary>客户端 isSkillVisibleForSoul：condSkillId 非空时只有列表内技能可放入对应战魂。</summary>
    private static bool SoulAcceptsSkill(GameConfig config, int soulId, int skillId)
    {
        if (!TrySoulConfig(config, soulId, out _))
            return false;
        if (!config.TryEntry("WarSoulFurnaceConfig", soulId, out JsonElement cfg))
            return false;
        if (!cfg.TryGetProperty("condSkillId", out JsonElement cond) || cond.ValueKind != JsonValueKind.Array ||
            cond.GetArrayLength() == 0)
            return true;
        return cond.EnumerateArray().Any(value =>
            value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int id) && id == skillId);
    }

    private static int Number(JsonElement value, string name) =>
        value.TryGetProperty(name, out JsonElement field) && field.ValueKind == JsonValueKind.Number &&
        field.TryGetInt32(out int number) ? number : 0;
}
