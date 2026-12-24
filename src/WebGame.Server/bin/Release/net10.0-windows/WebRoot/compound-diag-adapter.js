(function (global) {
    "use strict";
    if (global.localServerStage !== 2 || global.location.pathname !== "/game") return;

    // 合成/镶嵌的“点了没反应”发生在客户端本地预检阶段，服务端收不到任何协议，
    // 因此必须由页面把点击与预检结果回传到本服日志，才能区分“没发”与“发了被拒”。
    const reported = new Set();
    // 诊断回传是最不重要的流量：外网直连时并行 POST 会成片失败，
    // 而且 fetch 的 promise 拒绝没人接，浏览器就把它打成 Uncaught (in promise) Failed to fetch。
    // 这里改成单条串行、失败即丢、离线直接清空，绝不把拒绝抛回控制台。
    const queue = [];
    let sending = false;
    /// <summary>串行发送队列里的一条诊断，失败不影响下一条也不冒泡。</summary>
    function flush() {
        if (sending || queue.length === 0) return;
        if (global.navigator && global.navigator.onLine === false) { queue.length = 0; return; }
        sending = true;
        const text = queue.shift();
        const done = function () { sending = false; setTimeout(flush, 300); };
        let request = null;
        try {
            request = global.fetch("/api/client-diag", {
                method: "POST",
                headers: { "Content-Type": "text/plain;charset=UTF-8" },
                body: text
            });
        } catch (error) {
            request = null;
        }
        if (request && typeof request.then === "function") request.then(done, done);
        else setTimeout(done, 300);
    }
    /// <summary>把一行诊断文本回传到本服日志，相同异常去重，避免诊断本身拖慢界面。</summary>
    /// <param name="text">诊断文本。</param>
    function report(text) {
        if (!text) return;
        text = String(text).slice(0, 300);
        if (reported.has(text) || reported.size >= 1000) return;
        reported.add(text);
        if (queue.length >= 50) return;
        queue.push(text);
        flush();
    }
    global.localCompoundDiagReady = true;

    /// <summary>包装原型方法，进入前回传类名、方法名与关键参数。</summary>
    /// <param name="owner">类名。</param><param name="proto">原型。</param>
    /// <param name="method">方法名。</param><param name="describe">从参数生成摘要。</param>
    function wrapBefore(owner, proto, method, describe) {
        const original = proto[method];
        if (typeof original !== "function" || original.__localDiagWrapped) return;
        const wrapped = function () {
            try { report(describe.apply(this, arguments)); }
            catch (error) { report(owner + "." + method + " 摘要失败：" + error.message); }
            return original.apply(this, arguments);
        };
        wrapped.__localDiagWrapped = true;
        proto[method] = wrapped;
    }

    /// <summary>包装原型方法，返回后按结果回传，用于合成数量预检。</summary>
    /// <param name="owner">类名。</param><param name="proto">原型。</param>
    /// <param name="method">方法名。</param><param name="describe">从结果与参数生成摘要。</param>
    function wrapAfter(owner, proto, method, describe) {
        const original = proto[method];
        if (typeof original !== "function" || original.__localDiagWrapped) return;
        const wrapped = function () {
            const result = original.apply(this, arguments);
            try { report(describe.apply(this, [result].concat(Array.from(arguments)))); }
            catch (error) { report(owner + "." + method + " 摘要失败：" + error.message); }
            return result;
        };
        wrapped.__localDiagWrapped = true;
        proto[method] = wrapped;
    }

    /// <summary>包装原型方法，返回后按结果回传；原方法抛错时先记录再原样抛出，不改变游戏行为。</summary>
    /// <param name="owner">类名。</param><param name="proto">原型。</param>
    /// <param name="method">方法名。</param><param name="describe">从结果与参数生成摘要。</param>
    function wrapAfterThrowing(owner, proto, method, describe) {
        const original = proto[method];
        if (typeof original !== "function" || original.__localDiagWrapped) return;
        const wrapped = function () {
            let result;
            try {
                result = original.apply(this, arguments);
            } catch (error) {
                report("异常 " + owner + "." + method + "：" + (error && error.message));
                throw error;
            }
            try { report(describe.apply(this, [result].concat(Array.from(arguments)))); }
            catch (error) { report(owner + "." + method + " 摘要失败：" + (error && error.message)); }
            return result;
        };
        wrapped.__localDiagWrapped = true;
        proto[method] = wrapped;
    }

    /// <summary>包装原型方法，只在上抛异常时回传，用于面板构建链路。</summary>
    /// <param name="owner">类名。</param><param name="proto">原型。</param><param name="method">方法名。</param>
    function wrapThrowing(owner, proto, method) {
        const original = proto[method];
        if (typeof original !== "function" || original.__localDiagWrapped) return;
        const wrapped = function () {
            try { return original.apply(this, arguments); }
            catch (error) {
                report("异常 " + owner + "." + method + "：" + (error && error.message));
                throw error;
            }
        };
        wrapped.__localDiagWrapped = true;
        proto[method] = wrapped;
    }

    const clickMethods = ["onBtnCompound", "onTapCompound", "onBth", "onTapMerge", "onBtnExchange", "onBtnOk"];
    // 诊断脚本绝不能让游戏起不来：任何补丁失败只丢一条日志，不影响启动链。
    try {
        for (const name of Object.keys(global)) {
            if (!/Compound|Merge/.test(name)) continue;
            const proto = global[name] && global[name].prototype;
            if (!proto) continue;
            for (const method of clickMethods)
                wrapBefore(name, proto, method, function () {
                    return "点击 " + name + "." + method + " type=" + this._curCompType +
                        " tab=" + (this._curSubType === undefined ? this._tabId : this._curSubType) +
                        " index=" + this._curId;
                });
            wrapBefore(name, proto, "sendCompoundData", function (roleId, type, tab, index, count) {
                return "发送合成 " + type + "/" + tab + "/" + index + " count=" + count + " role=" + roleId;
            });
            // 只有点击路径（notify=true）才回传，避免打开界面时上千条配方刷屏。
            wrapAfter(name, proto, "getCanCompoundNum", function (result, cfg, roleId, currency, notify) {
                if (notify !== true || !cfg) return "";
                return "预检 " + cfg.comType + "/" + cfg.tab + "/" + cfg.index + " 可合成=" + result;
            });
        }
    } catch (error) {
        report("补丁失败 " + error.message);
    }

    // 合成界面“什么可合成的都看不到”发生在列表构建阶段：CompoundPanel.open 调
    // getTypeSubDataArr → getSubListDataArr → getGoodListDataArr 三层过滤，任何一层抛错
    // 都会让 typeList 停在空列表。这里把三层结果与首次状态快照回传，用于定位断点。
    /// <summary>生成一次性的客户端合成状态快照。</summary>
    /// <param name="cc">CompoundCC 实例。</param>
    /// <returns>一行状态摘要。</returns>
    function stateText(cc) {
        const cost = global.iConf && global.iConf.ItemComposeCostConfig;
        const tab = global.iConf && global.iConf.ComposeTabConfig;
        const actor = global.iActor;
        // 表结构一旦与预期不符（缺表/层级被摊平），列表就必然为空，必须一并回传。
        let shape = "无表";
        if (cost) {
            const types = Object.keys(cost);
            const first = types.length > 0 ? cost[types[0]] : null;
            shape = "族键=" + types.slice(0, 3).join("|") + " 首族层=" +
                (first ? Object.keys(first).slice(0, 3).join("|") : "空");
        }
        return "开服天=" + (global.GameServer ? global.GameServer.openDayAddOne : "?") +
            " 配置族=" + (cost ? Object.keys(cost).length : "无") +
            " 页签=" + (tab ? Object.keys(tab).length : "无") +
            " serverData=" + (cc && cc.serverData ? Object.keys(cc.serverData).length : "?") +
            " 等级=" + (actor ? (actor.roleLv + "/" + actor.roleZsLv) : "?") +
            " [" + shape + "]";
    }

    // Actor.roleLv/roleZsLv 只在收到等级变更时刷新，登录后可能一直是 0；
    // 而合成列表的可见性判定 isSatisfyLv(showLevel||1, showZs) 要求 roleLv>=1，
    // 于是所有按等级过滤的配方都被判为“不满足”，整个合成面板空白。
    // 这里在打开合成面板前用角色属性里的真实等级(EnProp14/33)补齐，只在明显缺失时写入。
    /// <summary>用角色真实等级补齐 Actor 的等级缓存，返回是否做了写入。</summary>
    /// <returns>写入过为 true。</returns>
    function syncActorLevel() {
        try {
            const actor = global.iActor;
            const main = global.iEmgr && global.iEmgr.getMainRole ? global.iEmgr.getMainRole() : null;
            const data = main && main.data;
            if (!actor || !data || !data.getProp) return false;
            const lv = +data.getProp(14) || 0;
            const zs = +data.getProp(33) || 0;
            const fixed = (!actor.roleLv || actor.roleLv < 1) && lv > 0;
            if (fixed) {
                actor.roleLv = lv;
                actor.roleZsLv = zs;
            }
            report("等级探针 roleLv=" + actor.roleLv + " roleZsLv=" + actor.roleZsLv +
                " _level=" + actor._level + " prop14=" + lv + " prop33=" + zs +
                (fixed ? " 已补齐" : ""));
            return fixed;
        } catch (error) {
            report("等级探针失败 " + (error && error.message));
            return false;
        }
    }

    try {
        const ccProto = global.CompoundCC && global.CompoundCC.prototype;
        if (ccProto) {
            wrapAfterThrowing("CompoundCC", ccProto, "getTypeSubDataArr", function (result, roleId, tabId) {
                const list = result || [];
                const detail = list.slice(0, 20).map(function (item) {
                    return item.typeId + ":" + ((item.subConfArr || []).length);
                }).join(",");
                return "类型表 tab=" + tabId + " 类型数=" + list.length + " [" + detail + "] " + stateText(this);
            });
            wrapAfterThrowing("CompoundCC", ccProto, "getSubListDataArr", function (result, type, roleId, tabId) {
                const list = result || [];
                if (list.length > 0) return "";
                return "子页空 type=" + type + " tab=" + tabId + " " + stateText(this);
            });
            // 配方行过滤一旦抛错会沿 getSubListDataArr 冒到 getTypeSubDataArr，
            // 整个类型列表变成空数组，界面就"什么都看不到"。这里兜住异常：
            // 只丢该页签，其余页签照常显示，同时把真实错误写进日志。
            const goodFunction = ccProto.getGoodListDataArr;
            if (typeof goodFunction === "function" && !goodFunction.__localDiagWrapped) {
                const wrappedGood = function (cfgArr, roleId, tabId) {
                    let result;
                    try {
                        result = goodFunction.apply(this, arguments);
                    } catch (error) {
                        const keys = cfgArr && typeof cfgArr === "object" ? Object.keys(cfgArr) : [];
                        const first = keys.length > 0 ? cfgArr[keys[0]] : null;
                        report("配方异常 tab=" + tabId + " 行=" + keys.length + " comType=" +
                            (first && first.comType) + "：" + (error && error.message));
                        return [];
                    }
                    if (!result || result.length === 0) {
                        const keys = cfgArr && typeof cfgArr === "object" ? Object.keys(cfgArr) : [];
                        const first = keys.length > 0 ? cfgArr[keys[0]] : null;
                        report("配方空 tab=" + tabId + " 行=" + keys.length + " comType=" +
                            (first && first.comType) + " " + stateText(this));
                    }
                    return result;
                };
                wrappedGood.__localDiagWrapped = true;
                ccProto.getGoodListDataArr = wrappedGood;
            }
        }
        for (const panelName of ["CompoundPanel", "SimpleCompoundPanel",
            "SimpleCompoundSecondPanel", "NewCompoundPanel"]) {
            const panelProto = global[panelName] && global[panelName].prototype;
            if (!panelProto) continue;
            wrapThrowing(panelName, panelProto, "skinChanged");
            wrapThrowing(panelName, panelProto, "setFirstChange");
            // open 同时记录入参：合成窗口究竟带哪个页签打开，只能从这里看到。
            const openFunction = panelProto.open;
            if (typeof openFunction === "function" && !openFunction.__localDiagWrapped) {
                const wrappedOpen = function (data) {
                    try {
                        report("面板打开 " + panelName + " 参数=" +
                            String(JSON.stringify(data === undefined ? null : data)).slice(0, 80));
                    } catch (error) {
                        // 摘要失败不能阻止面板打开。
                    }
                    syncActorLevel();
                    try { return openFunction.apply(this, arguments); }
                    catch (error) {
                        report("异常 " + panelName + ".open：" + (error && error.message));
                        throw error;
                    }
                };
                wrappedOpen.__localDiagWrapped = true;
                panelProto.open = wrappedOpen;
            }
        }
    } catch (error) {
        report("合成列表补丁失败 " + (error && error.message));
    }

    // 神装锻造（MainlandWeapon/开天斧族47）材料“看不到”诊断：合成材料行的数量由
    // ItemCostCom.updateCost 从 iBag.getGoodsCount(type,id) 读取。打开面板时回传材料id、
    // 显示数量、主背包/戒指容器实际数量，用于区分“客户端缓存缺数”与“显示组件没刷新”。
    (function installCostDiag() {
        const CostCom = global.ItemCostCom;
        if (!CostCom || !CostCom.prototype || !CostCom.prototype.updateCost) return;
        const proto = CostCom.prototype;
        if (proto.__localCostDiagWrapped) return;
        const original = proto.updateCost;
        proto.updateCost = function () {
            try {
                const data = this.itemData;
                if (data && data.id === 2010101) {
                    let bagCount = null;
                    try {
                        const iBag = global.iBag || (typeof getSys === "function" ? getSys("Bag") : null);
                        if (iBag && iBag.getGoodsCount) bagCount = iBag.getGoodsCount(data.type, data.id);
                    } catch (error) { bagCount = "err:" + error.message; }
                    report("开天斧材料2010101 显示need=" + data.count + " 拥有=" +
                        (this.itemData.haveNum === undefined ? "无haveNum" : this.itemData.haveNum) +
                        " getGoodsCount=" + bagCount);
                }
            } catch (error) {
                report("开天斧材料诊断异常 " + error.message);
            }
            return original.apply(this, arguments);
        };
        proto.__localCostDiagWrapped = true;
    })();

    // 进游戏后先探几次等级缓存，便于把“面板空白”与“等级缓存为0”直接对上；
    // 角色属性可能晚于脚本到达，所以连续补几次，补齐后自动停止。
    (function pollActorLevel(attempt) {
        if (syncActorLevel() && attempt > 0) return;
        if (attempt <= 0) return;
        setTimeout(function () { pollActorLevel(attempt - 1); }, 6000);
    })(5);

    global.addEventListener("error", function (event) {
        report("JS异常 " + event.message + " @" + (event.filename || "") + ":" + (event.lineno || 0));
    });
    global.addEventListener("unhandledrejection", function (event) {
        const reason = event.reason;
        report("Promise异常 " + (reason && (reason.message || reason)));
    });
})(window);
