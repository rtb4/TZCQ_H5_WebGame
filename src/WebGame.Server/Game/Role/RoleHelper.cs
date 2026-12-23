using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Google.Protobuf;

namespace WebGame.Server;

/// <summary>以本地角色状态生成客户端首次初始化，不回放线上账号数据。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>区分场景角色句柄、主控句柄与持久角色编号，并保持 double 整数精度。</summary>
    /// <param name="role">数据库身份已验证的角色。</param><returns>角色场景句柄。</returns>
    private static long EntityHandle(RoleInfo role) => checked(role.ActorId * 2 + 1);

    /// <summary>主控句柄与角色句柄分离，同一角色在重登后保持稳定。</summary>
    /// <param name="role">数据库身份已验证的角色。</param><returns>角色主控句柄。</returns>
    private static long MasterHandle(RoleInfo role) => checked(role.ActorId * 2);

    /// <summary>按登录重置、基本状态、场景实体、零点初始化的依赖顺序发送。</summary>
    /// <param name="session">已经发送入游成功的会话。</param><param name="role">角色快照。</param>
    /// <returns>初始化和入图完成的任务。</returns>
    private async Task InitializeGameAsync(ClientSession session, RoleInfo role)
    {
        // 赛期和阵营先保存再生成初始化；后续所有状态包使用同一份已提交角色事实。
        await RefreshCountryWarRoleAsync(session);
        role = roles.Get(session);
        // 上线先把背包中遗留的获得即生效飞剑道具折算成技能、球上限或限时特权，再下发状态。
        // 上线统一回收重复或获得即生效道具，具体规则由专用方法维护。
        role = await RecycleLoginItemsAsync(session, role);
        // 255/5 ret=1 已先发送，客户端系统 initLogin 清空旧状态后才能接收下列初始化。
        // 本地独立协议先提供公共日历，随后0/23触发的入口观察仍只保留角色个人日期。
        await SendAsync(session, 254, 1, WorldOpenState());
        await SendAsync(session, 0, 1, ActorState(role));
        await SendAsync(session, 0, 2, SubRoleState(role));
        // 包正文与已发标记使用同一次取日；发送等待跨过零点时由下一秒继续刷新。
        int personalDay = role.PersonalOpenDay;
        await SendAsync(session, 0, 23, ServerOpenState(role, personalDay));
        session.ServerOpenDaySent = personalDay;
        await SendAsync(session, 0, 14, ServerTime());
        await SendAsync(session, 0, 91, ProtocolHash());
        await SendAsync(session, 0, 92, PacketHelper.Result(ExpHelper.ExtraLevels(role)));
        await SendDragonClientSettingStateAsync(session, role);
        // 键位设置原先只在客户端本地生效，重登后由内置表回默认；初始化时补发完整键位集合。
        await SendKeyboardStateAsync(session, role);
        await SendStrongerClientDataAsync(session, role);
        // 瑶池圣地/修罗战域「已获得」：客户端设置键324按角色持久事实补发，重启不再清空。
        await SendRuneLandRemindAsync(session, role);
        await SendAsync(session, 0, 61, EmptyClientData());
        await SendAsync(session, 0, 41, CurrencyState(role));
        await SendStorageStateAsync(session, role);
        // 武神装备必须在发背包前搬进容器17，否则“专属打造/一键打造”读不到任何装备。
        // roles.Get 返回的是克隆，直接改会在下一次取用前被丢弃（表现为每次登录都搬同样件数），
        // 因此走 roles.Update 提交成权威候选，后面的 3/1 才能读到搬好的结果。
        int movedWuShen = 0, movedDragonSon = 0, movedDragonSonInlay = 0, movedRune = 0, movedCountryWar = 0;
        role = roles.Update(session, candidate =>
        {
            movedWuShen = BagHelper.MoveWushenEquipToOwnBag(candidate, config);
            // 龙神面甲/首饰同理：客户端「龙神背包」只读 bagType=13，旧档里落在主包的装备要搬过去。
            movedDragonSon = BagHelper.MoveDragonSonEquipToOwnBag(candidate, config);
            // 龙神珍宝（21610xxx）声明 bagType=14，旧档全落在主包，镶嵌列表因此整页空白。
            movedDragonSonInlay = BagHelper.MoveDragonSonInlayToOwnBag(candidate, config);
            // 飞升符文（品质符文/符文密钥/符文本体）必须落在容器21，
            // 客户端符文面板的符文背包与镶嵌候选只读 getItemsByBagType(21)。
            movedRune = BagHelper.MoveRuneAscensionItemsToOwnBag(candidate, config);
            // 万界争锋道具声明 bagType=19，旧档全在主包，「万界背包」页签因此一直空白。
            movedCountryWar = BagHelper.MoveCountryWarItemsToOwnBag(candidate, config);
        });
        if (movedWuShen > 0)
            UIMessage.SendLogger($"武神装备：登录搬运 {movedWuShen} 件到容器17。");
        if (movedDragonSon > 0)
            UIMessage.SendLogger($"龙神装备：登录搬运 {movedDragonSon} 件到容器13。");
        if (movedDragonSonInlay > 0)
            UIMessage.SendLogger($"龙神珍宝：登录搬运 {movedDragonSonInlay} 件到容器14。");
        if (movedRune > 0)
            UIMessage.SendLogger($"飞升符文：登录搬运 {movedRune} 件到容器21。");
        if (movedCountryWar > 0)
            UIMessage.SendLogger($"万界争锋道具：登录搬运 {movedCountryWar} 件到容器19（万界背包）。");
        // 幻境星引（450113）在官服只有「每日必买」一个付费产出渠道；本服改由登录每日补 1 张，
        // 否则 StarryInvadeWin 的星引勾选框整块隐藏，专属星域连点都点不动。
        int grantedGuide = 0;
        role = roles.Update(session, candidate =>
            grantedGuide = StarryTrailHelper.EnsureGuide(candidate, config));
        if (grantedGuide > 0)
            UIMessage.SendLogger($"星空古路：今日补发幻境星引 {grantedGuide} 张。");
        // 赞助档1~5 各自对应一档职业神技书（黄金/钻石/王者/至尊/传奇）。激活事实在档、
        // 书却没进背包时，职业面板只能显示「激活[XX赞助]可获得」且永远学不了，
        // 登录按“没学过且包里没有”幂等补一次，必须在背包下发之前完成。
        int grantedSponsorBooks = 0;
        role = roles.Update(session, candidate =>
            grantedSponsorBooks = SponsorHelper.BackfillSkillBooks(candidate, config));
        if (grantedSponsorBooks > 0)
            UIMessage.SendLogger($"赞助职业书：登录补发 {grantedSponsorBooks} 本。");
        // 星域特权五张卡不再登录补发：改由活动1930「古路必买」充值投资的后三档+免费档逐日领取，
        // 见 StarryInvestmentHelper。这里保留星引补发，星引仍是刷星空古路的日常消耗品。
        await SendInventoryAsync(session, role);
        // 天罚殿面板 updateList 直接读 tianFaDianData.leftCount，缺1/135会整面板抛异常。
        await SendSmiteTempleStateAsync(session, role);
        // 登仙台面板「今日剩余次数」读1/132的belongCount/itemCount，缺包直接显示 undefined/NaN。
        await SendAscentPlatformStateAsync(session, role);
        // 封神圣界(63/1)同样是纯下行：SacredFbCC 只 regPb 不请求，不发这一包时
        // Count 恒为 0、Challenges 恒为空，红点与「首次挑战」标记永远不会出现。
        await SendAsync(session, 63, 1, SacredFbHelper.Info(role, config).ToByteArray());
        await SendItemUseCountsAsync(session, role);
        // 装扮posInfo会按客户端已开启系统过滤坐骑等位置，先恢复系统目录再恢复衣柜。
        await SendAsync(session, 0, 68, Integers(new[] { role.Game.OpenSystems.Count }
            .Concat(role.Game.OpenSystems.Order()).ToArray()));
        await SendDressStateAsync(session, role);
        await SendTitleStateAsync(session, role);
        await SendEquipmentAsync(session, role);
        // 铭文/宝石镶嵌（122/1）依赖装备槽已恢复，必须紧跟装备状态之后同步。
        await SendMingWenStateAsync(session, role);
        // 先补齐启动期才能确定的特权：装备赞助648档缺【神龙秘境】入场特权(410)的角色，
        // 客户端已因 isBuyOneGift(100) 隐藏了98档按钮，只能在登录时幂等补上。
        // 同样必须经 roles.Update 提交，克隆上的特权改动不会落库。
        role = roles.Update(session, candidate => PullAddUpGiftHelper.EnsureShenlongEntry(candidate, config));
        await SendPrivilegesAsync(session, role);
        // 神龙秘境个人副本的次数只能由 50/11 恢复；不发这一包客户端 challengeCount 恒为0，
        // 面板会把已经用完的次数继续显示成可用。
        await SendShenlongPersonalCountAsync(session, role);
        // 星空古路(142)只能靠服务端推送：客户端只 regPb 不请求，不发就是空槽位加 0/5。
        await SendStarryStateAsync(session, role);
        // 神剑塔(51)与每日限时活动(125)同样是纯下行：不发 51/2 时 SwordTowerCC.isOpen 恒为 undefined，
        // 点「前往挑战」直接被客户端拦成“活动未开启”；不发 125/1 则 NPC 的 limitActIds 判“活动尚未开启”。
        await SendSwordTowerStateAsync(session, role);
        // 腾龙遗迹(133)同样是纯下行：客户端 only regPb 不请求状态，不发 133/40 时
        // WastelandAbyssCC.aState 一直是 undefined，点「前往」被拦成“活动暂未开启”。
        await SendWastelandStateAsync(session);
        // 133/49 的日/周威望与领取位图同样只在登录推一次，缺包时活动奖励档位全按 0 显示。
        await SendWastelandPrestigeAsync(session);
        // 登录包里这一包可能早于客户端模块就绪而被丢掉，入场后再补推一次状态与场景。
        session.WastelandStatePushAt = Environment.TickCount64 + 1500;
        await SendCancelledSpecialAttributesAsync(session, role);
        await SendRecycleStateAsync(session, role);
        // 转化设置(127/40 保存、127/41 回放)是纯勾选偏好，不回放时重开面板全变回未勾。
        await SendRecycleSetStateAsync(session, role);
        await SendRecycleBagStateAsync(session, role);
        await SendSmeltStateAsync(session, role);
        // 各模块在客户端登录清空状态后恢复角色事实，不能借用采集账号的固定回包。
        await SendShopStateAsync(session, role);
        await SendPlatformRewardsAsync(session, role);
        await SendAutoPlayStateAsync(session, role);
        await QueryOfflineAutoPlayAsync(session);
        await SendCountryWarStateAsync(session, role);
        await SendCountryWarPassStateAsync(session, role);
        // 跨服战令面板的等级、购买位与领取位图只能由S9/82恢复，登录必须补一包。
        await SendCrossBattlePassStateAsync(session, role);
        if (role.Game.OpenSystems.Contains(226))
            await SendAsync(session, 9, 85, new CountryWarPassProtocol.CountryWarPassClientSetResponse
                { DayFlag = role.Game.CountryWarPass.DayFlag }.ToByteArray());
        await SendMailListAsync(session, role);
        // 先恢复法身阵容，技能列表中的法身主动才能按当前出战事实显示。
        await SendCelestialDharmakayaAsync(session, role);
        await SendRoleSkillsAsync(session, role);
        await SendRebirthStateAsync(session, role);
        await SendLevelGrowthStatesAsync(session, role);
        await SendDragonSoulStateAsync(session, role);
        await SendFlyingSwordStateAsync(session, role);
        await SendAscensionStateAsync(session, role);
        // 飞升符文(80/210)：客户端符文面板没有任何查询包，登录不推就永远没有孔位数据，
        // 点孔位只会弹“该孔位需达到飞升等级0级解锁”，符文背包也读不到已镶嵌的符文。
        await SendRuneAscensionStateAsync(session, role);
        await SendStrongerCombatStateAsync(session);
        // 角色JSON中的戒指截止时间跨重登保留，恢复UI倒计时但不延长冷却。
        await SendReviveRingCooldownAsync(session);
        await SendStrongerAtlasStateAsync(session, role);
        await SendStrongerWelfareStateAsync(session, role);
        // 火龙赐福(80/11)：品级与累计次数全靠这一包，客户端从不主动拉，缺包就是面板空白、点赐福无反应。
        await SendDragonBlessingInfoAsync(session);
        // 刺探情报(133/1)：客户端面板打开就读 spyData.state，登录不推这一包会直接抛异常、按钮全失效。
        await SendCrossSpyInfoAsync(session);
        await SendCrossSpyTopListAsync(session);
        // 133/32 跨服开服天数：寻龙大典、龙神、寻龙大典特权礼包(OpenSystemConfig 891~898)都是
        // crossMinOpenDay=15 才开，客户端只认这一包的值，缺包时入口会一直锁着并提示“达到15天”。
        await SendAsync(session, 133, 32, CrossPlayHelper.Ints(Math.Max(1, config.ServerOpenDay)));
        // 刺探情报同样只有下行：登录这一包早于 KfAtkDefCC 就绪会丢，spyData 为空时
        // 点“刺探情报员”弹出的面板既不显示内容也不报错，所以入场后再补推一次。
        session.CrossSpyStatePushAt = Environment.TickCount64 + 1500;
        // 上古神龙/屠龙圣皇面板(133/76)同样是纯下行：客户端 KFSlayDragonHolyPanel 只读
        // slayDragonHoly 里的 state/归属/最高伤害，登录不推就永远是“虚位以待 + 无最高伤害”。
        await SendSlayDragonHolyStateAsync(session);
        session.SlayDragonHolyPushAt = Environment.TickCount64 + 1500;
        await SendTaoistDemonStateAsync(session, role);
        await SendZyDivinationStateAsync(session, role);
        await SendStrongerGrowthStateAsync(session, role);
        await SendEquipEnhanceStateAsync(session, role);
        // 极道帝器觉醒(127/71)：客户端只在收到这一包后才有觉醒等级，登录不推则面板永远显示未觉醒。
        await SendDiqiAwakeStateAsync(session, role);
        await SendStrongerTreasureStateAsync(session, role);
        await SendCompoundStateAsync(session, role);
        await SendAstrolabeStateAsync(session, role);
        // 魂兽领域的战位进度必须登录即发；缺 55/1 时客户端 posMap 为空，所有战位都提示“该战位未解锁”。
        await SendBeastAreaStateAsync(session, role);
        // 武神降临(26/1)：客户端 WuShenSys.martialLv 只由这一包的第四个字段赋值，从没收到就是 undefined，
        // 于是“武道等级升级”与祖符“炼化/解锁”按钮全部被门禁判定为不满足而直接隐藏。登录必须主动推一包。
        await SendWuShenInfoAsync(session, []);
        await SendSwordWallStateAsync(session, role);
        await SendOfficeStateAsync(session, role);
        await SendBladeStateAsync(session, role);
        await SendMainlandStateAsync(session, role);
        await SendDragonDungeonStateAsync(session, role);
        // 世界BOSS面板(80/169)只有下行：客户端 FbCC 只注册 postWorldBossState 不发请求，
        // 缺包时 wbStateMap 为空，updateRTime 根本不 setData，两行倒计时停在 00:00:00。
        await SendWorldBossStateAsync(session, role);
        // 登录包里这一包可能早于 FbCC 就绪被丢弃，入场后再补推一次。
        session.WorldBossStatePushAt = Environment.TickCount64 + 1500;
        await SendSilentFbStateAsync(session, role);
        await SendExtraRebirthAsync(session, role);
        await SendRechargeStateAsync(session, role);
        // 限时礼包(27/64)/无忧礼包(27/42)/特权礼包(27/100) 都只有下行：客户端不查询，
        // 收不到就既不建数据也不显示面板，登录必须各推一包。
        await SendGiftPanelStatesAsync(session, role);
        // 大陆礼包面板打开时不发查询，只依赖登录时的全档状态推送。
        await SendLandGiftStateAsync(session, role);
        await SendFuryStateAsync(session, role);
        // 矿洞累计起点属于角色事实；首次登录或时钟回拨时同事务落库，再按已存起点下发状态。
        role = await EnsureMineStartedAsync(session);
        await SendMineStateAsync(session, role);
        await SendFiveElementsGiftStateAsync(session, role);
        await SendAsync(session, 4, 141, Integers(0));
        // 始祖法象BOSS的解锁事实按当前真实穿戴在登录时补记并下发，面板不再长期显示“未解锁”。
        role = await EnsureAncestralBossUnlockAsync(session);
        await SendDragonDungeonSystemClickStateAsync(session, role);
        await SendAsync(session, 0, 89, Integers(0));
        await SendLevelDanStateAsync(session, role);
        await SendNoviceGiftStateAsync(session, role);
        await SendSponsorsAsync(session, role);
        await SendChampionGiftStatesAsync(session, role);
        await SendCollectionsAsync(session, role);
        await SendActivitiesAsync(session, role);
        await SendRedPacketActivityLoginDaysAsync(session, role);
        await SendRedPacketStateAsync(session, role);
        await SendMarkSixStateAsync(session, role);
        // 翻翻乐牌面和未结算奖励属于角色JSON，登录时主动恢复，避免依赖客户端再次查询。
        await SendFlippingFunStateAsync(session, role);
        await SendFlippingFunRecordsAsync(session);
        await SendChangeJobStateAsync(session, role);
        await SendPkModeAsync(session, role);
        await SendPkFactsAsync(session, role);
        await SendTasksAsync(session, role);
        // 登录必须在0/3之前下发已到访大陆；客户端在0/3内判断首次进入，晚到会再次跑向大陆引导NPC。
        await SendAsync(session, 58, 12, VisitedLandState(role));
        await EnterSceneAsync(session, role);
        // 原生名刀收益处理先查找主角色实体，必须在入场创建实体后恢复日累计。
        await SendBladeDailyStateAsync(session, role);
        await SendAsync(session, 2, 20, CombatSkills(role));
        await SendAsync(session, 0, 35, []);
    }

    /// <summary>注册基础查询；Protobuf空消息也使用真实生成类型，自定义格式单独登记。</summary>
    private void RegisterRoleHandlers()
    {
        RegisterProtobuf(0, 14, Protocol.c2sServerTime.Parser, QueryServerTimeAsync, rejectUnknownFields: true,
            bypassSerial: true);
        RegisterProtobuf(0, 91, Protocol.c2sMd5Req.Parser, QueryProtocolHashAsync, rejectUnknownFields: true,
            bypassSerial: true);
        RegisterProtobuf(0, 92, Protocol.c2sAbsoluteLvInfo.Parser, QueryAbsoluteLevelAsync, rejectUnknownFields: true,
            bypassSerial: true);
        RegisterEmpty(0, 71, QueryClientDataAsync);
        RegisterBinary(0, 61, SaveStrongerClientDataAsync);
        RegisterEmpty(0, 89, QueryOnlineTimeAsync, bypassSerial: true);
        RegisterBinary(0, 84, SetCancelledSpecialAttributeAsync);
        RegisterEmpty(4, 141, QueryEquipmentHistoryAsync, bypassSerial: true);
        RegisterEmpty(0, 255, HeartbeatAsync, PacketStage.Authenticated, bypassSerial: true);
    }

    /// <summary>每个会话上一次补推礼包活动的UTC+8日键，避免心跳里重复发包。</summary>
    private readonly ConditionalWeakTable<ClientSession, DayStamp> giftDayStamps = new();

    /// <summary>单个会话的跨日补推标记。</summary>
    private sealed class DayStamp
    {
        /// <summary>已经补推过的日键，0 表示从未补推。</summary>
        public int Day;
    }

    /// <summary>回复原生无正文心跳，认证后尚未入图也允许执行；跨日后顺带补推礼包活动状态。</summary>
    /// <param name="session">已认证的当前会话。</param><returns>心跳发送完成的任务。</returns>
    private async Task HeartbeatAsync(ClientSession session)
    {
        await SendAsync(session, 0, 255, []);
        await RefreshGiftActivitiesOnNewDayAsync(session);
    }

    /// <summary>
    /// 跨日后给在线会话补推礼包活动的 S25/7，让客户端日计数不再停留在昨天的
    /// 「已购买」状态（开服特惠第二天买不了、庆典礼包买一档全变已购）。
    /// 每天每个会话只推一次，尚未入图时跳过等下一次心跳。
    /// </summary>
    /// <param name="session">当前会话。</param><returns>补推完成的任务。</returns>
    private async Task RefreshGiftActivitiesOnNewDayAsync(ClientSession session)
    {
        DayStamp stamp = giftDayStamps.GetOrCreateValue(session);
        int today = ActivityDailyReset.Today();
        if (stamp.Day == today)
            return;
        RoleInfo role;
        try
        {
            role = roles.Get(session);
        }
        catch (Exception)
        {
            // 心跳在入图前就会开始发送，此时还没有角色，等下一次心跳再补推。
            return;
        }
        foreach (int id in GiftActivityIds(role, config))
        {
            try
            {
                await SendActivityAsync(session, role, id);
            }
            catch (Exception error) when (error is InvalidDataException or GameplayException)
            {
                UIMessage.SendLogger($"跨日补推礼包活动 {id} 失败：{error.Message}");
            }
        }
        stamp.Day = today;
        UIMessage.SendLogger($"跨日补推礼包活动状态：演员={role.ActorId} 日键={today}。");
    }

    /// <summary>列出跨日后需要整包补推的礼包活动：type65开服特惠/直购与庆典礼包。</summary>
    /// <param name="role">角色事实。</param><param name="config">固定配置。</param>
    /// <returns>已开放的活动编号。</returns>
    private static IEnumerable<int> GiftActivityIds(RoleInfo role, GameConfig config)
    {
        foreach (int id in ActivityHelper.CandidateIds(config))
        {
            bool gift = ActivityType65Helper.IsSupported(config, id) ||
                        CelebrationGiftHelper.Ids.Contains(id);
            if (gift && ActivityHelper.IsOpen(role, config, id))
                yield return id;
        }
    }

    /// <summary>按真实时间查询消息回复当前Unix秒。</summary>
    /// <param name="session">当前会话。</param><param name="request">已验证的空时间请求。</param>
    /// <returns>时间发送完成的任务。</returns>
    private Task QueryServerTimeAsync(ClientSession session, Protocol.c2sServerTime request) =>
        SendAsync(session, 0, 14, ServerTime());

    /// <summary>回复固定主包的协议摘要。</summary>
    /// <param name="session">当前会话。</param><param name="request">已验证的空摘要请求。</param>
    /// <returns>摘要发送完成的任务。</returns>
    private Task QueryProtocolHashAsync(ClientSession session, Protocol.c2sMd5Req request) =>
        SendAsync(session, 0, 91, ProtocolHash());

    /// <summary>回复独立持久化的额外等级，供客户端还原普通经验等级。</summary>
    /// <param name="session">当前会话。</param><param name="request">已验证的空额外等级请求。</param>
    /// <returns>额外等级发送完成的任务。</returns>
    private Task QueryAbsoluteLevelAsync(ClientSession session, Protocol.c2sAbsoluteLvInfo request) =>
        SendAsync(session, 0, 92, PacketHelper.Result(ExpHelper.ExtraLevels(roles.Get(session))));

    /// <summary>恢复攻略持久查看记录，再用两个空GameString结束本次设置读取。</summary>
    /// <param name="session">当前会话。</param><returns>客户端数据发送完成的任务。</returns>
    private async Task QueryClientDataAsync(ClientSession session)
    {
        await SendStrongerClientDataAsync(session, roles.Get(session));
        await SendRuneLandRemindAsync(session, roles.Get(session));
        await SendAsync(session, 0, 61, EmptyClientData());
    }

    /// <summary>回复当前连接的在线秒数，不补计离线时间。</summary>
    /// <param name="session">当前会话。</param><returns>在线时间发送完成的任务。</returns>
    private Task QueryOnlineTimeAsync(ClientSession session) => SendAsync(session, 0, 89,
        Integers((int)Math.Min(int.MaxValue, DateTimeOffset.UtcNow.ToUnixTimeSeconds() - session.LoginAt)));

    /// <summary>回复当前未持久化历史培养穿戴记录的真实空状态。</summary>
    /// <param name="session">当前会话。</param><returns>记录数量发送完成的任务。</returns>
    private Task QueryEquipmentHistoryAsync(ClientSession session) => SendAsync(session, 4, 141, Integers(0));

    /// <summary>编码 Actor.postInit 使用的双句柄、姓名、经验和六个整数字段。</summary>
    /// <param name="role">可信角色快照。</param><returns>自定义 Actor 初始化正文。</returns>
    private static byte[] ActorState(RoleInfo role)
    {
        using GameByteWriter writer = new();
        writer.Double(MasterHandle(role));
        writer.Double(role.ActorId);
        writer.String(role.Name);
        writer.Double(role.Exp);
        writer.Int(role.ServerId);
        writer.Int(ExpHelper.DisplayLevel(role));
        writer.Int((int)Math.Min(role.CreatedAt, int.MaxValue));
        // 主会话第65行首次Actor初始化的powerRank为-1；当前未接入排行榜。
        writer.Int(-1);
        writer.Int(role.ServerId);
        writer.Int(0);
        return writer.ToArray();
    }

    /// <summary>编码唯一主角色及职业攻击上限power，不把账号角色槽误当作游戏内英雄列表。</summary>
    /// <param name="role">当前选择的角色。</param><returns>主角色属性初始化正文。</returns>
    private static byte[] SubRoleState(RoleInfo role)
    {
        using GameByteWriter writer = new();
        writer.Short(1);
        writer.Int(0);
        writer.Int(0);
        writer.Int(role.Job);
        writer.Int(role.Sex);
        // SubRoleData.parser在四个int之后读取独立double power。
        writer.Double(RoleAttrHelper.GetPower(role));
        (int Type, double Value)[] attributes = Attributes(role);
        writer.Short((short)attributes.Length);
        foreach ((int type, double value) in attributes)
        {
            writer.Int(type);
            writer.Double(value);
        }
        writer.Short(0);
        writer.Int(ExpHelper.DisplayLevel(role));
        writer.Int((int)Math.Min(role.Exp, int.MaxValue));
        writer.Int(0);
        writer.Int(0);
        return writer.ToArray();
    }

    /// <summary>按客户端属性编号发送统一重算结果，当前血蓝从角色事实读取。</summary>
    /// <param name="role">当前角色资源值。</param><returns>客户端枚举编号和属性值数组。</returns>
    private static (int Type, double Value)[] Attributes(RoleInfo role) =>
        role.Game.Attributes
            .Where(pair => pair.Key != 171)
            .Select(pair => (Type: pair.Key, Value:
                pair.Key == 0 ? (double)role.Hp : pair.Key == 1 ? role.Mp : pair.Value))
            .OrderBy(pair => pair.Type).ToArray();

    /// <summary>编码实体属性或表现属性中的一个 type/value 项。</summary>
    /// <param name="type">属性或表现编号。</param><param name="value">对应数值。</param>
    /// <returns>attrProto 正文。</returns>
    private static byte[] Attribute(int type, double value) => PacketHelper.Write(output =>
    {
        PacketHelper.Int(output, 1, type);
        PacketHelper.Double(output, 2, value);
    });

    /// <summary>编码 Role 类型实体，配置角色索引固定零，归属和数据库编号分别填写。</summary>
    /// <param name="role">可信角色快照。</param><returns>包含实体的 s2cEntityAppear 正文。</returns>
    private byte[] EntityState(RoleInfo role) => PacketHelper.Write(output =>
        PacketHelper.Nested(output, 1, PacketHelper.Write(entity =>
        {
            PacketHelper.Int(entity, 1, 2);
            PacketHelper.Double(entity, 2, EntityHandle(role));
            PacketHelper.Double(entity, 3, 0);
            PacketHelper.Double(entity, 4, MasterHandle(role));
            PacketHelper.Int(entity, 5, role.X);
            PacketHelper.Int(entity, 6, role.Y);
            PacketHelper.Int(entity, 7, role.Direction);
            foreach ((int type, double value) in Attributes(role))
                PacketHelper.Nested(entity, 8, Attribute(type, value));
            PacketHelper.Int(entity, 10, 0);
            PacketHelper.Text(entity, 11, role.Name);
            // MonsterData 从 propertyList 读取方向、外观、职业等表现字段。
            foreach ((int type, double value) in Appearance(role))
                PacketHelper.Nested(entity, 13, Attribute(type, value));
            PacketHelper.Double(entity, 14, role.ActorId);
            PacketHelper.Text(entity, 15, role.Name);
            PacketHelper.Int(entity, 16, role.ServerId);
        })));

    /// <summary>编码本地S254/1公共日历，仅供攻城、行会及赛季读取，不改原客户端协议映射。</summary>
    /// <returns>一个小端double表示配置开服时间的UTC Unix秒，整数秒可精确表示。</returns>
    private byte[] WorldOpenState()
    {
        // 独立日期随准确会话初始化推送，不通过启动HTTP接口或个人0/23字段转存。
        using GameByteWriter writer = new();
        writer.Double(config.ServerOpenTime.ToUnixTimeSeconds());
        return writer.ToArray();
    }

    /// <summary>沿原0/23布局编码个人建角日历；攻城、行会、赛季读取独立S254/1配置日历。</summary>
    /// <param name="role">已保存建角时间的当前角色。</param>
    /// <param name="personalDay">调用方同次捕获的个人日，同时用于连接已发标记，避免跨零点漏刷新。</param>
    /// <returns>九个小端整数构成的个人开服状态正文。</returns>
    private byte[] ServerOpenState(RoleInfo role, int personalDay)
    {
        DateTimeOffset personalTime = role.PersonalOpenTime;
        int opened = checked((int)role.CreatedAt);
        int midnight = checked((int)new DateTimeOffset(personalTime.Date, personalTime.Offset)
            .ToUnixTimeSeconds());
        // 主会话1123行及GameServer.openDayAddOne确认首int从零计数；第二int是上海开服日零点。
        // 第八个int是客户端 GameServer.kfServerSmallTime（跨服组最小开服天数）。
        // OpenSystemConfig 里 891~898（寻龙大典等）的 crossMinOpenDay=15 直接拿它比拼，
        // 该位长期发0会让入口永远判定未开放并提示“跨服组所有服务器达到15天开启寻龙大典”；
        // 本地单服即本服开服日，跨服组最小天数等同本服。
        return Integers(Math.Max(0, personalDay - 1), midnight, 0, 0, 0, 0, 0,
            Math.Max(1, config.ServerOpenDay), opened);
    }

    /// <summary>编码客户端要求的 Unix 秒时间消息。</summary>
    /// <returns>s2cServerTime 正文。</returns>
    private static byte[] ServerTime() => PacketHelper.Result((int)DateTimeOffset.UtcNow.ToUnixTimeSeconds());

    /// <summary>返回导入快照主包的协议摘要，客户端会进行严格比对。</summary>
    /// <returns>s2cMd5Sync 正文。</returns>
    private byte[] ProtocolHash() => PacketHelper.Write(output =>
        PacketHelper.Text(output, 1, settings.Client.ProtoMd5));

    /// <summary>以两个空字符串明确结束当前无持久客户端设置的数据查询。</summary>
    /// <returns>合法的空客户端数据完成正文。</returns>
    private static byte[] EmptyClientData()
    {
        using GameByteWriter writer = new();
        writer.String("");
        writer.String("");
        return writer.ToArray();
    }

    /// <summary>编码角色JSON中的全部已持久货币余额。</summary>
    /// <param name="role">货币存档快照。</param><returns>两种货币的当前值正文。</returns>
    private static byte[] CurrencyState(RoleInfo role)
    {
        using GameByteWriter writer = new();
        writer.Int(role.Game.Currencies.Count);
        foreach (CurrencyInfo currency in role.Game.Currencies.OrderBy(item => item.Type))
        {
            writer.Int(currency.Type);
            writer.Double(currency.Amount);
        }
        return writer.ToArray();
    }

    /// <summary>上线统一回收重复或获得即生效道具，避免客户端本地拦截后长期占用背包。</summary>
    /// <param name="session">已持有账号门的入游会话。</param>
    /// <param name="role">当前已提交角色事实。</param>
    /// <returns>回收提交后的最新角色事实。</returns>
    private async Task<RoleInfo> RecycleLoginItemsAsync(ClientSession session, RoleInfo role)
    {
        // 背包里的获得即生效飞剑道具折算成技能、球上限或限时特权。
        if (FlyingSwordHelper.HasAutomaticItems(role))
            role = await CommitGameplayAsync(session,
                candidate => FlyingSwordHelper.ExchangeAutomaticItems(candidate));
        // 已激活紫霄剑客、北冥道剑等装扮道具按每件1万非流通灵符回收。
        if (DressHelper.HasRecyclableActivatedItems(role))
            role = await CommitGameplayAsync(session,
                candidate => DressHelper.RecycleActivatedItems(candidate, config));
        // 终极武器/铠甲宝箱已接通服务端按35~70阶抽取（ItemUseHelper.UseUltimateBox），
        // 不再在登录时回收，保留在背包供玩家主动开启。
        return role;
    }

    /// <summary>按自定义协议依次写入小端 int32。</summary>
    /// <param name="values">依次写入的值。</param><returns>小端整数正文。</returns>
    private static byte[] Integers(params int[] values)
    {
        using GameByteWriter writer = new();
        foreach (int value in values)
            writer.Int(value);
        return writer.ToArray();
    }

    /// <summary>下发限时礼包、无忧礼包、特权礼包三套面板状态。</summary>
    /// <param name="session">准确会话。</param><param name="role">角色事实。</param>
    /// <returns>三条推送完成。</returns>
    private Task SendGiftPanelStatesAsync(ClientSession session, RoleInfo role)
    {
        UIMessage.SendLogger("礼包面板下发 限时礼包/无忧礼包/特权礼包");
        return SendGiftPanelStatesCoreAsync(session, role);
    }

    /// <summary>依次发送三条面板状态，保持登录链路里其它推送的顺序不变。</summary>
    /// <param name="session">准确会话。</param><param name="role">角色事实。</param>
    /// <returns>三条推送完成。</returns>
    private async Task SendGiftPanelStatesCoreAsync(ClientSession session, RoleInfo role)
    {
        // 客户端 GiftCC 的注册是 regNetMsg(60, postTimeLimitGift) 收列表、
        // regNetMsg(64, doTimeLimitGiftId) 只收单个礼包编号弹窗；列表必须走 60，
        // 走 64 会被当成「礼包 id=时间戳」的单体通知丢掉，面板永远是 0 条。
        await SendAsync(session, 27, 60, GiftPanelStateHelper.TimeLimitBody(role, config));
        await CompensateEasyGiftExtRewardAsync(session);
        await SendAsync(session, 27, 42, GiftPanelStateHelper.EasyGiftBody(role, config));
        await SendAsync(session, 27, 100, GiftPanelStateHelper.PrivilegeGiftBody(role, config));
    }

    /// <summary>一次性补发无忧礼包漏发的 extReward1。</summary>
    /// <remarks>
    /// 旧实现只发 EasyGiftConfig.reward(礼包道具 615010)，面板上展示的月卡/犒赏类大额奖励
    /// 写在 extReward1 里没有发，玩家反馈「买了背包里没东西」。这里对已经买过的角色补一次差额，
    /// 用计数器 easygift-ext-compensated 保证只补一次；补过之后新购买由 Buy 正常一并发放。
    /// 补发必须走 roles.Update 提交，而且不能因为背包满把整次登录打断：
    /// 主包放不下时改投邮件，玩家清包后领取即可。
    /// </remarks>
    /// <param name="session">已持有账号门的入游会话。</param>
    private async Task CompensateEasyGiftExtRewardAsync(ClientSession session)
    {
        const string Marker = "easygift-ext-compensated";
        const string DeliveryKey = "easygift-ext-compensate:1";
        RoleInfo role = roles.Get(session);
        if (role.Game.Counters.ContainsKey(Marker))
            return;
        int payId = 0;
        RewardInfo[]? extra = null;
        foreach (JsonProperty property in config.Table("EasyGiftConfig").EnumerateObject())
        {
            if (property.Value.ValueKind != JsonValueKind.Object)
                continue;
            payId = RechargePurchaseHelper.Int(property.Value, "payId");
            string prefix = $"misc-recharge:{MiscRechargeGiftHelper.EasyGift}:{payId}:";
            bool bought = role.Game.Counters.Any(counter => counter.Value > 0 &&
                counter.Key.StartsWith(prefix, StringComparison.Ordinal));
            if (!bought)
                continue;
            if (property.Value.TryGetProperty("extReward1", out JsonElement reward) &&
                reward.ValueKind == JsonValueKind.Array)
                extra = RechargePurchaseHelper.ReadRewards(role, reward);
            break;
        }
        if (extra is null || extra.Length == 0)
        {
            // 没有买过（或该档没有 extReward1）：只落标记，避免每次登录重扫。
            await CommitGameplayAsync(session, candidate => candidate.Game.Counters[Marker] = 1, notify: false);
            return;
        }
        // 先在同一份快照上试算：能放下就直接入包，放不下改投邮件，绝不因为满包取消登录。
        RewardInfo[] rewards = extra;
        bool mail = false;
        await CommitGameplayAsync(session, candidate =>
        {
            bool fits = rewards.All(reward => reward.Type != 1 || reward.Count > int.MaxValue ||
                BagHelper.CanReceive(candidate, config,
                    new ItemInfo { ItemId = reward.Id, Count = (int)reward.Count }, 1));
            if (fits)
                RewardHelper.Apply(candidate, config, rewards);
            else
            {
                MailHelper.Add(candidate, config, DeliveryKey, "无忧礼包补发奖励",
                    "主背包已满，无忧礼包漏发的奖励已寄存在邮件中，清理背包后领取即可。", rewards, 0);
                mail = true;
            }
            candidate.Game.Counters[Marker] = 1;
        }, notify: false);
        UIMessage.SendLogger(mail
            ? $"无忧礼包补发 extReward1 payId={payId} 背包已满，改投邮件"
            : $"无忧礼包补发 extReward1 payId={payId}");
    }
}
