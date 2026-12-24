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
            // 本地内购模式不校验也不扣除抵扣道具，意图只记录准确商品、一次性去重键与120秒有效期。
            intent = new RechargePurchaseIntent(product, 0, Guid.NewGuid().ToString("N"),
                role.Game.Recharge.PurchaseSequence, Environment.TickCount64 + 120_000);
        }
        catch (GameplayException)
        {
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
        _ = itemId;
        if (!rechargePurchaseIntents.TryGetValue(session, out RechargePurchaseIntent? intent) ||
            intent.Product.PayId != payId || intent.Product.Param != param || intent.Product.Type != type)
            throw new GameplayException("购买确认无效，请重新选择商品。");
        RoleInfo before = roles.Get(session);
        // 成功后的原包重传即使余额已变化，也不能再次扣款或以新的随机结果发货。
        if (before.Game.Recharge.LastPurchaseKey == intent.Key)
        {
            await SendRechargeStateAsync(session, before);
            // 特权礼包已购但 S27/100 丢失时，幂等重传仅重发权威状态，不再次发奖。
            if (type == RechargePurchaseHelper.PrivilegeGiftRechargeType)
                await SendPrivilegeGiftStateAsync(session, before);
            // 智能辅助礼包（RechargeType=12，param=1e4*48+1 普通/1e4*118+1 支付宝）幂等重传仅重发 S168。
            if (type == RechargePurchaseHelper.AddUpRechargeType && AIAssistHelper.IsAddUpType(param / 10000))
                await SendAIAssistInfoAsync(session, before);
            if (type == 24)
                await SendFiveElementsGiftStateAsync(session, before);
            if (type == 38)
                await SendMainlandInvestmentAsync(session, before, intent.Product.Index);
            else if (type == 1 && param is >= 578001 and <= 578004 &&
                FlyingSwordCommerceHelper.InvestmentOpen(before, config))
                await SendActivityAsync(session, before, 578);
            else if (type == 1 && DailyGiftPurchaseHelper.IsSupported(config, param / 1000) &&
                ActivityHelper.IsOpen(before, config, param / 1000))
                await SendActivityAsync(session, before, param / 1000);
            else if (type == 1 && PrivilegeSpecialHelper.IsSupported(param / 1000) &&
                ActivityHelper.IsOpen(before, config, param / 1000))
                await SendActivityAsync(session, before, param / 1000);
            else if (type == 1 && (Type65Helper.IsSupported(param / 1000) || Type2DailyPurchaseHelper.IsSupported(param / 1000) ||
                Type2DirectPurchaseHelper.IsSupported(param / 1000)) &&
                ActivityHelper.IsOpen(before, config, param / 1000))
                await SendActivityAsync(session, before, param / 1000);
            else if (type == 1 && Type8ReturnHelper.IsSupported(param / 1000) &&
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
        if (type == RechargePurchaseHelper.PrivilegeGiftRechargeType)
            await SendPrivilegeGiftStateAsync(session, role);
        if (type == RechargePurchaseHelper.AddUpRechargeType && AIAssistHelper.IsAddUpType(param / 10000))
            await SendAIAssistInfoAsync(session, role);
        if (type == 24)
            await SendFiveElementsGiftStateAsync(session, role);
        if (type == 38)
            await SendMainlandInvestmentAsync(session, role, intent.Product.Index);
        if (type == 1 && (Type65Helper.IsSupported(param / 1000) || Type2DailyPurchaseHelper.IsSupported(param / 1000) ||
            Type2DirectPurchaseHelper.IsSupported(param / 1000)) &&
            ActivityHelper.IsOpen(role, config, param / 1000))
            await SendActivityAsync(session, role, param / 1000);
        if (type == 1 && PrivilegeSpecialHelper.IsSupported(param / 1000) &&
            ActivityHelper.IsOpen(role, config, param / 1000))
            await SendActivityAsync(session, role, param / 1000);
        if (type == 1 && Type8ReturnHelper.IsSupported(param / 1000) &&
            ActivityHelper.IsOpen(role, config, param / 1000))
            await SendActivityAsync(session, role, param / 1000);
    }

    /// <summary>按原生单int查询普通充值附加礼包、超值特惠礼包与飞剑降临，零号返回已接通集合。</summary>
    /// <param name="session">准确会话。</param><param name="body">AddUp类型；零表示查询已开放集合。</param>
    /// <returns>S27/40发送完成。</returns>
    private async Task QueryRechargeAddUpAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4)
            throw new InvalidDataException("礼包查询请求长度无效。");
        int type = BinaryPrimitives.ReadInt32LittleEndian(body);
        int superType = RechargePurchaseHelper.SuperSpecialOfferType(config);
        if (type is not (0 or 46 or 97) && type != superType)
            throw new GameplayException("该礼包业务尚未开放。");
        RoleInfo role = roles.Get(session);
        if (type is 0 or 46)
            await SendRechargeAddUp46Async(session, role);
        if (type == 0 || type == superType)
            await SendRechargeAddUpSuperAsync(session, role);
        if (type is 0 or 97)
        {
            if (type == 97 && !FlyingSwordCommerceHelper.ArrivalOpen(role))
                throw new GameplayException("飞剑降临尚未开放。");
            await SendFlyingSwordArrivalAsync(session, role);
        }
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
        int superType = RechargePurchaseHelper.SuperSpecialOfferType(config);
        if (type == superType)
        {
            // 1460超值特惠/限时首充：购买时已同候选交付，重传领取只回权威状态与原生回执。
            if (index <= 0 || count != 1 ||
                !config.Table("AddUpConfig").TryGetProperty(type.ToString(CultureInfo.InvariantCulture),
                    out JsonElement superGifts) || !superGifts.TryGetProperty(
                    index.ToString(CultureInfo.InvariantCulture), out JsonElement superGift))
                throw new GameplayException("限时首充礼包编号或领取数量无效。");
            RoleInfo current = roles.Get(session);
            bool purchased = current.Game.Recharge.AddUpBought.TryGetValue(type, out HashSet<int>? purchasedIds) &&
                purchasedIds.Contains(index);
            if (!purchased)
                throw new GameplayException("限时首充礼包尚未购买。");
            bool delivered = current.Game.Recharge.AddUpClaimed.TryGetValue(type, out HashSet<int>? claimedIds) &&
                claimedIds.Contains(index);
            if (!delivered)
            {
                await CommitGameplayAsync(session, candidate =>
                {
                    RewardHelper.Apply(candidate, config,
                        RechargePurchaseHelper.ReadRewards(candidate, superGift.GetProperty("reward")));
                    if (!candidate.Game.Recharge.AddUpClaimed.TryGetValue(type, out HashSet<int>? ids))
                        candidate.Game.Recharge.AddUpClaimed[type] = ids = [];
                    ids.Add(index);
                });
                current = roles.Get(session);
            }
            await SendRechargeAddUpSuperAsync(session, current);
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
        await SendRechargeAddUpSuperAsync(session, role);
        await SendTenfoldRechargeAsync(session, role);
        await SendTokenRechargeStateAsync(session, role);
        await SendFlyingSwordArrivalAsync(session, role);
        await SendAsync(session, 27, 86, Integers(role.Game.Claims.Contains(RechargeDailyFreeKey()) ? 1 : 0));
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

    /// <summary>同步超值特惠（1460限时首充）礼包的购买与交付事实，结构同原生RechargeRewardData。</summary>
    /// <param name="session">准确会话。</param><param name="role">已提交角色。</param>
    /// <returns>原生RechargeRewardData正文发送完成的任务。</returns>
    private Task SendRechargeAddUpSuperAsync(ClientSession session, RoleInfo role)
    {
        int type = RechargePurchaseHelper.SuperSpecialOfferType(config);
        int[] bought = role.Game.Recharge.AddUpBought.TryGetValue(type, out HashSet<int>? boughtIds)
            ? boughtIds.Order().ToArray() : [];
        int[] claimed = role.Game.Recharge.AddUpClaimed.TryGetValue(type, out HashSet<int>? claimedIds)
            ? claimedIds.Order().ToArray() : [];
        using GameByteWriter writer = new();
        // RechargeRewardData固定七int头：type、recharge、time、startTime、endTime、freeStatus、buyCount。
        // 永久开放（endTime=0）时客户端isOpen直接返回true；倒计时由AddUpConfig的countDown在客户端本地计算。
        writer.Int(type); writer.Int(0); writer.Int(0); writer.Int(0); writer.Int(0); writer.Int(0);
        writer.Int(bought.Length);
        foreach (int id in bought) { writer.Int(id); writer.Int(1); }
        writer.Int(claimed.Length);
        foreach (int id in claimed) { writer.Int(id); writer.Int(1); }
        writer.Int(0);
        return SendAsync(session, 27, 40, writer.ToArray());
    }

    /// <summary>同步十倍充值已完成档位位图（S27/79），客户端getBit按1&lt;&lt;id读取。</summary>
    /// <param name="session">准确会话。</param><param name="role">已提交角色。</param>
    /// <returns>单int位图发送完成的任务。</returns>
    private Task SendTenfoldRechargeAsync(ClientSession session, RoleInfo role)
    {
        int mask = role.Game.Recharge.TenfoldRechargeIds.Aggregate(0, (current, id) => current | (1 << id));
        return SendAsync(session, 27, 79, Integers(mask));
    }

    /// <summary>同步充值仙玉累计与首购标记（S27/106与S27/107），不替客户端伪造外付统计。</summary>
    /// <param name="session">准确会话。</param><param name="role">已提交角色。</param>
    /// <returns>两条原生状态发送完成的任务。</returns>
    private async Task SendTokenRechargeStateAsync(ClientSession session, RoleInfo role)
    {
        int mask = role.Game.Recharge.TokenFirstPurchases.Aggregate(0, (current, id) => current | (1 << id));
        int totalTokenRc = checked((int)Math.Min(role.Game.Recharge.TotalCardAmount / 1000, int.MaxValue));
        using GameByteWriter info = new();
        // postTokenReChargeInfo读取三个int，仅e[2]作为totalTokenRc展示累计充值仙玉元数。
        info.Int(0); info.Int(0); info.Int(totalTokenRc);
        await SendAsync(session, 27, 106, info.ToArray());
        using GameByteWriter update = new();
        // postTokenReChargeUpdate读取两个int（第二个为getBit位图）与一个double开启时间。
        update.Int(0); update.Int(mask); update.Double(0);
        await SendAsync(session, 27, 107, update.ToArray());
    }
}
