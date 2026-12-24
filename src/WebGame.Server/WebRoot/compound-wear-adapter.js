(function (global) {
    "use strict";
    if (!global || global.location.pathname !== "/game") return;

    // 哪吒魔装 A→S 六件（ItemComposeCostConfig[22][1]）在配置里漏写了 isWear，
    // 而 S→SS 及更高档全部带 isWear=1。客户端 getUpCostArr 用 judgeWear=!!composeCfg.isWear&&首项
    // 决定材料数量从背包还是“背包+身上”取，缺这一位就永远显示 0/1，
    // 预检也直接拦掉合成请求——所以服务端一条协议都收不到。
    // 注意：boot 阶段 iConf 还没加载完，必须在配置就绪后补，因此这里用轮询而不是一次性执行。
    var TYPES = [22];
    var patched = 0;
    var reported = false;
    var tries = 0;

    function patchTable() {
        var table = global.iConf && global.iConf.ItemComposeCostConfig;
        if (!table) return false;
        var touched = 0;
        for (var i = 0; i < TYPES.length; i++) {
            var type = TYPES[i];
            var byTab = table[type];
            if (!byTab) continue;
            var tier = byTab[1];
            if (!tier) continue;
            var keys = Object.keys(tier);
            for (var k = 0; k < keys.length; k++) {
                var recipe = tier[keys[k]];
                if (!recipe) continue;
                // 只补「漏写」的配方：已有 isWear=0 的显式关闭要尊重。
                if (recipe.isWear !== undefined) continue;
                if (!recipe.costItem || !recipe.costItem.length) continue;
                recipe.isWear = 1;
                touched++;
            }
        }
        patched += touched;
        if (touched && !reported) {
            reported = true;
            try {
                global.fetch("/api/client-diag", {
                    method: "POST",
                    headers: { "Content-Type": "text/plain;charset=UTF-8" },
                    body: "哪吒魔装首档补isWear 22/1 共" + touched + "条",
                    keepalive: true
                }).catch(function () { });
            } catch (error) {
                // 诊断通道失败不影响游戏。
            }
        }
        return touched > 0;
    }

    function tick() {
        tries++;
        var done = patchTable();
        // 配置表可能在换角色后重建，所以成功后仍低频复查，30 秒后彻底停。
        if ((done && tries > 40) || tries > 240) {
            global.clearInterval(timer);
        }
    }

    var timer = global.setInterval(tick, 250);
    tick();

    // 面板每次打开前再兜一次，避免配置被整体替换后回到 0/1。
    global.localCompoundWearPatch = patchTable;
    global.localCompoundWearReady = true;
})(window);
