using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Google.Protobuf;
using WebGame.Server.RechargePurchaseProtocol;

namespace WebGame.Server;

/// <summary>以准确会话的一次性确认意图连接原生充值检查、抵扣及普通充值附加领取。</summary>
public sealed partial class NetworkEngine
{
    private readonly ConditionalWeakTable<ClientSession, RechargePurchaseIntent> rechargePurchaseIntents = new();

    /// <summary>保存本会话唯一的已检查商品，账号门保护其创建、确认和结果发布。</summary>
    /// <param name="Product">准确商品元组及权威价格。</param><param name="ItemId">确认时显示的单种抵扣道具。</param>
    /// <param name="Key">与扣款同存的购买去重键。</param><param name="Sequence">检查时的购买序号。</param>
    /// <param name="ExpiresAt">单调毫秒截止时间，重登不恢复该意图。</param>
    private sealed record RechargePurchaseIntent(RechargePurchaseProduct Product, int ItemId, string Key,
        long Sequence, long ExpiresAt);

    /// <summary>显式登记真实Protobuf检查、四int抵扣及普通充值免费和灵符礼包协议。</summary>
    private void RegisterRechargePurchaseHandlers()
    {
        RegisterProtobuf(27, 110, RechargeCheckRequest.Parser, CheckRechargePurchaseAsync, rejectUnknownFields: true);
        RegisterBinary(3, 19, BuyRechargePurchaseAsync);
        RegisterBinary(27, 40, QueryRechargeAddUpAsync);
        RegisterBinary(27, 41, ClaimRechargeLimitGiftAsync);
        RegisterBinary(27, 87, ClaimRechargeDailyFreeAsync);
        RegisterBinary(27, 96, ClaimWelfareGiftAsync);
        RegisterBinary(27, 107, RejectTokenRechargeAsync);
        RegisterBinary(27, 108, ClaimFlyingSwordArrivalFreeAsync);
    }

    /// <summary>校验准确商品和单币余额后建立120秒意图；失败先回canBuy=0再发送原生提示。</summary>
    /// <param name="session">账号门内的准确会话。</param><param name="request">payId、rechargeType、param。</param>
    /// <returns>检查结果发送完成。</returns>
    private async Task CheckRechargePurchaseAsync(ClientSession session, RechargeCheckRequest request)
    {
        rechargePurchaseIntents.Remove(session);
        RechargeCheckResponse response = new()
        {
            PayId = request.PayId, RechargeType = request.RechargeType, Param = request.Param, CanBuy = 0
        };
        RechargePurchaseIntent intent;
        try
        {
            RoleInfo role = roles.Get(session);
            RechargePurchaseProduct product = RechargePurchaseHelper.Check(role, config,
                request.PayId, request.RechargeType, request.Param);
            int itemId = VoucherHelper.Select(role, product.Rmb);
            intent = new RechargePurchaseIntent(product, itemId, Guid.NewGuid().ToString("N"),
                role.Game.Recharge.PurchaseSequence, Environment.TickCount64 + 120_000);
        }
        catch (GameplayException ex)
        {
            // 本地排查：客户端点击礼包按钮后只会 console.error，服务端必须留下可查的拒绝原因。
            UIMessage.SendLogger(
                $"直购检查拒绝 payId={request.PayId} type={request.RechargeType} param={request.Param}：{ex.Message}");
            await SendAsync(session, 27, 110, response.ToByteArray());
            throw;
        }
        // 仅在校验成功后发布意图；新检查代表新交易，不能隐式复用旧订单。
        rechargePurchaseIntents.Add(session, intent);
        response.CanBuy = 1;
        await SendAsync(session, 27, 110, response.ToByteArray());
    }

