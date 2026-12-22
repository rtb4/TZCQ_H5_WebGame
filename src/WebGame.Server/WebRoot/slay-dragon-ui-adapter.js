(function (global) {
    "use strict";
    if (global.localServerStage !== 2 || global.location.pathname !== "/game") return;

    const CC = global.KfAtkDefCC && global.KfAtkDefCC.prototype;
    const Factory = global.BelongDataFactory;
    const Dig = global.KFDigTreasureCC && global.KFDigTreasureCC.prototype;
    const Map = global.GameMap;
    if (!CC || typeof CC.isWastelandBelong !== "function" ||
        !Factory || typeof Factory.createKfAtkDefData !== "function" ||
        !Dig || typeof Dig.getBossConfig !== "function" || !Map) {
        throw new Error("本地屠龙战场归属适配不匹配固定客户端");
    }

    /// <summary>屠龙战场187001与诸天战场187000，两者在客户端配置里都是FbType.KfSpy(108)。</summary>
    const DRAGON_FIELDS = new Set([187000, 187001]);

    /// <summary>当前是否站在神龙战场里。</summary>
    /// <returns>在屠龙/诸天战场为true。</returns>
    function inDragonField() {
        const fubenId = Number(global.GameMap && global.GameMap.fubenID);
        return DRAGON_FIELDS.has(fubenId);
    }

    // 神龙战场沿KfSpy容器运行，原生 isWastelandBelong 只要「身边有归属守卫且已选中目标」就返回true，
    // 于是导航栏把屠龙战场判成风沙荒原的归属界面（CommonBelongView），
    // 再经 BelongDataFactory.createKfAtkDefData(39301) 去查 CrossDigDropRewardConfig 里并不存在的龙号，
    // 抛出 Cannot read properties of undefined (reading 'config')，整页弹「异常」。
    // 这里按地图判定排除神龙战场，让导航落到原生 isKFSlayDragonHoly 的屠龙圣皇界面。
    const nativeIsWastelandBelong = CC.isWastelandBelong;
    CC.isWastelandBelong = function () {
        if (inDragonField()) return false;
        return nativeIsWastelandBelong.call(this);
    };

    // 兜底：任何地图上取不到荒原挖宝配置时按「无数据」返回，与原生其它副本分支一致，不再抛未捕获异常。
    const nativeCreateKfAtkDefData = Factory.createKfAtkDefData;
    Factory.createKfAtkDefData = function (bossId) {
        let config = null;
        try {
            config = Dig.getBossConfig.call(global.KFDigTreasureCC.ins(), bossId);
        } catch (error) {
            config = null;
        }
        if (!config) return undefined;
        return nativeCreateKfAtkDefData.call(this, bossId);
    };

    global.localSlayDragonUiReady = true;
})(window);
