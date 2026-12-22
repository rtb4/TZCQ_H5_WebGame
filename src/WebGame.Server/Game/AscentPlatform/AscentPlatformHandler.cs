using System.Text.Json;
using Google.Protobuf;
using WebGame.Server.AscentPlatformProtocol;

namespace WebGame.Server;

/// <summary>
/// 登仙台的次数、层详情与入场。协议全部取自固定客户端系统1（Guanqia）：
/// 上行132空包 → 下行132（belongCount/itemCount，面板「今日剩余次数」直接读这两个值）；
/// 上行133{index,monsterId} → 下行133（AscentPlatformBelongData，右栏 BOSS信息 用）；
/// 上行134{index} → 进入 406101~406109 个人专属层并消耗 10098。
/// </summary>
public sealed partial class NetworkEngine
{
    /// <summary>绑定登仙台的三个协议。</summary>
    private void RegisterAscentPlatformHandlers()
    {
        // AscentPlatformCC.initLogin → sendPb(132, {})；不回包时 belongCount 恒为 undefined。
        RegisterEmpty(1, AscentPlatformHelper.InfoMessage, SendAscentPlatformStateAsync);
        // AscentPlatformPanel.requestBossRelive → sendAscentPlatformBelong(index, bossId)。
        RegisterProtobuf(1, AscentPlatformHelper.BelongMessage,
            c2sAscentTerraceBelong.Parser, QueryAscentPlatformBelongAsync);
        // 购买次数窗口确认 → sendAscentPlatformPsFb(index)，进入个人专属层。
        RegisterProtobuf(1, AscentPlatformHelper.PersonMessage,
            c2sAscentTerracePerson.Parser, EnterAscentPlatformPersonAsync);
    }

    /// <summary>下发剩余次数与个人专属令数量；客户端把两者之和当总次数。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>1/132 发送完成的任务。</returns>
    private Task SendAscentPlatformStateAsync(ClientSession session) =>
        SendAscentPlatformStateAsync(session, roles.Get(session), "面板刷新");

    /// <summary>按指定角色快照下发次数状态。</summary>
    /// <param name="session">当前会话。</param><param name="role">已提交角色。</param>
    /// <returns>1/132 发送完成的任务。</returns>
    private Task SendAscentPlatformStateAsync(ClientSession session, RoleInfo role) =>
        SendAscentPlatformStateAsync(session, role, "登录");

    /// <summary>按指定角色快照下发次数状态，并留一行可核对的日志。</summary>
    /// <param name="session">当前会话。</param><param name="role">已提交角色。</param><param name="reason">触发来源。</param>
    /// <returns>1/132 发送完成的任务。</returns>
    private Task SendAscentPlatformStateAsync(ClientSession session, RoleInfo role, string reason)
    {
        int left = AscentPlatformHelper.Left(role, config);
        int tokens = AscentPlatformHelper.Tokens(role);
        UIMessage.SendLogger($"登仙台次数[{reason}]：剩余 {left}（免费剩余 " +
            $"{AscentPlatformHelper.FreeLeft(role, config)}/{AscentPlatformHelper.DailyLimit(config)} " +
            $"+ 个人专属令 {tokens}），角色 {role.Name}");
        return SendAsync(session, AscentPlatformHelper.SystemId, AscentPlatformHelper.InfoMessage,
            new s2cAscentTerraceInfo
            {
                BelongCount = left,
                ItemCount = tokens,
            }.ToByteArray());
    }

