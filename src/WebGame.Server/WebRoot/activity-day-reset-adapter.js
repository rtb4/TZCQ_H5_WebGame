// 本地单服：礼包活动的「每日已购次数」在客户端跨日归零。
// 服务端按 UTC+8 日键投影 Daily()，跨日自然就是 0；但客户端 dataMap 里的 dayBuy / dailyData
// 只在收到 25/7 时才更新。跨日那一刻面板常开、或离线重连只补了部分包时，
// 面板会一直显示「已购买」，点下去连 25/2 都不发，表现为：
//   · 开服特惠的光环/时装/灵符/生肖礼包第二天无法购买；
//   · 庆典礼包昨天买过的档位今天仍显示已购买。
// 这里在本地日切后把这两类每日计数归零，购买仍由服务端按日键复核，
// 当日确实买过只会被服务端拒绝，不会多发奖励。
(function () {
  if (typeof window === "undefined") return;
  if (window.localServerStage !== 2 || location.pathname !== "/game") return;

  var t65 = [];   // ActivityType65Data 实例（开服特惠/直购，字段 dayBuy）
  var t2 = [];    // ActivityType2Data 实例（type2 礼包，字段 dailyData）

  function dayKey() {
    var d = new Date();
    return d.getFullYear() * 10000 + (d.getMonth() + 1) * 100 + d.getDate();
  }

  function sweep65(force) {
    var today = dayKey();
    for (var i = t65.length - 1; i >= 0; i--) {
      var data = t65[i];
      if (!data || !data.dataMap) { t65.splice(i, 1); continue; }
      if (!force && data.__localDay === today) continue;
      data.__localDay = today;
      for (var key in data.dataMap) {
        var gift = data.dataMap[key];
        if (gift && typeof gift.dayBuy === "number" && gift.dayBuy > 0) gift.dayBuy = 0;
      }
    }
  }

  function sweep2(force) {
    var today = dayKey();
    for (var i = t2.length - 1; i >= 0; i--) {
      var data = t2[i];
      if (!data || !data.dailyData) { t2.splice(i, 1); continue; }
      if (!force && data.__localDay === today) continue;
      data.__localDay = today;
      for (var index in data.dailyData) {
        if (typeof data.dailyData[index] === "number" && data.dailyData[index] > 0) data.dailyData[index] = 0;
      }
    }
  }

  function dataClass(ccName) {
    var cc = window[ccName];
    return cc && cc.prototype ? cc.prototype.dataCls : null;
  }

  function patchData(cls, bucket, extraReset) {
    if (!cls || !cls.prototype) return false;
    var proto = cls.prototype;
    if (typeof proto.init !== "function" || proto.__localDayPatched) return proto.__localDayPatched === true;
    var originalInit = proto.init;
    proto.init = function (reader) {
      var result = originalInit.call(this, reader);
      this.__localDay = dayKey();
      if (bucket.indexOf(this) < 0) bucket.push(this);
      if (extraReset) extraReset(this);
      return result;
    };
    proto.__localDayPatched = true;
    // 面板分组（可买/已售罄）在 getNowCfgArr 里按 dayBuy 分好，归零必须发生在分组之前。
    if (typeof proto.getNowCfgArr === "function" && !proto.__localCfgPatched) {
      var originalCfg = proto.getNowCfgArr;
      proto.getNowCfgArr = function () {
        sweep65(false);
        sweep2(false);
        return originalCfg.apply(this, arguments);
      };
      proto.__localCfgPatched = true;
    }
    return true;
  }

  function patchItem(cls) {
    if (!cls || !cls.prototype) return false;
    var proto = cls.prototype;
    if (proto.__localDayReset) return true;
    var names = ["dataChanged", "onTapBuy"];
    for (var i = 0; i < names.length; i++) {
      if (typeof proto[names[i]] !== "function") continue;
      proto[names[i]] = (function (original) {
        return function () {
          // 只按真实日切归零，不做强制清零：当天买完后服务端推回的 1/1 必须原样显示。
          sweep65(false);
          sweep2(false);
          return original.apply(this, arguments);
        };
      })(proto[names[i]]);
    }
    proto.__localDayReset = true;
    return true;
  }

  function patchAll() {
    var a = patchData(window.ActivityType65Data || dataClass("ActivityType65CC"), t65, null);
    var b = patchData(window.ActivityType2Data || dataClass("ActivityType2CC"), t2, null);
    patchItem(window.OSATarget65Item);
    patchItem(window.OSATarget65Item2);
    patchItem(window.OSAGuoZhanDailyGiftItem);
    return a && b;
  }

  patchAll();
  // 活动类是主包里的懒加载系统类，登录后才挂到 window；最多轮询 3 分钟。
  var tries = 0;
  var timer = setInterval(function () {
    tries++;
    var done = patchAll();
    sweep65(false);
    sweep2(false);
    if ((done && tries > 20) || tries > 360) clearInterval(timer);
  }, 500);

  window.localActivityDayResetAdapterReady = true;
})();
