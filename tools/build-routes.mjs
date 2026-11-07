// 生成「登山路线选择」用的示意线路数据。
//
// 重要：这里的轨迹是按线路属性程序化生成的【示意走向】，不是实测 GPS 轨迹，
// 不代表真实山体路径。界面中会明确标注「示意走向（非实测轨迹）」。
// 真实轨迹请通过工具内的「导入 GPX」功能载入，导入后会自动成为第一条实测路线。
//
// 与旧版的关键差异（修正「爬升 1800m 却终点比起点低」「环线跟经典线一模一样」
// 「轻量线起点终点重合」这些问题）：
//   1) 海拔改成【绝对海拔】：登山口 h0 → 峰顶 top → 终点（往返/环线回到 h0，
//      穿越到另一侧垭口 hEnd）。剖面里的数字就是海拔本身，不再把「爬升量」当海拔画。
//   2) ascentM 由轨迹海拔逐点累加正增量算出，与海拔剖面严格一致。
//   3) 往返线是「叶形」：上下山走两条不同的小径，中途张开、两端在同一登山口汇合。
//   4) 环线是不规则闭合环，起点/终点严格重合，与往返、穿越的形态完全不同。
//   5) 每条路线用独立随机种子（线路名 + 路线 id），三条路线形态不再雷同。
//
// track 里每个元素是相对线路中心点的偏移 [dLon, dLat, ele(m)]，绝对坐标由 DAL 的
// RouteCatalog 在运行时叠加到 HikeSpot 的参考中心点上。

import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");
const dataDir = path.join(root, "src", "HikingPicker.DAL", "Data");

const read = (f) => {
  const p = path.join(dataDir, f);
  return fs.existsSync(p) ? JSON.parse(fs.readFileSync(p, "utf8")) : [];
};

const spots = [...read("hiking.json"), ...read("national.json"), ...read("scenic.json")];

const clamp = (v, lo, hi) => Math.min(hi, Math.max(lo, v));
const smooth = (x) => x * x * (3 - 2 * x);

function stableHash(text) {
  let h = 2166136261 >>> 0;
  for (const ch of text) {
    h ^= ch.charCodeAt(0);
    h = Math.imul(h, 16777619) >>> 0;
  }
  return h >>> 0;
}

function makeRng(seed) {
  let s = (seed >>> 0) || 1;
  return () => {
    s = (Math.imul(s, 1664525) + 1013904223) >>> 0;
    return s / 4294967296;
  };
}

// 资料没给海拔时，按强度档给一个典型山顶海拔（米），再叠加名称稳定扰动。
const LEVEL_SUMMIT = [0, 520, 980, 1750, 3000];

// ---------------------------------------------------------------------------
// 形态：往返 = 叶形（两端同一登山口，中途张开两条小径）
//       环线 = 不规则闭合环
//       穿越 = A→B 单向，起终点明显分离
// ---------------------------------------------------------------------------
function buildShape(kind, n, span, seed) {
  const rnd = makeRng(seed);
  const wob = (k) => (rnd() - 0.5) * span * k;
  const pts = [];

  if (kind === "loop") {
    const phase = ((seed % 360) / 360) * Math.PI * 2;
    const squash = 0.60 + (seed % 19) / 100;
    for (let i = 0; i < n; i++) {
      const t = i / (n - 1);
      const a = t * Math.PI * 2 + phase;
      // 半径做谐波变化，避免画成标准椭圆
      const r = 0.54 + 0.075 * Math.sin(3 * a + phase) + 0.045 * Math.sin(5 * a + 1.3);
      pts.push([
        +(Math.cos(a) * span * r * 1.06 + wob(0.012)).toFixed(6),
        +(Math.sin(a) * span * r * squash + wob(0.012)).toFixed(6)
      ]);
    }
    pts[n - 1] = [pts[0][0], pts[0][1]]; // 闭合环：终点严格等于起点
    return pts;
  }

  if (kind === "traverse") {
    const bend = 0.16 + (seed % 13) / 100;
    for (let i = 0; i < n; i++) {
      const t = i / (n - 1);
      const x = (t - 0.5) * span * 1.5;
      const y =
        Math.sin(t * Math.PI * (1.05 + bend)) * span * (0.24 + bend) +
        (t - 0.5) * span * 0.16 +
        wob(0.03);
      pts.push([+x.toFixed(6), +y.toFixed(6)]);
    }
    return pts;
  }

  // 往返：u 从 0 升到 1 再回到 0；两条腿分别走不同蜿蜒线路，在中途明显张开，
  // 两端严格汇合在同一登山口——看上去就是「上山一条道、下山另一条道」的叶形。
  const teeth = 3.2 + (seed % 5) * 0.45;
  for (let i = 0; i < n; i++) {
    const t = i / (n - 1);
    const up = t <= 0.5;
    const u = up ? t * 2 : (1 - t) * 2;
    const fade = Math.sin(Math.PI * u); // 两端收敛为 0，保证起终点精确重合
    const x = (u - 0.5) * span * 1.18;
    const zig = Math.sin(u * Math.PI * teeth + (up ? 0 : 1.35)) * span * 0.13 * fade;
    const sep = span * 0.19 * fade;
    const side = up ? 1 : -1;
    const y = u * span * 0.30 + zig + side * sep + wob(0.02);
    pts.push([+x.toFixed(6), +y.toFixed(6)]);
  }
  pts[n - 1] = [pts[0][0], pts[0][1]]; // 原路回到同一个登山口
  return pts;
}

