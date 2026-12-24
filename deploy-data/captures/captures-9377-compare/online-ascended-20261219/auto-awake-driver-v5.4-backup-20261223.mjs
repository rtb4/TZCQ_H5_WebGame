// 线上 9377 角色自动推进驱动 v2：等级丹自动使用 -> 转生/等级门槛 -> 进入任务副本 -> 自动战斗 -> 领奖/合成 -> 下一章。
import fs from 'node:fs';
const port = '9237';
const sub = 'logpay.tzcq.longget.com';
const outDir = 'D:/Tianzun/captures-9377-compare/online-ascended-20261219';
const stateLog = outDir + '/auto-awake-state.jsonl';
const actionLog = outDir + '/auto-awake-actions.log';
const stopPath = outDir + '/auto-awake.stop';
const sleep = ms => new Promise(r => setTimeout(r, ms));
function logAction(msg) { const line = '[' + new Date().toISOString() + '] ' + msg; fs.appendFileSync(actionLog, line + '\n'); console.log(line); }

async function evalPage(expression) {
  const list = await (await fetch(`http://127.0.0.1:${port}/json/list`)).json();
  const target = list.find(t => (t.type === 'page' || t.type === 'iframe') && t.url.includes(sub));
  if (!target) throw new Error('target not found');
  const ws = new WebSocket(target.webSocketDebuggerUrl);
  const pending = new Map(); let nextId = 1;
  ws.onmessage = (ev) => { const m = JSON.parse(ev.data); if (m.id && pending.has(m.id)) { const p = pending.get(m.id); pending.delete(m.id); if (m.error) p.reject(new Error(JSON.stringify(m.error))); else p.resolve(m.result); } };
  await new Promise((res, rej) => { ws.onopen = res; ws.onerror = rej; });
  const id = nextId++;
  let r;
  try {
    r = await Promise.race([
      new Promise((resolve, reject) => { pending.set(id, { resolve, reject }); ws.send(JSON.stringify({ id, method: 'Runtime.evaluate', params: { expression, awaitPromise: true, returnByValue: true, userGesture: true } })); }),
      new Promise((_, rej) => setTimeout(() => rej(new Error('eval timeout 25s')), 25000))
    ]);
  } finally { ws.close(); }
  if (r.exceptionDetails) { const d = r.exceptionDetails; throw new Error('EXC ' + String((d.exception && (d.exception.description || d.exception.value)) || d.text).slice(0, 400)); }
  return r.result ? r.result.value : undefined;
}

const stateExpr = `(() => {
  const w = document.querySelector('iframe') ? document.querySelector('iframe').contentWindow : window;
  const out = {};
  try { const r = w.iSubRoles.getRole(0); out.lv = r.lv; out.zsLv = r.zsLv; out.subJob = r.subJob; } catch (e) {}
  try { const d = w.iLevelAttr.getData(0, 2, 1); out.zsData = { level: d.level, canUp: d.canUp }; } catch (e) { out.zsErr = String(e); }
  try { out.map = w.GameMap.getCurMapName(); out.mapID = w.GameMap.mapID; } catch (e) {}
  try { out.autoFight = w.AiMgr.autoFight; out.killTarget = !!w.AiMgr.killTarget; } catch (e) {}
  try {
    const gt = w.GodTaskNewCC.ins(); const j = gt.getJobTaskData();
    out.job = j ? { taskId: j.taskId, title: j.titleStr, str: String(j.str || ''), state: j.state, part: j.part } : null;
    const c = gt.getCurCfg();
    out.cfg = c ? { id: c.id, support: c.support, chapter: c.chapter, name: c.name, sceneIdLeft: c.sceneIdLeft, targetScene: c.targetScene, param: c.param, land: c.land, target: c.target, descLeft: c.descLeft, descRight: c.descRight } : null;
  } catch (e) { out.gtErr = String(e); }
  try { const ls = w.LevelSystemCC.ins(); const c = ls.getCurCfg(); out.pill = c ? { id: Number(c.id), canUse: ls.canUse(Number(c.id), false), auto11: ls.checkIsAutoUse(Number(c.id), 1, 1) } : null; out.pillBag = c ? w.UserBag.ins().getItemCount(1, Number(c.id)) : 0; } catch (e) { out.pillErr = String(e); }
  return out;
})()`;

const pillExpr = `(() => {
  const w = document.querySelector('iframe') ? document.querySelector('iframe').contentWindow : window;
  const ls = w.LevelSystemCC.ins(); const out = {};
  const c = ls.getCurCfg(); if (!c) { out.noCfg = true; return out; }
  const id = Number(c.id); out.id = id; out.canUse = ls.canUse(id, false);
  const cost = w.iConf.ItemExpCostConfig[id] || {};
  let pick = null;
  for (const up of Object.keys(cost).sort((a, b) => +a - +b)) {
    for (const br of Object.keys(cost[up] || {})) {
      let ok = false; try { ok = ls.checkUp(id, +up, +br, false); } catch (e) {}
      if (ok) { pick = { up: +up, br: +br }; break; }
    }
    if (pick) break;
  }
  out.pick = pick;
  if (pick) {
    out.already = ls.checkIsAutoUse(id, pick.up, pick.br);
    if (!out.already) { ls.setAutoUse(id, pick.up, pick.br); out.armed = true; }
    if (out.canUse) { try { ls.sendUseDan(id, pick.up, pick.br); out.sent = true; } catch (e) { out.sendErr = String(e); } }
  }
  return out;
})()`;

