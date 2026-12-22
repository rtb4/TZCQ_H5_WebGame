(function (global) {
    "use strict";

    // 只适配本地第二阶段；原始采集对象及正式客户端文件保持只读。
    if (global.localServerStage !== 2 || global.location.pathname !== "/game") {
        return;
    }

    // 依据 h32/1402 主包 SHA256：
    // 9589ea2b96a06fcff0190e214b810ad210505ecf9a4909e9cb911628e846cf03。
    const guide = global.GuideUtils && global.GuideUtils.prototype;
    const normal = global.GuideNormal && global.GuideNormal.prototype;
    const guider = global.GameGuider;
    const ai = global.AiMgr;
    const userFb = global.UserFb && global.UserFb.prototype;
    const userFb2 = global.UserFb2 && global.UserFb2.prototype;
    const userTask = global.UserTask && global.UserTask.prototype;
    const sdk = global.SDK;

    /// <summary>修改前确认固定快照的方法存在，版本变化时保留明确启动错误。</summary>
    /// <param name="owner">客户端导出的类或原型。</param>
    /// <param name="name">必须存在的方法名。</param>
    /// <param name="label">用于诊断的客户端类名。</param>
    /// <returns>原始方法。</returns>
    function requireMethod(owner, name, label) {
        if (!owner || typeof owner[name] !== "function") {
            throw new Error("本地第二阶段适配与客户端不匹配：" + label + "." + name);
        }
        return owner[name];
    }

    /// <summary>把适配层的临时诊断写入服务端同一份日志，便于定位“点了没反应”。</summary>
    /// <param name="message">诊断文本。</param>
    function localDiag(message) {
        try {
            fetch("/api/client-diag", {
                method: "POST",
                headers: { "Content-Type": "text/plain" },
                body: "适配诊断 " + String(message || "").slice(0, 800)
            }).catch(function () { });
        } catch (e) { /* 上报失败不影响游戏 */ }
    }

    // 适配脚本自身抛错时 boot 只会提示“本地客户端适配未完成”，浏览器控制台看不到原因。
    // 在文件最开始就装一个错误转发，保证后续任何一步失败都能落进服务端日志。
    try {
        global.addEventListener("error", function (event) {
            localDiag("适配加载异常 " + (event.message || "") + " @" + (event.lineno || 0));
        });
    } catch (e) { /* 忽略 */ }

    // 龙宫一键寻宝的原生前置检查会把部分活动背包中的龙鳞罗盘读成0并误报"没道具"。
    // 这里只在该点击/连续抽帧内绕过客户端预估，25/126仍由服务端扣道具和校验不足，
    // 不伪造背包、不跳过服务端消耗；没有罗盘时服务端仍会拒绝。
    const dragonCompassId = 360000;
    const dragonTreasureActivities = new Set([46, 1311]);
    function hasDragonCompassCost(cost) {
        if (!cost) return false;
        const rows = Array.isArray(cost) ? cost : [cost];
        return rows.some(row => row && Number(row.id) === dragonCompassId);
    }
    function runWithDragonCompassBypass(action) {
        const previousEnough = userBagProto.isConsumeEnough;
        const previousCount = userBagProto.getGoodsCount;
        userBagProto.isConsumeEnough = function (cost) {
            if (hasDragonCompassCost(cost)) return true;
            return previousEnough.apply(this, arguments);
        };
        userBagProto.getGoodsCount = function (type, id) {
            const value = previousCount.apply(this, arguments);
            if (Number(id) === dragonCompassId && Number(value) < 1) return 1;
            return value;
        };
        try { return action(); }
        finally {
            userBagProto.isConsumeEnough = previousEnough;
            userBagProto.getGoodsCount = previousCount;
        }
    }

    // 先检查全部入口，避免检查到一半才留下部分安装的适配。
    const initializeGuide = requireMethod(guide, "init", "GuideUtils");
    requireMethod(guide, "firstShow", "GuideUtils");
    requireMethod(guide, "show", "GuideUtils");
    requireMethod(normal, "showGuid", "GuideNormal");
    requireMethod(normal, "showNormal", "GuideNormal");
    requireMethod(guider, "continueWelcome", "GameGuider");
    const taskGuidance = requireMethod(guider, "taskGuidance", "GameGuider");
    const goAtkMonster = requireMethod(guider, "goAtkMonster", "GameGuider");
    const onEnterScene = requireMethod(guider && guider.prototype, "onEnterScene", "GameGuider");
    const setAutoFindEnemy = requireMethod(ai, "setAutoFindEnemy", "AiMgr");
    requireMethod(ai, "openNpcWin", "AiMgr");
    const enterFb = requireMethod(userFb, "sendEnterFb", "UserFb");
    requireMethod(userFb2, "sendTrans", "UserFb2");
    const itemUse = global.ItemUseCC;
    const comUseItem = requireMethod(itemUse, "comUse", "ItemUseCC");
    const itemDataProto = global.ItemData && global.ItemData.prototype;
    const canUseItem = requireMethod(itemDataProto, "canUse", "ItemData");
    requireMethod(global.UserTask, "ins", "UserTask");
    requireMethod(userTask, "getAchieveByTaskId", "UserTask");
    requireMethod(sdk, "huaweiQuickGameReport", "SDK");
    requireMethod(global, "showLocalMessage", "window");
    if (!global.GlobalConfig || !global.GameMap) {
        throw new Error("本地第二阶段适配缺少配置或地图入口");
    }
    if (!Array.isArray(global.localMapCatalog)) {
        throw new Error("本地服务未提供地图目录");
    }
    if (!Array.isArray(global.localCombatSkillIds)) {
        throw new Error("本地服务未提供技能执行范围");
    }
    const combatSkills = new Set(global.localCombatSkillIds.map(Number));
    const checkOpenSystem = requireMethod(global.OpenSystem, "checkSysOpen", "OpenSystem");
    /// <summary>本地飞剑及降临使用个人首日，不沿用原服分服及9666哨兵。</summary>
    /// <param name="id">客户端系统编号。</param><returns>当前本地资格或原系统判定。</returns>
    global.OpenSystem.checkSysOpen = function (id) {
        if (Number(id) === 878 || Number(id) === 955) {
            return Number(global.GameServer.openDayAddOne) >= 1;
        }
        return checkOpenSystem.apply(this, arguments);
    };

    // 盘古·神魂令(10280)的useType=0且没有jumpUse，原生ItemData.canUse直接返回false，
    // 双击不会进入ItemUseCC.comUse，服务端连3/x都收不到。这里只给该凭证补一个本地入口：
    // 连续双击依次前往轮回地狱/血煞魔域/幽冥鬼域，均通过已有1/68副本进入协议；
    // 地图白名单在服务端MapEntryHelper.IsLocalFairyland放行，不消耗道具。
    const pandoraTicketMaps = [52001, 52004, 52010];
    const pandoraTicketNames = ["轮回地狱", "血煞魔域", "幽冥鬼域"];
    let pandoraTicketCursor = 0;

    // 本地展示箱/自选箱：只有awardPreview、useType=0，原生ItemData.canUse直接false，
    // 双击不会进入comUse，服务端收不到3/8。这里补本地可用并在comUse里走通用使用发包
    // iBag.sendUseItemByUid，服务端按完整预览候选随机发一件（职业天赋丹/哪吒魔装/天魔蚀刻等）。
    // 360115直通异界30层：useType=0且只有awardPreview，原生canUse=false；
    // 服务端按固定255张异界通行证(360105)发放，预览里的30层BOSS奖励不直接赠送。
    const localPreviewGifts = new Set([
        2010700, 2070201, 2070202, 2070203, 2010699, 2010740, 2010741,
        // 背包里名称直接叫“≮盘古≯装备”和“盘古神戒”的两只无useType展示箱，
        // 原生双击同样不会发包；服务端已把它们加入预览随机发货白名单。
        2010000, 2010751,
        300222, 370699, 10768, 360115,
        // 法象宝箱：10076~10079初/中/高/超级宝箱无awardPreview，440901~440910始祖宝箱的
        // 概率文案是"1阶始祖法象：40%"而非标准"X%概率获得NAME"，原生预览窗口解析失败时
        // 双击无反应。服务端Use链路已验证可用，这里直接走sendLocalUse发包。
        10076, 10077, 10078, 10079,
        440901, 440902, 440903, 440904, 440905,
        440906, 440907, 440908, 440909, 440910,
        // 千亿礼盒(12059)：useType=0、只有awardPreview+jumpUse{type:10,jump:1066}，
        // 原生ItemData.canUse直接false，双击连3/14都不会发；服务端UseQianyiGiftBox的权重表
        // 已经就位，这里补本地可用入口即可真正开出奖励。
        12059
    ]);
    // 成长材料类道具（天师咒法13431~13436、单件天魔蚀刻10760~10767）原生useType=0且是
    // 成长系统的cost材料，双击无反应。这些道具在GainItemConfig有产出面板，双击跳到对应界面。
    const localGainJumpItems = new Set([
        13431, 13432, 13433, 13434, 13435, 13436,
        10760, 10761, 10762, 10763, 10764, 10765, 10766, 10767
    ]);
    // 热血神剑五阶神玉(275004/275000/275001/275002/275003)与第一/第二众神觉醒
    // (571002/571018)全部useType=0，原生ItemData.canUse直接false，双击既不弹窗也不发3/8，
    // 服务端日志一条都没有。装备/觉醒逻辑都在服务端(BloodSwordHelper/GodHallHelper)，
    // 这里直接放行并走sendLocalUse，让服务端给出真实结果或拒绝原因。
    const localForcedUseItems = new Set([
        275004, 275000, 275001, 275002, 275003,
        273501, 273500, 273502, 273503, 273504,
        100022, 100036, 100037, 100038, 100039, 100040,
        270351, 270352, 270353, 270354, 270355, 270356, 270357, 270358,
        10727, 10728,
        571002, 571018
    ]);
    function sendLocalUse(itemData) {        const bag = global.UserBag && global.UserBag.ins && global.UserBag.ins();
        if (!bag || typeof bag.sendUseItemByUid !== "function") return false;
        const handle = itemData.handle;
        if (handle === undefined || handle === null) return false;
        // 第三个参数是RoleIdType枚举（role=0、hero=1），不是角色实例ID。
        // 原生sendUseItemByUid默认即RoleIdType.role；此前传itemDescConfig.roleId或1，
        // 服务端3/18按“roleId!=0”直接拒绝，表现为“当前道具使用参数尚未支持”。
        const roleType = global.RoleIdType && typeof global.RoleIdType.role === "number"
            ? global.RoleIdType.role : 0;
        const bagType = itemData.bagType === undefined || itemData.bagType === null ? 1 : itemData.bagType;
        bag.sendUseItemByUid(handle, 1, roleType, bagType);
        return true;
    }
    itemDataProto.canUse = function () {
        const id = Number(this && this.configID);
        if (id === 10280 || localPreviewGifts.has(id) || localGainJumpItems.has(id) ||
            localForcedUseItems.has(id)) return true;
        return canUseItem.apply(this, arguments);
    };
    itemDataProto.canUse.funcallname = canUseItem.funcallname;
    // 装备部位配置缺失保护：天之四灵/四瑞（210106~210606，pos 101~106）、仙环直升卡(243)、
    // 麒麟臂直升卡(369) 的 ItemDescConfig.pos 或 itemConfig.useArg.pos 指向固定客户端配置
    // EquipTypeConfig 里根本不存在的部位（该表键位是 0~14、117~121、132~146、227~238…
    // 没有 101~106/243/369）。ItemUseCC.dealSpTypeUse 在“部位未解锁”分支里直接读
    // EquipTypeConfig[部位].name，读到 undefined 就抛
    // “Cannot read properties of undefined (reading 'name')”，点使用立刻弹异常框。
    // 这里在进入原生使用链前先判断部位是否有配置，没有就提示并保留道具，不发任何请求。
    const equipTypeTable = () => (global.iConf && global.iConf.EquipTypeConfig) || null;
    // 神兽装备十二槽：EquipTypeBaseConfig.petEquipPosArr 明确 [101..112] 是神兽装备槽，
    // 210106夫诸/210206青龙/210306朱雀/210406白虎/210506玄武/210606貔貅 的 ItemDescConfig.pos
    // 就落在这段里，EquipConfig 也带完整 baseAttr。但本版 EquipTypeConfig 没有这十二行，
    // 于是双击装备读 name 抛异常、连穿戴请求都发不出去。这里补最小合成行（只有名字与图标，
    // 不声明 cost/taskLimit/fnopenLimit 任何门槛），服务端 127/11 同步下发这十二槽为已开放。
    // 注意：本版客户端没有神兽装备界面，穿上后属性生效但界面上看不到格子，也无法手动卸下。
    const petEquipNames = { 101: "青龙", 102: "朱雀", 103: "白虎", 104: "玄武", 105: "貔貅", 106: "夫诸" };
    function ensurePetEquipSlots() {
        const table = equipTypeTable();
        if (!table) return false;
        for (let pos = 101; pos <= 112; pos++) {
            if (table[pos]) continue;
            table[pos] = {
                pos: pos,
                name: petEquipNames[pos] || "神兽装备" + (pos - 100),
                defaultImg: "equip_shadow0",
                showInChat: 1,
                attackedDropWear: 0
            };
        }
        return true;
    }
    ensurePetEquipSlots();
    const hasSlotConfig = pos => Boolean(equipTypeTable() && equipTypeTable()[pos]);
    /// <summary>找出道具要穿戴的部位中客户端没有配置的那一个。</summary>
    /// <param name="itemData">背包道具实例。</param><returns>缺失部位号，正常时为 null。</returns>
    function missingEquipPos(itemData) {
        if (!itemData) return null;
        ensurePetEquipSlots();
        const desc = itemData.itemDescConfig;
        if (desc && Number(desc.type) === 0 && Array.isArray(desc.pos)) {
            for (const pos of desc.pos) if (!hasSlotConfig(pos)) return pos;
        }
        const item = itemData.itemConfig || {};
        const useType = Number(item.useType);
        if (useType === 50 || useType === 53) {
            const args = Array.isArray(item.useArg) ? item.useArg : (item.useArg ? [item.useArg] : []);
            for (const arg of args) {
                if (arg && arg.pos !== undefined && !hasSlotConfig(arg.pos)) return arg.pos;
            }
        }
        return null;
    }
    itemUse.comUse = function (itemData) {
        const id = itemData && Number(itemData.configID);
        const missingPos = missingEquipPos(itemData);
        if (missingPos !== null) {
            const label = (itemData.itemConfig && itemData.itemConfig.name) || String(id);
            global.showLocalMessage("装备部位" + missingPos + "（" + label +
                "）在当前客户端配置里不存在，本版无法穿戴，道具已保留");
            return false;
        }
        if (id === 10280) {
            const slot = pandoraTicketCursor++ % pandoraTicketMaps.length;
            const map = pandoraTicketMaps[slot];
            global.showLocalMessage("盘古·神魂令：前往" + pandoraTicketNames[slot]);
            if (global.UserFb && global.UserFb.ins) {
                global.UserFb.ins().sendEnterFb(map, map);
            }
            return true;
        }
        if (localPreviewGifts.has(id)) {
            return sendLocalUse(itemData);
        }
        if (localForcedUseItems.has(id)) {
            return sendLocalUse(itemData);
        }
        if (localGainJumpItems.has(id)) {
            // 咒法/蚀刻是成长系统材料，双击跳到GainItemConfig登记的产出面板：
            // 13431~13436天师咒法→1452天师伏妖，10760~10767天魔蚀刻→1402天魔祭坛。
            const gainId = id >= 10760 && id <= 10767 ? 1402 : 1452;
            if (global.GlobalFun && typeof global.GlobalFun.gainItemTap === "function") {
                global.GlobalFun.gainItemTap(gainId);
            } else if (global.showLocalMessage) {
                global.showLocalMessage("请在对应成长界面使用：" + (itemData.itemConfig && itemData.itemConfig.name || id));
            }
            return true;
        }
        return comUseItem.apply(this, arguments);
    };
    itemUse.comUse.funcallname = comUseItem.funcallname;

    // 快捷使用、自动使用等入口会绕过 comUse 直接调 ItemUseCC.dealSpTypeUse，
    // 同一个“部位无配置”异常在那里也会抛，这里在原函数上再兜一层。
    const dealOwner = typeof itemUse.dealSpTypeUse === "function" ? itemUse
        : (itemUse.prototype && typeof itemUse.prototype.dealSpTypeUse === "function" ? itemUse.prototype : null);
    const dealSpTypeUse = dealOwner && dealOwner.dealSpTypeUse;
    if (dealSpTypeUse) {
        dealOwner.dealSpTypeUse = function (itemData) {
            const missingPos = missingEquipPos(itemData);
            if (missingPos !== null) {
                const label = (itemData && itemData.itemConfig && itemData.itemConfig.name) ||
                    String(itemData && itemData.configID);
                global.showLocalMessage("装备部位" + missingPos + "（" + label +
                    "）在当前客户端配置里不存在，本版无法穿戴，道具已保留");
                return false;
            }
            return dealSpTypeUse.apply(this, arguments);
        };
        dealOwner.dealSpTypeUse.funcallname = dealSpTypeUse.funcallname;
    }

    const fiveElementGiftRule = global.FiveElementGiftRule && global.FiveElementGiftRule.prototype;
    const showFiveElementGift = requireMethod(fiveElementGiftRule, "checkShowIcon", "FiveElementGiftRule");
    const checkFiveElementEquipCount = requireMethod(
        fiveElementGiftRule,
        "checkEquipNumEnoughByType",
        "FiveElementGiftRule"
    );
    /// <summary>五行礼包按个人第7日切入终身特权，购买与抽奖事实不随入口切换重置。</summary>
    /// <returns>当前入口是否显示；其余同类入口沿原规则。</returns>
    fiveElementGiftRule.checkShowIcon = function () {
        if (Number(this.conf.id) !== 254 && Number(this.conf.id) !== 308) {
            return showFiveElementGift.apply(this, arguments);
        }
        const data = this.cc.lotteryData[1];
        // 图标系统696负责入口显示，窗口546另要求642；两层门槛都满足才显示可用入口。
        if (!data || !global.OpenSystem.checkSysOpen(696) ||
            !global.OpenSystem.checkSysOpen(642)) return false;
        if (this.cc.isAllBuy(1) && data.lotteryTime <= 0 && this.cc.isExtRewardClaimed(1)) {
            return false;
        }
        // 保留原生按五颗/四颗灵珠分流的门槛，仅增加个人第7日的入口切换。
        const hasRequiredEquipment = checkFiveElementEquipCount.call(this, 1);
        const inCollection = Number(global.GameServer.openDayAddOne) >= Number(this.conf.changeDay);
        const isCollectionEntry = Boolean(this.conf.storageId);
        return inCollection === isCollectionEntry && (isCollectionEntry
            ? hasRequiredEquipment
            : !hasRequiredEquipment);
    };
    const activityType8Data = global.ActivityType8Data && global.ActivityType8Data.prototype;
    const getInvestmentTabData = requireMethod(activityType8Data, "getTabData1", "ActivityType8Data");
    /// <summary>飞剑投资角标只反映服务端确认的档位购买事实。</summary>
    /// <returns>修正活动578角标后的投资档位；其他type8活动沿客户端原规则。</returns>
    activityType8Data.getTabData1 = function () {
        const tabs = getInvestmentTabData.apply(this, arguments);
        if (Number(this.id) !== 578) return tabs;
        return tabs.map(function (tab) {
            const state = this.singleDataArr && this.singleDataArr[tab.index];
            // S25/7即使未购买也会下发档位状态，不能把状态对象存在误判为已购买。
            return Object.assign({}, tab, { imgTab: state && Number(state.isBuy) === 1 ? tab.imgTab : "" });
        }, this);
    };
    activityType8Data.getTabData1.funcallname = getInvestmentTabData.funcallname;
    const openMaps = new Set(global.localMapCatalog.filter(function (map) {
        return map.canEnter === true;
    }).map(function (map) {
        return Number(map.instanceId) + "/" + Number(map.sceneId);
    }));
    const roleAi = global.RoleAiContext && global.RoleAiContext.prototype;
    const getSkillList = requireMethod(roleAi, "getSkillList", "RoleAiContext");
    const dropController = global.DropCC && global.DropCC.prototype;
    const addDrop = requireMethod(dropController, "addDrop", "DropCC");
    const readyPick = requireMethod(dropController, "readyPick", "DropCC");
    const cleanDrops = requireMethod(dropController, "clean", "DropCC");
    const getDropShowTime = requireMethod(dropController, "getShowTime", "DropCC");
    const autoPick = requireMethod(dropController, "autoPick", "DropCC");
    requireMethod(dropController, "isCanAutoPick", "DropCC");
    requireMethod(dropController, "getNearList", "DropCC");
    requireMethod(global.ThanosGloveCC, "ins", "ThanosGloveCC");
    requireMethod(global.ThanosGloveCC && global.ThanosGloveCC.prototype, "isInSnapTime", "ThanosGloveCC");
    requireMethod(global.SysSetting, "ins", "SysSetting");
    requireMethod(global.SysSetting && global.SysSetting.prototype, "isCanPick", "SysSetting");
    requireMethod(dropController, "sortFarAway", "DropCC");
    const entityData = global.EntityData && global.EntityData.prototype;
    const setEntityAttribute = requireMethod(entityData, "setAtt", "EntityData");
    requireMethod(entityData, "getAtt", "EntityData");
    const entitySystem = global.EntitySys && global.EntitySys.prototype;
    requireMethod(global.EntitySys, "ins", "EntitySys");
    requireMethod(entitySystem, "postMyHpChange", "EntitySys");
    requireMethod(entitySystem, "postOtherHpChange", "EntitySys");
    requireMethod(entitySystem, "postMyMpChange", "EntitySys");
    const userSkill = global.UserSkill && global.UserSkill.prototype;
    const postSkillUseList = requireMethod(userSkill, "postSkillUseList", "UserSkill");
    requireMethod(userSkill, "cleanSkillList", "UserSkill");
    const recharge = global.Recharge && global.Recharge.prototype;
    requireMethod(recharge, "getRealDayNum", "Recharge");
    // 跨服战令（BattlePassCC，系统9的S2C/C2S 82）：原服“30元/98元”两档走充值通道，
    // 本服没有支付通道，改为用“黄金”抵扣直接购买；价格取商品配置的rmb，1黄金抵1元，
    // 与服务端CrossBattlePassHelper.VoucherPerRmb一致（绑定黄金/黄金/如意宝钱任一足额，不混币）。
    // 购买成功后服务端回推82，面板updateBuy按cc.isBuyAdvanced/isBuySupreme把按钮换成“已购买”。
    const showReCharge = requireMethod(recharge, "showReCharge", "Recharge");
    recharge.showReCharge = function (payId) {
        const conf = global.iConf && global.iConf.CrossBattlePassbaseConfig;
        const cc = global.getSys && global.getSys("BattlePassCC");
        if (conf && cc && (payId === conf.advancedPayId || payId === conf.supremePayId)) {
            buyCrossBattlePassWithGold(payId, conf, cc);
            return;
        }
        return showReCharge.apply(this, arguments);
    };

    /// <summary>用本服黄金购买跨服战令，购买前用原生ComWarnWin确认价格。</summary>
    /// <param name="payId">RechargeListConfig商品号。</param>
    /// <param name="conf">CrossBattlePassbaseConfig。</param>
    /// <param name="cc">BattlePassCC实例。</param>
    function buyCrossBattlePassWithGold(payId, conf, cc) {
        const bought = payId === conf.advancedPayId ? cc.isBuyAdvanced : cc.isBuySupreme;
        if (bought) {
            global.showLocalMessage("该档战令已经购买");
            return;
        }
        const product = global.iConf.RechargeListConfig && global.iConf.RechargeListConfig[payId];
        const rmb = product ? Number(product.rmb) : 0;
        const price = rmb;
        const submit = function () {
            try {
                const bytes = cc.getBytes(82);
                bytes.writeInt(0);
                bytes.writeInt(payId);
                cc.sendToServer(bytes);
            } catch (error) {
                global.showLocalMessage("跨服战令购买协议不可用");
            }
        };
        if (typeof global.openWin !== "function" || !(price > 0)) {
            submit();
            return;
        }
        global.openWin("ComWarnWin", {
            desc: "本服不走充值通道：购买该档战令需" + price + "黄金（绑定黄金/黄金/如意宝钱任一足额），是否继续？",
            callObj: {},
            okFunc: submit,
            okFuncParams: [],
            cancelFunc: null,
            canCelFunParams: [],
            closeBtnNoUseCancelFun: true,
            btnNames: ["取消", "确定"]
        });
    }
    const dress = global.Dress && global.Dress.prototype;
    const postDressInfo = requireMethod(dress, "postInfo", "Dress");
    requireMethod(dress, "postChangeWing", "Dress");
    requireMethod(dress, "postHiddenFlySkinWearChange", "Dress");
    requireMethod(global.SubRoles, "ins", "SubRoles");
    requireMethod(global.SubRoles && global.SubRoles.prototype, "getRole", "SubRoles");
    requireMethod(global.EquipTypeAttrSystem, "ins", "EquipTypeAttrSystem");
    requireMethod(global.EquipTypeAttrSystem && global.EquipTypeAttrSystem.prototype,
        "postEquipChange", "EquipTypeAttrSystem");
    // 九转龙神九个面甲的 EquipTypeConfig.taskLimit 指向龙子主线（111/1/1、118/1/1 等），
    // 本地单服这条任务链没有接通，客户端 checkTaskLimit 恒假：龙神面板的锁图标点了没反应，
    // 127/13 也一个都不发，表现为「面甲无法逐个开启」。只对 1001~1063 放行前置任务，
    // 开启顺序与首饰总阶级仍由服务端 DragonSonUnlockHelper 逐部位校验。
    const equipSlotProto = global.EquipTypeSlotData && global.EquipTypeSlotData.prototype;
    if (equipSlotProto && typeof equipSlotProto.checkTaskLimit === "function") {
        const nativeCheckTaskLimit = equipSlotProto.checkTaskLimit;
        equipSlotProto.checkTaskLimit = function () {
            const pos = Number(this && this.pos);
            if (pos >= 1001 && pos <= 1063) return true;
            return nativeCheckTaskLimit.apply(this, arguments);
        };
    }
    // DragonSonSystem.checkCanUnlock 走的是 EquipTypeAttrSystem.checkFinishTaskLimit（按 UserTask 状态判定），
    // 同一段龙神部位的龙子主线任务同样没有接通，必须一起放行，否则锁图标点了不发包。
    const equipSystemProto = global.EquipTypeAttrSystem.prototype;
    if (typeof equipSystemProto.checkFinishTaskLimit === "function") {
        const nativeFinishTaskLimit = equipSystemProto.checkFinishTaskLimit;
        equipSystemProto.checkFinishTaskLimit = function (pos) {
            const value = Number(pos);
            if (value >= 1001 && value <= 1063) return true;
            return nativeFinishTaskLimit.apply(this, arguments);
        };
    }
    // 龙神珍宝（80 系）在客户端只有一条卸下路径：双击孔位 → DragonSonInlayGemItem.doubleClick。
    // 原生逻辑先问 getOneKeyPutOn 有没有更优宝石，有就直接 sendInlay(176)；服务端对已占孔位
    // 一律拒绝（「该孔位已镶嵌珍宝，请先卸下。」），于是双击永远走不到 sendPutOff(177)，
    // 表现为「龙神珍宝的宝石无法卸载」。这里改成：孔位已有宝石时双击先卸下，空孔位仍走原生自动镶嵌。
    const dragonSonGem = global.DragonSonInlayGemItem && global.DragonSonInlayGemItem.prototype;
    if (dragonSonGem && typeof dragonSonGem.doubleClick === "function") {
        const nativeDragonSonDoubleClick = dragonSonGem.doubleClick;
        dragonSonGem.doubleClick = function () {
            const cc = this && this.cc;
            const pos = this && this.cfg ? this.cfg.pos : null;
            if (cc && pos != null && typeof cc.sendPutOff === "function" &&
                typeof cc.getPosData === "function") {
                let occupied = false;
                try {
                    const data = cc.getPosData(pos);
                    occupied = !!data && Number(data.id) > 0;
                } catch (error) {
                    occupied = false;
                }
                if (occupied) {
                    cc.sendPutOff(pos);
                    return;
                }
            }
            return nativeDragonSonDoubleClick.apply(this, arguments);
        };
    }
    // 荒古背包（ReXueDepotWin）取格位时写死 getFillVirtualDataArr(16,0,1,200)，只渲染 1~200 格；
    // 而 BagCapacityConfig[16] 是 1000 格。荒古宝阁抽到的圣装一旦落到 200 号以后
    // （背包里件数超过 200 就会这样），在「荒古背包」里根本看不见，表现为“抽到了却没出”。
    // 这里把 16 号容器的结束格位抬到真实容量，其它容器保持原生行为。
    const bagSys = global.iBag;
    if (bagSys && typeof bagSys.getFillVirtualDataArr === "function") {
        const nativeFillVirtualDataArr = bagSys.getFillVirtualDataArr;
        bagSys.getFillVirtualDataArr = function (bagType, page, start, end) {
            if (Number(bagType) === 16) {
                const capacityConfig = global.iConf && global.iConf.BagCapacityConfig;
                const capacity = Number(capacityConfig && capacityConfig[16] &&
                    (capacityConfig[16].maxSize || capacityConfig[16].baseSize)) || 1000;
                const from = start == null || Number(start) < 0 ? 1 : Number(start);
                if (end == null || Number(end) < 0 || Number(end) - from < capacity - 1)
                    end = from + capacity - 1;
            }
            return nativeFillVirtualDataArr.call(this, bagType, page, start, end);
        };
    }
    requireMethod(global.EntityManager, "ins", "EntityManager");
    requireMethod(global.EntityManager && global.EntityManager.prototype, "getEntityByHandle", "EntityManager");
    const dropItem = global.DropItem && global.DropItem.prototype;
    const refreshDropLight = requireMethod(dropItem, "refreshLightShow", "DropItem");
    requireMethod(dropItem, "updateView", "DropItem");
    const bloodView = global.BloodDisplayView && global.BloodDisplayView.prototype;
    const showBlood = requireMethod(bloodView, "showBlood", "BloodDisplayView");
    const showBloodImage = requireMethod(bloodView, "showBloodImg", "BloodDisplayView");
    const animateBlood = requireMethod(bloodView, "playAnimation", "BloodDisplayView");
    const dharmaEntry = global.LeadFuBenBossIntoWin && global.LeadFuBenBossIntoWin.prototype;
    const openDharmaEntry = requireMethod(dharmaEntry, "open", "LeadFuBenBossIntoWin");
    const updateDharmaPrivilege = requireMethod(dharmaEntry, "onBtnPrivilege", "LeadFuBenBossIntoWin");
    requireMethod(dharmaEntry, "updateCost", "LeadFuBenBossIntoWin");
    const touchDharmaEntry = requireMethod(dharmaEntry, "onTouchTap", "LeadFuBenBossIntoWin");
    requireMethod(entitySystem, "checkSpAttr", "EntitySys");
    requireMethod(global.UserBag, "ins", "UserBag");
    const userBagProto = global.UserBag && global.UserBag.prototype;
    requireMethod(userBagProto, "isConsumeEnough", "UserBag");
    requireMethod(userBagProto, "getGoodsCount", "UserBag");
    const dragonTreasurePanel = global.OSATarget64Panel && global.OSATarget64Panel.prototype;
    const oneKeyDragonTreasure = dragonTreasurePanel
        ? requireMethod(dragonTreasurePanel, "onTreasure", "OSATarget64Panel")
        : null;
    const updateDragonTreasure = dragonTreasurePanel
        ? requireMethod(dragonTreasurePanel, "updateData", "OSATarget64Panel")
        : null;
    // 封神圣界原生走S63/2 Protobuf，本服未生成该协议；保留面板与次数展示，
    // 只把“前往挑战”改为已有的1/68入口，资格仍由HolyRealmMapHelper服务端校验。
    const sacredFbProto = global.SacredFbCC && global.SacredFbCC.prototype;
    const sacredChallenge = sacredFbProto
        ? requireMethod(sacredFbProto, "sendReqChallenge", "SacredFbCC") : null;
    requireMethod(userFb, "sendEnterSingleFb", "UserFb");
    const dragonSoulResult = global.DragonSoulFbResultWin && global.DragonSoulFbResultWin.prototype;
    const openDragonSoulResult = requireMethod(dragonSoulResult, "open", "DragonSoulFbResultWin");
    requireMethod(global.EuiUtils, "setList", "EuiUtils");
    if (dragonTreasurePanel) {
        dragonTreasurePanel.onTreasure = function () {
            // 只保留一个龙宫探宝入口后，活动编号可能落到46/1311之外的同族编号；
            // 只要面板确实是龙宫秘宝（有treasureSign），都绕过客户端对活动背包的误判，
            // 仍由服务端25/126扣罗盘并校验数量，不伪造客户端背包。
            if (!dragonTreasureActivities.has(Number(this.activityID)) && !this.treasureSign)
                return oneKeyDragonTreasure.apply(this, arguments);
            return runWithDragonCompassBypass(() => oneKeyDragonTreasure.apply(this, arguments));
        };
        dragonTreasurePanel.updateData = function (activityId) {
            // 连续寻宝已启动时，原生逻辑用同一个误判清掉定时器；服务端会继续校验真实罗盘数量。
            if (this.treasureSign)
                return runWithDragonCompassBypass(() => updateDragonTreasure.apply(this, arguments));
            return updateDragonTreasure.apply(this, arguments);
        };
    }
    if (typeof global.LocalOneShotTimer !== "function") {
        throw new Error("本地客户端缺少一次性时钟");
    }
    const pickupTimers = new WeakMap();
    const dropShowMs = 1000;
    const renderingBloodTargets = new WeakMap();
    const bloodLanes = new WeakMap();

    /// <summary>低帧时为自己造成的真实伤害保留有限飘字额度，不让移动期间的性能降级完全隐藏命中。</summary>
    /// <param name="data">原协议解析的实际伤害事件。</param>
    /// <returns>原生显示结果；玩家关闭飘字、目标类型和其他过滤仍由原方法处理。</returns>
    bloodView.showBlood = function (data) {
        if (!data || !data.source || !data.source.isMy || data.source === data.target || data.value <= 0) {
            return showBlood.apply(this, arguments);
        }
        const budget = this.bloodNum;
        // 本地表现规则：自己的伤害至少保留12条，仍用原生回收逻辑，不取消性能上限。
        this.bloodNum = Math.max(12, budget);
        try { return showBlood.apply(this, arguments); }
        finally { this.bloodNum = budget; }
    };

    /// <summary>仅在本次同步创建血字期间标记目标，供动画开始前分配独立轨迹。</summary>
    /// <param name="data">本次真实伤害及原生来源、目标。</param><returns>原生血字创建结果。</returns>
    bloodView.showBloodImg = function (data) {
        const previous = renderingBloodTargets.get(this);
        if (data && data.source && data.source.isMy && data.source !== data.target && data.value > 0)
            renderingBloodTargets.set(this, data.target);
        else renderingBloodTargets.delete(this);
        try { return showBloodImage.apply(this, arguments); }
        finally {
            if (previous) renderingBloodTargets.set(this, previous);
            else renderingBloodTargets.delete(this);
        }
    };

    /// <summary>将同目标短时间内的独立伤害紧凑错位，避免共用轨迹遮盖且不累计上移。</summary>
    /// <param name="label">本次新建的原生血字对象。</param><param name="animation">配置中的原生动画。</param>
    /// <returns>原动画启动结果；只改显示起点，不修改实体、伤害或配置。</returns>
    bloodView.playAnimation = function (label, animation) {
        const target = renderingBloodTargets.get(this);
        if (target) {
            const now = Date.now();
            const previous = bloodLanes.get(target);
            const lane = previous && now - previous.at < 250 ? (previous.lane + 1) % 6 : 0;
            bloodLanes.set(target, { at: now, lane: lane });
            const column = lane % 3;
            label.x += column === 1 ? 72 : column === 2 ? -72 : 0;
            // 两排共用三条横向轨迹，最多上移26像素；不在原生飞剑高度上继续累加五层。
            label.y -= Math.floor(lane / 3) * 26;
        }
        // 原动画基于当前起点计算相对坐标，必须先错位再创建Tween，不能事后只移动一帧。
        return animateBlood.call(this, label, animation);
    };

    /// <summary>把本地S2/20视为实体完整主动池快照，替换旧池后沿原方法派发更新事件。</summary>
    /// <param name="bytes">当前包正文，double实体句柄、int数量及int技能数组。</param>
    /// <returns>原处理器的结果；职业学习事实和技能冷却字典保持独立。</returns>
    userSkill.postSkillUseList = function (bytes) {
        const position = bytes.position;
        let handle;
        try {
            // 只预读句柄和长度；还原游标后让固定客户端按原始布局解析，避免复制解码器。
            handle = bytes.readDouble();
            const count = bytes.readInt();
            if (!Number.isSafeInteger(handle) || handle <= 0 || count < 0
                || bytes.length - bytes.position !== count * 4) {
                throw new Error("本地技能池快照长度或实体句柄无效");
            }
        } finally {
            bytes.position = position;
        }
        // 206578的原方法只追加roleSkillDict[handle]；全量替换不能留下卸装或神话前的技能。
        this.cleanSkillList(handle);
        const result = postSkillUseList.apply(this, arguments);
        const entity = global.EntityManager.ins().getEntityByHandle(handle);
        // 869118每次从UserSkill取池；清掉行为树本次已选目标/技能，避免继续使用旧SkillData。
        if (entity && entity.aiContext) entity.aiContext.reset();
        refreshFlyingSwordShortcut();
        return result;
    };
    // 保留861286装饰器的观察键；不清RoleSkillCC的已学/神话事实或持续被动来源。
    userSkill.postSkillUseList.funcallname = postSkillUseList.funcallname;

    const navBottom = global.NavBottomView && global.NavBottomView.prototype;
    const updateQuickList = requireMethod(navBottom, "updateQuickList", "NavBottomView");
    requireMethod(global.UserBag && global.UserBag.prototype, "useHiddenItem", "UserBag");
    const flyingSwordShortcuts = new WeakMap();

    /// <summary>在原生快捷栏旁显示已学全屏技能，展示不创建或转移21286物品。</summary>
    /// <param name="view">可选的底栏实例。</param><returns>无返回值。</returns>
    function refreshFlyingSwordShortcut(view) {
        const main = global.MainUICC && global.MainUICC.ins().getMainUi();
        const bottom = view || (main && main.navBottom);
        const list = bottom && bottom.quickList;
        if (!list || !list.parent) return;
        const entity = global.EntityManager.ins().getMainRole();
        const learned = entity && global.UserSkill.ins().getSkillDataById(entity.handle, 50055000);
        let shortcut = flyingSwordShortcuts.get(bottom);
        if (!shortcut && learned) {
            const group = new eui.Group();
            group.width = group.height = 48;
            const icon = new eui.Image();
            // 只借用客户端既有快捷图标资源，背包和奖励仍由服务端真实物品决定。
            icon.source = global.AssetMgr.getItemRes(21286);
            icon.width = icon.height = 48;
            group.addChild(icon);
            const cooldown = new eui.Label();
            cooldown.width = 48;
            cooldown.height = 24;
            cooldown.y = 12;
            cooldown.size = 18;
            cooldown.textAlign = "center";
            cooldown.touchEnabled = false;
            group.addChild(cooldown);
            /// <summary>沿原生技能使用入口提交，服务端仍校验学习事实和冷却。</summary>
            function castFlyingSwordSkill() {
                global.UserBag.ins().useHiddenItem(50055000);
            }
            group.addEventListener(egret.TouchEvent.TOUCH_TAP, castFlyingSwordSkill, group);
            /// <summary>读取原生冷却显示剩余秒数，不改变服务器或客户端技能计时。</summary>
            function updateFlyingSwordCooldown() {
                if (!group.visible || !group.stage) return;
                const role = global.EntityManager.ins().getMainRole();
                const remaining = role && global.UserSkill.ins().inCoolDown(50055000, role.handle, role.getPublicCd());
                cooldown.text = remaining && remaining[0] > 0 ? String(Math.ceil(remaining[0] / 1000)) : "";
            }
            group.addEventListener(egret.Event.ENTER_FRAME, updateFlyingSwordCooldown, group);
            list.parent.addChild(group);
            shortcut = group;
            flyingSwordShortcuts.set(bottom, shortcut);
        }
        if (shortcut) {
            shortcut.visible = !!learned;
            // 第二行固定锚定原快捷栏，不占用血球、动态入口或新增快捷栏槽位。
            shortcut.x = list.x;
            shortcut.y = list.y + list.height + 4;
        }
    }

    /// <summary>沿原快捷栏布局刷新实际已学习的飞剑技能入口。</summary>
    /// <returns>原方法的结果。</returns>
    navBottom.updateQuickList = function () {
        const result = updateQuickList.apply(this, arguments);
        refreshFlyingSwordShortcut(this);
        return result;
    };
    navBottom.updateQuickList.funcallname = updateQuickList.funcallname;

    /// <summary>衣柜初始化后静默同步角色已穿装扮，沿用原解析结果及观察事件。</summary>
    /// <param name="bytes">原S44/1正文，仍由固定客户端完整解码。</param>
    /// <returns>原初始化处理器的结果。</returns>
    dress.postInfo = function (bytes) {
        const result = postDressInfo.apply(this, arguments);
        const subRoles = global.SubRoles.ins();
        let hasHiddenEquipSkin = false;
        Object.keys(this.posInfo).forEach(function (key) {
            const role = subRoles.getRole(Number(key));
            if (!role) throw new Error("本地衣柜初始化早于角色初始化");
            // 277499的postInfo只写posInfo；角色面板还依赖parserDress写入的zhuangbei。
            role.zhuangbei = this.posInfo[key].posAry.slice();
            hasHiddenEquipSkin = hasHiddenEquipSkin || Number(key) === 0
                && !!this.posInfo[key].posAry[25];
        }, this);
        // 衣柜初始化发生在场景创建前；沿原观察事件刷新面板，不调用带成功提示的穿戴回包。
        global.EquipTypeAttrSystem.ins().postEquipChange();
        this.postChangeWing();
        // 26号暗器幻化依赖隐藏装备的专属观察事件，不映射到另一套hiddenSkin实体属性。
        if (hasHiddenEquipSkin) this.postHiddenFlySkinWearChange();
        return result;
    };
    dress.postInfo.funcallname = postDressInfo.funcallname;

    /// <summary>复用原窗口选档及文案，只把个人法象双倍归属修正为528。</summary>
    /// <param name="type">PersonalFbConfig的10普通或11高级类别。</param>
    /// <returns>原窗口打开结果。</returns>
    dharmaEntry.open = function (type) {
        const result = openDharmaEntry.apply(this, arguments);
        // 原open已调用下方onBtnPrivilege；再次确认能力只控制显示，不修改真实成本。
        this.doubleBoo = global.EntitySys.ins().checkSpAttr(528, 1);
        return result;
    };

    /// <summary>沿原Setting84和客户端设置332保存双倍选择，未拥有能力时不能预选。</summary>
    /// <returns>原设置同步结果。</returns>
    dharmaEntry.onBtnPrivilege = function () {
        this.attrType = 528;
        if (!global.EntitySys.ins().checkSpAttr(528, 1)) this.doubleCheck.selected = false;
        return updateDharmaPrivilege.apply(this, arguments);
    };

    /// <summary>门票取当前普通或高级配方，双倍只增加奖励轮数，不增加成本。</summary>
    dharmaEntry.updateCost = function () {
        const costs = this.curCfg && this.curCfg.costs;
        if (!Array.isArray(costs) || costs.length !== 1) {
            throw new Error("本地个人法象缺少准确门票配置");
        }
        const cost = costs[0];
        this.itemData = { type: cost.type, id: cost.id, count: cost.count };
        this.cost.setCostData([this.itemData]);
        // 高级令有独立门票；普通每日奖励次数为零不能隐藏高级令入口。
        this.cost.visible = Number(this.curCfg.type) === 11 || this.rewardTimes >= 1;
        this.descLab1.visible = !this.cost.visible;
    };

    /// <summary>普通入口仍沿原次数验证，高级令只校验自己的门票并发送原两int请求。</summary>
    /// <param name="event">原生触摸事件。</param><returns>原处理结果。</returns>
    dharmaEntry.onTouchTap = function (event) {
        if (!this.curCfg || Number(this.curCfg.type) !== 11 || event.target !== this.gotoBtn) {
            return touchDharmaEntry.apply(this, arguments);
        }
        if (!global.UserBag.ins().isConsumeEnough(this.itemData, true)) return;
        global.UserFb.ins().sendEnterSingleFb(this.curCfg.type, this.curCfg.index);
        this.closeSelf();
    };

    /// <summary>失败结果仅展示服务端实际入包奖励，不追加配置通关奖或显示解锁扫荡。</summary>
    /// <param name="data">原DragonSoulFbResult强类型解析对象。</param>
    /// <returns>原窗口打开结果。</returns>
    dragonSoulResult.open = function (data) {
        const result = openDragonSoulResult.apply(this, arguments);
        // 344271原open不读取success且无条件拼接passReward；同帧替换列表即可保留其它表现。
        if (!data.success) {
            global.EuiUtils.setList(this.eRewardList, data.rewards || []);
            this.eUnLockLab.visible = false;
        }
        return result;
    };

    /// <summary>按当前已发事实预览升档后的全部补领，支持漏领、离线和一次跨多个档位。</summary>
    /// <param name="targetIndex">RealRechargeConfig中的目标档位，未提供时返回零。</param>
    /// <returns>可补领充值卡的总面值元，不包含尚未日领的今天。</returns>
    recharge.getRealDayNum = function (targetIndex) {
        const tiers = global.GlobalConfig.RealRechargeConfig;
        const target = tiers[targetIndex];
        if (!target) return 0;
        let currentThreshold = -1;
        let currentDaily = 0;
        const total = Number(this.realTrueRecharge) || 0;
        Object.keys(tiers).forEach(function (key) {
            const tier = tiers[key];
            const threshold = Number(tier.recharge);
            if (threshold <= total && threshold > currentThreshold) {
                currentThreshold = threshold;
                currentDaily = Number(tier.rmb);
            }
        });
        // 原方法只比较目标档与相邻上一档，建角当天还会预览未领今天；本地账本统一排除该份。
        const eligibleDays = Math.max(0, (Number(this.realDay) || 0) - 1)
            + (this.realTodayGet ? 1 : 0);
        const pending = (this.realRechargeArr || []).reduce(function (amount, rebate) {
            return amount + Number(rebate.misCount);
        }, 0);
        // 当前应得减去欠领即已发面值；通过原协议即可恢复Paid，无需新增客户端账本字段。
        return Math.max(0, (Number(target.rmb) - currentDaily) * eligibleDays + pending);
    };

    /// <summary>实体血蓝上限实际变化后补发原有刷新事件，当前值不变也更新血蓝比例。</summary>
    /// <param name="type">固定客户端属性编号，2为最大血量、3为最大魔法。</param>
    /// <param name="value">服务端下发的真实属性值，仍由原方法写入。</param>
    /// <returns>原属性写入方法的结果。</returns>
    entityData.setAtt = function (type, value) {
        if (type !== 2 && type !== 3) return setEntityAttribute.apply(this, arguments);
        const previous = this.getAtt(type);
        const result = setEntityAttribute.apply(this, arguments);
        const entity = this.entity;
        // 入场解析尚未绑定实体时交给原创建事件；重复全量属性包不重复刷新上限。
        if (!entity || previous === this.getAtt(type)) return result;
        const system = global.EntitySys.ins();
        // 639943的0/24只为当前血蓝派发事件，HP相同还会跳过；上限必须在写入后补通知。
        if (type === 2) {
            if (entity.isMy) system.postMyHpChange(entity.handle);
            else system.postOtherHpChange(entity.handle);
        } else if (entity.isMy) {
            system.postMyMpChange(entity.handle);
        }
        return result;
    };

    /// <summary>为当前掉落控制器安排一次重新检查，已有等待时不重启、不累积回调。</summary>
    /// <param name="controller">当前登录及场景使用的掉落控制器。</param>
    /// <param name="delayMs">距离本批最早可自动拾取的剩余毫秒。</param>
    function schedulePickup(controller, delayMs) {
        let timer = pickupTimers.get(controller);
        if (!timer) {
            timer = new global.LocalOneShotTimer();
            pickupTimers.set(controller, timer);
        }
        // 原autoPick使用严格大于显示时间；多留1ms，避免恰好1000ms时错过本次触发。
        timer.start(Math.max(1, delayMs) + 1, function () {
            // 重新执行原范围、归属、特权及背包检查，不持有会被对象池复用的掉落对象。
            controller.autoPick();
            controller.sortFarAway();
        });
    }

    /// <summary>真实新掉落出现后启动一秒时钟，重复快照不产生额外时钟。</summary>
    /// <param name="drop">原协议解析后的地物。</param><returns>原方法结果。</returns>
    dropController.addDrop = function (drop) {
        const isNew = !this.dataMap[drop.uid];
        const result = addDrop.apply(this, arguments);
        if (isNew && !drop.isFake) schedulePickup(this, dropShowMs);
        return result;
    };

    /// <summary>普通地图自动拾取显示时间改为一秒，专属玩法保留原始规则。</summary>
    /// <returns>原autoPick使用的显示秒数。</returns>
    dropController.getShowTime = function () {
        const type = Number(global.GameMap.fbType);
        return type === 0 || type === 20 ? dropShowMs / 1000 : getDropShowTime.apply(this, arguments);
    };

    /// <summary>普通地图展示时间到达后收取范围内全部合格掉落，不再按每批件数延迟。</summary>
    /// <returns>特殊副本沿原生规则；普通地图由readyPick继续检查并按50件分包提交。</returns>
    dropController.autoPick = function () {
        const type = Number(global.GameMap.fbType);
        if (type !== 0 && type !== 20) return autoPick.apply(this, arguments);
        if (!this.isCanAutoPick() || !global.GameMap.getFbCfg()) return;
        const system = global.EntitySys.ins();
        // 特殊属性2为原生自动拾取范围；getNearList保留归属、设置与背包容量的逐件检查。
        let range = Number(global.iConf.MiscConfig.pickRange);
        // 与原生一致：只有真正解锁自动拾取范围属性时才叠加其数值。
        if (system.checkSpAttr(2, 1)) range += Math.max(0, system.getSpecialAttrByType(2));
        const mapRange = Math.max(global.GameMap.COL, global.GameMap.ROW);
        if (global.ThanosGloveCC.ins().isInSnapTime()) {
            range = mapRange;
        }
        const now = Date.now();
        const pickupRange = Math.min(range, mapRange);
        const player = global.EntityManager.ins().getMainRole();
        if (!player) return;
        // getNearList逐格枚举菱形范围；先筛可拾取候选，避免远处、保护中及过滤掉落反复触发空扫描。
        const hasNearbyMatureDrop = Object.keys(this.dataMap).some(uid => {
            const drop = this.dataMap[uid];
            return drop && !drop.pickUp && drop.belongActorId !== 0 && drop.isMy &&
                now - drop.createTime > dropShowMs &&
                Math.max(Math.abs(drop.posX - player.posX), Math.abs(drop.posY - player.posY)) <= pickupRange + 1 &&
                drop.isCanPick() && global.SysSetting.ins().isCanPick(drop.itemId);
        });
        if (!hasNearbyMatureDrop) return;
        const items = this.getNearList(pickupRange, true, mapRange * mapRange).filter(function (drop) {
            return now - drop.createTime > dropShowMs && drop.belongActorId !== 0 && !drop.pickUp;
        });
        if (items.length > 0) this.readyPick(items);
    };

    /// <summary>设置恢复后重建被原生回收的掉落光柱，再按原规则刷新显示层。</summary>
    /// <returns>原生光柱刷新结果；仍尊重物品配置、地图白名单与玩家显示设置。</returns>
    dropItem.refreshLightShow = function () {
        // 原生setEffect遇到隐藏设置会清空lightEff，但refreshLightShow只会重新挂载旧对象。
        if (this.visible && this.rewardD && this.rewardD.itemData) this.updateView();
        return refreshDropLight.apply(this, arguments);
    };
    /// <summary>统一阻止同格拾取和拾取AI提前收走真实掉落，手动及假掉落保持原入口。</summary>
    /// <param name="items">原客户端当前检查通过的掉落列表。</param>
    /// <param name="manual">明确手动拾取时不延迟。</param><returns>原拾取方法结果。</returns>
    dropController.readyPick = function (items, manual) {
        if (manual || !items || items.length === 0) return readyPick.apply(this, arguments);
        const now = Date.now();
        let remaining = Infinity;
        const eligible = items.filter(function (drop) {
            if (!drop || drop.isFake) return true;
            const wait = dropShowMs - (now - drop.createTime);
            if (wait <= 0) return true;
            remaining = Math.min(remaining, wait);
            return false;
        });
        if (Number.isFinite(remaining)) schedulePickup(this, remaining);
        // 动画和真实请求都在原readyPick内部，必须在调用前过滤，不能仅在服务端拒绝。
        return readyPick.call(this, eligible, false);
    };

    /// <summary>切图清理地物时一并取消时钟，防止旧场景回调作用于新场景。</summary>
    /// <returns>原清理方法结果。</returns>
    dropController.clean = function () {
        const timer = pickupTimers.get(this);
        if (timer) timer.cancel();
        return cleanDrops.apply(this, arguments);
    };

    /// <summary>读取服务端真实目录；资格条件和副本归属仍由服务端逐请求校验。</summary>
    /// <param name="instance">副本号。</param><param name="scene">场景号。</param>
    /// <returns>是否已接通。</returns>
    function isOpenMap(instance, scene) {
        return openMaps.has(Number(instance) + "/" + Number(scene));
    }

    /// <summary>判定目标是否世界地图大陆图（50003 起的大陆链，含神龙大陆 50019~50021）。</summary>
    /// <param name="instance">副本号。</param><returns>属于大陆图时返回 true。</returns>
    function isMainlandTarget(instance) {
        const id = Number(instance);
        if (!Number.isFinite(id)) return false;
        // 大陆链本体：WorldMapConfig 的 fbId（第1~18大陆）。
        const table = global.iConf && global.iConf.WorldMapConfig;
        if (table) {
            for (const key in table) {
                if (Number(table[key] && table[key].fbId) === id) return true;
            }
        }
        // 神龙大陆在 NpcTransmitConfig 里还有 50020/50021 两个分图副本，它们不在 WorldMapConfig。
        return id >= 50000 && id <= 50030;
    }

    /// <summary>圣界挑战仍走原生确认框与次数显示，只替换未接通的63/2发包。</summary>
    /// <param name="fbId">SacredCondConfig的26401~26405副本编号。</param>
    /// <returns>已改走1/68时返回true。</returns>
    if (sacredChallenge) {
        global.SacredFbCC.prototype.sendReqChallenge = function (fbId) {
            const map = Number(fbId);
            if (!(map >= 26401 && map <= 26405)) return sacredChallenge.apply(this, arguments);
            if (!isOpenMap(map, map)) return unavailableTransfer();
            global.UserFb.ins().sendEnterFb(map, map);
            return true;
        };
    }

    /// <summary>从角色原有已学技能池筛选后端支持的机制，随服务端能力一起扩展。</summary>
    /// <returns>已接通的原始SkillData列表。</returns>
    roleAi.getSkillList = function () {
        return (getSkillList.apply(this, arguments) || []).filter(function (skill) {
            // 此集合与攻击入口采用相同能力判定，不能在客户端自行授予未学技能。
            return combatSkills.has(Number(skill.skillId));
        });
    };

    /// <summary>本地关闭模块 240246 的渠道上报，避免缺失 helper 打断真实入游请求。</summary>
    /// <param name="action">原客户端上报事件编号。</param>
    /// <param name="details">原客户端可选上报参数；本地不读取、不保存或发送。</param>
    sdk.huaweiQuickGameReport = function (action, details) {
        // 914542 在此调用返回后才 sendEnterGame；只替换上报，不提前或伪造协议成功。
    };

    /// <summary>暂停未经恢复的新手展示链，不修改任务完成状态。</summary>
    /// <returns>未启动引导。</returns>
    function deferGuidance() {
        return false;
    }

    /// <summary>保留模块 250345 的配置初始化，再使用原类的暂停状态。</summary>
    /// <returns>原初始化方法的返回值。</returns>
    guide.init = function () {
        const result = initializeGuide.apply(this, arguments);
        this.guidePause = true;
        return result;
    };
    // 模块 250345：firstShow/show 均受 guidePause 控制；StoryWin 关闭会重设暂停，
    // 因此同时关闭这两个展示入口，不伪造 isFinish 或保存引导进度。
    guide.firstShow = deferGuidance;
    guide.show = deferGuidance;
    // 模块 272737：GuideNormal 继承 GuideUtils，但自己的展示入口不检查 guidePause。
    normal.showGuid = deferGuidance;
    normal.showNormal = deferGuidance;

    // 模块 271771：欢迎链及 taskGuidance 能自动寻 NPC、进副本、领奖或攻击。
    // 欢迎链继续暂停；礼包只恢复服务器已分配的成就，主线目标按服务端目录检查。
    guider.continueWelcome = deferGuidance;
    /// <summary>恢复已分配的开服礼包及已接通的主线入口，未知引导不自动执行。</summary>
    /// <param name="taskId">原始任务编号。</param><param name="taskType">TaskClientType。</param>
    /// <returns>原引导结果或未开放提示。</returns>
    guider.taskGuidance = function (taskId, taskType) {
        // 模块271771/928875：AchievementTask=1；按固定配置找到领取豪华礼包任务，
        // 交给原引导寻路至送福小仙，再由NpcBaseConfig打开原生customType220窗口。
        const giftConfig = global.GlobalConfig.AchievementTaskConfig[
            global.GlobalConfig.ChangeJobBaseConfig.firstMainTaskGiftId];
        if (Number(taskType) === 1 && giftConfig && Number(taskId) === Number(giftConfig.taskId)) {
            const assigned = global.UserTask.ins().getAchieveByTaskId(Number(taskId));
            if (assigned && Number(assigned.achievementId) === Number(giftConfig.achievementId)
                && (Number(assigned.state) === 0 || Number(assigned.state) === 1)) {
                return taskGuidance.apply(this, arguments);
            }
            global.showLocalMessage("礼包任务未接取或已完成");
            return false;
        }
        // 模块271771：AchievementTask=1的OpenNpcFunc/NpcDialog(10/8)只寻路到目标NPC，
        // 与GodNewTask一致按NPC所在地图目录放行，不做任务ID分支。
        const achievement = global.UserTask.ins().getAchieveConfById(Number(taskId));
        if (Number(taskType) === 1 && achievement && Array.isArray(achievement.control)
            && (Number(achievement.control[0]) === 8 || Number(achievement.control[0]) === 10)
            && Array.isArray(achievement.controlTarget) && achievement.controlTarget.length > 0
            && achievement.controlTarget.every(function (target) {
                const npc = global.GlobalConfig.NpcBaseConfig[target[0]];
                return npc && Array.isArray(npc.location) && isOpenMap(npc.location[0], npc.location[1]);
            })) {
            return taskGuidance.apply(this, arguments);
        }
        // 荡妖除魔推荐挂机图（ExamineAchievementTaskConfig[290]）等支线成就的 control=11
        // 是 GuideType.OpenSysId：原生只按 MainIconConf[key].windowType 打开本地面板
        // （如 LeadFuBenPanel），既不传送也不进副本，无服务端地图依赖，直接放行原生引导。
        // 旧放行只覆盖 8/10 寻路 NPC，导致此类任务点“前往”报“该任务依赖的玩法尚未开放”。
        const guidanceConfig = achievement ||
            global.GlobalConfig.ExamineAchievementTaskConfig[Number(taskId)];
        if (guidanceConfig && Array.isArray(guidanceConfig.control)
            && Number(guidanceConfig.control[0]) === 11
            && Array.isArray(guidanceConfig.controlTarget) && guidanceConfig.controlTarget.length > 0) {
            return taskGuidance.apply(this, arguments);
        }
        // 模块928875 godNewTask=27；目标从任务JSON读取，避免按任务ID写分支。
        const definition = global.GlobalConfig.GodsTransformTaskConfig[taskId];
        if (Number(taskType) === 27 && definition && Number(definition.control) === 8
            && Array.isArray(definition.controlTarget)) {
            // support只标记引导表现（2/4/5/7/8/9/11/12/13/14/15…），
            // 真正的可用性由 NPC 所在地图目录决定；原先只放行 support 2/4，
            // 任务47「觉醒进阶·前往天域神尊」(support5, NPC 92836 @50011/7011)
            // 因此被误判成"该任务依赖的玩法尚未开放"。
            const targets = definition.controlTarget;
            if (targets.length > 0 && targets.every(function (id) {
                const npc = global.GlobalConfig.NpcBaseConfig[id];
                return npc && Array.isArray(npc.location) && isOpenMap(npc.location[0], npc.location[1]);
            })) {
                return taskGuidance.apply(this, arguments);
            }
        }
        if (Number(taskType) === 27 && definition && Array.isArray(definition.targetScene)
            && definition.targetScene.length > 0 && definition.targetScene.every(function (target) {
                return isOpenMap(target.fbId, target.sceneId);
            })) {
            return taskGuidance.apply(this, arguments);
        }
        // 其余引导类型（OpenWin/OpenSysId/OpenCustomWin/OpenCalendar/FastBuy/GetAward/AtkMonster…）
        // 本体只开本地面板、买道具、领任务奖或原地寻怪，是否需要服务端目录由发包处决定：
        // sendEnterFb/sendTrans 已统一按 localMapCatalog 校验（见本文件 sendEnterFb 覆写），
        // 未接通的地图只会提示不可传送，不会把任务入口整体锁死。
        // 活动弹窗的“前往”因此不再报“该任务依赖的玩法尚未开放”。
        return taskGuidance.apply(this, arguments);
    };

    /// <summary>恢复已接通地图的寻怪与传送，目标仍由原客户端方法编码。</summary>
    /// <param name="target">原控制目标[副本,场景]。</param><returns>原引导结果。</returns>
    guider.goAtkMonster = function (target) {
        if (target && isOpenMap(target[0], target[1])) {
            return goAtkMonster.apply(this, arguments);
        }
        return unavailableTransfer();
    };

    /// <summary>保留模块 271771 的跨图目标清理及试炼入场自动攻击。</summary>
    guider.prototype.onEnterScene = function () {
        return onEnterScene.apply(this, arguments);
    };

    /// <summary>模块 35762：仅在开放地图使用原生自动寻怪。</summary>
    /// <param name="enabled">是否尝试开启自动战斗。</param>
    /// <returns>开放地图的原方法结果，或关闭未开放场景的自动攻击。</returns>
    ai.setAutoFindEnemy = function (enabled) {
        if (isOpenMap(global.GameMap.fubenID, global.GameMap.mapID)) {
            return setAutoFindEnemy.apply(this, arguments);
        }
        this.autoFight = false;
        this.killTarget = null;
        return !enabled;
    };
    // 模块 861286 的 post 装饰器用 funcallname 作为观察键；保留它避免订阅未知键。
    ai.setAutoFindEnemy.funcallname = setAutoFindEnemy.funcallname;
    ai.autoFight = false;

    /// <summary>在发起地图切换之前提示未开放，不发送切图请求或修改本地图状态。</summary>
    /// <returns>本次请求未执行。</returns>
    function unavailableTransfer() {
        global.showLocalMessage("该传送目标或分支尚未开放");
        return false;
    }

    // 服务端放开全部实例后，客户端自己的场景条件预检（getPassCondIndex 返回0）仍会先拦住
    // “前往”：原服那些条件是多周养成（大陆章节、图鉴数量、五行之力、雷帝修为），本服没有对应系统，
    // 恒不满足，于是面板判定“未开启”、按钮只弹条件提示而不发1/68。这里把本地目录内已放行的场景
    // 视为第1组条件通过，真实校验交给服务端（OpenAllInstances 模式下服务端也不再套条件组）。
    const funcEnter = global.FuncEnterCC && global.FuncEnterCC.prototype;
    if (funcEnter && typeof funcEnter.getPassCondIndex === "function") {
        const getPassCondIndex = funcEnter.getPassCondIndex;
        const openScenes = new Set(global.localMapCatalog.filter(function (map) {
            return map.canEnter === true;
        }).map(function (map) {
            return Number(map.sceneId);
        }));
        // 五行地狱五十层（葵水/青木/离火/厚土/庚金 200101~200510）按原服 type27 条件判定：
        // 服务端已把已穿戴五行装备的物品说明累加成 801庚金/802青木/803癸水/804离火/805厚土
        // 五行之力属性（WuxingPowerHelper），客户端原生 checkPropLimit 读的就是这五个属性，
        // 因此这里不再自造门槛，只把这五十层排除在“已放行就算通过”的兜底之外，
        // 面板默认页签自然跟着真实达标层走（葵水一层全零，未穿装备时默认落在葵水）。
        const FiveElementFirstScene = 200101;
        const FiveElementLastScene = 200510;
        // 混沌之地七境五层（庚金/青木/癸水/离火/厚土/太阴/极阳 201101~201705）同样带
        // “开服100天”并列条件，本服第 2 天恒不满足；这三十五层也是五行·圣魂石/混沌石的唯一产出，
        // 与五行地狱同一口径：条件判定期间放宽 openDay，再按 type27 真实属性兜底。
        const ChaosLandFirstScene = 201101;
        const ChaosLandLastScene = 201705;
        // 五行地狱五族十层一律走原生五行之力（type27）判定，但原服每层 cond 里还并列一条
        // “开服30天”（MapEnterCondType.openDay=3），本服开服只有2天，恒不满足会把五十层全锁死。
        // 因此只在这五十层做条件判定期间放宽 openDay，其余地图与系统的开服天数判定保持原样。
        let wuxingScene = 0;
        /// <summary>给场景条件对象补一层“五行地狱跳过开服天数”的判定；模块晚到时在首次调用再补。</summary>
        /// <returns>补丁已就绪时为真。</returns>
        function ensureWuxingCondPatch() {
            const condData = global.MapEnterCondData && global.MapEnterCondData.prototype;
            if (!condData || typeof condData.checkCond !== "function") return false;
            if (condData.__wuxingOpenDayPatch) return true;
            const checkCond = condData.checkCond;
            condData.checkCond = function (condition) {
                if (condition && condition.type === 3) {
                    // 五行地狱/混沌之地：客户端拿不到可用的开服天数，直接放行，后面按 type27 真实属性兜底。
                    if (wuxingScene) return true;
                    // 其余场景的 type3 一律按“全服开服天数”判定（服务端 GameplayConditionHelper 同一口径），
                    // 不再用 0/23 下发的个人开服日，否则同一条条件会出现服务端通过、客户端隐藏。
                    const serverDay = Number(global.localServerOpenDay) || 0;
                    if (serverDay > 0) return serverDay >= Number(condition.value);
                }
                return checkCond.apply(this, arguments);
            };
            condData.__wuxingOpenDayPatch = true;
            return true;
        }
        ensureWuxingCondPatch();
        /// <summary>本地已放行场景不再被客户端条件预检拦下；五行地狱维持原生条件。</summary>
        /// <param name="scene">场景号或条件组数组。</param>
        /// <returns>可用的条件组序号；0表示沿用原判定。</returns>
        funcEnter.getPassCondIndex = function (scene) {
            if (typeof scene === "number" &&
                (scene >= FiveElementFirstScene && scene <= FiveElementLastScene ||
                 scene >= ChaosLandFirstScene && scene <= ChaosLandLastScene)) {
                ensureWuxingCondPatch();
                wuxingScene = scene;
                let native;
                try {
                    native = getPassCondIndex.apply(this, arguments);
                } finally {
                    wuxingScene = 0;
                }
                if (native > 0) return native;
                // 兜底：只按 type27（propertyLimit＝五行之力）判定，彻底绕开并列的开服天数。
                const lists = typeof this.getEnterCondList === "function"
                    ? this.getEnterCondList(scene) : [];
                for (let index = 0; index < lists.length; index++) {
                    const list = lists[index];
                    if (!list || typeof list.checkCondByType !== "function") continue;
                    if (list.checkCondByType(27)) return list.index || index + 1;
                }
                return native;
            }
            ensureWuxingCondPatch();
            const result = getPassCondIndex.apply(this, arguments);
            if (result > 0 || typeof scene !== "number") return result;
            return openScenes.has(Number(scene)) ? 1 : result;
        };
        funcEnter.getPassCondIndex.funcallname = getPassCondIndex.funcallname;
    }

    // 模块 376196 的 sendEnterFb 发 1/68；模块 994795 的 sendTrans 发 1/67，
    // 后者由主角色走进地图传送格触发，不能仅拦截 NPC 按钮。
    /// <summary>开放恢复后的1/68路径，保留原客户端条件提示和协议字段。</summary>
    /// <param name="instance">副本号。</param><param name="scene">场景号。</param><returns>发送结果。</returns>
    userFb.sendEnterFb = function (instance, scene) {
        // 武神殿·个人「赛场集结」：26011 是 type125/cross2 的跨服擂台，原服由跨服组网调度，
        // 本服目录里 canEnter=false，客户端会在这里被静默拦下（点按钮毫无反应）。
        // 这里只对集结地补发原生 1/68（副本、场景、NPC0、条件组1、后续0），
        // 进图资格与落点仍由服务端 TryEnterSingleValhallaArenaAsync 校验。
        localDiag("sendEnterFb " + instance + "/" + scene);
        if (Number(instance) === 26011 && Number(scene) === 260005) {
            const bytes = this.getBytes(68);
            bytes.writeInts(Number(instance), Number(scene), 0, 1);
            bytes.writeDouble(0);
            bytes.writeInts(0, 0, 0, 0);
            this.sendToServer(bytes);
            localDiag("sendEnterFb 已补发 1/68 26011/260005");
            return;
        }
        // 大陆图目标必须直发 1/68：原生 sendEnterFb 内部还会走 Transmit.transmitJudge，
        // 它把显式目标改写成 NpcTransmitConfig[1] 里 mainTransmitIndex 指向的旧节点，
        // 玩家已站在该节点时直接返回 null 把整次传送静默取消——点「第18大陆」完全没反应，
        // 服务端连 1/68 都收不到（日志里只有适配诊断，没有进入耗时）。
        // 这里按原生字段（副本、场景、NPC0、条件组、后续全0）直发，顺序闸与进图资格仍由
        // MapEntryHelper.ValidateMainlandProgress / ValidateEntry 复验，未接通的图不会因此放开。
        if (isMainlandTarget(instance) && isOpenMap(instance, scene)) {
            const fnc = global.getSys ? global.getSys("iFnc") : null;
            const getCond = fnc && typeof fnc.getPassCondIndex === "function"
                ? fnc.getPassCondIndex(Number(scene)) : 0;
            if (getCond > 0) {
                const packet = this.getBytes(68);
                packet.writeInts(Number(instance), Number(scene), 0, Number(getCond));
                packet.writeDouble(0);
                packet.writeInts(0, 0, 0, 0);
                this.sendToServer(packet);
                localDiag("sendEnterFb 大陆图直发 1/68 " + instance + "/" + scene + " 条件组=" + getCond);
                return;
            }
        }
        return isOpenMap(instance, scene) ? enterFb.apply(this, arguments) : unavailableTransfer();
    };
    // 「赛场集结」入口：客户端内部走模块级 iFb 引用，实测点了既不报错也不发包。
    // 这里接管 enterMassScene，用 1 系系统实例直接拼原生 1/68 字节，资格仍由服务端校验。
    // 任何一步失败都必须回落到原生实现，绝不能因为诊断代码让适配整体加载失败。
    (function installSingleValhallaArenaEntry() {
        try {
            const cc = global.SingleValhallaCC && global.SingleValhallaCC.prototype;
            if (!cc || typeof cc.enterMassScene !== "function") {
                localDiag("诊断失败：缺少 SingleValhallaCC.enterMassScene");
                return;
            }
            const nativeEnterMassScene = cc.enterMassScene;
            cc.enterMassScene = function () {
                try {
                    const fbSystem = global.UserFb && typeof global.UserFb.ins === "function"
                        ? global.UserFb.ins() : null;
                    if (!fbSystem || typeof fbSystem.getBytes !== "function" ||
                        typeof fbSystem.sendToServer !== "function") {
                        localDiag("enterMassScene 兜底失败：没有可用的1系发包器");
                        return nativeEnterMassScene.apply(this, arguments);
                    }
                    const packet = fbSystem.getBytes(68);
                    packet.writeInts(26011, 260005, 0, 1);
                    packet.writeDouble(0);
                    packet.writeInts(0, 0, 0, 0);
                    fbSystem.sendToServer(packet);
                    localDiag("enterMassScene 直接补发 1/68 26011/260005");
                } catch (e) {
                    localDiag("enterMassScene 抛错 " + (e && (e.stack || e.message || e)));
                    return nativeEnterMassScene.apply(this, arguments);
                }
            };
        } catch (e) {
            localDiag("赛场集结接管安装失败 " + (e && (e.message || e)));
        }
    })();
    // 传送格 1/67 已由服务端按 TransferConf 真实接通（沙城城门↔皇宫、打宝秘境门都走这一条），
    // 这里不再拦截，保留原生发送，避免"走进门只弹提示"。
    const sendTrans = userFb2.sendTrans;
    /// <summary>放行原生 S1/67 传送格请求，目标与资格由服务端校验。</summary>
    /// <param name="doorId">原始区域传送格编号。</param><returns>是否已发送。</returns>
    userFb2.sendTrans = function (doorId) {
        return sendTrans.call(this, doorId);
    };
    userFb2.sendTrans.funcallname = sendTrans.funcallname;

    // 保留模块35762的openNpcWin：按NpcBaseConfig.controlTarget打开原生游戏窗口，
    // 包括570749的MapEnterNpcWin及其地图预览、掉落展示、条件和原始传送按钮。
    // 不用HTML对话框代替NPC界面；发送传送请求时仍经过上方目录及服务端资格校验。
    // 固定客户端部分Actor事件缺少事件名；统一补齐原生订阅键，供所有界面通过MessageCenter监听。
    /// <summary>补齐Actor等级事件名，供所有界面注册原生等级变化监听。</summary>
    /// <param name="actor">Actor运行时原型。</param>
    function installActorLevelName(actor) {
        if (!actor) return;
        // 只修复缺失元数据，不替换原生函数，避免破坏post装饰器的派发闭包。
        for (const [method, eventName] of [["postLevelChange", "Actor.postLevelChange"],
            ["postExtraLv", "Actor.postExtraLv"]]) {
            if (typeof actor[method] === "function" && !actor[method].funcallname)
                actor[method].funcallname = eventName;
        }
    }
    /// <summary>在Actor类挂载到全局时补齐事件名，已经存在则立即补齐。</summary>
    function installActorLevelNameWhenReady() {
        // 类已就绪时直接补齐，覆盖适配脚本晚于类加载的情况。
        if (global.Actor && global.Actor.prototype) {
            installActorLevelName(global.Actor.prototype);
            return;
        }
        let actorClass = null;
        // 拦截客户端对window.Actor的赋值，类首次出现时补齐一次。
        Object.defineProperty(global, "Actor", {
            configurable: true,
            enumerable: true,
            get: function () { return actorClass; },
            set: function (value) {
                actorClass = value;
                if (value && value.prototype) installActorLevelName(value.prototype);
            }
        });
    }
    installActorLevelNameWhenReady();

    // 不朽装备(回收类别41~45，开服日>=36~54)与幽冥魔装(类别521/522，>=15)的回收类别
    // 在原生 getDicForRecycle 里被纯开服日cond过滤，本地服跳大陆后开服日恒不足，
    // 类别不显示即表现为"不能回收"。服务端已放开同类纯开服日门槛，这里把这几类补回显示。
    // 只补类别显示，实际回收资格与发奖仍由服务端权威校验。
    const openDayRecycleTabs = { 1: [41, 42, 43, 44, 45], 2: [521, 522] };
    function installRecycleCategoryPatch(recycle) {
        if (!recycle || !recycle.prototype || typeof recycle.prototype.getDicForRecycle !== "function") return;
        const original = recycle.prototype.getDicForRecycle;
        recycle.prototype.getDicForRecycle = function (tab) {
            const list = original.apply(this, arguments) || [];
            const map = this.typeRecycleDataMap;
            const extra = openDayRecycleTabs[tab] || [];
            for (const id of extra) {
                if (list.some(row => row && row.id === id)) continue;
                if (map && map[id]) list.push(map[id]);
            }
            return list;
        };
    }
    function installRecycleCategoryPatchWhenReady() {
        if (global.RecycleCC && global.RecycleCC.prototype) {
            installRecycleCategoryPatch(global.RecycleCC);
            return;
        }
        let recycleClass = null;
        Object.defineProperty(global, "RecycleCC", {
            configurable: true,
            enumerable: true,
            get: function () { return recycleClass; },
            set: function (value) {
                recycleClass = value;
                installRecycleCategoryPatch(value);
            }
        });
    }
    installRecycleCategoryPatchWhenReady();

    // 剑神密藏（天命赐福 DivineBlessingGetWin）百连：原生buy在勾选百连时连发10个
    // sendLottery(t,10,1..10)批次包，服务端按批回10次，动画表现为"10次10次"。
    // 服务端DrawDivineBlessingAsync已支持单包count=100原子百抽（batch=0），客户端
    // postLottery收到batch=0会一次性清空缓冲并弹窗。这里把十批循环改成单个百连包，
    // 其余上限/消耗/跳窗逻辑完全复刻原生，避免行为差异。
    function installDivineHundredPatch(DivineWin) {
        const proto = DivineWin && DivineWin.prototype;
        if (!proto || !proto.buy || proto.__localHundredPatched) return;
        const originalBuy = proto.buy;
        proto.buy = function (t) {
            if (void 0 === t) t = 1;
            if (!this.time100CheckBox || !this.time100CheckBox.selected)
                return originalBuy.call(this, t);
            const conf = global.iConf && global.iConf.FateBlessingBaseConfig;
            const sys = this.sys;
            const bag = global.iBag || (typeof getSys === "function" ? getSys("Bag") : null);
            const dailyDraw = conf && conf.dailyDraw || 0;
            if (sys && sys.todayTimes + 100 > dailyDraw) {
                if (global.TipsFail) global.TipsFail("抽奖上限次数不足");
                return;
            }
            const cost = sys && sys.getRealCostCount ? sys.getRealCostCount(1 === t) : null;
            if (cost && bag && bag.isConsumeEnough && !bag.isConsumeEnough(cost, !0)) return;
            // 单个百连包：batch=0，服务端原子抽100次并一次回包。
            if (sys && sys.sendLottery) sys.sendLottery(t, 100, 0);
            if (!this.jumpCheckBox || !this.jumpCheckBox.selected) this.closeSelf();
        };
        proto.__localHundredPatched = true;
    }
    function installDivineHundredPatchWhenReady() {
        if (global.DivineBlessingGetWin) {
            installDivineHundredPatch(global.DivineBlessingGetWin);
            return;
        }
        let divineClass = null;
        Object.defineProperty(global, "DivineBlessingGetWin", {
            configurable: true,
            enumerable: true,
            get: function () { return divineClass; },
            set: function (value) {
                divineClass = value;
                installDivineHundredPatch(value);
            }
        });
    }
    installDivineHundredPatchWhenReady();

    // 盘古融合（族85 SilentInvestEquip）：投入项是神装碎片，既是可穿戴装备又是合成材料。
    // 原生 SilentInvestEquipMatItem.dataChanged 对装备投入项只看 getGoodsCount（背包），
    // 玩家把碎片穿戴在身上后该值为0，投入按钮被隐藏，表现为“达到要求却无法投入”。
    // 服务端已允许穿戴装备参与投入；这里把已穿戴的同编号装备计入按钮可用量，
    // 与原生 CompoundCC.getHaveCount(role,comType,cost,true) 的口径一致。
    function installPanguInvestPatch(cls) {
        const proto = cls && cls.prototype;
        if (!proto || typeof proto.dataChanged !== "function" || proto.__panguInvestPatched) return;
        const original = proto.dataChanged;
        proto.__panguInvestPatched = true;
        proto.dataChanged = function () {
            original.call(this);
            try {
                const data = this.data;
                if (!data || !data.cost || !data.compose || data.investIndex === undefined) return;
                const cost = data.cost;
                // 只纠正装备类投入项：配置type=1且描述type=0（可穿戴装备）。
                if (cost.type !== 1 || !this.btnInvest) return;
                const bag = global.UserBag && global.UserBag.ins && global.UserBag.ins();
                const cc = global.getSys && global.getSys("CompoundCC");
                if (!bag || !cc || typeof bag.getGoodsCount !== "function") return;
                const desc = bag.getDescConf && bag.getDescConf(cost.id);
                if (!desc || desc.type !== 0 || !desc.pos || !desc.pos.length) return;
                const compose = data.compose;
                const comType = compose[0], tab = compose[1], index = compose[2];
                // 原生判定 b（仅背包）已满足时无需改动。
                if (bag.getGoodsCount(cost.type, cost.id) > 0) return;
                if (cc.checkHasInvest && cc.checkHasInvest(comType, tab, index, data.investIndex, cost.count)) return;
                // 背包为0时统计身上穿戴的同编号装备；CompoundType.BaseEquip=2，role=0。
                let worn = 0;
                if (typeof cc.getWearEquip === "function") {
                    const equipped = cc.getWearEquip(2, 0, desc.pos, cost.id) || [];
                    for (const slot of equipped) {
                        if (slot && slot.item && slot.item.configID === cost.id) { worn += 1; break; }
                    }
                }
                if (worn <= 0) return;
                // 有穿戴装备即允许投入（onInvest按min(持有,需求)分批发送，服务端已能扣除穿戴装备）。
                this.btnInvest.visible = true;
                if (this.grpJump) this.grpJump.visible = false;
                if (this.labNum) {
                    const invested = cc.getHasInvestNum ? cc.getHasInvestNum(comType, tab, index, data.investIndex) : 0;
                    const text = invested + "/" + cost.count;
                    this.labNum.textFlow = (global.TF ? global.TF(text) : text);
                }
            } catch (e) {
                // 客户端显示补丁失败不应阻断原有面板逻辑，服务端投入仍可正常完成。
            }
        };
        // onInvest 原生发 v=min(持有量, 该项总需求)，没有扣除已投入量；
        // 当该项已投入一部分时，原生仍按总需求发包，服务端 CompoundHelper.Invest 以
        // count > (总需求-已投入) 拒绝并提示「投入数量超过该项剩余需求」。
        // 同时 #145 的穿戴装备补丁会把 worn 叠加到 getGoodsCount，进一步放大发包数量。
        // 这里在调用期间临时包装：1) 背包为0的可穿戴装备叠加穿戴件数(保证能发包)；
        // 2) 拦截 sendInvest 把数量 clamp 到「总需求-已投入」，避免超量被拒。
        // 两次包装都在 finally 恢复，不影响其它面板或其它投入项。
        if (typeof proto.onInvest === "function") {
            const originalInvest = proto.onInvest;
            proto.onInvest = function () {
                const data = this.data;
                const bag = global.UserBag && global.UserBag.ins && global.UserBag.ins();
                const cc = global.getSys && global.getSys("CompoundCC");
                if (!data || !data.cost || !bag || !cc || typeof bag.getGoodsCount !== "function") {
                    return originalInvest.apply(this, arguments);
                }
                const cost = data.cost;
                const compose = data.compose || [];
                const comType = compose[0], tab = compose[1], index = compose[2];
                const position = data.investIndex;
                const restore = [];
                // 背包为0时统计身上穿戴的同编号装备，让原生 min(持有,需求) 不为0。
                if (cost.type === 1 && bag.getGoodsCount(cost.type, cost.id) <= 0) {
                    const desc = bag.getDescConf && bag.getDescConf(cost.id);
                    if (desc && desc.type === 0 && desc.pos && desc.pos.length &&
                        typeof cc.getWearEquip === "function") {
                        let worn = 0;
                        try {
                            const equipped = cc.getWearEquip(2, 0, desc.pos, cost.id) || [];
                            for (const slot of equipped) {
                                if (slot && slot.item && slot.item.configID === cost.id) { worn += 1; break; }
                            }
                        } catch (e) { worn = 0; }
                        if (worn > 0) {
                            const saved = bag.getGoodsCount;
                            bag.getGoodsCount = function (type, id) {
                                if (type === cost.type && id === cost.id) return saved.call(this, type, id) + worn;
                                return saved.apply(this, arguments);
                            };
                            restore.push(function () { bag.getGoodsCount = saved; });
                        }
                    }
                }
                // 把发包数量限制到该项剩余需求（总需求-已投入）。
                if (typeof cc.getHasInvestNum === "function" && typeof cc.sendInvest === "function" &&
                    position !== undefined) {
                    let remaining = NaN;
                    try { remaining = cost.count - cc.getHasInvestNum(comType, tab, index, position); }
                    catch (e) { remaining = NaN; }
                    if (Number.isFinite(remaining) && remaining >= 0) {
                        const savedSend = cc.sendInvest;
                        cc.sendInvest = function (a, b, c, d, count) {
                            if (a === comType && b === tab && c === index && d === position &&
                                Number.isFinite(count) && count > remaining)
                                count = remaining;
                            return savedSend.call(this, a, b, c, d, count);
                        };
                        restore.push(function () { cc.sendInvest = savedSend; });
                    }
                }
                try { return originalInvest.apply(this, arguments); }
                finally { restore.forEach(function (fn) { fn(); }); }
            };
            if (originalInvest.funcallname) proto.onInvest.funcallname = originalInvest.funcallname;
        }
    }
    function installPanguInvestPatchWhenReady() {
        if (global.SilentInvestEquipMatItem) {
            installPanguInvestPatch(global.SilentInvestEquipMatItem);
            return;
        }
        let cls = null;
        Object.defineProperty(global, "SilentInvestEquipMatItem", {
            configurable: true,
            enumerable: true,
            get: function () { return cls; },
            set: function (value) {
                cls = value;
                installPanguInvestPatch(value);
            }
        });
    }
    installPanguInvestPatchWhenReady();

    // 法象/始祖BOSS(403001~403020)的原服 cond 用 type26(kfEntrance).timeRange 限制时段
    // （法象12/15/18点起、始祖15:00-次日01:00）。本服 1/68 进入已由服务端按本地公共图放行，
    // 但客户端面板据 ScenesConfig.cond.timeRange 判断 getIsOpenArr 并显示"X点-Y点开放"，
    // 非开放时段按钮不可点。这里在客户端配置层把法象场景的时间条件改为全天，
    // 使面板、倒计时和进入判定一致显示为 00:00-23:59 全天开放。
    function patchDharmaBossAllDay() {
        try {
            const scenes = global.ScenesConfig || (global.iConf && global.iConf.ScenesConfig);
            if (!scenes) return;
            for (let id = 403001; id <= 403020; id++) {
                const scene = scenes[id];
                if (!scene || !Array.isArray(scene.cond)) continue;
                scene.cond.forEach(group => {
                    if (!Array.isArray(group)) return;
                    group.forEach(cond => {
                        if (cond && cond.type === 26 && typeof cond.timeRange === "string")
                            cond.timeRange = "0:00:00-23:59:59";
                    });
                });
            }
        } catch (e) {
            // 配置尚未就绪或结构变化时不影响其它补丁；服务端进入本就全天放行。
        }
    }
    patchDharmaBossAllDay();

    // 天师伏妖十连的最终要求：点一次十连必须扣10张道符，且是单次请求扣10张。
    // 原生sendTenDraw连发count=1..10十个包，服务端每包Draw各扣1符，共扣10符；
    // 上一版本地补丁误改成只发count=0一个包，导致只扣1符，与要求相反。
    // 现改为发一个count=11的特殊包：服务端在单个事务里连续Draw十次一次性扣10符，
    // 再按count=1..10回包，让客户端原生postSubdueDemonsDraw聚合成一次十连动画。
    // count=0仍是单抽（扣1符），count=1..10是老客户端十连发包，保持不变以兼容。
    function installTaoistTenDrawPatch(cls) {
        if (!cls || !cls.prototype || cls.prototype.__localTenDrawPatched) return;
        const proto = cls.prototype;
        const original = proto.sendTenDraw;
        if (typeof original !== "function") return;
        proto.sendTenDraw = function () {
            // 单次十连请求：一次发包让服务端一次扣10符并回1..10聚合动画。
            return this.sendSubdueDemonsDraw.apply(this, arguments.length ? [arguments[0], 11] : [0, 11]);
        };
        proto.sendTenDraw.funcallname = original.funcallname;
        proto.__localTenDrawPatched = true;
    }
    function installTaoistTenDrawWhenReady() {
        if (global.SubdueDemonsCC) {
            installTaoistTenDrawPatch(global.SubdueDemonsCC);
            return;
        }
        let cls = null;
        Object.defineProperty(global, "SubdueDemonsCC", {
            configurable: true, enumerable: true,
            get: function () { return cls; },
            set: function (value) { cls = value; installTaoistTenDrawPatch(value); }
        });
    }
    installTaoistTenDrawWhenReady();

    // 荡妖除魔/屠龙战场（PackageID.CrossTower=94）的报名按钮由 playerInfo.signFlag 控制：
    // CrossTowerCC.postBaseInfo 收到 signFlag>0 后，CrossTowerEnterPanel.updateState 会隐藏
    // goBtn 并显示 joinTip。本地服务端没有实现 94/1 基础信息和 94/5 报名回包，所以点击报名
    // 虽然有成功提示，signFlag 仍为0，按钮不会变化。这里保留原生 94/5 发包，并在发包后
    // 本地置 signFlag=1，再通过原生带 post 装饰的 postBaseInfo 派发刷新事件；这样面板状态、
    // 红点都会按原客户端逻辑更新，也不会影响未来服务端真正实现该协议。
    function installCrossTowerSignPatch(cls) {
        const proto = cls && cls.prototype;
        if (!proto || typeof proto.sendJoinPlay !== "function" ||
            proto.__localCrossTowerSignPatched) return;
        const original = proto.sendJoinPlay;
        proto.sendJoinPlay = function () {
            let result;
            try {
                result = original.apply(this, arguments);
            } finally {
                try {
                    const info = this.playerInfo || (this.playerInfo = {});
                    info.signFlag = 1;
                    if (typeof this.postBaseInfo === "function") {
                        // 用当前 playerInfo 重放一次基础信息；postBaseInfo 自带 post 装饰，
                        // 会通知已打开的报名面板重新执行 updateState。
                        const roll = function (source) {
                            return source && typeof source === "object" ? source :
                                { aid: 0, job: 100, dicePoint: 0, name: "", isGet: 0 };
                        };
                        this.postBaseInfo({
                            layer: info.layer || 1,
                            signFlag: 1,
                            layerRankReward: info.layerRankReward || 0,
                            rankReward: typeof info.rankReward === "number" ? info.rankReward : -1,
                            legendaryUid: info.legendaryUid || 0,
                            highRollInfo: roll(info.highRollInfo),
                            lowRollInfo: roll(info.lowRollInfo)
                        });
                    }
                } catch (e) {
                    // 本地显示补丁失败时保留原生发包结果，不阻断报名流程。
                }
            }
            return result;
        };
        if (original.funcallname) proto.sendJoinPlay.funcallname = original.funcallname;
        proto.__localCrossTowerSignPatched = true;
    }
    function installCrossTowerSignWhenReady() {
        if (global.CrossTowerCC && global.CrossTowerCC.prototype) {
            installCrossTowerSignPatch(global.CrossTowerCC);
            return;
        }
        let cls = null;
        Object.defineProperty(global, "CrossTowerCC", {
            configurable: true, enumerable: true,
            get: function () { return cls; },
            set: function (value) {
                cls = value;
                installCrossTowerSignPatch(value);
            }
        });
    }
    installCrossTowerSignWhenReady();

    // 每通过 5 层弹出“天眷之人”投点界面：客户端本身没有这个自动弹窗入口
    // （CrossTowerRollViewSkin 只作为跨服推塔面板的第 4 个页签存在，没有任何 openWin 调用），
    // 原服由跨服侧驱动。这里在收到 94/6 下一层通知、且新层数是 5 的倍数时，
    // 等“下一层”倒计时窗（nextLayerDelay 秒）关闭后再打开该页签，看到服务端刚投出的点数。
    function installCrossTowerRollPopupPatch(cls) {
        const proto = cls && cls.prototype;
        if (!proto || typeof proto.postBossKillReward !== "function" ||
            proto.__localCrossTowerRollPatched) return;
        const original = proto.postBossKillReward;
        proto.postBossKillReward = function (message) {
            const result = original.apply(this, arguments);
            try {
                const nextLayer = message && Number(message.nextLayer) || 0;
                // 服务端在第 5/10/15… 层通关后投点，即新层号为 6/11/16…
                if (nextLayer > 1 && (nextLayer - 1) % 5 === 0 &&
                    global.__localCrossTowerRollLayer !== nextLayer &&
                    typeof global.openWin === "function") {
                    global.__localCrossTowerRollLayer = nextLayer;
                    const base = global.iConf && global.iConf.CrossPushTowerBaseConfig;
                    const delay = ((base && Number(base.nextLayerDelay) || 5) * 1000) + 800;
                    setTimeout(function () {
                        try { global.openWin("CrossTowerTabPanel", 4); } catch (e) { /* 面板未注册时忽略 */ }
                    }, delay);
                }
            } catch (e) { /* 弹窗失败不影响推塔流程 */ }
            return result;
        };
        if (original.funcallname) proto.postBossKillReward.funcallname = original.funcallname;
        proto.__localCrossTowerRollPatched = true;
    }
    function installCrossTowerRollPopupWhenReady() {
        if (global.CrossTowerCC && global.CrossTowerCC.prototype) {
            installCrossTowerRollPopupPatch(global.CrossTowerCC);
            return;
        }
        let cls = null;
        Object.defineProperty(global, "CrossTowerCC", {
            configurable: true, enumerable: true,
            get: function () { return cls; },
            set: function (value) {
                cls = value;
                installCrossTowerSignPatch(value);
                installCrossTowerRollPopupPatch(value);
            }
        });
    }
    installCrossTowerRollPopupWhenReady();

    // 屠魔宝箱预览对不上：预览窗 CrossTowerTreasureBoxPrePanel.open 直接读
    // iConf.CrossPushTowerBoxConfig[t].reward，而这份 reward 里是 270322/270327 两张充值卡占位，
    // 真正产出走服务端掉落组（dropId 11311/11321…）。这里把配置里的 reward 换成服务端的掉落组清单，
    // 让预览与实际开箱一致。
    const CROSS_TOWER_BOX_PREVIEW = {
        1: [{ id: 63, type: 0, count: 5 }, { id: 64, type: 0, count: 5 }, { id: 65, type: 0, count: 5 },
            { id: 66, type: 0, count: 5 }, { id: 67, type: 0, count: 2 }, { id: 33, type: 0, count: 20000 },
            { id: 12029, type: 1, count: 2 }],
        2: [{ id: 380302, type: 1, count: 1 }, { id: 300029, type: 1, count: 2 }, { id: 300028, type: 1, count: 2 },
            { id: 12028, type: 1, count: 2 }, { id: 12029, type: 1, count: 4 }, { id: 33, type: 0, count: 200000 },
            { id: 67, type: 0, count: 5 }],
        3: [{ id: 381369, type: 1, count: 1 }, { id: 300029, type: 1, count: 2 }, { id: 300028, type: 1, count: 2 },
            { id: 2010101, type: 1, count: 1 }, { id: 12028, type: 1, count: 2 }, { id: 12029, type: 1, count: 4 },
            { id: 67, type: 0, count: 10 }],
        4: [{ id: 382042, type: 1, count: 1 }, { id: 300029, type: 1, count: 4 }, { id: 300028, type: 1, count: 4 },
            { id: 361101, type: 1, count: 1 }, { id: 12028, type: 1, count: 4 }, { id: 12029, type: 1, count: 8 },
            { id: 67, type: 0, count: 20 }],
        5: [{ id: 380303, type: 1, count: 1 }, { id: 300029, type: 1, count: 8 }, { id: 300028, type: 1, count: 8 },
            { id: 10756, type: 1, count: 1 }, { id: 12028, type: 1, count: 8 }, { id: 12029, type: 1, count: 16 },
            { id: 67, type: 0, count: 30 }, { id: 68, type: 0, count: 10 }],
        6: [{ id: 381370, type: 1, count: 1 }, { id: 2010101, type: 1, count: 1 }, { id: 10757, type: 1, count: 1 },
            { id: 361201, type: 1, count: 1 }, { id: 202000, type: 1, count: 10 }, { id: 201000, type: 1, count: 10 },
            { id: 68, type: 0, count: 20 }],
        7: [{ id: 382043, type: 1, count: 1 }, { id: 10757, type: 1, count: 1 }, { id: 2010101, type: 1, count: 1 },
            { id: 361201, type: 1, count: 1 }, { id: 10081, type: 1, count: 10 }, { id: 201000, type: 1, count: 20 },
            { id: 68, type: 0, count: 40 }]
    };
    function syncCrossTowerBoxPreview() {
        const conf = global.iConf && global.iConf.CrossPushTowerBoxConfig;
        if (!conf) return false;
        for (const key of Object.keys(CROSS_TOWER_BOX_PREVIEW)) {
            if (conf[key]) conf[key].reward = CROSS_TOWER_BOX_PREVIEW[key].slice();
        }
        return true;
    }
    (function retrySyncCrossTowerBoxPreview(times) {
        if (syncCrossTowerBoxPreview() || times <= 0) return;
        setTimeout(function () { retrySyncCrossTowerBoxPreview(times - 1); }, 500);
    })(20);

    // 预览窗每次打开前再同步一次，防止重连后配置被重新解码覆盖回占位奖励。
    function installCrossTowerBoxPreviewPatch(cls) {
        const proto = cls && cls.prototype;
        if (!proto || typeof proto.open !== "function" || proto.__localCrossTowerBoxPreviewPatched) return;
        const original = proto.open;
        proto.open = function () {
            try { syncCrossTowerBoxPreview(); } catch (e) { /* 同步失败按原配置显示 */ }
            return original.apply(this, arguments);
        };
        if (original.funcallname) proto.open.funcallname = original.funcallname;
        proto.__localCrossTowerBoxPreviewPatched = true;
    }
    if (global.CrossTowerTreasureBoxPrePanel) installCrossTowerBoxPreviewPatch(global.CrossTowerTreasureBoxPrePanel);
    else {
        let preCls = null;
        Object.defineProperty(global, "CrossTowerTreasureBoxPrePanel", {
            configurable: true, enumerable: true,
            get: function () { return preCls; },
            set: function (value) { preCls = value; installCrossTowerBoxPreviewPatch(value); }
        });
    }

    // 属性爆增的「前往获得」：CultivatingAttrTipsView.onGoBtn 只读 cfg.gainId，
    // 但 CultivatingConfig 里烈焰魔躯/神光之躯/弑神之力(192/193/204)配的是 tequanId，
    // gainId 恒为 undefined，于是点「前往获得」永远提示「敬请期待!」。
    // 三个 tequanId(271/272/314)在 GainItemConfig 均存在，patch 用 tequanId 走原生跳转即可。
    function installCultivatingGainPatch(cls) {
        const proto = cls && cls.prototype;
        if (!proto || typeof proto.onGoBtn !== "function" || proto.__localCultivatingGainPatched) return;
        const original = proto.onGoBtn;
        proto.onGoBtn = function () {
            const cfg = this.cfg || {};
            const gainId = cfg.gainId || cfg.tequanId;
            if (gainId && global.GlobalFun && typeof global.GlobalFun.gainItemTap === "function")
                return global.GlobalFun.gainItemTap(gainId);
            return original.apply(this, arguments);
        };
        if (original.funcallname) proto.onGoBtn.funcallname = original.funcallname;
        proto.__localCultivatingGainPatched = true;
    }
    function installCultivatingGainWhenReady() {
        if (global.CultivatingAttrTipsView) {
            installCultivatingGainPatch(global.CultivatingAttrTipsView);
            return;
        }
        let cls = null;
        Object.defineProperty(global, "CultivatingAttrTipsView", {
            configurable: true, enumerable: true,
            get: function () { return cls; },
            set: function (value) { cls = value; installCultivatingGainPatch(value); }
        });
    }
    installCultivatingGainWhenReady();

    // 周易占卜抽签报错 Cannot read properties of undefined (reading '0')：
    // ZyDivinationItem.dataChanged 读 this.data.cfgData.rewards[0]，
    // ZyDivinationPanel.setTurnRwdList 读 cost[0]/奖励格配置[o+1]；
    // 当轮次状态与配置短暂不同步（换轮、礼包重置）时这些数组为 undefined 而崩溃。
    // 用防御包装：配置/奖励为空时跳过本次渲染，不改动正常抽签与服务端真实奖励。
    function installZyDivinationGuard(cls, method) {
        const proto = cls && cls.prototype;
        if (!proto || typeof proto[method] !== "function" || proto["__zyGuard_" + method]) return;
        const original = proto[method];
        proto[method] = function () {
            try { return original.apply(this, arguments); }
            catch (e) {
                // 只吞掉 undefined[0] 这类渲染期空数据异常，其它错误继续抛出便于定位。
                if (e && e instanceof TypeError && /undefined|null/.test(String(e.message))) return;
                throw e;
            }
        };
        proto["__zyGuard_" + method] = true;
    }
    const zyGuardTargets = [
        ["ZyDivinationItem", ["dataChanged"]],
        ["ZyDivinationPanel", ["setTurnRwdList", "startMc", "onRequestBtn"]],
        ["ZyDivinationGiftPanel", ["onTouchTap"]],
        // 抽签面板底部消耗品图标的点击函数读 this.data.reward.id / this.itemData.id；
        // 轮次切换或奖励配置暂未同步时这些对象为空，原样抛出即截图中的 e.tap 报错。
        ["OSaTargetCostItem", ["tap"]],
        ["ItemCostCom", ["tap"]],
        ["ItemCostCom1", ["tap"]],
        ["PriceIcon", ["tap"]],
        ["GuildRedBagPriceIconItem", ["tap"]]
    ];
    zyGuardTargets.forEach(function (entry) {
        const name = entry[0], methods = entry[1];
        const apply = function (cls) { methods.forEach(function (m) { installZyDivinationGuard(cls, m); }); };
        if (global[name]) { apply(global[name]); return; }
        let cls = null;
        Object.defineProperty(global, name, {
            configurable: true, enumerable: true,
            get: function () { return cls; },
            set: function (value) { cls = value; apply(value); }
        });
    });

    // 封神虚空·BOSS之家(CommonNpcFbConfig[557])的「条件2」是 ScenesConfig[36620] 中
    // type52/装扮471(混沌大主宰仙环)。原生 MapCondTipItem.dataChanged 对 condStateJump
    // 只问 getPassCondIndex(sceneId)，整组还有主线/大陆条件时恒返回0，导致已激活仙环
    // 仍显示红色。这里只在渲染这条跳转提示时临时把该场景的pass结果换成对应单条条件，
    // 不改变真实进入校验，也不影响其它条件提示或服务端权威校验。
    function installFengshenBossHomeCondPatch(cls) {
        const proto = cls && cls.prototype;
        if (!proto || typeof proto.dataChanged !== "function" || proto.__localFengshenCondPatched) return;
        const original = proto.dataChanged;
        proto.dataChanged = function () {
            const data = this.data;
            const jumpId = data && (data.jumpId || data.id);
            const conf = data && data.btnId && global.iConf && global.iConf.CommonNpcFbConfig
                ? global.iConf.CommonNpcFbConfig[data.btnId] : null;
            const sceneId = conf && conf[1] ? conf[1].sceneId : 0;
            const fnc = global.getSys ? global.getSys("iFnc") : null;
            const scene = sceneId && global.iConf && global.iConf.ScenesConfig
                ? global.iConf.ScenesConfig[sceneId] : null;
            const group = scene && scene.cond && scene.cond[0];
            let conditionType = data && data.condType;
            // 1459是混沌大主宰仙环的跳转编号；对应进入条件为type52装扮471。
            if (!conditionType && jumpId === 1459) conditionType = 52;
            if (!fnc || !group || !conditionType || typeof fnc.getPassCondIndex !== "function" ||
                typeof fnc.getIsOpenArr !== "function")
                return original.apply(this, arguments);
            let index = -1;
            for (let i = 0; i < group.length; i++)
                if (group[i] && group[i].type === conditionType) { index = i; break; }
            if (index < 0) return original.apply(this, arguments);
            const flags = fnc.getIsOpenArr(sceneId);
            const pass = !!flags[index];
            const saved = fnc.getPassCondIndex;
            fnc.getPassCondIndex = function (target) {
                if (target === sceneId) return pass ? 1 : 0;
                return saved.apply(this, arguments);
            };
            try { return original.apply(this, arguments); }
            finally { fnc.getPassCondIndex = saved; }
        };
        if (original.funcallname) proto.dataChanged.funcallname = original.funcallname;
        proto.__localFengshenCondPatched = true;
    }
    if (global.MapCondTipItem) {
        installFengshenBossHomeCondPatch(global.MapCondTipItem);
    } else {
        let condTipClass = null;
        Object.defineProperty(global, "MapCondTipItem", {
            configurable: true, enumerable: true,
            get: function () { return condTipClass; },
            set: function (value) { condTipClass = value; installFengshenBossHomeCondPatch(value); }
        });
    }

    // 神龙启示录章节页签的原生 calculateTaskProgress 只把 isReceive()（已领奖）算进百分比，
    // 玩家把任务做完但还没逐条领奖时，页签仍显示很低进度，看起来像“完成却不显示完成”。
    // 这里只把 canReceive()（服务端已确认 value>=target）也计入进度百分比；章节本身是否
    // 显示“已完成”仍沿用原生 allCompleted=全部已领取，不绕过9/32领奖事务。
    function installLoongProgressPatch(cls) {
        const proto = cls && cls.prototype;
        if (!proto || typeof proto.calculateTaskProgress !== "function" ||
            proto.__localLoongProgressPatched) return;
        const original = proto.calculateTaskProgress;
        proto.calculateTaskProgress = function (type, index) {
            const result = original.apply(this, arguments);
            try {
                const groups = global.iConf && global.iConf.SystemTypeTaskConfig;
                const rows = groups && groups[type] && groups[type][index];
                if (!rows || !global.iTask || typeof global.iTask.getTaskData !== "function") return result;
                let progress = 0;
                for (const key in rows) {
                    const row = rows[key];
                    const task = global.iTask.getTaskData(Number(type), Number(index), Number(row.id));
                    if (!task) continue;
                    if ((typeof task.isReceive === "function" && task.isReceive()) ||
                        (typeof task.canReceive === "function" && task.canReceive())) {
                        progress += Number(row.progress) || 0;
                    }
                }
                result.progress = progress;
            } catch (error) {
                // 配置或任务数据短暂缺失时保持原生结果，不影响面板打开。
            }
            return result;
        };
        if (original.funcallname) proto.calculateTaskProgress.funcallname = original.funcallname;
        proto.__localLoongProgressPatched = true;
    }
    if (global.LoongTheRevelationCC) {
        installLoongProgressPatch(global.LoongTheRevelationCC);
    } else {
        let loongCls = null;
        Object.defineProperty(global, "LoongTheRevelationCC", {
            configurable: true,
            enumerable: true,
            get: function () { return loongCls; },
            set: function (value) { loongCls = value; installLoongProgressPatch(value); }
        });
    }

    // 元宝商店里没有火龙赐福的两张契约：原服 320003/320004 只由直购活动产出，商城配置里根本没有格子。
    // 服务端已在 LimitStoreConfig[5] 加了 17/18 两行，但客户端 iConf 来自固定资源包，
    // 这里按同一份数据补进客户端配置，商品格、价格与“每日限购”描述才能和服务端结算对上。
    const BLESSING_STORE_GOODS = {
        "17": {
            showC: { cond: [1], sys: 1 }, shopType: 5, index: 17, pageType: 1, showRp: 0,
            goods: [{ id: 320003, type: 1, count: 1 }], condition: { cond: [0], sys: 1 },
            sortN: 17, limitTxt: "每日限购", limit: 1,
            costInfo: [{ id: 33, type: 0, count: 500000 }], limitInfo: { count: 1, type: 1 }
        },
        "18": {
            showC: { cond: [1], sys: 1 }, shopType: 5, index: 18, pageType: 1, showRp: 0,
            goods: [{ id: 320004, type: 1, count: 1 }], condition: { cond: [0], sys: 1 },
            sortN: 18, limitTxt: "每日限购", limit: 1,
            costInfo: [{ id: 33, type: 0, count: 1500000 }], limitInfo: { count: 1, type: 1 }
        }
    };
    function syncBlessingStoreGoods() {
        const table = global.iConf && global.iConf.LimitStoreConfig;
        if (!table) return false;
        let shop = table[5];
        if (!shop) shop = table[5] = {};
        for (const key of Object.keys(BLESSING_STORE_GOODS)) {
            if (!shop[key]) shop[key] = JSON.parse(JSON.stringify(BLESSING_STORE_GOODS[key]));
        }
        return true;
    }
    (function retrySyncBlessingStoreGoods(times) {
        if (syncBlessingStoreGoods() || times <= 0) return;
        setTimeout(function () { retrySyncBlessingStoreGoods(times - 1); }, 500);
    })(20);

    // 商城面板每次 open 前再补一次，防止重连后配置被重新解码覆盖回原表。
    function installBlessingStorePatch(cls) {
        const proto = cls && cls.prototype;
        if (!proto || typeof proto.open !== "function" || proto.__localBlessingStorePatched) return;
        const original = proto.open;
        proto.open = function () {
            try { syncBlessingStoreGoods(); } catch (e) { /* 补配置失败时按原商城显示 */ }
            return original.apply(this, arguments);
        };
        if (original.funcallname) proto.open.funcallname = original.funcallname;
        proto.__localBlessingStorePatched = true;
    }
    if (global.ShopBasePanel) installBlessingStorePatch(global.ShopBasePanel);
    else {
        let shopBaseCls = null;
        Object.defineProperty(global, "ShopBasePanel", {
            configurable: true,
            enumerable: true,
            get: function () { return shopBaseCls; },
            set: function (value) { shopBaseCls = value; installBlessingStorePatch(value); }
        });
    }

    // 补签原配消耗 270092 绑定黄金，本地服没有该道具的产出源（玩家只有 270085 黄金），
    // 服务端已按等数量改用 270085 结算；这里同步改客户端配置，格子图标与提示才和实际扣费一致。
    function syncBlessingResignCost() {
        const table = global.iConf && global.iConf.DragonBlessingReSignConfig;
        if (!table) return false;
        let touched = false;
        for (const round in table) {
            const group = table[round];
            if (!group || typeof group !== "object") continue;
            for (const index in group) {
                const cost = group[index] && group[index].cost;
                if (!Array.isArray(cost)) continue;
                for (const row of cost) {
                    if (row && Number(row.type) === 1 && Number(row.id) === 270092) {
                        row.id = 270085;
                        touched = true;
                    }
                }
            }
        }
        return touched || true;
    }
    (function retrySyncBlessingResignCost(times) {
        if (syncBlessingResignCost() || times <= 0) return;
        setTimeout(function () { retrySyncBlessingResignCost(times - 1); }, 500);
    })(20);

    // 赐福面板每次打开前再改一遍，避免重连重新解码配置后回退成绑定黄金。
    function installBlessingResignPatch(cls) {
        const proto = cls && cls.prototype;
        if (!proto || typeof proto.open !== "function" || proto.__localBlessingResignPatched) return;
        const original = proto.open;
        proto.open = function () {
            try { syncBlessingResignCost(); } catch (e) { /* 改配置失败按原样显示 */ }
            return original.apply(this, arguments);
        };
        if (original.funcallname) proto.open.funcallname = original.funcallname;
        proto.__localBlessingResignPatched = true;
    }
    if (global.FireDragonBlessingWin) installBlessingResignPatch(global.FireDragonBlessingWin);
    else {
        let blessingCls = null;
        Object.defineProperty(global, "FireDragonBlessingWin", {
            configurable: true,
            enumerable: true,
            get: function () { return blessingCls; },
            set: function (value) { blessingCls = value; installBlessingResignPatch(value); }
        });
    }

    // 寻龙大典“前往”点的是屠龙战场 26001，客户端 checkEnterFb 会先跑场景条件组：
    // 该组是“时间段 11:00-23:59:59(type26) + 灰度分组(type3 value8)”，type3 在本服没有对应灰度，
    // 条件不成立时点“前往”只弹提示、连 1/68 都不发。这里只摘掉 type3 那一项，保留时间段限制。
    function syncSeekDragonEntryCond() {
        const scenes = global.iConf && global.iConf.ScenesConfig;
        const scene = scenes && scenes["26001"];
        if (!scene || !Array.isArray(scene.cond)) return false;
        let touched = false;
        scene.cond.forEach(function (group) {
            if (!Array.isArray(group)) return;
            for (let i = group.length - 1; i >= 0; i--) {
                const item = group[i];
                if (item && Number(item.type) === 3) {
                    group.splice(i, 1);
                    touched = true;
                }
            }
        });
        return touched;
    }
    (function retrySyncSeekDragonEntryCond(times) {
        if (syncSeekDragonEntryCond() || times <= 0) return;
        setTimeout(function () { retrySyncSeekDragonEntryCond(times - 1); }, 500);
    })(20);

    // 客户端 JS 异常只出现在浏览器控制台，服务端日志里看不到，“点了没反应”就无从定位。
    // 这里把未捕获异常与未处理的 Promise 拒绝转发到 /api/client-diag，落进同一份日志。
    (function installClientErrorBeacon() {
        let sent = 0;
        function report(text) {
            if (sent >= 20) return;
            sent++;
            try {
                fetch("/api/client-diag", {
                    method: "POST",
                    headers: { "Content-Type": "text/plain" },
                    body: "JS异常 " + String(text || "").slice(0, 800)
                }).catch(function () { });
            } catch (e) { /* 上报失败不影响游戏 */ }
        }
        global.addEventListener("error", function (event) {
            report((event.message || "error") + " @ " + (event.filename || "") + ":" + (event.lineno || 0));
        });
        global.addEventListener("unhandledrejection", function (event) {
            const reason = event && event.reason;
            report("Promise " + ((reason && (reason.message || reason)) || "rejected"));
        });
    })();

    // 外部脚本的运行异常不会使 script.onload 失败，boot 应检查此完成标记。
    global.localClientAdapterReady = true;
})(window);

