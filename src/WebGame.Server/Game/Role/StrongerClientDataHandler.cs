using System.Buffers.Binary;
using System.Text;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>恢复变强攻略原生333查看记录，只开放已确认的客户端设置键。</summary>
public sealed partial class NetworkEngine
{
    private const string StrongerClientDataKey = "clientData_333";
    private const string StrongerViewedPrefix = "stronger:viewed:";

    /// <summary>读取Setting.sendUpdateClientData的值、键顺序，保存单调增加的已查看事实。</summary>
    /// <param name="session">持账号门的准确角色会话。</param>
    /// <param name="body">两个带UTF8长度和末尾零的GameString。</param>
    /// <returns>角色保存和原生设置同步完成的任务。</returns>
    private async Task SaveStrongerClientDataAsync(ClientSession session, byte[] body)
    {
        int offset = 0;
        string value = ReadStrongerGameString(body, ref offset);
        string key = ReadStrongerGameString(body, ref offset);
        if (offset != body.Length || key.Length > 128 || value.Length > 4096)
            throw new InvalidDataException("客户端攻略设置格式无效。");
        // 瑶池圣地/修罗战域面板的「已获得」由客户端整张map回传，原服存在角色设置里，
        // 本服不落盘就会重启即丢（面板绿色「已获得」整块消失），这里按持久事实记下来。
        if (key == RuneLandRemindKey)
        {
            await CommitGameplayAsync(session, role => TrySaveRuneLandRemind(role, value));
            await SendRuneLandRemindAsync(session, roles.Get(session));
            return;
        }
        // 0/61也是客户端其他设置入口；只持久化获准的333，其他设置不冒充已恢复的本地事实。
        if (key != StrongerClientDataKey)
            return;
        using JsonDocument document = JsonDocument.Parse(value);
        if (document.RootElement.ValueKind != JsonValueKind.Array || document.RootElement.GetArrayLength() > 128)
            throw new InvalidDataException("攻略查看记录必须为编号数组。");
        // 攻略配置中无sysId的行不产生永久查看事实，不接受任意客户端业务编号。
        HashSet<int> allowed = config.Table("BecomeStrongerPKConf").EnumerateObject()
            .SelectMany(tab => tab.Value.EnumerateObject()).Select(row => row.Value)
            .Where(row => row.TryGetProperty("sysId", out _))
            .Select(row => row.GetProperty("sysId").GetInt32()).ToHashSet();
        HashSet<int> viewed = [];
        foreach (JsonElement item in document.RootElement.EnumerateArray())
        {
            // 原生无sysId行曾将undefined序列化为null；忽略该显示占位，不创建业务事实。
            if (item.ValueKind == JsonValueKind.Null) continue;
            if (!item.TryInt32(out int id) || !allowed.Contains(id))
                throw new InvalidDataException("攻略查看记录包含无效系统。");
            viewed.Add(id);
        }
        RoleInfo before = roles.Get(session);
        if (viewed.Any(id => !before.Game.Claims.Contains(StrongerViewedPrefix + id)))
            await CommitGameplayAsync(session, role =>
            {
                foreach (int id in viewed)
                    role.Game.Claims.Add(StrongerViewedPrefix + id);
            });
        await SendStrongerClientDataAsync(session, roles.Get(session));
    }

    /// <summary>严格读取本接口的GameString，不容忍越界、非法UTF8或遗漏终止符。</summary>
    /// <param name="body">原始自定义正文。</param><param name="offset">读取位置，成功后前进。</param>
    /// <returns>解码后的字符串。</returns>
    private static string ReadStrongerGameString(byte[] body, ref int offset)
    {
        if (offset > body.Length - 3)
            throw new InvalidDataException("攻略设置字符串头不足。");
        int length = BinaryPrimitives.ReadUInt16LittleEndian(body.AsSpan(offset));
        offset += 2;
        if (length > body.Length - offset - 1 || body[offset + length] != 0)
            throw new InvalidDataException("攻略设置字符串长度无效。");
        string value = new UTF8Encoding(false, true).GetString(body, offset, length);
        offset += length + 1;
        return value;
    }

    /// <summary>按S0/61的键、值顺序恢复已查看系统，与请求方向的字段顺序分开。</summary>
    /// <param name="session">初始化或查询会话。</param><param name="role">已提交的角色快照。</param>
    /// <returns>原生客户端设置发送任务。</returns>
    private Task SendStrongerClientDataAsync(ClientSession session, RoleInfo role)
    {
        int[] viewed = role.Game.Claims.Where(key => key.StartsWith(StrongerViewedPrefix, StringComparison.Ordinal))
            .Select(key => int.TryParse(key.AsSpan(StrongerViewedPrefix.Length), out int id) ? id : 0)
            .Where(id => id > 0).Distinct().Order().ToArray();
        using GameByteWriter writer = new();
        writer.String(StrongerClientDataKey);
        writer.String(JsonSerializer.Serialize(viewed));
        return SendAsync(session, 0, 61, writer.ToArray());
    }
}
