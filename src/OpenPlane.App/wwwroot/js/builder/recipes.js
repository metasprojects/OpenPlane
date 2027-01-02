// How a shape is made: a pipe along points, rounded edges, and copies in a row or a ring. The steps are kept in shape.recipe, so every
// number can be changed later; the corners and faces they give are kept in the shape itself, which is all the game reads.
//
//   recipe = { vertices, faces }                        the piece before the other steps (left out for a pipe),
//            { face_materials, face_uvs }               and its faces' materials and places on their pictures, when it has them
//          + { pipe: { points, ups, width_m, height_m, sides, curved } }
//          + { round: { width_m, steps, edges } }       edges: pairs of the piece's corners; null: every sharp one
//          + { copies: { kind, count, spacing_m, along, degrees, around, follow, places } }   places: where the copies are, from the piece itself
import { vec, shapeFaces, eulerToQuat, quatRotate, quatConj, quatMul } from './geometry.js';

const { add, sub, mul, dot, len, norm } = vec;
const cross = (a, b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];
const R = (v, k = 1e6) => Math.round(v * k) / k;
export const MAX_COPIES = 200, MAX_POINTS = 200, SHARP_DEG = 30;

/** The mesh the player edits: the piece before rounding and copying, a pipe's points, or the shape itself. */
export function pieceOf(shape) {
  const r = shape.recipe;
  if (r?.pipe) return { vertices: r.pipe.points || [], faces: [] };
  const s = r?.vertices ? r : shape;
  return { vertices: s.vertices || [], faces: s.faces || [], face_materials: s.face_materials, face_uvs: s.face_uvs };
}

/** Gives a shape (or a recipe's piece) its faces' materials and picture places; without any, none stay behind. */
function setLooks(s, on) {
  for (const k of ['face_materials', 'face_uvs']) if (on?.[k]?.length === s.faces?.length && s.faces.length) s[k] = on[k]; else delete s[k];
}

/** Puts a changed piece back and makes the shape from it again. New faces come with their materials and picture places (on). */
export function setPiece(shape, vertices, faces = null, on = null) {
  const r = shape.recipe;
  if (r?.pipe) r.pipe = { ...r.pipe, points: vertices };
  else if (r?.vertices) {
    if (faces && r.round?.edges) r.round = { ...r.round, edges: sameEdges(r.vertices, r.round.edges, vertices, faces) };
    r.vertices = vertices;
    if (faces) { r.faces = faces; setLooks(r, on); }
  }
  else { shape.vertices = vertices; if (faces) { shape.faces = faces; setLooks(shape, on); } return shape; }
  return remake(shape);
}

/** The chosen edges again after a cut or an extrusion gave the corners new numbers: found by where they are. */
function sameEdges(was, edges, now, faces) {
  const place = p => p.map(v => Math.round(v * 1e4)).join(), at = new Map(now.map((p, i) => [place(p), i])), there = new Set();
  for (const f of faces) f.forEach((a, k) => { const b = f[(k + 1) % f.length]; there.add(a < b ? `${a}|${b}` : `${b}|${a}`); });
  return edges.map(e => e.map(i => (was[i] ? at.get(place(was[i])) : undefined)))
    .filter(([a, b]) => a !== undefined && b !== undefined && there.has(a < b ? `${a}|${b}` : `${b}|${a}`));
}

/** Changes a step of the recipe (null takes it away) and makes the shape again. */
export function setStep(shape, step, value) {
  const r = { ...(shape.recipe || pieceOf(shape)) };
  if (value) r[step] = { ...r[step], ...value }; else delete r[step];
  shape.recipe = r;
  remake(shape);
  if (!r.pipe && !r.round && !r.copies) plain(shape);
  return shape;
}

/** The steps in metres, for a plane made f times as big (the shape's own scale grows with it). */
export function resizeSteps(shape, f) {
  const r = shape.recipe, by = v => R((+v || 0) * f);
  if (r?.round) r.round = { ...r.round, width_m: by(r.round.width_m) };
  if (r?.copies) r.copies = { ...r.copies, ...(r.copies.spacing_m ? { spacing_m: by(r.copies.spacing_m) } : {}), places: (r.copies.places || []).map(t => [by(t[0]), by(t[1]), by(t[2]), ...t.slice(3)]) };
}

/** Keeps the shape as it looks now, as an ordinary one: its steps can't be changed any more. */
export function plain(shape) { delete shape.recipe; return shape; }

/** The full round, so its last copy would lie on the first. */
export const isFullRing = c => c?.kind === 'ring' && Math.abs(+c.degrees || 360) > 359.99;