// 群雄逐鹿「武林盟主（城主）奖励」：原客户端要求活动未开启(!openState)才亮"领取"，
// 本服活动常开，按钮永远出不来；这里在原有渲染逻辑之后强制补显并解掉 openState 限制。
(function (global) {
    function patch() {
        var cls = global.ContendersRivalryRewardItem1;
        if (!cls || cls.prototype.__localTopAwardPatched) { return !!cls; }
        var proto = cls.prototype, original = proto.dataChanged;
        proto.dataChanged = function () {
            var result = original.apply(this, arguments);
            try {
                var cc = this.cc;
                if (!cc || cc.topRewardState) { return result; }
                if (cc.myGuildRank === undefined || cc.myGuildRank === null || cc.myGuildRank === -1) { return result; }
                if (this.getBtn) { this.getBtn.visible = true; }
                if (this.imgReceive) { this.imgReceive.visible = false; }
            } catch (error) {
            }
            return result;
        };
        proto.__localTopAwardPatched = true;
        return true;
    }
    if (!patch()) {
        var tries = 0, timer = global.setInterval(function () {
            if (patch() || ++tries > 40) { global.clearInterval(timer); }
        }, 250);
    }
})(window);

/* ===== 攻城夺宝：城池前置条件放行 =====
   单区私服没有真实的跨服对手，原版 checkEnterCityById 要求"敌方已打下若干前置城池"
   才允许进入，本服永远满足不了，导致敌城池点不进、据点无法挑战。
   这里直接放行（返回 true），据点面板与挑战流程保持原版逻辑。 */