    /// <summary>按层号回报该层 BOSS 的血量百分比与归属；缺实体按已死亡展示。</summary>
    /// <param name="session">当前会话。</param><param name="request">层号与模板号。</param>
    /// <returns>1/133 发送完成的任务。</returns>
    private Task QueryAscentPlatformBelongAsync(ClientSession session, c2sAscentTerraceBelong request)
    {
        JsonElement row = AscentPlatformHelper.Row(config, request.Index);
        int instance = CombatEffectHelper.Number(row, "fbId");
        int scene = CombatEffectHelper.Number(row, "sceneId");
        int monsterId = request.MonsterId > 0
            ? request.MonsterId : CombatEffectHelper.Number(row, "bossId");
        int hp = 100;
        if (monsters.TryGetValue((instance, scene, 0L), out List<MonsterInfo>? list))
        {
            MonsterInfo? boss = list.FirstOrDefault(monster =>
                !monster.Removed && monster.Spawn.MonsterId == monsterId);
            hp = boss is null ? 0 : boss.Hp > 0 && boss.HpMax > 0
                ? Math.Clamp((int)decimal.Ceiling(boss.Hp * 100 / boss.HpMax), 1, 100) : 0;
        }
        UIMessage.SendLogger($"登仙台层详情：第{request.Index}层 副本{instance}/{scene} 怪{monsterId} 血量{hp}%");
        return SendAsync(session, AscentPlatformHelper.SystemId, AscentPlatformHelper.BelongMessage,
            new s2cAscentTerraceBelongInfo
            {
                LastActorId = 0,
                BelongActorId = 0,
                Index = request.Index,
                MonsterId = monsterId,
                Hp = hp,
                LastServerId = 0,
                BelongServerId = roles.Get(session).ServerId,
                LastBelongName = string.Empty,
                BelongName = string.Empty,
            }.ToByteArray());
    }

    /// <summary>进入个人专属层：复验层号、扣 1 枚个人专属令后按公共副本传送。</summary>
    /// <param name="session">持账号门的会话。</param><param name="request">目标层号。</param>
    /// <returns>1/134 处理完成的任务。</returns>
    private async Task EnterAscentPlatformPersonAsync(ClientSession session, c2sAscentTerracePerson request)
    {
        JsonElement row = AscentPlatformHelper.PersonRow(config, request.Index);
        int instance = CombatEffectHelper.Number(row, "fbId");
        int scene = AscentPlatformHelper.FirstScene(config, instance);
        SceneInfo target = config.GetMap(instance, scene);
        MapEntryHelper.ValidateEntry(config, roles.Get(session), target, 0);
        UIMessage.SendLogger($"登仙台个人专属：第{request.Index}层 副本{instance}/{scene} 消耗 1 枚 {AscentPlatformHelper.TokenItemId}");
        await CommitGameplayAsync(session, candidate => AscentPlatformHelper.ConsumeToken(candidate, config));
        await TransferSceneAsync(session, target, false, AscentPlatformHelper.Landing(target));
        await SendAscentPlatformStateAsync(session, roles.Get(session), $"进入个人{request.Index}层");
    }

    /// <summary>登仙台公共层专属入场：核对当日次数（不足时用个人专属令抵一次），扣次后传送。</summary>
    /// <param name="session">持账号门的会话。</param><param name="target">目标场景。</param>
    /// <param name="condition">客户端条件组编号。</param>
    /// <returns>属于登仙台公共层并已完成入场时为真。</returns>
    private async Task<bool> TryEnterAscentPlatformAsync(ClientSession session, SceneInfo target, int condition)
    {
        if (!AscentPlatformHelper.IsPublicMap(config, target.InstanceId, target.SceneId))
            return false;
        RoleInfo before = roles.Get(session);
        MapEntryHelper.ValidateEntry(config, before, target, condition);
        // 已在该层时由通用同图逻辑处理，不能重复扣次数。
        if (before.InstanceId == target.InstanceId && before.MapId == target.SceneId)
            return false;
        await CommitGameplayAsync(session, candidate => AscentPlatformHelper.ConsumePublic(candidate, config));
        UIMessage.SendLogger($"登仙台入场：副本{target.InstanceId}/{target.SceneId}（第" +
            $"{AscentPlatformHelper.PublicIndex(config, target.InstanceId)}层）已扣次数");
        await TransferSceneAsync(session, target, false, AscentPlatformHelper.Landing(target));
        await SendAscentPlatformStateAsync(session, roles.Get(session),
            $"进入{target.InstanceId}层");
        return true;
    }
}
