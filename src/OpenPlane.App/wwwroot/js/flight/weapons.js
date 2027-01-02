// What the plane carries, used: picking a weapon, letting it go, and how it flies from there until it hits something or runs out. No drawing in here (shots.js does
// that), so it can be tested by numbers. The world is north, east, down in metres, as in sim.js. Nothing steers itself to a target: missiles keep the way they were fired.
import { air, add, sub, scale, dot, cross, out, rise, G } from './sim.js';

const clamp = (v, a, b) => (v < a ? a : v > b ? b : v), size = a => Math.hypot(a[0], a[1], a[2]), unit = a => scale(a, 1 / Math.max(1e-9, size(a)));
// The doors take a second each way and stay open a moment after the last one is out (the game's own time isn't known: an estimate from what it looks like).
const DOORS = 1, SHUT = 1.5, GAP = 0.25, STEP = 1 / 60;
/** A missile's fins carry no more than this times their area and the air's pressure; and how much drag that costs (as Munitions.cs). */
const MOST = 1.2, COSTS = 0.35, SPENT = 230;

/** What a weapon's drag and lift do to its speed (m/s2, without its own weight); way: the direction it wants to go, or null when it only falls. */
function pull(s, kg, p, v, way) {
  const sky = air(-p[2]), V = Math.max(1, size(v)), q = 0.5 * sky.rho * V * V, f = scale(v, 1 / V), most = Math.min(s.g_limit > 0 ? s.g_limit * G : 1e9, q * s.lift_m2 * MOST / kg);
  let side = [0, 0, 0], drag = s.drag_m2;
  if (way) {
    // Hold itself up against its weight, and turn towards the way it should go, as far as its fins can.
    const want = add(scale([0, 0, -1], G), scale(sub(way, f), V * 2)), across = sub(want, scale(f, dot(want, f))), a = size(across); if (a > 1e-6) side = scale(across, Math.min(a, most) / a);
    const cl = Math.min(a, most) * kg / (q * Math.max(1e-3, s.lift_m2)); drag += COSTS * s.lift_m2 * cl * cl;
  }
  return add(side, scale(f, -q * drag * rise(V / sky.a) / kg));
}
/** The way a glide bomb takes: as flat as it can hold (its best glide), straight ahead. */
function glides(s, v) { const cl = Math.sqrt(s.drag_m2 / (COSTS * s.lift_m2)), down = clamp(2 * s.drag_m2 / (s.lift_m2 * cl) * 1.05, 0.08, 0.6), flat = Math.hypot(v[0], v[1]); return flat < 1 ? null : unit([v[0] / flat, v[1] / flat, down]); }

/** One step of a weapon on its own: { p, v, age, lit, kg, way, s }. */
function fly(x, dt) {
  const s = x.s; let push = 0, kg = s.round_kg; x.age += dt;
  if (x.age > x.wait) { let t = x.age - x.wait; for (const [thrust, burn, fuel] of s.motors) { const part = clamp(t / burn, 0, 1); kg -= fuel * part; if (t > 0 && t < burn) push = thrust; t -= burn; } }
  kg = Math.max(kg, 0.2 * s.round_kg); x.lit = push > 0;
  const way = s.kind === 'glide' ? glides(s, x.v) : s.motors.length && s.kind !== 'rockets' ? (x.age > x.wait ? x.way : null) : null, a = add(pull(s, kg, x.p, x.v, way), [0, 0, G]), all = push ? add(a, scale(x.nose, push / kg)) : a;
  x.p = add(x.p, add(scale(x.v, dt), scale(all, dt * dt / 2))); x.v = add(x.v, scale(all, dt));
  // Too slow to be held up any more, a burnt-out missile comes down.
  if (way && s.motors.length && !push && x.age > x.wait && size(x.v) < SPENT) x.way = null;
  // It turns into the wind, a little late; a missile keeps its nose on its way while it is pushed.
  const to = way && push ? x.way : unit(x.v); x.nose = unit(add(x.nose, scale(sub(to, x.nose), Math.min(1, dt * (x.lit ? 6 : 2.5)))));
}

