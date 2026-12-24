using System.Security.Cryptography;

namespace WebGame.Server;

/// <summary>行会宝库一条已抽记录（S37/60 TreasuryRewardData：int itemId, string name, int count）。</summary>
internal sealed class GuildTreasuryRecord
{
    public int ItemId;
    public string Name = "";
    public int Count;
    /// <summary>抽取角色标识，仅用于角色事务失败回滚匹配，不参与 S37/60 编码。</summary>
    public long ActorId;

    public GuildTreasuryRecord Clone() => new() { ItemId = ItemId, Name = Name, Count = Count, ActorId = ActorId };
}

/// <summary>
/// 行会宝库本周状态（GuildTreasuryStore）：按行会编号隔离保存当周已抽记录与已抽次数 treasuryTimes。
/// 对齐客户端 GuildTreasuryPanel（模块 722823）/GuildTreasuryItem（模块 137021）/Guild.postTreasureData(S37/60)/
/// postTreasuryTimes(S37/61)：每次抽取从当前奖池（GuildTreasuryHelper.SelectPool）未抽出的奖励中按 rate 权重随机一项，
/// 记录 itemId/name(抽中者角色名)/count 追加并 treasuryTimes+1；消耗 2^treasuryTimes 个宝库密卷在角色事务内完成，
/// 事务失败时调用 RollbackDraw 回滚预占。记录仅保存在本进程内存，服务重启后清空；
/// 周键（UTC+8 周一 yyyyMMdd）变化或首次访问时按新周清零（对齐 HelpInfoConfig[90] 行会宝库每周一 0:00 清空）。
/// </summary>
internal static class GuildTreasuryStore
{
    private sealed class GuildTreasuryState
    {
        public string WeekKey = "";
        public int Times;
        public List<GuildTreasuryRecord> Records = [];
    }

    private static readonly object Sync = new();
    private static readonly Dictionary<long, GuildTreasuryState> ByGuild = new();

    private static GuildTreasuryState StateLocked(long guildId, string weekKey)
    {
        if (!ByGuild.TryGetValue(guildId, out GuildTreasuryState? state))
        {
            state = new GuildTreasuryState { WeekKey = weekKey };
            ByGuild[guildId] = state;
            return state;
        }
        if (!string.Equals(state.WeekKey, weekKey, StringComparison.Ordinal))
        {
            state.WeekKey = weekKey;
            state.Times = 0;
            state.Records.Clear();
        }
        return state;
    }

    /// <summary>读取指定行会当前业务周快照（记录旧→新，按客户端列表追加顺序）与已抽次数；跨周自动清零。</summary>
    public static (GuildTreasuryRecord[] Records, int Times) Snapshot(long guildId, string weekKey)
    {
        lock (Sync)
        {
            GuildTreasuryState state = StateLocked(guildId, weekKey);
            return (state.Records.Select(record => record.Clone()).ToArray(), state.Times);
        }
    }

    /// <summary>
    /// 在行会锁内预选一项未抽出的奖池奖励并写入记录、treasuryTimes+1。
    /// 返回 false 时 error 为拒绝文案；成功后须在角色事务中扣除 cost 个宝库密卷并发放 picked 奖励，
    /// 事务失败时调用 RollbackDraw 回滚本次预占。
    /// </summary>
    public static bool TryDraw(long guildId, string weekKey, GuildTreasuryHelper.Pool pool, long actorId,
        string actorName, out GuildTreasuryHelper.PoolItem picked, out int costTimes, out long cost, out string error)
    {
        picked = default;
        costTimes = 0;
        cost = 0;
        error = "";
        lock (Sync)
        {
            GuildTreasuryState state = StateLocked(guildId, weekKey);
            int poolSize = pool.Items.Length;
            if (state.Records.Count >= poolSize || state.Times >= poolSize)
            {
                error = "本周行会宝库奖励已被抽取完毕。";
                return false;
            }
            HashSet<int> used = [.. state.Records.Select(record => record.ItemId)];
            GuildTreasuryHelper.PoolItem[] remaining = pool.Items.Where(item => !used.Contains(item.Id)).ToArray();
            if (remaining.Length == 0)
            {
                error = "本周行会宝库奖励已被抽取完毕。";
                return false;
            }
            int totalRate = remaining.Sum(item => Math.Max(0, item.Rate));
            GuildTreasuryHelper.PoolItem chosen;
            if (totalRate <= 0)
            {
                chosen = remaining[RandomNumberGenerator.GetInt32(remaining.Length)];
            }
            else
            {
                int roll = RandomNumberGenerator.GetInt32(totalRate);
                int acc = 0;
                chosen = remaining[^1];
                foreach (GuildTreasuryHelper.PoolItem item in remaining)
                {
                    acc += Math.Max(0, item.Rate);
                    if (roll < acc)
                    {
                        chosen = item;
                        break;
                    }
                }
            }
            int times = state.Times;
            if (times >= 31)
            {
                error = "行会宝库抽取次数超出范围。";
                return false;
            }
            long computedCost = 1L << times;
            state.Times = times + 1;
            state.Records.Add(new GuildTreasuryRecord
            {
                ItemId = chosen.Id, Name = actorName, Count = chosen.Count, ActorId = actorId
            });
            picked = chosen;
            costTimes = times;
            cost = computedCost;
            return true;
        }
    }

    /// <summary>角色事务失败时回滚最近一次由该角色预占的抽取记录（同时 treasuryTimes-1）。</summary>
    public static void RollbackDraw(long guildId, string weekKey, long actorId, int itemId)
    {
        lock (Sync)
        {
            if (!ByGuild.TryGetValue(guildId, out GuildTreasuryState? state) ||
                !string.Equals(state.WeekKey, weekKey, StringComparison.Ordinal))
                return;
            int index = state.Records.FindLastIndex(record => record.ActorId == actorId && record.ItemId == itemId);
            if (index < 0)
                return;
            state.Records.RemoveAt(index);
            state.Times = Math.Max(0, state.Times - 1);
        }
    }

    /// <summary>清理指定行会的宝库状态（创建行会复用旧编号、解散行会时调用）。</summary>
    public static void Clear(long guildId)
    {
        lock (Sync)
            ByGuild.Remove(guildId);
    }

    /// <summary>诊断摘要：指定行会当前业务周的周键、已抽次数与记录数（跨周访问会触发清零）。</summary>
    public static (string WeekKey, int Times, int Records, string[] ItemSummary) Summary(long guildId, string weekKey)
    {
        lock (Sync)
        {
            GuildTreasuryState state = StateLocked(guildId, weekKey);
            return (state.WeekKey, state.Times, state.Records.Count,
                state.Records.Select(record => $"{record.ItemId}x{record.Count}:{record.Name}").ToArray());
        }
    }
}
