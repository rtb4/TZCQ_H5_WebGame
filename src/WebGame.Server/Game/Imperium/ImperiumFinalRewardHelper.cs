using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 皇图霸业终占奖励（finalOverlord/finalVassal）赛季结算与邮箱发放：
/// 依据 ImperiumTabConfig[7].contentArr 第3段「终占奖励：赛季结算时，根据本联盟最终占领的城池给本联盟参与过活动的勇士发放奖励」、
/// ImperiumBaseConfig.allianceHelpStrArr 第5条「宗主国成员领取全额每日、终占、农田奖励；藩国成员可领取50%的上述奖励」、
/// ImperiumMapConfig 中 29 个配置了 finalOverlord/finalVassal 的可占领节点（皇城1/主城4/墟8/关16）与客户端
/// ImperialFinalOccupyRewardPanel/ImperialFinalOccupyRewardItem/ImperialRewardPreviewWin 奖励预览（htby_jlyl2 终占奖励、htby_jlyl3 藩国 50%）。
/// 赛季结束（ImperiumSeasonConfig EndUnix）后首次 Imperium 请求（AdvanceImperiumSnapshotAsync）惰性计算结算快照：
/// 对公共记录 Dispatches/Attackers 中本赛季真实派过兵（CampId 1..16）且仍存在的角色，按其所在联盟最终占领的全部配置城池
/// 合并 finalOverlord（宗主国/未结盟成员）或 finalVassal（藩国成员）为一条 ImperiumPublicInfo.FinalRewards 快照，
/// 并在 ImperiumPublicInfo.FinalSettles 写入赛季结算标记（均不随新赛季清理）。
/// 角色随后经 C147/1（客户端登录自动发送的基础信息请求）时在 CommitGameplayAsync 候选内调用 MailHelper.Add
/// 幂等投递系统邮件（deliveryKey=imperium-final:{seasonId}:{actorId}，发送时间=赛季结束 EndUnix），
/// 客户端 UserMail 系统 8 接收 S8/1/S8/5 可读正文并 C8/4 领取附件（真实物品发放）。
/// 同一结算时机一并计算皇城个人归属奖励（finalMaxTroops）：轩辕皇城最终归属阵营中该赛季公共派兵累计最高的角色
/// （客户端终占大奖面板皇城条目「赛季派兵最高者专属」），写入 ImperiumPublicInfo.FinalPersonalRewards，
/// C147/1 时以独立系统邮件（deliveryKey=imperium-final-personal:{seasonId}:{actorId}）幂等投递。
/// 同一结算时机一并计算天下共主奖励（ImperiumTabConfig[7]「同时占领四大主城+轩辕皇城时，联盟的国王即可成为天下共主，
/// 领取专属坐骑和称号」；客户端 ImperialUltimateRowBuilder/ImperialUltimateRewardPanel 以四大主城+轩辕皇城 5 行为目标、
/// 同联盟占领计数满 5/5、奖励 ImperiumBaseConfig.txgzRewards 与 finalKing=887）：
/// 5 座目标节点最终归属同属一个联盟（同阵营或已结盟）时，该联盟国王（宗主国阵营赛季累计派兵第一名，同值 ActorId 升序）
/// 写入 ImperiumPublicInfo.FinalUltimateRewards，C147/1 时以独立系统邮件（deliveryKey=imperium-ultimate:{seasonId}:{actorId}）幂等投递。
/// 断路保护（ImperiumBreakHelper）、归属加成（ImperiumBelongHelper）、士气加成（ImperiumMoraleHelper）、兵力（驻军/兵力补充）系统（ImperiumTroopsHelper：secondRecover=7/分钟自然恢复、limitTroops+581 上限、每日24点清除超限、征兵令、147/1 lastRecoverTime）均已实现。
/// 赛季排名奖励（ImperiumTroopsRewardsConfig，客户端 ImperialRankPanel/ImperialTroopRewardBuilder）：
/// 赛季结束时按个人赛季派兵累计（147/19 同源：角色存档 SeasonTroops 优先、公共 Dispatches 累计兜底）降序、
/// 同值 ActorId 升序排名 rank 1..N；名次落在配置档位 rank 区间且累计派兵总数严格大于该档 traget 时，
/// 写入 ImperiumPublicInfo.FinalRankRewards（每赛季每获奖角色一条），C147/1 时以独立系统邮件
/// （deliveryKey=imperium-rank:{seasonId}:{actorId}）幂等投递。
/// </summary>
internal static class ImperiumFinalRewardHelper
{
    /// <summary>终占奖励邮件交付键前缀（MailStateInfo.DeliveryKeys 去重）。</summary>
    public const string DeliveryPrefix = "imperium-final:";

    /// <summary>终占奖励系统邮件标题。</summary>
    public const string MailTitle = "皇图霸业终占奖励";

    /// <summary>皇城个人归属奖励邮件交付键前缀（MailStateInfo.DeliveryKeys 去重）。</summary>
    public const string DeliveryPersonalPrefix = "imperium-final-personal:";

    /// <summary>皇城个人归属奖励系统邮件标题。</summary>
    public const string MailTitlePersonal = "皇图霸业皇城个人归属奖励";

    /// <summary>天下共主奖励邮件交付键前缀（MailStateInfo.DeliveryKeys 去重）。</summary>
    public const string DeliveryUltimatePrefix = "imperium-ultimate:";

    /// <summary>天下共主奖励系统邮件标题（客户端 ImperialUltimateRewardPanel name=天下共主）。</summary>
    public const string MailTitleUltimate = "皇图霸业天下共主奖励";

    /// <summary>赛季排名奖励邮件交付键前缀（MailStateInfo.DeliveryKeys 去重）。</summary>
    public const string DeliveryRankPrefix = "imperium-rank:";

    /// <summary>赛季排名奖励系统邮件标题（客户端 ImperialRankPanel name=赛季排行）。</summary>
    public const string MailTitleRank = "皇图霸业赛季排名奖励";

    /// <summary>ImperiumBaseConfig.finalKing 缺省值（本服配置 finalKing=887，随邮件正文模板说明记录）。</summary>
    public const int DefaultFinalKing = 887;

    /// <summary>合并奖励文本最大长度（与 ImperiumPublicState.IsValidFinalRewardsText 一致）。</summary>
    private const int MaxRewardsTextLength = 4000;

    /// <summary>配置了终占奖励的城池最终状态快照。</summary>
    private sealed class CityFinal
    {
        public int NodeId;
        public int OwnerCampId;
        public RewardInfo[] Overlord = [];
        public RewardInfo[] Vassal = [];
    }

    /// <summary>参与角色的公共派兵事实（最新派兵阵营）。</summary>
    private sealed class Participant
    {
        public long ActorId;
        public int CampId;
        public long LatestAt;
    }

    /// <summary>解析配置奖励数组：字段缺失或空数组合法（返回空数组）；非空必须是合法正数奖励。</summary>
    /// <param name="row">ImperiumMapConfig 节点行。</param>
    /// <param name="name">finalOverlord / finalVassal。</param>
    /// <param name="rewards">解析后的奖励。</param>
    /// <returns>配置合法时为 true。</returns>
    private static bool TryArray(JsonElement row, string name, out RewardInfo[] rewards)
    {
        rewards = [];
        if (!row.TryGetProperty(name, out JsonElement array))
            return true;
        if (array.ValueKind != JsonValueKind.Array)
            return false;
        if (array.GetArrayLength() == 0)
            return true;
        RewardInfo[] parsed;
        try
        {
            parsed = RewardHelper.Read(array);
        }
        catch (Exception)
        {
            return false;
        }
        if (parsed.Length == 0 || parsed.Any(reward =>
                reward.Count <= 0 || reward.Id <= 0 || reward.Type is not (0 or 1) ||
                reward.Count > (reward.Type == 1 ? int.MaxValue : BagHelper.MaximumExactInteger)))
            return false;
        rewards = parsed;
        return true;
    }

