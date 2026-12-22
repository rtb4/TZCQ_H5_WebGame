using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>执行国战战令赛季进度、经验与免费奖励，不实现付费战令。</summary>
internal static class CountryWarPassHelper
{
    /// <summary>按服务器30天战令周期初始化进度；国战赛期只保留为资格事实。</summary>
    /// <param name="role">候选角色。</param><param name="config">固定配置和本服赛程。</param>
    /// <returns>当前战令状态，赛程未开始时不建立虚构赛季。</returns>
    public static CountryWarPassStateInfo Ensure(RoleInfo role, GameConfig config)
    {
        var phase = CountryWarHelper.Phase(role, config);
        if (phase.Season <= 0) return role.Game.CountryWarPass;
        int story = role.Game.CountryWar.Story > 0 ? role.Game.CountryWar.Story : 1;
        JsonElement stories = config.Table("CountryWarBattlePassConfig");
        if (!stories.TryGetProperty(story.ToString(CultureInfo.InvariantCulture), out JsonElement rounds))
            throw new GameplayException("当前国战剧本没有战令配置。");
        int[] roundIds = rounds.EnumerateObject()
            .Where(pair => int.TryParse(pair.Name, out _))
            .Select(pair => int.Parse(pair.Name, CultureInfo.InvariantCulture)).Order().ToArray();
        if (roundIds.Length == 0) throw new GameplayException("国战战令轮次配置为空。");
        int roundDays = PassRoundDays(config);
        int passCycle = checked((Math.Max(1, config.ServerOpenDay) - 1) / roundDays + 1);
        int round = roundIds[(passCycle - 1) % roundIds.Length];
        DateTimeOffset passStart = PassStart(config, passCycle, roundDays);
        long passEnd = passStart.AddDays(roundDays).ToUnixTimeSeconds();
        CountryWarPassStateInfo state = role.Game.CountryWarPass;
        if (state.PassCycle != passCycle || state.Story != story || state.Round != round)
        {
            // 任务领奖键沿用原框架；只在战令30天周期切换时清除旧周期事实。
            ResetTasks(role, config, dailyOnly: false);
            state = role.Game.CountryWarPass = new CountryWarPassStateInfo
            {
                Season = phase.Season, Story = story, Round = round, PassCycle = passCycle,
                PassStartTime = passStart.ToUnixTimeSeconds(), EndTime = passEnd,
                RealRechargeAtStart = role.Game.Recharge.TotalCardAmount
            };
        }
        else
        {
            // 国战短赛期变化不应把30天战令提前截断；仅更新资格归属。
            state.Season = phase.Season;
            state.PassStartTime = passStart.ToUnixTimeSeconds();
            state.EndTime = passEnd;
        }
        int day = CurrentDay();
        if (state.TaskDay != day)
        {
            ResetTasks(role, config, dailyOnly: true);
            state.TaskDay = day;
        }
        RefreshDayFlag(state);
        return state;
    }

    /// <summary>识别本批国战战令任务族，不能把其他系统的战令经验一起改流。</summary>
    /// <param name="group">系统任务taskType。</param><returns>121或122时为true。</returns>
    public static bool IsTaskGroup(int group) => group is 121 or 122;

    /// <summary>在真实玩家入游候选登记本赛期登录日；机器人启动不能调用此入口。</summary>
    /// <param name="role">真人入游时的独立候选。</param><param name="config">国战赛程配置。</param>
    public static void RecordLogin(RoleInfo role, GameConfig config)
    {
        CountryWarPassStateInfo state = Ensure(role, config);
        if (state.Season > 0 && DateTimeOffset.UtcNow.ToUnixTimeSeconds() < state.EndTime)
            state.LoginDays.Add(CurrentDay());
    }

