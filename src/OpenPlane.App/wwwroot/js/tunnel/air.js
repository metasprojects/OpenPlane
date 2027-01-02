// The air round a plane, for the wind tunnel. The space round it is cut into cells; cells inside the plane let nothing through, and the wind finds its way
// round them without piling up anywhere (an ideal, frictionless flow). The wings' lift comes in as the swirl they leave behind: how it spreads over the span
// from the wings' own outlines, how much of it from the builder's lift numbers. Metres, plane's own axes: x right, y up, z forward; the wind blows towards -z.
// No page and no 3D library here: it runs in a worker, and in a test.

const dot = (a, b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2], sub = (a, b) => [a[0] - b[0], a[1] - b[1], a[2] - b[2]], add = (a, b, s = 1) => [a[0] + b[0] * s, a[1] + b[1] * s, a[2] + b[2] * s];
const cross = (a, b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]], len = a => Math.hypot(a[0], a[1], a[2]), lerp = (a, b, t) => [a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t, a[2] + (b[2] - a[2]) * t];
const clamp = (v, a, b) => Math.max(a, Math.min(b, v));

// ---------------------------------------------------------------- the skin: small enough triangles, smooth where it is smooth

/** Triangles with no edge longer than `most`, their corners' normals (sharp edges stay sharp) and which triangle each came from. */
export function skin(corners, most = 0.5, limit = 160000) {
  const out = [], from = [], n = corners.length / 9; let total = n;
  const cut = (a, b, c, i, deep) => {
    const ab = len(sub(a, b)), bc = len(sub(b, c)), ca = len(sub(c, a)), top = Math.max(ab, bc, ca);
    if (top <= most || deep <= 0 || total >= limit) { out.push(...a, ...b, ...c); from.push(i); return; }
    total++;
    if (top === ab) { const m = lerp(a, b, 0.5); cut(a, m, c, i, deep - 1); cut(m, b, c, i, deep - 1); }
    else if (top === bc) { const m = lerp(b, c, 0.5); cut(a, b, m, i, deep - 1); cut(a, m, c, i, deep - 1); }
    else { const m = lerp(c, a, 0.5); cut(a, b, m, i, deep - 1); cut(m, b, c, i, deep - 1); }
  };
  for (let i = 0; i < n; i++) { const k = i * 9; cut([corners[k], corners[k + 1], corners[k + 2]], [corners[k + 3], corners[k + 4], corners[k + 5]], [corners[k + 6], corners[k + 7], corners[k + 8]], i, 8); }
  const at = Float32Array.from(out), N = from.length, face = new Float32Array(N * 3), normal = new Float32Array(N * 9), spots = new Map();
  const key = k => `${Math.round(at[k] * 500)},${Math.round(at[k + 1] * 500)},${Math.round(at[k + 2] * 500)}`;
  for (let i = 0; i < N; i++) {
    const k = i * 9, c = cross([at[k + 3] - at[k], at[k + 4] - at[k + 1], at[k + 5] - at[k + 2]], [at[k + 6] - at[k], at[k + 7] - at[k + 1], at[k + 8] - at[k + 2]]);
    face.set(c, i * 3); for (let j = 0; j < 3; j++) { const s = key(k + j * 3), l = spots.get(s); if (l) l.push(i); else spots.set(s, [i]); }
  }
  for (let i = 0; i < N; i++) {
    const f = [face[i * 3], face[i * 3 + 1], face[i * 3 + 2]], fl = len(f) || 1;
    for (let j = 0; j < 3; j++) {
      const k = i * 9 + j * 3; let x = 0, y = 0, z = 0;
      for (const o of spots.get(key(k))) { const a = face[o * 3], b = face[o * 3 + 1], c = face[o * 3 + 2], l = Math.hypot(a, b, c) || 1; if ((a * f[0] + b * f[1] + c * f[2]) / (l * fl) > 0.72) { x += a; y += b; z += c; } }
      const l = Math.hypot(x, y, z) || 1; normal[k] = x / l; normal[k + 1] = y / l; normal[k + 2] = z / l;
    }
  }
  return { at, normal, from: Int32Array.from(from) };
}

// ---------------------------------------------------------------- the cells

