// Windows and holes in the skin, for the builder's picture. The plane's file has them cut into its bodies already
// (SkinOpenings.cs); this does the same to what the builder draws, step by step, so both look alike. Plane space throughout.
import { vec, decalFrames, CENTRE_TOL } from './geometry.js';
import { doorsOf, MAX_DOORS } from './skindoors.js';

export const KINDS = [['window', 'Window (dark, as from outside)'], ['glass', 'Glass (see through)'], ['hole', 'Hole']];
export const MAX_OPENINGS = 64, MAX_IN_ROW = 60, MAX_IN_ALL = 400;
const SEARCH = 0.4, FACING = 0.2;
const clamp = (v, lo, hi) => (Number.isFinite(+v) ? Math.max(lo, Math.min(hi, +v)) : lo);
const { add, sub, mul, dot, cross, len, norm } = {
  ...vec, dot: (a, b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2],
  cross: (a, b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]],
};

/** Ready-made ones to start from: [id, label, what it sets]. */
export const READY = [
  ['cabin', 'Airliner cabin windows (a row)', { name: 'Cabin windows', kind: 'window', width_m: 0.26, height_m: 0.36, corners: 0.7, taper: 0, lean: 0, frame_m: 0.025, count: 12, spacing_m: 0.52 }],
  ['porthole', 'Round porthole', { name: 'Porthole', kind: 'window', width_m: 0.4, height_m: 0.4, corners: 1, taper: 0, lean: 0, frame_m: 0.04, count: 1 }],
  ['cockpit', 'Cockpit side window', { name: 'Cockpit window', kind: 'window', width_m: 0.7, height_m: 0.45, corners: 0.25, taper: 0.25, lean: -0.35, frame_m: 0.03, count: 1 }],
  ['door', 'Open door', { name: 'Door', kind: 'hole', width_m: 0.8, height_m: 1.6, corners: 0.35, taper: 0, lean: 0, frame_m: 0.03, depth_m: 0.4, count: 1, mirror: false }],
  ['wheelwell', 'Wheel well', { name: 'Wheel well', kind: 'hole', width_m: 0.84, height_m: 1.25, corners: 0.12, taper: 0, lean: 0, frame_m: 0.02, depth_m: 0.45, ribs: true, doors: 2, count: 1 }],
  ['gunport', 'Gun port', { name: 'Gun port', kind: 'hole', width_m: 0.34, height_m: 0.13, corners: 1, taper: 0, lean: 0, frame_m: 0.012, depth_m: 0.35, count: 1, mirror: false }],
  ['vents', 'Cooling slots (a row)', { name: 'Cooling slots', kind: 'hole', width_m: 0.05, height_m: 0.3, corners: 1, taper: 0, lean: 0.3, frame_m: 0, depth_m: 0.06, count: 6, spacing_m: 0.11 }],
];

/** A new one from a ready-made kind, to be placed on the skin; both sides unless it says otherwise. */
export function newOpening(set, at) {
  return { id: `opening-${Math.random().toString(36).slice(2, 8)}`, position: at.map(v => Math.round(v * 1e4) / 1e4), normal: [1, 0, 0], rotation_deg: 0, mirror: true, ...set };
}

/** The outline round (0, 0), anticlockwise and always convex (SkinOpenings.Outline). */
export function outlineOf(o) {
  const hw = clamp(o.width_m ?? 0.26, 0.02, 10) / 2, hh = clamp(o.height_m ?? 0.36, 0.02, 10) / 2, tip = clamp(o.point_m || 0, 0, 0.8 * hh), side = hh - tip, r = clamp(o.corners ?? 0.7, 0, 1) * Math.min(hw, side);
  const steps = r < 0.002 ? 0 : Math.min(10, Math.max(2, Math.ceil(Math.sqrt(r) * 12)));
  const taper = clamp(o.taper || 0, -0.7, 0.7), lean = clamp(o.lean || 0, -1, 1), list = [];
  const add = (x, y) => {
    const up = (y / hh + 1) / 2;
    x = x * (taper > 0 ? 1 - taper * up : 1 + taper * (1 - up)) + lean * y;
    const same = p => Math.abs(p[0] - x) < 1e-5 && Math.abs(p[1] - y) < 1e-5;
    if (!(list.length && (same(list[list.length - 1]) || same(list[0])))) list.push([x, y]);
  };
  for (let c = 0; c < 4; c++) {
    const cx = (c === 0 || c === 1 ? 1 : -1) * (hw - (steps ? r : 0)), cy = (c === 1 || c === 2 ? 1 : -1) * (side - (steps ? r : 0));
    for (let i = 0; i <= steps; i++) {
      const a = (c - 1 + (steps ? i / steps : 0)) * Math.PI / 2;
      const x = cx + (steps ? r * Math.cos(a) : 0), y = cy + (steps ? r * Math.sin(a) : 0);
      add(x, y + (c === 1 || c === 2 ? tip : -tip) * (1 - Math.abs(x) / hw));
    }
    if (tip > 0 && c === 1) add(0, hh);
    if (tip > 0 && c === 3) add(0, -hh);
  }
  return list;
}

