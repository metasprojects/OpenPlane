// What a move snaps to: the skin of another part (the moved part stands on it and turns to match), its edges, or its points.
import { vec, quatRotate, eulerToQuat, angleAxis, orderedRings } from './geometry.js';
import { getItem, parseKey, originOf } from './parts.js';
import { buildElements } from './editmode.js';
import { pieceOf } from './recipes.js';
import { isDetail } from './details.js';

export const SNAP_TO = [
  { id: 'grid', label: 'Grid (10 cm)' },
  { id: 'skin', label: 'Skin of the plane' },
  { id: 'edge', label: 'Edges' },
  { id: 'point', label: 'Points' },
];

const NEAR = 18, CENTRE = 0.03;            // pixels to a point or an edge; metres from the centre line that count as on it
const NEVER = k => k.startsWith('decal:') || k.startsWith('opening:') || k.startsWith('light:') || k.startsWith('tank:') || k.startsWith('reference:') || k === 'cockpit:cockpit';

/** The shortest turn from the way `a` points to the way `b` points; when they are opposite, about the plane's nose-to-tail line. */
export function turnBetween(a, b) {
  const u = vec.norm(a), v = vec.norm(b), c = vec.dot(u, v);
  if (c > 0.999999) return [0, 0, 0, 1];
  if (c < -0.999999) return angleAxis(180, across(u));
  const q = [u[1] * v[2] - u[2] * v[1], u[2] * v[0] - u[0] * v[2], u[0] * v[1] - u[1] * v[0], 1 + c];
  const l = Math.hypot(...q);
  return q.map(x => x / l);
}

/**
 * How a part stands on a surface: `at` the point of it that touches (plane space), `up` the way that points away from the surface
 * (null when the part keeps its own direction), `gap(normal)` how far `at` stays off it.
 */
export function footOf(spec, key, sourceMeshes) {
  const it = getItem(spec, key);
  if (!it) return null;
  const { kind } = parseKey(key), at = originOf(spec, key, sourceMeshes), none = () => 0;
  if (kind === 'shape') {
    const q = eulerToQuat(it.rotation_deg || [0, 0, 0]), s = (it.scale || [1, 1, 1]).map(Number);
    const v = ((it.recipe?.copies ? pieceOf(it).vertices : it.vertices) || []).map(p => [p[0] * s[0], p[1] * s[1], p[2] * s[2]]);
    if (!v.length) return { at, up: null, gap: none };
    const lo = i => v.reduce((m, p) => Math.min(m, p[i]), Infinity), hi = i => v.reduce((m, p) => Math.max(m, p[i]), -Infinity);
    // Under its own origin when that is inside it (a pitot tube stands on its foot, not on its middle), and up to 1 cm in, so no gap shows on a curved skin.
    // A ready-made detail knows how deep it goes: a gear door lies flush, its thickness inside.
    const mid = i => (lo(i) <= 0 && hi(i) >= 0 ? 0 : (lo(i) + hi(i)) / 2), foot = isDetail(it) ? 0 : lo(1) + Math.min(0.01, (hi(1) - lo(1)) * 0.1);
    return { at: vec.add(it.position || [0, 0, 0], quatRotate(q, [mid(0), foot, mid(2)])), up: quatRotate(q, [0, 1, 0]), gap: none };
  }
  if (kind === 'light') return { at, up: it.kind === 'strip' ? quatRotate(it.rotation || [0, 0, 0, 1], [0, 1, 0]) : null, gap: none };
  if (kind === 'opening') return { at, up: vec.norm(it.normal || [1, 0, 0]), gap: none };
  // An instrument's face looks along its own +Y; a lever only stands there.
  if (kind === 'instrument') return { at, up: it.kind === 'lever' ? null : quatRotate(it.rotation || [0, 0, 0, 1], [0, 1, 0]), gap: () => 0.004 };
  // A wing's root goes a little into the skin, so no slit shows along it.
  if (kind === 'wing') return { at, up: null, gap: () => -0.04 };
  if (kind === 'engine') return { at, up: null, gap: () => Math.max(0, +it.diameter_m || 0) / 2 };
  if (kind === 'fuselage' && it.kind !== 'mesh') {
    const r = orderedRings(it), w = Math.max(0, ...r.map(x => +x.width || 0)) / 2, h = Math.max(0, ...r.map(x => +x.height || 0)) / 2;
    return { at, up: null, gap: n => Math.hypot(n[0] * w, n[1] * h) };
  }
  return { at, up: null, gap: none };
}

/** The closest point of the segment a-b to the ray from o along d (unit). */
function onSegment(a, b, o, d) {
  const e = vec.sub(b, a), w = vec.sub(a, o), ee = vec.dot(e, e), ed = vec.dot(e, d), den = ee - ed * ed;
  if (ee < 1e-12) return a;
  const t = den < 1e-9 ? 0 : (vec.dot(w, d) * ed - vec.dot(w, e)) / den;
  return vec.add(a, vec.mul(e, Math.max(0, Math.min(1, t))));
}

