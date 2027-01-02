// What is left of a plane when a piece of it is shot off. Every wing, tailplane and fin comes with its own lift and turning (FlightNumbers.Surfaces), so
// losing one is taking its share out of the sums: the other side goes on lifting, and the plane wants to roll. The weight that falls off and the drag of the
// torn edge are left out; they are small next to that, and they pull in opposite directions.
import { along, table, air, add, scale, cross } from './sim.js';

const G = 9.80665, clamp = (v, a, b) => Math.max(a, Math.min(b, v)), RAD = Math.PI / 180;
export const LEAK = 'leak', surfaceKey = s => `surface:${s.id}:${s.side}`, engineKey = i => `engine:${i}`;
const sided = side => (side > 0 ? ', right' : side < 0 ? ', left' : '');

/** Everything that can go: [{ key, name, surface?, engine? }]. Engines hung on a wing go with it. */
export function pieces(n) {
  const all = (n.surfaces || []).map(s => ({ key: surfaceKey(s), name: s.name + sided(s.side), surface: s }));
  n.engines.forEach((e, i) => { const x = e.at[0]; all.push({ key: engineKey(i), name: (e.name || 'Engine') + (n.engines.length > 1 ? (Math.abs(x) > 0.05 ? sided(x) : ` ${i + 1}`) : ''), engine: i }); });
  if (n.fuel_kg > 0) all.push({ key: LEAK, name: 'A hole in the tank' });
  return all;
}

/** Whether a place of the plane sits on this piece: this far along it from root to tip or further, and this near (what hangs under a wing, or stands on it). */
export function sitsOn(s, at, from = 0.12, near = 1.1) {
  if (s.side && Math.sign(at[0]) !== s.side) return false;
  const d = [s.tip[0] - s.root[0], s.tip[1] - s.root[1]], long = Math.hypot(...d); if (long < 0.05) return false;
  const p = [at[0] - s.root[0], at[1] - s.root[1]], t = (p[0] * d[0] + p[1] * d[1]) / long, aside = Math.abs(p[0] * d[1] - p[1] * d[0]) / long;
  return t > from * long && t < long + 0.5 && aside < near && at[2] > s.min[2] - 1.2 && at[2] < s.max[2] + 1.2;
}

/** These pieces and whatever goes with them: { surfaces, engines (numbers), leak }. */
export function gone(n, keys) {
  const has = new Set(keys), surfaces = (n.surfaces || []).filter(s => has.has(surfaceKey(s)));
  // A winglet, or a fin standing on a tailplane, goes with what carries it.
  for (let i = 0; i < surfaces.length; i++) for (const s of n.surfaces) if (!surfaces.includes(s) && sitsOn(surfaces[i], s.root, 0.3, 0.35)) surfaces.push(s);
  const engines = n.engines.map((e, i) => i).filter(i => has.has(engineKey(i)) || surfaces.some(s => sitsOn(s, n.engines[i].at)));
  return { surfaces, engines, leak: has.has(LEAK) };
}

/**
 * The share of the lost pieces in the plane's force and turning (coefficients on the wing's area, body axes, about the balance point), to take away.
 * @param x { alpha, beta, w: turning (rad/s), V, pos: the controls' places, off: from the balance point to the neutral point, CL }
 */
export function missing(n, surfaces, x) {
  let F = [0, 0, 0], M = [0, 0, 0]; const line = n.lift_at_zero + n.lift_slope * x.alpha, kept = Math.abs(line) > 0.02 ? clamp(along(n.lift, x.alpha) / line, 0, 1.2) : 1, ca = Math.cos(x.alpha), sa = Math.sin(x.alpha), drag = n.drag_of_lift * x.CL * x.CL;
  const put = (f, turn) => { F = add(F, [f[0] - f[2] * sa, f[1], f[2] * ca]); M = add(M, turn); };
  for (const s of surfaces) {
    for (const [nx, ny, nz, ax, ay, az, k, eff] of s.plates) {
      const at = [ax, ay, az], t = cross(x.w, at), angle = ((nz * nz > 0.25 ? -nx : 0) - nz * eff * x.alpha) * kept - ny * x.beta - (t[0] * nx + t[1] * ny + t[2] * nz) / Math.max(1, x.V), f = scale([nx, ny, nz], k * angle);
      put(f, cross(at, f)); M = add(M, cross(at, [-drag * k * nz * nz * eff / n.lift_slope, 0, 0]));
    }
    for (const c of s.controls) { const v = x.pos[c.axis]; if (v) put(scale(c.force, v), scale(c.turn, v)); }
  }
  return { F, M: add(M, cross(x.off, F)) };
}