/** Every window an opening stands for: its row, running back along the plane, and the copy on the other side (SkinOpenings.Places). */
export function placesOf(o) {
  const f = decalFrames({ position: o.position, normal: o.normal, rotation_deg: o.rotation_deg })[0], line = outlineOf(o);
  let back = sub([0, 0, -1], mul(f.n, -f.n[2]));
  back = len(back) < 0.2 ? f.right : norm(back);
  const count = Math.max(1, Math.min(MAX_IN_ROW, Math.round(+o.count || 1))), apart = clamp(o.spacing_m ?? 0.5, 0.02, 20), list = [];
  for (let i = 0; i < count; i++) list.push({ at: add(f.pos, mul(back, i * apart)), right: f.right, up: f.up, out: f.n, line, number: i, along: i * apart });
  if (o.mirror && Math.abs(f.pos[0]) > CENTRE_TOL) {
    const m = v => [-v[0], v[1], v[2]], turned = line.map(p => [-p[0], p[1]]).reverse();
    for (const p of [...list]) list.push({ at: m(p.at), right: cross(m(p.out), m(p.up)), up: m(p.up), out: m(p.out), line: turned, number: p.number, along: p.along });
  }
  for (const p of list) p.radius = Math.max(...p.line.map(q => Math.hypot(q[0], q[1])));
  return list;
}

/** What of a polygon lies on a line's good side (0 and up), and what doesn't. */
function split(poly, side) {
  const ds = poly.map(p => { const d = side(p); return Math.abs(d) < 1e-7 ? 0 : d; });
  if (ds.every(d => d >= 0)) return [poly, []];
  if (ds.every(d => d <= 0)) return [[], poly];
  const inn = [], out = [];
  poly.forEach((a, i) => {
    const j = (i + 1) % poly.length, b = poly[j], da = ds[i], db = ds[j];
    if (da >= 0) inn.push(a);
    if (da <= 0) out.push(a);
    if ((da < 0 && db > 0) || (da > 0 && db < 0)) { const k = da / (da - db), p = a.map((v, c) => v + k * (b[c] - v)); inn.push(p); out.push(p); }
  });
  return [inn, out];
}
function areaOf(p) {
  let sum = [0, 0, 0];
  for (let k = 1; k + 1 < p.length; k++) sum = add(sum, cross(sub(p[k], p[0]), sub(p[k + 1], p[0])));
  return len(sum) / 2;
}

/** The skins (by number) that have clear glass in them after cutOpenings: one can look into those. */
export const seenInto = jobs => new Set(jobs.filter(j => j.done && j.kind === 'glass').flatMap(j => j.pane.map(p => p[0])));

/**
 * Cuts windows out of what is drawn. `skins`: { corners (x, y, z of every triangle's corners in plane space), turned (its
 * triangles are wound the other way round), layer (paint over a skin: only cut) }. `jobs`: { kind, where (placesOf), depth, frame }.
 * Returns the cut pieces of each skin, { skin: Map(triangle -> its polygons, or [] where nothing is left) }, a corner being
 * [x, y, z, a, b, c] with its shares of the triangle's three corners, and fills in each job: `done`, `area`, `host` ([skin,
 * triangle] it sits in), `pane` ([skin, triangle, polygon]), `walls` and `ring` (polygons facing the right way), `leaves` (skindoors.js).
 */
