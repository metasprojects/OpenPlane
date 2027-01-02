// The engine in 3D, cut open towards the camera, made from where its pieces sit (Core's JetLayout, over /api/engines/design).
// It lies along x: the air comes in at 0. Every piece is a group of its own with userData.part, so that it can be picked and lit up.
import * as T from 'three';

const RAD = Math.PI / 180, ROUND = Math.PI * 2, KEEP_FROM = 22 * RAD, KEEP = 246 * RAD;   // (what is kept of a shell; the rest is open)
const mix = (a, b, t) => a + (b - a) * t;

/** The colour of a temperature: cold blue over white to orange and red. */
export function heatColour(c) {
  const stops = [[0, 0x2f6fd6], [150, 0x57b1e8], [450, 0xe9dcc0], [900, 0xf0a23c], [1400, 0xe8541e], [2000, 0xc21f10]];
  const at = Math.max(0, Math.min(2000, c)), i = Math.max(1, stops.findIndex(s => at <= s[0])), [a, x] = stops[i - 1], [b, y] = stops[i];
  return new T.Color(x).lerp(new T.Color(y), (at - a) / (b - a));
}

/**
 * @param made the answer of /api/engines/design
 * @param o.look 'cut' (open), 'outside' or 'heat'; o.selected: a piece's id; o.burning: afterburner on; o.nozzle: 'round' | 'moving' | 'flat'
 */
