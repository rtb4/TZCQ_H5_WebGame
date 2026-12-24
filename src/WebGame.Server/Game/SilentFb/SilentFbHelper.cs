using System.Globalization;
using System.Text.Json;
using WebGame.Server.SilentFbProtocol;

namespace WebGame.Server;

/// <summary>
/// 剑魂秘境（PackageID.SilentFb=61，客户端 SilentFbCC/SilentFbPanel/SilentFbRedPoint/SilentFbResultWin/NavSilentFbView）。
/// 配置依据：SilentFbBaseConfig（actIdArr=[576,601,631,661]/actJump=1665/count=3）、SilentFbConfig（10 层，fbId 36801..36810，
/// free 首次免费、cond 层资格、passReward 通关奖励）、SilentFbBossConfig（每层 24 个怪物点位与 monsterId）、
/// InstanceConfig[36801..36810]（type=61 私有副本 scenes=[fbId]）、ScenesConfig[36801..36810]（cond/condDesc）。
/// 主包 630994 SilentFbCC：regPb 1/3/4/8，sendPb 2 挑战、3 扫荡、8 回收选择；remainCount=count+SpecialAttr(506)-已用次数；
/// 首次免费层不掉次数；扫荡按钮需 SpecialAttr(85) 或有开放活动。普通传送（1/68）仍由 type=61 私有规则拒绝，必须走 C61/2。
/// r214：TeQuanConfig[302].specAttr 505（item 21242「沉默秘境双爆」）接入真实击杀 CreateDrops 与 C61/3 扫荡双爆轮数；
/// 21242/21243/21244 经通用 useType=38 分别激活 302/303/304 → SpecialAttr(505)=2 / (506)=1 / (85)=1。
/// r216：沉默秘境送灵符/送材料特权 305/306（item 21245/21246，TeQuanConfig[305,306].specAttr 为空但仍经通用 useType=38 激活）
/// 接入每次挑战结算额外奖励：TaskTemplateAddUpConfig[tqId=305/306,target=1].rewards → 33×100000 / 300014×30，
/// 真实通关 S61/3 与扫荡 C61/3→S61/8 各追加一次（双爆不翻倍额外奖励；无有效特权不发放）。
/// </summary>
internal static partial class SilentFbHelper
{
    internal const int PackageId = 61;
    internal const int SweepSpecialAttrType = 85;
    internal const int DailySpecialAttrType = 506;
    internal const int DoubleDropSpecialAttrType = 505;
    /// <summary>经验卡/特权 305 沉默秘境送灵符（item 21245）与 306 沉默秘境送材料（item 21246）。</summary>
    internal static readonly int[] BonusPrivilegeIds = [305, 306];
    internal const string DayKey = "silent-fb:day";
    internal const string CountKey = "silent-fb:count";
    internal const string FirstPrefix = "silent-fb:first:";
    internal const string EnterLayerKey = "silent-fb:enter-layer";
    internal const string EnterAtKey = "silent-fb:enter-at";
    internal const string KillPrefix = "silent-fb:kill:";
    internal const string PassedPrefix = "silent-fb:passed:";
    internal const string LimitSecondsEnv = "WEBGAME_SILENTFB_LIMIT_SECONDS";
    internal const string TestHpEnv = "WEBGAME_SILENTFB_TEST_HP";
    internal const string TestOnlyDropEnv = "WEBGAME_SILENTFB_TEST_ONLY_DROP";

    /// <summary>测试夹具开关：仅在测试进程显式设置 WEBGAME_SILENTFB_TEST_ONLY_DROP=itemId 时，扫荡逐怪奖励只保留该物品（必掉），其余候选概率置 0；正式运行不设置。</summary>
    internal static int TestOnlyDropId()
    {
        string? env = Environment.GetEnvironmentVariable(TestOnlyDropEnv);
        return int.TryParse(env?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) && id > 0 ? id : 0;
    }

    /// <summary>测试夹具开关：仅在测试进程显式设置 WEBGAME_SILENTFB_TEST_HP 时把秘境怪物实例生命降为小值，便于真实技能击杀验证；正式运行不设置。</summary>
    internal static int TestMonsterHp()
    {
        string? env = Environment.GetEnvironmentVariable(TestHpEnv);
        return int.TryParse(env, NumberStyles.Integer, CultureInfo.InvariantCulture, out int hp) && hp > 0 ? hp : 0;
    }

    /// <summary>一次真实击杀的结算结果：剩余怪物数、是否通关以及通关奖励/击杀统计/特权305与306额外奖励。</summary>
    internal sealed record SilentFbKillResult(int Layer, int Remaining, bool Completed,
        RewardInfo[] Rewards, KeyValueProto[] Monsters, RewardInfo[] BonusRewards);

    /// <summary>SilentFbBaseConfig 原始配置。</summary>
    internal static JsonElement BaseConfig(GameConfig config) => config.Table("SilentFbBaseConfig");

    /// <summary>读取可选整数，缺失或类型不符时返回回退值。</summary>
    internal static int Int(JsonElement node, string name, int fallback = 0) =>
        node.ValueKind == JsonValueKind.Object && node.TryGetProperty(name, out JsonElement value) &&
        value.TryGetInt32(out int number) ? number : fallback;

    /// <summary>每日基础次数（SilentFbBaseConfig.count=3，所有秘境层共用）。</summary>
    internal static int BaseCount(GameConfig config) => Int(BaseConfig(config), "count", 0);

    /// <summary>关联活动号（576/601/631/661），仅用于判断扫荡按钮展示条件，不伪造活动开放。</summary>
    internal static int[] ActIds(GameConfig config)
    {
        if (!BaseConfig(config).TryGetProperty("actIdArr", out JsonElement list) || list.ValueKind != JsonValueKind.Array)
            return [];
        List<int> result = [];
        foreach (JsonElement item in list.EnumerateArray())
            if (item.TryGetInt32(out int id) && id > 0)
                result.Add(id);
        return result.ToArray();
    }

    internal static int ActJump(GameConfig config) => Int(BaseConfig(config), "actJump", 0);

    /// <summary>按层号升序返回 (layer, fbId)；未知或缺失字段的条目不参与匹配。</summary>
    internal static List<(int Layer, int FbId)> LayerList(GameConfig config)
    {
        List<(int Layer, int FbId)> result = [];
        JsonElement table = config.Table("SilentFbConfig");
        if (table.ValueKind != JsonValueKind.Object)
            return result;
        foreach (JsonProperty pair in table.EnumerateObject())
        {
            if (pair.Value.ValueKind != JsonValueKind.Object)
                continue;
            int fallback = int.TryParse(pair.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) ? parsed : 0;
            int layer = Int(pair.Value, "layer", fallback);
            int fbId = Int(pair.Value, "fbId", 0);
            if (layer > 0 && fbId > 0)
                result.Add((layer, fbId));
        }
        result.Sort((left, right) => left.Layer.CompareTo(right.Layer));
        return result;
    }

