// Parts that stand on the skin (vents, aerials, sensors, gear doors, light strips): how the skin runs under them, and how to lay them on it again
// after the body changed shape. And what belongs to an engine, so it can move along with it.
import { vec, quatRotate, eulerToQuat, hasTwin } from './geometry.js';
import { getItem, parseKey, LISTS, applyToPart, itemName } from './parts.js';
import { buildElements } from './editmode.js';
import { footOf, turnBetween } from './snap.js';

const REACH = 0.6, STANDS = 0.06;         // metres: how far the skin is looked for; how near it is to count as "standing on it"
const NOTICED = { m: 0.004, deg: 1.5 };   // less than this is not worth moving a part for

/** The half sizes of a part's foot and the way it stands: { right, ahead, hx, hz }; null for parts that don't lie on a skin. */
function footprint(spec, key) {
  const it = getItem(spec, key), { kind } = parseKey(key);
  if (kind !== 'shape' || !it?.vertices?.length || it.recipe?.pipe || it.recipe?.copies) return null;
  const q = eulerToQuat(it.rotation_deg || [0, 0, 0]), s = (it.scale || [1, 1, 1]).map(Number), half = i => { let lo = Infinity, hi = -Infinity; for (const v of it.vertices) { lo = Math.min(lo, v[i] * s[i]); hi = Math.max(hi, v[i] * s[i]); } return (hi - lo) / 2; };
  return { right: quatRotate(q, [1, 0, 0]), ahead: quatRotate(q, [0, 0, 1]), hx: half(0), hz: half(2), tall: half(1) };
}

/**
 * The skin under a part, felt at nine places of its foot: { at, up, h, normal, bend }, or null when there is none within reach.
 * `h`: how far the skin lies above the part's foot (negative: the part floats). `normal`: the way the skin faces there. `bend`: how far it rises above a
 * flat plate laid on it. `skins`: the parts that count as skin.
 */
export function feel(vp, spec, key, skins, sourceMeshes) {
  const p = footprint(spec, key), f = p && footOf(spec, key, sourceMeshes);
  if (!f?.up) return null;
  const near = (x, z) => {
    const from = vec.add(f.at, vec.add(vec.mul(p.right, x), vec.mul(p.ahead, z))), hit = vp.skinNear(from, f.up, skins, REACH);
    return hit && vec.dot(hit.normal, f.up) > 0.25 ? { h: vec.dot(vec.sub(hit.point, from), f.up), normal: hit.normal } : null;
  };
  const mid = near(0, 0);
  if (!mid) return null;
  const hx = Math.max(0.01, p.hx * 0.7), hz = Math.max(0.01, p.hz * 0.7), all = [-1, 0, 1].flatMap(i => [-1, 0, 1].map(k => ({ i, k, on: i || k ? near(i * hx, k * hz) : mid })));
  const get = (i, k) => all.find(a => a.i === i && a.k === k).on, slope = (a, b, half) => (a && b && Math.abs(a.h - b.h) < 3 * half ? (b.h - a.h) / (2 * half) : null);
  const sx = slope(get(-1, 0), get(1, 0), hx), sz = slope(get(0, -1), get(0, 1), hz);
  if (sx == null || sz == null) return { at: f.at, up: f.up, h: mid.h, normal: mid.normal, bend: 0 };       // at an edge of the skin: only the middle counts
  const normal = vec.norm(vec.sub(f.up, vec.add(vec.mul(p.right, sx), vec.mul(p.ahead, sz))));
  return { at: f.at, up: f.up, h: mid.h, normal, bend: Math.max(0, ...all.filter(a => a.on).map(a => a.on.h - (mid.h + sx * a.i * hx + sz * a.k * hz))) };
}

const degrees = (a, b) => Math.acos(Math.max(-1, Math.min(1, vec.dot(vec.norm(a), vec.norm(b))))) * 180 / Math.PI;

/** Turns a part about its foot and moves it; false when that would be too little to see. */
function move(spec, key, at, q, d, sourceMeshes) {
  if (vec.len(d) < NOTICED.m / 2 && Math.abs(q[3]) > Math.cos(NOTICED.deg / 2 * Math.PI / 180)) return false;
  const ctx = { sourceMeshes, multi: true }, copy = () => JSON.parse(JSON.stringify(getItem(spec, key)));
  if (Math.abs(q[3]) < 0.9999999) applyToPart(spec, key, copy(), { type: 'rotate', q, pivot: at }, ctx);
  applyToPart(spec, key, copy(), { type: 'translate', d, pivot: at }, ctx);
  return true;
}

/** Bodies, wings and the shapes that are big enough to carry this part: what it can lie on. */
export function skinsFor(spec, keys) {
  const size = k => { const p = footprint(spec, k); return p ? Math.hypot(p.hx, p.hz, p.tall) : 0; }, most = Math.max(0, ...keys.map(size));
  return [...(spec.fuselages || []).map(f => `fuselage:${f.id}`), ...(spec.wings || []).map(w => `wing:${w.id}`), ...(spec.shapes || []).map(s => `shape:${s.id}`).filter(k => size(k) > 2 * most)].filter(k => !keys.includes(k));
}

