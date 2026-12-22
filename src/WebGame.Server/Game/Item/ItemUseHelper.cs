using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WebGame.Server;

/// <summary>统一校验和执行道具效果；只修改候选角色，保存及协议通知由外层处理。</summary>
internal sealed partial class ItemUseHelper
{
    private readonly GameConfig config;
    private readonly Dictionary<int, JsonElement> entries;
    private readonly JsonElement[] countedEntries;
    private readonly Dictionary<int, ItemUseRegistration> handlers = [];
    private readonly ConcurrentDictionary<(int ItemId, int Job, int Sex), Lazy<ItemRandomResolution>> randomRules = [];

    /// <summary>索引全量物品，注册已实现效果，并为其余配置类型保留明确分支。</summary>
    /// <param name="config">已恢复字段引用的固定客户端配置。</param>
    public ItemUseHelper(GameConfig config)
    {
        this.config = config;
        entries = config.Table("ItemConfig").EnumerateObject()
            .ToDictionary(entry => int.Parse(entry.Name, CultureInfo.InvariantCulture), entry => entry.Value);
        countedEntries = entries.Values.Where(entry => entry.TryGetProperty("useCount", out _))
            .OrderBy(entry => entry.GetProperty("id").GetInt32()).ToArray();
        RegisterEffects();
        // 新配置出现未知类型时也必须落入明确的保留分支，不能回退成“扣物成功”。
        foreach (JsonElement entry in entries.Values)
            if (entry.TryGetProperty("useType", out JsonElement type) && type.TryInt32(out int id))
                handlers.TryAdd(id, new ItemUseRegistration($"配置类型 {id}", null));
    }

    /// <summary>提供已登记类型数量，用于启动日志核对全量配置覆盖。</summary>
    public int TypeCount => handlers.Count;
    internal static readonly string[] sourceArray = ["attrs", "addAttr", "addAttr2", "effAttr2"];

    /// <summary>读取已索引的次数限制配置，不在每次通知扫描全量物品表。</summary>
    /// <param name="role">权威角色快照。</param><param name="day">本次通知固定的业务日。</param>
    /// <returns>按道具编号排序的客户端次数状态。</returns>
    public (int ItemId, int Used, int Group)[] UseCounts(RoleInfo role, int day) =>
        countedEntries.Select(entry => ItemUseCountHelper.State(role, entry, day)).ToArray();

    /// <summary>在调用方的独立角色快照内执行一次完整使用，任何异常都必须放弃该快照。</summary>
    /// <param name="role">尚未保存、未发布的候选角色。</param>
    /// <param name="request">服务端已解码的使用数量、原始选择索引及可选实例归属。</param>
    /// <returns>实际发放的奖励，供保存成功后的奖励窗口显示；其他状态走统一差异同步。</returns>
    /// <exception cref="GameplayException">条件不满足、类型预留或配置证据不完整，不发布任何变更。</exception>
    public ItemUseResult Use(RoleInfo role, ItemUseRequest request)
    {
        // 19 是万界争锋背包（BagType.CountryWar）：万界自选礼包/碎片双击时客户端带的就是这个容器。
        if (request.Count is < 1 or > 500 || request.BagType is not (0 or 1 or 2 or 8 or 19) ||
            request.Selection < 0 || request.Uid is not null && request.BagType == 0 ||
            request.Uid is null && request.BagType == 2)
            throw new GameplayException("道具使用数量、容器或选择项无效，物品已保留。");
        if (!entries.TryGetValue(request.ItemId, out JsonElement entry))
            throw new GameplayException("道具配置不存在，物品已保留。");
        // 转生丹按总转生上限裁剪批量数量：客户端一次提交全部持有量时，
        // 超过上限的批次若整体拒绝，会表现为“转生越高越不能用”（例如持50颗在51转整批失败）。
        if (entry.TryGetProperty("useType", out JsonElement pillType) &&
            pillType.ValueKind == JsonValueKind.Number && pillType.GetInt32() == 65 &&
            entry.TryGetProperty("useArg", out JsonElement pillArg) &&
            pillArg.ValueKind == JsonValueKind.Array && pillArg.GetArrayLength() == 4 &&
            pillArg[0].ValueKind == JsonValueKind.Number && pillArg[0].GetInt32() == 2 &&
            pillArg[1].ValueKind == JsonValueKind.Number && pillArg[1].GetInt32() == 1 &&
            pillArg[2].ValueKind == JsonValueKind.Number && pillArg[3].ValueKind == JsonValueKind.Number)
        {
            int pillLimit = pillArg[2].GetInt32(), pillStep = pillArg[3].GetInt32();
            if (pillStep <= 0)
                throw new GameplayException("转生丹成长参数无效，物品已保留。");
            long remain = (long)pillLimit - role.Game.RebirthLevel - role.Game.ExtraRebirthLevel;
            long usable = remain <= 0 ? 0 : (remain + pillStep - 1) / pillStep;
            if (usable <= 0)
                throw new GameplayException("转生已达上限，物品已保留。");
            if (request.Count > usable)
                request = request with { Count = checked((int)Math.Min(request.Count, usable)) };
        }
        // 武神召唤碎片（83001~83008 与 83065）：SummonStarUpConfig 里每尊武神每星固定消耗
        // shardItem.count 枚（10 枚，1009 的 83065 为 1 枚），第1星即「集齐10枚碎片召唤」。
        // 碎片的 useType 在配置里是空的，旧入口直接落“装备、材料或独立玩法入口”拒绝，
        // 实机就是浮窗里点「使用」报“无法使用”；这里按整星数量截断数量，走 26/3 同一条升星事实。
        if (WuShenStarUpHelper.TryFindByShard(config, request.ItemId, out int starSummonId))
        {
            if (request.Selection != 0)
                throw new GameplayException("武神碎片不支持自选，物品已保留。");
            int perStar = WuShenStarUpHelper.ShardCost(config, starSummonId);
            if (perStar <= 0)
                throw new GameplayException("武神碎片数量配置缺失，物品已保留。");
            // 双击「使用」客户端只带 1 件，按一次整星（10 枚）执行；多选则按整星截断。
            int stars = Math.Max(1, request.Count / perStar);
            if (WuShenStarUpHelper.BagCount(role, request.ItemId) < (long)stars * perStar)
                throw new GameplayException($"武神碎片需要{perStar}枚才能升1星，物品已保留。");
            request = request with { Count = stars * perStar };
        }
        try
        {
            ValidateSources(role, request);
            CheckConditions(role, entry);
            int day = ItemUseCountHelper.CurrentDay();
            ItemUseCountHelper.Validate(role, entry, request.Count, day);
            ItemUseContext context = new(role, entry, request);
            Action<ItemUseContext> effect = ResolveEffect(context);
            // 源道具先腾出格子；后续容量、奖励或效果失败只影响外层会丢弃的候选。
            Consume(role, request);
            // 已拥有或已激活的重复道具不再报错，按每件1万非流通灵符回收。
            try { effect(context); }
            catch (DuplicateItemException)
            {
                RewardHelper.Apply(role, config, [new RewardInfo(0, 33, checked(10000L * request.Count))]);
            }
            RewardInfo[] rewards = context.Rewards.GroupBy(item => (item.Type, item.Id))
                .Select(group => new RewardInfo(group.Key.Type, group.Key.Id, group.Sum(item => item.Count)))
                .ToArray();
            RewardInfo[] feedback = FeedbackRewards(rewards);
            // 产物沿用现有RewardHelper的绑定规则，不递归伪造子道具使用请求。
            RewardHelper.Apply(role, config, rewards);
            // 使用事实和实际效果一起保存，失败的候选不会消耗次数。
            ItemUseCountHelper.Record(role, entry, request.Count, day);
            GameplayEventHelper.OnEvent(role, config,
                new GameplayEvent("item-use", request.ItemId, request.Count, role.MapId));
            return new ItemUseResult(feedback);
        }
        catch (Exception exception) when (exception is InvalidOperationException or FormatException or
            OverflowException or KeyNotFoundException)
        {
            throw new GameplayException($"道具 {request.ItemId} 的参数不完整或数值越界，物品已保留。");
        }
    }

    /// <summary>万兽魂匣按 awardPreview 的唯一固定产物发放魂兽之息，按使用数量等比放大。</summary>
    /// <param name="context">本次候选角色、原始配置与已提交数量。</param>
    private void UseBeastSoulBox(ItemUseContext context)
    {
        if (!context.Entry.TryGetProperty("awardPreview", out JsonElement preview) ||
            preview.ValueKind != JsonValueKind.Array || preview.GetArrayLength() != 1)
            throw new InvalidDataException("万兽魂匣的固定奖励配置缺失，物品已保留。");
        JsonElement single = preview[0];
        context.Rewards.Add(new RewardInfo(single.GetProperty("type").GetInt32(),
            single.GetProperty("id").GetInt32(),
            checked(single.GetProperty("count").GetInt64() * context.Request.Count)));
    }