    /// <summary>读取 ImperiumMapConfig 的整数配置字段，缺失返回 0。</summary>
    private static int Int(JsonElement row, string name) =>
        row.TryGetProperty(name, out JsonElement value) && value.TryGetInt32(out int result) ? result : 0;

    /// <summary>读取 ImperiumBaseConfig.finalMaxTroops 皇城个人归属奖励配置（缺失/空/非法返回空数组）。</summary>
    private static RewardInfo[] PersonalRewards(GameConfig config) =>
        TryArray(config.Table("ImperiumBaseConfig"), "finalMaxTroops", out RewardInfo[] rewards) ? rewards : [];

    /// <summary>枚举配置中轩辕皇城（nodeType=1）的节点与最终归属阵营；无归属返回 ownerCampId=0。</summary>
    private static (int NodeId, int OwnerCampId) KingCityFinal(ImperiumPublicState.State state, GameConfig config, int seasonId)
    {
        foreach ((int nodeId, JsonElement row) in ImperiumMapHelper.Nodes(config))
        {
            if (Int(row, "nodeType") != 1)
                continue;
            ImperiumPublicState.CityRecord? city = state.Cities.FirstOrDefault(value =>
                value.SeasonId == seasonId && value.NodeId == nodeId);
            int owner = city is not null && city.OwnerCampId > 0 ? city.OwnerCampId : Int(row, "initialCampId");
            return (nodeId, owner is >= 1 and <= 16 ? owner : 0);
        }
        return (0, 0);
    }

    /// <summary>
    /// 指定阵营在该赛季公共派兵记录（ImperiumPublicInfo.Dispatches）中累计 Troops 最高的角色
    /// （同值 ActorId 升序），角色须仍存在且累计 &gt; 0。采用公共 Dispatches 而非角色当前存档 SeasonTroops，
    /// 避免新赛季重置/领奖期后失效。用于皇城个人归属（归属阵营派兵最高者）与天下共主（联盟宗主国国王）。
    /// </summary>
    private static long CampTopDispatcher(ImperiumPublicState.State state, int seasonId, int campId,
        IReadOnlyList<RoleInfo> roles)
    {
        Dictionary<long, long> totals = [];
        foreach (ImperiumPublicState.DispatchRecord record in state.Dispatches.Where(value =>
                     value.SeasonId == seasonId && value.CampId == campId))
        {
            if (record.ActorId <= 0 || record.ActorId > 9007199254740991L || record.Troops <= 0)
                continue;
            if (!roles.Any(role => role.ActorId == record.ActorId))
                continue;
            totals[record.ActorId] = totals.GetValueOrDefault(record.ActorId) + record.Troops;
        }
        return totals.Where(item => item.Value > 0)
            .OrderByDescending(item => item.Value).ThenBy(item => item.Key)
            .Select(item => item.Key).FirstOrDefault();
    }

    /// <summary>
    /// 皇城最终归属阵营中该赛季公共派兵累计兵力最高的角色（同值 ActorId 升序），获奖角色须仍存在且累计 &gt; 0。
    /// 采用公共 Dispatches（赛季内真实派兵兵力 Troops 累加）而非角色当前存档 SeasonTroops，避免新赛季重置/领奖期后失效。
    /// </summary>
    private static long KingCityTopDispatcher(ImperiumPublicState.State state, int seasonId, int campId,
        IReadOnlyList<RoleInfo> roles) => CampTopDispatcher(state, seasonId, campId, roles);

    /// <summary>读取 ImperiumBaseConfig.finalKing（天下共主邮件模板/标识，配置缺失回退 887）。</summary>
    public static int FinalKing(GameConfig config)
    {
        int value = Int(config.Table("ImperiumBaseConfig"), "finalKing");
        return value > 0 ? value : DefaultFinalKing;
    }

    /// <summary>读取 ImperiumBaseConfig.txgzRewards 天下共主奖励配置（专属坐骑 10847 与称号 380487；缺失/空/非法返回空数组）。</summary>
    private static RewardInfo[] UltimateRewards(GameConfig config) =>
        TryArray(config.Table("ImperiumBaseConfig"), "txgzRewards", out RewardInfo[] rewards) ? rewards : [];

    /// <summary>
    /// 天下共主目标节点：与客户端 ImperialUltimateRowBuilder.buildData 一致，枚举 ImperiumMapConfig 中
    /// nodeType=kingCity(1) 与 mainCity(2) 的节点（轩辕皇城 1001 + 四大主城 1101..1104 共 5 个），
    /// 按 nodeType 升序、nodeId 升序排列，并带出配置初始归属 initialCampId（未占领回退值）。
    /// </summary>
    private static List<(int NodeId, int NodeType, int InitialCampId)> UltimateGoals(GameConfig config) =>
        ImperiumMapHelper.Nodes(config)
            .Select(pair => (NodeId: pair.NodeId, NodeType: Int(pair.Row, "nodeType"),
                InitialCampId: Int(pair.Row, "initialCampId")))
            .Where(goal => goal.NodeType is 1 or 2)
            .OrderBy(goal => goal.NodeType).ThenBy(goal => goal.NodeId)
            .ToList();

    /// <summary>ImperiumTroopsRewardsConfig 赛季排名奖励档位（rank 区间 + traget 门槛 + rewards）。</summary>
    private sealed class RankTier
    {
        public int Id;
        public int RankLow;
        public int RankHigh;
        public int Target;
        public RewardInfo[] Rewards = [];
    }

    /// <summary>
    /// 解析 ImperiumTroopsRewardsConfig 档位：每档含 id、rank=[下限,上限]（1..999）、traget（总派遣兵力门槛）、
    /// rewards（非空合法奖励）；非法或缺失字段的档位跳过，按 rank 下限升序排列供匹配与诊断。
    /// </summary>
    private static List<RankTier> RankTiers(GameConfig config)
    {
        List<RankTier> tiers = [];
        try
        {
            foreach (JsonProperty pair in config.Table("ImperiumTroopsRewardsConfig").EnumerateObject())
            {
                JsonElement row = pair.Value;
                if (row.ValueKind != JsonValueKind.Object)
                    continue;
                int id = Int(row, "id");
                int target = Int(row, "traget");
                if (id <= 0 || target <= 0 || !row.TryGetProperty("rank", out JsonElement rank) ||
                    rank.ValueKind != JsonValueKind.Array)
                    continue;
                int[] bounds = rank.EnumerateArray().Select(value => value.TryGetInt32(out int parsed) ? parsed : 0)
                    .ToArray();
                if (bounds.Length < 2 || bounds[0] < 1 || bounds[1] < bounds[0] || bounds[1] > 999)
                    continue;
                if (tiers.Any(tier => tier.Id == id))
                    continue;
                if (!TryArray(row, "rewards", out RewardInfo[] rewards) || rewards.Length == 0)
                    continue;
                tiers.Add(new RankTier { Id = id, RankLow = bounds[0], RankHigh = bounds[1], Target = target, Rewards = rewards });
            }
        }
        catch (Exception)
        {
            return [];
        }
        return tiers.OrderBy(tier => tier.RankLow).ThenBy(tier => tier.Id).ToList();
    }

