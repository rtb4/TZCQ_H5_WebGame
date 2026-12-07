namespace WebGame.Server;

/// <summary>称号独立衣柜，佩戴称号和聊天称号只影响显示，不撤销已激活属性。</summary>
public sealed class TitleStateInfo
{
    /// <summary>当前永久和有效限时称号，以TitleConf.Id索引。</summary>
    public Dictionary<int, AppearanceActivationInfo> Activated = [];
    /// <summary>不可取消的永久称号激活清单。</summary>
    public HashSet<int> PermanentActivatedIds = [];
    /// <summary>历史唯一获得清单，重复使用及续时不触发重复收集成长。</summary>
    public HashSet<int> AcquiredIds = [];
    /// <summary>当前角色头顶显示的称号，零表示不显示。</summary>
    public int WornTitleId;
    /// <summary>当前聊天显示的称号，零表示不显示。</summary>
    public int ChatTitleId;
    /// <summary>称号ID及条目索引对应的成长事实。</summary>
    public Dictionary<int, Dictionary<int, AppearanceGrowthInfo>> Growth = [];

    /// <summary>深复制称号集合及成长状态。</summary>
    /// <returns>与在线状态隔离的候选。</returns>
    public TitleStateInfo Clone() => new()
    {
        Activated = Activated.ToDictionary(pair => pair.Key, pair => pair.Value.Clone()),
        PermanentActivatedIds = [.. PermanentActivatedIds],
        AcquiredIds = [.. AcquiredIds],
        WornTitleId = WornTitleId,
        ChatTitleId = ChatTitleId,
        Growth = Growth.ToDictionary(pair => pair.Key,
            pair => pair.Value.ToDictionary(row => row.Key, row => row.Value.Clone()))
    };

    /// <summary>验证称号记录和显示归属，过期清理由角色时钟另行执行。</summary>
    /// <exception cref="InvalidDataException">记录格式或显示归属不合法。</exception>
    public void Validate()
    {
        AppearanceStateHelper.Validate(Activated, PermanentActivatedIds, AcquiredIds, Growth);
        if (WornTitleId < 0 || ChatTitleId < 0 ||
            WornTitleId != 0 && !Activated.ContainsKey(WornTitleId) ||
            ChatTitleId != 0 && !Activated.ContainsKey(ChatTitleId))
            throw new InvalidDataException("称号幻化或聊天称号存档无效。");
    }
}
