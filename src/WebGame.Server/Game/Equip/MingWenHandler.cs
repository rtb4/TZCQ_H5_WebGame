using System.Buffers.Binary;

namespace WebGame.Server;

/// <summary>
/// 铭文/宝石镶嵌原生包122：2穿戴、3卸下、5一键镶嵌。客户端MingWenCC的
/// sendWearMingWen写5个int（子命令0、roleId、装备槽、铭文槽、背包类型）和
/// 一个double（宝石实例Uid）；sendTakeOffMingWen写4个int（子命令3、roleId、
/// 装备槽、铭文槽）。服务端只认主角色，装备槽与宝石实例都在同一候选内校验。
/// </summary>
public sealed partial class NetworkEngine
{
    /// <summary>显式绑定宝石镶嵌 wear/takeoff/one-key 与登录初始化。</summary>
    private void RegisterMingWenHandlers()
    {
        RegisterBinary(122, 2, WearMingWenAsync);
        RegisterBinary(122, 3, TakeOffMingWenAsync);
        RegisterBinary(122, 4, UpgradeMingWenAsync);
        RegisterBinary(122, 5, WearAllMingWenAsync);
    }

    /// <summary>升级（融合）：三个int（角色类型、装备槽、铭文槽），按配置换成高一阶宝石。</summary>
    /// <param name="session">持账号门会话。</param><param name="body">原生122/4正文。</param>
    /// <returns>持久化与122/1全量同步完成。</returns>
    private async Task UpgradeMingWenAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 12)
            throw new InvalidDataException("铭文升级正文长度无效。");
        int roleId = BinaryPrimitives.ReadInt32LittleEndian(body);
        int equipSlot = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        int gemSlot = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(8));
        if (roleId is < 0 or > 1)
            throw new GameplayException("铭文升级参数无效。");
        await CommitGameplayAsync(session, candidate => MingWenHelper.Upgrade(candidate, config, equipSlot, gemSlot));
        await SendMingWenStateAsync(session);
    }

    /// <summary>穿戴：校验五int与double句柄，镶嵌结果与全量状态同事务发布。</summary>
    /// <param name="session">持账号门会话。</param><param name="body">原生122/2正文。</param>
    /// <returns>持久化与122/1全量同步完成。</returns>
    private async Task WearMingWenAsync(ClientSession session, byte[] body)
    {
        // 5个int + 1个double。
        if (body.Length != 28)
            throw new InvalidDataException("铭文镶嵌正文长度无效。");
        int command = BinaryPrimitives.ReadInt32LittleEndian(body);
        int roleId = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        int equipSlot = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(8));
        int gemSlot = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(12));
        // 客户端sendWearMingWen用writeDouble写宝石实例handle；与背包S包一致按IEEE754读取，
        // 不能按原始8字节整数解释，否则任何宝石都取不到实例。
        long uid = ReadGemUid(body.AsSpan(20));
        // 客户端MingWenPanel.open默认t=0（RoleIdType.role=0），英雄面板才传1。
        // 只按协议约定排除子命令与非法角色号，不能把主角0当成无效参数。
        if (command != 0 || roleId is < 0 or > 1)
            throw new GameplayException("铭文镶嵌参数无效。");
        await CommitGameplayAsync(session,
            candidate => MingWenHelper.Wear(candidate, config, equipSlot, gemSlot, uid));
        await SendMingWenStateAsync(session);
    }

    /// <summary>卸下：按装备槽与铭文槽归还宝石实例。</summary>
    /// <param name="session">持账号门会话。</param><param name="body">原生122/3正文。</param>
    /// <returns>持久化与122/1全量同步完成。</returns>
    private async Task TakeOffMingWenAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 16)
            throw new InvalidDataException("铭文卸下正文长度无效。");
        int command = BinaryPrimitives.ReadInt32LittleEndian(body);
        int roleId = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        int equipSlot = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(8));
        int gemSlot = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(12));
        if (command != 0 || roleId is < 0 or > 1)
            throw new GameplayException("铭文卸下参数无效。");
        await CommitGameplayAsync(session, candidate => MingWenHelper.TakeOff(candidate, config, equipSlot, gemSlot));
        await SendMingWenStateAsync(session);
    }

    /// <summary>一键镶嵌：正文为int条数，每条三int（装备槽、铭文槽、背包类型）加double宝石Uid。</summary>
    /// <param name="session">持账号门会话。</param><param name="body">原生122/5正文。</param>
    /// <returns>同一候选内完成全部镶嵌并回全量状态。</returns>
    private async Task WearAllMingWenAsync(ClientSession session, byte[] body)
    {
        if (body.Length < 4 || (body.Length - 4) % 20 != 0)
            throw new InvalidDataException("一键镶嵌正文长度无效。");
        int count = BinaryPrimitives.ReadInt32LittleEndian(body);
        if (count < 1 || count > 128 || body.Length != 4 + count * 20)
            throw new GameplayException("一键镶嵌条目数无效。");
        List<(int EquipSlot, int GemSlot, long Uid)> entries = [];
        for (int index = 0; index < count; index++)
        {
            int offset = 4 + index * 20;
            int equipSlot = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(offset));
            int gemSlot = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(offset + 4));
            // 客户端sendWearAllMingWen每条先writeInts(equipPos,posId,bagType)共12字节，
            // 再writeDouble(uid)，所以实例号在条目内偏移12，不是8。
            long uid = ReadGemUid(body.AsSpan(offset + 12));
            entries.Add((equipSlot, gemSlot, uid));
        }
        await CommitGameplayAsync(session, candidate =>
        {
            // 一键镶嵌是“尽力而为”：客户端会把没有装备的部位、已被前一条消耗掉的宝石
            // 也塞进同一批，单条不成立不能把整批回滚，否则永远一键不了。
            string? firstError = null;
            int applied = 0;
            foreach ((int equipSlot, int gemSlot, long uid) in entries)
            {
                try
                {
                    MingWenHelper.Wear(candidate, config, equipSlot, gemSlot, uid);
                    applied++;
                }
                catch (GameplayException ex)
                {
                    firstError ??= ex.Message;
                }
            }
            if (applied == 0 && firstError is not null)
                throw new GameplayException(firstError);
        });
        await SendMingWenStateAsync(session);
    }

    /// <summary>按背包S包相同的IEEE754双精度读取宝石实例编号，拒绝非整数与超出精确表示范围的值。</summary>
    /// <param name="body">以double开始的8字节。</param>
    /// <returns>背包物品实例Uid。</returns>
    private static long ReadGemUid(ReadOnlySpan<byte> body)
    {
        double uid = BinaryPrimitives.ReadDoubleLittleEndian(body);
        if (!double.IsFinite(uid) || uid < 0 || Math.Truncate(uid) != uid)
            throw new GameplayException("铭文镶嵌的宝石实例编号无效。");
        return (long)uid;
    }

    /// <summary>按S122/1原生布局下发角色铭文全量，登录与各操作后同步。</summary>
    /// <param name="session">接收连接的会话。</param>
    /// <returns>122/1发送完成。</returns>
    private Task SendMingWenStateAsync(ClientSession session) =>
        SendAsync(session, 122, 1, MingWenHelper.State(roles.Get(session)));

    /// <summary>登录初始化专用的已提交角色版本，避免重复查询角色池。</summary>
    /// <param name="session">接收连接。</param><param name="role">已提交角色。</param>
    /// <returns>122/1发送完成。</returns>
    private Task SendMingWenStateAsync(ClientSession session, RoleInfo role) =>
        SendAsync(session, 122, 1, MingWenHelper.State(role));
}
