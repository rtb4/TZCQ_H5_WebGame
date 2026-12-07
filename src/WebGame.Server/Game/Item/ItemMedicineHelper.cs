using System.Text.Json;

namespace WebGame.Server;

/// <summary>恢复已确认药品的说明效果，不把未恢复的Buff参数擅自解释成治疗公式。</summary>
internal static class ItemMedicineHelper
{
    /// <summary>按万年雪霜说明恢复HP和MP各50000，并在候选JSON记录共享1秒冷却，不扣物或发包。</summary>
    /// <param name="role">调用方独立持有的角色候选。</param><param name="config">固定客户端配置，用于核对效果引用。</param>
    /// <param name="entry">340001万年雪霜的真实ItemConfig。</param><param name="count">本轮仅允许每次一瓶。</param>
    /// <exception cref="GameplayException">未知药品、死亡、满血满蓝或配置不符时保留物品。</exception>
    public static void Use(RoleInfo role, GameConfig config, JsonElement entry, int count)
    {
        if (count != 1 || role.Hp <= 0)
            throw new GameplayException("药品每次只能使用一瓶，死亡后不能使用恢复药品。");
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (now < role.Game.MedicineCooldownUntil)
            throw new GameplayException("药品冷却中，请稍后使用。");
        if (entry.GetProperty("id").GetInt32() != 340001 ||
            entry.GetProperty("useType").GetInt32() != 27 ||
            !entry.TryGetProperty("useArg", out JsonElement effects) ||
            effects.ValueKind != JsonValueKind.Array || effects.GetArrayLength() != 1 ||
            effects[0].GetInt32() != 72000001 ||
            !config.Table("EffectsConfig").TryGetProperty("72000001", out _))
            throw new GameplayException("该药品的恢复效果尚未确认，物品已保留。");
        string description = entry.GetProperty("desc").GetString() ?? "";
        if (!description.Contains("50000", StringComparison.Ordinal) ||
            !description.Contains("HP/MP", StringComparison.Ordinal))
            throw new GameplayException("药品说明与已确认的恢复量不符，物品已保留。");
        if (role.Hp >= role.HpMax && role.Mp >= role.MpMax)
            throw new GameplayException("生命和魔法已经恢复，无需使用药品。");

        // 以明确文案为依据；EffectsConfig的b=4和次级Buff的c=300尚未确认，不套用猜测公式。
        role.Hp = Math.Min(role.HpMax, role.Hp + 50_000);
        role.Mp = Math.Min(role.MpMax, role.Mp + 50_000);
        // 绝对时间随扣药及恢复一起保存，进程重启不能清空尚未到期的共享冷却。
        role.Game.MedicineCooldownUntil = checked(now + 1000);
    }
}
