// Flies a plane through set manoeuvres without drawing anything, and says how it did next to the app's own numbers.
import { Flight, air, G } from './sim.js';

const DEG = 180 / Math.PI, clamp = (v, a, b) => Math.max(a, Math.min(b, v));

/** Keeps the wings at a bank and the height, with the stick alone. */
function hold(f, bank, height) {
  let e = bank - f.roll; if (e > Math.PI) e -= 2 * Math.PI; if (e < -Math.PI) e += 2 * Math.PI;
  f.stick.roll = clamp(e * 2.5 - f.w[0] * 0.5, -1, 1);
  if (height == null) return;
  const up = clamp((height - f.height) * 0.06, -0.12 * f.speed, 0.12 * f.speed) + f.v[2], n = clamp((1 + 0.12 * up) / Math.max(0.12, Math.cos(f.roll)), -1, f.n.g_most), level = Math.min(2, 1 / Math.max(0.2, Math.cos(f.roll)));
  f.stick.pitch = Math.abs(bank) < 1 ? clamp((n - level) / Math.max(1, f.n.g_most - level), -1, 1) : clamp((n - Math.cos(f.roll)) / Math.max(1, f.n.g_most - Math.cos(f.roll)), -1, 1);
}
const ready = (n, at, wait = 0) => {
  const f = new Flight(n); f.start({ height: 100, speed: 100, throttle: 1, fuel: 0.5, ...at });
  for (const e of f.engines) { e.run = f.stick.throttle ? 1 : e.e.idle; e.wet = f.stick.throttle >= 1 && e.e.wet ? 1 : 0; }
  if (wait) f.run(wait); return f;
};
const fill = f => { f.fuel = f.n.fuel_kg * 0.5; };   // the app's numbers count with half fuel

/** The fastest it flies level at a height. */
export function topSpeed(n, height, guess) {
  let last = 0; const f = ready(n, { height: height = Math.max(60, height), speed: Math.max(40, guess * 0.93) });
  for (let t = 0; t < 900; t += 0.25) {
    hold(f, 0, height); f.run(0.25); fill(f); if (f.over) return 0;
    if (t % 10 === 0) { if (t > 20 && Math.abs(f.speed - last) < 0.03) break; last = f.speed; }
  }
  return f.speed;
}

/** The slowest it carries itself level: engines idle, height held, until it sinks away. */
export function slowest(n) {
  const f = ready(n, { height: 1000, speed: n.expected.stall * 1.45, throttle: 0, fuel: 1 }); let low = f.speed;
  for (let t = 0; t < 240; t += 0.05) { hold(f, 0, 1000); f.fuel = n.fuel_kg; f.run(0.05); if (f.over) return 0; if (f.height < 997 || f.v[2] > 2.5) break; low = Math.min(low, f.speed); }
  return low;
}

/** What is left over for climbing at a speed (m/s): how fast it would gain height, from how fast it gains speed flying level. */
export function spare(n, speed, height = 0, bank = 0, armed = false) {
  const f = ready(n, { height: height + 60, speed, armed }); let v0 = 0;
  for (let t = 0; t < 2.5; t += 0.05) { hold(f, bank, height + 60); f.run(0.05); if (t < 1.499) v0 = f.speed; }
  return (f.speed - v0) / 1 * f.speed / G + -f.v[2];
}

/** The best turn it holds at this speed without slowing down (degrees a second). */
export function holdsTurn(n, speed) {
  let lo = 0, hi = Math.acos(1 / Math.max(1.05, n.g_most)), rate = 0;
  for (let i = 0; i < 9; i++) {
    const bank = (lo + hi) / 2, f = ready(n, { height: 300, speed }); let a = 0, b = 0, h0 = 0, turned = 0, last = 0;
    for (let t = 0; t < 9; t += 0.05) {
      // The throttle keeps the speed: a turn it could hold and still gain speed counts at this speed, not at a faster one.
      hold(f, bank, 300); f.stick.throttle = f.speed > speed ? 0.9 * clamp(1 - (f.speed - speed) / 3, 0, 1) : 1; f.run(0.05); fill(f); if (f.over) break;
      if (Math.abs(t - 5) < 0.026) { a = f.speed; h0 = f.height; turned = 0; } else { let d = f.heading - last; if (d < -Math.PI) d += 2 * Math.PI; if (d > Math.PI) d -= 2 * Math.PI; turned += d; } last = f.heading; b = f.speed;
    }
    const energy = f.over ? -1 : (b * b - a * a) / (2 * G) + (f.height - h0);
    if (energy >= 0 || f.speed > speed * 0.995 && f.height - h0 > -3) { lo = bank; rate = turned / 3.95 * DEG; } else hi = bank;
  }
  return rate;
}