/** Adds edges (pairs of the piece's corners) to the rounded ones, or takes them out. Without a choice yet, every sharp one counts as chosen. */
export function chooseEdges(shape, pairs, on, start = {}) {
  const piece = pieceOf(shape), was = shape.recipe?.round, place = i => (piece.vertices[i] || []).map(v => Math.round(v * 1e5)).join(' ');
  const id = ([a, b]) => { const p = place(a), q = place(b); return p < q ? `${p}|${q}` : `${q}|${p}`; };
  const all = new Map((was ? was.edges || sharpEdges({ vertices: piece.vertices, faces: shapeFaces(piece) }) : []).map(e => [id(e), e]));
  for (const e of pairs) if (on) all.set(id(e), e); else all.delete(id(e));
  return setStep(shape, 'round', all.size ? { ...(was ? {} : start), edges: [...all.values()].map(([a, b]) => (a < b ? [a, b] : [b, a])) } : null);
}

const scaleOf = s => (Array.isArray(s.scale) && s.scale.length >= 3 ? s.scale.map(v => (Math.abs(+v) > 1e-6 ? +v : 1e-6)) : [1, 1, 1]);

/** The shape's corners and faces from its recipe. */
export function remake(shape) {
  const r = shape.recipe;
  if (!r) return shape;
  const S = scaleOf(shape), big = p => [p[0] * S[0], p[1] * S[1], p[2] * S[2]], small = p => [R(p[0] / S[0]), R(p[1] / S[1]), R(p[2] / S[2])];
  let m = r.pipe ? pipeMesh(r.pipe) : { vertices: (r.vertices || []).map(p => p.map(Number)), faces: shapeFaces(r) };
  const on = m.faces.length === r.faces?.length ? r : {}, some = (list, from) => (list && list.length === r.faces?.length ? from.map(f => list[f]) : null);
  let from = m.faces.map((_, i) => i);
  // Rounding and copying work in metres, so the shape's own scale goes in first and comes out last.
  m = { vertices: m.vertices.map(big), faces: m.faces };
  if (S[0] * S[1] * S[2] < 0) m.faces = m.faces.map(f => [...f].reverse());
  const flat = m;
  if (r.round) { m = roundEdges(m, { width: r.round.width_m, steps: r.round.steps, edges: r.round.edges }); from = m.from || from; }
  let uvs = some(on.face_uvs, from);
  // (The corners that moved: where they lie on the old face, seen the way its own corners run.)
  if (uvs && m !== flat) uvs = uvs.map((uv, i) => uv && (S[0] * S[1] * S[2] < 0 ? [...m.faces[i]].reverse() : m.faces[i]).flatMap(v => placeOn((r.faces[from[i]] || []).map(k => flat.vertices[k]), uv, m.vertices[v])));
  const looks = { face_materials: some(on.face_materials, from), face_uvs: uvs };
  if (r.copies) { const one = m.faces.length; m = copied(m, r.copies.places); for (const k in looks) looks[k] = looks[k] && m.faces.map((_, i) => looks[k][i % one]); }
  if (S[0] * S[1] * S[2] < 0) m.faces = m.faces.map(f => [...f].reverse());
  shape.vertices = m.vertices.map(small);
  shape.faces = m.faces;
  setLooks(shape, looks);
  return shape;
}

/** The place on the picture of a point on (or near) a face with corners at and places uv: ShapeMesh.PlaceOn. */
function placeOn(at, uv, p) {
  let best = Infinity, out = [uv[0], uv[1]];
  const same = at.findIndex(q => len(sub(q, p)) < 1e-9);
  if (same >= 0) return [uv[same * 2], uv[same * 2 + 1]];
  for (let k = 1; k + 1 < at.length; k++) {
    const e = sub(at[k], at[0]), f = sub(at[k + 1], at[0]), d = sub(p, at[0]), ee = dot(e, e), ff = dot(f, f), ef = dot(e, f), de = dot(d, e), df = dot(d, f), det = ee * ff - ef * ef;
    if (!(det > 1e-12 * ee * ff)) continue;
    const s = (de * ff - df * ef) / det, t = (df * ee - de * ef) / det, off = Math.max(0, -s) + Math.max(0, -t) + Math.max(0, s + t - 1);
    if (off >= best) continue;
    best = off;
    out = [0, 1].map(i => R(uv[i] + s * (uv[k * 2 + i] - uv[i]) + t * (uv[k * 2 + 2 + i] - uv[i])));
  }
  return out;
}

// ---------------------------------------------------------------- copies

function copied(m, places) {
  const vertices = [...m.vertices], faces = [...m.faces];
  for (const t of (places || []).slice(0, MAX_COPIES)) {
    const from = vertices.length, at = t.slice(0, 3), q = t.slice(3, 7);
    for (const v of m.vertices) vertices.push(add(at, quatRotate(q, v)));
    for (const f of m.faces) faces.push(f.map(i => i + from));
  }
  return { vertices, faces };
}

