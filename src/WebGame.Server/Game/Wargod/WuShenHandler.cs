using System.Buffers.Binary;
using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 武神降临（客户端 WuShenSys，系统号 26 = PackageID.WuShen）的祖符、权柄与神威疾攻三条成长线。
/// 客户端系列接口都是裸小端 int（sendInts），不是 Protobuf：
/// 26/1 信息、26/6 武神权柄升级{dominionId}、26/9 祖符升级{talismanId}、26/13 武技升级{cfgId}。
/// 服务端此前完全没有 26 号处理器，实机表现为“祖符点炼化无反应、神威疾攻/武神权柄无法激活”。
/// 三张配置表均为 [id][等级] 两层结构：SummonTalismanConfig / SummonDominionConfig / SummonSkillConfig。
/// </summary>
public sealed partial class NetworkEngine
{
    /// <summary>武神系统号（PackageID.WuShen）。</summary>
    private const int WuShenSystemId = 26;

    /// <summary>武道等级（武神总等级）的计数器键，对应 SummonMartialConfig 的层级。</summary>
    private const string WuShenMartialCounter = "wushen:martial";

    /// <summary>绑定武神信息、权柄、祖符、武技升级与武道等级升级请求。</summary>
    private void RegisterWuShenHandlers()
    {
        RegisterBinary(WuShenSystemId, 1, SendWuShenInfoAsync);
        // 26/2 = 上阵武神（sendDeploy(pos,id)，正文两个 int），回包 postDeploy 读 [pos,id]。
        RegisterBinary(WuShenSystemId, 2, DeployWuShenAsync);
        // 26/5 = 出战/召回（sendCallOrRecall(pos)），回包 postSummonBack 读 [pos,maxCD,leftTime,isCall]。
        RegisterBinary(WuShenSystemId, 5, CallWuShenAsync);
        // 26/10 = 解锁战位（sendLockPos(pos)），回包 postUnlockPos 读单个 pos；随后补发 26/1 更新解锁态。
        RegisterBinary(WuShenSystemId, 10, UnlockWuShenPosAsync);
        // 26/3 = 武神升星（客户端 sendUp(id)，正文单个 int）。原服第1星就是「集齐10枚碎片召唤」，
        // 服务端此前没有该协议，武神面板点升星与碎片双击「使用」都走不通。
        RegisterBinary(WuShenSystemId, 3, UpWuShenStarAsync);
        RegisterBinary(WuShenSystemId, 6, UpWuShenDominionAsync);
        // 26/7 = 权柄台位上阵/替换/撤下（sendDominionPlayed(权柄,位,武神)，0 为撤下），
        // 回包 postDominionPlayed 读 [权柄,位,武神]；此前完全没注册，面板点「+」没有任何反应。
        RegisterBinary(WuShenSystemId, 7, PlayWuShenDominionAsync);
        RegisterBinary(WuShenSystemId, 8, UpWuShenMartialAsync);
        RegisterBinary(WuShenSystemId, 9, UpWuShenTalismanAsync);
        RegisterBinary(WuShenSystemId, 13, UpWuShenSkillAsync);
        // 26/16 = 祖符首次解锁（客户端 sendUnlockTalisman，正文单个 int 祖符编号）：
        // 语义与炼化一级一致（扣 SummonTalismanConfig[祖符][1].costs、回 26/9 的 [编号,1]）。
        RegisterBinary(WuShenSystemId, 16, UpWuShenTalismanAsync);
        // 26/15 = 客户端上报引导已看过（sendGuideState），服务端无需回落，登记成空操作避免刷“尚未实现”。
        RegisterBinary(WuShenSystemId, 15, (session, body) => Task.CompletedTask);
        // 26/20 = 专属打造/一键打造（客户端 sendSummonMerge，Protobuf）。
        RegisterBinary(WuShenSystemId, 20, MergeWuShenEquipAsync);
    }

