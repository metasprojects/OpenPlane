// Draws what has left the plane (weapons.js): the weapons on their way, the gun's rounds and smoke. Soft grey smoke only, nothing bright and nothing that blinks.
// Nothing is made before the first shot, and while nothing flies nothing is drawn.
import * as T from 'three';

const PUFFS = 700, TRACERS = 160;
const SMOKE_V = `attribute vec4 look; uniform float uTall; varying vec2 vLook; void main() { vec4 p = modelViewMatrix * vec4(position, 1.0); vLook = look.yz; gl_Position = projectionMatrix * p; gl_PointSize = look.x * uTall / max(0.5, -p.z); }`;
const SMOKE_F = `varying vec2 vLook; void main() { vec2 d = gl_PointCoord - 0.5; float a = (1.0 - smoothstep(0.08, 0.5, length(d))) * vLook.x; if (a < 0.004) discard; gl_FragColor = vec4(mix(vec3(0.30, 0.27, 0.22), vec3(0.72, 0.74, 0.76), vLook.y) * (1.08 - 0.3 * gl_PointCoord.y), a);\n #include <colorspace_fragment>\n }`;

/** @param scene where the plane stands in the middle  @param racks the weapon drawn on each station, or null */
export function makeShots(scene, racks) {
  const group = new T.Group(); group.visible = false; scene.add(group);
  let smoke = null, rounds = null, pencil = null, flame = null, glow = null, next = 0, alive = 0; const flying = new Map(), puffs = [];
  const place = (o, p, f) => o.set(-(p[1] - f.p[1]), -(p[2] - f.p[2]), p[0] - f.p[0]), way = (o, d) => o.set(-d[1], -d[2], d[0]);
  const X = new T.Vector3(), Y = new T.Vector3(), Z = new T.Vector3(), P = new T.Vector3(), K = new T.Vector3(), M = new T.Matrix4(), Q = new T.Quaternion();
  const along = (q, d, up) => { way(Z, d).normalize(); way(Y, up); X.crossVectors(Y, Z); if (X.lengthSq() < 1e-6) X.set(1, 0, 0); X.normalize(); Y.crossVectors(Z, X); return q.setFromRotationMatrix(M.makeBasis(X, Y, Z)); };

  function make() {
    const g = new T.BufferGeometry(); g.setAttribute('position', new T.BufferAttribute(new Float32Array(PUFFS * 3), 3)); g.setAttribute('look', new T.BufferAttribute(new Float32Array(PUFFS * 4), 4));
    smoke = new T.Points(g, new T.ShaderMaterial({ vertexShader: SMOKE_V, fragmentShader: SMOKE_F, uniforms: { uTall: { value: 1 } }, transparent: true, depthWrite: false })); smoke.frustumCulled = false; smoke.renderOrder = 5;
    rounds = new T.InstancedMesh(new T.BoxGeometry(1, 1, 1), new T.MeshBasicMaterial({ color: 0xffd8a0 }), TRACERS); rounds.frustumCulled = false; rounds.count = 0;
    pencil = new T.CylinderGeometry(0.035, 0.035, 1.5, 10).rotateX(Math.PI / 2); flame = new T.ConeGeometry(0.5, 1, 12, 1, true).rotateX(-Math.PI / 2).translate(0, 0, -0.5); glow = new T.MeshBasicMaterial({ color: 0xffb27a, side: T.DoubleSide }); group.add(smoke, rounds);
  }
  /** Smoke: where (world), how fast it drifts, size at first and at last (m), seconds, how thick, how light. */
  function puff(p, v, from, to, life, thick, light) { puffs[next] = { p: [...p], v, from, to, life, thick, light, age: 0 }; next = (next + 1) % PUFFS; }
  const wild = (i, k) => { const x = Math.sin(i * 127.1 + k * 311.7) * 43758.5453; return (x - Math.floor(x)) * 2 - 1; };
  /** Where something came down or was hit: a modest cloud that drifts off within a few seconds. */
  function cloud(p, kg) {
    if (kg < 1) { puff(p, [0, 0, -1], 0.8, 2.4, 1.1, 0.35, 0.25); return; }
    const R = 2 + 1.9 * Math.cbrt(kg); for (let i = 0; i < 14; i++) { const a = [wild(i, 1), wild(i, 2), -Math.abs(wild(i, 3))].map(x => x * R * 0.55); puff([p[0] + a[0], p[1] + a[1], p[2] + a[2] - R * 0.15], [a[0] * 0.16, a[1] * 0.16, -1.2 - R * 0.05 * (1 + wild(i, 4))], R * 0.5, R * (1.3 + 0.3 * wild(i, 5)), 4.5 + 1.5 * wild(i, 6), 0.5, 0.25 + 0.45 * (i / 13)); }
  }

  function body(x) {
    const o = new T.Group(), rack = x.s.kind === 'rockets' ? null : racks[x.i], own = rack ? [].concat(rack.material).map(m => m.clone()) : [new T.MeshStandardMaterial({ color: 0xa9adb0, roughness: 0.5, metalness: 0.2 })];
    const m = new T.Mesh(rack ? rack.geometry : pencil, own.length > 1 ? own : own[0]); if (rack) m.quaternion.copy(rack.quaternion); else if (x.s.kind !== 'rockets') m.scale.set(x.s.diameter_m / 0.07, x.s.diameter_m / 0.07, 1.4);
    const wide = x.s.kind === 'rockets' ? 0.06 : x.s.diameter_m * 0.75, box = (m.geometry.boundingBox || (m.geometry.computeBoundingBox(), m.geometry.boundingBox)), back = m.rotation.x ? box.min.y : box.min.z, fire = new T.Mesh(flame, glow); fire.scale.set(wide, wide, wide * 7); fire.position.z = back * m.scale.z;
    o.add(m, fire); group.add(o); return { o, fire, own, from: null };
  }
  const drop = (x, b) => { group.remove(b.o); for (const m of b.own) m.dispose(); flying.delete(x); };

  return {
    group, cloud: (p, kg) => { if (!smoke) make(); cloud(p, kg); },
    /** @param tall how many pixels one metre is at one metre from the eye */
    draw(arms, f, dt, tall, eye) {
      if (!arms.shots.length && !arms.rounds.length && !arms.events.length && !alive && !flying.size) { if (group.visible) group.visible = false; return; }
      if (!smoke) make(); group.visible = true;
      for (const e of arms.events.splice(0)) cloud(e.p, e.kg);
      for (const [x, b] of flying) if (!arms.shots.includes(x)) drop(x, b);
      for (const x of arms.shots) {
        const b = flying.get(x) || flying.set(x, body(x)).get(x); place(b.o.position, x.p, f); along(b.o.quaternion, x.nose, x.up); b.fire.visible = x.lit;
        // A line of smoke behind the motor: one puff every few metres, however fast it goes.
        if (!x.lit) { b.from = null; continue; } if (!b.from) { b.from = [...x.p]; continue; }
        const d = x.p.map((v, i) => v - b.from[i]), long = Math.hypot(...d), many = Math.min(12, Math.floor(long / 7)); for (let i = 1; i <= many; i++) puff(b.from.map((v, k) => v + d[k] * i / many), [0, 0, -0.4], 0.9, 4.5, 2.6, 0.34, 0.95); if (many) b.from = [...x.p];
      }
      // ---- rounds: every third one is seen, thick enough to be seen from far off
      let k = 0; for (const x of arms.rounds) { if (!x.seen || k >= TRACERS) continue; place(P, x.p, f); const wide = Math.max(0.035, P.distanceTo(eye) * 0.0011); along(Q, x.v, [0, 0, -1]); rounds.setMatrixAt(k++, M.compose(P, Q, K.set(wide, wide, 7))); }
      rounds.count = k; rounds.visible = k > 0; if (k) rounds.instanceMatrix.needsUpdate = true;
      // ---- smoke
      const at = smoke.geometry.attributes.position, look = smoke.geometry.attributes.look; let i = 0;
      for (let j = 0; j < puffs.length; j++) {
        const q = puffs[j]; if (!q) continue; q.age += dt; if (q.age >= q.life) { puffs[j] = null; continue; } const t = q.age / q.life; for (let c = 0; c < 3; c++) q.p[c] += q.v[c] * dt;
        place(P, q.p, f); at.setXYZ(i, P.x, P.y, P.z); look.setXYZW(i, q.from + (q.to - q.from) * (1 - (1 - t) * (1 - t)), q.thick * Math.min(1, q.age / 0.12) * (1 - t), q.light, 0); i++;
      }
      alive = i; smoke.visible = i > 0; smoke.geometry.setDrawRange(0, i); at.needsUpdate = look.needsUpdate = true; smoke.material.uniforms.uTall.value = tall;
    },
    clear() { for (const [x, b] of flying) drop(x, b); puffs.length = 0; next = alive = 0; group.visible = false; },
    dispose() { this.clear(); scene.remove(group); if (!smoke) return; smoke.geometry.dispose(); smoke.material.dispose(); rounds.geometry.dispose(); rounds.material.dispose(); rounds.dispose(); pencil.dispose(); flame.dispose(); glow.dispose(); },
  };
}
