// The flight inside the app: a plane as a solid body in the air, from the numbers /api/flight gives (FlightNumbers.cs). No drawing in here, so it can be run and measured
// by itself (measure.js). The world is north, east, down in metres; the plane's own axes are forward, right, down. The same sums as the FlightGear file.

import { gone, missing, pieces, sitsOn } from './damage.js';

const G = 9.80665, clamp = (v, a, b) => (v < a ? a : v > b ? b : v), RAD = Math.PI / 180;

export function air(h) {
  h = clamp(h, 0, 25000);
  if (h > 11000) return { rho: 0.36392 * Math.exp(-(h - 11000) / 6341.6), a: 295.07 };
  const t = 288.15 - 0.0065 * h; return { rho: 1.225 * Math.pow(t / 288.15, 4.2559), a: Math.sqrt(1.4 * 287.05 * t) };
}

/** A curve through [x, y] rows, straight between them and flat past the ends. */
export function along(rows, x) {
  const n = rows.length; if (!n) return 0; if (x <= rows[0][0]) return rows[0][1]; if (x >= rows[n - 1][0]) return rows[n - 1][1];
  let i = 1; while (rows[i][0] < x) i++;
  const [x0, y0] = rows[i - 1], [x1, y1] = rows[i]; return y0 + (y1 - y0) * (x - x0) / (x1 - x0 || 1);
}
const find = (list, x) => { const n = list.length; if (x <= list[0]) return [0, 0]; if (x >= list[n - 1]) return [n - 2, 1]; let i = 1; while (list[i] < x) i++; return [i - 1, (x - list[i - 1]) / (list[i] - list[i - 1])]; };
/** A table by speed (rows) and height (columns). */
export function table(t, machs, heights, mach, h) {
  if (!t) return 0; const [i, a] = find(machs, mach), [j, b] = find(heights, h);
  return (t[i][j] * (1 - b) + t[i][j + 1] * b) * (1 - a) + (t[i + 1][j] * (1 - b) + t[i + 1][j + 1] * b) * a;
}

// How many g a level turn takes, by the bank; past 60 degrees the computer lets go of it.
const LEVEL = [[-3.1416, -1], [-2.0944, -0.5], [-1.5708, 0], [-1.3, 1.05], [-1.0472, 2], [-0.7854, 1.4142], [-0.5236, 1.1547], [-0.2618, 1.0353], [0, 1], [0.2618, 1.0353], [0.5236, 1.1547], [0.7854, 1.4142], [1.0472, 2], [1.3, 1.05], [1.5708, 0], [2.0944, -0.5], [3.1416, -1]];

/** How a weapon's drag grows near the speed of sound and past it (as Munitions.cs). */
export const rise = mach => (mach < 0.9 ? 1 : mach < 1.1 ? 1 + 2 * (mach - 0.9) : 1.4);

/** Where the ground is flat at this height and the wheels roll: { h, hard }. */
const FLAT = () => ({ h: 0, hard: true });

export class Flight {
  /** @param n the plane's numbers  @param ground (north, east) => { h, hard } */
  constructor(n, ground = FLAT) {
    this.n = n; this.ground = ground;
    this.stick = { pitch: 0, roll: 0, yaw: 0, throttle: 0, flaps: 0, gear: 1, brake: 0, wheelBrake: 0, engines: 1, assist: 1 };
    // How far the nose may come up on the runway before the tail scrapes.
    const main = n.wheels.filter(w => !w.steers), at = main.length ? main : n.wheels, z = at.length ? Math.min(...at.map(w => w.at[2])) : 0, low = at.length ? Math.min(...at.map(w => w.at[1])) : 0;
    this.noseUp = clamp(Math.min(...n.corners.filter(c => c[2] < z - 0.5).map(c => Math.atan2(c[1] - low, z - c[2])), 14 * RAD) - 1.5 * RAD, 3 * RAD, 13 * RAD);
    this.start();
  }