    /// <summary>专属打造：按 SummonEquipMergeConfig 扣成本与垫材、消耗源装备并产出新装备。</summary>
    /// <param name="session">当前会话。</param>
    /// <param name="body">Protobuf：1 配方号、2 垫材物品号（重复）、3 源装备是否穿戴、4 是否一键。</param>
    /// <returns>26/20 回执发送完成的任务。</returns>
    private async Task MergeWuShenEquipAsync(ClientSession session, byte[] body)
    {
        int index = ProtoBody.ReadInt32(body, 1);
        bool inUse = ProtoBody.ReadInt32(body, 3) != 0;
        int isBatch = ProtoBody.ReadInt32(body, 4);
        int[] optionIds = ProtoBody.ReadRepeatedInt32(body, 2);
        RoleInfo before = roles.Get(session);
        WuShenMergeHelper.MergeOutcome outcome = default;
        RoleInfo after = roles.Update(session, candidate =>
            outcome = WuShenMergeHelper.Merge(candidate, config, index, optionIds, inUse));
        await SendItemChangesAsync(session, before, after);
        // 打造可能顶替穿戴中的槽位，必须补发 127/11，否则客户端仍显示旧装备。
        if (outcome.EquipChanged)
            await SendEquipmentAsync(session, after);
        List<byte> buffer = [];
        ProtoBody.WriteInt32(buffer, 1, index);
        // 一键打造按 isBatch 计数收尾，非一键不写该字段。
        if (isBatch != 0)
            ProtoBody.WriteInt32(buffer, 2, isBatch);
        await SendAsync(session, WuShenSystemId, 20, [.. buffer]);
    }

    /// <summary>武神升星：扣 SummonStarUpConfig[下一星] 的碎片与灵符，回 26/3 的 [编号,星级]。</summary>
    /// <param name="session">当前会话。</param>
    /// <param name="body">裸小端 int：武神编号。</param>
    /// <returns>26/3 回执发送完成的任务。</returns>
    private async Task UpWuShenStarAsync(ClientSession session, byte[] body)
    {
        int id = WuShenHelper.ReadInt(body);
        int level = 0;
        await CommitGameplayAsync(session, candidate =>
            level = WuShenStarUpHelper.Up(candidate, config, id, 1));
        await SendAsync(session, WuShenSystemId, 3, WuShenHelper.Ints([id, level]));
    }

