using System.Text.Json;

namespace WebGame.Server;

/// <summary>主线必经五绝、伏魔鼎与柱子登录投资，复用角色JSON和已有经济提交。</summary>
internal static class MainlandSupportHelper
{
    /// <summary>按当前层固定成本提升肉身十部位，与127通用成长共用持久等级键。</summary>
    /// <param name="role">独立经济候选。</param><param name="config">固定配置。</param>
    /// <param name="part">真实部位1至10，满阶或非法部位在支付前拒绝。</param>
    public static void UpgradeBodyPart(RoleInfo role, GameConfig config, int part)
    {
        if (!role.Game.OpenSystems.Contains(715) || part is < 1 or > 10)
            throw new GameplayException("肉身成圣尚未开放或部位无效。");
        JsonElement current = LevelGrowthHelper.Current(role, config, 165, part);
        int level = checked(LevelGrowthHelper.Level(role, 165, part) + 1);
        if (!LevelGrowthHelper.Branches(config, 165).GetProperty(part.ToString())
                .TryGetProperty(level.ToString(), out JsonElement next))
            throw new GameplayException("该肉身部位已达到最高等阶。");
        if (current.TryGetProperty("cond", out JsonElement conditions))
            GameplayConditionHelper.Require(role, config, conditions);
        // 固定快照全部肉身行成功率10000；不新增失败概率或另一份部位存档。
        if (Int(current, "rate") != 10000)
            throw new InvalidDataException("肉身成长成功率与已确认规则不一致。");
        RewardHelper.Consume(role, config, RewardHelper.Read(current.GetProperty("cost1")));
        role.Game.Counters[$"level-system:165:{part}"] = level;
        if (next.TryGetProperty("rewards", out JsonElement rewards))
            RewardHelper.Apply(role, config, RewardHelper.Read(rewards));
        GameplayEventHelper.OnEvent(role, config, new GameplayEvent("level-growth", 165, 1, role.MapId));
    }

    /// <summary>枚举已激活肉身当前层普通属性，不把特殊属性category2混入普通属性。</summary>
    /// <param name="role">角色事实。</param><param name="config">配置。</param>
    /// <param name="bonus">本轮全部常驻来源的680肉身加成万分比，不读取上轮Buff面板。</param>
    /// <returns>各部位独立来源；680只放大普通攻防生命，格挡与封神之力保持原值。</returns>
    public static IEnumerable<KeyValuePair<int, double>> BodyAttributes(RoleInfo role, GameConfig config,
        double bonus = 0)
    {
        foreach (int part in Enumerable.Range(1, 10))
        {
            if (LevelGrowthHelper.Level(role, 165, part) <= 0) continue;
            foreach (var attribute in LevelGrowthHelper.Attributes(role,
                         LevelGrowthHelper.Current(role, config, 165, part)))
            {
                bool basic = attribute.Key is >= 2 and <= 21 or 179 or 180 or 280 or 281 or 282;
                yield return basic ? new(attribute.Key,
                    Math.Floor(attribute.Value * (1 + Math.Max(0, bonus) / 10000))) : attribute;
            }
        }
    }

    /// <summary>按神界UI差值区间恢复封神之力增伤，调用方仅对神界怪物启用。</summary>
    /// <param name="source">攻击实体属性。</param><param name="target">怪物真实属性。</param>
    /// <param name="config">MathlogFix固定展示区间。</param><returns>原始伤害乘数。</returns>
    public static decimal GodPowerDamageMultiplier(IReadOnlyDictionary<int, double> source,
        IReadOnlyDictionary<int, double> target, GameConfig config)
    {
        double power = source.GetValueOrDefault(798);
        if (power <= 0) return 1;
        double difference = power - target.GetValueOrDefault(798);
        foreach (JsonProperty property in config.Table("MathlogFix").GetProperty("798").EnumerateObject())
        {
            JsonElement row = property.Value, range = row.GetProperty("range");
            if (difference >= range[0].GetDouble() && difference <= range[1].GetDouble())
                return 1 + row.GetProperty("show").GetDecimal() / 10000m;
        }
        return 1;
    }

