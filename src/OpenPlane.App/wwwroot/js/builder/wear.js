// Use and weather that know the plane: paint chipped off where the air and people's boots hit it, down to primer and bare metal, and grime that starts
// at a wheel well, a vent, a drain or an exhaust and is dragged back by the air. No three.js here, so node can run it too.
import { noise } from './camo.js';

const clamp = (v, a, b) => (v < a ? a : v > b ? b : v);
const smooth = (a, b, x) => { const t = clamp((x - a) / (b - a), 0, 1); return t * t * (3 - 2 * t); };
const METAL = [176, 180, 183], PRIMER = [112, 116, 94], STEEL = [96, 98, 99];

/** Small parts air or oil comes out of, by what the player or the parts list called them. */
const LEAKS = /vent|drain|louver|louvre|grille|outlet|scoop|exhaust|fuel|cap|breather|apu|chute|hinge/i;

/**
 * Where grime starts: [{ x (from the middle), y, z, r (how wide it starts), long (how far the air drags it), much, both, brown }].
 * Every number in metres; `under`: only on skin that looks down; `only`: 1 or -1, on that side alone (a part that has no mirrored copy).
 */
export function stainSources(spec) {
  const out = [], add = o => out.push({ r: 0.05, long: 1, much: 0.5, brown: 0.3, under: false, ...o });
  const off = (it, x) => ({ x: Math.abs(x), ...(it.mirror || Math.abs(x) < 0.05 ? {} : { only: Math.sign(x) }) });
  for (const g of spec.gear || []) {
    // Wheels throw water and rubber at the belly behind their bays.
    const [x, y, z] = g.position || [0, 0, 0], r = +g.wheel_radius_m || +g.wheel_radius || 0.3;
    add({ ...off(g, x), y: null, z: z - r * 0.6, r: 0.12 + r * 0.5, long: 1.6 + 2 * r, much: 0.8, under: true });
  }
  const pipes = (spec.shapes || []).some(s => !s.interior && /exhaust/i.test(s.name || ''));
  for (const e of spec.engines || []) {
    const [x, y, z] = e.position || [0, 0, 0], prop = e.type === 'prop';
    if (prop) { if (!pipes) add({ ...off(e, x), x: Math.abs(x) + 0.28, y: y - 0.1, z: z - 0.4, r: 0.07, long: 2.6, much: 0.8, brown: 0.5 }); add({ ...off(e, x), y: null, z: z - 0.5, r: 0.14, long: 3, much: 0.8, under: true, brown: 0.8 }); }
    else add({ ...off(e, x), y: null, z: z + 1.4, r: 0.14, long: 2.2, much: 0.75, under: true, brown: 0.7 });
  }
  for (const s of spec.shapes || []) {
    if (s.interior || !LEAKS.test(s.name || '')) continue;
    const k = Math.max(...(s.scale || [1, 1, 1]).map(Math.abs)); let half = 0; for (const v of s.vertices || []) half = Math.max(half, Math.abs(v[0]) * k);
    if (half > 0.6) continue;
    const [x, y, z] = s.position || [0, 0, 0];
    // An exhaust smokes the skin far behind it, from where the pipe ends.
    if (/exhaust/i.test(s.name)) { let end = 0; for (const v of s.vertices || []) end = Math.min(end, v[2] * Math.abs(s.scale?.[2] ?? 1)); add({ ...off(s, x), y, z: z + end * 0.8, r: Math.max(0.04, half * 0.9), long: 1.2 + 9 * half, much: 1, brown: 0.35 }); continue; }
    add({ ...off(s, x), y, z, r: Math.max(0.02, half * 0.8), long: 0.5 + 3 * half, much: 0.6 });
  }
  // A body called an exhaust smokes as well, from before its end, so that what it sits on gets its share.
  for (const b of spec.fuselages || []) {
    if (!/exhaust/i.test(b.name || '') || !b.rings?.length) continue;
    const [x, y, z] = b.position || [0, 0, 0], end = Math.min(...b.rings.map(q => +q.z || 0)), half = Math.max(...b.rings.map(q => +q.width || 0)) / 2;
    add({ ...off(b, x), y, z: z + Math.min(0, end) * 0.35, r: Math.max(0.05, half * 1.2), long: 1.2 + 9 * half, much: 1, brown: 0.35 });
  }
  for (const d of spec.openings || []) { const [x, y, z] = d.position || [0, 0, 0]; if (d.kind === 'hole') add({ ...off(d, x), y, z, r: (d.width_m || 0.2) * 0.4, long: 0.9, much: 0.5 }); }
  return out;
}

/** How much grime lies at a place, 0..1, and how brown it is: { dark, brown }. */
export function grime(sources, x, y, z, ny, out) {
  let dark = 0, brown = 0;
  const ax = Math.abs(x);
  for (const s of sources) {
    const back = s.z - z; if (back < -s.r || back > s.long) continue;
    const down = s.under ? smooth(0.1, -0.45, ny) : 1; if (!down) continue;
    // It wanders a little and spreads as it goes, in threads, not as a smooth fan.
    const t = Math.max(0, back) / s.long, side = (s.only ? x * s.only : ax) - s.x + (noise(s.x * 7 + s.z, back * 1.3, 3, 71) - 0.5) * 0.12 * t, d = s.y == null ? Math.abs(side) : Math.hypot(side, y - s.y);
    const wide = s.r * (1 + 1.4 * t) + 0.015; if (d > wide * 1.6) continue;
    const thread = 0.35 + 0.65 * noise(ax * 42, y * 42, z * 1.1, 83), v = s.much * down * smooth(wide * 1.6, wide * 0.25, d) * (1 - t) ** 1.3 * thread * smooth(-s.r, s.r * 0.6, back);
    if (v > dark) { dark = v; brown = s.brown; }
  }
  out.dark = dark; out.brown = brown;
  return out;
}

/**
 * Whether the paint is off at a place: `c` gets the colour under it and the answer is how much of that shows (0..1). `s` is what skinAt says of it;
 * nz: how much the skin faces the air; much: 0 none to 2 a wreck.
 */
export function chipped(c, s, x, y, z, ny, nz, much) {
  if (much <= 0) return 0;
  // Where it goes first: the very front of wings and noses, the rims people pull open, the walkway, skin that meets the air head on.
  const front = s.front < 0.5 ? Math.exp(-s.front / (s.wing ? 0.028 : 0.05)) : 0, air = smooth(0.62, 0.98, nz) * 0.75, rim = s.screw > 0 ? 0.3 * s.screw : Math.min(0.42, s.line * (s.bold ?? 1) * 0.55);
  let a = Math.max(front, air, s.foot * 0.42 * (ny > 0 ? 1 : 0)) + rim * 0.55;
  if (a < 0.06) return 0;
  a *= 0.35 + 0.42 * much;
  // In patches, not evenly: some panels are fine and the next one is bare.
  const patch = noise(x * 2.2 + 5, y * 2.2, z * 1.5, 113), fine = noise(x * 46, y * 46, z * 30, 127) * 0.6 + noise(x * 118, y * 118, z * 90, 131) * 0.4;
  const v = a * (0.45 + 0.95 * patch) + (fine - 0.5) * 0.62, core = smooth(0.475, 0.52, v), rimOf = smooth(0.44, 0.475, v);
  if (rimOf <= 0) return 0;
  const m = noise(x * 13, y * 13, z * 9, 139), metal = s.wing || nz < 0.8 ? METAL : STEEL;
  for (let i = 0; i < 3; i++) c[i] = PRIMER[i] + (metal[i] * (0.88 + 0.2 * m) - PRIMER[i]) * core;
  return rimOf;
}
