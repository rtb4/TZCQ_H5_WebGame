using System.Buffers.Binary;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>固定客户端天命赐福、金猪和龙宫的独立请求入口及初始化。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>记录每个准确会话的百连下一批次，不跨会话承接尚未完成的动画批次。</summary>
    private readonly Dictionary<ClientSession, int> divineDrawBatches = [];

    /// <summary>显式注册天命赐福及龙宫协议，活动通用25/2仍由活动模块分派。</summary>
    private void RegisterStrongerWelfareHandlers()
    {
        RegisterBinary(80, 153, RefreshDivineBlessingAsync);
        RegisterBinary(80, 154, DrawDivineBlessingAsync);
        RegisterBinary(80, 155, ClaimDivineBlessingAsync);
        RegisterBinary(80, 156, ExchangeDivineBlessingAsync);
        RegisterBinary(80, 173, SetDivineSkipAsync);
        RegisterBinary(80, 174, SetDivineCountAsync);
        RegisterBinary(80, 181, SetDivineHundredAsync);
        RegisterBinary(25, 126, DrawDragonTreasureAsync);
        RegisterBinary(25, 102, ResetGoldenPigRoundAsync);
    }

    /// <summary>读取固定数量的int，不接受尾随参数或截断正文。</summary>
    /// <param name="body">自定义二进制正文。</param><param name="count">真实字段数。</param><returns>按原顺序的参数。</returns>
    private static int[] StrongerInts(byte[] body, int count)
    {
        if (body.Length != count * 4) throw new InvalidDataException("变强玩法请求长度无效。");
        return Enumerable.Range(0, count).Select(i => BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(i * 4))).ToArray();
    }

    /// <summary>处理单抽、十抽和百连分批，成功提交后才推进会话批号。</summary>
    /// <param name="session">持账号门的会话。</param><param name="body">payType/count/batchIndex。</param><returns>奖励及状态同步任务。</returns>
    private async Task DrawDivineBlessingAsync(ClientSession session, byte[] body)
    {
        int[] values = StrongerInts(body, 3);
        int batch = values[2];
        if (batch is < 0 or > 10 || batch > 0 && (values[1] != 10 ||
            batch != divineDrawBatches.GetValueOrDefault(session, 1)))
            throw new GameplayException("天命百连批次顺序无效。");
        // 固定客户端已内置百连复选框及十批动画，本服开放全部角色使用。
        // 旧角色没有百连开关时按已开放处理，避免升级后仍隐藏入口。
        (RewardInfo[] Rewards, int[] DropIds) result = ([], []);
        await CommitGameplayAsync(session, candidate =>
            result = DivineBlessingHelper.Draw(candidate, config, values[0], values[1]));
        if (batch > 0) divineDrawBatches[session] = batch == 10 ? 1 : batch + 1;
        else divineDrawBatches.Remove(session);
        using GameByteWriter writer = new();
        writer.Int(batch); writer.Int(result.DropIds.Length);
        foreach (int drop in result.DropIds) writer.Int(drop);
        writer.Int(result.Rewards.Length);
        foreach (RewardInfo reward in result.Rewards)
        {
            writer.Int(reward.Type); writer.Int(reward.Id); writer.Int(checked((int)reward.Count));
        }
        await SendAsync(session, 80, 154, writer.ToArray());
    }

    /// <summary>客户端 DivineBlessingSys.postInfo 发空包请求 80/153，按真实计数回全量面板。</summary>
    /// <param name="session">当前角色会话。</param><param name="body">空正文。</param><returns>面板初始化发送完成。</returns>
    private Task RefreshDivineBlessingAsync(ClientSession session, byte[] body)
    {
        _ = body;
        return SendStrongerWelfareStateAsync(session, roles.Get(session));
    }

    /// <summary>按真实阶段编号领取累计奖励。</summary>
    /// <param name="session">当前会话。</param><param name="body">阶段int。</param><returns>保存及面板同步。</returns>
    private async Task ClaimDivineBlessingAsync(ClientSession session, byte[] body)
    {
        int index = StrongerInts(body, 1)[0];
        await CommitGameplayAsync(session, role => DivineBlessingHelper.Claim(role, config, index));
    }

    /// <summary>按原生商品及数量兑换天命积分奖励。</summary>
    /// <param name="session">当前会话。</param><param name="body">商品和数量。</param><returns>保存及面板同步。</returns>
    private async Task ExchangeDivineBlessingAsync(ClientSession session, byte[] body)
    {
        int[] values = StrongerInts(body, 2);
        await CommitGameplayAsync(session, role => DivineBlessingHelper.Exchange(role, config, values[0], values[1]));
    }

    /// <summary>保存跳过动画选项，不把客户端设置当作奖励事实。</summary>
    /// <param name="session">当前会话。</param><param name="body">0或1。</param><returns>设置保存任务。</returns>
    private Task SetDivineSkipAsync(ClientSession session, byte[] body) => SetDivineOptionAsync(session, body, "skip", [0, 1]);

    /// <summary>保存客户端单抽、十抽或百连选择。</summary>
    /// <param name="session">当前会话。</param><param name="body">1、10或100。</param><returns>设置保存任务。</returns>
    private Task SetDivineCountAsync(ClientSession session, byte[] body) => SetDivineOptionAsync(session, body, "count", [1, 10, 100]);

    /// <summary>开启百连时核实原生系统资格，再恢复真实状态。</summary>
    /// <param name="session">当前会话。</param><param name="body">0或1。</param><returns>设置保存任务。</returns>
    private Task SetDivineHundredAsync(ClientSession session, byte[] body) => SetDivineOptionAsync(session, body, "hundred", [0, 1]);

    /// <summary>统一验证并保存明确枚举的个人选项。</summary>
    /// <param name="session">当前会话。</param><param name="body">单int。</param><param name="key">选项键。</param>
    /// <param name="allowed">原生合法值。</param><returns>保存后同步。</returns>
    private async Task SetDivineOptionAsync(ClientSession session, byte[] body, string key, int[] allowed)
    {
        int value = StrongerInts(body, 1)[0];
        if (!allowed.Contains(value)) throw new GameplayException("天命设置值无效。");
        await CommitGameplayAsync(session, role =>
        {
            role.Game.Counters[DivineBlessingHelper.Prefix + key] = value;
        });
    }

    /// <summary>发送S80/153七个头字段和真实限购次数，再发送百连开关。</summary>
    /// <param name="session">当前角色会话。</param><param name="role">已保存角色。</param><returns>原生面板初始化。</returns>
    private async Task SendStrongerWelfareStateAsync(ClientSession session, RoleInfo role)
    {
        JsonElement[] shops = config.Table("FateBlessingPointConfig").EnumerateObject().Select(p => p.Value)
            .OrderBy(p => p.GetProperty("index").GetInt32()).ToArray();
        using GameByteWriter writer = new();
        writer.Int(DivineBlessingHelper.Read(role, "lingfu", true));
        writer.Int(DivineBlessingHelper.Read(role, "today", true));
        writer.Int(DivineBlessingHelper.Read(role, "total"));
        writer.Int(DivineBlessingHelper.Read(role, "reward"));
        writer.Int(DivineBlessingHelper.Read(role, "skip"));
        writer.Int(Math.Max(1, DivineBlessingHelper.Read(role, "count")));
        writer.Int(shops.Length);
        foreach (JsonElement shop in shops)
        {
            writer.Int(shop.GetProperty("index").GetInt32());
            writer.Int(DivineBlessingHelper.Bought(role, shop));
        }
        await SendAsync(session, 80, 153, writer.ToArray());
        await SendAsync(session, 80, 181, Integers(DivineBlessingHelper.HundredEnabled(role) ? 1 : 0));
    }

    /// <summary>只在天命赐福角色事实变化后刷新面板，避免普通玩法重复播放奖池状态。</summary>
    /// <param name="session">当前角色会话。</param><param name="before">提交前角色快照。</param>
    /// <param name="after">已保存角色快照。</param><returns>必要的福利差分通知。</returns>
    private async Task SendStrongerWelfareChangesAsync(ClientSession session, RoleInfo before, RoleInfo after)
    {
        bool changed = !before.Game.Counters.Where(p => p.Key.StartsWith(DivineBlessingHelper.Prefix, StringComparison.Ordinal))
            .OrderBy(p => p.Key).SequenceEqual(after.Game.Counters
                .Where(p => p.Key.StartsWith(DivineBlessingHelper.Prefix, StringComparison.Ordinal))
                .OrderBy(p => p.Key));
        if (changed)
            await SendStrongerWelfareStateAsync(session, after);
    }

    /// <summary>离线或重复登录交接时移除准确会话的动画批号。</summary>
    /// <param name="session">离开的准确连接。</param>
    private void CleanupStrongerWelfare(ClientSession session) => divineDrawBatches.Remove(session);
}
