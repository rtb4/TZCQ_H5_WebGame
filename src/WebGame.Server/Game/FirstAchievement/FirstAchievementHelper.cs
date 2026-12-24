using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>将已验证的怪物死亡和怪物掉落拾取登记为首杀首获事实。</summary>
internal static class FirstAchievementHelper
{
    internal static readonly int[] Ids = [74, 75, 76, 77];

    /// <summary>读取单个活动的固定目标目录。</summary>
    /// <param name="config">固定配置。</param><param name="id">首杀首获活动号。</param>
    /// <returns>活动配置行集合。</returns>
    public static JsonElement Entries(GameConfig config, int id) => Ids.Contains(id)
        ? config.Entry("ActivityType33Config", id)
        : throw new GameplayException("首杀首获活动编号无效。");

    /// <summary>只接受本地真实击杀及怪物掉落拾取来源，不把普通发奖当成首爆。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定活动配置。</param>
    /// <param name="gameEvent">归属和数量已经校验的业务事件。</param>
    public static void OnEvent(RoleInfo role, GameConfig config, GameplayEvent gameEvent)
    {
        if (gameEvent.Count <= 0 || gameEvent.Kind is not ("monster-kill" or "monster-loot")) return;
        int[] ids = gameEvent.Kind == "monster-kill" ? [76, 77] : [74, 75];
        foreach (int id in ids)
        {
            if (IsOpen(role, config, id) && Entries(config, id).TryGetProperty(
                    gameEvent.Id.ToString(CultureInfo.InvariantCulture), out _))
                role.Game.FirstAchievements.Achieved.Add(Key(id, gameEvent.Id));
        }
    }

    /// <summary>沿用本角色个人日历和系统开放事实，防止活动结束后继续登记或领取。</summary>
    /// <param name="role">角色及个人日历。</param><param name="config">固定配置。</param>
    /// <param name="id">首杀首获活动号。</param><returns>当前活动可用时为真。</returns>
    public static bool IsOpen(RoleInfo role, GameConfig config, int id)
    {
        if (!Ids.Contains(id)) return false;
        JsonElement entry = config.Entry("ActivityConfig", id);
        if (!role.Game.OpenSystems.Contains(entry.GetProperty("openLevel").GetInt32())) return false;
        (int start, int end) = ActivityHelper.Times(role, config, id);
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        return now >= start && now < end;
    }

    /// <summary>验证当前角色可领取目标并在候选内实际发放奖励。</summary>
    /// <param name="role">独立候选。</param><param name="config">活动配置。</param>
    /// <param name="id">活动号。</param><param name="scope">个人1或本服2。</param>
    /// <param name="objectId">已经真实达成的配置目标。</param>
    public static void Claim(RoleInfo role, GameConfig config, int id, int scope, int objectId)
    {
        if (!IsOpen(role, config, id) || scope != (id == 77 ? 2 : 1))
            throw new GameplayException("首杀首获活动或领取范围无效。");
        string key = Key(id, objectId);
        if (!Entries(config, id).TryGetProperty(objectId.ToString(CultureInfo.InvariantCulture), out JsonElement entry) ||
            !role.Game.FirstAchievements.Achieved.Contains(key) || role.Game.FirstAchievements.Claimed.Contains(key) ||
            scope == 2 && !role.Game.FirstAchievements.Winners.Contains(key))
            throw new GameplayException("目标尚未达成、奖励已经领取或本服首位归属其他玩家。");
        string rewardKey = entry.TryGetProperty("worldReward", out _) ? "worldReward" : "reward";
        RewardHelper.Apply(role, config, SponsorHelper.FilterRewards(role, entry.GetProperty(rewardKey)));
        role.Game.FirstAchievements.Claimed.Add(key);
    }

    /// <summary>判断角色此刻是否真的能领取该目标，客户端只把0当作可领取。</summary>
    /// <param name="role">查看目录的角色，离线为空。</param><param name="id">活动号。</param><param name="target">目标编号。</param>
    /// <returns>达成、未领取且满足本服范围时为真。</returns>
    public static bool CanClaim(RoleInfo? role, int id, int target)
    {
        if (role is null) return false;
        string key = Key(id, target);
        FirstAchievementStateInfo state = role.Game.FirstAchievements;
        return state.Achieved.Contains(key) && !state.Claimed.Contains(key) &&
            (id != 77 || state.Winners.Contains(key));
    }

    /// <summary>写入ActivityType33Data.init所读取的fakeId及个人达成列表。</summary>
    /// <param name="role">权威角色。</param><param name="id">活动号。</param><param name="writer">协议正文。</param>
    public static void WriteState(RoleInfo role, int id, GameByteWriter writer)
    {
        var entries = role.Game.FirstAchievements.Achieved.Where(key => TryKey(key, out int activity, out _) &&
                activity == id && id is (74 or 75 or 76)).Order().ToArray();
        writer.Int(0);
        writer.Int(entries.Length);
        foreach (string key in entries)
        {
            _ = TryKey(key, out _, out int target);
            writer.Int(target);
            writer.Int(role.Game.FirstAchievements.Claimed.Contains(key) ? 1 : 0);
        }
    }

    /// <summary>生成不会混淆活动及目标的稳定事实键。</summary>
    /// <param name="id">活动号。</param><param name="target">目标编号。</param><returns>稳定键。</returns>
    public static string Key(int id, int target) => $"{id}:{target}";

    /// <summary>验证存档键，仅允许固定四个活动及正数目标编号。</summary>
    /// <param name="key">事实键。</param><param name="id">解析的活动号。</param>
    /// <param name="target">解析的目标编号。</param><returns>格式正确时为真。</returns>
    public static bool TryKey(string key, out int id, out int target)
    {
        id = target = 0;
        if (string.IsNullOrEmpty(key)) return false;
        string[] parts = key.Split(':');
        return parts.Length == 2 && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out id) &&
            Ids.Contains(id) && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out target) && target > 0;
    }
}
