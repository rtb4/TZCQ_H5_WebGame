namespace WebGame.Server;

/// <summary>
/// 行会管理记录（37 系统 C37/22 请求 / S37/22 返回）的进程内事件缓存。
/// 记录已接入的行会操作事件：1 加入行会、2 离开行会、3 被任命、4 受禅让成为新的会长、5 弹劾成功成为新的会长、7 捐献了、8 建筑升级、11 被降职；
/// 每条记录按客户端 Guild.parserManage 的字段顺序保存（time/type/ints(3)/string name/string extra），
/// 按行会编号隔离并保留最近 limit 条；不落库，服务重启后清空，行会创建时清理同编号旧记录。
/// </summary>
internal static class GuildManageHistory
{
    private static readonly object Sync = new();
    private static readonly Dictionary<long, List<GuildManageRecord>> ByGuild = new();

    /// <summary>type 1：加入行会（[name]加入行会）。</summary>
    public const int TypeJoin = 1;
    /// <summary>type 2：离开行会（[name]离开行会）。</summary>
    public const int TypeLeave = 2;
    /// <summary>type 3：被任命（[name]被任命 + office[r]）。</summary>
    public const int TypeAppoint = 3;
    /// <summary>type 4：受禅让成为新的会长（C37/9 office=6 禅让成功，name=新帮主名）。</summary>
    public const int TypeDemise = 4;
    /// <summary>type 5：弹劾成功成为新的会长（C37/10 弹劾成功，name=新帮主名）。</summary>
    public const int TypeImpeach = 5;
    /// <summary>type 6：行会副本进度首通（本地未接入行会副本）。</summary>
    public const int TypeFbFirst = 6;
    /// <summary>type 7：捐献了（s=捐献货币/道具编号，a=数量）。</summary>
    public const int TypeDonate = 7;
    /// <summary>type 8：把[建筑名]升级到[a]级（s=建筑索引 1..4，a=新等级）。</summary>
    public const int TypeBuilding = 8;
    /// <summary>type 9：在行会商店获得了（本地未接入行会商店）。</summary>
    public const int TypeShop = 9;
    /// <summary>type 10：行会强盗已经全部击杀（本地未接入行会强盗）。</summary>
    public const int TypeBandit = 10;
    /// <summary>type 11：被降职了（[name]被降职了）。</summary>
    public const int TypeDemote = 11;

    /// <summary>追加一条管理记录，超出上限时丢弃最旧记录。</summary>
    /// <param name="guildId">行会编号。</param>
    /// <param name="type">事件类型（1..16，客户端 parserManage 分支）。</param>
    /// <param name="s">参数 n[0]（捐献货币/道具编号，或建筑索引）。</param>
    /// <param name="a">参数 n[1]（捐献数量，或建筑新等级）。</param>
    /// <param name="r">参数 n[2]（被任命的新职位）。</param>
    /// <param name="name">角色名（string l）。</param>
    /// <param name="extra">附加文本（string d）。</param>
    /// <param name="time">事件时间（Unix 秒）。</param>
    /// <param name="limit">保留上限。</param>
    /// <returns>已生成的事件记录。</returns>
    public static GuildManageRecord Add(long guildId, int type, int s, int a, int r, string name, string extra,
        int time, int limit)
    {
        lock (Sync)
        {
            GuildManageRecord record = new()
            {
                GuildId = guildId,
                Time = time,
                Type = type,
                S = s,
                A = a,
                R = r,
                Name = name ?? "",
                Extra = extra ?? ""
            };
            if (!ByGuild.TryGetValue(guildId, out List<GuildManageRecord>? list))
            {
                list = new List<GuildManageRecord>();
                ByGuild[guildId] = list;
            }
            list.Add(record);
            int cap = Math.Clamp(limit, 1, 200);
            if (list.Count > cap)
                list.RemoveRange(0, list.Count - cap);
            return record;
        }
    }

    /// <summary>读取指定行会最近的管理记录（旧→新顺序，返回独立数组副本）。</summary>
    /// <param name="guildId">行会编号。</param>
    /// <param name="limit">最多返回条数。</param>
    /// <returns>记录数组，无记录时为空数组。</returns>
    public static GuildManageRecord[] Recent(long guildId, int limit)
    {
        lock (Sync)
        {
            if (!ByGuild.TryGetValue(guildId, out List<GuildManageRecord>? list) || list.Count == 0)
                return [];
            int take = Math.Clamp(limit, 1, 200);
            if (list.Count > take)
                return list.GetRange(list.Count - take, take).ToArray();
            return list.ToArray();
        }
    }

    /// <summary>清空指定行会的内存管理记录（行会创建/解散复用同一编号时避免残留旧记录）。</summary>
    /// <param name="guildId">行会编号。</param>
    public static void Clear(long guildId)
    {
        lock (Sync)
            ByGuild.Remove(guildId);
    }
}

/// <summary>一条行会管理记录（S37/22 postManageList 单条 parserManage 字段快照）。</summary>
internal sealed class GuildManageRecord
{
    /// <summary>所属行会编号。</summary>
    public long GuildId;
    /// <summary>事件时间（Unix 秒）。</summary>
    public int Time;
    /// <summary>事件类型 1..16（对齐客户端 Guild.parserManage switch 分支）。</summary>
    public int Type;
    /// <summary>参数 n[0]：type7=捐献货币/道具编号，type8=建筑索引 1..4。</summary>
    public int S;
    /// <summary>参数 n[1]：type7=捐献数量，type8=建筑新等级。</summary>
    public int A;
    /// <summary>参数 n[2]：type3=任命的新职位（GuildOffice 0..6）。</summary>
    public int R;
    /// <summary>角色名（string l）。</summary>
    public string Name = "";
    /// <summary>附加文本（string d，联盟/宣战类事件使用，本轮为空串）。</summary>
    public string Extra = "";
}
