(function (global) {
    "use strict";
    if (global.localServerStage !== 2 || global.location.pathname !== "/game") return;
    const skill = global.UserSkill;
    const filter = global.EntityFilterUtil;
    const monster = global.Monster && global.Monster.prototype;
    if (!skill || typeof skill.getBuffCfg !== "function" ||
        !filter || typeof filter.getEntityFilter !== "function" ||
        typeof filter.isPoison !== "function" || typeof filter.isFrozen !== "function" ||
        !monster || typeof monster.removeFilterGroup !== "function" ||
        typeof monster.setFilter !== "function") {
        throw new Error("本地横扫千军适配与固定客户端不匹配");
    }
    const poison = 134000001;
    const frozen = 134000002;
    const definitions = {
        [poison]: {
            id: poison, group: poison, type: 1, duration: 3000, interval: 1000,
            isBuff: 0, overlayType: 0, probabilityBuff: 10000,
            args: { i: 0, a: 0.05, b: 165, c: 0, mianyitype: 24 }
        },
        [frozen]: {
            id: frozen, group: frozen, type: 4, duration: 1000, interval: 0,
            isBuff: 0, overlayType: 0, probabilityBuff: 10000, args: { i: 9 }
        }
    };
    const getBuffCfg = skill.getBuffCfg;
    const getEntityFilter = filter.getEntityFilter;
    const isPoison = filter.isPoison;
    const isFrozen = filter.isFrozen;

    /// <summary>仅为独立横扫状态提供本地定义，原EffectsConfig与职业毒配置保持只读。</summary>
    /// <param name="id">服务端真实S2/2、S2/3效果编号。</param><returns>本地状态或原生定义。</returns>
    skill.getBuffCfg = function (id) {
        return definitions[id] || getBuffCfg.apply(this, arguments);
    };
    /// <summary>沿原生绿色中毒和冰冻染色渲染，不用替换怪物贴图模拟状态。</summary>
    /// <param name="group">实际Buff组。</param><returns>固定客户端EntityFilter编号。</returns>
    filter.getEntityFilter = function (group) {
        if (group === poison) return 2;
        if (group === frozen) return 6;
        return getEntityFilter.apply(this, arguments);
    };
    /// <summary>独立横扫毒纳入原生中毒表现判断，不改职业毒的Buff组。</summary>
    /// <param name="group">实际Buff组。</param><returns>是否为绿色中毒。</returns>
    filter.isPoison = function (group) {
        return group === poison || isPoison.apply(this, arguments);
    };
    /// <summary>独立一秒冰冻使用原生冰冻表现和控制状态。</summary>
    /// <param name="group">实际Buff组。</param><returns>是否为冰冻。</returns>
    filter.isFrozen = function (group) {
        return group === frozen || isFrozen.apply(this, arguments);
    };
    const removeFilterGroup = monster.removeFilterGroup;
    /// <summary>横扫与职业毒共存时，移除一个组后重建仍有效的染色，避免原生无条件清白。</summary>
    /// <param name="group">正在移除的Buff组。</param><returns>原生清理的返回值。</returns>
    monster.removeFilterGroup = function (group) {
        const filters = this.filterDic;
        const local = group === poison || group === frozen ||
            filters && ((filters[2] || []).indexOf(poison) >= 0 ||
                (filters[6] || []).indexOf(frozen) >= 0);
        const previous = this.curFilter;
        const result = removeFilterGroup.apply(this, arguments);
        if (local && filters) {
            // 优先恢复原有效表现；最后一个本地效果移除时也保留其他职业状态的颜色。
            const active = Object.keys(filters).map(Number).filter(id =>
                id > 0 && Array.isArray(filters[id]) && filters[id].length > 0);
            const remaining = active.indexOf(previous) >= 0 ? previous :
                active.indexOf(6) >= 0 ? 6 : active.indexOf(2) >= 0 ? 2 : active[0];
            if (remaining !== undefined) this.setFilter(true, remaining);
        }
        return result;
    };
    global.localStrengthSweepAdapterReady = true;
})(window);