    /// <summary>
    /// 角色在指定赛季的个人累计派兵总数：优先角色存档 ImperiumTroops（SeasonId==赛季 且 SeasonTroops&gt;0，147/19 同源），
    /// 与公共 Dispatches 该赛季该角色 Troops 累计取较大值（新赛季重置角色存档后仍可依公共派兵事实结算）。
    /// </summary>
    private static int RankTroops(ImperiumPublicState.State state, int seasonId, RoleInfo role)
    {
        ImperiumTroopsStateInfo? personal = role.Game.ImperiumTroops;
        int archived = personal is not null && personal.SeasonId == seasonId && personal.SeasonTroops > 0
            ? personal.SeasonTroops : 0;
        long total = 0;
        foreach (ImperiumPublicState.DispatchRecord record in state.Dispatches.Where(value =>
                     value.SeasonId == seasonId && value.ActorId == role.ActorId && value.Troops > 0))
            total += record.Troops;
        int fromPublic = total > int.MaxValue ? int.MaxValue : (int)total;
        return Math.Max(archived, fromPublic);
    }

    /// <summary>角色在指定赛季的权威阵营：优先角色存档 ImperiumCamp（SeasonId==赛季 且 CampId 1..16），否则公共 Dispatches 最新阵营。</summary>
    private static int SeasonCampId(ImperiumPublicState.State state, int seasonId, RoleInfo role)
    {
        ImperiumCampStateInfo? camp = role.Game.ImperiumCamp;
        if (camp is not null && camp.SeasonId == seasonId && camp.CampId is >= 1 and <= 16)
            return camp.CampId;
        ImperiumPublicState.DispatchRecord? latest = state.Dispatches
            .Where(value => value.SeasonId == seasonId && value.ActorId == role.ActorId &&
                value.CampId is >= 1 and <= 16)
            .OrderByDescending(value => value.CreatedAt)
            .FirstOrDefault();
        return latest?.CampId ?? 0;
    }

    /// <summary>
    /// 结算赛季排名奖励快照：按个人赛季派兵总数降序、同值 ActorId 升序排名（rank 1..配置最大上限 999），
    /// 名次落入 ImperiumTroopsRewardsConfig 某档 rank 区间且累计派兵总数严格大于该档 traget 时，
    /// 写入 FinalRankRewards（命中档位 id 与 rewards），每赛季已有任何记录则幂等跳过。
    /// </summary>
    private static void AwardRankRewards(ImperiumPublicState.State state, GameConfig config,
        IReadOnlyList<RoleInfo> roles, ImperiumBattlePassHelper.SeasonInfo season)
    {
        if (state.FinalRankRewards.Any(value => value.SeasonId == season.SeasonId))
            return;
        List<RankTier> tiers = RankTiers(config);
        if (tiers.Count == 0)
            return;
        int maxRank = tiers.Max(tier => tier.RankHigh);
        List<(RoleInfo Role, int Troops)> ranked = roles
            .Where(role => role is not null && role.ActorId > 0 && role.ActorId <= 9007199254740991L &&
                !string.IsNullOrWhiteSpace(role.Name))
            .Select(role => (Role: role, Troops: RankTroops(state, season.SeasonId, role)))
            .Where(item => item.Troops > 0)
            .OrderByDescending(item => item.Troops).ThenBy(item => item.Role.ActorId)
            .Take(maxRank)
            .ToList();
        int rank = 0;
        foreach ((RoleInfo role, int troops) in ranked)
        {
            rank++;
            if (state.FinalRankRewards.Count >= ImperiumPublicState.MaxFinalRankRewards)
                break;
            RankTier? tier = tiers.FirstOrDefault(value => rank >= value.RankLow && rank <= value.RankHigh);
            if (tier is null || troops <= tier.Target)
                continue;
            if (state.FinalRankRewards.Any(value => value.SeasonId == season.SeasonId &&
                    (value.ActorId == role.ActorId || value.Rank == rank)))
                continue;
            int campId = SeasonCampId(state, season.SeasonId, role);
            if (campId <= 0)
                continue;
            string text = EncodeRewards(tier.Rewards);
            if (text.Length > MaxRewardsTextLength)
                throw new GameplayException("皇图霸业赛季排名奖励文本超出上限。");
            state.FinalRankRewards.Add(new ImperiumPublicState.FinalRankRewardRecord
            {
                SeasonId = season.SeasonId,
                ActorId = role.ActorId,
                CampId = campId,
                Rank = rank,
                Troops = troops,
                TierId = tier.Id,
                Rewards = text
            });
        }
    }

    /// <summary>结算天下共主奖励（txgzRewards）快照：同一联盟同时占领四大主城与轩辕皇城（5 座目标节点全部有最终归属且同属一个联盟）时，
    /// 该联盟国王（宗主国阵营赛季累计派兵第一名，同值 ActorId 升序；未结盟即该阵营第一）写入 FinalUltimateRewards，每赛季一条幂等。</summary>
    private static void AwardUltimate(ImperiumPublicState.State state, GameConfig config,
        IReadOnlyList<RoleInfo> roles, ImperiumBattlePassHelper.SeasonInfo season)
    {
        if (state.FinalUltimateRewards.Any(value => value.SeasonId == season.SeasonId))
            return;
        RewardInfo[] rewards = UltimateRewards(config);
        if (rewards.Length == 0)
            return;
        List<(int NodeId, int NodeType, int InitialCampId)> goals = UltimateGoals(config);
        if (goals.Count == 0)
            return;
        List<int> owners = [];
        foreach ((int nodeId, int _, int initialCampId) in goals)
        {
            ImperiumPublicState.CityRecord? city = state.Cities.FirstOrDefault(value =>
                value.SeasonId == season.SeasonId && value.NodeId == nodeId);
            int owner = city is not null && city.OwnerCampId > 0 ? city.OwnerCampId : initialCampId;
            if (owner is < 1 or > 16)
                return;
            owners.Add(owner);
        }
        int firstOwner = owners[0];
        if (owners.Any(owner => !ImperiumAllianceHelper.IsAlliedCamp(state.Alliances, season.SeasonId, firstOwner, owner)))
            return;
        // 联盟国王 = 宗主国阵营的国王（未结盟即该阵营自身）；其中国王为本阵营赛季累计派兵第一名。
        ImperiumPublicState.AllianceRecord? relation =
            ImperiumAllianceHelper.AllianceOf(state.Alliances, season.SeasonId, firstOwner);
        int overlordCampId = relation?.OverlordCampId ?? firstOwner;
        long kingActorId = CampTopDispatcher(state, season.SeasonId, overlordCampId, roles);
        if (kingActorId <= 0)
            return;
        string text = EncodeRewards(rewards);
        if (text.Length > MaxRewardsTextLength)
            throw new GameplayException("皇图霸业天下共主奖励文本超出上限。");
        state.FinalUltimateRewards.Add(new ImperiumPublicState.FinalUltimateRewardRecord
        {
            SeasonId = season.SeasonId,
            ActorId = kingActorId,
            CampId = overlordCampId,
            AllianceCode = ImperiumAllianceHelper.AllianceCodeOf(state.Alliances, season.SeasonId, overlordCampId),
            GoalCities = goals.Count,
            Rewards = text
        });
    }

