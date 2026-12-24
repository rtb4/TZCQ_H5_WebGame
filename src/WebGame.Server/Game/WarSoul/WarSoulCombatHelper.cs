using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 战魂战斗（WarSoulFurnaceCC PB220/221 与 EnProp.warSoul=219 / warSoulState=220）：
/// 满槽唤醒战魂在玩家主动命中怪物时自动释放 WarSoulFurnaceConfig.skillId 对应主动技能 1106101..1106106
/// （SkillsDescConfig cd=30000 毫秒），释放后 WarSoulFurnaceConfig.lastTime 秒内（10/10/12/12/15/15）
/// 为玩家攻击附加 1106201..1106206 伤害（SkillsDescConfig cd=333 毫秒），并累积战意点 warSpirit。
/// </summary>
internal static class WarSoulCombatHelper
{
    /// <summary>WarSoulFurnaceConfig.skillId 第一项：主动战魂技能 1106101..1106106。</summary>
    public const int ActiveSkillBase = 1106100;

    /// <summary>WarSoulFurnaceConfig.skillId 第二项：lastTime 窗口内攻击附加伤害技能 1106201..1106206。</summary>
    public const int AssistSkillBase = 1106200;

    /// <summary>SkillsDescConfig[1106201..1106206].cd=333 毫秒的本地独立冷却。</summary>
    public const int AssistCooldownMilliseconds = 333;

    /// <summary>识别战魂自身技能，避免战魂技能伤害再次触发战魂战斗形成递归。</summary>
    public static bool IsWarSoulSkill(int skillId) =>
        skillId is >= ActiveSkillBase + 1 and <= ActiveSkillBase + 6 or
            >= AssistSkillBase + 1 and <= AssistSkillBase + 6;

    /// <summary>战魂编号 1..6 对应的主动技能 1106101..1106106。</summary>
    public static int ActiveSkillId(int soulId) => ActiveSkillBase + soulId;

    /// <summary>战魂编号 1..6 对应的附加伤害技能 1106201..1106206。</summary>
    public static int AssistSkillId(int soulId) => AssistSkillBase + soulId;

    /// <summary>
    /// EnProp.warSoul=219：系统 1095 开放且已唤醒战魂时下发当前战魂编号，客户端据此创建/更新跟随实体
    /// （EntityType.WarSoul 外观取 WarSoulFurnaceConfig[warSoul].monster 与 offsetX/offsetY）。
    /// </summary>
    public static int VisualSoulId(RoleInfo role) =>
        WarSoulHelper.IsOpen(role) && role.Game.WarSoul.CurSoulId is >= 1 and <= 6
            ? role.Game.WarSoul.CurSoulId : 0;

    /// <summary>
    /// EnProp.warSoulState=220：战魂技能释放后的 lastTime 秒内为 1（客户端 onSoulBattleStateChange 播放
    /// sceneBattleEff1/2），到期由角色 100ms 时钟清理为 0。只读持久字段，保证 0/42 差分可靠触发。
    /// </summary>
    public static int VisualBattleState(RoleInfo role) =>
        role.Game.WarSoul.BattleSoulId is >= 1 and <= 6 && role.Game.WarSoul.BattleEndUnixMs > 0 ? 1 : 0;

    /// <summary>WarSoulFurnaceConfig[soulId].lastTime：释放后附加伤害/战斗特效持续秒数。</summary>
    public static int LastTimeSeconds(GameConfig config, int soulId) =>
        Number(config, "WarSoulFurnaceConfig", soulId, "lastTime", 10);

