using System.Security.Cryptography;

namespace WebGame.Server;

/// <summary>行会红包中一名成员抢到的记录（S37/70 int id, double roleId, string name, int cnt）。</summary>
internal sealed class GuildRedBagTake
{
    public long RoleId;
    public string Name = "";
    public int Cnt;
}

/// <summary>行会红包本体（S37/69 id + GuildRedBagData：belongId/name/job/sex/subJob/taskId/totalNum/remainNum/endTime/totalMoney/isGot + records）。</summary>
internal sealed class GuildRedBagEntry
{
    public int Id;
    public long GuildId;
    public long BelongActorId;
    public string BelongName = "";
    public int Job;
    public int Sex;
    public int SubJob;
    public int TaskId;
    public int TotalNum;
    public int RemainNum;
    /// <summary>过期 Unix 秒；0 表示不过期（GuildConfig/GuildTaskConfig 未给出红包过期时长，沿用客户端 0=不过期判定）。</summary>
    public int EndTime;
    public int TotalMoney;
    /// <summary>红包货币（GuildTaskConfig.ybTotal：type 0 货币 / id 33 灵符）。</summary>
    public int CurrencyType;
    public int CurrencyId;
    public List<GuildRedBagTake> Records = [];

    public bool IsGotBy(long actorId) => Records.Any(record => record.RoleId == actorId);

    public int GotBy(long actorId) => Records.FirstOrDefault(record => record.RoleId == actorId)?.Cnt ?? 0;

    public int RemainingMoney => TotalMoney - Records.Sum(record => record.Cnt);

    public GuildRedBagEntry Clone() => new()
    {
        Id = Id,
        GuildId = GuildId,
        BelongActorId = BelongActorId,
        BelongName = BelongName,
        Job = Job,
        Sex = Sex,
        SubJob = SubJob,
        TaskId = TaskId,
        TotalNum = TotalNum,
        RemainNum = RemainNum,
        EndTime = EndTime,
        TotalMoney = TotalMoney,
        CurrencyType = CurrencyType,
        CurrencyId = CurrencyId,
        Records = Records.Select(record => new GuildRedBagTake
        {
            RoleId = record.RoleId, Name = record.Name, Cnt = record.Cnt
        }).ToList()
    };

    public GuildRedBagTake[] SnapshotRecords() => Records.Select(record => new GuildRedBagTake
    {
        RoleId = record.RoleId, Name = record.Name, Cnt = record.Cnt
    }).ToArray();
}

/// <summary>
/// 行会红包（37 系统 C37/69 发送 → S37/74 移除资格 + S37/69 广播红包；C37/70 抢红包 → S37/70 广播抢到记录）
/// 的进程内存储，按行会编号隔离；对齐客户端 GuildRedBagCC（模块 988572）/GuildRedBagData（模块 748660）。
/// 任务领取写给的待发资格在角色 Counters；红包本体不落库，服务重启后清空，创建/解散行会时清理。
/// 金额分配：剩余个数 >1 时取 [1, min(剩余金额-剩余个数+1, 剩余金额/剩余个数*2)] 随机整数，最后一份取剩余全部；
/// 每个红包每角色只能抢一次；抢到的金额按任务 ybTotal 货币（type0/id33 灵符）经 RewardHelper.Apply 入账。
/// </summary>
internal static class GuildRedBagStore
{
    private static readonly object Sync = new();
    private static readonly Dictionary<long, List<GuildRedBagEntry>> ByGuild = new();
    private static int nextId;

    /// <summary>创建并登记一个行会红包（发红包成功后在公共事务外调用）。</summary>
    public static GuildRedBagEntry Create(long guildId, long actorId, string actorName, int job, int sex,
        int subJob, GuildTaskHelper.TaskRow row, int totalNum, int nowUnix)
    {
        if (totalNum <= 0)
            throw new GameplayException("红包数量无效。");
        if (row.YbCount <= 0 || row.YbCount > int.MaxValue)
            throw new GameplayException("红包金额配置无效。");
        lock (Sync)
        {
            int id = ++nextId;
            if (id <= 0)
            {
                nextId = 1;
                id = 1;
            }
            GuildRedBagEntry entry = new()
            {
                Id = id,
                GuildId = guildId,
                BelongActorId = actorId,
                BelongName = actorName,
                Job = job,
                Sex = sex,
                SubJob = subJob,
                TaskId = row.Id,
                TotalNum = totalNum,
                RemainNum = totalNum,
                EndTime = 0,
                TotalMoney = checked((int)row.YbCount),
                CurrencyType = row.YbType,
                CurrencyId = row.YbId
            };
            if (!ByGuild.TryGetValue(guildId, out List<GuildRedBagEntry>? list))
            {
                list = [];
                ByGuild[guildId] = list;
            }
            list.Add(entry);
            _ = nowUnix;
            return entry.Clone();
        }
    }

