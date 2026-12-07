(function (global) {
    "use strict";
    if (global.localServerStage !== 2 || global.location.pathname !== "/game") return;
    const Data = global.AccDataCC && global.AccDataCC.prototype;
    if (!Data || typeof Data.postAccAutoPlayMap !== "function") {
        throw new Error("本地挂机适配与固定客户端不匹配");
    }
    const Fb = global.UserFb && global.UserFb.prototype;
    if (!Fb || typeof Fb.sendBossReliveData !== "function") {
        throw new Error("本地BOSS查询适配与固定客户端不匹配");
    }

    const sendBossRelive = Fb.sendBossReliveData;
    /// <summary>阻止旧HideMapCC将数字group按数组读取后发送undefined地图，不改变合法BOSS查询。</summary>
    /// <param name="instance">准确副本号。</param><param name="scene">准确场景号。</param>
    /// <returns>合法查询沿原方法发送；空标识不创建请求。</returns>
    Fb.sendBossReliveData = function (instance, scene) {
        // 固定947210的initLogin误把NewLeadBossConfig[3].group当二元数组；undefined会被原编码器写成0。
        if (!Number.isInteger(instance) || instance <= 0 || !Number.isInteger(scene) || scene <= 0) return;
        return sendBossRelive.call(this, instance, scene);
    };

    /// <summary>修复原客户端未先创建大陆数组的方案解码，保留原生post事件与调用路径。</summary>
    /// <param name="message">真实S140/16数据。</param>
    function normalizeAutoPlay(message) {
        this.autoPlay = {};
        for (const entry of message.value || []) {
            const array = this.autoPlay[entry.key] = [];
            for (let index = 0; index < entry.array.length; index++) array[index] = entry.array[index];
        }
    }

    // 原装饰器包装器负责分发观察事件；只替换包装器内部实现会依赖未公开字段。
    // 复用原函数，预置对象由Proxy懒建大陆数组，结束后解除Proxy并保留普通对象。
    const original = Data.postAccAutoPlayMap;
    Data.postAccAutoPlayMap = function (message) {
        let current = this.autoPlay;
        Object.defineProperty(this, "autoPlay", {
            configurable: true,
            get: function () { return current; },
            set: function (value) {
                current = new Proxy(value || {}, {
                    get: function (target, key) {
                        if (typeof key === "string" && /^\d+$/.test(key) && target[key] === undefined) {
                            target[key] = [];
                        }
                        return target[key];
                    }
                });
            }
        });
        try {
            return original.call(this, message);
        } finally {
            delete this.autoPlay;
            normalizeAutoPlay.call(this, message);
        }
    };
    const sendOriginal = Data.sendAccAutoPlayMap;
    /// <summary>将原面板生成的对象方案规范成真实Protobuf重复行，防止编码器因缺少length而静默丢弃。</summary>
    /// <param name="value">客户端大陆方案对象或原生重复行。</param>
    Data.sendAccAutoPlayMap = function (value) {
        if (Array.isArray(value)) return sendOriginal.call(this, value);
        const rows = [];
        for (const key of Object.keys(value || {})) {
            const source = value[key] || {};
            const indexes = Object.keys(source).map(Number).filter(Number.isInteger);
            const size = indexes.length ? Math.max.apply(Math, indexes) + 1 : 0;
            const array = new Array(size).fill(0);
            for (const index of indexes) {
                if (index >= 0 && index < 128) array[index] = source[index] ? 1 : 0;
            }
            rows.push({ key: Number(key), array: array });
        }
        return sendOriginal.call(this, rows);
    };
    global.localAutoPlayAdapterReady = true;
})(window);
