using Google.Protobuf;
using System.Text;

namespace WebGame.Server;

/// <summary>首阶段协议的显式 Protobuf 字段读写，与 Data/Protocol/stage1.proto 对照。</summary>
internal static class PacketHelper
{
    /// <summary>解析请求字段并保留wire类型；只有描述符明确声明的字段可重复。</summary>
    /// <param name="body">完整请求正文。</param><param name="repeatedFields">允许重复的字段号，省略时全部按标量校验。</param>
    /// <returns>按字段号索引的标量、嵌套字节或完整重复项列表。</returns>
    public static Dictionary<int, object> Read(byte[] body, HashSet<int>? repeatedFields = null)
    {
        CodedInputStream input = new(body);
        Dictionary<int, object> fields = [];
        // 重复标量仍拒绝；回收物品等repeated字段必须逐项保留，不能覆盖后只验证末项。
        while (!input.IsAtEnd)
        {
            uint tag = input.ReadTag();
            if (tag == 0)
                throw new InvalidDataException("Protobuf 标签无效。");
            int field = (int)(tag >> 3);
            object value;
            switch (tag & 7)
            {
                case 0: value = input.ReadInt64(); break;
                case 1: value = input.ReadDouble(); break;
                case 2: value = input.ReadBytes().ToByteArray(); break;
                case 5: value = input.ReadFixed32(); break;
                default: throw new InvalidDataException("首阶段请求包含不支持的 wire 类型。");
            }
            if (repeatedFields?.Contains(field) == true)
            {
                if (!fields.TryGetValue(field, out object? existing))
                    fields[field] = existing = new List<object>();
                List<object> values = (List<object>)existing;
                if (values.Count >= 200)
                    throw new InvalidDataException("请求重复项超过当前背包处理上限。");
                values.Add(value);
            }
            else if (!fields.TryAdd(field, value))
                throw new InvalidDataException("请求包含重复标量字段。");
        }
        return fields;
    }

    /// <summary>读取有符号整数，必需字段缺失或类型不符时拒绝请求。</summary>
    /// <param name="fields">已解析字段。</param><param name="field">字段号。</param>
    /// <param name="fallback">可选字段缺失默认值。</param><param name="required">是否必需。</param>
    /// <returns>范围内的 int32。</returns>
    public static int Int(Dictionary<int, object> fields, int field, int fallback = 0, bool required = false)
    {
        if (!fields.TryGetValue(field, out object? value))
            return required ? throw new InvalidDataException("请求缺少必需整数。") : fallback;
        return value is long number && number >= int.MinValue && number <= int.MaxValue
            ? (int)number : throw new InvalidDataException("整数字段类型或范围错误。");
    }

    /// <summary>读取协议中的 double，拒绝无穷大和非数值。</summary>
    /// <param name="fields">已解析字段。</param><param name="field">字段号。</param>
    /// <param name="required">是否必需。</param><returns>有限的双精度数值。</returns>
    public static double Double(Dictionary<int, object> fields, int field, bool required = true)
    {
        if (!fields.TryGetValue(field, out object? value))
            return required ? throw new InvalidDataException("请求缺少必需数值。") : 0;
        return value is double number && double.IsFinite(number)
            ? number : throw new InvalidDataException("数值字段类型错误。");
    }

    /// <summary>读取严格 UTF8 字符串，字段长度超过首阶段输入上限时拒绝。</summary>
    /// <param name="fields">已解析字段。</param><param name="field">字段号。</param>
    /// <param name="required">是否必需。</param><returns>有效 UTF8 文本。</returns>
    public static string Text(Dictionary<int, object> fields, int field, bool required = false)
    {
        if (!fields.TryGetValue(field, out object? value))
            return required ? throw new InvalidDataException("请求缺少必需文本。") : "";
        if (value is not byte[] bytes || bytes.Length > 2048)
            throw new InvalidDataException("文本字段类型或长度错误。");
        return new UTF8Encoding(false, true).GetString(bytes);
    }

    /// <summary>读取嵌套消息，保留必需字段检查。</summary>
    /// <param name="fields">已解析字段。</param><param name="field">必需嵌套字段号。</param>
    /// <returns>独立解析的嵌套字段。</returns>
    public static Dictionary<int, object> Nested(Dictionary<int, object> fields, int field)
    {
        return fields.TryGetValue(field, out object? value) && value is byte[] bytes
            ? Read(bytes) : throw new InvalidDataException("请求缺少必需嵌套消息。");
    }

    /// <summary>在内存中编码一条明确字段定义的消息。</summary>
    /// <param name="write">依次写入协议字段的委托。</param><returns>完整消息正文。</returns>
    public static byte[] Write(Action<CodedOutputStream> write)
    {
        using MemoryStream stream = new();
        using CodedOutputStream output = new(stream, true);
        write(output);
        output.Flush();
        return stream.ToArray();
    }

    /// <summary>写入指定字段的 int32。</summary>
    /// <param name="output">当前正文。</param><param name="field">字段号。</param>
    /// <param name="value">整数值；零值也显式保留。</param>
    public static void Int(CodedOutputStream output, int field, int value)
    {
        output.WriteTag(field, WireFormat.WireType.Varint);
        output.WriteInt32(value);
    }

    /// <summary>写入指定字段的 double，保留原客户端 wire fixed64 类型。</summary>
    /// <param name="output">当前正文。</param><param name="field">字段号。</param>
    /// <param name="value">双精度值。</param>
    public static void Double(CodedOutputStream output, int field, double value)
    {
        output.WriteTag(field, WireFormat.WireType.Fixed64);
        output.WriteDouble(value);
    }

    /// <summary>写入指定字段的字符串。</summary>
    /// <param name="output">当前正文。</param><param name="field">字段号。</param>
    /// <param name="value">UTF8 文本；空文本也保留。</param>
    public static void Text(CodedOutputStream output, int field, string value)
    {
        output.WriteTag(field, WireFormat.WireType.LengthDelimited);
        output.WriteString(value);
    }

    /// <summary>写入指定字段的嵌套消息或 repeated 中的一项。</summary>
    /// <param name="output">当前正文。</param><param name="field">字段号。</param>
    /// <param name="body">已经编码的嵌套消息。</param>
    public static void Nested(CodedOutputStream output, int field, byte[] body)
    {
        output.WriteTag(field, WireFormat.WireType.LengthDelimited);
        output.WriteBytes(ByteString.CopyFrom(body));
    }

    /// <summary>写入具有明确业务含义的单个返回码。</summary>
    /// <param name="result">字段一的返回码。</param><returns>明确保留零值的正文。</returns>
    public static byte[] Result(int result) => Write(output => Int(output, 1, result));

    /// <summary>编码坐标结构。</summary>
    /// <param name="x">横坐标。</param><param name="y">纵坐标。</param><returns>posInfoProto 正文。</returns>
    public static byte[] Position(int x, int y) => Write(output =>
    {
        Int(output, 1, x);
        Int(output, 2, y);
    });
}
