// Ready-made cross-sections for bodies, the player's own ones, and nose and tail shapes. They only change a body's rings, so the game
// needs to know nothing about them.
import { ringOffsets, clampSides, orderedRings, isPointRing } from './geometry.js';

const R5 = v => Math.round(v * 1e5) / 1e5;

// ---- outlines: the right half from the top middle to the bottom middle, in a box from -1 to 1. `!` is an edge that stays sharp.
const bez = (a, b, c, d, n = 14) => Array.from({ length: n }, (_, i) => { const t = (i + 1) / n, s = 1 - t; return [0, 1].map(k => s * s * s * a[k] + 3 * s * s * t * b[k] + 3 * s * t * t * c[k] + t * t * t * d[k]); });
const path = (...steps) => {
  const out = [{ p: [0, 1] }];
  for (const s of steps) {
    const sharp = s[s.length - 1] === '!', pts = sharp ? s.slice(0, -1) : s, from = out[out.length - 1].p;
    const add = pts.length === 3 ? bez(from, ...pts) : [pts[0]];
    add.forEach((p, i) => out.push({ p, sharp: (sharp && i === add.length - 1) || undefined }));
  }
  return out;
};
const HALF = {
  teardrop: path([[0.13, 0.83], [1, 0.62], [1, -0.28]], [[1, -0.7], [0.55, -1], [0, -1]]),
  egg: path([[0.42, 1], [0.8, 0.45], [0.95, 0]], [[1, -0.2], [1, -1], [0, -1]]),
  flat: path([[0.55, 1], [1, 0.62], [1, 0.05]], [[1, -0.35], [1, -0.72], [0.93, -0.86]], [[0.88, -0.97], [0.8, -1], [0.7, -1]], [[0, -1]]),
  slab: path([[0.42, 1]], [[0.56, 1], [0.62, 0.97], [0.66, 0.86]], [[0.97, -0.72]], [[1.02, -0.92], [0.97, -1], [0.84, -1]], [[0, -1]]),
  chine: path([[0.42, 1], [0.6, 0.3], [1, -0.08], '!'], [[0.72, -0.6], [0.5, -1], [0, -1]]),
  facet: path([[0.3, 1], '!'], [[1, -0.1], '!'], [[0.55, -1], '!'], [[0, -1]]),
  bubble: path([[0.62, 1], [1, 0.72], [1, 0.3]], [[1, 0.12], [0.96, -0.04], [0.88, -0.16], '!'], [[0.95, -0.62], [0.62, -1], [0, -1]]),
  spine: path([[0.12, 1], [0.17, 0.9], [0.24, 0.52], '!'], [[0.62, 0.5], [1, 0.28], [1, -0.24]], [[1, -0.68], [0.55, -1], [0, -1]]),
  cheeks: path([[0.3, 1], [0.46, 0.72], [0.5, 0.36], '!'], [[0.86, 0.34]], [[0.96, 0.32], [1, 0.25], [1, 0.12]], [[1, -0.6]], [[1, -0.85], [0.92, -1], [0.72, -1]], [[0, -1]]),
};

/** The shapes on offer; the first three are plain numbers (width, height and roundness), the rest are drawn point by point. */
export const SECTIONS = [
  ['circle', 'Circle'], ['oval', 'Oval'], ['square', 'Rounded square'], ['teardrop', 'Teardrop'], ['flat', 'Flat bottom'], ['egg', 'Egg'], ['slab', 'Sloped sides'],
  ['chine', 'Sharp sides (stealth)'], ['facet', 'Flat faces (stealth)'], ['bubble', 'Double bubble'], ['spine', 'With a spine'], ['cheeks', 'With side intakes'], ['shoulders', 'Blended shoulders'],
].map(([id, label]) => ({ id, label }));

/** m + 1 points along a line from its start to its end, the same distance apart. */
function along(line, m) {
  const cum = [0];
  for (let i = 1; i < line.length; i++) cum.push(cum[i - 1] + Math.hypot(line[i][0] - line[i - 1][0], line[i][1] - line[i - 1][1]));
  const out = [];
  for (let k = 0, i = 1; k <= m; k++) {
    const d = cum[cum.length - 1] * k / m;
    while (i < line.length - 1 && cum[i] < d) i++;
    const l = cum[i] - cum[i - 1], t = l > 1e-12 ? (d - cum[i - 1]) / l : 0;
    out.push([0, 1].map(c => line[i - 1][c] + (line[i][c] - line[i - 1][c]) * Math.min(1, t)));
  }
  return out;
}