    /// <summary>读取行会全部有效红包快照（移除并忽略已过期项）。</summary>
    public static List<GuildRedBagEntry> Snapshot(long guildId, int nowUnix)
    {
        lock (Sync)
        {
            if (!ByGuild.TryGetValue(guildId, out List<GuildRedBagEntry>? list))
                return [];
            list.RemoveAll(entry => entry.EndTime != 0 && entry.EndTime <= nowUnix);
            return list.Select(entry => entry.Clone()).ToList();
        }
    }

    /// <summary>尝试抢红包：校验存在/未过期/未抢完/未抢过并分配金额；成功时已记入记录，失败抛出 GameplayException。</summary>
    public static bool TryTake(long guildId, int id, long actorId, string actorName, int nowUnix,
        out GuildRedBagTake take, out int currencyType, out int currencyId, out string error)
    {
        take = new GuildRedBagTake();
        currencyType = 0;
        currencyId = 0;
        error = "";
        lock (Sync)
        {
            GuildRedBagEntry? entry = ByGuild.TryGetValue(guildId, out List<GuildRedBagEntry>? list)
                ? list.FirstOrDefault(value => value.Id == id)
                : null;
            if (entry is null)
            {
                error = "红包不存在或已失效。";
                return false;
            }
            if (entry.EndTime != 0 && entry.EndTime <= nowUnix)
            {
                error = "红包已过期。";
                return false;
            }
            if (entry.RemainNum <= 0)
            {
                error = "红包已被抢完。";
                return false;
            }
            if (entry.IsGotBy(actorId))
            {
                error = "您已经抢过该红包。";
                return false;
            }
            int remainMoney = entry.RemainingMoney;
            if (remainMoney <= 0)
            {
                error = "红包已被抢完。";
                return false;
            }
            int remainNum = entry.RemainNum;
            int cnt;
            if (remainNum <= 1)
            {
                cnt = remainMoney;
            }
            else
            {
                int max = Math.Max(1, remainMoney - (remainNum - 1));
                long doubled = (long)remainMoney / remainNum * 2;
                if (doubled > 0)
                    max = Math.Min(max, (int)Math.Min(int.MaxValue, doubled));
                max = Math.Max(1, max);
                cnt = max <= 1 ? 1 : RandomNumberGenerator.GetInt32(1, max + 1);
            }
            if (cnt <= 0)
                cnt = Math.Min(1, remainMoney);
            take = new GuildRedBagTake { RoleId = actorId, Name = actorName, Cnt = cnt };
            entry.Records.Add(new GuildRedBagTake { RoleId = actorId, Name = actorName, Cnt = cnt });
            entry.RemainNum--;
            currencyType = entry.CurrencyType;
            currencyId = entry.CurrencyId;
            return true;
        }
    }

    /// <summary>抢红包入账失败时回退刚才的预分配记录。</summary>
    public static void RollbackTake(long guildId, int id, long actorId)
    {
        lock (Sync)
        {
            GuildRedBagEntry? entry = ByGuild.TryGetValue(guildId, out List<GuildRedBagEntry>? list)
                ? list.FirstOrDefault(value => value.Id == id)
                : null;
            if (entry is null)
                return;
            int index = entry.Records.FindIndex(record => record.RoleId == actorId);
            if (index >= 0)
            {
                entry.Records.RemoveAt(index);
                entry.RemainNum = Math.Min(entry.TotalNum, entry.RemainNum + 1);
            }
        }
    }

    /// <summary>清理指定行会全部红包（创建行会复用旧编号、解散行会时调用）。</summary>
    public static void Clear(long guildId)
    {
        lock (Sync)
            ByGuild.Remove(guildId);
    }

    /// <summary>诊断摘要：某行会当前有效红包数与总金额。</summary>
    public static (int Count, int RemainNum, int RemainingMoney) Summary(long guildId, int nowUnix)
    {
        lock (Sync)
        {
            if (!ByGuild.TryGetValue(guildId, out List<GuildRedBagEntry>? list))
                return (0, 0, 0);
            List<GuildRedBagEntry> active = list.Where(entry => entry.RemainNum > 0 &&
                (entry.EndTime == 0 || entry.EndTime > nowUnix)).ToList();
            return (active.Count, active.Sum(entry => entry.RemainNum), active.Sum(entry => entry.RemainingMoney));
        }
    }
}
