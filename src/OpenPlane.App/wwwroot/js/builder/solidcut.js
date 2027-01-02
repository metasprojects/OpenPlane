// Joining, cutting and overlapping closed shapes. Every face is split only where the other shape's skin really crosses it, each piece is
// kept or dropped by whether it lies inside the other shape, and pieces that needn't have been split are put back together. No page code
// in here, so the tests can run it.
//
// A solid is { faces: [{ p: [[x, y, z, ...more]], slot }] }: corners wound outwards, in metres; numbers after the third (a place on a
// picture) are carried along. slot is anything the caller wants to find again on the faces that come out.

/** Closer than this (m) is the same place. Corners are saved to 0.01 mm. */
export const NEAR = 2e-5;
/** More faces than this in one go would keep the page waiting. */
export const MOST_FACES = 40000;

const dot = (a, b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
const sub = (a, b) => [a[0] - b[0], a[1] - b[1], a[2] - b[2]];
const cross = (a, b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];
const len = a => Math.hypot(a[0], a[1], a[2]);
const mix = (a, b, t) => a.map((v, i) => v + ((b[i] ?? 0) - v) * t);
const mid = p => { const c = [0, 0, 0]; for (const q of p) for (let k = 0; k < 3; k++) c[k] += q[k] / p.length; return c; };

function facing(p) {
  const n = [0, 0, 0], c = p[0];
  for (let i = 1; i + 1 < p.length; i++) { const x = cross(sub(p[i], c), sub(p[i + 1], c)); n[0] += x[0]; n[1] += x[1]; n[2] += x[2]; }
  const l = len(n); return { n: l > 1e-14 ? [n[0] / l, n[1] / l, n[2] / l] : null, area: l / 2 };
}

/** A flat piece with its plane, box and corners; null when it has no area. */
function piece(p, src, slot) {
  const { n, area } = facing(p); if (!n || area < NEAR * NEAR) return null;
  const c = mid(p), lo = [Infinity, Infinity, Infinity], hi = [-Infinity, -Infinity, -Infinity];
  for (const q of p) for (let k = 0; k < 3; k++) { if (q[k] < lo[k]) lo[k] = q[k]; if (q[k] > hi[k]) hi[k] = q[k]; }
  return { p, n, w: dot(n, c), c, lo, hi, src, slot };
}

/** Flat and without a corner that turns inwards, so it can be split along a line and stay in one piece each side. */
function isFlatAndRound(p, n) {
  const c = mid(p), w = dot(n, c);
  for (let i = 0; i < p.length; i++) {
    if (Math.abs(dot(n, p[i]) - w) > NEAR) return false;
    const a = p[i], b = p[(i + 1) % p.length], d = p[(i + 2) % p.length]; if (dot(cross(sub(b, a), sub(d, b)), n) < -1e-12) return false;
  }
  return true;
}

function piecesOf(solid) {
  const out = [];
  solid.faces.forEach((f, src) => {
    const { n } = facing(f.p); if (!n) return;
    const parts = f.p.length === 3 || (f.p[0].length === 3 && isFlatAndRound(f.p, n)) ? [f.p] : f.p.slice(1, -1).map((_, i) => [f.p[0], f.p[i + 1], f.p[i + 2]]);
    const made = parts.map(p => piece(p, src, f.slot)).filter(Boolean); for (const m of made) { m.of = made.length; out.push(m); }
  });
  return out;
}

/** Finds the pieces whose box touches another's, by a grid of cells. */
function finder(pieces) {
  const lo = [Infinity, Infinity, Infinity], hi = [-Infinity, -Infinity, -Infinity]; let size = 0;
  for (const f of pieces) { for (let k = 0; k < 3; k++) { lo[k] = Math.min(lo[k], f.lo[k]); hi[k] = Math.max(hi[k], f.hi[k]); } size += Math.max(f.hi[0] - f.lo[0], f.hi[1] - f.lo[1], f.hi[2] - f.lo[2]) / pieces.length; }
  const cell = Math.max(size, ...[0, 1, 2].map(k => (hi[k] - lo[k]) / 64), 1e-4), at = (v, k) => Math.max(0, Math.min(63, Math.floor((v - lo[k]) / cell))), cells = new Map(), seen = new Int32Array(pieces.length).fill(-1); let turn = 0;
  const each = (a, b, fn) => { for (let x = at(a[0], 0); x <= at(b[0], 0); x++) for (let y = at(a[1], 1); y <= at(b[1], 1); y++) for (let z = at(a[2], 2); z <= at(b[2], 2); z++) fn(x | y << 6 | z << 12); };
  pieces.forEach((f, i) => each(f.lo, f.hi, k => { const l = cells.get(k); if (l) l.push(i); else cells.set(k, [i]); }));
  return f => {
    const found = []; for (let k = 0; k < 3; k++) if (f.hi[k] < lo[k] - NEAR || f.lo[k] > hi[k] + NEAR) return found; turn++;
    each(f.lo.map(v => v - NEAR), f.hi.map(v => v + NEAR), k => { for (const i of cells.get(k) || []) { if (seen[i] === turn) continue; seen[i] = turn; const g = pieces[i]; if (g.lo.every((v, e) => v <= f.hi[e] + NEAR && g.hi[e] >= f.lo[e] - NEAR)) found.push(g); } });
    return found;
  };
}

/** Where piece b crosses the plane of a: its two ends, 'flat' when b lies in that plane, or null. */
function crossing(a, b) {
  const d = b.p.map(q => dot(a.n, q) - a.w); let over = false, under = false; for (const v of d) { if (v > NEAR) over = true; else if (v < -NEAR) under = true; }
  if (!over && !under) return 'flat';
  const on = [];
  for (let i = 0; i < d.length; i++) { const j = (i + 1) % d.length; if (Math.abs(d[i]) <= NEAR) on.push(b.p[i].slice(0, 3)); else if (Math.abs(d[j]) > NEAR && d[i] * d[j] < 0) on.push(mix(b.p[i].slice(0, 3), b.p[j], d[i] / (d[i] - d[j]))); }
  let best = NEAR, ends = null; for (let i = 0; i < on.length; i++) for (let j = i + 1; j < on.length; j++) { const l = len(sub(on[i], on[j])); if (l > best) { best = l; ends = [on[i], on[j]]; } }
  return ends;
}

/** The two halves of flat corners `p` (facing n) along the line through a stretch, or null when the stretch doesn't run through them. */
function split(p, n, [s, e]) {
  const along = sub(e, s), long = len(along), u = along.map(v => v / long), m = cross(n, u), d = p.map(q => dot(m, sub(q, s)));
  if (!(Math.max(...d) > NEAR && Math.min(...d) < -NEAR)) return null;
  const left = [], right = [], ts = [];
  for (let i = 0; i < p.length; i++) {
    const j = (i + 1) % p.length;
    if (Math.abs(d[i]) <= NEAR) { left.push(p[i]); right.push(p[i]); ts.push(dot(u, sub(p[i], s))); } else (d[i] > 0 ? left : right).push(p[i]);
    if (Math.abs(d[i]) > NEAR && Math.abs(d[j]) > NEAR && d[i] * d[j] < 0) { const q = mix(p[i], p[j], d[i] / (d[i] - d[j])); left.push(q); right.push(q); ts.push(dot(u, sub(q, s))); }
  }
  return ts.length >= 2 && Math.min(long, Math.max(...ts)) - Math.max(0, Math.min(...ts)) > NEAR ? [left, right] : null;
}

function insideFlat(f, q) { for (let i = 0; i < f.p.length; i++) { const a = f.p[i], b = f.p[(i + 1) % f.p.length], e = sub(b, a); if (dot(cross(e, sub(q, a)), f.n) < -NEAR * len(e)) return false; } return true; }

/** How many times the solid's skin goes round a point: 1 inside, 0 outside, whatever way it is made (van Oosterom and Strackee). */
function turns(tris, q) {
  let sum = 0;
  for (let i = 0; i < tris.length; i += 9) {
    const ax = tris[i] - q[0], ay = tris[i + 1] - q[1], az = tris[i + 2] - q[2], bx = tris[i + 3] - q[0], by = tris[i + 4] - q[1], bz = tris[i + 5] - q[2], cx = tris[i + 6] - q[0], cy = tris[i + 7] - q[1], cz = tris[i + 8] - q[2];
    const a = Math.sqrt(ax * ax + ay * ay + az * az), b = Math.sqrt(bx * bx + by * by + bz * bz), c = Math.sqrt(cx * cx + cy * cy + cz * cz);
    sum += Math.atan2(ax * (by * cz - bz * cy) + ay * (bz * cx - bx * cz) + az * (bx * cy - by * cx), a * b * c + (ax * bx + ay * by + az * bz) * c + (bx * cx + by * cy + bz * cz) * a + (cx * ax + cy * ay + cz * az) * b);
  }
  return sum / (2 * Math.PI);
}
const trisOf = pieces => Float64Array.from(pieces.flatMap(f => f.p.slice(1, -1).flatMap((_, i) => [f.p[0], f.p[i + 1], f.p[i + 2]].flatMap(q => [q[0], q[1], q[2]]))));

const place = q => `${Math.round(q[0] / NEAR / 2)},${Math.round(q[1] / NEAR / 2)},${Math.round(q[2] / NEAR / 2)}`;

/** Every piece of `mine`, split where `other` crosses it: { p, src, slot, of, side: 'in' | 'out' | 'same' | 'against', whole }. */
function sorted(mine, other, near, tris) {
  const out = [], whole = [];
  const sideOf = (c, flats) => { for (const f of flats) if (insideFlat(f, c)) return f.with > 0 ? 'same' : 'against'; return turns(tris, c) > 0.5 ? 'in' : 'out'; };
  for (const f of mine) {
    const cuts = [], flats = [];
    for (const g of near(f)) {
      const x = crossing(f, g); if (!x) continue;
      if (x === 'flat') { if (Math.abs(dot(f.n, g.n)) > 0.999) { flats.push({ p: dot(f.n, g.n) > 0 ? g.p : [...g.p].reverse(), n: f.n, with: dot(f.n, g.n) }); g.p.forEach((q, i) => cuts.push([q.slice(0, 3), g.p[(i + 1) % g.p.length].slice(0, 3)])); } } else cuts.push(x);
    }
    const carve = (p, from) => {
      for (let i = from; i < cuts.length; i++) {
        const two = split(p, f.n, cuts[i]); if (!two) continue;
        const a = carve(two[0], i + 1), b = carve(two[1], i + 1);
        if (a.length === 1 && b.length === 1 && a[0].side === b[0].side) return [{ p, side: a[0].side }];
        return [...a, ...b];
      }
      return [{ p, side: sideOf(mid(p), flats) }];
    };
    if (!cuts.length && !flats.length) { whole.push(f); continue; }
    const made = joined(carve(f.p, 0), f.n); for (const m of made) out.push({ ...f, p: m.p, side: m.side, whole: made.length === 1 });
  }
  // Pieces the other skin doesn't touch: neighbours are on the same side, so one of each patch is enough to ask.
  const boss = whole.map((_, i) => i), top = i => { while (boss[i] !== i) i = boss[i] = boss[boss[i]]; return i; }, edges = new Map();
  whole.forEach((f, i) => f.p.forEach((q, k) => { const a = place(q), b = place(f.p[(k + 1) % f.p.length]), key = a < b ? `${a}|${b}` : `${b}|${a}`, j = edges.get(key); if (j === undefined) edges.set(key, i); else boss[top(i)] = top(j); }));
  const known = new Map(); whole.forEach((f, i) => { const t = top(i); if (!known.has(t)) known.set(t, turns(tris, f.c) > 0.5 ? 'in' : 'out'); out.push({ ...f, side: known.get(t), whole: true }); });
  return out;
}

/** Neighbouring pieces of one face on the same side, put back together while the result has no corner that turns inwards. */
function joined(list, n) {
  if (list.length < 2 || list.length > 400) return list;
  for (let again = true; again;) {
    again = false;
    for (let i = 0; i < list.length && !again; i++) for (let j = i + 1; j < list.length && !again; j++) {
      if (list[i].side !== list[j].side) continue; const p = united(list[i].p, list[j].p, n); if (p) { list[i] = { p, side: list[i].side }; list.splice(j, 1); again = true; }
    }
  }
  return list;
}
function united(a, b, n) {
  const same = (x, y) => Math.abs(x[0] - y[0]) < NEAR && Math.abs(x[1] - y[1]) < NEAR && Math.abs(x[2] - y[2]) < NEAR;
  for (let i = 0; i < a.length; i++) for (let j = 0; j < b.length; j++) {
    if (!same(a[i], b[(j + 1) % b.length]) || !same(a[(i + 1) % a.length], b[j])) continue;
    const p = [...a.slice(i + 1), ...a.slice(0, i + 1)], q = Array.from({ length: b.length - 2 }, (_, k) => b[(j + 2 + k) % b.length]), all = [...p, ...q];
    // A corner in the middle of a straight edge isn't one any more.
    const out = all.filter((x, k) => { const u = sub(x, all[(k + all.length - 1) % all.length]), v = sub(all[(k + 1) % all.length], x); return len(cross(u, v)) > 1e-9 * Math.max(1e-6, len(u) * len(v)) || dot(u, v) < 0; });
    return out.length >= 3 && isFlatAndRound(out, n) ? out : null;
  }
  return null;
}

/**
 * 'join': one skin round both. 'cut': the first with the second taken away. 'overlap': what they share.
 * Gives a solid again; its faces also say whether they came from the second (`second`).
 */
export function combine(op, first, second) {
  if (first.faces.length + second.faces.length > MOST_FACES) throw new Error(`These parts have too many faces to combine (${(first.faces.length + second.faces.length).toLocaleString()}, up to ${MOST_FACES.toLocaleString()}). Use fewer sides or less smoothing first.`);
  const a = piecesOf(first), b = piecesOf(second); if (!a.length || !b.length) return { faces: op === 'overlap' ? [] : op === 'cut' ? first.faces : [...first.faces, ...second.faces], touched: 0 };
  const A = sorted(a, b, finder(b), trisOf(b)), B = sorted(b, a, finder(a), trisOf(a));
  const keepA = { join: s => s === 'out' || s === 'same', cut: s => s === 'out' || s === 'against', overlap: s => s === 'in' || s === 'same' }[op], keepB = { join: s => s === 'out', cut: s => s === 'in', overlap: s => s === 'in' }[op];
  const faces = [], gather = (list, from, keep, flip, isSecond) => {
    const by = new Map(); for (const f of list) if (keep(f.side)) { const l = by.get(f.src); if (l) l.push(f); else by.set(f.src, [f]); }
    // A face that came through whole goes back as it was, bent or not.
    for (const [src, l] of [...by].sort((x, y) => x[0] - y[0])) for (const p of l.length === l[0].of && l.every(f => f.whole) ? [from.faces[src].p] : l.map(f => f.p)) faces.push({ ...from.faces[src], p: flip ? [p[0], ...p.slice(1).reverse()] : p, second: isSecond || !!from.faces[src].second });
  };
  gather(A, first, keepA, false, false); gather(B, second, keepB, op === 'cut', true);
  return { faces, touched: A.filter(f => !f.whole || f.side === 'same' || f.side === 'against').length + B.filter(f => !f.whole).length };
}

/**
 * The faces as corners and corner numbers: places closer than NEAR are one corner, and a corner that lies on another face's edge is put
 * into it, so there is no gap. { vertices, faces, more (what was carried after x, y, z, per face corner), from (its place in solid.faces),
 * open (edges with nothing on the other side), seam (edges between the first shape's faces and the second's) }.
 */
export function meshOf(solid) {
  const vertices = [], cells = new Map(), c = v => Math.floor(v / (NEAR * 4));
  const id = q => {
    for (let x = -1; x <= 1; x++) for (let y = -1; y <= 1; y++) for (let z = -1; z <= 1; z++) for (const i of cells.get(`${c(q[0]) + x},${c(q[1]) + y},${c(q[2]) + z}`) || []) if (len(sub(vertices[i], q)) < NEAR * 1.5) return i;
    const k = `${c(q[0])},${c(q[1])},${c(q[2])}`, l = cells.get(k); vertices.push(q.slice(0, 3)); if (l) l.push(vertices.length - 1); else cells.set(k, [vertices.length - 1]); return vertices.length - 1;
  };
  const tidy = f => { const v = [], p = []; f.v.forEach((i, k) => { if (i !== f.v[(k + 1) % f.v.length]) { v.push(i); p.push(f.p[k]); } }); return { ...f, v, p }; };
  let faces = solid.faces.map((f, from) => tidy({ v: f.p.map(id), p: f.p, from, second: f.second })).filter(f => f.v.length > 2 && new Set(f.v).size === f.v.length);
  const N = () => vertices.length, loose = () => { const has = new Set(); for (const f of faces) f.v.forEach((a, k) => has.add(a * N() + f.v[(k + 1) % f.v.length])); return (a, b) => !has.has(b * N() + a); };
  for (let pass = 0; pass < 6; pass++) {
    const open = loose(), ends = new Set(); for (const f of faces) f.v.forEach((a, k) => { const b = f.v[(k + 1) % f.v.length]; if (open(a, b)) { ends.add(a); ends.add(b); } });
    if (!ends.size) break; const list = [...ends].sort((a, b) => vertices[a][0] - vertices[b][0]), xs = list.map(i => vertices[i][0]); let moved = false;
    const from = x => { let l = 0, h = xs.length; while (l < h) { const m = (l + h) >> 1; if (xs[m] < x) l = m + 1; else h = m; } return l; };
    faces = faces.flatMap(f => {
      const v = [], p = [];
      f.v.forEach((a, k) => {
        const j = (k + 1) % f.v.length, b = f.v[j]; v.push(a); p.push(f.p[k]); if (!open(a, b)) return;
        const A = vertices[a], B = vertices[b], e = sub(B, A), l = len(e), on = []; for (let i = from(Math.min(A[0], B[0]) - NEAR); i < xs.length && xs[i] <= Math.max(A[0], B[0]) + NEAR; i++) { const q = list[i]; if (q === a || q === b || f.v.includes(q)) continue; const d = sub(vertices[q], A), t = dot(d, e) / l; if (t > NEAR && t < l - NEAR && len(cross(d, e)) / l < NEAR * 1.5) on.push([t / l, q]); }
        on.sort((x, y) => x[0] - y[0]); for (const [t, q] of on) { v.push(q); p.push(mix(f.p[k], f.p[j], t)); moved = true; }
      });
      if (v.length === f.v.length) return [f];
      // A bent face keeps the bend it is drawn with: its own triangles first, the corners go into those in the next round.
      const { n } = facing(f.p); return f.v.length > 3 && n && !isFlatAndRound(f.p, n) ? f.v.slice(1, -1).map((_, k) => ({ ...f, v: [f.v[0], f.v[k + 1], f.v[k + 2]], p: [f.p[0], f.p[k + 1], f.p[k + 2]] })) : [{ ...f, v, p }];
    });
    if (!moved) break;
  }
  faces.push(...slits(faces, vertices));
  const out = faces.flatMap(f => fans(f, vertices)), open = (() => { const n = new Map(); for (const f of out) f.v.forEach((a, k) => { const b = f.v[(k + 1) % f.v.length], key = Math.min(a, b) * N() + Math.max(a, b), was = n.get(key) || { d: 0, first: false, second: false, a, b }; was.d += a < b ? 1 : -1; was[f.second ? 'second' : 'first'] = true; n.set(key, was); }); return [...n.values()]; })();
  return { vertices, faces: out.map(f => f.v), more: out.map(f => (f.p[0].length > 3 ? f.p.flatMap(q => q.slice(3)) : null)), from: out.map(f => f.from), open: open.filter(e => e.d !== 0).length, seam: open.filter(e => e.first && e.second).map(e => [e.a, e.b]) };
}

/** Faces for the slits a hair wide that are left where three edges almost meet; a real opening stays open. */
function slits(faces, at) {
  const has = new Map(), out = []; for (const f of faces) f.v.forEach((a, k) => { const key = `${a},${f.v[(k + 1) % f.v.length]}`, l = has.get(key); if (l) l.push([f, k]); else has.set(key, [[f, k]]); });
  const next = new Map(); for (const [key, l] of has) { const [a, b] = key.split(',').map(Number), more = l.length - (has.get(`${b},${a}`)?.length || 0); for (let i = 0; i < more; i++) { const n = next.get(b); if (n) n.push([a, l[i]]); else next.set(b, [[a, l[i]]]); } }
  for (const start of [...next.keys()]) {
    const v = [start], p = []; let here = start, from = null;
    while (v.length <= 8) { const l = next.get(here); if (!l?.length) break; const [to, x] = l[l.length - 1]; from ??= x[0]; p.push(x[0].p[(x[1] + 1) % x[0].p.length]); if (to === start) { here = to; break; } if (v.includes(to)) break; v.push(to); here = to; if (v.length > 8) break; }
    if (here !== start || v.length < 3 || v.length > 8) continue;
    const P = v.map(i => at[i]), round = P.reduce((t, q, i) => t + len(sub(P[(i + 1) % P.length], q)), 0); if (facing(P).area * 2 > NEAR * 8 * round) continue;
    v.forEach((a, i) => { const b = v[(i + 1) % v.length], l = next.get(a), k = l.findIndex(x => x[0] === b); l.splice(k, 1); }); out.push({ v, p, from: from.from, second: from.second });
  }
  return out;
}

/** A face as the game draws it, in triangles from its first corner: turned so none of them is a line, or cut into triangles when there is no such corner. */
function fans(f, at) {
  const m = f.v.length; if (m === 3) return [f];
  const P = f.v.map(i => at[i]), { n } = facing(P), w = n && dot(n, mid(P)); if (!n || P.some(q => Math.abs(dot(n, q) - w) > NEAR * 4)) return [f];   // (a bent face stays as it was drawn)
  const good = (a, b, c) => { const x = cross(sub(P[b], P[a]), sub(P[c], P[b])); return dot(x, n) > 1e-7 * Math.max(1e-6, len(sub(P[b], P[a])) * len(sub(P[c], P[b]))); };
  for (let s = 0; s < m; s++) { let ok = true; for (let k = 1; ok && k + 1 < m; k++) ok = good(s, (s + k) % m, (s + k + 1) % m); if (ok) return [s ? { ...f, v: [...f.v.slice(s), ...f.v.slice(0, s)], p: [...f.p.slice(s), ...f.p.slice(0, s)] } : f]; }
  // Ears, the best-shaped first; none may have a corner of the rest inside it.
  const left = [...P.keys()], out = [], ear = (a, b, c) => ({ ...f, v: [f.v[a], f.v[b], f.v[c]], p: [f.p[a], f.p[b], f.p[c]] });
  const shape = (a, b, c) => { const l = [sub(P[b], P[a]), sub(P[c], P[b]), sub(P[a], P[c])].map(len); return len(cross(sub(P[b], P[a]), sub(P[c], P[a]))) / Math.max(1e-12, Math.max(...l) ** 2); };
  while (left.length > 3) {
    let best = -1, score = -1;
    for (let i = 0; i < left.length; i++) {
      const a = left[(i + left.length - 1) % left.length], b = left[i], c = left[(i + 1) % left.length]; if (!good(a, b, c)) continue;
      const rest = left.filter(k => k !== b); let area = 0; for (let k = 1; k + 1 < rest.length; k++) area += dot(cross(sub(P[rest[k]], P[rest[0]]), sub(P[rest[k + 1]], P[rest[0]])), n); if (area < 1e-12) continue;
      if (left.some(k => k !== a && k !== b && k !== c && [[a, b], [b, c], [c, a]].every(([x, y]) => dot(cross(sub(P[y], P[x]), sub(P[k], P[x])), n) > -1e-12))) continue;
      const s = shape(a, b, c); if (s > score) { score = s; best = i; }
    }
    if (best < 0) break; const a = left[(best + left.length - 1) % left.length], c = left[(best + 1) % left.length]; out.push(ear(a, left[best], c)); left.splice(best, 1);
  }
  if (left.length === 3) out.push(ear(...left)); else for (let k = 1; k + 1 < left.length; k++) out.push(ear(left[0], left[k], left[k + 1]));
  return out;
}

/** The space inside a mesh (m3); less than nothing when it is inside out. */
export function volumeOf(vertices, faces) { let v = 0; for (const f of faces) for (let k = 1; k + 1 < f.length; k++) v += dot(vertices[f[0]], cross(vertices[f[k]], vertices[f[k + 1]])) / 6; return v; }
