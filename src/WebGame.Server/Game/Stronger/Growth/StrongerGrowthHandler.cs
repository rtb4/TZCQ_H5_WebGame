using System.Buffers.Binary;
using System.Globalization;
using System.Text.Json;
using WebGame.Server.StrongerGrowthProtocol;

namespace WebGame.Server;

/// <summary>超值称号、盘古淬灵与本源独立原生入口，统一快照保存后才发送结果。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>显式注册固定主包GreatTitleCC、EquipSpiritCC及OriginPowerCC的准确请求。</summary>
    private void RegisterStrongerGrowthHandlers()
    {
        RegisterBinary(80, 157, UpgradeStrongerTitleAsync);
        RegisterEmpty(127, 57, RefineEquipSpiritAsync);
        RegisterProtobuf(139, 1, OriginPowerQuery.Parser, QueryOriginPowerAsync, rejectUnknownFields: true);
        RegisterProtobuf(139, 2, OriginPowerUpgrade.Parser, UpgradeOriginPowerAsync, rejectUnknownFields: true);
        RegisterProtobuf(139, 3, OriginPowerDaoUpgrade.Parser, UpgradeOriginPowerDaoAsync, rejectUnknownFields: true);
        RegisterProtobuf(139, 4, OriginPowerSuitUpgrade.Parser, UpgradeOriginPowerSuitAsync, rejectUnknownFields: true);
    }

    /// <summary>按准确称号编号执行一层激活或升级。</summary>
    /// <param name="session">当前账号会话。</param><param name="body">单个小端index。</param><returns>保存和原生状态通知。</returns>
    private async Task UpgradeStrongerTitleAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4) throw new InvalidDataException("称号请求长度无效。");
        int index = BinaryPrimitives.ReadInt32LittleEndian(body);
        await CommitGameplayAsync(session, role => StrongerGrowthHelper.UpgradeTitle(role, config, index));
    }

    /// <summary>执行空正文淬灵请求，随机失败消耗与尝试次数仍同次保存。</summary>
    /// <param name="session">当前账号会话。</param><returns>淬灵全量和双int结果通知。</returns>
    private async Task RefineEquipSpiritAsync(ClientSession session)
    {
        (int Success, int Type) result = default;
        await CommitGameplayAsync(session, role => result = StrongerGrowthHelper.RefineSpirit(role, config));
        await SendAsync(session, 127, 57, Integers(result.Success, result.Type));
    }

    /// <summary>发送本源真实初始化，不向未初始化角色发送固定抓包数值。</summary>
    /// <param name="session">当前会话。</param><param name="request">空原生PB。</param><returns>四系和三类共鸣全量。</returns>
    private Task QueryOriginPowerAsync(ClientSession session, OriginPowerQuery request) => SendOriginPowerAsync(session, roles.Get(session));

    /// <summary>扣除本源点亮费用、抽取经验结果并发布准确受影响子分支。</summary>
    /// <param name="session">当前会话。</param><param name="request">准确pType。</param><returns>保存和原生139/2。</returns>
    private async Task UpgradeOriginPowerAsync(ClientSession session, OriginPowerUpgrade request)
    {
        (int Bead, int[] Ids) result = default;
        RoleInfo after = await CommitGameplayAsync(session, role => result = OriginPowerHelper.Upgrade(role, config, request.PType));
        await SendAsync(session, 139, 2, PacketHelper.Write(output =>
        {
            PacketHelper.Int(output, 1, request.PType);
            PacketHelper.Int(output, 2, result.Bead);
            foreach (int id in result.Ids) PacketHelper.Nested(output, 3, OriginBranch(after, request.PType, id));
        }));
    }

    /// <summary>升级本源大道并发送真实下一层。</summary>
    /// <param name="session">当前会话。</param><param name="request">准确pType。</param><returns>保存与139/3。</returns>
    private async Task UpgradeOriginPowerDaoAsync(ClientSession session, OriginPowerDaoUpgrade request)
    {
        RoleInfo after = await CommitGameplayAsync(session, role => OriginPowerHelper.UpgradeDao(role, config, request.PType));
        await SendAsync(session, 139, 3, PacketHelper.Write(output =>
        {
            PacketHelper.Int(output, 1, request.PType);
            PacketHelper.Int(output, 2, OriginPowerHelper.DaoLevel(after, request.PType));
        }));
    }

    /// <summary>验证四系共同等级后激活下一档本源共鸣。</summary>
    /// <param name="session">当前会话。</param><param name="request">准确共鸣id。</param><returns>保存与139/4。</returns>
    private async Task UpgradeOriginPowerSuitAsync(ClientSession session, OriginPowerSuitUpgrade request)
    {
        RoleInfo after = await CommitGameplayAsync(session, role => OriginPowerHelper.UpgradeSuit(role, config, request.Id));
        await SendAsync(session, 139, 4, PacketHelper.Write(output =>
            PacketHelper.Nested(output, 1, OriginSuit(after, request.Id))));
    }

    /// <summary>登录恢复称号、盘古及本源；客户端查询仍复用同一事实编码。</summary>
    /// <param name="session">新登录连接。</param><param name="role">真实已加载角色。</param><returns>全部独立成长状态。</returns>
    private async Task SendStrongerGrowthStateAsync(ClientSession session, RoleInfo role)
    {
        await SendStrongerTitlesAsync(session, role);
        await SendEquipSpiritStateAsync(session, role);
        await SendOriginPowerAsync(session, role);
    }

    /// <summary>仅在成长面板的持久等级、进度或分支事实变化后发送对应全量状态。</summary>
    /// <param name="session">准确在线会话。</param><param name="before">提交前角色快照。</param>
    /// <param name="after">已保存角色快照。</param><returns>必要的成长差分通知。</returns>
    private async Task SendStrongerGrowthChangesAsync(ClientSession session, RoleInfo before, RoleInfo after)
    {
        bool titleChanged = config.Table("SuperValueTitleConfig").EnumerateObject().Any(property =>
        {
            int index = int.Parse(property.Name, CultureInfo.InvariantCulture);
            return StrongerGrowthHelper.TitleLevel(before, index) != StrongerGrowthHelper.TitleLevel(after, index) ||
                StrongerGrowthHelper.TitleProgress(before, config, index) != StrongerGrowthHelper.TitleProgress(after, config, index);
        });
        if (titleChanged)
            await SendStrongerTitlesAsync(session, after);

        bool spiritChanged = !before.Game.Counters.Where(pair => pair.Key.StartsWith("stronger:spirit:", StringComparison.Ordinal))
            .OrderBy(pair => pair.Key).SequenceEqual(after.Game.Counters
                .Where(pair => pair.Key.StartsWith("stronger:spirit:", StringComparison.Ordinal)).OrderBy(pair => pair.Key));
        if (spiritChanged)
            await SendEquipSpiritStateAsync(session, after);

        bool originChanged = !before.Game.Counters.Where(pair => pair.Key.StartsWith("stronger:origin:", StringComparison.Ordinal))
            .OrderBy(pair => pair.Key).SequenceEqual(after.Game.Counters
                .Where(pair => pair.Key.StartsWith("stronger:origin:", StringComparison.Ordinal)).OrderBy(pair => pair.Key));
        if (originChanged)
            await SendOriginPowerAsync(session, after);
    }

    /// <summary>发送六个称号的index/level/目标进度；目标进度重新读取真实事实。</summary>
    /// <param name="session">接收连接。</param><param name="role">已提交角色。</param><returns>S80/157。</returns>
    private Task SendStrongerTitlesAsync(ClientSession session, RoleInfo role)
    {
        int[] ids = config.Table("SuperValueTitleConfig").EnumerateObject().Select(pair => int.Parse(pair.Name, CultureInfo.InvariantCulture)).Order().ToArray();
        using GameByteWriter writer = new();
        writer.Int(ids.Length);
        foreach (int index in ids)
        {
            writer.Int(index);
            writer.Int(StrongerGrowthHelper.TitleLevel(role, index));
            writer.Int(StrongerGrowthHelper.TitleProgress(role, config, index));
        }
        return SendAsync(session, 80, 157, writer.ToArray());
    }

    /// <summary>按真实127/56双列表编码普通和特殊淬灵属性。</summary>
    /// <param name="session">接收连接。</param><param name="role">已提交角色。</param><returns>S127/56。</returns>
    private Task SendEquipSpiritStateAsync(ClientSession session, RoleInfo role)
    {
        var ordinary = config.Table("EquipSpiritAttrConfig").EnumerateObject().Select(pair => pair.Value)
            .Where(row => row.TryGetProperty("attr", out _)).SelectMany(row => StrongerGrowthHelper.SpiritRows(row)
                .Select(attr => (Id: CombatEffectHelper.Number(attr, "type"), Value: StrongerGrowthHelper.SpiritValue(role, row, attr)))).ToArray();
        var special = StrongerGrowthHelper.SpecialAttributes(role, config).ToArray();
        using GameByteWriter writer = new();
        writer.Int(role.Game.Counters.GetValueOrDefault("stronger:spirit:count"));
        writer.Int(ordinary.Length);
        foreach (var item in ordinary) { writer.Int(item.Id); writer.Int(item.Value); }
        writer.Int(special.Length);
        foreach (var item in special) { writer.Int(item.Key); writer.Int(item.Value); }
        return SendAsync(session, 127, 56, writer.ToArray());
    }

    /// <summary>编码完整本源四系及三个共鸣，必填零值均显式保留。</summary>
    /// <param name="session">接收连接。</param><param name="role">真实角色。</param><returns>S139/1。</returns>
    private Task SendOriginPowerAsync(ClientSession session, RoleInfo role) => SendAsync(session, 139, 1, PacketHelper.Write(output =>
    {
        foreach (int type in Enumerable.Range(1, 4)) PacketHelper.Nested(output, 1, PacketHelper.Write(family =>
        {
            PacketHelper.Int(family, 1, type);
            PacketHelper.Int(family, 2, OriginPowerHelper.DaoLevel(role, type));
            foreach (int id in Enumerable.Range(1, 3)) PacketHelper.Nested(family, 3, OriginBranch(role, type, id));
        }));
        foreach (int id in Enumerable.Range(1, 3)) PacketHelper.Nested(output, 2, OriginSuit(role, id));
    }));

    /// <summary>编码准确id/level/exp子分支。</summary>
    /// <param name="role">角色。</param><param name="type">本源系。</param><param name="id">子分支。</param><returns>原生嵌套PB。</returns>
    private static byte[] OriginBranch(RoleInfo role, int type, int id) => PacketHelper.Write(output =>
    {
        PacketHelper.Int(output, 1, id);
        PacketHelper.Int(output, 2, OriginPowerHelper.Level(role, type, id));
        PacketHelper.Int(output, 3, OriginPowerHelper.Experience(role, type, id));
    });

    /// <summary>编码准确共鸣id/index。</summary>
    /// <param name="role">角色。</param><param name="id">共鸣类别。</param><returns>原生嵌套PB。</returns>
    private static byte[] OriginSuit(RoleInfo role, int id) => PacketHelper.Write(output =>
    {
        PacketHelper.Int(output, 1, id);
        PacketHelper.Int(output, 2, OriginPowerHelper.SuitLevel(role, id));
    });
}
