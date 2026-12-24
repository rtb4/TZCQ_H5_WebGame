(function (global) {
    "use strict";

    // 本地静音规则：仅自动化/后台测试会话静音（无头、WebDriver 或显式静音参数），
    // 用户手动打开的可见前端保持正常声音，不劫持 HTML 媒体与 WebAudio。
    function shouldMuteLocalAudio() {
        try {
            if (global.__LOCAL_FORCE_AUDIO_MUTE__ === true || global.__localForceAudioMute === true) {
                return true;
            }
            const locationText = String((global.location && global.location.search) || "")
                + "&" + String((global.location && global.location.hash) || "");
            if (/(?:^|[?&#])(?:mute|muted|muteAudio|localAudioMuted)=(?:1|true|yes|on)(?:&|$)/i.test(locationText)) {
                return true;
            }
            if (global.navigator) {
                if (global.navigator.webdriver === true) {
                    return true;
                }
                if (/\bHeadless(?:Chrome|Edg)\//i.test(String(global.navigator.userAgent || ""))) {
                    return true;
                }
            }
        } catch (error) {
            // 判定失败时按手动前端处理，保持有声。
        }
        return false;
    }

    const localAudioMuted = shouldMuteLocalAudio();
    if (localAudioMuted) {
        try {
            if (global.HTMLMediaElement && global.HTMLMediaElement.prototype) {
                const mediaProto = global.HTMLMediaElement.prototype;
                const originalPlay = mediaProto.play;
                if (typeof originalPlay === "function") {
                    mediaProto.play = function () {
                        try { this.muted = true; this.volume = 0; } catch (error) { /* 忽略不可写媒体状态 */ }
                        return originalPlay.apply(this, arguments);
                    };
                }
                try {
                    const descriptor = Object.getOwnPropertyDescriptor(mediaProto, "volume");
                    if (descriptor && descriptor.set) {
                        Object.defineProperty(mediaProto, "volume", {
                            configurable: true,
                            get: function () { return 0; },
                            set: function () { if (descriptor.set) descriptor.set.call(this, 0); }
                        });
                    }
                } catch (error) { /* 部分环境不可覆盖volume */ }
            }
        } catch (error) { /* 媒体静音失败不影响启动 */ }
        try {
            const nodeProto = global.AudioNode && global.AudioNode.prototype;
            const originalConnect = nodeProto && nodeProto.connect;
            if (typeof originalConnect === "function") {
                nodeProto.connect = function (destination) {
                    try {
                        const context = this.context;
                        if (destination && context && destination === context.destination) {
                            if (!context.__localMuteGain) {
                                const gain = context.createGain();
                                gain.gain.value = 0;
                                originalConnect.call(gain, context.destination);
                                context.__localMuteGain = gain;
                            }
                            return originalConnect.apply(this, [context.__localMuteGain].concat(Array.prototype.slice.call(arguments, 1)));
                        }
                    } catch (error) { /* 回退原始连接 */ }
                    return originalConnect.apply(this, arguments);
                };
            }
        } catch (error) { /* WebAudio静音失败不影响启动 */ }
    }
    global.__localAudioMuted = localAudioMuted;

    // 仅替换渠道 common.js 接口；客户端系统、配置和协议处理保持原样。
    let messageTimer = 0;

    /// <summary>在本地页面显示提示，所有文本使用 textContent，避免把 SDK 参数作为 HTML。</summary>
    /// <param name="message">展示文字。</param>
    function showLocalMessage(message) {
        if (!document.body) {
            return;
        }
        let element = document.getElementById("local-sdk-message");
        if (!element) {
            element = document.createElement("div");
            element.id = "local-sdk-message";
            element.setAttribute("role", "status");
            element.setAttribute("aria-live", "polite");
            element.style.cssText = "position:fixed;left:50%;bottom:32px;transform:translateX(-50%);"
                + "max-width:calc(100% - 48px);padding:12px 18px;background:#202020;color:#fff;"
                + "border:1px solid #666;border-radius:4px;z-index:2147483647;"
                + "font:14px/1.5 sans-serif;white-space:pre-wrap;pointer-events:none;";
            document.body.appendChild(element);
        }
        // 后一次提示替换前一次计时器，不积累覆盖游戏的浮层。
        global.clearTimeout(messageTimer);
        element.textContent = String(message || "");
        element.hidden = false;
        messageTimer = global.setTimeout(function () {
            element.hidden = true;
        }, 6000);
    }

    /// <summary>显示或隐藏入口加载层，不移除游戏画布或其他页面元素。</summary>
    /// <param name="visible">是否显示加载层。</param>
    function setLoadingVisible(visible) {
        // 同时兼容原入口 common.js 和本地启动页的加载层名称。
        ["loadWrap", "local-loading", "loading"].forEach(function (id) {
            const element = document.getElementById(id);
            if (element) {
                element.hidden = !visible;
                element.style.display = visible ? "" : "none";
                element.setAttribute("aria-hidden", visible ? "false" : "true");
            }
        });
    }

    /// <summary>根据真实加载进度更新 DOM；不伪造百分比或提前完成加载。</summary>
    /// <param name="value">零至一百之间的进度。</param>
    /// <param name="text">当前加载阶段文字。</param>
    function showLoadProgress(value, text) {
        const numeric = Number(value);
        if (!Number.isFinite(numeric)) {
            return;
        }
        const percent = Math.min(100, Math.max(0, numeric));
        ["protxt", "local-progress", "local-progress-text", "loading-text"].forEach(function (id) {
            const element = document.getElementById(id);
            if (element) {
                // 本地入口使用 span 显示进度，不能将它当作条形元素设置宽度。
                element.textContent = text == null ? "正在加载 " + Math.round(percent) + "%" : String(text);
            }
        });
        document.querySelectorAll("#progress kbd, #progress2").forEach(function (element) {
            // progress 元素使用 value；原渠道的条形元素使用宽度。
            if (element instanceof HTMLProgressElement) {
                element.max = 100;
                element.value = percent;
            } else {
                element.style.width = percent + "%";
            }
            element.setAttribute("aria-valuenow", String(percent));
        });
    }

    /// <summary>仅在客户端确实注册了回调时返回渠道能力状态。</summary>
    /// <param name="name">客户端创建的全局回调名称。</param>
    /// <param name="value">符合 common.js 约定的返回值。</param>
    function notify(name, value) {
        const callback = global[name];
        if (typeof callback === "function") {
            callback(value);
        }
    }

    /// <summary>提供统一的首阶段未开放提示，不请求原平台或制造成功回调。</summary>
    /// <param name="name">未开放的渠道功能。</param>
    function unavailable(name) {
        showLocalMessage(name + "暂未开放。");
        return false;
    }

    /// <summary>拦截旧渠道支付兜底，余额不足始终停留游戏内且不制造支付成功。</summary>
    /// <returns>表示没有创建外部支付的false。</returns>
    function rejectPayment() {
        showLocalMessage("可用于抵扣的黄金数量不足");
        return false;
    }

    /// <summary>客户端显示场景时隐藏加载层；依据 UserFb 无条件调用的 showGame 接口。</summary>
    function showGame() {
        setLoadingVisible(false);
    }

    /// <summary>返回本地账号页，不使用渠道父窗口和正式服跳转地址。</summary>
    function receiveLogout() {
        global.location.assign("/");
    }

    /// <summary>本地禁用遥测和渠道上报；不注册错误处理器，也不吞掉客户端运行错误。</summary>
    function reportDisabled() {
    }

    // 加载接口只操作 DOM；Egret 库和主包加载及 runEgret 由本地 boot 负责。
    global.showLocalMessage = showLocalMessage;
    global.showLoadProgress = showLoadProgress;
    global.showGame = showGame;
    global.removeLoading = showGame;
    global.startGame = showGame;
    global.hideloadWrap = showGame;
    global.showloadWrap = function () {
        setLoadingVisible(true);
    };

    // 旧 common.js 的报告入口都是可选渠道调用，本地不保存或发送其认证及角色参数。
    // 240246 模块仅在华为入口存在时计算 __assign；保持该可选入口缺省，避免触发缺失 helper。
    [
        "reportSDK", "reportLoaded", "reportError", "reportChat", "reportUnion",
        "roleUp", "enterGame", "createRole", "fightChange", "yuanbaoConsume",
        "enterCreateView", "createRoleStatic", "saveRoleName", "onTutorialFinish",
        "purchaseReport", "gameEventReport", "uploadEvent",
        "cornReport", "setRoleName", "setRoleID", "setServerName", "setServerId",
        "uploadSvrID", "submitUserOnlineTime", "actActiveData"
    ].forEach(function (name) {
        global[name] = reportDisabled;
    });

    // 状态查询按 common.js 约定返回隐藏或关闭，不伪造认证、绑定或支付成功。
    [
        ["isFocus", "isFocusCallback", -1],
        ["isShare", "isShareCallback", -1],
        ["isVerify", "isVerifyCallback", -1],
        ["isPhoneBind", "isPhoneBindBack", -1],
        ["isSdkFcm", "isSdkFcmBack", -1],
        ["isOpenFocus", "isFocusCallback", -1],
        ["isOpenShare", "isOpenShareCallback", 0],
        ["isOpenOnlineService", "onlineServiceCallback", 0],
        ["isShowLogout", "isLogoutCallback", 1]
    ].forEach(function (entry) {
        global[entry[0]] = function () {
            notify(entry[1], entry[2]);
        };
    });
    global.isShowOnlineService = function () {
        return false;
    };
    global.isShowRedirect = function () {
        return false;
    };
    global.isEnableWanbaVip = function () {
        return false;
    };
    global.isShowGameDesktop = function (callback) {
        if (typeof callback === "function") {
            callback(0);
        }
    };
    global.getVipInfo = function () {
        const result = { enabled: false, data: {} };
        notify("getVipInfoCallback", result);
        return result;
    };
    global.getInviteList = function (actorId, callback) {
        if (typeof callback === "function") {
            callback([]);
        }
    };
    global.getClientVersion = function (callback) {
        // 版本号由启动脚本按导入快照写入，不向线上查询更新；回调保持数值类型。
        if (typeof callback === "function") {
            callback(Number(global.localClientVersion) || 0);
        }
    };
    global.getGameNoticeActivity = function (callback) {
        if (typeof callback === "function") {
            callback({ status: 0 });
        }
    };
    global.checkRoleName = function (options, callback) {
        // 沿用 common.js 的本地渠道回调；账号与角色名约束仍由本地服务端校验。
        if (typeof callback === "function") {
            callback(1);
        }
    };

    // 只提供用户主动操作时的提示，不创建 wx、tt、Native 或 SDK 能力对象。
    global.showRecharge = rejectPayment;
    global.createOrder = rejectPayment;
    [
        ["showVerify", "平台实名认证"],
        ["showPhoneBind", "平台手机绑定"],
        ["gmPhoneBind", "平台手机绑定"],
        ["showQRCode", "平台关注"],
        ["share", "平台分享"],
        ["showShare", "平台分享"],
        ["showShareGuide", "平台分享"],
        ["onlineService", "平台客服"],
        ["openCsCenter", "平台客服"],
        ["startChatWeb", "平台客服"],
        ["downLoadMiniClient", "微端下载"],
        ["saveGameDesktop", "保存桌面"],
        ["uploadGuildLogo", "行会图标上传"],
        ["frameOpenUrl", "外部页面"],
        ["navigateToMiniProgram", "外部小程序"],
        ["navigateToScene", "平台场景"],
        ["reportFeedback", "平台反馈"],
        ["submitGiftCode", "礼包兑换"],
        ["openForum", "平台论坛"]
    ].forEach(function (entry) {
        global[entry[0]] = function () {
            return unavailable(entry[1]);
        };
    });
    global.receiveLogout = receiveLogout;
    global.rebackServer = receiveLogout;
    global.switchAccount = receiveLogout;
    global.backPage = receiveLogout;
    global.logout = function (message) {
        showLocalMessage(message || "连接已关闭，请返回账号页重新登录。");
    };
    global.replaceAccount = function () {
        showLocalMessage("账号已在其他连接登录，请返回账号页重新登录。");
    };
    global.connectError = function () {
        showLocalMessage("无法连接本地游戏服务，请查看服务端窗口日志。");
    };
})(window);
