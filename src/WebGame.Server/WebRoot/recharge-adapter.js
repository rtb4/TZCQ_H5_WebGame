(function (global) {
    "use strict";
    if (global.localServerStage !== 2 || global.location.pathname !== "/game") return;
    const recharge = global.Recharge && global.Recharge.prototype;
    const bag = global.UserBag && global.UserBag.prototype;
    const socket = global.GameSocket && global.GameSocket.prototype;
    const confirm = global.RechargeUseItemWin && global.RechargeUseItemWin.prototype;
    const shop = global.Shop && global.Shop.prototype;
    if (!recharge || typeof recharge.sendCheckRecharge !== "function" ||
        !bag || typeof bag.sendOneYuanItem !== "function" ||
        !socket || typeof socket.dispatch !== "function" ||
        !confirm || typeof confirm.open !== "function" ||
        !shop || typeof shop.getPhpCostData !== "function") {
        throw new Error("本地抵扣适配与固定客户端不匹配");
    }
    const coinIds = [270092, 270085, 270086];
    const insufficient = "可用于抵扣的黄金数量不足";
    let pending = null;
    let authorizedSend = false;

    /// <summary>显示真实失败原因，不创建支付订单或支付成功回调。</summary>
    /// <param name="text">需要展示的普通提示。</param>
    function notice(text) {
        if (typeof global.TipsFail === "function") global.TipsFail(text);
        else if (typeof global.showLocalMessage === "function") global.showLocalMessage(text);
    }

    /// <summary>仅统计普通背包与乾坤袋，和服务端抵扣材料范围一致。</summary>
    /// <param name="id">抵扣道具编号。</param><returns>两个容器的真实总数。</returns>
    function countCoin(id) {
        const items = global.UserBag.ins();
        return items.getItemCount(1, id) + items.getItemCount(8, id);
    }

    /// <summary>按整单金额选择足额的单一币种，三类余额不混合抵扣。</summary>
    /// <param name="amount">本次完整费用。</param><returns>足额道具编号，余额不足返回零。</returns>
    function selectCoin(amount) {
        if (!Number.isSafeInteger(amount) || amount < 1) return 0;
        return coinIds.find(function (id) { return countCoin(id) >= amount; }) || 0;
    }

    /// <summary>取得已经由固定客户端加载的配置，不请求原服或修改采集对象。</summary>
    /// <returns>本地内存配置入口。</returns>
    function config() {
        return global.iConf || global.GlobalConfig;
    }

    /// <summary>清除指定购买的等待状态，旧回调不能清掉另一笔新请求。</summary>
    /// <param name="request">需要结束的准确请求对象。</param>
    function finish(request) {
        if (!request || pending !== request) return;
        global.clearTimeout(request.timer);
        pending = null;
    }

    /// <summary>为当前阶段设置一次性超时；超时只解除界面等待，从不重发购买。</summary>
    /// <param name="request">准确请求。</param><param name="phase">等待阶段。</param>
    /// <param name="milliseconds">最大等待时间。</param>
    function waitFor(request, phase, milliseconds) {
        global.clearTimeout(request.timer);
        request.phase = phase;
        request.timer = global.setTimeout(function () {
            if (pending !== request || request.phase !== phase) return;
            finish(request);
            global.ViewManager.ins().close("RechargeUseItemWin");
            if (phase === "sending") notice("购买结果尚未确认，请核对余额和奖励后再操作");
            else if (phase === "checking") notice("购买检查超时，请重新操作");
        }, milliseconds);
    }

    /// <summary>核对完整协议三元组，忽略已经取消或超时的检查结果。</summary>
    /// <param name="request">待处理请求。</param><param name="payId">支付编号。</param>
    /// <param name="type">充值类型。</param><param name="param">原生附加参数。</param>
    /// <returns>三元组是否完全一致。</returns>
    function matches(request, payId, type, param) {
        return request && request.payId === payId && request.type === type && request.param === param;
    }

    /// <summary>保留原生确认皮肤并将外部购买按钮替换为取消，确认时再次验证准确币种。</summary>
    /// <param name="request">通过服务端检查或准确Shop41入口的请求。</param>
    /// <param name="itemId">本次确认展示的道具。</param><param name="amount">完整费用。</param>
    function openConfirmation(request, itemId, amount) {
        request.itemId = itemId;
        request.amount = amount;
        waitFor(request, "confirm", 120000);
        global.ViewManager.ins().open("RechargeUseItemWin", function () {
            finish(request);
            global.ViewManager.ins().close("RechargeUseItemWin");
        }, function () {
            if (pending !== request || request.phase !== "confirm") return;
            const selected = request.shop41 ? itemId : selectCoin(amount);
            // 数量或优先币种变化必须重新确认，不能暗中换扣另一类资产。
            if (selected !== itemId || countCoin(itemId) < amount) {
                finish(request);
                global.ViewManager.ins().close("RechargeUseItemWin");
                notice(selected ? "抵扣道具数量已变化，请重新确认购买" : insufficient);
                return;
            }
            waitFor(request, "sending", 20000);
            try {
                if (request.shop41) global.Shop.ins().sendBuyLimit(41, request.param % 1000, 1);
                else {
                    authorizedSend = true;
                    global.UserBag.ins().sendOneYuanItem(request.payId, request.param, request.type, itemId);
                }
                global.ViewManager.ins().close("RechargeUseItemWin");
            } catch (error) {
                finish(request);
                throw error;
            } finally {
                authorizedSend = false;
            }
        }, countCoin(itemId), amount, itemId);
    }

    /// <summary>串行申请准确商品资格，本地抵扣规则覆盖原客户端的外付及禁抵扣标志。</summary>
    /// <param name="payId">真实支付编号。</param><param name="type">真实充值类型。</param>
    /// <param name="param">真实附加参数，不是人民币金额。</param>
    recharge.showReCharge = function (payId, type, param) {
        type = type === undefined ? 0 : type;
        param = param === undefined ? 0 : param;
        if (pending) {
            // 兜底清理：如果上一笔的定时器因为切场景或脚本重载没跑，旧请求会一直挡住
            // 后续点击，玩家看到的就是“充值按钮怎么点都没反应”。
            if (Date.now() - (pending.at || 0) > 180000) finish(pending);
            else {
                notice("请先完成当前购买");
                return;
            }
        }
        if (![payId, type, param].every(Number.isSafeInteger)) {
            notice("购买参数无效");
            return;
        }
        const request = { payId: payId, type: type, param: param, timer: 0, at: Date.now() };
        pending = request;
        // 活动商店借用充值确认皮肤，实际仍走Shop41，不能转成3/19直购。
        if (type === 29 && Math.floor(param / 1000) === 41) {
            const rows = config().LimitStoreConfig[41];
            const row = rows && rows[param % 1000];
            const cost = row && row.costInfo && row.costInfo[0];
            if (!row || row.payId !== payId || !cost || !Number.isSafeInteger(cost.count) || cost.count < 1) {
                finish(request);
                notice("商店商品配置无效");
                return;
            }
            request.shop41 = true;
            openConfirmation(request, cost.id, cost.count);
            return;
        }
        waitFor(request, "checking", 15000);
        try {
            this.sendCheckRecharge(payId, type, param);
        } catch (error) {
            finish(request);
            throw error;
        }
    };

    /// <summary>只接受当前准确检查的响应，失败提示继续由服务端原生通知负责。</summary>
    /// <param name="data">固定S27/110检查结果。</param>
    recharge.checkRecharge = function (data) {
        const request = pending;
        if (!matches(request, data.payId, data.rechargeType, data.param) || request.phase !== "checking") return;
        if (!data.canBuy) finish(request);
        else this.doShowRecharge(data.payId, data.rechargeType, data.param);
    };

    /// <summary>按服务端认可的人民币面值选币，余额不足只显示固定消息。</summary>
    /// <param name="payId">准确支付编号。</param><param name="type">准确充值类型。</param>
    /// <param name="param">准确附加参数。</param>
    recharge.doShowRecharge = function (payId, type, param) {
        const request = pending;
        if (!matches(request, payId, type, param) || request.phase !== "checking") return;
        const entry = this.getRechargeConfig(payId);
        const amount = entry && entry.rmb;
        const itemId = selectCoin(amount);
        if (!itemId) {
            finish(request);
            notice(Number.isSafeInteger(amount) && amount > 0 ? insufficient : "购买价格配置无效");
            return;
        }
        openConfirmation(request, itemId, amount);
    };

    const sendItem = bag.sendOneYuanItem;
    /// <summary>拒绝绕过当前确认的旧iOS直购分支，不伪造未接通礼包发货。</summary>
    /// <param name="payId">支付编号。</param><param name="param">附加参数。</param>
    /// <param name="type">充值类型。</param><param name="itemId">确认的抵扣道具。</param>
    bag.sendOneYuanItem = function (payId, param, type, itemId) {
        if (!authorizedSend || !matches(pending, payId, type, param) || pending.itemId !== itemId) {
            notice("该礼包购买业务尚未开放");
            return;
        }
        return sendItem.apply(this, arguments);
    };

    const confirmationOpen = confirm.open;
    /// <summary>准确说明本次抵扣与真充规则，黄金复购仅等额换购不再次累计。</summary>
    /// <param name="pay">原生取消回调。</param><param name="use">准确抵扣确认回调。</param>
    /// <param name="owned">所选币种持有量。</param><param name="amount">本次费用。</param>
    /// <param name="itemId">本次币种。</param>
    confirm.open = function (pay, use, owned, amount, itemId) {
        confirmationOpen.apply(this, arguments);
        if (this.btn_buy) this.btn_buy.label = "取消";
        if (!pending || pending.shop41 || !this.lab_desc) return;
        const repeat = pending.type === 27 && global.Recharge.ins().getGoldResetMarkByIndex(pending.param);
        this.lab_desc.text = repeat ? "确认抵扣？本档复购仅等额换黄金，不累计真充"
            : "确认抵扣购买？本次购买成功后将累计真充额度";
    };
    const confirmationClose = confirm.close;
    /// <summary>关闭未确认窗口时撤销等待；已经发出的交易继续等待真实服务端状态。</summary>
    confirm.close = function () {
        if (pending && pending.phase === "confirm") finish(pending);
        return confirmationClose.apply(this, arguments);
    };

    const dispatch = socket.dispatch;
    /// <summary>沿用全部原生解码；成功只认保存后的充值状态，个人错误通知仅解除等待。</summary>
    /// <param name="system">系统号。</param><param name="message">消息号。</param>
    /// <param name="reader">原生正文读取器，不改变其读取位置。</param>
    socket.dispatch = function (system, message, reader) {
        const request = pending;
        let directNotice = false;
        if (system === 30 && message === 4 && reader && reader.length - reader.position >= 8) {
            const bytes = reader.bytes;
            const offset = bytes.byteOffset + reader.position;
            // 中心提示mode2来自本账号请求；全服公告mode16不能解除购买等待。
            directNotice = new DataView(bytes.buffer, offset, 8).getInt32(4, true) === 2;
        }
        const result = dispatch.apply(this, arguments);
        if (request && request === pending && request.phase === "sending" &&
            (system === 27 && message === 75 || request.shop41 && system === 16 && message === 14 || directNotice)) {
            finish(request);
        }
        return result;
    };
    const offline = socket.postOffline;
    /// <summary>连接断开立即释放界面等待，重连后的库存和充值状态仍以服务端为准。</summary>
    socket.postOffline = function () {
        if (pending) {
            finish(pending);
            global.ViewManager.ins().close("RechargeUseItemWin");
        }
        return offline.apply(this, arguments);
    };
    socket.postOffline.funcallname = offline.funcallname;

    const configLoaded = global.GameApp.prototype.postConfigLoadComplete;
    /// <summary>只修正内存中的绑定黄金说明，采集对象与原始客户端保持只读。</summary>
    global.GameApp.prototype.postConfigLoadComplete = function () {
        const items = config().ItemConfig;
        const bound = items && items[270092];
        if (bound && typeof bound.desc === "string") {
            bound.desc = bound.desc.replace("但无法计入充值额度", "抵扣购买成功后计入真充额度");
        }
        return configLoaded.apply(this, arguments);
    };
    global.GameApp.prototype.postConfigLoadComplete.funcallname = configLoaded.funcallname;

    const goldPanel = global.GoldChargePanel.prototype;
    const goldOpen = goldPanel.open;
    /// <summary>黄金页明确首购与复购差异，余额只展示可用于抵扣的两个容器。</summary>
    goldPanel.open = function () {
        const result = goldOpen.apply(this, arguments);
        this.desc.text = "每档首购计真充并发放首购奖励；复购仅等额换购黄金，不再累计真充";
        return result;
    };
    /// <summary>使用和实际扣款一致的主包与乾坤袋黄金余额。</summary>
    goldPanel.updateGold = function () {
        if (this.goldNum) this.goldNum.text = "黄金：" + countCoin(270085);
    };

    const dailyGiftPanel = global.OSATarget65Panel_1.prototype;
    const updateDailyGift = dailyGiftPanel.updateAllPay;
    /// <summary>每次状态同步重新读取当天合集位，避免昨日已领缓存阻止跨日恢复购买入口。</summary>
    dailyGiftPanel.updateAllPay = function () {
        this.isAllPay = false;
        this.allPayG.visible = true;
        return updateDailyGift.apply(this, arguments);
    };

    const chargeRenderer = global.ChargeItemRenderer.prototype;
    const chargeRefresh = chargeRenderer.refreshInfo;
    /// <summary>普通充值只展示真实首购或复购奖励，不将amount和award展示字段当成额外发货。</summary>
    chargeRenderer.refreshInfo = function () {
        const result = chargeRefresh.apply(this, arguments);
        if (!this.data || !this.data.id) return result;
        const provider = this.list_reward && this.list_reward.dataProvider;
        const rewards = provider && provider.source || [];
        const lingfu = rewards.reduce(function (sum, reward) {
            return sum + (reward.type === 0 && reward.id === 2 ? reward.count : 0);
        }, 0);
        const first = !this.cc.getOrderByIndex(this.data.id);
        this.gain0.text = lingfu ? String(lingfu) : "礼包";
        this.gain1.text = first ? "首购奖励" : "复购奖励";
        this.eZS.text = "";
        this.eYB.text = lingfu ? String(lingfu) : "";
        return result;
    };

    /// <summary>为商城报价附加本地抵扣标记，保留原价及原生PHP报价字段。</summary>
    /// <param name="cost">服务端报价或配置中的准确费用。</param>
    /// <returns>独立费用对象，非三币价格沿用原对象。</returns>
    function voucherCost(cost) {
        if (!cost || cost.type !== 1 || !coinIds.includes(cost.id) || cost.count <= 0) return cost;
        return Object.assign({}, cost, {
            id: selectCoin(cost.count) || cost.id, isPhP: true, localVoucher: true
        });
    }

    const phpCost = shop.getPhpCostData;
    /// <summary>让原生PHP商品与普通黄金商品采用同一抵扣报价语义。</summary>
    /// <param name="row">准确商店配置行。</param><returns>原始报价结构的独立抵扣费用列表。</returns>
    shop.getPhpCostData = function (row) {
        const result = phpCost.apply(this, arguments);
        return Object.assign({}, result, { cost: result.cost.map(voucherCost) });
    };
    const shopItemData = global.ShopLimitBItemData;
    const getCostData = shopItemData.getCostData;
    /// <summary>普通黄金价格也读取服务端报价，避免只有phpSet商品更新抵扣币种。</summary>
    /// <param name="row">当前商品配置行。</param><returns>费用和原生展示标签。</returns>
    shopItemData.getCostData = function (row) {
        const result = getCostData.apply(this, arguments);
        if (!result.cost || result.cost.length !== 1) return result;
        const original = result.cost[0];
        if (!original || original.type !== 1 || !coinIds.includes(original.id)) return result;
        const quote = global.Shop.ins().getPhpCostData(row).cost;
        return Object.assign({}, result, { cost: [voucherCost(quote[0] || original)] });
    };

    const shopRenderer = global.ShopBaseRenderItem.prototype;
    const buyGoods = shopRenderer.doSomeThing;
    /// <summary>三币商品按整单选币，其他商品保留原生购买、特殊条件与提示。</summary>
    shopRenderer.doSomeThing = function () {
        const row = this.data;
        const price = row.phpSet ? global.Shop.ins().getPhpCostData(row).cost[0]
            : shopItemData.getCostData(row).cost[0];
        if (!price || !price.localVoucher) return buyGoods.apply(this, arguments);
        const store = global.Shop.ins();
        const state = store.getLimitItemData(row.shopType, row.index);
        if (!state.checkCanBuyItem(true)) return;
        // 捕获准确配置行和单价；列表更新不能把已打开窗口改成另一件商品。
        const cost = voucherCost(price);
        global.ViewManager.ins().open("ComBuyTipWin", row.goods[0], cost,
            state.getMaxBuyNum(), function (quantity) {
                const amount = cost.count * quantity;
                const itemId = selectCoin(amount);
                if (!itemId) {
                    notice(insufficient);
                    return;
                }
                if (cost.id !== itemId) {
                    notice("抵扣道具数量已变化，请重新确认购买");
                    return;
                }
                store.sendBuyLimit(row.shopType, row.index, quantity);
            }, this, row.limit);
    };
    const stepper = global.SteppingView.prototype;
    const stepView = stepper.updateView;
    /// <summary>数量变化时展示整单实际使用的币种和费用，不能沿用单件报价的优先币。</summary>
    stepper.updateView = function () {
        if (this.costPrice && this.costPrice.localVoucher) {
            const itemId = selectCoin(this.costPrice.count * this.num);
            this.costPrice.id = itemId || coinIds[0];
        }
        return stepView.apply(this, arguments);
    };
    const maximum = stepper.getBuyNum;
    /// <summary>可购买数量由足额单币最大余额决定，仓库、其他专用袋和三币余额之和均不参与。</summary>
    /// <returns>与服务端10000件硬上限及配置限购一致的数量。</returns>
    stepper.getBuyNum = function () {
        if (!this.costPrice || !this.costPrice.localVoucher) return maximum.apply(this, arguments);
        let count = Math.min(10000, Math.floor(Math.max.apply(null, coinIds.map(countCoin)) / this.costPrice.count));
        if (this.maxBuy >= 0) count = Math.min(count, this.maxBuy);
        if (this.onceMaxNum > 0) count = Math.min(count, this.onceMaxNum);
        return count;
    };
    const shopPanel = global.ShopBasePanel.prototype;
    const updateEvents = shopPanel.updateListFun;
    /// <summary>服务端重报价后刷新当前商城列表，保留原有限购和充值观察者。</summary>
    /// <returns>包含原生PHP报价通知的完整观察方法列表。</returns>
    shopPanel.updateListFun = function () {
        return updateEvents.apply(this, arguments).concat([global.Shop.ins().postPhpShop]);
    };
    const priceItem = global.PriceItemRender.prototype;
    const priceChanged = priceItem.dataChanged;
    /// <summary>商城余额栏使用可实际抵扣的主包和乾坤袋数量，禁止图标在黄金与绑定黄金间自动替换。</summary>
    priceItem.dataChanged = function () {
        if (!this.data || this.data.type !== 1 || !coinIds.includes(this.data.id)) {
            return priceChanged.apply(this, arguments);
        }
        this.price.setData({
            type: 1, id: this.data.id, count: countCoin(this.data.id), isPhP: true
        });
    };
    // 圣魂附体礼包：原生 HolySoulPossessionGiftWin.open 直接读 dataMap[type].buyMap，
    // 服务端状态包尚未到达或该类型未下发时 dataMap[type] 为 undefined，打开界面即抛
    // "Cannot read properties of undefined (reading 'buyMap')"。在打开前补齐一个空的
    // RechargeRewardData 形状，保留已下发的真实状态，仅兜底缺失类型。
    const holyGift = global.HolySoulPossessionGiftWin && global.HolySoulPossessionGiftWin.prototype;
    if (holyGift && typeof holyGift.open === "function") {
        const holyOpen = holyGift.open;
        holyGift.open = function () {
            const rewardSys = this.sys;
            const type = this.type;
            if (rewardSys && rewardSys.dataMap && type !== undefined && !rewardSys.dataMap[type]) {
                rewardSys.dataMap[type] = {
                    type: type, buyMap: {}, getMap: {}, buyTimeMap: {},
                    boughtStateById: function () { return false; },
                    gotStateById: function () { return false; },
                    preLimitEnough: function () { return true; }
                };
            }
            return holyOpen.apply(this, arguments);
        };
        holyGift.open.funcallname = holyOpen.funcallname;

        // AddUp70的properyLimit是id=55「肉身成圣套装阶」，本地服没有接入该表现属性，
        // 原生updateView里checkPropLimit恒false会把buyGrp整组隐藏，表现为李靖等礼包
        // “窗口能打开但没有购买按钮”。这里只修正本地未接入的属性门槛，仍严格按照
        // 客户端preLimit(上一档购买态)与已购买状态决定按钮，不绕过服务端购买校验。
        const holyUpdate = holyGift.updateView;
        if (typeof holyUpdate === "function") {
            holyGift.updateView = function () {
                const result = holyUpdate.apply(this, arguments);
                if (this.type !== 70 || !this.buyGrp || !this.tipLab) return result;
                const data = this.sys && this.sys.dataMap && this.sys.dataMap[this.type];
                if (!data) return result;
                const enough = typeof data.preLimitEnough !== "function" ||
                    data.preLimitEnough(this.currIndex, true);
                const bought = typeof data.boughtStateById === "function" &&
                    data.boughtStateById(this.currIndex);
                if (enough && !bought) {
                    this.buyGrp.visible = true;
                    this.tipLab.visible = false;
                }
                return result;
            };
            holyGift.updateView.funcallname = holyUpdate.funcallname;
        }

        const holyBuy = holyGift.onBuyBtn;
        if (typeof holyBuy === "function") {
            holyGift.onBuyBtn = function () {
                if (this.type !== 70) return holyBuy.apply(this, arguments);
                const row = config().AddUpConfig && config().AddUpConfig[70] &&
                    config().AddUpConfig[70][this.currIndex];
                const data = this.sys && this.sys.dataMap && this.sys.dataMap[70];
                if (!row || !row.payId) return holyBuy.apply(this, arguments);
                if (data && typeof data.boughtStateById === "function" &&
                    data.boughtStateById(this.currIndex)) return holyBuy.apply(this, arguments);
                if (data && typeof data.preLimitEnough === "function" &&
                    !data.preLimitEnough(this.currIndex, true)) {
                    notice("请先激活上一阶圣魂附体礼包");
                    return;
                }
                // 与原生onBuyBtn同一支付参数，跳过本地未接入的id=55属性检查；
                // 服务端仍会重新核对档位、前置档和重复购买。
                global.Recharge.ins().showReCharge(row.payId, 12, 10000 * 70 + this.currIndex);
            };
            holyGift.onBuyBtn.funcallname = holyBuy.funcallname;
        }
    }
    // 幸运金锤礼包：GodWordKingGiftWin.updateView 直接读 dataMap[57].preLimitEnough，
    // 状态包晚到或类型缺失时会抛 Cannot read properties of undefined。打开前补空壳，
    // 不覆盖已下发的真实状态，也不绕过服务端的重复购买校验。
    const kingGift = global.GodWordKingGiftWin && global.GodWordKingGiftWin.prototype;
    if (kingGift && typeof kingGift.open === "function") {
        const kingOpen = kingGift.open;
        kingGift.open = function () {
            const rewardSys = this.sys;
            const type = this.type;
            if (rewardSys && rewardSys.dataMap && type !== undefined && !rewardSys.dataMap[type]) {
                rewardSys.dataMap[type] = {
                    type: type, buyMap: {}, getMap: {}, buyTimeMap: {},
                    boughtStateById: function () { return false; },
                    gotStateById: function () { return false; },
                    preLimitEnough: function () { return true; }
                };
            }
            return kingOpen.apply(this, arguments);
        };
        kingGift.open.funcallname = kingOpen.funcallname;
    }
    // 神光之躯/天使契约(AddUp54)、弑神之力/恶魔契约(AddUp55)礼包窗口 updateView 直接读
    // dataMap[54/55].preLimitEnough，状态包晚到或类型缺失时抛 Cannot read properties of undefined，
    // 表现为"契约无法购买"。打开前补空壳，不覆盖已下发真实状态、不绕过服务端重复购买校验。
    // 武王好礼(61)、亿倍返利(59)同为AddUp直购，按通用组号一并补壳。
    const pullAddUpGiftWins = [
        global.GodBodyGiftWin, global.KillGodGiftWin,
        global.GodWordBodyGiftWin, global.RechargeAddUpGiftWin
    ];
    pullAddUpGiftWins.forEach(function (win) {
        const proto = win && win.prototype;
        if (!proto || typeof proto.open !== "function") return;
        const originalOpen = proto.open;
        proto.open = function () {
            const rewardSys = this.sys;
            const type = this.type;
            if (rewardSys && rewardSys.dataMap && type !== undefined && !rewardSys.dataMap[type]) {
                rewardSys.dataMap[type] = {
                    type: type, buyMap: {}, getMap: {}, buyTimeMap: {},
                    boughtStateById: function () { return false; },
                    gotStateById: function () { return false; },
                    preLimitEnough: function () { return true; }
                };
            }
            return originalOpen.apply(this, arguments);
        };
        proto.open.funcallname = originalOpen.funcallname;
    });
    // 黄金充值（GoldChargeItemRenderer）/元宝充值（TokenReChargeItem）档位卡片：
    // 原生 onTap 里第一句是“evt.target === this.img_click 才购买”，而卡片上的
    // “12元/充值”是叠在图片之上的文本对象，玩家点在数字或文字上时 evt.target 是
    // 文本而不是 img_click，onTap 直接返回，表现就是充值档位怎么点都没反应（点击热区
    // 只有那张图）。这里把事件目标临时换成 img_click 再交给原生，让钛原逻辑自己去取
    // payId/type/param，既不重复下单也不改皮肤。
    [global.GoldChargeItemRenderer, global.TokenReChargeItem].forEach(function (renderer) {
        const proto = renderer && renderer.prototype;
        if (!proto || typeof proto.onTap !== "function") return;
        const nativeTap = proto.onTap;
        proto.onTap = function (event) {
            const click = this.img_click;
            if (!event || event.target === click) {
                nativeTap.call(this, event);
                return;
            }
            // event.target 临时置为热区图；皮肤若根本没有 img_click 部件，两边同为
            // undefined，原生那句 target===img_click 同样成立，购买分支照常进入。
            const target = event.target;
            event.target = click;
            try {
                nativeTap.call(this, event);
            } finally {
                event.target = target;
            }
        };
        proto.onTap.funcallname = nativeTap.funcallname;
    });
    // 超值豪礼（LeftPayGuideWin）：MiscConfig.payGuideInfo1/2/3 指向 RechargeItemsConfig 的 5/6/7，
    // 而这张表只有 1~6 档，第三张引导面板的 o.id=7 取不到行，原生 open 里 h 为 undefined，
    // 奖励列表与“需充值多少元”都停在空白，看着就像“面板坏了”。
    // 引导面板只做展示和跳转充值，所以缺档时临时借用同档真实商品（7=300元档=2）跑完原生 open，
    // 结束后立刻删掉覆盖，充值界面不会凭空多出一个可购买档位。
    const guide = global.LeftPayGuideWin && global.LeftPayGuideWin.prototype;
    if (guide && typeof guide.open === "function") {
        const nativeGuideOpen = guide.open;
        guide.open = function (index) {
            const conf = global.iConf;
            const info = conf && conf.MiscConfig ? conf.MiscConfig["payGuideInfo" + index] : null;
            const table = conf && conf.RechargeItemsConfig;
            if (!info || !table || table[info.id]) {
                nativeGuideOpen.apply(this, arguments);
                return;
            }
            const fallback = table[2];
            if (!fallback) {
                nativeGuideOpen.apply(this, arguments);
                return;
            }
            table[info.id] = fallback;
            try {
                nativeGuideOpen.apply(this, arguments);
            } finally {
                delete table[info.id];
            }
        };
        guide.open.funcallname = nativeGuideOpen.funcallname;
        // 面板上的「立即领取」在固定客户端里是 gainItemTap(payGuideInfo*.gain=77)，即“去充值”，
        // 不是领奖按钮。档位首充奖在购买瞬间已经进背包，所以该档已买过时再点它会莫名跳一次充值；
        // 这里把已购档位改成明确提示，未购档位仍按原生跳到充值界面。
        const nativeGuideTap = guide.onTouchTap;
        if (typeof nativeGuideTap === "function") {
            guide.onTouchTap = function (event) {
                const info = this.data;
                const conf = global.iConf;
                const table = conf && conf.RechargeItemsConfig;
                if (!event || event.target !== this.btnGet || !info || !table) {
                    nativeGuideTap.call(this, event);
                    return;
                }
                const index = table[info.id] ? info.id : (table[2] ? 2 : 0);
                const system = global.Recharge && global.Recharge.ins();
                if (index && system && typeof system.getOrderByIndex === "function" &&
                    system.getOrderByIndex(index)) {
                    // 首购奖已随订单发放，重复点击只提示，不再二次跳转或重复发奖。
                    notice("该档首充奖励已发放到背包，无需再次领取");
                    this.CLOSE();
                    return;
                }
                nativeGuideTap.call(this, event);
            };
            guide.onTouchTap.funcallname = nativeGuideTap.funcallname;
        }
    }
    global.localRechargeAdapterReady = true;
})(window);
