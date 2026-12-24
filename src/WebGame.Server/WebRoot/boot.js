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
    // 原生客户端在 HTTP 下会把 srvport 减 2000 作为实际 WebSocket 端口，HTTPS 下则直接用该端口拼 wss://。
    // 原来按服务端配置端口反推，外网端口映射（入口端口 != 服务端端口）时会连到错误端口，
    // 表现为网页能登录、游戏连接却一直停在加载。改为按浏览器实际访问端口反推。
    const visitPort = Number(location.port || (location.protocol === "https:" ? 443 : 80));
    const socketPort = location.protocol === "https:" ? visitPort : visitPort + 2000;
    const params = {
        user: login.account, pwd: login.ticket, srvid: settings.serverId, serverid: settings.serverId,
        srvaddr: location.hostname, srvport: socketPort,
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
    // 全服开服天数（1-based，来自 config.ini 的 Server/OpenTime）：
    // 条件里的 type3「开服天数」在客户端统一按这个值判定，与 GameplayConditionHelper 同口径。
    window.localServerOpenDay = Number(settings.serverOpenDay) || 0;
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
    // 适配脚本改动频繁，带时间戳避免浏览器沿用旧缓存导致补丁不生效。
    await loadGameScript("/local/client-adapter.js?v=" + Date.now());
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
    // 合成按钮在本地预检就静默返回时没有任何服务端协议，需要页面把判定结果回传日志。
    await loadGameScript("/local/compound-diag-adapter.js");
    if (!window.localCompoundDiagReady) throw new Error("本地合成诊断适配未完成，请查看浏览器错误");
    // 哪吒魔装首档配方漏写isWear，材料数量只数背包，需在页面启动前补齐才能读取身上装备。
    await loadGameScript("/local/compound-wear-adapter.js");
    if (!window.localCompoundWearReady) throw new Error("本地合成穿戴适配未完成，请查看浏览器错误");
    // 剑气长城“点进入无响应”同样卡在客户端本地资格预检，需回传判定并由服务端最终裁定。
    await loadGameScript("/local/sword-wall-adapter.js");
    if (!window.localSwordWallAdapterReady) throw new Error("本地剑气长城适配未完成，请查看浏览器错误");
    // 限时礼包/无忧礼包在客户端没有任何入口行，需补个人活动入口才能打开面板。
    await loadGameScript("/local/gift-entry-adapter.js");
    if (!window.localGiftEntryReady) throw new Error("本地礼包入口适配未完成，请查看浏览器错误");
    // 2026-12-22 产品口径：主界面「排行榜」按钮恢复显示（血球框左下角圆槽就是它的位置）。
    // 原客户端按 iconSeet9_json.main_web_rank 取图，本地图集没这条帧会 404，
    // rank-icon-adapter.js 从 main_webversion.png 的 (1911,406,56x55) 切原生「榜」图标补上。
    await loadGameScript("/local/rank-icon-adapter.js?v=" + Date.now());
    if (!window.localRankIconReady) throw new Error("本地排行榜入口适配未完成，请查看浏览器错误");
    // 屠龙/诸天战场与风沙荒原共用 FbType.KfSpy，原生归属判定会去查不存在的挖宝配置并抛未捕获异常。
    await loadGameScript("/local/slay-dragon-ui-adapter.js?v=" + Date.now());
    await loadGameScript("/local/compound-day-adapter.js?v=" + Date.now());
    await loadGameScript("/local/wushen-open-adapter.js?v=" + Date.now());
    // 武神召唤面板的消耗槽只认 shardItem 83065，而至尊宝礼包发的是 83097 召唤卡，
    // 面板恒显 0/1、点「召唤」不发包；这里把召唤卡并入碎片计数。
    await loadGameScript("/local/wushen-summon-card-adapter.js?v=" + Date.now());
    if (!window.localSlayDragonUiReady) throw new Error("本地屠龙战场归属适配未完成，请查看浏览器错误");
    // 武道之巅台位卡片的头像/名字：资源镜像里 430001~430030 的 monhead 全缺、名字图是美术占位图。
    await loadGameScript("/local/wargod-panel-adapter.js?v=" + Date.now());
    // 礼包活动每日已购次数在客户端跨日归零：开服特惠第二天恒显已购买、庆典礼包昨天买过的档位不恢复。
    await loadGameScript("/local/activity-day-reset-adapter.js?v=" + Date.now());
    egret.runEgret({ renderMode: "webgl", audioType: 0, calculateCanvasScaleFactor: () => 2 });
}

bootGame().catch(error => {
    document.getElementById("local-progress").textContent = error.message || "客户端启动失败";
    console.error(error);
});
