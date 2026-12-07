using Google.Protobuf;
using WebGame.Server.Protocol;

namespace WebGame.Server;

/// <summary>装备及生肖刻印的原生强类型入口，客户端每次全量替换其刻印字典。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>绑定准确114随机、115继承和116取消消息。</summary>
    private void RegisterMainlandEngravingHandlers()
    {
        RegisterProtobuf(4, 114, c2sEquipEngraving.Parser, RollMainlandEngravingAsync);
        RegisterProtobuf(4, 115, c2sEquipEngravingReplace.Parser, ReplaceMainlandEngravingAsync);
        RegisterProtobuf(4, 116, cEquipEngravingCancel.Parser, CancelMainlandEngravingAsync);
    }

    /// <summary>只接受精确替代组材料并保存未继承结果，失败不扣费用。</summary>
    /// <param name="session">账号门内会话。</param><param name="request">位置与可选材料。</param>
    /// <returns>114全量状态。</returns>
    private async Task RollMainlandEngravingAsync(ClientSession session, c2sEquipEngraving request)
    {
        if (request.Supplement.Any(item => item.HasUid && item.Uid != 0))
            throw new GameplayException("刻印替代材料不能指定实例句柄。");
        RoleInfo role = await CommitGameplayAsync(session, candidate => MainlandEngravingHelper.Roll(candidate,
            config, request.Pos, request.Supplement.Select(item => new RewardInfo(item.Type, item.Id, item.Count)).ToArray()));
        await SendMainlandEngravingAsync(session, role);
    }

    /// <summary>继承后统一重算属性和任务进度，再全量发布客户端刻印状态。</summary>
    /// <param name="session">账号门内会话。</param><param name="request">准确位置。</param><returns>114状态。</returns>
    private async Task ReplaceMainlandEngravingAsync(ClientSession session, c2sEquipEngravingReplace request)
    {
        RoleInfo role = await CommitGameplayAsync(session, candidate =>
            MainlandEngravingHelper.Replace(candidate, config, request.Pos));
        await SendMainlandEngravingAsync(session, role);
    }

    /// <summary>取消全部预览结果，已继承部分不变，重登也不能再次继承已取消内容。</summary>
    /// <param name="session">账号门内会话。</param><param name="request">空请求。</param><returns>114状态。</returns>
    private async Task CancelMainlandEngravingAsync(ClientSession session, cEquipEngravingCancel request)
    {
        RoleInfo role = await CommitGameplayAsync(session, candidate => MainlandEngravingHelper.Cancel(candidate, config));
        await SendMainlandEngravingAsync(session, role);
    }

    /// <summary>全量发送每个配置部位，两份嵌套结果即使为空仍写出三个必填索引。</summary>
    /// <param name="session">会话。</param><param name="role">已保存事实。</param><returns>4/114。</returns>
    private Task SendMainlandEngravingAsync(ClientSession session, RoleInfo role)
    {
        s2cEquipEngravingInfo response = new();
        foreach (var row in config.Table("EquipEngravingBaseConfig").EnumerateObject())
        {
            int position = int.Parse(row.Name, System.Globalization.CultureInfo.InvariantCulture);
            response.EngravingInfo.Add(new equipEngravingProto
            {
                Pos = position, Engraving = MainlandEngravingSlot(role, position, false),
                RandEngraving = MainlandEngravingSlot(role, position, true)
            });
        }
        return SendAsync(session, 4, 114, response.ToByteArray());
    }

    /// <summary>由持久索引重建协议固定属性，保持预览和实际面板使用同一计算。</summary>
    /// <param name="role">角色。</param><param name="position">位置。</param><param name="pending">是否待继承。</param>
    /// <returns>客户端准确槽布局。</returns>
    private equipEngravingSlotProto MainlandEngravingSlot(RoleInfo role, int position, bool pending)
    {
        equipEngravingSlotProto result = new()
        {
            PerfectIndex = MainlandEngravingHelper.Get(role, position, "perfect", pending),
            AttrIndex = MainlandEngravingHelper.Get(role, position, "attr", pending),
            SkillIndex = MainlandEngravingHelper.Get(role, position, "skill", pending)
        };
        foreach ((int type, double value) in MainlandEngravingHelper.FixedAttributes(role, config, position, pending))
            result.Attrs.Add(new mainlandAttrProto { Type = type, Value = value });
        return result;
    }
}