/** Lays parts flat on the skin where they are. Returns { moved, still, lost }: how many went, lay right already, and have no skin near them. */
export function layOn(vp, spec, keys, sourceMeshes) {
  const out = { moved: 0, still: 0, lost: 0 };
  for (const key of keys) {
    const s = feel(vp, spec, key, skinsFor(spec, [key]), sourceMeshes);
    if (!s) { out.lost++; continue; }
    // A little higher where the skin bulges under it, so nothing of it drowns.
    const d = vec.add(vec.mul(s.up, s.h), vec.mul(s.normal, Math.min(0.03, Math.max(0, s.bend - 0.006))));
    out[move(spec, key, s.at, turnBetween(s.up, s.normal), d, sourceMeshes) ? 'moved' : 'still']++;
  }
  return out;
}

export const canLie = (spec, key) => !!footprint(spec, key);

/** How every part that stands on a skin stands on it now: Map key -> { h, normal, of }. `of`: the part itself, to tell when the player moved it. */
export function standing(vp, spec, sourceMeshes) {
  const out = new Map();
  for (const s of spec.shapes || []) {
    const key = `shape:${s.id}`;
    const p = !s.interior && footprint(spec, key);
    if (!p) continue;
    // A small part may be let into the skin deeper than that (a sensor ball, half of it inside), as long as it still shows.
    const f = feel(vp, spec, key, skinsFor(spec, [key]), sourceMeshes), deep = Math.max(p.hx, p.hz, p.tall) < 0.4 ? Math.max(STANDS, 1.6 * p.tall) : STANDS;
    if (f && f.h >= -STANDS && f.h <= deep) out.set(key, { h: f.h, normal: f.normal, of: placeOf(s) });
  }
  return out;
}

const placeOf = s => JSON.stringify([s.position, s.rotation_deg, s.scale, s.mirror, s.vertices?.length]);

/** The parts whose skin has moved away since `was` (from standing): [{ key, h, normal, now }]. Parts the player has moved since are left out. */
export function adrift(vp, spec, was, sourceMeshes) {
  const out = [];
  for (const [key, w] of was) {
    const it = getItem(spec, key);
    if (!it || placeOf(it) !== w.of) continue;
    const now = feel(vp, spec, key, skinsFor(spec, [key]), sourceMeshes);
    if (now && (Math.abs(now.h - w.h) > NOTICED.m || degrees(now.normal, w.normal) > NOTICED.deg)) out.push({ key, h: w.h, normal: w.normal, now });
  }
  return out;
}

/** Puts drifted parts back as they stood: as deep or as high, and at the same angle to the skin. */
export function follow(spec, list, sourceMeshes) {
  let n = 0;
  for (const { key, h, normal, now } of list) if (getItem(spec, key) && move(spec, key, now.at, turnBetween(normal, now.normal), vec.mul(now.up, now.h - h), sourceMeshes)) n++;
  return n;
}

/** What sits on an engine's line and is about as wide as it (nozzle, petals, nacelle): the keys. The plane's own body, though the engine is inside it, doesn't. */
export function partsOfEngine(spec, key) {
  const e = getItem(spec, key), D = Math.max(0.2, +e?.diameter_m || +e?.prop_diameter_m || 0.8), at = (e?.position || [0, 0, 0]).map(Number), out = [];
  if (!e) return out;
  const boxes = [];
  for (const kind of ['fuselage', 'shape']) {
    for (const it of spec[LISTS[kind]] || []) {
      const k = `${kind}:${it.id}`;
      if (it.kind === 'mesh') continue;
      const lo = [Infinity, Infinity, Infinity], hi = [-Infinity, -Infinity, -Infinity];
      for (const v of buildElements(spec, k)?.verts.values() || []) for (let i = 0; i < 3; i++) { lo[i] = Math.min(lo[i], v.p[i]); hi[i] = Math.max(hi[i], v.p[i]); }
      if (hi[0] >= lo[0]) boxes.push({ k, it, lo, hi, long: hi[2] - lo[2] });
    }
  }
  const longest = Math.max(0, ...boxes.map(b => b.long));
  for (const { k, it, lo, hi, long } of boxes) {
    if (hasTwin(at, e.mirror) !== hasTwin([(lo[0] + hi[0]) / 2, 0, 0], it.mirror)) continue;
    const off = Math.hypot((lo[0] + hi[0]) / 2 - at[0], (lo[1] + hi[1]) / 2 - at[1]), wide = Math.max(hi[0] - lo[0], hi[1] - lo[1]);
    const ringed = it.recipe?.copies?.around === key;
    if (ringed || (off < 0.3 * D && wide < 2 * D && wide > 0.4 * D && long < 6 * D && (long < longest * 0.7) && lo[2] < at[2] + 3 * D && hi[2] > at[2] - 4 * D)) out.push(k);
  }
  return out;
}

/** "Nozzle, Petals and 2 more", for a message. */
export const namesOf = (spec, keys) => { const n = keys.map(k => itemName(spec, k)); return n.length > 3 ? `${n.slice(0, 2).join(', ')} and ${n.length - 2} more` : n.length > 1 ? `${n.slice(0, -1).join(', ')} and ${n[n.length - 1]}` : n[0] || ''; };
