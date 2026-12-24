(function (global) {
    "use strict";
    if (global.localServerStage !== 2 || global.location.pathname !== "/game") return;

    const Fb = global.UserFb && global.UserFb.prototype;
    const MapView = global.MiniMapView && global.MiniMapView.prototype;
    const BossItemCtor = global.MiniMapBossItem;
    const BossItem = BossItemCtor && BossItemCtor.prototype;
    const Entities = global.EntityManager && global.EntityManager.prototype;
    const Cruise = global.AccCC && global.AccCC.prototype;
    if (!Fb || typeof Fb.postBossReliveData !== "function" ||
        typeof Fb.getFbMonsterData !== "function" || typeof Fb.initLogin !== "function" ||
        !MapView || typeof MapView.childrenCreated !== "function" ||
        typeof MapView.createBoss !== "function" ||
        typeof MapView.createWestJourneyBoss !== "function" ||
        !BossItem || typeof BossItem.open !== "function" || typeof BossItem.updateTime !== "function" ||
        !Entities || typeof Entities.createTombstone !== "function" ||
        typeof Entities.removeTombstone !== "function" ||
        !Cruise || typeof Cruise.updateLiveLeadMonster !== "function" ||
        typeof Cruise.randomMoveToLeadBoss !== "function") {
        throw new Error("本地BOSS墓碑与小地图适配不匹配固定客户端");
    }
    const snapshots = new WeakMap();
    const originalLists = new WeakMap();
    const bossTypes = new Set([1, 10, 16, 22, 24]);

    /// <summary>判定真实模板是否为服务端采用的首领类别。</summary>
    /// <param name="id">怪物模板编号。</param><returns>是BOSS时为true。</returns>
    function isBoss(id) {
        const config = global.iConf && global.iConf.MonstersConfig && global.iConf.MonstersConfig[id];
        return !!config && bossTypes.has(config.type);
    }

    /// <summary>寂灭和跨服伏魔保留原生索引、归属与显示资格，本轮不增加这些模式支持。</summary>
    /// <param name="instance">副本编号。</param><returns>是否必须沿专用小地图规则显示。</returns>
    function usesNativeMapRules(instance) {
        const config = global.iConf.InstanceConfig[instance];
        return !!config && (config.type === 108 || Object.values(global.iConf.SilentFbConfig || {})
            .some(row => row.fbId === instance));
    }

    /// <summary>预读准确包头、坐标和索引用于旧碑清理，再还原游标交原生方法构造FbMonsterData。</summary>
    /// <param name="bytes">S1/93正文。</param><returns>副本、场景及位置行。</returns>
    function inspectSnapshot(bytes) {
        const position = bytes.position;
        try {
            if (bytes.length - position < 12) throw new Error("BOSS状态包头不完整");
            const instance = bytes.readInt(), scene = bytes.readInt(), count = bytes.readInt();
            if (instance <= 0 || scene <= 0 || count < 0 ||
                bytes.length - bytes.position !== count * 28) throw new Error("BOSS状态包长度无效");
            const rows = new Map();
            for (let i = 0; i < count; i++) {
                const id = bytes.readInt(), x = bytes.readInt(), y = bytes.readInt();
                const blood = bytes.readInt(), reviveAt = bytes.readDouble();
                const index = bytes.readInt();
                if (id <= 0 || index <= 0 || rows.has(index)) throw new Error("BOSS状态索引无效");
                rows.set(index, { id, x, y, blood, reviveAt, index });
            }
            return { instance, scene, rows };
        } finally { bytes.position = position; }
    }

    /// <summary>保留官方预览目录，并按服务器真实BOSS记录补齐运行时小地图显示列表。</summary>
    /// <param name="instance">副本编号。</param><param name="rows">该副本各场景完整记录。</param>
    /// <returns>不返回数据；仅补全当前客户端会话配置。</returns>
    function fillPreviewList(instance, rows) {
        const config = global.iConf.InstanceConfig[instance];
        if (!config || usesNativeMapRules(instance)) return;
        if (!originalLists.has(config)) originalLists.set(config, (config.minMapShowIds || []).slice());
        config.minMapShowIds = Array.from(new Set(originalLists.get(config).concat(
            rows.map(row => row.bossId))));
    }

    const postBossReliveData = Fb.postBossReliveData;
    /// <summary>将原生按fb/index合并改为完整fb/scene快照，保留原索引及原生观察事件。</summary>
    /// <param name="bytes">准确S1/93正文。</param><returns>原生处理器结果。</returns>
    Fb.postBossReliveData = function (bytes) {
        const packet = inspectSnapshot(bytes);
        let store = snapshots.get(this);
        if (!store) snapshots.set(this, store = new Map());
        const key = packet.instance + ":" + packet.scene;
        const previous = store.get(key) || [];
        if (global.GameMap.isCurScene(packet.instance, packet.scene)) {
            const entities = global.EntityManager.ins();
            // 复生可能回出生点，旧死亡点必须先清理；完整快照移除实体时同样清旧碑。
            for (const old of previous) {
                const next = packet.rows.get(old.index);
                if (old.leftBlood <= 0 && (!next || next.id !== old.bossId ||
                    next.x !== old.x || next.y !== old.y || next.reviveAt !== old.relieveTime)) {
                    entities.removeTombstone({ pos: { posX: old.x, posY: old.y } });
                }
            }
        }
        const cache = this.bossReliveInfo;
        let published = cache[packet.instance] || [];
        let decoding = true;
        // 原函数写回缓存后才派发post事件；在setter内发布多场景合并结果，观察者不会读到半份目录。
        Object.defineProperty(cache, packet.instance, {
            configurable: true,
            enumerable: true,
            get: function () { return decoding ? [] : published; },
            set: function (rows) {
                store.set(key, rows);
                published = [];
                for (const [sceneKey, values] of store) {
                    if (sceneKey.startsWith(packet.instance + ":")) published.push(...values);
                }
                decoding = false;
                fillPreviewList(packet.instance, published);
            }
        });
        try { return postBossReliveData.call(this, bytes); }
        finally {
            delete cache[packet.instance];
            cache[packet.instance] = published;
        }
    };
    // 原生repairPostName在首次构造时改名；post闭包仍读取原函数，必须共享元数据而非只复制旧值。
    Object.defineProperty(Fb.postBossReliveData, "funcallname", {
        configurable: true,
        enumerable: true,
        /// <summary>读取原生post闭包用于派发的事件名。</summary>
        /// <returns>当前原生观察事件名。</returns>
        get: function () { return postBossReliveData.funcallname; },
        /// <summary>将原生首次构造的事件名修正同步到真正派发事件的闭包。</summary>
        /// <param name="name">repairPostName确定的事件名。</param>
        /// <returns>不返回数据。</returns>
        set: function (name) { postBossReliveData.funcallname = name; }
    });

    const getFbMonsterData = Fb.getFbMonsterData;
    /// <summary>当前副本按当前场景优先匹配，非当前副本保留原生跨地图预览查询。</summary>
    /// <param name="instance">副本编号。</param><param name="id">怪物模板。</param>
    /// <param name="index">可选原始索引。</param><returns>匹配状态或null。</returns>
    Fb.getFbMonsterData = function (instance, id, index) {
        const store = snapshots.get(this);
        const rows = store && store.get(instance + ":" + global.GameMap.mapID);
        if (global.GameMap.fubenID === instance && rows) {
            return rows.find(row => row.bossId === id && (index == null || row.index === index)) || null;
        }
        return getFbMonsterData.call(this, instance, id, index);
    };

    const initLogin = Fb.initLogin;
    /// <summary>重登时丢弃上一角色会话的场景缓存，不把客户端缓存当作服务端事实。</summary>
    /// <returns>原生登录初始化结果。</returns>
    Fb.initLogin = function () {
        snapshots.delete(this);
        this.bossReliveInfo = {};
        return initLogin.apply(this, arguments);
    };
    Fb.initLogin.funcallname = initLogin.funcallname;

    const updateLiveLeadMonster = Cruise.updateLiveLeadMonster;
    /// <summary>自动巡航采用UserFb已发布的完整目录，避免旧index合并保留被移除BOSS。</summary>
    /// <param name="data">原生副本、场景通知。</param><returns>原生处理结果。</returns>
    Cruise.updateLiveLeadMonster = function (data) {
        this.bossReliveInfo[data[0]] = [];
        return updateLiveLeadMonster.call(this, data);
    };
    Cruise.updateLiveLeadMonster.funcallname = updateLiveLeadMonster.funcallname;

    const randomMoveToLeadBoss = Cruise.randomMoveToLeadBoss;
    /// <summary>巡航只对当前场景仍存活的BOSS寻路，排除异场景和永久死亡墓碑。</summary>
    /// <returns>原生寻路结果；调用后恢复完整跨场景目录。</returns>
    Cruise.randomMoveToLeadBoss = function () {
        const instance = global.GameMap.fubenID;
        const all = this.bossReliveInfo[instance];
        if (!all) return randomMoveToLeadBoss.apply(this, arguments);
        const current = all.filter(row => row.sceneId === global.GameMap.mapID && row.leftBlood > 0);
        this.bossReliveInfo[instance] = current;
        try { return randomMoveToLeadBoss.apply(this, arguments); }
        finally {
            // 原函数只同步发起寻路；不覆盖重入观察事件可能已经发布的新目录。
            if (this.bossReliveInfo[instance] === current) this.bossReliveInfo[instance] = all;
        }
    };
    Cruise.randomMoveToLeadBoss.funcallname = randomMoveToLeadBoss.funcallname;

    const createBoss = MapView.createBoss;
    /// <summary>按场景和原索引更新、移动或清除已有图标，并补画服务器确认但被原生配置过滤的BOSS。</summary>
    /// <param name="instance">副本编号。</param><param name="scene">场景编号。</param>
    /// <returns>原生创建方法结果。</returns>
    MapView.createBoss = function (instance, scene) {
        if (usesNativeMapRules(instance)) return createBoss.call(this, instance, scene);
        const store = snapshots.get(global.UserFb.ins());
        const rows = store && store.get(instance + ":" + scene);
        if (!rows) return createBoss.call(this, instance, scene);
        const prefix = instance + ":" + scene + ":";
        const latest = new Map(rows
            .map(row => [prefix + row.index, row]));
        const items = this.localBossMapItems || (this.localBossMapItems = new Map());
        for (const [key, entry] of items) {
            if (!key.startsWith(prefix)) continue;
            const row = latest.get(key);
            if (!row || !entry.item.parent) {
                entry.item.removeObs();
                if (entry.item.parent) entry.item.parent.removeChild(entry.item);
                this.bossLocationArr = this.bossLocationArr.filter(point => point !== entry.point);
                items.delete(key);
                continue;
            }
            // open会移除旧倒计时并绑定新记录；原BaseView.addEvent自带去重。
            entry.item.open(row.bossId, instance, "", row);
            const point = this.getRealGXY(row.x, row.y);
            entry.item.x = entry.point.x = point.x;
            entry.point.y = point.y;
            entry.item.y = point.y - 15;
        }
        const result = createBoss.call(this, instance, scene);
        for (let i = 0; i < this.itemGrp.numElements; i++) {
            const item = this.itemGrp.getElementAt(i);
            const row = item.reliveData;
            if (!(item instanceof global.MiniMapBossItem) || !row || row.fbId !== instance ||
                row.sceneId !== scene || !latest.has(prefix + row.index)) continue;
            const point = this.bossLocationArr.find(value => value.x === item.x && value.y === item.y + 15);
            if (point) items.set(prefix + row.index, { item, point });
        }
        // 原生createBoss还会按固定配置二次过滤；服务器快照已是权威BOSS目录，补画被原生过滤掉的记录。
        for (const [key, row] of latest) {
            if (items.has(key)) continue;
            const point = this.getRealGXY(row.x, row.y);
            const item = new BossItemCtor();
            item.open(row.bossId, instance, "", row);
            item.x = point.x;
            item.y = point.y - 15;
            this.itemGrp.addChild(item);
            const location = { x: point.x, y: point.y };
            this.bossLocationArr.push(location);
            items.set(key, { item, point: location });
        }
        return result;
    };
    MapView.createBoss.funcallname = createBoss.funcallname;

    const childrenCreated = MapView.childrenCreated;
    /// <summary>控件初始化后先绘制当前场景已收到的服务端快照，避免等待下一次查询回包。</summary>
    /// <returns>原生初始化结果；没有快照或采用专用地图规则时仍等待原生刷新。</returns>
    MapView.childrenCreated = function () {
        const result = childrenCreated.apply(this, arguments);
        const instance = global.GameMap.fubenID, scene = global.GameMap.mapID;
        const store = snapshots.get(global.UserFb.ins());
        // 原生初始化已完成皮肤、尺寸和事件绑定；首帧复用入图快照，原有请求继续更新最新状态。
        if (!usesNativeMapRules(instance) && store && store.has(instance + ":" + scene)) {
            this.createBoss(instance, scene);
        }
        return result;
    };

    const createWestJourneyBoss = MapView.createWestJourneyBoss;
    /// <summary>西游、后土已有服务器快照时直接使用真实行，避免原生丢失scene/index并改写复生时间。</summary>
    /// <returns>准确快照绘制结果；未收到快照时保留原生专用行为。</returns>
    MapView.createWestJourneyBoss = function () {
        const instance = global.GameMap.fubenID, scene = global.GameMap.mapID;
        const config = global.iConf.InstanceConfig[instance];
        const store = snapshots.get(global.UserFb.ins());
        // 固定客户端FbType.WestJourney/BackEarth2/BackEarth分别为7/106/120。
        if (config && [7, 106, 120].includes(config.type) && store && store.has(instance + ":" + scene)) {
            return this.createBoss(instance, scene);
        }
        return createWestJourneyBoss.apply(this, arguments);
    };
    MapView.createWestJourneyBoss.funcallname = createWestJourneyBoss.funcallname;

    const updateTime = BossItem.updateTime;
    /// <summary>永久死亡BOSS保持灰色“已击杀”，不因零复生时刻被显示成活怪。</summary>
    /// <returns>原生倒计时更新结果。</returns>
    BossItem.updateTime = function () {
        const result = updateTime.apply(this, arguments);
        const row = this.reliveData;
        if (row && isBoss(row.bossId) && row.leftBlood <= 0 && row.relieveTime === 0 && this.timeLb) {
            this.timeLb.text = "已击杀";
            this.timeLb.textColor = global.Colors.toNum(global.Colors.RED);
            global.Colors.setGray(this.bossImg, true);
        }
        return result;
    };
    BossItem.updateTime.funcallname = updateTime.funcallname;
    global.localBossMapAdapterReady = true;
})(window);
