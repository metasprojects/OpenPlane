// The room the engine stands in: light, camera, turning blades, the flame, and names with lines to the pieces.
import * as T from 'three';
import { OrbitControls } from 'three/addons/OrbitControls.js';
import { buildEngine, dropEngine, anchor } from './cutaway.js';
import { esc } from '../ui.js';

/** @param o.build and o.anchor: what draws the engine and finds its pieces; jets unless told otherwise (propcut.js for propellers) */
export function engineStage(host, { onPick, build = buildEngine, anchor: find = anchor } = {}) {
  host.classList.add('ew-view');
  const canvas = document.createElement('canvas'), names = document.createElement('div'), lines = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
  names.className = 'ew-names'; lines.setAttribute('class', 'ew-lines'); host.append(canvas, lines, names);
  const r = new T.WebGLRenderer({ canvas, antialias: true, preserveDrawingBuffer: true });
  r.toneMapping = T.ACESFilmicToneMapping; r.toneMappingExposure = 1.12; r.setPixelRatio(Math.min(2, devicePixelRatio || 1));
  const scene = new T.Scene(), room = new T.Scene(), cam = new T.PerspectiveCamera(20, 1.5, 0.02, 400);
  room.background = new T.Color(0x0b0c0e);
  for (const [x, y, z, a, b, c, i] of [[0, 6, 1, 9, 3.4, 0xffffff, 7], [-5, 2, 6, 2.4, 5, 0xdfeaff, 4.5], [6, 1.5, 5, 1.6, 5, 0xffe9d2, 3], [0, -5, 2, 10, 2, 0x9db4d8, 0.7], [0, 1, -7, 10, 1.2, 0xffffff, 2.4], [-1.5, 1.6, 8, 7, 2.6, 0xf4f7ff, 2.6], [3, -1.2, 7, 5, 0.8, 0xffffff, 1.2]]) {
    const m = new T.Mesh(new T.PlaneGeometry(a, b), new T.MeshBasicMaterial({ color: new T.Color(c).multiplyScalar(i), side: T.DoubleSide })); m.position.set(x, y, z); m.lookAt(0, 0, 0); room.add(m);
  }
  const pre = new T.PMREMGenerator(r); scene.environment = pre.fromScene(room, 0.03).texture; pre.dispose(); dropEngine(room);
  // The room's own soft light behind the engine (the flame needs something to shine on).
  { const c = document.createElement('canvas'); c.width = c.height = 512; const x = c.getContext('2d'), q = x.createRadialGradient(256, 215, 10, 256, 240, 360); q.addColorStop(0, '#26282c'); q.addColorStop(0.55, '#131416'); q.addColorStop(1, '#0a0a0b'); x.fillStyle = q; x.fillRect(0, 0, 512, 512); const t = new T.CanvasTexture(c); t.colorSpace = T.SRGBColorSpace; scene.background = t; }
  const sun = new T.DirectionalLight(0xffffff, 1.5); sun.position.set(-3, 5, 4); scene.add(sun);
  const turn = new OrbitControls(cam, canvas); turn.enableDamping = false; turn.enablePan = false; turn.addEventListener('change', () => draw());

  let engine = null, made = null, opts = {}, flame = null, spin = 0, last = 0, framed = 0, gone = false, asked = false;

  function frame(from) {
    const { length, radius } = engine.userData, wide = Math.max(0.6, cam.aspect), way = new T.Vector3(...(from || [-0.42, 0.21, 0.88])).normalize();
    const tail = flame ? length * 0.55 : 0, need = Math.max((length + tail) * 1.16 / wide, radius * 3.6), far = need / 2 / Math.tan(cam.fov * Math.PI / 360) + radius;
    turn.target.set((length + tail) / 2, 0, 0); cam.position.copy(turn.target).addScaledVector(way, far); cam.near = far / 60; cam.far = far * 8; cam.updateProjectionMatrix();
    turn.minDistance = radius * 2.2; turn.maxDistance = far * 2.5; turn.update(); framed = length + tail + radius * 10;
  }

  function makeFlame() {
    const c = document.createElement('canvas'); c.width = 512; c.height = 128; const x = c.getContext('2d'), im = x.createImageData(512, 128);
    for (let j = 0; j < 128; j++) for (let i = 0; i < 512; i++) {
      const u = i / 511, v = Math.abs(j - 63.5) / 63.5, w = 0.66 - 0.2 * u, edge = Math.exp(-((v / w) ** 4) * 1.6), fade = (1 - u) ** 1.5 * Math.min(1, u * 30 + 0.3), q = (u * 6.4) % 1, core = (0.15 + 0.11 * Math.sin(Math.PI * q)) * (1 - 0.45 * u);
      const shock = Math.exp(-((v / core) ** 2)) * (0.18 + 0.82 * Math.sin(Math.PI * q) ** 1.3) * (1 - u) ** 1.15, haze = edge * (0.55 + 0.45 * Math.min(1, v / w) ** 2) * fade, k = (j * 512 + i) * 4;
      im.data[k] = Math.min(255, haze * 150 + shock * 235); im.data[k + 1] = Math.min(255, haze * 62 + shock * 165); im.data[k + 2] = Math.min(255, haze * 78 + shock * 120); im.data[k + 3] = 255;
    }
    x.putImageData(im, 0, 0); const t = new T.CanvasTexture(c); t.colorSpace = T.SRGBColorSpace;
    const { length, radius } = engine.userData, L = length * 0.62, g = new T.Group(), m = new T.MeshBasicMaterial({ map: t, blending: T.AdditiveBlending, transparent: true, depthWrite: false, toneMapped: false, side: T.DoubleSide });
    for (const a of [0, Math.PI / 2]) { const p = new T.Mesh(new T.PlaneGeometry(L, radius * 2.1), m); p.rotation.x = a; g.add(p); }
    g.position.x = length + L / 2 - 0.01; const glow = new T.PointLight(0xff8a4a, 6 * radius, length * 1.2, 1.5); glow.position.x = -L / 2 + radius * 0.4; g.add(glow); g.userData.map = t;
    return g;
  }
  const dropFlame = () => { if (!flame) return; scene.remove(flame); flame.userData.map.dispose(); dropEngine(flame); flame = null; };

  /** @param o.look 'cut' | 'outside' | 'heat' | 'running'; o.selected: a piece; o.labels: [{id, name, text}]; o.burning */
  function show(newMade, o = {}) {
    const before = opts; made = newMade; opts = o;
    if (engine) { scene.remove(engine); dropEngine(engine); }
    dropFlame();
    engine = build(made, { look: o.look === 'running' ? 'cut' : o.look, selected: o.look === 'running' ? null : o.selected, burning: !!o.burning, whole: !!o.whole }); scene.add(engine);
    if (o.look === 'running' && o.burning) { flame = makeFlame(); scene.add(flame); }
    const now = engine.userData.length * (flame ? 1.55 : 1) + engine.userData.radius * 10;
    if (Math.abs(now / framed - 1) > 0.03 || before.side !== o.side) frame(o.side);
    if (o.look === 'running') { last = performance.now(); requestAnimationFrame(tick); } else draw();
  }

  function tick(now) {
    if (gone || opts.look !== 'running' || !engine) return;
    if (!matchMedia('(prefers-reduced-motion: reduce)').matches) {
      spin += Math.min(0.05, (now - last) / 1000) * 7 * (0.3 + 0.7 * (opts.speed ?? 1));
      engine.traverse(m => { if (m.userData.turns) m.rotation.x = spin * m.userData.turns; }); engine.userData.move?.(spin);
      if (flame) flame.scale.y = flame.scale.z = 0.97 + 0.03 * Math.sin(now / 23);
    }
    last = now; paint(); requestAnimationFrame(tick);
  }

  /** At most one picture a frame. */
  function draw() { if (asked || gone || opts.look === 'running') return; asked = true; requestAnimationFrame(() => { asked = false; paint(); }); }

  function paint() {
    const w = host.clientWidth, h = host.clientHeight; if (!engine || !w || !h || gone) return;
    const size = r.getSize(new T.Vector2()); if (size.x !== w || size.y !== h) { r.setSize(w, h, false); cam.aspect = w / h; cam.updateProjectionMatrix(); frame(opts.side); }
    r.render(scene, cam); label(w, h);
  }

  function label(w, h) {
    const list = (opts.labels || []).map(l => { const p = find(made, l.id); if (!p) return null; p.project(cam); return { ...l, px: (p.x + 1) / 2 * w, py: (1 - p.y) / 2 * h }; }).filter(Boolean).sort((a, b) => a.px - b.px);
    if (names.childElementCount !== list.length || list.some((l, i) => names.children[i].dataset.id !== l.id || names.children[i].dataset.text !== l.text))
      names.innerHTML = list.map(l => `<button type="button" tabindex="-1" data-id="${esc(l.id)}" data-text="${esc(l.text)}"><b>${esc(l.name)}</b><span>${esc(l.text)}</span></button>`).join('');
    const wide = [...names.children].map(e => e.offsetWidth + 14); let x = -1e9; const at = list.map((l, i) => (x = Math.max(l.px, x + (i ? (wide[i - 1] + wide[i]) / 2 : 0), wide[i] / 2 + 4)));
    let right = w - 4; for (let i = at.length - 1; i >= 0; i--) { at[i] = Math.min(at[i], right - wide[i] / 2); right = at[i] - wide[i] / 2; }
    lines.setAttribute('viewBox', `0 0 ${w} ${h}`); let s = '';
    list.forEach((l, i) => {
      const e = names.children[i], on = l.id === opts.selected; e.style.left = `${at[i]}px`; e.classList.toggle('on', on);
      const c = on ? '#5B9BE6' : '#8E939C'; if (l.py > 74) s += `<path d="M${at[i].toFixed(1)} 64L${l.px.toFixed(1)} ${l.py.toFixed(1)}" stroke="${c}" stroke-width="1.2" fill="none"/><circle cx="${l.px.toFixed(1)}" cy="${l.py.toFixed(1)}" r="3.2" fill="${on ? c : '#EDEBE6'}"/>`;
    });
    lines.innerHTML = s;
  }

  names.addEventListener('click', e => { const b = e.target.closest('[data-id]'); if (b) onPick?.(b.dataset.id); });
  let down = null;
  canvas.addEventListener('pointerdown', e => { down = [e.clientX, e.clientY]; });
  canvas.addEventListener('pointerup', e => {
    if (!down || Math.hypot(e.clientX - down[0], e.clientY - down[1]) > 4 || !engine) return;
    const b = canvas.getBoundingClientRect(), ray = new T.Raycaster(); ray.setFromCamera(new T.Vector2((e.clientX - b.left) / b.width * 2 - 1, 1 - (e.clientY - b.top) / b.height * 2), cam);
    for (const hit of ray.intersectObject(engine, true)) { let o = hit.object; while (o && !o.userData.part) o = o.parent; const id = o?.userData.part; if (id && (!made.sections || made.sections.some(s => s.id === id))) { onPick?.(id); return; } }
  });
  const watch = new ResizeObserver(() => { if (opts.look !== 'running') draw(); }); watch.observe(host);

  return {
    show,
    set speed(v) { opts.speed = v; },
    destroy() { gone = true; watch.disconnect(); turn.dispose(); dropFlame(); if (engine) dropEngine(engine); scene.environment?.dispose(); scene.background?.dispose(); r.dispose(); r.forceContextLoss(); },
  };
}