    /// <summary>结算皇城个人归属奖励（finalMaxTroops）快照：皇城有最终归属且配置有效时写入该阵营赛季派兵最高者。</summary>
    private static void AwardKingPersonal(ImperiumPublicState.State state, GameConfig config,
        IReadOnlyList<RoleInfo> roles, ImperiumBattlePassHelper.SeasonInfo season)
    {
        if (state.FinalPersonalRewards.Any(value => value.SeasonId == season.SeasonId))
            return;
        RewardInfo[] personal = PersonalRewards(config);
        if (personal.Length == 0)
            return;
        (int nodeId, int owner) = KingCityFinal(state, config, season.SeasonId);
        if (nodeId <= 0 || owner <= 0)
            return;
        long actorId = KingCityTopDispatcher(state, season.SeasonId, owner, roles);
        if (actorId <= 0)
            return;
        string text = EncodeRewards(personal);
        if (text.Length > MaxRewardsTextLength)
            throw new GameplayException("皇图霸业皇城个人归属奖励文本超出上限。");
        state.FinalPersonalRewards.Add(new ImperiumPublicState.FinalPersonalRewardRecord
        {
            SeasonId = season.SeasonId,
            ActorId = actorId,
            CampId = owner,
            Rewards = text
        });
    }

    /// <summary>编码合并奖励为 'type,id,count;type,id,count...' 文本（保持首次出现顺序）。</summary>
    public static string EncodeRewards(IEnumerable<RewardInfo> rewards) =>
        string.Join(';', rewards.Select(reward =>
            string.Create(CultureInfo.InvariantCulture, $"{reward.Type},{reward.Id},{reward.Count}")));

    /// <summary>解码终占奖励文本；格式非法返回空数组（不抛出）。</summary>
    public static RewardInfo[] DecodeRewards(string? text)
    {
        if (!ImperiumPublicState.IsValidFinalRewardsText(text))
            return [];
        List<RewardInfo> result = [];
        foreach (string item in text!.Split(';'))
        {
            string[] parts = item.Split(',');
            result.Add(new RewardInfo(int.Parse(parts[0], CultureInfo.InvariantCulture),
                int.Parse(parts[1], CultureInfo.InvariantCulture), long.Parse(parts[2], CultureInfo.InvariantCulture)));
        }
        return result.ToArray();
    }

    /// <summary>读取指定赛季结束时间（Unix 秒）；未找到返回 0。</summary>
    public static long SeasonEndUnix(GameConfig config, int seasonId) =>
        ImperiumBattlePassHelper.Seasons(config).FirstOrDefault(season => season.SeasonId == seasonId).EndUnix;

    /// <summary>当前业务时间下已结束（EndUnix &lt;= nowUnix）且尚未完成终占结算的赛季（按结束时间升序）。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="state">公共状态快照。</param>
    /// <param name="nowUnix">业务当前 Unix 秒。</param>
    /// <returns>待结算赛季列表。</returns>
    public static List<ImperiumBattlePassHelper.SeasonInfo> DueSeasons(GameConfig config,
        ImperiumPublicState.State state, int nowUnix) =>
        ImperiumBattlePassHelper.Seasons(config)
            .Where(season => season.EndUnix <= nowUnix &&
                !state.FinalSettles.Any(settle => settle.SeasonId == season.SeasonId))
            .OrderBy(season => season.EndUnix).ThenBy(season => season.SeasonId).ToList();

    /// <summary>是否存在已结束但尚未完成终占奖励快照结算的赛季。</summary>
    public static bool HasDue(GameConfig config, ImperiumPublicState.State state, int nowUnix) =>
        DueSeasons(config, state, nowUnix).Count > 0;

    /// <summary>合并相同 (Type, Id) 奖励并校验上限，保持首次出现顺序。</summary>
    private static RewardInfo[] Merge(List<RewardInfo> accumulated, RewardInfo[] added)
    {
        foreach (RewardInfo reward in added)
        {
            int index = accumulated.FindIndex(item => item.Type == reward.Type && item.Id == reward.Id);
            if (index < 0)
            {
                accumulated.Add(reward);
                continue;
            }
            RewardInfo existing = accumulated[index];
            long next = checked(existing.Count + reward.Count);
            if (next > (existing.Type == 1 ? int.MaxValue : BagHelper.MaximumExactInteger))
                throw new GameplayException("皇图霸业终占奖励数量超出上限。");
            accumulated[index] = new RewardInfo(existing.Type, existing.Id, next);
        }
        return accumulated.ToArray();
    }

    /// <summary>收集本赛季参与过活动（公共 Dispatches/Attackers 有真实派兵且 CampId 合法）且仍存在的角色。</summary>
    private static List<Participant> Participants(ImperiumPublicState.State state, int seasonId,
        IReadOnlyList<RoleInfo> roles)
    {
        Dictionary<long, Participant> map = [];
        void Consider(long actorId, int campId, long at)
        {
            if (actorId <= 0 || actorId > 9007199254740991L || campId is < 1 or > 16)
                return;
            if (!roles.Any(role => role.ActorId == actorId))
                return;
            if (!map.TryGetValue(actorId, out Participant? item))
            {
                map[actorId] = new Participant { ActorId = actorId, CampId = campId, LatestAt = at };
                return;
            }
            if (at >= item.LatestAt)
            {
                item.CampId = campId;
                item.LatestAt = at;
            }
        }
        foreach (ImperiumPublicState.DispatchRecord record in state.Dispatches.Where(value => value.SeasonId == seasonId))
            Consider(record.ActorId, record.CampId, record.CreatedAt);
        foreach (ImperiumPublicState.AttackerRecord record in state.Attackers.Where(value => value.SeasonId == seasonId))
            Consider(record.ActorId, record.CampId, record.UpdatedAt);
        return map.Values.OrderBy(item => item.ActorId).ToList();
    }

    /// <summary>枚举某赛季有最终归属（Cities 记录优先，否则 initialCampId）且配置了终占奖励的城池。</summary>
    private static List<CityFinal> Winners(ImperiumPublicState.State state, GameConfig config, int seasonId)
    {
        List<CityFinal> result = [];
        foreach ((int nodeId, JsonElement row) in ImperiumMapHelper.Nodes(config))
        {
            bool overlordOk = TryArray(row, "finalOverlord", out RewardInfo[] overlord);
            bool vassalOk = TryArray(row, "finalVassal", out RewardInfo[] vassal);
            if (!overlordOk || !vassalOk || overlord.Length == 0 && vassal.Length == 0)
                continue;
            ImperiumPublicState.CityRecord? city = state.Cities.FirstOrDefault(value =>
                value.SeasonId == seasonId && value.NodeId == nodeId);
            int owner = city is not null && city.OwnerCampId > 0 ? city.OwnerCampId : Int(row, "initialCampId");
            if (owner is < 1 or > 16)
                continue;
            result.Add(new CityFinal { NodeId = nodeId, OwnerCampId = owner, Overlord = overlord, Vassal = vassal });
        }
        return result;
    }

