// A gun in a turret as the builder shows it: a collar on the skin, a drum that turns, a fork with the gun in it, its feed, and a barrel with a sleeve and a
// muzzle brake. A stand-in: the game puts one of its own turrets there.
import * as THREE from 'three';

/**
 * @param caliber m; @param dir the way it points (unit vector); @param down true: it hangs under a belly, false: it stands on a back
 * @param std makes a material from { color, roughness, metalness }
 */
export function turretGun(caliber, dir, down, std) {
  const g = new THREE.Group(), k = Math.max(0.6, Math.min(2, caliber / 0.03)), s = down ? -1 : 1;
  const dark = std({ color: 0x24272a, roughness: 0.55, metalness: 0.55 }), steel = std({ color: 0x3d4145, roughness: 0.38, metalness: 0.8 }), black = std({ color: 0x141517, roughness: 0.6, metalness: 0.6 });
  const put = (into, geometry, material, x, y, z, turn) => { const m = new THREE.Mesh(geometry, material); m.position.set(x * k, y * k, z * k); if (turn) m.rotation.set(...turn); into.add(m); return m; };
  const rod = (r0, r1, l, n = 24) => new THREE.CylinderGeometry(r0 * k, r1 * k, l * k, n), box = (x, y, z) => new THREE.BoxGeometry(x * k, y * k, z * k), along = [Math.PI / 2, 0, 0], across = [0, 0, Math.PI / 2];
  // It may reach a little into the skin, which is seldom flat there.
  put(g, rod(0.27, 0.27, 0.16, 40), dark, 0, 0, 0); put(g, rod(0.215, 0.215, 0.14, 40), steel, 0, s * 0.13, 0);
  // Fork and gun turn to where it points; only the gun tips up and down.
  const fork = new THREE.Group(), gun = new THREE.Group(); fork.rotation.y = Math.atan2(dir.x, dir.z); gun.position.y = s * 0.35 * k; gun.rotation.x = -Math.asin(Math.max(-1, Math.min(1, dir.y))); fork.add(gun); g.add(fork);
  for (const x of [-1, 1]) { put(fork, box(0.05, 0.28, 0.25), dark, x * 0.155, s * 0.29, 0); put(fork, rod(0.07, 0.07, 0.03), steel, x * 0.187, s * 0.35, 0, across); }
  put(gun, box(0.20, 0.17, 0.58), dark, 0, 0, -0.03); put(gun, box(0.14, 0.06, 0.34), steel, 0, 0.10, 0.02); put(gun, box(0.10, 0.10, 0.16), black, 0, 0, -0.38);
  put(fork, box(0.07, 0.25, 0.13), steel, -0.235, s * 0.24, -0.10, [0, 0, s * 0.30]);   // the belt's chute, from the drum down to the gun's side
  const long = Math.max(0.7, Math.min(1.7, caliber * 36)) / k, r = caliber / k;
  put(gun, rod(r * 1.55, r * 1.75, 0.34), dark, 0, 0, 0.40, along); put(gun, rod(r * 0.85, r * 1.05, long), steel, 0, 0, 0.26 + long / 2, along);
  put(gun, rod(r * 1.45, r * 1.45, 0.13), black, 0, 0, 0.26 + long, along); put(gun, rod(r * 0.5, r * 0.5, 0.134), std({ color: 0x050505, roughness: 1 }), 0, 0, 0.262 + long, along);
  return g;
}
