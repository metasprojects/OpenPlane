// What rotors look like: the app (OpenPlane.Core's RotorMesh) makes the shapes, so the builder shows the head and blades the game and the pictures get.
import { api } from '../api.js';
import { solidGeometry } from './munitions.js';

const looks = new Map();   // what it looks like -> { parts: [{ name, geometry }], materials } or a promise of it
const SHAPED_BY = ['role', 'position', 'tilt_deg', 'push_left', 'radius_m', 'blades', 'chord_m', 'direction', 'look'];
const near = v => Math.round((+v || 0) * 1e3) / 1e3;

/** The heads, blade ends and mast covers to pick from, with the words the inspector shows. */
export const HEADS = [['auto', 'What fits it'], ['hinged', 'Hinged arms, dampers and links'], ['plates', 'Two star plates'], ['seesaw', 'Seesaw (two blades)'], ['cap', 'Under a smooth cover']];
export const TIPS = [['swept', 'Swept back'], ['square', 'Square'], ['rounded', 'Rounded'], ['wide', 'Wide paddle']];
export const FAIRINGS = [['auto', 'In the plane\'s paint, when the mast is tall'], ['none', 'None: a bare mast']];
/** As RotorLook in OpenPlane.Core. */
export const LOOK = { head: 'auto', fairing: 'auto', root_cut_pct: 18, tip_chord_pct: 100, tip: 'swept', droop_deg: 3, start_deg: 0, blade_color: null, tip_color: null };
/**
 * How far the rear one of two rotors, front and back, is turned so that their blades pass between each other. At rest a blade of each points straight back: with
 * an even number another one points forward, at the rear rotor's, so that one goes half a gap further; with an odd number a gap is there already.
 */
export const inStep = blades => { const n = Math.max(2, Math.round(+blades || 4)); return n % 2 ? 0 : 180 / n; };

/** The rotor's shape if it is here already; otherwise null, and `ready` is called when it comes. seat: where its mast meets the skin ({ foot, fairing }). */
export function rotorLook(r, seat, paint, bladeColor, ready) {
  const rotor = Object.fromEntries(SHAPED_BY.filter(k => r[k] != null).map(k => [k, r[k]]));
  if (bladeColor && !r.look?.blade_color) rotor.look = { ...LOOK, ...r.look, blade_color: bladeColor };
  const y = r.position?.[1] || 0, mast_m = near(seat ? Math.max(0.1, y - seat.foot) : 0.6), fairing_m = near(seat?.fairing);
  // Where it stands changes nothing about its shape (but for a tail rotor: how far out from the fin it is).
  rotor.position = [(r.role || 'main') === 'main' ? 0 : near(r.position?.[0]), 0, 0];
  const body = { rotor, mast_m, fairing_m, paint: { color: paint?.color, metallic: paint?.metallic, smoothness: paint?.smoothness } }, key = JSON.stringify(body), have = looks.get(key);
  if (have && !have.then) return have;
  if (have) { if (ready) have.then(x => x && ready()); return null; }
  const wait = api.post('/api/rotors/look', body)
    .then(a => { const look = { parts: a.parts.map(p => ({ name: p.name, geometry: solidGeometry(p) })), materials: a.materials, x: a.x, y: a.y, z: a.z }; looks.set(key, look); return look; }, () => { looks.delete(key); return null; });
  looks.set(key, wait);
  if (looks.size > 40) for (const [k, x] of looks) { if (looks.size <= 24) break; if (!x.then && k !== key) looks.delete(k); }
  if (ready) wait.then(x => x && ready());
  return null;
}