    /// <summary>执行一次五绝修炼；按下一层配置的概率和保级规则保留历史最高属性。</summary>
    /// <param name="role">候选角色。</param><param name="config">固定配置。</param><param name="index">五绝位置。</param>
    public static void UpgradeFive(RoleInfo role, GameConfig config, int index)
    {
        int level = role.Game.Counters.GetValueOrDefault($"five-supreme:{index}");
        if (!config.Table("FiveSupremeLevelConfig").TryGetProperty(index.ToString(), out JsonElement levels) ||
            !levels.TryGetProperty((level + 1).ToString(), out JsonElement next))
            throw new GameplayException("五绝位置无效或已满级。");
        RewardHelper.Consume(role, config, RewardHelper.Read(next.GetProperty("costs")));
        bool success = Random.Shared.Next(10000) < Int(next, "rate");
        int current = success ? level + 1 : Int(next, "notDown") == 1 ? level : Math.Max(0, level - 1);
        role.Game.Counters[$"five-supreme:{index}"] = current;
        role.Game.Counters[$"five-supreme:max:{index}"] = Math.Max(current,
            role.Game.Counters.GetValueOrDefault($"five-supreme:max:{index}"));
        role.Game.Counters["five-supreme:count"] = checked(
            role.Game.Counters.GetValueOrDefault("five-supreme:count") + 1);
    }

    /// <summary>达到配置累计次数后消耗一键修满成本，次数本身作为历史统计不清零。</summary>
    /// <param name="role">候选角色。</param><param name="config">固定配置。</param>
    public static void FullFive(RoleInfo role, GameConfig config)
    {
        JsonElement row = config.Table("FiveSupremeBaseConfig");
        if (role.Game.Counters.GetValueOrDefault("five-supreme:count") < Int(row, "count"))
            throw new GameplayException("五绝修炼次数不足。");
        if (config.Table("FiveSupremeLevelConfig").EnumerateObject().All(branch =>
            !branch.Value.TryGetProperty((role.Game.Counters.GetValueOrDefault(
                $"five-supreme:{branch.Name}") + 1).ToString(), out _)))
            throw new GameplayException("五绝已经全部满级。");
        RewardHelper.Consume(role, config, RewardHelper.Read(row.GetProperty("cost")));
        foreach (JsonProperty branch in config.Table("FiveSupremeLevelConfig").EnumerateObject())
        {
            int level = branch.Value.EnumerateObject().Max(value => int.Parse(value.Name));
            role.Game.Counters[$"five-supreme:{branch.Name}"] = level;
            role.Game.Counters[$"five-supreme:max:{branch.Name}"] = level;
        }
    }

    /// <summary>领取五绝历史最高层满足的套装奖励，不随失败掉级重复发奖。</summary>
    /// <param name="role">候选角色。</param><param name="config">配置。</param><param name="index">套装。</param>
    public static void ClaimFive(RoleInfo role, GameConfig config, int index)
    {
        if (!config.Table("FiveSupremeSuitConfig").TryGetProperty(index.ToString(), out JsonElement suit) ||
            !suit.TryGetProperty("rewards", out JsonElement rewards) ||
            config.Table("FiveSupremeLevelConfig").EnumerateObject().Any(branch =>
                role.Game.Counters.GetValueOrDefault($"five-supreme:max:{branch.Name}") < Int(suit, "needLv")))
            throw new GameplayException("五绝套装领奖条件未满足。");
        if (role.Game.Claims.Add($"five-supreme:reward:{index}"))
            RewardHelper.Apply(role, config, RewardHelper.Read(rewards));
    }

