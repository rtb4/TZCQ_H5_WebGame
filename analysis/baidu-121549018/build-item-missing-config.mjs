// 生成配置缺项名单 decoded-config/tables/ItemMissingConfig.json。
// 内容 = 被 ItemComposeCostConfig 引用、但 ItemConfig 里不存在行的 type=1 物品编号；
// 服务端据此静默跳过死引用掉落并隐藏必失败的合成配方，本文件缺失时服务端自动跳过过滤。
import fs from "node:fs/promises";
import path from "node:path";
import { fileURLToPath } from "node:url";

const directory = path.dirname(fileURLToPath(import.meta.url));
const tablesDirectory = path.join(directory, "decoded-config", "tables");
const outputPath = path.join(tablesDirectory, "ItemMissingConfig.json");

const items = JSON.parse(await fs.readFile(path.join(tablesDirectory, "ItemConfig.json"), "utf8"));
const itemIds = new Set(Object.keys(items).map(Number));
const compose = JSON.parse(await fs.readFile(path.join(tablesDirectory, "ItemComposeCostConfig.json"), "utf8"));

const referenced = new Set();
let recipeCount = 0;

// 递归遍历分族/分页嵌套的合成表，只收集 type=1 的物品行，货币等非物品类型不参与校验。
function walk(node) {
  if (!node || typeof node !== "object") return;
  if (Array.isArray(node)) {
    for (const value of node) walk(value);
    return;
  }
  // 带 giveItem/costItem 的节点即一条合成配方。
  if (node.giveItem || node.costItem) {
    recipeCount++;
    const collect = (entry) => {
      // 仅记录物品类型（type=1）的编号。
      if (entry && typeof entry.id === "number" && entry.type === 1) referenced.add(entry.id);
    };
    collect(node.giveItem);
    // 成本列表里的物品同样参与校验。
    if (Array.isArray(node.costItem)) {
      for (const entry of node.costItem) collect(entry);
    }
    return;
  }
  for (const value of Object.values(node)) walk(value);
}
walk(compose);

// 只收 ItemConfig 里没有行的编号，升序输出便于人工比对。
const ids = [...referenced].filter((id) => !itemIds.has(id)).sort((a, b) => a - b);
await fs.writeFile(outputPath, JSON.stringify({ ids }) + "\n", "utf8");
console.log(`ItemMissingConfig.json 已生成：${ids.length} 个缺项编号（合成配方 ${recipeCount} 条，ItemConfig ${itemIds.size} 行）。`);
