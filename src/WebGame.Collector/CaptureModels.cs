using System.Text.Json;

namespace WebGame.Collector;

/// <summary>关联一个标签页、调试会话和 HTTP 请求的采集状态。</summary>
internal sealed class RequestCapture
{
    public required string TabId { get; init; }
    public required string SessionId { get; init; }
    public required string RequestId { get; init; }
    public required JsonElement Request { get; init; }
    public required bool Captured { get; init; }
    public DateTimeOffset StartedAt { get; } = DateTimeOffset.UtcNow;
    public JsonElement? Response { get; set; }
    public string ResourceType { get; set; } = "";
}

/// <summary>为协议中的可选字段提供明确的缺省值。</summary>
internal static class JsonFields
{
    /// <summary>读取可选字符串，不把缺失字段误认为解析错误。</summary>
    public static string Text(JsonElement value, string name, string fallback = "")
    {
        return value.TryGetProperty(name, out JsonElement field) && field.ValueKind == JsonValueKind.String
            ? field.GetString() ?? fallback : fallback;
    }

    /// <summary>读取可选布尔值。</summary>
    public static bool Flag(JsonElement value, string name)
    {
        return value.TryGetProperty(name, out JsonElement field) && field.ValueKind == JsonValueKind.True;
    }

    /// <summary>读取可选数字，保留协议可能返回的小数。</summary>
    public static double Number(JsonElement value, string name)
    {
        return value.TryGetProperty(name, out JsonElement field) &&
            field.ValueKind == JsonValueKind.Number && field.TryGetDouble(out double number)
            ? number : 0;
    }
}