// ---------------------------------------------------------------------------
// 海拔：绝对海拔剖面
// ---------------------------------------------------------------------------
function hump(t, peak) {
  // 0 → 1（在 peak 处达到 1）→ 0，两端为 0 的平滑钟形
  return t <= peak ? smooth(t / peak) : smooth((1 - t) / (1 - peak));
}

function buildElevation(kind, n, h0, top, hEnd, seed) {
  const rnd = makeRng(seed ^ 0x9e3779b9);
  const relief = Math.max(6, (top - h0) * 0.042); // 途中台阶式小起伏
  const cycles = 3 + (seed % 4);
  const out = [];

  for (let i = 0; i < n; i++) {
    const t = i / (n - 1);
    let base;
    if (kind === "outback") {
      // 前 50% 上升、后 50% 下降，两端严格回到登山口海拔
      const u = t <= 0.5 ? t * 2 : (1 - t) * 2;
      base = h0 + (top - h0) * smooth(u);
    } else if (kind === "loop") {
      base = h0 + (top - h0) * hump(t, 0.44);
    } else {
      // 穿越：起点 h0 → 高点 → 另一侧垭口 hEnd
      base = h0 + (top - h0) * hump(t, 0.58) + (hEnd - h0) * smooth(t);
    }
    // 台阶感 + 极轻微噪声；两端不受影响
    const step = Math.sin(t * Math.PI * cycles) * relief * (0.35 + 0.65 * Math.sin(Math.PI * t));
    const noise = (rnd() - 0.5) * relief * 0.5 * Math.sin(Math.PI * t);
    out.push(Math.round(base + step + noise));
  }

  out[0] = h0;
  out[n - 1] = kind === "traverse" ? hEnd : h0;
  return out;
}

function gains(ele) {
  let asc = 0, desc = 0;
  for (let i = 1; i < ele.length; i++) {
    const d = ele[i] - ele[i - 1];
    if (d > 0) asc += d; else desc -= d;
  }
  return { asc: Math.round(asc), desc: Math.round(desc) };
}

// ---------------------------------------------------------------------------
// 路标：起终点语义随形态变化
// ---------------------------------------------------------------------------
const OLD_PLACE_WORDS = {
  outback: ["山门", "林荫道", "观景台", "山脊垭口", "近顶平台", "峰顶"],
  loop: ["环线口", "林间道", "山腰台", "山脊高点", "下行林道", "闭合点"],
  traverse: ["起点牌坊", "谷地段", "中途补给", "主脊垭口", "下行段", "穿越终点"]
};

