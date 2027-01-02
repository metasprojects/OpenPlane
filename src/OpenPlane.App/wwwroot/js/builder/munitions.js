// The plane's own missiles and bombs: their bodies and numbers come from the app (OpenPlane.Core), so the builder shows the
// very mesh the game gets. A hardpoint points at one with `carries` (its id).
import * as THREE from 'three';
import { api } from '../api.js';

export const MUNITION_KINDS = [
  ['ir', 'Heat-seeking missile'], ['radar', 'Radar missile'], ['antiradar', 'Anti-radar missile'], ['ground', 'Ground missile (sees its target)'],
  ['cruise', 'Cruise missile'], ['glide', 'Glide bomb'], ['bomb', 'Guided bomb'],
];
/** Which of a hardpoint's kinds of weapon it counts as (as MunitionDef.StationKind). */
export const stationKind = m => ({ ir: 'missile-ir', radar: 'missile-radar', glide: 'bomb', bomb: 'bomb' }[m?.kind] || 'missile-ground');
export const isPowered = m => m?.kind !== 'glide' && m?.kind !== 'bomb';
export const munitionOf = (spec, h) => (h?.carries && (spec?.munitions || []).find(m => m.id === h.carries)) || null;

const looks = new Map();   // what it looks like -> { geometry, materials, numbers } or a promise of it
const keyOfLook = m => JSON.stringify({ ...m, id: '', name: '' });

/** Corner normals: smooth round the body, sharp at edges over 50 degrees. */
function shaded(v, t) {
  const at = new Map(), faces = [], pos = new Float32Array(t.length * 3), nor = new Float32Array(t.length * 3);
  for (let i = 0; i < t.length; i += 3) {
    const [a, b, c] = [t[i] * 3, t[i + 1] * 3, t[i + 2] * 3];
    const ux = v[b] - v[a], uy = v[b + 1] - v[a + 1], uz = v[b + 2] - v[a + 2], wx = v[c] - v[a], wy = v[c + 1] - v[a + 1], wz = v[c + 2] - v[a + 2];
    const n = [uy * wz - uz * wy, uz * wx - ux * wz, ux * wy - uy * wx], len = Math.hypot(...n) || 1;
    faces.push([n[0], n[1], n[2], n[0] / len, n[1] / len, n[2] / len]);
    for (let k = 0; k < 3; k++) { const p = t[i + k]; if (!at.has(p)) at.set(p, []); at.get(p).push(i / 3); }
  }
  for (let i = 0; i < t.length; i++) {
    const own = faces[Math.floor(i / 3)], sum = [0, 0, 0];
    for (const f of at.get(t[i])) { const o = faces[f]; if (o[3] * own[3] + o[4] * own[4] + o[5] * own[5] > 0.64) { sum[0] += o[0]; sum[1] += o[1]; sum[2] += o[2]; } }
    const len = Math.hypot(...sum) || 1;
    for (let k = 0; k < 3; k++) { pos[i * 3 + k] = v[t[i] * 3 + k]; nor[i * 3 + k] = sum[k] / len; }
  }
  return { pos, nor };
}

/** A shape from the app ({ vertices, triangles, triangle_materials }) as one geometry with a group per material. */
export function solidGeometry(r) {
  const order = r.triangle_materials.map((m, i) => [m, i]).sort((a, b) => a[0] - b[0] || a[1] - b[1]);
  const t = order.flatMap(([, i]) => r.triangles.slice(i * 3, i * 3 + 3)), { pos, nor } = shaded(r.vertices, t);
  const geometry = new THREE.BufferGeometry();
  geometry.setAttribute('position', new THREE.BufferAttribute(pos, 3)); geometry.setAttribute('normal', new THREE.BufferAttribute(nor, 3));
  let from = 0;
  for (let i = 1; i <= order.length; i++)
    if (i === order.length || order[i][0] !== order[from][0]) { geometry.addGroup(from * 3, (i - from) * 3, order[from][0]); from = i; }
  return geometry;
}
/** A shape's materials for the 3D view. */
export const solidMaterials = (materials, more = {}) => materials.map(m => new THREE.MeshStandardMaterial({ color: new THREE.Color().setRGB(...m.color.slice(0, 3), THREE.SRGBColorSpace), roughness: 1 - m.smoothness, metalness: m.metallic, ...more }));

/** The weapon's body and numbers if they are here already; otherwise null, and `ready` is called when they come. */
export function munitionLook(m, ready) {
  const key = keyOfLook(m), have = looks.get(key);
  if (have && !have.then) return have;
  if (have) { have.then(x => x && ready?.()); return null; }
  const wait = api.post('/api/munitions/look', { munition: m }).then(r => { const look = { geometry: solidGeometry(r), materials: r.materials, numbers: r.numbers }; looks.set(key, look); return look; }, () => { looks.delete(key); return null; });
  looks.set(key, wait);
  // Only the last few: a weapon being shaped makes a new one with every step.
  if (looks.size > 40) for (const [k, x] of looks) { if (looks.size <= 24) break; if (!x.then && k !== key) looks.delete(k); }
  wait.then(x => x && ready?.());
  return null;
}
export const startMunition = kind => api.get(`/api/munitions/start/${kind}`).then(r => r.munition);

/** The game's own stores a station can show in the view while none of the plane's own weapons hangs there (a station's `original_payload`). */
export const STORES = [['empty', 'A plain marker'], ['rockets', 'Rocket pod'], ['tank', 'Drop tank']];
const stores = new Map();
/** Its picture if it is here already; otherwise null, and `ready` is called when it comes. */
export function storeLook(kind, ready) {
  if (!STORES.some(([k]) => k === kind && k !== 'empty')) return null;
  const have = stores.get(kind); if (have && !have.then) return have;
  const wait = have || api.get(`/api/munitions/store/${kind}`).then(r => { const look = { geometry: solidGeometry(r), materials: r.materials, diameter_m: r.diameter_m }; stores.set(kind, look); return look; }, () => { stores.delete(kind); return null; });
  if (!have) stores.set(kind, wait); if (ready) wait.then(x => x && ready());
  return null;
}
