using System.Text.Json;

namespace WebGame.Server;

/// <summary>天帝宝库（EmperorArmoryCC）的本服实现：累计充值换算、可领校验、奖励发放和协议编码。</summary>
internal static class HeavenTreasureHelper
{
    /// <summary>客户端 PackageID.Recharge，宝库两条协议都挂在27系。</summary>
    public const byte SystemId = 27;

    /// <summary>s2cHeavenTreasureInfo，同时承载“进入面板取状态”和“领奖后推送”。</summary>
    public const byte InfoMessage = 101;

    /// <summary>s2cHeavenTreasureResult，仅用于触发领奖展示窗口。</summary>
    public const byte ResultMessage = 105;

    /// <summary>HeavenTreasureConfig 的最大档位编号，用于存档校验与越界拒绝。</summary>
    public const int MaxTier = 45;

    /// <summary>客户端 ChongZhiBaseConfig.rechargeRatio，把“元”折算成厘的口径。</summary>
    public const int RechargeRatio = 1000;

    /// <summary>本服累计充值换算成客户端要求的厘单位。</summary>
    /// <remarks>
    /// 本服没有外部支付通道，充值事实只有两处：黄金抵扣购买写入 TotalCardAmount（真充卡），
    /// 道具充值卡写入 TotalItemAmount。RechargeHelper.Add 存的就是"元×rechargeRatio(1000)"，
    /// 与 HeavenTreasureConfig.recharge、客户端 toRMB(值/1000) 同口径，因此直接相加即可，
    /// 不能再乘任何系数，否则面板的"再充 N 元"会相差十倍。
    /// </remarks>
    /// <param name="role">待换算的权威角色。</param>
    /// <returns>不会溢出的累计额度，单位厘。</returns>
    public static int RechargeCnt(RoleInfo role)
    {
        RechargeInfo recharge = role.Game.Recharge;
        long milli = recharge.TotalCardAmount + recharge.TotalItemAmount;
        if (milli <= 0)
            return 0;
        return milli >= int.MaxValue ? int.MaxValue : checked((int)milli);
    }

    /// <summary>按档位编号读取配置行；不存在时返回 false 而不是抛异常。</summary>
    /// <param name="config">已加载的配置。</param><param name="index">档位编号。</param>
    /// <param name="row">命中的配置行。</param>
    /// <returns>档位存在则为 true。</returns>
    public static bool TryGetRow(GameConfig config, int index, out JsonElement row)
    {
        row = default;
        if (index is < 1 or > MaxTier)
            return false;
        JsonElement table = config.Table("HeavenTreasureConfig");
        return table.ValueKind == JsonValueKind.Object &&
            table.TryGetProperty(index.ToString(), out row) && row.ValueKind == JsonValueKind.Object;
    }

    /// <summary>校验并发放一档宝库奖励，领取事实与奖励在同一角色候选内保存。</summary>
    /// <param name="role">正在计算的候选角色。</param><param name="config">已加载的配置。</param>
    /// <param name="index">客户端请求的档位编号。</param>
    public static void Claim(RoleInfo role, GameConfig config, int index)
    {
        if (index <= 0)
            throw new GameplayException("天帝宝库缺失档位编号。");
        if (!TryGetRow(config, index, out JsonElement row))
            throw new GameplayException("天帝宝库不存在该档位。");
        HeavenTreasureStateInfo state = role.Game.HeavenTreasure;
        state.Claimed ??= [];
        if (state.Claimed.Contains(index))
            throw new GameplayException("该宝库奖励已经领取。");
        int need = row.GetProperty("recharge").GetInt32();
        if (RechargeCnt(role) < need)
            throw new GameplayException("累计充值未达到该宝库档位。");
        if (row.TryGetProperty("rewards", out JsonElement rewards) && rewards.ValueKind == JsonValueKind.Array)
            RewardHelper.Apply(role, config, RechargePurchaseHelper.ReadRewards(role, rewards));
        state.Claimed.Add(index);
    }

