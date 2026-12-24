(function (global) {
    "use strict";
    if (global.localServerStage !== 2 || global.location.pathname !== "/game") return;

    const Fairy = global.FairylandCC && global.FairylandCC.prototype;
    const Map = global.MapView && global.MapView.prototype;
    if (!Fairy || !Map || typeof Map.refNpc !== "function" ||
        typeof Map.createNpcEntity !== "function" ||
        !global.GameSocket || !global.GameMap || !global.EntityManager) {
        throw new Error("本地推荐地图适配与固定客户端不匹配");
    }
    let registered = false;
    let state = null;

    /// <summary>只在当前准确地图创建或移除本服同步的三个隐藏NPC，复用原生实体模型。</summary>
    function applyEntrances() {
        const game = global.GameMap;
        const map = game.map;
        if (!state || game.fubenID !== state.instance || game.mapID !== state.scene ||
            !map || typeof map.createNpcEntity !== "function" || !map.npcArea) return;
        global.FairylandCC.ins().reviveCount = state.revives;
        const manager = global.EntityManager.ins();
        for (const entry of state.entries) {
            const models = manager.getNpcByNpcId(entry.id);
            if (entry.enabled) {
                const config = global.iConf.NpcBaseConfig[entry.id];
                if (!config) throw new Error("本地隐藏NPC配置缺失");
                map.createNpcEntity(config, { npcId: entry.id, posX: entry.x, posY: entry.y, dir: 4 });
            } else {
                for (const model of models) manager.removeByHandle(model.handle);
                if (map.npcArea[entry.x] && map.npcArea[entry.x][entry.y] === entry.id) {
                    delete map.npcArea[entry.x][entry.y];
                }
            }
        }
    }

    /// <summary>严格解析本服S254/2，布局独立于原生Fairyland协议。</summary>
    /// <param name="bytes">四int头及每入口四int的完整正文。</param>
    function readPresentation(bytes) {
        if (bytes.bytesAvailable < 16) throw new Error("本地推荐地图状态头不完整");
        const instance = bytes.readInt();
        const scene = bytes.readInt();
        const revives = bytes.readInt();
        const count = bytes.readInt();
        if (instance <= 0 || scene <= 0 || revives < 0 || count < 0 || count > 3 ||
            bytes.bytesAvailable !== count * 16) throw new Error("本地推荐地图状态长度无效");
        const entries = [];
        const ids = new Set();
        for (let i = 0; i < count; i++) {
            const id = bytes.readInt(), x = bytes.readInt(), y = bytes.readInt(), enabled = bytes.readInt();
            if (instance !== 52004 || scene !== 52004 || id < 92119 || id > 92121 ||
                ids.has(id) || x < 0 || y < 0 || (enabled !== 0 && enabled !== 1)) {
                throw new Error("本地隐藏入口参数无效");
            }
            ids.add(id);
            entries.push({ id, x, y, enabled: enabled === 1 });
        }
        state = { instance, scene, revives, entries };
        if (global.GameMap.fubenID === instance && global.GameMap.mapID === scene) {
            global.FairylandCC.ins().reviveCount = revives;
        }
        applyEntrances();
    }

    const initLogin = Fairy.initLogin;
    /// <summary>每次登录清除旧地图数据，只注册一次明确的本服消息。</summary>
    Fairy.initLogin = function () {
        state = null;
        if (!registered) {
            global.GameSocket.ins().registerSTCFunc(254, 2, readPresentation, this);
            registered = true;
        }
        return typeof initLogin === "function" ? initLogin.apply(this, arguments) : undefined;
    };
    if (initLogin) Fairy.initLogin.funcallname = initLogin.funcallname;

    const refNpc = Map.refNpc;
    /// <summary>地图资源加载完成后应用已收到的入口，避免消息先于场景构造丢失。</summary>
    Map.refNpc = function () {
        const result = refNpc.apply(this, arguments);
        applyEntrances();
        return result;
    };
    Map.refNpc.funcallname = refNpc.funcallname;
    global.localStrongerWorldAdapterReady = true;
})(window);