(function (global) {
    'use strict';
    function patch() {
        var C = global.CrossAttackCitiesCC;
        if (!C || !C.prototype) { return false; }
        if (C.prototype.__localEnterCityPatched) { return true; }
        C.prototype.checkEnterCityById = function () { return true; };
        C.prototype.__localEnterCityPatched = true;
        return true;
    }
    if (!patch()) {
        var tries = 0, timer = global.setInterval(function () {
            if (patch() || ++tries > 40) { global.clearInterval(timer); }
        }, 250);
    }
})(window);

/* ===== 攻城夺宝：退出据点层后刷新城外数据 =====
   原版从城池内景返回时不再请求 41/3，导致外面"未攻破 (x/y)"停在旧数字。
   这里在 removeSitePanel 之后补一次 sendCacData()。 */
(function (global) {
    'use strict';
    function patch() {
        var P = global.CrossAttackCitiesPanel;
        if (!P || !P.prototype || typeof P.prototype.removeSitePanel !== 'function') { return false; }
        if (P.prototype.__localSiteExitPatched) { return true; }
        var original = P.prototype.removeSitePanel;
        P.prototype.removeSitePanel = function () {
            var result = original.apply(this, arguments);
            try { if (this.cc && typeof this.cc.sendCacData === 'function') { this.cc.sendCacData(); } } catch (error) { }
            return result;
        };
        P.prototype.__localSiteExitPatched = true;
        return true;
    }
    if (!patch()) {
        var tries = 0, timer = global.setInterval(function () {
            if (patch() || ++tries > 40) { global.clearInterval(timer); }
        }, 250);
    }
})(window);