    /// <summary>解析 c2sHeavenTreasureReq：只有一个 int32 index 字段（tag 1，变长）。</summary>
    /// <param name="body">客户端原始包体。</param>
    /// <returns>档位编号，非法或缺失时为 0。</returns>
    public static int ReadIndex(byte[] body)
    {
        int offset = 0;
        int index = 0;
        while (offset < body.Length)
        {
            uint tag = ReadVarint(body, ref offset, out bool ok);
            if (!ok)
                return 0;
            int field = (int)(tag >> 3);
            int wire = (int)(tag & 7);
            if (wire == 0)
            {
                uint value = ReadVarint(body, ref offset, out ok);
                if (!ok)
                    return 0;
                if (field == 1)
                    index = unchecked((int)value);
            }
            else if (!Skip(body, ref offset, wire))
                return 0;
        }
        return index;
    }

    /// <summary>编码 s2cHeavenTreasureInfo；双倍档与开启时间必须显式下发，否则客户端拒收。</summary>
    /// <param name="role">提供已领档位与充值累计的权威角色。</param><param name="config">读取开服时间用。</param>
    /// <returns>可直接发送的包体。</returns>
    public static byte[] InfoBody(RoleInfo role, GameConfig config)
    {
        HeavenTreasureStateInfo state = role.Game.HeavenTreasure;
        List<byte> buffer = new(64);
        foreach (int index in (state.Claimed ?? []).OrderBy(value => value))
        {
            WriteTag(buffer, 1, 0);
            WriteVarint(buffer, (ulong)index);
        }
        WriteTag(buffer, 2, 0);
        WriteVarint(buffer, (ulong)Math.Max(0, state.DoubleValue));
        WriteTag(buffer, 3, 0);
        WriteVarint(buffer, (ulong)RechargeCnt(role));
        WriteTag(buffer, 4, 0);
        // openTime 只被帮助文本当作“活动结束时间”展示，这里给开服后30天，避免出现1970年。
        long open = state.OpenTime > 0
            ? state.OpenTime
            : config.ServerOpenTime.ToUnixTimeSeconds() + 30L * 24 * 3600;
        WriteVarint(buffer, (ulong)Math.Max(0, open));
        return [.. buffer];
    }

    /// <summary>编码 s2cHeavenTreasureResult，只带一个 index 字段。</summary>
    /// <param name="index">刚刚领取成功的档位编号。</param>
    /// <returns>可直接发送的包体。</returns>
    public static byte[] ResultBody(int index)
    {
        List<byte> buffer = new(8);
        WriteTag(buffer, 1, 0);
        WriteVarint(buffer, (ulong)Math.Max(0, index));
        return [.. buffer];
    }

    /// <summary>维护开服时间字段，使客户端帮助文本与倒计时使用真实开服日。</summary>
    /// <param name="role">目标角色。</param><param name="config">已加载的配置。</param>
    public static void EnsureOpenTime(RoleInfo role, GameConfig config)
    {
        HeavenTreasureStateInfo state = role.Game.HeavenTreasure;
        if (state.OpenTime <= 0)
            state.OpenTime = checked((int)config.ServerOpenTime.ToUnixTimeSeconds());
    }

    /// <summary>写 protobuf 键（字段号+线型）。</summary>
    private static void WriteTag(List<byte> buffer, int field, int wire) =>
        WriteVarint(buffer, (ulong)((field << 3) | wire));

    /// <summary>写无符号变长整数。</summary>
    private static void WriteVarint(List<byte> buffer, ulong value)
    {
        while (value >= 0x80)
        {
            buffer.Add((byte)(value | 0x80));
            value >>= 7;
        }
        buffer.Add((byte)value);
    }

    /// <summary>读变长整数；越界时返回 0 并把 ok 置为 false。</summary>
    private static uint ReadVarint(byte[] body, ref int offset, out bool ok)
    {
        uint result = 0;
        int shift = 0;
        ok = false;
        while (offset < body.Length && shift < 32)
        {
            byte current = body[offset++];
            result |= (uint)(current & 0x7F) << shift;
            if ((current & 0x80) == 0)
            {
                ok = true;
                return result;
            }
            shift += 7;
        }
        return 0;
    }

    /// <summary>跳过未使用字段，非法线型直接终止解析。</summary>
    private static bool Skip(byte[] body, ref int offset, int wire)
    {
        switch (wire)
        {
            case 1:
                offset += 8;
                return offset <= body.Length;
            case 2:
            {
                uint length = ReadVarint(body, ref offset, out bool ok);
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