  /** In the air at a height and speed (m, m/s), or standing on its wheels. Armed: with everything its stations carry. */
  start({ north = 0, east = 0, height = 0, speed = 0, heading = 0, throttle = speed > 0 ? 0.7 : 0, fuel = 1, armed = false } = {}) {
    const n = this.n, g = this.ground(north, east).h; this.time = 0; this.fuel = n.fuel_kg * fuel; this.lost = gone(n, []);
    this.load = armed ? (n.stores || []).map(store => ({ store, left: store.rounds })) : []; this.lean = 0; this.weigh(); this.balance();
    this.q = turn([0, 0, 1], heading); this.w = [0, 0, 0]; this.v = [speed * Math.cos(heading), speed * Math.sin(heading), 0];
    const low = n.wheels.length ? Math.min(...n.wheels.map(w => w.at[1])) : Math.min(0, ...n.corners.map(c => c[1]));
    this.p = [north, east, -(speed > 0 ? g + height : g + this.cg[0] - low - 0.02)];
    this.pos = { pitch: 0, slow: 0, roll: 0, yaw: 0, flaps: 0, gear: speed > 0 && n.wheels_up ? 0 : 1, brake: 0 };
    this.hand = { pitch: 0, roll: 0, yaw: 0, dp: 0, dr: 0 }; this.help = 0;
    Object.assign(this.stick, { pitch: 0, roll: 0, yaw: 0, throttle, flaps: 0, gear: this.pos.gear, brake: 0, wheelBrake: 0, engines: 1, assist: 1 });
    this.engines = n.engines.map(e => ({ run: throttle, thrust: 0, wet: 0, e })); this.held = 0; this.crashed = null; this.beta0 = 0; this.onGround = !(speed > 0); this.g = 1; this.torn = null; this.strain = 0; this.sink = 0; this.touch = null; this.lose([]);
    if (speed > 0) { const [a, up] = this.trim(speed, height); this.q = times(this.q, turn([0, 1, 0], a)); this.pos.pitch = this.pos.slow = up; }
    this.read();
  }

  /** From now on without these pieces (damage.js: keys of pieces()); none puts everything back. */
  lose(keys) {
    const n = this.n, lost = this.lost = gone(n, keys), on = p => lost.surfaces.some(s => sitsOn(s, p)); this.lostKeys = [...keys];
    this.engines.forEach((x, i) => { x.out = lost.engines.includes(i); }); this.wheels = n.wheels.filter(w => !on(w.at)); this.corners = n.corners.filter(c => !on(c));
    if (this.load.length) this.weigh();
  }

  /** What still hangs on the plane, added up: kg, its pull to each side, and its drag. What hangs on a wing goes with the wing. */
  weigh() {
    const on = p => this.lost.surfaces.some(s => sitsOn(s, p)), all = this.carried = { kg: 0, at: [0, 0, 0], drag: 0 }, points = [];
    for (const x of this.load) {
      const { store, left } = x, kg = store.kg - (store.rounds - left) * store.round_kg; x.on = !on(store.at); if (kg < 0.01 || !x.on) continue;
      all.kg += kg; all.drag += store.hung_m2; points.push([store.at, kg]); for (let i = 0; i < 3; i++) all.at[i] += kg * store.at[i];
    }
    // Far out on the wings it also makes the plane slower to turn. (The plane's own figure stays as it is when nothing hangs on it.)
    this.inertia = this.n.inertia; if (!points.length) return; this.balance(); this.inertia = [...this.n.inertia];
    for (const [at, kg] of points) { const [a, b, c] = this.arm(at); this.inertia[0] += kg * (b * b + c * c); this.inertia[1] += kg * (a * a + c * c); this.inertia[2] += kg * (a * a + b * b); }
  }

  /** One shot of the weapon on this station leaves: its weight and drag are gone at once. The plane itself stays where it is; what moves is its balance point. */
  release(i) {
    const x = this.load[i]; if (!x?.left) return false; const was = this.arm([0, 0, 0]); x.left--; this.weigh(); this.balance();
    const by = sub(was, this.arm([0, 0, 0])); this.v = add(this.v, out(this.q, cross(this.w, by))); this.p = add(this.p, out(this.q, by)); return true;
  }

  /** How much faster than empty it has to fly for the same lift: 1 with nothing on. */
  get heavier() { const bare = this.n.empty_kg + this.n.fuel_kg; return Math.sqrt(1 + this.carried.kg / bare); }

  /** The angle to the wind that carries the plane level at this speed, and how far the elevator stands up for it (that takes some lift away: a lot without a tail). */
  trim(v, h) {
    const n = this.n, needs = this.mass * G / (0.5 * air(h).rho * v * v * n.area), up = clamp(((this.cg[1] - n.neutral) / n.chord * needs - n.pitch_at_zero) / n.pitch_power, -1, 1);
    return [clamp((needs - n.pitch_lift * up - n.lift_at_zero) / n.lift_slope, -0.2, n.alpha_limit), up];
  }

