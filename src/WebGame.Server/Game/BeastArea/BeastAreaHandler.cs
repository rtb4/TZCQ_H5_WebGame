using Google.Protobuf;
using WebGame.Server.BeastAreaProtocol;

namespace WebGame.Server;

/// <summary>
/// 948 魂兽领域（PackageID.BeastArea=55）协议入口（r221 基础；r222 第二批）：
/// C55/1 战位解锁、C55/2 战位升级、C55/3 战位突破、C55/5 上阵领域 → S55/2/S55/4、
/// C55/6 选择幻化领域技能（由 Appearance 下发 EnProp 190/191）；登录主动推送 S55/1 快照。
/// 客户端 910801 BeastAreaCC：regPb(1, postAllData)、regPb(2, postPosData)、regPb(4, postBeastAreaData)；
/// sendUnlock(warPos)=C55/1、sendUpgrade(warPos)=C55/2、sendBreakThrough(warPos,uid[])=C55/3、
/// sendDeploy(warPos,id)=C55/5、sendSelectArea(skillId,beastArea)=C55/6、sendAskForEquips(items,beastAreaId)=C55/7（r225 接入）。
/// C55/4 主包未见客户端调用点，实际穿脱走 EquipCC C127/12（bag=15），见 EquipHelper。
/// </summary>
public sealed partial class NetworkEngine
{
    /// <summary>登记 C55/1、C55/2、C55/3、C55/5、C55/6、C55/7（r225 求助）魂兽领域请求。</summary>
    private void RegisterBeastAreaHandlers()
    {
        RegisterProtobuf(BeastAreaHelper.PackageId, 1, c2sWarPosOpen.Parser,
            OpenBeastAreaWarPosAsync, rejectUnknownFields: true);
        RegisterProtobuf(BeastAreaHelper.PackageId, 2, c2sWarPosUpLv.Parser,
            UpgradeBeastAreaWarPosAsync, rejectUnknownFields: true);
        RegisterProtobuf(BeastAreaHelper.PackageId, 3, c2sWarPosBreakthrough.Parser,
            BreakthroughBeastAreaWarPosAsync, rejectUnknownFields: true);
        RegisterProtobuf(BeastAreaHelper.PackageId, 5, c2sBeastAreaWar.Parser,
            DeployBeastAreaAsync, rejectUnknownFields: true);
        RegisterProtobuf(BeastAreaHelper.PackageId, 6, c2sSetProperty.Parser,
            SelectBeastAreaPropertyAsync, rejectUnknownFields: true);
        RegisterProtobuf(BeastAreaHelper.PackageId, 7, c2sNoticeItems.Parser,
            AskForBeastAreaEquipsAsync, rejectUnknownFields: true);
    }

    /// <summary>r225 C55/7 求助：校验缺失装备与冷却后，向世界频道广播带物品 Tips 链接的求助消息（S30/1，channel=7）。</summary>
    /// <param name="session">持账号门的入游会话。</param>
    /// <param name="request">含缺失装备 ItemConfig 编号列表与领域编号。</param>
    /// <returns>提交、广播与日志完成任务。</returns>
    private async Task AskForBeastAreaEquipsAsync(ClientSession session, c2sNoticeItems request)
    {
        int areaId = request.BeastAreaId;
        int[] items = request.Items.ToArray();
        BeastAreaHelpResult? help = null;
        RoleInfo role = await CommitGameplayAsync(session, candidate =>
        {
            help = BeastAreaHelper.AskForEquips(candidate, config, items, areaId);
        });
        BeastAreaHelpResult result = help!;
        byte[] messageBody = WorldChatState(role, result.Text, settings.ServerName, 7);
        ClientSession[] recipients = ChatRecipients();
        foreach (ClientSession recipient in recipients)
            await TrySendChatAsync(recipient, 1, messageBody);
        UIMessage.SendLogger(
            $"魂兽领域：角色{role.ActorId} 求助领域{result.AreaId}({result.AreaName}) 缺少装备[{string.Join(",", result.ItemIds)}] " +
            $"广播给{recipients.Length}名在线玩家 冷却{result.CooldownSeconds}秒（r225 C55/7）");
    }