/** The box round the plane, `cells` in all at most, with what is solid. Two rows of nothing outside, so a neighbour always exists. */
export function room(corners, cells = 700000) {
  const lo = [1e9, 1e9, 1e9], hi = [-1e9, -1e9, -1e9]; for (let i = 0; i < corners.length; i++) { const a = i % 3, v = corners[i]; if (v < lo[a]) lo[a] = v; if (v > hi[a]) hi[a] = v; }
  const size = hi.map((v, i) => v - lo[i]), big = Math.max(...size), a = [lo[0] - 0.28 * big, lo[1] - 0.34 * big, lo[2] - 0.75 * big], b = [hi[0] + 0.28 * big, hi[1] + 0.34 * big, hi[2] + 0.35 * big];
  const h = Math.cbrt((b[0] - a[0]) * (b[1] - a[1]) * (b[2] - a[2]) / cells), n = a.map((v, i) => Math.ceil((b[i] - v) / h) + 2), X = n[0], XY = n[0] * n[1], solid = new Uint8Array(XY * n[2]), near = new Map();
  const o = a.map(v => v - h), cell = (v, i) => Math.floor((v - o[i]) / h);
  for (let t = 0; t < corners.length; t += 9) {
    const p = [corners[t], corners[t + 1], corners[t + 2]], e = [corners[t + 3] - p[0], corners[t + 4] - p[1], corners[t + 5] - p[2]], f = [corners[t + 6] - p[0], corners[t + 7] - p[1], corners[t + 8] - p[2]], m = Math.max(1, Math.ceil(Math.max(len(e), len(f), len(sub(e, f))) / (0.45 * h))), turn = cross(e, f), big1 = len(turn), up = turn.map(v => v / (big1 || 1));
    for (let i = 0; i <= m; i++) for (let j = 0; j <= m - i; j++) { const u = i / m, v = j / m, q = [0, 1, 2].map(x => p[x] + e[x] * u + f[x] * v), at = q.map(cell), c = at[0] + X * at[1] + XY * at[2]; solid[c] = 1;
      if (!big1) continue; const out = up.reduce((s, x, y) => s + x * (o[y] + (at[y] + 0.5) * h - q[y]), 0), far = Math.hypot(...q.map((x, y) => o[y] + (at[y] + 0.5) * h - x)), was = near.get(c);
      if (!was) near.set(c, { out, far, up, both: false }); else { if (dot(was.up, up) < -0.2) was.both = true; if (far < was.far) { was.out = out; was.far = far; was.up = up; } }
    }
  }
  // What the outside can't reach is inside.
  const seen = new Uint8Array(solid.length), stack = new Int32Array(solid.length); let top = 0; stack[top++] = 0; seen[0] = 1;
  while (top) {
    const c = stack[--top], i = c % X, j = Math.floor(c / X) % n[1], k = Math.floor(c / XY);
    const go = d => { if (!seen[d] && !solid[d]) { seen[d] = 1; stack[top++] = d; } };
    if (i > 0) go(c - 1); if (i < X - 1) go(c + 1); if (j > 0) go(c - X); if (j < n[1] - 1) go(c + X); if (k > 0) go(c - XY); if (k < n[2] - 1) go(c + XY);
  }
  for (let c = 0; c < solid.length; c++) if (!seen[c]) solid[c] = 1;
  // A cell the skin only grazes is air when its middle lies outside: else every wall stands half a cell too far out. What is
  // thinner than a cell keeps one.
  const step = [1, X, XY];
  for (const [c, s] of near) {
    if (s.both || s.out <= 0) continue; const a = s.up.map(Math.abs), x = a.indexOf(Math.max(...a));
    if (solid[c - Math.sign(s.up[x]) * step[x]]) solid[c] = 0;
  }
  return { h, n, o, solid, lo, hi, X, XY };
}