export function cutOpenings(skins, jobs) {
  const result = skins.map(() => new Map());
  if (!jobs.length) return result;
  const lo = [1e9, 1e9, 1e9], hi = [-1e9, -1e9, -1e9];
  for (const { where: w } of jobs) for (let q = 0; q < 3; q++) { const r = w.radius + 2 * SEARCH + 0.4 * w.along; lo[q] = Math.min(lo[q], w.at[q] - r); hi[q] = Math.max(hi[q], w.at[q] + r); }
  // The triangles near any of them: { t, p: corners, out }.
  const near = skins.map(s => {
    const list = [], c = s.corners;
    for (let i = 0; i + 8 < c.length; i += 9) {
      let away = false;
      for (let q = 0; q < 3 && !away; q++) away = (c[i + q] < lo[q] && c[i + 3 + q] < lo[q] && c[i + 6 + q] < lo[q]) || (c[i + q] > hi[q] && c[i + 3 + q] > hi[q] && c[i + 6 + q] > hi[q]);
      if (away) continue;
      const p = [[c[i], c[i + 1], c[i + 2], 1, 0, 0], [c[i + 3], c[i + 4], c[i + 5], 0, 1, 0], [c[i + 6], c[i + 7], c[i + 8], 0, 0, 1]];
      const o = cross(sub(p[1], p[0]), sub(p[2], p[0])), l = len(o);
      if (l < 1e-12) continue;
      const mid = mul(add(add(p[0], p[1]), p[2]), 1 / 3);
      list.push({ t: i / 9, p, out: mul(o, (s.turned ? -1 : 1) / l), mid, far: Math.max(...p.map(q => len(sub(q, mid)))) });
    }
    return list;
  });
  const whole = near.flatMap((l, i) => (skins[i].layer ? [] : l));
  const live = near.map(l => l.map(x => ({ ...x })));
  let low = 0;
  for (const job of jobs) {
    if (job.where.number === 0) low = 0;       // (a row follows the skin from one window to the next)
    low = cutOne(skins, live, whole, result, job, low);
  }
  live.forEach((list, i) => {
    for (const x of list) { const m = result[i].get(x.t); if (m) m.push(x.p); }
  });
  return result;
}

/**
 * The space round a job's opening in which a skin can matter to it (cutOne): its outline with the frame's width to spare, and as far up and down as it
 * looks for the skin. `corners`: the corners of a box ([x, y, z]); true when the box reaches into that space.
 */
export function reaches({ where: w, frame }, corners) {
  const spare = 2.5 * clamp(frame, 0, 0.5) + 0.05, tall = 0.4 * w.along + SEARCH + 0.7 * w.radius + 0.1, xs = w.line.map(p => p[0]), ys = w.line.map(p => p[1]);
  const q = corners.map(c => { const d = sub(c, w.at); return [dot(d, w.right), dot(d, w.up), dot(d, w.out)]; });
  return [[0, Math.min(...xs) - spare, Math.max(...xs) + spare], [1, Math.min(...ys) - spare, Math.max(...ys) + spare], [2, -tall, tall]].every(([k, lo, hi]) => q.some(p => p[k] >= lo) && q.some(p => p[k] <= hi));
}

/** How high a flat triangle is over a place (right, up), or null beside it. */
function heightOn(t, a, b) {
  const d = (t[1][1] - t[2][1]) * (t[0][0] - t[2][0]) + (t[2][0] - t[1][0]) * (t[0][1] - t[2][1]);
  if (Math.abs(d) < 1e-14) return null;
  const u = ((t[1][1] - t[2][1]) * (a - t[2][0]) + (t[2][0] - t[1][0]) * (b - t[2][1])) / d, v = ((t[2][1] - t[0][1]) * (a - t[2][0]) + (t[0][0] - t[2][0]) * (b - t[2][1])) / d;
  return u < -1e-6 || v < -1e-6 || u + v > 1 + 1e-6 ? null : u * t[0][2] + v * t[1][2] + (1 - u - v) * t[2][2];
}

