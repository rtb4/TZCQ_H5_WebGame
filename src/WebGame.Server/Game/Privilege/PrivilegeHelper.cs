using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>持久化已确认特权卡的真实期限；普通属性、通用Buff与特殊功能属性分别计算。</summary>
internal static class PrivilegeHelper
{
    /// <summary>本地已确认的特权规则：等级上限等原服未留明文的边界，不含角色事实。</summary>
    private static readonly Lazy<JsonElement> LocalRules = new(() => JsonSerializer.Deserialize<JsonElement>(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Data", "local-privilege-rules.json"))));

    /// <summary>提供给充值等调用方读取“档位首充额外道具”等已确认规则。</summary>
    internal static JsonElement Rules => LocalRules.Value;

    /// <summary>按主会话实际相对时长激活首次永久卡，不回放官方账号的绝对结束时间。</summary>
    /// <param name="role">事务内独立候选角色。</param><param name="config">固定客户端特权表。</param>
    /// <param name="id">礼包已证实的特权5、7、177或391。</param><param name="count">首次激活只允许一张。</param>
    public static void Activate(RoleInfo role, GameConfig config, int id, int count)
    {
        if (id is not (5 or 7 or 177 or 391) || count != 1)
            throw new GameplayException("该特权使用规则尚未恢复，物品已保留。");
        _ = config.Entry("TeQuanConfig", id);
        if (role.Game.Privileges.TryGetValue(id, out PrivilegeInfo? existing) && IsActive(existing))
            throw new DuplicateItemException();
        // 主会话3/36中的永久卡是未来时间：5/7加157680000秒，391加473040000秒。
        long duration = id == 391 ? 473_040_000 : 157_680_000;
        role.Game.Privileges[id] = new PrivilegeInfo
        {
            Id = id, EndTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + duration, Count = id == 177 ? 1 : 0
        };
    }

    /// <summary>在扣卡候选内激活准确的24小时极品爆率卡，同卡续时且与特权协议共用到期时刻。</summary>
    /// <param name="role">已经扣除来源道具、尚未保存发布的独立候选角色。</param>
    /// <param name="config">固定客户端道具及特权配置。</param>
    /// <param name="itemId">准确爆率卡270291至270294及272301、272302。</param>
    /// <param name="count">本批已消费的同种卡数量，每张追加配置中的86400秒。</param>
    public static void ActivateDropRateCard(RoleInfo role, GameConfig config, int itemId, int count)
    {
        (int privilegeId, double bonus) = itemId switch
        {
            270291 => (260, .05),
            270292 => (261, .06),
            270293 => (262, .08),
            270294 => (263, .10),
            272301 => (265, .06),
            272302 => (266, .08),
            _ => throw new GameplayException("该爆率卡的效果尚未确认，物品已保留。")
        };
        if (count is < 1 or > 500)
            throw new GameplayException("爆率卡使用数量无效，物品已保留。");
        var item = config.Entry("ItemConfig", itemId);
        var privilege = config.Entry("TeQuanConfig", privilegeId);
        if (item.GetProperty("useType").GetInt32() != 38 ||
            item.GetProperty("useArg").GetInt32() != privilegeId ||
            privilege.GetProperty("limitTime").GetInt64() != 86400)
            throw new GameplayException("爆率卡配置与已确认规则不符，物品已保留。");
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        long duration = checked(privilege.GetProperty("limitTime").GetInt64() * 1000 * count);
        string key = "item:" + itemId.ToString(CultureInfo.InvariantCulture) + ":drop-rate";
        // 本地规则：同卡按剩余期限续时；不同卡分别保留期限，由BuffHelper只取有效最高值。
        BuffHelper.Add(role, new BuffInfo
        {
            Key = key, Kind = BuffKind.DropRate, SourceKind = BuffSourceKind.Item,
            SourceId = itemId, StartedAtUnixMilliseconds = now,
            ExpiresAtUnixMilliseconds = checked(now + duration), DropRateBonus = bonus
        }, extendDuration: true);
        // S3/35和S3/36沿现有特权同步，秒单位直接来自实际Buff期限，避免两个计时来源偏移。
        role.Game.Privileges[privilegeId] = new PrivilegeInfo
        {
            Id = privilegeId,
            EndTime = role.Game.Buffs[key].ExpiresAtUnixMilliseconds / 1000d,
            Count = 0
        };
    }

    /// <summary>按时长激活自动巡航等特权卡，零天表示永久，限时卡在剩余期限上顺延。</summary>
    /// <param name="role">事务内独立候选角色。</param><param name="config">固定客户端特权表。</param>
    /// <param name="id">TeQuanConfig中的真实特权编号。</param>
    /// <param name="days">有效天数，零表示永久。</param><param name="count">本批已消费的卡数量。</param>
    public static void ActivateTimed(RoleInfo role, GameConfig config, int id, int days, int count)
    {
        // 特权必须真实存在于配置，避免错误useArg写入无法解释的开关。
        _ = config.Entry("TeQuanConfig", id);
        // 数量异常时保留物品，不放大成超长期限。
        if (count is < 1 or > 500)
            throw new GameplayException("该特权卡使用数量无效，物品已保留。");
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        double end = 253402300799;
        // 限时卡与已有剩余期限叠加，永久卡直接写入远端哨兵。
        if (days > 0)
            end = Math.Max(now, role.Game.Privileges.GetValueOrDefault(id)?.EndTime ?? now) +
                checked(86400L * days * count);
        role.Game.Privileges[id] = new PrivilegeInfo { Id = id, EndTime = end, Count = 1 };
    }

    /// <summary>检查指定特权当前是否有效，供没有特殊属性的功能开关使用。</summary>
    /// <param name="role">角色事实。</param><param name="id">TeQuanConfig中的特权编号。</param>
    /// <returns>当前仍在有效期内为真。</returns>
    public static bool HasActive(RoleInfo role, int id) =>
        role.Game.Privileges.TryGetValue(id, out PrivilegeInfo? privilege) && IsActive(privilege);

    /// <summary>检查特权实际结束时间，不把曾经激活过的记录永久视为有效。</summary>
    /// <param name="privilege">持久化体验卡事实。</param>
    /// <returns>当前时间尚未达到结束时间时为true。</returns>
    public static bool IsActive(PrivilegeInfo privilege) =>
        double.IsFinite(privilege.EndTime) && privilege.EndTime > DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    /// <summary>把「防御9」等特权的controlTarget[14]效果落成面板：最小双防永久固定为最大双防。</summary>
    /// <param name="role">本次重算角色或候选。</param><param name="config">固定客户端特权表。</param>
    /// <param name="attributes">本轮已经结算百分比与最终属性、尚未规范化的面板。</param>
    /// <remarks>
    /// ItemConfig[270276]（【防御9】永久）useType=38、useArg=89；TeQuanConfig[89].specAttr 为空，
    /// 只有 controlTarget=[14]，说明它不追加属性数值，而是把“最小双防”抬到“最大双防”。
    /// RoleAttrHelper 对14/15的展开是 14→10,12、15→11,13，所以这里改的就是真实物防/魔防下端。
    /// 面板与普攻(CombatAttackHandler)、技能(SkillDamageHandler)共用同一份 Game.Attributes，
    /// 在同一处改完即“永久固定最大防御”，不需要在三处减伤公式里各加一次特判。
    /// </remarks>
    public static void ApplyFixedMaxDefense(RoleInfo role, GameConfig config, Dictionary<int, double> attributes)
    {
        if (!LocalRules.Value.TryGetProperty("fixedMaxDefensePrivileges", out JsonElement ids) ||
            ids.ValueKind != JsonValueKind.Array)
            return;
        foreach (JsonElement value in ids.EnumerateArray())
        {
            int id = value.GetInt32();
            if (!HasActive(role, id))
                continue;
            JsonElement entry = config.Entry("TeQuanConfig", id);
            // 只有配置明确把14（最小双防）写进controlTarget时才按固定最大防御处理。
            if (!entry.TryGetProperty("controlTarget", out JsonElement targets) ||
                targets.ValueKind != JsonValueKind.Array ||
                !targets.EnumerateArray().Any(target => target.GetInt32() == 14))
                throw new GameplayException("防御固定特权的效果分支与已确认配置不符。");
            foreach (int minimum in new[] { 10, 12 })
            {
                double maximum = attributes.GetValueOrDefault(minimum + 1);
                if (maximum > attributes.GetValueOrDefault(minimum))
                    attributes[minimum] = maximum;
            }
        }
    }

    /// <summary>按TeQuanConfig.specAttr汇总功能开关，391没有特殊属性，不能猜测附加开关。</summary>
    /// <param name="role">已提交或待计算角色。</param><param name="config">固定客户端配置。</param>
    /// <returns>特殊属性编号与实际整数值；这是0/62格式，不能混入普通面板属性。</returns>
    public static Dictionary<int, int> SpecialAttributes(RoleInfo role, GameConfig config)
    {
        Dictionary<int, int> result = [];
        foreach (PrivilegeInfo privilege in role.Game.Privileges.Values.OrderBy(item => item.Id))
        {
            if (!IsActive(privilege))
                continue;
            foreach (var attribute in config.Entry("TeQuanConfig", privilege.Id).GetProperty("specAttr").EnumerateArray())
            {
                int type = attribute.GetProperty("type").GetInt32();
                result[type] = checked(result.GetValueOrDefault(type) + attribute.GetProperty("value").GetInt32());
            }
        }
        // 传奇赞助的64按活动类型62及七日登录73解释，不把编号64当活动ID。
        if (SponsorHelper.IsActive(role, 5))
            foreach (var attribute in config.Entry("FreeSponsorConfig", 5)
                         .GetProperty("specAttrs").EnumerateArray())
            {
                int type = attribute.GetProperty("type").GetInt32();
                result[type] = checked(result.GetValueOrDefault(type) + attribute.GetProperty("value").GetInt32());
            }
        foreach ((int type, int value) in LevelGrowthHelper.SpecialAttributes(role, config))
            result[type] = checked(result.GetValueOrDefault(type) + value);
        foreach ((int type, int value) in DragonSoulHelper.SpecialAttributes(role, config))
            result[type] = checked(result.GetValueOrDefault(type) + value);
        foreach ((int type, int value) in StrongerGrowthHelper.SpecialAttributes(role, config))
            result[type] = checked(result.GetValueOrDefault(type) + value);
        // 238来自实际穿戴的始祖单件；与血脉成长属于两个独立来源。
        foreach ((int type, int value) in DragonAncestralHelper.SpecialAttributes(role, config))
            result[type] = checked(result.GetValueOrDefault(type) + value);
        // 官职和名刀的category2属于功能属性，绝不能落入同编号的普通攻防面板。
        foreach ((int type, int value) in OfficeHelper.SpecialAttributes(role, config))
            result[type] = checked(result.GetValueOrDefault(type) + value);
        foreach ((int type, int value) in BladeHelper.SpecialAttributes(role, config))
            result[type] = checked(result.GetValueOrDefault(type) + value);
        return result;
    }
}
