using System.Buffers.Binary;
using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>回收/转化设置（RecycleSetCC，127/40 保存、127/41 回放）的原生落地。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>设置事实键前缀，与普通回收位图 recycle:choice: 分库保存。</summary>
    private const string RecycleSetPrefix = "recycle-set:";

    /// <summary>登记转化设置的保存请求；读取是登录时主动推送的 127/41。</summary>
    private void RegisterRecycleSetHandlers()
    {
        RegisterBinary(127, 40, SetRecycleSetSelectedAsync);
    }

    /// <summary>保存单个档位的勾选状态；档位必须存在于真实的 ItemRecycleSetConfig。</summary>
    /// <param name="session">当前主角色连接。</param>
    /// <param name="body">selected/type/recycleId 三个 int，顺序与客户端 sendSelectedRecycleId 一致。</param>
    /// <returns>统一提交完成的任务。</returns>
    private async Task SetRecycleSetSelectedAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 12)
            throw new InvalidDataException("转化设置请求长度无效。");
        int selected = BinaryPrimitives.ReadInt32LittleEndian(body);
        int type = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        int recycleId = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(8));
        if (selected is not (0 or 1))
            throw new GameplayException("转化设置参数无效。");
        if (!config.TryEntry("ItemRecycleSetConfig", type, out JsonElement group) ||
            !group.TryGetProperty(recycleId.ToString(CultureInfo.InvariantCulture), out _))
            throw new GameplayException("转化设置档位不存在。");
        string key = RecycleSetKey(type, recycleId);
        // 客户端本地已先行置位，服务端只落事实，不重复回包，避免与本地缓存叠加。
        await CommitGameplayAsync(session, role =>
        {
            if (selected == 1)
            {
                if (role.Game.Counters.GetValueOrDefault(key) != 1)
                    role.Game.Counters[key] = 1;
            }
            else if (role.Game.Counters.ContainsKey(key))
            {
                role.Game.Counters.Remove(key);
            }
        });
    }

    /// <summary>登录时按类型推送已勾选档位，客户端 127/41 只做累加，因此只发已选中的。</summary>
    /// <param name="session">当前连接。</param><param name="role">已加载角色。</param>
    /// <returns>127/41 发送完成的任务。</returns>
    private Task SendRecycleSetStateAsync(ClientSession session, RoleInfo role)
    {
        using GameByteWriter writer = new();
        int written = 0;
        foreach (JsonProperty typeProperty in config.Table("ItemRecycleSetConfig").EnumerateObject())
        {
            if (!int.TryParse(typeProperty.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int type))
                continue;
            List<int> ids = [];
            foreach (JsonProperty idProperty in typeProperty.Value.EnumerateObject())
            {
                if (!int.TryParse(idProperty.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int id))
                    continue;
                if (role.Game.Counters.GetValueOrDefault(RecycleSetKey(type, id)) == 1)
                    ids.Add(id);
            }
            if (ids.Count == 0)
                continue;
            writer.Int(type);
            writer.Int(ids.Count);
            foreach (int id in ids)
                writer.Int(id);
            written++;
        }
        // 没有任何勾选时不发包：客户端 doInitSelectedRecycleId 对空列表无副作用，但能省一次连接写。
        return written == 0 ? Task.CompletedTask : SendAsync(session, 127, 41, writer.ToArray());
    }

    /// <summary>构造档位事实键，类型与档位号分开，读取时可逐段解析。</summary>
    /// <param name="type">回收类型（镇狱神躯为 6）。</param><param name="recycleId">档位编号。</param>
    /// <returns>稳定的计数器键。</returns>
    private static string RecycleSetKey(int type, int recycleId) =>
        $"{RecycleSetPrefix}{type.ToString(CultureInfo.InvariantCulture)}:{recycleId.ToString(CultureInfo.InvariantCulture)}";
}