const fromTo = (a, b) => {
  const c = cross(a, b), d = dot(a, b);
  if (d < -0.9999) { const x = Math.abs(a[0]) < 0.9 ? [1, 0, 0] : [0, 1, 0], n = norm(cross(a, x)); return [...n, 0]; }
  const q = [c[0], c[1], c[2], 1 + d], l = Math.hypot(...q);
  return q.map(v => v / l);
};
const about = (axis, angle) => { const s = Math.sin(angle / 2); return [axis[0] * s, axis[1] * s, axis[2] * s, Math.cos(angle / 2)]; };

/**
 * Where the copies of a shape go, as [x, y, z, qx, qy, qz, qw] in the shape's own turned frame (metres).
 * skin(point, normal): the skin near a point, { point, normal } or null; body: the middle line of the body it stands on, z => [x, y].
 */
export function placesFor(shape, copies, { skin = () => null, body = () => [0, 0] } = {}) {
  const count = Math.max(1, Math.min(MAX_COPIES, Math.round(+copies.count || 1))), at = (shape.position || [0, 0, 0]).map(Number), q0 = eulerToQuat(shape.rotation_deg), back = quatConj(q0);
  const out = [], put = (p, turn) => { const local = quatRotate(back, sub(p, at)), q = quatMul(back, quatMul(turn, q0)); out.push([...local, ...q].map(v => R(v))); };
  const under = copies.follow === false ? null : skin(at, null);
  const off = under ? sub(at, under.point) : [0, 0, 0];       // where it is from the skin under it
  if (copies.kind === 'ring') {
    const [cx, cy] = body(at[2]), whole = (+copies.degrees || 360) * Math.PI / 180, full = Math.abs(whole) > 2 * Math.PI - 1e-6, step = whole / (full ? count : Math.max(1, count - 1));
    for (let i = 1; i < count; i++) {
      const turn = about([0, 0, 1], step * i);
      let p = add([cx, cy, at[2]], quatRotate(turn, sub(at, [cx, cy, at[2]]))), t = turn;
      const hit = under && skin(p, quatRotate(turn, under.normal));
      if (hit) { t = quatMul(fromTo(quatRotate(turn, under.normal), hit.normal), turn); p = add(hit.point, quatRotate(t, off)); }
      put(p, t);
    }
    return out;
  }
  const step = +copies.spacing_m || 0.1;
  if (!under) {
    const dir = { back: [0, 0, -1], forward: [0, 0, 1], out: [1, 0, 0], in: [-1, 0, 0], up: [0, 1, 0], down: [0, -1, 0], round: [0, 1, 0] }[copies.along] || [0, 0, -1];
    for (let i = 1; i < count; i++) put(add(at, mul(dir, step * i)), [0, 0, 0, 1]);
    return out;
  }
  let p = under.point, n = under.normal, turn = [0, 0, 0, 1];
  const want = { back: () => [0, 0, -1], forward: () => [0, 0, 1], out: () => [1, 0, 0], in: () => [-1, 0, 0], up: () => [0, 1, 0], down: () => [0, -1, 0] }[copies.along];
  let last = null;
  for (let i = 1; i < count; i++) {
    // The way to go, along the skin. "round" goes round the body: across the direction it flies in.
    let d = copies.along === 'round' ? cross([0, 0, 1], n) : (want || (() => [0, 0, -1]))();
    d = sub(d, mul(n, dot(d, n)));
    if (len(d) < 0.05 && last) d = sub(last, mul(n, dot(last, n)));
    if (len(d) < 1e-4) break;
    d = norm(d);
    const next = add(p, mul(d, step)), hit = skin(next, n);
    const q = hit ? hit.point : next, m = hit ? hit.normal : n;
    turn = quatMul(fromTo(n, m), turn);
    p = q; n = m; last = d;
    put(add(p, quatRotate(turn, off)), turn);
  }
  return out;
}

// ---------------------------------------------------------------- pipes, wires and strips

/** A pipe with its scale worked into its points and thickness, so its numbers stay metres. */
export function bakePipe(shape) {
  const S = scaleOf(shape), p = shape.recipe?.pipe;
  if (!p || S.every(v => v === 1)) return shape;
  const k = Math.cbrt(Math.abs(S[0] * S[1] * S[2]));
  shape.recipe.pipe = { ...p, points: (p.points || []).map(q => q.map((v, i) => R(v * S[i]))), ups: (p.ups || []).map(u => norm(u.map((v, i) => v / S[i])).map(v => R(v))), width_m: R(p.width_m * k), height_m: R(p.height_m * k) };
  shape.scale = [1, 1, 1];
  return remake(shape);
}