const zsExpr = `(() => {
  const w = document.querySelector('iframe') ? document.querySelector('iframe').contentWindow : window;
  const d = w.iLevelAttr.getData(0, 2, 1); const out = { before: d.level, canUp: d.canUp };
  if (d.canUp) { try { w.iLevelAttr.sendLevelUp(0, 2, 1, 1); out.sent = true; } catch (e) { out.err = String(e); } }
  return out;
})()`;

const strip = s => String(s || '').replace(/<[^>]*>/g, '').replace(/\s+/g, ' ').trim();
let lastProgressKey = '', sameProgressLoops = 0, lastActionKey = '', sameActionCount = 0, enterFail = 0, totalLoops = 0;
const maxLoops = 20000;
let lastPillLogKey = '';

const assistExpr = "(() => {\n  const w = document.querySelector('iframe') ? document.querySelector('iframe').contentWindow : window;\n  const out = { actions: [], errors: [] };\n  const nowT = Date.now();\n  const CD = (w.__autoAssistCooldown = w.__autoAssistCooldown || {});\n  const cool = (key, ms) => { if (CD[key] && nowT - CD[key] < ms) return false; CD[key] = nowT; return true; };\n  const act = w.Activity ? w.Activity.ins() : null;\n  const actMap = {};\n  try {\n    const data = (act && act.activityData) || {};\n    for (const k of Object.keys(data)) { const d = data[k]; if (d) actMap[Number(k)] = d; }\n    for (const c of [9, 22, 134, 234]) { try { for (const d of (act.getOpenActData(c) || [])) { if (d && !actMap[d.id]) actMap[d.id] = d; } } catch (e) {} }\n  } catch (e) { out.errors.push('actMap:' + e); }\n  const openIds = Object.keys(actMap).map(Number).filter(id => { try { return act.isOpenAct(id); } catch (e) { return false; } });\n  // 1) 沉默首爆/个人首爆/全服首爆\n  try {\n    const sf = w.SilenceFirstCC && w.SilenceFirstCC.ins ? w.SilenceFirstCC.ins() : null;\n    if (sf && sf.isOpen) {\n      for (const idStr of Object.keys(sf.personalInfo || {})) { const id = Number(idStr); if (typeof sf.isPersonalFirstCanGet === 'function' && sf.isPersonalFirstCanGet(id) && cool('sfp:' + id, 300000)) { sf.sendPersonalFirstGetAward(id); out.actions.push('silence-personal-award:' + id); } }\n      for (const idStr of Object.keys(sf.serverInfo || {})) { const id = Number(idStr); if (typeof sf.isServerFirstCanGet === 'function' && sf.isServerFirstCanGet(id) && cool('sfs:' + id, 300000)) { sf.sendServerFirstGetAward(id); out.actions.push('silence-server-award:' + id); } }\n    }\n  } catch (e) { out.errors.push('silenceFirst:' + e); }\n  // 2) 开服活动 type33 首爆/首杀一键领奖\n  try {\n    const cc33 = w.ActivityType33CC && w.ActivityType33CC.ins ? w.ActivityType33CC.ins() : null;\n    if (cc33 && typeof cc33.sendActivityAllReward === 'function') {\n      let n33 = 0;\n      for (const id of openIds) {\n        if (n33 >= 2) break;\n        const d = actMap[id]; if (!d || !d.conf || d.conf.type !== 33) continue;\n        let all = false, allK = false;\n        try { all = typeof d.isAllAward === 'function' && !!d.isAllAward(); } catch (e) {}\n        try { allK = typeof d.isAllKillSerAward === 'function' && !!d.isAllKillSerAward(); } catch (e) {}\n        if (all || allK) {\n          const idx = allK && !all ? 2 : 1;\n          if (!cool('a33:' + id, 300000)) continue;\n          cc33.sendActivityAllReward(id, idx);\n          out.actions.push('act33-all-reward:' + id + ':' + idx);\n          n33++;\n        }\n      }\n    }\n  } catch (e) { out.errors.push('act33:' + e); }\n  // 3) type7 达标奖励（糕手养成/积分奖励等），每次最多 8 项\n  try {\n    const cc7 = w.ActivityType7CC && w.ActivityType7CC.ins ? w.ActivityType7CC.ins() : null;\n    if (cc7 && typeof cc7.sendRecScoreReward === 'function') {\n      let n7 = 0;\n      for (const id of openIds) {\n        if (n7 >= 8) break;\n        const d = actMap[id]; if (!d || !d.conf || d.conf.type !== 7) continue;\n        const list = Array.isArray(d.listData) ? d.listData : ((d.tabMap && d.tabMap[1]) || []);\n        for (const item of (list || [])) {\n          if (n7 >= 8) break;\n          if (!item) continue;\n          const rs = item.rewardState;\n          if (Array.isArray(rs) && rs[0] === 1 && rs[1] === 0) {\n            const idx = item.index !== undefined ? item.index : (item.cfg && item.cfg.idx);\n            if (idx !== undefined && cool('a7:' + id + ':' + idx, 300000)) { cc7.sendRecScoreReward(id, Number(idx)); out.actions.push('act7-reward:' + id + ':' + idx); n7++; }\n          }\n        }\n      }\n    }\n  } catch (e) { out.errors.push('act7:' + e); }\n  // 4) type37 可抽奖/转盘（惊喜蛋糕等）；只在 canReward() 为真时抽\n  try {\n    const cc37 = w.ActivityType37CC && w.ActivityType37CC.ins ? w.ActivityType37CC.ins() : null;\n    const base = w.ActivityBCC && w.ActivityBCC.ins ? w.ActivityBCC.ins() : null;\n    const send37 = cc37 && typeof cc37.sendReward === 'function' ? cc37.sendReward.bind(cc37) : (base && typeof base.sendReward === 'function' ? base.sendReward.bind(base) : null);\n    if (send37) {\n      let n37 = 0;\n      for (const id of openIds) {\n        if (n37 >= 1) break;\n        const d = actMap[id]; if (!d || !d.conf || d.conf.type !== 37) continue;\n        let can = false; try { can = typeof d.canReward === 'function' && !!d.canReward(); } catch (e) {}\n        if (can && cool('a37:' + id, 120000)) { const round = typeof d.getRound === 'function' ? d.getRound() : 1; send37(id, round); out.actions.push('act37-lottery:' + id + ':' + round); n37++; }\n      }\n    }\n  } catch (e) { out.errors.push('act37:' + e); }\n  // 5) 庆典献礼 8888（type72）：消耗庆典礼盒（第一档 cost）自动捐赠/抽奖\n  try {\n    const cc72 = w.ActivityType72CC && w.ActivityType72CC.ins ? w.ActivityType72CC.ins() : null;\n    const cfg72 = (w.iConf && w.iConf.ActivityType72Config && w.iConf.ActivityType72Config[8888]) || null;\n    const first = cfg72 && (cfg72[1] || cfg72['1']);\n    const bag = w.UserBag && w.UserBag.ins ? w.UserBag.ins() : null;\n    if (cc72 && typeof cc72.sendDonate === 'function' && first && first.cost && first.cost[0] && bag) {\n      const c = first.cost[0];\n      const have = bag.getItemCount(1, c.id);\n      if (have > 0 && cool('a72:8888', 90000)) { const n = Math.min(have, first.count || 10); cc72.sendDonate(8888, n); out.actions.push('act72-donate:8888:' + n + ':' + c.id); }\n    }\n  } catch (e) { out.errors.push('act72:' + e); }\n  // 5b) 刷怪红包（DrawRedPacketCC 开启待开红包 + 累计奖励；RedBagCC 可领红包）\n  try {\n    const drp = w.DrawRedPacketCC && w.DrawRedPacketCC.ins ? w.DrawRedPacketCC.ins() : null;\n    if (drp) {\n      if (typeof drp.sendOpenRedPacket === 'function' && Number(drp.canDrawTime) > 0 && cool('drawOpen', 15000)) {\n        drp.sendOpenRedPacket(Number(drp.canDrawTime));\n        out.actions.push('draw-redpacket-open:' + drp.canDrawTime + ':daily' + drp.dailyDrawTime + ':total' + drp.totalDrawTime);\n      }\n      if (typeof drp.getIds === 'function' && typeof drp.getRewardRp === 'function' && typeof drp.sendGetReward === 'function') {\n        const ids = drp.getIds() || [];\n        for (const rid of ids) {\n          let canRp = false;\n          try { canRp = drp.getRewardRp(rid) === true; } catch (err) { canRp = false; }\n          if (canRp && cool('drawReward:' + rid + ':' + drp.curRewardIndex, 30000)) {\n            drp.sendGetReward(rid);\n            out.actions.push('draw-redpacket-reward:' + rid + ':idx' + drp.curRewardIndex);\n            break;\n          }\n        }\n      }\n    }\n  } catch (err) { out.errors.push('drawRedPacket:' + err); }\n  try {\n    const rbc = w.RedBagCC && w.RedBagCC.ins ? w.RedBagCC.ins() : null;\n    if (rbc && typeof rbc.isCanGet === 'function' && rbc.isCanGet()) {\n      const arr = typeof rbc.getOnTimeRedBag === 'function' ? (rbc.getOnTimeRedBag() || []) : [];\n      const lib = (w.iConf && w.iConf.RedPacketLibConfig) || {};\n      for (const b of arr) {\n        if (!b || b.statue) continue;\n        const c = lib[b.id] || {};\n        if (!c.getCount || c.getCount > (b.times || 0)) {\n          if (cool('redbagGet:' + b.id, 30000)) { rbc.sendGetRedBag(b.id); out.actions.push('redbag-get:' + b.id + ':times' + b.times); }\n          break;\n        }\n      }\n    }\n  } catch (err) { out.errors.push('redBag:' + err); }\n  // 5c) 开服活动-每日充值（DayRechargeCC getCount>0 时领取）\n  try {\n    const drc = w.DayRechargeCC && w.DayRechargeCC.ins ? w.DayRechargeCC.ins() : null;\n    if (drc && typeof drc.sendGetGift === 'function' && drc.getInfo) {\n      const ids = typeof drc.getDayCfgIds === 'function' ? (drc.getDayCfgIds() || []) : Object.keys(drc.getInfo || {});\n      for (const id of ids) {\n        const info = drc.getInfo[id] || drc.getInfo[String(id)] || null;\n        const cnt = info && Number(info.getCount) > 0 ? Number(info.getCount) : 0;\n        if (cnt > 0 && cool('dayRecharge:' + id, 20000)) {\n          drc.sendGetGift(Number(id));\n          out.actions.push('day-recharge-claim:' + id + ':getCount' + cnt);\n          break;\n        }\n      }\n    }\n  } catch (err) { out.errors.push('dayRecharge:' + err); }\n  // 6) 可使用道具/充值卡/灵符红包等（等级丹61由 LevelSystemCC 专用自动使用）\n  try {\n    const bag = w.UserBag && w.UserBag.ins ? w.UserBag.ins() : null;\n    if (bag) {\n      const conf = (w.iConf && w.iConf.ItemConfig) || {};\n      const dict = (bag.itemDataDict && bag.itemDataDict[1]) || {};\n      let nUse = 0;\n      for (const uid of Object.keys(dict)) {\n        if (nUse >= 4) break;\n        const it = dict[uid];\n        const id = it.id || it.configID || it.idx;\n        const c = conf[id] || conf[String(id)] || {};\n        let ut = c.useType; if (ut === undefined && it.itemConfig) ut = it.itemConfig.useType;\n        const nm = String(c.name || (it.itemConfig && it.itemConfig.name) || '');\n        const descS = String(c.desc || ''); if (ut === 61 || ut === 28) continue; if (!ut && !/可激活|灵珠/.test(nm + descS)) continue;\n        if (/随机石|回城石/.test(nm)) continue;\n        const allow = (ut === 1 || ut === 3 || ut === 5 || /充值卡|红包|经验丹|升级丹|转生丹|礼盒|激活|可激活|灵珠|时装|称号|装扮|宝箱|自选|礼包/.test(nm + descS));\n        if (!allow) continue;\n        let ok = false;\n        try { ok = typeof bag.checkUseArg === 'function' ? bag.checkUseArg(id, 1, false) : true; } catch (e) { ok = false; }\n        if (!ok) continue;\n        bag.sendUseItem(id, 1);\n        out.actions.push('use-item:' + id + ':' + nm);\n        nUse++;\n      }\n    }\n  } catch (e) { out.errors.push('items:' + e); }\n  // 7) 自动装备：优先推荐使用(isBestNewEquip)，其次更高等级(itemRank)与属性(rankCompare/attCompare)优先\n  try {\n    const bag = w.UserBag && w.UserBag.ins ? w.UserBag.ins() : null;\n    const sys = w.EquipTypeAttrSystem && w.EquipTypeAttrSystem.ins ? w.EquipTypeAttrSystem.ins() : null;\n    if (bag && sys && typeof sys.getEquipByPos === 'function' && typeof bag.isBestNewEquip === 'function') {\n      const dict = (bag.itemDataDict && bag.itemDataDict[1]) || {};\n      const job = (w.Actor && w.Actor.job !== undefined) ? w.Actor.job : 0;\n      const allPos = new Set();\n      const cands = [];\n      for (const uid of Object.keys(dict)) {\n        const it = dict[uid];\n        if (it.wear === true) continue;\n        const dc = it.itemDescConfig || {};\n        const ic = it.itemConfig || {};\n        if (dc.type !== 0 || !Array.isArray(dc.pos) || !dc.pos.length) continue;\n        const rank = ic.itemRank || 0;\n        if (rank <= 0) continue;\n        const posList = dc.pos.map(Number).filter(n => Number.isFinite(n));\n        if (!posList.length) continue;\n        for (const p of posList) allPos.add(p);\n        const attrScore = Number(ic.rankCompare || 0);\n        cands.push({ uid, it, id: it.id || it.configID || it.idx, nm: ic.name || '', rank, attrScore, posList });\n      }\n      const slotCur = {};\n      for (const p of allPos) {\n        try {\n          const slot = sys.getEquipByPos(0, p);\n          const itm = slot && (slot.item || (typeof slot.getEquip === 'function' ? slot.getEquip() : null));\n          if (itm) { const ic = itm.itemConfig || {}; slotCur[p] = { item: itm, rank: ic.itemRank || 0, attrScore: Number(ic.rankCompare || 0), ok: true }; }\n          else slotCur[p] = { item: null, rank: 0, attrScore: 0, ok: true };\n        } catch (e) { slotCur[p] = { ok: false }; }\n      }\n      let best = null;\n      for (const c of cands) {\n        if (c.posList.some(p => !slotCur[p] || !slotCur[p].ok)) continue;\n        let targetPos = c.posList[0], curMin = null;\n        for (const p of c.posList) {\n          const s = slotCur[p];\n          if (!curMin || s.rank < curMin.rank || (s.rank === curMin.rank && s.attrScore < curMin.attrScore)) { curMin = s; targetPos = p; }\n        }\n        let recommended = false;\n        if (!curMin.item) recommended = c.rank > 0;\n        else {\n          try { recommended = bag.isBestNewEquip(curMin.item, c.it, job) > 0; }\n          catch (e) { recommended = (c.rank > curMin.rank) || (c.rank === curMin.rank && c.attrScore > curMin.attrScore); }\n        }\n        const better = recommended || c.rank > curMin.rank || (c.rank === curMin.rank && c.attrScore > curMin.attrScore);\n        if (!better) continue;\n        const key = [recommended ? 1 : 0, c.rank, c.attrScore];\n        if (!best || key[0] > best.key[0] || (key[0] === best.key[0] && (key[1] > best.key[1] || (key[1] === best.key[1] && key[2] > best.key[2])))) {\n          best = { uid: c.uid, id: c.id, nm: c.nm, rank: c.rank, attrScore: c.attrScore, targetPos, recommended, key };\n        }\n      }\n      if (best && cool('eq:' + best.uid, 300000)) {\n        bag.sendUseItemByUid(Number(best.uid) || best.uid, 1);\n        out.actions.push('equip:' + best.id + ':' + best.nm + ':uid' + best.uid + ':pos' + best.targetPos + ':rank' + best.rank + ':attr' + best.attrScore + ':rec' + (best.recommended ? 1 : 0));\n      }\n    }\n  } catch (e) { out.errors.push('equip:' + e); }\n  return out;\n})()";
let assistTickCount = 0, assistLogKey = '', assistErrKey = '', lastAssistAt = 0;
async function assistTick(s) {
  assistTickCount++;
  const nowAssist = Date.now();
  if (nowAssist - lastAssistAt < 45000) return;
  lastAssistAt = nowAssist;
  let r;
  try { r = await evalPage(assistExpr); } catch (e) {
    const k = String(e.message || e).slice(0, 120);
    if (k !== assistErrKey) { assistErrKey = k; logAction('assist eval error: ' + k); }
    return;
  }
  const acts = (r && Array.isArray(r.actions)) ? r.actions : [];
  const errs = (r && Array.isArray(r.errors)) ? r.errors : [];
  if (acts.length) {
    const key = acts.join('|');
    if (key !== assistLogKey) { assistLogKey = key; logAction('assist actions=' + JSON.stringify(acts).slice(0, 800) + ' lv=' + s.lv + ' map=' + s.map); }
  }
  if (errs.length) {
    const ek = errs.join('|').slice(0, 150);
    if (ek !== assistErrKey) { assistErrKey = ek; logAction('assist errors=' + JSON.stringify(errs).slice(0, 400)); }
  }
}

