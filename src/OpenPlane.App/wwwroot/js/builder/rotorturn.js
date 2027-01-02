// Rotors turning in the builder's view, to try them out. Slowly you see the blades go round; at speed the eye sees no blades but a faint disc with the
// colour of the blades' ends round its edge. Nothing here turns or changes faster than a few times a second, so the picture never flickers.
import * as THREE from 'three';
import { blur } from '../flight/turning.js';
import { LOOK } from './rotors.js';

const discs = new Map();   // blades -> picture of the disc
const SLOW = 4, SHIMMER = 0.5, FADE = [0.3, 0.55];   // rad/s the blades are shown at, at most; rad/s of the disc; from here to here blades become a disc

/** A flat ring that rises a little towards its edge, as blades do that carry weight. */
function ring(from, to, rise, material) {
  const g = new THREE.RingGeometry(from, to, 96, 1), p = g.attributes.position;
  for (let i = 0; i < p.count; i++) p.setZ(i, Math.hypot(p.getX(i), p.getY(i)) * rise);
  const m = new THREE.Mesh(g, material); m.renderOrder = 4; m.raycast = () => {}; return m;   // (a click goes through to what lies behind)
}

function disc(item) {
  const n = Math.max(2, Math.round(+item.blades || 4)), R = Math.max(0.1, +item.radius_m || 1), look = { ...LOOK, ...item.look }, main = (item.role || 'main') === 'main';
  if (!discs.has(n)) discs.set(n, blur(n));
  const o = new THREE.Group(), rise = main ? Math.tan(2.2 * Math.PI / 180) : 0, flat = { transparent: true, depthWrite: false, side: THREE.DoubleSide, opacity: 0 };
  o.add(ring(R * Math.max(0.08, (+look.root_cut_pct || 18) / 100), R, rise, new THREE.MeshBasicMaterial({ ...flat, map: discs.get(n) })));
  o.children[0].userData.most = 1;
  if (look.tip_color && item.role !== 'fan') { const c = new THREE.Color().setRGB(...look.tip_color.slice(0, 3)); o.add(ring(R * 0.93, R, rise, new THREE.MeshBasicMaterial({ ...flat, color: c }))); o.children[1].userData.most = 0.3; }
  o.name = 'rotor-disc'; return o;
}

/**
 * Puts every rotor where it is after dt seconds more. rotors: [{ item, shape }] with the group the viewport draws it in; angles: Map id -> how far each has
 * turned, kept by the caller; share: 0 stands still, 1 is full speed.
 */
export function turnRotors(rotors, angles, share, dt) {
  const seen = Math.max(0, Math.min(1, (share - FADE[0]) / (FADE[1] - FADE[0])));
  for (const { item, shape } of rotors) {
    // Seen from above counter-clockwise; the same way round that the blades' front edges point (RotorMesh.Sense).
    const way = item.direction === 'cw' ? 1 : -1, a = share > 0 ? (angles.get(item.id) || 0) + way * SLOW * Math.min(1, share / FADE[1]) * dt : 0; angles.set(item.id, a);
    let d = shape.getObjectByName('rotor-disc'); if (seen > 0 && !d) shape.add(d = disc(item));
    for (const o of shape.children) {
      if (!o.userData.turns) continue;
      o.rotation.z = a; if (o.userData.part === 'blades') o.visible = seen < 1;
    }
    if (!d) continue; d.visible = seen > 0; d.rotation.z += way * SHIMMER * dt; for (const m of d.children) m.material.opacity = seen * m.userData.most;
  }
}
