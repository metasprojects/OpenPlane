// Where each part of a plane lies on its paint sheet, exactly as OpenPlane.Core's Builder/PaintUnwrap.cs lays it out for the
// game (the tests compare the two). A place is [left, bottom, right, top], 0 to 1 from the sheet's bottom left.

const sub = (a, b) => [a[0] - b[0], a[1] - b[1], a[2] - b[2]];
const len = a => Math.hypot(a[0], a[1], a[2]);
const clamp01 = v => (v < 0 ? 0 : v > 1 ? 1 : v);

export const isArea = r => Array.isArray(r) && r.length === 4 && r.every(x => Number.isFinite(x) && x >= 0 && x <= 1) && r[2] > r[0] && r[3] > r[1];
const put = (uv, i, a, u, v) => { uv[i * 2] = a[0] + (a[2] - a[0]) * clamp01(u); uv[i * 2 + 1] = a[1] + (a[3] - a[1]) * clamp01(v); };

/** How a lofted body's skin lies flat: { along, round, disc, width, caps } in metres. rings: [{ pts, point }]. */
export function bodyFlat(rings, n) {
  const at = (r, k) => (rings[r].point ? rings[r].pts[0] : rings[r].pts[k]);
  const along = [0];
  for (let i = 1; i < rings.length; i++) {
    let d = 0;
    for (let k = 0; k < n; k++) d += len(sub(at(i, k), at(i - 1, k)));
    along.push(along[i - 1] + d / n);
  }
  let round = 1e-6;
  for (const { pts, point } of rings) {
    if (point) continue;
    let p = 0;
    for (let k = 0; k < n; k++) p += len(sub(pts[(k + 1) % n], pts[k]));
    round = Math.max(round, p);
  }
  const caps = [];
  let disc = 0, next = rings.reduce((s, r) => s + r.pts.length, 0);
  for (const r of [0, rings.length - 1]) {
    if (rings[r].point) continue;
    const c = [0, 1, 2].map(q => rings[r].pts.reduce((s, p) => s + p[q], 0) / n);
    const reach = Math.max(1e-6, ...rings[r].pts.map(p => len(sub(p, c))));
    caps.push({ ring: r, first: next, centre: c, reach });
    disc = Math.max(disc, 2 * reach);
    next += n + 1;
  }
  disc = Math.min(disc, 0.49 * round);
  return { along, round, disc, width: Math.max(1e-6, along[along.length - 1]) + disc * 1.04, caps };
}

/** A lofted body's places: two numbers for each corner of its triangles (as geometry.js's loft makes them). */
export function bodyUv(rings, tris, n, area, skin = tris.length) {
  const { along, round, disc, width, caps } = bodyFlat(rings, n);
  const ringOf = [], cornerOf = [];
  rings.forEach((r, i) => r.pts.forEach((_, k) => { ringOf.push(i); cornerOf.push(r.point ? -1 : k); }));
  const uv = new Float64Array(tris.length * 2);
  for (let i = 0; i + 2 < tris.length; i += 3) {
    if (i >= skin) { uv.fill(-1, i * 2, i * 2 + 6); continue; }
    if (tris[i] >= ringOf.length) {
      const cap = caps[caps.length > 1 && tris[i] >= caps[1].first ? 1 : 0];
      for (let c = 0; c < 3; c++) {
        const k = tris[i + c] - cap.first - 1, a = 2 * Math.PI * k / n;
        const s = k < 0 ? 0 : 0.5 * disc * len(sub(rings[cap.ring].pts[k], cap.centre)) / cap.reach;
        put(uv, i + c, area, (width - 0.5 * disc + s * Math.cos(a)) / width, (cap.ring === 0 ? 0.25 : 0.75) + s * Math.sin(a) / round);
      }
      continue;
    }
    const ks = [0, 1, 2].map(c => cornerOf[tris[i + c]]), last = ks.includes(n - 1);
    const vs = ks.map(k => (k < 0 ? null : last && k === 0 ? n : k)), known = vs.filter(v => v !== null);
    const middle = known.reduce((s, v) => s + v, 0) / Math.max(1, known.length);
    for (let c = 0; c < 3; c++) put(uv, i + c, area, along[ringOf[tris[i + c]]] / width, (vs[c] ?? middle) / n);
  }
  return uv;
}