    /// <summary>由固定配方合成鬼域伏魔鼎，首次激活与原道具消耗同时保存。</summary>
    /// <param name="role">候选。</param><param name="config">配置。</param>
    public static void ActivateDoom(RoleInfo role, GameConfig config)
    {
        int current = role.Game.Counters.GetValueOrDefault("doom-sphere:id"), id = current + 1;
        if (id is not (1 or 2))
            throw new GameplayException("吞噬法宝已经全部激活。");
        if (id == 2 && (!role.Game.OpenSystems.Contains(1065) ||
            role.Game.Counters.GetValueOrDefault("doom-sphere:level") < 30))
            throw new GameplayException("起源古器尚未开放或伏魔鼎未达到30阶。");
        JsonElement row = config.Table("DevourExpUnlockConfig").GetProperty(id.ToString());
        RewardHelper.Consume(role, config, RewardHelper.Read(row.GetProperty("cost")));
        role.Game.Counters["doom-sphere:id"] = id;
        role.Game.Counters["doom-sphere:level"] = 1;
        role.Game.Counters["doom-sphere:exp"] = 0;
        role.Game.Claims.Add($"doom-sphere:active:{id}");
    }

    /// <summary>激活准确useType75法宝，外层已扣一件物品；进化保留旧类已激活事实。</summary>
    /// <param name="role">独立候选。</param><param name="config">固定配置。</param>
    /// <param name="entry">真实物品配置。</param><param name="count">只能使用一件。</param>
    public static void UseDoomArtifact(RoleInfo role, GameConfig config, JsonElement entry, int count)
    {
        if (Int(entry, "useType") != 75 || count != 1 ||
            !entry.TryGetProperty("useArg", out JsonElement argument) || argument.ValueKind != JsonValueKind.Number)
            throw new GameplayException("法宝激活道具无效。");
        int id = argument.GetInt32();
        int itemId = id == 1 ? 21136 : id == 2 ? 21301 : 0;
        if (itemId == 0 || Int(entry, "id") != itemId ||
            !config.Table("DevourExpLevelConfig").TryGetProperty(id.ToString(), out _) ||
            role.Game.Counters.GetValueOrDefault("doom-sphere:id") >= id)
            throw new GameplayException("该法宝已经激活或激活参数无效。");
        if (!role.Game.OpenSystems.Contains(id == 1 ? 708 : 1065))
            throw new GameplayException("该法宝玩法尚未开放。");
        if (id == 2)
            role.Game.Claims.Add("doom-sphere:active:1");
        role.Game.Claims.Add($"doom-sphere:active:{id}");
        role.Game.Counters["doom-sphere:id"] = id;
        role.Game.Counters["doom-sphere:level"] = 1;
        role.Game.Counters["doom-sphere:exp"] = 0;
    }

    /// <summary>吞噬经验达到当前行门槛后升阶，经验保持累计值。</summary>
    /// <param name="role">候选。</param><param name="config">配置。</param>
    public static void UpgradeDoom(RoleInfo role, GameConfig config)
    {
        int id = role.Game.Counters.GetValueOrDefault("doom-sphere:id");
        int level = role.Game.Counters.GetValueOrDefault("doom-sphere:level");
        if (id <= 0 || !config.Table("DevourExpLevelConfig").TryGetProperty(id.ToString(), out JsonElement rows) ||
            !rows.TryGetProperty(level.ToString(), out JsonElement row) ||
            !rows.TryGetProperty((level + 1).ToString(), out _))
            throw new GameplayException("鬼域伏魔鼎尚未激活或已经满阶。");
        if (role.Game.Counters.GetValueOrDefault("doom-sphere:exp") < Int(row, "expLimit"))
            throw new GameplayException("吞噬经验尚未达到升阶要求。");
        RewardHelper.Consume(role, config, RewardHelper.Read(row.GetProperty("cost")));
        role.Game.Counters["doom-sphere:level"] = level + 1;
    }