/* ===== 攻城夺宝：进攻次数放开到 999 =====
   客户端配置来自只读的 config.cfg，运行时把 GuildAtkDefBaseConfig.atkCount 调高；
   服务端对应 tables/GuildAtkDefBaseConfig.json 已改为 999。 */
(function (global) {
    'use strict';
    function patch() {
        var c = global.iConf && global.iConf.GuildAtkDefBaseConfig;
        if (!c) { return false; }
        if (c.__localAtkCountPatched) { return true; }
        c.atkCount = 999;
        c.__localAtkCountPatched = true;
        return true;
    }
    if (!patch()) {
        var tries = 0, timer = global.setInterval(function () {
            if (patch() || ++tries > 240) { global.clearInterval(timer); }
        }, 250);
    }
})(window);

/* ===== 合道飞升：点「飞升」立即开通并关闭面板 =====
   1) 原版 onAscensionTap 先播 AscensionLevelBaseConfig.taskCompleteEff 动画，动画播完的
      回调里才发请求；本地缺这套动画时回调不触发，画面停在“飞升成功”，请求一条都不发。
   2) 这个面板没有关闭按钮，原版只在收到 0/83 后由 onSystemOpen 关闭；一旦判断条件不满足，
      玩家就彻底卡死（面板关不掉、五个入口也点不动）。
   这里：点「飞升」直接发 1133/146/145 三个系统点击，800ms 后无条件 CLOSE()；
   onSystemOpen 也改成收到开放消息就关。 */
