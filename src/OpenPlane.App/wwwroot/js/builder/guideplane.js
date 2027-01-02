// What the guide's picks make (builder/guide.js): from { kind, wing, size, engine, far, seat, weapons } to a plane. It starts from the finished starting
// plane every time and uses the builder's own functions, so nothing adds up and every result is an ordinary part that can be changed later.
import { api } from '../api.js';
import { buildWing, quadArea, isPropEngine, vec } from './geometry.js';
import { OUTLINES, sizeStations } from './wingstations.js';
import { mainWing, widenIntakes } from './tips.js';
import { stretches, wingSpot } from './seat.js';
import { startMunition, stationKind } from './munitions.js';

const DEG = Math.PI / 180, R = (v, d = 1000) => Math.round(v * d) / d, copy = o => JSON.parse(JSON.stringify(o));

// ---------------------------------------------------------------- what can be picked

/** The starting planes; `wing`, `engine`, `far` and `seat` (none: a cockpit of its own): which cards, and which place of the engine's slider, stand for what it has already; `weapons`: what it starts with, where that is not a bit of both; `jets`: what its engine builder is asked besides the card; `furthest`: how far its engine goes towards distance (more, and it is too weak for the runway with a small wing); `scheme`: what its own paint looks like, for a wing that is another one (none: its main colour). */
export const KINDS = {
  fighter: { name: 'Fighter', says: 'Fast and agile', plane: 'My first jet', wing: 'swept', engine: 'burner', far: 0.65, seat: 'screens',
    scheme: { type: 'blotch', colors: ['#808b84', '#404b4a'], size: 2.4, soft: 0.1, belly: '#a9b2b2' } },
  trainer: { name: 'Trainer', says: 'Slow and forgiving', plane: 'My first trainer', wing: 'straight', engine: 'turboprop', seat: 'screens', weapons: 'none',
    scheme: { type: 'solid', colors: ['#e2a01c'], size: 2, soft: 0, belly: null } },
  strike: { name: 'Strike jet', says: 'Strong, hits ground targets', plane: 'My first strike jet', wing: 'swept', engine: 'burner', far: 0.4, seat: 'screens',
    scheme: { type: 'blotch', colors: ['#b0976d', '#684a30'], size: 3.1, soft: 0, belly: '#a6b3b6' } },
  bomber: { name: 'Bomber', says: 'Big, carries a lot', plane: 'My first bomber', wing: 'long', engine: 'calm', far: 0.5, seat: 'screens', jets: { use: 'bomber', year: 1995 }, furthest: 0.75,
    scheme: { type: 'blotch', colors: ['#5d6e7c', '#46545f'], size: 5.2, soft: 0, belly: '#bcc3c3' } },
};