    /// <summary>按层号读取 SilentFbConfig 行与 fbId；未知层返回 false。</summary>
    internal static bool TryLayer(GameConfig config, int layer, out JsonElement entry, out int fbId)
    {
        entry = default;
        fbId = 0;
        if (layer <= 0 || !config.Table("SilentFbConfig").TryGetProperty(
                layer.ToString(CultureInfo.InvariantCulture), out JsonElement row) || row.ValueKind != JsonValueKind.Object)
            return false;
        fbId = Int(row, "fbId", 0);
        if (fbId <= 0)
            return false;
        entry = row;
        return true;
    }

    /// <summary>副本号对应层号；不属于剑魂秘境返回 0。</summary>
    internal static int LayerOf(GameConfig config, int fbId)
    {
        foreach ((int layer, int id) in LayerList(config))
            if (id == fbId)
                return layer;
        return 0;
    }

    /// <summary>识别剑魂秘境 36801..36810 的准确副本/场景组合。</summary>
    internal static bool IsMap(GameConfig config, int instanceId, int sceneId) =>
        instanceId == sceneId && LayerOf(config, instanceId) > 0;

    /// <summary>InstanceConfig[fbId].scenes[0]，缺失返回 0。</summary>
    internal static int SceneId(GameConfig config, int fbId)
    {
        if (!config.Table("InstanceConfig").TryGetProperty(fbId.ToString(CultureInfo.InvariantCulture), out JsonElement instance) ||
            instance.ValueKind != JsonValueKind.Object || !instance.TryGetProperty("scenes", out JsonElement scenes) ||
            scenes.ValueKind != JsonValueKind.Array || scenes.GetArrayLength() == 0)
            return 0;
        return scenes[0].TryGetInt32(out int scene) ? scene : 0;
    }

    /// <summary>ScenesConfig[scene] 行；缺失返回 Undefined。</summary>
    internal static JsonElement SceneConfig(GameConfig config, int fbId)
    {
        int scene = SceneId(config, fbId);
        return scene > 0 && config.Table("ScenesConfig").TryGetProperty(scene.ToString(CultureInfo.InvariantCulture), out JsonElement row)
            ? row : default;
    }

    /// <summary>进入条件组：优先 ScenesConfig[scene].cond（客户端 getPassCondIndex 使用场景条件），缺失回退 SilentFbConfig.cond。</summary>
    internal static JsonElement Condition(GameConfig config, JsonElement entry, int fbId)
    {
        JsonElement scene = SceneConfig(config, fbId);
        if (scene.ValueKind == JsonValueKind.Object && scene.TryGetProperty("cond", out JsonElement sceneCond))
            return sceneCond;
        return entry.TryGetProperty("cond", out JsonElement layerCond) ? layerCond : default;
    }

    /// <summary>未满足条件时客户端 getCondTip 显示的 condDesc 文本。</summary>
    internal static string ConditionText(GameConfig config, int fbId)
    {
        JsonElement scene = SceneConfig(config, fbId);
        return scene.ValueKind == JsonValueKind.Object && scene.TryGetProperty("condDesc", out JsonElement desc) &&
            desc.ValueKind == JsonValueKind.String ? desc.GetString() ?? "" : "";
    }

    /// <summary>校验层配置与进入条件（剑修境界 type155 / 激活沉默剑魂 type180，由 level-system 持久键读取）。</summary>
    internal static bool CanChallenge(RoleInfo role, GameConfig config, int layer, out string tip)
    {
        tip = "";
        if (!TryLayer(config, layer, out JsonElement entry, out int fbId))
        {
            tip = "秘境层数配置不存在。";
            return false;
        }
        if (GameplayConditionHelper.Satisfied(role, config, Condition(config, entry, fbId)))
            return true;
        string desc = ConditionText(config, fbId);
        tip = string.IsNullOrWhiteSpace(desc) ? "尚未满足该层秘境的进入条件。" : desc;
        return false;
    }

    /// <summary>该层是否已挑战过（客户端 challengeMap[layer]=1；首次免费名额随之消耗）。</summary>
    internal static bool IsFirstDone(RoleInfo role, int layer) =>
        role.Game.Counters.GetValueOrDefault(FirstPrefix + layer.ToString(CultureInfo.InvariantCulture)) > 0;

    /// <summary>今日已消耗次数（UTC+8 业务日；跨日自动归零，不改写角色数据）。</summary>
    internal static int DoneToday(RoleInfo role)
    {
        int day = ItemUseCountHelper.CurrentDay();
        return role.Game.Counters.GetValueOrDefault(DayKey) == day
            ? Math.Max(0, role.Game.Counters.GetValueOrDefault(CountKey)) : 0;
    }

    /// <summary>读取有效特权属性（PrivilegeHelper.SpecialAttributes 汇总真实生效来源）。</summary>
    internal static int Special(RoleInfo role, GameConfig config, int type) =>
        PrivilegeHelper.SpecialAttributes(role, config).GetValueOrDefault(type);

    /// <summary>今日剩余次数 = 基础 3 + SpecialAttr(506) - 今日已用（对齐 SilentFbCC.remainCount）。</summary>
    internal static int RemainCount(RoleInfo role, GameConfig config) =>
        Math.Max(0, BaseCount(config) + Special(role, config, DailySpecialAttrType) - DoneToday(role));

    /// <summary>该层是否享受首次免费（free=1 且从未挑战过，对齐 SilentFbPanel.challenge）。</summary>
    internal static bool IsFreeFirst(RoleInfo role, GameConfig config, int layer, JsonElement entry) =>
        Int(entry, "free", 0) != 0 && !IsFirstDone(role, layer);

    /// <summary>是否持有扫荡特权（SpecialAttrType.silentFbSweep=85；客户端 sweepBtn 只在 checkSpAttr(85,1) 时发 C61/3）。</summary>
    internal static bool IsSweepEntitled(RoleInfo role, GameConfig config) =>
        Special(role, config, SweepSpecialAttrType) >= 1;

