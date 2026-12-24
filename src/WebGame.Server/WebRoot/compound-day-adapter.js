// 本地单服：合成配方不再按“开服第N天”隐藏。
// 原服把 [光环]周天星环（48/3/11，光环碎片450112×10 → 382245，day=75）按开服第75天开放，
// 而本服 OpenAllSystems=1 已把 OpenSystemConfig 全部系统（含 1029 星空古路，openday 75）写进
// OpenSystems：地图能进、碎片能掉、服务端 RequireRecipe 也不再卡 day，唯独客户端
// CompoundCC.getTypeSubDataArr → isMeetGoodShow 里 `GameServer.openDayAddOne < cfg.day`
// 仍把整行配方过滤掉，面板里根本没有“周天星环”这一项，表现为材料齐了也“无法合成”。
// 这里在 isMeetGoodShow 判定前丢掉 day/useServerDay 两个开服天数条件，等级、转生、
// openCond/hideCond、limitMerge 等条件保持原样交给服务端复核。
(function () {
  if (typeof window === "undefined") return;
  if (window.localServerStage !== 2 || location.pathname !== "/game") return;

  function sanitizeConfig() {
    var conf = window.iConf || (window.global && window.global.iConf);
    var table = conf && conf.ItemComposeCostConfig;
    if (!table) return false;
    var changed = 0;
    for (var type in table) {
      var tabs = table[type];
      if (!tabs || typeof tabs !== "object") continue;
      for (var tab in tabs) {
        var rows = tabs[tab];
        if (!rows || typeof rows !== "object") continue;
        for (var index in rows) {
          var row = rows[index];
          if (!row || typeof row !== "object") continue;
          if (typeof row.day === "number" && row.day > 1) { row.day = 0; changed++; }
          if (row.useServerDay) { row.useServerDay = 0; changed++; }
        }
      }
    }
    return changed > 0;
  }

  function patchIsMeetGoodShow() {
    var CC = window.CompoundCC || (window.global && window.global.CompoundCC);
    if (!CC || !CC.prototype || typeof CC.prototype.isMeetGoodShow !== "function") return false;
    if (CC.prototype.__localDayPatched) return true;
    var original = CC.prototype.isMeetGoodShow;
    CC.prototype.isMeetGoodShow = function (config) {
      if (!config || (typeof config.day !== "number" && !config.useServerDay)) return original.call(this, config);
      var copy = {};
      for (var key in config) if (key !== "day" && key !== "useServerDay") copy[key] = config[key];
      return original.call(this, copy);
    };
    CC.prototype.__localDayPatched = true;
    return true;
  }

  sanitizeConfig();
  patchIsMeetGoodShow();

  // CompoundCC 是主包里的懒加载系统类，登录后才注册到 window；最多轮询 2 分钟。
  var tries = 0;
  var timer = setInterval(function () {
    tries++;
    var done = patchIsMeetGoodShow();
    sanitizeConfig();
    if (done || tries > 240) clearInterval(timer);
  }, 500);

  window.localCompoundDayAdapterReady = true;
})();