/** Half as many cells each way: solid where most of its eight are. */
function coarser(r) {
  const n = r.n.map(v => Math.ceil(v / 2) + 1), X = n[0], XY = n[0] * n[1], solid = new Uint8Array(XY * n[2]), sum = new Uint8Array(XY * n[2]);
  for (let k = 0; k < r.n[2]; k++) for (let j = 0; j < r.n[1]; j++) for (let i = 0, c = r.X * j + r.XY * k; i < r.n[0]; i++, c++) if (r.solid[c]) sum[(i >> 1) + X * (j >> 1) + XY * (k >> 1)]++;
  for (let c = 0; c < sum.length; c++) solid[c] = sum[c] >= 4 ? 1 : 0;
  return { h: r.h * 2, n, o: r.o, solid, lo: r.lo, hi: r.hi, X, XY };
}

/** The wind through every cell wall: `wind` everywhere, plus the jumps across the swirl behind the wings. */
function walls(r, wind, sheets) {
  const N = r.solid.length, u = [0, 1, 2].map(a => new Float32Array(N).fill(wind[a])), [nx, ny, nz] = r.n;
  // Wall c of direction a lies between cell c and the one before it. A line from middle to middle that goes through the sheet gets the jump.
  if (sheets) for (const s of sheets) {
    const P = s.from, Q = s.to, i0 = clamp(Math.floor((Math.min(P[0], Q[0]) - r.o[0]) / r.h) - 1, 1, nx - 1), i1 = clamp(Math.ceil((Math.max(P[0], Q[0]) - r.o[0]) / r.h) + 1, 1, nx - 1), j0 = clamp(Math.floor((Math.min(P[1], Q[1]) - r.o[1]) / r.h) - 1, 1, ny - 1), j1 = clamp(Math.ceil((Math.max(P[1], Q[1]) - r.o[1]) / r.h) + 1, 1, ny - 1), dx = Q[0] - P[0], dy = Q[1] - P[1];
    for (let j = j0; j <= j1; j++) for (let i = i0; i <= i1; i++) {
      const x = r.o[0] + (i + 0.5) * r.h, y = r.o[1] + (j + 0.5) * r.h;
      for (const a of [0, 1]) {
        let t, side;
        if (a === 1) { if (Math.abs(dx) < 1e-9) continue; t = (x - P[0]) / dx; if (t < 0 || t >= 1) continue; const at = P[1] + dy * t; if (at < y - r.h || at >= y) continue; side = dx > 0 ? -1 : 1; }
        else { if (Math.abs(dy) < 1e-9) continue; t = (y - P[1]) / dy; if (t < 0 || t >= 1) continue; const at = P[0] + dx * t; if (at < x - r.h || at >= x) continue; side = dy > 0 ? 1 : -1; }
        const end = Math.min(nz - 1, Math.floor((P[2] + (Q[2] - P[2]) * t - r.o[2]) / r.h)), jump = side * s.swirl / r.h;
        for (let k = 0; k <= end; k++) u[a][i + r.X * j + r.XY * k] -= jump;
      }
    }
  }
  const step = [1, r.X, r.XY];
  for (let a = 0; a < 3; a++) { const w = u[a], d = step[a]; for (let c = 0; c < N; c++) if (r.solid[c] || (c >= d && r.solid[c - d])) w[c] = 0; }
  return u;
}

/** Takes out of the wind whatever piles up: the pressure that does it, by sweeping over the cells. */
function settle(r, u, guess, sweeps, over) {
  const [nx, ny, nz] = r.n, { X, XY, solid } = r, N = solid.length, p = guess || new Float32Array(N), pile = new Float32Array(N), share = new Float32Array(N);
  for (let k = 1; k < nz - 1; k++) for (let j = 1; j < ny - 1; j++) for (let i = 1, c = 1 + X * j + XY * k; i < nx - 1; i++, c++) {
    if (solid[c]) { p[c] = 0; continue; }
    pile[c] = (u[0][c + 1] - u[0][c] + u[1][c + X] - u[1][c] + u[2][c + XY] - u[2][c]) * r.h; share[c] = 1 / Math.max(1, 6 - solid[c - 1] - solid[c + 1] - solid[c - X] - solid[c + X] - solid[c - XY] - solid[c + XY]);
  }
  for (let s = 0; s < sweeps; s++) {
    let moved = 0;
    for (let k = 1; k < nz - 1; k++) for (let j = 1; j < ny - 1; j++) for (let i = 1, c = 1 + X * j + XY * k; i < nx - 1; i++, c++) {
      const w = share[c]; if (w === 0) continue;                                   // solid cells keep p = 0 and their neighbours leave them out
      const d = (p[c - 1] + p[c + 1] + p[c - X] + p[c + X] + p[c - XY] + p[c + XY] - pile[c]) * w - p[c]; p[c] += over * d; moved += d < 0 ? -d : d;
    }
    if (moved / N < 2e-6 * r.h) break;
  }
  return p;
}

