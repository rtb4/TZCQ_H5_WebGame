using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>统一读取怪物模板的有效属性，不把高级怪物血量裁剪到角色的int范围。</summary>
internal static class MonsterHelper
{
    /// <summary>按副本场景应用本地生命缩放，使瑶池神女首次生成与复生使用同一上限。</summary>
    /// <param name="config">固定客户端配置。</param><param name="instanceId">副本编号。</param>
    /// <param name="sceneId">场景编号。</param><param name="monsterId">真实怪物模板号。</param>
    /// <returns>最终生命上限；非瑶池地图与模板值相同。</returns>
    public static decimal SpawnHp(GameConfig config, int instanceId, int sceneId, int monsterId)
    {
        decimal hp = MaximumHp(config, monsterId);
        // 瑶池神女BOSS模板生命固定在60亿以上，本地单人强度要打十多分钟，表现为“掉血慢”；
        // 按本地规则 YaochiBossHpPercent 缩放（默认10%），首次生成与复生共用同一口径。
        if (config.Combat.YaochiBossHpPercent < 100 &&
            (YaochiFairylandHelper.IsMap(instanceId, sceneId) || YaochiShrineHelper.IsMap(instanceId, sceneId)))
            hp = Math.Max(1, decimal.Floor(hp * config.Combat.YaochiBossHpPercent / 100m));
        // 腾龙遗迹台子BOSS模板生命在29万亿~60万亿，单人本服根本打不动，等于“打不了”；
        // 本服把四层台子BOSS统一压到400亿封顶，与跨服推塔的层BOSS同一量级。
        else if (WastelandAbyssHelper.IsFightMap(config, instanceId) && hp > WastelandAbyssHelper.BossHpCap)
            hp = WastelandAbyssHelper.BossHpCap;
        // 沙城战场的皇旗模板生命9000万，是给八区几百人一起砍的；本服单角色砍一面旗要很久，
        // 表现为“皇旗砍起来好慢”。把皇旗压到300万，和弓箭守卫的125万同一量级，单人一分钟内能破。
        else if (GuildCrossBattleHelper.IsBattleMap(instanceId) &&
                 monsterId == GuildCrossBattleHelper.FlagMonster &&
                 hp > GuildCrossBattleHelper.FlagHpCap)
            hp = GuildCrossBattleHelper.FlagHpCap;
        // 龙渊会武擂台主沿用宫廷法师模板，跨服模板生命太高，单人本服压到150万，半分钟能分出胜负。
        else if (Fight1V1ArenaHelper.IsArena(instanceId) &&
                 monsterId == Fight1V1ArenaHelper.OpponentMonster &&
                 hp > Fight1V1ArenaHelper.OpponentHp)
            hp = Fight1V1ArenaHelper.OpponentHp;
        // 五域争霸的 BOSS 模板生命在 8 亿~853 万亿（给整轮几十个区的玩家一起砍），
        // 本服单角色砍不动，等于“BOSS 不掉血”。按 bossLevel 压到 150 万~500 万，一分钟内能收一只。
        else if (FiveRegionHelper.IsMap(instanceId) && FiveRegionHelper.IsBoss(monsterId) &&
                 hp > FiveRegionBossHp(monsterId))
            hp = FiveRegionBossHp(monsterId);
        // 五行地狱五十层的鬼王模板生命 34.3 万亿~233.9 万亿、还带 100 条血（原服整组人合砍），
        // 本服单人打不动，血条纹丝不动等于“血量不对”。按层推进序号压到 300 万/1000 万/3000 万，
        // 与瑶池、腾龙、五域同一口径，单人 1~3 分钟能收一只。
        else if (WuxingHellHelper.IsMap(instanceId) && hp > WuxingHellHelper.BossHpCap(instanceId))
            hp = WuxingHellHelper.BossHpCap(instanceId);
        // 混沌之地（201101~201705）的混沌鬼王模板同样是 24 万亿级并带 100 条血，
        // 单人本服血条不动；与五行地狱同一口径按境压到 5000 万 / 1 亿 / 2 亿。
        else if (ChaosLandHelper.IsMap(instanceId) && hp > ChaosLandHelper.BossHpCap(instanceId))
            hp = ChaosLandHelper.BossHpCap(instanceId);
        // 岁典夺宝秘境的八只 BOSS 模板生命 9 亿（整轮几十个区合砍的量级），
        // 单人本服按 3000 万封顶，一局 30 分钟够打完一轮。
        else if (ReliveTreasureHelper.IsMap(instanceId, sceneId) && hp > ReliveTreasureHelper.BossHpCap)
            hp = ReliveTreasureHelper.BossHpCap;
        return hp;
    }

    /// <summary>五域 BOSS 的本地生命上限：三级 500 万、二级 300 万、一级 150 万。</summary>
    /// <param name="monsterId">BOSS 模板号。</param>
    /// <returns>生命上限。</returns>
    private static decimal FiveRegionBossHp(int monsterId) => (monsterId - FiveRegionHelper.BossFirst) % 10 switch
    {
        <= 0 => 5_000_000m,
        <= 3 => 3_000_000m,
        _ => 1_500_000m
    };

    /// <summary>从模板中显式的最大生命属性构建十进制运行值，缺失或溢出时拒绝生成。</summary>
    /// <param name="config">固定客户端配置。</param><param name="monsterId">真实怪物模板号。</param>
    /// <returns>严格大于零、可转为协议double的生命上限。</returns>
    /// <exception cref="InvalidDataException">模板或生命属性无效。</exception>
    public static decimal MaximumHp(GameConfig config, int monsterId)
    {
        if (!config.TryEntry("MonstersConfig", monsterId,
                out JsonElement template) ||
            !template.TryGetProperty("attrs", out JsonElement attributes) ||
            attributes.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException($"怪物 {monsterId} 缺少属性配置。");
        decimal maximum = 0;
        foreach (JsonElement attribute in attributes.EnumerateArray())
        {
            if (attribute.GetProperty("type").GetInt32() != 2)
                continue;
            if (!attribute.TryGetProperty("value", out JsonElement value) ||
                value.ValueKind != JsonValueKind.Number || !value.TryGetDecimal(out decimal hp))
                throw new InvalidDataException($"怪物 {monsterId} 生命属性超出有效十进制范围。");
            try { maximum = checked(maximum + hp); }
            catch (OverflowException ex)
            {
                throw new InvalidDataException($"怪物 {monsterId} 生命属性合计溢出。", ex);
            }
        }
        if (maximum <= 0)
            throw new InvalidDataException($"怪物 {monsterId} 没有有效的正生命上限。");
        // 内部精确累计伤害；网络仍按固定客户端的double类型发送生命。
        return maximum;
    }
}