const controls = (flap, aileron) => [{ type: 'flap', edge: 'trailing', from_pct: flap[0], to_pct: flap[1], chord_pct: 24 }, { type: 'aileron', edge: 'trailing', from_pct: aileron[0], to_pct: aileron[1], chord_pct: 25 }];
/** A plain wing: `wide` against the one it had, `tip` against its root, its front edge swept by `sweep`. The area is set afterwards. */
const plain = (w, was, { wide, tip, sweep, thick = 1 }) => { w.span = was.span * wide; w.root_chord = 2 * was.area / (w.span * (1 + tip)); w.tip_chord = w.root_chord * tip; w.sweep_deg = sweep; w.thickness_ratio = R(Math.min(0.14, was.thick * thick), 1e4); };
/** The six wings: name, what it means, its picture's path, and how it is made from the one the plane has. */
export const WINGS = {
  swept: { name: 'Swept', says: 'Good at everything', path: 'M50 24 L92 42 L92 48 L50 41 L8 48 L8 42Z', run: (w, was) => { plain(w, was, { wide: 1, tip: 0.33, sweep: 41 }); w.surfaces = controls([7, 55], [58, 92]); } },
  delta: { name: 'Delta', says: 'Fast and strong', area: 1.15, path: 'M50 16 L90 47 L90 50 L10 50 L10 47Z', run: (w, was) => { plain(w, was, { wide: 0.96, tip: 0.09, sweep: 0, thick: 0.8 }); w.sweep_deg = R(Math.atan2((w.root_chord - w.tip_chord) * 0.97, w.span) / DEG, 100); w.surfaces = controls([8, 46], [49, 88]); } },
  straight: { name: 'Straight', says: 'Slow and gentle', area: 1.15, path: 'M50 27 L97 29 L97 36 L50 40 L3 36 L3 29Z', run: (w, was) => { plain(w, was, { wide: 1.06, tip: 0.55, sweep: 7, thick: 2.2 }); w.surfaces = controls([7, 55], [58, 93]); } },
  ellipse: { name: 'Rounded', says: 'Turns very tight', area: 1.25, path: 'M50 24 C72 24 96 28 97 33 C94 40 72 42 50 42 C28 42 6 40 3 33 C4 28 28 24 50 24Z', run: (w, was) => { plain(w, was, { wide: 1.24, tip: 0.5, sweep: 0, thick: 1.5 }); OUTLINES.ellipse[1](w); w.surfaces = controls([7, 50], [53, 86]); } },
  double: { name: 'Double delta', says: 'Fast and nimble', area: 1.1, path: 'M50 10 L64 30 L90 47 L90 50 L10 50 L10 47 L36 30Z', run: (w, was) => { plain(w, was, { wide: 1, tip: 0.3, sweep: 50 }); OUTLINES.arrow[1](w); w.surfaces = controls([8, 41], [44, 88]); } },
  long: { name: 'Long', says: 'Flies far on little fuel', area: 1, path: 'M50 26 L99 38 L99 42 L50 37 L1 42 L1 38Z', run: (w, was) => { plain(w, was, { wide: 1.4, tip: 0.4, sweep: 24, thick: 1.5 }); w.surfaces = controls([6, 58], [61, 94]); } },
};
export const SIZE = { min: 0.75, max: 1.35, usual: 1 }, FAR = { min: 0, max: 1, usual: 0.3 };

const jets = [
  ['burner', 'Afterburner', 'Very fast, very thirsty', { use: 'fighter', afterburner: true, nozzle: 'round' }, 'Jet with afterburner'],
  ['calm', 'No afterburner', 'Slower, light and calm', { use: 'fighter', afterburner: false, nozzle: 'round' }, 'Jet without afterburner'],
  ['moving', 'Moving nozzle', 'Swings the nose round when slow', { use: 'fighter', afterburner: true, nozzle: 'moving', year: 2015 }, 'Jet with a moving nozzle'],
];
const shafts = [
  ['piston', 'Piston engine', 'Like a racing car, light', { kind: 'piston', use: 'racer', year: 1950 }, 'Piston engine'],
  ['turboprop', 'Turboprop', 'Strong and smooth', { kind: 'turboprop', use: 'fighter', year: 1995 }, 'Turboprop'],
];
export const hasProps = s => (s.engines || []).length > 0 && s.engines.every(isPropEngine);
export const enginesFor = s => (hasProps(s) ? shafts : jets);

export const SEATS = {
  own: { name: 'As it comes', says: 'Made for this plane', kit: null },
  dials: { name: 'Round dials', says: 'Like the old jets', kit: 'analog-jet' },
  screens: { name: 'Big screens', says: 'Like the newest jets', kit: 'glass' },
  strike: { name: 'Ground attack', says: 'Made to find targets', kit: 'strike' },
};
export const seatsFor = kind => Object.entries(SEATS).filter(([id]) => id !== 'own' || !KINDS[kind].seat);