export function buildEngine(made, { look = 'cut', selected = null, burning = false } = {}) {
  const sections = made.sections, by = Object.fromEntries(sections.map(s => [s.id, s])), last = sections[sections.length - 1], length = last.to;
  const R = made.numbers.fan_m / 2, k = R / 0.37, big = !made.made.mixed && made.made.fan_stages > 0, turbojet = !by.fan, flat = made.design.nozzle === 'flat';
  const all = new T.Group(), open = look !== 'outside', from = open ? KEEP_FROM : 0, kept = open ? KEEP : ROUND;
  let g = all, turns = 0;       // (turns: how fast the blades made now turn in the running view)
  const mat = (c, m, r, x = {}) => new T.MeshStandardMaterial({ color: c, metalness: m, roughness: r, side: T.DoubleSide, ...x });
  const M = {
    skin: mat(0x9aa0a6, 0.85, 0.38), inside: mat(0x6d7278, 0.8, 0.5), cut: mat(0xe0382c, 0.05, 0.55, { emissive: 0x3a0a06 }), fan: mat(0xc3c9d0, 0.95, 0.26), row: mat(0xaeb6c0, 0.95, 0.27),
    still: mat(0x7e858d, 0.9, 0.4), drum: mat(0x4b5057, 0.85, 0.42), shaft: mat(0xd4d7da, 1, 0.18), shaft2: mat(0xb79a63, 1, 0.26), hot: mat(0xa8703f, 0.85, 0.36, { emissive: 0xff5a14, emissiveIntensity: 0.55 }),
    warm: mat(0x9a7a5c, 0.85, 0.4, { emissive: 0xc83c08, emissiveIntensity: 0.16 }), liner: mat(0xa9794c, 0.75, 0.45, { emissive: 0xff5a10, emissiveIntensity: 0.3 }), pipe: mat(0x8d8479, 0.8, 0.45), petal: mat(0x6e6a67, 0.88, 0.36),
    lit: mat(0x8fc0ff, 0.75, 0.28, { emissive: 0x2b6fd0, emissiveIntensity: 0.55 }),
  };
  const heats = new Map();
  /** A piece's own material: lit when picked, by its heat in the heat view, else what it's made of. */
  const of = (id, plain, t = 1) => {
    if (selected === id && look !== 'heat') return M.lit;
    if (look !== 'heat') return plain;
    const i = sections.findIndex(s => s.id === id), was = i > 0 ? sections[i - 1].out_c : 15, c = Math.round(mix(was, sections[i].out_c, t) / 10) * 10;
    if (!heats.has(c)) { const colour = heatColour(c); heats.set(c, mat(colour, 0.25, 0.55, { emissive: colour, emissiveIntensity: 0.35 })); }
    return heats.get(c);
  };
  const piece = id => { g = new T.Group(); g.userData.part = id; all.add(g); };
  const at = (x, r, p) => new T.Vector3(x, -r * Math.sin(p), r * Math.cos(p));
  const lathe = (pts, m, s = 0, l = ROUND, seg = 80) => {
    const G = new T.LatheGeometry(pts.map(([x, r]) => new T.Vector2(Math.max(r, 0.0005), x)), seg, s, l);
    for (const a of [G.attributes.position, G.attributes.normal]) for (let i = 0; i < a.count; i++) { const X = a.getX(i), Y = a.getY(i); a.setXYZ(i, Y, -X, a.getZ(i)); }
    g.add(new T.Mesh(G, m));
  };
  /** A wall with an inside and an outside, cut open, its cut edge in red. */
  const shell = (outer, inner, mo, mi, s = from, l = kept) => {
    lathe(outer, mo, s, l); lathe(inner, mi, s, l);
    if (l < ROUND) {
      const face = new T.Shape([...outer, ...inner.slice().reverse()].map(([x, r]) => new T.Vector2(x, r)));
      for (const p of [s, s + l]) { const G = new T.ShapeGeometry(face), q = G.attributes.position; for (let i = 0; i < q.count; i++) { const v = at(q.getX(i), q.getY(i), p); q.setXYZ(i, v.x, v.y, v.z); } G.computeVertexNormals(); g.add(new T.Mesh(G, M.cut)); }
    }
    for (const e of [0, -1]) lathe([outer.at(e), inner.at(e)], mo, s, l);
  };
  const wall = (pts, thick, mo, mi, s, l) => shell(pts.map(([x, r]) => [x, r + thick]), pts, mo, mi, s, l);
  /** One row of blades from hub to tip, twisted from a0 to a1 degrees. */
  const blades = (x, r0, r1, chord, a0, a1, n, m, still = false) => {
    if (!(r1 > r0)) return;
    const N = 5, P = [], ring = j => {
      const t = j / N, r = mix(r0, r1, t), a = mix(a0, a1, t) * RAD, c = chord * (1 - 0.12 * t) / 2, h = chord * (0.1 - 0.055 * t);
      return [[-c, 0], [-c * 0.2, h], [c, 0], [-c * 0.2, -h * 0.25]].map(([u, v]) => [u * Math.cos(a) - v * Math.sin(a), r, u * Math.sin(a) + v * Math.cos(a)]);
    };
    for (let j = 0; j < N; j++) { const A = ring(j), B = ring(j + 1); for (let i = 0; i < 4; i++) { const q = (i + 1) % 4; P.push(...A[i], ...A[q], ...B[q], ...A[i], ...B[q], ...B[i]); } }
    const t = ring(N); P.push(...t[0], ...t[1], ...t[2], ...t[0], ...t[2], ...t[3]);
    const G = new T.BufferGeometry(); G.setAttribute('position', new T.Float32BufferAttribute(P, 3)); G.computeVertexNormals();
    const angles = [];
    for (let i = 0; i < n; i++) { const p = i / n * ROUND; if (still && open) { const d = ((p - KEEP_FROM) % ROUND + ROUND) % ROUND; if (d > KEEP - 0.02 || d < 0.02) continue; } angles.push(p + Math.PI / 2); }
    const I = new T.InstancedMesh(G, m, angles.length), X = new T.Matrix4(), Q = new T.Matrix4(); if (!still && turns) I.userData.turns = turns;
    angles.forEach((q, i) => I.setMatrixAt(i, X.makeTranslation(x, 0, 0).multiply(Q.makeRotationX(q)))); g.add(I);
  };
  /** Rows of blades spread over a piece: each turning row with a still one behind it. */
  const rows = (s, id, count, a0, a1, turning, still, few, many) => {
    const long = (s.to - s.from) / count;
    for (let i = 0; i < count; i++) {
      const t = (i + 0.5) / count, x = s.from + long * i, hub = q => mix(s.hub[0], s.hub[1], q), tip = q => mix(s.tip[0], s.tip[1], q), n = Math.round(mix(few, many, count > 1 ? i / (count - 1) : 0));
      const t1 = (i + 0.3) / count, t2 = (i + 0.78) / count;
      blades(x + long * 0.3, hub(t1), tip(t1) * 0.988, long * 0.52, a0, a1, n, of(id, turning, t)); blades(x + long * 0.78, hub(t2), tip(t2) * 0.996, long * 0.34, -a0 * 0.75, -a0 * 0.85, n + 7, of(id, still, t), true);
    }
    lathe([[s.from, s.hub[0]], [s.to, s.hub[1]]], M.drum);
  };

  const comp = by.compressor, burn = by.burner, turb = by.turbine, wet = by.afterburner, noz = by.nozzle, pipe = by.pipe, thin = 0.012 * k;
  // ---- The outside
  piece('case');
  const caseTo = big ? by.fan.to + (by.fan.to - by.fan.from) * 0.9 : noz.from, caseR = R + 0.012 * k, core = [];
  for (const s of [comp, burn, turb]) core.push([s.from + (s === comp ? 0 : 0.002), s.tip[0] + thin * 0.6]);
  core.push([turb.to, turb.tip[1] + thin * 0.6]);
  if (big) {
    wall([[-0.05 * k, caseR * 1.01], [0.04 * k, caseR], [caseTo, caseR * 0.985]], 0.045 * k, M.skin, M.inside);
    // the smooth cover of the core behind the fan
    const cover = [[comp.from - 0.01 * k, comp.tip[0] * 1.05], [mix(comp.from, comp.to, 0.4), Math.max(comp.tip[0] * 1.22, burn.tip[0] * 1.2)], [burn.to, Math.max(burn.tip[1], turb.tip[0]) * 1.2], [turb.to, turb.tip[1] * 1.1], [noz.to, noz.tip[1] * 1.03]];
    wall(cover, thin, M.skin, M.inside);
  } else wall([[-0.02 * k, caseR * 0.985], [0.1 * k, caseR], [caseTo, caseR]], 0.02 * k, M.skin, M.inside);
  for (const x of big ? [0.03 * k, caseTo * 0.97] : [0.05 * k, comp.from + 0.01 * k, burn.from, turb.to, noz.from - 0.02 * k]) { const r = caseR + (big ? 0.045 : 0.02) * k; lathe([[x - thin, r], [x - thin, r + thin], [x + thin, r + thin], [x + thin, r]], M.inside, from, kept); }
  // ---- Fan with its nose cone (a turbojet's cone sits on the compressor)
  const front = by.fan || comp; piece(front.id);
  const h0 = front.hub[0], cone = h0 * (big ? 1.5 : 1.9);
  lathe([[front.from - cone * 0.55, 0], [front.from - cone * 0.45, h0 * 0.32], [front.from - cone * 0.2, h0 * 0.68], [front.from + 0.01 * k, h0]], of(front.id, M.fan, 0));
  turns = 1; if (by.fan) rows(by.fan, 'fan', by.fan.stages, 28, 58, M.fan, M.still, big ? 20 : 24, big ? 24 : 40);
  turns = 1.4; piece('compressor'); rows(comp, 'compressor', comp.stages, 30, 52, M.row, M.still, 38, 84);
  // ---- The wall around the core, and the shafts
  if (!turbojet) { piece('case'); wall(core, thin, M.skin, M.inside, open ? KEEP_FROM + 0.05 : 0, open ? KEEP - 0.1 : ROUND); }
  piece('shafts');
  lathe([[front.from + 0.1 * k, comp.hub[0] * 0.24], [turb.to, comp.hub[0] * 0.24]], M.shaft); if (by.fan) lathe([[comp.to * 0.98, comp.hub[0] * 0.42], [turb.from + (turb.to - turb.from) * 0.3, comp.hub[0] * 0.42]], M.shaft2);
  // ---- Burner: a ring-shaped can with fuel nozzles and fire in it
  piece('burner');
  const b0 = burn.from + (burn.to - burn.from) * 0.1, b1 = burn.to, bl = b1 - b0, high = burn.tip[0] - burn.hub[0], s1 = open ? KEEP_FROM + 0.12 : 0, l1 = open ? KEEP - 0.24 : ROUND, liner = of('burner', M.liner, 1);
  wall([[b0, burn.tip[0] - high * 0.22], [b0 + bl * 0.25, burn.tip[0] - high * 0.1], [b0 + bl * 0.75, burn.tip[0] - high * 0.1], [b1, turb.tip[0]]], thin * 0.6, liner, liner, s1, l1);
  wall([[b0, burn.hub[0] + high * 0.22], [b0 + bl * 0.25, burn.hub[0] + high * 0.1], [b0 + bl * 0.75, burn.hub[0] + high * 0.1], [b1, turb.hub[0]]], thin * 0.6, liner, liner, s1, l1);
  const mid = (burn.tip[0] + burn.hub[0]) / 2, fire = (c, o) => new T.MeshBasicMaterial({ color: c, transparent: true, opacity: o, blending: T.AdditiveBlending, depthWrite: false, side: T.DoubleSide });
  lathe([[b0 + bl * 0.08, mid], [b0 + bl * 0.3, mid + high * 0.26], [b0 + bl * 0.7, mid + high * 0.26], [b1 - bl * 0.02, mid + high * 0.08], [b1 - bl * 0.02, mid - high * 0.08], [b0 + bl * 0.7, mid - high * 0.26], [b0 + bl * 0.3, mid - high * 0.26], [b0 + bl * 0.08, mid]], fire(0xff7a22, 0.22));
  lathe([[b0 + bl * 0.12, mid], [b0 + bl * 0.4, mid + high * 0.1], [b0 + bl * 0.8, mid + high * 0.06], [b1 - bl * 0.04, mid]], fire(0xffd08a, 0.22));
  for (let i = 0, n = Math.max(10, Math.round(mid * ROUND / (high * 1.1))); i < n; i++) { const c = new T.Mesh(new T.CylinderGeometry(high * 0.1, high * 0.13, bl * 0.18, 10), M.shaft); c.rotation.z = Math.PI / 2; c.position.copy(at(b0, mid, i / n * ROUND)); g.add(c); }
  // ---- Turbine, and the cone behind it
  turns = 1.4; piece('turbine'); rows(turb, 'turbine', turb.stages, -20, -50, M.hot, M.warm, 58, 46);
  const tail = (wet || pipe), cl = Math.min((tail.to - tail.from) * (wet ? 0.35 : 0.95), turb.hub[1] * 2.2);
  lathe([[turb.to, turb.hub[1]], [turb.to + cl * 0.35, turb.hub[1] * 0.88], [turb.to + cl * 0.75, turb.hub[1] * 0.5], [turb.to + cl * 0.97, turb.hub[1] * 0.12], [turb.to + cl, 0]], of('turbine', M.warm, 1));
  turns = 0;
  // ---- Afterburner: ribbed pipe, two rings that hold the flame, fuel arms
  if (wet) {
    piece('afterburner'); const a = turb.to + 0.02 * k, b = wet.to, r = wet.tip[0] * 0.95, ribs = [], m = of('afterburner', M.pipe, 1);
    for (let i = 0; i <= 80; i++) ribs.push([mix(a, b, i / 80), r + 0.005 * k * Math.sin(i * 1.6)]);
    wall(ribs, thin * 0.6, m, m, open ? KEEP_FROM + 0.09 : 0, open ? KEEP - 0.18 : ROUND);
    const x = mix(wet.from, wet.to, 0.32);
    for (const q of [0.36, 0.66]) { const t = new T.Mesh(new T.TorusGeometry(r * q, 0.011 * k, 10, 72), of('afterburner', M.warm, 0.2)); t.rotation.y = Math.PI / 2; t.position.x = x; g.add(t); }
    blades(x, r * 0.16, r * 0.95, 0.03 * k, 0, 0, 12, of('afterburner', M.warm, 0.2));
  } else if (!big) { piece('pipe'); const m = of('pipe', M.pipe, 1); wall([[pipe.from, pipe.tip[0]], [pipe.to, pipe.tip[1]]], thin * 0.7, m, m, open ? KEEP_FROM + 0.09 : 0, open ? KEEP - 0.18 : ROUND); }
  // ---- Nozzle: petals; a flat one is a box that narrows
  piece('nozzle');
  const petal = of('nozzle', M.petal, 0.3), warm = of('nozzle', M.warm, 0.6), n0 = noz.from, n1 = noz.to, nl = n1 - n0, r0 = noz.tip[0] * 0.97, throat = Math.min(noz.tip[1] * (burning ? 1.25 : 1), r0 * 0.96), out = wet ? Math.min(throat * 1.16, r0) : throat;
  if (flat) {
    const steps = [[0, r0, r0], [0.35, r0 * 1.02, r0 * 0.72], [0.7, r0 * 1.06, throat * 0.55], [1, r0 * 1.06, throat * 0.62]], P = [], I = [], N = 48;
    const p = 6; steps.forEach(([t, w, h], j) => { const e = j === 0 ? 2 : p; for (let i = 0; i < N; i++) { const a = i / N * ROUND, c = Math.cos(a), s = Math.sin(a), q = (Math.abs(c) ** e + Math.abs(s) ** e) ** (-1 / e); P.push(n0 + nl * t, s * q * h, c * q * w); } });
    for (let j = 0; j < steps.length - 1; j++) for (let i = 0; i < N; i++) { const a = j * N + i, b = j * N + (i + 1) % N; I.push(a, b, a + N, b, b + N, a + N); }
    const G = new T.BufferGeometry(); G.setAttribute('position', new T.Float32BufferAttribute(P, 3)); G.setIndex(I); G.computeVertexNormals(); g.add(new T.Mesh(G, petal));
  } else if (big) wall([[n0, noz.tip[0]], [n1, noz.tip[1]]], thin * 0.7, petal, warm);
  else for (let i = 0; i < 16; i++) {
    const l = ROUND / 16 - 0.035, s = i / 16 * ROUND, m = ((s + l / 2 - KEEP_FROM) % ROUND + ROUND) % ROUND; if (open && m > KEEP) continue;
    lathe([[n0, caseR + 0.015 * k], [n0 + nl * 0.3, caseR * 0.985], [n0 + nl * 0.65, mix(out, caseR, 0.55)], [n1, out + thin]], petal, s, l, 6); lathe([[n0, r0], [n0 + nl * 0.45, throat], [n1, out]], warm, s, l, 6); lathe([[n1, out + thin], [n1, out]], petal, s, l, 6);
  }
  all.userData = { length, radius: caseR + (big ? 0.045 : 0.02) * k };
  return all;
}

/** Where a piece's name points to: a place on it that can be seen. */
export function anchor(made, id) {
  const s = made.sections.find(x => x.id === id); if (!s) return null;
  const r = (s.tip[0] + s.tip[1]) / 2, a = -52 * RAD;
  return new T.Vector3((s.from + s.to) / 2, -r * 0.86 * Math.sin(a), r * 0.86 * Math.cos(a));
}

/** Frees what an engine's group holds on the graphics card. */
export function dropEngine(group) {
  const seen = new Set();
  group.traverse(o => { o.geometry?.dispose(); for (const m of [].concat(o.material || [])) if (!seen.has(m)) { seen.add(m); m.dispose(); } });
}