/** The wind round the plane for one direction (and the wings' swirl), as three numbers per cell wall. */
export function flow(r, wind, sheets) {
  const levels = [r]; while (levels.length < 4 && Math.min(...levels.at(-1).n) > 16) levels.push(coarser(levels.at(-1)));
  let p = null;
  for (let l = levels.length - 1; l >= 0; l--) {
    const g = levels[l], u = walls(g, wind, sheets); let guess = null;
    if (p) { const b = levels[l + 1]; guess = new Float32Array(g.solid.length); for (let k = 0; k < g.n[2]; k++) for (let j = 0; j < g.n[1]; j++) for (let i = 0, c = g.X * j + g.XY * k; i < g.n[0]; i++, c++) guess[c] = spot(p, b, i / 2 - 0.25, j / 2 - 0.25, k / 2 - 0.25); }
    p = settle(g, u, guess, l === 0 ? 46 : l === 1 ? 90 : 260, l === 0 ? 1.72 : 1.82);
    if (l === 0) {
      const d = [1, g.X, g.XY]; for (let a = 0; a < 3; a++) { const w = u[a], s = d[a]; for (let c = s; c < w.length; c++) if (!g.solid[c] && !g.solid[c - s]) w[c] -= (p[c] - p[c - s]) / g.h; }
      return u;
    }
  }
}
function spot(p, g, x, y, z) {
  x = clamp(x, 0, g.n[0] - 1.001); y = clamp(y, 0, g.n[1] - 1.001); z = clamp(z, 0, g.n[2] - 1.001); const i = Math.floor(x), j = Math.floor(y), k = Math.floor(z), a = x - i, b = y - j, e = z - k, c = i + g.X * j + g.XY * k, X = g.X, Z = g.XY;
  return ((p[c] * (1 - a) + p[c + 1] * a) * (1 - b) + (p[c + X] * (1 - a) + p[c + X + 1] * a) * b) * (1 - e) + ((p[c + Z] * (1 - a) + p[c + Z + 1] * a) * (1 - b) + (p[c + Z + X] * (1 - a) + p[c + Z + X + 1] * a) * b) * e;
}

/** The wind (three numbers) at a place, from fields weighed together: [[field, weight], …]. */
export function wind(r, fields, q, out = [0, 0, 0]) {
  const x = (q[0] - r.o[0]) / r.h, y = (q[1] - r.o[1]) / r.h, z = (q[2] - r.o[2]) / r.h; out[0] = out[1] = out[2] = 0;
  for (const [u, w] of fields) { if (!w) continue; out[0] += w * spot(u[0], r, x, y - 0.5, z - 0.5); out[1] += w * spot(u[1], r, x - 0.5, y, z - 0.5); out[2] += w * spot(u[2], r, x - 0.5, y - 0.5, z); }
  return out;
}

// ---------------------------------------------------------------- the wings' swirl

