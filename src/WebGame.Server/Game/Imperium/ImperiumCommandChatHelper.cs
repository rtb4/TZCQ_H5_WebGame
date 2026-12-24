using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WebGame.Server;

/// <summary>
/// 皇图霸业联盟集结/进攻防守富文本聊天指令（客户端 ImperialSys.sendCommandChat / onCampChatMessage 同源）：
/// 发送文本固定为「|U:&amp;C:0x17ea30&amp;E:16,&lt;encodedNodeId&gt;,&lt;commandType&gt;&amp;T:...」富文本超链接形态，
/// 其中 ChatLinkEnum.ImperialCityJump=16（点击打开 ImperialCityInfoWin(nodeId)），
/// ImperialCommandType：SHOUT=1（防守喊话：严阵以待，全体守卫…）、RALLY=2（进攻集结：全军出击，全体进攻…）、
/// CANCEL_RALLY=3（取消集结：全军待命，军令有变，取消…）。
/// 仅按客户端 sendCommandChat 的三条完整模板（含配置 nodeName 与 a..j 数字编码）解析，防止普通成员伪造战场指令或冒充系统超链接；
/// 权限由 ChatHandler 在提交候选内按 ImperiumAppointHelper.IsCommander 校验（国王/总指挥/藩王/副指挥）。
/// </summary>
internal static class ImperiumCommandChatHelper
{
    /// <summary>客户端 ChatLinkEnum.ImperialCityJump=16。</summary>
    public const int ChatLinkImperialCityJump = 16;

    /// <summary>客户端 ImperialCommandType.SHOUT=1（防守喊话）。</summary>
    public const int CommandShout = 1;

    /// <summary>客户端 ImperialCommandType.RALLY=2（进攻集结）。</summary>
    public const int CommandRally = 2;

    /// <summary>客户端 ImperialCommandType.CANCEL_RALLY=3（取消集结）。</summary>
    public const int CommandCancelRally = 3;

    /// <summary>合法指令文本最大长度（客户端三条模板最长约 90 字，预留城池名长度）。</summary>
    public const int MaxCommandLength = 200;

    private const string LinkPrefix = "|U:&C:0x17ea30&E:";

