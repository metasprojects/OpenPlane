// The cockpit's switches: their names, and a set of the missing ones laid out on the panel round a lever.
import { quatRotate, vec } from './geometry.js';
import { SWITCHES } from './instruments.js';
import { newId } from './defaults.js';

export const SWITCH_NAMES = { engine: 'Engine switch', radar: 'Radar switch', lights: 'Light switch', assist: 'Flight assist switch', guns: 'Gun link switch' };
const APART = 0.024, LONG = 0.03, RING = [0.006, 0.012].flatMap(r => Array.from({ length: 8 }, (_, i) => [r * Math.cos(i * Math.PI / 4), r * Math.sin(i * Math.PI / 4)]));
export const missing = spec => SWITCHES.filter(s => !(spec.instruments || []).some(i => i.kind === 'lever' && i.reads === s));

/**
 * Adds the switches the cockpit doesn't have yet near a lever, standing the same way: on whatever the lever stands on (a panel, a console), clear of the other
 * instruments. `surface(point, normal, reach)` finds that (Viewport.skinNear); where nothing is found they go in a row beside it.
 */
export function addSwitches(spec, from, surface = null) {
  const q = from.rotation?.length >= 4 ? from.rotation.map(Number) : [0, 0, 0, 1], out = quatRotate(q, [0, 1, 0]), right = quatRotate(q, [1, 0, 0]), up = quatRotate(q, [0, 0, 1]), home = from.position.map(Number);
  const round = p => p.map(v => Math.round(v * 1e4) / 1e4), names = missing(spec), others = (spec.instruments || []).filter(i => i !== from && i.id !== from.id), spots = [];
  const room = i => (i.kind === 'lever' ? (SWITCHES.includes(i.reads) ? 0.02 : 0.03) : (+i.size || 0.08) * 0.62 + 0.01);
  const ways = []; for (let r = -7; r <= 7; r++) for (let u = -5; u <= 5; u++) if (Math.hypot(r, u) * APART >= 0.04) ways.push([r * APART, u * APART]);
  // Beside it before above or below, and near before far.
  ways.sort((a, b) => Math.hypot(a[0], a[1] * 1.6) - Math.hypot(b[0], b[1] * 1.6));
  if (surface) for (const [r, u] of ways) {
    if (spots.length >= names.length) break;
    const p = vec.add(home, vec.add(vec.mul(right, r), vec.mul(up, u))), hit = surface(p, out, 0.03); if (!hit || vec.dot(hit.normal, out) < 0.94) continue;
    if (others.some(i => vec.len(vec.sub(i.position.map(Number), hit.point)) < room(i)) || spots.some(s => vec.len(vec.sub(s, hit.point)) < APART * 0.95)) continue;
    // On one flat piece all round: not half over an edge, nor on a sign or other people's knobs.
    if (!RING.every(([a, b]) => { const h = surface(vec.add(hit.point, vec.add(vec.mul(right, a), vec.mul(up, b))), out, 0.006); return h && h.key === hit.key && Math.abs(vec.dot(vec.sub(h.point, hit.point), out)) < 0.0015; })) continue;
    spots.push(hit.point);
  }
  const laid = spots.length, way = Math.sign((home[0] || 0) * right[0]) || 1, free = p => !others.some(i => vec.len(vec.sub(i.position.map(Number), p)) < room(i)) && !spots.some(s => vec.len(vec.sub(s, p)) < APART * 0.95);
  for (let k = 0; spots.length < names.length; k++) { const p = vec.add(home, vec.mul(right, way * (0.03 + APART * k))); if (k > 60 || free(p)) spots.push(p); }
  names.forEach((reads, k) => spec.instruments.push({ id: newId('inst'), name: SWITCH_NAMES[reads], kind: 'lever', reads, size: LONG, rotation: [...q], position: round(spots[k]), min: 0, max: 1, min_deg: 30, max_deg: 330, mirror: false }));
  return { added: names.length, laid };
}