    /// <summary>先按客户端专属入口分流，再从已注册的真实使用类型选择效果。</summary>
    /// <param name="context">本次候选角色及原始道具参数。</param>
    /// <returns>唯一效果处理函数；未开放入口直接抛出业务提示。</returns>
    private Action<ItemUseContext> ResolveEffect(ItemUseContext context)
    {
        JsonElement entry = context.Entry;
        int itemId = context.Request.ItemId;
        int type = entry.TryGetProperty("useType", out JsonElement value) ? value.GetInt32() : -1;
        bool optionalJump = entry.TryGetProperty("jumpUse", out JsonElement jump) &&
            jump.ValueKind == JsonValueKind.Object &&
            jump.TryGetProperty("type", out JsonElement jumpType) && jumpType.GetInt32() == 1 &&
            jump.TryGetProperty("jump", out JsonElement target) && target.GetInt32() == 69;
        // 名称写「任选」但表里漏行的礼包(41020)由别名行提供选项，按自选礼包处理，
        // 不能让 useType=1 把它当成随机箱从 awardPreview 抽一件。
        bool optionalGift = type == 7 || optionalJump || ItemGiftHelper.OptionalGiftConfigId(itemId) != itemId;
        // 自选参数必须先验证，赞助卡等专属分支不能绕过入口语义。
        if (context.Request.Selection > 0)
        {
            if (entry.TryGetProperty("jumpUse", out _) && !optionalJump)
                throw new GameplayException($"道具 {itemId} 的专属玩法入口尚未接通，物品已保留。");
            if (!optionalGift)
                throw new GameplayException("该道具不是已接通的自选礼包，物品已保留。");
            CheckDescription(entry, [1, 8, 29]);
            return UseOptionalGift;
        }
        // 赞助卡跳转1180拥有首开与重复回收两种效果，不能按普通useArg礼包处理。
        if (SponsorHelper.IsCard(itemId))
            return value => SponsorHelper.UseConsumedCard(value.Role, config,
                value.Request.ItemId, value.Request.Count);
        if (SkillHelper.IsLegacyBook(itemId))
            return value => value.Rewards.AddRange(SkillHelper.ExchangeLegacyBook(value.Role, config,
                value.Entry, value.Request.Count));
        if (FlyingSwordHelper.IsItem(itemId))
            return value => FlyingSwordHelper.UseConsumedItem(value.Role, config,
                value.Entry, value.Request.Count);
        // 武神召唤碎片：数量已在 Use() 里按整星截断，碎片也已由 Consume 扣除，
        // 这里只补扣各星级的灵符成本并累加星级（与 26/3 面板升星同一条计数器）。
        if (context.Request.Selection == 0 && WuShenStarUpHelper.TryFindByShard(config, itemId, out int summonId))
        {
            int perStar = Math.Max(1, WuShenStarUpHelper.ShardCost(config, summonId));
            return value => WuShenStarUpHelper.Up(value.Role, config, summonId,
                Math.Max(1, value.Request.Count / perStar), shardsPaid: true);
        }
        // 至尊武神召唤卡（83057~83064）：useType=1/useArg.dropId=1200002~1200009，全服没有这些权重表，
        // 说明文写「可召唤至尊武神·XXX」。旧入口落到 UseRandomGift 的 descIndex 校验，
        // 日志实录「83063 描述类别=270 未接通 → 3/8 请求被拒绝」，实机就是召唤卡点不开。
        if (context.Request.Selection == 0 && WuShenStarUpHelper.TryFindBySummonCard(config, itemId, out int cardSummonId))
            return value => value.Rewards.AddRange(WuShenStarUpHelper.Summon(value.Role, config,
                cardSummonId, value.Request.Count));
        // 只有awardPreview、没有useType的展示箱/自选箱：盘古/幽冥神装、职业天赋丹(300222)、
        // 哪吒魔装(370699)、天魔卍蚀刻自选箱(10768)，原生按普通道具发3/x，
        // 旧入口落入useType=-1保留分支，表现为“双击无反应”。按完整预览候选单次发一件。
        // 10760~10767是单件蚀刻材料无预览，双击应留给天魔祭坛界面，不在此消耗。
        // 360115的awardPreview是异界30层BOSS掉落展示，不是使用奖励；说明文明确写明
        // “自动获得255张异界通行证”，按固定道具发放，不能把预览当随机箱抽一件。
        // 万兽秘卷(710000/710001/710002)的useArg=[14,档]指向万兽荒原·10/40/100倍秘境
        // (31001/31002/31003)。切图由客户端发起1/68，入口已在MapEntryHelper放行；
        // 服务端这里只负责正常扣除秘卷，不能落到useType=-1的保留分支报“不能直接消耗”。
        // 实际爆率倍率按角色所在场景实例决定，见CombatHandler的倍率秘境分支。
        // 终极武器宝箱(10727)/终极铠甲宝箱(10728)：useType=0 靠 useArg.dropId(1038/1042)
        // 走掉落表，而解密配置里没有这两张权重表，awardPreview 只写了一件占位（1000701/1000702，
        // 正好是 70 阶那件），通用随机解析拿不到候选，实机表现为宝箱点不开。
        // 说明文写“随机获得一件35~70阶的武器/铠甲”，编号规则为 1000000+阶*10+部位
        // (1=武器、2=铠甲)，与预览完全吻合，故按 35~70 阶等概率抽一件。
        if (itemId is 10727 or 10728)
            return value =>
            {
                int slot = itemId == 10727 ? 1 : 2;
                for (int index = 0; index < value.Request.Count; index++)
                {
                    List<int> pool = [];
                    for (int rank = 35; rank <= 70; rank++)
                    {
                        int candidate = 1000000 + rank * 10 + slot;
                        if (config.TryEntry("ItemConfig", candidate, out _))
                            pool.Add(candidate);
                    }
                    if (pool.Count == 0)
                        throw new GameplayException("该宝箱没有可核对的装备候选，物品已保留。");
                    value.Rewards.Add(new RewardInfo(1, pool[Random.Shared.Next(pool.Count)], 1));
                }
            };
        if (itemId is 710000 or 710001 or 710002)
        {
            if (context.Request.Selection != 0)
                throw new GameplayException("万兽秘卷不支持自选，物品已保留。");
            return _ => { };
        }
        // 万兽魂匣：710018(useType=1,dropId=14100000) 与 710038(useType=9) 的唯一产物就是
        // awardPreview 里的魂兽之息(600 / 1000)。全服配置没有任何 14100000 权重表，
        // 通用随机礼包兜底会报“随机礼包没有可核对的候选列表”，实机表现为魂匣用不了。
        if (context.Request.Selection == 0 && itemId is 710018 or 710038)
            return UseBeastSoulBox;
        if (itemId == 360115 && context.Request.Selection == 0)        {
            if (!entry.TryGetProperty("awardPreview", out _) || entry.TryGetProperty("useArg", out _) ||
                !config.TryEntry("ItemConfig", 360105, out _))
                throw new InvalidDataException("直通异界30层与异界通行证配置不一致。");
            return value => value.Rewards.Add(new RewardInfo(1, 360105, checked(255L * value.Request.Count)));
        }
        // 2010000一阶盘古装备、2010699仙·盘古神装、2010740幽冥·盘古神装、2010741二阶盘古神装、
        // 2010751盘古神戒与原2010700同为只有awardPreview的无useType展示箱，原生双击不会发包，
        // 统一按预览抽一件。
        if (context.Request.Selection == 0 && IsPreviewGiftBox(itemId))
            return UsePreviewGift;
        // 斗战神装首饰箱 2090119/2090120 同样只有 awardPreview、没有 useType，原生双击发 3/14，
        // 落到“装备/材料或独立玩法入口”的拒绝分支，实机就是打不开；按预览候选抽一件。
        // 10级·高级宝石 274600 也一样：预览四色 10 级宝石，原服开一颗，不能当成镶嵌材料直接拒。
        // 神龙秘宝族 100022(1重)/100036(2重)/100037(3重) 与 100038~100040(1~3重不朽装备)
        // 全是只有 awardPreview、没有 useType 的“抽一件”箱，原生双击不发包，实机就是打不开。
        // 以上均已并入 IsPreviewGiftBox 名单，掉落侧共用同一份。未使用。
        // 千亿礼盒 12059：useType=0，只有 awardPreview 八项（58.8w/88.8w/188.8w灵符、
        // 300/680/980元充值卡、癞子戏法、癞子戏法碎片）和 jumpUse(type=10/jump=1066)，
        // 原服的随机权重表不在客户端解密配置里，落到 jumpUse 分支只报“专属玩法入口尚未接通”，
        // 实机表现就是背包里点“使用”打不开。按说明文口径（灵符为主、充值卡次之、癞子戏法稀有）
        // 在服务端开一件，开出的充值卡仍是可使用的 270360/270362/270376。
        if (context.Request.Selection == 0 && itemId == 12059)
            return UseQianyiGiftBox;
        // 行会拍卖品 2090121 是拍卖成交后打包发放的成品包，预览 6 项全是附赠物，
        // 不能用“抽一件”的口径，按整包逐份发放。
        if (context.Request.Selection == 0 && itemId == 2090121)
            return UseAuctionBundle;
        // 终极武器/铠甲宝箱：客户端本地抽奖，jumpUse.type=10 会在下面被拦截；
        // 在服务端按35~70阶装备等概率抽取，替代原先登录回收成灵符的处理。
        if (IsUltimateBox(itemId) && context.Request.Selection == 0)
            return UseUltimateBox;
        // 91001的UI明确每颗1000天衍之气；dropId仅为隐藏掉落引用，不走随机礼包预览推测。
        if (itemId == config.Table("AscensionLevelBaseConfig").GetProperty("addItemId").GetInt32() &&
            context.Request.Selection == 0)
            return value => value.Rewards.Add(new RewardInfo(0, 74, checked(1000L * value.Request.Count)));
        // 十倍充值随档附带的「N元充值」额度券（270351~270358）：配置只有文案，没有 useType/useArg，
        // 旧入口直接落“装备、材料或独立玩法入口”拒绝，实机就是300元充值点不开。
        if (RechargeHelper.IsRechargeQuota(config, entry))
        {
            if (context.Request.Selection != 0)
                throw new GameplayException("充值额度券不包含自选项，物品已保留。");
            return value => RechargeHelper.UseRechargeQuota(value.Role, config, value.Entry,
                value.Request.Count);
        }
        if (RechargeHelper.IsRechargeCard(entry))
        {
            if (context.Request.Selection != 0)
                throw new GameplayException("充值卡不包含自选项，物品已保留。");
            return value => value.Rewards.AddRange(RechargeHelper.UseRechargeCard(value.Role, config,
                value.Entry, value.Request.Count));
        }
        if (type is 26 or 86)
            throw new GameplayException("请在技能界面学习或神话该技能，技能书已保留。");
        if (itemId == 750047 && type == 94 && context.Request.Selection == 0)
        {
            ValidateCountryWarPassExperienceSource(context);
            return UseCountryWarPassExperience;
        }
        // 法宝与直升卡有独立事实和属性来源，不能退回普通奖励或永久属性消费。
        if (context.Request.Selection == 0 && type == 75 && itemId is 21136 or 21301)
            return value => MainlandSupportHelper.UseDoomArtifact(value.Role, config,
                value.Entry, value.Request.Count);
        if (context.Request.Selection == 0 && type == 77 && itemId is 21154 or 21305)
            return value => MainlandSupportHelper.UseDoomLevelCard(value.Role, config,
                value.Entry, value.Request.Count);
        if (type == 3 && context.Request.Selection == 0 &&
            MainlandSupportHelper.IsDoomExperienceItem(config, entry))
            return value => MainlandSupportHelper.UseDoomExperience(value.Role, config,
                value.Entry, value.Request.Count);
        if (context.Request.Selection == 0 && LevelGrowthHelper.IsTargetItem(entry))
            return value => LevelGrowthHelper.UseTargetItem(value.Role, config,
                value.Entry, value.Request.Count);
        // 「真灵宝瓶」11142：useType=91（fiveRegionAddAura）、useArg=100、useCount=[1,8]，
        // 每件恢复 100 点五域灵力，上限 FiveRegionBaseConfig.maxSpiritPower（700），超出部分丢弃。
        // 旧实现没有 91 分支，双击只报“道具使用分支已预留…”，表现为使用无效。
        if (context.Request.Selection == 0 && type == 91)
        {
            if (!entry.TryGetProperty("useArg", out JsonElement auraArg) || !auraArg.TryGetInt32(out int aura) ||
                aura <= 0)
                throw new GameplayException("真灵宝瓶缺少恢复灵力配置，物品已保留。");
            return value => FiveRegionHelper.AddSpiritual(value.Role, config,
                checked(aura * value.Request.Count));
        }
        // 飞升法身的「全套」道具（221x0：不灭战魂/雷霆战魂/剧毒战魂/六道圣龙/狂雷帝尊）
        // 只有 useType=92、没有 jumpUse，双击原生发 3/14，旧入口落到“不灭战魂（类型 92）”
        // 保留分支，实机表现就是“背包里的全套法身双击没法用”。按原表语义一次性把该法身
        // 六个部位各升一级（每部位 10 级），等价于整套激活/升星；部件件(2201x)带 jumpUse
        // 只跳法身界面，不在此被吃掉。
        // 22110/22120/22130/22150 都是同一形状的整套道具，末位不统一（22150 是至尊级狂雷帝尊，
        // useArg.id=5），旧条件 itemId%100==10 会把 22150 漏在“类型 92”保留分支里双击无反应。
        if (context.Request.Selection == 0 && type == 92 && itemId is >= 22110 and <= 22150 &&
            itemId % 10 == 0 &&
            entry.TryGetProperty("useArg", out JsonElement faShenArg) &&
            faShenArg.TryGetProperty("id", out _))
            return value => CelestialDharmakayaHelper.UseFullSetItem(value.Role, config,
                value.Entry, value.Request.Count);
        // 坐骑契约礼包含外观属性展示镜像，真实效果只有发放10801，不能落入普通属性道具。
        if (itemId == 10800 && context.Request.Selection == 0)
            return UseDragonMountGift;
        // 专属外观和永久成长在jumpUse之前分流；只开放精确映射，不能泛放行同类型物品。
        if (context.Request.Selection == 0 && DressHelper.IsItem(config, itemId))
            return value => DressHelper.UseConsumedItem(value.Role, config, value.Entry, value.Request.Count);
        // 深海之馈四档飞剑凭证（610403~610406）只有 jumpUse.jump=66，没有 useType，
        // 原生双击一路落到“专属玩法入口尚未接通”。凭证本身就是该档的消耗，直接按档位激活：
        // Activate 内部校验累充门槛、只扣本档凭证并发放 AddUpConfig[2][档].reward。
        if (context.Request.Selection == 0 && DeepSeaGiftHelper.IndexByVoucher(itemId) > 0)
        {
            int deepSeaTier = DeepSeaGiftHelper.IndexByVoucher(itemId);
            return value => DeepSeaGiftHelper.Activate(value.Role, config, deepSeaTier, consumeVoucher: false);
        }
        // 众神殿觉醒（571002第一战位/571018第二战位）没有useType，只有jumpUse，
        // 本服没有众神殿面板数据源，由服务端直接点亮战位并提供“继承角色100%”的常驻属性。
        if (context.Request.Selection == 0 && GodHallHelper.SeatOf(itemId) > 0)
            return value => GodHallHelper.Activate(value.Role, itemId);
        // 热血神玉（275004/275000/275001/275002/275003）useType=0，合成三张表都没有这条配方，
        // 双击原本落到“专属玩法入口尚未接通”。按 ItemConfig 描述的唯一升级链在服务端锻造。
        if (context.Request.Selection == 0 && BloodSwordHelper.IsJade(itemId))
            return value => BloodSwordHelper.Forge(value.Role, config, value.Entry, value.Request.Count);
        // 五阶神剑本身（273501/273500/273502/273503/273504）没有useType，双击原本走装备分支
        // 直接被穿上。改为“点哪阶就用对应热血神玉进一阶”，和服务端锻造链保持同一套规则。
        if (context.Request.Selection == 0 && BloodSwordHelper.IsSword(itemId))
            return value => BloodSwordHelper.ForgeBySword(value.Role, config, itemId, value.Request.Count);
        // 终极神剑（273505）说明是“在[装扮]-[幻武]界面激活”，由服务端直接激活装扮16并消耗这把剑。
        if (context.Request.Selection == 0 && itemId == BloodSwordHelper.FinalSwordId)
            return value => BloodSwordHelper.ActivateFinal(value.Role, config, value.Request.Count);
        // 坐骑道具（jumpUse.type=8、jump=562 打开坐骑面板）在useType=0下原本一路落到“专属玩法入口尚未接通”。
        // 客户端 MountConfig 缺 22~26 这类编号时连界面都跳不过去，因此由服务端按唯一映射激活 pos=15 坐骑装扮。
        if (context.Request.Selection == 0 && DressHelper.IsMountItem(config, itemId))
            return value => DressHelper.UseConsumedMountItem(value.Role, config, value.Entry, value.Request.Count);
        // 同为坐骑面板入口但MountConfig与衣柜都无法唯一对应（如30122/30123/30124），
        // 说明这批坐骑资源当前配置未收录，给出准确原因而不是笼统的“入口尚未接通”。
        if (context.Request.Selection == 0 && entry.TryGetProperty("jumpUse", out JsonElement mountJump) &&
            mountJump.ValueKind == JsonValueKind.Object && AppearanceConfigHelper.Int(mountJump, "type") == 8 &&
            AppearanceConfigHelper.Int(mountJump, "jump") == 562)
            throw new GameplayException(
                $"坐骑 {AppearanceConfigHelper.String(entry, "name")} 在当前配置中没有对应坐骑资源，物品已保留。");
        if (context.Request.Selection == 0 && TitleHelper.IsItem(config, itemId))
            return value => TitleHelper.UseConsumedItem(value.Role, config, value.Entry, value.Request.Count);
        if (context.Request.Selection == 0 && PermanentItemHelper.IsSupported(entry))
            return value => PermanentItemHelper.Use(value.Role, config, value.Entry, value.Request.Count);
        // jumpUse 表示客户端有专属界面入口；但 useType7 的自选礼包(如750014自选战将升级材料)
        // 带的是打开自选窗口的跳转，必须落到下面“请在自选礼包界面选择”的提示，不能报“入口未接通”。
        if (entry.TryGetProperty("jumpUse", out _) && !optionalJump && type != 7)
            throw new GameplayException($"道具 {itemId} 的专属玩法入口尚未接通，物品已保留。");
        if (optionalGift)
            throw new GameplayException("请在自选礼包界面选择奖励后领取，物品已保留。");
        if (!handlers.TryGetValue(type, out ItemUseRegistration? registration))
            throw new GameplayException("该道具走装备、材料或独立玩法入口，不能直接消耗。");
        if (registration.Execute is null)
            throw new GameplayException($"道具使用分支已预留：{registration.Name}（类型 {type}），物品已保留。");
        // 93 是万界争锋武将整卡（useArg 已完整给出 plan/generalId/重复转碎片），
        // 语义不依赖 ItemDescConfig 的描述类别；751021 的 descIndex=6020(type110) 曾被这里拦成红字。
        if (type is 6 or 27 or 28 or 63 or 65 or 67 or 89 or 93)
            return registration.Execute;
        // 描述类别还会改变客户端入口，不能仅凭useArg恰好是奖励数组就开放特殊系统。
        // 110 是万界争锋武将卡/碎片类别（descIndex 6020/6083），只出现在 bagType=19 的道具上。
        // 112 是大型阴阳灵匣(21303)的起源古器经验说明页，配置里仅此一条，使用效果仍是通用固定奖励。
        CheckDescription(entry, [1, 8, 29, 110, 112]);
        return registration.Execute;
    }

