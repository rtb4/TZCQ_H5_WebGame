namespace WebGame.Server;

/// <summary>国战角色报名、领奖及共享事件日志，全部随角色行保存。</summary>
public sealed class CountryWarStateInfo
{
    /// <summary>个人事实当前所属赛期。</summary>
    public int Season;
    /// <summary>已报名剧本，零表示未报名。</summary>
    public int Story;
    /// <summary>已选择阵营，零表示尚未分配。</summary>
    public int Camp;
    /// <summary>引导进度。</summary>
    public int Guide;
    /// <summary>已领取介绍页奖励位图。</summary>
    public int GiftMask;
    /// <summary>PositionDay当日已领取官职奖励。</summary>
    public bool PositionClaimed;
    /// <summary>职务日领奖所属上海业务日。</summary>
    public int PositionDay;
    /// <summary>已领取国战NPC礼包。</summary>
    public bool NpcClaimed;
    /// <summary>已领取首占城市。</summary>
    public HashSet<int> FirstClaimed = [];
    /// <summary>同场景传送冷却的Unix秒。</summary>
    public long TransferUntil;
    /// <summary>共享城池、职务和公告事件的提交日志；序号由全服国战门分配。</summary>
    public List<CountryWarEventInfo> Events = [];
    /// <summary>带时间的报名、阵营、常驻战力和战令投影，保留跨季历史供补结算。</summary>
    public List<CountryWarProjectionInfo> Projections = [];
    /// <summary>仅在候选提交期间保存待捕获意图，不参与JSON。</summary>
    [Newtonsoft.Json.JsonIgnore] public int PendingCapture;
    /// <summary>仅在候选提交期间保存待任命对象，不参与JSON。</summary>
    [Newtonsoft.Json.JsonIgnore] public long PendingAppointActor;
    /// <summary>待任命官职。</summary>
    [Newtonsoft.Json.JsonIgnore] public int PendingAppointPosition;
    /// <summary>待保存阵营公告。</summary>
    [Newtonsoft.Json.JsonIgnore] public string? PendingNotice;
    /// <summary>真实任务或战斗参与意图，最终时间戳由角色候选提交共享门生成。</summary>
    [Newtonsoft.Json.JsonIgnore] public bool PendingParticipation;

    /// <summary>深复制个人事实及事件列表。</summary><returns>独立候选状态。</returns>
    public CountryWarStateInfo Clone() => new()
    {
        Season = Season, Story = Story, Camp = Camp, Guide = Guide, GiftMask = GiftMask,
        PositionClaimed = PositionClaimed, PositionDay = PositionDay, NpcClaimed = NpcClaimed, FirstClaimed = new(FirstClaimed),
        TransferUntil = TransferUntil,
        Events = Events.Select(value => value.Clone()).ToList(),
        Projections = Projections.Select(value => value.Clone()).ToList(), PendingCapture = PendingCapture,
        PendingAppointActor = PendingAppointActor, PendingAppointPosition = PendingAppointPosition, PendingNotice = PendingNotice,
        PendingParticipation = PendingParticipation
    };

    /// <summary>验证持久化事实的范围，拒绝损坏状态参与共享排名。</summary>
    public void Validate()
    {
        if (Season < 0 || Story is < 0 or > 1 || Camp is < 0 or > 7 || Guide is < 0 or > 100 ||
            GiftMask < 0 || PositionDay < 0 || TransferUntil < 0 || FirstClaimed is null || Events is null || Projections is null ||
            FirstClaimed.Count > 100 ||
            Projections.Any(value => value is null || value.At <= 0 || value.Season <= 0 || value.Story is < 0 or > 1 ||
                value.Camp is < 0 or > 7 || value.Power < 0 || value.Power > BagHelper.MaximumExactInteger ||
                value.DisplayedLevel < 0 || value.Name is null) ||
            Events.Any(value => value is null || value.Sequence <= 0 || value.Season <= 0 || value.Story != 1 ||
                value.Camp is < 1 or > 7 || value.At <= 0 || value.Kind is not ("capture" or "appoint" or "notice" or "participate") ||
                value.Text is null || value.Text.Length > 500 || value.Kind == "capture" &&
                (value.City <= 0 || value.ActorId <= 0 || value.ActorId > BagHelper.MaximumExactInteger) ||
                value.Kind == "appoint" && (value.ActorId <= 0 || value.ActorId > BagHelper.MaximumExactInteger ||
                    value.Position is not (4 or 5)) ||
                value.Kind == "participate" && (value.ActorId <= 0 || value.ActorId > BagHelper.MaximumExactInteger)))
            throw new InvalidDataException("国战存档事实无效。");
    }
}

/// <summary>由提交门分配版本的本服共享国战事件。</summary>
public sealed class CountryWarEventInfo
{
    /// <summary>本服唯一递增版本。</summary>
    public long Sequence;
    /// <summary>实际提交意图的UTC Unix毫秒，供稍晚调度按边界前事实结算。</summary>
    public long At;
    /// <summary>赛期编号。</summary>
    public int Season;
    /// <summary>剧本编号。</summary>
    public int Story;
    /// <summary>事件种类。</summary>
    public string Kind = "";
    /// <summary>事件所属阵营。</summary>
    public int Camp;
    /// <summary>城市副本编号。</summary>
    public int City;
    /// <summary>任命目标角色。</summary>
    public long ActorId;
    /// <summary>任命官职。</summary>
    public int Position;
    /// <summary>公告正文。</summary>
    public string Text = "";
    /// <summary>复制不可共享的事件事实。</summary><returns>事件副本。</returns>
    public CountryWarEventInfo Clone() => (CountryWarEventInfo)MemberwiseClone();
}

/// <summary>参与者在某次角色提交时已保存的常驻事实。</summary>
public sealed class CountryWarProjectionInfo
{
    /// <summary>角色候选形成的UTC Unix毫秒。</summary>
    public long At;
    /// <summary>事实所属赛季。</summary>
    public int Season;
    /// <summary>报名剧本。</summary>
    public int Story;
    /// <summary>所属阵营。</summary>
    public int Camp;
    /// <summary>已重算常驻面板的职业攻击上限。</summary>
    public long Power;
    /// <summary>UI显示战令等级。</summary>
    public int DisplayedLevel;
    /// <summary>快照时的角色名称。</summary>
    public string Name = "";
    /// <summary>创建独立投影副本。</summary><returns>不能共享修改的投影。</returns>
    public CountryWarProjectionInfo Clone() => (CountryWarProjectionInfo)MemberwiseClone();
}

/// <summary>保存流程持有国战竞争门的凭据。</summary>
internal sealed class CountryWarReservation
{
    /// <summary>门是否仍由本次保存持有。</summary>
    internal bool Held = true;
    /// <summary>当前持门角色。</summary>
    internal long ActorId;
    /// <summary>恢复代数用于阻止旧候选重发过期缓存。</summary>
    internal long Generation;
}
