(function (global) {
    "use strict";

    // 武道之巅面板（TopMartialGodPanelSkin）的台位卡片补丁。
    // 原始 TopMartialGodBossItem.setData 只做两件事：把 WarGodPeakStele[type] 的爆率写到 lblState，
    // 把 MonstersConfig[monId].head 交给 AssetMgr.getBossHead，姓名固定用配置里的名字图 nameIcon。
    // 本服资源镜像里 430001~430030 的 monhead 全部 404，于是台位全是黑圈；名字图 wdzd_bossname1
    // 是美术占位图（字面「怪物名称名字」），5 个台位长得一模一样。这里只补显示层：
    // 头像换成同文件夹里确定存在的 monhead5013，名字用 MonstersConfig 的真实怪物名覆盖占位文本，
    // 不改任何协议、不伪造掉落。
    if (global.localServerStage !== 2 || global.location.pathname !== "/game") {
        return;
    }

    function localDiag(message) {
        try {
            fetch("/api/client-diag", {
                method: "POST",
                headers: { "Content-Type": "text/plain" },
                body: "适配诊断 " + String(message || "").slice(0, 800)
            }).catch(function () { });
        } catch (e) { /* 上报失败不影响游戏 */ }
    }

    // 已知资源镜像缺失的台位头像号（武道之巅 430001~430030 全部没有 monhead 文件）。
    var missingHeadLow = 430001;
    var missingHeadHigh = 430030;
    // monhead5013 在 /h32/0/res/monsterHead/monhead5013.png 上 200，长度 4226 字节，可作兜底头像。
    var fallbackHeadId = 5013;

    function isTextField(value) {
        return !!value && typeof value === "object" && typeof value.text === "string" &&
            value.textFlow !== undefined && typeof value.setSize === "function";
    }

    function applyWarGodVisual(item, fbId, info) {
        if (!item || !info || !global.iConf) return;
        var floors = global.iConf.WarGodPeakFb;
        var floor = floors && floors[fbId];
        var stage = floor && floor[info.index];
        if (!stage) return;
        var monsters = global.iConf.MonstersConfig;
        var monster = monsters && monsters[stage.monId];
        if (!monster) return;

        // 1) 头像：缺失号的 monhead 换成兜底头像，避免 5 个台位全黑圈。
        var headId = Number(monster.head) || 0;
        if (item.headImg && global.AssetMgr && typeof global.AssetMgr.getBossHead === "function" &&
            headId >= missingHeadLow && headId <= missingHeadHigh) {
            item.headImg.source = global.AssetMgr.getBossHead(fallbackHeadId) || "";
        }

        // 2) 名字：把皮肤里的占位文字（字面「怪物名称名字」）改成真实怪物名，并收起占位名字图。
        var name = monster.name || monster.shortName || "";
        if (!name) return;
        var replaced = false;
        for (var key in item) {
            if (!Object.prototype.hasOwnProperty.call(item, key)) continue;
            var value = item[key];
            if (!isTextField(value)) continue;
            if (value.text.indexOf("怪物名称") < 0) continue;
            value.text = name;
            replaced = true;
        }
        // 名字图是美术占位图，真实名字已在上面写好时一并隐藏，否则会压字。
        if (replaced && item.imgName) {
            item.imgName.visible = false;
        }
    }

    function patchBossItem() {
        var proto = global.TopMartialGodBossItem && global.TopMartialGodBossItem.prototype;
        if (!proto || typeof proto.setData !== "function" || proto.setData.__wargodPatched) return false;
        var original = proto.setData;
        proto.setData = function (fbId, info) {
            var result = original.apply(this, arguments);
            try {
                applyWarGodVisual(this, fbId, info);
            } catch (e) {
                localDiag("武道之巅台位卡片补丁异常 " + (e && e.message ? e.message : e));
            }
            return result;
        };
        proto.setData.__wargodPatched = true;
        return true;
    }

    if (!patchBossItem()) {
        // 主包里 TopMartialGodBossItem 由 webpack 懒加载，启动时可能还没挂到 window 上；
        // 这里轮询到类出现为止（最多 60 秒），装上后再退订，避免无限定时器。
        localDiag("武道之巅台位卡片补丁延后安装：TopMartialGodBossItem.setData 尚未就绪");
        var tries = 0;
        var timer = global.setInterval(function () {
            tries++;
            if (patchBossItem()) {
                global.clearInterval(timer);
                localDiag("武道之巅台位卡片补丁已安装（第 " + tries + " 次重试）");
            } else if (tries >= 120) {
                global.clearInterval(timer);
                localDiag("武道之巅台位卡片补丁放弃安装：TopMartialGodBossItem.setData 一直不存在");
            }
        }, 500);
    }
})(window);