    /// <summary>C55/1 解锁战位：提交候选后回推 S55/2，使客户端 posMap[pos].unlock=true。</summary>
    /// <param name="session">持账号门的入游会话。</param><param name="request">仅含 warPos 的解锁请求。</param>
    /// <returns>提交、回包与日志完成任务。</returns>
    private async Task OpenBeastAreaWarPosAsync(ClientSession session, c2sWarPosOpen request)
    {
        int warPos = request.WarPos;
        RoleInfo role = await CommitGameplayAsync(session, candidate =>
        {
            BeastAreaHelper.OpenWarPos(candidate, config, warPos);
        });
        if (role.Game.BeastArea.WarPos.TryGetValue(warPos, out BeastAreaWarPosInfo? opened))
        {
            await SendBeastAreaWarPosAsync(session, opened);
            UIMessage.SendLogger($"魂兽领域：角色{session.ActorId} 解锁战位{warPos}（r221 C55/1）");
        }
    }

    /// <summary>C55/2 战位升级：扣除目标档 cost 后 lv+1，回推 S55/2 更新客户端 lv 与面板属性。</summary>
    /// <param name="session">持账号门的入游会话。</param><param name="request">仅含 warPos 的升级请求。</param>
    /// <returns>提交、回包与日志完成任务。</returns>
    private async Task UpgradeBeastAreaWarPosAsync(ClientSession session, c2sWarPosUpLv request)
    {
        int warPos = request.WarPos;
        RoleInfo role = await CommitGameplayAsync(session, candidate =>
        {
            BeastAreaHelper.Upgrade(candidate, config, warPos);
        });
        if (role.Game.BeastArea.WarPos.TryGetValue(warPos, out BeastAreaWarPosInfo? upgraded))
        {
            await SendBeastAreaWarPosAsync(session, upgraded);
            UIMessage.SendLogger(
                $"魂兽领域：角色{session.ActorId} 战位{warPos} 升级至{upgraded.Lv}级 领域{upgraded.AreaId} 突破{upgraded.BLv}阶（r222 C55/2）");
        }
    }

    /// <summary>C55/3 战位突破：校验并消耗指定兽魂装备材料与灵符后 bLv+1，回推 S55/2。</summary>
    /// <param name="session">持账号门的入游会话。</param>
    /// <param name="request">含 warPos 与材料 uid 列表（double，来自客户端 materialItems[].uid）。</param>
    /// <returns>提交、回包与日志完成任务。</returns>
    private async Task BreakthroughBeastAreaWarPosAsync(ClientSession session, c2sWarPosBreakthrough request)
    {
        int warPos = request.WarPos;
        double[] uids = request.Uid.ToArray();
        RoleInfo role = await CommitGameplayAsync(session, candidate =>
        {
            BeastAreaHelper.Breakthrough(candidate, config, warPos, uids);
        });
        if (role.Game.BeastArea.WarPos.TryGetValue(warPos, out BeastAreaWarPosInfo? breakthrough))
        {
            await SendBeastAreaWarPosAsync(session, breakthrough);
            UIMessage.SendLogger(
                $"魂兽领域：角色{session.ActorId} 战位{warPos} 突破至{breakthrough.BLv}阶 消耗兽魂装备{uids.Length}件 领域{breakthrough.AreaId}（r222 C55/3）");
        }
    }