    /// <summary>检查统一实体条件和未恢复的复杂约束，整批经验使用只校验批次开始状态。</summary>
    /// <param name="role">扣除任何物品之前的候选角色。</param><param name="entry">原始物品配置。</param>
    private void CheckConditions(RoleInfo role, JsonElement entry)
    {
        BagHelper.CheckPropertyLimits(role, entry, config);
        // 圣魂附体直升道具（如213502雷震子useType6/useArg[[195,1,2]]）带cond前置等级，
        // 属于已接通的成长直升分支，由UseJumpItem内部按cond校验；不能在这里一刀切拒绝。
        bool growthJump = LevelGrowthHelper.IsJumpItem(entry) || LevelGrowthHelper.IsTargetItem(entry);
        foreach (string field in new[] { "useCond", "cost", "levelTypeLimit", "levelTypeUp" })
            if (entry.TryGetProperty(field, out _) && !PermanentItemHelper.IsSupported(entry) &&
                !growthJump)
                throw new GameplayException($"该道具的 {field} 规则尚未接通，物品已保留。");
        // 大型阴阳灵匣(21303)的cond要求起源古器档位(id2/upLv1)，属于已恢复的MapEnterCondType 51。
        // 条件组全是已知类型时按真实事实判定，只有出现未知类型才保留“尚未接通”的明确拒绝。
        if (entry.TryGetProperty("cond", out JsonElement useConditions) &&
            !PermanentItemHelper.IsSupported(entry) && !growthJump)
        {
            if (!GameplayConditionHelper.TypesKnown(useConditions))
                throw new GameplayException("该道具的 cond 规则尚未接通，物品已保留。");
            GameplayConditionHelper.Require(role, config, useConditions);
        }
        if (entry.TryGetProperty("sysId", out JsonElement system) && system.GetInt32() > 0 &&
            !role.Game.OpenSystems.Contains(system.GetInt32()))
            throw new GameplayException("该道具所属系统尚未开放，物品已保留。");
    }

