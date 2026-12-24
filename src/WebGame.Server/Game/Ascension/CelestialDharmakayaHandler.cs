using Google.Protobuf;
using WebGame.Server.CelestialDharmakayaProtocol;

namespace WebGame.Server;

/// <summary>原生145法身协议，所有经济操作复用整角色候选保存后发布。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>显式注册固定CelestialDharmakayaCC的四项请求，保留真实必填及wire校验。</summary>
    private void RegisterCelestialDharmakayaHandlers()
    {
        RegisterProtobuf(145, 1, c2sFaShenData.Parser, QueryCelestialDharmakayaAsync, rejectUnknownFields: true);
        RegisterProtobuf(145, 2, c2sFaShenLvUp.Parser, UpgradeCelestialDharmakayaAsync, rejectUnknownFields: true);
        RegisterProtobuf(145, 3, c2sFaShenBattleSet.Parser, SetCelestialDharmakayaBattleAsync, rejectUnknownFields: true);
        RegisterProtobuf(145, 4, c2sFaShenUnlockSlot.Parser, UnlockCelestialDharmakayaSlotAsync, rejectUnknownFields: true);
    }

    /// <summary>返回真实法身部位、最低星级和出战槽；未解锁也只发送事实，不生成免费部位。</summary>
    /// <param name="session">当前角色会话。</param><param name="request">原生空查询。</param>
    /// <returns>145/1发送任务。</returns>
    private Task QueryCelestialDharmakayaAsync(ClientSession session, c2sFaShenData request) =>
        SendCelestialDharmakayaAsync(session, roles.Get(session));

    /// <summary>构造全部有配置法身的真实状态，未激活部位保留零级。</summary>
    /// <param name="session">目标会话。</param><param name="role">权威角色。</param>
    /// <returns>完整法身状态发送任务。</returns>
    private Task SendCelestialDharmakayaAsync(ClientSession session, RoleInfo role)
    {
        s2cFaShenData response = new() { UnlockSlots = CelestialDharmakayaHelper.UnlockedSlots(role, config) };
        foreach (var branch in config.Table("FaShenPosLevelConfig").EnumerateObject())
        {
            int id = int.Parse(branch.Name, System.Globalization.CultureInfo.InvariantCulture);
            int star = CelestialDharmakayaHelper.Star(role, config, id);
            faShenDataProto value = new() { Id = id, Active = star > 0 ? 1 : 0, Star = star };
            foreach (var part in branch.Value.EnumerateObject())
            {
                int index = int.Parse(part.Name, System.Globalization.CultureInfo.InvariantCulture);
                value.Parts.Add(new faShenKeyValueProto
                {
                    Key = index, Value = CelestialDharmakayaHelper.PartLevel(role, id, index)
                });
            }
            response.Fashens.Add(value);
        }
        for (int slot = 1; slot <= response.UnlockSlots; slot++)
            response.BattlePos.Add(new faShenBattlePosProto
            {
                Idx = slot, FaShenId = CelestialDharmakayaHelper.Deployed(role, slot)
            });
        return SendAsync(session, 145, 1, response.ToByteArray());
    }

    /// <summary>同次提交目标层费用与部位事实，最低星级变化后同步属性和当前技能来源。</summary>
    /// <param name="session">持账号门会话。</param><param name="request">真实法身和部位。</param>
    /// <returns>保存及原生等级通知任务。</returns>
    private async Task UpgradeCelestialDharmakayaAsync(ClientSession session, c2sFaShenLvUp request)
    {
        int level = 0;
        RoleInfo after = await CommitGameplayAsync(session, role =>
            level = CelestialDharmakayaHelper.Upgrade(role, config, request.FaShenId, request.PartIdx));
        await SendAsync(session, 145, 2, new s2cFaShenLvUp
        {
            FaShenId = request.FaShenId, PartIdx = request.PartIdx, Level = level,
            Star = CelestialDharmakayaHelper.Star(after, config, request.FaShenId)
        }.ToByteArray());
        await SendBasicSkillsAsync(session, after);
        UIMessage.SendLogger(
            $"法身升级：角色{after.ActorId} 法身{request.FaShenId} 部位{request.PartIdx}→{level} 星{CelestialDharmakayaHelper.Star(after, config, request.FaShenId)}（r227 C145/2）");
    }

    /// <summary>保存单槽部署或召回后发布技能池，冷却和其他槽均保留。</summary>
    /// <param name="session">持账号门会话。</param><param name="request">原生槽、操作及可选法身。</param>
    /// <returns>145/3和技能通知任务。</returns>
    private async Task SetCelestialDharmakayaBattleAsync(ClientSession session, c2sFaShenBattleSet request)
    {
        RoleInfo after = await CommitGameplayAsync(session, role =>
            CelestialDharmakayaHelper.SetBattle(role, config, request.Idx, request.Op, request.FaShenId));
        await SendAsync(session, 145, 3, new s2cFaShenBattleSet
        {
            Idx = request.Idx, FaShenId = CelestialDharmakayaHelper.Deployed(after, request.Idx)
        }.ToByteArray());
        await SendBasicSkillsAsync(session, after);
        UIMessage.SendLogger(
            $"法身出战：角色{after.ActorId} 槽{request.Idx} 操作{request.Op} 法身{CelestialDharmakayaHelper.Deployed(after, request.Idx)}（r227 C145/3）");
    }

    /// <summary>扣除准确解锁材料后重发145/1，固定客户端没有145/4接收器。</summary>
    /// <param name="session">持账号门会话。</param><param name="request">准确目标槽。</param>
    /// <returns>保存及完整阵容通知任务。</returns>
    private async Task UnlockCelestialDharmakayaSlotAsync(ClientSession session, c2sFaShenUnlockSlot request)
    {
        RoleInfo after = await CommitGameplayAsync(session, role =>
            CelestialDharmakayaHelper.UnlockSlot(role, config, request.Idx));
        await SendCelestialDharmakayaAsync(session, after);
        UIMessage.SendLogger(
            $"法身槽解锁：角色{after.ActorId} 槽{request.Idx} 已解锁槽数{CelestialDharmakayaHelper.UnlockedSlots(after, config)}（r227 C145/4）");
    }
}