  balance() {
    const n = this.n, x = this.carried; this.mass = n.empty_kg + this.fuel; this.side = 0;
    this.cg = [0, 1].map(i => (n.empty[i] * n.empty_kg + n.tank[i] * this.fuel) / this.mass);   // y, z of the plane
    if (x.kg) { const all = this.mass + x.kg; this.cg = this.cg.map((v, i) => (v * this.mass + x.at[i + 1]) / all); this.side = x.at[0] / all; this.mass = all; }   // (side: how far right of the middle)
  }

  /** A place of the plane (x right, y up, z forward) from the balance point, in the body's axes. */
  arm(at) { return [at[2] - this.cg[1], at[0] - this.side, -(at[1] - this.cg[0])]; }

  /** Moves the flight on by this many seconds, in small steps. */
  run(seconds) { const n = Math.max(1, Math.ceil(seconds * 240 - 1e-6)); for (let i = 0; i < n && !this.crashed; i++) this.step(seconds / n); this.read(); }

  step(dt) {
    const n = this.n, s = this.felt(dt), pos = this.pos, S = n.area, b = n.span, c = n.chord, [p, q, r] = this.w, h = -this.p[2], sky = air(h);
    const [u, v, w] = back(this.q, this.v), V = Math.max(0.1, Math.hypot(u, v, w)), alpha = V > 1 ? Math.atan2(w, u) : 0, beta = V > 1 ? Math.asin(clamp(v / V, -1, 1)) : 0;
    const mach = V / sky.a, force = Math.max(4.45, 0.5 * sky.rho * V * V * S), W = this.mass * G, b2 = b / (2 * V), c2 = c / (2 * V), [Ix, Iy, Iz] = this.inertia, [ap, ar, ay] = n.answer || [1, 1, 1], quick = n.quick * ap, share = s.assist ? n.computer ?? 1 : 0;
    const roll = this.roll, climb = Math.asin(clamp(-this.v[2] / V, -1, 1)), flying = !this.onGround;

    // ---- engines
    let push = 0, pull = [0, 0, 0], burn = 0;
    for (const x of this.engines) {
      const e = x.e, dry = Math.min(1, s.throttle / 0.9), wet = e.wet ? clamp((s.throttle - 0.9) / 0.1, 0, 1) : 0, want = this.fuel > 0 && s.engines && !x.out ? Math.max(e.idle, e.wet ? dry : s.throttle) : 0;
      x.run += (want - x.run) * Math.min(1, dt * 3 / Math.max(0.3, e.spool)); x.wet += ((this.fuel > 0 && s.engines && !x.out && x.run > 0.9 ? wet : 0) - x.wet) * Math.min(1, dt * 4);
      const T = table(e.dry, e.machs, n.heights, mach, h), F = table(e.dry_fuel, e.machs, n.heights, mach, h);
      x.thrust = T * x.run + (e.wet ? (table(e.wet, e.machs, n.heights, mach, h) - T) * x.wet : 0);
      burn += F * x.run + (e.wet_fuel ? (table(e.wet_fuel, e.machs, n.heights, mach, h) - F) * x.wet : 0);
      const a = this.arm(e.at); push += x.thrust; pull[1] += a[2] * x.thrust; pull[2] -= a[1] * x.thrust;
    }
    this.fuel = Math.max(0, this.fuel - (burn + (this.lost.leak ? n.fuel_kg / 90 : 0)) * dt); this.burn = burn; this.push = push; this.balance();

    // ---- the flight computer: stick back asks for more g, up to the limit; hands off it keeps its path
    const wing = along(n.lift, alpha), margin = (this.cg[1] - n.neutral) / c;
    if (Math.abs(s.pitch) > 0.03 || !flying || this.time < 0.5 || Math.abs(roll) > 1.05) this.held = climb;
    // It holds the path at a third of the pace the nose can answer: any quicker and a slow plane rocks up and down.
    const answer = Math.sqrt(quick * quick + Math.max(margin, 0) * n.lift_slope * force * c / Iy), level = clamp(Math.min(0.262, 0.33 * answer / G) * V * (this.held - climb), -0.4, 0.4) + Math.cos(climb) * along(LEVEL, roll);
    const g = level + Math.max(s.pitch, 0) * (n.g_most - level) + Math.min(s.pitch, 0) * (n.g_most / 3 + level), also = n.flap_lift * pos.flaps + n.pitch_lift * pos.slow;
    const angle = clamp((g * W / force - n.lift_at_zero - also) / n.lift_slope, -0.6 * n.alpha_limit, 0.97 * n.alpha_limit);
    // Past the stall the wing gives less, turns the plane less and presses the nose down less: the computer counts on what it has, or the nose stays up there.
    const carries = n.lift_at_zero + n.lift_slope * angle, trim = alpha > angle ? Math.min(carries, wing) : carries, given = force * (trim + also) / W;
    const q0 = G * (given - Math.cos(climb) * Math.cos(roll)) / Math.max(V, 18.3), damp = Math.min(15, 1.6 * answer);
    const nod = (Iy * (quick * quick * (angle - alpha) - damp * (q - q0)) - pull[1] + (Ix - Iz) * p * r) / (force * c);   // (a rolling, turning plane also swings its nose up by its own weight)
    let elevator = (nod - n.pitch_at_zero - n.flap_pitch * pos.flaps - n.pitch_damping * c2 * q + Math.max(margin, 0) * (trim + also) + Math.min(margin, 0) * (wing + also)) / n.pitch_power;
    // With only a share of the say, the computer trims slowly to where it would hold the plane, as far as its share goes; the rest is the stick.
    if (share < 1) { this.help = clamp(this.help + (clamp(elevator, -1, 1) - pos.pitch) * 3 * dt, -1, 1); elevator = share * this.help + (1 - share) * s.pitch; }
    // More weight on one side drops that wing. Most of it is trimmed away within a few seconds; the last bit is left for the stick.
    if (this.side || this.lean) { this.lean += ((flying ? 0.85 * this.side * (trim + also) / b : 0) - this.lean) * Math.min(1, dt / 2); if (!this.side && Math.abs(this.lean) < 1e-6) this.lean = 0; }
    const aileron = (Ix * 1.6 * n.quick * ar * (n.roll_rate * s.roll - p) / (force * b) - this.lean - n.roll_damping * n.roll_rate * b2 * s.roll - n.roll_from_slip * beta - n.roll_from_yaw * b2 * r) / n.roll_power;
    const home = Math.max(0, n.yaw_from_slip), away = Math.min(0, n.yaw_from_slip), slide = (beta - this.beta0) / dt; this.beta0 = beta;
    const qy = n.quick * ay, swing = qy * qy * (beta + 0.14 * s.yaw) + Math.min(8, 1.4 * Math.sqrt(qy * qy + home * force * b / Iz)) * clamp(slide, -5, 5);
    const rudder = (Iz * swing / (force * b) + 0.14 * home * s.yaw - away * beta - n.yaw_damping * b2 * r - n.yaw_from_roll * b2 * p) / n.yaw_power;
    // Rolling on its wheels, stick back lifts the nose, but never so far that the tail scrapes.
    const lifts = s.pitch > 0 ? Math.min(s.pitch, (quick * quick * (s.pitch * this.noseUp - this.pitch) - 2 * quick * q) * Iy / (force * c * n.pitch_power) + s.pitch * 0.25) : s.pitch;
    const lag = Math.min(1, 25 * dt), go = (k, to, sec) => { pos[k] += clamp(to - pos[k], -dt / sec, dt / sec); };
    pos.pitch += (clamp(flying ? elevator : lifts, -1, 1) - pos.pitch) * lag; pos.slow += (pos.pitch - pos.slow) * Math.min(1, 2 * dt);
    pos.roll += (clamp(flying ? aileron : s.roll, -1, 1) - pos.roll) * lag; pos.yaw += (clamp(flying ? rudder : s.yaw, -1, 1) - pos.yaw) * lag;
    go('flaps', s.flaps, 4); go('brake', s.brake, 1.5); if (n.wheels_up) go('gear', s.gear, 5);

    // ---- the air
    const CL = wing + n.flap_lift * pos.flaps + n.pitch_lift * pos.pitch, CD = along(n.skin_drag, mach) + n.drag_of_lift * CL * CL + along(n.stall_drag, alpha) + beta * beta + n.gear_drag * pos.gear + n.flap_drag * pos.flaps + n.brake_drag * pos.brake + this.carried.drag / S * rise(mach);
    const CY = n.side_slope * beta + n.yaw_side * pos.yaw, ca = Math.cos(alpha), sa = Math.sin(alpha), cb = Math.cos(beta), sb = Math.sin(beta), Q = 0.5 * sky.rho * V * V * S;
    const F = [Q * (-CD * ca * cb - CY * ca * sb + CL * sa) + push, Q * (-CD * sb + CY * cb), Q * (-CD * sa * cb - CY * sa * sb - CL * ca)];
    const air0 = [F[0] - push, F[1], F[2]], off = [n.neutral - this.cg[1], -this.side, 0];
    const M = cross(off, air0);
    M[0] += Q * b * (n.roll_from_slip * beta + n.roll_damping * b2 * p + n.roll_from_yaw * b2 * r + n.roll_power * pos.roll) + pull[0];
    M[1] += Q * c * (n.pitch_at_zero + n.pitch_damping * c2 * q + n.pitch_power * pos.pitch + n.flap_pitch * pos.flaps) + pull[1];
    M[2] += Q * b * (n.yaw_from_slip * beta + n.yaw_damping * b2 * r + n.yaw_from_roll * b2 * p + n.yaw_power * pos.yaw) + pull[2];
    let lift = CL; if (this.lost.surfaces.length) { const less = missing(n, this.lost.surfaces, { alpha, beta, w: [p, q, r], V, pos, off, CL }); for (let i = 0; i < 3; i++) { F[i] -= Q * less.F[i]; M[i] -= Q * less.M[i]; } lift += less.F[2]; }
    this.alpha = alpha; this.beta = beta; this.mach = mach; this.speed = V; this.drag = Q * CD; this.lift = Q * lift; this.climb = climb; this.stalled = V > 5 && wing > 0 && alpha > (n.most_lift - n.lift_at_zero) / n.lift_slope;

    // ---- the ground
    let touching = false; const down = back(this.q, [0, 0, 1]);
    const contact = (at, spring, damping, roll, steer, brake, hard) => {
      const a = this.arm(at), o = add(this.p, out(this.q, a)), under = this.ground(o[0], o[1]).h + o[2];
      if (under <= 0) return 0;
      const vb = add([u, v, w], cross(this.w, a)), sink = dot(vb, down), N = clamp(spring * under + damping * sink, 0, 12 * W);
      if (!N) return under;
      // Along the ground: the way the wheel rolls, and across it.
      const turnBy = steer * 0.6 * s.yaw * clamp(1 - V / 90, 0.06, 1), f = norm(sub([Math.cos(turnBy), Math.sin(turnBy), 0], scale(down, dot([Math.cos(turnBy), Math.sin(turnBy), 0], down)))), side = cross(down, f);
      const vf = dot(vb, f), vs = dot(vb, side), grip = hard ? 0.5 : 0.8, soft = x => clamp(x / 0.4, -1, 1);
      const fx = -soft(vf) * N * (hard ? 0.45 : roll + (0.45 - roll) * brake), fy = -soft(vs) * N * grip, k = Math.min(1, grip * N / Math.max(1e-6, Math.hypot(fx, fy)));
      const f3 = add(scale(down, -N), add(scale(f, fx * k), scale(side, fy * k))), m = cross(a, f3); for (let i = 0; i < 3; i++) { F[i] += f3[i]; M[i] += m[i]; }
      return under;
    };
    const was = this.onGround, sinks = this.v[2];
    if (h < this.ground(this.p[0], this.p[1]).h + 40) {
      if (pos.gear > 0.95) for (const x of this.wheels) if (contact(x.at, x.spring, x.damping, x.rolling, x.steers ? 1 : 0, x.brakes ? s.wheelBrake : 0, false) > 0) touching = true;
      if (touching && !was) { this.touch = { sink: sinks, speed: V, time: this.time }; if (sinks > 9 || !this.ground(this.p[0], this.p[1]).hard && V > 60) this.crash(sinks > 9 ? 'It came down too hard.' : 'The ground there is too rough.'); }
      for (const x of this.corners) if (contact(x, W / 0.05, 0.7 * Math.sqrt(W / 0.05 * this.mass), 0.4, 0, 0, true) > 0.02) { if (V > 45 || sinks > 6) this.crash('It hit the ground.'); touching = true; }
    }
    this.onGround = touching; this.g = -F[2] / W;

    // ---- on it goes
    const acc = add(out(this.q, scale(F, 1 / this.mass)), [0, 0, G]); this.v = add(this.v, scale(acc, dt)); this.p = add(this.p, scale(this.v, dt));
    const spin = [(M[0] - (Iz - Iy) * q * r) / Ix, (M[1] - (Ix - Iz) * p * r) / Iy, (M[2] - (Iy - Ix) * p * q) / Iz]; this.w = add(this.w, scale(spin, dt)).map(x => clamp(x, -12, 12));
    const [p2, q2, r2] = this.w, o = this.q, d = times(o, [0, p2, q2, r2]); this.q = unit(o.map((x, i) => x + 0.5 * dt * d[i])); this.time += dt; this.angles();
    if (n.holds > 0 && !this.torn) { this.strain = !touching && Math.abs(this.g) > n.holds ? this.strain + dt : 0; if (this.strain > 0.08) this.tear(); }
    if (!this.p.every(Number.isFinite) || !this.v.every(Number.isFinite)) this.crash('The numbers of this plane don\'t fly.');
  }

