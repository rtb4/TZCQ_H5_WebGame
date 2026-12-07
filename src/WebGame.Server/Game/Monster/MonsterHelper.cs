using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>统一读取怪物模板的有效属性，不把高级怪物血量裁剪到角色的int范围。</summary>
internal static class MonsterHelper
{
    /// <summary>从模板中显式的最大生命属性构建十进制运行值，缺失或溢出时拒绝生成。</summary>
    /// <param name="config">固定客户端配置。</param><param name="monsterId">真实怪物模板号。</param>
    /// <returns>严格大于零、可转为协议double的生命上限。</returns>
    /// <exception cref="InvalidDataException">模板或生命属性无效。</exception>
    public static decimal MaximumHp(GameConfig config, int monsterId)
    {
        if (!config.Table("MonstersConfig").TryGetProperty(monsterId.ToString(CultureInfo.InvariantCulture),
                out JsonElement template) ||
            !template.TryGetProperty("attrs", out JsonElement attributes) ||
            attributes.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException($"怪物 {monsterId} 缺少属性配置。");
        decimal maximum = 0;
        foreach (JsonElement attribute in attributes.EnumerateArray())
        {
            if (attribute.GetProperty("type").GetInt32() != 2)
                continue;
            if (!attribute.TryGetProperty("value", out JsonElement value) ||
                value.ValueKind != JsonValueKind.Number || !value.TryGetDecimal(out decimal hp))
                throw new InvalidDataException($"怪物 {monsterId} 生命属性超出有效十进制范围。");
            try { maximum = checked(maximum + hp); }
            catch (OverflowException ex)
            {
                throw new InvalidDataException($"怪物 {monsterId} 生命属性合计溢出。", ex);
            }
        }
        if (maximum <= 0)
            throw new InvalidDataException($"怪物 {monsterId} 没有有效的正生命上限。");
        // 内部精确累计伤害；网络仍按固定客户端的double类型发送生命。
        return maximum;
    }
}