/** Which weapon goes on the i-th pair of stations (-1: a single one in the middle): the first of these it may carry. `mix` is what the plane comes with, if that is anything. */
export const LOADS = {
  none: { name: 'Nothing', says: 'Light and easy to fly', wants: () => [] },
  mix: { name: 'A bit of both', says: 'For the air and the ground', wants: i => (i >= 0 && i % 2 === 0 ? ['ir', 'radar', 'ground', 'bomb'] : ['bomb', 'ground', 'ir']) },
  dogfight: { name: 'Dogfight', says: 'Heat seekers, close up', wants: () => ['ir', 'radar'] },
  far: { name: 'Long range', says: 'Radar missiles hit from afar', wants: () => ['radar', 'ir'] },
  ground: { name: 'Ground attack', says: 'Missiles and bombs for tanks', wants: i => (i > 0 && i % 2 ? ['ground', 'bomb', 'ir'] : ['bomb', 'ground', 'ir']) },
};
/** The loads a plane's stations can really take. */
export function loadsFor(s, kind) {
  const can = (...kinds) => kinds.some(k => (s.hardpoints || []).some(h => (h.allows || []).includes(stationKind({ kind: k })))), air = can('ir', 'radar'), ground = can('bomb', 'ground');
  const ok = { none: KINDS[kind].weapons === 'none' || (!air && !ground), mix: air && ground, dogfight: can('ir'), far: can('radar'), ground }; return Object.entries(LOADS).filter(([id]) => ok[id]);
}

// ---------------------------------------------------------------- the wing

const plan = w => buildWing({ ...w, mirror: false, surfaces: [], fold: null, swing: null });
/** A wing half's area, and where its middle of lift is along the plane. */
export function measure(w) {
  let area = 0, sum = 0;
  for (const p of plan(w)) {
    const a = quadArea(p.root_leading, p.root_trailing, p.tip_trailing, p.tip_leading), c0 = p.root_leading[2] - p.root_trailing[2], c1 = p.tip_leading[2] - p.tip_trailing[2], n = Math.max(1e-6, c0 + c1);
    area += a; sum += a * ((p.root_leading[2] - c0 / 4) * c0 + (p.tip_leading[2] - c1 / 4) * c1) / n;
  }
  return { area, middle: sum / Math.max(1e-6, area), span: +w.span, thick: +w.thickness_ratio || 0.08 };
}

/** How far out the bodies reach at a place along the plane, at the wing's height. */
function bodyAt(s, z, y) {
  let most = 0;
  for (const f of s.fuselages || []) {
    if (f.glass || f.kind === 'mesh' || (f.rings || []).length < 2) continue;
    const [fx, fy, fz] = f.position || [0, 0, 0], rings = [...f.rings].sort((a, b) => a.z - b.z), i = rings.findIndex(r => r.z + fz >= z); if (i < 1) continue;
    const half = r => {
      const h = y - fy - (+r.y || 0);
      if (!r.points?.length) { const k = h / Math.max(1e-6, r.height / 2); return Math.abs(k) >= 1 ? 0 : r.width / 2 * Math.sqrt(1 - k * k); }
      let x = 0; r.points.forEach((p, k) => { const q = r.points[(k + 1) % r.points.length]; if ((p[1] - h) * (q[1] - h) <= 0 && p[1] !== q[1]) x = Math.max(x, p[0] + (q[0] - p[0]) * (h - p[1]) / (q[1] - p[1])); }); return x;
    };
    const a = rings[i - 1], b = rings[i], t = (z - fz - a.z) / Math.max(1e-6, b.z - a.z); most = Math.max(most, fx + half(a) + (half(b) - half(a)) * t);
  }
  return most;
}