  /** The stick as the plane feels it: a design can have its movements spread over a moment (the nose and the roll, as in the game). */
  felt(dt) {
    const s = this.stick, T = this.n.smoothing || 0; if (!(T > 0)) return s;
    const h = this.hand, w = 2 / Math.max(0.02, T); for (const [k, d] of [['pitch', 'dp'], ['roll', 'dr']]) { h[d] += ((s[k] - h[k]) * w * w - 2 * w * h[d]) * dt; h[k] += h[d] * dt; }
    return { ...s, pitch: h.pitch, roll: h.roll };
  }

  crash(why) { if (!this.crashed) this.crashed = why; }

  /** Pulled harder than the wing holds: the weakest wing goes, on the side that sinks in a roll first (it carries more), and the rest flies on as well as it can. */
  tear() {
    const n = this.n, had = this.lost.surfaces, weak = pieces(n).filter(p => p.surface?.holds > 0 && p.surface.holds < n.holds + 0.01 && !had.includes(p.surface)), side = this.w[0] < 0 ? -1 : 1;
    const it = weak.find(p => p.surface.side === side) || weak[0], why = `${it ? it.name : 'The wing'}: broke off at ${Math.abs(this.g).toFixed(1)} g. It holds ${n.holds.toFixed(1)} g.`;
    if (!it) return this.crash(why);
    this.lose([...this.lostKeys, it.key]); this.torn = { key: it.key, side: it.surface.side, g: this.g, time: this.time, why, surfaces: this.lost.surfaces.filter(s => !had.includes(s)) };
  }

