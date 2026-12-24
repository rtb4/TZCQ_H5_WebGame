using System.Globalization;
using Google.Protobuf;
using WebGame.Server.SilentFbProtocol;

namespace WebGame.Server;

/// <summary>
/// 沉默首爆（SilentFirst，PackageID.SilentFb=61）协议入口：
/// C61/5 全服首爆领奖、C61/6 个人首爆领奖、C61/7 首爆装备回收；S61/5 全量信息。
/// 对齐主包 109031 SilenceFirstCC；客户端无主动查询请求，依赖登录/切图及状态变化时服务端推送 S61/5。
/// </summary>
public sealed partial class NetworkEngine
{
    /// <summary>登记 C61/5、C61/6、C61/7（61 号包与剑魂秘境共用，消息定义位于 silent-fb.proto）</summary>
    private void RegisterSilentFirstHandlers()
    {
        RegisterProtobuf(SilentFirstHelper.PackageId, 5, c2sSilentFirstReqGlobal.Parser,
            ClaimSilentFirstGlobalAsync, rejectUnknownFields: true);
        RegisterProtobuf(SilentFirstHelper.PackageId, 6, c2sSilentFirstReqPlayer.Parser,
            ClaimSilentFirstPersonalAsync, rejectUnknownFields: true);
        RegisterProtobuf(SilentFirstHelper.PackageId, 7, c2sSilentFirstRecycle.Parser,
            RecycleSilentFirstAsync, rejectUnknownFields: true);
    }

    /// <summary>向会话推送 S61/5 沉默首爆全量信息（openFlag/全服榜/个人状态/回收次数/已用黄金额度）</summary>
    /// <param name="session">当前就绪会话</param><param name="role">已发布的角色快照</param>
    private Task SendSilentFirstStateAsync(ClientSession session, RoleInfo role) =>
        SendAsync(session, SilentFirstHelper.PackageId, 5,
            SilentFirstHelper.Info(role, config).ToByteArray());

    /// <summary>事务通知：仅在 silent-first:rev 变化时推送 S61/5，避免每次提交重复下发</summary>
    /// <param name="session">当前就绪会话</param><param name="before">提交前快照</param><param name="after">提交后快照</param>
    private async Task SendSilentFirstChangesAsync(ClientSession session, RoleInfo before, RoleInfo after)
    {
        if (SilentFirstHelper.Revision(before) == SilentFirstHelper.Revision(after)) return;
        await SendSilentFirstStateAsync(session, after);
    }

    /// <summary>C61/5 全服首爆领奖：事务内校验名次/角色/未领取，发奖并更新公共名单 status=1，提交后推送 S61/5</summary>
    /// <param name="session">持账号门的会话</param><param name="request">首爆装备 itemId 与 1-based 名次 index</param>
    private async Task ClaimSilentFirstGlobalAsync(ClientSession session, c2sSilentFirstReqGlobal request)
    {
        int itemId = request.ItemId, index = request.Index;
        RewardInfo[] applied = [];
        RoleInfo after = await CommitGameplayAsync(session, candidate =>
        {
            applied = SilentFirstHelper.ClaimGlobal(candidate, config, itemId, index);
        });
        UIMessage.SendLogger(
            $"沉默首爆：角色{after.ActorId} 领取全服首爆 {itemId} 第{index}名 " +
            $"奖励[{FormatSilentFirstRewards(applied)}]（r197 C61/5 全服首爆领奖）");
    }

    /// <summary>C61/6 个人首爆领奖：事务内校验 player[itemId]==1 → 置 2 发奖，提交后推送 S61/5</summary>
    /// <param name="session">持账号门的会话</param><param name="request">个人首爆装备 itemId</param>
    private async Task ClaimSilentFirstPersonalAsync(ClientSession session, c2sSilentFirstReqPlayer request)
    {
        int itemId = request.ItemId;
        RewardInfo[] applied = [];
        RoleInfo after = await CommitGameplayAsync(session, candidate =>
        {
            applied = SilentFirstHelper.ClaimPersonal(candidate, config, itemId);
        });
        UIMessage.SendLogger(
            $"沉默首爆：角色{after.ActorId} 领取个人首爆 {itemId} " +
            $"奖励[{FormatSilentFirstRewards(applied)}]（r197 C61/6 个人首爆领奖）");
    }

    /// <summary>C61/7 首爆装备回收：事务内校验并扣未穿戴装备 1 件，累加次数/黄金额度并发绑定黄金，提交后推送 S61/5</summary>
    /// <param name="session">持账号门的会话</param><param name="request">回收装备 recycleItemId</param>
    private async Task RecycleSilentFirstAsync(ClientSession session, c2sSilentFirstRecycle request)
    {
        int itemId = request.RecycleItemId;
        RewardInfo[] applied = [];
        RoleInfo after = await CommitGameplayAsync(session, candidate =>
        {
            applied = SilentFirstHelper.Recycle(candidate, config, itemId);
        });
        UIMessage.SendLogger(
            $"沉默首爆：角色{after.ActorId} 回收首爆装备 {itemId} 1件 " +
            $"产出[{FormatSilentFirstRewards(applied)}] 已用免费黄金额度{SilentFirstHelper.GoldUsed(after)}/{SilentFirstHelper.GoldLimit(config)} " +
            $"（r197 C61/7 首爆回收）");
    }

    /// <summary>日志奖励格式化：type:id x count（type0 货币/type1 物品）</summary>
    private static string FormatSilentFirstRewards(IEnumerable<RewardInfo> rewards)
    {
        string text = string.Join("/", rewards.Select(value =>
            $"{value.Type}:{value.Id}x{value.Count.ToString(CultureInfo.InvariantCulture)}"));
        return text.Length == 0 ? "无" : text;
    }
}
