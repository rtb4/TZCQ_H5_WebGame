using System.Buffers.Binary;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>模块364107与704590的真实二进制转生协议入口。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>登记成长列表、升级和最终转生查询，基础试炼共用真实127入口。</summary>
    private void RegisterRebirthHandlers()
    {
        RegisterEmpty(127, 1, SendGrowthStatesAsync);
        RegisterBinary(127, 2, UpgradeRebirthAsync);
        RegisterBinary(127, 4, UpgradeAllGrowthAsync);
        RegisterBinary(127, 39, UpgradeDevourGrowthAsync);
        RegisterBinary(127, 7, UpgradeAtlasAsync);
        RegisterEmpty(127, 55, session => SendExtraRebirthAsync(session, roles.Get(session)));
    }

    /// <summary>执行图鉴C127/7三int升级（r211 支持 AtlasType 1 图鉴 / 2 本命技能 / 3 魔魂技能）；等级事实与材料消耗一并保存后返回原生五int。</summary>
    /// <param name="session">持账号门的当前会话。</param><param name="body">role/type/id三个小端int。</param>
    /// <returns>存档及客户端图鉴状态通知完成。</returns>
    private async Task UpgradeAtlasAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 12) throw new InvalidDataException("图鉴升级请求长度无效。");
        int roleId = BinaryPrimitives.ReadInt32LittleEndian(body);
        int type = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        int id = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(8));
        if (roleId != 0 || type is not (StrongerAtlasHelper.TypeAtlas or StrongerAtlasHelper.TypeBenMingSkill or StrongerAtlasHelper.TypeMoHunSkill))
            throw new GameplayException("该图鉴类型或角色索引尚未开放。");
        int level = 0;
        await CommitGameplayAsync(session, role =>
        {
            level = type == StrongerAtlasHelper.TypeAtlas
                ? StrongerAtlasHelper.Upgrade(role, config, id)
                : StrongerAtlasHelper.UpgradeSkill(role, config, type, id);
        });
        await SendAsync(session, 127, 7, Integers(1, 0, type, id, level));
        RoleInfo upgraded = roles.Get(session);
        if (type == StrongerAtlasHelper.TypeAtlas)
        {
            string[] suits = StrongerAtlasHelper.SuitTiers(upgraded, config);
            string suitAttr = StrongerAtlasHelper.SuitAttributeSummary(upgraded, config);
            UIMessage.SendLogger($"图鉴升级：角色{upgraded.ActorId} C127/7 图鉴{id} 等级{level} 已达成套装[{string.Join(",", suits)}] 合计[{suitAttr}]（r210 猎魔图鉴/收集套装）");
            // r212：镇魔图鉴 41..70（suitType 5/6/7）由 TuJianConfig[-1].demonCost 激活，记录消耗的妖物类型与剩余持有。
            if (config.Table("TuJianConfig").TryGetProperty(id.ToString(System.Globalization.CultureInfo.InvariantCulture), out JsonElement atlasLevels) &&
                atlasLevels.TryGetProperty("-1", out JsonElement atlasBase) &&
                atlasBase.TryGetProperty("demonCost", out JsonElement demonCost) && demonCost.ValueKind == JsonValueKind.Object)
            {
                int demonIndex = demonCost.GetProperty("index").GetInt32();
                int demonCount = demonCost.GetProperty("count").GetInt32();
                string demonName = atlasBase.TryGetProperty("name", out JsonElement demonNameValue) ? demonNameValue.GetString() ?? "" : "";
                UIMessage.SendLogger(
                    $"图鉴升级：角色{upgraded.ActorId} C127/7 镇魔图鉴{id} {demonName} 等级{level} " +
                    $"消耗妖物{demonIndex}×{demonCount} 剩余{TaoistDemonHelper.Read(upgraded, "owned:" + demonIndex)}（r212 镇魔图鉴 demonCost）");
            }
        }
        else
        {
            // r211：HuanMoSkillData.getConfig 读取 BenMingSkillConfig(id 1..12)/MoHunSkillConfig(id 1) 的 0->1 级；
            // S127/6 由下方按 type 2/3 全量重发，客户端 doUpLevel 更新 level 并触发 postUpLevelType 红点刷新。
            UIMessage.SendLogger($"图鉴升级：角色{upgraded.ActorId} C127/7 {StrongerAtlasHelper.TypeName(type)}{id} 等级{level}（r211 本命/魔魂技能）");
        }
        await SendStrongerAtlasStateAsync(session, upgraded);
    }

    /// <summary>发送图鉴全量状态（r211：type 1 TuJianConfig 保留未激活的-1事实；type 2/3 本命/魔魂技能按 HuanMoSkillData 初始 level=0 下发）。</summary>
    /// <param name="session">接收连接。</param><param name="role">已提交角色。</param>
    /// <returns>各类型 S127/6 依次完成的任务。</returns>
    private async Task SendStrongerAtlasStateAsync(ClientSession session, RoleInfo role)
    {
        foreach (int type in StrongerAtlasHelper.SupportedTypes)
        {
            int[] values = type == StrongerAtlasHelper.TypeAtlas
                ? StrongerAtlasHelper.States(role, config)
                : StrongerAtlasHelper.SkillStates(role, config, type);
            using GameByteWriter writer = new();
            writer.Int(0);
            writer.Int(type);
            writer.Int(values.Length / 2);
            foreach (int value in values) writer.Int(value);
            await SendAsync(session, 127, 6, writer.ToArray());
        }
    }

    /// <summary>执行客户端明确目标层的一键成长，费用、随机结果与全部等级在同一候选内提交。</summary>
    /// <param name="session">持账号门的当前连接。</param><param name="body">type/id/costType/target四int。</param>
    /// <returns>候选保存和统一成长差异完成。</returns>
    private async Task UpgradeAllGrowthAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 16) throw new InvalidDataException("一键成长请求长度无效。");
        int type = BinaryPrimitives.ReadInt32LittleEndian(body), id = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        int cost = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(8)), target = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(12));
        await CommitGameplayAsync(session, role =>
        {
            int current = LevelGrowthHelper.Level(role, type, id);
            if (target <= current || target - (long)current > 1000 || !LevelGrowthHelper.Types.Contains(type) ||
                !LevelGrowthHelper.Branches(config, type).GetProperty(id.ToString(System.Globalization.CultureInfo.InvariantCulture))
                    .TryGetProperty(target.ToString(System.Globalization.CultureInfo.InvariantCulture), out _))
                throw new GameplayException("一键成长目标等级无效。");
            // 一键最多尝试目标差次；随机失败不无限重试，也不能越过下一层条件。
            for (int attempt = 0; attempt < target - current; attempt++)
                if (!LevelGrowthHelper.Upgrade(role, config, type, id, cost)) break;
        });
    }

    /// <summary>解析真实127/39六int及double UID列表，吞噬仅使用来源主包或乾坤袋的明确实例。</summary>
    /// <param name="session">持账号门的当前连接。</param><param name="body">固定客户端原生选材布局。</param>
    /// <returns>费用、实例移除及成长统一保存任务。</returns>
    private async Task UpgradeDevourGrowthAsync(ClientSession session, byte[] body)
    {
        if (body.Length < 24) throw new InvalidDataException("吞噬成长请求长度无效。");
        int type = BinaryPrimitives.ReadInt32LittleEndian(body), id = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        int cost = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(8));
        int bag = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(16)), count = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(20));
        if (bag is not (1 or 8) || count < 0 || count > 1000 || body.Length != 24L + count * 12L)
            throw new InvalidDataException("吞噬容器或选材数量无效。");
        List<(long Uid, int Count)> selected = [];
        HashSet<long> seen = [];
        for (int index = 0; index < count; index++)
        {
            double raw = BinaryPrimitives.ReadDoubleLittleEndian(body.AsSpan(24 + index * 12));
            int quantity = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(32 + index * 12));
            if (!double.IsFinite(raw) || raw <= 0 || raw > BagHelper.MaximumExactInteger || raw != Math.Truncate(raw) ||
                quantity <= 0 || !seen.Add((long)raw))
                throw new InvalidDataException("吞噬实例句柄或数量无效。");
            selected.Add(((long)raw, quantity));
        }
        await CommitGameplayAsync(session, role =>
        {
            // 明确选材必须逐UID对应请求容器，不能以另一容器里的同名材料冒充。
            if (selected.Any(value => !role.Game.Items.Any(item => item.Uid == value.Uid &&
                    item.BagType == bag && item.EquipSlot < 0)))
                throw new GameplayException("吞噬选材不属于来源容器。");
            LevelGrowthHelper.Upgrade(role, config, type, id, cost, selected);
        });
    }

    /// <summary>验证四int升级请求，周天首星登录初始化幂等处理，其余成长仅在明确成功后返回result=1。</summary>
    /// <param name="session">持账号门的当前会话。</param><param name="body">四个小端int。</param>
    /// <returns>保存和成功通知完成的任务。</returns>
    private async Task UpgradeRebirthAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 16)
            throw new InvalidDataException("转生成长请求长度无效。");
        int roleIndex = BinaryPrimitives.ReadInt32LittleEndian(body);
        int type = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        int id = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(8));
        int costType = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(12));
        if (roleIndex != 0)
            throw new GameplayException("该成长分支或消耗方式尚未开放。");
        // 提交后的统一差异入口发送一次127/2；提前127/1会覆盖客户端旧层数并吞掉升级事件。
        if (type == 2)
        {
            if (id != 1 || costType != 1)
                throw new GameplayException("普通转生没有该分支或消耗方式。");
            await CommitGameplayAsync(session, role => RebirthHelper.Upgrade(role, config));
        }
        else if (type is >= 223 and <= 225)
            await CommitGameplayAsync(session, role => ChangeJobHelper.UpgradeTrial(role, config, type, id, costType));
        else if (type == 230 && id == 1 && costType == 1)
            await InitializeAstrolabeAsync(session);
        else if (LevelGrowthHelper.Types.Contains(type))
        {
            // 祖灵图腾 240/1 由客户端 PrimordialTotemSys.initLogin 在每次 LevelTypeAttrSystem.postInit 时自动请求；
            // 服务端登录按 type 分批下发 S127/1，后续分批到达时可能在本轮升级回包前再次发送同一请求。
            // 与周天首星 230 一样，已解封时幂等返回成功帧，避免客户端弹出“该成长已达当前配置上限。”
            if (type == PrimordialTotemHelper.ActivateType && id == PrimordialTotemHelper.FirstTotemId && costType == 1)
            {
                RoleInfo currentRole = roles.Get(session);
                int currentLevel = LevelGrowthHelper.Level(currentRole, type, id);
                if (currentLevel > 0)
                {
                    var currentRates = LevelGrowthHelper.Rates(currentRole, config,
                        LevelGrowthHelper.Current(currentRole, config, type, id));
                    await SendAsync(session, 127, 2, Integers(1, 0, type, id, currentLevel,
                        currentRates.First, 0, currentRates.Second));
                    return;
                }
            }
            bool success = false;
            RoleInfo after = await CommitGameplayAsync(session, role =>
                success = LevelGrowthHelper.Upgrade(role, config, type, id, costType));
            if (!success)
            {
                // 随机失败不改变等级，不能依赖等级差异通知；扣费保存完成后才返回失败结果。
                var rates = LevelGrowthHelper.Rates(after, config,
                    LevelGrowthHelper.Current(after, config, type, id));
                await SendAsync(session, 127, 2, Integers(0, 0, type, id,
                    LevelGrowthHelper.Level(after, type, id), rates.First, 0, rates.Second));
            }
        }
        else
            throw new GameplayException("该成长分支尚未开放。");
    }

    /// <summary>处理ZhouTianXingCC每次登录必发的免费首星初始化，重复请求仅恢复已保存等级。</summary>
    /// <param name="session">已持账号门且请求已限定为主角230/1/cost1的会话。</param>
    /// <returns>首星事实保存及原生等级结果发送完成的任务；不推进其他星宿或赠送属性。</returns>
    private async Task InitializeAstrolabeAsync(ClientSession session)
    {
        var levels = config.Table("LevelTemplate230").GetProperty("230").GetProperty("1");
        var initial = levels.GetProperty("0");
        var unlocked = levels.GetProperty("1");
        // 登录自动调用仅承接固定配置中的无条件、无消耗、无经济奖励首星，不能变成付费分支的旁路。
        if (initial.GetProperty("cost1").GetArrayLength() != 0 ||
            new[] { initial, unlocked }.Any(entry => new[]
                { "attrs", "skills", "rewards", "cond", "levelTypeLimit", "specialCost" }
                .Any(name => entry.TryGetProperty(name, out _))))
            throw new InvalidDataException("周天首星初始化与固定免费配置不一致。");
        RoleInfo role = roles.Get(session);
        int level = LevelGrowthHelper.Level(role, 230, 1);
        if (level is not (0 or 1))
            throw new InvalidDataException("周天首星等级超出固定配置。");
        if (level == 0)
        {
            role = await CommitGameplayAsync(session, candidate =>
            {
                // 使用已有成长键随角色行提交，不把每次登录当成一次真实成长任务事件。
                candidate.Game.Counters["level-system:230:1"] = 1;
            });
            // 首次提交已有统一成长差异响应；避免重复触发同一次客户端解锁动画。
            return;
        }
        await SendAsync(session, 127, 2, Integers(1, 0, 230, 1,
            LevelGrowthHelper.Level(role, 230, 1), 10000, 0, 0));
    }

    /// <summary>主动查询时返回普通转生和本职业试炼，保持两个type独立。</summary>
    /// <param name="session">当前角色会话。</param><returns>两个完整成长列表。</returns>
    private async Task SendGrowthStatesAsync(ClientSession session)
    {
        RoleInfo role = roles.Get(session);
        await SendRebirthStateAsync(session, role);
        await SendChangeJobStateAsync(session, role);
        await SendLevelGrowthStatesAsync(session, role);
    }

    /// <summary>发送已接通永久成长及周天全部分支，等级从角色JSON的共享成长键读取。</summary>
    /// <param name="session">当前会话。</param><param name="role">已提交角色。</param>
    /// <returns>LevelTemplate成长列表发送完成。</returns>
    private async Task SendLevelGrowthStatesAsync(ClientSession session, RoleInfo role)
    {
        foreach ((int type, int[] values) in LevelGrowthHelper.States(role, config))
        {
            using GameByteWriter writer = new();
            writer.Int(0);
            writer.Int(type);
            writer.Int(values.Length / 5);
            foreach (int value in values)
                writer.Int(value);
            await SendAsync(session, 127, 1, writer.ToArray());
        }
    }

    /// <summary>发送普通转生完整列表；初始层的第二成功率保留实录零值。</summary>
    /// <param name="session">当前会话。</param><param name="role">已提交角色。</param>
    /// <returns>列表发送完成的任务。</returns>
    private Task SendRebirthStateAsync(ClientSession session, RoleInfo role) =>
        SendAsync(session, 127, 1, Integers(0, 2, 1, 1, role.Game.RebirthLevel,
            10000, 0, role.Game.RebirthLevel == 0 ? 0 : 10000));

    /// <summary>最终转生只发送额外量，客户端用总转生减去它取得普通层。</summary>
    /// <param name="session">当前会话。</param><param name="role">已提交角色。</param>
    /// <returns>额外转生发送完成的任务。</returns>
    private Task SendExtraRebirthAsync(ClientSession session, RoleInfo role) =>
        SendAsync(session, 127, 55, Integers(role.Game.ExtraRebirthLevel));

    /// <summary>同步已保存的普通及额外转生变化，实体表现由统一属性通知同步。</summary>
    /// <param name="session">当前会话。</param><param name="before">提交前状态。</param>
    /// <param name="after">保存成功状态。</param><returns>转生通知完成的任务。</returns>
    private async Task SendRebirthChangesAsync(ClientSession session, RoleInfo before, RoleInfo after)
    {
        if (before.Game.RebirthLevel != after.Game.RebirthLevel)
            await SendAsync(session, 127, 2, Integers(1, 0, 2, 1,
                after.Game.RebirthLevel, 10000, 0, 10000));
        if (before.Game.ExtraRebirthLevel != after.Game.ExtraRebirthLevel)
            await SendExtraRebirthAsync(session, after);
        bool growthChanged = !before.Game.Counters
            .Where(pair => pair.Key.StartsWith("level-system:", StringComparison.Ordinal)).OrderBy(pair => pair.Key)
            .SequenceEqual(after.Game.Counters.Where(pair =>
                pair.Key.StartsWith("level-system:", StringComparison.Ordinal)).OrderBy(pair => pair.Key));
        bool specialChanged = !PrivilegeHelper.SpecialAttributes(before, config).OrderBy(pair => pair.Key)
            .SequenceEqual(PrivilegeHelper.SpecialAttributes(after, config).OrderBy(pair => pair.Key));
        if (!growthChanged && !specialChanged)
            return;
        Dictionary<int, int[]> previous = LevelGrowthHelper.States(before, config);
        Dictionary<int, int[]> currentStates = LevelGrowthHelper.States(after, config);
        bool ratesChanged = false;
        foreach (int type in LevelGrowthHelper.Types)
        {
            int[] oldValues = previous[type], newValues = currentStates[type];
            for (int index = 0; index < newValues.Length; index += 5)
            {
                if (oldValues[index + 1] != newValues[index + 1])
                    await SendAsync(session, 127, 2, Integers(1, 0, type, newValues[index],
                        newValues[index + 1], newValues[index + 2], 0, newValues[index + 4]));
                else if (oldValues[index + 2] != newValues[index + 2] ||
                    oldValues[index + 4] != newValues[index + 4])
                    ratesChanged = true;
            }
        }
        // 先发升级差异，特殊属性改变成功率时再发完整率；不能用列表预先覆盖客户端旧等级。
        if (ratesChanged)
            await SendLevelGrowthStatesAsync(session, after);
    }
}