function cutOne(skins, live, whole, result, job, low) {
  const w = job.where, line = w.line, reach = w.radius + 0.3;
  Object.assign(job, { done: false, area: 0, host: null, pane: [], walls: [], ring: [], leaves: [] });
  const local = p => { const q = sub(p, w.at); return [dot(q, w.right), dot(q, w.up), dot(q, w.out)]; };
  const by = x => len(sub(x.mid, w.at)) <= x.far + w.radius + 0.8 + Math.abs(low);      // (whether it can matter here at all)
  const skin = whole.filter(x => dot(x.out, w.out) >= FACING && by(x)).map(x => x.p.map(local))
    .filter(p => Math.min(p[0][0], p[1][0], p[2][0]) < reach && Math.max(p[0][0], p[1][0], p[2][0]) > -reach && Math.min(p[0][1], p[1][1], p[2][1]) < reach && Math.max(p[0][1], p[1][1], p[2][1]) > -reach);
  /** How high the skin is there, the nearest to a height when there is more than one. */
  const height = (a, b, nearTo, within) => {
    let best = null;
    for (const t of skin) {
      const z = heightOn(t, a, b);
      if (z !== null && Math.abs(z - nearTo) <= within && (best === null || Math.abs(z - nearTo) < Math.abs(best - nearTo))) best = z;
    }
    return best;
  };
  const mid = height(0, 0, low, SEARCH);
  if (mid === null) return low;
  const deep = 0.7 * w.radius + 0.04, at = p => height(p[0], p[1], mid, deep) ?? mid;
  // The box round the outline (so the corners' cuts stay small), its sides, then how near the skin has to be: value = direction · p - where it is 0.
  const xs = line.map(p => p[0]), ys = line.map(p => p[1]);
  const box = [[w.right, -1, Math.max(...xs)], [w.up, -1, Math.max(...ys)], [w.right, 1, Math.min(...xs)], [w.up, 1, Math.min(...ys)]].map(([v, s, at0]) => [mul(v, s), s * (dot(v, w.at) + at0)]);
  const sides = [...box, ...line.map((a, e) => {
    const c = line[(e + 1) % line.length], ex = c[0] - a[0], ey = c[1] - a[1], l = Math.hypot(ex, ey);
    const n = sub(mul(w.up, ex / l), mul(w.right, ey / l));
    return [n, dot(n, w.at) + (ex * a[1] - ey * a[0]) / l];
  })];
  sides.push([w.out, dot(w.out, w.at) + mid - deep], [mul(w.out, -1), -(dot(w.out, w.at) + mid + deep)]);
  let most = 0;
  const pieces = [];
  skins.forEach((s, i) => {
    let area = 0, first = null;
    const left = [];
    for (const x of live[i]) {
      if (dot(x.out, w.out) < FACING || !by(x) || sides.some(([n, d]) => x.p.every(p => dot(n, p) <= d))) { left.push(x); continue; }
      let poly = x.p;
      const outside = [];
      for (const [n, d] of sides) {
        const [inn, ou] = split(poly, p => dot(n, p) - d);
        if (ou.length >= 3) outside.push(ou);
        poly = inn;
        if (poly.length < 3) break;
      }
      const size = poly.length < 3 ? 0 : areaOf(poly);
      if (size < 1e-9) { left.push(x); continue; }
      if (!result[i].has(x.t)) result[i].set(x.t, []);
      for (const ou of outside) if (areaOf(ou) > 1e-10) left.push({ ...x, p: ou });
      if (job.doors) pieces.push([i, x.t, poly, !!s.layer]);
      if (s.layer) continue;
      area += size;
      first ??= x.t;
      job.pane.push([i, x.t, poly]);
    }
    live[i] = left;
    if (s.layer) return;
    job.area += area;
    if (area > most) { most = area; job.host = [i, first]; }
  });
  if (!job.host) return mid;
  job.done = true;
  if (job.doors) job.leaves = doorsOf(job, job.host[0], mid, deep, skin, heightOn, pieces, split, areaOf);
  // The edge, with more points where the skin bends away between two corners.
  const edge = [], corners = line.map(p => [p[0], p[1], at(p)]);
  const between = (a, b, more) => {
    const m = [(a[0] + b[0]) / 2, (a[1] + b[1]) / 2]; m.push(at(m));
    if (!more || Math.hypot(a[0] - b[0], a[1] - b[1]) < 0.03 || Math.abs(m[2] - (a[2] + b[2]) / 2) < 0.001) return;
    between(a, m, more - 1); edge.push(m); between(m, b, more - 1);
  };
  corners.forEach((c, i) => { edge.push(c); between(c, corners[(i + 1) % corners.length], 5); });
  const world = (p, z) => add(add(add(w.at, mul(w.right, p[0])), mul(w.up, p[1])), mul(w.out, z)), sideways = (a, b) => add(mul(w.right, a), mul(w.up, b));
  const face = (into, towards, ...p) => {
    let o = cross(sub(p[1], p[0]), sub(p[2], p[0]));
    if (p.length > 3 && len(o) < 1e-12) o = cross(sub(p[2], p[0]), sub(p[3], p[0]));
    into.push(dot(o, towards) < 0 ? p.reverse() : p);
  };
  if (job.kind === 'hole' || (job.kind === 'glass' && job.depth > 0)) {
    // (From the middle of the opening: a tall one on a round body would come out at the belly otherwise.)
    const floor = Math.min(mid - clamp(job.depth, 0.01, 10), Math.min(...edge.map(p => p[2])) - 0.02);
    edge.forEach((a, i) => { const b = edge[(i + 1) % edge.length]; face(job.walls, sideways(a[1] - b[1], b[0] - a[0]), world(a, a[2]), world(b, b[2]), world(b, floor), world(a, floor)); });
    face(job.walls, w.out, ...line.map(p => world(p, floor)));
    if (job.ribs && job.kind === 'hole') for (const [a0, a1, b0, b1, up] of ribsOf(line, Math.min(...edge.map(p => p[2])) - floor)) {
      const f = floor, t = floor + up;
      face(job.walls, w.out, world([a0, b0], t), world([a1, b0], t), world([a1, b1], t), world([a0, b1], t));
      for (const [b, to] of [[b0, -1], [b1, 1]]) face(job.walls, sideways(0, to), world([a0, b], f), world([a1, b], f), world([a1, b], t), world([a0, b], t));
      for (const [a, to] of [[a0, -1], [a1, 1]]) face(job.walls, sideways(to, 0), world([a, b0], f), world([a, b1], f), world([a, b1], t), world([a, b0], t));
    }
  }
  if (job.frame > 0.001) {
    const wide = clamp(job.frame, 0.002, 0.5), high = clamp(wide * 0.3, 0.003, 0.03);
    const side = (a, b) => { const l = Math.max(1e-9, Math.hypot(b[1] - a[1], a[0] - b[0])); return [(b[1] - a[1]) / l, (a[0] - b[0]) / l]; };
    const outer = edge.map((here, i) => {
      const n1 = side(edge[(i + edge.length - 1) % edge.length], here), n2 = side(here, edge[(i + 1) % edge.length]), k = wide / Math.max(0.5, 1 + n1[0] * n2[0] + n1[1] * n2[1]);
      const p = [here[0] + (n1[0] + n2[0]) * k, here[1] + (n1[1] + n2[1]) * k];
      return [...p, height(p[0], p[1], here[2], deep) ?? here[2]];
    });
    edge.forEach((a, i) => {
      const j = (i + 1) % edge.length, b = edge[j], c = outer[i], d = outer[j], away = sideways(b[1] - a[1], a[0] - b[0]);
      face(job.ring, w.out, world(a, a[2] + high), world(b, b[2] + high), world(d, d[2] + high * 0.6), world(c, c[2] + high * 0.6));
      face(job.ring, mul(away, -1), world(a, a[2] + high), world(b, b[2] + high), world(b, b[2] - 0.006), world(a, a[2] - 0.006));
      face(job.ring, away, world(c, c[2] + high * 0.6), world(d, d[2] + high * 0.6), world(d, d[2] - 0.006), world(c, c[2] - 0.006));
    });
  }
  return mid;
}