/** A body of its own beside the fuselage, such as an engine in the wing: what sits on it stays with it when the wing changes. */
function onPod(s, p) {
  return (s.fuselages || []).some(f => {
    if (!f.mirror || f.glass || (f.rings || []).length < 2) return false;
    const [x, y, z] = f.position || [0, 0, 0], zs = f.rings.map(r => r.z + z), r = f.rings.reduce((a, b) => (Math.abs(b.z + z - p[2]) < Math.abs(a.z + z - p[2]) ? b : a));
    return p[2] < Math.max(...zs) + 0.1 && p[2] > Math.min(...zs) - 0.1 && Math.abs(Math.abs(p[0]) - x) < r.width / 2 + 0.06 && Math.abs(p[1] - y - (+r.y || 0)) < r.height / 2 + 0.3;
  });
}
/** Small bodies that close the wing's tips: they go along when the wing grows or shrinks, and go away with the wing they were made for. */
function tipCaps(s, before, w, own) {
  const o = across(before, 1), n = across(w, 1), k = n.chord / Math.max(0.05, o.chord);
  const caps = (s.fuselages || []).filter(f => f.mirror && !f.glass && (f.rings || []).length > 1 && Math.abs((f.position?.[0] || 0) - o.a[0]) < 0.4 && Math.max(...f.rings.map(r => r.z)) - Math.min(...f.rings.map(r => r.z)) < 1.6 * o.chord);
  if (!own) { s.fuselages = s.fuselages.filter(f => !caps.includes(f)); return; }
  for (const f of caps) {
    const at = [o.a, n.a];
    f.rings = f.rings.map(r => { const z = { ...r, z: R((r.z + f.position[2] - at[0][2]) * k, 1e4), y: R(((+r.y || 0) + f.position[1] - at[0][1]) * k, 1e4), width: R(r.width * k, 1e4), height: R(r.height * k, 1e4) }; if (r.points) z.points = r.points.map(q => q.map(v => R(v * k, 1e4))); return z; });
    f.position = [R(at[1][0] + (f.position[0] - at[0][0]) * k, 1e4), R(at[1][1], 1e4), R(at[1][2], 1e4)];
  }
}

/** What sits on a wing: pylons, lights, guns, and the small parts on its skin, with where on it. */
function riders(s, id) {
  const out = [];
  for (const [list, far] of [['hardpoints', 0.7], ['lights', 0.3], ['guns', 0.3], ['shapes', 0.14]]) for (const it of s[list] || []) {
    if (!it.position || it.interior || (list === 'shapes' && (Math.abs(it.position[0]) < 0.9 || onPod(s, it.position)))) continue;
    const spot = wingSpot(s, it.position); if (spot && spot.wing === id && spot.far < far) out.push({ it, spot, list });
  }
  return out;
}
/** A wing at a part of its span: its front and back edge, its lift side, and the way its back edge runs. */
function across(w, along) {
  const all = stretches({ ...w, surfaces: [] }), p = all.find(x => along <= x.to) || all[all.length - 1], t = (along - p.from) / Math.max(1e-6, p.to - p.from), a = vec.lerp(p.a0, p.a1, t), b = vec.lerp(p.b0, p.b1, t);
  return { a, b, up: vec.norm(p.up), chord: vec.len(vec.sub(b, a)), back: Math.atan2(p.b1[2] - p.b0[2], p.b1[0] - p.b0[0]) / DEG };
}
/** Takes the riders along to the wing as it is now: the same part of the span, and as far from the nearer edge as before. */
function takeAlong(list, was, now) {
  for (const { it, spot, list: kind } of list) {
    const o = across(was, spot.along), n = across(now, spot.along), k = o.chord / Math.max(0.05, n.chord), mid = spot.f >= 0 && spot.f <= 1;
    const f = spot.f > 0.7 ? 1 - (1 - spot.f) * (mid ? Math.min(1, k) : k) : spot.f < 0.2 ? spot.f * k : spot.f;
    // (as far off the skin as before, on a thinner or thicker wing)
    const skin = (c, w) => c * (+w.thickness_ratio || 0.08) * 1.48 * Math.sqrt(Math.max(0, Math.min(1, f))) * (1 - Math.max(0, Math.min(1, f))), side = Math.abs(spot.h) < 0.004 ? 0 : Math.sign(spot.h), h = spot.h + side * (skin(n.chord, now) - skin(o.chord, was));
    const p = vec.add(vec.lerp(n.a, n.b, f), vec.mul(n.up, h));
    it.position = [R(spot.left ? -p[0] : p[0], 1e4), R(p[1], 1e4), R(p[2], 1e4)];
    if (kind === 'shapes' && spot.f > 0.9 && it.recipe?.copies) { const d = (it.rotation_deg ||= [0, 0, 0]); d[1] = R(d[1] - (n.back - o.back) * (spot.left ? -1 : 1), 1e4); }
  }
}

