using Google.Protobuf;
using WebGame.Server.Protocol;

namespace WebGame.Server;

/// <summary>五绝、鬼域伏魔鼎和神龙投资原生Protobuf入口。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>显式绑定客户端已确认的支持系统消息。</summary>
    private void RegisterMainlandSupportHandlers()
    {
        RegisterProtobuf(54, 1, c2sFiveSupremeInfo.Parser, (session, _) =>
            SendFiveSupremeAsync(session, roles.Get(session)));
        RegisterProtobuf(54, 2, c2sFiveSupremeUpLevel.Parser, UpgradeFiveSupremeAsync);
        RegisterProtobuf(54, 3, c2sFiveSupremeReceive.Parser, ClaimFiveSupremeAsync);
        RegisterProtobuf(54, 4, c2sFiveSupremeFullLevel.Parser, FullFiveSupremeAsync);
        RegisterProtobuf(80, 158, c2sDevourExpUnlock.Parser, ActivateDoomAsync);
        RegisterProtobuf(80, 159, c2sDevourExpLevel.Parser, UpgradeDoomAsync);
        RegisterProtobuf(80, 185, c2sLandInvestGift.Parser, QueryMainlandInvestmentAsync);
        RegisterProtobuf(80, 186, c2sLandInvestReward.Parser, ClaimMainlandInvestmentAsync);
        RegisterProtobuf(80, 192, c2sLandInvestGiftIsUnlocked.Parser, (session, request) =>
            SendAsync(session, 80, 192, new s2cLandInvestGiftIsUnlocked
            {
                Id = request.Id, IsUnlocked = MainlandSupportHelper.InvestmentUnlocked(
                    roles.Get(session), config, request.Id) ? 1 : 0
            }.ToByteArray()));
        RegisterProtobuf(80, 202, c2sLandInvestGiftFixInfo.Parser, (session, _) =>
            SendAsync(session, 80, 202, new s2cLandInvestGiftFixInfo { RewardMark = 0 }.ToByteArray()));
    }

    /// <summary>校验系统已开放后进行五绝修炼，保存后返回当前及最高等级。</summary>
    /// <param name="session">会话。</param><param name="request">五绝位置。</param><returns>54/2。</returns>
    private async Task UpgradeFiveSupremeAsync(ClientSession session, c2sFiveSupremeUpLevel request)
    {
        RoleInfo role = await CommitGameplayAsync(session, candidate =>
        {
            RequireMainlandSupportSystem(candidate, 679);
            MainlandSupportHelper.UpgradeFive(candidate, config, request.Index);
        });
        await SendAsync(session, 54, 2, new s2cFiveSupremeUpLevel
        {
            Index = request.Index,
            Level = role.Game.Counters.GetValueOrDefault($"five-supreme:{request.Index}"),
            MaxLv = role.Game.Counters.GetValueOrDefault($"five-supreme:max:{request.Index}"),
            Count = role.Game.Counters.GetValueOrDefault("five-supreme:count")
        }.ToByteArray());
    }

    /// <summary>领取套装的准确奖励并同步领取位。</summary>
    /// <param name="session">会话。</param><param name="request">套装位置。</param><returns>54/3。</returns>
    private async Task ClaimFiveSupremeAsync(ClientSession session, c2sFiveSupremeReceive request)
    {
        RoleInfo role = await CommitGameplayAsync(session, candidate =>
        {
            RequireMainlandSupportSystem(candidate, 679);
            MainlandSupportHelper.ClaimFive(candidate, config, request.Index);
        });
        await SendAsync(session, 54, 3, new s2cFiveSupremeReceive { State = FiveRewardState(role) }.ToByteArray());
    }

    /// <summary>消耗配置货币一键修满并返回全部当前等级。</summary>
    /// <param name="session">会话。</param><param name="request">原生空请求。</param><returns>54/1。</returns>
    private async Task FullFiveSupremeAsync(ClientSession session, c2sFiveSupremeFullLevel request)
    {
        RoleInfo role = await CommitGameplayAsync(session, candidate =>
        {
            RequireMainlandSupportSystem(candidate, 679);
            MainlandSupportHelper.FullFive(candidate, config);
        });
        await SendFiveSupremeAsync(session, role);
    }

    /// <summary>发全部五绝位置、累计修炼次数及套装领奖位。</summary>
    /// <param name="session">会话。</param><param name="role">已保存事实。</param><returns>54/1。</returns>
    private Task SendFiveSupremeAsync(ClientSession session, RoleInfo role)
    {
        s2cFiveSupremeInfo response = new()
        {
            Count = role.Game.Counters.GetValueOrDefault("five-supreme:count"), State = FiveRewardState(role)
        };
        foreach (var branch in config.Table("FiveSupremeLevelConfig").EnumerateObject())
            response.List.Add(new fiveSupremeProto
            {
                Index = int.Parse(branch.Name),
                Level = role.Game.Counters.GetValueOrDefault($"five-supreme:{branch.Name}"),
                MaxLv = role.Game.Counters.GetValueOrDefault($"five-supreme:max:{branch.Name}")
            });
        return SendAsync(session, 54, 1, response.ToByteArray());
    }

    /// <summary>按客户端套装index位序恢复领取状态。</summary><param name="role">角色。</param>
    /// <returns>领奖位图。</returns>
    private static int FiveRewardState(RoleInfo role)
    {
        int value = 0;
        for (int index = 1; index <= 4; index++)
            if (role.Game.Claims.Contains($"five-supreme:reward:{index}"))
                value |= 1 << (index - 1);
        return value;
    }

    /// <summary>按准确材料激活伏魔鼎，界面展示礼包不作为免费奖励。</summary>
    /// <param name="session">会话。</param><param name="request">原生空请求。</param><returns>80/159。</returns>
    private async Task ActivateDoomAsync(ClientSession session, c2sDevourExpUnlock request)
    {
        // 统一提交差分负责80/159，避免原生窗口重复处理同一次激活通知。
        await CommitGameplayAsync(session, candidate =>
        {
            RequireMainlandSupportSystem(candidate, 708);
            MainlandSupportHelper.ActivateDoom(candidate, config);
        });
    }

    /// <summary>经验与金币条件满足后推进鼎阶数。</summary>
    /// <param name="session">会话。</param><param name="request">原生空请求。</param><returns>80/159。</returns>
    private async Task UpgradeDoomAsync(ClientSession session, c2sDevourExpLevel request)
    {
        // 经验、等级及属性始终随同次保存后的统一差分发送。
        await CommitGameplayAsync(session, candidate =>
        {
            RequireMainlandSupportSystem(candidate, 708);
            MainlandSupportHelper.UpgradeDoom(candidate, config);
        });
    }

    /// <summary>发送真实鼎类别、等级、累计吞噬经验及已激活类别。</summary>
    /// <param name="session">会话。</param><param name="role">已保存事实。</param><returns>80/159。</returns>
    private Task SendDoomAsync(ClientSession session, RoleInfo role)
    {
        s2cDevourExpInfo response = new()
        {
            Id = role.Game.Counters.GetValueOrDefault("doom-sphere:id"),
            Level = role.Game.Counters.GetValueOrDefault("doom-sphere:level"),
            Exp = role.Game.Counters.GetValueOrDefault("doom-sphere:exp")
        };
        if (response.Id > 0)
            foreach (int id in Enumerable.Range(1, response.Id))
                response.ActiveIds.Add(id);
        return SendAsync(session, 80, 159, response.ToByteArray());
    }

    /// <summary>死亡奖励保存成功后发送吞噬飘入效果，奖励数量只采用本次实际入账值。</summary>
    /// <param name="session">奖励归属会话。</param><param name="role">保存后的法宝事实。</param>
    /// <param name="added">本次已保存的吞噬经验。</param><param name="x">怪物死亡横坐标。</param>
    /// <param name="y">怪物死亡纵坐标。</param><returns>有实际增加时发送80/160，否则不发送。</returns>
    private Task SendDoomMonsterDropAsync(ClientSession session, RoleInfo role, int added, int x, int y)
    {
        if (added <= 0) return Task.CompletedTask;
        int id = role.Game.Counters.GetValueOrDefault("doom-sphere:id");
        int currency = TaskConfigCache.Int(config.Table("DevourExpConfig").GetProperty(id.ToString()), "currency");
        s2cDevourExpDrop response = new() { X = x, Y = y };
        // 原生奖励结构以type=0表示货币，吞噬经验使用当前法宝配置的专用货币号。
        response.ExpRewards.Add(new mainlandRewardProto { Type = 0, Id = currency, Count = added });
        return SendAsync(session, 80, 160, response.ToByteArray());
    }

    /// <summary>直升卡成功保存后发送原生提示类型，兑换结晶和实际直升分别展示。</summary>
    /// <param name="session">使用道具会话。</param><param name="converted">已到目标阶并兑换配置奖励。</param>
    /// <returns>80/161；type1表示兑换结晶，type2表示直升完成。</returns>
    private Task SendDoomLevelItemResultAsync(ClientSession session, bool converted) =>
        SendAsync(session, 80, 161, new s2cDevourLevelItemResult { Type = converted ? 1 : 2 }.ToByteArray());

    /// <summary>查询时保存在线当日登录事实，公共柱子当天刚开放也无需重登才能累计首日。</summary>
    /// <param name="session">账号门内会话。</param><param name="request">准确投资包。</param>
    /// <returns>当前登录进度及领取状态。</returns>
    private async Task QueryMainlandInvestmentAsync(ClientSession session, c2sLandInvestGift request)
    {
        if (!config.Table("LandMainlineInvestGiftConfig").TryGetProperty(request.Id.ToString(), out _))
            throw new GameplayException("大陆投资包不存在。");
        RoleInfo role = await CommitGameplayAsync(session,
            candidate => MainlandSupportHelper.OnLogin(candidate, config));
        await SendMainlandInvestmentAsync(session, role, request.Id);
    }

    /// <summary>领取免费或已购的投资阶梯，先保存真实登录和领取事实。</summary>
    /// <param name="session">会话。</param><param name="request">投资包及任务位置。</param><returns>80/187。</returns>
    private async Task ClaimMainlandInvestmentAsync(ClientSession session, c2sLandInvestReward request)
    {
        RoleInfo role = await CommitGameplayAsync(session, candidate =>
        {
            MainlandSupportHelper.OnLogin(candidate, config);
            MainlandSupportHelper.ClaimInvestment(candidate, config, request.Id, request.Idx);
        });
        await SendAsync(session, 80, 187, new s2cLandInvestTask
        {
            Id = request.Id, Task = InvestmentTask(role, request.Id, request.Idx)
        }.ToByteArray());
    }

    /// <summary>发送指定投资包的保存状态，客户端预览奖励取其固定配置。</summary>
    /// <param name="session">会话。</param><param name="role">角色。</param><param name="id">投资包。</param>
    /// <returns>80/185。</returns>
    private Task SendMainlandInvestmentAsync(ClientSession session, RoleInfo role, int id)
    {
        if (!config.Table("LandMainlineInvestConfig").TryGetProperty(id.ToString(), out var rows))
            throw new GameplayException("投资包不存在。");
        landInvestGiftProto gift = new()
        {
            Id = id, IsBought = role.Game.Claims.Contains($"mainland:investment-bought:{id}") ? 1 : 0
        };
        foreach (var row in rows.EnumerateObject())
            gift.Tasks.Add(InvestmentTask(role, id, int.Parse(row.Name)));
        return SendAsync(session, 80, 185, new s2cLandInvestGift { Gift = gift }.ToByteArray());
    }

    /// <summary>构造投资任务的原生进度与两种独立领奖位。</summary><param name="role">角色。</param>
    /// <param name="id">投资包。</param><param name="index">位置。</param><returns>准确任务状态。</returns>
    private static landInvestTaskProto InvestmentTask(RoleInfo role, int id, int index) => new()
    {
        Idx = index, Val = role.Game.Counters.GetValueOrDefault($"mainland:login-count:{id}"),
        RewardSt = (role.Game.Claims.Contains($"mainland:investment-free:{id}:{index}") ? 1 : 0) |
            (role.Game.Claims.Contains($"mainland:investment-paid:{id}:{index}") ? 2 : 0)
    };

    /// <summary>拒绝未开放系统，不能仅因持有材料提前操作。</summary><param name="role">角色。</param>
    /// <param name="id">准确系统。</param>
    private static void RequireMainlandSupportSystem(RoleInfo role, int id)
    {
        if (!role.Game.OpenSystems.Contains(id))
            throw new GameplayException("该玩法系统尚未开放。");
    }
}