/** The size (metres) of a shape's six sides laid out flat: { lo, x, y, z, w, h }. positions: flat array. */
export function boxFlat(positions, scale = null) {
  const s = scale && scale.length >= 3 ? scale : [1, 1, 1];
  const lo = [Infinity, Infinity, Infinity], hi = [-Infinity, -Infinity, -Infinity];
  for (let i = 0; i < positions.length; i++) { const k = i % 3, v = positions[i] * s[k]; if (v < lo[k]) lo[k] = v; if (v > hi[k]) hi[k] = v; }
  const [x, y, z] = [0, 1, 2].map(k => Math.max(1e-4, hi[k] - lo[k]));
  return { lo, x, y, z, s, w: 2 * Math.max(x, z), h: 2 * y + x };
}

/** A shape's (or a fixed body's) places: each triangle seen from the side it faces most; -1 for those that take no paint. */
export function boxUv(positions, tris, scale, area, bare = null) {
  const { lo, x, y, z, s, w, h } = boxFlat(positions, scale);
  const p = i => [positions[i * 3] * s[0], positions[i * 3 + 1] * s[1], positions[i * 3 + 2] * s[2]];
  const uv = new Float64Array(tris.length * 2);
  for (let i = 0; i + 2 < tris.length; i += 3) {
    if (bare?.(i / 3)) { uv.fill(-1, i * 2, i * 2 + 6); continue; }
    const q = [p(tris[i]), p(tris[i + 1]), p(tris[i + 2])], a = sub(q[1], q[0]), b = sub(q[2], q[0]);
    const n = [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];
    // A little in favour of the sides, so a face at exactly 45 degrees falls the same way everywhere.
    const nx = Math.abs(n[0]), ny = Math.abs(n[1]) * 0.97, nz = Math.abs(n[2]) * 0.94;
    const row = nx >= ny && nx >= nz ? 0 : ny >= nz ? 1 : 2, far = n[row] < 0;
    const across = row === 2 ? x : z, up = row === 1 ? x : y, bottom = row === 0 ? 0 : row === 1 ? y : y + x;
    for (let c = 0; c < 3; c++) {
      const d = sub(q[c], lo), u = (row === 2 ? d[0] : d[2]) / across, v = (row === 1 ? d[0] : d[1]) / up;
      put(uv, i + c, area, ((far ? 0.5 * w : 0) + (0.02 + 0.96 * u) * across) / w, (bottom + (0.02 + 0.96 * v) * up) / h);
    }
  }
  return uv;
}

const shift = (x, a0, a1, b0, b1) => b0 + (x - a0) / (a1 - a0) * (b1 - b0);

/** Places moved from one part of the sheet to another (a mirrored twin's own). */
export function movedUv(uv, from, to) {
  if (!isArea(from) || !isArea(to)) return uv;
  const out = new Float64Array(uv.length);
  for (let i = 0; i + 1 < uv.length; i += 2) { if (uv[i] < 0) { out[i] = out[i + 1] = -1; continue; } out[i] = shift(uv[i], from[0], from[2], to[0], to[2]); out[i + 1] = shift(uv[i + 1], from[1], from[3], to[1], to[3]); }
  return out;
}

/** The part of a wing's place a piece of it takes: s0..s1 along the span, f0..f1 back along the chord; the upper side below. */
export function wingPatch(area, s0, s1, f0, f1) {
  const U = s => area[0] + (area[2] - area[0]) * s, V = (f, from) => area[1] + (area[3] - area[1]) * (from + 0.49 * f);
  return { top: [U(s0), V(f0, 0), U(s1), V(f1, 0)], under: [U(s0), V(f0, 0.51), U(s1), V(f1, 0.51)] };
}

export function movedPatch(p, from, to) {
  if (!p || !isArea(from) || !isArea(to)) return p;
  const m = r => r && r.map((x, i) => shift(x, from[i % 2], from[i % 2 + 2], to[i % 2], to[i % 2 + 2]));
  return { top: m(p.top), under: m(p.under) };
}
