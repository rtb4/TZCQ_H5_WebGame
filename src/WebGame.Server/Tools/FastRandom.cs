using System.Security.Cryptography;

namespace WebGame.Server;

/// <summary>
/// 每个线程独立播种的 xoshiro256** 伪随机数生成器，适用于游戏概率，不用于安全密钥。
/// </summary>
internal static class FastRandom
{
    // 工作线程独占状态，避免掉落高频抽样争用共享锁。
    [ThreadStatic]
    private static State? threadState;

    /// <summary>获取当前线程的随机状态，首次使用时由系统加密随机源播种。</summary>
    /// <returns>当前线程独占的随机状态。</returns>
    private static State Current()
    {
        return threadState ??= new State();
    }

    /// <summary>获取[0,1)范围内的随机小数。</summary>
    /// <returns>均匀分布的随机小数。</returns>
    public static double NextDouble() =>
        (Current().NextUInt64() >> 11) * (1.0 / 9007199254740992.0);

    /// <summary>获取闭区间内的随机整数。</summary>
    /// <param name="minInclusive">最小值。</param>
    /// <param name="maxInclusive">最大值。</param>
    /// <returns>闭区间内的随机整数。</returns>
    public static int GetRandomInt(int minInclusive, int maxInclusive)
    {
        if (maxInclusive < minInclusive)
            throw new ArgumentOutOfRangeException(nameof(maxInclusive), "最大值不能小于最小值。");
        if (minInclusive == maxInclusive)
            return minInclusive;
        ulong span = (ulong)((long)maxInclusive - minInclusive + 1L);
        ulong threshold = unchecked((0UL - span) % span);
        State state = Current();
        ulong value;
        do
        {
            value = state.NextUInt64();
        } while (value < threshold);
        return (int)((long)minInclusive + (long)(value % span));
    }

    /// <summary>保存当前线程的四字xoshiro256**状态。</summary>
    private sealed class State
    {
        private ulong s0;
        private ulong s1;
        private ulong s2;
        private ulong s3;

        /// <summary>使用系统随机源初始化状态，拒绝全零状态。</summary>
        public State()
        {
            byte[] seed = new byte[32];
            using RandomNumberGenerator source = RandomNumberGenerator.Create();
            do
            {
                source.GetBytes(seed);
                s0 = BitConverter.ToUInt64(seed, 0);
                s1 = BitConverter.ToUInt64(seed, 8);
                s2 = BitConverter.ToUInt64(seed, 16);
                s3 = BitConverter.ToUInt64(seed, 24);
            } while ((s0 | s1 | s2 | s3) == 0);
        }

        /// <summary>推进状态并取得下一个64位随机值。</summary>
        /// <returns>随机64位整数。</returns>
        public ulong NextUInt64()
        {
            unchecked
            {
                ulong result = RotateLeft(s1 * 5, 7) * 9;
                ulong t = s1 << 17;
                s2 ^= s0;
                s3 ^= s1;
                s1 ^= s2;
                s0 ^= s3;
                s2 ^= t;
                s3 = RotateLeft(s3, 45);
                return result;
            }
        }

        /// <summary>执行64位左循环移位。</summary>
        /// <param name="value">待移位值。</param><param name="bits">移位位数。</param>
        /// <returns>循环移位结果。</returns>
        private static ulong RotateLeft(ulong value, int bits) =>
            (value << bits) | (value >> (64 - bits));
    }
}