    /// <summary>
    /// 对一个已结束赛季计算终占奖励快照：按本联盟（同阵营或已结盟双方）最终占领的每座配置城池，
    /// 宗主国/未结盟成员累计 finalOverlord，藩国成员累计 finalVassal；仅写入奖励非空的参与角色。
    /// </summary>
    private static int SettleSeason(ImperiumPublicState.State state, GameConfig config,
        IReadOnlyList<RoleInfo> roles, ImperiumBattlePassHelper.SeasonInfo season, int nowUnix)
    {
        List<CityFinal> winners = Winners(state, config, season.SeasonId);
        List<Participant> participants = Participants(state, season.SeasonId, roles);
        int written = 0;
        foreach (Participant participant in participants)
        {
            if (state.FinalRewards.Count >= ImperiumPublicState.MaxFinalRewards)
                break;
            if (state.FinalRewards.Any(value => value.SeasonId == season.SeasonId && value.ActorId == participant.ActorId))
                continue;
            ImperiumPublicState.AllianceRecord? relation =
                ImperiumAllianceHelper.AllianceOf(state.Alliances, season.SeasonId, participant.CampId);
            bool isVassal = relation is not null && relation.VassalCampId == participant.CampId;
            List<RewardInfo> merged = [];
            int cityCount = 0;
            foreach (CityFinal city in winners)
            {
                if (!ImperiumAllianceHelper.IsAlliedCamp(state.Alliances, season.SeasonId, participant.CampId,
                        city.OwnerCampId))
                    continue;
                RewardInfo[] configured = isVassal
                    ? ImperiumAllianceHelper.VassalRewards(city.Overlord, city.Vassal)
                    : city.Overlord;
                if (configured.Length == 0)
                    continue;
                Merge(merged, configured);
                cityCount++;
            }
            if (merged.Count == 0 || cityCount <= 0)
                continue;
            string text = EncodeRewards(merged);
            if (text.Length > MaxRewardsTextLength)
                throw new GameplayException("皇图霸业终占奖励文本超出上限。");
            state.FinalRewards.Add(new ImperiumPublicState.FinalRewardRecord
            {
                SeasonId = season.SeasonId,
                ActorId = participant.ActorId,
                CampId = participant.CampId,
                AllianceCode = ImperiumAllianceHelper.AllianceCodeOf(state.Alliances, season.SeasonId, participant.CampId),
                CityCount = cityCount,
                Rewards = text
            });
            written++;
        }
        AwardKingPersonal(state, config, roles, season);
        AwardUltimate(state, config, roles, season);
        AwardRankRewards(state, config, roles, season);
        state.FinalSettles.Add(new ImperiumPublicState.FinalSettleRecord
        {
            SeasonId = season.SeasonId,
            SettledAt = nowUnix,
            WinnerCities = winners.Count,
            RewardActors = written
        });
        return written;
    }

    /// <summary>
    /// 结算所有已结束且未结算赛季的终占奖励快照并写入公共状态候选；返回每个赛季的摘要。
    /// 调用方必须持有皇图霸业公共门并在 Save 前完成校验。
    /// 摘要同时带出同次结算的皇城个人归属奖励（FinalPersonalRewards）与天下共主奖励（FinalUltimateRewards）
    /// 获奖角色与归属阵营，供服务端日志审计。
    /// </summary>
    /// <param name="state">公共状态候选（就地修改）。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="roles">全服真实角色快照（用于确认参与角色仍存在）。</param>
    /// <param name="nowUnix">业务当前 Unix 秒。</param>
    /// <returns>结算摘要列表（赛季号/最终城池数/写入角色数/皇城个人归属获奖角色与归属阵营/天下共主获奖角色与宗主阵营/赛季排名获奖角色数，无获奖者为 0）。</returns>
    public static List<(int SeasonId, int WinnerCities, int RewardActors, long PersonalActorId,
        int PersonalCampId, long UltimateActorId, int UltimateCampId, int RankActors)> Settle(ImperiumPublicState.State state,
        GameConfig config, IReadOnlyList<RoleInfo> roles, int nowUnix)
    {
        List<(int SeasonId, int WinnerCities, int RewardActors, long PersonalActorId,
            int PersonalCampId, long UltimateActorId, int UltimateCampId, int RankActors)> settled = [];
        foreach (ImperiumBattlePassHelper.SeasonInfo season in DueSeasons(config, state, nowUnix))
        {
            int written = SettleSeason(state, config, roles, season, nowUnix);
            ImperiumPublicState.FinalSettleRecord record =
                state.FinalSettles.Last(value => value.SeasonId == season.SeasonId);
            ImperiumPublicState.FinalPersonalRewardRecord? personal = state.FinalPersonalRewards
                .LastOrDefault(value => value.SeasonId == season.SeasonId);
            ImperiumPublicState.FinalUltimateRewardRecord? ultimate = state.FinalUltimateRewards
                .LastOrDefault(value => value.SeasonId == season.SeasonId);
            int rankActors = state.FinalRankRewards.Count(value => value.SeasonId == season.SeasonId);
            settled.Add((season.SeasonId, record.WinnerCities, written,
                personal?.ActorId ?? 0, personal?.CampId ?? 0,
                ultimate?.ActorId ?? 0, ultimate?.CampId ?? 0, rankActors));
        }
        return settled;
    }

