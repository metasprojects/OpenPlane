// What engines look like: the app (OpenPlane.Core's EngineMesh) makes the shapes, so the builder shows the ones the game gets.
import { api } from '../api.js';
import { solidGeometry } from './munitions.js';

const looks = new Map();   // what it looks like -> { parts: [geometry], materials } or a promise of it
const SHAPED_BY = ['type', 'source_type', 'variant', 'sizing', 'afterburner', 'thrust_kn', 'afterburner_kn', 'diameter_m', 'power_kw', 'prop_diameter_m'];

/** The engine's shape if it is here already; otherwise null, and `ready` is called when it comes. */
export function engineLook(e, ready) {
  const engine = Object.fromEntries(SHAPED_BY.filter(k => e[k] != null).map(k => [k, e[k]]));
  const key = JSON.stringify(engine), have = looks.get(key);
  if (have && !have.then) return have;
  if (have) { if (ready) have.then(x => x && ready()); return null; }
  const wait = api.post('/api/engines/look', { engine })
    .then(r => { const look = { parts: r.parts.map(solidGeometry), names: r.parts.map(p => p.name), blades: r.blades, materials: r.materials }; looks.set(key, look); return look; }, () => { looks.delete(key); return null; });
  looks.set(key, wait);
  if (looks.size > 40) for (const [k, x] of looks) { if (looks.size <= 24) break; if (!x.then && k !== key) looks.delete(k); }
  if (ready) wait.then(x => x && ready());
  return null;
}