/** Splits `count` steps over the stretches between sharp edges: the edges go to the places nearest `at` (0 to count), each stretch gets one or more. */
function places(at, count) {
  const out = at.map(Math.round);
  for (let i = 0; i < out.length; i++) out[i] = Math.max(out[i], i + 1, i ? out[i - 1] + 1 : 0);
  for (let i = out.length - 1; i >= 0; i--) out[i] = Math.min(out[i], count - (out.length - i));
  return out;
}

/** A drawn outline as `sides` points round a box from -1 to 1: top first, then towards +x, the same on both sides, its sharp edges kept. */
function drawn(half, sides) {
  const n = clampSides(sides), h = n / 2;
  let sharp = half.map((q, i) => (q.sharp ? i : -1)).filter(i => i >= 0);
  if (sharp.length > h - 1) sharp = sharp.slice(0, h - 1);
  // An edge sits where a circle has a point in that direction, so a body that goes from round to sharp doesn't twist.
  const at = places(sharp.map(i => Math.atan2(half[i].p[0], half[i].p[1]) / Math.PI * h), h);
  const right = [];
  const stops = [0, ...sharp, half.length - 1], steps = [0, ...at, h];
  for (let s = 0; s + 1 < stops.length; s++) {
    const part = along(half.slice(stops[s], stops[s + 1] + 1).map(q => q.p), steps[s + 1] - steps[s]);
    right.push(...(s ? part.slice(1) : part));
  }
  return mirrored(right, n);
}

const mirrored = (right, n) => Array.from({ length: n }, (_, k) => (k <= n / 2 ? right[k] : [-right[n - k][0], right[n - k][1]]));

// ---- blended shoulders: a body that runs out into a thin edge on both sides, as where a fighter's wing grows out of it. It keeps its
// three numbers in the ring (`shoulders`), so they stay sliders: the body's share of the width, how high the edge lies (-1 the bottom,
// 1 the top) and how thick it is where it meets the body, as a share of the height.
export const SHOULDERS = { body: 0.55, edge: 0.15, thick: 0.14 };
const within = (v, lo, hi, or) => (Number.isFinite(+v) ? Math.min(hi, Math.max(lo, +v)) : or);
export const shouldersOf = o => ({ body: within(o?.body, 0.1, 1, SHOULDERS.body), edge: within(o?.edge, -0.8, 0.8, SHOULDERS.edge), thick: within(o?.thick, 0.01, 0.6, SHOULDERS.thick) });

/** Unit points (in a box from -1 to 1) of a body with blended shoulders; a and b: half its width and height, for an even fillet. */
export function shoulderPoints(o, sides, a = 1, b = 0.6) {
  const n = clampSides(sides), { body, edge, thick } = shouldersOf(o), wing = 1 - body, soft = Math.min(0.5, 0.12 + wing * a / b * 0.3);
  const hump = (x, p) => (x >= body ? 0 : Math.pow(1 - Math.pow(x / body, p), 1 / p));
  const skin = x => thick * Math.sqrt(Math.max(0, 1 - x * x));
  const over = (u, v) => { const d = Math.max(0, soft - Math.abs(u - v)) / soft; return Math.max(u, v) + d * d * soft / 4; };
  // Heights above (and below) the edge's own line, so that both skins meet in it whatever its height.
  const line = (tall, p) => { const top = over(tall, thick), y = x => (x >= 1 ? 0 : over(tall * hump(x, p), skin(x) * Math.min(1, wing * 12)) * tall / top); return Array.from({ length: 241 }, (_, i) => { const x = Math.sin(i / 240 * Math.PI / 2); return [x, y(x)]; }); };
  const up = line(1 - edge, 2).map(p => [p[0], edge + p[1]]), down = line(1 + edge, 2.4).map(p => [p[0], edge - p[1]]);
  // Evenly spread by real length, and the edge is always the same point, so it runs as one line along the body.
  const even = (l, m) => along(l.map(p => [p[0] * a, p[1] * b]), m).map(p => [p[0] / a, p[1] / b]), q = Math.floor(n / 4);
  return mirrored([...even(up, q), ...even(down.reverse(), n / 2 - q).slice(1)], n);
}