    private static readonly Regex ShoutPattern = new(
        "^严阵以待，全体守卫\\|U:&C:0x17ea30&E:16,([a-jA-J]+|\\d+),1&T:【(.+?)】\\|，以防敌军偷袭！\\|U:&C:0x17ea30&E:16,([a-jA-J]+|\\d+),1&T:立即前往\\|$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex RallyPattern = new(
        "^全军出击，全体进攻\\|U:&C:0x17ea30&E:16,([a-jA-J]+|\\d+),2&T:【(.+?)】\\|，夺取归属权！\\|U:&C:0x17ea30&E:16,([a-jA-J]+|\\d+),2&T:立即前往\\|$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex CancelPattern = new(
        "^全军待命，军令有变，取消\\|U:&C:0x17ea30&E:16,([a-jA-J]+|\\d+),3&T:【(.+)】\\|的集结军令！$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>解析后的联盟集结指令。</summary>
    internal readonly record struct Command(int NodeId, int Type, string NodeName);

    /// <summary>文本是否含客户端指令/富文本链接标记（须进入指令解析或拒绝，不得作为普通文本广播）。</summary>
    /// <param name="text">已读取的聊天文本。</param>
    /// <returns>含 &amp;E: 或 &amp;T: 时为 true。</returns>
    public static bool LooksLikeCommand(string text) =>
        text.Contains("&E:", StringComparison.Ordinal) || text.Contains("&T:", StringComparison.Ordinal);

    /// <summary>客户端 ImperialChatCodec.encodeNumber：十进制每位数 0..9 映射为 a..j。</summary>
    /// <param name="value">非负整数（城池节点编号）。</param>
    /// <returns>小写 a..j 编码串。</returns>
    public static string EncodeNumber(int value)
    {
        string digits = Math.Max(0, value).ToString(CultureInfo.InvariantCulture);
        StringBuilder builder = new(digits.Length);
        foreach (char ch in digits)
        {
            if (ch is >= '0' and <= '9')
                builder.Append((char)('a' + (ch - '0')));
            else
                builder.Append(ch);
        }
        return builder.ToString();
    }

    /// <summary>客户端 ImperialChatCodec.decodeNumber：a..j/A..J 映射 0..9，数字字符保持 0..9，混合允许。</summary>
    /// <param name="encoded">编码串。</param>
    /// <returns>非负整数；空串、非法字符或溢出返回 0。</returns>
    public static int DecodeNumber(string encoded)
    {
        if (string.IsNullOrEmpty(encoded) || encoded.Length > 9)
            return 0;
        long value = 0;
        foreach (char raw in encoded)
        {
            char ch = char.ToLowerInvariant(raw);
            int digit;
            if (ch is >= 'a' and <= 'j')
                digit = ch - 'a';
            else if (ch is >= '0' and <= '9')
                digit = ch - '0';
            else
                return 0;
            value = value * 10 + digit;
            if (value > int.MaxValue)
                return 0;
        }
        return (int)value;
    }

    /// <summary>指令中文名（服务端日志/诊断）。</summary>
    /// <param name="type">ImperialCommandType 1..3。</param>
    /// <returns>中文指令名。</returns>
    public static string CommandName(int type) => type switch
    {
        CommandShout => "防守喊话",
        CommandRally => "进攻集结",
        CommandCancelRally => "取消集结",
        _ => "未知指令"
    };

    /// <summary>
    /// 严格解析客户端 sendCommandChat 的三条模板之一：文本须与配置城池 nodeName、节点编号编码完全一致；
    /// 节点须存在于 ImperiumMapConfig、canOccupy=1（可派兵争夺）且 nodeName 非空。
    /// 不支持任意自定义文本或修改后的模板，未通过返回 false。
    /// </summary>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="text">聊天文本原文。</param>
    /// <param name="command">解析结果。</param>
    /// <returns>是否为合法客户端模板指令。</returns>
    public static bool TryParse(GameConfig config, string text, out Command command)
    {
        command = default;
        if (string.IsNullOrEmpty(text) || text.Length > MaxCommandLength || text.Any(char.IsControl))
            return false;
        Match match;
        int type;
        if (text.StartsWith("严阵以待，全体守卫", StringComparison.Ordinal))
        {
            match = ShoutPattern.Match(text);
            type = CommandShout;
        }
        else if (text.StartsWith("全军出击，全体进攻", StringComparison.Ordinal))
        {
            match = RallyPattern.Match(text);
            type = CommandRally;
        }
        else if (text.StartsWith("全军待命，军令有变，取消", StringComparison.Ordinal))
        {
            match = CancelPattern.Match(text);
            type = CommandCancelRally;
        }
        else
        {
            return false;
        }
        if (!match.Success)
            return false;
        string encoded = match.Groups[1].Value;
        string nodeName = match.Groups[2].Value;
        if (type != CommandCancelRally)
        {
            string linked = match.Groups[3].Value;
            if (!string.Equals(encoded, linked, StringComparison.Ordinal))
                return false;
        }
        int nodeId = DecodeNumber(encoded);
        if (nodeId <= 0)
            return false;
        // 仅接受客户端 encodeNumber 的小写 a..j 形态或等价十进制（客户端正则同时接受），拒绝混合/大写变体。
        if (!string.Equals(encoded, EncodeNumber(nodeId), StringComparison.Ordinal) &&
            !string.Equals(encoded, nodeId.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal))
            return false;
        if (!TryGetNodeName(config, nodeId, out string configuredName) ||
            !string.Equals(nodeName, configuredName, StringComparison.Ordinal))
            return false;
        command = new Command(nodeId, type, configuredName);
        return true;
    }

    /// <summary>客户端 sendCommandChat 预期文本（用于诊断/测试断言，服务端不重写广播原文）。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="nodeId">城池节点编号。</param>
    /// <param name="type">ImperialCommandType 1..3。</param>
    /// <param name="text">生成的完整指令文本。</param>
    /// <returns>节点合法且类型有效时为 true。</returns>
    public static bool TryBuildText(GameConfig config, int nodeId, int type, out string text)
    {
        text = "";
        if (type is < CommandShout or > CommandCancelRally || !TryGetNodeName(config, nodeId, out string nodeName))
            return false;
        string command = $"16,{EncodeNumber(nodeId)},{type}";
        string link = $"{LinkPrefix}{command}&T:【{nodeName}】|";
        string jump = $"{LinkPrefix}{command}&T:立即前往|";
        text = type switch
        {
            CommandCancelRally => $"全军待命，军令有变，取消{link}的集结军令！",
            CommandRally => $"全军出击，全体进攻{link}，夺取归属权！{jump}",
            _ => $"严阵以待，全体守卫{link}，以防敌军偷袭！{jump}"
        };
        return true;
    }

    /// <summary>读取可派兵争夺城池（ImperiumMapConfig.nodeId 存在、canOccupy=1、nodeName 非空）的配置名称。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="nodeId">城池节点编号。</param>
    /// <param name="nodeName">配置节点名。</param>
    /// <returns>节点存在且可作为集结目标时为 true。</returns>
    public static bool TryGetNodeName(GameConfig config, int nodeId, out string nodeName)
    {
        nodeName = "";
        if (nodeId <= 0 ||
            !config.Table("ImperiumMapConfig").TryGetProperty(
                nodeId.ToString(CultureInfo.InvariantCulture), out JsonElement row) ||
            row.ValueKind != JsonValueKind.Object)
            return false;
        if (row.TryGetProperty("nodeId", out JsonElement configuredId) &&
            (!configuredId.TryGetInt32(out int parsedId) || parsedId != nodeId))
            return false;
        int canOccupy = row.TryGetProperty("canOccupy", out JsonElement occupy) && occupy.TryGetInt32(out int parsedOccupy)
            ? parsedOccupy : 0;
        if (canOccupy != 1)
            return false;
        if (!row.TryGetProperty("nodeName", out JsonElement nameValue) || nameValue.ValueKind != JsonValueKind.String)
            return false;
        string name = (nameValue.GetString() ?? "").Trim();
        if (name.Length is < 1 or > 40)
            return false;
        nodeName = name;
        return true;
    }

    /// <summary>只读诊断：客户端模板指令规则、权限与支持类型。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>可序列化诊断对象。</returns>
    public static object Status(GameConfig config)
    {
        List<object> samples = [];
        foreach (int nodeId in new[] { 1001, 1202, 1303 })
        {
            foreach (int type in new[] { CommandShout, CommandRally, CommandCancelRally })
            {
                if (!TryBuildText(config, nodeId, type, out string text))
                    continue;
                bool parsed = TryParse(config, text, out Command parsedCommand);
                samples.Add(new
                {
                    nodeId, type, name = CommandName(type), parsed,
                    parsedNodeId = parsed ? parsedCommand.NodeId : 0,
                    parsedType = parsed ? parsedCommand.Type : 0,
                    length = text.Length, text
                });
            }
        }
        return new
        {
            implemented = true,
            linkEnum = new { imperialCityJump = ChatLinkImperialCityJump, prefix = LinkPrefix, tail = "&T:" },
            commandTypes = new Dictionary<string, int>
            {
                ["SHOUT"] = CommandShout,
                ["RALLY"] = CommandRally,
                ["CANCEL_RALLY"] = CommandCancelRally
            },
            numberCodec = "客户端 ImperialChatCodec.encodeNumber：0..9 ↔ a..j；decodeNumber 支持 a..j/A..J/0..9；服务端仅接受小写 a..j canonical 或等价十进制，拒绝混合/大写变体",
            templates = new
            {
                shout = "严阵以待，全体守卫|U:&C:0x17ea30&E:16,<enc>,1&T:【<nodeName>】|，以防敌军偷袭！|U:&C:0x17ea30&E:16,<enc>,1&T:立即前往|",
                rally = "全军出击，全体进攻|U:&C:0x17ea30&E:16,<enc>,2&T:【<nodeName>】|，夺取归属权！|U:&C:0x17ea30&E:16,<enc>,2&T:立即前往|",
                cancel = "全军待命，军令有变，取消|U:&C:0x17ea30&E:16,<enc>,3&T:【<nodeName>】|的集结军令！"
            },
            nodeRule = "目标 nodeId 必须存在于 ImperiumMapConfig、canOccupy=1（可派兵争夺城池）且 nodeName 与配置完全一致（1..40 字符）",
            permissionRule = "仅皇图霸业当前赛季已结盟且职位为国王(1)/总指挥(2)/藩王(3)/副指挥(4)（ImperiumAppointHelper.IsCommander）可发布；失败提示与客户端一致「只有【国王】【藩王】【总指挥】【副指挥】可以进行喊话/集结。」",
            broadcastRule = "与联盟频道普通文本同路径：C30/1 提交成功后 S30/1 仅广播给同一联盟（AllianceCodeOf 相同）的在线准确所有者（含发送者回显），文本保持客户端模板原样，客户端 ChatSys 进入 channel=15 后由 ImperialSys.onCampChatMessage 正则解析并更新 rallyAttackNodeId/defenseNodeId/shoutOutRecords",
            samples
        };
    }
}