    /// <summary>按客户端第9至10争夺日等exTime说明选择完整奖励数组，不再额外乘二。</summary>
    /// <param name="role">当前任务所属角色。</param><param name="config">完整国战赛程。</param>
    /// <param name="task">真实任务配置。</param><returns>原始普通或特殊时段奖励字段名。</returns>
    public static string TaskRewardField(RoleInfo role, GameConfig config, JsonElement task)
    {
        if (!task.TryGetProperty("exTime", out JsonElement time) ||
            TaskConfigCache.Int(time, "type") != 1 ||
            !time.TryGetProperty("range", out JsonElement range) || range.ValueKind != JsonValueKind.Array ||
            range.GetArrayLength() < 2 || !task.TryGetProperty("exAwardList", out JsonElement extra) ||
            extra.ValueKind != JsonValueKind.Array || extra.GetArrayLength() == 0)
            return "awardList";
        var phase = CountryWarHelper.Phase(role, config);
        long warStart = CountryWarHelper.Schedule(config, phase.Season).WarStart;
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        long warDay = warStart > 0 && now >= warStart ? (now - warStart) / 86400 + 1 : 0;
        return phase.Phase == 3 && warDay >= range[0].GetInt32() && warDay <= range[1].GetInt32()
            ? "exAwardList" : "awardList";
    }

    /// <summary>返回协议等级减1的UI等级；初始协议等级1显示激活态0。</summary>
    /// <param name="role">角色权威或候选状态。</param><returns>客户端显示等级，最低为0。</returns>
    public static int DisplayedLevel(RoleInfo role) => Math.Max(0, role.Game.CountryWarPass.Level - 1);

    /// <summary>结合真实等级配置核对经验及免费奖励事实，不允许损坏存档跳级领奖。</summary>
    /// <param name="role">当前角色。</param><param name="config">固定战令配置。</param>
    public static void Validate(RoleInfo role, GameConfig config)
    {
        CountryWarPassStateInfo state = role.Game.CountryWarPass;
        state.Validate();
        if (state.Season == 0) return;
        JsonElement rows = LevelRows(config, state);
        if (!rows.TryGetProperty(state.Level.ToString(CultureInfo.InvariantCulture), out JsonElement row) ||
            state.FreeClaimed.Any(level => level > state.Level ||
                !rows.TryGetProperty(level.ToString(CultureInfo.InvariantCulture), out _)) ||
            state.SupremeClaimed.Any(level => level > state.Level ||
                !rows.TryGetProperty(level.ToString(CultureInfo.InvariantCulture), out _)) ||
            row.TryGetProperty("exp", out JsonElement cost) && state.Experience >= cost.GetInt32() ||
            !row.TryGetProperty("exp", out _) && state.Experience != 0)
            throw new InvalidDataException("国战战令等级、经验或已领奖状态不符合配置。");
    }

    /// <summary>仅将当前剧本对应任务族的战令经验奖励分流，并保留其他真实任务奖励。</summary>
    /// <param name="role">候选角色。</param><param name="config">任务和战令配置。</param>
    /// <param name="taskType">服务端确认的任务族。</param><param name="rewards">任务原始奖励。</param>
    /// <returns>扣除已转入国战战令经验后的普通奖励。</returns>
    public static RewardInfo[] RouteTaskRewards(RoleInfo role, GameConfig config, int taskType,
        IEnumerable<RewardInfo> rewards)
    {
        RewardInfo[] values = rewards.ToArray();
        CountryWarPassStateInfo state = Ensure(role, config);
        int[] stories = config.Table("CountryWarBattlePassConfig").EnumerateObject()
            .Select(pair => int.Parse(pair.Name, CultureInfo.InvariantCulture)).Order().ToArray();
        int index = Array.IndexOf(stories, state.Story);
        JsonElement taskTypes = config.Table("CountryWarBattlePassBaseConfig").GetProperty("taskType");
        if (state.Season <= 0 || index < 0 || index >= taskTypes.GetArrayLength() ||
            taskTypes[index].GetInt32() != taskType) return values;
        long experience = values.Where(reward => reward.Type == 1 && reward.Id == 100024)
            .Sum(reward => reward.Count);
        if (experience > 0) AddExperience(role, config, experience);
        CountryWarHelper.RecordParticipation(role, config);
        return values.Where(reward => reward.Type != 1 || reward.Id != 100024).ToArray();
    }