function markNames(kind, spot) {
  const lm = spot.landmarks;
  if (Array.isArray(lm) && lm.length >= 6) return lm.slice(0, 6);
  if (lm && !Array.isArray(lm)) {
    const key = kind === "loop" ? "loop" : kind === "traverse" ? "traverse" : "outback";
    if (Array.isArray(lm[key]) && lm[key].length >= 6) return lm[key].slice(0, 6);
  }

  const tags = spot.tags || [];
  const has = (...keys) => tags.some((t) => keys.some((k) => t.includes(k)));
  const names = [...OLD_PLACE_WORDS[kind]];
  if (has("水库", "湖泊")) names[2] = "水库观景点";
  else if (has("看海", "海岛", "看澳门")) names[2] = "观海平台";
  else if (has("溯溪", "瀑布")) names[1] = "溪谷瀑潭";
  if (has("人文", "宗教", "古道", "红色", "世界遗产")) names[1] = "古道碑刻";
  if (/国家森林步道/.test(spot.name)) {
    names[0] = "分段起点";
    names[5] = "分段终点";
  }
  return names;
}

function buildMarks(n, distanceKm, kind, spot) {
  const names = markNames(kind, spot);
  const at = (f) => clamp(Math.round(f * (n - 1)), 0, n - 1);
  const dist = (i) => +((distanceKm * i) / (n - 1)).toFixed(1);

  // 往返 / 环线的起点与终点在同一位置，只画一个三角钉，标签注明「起终点」，
  // 不再出现两个标记叠在一起、看起来像「起点终点重合」的错误。
  if (kind === "outback") {
    return [
      { i: at(0), name: `${names[0]}（起终点）`, kind: "start", distKm: 0 },
      { i: at(0.16), name: names[1], kind: "waypoint", distKm: dist(at(0.16)) },
      { i: at(0.34), name: names[2], kind: "waypoint", distKm: dist(at(0.34)) },
      { i: at(0.5), name: names[5], kind: "view", distKm: dist(at(0.5)) },
      { i: at(0.74), name: names[4], kind: "waypoint", distKm: dist(at(0.74)) }
    ];
  }

  if (kind === "loop") {
    return [
      { i: at(0), name: `${names[0]}（起终点）`, kind: "start", distKm: 0 },
      { i: at(0.17), name: names[1], kind: "waypoint", distKm: dist(at(0.17)) },
      { i: at(0.36), name: names[2], kind: "waypoint", distKm: dist(at(0.36)) },
      { i: at(0.52), name: names[3], kind: "view", distKm: dist(at(0.52)) },
      { i: at(0.74), name: names[4], kind: "waypoint", distKm: dist(at(0.74)) }
    ];
  }

  return [
    { i: at(0), name: names[0], kind: "start", distKm: 0 },
    { i: at(0.2), name: names[1], kind: "waypoint", distKm: dist(at(0.2)) },
    { i: at(0.4), name: names[2], kind: "view", distKm: dist(at(0.4)) },
    { i: at(0.62), name: names[3], kind: "waypoint", distKm: dist(at(0.62)) },
    { i: at(0.82), name: names[4], kind: "waypoint", distKm: dist(at(0.82)) },
    { i: n - 1, name: names[5], kind: "end", distKm: distanceKm }
  ];
}