/** Unit points (in a box from -1 to 1) of one of the drawn sections; null for the ones that are plain numbers. */
export const sectionPoints = (id, sides) => (id === 'shoulders' ? shoulderPoints(SHOULDERS, sides) : HALF[id] ? drawn(HALF[id], clampSides(sides)) : null);

/** The box a ring's points fill: half its width and height, and its middle above or below the ring's own middle. */
function boxOf(ring, sides) {
  const off = ringOffsets(ring, sides), all = Array.isArray(ring.points) && ring.points.length >= 3 ? ring.points : off, xs = all.map(p => +p[0]), ys = all.map(p => +p[1]);
  return { off, a: Math.max(0.005, (Math.max(...xs) - Math.min(...xs)) / 2), b: Math.max(0.005, (Math.max(...ys) - Math.min(...ys)) / 2), cx: (Math.max(...xs) + Math.min(...xs)) / 2, cy: (Math.max(...ys) + Math.min(...ys)) / 2 };
}

const DEG = Math.PI / 180;
/** Where a ring stands: `x` metres to the side, `top` and `side` degrees its top and its outer edge lean forward (a raked intake lip). */
export function poseOf(ring, sides) {
  if (!Array.isArray(ring.points) || ring.points.length < 3) return { x: 0, top: 0, side: 0 };
  const { off, cx } = boxOf(ring, sides), n = off.length, my = off.reduce((t, p) => t + p[1], 0) / n, mx = off.reduce((t, p) => t + p[0], 0) / n, mz = off.reduce((t, p) => t + (p[2] || 0), 0) / n;
  let xx = 0, yy = 0, xy = 0, xz = 0, yz = 0;
  for (const p of off) { const x = p[0] - mx, y = p[1] - my, z = (p[2] || 0) - mz; xx += x * x; yy += y * y; xy += x * y; xz += x * z; yz += y * z; }
  const det = xx * yy - xy * xy;
  if (!(det > 1e-12)) return { x: R5(cx), top: 0, side: 0 };
  return { x: R5(cx), top: Math.round(Math.atan((yz * xx - xz * xy) / det) / DEG * 100) / 100, side: Math.round(Math.atan((xz * yy - yz * xy) / det) / DEG * 100) / 100 };
}

/** The ring moved to the side and leaned; what isn't named stays as it is. Its width, height and shape don't change. */
export function withPose(ring, want, sides) {
  const n = clampSides(sides), now = poseOf(ring, n), to = { ...now, ...want }, plain = !Array.isArray(ring.points) || ring.points.length < 3;
  if (plain && !to.x && !to.top && !to.side) return ring;
  const { off, cx, cy } = boxOf(ring, n), was = [Math.tan(now.side * DEG), Math.tan(now.top * DEG)], is = [Math.tan(to.side * DEG), Math.tan(to.top * DEG)];
  return { ...ring, points: off.map(([x, y, z = 0]) => { const u = x - cx, v = y - cy; return [R5(u + to.x), R5(y), R5(z + u * (is[0] - was[0]) + v * (is[1] - was[1]))]; }) };
}

function shaped(ring, box, points) {
  const out = { ...ring, y: R5((+ring.y || 0) + box.cy), width: R5(2 * box.a), height: R5(2 * box.b), roundness: 1 };
  if (points) out.points = points.map(p => [R5(box.a * p[0]), R5(box.b * p[1]), 0]); else delete out.points;
  delete out.shoulders;
  return out;
}

/** The ring with blended shoulders by these numbers (the ones left out stay as they are), in the size it has. */
export function withShoulders(ring, o, sides) {
  const n = clampSides(sides), box = boxOf(ring, n), now = shouldersOf({ ...ring.shoulders, ...o });
  // A high or low edge doesn't fill the ring's own height: go by the height it has, or every change would shrink it a little.
  if (ring.shoulders) Object.assign(box, { a: Math.max(0.005, ring.width / 2), b: Math.max(0.005, ring.height / 2), cy: 0 });
  return { ...withPose(shaped(ring, box, shoulderPoints(now, n, box.a, box.b)), poseOf(ring, n), n), shoulders: { body: R5(now.body), edge: R5(now.edge), thick: R5(now.thick) } };
}

