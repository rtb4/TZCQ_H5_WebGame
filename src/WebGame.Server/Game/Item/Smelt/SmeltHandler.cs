using System.Buffers.Binary;
using System.Globalization;

namespace WebGame.Server;

/// <summary>绑定固定客户端熔炼及选择协议，保存成功后同步真实材料与偏好。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>显式注册原生ItemRecycleSystem和SmeltCC自定义二进制请求。</summary>
    private void RegisterSmeltHandlers()
    {
        RegisterBinary(127, 25, SmeltItemsAsync);
        RegisterBinary(127, 26, SelectSmeltItemsAsync);
    }

    /// <summary>验证二进制实例列表，并在统一角色事务内执行固定材料折算。</summary>
    /// <param name="session">持有账号门的当前主角色会话。</param>
    /// <param name="body">容器、类型、条数及重复double实例号和int数量。</param>
    /// <returns>角色保存、背包差分及原生S127/25结果发送任务。</returns>
    private async Task SmeltItemsAsync(ClientSession session, byte[] body)
    {
        if (body.Length < 12)
            throw new InvalidDataException("熔炼请求正文不完整。");
        int bag = BinaryPrimitives.ReadInt32LittleEndian(body);
        int type = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        int count = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(8));
        if (count is < 1 or > 50 || body.Length != 12 + count * 12)
            throw new InvalidDataException("熔炼条数或正文长度无效。");
        SmeltEntry[] requests = new SmeltEntry[count];
        for (int index = 0; index < count; index++)
        {
            int offset = 12 + index * 12;
            requests[index] = new SmeltEntry(ReadItemUid(body.AsSpan(offset)),
                BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(offset + 8)));
        }
        RewardInfo[] rewards = [];
        // 第六档是镇狱神躯的盘古装备炼化，与背包熔炼共用127/25，但折算表和目标货币完全不同。
        if (type == DragonPrisonRecycleHelper.RecycleType)
        {
            await CommitGameplayAsync(session, role =>
                rewards = DragonPrisonRecycleHelper.Apply(role, config, bag, requests));
            await SendSmeltResultAsync(session, type, rewards);
            return;
        }
        await CommitGameplayAsync(session, role => rewards = SmeltHelper.Apply(role, config, bag, type, requests));
        await SendSmeltResultAsync(session, type, rewards);
    }

    /// <summary>按原生S127/25结果面板回传本次获得的材料或经验。</summary>
    /// <param name="session">当前在线会话。</param><param name="type">真实炼化类型。</param>
    /// <param name="rewards">已保存的本次结果。</param>
    /// <returns>原生S127/25发送任务。</returns>
    private Task SendSmeltResultAsync(ClientSession session, int type, RewardInfo[] rewards)
    {
        // 127/25共用结果面板，但本类固定配置没有附加奖励，明确写入第二列表零项。
        using GameByteWriter writer = new();
        writer.Int(type);
        writer.Int(1);
        writer.Int(rewards.Length);
        foreach (RewardInfo reward in rewards)
        {
            writer.Int(reward.Type);
            writer.Int(reward.Id);
            writer.Int(checked((int)reward.Count));
        }
        writer.Int(0);
        return SendAsync(session, 127, 25, writer.ToArray());
    }

    /// <summary>保存玩家整类或单项熔炼偏好，并用原生位图回复实际结果。</summary>
    /// <param name="session">持有账号门的主角色连接。</param>
    /// <param name="body">flag、type、index三个小端int。</param>
    /// <returns>持久化及S127/26或S127/46发送任务。</returns>
    private async Task SelectSmeltItemsAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 12)
            throw new InvalidDataException("熔炼选择请求长度无效。");
        int flag = BinaryPrimitives.ReadInt32LittleEndian(body);
        int type = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        int index = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(8));
        // 镇狱神躯的转化偏好只存在客户端本地，服务端不解释该档位，避免设置面板报熔炼配置缺失。
        if (type == DragonPrisonRecycleHelper.RecycleType)
            return;
        RoleInfo after = await CommitGameplayAsync(session,
            role => SmeltHelper.Select(role, config, flag, type, index));
        if (index == 0)
            await SendSmeltStateAsync(session, after);
        else
        {
            int[] masks = SmeltHelper.Masks(after, config, type);
            using GameByteWriter writer = new();
            writer.Int(type);
            writer.Int(index);
            writer.Int(masks.Length);
            foreach (int mask in masks)
                writer.Double(mask);
            await SendAsync(session, 127, 46, writer.ToArray());
        }
    }

    /// <summary>登录或整类更新时恢复所有熔炼位图，明确用零清除旧连接的选择缓存。</summary>
    /// <param name="session">接收完整状态的准确会话。</param><param name="role">已保存角色事实。</param>
    /// <returns>原生S127/26全量状态发送任务。</returns>
    private Task SendSmeltStateAsync(ClientSession session, RoleInfo role)
    {
        int[] types = config.Table("PetSwallowConfig").EnumerateObject()
            .Select(property => int.Parse(property.Name, CultureInfo.InvariantCulture)).Order().ToArray();
        using GameByteWriter writer = new();
        writer.Int(types.Length);
        foreach (int type in types)
        {
            int[] masks = SmeltHelper.Masks(role, config, type);
            writer.Int(type);
            writer.Int(masks.Length);
            foreach (int mask in masks)
                writer.Double(mask);
        }
        return SendAsync(session, 127, 26, writer.ToArray());
    }

    /// <summary>提交后同步互斥选择造成的变更及自动偏好，避免另一界面继续使用旧状态。</summary>
    /// <param name="session">当前在线会话。</param><param name="before">提交前快照。</param>
    /// <param name="after">提交成功快照。</param><returns>必要的原生状态发送任务。</returns>
    private async Task SendSmeltChangesAsync(ClientSession session, RoleInfo before, RoleInfo after)
    {
        bool selectedChanged = !before.Game.Counters
            .Where(pair => pair.Key.StartsWith(SmeltHelper.ChoicePrefix, StringComparison.Ordinal))
            .OrderBy(pair => pair.Key).SequenceEqual(after.Game.Counters
                .Where(pair => pair.Key.StartsWith(SmeltHelper.ChoicePrefix, StringComparison.Ordinal))
                .OrderBy(pair => pair.Key));
        if (selectedChanged)
            await SendSmeltStateAsync(session, after);
        if (before.Game.Counters.GetValueOrDefault(SmeltHelper.AutoKey) !=
            after.Game.Counters.GetValueOrDefault(SmeltHelper.AutoKey))
            await SendDragonClientSettingStateAsync(session, after);
    }
}