    /// <summary>
    /// 将公共快照中当前角色尚未投递的终占奖励通过系统邮件幂等投递到角色邮箱（候选内调用）：
    /// 依据 MailStateInfo.DeliveryKeys 去重，重复调用不会重复发邮件；返回本次新投递的摘要。
    /// </summary>
    /// <param name="role">角色候选（就地修改 Mail）。</param>
    /// <param name="config">固定客户端配置。</param>
    /// <param name="state">已结算的公共状态快照。</param>
    /// <returns>本次新投递的摘要（格式 seasonId|cityCount|rewards），已投递或无可发返回空数组。</returns>
    public static string[] Deliver(RoleInfo role, GameConfig config, ImperiumPublicState.State state)
    {
        List<string> delivered = [];
        foreach (ImperiumPublicState.FinalRewardRecord record in state.FinalRewards
                     .Where(value => value.ActorId == role.ActorId)
                     .OrderBy(value => value.SeasonId).ThenBy(value => value.ActorId))
        {
            string key = $"{DeliveryPrefix}{record.SeasonId}:{role.ActorId}";
            if (role.Game.Mail.DeliveryKeys.Contains(key))
                continue;
            RewardInfo[] rewards = DecodeRewards(record.Rewards);
            if (rewards.Length == 0)
                continue;
            bool isVassal = record.AllianceCode > 0 &&
                ImperiumAllianceHelper.IsVassalCamp(state.Alliances, record.SeasonId, record.CampId);
            string memberType = isVassal ? "藩国成员 50%" : (record.AllianceCode > 0 ? "宗主国成员全额" : "本阵营全额");
            string context =
                $"皇图霸业第{record.SeasonId}赛季终占奖励结算：根据本联盟最终占领的城池，向参与过活动（本赛季派兵）的勇士发放。\n" +
                $"你的身份：{memberType}；计入最终占领城池 {record.CityCount} 座。\n" +
                "奖励已随本邮件附件发放，请及时领取。";
            long endUnix = SeasonEndUnix(config, record.SeasonId);
            if (MailHelper.Add(role, config, key, MailTitle, context, rewards, 0, endUnix > 0 ? endUnix : null))
                delivered.Add(string.Create(CultureInfo.InvariantCulture,
                    $"{record.SeasonId}|{record.CityCount}|{record.Rewards}"));
        }
        foreach (ImperiumPublicState.FinalPersonalRewardRecord record in state.FinalPersonalRewards
                     .Where(value => value.ActorId == role.ActorId)
                     .OrderBy(value => value.SeasonId))
        {
            string key = $"{DeliveryPersonalPrefix}{record.SeasonId}:{role.ActorId}";
            if (role.Game.Mail.DeliveryKeys.Contains(key))
                continue;
            RewardInfo[] rewards = DecodeRewards(record.Rewards);
            if (rewards.Length == 0)
                continue;
            string campName = ImperiumCampHelper.CampName(config, record.CampId, ImperiumCampHelper.ZoneId);
            string context =
                $"皇图霸业第{record.SeasonId}赛季皇城个人归属奖励结算：轩辕皇城最终归属阵营（{campName}）中赛季派兵最高的勇士专属奖励" +
                "（客户端终占大奖面板皇城条目「赛季派兵最高者专属」）。\n" +
                "奖励已随本邮件附件发放，请及时领取。";
            long endUnix = SeasonEndUnix(config, record.SeasonId);
            if (MailHelper.Add(role, config, key, MailTitlePersonal, context, rewards, 0, endUnix > 0 ? endUnix : null))
                delivered.Add(string.Create(CultureInfo.InvariantCulture,
                    $"personal|{record.SeasonId}|{record.Rewards}"));
        }
        foreach (ImperiumPublicState.FinalUltimateRewardRecord record in state.FinalUltimateRewards
                     .Where(value => value.ActorId == role.ActorId)
                     .OrderBy(value => value.SeasonId))
        {
            string key = $"{DeliveryUltimatePrefix}{record.SeasonId}:{role.ActorId}";
            if (role.Game.Mail.DeliveryKeys.Contains(key))
                continue;
            RewardInfo[] rewards = DecodeRewards(record.Rewards);
            if (rewards.Length == 0)
                continue;
            string campName = ImperiumCampHelper.CampName(config, record.CampId, ImperiumCampHelper.ZoneId);
            string context =
                $"皇图霸业第{record.SeasonId}赛季天下共主奖励结算：本联盟同时占领四大主城与轩辕皇城（{record.GoalCities} 座目标城池，" +
                $"宗主阵营 {campName}），你的联盟国王成为天下共主，领取专属坐骑与称号" +
                $"（客户端天下共主面板 ImperiumBaseConfig.txgzRewards，finalKing={FinalKing(config)}）。\n" +
                "奖励已随本邮件附件发放，请及时领取。";
            long endUnix = SeasonEndUnix(config, record.SeasonId);
            if (MailHelper.Add(role, config, key, MailTitleUltimate, context, rewards, 0, endUnix > 0 ? endUnix : null))
                delivered.Add(string.Create(CultureInfo.InvariantCulture,
                    $"ultimate|{record.SeasonId}|{record.Rewards}"));
        }
        List<RankTier> rankTiers = RankTiers(config);
        foreach (ImperiumPublicState.FinalRankRewardRecord record in state.FinalRankRewards
                     .Where(value => value.ActorId == role.ActorId)
                     .OrderBy(value => value.SeasonId))
        {
            string key = $"{DeliveryRankPrefix}{record.SeasonId}:{role.ActorId}";
            if (role.Game.Mail.DeliveryKeys.Contains(key))
                continue;
            RewardInfo[] rewards = DecodeRewards(record.Rewards);
            if (rewards.Length == 0)
                continue;
            int target = rankTiers.FirstOrDefault(value => value.Id == record.TierId)?.Target ?? 0;
            string campName = ImperiumCampHelper.CampName(config, record.CampId, ImperiumCampHelper.ZoneId);
            string context =
                $"皇图霸业第{record.SeasonId}赛季赛季排名奖励结算：根据本赛季个人累计派兵总数排名，" +
                $"你的赛季派兵排名第{record.Rank}名（所属阵营：{campName}），赛季累计派兵总数 {record.Troops}，" +
                $"命中 ImperiumTroopsRewardsConfig 第{record.TierId}档（总派遣兵力>{target}）。\n" +
                "奖励已随本邮件附件发放，请及时领取。";
            long endUnix = SeasonEndUnix(config, record.SeasonId);
            if (MailHelper.Add(role, config, key, MailTitleRank, context, rewards, 0, endUnix > 0 ? endUnix : null))
                delivered.Add(string.Create(CultureInfo.InvariantCulture,
                    $"rank|{record.SeasonId}|{record.Rank}|{record.Troops}|{record.TierId}|{record.Rewards}"));
        }
        return delivered.ToArray();
    }

    /// <summary>只读诊断是否还有角色未投递（用于日志/测试辅助，不修改状态）。</summary>
    public static bool HasUndelivered(RoleInfo role, ImperiumPublicState.State state) =>
        state.FinalRewards.Any(record => record.ActorId == role.ActorId &&
            !role.Game.Mail.DeliveryKeys.Contains($"{DeliveryPrefix}{record.SeasonId}:{role.ActorId}")) ||
        state.FinalPersonalRewards.Any(record => record.ActorId == role.ActorId &&
            !role.Game.Mail.DeliveryKeys.Contains($"{DeliveryPersonalPrefix}{record.SeasonId}:{role.ActorId}")) ||
        state.FinalUltimateRewards.Any(record => record.ActorId == role.ActorId &&
            !role.Game.Mail.DeliveryKeys.Contains($"{DeliveryUltimatePrefix}{record.SeasonId}:{role.ActorId}")) ||
        state.FinalRankRewards.Any(record => record.ActorId == role.ActorId &&
            !role.Game.Mail.DeliveryKeys.Contains($"{DeliveryRankPrefix}{record.SeasonId}:{role.ActorId}"));