/** What a vortex line from a to b does to the air at q, for a strength of 1. */
function line(q, a, b, core) {
  const r1 = sub(q, a), r2 = sub(q, b), c = cross(r1, r2), l0 = sub(b, a), cc = dot(c, c) + core * core * dot(l0, l0), l1 = len(r1), l2 = len(r2); if (cc < 1e-12 || l1 < 1e-6 || l2 < 1e-6) return [0, 0, 0];
  const k = (dot(l0, r1) / l1 - dot(l0, r2) / l2) / (4 * Math.PI * cc); return [c[0] * k, c[1] * k, c[2] * k];
}
/** The swirl of every strip for a wind of 1 across the wings from this side ([0, 1, 0] from below), and the lift area it makes. */
export function swirl(strips, across) {
  const boxes = []; const far = 400;
  strips.forEach((s, i) => {
    const up0 = cross(sub(s.outer_front, s.inner_back), sub(s.outer_back, s.inner_front)), sign = dot(up0, s.up) < 0 ? -1 : 1, l = len(up0) || 1, up = up0.map(v => v * sign / l), turn = cross(sub(s.outer_front, s.inner_front), [0, 0, 1]);
    // Every strip runs so that a positive swirl lifts towards its own top.
    const flip = dot(turn, up) < 0;
    for (const f of [0, 0.5]) {
      let a = lerp(s.inner_front, s.inner_back, f + 0.125), b = lerp(s.outer_front, s.outer_back, f + 0.125); const c = lerp(lerp(s.inner_front, s.inner_back, f + 0.375), lerp(s.outer_front, s.outer_back, f + 0.375), 0.5); if (flip) [a, b] = [b, a];
      boxes.push({ i, a, b, c, up, wing: s.wing, back: Math.min(s.inner_back[2], s.outer_back[2]), wide: len(sub(a, b)), chord: len(sub(s.inner_front, s.inner_back)) / 2 });
    }
  });
  // What trails off a wing is a sheet, not threads: for another wing behind it every thread is as thick as its strip is wide.
  const n = boxes.length, M = [], y = [];
  for (const p of boxes) {
    const row = new Float64Array(n); for (let j = 0; j < n; j++) { const q = boxes[j], core = q.wing === p.wing || p.c[2] > q.back ? 0.02 * Math.max(0.2, q.chord) : Math.max(q.wide, 0.02 * q.chord), a8 = [q.a[0], q.a[1], q.a[2] - far], b8 = [q.b[0], q.b[1], q.b[2] - far]; const v = add(add(line(p.c, a8, q.a, core), line(p.c, q.a, q.b, core)), line(p.c, q.b, b8, core)); row[j] = dot(v, p.up); }
    M.push(row); y.push(-dot(across, p.up));
  }
  const g = solve(M, y), all = new Float64Array(strips.length); boxes.forEach((q, j) => { all[q.i] += g[j]; });
  let sheets = [], lift = 0;
  strips.forEach((s, i) => {
    const q = boxes.find(b => b.i === i), turn = cross(sub(s.outer_front, s.inner_front), [0, 0, 1]), flip = dot(turn, q.up) < 0, a = flip ? s.outer_back : s.inner_back, b = flip ? s.inner_back : s.outer_back;
    sheets.push({ from: a, to: b, swirl: all[i] }); if (s.flat) lift += 2 * all[i] * Math.abs(s.outer_front[0] - s.inner_front[0]) * Math.sign(q.up[1] || 1);
  });
  return { sheets, lift, each: all };
}
function solve(M, y) {
  const n = y.length, b = Float64Array.from(y);
  for (let c = 0; c < n; c++) {
    let p = c; for (let r = c + 1; r < n; r++) if (Math.abs(M[r][c]) > Math.abs(M[p][c])) p = r; if (Math.abs(M[p][c]) < 1e-9) { M[c][c] = 1; b[c] = 0; continue; }
    if (p !== c) { [M[c], M[p]] = [M[p], M[c]]; [b[c], b[p]] = [b[p], b[c]]; }
    for (let r = c + 1; r < n; r++) { const f = M[r][c] / M[c][c]; if (!f) continue; const a = M[r], d = M[c]; for (let k = c; k < n; k++) a[k] -= f * d[k]; b[r] -= f * b[c]; }
  }
  for (let r = n - 1; r >= 0; r--) { let v = b[r]; for (let k = r + 1; k < n; k++) v -= M[r][k] * b[k]; b[r] = v / M[r][r]; }
  return b;
}

// ---------------------------------------------------------------- what comes out