    /// <summary>消费准确会话的确认意图，四int第二项是param而非金额；重复确认只刷新状态。</summary>
    /// <param name="session">持账号门的准确角色会话。</param><param name="body">payId、param、rechargeType、itemId。</param>
    /// <returns>同次保存、发货和权威状态同步完成。</returns>
    private async Task BuyRechargePurchaseAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 16)
            throw new InvalidDataException("抵扣购买请求长度无效。");
        int payId = BinaryPrimitives.ReadInt32LittleEndian(body);
        int param = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        int type = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(8));
        int itemId = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(12));
        if (!rechargePurchaseIntents.TryGetValue(session, out RechargePurchaseIntent? intent) ||
            intent.Product.PayId != payId || intent.Product.Param != param || intent.Product.Type != type ||
            intent.ItemId != itemId)
            throw new GameplayException("购买确认无效，请重新选择商品。");
        RoleInfo before = roles.Get(session);
        // 成功后的原包重传即使余额已变化，也不能再次扣款或以新的随机结果发货。
        if (before.Game.Recharge.LastPurchaseKey == intent.Key)
        {
            await SendRechargeStateAsync(session, before);
            if (type == 24)
                await SendFiveElementsGiftStateAsync(session, before);
            if (type == 38)
                await SendMainlandInvestmentAsync(session, before, intent.Product.Index);
            if (type == CrossBattlePassHelper.RechargeType)
                await SendCrossBattlePassStateAsync(session, before);
            else if (type == 1 && param is >= 578001 and <= 578004 &&
                FlyingSwordCommerceHelper.InvestmentOpen(before, config))
                await SendActivityAsync(session, before, 578);
            else if (type == 1 && param is >= 1930000 and <= 1930004 &&
                StarryInvestmentHelper.Open(before, config))
                await SendActivityAsync(session, before, StarryInvestmentHelper.Id);
            else if (type == 1 && param is >= 1810001 and <= 1810004 &&
                WushenInvestmentHelper.Open(before, config))
                await SendActivityAsync(session, before, WushenInvestmentHelper.Id);
            else if (type == 1 && DailyGiftPurchaseHelper.IsSupported(config, param / 1000) &&
                ActivityHelper.IsOpen(before, config, param / 1000))
                await SendActivityAsync(session, before, param / 1000);
            if (DragonPrivilegeGiftHelper.IsProduct(type, param))
            {
                // 寻龙特权原包重传只刷新购买态，不重复发特权卡。
                int group = DragonPrivilegeGiftHelper.Group(param);
                await SendAsync(session, 27, 40, DragonPrivilegeGiftHelper.StateBody(before, config, group));
                await SendAsync(session, 27, 41, Integers(group, DragonPrivilegeGiftHelper.Index));
            }
            if (SwordSoulGiftHelper.IsProduct(type, param))
            {
                await SendSwordSoulGiftStateAsync(session, before);
                await SendAsync(session, 27, 41, Integers(SwordSoulGiftHelper.GiftType, SwordSoulGiftHelper.Index(param)));
            }
            if (WelfareGiftHelper.IsProduct(type, param))
                await SendWelfareGiftStateAsync(session, before);
            if (DevilBodyGiftHelper.IsProduct(type, param))
            {
                await SendDevilBodyGiftStateAsync(session, before);
                await SendAsync(session, 27, 41, Integers(DevilBodyGiftHelper.GiftType, DevilBodyGiftHelper.Index));
            }
            if (BingDaoGiftHelper.IsProduct(type, param))
            {
                await SendBingDaoGiftStateAsync(session, before);
                await SendAsync(session, 27, 41, Integers(BingDaoGiftHelper.GiftType, BingDaoGiftHelper.Index(param)));
            }
            if (AiAssistHelper.IsProduct(type, param))
                await SendAiAssistInfoAsync(session);
            if (HolySoulPossessionGiftHelper.IsProduct(type, param))
            {
                // 原包重传只刷新状态，不重复发奖；27/41回执让客户端关闭领取态。
                await SendHolySoulPossessionGiftStateAsync(session, before);
                await SendAsync(session, 27, 41, Integers(HolySoulPossessionGiftHelper.GiftType,
                    HolySoulPossessionGiftHelper.Index(param)));
            }
            if (GodWordKingGiftHelper.IsProduct(type, param))
            {
                await SendGodWordKingGiftStateAsync(session, before);
                await SendAsync(session, 27, 41, Integers(GodWordKingGiftHelper.GiftType,
                    GodWordKingGiftHelper.Index));
            }
            if (PullAddUpGiftHelper.IsProduct(type, param))
            {
                int group = PullAddUpGiftHelper.Group(param);
                await SendPullAddUpGiftStateAsync(session, before, group);
                await SendAsync(session, 27, 41, Integers(group, PullAddUpGiftHelper.Index(param)));
            }
            // 「赞助」档5 原包重传只刷新状态，不重复发奖。
            if (SponsorGiftHelper.IsDirect(type, param))
            {
                await SendAsync(session, 27, 40, SponsorGiftHelper.StateBody(before, config));
                await SendAsync(session, 27, 41, Integers(SponsorGiftHelper.GiftType,
                    SponsorGiftHelper.DirectIndex));
            }
            // 五域豪礼买完必须重推 67/4，FiveRegionGiftWin 按 cc.giftLimit>0 切成已购买并自关窗口。
            if (FiveRegionGiftHelper.IsProduct(type, param))
                await SendFiveRegionPlayerInfoAsync(session, before);
            // 天地法身礼包买完重推 27/40，CelestialDharmakayaGiftWin 据 boughtStateById(1) 隐藏购买按钮。
            if (DharmakayaGiftHelper.IsProduct(type, param))
                await SendAsync(session, 27, 40, DharmakayaGiftHelper.StateBody(before, config));
            // 帝器觉醒礼包买完重推 27/40，DiqiAwakeGiftPanel 才会把该档切成已购买。
            if (DiqiAwakeGiftHelper.IsProduct(type, param))
                await SendAsync(session, 27, 40, DiqiAwakeGiftHelper.StateBody(before, config));
            // 直购礼包6原包重传同样刷新 S25/7，避免面板停在旧次数上。
            if (DirectGiftHelper.IsProduct(config, type, param, payId))
                await SendActivityAsync(session, before, DirectGiftHelper.Id);
            // 开服特惠/直购礼包(活动1/7)原包重传只刷新次数，不重复发奖。
            if (OpeningSpecialGiftHelper.IsProduct(type, param))
                await SendActivityAsync(session, before, OpeningSpecialGiftHelper.Activity(param));
            // 试炼令礼包1501/2416原包重传只刷新 S25/7 购买数。
            if (type == 1 && TrialTokenGiftHelper.IsSupported(param / 1000) &&
                ActivityHelper.IsOpen(before, config, param / 1000))
                await SendActivityAsync(session, before, param / 1000);
            return;
        }
        if (Environment.TickCount64 > intent.ExpiresAt)
        {
            rechargePurchaseIntents.Remove(session);
            throw new GameplayException("购买确认已过期，请重新选择商品。");
        }
        RoleInfo role = await CommitGameplayAsync(session, candidate =>
            RechargePurchaseHelper.Buy(candidate, config, intent.Product, itemId, intent.Key, intent.Sequence));
        // 终身无忧(363)/征服异界(386)购买后立刻下发 S27/73，面板才能立即显示已购与终身任务进度。
        if (LifeCardHelper.CardType(config, payId) is 1 or 2)
            await SendLifeCardStateAsync(session, role);
        if (type == 24)
            await SendFiveElementsGiftStateAsync(session, role);
        // 星域特权投资(1930)买完重推S25/7，四档面板才会把该档切成已购并放出逐日领奖。
        if (type == 1 && param is >= 1930000 and <= 1930004 &&
            StarryInvestmentHelper.Open(role, config))
            await SendActivityAsync(session, role, StarryInvestmentHelper.Id);
        // 武神特权投资(1810)买完同样重推 S25/7，四档面板才会切已购并放出五天奖励。
        if (type == 1 && param is >= 1810001 and <= 1810004 &&
            WushenInvestmentHelper.Open(role, config))
            await SendActivityAsync(session, role, WushenInvestmentHelper.Id);
        if (type == 38)
            await SendMainlandInvestmentAsync(session, role, intent.Product.Index);
        // 战令购买成功必须立刻重推 S9/82，面板才会从“未激活”切成高级/至尊档位。
        if (type == CrossBattlePassHelper.RechargeType)
            await SendCrossBattlePassStateAsync(session, role);
        // 统帅令/国战战令至尊(type37)买完立刻重推S9/83：客户端只以supremeMark非空判定isBuySupreme，
        // 不重推则面板仍显示“328元开通统帅令”，已购事实看不到。
        if (CountryWarPassHelper.IsSupremeProduct(config, type, param, payId))
            await SendCountryWarPassStateAsync(session, role);
        // 十倍充值买完必须重推 S27/79，面板才会把该档切成已完成并隐藏购买按钮。
        if (TenfoldRechargeHelper.IsProduct(type, param))
            await SendAsync(session, 27, TenfoldRechargeHelper.AwardMessage,
                Integers(TenfoldRechargeHelper.AwardMark(role)));
        // 荒古特惠礼包买完必须重推 82/8，面板才会把该档位切到“限购 0/1”的售罄态。
        if (HolyEquipShopHelper.IsProduct(type, param))
            await SendAsync(session, HolyEquipDrawHelper.SystemId, 8,
                HolyEquipShopHelper.ShopBody(role, config));
        // 渡劫秘典(商店37)与飞升符文礼包(商店42)买完重推对应商店列表，
        // 面板才会把该档位标成已购买并刷新每日额度。
        if (ThunderCalamityGiftHelper.IsProduct(config, type, param))
            await SendLimitShopListAsync(session, role, param / 1000);
        if (DragonPrivilegeGiftHelper.IsProduct(type, param))
        {
            // 购买后立刻下发真实购买态，礼包窗口才会从「xx元购买」切成已购并隐藏按钮。
            int group = DragonPrivilegeGiftHelper.Group(param);
            await SendAsync(session, 27, 40, DragonPrivilegeGiftHelper.StateBody(role, config, group));
            await SendAsync(session, 27, 41, Integers(group, DragonPrivilegeGiftHelper.Index));
        }
        if (SwordSoulGiftHelper.IsProduct(type, param))
        {
            await SendSwordSoulGiftStateAsync(session, role);
            await SendAsync(session, 27, 41, Integers(SwordSoulGiftHelper.GiftType, SwordSoulGiftHelper.Index(param)));
        }
        if (WelfareGiftHelper.IsProduct(type, param))
            await SendWelfareGiftStateAsync(session, role);
        if (DevilBodyGiftHelper.IsProduct(type, param))
        {
            await SendDevilBodyGiftStateAsync(session, role);
            await SendAsync(session, 27, 41, Integers(DevilBodyGiftHelper.GiftType, DevilBodyGiftHelper.Index));
        }
        if (BingDaoGiftHelper.IsProduct(type, param))
        {
            await SendBingDaoGiftStateAsync(session, role);
            await SendAsync(session, 27, 41, Integers(BingDaoGiftHelper.GiftType, BingDaoGiftHelper.Index(param)));
        }
        // 智能辅助购买后必须重发80/168，客户端据 actCnt/renewCnt 切换为“绑定剩余时间”。
        if (AiAssistHelper.IsProduct(type, param))
            await SendAiAssistInfoAsync(session);
        if (HolySoulPossessionGiftHelper.IsProduct(type, param))
        {
            // 购买后立刻下发真实buyMap/getMap，后续档位preLimit才能由客户端判定成立。
            await SendHolySoulPossessionGiftStateAsync(session, role);
            await SendAsync(session, 27, 41, Integers(HolySoulPossessionGiftHelper.GiftType,
                HolySoulPossessionGiftHelper.Index(param)));
        }
        if (GodWordKingGiftHelper.IsProduct(type, param))
        {
            await SendGodWordKingGiftStateAsync(session, role);
            await SendAsync(session, 27, 41, Integers(GodWordKingGiftHelper.GiftType,
                GodWordKingGiftHelper.Index));
        }
        // 「赞助」档5 直购到账后重推 27/40，面板第5档才会从"328元购买"切成已领取。
        if (SponsorGiftHelper.IsDirect(type, param))
        {
            await SendAsync(session, 27, 40, SponsorGiftHelper.StateBody(role, config));
            await SendAsync(session, 27, 41, Integers(SponsorGiftHelper.GiftType, SponsorGiftHelper.DirectIndex));
        }
        if (PullAddUpGiftHelper.IsProduct(type, param))
        {
            // 契约/武王/亿倍返利购买后立刻下发AddUp购买态，窗口确认按钮才会生效。
            int group = PullAddUpGiftHelper.Group(param);
            await SendPullAddUpGiftStateAsync(session, role, group);
            await SendAsync(session, 27, 41, Integers(group, PullAddUpGiftHelper.Index(param)));
            // 武王好礼(组61)即周易占卜重置礼包：购买已把占卜切到新一轮，必须同步下发
            // S129/10，否则面板仍显示抽满的旧轮，表现为"已购买却不进入下一轮"。
            if (group == 61)
                await SendZyDivinationStateAsync(session, role);
        }
        // 五域豪礼购买后立刻下发 67/4（giftLimit 字段即购买态），面板才会立即显示已购买。
        if (FiveRegionGiftHelper.IsProduct(type, param))
            await SendFiveRegionPlayerInfoAsync(session, role);
        // 天地法身礼包购买后立刻下发 27/40（boughtMap），法身礼包面板才会切成已购买。
        if (DharmakayaGiftHelper.IsProduct(type, param))
        {
            await SendAsync(session, 27, 40, DharmakayaGiftHelper.StateBody(role, config));
            // 礼包同时把狂雷帝尊激活到一星，客户端 faShenMap 要重发 145/1 才不会显示“未激活”。
            await SendCelestialDharmakayaAsync(session, role);
        }
        // 帝器觉醒礼包购买后立刻下发 27/40（两档购买态），觉醒赞助面板才会切成已购买。
        if (DiqiAwakeGiftHelper.IsProduct(type, param))
            await SendAsync(session, 27, 40, DiqiAwakeGiftHelper.StateBody(role, config));
        // 直购礼包6买完立刻重推 S25/7，面板「每日限购 x/y」「终身限购 x/y」才会刷新。
        if (DirectGiftHelper.IsProduct(config, type, param, payId))
            await SendActivityAsync(session, role, DirectGiftHelper.Id);
        // 开服特惠/直购礼包(活动1/7)同理：不重推则 S25/7 里没有本档购买数，面板停在满次数。
        if (OpeningSpecialGiftHelper.IsProduct(type, param))
            await SendActivityAsync(session, role, OpeningSpecialGiftHelper.Activity(param));
        // 试炼令礼包1501黄金献礼/2416冥界献礼：充值档买完必须重推 S25/7，
        // 否则面板「每日限购 x/y」停在旧值，表现为“买了但数字不变”。
        if (type == 1 && TrialTokenGiftHelper.IsSupported(param / 1000) &&
            ActivityHelper.IsOpen(role, config, param / 1000))
            await SendActivityAsync(session, role, param / 1000);
        // 限时礼包(10)/无忧礼包(16)/特权礼包(30)买完必须重推面板状态：三条都是只有下行，
        // 不重推时面板会把刚买的档继续显示成可买（已购次数还停在旧值）。
        if (type is MiscRechargeGiftHelper.ContinuityGift or MiscRechargeGiftHelper.EasyGift
            or MiscRechargeGiftHelper.PrivilegeGift)
            await SendGiftPanelStatesAsync(session, role);
    }

    /// <summary>按原生单int查询普通充值附加礼包与飞剑降临，零号返回已接通集合。</summary>
    /// <param name="session">准确会话。</param><param name="body">AddUp类型；零表示查询已开放集合。</param>
    /// <returns>S27/40发送完成。</returns>
    private async Task QueryRechargeAddUpAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4)
            throw new InvalidDataException("礼包查询请求长度无效。");
        int type = BinaryPrimitives.ReadInt32LittleEndian(body);
        // 本地排查：确认面板是否真的拉取了某一组附加礼包状态。
        UIMessage.SendLogger($"附加礼包状态查询 type={type}");
        // 70是圣魂附体(AddUp70)，界面打开会主动查询27/40；漏加白名单会直接被业务异常拒绝。
        // 57是幸运金锤(AddUp57)，GodWordKingGiftWin.open会主动查询27/40；
        // 漏加白名单会让界面打开时先收到业务异常，再读不到dataMap[57]抛preLimitEnough。
        if (type is not (0 or 46 or 97 or 66 or 94 or 53 or 70 or GodWordKingGiftHelper.GiftType or
                DharmakayaGiftHelper.GiftType or DiqiAwakeGiftHelper.GiftType or DeepSeaGiftHelper.GiftType or
                SponsorGiftHelper.GiftType) &&
            Array.IndexOf(DragonPrivilegeGiftHelper.Groups, type) < 0 &&
            !PullAddUpGiftHelper.IsGroup(type))
            throw new GameplayException("该礼包业务尚未开放。");
        RoleInfo role = roles.Get(session);
        // 「赞助」页签：皮肤脚本 RechargeGiftPanel2Skin_code 把 ui.type 写成1，
        // RechargeRewardPanel 先读 dataMap[1] 才建列表；缺这一组时整页只剩背景图（1/1）。
        if (type is 0 or SponsorGiftHelper.GiftType)
        {
            // 档1~4 的盟主令卡按累计充值补一次；Pending 为假时不写存档。
            if (SponsorGiftHelper.Pending(role))
                role = await CommitGameplayAsync(session, candidate => SponsorGiftHelper.Sync(candidate, config));
            await SendAsync(session, 27, 40, SponsorGiftHelper.StateBody(role, config));
        }
        // 深海之馈「豪礼」页签：皮肤脚本 DeepSeaGiftPanel2Skin_code 把 ui.type 写成2，
        // 面板 setTab 直接读 dataMap[2]；缺这一组会整页空白并抛 setTab 空指针。
        if (type is 0 or DeepSeaGiftHelper.GiftType)
        {
            // 累充达标的凭证在查询时补一次；Pending 为假时不提交，避免每次登录多写一次存档。
            if (DeepSeaGiftHelper.Pending(role))
                role = await CommitGameplayAsync(session, candidate => DeepSeaGiftHelper.Sync(candidate, config));
            await SendAsync(session, 27, 40, DeepSeaGiftHelper.StateBody(role, config));
        }
        if (type is 0 or 46)
            await SendRechargeAddUp46Async(session, role);
        // 寻龙特权(76/77/78)：KillDragonPrivilegeGiftWin 打开就按 typeArr 读 dataMap[76|77|78]，
        // 缺任一组 isShow() 为假，五个特权格子既显示未激活也点不进购买列表。
        foreach (int group in DragonPrivilegeGiftHelper.Groups)
        {
            if (type is not 0 && type != group)
                continue;
            await SendAsync(session, 27, 40, DragonPrivilegeGiftHelper.StateBody(role, config, group));
        }
        if (type is 0 or 97)
        {
            if (type == 97 && !FlyingSwordCommerceHelper.ArrivalOpen(role))
                throw new GameplayException("飞剑降临尚未开放。");
            await SendFlyingSwordArrivalAsync(session, role);
        }
        if (type is 0 or 66)
            await SendSwordSoulGiftStateAsync(session, role);
        if (type is 0 or 94)
            await SendDevilBodyGiftStateAsync(session, role);
        if (type is 0 or BingDaoGiftHelper.GiftType)
            await SendBingDaoGiftStateAsync(session, role);
        if (type is 0 or HolySoulPossessionGiftHelper.GiftType)
            await SendHolySoulPossessionGiftStateAsync(session, role);
        if (type is 0 or GodWordKingGiftHelper.GiftType)
            await SendGodWordKingGiftStateAsync(session, role);
        // 天地法身「狂雷帝尊」礼包：CelestialDharmakayaGiftWin.updateView 直接读 dataMap[113]，
        // 缺失时 boughtStateById 抛错、面板永远显示可购买。
        // 但 MainIconConf[551]「至尊法身」格自身没有条件，GiftCollectionRule 的 getCurrGift
        // 只看 AddUp113 有没有下发数据；无条件下发会让新号在「终身特权」里一进服就看到
        // 至尊法身并可点购买。所以只有天地法身系统(1139)已开放时才下发这一组。
        if (type == DharmakayaGiftHelper.GiftType && !role.Game.OpenSystems.Contains(1139))
            throw new GameplayException("天地法身尚未开放，至尊法身礼包不可购买。");
        if (type is 0 or DharmakayaGiftHelper.GiftType && role.Game.OpenSystems.Contains(1139))
            await SendAsync(session, 27, 40, DharmakayaGiftHelper.StateBody(role, config));
        // 帝器「觉醒赞助」礼包：DiqiAwakeGiftPanel.doUpdateView 直接读 dataMap[103] 的两档
        // boughtStateById，缺包会让面板永远显示可购买并抛读取异常。
        if (type is 0 or DiqiAwakeGiftHelper.GiftType)
            await SendAsync(session, 27, 40, DiqiAwakeGiftHelper.StateBody(role, config));
        // 契约(54/55)、亿倍返利(59)、武王好礼(61)、军神出征(64)、天道飞升(68)、
        // 逆转天道(69)、冰渊伟力(75)、装备赞助(100)、武神·武道飞升(101)：
        // 窗口打开主动查询AddUp购买态，缺任何一组都会让面板读不到价格与已购标记。
        foreach (int group in PullAddUpGiftHelper.SupportedGroups)
            if (type is 0 || type == group)
                await SendPullAddUpGiftStateAsync(session, role, group);
    }

    /// <summary>处理普通附加礼包的灵符购买及已交付飞剑降临礼包的幂等领取确认。</summary>
    /// <param name="session">准确会话。</param><param name="body">type、id、count三个int。</param>
    /// <returns>保存及原生领取回执发送完成。</returns>
    private async Task ClaimRechargeLimitGiftAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 12)
            throw new InvalidDataException("礼包领取请求长度无效。");
        int type = BinaryPrimitives.ReadInt32LittleEndian(body);
        int index = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        int count = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(8));
        if (type == DharmakayaGiftHelper.GiftType)
        {
            // 天地法身礼包在3/19确认时已按 AddUpConfig[113][1] 发货，27/41 只核对并回原生提示。
            RoleInfo dharma = roles.Get(session);
            if (index != DharmakayaGiftHelper.Index || count != 1 ||
                !DharmakayaGiftHelper.Bought(dharma, config))
                throw new GameplayException("天地法身礼包尚未购买或领取参数无效。");
            await SendAsync(session, 27, 40, DharmakayaGiftHelper.StateBody(dharma, config));
            await SendAsync(session, 27, 41, Integers(DharmakayaGiftHelper.GiftType, index));
            return;
        }
        if (type == DiqiAwakeGiftHelper.GiftType)
        {
            // 帝器觉醒礼包在3/19确认时已按 AddUpConfig[103][档位].reward 发货，
            // 客户端买完还会走一次27/41，这里只核对购买态并回原生领取提示，不重复发奖。
            RoleInfo diqi = roles.Get(session);
            if (index is < DiqiAwakeGiftHelper.MinIndex or > DiqiAwakeGiftHelper.MaxIndex || count != 1 ||
                !DiqiAwakeGiftHelper.Bought(diqi, index))
                throw new GameplayException("帝器觉醒礼包尚未购买或领取参数无效。");
            await SendAsync(session, 27, 40, DiqiAwakeGiftHelper.StateBody(diqi, config));
            await SendAsync(session, 27, 41, Integers(DiqiAwakeGiftHelper.GiftType, index));
            return;
        }
        if (type == SwordSoulGiftHelper.GiftType)
        {
            // 剑魂礼包随27/110检查与3/19确认同步发货；27/41只回原生领取提示，不重复发奖。
            if (index is < 1 or > 9 || count != 1)
                throw new GameplayException("剑魂礼包领取参数无效。");
            await SendAsync(session, 27, 41, Integers(SwordSoulGiftHelper.GiftType, index));
            return;
        }
        if (type == DevilBodyGiftHelper.GiftType)
        {
            // 不灭之炎同剑魂：27/110检查与3/19确认时已发货，27/41只回原生领取提示。
            if (index != DevilBodyGiftHelper.Index || count != 1)
                throw new GameplayException("不灭之炎礼包领取参数无效。");
            await SendAsync(session, 27, 41, Integers(DevilBodyGiftHelper.GiftType, index));
            return;
        }
        if (type == BingDaoGiftHelper.GiftType)
        {
            // 兵道觉醒同样在3/19确认时发货，27/41只回原生领取提示，不重复发奖。
            if (index is < BingDaoGiftHelper.MinimumIndex or > BingDaoGiftHelper.MaximumIndex || count != 1)
                throw new GameplayException("兵道觉醒礼包领取参数无效。");
            await SendAsync(session, 27, 41, Integers(BingDaoGiftHelper.GiftType, index));
            return;
        }
        if (type == HolySoulPossessionGiftHelper.GiftType)
        {
            // 圣魂附体在3/19确认时已发AddUp70真实奖励并写入购买/领取事实。
            // 客户端购买成功后仍会走27/41，这里只核对档位与购买态并回原生提示，绝不重复发货。
            RoleInfo holy = roles.Get(session);
            if (index is < HolySoulPossessionGiftHelper.MinimumIndex or
                > HolySoulPossessionGiftHelper.MaximumIndex || count != 1 ||
                !HolySoulPossessionGiftHelper.Bought(holy, index))
                throw new GameplayException("圣魂附体礼包尚未购买或领取参数无效。");
            await SendHolySoulPossessionGiftStateAsync(session, holy);
            await SendAsync(session, 27, 41, Integers(HolySoulPossessionGiftHelper.GiftType, index));
            return;
        }
        if (PullAddUpGiftHelper.IsGroup(type))
        {
            // 军神出征/天道飞升/逆转天道/冰渊伟力/装备赞助/武神礼包都在3/19确认时
            // 已按 AddUpConfig 真表发货，27/41 只回原生领取提示，不重复发奖。
            if (index is < 1 or > 99 || count != 1)
                throw new GameplayException("直购礼包领取参数无效。");
            await SendPullAddUpGiftStateAsync(session, roles.Get(session), type);
            await SendAsync(session, 27, 41, Integers(type, index));
            return;
        }
        if (type == 97)
        {
            RoleInfo arrival = roles.Get(session);
            if (index is not (1 or 2) || count != 1 || !FlyingSwordCommerceHelper.ArrivalOpen(arrival) ||
                !FlyingSwordCommerceHelper.ArrivalBought(arrival, index) ||
                !arrival.Game.Claims.Contains($"97:get:{index}"))
                throw new GameplayException("飞剑降临礼包尚未购买。");
            // 购买时已经同候选交付，重传领取仅回权威事实，绝不再次发奖。
            await SendFlyingSwordArrivalAsync(session, arrival);
            await SendAsync(session, 27, 41, Integers(97, index));
            return;
        }
        if (type == SponsorGiftHelper.GiftType)
        {
            // 「赞助」页签：档1~4 用盟主令卡激活，档5 走 payId=311 直购确认后只回执。
            if (index is < SponsorGiftHelper.MinCostIndex or > SponsorGiftHelper.DirectIndex || count != 1)
                throw new GameplayException("赞助礼包激活参数无效。");
            RoleInfo sponsor = roles.Get(session);
            if (index == SponsorGiftHelper.DirectIndex)
            {
                if (!SponsorGiftHelper.Got(sponsor, index))
                    throw new GameplayException("该档赞助礼包尚未购买。");
                await SendAsync(session, 27, 40, SponsorGiftHelper.StateBody(sponsor, config));
                await SendAsync(session, 27, 41, Integers(SponsorGiftHelper.GiftType, index));
                return;
            }
            sponsor = await CommitGameplayAsync(session,
                candidate => SponsorGiftHelper.Activate(candidate, config, index));
            await SendAsync(session, 27, 40, SponsorGiftHelper.StateBody(sponsor, config));
            await SendAsync(session, 27, 41, Integers(SponsorGiftHelper.GiftType, index));
            return;
        }
        if (type == DeepSeaGiftHelper.GiftType)
        {
            // 「豪礼」页签激活：累计充值达标 + 持有对应深海之馈凭证 → 扣凭证发 AddUpConfig[2] 奖励。
            // 凭证由 27/40 查询时按累充额度补发，这里不重复发券，只校验并结算激活。
            if (index is < 1 or > 4 || count != 1)
                throw new GameplayException("深海之馈激活参数无效。");
            RoleInfo deep = await CommitGameplayAsync(session,
                candidate => DeepSeaGiftHelper.Activate(candidate, config, index));
            await SendAsync(session, 27, 40, DeepSeaGiftHelper.StateBody(deep, config));
            await SendAsync(session, 27, 41, Integers(DeepSeaGiftHelper.GiftType, index));
            return;
        }
        if (type != 46 || index is not (1 or 2) || count != 1)
            throw new GameplayException("该礼包业务尚未开放或领取数量无效。");
        await CommitGameplayAsync(session, candidate =>
        {
            if (!candidate.Game.Recharge.NormalLimitGifts.TryGetValue(index + 4, out RechargeLimitGiftInfo? gift) ||
                gift.Claimed || DateTimeOffset.UtcNow.ToUnixTimeSeconds() < gift.EndAtUnixSeconds)
                throw new GameplayException("该灵符礼包尚未开放或已经领取。");
            JsonElement row = RechargePurchaseHelper.Row(config, "AddUpConfig", 46)
                .GetProperty(index.ToString(CultureInfo.InvariantCulture));
            RewardHelper.Consume(candidate, config, RewardHelper.Read(row.GetProperty("cost")));
            RewardHelper.Apply(candidate, config, RechargePurchaseHelper.ReadRewards(candidate, row.GetProperty("reward")));
            gift.Claimed = true;
        });
        await SendAsync(session, 27, 41, Integers(46, index));
    }

    /// <summary>只按个人日范围领取固定免费档，领奖事实与奖励同存且不累计真充。</summary>
    /// <param name="session">准确会话。</param><param name="body">免费配置index单int。</param>
    /// <returns>候选保存和免费领取状态通知完成。</returns>
    private async Task ClaimRechargeDailyFreeAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4)
            throw new InvalidDataException("免费充值礼包请求长度无效。");
        int index = BinaryPrimitives.ReadInt32LittleEndian(body);
        RoleInfo role = roles.Get(session);
        if (role.Game.Claims.Contains(RechargeDailyFreeKey()))
        {
            await SendAsync(session, 27, 86, Integers(1));
            return;
        }
        await CommitGameplayAsync(session, candidate =>
        {
            JsonElement row = RechargePurchaseHelper.Row(config, "RechargeDailyFreeConfig", index);
            JsonElement range = row.GetProperty("openDayRange");
            int start = range[0].GetInt32(), end = range[1].GetInt32();
            int day = candidate.PersonalOpenDay;
            if (day < start || day > (end == 0 ? start : end))
                throw new GameplayException("免费充值礼包尚未开放。");
            RewardHelper.Apply(candidate, config,
                RechargePurchaseHelper.ReadRewards(candidate, row.GetProperty("rewards")));
            candidate.Game.Claims.Add(RechargeDailyFreeKey());
        });
    }

    /// <summary>真充达到配置额度时免费领取通关特权，与直购共用同一发货与去重事实。</summary>
    /// <param name="session">准确会话。</param><param name="body">RechargeWelfareGiftConfig档位单int。</param>
    /// <returns>同候选发货及状态同步完成。</returns>
    private async Task ClaimWelfareGiftAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4)
            throw new InvalidDataException("通关特权领取请求长度无效。");
        int type = BinaryPrimitives.ReadInt32LittleEndian(body);
        if (type != WelfareGiftHelper.Index)
            throw new GameplayException("通关特权档位无效。");
        JsonElement row = RechargePurchaseHelper.Row(config, "RechargeWelfareGiftConfig", type);
        // 客户端getRealRecharge()=allRmb+allRmbCard；服务端allRmb恒为0，只认已提交的游戏真充。
        if (roles.Get(session).Game.Recharge.TotalCardAmount < row.GetProperty("recharge").GetInt64())
            throw new GameplayException("真实充值额度不足，无法领取通关特权。");
        RoleInfo role = await CommitGameplayAsync(session, candidate => WelfareGiftHelper.Grant(candidate, config));
        await SendWelfareGiftStateAsync(session, role);
    }

    /// <summary>同步RechargeWelfareGiftConfig全部档位的购买次数，供无限传送及地图条件显示。</summary>
    /// <param name="session">当前会话。</param><param name="role">已提交角色。</param>
    /// <returns>S27/97全量与S27/96单条状态发送完成。</returns>
    private async Task SendWelfareGiftStateAsync(ClientSession session, RoleInfo role)
    {
        (int Type, int OpenedAt, int Count)[] states = WelfareGiftHelper.State(role, config);
        using (GameByteWriter all = new())
        {
            all.Int(states.Length);
            foreach ((int type, int openedAt, int count) in states)
            {
                all.Int(type);
                all.Int(openedAt);
                all.Int(count);
            }
            await SendAsync(session, 27, 97, all.ToArray());
        }
        foreach ((int type, int openedAt, int count) in states)
            await SendAsync(session, 27, 96, Integers(type, openedAt, count));
    }

    /// <summary>显式关闭尚未开发的代币充值旁路，避免其被误认为已经接通的黄金直购。</summary>
    /// <param name="session">准确会话。</param><param name="body">原生四int请求。</param>
    /// <returns>业务异常由统一分发器转换成消息提示。</returns>
    private static Task RejectTokenRechargeAsync(ClientSession session, byte[] body)
    {
        _ = session;
        if (body.Length != 16)
            throw new InvalidDataException("代币充值请求长度无效。");
        throw new GameplayException("代币充值尚未开放。");
    }

    /// <summary>生成上海业务日的免费档领取键，不把离线自然日补作领取。</summary>
    /// <returns>本日唯一领取键。</returns>
    private static string RechargeDailyFreeKey() => "recharge:daily-free:" +
        DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8)).ToString("yyyyMMdd", CultureInfo.InvariantCulture);

    /// <summary>按原生二进制与Protobuf布局同步普通、黄金和限时充值状态。</summary>
    /// <param name="session">当前准确会话。</param><param name="role">已提交角色。</param>
    /// <returns>27/8、27/99、27/65、27/40和27/86发送完成。</returns>
    private async Task SendRechargePurchaseStateAsync(ClientSession session, RoleInfo role)
    {
        int normal = role.Game.Recharge.NormalFirstPurchases.Aggregate(0, (mask, index) => mask | (1 << index));
        int gold = role.Game.Recharge.GoldFirstPurchases.Aggregate(0, (mask, index) => mask | (1 << index));
        await SendAsync(session, 27, 8, Integers(normal, 0));
        // 十倍充值面板(TenfoldRechargeCC.initTenfold)只读 S27/79 的位图，缺失时八档全都显示可购买。
        await SendAsync(session, 27, TenfoldRechargeHelper.AwardMessage, Integers(TenfoldRechargeHelper.AwardMark(role)));
        await SendAsync(session, 27, 99, new GoldRechargeInfoResponse
        {
            HistoryMark = gold, ResetMark = gold, OpenTime = role.CreatedAt
        }.ToByteArray());
        using GameByteWriter limits = new();
        limits.Int(role.Game.Recharge.NormalLimitGifts.Count);
        foreach (var pair in role.Game.Recharge.NormalLimitGifts.OrderBy(pair => pair.Key))
        {
            limits.Int(pair.Key);
            limits.Int(checked((int)pair.Value.EndAtUnixSeconds));
            limits.Int(pair.Value.Claimed ? 1 : 0);
        }
        await SendAsync(session, 27, 65, limits.ToArray());
        await SendRechargeAddUp46Async(session, role);
        await SendFlyingSwordArrivalAsync(session, role);
        await SendAsync(session, 27, 86, Integers(role.Game.Claims.Contains(RechargeDailyFreeKey()) ? 1 : 0));
        // 通关特权礼包是全档状态，登录与充值额度变化后必须同步，客户端welfareGiftMap才认已购买。
        await SendWelfareGiftStateAsync(session, role);
        // 烈焰魔躯面板的DevilBodyCC.isBuyGift读取该礼包购买态，登录后必须下发。
        await SendDevilBodyGiftStateAsync(session, role);
        // 风云兵道礼包面板按AddUp53读取已购买档位，缺失时四档恒显示可购买。
        await SendBingDaoGiftStateAsync(session, role);
        // 圣魂附体礼包界面(HolySoulPossessionGiftWin.open)直接读 dataMap[70].buyMap，
        // 缺失该类型会在打开界面时抛 Cannot read properties of undefined。下发空状态保证可打开。
        await SendHolySoulPossessionGiftStateAsync(session, role);
        // 幸运金锤礼包(GodWordKingGiftWin.updateView)直接读 dataMap[57].preLimitEnough，
        // 缺失该类型会在打开界面时抛 Cannot read properties of undefined。
        await SendGodWordKingGiftStateAsync(session, role);
        // 契约(54/55)、亿倍返利(59)、武王好礼(61)直购礼包登录后补购买态，
        // 缺失时窗口读 dataMap[组号] 抛 undefined，表现为无法购买。
        foreach (int group in new[] { 54, 55, 59, 61 })
            await SendPullAddUpGiftStateAsync(session, role, group);
    }

    /// <summary>只同步已经接通的AddUp46领取位，其余未实现礼包不伪造可购买状态。</summary>
    /// <param name="session">准确会话。</param><param name="role">已提交角色。</param>
    /// <returns>原生RechargeRewardData正文发送完成。</returns>
    private Task SendRechargeAddUp46Async(ClientSession session, RoleInfo role)
    {
        int[] claimed = role.Game.Recharge.NormalLimitGifts.Where(pair => pair.Value.Claimed)
            .Select(pair => pair.Key - 4).Order().ToArray();
        using GameByteWriter writer = new();
        // RechargeRewardData固定七int头，其后依次为购买、领取、购买时间三种独立字典。
        writer.Int(46); writer.Int(0); writer.Int(0); writer.Int(0); writer.Int(0); writer.Int(0); writer.Int(0);
        writer.Int(claimed.Length);
        foreach (int index in claimed) { writer.Int(index); writer.Int(1); }
        writer.Int(0);
        return SendAsync(session, 27, 40, writer.ToArray());
    }

    /// <summary>同步不灭之炎礼包单档购买状态，供DevilBodyGiftWin与DevilBodyCC.isBuyGift使用。</summary>
    /// <param name="session">当前会话。</param><param name="role">权威角色。</param>
    /// <returns>原生RechargeRewardData正文发送完成。</returns>
    private Task SendDevilBodyGiftStateAsync(ClientSession session, RoleInfo role)
    {
        using GameByteWriter writer = new();
        // 七int头：type、recharge、time、startTime、endTime、freeStatus、购买字典长度。
        writer.Int(DevilBodyGiftHelper.GiftType);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        bool bought = DevilBodyGiftHelper.Bought(role);
        writer.Int(bought ? 1 : 0);
        if (bought) { writer.Int(DevilBodyGiftHelper.Index); writer.Int(1); }
        writer.Int(0); // 领取字典
        writer.Int(0); // 购买时间字典
        return SendAsync(session, 27, 40, writer.ToArray());
    }

    /// <summary>同步剑魂礼包九阶购买状态，供SilenceSoulGiftWin显示已购买/下一阶。</summary>
    /// <param name="session">准确会话。</param><param name="role">权威角色。</param>
    /// <returns>原生RechargeRewardData正文发送完成。</returns>
    private Task SendSwordSoulGiftStateAsync(ClientSession session, RoleInfo role)
    {
        using GameByteWriter writer = new();
        // 七int头：type、recharge、time、startTime、endTime、freeStatus、购买字典长度。
        writer.Int(SwordSoulGiftHelper.GiftType);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        (int Index, bool Bought)[] states = SwordSoulGiftHelper.State(role, config)
            .Where(state => state.Bought).ToArray();
        writer.Int(states.Length);
        foreach ((int index, _) in states) { writer.Int(index); writer.Int(1); }
        writer.Int(0); // 领取字典
        writer.Int(0); // 购买时间字典
        return SendAsync(session, 27, 40, writer.ToArray());
    }

    /// <summary>
    /// 同步圣魂附体礼包(AddUp70)的真实购买与领取状态。
    /// 客户端 HolySoulPossessionGiftWin.open 直接读 dataMap[70].buyMap，
    /// 后置档位的 preLimitEnough 又读取 gotStateById，因此buyMap/getMap都必须下发；
    /// 只下发空状态会让第一档可买但后续档位永远锁定。
    /// </summary>
    /// <param name="session">当前会话。</param><param name="role">权威角色。</param>
    /// <returns>原生RechargeRewardData正文发送完成。</returns>
    private Task SendHolySoulPossessionGiftStateAsync(ClientSession session, RoleInfo role)
    {
        using GameByteWriter writer = new();
        // 七int头：type、recharge、time、startTime、endTime、freeStatus、购买字典长度。
        writer.Int(HolySoulPossessionGiftHelper.GiftType);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        (int Index, bool Bought)[] states = HolySoulPossessionGiftHelper.State(role, config)
            .Where(state => state.Bought).ToArray();
        writer.Int(states.Length);
        foreach ((int index, _) in states) { writer.Int(index); writer.Int(1); }
        // 购买时已经通过AddUp70发出全部奖励，getMap与buyMap保持同构，
        // 让preLimitEnough能看到上一档已完成并开放下一档。
        writer.Int(states.Length);
        foreach ((int index, _) in states) { writer.Int(index); writer.Int(1); }
        writer.Int(0); // 购买时间字典：客户端只判断布尔状态
        return SendAsync(session, 27, 40, writer.ToArray());
    }

    /// <summary>同步幸运金锤礼包购买状态，供 GodWordKingGiftWin 显示可购买/已购买。</summary>
    /// <param name="session">准确会话。</param><param name="role">权威角色。</param>
    /// <returns>原生RechargeRewardData正文发送完成。</returns>
    private Task SendGodWordKingGiftStateAsync(ClientSession session, RoleInfo role)
    {
        using GameByteWriter writer = new();
        // 七int头：type、recharge、time、startTime、endTime、freeStatus、购买字典长度。
        writer.Int(GodWordKingGiftHelper.GiftType);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        bool bought = GodWordKingGiftHelper.Bought(role);
        writer.Int(bought ? 1 : 0);
        if (bought) { writer.Int(GodWordKingGiftHelper.Index); writer.Int(1); }
        writer.Int(0); // 领取字典
        writer.Int(0); // 购买时间字典
        return SendAsync(session, 27, 40, writer.ToArray());
    }

    /// <summary>同步契约/武王/亿倍返利 AddUp 直购礼包购买态，供对应礼包窗口显示可购买/已购买。</summary>
    private Task SendPullAddUpGiftStateAsync(ClientSession session, RoleInfo role, int group)
    {
        using GameByteWriter writer = new();
        // 七int头与AddUp57/94同构：type、recharge、time、startTime、endTime、freeStatus、购买字典长度。
        writer.Int(group);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        // 组50(法象赞助)与组100(装备赞助)都是两档二选一：原来只写档位1，
        // 买328(档2)时 buyMap 里没有2，EquSponsorshipGiftPanel.doUpdateView 的
        // boughtStateById(1)||boughtStateById(2) 仍为假，表现为"买完按钮不消失、还能再点"。
        (int Index, bool Bought)[] states = PullAddUpGiftHelper.State(role, config, group)
            .Where(state => state.Bought).ToArray();
        writer.Int(states.Length);
        foreach ((int index, _) in states) { writer.Int(index); writer.Int(1); }
        // 购买即发货，getMap 与 buyMap 同构，preLimitEnough 才能看到该档已完成。
        writer.Int(states.Length);
        foreach ((int index, _) in states) { writer.Int(index); writer.Int(1); }
        writer.Int(0); // 购买时间字典
        return SendAsync(session, 27, 40, writer.ToArray());
    }

    /// <summary>同步兵道觉醒四档购买状态，供风云兵道礼包面板显示可购买档位。</summary>
    /// <param name="session">准确会话。</param><param name="role">权威角色。</param>
    /// <returns>原生RechargeRewardData正文发送完成。</returns>
    private Task SendBingDaoGiftStateAsync(ClientSession session, RoleInfo role)
    {
        using GameByteWriter writer = new();
        // 七int头与AddUp66/94同构：type、recharge、time、startTime、endTime、freeStatus、购买字典长度。
        writer.Int(BingDaoGiftHelper.GiftType);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        (int Index, bool Bought)[] states = BingDaoGiftHelper.State(role, config)
            .Where(state => state.Bought).ToArray();
        writer.Int(states.Length);
        foreach ((int index, _) in states) { writer.Int(index); writer.Int(1); }
        writer.Int(0); // 领取字典
        writer.Int(0); // 购买时间字典
        return SendAsync(session, 27, 40, writer.ToArray());
    }
}