/** Force and turning (N, N m; about the balance point) of the damaged plane flying straight at this speed and angle, with the thrust that holds the speed. */
function steady(n, lost, V, h, mass, cg, [alpha, pitch, roll, yaw], beta = 0) {
  const sky = air(h), Q = 0.5 * sky.rho * V * V * n.area, b = n.span, c = n.chord, off = [n.neutral - cg[1], 0, 0], wing = along(n.lift, alpha), CL = wing + n.pitch_lift * pitch;
  const less = missing(n, lost.surfaces, { alpha, beta, w: [0, 0, 0], V, pos: { pitch, roll, yaw }, off, CL });
  const CD = along(n.skin_drag, V / sky.a) + n.drag_of_lift * CL * CL + along(n.stall_drag, alpha), CY = n.side_slope * beta + n.yaw_side * yaw, ca = Math.cos(alpha), sa = Math.sin(alpha), body = [-CD * ca + CL * sa, CY, -CD * sa - CL * ca];
  let M = cross(off, body); M = [M[0] + b * (n.roll_from_slip * beta + n.roll_power * roll), M[1] + c * (n.pitch_at_zero + n.pitch_power * pitch), M[2] + b * (n.yaw_from_slip * beta + n.yaw_power * yaw)];
  const F = scale(add(body, scale(less.F, -1)), Q); M = scale(add(M, scale(less.M, -1)), Q);
  const mach = V / sky.a, has = n.engines.map((e, i) => (lost.engines.includes(i) ? 0 : table(e.wet || e.dry, e.machs, n.heights, mach, h))), all = has.reduce((s, x) => s + x, 0), need = Math.max(0, -F[0]);
  n.engines.forEach((e, i) => { const T = all > 0 ? has[i] / all * Math.min(need, all) : 0; M[1] -= (e.at[1] - cg[0]) * T; M[2] -= e.at[0] * T; });
  return { lift: -F[2] / (mass * G) - 1, side: F[1] / (mass * G), M, need, all, Q };
}

/** The smallest step that gets nearest: a control that is gone does nothing, and isn't asked to. */
function solve(B, v) {
  const n = v.length, A = v.map((_, i) => v.map((_, j) => B.reduce((s, r) => s + r[i] * r[j], i === j ? 1e-8 : 0))), y = v.map((_, i) => B.reduce((s, r, k) => s + r[i] * v[k], 0)), m = A.map((r, i) => [...r, y[i]]);
  for (let i = 0; i < n; i++) { let p = i; for (let j = i + 1; j < n; j++) if (Math.abs(m[j][i]) > Math.abs(m[p][i])) p = j; [m[i], m[p]] = [m[p], m[i]]; if (Math.abs(m[i][i]) < 1e-9) m[i][i] = 1e-9; for (let j = i + 1; j < n; j++) { const k = m[j][i] / m[i][i]; for (let q = i; q <= n; q++) m[j][q] -= k * m[i][q]; } }
  const x = Array(n).fill(0); for (let i = n - 1; i >= 0; i--) x[i] = (m[i][n] - m[i].slice(i + 1, n).reduce((s, v, k) => s + v * x[i + 1 + k], 0)) / m[i][i]; return x;
}

/** The share of each control's power that is left: [nose, roll, swing]. */
function grips(n, lost) {
  const had = [['pitch', 1, n.pitch_power * n.chord], ['roll', 0, n.roll_power * n.span], ['yaw', 2, n.yaw_power * n.span]], all = lost.surfaces.flatMap(s => s.controls);
  return had.map(([axis, i, power]) => Math.max(0, 1 - all.filter(c => c.axis === axis).reduce((s, c) => s + c.turn[i], 0) / power));
}

/** Straight and level at one speed: where the controls stand, and by how much the worst of it is out of reach (0 or less: it flies). */
function at(n, lost, V, h, mass, cg) {
  // Lift comes first: what the turning lacks then shows as itself.
  const size = [1, mass * G * n.chord * 10, mass * G * n.span * 10, mass * G * n.span * 10], rows = x => { const s = steady(n, lost, V, h, mass, cg, x); return [s.lift, s.M[1] / size[1], s.M[0] / size[2], s.M[2] / size[3]]; };
  // A control that is gone stays put.
  let x = [0.05, 0, 0, 0]; const works = [true, ...grips(n, lost).map(g => g > 0.05)];
  for (let i = 0; i < 12; i++) { const y = rows(x), A = y.map(() => [0, 0, 0, 0]); for (let j = 0; j < 4; j++) { if (!works[j]) continue; const d = [...x]; d[j] += 1e-3; rows(d).forEach((v, k) => { A[k][j] = (v - y[k]) / 1e-3; }); } const step = solve(A, y.map(v => -v)); x = x.map((v, j) => clamp(v + clamp(step[j], j ? -4 : -0.15, j ? 4 : 0.15), j ? -8 : -0.6, j ? 8 : 0.6)); }
  const s = steady(n, lost, V, h, mass, cg, x), [alpha, pitch, roll, yaw] = x, off = rows(x).map((v, i) => (Math.abs(v) * (i ? 10 : 1) - 0.01) * 20);
  const over = { lift: Math.max((alpha - n.alpha_limit) / Math.max(0.05, n.alpha_limit), off[0]), nose: Math.max(Math.abs(pitch) - 1, off[1]), roll: Math.max(Math.abs(roll) - 1, off[2]), swing: Math.max(Math.abs(yaw) - 1, off[3], (Math.abs(s.side) - 0.35) / 0.35), thrust: lost.engines.length === n.engines.length ? -1 : (s.need - s.all) / Math.max(1, s.need) };
  const [why, worst] = Object.entries(over).reduce((m, e) => (e[1] > m[1] ? e : m)); return { V, x, why, worst, thrust: s.all };
}