// ---------------------------------------------------------------------------
// 每条线路的路线集
// ---------------------------------------------------------------------------
function routeSetFor(spot) {
  const level = clamp(spot.level || 2, 1, 4);
  const isLongTrail = /国家森林步道|古道|环线|穿越/.test(spot.name) || !!spot.batch;
  const baseKm = clamp(
    Math.min(spot.distanceKm || 0, 60) || [0, 2.6, 5.8, 10.5, 16][level],
    1.8,
    28
  );

  const nameSeed = stableHash(spot.name);
  const knownSummit = Number.isFinite(spot.elevation) && spot.elevation > 120
    ? clamp(Math.round(spot.elevation), 120, 4600)
    : 0;
  const summit = knownSummit ||
    clamp(Math.round(LEVEL_SUMMIT[level] * (0.84 + (nameSeed % 26) / 100)), 300, 3600);
  // 登山口海拔：强度越高，相对山顶越低（爬升越大）
  const ratio = clamp(0.50 - 0.055 * level + (nameSeed % 11) / 100, 0.24, 0.58);
  const h0 = Math.round(clamp(summit * ratio, 60, summit - 140));
  // 穿越线终点是另一侧的垭口，海拔在登山口上下小幅浮动，不会「比起点低一大截」
  const hEnd = Math.round(clamp(h0 * (0.94 + (nameSeed % 14) / 100), h0 * 0.88, h0 * 1.16));

  const scenicTemplates = isLongTrail
    ? [
        { id: "main", name: "主线全程段", kind: "traverse", factor: 1.0, note: "按公开攻略的主线方向取一段代表性走向，入口与出口不同，适合分次完成；实际开放路段以当地公告为准。" },
        { id: "highlight", name: "景观精华段", kind: "outback", factor: 0.42, note: "只走景观最集中的一小段，原路往返，强度低，适合半日体验。" },
        { id: "branch", name: "支线环穿", kind: "loop", factor: 0.30, note: "在支线区域绕行一圈，串联观景点与休息点，回到同一入口。" }
      ]
    : [
        { id: "main", name: "经典主线", kind: "traverse", factor: 1.0, note: "沿主要步道走完全程，入口与出口不同；终点在另一侧山谷，海拔通常与登山口接近。" },
        { id: "view", name: "观景环线", kind: "loop", factor: 0.85, note: "上行与下行走不同路段，串成闭合环线，回到出发点（终点海拔＝起点海拔）。" },
        { id: "short", name: "轻量体验段", kind: "outback", factor: 0.50, note: "取景观集中的一小段原路往返，从同一登山口进出（终点海拔＝起点海拔），适合时间有限时体验。" }
      ];

  const templates = spot.scenic
    ? scenicTemplates
    : isLongTrail
      ? [
          { id: "segment", name: "主线分段徒步", kind: "traverse", factor: 1.0, note: "沿主线方向取一段代表性走向，入口与出口不同；实际开放路段以当地公告为准。" },
          { id: "loop", name: "支线环穿", kind: "loop", factor: 0.42, note: "在支线区域绕行一圈，串联观景点与休息点，起终点一致便于停车（终点海拔＝起点海拔）。" },
          { id: "short", name: "精华短线段", kind: "outback", factor: 0.22, note: "只走景观最集中的一小段，原路往返，从同一登山口进出（终点海拔＝起点海拔）。" }
        ]
      : [
          { id: "classic", name: "经典登顶往返线", kind: "outback", factor: 1.0, note: "从常规登山口沿主径盘升，登顶后沿另一条小径折返，回到同一登山口（终点海拔＝起点海拔）。" },
          { id: "ridge", name: "山脊环线", kind: "loop", factor: 1.18, note: "上行与下行走不同山脊，串成闭合环线，视野变化更丰富。" },
          { id: "wild", name: "溪谷穿越线", kind: "traverse", factor: 1.42, note: "由谷地切上主脊再顺另一侧下行，终点在另一侧垭口，部分路段较野。" }
        ];

  const count = spot.scenic ? 3 : level >= 3 || isLongTrail ? 3 : 2;
  const chosen = templates.slice(0, count);
  const span = clamp(0.0060 + baseKm * 0.0014 + level * 0.002, 0.009, 0.075);

  return chosen.map((tpl, order) => {
    const routeSeed = stableHash(`${spot.name}|${tpl.id}`);
    const distanceKm = +(baseKm * tpl.factor + (order === 0 ? 0 : 0.4)).toFixed(1);

    // 精华段只爬到半山：接近山顶但不等顶，符合「轻量体验」的真实情况
    const topFactor = clamp(0.58 + tpl.factor * 0.42, 0.55, 1);
    const top = Math.round(h0 + (summit - h0) * topFactor);
    const endAlt = tpl.kind === "traverse" ? hEnd : h0;

    const n = spot.scenic ? (tpl.kind === "loop" ? 54 : 46) : tpl.kind === "loop" ? 68 : 56;
    const xy = buildShape(tpl.kind, n, span * (0.92 + tpl.factor * 0.10), routeSeed);
    const ele = buildElevation(tpl.kind, n, h0, top, endAlt, routeSeed);
    const { asc } = gains(ele);

    return {
      id: tpl.id,
      name: tpl.name,
      kind: tpl.kind === "outback" ? "往返" : tpl.kind === "loop" ? "环线" : "穿越",
      distanceKm,
      ascentM: asc,
      hours: +clamp((spot.hours || distanceKm / 3.2) * (0.86 + tpl.factor * 0.28), 0.6, 24).toFixed(1),
      level: clamp(level + (order === 2 && tpl.factor > 1.2 ? 1 : 0), 1, 4),
      note: tpl.note,
      // 起终点海拔 / 最高海拔：界面与自检用来核对剖面是否自洽
      startAlt: h0,
      endAlt: tpl.kind === "traverse" ? endAlt : h0,
      highAlt: Math.max(...ele),
      track: xy.map((p, i) => [p[0], p[1], ele[i]]),
      marks: buildMarks(n, distanceKm, tpl.kind, spot)
    };
  });
}

