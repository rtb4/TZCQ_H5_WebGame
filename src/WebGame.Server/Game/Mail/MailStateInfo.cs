namespace WebGame.Server;

/// <summary>与角色经济同次保存的个人邮箱及持久化投递去重事实。</summary>
public sealed class MailStateInfo
{
    /// <summary>下一个单角色邮件编号；递增后不因删信而复用。</summary>
    public int NextUid = 1;
    /// <summary>当前仍保留的邮件，已领取附件仍保留展示内容。</summary>
    public List<MailInfo> Mails = [];
    /// <summary>已经写入本角色行的投递键，删除邮件不能移除此事实。</summary>
    public HashSet<string> DeliveryKeys = [];

    /// <summary>深复制邮件、附件与去重集合，候选计算不影响权威角色。</summary>
    /// <returns>完全独立的邮箱事实。</returns>
    public MailStateInfo Clone() => new()
    {
        NextUid = NextUid, Mails = Mails.Select(mail => mail.Clone()).ToList(),
        DeliveryKeys = new(DeliveryKeys)
    };

    /// <summary>拒绝重复编号、非法资源和缺失去重事实，不修补损坏的存档。</summary>
    public void Validate()
    {
        if (NextUid <= 0 || Mails is null || DeliveryKeys is null ||
            DeliveryKeys.Any(key => string.IsNullOrWhiteSpace(key) || key.Length > 256 || key.Any(char.IsControl)) ||
            Mails.Any(mail => mail is null || mail.Uid <= 0 || mail.Uid >= NextUid ||
                mail.SendTime < 0 || mail.Head is null || mail.Head.Length > 256 ||
                mail.Context is null || mail.Context.Length > 16384 || mail.Items is null ||
                !DeliveryKeys.Contains(mail.DeliveryKey) ||
                mail.Items.Any(item => item is null || item.Type is < 0 or > 1 || item.Id < 0 ||
                    item.Type == 1 && (item.Id == 0 || item.Count > int.MaxValue) ||
                    item.Count <= 0 || item.Count > BagHelper.MaximumExactInteger || item.CountryWarSeason < 0) ||
                mail.Items.Count == 0 && !mail.Claimed) ||
            Mails.Select(mail => mail.Uid).Distinct().Count() != Mails.Count)
            throw new InvalidDataException("邮件存档的编号、投递键或附件无效。");
    }
}

/// <summary>邮件正文、读取与领取事实；全部归属所在角色。</summary>
public sealed class MailInfo
{
    /// <summary>角色内唯一的int32邮件编号。</summary>
    public int Uid;
    /// <summary>与共享待投递清单一致的稳定幂等键。</summary>
    public string DeliveryKey = "";
    /// <summary>客户端标题。</summary>
    public string Head = "";
    /// <summary>客户端富文本正文。</summary>
    public string Context = "";
    /// <summary>固定客户端int32 Unix秒时间戳。</summary>
    public int SendTime;
    /// <summary>是否已打开详情，读取后与角色行一起保存。</summary>
    public bool Read;
    /// <summary>是否已领取全部附件；无附件邮件创建时即为true。</summary>
    public bool Claimed;
    /// <summary>附件资源与赛季来源事实。</summary>
    public List<MailAttachmentInfo> Items = [];

    /// <summary>复制正文和可变附件集合。</summary>
    /// <returns>不共享附件实例的邮件副本。</returns>
    public MailInfo Clone() => new()
    {
        Uid = Uid, DeliveryKey = DeliveryKey, Head = Head, Context = Context, SendTime = SendTime,
        Read = Read, Claimed = Claimed, Items = Items.Select(item => item.Clone()).ToList()
    };
}

/// <summary>由服务端配置生成的普通物品或货币附件，不接受客户端伪造奖励。</summary>
public sealed class MailAttachmentInfo
{
    /// <summary>标准奖励类型，0为货币/经验，1为物品。</summary>
    public int Type;
    /// <summary>真实物品或货币配置编号。</summary>
    public int Id;
    /// <summary>协议double可精确同步的正整数数量。</summary>
    public long Count;
    /// <summary>国战来源赛期，0表示非国战附件；用于精确清理过期专属物品。</summary>
    public int CountryWarSeason;

    /// <summary>复制全部值字段。</summary>
    /// <returns>独立附件事实。</returns>
    public MailAttachmentInfo Clone() => (MailAttachmentInfo)MemberwiseClone();
}