const setPoints = (shape, points, ups) => { shape.recipe.pipe = { ...shape.recipe.pipe, points, ups }; return remake(shape); };
const upsOf = p => (p.points || []).map((_, i) => p.ups?.[i] || [0, 1, 0]);

/** Takes points out of a pipe; false when fewer than two would be left. */
export function dropPoints(shape, ids) {
  const p = shape.recipe.pipe, keep = (_, i) => !ids.includes(i), points = p.points.filter(keep);
  if (points.length < 2) return false;
  setPoints(shape, points, upsOf(p).filter(keep));
  return true;
}

/** One more point at a pipe's end (or its start), on top of the one there, to be pulled away. Returns its number, or -1 when the pipe is full. */
export function addEnd(shape, start = false) {
  const p = shape.recipe.pipe, ups = upsOf(p), at = start ? 0 : p.points.length - 1;
  if (p.points.length >= MAX_POINTS) return -1;
  const put = a => (start ? [[...a[at]], ...a] : [...a, [...a[at]]]);
  setPoints(shape, put(p.points), put(ups));
  return start ? 0 : p.points.length;
}

/** One more point after point i, t (0 to 1) of the way along the line there, so the pipe keeps its run. Returns its number, or -1. */
export function addBetween(shape, i, t = 0.5) {
  const p = shape.recipe.pipe, ups = upsOf(p), a = p.points[i], b = p.points[i + 1];
  if (!a || !b || p.points.length >= MAX_POINTS) return -1;
  const line = pathOf(p), from = line.findIndex(s => s.i === i), to = line.findIndex((s, k) => k > from && s.i !== i), run = from < 0 || to < 0 ? [] : line.slice(from, to + 1);
  let at = vec.lerp(a, b, t);
  if (run.length > 2) { const k = Math.max(0, Math.min(run.length - 1.001, t * (run.length - 1))), j = Math.floor(k); at = vec.lerp(run[j].p, run[j + 1].p, k - j); }
  const put = (list, v) => [...list.slice(0, i + 1), v, ...list.slice(i + 1)];
  setPoints(shape, put(p.points, at.map(v => R(v, 1e5))), put(ups, norm(add(ups[i], ups[i + 1])).map(v => R(v))));
  return i + 1;
}

/**
 * The points a line needs between a and b ({ point, normal }) to stay on the skin: none where the straight line is closer to it than `gap`.
 * skin(point, normal): the skin near a point, { point, normal } or null.
 */
export function alongSkin(a, b, skin, gap = 0.012) {
  const split = (p, q, depth) => {
    const d = sub(q.point, p.point);
    if (depth > 5 || len(d) < 0.04) return [];
    // Between two opposite sides, go round rather than through.
    let n = add(p.normal, q.normal);
    if (len(n) < 0.2) { n = cross(d, [0, 0, 1]); if (len(n) < 1e-4) n = [1, 0, 0]; }
    const mid = mul(add(p.point, q.point), 0.5), hit = skin(mid, norm(n));
    if (!hit) return [];
    const m = { point: hit.point, normal: hit.normal }, off = len(sub(hit.point, mid)) > gap;
    return off || !depth ? [...split(p, m, depth + 1), ...(off ? [m] : []), ...split(m, q, depth + 1)] : [];
  };
  return split(a, b, 0);
}

/** The line a pipe runs along: { p, u: the way up, i: the point it comes after }. */
export function pathOf(pipe) {
  const pts = [], ups = [], from = [];
  (pipe.points || []).slice(0, MAX_POINTS).forEach((p, i) => {
    const q = p.map(Number);
    if (pts.length && len(sub(q, pts[pts.length - 1])) < 1e-5) return;
    pts.push(q); ups.push(Array.isArray(pipe.ups?.[i]) ? pipe.ups[i].map(Number) : [0, 1, 0]); from.push(i);
  });
  const line = [];
  if (pts.length < 2) return line;
  const P = i => (i < 0 ? sub(mul(pts[0], 2), pts[1]) : i >= pts.length ? sub(mul(pts[pts.length - 1], 2), pts[pts.length - 2]) : pts[i]);
  if (pipe.curved !== false && pts.length > 2) {
    for (let i = 0; i + 1 < pts.length; i++) {
      const [a, b, c, d] = [P(i - 1), P(i), P(i + 1), P(i + 2)];
      // Smooth through every point, even where they lie at uneven distances (a centripetal spline).
      const k = (x, y) => Math.max(1e-4, Math.sqrt(len(sub(y, x)))), t1 = k(a, b), t2 = t1 + k(b, c), t3 = t2 + k(c, d);
      const mix = (x, y, s, e, t) => add(mul(x, (e - t) / (e - s)), mul(y, (t - s) / (e - s)));
      const at = t => { const A1 = mix(a, b, 0, t1, t), A2 = mix(b, c, t1, t2, t), A3 = mix(c, d, t2, t3, t), B1 = mix(A1, A2, 0, t2, t), B2 = mix(A2, A3, t1, t3, t); return mix(B1, B2, t1, t2, t); };
      const turn = dot(norm(sub(b, a)), norm(sub(c, b))) + dot(norm(sub(c, b)), norm(sub(d, c)));
      const steps = turn > 1.9998 ? 1 : Math.max(3, Math.min(12, Math.round(12 * Math.acos(Math.max(-1, Math.min(1, turn / 2))) / 0.9)));
      for (let s = 0; s < steps; s++) line.push({ i: from[i], p: at(t1 + (t2 - t1) * s / steps), u: norm(add(mul(ups[i], 1 - s / steps), mul(ups[i + 1], s / steps))) });
    }
    line.push({ i: from[pts.length - 1], p: pts[pts.length - 1], u: ups[ups.length - 1] });
  } else pts.forEach((p, i) => line.push({ i: from[i], p, u: ups[i] }));
  return line;
}