/** Smoke lines from these places: for each a list of [x, y, z, seconds in a wind of 1 m/s, speed against the wind's, metres since it last touched the plane or -1]. */
export function smoke(r, fields, seeds, { cone = null, steps = 900 } = {}) {
  const v = [0, 0, 0], w = [0, 0, 0], end = r.o[2] + 4 * r.h, all = [], free = [0, 0, 0]; for (const [, k, dir] of fields) if (dir) for (let a = 0; a < 3; a++) free[a] += dir[a] * k;
  const at = (q, out) => { wind(r, fields, q, out); if (cone) { const f = cone(q); for (let a = 0; a < 3; a++) out[a] = free[a] + (out[a] - free[a]) * f; } return out; };
  const near = q => { const i = Math.floor((q[0] - r.o[0]) / r.h), j = Math.floor((q[1] - r.o[1]) / r.h), k = Math.floor((q[2] - r.o[2]) / r.h); if (i < 2 || j < 2 || k < 2 || i > r.n[0] - 3 || j > r.n[1] - 3 || k > r.n[2] - 3) return false; const c = i + r.X * j + r.XY * k; for (const d of [0, 1, -1, r.X, -r.X, r.XY, -r.XY, 2 * r.X, -2 * r.X]) if (r.solid[c + d]) return true; return false; };
  for (const s of seeds) {
    const l = []; let q = [...s], t = 0, off = -1;
    for (let i = 0; i < steps; i++) {
      at(q, v); const sp = len(v); if (near(q)) off = 0; l.push(q[0], q[1], q[2], t, sp, off); if (sp < 0.03 || q[2] <= end) break; let bad = false; for (let a = 0; a < 3; a++) if (q[a] < r.o[a] + 1.5 * r.h || q[a] > r.o[a] + (r.n[a] - 1.5) * r.h) bad = true; if (bad && i > 3) break;
      const ds = 0.7 * r.h, dt = ds / Math.max(0.12, sp); at([q[0] + v[0] * dt / 2, q[1] + v[1] * dt / 2, q[2] + v[2] * dt / 2], w); q = [q[0] + w[0] * dt, q[1] + w[1] * dt, q[2] + w[2] * dt]; t += dt; if (off >= 0) off += ds;
    }
    all.push(Float32Array.from(l));
  }
  return all;
}

/** How hard the air pushes (+) or pulls (-) on the skin, against the wind's own push: one number a corner. Below the speed of sound from the flow, above it from the slope. */
export function pressure(r, fields, skinAt, normal, mach, dir) {
  const n = skinAt.length / 3, out = new Float32Array(n), v = [0, 0, 0], slow = mach < 0.95 ? 1 : mach > 1.1 ? 0 : (1.1 - mach) / 0.15, grow = 1 / Math.sqrt(Math.max(0.16, 1 - mach * mach)), done = new Map();
  for (let i = 0; i < n; i++) {
    const k = i * 3, N = [normal[k], normal[k + 1], normal[k + 2]], key = `${Math.round(skinAt[k] * 200)},${Math.round(skinAt[k + 1] * 200)},${Math.round(skinAt[k + 2] * 200)},${Math.round(N[0] * 6)},${Math.round(N[1] * 6)},${Math.round(N[2] * 6)}`;
    const had = done.get(key); if (had !== undefined) { out[i] = had; continue; }
    let c = 0;
    if (slow > 0) { let s = 0; for (const d of [1.5, 2.1]) { wind(r, fields, [skinAt[k] + N[0] * d * r.h, skinAt[k + 1] + N[1] * d * r.h, skinAt[k + 2] + N[2] * d * r.h], v); s += dot(v, v) / 2; } c += slow * clamp((1 - s) * (mach < 1 ? grow : 2.5), -4, 1.1); }
    if (slow < 1) c += (1 - slow) * slope(-dot(N, dir), Math.max(1.1, mach));
    done.set(key, c); out[i] = c;
  }
  return out;
}
/** Push on a slope faster than sound (Van Dyke's rule for thin and blunt alike); `s` is the sine of how far it leans into the wind. */
export function slope(s, mach) {
  const g = 1.4, B = Math.sqrt(mach * mach - 1), a = Math.asin(clamp(Math.abs(s), 0, 1)), K = Math.max(1e-6, B * a);
  if (s >= 0) return Math.min(1.84, a * a * ((g + 1) / 2 + Math.sqrt(((g + 1) / 2) ** 2 + 4 / (K * K))));
  const least = -2 / (g * mach * mach), x = 1 - (g - 1) / 2 * K; return Math.max(least, x > 0 ? 2 * a * a / (g * K * K) * (x ** (2 * g / (g - 1)) - 1) : least);
}