/** The ring with another section, in the size it has. `section`: one of SECTIONS' ids, or points in a box from -1 to 1 (a player's own). */
export function withSection(ring, section, sides) {
  if (section === 'shoulders' || section?.shoulders) return withShoulders(ring, section.shoulders, sides);
  return withPose(reshaped(ring, section, sides), poseOf(ring, clampSides(sides)), sides);
}
function reshaped(ring, section, sides) {
  const n = clampSides(sides), box = boxOf(ring, n);
  if (Array.isArray(section)) return shaped(ring, box, fitted(section, n));
  if (section === 'circle') { const d = R5(box.a + box.b); return { ...shaped(ring, box, null), width: d, height: d }; }
  if (section === 'oval') return shaped(ring, box, null);
  if (section === 'square') return { ...shaped(ring, box, null), roundness: 0.2 };
  return shaped(ring, box, sectionPoints(section, n));
}

/** A ring's section on its own: its points in a box from -1 to 1, whatever its size. */
export function sectionOf(ring, sides) {
  const { off, a, b, cx, cy } = boxOf(ring, clampSides(sides));
  return off.map(p => [R5((p[0] - cx) / a), R5((p[1] - cy) / b)]);
}

/** Points round a section made for another number of sides: its sharp edges stay where they are, the rest is spread evenly between them. */
export function fitted(points, sides) {
  const n = clampSides(sides), m = points.length;
  const src = points.map(p => [+p[0] || 0, +p[1] || 0]);
  if (m === n) return src;
  const turn = i => {
    const a = src[(i + m - 1) % m], b = src[i], c = src[(i + 1) % m], u = [b[0] - a[0], b[1] - a[1]], v = [c[0] - b[0], c[1] - b[1]];
    const l = Math.hypot(...u) * Math.hypot(...v);
    return l > 1e-12 ? Math.acos(Math.max(-1, Math.min(1, (u[0] * v[0] + u[1] * v[1]) / l))) : 0;
  };
  // A corner counts as sharp when it turns much more than a plain circle of so many points does.
  const limit = Math.max(0.5, 2 * 2 * Math.PI / m);
  const even = m % 2 === 0 && src.every((p, k) => { const q = src[(m - k) % m]; return Math.abs(p[0] + q[0]) < 1e-3 && Math.abs(p[1] - q[1]) < 1e-3; });
  const run = (line, sharpAt, count) => {
    let sharp = sharpAt.slice(0, Math.max(0, count - 1));
    const at = places(sharp.map(i => i / (line.length - 1) * count), count), stops = [0, ...sharp, line.length - 1], steps = [0, ...at, count], out = [];
    for (let s = 0; s + 1 < stops.length; s++) { const part = along(line.slice(stops[s], stops[s + 1] + 1), steps[s + 1] - steps[s]); out.push(...(s ? part.slice(1) : part)); }
    return out;
  };
  const sharp = src.map((_, i) => i).filter(i => i > 0 && turn(i) > limit);
  if (even) return mirrored(run(src.slice(0, m / 2 + 1), sharp.filter(i => i < m / 2), n / 2), n);
  return run([...src, src[0]], sharp, n).slice(0, n);
}

/** The same ring at another width; a drawn cross-section is stretched with it, about its own middle. */
export function withWidth(ring, width, sides) {
  if (!ring.points?.length) return { ...ring, width };
  const pose = poseOf(ring, sides), k = width / Math.max(1e-6, +ring.width || 0);
  return { ...withPose({ ...ring, points: ring.points.map(p => { const q = [...p]; q[0] = pose.x + (q[0] - pose.x) * k; return q; }) }, pose, sides), width };
}

/** How big a ring is and where: its top, bottom and whole width in the body's own space. */
export function ringSize(ring, sides) {
  if (!ring.points?.length) { const y = +ring.y || 0, h = Math.max(0, +ring.height || 0) / 2; return { top: y + h, bottom: y - h, wide: Math.max(0, +ring.width || 0) }; }
  const { b, a, cy } = boxOf(ring, sides), y = (+ring.y || 0) + cy; return { top: y + b, bottom: y - b, wide: 2 * a };
}

