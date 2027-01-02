// Two planes next to each other: both at the same scale, their numbers side by side, and which one is ahead in what.
import * as T from 'three';
import { api } from '../api.js';
import { html, modal, esc } from '../ui.js';
import { written } from '../builder/numbers.js';

const clamp = (v, a, b) => Math.max(a, Math.min(b, v)), ok = v => typeof v === 'number' && Number.isFinite(v), floats = b => { const s = atob(b), a = new Uint8Array(s.length); for (let i = 0; i < s.length; i++) a[i] = s.charCodeAt(i); return new Float32Array(a.buffer); };
export const COLOURS = ['#f0834f', '#5b9be6'];
const perf = a => a.flight?.performance, hover = a => a.flight?.hover, some = v => (ok(v) && v > 0 ? v : null), kmh = v => (ok(v) && v > 0 ? v * 3.6 : null);
// name, unit, digits, which way is better ('' = neither), how to read it. A number only one of them has (a helicopter's hover) is left out.
export const ROWS = [
  ['How fast', [['Top speed', 'km/h', 0, 'up', a => kmh(perf(a)?.top_speed_ms ?? hover(a)?.top_speed_ms)], ['Top speed near the ground', 'km/h', 0, 'up', a => kmh(perf(a)?.top_speed_sea_level_ms)], ['Climb', 'm/s', 0, 'up', a => some(perf(a)?.climb_rate_ms ?? hover(a)?.vertical_climb_ms)], ['Highest it flies', 'm', 0, 'up', a => some(perf(a)?.ceiling_m ?? hover(a)?.hover_ceiling_m)]]],
  ['How it turns', [['Turn, held', '° a second', 1, 'up', a => some(perf(a)?.sustained_turn_deg_s)], ['Turn, for a moment', '° a second', 1, 'up', a => some(perf(a)?.instant_turn_deg_s)], ['Most it may pull', 'g', 1, 'up', a => some(perf(a)?.g_limit)], ['Push against its weight', '×', 2, 'up', a => some(a.flight?.thrust_to_weight)]]],
  ['Slow and landing', [['Slowest it flies', 'km/h', 0, 'down', a => (hover(a) ? null : kmh(a.flight?.slowest_ms))], ['Runway it needs', 'm', 0, 'down', a => (hover(a) ? null : some(a.flight?.runway_needed_m))]]],
  ['How far', [['Range', 'km', 0, 'up', a => some(perf(a)?.range_km)], ['Time in the air', 'min', 0, 'up', a => some(perf(a)?.endurance_min)]]],
  ['How hidden', [['Radar sees it from the front at', 'km', 0, 'down', a => some(a.signature?.front_km)], ['From the side', 'km', 0, 'down', a => some(a.signature?.side_km)], ['From behind', 'km', 0, 'down', a => some(a.signature?.rear_km)]]],
  ['Size', [['Weight, full', 't', 2, '', a => some(a.flight?.gross_mass_kg / 1000)], ['Fuel', 't', 2, '', a => some(a.flight?.fuel_mass_kg / 1000)], ['Length', 'm', 1, '', a => some(a.stats?.length_m)], ['Wingspan', 'm', 1, '', a => some(a.stats?.span_m)], ['Wing', 'm²', 1, '', a => some(a.flight?.wing_area_m2)]]],
];

/** Each row with both numbers and who is ahead (0, 1, or null when equal as shown or neither is better). */
export function sideBySide(a, b) {
  let ahead = [0, 0]; const groups = [];
  for (const [title, rows] of ROWS) { const list = []; for (const [name, unit, digits, better, read] of rows) { const v = [read(a), read(b)]; if (!ok(v[0]) || !ok(v[1])) continue; const s = v.map(x => written(x, digits)), wins = !better || s[0] === s[1] ? null : (v[0] > v[1]) === (better === 'up') ? 0 : 1; if (wins != null) ahead[wins]++; list.push({ name, unit, text: s, share: v.map(x => x / Math.max(v[0], v[1])), wins }); } if (list.length) groups.push({ title, rows: list }); }
  return { ahead, groups };
}