/** The quickest turn for a moment, stick all the way back (degrees a second), and the most g on the way. */
export function quickTurn(n, speed) {
  const f = ready(n, { height: 300, speed }); let best = 0, g = 0;
  for (let t = 0; t < 1.2; t += 0.02) { hold(f, 1.45, null); f.run(0.02); }
  for (let t = 0; t < 2.5; t += 0.02) { hold(f, 1.45, null); f.stick.pitch = 1; const v0 = f.v.slice(); f.run(0.02); fill(f); if (f.over) break;
    const c = Math.hypot(v0[1] * f.v[2] - v0[2] * f.v[1], v0[2] * f.v[0] - v0[0] * f.v[2], v0[0] * f.v[1] - v0[1] * f.v[0]) / (Math.hypot(...v0) * f.speed);
    if (t > 0.4) best = Math.max(best, Math.asin(Math.min(1, c)) / 0.02 * DEG); g = Math.max(g, f.g); }
  return { rate: best, g };
}

/** The fastest roll with the stick all the way over (degrees a second). */
export function rolls(n, speed) { const f = ready(n, { height: 1500, speed }, 0.5); let p = 0; f.stick.roll = 1; for (let t = 0; t < 3; t += 0.05) { f.run(0.05); p = Math.max(p, f.w[0]); } return p * DEG; }

/** From standing still to the wheels off the ground, full throttle: metres. The shorter of two take-offs, with flaps and without. */
export function takeOff(n, armed = false) { const ways = [0, 1].map(flaps => rollOut(n, flaps, armed)), up = ways.filter(w => w.m > 0); return up.length ? up.reduce((a, b) => (b.m < a.m ? b : a)) : ways[0]; }
function rollOut(n, flaps, armed) {
  const f = new Flight(n); f.start({ throttle: 1, armed }); const lift = n.expected.stall * 0.9 * f.heavier; let t = 0; f.stick.flaps = flaps;
  for (; t < 120; t += 0.05) { f.stick.roll = clamp(-f.roll * 2, -1, 1); f.stick.yaw = clamp(-f.heading * 4 - f.w[2] * 2, -1, 1); f.stick.pitch = f.speed > lift ? clamp(0.6 + (0.2 - f.pitch) * 2, 0, 1) : 0; f.run(0.05); if (f.over) return { m: 0, t, why: f.over }; if (!f.onGround && f.above > 1.5 + (f.cg[0] - Math.min(...n.wheels.map(w => w.at[1])))) break; }
  return { m: Math.hypot(f.p[0], f.p[1]), t, speed: f.speed, side: f.p[1] };
}

/** What there is to measure, one by one: [{ name, unit, app, fly() }]; app: what the app's own numbers say. */
export function measures(n) {
  const x = n.expected; return [
    { id: 'top_low', name: 'Top speed, low', unit: 'km/h', app: x.top_low * 3.6, fly: () => topSpeed(n, 60, x.top_low) * 3.6 },
    { id: 'top', name: `Top speed at ${Math.round(x.top_at / 100) / 10} km`, unit: 'km/h', app: x.top * 3.6, fly: () => topSpeed(n, x.top_at, x.top) * 3.6 },
    { id: 'climb', name: 'Climb, low', unit: 'm/s', app: x.climb, fly: () => spare(n, x.climb_speed) },
    { id: 'turn', name: 'Turn it can hold', unit: '°/s', app: x.turn, fly: () => holdsTurn(n, x.turn_speed) },
    { id: 'quick_turn', name: 'Quickest turn', unit: '°/s', app: x.quick_turn, fly: () => quickTurn(n, x.corner).rate },
    { id: 'stall', name: 'Slowest it flies', unit: 'km/h', app: x.stall * 3.6, fly: () => slowest(n) * 3.6 },
    ...(x.run > 0 ? [{ id: 'run', name: 'Take-off run', unit: 'm', app: x.run, rough: true, fly: () => takeOff(n).m }] : []),   // (one that lifts straight up needs none)
    { id: 'roll', name: 'Roll', unit: '°/s', app: Math.min(n.roll_rate, n.roll_power / Math.max(0.01, -n.roll_damping) * 2 * x.corner / n.span) * DEG, rough: true, fly: () => rolls(n, x.corner) },
  ];
}
export const measureAll = n => measures(n).map(m => ({ ...m, flown: m.fly() }));