const NEAR = 35;
/** How near is a hit on the ground (m): nobody has to be a sharpshooter here. */
export const reach = s => 8 + 4 * Math.cbrt(Math.max(1, s.warhead_kg));

/** Something to aim at: four places in the grass left of the runway's far end, and a balloon half a kilometre up that drifts slowly round in a circle. */
export class Range {
  constructor(ground = () => ({ h: 0 })) { this.ground = ground; this.reset(); }
  reset() {
    this.time = 0; this.all = [2500, 2800, 3100, 3400].map(n => ({ p: [n, -150, -this.ground(n, -150).h], size: 6, rounds: 0, hit: false })); this.all.push({ air: true, p: [0, 0, 0], size: 10, rounds: 0, hit: false }); this.run(0);
  }
  run(dt) { this.time += dt; const a = this.time * 0.01, t = this.all[this.all.length - 1]; t.p = [4200 + 600 * Math.cos(a), -700 + 600 * Math.sin(a), -this.ground(4200, -700).h - 500]; }
  get hits() { return this.all.filter(t => t.hit).length; }
  /** A weapon takes a target with one hit, rounds need a few. */
  take(t, round) { if (t.hit) return false; if (round && ++t.rounds < 4) return false; return t.hit = true; }
  /** Whether this step of its way brings a missile or a round to the balloon: the place, or null. (A missile that passes close by goes off there, as its fuse would.) */
  meets(was, now, x) {
    const t = this.all.find(q => q.air); if (!t || t.hit || x.s && !x.s.motors.length) return null; const d = sub(now, was), k = clamp(dot(sub(t.p, was), d) / Math.max(1e-9, dot(d, d)), 0, 1), at = add(was, scale(d, k));
    if (size(sub(t.p, at)) > t.size + (x.s ? NEAR : 0)) return null; if (x.gun) return this.take(t, true) ? t.p : null; this.take(t); return t.p;
  }
  /** Something came down here: the target it took, or null. */
  lands(at, x) { for (const t of this.all) if (!t.air && !t.hit && Math.hypot(at[0] - t.p[0], at[1] - t.p[1]) < t.size + (x.s ? reach(x.s) : 2) && this.take(t, !x.s)) return t; return null; }
}

export class Arms {
  /** @param f the flight (sim.js)  @param range what there is to aim at, or nothing */
  constructor(f, range = null) {
    this.f = f; this.range = range; const n = f.n, groups = this.groups = [];
    (n.stores || []).forEach((s, i) => { let g = groups.find(x => x.name === s.name && !x.guns); if (!g) groups.push(g = { name: s.name, kind: s.kind, stations: [] }); g.stations.push(i); });
    for (const gun of n.guns || []) { let g = groups.find(x => x.guns && x.name === gun.name); if (!g) groups.push(g = { name: gun.name, kind: 'gun', stations: [], guns: [] }); g.guns.push(gun); }
    this.reset();
  }

  /** As at the start of a flight. */
  reset() {
    for (const g of this.groups) { g.rounds = (g.guns || []).reduce((s, x) => s + x.rounds, 0); g.due = 0; }
    // (armed: there is something to fire or drop on this flight; without it nothing here does anything.)
    this.picked = 0; this.shots = []; this.rounds = []; this.events = []; this.firing = false; this.queue = 0; this.doors = 0; this.open = 0; this.last = -9; this.time = 0; this.says = ''; this.until = 0; this.shot = 0; this.spare = 0;
    this.range?.reset(); this.armed = this.groups.some(g => this.left(g)); if (!this.left(this.now)) this.next();
  }

  get now() { return this.groups[this.picked]; }
  /** How many are left of a group (what went with a lost wing is gone). */
  left(g) { return !g ? 0 : g.guns ? g.rounds : g.stations.reduce((s, i) => s + this.hangs(i), 0); }
  hangs(i) { const x = this.f.load[i]; return x && x.on !== false ? x.left : 0; }