(function (global) {
    'use strict';
    function closeWin(win) {
        if (!win) { return; }
        if (typeof win.CLOSE === 'function') { win.CLOSE(); return; }
        if (typeof win.close === 'function') { win.close(); }
    }
    function sendClicks() {
        var sys = global.sysClasses;
        if (!sys || !sys.GameLogic) { return; }
        var logic = sys.GameLogic.ins();
        if (!logic || typeof logic.sendSysClick !== 'function') { return; }
        logic.sendSysClick(1133);
        logic.sendSysClick(146);
        logic.sendSysClick(145);
    }
    function patch() {
        var W = global.AscensionTaskWin;
        if (!W || !W.prototype) { return false; }
        if (W.prototype.__localAscensionPatchedV2) { return true; }
        W.prototype.onAscensionTap = function () {
            if (this.requestPending) { return; }
            this.requestPending = true;
            try { sendClicks(); } catch (error) { }
            var self = this;
            global.setTimeout(function () { try { closeWin(self); } catch (error) { } }, 800);
        };
        // 服务端已经放行 1133/146/145，收到任何开放消息就直接关，不再二次判断 isSysOpen。
        W.prototype.onSystemOpen = function () {
            if (!this.requestPending) { return; }
            this.requestPending = false;
            try { closeWin(this); } catch (error) { }
        };
        W.prototype.__localAscensionPatchedV2 = true;
        return true;
    }
    if (!patch()) {
        var tries = 0, timer = global.setInterval(function () {
            if (patch() || ++tries > 240) { global.clearInterval(timer); }
        }, 250);
    }
})(window);

