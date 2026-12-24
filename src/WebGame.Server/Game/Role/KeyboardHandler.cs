using System.Text.Json;
using Google.Protobuf;

namespace WebGame.Server;

/// <summary>140号KeyboardSet包：向客户端下发PC快捷键位并保存玩家在设置面板启用的方案。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>注册键盘设置的上行protobuf/引导数据请求；未识别的其它路由保持静默。</summary>
    private void RegisterKeyboardHandlers()
    {
        RegisterBinary(140, 1, SetHotKeyAsync);
        RegisterBinary(140, 2, SetPcSkillDoubleAsync);
        RegisterBinary(140, 3, QueryGuideInfoAsync);
    }

    /// <summary>处理C140/1启用快捷键：校验index与键码JSON数组后保存，并回发全量键位。</summary>
    private async Task SetHotKeyAsync(ClientSession session, byte[] body)
    {
        int index = 0;
        string value = "";
        try
        {
            CodedInputStream input = new(body);
            uint tag;
            while ((tag = input.ReadTag()) != 0)
            {
                switch (tag)
                {
                    case 8: index = input.ReadInt32(); break;
                    case 18: value = input.ReadString(); break;
                    default: throw new GameplayException("快捷键设置包含未知字段。");
                }
            }
        }
        catch (InvalidProtocolBufferException)
        {
            throw new GameplayException("快捷键设置数据格式无效。");
        }
        if (index is < 1 or > 100 || !ValidKeyCodeList(value))
            throw new GameplayException("快捷键位或按键无效。");
        RoleInfo role = await CommitGameplayAsync(session, candidate =>
        {
            candidate.Game.HotKeys[index] = value;
        });
        await SendHotKeysAsync(session, role);
    }

    /// <summary>校验客户端键码列表为0至4个非空短字符串的JSON数组。</summary>
    private static bool ValidKeyCodeList(string value)
    {
        if (value.Length > 200)
            return false;
        try
        {
            using JsonDocument document = JsonDocument.Parse(value);
            if (document.RootElement.ValueKind != JsonValueKind.Array ||
                document.RootElement.GetArrayLength() > 4)
                return false;
            foreach (JsonElement item in document.RootElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.String)
                    return false;
                string? code = item.GetString();
                if (string.IsNullOrEmpty(code) || code.Length > 24 || code.Any(char.IsControl))
                    return false;
            }
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>处理C140/2双技能开关：保存开关并回发S140/2同值protobuf。</summary>
    private async Task SetPcSkillDoubleAsync(ClientSession session, byte[] body)
    {
        int state = 0;
        try
        {
            CodedInputStream input = new(body);
            uint tag;
            while ((tag = input.ReadTag()) != 0)
            {
                if (tag == 8) state = input.ReadInt32();
                else input.SkipLastField();
            }
        }
        catch (InvalidProtocolBufferException)
        {
            throw new GameplayException("技能设置数据格式无效。");
        }
        state = state == 0 ? 0 : 1;
        await CommitGameplayAsync(session, candidate => { candidate.Game.Counters["pc-skill-double"] = state; });
        await SendAsync(session, 140, 2, ProtobufSingleInt(state));
    }

    /// <summary>处理C140/3引导信息查询，返回空列表protobuf消息，避免客户端等待登录引导超时。</summary>
    private Task QueryGuideInfoAsync(ClientSession session, byte[] body) =>
        SendAsync(session, 140, 3, []);

    /// <summary>编码单字段varint的protobuf消息，用于S140/2的state字段。</summary>
    private static byte[] ProtobufSingleInt(int value)
    {
        using MemoryStream stream = new();
        CodedOutputStream output = new(stream);
        output.WriteTag(1, WireFormat.WireType.Varint);
        output.WriteInt32(value);
        output.Flush();
        return stream.ToArray();
    }

    /// <summary>登录初始化与快捷键保存后下发S140/1全量键位；未保存过时按固定SettingKeyBoardConfig默认方案。</summary>
    private async Task SendHotKeysAsync(ClientSession session, RoleInfo role)
    {
        Dictionary<int, string> merged = [];
        foreach (JsonProperty property in config.Table("SettingKeyBoardConfig").EnumerateObject())
        {
            if (property.Value.ValueKind != JsonValueKind.Object)
                continue;
            int index = TaskConfigCache.Int(property.Value, "index");
            if (index <= 0 || !property.Value.TryGetProperty("code", out JsonElement code) ||
                code.ValueKind != JsonValueKind.Array)
                continue;
            string value = code.GetRawText();
            if (ValidKeyCodeList(value))
                merged[index] = value;
        }
        foreach ((int index, string value) in role.Game.HotKeys)
            if (index is >= 1 and <= 100 && ValidKeyCodeList(value))
                merged[index] = value;
        List<KeyValuePair<int, string>> pairs = merged.OrderBy(pair => pair.Key).ToList();
        using MemoryStream stream = new();
        CodedOutputStream output = new(stream);
        foreach ((int index, string value) in pairs)
        {
            byte[] inner = EncodeKeyValue(index, value);
            output.WriteTag(1, WireFormat.WireType.LengthDelimited);
            output.WriteBytes(ByteString.CopyFrom(inner));
        }
        output.Flush();
        await SendAsync(session, 140, 1, stream.ToArray());
    }

    /// <summary>编码s2cHotKeyInfo.hotKeyInfo单项keyValueIntString：field1 key varint、field2 value string。</summary>
    private static byte[] EncodeKeyValue(int key, string value)
    {
        using MemoryStream stream = new();
        CodedOutputStream output = new(stream);
        output.WriteTag(1, WireFormat.WireType.Varint);
        output.WriteInt32(key);
        output.WriteTag(2, WireFormat.WireType.LengthDelimited);
        output.WriteString(value);
        output.Flush();
        return stream.ToArray();
    }
}
