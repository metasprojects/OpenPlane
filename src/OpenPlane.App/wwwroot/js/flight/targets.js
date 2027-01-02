// Draws the things to aim at (Range in weapons.js): four boxes on white discs in the grass left of the runway's far end, and a balloon.
import * as T from 'three';

/** @param scene the country's (land.js)  @param range where they are and what was hit */
export function makeTargets(scene, range) {
  const group = new T.Group(); group.visible = false; scene.add(group); let made = null;
  function make() {
    const flat = (color, units) => new T.MeshLambertMaterial({ color, polygonOffset: true, polygonOffsetFactor: -2, polygonOffsetUnits: units }), white = flat(0xe6e4dc, -40), red = flat(0xb8382c, -80), box = new T.MeshLambertMaterial({ color: 0xd9772b }), burnt = new T.MeshLambertMaterial({ color: 0x3a3632 }), rope = new T.MeshLambertMaterial({ color: 0x4a4034 });
    const disc = new T.CircleGeometry(20, 40).rotateX(-Math.PI / 2), ring = new T.RingGeometry(11, 15, 40).rotateX(-Math.PI / 2), crate = new T.BoxGeometry(8, 5, 8).translate(0, 2.5, 0), stripe = new T.SphereGeometry(9, 24, 16), band = new T.CylinderGeometry(9.1, 9.1, 3.4, 24, 1, true), basket = new T.BoxGeometry(2, 1.6, 2);
    const put = (g, m, parent, y = 0) => { const o = new T.Mesh(g, m); o.position.y = y; parent.add(o); return o; };
    made = { all: range.all.map(t => { const o = new T.Group(); group.add(o); if (t.air) { put(stripe, red, o); put(band, white, o); put(basket, rope, o, -12); return { o }; } put(disc, white, o, 0.15); put(ring, red, o, 0.3); return { o, crate: put(crate, box, o) }; }), box, burnt, free: [disc, ring, crate, stripe, band, basket, white, red, box, burnt, rope] };
  }
  return {
    draw(f, on) {
      if (!on) { group.visible = false; return; } if (!made) make(); group.visible = true; group.position.set(f.p[1], -f.height, -f.p[0]);
      range.all.forEach((t, i) => { const { o, crate } = made.all[i]; o.position.set(-t.p[1], -t.p[2], t.p[0]); if (crate) { crate.material = t.hit ? made.burnt : made.box; crate.scale.y = t.hit ? 0.35 : 1; } else o.visible = !t.hit; });
    },
    dispose() { scene.remove(group); for (const x of made?.free || []) x.dispose(); },
  };
}