/** The same ring between another top and bottom; a drawn cross-section is stretched with it and leans as it did. */
export function withHeights(ring, top, bottom, sides) {
  const tall = Math.max(0, top - bottom), mid = (top + bottom) / 2;
  if (!ring.points?.length) return { ...ring, y: R5(mid), height: R5(tall) };
  const { b, cy } = boxOf(ring, sides), k = Math.max(0.005, tall) / (2 * b), pose = poseOf(ring, sides);
  return { ...withPose({ ...ring, points: ring.points.map(p => { const q = [...p]; q[1] = R5(q[1] * k); return q; }) }, pose, sides), y: R5(mid - cy * k), height: R5(tall) };
}

/** The rings between two others (places in nose-to-tail order) go from the one's shape to the other's, in the sizes they have. */
export function blendSections(f, from, to) {
  const order = orderedRings(f), n = clampSides(f.sides), first = Math.min(from, to), last = Math.max(from, to);
  if (last - first < 2) return null;
  const a = sectionOf(order[first], n), b = sectionOf(order[last], n), z0 = +order[first].z, z1 = +order[last].z, out = new Map();
  for (let i = first + 1; i < last; i++) {
    if (isPointRing(order[i])) continue;
    const t = Math.abs(z1 - z0) > 1e-6 ? (order[i].z - z0) / (z1 - z0) : (i - first) / (last - first);
    const s = order[first].shoulders, e = order[last].shoulders;
    if (s && e) { const p = shouldersOf(s), q = shouldersOf(e), mix = k => p[k] + (q[k] - p[k]) * t; out.set(order[i], withShoulders(order[i], { body: mix('body'), edge: mix('edge'), thick: mix('thick') }, n)); continue; }
    out.set(order[i], withSection(order[i], a.map((p, k) => [p[0] + (b[k][0] - p[0]) * t, p[1] + (b[k][1] - p[1]) * t]), n));
  }
  return out;
}

// ---- noses and tails

const vonKarman = t => { const a = Math.acos(Math.max(-1, Math.min(1, 1 - 2 * t))); return Math.sqrt(Math.max(0, (a - Math.sin(2 * a) / 2) / Math.PI)); };
const ellipse = t => Math.sqrt(Math.max(0, 2 * t - t * t));
/** Width and height at t (0 the tip, 1 where the body takes over), as shares of the body there; `slim`: length over half the body's height. */
const ogive = (t, slim) => { const l = Math.max(1, slim), rho = (1 + l * l) / 2, x = l * (1 - t); return Math.sqrt(Math.max(0, rho * rho - x * x)) + 1 - rho; };

export const ENDS = [
  { id: 'cone', label: 'Cone', at: t => [t, t] },
  { id: 'ogive', label: 'Pointed (fighter)', tail: 'Pointed', at: (t, slim) => { const r = ogive(t, slim); return [r, r]; } },
  { id: 'radar', label: 'Slim round (radar)', tail: 'Slim round', at: t => { const r = vonKarman(t); return [r, r]; } },
  { id: 'round', label: 'Round (airliner)', tail: 'Round', at: t => { const r = ellipse(t); return [r, r]; } },
  { id: 'flat', label: 'Flat and wide', tip: [0.55, 0.06], at: (t, slim) => { const e = 0.55 + 0.45 * ellipse(t); return [e, 0.06 + 0.94 * ogive(t, slim)]; } },
  { id: 'open', label: 'Open (intake)', tail: 'Open (nozzle)', tip: [0.72, 0.72], open: true, at: t => { const r = 0.72 + 0.28 * ellipse(t); return [r, r]; } },
];

/** The ring (in nose-to-tail order) where a new nose or tail starts by itself: the first one from that end that is nearly as big as the body gets near there. */
export function shoulderOf(f, nose = true) {
  const order = orderedRings(f), n = clampSides(f.sides), at = nose ? order.map((_, i) => i) : order.map((_, i) => order.length - 1 - i);
  const size = i => { if (isPointRing(order[i])) return 0; const b = boxOf(order[i], n); return Math.sqrt(b.a * b.b); };
  const half = at.slice(0, Math.max(2, Math.ceil(order.length * 0.7)));
  const most = Math.max(...half.map(size));
  return half.find((i, k) => k > 0 && size(i) >= 0.8 * most) ?? half[half.length - 1];
}