    /// <summary>C55/5 上阵领域：站位解锁与领域激活校验通过后替换目标战位领域；先回推旧领域解除（isWar=false）
    /// 再回推新领域上阵（isWar=true），客户端 postBeastAreaData 同步 isDeployed。</summary>
    /// <param name="session">持账号门的入游会话。</param>
    /// <param name="request">含 warPos 与上阵领域 id。</param>
    /// <returns>提交、回包与日志完成任务。</returns>
    private async Task DeployBeastAreaAsync(ClientSession session, c2sBeastAreaWar request)
    {
        int warPos = request.WarPos;
        int areaId = request.Id;
        int oldArea = 0, newArea = 0;
        RoleInfo role = await CommitGameplayAsync(session, candidate =>
        {
            (oldArea, newArea) = BeastAreaHelper.Deploy(candidate, config, warPos, areaId);
        });
        if (oldArea > 0 && oldArea != newArea)
        {
            await SendAsync(session, BeastAreaHelper.PackageId, 4, new s2cBeastAreaInfo
            {
                Info = new beastAreaInfoProto { Id = oldArea, IsWar = false }
            }.ToByteArray());
        }
        await SendAsync(session, BeastAreaHelper.PackageId, 4, new s2cBeastAreaInfo
        {
            Info = new beastAreaInfoProto { Id = newArea, IsWar = true }
        }.ToByteArray());
        // r222：客户端 postBeastAreaData 仅更新 isDeployed；上阵后必须同步 S55/2 更新 posMap[pos].beastAreaId，
        // 否则 BeastAreaCC.sendUpgrade 本地校验 beastAreaId!=0 与 isShowAreaSkillBtn 均失败。
        if (role.Game.BeastArea.WarPos.TryGetValue(warPos, out BeastAreaWarPosInfo? deployed) &&
            deployed.AreaId == newArea)
            await SendBeastAreaWarPosAsync(session, deployed);
        UIMessage.SendLogger(
            $"魂兽领域：角色{session.ActorId} 战位{warPos} 上阵领域{newArea} 替换旧领域{oldArea}（r222 C55/5）");
    }

    /// <summary>C55/6 选择幻化领域/技能：校验该领域已激活且技能与当前职业/突破档位一致后保存，
    /// 由统一差分在 Appearance 中下发 EnProp 190/191（无需专用 S2C）。</summary>
    /// <param name="session">持账号门的入游会话。</param>
    /// <param name="request">含 skillId 与 beastArea（0 仅清空；1..26 为领域）。</param>
    /// <returns>提交与日志完成任务。</returns>
    private async Task SelectBeastAreaPropertyAsync(ClientSession session, c2sSetProperty request)
    {
        int skillId = request.SkillId;
        int areaId = request.BeastArea;
        int effectiveSkill = 0;
        await CommitGameplayAsync(session, candidate =>
        {
            effectiveSkill = BeastAreaHelper.SelectArea(candidate, config, skillId, areaId);
        });
        UIMessage.SendLogger(
            $"魂兽领域：角色{session.ActorId} 选择幻化领域{areaId} 技能{skillId} 生效技能{effectiveSkill}（r222 C55/6）");
    }

    /// <summary>发送 S55/2 s2cWarPosInfo：使客户端 postPosData 更新 lv/bLv/id 并解锁标记保持。</summary>
    /// <param name="session">持账号门的入游会话。</param>
    /// <param name="state">提交后的战位状态。</param>
    /// <returns>发送任务。</returns>
    private async Task SendBeastAreaWarPosAsync(ClientSession session, BeastAreaWarPosInfo state)
    {
        await SendAsync(session, BeastAreaHelper.PackageId, 2, new s2cWarPosInfo
        {
            WarPos = new beastAreaWarPosProto
            {
                Pos = state.Pos, Lv = state.Lv, BLv = state.BLv, Id = state.AreaId
            }
        }.ToByteArray());
    }

    /// <summary>登录发送 S55/1 s2cBeastAreaData，恢复魂兽领域已解锁战位（客户端 initLogin 不主动查询）。</summary>
    /// <param name="session">已入游会话。</param><param name="role">已提交角色。</param>
    /// <returns>发送任务。</returns>
    private async Task SendBeastAreaStateAsync(ClientSession session, RoleInfo role)
    {
        if (!BeastAreaHelper.IsOpen(role))
            return;
        await SendAsync(session, BeastAreaHelper.PackageId, 1, BeastAreaHelper.Snapshot(role).ToByteArray());
    }
}
