using System.Buffers.Binary;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>绑定活动25号系统的已恢复自定义二进制协议及角色周期状态。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>庆典献礼与全服进度共用的全服捐献账本，首次访问时从公共状态装载。</summary>
    private CelebrationFeedState? celebrationFeed;

    /// <summary>取得本服全服捐献账本，两个页签读写同一条进度。</summary>
    private CelebrationFeedState CelebrationFeed => celebrationFeed ??= new CelebrationFeedState(settings.ServerId);

    /// <summary>注册通用活动信息、目标领奖、灵符兑换及七日登录的独立协议入口。</summary>
    private void RegisterActivityHandlers()
    {
        RegisterBinary(25, 7, HandleActivityInfoAsync);
        RegisterBinary(25, 39, CheckFlyingSwordInvestmentAsync);
        RegisterBinary(25, 2, HandleActivityTargetRewardAsync);
        // 龙墟探宝累计抽数里程碑：客户端 sendGetKpiAward = sendInts(141, actId, index)。
        RegisterBinary(25, ActivityType13Helper.MilestoneMsg, HandleTreasureMilestoneAsync);
        RegisterBinary(25, 121, HandleOpenServerExchangeAsync);
        RegisterBinary(25, 131, HandleFortuneSignRefreshAsync);
        RegisterBinary(25, 132, HandleFortuneSignSelectAsync);
        RegisterBinary(25, 123, HandleActivityDayRewardAsync);
        RegisterBinary(25, 124, HandleActivityFinalRewardAsync);
        // 庆典献礼8888：客户端 ActivityType72CC.sendDonate 即 sendInts(140, 活动号, 数量)。
        RegisterBinary(25, CelebrationFeedHelper.DonateMessage, HandleCelebrationDonateAsync);
    }

    /// <summary>接收C25/7并发送该活动配置对应的完整状态。</summary>
    /// <param name="session">当前连接。</param><param name="body">四字节活动编号。</param>
    /// <returns>活动状态发送完成。</returns>
    private async Task HandleActivityInfoAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4)
            throw new InvalidDataException("活动信息请求参数长度无效。");
        int id = BinaryPrimitives.ReadInt32LittleEndian(body);
        RoleInfo role = roles.Peek(session);
        if (!ActivityHelper.IsOpen(role, config, id))
            throw new GameplayException("该活动尚未开放。");
        // 火龙任务81/达标172的进度来自外部系统（抽奖计数、礼包购买、已领档数、火龙之心阶位），
        // 打开页签时先按真实事实重算一次，面板不会停留在旧的0/x。
        if (id is FireDragonChainHelper.TaskId or FireDragonChainHelper.TrialId)
            role = await CommitGameplayAsync(session, candidate => ActivityHelper.Refresh(candidate, config));
        // 龙墟探宝的秘龙诏令原服只走直购，本地未接该链，每日首次打开面板补一份便于验证抽奖。
        if (ActivityType13Helper.IsSupported(config, id))
            role = await CommitGameplayAsync(session, candidate => ActivityType13Helper.GrantDailyToken(candidate, config, id));
        // 十二宫试炼令（黄金360106/冥王360118）本地同样没有产出链，每日首次打开面板补一份。
        if (TwelvePalaceHelper.IsLottery(config, id))
            role = await CommitGameplayAsync(session, candidate => TwelvePalaceHelper.GrantDailyToken(candidate, config, id));
        await SendActivityAsync(session, role, id);
    }

    /// <summary>龙墟探宝抽奖：校验次数档、扣秘龙诏令、按奖池抽奖并回推 25/36 与最新状态。</summary>
    /// <param name="session">当前连接。</param><param name="body">int actId + short 次数 + short 购买类型。</param>
    /// <param name="id">活动编号。</param><returns>发放与回推完成。</returns>
    private async Task HandleTreasureDrawAsync(ClientSession session, byte[] body, int id)
    {
        if (body.Length < 8)
            throw new InvalidDataException("龙墟探宝抽奖正文长度无效。");
        int count = BinaryPrimitives.ReadInt16LittleEndian(body.AsSpan(4));
        RoleInfo role = roles.Peek(session);
        if (!ActivityHelper.IsOpen(role, config, id))
            throw new GameplayException("该活动尚未开放。");
        RewardInfo[] rewards = [];
        RoleInfo drawn = await CommitGameplayAsync(session, candidate =>
            rewards = ActivityType13Helper.Draw(candidate, config, id, count));
        using GameByteWriter result = new();
        result.Int(id);
        result.Int(count);
        result.Int(rewards.Length);
        foreach (RewardInfo reward in rewards)
        {
            result.Int(reward.Type);
            result.Int(reward.Id);
            result.Int((int)Math.Min(int.MaxValue, reward.Count));
        }
        await SendAsync(session, 25, ActivityType13Helper.RewardMsg, result.ToArray());
        await SendActivityAsync(session, drawn, id);
    }

    /// <summary>龙墟探宝累计抽数里程碑领奖：累计够且未领过才发。</summary>
    /// <param name="session">当前连接。</param><param name="body">int actId + int 档位号。</param>
    /// <returns>发放与回推完成。</returns>
    private async Task HandleTreasureMilestoneAsync(ClientSession session, byte[] body)
    {
        if (body.Length < 8)
            throw new InvalidDataException("龙墟探宝累计奖励正文长度无效。");
        int id = BinaryPrimitives.ReadInt32LittleEndian(body);
        int index = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        if (!ActivityType13Helper.IsSupported(config, id))
            throw new GameplayException("该活动不是龙墟探宝。");
        RoleInfo role = roles.Peek(session);
        if (!ActivityHelper.IsOpen(role, config, id))
            throw new GameplayException("该活动尚未开放。");
        RoleInfo claimed = await CommitGameplayAsync(session,
            candidate => ActivityType13Helper.ClaimMilestone(candidate, config, id, index));
        await SendActivityAsync(session, claimed, id);
    }

    /// <summary>分别处理各活动真实领奖布局，悬赏零号总奖不套用type7参数。</summary>
    /// <param name="session">当前连接。</param><param name="body">C25/2按活动类型编码的正文。</param>
    /// <returns>奖励保存并同步完成。</returns>
    private async Task HandleActivityTargetRewardAsync(ClientSession session, byte[] body)
    {
        if (body.Length < 6)
            throw new InvalidDataException("活动目标领奖参数长度无效。");
        int id = BinaryPrimitives.ReadInt32LittleEndian(body);
        // 龙墟探宝(13型)抽奖：Activity.handleAwardLogic 对 t13 写 int id + short 次数 + short 购买类型。
        if (ActivityType13Helper.IsSupported(config, id))
        {
            await HandleTreasureDrawAsync(session, body, id);
            return;
        }
        // 黄金十二宫2016 / 堕·黄金十二宫2413：同为 Activity.handleAwardLogic 的 t13 布局，走同一段抽奖回执。
        if (TwelvePalaceHelper.IsLottery(config, id))
        {
            await HandleTwelvePalaceDrawAsync(session, body, id);
            return;
        }
        // type5、73与889各自验证真实布局，不能套用type7的十二字节领奖参数。
        if (RedPacketActivityHelper.IsSupported(id))
        {
            await HandleRedPacketActivityRewardAsync(session, body);
            return;
        }
        if (id == 888)
        {
            if (body.Length != 6)
                throw new InvalidDataException("财神日签抽奖正文长度无效。");
            if (!ActivityHelper.IsOpen(roles.Peek(session), config, 888))
                throw new GameplayException("财神日签尚未开放。");
            short drawType = BinaryPrimitives.ReadInt16LittleEndian(body.AsSpan(4));
            RoleInfo drawn = await CommitGameplayAsync(session,
                candidate => FortuneSignHelper.Draw(candidate, config, drawType));
            FortuneSignStateInfo state = drawn.Game.FortuneSign;
            int[] resultIndexes = drawType == 0 ? state.LiteralResultIndexes.ToArray() :
                state.PracticalResultIndexes.ToArray();
            int resultRound = drawType == 0 ? state.LiteralResultRound : state.PracticalResultRound;
            if (resultRound != state.Round || resultIndexes.Length == 0)
                throw new InvalidDataException("财神日签已保存开奖缺少通知恢复数据。");
            using GameByteWriter drawResult = new();
            drawResult.Int(888);
            drawResult.Int(resultIndexes.Length);
            foreach (int resultIndex in resultIndexes)
                drawResult.Int(resultIndex);
            await SendAsync(session, 25, 133, drawResult.ToArray());
            await SendActivityAsync(session, drawn, 888);
            return;
        }
        // 付费档只接受准确购买检查和抵扣提交，普通活动领奖不能绕过付款。
        if (id == 18)
            throw new GameplayException("请通过礼包购买按钮完成黄金抵扣。");
        // 直购礼包6六档全部 rpType=1（payId 15/1002/17/316），只能走充值抵扣购买。
        if (id == DirectGiftHelper.Id)
            throw new GameplayException("请通过礼包购买按钮完成支付。");
        // 沉默庆典2403/2424：灵符档走25/2，payId档由客户端打开充值窗口走type1直购。
        if (CelebrationGiftHelper.IsSupported(id))
        {
            // 客户端按 ActivityType2 分支写 int id + short index（部分档位再补两段 short），
            // 只认前 6 字节的真实档位，尾部附加字段不参与校验，避免长度不一致把整页购买挡死。
            if (body.Length < 6)
                throw new InvalidDataException("庆典礼包购买正文长度无效。");
            short giftIndex = BinaryPrimitives.ReadInt16LittleEndian(body.AsSpan(4));
            RoleInfo gift = await CommitGameplayAsync(session, candidate =>
                CelebrationGiftHelper.Buy(candidate, config, id, giftIndex));
            using GameByteWriter giftResult = new();
            giftResult.Byte(1);
            giftResult.Int(id);
            CelebrationGiftHelper.WriteChange(gift, config, id, giftResult, giftIndex);
            await SendAsync(session, 25, 2, giftResult.ToArray());
            await SendActivityAsync(session, gift, id);
            return;
        }
        // 龙宫好礼49是灵符直购档：客户端Activity.handleAwardLogic对t2写int id + short index + short 0 + short 1。
        if (id == DragonPalaceGiftHelper.Id)
        {
            if (body.Length != 10)
                throw new InvalidDataException("龙宫好礼购买正文长度无效。");
            short giftIndex = BinaryPrimitives.ReadInt16LittleEndian(body.AsSpan(4));
            RoleInfo gift = await CommitGameplayAsync(session, candidate =>
                DragonPalaceGiftHelper.Buy(candidate, config, giftIndex));
            // 回执按ActivityType2Data.update布局：成功位、活动号、short档位与五项购买数。
            using GameByteWriter giftResult = new();
            giftResult.Byte(1);
            giftResult.Int(id);
            DragonPalaceGiftHelper.WriteChange(gift, config, giftResult, giftIndex);
            await SendAsync(session, 25, 2, giftResult.ToArray());
            await SendActivityAsync(session, gift, id);
            return;
        }
        // 火龙任务礼包82是type2：四档，1档充值档由充值直购发货，2~4档金币直购走这里。
        if (FireDragonPackHelper.IsSupported(id))
        {
            if (body.Length < 6)
                throw new InvalidDataException("火龙任务礼包购买正文长度无效。");
            short packIndex = BinaryPrimitives.ReadInt16LittleEndian(body.AsSpan(4));
            RoleInfo pack = await CommitGameplayAsync(session, candidate =>
                FireDragonPackHelper.Buy(candidate, config, packIndex));
            using GameByteWriter packResult = new();
            packResult.Byte(1);
            packResult.Int(id);
            FireDragonPackHelper.WriteChange(pack, config, packResult, packIndex);
            await SendAsync(session, 25, 2, packResult.ToArray());
            await SendActivityAsync(session, pack, id);
            return;
        }
        // 龙墟配套礼包1652必买特惠/1656龙墟直购：与火龙礼包同为type2，正文 int id + short 档位，
        // 金币/道具档在此结算，payId 档由客户端打开充值窗口走 type1 直购。
        if (TreasureShopHelper.IsSupported(id))
        {
            if (body.Length < 6)
                throw new InvalidDataException("龙墟特惠购买正文长度无效。");
            short shopIndex = BinaryPrimitives.ReadInt16LittleEndian(body.AsSpan(4));
            RoleInfo shop = await CommitGameplayAsync(session, candidate =>
                TreasureShopHelper.Buy(candidate, config, id, shopIndex));
            using GameByteWriter shopResult = new();
            shopResult.Byte(1);
            shopResult.Int(id);
            TreasureShopHelper.WriteChange(shop, config, id, shopResult, shopIndex);
            await SendAsync(session, 25, 2, shopResult.ToArray());
            await SendActivityAsync(session, shop, id);
            return;
        }
        // 试炼令礼包1501黄金献礼/2416冥界献礼：同为 type2 五档礼包，
        // 灵符档在此结算，payId 档（1501002~1501005 / 2416002~2416005）由客户端打开充值窗口走直购。
        if (TrialTokenGiftHelper.IsSupported(id))
        {
            if (body.Length < 6)
                throw new InvalidDataException("试炼令礼包购买正文长度无效。");
            short tokenIndex = BinaryPrimitives.ReadInt16LittleEndian(body.AsSpan(4));
            RoleInfo token = await CommitGameplayAsync(session, candidate =>
                TrialTokenGiftHelper.Buy(candidate, config, id, tokenIndex));
            using GameByteWriter tokenResult = new();
            tokenResult.Byte(1);
            tokenResult.Int(id);
            TrialTokenGiftHelper.WriteChange(token, config, id, tokenResult, tokenIndex);
            await SendAsync(session, 25, 2, tokenResult.ToArray());
            await SendActivityAsync(session, token, id);
            return;
        }
        if (DailyGiftPurchaseHelper.IsSupported(config, id))
        {
            if (body.Length != 6)
                throw new InvalidDataException("每日必买领奖正文长度无效。");
            short giftIndex = BinaryPrimitives.ReadInt16LittleEndian(body.AsSpan(4));
            RoleInfo gift = await CommitGameplayAsync(session, candidate =>
                DailyGiftPurchaseHelper.Claim(candidate, config, id, giftIndex));
            // type65继承空update，回执只带成功位和活动号，完整每日状态随后同步。
            using GameByteWriter giftResult = new();
            giftResult.Byte(1);
            giftResult.Int(id);
            await SendAsync(session, 25, 2, giftResult.ToArray());
            await SendActivityAsync(session, gift, id);
            return;
        }
        // 开服特惠等type65货币礼包使用与每日必买相同的六字节正文，但按当天价格逐档结算。
        if (ActivityType65Helper.IsSupported(config, id))
        {
            if (body.Length != 6)
                throw new InvalidDataException("礼包购买正文长度无效。");
            short shopIndex = BinaryPrimitives.ReadInt16LittleEndian(body.AsSpan(4));
            RoleInfo shop = await CommitGameplayAsync(session, candidate =>
                ActivityType65Helper.Buy(candidate, config, id, shopIndex));
            using GameByteWriter shopResult = new();
            shopResult.Byte(1);
            shopResult.Int(id);
            shopResult.Short(shopIndex);
            await SendAsync(session, 25, 2, shopResult.ToArray());
            await SendActivityAsync(session, shop, id);
            return;
        }
        else if (id == 578)
        {
            if (body.Length != 8)
                throw new InvalidDataException("飞剑投资领奖正文长度无效。");
            RoleInfo investment = await CommitGameplayAsync(session, candidate =>
                FlyingSwordCommerceHelper.ClaimInvestment(candidate, config,
                    BinaryPrimitives.ReadInt16LittleEndian(body.AsSpan(4)),
                    BinaryPrimitives.ReadInt16LittleEndian(body.AsSpan(6))));
            // type8继承空update；成功回执只带bool和活动号，完整状态通过25/7同步。
            using GameByteWriter response = new();
            response.Byte(1);
            response.Int(578);
            await SendAsync(session, 25, 2, response.ToArray());
            await SendActivityAsync(session, investment, 578);
            return;
        }
        // 星域特权投资(1930)与飞剑投资同为type8：body是int活动号+short档位+short活动日。
        if (id == StarryInvestmentHelper.Id)
        {
            if (body.Length != 8)
                throw new InvalidDataException("星域特权投资领奖正文长度无效。");
            RoleInfo starry = await CommitGameplayAsync(session, candidate =>
                StarryInvestmentHelper.Claim(candidate, config,
                    BinaryPrimitives.ReadInt16LittleEndian(body.AsSpan(4)),
                    BinaryPrimitives.ReadInt16LittleEndian(body.AsSpan(6))));
            using GameByteWriter starryResponse = new();
            starryResponse.Byte(1);
            starryResponse.Int(StarryInvestmentHelper.Id);
            await SendAsync(session, 25, 2, starryResponse.ToArray());
            await SendActivityAsync(session, starry, StarryInvestmentHelper.Id);
            return;
        }
        // 武神特权投资(1810)与星域特权投资同构：int 活动号 + short 档位 + short 活动日。
        if (id == WushenInvestmentHelper.Id)
        {
            if (body.Length != 8)
                throw new InvalidDataException("武神特权投资领奖正文长度无效。");
            RoleInfo wushen = await CommitGameplayAsync(session, candidate =>
                WushenInvestmentHelper.Claim(candidate, config,
                    BinaryPrimitives.ReadInt16LittleEndian(body.AsSpan(4)),
                    BinaryPrimitives.ReadInt16LittleEndian(body.AsSpan(6))));
            using GameByteWriter wushenResponse = new();
            wushenResponse.Byte(1);
            wushenResponse.Int(WushenInvestmentHelper.Id);
            await SendAsync(session, 25, 2, wushenResponse.ToArray());
            await SendActivityAsync(session, wushen, WushenInvestmentHelper.Id);
            return;
        }
        if (id is 74 or 75 or 76 or 77)
        {
            await ClaimFirstAchievementAsync(session, body);
            return;
        }
        short index = BinaryPrimitives.ReadInt16LittleEndian(body.AsSpan(4));
        if (id == 67)
        {
            if (body.Length != 6)
                throw new InvalidDataException("首领悬赏领奖正文长度无效。");
            await CommitGameplayAsync(session, candidate =>
                OpenServerBenefitsHelper.ClaimBounty(candidate, config, index));
            using GameByteWriter bountyResult = new();
            bountyResult.Byte(1);
            bountyResult.Int(id);
            bountyResult.Short(index);
            await SendAsync(session, 25, 2, bountyResult.ToArray());
            return;
        }
        // 十二宫 12 宫领奖：客户端 Golden12PalacesCC 复用 type7 领奖，
        // 正文可能是 int 宫位(8字节)也可能是 int活动+short宫位+short0+int1(12字节)，两种都认。
        if (TwelvePalaceHelper.IsPalace(config, id))
        {
            if (body.Length != 8 && body.Length != 12)
                throw new InvalidDataException("十二宫领奖正文长度无效。");
            int palaceIndex = body.Length == 8 ? BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4)) : index;
            RoleInfo palaceRole = await CommitGameplayAsync(session, candidate =>
                ActivityHelper.ClaimTarget(candidate, config, id, palaceIndex));
            using GameByteWriter palaceResult = new();
            palaceResult.Byte(1);
            palaceResult.Int(id);
            palaceResult.Short((short)palaceIndex);
            await SendAsync(session, 25, 2, palaceResult.ToArray());
            await SendActivityAsync(session, palaceRole, id);
            int palaceLottery = TwelvePalaceHelper.LotteryOf(config, id);
            if (palaceLottery > 0 && ActivityHelper.IsOpen(palaceRole, config, palaceLottery))
                await SendActivityAsync(session, palaceRole, palaceLottery);
            return;
        }
        // 54只有int活动+short格子，43额外short数量，不能按type7补不存在的参数。
        if (id is 42 or 43)
        {
            if (body.Length != 6) throw new InvalidDataException("金猪抽取正文长度无效。");
            await DrawGoldenPigAsync(session, id, index);
            return;
        }
        if (id == 50)
        {
            if (body.Length != 8) throw new InvalidDataException("龙宫兑换正文长度无效。");
            await ExchangeDragonTreasureAsync(session, index, BinaryPrimitives.ReadInt16LittleEndian(body.AsSpan(6)));
            return;
        }
        // 火龙宝库85与龙宫50同为type43：int活动 + short格子 + short数量，价格/限购取原表。
        if (FireDragonChainHelper.IsBank(id))
        {
            if (body.Length != 8) throw new InvalidDataException("火龙宝库兑换正文长度无效。");
            await ExchangeFireDragonBankAsync(session, id, index,
                BinaryPrimitives.ReadInt16LittleEndian(body.AsSpan(6)));
            return;
        }
        if (index <= 0 || id == 66 && body.Length != 6 ||
            id != 66 && (body.Length != 12 ||
                BinaryPrimitives.ReadInt16LittleEndian(body.AsSpan(6)) != 0 ||
                BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(8)) != 1))
            throw new GameplayException("该活动奖励分支或领取次数无效。");
        if (id is 47 or 1312)
        {
            await ClaimDragonTreasureTargetAsync(session, id, index);
            return;
        }
        // 庆典献礼8888与全服进度8893按全服捐献进度领档：72型正文本就是 int 活动号 + short 档位，
        // 22型其后还补 short 参数与 int 轮次，只取前六字节的真实档位，尾部字段不参与校验。
        if (CelebrationFeedHelper.IsDonate(config, id) || CelebrationFeedHelper.IsProgress(config, id))
        {
            RoleInfo feedRole = roles.Peek(session);
            if (!ActivityHelper.IsOpen(feedRole, config, id))
                throw new GameplayException("该活动尚未开放。");
            int total = CelebrationFeed.Total(CelebrationFeedHelper.DonateActivityId);
            RoleInfo claimedRole = await CommitGameplayAsync(session,
                candidate => CelebrationFeedHelper.Claim(candidate, config, id, index, total));
            using GameByteWriter claim = new();
            claim.Byte(1);
            claim.Int(id);
            claim.Short((short)index);
            await SendAsync(session, 25, 2, claim.ToArray());
            await SendActivityAsync(session, claimedRole, id);
            return;
        }
        await CommitGameplayAsync(session, role =>
        {
            if (id == 66)
                ActivityHelper.ClaimOnline(role, config, index);
            else
                ActivityHelper.ClaimTarget(role, config, id, index);
        });
        // ActivityBCC.doAwardChange先读成功boolean、活动ID，再由数据对象读short index。
        using GameByteWriter result = new();
        result.Byte(1);
        result.Int(id);
        result.Short(index);
        await SendAsync(session, 25, 2, result.ToArray());
    }

    /// <summary>庆典献礼捐献：按配置扣材料，推进全服进度并回推 8888 与 8893 两个页签。</summary>
    /// <param name="session">当前连接。</param><param name="body">int 活动号 + int 捐献数量。</param>
    /// <returns>材料扣除、公共进度发布与两页签状态发送完成。</returns>
    private async Task HandleCelebrationDonateAsync(ClientSession session, byte[] body)
    {
        if (body.Length < 8)
            throw new InvalidDataException("庆典献礼捐献正文长度无效。");
        int id = BinaryPrimitives.ReadInt32LittleEndian(body);
        int count = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        if (!CelebrationFeedHelper.IsDonate(config, id))
            throw new GameplayException("该活动不是庆典献礼。");
        // 客户端一次最多提交十件，超过按十件处理以外的数量一律拒绝，避免刷进度。
        if (count <= 0 || count > 10)
            throw new GameplayException("单次捐献数量无效。");
        RoleInfo role = roles.Peek(session);
        if (!ActivityHelper.IsOpen(role, config, id))
            throw new GameplayException("庆典献礼尚未开放。");
        JsonElement unit = config.Entry("ActivityType72Config", id).GetProperty("1");
        RewardInfo[] cost = RewardHelper.Read(unit.GetProperty("cost"));
        int step = Math.Max(1, unit.GetProperty("count").GetInt32());
        int donated = 0;
        RoleInfo after = await CommitGameplayAsync(session, candidate =>
        {
            long available = cost.Length == 0 ? 0 :
                RewardHelper.Available(candidate, config, cost[0].Id) / Math.Max(1, cost[0].Count);
            donated = (int)Math.Min(count, available);
            if (donated <= 0)
                throw new GameplayException("庆典献礼材料不足。");
            RewardHelper.Consume(candidate, config, cost.Select(item => item with { Count = item.Count * donated }));
        });
        // 材料已经扣成功才推进公共进度；公共发布失败只记日志，不吞掉角色侧的材料事实。
        CelebrationFeed.Add(id, donated * step);
        await SendActivityAsync(session, after, id);
        await SendActivityAsync(session, after, CelebrationFeedHelper.ProgressActivityId);
    }

    /// <summary>处理C25/131轮次刷新请求，只有当前十五项全部领取后才推进。</summary>
    /// <param name="session">当前连接。</param><param name="body">四字节活动编号。</param>
    /// <returns>轮次确认和最新活动状态发送完成。</returns>
    private async Task HandleFortuneSignRefreshAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4 || BinaryPrimitives.ReadInt32LittleEndian(body) != 888)
            throw new InvalidDataException("财神日签刷新参数无效。");
        RoleInfo role = roles.Peek(session);
        if (!ActivityHelper.IsOpen(role, config, 888))
            throw new GameplayException("财神日签尚未开放。");
        role = await CommitGameplayAsync(session, candidate => FortuneSignHelper.RefreshRound(candidate, config));
        using GameByteWriter result = new();
        result.Int(role.Game.FortuneSign.Round);
        await SendAsync(session, 25, 131, result.ToArray());
        await SendActivityAsync(session, role, 888);
    }

    /// <summary>处理C25/132大奖选择，采用当前轮配置的实际大奖候选数量校验。</summary>
    /// <param name="session">当前连接。</param><param name="body">活动编号与一基大奖选择。</param>
    /// <returns>选择回执和完整财神日签状态发送完成。</returns>
    private async Task HandleFortuneSignSelectAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 8 || BinaryPrimitives.ReadInt32LittleEndian(body) != 888)
            throw new InvalidDataException("财神日签大奖选择参数无效。");
        int selected = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        RoleInfo role = roles.Peek(session);
        if (!ActivityHelper.IsOpen(role, config, 888))
            throw new GameplayException("财神日签尚未开放。");
        role = await CommitGameplayAsync(session, candidate =>
            FortuneSignHelper.SelectBigAward(candidate, config, selected));
        using GameByteWriter result = new();
        result.Int(888);
        result.Int(role.Game.FortuneSign.SelectedBigAward);
        await SendAsync(session, 25, 132, result.ToArray());
        await SendActivityAsync(session, role, 888);
    }

    /// <summary>处理type60三个int兑换参数，成功后由既有背包和货币变化刷新客户端。</summary>
    /// <param name="session">当前连接。</param><param name="body">活动号、套装号及单件编号；零号单件表示整套。</param>
    /// <returns>装备消费和奖励原子保存完成；客户端没有S25/121回调。</returns>
    private async Task HandleOpenServerExchangeAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 12)
            throw new InvalidDataException("灵符兑换正文长度无效。");
        int id = BinaryPrimitives.ReadInt32LittleEndian(body);
        int index = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        int itemId = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(8));
        await CommitGameplayAsync(session, candidate =>
            OpenServerBenefitsHelper.Exchange(candidate, config, id, index, itemId));
    }

    /// <summary>处理七日登录C25/123的活动编号和开放天档。</summary>
    /// <param name="session">当前连接。</param><param name="body">两个int组成的八字节正文。</param>
    /// <returns>奖励、随机数字及记录原子保存。</returns>
    private async Task HandleActivityDayRewardAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 8)
            throw new InvalidDataException("七日登录领奖参数长度无效。");
        int id = BinaryPrimitives.ReadInt32LittleEndian(body);
        int day = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        if (id != 73)
            throw new GameplayException("七日登录活动编号无效。");
        await CommitGameplayAsync(session, candidate =>
            ActivityHelper.ClaimSevenDay(candidate, config, day));
    }

    /// <summary>处理C25/124第八天最终灵符大奖。</summary>
    /// <param name="session">当前连接。</param><param name="body">四字节活动号。</param>
    /// <returns>大奖事实和货币保存完成。</returns>
    private async Task HandleActivityFinalRewardAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4 || BinaryPrimitives.ReadInt32LittleEndian(body) != 73)
            throw new InvalidDataException("七日登录最终领奖参数无效。");
        RoleInfo role = await CommitGameplayAsync(session, candidate =>
            ActivityHelper.ClaimSevenDayFinal(candidate, config));
        await SendActivityAsync(session, role, 73);
    }

    /// <summary>发送活动列表，仅包含首批已实现且满足系统开启条件的功能。</summary>
    /// <param name="session">当前连接。</param><param name="role">权威角色状态。</param>
    /// <returns>S25/1与每条S25/7完整初始化。</returns>
    private async Task SendActivitiesAsync(ClientSession session, RoleInfo role)
    {
        int[] ids = ActivityHelper.CandidateIds(config).Where(id => ActivityHelper.IsOpen(role, config, id)).ToArray();
        // 先逐条编码状态，编码不出正文的活动不进 25/1：只要列表里有一个活动没有状态分支，
        // 客户端就会拿到空面板，而服务端在登录链里抛异常会直接打断整次入场初始化。
        List<ActivityStatePacket> states = [];
        foreach (int id in ids)
        {
            try
            {
                states.Add(BuildActivity(role, id));
            }
            catch (InvalidDataException error)
            {
                UIMessage.SendLogger($"活动 {id} 未接入状态编码，已跳过列表：{error.Message}");
            }
        }
        using GameByteWriter list = new();
        list.Int(states.Count);
        foreach (ActivityStatePacket state in states) list.Int(state.Id);
        await SendAsync(session, 25, 1, list.ToArray());
        foreach (ActivityStatePacket state in states)
            await SendActivityStateAsync(session, state);
        await SendPendingRedPacketPowerDrawAsync(session, role);
    }

    /// <summary>一条活动的状态回包，供列表编码与单条推送共用。</summary>
    /// <param name="Id">活动编号。</param><param name="Start">开始秒。</param><param name="End">结束秒。</param>
    /// <param name="Type">客户端 activityType 解码器号。</param><param name="Payload">类型专属正文。</param>
    private sealed record ActivityStatePacket(int Id, int Start, int End, short Type, byte[] Payload);

    /// <summary>按 25/7 布局发送已编码的活动状态。</summary>
    /// <param name="session">目标连接。</param><param name="state">已编码状态。</param>
    /// <returns>发送完成。</returns>
    private Task SendActivityStateAsync(ClientSession session, ActivityStatePacket state)
    {
        using GameByteWriter packet = new();
        packet.Int(state.Id);
        packet.Int(state.Start);
        packet.Int(state.End);
        packet.Int(1);
        packet.Short(state.Type);
        packet.Int(state.Payload.Length);
        byte[] header = packet.ToArray();
        byte[] body = new byte[header.Length + state.Payload.Length];
        header.CopyTo(body, 0);
        state.Payload.CopyTo(body, header.Length);
        return SendAsync(session, 25, 7, body);
    }

    /// <summary>活动状态恢复后重放已保存的同一抽奖结果，不重新随机或发放奖励。</summary>
    /// <param name="session">准确在线会话。</param><param name="role">已保存的角色状态。</param>
    /// <returns>必要的原生战力抽奖结果包发送完成。</returns>
    private Task SendPendingRedPacketPowerDrawAsync(ClientSession session, RoleInfo role)
    {
        RedPacketActivityStateInfo state = role.Game.RedPacketActivities;
        return state.PendingDrawIndex > 0 && RedPacketActivityHelper.IsOpen(role, config, 1907)
            ? SendAsync(session, 25, 142, Integers(1907, state.DrawTurn, state.PendingDrawIndex))
            : Task.CompletedTask;
    }

    /// <summary>在角色提交前后有活动变化时通知面板，在线秒钟不通过此路径逐秒发包。</summary>
    /// <param name="session">当前会话。</param><param name="before">旧角色状态。</param>
    /// <param name="after">新角色状态。</param><returns>必要的活动差分。</returns>
    private async Task SendActivityChangesAsync(ClientSession session, RoleInfo before, RoleInfo after)
    {
        ActivityStateInfo a = before.Game.Activities, b = after.Game.Activities;
        // 候选清单在本次通知里只取一次：旧写法对同一条通知逐处重算三遍，
        // 其中 type67 要扫整张 ActivityConfig，是击杀后「通知耗时 ActivityChanges」80ms 级的来源。
        int[] candidates = ActivityHelper.CandidateIds(config);
        int[] beforeIds = candidates.Where(id => ActivityHelper.IsOpen(before, config, id)).ToArray();
        int[] afterIds = candidates.Where(id => ActivityHelper.IsOpen(after, config, id)).ToArray();
        if (afterIds.Contains(67))
            foreach (JsonElement rule in OpenServerBenefitsHelper.BountyRules(config))
            {
                int index = rule.GetProperty("index").GetInt32();
                string key = ActivityHelper.Key(67, index);
                int count = b.Progress.GetValueOrDefault(key);
                // 仅在角色保存确认后提示新增击杀，不在重登初始化时伪造进度消息。
                if (count > a.Progress.GetValueOrDefault(key))
                    await SendAsync(session, 25, 127, Integers(67, index, count));
            }
        if (!beforeIds.SequenceEqual(afterIds))
        {
            await SendActivitiesAsync(session, after);
            return;
        }
        // 复用已计算的开放活动集合，避免逐个活动再次查配置。
        HashSet<int> afterOpen = afterIds.ToHashSet();
        foreach (int id in candidates.Where(id => !StrongerActivityHelper.Ids.Contains(id) &&
            !FirstAchievementHelper.Ids.Contains(id) &&
            !RedPacketActivityHelper.IsSupported(id) &&
            (afterOpen.Contains(id) || id == 73 && b.SevenDayOpened && !b.SevenDayFinalClaimed)))
        {
            bool changed;
            if (id == 73)
                changed = a.SevenDayOpened != b.SevenDayOpened ||
                    a.SevenDayUnlocked != b.SevenDayUnlocked ||
                    a.SevenDayFinalClaimed != b.SevenDayFinalClaimed ||
                    !a.SevenDayOnline.SequenceEqual(b.SevenDayOnline) ||
                    !a.SevenDayDigits.SequenceEqual(b.SevenDayDigits);
            else if (id == 888)
            {
                FortuneSignStateInfo beforeSign = before.Game.FortuneSign;
                FortuneSignStateInfo afterSign = after.Game.FortuneSign;
                changed = RechargeHelper.DayGoldShoppingAmount(before) != RechargeHelper.DayGoldShoppingAmount(after) ||
                    beforeSign.Round != afterSign.Round ||
                    beforeSign.SelectedBigAward != afterSign.SelectedBigAward ||
                    beforeSign.TodayLiteralUsed != afterSign.TodayLiteralUsed ||
                    beforeSign.TodayPracticalUsed != afterSign.TodayPracticalUsed ||
                    !beforeSign.AwardIndexes.SequenceEqual(afterSign.AwardIndexes);
            }
            else
            {
                string prefix = id + ":";
                changed = id == 66 && a.OnlineSeconds != b.OnlineSeconds ||
                    !a.Progress.Where(pair => pair.Key.StartsWith(prefix, StringComparison.Ordinal))
                        .OrderBy(pair => pair.Key).SequenceEqual(
                            b.Progress.Where(pair => pair.Key.StartsWith(prefix, StringComparison.Ordinal))
                                .OrderBy(pair => pair.Key)) ||
                    !a.Claimed.Where(key => key.StartsWith(prefix, StringComparison.Ordinal)).Order()
                        .SequenceEqual(b.Claimed.Where(key => key.StartsWith(prefix, StringComparison.Ordinal)).Order());
            }
            // 击杀只刷新对应目标，不把无变化的七日面板也重复推送并重触发动画。
            if (changed)
                await SendActivityAsync(session, after, id);
        }
    }

    /// <summary>编码单条S25/7，字段顺序及不同type正文依客户端解码器固定。</summary>
    /// <param name="session">目标连接。</param><param name="role">活动状态。</param>
    /// <param name="id">首批活动编号。</param><returns>单条活动状态。</returns>
    private async Task SendActivityAsync(ClientSession session, RoleInfo role, int id) =>
        await SendActivityStateAsync(session, BuildActivity(role, id));

    /// <summary>把一条活动编码成 25/7 的正文，编码不发包，便于列表侧先筛掉无分支的活动。</summary>
    /// <param name="role">活动状态。</param><param name="id">活动编号。</param>
    /// <returns>可直接发送的状态包；缺少状态分支时抛 InvalidDataException。</returns>
    private ActivityStatePacket BuildActivity(RoleInfo role, int id)
    {
        (int start, int end) = ActivityHelper.Times(role, config, id);
        using GameByteWriter data = new();
        short activityType;
        if (RedPacketActivityHelper.IsSupported(id))
            activityType = RedPacketActivityHelper.WriteState(role, config, id, data);
        else if (id == 18)
        {
            activityType = 2;
            MaterialGiftPurchaseHelper.WriteState(role, config, data);
        }
        else if (id == DragonPalaceGiftHelper.Id)
        {
            // 龙宫好礼与材料礼包共用客户端ActivityType2Data解码器，仅档数由配置决定。
            activityType = 2;
            DragonPalaceGiftHelper.WriteState(role, config, data);
        }
        else if (id == DirectGiftHelper.Id)
        {
            // 直购礼包6同样是ActivityType2Data：六档的今日/终身购买数决定「x/y」显示。
            activityType = 2;
            DirectGiftHelper.WriteState(role, config, data);
        }
        else if (CelebrationGiftHelper.IsSupported(id))
        {
            activityType = 2;
            CelebrationGiftHelper.WriteState(role, config, id, data);
        }
        else if (id == 578)
        {
            activityType = 8;
            FlyingSwordCommerceHelper.WriteInvestment(role, config, data);
        }
        else if (id == StarryInvestmentHelper.Id)
        {
            activityType = 8;
            StarryInvestmentHelper.WriteState(role, config, data);
        }
        else if (id == WushenInvestmentHelper.Id)
        {
            activityType = 8;
            WushenInvestmentHelper.WriteState(role, config, data);
        }
        else if (OpeningSpecialGiftHelper.IsActivity(config, id))
        {
            // 活动1/7是纯 payId 礼品包（配置无 cost），IsSupported 恒假，必须单独出正文，
            // 否则客户端收到空 update，dataMap 空 →「每日限购」永远显示满次数。
            activityType = 65;
            OpeningSpecialGiftHelper.WriteState(role, config, id, data);
        }
        else if (DailyGiftPurchaseHelper.IsSupported(config, id))
        {
            activityType = 65;
            DailyGiftPurchaseHelper.WriteState(role, config, id, data);
        }
        else if (ActivityType65Helper.IsSupported(config, id))
        {
            activityType = 65;
            ActivityType65Helper.WriteState(role, config, id, data);
        }
        else if (id == CelebrationFeedHelper.ShopActivityId)
        {
            // 庆典商店8889：客户端 ActShopPanel 走 ShopType.ActShopCflx(41) 的限购商店，
            // 数据全部来自 S16/13 列表与 S16/14 购买，活动正文零长度即可。
            activityType = 0;
        }
        else if (CelebrationFeedHelper.IsDonate(config, id))
        {
            // 庆典献礼8888：正文为全服累计进度 + 九档捐献/领取次数，捐献走 C25/140。
            activityType = 72;
            CelebrationFeedHelper.WriteDonate(config, id, CelebrationFeed.Total(id), role.Game.Activities, data);
        }
        else if (CelebrationFeedHelper.IsProgress(config, id))
        {
            // 全服进度8893：与 8888 共用同一条全服进度，四档按进度与大陆条件领取。
            activityType = 22;
            CelebrationFeedHelper.WriteProgress(config, id,
                CelebrationFeed.Total(CelebrationFeedHelper.DonateActivityId), role.Game.Activities, data);
        }
        else if (id == CelebrationFeedHelper.ReliveTreasureActivityId)
        {
            // 岁典夺宝8892：客户端 ActivityType36Data 无 init，正文必须零长度，按钮跳重返蓝星(120)。
            activityType = 36;
        }
        else if (id == 888)
        {
            activityType = 888;
            FortuneSignHelper.WriteState(role, config, data);
        }
        else if (FirstAchievementHelper.Ids.Contains(id))
        {
            activityType = 33;
            FirstAchievementHelper.WriteState(role, id, data);
        }
        else if (StrongerActivityHelper.Ids.Contains(id))
            activityType = StrongerActivityHelper.WriteState(role, config, id, data);
        else if (FireDragonChainHelper.IsBank(id))
        {
            // 火龙宝库85与龙宫50同用type43解码器：格子数 + 每格(索引, 剩余限购)。
            activityType = FireDragonChainHelper.WriteBankState(role, config, id, data);
        }
        else if (FireDragonPackHelper.IsSupported(id))
        {
            activityType = 2;
            FireDragonPackHelper.WriteState(role, config, data);
        }
        else if (TreasureShopHelper.IsSupported(id))
        {
            // 龙墟配套礼包1652必买特惠/1656龙墟直购，与火龙任务礼包同用 type2 解码器。
            activityType = 2;
            TreasureShopHelper.WriteState(role, config, id, data);
        }
        else if (TrialTokenGiftHelper.IsSupported(id))
        {
            // 试炼令礼包1501黄金献礼/2416冥界献礼：type2 五档，档1灵符、档2~5充值。
            activityType = 2;
            TrialTokenGiftHelper.WriteState(role, config, id, data);
        }
        else if (id == 67)
        {
            activityType = 59;
            OpenServerBenefitsHelper.WriteBounty(role, config, data);
        }
        else if (id is >= 68 and <= 72)
        {
            // type60客户端继承空init，状态直接从主背包读取，正文确认为零长度。
            activityType = 60;
        }
        else if (ActivityType67Helper.IsType67(config, id))
        {
            // 充值排行只有榜单正文：客户端 ActivityType67Data.init 为空，榜单走C25/129另行请求。
            activityType = 67;
        }
        else if (TwelvePalaceHelper.IsPalace(config, id))
        {
            // 十二宫进度2017/2414：12 宫门槛是累计抽数，正文布局与既有 type7 期次一致。
            activityType = 7;
            TwelvePalaceHelper.WritePalaceState(role, config, id, data);
        }
        else if (TwelvePalaceHelper.IsLottery(config, id))
        {
            // 黄金十二宫2016/堕·黄金十二宫2413 抽奖正文，与龙墟探宝同用 ActivityType13Data 解码器。
            activityType = 13;
            TwelvePalaceHelper.WriteState(role, id, data);
        }
        else if (id is 62 or 63 or 64 or 65 or 1221 or 570 or FireDragonChainHelper.TrialId or FireDragonChainHelper.TaskId)
        {
            activityType = 7;
            JsonElement entries = config.Entry("ActivityType7Config", id);
            var ordered = entries.EnumerateObject().Select(pair => pair.Value)
                .OrderBy(item => item.GetProperty("index").GetInt32()).ToArray();
            data.Int(0);
            data.Int(ordered.Length);
            foreach (JsonElement item in ordered)
            {
                int index = item.GetProperty("index").GetInt32();
                int target = item.GetProperty("target").GetInt32();
                int progress = Math.Min(target, role.Game.Activities.Progress.GetValueOrDefault(
                    ActivityHelper.Key(id, index)));
                bool claimed = role.Game.Activities.Claimed.Contains(ActivityHelper.Key(id, index));
                data.Int(index);
                data.Int(progress);
                data.Int(claimed ? 1 : 0);
                data.Int(-1); // 实录2643/2644：本批没有循环领取上限，totNum使用-1。
                data.Int(progress >= target ? 1 : 0);
            }
            data.Int(0);
            data.Int(0);
        }
        else if (id == 66)
        {
            activityType = 58;
            JsonElement entries = config.Entry("ActivityType58Config", 66);
            var ordered = entries.EnumerateObject().Select(pair => pair.Value)
                .OrderBy(item => item.GetProperty("index").GetInt32()).ToArray();
            data.Int(role.Game.Activities.OnlineSeconds);
            data.Int(ordered.Length);
            foreach (JsonElement item in ordered)
            {
                int index = item.GetProperty("index").GetInt32();
                data.Int(index);
                data.Int(role.Game.Activities.Claimed.Contains(ActivityHelper.Key(66, index)) ? 1 : 0);
            }
        }
        else if (id == 73)
        {
            activityType = 62;
            ActivityStateInfo state = role.Game.Activities;
            data.Int(state.SevenDayFinalClaimed ? 1 : 0);
            data.Int(state.SevenDayUnlocked ? 1 : 0); // isAllReceive使客户端跳过天档及在线时长限制。
            data.Int(7);
            for (int index = 0; index < 7; index++)
            {
                data.Int(index + 1);
                data.Int(state.SevenDayOnline[index]);
                data.Int(state.SevenDayDigits[index]);
            }
        }
        else if (ActivityType13Helper.IsSupported(config, id))
        {
            // 龙墟探宝状态正文由 ActivityType13Helper 按客户端 ActivityType13Data.init 顺序写出。
            activityType = 13;
            ActivityType13Helper.WriteState(role, config, id, data);
        }
        else
            throw new InvalidDataException($"活动 {id} 缺少明确的状态编码分支。");
        byte[] payload = data.ToArray();
        // 已参与角色在原七日时间窗结束后保留兑奖入口，避免第八天大奖从客户端消失。
        if (id == 73 && role.Game.Activities.SevenDayOpened && !role.Game.Activities.SevenDayFinalClaimed &&
            DateTimeOffset.UtcNow.ToUnixTimeSeconds() >= end)
            end = Math.Max(end, checked(start + 999 * 86400));
        return new ActivityStatePacket(id, start, end, activityType, payload);
    }

    /// <summary>玩家秒时钟在账号门内调用，仅改缓存待周期保存，跨过领奖阈值才通知。</summary>
    /// <param name="session">准确角色所有者。</param><returns>缓存推进及必要阈值通知。</returns>
    private async Task AdvanceActivityOnlineAsync(ClientSession session)
    {
        HashSet<int> changed = [];
        // 在线秒只是运行时字段，原地推进并自增版本，避免每秒两次整角色克隆。
        RoleInfo after = roles.MutateRuntime(session, role =>
        {
            ActivityStateInfo state = role.Game.Activities;
            int oldOnline = state.OnlineSeconds;
            int[] oldDays = [.. state.SevenDayOnline];
            bool opened = state.SevenDayOpened;
            bool unlocked = state.SevenDayUnlocked;
            ActivityHelper.AdvanceOnline(role, config);
            if (ActivityHelper.IsOpen(role, config, 66) &&
                config.Entry("ActivityType58Config", 66).EnumerateObject().Any(entry =>
                {
                    int threshold = entry.Value.GetProperty("onlineTime").GetInt32();
                    return oldOnline < threshold && state.OnlineSeconds >= threshold;
                }))
                changed.Add(66);
            int required = config.Entry("ActivityType62_2Config", 73)
                .GetProperty("onlineTime").GetInt32();
            if (opened != state.SevenDayOpened || unlocked != state.SevenDayUnlocked ||
                Enumerable.Range(0, 7).Any(index =>
                oldDays[index] < required && state.SevenDayOnline[index] >= required))
                changed.Add(73);
        });
        // 不在角色状态锁内发送网络，也不为在线计数每秒提交数据库。
        foreach (int id in changed)
            await SendActivityAsync(session, after, id);
    }

    /// <summary>火龙宝库85：扣龙焰币发商品，回执按ActivityType43Data.update的short索引+剩余次数。</summary>
    /// <param name="session">当前会话。</param><param name="id">活动编号，固定85。</param>
    /// <param name="index">商品格子。 </param><param name="count">兑换数量。</param>
    /// <returns>保存与剩余限购次数。</returns>
    private async Task ExchangeFireDragonBankAsync(ClientSession session, int id, short index, short count)
    {
        int remaining = 0;
        await CommitGameplayAsync(session, role =>
            remaining = FireDragonChainHelper.ExchangeBank(role, config, id, index, count));
        using GameByteWriter writer = new();
        writer.Byte(1); writer.Int(id); writer.Short(index); writer.Int(remaining);
        await SendAsync(session, 25, 2, writer.ToArray());
    }
}