/** A pipe along its points: round, or wide and flat when height_m is less than width_m. Its flat side faces the ups (the skin's own way out). */
export function pipeMesh(pipe) {
  const line = pathOf(pipe);       // and t: which way it runs, k: how much wider a bend is
  if (line.length < 2) return { vertices: [], faces: [] };
  const w = Math.max(0.001, +pipe.width_m || 0.03) / 2, h = Math.max(0.001, +pipe.height_m || 2 * w) / 2, n = Math.max(4, Math.min(24, Math.round(+pipe.sides || 10)));
  line.forEach((s, i) => {
    const into = i ? norm(sub(s.p, line[i - 1].p)) : null, out = i + 1 < line.length ? norm(sub(line[i + 1].p, s.p)) : null;
    let t = into && out ? add(into, out) : into || out;
    if (len(t) < 0.2) t = into;
    s.t = norm(t);
    s.k = into && out ? Math.min(2, 1 / Math.max(0.5, dot(s.t, into))) : 1;
    s.bend = into && out ? sub(out, into) : [0, 0, 0];
  });
  // The first way up comes from the skin; the rest follow it without twisting, pulled towards their own.
  let up = null;
  const vertices = [], faces = [];
  line.forEach((s, i) => {
    const flat = v => { const f = sub(v, mul(s.t, dot(v, s.t))); return len(f) > 0.05 ? norm(f) : null; };
    const own = flat(s.u), carried = up && flat(up);
    up = own && (!carried || dot(own, carried) > -0.2) ? own : carried || flat([0, 1, 0]) || flat([1, 0, 0]);
    const side = cross(up, s.t), b = len(s.bend) > 1e-6 ? norm(s.bend) : null;
    for (let j = 0; j < n; j++) {
      const a = 2 * Math.PI * (j + 0.5 * (n === 4 ? 1 : 0)) / n;
      let o = add(mul(side, w * Math.sin(a) * (n === 4 ? Math.SQRT2 : 1)), mul(up, h * Math.cos(a) * (n === 4 ? Math.SQRT2 : 1)));
      if (b && s.k > 1.001) { const f = flat(b); if (f) o = add(o, mul(f, dot(o, f) * (s.k - 1))); }        // (a mitred corner keeps its thickness)
      vertices.push(add(s.p, o));
    }
    if (i) for (let j = 0; j < n; j++) { const a = (i - 1) * n + j, a1 = (i - 1) * n + (j + 1) % n; faces.push([a, a1, a1 + n, a + n]); }
  });
  const last = (line.length - 1) * n;
  faces.push(Array.from({ length: n }, (_, j) => n - 1 - j), Array.from({ length: n }, (_, j) => last + j));
  // Which way round the faces go depends on the frame: make sure they look out.
  let six = 0;
  for (const f of faces) for (let k = 1; k + 1 < f.length; k++) six += dot(vertices[f[0]], cross(vertices[f[k]], vertices[f[k + 1]]));
  return { vertices, faces: six < 0 ? faces.map(f => [...f].reverse()) : faces };
}

// ---------------------------------------------------------------- rounded edges

const newell = (v, f) => { const n = [0, 0, 0]; f.forEach((a, k) => { const p = v[a], q = v[f[(k + 1) % f.length]]; n[0] += (p[1] - q[1]) * (p[2] + q[2]); n[1] += (p[2] - q[2]) * (p[0] + q[0]); n[2] += (p[0] - q[0]) * (p[1] + q[1]); }); return len(n) > 1e-14 ? norm(n) : [0, 0, 0]; };