/* ===== 合道飞升：五个入口直接进对应玩法 =====
   原版 onPreviewTap 先用 isSysOpen(1133) 判断：没开放只弹“预览窗”(AscensionPreviewWin)，
   看着就像按钮点不动。本服飞升各玩法已经全部开放，这里直接按 jump 打开对应界面。 */
(function (global) {
    'use strict';
    function patch() {
        var W = global.AscensionTaskWin;
        if (!W || !W.prototype) { return false; }
        if (W.prototype.__localAscensionPreviewPatched) { return true; }
        W.prototype.onPreviewTap = function (event) {
            var item = event && event.item;
            if (!item || item.jump === undefined || item.jump === null) { return; }
            try { global.GlobalFun.gainItemTap(item.jump); } catch (error) { }
        };
        W.prototype.__localAscensionPreviewPatched = true;
        return true;
    }
    if (!patch()) {
        var tries = 0, timer = global.setInterval(function () {
            if (patch() || ++tries > 240) { global.clearInterval(timer); }
        }, 250);
    }
})(window);

/* ===== 飞升等级：放行 1133 的系统任务门槛 =====
   OpenSystemConfig[1133].taskLimit = [[127,1,1],[127,1,2]]，客户端进飞升等级前会要求
   SystemTypeTaskConfig 里 1137 的两条系统任务（"拥有神魂元婴"/"拥有原初核心"）已领取，
   本服没有跑这套系统任务，所以永远弹"拥有神魂元婴拥有原初核心开启飞升等级"。
   服务端已经按 OpenSystems 控制实际开放，这里只对这两条飞升任务返回满足，其余门槛不动。 */
(function (global) {
    'use strict';
    function isAscensionTask(row) {
        return !!row && row.length >= 3 && row[0] === 127 && row[1] === 1 && (row[2] === 1 || row[2] === 2);
    }
    function allAscension(list) {
        if (!list || !list.length) { return false; }
        for (var i = 0; i < list.length; i++) { if (!isAscensionTask(list[i])) { return false; } }
        return true;
    }
    function patch() {
        var O = global.OpenSystem;
        if (!O || typeof O.checkSysTaskLimit !== 'function') { return false; }
        if (O.__localAscensionTaskPatched) { return true; }
        var original = O.checkSysTaskLimit, originalOr = O.checkSysTaskLimitOr;
        O.checkSysTaskLimit = function (list) {
            if (allAscension(list)) { return true; }
            return original.apply(this, arguments);
        };
        if (typeof originalOr === 'function') {
            O.checkSysTaskLimitOr = function (list) {
                if (allAscension(list)) { return true; }
                return originalOr.apply(this, arguments);
            };
        }
        O.__localAscensionTaskPatched = true;
        return true;
    }
    if (!patch()) {
        var tries = 0, timer = global.setInterval(function () {
            if (patch() || ++tries > 240) { global.clearInterval(timer); }
        }, 250);
    }
})(window);

/* ===== 飞升符文：放行“品质符文”参与镶嵌 =====
   客户端的镶嵌入口只认 getRuneConfig(3320xx)，而品质符文（紫色332081~棱彩332085）
   只是“同品质符文本体”的抽取材料，在 RuneAscensionConfig 里没有条目，
   于是点「镶嵌」恒弹 ascensionRune003「已镶嵌更高级符文」并且根本不发 80/211。
   本服服务端在 80/211 里已按品质随机产出同品质符文本体，这里只放开品质上限判断，
   符文本体之间“同类型只生效最高品质”的原有规则保持不变。 */
(function (global) {
    'use strict';
    var QUALITY_START = 332081, QUALITY_END = 332085;
    function isQualityRune(id) { return id >= QUALITY_START && id <= QUALITY_END; }
    function patch() {
        var CC = global.AscensionRuneCC;
        if (!CC || !CC.prototype || typeof CC.prototype.canInlayRune !== 'function') { return false; }
        if (CC.prototype.__localRuneQualityPatched) { return true; }
        var original = CC.prototype.canInlayRune;
        CC.prototype.canInlayRune = function (configId) {
            if (isQualityRune(configId)) { return true; }
            return original.apply(this, arguments);
        };
        CC.prototype.__localRuneQualityPatched = true;
        return true;
    }
    if (!patch()) {
        var tries = 0, timer = global.setInterval(function () {
            if (patch() || ++tries > 240) { global.clearInterval(timer); }
        }, 250);
    }
})(window);
/* ===== 飞升符文：给“品质符文”折算 query =====
   品质符文（紫色332081~棱彩332085）在 RuneAscensionConfig 里没有条目，
   客户端的镶嵌（canInlayRune）、熔炼筛选（isRecastItem）与配方匹配（findConfig）
   都要读 getRuneConfig(configID).query，没有条目就一律判为“不可用”。
   这里给它们补一条合成配置：query 按品质折算成 1~5、type 固定 0，
   于是镶嵌不再要求“同类型更高品质”，熔炼只按客户端原有规则接受 1~3 品质。 */
(function (global) {
    'use strict';
    var QUALITY_START = 332081, QUALITY_END = 332085;
    function isQualityRune(id) { return id >= QUALITY_START && id <= QUALITY_END; }
    function patch() {
        var CC = global.AscensionRuneCC;
        if (!CC || !CC.prototype || typeof CC.prototype.getRuneConfig !== 'function') { return false; }
        if (CC.prototype.__localRuneQualityQueryPatched) { return true; }
        var original = CC.prototype.getRuneConfig;
        CC.prototype.getRuneConfig = function (configId) {
            var row = original.apply(this, arguments);
            if (row) { return row; }
            if (isQualityRune(configId)) {
                return {
                    itemId: configId,
                    query: configId - QUALITY_START + 1,
                    type: 0,
                    runeEffectId: 0,
                    itemEff: ''
                };
            }
            return row;
        };
        CC.prototype.__localRuneQualityQueryPatched = true;
        return true;
    }
    if (!patch()) {
        var tries = 0, timer = global.setInterval(function () {
            if (patch() || ++tries > 240) { global.clearInterval(timer); }
        }, 250);
    }
})(window);
/* ===== 提升→帝器炼制：打开沉默剑冢·极道帝器页 =====
   ElevateConf[152]「帝器炼制」的跳转链路是 GainItemConfig[2139] = [400,"DiQiSubPanel",6]，
   即 openCustomUI([[400,"DiQiSubPanel"],false], 6) → openWin("customType400","DiQiSubPanel",...)，
   最终落到 customType400（创灭/沉默剑冢）窗口。
   CustomWin 建页签时走 checkPanelConditions → isSysOpen(limitSysId)：极道帝器页签是
   CustomWinConf[400][4]（cls DiQiSubPanel，limitSysId 986），条件不满足时整页不创建，
   窗口退回第一页「剑修境界」——就是实机看到的跳错页签。
   这里补两件事：① DiQiSubPanel 声明 canBypassSysOpen 让页签无论关卡条件都建出来；
   ② 页签建好后按类名选中 DiQiSubPanel（原生只把类名塞进 openIdOrCls，并不负责选中）。 */
(function (global) {
    "use strict";
    var TARGET = "DiQiSubPanel";

    function markBypass() {
        var cls = global.DiQiSubPanel;
        if (!cls) { return false; }
        if (typeof cls.canBypassSysOpen !== "function") {
            cls.canBypassSysOpen = function () { return true; };
        }
        return true;
    }

    function selectTarget(win) {
        if (!win || win.openIdOrCls !== TARGET || !win.showPanels) { return; }
        for (var i = 0; i < win.showPanels.length; i++) {
            if (win.showPanels[i].cls !== TARGET) { continue; }
            if (typeof win.setTabSelectIndex === "function") {
                win.setTabSelectIndex(TARGET);
            } else {
                if (win.tab) { win.tab.selectedIndex = i; }
                if (win.viewStack) { win.viewStack.selectedIndex = i; }
            }
            return;
        }
    }

    function patchWin() {
        var W = global.CustomWin;
        if (!W || !W.prototype || typeof W.prototype.refreshTabDisplay !== "function") { return false; }
        if (W.prototype.__localDiqiTabPatched) { return true; }
        var original = W.prototype.refreshTabDisplay;
        W.prototype.refreshTabDisplay = function () {
            var result = original.apply(this, arguments);
            try {
                selectTarget(this);
                if (this.openIdOrCls === TARGET) {
                    var self = this;
                    global.setTimeout(function () { try { selectTarget(self); } catch (e) { } }, 300);
                }
            } catch (error) { /* 选中失败就保持默认页签 */ }
            return result;
        };
        if (original.funcallname) { W.prototype.refreshTabDisplay.funcallname = original.funcallname; }
        W.prototype.__localDiqiTabPatched = true;
        return true;
    }

    function patch() { return markBypass() && patchWin(); }
    if (!patch()) {
        var tries = 0, timer = global.setInterval(function () {
            if (patch() || ++tries > 240) { global.clearInterval(timer); }
        }, 250);
    }

    // 神躯镇狱（第59章）：正式服要求盘古神装9阶才能转化镇狱神力。
    // 本地阶段不挡按钮：材料够就直接提交66/8，服务端同步放宽同一门槛。
    function patchShenQu() {
        var W = global.EighteenIslandTaskTipsWin6 && global.EighteenIslandTaskTipsWin6.prototype;
        if (!W || typeof W.onTouchBtn1 !== "function" || typeof W.updateView !== "function") { return false; }
        if (W.__localShenQuPatched) { return true; }
        var originalTouch = W.onTouchBtn1;
        W.onTouchBtn1 = function () {
            try {
                var misc = this.miscConf;
                var bag = global.iBag;
                if (misc && misc.shenQuCost && bag && typeof bag.isConsumeEnough === "function" &&
                    bag.isConsumeEnough(misc.shenQuCost, true) && this.cc &&
                    typeof this.cc.send18IslandTask9Data === "function") {
                    this.cc.send18IslandTask9Data();
                    return;
                }
            } catch (error) { }
            return originalTouch.apply(this, arguments);
        };
        if (originalTouch.funcallname) { W.onTouchBtn1.funcallname = originalTouch.funcallname; }
        var originalUpdate = W.updateView;
        W.updateView = function () {
            var result = originalUpdate.apply(this, arguments);
            try {
                if (this.btn && global.Colors && typeof global.Colors.setGray === "function") {
                    global.Colors.setGray(this.btn, false);
                }
            } catch (error) { }
            return result;
        };
        if (originalUpdate.funcallname) { W.updateView.funcallname = originalUpdate.funcallname; }
        W.__localShenQuPatched = true;
        return true;
    }

    if (!patchShenQu()) {
        var shenQuTries = 0, shenQuTimer = global.setInterval(function () {
            if (patchShenQu() || ++shenQuTries > 240) { global.clearInterval(shenQuTimer); }
        }, 250);
    }
})(window);
/* 极道帝器的二级页签（成道一觉/合道二觉/超脱三觉/帝器内功/帝器注灵/帝器炼制）
   在客户端配置里每条都挂 limitSysId 986。原服 986 的 openday 是 50，本地服个人日历还没到，
   CustomSubPanel 构建时按 isSysOpen(986) 把这些页签整体丢弃，面板只剩九格帝器槽，
   于是用户找不到「升级/觉醒」按钮。这里把 986 门槛换成必然开启的 1 号系统。 */
(function (global) {
    "use strict";
    var DIQI_SYS = 986;
    var FALLBACK = 1;

    function relax() {
        var conf = global.iConf;
        if (!conf || !conf.CustomSubWinConfig || !conf.CustomSubWinConfig[8]) { return false; }
        var tabs = conf.CustomSubWinConfig[8];
        for (var key in tabs) {
            if (tabs[key] && Number(tabs[key].limitSysId) === DIQI_SYS) { tabs[key].limitSysId = FALLBACK; }
        }
        var outer = conf.CustomWinConf && conf.CustomWinConf[400];
        if (outer) {
            for (var index in outer) {
                if (outer[index] && Number(outer[index].limitSysId) === DIQI_SYS) {
                    outer[index].limitSysId = FALLBACK;
                }
            }
        }
        return true;
    }

    if (!relax()) {
        var tries = 0, timer = global.setInterval(function () {
            if (relax() || ++tries > 240) { global.clearInterval(timer); }
        }, 250);
    }
})(window);
/* 觉醒赞助礼包（AddUp103）面板：DiqiAwakeGiftPanel.open 不查询 27/40，
   dataMap[103] 缺失时 doUpdateView 直接读 data 抛异常，购买按钮点了没有任何反应。
   这里打开面板就主动拉一次状态，数据到达后按自身方法重渲染。 */
(function (global) {
    "use strict";
    var GIFT_TYPE = 103;

    function patch() {
        var cls = global.DiqiAwakeGiftPanel;
        if (!cls || !cls.prototype || typeof cls.prototype.open !== "function") { return false; }
        if (cls.prototype.__localDiqiGiftPatched) { return true; }
        var original = cls.prototype.open;
        cls.prototype.open = function () {
            var self = this;
            var result;
            try { result = original.apply(this, arguments); } catch (error) { /* 数据未到时先跳过渲染 */ }
            try {
                var sys = global.getSys && global.getSys("RechargeRewardSys");
                if (sys && typeof sys.sendUpdate === "function") { sys.sendUpdate(GIFT_TYPE); }
                global.setTimeout(function () {
                    try { if (self.doUpdateView) { self.doUpdateView(); } } catch (error) { }
                }, 500);
            } catch (error) { }
            return result;
        };
        if (original.funcallname) { cls.prototype.open.funcallname = original.funcallname; }
        cls.prototype.__localDiqiGiftPatched = true;
        return true;
    }

    if (!patch()) {
        var tries = 0, timer = global.setInterval(function () {
            if (patch() || ++tries > 240) { global.clearInterval(timer); }
        }, 250);
    }
})(window);
/* 觉醒赞助（CustomWinConf[589] -> DiqiAwakeGiftPanel）同样被 limitSysId 986 卡住：
   CustomWin.createPanels 里 createPanel 返回 0 个面板时，会 TipsCenter(this.tipsStr)
   也就是「敬请期待」，然后直接关窗。这里同时放宽配置（986->1、iosVerify->0）
   并给面板类挂 canBypassSysOpen，双保险。 */
(function (global) {
    "use strict";

    var DIQI_SYS = 986;
    var FALLBACK = 1;
    var GIFT_WIN = 589;

    function patchClass() {
        var cls = global.DiqiAwakeGiftPanel;
        if (cls && !cls.canBypassSysOpen) { cls.canBypassSysOpen = function () { return true; }; }
        return !!cls;
    }

    function relax() {
        var conf = global.iConf;
        if (!conf || !conf.CustomWinConf || !conf.CustomWinConf[GIFT_WIN]) { return false; }
        var group = conf.CustomWinConf[GIFT_WIN];
        for (var key in group) {
            var item = group[key];
            if (!item) { continue; }
            if (Number(item.limitSysId) === DIQI_SYS) { item.limitSysId = FALLBACK; }
            if (Number(item.iosVerify) === 1) { item.iosVerify = 0; }
        }
        return patchClass();
    }

    if (!relax()) {
        var tries = 0, timer = global.setInterval(function () {
            if (relax() || ++tries > 240) { global.clearInterval(timer); }
        }, 250);
    }
})(window);
/* 「帝器炼制」ComposeTabConfig[21] 的八个族（94~101）在 ComposeConfig 里都挂 sysId 986。
   CompoundCC.getTypeSubDataArr 用 isSysOpen(p.sysId) 过滤族，本地 986 判假时整列族被丢弃，
   左侧「紫品帝器/橙品帝器/…」全空，中间只剩“您暂无任何满足条件的材料”。
   sysId 置 0 表示该族不校验系统开放（服务端 94~101 已接通）。 */
(function (global) {
    "use strict";

    var DIQI_SYS = 986;
    var TAB = 21;

    function relax() {
        var conf = global.iConf;
        if (!conf || !conf.ComposeConfig || !conf.ComposeTabConfig || !conf.ComposeTabConfig[TAB]) { return false; }
        var types = conf.ComposeTabConfig[TAB].compTypes || [];
        for (var index = 0; index < types.length; index++) {
            var item = conf.ComposeConfig[types[index]];
            if (item && Number(item.sysId) === DIQI_SYS) { item.sysId = 0; }
        }
        return true;
    }

    if (!relax()) {
        var tries = 0, timer = global.setInterval(function () {
            if (relax() || ++tries > 240) { global.clearInterval(timer); }
        }, 250);
    }
})(window);
/* 「灭霸手套」背包页签（BagWin 最后一页）的开放判定写死为
   GiftCC.lotteryData[GiftType.miebaGloves(2)].lotteryMap[1] 是否存在，
   本地没买 30 元灭霸原石礼包时服务端不下发该记录 → isOpen=false，
   点击只弹 miebaTips1「开服第N天，购买30元灭霸原石礼包后解锁」。
   这里在 BagWin.updateTab 之前补一条“已购买”标记，让页签正常解锁。
   window.sysClasses[X].ins() 是客户端 getSys 的同一实例来源，改的就是同一对象。 */
