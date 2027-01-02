// Engines with a propeller in 3D: pistons that move, or a turbine behind a gearbox, or an electric motor, made from their design (/api/engines/prop).
// Like the jets they lie along x: the propeller turns at the front, just behind x = 0. Every piece is a group with userData.part.
import * as T from 'three';
import { buildEngine } from './cutaway.js';

const TAU = Math.PI * 2;
const mat = (c, m, r, x = {}) => new T.MeshStandardMaterial({ color: c, metalness: m, roughness: r, side: T.DoubleSide, ...x });

/** Where the pieces with a name are, for the lines to their labels: [x, y, z] in the engine. */
const places = new WeakMap();
export function propAnchor(made, id) { const p = places.get(made)?.[id]; return p ? new T.Vector3(...p) : null; }

/** The parts an engine of this kind has, front to back. */
export function propParts(d) {
  return d.kind === 'turboprop' ? ['propeller', 'gear', 'air', 'heat'] : d.kind === 'electric' ? ['propeller', 'motor'] : ['propeller', 'cylinders', 'squeeze', ...(d.blower === 'none' ? [] : ['blower'])];
}

/** @param o.look 'cut' | 'outside'; o.selected a part; o.whole: the propeller in full (else only its roots, so the engine fills the view) */
export function buildProp(made, { look = 'cut', selected = null, whole = false } = {}) {
  const d = made.design, all = new T.Group(), open = look !== 'outside', where = {}; let g = all;
  const M = {
    metal: mat(0x9aa0a6, 0.85, 0.38), dark: mat(0x3f444a, 0.8, 0.45), black: mat(0x23262a, 0.4, 0.6), fin: mat(0x8b9096, 0.8, 0.42), piston: mat(0xd9dde1, 0.95, 0.2), rod: mat(0xb79a63, 1, 0.28), crank: mat(0xd4d7da, 1, 0.18),
    pipe: mat(0x9c6b46, 0.8, 0.42), blower: mat(0x7f97b2, 0.8, 0.35), wheel: mat(0xc3c9d0, 0.95, 0.25), blade: mat(0x2b2e33, 0.35, 0.5), tip: mat(0xe3b323, 0.1, 0.6), copper: mat(0xc77b3b, 0.95, 0.3), fire: mat(0xff9a4a, 0, 0.6, { emissive: 0xff5a14, emissiveIntensity: 1.1 }),
    lit: mat(0x8fc0ff, 0.75, 0.28, { emissive: 0x2b6fd0, emissiveIntensity: 0.55 }),
  };
  const of = (id, m) => selected === id ? M.lit : m;
  const piece = (id, at) => { g = new T.Group(); g.userData.part = id; all.add(g); if (at) where[id] = at; return g; };
  const put = (G, m, x = 0, y = 0, z = 0, into = g) => { const o = new T.Mesh(G, m); o.position.set(x, y, z); into.add(o); return o; };
  /** A round piece about the x axis: points [x, r]. */
  const lathe = (pts, m, start = 0, length = TAU, into = g) => { const G = new T.LatheGeometry(pts.map(([x, r]) => new T.Vector2(Math.max(r, 5e-4), x)), 56, start, length); G.rotateZ(-Math.PI / 2); return put(G, m, 0, 0, 0, into); };

  let front = 0, tail = 0, radius = 0.2, move = null;
  const bladeCount = d.blades, R = d.prop_m / 2, hub = Math.max(0.05, Math.min(0.22, R * 0.11)), nose = hub * 2.3;
  const turnRatio = d.kind === 'piston' ? Math.max(0.2, made.made.gear) : 1;

  if (d.kind === 'piston') {
    const n = d.cylinders, b = d.bore_m, s = d.stroke_m, air = !made.made.liquid, throwR = s / 2, rodL = s * 1.75, rowsRadial = n <= 9 ? 1 : n <= 18 ? 2 : 4;
    const banks = d.layout === 'v' ? [-Math.PI / 6, Math.PI / 6] : d.layout === 'flat' ? [-Math.PI / 2, Math.PI / 2] : d.layout === 'line' ? [0] : null;
    const pitch = b + (air ? 0.045 : 0.035), start = nose + (d.layout === 'radial' ? 0.32 : 0.22) + b / 2, list = [];
    if (banks) for (let k = 0; k < n / banks.length; k++) banks.forEach((phi, j) => list.push({ x: start + k * pitch + (j ? 0.02 : 0), phi, crank: (k % 3) * TAU / 3 + (k % 2) * Math.PI, bank: j }));
    else { const each = n / rowsRadial; for (let q = 0; q < rowsRadial; q++) for (let k = 0; k < each; k++) list.push({ x: start + q * (b + 0.09), phi: k / each * TAU + (q % 2) * Math.PI / each, crank: (q % 2) * Math.PI, bank: q }); }
    const end = Math.max(...list.map(c => c.x)) + b / 2 + 0.05, low = throwR + rodL - s * 0.62, high = throwR + rodL + b * 0.42, top = high + b * 0.55, caseR = throwR + b * 0.35;
    radius = d.layout === 'radial' || d.layout === 'flat' ? top : top * 0.95; tail = end;

    // The crankcase, open towards the camera, and the crankshaft with its throws.
    piece('cylinders', [list[0].x, Math.cos(list[0].phi) * top, 0]);
    const caseOf = d.layout === 'radial' ? low * 1.0 : caseR; lathe([[start - b / 2 - 0.05, caseOf * 0.7], [start - b / 2, caseOf], [end - 0.03, caseOf], [end, caseOf * 0.75]], of('cylinders', M.dark), open ? Math.PI * 0.62 : 0, open ? Math.PI * 1.2 : TAU);
    const shaft = new T.Group(); g.add(shaft); shaft.add(Object.assign(new T.Mesh(new T.CylinderGeometry(b * 0.17, b * 0.17, end - nose, 24).rotateZ(Math.PI / 2), M.crank), {})); shaft.children[0].position.x = (end + nose) / 2;
    const throws = []; for (const c of list) if (!throws.some(t => Math.abs(t.x - c.x) < 0.03)) throws.push(c);
    if (open) for (const t of throws) { const w = new T.Group(); w.position.x = t.x; w.userData.crank = t.crank; shaft.add(w); put(new T.CylinderGeometry(b * 0.15, b * 0.15, pitch * 0.5, 18).rotateZ(Math.PI / 2), M.crank, 0, throwR, 0, w); for (const e of [-1, 1]) put(new T.BoxGeometry(pitch * 0.1, throwR + b * 0.42, b * 0.36), M.crank, e * pitch * 0.27, throwR * 0.38, 0, w); w.rotation.x = t.crank; }

    const moving = [];
    const barrel = (a, z, m, r0, r1, from, turn) => { const G = new T.CylinderGeometry(r1, r0, z - a, 40, 1, true, from, turn); return { G, m, y: (a + z) / 2 }; };
    for (const c of list) {
      const at = new T.Group(); at.position.x = c.x; at.rotation.x = c.phi; g.add(at);
      // In the cylinder's own frame y runs outwards. The opening looks forward on a radial, else sideways to the camera.
      const cut = open && (d.layout === 'radial' ? c.bank === 0 : true), mid = d.layout === 'radial' ? -Math.PI / 2 : c.phi > 1 ? Math.PI : 0, gap = 1.9, from = cut ? mid + gap / 2 : 0, turn = cut ? TAU - gap : TAU;
      for (const w of [barrel(low, high, of('cylinders', M.metal), b / 2 + 0.004, b / 2 + 0.004, from, turn), ...(air ? [] : [barrel(low + s * 0.3, high, of('cylinders', M.dark), b / 2 + 0.02, b / 2 + 0.02, from, turn)])]) put(w.G, w.m, 0, w.y, 0, at);
      if (air) { const G = new T.RingGeometry(b / 2 + 0.003, b * 0.5 + 0.024 + b * 0.06, 36, 1, 0, TAU), rows = Math.max(5, Math.round((high - low) / 0.012)), I = new T.InstancedMesh(G, of('cylinders', M.fin), rows), q = new T.Matrix4(), e = new T.Euler(Math.PI / 2, 0, 0); if (!cut) for (let i = 0; i < rows; i++) I.setMatrixAt(i, q.makeRotationFromEuler(e).setPosition(0, low + (high - low) * (i + 0.5) / rows, 0)); else { I.geometry = new T.RingGeometry(b / 2 + 0.003, b * 0.56 + 0.024, 36, 1, mid + gap / 2 - Math.PI / 2, TAU - gap); for (let i = 0; i < rows; i++) I.setMatrixAt(i, q.makeRotationFromEuler(e).setPosition(0, low + (high - low) * (i + 0.5) / rows, 0)); } at.add(I); }
      // The head with its valves' covers, and a glow where the fuel burns.
      put(new T.CylinderGeometry(b * 0.5, b * 0.58, b * 0.34, 32), of('squeeze', M.metal), 0, high + b * 0.17, 0, at);
      for (const e of [-1, 1]) put(new T.CylinderGeometry(b * 0.15, b * 0.15, b * 0.3, 16).rotateX(Math.PI / 2), of('squeeze', M.dark), e * b * 0.27, high + b * 0.42, 0, at);
      const fire = put(new T.CylinderGeometry(b * 0.47, b * 0.47, 1, 28), M.fire, 0, 0, 0, at); fire.visible = false;
      const crown = put(new T.CylinderGeometry(b * 0.488, b * 0.488, b * 0.52, 32), M.piston, 0, 0, 0, at), rod = put(new T.BoxGeometry(b * 0.16, rodL, b * 0.26), M.rod, 0, 0, 0, at);
      if (!open) { fire.scale.setScalar(1e-3); }
      moving.push({ c, crown, rod, fire });
    }
    if (d.layout !== 'radial') { const n2 = n / banks.length; banks.forEach((phi, j) => { const y = Math.cos(phi) * (high + b * 0.72), z = Math.sin(phi) * (high + b * 0.72); if (!air) { const o = put(new T.CapsuleGeometry(b * 0.3, pitch * n2 - b * 0.4, 8, 20).rotateZ(Math.PI / 2), of('squeeze', M.black), start + (n2 - 1) * pitch / 2, y, z); o.scale.set(1, 0.8, 1); } }); }
    // The exhaust stubs of a V, the ring of a radial.
    if (d.layout === 'radial') put(new T.TorusGeometry(top * 0.78, 0.035, 12, 60).rotateY(Math.PI / 2), M.pipe, end + 0.03, 0, 0);
    else for (const c of list) { const o = put(new T.CylinderGeometry(b * 0.16, b * 0.13, b * 0.9, 14), M.pipe, c.x + b * 0.12, Math.cos(c.phi) * (high + b * 0.16) , Math.sin(c.phi) * (high + b * 0.16) + (Math.sign(c.phi) || 1) * b * 0.72); o.rotation.set((Math.sign(c.phi) || 1) * 1.35, 0, -0.55); }
    where.squeeze = [list[list.length > 2 ? Math.floor(list.length / 2) : 0].x, Math.cos(list[0].phi) * top, Math.sin(d.layout === 'v' ? Math.PI / 6 : 0) * top];

    if (d.blower !== 'none') {
      const r = Math.max(0.12, Math.min(0.32, 0.105 * Math.cbrt(made.made.swept_l) / 1.5 * 0.62 * Math.sqrt(d.boost))), x = end; piece('blower', [x + 0.12, r, 0]);
      lathe([[x, caseOf * 0.7], [x + 0.03, r * 1.18], [x + 0.13, r * 1.18], [x + 0.17, r * 0.62], [x + 0.26, r * 0.55]], of('blower', M.blower), open ? Math.PI * 0.62 : 0, open ? Math.PI * 1.2 : TAU);
      const wheel = new T.Group(); wheel.userData.turns = 2.6; g.add(wheel); lathe([[x + 0.05, r * 0.92], [x + 0.06, r * 0.9], [x + 0.10, r * 0.4], [x + 0.17, r * 0.22]], of('blower', M.wheel), 0, TAU, wheel);
      for (let i = 0; i < 16; i++) { const w = new T.Group(); w.rotation.x = i / 16 * TAU; wheel.add(w); put(new T.BoxGeometry(0.075, r * 0.66, 0.004), of('blower', M.wheel), x + 0.095, r * 0.56, 0, w).rotation.z = 0.42; }
      tail = x + 0.27; radius = Math.max(radius, r * 1.2);
      if (d.blower === 'turbo') { const y = -r * 1.5, z = r * 0.7; for (const [q, m] of [[0.10, M.blower], [0.24, M.pipe]]) put(new T.TorusGeometry(r * 0.52, r * 0.27, 14, 36).rotateY(Math.PI / 2), of('blower', m), tail + q, y, z); put(new T.CylinderGeometry(r * 0.2, r * 0.2, 0.2, 18).rotateZ(Math.PI / 2), M.metal, tail + 0.17, y, z); tail += 0.36; }
    }
    /** The pistons at an angle of the crankshaft; each fires once in two turns. */
    move = angle => {
      shaft.rotation.x = angle;
      moving.forEach(({ c, crown, rod, fire }, i) => {
        const a = angle + (open ? c.crank : 0) - c.phi, y = throwR * Math.cos(a), z = throwR * Math.sin(a), pin = y + Math.sqrt(Math.max(1e-6, rodL * rodL - z * z));
        crown.position.y = pin + b * 0.08; rod.position.set(0, (pin + y) / 2, z / 2); rod.rotation.x = -Math.atan2(z, pin - y);
        const turnAt = ((a + (i % 2 ? TAU : 0)) % (2 * TAU) + 2 * TAU) % (2 * TAU), lit = open && turnAt < 1.6, h = high - (pin + b * 0.34); fire.visible = lit && h > 0.004; if (fire.visible) { fire.scale.set(1, h, 1); fire.position.y = high - h / 2; }
      });
    };
    front = nose;
    const gearR = Math.min(caseR * 1.1, radius * 0.6); piece('propeller', [nose * 0.4, hub, 0]); lathe([[nose, hub * 0.8], [nose + 0.05, gearR * 0.75], [start - b / 2 - 0.04, gearR]], of('propeller', M.metal), open ? Math.PI * 0.62 : 0, open ? Math.PI * 1.2 : TAU);
  } else if (d.kind === 'turboprop') {
    const jet = made.jet, core = buildEngine(jet, { look, selected: null }), box = Math.max(0.22, core.userData.radius * 1.5); core.position.x = nose + box; all.add(core);
    core.traverse(o => { if (o.userData.part) o.userData.part = ['fan', 'compressor'].includes(o.userData.part) ? 'air' : 'heat'; if (o.isMesh && selected && o.parent?.userData.part === selected) o.material = M.lit; });
    radius = core.userData.radius; tail = nose + box + core.userData.length; const r = radius; where.air = [nose + box + core.userData.length * 0.2, r, 0]; where.heat = [nose + box + core.userData.length * 0.62, r * 0.8, 0];
    piece('gear', [nose + box * 0.5, r * 0.75, 0]); lathe([[nose, hub * 0.8], [nose + box * 0.25, r * 0.72], [nose + box * 0.8, r * 0.78], [nose + box, r * 0.5]], of('gear', M.metal), open ? Math.PI * 0.62 : 0, open ? Math.PI * 1.2 : TAU);
    if (open) { // A small wheel in the middle turns the big ones round it: the propeller turns ten times slower than the turbine.
      const x = nose + box * 0.5, sun = new T.Group(); sun.userData.turns = 2; g.add(sun); put(new T.CylinderGeometry(r * 0.13, r * 0.13, box * 0.3, 18).rotateZ(Math.PI / 2), M.rod, x, 0, 0, sun); put(new T.CylinderGeometry(r * 0.05, r * 0.05, box, 14).rotateZ(Math.PI / 2), M.crank, x + box * 0.3, 0, 0, sun);
      const ring = new T.Group(); ring.userData.turns = 0.35; g.add(ring); for (let i = 0; i < 3; i++) { const w = i / 3 * TAU; put(new T.CylinderGeometry(r * 0.2, r * 0.2, box * 0.26, 22).rotateZ(Math.PI / 2), M.wheel, x, Math.cos(w) * r * 0.34, Math.sin(w) * r * 0.34, ring); }
      put(new T.TorusGeometry(r * 0.57, r * 0.045, 10, 48).rotateY(Math.PI / 2), M.crank, x, 0, 0);
    }
    piece('propeller', [nose * 0.4, hub, 0]);
  } else {
    const r = made.numbers.width_m / 2, long = made.numbers.length_m, x = nose + 0.04; radius = Math.max(r, 0.05); tail = x + long; piece('motor', [x + long / 2, r, 0]);
    lathe([[x, r * 0.3], [x + long * 0.06, r], [x + long * 0.94, r], [x + long, r * 0.4]], of('motor', M.metal), open ? Math.PI * 0.62 : 0, open ? Math.PI * 1.2 : TAU);
    if (open) {
      for (let i = 0; i < 24; i++) { const w = i / 24 * TAU; if (w > Math.PI * 0.1 && w < Math.PI * 0.82) continue; const o = put(new T.BoxGeometry(long * 0.76, r * 0.2, r * 0.17), M.copper, x + long / 2, Math.cos(w) * r * 0.8, Math.sin(w) * r * 0.8); o.rotation.x = w; }
      const rotor = new T.Group(); rotor.userData.turns = 1; g.add(rotor); put(new T.CylinderGeometry(r * 0.6, r * 0.6, long * 0.78, 40).rotateZ(Math.PI / 2), of('motor', M.dark), x + long / 2, 0, 0, rotor);
      for (let i = 0; i < 10; i++) { const w = i / 10 * TAU, o = put(new T.BoxGeometry(long * 0.74, r * 0.06, r * 0.26), i % 2 ? M.wheel : M.crank, x + long / 2, Math.cos(w) * r * 0.61, Math.sin(w) * r * 0.61, rotor); o.rotation.x = w; }
    }
    piece('propeller', [nose * 0.4, hub, 0]);
  }

  // The propeller: a pointed hub and twisted blades; only their roots when the engine is what matters.
  const prop = new T.Group(); prop.userData.turns = turnRatio; g.add(prop); const part = of('propeller', M.metal);
  lathe([[0, 0], [nose * 0.12, hub * 0.42], [nose * 0.4, hub * 0.82], [nose * 0.75, hub], [nose, hub]], part, 0, TAU, prop);
  const reach = whole ? R : Math.min(R, Math.max(radius * 1.35, hub * 2.4)), N = 14;
  for (let k = 0; k < bladeCount; k++) {
    const P = [], I = [], wide = Math.min(R * 0.17, R * 0.42 / Math.sqrt(bladeCount));
    for (let i = 0; i <= N; i++) { const u = hub * 0.7 / R + (reach / R - hub * 0.7 / R) * i / N, c = wide * (0.42 + 2.3 * u - 2.35 * u * u) * (u > 0.93 ? Math.max(0.35, 1 - ((u - 0.93) / 0.07) ** 2 * 0.6) : 1), a = Math.atan2(0.42, u * 2.2 + 0.12), th = c * (0.24 - 0.18 * u);
      for (const [f, t] of [[-0.5, 0], [-0.1, 0.5], [0.5, 0], [-0.1, -0.5]]) { const x = f * c, y = t * th; P.push(nose * 0.66 + x * Math.sin(a) + y * Math.cos(a), u * R, x * Math.cos(a) - y * Math.sin(a)); } }
    for (let i = 0; i < N; i++) for (let j = 0; j < 4; j++) { const a = i * 4 + j, b = i * 4 + (j + 1) % 4; I.push(a, b, a + 4, b, b + 4, a + 4); }
    const e = N * 4; I.push(e, e + 1, e + 2, e, e + 2, e + 3);
    const G = new T.BufferGeometry(); G.setAttribute('position', new T.Float32BufferAttribute(P, 3)); G.setIndex(I); G.computeVertexNormals();
    if (whole) { G.addGroup(0, (N - 1) * 24, 0); G.addGroup((N - 1) * 24, I.length - (N - 1) * 24, 1); }
    const o = new T.Mesh(G, whole ? [selected === 'propeller' ? M.lit : M.blade, M.tip] : selected === 'propeller' ? M.lit : M.blade); o.rotation.x = k / bladeCount * TAU; prop.add(o);
  }
  where.propeller = [nose * 0.66, hub, 0];
  all.userData.length = Math.max(tail, nose * 2); all.userData.radius = whole ? Math.max(radius, R * 0.58) : Math.max(radius, reach * 0.62); all.userData.move = move && (spin => move(spin)); move?.(0.6);
  places.set(made, where);
  return all;
}