/** The edges that turn more than SHARP_DEG between their two faces, as [a, b] with a < b. */
export function sharpEdges(m, degrees = SHARP_DEG) {
  const { edges } = topology(m), limit = Math.cos(degrees * Math.PI / 180);
  return [...edges.values()].filter(e => e.ok && dot(e.n1, e.n2) < limit).map(e => [e.a, e.b]);
}

function topology(m) {
  // Corners in the same place count as one (imported models often have a corner per face).
  const at = new Map(), weld = m.vertices.map((p, i) => { const k = p.map(v => Math.round(v * 1e5)).join(); if (!at.has(k)) at.set(k, i); return at.get(k); });
  const was = [], faces = m.faces.map(f => { const g = f.map(i => weld[i]).filter((v, k, a) => v !== a[(k + a.length - 1) % a.length]); return g; }).filter((f, i) => f.length >= 3 && new Set(f).size === f.length && was.push(i));
  const normals = faces.map(f => newell(m.vertices, f)), half = new Map(), edges = new Map();
  faces.forEach((f, fi) => f.forEach((a, k) => { const b = f[(k + 1) % f.length], id = `${a}>${b}`; half.set(id, half.has(id) ? { bad: true } : { f: fi, k }); }));
  for (const [id, h] of half) {
    const [a, b] = id.split('>').map(Number), key = a < b ? `${a}|${b}` : `${b}|${a}`;
    if (edges.has(key)) continue;
    const o = half.get(`${b}>${a}`), ok = !!o && !o.bad && !h.bad;
    edges.set(key, { a: Math.min(a, b), b: Math.max(a, b), ok, n1: ok ? normals[h.f] : null, n2: ok ? normals[o.f] : null });
  }
  return { weld, faces, was, normals, half, edges };
}

/**
 * Rounds a mesh's edges off: each one becomes a strip `width` wide on both its faces, in `steps` steps, and corners become a cap.
 * Edges at a hole's border or where more than two faces meet stay sharp; where two would run into each other they get narrower.
 * from: for each new face, the old one it belongs to (a strip's halves go with the faces beside them).
 */