function shapeWing(s, c) {
  const w = mainWing(s), own = KINDS[c.kind].wing === c.wing, size = +c.size || 1; if (!w || w.kind === 'panels' || (own && Math.abs(size - 1) < 0.005)) return;
  const before = copy(w), list = riders(s, w.id), was = measure(w);
  if (!own) { w.stations = undefined; w.curved = undefined; for (const k of ['fold', 'swing', 'section']) delete w[k]; WINGS[c.wing].run(w, was); }
  const fit = () => { const by = Math.sqrt(was.area * size * (own ? 1 : WINGS[c.wing].area || 1) / measure(w).area); for (const k of ['span', 'root_chord', 'tip_chord']) w[k] = R(w[k] * by, 1e4); sizeStations(w, by); w.root[2] = R(w.root[2] + was.middle - measure(w).middle, 1e4); };
  fit();
  // A deep wing reaches forward to where the body is slimmer: its root goes in there, so no gap shows.
  for (let i = 0; i < 3; i++) {
    let in_ = +before.root[0]; for (let k = 0; k <= 10; k++) in_ = Math.min(in_, bodyAt(s, w.root[2] - w.root_chord * (0.02 + 0.09 * k), w.root[1]) - 0.05);
    in_ = Math.max(0.3 * before.root[0], in_); const d = w.root[0] - in_; if (Math.abs(d) < 0.01) break;
    w.root[0] = R(in_, 1e4); w.span = R(w.span + d, 1e4); fit();
  }
  takeAlong(list, before, w); tipCaps(s, before, w, own); tipStations(s, w, list);
}

