(function (global) {
    "use strict";
    // 一、主界面「榜」按钮的图标（用图集原生 main_web_rank 补上缺失纹理）。
    // 二、排行榜右侧页签切换后的第四列数值与表头（攻击/魔法/道术按 rankVal 显示）。
    //
    // 2026-12-22 产品口径：主界面「排行榜」按钮要保留。血球框左下角那个圆槽本来就是它托底，
    // 摘掉后只剩一个黑圆更难看。本适配只做一件事：把按钮里的图标层换成图集原生「榜」图标
    // （main_webversion.png 精灵区 1911,406,56x55 = main_web_rank）。
    // 原因：客户端按 iconSeet9_json.main_web_rank 这个纹理名申请贴图，本地图集没有这条帧，
    // 请求 404 后图标层是空的；原来服务端拿一张自绘铭文顶上，和原生风格不一致。
    if (!global || global.location.pathname !== "/game") return;
    global.localRankIconReady = true;

    var reported = false;
    function report(text) {
        if (reported) return;
        reported = true;
        try {
            var request = global.fetch("/api/client-diag", {
                method: "POST",
                headers: { "Content-Type": "text/plain;charset=UTF-8" },
                body: String(text).slice(0, 600),
                keepalive: true
            });
            if (request && typeof request.catch === "function") request.catch(function () { });
        } catch (e) { /* 诊断失败不影响游戏 */ }
    }

    var ICON_X = 1911, ICON_Y = 406, ICON_W = 56, ICON_H = 55;
    var iconTexture = null;
    var buildPending = false;
    var buildFailed = false;

    function sheetUrl() {
        var table = global.verData || {};
        var version = table["resource/sheet/main_webversion.png"] || "1372";
        return "/h32/" + version + "/resource/sheet/main_webversion.png";
    }

    function buildIconTexture(callback) {
        if (iconTexture) { callback(iconTexture); return false; }
        if (buildPending || buildFailed) return false;
        buildPending = true;
        global.fetch(sheetUrl(), { cache: "force-cache" })
            .then(function (response) {
                if (!response.ok) throw new Error("图集返回 " + response.status);
                return response.blob();
            })
            .then(function (blob) { return global.createImageBitmap(blob); })
            .then(function (bitmap) {
                var canvas = global.document.createElement("canvas");
                canvas.width = ICON_W;
                canvas.height = ICON_H;
                canvas.getContext("2d").drawImage(bitmap, ICON_X, ICON_Y, ICON_W, ICON_H, 0, 0, ICON_W, ICON_H);
                var texture = new global.egret.Texture();
                texture._setBitmapData(new global.egret.BitmapData(canvas));
                iconTexture = texture;
                buildPending = false;
                callback(texture);
            })
            .catch(function (error) {
                buildPending = false;
                buildFailed = true;
                report("排行榜图标取图失败：" + error);
            });
        return true;
    }

    // 排行榜按钮 = id 12、尺寸约 44x44 的圆钮，挂在主界面 HUD 里（血球面板左下角）。
    function findRankButton(stage) {
        var found = null;
        (function walk(node, depth) {
            if (!node || depth > 16 || found) return;
            var id = null;
            try { id = node.id; } catch (e) { id = null; }
            if (id === 12 && node.width <= 70 && node.height <= 70) { found = node; return; }
            var children = node.$children || [];
            for (var i = 0; i < children.length && !found; i++) walk(children[i], depth + 1);
        })(stage, 0);
        return found;
    }

    function isIconLayer(child, button) {
        if (!child) return false;
        if (child.constructor && child.constructor.name !== "i") return false;   // eui.Image
        if (child.width < button.width - 8 || child.height < button.height - 8) return false;
        return true;
    }

    var applied = 0;
    function refreshRankIcon() {
        var stage = global.egret && global.egret.MainContext && global.egret.MainContext.instance &&
            global.egret.MainContext.instance.stage;
        if (!stage) return 0;
        var button = findRankButton(stage);
        if (!button) return 0;
        var changed = 0;
        buildIconTexture(function (texture) {
            var kids = button.$children || [];
            for (var i = 0; i < kids.length; i++) {
                var child = kids[i];
                if (!isIconLayer(child, button)) continue;
                if (child.__rankNativeIcon === texture) continue;
                child.source = texture;          // eui.Image 直接吃纹理，避免异步 source 回填把图标冲掉
                child.width = ICON_W;
                child.height = ICON_H;
                child.x = Math.round((button.width - ICON_W) / 2);
                child.y = Math.round((button.height - ICON_H) / 2);
                child.__rankNativeIcon = texture;
                button.__rankIconFixed = true;
                changed++;
            }
        });
        applied += changed;
        return changed;
    }

    // ------------------------------------------------------------------
    // 排行榜右侧页签：客户端这条链会真的切面板并重新拉数据（18/1 带 3/5/7/15），
    // 但 RankItemRenderer2.getRankStr 只对镇魔(11)、火龙之心(15)做了分支，
    // 攻击/魔法/道术三页的第四列仍走等级显示，看上去和等级榜一模一样，像没切。
    // 这里补三件事：表头跟随页签、数值按 rankVal 显示（万/亿）、切页后立即重排。
    var PANEL_LABEL = { 1: "等级", 3: "攻击", 5: "魔法", 7: "道术", 15: "阶位" };
    var METRIC_TYPES = { 3: true, 5: true, 7: true };

    function formatMetric(value) {
        var n = Number(value) || 0;
        var abs = Math.abs(n);
        if (abs >= 1e8) return (n / 1e8).toFixed(2).replace(/0+$/, "").replace(/\.$/, "") + "亿";
        if (abs >= 1e4) return (n / 1e4).toFixed(2).replace(/0+$/, "").replace(/\.$/, "") + "万";
        return String(Math.round(n));
    }

    function patchRenderer(renderer) {
        if (!renderer || renderer.__rankMetricPatched) return false;
        var proto = Object.getPrototypeOf(renderer) || {};
        var original = proto.getRankStr;
        if (typeof original !== "function") return false;
        renderer.getRankStr = function () {
            var data = this.data || {};
            if (METRIC_TYPES[data.type]) return formatMetric(data.rankVal);
            return original.call(this);
        };
        renderer.__rankMetricPatched = true;
        try { renderer.dataChanged(); } catch (e) { /* 渲染器还没绑数据时下一轮再试 */ }
        return true;
    }

    // 表头第四列「等级」在皮肤里是一张静态字图（source = rank_img1，38x21），
    // 面板自己的 lvName 标签被这张图盖住，改文字看不到效果。
    // 做法：把这张字图藏掉，在同一格上盖一个同字号的金色文字，按页签写攻击/魔法/道术/境界。
    function patchHeaderWord(panel, want) {
        var holder = null;
        (function walk(node, depth) {
            if (!node || depth > 8 || holder) return;
            if (node.source === "rank_img1") { holder = node; return; }
            var children = node.$children || [];
            for (var i = 0; i < children.length && !holder; i++) walk(children[i], depth + 1);
        })(panel, 0);
        if (!holder) return false;
        if (holder.visible) holder.visible = false;
        var parent = holder.$parent;
        if (!parent) return false;
        var field = parent.__rankWordField;
        if (!field) {
            field = new global.egret.TextField();
            field.size = 21;
            field.bold = true;
            field.textColor = 0xFFD98C;
            field.stroke = 2;
            field.strokeColor = 0x2E1600;
            field.textAlign = "center";
            field.verticalAlign = "middle";
            field.width = 56;
            field.height = holder.height;
            field.x = holder.x - Math.round((56 - holder.width) / 2);
            field.y = holder.y;
            parent.addChild(field);
            parent.__rankWordField = field;
        }
        if (field.text !== want) field.text = want;
        return true;
    }

    function decorateRankPanels(stage) {
        var changed = 0;
        (function walk(node, depth) {
            if (!node || depth > 22) return;
            var panel = null;
            try { panel = node.rankList && typeof node.type !== "undefined" ? node : null; } catch (e) { panel = null; }
            if (panel) {
                var want = PANEL_LABEL[panel.type];
                if (want && patchHeaderWord(panel, want)) changed++;
                (function walkItems(item, level) {
                    if (!item || level > 4) return;
                    if (item.data && item.level) { if (patchRenderer(item)) changed++; }
                    var children = item.$children || [];
                    for (var i = 0; i < children.length; i++) walkItems(children[i], level + 1);
                })(panel.rankList, 0);
            }
            var kids = node.$children || [];
            for (var j = 0; j < kids.length; j++) walk(kids[j], depth + 1);
        })(stage, 0);
        return changed;
    }

    // HUD 会随换图、重登、进出场景重建，这里长期轻量轮询；HUD 是 30 来个节点的子树，开销可忽略。
    var tries = 0;
    var limit = 6000;                            // 300ms x 6000 ≈ 30 分钟
    var timer = global.setInterval(function () {
        tries++;
        try { refreshRankIcon(); } catch (e) { /* 树未就绪时下一轮再试 */ }
        try {
            var stage = global.egret && global.egret.MainContext && global.egret.MainContext.instance &&
                global.egret.MainContext.instance.stage;
            if (stage) decorateRankPanels(stage);
        } catch (e) { /* 面板未打开时保持静默 */ }
        if (tries >= limit) global.clearInterval(timer);
    }, 300);
    try { refreshRankIcon(); } catch (e) { /* 首帧可能还没建好 */ }
})(window);
