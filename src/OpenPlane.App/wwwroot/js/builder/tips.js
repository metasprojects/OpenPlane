// Changes worth trying for each of the numbers. Nothing here says what they gain: the builder tries each on a copy of the plane,
// shows what it did to every number, and leaves out the ones that don't help.

import { hasTwin, isPropEngine, quadArea, buildWing } from './geometry.js';
import { hasStations, sizeStations } from './wingstations.js';

const R = (v, d = 1000) => Math.round(v * d) / d;
const flat = s => (s.wings || []).filter(w => !w.vertical);
const area = w => (w.kind === 'panels' ? (w.panels || []).reduce((t, p) => t + quadArea(p.root_leading, p.root_trailing, p.tip_trailing, p.tip_leading), 0) * (+w.scale || 1) ** 2 : hasStations(w) ? buildWing({ ...w, mirror: false, surfaces: [], fold: null }).reduce((t, p) => t + quadArea(p.root_leading, p.root_trailing, p.tip_trailing, p.tip_leading), 0) : (+w.span || 0) * ((+w.root_chord || 0) + (+w.tip_chord || 0)) / 2);
/** The wing that carries the plane. */
export const mainWing = s => flat(s).sort((x, y) => area(y) - area(x))[0] || null;
const named = (w, other = 'wing') => String(w?.name || other).replace(/^the /i, '').toLowerCase();
const inSpec = (s, w) => (s.wings || []).find(x => x.id === w.id);

const wider = (w, by) => w && (w.kind === 'panels'
  ? { title: `Make the ${named(w)} ${Math.round(Math.abs(by) * 100)} % ${by > 0 ? 'bigger' : 'smaller'}`, key: `wing:${w.id}`, run: s => { const it = inSpec(s, w); it.scale = R((+it.scale || 1) * Math.sqrt(1 + by)); } }
  : { title: `Make the ${named(w)} ${Math.round(Math.abs(by) * 100)} % ${by > 0 ? 'wider' : 'narrower'}`, key: `wing:${w.id}`, run: s => { const it = inSpec(s, w); it.span = R(+it.span * (1 + by)); } });
const deeper = (w, by) => w && w.kind !== 'panels' ? { title: `Make the ${named(w)} ${Math.round(by * 100)} % deeper, front to back`, key: `wing:${w.id}`, run: s => { const it = inSpec(s, w); it.root_chord = R(+it.root_chord * (1 + by)); it.tip_chord = R(+it.tip_chord * (1 + by)); for (const p of it.stations || []) if (p.chord != null) p.chord = R(p.chord * (1 + by)); } } : null;
const swept = (w, by) => w && w.kind !== 'panels' && Number.isFinite(+w.sweep_deg) && +w.sweep_deg + by <= 60 ? { title: `Sweep the ${named(w)} back ${by}° more`, key: `wing:${w.id}`, run: s => { const it = inSpec(s, w); it.sweep_deg = R(+it.sweep_deg + by, 10); } } : null;

const onShaft = e => isPropEngine(e) || e.type === 'shaft';
/** What more of it is called: a propeller turns extra power into a good deal less extra push. */
export const pushWord = s => ((s.engines || []).length && s.engines.every(onShaft) ? 'power' : 'push');
/** The same steps as the flight check's "More thrust": power for propellers and rotors, size for designed engines, thrust for the rest. */
export function push(s, by) {
  for (const e of s.engines || []) {
    if (onShaft(e)) e.power_kw = Math.round((+e.power_kw || 0) * by);
    else if (e.sizing === 'designed') e.diameter_m = R((+e.diameter_m || 0.9) * Math.sqrt(by));
    else {
      if (e.design) { e.design = { ...e.design, airflow_kg_s: R(e.design.airflow_kg_s * by, 10) }; e.design_ask = undefined; e.diameter_m = R(e.diameter_m * Math.sqrt(by), 1000); }
      e.thrust_kn = R((+e.thrust_kn || 0) * by, 10); if (+e.afterburner_kn > 0) e.afterburner_kn = R(+e.afterburner_kn * by, 10);
    }
    e.estimated = false;
  }
}
const stronger = (s, by) => (s.engines || []).length ? { title: `Give ${s.engines.length > 1 || hasTwin(s.engines[0].position, s.engines[0].mirror) ? 'the engines' : 'the engine'} ${Math.round((by - 1) * 100)} % more ${pushWord(s)}`, key: `engine:${s.engines[0].id}`, run: x => push(x, by) } : null;
/** Makes the openings its air comes in through this much bigger (their area): the front of open bodies, fading out along the duct, and holes that face forward. */
export function widenIntakes(s, by) {
  const k = Math.sqrt(by);
  for (const f of s.fuselages || []) {
    if (!(+f.open_nose > 0) || (f.rings || []).length < 2) continue;
    const zs = f.rings.map(r => +r.z || 0), front = Math.max(...zs), reach = Math.max(+f.open_nose, (front - Math.min(...zs)) * 0.4);
    for (const r of f.rings) {
      const x = 1 + (k - 1) * Math.max(0, 1 - (front - (+r.z || 0)) / reach); if (x === 1) continue;
      r.width = R(+r.width * x); r.height = R(+r.height * x);
      if (r.points) r.points = r.points.map(p => [R(p[0] * x, 1e4), R(p[1] * x, 1e4), ...p.slice(2)]);
    }
  }
  for (const o of s.openings || []) if (o.kind === 'hole' && o.normal?.[2] > 0.5 * Math.hypot(...o.normal)) { o.width_m = R(+o.width_m * k); o.height_m = R(+o.height_m * k); }
}
const fuel = (a, by) => a?.flight?.fuel_mass_kg > 0 ? { title: `Carry ${Math.round(Math.abs(by - 1) * 100)} % ${by > 1 ? 'more' : 'less'} fuel`, key: 'plane', run: s => { s.mass = { ...(s.mass || {}), fuel_kg: Math.round(a.flight.fuel_mass_kg * by) }; } } : null;
const rotor = (s, by) => { const r = (s.rotors || []).filter(x => (x.role || 'main') === 'main'); return r.length && r.every(x => +x.radius_m > 0) ? { title: `Make the rotor ${Math.round((by - 1) * 100)} % wider`, key: `rotor:${r[0].id}`, run: x => { for (const q of x.rotors) if ((q.role || 'main') === 'main') q.radius_m = R(+q.radius_m * by); } } : null; };

/** Changes to try for a number: [{ title, key (the part it is about), run(spec) }]. */
export function tipsFor(id, spec, a) {
  const w = mainWing(spec), heli = !!a?.flight?.hover;
  const all = heli ? { speed: [stronger(spec, 1.15)], hover: [rotor(spec, 1.1), stronger(spec, 1.15), fuel(a, 0.8)], ceiling: [rotor(spec, 1.1), stronger(spec, 1.15)], climb: [stronger(spec, 1.15), rotor(spec, 1.1)] }
    : { speed: [stronger(spec, 1.15), swept(w, 8), wider(w, -0.1)], turn: [wider(w, 0.1), stronger(spec, 1.15), fuel(a, 0.8)], slowest: [wider(w, 0.1), deeper(w, 0.1), fuel(a, 0.8)], range: [fuel(a, 1.2), wider(w, 0.1)] };
  return (all[id] || []).filter(Boolean);
}