export function roundEdges(m, { width = 0.02, steps = 2, edges = null } = {}) {
  const V = m.vertices, T = topology(m), s = Math.max(1, Math.min(6, Math.round(+steps || 1))), want = Math.max(0, +width || 0);
  const key = (a, b) => (a < b ? `${a}|${b}` : `${b}|${a}`), limit = Math.cos(SHARP_DEG * Math.PI / 180);
  const on = new Set();
  if (edges) for (const [a, b] of edges) { const e = T.edges.get(key(T.weld[a] ?? -1, T.weld[b] ?? -1)); if (e?.ok && dot(e.n1, e.n2) < 0.9999) on.add(key(e.a, e.b)); }
  else for (const [k, e] of T.edges) if (e.ok && dot(e.n1, e.n2) < limit) on.add(k);
  if (!on.size || !(want > 0)) return m;

  // The faces and edges round each corner, in order. A corner on a border has no full round: its edges stay sharp.
  const first = new Map(), touching = new Map();
  T.faces.forEach((f, fi) => f.forEach((v, k) => { if (!first.has(v)) first.set(v, [fi, k]); touching.set(v, (touching.get(v) || 0) + 1); }));
  const fans = new Map();
  for (const [v, [f0, k0]] of first) {
    const fan = [];
    let f = f0, k = k0;
    for (let guard = 0; guard < 500; guard++) {
      const F = T.faces[f], x = F[(k + 1) % F.length], p = F[(k + F.length - 1) % F.length];
      fan.push({ x, f });
      const h = T.half.get(`${v}>${p}`);
      if (!h || h.bad) { fan.length = 0; break; }
      f = h.f; k = h.k;
      if (f === f0) break;
    }
    fans.set(v, fan.length >= 3 && fan.length === touching.get(v) ? fan : null);
  }
  for (const [k, e] of T.edges) if (on.has(k) && (!fans.get(e.a) || !fans.get(e.b))) on.delete(k);
  if (!on.size) return m;

  // Where the faces' corners go, for a strip one metre wide (everything grows evenly with the width).
  const corners = new Map();
  for (const [v, fan] of fans) {
    if (!fan) continue;
    const n = fan.length, B = fan.map(e => on.has(key(v, e.x))), count = B.filter(Boolean).length;
    if (!count) continue;
    const u = fan.map(e => norm(sub(V[e.x], V[v]))), N = fan.map(e => T.normals[e.f]);
    // The corner of the flat stretch from edge i to edge j, w inside both.
    const miter = (i, j) => { const a = cross(N[i], u[i]), b = cross(N[(j + n - 1) % n], mul(u[j], -1)), c = add(a, b); return mul(c, 1 / Math.max(0.15, 1 + dot(a, b))); };
    const slide = (i, near) => Math.min(6, 1 / Math.max(1 / 6, len(cross(u[i], u[near]))));
    const pts = fan.map(() => null), face = fan.map(() => null);       // on the plain edges; on the faces between two rounded ones
    const at = B.map((b, i) => (b ? i : -1)).filter(i => i >= 0);
    at.forEach((i, c) => {
      const j = at[(c + 1) % at.length], gap = (j - i + n) % n || n, inner = Array.from({ length: gap - 1 }, (_, g) => (i + 1 + g) % n);
      const flat = count > 1 && Array.from({ length: gap }, (_, g) => N[(i + g) % n]).every(q => dot(q, N[i]) > 0.9998);
      if (!inner.length || flat) { const p = miter(i, j); for (let g = 0; g < gap; g++) face[(i + g) % n] = p; for (const q of inner) pts[q] = p; return; }
      inner.forEach((q, g) => {
        const near = []; if (g === 0) near.push(slide(q, i)); if (g === inner.length - 1) near.push(slide(q, j));
        pts[q] = mul(u[q], near.length ? near.reduce((a, b) => a + b, 0) / near.length : 1);
      });
    });
    // What each edge loses at this end, for the same one metre.
    const loss = fan.map((e, i) => (B[i] ? Math.max(0, dot(face[i] || pts[(i + 1) % n], u[i]), dot(face[(i + n - 1) % n] || pts[(i + n - 1) % n], u[i])) : Math.max(0, dot(pts[i], u[i]))));
    corners.set(v, { fan, B, u, N, pts, face, count, loss });
  }
  if ([...corners.values()].some(c => c.count === 1 && c.fan.length < 3)) return m;
  const room = new Map();
  for (const [v, c] of corners) {
    let w = want;
    c.fan.forEach((e, i) => { const o = corners.get(e.x), j = o ? o.fan.findIndex(q => q.x === v) : -1, both = c.loss[i] + (o ? o.loss[j] : 0); if (both > 1e-9) w = Math.min(w, 0.96 * len(sub(V[e.x], V[v])) / both); });
    room.set(v, w);
  }

  const out = [], index = new Map(), faces = [], from = [];
  const id = p => { const k = p.map(x => Math.round(x * 1e6)).join(); if (!index.has(k)) { index.set(k, out.length); out.push(p); } return index.get(k); };
  const push = (f, of) => { const g = f.filter((v, k, a) => v !== a[(k + a.length - 1) % a.length]); if (new Set(g).size >= 3) { faces.push(g); from.push(T.was[of]); } };
  // A bow from p to q that leaves both along their faces; c: where those faces would meet.
  const bow = (p, c, q) => {
    const a = sub(c, p), b = sub(q, c), la = len(a), lb = len(b);
    if (la < 1e-9 || lb < 1e-9) return Array.from({ length: s + 1 }, (_, j) => add(p, mul(sub(q, p), j / s)));
    const w = Math.max(0.05, Math.sqrt((1 + Math.max(-1, Math.min(1, dot(a, b) / (la * lb)))) / 2));
    return Array.from({ length: s + 1 }, (_, j) => { const t = j / s, x = (1 - t) * (1 - t), y = 2 * t * (1 - t) * w, z = t * t, d = x + y + z; return add(add(mul(p, x / d), mul(c, y / d)), mul(q, z / d)); });
  };
  const ends = new Map();       // `${v}>${x}`: the strip's points at v, from the face left of v>x to the one right of it
  const between = new Map();    // `${v}:${face}`: extra points in that face's corner
  for (const [v, c] of corners) {
    const n = c.fan.length, w = room.get(v), P = p => add(V[v], mul(p, w)), edgeAt = i => c.face[i] || c.pts[(i + 1) % n], before = i => c.face[(i + n - 1) % n] || c.pts[(i + n - 1) % n];
    c.fan.forEach((e, i) => {
      if (!c.B[i]) return;
      const a = edgeAt(i), b = before(i), mid = c.count === 2 ? 0 : (dot(a, c.u[i]) + dot(b, c.u[i])) / 2;
      ends.set(`${v}>${e.x}`, bow(P(a), P(mul(c.u[i], mid)), P(b)).map(id));
    });
    if (c.count === 1 && n === 3) {        // the strip runs out into the face across
      const i = c.B.indexOf(true), f = c.fan[(i + 1) % n].f;
      between.set(`${v}:${f}`, ends.get(`${v}>${c.fan[i].x}`).slice(1, -1).reverse());
      continue;
    }
    // The cap: once round the corner, over the strips' ends.
    const loop = [], cap = c.fan[0].f;
    c.fan.forEach((e, i) => { if (c.B[i]) loop.push(...[...ends.get(`${v}>${e.x}`)].reverse()); else loop.push(id(P(c.pts[i]))); });
    const ring = loop.filter((q, k, a) => q !== a[(k + a.length - 1) % a.length]);
    if (ring.length < 3 || new Set(ring).size < 3 || (new Set(ring).size < ring.length && c.count === 2)) continue;
    if (s === 1) { push(ring, cap); continue; }
    // A ball that touches the faces: the cap lies on it. Without one that fits, a soft dome.
    const pts = ring.map(q => out[q]), mean = mul(pts.reduce(add, [0, 0, 0]), 1 / pts.length), toV = sub(V[v], mean);
    let centre = null;
    {
      const r = c.fan.map((e, i) => { if (!c.B[i]) return null; const t = Math.acos(Math.max(-1, Math.min(1, dot(c.N[i], c.N[(i + n - 1) % n])))) / 2; return w / Math.max(0.05, Math.tan(t)); }).filter(x => x != null);
      const rad = r.reduce((a, b) => a + b, 0) / r.length, A = [[1e-6, 0, 0], [0, 1e-6, 0], [0, 0, 1e-6]], y = [0, 0, 0];
      for (const q of c.N) for (let i = 0; i < 3; i++) { y[i] -= rad * q[i]; for (let j = 0; j < 3; j++) A[i][j] += q[i] * q[j]; }
      const det = dot(A[0], cross(A[1], A[2]));
      if (Math.abs(det) > 1e-4) {
        const C = i => A.map(row => row[i]), solve = [cross(C(1), C(2)), cross(C(2), C(0)), cross(C(0), C(1))].map(q => dot(q, y) / det), O = add(V[v], solve), d = pts.map(p => len(sub(p, O))), avg = d.reduce((a, b) => a + b, 0) / d.length;
        if (d.every(x => x > 0.75 * avg && x < 1.3 * avg) && len(solve) > 1e-9) centre = { O, avg };
      }
    }
    const top = centre ? add(centre.O, mul(norm(sub(V[v], centre.O)), centre.avg)) : add(mean, mul(toV, 0.36));
    const rings = Math.max(1, Math.round(s / 2));
    let last = ring;
    for (let j = 1; j < rings; j++) {
      const t = j / rings, next = pts.map(p => {
        const q = add(mul(p, 1 - t), mul(top, t));
        if (!centre) return id(add(q, mul(toV, 0.12 * Math.sin(Math.PI * t))));
        const r = len(sub(p, centre.O)) * (1 - t) + centre.avg * t;
        return id(add(centre.O, mul(norm(sub(q, centre.O)), r)));
      });
      last.forEach((a, k) => push([a, last[(k + 1) % last.length], next[(k + 1) % next.length], next[k]], cap));
      last = next;
    }
    const peak = id(top);
    last.forEach((a, k) => push([a, last[(k + 1) % last.length], peak], cap));
  }
  // The faces, with their new corners.
  T.faces.forEach((f, fi) => {
    const g = [];
    f.forEach(v => {
      const c = corners.get(v);
      if (!c) { g.push(id(V[v])); return; }
      const n = c.fan.length, w = room.get(v), i = c.fan.findIndex(e => e.f === fi), P = p => id(add(V[v], mul(p, w)));
      if (c.face[i]) { g.push(P(c.face[i])); return; }
      const next = (i + 1) % n;       // the face lies between edges i (it leaves v by) and i + 1 (it comes in by)
      if (!c.B[next]) g.push(P(c.pts[next]));
      const extra = between.get(`${v}:${fi}`);
      if (extra) g.push(...extra);
      if (!c.B[i]) g.push(P(c.pts[i]));
    });
    push(g, fi);
  });
  // The strips.
  for (const k of on) {
    const [a, b] = k.split('|').map(Number), A = ends.get(`${a}>${b}`), B = ends.get(`${b}>${a}`);
    // A goes from the face left of a>b to the right one; B the other way round.
    const left = T.half.get(`${a}>${b}`).f, right = T.half.get(`${b}>${a}`).f;
    for (let j = 0; j < s; j++) push([B[s - j], A[j], A[j + 1], B[s - j - 1]], 2 * j + 1 <= s ? left : right);
  }
  // Faces that weren't touched keep their corners; nothing else is left over.
  const used = [...new Set(faces.flat())].sort((x, y) => x - y), to = new Map(used.map((q, i) => [q, i]));
  return { vertices: used.map(q => out[q]), faces: faces.map(f => f.map(q => to.get(q))), from };
}
