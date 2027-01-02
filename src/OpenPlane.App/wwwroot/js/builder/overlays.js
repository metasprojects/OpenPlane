// What can be drawn on the plane beside its two markers: how the balance moves as the fuel burns, where the engines push, what weighs how much.
// Only plain lines, balls and words here (builder/viewport.js draws them), so a test can read it too.
import { written } from './numbers.js';

export const OVERLAYS = [
  { id: 'fuel', label: 'Balance as the fuel burns', says: 'Where the balance point goes from full tanks to empty ones.' },
  { id: 'push', label: 'Where the engines push', says: 'The line the engines push along. Well above or below the balance point, it tips the nose at full power.' },
  { id: 'weight', label: 'What weighs how much', says: 'A ball for each heavy thing where it sits: the bigger, the heavier.' },
];

const kg = v => (v >= 1000 ? `${written(v / 1000, 1)} t` : `${written(v)} kg`);
const metres = v => (Math.abs(v) < 1 ? `${Math.round(Math.abs(v) * 100)} cm` : `${written(Math.abs(v), 1)} m`);

/** The balance point with empty tanks: { full, empty, by (metres forward), margin (how steady it still is, %), says, bad }. */
export function fuelTravel(a) {
  const f = a?.flight, fuel = (f?.mass_breakdown || []).find(m => m.name === 'Fuel');
  if (!fuel || !(f.empty_mass_kg > 0) || !(f.fuel_mass_kg > 0) || !f.center_of_mass) return null;
  const full = f.center_of_mass, empty = full.map((c, i) => c + (c - fuel.position[i]) * f.fuel_mass_kg / f.empty_mass_kg), by = empty[2] - full[2];
  const margin = f.wing_area_m2 > 0 && f.mean_chord_m > 0 && !f.hover ? 100 * (empty[2] - f.neutral_point_z) / f.mean_chord_m : null;
  const bad = margin != null && margin < -10 && f.static_margin_percent >= -10;
  const says = Math.abs(by) < 0.03 ? 'Tanks empty: it hardly moves' : `Tanks empty: ${metres(by)} further ${by > 0 ? 'forward' : 'back'}${bad ? ', and it tips over' : ''}`;
  return { full, empty, by, margin, says, bad };
}

export function pushSays(p) {
  if (Math.abs(p.above_m) < 0.05) return 'The push goes through the balance point';
  return `The push passes ${metres(p.above_m)} ${p.above_m > 0 ? 'above' : 'below'} the balance point: power tips the nose ${p.above_m > 0 ? 'down' : 'up'}`;
}

/** The heavy things, biggest first; what sits in one place counts as one. */
export function weights(a, near = 0.5) {
  const f = a?.flight, all = [...(f?.mass_breakdown || [])].filter(m => m.kg > 0).sort((x, y) => y.kg - x.kg), out = [];
  for (const m of all) {
    const at = out.find(o => Math.hypot(...o.at.map((v, i) => v - m.position[i])) < near);
    const name = m.name.startsWith('Strength and systems') ? 'Stronger frame' : m.name;
    if (at) { at.kg += m.kg; at.names.push(name); } else out.push({ names: [name], at: [...m.position], kg: m.kg });
  }
  const sum = all.reduce((n, m) => n + m.kg, 0);
  return out.filter(o => o.kg > sum * 0.01).sort((x, y) => y.kg - x.kg).map(o => ({ ...o, label: `${o.names.length > 2 ? `${o.names[0]} and ${o.names.length - 1} more` : o.names.map((x, i) => (i ? x[0].toLowerCase() + x.slice(1) : x)).join(' and ')}, ${kg(o.kg)}` }));
}

/** Everything that is switched on, as lines, arrows, balls and words in the plane's own metres. */
export function drawings(a, on, size) {
  const f = a?.flight, out = []; if (!f) return out;
  if (on.fuel) {
    const t = fuelTravel(a);
    if (t) out.push({ kind: 'line', from: t.full, to: t.empty, color: t.bad ? 'red' : 'warn' }, { kind: 'ball', at: t.empty, r: size * 0.014, color: t.bad ? 'red' : 'warn' }, { kind: 'words', at: [t.empty[0], t.empty[1] - size * 0.05, t.empty[2]], text: t.says });
    else out.push({ kind: 'words', at: f.center_of_mass || [0, 0, 0], text: 'No fuel to burn' });
  }
  if (on.push) {
    const p = f.push, cg = f.center_of_mass || [0, 0, 0];
    if (p) {
      // From behind the engines to ahead of the balance point, and a short dashed line from the balance point up or down to it.
      const go = d => p.at.map((v, i) => v + p.way[i] * d), reach = (cg[2] - p.at[2]) / p.way[2], tip = go(Math.max(reach, 0) + size * 0.3);
      out.push({ kind: 'arrow', from: go(-size * 0.12), to: tip, color: 'ok' }, { kind: 'line', from: cg, to: [cg[0], ...go(reach).slice(1)], color: 'ok', dashed: true }, { kind: 'words', at: [tip[0], tip[1] + size * 0.04, tip[2]], text: pushSays(p) });
    } else out.push({ kind: 'words', at: cg, text: 'Nothing pushes it forward' });
  }
  if (on.weight) {
    const all = weights(a), most = all[0]?.kg || 1;
    all.forEach((w, i) => { const r = size * 0.055 * Math.cbrt(w.kg / most); out.push({ kind: 'ball', at: w.at, r, color: 'blue', see: 0.45 }); if (i < 7) out.push({ kind: 'words', at: [w.at[0], w.at[1] + r, w.at[2]], text: w.label, over: true }); });
  }
  return out;
}
