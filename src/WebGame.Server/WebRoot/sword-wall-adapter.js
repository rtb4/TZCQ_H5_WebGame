(function (global) {
    "use strict";
    if (global.localServerStage !== 2 || global.location.pathname !== "/game") return;

    // 剑气长城“点进入地图没反应”发生在客户端本地条件预检：getPassCondIndex 返回 0 时
    // 原生代码只在本地弹提示或不发协议，服务端收不到任何 1/68，日志里自然什么都没有。
    // 这里把点击与预检结果回传到本服日志，并在预检不通过时把请求交给服务端裁定。
    const reported = new Set();
    /// <summary>把一行诊断文本回传到本服日志，相同内容去重，避免刷日志拖慢界面。</summary>
    /// <param name="text">诊断文本。</param>
    function report(text) {
        if (!text) return;
        text = String(text).slice(0, 300);
        if (reported.has(text) || reported.size >= 1000) return;
        reported.add(text);
        try {
            var request = global.fetch("/api/client-diag", {
                method: "POST",
                headers: { "Content-Type": "text/plain;charset=UTF-8" },
                body: text,
                keepalive: true
            });
            // fetch 拒绝是异步的，try/catch 接不住，不接就会在控制台刷 Failed to fetch。
            if (request && typeof request.catch === "function") request.catch(function () { });
        } catch (error) {
            // 诊断通道失败不能影响游戏本身。
        }
    }
    global.localSwordWallAdapterReady = true;

    /// <summary>按能力在已注册系统单例中查找，避免依赖压缩后的模块编号。</summary>
    /// <param name="method">需要存在的方法名。</param><returns>首个具备该方法的系统实例。</returns>
    function system(method) {
        const classes = global.sysClasses;
        if (!classes) return null;
        for (const name of Object.keys(classes)) {
            const definition = classes[name];
            if (!definition || typeof definition.ins !== "function") continue;
            let instance = null;
            try { instance = definition.ins(); }
            catch (error) { continue; }
            if (instance && typeof instance[method] === "function") return instance;
        }
        return null;
    }

    /// <summary>读取子配置里的场景与副本号。</summary>
    /// <param name="id">SwordWallSubConfig 键。</param><returns>包含 scene/instance 的对象或 null。</returns>
    function entryOf(id) {
        const table = global.iConf && global.iConf.SwordWallSubConfig;
        const row = table && table[id];
        if (!row || !row.scene || row.scene.length < 2) return null;
        return { scene: row.scene[0], instance: row.scene[1] };
    }

    let cachedCondition = null;
    let cachedEnter = null;
    /// <summary>取原生条件系统与进入协议接口，只在首次点击时解析。</summary>
    function systems() {
        if (!cachedCondition) cachedCondition = system("getPassCondIndex");
        if (!cachedEnter) cachedEnter = system("sendEnterFb");
        return { condition: cachedCondition, enter: cachedEnter };
    }

    /// <summary>本地预检不通过时强制发出原生 1/68，最终资格由服务端复验。</summary>
    /// <param name="point">目标场景与副本。</param>
    /// <returns>已经接管本次点击为真；应走原生流程为假。</returns>
    function forceEnter(point) {
        const handler = systems();
        if (!handler.enter || !handler.condition) {
            report("剑气长城：缺少进入接口 sendEnterFb=" + !!handler.enter +
                " 条件接口=" + !!handler.condition);
            return false;
        }
        const condition = handler.condition;
        const original = condition.getPassCondIndex;
        const own = Object.prototype.hasOwnProperty.call(condition, "getPassCondIndex");
        // 只对该场景、只在本次点击后的短时间内放开，随后恢复原生判定，避免界面长期误显示为已解锁。
        condition.getPassCondIndex = function (scene) {
            return scene === point.scene ? 1 : original.apply(this, arguments);
        };
        try {
            handler.enter.sendEnterFb(point.instance, point.scene, 1);
            report("剑气长城：本地预检未通过，已强制发送 1/68 场景=" + point.scene +
                " 副本=" + point.instance);
        } catch (error) {
            report("剑气长城：强制发送失败 " + (error && error.message));
        } finally {
            global.setTimeout(function () {
                if (own) condition.getPassCondIndex = original;
                else delete condition.getPassCondIndex;
            }, 3000);
        }
        return true;
    }

    /// <summary>统一处理一次进入点击，返回是否已由本适配器发出请求。</summary>
    /// <param name="id">SwordWallSubConfig 键。</param><param name="source">点击来源。</param>
    /// <returns>已接管为真。</returns>
    function tapEnter(id, source) {
        const point = entryOf(id);
        if (!point) {
            report("剑气长城：缺少子配置 " + source + " data=" + id);
            return false;
        }
        const handler = systems();
        let index = 0;
        try { index = handler.condition ? handler.condition.getPassCondIndex(point.scene) : 0; }
        catch (error) { report("剑气长城：条件计算异常 场景=" + point.scene + " " + (error && error.message)); }
        report("剑气长城：进入点击 " + source + " 场景=" + point.scene + " 副本=" + point.instance +
            " 条件组=" + index);
        // 本地预检通过时保持原生流程（含退图确认、寻路等），只在被拦下时接管。
        if (index > 0) return false;
        return forceEnter(point);
    }

    // 营地页签是原生唯一直接发送 1/68 的入口；原生在预检返回 0 时只弹本地提示。
    try {
        const tabProto = global.SwordWallCampTabItem && global.SwordWallCampTabItem.prototype;
        if (tabProto && !tabProto.__localSwordWallPatched) {
            const originalTap = tabProto.onTap;
            tabProto.onTap = function () {
                let handled = false;
                try { handled = tapEnter(this.data, "营地页签"); }
                catch (error) { report("剑气长城：营地页签异常 " + (error && error.message)); }
                if (!handled) return originalTap.apply(this, arguments);
                try { if (global.closeCustomUI) global.closeCustomUI(529); } catch (error) { }
            };
            tabProto.__localSwordWallPatched = true;
        }
    } catch (error) {
        report("剑气长城：营地页签补丁失败 " + (error && error.message));
    }

    // 大卡片的进入按钮在未解锁时会被隐藏，先记录真实点击目标与锁定状态。
    try {
        const itemProto = global.SwordWallItem && global.SwordWallItem.prototype;
        if (itemProto && !itemProto.__localSwordWallPatched) {
            const originalTouch = itemProto.onTouchTap;
            itemProto.onTouchTap = function (event) {
                try {
                    const target = event && event.target;
                    const name = target && (target.name || (target.constructor && target.constructor.name));
                    const ids = this.data && this.data.ids;
                    report("剑气长城：大卡点击 target=" + name + " 锁定=" + !!this.isLock +
                        " 首批子项=" + (ids && ids.length ? ids[0] : "无"));
                } catch (error) {
                    // 摘要失败不改变点击。
                }
                return originalTouch.apply(this, arguments);
            };
            itemProto.__localSwordWallPatched = true;
        }
    } catch (error) {
        report("剑气长城：大卡补丁失败 " + (error && error.message));
    }

    global.addEventListener("error", function (event) {
        report("剑气长城JS异常 " + event.message + " @" + (event.filename || "") + ":" + (event.lineno || 0));
    });
})(window);