// Where stores sit on a wing: no further forward than FORE of its depth, no more than CLEAR (m) behind its back edge, and GAP (m) apart.
const FORE = 0.15, CLEAR = 0.03, GAP = 0.6;
const storeOf = (s, h) => (s.munitions || []).find(m => m.id === h.carries);
/** What hangs on the main wing: each station, where it sits, the wing there, its store's length, and how far that shows behind the wing. */
export function hanging(s) {
  const w = mainWing(s); if (!w || w.kind === 'panels') return [];
  return riders(s, w.id).filter(r => r.list === 'hardpoints' && !r.it.internal).map(({ it, spot }) => {
    const e = across(w, Math.min(1, spot.along)), long = +storeOf(s, it)?.length_m || 0;
    return { it, spot, e, long, behind: e.b[2] - it.position[2] + long / 2 };
  });
}
/** How far a store of this length shows behind the wing when it sits as far forward as it may. */
const least = (e, long) => long / 2 - e.chord * (1 - FORE);
const deep = it => { const z = (it.vertices || []).map(v => v[2] * (it.scale?.[2] ?? 1)); return z.length ? Math.max(...z) - Math.min(...z) : 0; };
/** Puts a station at a part of the span and of the wing's depth, `h` off its skin. */
function put(w, it, along, f, h) { const e = across(w, along), p = vec.add(vec.lerp(e.a, e.b, f), vec.mul(e.up, h)); it.position = p.map(v => R(v, 1e4)); }
const outAt = (w, along) => across(w, along).a[0];
/** A tip too short for its rail: the rail goes, and its missiles hang under the wing where it is deep enough, or stay at home when there is no room. `list`: what rode on the wing. */
function tipStations(s, w, list) {
  const rails = list.filter(r => r.list === 'shapes' && r.spot.along > 0.96 && deep(r.it) > 0.8).map(r => r.it), ends = list.filter(r => r.list === 'hardpoints' && r.spot.along > 0.96).map(r => r.it), tip = across(w, 1).chord, long = it => +storeOf(s, it)?.length_m || 3;
  if (tip >= Math.max(0, ...rails.map(r => deep(r) * 0.45), ...ends.map(h => long(h) * 0.35))) return;
  s.shapes = s.shapes.filter(x => !rails.includes(x));
  for (const end of ends) {
    const [next, inner] = hanging(s).filter(h => !ends.includes(h.it)).sort((a, b) => b.it.position[0] - a.it.position[0]), low = next && Math.abs(next.spot.h) > 0.05 ? next.spot.h : -0.17;
    let at = 0.9; while (at > 0.3 && least(across(w, at), long(end)) > CLEAR) at -= 0.01;
    // (the next one makes room when the two would touch)
    const moves = next && outAt(w, at) - next.it.position[0] < GAP, to = moves ? (outAt(w, at) + (inner ? inner.it.position[0] : bodyAt(s, next.it.position[2], next.it.position[1]))) / 2 : 0;
    if (at <= 0.3 || (moves && outAt(w, at) - to < GAP)) { s.hardpoints = s.hardpoints.filter(h => h !== end); continue; }
    if (moves) put(w, next.it, next.spot.along * (to - w.root[0]) / Math.max(0.1, next.it.position[0] - w.root[0]), next.spot.f, next.spot.h);
    put(w, end, at, 0.4, low); end.name = 'Outer wing';
  }
}
/** Stores under a changed wing stay under it: forward first, then towards the body where the wing is deeper. On the plane's own wing they stay as they came; `was`: how far each showed behind it. */
function tuckIn(s, was, changed) {
  const w = mainWing(s); let inner = -Infinity;
  for (const h of hanging(s).sort((a, b) => a.it.position[0] - b.it.position[0])) {
    const { it, long } = h, may = changed && h.spot.along < 0.96 ? CLEAR : Math.max(CLEAR, was.get(it.id) ?? 0); let { e, behind } = h;
    if (long && changed && h.spot.along < 0.96 && least(e, long) > may) {
      let at = h.spot.along; while (at > 0.1 && least(across(w, at), long) > may && outAt(w, at - 0.01) > inner + GAP) at -= 0.01;
      put(w, it, at, h.spot.f, h.spot.h); e = across(w, at); behind = e.b[2] - it.position[2] + long / 2;
    }
    if (long && behind > may) it.position[2] = R(Math.min(it.position[2] + behind - may, Math.max(it.position[2], e.a[2] - e.chord * FORE)), 1e4);
    inner = it.position[0];
  }
}
/** Moves the main wing and all that sits on it along the plane. */
function slideWing(s, by) {
  const w = mainWing(s); if (!w || w.kind === 'panels') return;
  for (const { it } of riders(s, w.id)) it.position = [it.position[0], it.position[1], R(it.position[2] + by, 1e4)];
  const tip = across(w, 1); for (const f of s.fuselages || []) if (f.mirror && Math.abs((f.position?.[0] || 0) - tip.a[0]) < 0.4 && Math.max(...f.rings.map(r => r.z)) - Math.min(...f.rings.map(r => r.z)) < 1.6 * tip.chord) f.position = [f.position[0], f.position[1], R(f.position[2] + by, 1e4)];
  w.root = [w.root[0], w.root[1], R(w.root[2] + by, 1e4)];
}

// ---------------------------------------------------------------- engine, seat, weapons

const kept = new Map();
/** Asked once: the same question has the same answer. */
function once(url, body) { const key = url + JSON.stringify(body ?? null); if (!kept.has(key)) { const p = body === undefined ? api.get(url) : api.post(url, body); p.catch(() => kept.delete(key)); kept.set(key, p); } return kept.get(key); }