const routes = {};
for (const spot of spots) routes[spot.name] = routeSetFor(spot);

const output = {
  version: 2,
  generatedBy: "tools/build-routes.mjs",
  notice: "示意线路走向与示意海拔剖面，非实测 GPS 轨迹；仅用于软件内地图展示路线形态，不可作为导航依据。",
  coordinateSystem: "相对偏移 [dLon, dLat, elevation(米，绝对海拔)]，由 RouteCatalog 叠加到线路参考点。",
  routes
};

const dest = path.join(dataDir, "routes.json");
fs.writeFileSync(dest, JSON.stringify(output), "utf8");

// ---------------------------------------------------------------------------
// 自检：形态与海拔必须自洽
// ---------------------------------------------------------------------------
const all = Object.values(routes).flat();
const problems = [];
for (const [spotName, list] of Object.entries(routes)) {
  for (const r of list) {
    const first = r.track[0];
    const last = r.track[r.track.length - 1];
    if (r.kind === "往返" || r.kind === "环线") {
      if (Math.abs(first[2] - last[2]) > 0) problems.push(`${spotName}/${r.name}: 端点海拔不一致`);
      if (Math.abs(first[0] - last[0]) > 1e-6 || Math.abs(first[1] - last[1]) > 1e-6)
        problems.push(`${spotName}/${r.name}: ${r.kind}起终点坐标未重合`);
    } else if (Math.abs(last[2] - r.endAlt) > 0) {
      problems.push(`${spotName}/${r.name}: 终点海拔与 endAlt 不符`);
    }
    if (r.highAlt <= Math.max(first[2], last[2])) problems.push(`${spotName}/${r.name}: 最高点不高于端点`);
  }
  const sigs = list.map((r) => r.track.map((p) => `${p[0].toFixed(3)},${p[1].toFixed(3)}`).join(";"));
  if (new Set(sigs).size !== sigs.length) problems.push(`${spotName}: 存在形态完全相同的路线`);
}

const kinds = all.reduce((m, r) => ((m[r.kind] = (m[r.kind] || 0) + 1), m), {});
const pointTotal = all.reduce((s, r) => s + r.track.length, 0);
console.log(`线路数: ${Object.keys(routes).length} 条 / 生成路线 ${all.length} 条`);
console.log(`形态分布: ${Object.entries(kinds).map(([k, v]) => k + " " + v).join(" / ")}`);
console.log(`轨迹点合计: ${pointTotal} / 输出 ${(fs.statSync(dest).size / 1024).toFixed(0)} KB`);
console.log(`自洽校验: ${problems.length === 0 ? "OK" : problems.length + " 处问题"}`);
for (const p of problems.slice(0, 8)) console.log("  - " + p);
const sample = routes[spots[0].name][0];
console.log(
  `示例 ${spots[0].name}: ${sample.name} / ${sample.kind} / 登山口 ${sample.startAlt} m → 最高 ${sample.highAlt} m → 终点 ${sample.endAlt} m / 爬升 ${sample.ascentM} m`
);
