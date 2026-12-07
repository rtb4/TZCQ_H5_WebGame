namespace WebGame.Server;

/// <summary>国战原生状态包和保存后的事实同步。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>发送全部真实必填基础字段及可重复列表。</summary>
    /// <param name="session">当前会话。</param><param name="role">权威角色。</param>
    /// <param name="peer">广播接收方断线时仅关闭该连接。</param><returns>基础和事件商店状态任务。</returns>
    private async Task SendCountryWarStateAsync(ClientSession session, RoleInfo role, bool peer = false)
    {
        var phase = CountryWarHelper.Phase(role, config);
        var state = CountryWarHelper.Current(role, config);
        RoleInfo[] all = await CountryWarSnapshotAsync();
        var participants = all.Where(value => value.Game.CountryWar.Season == phase.Season && value.Game.CountryWar.Story > 0).ToArray();
        // actOpenTime固定是赛期起点，后续状态包中的phaseEnd是当前阶段截止时间。
        long start = CountryWarHelper.Schedule(config, phase.Season).Start;
        byte[] body = PacketHelper.Write(output =>
        {
            PacketHelper.Int(output, 1, phase.Season); PacketHelper.Int(output, 2, state.Story > 0 ? 1 : 0);
            PacketHelper.Double(output, 3, start); PacketHelper.Double(output, 4, phase.End);
            PacketHelper.Int(output, 5, phase.Phase); PacketHelper.Int(output, 6, state.Story);
            PacketHelper.Int(output, 7, state.Story == 0 ? 0 : 1); PacketHelper.Int(output, 8, state.Camp);
            PacketHelper.Int(output, 9, CountryWarPositionFrom(role, all));
            foreach (var story in participants.GroupBy(value => value.Game.CountryWar.Story))
                PacketHelper.Nested(output, 10, CountryWarPair(story.Key, story.Count()));
            foreach (var camp in participants.Where(value => value.Game.CountryWar.Story == state.Story && value.Game.CountryWar.Camp > 0)
                         .GroupBy(value => value.Game.CountryWar.Camp))
                PacketHelper.Nested(output, 11, CountryWarPair(camp.Key, camp.Count()));
            PacketHelper.Int(output, 12, participants.Count(value => value.Game.CountryWar.Story == state.Story));
            int day = int.Parse(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8)).ToString("yyyyMMdd"));
            PacketHelper.Int(output, 13, state.PositionClaimed && state.PositionDay == day ? 1 : 0); PacketHelper.Int(output, 14, 0);
            PacketHelper.Int(output, 15, state.NpcClaimed ? 0 : 1); PacketHelper.Int(output, 16, state.Guide);
            PacketHelper.Int(output, 17, 1); PacketHelper.Int(output, 18, state.GiftMask);
            foreach (int city in CountryWarHelper.Cities(config, state.Story))
            {
                var first = all.SelectMany(value => value.Game.CountryWar.Events).Where(value => value.Kind == "capture" &&
                    value.Season == state.Season && value.Story == state.Story && value.City == city).MinBy(value => value.Sequence);
                if (first is not null) PacketHelper.Nested(output, 19, CountryWarPair(city,
                    state.FirstClaimed.Contains(city) ? 2 : first.Camp == state.Camp ? 1 : 0));
            }
        });
        if (peer) await SendPeerAsync(session, 143, 19, body);
        else await SendAsync(session, 143, 19, body);
        if (!peer) await SendCountryWarEventShopAsync(session, role);
    }

    /// <summary>发送全量城市归属；没有捕获事实时保留中立，主城归属来自阵营配置。</summary>
    /// <param name="session">当前会话。</param><param name="role">角色事实。</param>
    /// <param name="peer">广播接收方断线时仅关闭该连接。</param><returns>城市包任务。</returns>
    private async Task SendCountryWarCitiesAsync(ClientSession session, RoleInfo role, bool peer = false)
    {
        var state = CountryWarHelper.Current(role, config); int story = Math.Max(1, state.Story);
        RoleInfo[] all = await CountryWarSnapshotAsync();
        byte[] body = PacketHelper.Write(output =>
        {
            foreach (int city in CountryWarHelper.Cities(config, story))
            {
                int camp = all.SelectMany(value => value.Game.CountryWar.Events).Where(value => value.Kind == "capture" &&
                    value.Season == state.Season && value.Story == story && value.City == city)
                    .MaxBy(value => value.Sequence)?.Camp ?? 0;
                var campRows = CountryWarHelper.Row(config, "NationalWarCampConfig", story);
                if (campRows.ValueKind == System.Text.Json.JsonValueKind.Object)
                    foreach (var configured in campRows.EnumerateObject())
                        if (CountryWarHelper.Int(configured.Value, "cityFb") == city) camp = int.Parse(configured.Name);
                PacketHelper.Nested(output, 1, PacketHelper.Write(row =>
                {
                    PacketHelper.Int(row, 1, city); PacketHelper.Int(row, 2, camp);
                    PacketHelper.Int(row, 3, CountryWarCityEvent(state.Season, story, city));
                }));
            }
        });
        if (peer) await SendPeerAsync(session, 143, 25, body);
        else await SendAsync(session, 143, 25, body);
    }

    /// <summary>查询城池当前归属与本赛期被攻占次数。</summary><param name="session">当前会话。</param><param name="request">空PB。</param><returns>日志任务。</returns>
    private async Task QueryCountryWarLogAsync(ClientSession session, Protocol.c2sCountryWarLog request)
    {
        var state = CountryWarHelper.Current(roles.Get(session), config); RoleInfo[] all = await CountryWarSnapshotAsync();
        await SendAsync(session, 143, 30, PacketHelper.Write(output =>
        {
            foreach (var group in all.SelectMany(value => value.Game.CountryWar.Events).Where(value => value.Kind == "capture" &&
                         value.Season == state.Season && value.Story == state.Story).GroupBy(value => value.City))
                PacketHelper.Nested(output, 1, PacketHelper.Write(row =>
                {
                    PacketHelper.Int(row, 1, group.Key); PacketHelper.Int(row, 2, group.MaxBy(value => value.Sequence)!.Camp);
                    PacketHelper.Int(row, 3, group.Count());
                }));
        }));
    }

    /// <summary>保存发布后同步本人事实，并向同赛期剧本参赛者广播真实夺城结果。</summary>
    /// <param name="session">当前会话。</param><param name="before">提交前。</param><param name="after">提交后。</param><returns>状态任务。</returns>
    private async Task SendCountryWarChangesAsync(ClientSession session, RoleInfo before, RoleInfo after)
    {
        if (!HasCountryWarChanges(before.Game.CountryWar, after.Game.CountryWar)) return;
        HashSet<long> prior = before.Game.CountryWar.Events.Select(value => value.Sequence).ToHashSet();
        CountryWarEventInfo[] captures = after.Game.CountryWar.Events
            .Where(value => value.Kind == "capture" && !prior.Contains(value.Sequence)).ToArray();
        if (captures.Length > 0)
        {
            // 使用准确在线会话和已发布角色快照；广播不获取其他账号门。
            var recipients = ChatRecipients().Select(value => (Peer: value, Role: roles.Find(value.ActorId)))
                .Where(value => value.Role is not null).ToArray();
            foreach (CountryWarEventInfo capture in captures)
            {
                byte[] body = PacketHelper.Write(output =>
                {
                    PacketHelper.Int(output, 1, capture.Story); PacketHelper.Int(output, 2, capture.City);
                    PacketHelper.Int(output, 3, capture.Camp); PacketHelper.Text(output, 4, after.Name);
                    // 首占奖励通过C143/42单独领取；结果包不能凭空发放第二份奖励。
                });
                foreach (var recipient in recipients)
                {
                    CountryWarStateInfo state = CountryWarHelper.Current(recipient.Role!, config);
                    if (state.Season != capture.Season || state.Story != capture.Story) continue;
                    await SendPeerAsync(recipient.Peer, 143, 34, body);
                    await SendCountryWarStateAsync(recipient.Peer, recipient.Role!, peer: true);
                    await SendCountryWarCitiesAsync(recipient.Peer, recipient.Role!, peer: true);
                }
            }
            return;
        }
        await SendCountryWarStateAsync(session, after);
        if (before.Game.CountryWar.Events.Count != after.Game.CountryWar.Events.Count)
            await SendCountryWarCitiesAsync(session, after);
    }

    /// <summary>编码客户端keyValueProto可选双int。</summary>
    /// <param name="key">键。</param><param name="value">值。</param><returns>PB子消息。</returns>
    private static byte[] CountryWarPair(int key, int value) => PacketHelper.Write(output =>
    { PacketHelper.Int(output, 1, key); PacketHelper.Int(output, 2, value); });
}