/** The engine builder's easy questions, answered for the plane: as wide as the engine it has, so that it fits the body. */
async function engine(s, c) {
  const k = KINDS[c.kind], pick = enginesFor(s).find(e => e[0] === c.engine), usual = k.far ?? FAR.usual, far = c.far === undefined ? usual : +c.far;
  if (!pick || (c.engine === k.engine && Math.abs(far - usual) < 0.005)) return;
  for (const it of s.engines) {
    if (isPropEngine(it)) {
      const ask = { ...pick[3], power_kw: R((+it.power_kw || 600) * (1 - 0.4 * (far - usual)), 1), high: 0.4 }, most = (+it.prop_diameter_m || 2) * 1.02; let got = await once('/api/engines/prop', { ask });
      // (no wider a propeller than it had: that one clears the ground)
      if (got.design.prop_m > most) got = await once('/api/engines/prop', { design: { ...got.design, prop_m: R(most, 100) } });
      const n = got.numbers;
      for (const x of ['design', 'design_ask']) delete it[x];
      Object.assign(it, { prop_design: got.design, prop_ask: ask, name: pick[4], type: 'prop', source_type: null, variant: got.design.kind, sizing: 'thrust', estimated: false, afterburner_kn: 0, power_kw: n.power_kw, thrust_kn: n.thrust_kn, prop_diameter_m: got.design.prop_m, diameter_m: n.width_m });
      continue;
    }
    const wide = Math.max(0.2, +it.diameter_m || 0.9); let fan = R(Math.max(0.2, Math.min(1.3, (wide / 1.219) ** (1 / 0.872))), 100), ask, got;
    for (let i = 0; i < 3; i++) { ask = { year: 2000, ...pick[3], ...k.jets, fan_m: fan, far: R(far * (k.furthest || 1), 100) }; got = await once('/api/engines/design', { ask }); const off = wide / got.numbers.width_m; if (off > 0.985 && off < 1.03) break; fan = R(Math.max(0.2, Math.min(1.3, fan * off)), 1000); }
    const n = got.numbers;
    for (const x of ['prop_design', 'prop_ask', 'ram_design', 'ram_ask', 'rocket_design', 'rocket_ask', 'vectoring_deg', 'vectoring_yaw']) delete it[x];
    Object.assign(it, { design: got.design, design_ask: ask, name: pick[4], title: undefined, type: 'jet', source_type: null, variant: got.made.fan_stages ? 'turbofan' : 'turbojet', sizing: 'thrust', estimated: false, thrust_kn: n.thrust_kn, afterburner_kn: n.afterburner_kn, diameter_m: n.width_m });
    if (got.design.nozzle === 'moving') it.vectoring_deg = 15;
  }
}

async function weapons(s, c) {
  const wants = LOADS[c.weapons]?.wants, used = new Set(), on = new Map(hanging(s).map(h => [h.it, h.e])); if (!wants || (c.weapons === 'mix' && (s.hardpoints || []).some(h => h.carries))) return;
  let pair = 0;
  for (const h of s.hardpoints || []) {
    let pick = null;
    for (const kind of wants(h.mirror ? pair++ : -1)) {
      if (!(h.allows || []).includes(stationKind({ kind }))) continue;
      let m = s.munitions?.find(x => x.kind === kind);
      if (!m) { if (!kept.has(`m:${kind}`)) kept.set(`m:${kind}`, startMunition(kind)); m = { ...copy(await kept.get(`m:${kind}`)), id: `mun-${kind}` }; }
      // (one that is too long for the wing here makes way for a shorter one)
      const over = on.has(h) ? least(on.get(h), +m.length_m || 0) : 0; if (pick && over >= pick.over) continue;
      pick = { m, over }; if (over <= CLEAR + 0.1) break;
    }
    if (!pick) { h.carries = null; continue; }
    if (!(s.munitions ||= []).includes(pick.m)) s.munitions.push(pick.m);
    h.carries = pick.m.id; used.add(pick.m.id);
  }
  s.munitions = (s.munitions || []).filter(m => used.has(m.id) || s.hardpoints.some(h => h.carries === m.id));
}