    /// <summary>处理奖励货币准确映射到当前吞噬法宝的经验道具，不以物品展示分类猜测useType。</summary>
    /// <param name="role">使用候选。</param><param name="config">配置。</param><param name="entry">物品配置。</param>
    /// <param name="count">准确使用数量。</param>
    public static void UseDoomExperience(RoleInfo role, GameConfig config, JsonElement entry, int count)
    {
        int id = role.Game.Counters.GetValueOrDefault("doom-sphere:id");
        int level = role.Game.Counters.GetValueOrDefault("doom-sphere:level");
        if (id <= 0 || count <= 0)
            throw new GameplayException("请先激活鬼域伏魔鼎。");
        JsonElement row = config.Table("DevourExpLevelConfig").GetProperty(id.ToString()).GetProperty(level.ToString());
        JsonElement argument = entry.GetProperty("useArg");
        if (argument.ValueKind != JsonValueKind.Array || argument.GetArrayLength() != 1 ||
            Int(entry, "useType") != 3 || Int(argument[0], "type") != 0 ||
            Int(argument[0], "id") != Int(config.Table("DevourExpConfig").GetProperty(id.ToString()), "currency") ||
            Int(argument[0], "count") <= 0)
            throw new GameplayException("该吞噬经验道具参数无效。");
        int current = role.Game.Counters.GetValueOrDefault("doom-sphere:exp");
        int maximum = DoomExperienceCapacity(role, config);
        if (current >= maximum)
            throw new GameplayException("吞噬经验已满，请先升阶。");
        long added = checked((long)Int(argument[0], "count") * count);
        long perItem = Int(argument[0], "count");
        long maximumItems = ((long)maximum - current + perItem - 1) / perItem;
        if (count > maximumItems)
            throw new GameplayException("本批吞噬经验道具数量超过当前可使用数量。");
        // 客户端按ceil选择数量，最后一件余量截尾与其使用提示保持一致。
        role.Game.Counters["doom-sphere:exp"] = checked((int)Math.Min(maximum, current + added));
    }

    /// <summary>识别配置明确对应吞噬法宝的经验物品，未激活时也应进入专属校验而非普通发币。</summary>
    /// <param name="config">固定配置。</param><param name="entry">物品定义。</param>
    /// <returns>单项准确吞噬经验奖励。</returns>
    public static bool IsDoomExperienceItem(GameConfig config, JsonElement entry)
    {
        if (Int(entry, "useType") != 3 || !entry.TryGetProperty("useArg", out JsonElement arguments) ||
            arguments.ValueKind != JsonValueKind.Array || arguments.GetArrayLength() != 1 ||
            Int(arguments[0], "type") != 0 || Int(arguments[0], "count") <= 0)
            return false;
        int currency = Int(arguments[0], "id");
        return config.Table("DevourExpConfig").EnumerateObject()
            .Any(row => Int(row.Value, "currency") == currency);
    }

    /// <summary>无限储存特权取该类最高阶容量，否则只可存到当前阶门槛。</summary>
    /// <param name="role">当前法宝与特权事实。</param><param name="config">固定配置。</param>
    /// <returns>累计经验容量；未激活为零。</returns>
    public static int DoomExperienceCapacity(RoleInfo role, GameConfig config)
    {
        int id = role.Game.Counters.GetValueOrDefault("doom-sphere:id");
        if (id <= 0) return 0;
        JsonElement levels = config.Table("DevourExpLevelConfig").GetProperty(id.ToString());
        int special = Int(config.Table("DevourExpConfig").GetProperty(id.ToString()), "limitSpecAttr");
        int limit = PrivilegeHelper.SpecialAttributes(role, config).GetValueOrDefault(special);
        int level = role.Game.Counters.GetValueOrDefault("doom-sphere:level");
        if (limit > 0)
            level = levels.EnumerateObject().Max(row => int.Parse(row.Name));
        return Int(levels.GetProperty(level.ToString()), "expLimit");
    }