    /// <summary>核实描述类别允许通用使用，保留坐骑、乾坤袋等同类型专属界面分支。</summary>
    /// <param name="entry">原始物品配置。</param><param name="allowed">本入口已核对的描述类别。</param>
    private void CheckDescription(JsonElement entry, int[] allowed)
    {
        int index = entry.GetProperty("descIndex").GetInt32();
        JsonElement description = default;
        bool hasDesc = config.TryEntry("ItemDescConfig", index, out description) &&
            description.ValueKind == JsonValueKind.Object;
        int descType = -1;
        if (hasDesc && description.TryGetProperty("type", out JsonElement typeNode) &&
            typeNode.ValueKind == JsonValueKind.Number)
            descType = typeNode.GetInt32();
        if (descType < 0 || !allowed.Contains(descType))
        {
            // 这条红字以前只说“需要独立玩法”，排查时看不出是哪个道具，补上定位信息。
            int itemId = entry.TryGetProperty("id", out JsonElement idNode) ? idNode.GetInt32() : 0;
            UIMessage.SendLogger($"道具描述类别未接通：itemId={itemId} descIndex={index} " +
                $"描述类别={descType} 当前入口允许={string.Join("/", allowed)}");
            throw new GameplayException("该道具的描述类别需要独立玩法处理，物品已保留。");
        }
    }

    /// <summary>校验准确实例、指定容器或默认主包与乾坤袋总量，不允许用装备或仓库垫付。</summary>
    /// <param name="role">尚未变更的候选角色。</param><param name="request">可信解码后的请求。</param>
    private static void ValidateSources(RoleInfo role, ItemUseRequest request)
    {
        ItemInfo[] sources = SourceItems(role, request);
        if (request.Uid is not null && sources.Length != 1 ||
            sources.Sum(item => (long)item.Count) < request.Count)
            throw new GameplayException("物品不存在、归属不符或数量不足，物品已保留。");
    }

    /// <summary>为校验、消费和赛季来源检查提供一致的源实例集合，零容器表示默认主包和乾坤袋。</summary>
    /// <param name="role">候选角色。</param><param name="request">已经验证结构的使用请求。</param>
    /// <returns>按容器和格位排序的准确源实例。</returns>
    private static ItemInfo[] SourceItems(RoleInfo role, ItemUseRequest request) =>
        role.Game.Items.Where(item => item.ItemId == request.ItemId && item.EquipSlot < 0 &&
            (request.BagType == 0 ? item.BagType is 1 or 8 or 19 : item.BagType == request.BagType) &&
            (request.Uid is null || item.Uid == request.Uid.Value))
            .OrderBy(item => item.BagType).ThenBy(item => item.Index).ToArray();

    /// <summary>将大额奖励拆成协议可表示的Int32行，完整保留数量并限制单包展示工作量。</summary>
    /// <param name="rewards">实际发放且已合并的资源奖励。</param>
    /// <returns>可供S3/14直接编码的奖励行，不改变真实余额。</returns>
    private static RewardInfo[] FeedbackRewards(IEnumerable<RewardInfo> rewards)
    {
        List<RewardInfo> result = [];
        foreach (RewardInfo reward in rewards)
        {
            if (reward.Count <= 0 || reward.Count > BagHelper.MaximumExactInteger)
                throw new GameplayException("奖励数量超出可同步范围，物品已保留。");
            long remaining = reward.Count;
            while (remaining > 0)
            {
                if (result.Count >= 2000)
                    throw new GameplayException("本批奖励过多，请减少使用数量，物品已保留。");
                int amount = (int)Math.Min(int.MaxValue, remaining);
                result.Add(new RewardInfo(reward.Type, reward.Id, amount));
                remaining -= amount;
            }
        }
        return result.ToArray();
    }

    /// <summary>只消费已经校验的源实例；明确容器的按编号请求不得跨容器补扣。</summary>
    /// <param name="role">独立候选角色。</param><param name="request">通过源物品验证的请求。</param>
    private static void Consume(RoleInfo role, ItemUseRequest request)
    {
        // 无限石仍要求真实持有实例；useCount是次数限制，不能据此判断是否消耗物品。
        if (request.ItemId is 300023 or 300024)
            return;
        int remaining = request.Count;
        foreach (ItemInfo item in SourceItems(role, request))
        {
            int removed = Math.Min(remaining, item.Count);
            BagHelper.Remove(role, item.Uid, removed);
            remaining -= removed;
            if (remaining == 0) break;
        }
    }

    /// <summary>展开标准固定奖励数组；附带养成或永久属性语义的道具留给专属玩法处理。</summary>
    /// <param name="context">已经验证入口和源实例的候选上下文。</param>
    private void UseFixedGift(ItemUseContext context)
    {
        // 例如21219承诺坐骑直升，不能只发useArg里的材料就认定完整使用成功。
        if (sourceArray.Any(field => context.Entry.TryGetProperty(field, out _)))
            throw new GameplayException("该道具包含专属成长或属性效果，使用分支已预留，物品已保留。");
        context.Rewards.AddRange(ItemGiftHelper.ResolveFixed(config, context.Entry, context.Request.Count));
    }

    /// <summary>打开九五至尊契约，保留10800到10801到衣柜433的真实两次使用链。</summary>
    /// <param name="context">已扣除源礼包的候选；后续失败由外层整体丢弃。</param>
    private void UseDragonMountGift(ItemUseContext context)
    {
        JsonElement entry = context.Entry;
        if (context.Request.Count != 1 || entry.GetProperty("id").GetInt32() != 10800 ||
            AppearanceConfigHelper.Int(entry, "useType") != 3 ||
            AppearanceConfigHelper.Int(entry, "descIndex") != 267 ||
            AppearanceConfigHelper.Int(config.Entry("ItemDescConfig", 267), "type") != 98)
            throw new GameplayException("九五至尊契约使用参数无效，物品已保留。");
        RewardInfo[] rewards = ItemGiftHelper.ResolveFixed(config, entry, 1);
        JsonElement activation = BagHelper.ItemConfig(config, 10801);
        if (rewards.Length != 1 || rewards[0] != new RewardInfo(1, 10801, 1) ||
            AppearanceConfigHelper.Int(activation, "useType") != 37 ||
            !activation.TryGetProperty("useArg", out JsonElement argument) ||
            AppearanceConfigHelper.Int(argument, "id") != 433 ||
            !DressHelper.IsItem(config, 10801))
            throw new InvalidDataException("九五至尊契约与装扮激活配置不一致。");
        // 礼包及激活道具的attrs/addAttr不写永久来源；433激活后统一按衣柜当前UI属性重建。
        context.Rewards.AddRange(rewards);
    }

