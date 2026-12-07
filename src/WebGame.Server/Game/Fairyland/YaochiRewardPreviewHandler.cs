using System.Globalization;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using Google.Protobuf;
using WebGame.Server.YaochiRewardProtocol;

namespace WebGame.Server;

/// <summary>提供客户端首领面板使用的怪物奖励预览，瑶池按本地确认规则扩展相邻阶位。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>注册客户端固定关卡包S1/175奖励预览请求。</summary>
    private void RegisterYaochiRewardPreviewHandlers() =>
        RegisterProtobuf(1, 175, c2sMonsterReward.Parser, QueryMonsterRewardPreviewAsync,
            rejectUnknownFields: true);

    /// <summary>读取怪物奖励预览；仅瑶池神女候选扩充低一阶，其他怪物保留配置候选。</summary>
    /// <param name="session">准确请求会话。</param><param name="request">客户端指定的怪物模板编号。</param>
    /// <returns>S1/175怪物编号及奖励列表。</returns>
    private Task QueryMonsterRewardPreviewAsync(ClientSession session, c2sMonsterReward request)
    {
        if (request.Id <= 0 ||
            !config.Table("MonstersConfig").TryGetProperty(MonsterPreviewKey(request.Id), out JsonElement monster))
            throw new GameplayException("怪物奖励预览编号无效。");

        s2cMonsterReward response = new() { Id = request.Id };
        bool yaochi = TryFindYaochiMonster(request.Id, out int instance, out int scene);
        if (yaochi)
        {
            // 用户确认的本地规则：神女上下阶作为八选一候选；水域宝石仍保留原配置展示。
            foreach (int itemId in YaochiFairylandHelper.GoddessDropGroup(
                         config, instance, scene, request.Id))
                response.Rewards.Add(new RewardProto { Type = 1, Id = itemId, Count = 1 });
        }
        AddConfiguredMonsterPreviewRewards(response, monster, yaochi);
        return SendAsync(session, 1, 175, response.ToByteArray());
    }

    /// <summary>按准确瑶池目录定位全局唯一怪物模板，不从编号前缀或名称推断地图。</summary>
    /// <param name="monsterId">已由MonstersConfig确认的怪物模板编号。</param>
    /// <param name="instance">找到时输出其副本编号。</param><param name="scene">找到时输出其场景编号。</param>
    /// <returns>模板属于瑶池二十图目录时为真。</returns>
    private bool TryFindYaochiMonster(int monsterId, out int instance, out int scene)
    {
        JsonElement instances = config.Table("InstanceConfig");
        for (int value = 198001; value <= 198020; value++)
        {
            JsonElement entry = instances.GetProperty(MonsterPreviewKey(value));
            if (!entry.TryGetProperty("minMapShowIds", out JsonElement ids) ||
                !ids.EnumerateArray().Any(id => id.GetInt32() == monsterId))
                continue;
            instance = value;
            scene = checked(value - 171089);
            return YaochiFairylandHelper.IsMap(instance, scene);
        }
        instance = 0;
        scene = 0;
        return false;
    }

    /// <summary>加入原怪物的简单配置奖励，瑶池只跳过已扩充的神女并保留水域宝石。</summary>
    /// <param name="response">待编码的预览响应。</param><param name="monster">固定怪物配置。</param>
    /// <param name="goddessExpanded">本次已加入完整神女候选时为真。</param>
    private void AddConfiguredMonsterPreviewRewards(s2cMonsterReward response, JsonElement monster,
        bool goddessExpanded)
    {
        if (!monster.TryGetProperty("award", out JsonElement awards) ||
            awards.ValueKind != JsonValueKind.Array)
            return;
        foreach (JsonElement reward in awards.EnumerateArray())
        {
            if (!TryReadPreviewReward(reward, out RewardProto? parsed) ||
                goddessExpanded && parsed.Type == 1 &&
                YaochiFairylandHelper.GoddessPosition(config, parsed.Id) != 0)
                continue;
            response.Rewards.Add(parsed);
        }
    }

    /// <summary>仅接受客户端预览协议可表达且服务器有对应配置的简单奖励项。</summary>
    /// <param name="reward">MonstersConfig.award中的原始候选。</param>
    /// <param name="result">合法候选的生成协议项。</param>
    /// <returns>type、id、count完整有效且可编码时为真。</returns>
    private bool TryReadPreviewReward(JsonElement reward, [NotNullWhen(true)] out RewardProto? result)
    {
        result = null;
        if (reward.ValueKind != JsonValueKind.Object ||
            !reward.TryGetProperty("type", out JsonElement typeValue) || typeValue.ValueKind != JsonValueKind.Number ||
            !typeValue.TryGetInt32(out int type) ||
            !reward.TryGetProperty("id", out JsonElement idValue) || idValue.ValueKind != JsonValueKind.Number ||
            !idValue.TryGetInt32(out int id) ||
            !reward.TryGetProperty("count", out JsonElement countValue) ||
            countValue.ValueKind != JsonValueKind.Number || !countValue.TryGetInt32(out int count) ||
            type is not (0 or 1) || id < 0 || type == 1 && id == 0 || count <= 0)
            return false;
        string table = type == 1 ? "ItemConfig" : "MoneyConfig";
        // type0/id0是现有奖励约定中的经验，不需要MoneyConfig中的货币条目。
        if (!(type == 0 && id == 0) && !config.Table(table).TryGetProperty(MonsterPreviewKey(id), out _))
            return false;
        result = new RewardProto { Type = type, Id = id, Count = count };
        return true;
    }

    /// <summary>按不变区域性转换配置主键。</summary>
    /// <param name="value">怪物或物品编号。</param><returns>十进制JSON键。</returns>
    private static string MonsterPreviewKey(int value) => value.ToString(CultureInfo.InvariantCulture);
}
