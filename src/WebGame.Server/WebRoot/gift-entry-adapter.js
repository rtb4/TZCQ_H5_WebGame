(function (global) {
    "use strict";
    if (!global || global.location.pathname !== "/game") return;

    // 立刻置位：后面任何一步出错都不能把启动卡在「适配未完成」。
    global.localGiftEntryReady = true;

    // 「限时礼包」「无忧礼包」在本服客户端完全没有入口数据：
    // ActivityBtnConfig 里既没有 exParam[0]=8(timeLimitGift) 的行，也没有 showType=55 的行。
    // 这里补个人活动行 + clsStr 指向现成面板类，并把补出来的活动数据实例的
    // isOpen 钉成 true：个人活动建表时 start/end 都是 0，原生 isOpen 必然判成已结束。
    // 2026-12-19：限时礼包1~4 的四档奖励不合适，按要求从开服活动里撤掉入口。
    // 面板类与 27/60 列表下发保留（服务端不发即无面板），这里只不再注入 tab 入口。
    var LIMIT_TABS = [];
    var ID_LIMIT_BASE = 90601;
    var ID_EASY = 90699;
    var IDS = [];
    var i;
    for (i = 0; i < LIMIT_TABS.length; i++) IDS.push(ID_LIMIT_BASE + LIMIT_TABS[i]);
    IDS.push(ID_EASY);

    function report(text) {
        try {
            var request = global.fetch("/api/client-diag", {
                method: "POST",
                headers: { "Content-Type": "text/plain;charset=UTF-8" },
                body: text,
                keepalive: true
            });
            // fetch 的拒绝是异步的，try/catch 接不住，必须自己吃掉，否则控制台会刷 Failed to fetch。
            if (request && typeof request.catch === "function") request.catch(function () { });
        } catch (e) { /* 诊断失败不影响游戏 */ }
    }

    function makeRow(id, classify, exParam, clsStr, tableName, sort) {
        return {
            activityHide: 0,
            type: 0,
            openLevel: 602,
            id: id,
            activityType: 1,
            showType: 2,
            exParam: exParam,
            clsStr: clsStr,
            sort: sort,
            tableName: tableName,
            titleImg: "kaifuhuodong",
            classify: classify,
            redPoint: 0
        };
    }

    // 活动大厅切页会无条件调用 clsStr 类的静态 openCheck()，缺了会抛 TypeError 卡死界面。
    function ensureStatics() {
        var limit = global.OSATimeLimitGiftPanel;
        if (limit && !limit.openCheck) limit.openCheck = function () { return true; };
        if (limit && !limit.canShow) limit.canShow = function () { return true; };
        var easy = global.EasyGiftPanel;
        if (easy && !easy.openCheck) easy.openCheck = function () { return true; };
    }

    var injected = false;
    var created = false;
    var forced = false;

    function inject() {
        if (injected) return true;
        var table = global.iConf && global.iConf.ActivityBtnConfig;
        if (!table) return false;
        for (var k = 0; k < LIMIT_TABS.length; k++) {
            var tab = LIMIT_TABS[k];
            var id = ID_LIMIT_BASE + tab;
            if (!table[id]) table[id] = makeRow(id, 9, [8, 2, tab], "OSATimeLimitGiftPanel", "限时礼包" + tab, 0.1 + k / 100);
        }
        // 无忧礼包原先用 classify 11，活动大厅是按 ActivityBtnClassConfig/realClassifyMap
        // 的分组渲染左列的，11 在本服没有分组，所以入口永远不显示。改用与限时礼包同一分组 9。
        if (!table[ID_EASY]) table[ID_EASY] = makeRow(ID_EASY, 9, [0], "EasyGiftPanel", "无忧礼包", 0.2);
        ensureStatics();
        injected = true;
        report("礼包入口注入 限时礼包" + LIMIT_TABS.length + "个+无忧礼包1个");
        return true;
    }

    function patchOne(d) {
        if (!d) return false;
        try {
            if (typeof d.isOpen === "function" && d.isOpen.call(d) === true) return true;
        } catch (e) { /* 原生判定抛错时直接覆盖 */ }
        d.isOpen = function () { return true; };
        d.isShow = function () { return true; };
        d.condHide = function () { return false; };
        return true;
    }

    function apply() {
        var Activity = global.Activity;
        if (!Activity || typeof Activity.ins !== "function") return false;
        var act = Activity.ins();
        if (!act || !act.activityData) return false;
        var existing = 0;
        for (var key in act.activityData) { existing++; break; }
        if (!existing) return false;
        // 登录建表时若还没有我们这几行，按原生接口单独补建（不整体重跑，避免重复入表）。
        if (!created) {
            created = true;
            for (var j = 0; j < IDS.length; j++) {
                if (act.activityData[IDS[j]]) continue;
                if (typeof act.createData === "function") {
                    try { act.createData(0, IDS[j], 0, 0); } catch (e) { /* 单条失败不影响其它入口 */ }
                }
            }
        }
        var hit = 0;
        for (var m = 0; m < IDS.length; m++) {
            if (patchOne(act.activityData[IDS[m]])) hit++;
        }
        if (hit === IDS.length && !forced) {
            forced = true;
            report("礼包入口活动数据就绪 " + IDS.join(","));
        }
        return hit === IDS.length;
    }

    // 活动大厅切页把 panel.open() 包在 try/catch 里，异常会被静默吞掉：
    // 表现就是「面板画出来了、数据没绑上、点立即购买毫无反应」。
    // 这里给面板四个关键方法套诊断壳，异常与关键状态直接回传服务端日志。
    function listCount(panel) {
        var tab = panel && panel.list_tab;
        if (!tab) return "无list_tab";
        var d = tab.dataProvider || tab._dataProvider;
        var n = -1;
        if (d) n = typeof d.length === "number" ? d.length : (d.source ? d.source.length : -1);
        return String(n);
    }

    function patchPanel() {
        if (!LIMIT_TABS.length) return;
        var C = global.OSATimeLimitGiftPanel;
        if (!C || !C.prototype || C.prototype.__giftDiag) return;
        C.prototype.__giftDiag = true;
        var names = ["open", "updateSel", "updateView", "onTapBuy"];
        for (var k = 0; k < names.length; k++) {
            (function (fn) {
                var orig = C.prototype[fn];
                if (typeof orig !== "function") {
                    report("限时礼包 面板缺方法 " + fn);
                    return;
                }
                C.prototype[fn] = function () {
                    try {
                        var r = orig.apply(this, arguments);
                        if (fn === "open") {
                            report("限时礼包 open 成功 id=" + arguments[0] + " tabIdx=" + this.tabIdx +
                                " 条数=" + listCount(this) + " 按钮=" + (this.btn_buy ? ("有/" + this.btn_buy.label) : "无"));
                        } else if (fn === "onTapBuy") {
                            var item = this.list_tab && this.list_tab.selectedItem;
                            var data = null;
                            try { data = this.rCC.getData(0) ? "有" : "空"; } catch (e2) { data = "抛错:" + (e2 && e2.message); }
                            report("限时礼包 点击购买 id=" + (item && item.id) + " getData0=" + data);
                        }
                        return r;
                    } catch (e) {
                        report("限时礼包 " + fn + " 异常 " + (e && (e.message || e)) + " @ " +
                            String((e && e.stack) || "").replace(/\s+/g, " ").substring(0, 300));
                        throw e;
                    }
                };
            })(names[k]);
        }
    }

    var tries = 0;
    function tick() {
        tries++;
        try { inject(); } catch (e) { /* 注入失败不阻塞游戏 */ }
        try { apply(); } catch (e) { /* 状态修正失败不阻塞游戏 */ }
        try { patchPanel(); } catch (e) { /* 诊断补丁失败不阻塞游戏 */ }
        if (forced || tries > 320) global.clearInterval(timer);
    }

    var timer = global.setInterval(tick, 250);
    tick();
})(window);