    /// <summary>只读诊断：终占奖励配置统计、结算时机、发放规则与客户端邮件契约，不修改任何状态。</summary>
    /// <param name="config">固定客户端配置。</param>
    /// <returns>可序列化诊断对象。</returns>
    public static object Status(GameConfig config)
    {
        Dictionary<int, int> byType = [];
        int nodes = 0;
        List<object> samples = [];
        foreach ((int nodeId, JsonElement row) in ImperiumMapHelper.Nodes(config))
        {
            bool overlordOk = TryArray(row, "finalOverlord", out RewardInfo[] overlord);
            bool vassalOk = TryArray(row, "finalVassal", out RewardInfo[] vassal);
            if (!overlordOk || !vassalOk || overlord.Length == 0 && vassal.Length == 0)
                continue;
            nodes++;
            int nodeType = Int(row, "nodeType");
            byType[nodeType] = byType.GetValueOrDefault(nodeType) + 1;
            if (samples.Count < 6 && nodeId is 1001 or 1101 or 1202 or 1303)
            {
                samples.Add(new
                {
                    nodeId,
                    nodeName = row.TryGetProperty("nodeName", out JsonElement name) ? name.GetString() : "",
                    nodeType,
                    finalOverlord = EncodeRewards(overlord),
                    finalVassal = EncodeRewards(vassal)
                });
            }
        }
        bool personalOk = TryArray(config.Table("ImperiumBaseConfig"), "finalMaxTroops", out RewardInfo[] personalMax);
        bool ultimateOk = TryArray(config.Table("ImperiumBaseConfig"), "txgzRewards", out RewardInfo[] ultimateRewards);
        List<(int NodeId, int NodeType, int InitialCampId)> ultimateGoals = UltimateGoals(config);
        int finalKing = FinalKing(config);
        List<RankTier> rankTiers = RankTiers(config);
        int rankMax = rankTiers.Count > 0 ? rankTiers.Max(tier => tier.RankHigh) : 0;
        int kingNodeId = 0;
        string kingNodeName = "";
        foreach ((int nodeId, JsonElement row) in ImperiumMapHelper.Nodes(config))
        {
            if (Int(row, "nodeType") != 1)
                continue;
            kingNodeId = nodeId;
            kingNodeName = row.TryGetProperty("nodeName", out JsonElement kingName) ? kingName.GetString() ?? "" : "";
            break;
        }
        return new
        {
            implemented = true,
            title = MailTitle,
            deliveryKeyPrefix = DeliveryPrefix,
            personalReward = new
            {
                implemented = true,
                title = MailTitlePersonal,
                deliveryKeyPrefix = DeliveryPersonalPrefix,
                configValid = personalOk && personalMax.Length > 0,
                rewards = personalOk ? EncodeRewards(personalMax) : "",
                kingNode = kingNodeId > 0 ? new { nodeId = kingNodeId, nodeName = kingNodeName } : null,
                winnerRule = "皇城（nodeType=1 轩辕皇城 1001）最终归属 = ImperiumPublicInfo.Cities 该赛季记录优先，否则 ImperiumMapConfig.initialCampId（1001 为 0，无主不发）；归属阵营 ownerCampId 1..16 时，在公共 ImperiumPublicInfo.Dispatches 该赛季且 CampId==ownerCampId 的真实派兵记录中按 ActorId 累计 Troops 最高者获胜（同值 ActorId 升序），获奖角色须仍存在于全服角色列表；奖励全额发 ImperiumBaseConfig.finalMaxTroops（不按藩国 50% 折减），每赛季一条写入 ImperiumPublicInfo.FinalPersonalRewards，C147/1 独立系统邮件幂等投递（deliveryKey=imperium-final-personal:{seasonId}:{actorId}）",
                settlementTiming = "与终占奖励同一时机：赛季结束（ImperiumSeasonConfig EndUnix）后首次 Imperium 请求（AdvanceImperiumSnapshotAsync）在公共门内先于旧赛季清理结算；AwardKingPersonal 幂等（同赛季已有记录不再写），无主/无有效派兵最高者/配置为空时不写记录；结算摘要由服务端日志输出归属阵营与获奖角色",
                maxPerSeason = ImperiumPublicState.MaxFinalPersonalRewards,
                clientContract = "客户端 ImperialFinalOccupyRewardPanel.buildRows 将皇城条目替换为 personalRewardOnly=true/personalBelongReward=ImperiumBaseConfig.finalMaxTroops，ImperialFinalOccupyRewardItem.dataChanged 显示「赛季派兵最高者专属」并以 147/19 派兵榜按归属阵营名匹配显示玩家名；实际发放经 UserMail 系统 8 邮件（标题=皇图霸业皇城个人归属奖励，sendTime=赛季结束 EndUnix），C8/4 领取附件",
                onlineBasis = "客户端 bundle ImperialFinalOccupyRewardPanel/ImperialFinalOccupyRewardItem（皇城条目「赛季派兵最高者专属」personalBelongReward=finalMaxTroops）；ImperiumBaseConfig.finalMaxTroops=[380482 称号·皇图霸业·人中之龙(30天)×1,150911×3,150904×2,150903×8,150905×30,150915×40]；ImperiumTabConfig[7].contentArr 终占奖励与 [2]/[5] 皇城无守护加成区分；UserMail 系统 8 C8/4 领取"
            },
            ultimateReward = new
            {
                implemented = true,
                title = MailTitleUltimate,
                deliveryKeyPrefix = DeliveryUltimatePrefix,
                configValid = ultimateOk && ultimateRewards.Length > 0,
                finalKing,
                rewards = ultimateOk ? EncodeRewards(ultimateRewards) : "",
                goals = ultimateGoals.Select(goal => new { nodeId = goal.NodeId, nodeType = goal.NodeType }).ToArray(),
                goalCount = ultimateGoals.Count,
                winnerRule = "天下共主目标节点=ImperiumMapConfig 中 nodeType=kingCity(1) 与 mainCity(2) 的节点（轩辕皇城 1001 + 四大主城 1101..1104，共 5 个），与客户端 ImperialUltimateRowBuilder.buildData 枚举一致；最终归属=Cities 该赛季记录优先，否则 ImperiumMapConfig.initialCampId（均为 0，无主不达成）；5 个目标节点全部有最终归属且同属一个联盟（ImperiumAllianceHelper.IsAlliedCamp：同阵营或已结盟双方）时达成；联盟国王=宗主国阵营（已结盟=OverlordCampId，未结盟=归属阵营自身）该赛季公共 Dispatches 累计 Troops 最高者（同值 ActorId 升序、角色须仍存在且累计>0）；奖励全额发 ImperiumBaseConfig.txgzRewards（10847 坐骑≮皇图霸业≯玄焰龙皇(30天)×1、380487 称号皇图霸业·唯吾独尊(30天)×1），每赛季一条写入 ImperiumPublicInfo.FinalUltimateRewards，C147/1 独立系统邮件幂等投递（deliveryKey=imperium-ultimate:{seasonId}:{actorId}）",
                settlementTiming = "与终占奖励/皇城个人归属奖励同一时机：赛季结束（ImperiumSeasonConfig EndUnix）后首次 Imperium 请求（AdvanceImperiumSnapshotAsync）在公共门内先于旧赛季清理结算；AwardUltimate 幂等（同赛季已有记录不再写），未同时占领 5 座目标城池/跨联盟归属/奖励配置为空/宗主国无有效派兵最高者时不写记录；结算摘要由服务端日志输出联盟与国王角色",
                maxPerSeason = ImperiumPublicState.MaxFinalUltimateRewards,
                clientContract = "客户端 ImperialUltimateRewardPanel（name=天下共主，CustomWinConf 769/7）以 ImperialUltimateRowBuilder.buildData(ImperiumMapConfig) 列出四大主城+轩辕皇城 5 行，countOccupied 统计同联盟（isSameAllianceCamp(ownerCampId)）已占领行并显示 (n/5)，奖励列表 ImperiumBaseConfig.txgzRewards；无独立领取协议，实际发放经 UserMail 系统 8 邮件（标题=皇图霸业天下共主奖励，sendTime=赛季结束 EndUnix），C8/4 领取附件，10847/380487 autoUse=2 客户端自动使用激活（坐骑 991/称号 589 30 天）",
                onlineBasis = "ImperiumTabConfig[7].contentArr「天下共主：同时占领四大主城+轩辕皇城时，联盟的国王即可成为天下共主，领取专属坐骑和称号」；ImperiumBaseConfig.txgzRewards=[10847 坐骑≮皇图霸业≯玄焰龙皇(30天)×1,380487 称号皇图霸业·唯吾独尊(30天)×1]、finalKing=887、ultimateTipsStr；客户端 bundle 模块935266 ImperialUltimateRewardPanel + 模块526671 ImperialUltimateRowBuilder（nodeType kingCity/mainCity 排序）+ CustomWinConf[769][7]；UserMail C8/4"
            },
            rankReward = new
            {
                implemented = true,
                title = MailTitleRank,
                deliveryKeyPrefix = DeliveryRankPrefix,
                configValid = rankTiers.Count > 0,
                tierCount = rankTiers.Count,
                maxRank = rankMax,
                tiers = rankTiers.Select(tier => new
                {
                    id = tier.Id,
                    rank = new[] { tier.RankLow, tier.RankHigh },
                    traget = tier.Target,
                    rewards = EncodeRewards(tier.Rewards)
                }).ToArray(),
                rankingRule = "个人赛季派兵累计排名（与 147/19 赛季派兵榜排序同源）：仅统计仍存在且真实派兵总数的角色，按累计派兵降序、同值 ActorId 升序排名 rank 1..N（最多取配置最大名次 999）；累计派兵优先取角色存档 ImperiumTroops（SeasonId==该赛季且 SeasonTroops>0），与公共 ImperiumPublicInfo.Dispatches 该赛季该角色 Troops 累计取较大值（新赛季重置角色存档后仍可依公共派兵事实结算）；无派兵角色不上榜",
                thresholdRule = "名次 rank 落入 ImperiumTroopsRewardsConfig 某档 rank=[rank[0],rank[1]] 区间，且赛季累计派兵总数严格大于该档 traget（客户端 ImperialRankItem 条件文案「总派遣兵力>traget」）时才发放该档 rewards；每角色只命中一个档位；名次超过配置最大上限、未达标或阵营无法确定（角色 ImperiumCamp 非该赛季且无公共派兵阵营）不发；每赛季存在任一快照后整季幂等不再新增",
                settlementTiming = "与终占奖励/皇城个人归属奖励/天下共主奖励同一时机：赛季结束（ImperiumSeasonConfig EndUnix）后首次 Imperium 请求（AdvanceImperiumSnapshotAsync）在公共门内先于旧赛季清理结算；AwardRankRewards 写入 ImperiumPublicInfo.FinalRankRewards（每赛季每获奖角色一条），不随新赛季清理；结算摘要由服务端日志输出获奖角色数",
                maxPerSeason = ImperiumPublicState.MaxFinalRankRewards,
                clientContract = "客户端 ImperialRankPanel（name=赛季排行，147/19 sendTroopsRank）以 ImperialTroopsRewardBuilder.buildData(ImperiumTroopsRewardsConfig, sys.troopsRankList, myName) 逐档按 rank 区间匹配 147/19 榜单条目展示档位第一名玩家与奖励，条件文案「总派遣兵力>traget」；getSelfRewardConfig(self.rank) 按本人名次映射档位；面板无独立领取协议，实际发放经 UserMail 系统 8 邮件（标题=皇图霸业赛季排名奖励，sendTime=赛季结束 EndUnix），C8/4 领取附件",
                onlineBasis = "ImperiumTroopsRewardsConfig 52 档（rank 1..999，traget 400000/350000/300000/250000/200000/150000/100000，rewards 含称号 380484/380485/380486 或 150911/150904/150903/150905/150915 等）；ImperiumTabConfig[7].contentArr 第3段「赛季排名奖励：赛季结算时…排名…发放奖励」；客户端 bundle ImperialRankPanel/ImperialRankItem/ImperialTroopsRewardBuilder（rank 区间映射 + 总派遣兵力>traget + rewards）；147/19 s2cImperiumTroopsRank；未登录线上 9377 互动抓包核对线上实际发放标题/时点，仅按本地 1460 配置 + 客户端展示与消费逻辑对齐"
            },
            settlementTiming = "赛季结束（ImperiumSeasonConfig EndUnix）后首次 Imperium 请求（AdvanceImperiumSnapshotAsync）惰性结算；赛季内不结算当前赛季（仅补标记历史上已结束且无数据的赛季）；结果持久化 ImperiumPublicInfo.FinalSettles（每赛季一条）、ImperiumPublicInfo.FinalRewards（每参与角色一条）、ImperiumPublicInfo.FinalPersonalRewards（每赛季皇城派兵最高者一条）、ImperiumPublicInfo.FinalUltimateRewards（每赛季天下共主联盟国王一条）与 ImperiumPublicInfo.FinalRankRewards（每赛季每排名达标角色一条），均不随新赛季清理",
            rewardRule = "依据 ImperiumTabConfig[7].contentArr 第3段「终占奖励：赛季结算时，根据本联盟最终占领的城池给本联盟参与过活动的勇士发放奖励」：遍历 ImperiumMapConfig 配置 finalOverlord/finalVassal 的 29 个节点，最终归属=ImperiumPublicInfo.Cities（当前记录优先）否则 initialCampId；归属 owner 属于本联盟（同阵营或已结盟双方，IsAlliedCamp）的城池计入本联盟最终占领；每座计入城池按角色身份取 finalOverlord（宗主国/未结盟成员）或 finalVassal（藩国成员），逐城同 Type/Id 合并累加",
            participantRule = "参与过活动=本赛季公共 ImperiumPublicInfo.Dispatches 或 Attackers 中存在该 ActorId 的真实派兵记录且 CampId 1..16、角色仍存在于全服真实角色列表；未派兵角色、未占领任何配置城池的阵营/联盟成员不发",
            vassalRule = "ImperiumBaseConfig.allianceHelpStrArr 第5条「宗主国成员领取全额每日、终占、农田奖励；藩国成员可领取50%的上述奖励」：藩国成员（ImperiumAllianceHelper.IsVassalCamp 当前赛季联盟关系 VassalCampId==本阵营）领取配置的 finalVassal（配置值本身即藩国档位；若 finalVassal 未配置则按 finalOverlord 逐项 /2 向下取整回退）；宗主国/未结盟成员领取 finalOverlord",
            mailContract = "MailHelper.Add 系统邮件（deliveryKey=imperium-final:{seasonId}:{actorId} 幂等，title=皇图霸业终占奖励，sendTime=赛季结束 EndUnix，附件=合并后的 RewardInfo 列表）；客户端 UserMail 系统 8：登录 S8/1 全量列表、S8/5 新增、S8/2 详情、C8/4 sendGetAward 领取附件（RewardHelper.Apply 真实发放，150915 等 autoUse 道具按既有规则自动使用）",
            onlineBasis = "ImperiumTabConfig[7].contentArr「终占奖励：赛季结算时，根据本联盟最终占领的城池给本联盟参与过活动的勇士发放奖励」；ImperiumBaseConfig.allianceHelpStrArr 第5条；ImperiumMapConfig 29 节点 finalOverlord/finalVassal；客户端 bundle ImperialFinalOccupyRewardPanel(name=终占大奖)/ImperialFinalOccupyRewardItem/ImperiaFinalOccupyTypeRewardBuilder(htby_jlyl2 终占奖励/htby_jlyl3 藩国)/ImperialRewardPreviewWin；UserMail 模块796726 regPb(1..5)+sendGetAward(C8/4)",
            configStats = new
            {
                nodes,
                byType,
                finalOverlordNodes = 29,
                seasonWindows = ImperiumBattlePassHelper.Seasons(config).Select(season => new
                {
                    seasonId = season.SeasonId, startUnix = season.StartUnix, endUnix = season.EndUnix
                }).ToArray(),
                samples
            },
            clientPreview = "ImperialFinalOccupyRewardPanel/ImperialFinalOccupyRewardItem 仅为奖励预览（读取 finalOverlord/finalVassal/finalMaxTroops；皇城条目 personalRewardOnly 显示「赛季派兵最高者专属」对应 finalMaxTroops），客户端无单独终占领奖协议，实际发放以系统邮件可达为准",
            storageTables = "ImperiumPublicInfo.FinalSettles / ImperiumPublicInfo.FinalRewards / ImperiumPublicInfo.FinalPersonalRewards / ImperiumPublicInfo.FinalUltimateRewards / ImperiumPublicInfo.FinalRankRewards（PublicStateStore 自动建子表，旧库启动自动重建空图）",
            notImplemented = "断路保护已实现（ImperiumBreakHelper：cityBreakDelay=86400/disconnectTime/147-17/27/2/26/到期清空重算归属）、兵力（驻军/兵力补充）系统已实现（ImperiumTroopsHelper：secondRecover=7/分钟自然恢复、limitTroops+581 上限、每日24点清除超限、征兵令、147/1 lastRecoverTime；归属加成已实现：ImperiumBelongHelper，belongAdd={time:1800,add:2000} 保护期内本盟额外士气加成 +20%，belongAddTime 下发；皇城/决战阶段无守护加成；士气加成已实现：ImperiumMoraleHelper）；未登录线上 9377 抓包核对终占/皇城个人归属/天下共主/赛季排名邮件实际标题与发放时间，仅按本地 1460 配置与客户端消费逻辑对齐"
        };
    }
}
