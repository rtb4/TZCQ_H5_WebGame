using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 武神出战位（SummonBattleConfig，26/2 上阵、26/5 出战/召回、26/10 解锁战位）。
/// 客户端 WuShenSys.postInfo 只在收到战位条目时把 deployMap[pos].isUnlocked 置真，
/// 服务端此前 26/1 恒发 0 条战位，导致 isUnLockDeploy() 永远为假、
/// 打开「武神出战」面板直接弹「尚未解锁武神出战功能」。
/// 本轮按配置补上战位事实：位置解锁、上阵武神、出战/召回状态都落到 Counters。
/// </summary>
internal static class WuShenDeployHelper
{
    /// <summary>战位上阵的武神编号计数器前缀，值为 0 表示空位。</summary>
    internal const string DeployPrefix = "wushen:deploy";

    /// <summary>战位是否已付费解锁的计数器前缀（SummonBattleConfig 里带 costs 的战位）。</summary>
    internal const string PosPrefix = "wushen:pos";

    /// <summary>战位是否处于出战（召唤）状态的计数器前缀。</summary>
    internal const string CallPrefix = "wushen:call";

    /// <summary>该战位上阵的武神编号；0 为空位。</summary>
    /// <param name="role">角色事实。</param><param name="pos">战位号。</param>
    internal static int Deployed(RoleInfo role, int pos) =>
        role.Game.Counters.GetValueOrDefault($"{DeployPrefix}:{pos}");

    /// <summary>该战位是否处于出战状态。</summary>
    /// <param name="role">角色事实。</param><param name="pos">战位号。</param>
    internal static int Called(RoleInfo role, int pos) =>
        role.Game.Counters.GetValueOrDefault($"{CallPrefix}:{pos}");

    /// <summary>按 SummonBattleConfig 列出全部战位号，交给界面按序展示。</summary>
    /// <param name="config">固定配置。</param><returns>升序战位号。</returns>
    internal static List<int> Positions(GameConfig config)
    {
        List<int> result = [];
        foreach (JsonProperty row in config.Table("SummonBattleConfig").EnumerateObject())
            if (int.TryParse(row.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int pos) &&
                row.Value.ValueKind == JsonValueKind.Object)
                result.Add(Row(row.Value, "pos") is int value && value > 0 ? value : pos);
        result.Sort();
        return result;
    }

    /// <summary>
    /// 战位是否已解锁：配置里有 openId 的看系统是否已开；没有 openId 但有解锁消耗的，
    /// 必须真的付过 SummonBattleConfig[pos].costs；两者都没有的视为默认开放。
    /// </summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param><param name="pos">战位号。</param>
    internal static bool PosUnlocked(RoleInfo role, GameConfig config, int pos)
    {
        if (!Row(config, pos, out JsonElement row))
            return false;
        if (Row(row, "openId") is int openId && openId > 0)
            return role.Game.OpenSystems.Contains(openId);
        if (role.Game.Counters.GetValueOrDefault($"{PosPrefix}:{pos}") > 0)
            return true;
        return !row.TryGetProperty("costs", out JsonElement costs) ||
               costs.ValueKind != JsonValueKind.Array || costs.GetArrayLength() == 0;
    }

    /// <summary>解锁战位需要支付的消耗（已解锁或配置无消耗时为空）。</summary>
    /// <param name="config">固定配置。</param><param name="pos">战位号。</param><returns>奖励项。</returns>
    internal static RewardInfo[] UnlockCosts(GameConfig config, int pos)
    {
        if (!Row(config, pos, out JsonElement row) ||
            !row.TryGetProperty("costs", out JsonElement costs) || costs.ValueKind != JsonValueKind.Array)
            return [];
        return RewardHelper.Read(costs);
    }

    /// <summary>校验并记录上阵：战位必须已解锁，武神必须已召唤；编号 0 表示清空战位。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param>
    /// <param name="pos">战位号。</param><param name="id">武神编号，0 为清空。</param>
    internal static void Deploy(RoleInfo role, GameConfig config, int pos, int id)
    {
        if (!Positions(config).Contains(pos))
            throw new GameplayException("武神战位不存在。");
        if (!PosUnlocked(role, config, pos))
            throw new GameplayException("该武神战位尚未解锁。");
        if (id > 0 && WuShenStarUpHelper.Level(role, id) <= 0)
            throw new GameplayException("尚未召唤该武神。");
        // 同一尊武神不能同时占两个战位，否则属性与表现都会重复。
        if (id > 0)
            foreach (int other in Positions(config))
                if (other != pos && Deployed(role, other) == id)
                    role.Game.Counters[$"{DeployPrefix}:{other}"] = 0;
        role.Game.Counters[$"{DeployPrefix}:{pos}"] = id;
        if (id <= 0)
            role.Game.Counters[$"{CallPrefix}:{pos}"] = 0;
    }

    /// <summary>出战/召回切换；空位不允许出战。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param><param name="pos">战位号。</param>
    /// <returns>切换后的出战状态，1 为出战。</returns>
    internal static int ToggleCall(RoleInfo role, GameConfig config, int pos)
    {
        if (!Positions(config).Contains(pos) || !PosUnlocked(role, config, pos))
            throw new GameplayException("该武神战位尚未解锁。");
        if (Deployed(role, pos) <= 0)
            throw new GameplayException("该战位还没有上阵武神。");
        int next = Called(role, pos) > 0 ? 0 : 1;
        role.Game.Counters[$"{CallPrefix}:{pos}"] = next;
        return next;
    }

    /// <summary>付费解锁一个战位。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param><param name="pos">战位号。</param>
    internal static void Unlock(RoleInfo role, GameConfig config, int pos)
    {
        if (!Positions(config).Contains(pos))
            throw new GameplayException("武神战位不存在。");
        if (PosUnlocked(role, config, pos))
            throw new GameplayException("该武神战位已经解锁。");
        RewardHelper.Consume(role, config, UnlockCosts(config, pos));
        role.Game.Counters[$"{PosPrefix}:{pos}"] = 1;
    }

    /// <summary>按配置行号取一条战位配置。</summary>
    /// <param name="config">固定配置。</param><param name="pos">战位号。</param><param name="row">配置行。</param>
    /// <returns>存在该战位时为真。</returns>
    private static bool Row(GameConfig config, int pos, out JsonElement row)
    {
        row = default;
        JsonElement table = config.Table("SummonBattleConfig");
        if (!table.TryGetProperty(pos.ToString(CultureInfo.InvariantCulture), out row) ||
            row.ValueKind != JsonValueKind.Object)
        {
            // 行名与 pos 字段不一致时按 pos 字段回查一次。
            foreach (JsonProperty item in table.EnumerateObject())
                if (item.Value.ValueKind == JsonValueKind.Object && Row(item.Value, "pos") == pos)
                {
                    row = item.Value;
                    return true;
                }
            return false;
        }
        return true;
    }

    /// <summary>读取整数字段。</summary>
    /// <param name="row">配置行。</param><param name="name">字段名。</param><returns>数值；缺失时为空。</returns>
    private static int? Row(JsonElement row, string name)
    {
        if (!row.TryGetProperty(name, out JsonElement value) || value.ValueKind != JsonValueKind.Number)
            return null;
        return value.TryGetInt32(out int number) ? number : (int)value.GetDouble();
    }
}