/** @param o { viewport, body: { spec, mesh_set }, name, planeId, analysis } */
export async function compareWindow(o) {
  const [mine, starters] = await Promise.all([api.get('/api/planes'), api.get('/api/templates')]); let end = () => {};
  await modal(close => { const el = html('<div class="fl wt cw" tabindex="0" autofocus></div>'); queueMicrotask(() => { end = run(el, o, mine.planes.filter(p => !p.error), starters.filter(t => t.id !== 'blank'), close); }); return el; }, { className: 'fl-dialog', label: `Compare ${o.name} with another plane`, leave: close => close() });
  end();
}

function run(el, o, planes, starters, close) {
  const saved = planes.find(p => p.id === o.planeId), others = planes.filter(p => p !== saved), pick = (key, src, name, more = '') => `<button type="button" class="cw-pick" data-pick="${esc(key)}"><img src="${src}" alt="" loading="lazy"><span>${esc(name)}${more ? `<small>${esc(more)}</small>` : ''}</span></button>`;
  const at = { over: false, view: 'three', name: '' }, VIEWS = { three: ['At an angle', 0.72, 0.3], top: ['From above', Math.PI, 1.5705], side: ['From the side', Math.PI / 2, 0], front: ['From the front', 0, 0] };
  el.innerHTML = `<div class="fl-bar"><button type="button" data-do="back">‹ Back to plane</button><b class="cw-names"></b><span class="cw-tools" hidden><span class="fl-seg" role="group" aria-label="How they are shown"><button type="button" data-over="0" aria-pressed="true">Side by side</button><button type="button" data-over="1" aria-pressed="false">On top of each other</button></span>
      <span class="fl-seg" role="group" aria-label="Seen from">${Object.entries(VIEWS).map(([k, v]) => `<button type="button" data-view="${k}" aria-pressed="${k === 'three'}">${v[0]}</button>`).join('')}</span></span><span class="fl-sp"></span><button type="button" data-do="other" hidden>Another plane…</button></div>
    <div class="fl-card cw-choose"><h3>Compare ${esc(o.name)} with</h3>${saved ? `<h4>The same plane</h4><div class="cw-list">${pick(`plane:${saved.id}`, `/api/planes/${saved.id}/thumb?v=${encodeURIComponent(saved.modified)}`, saved.name, 'as you last saved it')}</div>` : ''}
      ${others.length ? `<h4>Your planes</h4><div class="cw-list">${others.map(p => pick(`plane:${p.id}`, `/api/planes/${p.id}/thumb?v=${encodeURIComponent(p.modified)}`, p.name)).join('')}</div>` : ''}<h4>Starter planes</h4><div class="cw-list">${starters.map(t => pick(`starter:${t.id}`, `/api/templates/${t.id}/thumb`, t.name)).join('')}</div></div>
    <div class="fl-card wt-right cw-table" hidden></div><div class="cw-scale" hidden><i></i><span></span></div><div class="wt-wait" hidden></div>`;
  const $ = s => el.querySelector(s), lent = o.viewport.lend(el), { renderer } = lent, scene = new T.Scene(), cam = new T.OrthographicCamera(-1, 1, 1, -1, 0.1, 900), pair = [null, null], worker = new Worker(new URL('../tunnel/worker.js', import.meta.url), { type: 'module' }), waiting = [];
  scene.background = new T.Color('#15181c'); scene.environment = lent.light; scene.environmentIntensity = 0.8; const key = new T.DirectionalLight(0xfff4e6, 2), rim = new T.DirectionalLight(0x9fc4ff, 1); key.position.set(6, 10, 5); rim.position.set(-7, 3, -8); scene.add(key, rim);
  const eye = { yaw: VIEWS.three[1], pitch: VIEWS.three[2], wide: 20, x: 0, y: 0 }; let gone = false, raf = 0, W = 1, H = 1, tries = 0;
  worker.onmessage = e => { const w = waiting.shift(); if (e.data.what === 'skin') w?.done(e.data); else w?.fail(new Error(e.data.error || 'That plane couldn\'t be drawn.')); }; worker.onerror = () => { for (const w of waiting.splice(0)) w.fail(new Error('That plane couldn\'t be drawn.')); };
  const smooth = corners => new Promise((done, fail) => { waiting.push({ done, fail }); worker.postMessage({ do: 'skin', corners }); });
  const say = t => { $('.wt-wait').hidden = !t; $('.wt-wait').textContent = t || ''; };

  // The other one is a see-through glow with a clear edge when they lie on each other, so both shapes stay readable.
  const clay = c => new T.MeshStandardMaterial({ color: c, roughness: 0.72, metalness: 0, side: T.DoubleSide, envMapIntensity: 0.6 }), glow = c => new T.ShaderMaterial({ transparent: true, depthWrite: false, depthTest: false, uniforms: { c: { value: new T.Color(c) } }, vertexShader: 'varying vec3 a; void main() { a = normalize(normalMatrix * normal); gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.0); }', fragmentShader: 'uniform vec3 c; varying vec3 a; void main() { float f = 1.0 - abs(normalize(a).z); gl_FragColor = vec4(c * 1.2, 0.26 + 0.7 * f * f * f); }' });
  async function load(i, body, analysis) {
    const [d, a] = await Promise.all([api.post('/api/tunnel', body), analysis || api.post('/api/analyze', body)]), corners = floats(d.corners), lo = [1e9, 1e9, 1e9], hi = [-1e9, -1e9, -1e9]; for (let k = 0; k < corners.length; k++) { lo[k % 3] = Math.min(lo[k % 3], corners[k]); hi[k % 3] = Math.max(hi[k % 3], corners[k]); }
    const m = await smooth(corners), g = new T.BufferGeometry(); g.setAttribute('position', new T.BufferAttribute(m.at, 3)); g.setAttribute('normal', new T.BufferAttribute(m.normal, 3)); const mesh = new T.Mesh(g, clay(COLOURS[i])), group = new T.Group(); mesh.scale.set(-1, 1, 1); mesh.frustumCulled = false; group.add(mesh); return { a, lo, hi, group, mesh, plain: mesh.material, glow: glow(COLOURS[i]) };
  }
  const drop = p => { if (!p) return; scene.remove(p.group); p.mesh.geometry.dispose(); p.plain.dispose(); p.glow.dispose(); };
  const mine = load(0, o.body, o.analysis); mine.catch(() => {});
  async function choose(k) {
    const [kind, id] = [k.slice(0, k.indexOf(':')), k.slice(k.indexOf(':') + 1)], turn = ++tries; $('.cw-choose').hidden = true; say('Getting them ready…');
    try {
      const opened = await api.get(`/api/${kind === 'plane' ? 'planes' : 'templates'}/${encodeURIComponent(id)}`), name = kind === 'plane' && id === o.planeId ? `${opened.spec.name}, as saved` : opened.spec.name, b = await load(1, { spec: opened.spec, mesh_set: opened.mesh_set || '' }), a = await mine; if (gone || turn !== tries) { drop(b); return; }
      drop(pair[1]); if (!pair[0]) { pair[0] = a; scene.add(a.group); } pair[1] = b; scene.add(b.group); at.name = name; for (const s of ['.cw-tools', '.cw-table', '[data-do=other]', '.cw-scale']) $(s).hidden = false; $('.cw-names').innerHTML = `<i style="background:${COLOURS[0]}"></i>${esc(o.name)} <i style="background:${COLOURS[1]}"></i>${esc(name)}`; say(''); table(); place(true);
    } catch (e) { if (gone || turn !== tries) return; say(e.message || 'That plane couldn\'t be opened.'); $('.cw-choose').hidden = false; }
  }
  function table() {
    const t = sideBySide(pair[0].a, pair[1].a), n = t.ahead[0] + t.ahead[1], word = i => `<b style="--c:${COLOURS[i]}">${esc(i ? at.name : o.name)}</b>`;
    $('.cw-table').innerHTML = `<h3>${t.ahead[0] === t.ahead[1] ? 'Level' : `${esc(t.ahead[0] > t.ahead[1] ? o.name : at.name)} is ahead in ${Math.max(...t.ahead)} of ${n}`}</h3><table><thead><tr><th></th><th>${word(0)}</th><th>${word(1)}</th></tr></thead>${t.groups.map(g => `<tbody><tr class="g"><th colspan="3">${g.title}</th></tr>${g.rows.map(r => `<tr><td>${r.name}<small>${r.unit}</small><span class="cw-bars" aria-hidden="true">${r.share.map((s, i) => `<i style="width:${(s * 100).toFixed(1)}%;background:${COLOURS[i]}"></i>`).join('')}</span></td>${r.text.map((x, i) => `<td class="${r.wins === i ? 'best' : ''}">${x}${r.wins === i ? '<span class="sr">, better</span>' : ''}</td>`).join('')}</tr>`).join('')}</tbody>`).join('')}</table>`;
  }
  /** Side by side: next to each other, or one above the other from the side. On top of each other: noses together, on the same line. */
  function place(fit) {
    if (!pair[1]) return; const [a, b] = pair, wide = p => p.hi[0] - p.lo[0], tall = p => p.hi[1] - p.lo[1], gap = Math.max(wide(a), wide(b)) * 0.14, stack = at.view === 'side' && !at.over; let size = [0, 0, 0];
    pair.forEach((p, i) => { const mid = (p.lo[0] + p.hi[0]) / 2, sign = i ? 1 : -1, off = at.over || stack ? 0 : (sign * (wide(p) / 2 + gap / 2) - (wide(b) - wide(a)) / 2) * (at.view === 'top' ? -1 : 1), up = stack ? -sign * (tall(p) / 2 + gap / 3) : 0; p.group.position.set(off + mid, up - (p.lo[1] + p.hi[1]) / 2, -p.hi[2] + Math.max(a.hi[2] - a.lo[2], b.hi[2] - b.lo[2]) / 2); p.mesh.material = at.over && i ? p.glow : p.plain; p.mesh.renderOrder = i; });
    size = [at.over || stack ? Math.max(wide(a), wide(b)) : wide(a) + wide(b) + gap, stack ? tall(a) + tall(b) + gap : Math.max(tall(a), tall(b)), Math.max(a.hi[2] - a.lo[2], b.hi[2] - b.lo[2])];
    if (fit) { const c = Math.abs(Math.cos(eye.yaw)), s = Math.abs(Math.sin(eye.yaw)), across = size[0] * c + size[2] * s, high = size[1] * Math.cos(eye.pitch) + (size[2] * c + size[0] * s) * Math.sin(eye.pitch), free = Math.max(0.35, 1 - 380 / Math.max(1, el.clientWidth)); eye.wide = Math.max(across * 1.1 / free, high * 1.25 * el.clientWidth / Math.max(1, el.clientHeight - 90)); eye.x = eye.wide * (1 - free) / 2; eye.y = 0; }
  }
  function frame() {
    if (gone) return; raf = requestAnimationFrame(frame); const w = el.clientWidth, h = el.clientHeight; if (w !== W || h !== H) { W = Math.max(1, w); H = Math.max(1, h); renderer.setSize(W, H, false); }
    const half = eye.wide / 2, tall = half * H / W, c = Math.cos(eye.pitch), off = new T.Vector3(Math.sin(eye.yaw) * c, Math.sin(eye.pitch), Math.cos(eye.yaw) * c), side = new T.Vector3(Math.cos(eye.yaw), 0, -Math.sin(eye.yaw)), up = off.clone().cross(side), look = side.clone().multiplyScalar(eye.x).addScaledVector(up, eye.y);
    cam.left = -half; cam.right = half; cam.top = tall; cam.bottom = -tall; cam.updateProjectionMatrix(); cam.position.copy(look).addScaledVector(off, 300); cam.up.copy(up); cam.lookAt(look); renderer.setScissorTest(false); renderer.setViewport(0, 0, W, H); renderer.autoClear = true; lent.placed(); renderer.render(scene, cam);
    const step = [1, 2, 5, 10, 20, 50].find(m => m / eye.wide * W > 70) || 100; $('.cw-scale i').style.width = `${step / eye.wide * W}px`; const t = `${step} m`; if ($('.cw-scale span').textContent !== t) $('.cw-scale span').textContent = t;
  }
  let drag = null; const area = lent.canvas, pressed = (k, v) => { for (const b of el.querySelectorAll(`[data-${k}]`)) b.setAttribute('aria-pressed', b.dataset[k] === v); };
  const pd = e => { drag = { x: e.clientX, y: e.clientY, pan: e.button !== 0 || e.shiftKey }; area.setPointerCapture(e.pointerId); }, pm = e => { if (!drag) return; const x = e.clientX - drag.x, y = e.clientY - drag.y, m = eye.wide / W; drag.x = e.clientX; drag.y = e.clientY; if (drag.pan) { eye.x -= x * m; eye.y += y * m; } else { eye.yaw -= x * 0.006; eye.pitch = clamp(eye.pitch + y * 0.006, -1.5705, 1.5705); if (at.view !== 'three') { const was = at.view; at.view = 'three'; pressed('view', ''); if (was === 'side') place(false); } } }, pu = () => { drag = null; }, wheel = e => { e.preventDefault(); eye.wide = clamp(eye.wide * Math.exp(e.deltaY * 0.0012), 2, 400); }, menu = e => e.preventDefault();
  area.addEventListener('pointerdown', pd); area.addEventListener('pointermove', pm); area.addEventListener('pointerup', pu); area.addEventListener('pointercancel', pu); area.addEventListener('wheel', wheel, { passive: false }); area.addEventListener('contextmenu', menu);
  el.addEventListener('click', e => { const b = e.target.closest('button'); if (!b) return; if (b.dataset.pick) choose(b.dataset.pick); else if (b.dataset.over !== undefined) { at.over = b.dataset.over === '1'; pressed('over', b.dataset.over); place(true); } else if (b.dataset.view) { at.view = b.dataset.view; [, eye.yaw, eye.pitch] = VIEWS[at.view]; pressed('view', at.view); place(true); } else if (b.dataset.do === 'other') { $('.cw-choose').hidden = !$('.cw-choose').hidden; } else if (b.dataset.do === 'back') close(); });
  el.addEventListener('keydown', e => { if (e.key !== 'Escape') return; e.preventDefault(); e.stopPropagation(); if (pair[1] && !$('.cw-choose').hidden) $('.cw-choose').hidden = true; else close(); });
  raf = requestAnimationFrame(frame); if (/^(127\.0\.0\.1|localhost)$/.test(location.hostname)) window.openplaneCompare = { at, eye, pair, choose, isReady: () => !!pair[1] && $('.wt-wait').hidden };
  return () => { gone = true; cancelAnimationFrame(raf); worker.terminate(); delete window.openplaneCompare; pair.forEach(drop); area.removeEventListener('pointerdown', pd); area.removeEventListener('pointermove', pm); area.removeEventListener('pointerup', pu); area.removeEventListener('pointercancel', pu); area.removeEventListener('wheel', wheel); area.removeEventListener('contextmenu', menu); lent.back(); };
}