/** The ribs of a hole `deep` m deep, bars across its floor and posts up its walls: [a0, a1, b0, b1, how high] (SkinOpenings.Ribs). */
export function ribsOf(line, deep) {
  const bs = line.map(p => p[1]), low = Math.min(...bs), high = Math.max(...bs), out = [], n = Math.min(12, Math.round((high - low) / 0.27) - 1);
  for (let k = 1; k <= n && deep > 0.05; k++) {
    const b = low + (high - low) * k / (n + 1), on = [];
    line.forEach((p, i) => { const q = line[(i + 1) % line.length]; if ((p[1] > b) !== (q[1] > b)) on.push(p[0] + (q[0] - p[0]) * (b - p[1]) / (q[1] - p[1])); });
    const from = Math.min(...on), to = Math.max(...on);
    if (!(to - from > 0.1)) continue;
    out.push([from, to, b - 0.012, b + 0.012, deep * 0.3], [from, from + 0.035, b - 0.012, b + 0.012, deep * 0.85], [to - 0.035, to, b - 0.012, b + 0.012, deep * 0.85]);
  }
  return out;
}

/** The jobs an opening gives (DesignGenerator.CutOpenings). */
export function jobsOf(o) {
  const kind = KINDS.some(k => k[0] === o.kind) ? o.kind : 'window';
  return placesOf(o).map(where => ({ id: o.id, kind, where, depth: kind === 'hole' && !(+o.depth_m > 0) ? 0.1 : +o.depth_m || 0, frame: o.frame_m === undefined ? 0.025 : +o.frame_m || 0, ribs: !!o.ribs,
    doors: kind === 'hole' ? Math.max(0, Math.min(2, Math.round(+o.doors || 0))) : 0 }));
}