    /// <summary>
    /// 是否激活沉默秘境双爆：TeQuanConfig[302].specAttr {type:505,value:2}（item 21242 描述「使用后沉默秘境杀怪必定触发双爆，扫荡时也可生效」）。
    /// 真实击杀由 CombatHandler.CreateDrops 强制 rounds=2，扫荡由 C61/3 对每只配置怪物执行两轮 RollMonsterRewards。
    /// </summary>
    internal static bool DoubleDropActive(RoleInfo role, GameConfig config) =>
        Special(role, config, DoubleDropSpecialAttrType) >= 1;

    /// <summary>
    /// 沉默秘境挑战结算额外奖励（r216）：TeQuanConfig[305,306]（ItemConfig 21245「沉默秘境送灵符」/21246「沉默秘境送材料」）
    /// 经 ExperienceCardCC.dataMap 判定有效后追加 TaskTemplateAddUpConfig[tqId=305/306,target=1].rewards
    /// （33×100000 灵符 / 300014×30），对齐主包 630994 SilentFbCC.privilegeAdd 与 LevelUpTaskCC.linkReward。
    /// 每次成功挑战/扫荡各发放一次，双爆轮数不影响该额外奖励。
    /// </summary>
    internal static List<RewardInfo> PrivilegeBonusRewards(RoleInfo role, GameConfig config)
    {
        List<RewardInfo> result = [];
        HashSet<int> active = [];
        foreach (int id in BonusPrivilegeIds)
            if (PrivilegeHelper.HasActive(role, id)) active.Add(id);
        if (active.Count == 0) return result;
        JsonElement table = config.Table("TaskTemplateAddUpConfig");
        if (table.ValueKind != JsonValueKind.Object) return result;
        foreach (JsonProperty pair in table.EnumerateObject())
        {
            JsonElement row = pair.Value;
            if (row.ValueKind != JsonValueKind.Object) continue;
            if (!active.Contains(Int(row, "tqId", 0))) continue;
            // 客户端 LevelUpTaskCC.isTarget 对 target==1 直接满足；305/306 均为 target=1。
            if (Int(row, "target", 0) != 1) continue;
            if (row.TryGetProperty("rewards", out JsonElement rewards) && rewards.ValueKind == JsonValueKind.Array)
                result.AddRange(RewardHelper.Read(rewards));
        }
        return result;
    }

    /// <summary>按 type+id 合并奖励展示项（保持首次出现顺序），使 S61/3 结果窗与 S61/8 及背包实际入账一致。</summary>
    internal static List<RewardInfo> MergeRewards(IEnumerable<RewardInfo> rewards)
    {
        List<RewardInfo> merged = [];
        foreach (RewardInfo reward in rewards)
        {
            int index = merged.FindIndex(item => item.Type == reward.Type && item.Id == reward.Id);
            if (index < 0) merged.Add(reward);
            else merged[index] = new RewardInfo(reward.Type, reward.Id, checked(merged[index].Count + reward.Count));
        }
        return merged;
    }

    /// <summary>关联活动（576/601/631/661）中是否有开放项（客户端 isHaveAct 仅用于显示入口/跳转，不授予扫荡）。</summary>
    internal static bool HasOpenAct(RoleInfo role, GameConfig config) =>
        ActIds(config).Any(id => ActivityHelper.IsOpen(role, config, id));

    /// <summary>
    /// 在提交候选上消耗一次挑战/扫荡资格：首次免费层不扣每日次数，其余扣 1 次（不足提示与客户端
    /// Lang.chenmomijing4 一致）；同时把该层标记为已挑战，使客户端 S61/1 challenge 与本层免费状态同步。
    /// </summary>
    internal static bool ConsumeAttempt(RoleInfo candidate, GameConfig config, int layer, JsonElement entry)
    {
        bool free = IsFreeFirst(candidate, config, layer, entry);
        if (!free && RemainCount(candidate, config) <= 0)
            throw new GameplayException("今日挑战次数已用完");
        if (!free)
        {
            int used = DoneToday(candidate);
            candidate.Game.Counters[DayKey] = ItemUseCountHelper.CurrentDay();
            candidate.Game.Counters[CountKey] = checked(used + 1);
        }
        candidate.Game.Counters[FirstPrefix + layer.ToString(CultureInfo.InvariantCulture)] = 1;
        return free;
    }

    /// <summary>S61/1 状态：count=今日已用次数，challenge=已挑战层（key=层号,value=1）。</summary>
    internal static s2cSilentFbInfo Info(RoleInfo role, GameConfig config)
    {
        s2cSilentFbInfo info = new() { Count = DoneToday(role) };
        foreach ((int layer, int _) in LayerList(config))
            if (IsFirstDone(role, layer))
                info.Challenge.Add(new KeyValueProto { Key = layer, Value = 1 });
        return info;
    }

    /// <summary>SilentFbBossConfig[layer] 中的怪物模板编号列表（每层 24 个点位）。</summary>
    internal static List<int> MonsterIds(GameConfig config, int layer)
    {
        List<int> result = [];
        if (!config.Table("SilentFbBossConfig").TryGetProperty(layer.ToString(CultureInfo.InvariantCulture), out JsonElement rows) ||
            rows.ValueKind != JsonValueKind.Object)
            return result;
        foreach (JsonProperty pair in rows.EnumerateObject())
            if (pair.Value.ValueKind == JsonValueKind.Object &&
                pair.Value.TryGetProperty("monsterId", out JsonElement id) && id.TryGetInt32(out int monsterId) && monsterId > 0)
                result.Add(monsterId);
        return result;
    }

    /// <summary>该层配置怪物总数，用于 S61/4 初始剩余怪物数。</summary>
    internal static int MonsterCount(GameConfig config, int layer) => MonsterIds(config, layer).Count;

    /// <summary>
    /// 进入 36801..36810 时开启新一轮挑战：清理该层上一次的击杀/通关键并记录进入层与时刻（Unix 秒），
    /// 与切图位置同次保存；重进同一层会重建全部配置怪物，旧击杀不跨轮残留。
    /// </summary>
    internal static void OnMapEntered(RoleInfo candidate, GameConfig config)
    {
        if (!IsMap(config, candidate.InstanceId, candidate.MapId))
            return;
        int layer = LayerOf(config, candidate.InstanceId);
        ClearLayerRun(candidate, layer);
        candidate.Game.Counters[EnterLayerKey] = layer;
        candidate.Game.Counters[EnterAtKey] = checked((int)DateTimeOffset.UtcNow.ToUnixTimeSeconds());
    }

    /// <summary>离开剑魂秘境/退出/登录归一化时清理本轮进入与击杀状态（保留今日次数与首通挑战标记）。</summary>
    internal static void ClearRun(RoleInfo candidate)
    {
        foreach (string key in candidate.Game.Counters.Keys
                     .Where(key => key.StartsWith(KillPrefix, StringComparison.Ordinal) ||
                         key.StartsWith(PassedPrefix, StringComparison.Ordinal) ||
                         key == EnterLayerKey || key == EnterAtKey).ToArray())
            candidate.Game.Counters.Remove(key);
    }

