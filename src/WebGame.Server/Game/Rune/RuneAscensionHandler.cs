namespace WebGame.Server;

/// <summary>合道飞升符文的二进制入口与全量孔位推送（小功能 80/210~215）。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>绑定孔位开通与镶嵌；210/213 只由服务端主动推送。</summary>
    private void RegisterRuneAscensionHandlers()
    {
        RegisterBinary(80, 211, PutRuneAsync);
        RegisterBinary(80, 212, ReforgeRuneAsync);
        RegisterBinary(80, 214, ChooseRuneAsync);
        RegisterBinary(80, 215, OpenRuneSlotAsync);
    }

    /// <summary>镶嵌：正文为孔位序号与背包实例编号。</summary>
    /// <param name="session">当前会话。</param><param name="body">slot 与 uid。</param>
    /// <returns>候选提交、结果与单孔状态推送任务。</returns>
    private async Task PutRuneAsync(ClientSession session, byte[] body)
    {
        Dictionary<int, object> fields = PacketHelper.Read(body);
        int slot = PacketHelper.Int(fields, 1, required: true);
        // 客户端把实例编号写成 fixed64（wire type 1），PacketHelper 按 double 解出，这里再取整。
        int uid = ItemUid(fields, 2);
        // 客户端免费镶嵌发 slot=0 表示“任意空孔”，服务端解析出的真实孔位要回填给面板。
        int landed = 0, rune = 0;
        RoleInfo role = await CommitGameplayAsync(session, candidate =>
        {
            (landed, rune) = RuneAscensionHelper.Put(candidate, config, slot, uid);
        });
        await SendAsync(session, 80, 211, PacketHelper.Write(output =>
        {
            PacketHelper.Int(output, 1, landed);
            PacketHelper.Int(output, 2, rune);
        }));
        await SendAsync(session, 80, 213, RuneAscensionHelper.SingleState(role, config, landed));
    }

    /// <summary>读取道具实例编号；兼容 varint 与 fixed64（double）两种 wire 写法。</summary>
    /// <param name="fields">已解析字段。</param><param name="field">字段号。</param>
    /// <returns>实例编号。</returns>
    private static int ItemUid(Dictionary<int, object> fields, int field)
    {
        if (fields.TryGetValue(field, out object? value))
        {
            if (value is long number && number >= int.MinValue && number <= int.MaxValue)
                return (int)number;
            if (value is double real && double.IsFinite(real) && real >= int.MinValue && real <= int.MaxValue)
                return (int)Math.Round(real);
        }
        throw new InvalidDataException("请求缺少必需的道具实例编号。");
    }

    /// <summary>开通孔位：正文为孔位序号。</summary>
    /// <param name="session">当前会话。</param><param name="body">slot。</param>
    /// <returns>候选提交与单孔状态推送任务。</returns>
    private async Task OpenRuneSlotAsync(ClientSession session, byte[] body)
    {
        Dictionary<int, object> fields = PacketHelper.Read(body);
        int slot = PacketHelper.Int(fields, 1, required: true);
        RoleInfo role = await CommitGameplayAsync(session, candidate =>
            RuneAscensionHelper.Open(candidate, config, slot));
        await SendAsync(session, 80, 213, RuneAscensionHelper.SingleState(role, config, slot));
    }

    /// <summary>符文熔炼：三个紫色~红色符文按档位配方加权产出新符文。</summary>
    /// <param name="session">当前会话。</param><param name="body">reforgeId 与三个材料实例编号。</param>
    /// <returns>提交、212 回包任务。</returns>
    private async Task ReforgeRuneAsync(ClientSession session, byte[] body)
    {
        Dictionary<int, object> fields = PacketHelper.Read(body, new HashSet<int> { 2 });
        int reforgeId = PacketHelper.Int(fields, 1, required: true);
        List<long> uids = ItemUids(fields, 2);
        int rune = 0;
        await CommitGameplayAsync(session, candidate =>
            rune = RuneAscensionHelper.Reforge(candidate, config, reforgeId, uids));
        // 客户端 AscensionRuneRecastWin 只等 212 的 itemInfo 来复位输入框并刷新背包。
        await SendAsync(session, 80, 212, PacketHelper.Write(output =>
            PacketHelper.Nested(output, 1, RewardBody(new RewardInfo(1, rune, 1)))));
    }

    /// <summary>替换确认：0 放弃回滚、1 保持替换，回包用 213 刷新该孔位。</summary>
    /// <param name="session">当前会话。</param><param name="body">choose。</param>
    /// <returns>提交与单孔刷新任务。</returns>
    private async Task ChooseRuneAsync(ClientSession session, byte[] body)
    {
        Dictionary<int, object> fields = PacketHelper.Read(body);
        int choose = PacketHelper.Int(fields, 1, required: true);
        int slot = 0;
        RoleInfo role = await CommitGameplayAsync(session, candidate =>
            slot = RuneAscensionHelper.Choose(candidate, config, choose));
        if (slot > 0)
            await SendAsync(session, 80, 213, RuneAscensionHelper.SingleState(role, config, slot));
    }

    /// <summary>读取重复的实例编号列表；兼容 varint 与 fixed64（double）两种写法。</summary>
    /// <param name="fields">已解析字段。</param><param name="field">字段号。</param>
    /// <returns>实例编号列表。</returns>
    private static List<long> ItemUids(Dictionary<int, object> fields, int field)
    {
        List<long> uids = [];
        if (!fields.TryGetValue(field, out object? value) || value is not List<object> values)
            throw new InvalidDataException("请求缺少必需的道具实例列表。");
        foreach (object item in values)
        {
            if (item is long number)
                uids.Add(number);
            else if (item is double real && double.IsFinite(real))
                uids.Add((long)Math.Round(real));
            else
                throw new InvalidDataException("道具实例列表类型错误。");
        }
        return uids;
    }

    /// <summary>发送会被客户端清空重建的完整孔位状态。</summary>
    /// <param name="session">当前会话。</param><param name="role">已提交角色。</param>
    /// <returns>80/210 发送任务。</returns>
    private Task SendRuneAscensionStateAsync(ClientSession session, RoleInfo role) =>
        SendAsync(session, 80, 210, PacketHelper.Write(output =>
            RuneAscensionHelper.WriteState(role, config, output)));
}