(function (global) {
    "use strict";

    var GLOVE_GIFT_TYPE = 2;
    var TRIES = 0;

    function injectOnce() {
        var classes = global.sysClasses;
        if (!classes || !classes.GiftCC) { return false; }
        var cc;
        try { cc = classes.GiftCC.ins(); } catch (e) { return false; }
        if (!cc || !cc.lotteryData) { return false; }
        var data = cc.lotteryData[GLOVE_GIFT_TYPE];
        if (!data) { return false; }
        if (!data.lotteryMap) { data.lotteryMap = {}; }
        if (!data.lotteryMap[1]) {
            data.lotteryMap[1] = 1;
        }
        return true;
    }

    function patch() {
        var cls = global.BagWin;
        if (!cls || !cls.prototype) { return false; }
        var proto = cls.prototype;
        if (proto.__thanosGloveBagPatched) { return true; }
        proto.__thanosGloveBagPatched = true;
        var orig = proto.updateTab;
        if (typeof orig === "function") {
            proto.updateTab = function () {
                try { injectOnce(); } catch (e) { }
                return orig.apply(this, arguments);
            };
        }
        return true;
    }

    if (!patch() || !injectOnce()) {
        var timer = global.setInterval(function () {
            var ok = patch() && injectOnce();
            if (ok || ++TRIES > 240) { global.clearInterval(timer); }
        }, 250);
    }
})(window);

/* 万界争锋招募：面板“跳过动画”勾选框读的是 drawSys.curType，而 CountryWarDrawSys 只维护
   drawType，curType 恒为 undefined。于是勾选写进 drawSkipMap[undefined] 并发出
   type=undefined 的 143/6，服务端回包按 key 重建地图时该键丢失，勾选被立刻还原成未勾选。
   这里把面板里读写的键改成当前选中档位的真实 type（configArr[index].type），
   服务端仍按 type 落库，回包就能对上。 */
(function (global) {
    "use strict";

    var TRIES = 0;

    function currentType(view) {
        var arr = view && view.configArr;
        var index = view && view.index;
        var row = arr && arr[index];
        return row && row.type ? row.type : undefined;
    }

    function patch() {
        var cls = global.CountryWarDrawNewWin;
        if (!cls || !cls.prototype) { return false; }
        var proto = cls.prototype;
        if (proto.__countryWarSkipPatched) { return true; }
        proto.__countryWarSkipPatched = true;

        var update = proto.updateCheckbox;
        if (typeof update === "function") {
            proto.updateCheckbox = function () {
                var type = currentType(this);
                if (type === undefined || !this.skipCb) { return update.apply(this, arguments); }
                this.skipCb.selected = !!this.drawSys.drawSkipMap[type];
            };
        }

        var change = proto.onSkipCbChange;
        if (typeof change === "function") {
            proto.onSkipCbChange = function () {
                var type = currentType(this);
                if (type === undefined || !this.skipCb) { return change.apply(this, arguments); }
                var state = !!this.skipCb.selected;
                this.drawSys.drawSkipMap[type] = state;
                this.drawSys.sendDrawSkip(type, state);
            };
        }

        // 服务端回包按已知档位重建地图；当前档位没被带回来时保留本地勾选，避免界面回弹。
        var sysCls = global.CountryWarDrawSys;
        if (sysCls && sysCls.prototype && !sysCls.prototype.__countryWarSkipGuard) {
            sysCls.prototype.__countryWarSkipGuard = true;
            var post = sysCls.prototype.postDrawSkip;
            if (typeof post === "function") {
                sysCls.prototype.postDrawSkip = function () {
                    var type = this.curType;
                    var before = this.drawSkipMap ? this.drawSkipMap[type] : undefined;
                    var result = post.apply(this, arguments);
                    if (before !== undefined && type !== undefined && this.drawSkipMap[type] === undefined) {
                        this.drawSkipMap[type] = before;
                    }
                    return result;
                };
            }
        }
        return true;
    }

    if (!patch()) {
        var timer = global.setInterval(function () {
            if (patch() || ++TRIES > 240) { global.clearInterval(timer); }
        }, 250);
    }
})(window);

// 超值豪礼/终身特权左侧档位弹窗（LeftPayGuideAwardWin2）的购买按钮，读“下一档”配置时没有判空：
// 当前已是最后一档（RechargeItemsConfig 最大 id=6）时 this.id+1 取到 undefined，
// 读 i.limitGiftGain 直接抛 TypeError，弹出“异常 Cannot read properties of undefined (reading 'limitGiftGain')”。
// 这里补判空并按原逻辑执行，最后一档给出提示后正常关闭。
(function (global) {
    function patch() {
        var proto = global.LeftPayGuideAwardWin2 && global.LeftPayGuideAwardWin2.prototype;
        if (!proto || proto.__localBuyGuard) { return !!proto; }
        proto.__localBuyGuard = true;
        proto.onBuy = function () {
            try {
                var sys = global.getSys ? global.getSys("Recharge") : null;
                var conf = global.iConf ? global.iConf.RechargeItemsConfig : null;
                var id = Number(this.id);
                var nextId = id + 1;
                var next = conf ? conf[nextId] : null;
                if (sys && typeof sys.getOrderByIndex === "function" && sys.getOrderByIndex(id)) {
                    if (!next) {
                        if (typeof global.showLocalMessage === "function") {
                            global.showLocalMessage("该档位已是最高档，没有更高档位可购买");
                        }
                    } else if (!sys.getOrderByIndex(nextId) && next.limitGiftGain &&
                        global.GlobalFun && typeof global.GlobalFun.gainItemTap === "function") {
                        global.GlobalFun.gainItemTap(next.limitGiftGain);
                    }
                }
            } catch (error) {
                if (global.console && global.console.warn) { global.console.warn("LeftPayGuideAwardWin2.onBuy 兜底", error); }
            }
            this.CLOSE();
        };
        return true;
    }
    if (!patch()) {
        var tries = 0;
        var timer = global.setInterval(function () {
            if (patch() || ++tries > 240) { global.clearInterval(timer); }
        }, 250);
    }
})(window);
// 充值面板「豪礼」页签用的是 RechargeRewardPanel：data 取 RechargeRewardSys.dataMap[this.type]，
// 服务端 S27/40 只下发已接通的 AddUp 类型，未下发时 data 为 undefined，
// setTab 里 (0,p.map2Array)(this.data.typeConfig) 直接抛
// "Cannot read properties of undefined (reading 'typeConfig')"，整窗弹“异常”。
// 这里在 setTab 前补一个只读空壳：档位列表取自客户端 iConf.AddUpConfig[type]，
// 购买/领取态一律按未购买未领取，按钮点击仍由服务端校验（未接通类型会回“该礼包业务尚未开放。”）。
// 同时向服务端补发一个 /h32/diag/rrpanel-<type>.js 请求，让静态资源 404 日志记下缺失类型。
(function (global) {
    function makeStub(type) {
        var conf = global.iConf && global.iConf.AddUpConfig ? global.iConf.AddUpConfig[type] : null;
        function firstConf() {
            if (!conf) { return null; }
            for (var key in conf) { return conf[key]; }
            return null;
        }
        return {
            type: type, recharge: 0, time: 0, startTime: 0, endTime: 0, freeStatus: 1, buyCount: 0,
            buyMap: {}, getMap: {}, buyTimeMap: {},
            gotStateById: function () { return false; },
            boughtStateById: function () { return false; },
            gotSpecialHaveById: function () { return false; },
            gotZhuangBanHaveById: function () { return false; },
            getHaveGet: function () { return false; },
            preLimitEnough: function () { return true; },
            isOpen: function () { return true; },
            getEndTime: function () { return 0; },
            getLevelIndex: function () { return 0; },
            getLevelGiftList: function () { return []; },
            getConfigById: function (id) { return conf ? conf[id] : null; },
            getCurConf: function () { return firstConf(); },
            getRechargeRmbById: function () { return 0; }
        };
    }
    function ensure(type) {
        var sys = global.getSys ? global.getSys("RechargeRewardSys") : null;
        if (!sys || !sys.dataMap || type === undefined || type === null || sys.dataMap[type]) { return false; }
        sys.dataMap[type] = makeStub(type);
        if (global.console && global.console.warn) {
            global.console.warn("RechargeRewardPanel 缺少 dataMap[" + type + "]，已补空壳（该累充类型服务端未下发）");
        }
        try {
            fetch("/h32/diag/rrpanel-" + type + ".js", { cache: "no-store" }).catch(function () { });
        } catch (error) { }
        return true;
    }
    function patch() {
        var proto = global.RechargeRewardPanel && global.RechargeRewardPanel.prototype;
        if (!proto || proto.__localDataGuard) { return !!proto; }
        proto.__localDataGuard = true;
        // type 为空时 data 仍取不到，setTab/doUpdateView 内再抛也不再弹“异常”框，只留一条警告。
        var setTab = proto.setTab;
        if (typeof setTab === "function") {
            proto.setTab = function () {
                ensure(this.type);
                try {
                    return setTab.apply(this, arguments);
                } catch (error) {
                    if (global.console && global.console.warn) {
                        global.console.warn("RechargeRewardPanel.setTab 兜底 type=" + this.type, error);
                    }
                    return false;
                }
            };
            proto.setTab.funcallname = setTab.funcallname;
        }
        var update = proto.doUpdateView;
        if (typeof update === "function") {
            proto.doUpdateView = function () {
                ensure(this.type);
                try {
                    return update.apply(this, arguments);
                } catch (error) {
                    if (global.console && global.console.warn) {
                        global.console.warn("RechargeRewardPanel.doUpdateView 兜底 type=" + this.type, error);
                    }
                }
            };
            proto.doUpdateView.funcallname = update.funcallname;
        }
        return true;
    }
    if (!patch()) {
        var tries = 0;
        var timer = global.setInterval(function () {
            if (patch() || ++tries > 240) { global.clearInterval(timer); }
        }, 250);
    }
})(window);

// ==== 深海之馈「豪礼」累充门槛（2026-12-18） =================================
// AddUpConfig[2] 四档原本没有 recharge 字段，面板 needRecharge() 恒为 0，
// 未达累充额度也能点激活。这里注入与服务端 DeepSeaGiftHelper.Tiers 完全一致的门槛，
// 面板会显示“再充值 N 元解锁激活条件”，服务端仍按同一张表二次校验。
(function (global) {
    if (global.__localDeepSeaGate) { return; }
    global.__localDeepSeaGate = true;
    var thresholds = { 1: 68, 2: 188, 3: 388, 4: 648 };
    function patch() {
        var conf = global.iConf && global.iConf.AddUpConfig && global.iConf.AddUpConfig[2];
        if (!conf) { return false; }
        Object.keys(thresholds).forEach(function (id) {
            var row = conf[id];
            if (row && !row.recharge) { row.recharge = thresholds[id]; }
        });
        return true;
    }
    if (!patch()) {
        var tries = 0;
        var timer = global.setInterval(function () {
            if (patch() || ++tries > 240) { global.clearInterval(timer); }
        }, 250);
    }
})(window);
// ==== 混沌之地七境入口挂进五行地狱族切换（2026-12-19） =======================
// 混沌之地★庚金境…极阳境 的 CommonNpcConfig[205~211] 只在
// BossReminderBaseConfig.fIds 里出现，那条列表属于「BOSS复活提醒」面板族，
// 主界面「首领」面板根本不渲染它；而五行地狱面板(FiveElementFbSelectPanel)
// 的左右翻页只认 FiveElementsFbBaseConfig.fiveEleId = [149,150,151,152,153]，
// 所以玩家在游戏里没有任何入口能看到混沌之地。
// 这里把 205~211 追加到族切换链末尾：五行地狱面板从「庚金地狱」继续往右翻，
// 依次是 混沌之地★庚金境/青木境/癸水境/离火境/厚土境/太阴境/极阳境，
// 每境 5 层，层数与掉落读 CommonNpcFbConfig[205~211]，进入仍由服务端校验。
// 同时把打开面板时的默认落点限制回五族内（原逻辑取最后一个可进族，
// 追加混沌后会默认落到极阳境），并隐藏混沌页上没有对应文字图的“前往XX地狱”。
(function (global) {
    'use strict';
    var CHAOS_IDS = [205, 206, 207, 208, 209, 210, 211];
    var FIVE_COUNT = 5;

    function patchConf() {
        var conf = global.iConf && global.iConf.FiveElementsFbBaseConfig;
        if (!conf || !conf.fiveEleId || conf.fiveEleId.length < FIVE_COUNT) return false;
        if (conf.__localChaosFamilies) return true;
        var tailKey = conf.fiveEleId[FIVE_COUNT - 1];
        var bg = conf.fiveUIBg ? conf.fiveUIBg[tailKey] : null;
        for (var i = 0; i < CHAOS_IDS.length; i++) {
            var id = CHAOS_IDS[i];
            if (conf.fiveEleId.indexOf(id) >= 0) continue;
            conf.fiveEleId.push(id);
            if (bg && conf.fiveUIBg) conf.fiveUIBg[id] = bg;
        }
        var extend = function (arr) {
            if (!arr || !arr.length) return;
            var last = arr[arr.length - 1];
            while (arr.length < conf.fiveEleId.length) arr.push(last);
        };
        extend(conf.fiveEleEnter);
        extend(conf.fiveEleBack);
        conf.__localChaosFamilies = true;
        return true;
    }

    function patchPanel(cls) {
        var proto = cls && cls.prototype;
        if (!proto || proto.__localChaosPanelPatched) return;
        var originalSelect = proto.selectBest;
        if (typeof originalSelect === 'function') {
            proto.selectBest = function () {
                try {
                    var conf = global.iConf && global.iConf.FiveElementsFbBaseConfig;
                    var table = global.iConf && global.iConf.CommonNpcFbConfig;
                    var fnc = global.getSys ? global.getSys('FuncEnterCC') : null;
                    if (!conf || !table || !fnc || typeof fnc.getPassCondIndex !== 'function')
                        return originalSelect.apply(this, arguments);
                    var limit = Math.min(FIVE_COUNT, conf.fiveEleId.length);
                    var idx = 0;
                    for (var i = 0; i < limit; i++) {
                        var row = table[conf.fiveEleId[i]];
                        if (row && row[1] && fnc.getPassCondIndex(row[1].sceneId)) idx = i;
                    }
                    this.typeIndex = idx;
                    var group = table[conf.fiveEleId[idx]] || {};
                    var fb = 0;
                    for (var k = 1; group[k]; k++) {
                        if (fnc.getPassCondIndex(group[k].sceneId)) fb = k - 1;
                    }
                    this.fbIndex = fb;
                    return;
                } catch (error) {
                    return originalSelect.apply(this, arguments);
                }
            };
            if (originalSelect.funcallname) proto.selectBest.funcallname = originalSelect.funcallname;
        }
        var originalUpdate = proto.update;
        if (typeof originalUpdate === 'function') {
            proto.update = function () {
                try {
                    // 混沌之地每层只有 1 只 BOSS，从三头像的五行层切过来时 bossIndex 可能越界
                    var c = global.iConf && global.iConf.FiveElementsFbBaseConfig;
                    var t = global.iConf && global.iConf.CommonNpcFbConfig;
                    if (c && t) {
                        var group = t[c.fiveEleId[this.typeIndex]];
                        var row = group ? group[this.fbIndex + 1] : null;
                        var bosses = row && row.bossId ? row.bossId : [];
                        if (this.bossIndex >= bosses.length) this.bossIndex = 0;
                    }
                } catch (error) { }
                var result = originalUpdate.apply(this, arguments);
                try {
                    var right = this.typeIndex + 1;
                    var left = this.typeIndex - 1;
                    if (this.btnRight && this.btnRight.imgTips)
                        this.btnRight.imgTips.visible = right < FIVE_COUNT;
                    if (this.btnLeft && this.btnLeft.imgTips)
                        this.btnLeft.imgTips.visible = left >= 0 && left < FIVE_COUNT;
                } catch (error) { }
                return result;
            };
            if (originalUpdate.funcallname) proto.update.funcallname = originalUpdate.funcallname;
        }
        proto.__localChaosPanelPatched = true;
    }

    function patch() {
        var ok = patchConf();
        if (global.FiveElementFbSelectPanel) patchPanel(global.FiveElementFbSelectPanel);
        return !!(ok && global.FiveElementFbSelectPanel);
    }

    if (!patch()) {
        var tries = 0;
        var timer = global.setInterval(function () {
            if (patch() || ++tries > 480) { global.clearInterval(timer); }
        }, 250);
    }
})(window);

// ==== 混沌之地页签缺 FiveElementsFBConfig 行导致 dataChanged 崩溃（2026-12-19）=====
// FiveElementFbSelectItem.dataChanged 无条件读 FiveElementsFBConfig[data.id][data.btnId]
// 的 imgBg；混沌之地 205~211 在解码出的 FiveElementsFBConfig 里没有行，
// 一翻到混沌页签就抛 "Cannot read properties of undefined (reading '1')" 弹「异常」。
// 这里按庚金地狱(153)第 1~5 层的底图与 index 生成 205~211 的同构行，
// 并对 dataChanged 做兜底，任何缺失行都不再中断渲染。
(function (global) {
    'use strict';
    var CHAOS_IDS = [205, 206, 207, 208, 209, 210, 211];
    var TEMPLATE_ID = 153;

    function patchConf() {
        var table = global.iConf && global.iConf.FiveElementsFBConfig;
        if (!table || !table[TEMPLATE_ID]) return false;
        var current = global.iConf.FiveElementsFbBaseConfig;
        if (current && current.__localChaosConfRows) return true;
        var base = table[TEMPLATE_ID];
        for (var i = 0; i < CHAOS_IDS.length; i++) {
            var id = CHAOS_IDS[i];
            if (table[id]) continue;
            var rows = {};
            for (var layer = 1; layer <= 5; layer++) {
                var src = base[layer] || base[1];
                rows[layer] = {
                    id: id,
                    index: layer,
                    imgBg: src && src.imgBg ? src.imgBg : null,
                    itemId: src && src.itemId ? src.itemId : null
                };
            }
            table[id] = rows;
        }
        if (current) current.__localChaosConfRows = true;
        return true;
    }

    function patchItem(cls) {
        var proto = cls && cls.prototype;
        if (!proto || proto.__localChaosItemPatched) return;
        var original = proto.dataChanged;
        if (typeof original === 'function') {
            proto.dataChanged = function () {
                try {
                    patchConf();
                    var data = this.data;
                    var table = global.iConf && global.iConf.FiveElementsFBConfig;
                    if (data && table && !table[data.id]) {
                        var base = table[TEMPLATE_ID];
                        var src = base && (base[data.btnId] || base[1]);
                        if (src) {
                            table[data.id] = table[data.id] || {};
                            table[data.id][data.btnId] = src;
                        }
                    }
                } catch (error) { }
                return original.apply(this, arguments);
            };
            if (original.funcallname) proto.dataChanged.funcallname = original.funcallname;
        }
        proto.__localChaosItemPatched = true;
    }

    function patch() {
        var ok = patchConf();
        if (global.FiveElementFbSelectItem) patchItem(global.FiveElementFbSelectItem);
        return !!(ok && global.FiveElementFbSelectItem);
    }

    if (!patch()) {
        var tries = 0;
        var timer = global.setInterval(function () {
            if (patch() || ++tries > 480) { global.clearInterval(timer); }
        }, 250);
    }
})(window);

// ==== 混沌之地每层只有 1 只 BOSS，头像位有 3 个会越界（2026-12-19）===========
// FiveElementBossHead.dataChanged 直接取 MonstersConfig[data.bossId[index]] 的 head，
// 五行地狱每层 bossId 有 3 个，混沌之地每层只有 1 个，第 2、3 个头像位
// 会拿到 undefined 再读 .head，抛异常弹窗。这里缺怪就隐藏该头像位。
(function (global) {
    'use strict';
    function patchHead(cls) {
        var proto = cls && cls.prototype;
        if (!proto || proto.__localChaosHeadPatched) return;
        var original = proto.dataChanged;
        if (typeof original !== 'function') return;
        proto.dataChanged = function () {
            var data = this.data;
            var table = global.iConf && global.iConf.MonstersConfig;
            var id = data && data.bossId ? data.bossId[this.index] : 0;
            if (!id || !table || !table[id]) {
                if (this.imgHead) this.imgHead.visible = false;
                this.visible = false;
                return;
            }
            if (this.imgHead) this.imgHead.visible = true;
            this.visible = true;
            return original.apply(this, arguments);
        };
        if (original.funcallname) proto.dataChanged.funcallname = original.funcallname;
        proto.__localChaosHeadPatched = true;
    }
    if (global.FiveElementBossHead) patchHead(global.FiveElementBossHead);
    else {
        var tries = 0;
        var timer = global.setInterval(function () {
            if (global.FiveElementBossHead) { patchHead(global.FiveElementBossHead); global.clearInterval(timer); }
            else if (++tries > 480) { global.clearInterval(timer); }
        }, 250);
    }
})(window);

// ==== 混沌之地场景缺 condDesc，解锁条件栏空白（2026-12-19）================
// ScenesConfig[201101~201705] 都没有 condDesc 字段，五行地狱面板
// 在“无属性条件”时会把这个文本塞进 tipLab，混沌一层就是空栏。
(function (global) {
    'use strict';
    function patch() {
        var table = global.iConf && global.iConf.ScenesConfig;
        if (!table || !table[201101]) return false;
        if (table.__localChaosCondDesc) return true;
        for (var id = 201101; id <= 201705; id++) {
            var scene = table[id];
            if (scene && !scene.condDesc) scene.condDesc = "开服100天开启";
        }
        table.__localChaosCondDesc = true;
        return true;
    }
    if (!patch()) {
        var tries = 0;
        var timer = global.setInterval(function () {
            if (patch() || ++tries > 480) { global.clearInterval(timer); }
        }, 250);
    }
})(window);

