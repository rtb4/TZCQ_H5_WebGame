using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 公共副本/地图BOSS的“归属次数”真实数据源。
/// 客户端 BossRewardTimesData 固定为 [type, count, countTime] 三个 int，
/// countTime 是下一次恢复的绝对秒；传零时客户端 timeDiff 得到约 -1.79e9 秒，
/// fmtBySec 的补零规则会把负号拼成前缀，界面出现 0-499356:0-29:0-12 这种乱码。
/// 这里按 BossRewardConfig 的 auto（恢复间隔秒）与 autoLimit（上限）给出真实次数与恢复时刻。
/// </summary>
internal static class BossRewardTimesHelper
{
    private const string CountPrefix = "boss-times:";
    private const string AtPrefix = "boss-times-at:";

    /// <summary>在角色候选上结算自动恢复并落盘，返回可原样编码的归属次数行。</summary>
    /// <param name="role">角色候选或已发布快照。</param>
    /// <param name="config">固定配置。</param>
    /// <param name="writeBack">是否把结算结果写回角色计数；通知差分内只读展示时为假。</param>
    public static List<(int Type, int Count, int CountTime)> Apply(RoleInfo role, GameConfig config,
        bool writeBack = true)
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        List<(int Type, int Count, int CountTime)> rows = [];
        foreach (JsonProperty property in config.Table("BossRewardConfig").EnumerateObject())
        {
            if (!int.TryParse(property.Name, out int type)) continue;
            int auto = CombatEffectHelper.Number(property.Value, "auto");
            int limit = CombatEffectHelper.Number(property.Value, "autoLimit");
            if (limit <= 0)
            {
                int daily = CombatEffectHelper.Number(property.Value, "daily");
                limit = daily > 0 ? daily : CombatEffectHelper.Number(property.Value, "dailyMax");
            }
            string countKey = CountPrefix + type;
            string atKey = AtPrefix + type;
            int count = role.Game.Counters.GetValueOrDefault(countKey, limit);
            int at = role.Game.Counters.GetValueOrDefault(atKey, 0);
            if (count > limit) count = limit;
            if (auto > 0)
            {
                if (at <= 0 || count >= limit) at = checked((int)(now + Math.Max(60, auto)));
                while (count < limit && at > 0 && now >= at)
                {
                    count++;
                    at += auto;
                }
                if (count >= limit) at = checked((int)(now + Math.Max(60, auto)));
            }
            else if (at <= now)
            {
                // 每日型没有自动恢复，用次日零点附近的时刻占位，避免再次出现负时间。
                at = checked((int)(now + 86400));
            }
            // 只读展示场景不写回权威快照，避免通知线程改写已发布数据。
            if (writeBack)
            {
                role.Game.Counters[countKey] = count;
                role.Game.Counters[atKey] = at;
            }
            rows.Add((type, count, at));
        }
        return rows;
    }

    /// <summary>原生 1/92：先一个条数，再逐条 type/count/countTime。</summary>
    public static byte[] ListBody(IReadOnlyList<(int Type, int Count, int CountTime)> rows)
    {
        int[] values = new int[1 + rows.Count * 3];
        values[0] = rows.Count;
        for (int index = 0; index < rows.Count; index++)
        {
            values[1 + index * 3] = rows[index].Type;
            values[2 + index * 3] = rows[index].Count;
            values[3 + index * 3] = rows[index].CountTime;
        }
        byte[] body = new byte[values.Length * 4];
        for (int index = 0; index < values.Length; index++)
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(index * 4), values[index]);
        return body;
    }
}