/** Whether the plane still points where it flies: { nose, swing } true where neither its shape nor a control holds it any more. */
function loose(n, lost, V, h, mass, cg, x) {
  const f = (y, beta = 0) => steady(n, lost, V, h, mass, cg, y, beta), one = f(x), d = 0.01, left = grips(n, lost);
  return { nose: f([x[0] + d, ...x.slice(1)]).M[1] > one.M[1] && left[0] < 0.25, swing: f(x, d).M[2] < one.M[2] && left[2] < 0.25 };
}

/**
 * Whether the plane still flies without these pieces, a kilometre up with full tanks: { flies, slowest, whole (the slowest with everything on), hold: { pitch, roll, yaw }
 * where the controls stand at an easy speed, why: 'lift' | 'nose' | 'roll' | 'swing' | 'thrust', glides }.
 */
export function stands(n, keys) {
  const lost = gone(n, keys), h = 1000, mass = n.empty_kg + n.fuel_kg, cg = [0, 1].map(i => (n.empty[i] * n.empty_kg + n.tank[i] * n.fuel_kg) / mass), none = { surfaces: [], engines: [] };
  const top = Math.max(60, n.expected.top_low || 300), stall = n.expected.stall || 50, speeds = []; for (let V = Math.max(8, stall * 0.7); V <= top; V *= 1.03) speeds.push(V);
  const first = of => { let best = null; for (const V of speeds) { const r = at(n, of, V, h, mass, cg); if (r.worst <= 0) return r; if (!best || r.worst < best.worst) best = r; } return best; };
  const r = first(lost), whole = first(none), easy = r.worst <= 0 ? at(n, lost, Math.min(top, r.V * 1.3), h, mass, cg) : r, wild = r.worst <= 0 ? loose(n, lost, easy.V, h, mass, cg, easy.x) : {};
  // With less than a third of the lift left it is a dart, whatever the sums say about its speed.
  const left = 1 - lost.surfaces.flatMap(s => s.plates).reduce((s, p) => s + p[6] * p[2] * p[2] * p[7], 0) / n.lift_slope;
  const why = left < 0.33 ? 'lift' : r.worst > 0 ? r.why : wild.nose ? 'nose' : wild.swing ? 'swing' : null, x = (easy.worst <= 0 ? easy : r).x;
  return { flies: !why, why, slowest: r.V, whole: whole.worst <= 0 ? whole.V : stall, hold: { pitch: x[1], roll: x[2], yaw: x[3] }, glides: !why && n.engines.length > 0 && lost.engines.length === n.engines.length, leak: lost.leak };
}

const WHY = { lift: 'Comes down: too little wing is left to carry it.', nose: 'Comes down: nothing holds the nose any more.', roll: 'Rolls over: the other wing lifts more than the controls can hold.', swing: 'Spins round: nothing keeps the nose straight.', thrust: 'Sinks: too little thrust is left to stay up.' };
const share = v => { const a = Math.abs(v); return a < 0.2 ? 'a little' : a < 0.42 ? 'a third' : a < 0.6 ? 'half' : a < 0.85 ? 'most of the way' : 'all the way'; };
/** The same in a sentence or two. */
export function inWords(r) {
  if (!r.flies) return WHY[r.why];
  const kmh = Math.round(r.slowest * 3.6 / 10) * 10, more = r.slowest > r.whole * 1.04, says = [r.glides ? `Glides, no slower than ${kmh} km/h.` : more ? `Still flies above ${kmh} km/h.` : 'Still flies.'];
  const { roll, yaw } = r.hold, stick = Math.abs(roll) >= 0.08 && `the stick ${share(roll)} ${roll > 0 ? 'right' : 'left'}`, pedal = Math.abs(yaw) >= 0.12 && `the ${yaw > 0 ? 'right' : 'left'} pedal ${share(yaw)}`;
  if (stick || pedal) says.push(`Hold ${[stick, pedal].filter(Boolean).join(' and ')}.`);
  if (r.leak) says.push('The fuel runs out in a minute and a half.'); return says.join(' ');
}