    /// <summary>真实怪物死亡结算内吞噬对应地图邪灵，调用者沿既有死亡幂等键保存。</summary>
    /// <param name="role">奖励归属主人候选。</param><param name="config">固定配置。</param>
    /// <param name="sceneId">怪物真实死亡场景。</param><returns>本次实际增加经验，满容量为零。</returns>
    public static int OnDoomMonsterKilled(RoleInfo role, GameConfig config, int sceneId)
    {
        int id = role.Game.Counters.GetValueOrDefault("doom-sphere:id");
        if (!(id == 1 && sceneId is >= 52010 and <= 52012 ||
              id == 2 && sceneId is >= 52013 and <= 52017))
            return 0;
        int special = Int(config.Table("DevourExpConfig").GetProperty(id.ToString()), "addSpecAttr");
        int bonus = PrivilegeHelper.SpecialAttributes(role, config).GetValueOrDefault(special);
        // 本地规则：固定客户端没有每只邪灵数量表，UI每吞噬一个邪灵按一次死亡给1点基础经验。
        int amount = checked(1 + Math.Max(0, bonus) / 10000);
        int current = role.Game.Counters.GetValueOrDefault("doom-sphere:exp");
        int added = Math.Min(Math.Max(0, DoomExperienceCapacity(role, config) - current), amount);
        role.Game.Counters["doom-sphere:exp"] = checked(current + added);
        return added;
    }

    /// <summary>处理固定两张法宝直升卡；已达到目标时只兑换配置经验物品，不重复追加展示属性。</summary>
    /// <param name="role">独立候选，外层已扣卡。</param><param name="config">固定配置。</param>
    /// <param name="entry">useType77的准确卡。</param><param name="count">每次一张。</param>
    public static void UseDoomLevelCard(RoleInfo role, GameConfig config, JsonElement entry, int count)
    {
        int itemId = Int(entry, "id");
        if (count != 1 || Int(entry, "useType") != 77 || itemId is not (21154 or 21305))
            throw new GameplayException("法宝直升卡参数无效。");
        JsonElement argument = entry.GetProperty("useArg");
        int id = Int(argument, "id"), maximum = Int(argument, "maxLv");
        if (role.Game.Counters.GetValueOrDefault("doom-sphere:id") != id)
            throw new GameplayException("请先激活对应法宝再使用直升卡。");
        if (role.Game.Counters.GetValueOrDefault("doom-sphere:level") >= maximum)
        {
            RewardHelper.Apply(role, config, RewardHelper.Read(argument.GetProperty("rewards")));
            return;
        }
        JsonElement target = config.Table("DevourExpLevelConfig").GetProperty(id.ToString())
            .GetProperty(maximum.ToString());
        role.Game.Counters["doom-sphere:level"] = maximum;
        // 卡片addAttr为直升后的展示镜像，实际属性由新层和累计吞噬经验恢复。
        role.Game.Counters["doom-sphere:exp"] = Math.Max(
            role.Game.Counters.GetValueOrDefault("doom-sphere:exp"), Int(target, "expLimit"));
    }

    /// <summary>公共柱子依次开放投资包，个人指引完成是共同前置。</summary>
    /// <param name="role">角色。</param><param name="config">配置。</param><param name="id">投资包。</param>
    /// <returns>投资包已开放。</returns>
    public static bool InvestmentUnlocked(RoleInfo role, GameConfig config, int id)
    {
        if (!config.Table("LandMainlineInvestGiftConfig").TryGetProperty(id.ToString(), out JsonElement gift))
            return false;
        int pillar = Int(gift, "preheatId");
        return role.Game.Claims.Contains("task:AchievementTaskConfig/300003") &&
            Enumerable.Range(1, Math.Max(0, pillar - 1)).All(value => MainlandHelper.IsPillarFinished(config, value));
    }

