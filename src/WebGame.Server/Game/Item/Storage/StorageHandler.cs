using System.Buffers.Binary;

namespace WebGame.Server;

/// <summary>按固定客户端布局接通整理、格位转移、容量状态及乾坤袋引导。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>显式注册独立背包操作，不增加消息号分支链。</summary>
    private void RegisterStorageHandlers()
    {
        RegisterBinary(3, 5, SortStorageBagAsync);
        RegisterBinary(3, 12, ExpandStorageBagAsync);
        RegisterBinary(3, 13, TransferStorageItemAsync);
        RegisterBinary(3, 66, SetUniverseBagGuideAsync);
    }

    /// <summary>整理成功后发送真实全量列表，及时清除客户端旧格位索引。</summary>
    /// <param name="session">持账号门的准确连接。</param><param name="body">一个int容器号。</param>
    /// <returns>提交及完整容器同步完成的任务。</returns>
    private async Task SortStorageBagAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4) throw new InvalidDataException("整理请求长度无效。");
        int bag = BinaryPrimitives.ReadInt32LittleEndian(body);
        // 未激活乾坤袋也可能由客户端页签探测触发，仍返回权威空容器而不创建容量。
        if (bag == 8 && UniverseBagHelper.Level(roles.Get(session)) == 0)
        {
            await SendBagAsync(session, roles.Get(session), bag);
            return;
        }
        RoleInfo role = await CommitGameplayAsync(session, candidate => StorageHelper.Sort(candidate, config, bag));
        await SendBagAsync(session, role, bag);
    }

    /// <summary>固定快照主背包和仓库均已满容量，保留扩容石并返回现有容量。</summary>
    /// <param name="session">持账号门的连接。</param><param name="body">容器和扩容数量两个int。</param>
    /// <returns>当前容量回执完成的任务。</returns>
    private async Task ExpandStorageBagAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 8) throw new InvalidDataException("扩容请求长度无效。");
        int bag = BinaryPrimitives.ReadInt32LittleEndian(body);
        int count = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        if (bag is not (1 or 3) || count <= 0)
            throw new GameplayException("扩容容器或数量无效。");
        RoleInfo role = roles.Get(session);
        if (bag == 3) StorageHelper.RequireAccess(role, config);
        await SendAsync(session, 3, 12, Integers(bag, BagHelper.Capacity(role, config, bag)));
        throw new GameplayException("当前背包或仓库已经达到配置容量上限，扩容石已保留。");
    }

    /// <summary>原样解码五个int格位参数，由候选事务统一完成移动或交换。</summary>
    /// <param name="session">持账号门的连接。</param><param name="body">来源、目标格位及数量。</param>
    /// <returns>保存及既有背包差分完成的任务。</returns>
    private async Task TransferStorageItemAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 20) throw new InvalidDataException("移动物品请求长度无效。");
        int sourceBag = BinaryPrimitives.ReadInt32LittleEndian(body);
        int source = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        int targetBag = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(8));
        int target = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(12));
        int count = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(16));
        // 拖放排查用：乾坤袋(8)与主包(1)互移只有走到这里才会留痕，
        // 没有这行说明是客户端本地拦下、请求根本没发出。
        UIMessage.SendLogger($"3/13 移动：{sourceBag}[{source}] → {targetBag}[{target}] ×{count}");
        RoleInfo after = await CommitGameplayAsync(session, role => StorageHelper.Transfer(role, config,
            sourceBag, source, targetBag, target, count));
        // 原生3/2只改ItemData.index，不重建itemHandleArr；全量确保拖放后格位映射一致。
        await SendBagAsync(session, after, sourceBag);
        if (targetBag != sourceBag)
            await SendBagAsync(session, after, targetBag);
    }

    /// <summary>持久化乾坤袋页签引导状态，重复请求只回应而不重复保存。</summary>
    /// <param name="session">当前连接。</param><param name="body">零或一的引导状态。</param>
    /// <returns>提交及原生S3/66回执完成的任务。</returns>
    private async Task SetUniverseBagGuideAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4) throw new InvalidDataException("乾坤袋引导请求长度无效。");
        int state = BinaryPrimitives.ReadInt32LittleEndian(body);
        if (state is not (0 or 1)) throw new GameplayException("乾坤袋引导状态无效。");
        if (roles.Get(session).Game.Counters.GetValueOrDefault(UniverseBagHelper.GuideKey) != state)
            await CommitGameplayAsync(session, role => role.Game.Counters[UniverseBagHelper.GuideKey] = state);
        await SendAsync(session, 3, 66, Integers(state));
    }

    /// <summary>登录恢复全部个人容器容量及乾坤袋引导，须先于背包物品全量发送。</summary>
    /// <param name="session">当前连接。</param><param name="role">已恢复的权威角色。</param>
    /// <returns>容量和引导消息全部发送完成的任务。</returns>
    private async Task SendStorageStateAsync(ClientSession session, RoleInfo role)
    {
        // 16 是荒古背包，客户端荒古面板按该容器号读格数与物品，登录必须一并下发。
        // 13 是龙神背包：龙神面板的「龙神背包」页签按 bagType=13 打开，缺容量包时按 0 格渲染。
        foreach (int bag in new[] { 1, 2, 3, 8, 12, 13, 16, 18 })
            await SendAsync(session, 3, 12, Integers(bag, BagHelper.Capacity(role, config, bag)));
        await SendAsync(session, 3, 66, Integers(role.Game.Counters.GetValueOrDefault(UniverseBagHelper.GuideKey)));
    }

    /// <summary>乾坤袋成长后先发布新容量，物品同步再使用相同权威容量。</summary>
    /// <param name="session">当前连接。</param><param name="before">提交前角色。</param>
    /// <param name="after">提交后角色。</param><returns>必要容量变化通知完成的任务。</returns>
    private Task SendStorageChangesAsync(ClientSession session, RoleInfo before, RoleInfo after) =>
        UniverseBagHelper.Capacity(before, config) == UniverseBagHelper.Capacity(after, config)
            ? Task.CompletedTask
            : SendAsync(session, 3, 12, Integers(8, UniverseBagHelper.Capacity(after, config)));
}
