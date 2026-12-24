"use strict";

/// <summary>顺序载入游戏库，加载失败立即保留具体错误。</summary>
function loadGameScript(url) {
    return new Promise((resolve, reject) => {
        const script = document.createElement("script");
        script.src = url;
        script.onload = resolve;
        script.onerror = () => reject(new Error("缺少或无法加载资源：" + url));
        document.head.appendChild(script);
    });
}

/// <summary>构造固定快照的本地启动参数，不携带平台 Cookie 或原服凭据。</summary>
async function bootGame() {
    const loginText = sessionStorage.getItem("webgame.login");
    const login = loginText ? JSON.parse(loginText) : null;
    if (!login || new Date(login.expiresAt).getTime() <= Date.now()) {
        sessionStorage.removeItem("webgame.login");
        location.replace("/");
        return;
    }
    const response = await fetch("/api/client-settings", { cache: "no-store" });
    if (!response.ok) throw new Error("服务尚未就绪");
    const settings = await response.json();
    // LocationProperty 不会通用解码参数；hosts/res 必须保留完整原始 URL。
    // 带 loadurl 避免客户端内网测试接口；HTTP GameSocket 会减去 2000。
    const params = {
        user: login.account, pwd: login.ticket, srvid: settings.serverId, serverid: settings.serverId,
        srvaddr: location.hostname, srvport: settings.port + 2000,
        hosts: location.origin + "/h32/", res: location.origin + "/h32/",
        v: settings.version, loadurl: location.origin + "/",
        pf: "local", pfid: "0", appid: "local", isH5Login: 1,
        gameConfigUrl: location.origin + "/api/platform-config",
        // 原客户端据 ispc 与设备类型选择 PC 布局、缩放及键鼠入口。
        noRecharge: 1, isHideDelRole: 1, ispc: 1, roleCount: 0, accountRoleNum: 2,
        city: "", province: "", logurl: "", serverName: encodeURIComponent(settings.serverName)
    };
    window.paraUrl = location.origin + "/game?" +
        Object.entries(params).map(([key, value]) => key + "=" + value).join("&");
    window.serverName = settings.serverName;
    window.localServerStage = 2;
    // 由服务端本次成功载入的副本场景组合生成，客户端不再另存演示地图白名单。
    window.localMapCatalog = settings.maps;
    window.localCombatSkillIds = settings.combatSkills;
    // 原0/23供个人成长日使用；攻城、行会、赛季按同一份服务端规则读取配置开服日。
    window.localServerCalendarRules = settings.serverCalendarRules;
    window.loginType = 0;
    window.private_list = [];
    // 版本号来自导入快照，本地 SDK 的 getClientVersion 也读取同一值。
    const version = settings.version;
    window.localClientVersion = version;
    const manifest = await fetch("/h32/" + version + "/" + version + ".json");
    // 版本表缺失说明快照与资源目录不一致，保留明确启动错误。
    if (!manifest.ok) throw new Error("缺少客户端资源表：/h32/" + version + "/" + version + ".json");
    window.verData = await manifest.json();
    const root = "/h32/";
    await loadGameScript(root + (window.verData["lib.min.js"] || 0) + "/lib.min.js");
    await loadGameScript(root + (window.verData["thm.min.js"] || 0) + "/thm.min.js");
    await loadGameScript(root + (window.verData["main.min.js"] || 0) + "/main.min.js");
    await loadGameScript("/local/one-shot-timer.js");
    await loadGameScript("/local/client-adapter.js");
    if (!window.localClientAdapterReady) throw new Error("本地客户端适配未完成，请查看浏览器错误");
    await loadGameScript("/local/autoplay-adapter.js");
    if (!window.localAutoPlayAdapterReady) throw new Error("本地挂机适配未完成，请查看浏览器错误");
    await loadGameScript("/local/boss-map-adapter.js");
    if (!window.localBossMapAdapterReady) throw new Error("本地BOSS地图适配未完成，请查看浏览器错误");
    await loadGameScript("/local/platform-rewards-adapter.js");
    if (!window.localPlatformRewardsAdapterReady) throw new Error("本地平台奖励适配未完成，请查看浏览器错误");
    await loadGameScript("/local/local-events-adapter.js");
    if (!window.localEventsAdapterReady) throw new Error("本地活动入口适配未完成，请查看浏览器错误");
    await loadGameScript("/local/stronger-adapter.js");
    if (!window.localStrongerAdapterReady) throw new Error("本地变强攻略适配未完成，请查看浏览器错误");
    await loadGameScript("/local/stronger-world-adapter.js");
    if (!window.localStrongerWorldAdapterReady) throw new Error("本地打宝地图适配未完成，请查看浏览器错误");
    await loadGameScript("/local/ascension-road-adapter.js");
    if (!window.localAscensionRoadAdapterReady) throw new Error("本地飞升之路适配未完成，请查看浏览器错误");
    await loadGameScript("/local/calendar-adapter.js");
    if (!window.localCalendarAdapterReady) throw new Error("本地日历适配未完成，请查看浏览器错误");
    await loadGameScript("/local/astrolabe-adapter.js");
    if (!window.localAstrolabeAdapterReady) throw new Error("本地星盘适配未完成，请查看浏览器错误");
    await loadGameScript("/local/recharge-adapter.js");
    if (!window.localRechargeAdapterReady) throw new Error("本地抵扣适配未完成，请查看浏览器错误");
    // 红包入口的战力抽奖沿本服职业攻击上限判断，并同步原生页面展示。
    await loadGameScript("/local/redpacket-activities-adapter.js");
    if (!window.localRedPacketActivitiesAdapterReady) throw new Error("本地红包活动适配未完成，请查看浏览器错误");
    // 独立横扫效果沿原生Buff染色和技能表现显示，不改固定主包与采集配置。
    await loadGameScript("/local/strength-sweep-adapter.js");
    if (!window.localStrengthSweepAdapterReady) throw new Error("本地横扫特效适配未完成，请查看浏览器错误");
    egret.runEgret({ renderMode: "webgl", audioType: 0, calculateCanvasScaleFactor: () => 2 });
}

bootGame().catch(error => {
    document.getElementById("local-progress").textContent = error.message || "客户端启动失败";
    console.error(error);
});