// ---------------------------------------------------------------- the whole plane

export const template = async kind => copy((await once(`/api/templates/${kind}`)).spec);

/** Small parts that stand off a wing or body of another shape than the one they were made for go back onto it, as "Move it into place" in the flight check does. */
function settle(s, notes) {
  let moved = false;
  for (const n of notes) if (n.fix === 'move' && n.move && Math.hypot(...n.move) < 0.5) for (const id of n.items || []) for (const list of ['shapes', 'hardpoints', 'guns']) {
    const it = (s[list] || []).find(x => x.id === id), by = p => p.map((v, i) => v + n.move[i]); if (!it) continue;
    it.position = by(it.position); if (it.motion?.pivot) it.motion.pivot = by(it.motion.pivot); moved = true;
  }
  return moved;
}
/**
 * The plane for these picks. `ask` = { analyze(spec), putKit(spec, answer), look(spec) }: the app's check, how a cockpit kit goes in, and a first look
 * before it is balanced. Returns { spec, analysis }.
 */
export async function makePlane(c, { analyze, putKit, look = () => {} }) {
  const s = await template(c.kind), was = new Map(hanging(s).map(h => [h.it.id, h.behind])), own = JSON.stringify(mainWing(s));
  shapeWing(s, c); await engine(s, c);
  const kit = SEATS[c.seat]?.kit; if (kit && s.cockpit && c.seat !== KINDS[c.kind].seat) putKit(s, await api.post('/api/cockpit/kit', { spec: s, kind: kit }));
  await weapons(s, c); tuckIn(s, was, JSON.stringify(mainWing(s)) !== own);
  look(s);
  let a = await analyze(s);
  // The engine's air, then the balance: the wing goes to where the plane flies steadily and still turns well.
  const air = a.intakes, needs = Object.values(air?.by_engine || {}).reduce((t, v) => t + v, 0);
  if (air?.lets_in_kg_s > 0 && needs > air.lets_in_kg_s * 1.01) { widenIntakes(s, 1.02 * needs / air.lets_in_kg_s); a = await analyze(s); }
  for (let i = 0; i < 4; i++) {
    const f = a.flight, heavy = Number.isFinite(f?.pitch_reach) && f.pitch_reach < 0.5 && f.static_margin_percent > 9;      // (so steady that the tail hardly lifts its nose)
    if (!(f?.mean_chord_m > 0) || f.hover || (f.static_margin_percent >= 5 && f.static_margin_percent <= 14 && !heavy)) break;
    slideWing(s, -Math.max(-0.8, Math.min(0.8, (8 - f.static_margin_percent) / 100 * f.mean_chord_m * 1.4))); a = await analyze(s);
  }
  for (let i = 0; i < 3 && settle(s, a.notes || []); i++) a = await analyze(s);
  return { spec: s, analysis: a };
}

/** What the checks still hold against a plane (the builder's own "Nothing wrong" counts the same). */
export const wrongWith = a => [...(a?.flight?.checks || []).filter(c => c.level === 'problem' || c.level === 'warning'), ...(a?.notes || []).filter(n => n.level === 'warning')].map(c => c.message);
/** "Gun, 4 missiles, 2 bombs". */
export function armament(s) {
  const n = { missile: 0, bomb: 0 }; for (const h of s.hardpoints || []) { const m = (s.munitions || []).find(x => x.id === h.carries); if (m) n[m.kind === 'bomb' || m.kind === 'glide' ? 'bomb' : 'missile'] += h.mirror ? 2 : 1; }
  return [(s.guns || []).length ? 'Gun' : '', ...Object.entries(n).map(([k, v]) => (v ? `${v} ${k}${v === 1 ? '' : 's'}` : ''))].filter(Boolean).join(', ') || 'None';
}
