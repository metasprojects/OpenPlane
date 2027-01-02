// What turns while the engines run: propellers, their spinners and a jet's fan. At speed the eye sees no blades but a faint disc, so a propeller becomes one.
import * as T from 'three';

/** A see-through disc with a soft shimmer for each blade. */
export function blur(blades) {
  const c = document.createElement('canvas'); c.width = c.height = 256; const g = c.getContext('2d'), turn = g.createConicGradient(0, 128, 128), n = Math.max(2, blades);
  for (let i = 0; i < n; i++) { const a = i / n, w = 1 / n; turn.addColorStop(a, 'rgba(30,32,35,.50)'); turn.addColorStop(a + w * 0.16, 'rgba(38,40,44,.20)'); turn.addColorStop(a + w * 0.6, 'rgba(46,48,52,.10)'); turn.addColorStop(a + w * 0.985, 'rgba(38,40,44,.16)'); }
  g.fillStyle = turn; g.beginPath(); g.arc(128, 128, 126, 0, 7); g.fill(); const edge = g.createRadialGradient(128, 128, 0, 128, 128, 127); edge.addColorStop(0, 'rgba(0,0,0,.5)'); edge.addColorStop(0.55, 'rgba(0,0,0,.95)'); edge.addColorStop(0.96, 'rgba(0,0,0,.8)'); edge.addColorStop(1, 'rgba(0,0,0,0)');
  g.globalCompositeOperation = 'destination-in'; g.fillStyle = edge; g.fillRect(0, 0, 256, 256); const t = new T.CanvasTexture(c); t.colorSpace = T.SRGBColorSpace; return t;
}

/**
 * @param root the plane's drawing; @param engines the flight's numbers, each with at [x, y, z]
 * @returns { turn(running, dt), back() }: running(i) is how hard engine i runs, 0 to 1
 */
export function turningParts(root, engines) {
  const parts = [], made = [], p = new T.Vector3(); root.updateMatrixWorld(true);
  root.traverse(o => {
    const kind = o.userData.turns; if (!kind) return; root.worldToLocal(o.getWorldPosition(p)); const at = [p.x, p.y, p.z];
    // The drawing's right may be the flight's left: only how far out counts, and both sides run alike.
    const off = e => Math.hypot(Math.abs(e.at[0]) - Math.abs(at[0]), e.at[1] - at[1], e.at[2] - at[2]); let i = 0; engines.forEach((e, k) => { if (off(e) < off(engines[i]) - 1e-6) i = k; });
    parts.push({ o, kind, i, was: o.rotation.z, seen: o.visible, disc: null });
  });
  for (const x of parts) {
    if (x.kind !== 'propeller') continue; const box = new T.Box3().setFromBufferAttribute(x.o.geometry.attributes.position), r = Math.max(box.max.x, box.max.y, -box.min.x, -box.min.y), old = x.o.parent.children.find(c => c.userData.disc);
    const m = new T.MeshBasicMaterial({ map: blur(x.o.userData.blades || 3), transparent: true, depthWrite: false, side: T.DoubleSide }), d = new T.Mesh(new T.CircleGeometry(r, 64), m); d.position.z = (box.min.z + box.max.z) / 2; d.visible = false; d.renderOrder = 4; x.o.parent.add(d); x.disc = d; x.old = old; x.oldSeen = old?.visible; if (old) old.visible = false; made.push(d);
  }
  return {
    turn(running, dt) {
      for (const x of parts) {
        const run = Math.max(0, Math.min(1, running(x.i))), fast = x.kind === 'propeller' ? 5 + 150 * run : 30 * run;
        // Faster than the screen can show, a propeller seems to creep: the disc's shimmer does, slowly enough never to flicker.
        x.o.rotation.z -= Math.min(fast, 16) * dt * (run > 0.005 ? 1 : 0); if (!x.disc) continue; const seen = run < 0.12 ? 0 : Math.min(1, (run - 0.12) / 0.12); x.disc.rotation.z -= 1.4 * dt; x.disc.visible = seen > 0; x.disc.material.opacity = seen; x.o.visible = seen < 1;
      }
    },
    back() { for (const x of parts) { x.o.rotation.z = x.was; x.o.visible = x.seen; if (x.old) x.old.visible = x.oldSeen; } for (const d of made) { d.parent?.remove(d); d.material.map.dispose(); d.material.dispose(); d.geometry.dispose(); } },
  };
}
