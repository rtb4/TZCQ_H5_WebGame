(function (global) {
    "use strict";
    if (global.localServerStage !== 2 || global.location.pathname !== "/game") return;
    const Prototype = global.PfActAttrSystem && global.PfActAttrSystem.prototype;
    if (!Prototype || typeof Prototype.postPfActRewardInfo !== "function" ||
        typeof Prototype.sendPfActRewardGet !== "function") {
        throw new Error("本地平台奖励适配与固定客户端不匹配");
    }
    const subscribers = new Set();
    const levelSubscribers = new Set();
    const original = Prototype.postPfActRewardInfo;
    let panel = null;
    /// <summary>本服平台奖励与活动礼包：9001..9003为原有三档，9004..9009为点击即领的本地活动礼包，各领一次。</summary>
    const localRewards = [
        { id: 9001, type: 1, count: 1, level: 10000, desc: "10000级可领：1亿灵符", rewards: [{ id: 33, type: 0, count: 100000000 }] },
        { id: 9002, type: 1, count: 1, level: 10000, desc: "10000级可领：50亿元宝", rewards: [{ id: 1, type: 0, count: 5000000000 }] },
        { id: 9003, type: 1, count: 1, level: 300, desc: "300级可领：100万非流通灵符、1亿元宝、绑定黄金×1000",
            rewards: [{ id: 33, type: 0, count: 1000000 }, { id: 1, type: 0, count: 100000000 }, { id: 270092, type: 1, count: 1000 }] },
        { id: 9004, type: 1, count: 1, level: 0, desc: "欢庆周年本地礼包：灵符×88888、元宝×8888888", rewards: [{ id: 33, type: 0, count: 88888 }, { id: 1, type: 0, count: 8888888 }] },
        { id: 9005, type: 1, count: 1, level: 0, desc: "天选之人本地礼包：灵符×66666、元宝×6666666", rewards: [{ id: 33, type: 0, count: 66666 }, { id: 1, type: 0, count: 6666666 }] },
        { id: 9006, type: 1, count: 1, level: 0, desc: "开服活动本地礼包：灵符×58888、元宝×5888888", rewards: [{ id: 33, type: 0, count: 58888 }, { id: 1, type: 0, count: 5888888 }] },
        { id: 9007, type: 1, count: 1, level: 0, desc: "白嫖好礼本地礼包：灵符×38888、元宝×3888888", rewards: [{ id: 33, type: 0, count: 38888 }, { id: 1, type: 0, count: 3888888 }] },
        { id: 9008, type: 1, count: 1, level: 0, desc: "今日活动本地礼包：灵符×28888、元宝×2888888", rewards: [{ id: 33, type: 0, count: 28888 }, { id: 1, type: 0, count: 2888888 }] },
        { id: 9009, type: 1, count: 1, level: 0, desc: "开服活动冠名礼包：灵符×18888、元宝×1888888", rewards: [{ id: 33, type: 0, count: 18888 }, { id: 1, type: 0, count: 1888888 }] }
    ];

    /// <summary>保留原生平台状态解码与post事件，随后通知当前打开的本地面板。</summary>
    /// <param name="packet">原生S33/15正文。</param><returns>原函数的返回值。</returns>
    Prototype.postPfActRewardInfo = function (packet) {
        const position = packet.position;
        const claimedId = packet.readInt();
        packet.position = position;
        const table = global.iConf && global.iConf.PlatformRewardsConfig;
        const entry = table && table[claimedId];
        const local = localRewards.find(item => item.id === claimedId);
        // 原生结果弹窗只读取rewards；本地目录编号不存在于原配置时临时注入并在结束后删除。
        const hadEntry = entry !== undefined;
        if (table && local)
            table[claimedId] = Object.assign({}, entry || { id: claimedId, type: 1, count: 1 }, { rewards: local.rewards, desc: local.desc });
        let result;
        try { result = original.call(this, packet); }
        finally {
            if (table && local) {
                if (hadEntry) table[claimedId] = entry;
                else delete table[claimedId];
            }
        }
        for (const subscriber of subscribers) subscriber();
        return result;
    };
    global.localPlatformRewardList = localRewards;
    const actor = global.Actor && global.Actor.prototype;
    const messageCenter = global.MessageCenter;
    if (!actor || !messageCenter || typeof messageCenter.addListener !== "function")
        throw new Error("平台奖励等级订阅与固定客户端不匹配");
    const levelBridge = {};
    /// <summary>收到原生等级事件后刷新平台奖励自身状态，不改写Actor原型。</summary>
    function notifyLevelSubscribers() {
        for (const subscriber of levelSubscribers) subscriber();
    }
    for (const method of ["postLevelChange", "postExtraLv"]) {
        const source = actor[method];
        if (typeof source !== "function" || !source.funcallname)
            throw new Error("平台奖励等级事件元数据缺失：" + method);
        // 直接订阅原生事件，避免替换方法后破坏其它界面的observe注册。
        messageCenter.addListener(source, notifyLevelSubscribers, levelBridge);
    }

    /// <summary>创建纯文本DOM节点，配置说明与道具名不进入HTML解析。</summary>
    /// <param name="tag">标签名。</param><param name="text">可选显示文本。</param><returns>新节点。</returns>
    function node(tag, text) {
        const element = document.createElement(tag);
        if (text !== undefined) element.textContent = text;
        return element;
    }

    /// <summary>选择本角色当前个人开放日适用的奖励档，沿用原生末档回退。</summary>
    /// <param name="entry">平台奖励配置。</param><param name="system">原生奖励系统。</param>
    /// <returns>当前配置奖励数组。</returns>
    function rewards(entry, system) {
        return entry.rewards2 ? system.getChangeRewards(entry.id) : entry.rewards || [];
    }

    /// <summary>从固定物品、货币配置构造可查看的奖励明细。</summary>
    /// <param name="reward">配置奖励。</param><returns>道具名或准确编号及数量。</returns>
    function rewardText(reward) {
        const table = reward.type === 0 ? global.iConf.MoneyConfig : global.iConf.ItemConfig;
        const entry = table && table[reward.id];
        return (entry && entry.name || (reward.type === 0 ? "货币" : "道具") + reward.id) + " × " + reward.count;
    }

    /// <summary>读取权威状态中的领取次数，原生状态未初始化时不开放按钮。</summary>
    /// <param name="system">平台系统。</param><param name="id">配置号。</param><returns>次数或null。</returns>
    function count(system, id) {
        const state = system.pfRewardArr[id];
        return state ? Number(state.count) : null;
    }

    /// <summary>打开完整目录，订阅服务端状态直到关闭，逐项请求通过原生发送方法。</summary>
    function openRewards() {
        if (panel) {
            panel.dialog.focus();
            return;
        }
        const system = global.PfActAttrSystem.ins();
        const entries = localRewards.slice();
        if (!entries.length) return;
        const host = node("div");
        const root = host.attachShadow({ mode: "open" });
        const style = node("style");
        style.textContent = `
            :host{position:fixed;inset:0;z-index:2147483000;font:14px Arial,"Microsoft YaHei",sans-serif;color:#202528}
            *{box-sizing:border-box;letter-spacing:0}button,input,select{font:inherit}
            .shade{position:absolute;inset:0;background:#0008}
            .dialog{position:absolute;inset:5vh max(12px,calc((100vw - 960px)/2));background:#f5f7f7;border:1px solid #818a8e;
                display:flex;flex-direction:column;overflow:hidden;outline:none}
            header{display:flex;align-items:center;gap:12px;padding:14px 18px;background:#fff;border-bottom:1px solid #c8cfd1}
            h2{font-size:18px;margin:0;flex:1}button{border:1px solid #99a6a9;background:#fff;cursor:pointer;padding:7px 12px;border-radius:4px}
            button:disabled{cursor:default;opacity:.5}button:focus-visible,input:focus-visible,select:focus-visible{outline:2px solid #007e75}
            .close{width:34px;height:34px;padding:0;font-size:22px}.tools{display:flex;flex-wrap:wrap;gap:8px;padding:12px 18px}
            input{min-width:120px;flex:1;padding:8px;border:1px solid #99a6a9}select{padding:7px;border:1px solid #99a6a9}
            .status{padding:0 18px 10px;color:#475a60;font-size:13px}.rows{overflow:auto;overscroll-behavior:contain;flex:1;padding:0 18px 18px}
            article{display:grid;grid-template-columns:minmax(0,1fr) 112px;gap:12px;border-top:1px solid #d2d9db;padding:12px 0;align-items:center}
            .name{font-weight:bold;overflow-wrap:anywhere}.detail{margin-top:6px;color:#45545a;line-height:1.65;overflow-wrap:anywhere}
            .action{display:flex;flex-direction:column;gap:6px;text-align:center;font-size:12px}.action button{background:#087f75;color:#fff;border-color:#087f75}
            @media(max-width:540px){.dialog{inset:12px}.tools,header{padding:10px}.rows{padding:0 10px 10px}.status{padding:0 10px 10px}
                article{grid-template-columns:minmax(0,1fr) 88px;gap:8px}.action button{padding:8px 4px}}
        `;
        root.append(style);
        const shade = node("div");
        shade.className = "shade";
        const dialog = node("section");
        dialog.className = "dialog";
        dialog.tabIndex = -1;
        dialog.setAttribute("role", "dialog");
        dialog.setAttribute("aria-modal", "true");
        dialog.setAttribute("aria-label", "平台奖励");
        const header = node("header");
        header.append(node("h2", "平台奖励"));
        const close = node("button", "×");
        close.className = "close";
        close.title = "关闭";
        close.setAttribute("aria-label", "关闭");
        header.append(close);
        const tools = node("div");
        tools.className = "tools";
        const filter = node("select");
        filter.setAttribute("aria-label", "领取状态");
        for (const [value, label] of [["all", "全部"], ["available", "可领取"], ["claimed", "已领取"]]) {
            const option = node("option", label);
            option.value = value;
            filter.append(option);
        }
        const search = node("input");
        search.type = "search";
        search.placeholder = "搜索编号、说明或奖励";
        search.setAttribute("aria-label", "搜索奖励");
        tools.append(filter, search);
        const status = node("div");
        status.className = "status";
        status.setAttribute("role", "status");
        const rows = node("div");
        rows.className = "rows";
        dialog.append(header, tools, status, rows);
        root.append(shade, dialog);
        const previousFocus = document.activeElement;
        let pending = 0;
        let pendingTimer = 0;

        /// <summary>根据全量状态重建筛选列表；点击只提交一项，等待服务端后才恢复操作。</summary>
        function render() {
            // Actor.level来自0/1、0/7的最终显示等级；不再重复叠加extraLevel。
            const actorLevel = Number(global.Actor.level || 0);
            const query = search.value.trim().toLowerCase();
            let visible = 0;
            const scroll = rows.scrollTop;
            rows.replaceChildren();
            for (const entry of entries) {
                const used = count(system, entry.id);
                // 每项按自身等级门槛判定，300级礼包不再等待10000级。
                const ready = actorLevel >= (entry.level || 0);
                const detail = rewards(entry, system).map(rewardText).join("；");
                const title = entry.desc || "平台奖励 " + entry.id;
                const available = ready && used !== null && used < entry.count && entry.count > 0 && detail.length > 0;
                if (filter.value === "available" && !available ||
                    filter.value === "claimed" && !(used > 0) ||
                    query && !(entry.id + " " + title + " " + detail).toLowerCase().includes(query)) continue;
                visible++;
                const article = node("article");
                const content = node("div");
                const name = node("div", "#" + entry.id + " " + title);
                name.className = "name";
                const description = node("div", detail || "无可领取奖励");
                description.className = "detail";
                content.append(name, description);
                const action = node("div");
                action.className = "action";
                action.append(node("span", used === null ? "状态同步中" : "已领 " + used + " / " + entry.count));
                const claim = node("button", pending === entry.id ? "请求中…" : used >= entry.count && entry.count > 0 ? "已领取" : "领取");
                claim.disabled = !available || pending !== 0;
                claim.addEventListener("click", function () {
                    if (pending) return;
                    pending = entry.id;
                    render();
                    // 请求失败时原生错误提示保留，超时解除按钮并允许玩家手动重试。
                    pendingTimer = global.setTimeout(function () { pending = 0; render(); }, 6000);
                    try { system.sendPfActRewardGet(entry.id); }
                    catch (error) {
                        global.clearTimeout(pendingTimer);
                        pending = 0;
                        render();
                        throw error;
                    }
                });
                action.append(claim);
                article.append(content, action);
                rows.append(article);
            }
            rows.scrollTop = scroll;
            // 等级不足只影响对应项，状态栏给出统一提示。
            const allReady = entries.every(entry => actorLevel >= (entry.level || 0));
            status.textContent = visible + " / " + entries.length + " 项" + (allReady ? "" : " · 等级不足项不可领取");
        }

        /// <summary>成功同步后解除请求占用，并显示权威领取次数。</summary>
        function onState() {
            global.clearTimeout(pendingTimer);
            pending = 0;
            render();
        }

        /// <summary>关闭后清除订阅、计时器与窗口键盘事件，恢复原先焦点。</summary>
        function dismiss() {
            subscribers.delete(onState);
            levelSubscribers.delete(render);
            global.clearTimeout(pendingTimer);
            document.removeEventListener("keydown", onKey, true);
            host.remove();
            panel = null;
            if (previousFocus && typeof previousFocus.focus === "function") previousFocus.focus();
        }

        /// <summary>保持弹窗键盘焦点并支持Escape关闭，阻止按键传入场景。</summary>
        /// <param name="event">文档键盘事件。</param>
        function onKey(event) {
            if (event.key === "Escape") { event.preventDefault(); dismiss(); }
            if (event.key === "Tab") {
                const stops = [...dialog.querySelectorAll("button,input,select")].filter(element => !element.disabled);
                const current = root.activeElement;
                const index = stops.indexOf(current);
                if (event.shiftKey && index <= 0) { event.preventDefault(); stops[stops.length - 1].focus(); }
                else if (!event.shiftKey && (index < 0 || index === stops.length - 1)) { event.preventDefault(); stops[0].focus(); }
            }
            event.stopPropagation();
        }
        close.addEventListener("click", dismiss);
        shade.addEventListener("click", dismiss);
        filter.addEventListener("change", render);
        search.addEventListener("input", render);
        document.addEventListener("keydown", onKey, true);
        subscribers.add(onState);
        levelSubscribers.add(render);
        document.body.append(host);
        panel = { dialog, dismiss };
        render();
        dialog.focus();
    }

    /// <summary>平台奖励入口已移入原生福利中心；保留全局打开函数与退出清理，不再创建右下角浮动按钮。</summary>
    global.addEventListener("pagehide", function () {
        if (panel) panel.dismiss();
    }, { once: true });
    global.openLocalPlatformRewards = openRewards;
    global.localPlatformRewardsAdapterReady = true;
})(window);
