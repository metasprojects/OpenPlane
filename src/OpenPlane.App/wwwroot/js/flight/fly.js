// Flying the plane inside the app: the plane as it stands in the builder, the country under it (land.js), its body in the air (sim.js), keys, mouse or pad.
import * as T from 'three';
import { esc, html, modal } from '../ui.js';
import { api } from '../api.js';
import { turningParts } from './turning.js';
import { Flight, out } from './sim.js';
import { makeLand, groundAt, SUN } from './land.js';
import { makeHud } from './hud.js';
import { measures } from './measure.js';
import { liveCockpit } from './cockpit.js';
import { pieces, stands, inWords, sitsOn } from './damage.js';
import { Arms, Range } from './weapons.js';
import { makeShots } from './shots.js';
import { makeTargets } from './targets.js';

const clamp = (v, a, b) => Math.max(a, Math.min(b, v)), V3 = (n, e, d) => new T.Vector3(-e, -d, n), V = a => V3(...a);
const VIEWS = [['behind', 'Behind'], ['cockpit', 'Cockpit'], ['flyby', 'Fly-by']], STARTS = [['runway', 'Runway'], ['air', 'In the air'], ['landing', 'Landing']];
const KEYS = [['S  W', 'nose up, nose down (or ↓ ↑)'], ['A  D', 'roll left, roll right (or ← →)'], ['Q  E', 'pedals'], ['Shift  X', 'more, less throttle'], ['G', 'wheels and flaps'], ['B', 'airbrake, brakes on the ground'], ['I', 'engines off and on'], ['Click', 'in the cockpit: works switches, the gear lever and screens'], ['V', 'next view; drag to look round'], ['M', 'steer with the mouse'], ['P  R', 'pause, start again']];

/** How much faster than empty a plane has to fly with everything on. */
const LOADED = n => Math.sqrt(1 + n.stores.reduce((kg, s) => kg + s.kg, 0) / (n.empty_kg + n.fuel_kg));

function flame(radius) {
  const c = document.createElement('canvas'); c.width = 256; c.height = 64; const x = c.getContext('2d'), im = x.createImageData(256, 64);
  for (let j = 0; j < 64; j++) for (let i = 0; i < 256; i++) { const u = i / 255, v = Math.abs(j - 31.5) / 31.5, w = 0.7 - 0.25 * u, edge = Math.exp(-((v / w) ** 4) * 1.6), q = (u * 6.4) % 1, core = (0.16 + 0.12 * Math.sin(Math.PI * q)) * (1 - 0.45 * u), shock = Math.exp(-((v / core) ** 2)) * (0.2 + 0.8 * Math.sin(Math.PI * q) ** 1.3) * (1 - u) ** 1.15, haze = edge * (1 - u) ** 1.5, k = (j * 256 + i) * 4; im.data[k] = Math.min(255, haze * 165 + shock * 235); im.data[k + 1] = Math.min(255, haze * 74 + shock * 170); im.data[k + 2] = Math.min(255, haze * 70 + shock * 125); im.data[k + 3] = 255; }
  x.putImageData(im, 0, 0); const t = new T.CanvasTexture(c); t.colorSpace = T.SRGBColorSpace; const L = radius * 11, g = new T.Group(), m = new T.MeshBasicMaterial({ map: t, blending: T.AdditiveBlending, transparent: true, depthWrite: false, side: T.DoubleSide });
  for (let i = 0; i < 3; i++) { const p = new T.Mesh(new T.PlaneGeometry(L, radius * 2.1).translate(L / 2, 0, 0), m); p.rotation.order = 'YXZ'; p.rotation.y = Math.PI / 2; p.rotation.x = i * Math.PI / 3; g.add(p); } g.userData.m = m; return g;
}

