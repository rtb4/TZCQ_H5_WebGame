using Google.Protobuf;

namespace WebGame.Server;

/// <summary>战魂（WarSoulFurnaceCC）SmallFunc80 PB217/218/219/222 的强类型入口与登录恢复推送。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>绑定 217 查询、218 唤醒、219 孔位技能、222 神念标记；PB220/221 战斗包由后续轮次使用。</summary>
    private void RegisterWarSoulHandlers()
    {
        RegisterProtobuf(80, 217, WarSoulProtocol.c2sWarSoulInfo.Parser,
            QueryWarSoulInfoAsync, rejectUnknownFields: true);
        RegisterProtobuf(80, 218, WarSoulProtocol.c2sWarSoulWake.Parser,
            WakeWarSoulAsync, rejectUnknownFields: true);
        RegisterProtobuf(80, 219, WarSoulProtocol.c2sWarSoulSlotSkill.Parser,
            SlotWarSoulSkillAsync, rejectUnknownFields: true);
        RegisterProtobuf(80, 222, WarSoulProtocol.c2sWarSoulMark.Parser,
            MarkWarSoulAsync, rejectUnknownFields: true);
    }

    /// <summary>C80/217 返回全量战魂状态，并同步收藏位图（客户端 initLogin 不主动查询神念标记）。</summary>
    private async Task QueryWarSoulInfoAsync(ClientSession session, WarSoulProtocol.c2sWarSoulInfo request)
    {
        RoleInfo role = roles.Get(session);
        WarSoulHelper.RequireOpen(role);
        await SendWarSoulInfoAsync(session, role);
        await SendWarSoulMarkAsync(session, role);
    }

    /// <summary>C80/218 满槽唤醒：提交后推送 PB217 全量与 PB218 该魂单条状态。</summary>
    private async Task WakeWarSoulAsync(ClientSession session, WarSoulProtocol.c2sWarSoulWake request)
    {
        RoleInfo role = await CommitGameplayAsync(session,
            candidate => WarSoulHelper.Wake(candidate, config, request.SoulId));
        await SendWarSoulInfoAsync(session, role);
        await SendWarSoulSingleAsync(session, role, request.SoulId);
    }

    /// <summary>C80/219 放入或卸下技能：提交后推送 PB217 全量与 PB218 该魂单条状态。</summary>
    private async Task SlotWarSoulSkillAsync(ClientSession session,
        WarSoulProtocol.c2sWarSoulSlotSkill request)
    {
        RoleInfo role = await CommitGameplayAsync(session,
            candidate => WarSoulHelper.SlotSkill(candidate, config, request.SoulId, request.Pos, request.SkillId));
        await SendWarSoulInfoAsync(session, role);
        await SendWarSoulSingleAsync(session, role, request.SoulId);
    }

    /// <summary>C80/222 记录神念标记位并回推 PB222 位图。</summary>
    private async Task MarkWarSoulAsync(ClientSession session, WarSoulProtocol.c2sWarSoulMark request)
    {
        RoleInfo role = await CommitGameplayAsync(session,
            candidate => WarSoulHelper.Mark(candidate, request.Idx));
        await SendWarSoulMarkAsync(session, role);
    }

    /// <summary>登录初始化主动同步：系统 1095 已开放时推送 PB217 与 PB222，恢复战魂与神念位图。</summary>
    private async Task SendWarSoulStateAsync(ClientSession session, RoleInfo role)
    {
        if (!WarSoulHelper.IsOpen(role))
            return;
        await SendWarSoulInfoAsync(session, role);
        await SendWarSoulMarkAsync(session, role);
    }

    /// <summary>下发 PB217 全量战魂状态。</summary>
    private Task SendWarSoulInfoAsync(ClientSession session, RoleInfo role) =>
        SendAsync(session, 80, 217, WarSoulHelper.BuildInfo(role, config).ToByteArray());

    /// <summary>下发 PB218 单魂状态。</summary>
    private Task SendWarSoulSingleAsync(ClientSession session, RoleInfo role, int soulId) =>
        SendAsync(session, 80, 218, WarSoulHelper.BuildSingle(role, config, soulId).ToByteArray());

    /// <summary>下发 PB222 神念收集位图。</summary>
    private Task SendWarSoulMarkAsync(ClientSession session, RoleInfo role) =>
        SendAsync(session, 80, 222, WarSoulHelper.BuildMark(role).ToByteArray());
}
