namespace WebGame.Server;

public sealed partial class NetworkEngine
{
    private const int SwordTowerActivityId = 33;
    private const int CrossTowerActivityId = 40;
    private const int WestJourneyActivityId = 37;

    /// <summary>分支新增的单参 125/1：补发神剑塔、跨服推塔、西游天庭与岁典夺宝活动状态。</summary>
    private Task SendDailyLimitActivityStateAsync(ClientSession session)
    {
        int window = SwordTowerHelper.WindowSeconds(config);
        int endTime = checked((int)DateTimeOffset.UtcNow.ToUnixTimeSeconds() + window);
        List<int> values =
        [
            SwordTowerActivityId, 1, endTime,
            CrossTowerActivityId, 1, endTime,
            WestJourneyActivityId, 1, endTime
        ];
        (bool open, int epoch) = ReliveTreasureHelper.Channel(config, DateTimeOffset.UtcNow);
        int state = open ? 1 : 2;
        session.ReliveChannelOpenSent = open ? 1 : 0;
        values.AddRange([ReliveTreasureActivityId, state, epoch,
            ReliveTreasureBackupActivityId, state, epoch]);
        values.Insert(0, values.Count / 3);
        return SendAsync(session, DailyLimitActivitySystem, 1, SwordTowerHelper.Ints([.. values]));
    }
}
