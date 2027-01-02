// Doors over a hole, cut from the skin that lay there (Core's SkinDoors.cs does the same for the game): shut they are the body's own shape and paint,
// with the landing gear they swing out. They hinge at the hole's long sides (seen along the plane) and hang straight out of it when open.
import { vec } from './geometry.js';

export const MAX_DOORS = 32;
const GAP = 0.004, THICK = 0.022, HIGH = 0.014, WIDE = 0.022;
const dot = (a, b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2], cross = (a, b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];
const { add, sub, mul, norm } = vec;

/** Which of an outline's two ways (0 right, 1 up) runs across the plane's length: the hinges lie along the other. */
const acrossOf = w => (Math.abs(w.up[2]) >= Math.abs(w.right[2]) - 1e-6 ? 0 : 1);

/** A single door hinges on the side away from the plane's middle; in the plane's side, on the upper one. */
function hungOn(w, across) {
  if (Math.abs(w.out[1]) < 0.7) return across[1] >= 0 ? 1 : -1;
  return (w.at[0] >= -1e-6 ? 1 : -1) * (across[0] >= 0 ? 1 : -1);
}

/** The doors a hole gets: { side, line (seen from outside), sides (0 and up is inside), motion }. `top(a, b)`: how high the outermost skin is there. */
export function leavesOf(w, doors, top, split) {
  const line = w.line, c = acrossOf(w), l = 1 - c, of = k => line.map(p => p[k]), list = [];
  const c0 = Math.min(...of(c)), c1 = Math.max(...of(c)), l0 = Math.min(...of(l)), l1 = Math.max(...of(l)), half = (c0 + c1) / 2;
  const world = (across, along) => { const [a, b] = c === 0 ? [across, along] : [along, across]; return add(add(add(w.at, mul(w.right, a)), mul(w.up, b)), mul(w.out, top(a, b))); };
  for (const s of doors > 1 ? [-1, 1] : [hungOn(w, c === 0 ? w.right : w.up)]) {
    const hinge = s > 0 ? c1 : c0, free = doors > 1 ? half : s > 0 ? c0 : c1, tenth = (l1 - l0) * 0.1, inside = hinge - s * Math.min(0.01, (c1 - c0) / 10);
    const sides = line.map((a, e) => { const b = line[(e + 1) % line.length], ex = b[0] - a[0], ey = b[1] - a[1], n = Math.hypot(ex, ey); return p => (ex * (p[1] - a[1]) - ey * (p[0] - a[0])) / n - GAP; });
    if (doors > 1) sides.push(p => s * (p[c] - half) - GAP / 2);
    let poly = line.map(p => [p[0], p[1]]);
    for (const side of sides) { poly = split(poly, side)[0]; if (poly.length < 3) break; }
    if (poly.length < 3) continue;
    const from = world(inside, l0 + tenth), to = world(inside, l1 - tenth), axis = norm(sub(to, from)), flat = v => norm(sub(v, mul(axis, dot(v, axis))));
    const reach = flat(sub(world(free + s * 0.01, (l0 + l1) / 2), world(inside, (l0 + l1) / 2))), way = flat(w.out);
    const open = Math.max(60, Math.min(115, Math.acos(Math.max(-1, Math.min(1, dot(reach, way)))) * 180 / Math.PI));
    list.push({ side: s, line: poly, sides, motion: { driver: 'gear', pivot: mul(add(from, to), 0.5), axis, amount: Math.round((dot(cross(axis, reach), way) < 0 ? -open : open) * 10) / 10, seconds: 1.5 } });
  }
  return list;
}

/** The bars on a door's inner side: [from, to (across), where along it]. */
function barsOf(line, c) {
  const l = 1 - c, low = Math.min(...line.map(p => p[l])), high = Math.max(...line.map(p => p[l])), n = Math.min(8, Math.max(1, Math.floor((high - low) / 0.38 + 0.5))), out = [];
  for (let k = 0; k < n && high - low > 0.25; k++) {
    const b = low + (high - low) * (k + 0.5) / n, on = [];
    line.forEach((p, i) => { const q = line[(i + 1) % line.length]; if ((p[l] > b) !== (q[l] > b)) on.push(p[c] + (q[c] - p[c]) * (b - p[l]) / (q[l] - p[l])); });
    if (Math.max(...on) - Math.min(...on) > 0.12) out.push([Math.min(...on) + 0.02, Math.max(...on) - 0.02, b]);
  }
  return out;
}

/**
 * A hole's doors from the skin cut out of it. `pieces`: [skin, triangle, polygon (a corner: x, y, z, then its shares of the triangle's corners), layer],
 * `skin`: the skin's triangles as the hole sees them, `mid`, `deep`: how high it is there and how far up and down it counts. Each door:
 * { motion, outer: [skin, triangle, polygon], inner: polygons of its inside, by skin: [skin, polygon] }.
 */