// ==== 火龙一条链：达标172 / 任务81 / 宝库85 的本地排期（2026-12-19）==========
// 原表172是D0~D2、81是跨周周期、85是D4~D9，本地开服第2天起客户端会自己判成
// “未开始/已结束”而不显示页签。服务端已用角色个人开服1~6天窗口放行，
// 这里把三张配置的时间同步成本地长期口径，页签才会照服务端下发的数据渲染。
(function (global) {
    'use strict';
    var IDS = [172, 81, 82, 85, 572, 862, 1803, 1991, 2079, 2020, 2609, 2944];
    // 2020 时光甄选：原表 38 格每格都带 showC“开服 40/47/51/57/73/76 天”，
    // OSATarget43Panel.getCanShowGoods 会据此把格子全部过滤成空货架。
    // 按要求不等原服排期，直接清掉这几行的 showC（服务端 ExchangeBank 同步跳过该校验）。
    // 注意：showC 置成 [] 不等于“无条件”。OSATarget43Panel.getCanShowGoods 的判据是
    // (!a.showC || 0!==getPassCondIndex(a.showC))，而 getPassCondIndex 对空数组走完循环后
    // 返回 0（=不满足），所以空数组照样会把格子过滤掉；必须把 showC 字段整体摘掉。
    var FORCE_SHOW_IDS = [2020];
    function dropShowCond(row) {
        if (!row || !row.showC) return false;
        try { delete row.showC; } catch (e) { }
        if (row.showC) { try { row.showC = null; } catch (e2) { } }
        return true;
    }
    function clearShowCond() {
        var rowsTable = global.iConf && global.iConf.ActivityType43Config;
        if (!rowsTable) return false;
        var found = false;
        for (var k = 0; k < FORCE_SHOW_IDS.length; k++) {
            var rows = rowsTable[FORCE_SHOW_IDS[k]];
            if (!rows) continue;
            found = true;
            for (var key in rows) dropShowCond(rows[key]);
        }
        return found;
    }
    // ActivityType43Config 是懒加载表（首次打开面板才装载/可能整体替换），
    // 因此在渲染入口再兜一层：调用原函数期间临时摘掉 showC，返回后补回，
    // 不影响任何其它宝库与任何其它读取 showC 的逻辑。
    function hookPanel() {
        var Panel = global.OSATarget43Panel;
        if (!Panel || !Panel.prototype || typeof Panel.prototype.getCanShowGoods !== "function") return false;
        if (Panel.prototype.__localForceShow43) return true;
        var original = Panel.prototype.getCanShowGoods;
        Panel.prototype.getCanShowGoods = function (second) {
            if (FORCE_SHOW_IDS.indexOf(this.activityID) < 0) return original.call(this, second);
            var rowsTable = global.iConf && global.iConf.ActivityType43Config;
            var rows = rowsTable && rowsTable[this.activityID];
            var saved = [];
            if (rows) {
                for (var key in rows) {
                    var row = rows[key];
                    if (row && row.showC) { saved.push([row, row.showC]); dropShowCond(row); }
                }
            }
            try { return original.call(this, second); }
            finally { for (var i = 0; i < saved.length; i++) saved[i][0].showC = saved[i][1]; }
        };
        Panel.prototype.__localForceShow43 = true;
        return true;
    }
    var periodDone = false;
    function patchPeriod() {
        var table = global.iConf && global.iConf.ActivityConfig;
        if (!table || !table[85]) return false;
        if (periodDone) return true;
        for (var i = 0; i < IDS.length; i++) {
            var entry = table[IDS[i]];
            if (!entry) continue;
            entry.timeType = 0;
            entry.startTime = "0-0:0";
            entry.endTime = "30-0:0";
        }
        table.__localFireDragonPeriod = true;
        periodDone = true;
        return true;
    }
    function pass() {
        var period = patchPeriod();
        var cleared = clearShowCond();
        var hooked = hookPanel();
        return period && cleared && hooked;
    }
    if (!pass()) {
        var tries = 0;
        var fast = global.setInterval(function () {
            if (pass() || ++tries > 1200) { global.clearInterval(fast); }
        }, 500);
        // 懒加载表可能被整体替换，再慢速守 10 分钟
        var slow = global.setInterval(function () { clearShowCond(); hookPanel(); }, 5000);
        global.setTimeout(function () { global.clearInterval(slow); }, 600000);
    }
})(window);
/* 黄金十二宫 / 堕·黄金十二宫：挑战奖励面板(奖池)补圣衣箱(local:treasureBoxes)。
   面板 Golden12PalaceRewardPanel2 是 map2Array(iConf.ActTreasureConfig[actId]) 后按 index 排序，
   每行读 data.qualityImg + data.itemArr —— 即第一层必须直接是分档。而配置表 2016/2413 是
   { "1": { "1": 分档1, "2": 分档2 } } 的"轮次层"，直接 map2Array 只会拿到一个没有 itemArr 的轮次，
   实机就是整页空白。这里把轮次层上提成 1/2 两档，顺便注入圣衣箱。
   服务端 TwelvePalaceHelper 已在抽奖结果里产出同两只箱子，面板必须显示同一份数据。 */
(function (global) {
    'use strict';
    var BOXES = { 2016: [213220, 213200], 2413: [213244, 213234] };
    function isTier(v) { return v && typeof v === 'object' && v.itemArr; }
    function tiersOf(entry) {
        if (!entry || typeof entry !== 'object') return null;
        var keys = Object.keys(entry);
        if (keys.length === 0) return null;
        var flat = true;
        for (var i = 0; i < keys.length; i++) { if (!isTier(entry[keys[i]])) { flat = false; break; } }
        if (flat) return keys.map(function (k) { return entry[k]; });
        for (var r = 0; r < keys.length; r++) {
            var round = entry[keys[r]];
            if (!round || typeof round !== 'object') continue;
            var rk = Object.keys(round);
            if (rk.length === 0) continue;
            var ok = true;
            for (var j = 0; j < rk.length; j++) { if (!isTier(round[rk[j]])) { ok = false; break; } }
            if (ok) return rk.map(function (k) { return round[k]; });
        }
        return null;
    }
    function inject() {
        var table = global.iConf && global.iConf.ActTreasureConfig;
        if (!table) return false;
        for (var id in BOXES) {
            var tiers = tiersOf(table[id]);
            if (!tiers) return false;
            var flat = {};
            for (var t = 0; t < tiers.length; t++) {
                var tier = tiers[t];
                var boxes = BOXES[id];
                for (var b = 0; b < boxes.length; b++) {
                    var exists = false;
                    for (var k = 0; k < tier.itemArr.length; k++) {
                        if (tier.itemArr[k] && tier.itemArr[k].id === boxes[b]) { exists = true; break; }
                    }
                    if (!exists) tier.itemArr.push({ id: boxes[b], type: 1, count: 1 });
                }
                flat[String(tier.index || (t + 1))] = tier;
            }
            table[id] = flat;
        }
        return true;
    }
    if (!inject()) {
        var tries = 0;
        var fast = global.setInterval(function () {
            if (inject() || ++tries > 1200) { global.clearInterval(fast); }
        }, 500);
        var slow = global.setInterval(inject, 5000);
        global.setTimeout(function () { global.clearInterval(slow); }, 600000);
    }
})(window);

/* 黄金十二宫 / 堕·黄金十二宫：12 宫挑战奖励补圣衣箱预览(local:palaceBonusBoxes)。
   服务端 TwelvePalaceHelper.PalaceBonus 在 ActivityHelper.ClaimTarget 领取时，
   对 2017(黄金)/2414(堕) 的天蝎宫(8)、摩羯宫(10)、双鱼宫(12) 追加圣衣箱，
   客户端 ActivityType7Config 是打包旧表，不注入则面板预览里看不到那件箱子。 */
(function (global) {
    'use strict';
    var BONUS = {
        2017: [{ index: 8, id: 213220 }, { index: 10, id: 213220 }, { index: 12, id: 213200 }],
        2414: [{ index: 8, id: 213244 }, { index: 10, id: 213244 }, { index: 12, id: 213234 }]
    };
    function inject() {
        var table = global.iConf && global.iConf.ActivityType7Config;
        if (!table) return false;
        for (var id in BONUS) {
            var rows = table[id];
            if (!rows) return false;
            var list = BONUS[id];
            for (var i = 0; i < list.length; i++) {
                var row = rows[list[i].index];
                if (!row || !row.reward) continue;
                var exists = false;
                for (var j = 0; j < row.reward.length; j++) {
                    if (row.reward[j] && row.reward[j].id === list[i].id) { exists = true; break; }
                }
                if (!exists) row.reward.push({ id: list[i].id, type: 1, count: 1 });
            }
        }
        return true;
    }
    if (!inject()) {
        var tries = 0;
        var fast = global.setInterval(function () {
            if (inject() || ++tries > 1200) { global.clearInterval(fast); }
        }, 500);
        var slow = global.setInterval(inject, 5000);
        global.setTimeout(function () { global.clearInterval(slow); }, 600000);
    }
})(window);

// local:activityHub
(function () {
  function log(m) { try { console.log('[act-hub] ' + m); } catch (e) { } }
  function apply() {
    try {
      var ic = (typeof iConf !== 'undefined') ? iConf : null;
      if (!ic || !ic.MainIconConf || !ic.CustomWinConf) return false;
      var mics = ic.MainIconConf, cws = ic.CustomWinConf;
      if (mics['49'] && mics['49'].pos !== 99) mics['49'].pos = 99;
      if (mics['9001']) return true;
      // 只对特定渠道客户端成立的系统（OpenSystemConfig.pf 平台白名单）不生成页签：
      // 这些页签就是「鲁大师福利/Flash福利/顺网平台福利/爱奇艺平台福利/易乐玩福利…」，
      // 本地服没有平台身份，点进去没有数据。与 GameplaySystemHelper.IsPlatformOnlySystem 同口径。
      var pfOnly = {};
      try {
        var osc = ic.OpenSystemConfig || {};
        for (var sid in osc) {
          var se = osc[sid];
          if (!se || !se.pf || !se.pf.length) continue;
          if (sid === '1090' || sid === '848') continue;
          var allPlatform = false;
          for (var pi = 0; pi < se.pf.length; pi++) if (se.pf[pi] === -1) { allPlatform = true; break; }
          if (!allPlatform) pfOnly[String(sid)] = 1;
        }
      } catch (e) { }
      var clsList = [], seen = {};
      for (var k in mics) {
        var v = mics[k];
        if (!v || v.pos !== 5) continue;
        if (!/^Act/.test(String(v.iconRuleCls || ''))) continue;
        if (!v.windowType || !v.windowType.length) continue;
        if (v.sysId != null && pfOnly[String(v.sysId)]) { v.pos = 99; continue; }
        var c = v.param;
        v.pos = 99;
        if (typeof c === 'number' && !seen[c]) { seen[c] = 1; clsList.push([c, v.sort || 0]); }
      }
      clsList.sort(function (a, b) { return a[1] - b[1]; });
      var host = cws['41'];
      if (host) {
        var nextId = 900, base = 0;
        for (var hk in host) { if ((host[hk].sort || 0) > base) base = host[hk].sort || 0; }
        for (var t = 0; t < clsList.length; t++) {
          var cl = clsList[t][0];
          if (cl === 9) continue;
          nextId++;
          host[String(nextId)] = { type: 41, id: nextId, arg: cl, cls: 'ActPanel', sort: base + t + 1, showMarker: 1, redParams: [[cl]] };
        }
        base += clsList.length;
        if (ic.ActivityBtnClassConfig && ic.ActivityBtnClassConfig['9']) {
          try { ic.ActivityBtnClassConfig['9'].name = '活动'; } catch (e) { }
        }
      }
      mics['9001'] = { id: 9001, pos: 5, sort: 0, icon: 'main_btn_kaifuhuodong', iconRuleCls: 'CustomEnterRule', windowType: [41], sysId: 2, isPure: 1, showMarker: 1 };
      log('tabs=' + clsList.length);
      return true;
    } catch (e) { log('ERR ' + e.message); return true; }
  }
  if (apply()) return;
  var timer = setInterval(function () { if (apply()) clearInterval(timer); }, 500);
  setTimeout(function () { clearInterval(timer); }, 20000);
})();


// local:palace100
(function () {
  var IDS = [2016, 2413];
  function log(m) { try { console.log('[palace100] ' + m); } catch (e) { } }
  function apply() {
    var touched = 0;
    try {
      var ic = (typeof iConf !== 'undefined') ? iConf : null;
      if (!ic || !ic.ActivityType13Config) return false;
      for (var i = 0; i < IDS.length; i++) {
        var rows = ic.ActivityType13Config[IDS[i]];
        if (!rows) continue;
        var row = rows['100'];
        if (!row) {
          var ten = rows['10'];
          if (!ten || !ten.cost || !ten.cost[0]) continue;
          row = rows['100'] = {
            count: 100, id: IDS[i], btnLabel: '挑战100次', lotteryEff: ten.lotteryEff,
            cost: [{ id: ten.cost[0].id, type: ten.cost[0].type, count: ten.cost[0].count * 10 }]
          };
        }
        if (row.isBtnShow !== 1) { row.isBtnShow = 1; touched++; }
        if (row.count !== 100) { row.count = 100; touched++; }
        if (!row.btnLabel) { row.btnLabel = '挑战100次'; touched++; }
      }
      if (touched > 0) log('enabled 100-draw on ' + touched + ' field(s)');
      return true;
    } catch (e) { log('ERR ' + e.message); return true; }
  }
  apply();
  var timer = setInterval(apply, 1000);
  setTimeout(function () { clearInterval(timer); }, 300000);
})();

// local:activityIcon
(function () {
  var DATA = 'data:image/png;base64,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';
  var ID = 9001;
  function log(m) { try { console.log('[act-icon] ' + m); } catch (e) { } }
  var tex = null, loading = false;
  function load(cb) {
    var eg = window.egret;
    if (!eg || !eg.Texture || !eg.BitmapData) return;
    if (tex) { cb(tex); return; }
    if (loading) return;
    loading = true;
    var img = new window.Image();
    img.onload = function () {
      loading = false;
      try { var t = new eg.Texture(); t.bitmapData = new eg.BitmapData(img); tex = t; cb(t); }
      catch (e) { log('texture error ' + e); }
    };
    img.onerror = function () { loading = false; log('image load error'); };
    img.src = DATA;
  }
  function findIcon() {
    try {
      var r = window.iMainUI && iMainUI.ruleMap && iMainUI.ruleMap[ID];
      if (r && r.icon) return r.icon;
    } catch (e) { }
    var eg = window.egret;
    var stage = eg && eg.MainContext && eg.MainContext.instance && eg.MainContext.instance.stage;
    if (!stage) return null;
    var hit = null;
    (function walk(n, d) {
      if (!n || d > 16 || hit) return;
      if (n.id === ID && n.$children) { hit = n; return; }
      var kids = n.$children || [];
      for (var i = 0; i < kids.length; i++) walk(kids[i], d + 1);
    })(stage, 0);
    return hit;
  }
  // 入口图标原本是「开服活动」烘焙贴图，找到承载它的那个位图直接换纹理，
  // 红色角标、入口底板等兄弟节点保持原样。
  function findArt(root) {
    var hit = null;
    (function walk(n, d) {
      if (!n || d > 6 || hit) return;
      try {
        if (n.texture && String(n.source || '').indexOf('kaifuhuodong') >= 0) { hit = n; return; }
      } catch (e) { }
      var kids = n.$children || [];
      for (var i = 0; i < kids.length; i++) walk(kids[i], d + 1);
    })(root, 0);
    return hit;
  }
  function apply() {
    var icon = findIcon();
    if (!icon) return false;
    if (icon.__actBadgeDone) return true;
    var art = findArt(icon);
    if (!art) return false;
    var ow = art.width || 72, oh = art.height || 72;
    load(function (t) {
      if (icon.__actBadgeDone) return;
      try {
        art.texture = t;
        art.scale9Grid = null;
        // 纹理自带 144x144 像素，位图会跟着放大，这里压回图标原始尺寸
        art.width = ow > 0 && ow < 120 ? ow : 72;
        art.height = oh > 0 && oh < 120 ? oh : 72;
        icon.__actBadgeDone = true;
        log('badge swapped ' + art.width + 'x' + art.height);
      } catch (e) { log('swap error ' + e); }
    });
    return true;
  }
  apply();
  var timer = setInterval(apply, 800);
  setTimeout(function () { clearInterval(timer); }, 600000);
})();

/* ===== 本地补丁 v12：神剑塔「前往下层」改直连下一层 + 转生/金身崩溃兜底 ===== */
(function (g) {
    'use strict';
    var sent = 0;
    function post(t) {
        if (sent >= 300) { return; }
        sent++;
        try {
            g.fetch('/api/client-diag', {
                method: 'POST',
                headers: { 'Content-Type': 'text/plain;charset=UTF-8' },
                body: ('[v12] ' + String(t)).replace(/[\r\n]+/g, ' ').slice(0, 390),
                keepalive: true
            }).catch(function () { });
        } catch (e) { }
    }
    post('脚本已加载 v12');

    if (!g.__errHooked) {
        g.__errHooked = 1;
        g.addEventListener('error', function (e) {
            var err = e && e.error;
            post('ERROR ' + (e && e.message) + ' | 栈=' + String((err && err.stack) || '').slice(0, 240));
        }, true);
    }

    /* --- 空入口 213 隐藏 --- */
    function patch213() {
        var M = g.MainEnterIcon;
        if (M && M.prototype && !M.prototype.__f213) {
            M.prototype.__f213 = 1;
            var o = M.prototype.updateIcon;
            M.prototype.updateIcon = function () {
                var r = o.apply(this, arguments);
                try { if (this.id === 213) { this.visible = false; } } catch (e) { }
                return r;
            };
        }
    }

    /* --- lvName 空配置守卫（金身面板 411 未开放、等级 0 时必崩） --- */
    function guard(name, methods, tag) {
        var C = g[name];
        if (!C || !C.prototype || C.prototype.__g12) { return; }
        C.prototype.__g12 = 1;
        methods.forEach(function (m) {
            var o = C.prototype[m];
            if (typeof o !== 'function') { return; }
            C.prototype[m] = function () {
                var d = this.data || {};
                try {
                    return o.apply(this, arguments);
                } catch (err) {
                    post('守卫 ' + tag + '.' + m + ' 已拦截 type=' + d.type + ' id=' + d.id + ' level=' + d.level +
                        ' curr=' + (d.currConfig ? 'lv' + d.currConfig.level : 'null') + ' | ' + err.message);
                    return undefined;
                }
            };
        });
    }

    /* --- 神剑塔：前往下层 = 直接请求进入下一层 --- */
    function installTowerNext() {
        var V = g.NavSwordTowerView;
        if (!V || !V.prototype || V.prototype.__n12) { return !!V; }
        V.prototype.__n12 = 1;
        V.prototype.gotoNext = function () {
            var layer = 0, nextFb = 0, npcId = 0;
            try {
                var cc = this.cc || (g.getSys ? g.getSys('SwordTowerCC') : null);
                layer = cc ? (cc.layer | 0) : 0;
                var base = g.iConf && g.iConf.SwordTowerBaseConfig;
                var list = (base && base.fbList) || [];
                nextFb = list[layer] || 0;
                npcId = (base && base.nextNpc && base.nextNpc[layer]) || 0;
                if (!nextFb) {
                    post('塔:gotoNext layer=' + layer + ' 已是最末层，改走拔剑');
                    if (this.gotoCollect) { return this.gotoCollect(); }
                    return undefined;
                }
                var score = cc ? cc.score : '?';
                g.UserFb.ins().sendEnterFb(nextFb, nextFb, 1, npcId);
                post('塔:gotoNext layer=' + layer + ' 积分=' + score + ' → 直接进入下一层 ' + nextFb + '（NPC ' + npcId + '）');
                return undefined;
            } catch (e) {
                post('塔:gotoNext 异常 layer=' + layer + ' nextFb=' + nextFb + ' | ' + (e && (e.message || e)));
                return undefined;
            }
        };
        return true;
    }

    var ticks = 0, ready = false;
    var t = g.setInterval(function () {
        ticks++;
        patch213();
        guard('JinShenPanel', ['updateView', 'open'], '金身面板');
        guard('BodyAscensionItem', ['setData'], '不灭体部件');
        guard('BodyAscensionPosLvUpWin', ['updateView'], '不灭体升级窗');
        guard('ZhuanShengPanel', ['onUpdateView', 'updateView'], '转生面板');
        var ok = installTowerNext();
        if (!ready && ok) {
            ready = true;
            post('v12 挂钩完成：NavSwordTowerView=' + (!!g.NavSwordTowerView) + ' iConf=' + (!!g.iConf) + ' UserFb=' + (!!g.UserFb));
        }
        if (ticks > 1600) { g.clearInterval(t); }
    }, 250);
})(window);

(function (g) {
    'use strict';
    var sent = 0;
    function post(t) {
        if (sent >= 120) { return; }
        sent++;
        try {
            g.fetch('/api/client-diag', {
                method: 'POST',
                headers: { 'Content-Type': 'text/plain;charset=UTF-8' },
                body: ('[v13] ' + String(t)).replace(/[\r\n]+/g, ' ').slice(0, 390),
                keepalive: true
            }).catch(function () { });
        } catch (e) { }
    }
    post('脚本已加载 v13');

    /* --- 周天星盘合成列表补全 ---
       星盘合成的产物是「星纹」这类可穿戴件，原客户端在 getGoodListDataArr 里会按
       isBetterWearOrBagEquip / levelLimit 做“只留更好的一件”去重：身上已经穿着更高阶
       星纹时，低阶那条配方会被整条隐藏，玩家就看不到“其实材料够了、也还能合”的星纹，
       表现成“点合成有时候看不到可以合成的星纹”。
       这里只对 comType=102（周天星盘）补回本页缺失的配方，其它合成族一律不动：
       仍然尊重职业(isMeetGoodJob)与开放条件(isMeetGoodShow)，材料不足只置灰不隐藏。 */
    function patchAstrolabeCompound() {
        var C = g.CompoundCC;
        if (!C || !C.prototype || C.prototype.__f13) { return !!C; }
        var orig = C.prototype.getGoodListDataArr;
        if (typeof orig !== 'function') { return false; }
        C.prototype.__f13 = 1;
        C.prototype.getGoodListDataArr = function (recipes, roleId, tabId) {
            var list = orig.apply(this, arguments);
            try {
                if (!recipes || typeof recipes !== 'object') { return list; }
                var keys = Object.keys(recipes), total = 0, star = 0;
                for (var i = 0; i < keys.length; i++) {
                    var s0 = recipes[keys[i]];
                    if (!s0) { continue; }
                    total++;
                    if (s0.comType === 102) { star++; }
                }
                if (!star) { return list; }
                list = list || [];
                var have = {};
                for (var j = 0; j < list.length; j++) {
                    var c0 = list[j] && list[j].cfg;
                    if (c0) { have[c0.tab + '-' + c0.index] = 1; }
                }
                var added = 0, reason = '';
                for (var k = 0; k < keys.length; k++) {
                    var S = recipes[keys[k]];
                    if (!S || S.comType !== 102) { continue; }
                    if (have[S.tab + '-' + S.index]) { continue; }
                    if (this.isMeetGoodJob && this.isMeetGoodJob(S, roleId) === false) { reason += ' 职业拦' + S.tab + '-' + S.index; continue; }
                    if (this.isMeetGoodShow && this.isMeetGoodShow(S) === false) { reason += ' 条件拦' + S.tab + '-' + S.index; continue; }
                    list.push({ roleId: roleId, cfg: S, tabId: tabId });
                    added++;
                }
                if (added || star !== total) {
                    post('星盘合成列表 tab=' + tabId + ' 配置' + total + ' 星盘' + star +
                        ' 原显示' + (list.length - added) + ' 补全' + added + reason);
                }
                return list;
            } catch (e) {
                post('星盘合成列表补全异常 tab=' + tabId + ' | ' + (e && (e.message || e)));
                return list;
            }
        };
        post('星盘合成列表补全已挂钩');
        return true;
    }

    var ticks = 0;
    var t = g.setInterval(function () {
        ticks++;
        if (patchAstrolabeCompound()) { g.clearInterval(t); }
        if (ticks > 1200) { g.clearInterval(t); }
    }, 250);
})(window);


