// Moving shapes (Core's MotionDef): what drives them, sensible starting hinges, and where they are for a given share of the way.

import { angleAxis, quatRotate, shapeTransform } from './geometry.js';

/** What can move a shape: [id, label, what it does]. */
export const DRIVERS = [
  ['gear', 'Landing gear and flaps', 'Moves out when the wheels come down (the game drops the flaps with them), back when they go up.'],
  ['airbrake', 'Airbrake', 'Opens with the airbrake (throttle fully back in the air).'],
  ['canopy', 'Canopy', 'Open when you spawn on the ground, shut for the flight.'],
  ['bay', 'Weapon bay', 'Opens with the weapon bay doors.'],
  ['throttle', 'Throttle', 'Follows the throttle.'],
  ['speed', 'Speed', 'Moves between two speeds, like an intake ramp.'],
  ['pitch', 'Stick back and forth', 'Follows the stick, both ways.'],
  ['roll', 'Stick left and right', 'Follows the stick, both ways. The copy on the other side moves the other way.'],
  ['yaw', 'Pedals', 'Follows the pedals, both ways. The copy on the other side moves the other way.'],
  ['tilt', 'Tilting propellers', 'Tilts up with the propellers to hover, about the nearest one\'s pivot.'],
  ['spin', 'Spins all the time', 'Turns round and round, like a radar dish.'],
  ['none', 'Nothing of its own', 'Only goes along with the shape it hangs on.'],
];
export const isStick = d => d === 'pitch' || d === 'roll' || d === 'yaw';
export const driverOf = d => DRIVERS.find(x => x[0] === d) || DRIVERS[DRIVERS.length - 1];

const num = (v, other) => (Number.isFinite(+v) && v !== null ? +v : other);
export const amountOf = m => num(m.amount, 90);

/**
 * What tilts up with the propellers turns about the nearest one's pivot (as TiltRotors.Place). `pivots` come with the flight check;
 * `at`: [how far from the centre line, how far forward]. Null while nothing tilts.
 */
export function tiltAt(pivots, at) {
  if (!pivots?.length) return null;
  const far = p => Math.abs(Math.abs(p[0]) - Math.abs(at[0])) + Math.abs(p[2] - at[1]);
  const p = pivots.reduce((a, b) => (far(b) < far(a) ? b : a));
  return { driver: 'tilt', pivot: p, axis: [1, 0, 0], amount: -90 };
}

/** One movement on its own: a point of the plane at rest to where it is, `share` (-1 to 1) of the way. */
export function moveBy(m, share) {
  const p = (m.pivot || [0, 0, 0]).map(Number), a = (m.axis || [1, 0, 0]).map(Number);
  const l = Math.hypot(...a) || 1, n = a.map(v => v / l);
  if (m.slide && m.driver !== 'spin') { const d = amountOf(m) * share; return q => [q[0] + n[0] * d, q[1] + n[1] * d, q[2] + n[2] * d]; }
  const q = angleAxis(m.driver === 'spin' ? 360 * share : amountOf(m) * share, n);
  return v => { const r = quatRotate(q, [v[0] - p[0], v[1] - p[1], v[2] - p[2]]); return [r[0] + p[0], r[1] + p[1], r[2] + p[2]]; };
}

/**
 * Where a shape is while its drivers are tried out (`tries`: driver -> share): its own movement, then that of the shape it hangs
 * on, and so on. `left`: the mirrored copy, whose roll and yaw work the other way. Null when nothing moves it.
 */
export function movedBy(spec, item, tries, left = false, pivots = null) {
  const steps = [];
  const seen = new Set();
  for (let s = item; s?.motion && !seen.has(s.id); s = [...(spec.shapes || []), ...(spec.fuselages || [])].find(x => x.id === s.motion.attached_to)) {
    seen.add(s.id);
    const share = +tries?.[s.motion.driver] || 0;
    if (s.motion.driver === 'tilt') { const { mid } = boxOf(s), t = share && tiltAt(pivots, [mid[0], mid[2]]); if (t) steps.push(moveBy(t, share)); }
    else if (share && s.motion.driver !== 'none') steps.push(moveBy(s.motion, left && (s.motion.driver === 'roll' || s.motion.driver === 'yaw') ? -share : share));
    if (!s.motion.attached_to) break;
  }
  return steps.length ? p => steps.reduce((q, f) => f(q), p) : null;
}

/** A three.js matrix (column-major, 16 numbers) for a movement of the plane's space. */
export function matrixOf(f) {
  const o = f([0, 0, 0]), x = f([1, 0, 0]), y = f([0, 1, 0]), z = f([0, 0, 1]);
  const col = a => [a[0] - o[0], a[1] - o[1], a[2] - o[2], 0];
  return [...col(x), ...col(y), ...col(z), o[0], o[1], o[2], 1];
}

