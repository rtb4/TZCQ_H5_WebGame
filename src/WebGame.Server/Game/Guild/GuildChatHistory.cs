namespace WebGame.Server;

/// <summary>
/// 行会频道（37 系统 C37/26 发言 / C37/27 历史）的进程内消息缓存。
/// 参考 ChatConstConfig.saveChatListSize/chatListLimit 语义：每个行会仅保留最近 chatListLimit 条，按行会编号隔离，
/// 与原客户端行会聊天消费逻辑（Guild.doMsg/postAllMsg）一致；聊天不落库，服务重启后历史清空。
/// </summary>
internal static class GuildChatHistory
{
    private static readonly object Sync = new();
    private static readonly Dictionary<long, List<GuildChatMessage>> ByGuild = new();
    private static int nextUid;

    /// <summary>追加以已提交行会/成员快照构造的一条行会消息，超出上限时丢弃最旧消息。</summary>
    /// <param name="guild">行会快照（名称来自公共表）。</param>
    /// <param name="member">发言成员快照（职位/职业/等级等身份字段来自公共表）。</param>
    /// <param name="content">已校验的普通文本。</param>
    /// <param name="time">Unix 秒。</param>
    /// <param name="limit">保留上限（来自 ChatConstConfig.chatListLimit）。</param>
    /// <returns>已生成序号的消息。</returns>
    public static GuildChatMessage Add(GuildPublicState.GuildRecord guild, GuildPublicState.GuildMember member,
        string content, int time, int limit)
    {
        lock (Sync)
        {
            int uid = ++nextUid;
            if (uid <= 0)
            {
                nextUid = 1;
                uid = 1;
            }
            GuildChatMessage message = new()
            {
                GuildId = guild.GuildId,
                Uid = uid,
                Time = time,
                ActorId = member.ActorId,
                Name = member.Name,
                GuildName = guild.Name,
                Office = member.Office,
                Job = member.Job,
                Sex = member.Sex,
                VipLevel = member.VipLevel,
                ZsLevel = member.ZsLevel,
                Level = member.Lv,
                Power = member.Power,
                AscensionLv = member.AscensionLv,
                Content = content
            };
            if (!ByGuild.TryGetValue(guild.GuildId, out List<GuildChatMessage>? list))
            {
                list = new List<GuildChatMessage>();
                ByGuild[guild.GuildId] = list;
            }
            list.Add(message);
            int cap = Math.Clamp(limit, 1, 200);
            if (list.Count > cap)
                list.RemoveRange(0, list.Count - cap);
            return message;
        }
    }

    /// <summary>读取指定行会最近的消息（旧→新顺序，返回独立数组副本）。</summary>
    /// <param name="guildId">行会编号。</param>
    /// <param name="limit">最多返回条数。</param>
    /// <returns>历史消息数组，无记录时为空数组。</returns>
    public static GuildChatMessage[] Recent(long guildId, int limit)
    {
        lock (Sync)
        {
            if (!ByGuild.TryGetValue(guildId, out List<GuildChatMessage>? list) || list.Count == 0)
                return [];
            int take = Math.Clamp(limit, 1, 200);
            if (list.Count > take)
                return list.GetRange(list.Count - take, take).ToArray();
            return list.ToArray();
        }
    }

    /// <summary>清空指定行会的内存历史（行会创建/解散复用同一编号时避免残留旧消息）。</summary>
    /// <param name="guildId">行会编号。</param>
    public static void Clear(long guildId)
    {
        lock (Sync)
            ByGuild.Remove(guildId);
    }
}

/// <summary>一条行会频道消息（S37/26/S37/27 ChatMessageInfo.Guild 的字段快照）。</summary>
internal sealed class GuildChatMessage
{
    /// <summary>所属行会编号。</summary>
    public long GuildId;
    /// <summary>消息递增序号（ChatMessageInfo.uid，正值；负值保留给客户端系统传闻判定）。</summary>
    public int Uid;
    /// <summary>发送时间（Unix 秒）。</summary>
    public int Time;
    /// <summary>发言角色编号。</summary>
    public long ActorId;
    /// <summary>发言角色名。</summary>
    public string Name = "";
    /// <summary>发送时行会名称快照。</summary>
    public string GuildName = "";
    /// <summary>发言时行会职位 0..6。</summary>
    public int Office;
    /// <summary>职业 1/2/3。</summary>
    public int Job;
    /// <summary>性别 0/1。</summary>
    public int Sex;
    /// <summary>VIP 等级（当前公共表保存 0）。</summary>
    public int VipLevel;
    /// <summary>转生等级。</summary>
    public int ZsLevel;
    /// <summary>角色等级。</summary>
    public int Level;
    /// <summary>战力（当前公共表保存 0）。</summary>
    public double Power;
    /// <summary>飞升等级。</summary>
    public int AscensionLv;
    /// <summary>已校验的普通文本。</summary>
    public string Content = "";
}
