(function (global) {
    "use strict";
    if (global.localServerStage !== 2 || global.location.pathname !== "/game") return;

    // 只放行图标显示：383微端下载、384三端互通、385福利中心、397游戏大厅、545欢庆周年、49开服活动、236天选之人。
    function allowIcon(ruleClass, ids) {
        const proto = ruleClass && ruleClass.prototype;
        if (!proto || typeof proto.checkShowIcon !== "function") return;
        const original = proto.checkShowIcon;
        proto.checkShowIcon = function () {
            const conf = this.conf;
            if (conf && ids.indexOf(Number(conf.id)) >= 0) return true;
            return original.apply(this, arguments);
        };
    }
    allowIcon(global.PcWdRule, [383]);
    allowIcon(global.CustomEnterRule, [384, 385, 397, 49]);
    allowIcon(global.IconChosenRule, [236]);
    allowIcon(global.ActLimitRule, [545]);
    allowIcon(global.OnTimeActivityRule, [463]);

    const platformIcons = {
        "iconSeet5_json.pcwdxz_icon_wdxzbtn": "wdDown",
        "iconSeet5_json.pcsdht_icon_sdhtbtn": "sdInterflow",
        "iconSeet5_json.pcptfl_icon_ptflbtn": "platformWelfare",
        "main_btn_9377yxdt": "gameHall",
        "iconSeet5_json.main_btn_9377yxdt": "gameHall"
    };
    const nativeWindows = { wdDown: 538, sdInterflow: 539, platformWelfare: 558 };
    // 仅保留尚未原生化的本地入口；微端下载/三端互通/福利中心改走原生 CustomWin。
    const localPanels = {
        gameHall: {
            title: "游戏大厅", intro: "游戏大厅下载活动在本地服改为点击立即领取，无需前往平台下载。",
            items: [{ id: 7, title: "游戏大厅奖励", desc: "点击立即领取，无需下载游戏大厅" }]
        },
        baipiaoGift: {
            title: "白嫖好礼", intro: "福利中心内白嫖好礼礼包，点击下方按钮领取本地礼包。",
            items: [{ id: 9007, title: "白嫖好礼礼包", desc: "本地一键领取" }]
        }
    };

    function node(tag, text) {
        const el = document.createElement(tag);
        if (text !== undefined) el.textContent = text;
        return el;
    }

    function tip(message) {
        try {
            if (typeof global.showLocalMessage === "function") global.showLocalMessage(message);
        } catch (error) { /* 提示失败不影响游戏 */ }
    }

    function pfSystem() {
        try {
            return global.PfActAttrSystem && typeof global.PfActAttrSystem.ins === "function"
                ? global.PfActAttrSystem.ins() : null;
        } catch (error) { return null; }
    }

    function platformRewardClaimed(id) {
        const system = pfSystem();
        if (!system) return false;
        const conf = global.iConf && global.iConf.PlatformRewardsConfig &&
            (global.iConf.PlatformRewardsConfig[id] || global.iConf.PlatformRewardsConfig[String(id)]);
        const max = conf && Number(conf.count) > 0 ? Number(conf.count) : 1;
        try {
            const state = system.pfRewardArr && system.pfRewardArr[id];
            return !!state && Number(state.count) >= max;
        } catch (error) { return false; }
    }

    function claimPlatform(id, label) {
        const system = pfSystem();
        const numeric = Number(id);
        if (!system || typeof system.sendPfActRewardGet !== "function" || !Number.isFinite(numeric) || numeric <= 0) {
            tip("平台奖励系统尚未就绪，请稍后再试。");
            return false;
        }
        if (platformRewardClaimed(numeric)) {
            tip((label || "该奖励") + "已领取。");
            return false;
        }
        try {
            system.sendPfActRewardGet(numeric);
            return true;
        } catch (error) {
            tip("领取失败，请稍后再试。");
            return false;
        }
    }

    // 本地保留的少量自绘入口（白嫖好礼、游戏大厅）；微端/三端/福利中心使用原生窗口。
    function rewardName(reward) {
        const table = (global.iConf && (reward.type === 0 ? global.iConf.MoneyConfig : global.iConf.ItemConfig)) || {};
        const entry = table[reward.id];
        return (entry && entry.name || (reward.type === 0 ? "货币" : "道具") + reward.id) + "×" + reward.count;
    }

    function entryRewards(id) {
        const table = (global.iConf && global.iConf.PlatformRewardsConfig) || {};
        const entry = table[id];
        if (entry && Array.isArray(entry.rewards)) return entry.rewards;
        const local = (global.localPlatformRewardList || []).find(item => item.id === id);
        return local && local.rewards || [];
    }

    function countOf(id) {
        const system = pfSystem();
        const state = system && system.pfRewardArr && system.pfRewardArr[id];
        return state ? Number(state.count) : null;
    }

    const subscribers = new Set();
    const systemProto = global.PfActAttrSystem && global.PfActAttrSystem.prototype;
    if (!systemProto || typeof systemProto.postPfActRewardInfo !== "function") {
        throw new Error("本地平台适配与固定客户端不匹配");
    }
    const previousPost = systemProto.postPfActRewardInfo;
    systemProto.postPfActRewardInfo = function () {
        const result = previousPost.apply(this, arguments);
        if (panel) {
            if (pending) { global.clearTimeout(pendingTimer); pending = 0; }
        }
        for (const subscriber of subscribers) subscriber();
        return result;
    };

    let panel = null;
    let pending = 0;
    let pendingTimer = 0;

    function openPanel(key) {
        if (nativeWindows[key]) {
            openNativeWindow(key);
            return;
        }
        if (panel) panel.dismiss();
        const def = localPanels[key];
        if (!def) return;
        const host = node("div");
        const root = host.attachShadow({ mode: "open" });
        const style = node("style");
        style.textContent = `
            :host{position:fixed;inset:0;z-index:2147483000;font:14px Arial,"Microsoft YaHei",sans-serif;color:#f5e7c6}
            *{box-sizing:border-box}button{font:inherit;cursor:pointer}
            .shade{position:absolute;inset:0;background:#0009}
            .dialog{position:absolute;left:50%;top:50%;transform:translate(-50%,-50%);width:min(680px,94vw);max-height:86vh;
                display:flex;flex-direction:column;background:linear-gradient(#3a2a1e,#24180f);border:2px solid #b98d4c;border-radius:8px;box-shadow:0 10px 40px #000c;overflow:hidden}
            header{display:flex;align-items:center;padding:14px 18px;border-bottom:1px solid #8d6b3a;background:linear-gradient(#5a3d20,#3a2715)}
            h2{margin:0;flex:1;font-size:20px;color:#ffd77a;letter-spacing:2px}.close{width:34px;height:34px;padding:0;font-size:22px;border:1px solid #c79f5d;background:#2b1b0f;color:#ffd77a;border-radius:4px}
            .intro{margin:12px 18px 4px;color:#e4d2ae;line-height:1.7}
            .rows{padding:8px 18px 18px;overflow:auto;display:flex;flex-direction:column;gap:10px}
            article{display:grid;grid-template-columns:minmax(0,1fr) 128px;gap:12px;align-items:center;padding:10px 12px;border:1px solid #8d6b3a;border-radius:6px;background:#2c1e12}
            .name{font-weight:bold;color:#ffe2a5}.detail{margin-top:5px;color:#d3bd95;font-size:13px;line-height:1.6;overflow-wrap:anywhere}
            .action{text-align:center}.action button{width:100%;padding:9px 8px;border:1px solid #ffcf70;border-radius:5px;background:linear-gradient(#d99b31,#a45e14);color:#fff;font-weight:bold}
            .action button:disabled{opacity:.55;cursor:default;filter:grayscale(.5)}
            .status{margin-top:6px;font-size:12px;color:#e6c073}
            @media(max-width:520px){article{grid-template-columns:minmax(0,1fr) 96px}}
        `;
        root.append(style);
        const shade = node("div"); shade.className = "shade";
        const dialog = node("section"); dialog.className = "dialog";
        const header = node("header");
        header.append(node("h2", def.title));
        const close = node("button", "×"); close.className = "close"; close.title = "关闭";
        header.append(close);
        const intro = node("div", def.intro); intro.className = "intro";
        const rows = node("div"); rows.className = "rows";
        dialog.append(header, intro, rows);
        root.append(shade, dialog);
        const previousFocus = document.activeElement;

        function render() {
            rows.replaceChildren();
            for (const item of def.items) {
                const used = countOf(item.id);
                const claimed = used !== null && used > 0;
                const article = node("article");
                const content = node("div");
                const name = node("div", item.title); name.className = "name";
                const detail = node("div", item.desc + "：" + entryRewards(item.id).map(rewardName).join("；")); detail.className = "detail";
                content.append(name, detail);
                const action = node("div"); action.className = "action";
                const btn = node("button", pending === item.id ? "领取中…" : claimed ? "已领取" : "立即领取");
                btn.disabled = claimed || pending !== 0 || used === null;
                btn.addEventListener("click", function () {
                    if (pending || claimed) return;
                    pending = item.id;
                    render();
                    pendingTimer = global.setTimeout(function () { pending = 0; render(); }, 6000);
                    try {
                        const system = pfSystem();
                        if (system && typeof system.sendPfActRewardGet === "function") system.sendPfActRewardGet(item.id);
                    } catch (error) {
                        global.clearTimeout(pendingTimer); pending = 0; render(); throw error;
                    }
                });
                action.append(btn);
                const status = node("div", used === null ? "状态同步中" : claimed ? "已领取" : "可领取"); status.className = "status";
                action.append(status);
                article.append(content, action);
                rows.append(article);
            }
        }
        function onState() {
            if (pending) { global.clearTimeout(pendingTimer); pending = 0; }
            render();
        }
        function dismiss() {
            subscribers.delete(onState);
            global.clearTimeout(pendingTimer);
            document.removeEventListener("keydown", onKey, true);
            host.remove();
            panel = null;
            if (previousFocus && typeof previousFocus.focus === "function") previousFocus.focus();
        }
        function onKey(event) {
            if (event.key === "Escape") { event.preventDefault(); dismiss(); }
            event.stopPropagation();
        }
        close.addEventListener("click", dismiss);
        shade.addEventListener("click", dismiss);
        document.addEventListener("keydown", onKey, true);
        subscribers.add(onState);
        document.body.append(host);
        panel = { dialog, dismiss };
        render();
        dialog.focus();
    }

    // ===== 原生平台窗口入口（微端登录538 / 三端互通539 / 平台福利558）=====
    function hasPlatformGameData() {
        try {
            const act = global.iPfActivity;
            return !!(act && act.pfGameConfData && Array.isArray(act.pfGameConfData.dataList) && act.pfGameConfData.dataList.length > 0);
        } catch (error) { return false; }
    }

    /// <summary>原生平台窗口需要 pfGameData（type 5/6/7/39）；本地登录早期若请求未完成则主动补拉一次，防止皮肤读取 url/qrcode 报错。</summary>
    function ensurePlatformGameData() {
        const act = global.iPfActivity;
        if (!act) return Promise.resolve(false);
        if (hasPlatformGameData()) return Promise.resolve(true);
        if (act.__localGameDataPromise) return act.__localGameDataPromise;
        act.__localGameDataPromise = global.fetch("/api/platform-config", { cache: "no-store" }).then(function (response) {
            if (!response || !response.ok) throw new Error("platform-config status " + (response && response.status));
            return response.json();
        }).then(function (body) {
            const list = [];
            for (const item of (body && body.data || [])) {
                try {
                    const obj = typeof item.content === "string" ? JSON.parse(item.content) : item.content;
                    obj.pfType = Number(item.type);
                    list.push(obj);
                } catch (error) { /* 跳过无效项 */ }
            }
            if (!list.length) return false;
            let data;
            try { data = global.PfGameConfData ? new global.PfGameConfData() : {}; } catch (error) { data = {}; }
            data.dataList = list;
            act.pfGameConfData = data;
            try {
                const system = pfSystem();
                if (system && typeof system.postPfGameDataChange === "function") system.postPfGameDataChange();
            } catch (error) { /* 无监听者时忽略 */ }
            return true;
        }).catch(function () { return false; });
        return act.__localGameDataPromise;
    }

    /// <summary>平台福利原生窗口（558，五页签）原配置 limitSysId=947 需平台系统；本地全部放行页签显示。</summary>
    function patchWelfareTabs() {
        try {
            const conf = global.iConf && global.iConf.CustomWinConf && global.iConf.CustomWinConf[558];
            if (!conf) return false;
            for (const key of Object.keys(conf)) {
                const tab = conf[key];
                if (!tab) continue;
                if (Object.prototype.hasOwnProperty.call(tab, "limitSysId")) tab.limitSysId = 0;
            }
            return true;
        } catch (error) { return false; }
    }

    function openNativeWindow(key) {
        const windowType = nativeWindows[key];
        if (!windowType) return false;
        if (typeof global.openCustomUI !== "function") {
            tip("原生平台窗口尚未加载完成，请稍后再试。");
            return false;
        }
        if (key === "platformWelfare") patchWelfareTabs();
        const openNow = function () {
            try {
                global.openCustomUI([windowType, 1], true);
                updateNativeOverlays();
            } catch (error) {
                tip("打开原生平台窗口失败，请稍后再试。");
            }
        };
        ensurePlatformGameData().then(openNow, openNow);
        return true;
    }

    // 通过 egret 舞台树找到当前显示的目标图标并换算为页面坐标，在捕获阶段接管下载/平台类图标的点击。
    function findIconRects() {
        const canvas = document.querySelector("#egretDiv canvas") || document.querySelector("canvas");
        const stage = global.egret && global.egret.MainContext && global.egret.MainContext.instance &&
            global.egret.MainContext.instance.stage;
        if (!canvas || !stage || !stage.stageWidth || !stage.stageHeight) return [];
        const rect = canvas.getBoundingClientRect();
        if (rect.width <= 0 || rect.height <= 0) return [];
        const result = [];
        const walk = (obj, depth) => {
            if (!obj || depth > 30) return;
            const skin = String(obj.skinName || "");
            if (skin === "MainBaseIconSkin" || skin === "BtnMainBaseIconSkin") {
                let matched = null;
                const scan = (node, d) => {
                    if (matched || !node || d > 5) return;
                    const source = String(node.source || "");
                    for (const token of Object.keys(platformIcons))
                        if (source.indexOf(token) >= 0) { matched = platformIcons[token]; break; }
                    if (!matched && node.$children) for (const child of node.$children) scan(child, d + 1);
                };
                scan(obj, 0);
                if (matched) {
                    const p0 = obj.localToGlobal(0, 0);
                    const p1 = obj.localToGlobal(obj.width || 72, obj.height || 72);
                    const sx0 = Math.min(p0.x, p1.x), sx1 = Math.max(p0.x, p1.x);
                    const sy0 = Math.min(p0.y, p1.y), sy1 = Math.max(p0.y, p1.y);
                    result.push({
                        key: matched,
                        left: rect.left + sx0 * rect.width / stage.stageWidth,
                        right: rect.left + sx1 * rect.width / stage.stageWidth,
                        top: rect.top + sy0 * rect.height / stage.stageHeight,
                        bottom: rect.top + sy1 * rect.height / stage.stageHeight
                    });
                }
            }
            if (obj.$children) for (const child of obj.$children) walk(child, depth + 1);
        };
        walk(stage, 0);
        return result;
    }

    function onPointerDown(event) {
        if (panel) return;
        const x = event.clientX, y = event.clientY;
        if (!Number.isFinite(x) || !Number.isFinite(y)) return;
        const hits = findIconRects();
        for (const hit of hits) {
            if (x >= hit.left && x <= hit.right && y >= hit.top && y <= hit.bottom) {
                event.preventDefault();
                event.stopImmediatePropagation();
                if (nativeWindows[hit.key]) openNativeWindow(hit.key);
                else openPanel(hit.key);
                return;
            }
        }
    }
    global.addEventListener("mousedown", onPointerDown, true);
    global.addEventListener("touchstart", function (event) {
        if (event.touches && event.touches[0]) onPointerDown({
            clientX: event.touches[0].clientX,
            clientY: event.touches[0].clientY,
            preventDefault: () => event.preventDefault(),
            stopImmediatePropagation: () => event.stopImmediatePropagation()
        });
    }, { capture: true, passive: false });

    // ===== 原生窗口按钮本地领奖补丁 =====
    function patchNativePanels() {
        // 微端下载(3)/三端互通(4)/绑定手机(9)/实名认证(10)：按钮走基类 sendJump，改为点击直接领奖，保留原皮肤与按钮文字。
        try {
            const proto = global.PfActAttrPanel && global.PfActAttrPanel.prototype;
            if (proto && typeof proto.sendJump === "function" && !proto.__localClaimPatched) {
                const original = proto.sendJump;
                proto.sendJump = function () {
                    const type = Number(this && this.type);
                    if ([3, 4, 9, 10].includes(type)) {
                        try {
                            if (typeof this.leftCount === "number" && this.leftCount <= 0) { tip("奖励已领取。"); return; }
                        } catch (error) { /* 继续以服务端状态为准 */ }
                        claimPlatform(type);
                        return;
                    }
                    return original.apply(this, arguments);
                };
                if (original.funcallname) proto.sendJump.funcallname = original.funcallname;
                proto.__localClaimPatched = true;
            }
        } catch (error) { /* 保持原逻辑 */ }

        // 微信礼包：不校验激活码，点击原“立即领取”按钮直接领取 8 号平台奖励。
        try {
            const proto = global.PfActCdKeyBasePanel && global.PfActCdKeyBasePanel.prototype;
            if (proto && typeof proto.onBtnGo === "function" && !proto.__localCdKeyPatched) {
                const original = proto.onBtnGo;
                proto.onBtnGo = function () {
                    const type = Number(this && this.sysType);
                    if (type === 8) {
                        const system = this.sys || pfSystem();
                        if (system && typeof system.sendPfActRewardGet === "function") {
                            if (platformRewardClaimed(8)) { tip("奖励已领取。"); return; }
                            try { system.sendPfActRewardGet(8); return; } catch (error) { tip("领取失败，请稍后再试。"); return; }
                        }
                    }
                    return original.apply(this, arguments);
                };
                if (original.funcallname) proto.onBtnGo.funcallname = original.funcallname;
                proto.__localCdKeyPatched = true;
            }
        } catch (error) { /* 保持原逻辑 */ }

        // 超级VIP：本地没有平台充值档位数据，保留原生皮肤与“前往充值”按钮文字，点击直接领 132；无平台数据时用本地配置渲染奖励。
        try {
            const ctor = global.PfActVipPanel;
            const proto = ctor && ctor.prototype;
            if (proto && !proto.__localVipPatched) {
                const originalUpdate = proto.updateView;
                ctor.canShow = function () { return true; };
                proto.updateView = function () {
                    let hasPlatformData = false;
                    try {
                        const platformData = global.iPfActivity && global.iPfActivity.pfVipData && global.iPfActivity.pfVipData.data;
                        hasPlatformData = !!(platformData && platformData.pc_big_recharge != null &&
                            platformData.items && String(platformData.items).trim().length > 0);
                    } catch (error) { /* 使用本地回退 */ }
                    if (hasPlatformData) {
                        try { return originalUpdate.apply(this, arguments); } catch (error) { /* 使用本地回退 */ }
                    }
                    try {
                        const conf = (global.iConf && global.iConf.PlatformRewardsConfig &&
                            (global.iConf.PlatformRewardsConfig[132] || global.iConf.PlatformRewardsConfig["132"])) || { rewards: [] };
                        if (this.moneyLab) this.moneyLab.text = "3000";
                        if (this.rechargeLab) {
                            this.rechargeLab.visible = true;
                            try { this.rechargeLab.text = "本地服无需充值，点击下方按钮直接领取超级会员礼包。"; } catch (error) { /* 忽略字体差异 */ }
                        }
                        if (this.addLab) this.addLab.visible = false;
                        if (this.desLab) {
                            try { this.desLab.text = "超级会员专属特权（本地直接领取）"; } catch (error) { /* 忽略字体差异 */ }
                        }
                        if (this.rewardList && global.eui && global.eui.ArrayCollection) {
                            const rewards = conf.rewards || [];
                            const collection = new global.eui.ArrayCollection(rewards);
                            if (this.rewardList.dataProvider && typeof this.rewardList.dataProvider.replaceAll === "function")
                                this.rewardList.dataProvider.replaceAll(rewards);
                            else this.rewardList.dataProvider = collection;
                            if (typeof this.rewardList.validateNow === "function") this.rewardList.validateNow();
                        }
                        if (this.rechargeBtn) this.rechargeBtn.visible = true;
                    } catch (error) { /* 保持原界面 */ }
                };
                proto.onRecharge = function () {
                    claimPlatform(132, "超级会员礼包");
                };
                proto.__localVipPatched = true;
            }
        } catch (error) { /* 保持原逻辑 */ }

        // 盒子福利“立即下载”等平台福利按钮：不跳转下载页，直接领取对应平台奖励。
        try {
            const proto = global.PfWelfareBasePanel && global.PfWelfareBasePanel.prototype;
            if (proto && !proto.__localWelfareBasePatched) {
                proto.onJump = function () {
                    const id = Number(this && this.id);
                    if (id) claimPlatform(id, "平台福利");
                };
                proto.onBtn = function () {
                    const id = Number(this && this.id);
                    if (id) claimPlatform(id, "平台福利");
                };
                proto.__localWelfareBasePatched = true;
            }
        } catch (error) { /* 保持原逻辑 */ }
        try {
            const tabProto = global.LdsBoxTabPanel && global.LdsBoxTabPanel.prototype;
            if (tabProto && typeof tabProto.onBtnJump === "function" && !tabProto.__localBoxPatched) {
                tabProto.onBtnJump = function () { claimPlatform(67, "盒子福利"); };
                tabProto.__localBoxPatched = true;
            }
        } catch (error) { /* 保持原逻辑 */ }
        try {
            const loginProto = global.LdsBoxLoginPanel && global.LdsBoxLoginPanel.prototype;
            if (loginProto && typeof loginProto.onBtnGet === "function" && !loginProto.__localBoxPatched) {
                loginProto.onBtnGet = function () { claimPlatform(67, "盒子福利"); };
                loginProto.__localBoxPatched = true;
            }
        } catch (error) { /* 保持原逻辑 */ }
        try {
            const dayProto = global.LdsBoxDayPanel && global.LdsBoxDayPanel.prototype;
            if (dayProto && typeof dayProto.onBtnGet === "function" && !dayProto.__localDayPatched) {
                dayProto.onBtnGet = function () { claimPlatform(70, "每日礼包"); };
                dayProto.__localDayPatched = true;
            }
        } catch (error) { /* 保持原逻辑 */ }
        // 盒子福利“等级礼包”条目原按钮在非大厅登录时会跳到盒子下载页；改为本地发送等级礼包领取请求。
        try {
            const proto = global.LdsBoxLvItem && global.LdsBoxLvItem.prototype;
            if (proto && typeof proto.onBtnGet === "function" && !proto.__localLdsLvPatched) {
                const original = proto.onBtnGet;
                proto.onBtnGet = function () {
                    const index = Number(this && this.data);
                    const conf = global.iConf && global.iConf.LdsLevelRewardsConfig &&
                        (global.iConf.LdsLevelRewardsConfig[index] || global.iConf.LdsLevelRewardsConfig[String(index)]);
                    if (!conf) return;
                    const actorLevel = global.Actor ? Number(global.Actor.level) || 0 : 0;
                    if (actorLevel < Number(conf.lv || 0)) { tip("等级不足，无法领取该等级礼包。"); return; }
                    const system = this.sys || pfSystem();
                    try {
                        if (system && system.ldsInfo && system.ldsInfo.lvMap &&
                            (system.ldsInfo.lvMap[index] || system.ldsInfo.lvMap[String(index)])) {
                            tip("该等级礼包已领取。");
                            return;
                        }
                    } catch (error) { /* 以服务端校验为准 */ }
                    try {
                        if (system && typeof system.sendLdsLvReward === "function") system.sendLdsLvReward(index);
                        else tip("等级礼包系统尚未就绪，请稍后再试。");
                    } catch (error) { tip("领取失败，请稍后再试。"); }
                };
                if (original.funcallname) proto.onBtnGet.funcallname = original.funcallname;
                proto.__localLdsLvPatched = true;
            }
        } catch (error) { /* 保持原逻辑 */ }
        // 兜底：任何遗漏的盒子/平台下载外链都不再离开页面，盒子下载链接改为领取盒子福利奖励（67）。
        try {
            const gf = global.GlobalFun;
            if (gf && typeof gf.sendOutUrl === "function" && !gf.__localDownloadOutPatched) {
                const original = gf.sendOutUrl;
                gf.sendOutUrl = function (url) {
                    const target = String(url || "");
                    if (/ldsgamecenter/i.test(target)) {
                        if (platformRewardClaimed(67)) tip("盒子福利奖励已领取。");
                        else claimPlatform(67, "盒子福利");
                        return;
                    }
                    if (/ludashi\.com|flashcenter|ffzww\.com/i.test(target) || /\.exe(\?|$)/i.test(target)) {
                        tip("本地服已取消外部下载跳转。");
                        return;
                    }
                    return original.apply(this, arguments);
                };
                gf.__localDownloadOutPatched = true;
            }
        } catch (error) { /* 保持原逻辑 */ }
    }
    patchNativePanels();
    if (!patchWelfareTabs()) {
        let welfareTabAttempts = 0;
        const welfareTabTimer = global.setInterval(function () {
            if (patchWelfareTabs() || ++welfareTabAttempts >= 120) global.clearInterval(welfareTabTimer);
        }, 500);
    }

    // ===== 原生福利中心上的“立即领取”（9377福利官）与白嫖好礼/平台奖励入口 =====
    const overlayStyle = node("style");
    overlayStyle.id = "local-native-overlay-style";
    overlayStyle.textContent = `
        .local-overlay-claim {
            position: fixed; display: none; z-index: 2147482000; box-sizing: border-box;
            min-width: 148px; height: 44px; padding: 0 26px; border: 2px solid #ffe19a;
            background: linear-gradient(180deg, #ffd768 0%, #f08d2e 42%, #a63d0e 100%);
            color: #fff8df; text-shadow: 0 1px 2px #5b1b00, 0 0 5px #5b1b00;
            font: 900 20px/40px "Microsoft YaHei", "SimHei", sans-serif; letter-spacing: 2px;
            box-shadow: 0 0 0 2px #74330d, 0 4px 12px #000c, inset 0 1px 0 #fff4c8;
            clip-path: polygon(7% 0, 93% 0, 100% 50%, 93% 100%, 7% 100%, 0 50%);
            cursor: pointer; white-space: nowrap;
        }
        .local-overlay-claim:hover { filter: brightness(1.08); }
        .local-overlay-welfare {
            position: fixed; display: none; z-index: 2147482000; gap: 10px;
            font: 700 15px/1 "Microsoft YaHei", sans-serif;
        }
        .local-overlay-welfare button {
            min-width: 126px; height: 40px; padding: 0 18px; box-sizing: border-box;
            border: 1px solid #d9b36c; border-radius: 4px;
            background: linear-gradient(180deg, #6c5640 0%, #3b2b1d 55%, #271b11 100%);
            color: #ffe2a0; text-shadow: 0 1px 2px #000;
            box-shadow: inset 0 1px 0 #d8b27a, 0 2px 7px #000a;
            cursor: pointer; letter-spacing: 1px;
        }
        .local-overlay-welfare button:hover { filter: brightness(1.15); }
    `;
    document.head.append(overlayStyle);
    const emptyClaimButton = node("button", "立即领取");
    emptyClaimButton.className = "local-overlay-claim";
    emptyClaimButton.type = "button";
    emptyClaimButton.title = "领取9377福利官礼包";
    emptyClaimButton.addEventListener("click", function () { claimPlatform(172, "9377福利官礼包"); });
    const welfareEntry = node("div");
    welfareEntry.className = "local-overlay-welfare";
    const welfareBaipiao = node("button", "白嫖好礼");
    welfareBaipiao.type = "button";
    welfareBaipiao.addEventListener("click", function () { openPanel("baipiaoGift"); });
    const welfareRewards = node("button", "平台奖励");
    welfareRewards.type = "button";
    welfareRewards.addEventListener("click", function () {
        if (typeof global.openLocalPlatformRewards === "function") global.openLocalPlatformRewards();
    });
    welfareEntry.append(welfareBaipiao, welfareRewards);
    document.body.append(emptyClaimButton, welfareEntry);

    function screenRectOf(obj) {
        try {
            const canvas = document.querySelector("#egretDiv canvas") || document.querySelector("canvas");
            const stage = global.egret && global.egret.MainContext && global.egret.MainContext.instance &&
                global.egret.MainContext.instance.stage;
            if (!canvas || !stage || !stage.stageWidth || !stage.stageHeight) return null;
            const c = canvas.getBoundingClientRect();
            const p0 = obj.localToGlobal(0, 0);
            const p1 = obj.localToGlobal(obj.width || 0, obj.height || 0);
            const sx = c.width / stage.stageWidth, sy = c.height / stage.stageHeight;
            const x0 = c.left + Math.min(p0.x, p1.x) * sx, x1 = c.left + Math.max(p0.x, p1.x) * sx;
            const y0 = c.top + Math.min(p0.y, p1.y) * sy, y1 = c.top + Math.max(p0.y, p1.y) * sy;
            if (![x0, y0, x1, y1].every(Number.isFinite) || x1 - x0 < 20 || y1 - y0 < 20) return null;
            return { left: x0, top: y0, right: x1, bottom: y1, width: x1 - x0, height: y1 - y0 };
        } catch (error) { return null; }
    }

    function hideOverlays() {
        emptyClaimButton.style.display = "none";
        welfareEntry.style.display = "none";
    }

    function findNativeOverlayTargets() {
        const stage = global.egret && global.egret.MainContext && global.egret.MainContext.instance &&
            global.egret.MainContext.instance.stage;
        if (!stage) return { content: null, empty: null };
        const ctors = {
            cdkey: global.PfActCdKeyPanel,
            vip: global.PfActVipPanel,
            empty: global.PfActEmptyPanel,
            attr: global.PfActAttrPanel
        };
        let content = null, emptyPanel = null;
        const visit = (obj, depth) => {
            if (!obj || depth > 60 || (content && emptyPanel)) return;
            if (obj.visible === false) return;
            try {
                if (ctors.empty && obj instanceof ctors.empty) {
                    emptyPanel = obj;
                    if (!content) content = obj;
                    return;
                }
                if (!content) {
                    if (ctors.cdkey && obj instanceof ctors.cdkey) content = obj;
                    else if (ctors.vip && obj instanceof ctors.vip) content = obj;
                    else if (ctors.attr && obj instanceof ctors.attr && [9, 10].includes(Number(obj.type))) content = obj;
                }
            } catch (error) { /* 忽略非组件对象 */ }
            const kids = obj.$children;
            if (kids) for (let i = 0; i < kids.length; i++) {
                visit(kids[i], depth + 1);
                if (content && emptyPanel) return;
            }
        };
        visit(stage, 0);
        return { content, empty: emptyPanel };
    }

    function updateNativeOverlays() {
        if (document.hidden || !document.body) { hideOverlays(); return; }
        if (panel) { hideOverlays(); return; }
        const targets = findNativeOverlayTargets();
        const content = targets.content && screenRectOf(targets.content);
        const empty = targets.empty && screenRectOf(targets.empty);
        // 9377福利官页无原生按钮：在右侧放置“立即领取”（领取172号福利官礼包）。
        if (empty && !platformRewardClaimed(172)) {
            const width = 156, height = 46;
            const x = Math.min(global.innerWidth - width - 8, Math.max(8, empty.left + empty.width * 0.68 - width / 2));
            const y = Math.min(global.innerHeight - height - 8, Math.max(8, empty.top + empty.height * 0.72 - height / 2));
            emptyClaimButton.style.left = Math.round(x) + "px";
            emptyClaimButton.style.top = Math.round(y) + "px";
            emptyClaimButton.style.display = "block";
        } else {
            emptyClaimButton.style.display = "none";
        }
        // 福利中心（558）：把白嫖好礼/平台奖励入口放在原生窗口内容区右下角。
        if (content) {
            const totalW = 126 * 2 + 10, height = 40;
            const x = Math.min(global.innerWidth - totalW - 10, Math.max(8, content.right - totalW - 16));
            const y = Math.min(global.innerHeight - height - 10, Math.max(8, content.bottom - height - 14));
            welfareEntry.style.left = Math.round(x) + "px";
            welfareEntry.style.top = Math.round(y) + "px";
            welfareEntry.style.display = "flex";
        } else {
            welfareEntry.style.display = "none";
        }
    }
    global.setInterval(updateNativeOverlays, 450);
    global.addEventListener("pagehide", function () {
        hideOverlays();
        emptyClaimButton.remove();
        welfareEntry.remove();
        overlayStyle.remove();
    }, { once: true });

    global.openLocalNativeWindow = openNativeWindow;

    // 本地跨服频道可直接发言：本地没有独立跨服网关，放行跨服面板开关并保持输入框/发送按钮可用。
    const chatService = global.ChatServicePanel && global.ChatServicePanel.prototype;
    if (chatService) {
        const openCheckChatService = chatService.openCheck;
        chatService.openCheck = function () {
            try {
                const chat = global.Chat && global.Chat.ins ? global.Chat.ins() : null;
                if (chat && chat.mainUiChannelSelState) chat.mainUiChannelSelState[10] = true;
            } catch (error) { /* 忽略频道状态修复异常 */ }
            return true;
        };
        if (typeof openCheckChatService === "function" && openCheckChatService.funcallname)
            chatService.openCheck.funcallname = openCheckChatService.funcallname;
    }
    if (chatService && typeof chatService.open === "function") {
        const openChatService = chatService.open;
        chatService.open = function () {
            const result = openChatService.apply(this, arguments);
            try {
                if (this.hideGrp) this.hideGrp.visible = true;
                if (this.tipLab) this.tipLab.visible = false;
                const input = this.eChatInput;
                if (input) {
                    input.enabled = true;
                    input.touchEnabled = true;
                    input.touchChildren = true;
                    input.visible = true;
                    input.prompt = "输入跨服消息发送";
                }
                if (this.eSendBtn) {
                    this.eSendBtn.enabled = true;
                    this.eSendBtn.visible = true;
                }
            } catch (error) { /* 保留原生面板，异常不影响打开 */ }
            return result;
        };
        if (openChatService.funcallname) chatService.open.funcallname = openChatService.funcallname;
    }

    // 本地创建行会免消耗：原生 GuildBuildPanel 会检查创建道具300003，本地规则放行该消耗（服务端亦不扣除）。
    const bagPrototype = global.UserBag && global.UserBag.prototype;
    if (bagPrototype && typeof bagPrototype.isConsumeEnough === "function") {
        const originalConsumeCheck = bagPrototype.isConsumeEnough;
        bagPrototype.isConsumeEnough = function (cost) {
            try {
                if (cost && Number(cost.id) === 300003) return true;
            } catch (error) { /* 其他消耗沿用原检查 */ }
            return originalConsumeCheck.apply(this, arguments);
        };
    }

    // 岁典夺宝（副本30000）本地适配：
    // 1. 进入前向只读诊断接口确认 ReliveSysFbBase.openTime，非开放时段显示可读提示且不发送进入协议；
    // 2. 副本内按 ReliveSysFbBase.fbTime 显示剩余时间 HUD；关窗/到时限只更新 HUD 文案，
    //    强制移回盟重省后再显示一次“开放时段已结束/副本时间已到，已返回盟重省”，不占用同一提示。
    const reliveFbId = 30000;
    const reliveState = {
        fbTimeSeconds: 1800,
        windowText: "",
        sentAt: 0,
        enterWall: 0,
        deadline: 0,
        pending: false,
        pendingSince: 0,
        requestSeq: 0,
        lastStatusCheck: 0,
        noticeShownFor: 0,
        windowClosed: false,
        expiredHint: false,
        wasInMap: false,
        hud: null
    };

    function reliveInMap() {
        try {
            const map = global.GameMap;
            return !!map && Number(map.fubenID) === reliveFbId && Number(map.mapID) === reliveFbId;
        } catch (error) { return false; }
    }

    async function fetchReliveStatus() {
        const response = await global.fetch("/api/relive-sys-fb/status", { cache: "no-store" });
        if (!response || !response.ok) throw new Error("status=" + (response && response.status));
        return response.json();
    }

    function applyReliveStatus(status) {
        if (!status) return;
        if (typeof status.fbTimeSeconds === "number" && status.fbTimeSeconds > 0)
            reliveState.fbTimeSeconds = status.fbTimeSeconds;
        if (typeof status.window === "string" && status.window) reliveState.windowText = status.window;
    }

    function sendReliveEnter(proto, fbId, sceneId, condIndex) {
        const bytes = proto.getBytes(68);
        bytes.writeInts(Number(fbId), Number(sceneId), 0, Number(condIndex) || 1);
        bytes.writeDouble(0);
        bytes.writeInts(0, 0, 0, 0);
        proto.sendToServer(bytes);
        reliveState.sentAt = Date.now();
    }

    function reliveHud() {
        if (reliveState.hud && reliveState.hud.isConnected) return reliveState.hud;
        const el = node("div");
        el.id = "local-relive-hud";
        el.setAttribute("role", "status");
        el.style.cssText = "position:fixed;top:12px;left:50%;transform:translateX(-50%);z-index:2147482500;"
            + "padding:8px 16px;background:rgba(24,16,8,.86);color:#ffd77a;border:1px solid #b98d4c;"
            + "border-radius:4px;font:14px/1.5 Arial,'Microsoft YaHei',sans-serif;pointer-events:none;"
            + "white-space:nowrap;";
        document.body.append(el);
        reliveState.hud = el;
        return el;
    }

    function reliveClock(seconds) {
        const value = Math.max(0, Math.floor(seconds));
        const minutes = Math.floor(value / 60);
        const rest = value % 60;
        return (minutes < 10 ? "0" : "") + minutes + ":" + (rest < 10 ? "0" : "") + rest;
    }

    function reliveSettled(message) {
        // 同一场副本只提示一次结算/结束提示，随下一次进入重置。
        if (reliveState.noticeShownFor === reliveState.enterWall) return;
        reliveState.noticeShownFor = reliveState.enterWall;
        try {
            if (typeof global.showLocalMessage === "function") global.showLocalMessage(message);
        } catch (error) { /* 提示异常不影响离场 */ }
    }

    function updateReliveHud() {
        const inMap = reliveInMap();
        if (inMap !== reliveState.wasInMap) {
            reliveState.wasInMap = inMap;
            if (inMap) {
                // 服务端在提交入场时记录进入时刻；客户端用发包时刻估计，误差在 1 秒内。
                reliveState.enterWall = reliveState.sentAt || Date.now();
                reliveState.deadline = reliveState.enterWall + Math.max(1, reliveState.fbTimeSeconds) * 1000;
                reliveState.lastStatusCheck = 0;
                reliveState.noticeShownFor = 0;
                reliveState.windowClosed = false;
                reliveState.expiredHint = false;
            } else {
                // 被服务端时限/关窗强制移回盟重省时给出一次结算提示；玩家主动离场不提示。
                // 副本内关窗/到期只更新 HUD 文案，不提前占用同场唯一结算提示，离场后才显示“已返回盟重省”。
                const remaining = reliveState.deadline ? reliveState.deadline - Date.now() : Number.POSITIVE_INFINITY;
                const leavingRelive = reliveState.enterWall > 0;
                const closedBeforeLeave = reliveState.windowClosed;
                const expiredBeforeLeave = reliveState.expiredHint;
                if (leavingRelive && closedBeforeLeave) {
                    reliveSettled("岁典夺宝开放时段已结束，已返回盟重省。");
                } else if (leavingRelive && (remaining <= 1500 || expiredBeforeLeave)) {
                    reliveSettled("岁典夺宝副本时间已到，已返回盟重省。");
                } else if (leavingRelive) {
                    // 服务端可能早于客户端轮询强制移出副本：离场后复核一次开放窗口再提示。
                    const enterWall = reliveState.enterWall;
                    fetchReliveStatus().then(function (status) {
                        if (reliveState.enterWall !== enterWall || reliveInMap()) return;
                        if (status && status.isOpen === false)
                            reliveSettled("岁典夺宝开放时段已结束，已返回盟重省。");
                    }).catch(function () { /* 状态查询失败不影响离场 */ });
                }
                reliveState.sentAt = 0;
                reliveState.deadline = 0;
                reliveState.windowClosed = false;
                reliveState.expiredHint = false;
                if (reliveState.hud) { reliveState.hud.remove(); reliveState.hud = null; }
                return;
            }
        }
        if (!inMap) return;
        const now = Date.now();
        // 副本内每 2 秒向只读状态接口确认开放窗口，使测试用覆盖时刻与客户端提示保持一致。
        if (now - reliveState.lastStatusCheck >= 2000) {
            reliveState.lastStatusCheck = now;
            const enterWall = reliveState.enterWall;
            fetchReliveStatus().then(function (status) {
                if (reliveState.enterWall !== enterWall || !reliveInMap()) return;
                applyReliveStatus(status);
                if (status && status.isOpen === false) {
                    // 只标记关窗并刷新 HUD 文案；离场结算提示由离开地图分支统一给出一次。
                    reliveState.windowClosed = true;
                }
            }).catch(function () { /* 状态查询失败时继续按 fbTime 倒计时 */ });
        }
        const remaining = Math.max(0, Math.ceil((reliveState.deadline - now) / 1000));
        const hud = reliveHud();
        if (reliveState.windowClosed) {
            hud.textContent = remaining <= 0
                ? "岁典夺宝时间已到，正在返回盟重省…"
                : "岁典夺宝开放时段已结束，即将返回盟重省…";
        } else if (remaining <= 0) {
            reliveState.expiredHint = true;
            hud.textContent = "岁典夺宝时间已到，正在返回盟重省…";
        } else {
            hud.textContent = "岁典夺宝剩余 " + reliveClock(remaining)
                + (reliveState.windowText ? "（开放时段 " + reliveState.windowText + "）" : "");
        }
    }

    global.setInterval(updateReliveHud, 500);

    // 本地服务端 MapEntryHelper 已为 30000 放行条件组并在 ValidateEntry 校验开放窗口；
    // 客户端原生岁典夺宝面板（OSATarget36Panel3/NavBackEarthFbView）仍读取 4 大陆条件，
    // 本地测试账号不满足时原生“进入”按钮会被 getPassCondIndex(30000)===0 拦截，这里统一放行 30000 条件索引。
    // iFnc 短名可能在本脚本执行后才由客户端系统初始化注册，因此延迟重试并保证幂等包装。
    function ensureRelivePassCondWrapped() {
        try {
            const info = global.iFnc;
            if (!info || typeof info.getPassCondIndex !== "function" || info.__localRelivePassWrapped) return false;
            const originalGetPassCondIndex = info.getPassCondIndex;
            info.getPassCondIndex = function (sceneId) {
                if (Number(sceneId) === reliveFbId) return 1;
                return originalGetPassCondIndex.apply(this, arguments);
            };
            info.__localRelivePassWrapped = true;
            return true;
        } catch (error) { return false; }
    }
    if (!ensureRelivePassCondWrapped()) {
        let passWrapAttempts = 0;
        const passWrapTimer = global.setInterval(function () {
            passWrapAttempts += 1;
            if (ensureRelivePassCondWrapped() || passWrapAttempts >= 300) global.clearInterval(passWrapTimer);
        }, 100);
    }

    // 岁典夺宝（副本30000）本地放行：跳过客户端ScenesConfig条件组，直接发送进入副本协议，由服务端本地入口校验承载。
    const enterFbProto = global.UserFb && global.UserFb.prototype;
    if (enterFbProto && typeof enterFbProto.sendEnterFb === "function") {
        const originalEnterFb = enterFbProto.sendEnterFb;
        enterFbProto.sendEnterFb = function (fbId, sceneId, condIndex) {
            if (Number(fbId) === reliveFbId && Number(sceneId) === reliveFbId) {
                ensureRelivePassCondWrapped();
                const proto = this;
                const now = Date.now();
                if (reliveState.pending && now - reliveState.pendingSince < 5000) return;
                const seq = ++reliveState.requestSeq;
                reliveState.pending = true;
                reliveState.pendingSince = now;
                fetchReliveStatus().then(function (status) {
                    if (seq !== reliveState.requestSeq) return;
                    reliveState.pending = false;
                    applyReliveStatus(status);
                    if (status && status.isOpen === false) {
                        global.showLocalMessage("岁典夺宝仅在 "
                            + (status.window || reliveState.windowText || "16:00-16:30、21:00-21:30")
                            + " 开放，当前不在开放时段。");
                        return;
                    }
                    try { sendReliveEnter(proto, fbId, sceneId, condIndex); }
                    catch (error) { originalEnterFb.call(proto, fbId, sceneId, condIndex); }
                }).catch(function () {
                    if (seq !== reliveState.requestSeq) return;
                    reliveState.pending = false;
                    // 状态接口不可用时保留原进入路径，由服务端继续校验开放时段。
                    try { sendReliveEnter(proto, fbId, sceneId, condIndex); }
                    catch (error) { originalEnterFb.call(proto, fbId, sceneId, condIndex); }
                });
                return;
            }
            return originalEnterFb.apply(this, arguments);
        };
    }

    global.openLocalPlatformActivity = openPanel;
    global.localEventsAdapterReady = true;
})(window);
