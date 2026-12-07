(function (global) {
    "use strict";

    /// <summary>封装可取消的一次性时钟，等待期间重复启动不会延后原到期时间。</summary>
    class LocalOneShotTimer {
        /// <summary>创建尚未启动的时钟。</summary>
        constructor() {
            this.handle = null;
        }

        /// <summary>仅在没有待执行回调时启动，到期先解除等待再执行回调。</summary>
        /// <param name="delayMs">非负等待毫秒数。</param>
        /// <param name="callback">本次唯一到期回调。</param>
        /// <returns>启动成功返回true，已有等待返回false。</returns>
        start(delayMs, callback) {
            if (this.handle !== null) return false;
            if (!Number.isFinite(delayMs) || delayMs < 0 || typeof callback !== "function") {
                throw new TypeError("一次性时钟参数无效");
            }
            this.handle = global.setTimeout(() => {
                this.handle = null;
                callback();
            }, delayMs);
            return true;
        }

        /// <summary>取消尚未触发的回调，可在取消后再次启动。</summary>
        cancel() {
            if (this.handle !== null) {
                global.clearTimeout(this.handle);
                this.handle = null;
            }
        }
    }

    global.LocalOneShotTimer = LocalOneShotTimer;
})(window);
