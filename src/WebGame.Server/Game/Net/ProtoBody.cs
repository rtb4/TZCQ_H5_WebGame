namespace WebGame.Server;

/// <summary>手写 protobuf 包体的最小读写助手，供未生成 message 类的自定义协议使用。</summary>
/// <remarks>
/// 本项目多数协议用 protoc 生成的类型收发；少数消息（27/101、55/1、55/2、55/4）只在客户端
/// bundle 里有定义、没有可用的 .proto，直接按已知字段号编码更省事。客户端这些消息是 proto2
/// 风格，required 字段缺一个就抛 ProtocolError，因此这里提供“总是写”的整数写入方法。
/// </remarks>
internal static class ProtoBody
{
    /// <summary>写一个总是出现的 int32 字段，值为零也写，满足客户端 required 判定。</summary>
    /// <param name="buffer">目标缓冲。</param><param name="field">字段号。</param><param name="value">整数值。</param>
    public static void WriteInt32(List<byte> buffer, int field, int value)
    {
        WriteVarint(buffer, (ulong)(field << 3));
        WriteVarint(buffer, unchecked((ulong)(long)value));
    }

    /// <summary>写一个布尔字段，proto3 线型为 varint 的 0/1。</summary>
    /// <param name="buffer">目标缓冲。</param><param name="field">字段号。</param><param name="value">布尔值。</param>
    public static void WriteBool(List<byte> buffer, int field, bool value) =>
        WriteInt32(buffer, field, value ? 1 : 0);

    /// <summary>写一个 double 字段，proto 线型 1 为小端 8 字节。</summary>
    /// <param name="buffer">目标缓冲。</param><param name="field">字段号。</param><param name="value">数值。</param>
    public static void WriteDouble(List<byte> buffer, int field, double value)
    {
        WriteVarint(buffer, (ulong)((field << 3) | 1));
        Span<byte> raw = stackalloc byte[8];
        System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(raw, BitConverter.DoubleToInt64Bits(value));
        buffer.AddRange(raw.ToArray());
    }

    /// <summary>写一个 UTF-8 字符串字段（长度前缀）。</summary>
    /// <param name="buffer">目标缓冲。</param><param name="field">字段号。</param><param name="value">字符串。</param>
    public static void WriteString(List<byte> buffer, int field, string value)
    {
        byte[] raw = System.Text.Encoding.UTF8.GetBytes(value ?? "");
        WriteVarint(buffer, (ulong)((field << 3) | 2));
        WriteVarint(buffer, (ulong)raw.Length);
        buffer.AddRange(raw);
    }

    /// <summary>写一个嵌套消息字段（长度前缀）。</summary>
    /// <param name="buffer">目标缓冲。</param><param name="field">字段号。</param><param name="body">子消息包体。</param>
    public static void WriteMessage(List<byte> buffer, int field, byte[] body)
    {
        WriteVarint(buffer, (ulong)((field << 3) | 2));
        WriteVarint(buffer, (ulong)body.Length);
        buffer.AddRange(body);
    }

    /// <summary>读取指定字段号的 varint 整数；字段缺席返回 0。</summary>
    /// <param name="body">原始包体。</param><param name="field">目标字段号。</param>
    /// <returns>字段值，非法包体按缺席处理。</returns>
    public static int ReadInt32(byte[] body, int field)
    {
        int offset = 0;
        while (offset < body.Length)
        {
            ulong tag = ReadVarint(body, ref offset, out bool ok);
            if (!ok)
                return 0;
            int current = (int)(tag >> 3);
            int wire = (int)(tag & 7);
            if (wire == 0)
            {
                ulong value = ReadVarint(body, ref offset, out ok);
                if (!ok)
                    return 0;
                if (current == field)
                    return unchecked((int)value);
            }
            else if (!Skip(body, ref offset, wire))
                return 0;
        }
        return 0;
    }