    /// <summary>清理指定层上一轮的击杀点位与通关键，保留 silent-fb:first:{layer} 首通记录。</summary>
    internal static void ClearLayerRun(RoleInfo candidate, int layer)
    {
        string killPrefix = KillPrefix + layer.ToString(CultureInfo.InvariantCulture) + ":";
        string passedKey = PassedPrefix + layer.ToString(CultureInfo.InvariantCulture);
        foreach (string key in candidate.Game.Counters.Keys
                     .Where(key => key.StartsWith(killPrefix, StringComparison.Ordinal) || key == passedKey).ToArray())
            candidate.Game.Counters.Remove(key);
    }

    /// <summary>读取挑战时限（秒）：测试环境变量优先，否则 InstanceConfig[fbId].remainTime=5 按分钟折算为 300 秒。</summary>
    internal static int LimitSeconds(GameConfig config, int fbId)
    {
        string? env = Environment.GetEnvironmentVariable(LimitSecondsEnv);
        if (int.TryParse(env, NumberStyles.Integer, CultureInfo.InvariantCulture, out int overridden) && overridden > 0)
            return overridden;
        if (config.Table("InstanceConfig").TryGetProperty(fbId.ToString(CultureInfo.InvariantCulture),
                out JsonElement instance) && instance.ValueKind == JsonValueKind.Object)
        {
            int minutes = Int(instance, "remainTime", 0);
            if (minutes > 0)
                return checked(minutes * 60);
        }
        return 300;
    }

    /// <summary>本轮进入时刻（Unix 秒）；未记录返回 0。</summary>
    internal static long EnterAt(RoleInfo role) =>
        role.Game.Counters.GetValueOrDefault(EnterAtKey);

    /// <summary>当前剩余挑战秒数（不超过时限，未记录进入时刻按已到期处理）。</summary>
    internal static int RemainingSeconds(GameConfig config, RoleInfo role)
    {
        if (!IsMap(config, role.InstanceId, role.MapId)) return 0;
        long entered = EnterAt(role);
        if (entered <= 0) return 0;
        int limit = LimitSeconds(config, role.InstanceId);
        long elapsed = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - entered;
        return (int)Math.Clamp(limit - elapsed, 0, limit);
    }

    /// <summary>挑战倒计时是否已到期（用于每秒检查强制离场与击杀结算保护）。</summary>
    internal static bool IsExpired(RoleInfo role, GameConfig config) =>
        IsMap(config, role.InstanceId, role.MapId) && RemainingSeconds(config, role) <= 0;

    /// <summary>本轮进入层号是否与当前副本一致（防止旧存档/异常位置误结算）。</summary>
    internal static bool InCurrentRun(RoleInfo role, GameConfig config, int layer) =>
        IsMap(config, role.InstanceId, role.MapId) && LayerOf(config, role.InstanceId) == layer &&
        role.Game.Counters.GetValueOrDefault(EnterLayerKey) == layer && EnterAt(role) > 0;