    /// <summary>将真实国战任务或经验道具来源加入当前赛季战令并按等级成本推进。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定配置。</param>
    /// <param name="amount">正数经验，来源必须由调用方限定为本国战令。</param>
    /// <returns>实际吸收经验；配置上限外溢的经验不转入其他系统。</returns>
    public static long AddExperience(RoleInfo role, GameConfig config, long amount)
    {
        if (amount <= 0) throw new GameplayException("战令经验必须大于零。");
        CountryWarPassStateInfo state = Ensure(role, config);
        if (state.Season <= 0 || DateTimeOffset.UtcNow.ToUnixTimeSeconds() >= state.EndTime)
            throw new GameplayException("当前国战战令赛期已经结束或尚未开始。");
        JsonElement rows = LevelRows(config, state);
        int max = rows.EnumerateObject().Select(pair => pair.Value.GetProperty("level").GetInt32()).Max();
        long remaining = amount;
        while (remaining > 0 && state.Level < max)
        {
            JsonElement row = rows.GetProperty(state.Level.ToString(CultureInfo.InvariantCulture));
            int cost = row.TryGetProperty("exp", out JsonElement exp) ? exp.GetInt32() : 0;
            if (cost <= 0) break;
            int needed = Math.Max(0, cost - state.Experience);
            if (remaining < needed)
            {
                state.Experience = checked(state.Experience + (int)remaining);
                remaining = 0;
            }
            else
            {
                remaining -= needed;
                state.Level++;
                state.Experience = 0;
            }
        }
        return amount - remaining;
    }

    /// <summary>按配置领取未领免费奖励；同一轮次的等级不因重复请求重复发物。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">配置及奖励目标。</param>
    /// <param name="round">客户端当前轮次。</param><param name="levels">要领取的协议等级集合。</param>
    public static void Claim(RoleInfo role, GameConfig config, int round, IEnumerable<int> levels)
    {
        RequireOpen(role);
        CountryWarPassStateInfo state = Ensure(role, config);
        int[] requested = levels.ToArray();
        if (state.Season <= 0 || DateTimeOffset.UtcNow.ToUnixTimeSeconds() >= state.EndTime ||
            round != state.Round || requested.Length is < 1 or > 71 ||
            requested.Any(level => level <= 0) || requested.Distinct().Count() != requested.Length)
            throw new GameplayException("战令奖励请求的赛期、轮次或等级无效。");
        JsonElement rows = LevelRows(config, state);
        // 客户端“一键领取”按整段等级提交、且只把“基础奖励未领”算进等级列表，统帅奖励因此永远凑不进请求；
        // 这里把请求当成一次结算意图，清掉当前等级内所有未领的基础与统帅奖励，未解锁等级自然不在范围内。
        for (int level = 1; level <= state.Level; level++)
        {
            if (!rows.TryGetProperty(level.ToString(CultureInfo.InvariantCulture), out JsonElement row)) continue;
            if (!state.FreeClaimed.Contains(level) &&
                row.TryGetProperty("freeAward", out JsonElement free) && free.GetArrayLength() > 0)
            {
                RewardHelper.Apply(role, config, RewardHelper.Read(free), countryWarSeason: state.Season);
                state.FreeClaimed.Add(level);
            }
            // 统帅令已开通时补发至尊奖励；未开通的账号不动 SupremeClaimed，避免产生“已领”假位图。
            if (state.SupremeOwned && !state.SupremeClaimed.Contains(level) &&
                row.TryGetProperty("supremeAward", out JsonElement supreme) && supreme.GetArrayLength() > 0)
            {
                RewardHelper.Apply(role, config, RewardHelper.Read(supreme), countryWarSeason: state.Season);
                state.SupremeClaimed.Add(level);
            }
        }
    }

