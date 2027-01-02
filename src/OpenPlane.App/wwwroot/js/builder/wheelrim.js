// A landing gear wheel's metal: a light alloy rim with cooling holes on both faces, the dark brakes behind them, a cap with its bolts, and the brake dust that
// settles on it. Only the app's own look: in the game the stock plane's leg and wheels are there.
import * as THREE from 'three';

const lathe = (line, r, h, mat, n = 40) => { const m = new THREE.Mesh(new THREE.LatheGeometry(line.map(([a, b]) => new THREE.Vector2(a * r, b * h)), n), mat); m.rotation.z = Math.PI / 2; return m; };

/** `r` the wheel's radius, `h` half its width; `shade` wraps a material as the plane's other parts have it. The axle lies along x. */
export function wheelRim(r, h, shade = m => m) {
  const g = new THREE.Group(), paint = (color, roughness, metalness) => shade(new THREE.MeshStandardMaterial({ color, roughness, metalness }));
  const alloy = paint(0xa9aba4, 0.55, 0.35), dusty = paint(0x7d7a70, 0.8, 0.15), brakes = paint(0x24231f, 0.85, 0.3), cap = paint(0x8f918c, 0.4, 0.6), bolt = paint(0x4a4b48, 0.5, 0.7);
  // The flange the tyre sits on, dulled by dust, and the brake pack inside.
  g.add(lathe([[0.50, -0.50], [0.53, -0.74], [0.62, -0.76], [0.62, 0.76], [0.53, 0.74], [0.50, 0.50]], r, h, dusty), lathe([[0.02, -0.30], [0.50, -0.30], [0.50, 0.30], [0.02, 0.30]], r, h, brakes));
  const holes = 9, plate = new THREE.Shape(); plate.absarc(0, 0, r * 0.52, 0, Math.PI * 2);
  for (let i = 0; i < holes; i++) { const a = i / holes * Math.PI * 2, hole = new THREE.Path(); hole.absarc(Math.cos(a) * r * 0.385, Math.sin(a) * r * 0.385, r * 0.078, 0, Math.PI * 2, true); plate.holes.push(hole); }
  const thick = h * 0.10, face = new THREE.ExtrudeGeometry(plate, { depth: thick, bevelEnabled: true, bevelThickness: h * 0.03, bevelSize: r * 0.008, bevelSegments: 1, curveSegments: 18 });
  for (const side of [-1, 1]) {
    const m = new THREE.Mesh(face, alloy); m.rotation.y = side * Math.PI / 2; m.position.x = side * h * 0.40; g.add(m);
    g.add(lathe([[0.02, side * 0.50], [0.20, side * 0.52], [0.17, side * 0.74], [0.11, side * 0.86], [0.02, side * 0.88]].sort((p, q) => p[1] - q[1]), r, h, cap, 24));
    for (let i = 0; i < 9; i++) { const a = (i + 0.5) / 9 * Math.PI * 2, b = new THREE.Mesh(new THREE.CylinderGeometry(r * 0.022, r * 0.022, h * 0.10, 6), bolt); b.rotation.z = Math.PI / 2; b.position.set(side * h * 0.57, Math.cos(a) * r * 0.255, Math.sin(a) * r * 0.255); g.add(b); }
  }
  return g;
}