    /// <summary>战魂系统（系统 1095，SmallFunc80）只读诊断：六魂技能、概率冰冻、嘲讽强制仇恨与客户端消费契约。</summary>
    /// <param name="config">固定 1460 配置快照。</param>
    /// <returns>可序列化状态对象，不读取或写入角色数据。</returns>
    public static object Status(GameConfig config)
    {
        static object Effect(GameConfig cfg, int id)
        {
            if (!cfg.TryEntry("EffectsConfig", id, out JsonElement entry))
                return new { id, exists = false };
            int type = entry.TryGetProperty("type", out JsonElement t) && t.TryGetInt32(out int tv) ? tv : 0;
            int duration = entry.TryGetProperty("duration", out JsonElement d) && d.TryGetInt32(out int dv) ? dv : 0;
            int probability = entry.TryGetProperty("probabilityBuff", out JsonElement p) && p.TryGetInt32(out int pv) ? pv : 10000;
            int group = entry.TryGetProperty("group", out JsonElement g) && g.TryGetInt32(out int gv) ? gv : id;
            int argsI = entry.TryGetProperty("args", out JsonElement a) && a.TryGetProperty("i", out JsonElement ai) && ai.TryGetInt32(out int iv) ? iv : -1;
            return new { id, exists = true, type, duration, probabilityBuff = probability, group, argsI };
        }
        int[] frostIds = [1106205, 1106405, 1106505];
        object[] frostEffects = frostIds.Select(id => Effect(config, id)).ToArray();
        return new
        {
            implemented = true,
            systemId = WarSoulHelper.SystemId,
            displayName = "战魂（献祭魔鼎/战意熔炉）",
            souls = new
            {
                count = WarSoulHelper.SoulCount,
                activeSkillBase = WarSoulCombatHelper.ActiveSkillBase,
                assistSkillBase = WarSoulCombatHelper.AssistSkillBase,
                assistCooldownMilliseconds = WarSoulCombatHelper.AssistCooldownMilliseconds,
                visualProps = new[] { 219, 220 },
                protocols = new[] { "C/S80/217", "C/S80/218", "C/S80/219", "S80/220", "S80/221", "C/S80/222" }
            },
            frost = new
            {
                skillId = 1106105,
                effects = frostEffects,
                rule = "1106105 tarEff=[1106105,1106205,1106405,1106505] 依次应用：三条概率冰冻同组 group=1106205、type=4 args.i=9(StatusType.Frozen)、probabilityBuff=6000(60%)、duration=1000ms；每条独立 RollCritical，同组后施加覆盖，任一命中即登记冻结；怪物移动/反击读取 HasMonsterCombatStatus(9) 抑制，到期由怪物时钟清除并广播 2/3。",
                clientContract = "WarSoulFurnaceCC 监听 S80/220/221；怪物 buffList 按 EffectsConfig.group 登记，1106205/1106405/1106505 同 group 视为同一冰冻状态。"
            },
            taunt = new
            {
                skillId = 1106104,
                effect = Effect(config, 1106204),
                immediateRefresh = true,
                rule = "1106204 type=4 args.i=17(StatusType.Taunt) 是强制仇恨来源：AddMonsterEffectTreeAsync 成功登记嘲讽效果后立即调用 RefreshMonsterThreat；RefreshMonsterThreat 优先遍历未到期且有父组的效果（校验来源账号/角色/召唤存活及同场景），目标切到 SourceActorId/EntityHandle；双角色或召唤物后续受击由嘲讽优先分支保持锁定，到期清除后恢复普通仇恨。",
                clientContract = "AIUtil.getTauntTarget(entity) 遍历 buffList 取 args.i==17(StatusType.Taunt) 的 sourceHandle；双端怪物 buff 同步 2/2。"
            },
            verification = new
            {
                round = 130,
                date = "2026-12-21",
                scope = "soul5 1106205/1106405/1106505 60% 概率冰冻命中实测；1106204 嘲讽双角色/召唤物强制切换目标实测",
                evidenceFile = "analysis/9377/warsoul-frost-taunt-r130-verification-20261221.json",
                evidenceDir = "analysis/9377/warsoul-frost-taunt-r130-20261221/"
            },
            notImplemented = Array.Empty<string>(),
            onlineBasis = "本地 1460 decoded-config：WarSoulFurnaceConfig 1..6、SkillsConfig 1106104/1106105/1106205、EffectsConfig 1106204/1106205/1106405/1106505、SkillsDescConfig 1106104/1106105；客户端主包 bundle WarSoulFurnaceCC（模块 956777）与 AIUtil.getTauntTarget；未登录线上 9377 抓包。"
        };
    }

    /// <summary>WarSoulFurnaceConfig[soulId].maxWarSpirit：技能孔位数与战意点上限。</summary>
    public static int MaxWarSpirit(GameConfig config, int soulId) =>
        Number(config, "WarSoulFurnaceConfig", soulId, "maxWarSpirit", 0);

    /// <summary>SkillsDescConfig[SkillsConfig[110610x].desc].cd，缺省 30000 毫秒。</summary>
    public static int SkillCooldownMilliseconds(GameConfig config, int soulId)
    {
        int skill = ActiveSkillId(soulId);
        int desc = Number(config, "SkillsConfig", skill, "desc", skill);
        int cd = Number(config, "SkillsDescConfig", desc, "cd", 30000);
        return cd > 0 ? cd : 30000;
    }

    /// <summary>系统 1095 开放、编号 1..6 且该魂有效技能数达到 maxWarSpirit（满槽）才可参战。</summary>
    public static bool IsSoulReady(RoleInfo role, GameConfig config, int soulId, out int maxSlots)
    {
        maxSlots = 0;
        if (soulId is < 1 or > 6)
            return false;
        maxSlots = MaxWarSpirit(config, soulId);
        if (maxSlots is < 1 or > 7)
            return false;
        return WarSoulHelper.ValidSkillCount(role, soulId) >= maxSlots;
    }

    private static int Number(GameConfig config, string table, int id, string name, int fallback) =>
        config.TryEntry(table, id, out JsonElement entry) &&
        entry.TryGetProperty(name, out JsonElement field) && field.ValueKind == JsonValueKind.Number &&
        field.TryGetInt32(out int value) ? value : fallback;
}
