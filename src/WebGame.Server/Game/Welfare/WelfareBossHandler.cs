using System.Buffers.Binary;

namespace WebGame.Server;

/// <summary>
/// 福利BOSS的入场、次数与详情。协议全部取自固定客户端系统1（Guanqia）：
/// 上行168空包初始化、172两int查层详情；下行168两int次数、172层详情正文。
/// </summary>
public sealed partial class NetworkEngine
{
    /// <summary>绑定福利BOSS的初始化与层详情请求。</summary>
    private void RegisterWelfareBossHandlers()
    {
        // FuLiBossCC.initLogin → sendBaseProto(168)，服务端不回包时 leftCount 恒为0。
        RegisterEmpty(1, 168, SendWelfareBossStateAsync);
        // FuLiBossPanel.requestBossRelive → sendInts(172, layer, bossId)。
        RegisterBinary(1, 172, QueryWelfareBossDetailAsync);
    }

    /// <summary>下发剩余次数与追加次数，客户端用二者之和显示总次数。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>1/168 发送完成的任务。</returns>
    private Task SendWelfareBossStateAsync(ClientSession session)
    {
        RoleInfo role = roles.Get(session);
        using GameByteWriter writer = new();
        writer.Int(WelfareBossHelper.Left(role, config));
        writer.Int(WelfareBossHelper.Added(role));
        return SendAsync(session, WelfareBossHelper.SystemId, 168, writer.ToArray());
    }

    /// <summary>按 FuLiBossDetailData.parse 的字段顺序返回层、模板、血量百分比与归属。</summary>
    /// <param name="session">当前会话。</param><param name="body">layer与bossId两个int。</param>
    /// <returns>1/172 发送完成的任务。</returns>
    private Task QueryWelfareBossDetailAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 8)
            throw new InvalidDataException("福利BOSS详情请求长度无效。");
        int layer = BinaryPrimitives.ReadInt32LittleEndian(body);
        int bossId = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        _ = WelfareBossHelper.Row(config, layer);
        int instance = LayerInstance(layer);
        int hp = 100;
        if (monsters.TryGetValue((instance, instance, 0L), out List<MonsterInfo>? list))
        {
            MonsterInfo? boss = list.FirstOrDefault(monster =>
                !monster.Removed && monster.Spawn.MonsterId == bossId);
            // 无实体时按已死亡展示，避免面板继续显示满血。
            hp = boss is null ? 0 : boss.Hp > 0 && boss.HpMax > 0
                ? Math.Clamp((int)decimal.Ceiling(boss.Hp * 100 / boss.HpMax), 1, 100) : 0;
        }
        using GameByteWriter writer = new();
        writer.Double(0); // preActorId
        writer.Double(0); // curActorId
        writer.Int(layer);
        writer.Int(bossId);
        writer.Int(hp);
        writer.Int(0); // preServerId
        writer.Int(0); // curServerId
        writer.String(""); // preBelong
        writer.String(""); // curBelong
        return SendAsync(session, WelfareBossHelper.SystemId, 172, writer.ToArray());
    }

    /// <summary>按层号取福利BOSS副本号，供详情查询读取公共场景实体。</summary>
    /// <param name="layer">WelfareBossConfig 主键。</param>
    /// <returns>与场景号相同的副本编号。</returns>
    private int LayerInstance(int layer) =>
        CombatEffectHelper.Number(WelfareBossHelper.Row(config, layer), "fbId");

    /// <summary>福利BOSS专属入场：复验资格与当日次数，扣次后按公共副本传送。</summary>
    /// <param name="session">持账号门的会话。</param><param name="target">目标场景。</param>
    /// <param name="condition">客户端条件组编号。</param>
    /// <returns>属于福利BOSS并已完成入场时为真。</returns>
    private async Task<bool> TryEnterWelfareBossAsync(ClientSession session, SceneInfo target, int condition)
    {
        if (!WelfareBossHelper.IsMap(config, target.InstanceId, target.SceneId))
            return false;
        RoleInfo before = roles.Get(session);
        MapEntryHelper.ValidateEntry(config, before, target, condition);
        // 已在该图时由通用同图逻辑处理，不能重复扣次数。
        if (before.InstanceId == target.InstanceId && before.MapId == target.SceneId)
            return false;
        await CommitGameplayAsync(session, candidate =>
        {
            if (!WelfareBossHelper.Consume(candidate, config))
                throw new GameplayException("今日福利BOSS挑战次数不足。");
        });
        RoleInfo after = roles.Get(session);
        await TransferSceneAsync(session, target, false, WelfareBossHelper.Landing(config, target));
        await SendWelfareBossStateAsync(session);
        _ = after;
        return true;
    }
}
