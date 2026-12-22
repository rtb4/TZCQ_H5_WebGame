(function (global) {
    "use strict";
    if (global.localServerStage !== 2 || global.location.pathname !== "/game") return;

    const powerLandCache = new WeakMap();
    /// <summary>缓存不变配置的大陆编号，避免每次红点刷新都重新排序。</summary>
    /// <param name="config">战力页配置。</param><returns>升序大陆编号。</returns>
    function powerLands(config) {
        let lands = powerLandCache.get(config);
        if (!lands) {
            lands = Object.keys(config).map(Number).filter(Number.isFinite).sort((a, b) => a - b);
            powerLandCache.set(config, lands);
        }
        return lands;
    }

    /// <summary>按配置大陆编号稳定筛选战力列表，避免把稀疏大陆号当数组下标。</summary>
    /// <param name="panel">固定版本战力页实例。</param>
    function updatePowerList(panel) {
        const config = global.iConf && global.iConf.BecomeStrongerPowerConf &&
            global.iConf.BecomeStrongerPowerConf[1];
        const mainRole = global.EntityManager.ins().getMainRole();
        if (!config || !panel.tab || !panel.list || !mainRole) return;
        const land = Number(mainRole.getProp(165));
        const lands = powerLands(config);
        const available = lands.filter(value => value <= land);
        const selectedLand = available[Math.min(panel.tab.selectedIndex || 0, Math.max(available.length - 1, 0))]
            ?? lands[0];
        const rows = Object.values(config[String(selectedLand)] || {})
            .filter(row => !row.sysId || global.isSysOpen(row.sysId));
        global.EuiUtils.setList(panel.list, rows);
    }

    /// <summary>更新大陆页签时按角色实际大陆构建稀疏配置编号列表。</summary>
    /// <param name="panel">固定版本战力页实例。</param>
    function updatePowerTabs(panel) {
        const config = global.iConf && global.iConf.BecomeStrongerPowerConf &&
            global.iConf.BecomeStrongerPowerConf[1];
        const mainRole = global.EntityManager.ins().getMainRole();
        if (!config || !mainRole) return;
        const land = Number(mainRole.getProp(165));
        const lands = powerLands(config);
        const available = lands.filter(value => value <= land);
        const shown = available.length ? available : lands.slice(0, 1);
        global.EuiUtils.setList(panel.tab, shown.map(value => "第" + value + "大陆"));
    }

    const Power = global.BecomeStrongerPower && global.BecomeStrongerPower.prototype;
    const Row = global.BecomeStrongerItemPower && global.BecomeStrongerItemPower.prototype;
    if (!Power || !Row || !global.EuiUtils || !global.EntityManager) {
        throw new Error("本地变强攻略适配与固定客户端不匹配");
    }
    // 保留客户端原滚动与页签事件，仅替换由稀疏大陆编号导致的取组错误。
    Power.updateList = function () { updatePowerList(this); };
    Power.update = function () {
        updatePowerTabs(this);
        updatePowerList(this);
    };
    const powerOpen = Power.open;
    /// <summary>攻略保持打开时也响应成长差分，关闭时由原生观察者生命周期解除关联。</summary>
    /// <returns>原生打开流程结果。</returns>
    Power.open = function () {
        const result = powerOpen.apply(this, arguments);
        this.observe(global.BecomeStrongerRed.ins().postUpdatePK, this.updateList);
        return result;
    };
    const dataChanged = Row.dataChanged;
    /// <summary>清除复用条目的残留，再按推荐门槛计算成长进度；推荐达标不等于全局最高级。</summary>
    Row.dataChanged = function () {
        this.bar.maximum = 0;
        this.bar.value = 0;
        this.lbMax.visible = false;
        this.btn.visible = true;
        dataChanged.apply(this, arguments);
        const progress = levelProgress(this.data, new WeakMap());
        if (progress) {
            this.bar.maximum = progress.maximum;
            this.bar.value = progress.current;
            this.lbMax.visible = progress.finished;
            this.btn.visible = !progress.finished;
        }
    };

    const limitCache = new WeakMap();
    let progressSnapshot = new WeakMap();
    /// <summary>校验并缓存成长目标；异常配置只跳过该条，不能中断整个红点刷新。</summary>
    /// <param name="row">变强成长条目。</param><returns>合法目标数组或null。</returns>
    function cachedLimits(row) {
        if (limitCache.has(row)) return limitCache.get(row);
        let limits = null;
        if (Array.isArray(row.levelTypeLimit)) {
            const valid = row.levelTypeLimit.filter(limit => Array.isArray(limit) && limit.length >= 3 &&
                limit.every(value => typeof value === "number" && Number.isFinite(value)));
            if (valid.length) limits = valid;
        }
        limitCache.set(row, limits);
        return limits;
    }

    /// <summary>根据条目中的准确type/id/目标计算进度，各部位封顶后相加，不能用单部位超额补另一部位。</summary>
    /// <param name="row">变强成长条目。</param><returns>成长进度，非等级条目返回null。</returns>
    function levelProgress(row, snapshot) {
        if (!row || row.sysType !== undefined || row.levelTypeSuit !== undefined) return null;
        const limits = cachedLimits(row);
        if (!limits) return null;
        const cache = snapshot || progressSnapshot;
        if (cache.has(row)) return cache.get(row);
        let current = 0;
        let maximum = 0;
        for (const limit of limits) {
            const data = global.LevelTypeAttrSystem.ins().getData(0, limit[0], limit[1]);
            const goal = row.countActed === 1 ? 1 : limit[2];
            const value = data && row.countActed === 1 ? Number(data.level > 0) : Math.max(0, Number(data && data.level) || 0);
            maximum += goal;
            current += Math.min(goal, value);
        }
        const progress = { current, maximum, finished: maximum > 0 && current >= maximum };
        cache.set(row, progress);
        return progress;
    }

    /// <summary>每次成长事件只计算一次全部推荐目标，原生红点与黄色提示共享结果。</summary>
    function refreshProgressSnapshot() {
        progressSnapshot = new WeakMap();
        const tables = global.iConf && global.iConf.BecomeStrongerPKConf;
        if (!tables) return;
        for (const tab of Object.keys(tables)) {
            for (const row of Object.values(tables[tab] || {})) levelProgress(row, progressSnapshot);
        }
    }

    const Red = global.BecomeStrongerRed && global.BecomeStrongerRed.prototype;
    if (!Red) throw new Error("本地变强攻略缺少原生提示点模块");
    const getYellowPK = Red.getYellowPK;
    /// <summary>推荐目标达标后关闭黄色提示，保留原生每日已点击记录。</summary>
    Red.getYellowPK = function (tab, index) {
        const row = global.iConf.BecomeStrongerPKConf[tab]?.[index];
        const progress = levelProgress(row);
        return !(progress && progress.finished) && getYellowPK.apply(this, arguments);
    };
    const postUpdatePK = Red.postUpdatePK;
    /// <summary>在原生红点数据上清除推荐目标已达标条目，保留原有事件声明。</summary>
    Red.postUpdatePK = function () {
        refreshProgressSnapshot();
        const result = postUpdatePK.apply(this, arguments);
        // 原生 postUpdatePK 在部分登录时机返回 undefined，直接读 result[tab] 会抛
        // Cannot read properties of undefined，导致整个变强界面刷新中断。
        if (result && typeof result === "object") {
            for (const tab of Object.keys(global.iConf.BecomeStrongerPKConf)) {
                const rows = result[tab];
                if (!rows || typeof rows !== "object") continue;
                for (const row of Object.values(global.iConf.BecomeStrongerPKConf[tab] || {})) {
                    const progress = levelProgress(row);
                    if (progress && progress.finished) rows[row.index] = false;
                }
            }
        }
        return result;
    };
    Red.postUpdatePK.funcallname = postUpdatePK.funcallname;
    const initLogin = Red.initLogin;
    /// <summary>将成长、装备、衣柜和飞升的原生变更接到攻略提示刷新，每个系统实例只关联一次。</summary>
    Red.initLogin = function () {
        const result = typeof initLogin === "function" ? initLogin.apply(this, arguments) : undefined;
        if (!this.localStrongerObservers) {
            this.localStrongerObservers = true;
            const sources = [
                ["LevelTypeAttrSystem", "postInit"], ["LevelTypeAttrSystem", "postLevelUpResult"],
                ["LevelTypeAttrSystem", "postLevelUpResult2"], ["LevelTypeAttrSystem", "postLevelUpDown"],
                ["LevelTypeAttrSystem", "postUpdateSingle"], ["LevelTypeAttrSystem", "postUpStage"],
                ["EquipUpLvCC", "postEquipUpInfo"], ["EquipUpLvCC", "postUpEquip"],
                ["EquipUpLvCC", "postUpSuit"],
                ["EquipTypeAttrSystem", "postEquipChange"], ["EquipTypeAttrSystem", "postUpdateSingle"],
                ["Dress", "postInfo"], ["Dress", "postJiHuo"], ["Dress", "postLevelUp"],
                ["Dress", "postTimeEnd"], ["AscensionLevelCC", "postLevelInfo"],
                ["HuanMoAtlasCC", "postInit"], ["HuanMoAtlasCC", "postUpLevelType"],
                ["HuanMoAtlasCC", "postActLevelType"],
                ["GreatTitleCC", "postUpdateInfo"],
                ["OriginPowerCC", "postOriginPowerInfo"], ["OriginPowerCC", "postOriginPowerUpgrade"],
                ["OriginPowerCC", "postOriginPowerLvUp"], ["OriginPowerCC", "postOriginPowerSuit"],
                ["EquipSpiritCC", "postInit"], ["EquipSpiritCC", "postRrobability"],
                ["DoomSphereSys", "postInfo"], ["DoomSphereSys", "postLevelUp"],
                ["FiveSupremeSys", "postInfo"], ["FiveSupremeSys", "postUpgrade"],
                ["CompoundCC", "postCompoundData"], ["CompoundCC", "postCompoundSuccessSingleInfo"],
                ["EquipEngravingCC", "postEquipEngInfo"], ["ThorBattleBodyCC", "postNumChange"]
            ];
            for (const [name, method] of sources) {
                const instance = global[name] && global[name].ins();
                if (instance && typeof instance[method] === "function") {
                    this.associated(this.postUpdatePK, instance[method]);
                    this.associated(this.postUpdatePKYellow, instance[method]);
                }
            }
        }
        return result;
    };
    if (initLogin) Red.initLogin.funcallname = initLogin.funcallname;

    /// <summary>移除type88与costItem完全相同的平面镜像，避免原生候选数组逻辑把材料充足误判为不足。</summary>
    function normalizeCompoundCostMirrors() {
        const tables = global.iConf && global.iConf.ItemComposeCostConfig;
        const recipes = tables && tables[88];
        if (!recipes) return;
        for (const group of Object.values(recipes)) {
            for (const recipe of Object.values(group || {})) {
                const primary = recipe && recipe.costItem;
                const mirror = recipe && recipe.costItem2;
                if (!Array.isArray(primary) || !Array.isArray(mirror) ||
                    !primary.every(item => item && typeof item === "object") ||
                    !mirror.every(item => item && typeof item === "object")) continue;
                const signature = items => items.map(item =>
                    [Number(item.type), Number(item.id), Number(item.count)].join(":")).join("|");
                if (signature(primary) === signature(mirror)) delete recipe.costItem2;
            }
        }
    }

    const Compound = global.CompoundCC && global.CompoundCC.prototype;
    if (Compound) {
        const compoundInitLogin = Compound.initLogin;
        /// <summary>在客户端物品配置可用后只归一化type88的完全相同材料镜像。</summary>
        Compound.initLogin = function () {
            const result = typeof compoundInitLogin === "function"
                ? compoundInitLogin.apply(this, arguments) : undefined;
            normalizeCompoundCostMirrors();
            return result;
        };
        if (compoundInitLogin) Compound.initLogin.funcallname = compoundInitLogin.funcallname;
    }
    global.localStrongerAdapterReady = true;
})(window);