/** No more doors in all than the game's file takes (in the openings' order). */
export function fewDoors(jobs) { let n = 0; for (const j of jobs) if ((n += j.doors) > MAX_DOORS) j.doors = 0; return jobs; }

/** Corners of polygons as triangles, one after another: numbers for a position attribute. */
export function fans(polys) {
  const out = [];
  for (const p of polys) for (let k = 1; k + 1 < p.length; k++) for (const q of [p[0], p[k], p[k + 1]]) out.push(q[0], q[1], q[2]);
  return out;
}

/**
 * A drawn skin with its cut triangles replaced: `attrs` [{ array, size }] of corners (three to a triangle), `groups` its material
 * groups, `touched` as cutOpenings gives it. Returns { attrs, groups }.
 */
export function cutCorners(attrs, groups, touched) {
  const count = attrs[0].array.length / attrs[0].size / 3, parts = groups?.length ? groups : [{ start: 0, count: count * 3, materialIndex: 0 }];
  let n = count - touched.size;
  for (const polys of touched.values()) for (const p of polys) n += p.length - 2;
  const out = attrs.map(a => new Float32Array(n * 3 * a.size)), made = [], hit = [...touched.keys()].sort((a, b) => a - b);
  let at = 0;
  const copy = (from, to) => { attrs.forEach((a, i) => out[i].set(a.array.subarray(from * 3 * a.size, to * 3 * a.size), at * 3 * a.size)); at += to - from; };
  for (const g of parts) {
    const start = at, end = Math.min(count, (g.start + g.count) / 3);
    let t = g.start / 3;
    for (const h of hit) {
      if (h < t || h >= end) continue;
      copy(t, h); t = h + 1;
      for (const p of touched.get(h)) for (let k = 1; k + 1 < p.length; k++, at++) [p[0], p[k], p[k + 1]].forEach((q, c) => attrs.forEach((a, i) => {
        for (let d = 0; d < a.size; d++) { const f = h * 3 * a.size + d; out[i][(at * 3 + c) * a.size + d] = q[3] * a.array[f] + q[4] * a.array[f + a.size] + q[5] * a.array[f + 2 * a.size]; }
      }));
    }
    copy(t, end);
    made.push({ start: start * 3, count: (at - start) * 3, materialIndex: g.materialIndex });
  }
  return { attrs: out.map((array, i) => ({ array: array.length === at * 3 * attrs[i].size ? array : array.slice(0, at * 3 * attrs[i].size), size: attrs[i].size })), groups: groups?.length ? made : [] };
}
