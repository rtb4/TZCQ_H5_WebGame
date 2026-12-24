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
    /// <summary>本地飞剑及降临、十倍充值入口使用个人首日，不沿用原服分服及9666哨兵。</summary>
    /// <param name="id">客户端系统编号。</param><returns>当前本地资格或原系统判定。</returns>
    global.OpenSystem.checkSysOpen = function (id) {
        if ([878, 955, 601, 2, 18, 602, 630, 731, 900, 905, 906, 946, 1039, 951, 557, 769, 571, 588, 662, 737].indexOf(Number(id)) >= 0) {
            return true;
        }
        return checkOpenSystem.apply(this, arguments);
    };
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
    const dress = global.Dress && global.Dress.prototype;
    const postDressInfo = requireMethod(dress, "postInfo", "Dress");
    requireMethod(dress, "postChangeWing", "Dress");
    requireMethod(dress, "postHiddenFlySkinWearChange", "Dress");
    requireMethod(global.SubRoles, "ins", "SubRoles");
    requireMethod(global.SubRoles && global.SubRoles.prototype, "getRole", "SubRoles");
    requireMethod(global.EquipTypeAttrSystem, "ins", "EquipTypeAttrSystem");
    requireMethod(global.EquipTypeAttrSystem && global.EquipTypeAttrSystem.prototype,
        "postEquipChange", "EquipTypeAttrSystem");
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
    requireMethod(global.UserBag && global.UserBag.prototype, "isConsumeEnough", "UserBag");
    requireMethod(userFb, "sendEnterSingleFb", "UserFb");
    const dragonSoulResult = global.DragonSoulFbResultWin && global.DragonSoulFbResultWin.prototype;
    const openDragonSoulResult = requireMethod(dragonSoulResult, "open", "DragonSoulFbResultWin");
    requireMethod(global.EuiUtils, "setList", "EuiUtils");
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
        // 模块928875 godNewTask=27；目标从任务JSON读取，避免按任务ID写分支。
        const definition = global.GlobalConfig.GodsTransformTaskConfig[taskId];
        if (Number(taskType) === 27 && definition && Number(definition.control) === 8
            && (Number(definition.chapter) === 2 && Number(definition.support) === 2
                || Number(definition.support) === 4)
            && Array.isArray(definition.controlTarget)) {
            // support4包含任务46觉醒引导；仍按目录复验NPC位置，保留原职业分流和服务端完成核验。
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
        if (Number(taskType) === 1 && achievement && Array.isArray(achievement.control)
            && achievement.control.length > 0) {
            const control = Number(achievement.control[0]);
            const target = Array.isArray(achievement.controlTarget) ? achievement.controlTarget[0] : null;
            if (control === 1 && Array.isArray(target) && typeof target[0] === "string") {
                // 支线/引导：control=1(OpenWin)按controlTarget直接打开原生界面（如["GuildApplyWin",1]）。
                if (typeof global.openWin === "function") {
                    try {
                        global.openWin.apply(global, target);
                        return true;
                    } catch (error) { /* 回退原引导函数 */ }
                }
                return taskGuidance.apply(this, arguments);
            }
            if (control === 19) {
                // 日常发言：control=19(ItemGain)由原逻辑按GainItemConfig[1530]打开ChatsWin跨服(4)频道。
                return taskGuidance.apply(this, arguments);
            }
            if (control === 13) {
                // 平台盒子等自定义窗口引导（control=13 OpenCustomWin）：交给原逻辑，失败时提示直接领取。
                try {
                    return taskGuidance.apply(this, arguments);
                } catch (error) {
                    global.showLocalMessage("该平台任务已在本地完成，请点击领取奖励");
                    return false;
                }
            }
        }
        global.showLocalMessage("该任务依赖的玩法尚未开放");
        return false;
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

    // 模块 376196 的 sendEnterFb 发 1/68；模块 994795 的 sendTrans 发 1/67，
    // 后者由主角色走进地图传送格触发，不能仅拦截 NPC 按钮。
    /// <summary>开放恢复后的1/68路径，保留原客户端条件提示和协议字段。</summary>
    /// <param name="instance">副本号。</param><param name="scene">场景号。</param><returns>发送结果。</returns>
    userFb.sendEnterFb = function (instance, scene) {
        return isOpenMap(instance, scene) ? enterFb.apply(this, arguments) : unavailableTransfer();
    };
    /// <summary>传送格1/67尚缺少目标选择实录，保留单独提示而不猜测多目标分支。</summary>
    /// <param name="doorId">原始区域传送格编号。</param><returns>未发送请求。</returns>
    userFb2.sendTrans = function (doorId) {
        global.showLocalMessage("地图传送格协议尚未接入，请使用地图或 NPC 传送入口");
        return false;
    };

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

    // 外部脚本的运行异常不会使 script.onload 失败，boot 应检查此完成标记。
    global.localClientAdapterReady = true;
})(window);
