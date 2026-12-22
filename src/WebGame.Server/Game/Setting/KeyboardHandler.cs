using System.Text.Json;
using Google.Protobuf;
using WebGame.Server.KeyboardProtocol;

namespace WebGame.Server;

/// <summary>保存并恢复固定客户端PC快捷键位与双击施法开关；系统号140的1、2两个消息原样对应客户端Clt2Srv。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>双击技能栏开关在Counters里的业务键，取值为0或1。</summary>
    private const string DoubleSkillKey = "hotkey:double-skill";

    /// <summary>SettingKeyBoardConfig解析出的默认键位缓存，进程内配置不变。</summary>
    private Dictionary<int, string>? hotKeyDefaults;

    /// <summary>注册140/1保存键位、140/2双击施法开关。</summary>
    private void RegisterKeyboardHandlers()
    {
        RegisterProtobuf(140, 1, c2sHotkeySet.Parser, SaveHotKeyAsync, rejectUnknownFields: true);
        RegisterProtobuf(140, 2, c2sExtraHotKeySet.Parser, SaveExtraHotKeyAsync, rejectUnknownFields: true);
    }

    /// <summary>保存单个键位；客户端只提交改动项，服务端按默认表合并后整包回发。</summary>
    /// <param name="session">发送请求的会话。</param>
    /// <param name="request">index为配置表键位编号，value为code数组JSON，空数组表示该键位取消绑定。</param>
    /// <returns>回发完整键位集合的发送任务。</returns>
    private async Task SaveHotKeyAsync(ClientSession session, c2sHotkeySet request)
    {
        int index = request.Index;
        string value = NormalizeHotKeyValue(index, request.Value);
        RoleInfo current = roles.Get(session);
        if (current.Game.HotKeys.TryGetValue(index, out string? existing) && existing == value)
        {
            // 相同内容直接确认，避免每次进出设置面板都写一遍存档。
            await SendKeyboardStateAsync(session, current);
            return;
        }
        current = await CommitGameplayAsync(session, candidate => candidate.Game.HotKeys[index] = value);
        await SendKeyboardStateAsync(session, current);
    }

    /// <summary>保存PC双技能栏开关，1表示技能双击即施法。</summary>
    /// <param name="session">发送请求的会话。</param>
    /// <param name="request">state只允许0或1。</param>
    /// <returns>回发140/2的发送任务。</returns>
    private async Task SaveExtraHotKeyAsync(ClientSession session, c2sExtraHotKeySet request)
    {
        if (request.State is not (0 or 1))
            throw new GameplayException("双击技能开关参数无效。");
        RoleInfo current = roles.Get(session);
        if (current.Game.Counters.GetValueOrDefault(DoubleSkillKey) == request.State)
        {
            await SendExtraHotKeyStateAsync(session, current);
            return;
        }
        current = await CommitGameplayAsync(session, candidate => candidate.Game.Counters[DoubleSkillKey] = request.State);
        await SendExtraHotKeyStateAsync(session, current);
    }

    /// <summary>登录时下发完整键位集合和双击施法开关；不发则客户端按内置表回默认。</summary>
    /// <param name="session">正在初始化的会话。</param>
    /// <param name="role">已提交的权威角色快照。</param>
    /// <returns>两条设备设置消息的发送任务。</returns>
    private async Task SendKeyboardStateAsync(ClientSession session, RoleInfo role)
    {
        // 客户端 postKeyboard 会用收到的集合整体替换本地键位表，缺项等于禁用该键，
        // 因此必须按配置表全部键位合并下发，而不能只发改动项。
        s2cHotKeyInfo info = new();
        foreach ((int index, string defaults) in HotKeyDefaults().OrderBy(pair => pair.Key))
        {
            string value = role.Game.HotKeys.TryGetValue(index, out string? custom) && custom.Length > 0 ? custom : defaults;
            info.HotKeyInfo.Add(new keyValueIntString { Key = index, Value = value });
        }
        await SendAsync(session, 140, 1, info.ToByteArray());
        // 只在登录和保存时各出一行，便于区分“默认键位”和“玩家自定义”两种下发结果。
        UIMessage.SendUIMsg($"下发快捷键位 {info.HotKeyInfo.Count} 条，自定义 {role.Game.HotKeys.Count} 条。");
        await SendExtraHotKeyStateAsync(session, role);
    }

    /// <summary>下发双击施法开关当前值。</summary>
    /// <param name="session">接收会话。</param>
    /// <param name="role">提供开关取值的角色快照。</param>
    /// <returns>140/2发送任务。</returns>
    private Task SendExtraHotKeyStateAsync(ClientSession session, RoleInfo role) =>
        SendAsync(session, 140, 2, new s2cExtraHotKeyInfo
        {
            State = role.Game.Counters.GetValueOrDefault(DoubleSkillKey) is 1 ? 1 : 0
        }.ToByteArray());

    /// <summary>读取配置表默认键位；code数组按客户端JSON.stringify的形式保存。</summary>
    /// <returns>键位编号到code数组JSON的映射；配置表缺失时返回空表，让客户端沿用内置默认。</returns>
    private Dictionary<int, string> HotKeyDefaults()
    {
        if (hotKeyDefaults is not null)
            return hotKeyDefaults;
        Dictionary<int, string> map = [];
        JsonElement table;
        try
        {
            table = config.Table("SettingKeyBoardConfig");
        }
        catch (Exception error) when (error is IOException or InvalidDataException or JsonException)
        {
            // 缺表不能让登录初始化失败，客户端会自动用内置键位表。
            UIMessage.SendUIMsg($"快捷键默认表读取失败，客户端将使用内置键位：{error.Message}");
            hotKeyDefaults = map;
            return map;
        }
        foreach (JsonProperty entry in table.EnumerateObject())
        {
            if (entry.Value.ValueKind != JsonValueKind.Object ||
                !entry.Value.TryGetProperty("code", out JsonElement code) || code.ValueKind != JsonValueKind.Array)
                continue;
            int index = entry.Value.TryGetProperty("index", out JsonElement slot) && slot.TryGetInt32(out int parsed)
                ? parsed
                : int.TryParse(entry.Name, out int fallback) ? fallback : 0;
            List<string> codes = [.. code.EnumerateArray()
                .Where(value => value.ValueKind == JsonValueKind.String)
                .Select(value => value.GetString()!)
                .Where(value => value.Length > 0)];
            if (index <= 0 || codes.Count == 0)
                continue;
            map[index] = JsonSerializer.Serialize(codes);
        }
        hotKeyDefaults = map;
        return map;
    }

    /// <summary>校验并规范化客户端提交的键位内容。</summary>
    /// <param name="index">键位编号，必须存在于配置表。</param>
    /// <param name="value">客户端提交的code数组JSON。</param>
    /// <returns>可落库的JSON；空数组表示该键位取消绑定，客户端清键就是用空数组表达。</returns>
    private string NormalizeHotKeyValue(int index, string value)
    {
        if (!HotKeyDefaults().ContainsKey(index))
            throw new GameplayException("该快捷键位不存在。");
        if (value.Length is 0 or > 128)
            throw new GameplayException("快捷键内容无效。");
        string[]? codes;
        try
        {
            codes = JsonSerializer.Deserialize<string[]>(value);
        }
        catch (JsonException)
        {
            throw new GameplayException("快捷键内容无效。");
        }
        if (codes is null)
            throw new GameplayException("快捷键内容无效。");
        if (codes.Length == 0)
            return "[]";
        // 组合键最多三段，每段只能是客户端KeyboardUtils认识的字母数字键名（KeyW、AltLeft、Escape、Digit1）。
        if (codes.Length > 3 || codes.Any(code => code.Length is 0 or > 24 || !code.All(char.IsAsciiLetterOrDigit)))
            throw new GameplayException("快捷键内容无效。");
        return JsonSerializer.Serialize(codes);
    }
}
