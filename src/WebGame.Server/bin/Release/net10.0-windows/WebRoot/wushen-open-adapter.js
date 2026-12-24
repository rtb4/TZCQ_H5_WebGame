// 本地单服：武神降临(973/975/976/985/988/1002/1003) 不再被「主线任务 40/2900/290003」卡住。
// 现象：双击「武神碎片·沧澜神女(83002)」→ 快捷使用面板点「使用」→ 弹「武神降临未开启」，碎片不扣。
// 链路：客户端快捷使用的 使用 → ItemUseCC.comUse → 全局 isSysOpen(973,true)
//       → OpenSystem.checkSysOpenByTips → OpenSystem.checkSysOpen(973) 判 973 的 openTaskId
//       = [40,2900,290003]；本服没有主线任务体系（StateJson.Tasks 里没有 main 家族），恒不满足，
//       于是回落 getNoOpenTips(973) = funName + "未开启" = 「武神降临未开启」。
// 服务端 OpenAllSystems=1 已把 973/975/976/985/988/1002/1003 全部写进 OpenSystems，26/1、26/3 也都已接通，
// 所以这里只放开客户端的这条任务门槛，其余等级/转生/大陆等条件保持原样。
(function () {
  if (typeof window === "undefined") return;
  if (window.localServerStage !== 2 || location.pathname !== "/game") return;

  // OpenSystemConfig 里所有 funName = 「武神降临」的行。
  var WuShenSystemIds = { 973: 1, 975: 1, 976: 1, 985: 1, 988: 1, 1002: 1, 1003: 1 };

  function install() {
    var OS = window.OpenSystem || (window.global && window.global.OpenSystem);
    if (!OS || typeof OS.checkSysOpen !== "function" || OS.__localWuShenPatched) return !!OS;
    var original = OS.checkSysOpen;
    OS.checkSysOpen = function (id) {
      if (WuShenSystemIds[id]) return true;
      return original.apply(this, arguments);
    };
    OS.__localWuShenPatched = true;
    return true;
  }

  install();
  var tries = 0;
  var timer = setInterval(function () {
    tries++;
    if (install() || tries > 240) clearInterval(timer);
  }, 500);

  window.localWuShenOpenAdapterReady = true;
})();
