(function (global) {
    "use strict";
    if (global.localServerStage !== 2 || global.location.pathname !== "/game") return;

    // 固定9589...主包：854537的0/23保留原布局，默认表示角色创建日。
    const server = global.GameServer;
    const rules = global.localServerCalendarRules;
    if (!server || !rules) {
        throw new Error("本地客户端缺少全服日历配置");
    }
    const systemIds = new Set(rules.systemIds);
    const activityIds = new Set(rules.activityIds);
    const calendarIds = new Set(rules.calendarActIds);
    const cycleOverviewIds = new Set(rules.calendarShowCycleIds);
    const openOverviewIds = new Set(rules.calendarShowOpenDayIds);
    const sceneIds = new Set(rules.sceneIds);
    let useServerCalendar = false;
    let rewardCalendarDay = null;
    let openedAt = null;
    let calendarRegistered = false;

    /// <summary>读取服务端同步的真实UTC毫秒；首次时间包前只用于初始化，沿用系统时间。</summary>
    /// <returns>不受浏览器时区偏移影响的Unix毫秒。</returns>
    function nowUtc() {
        return Number.isFinite(server.serverTime)
            ? server.serverTime + server.utc8ZoneOffsetMs : Date.now();
    }

    /// <summary>按UTC+8零点计算公共开服日，开服前为零，首日为一。</summary>
    /// <returns>从配置开服日期计算的天数。</returns>
    function serverDay() {
        // 独立公共协议尚未同步时不借用角色日，公共入口保持未开放。
        if (openedAt === null) return 0;
        const now = nowUtc();
        return now < openedAt * 1000 ? 0
            : Math.floor((now + 28800000) / 86400000)
                - Math.floor((openedAt * 1000 + 28800000) / 86400000) + 1;
    }

    /// <summary>读取本地扩展S254/1的配置开服UTC秒，原0/23继续只保存个人日期。</summary>
    /// <param name="bytes">GameByteArray剩余正文，严格为一个小端double。</param>
    function readWorldCalendar(bytes) {
        // Egret ByteArray.bytesAvailable 实测为底层缓冲容量（8字节正文时可达59），正文剩余长度取 length - position。
        if (bytes.length - bytes.position !== 8) throw new Error("本地公共日历正文长度错误");
        const value = bytes.readDouble();
        if (!Number.isSafeInteger(value) || value < 0) throw new Error("本地公共日历开服时间无效");
        openedAt = value;
    }

    const initLogin = server.prototype.initLogin;
    if (typeof initLogin !== "function") throw new Error("本地公共日历缺少登录入口");
    /// <summary>每次登录清除旧公共日期，进入游戏前一次注册独立本地消息；不提前创建Socket。</summary>
    /// <returns>原客户端登录初始化结果。</returns>
    server.prototype.initLogin = function () {
        openedAt = null;
        if (!calendarRegistered) {
            global.GameSocket.ins().registerSTCFunc(254, 1, readWorldCalendar, this);
            calendarRegistered = true;
        }
        return initLogin.apply(this, arguments);
    };
    server.prototype.initLogin.funcallname = initLogin.funcallname;
    // 明确公开两个只读公共字段；个人原字段仍由0/23持续更新。
    Object.defineProperty(server, "worldOpenTime", {
        configurable: true,
        get: function () { return openedAt; }
    });
    Object.defineProperty(server, "worldOpenDay", {
        configurable: true,
        get: serverDay
    });

    /// <summary>只在已确认的同步客户端方法内选用公共日历，异常也立即恢复调用者上下文。</summary>
    /// <param name="enabled">当前业务是否属于公共例外。</param>
    /// <param name="method">固定客户端的同步方法。</param>
    /// <param name="receiver">原有this。</param><param name="args">原始参数。</param>
    /// <returns>原方法返回值；不持有异步回调或改变角色日字段。</returns>
    function callInCalendar(enabled, method, receiver, args) {
        const previous = useServerCalendar;
        useServerCalendar = enabled;
        try {
            return method.apply(receiver, args);
        } finally {
            useServerCalendar = previous;
        }
    }

    /// <summary>保存0/23真正写入的个人字段，公共业务读取时通过访问器选用配置日历。</summary>
    /// <param name="name">原有可写静态字段。</param>
    /// <param name="readServerValue">公共业务的只读计算。</param>
    function installCalendarField(name, readServerValue) {
        let personalValue = server[name];
        Object.defineProperty(server, name, {
            configurable: true,
            enumerable: true,
            get: function () {
                return useServerCalendar ? readServerValue() : personalValue;
            },
            set: function (value) {
                // S0/23始终存个人值，不把任何包装调用的公共值写回角色状态。
                personalValue = value;
            }
        });
    }

    /// <summary>安装一个已确认入口，保留原post装饰器用于消息订阅的观察键。</summary>
    /// <param name="owner">静态类或原型。</param><param name="name">固定快照方法名。</param>
    /// <param name="select">按业务事实选择日历，普通嵌套调用可回到个人日历。</param>
    function wrapMethod(owner, name, select) {
        const original = owner && owner[name];
        if (typeof original !== "function") {
            throw new Error("本地日历适配与固定客户端不匹配：" + name);
        }
        /// <summary>在当前方法的同步执行期间选择日历，不把上下文传给计时器。</summary>
        /// <returns>固定客户端原方法结果。</returns>
        const wrapped = function () {
            return callInCalendar(select.call(this, arguments), original, this, arguments);
        };
        wrapped.funcallname = original.funcallname;
        owner[name] = wrapped;
    }

    /// <summary>按共享规则识别公共系统；不按名称、职业或当前地图推测归属。</summary>
    /// <param name="config">带sysId的固定配置。</param><returns>是否使用配置开服日。</returns>
    function isServerSystem(config) {
        return !!config && systemIds.has(Number(config.sysId));
    }

    /// <summary>总览旧配置缺少系统编号，按所属表的明确行号识别公共日历项目。</summary>
    /// <param name="config">当前总览表的配置行。</param><param name="cycle">是否为周期表。</param>
    /// <returns>该行是否属于攻城、行会或赛季。</returns>
    function isServerOverview(config, cycle) {
        return !!config && ((cycle ? cycleOverviewIds : openOverviewIds).has(Number(config.index))
            || isServerSystem(config) || activityIds.has(Number(config.actId)));
    }

    /// <summary>已确认属于攻城、行会或赛季的独立方法固定选择公共日历。</summary>
    /// <returns>公共日历标记。</returns>
    function alwaysServer() { return true; }

    installCalendarField("serverOpenDay", function () { return serverDay() - 1; });
    installCalendarField("serverOpenTime", function () { return openedAt; });
    installCalendarField("_serverZeroTime", function () {
        if (openedAt === null) return 0;
        return Math.floor((openedAt + 28800) / 86400) * 86400 - 28800;
    });
    // 模块829151的filterAwardByDay缺省读取跨服日；只在下方三处本地日历奖励预览中替代。
    let crossServerDay = server.kfServerSmallTime;
    Object.defineProperty(server, "kfServerSmallTime", {
        configurable: true,
        enumerable: true,
        get: function () { return rewardCalendarDay === null ? crossServerDay : rewardCalendarDay; },
        set: function (value) { crossServerDay = value; }
    });

    /// <summary>本地不接跨服，混合日历的奖励预览按被展示玩法选择个人或公共阶段。</summary>
    /// <param name="owner">奖励UI原型。</param><param name="name">同步绘制方法。</param>
    /// <param name="selectConfig">取得该次展示的CalendarActConfig。</param>
    function wrapRewardPreview(owner, name, selectConfig) {
        const original = owner && owner[name];
        if (typeof original !== "function") throw new Error("本地日历缺少奖励预览：" + name);
        /// <summary>仅在同步筛选奖励期间提供开服日，不改变真实跨服字段或后续定时器。</summary>
        /// <returns>原UI方法的返回值。</returns>
        const wrapped = function () {
            const config = selectConfig.call(this, arguments);
            const common = !!config && calendarIds.has(Number(config.id));
            const previous = rewardCalendarDay;
            rewardCalendarDay = callInCalendar(common, function () { return server.openDayAddOne; }, null, []);
            try {
                return callInCalendar(common, original, this, arguments);
            } finally {
                rewardCalendarDay = previous;
            }
        };
        wrapped.funcallname = original.funcallname;
        owner[name] = wrapped;
    }
    wrapRewardPreview(global.CalendarNoticeWin.prototype, "open", function (args) { return args[0].cfg; });
    wrapRewardPreview(global.CalendarTipsPanel.prototype, "updateView", function () { return this.curCfg; });
    wrapRewardPreview(global.OnTimeActivityPanel.prototype, "updateView", function () { return this.cfg; });

    // 只包装原始主包中直接读取开服日的行会方法；既有计时、协议和奖励流程不变。
    [
        ["Guild", "getMinimumReward"],
        ["GuildFBModel", "hasbtn"],
        ["GuildInfoPanel", "onTap"],
        ["GuildActTaskItem", "dataChanged"],
        ["GuildRule", "tapExecute"],
        ["GuildPlayInterfaceRule", "tapExecute"],
        ["NavGuildWarItemView", "setOpenLab"],
        // 固定DailyLimitActivityConfig只有1号行会战带oneDayOpen；不改变其他活动状态。
        ["DailyLimitActivityCC", "checkOpenDayJump"]
    ].forEach(function (entry) {
        wrapMethod(global[entry[0]] && global[entry[0]].prototype, entry[1], alwaysServer);
    });

    // 模块248401是系统门槛与未开放提示的共同入口；嵌套检查按被检查系统重新选择。
    ["checkSysOpen", "getNoOpenTips"].forEach(function (name) {
        wrapMethod(global.OpenSystem, name, function (args) {
            return systemIds.has(Number(args[0]));
        });
    });
    wrapMethod(global.ActivityBaseData.prototype, "checkOpenCond", function () {
        return activityIds.has(Number(this.id));
    });
    ["checkRp", "getLeftTime", "getOpenDay", "getGiftIndex"].forEach(function (name) {
        wrapMethod(global.ActivityType2Data.prototype, name, function () {
            return activityIds.has(Number(this.id));
        });
    });
    wrapMethod(global.OSATarget2PanelBase.prototype, "getList2", function () {
        return activityIds.has(Number(this.activityID));
    });
    const enterConditions = global.FuncEnterCC.prototype.getEnterCondList;
    if (typeof enterConditions !== "function") throw new Error("本地日历适配缺少地图条件入口");
    /// <summary>入口条件对象保留所属场景时钟，UI稍后单独验证时也能读取相同开服日。</summary>
    /// <param name="source">原场景号或原配置条件数组。</param>
    /// <returns>原条件对象列表，不改写ScenesConfig。</returns>
    global.FuncEnterCC.prototype.getEnterCondList = function (source) {
        const common = typeof source === "number" ? sceneIds.has(source)
            : Array.from(sceneIds).some(function (id) {
                const scene = global.GlobalConfig.ScenesConfig[id];
                return scene && (scene.cond === source || scene.condServer === source);
            });
        const conditions = enterConditions.apply(this, arguments);
        for (const condition of conditions) condition.localServerCalendar = common;
        return conditions;
    };
    wrapMethod(global.MapEnterCondData.prototype, "checkCond", function () {
        return this.localServerCalendar === true;
    });
    wrapMethod(global.GameMap, "getFileName", function () {
        return sceneIds.has(Number(this.mapID));
    });
    wrapMethod(global.Recharge.prototype, "checkOpenByID", function (args) {
        // 模块DailyRaffleType：3=GuildBattlePre，其70日预告不能沿充值功能的个人日。
        return Number(args[0]) === 3;
    });
    ["isMeetShowCond", "isMeetClickCondition"].forEach(function (name) {
        wrapMethod(global.IconBaseRule.prototype, name, function () { return isServerSystem(this.conf); });
    });
    wrapMethod(global.MainBaseIcon.prototype, "checkAutoStorage", function () {
        return isServerSystem(this.iconCfg);
    });
    wrapMethod(global.MainUICC.prototype, "isChangeLocationActive", function (args) {
        return isServerSystem(args[0]);
    });
    ["PlayInterfaceItem", "NewPlayInterfaceItem"].forEach(function (name) {
        const prototype = global[name].prototype;
        ["getTitleImgName", "getAheadFuncShowDay"].forEach(function (method) {
            wrapMethod(prototype, method, function () { return isServerSystem(this.cfg); });
        });
    });
    ["updateView", "isAheadShow"].forEach(function (name) {
        wrapMethod(global.PlayInterfaceItem.prototype, name, function () {
            return isServerSystem(global.GlobalConfig.PlayInterfaceConfig[this.configId] || this.cfg);
        });
    });
    ["isHaveRedPoint", "isOpenDayShowByType"].forEach(function (name) {
        wrapMethod(global.PlayInterfaceCC.prototype, name, function (args) {
            return isServerSystem(global.GlobalConfig.PlayInterfaceConfig[args[0]]);
        });
    });

    /// <summary>按每项玩法自己的时钟选择同module入口，不让混合列表借用另一项的日历。</summary>
    /// <param name="moduleId">固定玩法模块编号。</param><returns>原配置玩法type或null。</returns>
    global.PlayInterfaceCC.prototype.getActivityType = function (moduleId) {
        const entries = global.GlobalConfig.PlayInterfaceConfig;
        for (const key of Object.keys(entries)) {
            const item = entries[key];
            if (item.moduleId == moduleId && callInCalendar(isServerSystem(item),
                server.checkOpenDayRange, server, [item.showDays])) return Number(key);
        }
        return null;
    };

    const calendar = global.CalendarCC.prototype;
    const dayList = calendar.getCalendarDayList;
    const visible = calendar.checkCalendarActVisible;
    if (typeof dayList !== "function" || typeof visible !== "function") {
        throw new Error("本地日历适配缺少CalendarCC入口");
    }

    /// <summary>保留普通活动的个人日程，仅将公共例外替换为同一实际日期的全服日程。</summary>
    /// <param name="weekDay">客户端原周一至周日编号。</param>
    /// <param name="personalDay">该日期对应的个人开服日。</param><returns>去重活动号列表。</returns>
    calendar.getCalendarDayList = function (weekDay, personalDay) {
        const offset = personalDay - callInCalendar(false, function () { return server.openDayAddOne; }, null, []);
        const personal = callInCalendar(false, dayList, this, [weekDay, personalDay]) || [];
        const common = callInCalendar(true, dayList, this, [weekDay, serverDay() + offset]) || [];
        // 线上 CalendarCC 直接以 openDayAddOne 读 CalendarOpenDayConfig[1..7] 给出开服第3/6天沙城争霸(2)与每日武神殿月度赛(35/36)；
        // 本地全服 OpenTime 已超过7天而角色个人开服日仍可能为1..7，故将被全服回退日历过滤掉的个人开服日公共条目并入。
        const openDay = global.GlobalConfig.CalendarOpenDayConfig[personalDay];
        const openDayIds = openDay && Array.isArray(openDay.dayList) ? openDay.dayList : [];
        const personalCommon = openDayIds.filter(function (id) { return calendarIds.has(Number(id)); });
        return Array.from(new Set(personal.filter(function (id) { return !calendarIds.has(Number(id)); })
            .concat(common.filter(function (id) { return calendarIds.has(Number(id)); }))
            .concat(personalCommon)));
    };

    /// <summary>本服只做日程展示：系统未开放不隐藏日历条目，其余显示条件仍按原配置。</summary>
    /// <param name="cc">CalendarCC实例，提供月度赛程判定。</param><param name="config">CalendarActConfig条目。</param>
    /// <param name="day">调用方个人投影日。</param><param name="weekDay">周序号。</param>
    /// <param name="setting">Setting系统，读取赛季最小开服日。</param><param name="serverDay">赛程比较日。</param>
    /// <returns>配置未明确隐藏且显示日/赛季条件通过。</returns>
    function previewVisible(cc, config, day, weekDay, setting, serverDay) {
        if (!config || config.isViewHide) return false;
        const week = weekDay === undefined ? (new Date(server.serverTime).getDay() || 7) : weekDay;
        const current = serverDay === undefined
            ? ((setting && setting.fightServerMinDay) || day) : serverDay;
        if (config.showDay !== undefined && day < config.showDay) return false;
        const range = config.connectShowRange;
        if (range && range.length >= 2 && (current < range[0] || current > range[1])) return false;
        if (config.minServerDay > 0) {
            if (!setting || typeof setting.getLfMinHdOpenDay !== "function") return false;
            if (setting.getLfMinHdOpenDay(config.showSysId) < config.minServerDay) return false;
        }
        if (config.monthActType > 0 &&
            (!cc.isMonthActOpen(config) || !cc.isMonthActWeekDay(config, week))) return false;
        return true;
    }

    /// <summary>活动条判定：保留原次数与周开关，只忽略服务端白名单未开放的系统。</summary>
    /// <param name="cc">CalendarCC实例。</param><param name="config">CalendarActConfig条目。</param>
    /// <returns>该条目在今日是否可以出现在右侧活动条。</returns>
    function stripVisible(cc, config) {
        if (!config || config.isViewHide) return false;
        if (!cc.checkTimes(config.id)) return false;
        if (!cc.dCC.checkWeekIsOpen(config.limitActId)) return false;
        return true;
    }

    /// <summary>混合日历逐条复验showDay，不把普通活动随公共日程提前开放。</summary>
    /// <param name="config">CalendarActConfig条目。</param><param name="day">调用方个人投影日。</param>
    /// <returns>原系统、显示和月度赛程校验结果。</returns>
    calendar.checkCalendarActVisible = function (config, day) {
        const common = !!config && calendarIds.has(Number(config.id));
        const args = Array.from(arguments);
        if (common) {
            const personal = callInCalendar(false, function () { return server.openDayAddOne; }, null, []);
            const shift = serverDay() - personal;
            args[1] = day + shift;
            if (args.length >= 5) args[4] += shift;
        }
        if (callInCalendar(common, visible, this, args)) return true;
        // 系统编号只控制主界面入口；本服未接通的活动仍按配置日程展示，便于查看开启时间。
        return previewVisible(this, config, day, args[2], args[3], args[4]);
    };

    const backInfo = calendar.checkBackInfo;
    /// <summary>右侧限时活动条取当前进行中的活动，系统未开放时仍按日程展示。</summary>
    /// <param name="honorOnly">是否只取带提前展示时间的活动。</param>
    /// <returns>当前时间窗内按开始时间排序的活动条目。</returns>
    calendar.getNowActInfoArr = function (honorOnly) {
        const now = new Date(server.serverTime).getTime();
        const week = new Date(server.serverTime).getDay() || 7;
        const list = this.dayD[week] || [];
        const result = [];
        for (const entry of list) {
            const config = entry.cfg;
            if (honorOnly && !config.showHonor) continue;
            if (!backInfo.call(this, config) && !stripVisible(this, config)) continue;
            const start = entry.startTime - 60 * (config.showHonor || 0) * 1000;
            if (now < start || now >= entry.endTime) continue;
            result.push(entry);
        }
        return result;
    };
    /// <summary>主界面单条提醒沿用同一判定，保留攻城区间互斥条件。</summary>
    /// <param name="honorOnly">是否只取带提前展示时间的活动。</param>
    /// <returns>当前进行中的第一条活动或null。</returns>
    calendar.getNowActInfo = function (honorOnly) {
        let capturing = false;
        try {
            // 与CalendarCC原实现一致：按攻城阶段决定武神殿/国战类活动是否占用这条提醒。
            capturing = !!(global.CountryWarSys && global.CountryWarSys.ins
                && global.CountryWarSys.ins().isCapturePhase());
        } catch (error) {
            capturing = false;
        }
        for (const entry of this.getNowActInfoArr(honorOnly)) {
            const config = entry.cfg;
            if (config.monthActType === 4 && capturing) continue;
            if (config.monthActType === 3 && !capturing) continue;
            return entry;
        }
        return null;
    };

    /// <summary>主界面活动预告使用已经合并的日程；保留原排序、屏蔽和checkRule条件。</summary>
    /// <param name="weekDay">周序号。</param><param name="offset">相对今天的日偏移。</param>
    /// <returns>最近符合原提醒规则的CalendarInfo。</returns>
    calendar.getRuleData = function (weekDay, offset) {
        const shift = offset || 0;
        const personal = callInCalendar(false, function () { return server.openDayAddOne; }, null, []);
        const ids = this.getCalendarDayList(weekDay, personal + shift);
        const entries = this.dayD[weekDay] || [];
        entries.sort(function (left, right) {
            return left.startTime - right.startTime || left.priority - right.priority;
        });
        return entries.find(function (entry) {
            return ids.indexOf(entry.cfg.id) >= 0 && !this.ruleMap[entry.cfg.id] && entry.checkRule(shift);
        }, this) || null;
    };
    wrapMethod(global.CalendarDayItem.prototype, "dataChanged", function () {
        return !!this.data && calendarIds.has(Number(this.data.id));
    });

    // 日历总览按个人表显示列标题；公共格子按相对今天的同一日期选表，避免整张日历改成全服。
    const overview = global.CalendarShowCC.prototype;
    const createOne = overview.createOne;
    const hourMinuteMap = overview.getHourMinuteMap;
    if (typeof createOne !== "function" || typeof hourMinuteMap !== "function"
        || typeof global.CalendarShowData !== "function") {
        throw new Error("本地日历适配缺少CalendarShowCC入口");
    }
    /// <summary>总览时间轴补上公共活动独有的时间行，不改个人开服阶段的列及原缓存。</summary>
    /// <returns>包含普通个人行及公共例外行的小时到分钟映射。</returns>
    overview.getHourMinuteMap = function () {
        const original = callInCalendar(false, hourMinuteMap, this, []);
        const result = {};
        for (const key of Object.keys(original)) result[key] = original[key].slice();
        const cycle = callInCalendar(true, this.isCycle, this, []);
        const table = cycle ? global.GlobalConfig.CalendarShowCycleConfig
            : global.GlobalConfig.CalendarShowOpenDayConfig;
        for (const entry of Object.values(table)) {
            if (!isServerOverview(entry, cycle)) continue;
            const minutes = result[entry.hour] || (result[entry.hour] = []);
            if (minutes.indexOf(entry.minute) < 0) minutes.push(entry.minute);
        }
        for (const minutes of Object.values(result)) minutes.sort(function (a, b) { return a - b; });
        return result;
    };
    /// <summary>总览每格独立合并两种日历，配置保持只读，普通格子沿用原始计算结果。</summary>
    /// <param name="days">当前总览列日号。</param><param name="hour">本行小时。</param>
    /// <param name="minute">本行分钟。</param><returns>使用原CalendarShowData的混合行。</returns>
    overview.createOne = function (days, hour, minute) {
        const rows = callInCalendar(false, createOne, this, arguments);
        const personalCycle = callInCalendar(false, this.isCycle, this, []);
        // 原结果可能来自不同周期开服表；仅移除公共项目，公共项目另按实际日期放回。
        const columns = days.map(function (_, index) {
            return rows.map(function (row) { return row.cfgArr[index]; }).filter(function (config) {
                return config && !isServerOverview(config, personalCycle);
            });
        });
        const publicCycle = callInCalendar(true, this.isCycle, this, []);
        const personalToday = callInCalendar(false, this.getCurrDay, this, []);
        const publicToday = callInCalendar(true, this.getCurrDay, this, []);
        const table = publicCycle ? global.GlobalConfig.CalendarShowCycleConfig
            : global.GlobalConfig.CalendarShowOpenDayConfig;
        for (let index = 0; index < days.length; index++) {
            // 周期表中已过去的星期列表示下一次该星期，与原isActDayShow的跨周规则一致。
            const difference = days[index] - personalToday;
            const offset = personalCycle ? (difference % 7 + 7) % 7 : difference;
            const publicColumn = publicCycle ? ((publicToday + offset - 1) % 7 + 7) % 7 + 1
                : publicToday + offset;
            const entries = Object.values(table).filter(function (config) {
                return config.day === publicColumn && config.hour === hour && config.minute === minute
                    && isServerOverview(config, publicCycle);
            });
            for (const config of entries) {
                // 使用原createOne复验完整UI条件，临时单格不写配置也不改变总览缓存。
                const view = Object.create(this);
                view.isCycle = function () { return publicCycle; };
                view.getCurrDay = function () { return publicToday; };
                const eligible = callInCalendar(true, createOne, view, [[publicColumn], hour, minute]);
                if (eligible.some(function (row) { return row.cfgArr[0] === config; })) columns[index].push(config);
            }
        }
        const height = Math.max(0, ...columns.map(function (column) { return column.length; }));
        const result = [];
        for (let row = 0; row < height; row++) {
            result.push(new global.CalendarShowData(hour, minute, columns.map(function (column) {
                return column[row] || null;
            })));
        }
        return result;
    };

    /// <summary>活动日历窗口404在本版配置里挂在跨服活动图标252上，sysId 694同时控制沙城争霸页签。</summary>
    /// <param name="configuration">已完成解码的GlobalConfig。</param>
    function installCalendarEntry(configuration) {
        const icons = configuration && configuration.MainIconConf;
        const icon = icons && icons[252];
        if (!icon || !Array.isArray(icon.windowType) || Number(icon.windowType[0]) !== 404) return;
        // 入口改读773(限时活动日历)：本地不开放694，沙城争霸两个页签按原limitSysId自动隐藏。
        icon.sysId = 773;
    }
    const configuration = global.GlobalConfig;
    if (!configuration || typeof configuration.init !== "function") {
        throw new Error("本地日历适配缺少全局配置入口");
    }
    ["init", "initJson"].forEach(function (name) {
        const original = configuration[name];
        if (typeof original !== "function") return;
        /// <summary>配置解码完成后修正活动日历入口，不改变其他图标与配置表。</summary>
        /// <returns>原初始化结果。</returns>
        configuration[name] = function () {
            const result = original.apply(this, arguments);
            try {
                installCalendarEntry(this);
            } catch (error) {
                console.error(error);
            }
            return result;
        };
    });

    // boot在runEgret前确认安装完成；不改固定主包、网络字段或公共BOSS实体/奖励。
    global.localCalendarAdapterReady = true;
})(window);