/** The box round a shape, in the plane. */
export function boxOf(item) {
  const t = shapeTransform(item), lo = [Infinity, Infinity, Infinity], hi = [-Infinity, -Infinity, -Infinity];
  for (const v of item.vertices || []) t.toPlane(v.map(Number)).forEach((c, i) => { lo[i] = Math.min(lo[i], c); hi[i] = Math.max(hi[i], c); });
  return (item.vertices || []).length ? { lo, hi, mid: lo.map((v, i) => (v + hi[i]) / 2), size: hi.map((v, i) => v - lo[i]) } : { lo: [0, 0, 0], hi: [0, 0, 0], mid: [0, 0, 0], size: [0, 0, 0] };
}

/** Ready-made movements, each with the hinge where such a piece has it. */
export const MOTION_PRESETS = [
  ['gear-door', 'Gear door'], ['airbrake', 'Airbrake'], ['canopy', 'Canopy'], ['bay-door', 'Bay door'], ['ramp', 'Intake ramp'], ['dish', 'Spinning dish'],
];

const R = v => Math.round(v * 1000) / 1000;

export function suggestMotion(item, preset, bodyMid = 0) {
  const { lo, hi, mid, size } = boxOf(item);
  const at = (x, y, z) => [x, y, z].map(R);
  // A door hangs from its higher long edge; when both are as high, from the outer one (or the right one on the centre line).
  const door = driver => {
    const t = shapeTransform(item), pts = (item.vertices || []).map(v => t.toPlane(v.map(Number)));
    const side = right => { const s = pts.filter(p => (right ? p[0] >= hi[0] - size[0] * 0.2 : p[0] <= lo[0] + size[0] * 0.2)); return s.length ? s.reduce((a, p) => a + p[1], 0) / s.length : mid[1]; };
    const r = side(true), l = side(false), right = Math.abs(r - l) > Math.max(0.01, size[1] * 0.15) ? r > l : mid[0] >= -0.01;
    return { driver, pivot: at(right ? hi[0] : lo[0], right ? r : l, mid[2]), axis: [0, 0, 1], amount: right ? 90 : -90, seconds: driver === 'gear' ? 1.5 : 0.8 };
  };
  switch (preset) {
    case 'gear-door': return door('gear');
    case 'bay-door': return door('bay');
    case 'airbrake':
      // Hinged at its front edge, the back coming out: sideways for an upright panel, else up on top and down below.
      if (size[1] > size[0] * 1.2) return { driver: 'airbrake', pivot: at(mid[0], mid[1], hi[2]), axis: [0, 1, 0], amount: mid[0] >= 0 ? -50 : 50, seconds: 0.7 };
      return { driver: 'airbrake', pivot: at(mid[0], mid[1], hi[2]), axis: [1, 0, 0], amount: mid[1] >= bodyMid ? 50 : -50, seconds: 0.7 };
    case 'canopy': return { driver: 'canopy', pivot: at(0, lo[1] + size[1] * 0.1, lo[2]), axis: [1, 0, 0], amount: -35, seconds: 2.5 };
    case 'ramp': return { driver: 'speed', pivot: at(mid[0], mid[1], hi[2]), axis: [1, 0, 0], amount: 10, from: 1, to: 2, seconds: 2 };
    case 'dish': return { driver: 'spin', pivot: mid.map(R), axis: [0, 1, 0], amount: 6 };
    default: return { driver: 'gear', pivot: mid.map(R), axis: [1, 0, 0], amount: 90, seconds: 1 };
  }
}

/** The line to draw for a movement: its hinge through the shape, or the way it slides. */
export function hingeLine(item) {
  const m = item.motion;
  if (!m || m.driver === 'none' || m.driver === 'tilt') return null;
  const { mid, size } = boxOf(item), a = (m.axis || [1, 0, 0]).map(Number), l = Math.hypot(...a) || 1, n = a.map(v => v / l);
  if (m.slide && m.driver !== 'spin') return { slide: true, a: mid, b: mid.map((v, i) => v + n[i] * amountOf(m)) };
  const half = Math.max(0.15, Math.abs(size[0] * n[0]) + Math.abs(size[1] * n[1]) + Math.abs(size[2] * n[2])) * 0.65, p = (m.pivot || [0, 0, 0]).map(Number);
  return { slide: false, a: p.map((v, i) => v - n[i] * half), b: p.map((v, i) => v + n[i] * half) };
}