    /// <summary>保存客户端每日提示标记，只接受协议允许的0或1并按UTC+8跨日归零。</summary>
    /// <param name="role">候选角色。</param><param name="flag">客户端dayFlag。</param>
    public static void SetDayFlag(RoleInfo role, int flag)
    {
        RequireOpen(role);
        if (flag is < 0 or > 1) throw new GameplayException("战令每日标记仅支持0或1。");
        RefreshDayFlag(role.Game.CountryWarPass);
        role.Game.CountryWarPass.DayFlag = flag;
    }

    /// <summary>在UTC+8业务日切换时清除只用于客户端促销提示的标记。</summary>
    /// <param name="state">当前个人战令状态。</param>
    private static void RefreshDayFlag(CountryWarPassStateInfo state)
    {
        int day = CurrentDay();
        if (state.DayFlagDay == day) return;
        state.DayFlagDay = day;
        state.DayFlag = 0;
    }

    /// <summary>在准确赛期或日界清理国战任务状态及原领取键，不触碰其他任务族。</summary>
    /// <param name="role">候选角色。</param><param name="config">固定系统任务表。</param>
    /// <param name="dailyOnly">true只清理reset=1，false清理两个国战任务族。</param>
    private static void ResetTasks(RoleInfo role, GameConfig config, bool dailyOnly)
    {
        JsonElement table = config.Table("SystemTypeTaskConfig");
        foreach (int group in new[] { 121, 122 })
        {
            if (!table.TryGetProperty(group.ToString(CultureInfo.InvariantCulture), out JsonElement indexes)) continue;
            foreach (JsonProperty index in indexes.EnumerateObject())
            foreach (JsonProperty task in index.Value.EnumerateObject())
            {
                if (dailyOnly && TaskConfigCache.Int(task.Value, "reset") != 1) continue;
                string key = $"SystemTypeTaskConfig/{group}/{index.Name}/{task.Name}";
                role.Game.Tasks.Remove(key);
                role.Game.Claims.Remove("task:" + key);
            }
        }
    }

