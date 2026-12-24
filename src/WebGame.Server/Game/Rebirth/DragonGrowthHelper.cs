using System.Text.Json;

namespace WebGame.Server;

/// <summary>火龙成长的常驻来源和专属倍率，法象附体另归Buff层。</summary>
internal static class DragonGrowthHelper
{
    /// <summary>限定专属倍率只增强生命、三攻及双防的固定来源。</summary>
    /// <param name="type">尚未展开的原始属性号。</param><returns>属于基础固定属性时为真。</returns>
    internal static bool IsBasic(int type) => type == 2 || type is >= 4 and <= 21 or 179 or 180;

    /// <summary>从当前等级读取火龙常驻属性，零级预览与法象附体属性不进入永久面板。</summary>
    /// <param name="role">具有完整成长事实的角色。</param><param name="config">固定配置。</param>
    /// <param name="sources">其余已收集且未经本模块倍率放大的常驻来源。</param>
    /// <returns>独立原始来源，百分比不提前合并。</returns>
    internal static KeyValuePair<int, double>[] GetAttributes(RoleInfo role, GameConfig config,
        IEnumerable<KeyValuePair<int, double>> sources)
    {
        List<(int Type, int Id, KeyValuePair<int, double> Attribute)> raw = [];
        // 道具成长、肉身及创灭已有独立来源，不能因目录扩充而重复叠加。
        int[] separateSources = [78, 156, 159, 160, 165, 192, 193, 204, 209, 257, 258, 259, 260, 261, 265];
        foreach (int type in LevelGrowthHelper.Types.Except(separateSources))
            foreach (JsonProperty branch in LevelGrowthHelper.Branches(config, type).EnumerateObject())
            {
                int id = int.Parse(branch.Name, System.Globalization.CultureInfo.InvariantCulture);
                if (type == 146 && id == 1 || LevelGrowthHelper.Level(role, type, id) <= 0)
                    continue;
                foreach (var attribute in LevelGrowthHelper.Attributes(role,
                             LevelGrowthHelper.Current(role, config, type, id)))
                    raw.Add((type, id, attribute));
                // 祖灵图腾升阶（242/245/248/251/254）已点亮随机属性来自 LevelTypeRandAttrConfig，按当前位掩码叠加。
                foreach (var attribute in PrimordialTotemHelper.RandAttributes(role, config, type, id))
                    raw.Add((type, id, attribute));
            }
        foreach (JsonElement suit in LevelGrowthHelper.GrowthSuits(role, config))
            foreach (var attribute in LevelGrowthHelper.Attributes(role, suit))
                raw.Add((CombatEffectHelper.Number(suit, "type"), 0, attribute));
        // NewSilenceSwordPanel的里程碑描述提供独立永久属性，不依赖当前等级表属性。
        foreach (var attribute in DragonSwordHelper.GetAttributes(role))
            raw.Add((155, 1, attribute));
        // 玄灵鹿UI明确8%，配置与衣柜镜像均没有663；这里只补一次激活来源。
        if (LevelGrowthHelper.Level(role, 163, 1) > 0)
            raw.Add((163, 1, new(663, 800)));
        var all = sources.Concat(raw.Select(row => row.Attribute)).ToArray();
        double swordBonus = all.Where(row => row.Key == 663).Sum(row => row.Value);
        double petBonus = all.Where(row => row.Key == 678).Sum(row => row.Value);
        return raw.Select(row => new KeyValuePair<int, double>(row.Attribute.Key,
            Math.Truncate(row.Attribute.Value * (IsBasic(row.Attribute.Key)
                ? 1 + (row.Type == 155 ? swordBonus :
                    row.Type == 163 && row.Id == 2 ? petBonus : 0) / 10000d : 1)))).ToArray();
    }

    /// <summary>识别神宠成长解锁的衣柜镜像，历史外观只提供幻化，不重复贡献当前成长属性。</summary>
    /// <param name="config">固定等级及物品配置。</param><param name="dressId">实际衣柜编号。</param>
    /// <returns>属于163成长的奖励外观时为真。</returns>
    internal static bool IsPetMirror(GameConfig config, int dressId) => PetMirrors(config).Contains(dressId);

    // 衣柜逐件查询会反复展开163全部层奖励并线性扫描两万条ItemConfig，每次约6ms；
    // 属性重算每件激活外观查一次，整份面板因此多出上百毫秒，故按配置快照缓存一次结果。
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<GameConfig,
        Lazy<HashSet<int>>> petMirrorCache = new();

    /// <summary>取得本配置快照中全部法象镜像衣柜编号，首次访问时构建。</summary>
    /// <param name="config">固定配置。</param>
    /// <returns>只读使用的编号集合。</returns>
    private static HashSet<int> PetMirrors(GameConfig config) =>
        petMirrorCache.GetValue(config, value => new Lazy<HashSet<int>>(() =>
        {
            HashSet<int> mirrors = [];
            foreach (JsonProperty branch in LevelGrowthHelper.Branches(value, 163).EnumerateObject())
                foreach (JsonProperty level in branch.Value.EnumerateObject())
                    if (level.Value.TryGetProperty("rewards", out JsonElement rewards))
                        foreach (RewardInfo reward in RewardHelper.Read(rewards))
                            if (reward.Type == 1 &&
                                value.TryEntry("ItemConfig", reward.Id, out JsonElement item) &&
                                item.TryGetProperty("useArg", out JsonElement argument) &&
                                argument.ValueKind == JsonValueKind.Object &&
                                CombatEffectHelper.Number(argument, "id") is int id && id > 0)
                                mirrors.Add(id);
            return mirrors;
        }, LazyThreadSafetyMode.ExecutionAndPublication)).Value;

    /// <summary>法象与剑修按当前UI比较成长阶数，始祖八件附体增减伤使用独立乘区。</summary>
    /// <param name="source">真实玩家攻击来源。</param><param name="target">真实玩家目标。</param>
    /// <param name="config">当前固定配置。</param><returns>仅本次玩家攻击使用的伤害倍率。</returns>
    internal static decimal Suppression(RoleInfo source, RoleInfo target, GameConfig config)
    {
        decimal bonus = 0;
        if (source.Game.Buffs.TryGetValue("dragon:dharmic", out BuffInfo? buff) &&
            (buff.ExpiresAtUnixMilliseconds == 0 ||
             buff.ExpiresAtUnixMilliseconds > DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) &&
            LevelGrowthHelper.Level(source, 146, 4) > LevelGrowthHelper.Level(target, 146, 4))
            bonus += .1m;
        if (LevelGrowthHelper.Level(source, 155, 1) > LevelGrowthHelper.Level(target, 155, 1))
        {
            string description = LevelGrowthHelper.Current(source, config, 155, 1)
                .GetProperty("desc").GetString() ?? "";
            // 只恢复UI明确的百分比；不把境界等级或属性234猜作伤害系数。
            var match = System.Text.RegularExpressions.Regex.Match(description, @"(?:T:)?(\d+)%");
            if (match.Success && int.TryParse(match.Groups[1].Value, out int percent))
                bonus += percent / 100m;
        }
        // 本地顺序：成长压制合计后，再应用始祖套装明确的攻击及防守倍率。
        var ancestral = DragonAncestralHelper.Multipliers(source, target, config);
        return (1 + bonus) * ancestral.Outgoing * ancestral.Incoming;
    }
}
