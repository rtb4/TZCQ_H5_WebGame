(function (global) {
    "use strict";
    if (global.localServerStage !== 2 || global.location.pathname !== "/game") return;

    const Road = global.AscendRoguelikeCC && global.AscendRoguelikeCC.prototype;
    if (!Road || !global.PCKeyboardCC || !global.AiMgr) {
        throw new Error("本地飞升之路适配与固定客户端不匹配");
    }

    const postSelectSkill = Road.postSelectSkill;
    /// <summary>收到真实候选后直接进入原生三选一，避免首层依赖未下发的引导NPC故事。</summary>
    /// <param name="data">原生146/3候选，波次与索引仍完全由服务端确定。</param>
    Road.postSelectSkill = function (data) {
        if (data && Array.isArray(data.enhanceIndexes) && data.enhanceIndexes.length > 0 &&
            !this.challengeBtnMap[0]) {
            // 原生0是引导完成键；沿原保存协议记录，后续故事回调不会重复打开候选。
            this.challengeBtnMap[0] = 1;
            global.PCKeyboardCC.ins().sendAscendRoguelikeBtnTime(0, 1);
        }
        return postSelectSkill.apply(this, arguments);
    };
    Road.postSelectSkill.funcallname = postSelectSkill.funcallname;

    /// <summary>首层候选由真实146/3驱动，不在候选到达前寻路到未同步的引导NPC。</summary>
    Road.checkFirstEnter = function () { };
    global.localAscensionRoadAdapterReady = true;
})(window);