    /// <summary>生成UTC+8业务日期，登录去重和每日任务统一使用同一边界。</summary>
    /// <returns>yyyyMMdd形式整数。</returns>
    public static int CurrentDay() => int.Parse(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8))
        .ToString("yyyyMMdd", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    /// <summary>读取当前剧本、轮次的真实等级表，不从客户端等级推断配置奖励。</summary>
    /// <param name="config">固定配置。</param><param name="state">已初始化状态。</param>
    /// <returns>以协议等级字符串索引的配置对象。</returns>
    private static JsonElement LevelRows(GameConfig config, CountryWarPassStateInfo state)
    {
        JsonElement story = config.Entry("CountryWarBattlePassConfig", state.Story);
        return story.GetProperty(state.Round.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>读取配置中的战令周期天数，缺失或非法时拒绝建立虚构周期。</summary>
    /// <param name="config">固定战令配置。</param>
    /// <returns>正数周期天数。</returns>
    private static int PassRoundDays(GameConfig config)
    {
        JsonElement baseConfig = config.Table("CountryWarBattlePassBaseConfig");
        if (!baseConfig.TryGetProperty("roundDay", out JsonElement value) ||
            !value.TryInt32(out int days) || days <= 0 || days > 366)
            throw new InvalidDataException("国战战令roundDay配置无效。");
        return days;
    }

    /// <summary>按UTC+8服务器开服日计算战令周期起点。</summary>
    /// <param name="config">本服开服时间配置。</param><param name="cycle">一基周期编号。</param>
    /// <param name="roundDays">周期天数。</param><returns>当前周期起点。</returns>
    private static DateTimeOffset PassStart(GameConfig config, int cycle, int roundDays)
    {
        DateTime localDate = config.ServerOpenTime.ToOffset(TimeSpan.FromHours(8)).Date
            .AddDays(checked((cycle - 1) * roundDays));
        return new DateTimeOffset(localDate, TimeSpan.FromHours(8));
    }

    /// <summary>客户端 RechargeType.GuoZhanBattle(37)：国战战令至尊(统帅令)走原生充值面板。</summary>
    internal const int RechargeType = 37;

    /// <summary>至尊/统帅令承诺的直升等级，与 CountryWarBattlePassBaseConfig.buyTips 一致。</summary>
    private const int SupremeFreeLevels = 10;

    /// <summary>识别统帅令商品：type37、param固定0、payId等于配置supremePayId。</summary>
    /// <param name="config">固定配置。</param><param name="type">充值类型。</param>
    /// <param name="param">业务参数。</param><param name="payId">支付编号。</param>
    /// <returns>三元组命中CountryWarBattlePassBaseConfig.supremePayId时为真。</returns>
    internal static bool IsSupremeProduct(GameConfig config, int type, int param, int payId)
    {
        if (type != RechargeType || param != 0)
            return false;
        JsonElement baseConfig = config.Table("CountryWarBattlePassBaseConfig");
        return baseConfig.TryGetProperty("supremePayId", out JsonElement value) &&
            value.TryInt32(out int supremePayId) && supremePayId == payId;
    }

    /// <summary>购买前校验：系统226已开、本轮未购买、赛期仍在进行。</summary>
    /// <param name="role">权威角色或候选。</param><param name="config">固定配置。</param>
    public static void ValidateSupremePurchase(RoleInfo role, GameConfig config)
    {
        RequireOpen(role);
        CountryWarPassStateInfo state = Ensure(role, config);
        if (state.SupremeOwned)
            throw new GameplayException("统帅令已经激活。");
        if (state.Season <= 0 || DateTimeOffset.UtcNow.ToUnixTimeSeconds() >= state.EndTime)
            throw new GameplayException("当前国战战令赛期已经结束或尚未开始。");
    }

    /// <summary>激活统帅令：直升10级并立领1~10级至尊奖励，购买事实与奖励同候选保存。</summary>
    /// <param name="role">独立候选角色。</param><param name="config">固定配置。</param>
    public static void BuySupreme(RoleInfo role, GameConfig config)
    {
        ValidateSupremePurchase(role, config);
        CountryWarPassStateInfo state = role.Game.CountryWarPass;
        JsonElement rows = LevelRows(config, state);
        int max = rows.EnumerateObject().Select(pair => pair.Value.GetProperty("level").GetInt32()).Max();
        state.SupremeOwned = true;
        // “赛季战令直升10级”：按等级表逐级推进，当前等级内经验清零。
        for (int step = 0; step < SupremeFreeLevels && state.Level < max; step++)
        {
            state.Level++;
            state.Experience = 0;
        }
        // “立领统帅令10级奖励”：只发1~10级里确有supremeAward的档，已领档不重发。
        int top = Math.Min(SupremeFreeLevels, state.Level);
        for (int level = 1; level <= top; level++)
        {
            if (state.SupremeClaimed.Contains(level))
                continue;
            if (!rows.TryGetProperty(level.ToString(CultureInfo.InvariantCulture), out JsonElement row) ||
                !row.TryGetProperty("supremeAward", out JsonElement rewards) || rewards.GetArrayLength() == 0)
                continue;
            RewardHelper.Apply(role, config, RewardHelper.Read(rewards), countryWarSeason: state.Season);
            state.SupremeClaimed.Add(level);
        }
    }

    /// <summary>验证战令系统已达到客户端OpenSystemConfig[226]门槛。</summary>
    /// <param name="role">候选角色。</param>
    private static void RequireOpen(RoleInfo role)
    {
        if (!role.Game.OpenSystems.Contains(226))
            throw new GameplayException("统帅战令尚未开放。");
    }
}
