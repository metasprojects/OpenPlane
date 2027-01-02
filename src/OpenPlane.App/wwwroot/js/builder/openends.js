// A body's open ends. The edge of its tail end: cut straight, run out to a point, or saw-toothed, as on a flat nozzle. Only the last ring's points move
// along the plane, so the game draws it without knowing about it; the ring remembers the choice (`edge`) so that it can be changed again.
import { ringOffsets, clampSides, orderedRings, isPointRing } from './geometry.js';
import { svg, line, poseOf, withPose } from './sections.js';

const R5 = v => Math.round(v * 1e5) / 1e5, clamp = (v, a, b) => Math.min(b, Math.max(a, v));
export const EDGES = [{ id: 'straight', label: 'Straight end' }, { id: 'pointed', label: 'Pointed end' }, { id: 'saw', label: 'Sawtooth end' }];

/** The last ring that is a ring and not a tip, when the body ends there; null for a body that runs out into a tip. */
export function tailRing(f) { const r = orderedRings(f).at(-1); return r && !isPointRing(r) ? r : null; }
/** How many teeth a ring has points for: each tip and notch needs one of its own, above and below. */
export const mostTeeth = f => clamp(Math.floor(clampSides(f.sides) / 16), 2, 4);
const widthOf = off => { const xs = off.map(p => p[0]); return [(Math.max(...xs) + Math.min(...xs)) / 2, Math.max(.005, (Math.max(...xs) - Math.min(...xs)) / 2)]; };

/** How far the edge reaches back at u, from -1 (the left side) to 1 (the right): 0 at both sides, 1 at a tooth's tip. */
const reach = (kind, teeth, u) => { if (kind === 'straight') return 0; const t = (clamp(u, -1, 1) + 1) / 2 * (kind === 'saw' ? teeth : 1), d = t - Math.floor(t); return t >= (kind === 'saw' ? teeth : 1) ? 0 : 1 - Math.abs(2 * d - 1); };
/** The same for every point of a ring. The points nearest to a tip or a notch lie exactly on it, so the teeth come out alike. */
function reaches(off, { kind, teeth }) {
  const [cx, a] = widthOf(off), us = off.map(p => (p[0] - cx) / a), out = us.map(u => reach(kind, teeth, u));
  if (kind === 'straight') return out;
  const my = off.reduce((t, p) => t + p[1], 0) / off.length, n = 2 * (kind === 'saw' ? teeth : 1);
  for (let k = 1; k < n; k++) for (const top of [true, false]) { let best = -1; off.forEach((p, i) => { if (p[1] > my === top && (best < 0 || Math.abs(us[i] - (2 * k / n - 1)) < Math.abs(us[best] - (2 * k / n - 1)))) best = i; }); if (best >= 0) out[best] = k % 2; }
  return out;
}

/** The tail end's edge: which kind, how far its points reach back (m) and how many teeth. */
export function edgeOf(f) { const e = tailRing(f)?.edge; return e && EDGES.some(k => k.id === e.kind) ? { kind: e.kind, deep: +e.deep || 0, teeth: +e.teeth || 3 } : { kind: 'straight', deep: 0, teeth: 3 }; }

/** The body with another edge at its tail. What isn't named stays; a new kind starts with a depth that suits the width. */
export function withEdge(f, want) {
  const ring = tailRing(f); if (!ring) return f;
  const sides = clampSides(f.sides), off = ringOffsets(ring, sides), [, a] = widthOf(off), now = edgeOf(f), to = { ...now, ...want };
  to.teeth = clamp(Math.round(to.teeth) || 3, 2, mostTeeth(f));
  if (to.kind === 'straight') to.deep = 0;
  else if (!(to.deep > 0) || (want.kind && want.kind !== now.kind && want.deep === undefined)) to.deep = to.kind === 'pointed' ? .7 * a : 1.2 * a / to.teeth;
  to.deep = R5(clamp(to.deep, 0, 4 * a));
  const was = reaches(off, now), is = reaches(off, to), next = { ...ring, points: off.map(([x, y, z = 0], i) => [R5(x), R5(y), R5(z + now.deep * was[i] - to.deep * is[i])]) };
  if (to.kind === 'straight') { delete next.edge; if (next.points.every(p => !p[2]) && !Array.isArray(ring.points)) next.points = ring.points; } else next.edge = { kind: to.kind, deep: to.deep, teeth: to.teeth };
  return { ...f, rings: f.rings.map(r => (r === ring ? next : r)) };
}

/** A small picture of an edge, seen from above with the tail at the bottom. */
export function edgePicture(id) { const n = 24, low = Array.from({ length: n + 1 }, (_, i) => { const u = 1 - 2 * i / n; return [.72 * u, -.15 - .55 * reach(id, 3, u)]; }); return svg(line([[-.72, .8], [.72, .8], ...low])); }

// ---- a raked intake: one slant for the whole mouth
const RAD = Math.PI / 180;
/** How far the mouth's lower and outer lips stand back, in degrees; null for a body whose nose is a tip. */
export function slantOf(f) { const r = orderedRings(f)[0]; if (!r || isPointRing(r)) return null; const p = poseOf(r, clampSides(f.sides)); return { lower: p.top, outer: -p.side }; }

/**
 * The body with its mouth slanted. The rings behind it lean less and less, so that they keep their order and the far end stays as it is;
 * a body too short for the slant gets as much as fits.
 */
export function withSlant(f, want) {
  const was = slantOf(f); if (!was) return f;
  const sides = clampSides(f.sides), rings = orderedRings(f), off = ringOffsets(rings[0], sides), [, a] = widthOf(off), ys = off.map(p => p[1]), b = Math.max(.005, (Math.max(...ys) - Math.min(...ys)) / 2), long = rings[0].z - rings.at(-1).z;
  const tan = s => [Math.tan(clamp(s.lower, -65, 65) * RAD), Math.tan(clamp(s.outer, -65, 65) * RAD)], need = ([t, s]) => (Math.abs(t) * b + Math.abs(s) * a) / .7, to = tan({ ...was, ...want }), fits = Math.min(1, long / Math.max(1e-6, need(to)));
  const now = to.map(v => v * fits), run = Math.max(1e-6, need(now)), before = need(tan(was)), leaned = new Map();
  rings.forEach((r, i) => { const d = rings[0].z - r.z; if (isPointRing(r) || (i && d >= Math.max(run, before))) return; const k = Math.max(0, 1 - d / run); leaned.set(r, withPose(r, { top: Math.atan(now[0] * k) / RAD, side: -Math.atan(now[1] * k) / RAD }, sides)); });
  return { ...f, rings: f.rings.map(r => leaned.get(r) || r) };
}