  /** Whether this flight is lost: on the ground in pieces, or a wing short. */
  get over() { return !!(this.crashed || this.torn); }

  angles() {
    const [w, x, y, z] = this.q; this.roll = Math.atan2(2 * (w * x + y * z), 1 - 2 * (x * x + y * y)); this.pitch = Math.asin(clamp(2 * (w * y - z * x), -1, 1)); this.heading = Math.atan2(2 * (w * z + x * y), 1 - 2 * (y * y + z * z));
  }

  /** What a pilot reads: speeds in m/s, angles in radians. */
  read() {
    this.angles(); const h = -this.p[2]; this.height = h; this.above = h - this.ground(this.p[0], this.p[1]).h;
    const [u, v, w] = back(this.q, this.v); this.body = { u, v, w }; this.speed = Math.hypot(...this.v); this.mach = this.speed / air(h).a; this.sink = this.v[2]; return this;
  }
}

// ---- vectors and turns (w, x, y, z)
export const add = (a, b) => [a[0] + b[0], a[1] + b[1], a[2] + b[2]], sub = (a, b) => [a[0] - b[0], a[1] - b[1], a[2] - b[2]], scale = (a, k) => [a[0] * k, a[1] * k, a[2] * k];
export const dot = (a, b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2], cross = (a, b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];
const norm = a => scale(a, 1 / Math.max(1e-9, Math.hypot(...a))), unit = q => { const l = Math.hypot(...q) || 1; return q.map(x => x / l); };
export const times = (a, b) => [a[0] * b[0] - a[1] * b[1] - a[2] * b[2] - a[3] * b[3], a[0] * b[1] + a[1] * b[0] + a[2] * b[3] - a[3] * b[2], a[0] * b[2] - a[1] * b[3] + a[2] * b[0] + a[3] * b[1], a[0] * b[3] + a[1] * b[2] - a[2] * b[1] + a[3] * b[0]];
export const turn = (axis, angle) => { const s = Math.sin(angle / 2); return [Math.cos(angle / 2), axis[0] * s, axis[1] * s, axis[2] * s]; };
/** From the plane's axes into the world's, and back. */
export const out = (q, v) => { const u = [q[1], q[2], q[3]], t = scale(cross(u, v), 2); return add(add(v, scale(t, q[0])), cross(u, t)); };
export const back = (q, v) => out([q[0], -q[1], -q[2], -q[3]], v);
export { RAD, G };