    /// <summary>解析 SilentFbBossConfig 点位编号（Key 格式 silent-fb:{instanceId}:{index}）。</summary>
    internal static int SpawnIndex(int instanceId, string key)
    {
        string prefix = $"silent-fb:{instanceId.ToString(CultureInfo.InvariantCulture)}:";
        return key.StartsWith(prefix, StringComparison.Ordinal) &&
               int.TryParse(key.AsSpan(prefix.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out int index) &&
               index > 0 ? index : 0;
    }

    /// <summary>本轮该层已击杀点位数。</summary>
    internal static int KilledCount(RoleInfo role, GameConfig config, int layer)
    {
        if (!TryLayer(config, layer, out _, out _)) return 0;
        int killed = 0;
        foreach (int index in BossPoints(config, layer).Keys)
            if (role.Game.Counters.GetValueOrDefault(KillKey(layer, index)) > 0)
                killed++;
        return killed;
    }

    /// <summary>本轮该层剩余怪物数（配置点位数 - 已击杀点位数）。</summary>
    internal static int RemainingCount(RoleInfo role, GameConfig config, int layer) =>
        Math.Max(0, MonsterCount(config, layer) - KilledCount(role, config, layer));

    internal static string KillKey(int layer, int index) =>
        KillPrefix + layer.ToString(CultureInfo.InvariantCulture) + ":" + index.ToString(CultureInfo.InvariantCulture);

    /// <summary>读取 SilentFbBossConfig[layer] 点位表：index -> (monsterId, x, y, mapShow)。</summary>
    internal static SortedDictionary<int, (int MonsterId, int X, int Y)> BossPoints(GameConfig config, int layer)
    {
        SortedDictionary<int, (int MonsterId, int X, int Y)> result = [];
        if (!config.Table("SilentFbBossConfig").TryGetProperty(layer.ToString(CultureInfo.InvariantCulture),
                out JsonElement rows) || rows.ValueKind != JsonValueKind.Object)
            return result;
        foreach (JsonProperty pair in rows.EnumerateObject())
        {
            JsonElement point = pair.Value;
            if (point.ValueKind != JsonValueKind.Object) continue;
            int fallback = int.TryParse(pair.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) ? parsed : 0;
            int index = Int(point, "index", fallback);
            int monsterId = Int(point, "monsterId", 0);
            int x = Int(point, "x", -1);
            int y = Int(point, "y", -1);
            if (index > 0 && monsterId > 0 && x >= 0 && y >= 0)
                result[index] = (monsterId, x, y);
        }
        return result;
    }

    /// <summary>
    /// 按 SilentFbBossConfig[layer] 点位为个人副本生成刷新规则（每点位一只，不重生）；
    /// 坐标不可通行时用最近合法格修正；重连时按 Counters 击杀键过滤已击杀点位，避免重复刷出。
    /// </summary>
    internal static IReadOnlyList<MonsterSpawn> Spawns(GameConfig config, int instanceId, int sceneId, RoleInfo? role)
    {
        if (!IsMap(config, instanceId, sceneId)) return [];
        int layer = LayerOf(config, instanceId);
        SortedDictionary<int, (int MonsterId, int X, int Y)> points = BossPoints(config, layer);
        if (points.Count == 0) return [];
        SceneInfo map = config.GetMap(instanceId, sceneId);
        HashSet<(int X, int Y)> occupied = [];
        List<MonsterSpawn> result = [];
        foreach ((int index, (int monsterId, int x, int y)) in points)
        {
            if (role is not null && role.Game.Counters.GetValueOrDefault(KillKey(layer, index)) > 0)
                continue;
            bool walkable = map.IsWalkable(x, y);
            (int X, int Y) point = walkable
                ? (x, y) : DragonDungeonHelper.Nearest(map, x, y, occupied);
            occupied.Add(point);
            result.Add(new MonsterSpawn(monsterId, point.X, point.Y, 0)
            {
                Key = $"silent-fb:{instanceId}:{index}",
                Source = $"SilentFbBossConfig/{layer}/{index}",
                SourceKind = walkable ? "client-config-coordinate" : "client-config-nearest-walkable",
                Count = 1,
                RespawnSeconds = 0
            });
        }
        return result;
    }

    /// <summary>
    /// 在真实击杀候选上推进剑魂秘境本轮进度：写入点位击杀键；剩余为 0 时发放 passReward 通关奖励并标记已通关。
    /// 超时、未处于本轮进入状态、重复点位或已通关后返回 null（不结算，不重复发奖）。
    /// </summary>
    internal static SilentFbKillResult? ApplyKill(RoleInfo candidate, GameConfig config, int instanceId,
        int sceneId, string spawnKey, int monsterId)
    {
        if (!IsMap(config, instanceId, sceneId)) return null;
        int layer = LayerOf(config, instanceId);
        if (layer <= 0 || !InCurrentRun(candidate, config, layer)) return null;
        if (RemainingSeconds(config, candidate) <= 0) return null;
        int index = SpawnIndex(instanceId, spawnKey);
        if (index <= 0) return null;
        string killKey = KillKey(layer, index);
        if (candidate.Game.Counters.GetValueOrDefault(killKey) > 0) return null;
        candidate.Game.Counters[killKey] = 1;
        int remaining = RemainingCount(candidate, config, layer);
        if (remaining > 0)
            return new SilentFbKillResult(layer, remaining, false, [], [], []);
        string passedKey = PassedPrefix + layer.ToString(CultureInfo.InvariantCulture);
        if (candidate.Game.Counters.GetValueOrDefault(passedKey) > 0)
            return new SilentFbKillResult(layer, 0, false, [], [], []);
        if (!TryLayer(config, layer, out JsonElement entry, out _))
            return new SilentFbKillResult(layer, 0, false, [], [], []);
        RewardInfo[] rewards = entry.TryGetProperty("passReward", out JsonElement pass) &&
                               pass.ValueKind == JsonValueKind.Array
            ? RewardHelper.Read(pass) : [];
        // r216 特权 305/306 额外奖励随通关奖励同候选入账，仅首次通关结算一次（双爆仅影响怪物掉落轮数）。
        List<RewardInfo> bonus = PrivilegeBonusRewards(candidate, config);
        List<RewardInfo> combined = MergeRewards(rewards.Concat(bonus));
        RewardHelper.Apply(candidate, config, combined);
        candidate.Game.Counters[passedKey] = 1;
        List<KeyValueProto> monsters = [];
        foreach ((int pointIndex, (int pointMonsterId, int _, int _)) in BossPoints(config, layer))
            if (candidate.Game.Counters.GetValueOrDefault(KillKey(layer, pointIndex)) > 0)
            {
                KeyValueProto? existing = monsters.FirstOrDefault(item => item.Key == pointMonsterId);
                if (existing is null) monsters.Add(new KeyValueProto { Key = pointMonsterId, Value = 1 });
                else existing.Value++;
            }
        monsters.Sort((left, right) => left.Key.CompareTo(right.Key));
        return new SilentFbKillResult(layer, 0, true, combined.ToArray(), monsters.ToArray(), bonus.ToArray());
    }

    /// <summary>C61/8 自动回收/熔炼结算结果（供日志与状态说明）。</summary>
    internal sealed record SilentFbRecycleResult(int RecycleItems, int RecycleCount, int SmeltItems, int SmeltCount,
        RewardInfo[] RecycleRewards, RewardInfo[] RecycleAdditionalRewards, RewardInfo[] SmeltRewards);

    /// <summary>按物品实例分配的待扣减批次：容器编号、实例号、本次扣减数量。</summary>
    private readonly record struct RecycleTake(int Bag, long Uid, int Count);

    /// <summary>
    /// C61/8 自动回收/熔炼结算：客户端收到 S61/8 后在 SilentFbCC.postSweepRwInfo 内自动调用
    /// sendSweepRwRecycle(items)，按 checkItemIsAutoRecycle 将 iSmelt.isInSelectedTypeByItemId(itemId)
    /// （类别任一已选即整类）优先归入 smelts，否则 RecycleCC.isSelect(itemId)（逐项回收位图且 recycleCond 满足）
    /// 归入 recycles，并经 C61/8 回发 itemId→count。
    /// 本方法在独立角色候选内按同一契约校验后在主背包(1)优先/乾坤袋(8)次之、最近获得实例(UID倒序)LIFO 扣减，
    /// 复用 RecycleHelper.Apply（元宝刻印/官职加成 + 特权35 secRecycleRewards）与 SmeltHelper.Apply（ItemRecycleConf[2].awards）
    /// 真实发奖；任一请求项非法则抛出 GameplayException 使整个事务回滚。
    /// </summary>
    internal static SilentFbRecycleResult ApplyRewardRecycles(RoleInfo candidate, GameConfig config,
        c2sSilentRewardRecycles request)
    {
        Dictionary<int, int> recycles = ReadRewardRecycleMap(request.Recycles, "自动回收");
        Dictionary<int, int> smelts = ReadRewardRecycleMap(request.Smelts, "自动熔炼");
        foreach (int itemId in recycles.Keys)
            if (smelts.ContainsKey(itemId))
                throw new GameplayException("同一物品不能同时自动回收与熔炼，物品已保留。");

        List<RewardInfo> recycleBase = [];
        List<RewardInfo> recycleExtra = [];
        List<RewardInfo> smeltRewards = [];
        foreach ((int itemId, int count) in recycles)
        {
            if (!RecycleHelper.IsSelected(candidate, config, itemId))
                throw new GameplayException("该物品未勾选自动回收，物品已保留。");
            JsonElement entry = BagHelper.ItemConfig(config, itemId);
            if (entry.TryGetProperty("recycleCond", out JsonElement recycleCondition) &&
                !GameplayConditionHelper.Satisfied(candidate, config, recycleCondition))
                throw new GameplayException("自动回收条件尚未满足，物品已保留。");
            foreach (IGrouping<int, RecycleTake> bag in TakeRewardItems(candidate, itemId, count).GroupBy(take => take.Bag))
            {
                RecycleTake[] takes = bag.ToArray();
                for (int offset = 0; offset < takes.Length; offset += 50)
                {
                    RecycleEntry[] batch = takes.Skip(offset).Take(50)
                        .Select(take => new RecycleEntry(take.Uid, 1, itemId, take.Count)).ToArray();
                    RecycleResult result = RecycleHelper.Apply(candidate, config, bag.Key, 0, 0, batch);
                    recycleBase.AddRange(result.Rewards);
                    recycleExtra.AddRange(result.AdditionalRewards);
                }
            }
        }
        foreach ((int itemId, int count) in smelts)
        {
            if (!SmeltHelper.IsCategorySelected(candidate, config, itemId))
                throw new GameplayException("该物品所属熔炼类别未勾选，物品已保留。");
            foreach (IGrouping<int, RecycleTake> bag in TakeRewardItems(candidate, itemId, count).GroupBy(take => take.Bag))
            {
                RecycleTake[] takes = bag.ToArray();
                for (int offset = 0; offset < takes.Length; offset += 50)
                {
                    SmeltEntry[] batch = takes.Skip(offset).Take(50)
                        .Select(take => new SmeltEntry(take.Uid, take.Count)).ToArray();
                    smeltRewards.AddRange(SmeltHelper.Apply(candidate, config, bag.Key, SmeltHelper.RecycleType, batch));
                }
            }
        }
        return new SilentFbRecycleResult(recycles.Count, recycles.Values.Sum(), smelts.Count, smelts.Values.Sum(),
            MergeRewardTotals(recycleBase), MergeRewardTotals(recycleExtra), MergeRewardTotals(smeltRewards));
    }

    /// <summary>解析 C61/8 物品数量表：键/数量必须为正整数且无重复 itemId。</summary>
    private static Dictionary<int, int> ReadRewardRecycleMap(IEnumerable<KeyValueIntDouble> source, string label)
    {
        Dictionary<int, int> map = [];
        foreach (KeyValueIntDouble entry in source)
        {
            if (entry.Key <= 0 || !double.IsFinite(entry.Value) || entry.Value <= 0 ||
                entry.Value > int.MaxValue || Math.Truncate(entry.Value) != entry.Value)
                throw new GameplayException($"{label}物品编号或数量无效，物品已保留。");
            int count = (int)entry.Value;
            if (!map.TryAdd(entry.Key, count))
                throw new GameplayException($"{label}物品重复，物品已保留。");
        }
        return map;
    }

    /// <summary>
    /// 为指定物品编号分配待扣减实例：仅主背包(1)/已穿戴之外的乾坤袋(8)实例，主背包优先，同容器按 UID 降序
    /// （最近发放/拾取的实例先扣，保留玩家原有同编号物品）；数量不足时拒绝整个事务。
    /// </summary>
    private static List<RecycleTake> TakeRewardItems(RoleInfo role, int itemId, int count)
    {
        List<ItemInfo> available = role.Game.Items
            .Where(item => item.ItemId == itemId && item.EquipSlot < 0 && item.BagType is 1 or 8 && item.Count > 0)
            .OrderBy(item => item.BagType == 1 ? 0 : 1)
            .ThenByDescending(item => item.Uid)
            .ToList();
        int remaining = count;
        List<RecycleTake> result = [];
        foreach (ItemInfo item in available)
        {
            if (remaining <= 0) break;
            int take = Math.Min(remaining, item.Count);
            result.Add(new RecycleTake(item.BagType, item.Uid, take));
            remaining -= take;
        }
        if (remaining > 0)
            throw new GameplayException("背包中可结算的物品数量不足，物品已保留。");
        return result;
    }

    /// <summary>按 (type,id) 合并奖励总数并稳定排序，供结算日志汇总展示。</summary>
    private static RewardInfo[] MergeRewardTotals(IEnumerable<RewardInfo> source) => source
        .GroupBy(reward => (reward.Type, reward.Id))
        .Select(group => new RewardInfo(group.Key.Type, group.Key.Id, group.Sum(reward => reward.Count)))
        .OrderBy(reward => reward.Type).ThenBy(reward => reward.Id).ToArray();

    /// <summary>只读诊断：配置摘要、协议契约、规则与未实现范围。</summary>
    internal static object Status(GameConfig config)
    {
        List<object> layers = [];
        foreach ((int layer, int fbId) in LayerList(config))
        {
            if (!TryLayer(config, layer, out JsonElement entry, out _))
                continue;
            List<object> rewards = [];
            if (entry.TryGetProperty("passReward", out JsonElement pass) && pass.ValueKind == JsonValueKind.Array)
                foreach (JsonElement reward in pass.EnumerateArray())
                    rewards.Add(new
                    {
                        type = Int(reward, "type", 0),
                        id = Int(reward, "id", 0),
                        count = reward.TryGetProperty("count", out JsonElement count) && count.TryGetInt64(out long number) ? number : 0,
                        flag = reward.TryGetProperty("flag", out JsonElement flag) && flag.ValueKind == JsonValueKind.String ? flag.GetString() : null
                    });
            JsonElement scene = SceneConfig(config, fbId);
            layers.Add(new
            {
                layer,
                fbId,
                sceneId = SceneId(config, fbId),
                free = Int(entry, "free", 0),
                cond = Condition(config, entry, fbId),
                condDesc = scene.ValueKind == JsonValueKind.Object && scene.TryGetProperty("condDesc", out JsonElement desc) ? desc : default,
                sceneName = scene.ValueKind == JsonValueKind.Object && scene.TryGetProperty("sceneName", out JsonElement name) ? name : default,
                monsterCount = MonsterCount(config, layer),
                passReward = rewards
            });
        }
        int[] actIds = ActIds(config);
        return new
        {
            systemId = PackageId,
            packageId = "PackageID.SilentFb",
            packageValue = PackageId,
            displayName = "剑魂秘境",
            implemented = true,
            openSystemNote = "OpenSystemConfig 无 61 号系统条目；入口为独立系统 SilentFbCC（剑魂秘境面板），关联活动 " + string.Join("/", actIds) + " 仅用于扫荡按钮跳转活动。",
            protocols = new
            {
                c2s = new[] { 2, 3, 5, 6, 7, 8 },
                s2c = new[] { 1, 3, 4, 5, 8 },
                implementedC2s = new[] { 2, 3, 5, 6, 7, 8 },
                notImplementedC2s = Array.Empty<int>(),
                implementedS2c = new[] { 1, 3, 4, 5, 8 },
                notImplementedS2c = Array.Empty<int>(),
                note = "61/2 挑战进入 36801..36810→服务端进军并推送 S61/1+S61/4+S1/13；61/3 扫荡→发放 passReward+逐怪掉落并推送 S61/8+S61/1；61/8 自动回收/熔炼结算（r196：事务内校验已选/数量/LIFO扣物，复用 RecycleHelper.Apply 与 SmeltHelper.Apply 发奖）；S61/3 真实通关结算（success/layer/rewards/monsters）已接入；61/5 全服首爆领奖、61/6 个人首爆领奖、61/7 首爆装备回收与 S61/5 沉默首爆全量信息（r197，见 SilentFirstHelper / /api/silent-first/status）已接入。"
            },
            baseConfig = new
            {
                count = BaseCount(config),
                actIdArr = actIds,
                actJump = ActJump(config),
                sweepSpecialAttrType = SweepSpecialAttrType,
                dailySpecialAttrType = DailySpecialAttrType,
                doubleDropSpecialAttrType = DoubleDropSpecialAttrType,
                bonusPrivilegeIds = BonusPrivilegeIds
            },
            config = new
            {
                remainTimeMinutes = 5,
                remainSeconds = 300,
                remainTimeSource = "InstanceConfig[36801..36810].remainTime=5 按分钟折算 300 秒（NavSilentFbView 订阅 S1/13 显示“剩余挑战时间：$$”；测试可用 WEBGAME_SILENTFB_LIMIT_SECONDS 覆盖）",
                limitEnv = LimitSecondsEnv,
                testHpEnv = TestHpEnv,
                testOnlyDropEnv = TestOnlyDropEnv,
                timeoutTown = "50003/7003 盟重省",
                autoRewardRecycle = new
                {
                    implemented = true,
                    logTag = "r196 C61/8",
                    recycleSelection = "RecycleCC.isSelect：逐项回收位图 + ItemConfig.recycleCond 条件",
                    smeltSelection = "SmeltCC.isInSelectedTypeByItemId：itemIdTypeMap 类别 flag（类别位图任一已选即整类）",
                    takeOrder = "主背包(1)优先、乾坤袋(8)次之，同容器按实例 UID 降序（最近获得 LIFO）",
                    recycleEngine = "RecycleHelper.Apply bag=1/8 sort=0 param=0（元宝刻印/官职加成 + 特权35 secRecycleRewards）",
                    smeltEngine = "SmeltHelper.Apply type=2（ItemRecycleConf[2].awards）"
                }
            },
            layers,
            rules = new Dictionary<string, string>
            {
                ["daily"] = "所有秘境层共用每日次数：SilentFbBaseConfig.count=3 + SpecialAttr(506) - 今日已用；Counters silent-fb:day/count 按 UTC+8 业务日重置，超限提示“今日挑战次数已用完”（Lang.chenmomijing4）。",
                ["freeFirst"] = "SilentFbConfig[free=1] 且 challengeMap 未记录该层时首次挑战/扫荡不扣次数；本次同时将层标记为已挑战（silent-fb:first:{layer}=1），并通过 S61/1 challenge 下发。",
                ["condition"] = "对齐客户端 sendChallenge：进入/扫荡前核对 ScenesConfig[36801..36810].cond（type42 lvLimit：第1层 level-system:155:1>=1 剑修境界达到1阶；第2..10层 level-system:180:1>=1..9 激活沉默剑魂）；未满足返回 condDesc 文本。",
                ["challenge"] = "C61/2 校验层/条件/次数后传送到对应 36801..36810 个人副本（SceneOwnerActorId=角色，怪物/掉落按角色隔离）；进入时清理该层上一轮击杀键并记录 silent-fb:enter-layer/enter-at，由 EnterSceneAsync 推送 S61/1、S61/4（剩余怪物数）与 S1/13（fbId/剩余秒数/进入时刻）。",
                ["spawn"] = "MonsterSpawns 对 36801..36810 按 SilentFbBossConfig[layer] 全部点位生成怪物（每点位一只、RespawnSeconds=0 不重生；坐标不可通行用最近合法格修正；重连按 Counters 击杀键过滤已击杀点位）。",
                ["kill"] = "真实击杀（CombatAttackHandler lethal 候选内）调用 SilentFbHelper.ApplyKill 写入 silent-fb:kill:{layer}:{index}=1，提交后推送 S61/4 剩余怪物数并写 r194 日志；超时/非本轮/重复点位不结算。",
                ["pass"] = "剩余怪物数为 0 时在死亡候选内发放 SilentFbConfig.passReward（RewardHelper.Read/Apply，带 flag=bide），标记 silent-fb:passed:{layer}=1，并推送 S61/3 {success=1,layer,rewards=passReward,monsters=按模板汇总的击杀数量}；客户端 postSilentFbResult 置 challengeMap[layer]=1 并打开 SilentFbResultWin。",
                ["timeout"] = "进入时发送 S1/13（Guanqia.postFbTime）：剩余秒数=InstanceConfig.remainTime×60=300（测试环境变量覆盖）；角色 1 秒回调 AdvanceSilentFbAsync 到期强制离场回盟重省 50003/7003（恢复死亡血蓝）并清理本轮状态/怪物与客户端 S1/13 记录；登录归一化对超时/无进入状态的秘境位置回城。",
                ["exit"] = "结果窗按钮/退出提示走原生 C1/4（UserFb.sendExitFb），ExitDragonDungeonAsync 的 TryExitSilentFbAsync 返回盟重省并清理本轮击杀/进入状态与个人副本怪物。",
                ["sweep"] = "C61/3 仅在持有 SpecialAttr(85)=silentFbSweep 时受理（对齐 SilentFbPanel.sweepBtn 的 checkSpAttr(85,1)）；按该层 passReward 与每只配置怪物 RollMonsterRewards 实际结算并推送 S61/8（currency/items/monsters）。",
                ["doubleDrop"] = "沉默秘境双爆（r214）：SpecialAttr(505)>=1（TeQuanConfig[302].specAttr 505=2，item 21242「使用后沉默秘境杀怪必定触发双爆，扫荡时也可生效」，使用 21242 经通用 useType=38 激活特权 302）时，真实击杀 36801..36810 怪物在 CombatHandler.CreateDrops 强制 rounds=2（独立于 DropRuleHelper 公共地图双爆白名单，个人副本同样生效）；C61/3 扫荡对每只配置怪物执行两轮 DragonDungeonHelper.RollMonsterRewards 并合并进 S61/8 rewards（monsters 击杀模板计数不翻倍）；passReward 不翻倍。",
                ["privilegeBonus"] = "沉默秘境送灵符/送材料特权（r216）：TeQuanConfig[305,306].specAttr 为空但由 ItemConfig[21245]「使用后每挑战1次沉默秘境可额外获得10万灵符」（useType=38/useArg=305/autoUse=2）与 [21246]「使用后每挑战1次沉默秘境可额外获得30个仙玉」（useType=38/useArg=306/autoUse=2）经通用 ItemUseHelper.UsePrivilege→PrivilegeHelper.ActivateTimed 激活，登录后 S3/35 写入 ExperienceCardCC.dataMap[305/306]；有效时按 TaskTemplateAddUpConfig[10/11]（tqId=305/306、target=1、rewards=33×100000 / 300014×30，对齐主包 LevelUpTaskCC.linkReward 与 SilentFbCC.privilegeAdd 的 33/300014 奖励项）在每次成功通关（SilentFbHelper.ApplyKill 首次通关 S61/3）与每次扫荡（C61/3→S61/8）额外发放一次，并入结果 rewards 展示（同 type+id 合并）；双爆轮数不翻倍该额外奖励；无有效特权不发放；失败/退出/重复通关不发放。",
                ["recycles"] = "C61/8 自动回收/熔炼结算（r196）：客户端收到 S61/8 后按 SilentFbCC.checkItemIsAutoRecycle 自动回发 itemId→count；smelts 优先按 SmeltCC.isInSelectedTypeByItemId（类别任一已选即整类），recycles 按 RecycleCC.isSelect（逐项已选且 recycleCond 满足）。服务端在 CommitGameplayAsync 事务内校验正数整数数量/无重复/不得同时回收与熔炼/已选状态与配置，主背包优先、UID 降序 LIFO 扣减未穿戴实例并分批调用 RecycleHelper.Apply（bag=1/8,sort=0,param=0，保留元宝刻印/官职加成与特权35额外奖励）和 SmeltHelper.Apply（type=2，ItemRecycleConf[2].awards）；任一非法项回滚并提示，成功后由 NotifyGameplayAsync 同步背包/货币并写 r196 日志。"
            },
            notImplemented = new[]
            {
                "SpecialAttr(505)/(506)/(85) 由通用 useType=38 道具 21242/21243/21244 激活 TeQuanConfig 302/303/304 后生效（r214 实测真实道具使用与 505 双爆）；经验卡 305/306（item 21245/21246 沉默秘境送灵符/送材料）额外奖励已由 r216 接入（S61/3 通关与 C61/3 扫荡追加 33×100000 / 300014×30）；TeQuan 32 旧扫荡卡未新增单独来源",
                "副本内怪物掉落仍走本地通用 CreateDrops 地面掉落（未改为通关直发），S61/3 rewards 展示 passReward 与特权 305/306 额外奖励；秘境失败/死亡退出未做单独结算提示",
                "remainTime=5 按分钟折算 300 秒为依据 NavSilentFbView 显示挑战时间推断，未登录线上抓包核对具体秒数"
            },
            onlineBasis = "本地 1460 decoded-config（SilentFbBaseConfig/SilentFbConfig/SilentFbBossConfig/InstanceConfig/ScenesConfig/OpenSystemConfig/ScenesAreaConfig/LanguageConfig/ItemConfig/ItemRecycleConfig/ItemRecycleConf/PetSwallowConfig/ItemRecycleChooseMexConfig/SilentFirstBaseConfig/SilentFirstConfig/SilentFirstGlobalConfig/SilentFirstRecycleConfig/TeQuanConfig[32,302,303,304,305,306]/ItemConfig[21242,21243,21244,21245,21246]/TaskTemplateAddUpConfig[10,11]（tqId=305/306,target=1,rewards=0:33×100000 / 1:300014×30））与双端同版本主包模块 630994 SilentFbCC（privilegeAdd 读 ExperienceCardCC.dataMap[SpecialConfType.silentFbMoney=305/silentFbItem=306] + LevelUpTaskCC.linkReward(CADSpyFlag) 按 TaskTemplateAddUpConfig target==1 追加 rewards；postSweepRwInfo→sendSweepRwRecycle/checkItemIsAutoRecycle）、880777 LevelUpTaskCC（getTaskCfg 按 TaskTemplateAddUpConfig.tqId 匹配、isTarget target==1 直接成立、linkReward/getFlagReward）、324251 ExperienceCardCC/69037 ExperienceCardData（S3/35/36 特权表）、414376 SpecialAttrType/SpecialConfType 枚举（silentFbMoney=305/silentFbItem=306/CADSpyFlag=jiaobiao_tequan）、344856 RecycleCC（isSelect 逐项位图+recycleCond）、SmeltCC（isInSelectedTypeByItemId 类别 flag、S127/26 位图）、214683 SilentFbPanel、486308 SilentFbRedPoint、816355 SilentFbResultWin、726161 NavSilentFbView、376196 UserFb（sendExitFb=C1/4、postFbTime=S1/13）、510722 PackageID.SilentFb=61、109031 SilenceFirstCC（S61/5、C61/5/6/7）、230294 SilenceFirstTipsWin、728947 SilencePersonalFirstPanel、38341 SilenceServerFirstPanel、804489 SilenceFreeloadGoldItem；主包 protobuf 定义 61:1/2/3/4/5/8 字段号；未登录线上 9377 抓包。",
            verification = "round 216 静音无头 Edge 实测沉默秘境特权 305/306 额外奖励（真实道具 21245/21246 autoUse=2 登录自动激活 TeQuan305/306；扫荡 S61/8 与真实通关 S61/3 追加 33×100000/300014×30，双爆不翻倍、无特权不发）；详见 analysis/9377/silentfb-privilege-bonus-r216-verification-20261224.json；round 214 静音无头 Edge 实测沉默秘境双爆 SpecialAttr(505) 与真实道具激活 21242/21243/21244→TeQuan302/303/304（r214 扫荡 1000761 单倍/双爆对照、真实击杀 130113 tierLow 掉落 1/2 件）；round 197 静音无头 Edge 实测沉默首爆 C61/5/6/7 与 S61/5：见 analysis/9377/silentfirst-r197-verification-20261223.json；round 196/194/191 已完成 C61/8/C61/3 扫荡回收、真实刷怪/S61/4/S61/3/S1/13/C1/4/S61/1/首次免费/C61/2；详见 analysis/9377/silentfb-recycle-r196-verification-20261223.json、analysis/9377/silentfb-run-r194-verification-20261223.json 与 analysis/9377/silent-fb-r191-verification-20261223.json"
        };
    }
}