logAction('driver v5.4 start (red-packet-open/reward + day-recharge-claim + cards/red-envelope use + enter-prep + claimDirect + activities/items/equip-priority + wait-retry self-heal)');
let blockerKey = '', lastBlockerLogAt = 0;
async function waitRetry(reason, key, ms = 120000) {
  const now = Date.now();
  if (blockerKey !== key || now - lastBlockerLogAt > 600000) { logAction('WAITING(blocked): ' + reason + ' (auto-retry in ' + Math.round(ms / 1000) + 's)'); blockerKey = key; lastBlockerLogAt = now; }
  await sleep(ms);
}

const prepTemplate = "(async () => {\n  const w = document.querySelector('iframe') ? document.querySelector('iframe').contentWindow : window;\n  const out = { actions: [], blocked: [], state: {} };\n  try {\n    const target = __TARGET__;\n    const sc = (w.iConf && w.iConf.ScenesConfig) || {};\n    const tSc = sc[target] || sc[String(target)] || null;\n    const bag = w.UserBag.ins();\n    const conf = (w.iConf && w.iConf.ItemConfig) || {};\n    const sys = w.EquipTypeAttrSystem && w.EquipTypeAttrSystem.ins ? w.EquipTypeAttrSystem.ins() : null;\n    const curMap = w.GameMap && w.GameMap.mapID;\n    out.state.target = target;\n    out.state.map = curMap;\n    out.state.targetScene = tSc ? { name: tSc.sceneName, cond: tSc.cond, condDesc: tSc.condDesc, preScenes: tSc.preScenes } : null;\n    const cond = (tSc && Array.isArray(tSc.cond)) ? tSc.cond : [];\n    const needSlotRank = {};\n    const needSuit = [];\n    const collect = (groups) => {\n      for (const group of (Array.isArray(groups) ? groups : [])) {\n        for (const c of (Array.isArray(group) ? group : [group])) {\n          if (!c) continue;\n          if (c.type === 18) needSlotRank[Number(c.id)] = Math.max(needSlotRank[Number(c.id)] || 0, Number(c.value) || 0);\n          if (c.type === 45) needSuit.push({ id: Number(c.id), value: Number(c.value) || 0 });\n        }\n      }\n    };\n    collect(cond);\n    const preList = (tSc && Array.isArray(tSc.preScenes)) ? tSc.preScenes : [];\n    for (const pre of preList) {\n      const psc = sc[pre] || sc[String(pre)] || null;\n      collect((psc && Array.isArray(psc.cond)) ? psc.cond : []);\n    }\n    // 1) 火龙之心槽位10 品阶提升（合成 comType=34 tab=1 index=目标阶；有材料才自动合成）\n    let rank10 = 0, id10 = 0;\n    try {\n      const s10 = sys && sys.getEquipByPos ? sys.getEquipByPos(0, 10) : null;\n      const it = s10 && (s10.item || (s10.getEquip && s10.getEquip()));\n      if (it) { rank10 = (it.itemConfig && it.itemConfig.itemRank) || 0; id10 = it.configID || it.id || 0; }\n    } catch (e) {}\n    out.state.dragonHeart = { slot: 10, id: id10, rank: rank10 };\n    const needDragon = needSlotRank[10] || 0;\n    if (needDragon && rank10 < needDragon) {\n      const ccfg = (w.iConf && w.iConf.ItemComposeCostConfig) || {};\n      const tab = (ccfg[34] && (ccfg[34][1] || ccfg[34]['1'])) || {};\n      const nextRank = rank10 + 1;\n      const rec = tab[nextRank] || tab[String(nextRank)] || null;\n      let canCook = false;\n      const mats = [];\n      if (rec && Array.isArray(rec.costItem)) {\n        canCook = true;\n        for (const ci of rec.costItem) {\n          const id = Number(ci.id);\n          if (id === 10081) {\n            const have = bag.getItemCount(1, id);\n            mats.push('10081:' + have + '/' + ci.count);\n            if (have < ci.count) canCook = false;\n          } else if (id === id10 && rec.isWear === 1) {\n            mats.push(id + ':equipped');\n          } else {\n            const have = bag.getItemCount(1, id);\n            mats.push(id + ':' + have + '/' + ci.count);\n            if (have < ci.count) canCook = false;\n          }\n        }\n      }\n      out.state.dragonUpgrade = { needRank: needDragon, curRank: rank10, nextRank: nextRank, mats: mats, canCook: canCook, recipe: rec ? { thirdTab: rec.thirdTab, giveItem: rec.giveItem, isWear: rec.isWear } : null };\n      if (rec && canCook) {\n        const cc = w.CompoundCC && w.CompoundCC.ins ? w.CompoundCC.ins() : null;\n        if (cc && typeof cc.sendCompoundData === 'function') {\n          cc.sendCompoundData(0, 34, 1, nextRank, 1, [], 1, {}, [], 0);\n          out.actions.push('dragon-heart-compound:' + rank10 + '->' + nextRank + ':' + mats.join(','));\n        } else out.blocked.push('compoundCC_missing');\n      } else out.blocked.push('dragon-heart:' + rank10 + '->' + nextRank + ' mats[' + mats.join(',') + ']');\n    }\n    // 2) 五行灵珠（EquipTypeSuitConfig[id].range，如套装69槽位712..716）穿戴数量与自动激活背包灵珠\n    if (needSuit.length) {\n      const s0 = needSuit[0];\n      const scfg = ((w.iConf && w.iConf.EquipTypeSuitConfig) || {})[s0.id] || {};\n      const range = Array.isArray(scfg.range) ? scfg.range : [];\n      let eqN = 0;\n      const slots = [];\n      for (const pos of range) {\n        let has = false;\n        try { const s = sys && sys.getEquipByPos ? sys.getEquipByPos(0, pos) : null; has = !!(s && (s.hasEquip ? s.hasEquip() : s.item)); } catch (e) {}\n        if (has) eqN++;\n        slots.push(pos + ':' + (has ? 1 : 0));\n      }\n      out.state.fiveElement = { equipped: eqN, need: s0.value, slots: slots };\n      if (eqN < s0.value) {\n        let tried = 0;\n        const dict = (bag.itemDataDict && bag.itemDataDict[1]) || {};\n        for (const uid of Object.keys(dict)) {\n          if (tried >= 1) break;\n          const it = dict[uid];\n          const id = it.configID || it.id;\n          const c = conf[id] || conf[String(id)] || {};\n          const nm = String(c.name || '');\n          const ds = String(c.desc || '');\n          if (!/灵珠/.test(nm + ds) && id !== 213001 && id !== 213002 && id !== 213003 && id !== 213004 && id !== 213005) continue;\n          let ok = true;\n          try { ok = typeof bag.checkUseArg === 'function' ? bag.checkUseArg(id, 1, false) : true; } catch (e) { ok = false; }\n          if (!ok) continue;\n          bag.sendUseItemByUid(Number(uid) || it.uid || uid, 1);\n          out.actions.push('five-element-activate:' + id + ':' + nm);\n          tried++;\n        }\n        if (!tried) out.blocked.push('five-element:' + eqN + '/' + s0.value + ' need another bead 213001/213003/213004/213005');\n      }\n    }\n    // 3) 前置场景：若前置场景条件已满足且当前不在其中，先进入前置场景解锁\n    if (preList.length) {\n      for (const pre of preList) {\n        let ok = false;\n        try { ok = w.iFb.checkEnterFb(pre); } catch (e) {}\n        if (ok && curMap !== pre) {\n          try {\n            const ret = w.iFb.enterFenben(pre, pre);\n            if (ret === true) { out.actions.push('enter-prescene:' + pre); break; }\n            out.blocked.push('prescene-enter-failed:' + pre);\n          } catch (e) { out.blocked.push('prescene-err:' + pre); }\n        } else if (!ok) out.blocked.push('prescene:' + pre + ':checkEnter=false');\n      }\n    }\n    // 4) 材料不足时保持最新可进入地图自动战斗\n    if (out.actions.length === 0) {\n      try { if (!w.AiMgr.autoFight) { w.AiMgr.autoFindEnemy(); out.actions.push('resume-autofight'); } } catch (e) {}\n    }\n  } catch (e) { out.blocked.push('prepErr:' + String(e)); }\n  return out;\n})()";
function prepExprFor(targetScene) { return prepTemplate.split('__TARGET__').join(String(Number(targetScene) || 0)); }
let prepLogKey = '', prepBlockedKey = '', prepErrKey = '';