    /// <summary>上阵武神：正文 [战位, 武神编号]，编号 0 表示清空；回包原样回读这两个整数。</summary>
    /// <param name="session">当前会话。</param><param name="body">裸小端 int：战位、武神编号。</param>
    /// <returns>26/2 回执发送完成的任务。</returns>
    private async Task DeployWuShenAsync(ClientSession session, byte[] body)
    {
        int pos = BinaryPrimitives.ReadInt32LittleEndian(body);
        int id = body.Length >= 8 ? BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4)) : 0;
        RoleInfo current = roles.Get(session);
        UIMessage.SendLogger($"武神上阵 26/2：战位{pos} 武神{id}" +
            $"（该武神星级{WuShenStarUpHelper.Level(current, id)} 战位已上阵{WuShenDeployHelper.Deployed(current, pos)}）。");
        try
        {
            await CommitGameplayAsync(session, candidate => WuShenDeployHelper.Deploy(candidate, config, pos, id));
        }
        catch (GameplayException error)
        {
            UIMessage.SendLogger($"武神上阵失败 26/2：战位{pos} 武神{id} {error.Message}");
            throw;
        }
        // 上阵/换人后场景实体要跟着变：原来出战的旧武神撤下，新武神若该位处于出战状态则立即生成。
        // 回包必须先发：实体同步要取场景门，慢的时候会把面板操作卡成「没反应」。
        await SendAsync(session, WuShenSystemId, 2, WuShenHelper.Ints([pos, id]));
        UIMessage.SendLogger($"武神上阵回包完成 26/2：战位{pos} 现在上阵{WuShenDeployHelper.Deployed(roles.Peek(session), pos)}。");
        QueueWuShenSummonSync(session);
    }

    /// <summary>出战/召回切换：正文只有战位；回包 [战位, 冷却, 剩余时长, 出战状态]。</summary>
    /// <param name="session">当前会话。</param><param name="body">裸小端 int：战位。</param>
    /// <returns>26/5 回执发送完成的任务。</returns>
    private async Task CallWuShenAsync(ClientSession session, byte[] body)
    {
        int pos = WuShenHelper.ReadInt(body);
        int call = 0;
        await CommitGameplayAsync(session, candidate => call = WuShenDeployHelper.ToggleCall(candidate, config, pos));
        // 出战/召回同样先回包：生成实体（模板 91001~91017）比回包慢得多，卡住会让按钮像没生效。
        await SendAsync(session, WuShenSystemId, 5, WuShenHelper.Ints([pos, 0, 0, call]));
        QueueWuShenSummonSync(session);
    }

    /// <summary>付费解锁战位：正文只有战位；回 26/10 的 pos，再补发 26/1 让客户端拿到 isUnlocked。</summary>
    /// <param name="session">当前会话。</param><param name="body">裸小端 int：战位。</param>
    /// <returns>26/10 与紧随其后的 26/1 发送完成的任务。</returns>
    private async Task UnlockWuShenPosAsync(ClientSession session, byte[] body)
    {
        int pos = WuShenHelper.ReadInt(body);
        await CommitGameplayAsync(session, candidate => WuShenDeployHelper.Unlock(candidate, config, pos));
        await SendAsync(session, WuShenSystemId, 10, WuShenHelper.Ints([pos]));
        await SendWuShenInfoAsync(session, body);
    }

    /// <summary>
    /// 下发武神全部成长等级。客户端 postInfo 的读取顺序（裸小端）：
    /// 战位条数 → 每项 [pos,id,maxCD,leftTime,isCall] + double 战力 + double 气格；
    /// 已召唤武神条数 → 每项 id + [星级,专属部件条数] + 部件对；
    /// 武道等级；祖符条数+对；权柄条数+对+已出战记录；武技条数+对。
    /// </summary>
    /// <param name="session">当前会话。</param><param name="body">客户端正文，未使用。</param>
    /// <returns>26/1 发送完成的任务。</returns>
    private async Task SendWuShenInfoAsync(ClientSession session, byte[] body)
    {
        _ = body;
        RoleInfo role = roles.Get(session);
        byte[] packet;
        using (GameByteWriter writer = new())
        {
            // 出战位：只发已解锁的战位，客户端收到即置 isUnlocked=true；
            // 一条都不发会让 isUnLockDeploy() 恒假，面板直接弹「尚未解锁武神出战功能」。
            List<int> unlocked = WuShenDeployHelper.Positions(config)
                .Where(pos => WuShenDeployHelper.PosUnlocked(role, config, pos)).ToList();
            writer.Int(unlocked.Count);
            foreach (int pos in unlocked)
            {
                writer.Int(pos);
                writer.Int(WuShenDeployHelper.Deployed(role, pos));
                writer.Int(0); // maxCD
                writer.Int(0); // leftTime：0 表示不在冷却/等待中
                writer.Int(WuShenDeployHelper.Called(role, pos));
                writer.Double(0); // maxPower：武神战力由客户端按星级与继承比例计算
                writer.Double(0); // maxQiGe
            }
            List<(int Id, int Lv)> stars = WuShenStarUpHelper.Owned(role, config);
            writer.Int(stars.Count);
            foreach ((int id, int lv) in stars)
            {
                writer.Int(id);
                writer.Int(lv); // WuShenData.parse：星级
                writer.Int(0); // 专属部件条数
            }
            writer.Int(Math.Max(0, role.Game.Counters.GetValueOrDefault(WuShenMartialCounter)));
            List<(int Id, int Lv)> talismans = WuShenHelper.Levels(role, "wushen:talisman", config, "SummonTalismanConfig");
            writer.Int(talismans.Count);
            foreach ((int id, int level) in talismans)
            {
                writer.Int(id); writer.Int(level);
            }
            List<(int Id, int Lv)> dominions = WuShenHelper.Levels(role, "wushen:dominion", config, "SummonDominionConfig");
            writer.Int(dominions.Count);
            foreach ((int id, int level) in dominions)
            {
                writer.Int(id); writer.Int(level);
                // 该权柄的已上阵台位：客户端 postInfo 每条读 (台位, 武神) 两个 int，
                // 恒发 0 条会让「裁决权柄」重开后所有台位又变回「+」。
                List<(int Pos, int Id)> played = WuShenDominionHelper.Records(role, config, id);
                writer.Int(played.Count);
                foreach ((int pos, int wuShenId) in played)
                {
                    writer.Int(pos); writer.Int(wuShenId);
                }
            }
            List<(int Id, int Lv)> skills = WuShenHelper.Levels(role, "wushen:skill", config, "SummonSkillConfig");
            writer.Int(skills.Count);
            foreach ((int id, int level) in skills)
            {
                writer.Int(id); writer.Int(level);
            }
            packet = writer.ToArray();
        }
        await SendAsync(session, WuShenSystemId, 1, packet);
        // 面板刷新时顺带把场景实体对齐一次：服务端重启或换图后，出战中的武神不会凭空消失。
        // 放到后台，避免实体同步把面板首包拖成几十秒。
        QueueWuShenSummonSync(session);
    }

    /// <summary>
    /// 权柄台位上阵/替换/撤下：正文 [权柄, 台位, 武神编号]，编号 0 表示撤下；
    /// 回包原样回读这三个整数，客户端 postDominionPlayed 收到后自身就是唯一事实来源。
    /// </summary>
    /// <param name="session">当前会话。</param><param name="body">裸小端 int：权柄、台位、武神编号。</param>
    /// <returns>26/7 回执发送完成的任务。</returns>
    private async Task PlayWuShenDominionAsync(ClientSession session, byte[] body)
    {
        int dominionId = body.Length >= 4 ? BinaryPrimitives.ReadInt32LittleEndian(body) : 0;
        int pos = body.Length >= 8 ? BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4)) : 0;
        int id = body.Length >= 12 ? BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(8)) : 0;
        UIMessage.SendLogger($"武神权柄上阵 26/7：权柄{dominionId} 台位{pos} 武神{id}。");
        try
        {
            await CommitGameplayAsync(session, candidate =>
                WuShenDominionHelper.Play(candidate, config, dominionId, pos, id));
        }
        catch (GameplayException error)
        {
            UIMessage.SendLogger($"武神权柄上阵失败 26/7：权柄{dominionId} 台位{pos} 武神{id} {error.Message}");
            throw;
        }
        await SendAsync(session, WuShenSystemId, 7, WuShenHelper.Ints([dominionId, pos, id]));
    }

    /// <summary>升级一条武神权柄：按 SummonDominionConfig[权柄][下一级].costs 扣费。</summary>
    /// <param name="session">当前会话。</param><param name="body">裸小端 int：权柄编号。</param>
    /// <returns>26/6 回执发送完成的任务。</returns>
    private async Task UpWuShenDominionAsync(ClientSession session, byte[] body)
    {
        int id = WuShenHelper.ReadInt(body);
        int level = await UpWuShenAsync(session, "wushen:dominion", "SummonDominionConfig", id);
        await SendAsync(session, WuShenSystemId, 6, WuShenHelper.Ints([id, level]));
    }

    /// <summary>升级一条祖符（祖符炼化）：按 SummonTalismanConfig[祖符][下一级].costs 扣费。</summary>
    /// <param name="session">当前会话。</param><param name="body">裸小端 int：祖符编号。</param>
    /// <returns>26/9 回执发送完成的任务。</returns>
    private async Task UpWuShenTalismanAsync(ClientSession session, byte[] body)
    {
        int id = WuShenHelper.ReadInt(body);
        int level = await UpWuShenAsync(session, "wushen:talisman", "SummonTalismanConfig", id);
        await SendAsync(session, WuShenSystemId, 9, WuShenHelper.Ints([id, level]));
    }

    /// <summary>升级/激活一条武技（神威疾攻）：按 SummonSkillConfig[武技][下一级].costs 扣费。</summary>
    /// <param name="session">当前会话。</param><param name="body">裸小端 int：武技编号。</param>
    /// <returns>26/13 回执发送完成的任务。</returns>
    private async Task UpWuShenSkillAsync(ClientSession session, byte[] body)
    {
        int id = WuShenHelper.ReadInt(body);
        int level = await UpWuShenAsync(session, "wushen:skill", "SummonSkillConfig", id);
        await SendAsync(session, WuShenSystemId, 13, WuShenHelper.Ints([1, id, level]));
    }

    /// <summary>
    /// 升一级武道等级（武道之巅面板的“武道等级”，客户端 sendUpMartial = sendBaseProto(8)，正文为空）。
    /// 回包是单个 int，即升级后的 martialLv；成本与属性都取 SummonMartialConfig[等级]。
    /// </summary>
    /// <param name="session">当前会话。</param><param name="body">空正文，未使用。</param>
    /// <returns>26/8 回执发送完成的任务。</returns>
    private async Task UpWuShenMartialAsync(ClientSession session, byte[] body)
    {
        JsonElement root = config.Table("SummonMartialConfig");
        int current = Math.Max(0, roles.Peek(session).Game.Counters.GetValueOrDefault(WuShenMartialCounter));
        int level = current + 1;
        if (!root.TryGetProperty(level.ToString(CultureInfo.InvariantCulture), out JsonElement next) ||
            next.ValueKind != JsonValueKind.Object)
            throw new GameplayException("武道等级已达到满级。");
        RewardInfo[] costs = next.TryGetProperty("costs", out JsonElement cost) &&
            cost.ValueKind == JsonValueKind.Array ? RewardHelper.Read(cost) : [];
        await CommitGameplayAsync(session, candidate =>
        {
            RewardHelper.Consume(candidate, config, costs);
            candidate.Game.Counters[WuShenMartialCounter] = level;
        });
        await SendAsync(session, WuShenSystemId, 8, WuShenHelper.Ints([level]));
    }

    /// <summary>按两层配置表升级一级：整体校验消耗、同一次保存写入新等级。</summary>
    /// <param name="session">当前会话。</param>
    /// <param name="prefix">计数器前缀。</param><param name="table">配置表名。</param><param name="id">成长线编号。</param>
    /// <returns>升级后的等级。</returns>
    private async Task<int> UpWuShenAsync(ClientSession session, string prefix, string table, int id)
    {
        JsonElement root = config.Table(table);
        if (id <= 0 || !root.TryGetProperty(id.ToString(CultureInfo.InvariantCulture), out JsonElement levels) ||
            levels.ValueKind != JsonValueKind.Object)
            throw new GameplayException("该武神成长项配置不存在。");
        int maximum = levels.EnumerateObject().Count();
        string key = $"{prefix}:{id}";
        int current = roles.Peek(session).Game.Counters.GetValueOrDefault(key);
        if (current >= maximum)
            throw new GameplayException("该项已达到满级。");
        if (!levels.TryGetProperty((current + 1).ToString(CultureInfo.InvariantCulture), out JsonElement next) ||
            next.ValueKind != JsonValueKind.Object)
            throw new GameplayException("该项的下一级配置缺失。");
        RewardInfo[] costs = next.TryGetProperty("costs", out JsonElement cost) &&
            cost.ValueKind == JsonValueKind.Array ? RewardHelper.Read(cost) : [];
        int level = current + 1;
        await CommitGameplayAsync(session, candidate =>
        {
            RewardHelper.Consume(candidate, config, costs);
            candidate.Game.Counters[key] = level;
        });
        return level;
    }
}

