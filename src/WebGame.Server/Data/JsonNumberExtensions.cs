using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// JsonElement 数值读取的安全封装。
/// </summary>
/// <remarks>
/// .NET 10 起 <c>JsonElement.TryGetInt32/TryGetInt64/TryGetDouble</c> 在目标节点是数组或对象时
/// 不再返回 false，而是抛 <see cref="InvalidOperationException"/>
/// （"requires an element of type 'Number', but the target element has type 'Array'"）。
/// 客户端配置里同一字段既可能是数字也可能是数组（如 SkillsConfig.args、ItemDescConfig.pos），
/// 旧代码大量使用 <c>x.TryGetInt32(out …)</c> 做“取不到就用缺省值”的判断，升级后一次抛错就让整包失败，
/// 表现为攻击无伤害、装备穿不上、礼包买不了等。
/// <para>
/// 因此全库统一改用本文件的 <c>TryInt32</c> 系列：先把非数字节点判掉，再做真实读取，
/// 语义回到“非数字一律 false”，不再有异常。
/// </para>
/// </remarks>
internal static class JsonNumberExtensions
{
    /// <summary>安全读取 32 位整数；节点不是数字（含数组、对象、null、字符串）时返回 false。</summary>
    /// <param name="element">目标节点。</param><param name="value">读出的数值。</param>
    /// <returns>成功读出时为真。</returns>
    public static bool TryInt32(this JsonElement element, out int value)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Number:
                return element.TryGetInt32(out value);
            // 部分配置把整数写成字符串，保持可用；数组/对象直接判失败。
            case JsonValueKind.String:
                return int.TryParse(element.GetString(), out value);
            default:
                value = 0;
                return false;
        }
    }

    /// <summary>安全读取 64 位整数；非数字节点返回 false。</summary>
    /// <param name="element">目标节点。</param><param name="value">读出的数值。</param>
    /// <returns>成功读出时为真。</returns>
    public static bool TryInt64(this JsonElement element, out long value)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Number:
                return element.TryGetInt64(out value);
            case JsonValueKind.String:
                return long.TryParse(element.GetString(), out value);
            default:
                value = 0;
                return false;
        }
    }

    /// <summary>安全读取浮点数；非数字节点返回 false。</summary>
    /// <param name="element">目标节点。</param><param name="value">读出的数值。</param>
    /// <returns>成功读出时为 true。</returns>
    public static bool TryDouble(this JsonElement element, out double value)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Number:
                return element.TryGetDouble(out value);
            case JsonValueKind.String:
                return double.TryParse(element.GetString(),
                    System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out value);
            default:
                value = 0;
                return false;
        }
    }
}