/** One move's snapping. `moving`: the keys that move; `foot`: footOf the leading part, or { at } for picked points. */
export class Snapper {
  constructor(vp, spec, moving, foot, { sourceMeshes, seeThrough } = {}) {
    this.vp = vp; this.moving = new Set(moving); this.foot = foot; this.seeThrough = !!seeThrough;
    this.skip = k => this.moving.has(k) || NEVER(k);
    this.spec = JSON.parse(JSON.stringify(spec));      // where everything stood when the move began
    this.sourceMeshes = sourceMeshes;
    this.turn = true;
  }

  /** The points and edges of the other parts (both sides of a mirrored one). */
  targets() {
    if (this.list) return this.list;
    const points = [], edges = [];
    for (const [key] of this.vp.items) {
      const { kind } = parseKey(key);
      if (this.skip(key) || this.vp.hidden.has(key) || !['fuselage', 'shape', 'wing'].includes(kind)) continue;
      const it = getItem(this.spec, key);
      if (!it || (kind === 'fuselage' && it.kind === 'mesh')) continue;
      const el = buildElements(this.spec, key);
      for (const side of kind === 'wing' || it.mirror ? [1, -1] : [1]) {
        const p = id => { const v = el.verts.get(id).p; return [v[0] * side, v[1], v[2]]; };
        for (const [id, v] of el.verts) if (!v.hide) points.push({ p: p(id), key });
        for (const e of el.edges) if (e.strip == null) edges.push({ a: p(e.a), b: p(e.b), key });
      }
    }
    return this.list = { points, edges };
  }

  /** True when another part stands between the camera and p. */
  covered(p, x, y) {
    if (this.seeThrough) return false;
    const cam = this.vp.cameraPlanePos(x, y), hit = this.vp.pickSurface(x, y, this.skip), d = vec.len(vec.sub(p, cam));
    return !!hit && vec.len(vec.sub(hit.point, cam)) < d - Math.max(0.03, d * 0.004);
  }

  nearest(list, x, y, vpr) {
    const near = [], cam = this.vp.cameraPlanePos(x, y), hit = this.seeThrough ? null : this.vp.pickSurface(x, y, this.skip);
    // What lies well behind the skin under the cursor (the inside of the cockpit, the far side) doesn't come into it.
    const far = hit ? vec.len(vec.sub(hit.point, cam)) * 1.01 + 0.3 : Infinity;
    for (const t of list) {
      const s = this.vp.projectIn(t.p, vpr);
      if (!s.visible) continue;
      const px = Math.hypot(s.cx - x, s.cy - y);
      if (px <= NEAR && vec.len(vec.sub(t.p, cam)) <= far) near.push({ ...t, px, s });
    }
    near.sort((a, b) => a.px - b.px);
    return near.slice(0, 8).find(t => !this.covered(t.p, t.s.cx, t.s.cy)) || null;
  }

  /** What is under the cursor: { point, normal?, key } or null. */
  find(to, x, y) {
    const vpr = this.vp.viewportAt(x, y);
    if (to === 'skin') {
      const h = this.vp.pickSurface(x, y, this.skip);
      if (!h) return null;
      let { point, normal } = h;
      // On the centre line: exactly on it, and upright.
      if (Math.abs(point[0]) < CENTRE && Math.abs(normal[0]) < 0.25) { point = [0, point[1], point[2]]; normal = vec.norm([0, normal[1], normal[2]]); }
      return { point, normal, key: h.key };
    }
    const T = this.targets();
    if (to === 'point') { const t = this.nearest(T.points, x, y, vpr); return t && { point: t.p, key: t.key }; }
    const ray = this.vp.rayAt(x, y, vpr);
    const t = this.nearest(T.edges.map(e => ({ key: e.key, p: onSegment(e.a, e.b, ray.o, ray.d) })), x, y, vpr);
    return t && { point: t.p, key: t.key };
  }

  /** The move that puts the part there: { d, q, pivot, key, point, normal } (q null when it doesn't turn), or null over empty space. */
  move(to, x, y) {
    const hit = this.find(to, x, y);
    if (!hit) return null;
    const f = this.foot, n = hit.normal, q = n && this.turn && f.up ? turnBetween(f.up, n) : null;
    const goal = n && f.gap ? vec.add(hit.point, vec.mul(n, f.gap(n))) : hit.point;
    return { d: vec.sub(goal, f.at), q: q && Math.abs(q[3]) < 0.9999999 ? q : null, pivot: f.at, ...hit };
  }
}

/** A direction across `u` (unit), as near to the plane's nose as it goes: what a part turns about when it has to stand on its head. */
function across(u) {
  const z = Math.abs(u[2]) > 0.9 ? [0, 1, 0] : [0, 0, 1];
  return vec.norm(vec.sub(z, vec.mul(u, vec.dot(u, z))));
}