/** How long the nose (or tail) in front of a ring is now, and how far its tip lies above that ring's middle. */
export function endNow(f, nose, shoulder = shoulderOf(f, nose)) {
  const order = orderedRings(f), n = clampSides(f.sides), tip = order[nose ? 0 : order.length - 1], s = order[shoulder];
  const mid = r => (isPointRing(r) ? +r.y || 0 : (+r.y || 0) + boxOf(r, n).cy);
  return { shoulder, length: R5(Math.abs(tip.z - s.z)), rise: R5(mid(tip) - mid(s)) };
}

/** A body with another nose (or tail): new rings from the shoulder ring to the tip, in the shoulder's own section. Returns { rings, open } or null. */
export function withEnd(f, nose, id, { shoulder = null, length = null, rise = null, rings = 7 } = {}) {
  const kind = ENDS.find(e => e.id === id), order = orderedRings(f), n = clampSides(f.sides);
  if (!kind || order.length < 2) return null;
  const now = endNow(f, nose, shoulder ?? shoulderOf(f, nose)), s = order[now.shoulder];
  if (!s || isPointRing(s)) return null;
  const box = boxOf(s, n), section = sectionOf(s, n), plain = !Array.isArray(s.points) || s.points.length < 3;
  const len = Math.max(0.05, length ?? (now.length > 0.05 ? now.length : 2 * box.b)), up = rise ?? now.rise, mid = (+s.y || 0) + box.cy, slim = len / Math.sqrt(box.a * box.b);
  const made = [];
  for (let i = 0; i < rings; i++) {
    // Closer together near the tip, where the shape bends most.
    const t = Math.pow(i / rings, 1.6), z = R5(+s.z + (nose ? 1 : -1) * len * (1 - t)), y = mid + up * (1 - t) * (1 - t);
    const [w, h] = kind.at(t, slim);
    if (w < 1e-4 && h < 1e-4) { made.push({ z, y: R5(y), width: 0, height: 0, roundness: 1 }); continue; }
    const ring = { z, y: R5(y), width: R5(2 * box.a * w), height: R5(2 * box.b * h), roundness: plain ? s.roundness ?? 1 : 1 };
    if (!plain) ring.points = section.map(p => [R5(box.a * w * p[0]), R5(box.b * h * p[1]), 0]);
    made.push(ring);
  }
  const kept = nose ? order.slice(now.shoulder) : order.slice(0, now.shoulder + 1);
  return { rings: nose ? [...made, ...kept] : [...kept, ...made.reverse()], open: kind.open ? R5(Math.min(len * 1.5, 3)) : 0, length: len, rise: up, shoulder: now.shoulder };
}

// ---- little pictures of them

export const svg = (d, extra = '') => `<svg viewBox="-1.15 -1.15 2.3 2.3" class="section-pic" aria-hidden="true"><path d="${d}"/>${extra}</svg>`;
export const line = pts => pts.map((p, i) => `${i ? 'L' : 'M'}${p[0].toFixed(3)} ${(-p[1]).toFixed(3)}`).join('') + 'Z';
const PLAIN = { circle: { width: 2, height: 2, roundness: 1 }, oval: { width: 2, height: 1.3, roundness: 1 }, square: { width: 2, height: 2, roundness: 0.2 } };
export const sectionPicture = section => svg(line(Array.isArray(section) ? section : PLAIN[section] ? ringOffsets(PLAIN[section], 32) : sectionPoints(section, 32)));
export function endPicture(id, nose = true) {
  const kind = ENDS.find(e => e.id === id), side = Array.from({ length: 15 }, (_, i) => { const t = Math.pow(i / 14, 1.6); return [t, kind.at(t, 3)[1]]; });
  const X = t => (nose ? 1 : -1) * (1 - 2 * t), top = side.map(([t, r]) => [X(t), r * 0.62]);
  return svg(line([...top, ...top.map(p => [p[0], -p[1]]).reverse()]));
}
