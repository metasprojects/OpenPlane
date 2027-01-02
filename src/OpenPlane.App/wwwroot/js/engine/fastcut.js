// Ramjets and rocket engines in 3D, made from their design (/api/engines/fast). They lie along x, the front at x = 0. Every piece is a group with userData.part.
import * as T from 'three';

const TAU = Math.PI * 2, mat = (c, m, r, x = {}) => new T.MeshStandardMaterial({ color: c, metalness: m, roughness: r, side: T.DoubleSide, ...x });
const places = new WeakMap();
export function fastAnchor(made, id) { const p = places.get(made)?.[id]; return p ? new T.Vector3(...p) : null; }
export const fastParts = made => made.ram_design ? ['mouth', 'burner', 'throat'] : ['pumps', 'chamber', 'bell'];

/** @param o.look 'cut' | 'outside'; o.selected a part; o.burning: glowing gas inside */
export function buildFast(made, { look = 'cut', selected = null, burning = false } = {}) {
  const all = new T.Group(), open = look !== 'outside', where = {}; let g = all;
  const M = {
    skin: mat(0x9aa0a6, 0.85, 0.36), inside: mat(0x54585e, 0.75, 0.5), cone: mat(0xc3c9d0, 0.95, 0.24), hot: mat(0x8a6a55, 0.8, 0.45), dark: mat(0x3a3e43, 0.8, 0.45), copper: mat(0xc77b3b, 0.95, 0.3), pipe: mat(0xb8bec4, 0.95, 0.25), pump: mat(0x7f97b2, 0.8, 0.35), wheel: mat(0xd4d7da, 1, 0.2),
    fire: mat(0xff9a4a, 0, 0.6, { emissive: 0xff5a14, emissiveIntensity: 1.1, transparent: true, opacity: 0.55, depthWrite: false }), lit: mat(0x8fc0ff, 0.75, 0.28, { emissive: 0x2b6fd0, emissiveIntensity: 0.55 }),
  };
  const of = (id, m) => selected === id ? M.lit : m, piece = (id, at) => { g = new T.Group(); g.userData.part = id; all.add(g); where[id] = at; };
  const put = (G, m, x = 0, y = 0, z = 0) => { const o = new T.Mesh(G, m); o.position.set(x, y, z); g.add(o); return o; };
  // The near upper quarter is left out when it is cut open.
  const CUT = open ? [Math.PI * 0.5, TAU * 0.7] : [0, TAU];
  const lathe = (pts, m, cut = true) => { const G = new T.LatheGeometry(pts.map(([x, r]) => new T.Vector2(Math.max(r, 5e-4), x)), 72, ...(cut ? CUT : [0, TAU])); G.rotateZ(-Math.PI / 2); return put(G, m); };
  /** A wall with a thickness: the outside line, then back along the inside. */
  const wall = (out, thick, m) => lathe([...out, ...[...out].reverse().map(([x, r]) => [x, r - thick]), out[0]], m);
  const pipe = (pts, r, m) => put(new T.TubeGeometry(new T.CatmullRomCurve3(pts.map(p => new T.Vector3(...p))), 40, r, 10), m);

  if (made.ram_design) {
    const d = made.ram_design, { width_m: W, length_m: L } = made.numbers, R = W / 2, r = d.mouth_m / 2, w = R * 0.045, throat = r * (d.best_mach > 3 ? 0.62 : d.best_mach > 2 ? 0.72 : 0.84), a = L * 0.36, b = L * 0.8;
    const curve = (x0, r0, x1, r1, n = 10) => Array.from({ length: n + 1 }, (_, i) => { const t = i / n, s = t * t * (3 - 2 * t); return [x0 + (x1 - x0) * t, r0 + (r1 - r0) * s]; });
    piece('mouth', [a * 0.35, r * 0.96, 0]);
    wall([[0, r + w * 0.25], ...curve(w, r + w, a, R)], w, of('mouth', M.skin));
    if (d.cone) {
      const back = a * 0.92; lathe([[-r * 0.85, 0], [r * 0.25, r * 0.46], [a * 0.42, r * 0.52], [back * 0.8, r * 0.3], [back, 0]], of('mouth', M.cone), false);
      for (let i = 0; i < 4; i++) { const f = (i + 0.5) / 4 * TAU, o = put(new T.BoxGeometry(a * 0.2, r * 0.62, r * 0.05), of('mouth', M.inside), a * 0.55, Math.cos(f) * r * 0.74, Math.sin(f) * r * 0.74); o.rotation.x = f; }
    }
    piece('burner', [(a + b) / 2, R, 0]);
    wall([[a, R], [b, R]], w, of('burner', M.hot));
    // Rings behind which the flame holds, and the pipes that spray the fuel.
    for (const k of [0.36, 0.68]) lathe([[a * 1.16, R * k], [a * 1.28, R * (k + 0.06)], [a * 1.28, R * (k + 0.04)], [a * 1.18, R * k], [a * 1.28, R * (k - 0.04)], [a * 1.28, R * (k - 0.06)], [a * 1.16, R * k]], of('burner', M.dark), false);
    for (let i = 0; i < 8; i++) { const f = i / 8 * TAU, o = put(new T.CylinderGeometry(R * 0.014, R * 0.014, R * 0.9, 8), of('burner', M.copper), a * 1.1, Math.cos(f) * R * 0.47, Math.sin(f) * R * 0.47); o.rotation.x = f; }
    if (open || burning) lathe([[a * 1.3, 0], [a * 1.34, R * 0.5], [a * 1.7, R * 0.82], [b, R * 0.84], [b + (L - b) * 0.5, throat * 0.86], [L, throat * 0.98], [L, 0]], M.fire, false);
    piece('throat', [b + (L - b) * 0.45, (R + throat) / 2, 0]);
    wall([...curve(b, R, b + (L - b) * 0.55, throat + w, 12), ...curve(b + (L - b) * 0.55, throat + w, L, throat * 1.16 + w, 8).slice(1)], w, of('throat', M.dark));
    all.userData.length = L; all.userData.radius = R; where.shift = 0;
  } else {
    const d = made.rocket_design, n = d.chambers, r = d.throat_m / 2, end = r * Math.sqrt(d.bell), cr = r * 1.9, w = Math.max(0.004, r * 0.12), pumpL = Math.max(0.16, r * 3.2), cl = r * 5, bl = Math.max(r * 2.5, (end - r) / Math.tan(0.26) * 0.8), x0 = pumpL, L = x0 + cl + bl;
    const ring = n === 1 ? 0 : (end * 1.06) / Math.sin(Math.PI / n), spots = Array.from({ length: n }, (_, i) => { const f = (i + 0.5) / n * TAU; return [Math.cos(f) * ring, Math.sin(f) * ring]; }); const R = ring + Math.max(end, cr);
    const at = (o, [y, z]) => { o.position.y += y; o.position.z += z; return o; };
    piece('chamber', [x0 + cl * 0.42, ring + cr, 0]);
    for (const s of spots) {
      at(wall([[x0, cr * 0.7], [x0 + cl * 0.08, cr], [x0 + cl * 0.62, cr], [x0 + cl * 0.86, r * 1.2], [x0 + cl, r + w]], w, of('chamber', M.copper)), s);
      at(lathe([[x0 - w * 3, 0], [x0 - w * 3, cr * 0.95], [x0 + w, cr * 0.95], [x0 + w, 0]], of('chamber', M.skin), false), s);
      if (open || burning) at(lathe([[x0 + cl * 0.1, 0], [x0 + cl * 0.14, cr * 0.7], [x0 + cl * 0.6, cr * 0.8], [x0 + cl * 0.98, r * 0.9], [x0 + cl + bl * 0.4, r * 1.4], [x0 + cl + bl * 0.5, 0]], M.fire, false), s);
    }
    // The bell: steep behind the throat, nearly straight at its end; thin tubes run down it, the fuel in them keeps it cool.
    piece('bell', [x0 + cl + bl * 0.62, ring + r + (end - r) * 0.82, 0]);
    const bell = t => r + (end - r) * (1 - (1 - t) ** 1.75), pts = Array.from({ length: 21 }, (_, i) => [x0 + cl + bl * i / 20, bell(i / 20) + w]);
    for (const s of spots) {
      at(wall(pts, w, of('bell', M.dark)), s);
      for (const t of [0.35, 0.68, 0.99]) at(lathe([[x0 + cl + bl * t - w, bell(t) + w], [x0 + cl + bl * t - w, bell(t) + w * 2.2], [x0 + cl + bl * t + w, bell(t) + w * 2.2], [x0 + cl + bl * t + w, bell(t) + w]], of('bell', M.skin)), s);
    }
    piece('pumps', [pumpL * 0.35, Math.max(cr, r * 2.2), 0]); const P = of('pumps', M.pump), big = Math.max(cr * 0.75, 0.05);
    lathe([[0, 0], [0, big * 0.55], [pumpL * 0.12, big], [pumpL * 0.3, big], [pumpL * 0.36, big * 0.45], [pumpL * 0.52, big * 0.45], [pumpL * 0.58, big * 0.85], [pumpL * 0.74, big * 0.85], [pumpL * 0.8, big * 0.3], [pumpL * 0.8, 0]], P, open);
    const wheel = lathe([[pumpL * 0.15, 0], [pumpL * 0.15, big * 0.85], [pumpL * 0.2, big * 0.85], [pumpL * 0.27, big * 0.2], [pumpL * 0.6, big * 0.2], [pumpL * 0.62, big * 0.7], [pumpL * 0.68, big * 0.7], [pumpL * 0.7, 0]], of('pumps', M.wheel), false); wheel.userData.turns = 6;
    for (const [i, s] of spots.entries()) for (const k of [-1, 1]) {
      const f = Math.atan2(s[1], s[0]) + k * 0.9, y = Math.cos(f), z = Math.sin(f);
      pipe([[pumpL * (k > 0 ? 0.22 : 0.66), y * big * 0.8, z * big * 0.8], [pumpL * 0.5, y * big * 1.7, z * big * 1.7], [x0 + cl * (k > 0 ? 0.02 : 0.3), s[0] + y * cr * 1.5, s[1] + z * cr * 1.5], k > 0 ? [x0 - w, s[0] + y * cr * 0.5, s[1] + z * cr * 0.5] : [x0 + cl + bl * 0.6, s[0] + y * (bell(0.6) + w * 2), s[1] + z * (bell(0.6) + w * 2)]], Math.max(0.006, r * 0.2), of('pumps', i % 2 ? M.pipe : M.copper));
    }
    all.userData.length = L; all.userData.radius = Math.max(R, big * 1.7);
  }
  places.set(made, where); return all;
}