export function doorsOf(job, host, mid, deep, skin, heightOn, pieces, split, areaOf) {
  const w = job.where, c = acrossOf(w), local = p => { const q = sub(p, w.at); return [dot(q, w.right), dot(q, w.up), dot(q, w.out)]; };
  const at = (a, b) => { let best = null; for (const t of skin) { const z = heightOn(t, a, b); if (z !== null && Math.abs(z - mid) <= deep && !(best !== null && z <= best)) best = z; } return best ?? mid; };
  const world = (a, b, z) => add(add(add(w.at, mul(w.right, a)), mul(w.up, b)), mul(w.out, z));
  const outer = pieces.filter(([, , poly]) => { const q = poly.map(local), m = k => q.reduce((s, p) => s + p[k], 0) / q.length; return m(2) >= at(m(0), m(1)) - 0.004; });
  return leavesOf(w, job.doors, at, split).map(leaf => {
    const door = { motion: leaf.motion, outer: [], inner: [] }, has = new Set();
    for (const [i, t, whole, layer] of outer) {
      let poly = whole;
      for (const cut of leaf.sides) { poly = split(poly, p => cut(local(p)))[0]; if (poly.length < 3) break; }
      if (poly.length < 3 || areaOf(poly) < 1e-8) continue;
      door.outer.push([i, t, poly]);
      if (layer) continue;
      has.add(i);
      door.inner.push([i, [...poly].reverse().map(p => sub(p, mul(w.out, THICK)))]);
    }
    if (!has.has(host)) return door;
    const quad = (towards, ...p) => { if (dot(cross(sub(p[1], p[0]), sub(p[2], p[0])), towards) < 0) p.reverse(); door.inner.push([host, p]); };
    const rim = [], corners = leaf.line.map(p => [p[0], p[1], at(p[0], p[1])]);
    const between = (a, b, more) => {
      const m = [(a[0] + b[0]) / 2, (a[1] + b[1]) / 2]; m.push(at(m[0], m[1]));
      if (!more || Math.hypot(a[0] - b[0], a[1] - b[1]) < 0.03 || Math.abs(m[2] - (a[2] + b[2]) / 2) < 0.002) return;
      between(a, m, more - 1); rim.push(m); between(m, b, more - 1);
    };
    corners.forEach((p, i) => { rim.push(p); between(p, corners[(i + 1) % corners.length], 4); });
    rim.forEach((a, i) => {
      const b = rim[(i + 1) % rim.length];
      quad(add(mul(w.right, b[1] - a[1]), mul(w.up, a[0] - b[0])), world(...a), world(...b), world(b[0], b[1], b[2] - THICK), world(a[0], a[1], a[2] - THICK));
    });
    for (const [a0, a1, b] of barsOf(leaf.line, c)) {
      const p = (a, along, lower) => { const [x, y] = c === 0 ? [a, along] : [along, a]; return world(x, y, at(x, y) - THICK - lower); }, half = (a0 + a1) / 2, along = c === 0 ? w.up : w.right;
      for (const [f, t] of [[a0, half], [half, a1]]) {
        quad(mul(w.out, -1), p(f, b - WIDE, HIGH), p(t, b - WIDE, HIGH), p(t, b + WIDE, HIGH), p(f, b + WIDE, HIGH));
        for (const s of [-1, 1]) quad(mul(along, s), p(f, b + s * WIDE, 0), p(t, b + s * WIDE, 0), p(t, b + s * WIDE, HIGH), p(f, b + s * WIDE, HIGH));
      }
    }
    return door;
  }).filter(door => door.outer.length);
}

/** A door's outside as a drawn skin of its own, from the corners of the skin it was cut from: `attrs` and `groups` as openings.js cutCorners. */
export function doorCorners(attrs, groups, pieces) {
  const of = t => groups?.find(g => t * 3 >= g.start && t * 3 < g.start + g.count)?.materialIndex ?? 0, sorted = pieces.map(([t, p]) => [of(t), t, p]).sort((a, b) => a[0] - b[0]);
  const n = sorted.reduce((s, [, , p]) => s + p.length - 2, 0), out = attrs.map(a => new Float32Array(n * 3 * a.size)), made = [];
  let at = 0;
  for (const [slot, t, p] of sorted) {
    const from = at;
    for (let k = 1; k + 1 < p.length; k++) for (const q of [p[0], p[k], p[k + 1]]) {
      attrs.forEach((a, i) => { for (let d = 0; d < a.size; d++) { const f = t * 3 * a.size + d; out[i][at * a.size + d] = q[3] * a.array[f] + q[4] * a.array[f + a.size] + q[5] * a.array[f + 2 * a.size]; } });
      at++;
    }
    const last = made.at(-1);
    if (last?.materialIndex === slot) last.count += at - from; else made.push({ start: from, count: at - from, materialIndex: slot });
  }
  return { attrs: out.map((array, i) => ({ array, size: attrs[i].size })), groups: groups?.length ? made : [] };
}
