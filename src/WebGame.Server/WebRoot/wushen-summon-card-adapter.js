// 本地单服：武神「召唤」面板把召唤卡算成碎片，解决「背包里有至尊宝却点不动召唤」。
// 现象：武神召唤面板（0→1 星）消耗槽显示头像卡「0/1」+ 灵符 50万，点「召唤」没有任何反应。
// 链路：WuShenUpPanel.updateCost 取 SummonStarUpConfig[1009][1].shardItem = {id:83065, count:1}
//       → needCount = 1 - iBag.getItemCount(BagType.Bag, 83065)；背包里是 83097（至尊宝召唤卡）不是 83065，
//       所以恒为 0/1；checkUp() 为假时 doUp() 直接返回，连 26/3 都不发，服务端日志里也搜不到任何请求。
// 服务端 AddUpConfig[102]（至尊宝礼包）发的就是 83097 召唤卡，配置里 1009 的 shardItem 却是 83065 碎片，
// 两者同名「神〤至尊宝」、用途都是召唤同一尊武神。这里让 83065 的计数并入 83097，其余道具口径不变；
// 服务端 WuShenStarUpHelper.AddShards 已同步支持 0 星时用召唤卡顶替整星碎片。
(function () {
  if (typeof window === "undefined") return;
  if (window.localServerStage !== 2 || location.pathname !== "/game") return;

  // 面板要的碎片编号 → 可等价计入的召唤卡编号（BagType.Bag = 1）。
  var Alias = { 83065: [83097] };
  var BagTypeBag = 1;

  function install() {
    var Bag = window.UserBag || (window.global && window.global.UserBag);
    if (!Bag || typeof Bag.prototype.getItemCount !== "function" ||
        Bag.prototype.__localWuShenSummonCardPatched) return !!Bag;
    var original = Bag.prototype.getItemCount;
    Bag.prototype.getItemCount = function (bagType, itemId) {
      var total = original.apply(this, arguments);
      var alias = Alias[itemId];
      if (alias && bagType === BagTypeBag) {
        for (var index = 0; index < alias.length; index++)
          total += original.call(this, bagType, alias[index]);
      }
      return total;
    };
    Bag.prototype.__localWuShenSummonCardPatched = true;
    return true;
  }

  install();
  var tries = 0;
  var timer = setInterval(function () {
    tries++;
    if (install() || tries > 240) clearInterval(timer);
  }, 500);

  window.localWuShenSummonCardAdapterReady = true;
})();