/** @param o.viewport the builder's 3D view; o.body what /api/flight wants; o.name; o.start; o.hurt pieces it flies without (damage.js) */
export async function flyHere({ viewport, body, name, start = 'runway', hurt = [] }) {
  const n = await api.post('/api/flight', body);
  let end = () => {};
  await modal(close => { const el = html(`<div class="fl" tabindex="0" autofocus></div>`); queueMicrotask(() => { end = run(el, n, viewport, name, start, close, hurt); }); return el; }, { className: 'fl-dialog', label: `Flying ${name}`, leave: close => close() });
  end();
}

function run(el, n, viewport, name, start, close, hurt) {
  el.innerHTML = `<canvas class="fl-hud"></canvas><div class="fl-tag" hidden></div>
    <div class="fl-bar"><button type="button" data-do="back">‹ Back to plane</button><b>${esc(name)}</b>
      <span class="fl-seg" role="group" aria-label="Start">${STARTS.map(([id, t]) => `<button type="button" data-start="${id}">${t}</button>`).join('')}</span>
      ${n.stores.length ? `<span class="fl-seg" role="group" aria-label="Weapons"><button type="button" data-load="1" title="Carries everything its stations hold: heavier, more drag (L)">With weapons</button><button type="button" data-load="0" title="Nothing on the stations (L)">Empty</button></span>` : ''}<span class="fl-sp"></span>
      <span class="fl-seg" role="group" aria-label="View">${VIEWS.map(([id, t]) => `<button type="button" data-view="${id}">${t}</button>`).join('')}</span>
      <button type="button" data-do="mouse" aria-pressed="false" title="Steer with the mouse (M)">Mouse steers</button><button type="button" data-do="damage" aria-pressed="false" title="Shoot a wing, a tail or an engine off and see if it still flies">Damage</button><button type="button" data-do="check" title="Flies set manoeuvres and compares them with the app's numbers">Check the numbers</button><button type="button" data-do="keys">Keys</button></div>
    <div class="fl-card fl-keys"><h3>Keys</h3><dl>${[...KEYS, ...(n.stores.length || n.guns.length ? [['Space  Tab', 'fire or drop, next weapon']] : []), ...(n.stores.length ? [['L', 'with weapons or empty']] : [])].map(([a, b]) => `<dt>${a}</dt><dd>${b}</dd>`).join('')}</dl></div>
    <div class="fl-card fl-hurt" hidden></div><div class="fl-card fl-check" hidden></div><div class="fl-card fl-end" hidden></div>`;
  const $ = s => el.querySelector(s), lent = viewport.lend(el), { renderer, root } = lent, land = makeLand(renderer), hud = makeHud($('.fl-hud')), scene = new T.Scene(), craft = new T.Group(), f = new Flight(n, groundAt);
  scene.environment = lent.light; const sun = new T.DirectionalLight(0xfff6ea, 1.9); sun.position.copy(SUN).multiplyScalar(50); scene.add(sun, craft); craft.add(root);
  const wide = new T.PerspectiveCamera(55, 1, 1, 260000), close2 = new T.PerspectiveCamera(55, 1, 0.05, 6000), size = Math.max(n.length, n.span), flames = n.engines.filter(e => e.nozzle).map(e => { const g = flame(Math.max(0.12, e.nozzle_radius || 0.4)); g.position.set(...e.nozzle); g.visible = false; g.userData.i = n.engines.indexOf(e); root.add(g); return g; }), turning = turningParts(root, n.engines), cockpit = liveCockpit(root);
  f.sits = 0; f.mostG = 1;
  let view = 'behind', paused = false, mouse = null, look = { yaw: 0, pitch: 0 }, zoom = 1, raf = 0, last = 0, gone = false, dir = new T.Vector3(0, 0, 1), up = new T.Vector3(0, 1, 0), stand = null, moved = '', told = 0, W = 1, H = 1, where = start, flown = false, frames = 0, armed = n.stores.length > 0;
  const held = new Set(), key = { pitch: 0, roll: 0, yaw: 0 };

  // ---- what hangs on it: shown while it is there
  const racks = lent.stores(n.stores.map(s => s.at)), hang = () => racks.forEach((o, i) => { if (o) o.visible = !!f.load[i] && (f.load[i].left > 0 || f.load[i].store.rounds > 1); });
  const range = new Range(groundAt), arms = f.arms = new Arms(f, range), shots = makeShots(scene, racks), targets = makeTargets(land.scene, range); let used = arms.last, fall = null, looked = 0, tell = 0;
  const loadUp = on => { if (!n.stores.length) return; armed = on; begin(where); };

  // ---- what is shot off
  const all = pieces(n), missing = new Set(hurt.filter(k => all.some(p => p.key === k)));
  const lose = () => { f.lose([...missing]); lent.without(f.lost.surfaces, sitsOn); $('[data-do=damage]').setAttribute('aria-pressed', missing.size > 0 || !$('.fl-hurt').hidden); };
  function damage(open = $('.fl-hurt').hidden) {
    const c = $('.fl-hurt'); c.hidden = !open; $('[data-do=damage]').setAttribute('aria-pressed', open || missing.size > 0); if (!open) return; $('.fl-check').hidden = true;
    const gone = new Set([...missing, ...all.filter(p => p.surface ? f.lost.surfaces.includes(p.surface) : f.lost.engines.includes(p.engine)).map(p => p.key)]);
    c.innerHTML = `<h3>Shoot something off</h3><p>${missing.size ? esc(inWords(stands(n, [...missing]))) : 'Click a part to lose it while you fly. What hangs on a wing goes with it.'}</p><div class="fl-parts">${all.map(p => `<button type="button" data-lose="${esc(p.key)}" aria-pressed="${gone.has(p.key)}">${esc(p.name)}</button>`).join('')}</div><div class="fl-row"><button type="button" data-do="mend" ${missing.size ? '' : 'disabled'}>Put everything back</button><button type="button" data-do="damage">Close</button></div>`;
  }
  // A wing torn off by pulling flies away on its own: slowed hard by the air, tumbling, down to the ground.
  let scrap = null;
  const sweep = () => { if (scrap) { scene.remove(scrap.body); scrap.piece.dispose(); missing.delete(scrap.key); } scrap = null; };
  function tearOff() {
    const t = f.torn, piece = lent.loose(t.surfaces, sitsOn), body = new T.Group(), at = piece.middle.clone().add(root.position).applyQuaternion(craft.quaternion), outward = new T.Vector3(-t.side, 0.9, -0.3).applyQuaternion(craft.quaternion);
    piece.group.position.copy(piece.middle).negate(); body.add(piece.group); body.position.copy(at); body.quaternion.copy(craft.quaternion); scene.add(body); missing.add(t.key); lose();
    scrap = { key: t.key, piece, body, v: V(f.v).addScaledVector(outward, 9), spin: new T.Vector3(-3.2, 1.1, -5.5 * (t.side || 1)) };
  }
  function tumble(dt) {
    const { body, v, spin, piece } = scrap, speed = v.length(), slow = Math.min(0.9, 9.8 / 3600 * speed * dt); v.multiplyScalar(1 - slow); v.y -= 9.8 * dt; body.position.addScaledVector(v, dt).addScaledVector(V(f.v), f.crashed ? 0 : -dt);
    body.quaternion.multiply(new T.Quaternion().setFromAxisAngle(spin.clone().normalize(), spin.length() * dt)); body.visible = body.position.length() < 5000 && body.position.y > -f.above - 2; piece.placed();
  }
  const loses = key => { missing.has(key) ? missing.delete(key) : missing.add(key); lose(); damage(true); };

  function begin(how) {
    sweep(); where = how; const v = (n.expected.stall || 60) * (armed ? LOADED(n) : 1); f.mostG = 1; flown = false; stand = null; $('.fl-end').hidden = true; paused = false;
    if (how === 'air') f.start({ armed, north: -3000, height: 1500, speed: Math.max(1.8 * v, Math.min(n.expected.corner || 150, 230)), throttle: 0.75 });
    else if (how === 'landing') { f.start({ armed, north: -4200, height: 260, speed: 1.45 * v, throttle: 0.35 }); f.stick.gear = f.pos.gear = 1; f.stick.flaps = f.pos.flaps = 1; }
    else { f.start({ armed, north: 0 }); f.stick.flaps = f.pos.flaps = 1; }
    lose(); arms.reset(); shots.clear(); used = arms.last; fall = null; hang();
    // How high its middle is while it stands on its wheels.
    f.sits = f.cg[0] - (n.wheels.length ? Math.min(...n.wheels.map(w => w.at[1])) : Math.min(...n.corners.map(c => c[1]))); f.nose = out(f.q, [1, 0, 0]); dir.copy(V(f.nose)); up.set(0, 1, 0); press(); el.focus();
  }
  const press = () => { for (const b of el.querySelectorAll('[data-view]')) b.setAttribute('aria-pressed', b.dataset.view === view); for (const b of el.querySelectorAll('[data-start]')) b.setAttribute('aria-pressed', b.dataset.start === where); for (const b of el.querySelectorAll('[data-load]')) b.setAttribute('aria-pressed', (b.dataset.load === '1') === armed); $('[data-do=mouse]').setAttribute('aria-pressed', !!mouse); };
  const setView = v => { view = v; stand = null; look = { yaw: 0, pitch: 0 }; press(); };
  const wheels = () => { if (!f.onGround || f.stick.gear === 0) f.stick.gear = f.stick.gear ? 0 : 1; };

  // ---- hands
  const down = e => {
    // (Space still held from firing doesn't press the button that has just come up.)
    if (e.target.closest?.('button, input') && (e.key === ' ' || e.key === 'Enter')) { if (e.repeat) { e.preventDefault(); e.stopPropagation(); } return; } const k = e.key.toLowerCase(), space = k === ' ', tab = k === 'tab' && arms.armed && !e.shiftKey && !e.target.closest?.('button, input'); if (e.ctrlKey || e.metaKey || e.altKey) return;
    if ('wasdqexgbvmprhil'.includes(k) || k === 'shift' || k.startsWith('arrow') || space || tab) e.preventDefault(); e.stopPropagation(); held.add(k); if (e.repeat) return;
    if (space) { if (!paused) arms.trigger(true); } else if (tab) arms.next(); else if (k === 'g') wheels(); else if (k === 'i') f.stick.engines = f.stick.engines ? 0 : 1; else if (k === 'v') setView(VIEWS[(VIEWS.findIndex(x => x[0] === view) + 1) % VIEWS.length][0]); else if (k === 'm') steer(); else if (k === 'p') paused = !paused; else if (k === 'r') begin(where); else if (k === 'h') keys(); else if (k === 'l') loadUp(!armed);
  }, upKey = e => { held.delete(e.key.toLowerCase()); if (e.key === ' ') arms.trigger(false); e.stopPropagation(); }, blur = () => { held.clear(); arms.trigger(false); };
  const steer = () => { mouse = mouse ? null : [0, 0]; press(); }, keys = () => { const c = $('.fl-keys'); c.hidden = !c.hidden; };
  let drag = null, from = null, over2 = null; const area = lent.canvas, tag = $('.fl-tag');
  // In the cockpit view: what the pointer is on, by name, and a click works it.
  const find = e => { const r = area.getBoundingClientRect(); return view === 'cockpit' && !f.crashed ? cockpit.near([e.clientX - r.left, e.clientY - r.top], close2, W, H) : null; };
  const point = hit => { over2 = hit; tag.hidden = !hit; area.style.cursor = hit ? 'pointer' : ''; if (hit) { tag.textContent = cockpit.named(hit, f); tag.style.left = `${hit.at[0]}px`; tag.style.top = `${hit.at[1]}px`; } };
  const pd = e => { from = [e.clientX, e.clientY]; drag = [e.clientX, e.clientY]; area.setPointerCapture?.(e.pointerId); el.focus(); }, pm = e => { point(drag ? null : find(e)); if (mouse && !drag) mouse = [clamp((e.clientX - W / 2) / (H * 0.3), -1, 1), clamp((H / 2 - e.clientY) / (H * 0.3), -1, 1)]; if (drag) { look.yaw += (e.clientX - drag[0]) * 0.006; look.pitch = clamp(look.pitch + (e.clientY - drag[1]) * 0.005, -1.3, 1.3); drag = [e.clientX, e.clientY]; } }, pu = e => { const still = from && Math.hypot(e.clientX - from[0], e.clientY - from[1]) < 6; drag = from = null; const hit = still ? find(e) : null; if (hit) { cockpit.press(hit, f, { gear: wheels }); point(hit); } }, wheel = e => { e.preventDefault(); zoom = clamp(zoom * (1 + Math.sign(e.deltaY) * 0.1), 0.45, 5); }, menu = e => e.preventDefault();
  el.addEventListener('keydown', down); el.addEventListener('keyup', upKey); window.addEventListener('blur', blur); area.addEventListener('pointerdown', pd); area.addEventListener('pointermove', pm); area.addEventListener('pointerup', pu); area.addEventListener('wheel', wheel, { passive: false }); area.addEventListener('contextmenu', menu); area.addEventListener('dblclick', () => { look = { yaw: 0, pitch: 0 }; });
  el.addEventListener('click', e => { const b = e.target.closest('button'); if (!b) return; if (b.dataset.view) setView(b.dataset.view); else if (b.dataset.start) begin(b.dataset.start); else if (b.dataset.load) loadUp(b.dataset.load === '1'); else if (b.dataset.lose) loses(b.dataset.lose); else ({ back: close, damage: () => damage(), mend: () => { missing.clear(); lose(); damage(true); }, mouse: steer, keys, check, again: () => begin(where), air: () => begin('air'), nocheck: () => { $('.fl-check').hidden = true; } })[b.dataset.do]?.(); if (b.dataset.do !== 'back') el.focus(); });

  const padWas = []; let pad = null;
  function hands(dt) {
    const is = (...k) => k.some(x => held.has(x)) ? 1 : 0, ease = (at, to, r) => at + clamp(to - at, -dt * r, dt * r), s = f.stick;
    key.pitch = ease(key.pitch, is('s', 'arrowdown') - is('w', 'arrowup'), 3.2); key.roll = ease(key.roll, is('d', 'arrowright') - is('a', 'arrowleft'), 5); key.yaw = ease(key.yaw, is('e') - is('q'), 3);
    s.pitch = key.pitch; s.roll = key.roll; s.yaw = key.yaw; if (mouse) { const soft = v => Math.sign(v) * v * v; if (!key.pitch) s.pitch = soft(mouse[1]); if (!key.roll) s.roll = soft(mouse[0]); }
    s.throttle = clamp(s.throttle + (is('shift') - is('x')) * dt * 0.55, 0, 1); const b = is('b');
    pad = navigator.getGamepads ? [...navigator.getGamepads()].find(p => p && p.connected) : null; let pb = 0;
    if (pad) {
      const z = v => Math.abs(v) < 0.12 ? 0 : (v - Math.sign(v) * 0.12) / 0.88, on = i => !!pad.buttons[i]?.pressed, once = i => on(i) && !padWas[i], x = z(pad.axes[0] || 0), y = z(pad.axes[1] || 0); if (x) s.roll = x * Math.abs(x) ** 0.4; if (y) s.pitch = y * Math.abs(y) ** 0.4;
      const yaw = (on(5) ? 1 : 0) - (on(4) ? 1 : 0); if (yaw) s.yaw = yaw; s.throttle = clamp(s.throttle + ((pad.buttons[7]?.value || 0) - (pad.buttons[6]?.value || 0)) * dt * 0.7, 0, 1); pb = on(1) ? 1 : 0; if (once(3)) wheels(); if (once(0)) setView(VIEWS[(VIEWS.findIndex(v => v[0] === view) + 1) % VIEWS.length][0]); if (once(9)) paused = !paused; if (once(8)) begin(where); if (once(2)) arms.trigger(true); else if (padWas[2] && !on(2)) arms.trigger(false); if (once(15)) arms.next();
      const lx = z(pad.axes[2] || 0), ly = z(pad.axes[3] || 0); if (lx || ly) { look.yaw += lx * dt * 2.4; look.pitch = clamp(look.pitch + ly * dt * 1.8, -1.3, 1.3); } pad.buttons.forEach((q, i) => { padWas[i] = q.pressed; });
    }
    s.brake = b || pb; s.wheelBrake = b || pb; s.flaps = n.wheels_up ? s.gear : f.speed < (n.expected.stall || 50) * f.heavier * 1.6 ? 1 : 0;
  }

  // ---- eyes
  function eyes(dt) {
    const c = wide, q = craft.quaternion, nose = V(f.nose), way = f.speed > 15 ? V(f.v).normalize() : nose.clone(), top = V(out(f.q, [0, 0, -1])); let fov = 55;
    if (view === 'cockpit') { c.position.set(-n.eye[0], n.eye[1] - f.cg[0], n.eye[2] - f.cg[1]).applyQuaternion(q); c.quaternion.copy(q).multiply(new T.Quaternion().setFromEuler(new T.Euler(look.pitch, Math.PI - look.yaw, 0, 'YXZ'))); fov = 68; }
    else if (view === 'flyby') {
      if (!stand || stand.clone().sub(new T.Vector3(...f.p)).length() > Math.max(260, f.speed * 2.4)) { const s = Math.max(f.speed, 25), side = out(f.q, [0, 1, 0]), a = f.p.map((p, i) => p + f.v[i] * (s > 30 ? 1.7 : 0) + side[i] * (size * 1.1 + 10) + f.nose[i] * (s > 30 ? 0 : 30)); a[2] = Math.min(a[2] - 4, -(groundAt(a[0], a[1]).h + 2)); stand = new T.Vector3(...a); }
      c.position.copy(V3(stand.x - f.p[0], stand.y - f.p[1], stand.z - f.p[2])); c.up.set(0, 1, 0); c.lookAt(0, 0, 0); fov = clamp(2 * Math.atan(size * 0.9 / Math.max(20, c.position.length())) * 57.3, 7, 60) * zoom ** 0.5;
    } else {
      const lag = 1 - Math.exp(-dt * 4.5); dir.lerp(way.clone().lerp(nose, 0.35).normalize(), lag).normalize(); const steep = clamp((Math.abs(dir.y) - 0.7) / 0.28, 0, 1); up.lerp(new T.Vector3(0, 1, 0).lerp(top, 0.12 + 0.88 * steep).normalize(), lag).normalize();
      const right = dir.clone().cross(up).normalize(), u = right.clone().cross(dir), far = size * 1.55 * zoom + 3, d = dir.clone().applyAxisAngle(u, -look.yaw).applyAxisAngle(right.clone().applyAxisAngle(u, -look.yaw), -look.pitch - 0.13);
      c.position.copy(d).multiplyScalar(-far); const low = -(f.above - 1.2); if (c.position.y < low) c.position.y = low; c.up.copy(u); c.lookAt(u.clone().multiplyScalar(far * 0.1)); 
    }
    c.fov += (fov - c.fov) * Math.min(1, dt * 6); if (view === 'flyby') c.fov = fov; c.aspect = W / H; c.updateProjectionMatrix(); c.updateMatrixWorld(); close2.position.copy(c.position); close2.quaternion.copy(c.quaternion); close2.fov = c.fov; close2.aspect = c.aspect; close2.updateProjectionMatrix(); close2.updateMatrixWorld();
  }
  const P = new T.Vector3(); const at = d => { P.copy(V(d)).multiplyScalar(5000).add(wide.position).project(wide); return P.z > 1 || P.z < -1 ? null : [(P.x + 1) / 2 * W, (1 - P.y) / 2 * H]; };

  const spot = p => { P.copy(V3(p[0] - f.p[0], p[1] - f.p[1], p[2] - f.p[2])).project(wide); return P.z > 1 || P.z < -1 ? null : [(P.x + 1) / 2 * W, (1 - P.y) / 2 * H]; };

  function shape() { const w = el.clientWidth, h = el.clientHeight, r = Math.min(window.devicePixelRatio || 1, 2); if (w === W && h === H) return; W = Math.max(1, w); H = Math.max(1, h); renderer.setSize(W, H, false); hud.size(W, H, r); }
  function draw(dt, still = paused) {
    shape(); const X = V(out(f.q, [0, -1, 0])), Y = V(out(f.q, [0, 0, -1])), Z = V(f.nose); craft.quaternion.setFromRotationMatrix(new T.Matrix4().makeBasis(X, Y, Z)); root.position.set(0, -f.cg[0], -f.cg[1]); if (f.torn && !scrap) tearOff();
    const r2 = v => Math.round(v * 50) / 50, tries = { pitch: r2(f.pos.pitch), roll: r2(f.pos.roll), yaw: r2(f.pos.yaw), gear: r2(n.wheels_up ? f.pos.gear : f.pos.flaps), wheels: r2(f.pos.gear), airbrake: r2(f.pos.brake), throttle: r2(f.stick.throttle), bay: r2(arms.doors) }, now = JSON.stringify(tries); if (now !== moved) { moved = now; lent.move(tries); lent.wheels(f.pos.gear > 0.02); }
    for (const g of flames) { const x = f.engines[g.userData.i], hot = x.e.kind === 'rocket' || x.e.kind === 'ramjet' ? x.run * (x.thrust > 1 ? 1 : 0) : x.wet; g.visible = hot > 0.03; g.userData.m.opacity = Math.min(1, hot * 1.2); g.scale.setScalar(0.35 + 0.65 * hot); g.scale.x = g.scale.y = 0.96 + 0.04 * Math.sin(last / 21); }
    turning.turn(i => (f.crashed ? 0 : f.engines[i]?.run ?? 0), still ? 0 : dt); eyes(dt); craft.updateMatrixWorld(true); lent.placed(); if (scrap) tumble(still ? 0 : dt); if (arms.last !== used) { used = arms.last; hang(); } shots.draw(arms, f, still ? 0 : dt, H * renderer.getPixelRatio() / (2 * Math.tan(close2.fov * Math.PI / 360)), close2.position); if (view === 'cockpit') { cockpit.show(f, paused ? 0 : dt, last); if (over2) { if (drag) point(null); else tag.textContent = cockpit.named(over2, f); } } else if (over2) point(null); land.follow(f.p[0], f.p[1], f.height); targets.draw(f, arms.armed); if (frames++ % 2 === 0) { const off = [...flames, shots.group], hidden = off.map(g => g.visible); off.forEach(g => { g.visible = false; }); land.shadow(scene, size, f.above); off.forEach((g, i) => { g.visible = hidden[i]; }); }
    renderer.setScissorTest(false); renderer.setViewport(0, 0, W, H); renderer.autoClear = false; renderer.clear(); renderer.render(land.scene, wide); renderer.clearDepth(); renderer.render(scene, close2); renderer.autoClear = true;
    if (arms.armed && last > looked) { looked = last + 120; fall = arms.lands()?.p || null; }
    hud.draw(f, { at, arms: arms.armed ? arms : null, fall: fall && spot(fall), aims: arms.armed && view !== 'flyby' ? range.all.filter(t => !t.hit).map(t => spot(t.p)) : [], quiet: view === 'cockpit' && cockpit.full, lines: view !== 'flyby', mouse, hint: paused ? 'Paused. P goes on.' : !flown && where === 'runway' && f.onGround ? f.stick.throttle < 0.5 ? 'Hold Shift for full throttle' : f.speed > n.expected.stall * f.heavier * 1.1 ? 'Now pull back: hold S' : '' : arms.armed && arms.last < 0 && !f.onGround && f.above > 60 && f.time < tell + 9 ? 'The small squares are targets. Space fires or drops, Tab takes the next weapon' : '' });
  }
  function frame(t) {
    if (gone) return; raf = requestAnimationFrame(frame); const dt = Math.min(0.1, last ? (t - last) / 1000 : 0.016); last = t; if (dt <= 0) return;
    if (!paused && !f.crashed) { hands(dt); f.run(dt); f.nose = out(f.q, [1, 0, 0]); if (!f.onGround) f.mostG = Math.max(f.mostG, f.g); if (!f.onGround && f.above > 60) { if (!flown) { flown = true; tell = f.time; $('.fl-keys').hidden = true; } } if (f.crashed) over(); }
    if (!paused) arms.run(dt);
    draw(dt);
  }
  function over() { const c = $('.fl-end'); c.innerHTML = `<h3>${esc(f.torn ? f.torn.why : f.crashed)}</h3><p>${f.torn ? 'Then it hit the ground: ' : ''}${Math.round(f.speed * 3.6)} km/h, coming down at ${Math.max(0, f.v[2]).toFixed(0)} m/s.</p><div class="fl-row"><button type="button" class="primary" data-do="again">Try again</button><button type="button" data-do="back">Back to plane</button></div>`; c.hidden = false; c.querySelector('button').focus(); }

  // ---- the same plane through set manoeuvres, next to the app's numbers
  async function check() {
    const c = $('.fl-check'), list = measures(n), id = ++told; damage(false); c.hidden = false; const was = paused; paused = true;
    c.innerHTML = `<h3>How it really flies</h3><p>Every line is flown here in a second, with half its fuel, next to what the builder's numbers say.</p><table><thead><tr><th></th><th>Flown</th><th>Builder</th></tr></thead><tbody>${list.map(m => `<tr><td>${esc(m.name)}</td><td data-m="${m.id}">…</td><td>${show(m, m.app)}</td></tr>`).join('')}</tbody></table><div class="fl-row" style="margin-top:12px"><button type="button" data-do="nocheck">Close</button></div>`;
    for (const m of list) { await new Promise(r => setTimeout(r, 15)); if (gone || id !== told) return; let v = 0; try { v = m.fly(); } catch { v = 0; } const td = c.querySelector(`[data-m="${m.id}"]`); td.textContent = v > 0 ? show(m, v) : 'no'; const off = m.app > 0 ? Math.abs(v / m.app - 1) : 0; if (!m.rough) td.className = off < 0.05 ? 'near' : off > 0.12 ? 'off' : ''; }
    paused = was;
  }
  const show = (m, v) => `${v >= 100 ? Math.round(v).toLocaleString('en-US') : v.toFixed(1)} ${m.unit}`;

  begin(start); if (missing.size) damage(true); shape(); raf = requestAnimationFrame(frame); if (import.meta.url.includes('localhost') || location.hostname === '127.0.0.1') window.openplaneFlight = { f, arms, range, shots, cockpit, flames, root, begin, setView, held, step: (s, d = 1) => { for (let t = s; t > 1e-6; t -= 0.05) { f.run(Math.min(t, 0.05)); f.nose = out(f.q, [1, 0, 0]); arms.run(Math.min(t, 0.05)); } draw(d, false); }, pause: v => { paused = v; } };
  return () => {
    gone = true; cancelAnimationFrame(raf); window.removeEventListener('blur', blur); area.removeEventListener('pointerdown', pd); area.removeEventListener('pointermove', pm); area.removeEventListener('pointerup', pu); area.removeEventListener('wheel', wheel); area.removeEventListener('contextmenu', menu); delete window.openplaneFlight;
    sweep(); shots.dispose(); targets.dispose(); cockpit.back(); area.style.cursor = ''; turning.back(); for (const g of flames) { root.remove(g); g.userData.m.map.dispose(); g.userData.m.dispose(); g.children.forEach(p => p.geometry.dispose()); } land.dispose(); lent.back();
  };
}