    /// <summary>按真正登录过的上海日期累计开放投资包登录天数，离线自然日不算登录次数。</summary>
    /// <param name="role">登录候选。</param><param name="config">配置。</param>
    public static void OnLogin(RoleInfo role, GameConfig config)
    {
        RefreshTrialDay(role);
        int day = int.Parse(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8)).ToString("yyyyMMdd"),
            System.Globalization.CultureInfo.InvariantCulture);
        foreach (JsonProperty gift in config.Table("LandMainlineInvestGiftConfig").EnumerateObject())
            if (InvestmentUnlocked(role, config, int.Parse(gift.Name)) &&
                role.Game.Counters.GetValueOrDefault($"mainland:login-day:{gift.Name}") != day)
            {
                role.Game.Counters[$"mainland:login-day:{gift.Name}"] = day;
                role.Game.Counters[$"mainland:login-count:{gift.Name}"] =
                    checked(role.Game.Counters.GetValueOrDefault($"mainland:login-count:{gift.Name}") + 1);
            }
    }

    /// <summary>领取投资阶梯；同一请求先领取免费部分，已购付费部分之后单独领取。</summary>
    /// <param name="role">候选。</param><param name="config">配置。</param><param name="id">投资包。</param>
    /// <param name="index">准确任务位置。</param>
    public static void ClaimInvestment(RoleInfo role, GameConfig config, int id, int index)
    {
        if (!InvestmentUnlocked(role, config, id) ||
            !config.Table("LandMainlineInvestConfig").TryGetProperty(id.ToString(), out JsonElement rows) ||
            !rows.TryGetProperty(index.ToString(), out JsonElement row) ||
            role.Game.Counters.GetValueOrDefault($"mainland:login-count:{id}") < Int(row, "target"))
            throw new GameplayException("投资任务尚未开放或登录天数不足。");
        string free = $"mainland:investment-free:{id}:{index}", paid = $"mainland:investment-paid:{id}:{index}";
        bool isFree = !role.Game.Claims.Contains(free);
        if (!isFree && (!role.Game.Claims.Contains($"mainland:investment-bought:{id}") ||
            role.Game.Claims.Contains(paid)))
            throw new GameplayException("尚未购买该投资或奖励已经领取。");
        RewardHelper.Apply(role, config, RewardHelper.Read(row.GetProperty(isFree ? "reward" : "costReward")));
        role.Game.Claims.Add(isFree ? free : paid);
    }

    /// <summary>汇总历史最高五绝属性及当前套装、鬼域鼎属性，均属于常驻来源。</summary>
    /// <param name="role">角色。</param><param name="config">配置。</param><returns>独立属性来源。</returns>
    public static IEnumerable<KeyValuePair<int, double>> Attributes(RoleInfo role, GameConfig config)
    {
        int trialLevel = role.Game.Counters.GetValueOrDefault("heaven-trial:level");
        if (trialLevel > 0 && config.Table("HeavenTribulationConfig")
                .TryGetProperty(trialLevel.ToString(), out JsonElement trial))
            foreach (var attribute in ReadAttributes(role, trial.GetProperty("attr")))
                yield return attribute;
        foreach (JsonProperty branch in config.Table("FiveSupremeLevelConfig").EnumerateObject())
        {
            int level = role.Game.Counters.GetValueOrDefault($"five-supreme:max:{branch.Name}");
            if (level > 0)
                foreach (var attribute in ReadAttributes(role, branch.Value.GetProperty(level.ToString()).GetProperty("attr")))
                    yield return attribute;
        }
        JsonElement suit = config.Table("FiveSupremeSuitConfig").EnumerateObject().Select(pair => pair.Value)
            .Where(row => config.Table("FiveSupremeLevelConfig").EnumerateObject().All(branch =>
                role.Game.Counters.GetValueOrDefault($"five-supreme:{branch.Name}") >= Int(row, "needLv")))
            .OrderByDescending(row => Int(row, "index")).FirstOrDefault();
        if (suit.ValueKind == JsonValueKind.Object)
            foreach (var attribute in ReadAttributes(role, suit.GetProperty("attr")))
                yield return attribute;
        int id = role.Game.Counters.GetValueOrDefault("doom-sphere:id");
        int current = role.Game.Counters.GetValueOrDefault("doom-sphere:level");
        if (id > 0 && current > 0)
        {
            JsonElement row = config.Table("DevourExpLevelConfig").GetProperty(id.ToString())
                .GetProperty(current.ToString());
            foreach (var attribute in ReadAttributes(role, row.GetProperty("attrs")))
                yield return attribute;
            int experience = Math.Min(role.Game.Counters.GetValueOrDefault("doom-sphere:exp"), Int(row, "expLimit"));
            foreach (var attribute in ReadAttributes(role, row.GetProperty("expAttrs")))
                yield return new(attribute.Key, attribute.Value * experience);
        }
    }

    /// <summary>识别固定天劫个人地图，不根据玩家传入的任意副本号开放私有归属。</summary>
    /// <param name="instance">副本。</param><param name="scene">场景。</param><returns>是否天劫地图。</returns>
    public static bool IsTrialMap(int instance, int scene) =>
        instance is >= 26300 and <= 26308 && scene == instance;

    /// <summary>天劫各玩家使用独立场景，防止旁人替抗伤害或观察他人实体。</summary>
    /// <param name="role">当前角色。</param><returns>个人场景归属或零。</returns>
    public static long OwnerActorId(RoleInfo role) =>
        IsTrialMap(role.InstanceId, role.MapId) ? role.ActorId : 0;

    /// <summary>上海日刷新每日成功和重置计数，失败减少的天雷数保留到主动重置或渡劫成功。</summary>
    /// <param name="role">保存候选。</param>
    public static void RefreshTrialDay(RoleInfo role)
    {
        int day = ItemUseCountHelper.CurrentDay();
        if (role.Game.Counters.GetValueOrDefault("heaven-trial:day") != day)
        {
            role.Game.Counters["heaven-trial:day"] = day;
            role.Game.Counters["heaven-trial:success"] = 0;
            role.Game.Counters["heaven-trial:resets"] = 0;
        }
    }

    /// <summary>断线的天劫实例不重建，回到主城并保留已经扣除的门票和持久失败次数。</summary>
    /// <param name="role">登录发布前的候选。</param><param name="config">固定地图目录。</param>
    public static void NormalizeLogin(RoleInfo role, GameConfig config)
    {
        RefreshTrialDay(role);
        if (!IsTrialMap(role.InstanceId, role.MapId))
            return;
        SceneInfo town = config.GetMap(50003, 7003);
        (int ax, int ay) = DragonDungeonHelper.Anchor(town);
        (int x, int y) = DragonDungeonHelper.Nearest(town, ax, ay);
        role.InstanceId = town.InstanceId; role.MapId = town.SceneId;
        role.X = x; role.Y = y; role.Direction = 0;
    }

    /// <summary>读取公共和本职业的配置属性数组。</summary><param name="role">职业事实。</param>
    /// <param name="attrs">分支对象。</param><returns>原始属性项。</returns>
    private static IEnumerable<KeyValuePair<int, double>> ReadAttributes(RoleInfo role, JsonElement attrs)
    {
        foreach (string branch in new[] { "0", role.Job.ToString() })
            if (attrs.TryGetProperty(branch, out JsonElement array))
                foreach (JsonElement value in array.EnumerateArray())
                    yield return new(Int(value, "type"), value.GetProperty("value").GetDouble());
    }

    /// <summary>读取可选整数。</summary><param name="row">对象。</param><param name="name">字段。</param>
    /// <returns>整数或零。</returns>
    private static int Int(JsonElement row, string name) => TaskConfigCache.Int(row, name);
}
