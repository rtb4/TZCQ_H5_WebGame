using System.Text.Json;
using Google.Protobuf;
using WebGame.Server.AutoPlayProtocol;

namespace WebGame.Server;

/// <summary>保存固定客户端AccDataCC的挂机地图、方案、目标和定时配置。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>按固定KeyboardSet包布局注册挂机相关Protobuf请求。</summary>
    private void RegisterAutoPlayHandlers()
    {
        RegisterProtobuf(140, 14, c2sAccMapChooseSet.Parser, SetAutoPlayMapsAsync, rejectUnknownFields: true);
        RegisterProtobuf(140, 15, c2sAccMapInfo.Parser, SetAutoPlayValueAsync, rejectUnknownFields: true);
        RegisterProtobuf(140, 16, c2sAccMapInfo2.Parser, SetAutoPlayMapsAsync, rejectUnknownFields: true);
        RegisterProtobuf(140, 17, c2sAccMapInfo3.Parser, SetAutoPlaySettingsAsync, rejectUnknownFields: true);
        RegisterEmpty(17, 1, QueryOfflineAutoPlayAsync);
        RegisterBinary(17, 2, SetOfflineAutoPlayMapAsync);
        RegisterBinary(17, 3, ClaimOfflineAutoPlayAsync);
        RegisterBinary(17, 4, SetOfflineAutoPlayTimeAsync);
        RegisterBinary(17, 7, SetOfflineMainTaskAsync);
        RegisterBinary(17, 8, SetOfflineFirstClickAsync);
        RegisterBinary(1, 93, QueryAutoPlayBossesAsync);
    }

    /// <summary>检查离线挂机服务端基础配置，避免初始化请求导致客户端一直等待。</summary>
    /// <param name="session">准确角色会话。</param>
    /// <returns>完成确认的任务。</returns>
    private async Task QueryOfflineAutoPlayAsync(ClientSession session)
    {
        RoleInfo role = roles.Get(session);
        // 待领收益来自真实机器人拾取；此请求只展示，不执行补算或转换。
        await SendAsync(session, 17, 1, OfflineState(role));
        await SendAsync(session, 17, 5, Integers(role.Game.AutoPlay.FirstClick, role.Game.AutoPlay.MainTask, 0));
    }

    /// <summary>将存档方案编码为原生140包下发，包含全部必要字段以满足固定解码器。</summary>
    /// <param name="session">目标会话。</param><param name="role">角色状态快照。</param>
    /// <returns>完整方案发送任务。</returns>
    private async Task SendAutoPlayStateAsync(ClientSession session, RoleInfo role)
    {
        AutoPlayStateInfo state = role.Game.AutoPlay;
        s2cAccMapChooseInfo maps = new();
        foreach (AutoPlayMapInfo item in state.Maps)
        {
            JsonElement configMap = config.Table("InstanceConfig").GetProperty(item.InstanceId.ToString());
            _ = AutoPlayHelper.TryMap(config, item.InstanceId, item.SceneId, item.HeightLevelMap != 0,
                out JsonElement rawMap, out JsonElement group);
            AccMapChooseProto row = new()
            {
                Sort = 0, CaseIdx = item.CaseIndex, MapIdx = item.MapIndex, Index = item.Index,
                IslandName = group.GetProperty("name").GetString() ?? "", ScId = item.SceneId, FbId = item.InstanceId,
                MapName = configMap.TryGetProperty("name", out JsonElement name) ? name.GetString() ?? "" : "",
                IsLeadBoss = item.IsLeadBoss, UnLock = true, HeightLvMap = item.HeightLevelMap,
                LeaveMapTime = item.LeaveMapTime
            };
            if (rawMap.GetArrayLength() > 3 && rawMap[3].ValueKind == JsonValueKind.Array)
                foreach (JsonElement reward in rawMap[3].EnumerateArray())
                    row.Cost.Add(new RewardProto { Id = reward.GetProperty("id").GetInt32(),
                        Type = reward.GetProperty("type").GetInt32(), Count = reward.GetProperty("count").GetInt32() });
            maps.AccMapInfo.Add(row);
        }
        await SendAsync(session, 140, 14, maps.ToByteArray());
        s2cAccMapInfo values = new();
        foreach ((int key, int value) in state.Values)
            values.Info.Add(new KeyValueProto { Key = key, Value = value });
        await SendAsync(session, 140, 15, values.ToByteArray());
        s2cAccMapInfo2 autoMaps = new();
        foreach ((int key, List<int> array) in state.AutoPlayMaps)
        {
            KeyIntArrayProto row = new() { Key = key };
            row.Array.Add(array);
            autoMaps.Value.Add(row);
        }
        await SendAsync(session, 140, 16, autoMaps.ToByteArray());
        s2cAccMapInfo3 settings = new();
        foreach ((int key, AutoPlaySettingInfo setting) in state.Settings)
        {
            AccMapInfoProto row = new() { Key = key, Use = setting.Use, Value = setting.Value };
            row.ValueStr.Add(setting.ValueStrings);
            settings.Value.Add(row);
        }
        await SendAsync(session, 140, 17, settings.ToByteArray());
    }

    /// <summary>方案提交后推送原生挂机状态，保障客户端设置立即与持久事实一致。</summary>
    /// <param name="session">准确角色会话。</param><param name="before">提交前快照。</param>
    /// <param name="after">成功保存后的快照。</param>
    /// <returns>状态差分发送任务。</returns>
    private Task SendAutoPlayChangesAsync(ClientSession session, RoleInfo before, RoleInfo after) =>
        AutoPlayEquals(before.Game.AutoPlay, after.Game.AutoPlay) ? Task.CompletedTask :
            SendAutoPlayStateAsync(session, after);

    /// <summary>提交经固定地图开放条件校验的挂机地图列表。</summary>
    /// <param name="session">准确会话。</param><param name="request">地图方案请求。</param>
    /// <returns>保存及原生状态同步任务。</returns>
    private async Task SetAutoPlayMapsAsync(ClientSession session, c2sAccMapChooseSet request)
    {
        await CommitGameplayAsync(session, role => AutoPlayHelper.SetMaps(role, config, request));
    }

    /// <summary>保存挂机状态编号与选怪目标，仅接受固定枚举值。</summary>
    /// <param name="session">准确会话。</param><param name="request">键值状态。</param>
    /// <returns>状态通知任务。</returns>
    private async Task SetAutoPlayValueAsync(ClientSession session, c2sAccMapInfo request)
    {
        if (request.Key == 2 && (request.Value is < 0 or > 2) ||
            request.Key is < 1 or > 9 || request.Value is < 0 or > 100000)
            throw new GameplayException("挂机状态值无效。");
        if (request.Key == 1 && request.Value is < 0 or > 1 ||
            request.Key == 9 && request.Value is < 0 or > 2 ||
            request.Key is 4 or 5 or 6 or 7 or 8 && request.Value is < 0 or > 1)
            throw new GameplayException("挂机状态枚举无效。");
        if (request.Key is 3 or 6 && request.Value != 0)
            throw new GameplayException("跨服自动玩法尚未开放。");
        await CommitGameplayAsync(session, role =>
        {
            role.Game.AutoPlay.Values[request.Key] = request.Value;
            if (request.Key == 2) role.Game.AutoPlay.TargetType = request.Value;
        });
    }

    /// <summary>保存客户端逐大陆自动玩法开关列表。</summary>
    /// <param name="session">准确会话。</param><param name="request">大陆到开关数组映射。</param>
    /// <returns>状态通知任务。</returns>
    private async Task SetAutoPlayMapsAsync(ClientSession session, c2sAccMapInfo2 request)
    {
        if (request.Info.Count > 32 || request.Info.Any(row => row.Key is < 0 or > 31 ||
                row.Array.Count > 128 || row.Array.Any(value => value is < 0 or > 1)))
            throw new GameplayException("挂机玩法方案无效。");
        if (request.Info.Select(row => row.Key).Distinct().Count() != request.Info.Count)
            throw new GameplayException("挂机玩法方案存在重复大陆组。");
        // 当前固定AccPlayConfig全为跨服活动；显式拒绝启用，保留关闭状态供本地方案恢复。
        if (request.Info.Any(row => row.Array.Any(value => value != 0)))
            throw new GameplayException("当前配置中的跨服挂机活动未开放。");
        await CommitGameplayAsync(session, role =>
            role.Game.AutoPlay.AutoPlayMaps = request.Info.ToDictionary(row => row.Key, row => row.Array.ToList()));
    }

    /// <summary>依照AccSettingConfig限制保存七项定时设置。</summary>
    /// <param name="session">准确会话。</param><param name="request">完整或部分设置列表。</param>
    /// <returns>状态通知任务。</returns>
    private async Task SetAutoPlaySettingsAsync(ClientSession session, c2sAccMapInfo3 request)
    {
        if (request.Info.Count > 7 || request.Info.Any(item => item.Key is < 1 or > 7 ||
                item.Use is < 0 or > 1 || item.Value is < 0 or > 100000 || item.ValueStr.Count > 8))
            throw new GameplayException("挂机定时设置无效。");
        await CommitGameplayAsync(session, role =>
        {
            foreach (AccMapInfoProto item in request.Info)
            {
                AutoPlaySettingInfo setting = new()
                {
                    Use = item.Use, Value = item.Value, ValueStrings = item.ValueStr.ToList()
                };
                int group = item.Key <= 4 ? 1 : item.Key <= 6 ? 2 : 3;
                JsonElement definition = config.Table("AccSettingConfig").GetProperty(group.ToString())
                    .GetProperty(item.Key.ToString());
                JsonElement limit = definition.GetProperty("limit");
                if (item.Key == 7)
                {
                    if (setting.ValueStrings.Count != 2 ||
                        !int.TryParse(setting.ValueStrings[0], out int hour) || hour is < 0 or > 23 ||
                        !int.TryParse(setting.ValueStrings[1], out int minute) || minute is < 0 or > 59)
                        throw new GameplayException("挂机定时时刻无效。");
                }
                else if (setting.Value < limit.GetProperty("min").GetInt32() ||
                    setting.Value > limit.GetProperty("max").GetInt32() || setting.ValueStrings.Count != 0)
                    throw new GameplayException("挂机设置超出配置允许范围。");
                role.Game.AutoPlay.Settings[item.Key] = setting;
            }
        });
    }

    /// <summary>按模块790591的四int头、地图列表及两组ID/double数量编码真实待领收益。</summary>
    /// <param name="role">角色状态。</param><returns>离线挂机原生正文。</returns>
    private static byte[] OfflineState(RoleInfo role)
    {
        OfflineHangupStateInfo state = role.Game.OfflineHangup;
        using GameByteWriter writer = new();
        writer.Int(checked((int)state.AccumulatedSeconds));
        writer.Int(state.RecycledCount);
        writer.Int(state.SmeltedCount);
        writer.Int(role.Game.AutoPlay.OfflineMaps.Count);
        foreach (int id in role.Game.AutoPlay.OfflineMaps) writer.Int(id);
        writer.Int(state.Currencies.Count);
        foreach (CurrencyInfo currency in state.Currencies)
        {
            writer.Int(currency.Type);
            writer.Double(currency.Amount);
        }
        var items = state.Items.GroupBy(item => item.ItemId)
            .Select(group => (Id: group.Key, Count: group.Sum(item => (long)item.Count))).ToArray();
        writer.Int(items.Length);
        foreach (var item in items)
        {
            writer.Int(item.Id);
            writer.Double(item.Count);
        }
        return writer.ToArray();
    }

    /// <summary>保存经过固定地图门槛验证的离线地图增删，并发送完整权威列表结束客户端队列。</summary>
    /// <param name="session">准确会话。</param><param name="body">副本编号和增删标志。</param>
    /// <returns>保存及17/2确认。</returns>
    private async Task SetOfflineAutoPlayMapAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 8) throw new InvalidDataException("离线挂机地图正文长度无效。");
        int id = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(body);
        int add = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        if (add is < 0 or > 1) throw new GameplayException("离线挂机地图操作无效。");
        RoleInfo after = await CommitGameplayAsync(session, role =>
        {
            if (!config.Table("HangUpSceneConfig").TryGetProperty(id.ToString(), out JsonElement definition))
                throw new GameplayException("该地图未配置离线挂机。");
            if (add == 0) role.Game.AutoPlay.OfflineMaps.Remove(id);
            else
            {
                GameplayConditionHelper.Require(role, config, definition.GetProperty("cond"));
                if (!role.Game.AutoPlay.OfflineMaps.Contains(id))
                {
                    if (role.Game.AutoPlay.OfflineMaps.Count >= 6)
                        throw new GameplayException("离线挂机地图数量已满。");
                    role.Game.AutoPlay.OfflineMaps.Add(id);
                }
            }
        });
        await SendAsync(session, 17, 2, Integers(new[] { after.Game.AutoPlay.OfflineMaps.Count }
            .Concat(after.Game.AutoPlay.OfflineMaps).Append(1).ToArray()));
    }

    /// <summary>原子转换真实待领实例、扣灵符和转包；任何失败均保留原待领收益。</summary>
    /// <param name="session">准确会话。</param><param name="body">客户端回收与熔炼选择。</param>
    /// <returns>成功提交后发送清空的权威收益；重复领取不重复扣费或发物。</returns>
    private async Task ClaimOfflineAutoPlayAsync(ClientSession session, byte[] body)
    {
        if (body.Length < 8 || body.Length > 8192 || body.Length % 4 != 0)
            throw new InvalidDataException("离线领取正文长度无效。");
        int offset = 0;
        List<(int ItemId, int Count)>[] choices = [[], []];
        // 客户端仅上报配置ID与数量；后续必须解析成已经保存的真实实例。
        for (int list = 0; list < 2; list++)
        {
            if (offset + 4 > body.Length) throw new InvalidDataException("离线领取列表缺失。");
            int count = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(offset));
            offset += 4;
            if (count < 0 || count > 500 || count * 8 > body.Length - offset)
                throw new InvalidDataException("离线领取列表数量无效。");
            for (int index = 0; index < count; index++)
            {
                choices[list].Add((
                    System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(offset)),
                    System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(offset + 4))));
                offset += 8;
            }
        }
        if (offset != body.Length) throw new InvalidDataException("离线领取正文尾部无效。");
        RoleInfo before = roles.Get(session);
        if (before.Game.OfflineHangup.Items.Count == 0 && before.Game.OfflineHangup.Currencies.Count == 0)
        {
            // 只有运行时间而没有待领经济收益时允许清空轮次，但不收取领取费用。
            RoleInfo empty = before.Game.OfflineHangup.AccumulatedSeconds == 0 ? before :
                await CommitGameplayAsync(session, role => role.Game.OfflineHangup = new OfflineHangupStateInfo());
            await SendAsync(session, 17, 1, OfflineState(empty));
            return;
        }
        RoleInfo after = await CommitGameplayAsync(session, role =>
        {
            OfflineConvertItems(role, choices[0], choices[1], out _, out _);
            OfflineHangupStateInfo state = role.Game.OfflineHangup;
            long minutes = state.AccumulatedSeconds / 60;
            RewardInfo[] costs = RewardHelper.Read(config.Table("HangupBaseConfig").GetProperty("cost"));
            if (minutes > 0)
                RewardHelper.Consume(role, config, costs.Select(cost => cost with { Count = checked(cost.Count * minutes) }));
            ItemInfo[] items = state.Items.ToArray();
            // 先在候选中撤销待领所有权，转入主包时保留完整实例UID。
            state.Items.Clear();
            foreach (ItemInfo item in items) OfflineHangupHelper.ClaimInstance(role, config, item);
            RewardHelper.Apply(role, config, state.Currencies.Select(value => new RewardInfo(0, value.Type, value.Amount)));
            role.Game.OfflineHangup = new OfflineHangupStateInfo();
        });
        await SendAsync(session, 17, 1, OfflineState(after));
    }

    /// <summary>持久化原生自动换图间隔。</summary>
    /// <param name="session">准确会话。</param><param name="body">一个非负秒数。</param>
    /// <returns>保存任务。</returns>
    private async Task SetOfflineAutoPlayTimeAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4) throw new InvalidDataException("离线换图设置长度无效。");
        int value = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(body);
        if (value is < 0 or > 86400) throw new GameplayException("离线换图间隔无效。");
        await CommitGameplayAsync(session, role => role.Game.AutoPlay.OfflineChangeTime = value);
    }

    /// <summary>保存主线挂机开关并回复原生17/7。</summary>
    /// <param name="session">准确会话。</param><param name="body">一个开关。</param>
    /// <returns>保存及回执。</returns>
    private async Task SetOfflineMainTaskAsync(ClientSession session, byte[] body)
    {
        int value = ReadAutoPlayFlag(body);
        await CommitGameplayAsync(session, role => role.Game.AutoPlay.MainTask = value);
        await SendAsync(session, 17, 7, Integers(value));
    }

    /// <summary>保存首次点击事实，重登后17/5按该事实恢复红点。</summary>
    /// <param name="session">准确会话。</param><param name="body">一个开关。</param>
    /// <returns>保存任务。</returns>
    private async Task SetOfflineFirstClickAsync(ClientSession session, byte[] body)
    {
        int value = ReadAutoPlayFlag(body);
        await CommitGameplayAsync(session, role => role.Game.AutoPlay.FirstClick = value);
    }

    /// <summary>严格读取自定义二进制布尔开关。</summary>
    /// <param name="body">四字节正文。</param><returns>0或1。</returns>
    private static int ReadAutoPlayFlag(byte[] body)
    {
        if (body.Length != 4) throw new InvalidDataException("挂机开关长度无效。");
        int value = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(body);
        if (value is < 0 or > 1) throw new GameplayException("挂机开关值无效。");
        return value;
    }

    /// <summary>比较两份挂机事实，避免无关保存触发重复下发。</summary>
    /// <param name="left">旧状态。</param><param name="right">新状态。</param>
    /// <returns>内容相同时为真。</returns>
    private static bool AutoPlayEquals(AutoPlayStateInfo left, AutoPlayStateInfo right) =>
        Newtonsoft.Json.JsonConvert.SerializeObject(left) == Newtonsoft.Json.JsonConvert.SerializeObject(right);

    /// <summary>编码自定义离线包的小端整数列表。</summary>
    /// <param name="values">待编码整数。</param><returns>协议正文。</returns>
    private static byte[] BinaryIntBytes(IReadOnlyList<int> values)
    {
        byte[] body = new byte[values.Count * sizeof(int)];
        for (int i = 0; i < values.Count; i++)
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(i * sizeof(int)), values[i]);
        return body;
    }
}