  /** Takes the next weapon that isn't used up. */
  next() { const n = this.groups.length; for (let k = 1; k <= n; k++) { const i = (this.picked + k) % n; if (this.left(this.groups[i])) { this.picked = i; break; } } this.queue = 0; }

  say(text) { this.says = text; this.until = this.time + 2.5; }

  /** As in the game nothing leaves a plane that stands on the ground or has its wheels out. */
  get held() { const f = this.f; return f.crashed ? 'Crashed' : f.onGround ? 'Take off first' : f.n.wheels_up && f.pos.gear > 0.05 ? 'Wheels up first: press G' : ''; }

  /** Space goes down or up. One press lets one go; a gun and rockets go on as long as it is held. */
  trigger(down) {
    if (!down) { this.firing = false; return; }
    const g = this.now, no = this.held; if (!this.armed || this.f.crashed) return; if (no) return this.say(no); if (!this.left(g)) return this.say('Nothing left');
    this.firing = true; if (!g.guns) this.queue = Math.min(this.queue + 1, this.left(g));
  }

  /** The station to take next: the one that leaves the plane most even, side to side first. */
  choose(g) {
    const on = this.f.carried.at, zero = this.f.carried.kg * this.f.cg[1]; let best = -1, least = Infinity;
    for (const i of g.stations) if (this.hangs(i)) { const s = this.f.n.stores[i], k = Math.abs(on[0] - s.round_kg * s.at[0]) * 10 + Math.abs(on[2] - s.round_kg * s.at[2] - zero); if (k < least - 1e-6) { least = k; best = i; } }
    return best;
  }

  /** One from this station as it leaves: from where it hangs, with the plane's speed, pushed off its rack. */
  leaves(i) {
    const f = this.f, s = f.n.stores[i], a = f.arm(s.at), nose = out(f.q, [1, 0, 0]), down = out(f.q, [0, 0, 1]), rocket = s.kind === 'rockets';
    // What is fired from a bay or under the body lights its motor once it is clear.
    const clear = !rocket && (s.inside || Math.abs(s.at[0]) < 0.9), off = rocket ? 0 : clear ? 4 : s.motors.length ? 0.5 : 2;
    return { s, i, p: add(f.p, out(f.q, a)), v: add(add(f.v, out(f.q, cross(f.w, a))), scale(down, off)), age: 0, wait: rocket ? 0 : clear ? 0.5 : 0.12, way: nose, nose, up: scale(down, -1), lit: false };
  }
  /** Lets it go: the plane loses its weight. */
  drop(i) { const x = this.leaves(i); if (!this.f.release(i)) return null; this.shots.push(x); this.last = this.time; return x; }

  run(dt) {
    if (!this.armed) return; const f = this.f; this.time += dt; this.range?.run(dt); if (this.says && this.time > this.until) this.says = '';
    if (this.held && !f.crashed) { if (this.queue || this.firing) { this.queue = 0; this.firing = false; } } else if (f.crashed) { this.queue = 0; this.firing = false; }
    const g = this.now;
    // ---- what hangs on the stations
    if (g && !g.guns) {
      if (g.kind === 'rockets' && this.firing && !this.queue && this.time - this.last > GAP) this.queue = 1;
      if (this.queue && !this.left(g)) this.queue = 0;
    }
    const i = this.queue && g && !g.guns ? this.choose(g) : -1, bay = i >= 0 && f.n.stores[i].inside; if (bay) this.open = this.time + SHUT;
    this.doors = clamp(this.doors + (this.time < this.open ? dt : -dt) / DOORS, 0, 1);
    if (i >= 0 && this.time - this.last >= GAP && (!bay || this.doors >= 1)) { this.drop(i); this.queue--; if (bay) this.open = this.time + SHUT; if (!this.left(g) && !this.queue) { this.firing = false; this.next(); } }
    // ---- the gun
    if (g?.guns && this.firing && g.rounds > 0) {
      g.due += dt * g.guns.reduce((s, x) => s + x.per_minute, 0) / 60; const many = Math.min(Math.floor(g.due), 40, g.rounds); g.due -= Math.floor(g.due);
      for (let k = 0; k < many; k++) {
        const gun = g.guns[this.shot % g.guns.length], a = f.arm(gun.at), h = this.shot++, wide = 0.0018, way = unit(add([gun.way[2], gun.way[0], -gun.way[1]], [0, wide * Math.sin(h * 2.4) * Math.sqrt((h * 0.618) % 1), wide * Math.cos(h * 2.4) * Math.sqrt((h * 0.618) % 1)]));
        const v = add(add(f.v, out(f.q, cross(f.w, a))), scale(out(f.q, way), gun.muzzle)), x = { gun, p: add(f.p, out(f.q, a)), v, age: 0, seen: h % 3 === 0 };
        x.p = add(x.p, scale(sub(v, f.v), dt * k / many)); this.rounds.push(x);
      }
      g.rounds -= many; if (!g.rounds) { this.firing = false; this.next(); }
    }
    if (!this.shots.length && !this.rounds.length) return;
    for (let t = dt; t > 1e-9; t -= STEP) this.move(Math.min(t, STEP));
  }