while (totalLoops < maxLoops) {
  totalLoops++;
  if (fs.existsSync(stopPath)) { logAction('stop-file detected, exit'); break; }
  let s;
  try { s = await evalPage(stateExpr); } catch (e) { logAction('state eval error: ' + String(e.message || e)); await sleep(4000); continue; }

  // --- 0) 等级丹自动使用规则：有可提升的等级丹时持续自动使用 ---
  try {
    const pr = await evalPage(pillExpr);
    const pk = JSON.stringify(pr || {});
    if (pr && (pr.armed || pr.sent || pr.canUse) && pk !== lastPillLogKey) {
      logAction('pill auto: ' + JSON.stringify(pr) + ' lv=' + s.lv);
      lastPillLogKey = pk;
    }
  } catch (e) { logAction('pill tick error: ' + String(e.message || e)); }

  const job = s.job;
  const str = job ? strip(job.str) : '';
  const cfg = s.cfg || {};
  const progMatch = str.match(/\((\d+)\/(\d+)\)/);
  const progress = progMatch ? { cur: +progMatch[1], max: +progMatch[2] } : null;
  const allText = JSON.stringify(cfg.descLeft || '') + JSON.stringify(cfg.descRight || '') + ' ' + str;
  let reqZs = 0, reqLv = 0, m;
  const rz = /达到(\d+)转/g; while ((m = rz.exec(allText))) reqZs = Math.max(reqZs, +m[1]);
  const rl = /达到(\d+)级/g; while ((m = rl.exec(allText))) reqLv = Math.max(reqLv, +m[1]);

  const entry = { ts: new Date().toISOString(), loop: totalLoops, map: s.map, mapID: s.mapID, autoFight: s.autoFight, killTarget: s.killTarget, lv: s.lv, zsLv: s.zsLv, zsData: s.zsData, reqZs, reqLv, pill: s.pill, pillBag: s.pillBag, job: job ? { taskId: job.taskId, state: job.state, part: job.part, str, progress } : null, cfg: cfg.id ? { id: cfg.id, support: cfg.support, chapter: cfg.chapter, sceneIdLeft: cfg.sceneIdLeft, targetScene: cfg.targetScene } : null };
  fs.appendFileSync(stateLog, JSON.stringify(entry) + '\n');

  await assistTick(s);

  // --- 1) 转生门槛：任务要求达到 N 转且当前不足 -> 自动 sendLevelUp(0,2,1,1) ---
  const zsNow = s.zsData ? s.zsData.level : (s.zsLv || 0);
  if (reqZs > 0 && zsNow < reqZs) {
    if (s.zsData && s.zsData.canUp) {
      try { const zr = await evalPage(zsExpr); logAction('zs auto-up: req=' + reqZs + ' now=' + zsNow + ' ' + JSON.stringify(zr)); } catch (e) { logAction('zs up error: ' + String(e.message || e)); }
      await sleep(3000);
      continue;
    }
    await waitRetry('need zs ' + reqZs + ' now=' + zsNow + ' canUp=false', 'zs:' + reqZs + ':' + zsNow);
    continue;
  }
  if (reqLv > 0 && (s.lv || 0) < reqLv && !(s.pill && s.pill.canUse)) {
    await waitRetry('need lv ' + reqLv + ' now=' + s.lv + ' no usable level pill', 'lv:' + reqLv + ':' + s.lv);
    continue;
  }

  if (!job) { logAction('DONE: getJobTaskData()=null (no active awakening task) lv=' + s.lv + ' zs=' + zsNow); break; }

  const pkey = job.taskId + '|' + job.state + '|' + str;
  if (pkey !== lastProgressKey) { lastProgressKey = pkey; sameProgressLoops = 0; } else { sameProgressLoops++; }

  // --- 2) 前往合成 ---
  if (str.includes('前往合成')) {
    const actKey = 'merge:' + job.taskId;
    if (actKey === lastActionKey) sameActionCount++; else { lastActionKey = actKey; sameActionCount = 1; }
    let mr;
    try {
      mr = await evalPage(`(() => {
        const w = document.querySelector('iframe').contentWindow; const gt = w.GodTaskNewCC.ins(); const jc = w.JobChangeTaskCC.ins();
        const c = gt.getCurCfg(); const out = {}; const prev = jc.currSupport;
        try { jc.currSupport = c.support; const m = jc.getCurrMergeCfg(); out.merge = m; out.have = jc.taskCC.isHaveMerge(m); out.canUp = jc.taskCC.isCanUp(m, true); if (m && !out.have && out.canUp) { w.iLevelAttr.sendLevelUp(0, m.type, m.id, 1); out.sent = true; } } catch (e) { out.err = String(e); } finally { jc.currSupport = prev; }
        return out;
      })()`);
    } catch (e) { mr = { err: String(e.message || e) }; }
    logAction('merge attempt task=' + job.taskId + ' ' + JSON.stringify(mr));
    if (mr && mr.sent) { await sleep(3200); continue; }
    if (mr && mr.have) { await sleep(1500); continue; }
    await waitRetry('merge not canUp ' + JSON.stringify(mr), 'merge:' + job.taskId);
    continue;
  }

  // --- 3) state=1 领奖 ---
  if (job.state === 1) {
    const actKey = 'state1:' + job.taskId + ':' + str.slice(0, 30);
    if (actKey === lastActionKey) sameActionCount++; else { lastActionKey = actKey; sameActionCount = 1; }
    if (sameActionCount > 6) { await waitRetry('repeated state=1 action task=' + job.taskId + ' str=' + str, 'state1:' + job.taskId + ':' + str, 90000); sameActionCount = 0; continue; }
    try {
      if (str.includes('领取奖励')) {
        const r = await evalPage(`(() => {
  // claimDirect-v5.2: task reward + small chapter reward + big support reward (real send methods)
  const w = document.querySelector('iframe').contentWindow;
  const gt = w.GodTaskNewCC.ins();
  const out = {};
  try {
    const cfg = gt.getCurCfg();
    const j = gt.getJobTaskData();
    let sent = false;
    try {
      if (j && j.state === 1 && typeof gt.sendTaskReward === 'function') {
        gt.sendTaskReward(j.taskId);
        out.sentTask = j.taskId;
        sent = true;
      }
    } catch (e) { out.taskErr = String(e); }
    try {
      const n = cfg && cfg.chapter;
      if (n !== undefined && typeof gt.sendSmallChapterReward === 'function' && typeof gt.checkCanGetSmallChapter === 'function' && gt.checkCanGetSmallChapter(n)) {
        gt.sendSmallChapterReward(n);
        out.sentSmall = n;
        sent = true;
      }
    } catch (e) { out.smallErr = String(e); }
    try {
      const o = cfg && cfg.support;
      if (o !== undefined && typeof gt.sendBigChapterReward === 'function' && typeof gt.checkCanGetBigSupport === 'function' && gt.checkCanGetBigSupport(o)) {
        gt.sendBigChapterReward(o);
        out.sentBig = o;
        sent = true;
      }
    } catch (e) { out.bigErr = String(e); }
    if (!sent) {
      try { gt.autoGetSmallAndBigReward(); out.autoFallback = true; } catch (e) { out.autoErr = String(e); }
    }
  } catch (e) { out.err = String(e); }
  return out;
})()`);
        logAction('claim chapter/reward task=' + job.taskId + ' ' + JSON.stringify(r));
      } else {
        const r = await evalPage(`(() => { const w = document.querySelector('iframe').contentWindow; const gt = w.GodTaskNewCC.ins(); const out = {}; try { gt.sendTaskReward(${job.taskId}); out.called = 'sendTaskReward(${job.taskId})'; } catch (e) { out.err = String(e); } return out; })()`);
        logAction('claim task reward task=' + job.taskId + ' ' + JSON.stringify(r));
      }
    } catch (e) { logAction('claim action error: ' + String(e.message || e)); }
    await sleep(2800);
    continue;
  }

  // --- 4) state=0 挂机 ---
  if (job.state === 0) {
    const ts = (cfg.targetScene && cfg.targetScene[0]) || {};
    const targetFb = ts.fbId || (cfg.param && cfg.param[0]) || cfg.sceneIdLeft;
    const targetScene = ts.sceneId || (cfg.param && cfg.param[0]) || cfg.sceneIdLeft;
    if (str.includes('敬请期待')) { await waitRetry('敬请期待 task=' + job.taskId + ' ' + str, 'soon:' + job.taskId); continue; }
    if (targetScene && s.mapID !== targetScene) {
      let r;
      try { r = await evalPage(`(() => { const w = document.querySelector('iframe').contentWindow; const out = {}; try { out.ret = w.iFb.enterFenben(${targetFb}, ${targetScene}); } catch (e) { out.err = String(e); } return out; })()`); } catch (e) { r = { err: String(e.message || e) }; }
      if (r && r.ret === true) {
        enterFail = 0;
        logAction('enter task map task=' + job.taskId + ' from ' + s.mapID + ' to ' + targetScene + ' ok');
        await sleep(7500);
      } else {
        enterFail++;
        logAction('enter task map failed #' + enterFail + ' task=' + job.taskId + ' from ' + s.mapID + ' to ' + targetScene + ' ' + JSON.stringify(r) + ' lv=' + s.lv + '/' + reqLv + ' zs=' + zsNow + '/' + reqZs);
        if (enterFail >= 3) {
          let pr = null;
          try { pr = await evalPage(prepExprFor(targetScene)); } catch (e) {
            const k = 'prepEval:' + String(e.message || e).slice(0, 110);
            if (k !== prepErrKey) { prepErrKey = k; logAction('enter-prep eval error: ' + k); }
          }
          const pa = (pr && Array.isArray(pr.actions)) ? pr.actions : [];
          if (pa.length) {
            const pk = pa.join('|');
            if (pk !== prepLogKey) { prepLogKey = pk; logAction('enter-prep actions=' + JSON.stringify(pa).slice(0, 700) + ' state=' + JSON.stringify((pr && pr.state) || null).slice(0, 1000)); }
            enterFail = 0;
            await sleep(7000);
            continue;
          }
          const bl = (pr && Array.isArray(pr.blocked)) ? pr.blocked : [];
          const bkey = 'prepB:' + job.taskId + ':' + targetScene + ':' + bl.join('|').slice(0, 300);
          if (bkey !== prepBlockedKey) { prepBlockedKey = bkey; logAction('enter-prep blocked task=' + job.taskId + ' target=' + targetScene + ' ' + JSON.stringify(bl).slice(0, 600) + ' state=' + JSON.stringify((pr && pr.state) || null).slice(0, 700)); }
          const msg = 'enter failed x3 task=' + job.taskId + ' target=' + targetScene + ' zs=' + zsNow + '/' + reqZs + ' lv=' + s.lv + '/' + reqLv + ' ' + bl.join('; ').slice(0, 220);
          await waitRetry(msg, 'enter:' + job.taskId);
          enterFail = 0;
          continue;
        }
        await sleep(3000);
      }
      continue;
    }
    enterFail = 0;
    if (!s.autoFight) {
      let r;
      try { r = await evalPage(`(() => { const w = document.querySelector('iframe').contentWindow; const out = {}; try { w.AiMgr.autoFindEnemy(); out.called = 'autoFindEnemy'; } catch (e) { out.err = String(e); } return out; })()`); } catch (e) { r = { err: String(e.message || e) }; }
      logAction('start autoFight task=' + job.taskId + ' map=' + s.map + ' ' + JSON.stringify(r));
      await sleep(4000);
      continue;
    }
    if (sameProgressLoops > 0 && sameProgressLoops % 6 === 0) {
      try { await evalPage(`(() => { const w = document.querySelector('iframe').contentWindow; try { w.AiMgr.stopAtk(); try { w.AiMgr.reset(); } catch (e) {} try { w.AiMgr.resetMove && w.AiMgr.resetMove(); } catch (e) {} try { w.AiMgr.setAutoFindEnemy(false); } catch (e) {} w.AiMgr.autoFindEnemy(); } catch (e) {} return true; })()`); } catch (e) {}
      logAction('stalled progress ' + (progress ? progress.cur + '/' + progress.max : 'n/a') + ' for ' + sameProgressLoops + ' loops; reset autoFight and restart autoFindEnemy');
      await sleep(3000);
      continue;
    }
    await sleep(10000);
    continue;
  }

  logAction('UNKNOWN state=' + job.state + ' task=' + job.taskId + ' str=' + str);
  await sleep(4000);
}
logAction('driver v3 end loops=' + totalLoops);
fs.appendFileSync(stateLog, JSON.stringify({ ts: new Date().toISOString(), driverV2Ended: true, loops: totalLoops }) + '\n');
