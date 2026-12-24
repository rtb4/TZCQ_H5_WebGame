(function (global) {
    "use strict";
    if (global.localServerStage !== 2 || global.location.pathname !== "/game") return;
    const astrolabe = global.ZhouTianXingCC && global.ZhouTianXingCC.prototype;
    const bag = global.UserBag && global.UserBag.prototype;
    if (!astrolabe || typeof astrolabe.getBestEquipsForPositions !== "function" ||
        !bag || typeof bag.getFillVirtualDataArr !== "function") {
        throw new Error("本地星盘适配与固定客户端不匹配");
    }
    const best = astrolabe.getBestEquipsForPositions;
    const slots = bag.getFillVirtualDataArr;
    let scanning = 0;

    /// <summary>仅在星盘自动穿戴扫描中使用完整50格，沿用原客户端选优、核心条件和请求编码。</summary>
    /// <param name="positions">当前星宿装备列表。</param><param name="mode">原客户端兼容参数。</param>
    /// <returns>原生可穿戴与核心待解锁两个候选列表。</returns>
    astrolabe.getBestEquipsForPositions = function (positions, mode) {
        scanning++;
        try {
            return best.call(this, positions, mode);
        } finally {
            scanning--;
        }
    };

    /// <summary>修正固定客户端星盘扫描的30格硬编码，其余容器和分页请求保留原范围。</summary>
    /// <param name="type">容器类型。</param><param name="page">原分页。</param>
    /// <param name="first">一基首格。</param><param name="last">一基末格。</param>
    /// <returns>由原背包模块构建的完整格位对象。</returns>
    bag.getFillVirtualDataArr = function (type, page, first, last) {
        if (scanning > 0 && type === 18 && page === 0 && first === 1 && last === 30) last = 50;
        return slots.call(this, type, page, first, last);
    };
    global.localAstrolabeAdapterReady = true;
})(window);