  /** Everything in the air goes on by a small step; what meets the ground or runs out is done. */
  move(dt) {
    const f = this.f, land = (was, x) => {   // where it went into the ground
      const g = f.ground(x.p[0], x.p[1]).h, under = g + x.p[2]; if (under < 0) return null; const over = Math.max(0, -(f.ground(was[0], was[1]).h + was[2])), k = over / Math.max(1e-6, over + under); return add(was, scale(sub(x.p, was), k));
    };
    this.shots = this.shots.filter(x => {
      const was = x.p; fly(x, dt); const met = this.range?.meets(was, x.p, x), at = met || land(was, x);
      if (at) { if (met || this.range?.lands(at, x)) this.scored(); this.events.push({ p: at, kg: x.s.warhead_kg }); this.fell = { p: at, age: x.age, s: x.s }; return false; }
      return x.age < 180 && size(sub(x.p, f.p)) < 40000;
    });
    this.rounds = this.rounds.filter(x => {
      const was = x.p, V = size(x.v), sky = air(-was[2]), d = x.gun.caliber_mm / 1000, slow = 0.5 * sky.rho * V * 0.3 * Math.PI / 4 * d * d / x.gun.round_kg;
      const a = add(scale(x.v, -slow), [0, 0, G]); x.p = add(was, add(scale(x.v, dt), scale(a, dt * dt / 2))); x.v = add(x.v, scale(a, dt)); x.age += dt;
      const met = this.range?.meets(was, x.p, x), at = met || land(was, x);
      if (at) { const t = met ? { p: met } : this.range?.lands(at, x); if (t) { this.scored(); this.events.push({ p: t.p, kg: 12 }); } else if (x.seen) this.events.push({ p: at, kg: 0 }); return false; }
      return x.age < 4;
    });
  }

  scored() { const r = this.range, all = r.all.length; this.say(r.hits === all ? `All ${all} targets hit` : 'Hit'); }

  /** Where the picked bomb would come down for a press now: { p, age }, or null for anything else. */
  lands() {
    const g = this.now, f = this.f; if (!g || g.guns || g.kind !== 'bomb' && g.kind !== 'glide' || f.onGround || f.crashed) return null; const i = this.choose(g); if (i < 0) return null;
    const x = this.leaves(i); if (x.s.inside) x.p = add(x.p, scale(f.v, (1 - this.doors) * DOORS));   // (the doors open first, and the plane goes on meanwhile)
    for (let k = 0; k < 2400; k++) { const was = x.p; fly(x, 0.05); const under = f.ground(x.p[0], x.p[1]).h + x.p[2]; if (under >= 0) return { p: add(x.p, scale(sub(was, x.p), Math.min(1, under / Math.max(1e-6, x.p[2] - was[2])))), age: x.age }; } return null;
  }
}
