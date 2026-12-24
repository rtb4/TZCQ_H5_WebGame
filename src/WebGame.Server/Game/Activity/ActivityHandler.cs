using System.Buffers.Binary;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>绑定活动25号系统的已恢复自定义二进制协议及角色周期状态。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>注册通用活动信息、目标领奖、灵符兑换及七日登录的独立协议入口。</summary>
    private void RegisterActivityHandlers()
    {
        RegisterBinary(25, 7, HandleActivityInfoAsync);
        RegisterBinary(25, 39, CheckFlyingSwordInvestmentAsync);
        RegisterBinary(25, 2, HandleActivityTargetRewardAsync);
        RegisterBinary(25, 121, HandleOpenServerExchangeAsync);
        RegisterBinary(25, 131, HandleFortuneSignRefreshAsync);
        RegisterBinary(25, 132, HandleFortuneSignSelectAsync);
        RegisterBinary(25, 123, HandleActivityDayRewardAsync);
        RegisterBinary(25, 124, HandleActivityFinalRewardAsync);
        RegisterBinary(25, 125, HandleWagesDrawAsync);
        RegisterBinary(25, 140, HandleJoyfulDonationAsync);
        RegisterBinary(25, Type69Helper.PushMessage, HandleType69PushAsync);
        RegisterBinary(25, Type66Helper.TurnMessage, HandleType66TurnAsync);
        RegisterBinary(25, 128, HandleActivityScoreQueryAsync);
        RegisterMiscActivityHandlers();
        RegisterDailyLimitActivityHandlers();
    }

    /// <summary>处理C25/128土豪排行活动分数查询：活动号int。</summary>
    /// <param name="session">当前连接。</param><param name="body">四字节活动号。</param>
    /// <returns>活动分数响应发送完成。</returns>
    private async Task HandleActivityScoreQueryAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4)
            throw new InvalidDataException("活动分数请求长度无效。");
        int id = BinaryPrimitives.ReadInt32LittleEndian(body);
        if (id != 11)
            throw new GameplayException("活动分数查询编号无效。");
        RoleInfo role = roles.Get(session);
        if (!ActivityHelper.IsOpen(role, config, id))
            throw new GameplayException("该活动尚未开放。");
        using GameByteWriter writer = new();
        writer.Int(id);
        writer.Int(0);
        await SendAsync(session, 25, 128, writer.ToArray());
    }

    /// <summary>处理C25/140庆典献礼捐赠：活动号int + 捐赠礼盒数量int。</summary>
    /// <param name="session">当前连接。</param><param name="body">八字节活动号与数量。</param>
    /// <returns>捐赠提交并同步活动状态完成。</returns>
    private async Task HandleJoyfulDonationAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 8)
            throw new InvalidDataException("庆典献礼捐赠请求长度无效。");
        int id = BinaryPrimitives.ReadInt32LittleEndian(body);
        int count = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        RoleInfo role = await CommitGameplayAsync(session, candidate =>
            JoyfulDonationHelper.Donate(candidate, config, id, count));
        if (id == JoyfulDonationHelper.DonationId)
        {
            await SendActivityAsync(session, role, JoyfulDonationHelper.DonationId);
            await SendActivityAsync(session, role, JoyfulDonationHelper.ProgressId);
        }
    }

    /// <summary>接收C25/7并发送该活动配置对应的完整状态。</summary>
    /// <param name="session">当前连接。</param><param name="body">四字节活动编号。</param>
    /// <returns>活动状态发送完成。</returns>
    private async Task HandleActivityInfoAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4)
            throw new InvalidDataException("活动信息请求参数长度无效。");
        int id = BinaryPrimitives.ReadInt32LittleEndian(body);
        RoleInfo role = roles.Get(session);
        if (!ActivityHelper.IsOpen(role, config, id))
            throw new GameplayException("该活动尚未开放。");
        await SendActivityAsync(session, role, id);
    }

    /// <summary>分别处理各活动真实领奖布局，悬赏零号总奖不套用type7参数。</summary>
    /// <param name="session">当前连接。</param><param name="body">C25/2按活动类型编码的正文。</param>
    /// <returns>奖励保存并同步完成。</returns>
    private async Task HandleActivityTargetRewardAsync(ClientSession session, byte[] body)
    {
        if (body.Length < 6)
            throw new InvalidDataException("活动目标领奖参数长度无效。");
        int id = BinaryPrimitives.ReadInt32LittleEndian(body);
        // type5、73与889各自验证真实布局，不能套用type7的十二字节领奖参数。
        if (RedPacketActivityHelper.IsSupported(id))
        {
            await HandleRedPacketActivityRewardAsync(session, body);
            return;
        }
        if (id == FortuneSignHelper.ActivityId)
        {
            if (body.Length != 6)
                throw new InvalidDataException("财神日签抽奖正文长度无效。");
            if (!ActivityHelper.IsOpen(roles.Get(session), config, id))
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
            drawResult.Int(FortuneSignHelper.ActivityId);
            drawResult.Int(resultIndexes.Length);
            foreach (int resultIndex in resultIndexes)
                drawResult.Int(resultIndex);
            await SendAsync(session, 25, 133, drawResult.ToArray());
            await SendActivityAsync(session, drawn, id);
            return;
        }
        // 钜惠工资41（type63）：OSATarget63Panel.getAward → iActivity.sendReward(41,0) → C25/2{int 41, short 0}；
        // 五档全部领取后按拼接数字×10000 发放元宝，回执 S25/2 仅 bool+活动号（ActivityBaseData.update 无额外读取）并重推 S25/7。
        if (WagesRewardHelper.IsSupported(id))
        {
            if (body.Length != 6 || BinaryPrimitives.ReadInt16LittleEndian(body.AsSpan(4)) != 0)
            {
                UIMessage.SendLogger($"钜惠工资领奖被拒绝：角色{session.ActorId}，活动{id}，原因：钜惠工资领奖参数无效。");
                throw new GameplayException("钜惠工资领奖参数无效。");
            }
            RoleInfo wages;
            try
            {
                wages = await CommitGameplayAsync(session, candidate => WagesRewardHelper.ClaimTotal(candidate, config));
            }
            catch (GameplayException ex)
            {
                UIMessage.SendLogger($"钜惠工资领奖被拒绝：角色{session.ActorId}，活动{id}，原因：{ex.Message}");
                throw;
            }
            using GameByteWriter wagesResult = new();
            wagesResult.Byte(1);
            wagesResult.Int(id);
            await SendAsync(session, 25, 2, wagesResult.ToArray());
            await SendActivityAsync(session, wages, id);
            return;
        }
        // 付费档只接受准确购买检查和抵扣提交，普通活动领奖不能绕过付款。
        if (id == 18)
            throw new GameplayException("请通过礼包购买按钮完成黄金抵扣。");
        if (Type2DirectPurchaseHelper.IsSupported(id))
            throw new GameplayException("请通过礼包购买按钮完成支付。");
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
        if (PrivilegeSpecialHelper.IsSupported(id))
        {
            // 特权专场373（type65 OSATarget65Panel2）：C25/2正文为活动号int + 免费大奖档位short。
            if (body.Length != 6)
                throw new InvalidDataException("特权专场领奖正文长度无效。");
            short privilegeIndex = BinaryPrimitives.ReadInt16LittleEndian(body.AsSpan(4));
            RoleInfo privilege = await CommitGameplayAsync(session, candidate =>
                PrivilegeSpecialHelper.Claim(candidate, config, id, privilegeIndex));
            using GameByteWriter privilegeResult = new();
            privilegeResult.Byte(1);
            privilegeResult.Int(id);
            await SendAsync(session, 25, 2, privilegeResult.ToArray());
            await SendActivityAsync(session, privilege, id);
            return;
        }
        if (Type69Helper.IsSupported(id))
        {
            // 招财进宝182（type69）：正文为活动号int + 档位short（iActivity.sendReward(id,0) 仅 index=0）。
            if (body.Length != 6 || BinaryPrimitives.ReadInt16LittleEndian(body.AsSpan(4)) != 0)
            {
                UIMessage.SendLogger($"招财进宝领奖被拒绝：角色{session.ActorId}，活动{id}，原因：招财进宝领奖参数无效。");
                throw new GameplayException("招财进宝领奖参数无效。");
            }
            int drawnTier = 0;
            RoleInfo treasure;
            try
            {
                treasure = await CommitGameplayAsync(session, candidate =>
                {
                    drawnTier = Type69Helper.Claim(candidate, config, id);
                });
            }
            catch (GameplayException ex)
            {
                UIMessage.SendLogger($"招财进宝领奖被拒绝：角色{session.ActorId}，活动{id}，原因：{ex.Message}");
                throw;
            }
            // ActivityType69Data.update 读取short档位并打开 ActType69AwardWin，随后重推S25/7同步 rewardState。
            using GameByteWriter treasureResult = new();
            treasureResult.Byte(1);
            treasureResult.Int(id);
            treasureResult.Short((short)drawnTier);
            await SendAsync(session, 25, 2, treasureResult.ToArray());
            await SendActivityAsync(session, treasure, id);
            return;
        }
        if (Type71Helper.IsSupported(id))
        {
            // 合服预告828（type71）：正文为活动号int + 领奖天档short（OSATarget71Panel.onGetBtn → iActivity.sendReward(cfg.Id, cfg.day)）。
            if (body.Length != 6)
            {
                UIMessage.SendLogger($"合服预告领奖被拒绝：角色{session.ActorId}，活动{id}，原因：合服预告领奖参数无效。");
                throw new GameplayException("合服预告领奖参数无效。");
            }
            short claimDay = BinaryPrimitives.ReadInt16LittleEndian(body.AsSpan(4));
            RoleInfo notice;
            try
            {
                notice = await CommitGameplayAsync(session, candidate =>
                {
                    Type71Helper.Claim(candidate, config, id, claimDay);
                });
            }
            catch (GameplayException ex)
            {
                UIMessage.SendLogger($"合服预告领奖被拒绝：角色{session.ActorId}，活动{id}，天数{claimDay}，原因：{ex.Message}");
                throw;
            }
            // ActivityBCC.doAwardChange 读 bool + int(id) → ActivityType71Data.update 读 int getState；随后重推 S25/7 同步面板。
            using GameByteWriter noticeResult = new();
            noticeResult.Byte(1);
            noticeResult.Int(id);
            noticeResult.Int(Type71Helper.GetState(notice));
            await SendAsync(session, 25, 2, noticeResult.ToArray());
            await SendActivityAsync(session, notice, id);
            return;
        }
        if (Type43Helper.IsSupported(id))
        {
            // 火龙宝库85（type43）：OSATarget43Item 点击 → iActivity.sendReward(id,index,1) → C25/2{int id, short index, short 1}。
            if (body.Length != 8)
            {
                UIMessage.SendLogger($"火龙宝库兑换被拒绝：角色{session.ActorId}，活动{id}，原因：火龙宝库兑换参数无效。");
                throw new GameplayException("火龙宝库兑换参数无效。");
            }
            short treasuryIndex = BinaryPrimitives.ReadInt16LittleEndian(body.AsSpan(4));
            short treasuryQuantity = BinaryPrimitives.ReadInt16LittleEndian(body.AsSpan(6));
            int treasuryRemaining = 0;
            RoleInfo treasury;
            try
            {
                treasury = await CommitGameplayAsync(session, candidate =>
                {
                    treasuryRemaining = Type43Helper.Purchase(candidate, config, id, treasuryIndex, treasuryQuantity);
                });
            }
            catch (GameplayException ex)
            {
                UIMessage.SendLogger($"火龙宝库兑换被拒绝：角色{session.ActorId}，活动{id}，档位{treasuryIndex}，数量{treasuryQuantity}，原因：{ex.Message}");
                throw;
            }
            // ActivityBCC.doAwardChange 读 bool + int(id) → ActivityType43Data.update 读 short index + int 新剩余次数写入 act43CC[index]；随后重推 S25/7。
            using GameByteWriter treasuryResult = new();
            treasuryResult.Byte(1);
            treasuryResult.Int(id);
            treasuryResult.Short(treasuryIndex);
            treasuryResult.Int(treasuryRemaining);
            await SendAsync(session, 25, 2, treasuryResult.ToArray());
            await SendActivityAsync(session, treasury, id);
            return;
        }
        if (Type66Helper.IsSupported(id))
        {
            // 幸运转盘86（type66）：C25/2 正文为活动号int + 66_1Config充值达标档位short（OSATarget66Panel.onRechargeBtn → sendReward(id,index)）。
            if (body.Length != 6)
            {
                UIMessage.SendLogger($"幸运转盘领奖被拒绝：角色{session.ActorId}，活动{id}，原因：幸运转盘领奖参数无效。");
                throw new GameplayException("幸运转盘领奖参数无效。");
            }
            short giftIndex = BinaryPrimitives.ReadInt16LittleEndian(body.AsSpan(4));
            RoleInfo wheel;
            try
            {
                wheel = await CommitGameplayAsync(session, candidate =>
                    Type66Helper.ClaimGift(candidate, config, id, giftIndex));
            }
            catch (GameplayException ex)
            {
                UIMessage.SendLogger($"幸运转盘领奖被拒绝：角色{session.ActorId}，活动{id}，档位{giftIndex}，原因：{ex.Message}");
                throw;
            }
            // Activity.handleAwardLogic type66 走默认分支：回执 S25/2 = byte(1)+int(id)+short(index)，随后重推 S25/7 同步充值位图。
            using GameByteWriter wheelResult = new();
            wheelResult.Byte(1);
            wheelResult.Int(id);
            wheelResult.Short(giftIndex);
            await SendAsync(session, 25, 2, wheelResult.ToArray());
            await SendActivityAsync(session, wheel, id);
            return;
        }
        if (id == 578)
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
        if (Type8ReturnHelper.IsSupported(id))
        {
            // 超倍返利32/1321/1602与福星高照1604（type8）：正文为活动号int + 档位short + 天档short。
            if (body.Length != 8)
                throw new InvalidDataException("投资活动领奖正文长度无效。");
            RoleInfo returnRole = await CommitGameplayAsync(session, candidate =>
                Type8ReturnHelper.Claim(candidate, config, id,
                    BinaryPrimitives.ReadInt16LittleEndian(body.AsSpan(4)),
                    BinaryPrimitives.ReadInt16LittleEndian(body.AsSpan(6))));
            // type8继承空update；成功回执只带bool和活动号，完整状态通过25/7同步。
            using GameByteWriter response = new();
            response.Byte(1);
            response.Int(id);
            await SendAsync(session, 25, 2, response.ToArray());
            await SendActivityAsync(session, returnRole, id);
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
        if (id == JoyfulCakeHelper.ActivityId)
        {
            // 欢庆周年·惊喜蛋糕：C25/2正文为活动号int + 轮次short（type37 default分支）。
            // 客户端OSATarget37Panel4/Panel6监听S25/2与S25/7两个事件，只有S25/7会刷新actData；
            // 首次请求只预选getIndex并置state=1，客户端收到S25/7后自动确认第二次请求再发奖，
            // 因此每阶段只推送一次S25/7，不再额外回S25/2，避免重复触发updateData自动连抽。
            if (body.Length != 6) throw new InvalidDataException("惊喜蛋糕抽奖正文长度无效。");
            RoleInfo cake = await CommitGameplayAsync(session, candidate =>
                JoyfulCakeHelper.Draw(candidate, config, index));
            await SendActivityAsync(session, cake, JoyfulCakeHelper.ActivityId);
            return;
        }
        if (Type65Helper.IsSupported(id))
        {
            // 开服特惠/火龙助力（type65）：正文为活动号int + 档位short。
            if (body.Length != 6) throw new InvalidDataException("开服特惠购买正文长度无效。");
            RoleInfo daily = await CommitGameplayAsync(session, candidate =>
                Type65Helper.ClaimC25(candidate, config, id, index));
            using GameByteWriter dailyResult = new();
            dailyResult.Byte(1);
            dailyResult.Int(id);
            dailyResult.Short(index);
            await SendAsync(session, 25, 2, dailyResult.ToArray());
            await SendActivityAsync(session, daily, id);
            return;
        }
        if (Type40Helper.IsSupported(id))
        {
            // 零元购（type40）：正文为活动号int + 档位short + 动作short（8字节）。
            if (body.Length != 8) throw new InvalidDataException("零元购购买正文长度无效。");
            int zeroAction = BinaryPrimitives.ReadInt16LittleEndian(body.AsSpan(6));
            RoleInfo zero = await CommitGameplayAsync(session, candidate =>
                Type40Helper.BuyC25(candidate, config, id, index, zeroAction));
            using GameByteWriter zeroResult = new();
            zeroResult.Byte(1);
            zeroResult.Int(id);
            zeroResult.Short(index);
            await SendAsync(session, 25, 2, zeroResult.ToArray());
            await SendActivityAsync(session, zero, id);
            return;
        }
        if (Type2DailyPurchaseHelper.IsSupported(id))
        {
            // 火龙好礼84/龙宫好礼1314（type2/showType3）：正文为活动号int + 档位short + short0 + short1（10字节）。
            if (body.Length != 10) throw new InvalidDataException($"{Type2DailyPurchaseHelper.Name(id)}购买正文长度无效。");
            RoleInfo gift = await CommitGameplayAsync(session, candidate =>
                Type2DailyPurchaseHelper.PurchaseC25(candidate, config, id, index));
            int lifetime = gift.Game.Activities.Progress.GetValueOrDefault($"{id}:{index}:total");
            using GameByteWriter giftState = new();
            giftState.Byte(1);
            giftState.Int(id);
            giftState.Short(index);
            giftState.Int(lifetime);
            giftState.Int(0);
            giftState.Int(0);
            giftState.Int(0);
            giftState.Int(0);
            await SendAsync(session, 25, 2, giftState.ToArray());
            await SendActivityAsync(session, gift, id);
            return;
        }
        if (ChampionNamingHelper.IsSupported(id))
        {
            // 冠名活动（开服活动type31）走默认分支：正文为活动号int + 档位short。
            if (body.Length != 6) throw new InvalidDataException("冠名活动领奖正文长度无效。");
            RoleInfo naming = await CommitGameplayAsync(session, candidate =>
                ChampionNamingHelper.ClaimTarget(candidate, config, id, index));
            using GameByteWriter namingResult = new();
            namingResult.Byte(1);
            namingResult.Int(id);
            namingResult.Short(index);
            await SendAsync(session, 25, 2, namingResult.ToArray());
            await SendActivityAsync(session, naming, id);
            return;
        }
        if (id == JoyfulDonationHelper.DonationId)
        {
            // 欢庆周年·庆典献礼type72走默认分支：正文为活动号int + 档位short。
            if (body.Length != 6) throw new InvalidDataException("庆典献礼领奖正文长度无效。");
            RoleInfo donation = await CommitGameplayAsync(session, candidate =>
                JoyfulDonationHelper.ClaimTarget(candidate, config, id, index));
            using GameByteWriter donationResult = new();
            donationResult.Byte(1);
            donationResult.Int(id);
            donationResult.Short(index);
            await SendAsync(session, 25, 2, donationResult.ToArray());
            await SendActivityAsync(session, donation, JoyfulDonationHelper.DonationId);
            return;
        }
        if (id == JoyfulDonationHelper.ProgressId)
        {
            // 全服进度type22：正文为活动号int + 档位short + short0 + int1。
            if (body.Length != 12 ||
                BinaryPrimitives.ReadInt16LittleEndian(body.AsSpan(6)) != 0 ||
                BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(8)) != 1)
                throw new GameplayException("该活动奖励分支或领取次数无效。");
            RoleInfo progress = await CommitGameplayAsync(session, candidate =>
                JoyfulDonationHelper.ClaimProgress(candidate, config, id, index));
            using GameByteWriter progressResult = new();
            progressResult.Byte(1);
            progressResult.Int(id);
            progressResult.Short(index);
            await SendAsync(session, 25, 2, progressResult.ToArray());
            await SendActivityAsync(session, progress, JoyfulDonationHelper.ProgressId);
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

    /// <summary>处理C25/125钜惠工资抽取工资位数字（ActivityType63CC.sendWages→sendInts(125,id)）：活动号int；为下一个达标未领档位抽取 0..9 数字后重推S25/7。</summary>
    /// <param name="session">当前连接。</param><param name="body">四字节活动号。</param>
    /// <returns>工资位数字持久化与活动状态推送完成。</returns>
    private async Task HandleWagesDrawAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4)
            throw new InvalidDataException("钜惠工资抽取请求长度无效。");
        int id = BinaryPrimitives.ReadInt32LittleEndian(body);
        if (!WagesRewardHelper.IsSupported(id))
            throw new GameplayException("钜惠工资活动编号无效。");
        RoleInfo wages;
        try
        {
            wages = await CommitGameplayAsync(session, candidate => WagesRewardHelper.ClaimTier(candidate, config));
        }
        catch (GameplayException ex)
        {
            UIMessage.SendLogger($"钜惠工资抽取被拒绝：角色{session.ActorId}，活动{id}，原因：{ex.Message}");
            throw;
        }
        // C25/125 无专用 S25 回执：重推 S25/7，OSATarget63Panel.updateData 检测数据变更后按 receiveNum 播放滚动动画并刷新红点。
        await SendActivityAsync(session, wages, id);
    }

    /// <summary>处理C25/47幸运转盘抽奖（ActivityType66CC.sendTurn→sendInts(47,id)）：活动号int；按当前轮消耗cost+发固定奖励后重推S25/7。</summary>
    /// <param name="session">当前连接。</param><param name="body">四字节活动号。</param>
    /// <returns>抽奖提交与活动状态推送完成。</returns>
    private async Task HandleType66TurnAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4)
            throw new InvalidDataException("幸运转盘抽奖请求长度无效。");
        int id = BinaryPrimitives.ReadInt32LittleEndian(body);
        if (!Type66Helper.IsSupported(id))
        {
            UIMessage.SendLogger($"幸运转盘抽奖被拒绝：角色{session.ActorId}，活动{id}，原因：幸运转盘活动编号无效。");
            throw new GameplayException("幸运转盘活动编号无效。");
        }
        RoleInfo wheel;
        try
        {
            wheel = await CommitGameplayAsync(session, candidate => { Type66Helper.Turn(candidate, config, id); });
        }
        catch (GameplayException ex)
        {
            UIMessage.SendLogger($"幸运转盘抽奖被拒绝：角色{session.ActorId}，活动{id}，原因：{ex.Message}");
            throw;
        }
        // C25/47 无专用 S25 回执：重推 S25/7，OSATarget66Panel.updateData 检测数据变更后播放旋转动画并刷新红点。
        await SendActivityAsync(session, wheel, id);
    }

    /// <summary>处理C25/134招财进宝投入（ActivityType69CC.sendPush→sendInts(134,id)）：活动号int；扣88黄金并标记后重推S25/7。</summary>
    /// <param name="session">当前连接。</param><param name="body">四字节活动号。</param>
    /// <returns>投入提交与活动状态推送完成。</returns>
    private async Task HandleType69PushAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4)
            throw new InvalidDataException("招财进宝存入请求长度无效。");
        int id = BinaryPrimitives.ReadInt32LittleEndian(body);
        if (!Type69Helper.IsSupported(id))
        {
            UIMessage.SendLogger($"招财进宝存入被拒绝：角色{session.ActorId}，活动{id}，原因：招财进宝活动编号无效。");
            throw new GameplayException("招财进宝活动编号无效。");
        }
        RoleInfo role;
        try
        {
            role = await CommitGameplayAsync(session, candidate => Type69Helper.Push(candidate, config, id));
        }
        catch (GameplayException ex)
        {
            UIMessage.SendLogger($"招财进宝存入被拒绝：角色{session.ActorId}，活动{id}，原因：{ex.Message}");
            throw;
        }
        await SendActivityAsync(session, role, id);
    }

    /// <summary>处理C25/131轮次刷新请求，只有当前十五项全部领取后才推进。</summary>
    /// <param name="session">当前连接。</param><param name="body">四字节活动编号。</param>
    /// <returns>轮次确认和最新活动状态发送完成。</returns>
    private async Task HandleFortuneSignRefreshAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4 || BinaryPrimitives.ReadInt32LittleEndian(body) != FortuneSignHelper.ActivityId)
            throw new InvalidDataException("财神日签刷新参数无效。");
        RoleInfo role = roles.Get(session);
        if (!ActivityHelper.IsOpen(role, config, FortuneSignHelper.ActivityId))
            throw new GameplayException("财神日签尚未开放。");
        role = await CommitGameplayAsync(session, candidate => FortuneSignHelper.RefreshRound(candidate, config));
        using GameByteWriter result = new();
        result.Int(role.Game.FortuneSign.Round);
        await SendAsync(session, 25, 131, result.ToArray());
        await SendActivityAsync(session, role, FortuneSignHelper.ActivityId);
    }

    /// <summary>处理C25/132大奖选择，采用当前轮配置的实际大奖候选数量校验。</summary>
    /// <param name="session">当前连接。</param><param name="body">活动编号与一基大奖选择。</param>
    /// <returns>选择回执和完整财神日签状态发送完成。</returns>
    private async Task HandleFortuneSignSelectAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 8 || BinaryPrimitives.ReadInt32LittleEndian(body) != FortuneSignHelper.ActivityId)
            throw new InvalidDataException("财神日签大奖选择参数无效。");
        int selected = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        RoleInfo role = roles.Get(session);
        if (!ActivityHelper.IsOpen(role, config, FortuneSignHelper.ActivityId))
            throw new GameplayException("财神日签尚未开放。");
        role = await CommitGameplayAsync(session, candidate =>
            FortuneSignHelper.SelectBigAward(candidate, config, selected));
        using GameByteWriter result = new();
        result.Int(FortuneSignHelper.ActivityId);
        result.Int(role.Game.FortuneSign.SelectedBigAward);
        await SendAsync(session, 25, 132, result.ToArray());
        await SendActivityAsync(session, role, FortuneSignHelper.ActivityId);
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
        int[] ids = ActivityHelper.SupportedIds.Where(id => ActivityHelper.IsOpen(role, config, id)).ToArray();
        using GameByteWriter list = new();
        list.Int(ids.Length);
        foreach (int id in ids) list.Int(id);
        await SendAsync(session, 25, 1, list.ToArray());
        foreach (int id in ids)
            await SendActivityAsync(session, role, id);
        await SendPendingRedPacketPowerDrawAsync(session, role);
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
        int[] beforeIds = ActivityHelper.SupportedIds.Where(id => ActivityHelper.IsOpen(before, config, id)).ToArray();
        int[] afterIds = ActivityHelper.SupportedIds.Where(id => ActivityHelper.IsOpen(after, config, id)).ToArray();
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
        foreach (int id in ActivityHelper.SupportedIds.Where(id => !StrongerActivityHelper.Ids.Contains(id) &&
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
            else if (CelebrationRechargeHelper.IsSupported(id))
            {
                // 庆典充值26（type7/type14）：充值使当日累计真充变化或领取位图/业务日键变化时重推 S25/7。
                changed = RechargeHelper.DayRealAmount(before) != RechargeHelper.DayRealAmount(after) ||
                    !a.Progress.Where(pair => pair.Key.StartsWith("26:", StringComparison.Ordinal))
                        .OrderBy(pair => pair.Key).SequenceEqual(
                            b.Progress.Where(pair => pair.Key.StartsWith("26:", StringComparison.Ordinal))
                                .OrderBy(pair => pair.Key));
            }
            else if (id == Type2DailyPurchaseHelper.CelebrationGiftId)
            {
                // 庆典礼包2424（type2/showType3）：当日真充（sumRMB）变化或 2424: 前缀购买次数变化时重推 S25/7。
                changed = RechargeHelper.DayRealAmount(before) != RechargeHelper.DayRealAmount(after) ||
                    !a.Progress.Where(pair => pair.Key.StartsWith("2424:", StringComparison.Ordinal))
                        .OrderBy(pair => pair.Key).SequenceEqual(
                            b.Progress.Where(pair => pair.Key.StartsWith("2424:", StringComparison.Ordinal))
                                .OrderBy(pair => pair.Key));
            }
            else if (WagesRewardHelper.IsSupported(id))
            {
                // 钜惠工资41（type63）：当日累计充值（dayRmbCard+dayRmbItem）变化或 41: 前缀工资位/位图/日键变化时重推 S25/7。
                changed = WagesRewardHelper.TodayRecharge(before) != WagesRewardHelper.TodayRecharge(after) ||
                    !a.Progress.Where(pair => pair.Key.StartsWith("41:", StringComparison.Ordinal))
                        .OrderBy(pair => pair.Key).SequenceEqual(
                            b.Progress.Where(pair => pair.Key.StartsWith("41:", StringComparison.Ordinal))
                                .OrderBy(pair => pair.Key));
            }
            else if (FortuneSignHelper.IsSupported(id))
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
    private async Task SendActivityAsync(ClientSession session, RoleInfo role, int id)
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
        else if (Type2DirectPurchaseHelper.IsSupported(id))
        {
            // 沙城礼包1188（type2/showType18直购）：档数short + 每档7个int（含lifetime/daily购买次数）+ sumRMB/trueByIndex。
            activityType = 2;
            Type2DirectPurchaseHelper.WriteState(data, role, config, id);
        }
        else if (Type2DailyPurchaseHelper.IsSupported(id))
        {
            // 龙宫好礼1314（type2）：档数short + 每档7个int + sumRMB/trueByIndex。
            activityType = 2;
            Type2DailyPurchaseHelper.WriteState(data, role, config, id);
        }
        else if (Type65Helper.IsSupported(id))
        {
            // 开服特惠1/火龙助力174（type65）：档数 + 每档(giftId,dayBuy,totalBuy) + isAllPay + condBuyPos。
            activityType = 65;
            Type65Helper.WriteState(data, role, config, id);
        }
        else if (Type40Helper.IsSupported(id))
        {
            // 零元购1606/1302（type40）：record/extAward/rechargeRank/backRecord/backCount + 当日奖励 + 免费任务。
            activityType = 40;
            Type40Helper.WriteState(data, role, config, id);
        }
        else if (Type69Helper.IsSupported(id))
        {
            // 招财进宝182（type69）：S25/7 正文 pushState/rewardState 两个int。
            activityType = 69;
            Type69Helper.WriteState(data, role, id);
        }
        else if (Type71Helper.IsSupported(id))
        {
            // 合服预告828（type71）：S25/7 正文 getState int（ActivityType71Data.init/update readInt）。
            activityType = 71;
            Type71Helper.WriteState(data, role);
        }
        else if (Type66Helper.IsSupported(id))
        {
            // 幸运转盘86（type66）：S25/7 正文 rechargeNum/receiveState/hasGetIndexsArr（ActivityType66Data.init）。
            activityType = 66;
            Type66Helper.WriteState(data, role, config, id);
        }
        else if (Type43Helper.IsSupported(id))
        {
            // 火龙宝库85（type43）：S25/7 正文 int count + count×(int index, int 剩余次数)（ActivityType43Data.init 循环 readInts(2)）。
            activityType = 43;
            Type43Helper.WriteState(data, role, config, id);
        }
        else if (Type35Helper.IsSupported(id))
        {
            // 幸运女神1813（type35）：上期号码、isReceive、已获得号码。
            activityType = 35;
            Type35Helper.WriteState(data, role, config, id);
        }
        else if (id == 11)
        {
            // 土豪排行（type4）：仅票数int，排行/奖池走25/3与25/128。
            activityType = 4;
            data.Int(0);
        }
        else if (id is 61 or 79)
        {
            // 神石特惠（type15）与怪物狂欢（type14）无状态init正文，面板读取本地配置展示。
            activityType = id == 61 ? (short)15 : (short)14;
        }
        else if (id == 578)
        {
            activityType = 8;
            FlyingSwordCommerceHelper.WriteInvestment(role, config, data);
        }
        else if (Type8ReturnHelper.IsSupported(id))
        {
            // 超倍返利32/1321/1602与福星高照1604（type8）：档数 + 每档(index,isBuy,nowDay,isGet位图)。
            activityType = 8;
            Type8ReturnHelper.WriteState(role, config, id, data);
        }
        else if (DailyGiftPurchaseHelper.IsSupported(config, id))
        {
            activityType = 65;
            DailyGiftPurchaseHelper.WriteState(role, config, id, data);
        }
        else if (PrivilegeSpecialHelper.IsSupported(id))
        {
            // 特权专场373（type65）：档数 + 每档(index,dayBuy,totalBuy) + isAllPay + condBuyPos。
            activityType = 65;
            PrivilegeSpecialHelper.WriteState(role, config, id, data);
        }
        else if (FortuneSignHelper.IsSupported(id))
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
        else if (WagesRewardHelper.IsSupported(id))
        {
            // 钜惠工资41（type63）：receivedReward+档数+每档(posNum=index, receiveNum=-1未领/0..9已抽工资位)。
            activityType = WagesRewardHelper.WriteState(role, config, data);
        }
        else if (CelebrationRechargeHelper.IsSupported(id))
        {
            // 庆典充值26（type7/type14）：九档当日累计真充进度，S25/7 正文与 type7 通用布局一致。
            activityType = CelebrationRechargeHelper.WriteState(role, config, data);
        }
        else if (LoginRewardHelper.IsSupported(id))
        {
            // 登录奖励19/2580（type7）：四档累计登录1..4天，进度取各自活动窗口内已登录天数。
            activityType = LoginRewardHelper.WriteState(role, config, id, data);
        }
        else if (FireDragonTaskHelper.IsSupported(id))
        {
            // 火龙任务81（type7）：17档任务（登录/盘古杀怪/剑神密藏抽奖/购买礼包/完成全部任务）。
            activityType = FireDragonTaskHelper.WriteState(role, config, data);
        }
        else if (id is 62 or 63 or 64 or 65 or 1221 or 8891 or 172 or 1702)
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
            JsonElement entries = config.Table("ActivityType58Config").GetProperty("66");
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
        else if (id == JoyfulCakeHelper.ActivityId)
        {
            activityType = 37;
            JoyfulCakeHelper.WriteState(data, role, config);
        }
        else if (ChampionNamingHelper.IsSupported(id))
        {
            // 冠名活动type31：活动真充、档位领取位图、免费奖励标志与冠名提交文本。
            activityType = 31;
            ChampionNamingHelper.WriteState(data, role, id);
        }
        else if (id == 8888)
        {
            // 庆典献礼type72：累计捐赠数 + 已领取档位次数表。
            activityType = 72;
            JoyfulDonationHelper.WriteState(data, role, config);
        }
        else if (id == JoyfulDonationHelper.ProgressId)
        {
            // 关联全服进度type22：按档位输出进度值和领取标志。
            activityType = 22;
            JoyfulDonationHelper.WriteProgressState(data, role, config);
        }
        else if (id == 8892)
        {
            // 岁典夺宝type36无状态init正文，原生面板读取本地配置展示。
            activityType = 36;
        }
        else if (id == 8889)
        {
            // 庆典直购type0使用基础空数据，商品与购买入口来自本地配置。
            activityType = 0;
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
        else
            throw new InvalidDataException("活动缺少明确的状态编码分支。");
        byte[] payload = data.ToArray();
        using GameByteWriter packet = new();
        packet.Int(id);
        packet.Int(start);
        // 已参与角色在原七日时间窗结束后保留兑奖入口，避免第八天大奖从客户端消失。
        if (id == 73 && role.Game.Activities.SevenDayOpened && !role.Game.Activities.SevenDayFinalClaimed &&
            DateTimeOffset.UtcNow.ToUnixTimeSeconds() >= end)
            end = Math.Max(end, checked(start + 999 * 86400));
        packet.Int(end);
        packet.Int(1);
        packet.Short(activityType);
        packet.Int(payload.Length);
        byte[] header = packet.ToArray();
        byte[] body = new byte[header.Length + payload.Length];
        header.CopyTo(body, 0);
        payload.CopyTo(body, header.Length);
        await SendAsync(session, 25, 7, body);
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
                config.Table("ActivityType58Config").GetProperty("66").EnumerateObject().Any(entry =>
                {
                    int threshold = entry.Value.GetProperty("onlineTime").GetInt32();
                    return oldOnline < threshold && state.OnlineSeconds >= threshold;
                }))
                changed.Add(66);
            int required = config.Table("ActivityType62_2Config").GetProperty("73")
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
}