    /// <summary>按原始选项索引获得自选奖励，不将预览清单全部发放。</summary>
    /// <param name="context">具有正数选择项的候选上下文。</param>
    private void UseOptionalGift(ItemUseContext context) =>
        context.Rewards.AddRange(ItemGiftHelper.ResolveOptional(context.Role, config,
            context.Request.ItemId, context.Request.Count, context.Request.Selection));

    /// <summary>双击按“从awardPreview抽一件”处理的箱类道具；掉落侧共用同一份名单。</summary>
    /// <remarks>
    /// 盘古神装系列(2010000/2010699/2010700/2010740/2010741/2010751)、幽冥魔装(2070201~2070203)、
    /// 哪吒魔装(370699)、天魔卍蚀刻(10768)、斗战神装首饰(2090119/2090120)、10级·高级宝石(274600)、
    /// 职业·天赋丹(300222)、神龙秘宝与不朽装备箱(100022/100036~100040)。
    /// </remarks>
    /// <param name="itemId">物品编号。</param>
    /// <returns>属于预览抽一件箱时为真。</returns>
    public static bool IsPreviewGiftBox(int itemId) =>
        itemId is 2010700 or 2070201 or 2070202 or 2070203 or
            2010699 or 2010740 or 2010741 or 2010000 or 2010751 or 300222 or 370699 or 10768 or
            2090119 or 2090120 or 274600 or
            100022 or 100036 or 100037 or 100038 or 100039 or 100040;

    /// <summary>
    /// 血煞·盘古·神装与幽冥魔装首饰展示箱没有useType，客户端直接发3/x使用请求；
    /// 按真实awardPreview候选等概率抽取一件，不把展示预览全部发完。
    /// </summary>
    /// <param name="context">已经通过入口校验的展示箱。</param>
    private void UsePreviewGift(ItemUseContext context)
    {
        if (!ItemGiftHelper.TryResolvePreview(config, context.Entry, out ItemRandomRule? rule,
                out string reason))
            throw new GameplayException($"该展示箱已预留：{reason}物品已保留。");
        context.Rewards.AddRange(ItemGiftHelper.Roll(rule!, context.Request.Count));
    }

    /// <summary>
    /// 行会拍卖品按 awardPreview 整包发放：它不是随机箱，预览列的就是成交后一并到手的附赠物，
    /// 每消耗一份就整体发一轮（含 2090109/2090110/13427/2090120/274600/32001×500）。
    /// </summary>
    /// <param name="context">已经通过入口校验的拍卖品。</param>
    private void UseAuctionBundle(ItemUseContext context)
    {
        if (!context.Entry.TryGetProperty("awardPreview", out JsonElement preview) ||
            preview.ValueKind != JsonValueKind.Array || preview.GetArrayLength() == 0)
            throw new GameplayException("行会拍卖品缺少可核对的奖励清单，物品已保留。");
        RewardInfo[] bundle = RewardHelper.Read(preview);
        if (bundle.Length == 0)
            throw new GameplayException("行会拍卖品缺少可核对的奖励清单，物品已保留。");
        for (int index = 0; index < context.Request.Count; index++)
            foreach (RewardInfo item in bundle)
                context.Rewards.Add(item);
    }

    /// <summary>缓存静态文案解析结果；每个礼包仍独立抽取，不把上一次随机结果缓存。</summary>
    /// <param name="context">已经通过入口验证的随机礼包。</param>
    private void UseRandomGift(ItemUseContext context)
    {
        // 21221 肉身成圣直升2阶：ItemConfig 配成 useType1 且没有 useArg，随机礼包解析必然失败，
        // 实机就是「背包里这件道具用不了」。说明文口径是套装提升到2阶 + 1200 圣之本源 + 2000 仙玉，
        // 按道具号单独分流，走成长类型167（肉身成圣套装）的正式等级事实。
        if (context.Request.ItemId == BodySaintJumpItem)
        {
            UseBodySaintJump(context);
            return;
        }
        // 10759 神宵至尊宝鉴随机箱：useType1 且配置里只有 awardPreview（玉皇大帝…神宵天尊十张）
        // 与 recycleRewards，没有任何抽取权重表，原生随机分支必然报「分支已预留」，实机就是开不了箱。
        // 按预览十项等概率抽一件，与本服其它预览箱（271906 流光宝箱）同口径。
        if (context.Request.ItemId == ShenxiaoBoxItem)
        {
            if (!ItemGiftHelper.TryResolvePreview(config, context.Entry, out ItemRandomRule? boxRule,
                    out string boxReason))
                throw new GameplayException($"神宵至尊宝鉴随机箱奖励清单不完整：{boxReason}物品已保留。");
            context.Rewards.AddRange(ItemGiftHelper.Roll(boxRule!, context.Request.Count));
            return;
        }
        // 缓存只捕获不可变配置，不能把包含整份角色快照的context长期挂在Lazy上。
        JsonElement entry = context.Entry;
        ItemRandomResolution resolution = randomRules.GetOrAdd(
            (context.Request.ItemId, context.Role.Job, context.Role.Sex),
            _ => new Lazy<ItemRandomResolution>(() =>
            {
                bool accepted = ItemGiftHelper.TryResolveRandom(config, context.Role, entry,
                    out ItemRandomRule? rule, out string reason);
                return new ItemRandomResolution(accepted ? rule : null, reason);
            })).Value;
        if (resolution.Rule is null)
        {
            // 通用随机解析失败后，再处理神宝箱与元宝箱的明确规则。
            if (TryUseShenbaoBox(context) || TryUseYuanbaoBox(context) || TryUseSmiteTempleBox(context) ||
                TryUseDragonChest(context) || TryUseSwordWallBox(context) || TryUseBladeArmorBox(context) ||
                TryUseGemRandom(context) || TryUseImmortalBox(context)) return;
            throw new GameplayException($"该礼包的随机分支已预留：{resolution.Reason}物品已保留。");
        }
        context.Rewards.AddRange(ItemGiftHelper.Roll(resolution.Rule, context.Request.Count));
    }

    /// <summary>
    /// 千亿礼盒(12059)的开箱权重，万分比合计 10000：
    /// 灵符 65%（58.8w 36%、88.8w 20%、188.8w 9%）、充值卡 31%（300元 18%、680元 9%、980元 4%）、
    /// 癞子戏法 2.5%、癞子戏法碎片 1.5%。说明文写“最高可爆 188.8万灵符 / 980元充值卡”，
    /// 且癞子戏法是“有概率直接获得”，因此两档最高值放在最稀有档。
    /// </summary>
    private static readonly (int Item, int WeightBps)[] QianyiGiftBoxPool =
    [
        (12074, 3600), (12076, 2000), (12075, 900),
        (270360, 1800), (270362, 900), (270376, 400),
        (12054, 250), (12056, 150)
    ];

    /// <summary>按固定权重逐个开箱；每个礼盒独立掷一次，多开按份数发放。</summary>
    /// <param name="context">已通过入口校验的千亿礼盒上下文。</param>
    private void UseQianyiGiftBox(ItemUseContext context)
    {
        for (int index = 0; index < context.Request.Count; index++)
        {
            int roll = Random.Shared.Next(10000);
            int item = QianyiGiftBoxPool[^1].Item;
            foreach ((int candidate, int weight) in QianyiGiftBoxPool)
            {
                if (roll < weight)
                {
                    item = candidate;
                    break;
                }
                roll -= weight;
            }
            context.Rewards.Add(new RewardInfo(1, item, 1));
        }
        UIMessage.SendLogger($"千亿礼盒开启：角色{context.Role.ActorId} 开{context.Request.Count}个，" +
            $"产物[{string.Join(',', context.Rewards.Select(value => value.Id))}]");
    }

    /// <summary>按说明概率抽取神宝，每个品质内的四个部位等概率。</summary>
    /// <param name="context">已通过入口校验的神宝随机箱上下文。</param>
    /// <returns>识别为神宝箱并已抽取时为true。</returns>
    private static bool TryUseShenbaoBox(ItemUseContext context)
    {
        int[][] tiers;
        // 中级箱为凡/灵/玄/仙四档，高级箱为灵/玄/仙/帝四档。
        if (context.Request.ItemId == 10782)
            tiers =
            [
                [361101, 361102, 361103, 361104],
                [361201, 361202, 361203, 361204],
                [361301, 361302, 361303, 361304],
                [361401, 361402, 361403, 361404]
            ];
        else if (context.Request.ItemId == 10783)
            tiers =
            [
                [361201, 361202, 361203, 361204],
                [361301, 361302, 361303, 361304],
                [361401, 361402, 361403, 361404],
                [361501, 361502, 361503, 361504]
            ];
        else
            return false;
        // 每个箱子独立抽取：40%第一档、30%第二档、20%第三档、10%第四档。
        for (int index = 0; index < context.Request.Count; index++)
        {
            int roll = Random.Shared.Next(100);
            int tier = roll < 40 ? 0 : roll < 70 ? 1 : roll < 90 ? 2 : 3;
            int[] candidates = tiers[tier];
            context.Rewards.Add(new RewardInfo(1, candidates[Random.Shared.Next(candidates.Length)], 1));
        }
        return true;
    }