/// <summary>武神三条成长线的等级读取与裸 int 正文编码。</summary>
internal static class WuShenHelper
{
    /// <summary>读取裸小端 int；正文不足时按零处理。</summary>
    /// <param name="body">客户端正文。</param><returns>第一个整数。</returns>
    internal static int ReadInt(byte[] body) =>
        body.Length >= 4 ? BinaryPrimitives.ReadInt32LittleEndian(body) : 0;

    /// <summary>把整数序列编成裸小端正文，与客户端 sendInts 同构。</summary>
    /// <param name="values">整数序列。</param><returns>正文。</returns>
    internal static byte[] Ints(int[] values)
    {
        byte[] body = new byte[values.Length * 4];
        for (int index = 0; index < values.Length; index++)
            BinaryPrimitives.TryWriteInt32LittleEndian(body.AsSpan(index * 4), values[index]);
        return body;
    }

    /// <summary>取已保存的等级表；只返回配置中真实存在的编号，避免把脏键回给面板。</summary>
    /// <param name="role">当前角色。</param><param name="prefix">计数器前缀。</param>
    /// <param name="config">固定客户端配置。</param><param name="table">配置表名。</param>
    /// <returns>编号与等级对。</returns>
    internal static List<(int Id, int Lv)> Levels(RoleInfo role, string prefix, GameConfig config, string table)
    {
        JsonElement root = config.Table(table);
        List<(int, int)> result = [];
        foreach ((string key, int level) in role.Game.Counters
                     .Where(pair => pair.Key.StartsWith(prefix + ":", StringComparison.Ordinal) && pair.Value > 0)
                     .Select(pair => (pair.Key[(prefix.Length + 1)..], pair.Value))
                     .OrderBy(pair => pair.Item1, StringComparer.Ordinal))
            if (int.TryParse(key, NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) &&
                root.TryGetProperty(id.ToString(CultureInfo.InvariantCulture), out _))
                result.Add((id, level));
        return result;
    }
}
