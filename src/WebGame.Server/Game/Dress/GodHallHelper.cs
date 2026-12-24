namespace WebGame.Server;

/// <summary>众神殿战位：第一/第二众神觉醒与“继承角色100%”的常驻属性结算。</summary>
/// <remarks>
/// ItemConfig[571002]/[571018] 没有 useType，只有 jumpUse（104/578），原服是在众神殿面板里
/// 点亮战位。本服没有 GodWorld 的协议与存档层，先按道具自身承诺落地可用效果：
/// 使用觉醒道具点亮对应战位，每个战位按角色当轮常驻面板的100%叠加攻魔道、双防与生命。
/// 面板本身仍无服务端数据源，这是已知缺口。
/// </remarks>
internal static class GodHallHelper
{
    /// <summary>第一众神·觉醒。</summary>
    public const int FirstSeatItem = 571002;

    /// <summary>第二众神·觉醒。</summary>
    public const int SecondSeatItem = 571018;

    /// <summary>被战位整份继承的面板属性：生命2，三攻4~9，双防10~13。</summary>
    public static readonly int[] InheritedTypes = [2, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13];

    /// <summary>道具编号到战位号；非觉醒道具返回零。</summary>
    /// <param name="itemId">道具编号。</param>
    public static int SeatOf(int itemId) => itemId switch
    {
        FirstSeatItem => 1,
        SecondSeatItem => 2,
        _ => 0
    };

    /// <summary>已点亮战位数量，用于按份数叠加继承面板。</summary>
    /// <param name="role">角色事实。</param>
    public static int ActiveSeats(RoleInfo role) =>
        (role.Game.Counters.GetValueOrDefault(Key(1)) > 0 ? 1 : 0) +
        (role.Game.Counters.GetValueOrDefault(Key(2)) > 0 ? 1 : 0);

    /// <summary>点亮一个战位，重复使用保留物品并说明已激活。</summary>
    /// <param name="role">事务内候选角色。</param>
    /// <param name="itemId">觉醒道具编号。</param>
    public static void Activate(RoleInfo role, int itemId)
    {
        int seat = SeatOf(itemId);
        if (seat == 0)
            throw new GameplayException("该道具不是众神殿觉醒道具。");
        if (role.Game.Counters.GetValueOrDefault(Key(seat)) > 0)
            throw new GameplayException($"第{seat}众神战位已经觉醒。");
        role.Game.Counters[Key(seat)] = 1;
        UIMessage.SendLogger($"众神殿觉醒：角色{role.ActorId} 第{seat}战位");
    }

    /// <summary>叠加各战位的整份面板继承，返回同一字典便于链式调用。</summary>
    /// <param name="role">角色事实。</param>
    /// <param name="result">已汇总固定与百分比、尚未裁剪的常驻面板。</param>
    public static void ApplyInheritance(RoleInfo role, Dictionary<int, double> result)
    {
        int seats = ActiveSeats(role);
        if (seats <= 0)
            return;
        foreach (int type in InheritedTypes)
            result[type] = result.GetValueOrDefault(type) * (1 + seats);
    }

    /// <summary>战位存档键。</summary>
    /// <param name="seat">一或二。</param>
    private static string Key(int seat) => $"godhall:seat:{seat}";
}