    /// <summary>读取指定字段号的重复 int32，同时兼容非打包与打包两种线格式。</summary>
    /// <param name="body">原始包体。</param><param name="field">目标字段号。</param>
    /// <returns>按出现顺序排列的数值；非法包体按已读到的部分返回。</returns>
    public static int[] ReadRepeatedInt32(byte[] body, int field)
    {
        List<int> values = [];
        int offset = 0;
        while (offset < body.Length)
        {
            ulong tag = ReadVarint(body, ref offset, out bool ok);
            if (!ok)
                return [.. values];
            int current = (int)(tag >> 3);
            int wire = (int)(tag & 7);
            if (wire == 0)
            {
                ulong value = ReadVarint(body, ref offset, out ok);
                if (!ok)
                    return [.. values];
                if (current == field)
                    values.Add(unchecked((int)value));
            }
            else if (wire == 2 && current == field)
            {
                ulong length = ReadVarint(body, ref offset, out ok);
                if (!ok || length > int.MaxValue)
                    return [.. values];
                int end = offset + (int)length;
                while (offset < end)
                {
                    ulong value = ReadVarint(body, ref offset, out ok);
                    if (!ok)
                        return [.. values];
                    values.Add(unchecked((int)value));
                }
                offset = end;
            }
            else if (!Skip(body, ref offset, wire))
                return [.. values];
        }
        return [.. values];
    }

    /// <summary>读取指定字段号的重复 double（wire=1）或整型，兼容 uid 用 double 编码的包体。</summary>
    /// <param name="body">原始包体。</param><param name="field">目标字段号。</param>
    /// <returns>按出现顺序排列的数值；非法包体按已读到的部分返回。</returns>
    public static double[] ReadRepeatedDouble(byte[] body, int field)
    {
        List<double> values = [];
        int offset = 0;
        while (offset < body.Length)
        {
            ulong tag = ReadVarint(body, ref offset, out bool ok);
            if (!ok)
                return [.. values];
            int current = (int)(tag >> 3);
            int wire = (int)(tag & 7);
            if (wire == 0)
            {
                ulong value = ReadVarint(body, ref offset, out ok);
                if (!ok)
                    return [.. values];
                if (current == field)
                    values.Add(unchecked((long)value));
            }
            else if (wire == 1)
            {
                if (offset + 8 > body.Length)
                    return [.. values];
                if (current == field)
                    values.Add(BitConverter.Int64BitsToDouble(
                        System.Buffers.Binary.BinaryPrimitives.ReadInt64LittleEndian(body.AsSpan(offset))));
                offset += 8;
            }
            else if (!Skip(body, ref offset, wire))
                return [.. values];
        }
        return [.. values];
    }

    /// <summary>写无符号变长整数。</summary>
    /// <param name="buffer">目标缓冲。</param><param name="value">待写数值。</param>
    public static void WriteVarint(List<byte> buffer, ulong value)
    {
        while (value >= 0x80)
        {
            buffer.Add((byte)(value | 0x80));
            value >>= 7;
        }
        buffer.Add((byte)value);
    }

    /// <summary>读无符号变长整数；越界时返回 0 并把 ok 置为 false。</summary>
    /// <param name="body">原始包体。</param><param name="offset">读取位置。</param><param name="ok">是否成功。</param>
    /// <returns>读到的数值。</returns>
    private static ulong ReadVarint(byte[] body, ref int offset, out bool ok)
    {
        ulong result = 0;
        int shift = 0;
        ok = false;
        while (offset < body.Length && shift < 64)
        {
            byte current = body[offset++];
            result |= (ulong)(current & 0x7F) << shift;
            if ((current & 0x80) == 0)
            {
                ok = true;
                return result;
            }
            shift += 7;
        }
        return 0;
    }

    /// <summary>跳过未使用字段，非法线型终止解析。</summary>
    /// <param name="body">原始包体。</param><param name="offset">读取位置。</param><param name="wire">线型。</param>
    /// <returns>跳过成功则为 true。</returns>
    private static bool Skip(byte[] body, ref int offset, int wire)
    {
        switch (wire)
        {
            case 1:
                offset += 8;
                return offset <= body.Length;
            case 2:
            {
                ulong length = ReadVarint(body, ref offset, out bool ok);
                if (!ok || length > int.MaxValue)
                    return false;
                offset += (int)length;
                return offset <= body.Length;
            }
            case 5:
                offset += 4;
                return offset <= body.Length;
            default:
                return false;
        }
    }
}
