(function (global) {
    "use strict";
    if (global.localServerStage !== 2 || global.location.pathname !== "/game") return;

    const subRoles = global.SubRoles && global.SubRoles.prototype;
    if (!subRoles || typeof subRoles.getAtk !== "function" ||
        typeof subRoles.getRole !== "function" ||
        typeof subRoles.postChange !== "function" || typeof subRoles.doAtt !== "function") {
        throw new Error("本地红包活动适配与固定客户端不匹配");
    }

    const originalGetAtk = subRoles.getAtk;
    const originalPostChange = subRoles.postChange;
    const originalDoAtt = subRoles.doAtt;

    /// <summary>使用服务端同步的职业攻击上限作为战力抽奖及主界面战力。</summary>
    /// <param name="roleIndex">原生角色索引。</param>
    /// <returns>服务端随角色状态下发的权威战力。</returns>
    subRoles.getAtk = function (roleIndex) {
        const role = this.getRole(roleIndex);
        // 固定客户端也用此函数显示英雄战力；只替换主角色的本地172附加口径。
        if (role && role === this.getRole() && Number.isFinite(role.power)) return role.power;
        return originalGetAtk.apply(this, arguments);
    };

    /// <summary>原生完整角色状态解码后刷新战力事件，避免界面沿用初始化前缓存。</summary>
    /// <param name="packet">原生角色状态正文。</param>
    /// <returns>原生解码结果。</returns>
    subRoles.postChange = function (packet) {
        const result = originalPostChange.apply(this, arguments);
        const role = this.getRole();
        if (role && typeof role.postPowerChange === "function") {
            role.postPowerChange(this.getAtk());
        }
        return result;
    };
    subRoles.postChange.funcallname = originalPostChange.funcallname;

    /// <summary>原生属性差分解码后同步服务端战力，忽略客户端附加172的本地展示加值。</summary>
    /// <param name="packet">原生属性差分正文。</param>
    /// <returns>原生解码结果。</returns>
    subRoles.doAtt = function (packet) {
        const result = originalDoAtt.apply(this, arguments);
        const role = this.getRole();
        if (role && typeof role.postPowerChange === "function") {
            role.postPowerChange(this.getAtk());
        }
        return result;
    };
    subRoles.doAtt.funcallname = originalDoAtt.funcallname;
    global.localRedPacketActivitiesAdapterReady = true;
})(window);