    /// <summary>按名称解析元宝箱并直接发放元宝。</summary>
    /// <param name="context">已通过入口校验的元宝箱上下文。</param>
    /// <returns>识别为元宝箱并已发放时为true。</returns>
    private static bool TryUseYuanbaoBox(ItemUseContext context)
    {
        if (context.Request.ItemId is not (12010 or (>= 320231 and <= 320244)))
            return false;
        string name = context.Entry.TryGetProperty("name", out JsonElement value) ? value.GetString() ?? "" : "";
        Match match = Regex.Match(name, @"(\d+)(万|亿)?元宝箱");
        if (!match.Success || !long.TryParse(match.Groups[1].Value, NumberStyles.None,
                CultureInfo.InvariantCulture, out long amount))
            return false;
        // “万/亿”单位换算成元宝个数，再乘本次使用的箱数。
        if (match.Groups[2].Value == "万")
            amount = checked(amount * 10000);
        else if (match.Groups[2].Value == "亿")
            amount = checked(amount * 100000000);
        context.Rewards.Add(new RewardInfo(0, 1, checked(amount * context.Request.Count)));
        return true;
    }

    /// <summary>按说明档位概率发放随机兵器谱宝箱，档位内等概率取一件。</summary>
    /// <param name="context">已通过入口校验的宝箱上下文。</param>
    /// <returns>识别为兵器谱随机箱并已抽取时为true。</returns>
    private bool TryUseSwordWallBox(ItemUseContext context)
    {
        // 100016/100023 是随机兵器谱宝箱，214505 是高级兵器谱随机箱。三者都是useType=1，
        // useArg.dropId(381905/381907/385500) 在网络包里只有客户端飘字动画引用，
        // 解密配置里没有对应权重表，通用随机解析必然失败，表现为“宝箱无法打开”。
        // 说明文已给出档位概率，奖池由 awardPreview 完整列出，故按说明抽取，不编造额外产物。
        // 100006/100007/100008/100009 是随机灵兵/神兵/圣兵/帝兵兵器宝箱（dropId 381901~381904
        // 同样没有权重表），说明文写的是“各兵器概率相等，均为12.5%”，正好对应 awardPreview 八件等概率。
        if (context.Request.ItemId is not (100006 or 100007 or 100008 or 100009 or 100016 or 100023 or 214505))
            return false;
        if (!context.Entry.TryGetProperty("awardPreview", out JsonElement preview) ||
            preview.ValueKind != JsonValueKind.Array || preview.GetArrayLength() == 0)
            return false;
        List<int>[] tiers = [[], [], [], []]; // 灵兵2141 / 神兵2142 / 圣兵2143 / 帝兵2144
        List<int> all = [];
        foreach (JsonElement row in preview.EnumerateArray())
        {
            if (!row.TryGetProperty("id", out JsonElement id) || !id.TryInt32(out int itemId) ||
                !config.TryEntry("ItemConfig", itemId, out _))
                return false;
            all.Add(itemId);
            int group = itemId / 100;
            if (group is >= 2141 and <= 2144)
                tiers[group - 2141].Add(itemId);
        }
        if (all.Count == 0)
            return false;
        string text = context.Entry.TryGetProperty("desc", out JsonElement description) &&
            description.ValueKind == JsonValueKind.String ? description.GetString() ?? "" : "";
        int[] weights = new int[4];
        bool ranked = false;
        foreach (Match match in Regex.Matches(text, @"(\d+)%概率获得(灵兵|神兵|圣兵|帝兵)"))
        {
            if (!int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture,
                    out int weight) || weight is < 0 or > 100)
                return false;
            int tier = match.Groups[2].Value switch { "灵兵" => 0, "神兵" => 1, "圣兵" => 2, _ => 3 };
            weights[tier] = weight;
            ranked = true;
        }
        for (int index = 0; index < context.Request.Count; index++)
        {
            int[] pool = all.ToArray();
            if (ranked)
            {
                List<int> usable = [];
                int total = 0;
                for (int tier = 0; tier < 4; tier++)
                {
                    if (weights[tier] <= 0 || tiers[tier].Count == 0)
                        continue;
                    usable.Add(tier);
                    total += weights[tier];
                }
                if (usable.Count > 0 && total > 0)
                {
                    int roll = Random.Shared.Next(total);
                    int picked = usable[^1];
                    foreach (int tier in usable)
                    {
                        if (roll < weights[tier]) { picked = tier; break; }
                        roll -= weights[tier];
                    }
                    pool = [.. tiers[picked]];
                }
            }
            context.Rewards.Add(new RewardInfo(1, pool[Random.Shared.Next(pool.Length)], 1));
        }
        return true;
    }

    /// <summary>按说明在相邻若干阶之间等概率抽一件剑甲：105-110 / 115-120 阶这类宝箱。</summary>
    /// <param name="context">已通过入口校验的宝箱上下文。</param>
    /// <returns>识别为阶数剑甲宝箱并已抽取时为true。</returns>
    private bool TryUseBladeArmorBox(ItemUseContext context)
    {
        // useType=1、useArg.way=6 的“N-M阶剑甲宝箱”（10740 105-110阶、40003 115-120阶）：
        // useArg.dropId(25002/25005) 在解密配置里没有权重表，awardPreview 只列了最高阶的
        // 仙王·斩与流风·甲两件，通用随机解析因此报“缺少可核对的完整候选或概率”，
        // 实机就是“随机礼包分支已预留，物品已保留”。
        // 说明文明确“随机到各阶数剑甲的概率相等”，故按阶数逐级取该阶的剑与甲等概率抽取。
        if (!context.Entry.TryGetProperty("useArg", out JsonElement argument) ||
            argument.ValueKind != JsonValueKind.Object ||
            !argument.TryGetProperty("way", out JsonElement way) || !way.TryInt32(out int choiceWay) ||
            choiceWay != 6)
            return false;
        if (!context.Entry.TryGetProperty("awardPreview", out JsonElement preview) ||
            preview.ValueKind != JsonValueKind.Array || preview.GetArrayLength() != 2)
            return false;
        int topRank = 0;
        foreach (JsonElement row in preview.EnumerateArray())
        {
            if (!row.TryGetProperty("id", out JsonElement id) || !id.TryInt32(out int previewId))
                return false;
            // 该系列编号是 1000000 + 阶数*10 + 部位(1=仙王·斩, 2=流风·甲)。
            int slot = previewId % 10;
            int rank = (previewId - slot) / 10 - 100000;
            if (slot is not (1 or 2) || rank is < 1 or > 999)
                return false;
            if (topRank == 0)
                topRank = rank;
            else if (topRank != rank)
                return false;
        }
        if (topRank <= 0)
            return false;
        // 说明文写的是六档区间（105-110、115-120），所以从最高阶往下取六阶。
        List<int> pool = [];
        for (int rank = Math.Max(1, topRank - 5); rank <= topRank; rank++)
            for (int slot = 1; slot <= 2; slot++)
            {
                int candidate = 1000000 + rank * 10 + slot;
                if (config.TryEntry("ItemConfig", candidate, out _))
                    pool.Add(candidate);
            }
        if (pool.Count == 0)
            return false;
        for (int index = 0; index < context.Request.Count; index++)
            context.Rewards.Add(new RewardInfo(1, pool[Random.Shared.Next(pool.Count)], 1));
        return true;
    }

    /// <summary>不朽装备宝箱按说明的概率档抽取对应重数的不朽装备，未中装备档时发不朽玄晶。</summary>
    /// <param name="context">已通过入口校验的宝箱上下文。</param>
    /// <returns>识别为不朽装备宝箱并已发放时为true。</returns>
    private bool TryUseImmortalBox(ItemUseContext context)
    {
        // 219000(useArg49)/219007(useArg59) 是同一个I型箱：30%得1重不朽装备、70%得不朽装备玄晶；
        // 219001 是II型箱：1%得3重、9%得2重、90%得1重。两类箱子的 awardPreview 只列"部分奖励"，
        // 所以概率条目数(2~3条)与预览候选数(10~12条)天然不等，通用随机解析必报
        // "概率条目数与预览候选数不同"，实机表现就是“不朽装备宝箱使用不了”。
        int itemId = context.Request.ItemId;
        if (itemId is not (219000 or 219007 or 219001))
            return false;
        for (int index = 0; index < context.Request.Count; index++)
        {
            int roll = FastRandom.GetRandomInt(0, 99);
            if (itemId == 219001)
            {
                int rank = roll < 1 ? 3 : roll < 10 ? 2 : 1;
                context.Rewards.Add(new RewardInfo(1, ImmortalPiece(rank), 1));
                continue;
            }
            if (roll < 30)
                context.Rewards.Add(new RewardInfo(1, ImmortalPiece(1), 1));
            else
                // 说明文只写"不朽装备玄晶"，预览同时列了剑甲升阶用的天道玄晶与饰品升阶用的不朽玄晶。
                context.Rewards.Add(new RewardInfo(1,
                    FastRandom.GetRandomInt(0, 1) == 0 ? 11136 : 11137, 1));
        }
        return true;
    }

    /// <summary>取指定重数的随机部位编号(1001400+重数*10+部位)，只返回配置里真实存在的部位。</summary>
    /// <param name="rank">不朽重数1~3。</param>
    /// <returns>该重数下的一个真实装备编号。</returns>
    private int ImmortalPiece(int rank)
    {
        List<int> pool = [];
        for (int slot = 1; slot <= 8; slot++)
        {
            int candidate = 1001400 + rank * 10 + slot;
            if (config.TryEntry("ItemConfig", candidate, out _))
                pool.Add(candidate);
        }
        if (pool.Count == 0)
            throw new InvalidDataException($"不朽装备配置缺少{rank}重部位。");
        return pool[FastRandom.GetRandomInt(0, pool.Count - 1)];
    }

    /// <summary>按说明发放天罚殿悬赏宝箱：固定灵符，再按品阶概率抽一件真言。</summary>
    /// <param name="context">已通过入口校验的宝箱上下文。</param>
    /// <returns>识别为天罚殿悬赏宝箱并已发放时为true。</returns>
    private bool TryUseSmiteTempleBox(ItemUseContext context)
    {
        // 32201~32245 是 SmiteTempleConfig 各层悬赏的唯一产物，useType=1 但拿不到
        // useArg.dropId(40100xx) 的权重表，通用随机解析必然失败，表现为“悬赏宝箱无法开启”。
        // 说明文案写明“必得灵符*N 和 神雷随机1品真言”，故按文案固定发灵符，
        // 再按 awardPreview 抽一件；带“50%概率获得3品真言”分层说明时按50/30/20先选品阶。
        if (context.Request.ItemId is < 32201 or > 32245)
            return false;
        if (!context.Entry.TryGetProperty("desc", out JsonElement description) ||
            description.ValueKind != JsonValueKind.String)
            return false;
        string text = description.GetString() ?? "";
        Match lingfu = Regex.Match(text, @"灵符\*(\d+)");
        if (!lingfu.Success || !int.TryParse(lingfu.Groups[1].Value, NumberStyles.None,
                CultureInfo.InvariantCulture, out int lingfuAmount) || lingfuAmount is < 1 or > 100000000)
            return false;
        if (!context.Entry.TryGetProperty("awardPreview", out JsonElement preview) ||
            preview.ValueKind != JsonValueKind.Array || preview.GetArrayLength() == 0)
            return false;
        List<RewardInfo> candidates = [];
        foreach (JsonElement row in preview.EnumerateArray())
        {
            if (!row.TryGetProperty("id", out JsonElement id) || !id.TryInt32(out int itemId) ||
                !row.TryGetProperty("count", out JsonElement count) || !count.TryInt32(out int amount) ||
                amount < 1 || !config.TryEntry("ItemConfig", itemId, out _))
                return false;
            candidates.Add(new RewardInfo(1, itemId, amount));
        }
        int pick;
        if (text.Contains("50%概率", StringComparison.Ordinal) && candidates.Count % 3 == 0)
        {
            // 预览按品阶分组排列，先按50/30/20选品阶，再在该品阶的同部位候选里等概率选一件。
            int third = candidates.Count / 3;
            int roll = FastRandom.GetRandomInt(0, 99);
            int tier = roll < 50 ? 0 : roll < 80 ? 1 : 2;
            pick = tier * third + FastRandom.GetRandomInt(0, third - 1);
        }
        else
            pick = FastRandom.GetRandomInt(0, candidates.Count - 1);
        context.Rewards.Add(new RewardInfo(0, 33, checked((long)lingfuAmount * context.Request.Count)));
        context.Rewards.Add(candidates[pick]);
        return true;
    }

    /// <summary>处理明确的角色经验数值，排除同为类型5的随机技能书。</summary>
    /// <param name="context">已在批次开始前校验等级限制的上下文。</param>
    private void UseExperience(ItemUseContext context)
    {
        JsonElement entry = context.Entry;
        if (!entry.TryGetProperty("useArg", out JsonElement value) || !value.TryInt64(out long amount) ||
            amount <= 0 || !entry.TryGetProperty("desc", out JsonElement description) ||
            !(description.GetString() ?? "").Contains("经验", StringComparison.Ordinal) ||
            !entry.TryGetProperty("name", out JsonElement name) ||
            !(name.GetString() ?? "").Contains("经验", StringComparison.Ordinal))
            throw new GameplayException("该类型5道具不是已确认的角色经验效果，物品已保留。");
        ExpHelper.Add(context.Role, config, checked(amount * context.Request.Count));
    }

    /// <summary>消费真实持有的国战战令经验道具，按useArg经验推进且满级或到期时回滚扣物。</summary>
    /// <param name="context">已经验证并在候选中扣除源实例的使用上下文。</param>
    private void UseCountryWarPassExperience(ItemUseContext context)
    {
        if (context.Request.ItemId != 750047 || !context.Entry.TryGetProperty("useArg", out JsonElement argument) ||
            !argument.TryInt64(out long amount) || amount <= 0)
            throw new GameplayException("国战战令经验道具参数无效，物品已保留。");
        // 只处理本国战专用94类型，不将100024的跨服89类型全局改流。
        if (CountryWarPassHelper.AddExperience(context.Role, config,
                checked(amount * context.Request.Count)) == 0)
            throw new GameplayException("国战战令已达最高等级，物品已保留。");
    }

    /// <summary>在扣物前验证经验卡的赛季来源，避免日界清理尚未执行时使用旧季物品。</summary>
    /// <param name="context">仍保留全部源物品的候选上下文。</param>
    private void ValidateCountryWarPassExperienceSource(ItemUseContext context)
    {
        CountryWarPassStateInfo state = CountryWarPassHelper.Ensure(context.Role, config);
        IEnumerable<ItemInfo> sources = SourceItems(context.Role, context.Request);
        if (sources.Any(item => item.CountryWarSeason != state.Season))
            throw new GameplayException("该战令经验道具属于已过期赛季，请等待赛季清理。");
    }

    /// <summary>按目标等级与超出后的经验转换处理直升丹，整批只消耗一颗完成直升。</summary>
    /// <param name="context">包含maxLv和exp结构的候选上下文。</param>
    private void UseTargetLevel(ItemUseContext context)
    {
        JsonElement argument = context.Entry.GetProperty("useArg");
        int target = argument.GetProperty("maxLv").GetInt32();
        long converted = argument.GetProperty("exp").GetInt64();
        if (target <= 0 || converted < 0)
            throw new GameplayException("直升丹参数无效，物品已保留。");
        // 已达到目标等级的直升丹按灵符回收，未达等级时仍限制一次只能使用一颗。
        if (context.Request.ItemId is 280308 or 280309)
        {
            if (context.Role.Level >= target)
                throw new DuplicateItemException();
            if (context.Request.Count != 1)
                throw new GameplayException("该直升丹只允许低于目标等级时使用一颗，物品已保留。");
        }
        int rest = context.Request.Count;
        if (context.Role.Level < target)
        {
            ExpHelper.SetLevel(context.Role, config, target);
            rest--;
        }
        if (rest > 0)
            ExpHelper.Add(context.Role, config, checked(converted * rest));
    }

    /// <summary>按配置增量和上限提升等级，缺少完整二元组时保留专用等级入口。</summary>
    /// <param name="context">类型61的候选上下文。</param>
    private void UseLevelIncrement(ItemUseContext context)
    {
        if (context.Request.ItemId == 300198)
        {
            RebirthHelper.UseExtraLevel(context.Role, config, context.Entry, context.Request.Count);
            return;
        }
        // 300162为标量增量且上限写在说明中，每颗固定提升2级并最多到200级。
        if (context.Request.ItemId == 300162)
        {
            const int pillStep = 2, pillMaximum = 200;
            if (context.Role.Level >= pillMaximum ||
                context.Request.Count > ((long)pillMaximum - context.Role.Level + pillStep - 1) / pillStep)
                throw new GameplayException("等级已达该道具使用上限或数量超过需要，物品已保留。");
            ExpHelper.SetLevel(context.Role, config,
                (int)Math.Min(pillMaximum, context.Role.Level + (long)pillStep * context.Request.Count));
            return;
        }
        // 未恢复的其他附加成长不混入普通等级。
        if (context.Entry.TryGetProperty("addAttr2", out _) ||
            context.Entry.TryGetProperty("effAttr2", out _))
            throw new GameplayException("最终等级或附加成长效果尚未接通，物品已保留。");
        bool hasArgument = context.Entry.TryGetProperty("useArg", out JsonElement argument) &&
            argument.ValueKind == JsonValueKind.Array && argument.GetArrayLength() == 2;
        // 高等级段等级丹没有useArg，增量按已核实编号读取，其余仍保留独立入口。
        int step = hasArgument ? argument[0].GetInt32() : LevelPillStep(context.Request.ItemId);
        if (!hasArgument && step <= 0)
            throw new GameplayException("该等级道具需要独立等级系统处理，物品已保留。");
        ReadLevelRange(context.Entry, out int minimum, out int maximum);
        // 配置缺少上限时退回useArg第二个值，两者都没有则不虚构使用区间。
        if (maximum == int.MaxValue && hasArgument)
            maximum = argument[1].GetInt32();
        if (step <= 0 || maximum == int.MaxValue ||
            context.Role.Level < minimum || context.Role.Level >= maximum ||
            context.Request.Count > ((long)maximum - context.Role.Level + step - 1) / step)
            throw new GameplayException("等级不在该等级丹使用区间或数量超过需要，物品已保留。");
        int target = (int)Math.Min(maximum, context.Role.Level + (long)step * context.Request.Count);
        ExpHelper.SetLevel(context.Role, config, target);
    }

    /// <summary>读取等级丹配置中171等级的允许区间，未知条件不扩大使用范围。</summary>
    /// <param name="entry">真实道具配置。</param>
    /// <param name="minimum">允许使用的最低等级，缺省零。</param>
    /// <param name="maximum">允许使用的最高等级，缺省int上限。</param>
    private static void ReadLevelRange(JsonElement entry, out int minimum, out int maximum)
    {
        minimum = 0;
        maximum = int.MaxValue;
        // 没有properyLimit时保持缺省区间，交给useArg上限兜底。
        if (!entry.TryGetProperty("properyLimit", out JsonElement limits) ||
            limits.ValueKind != JsonValueKind.Array)
            return;
        foreach (JsonElement limit in limits.EnumerateArray())
        {
            // 不是171等级的条件不参与等级丹区间判断。
            if (!limit.TryGetProperty("id", out JsonElement id) || id.GetInt32() != 171)
                continue;
            string op = limit.GetProperty("type").GetString() ?? string.Empty;
            int value = limit.GetProperty("value").GetInt32();
            // 只采用已核实的>=与<=，其它比较符不改变边界。
            if (op == ">=")
                minimum = value;
            else if (op == "<=")
                maximum = value;
        }
    }

    /// <summary>按已核实道具说明读取高等级段等级丹的固定增量。</summary>
    /// <param name="id">283002至283018。</param>
    /// <returns>每颗提升的等级，零表示未登记。</returns>
    private static int LevelPillStep(int id) => id switch
    {
        283002 or 283003 or 283004 or 283005 or 283006 => 5,
        283007 => 6, 283008 => 7, 283009 => 8, 283010 => 9,
        283011 or 283012 or 283013 => 10,
        283014 or 283015 => 5, 283016 => 4, 283017 => 10, 283018 => 2,
        _ => 0
    };

    /// <summary>保留原来已核实的685泡点解锁；其他解锁依赖对应玩法初始化。</summary>
    /// <param name="context">类型8的候选上下文。</param>
    private static void UseSystemOpen(ItemUseContext context)
    {
        if (context.Request.ItemId != 280310 ||
            context.Entry.GetProperty("useArg").GetProperty("id").GetInt32() != 685)
            throw new GameplayException("该系统解锁分支已预留，物品已保留。");
        if (context.Request.Count != 1)
            throw new GameplayException("泡点解锁道具只能单次使用，物品已保留。");
        // 已开启685或达到1000级时按重复道具回收灵符。
        if (context.Role.Level >= 1000 || !context.Role.Game.OpenSystems.Add(685))
            throw new DuplicateItemException();
    }

    /// <summary>【背包+1页】永久：真实效果是主背包整页扩容，不是特权24的占位激活。</summary>
    internal const int BagPageItemId = 270172;

    /// <summary>处理已核实的永久特权和六种24小时极品爆率卡，其余特权保留规则缺口。</summary>
    /// <param name="context">类型38的候选上下文。</param>
    private void UsePrivilege(ItemUseContext context)
    {
        // 与源道具扣除共用本次候选；外层保存成功后再发布期限和Buff效果。
        // 背包扩容没有奖励窗也没有特权面板，只有S3/12新容量；少这个分支就只是空写特权24。
        if (context.Request.ItemId == BagPageItemId)
        {
            if (context.Request.Selection != 0 || context.Request.Count is <= 0 or > 20)
                throw new GameplayException("背包页数道具一次最多使用20个，物品已保留。");
            BagHelper.ExpandPages(context.Role, config, context.Request.Count);
            return;
        }
        if (context.Request.ItemId is >= 270291 and <= 270294 or 272301 or 272302)
        {
            PrivilegeHelper.ActivateDropRateCard(context.Role, config, context.Request.ItemId,
                context.Request.Count);
            return;
        }
        if (context.Request.ItemId is not (270126 or 270128 or 270183 or 119002))
        {
            // 自动巡航、自动屠龙与AI小秘书的期限固定在这些真实道具规则中，按useArg激活对应特权。
            (int privilege, int days) = context.Request.ItemId switch
            {
                300038 => (135, 0),
                300280 => (445, 30),
                21249 => (309, 0),
                574106 => (154, 0),
                _ => (0, 0)
            };
            // 其余38类道具的useArg都是真实特权号，按说明期限通用激活，避免所有特权卡都报预留。
            if (privilege == 0 && context.Entry.TryGetProperty("useArg", out JsonElement useArg) &&
                useArg.ValueKind == JsonValueKind.Number &&
                config.TryEntry("TeQuanConfig", useArg.GetInt32(), out _))
            {
                privilege = useArg.GetInt32();
                days = PrivilegeDays(context.Entry);
            }
            // 未登记的特权继续按原规则保留物品，不泛开放全部38类型。
            if (privilege == 0)
                throw new GameplayException("该特权的期限、次数或效果分支已预留，物品已保留。");
            // useArg必须与已核实编号一致，防止错误道具激活别的特权。
            if (context.Entry.GetProperty("useArg").GetInt32() != privilege)
                throw new GameplayException("该特权道具配置与已核实编号不符，物品已保留。");
            // 永久特权已激活时不再重复覆盖，交给统一入口按1万非流通灵符回收；限时卡仍顺延。
            if (days == 0 && PrivilegeHelper.HasActive(context.Role, privilege) &&
                context.Role.Game.Privileges[privilege].EndTime >= 253402300799)
                throw new DuplicateItemException();
            PrivilegeHelper.ActivateTimed(context.Role, config, privilege, days, context.Request.Count);
            return;
        }
        PrivilegeHelper.Activate(context.Role, config, context.Entry.GetProperty("useArg").GetInt32(),
            context.Request.Count);
    }

    /// <summary>从道具名称与说明读取特权期限，永久或未标注期限的旧卡按永久处理。</summary>
    /// <param name="entry">真实道具配置。</param>
    /// <returns>有效天数，零表示永久。</returns>
    private static int PrivilegeDays(JsonElement entry)
    {
        string text = (entry.TryGetProperty("name", out JsonElement name) ? name.GetString() ?? "" : "") + " " +
            (entry.TryGetProperty("desc", out JsonElement desc) ? desc.GetString() ?? "" : "");
        // 明确写永久时优先，避免说明中的其它天数误判。
        if (text.Contains("永久", StringComparison.Ordinal))
            return 0;
        Match match = Regex.Match(text, @"(\d+)\s*天");
        // 名称或说明写明天数时按天顺延。
        if (match.Success && int.TryParse(match.Groups[1].Value, out int days) && days is > 0 and <= 3650)
            return days;
        Match hours = Regex.Match(text, @"(\d+)\s*小时");
        // 小时卡向上折算为天，至少一天。
        if (hours.Success && int.TryParse(hours.Groups[1].Value, out int value) && value > 0)
            return Math.Max(1, (value + 23) / 24);
        // 未标注期限的旧特权卡按永久处理。
        return 0;
    }

    /// <summary>一次使用的候选工作区，禁止在处理函数内执行网络、数据库或发布缓存。</summary>
    /// <param name="Role">外层提交入口拥有的独立角色快照。</param>
    /// <param name="Entry">固定道具配置。</param><param name="Request">解码并校验边界后的请求。</param>
    private sealed record ItemUseContext(RoleInfo Role, JsonElement Entry, ItemUseRequest Request)
    {
        /// <summary>本次实际发放的资源，统一经过RewardHelper应用并在提交后展示。</summary>
        public List<RewardInfo> Rewards { get; } = [];
    }

    /// <summary>类型注册项；没有执行函数表示明确预留，绝不作为使用成功处理。</summary>
    /// <param name="Name">已核实的分支名称或待接通玩法说明。</param>
    /// <param name="Execute">只修改候选角色的处理函数，预留分支为空。</param>
    private sealed record ItemUseRegistration(string Name, Action<ItemUseContext>? Execute);

    /// <summary>静态解析缓存，缺证据的规则同样缓存，避免每次点击重复扫描描述和预览。</summary>
    /// <param name="Rule">明确可运行的规则，证据不足时为空。</param><param name="Reason">不能开启的原因。</param>
    private sealed record ItemRandomResolution(ItemRandomRule? Rule, string Reason);
}

/// <summary>统一使用请求；选择索引为原始options的一基编号，零表示非自选。</summary>
/// <param name="ItemId">配置编号。</param><param name="Count">单包使用数量，1至500。</param>
/// <param name="Uid">可选准确实例编号；为空表示按编号从允许的源容器消费。</param>
/// <param name="BagType">明确源容器；零表示按编号请求默认允许主背包和乾坤袋。</param>
/// <param name="Selection">自选项原始一基索引。</param>
internal sealed record ItemUseRequest(int ItemId, int Count, long? Uid = null, int BagType = 0, int Selection = 0);

/// <summary>使用后的实际资源奖励；等级、特权及其他角色状态走既有差异同步。</summary>
/// <param name="Rewards">需要保存后展示的真实资源奖励，不含道具说明或预览。</param>
internal sealed record ItemUseResult(RewardInfo[] Rewards);

/// <summary>已拥有或已激活的重复道具，由统一道具入口回收为固定非流通灵符。</summary>
internal sealed class DuplicateItemException : Exception
{
}
