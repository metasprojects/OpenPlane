// The wind tunnel: smoke that shows how the air goes round the plane, and colours for push, drag, heat, radar and weight. The numbers are the builder's own
// (POST /api/tunnel); how the air flows is worked out here (air.js, in worker.js).
import * as T from 'three';
import { api } from '../api.js';
import { html, modal, esc } from '../ui.js';
import { air, along } from '../flight/sim.js';

const RAD = Math.PI / 180, clamp = (v, a, b) => Math.max(a, Math.min(b, v)), num = (v, d = 0) => (Number.isFinite(v) ? v.toLocaleString('en-US', { minimumFractionDigits: d, maximumFractionDigits: d }) : '–');
const MODES = [['smoke', 'Smoke'], ['push', 'Push and pull'], ['drag', 'Drag'], ['heat', 'Heat'], ['radar', 'Radar'], ['weight', 'Weight']];
const RAKES = [['across', 'Across the wing'], ['middle', 'Down the middle'], ['round', 'All round']], HEIGHTS = [[0, 'Near the ground'], [5000, '5 km up'], [11000, '11 km up']];
// Ramps on a dark ground: one colour from dark to light for "how much", two with grey between for "which way".
const mix = (a, b, t) => a.map((v, i) => v + (b[i] - v) * t), hex = s => { const c = new T.Color(s); return [c.r, c.g, c.b]; }, ramp = stops => { const s = stops.map(hex); return t => { const x = clamp(t, 0, 1) * (s.length - 1), i = Math.min(s.length - 2, Math.floor(x)); return mix(s[i], s[i + 1], x - i); }; };
const PULL = ramp(['#2f7fe6', '#5f93d6', '#8a8d92', '#d9785a', '#f04a2c']), HOT = ramp(['#26282c', '#5a2a1c', '#a8401a', '#e8791f', '#ffc04d', '#fff3c9']), LIT = ramp(['#24272b', '#4a2b28', '#8d3227', '#e0402b', '#ff8d6e', '#ffe6dc']);
const css = f => `linear-gradient(90deg, ${[0, 0.2, 0.4, 0.5, 0.6, 0.8, 1].map(t => { const c = new T.Color(...f(t)); return `#${c.getHexString()} ${t * 100}%`; }).join(', ')})`;
const floats = (b, K = Float32Array) => { const s = atob(b), a = new Uint8Array(s.length); for (let i = 0; i < s.length; i++) a[i] = s.charCodeAt(i); return new K(a.buffer); };

const SMOKE_V = `attribute vec3 way; attribute vec4 info; attribute float seed, left; uniform float time, wide, loose; varying float across, tau, gone, sd; varying float fade;
float n1(float x) { return sin(x) * 0.6 + sin(x * 2.31 + 1.7) * 0.3 + sin(x * 4.7 + 0.4) * 0.15; }
void main() {
  across = info.x; tau = info.y; sd = seed; gone = info.w < 0.0 ? 0.0 : loose * smoothstep(0.3, 7.0, info.w);
  vec3 p = position; float w = tau * 1.1 - time * 9.0; p += gone * 0.6 * vec3(n1(w * 0.9 + seed * 7.0), n1(w * 1.1 + seed * 11.0 + 2.0), 0.5 * n1(w * 0.7 + seed * 5.0 + 4.0));
  vec4 v = modelViewMatrix * vec4(p, 1.0); vec3 t = normalize((modelViewMatrix * vec4(way, 0.0)).xyz), s = normalize(cross(normalize(v.xyz), t)); float k = wide * (1.0 + 5.0 * gone) / sqrt(max(0.35, info.z)); v.xyz += s * across * k; fade = smoothstep(0.0, 5.0, left) / (1.0 + 2.6 * gone); gl_Position = projectionMatrix * v;
}`;
const SMOKE_F = `uniform float time, part; varying float across, tau, gone, sd, fade; float h(float n) { return fract(sin(n) * 43758.5453); } float n(float x) { float i = floor(x), f = fract(x); f = f * f * (3.0 - 2.0 * f); return mix(h(i), h(i + 1.0), f); }
void main() { float x = (tau - time * 9.0) * 0.55 + sd * 91.7, puff = 0.45 + 0.75 * (0.6 * n(x) + 0.4 * n(x * 2.7 + 9.0)), e = 1.0 - across * across, a = e * e * puff * fade * part * smoothstep(0.0, 1.2, tau); gl_FragColor = vec4(vec3(0.92, 0.95, 0.98), a * 0.62); }`;

/** @param o.viewport the builder's 3D view; o.body what /api/tunnel wants; o.name; o.speed where it starts (m/s) */
export async function windTunnel({ viewport, body, name }) {
  const d = await api.post('/api/tunnel', body); let end = () => {};
  await modal(close => { const el = html(`<div class="fl wt" tabindex="0" autofocus></div>`); queueMicrotask(() => { end = run(el, d, viewport, body, name, close); }); return el; }, { className: 'fl-dialog', label: `${name} in the wind tunnel`, leave: close => close() });
  end();
}

function run(el, d, viewport, body, name, close) {
  const n = d.flight, seg = (list, at, key) => list.map(([id, t]) => `<button type="button" data-${key}="${id}" aria-pressed="${id === at}">${t}</button>`).join('');
  el.innerHTML = `<div class="fl-bar"><button type="button" data-do="back">‹ Back to plane</button><b>${esc(name)}</b><span class="fl-seg" role="group" aria-label="What to show">${seg(MODES, 'smoke', 'mode')}</span><span class="fl-sp"></span></div>
    <div class="fl-card wt-left"><label>Speed <output data-o="speed"></output><input type="range" data-in="speed" min="150" max="${Math.round(Math.max(1200, (n?.expected.top || 300) * 3.6 * 1.15) / 50) * 50}" step="10"></label>
      <div class="fl-seg wt-small" role="group" aria-label="Height">${seg(HEIGHTS, 0, 'height')}</div>
      <label>Nose up <output data-o="alpha"></output><input type="range" data-in="alpha" min="-8" max="35" step="0.5"></label>
      <label>Wind from the right <output data-o="beta"></output><input type="range" data-in="beta" min="-20" max="20" step="1"></label>
      <button type="button" data-do="level" ${n ? '' : 'hidden'}>Set for level flight</button>
      <div class="wt-smoke"><div class="fl-seg wt-small" role="group" aria-label="Where the smoke comes from">${seg(RAKES, 'across', 'rake')}</div><label><span data-o="movename">Smoke higher or lower</span><input type="range" data-in="move" min="-1" max="1" step="0.02" value="0.12"></label></div>
      <div class="wt-radar" hidden><label>Radar stands <output data-o="az"></output><input type="range" data-in="az" min="0" max="180" step="5" value="0"></label><label>Above or below <output data-o="el"></output><input type="range" data-in="el" min="-45" max="45" step="5" value="0"></label></div></div>
    <div class="fl-card wt-right"></div><div class="wt-legend" hidden></div><div class="wt-wait">Working out the air…</div>`;
  const $ = s => el.querySelector(s), lent = viewport.lend(el), { renderer, root } = lent, scene = new T.Scene(), cam = new T.PerspectiveCamera(32, 1, 0.1, 600), stand = new T.Group(), own = new T.Group();
  // The plane's own axes are left-handed (as in the game): x is turned round for the picture.
  own.scale.set(-1, 1, 1); stand.add(root, own); scene.add(stand); scene.background = new T.Color('#15181c'); scene.environment = lent.light; scene.environmentIntensity = 0.75;
  const key = new T.DirectionalLight(0xfff4e6, 2.1), rim = new T.DirectionalLight(0x9fc4ff, 1.1); key.position.set(6, 10, 5); rim.position.set(-7, 3, -8); scene.add(key, rim); lent.wheels(false);

  const corners = floats(d.corners), partOf = floats(d.part, Int32Array), at = { mode: 'smoke', rake: 'across', height: 0, speed: 0, alpha: 0, beta: 0, move: 0.12, az: 0, el: 0 }, lo = [1e9, 1e9, 1e9], hi = [-1e9, -1e9, -1e9];
  for (let i = 0; i < corners.length; i++) { const a = i % 3; lo[a] = Math.min(lo[a], corners[i]); hi[a] = Math.max(hi[a], corners[i]); } const size = Math.max(hi[0] - lo[0], hi[2] - lo[2]), mid = lo.map((v, i) => (v + hi[i]) / 2);
  root.position.set(mid[0], -mid[1], -mid[2]); own.position.set(mid[0], -mid[1], -mid[2]);
  const wing = d.strips.filter(s => s.flat && !s.through), main = wing.length ? wing.reduce((a, b) => (Math.abs(b.outer_front[0]) > Math.abs(a.outer_front[0]) ? b : a)) : null, wingY = main ? wing.filter(s => s.wing === main.wing).reduce((t, s, i, l) => t + s.inner_front[1] / l.length, 0) : mid[1], wingZ = main ? Math.max(...wing.filter(s => s.wing === main.wing).map(s => s.inner_front[2])) : mid[2];
  let skin = null, geo = null, painted = null, balls = null, cone = null, lines = null, lift = 0, box = null, ready = false, gone = false, raf = 0, last = 0, asked = 0, W = 1, H = 1, radar = null, timer = 0, busy = false, again = false;
  const still = window.matchMedia?.('(prefers-reduced-motion: reduce)').matches, smokeMat = new T.ShaderMaterial({ vertexShader: SMOKE_V, fragmentShader: SMOKE_F, uniforms: { time: { value: 0 }, wide: { value: size * 0.0052 }, loose: { value: 0 }, part: { value: 1 } }, transparent: true, depthWrite: false, side: T.DoubleSide });
  const eye = { yaw: 0.72, pitch: 0.24, far: size * 2.35, x: 0, y: 0 };

  // ---- the numbers at this speed
  const here = () => { const a = air(at.height), V = at.speed / 3.6, q = 0.5 * a.rho * V * V; return { ...a, V, q, mach: V / a.a }; };
  const forces = () => {
    if (!n) return null; const h = here(), a = at.alpha * RAD, cl = along(n.lift, a), skinD = along(n.skin_drag, h.mach), slow = n.skin_drag[0][1], Q = h.q * n.area, give = (n.most_lift - n.lift_at_zero) / n.lift_slope;
    return { h, cl, lift: Q * cl, rub: Q * slow, shock: Q * Math.max(0, skinD - slow), ofLift: Q * n.drag_of_lift * cl * cl, torn: Q * along(n.stall_drag, a), give, loose: Math.max(0, a - give) };
  };
  const level = () => { const h = here(), need = d.gross_kg * 9.81 / (h.q * n.area); let best = 0, off = 1e9; for (let a = -8; a <= 35; a += 0.25) { const e = Math.abs(along(n.lift, a * RAD) - need); if (e < off - 1e-6) { off = e; best = a; } } return { alpha: best, holds: off < 0.05 * need + 0.01 }; };
  /** Where the wind blows to, in the plane's own axes. */
  const wind = () => { const a = at.alpha * RAD, b = at.beta * RAD; return [-Math.sin(b), Math.sin(a) * Math.cos(b), -Math.cos(a) * Math.cos(b)]; };

  // ---- the worker
  const worker = new Worker(new URL('./worker.js', import.meta.url), { type: 'module' }), many = (navigator.hardwareConcurrency || 4) >= 8 && (navigator.deviceMemory || 8) >= 8;
  worker.onmessage = e => { const m = e.data; if (gone) return;
    if (m.what === 'skin') { skin = m; geo = new T.BufferGeometry(); geo.setAttribute('position', new T.BufferAttribute(m.at, 3)); geo.setAttribute('normal', new T.BufferAttribute(m.normal, 3)); geo.setAttribute('color', new T.BufferAttribute(new Float32Array(m.at.length).fill(0.5), 3)); painted = new T.Mesh(geo, new T.MeshStandardMaterial({ vertexColors: true, roughness: 0.75, metalness: 0, side: T.DoubleSide, envMapIntensity: 0.55 })); painted.visible = false; own.add(painted); show(); }
    else if (m.what === 'room') { box = m; lift = m.lift; } else if (m.what === 'part') $('.wt-wait').textContent = `Working out the air… ${Math.round(m.done * 100)} %`;
    else if (m.what === 'ready') { ready = true; $('.wt-wait').hidden = true; ask(); }
    else if (m.what === 'look') { busy = false; if (m.id === asked) { if (m.lines) draw(m.lines); if (m.push) push(m.push); } if (again) { again = false; ask(); } }
    else if (m.what === 'failed') { $('.wt-wait').hidden = false; $('.wt-wait').textContent = 'The air round this plane couldn\'t be worked out. The colours for drag, heat, radar and weight still work.'; console.warn(m.error); } };
  worker.onerror = () => { $('.wt-wait').hidden = false; $('.wt-wait').textContent = 'The smoke can\'t start in this window. The colours for drag, heat, radar and weight still work.'; };
  worker.postMessage({ do: 'plane', corners, strips: d.strips, cells: many ? 900000 : 480000, edge: clamp(size / 36, 0.25, 0.8) });
  function ask() {
    if (!ready || (at.mode !== 'smoke' && at.mode !== 'push')) return; if (busy) { again = true; return; } busy = true; const f = forces(), w = wind(), gain = n && lift ? f.cl * n.area / lift : lift ? Math.sin(at.alpha * RAD) : 0;
    worker.postMessage({ do: 'look', id: ++asked, wind: w, beta: at.beta, mach: here().mach, gain, strips: d.strips, seeds: at.mode === 'smoke' ? seeds(w) : null, push: at.mode === 'push' });
  }
  /** Where the smoke starts: rows of nozzles ahead of the plane, set back along the wind from what they should hit. */
  function seeds(w) {
    const l = [], tall = hi[1] - lo[1], go = (x, y, z) => { let k = 1e9; for (let a = 0; a < 3; a++) { const v = [x, y, z][a], edge0 = box.o[a] + 3 * box.h, edge1 = box.o[a] + (box.n[a] - 3) * box.h; if (w[a] > 1e-6) k = Math.min(k, (v - edge0) / w[a]); if (w[a] < -1e-6) k = Math.min(k, (v - edge1) / w[a]); } if (k > 0) l.push([x - w[0] * k, y - w[1] * k, z - w[2] * k]); };
    if (at.rake === 'across') { const half = (hi[0] - lo[0]) / 2 * 1.16, y = wingY + at.move * tall * 0.9; for (let i = 0; i < 54; i++) go(mid[0] + half * (2 * i / 53 - 1), y, wingZ); }
    else if (at.rake === 'middle') { const x = mid[0] + at.move * (hi[0] - lo[0]) * 0.55; for (let i = 0; i < 34; i++) go(x + 0.02, lo[1] - 0.35 * tall + 1.7 * tall * i / 33, hi[2]); }
    else { const k = 0.55 + 0.45 * at.move; for (const [ring, many2] of [[0.35, 14], [0.8, 26], [1.3, 38]]) for (let i = 0; i < many2; i++) { const a = 2 * Math.PI * (i + 0.5) / many2; go(mid[0] + Math.cos(a) * ring * k * tall * 1.5, mid[1] + Math.sin(a) * ring * k * tall, hi[2]); } }
    return l;
  }
  function draw(list) {
    if (lines) { own.remove(lines); lines.geometry.dispose(); } const good = list.filter(l => l.length >= 18), points = good.reduce((t, l) => t + l.length / 6, 0), p = new Float32Array(points * 6), way = new Float32Array(points * 6), info = new Float32Array(points * 8), seed = new Float32Array(points * 2), left = new Float32Array(points * 2), ix = []; let k = 0;
    good.forEach((l, s) => { const m = l.length / 6; for (let i = 0; i < m; i++) { const a = Math.max(0, i - 1) * 6, b = Math.min(m - 1, i + 1) * 6, o = i * 6; for (const side of [-1, 1]) { p.set([l[o], l[o + 1], l[o + 2]], k * 3); way.set([l[b] - l[a], l[b + 1] - l[a + 1], l[b + 2] - l[a + 2]], k * 3); info.set([side, l[o + 3], l[o + 4], l[o + 5]], k * 4); seed[k] = s * 0.618 % 1; left[k] = Math.hypot(l[o] - l[m * 6 - 6], l[o + 1] - l[m * 6 - 5], l[o + 2] - l[m * 6 - 4]); k++; } if (i < m - 1) ix.push(k - 2, k - 1, k, k - 1, k + 1, k); } });
    const g = new T.BufferGeometry(); g.setAttribute('position', new T.BufferAttribute(p, 3)); g.setAttribute('way', new T.BufferAttribute(way, 3)); g.setAttribute('info', new T.BufferAttribute(info, 4)); g.setAttribute('seed', new T.BufferAttribute(seed, 1)); g.setAttribute('left', new T.BufferAttribute(left, 1)); g.setIndex(ix); lines = new T.Mesh(g, smokeMat); lines.frustumCulled = false; lines.renderOrder = 3; lines.visible = at.mode === 'smoke'; own.add(lines);
  }

  // ---- the colours
  const tint = f => { if (!geo) return; const c = geo.attributes.color; for (let i = 0; i < c.count; i++) { const v = f(i); c.array[i * 3] = v[0]; c.array[i * 3 + 1] = v[1]; c.array[i * 3 + 2] = v[2]; } c.needsUpdate = true; };
  function push(p) { if (at.mode === 'push') tint(i => PULL(0.5 + p[i] * (p[i] < 0 ? 0.42 : 0.55))); }
  const curve = (z, a) => { const l = d.area?.z; if (!l?.length) return 0; const up = l[0] < l.at(-1); let i = 0; while (i < l.length - 2 && (up ? l[i + 1] < z : l[i + 1] > z)) i++; const t = clamp((z - l[i]) / ((l[i + 1] - l[i]) || 1), 0, 1); return a[i] + (a[i + 1] - a[i]) * t; };
  function heat() {
    const h = here(), w = wind(), T0 = h.a * h.a / (1.4 * 287.05), hot = h.mach * h.mach * 0.2 * T0, exits = (n?.engines || []).filter(e => e.nozzle && !e.prop).map(e => ({ q: e.nozzle, r: Math.max(0.15, e.nozzle_radius), hot: e.wet ? 900 : e.kind === 'rocket' ? 1100 : 560 }));
    const c = i => { const x = skin.at[i * 3], y = skin.at[i * 3 + 1], z = skin.at[i * 3 + 2], into = Math.max(0, -(skin.normal[i * 3] * w[0] + skin.normal[i * 3 + 1] * w[1] + skin.normal[i * 3 + 2] * w[2])); let t = T0 - 273.15 + hot * (0.88 + 0.12 * into * into);
      for (const e of exits) { const off = Math.hypot(x - e.q[0], y - e.q[1]), before = z - e.q[2]; if (off < 2.2 * e.r && before > -1.5 * e.r && before < 9 * e.r) { const near = clamp(1.5 - off / (1.5 * e.r), 0, 1); t += near * (before < 1.1 * e.r && off < 1.25 * e.r ? e.hot : 150) * Math.exp(-Math.max(0, before) / (3.2 * e.r)); } } return t; };
    const all = new Float32Array(geo.attributes.color.count); for (let i = 0; i < all.length; i++) all[i] = c(i); const from = -60, to = Math.max(150, 1.1 * (T0 - 273.15 + hot)); tint(i => HOT((all[i] - from) / (to - from)));
    const nose = T0 - 273.15 + hot, skinT = T0 - 273.15 + 0.89 * hot; return { from, to, nose, skinT, out: T0 - 273.15, exits };
  }
  async function askRadar() {
    clearTimeout(timer); timer = setTimeout(async () => { const id = ++asked; try { const r = await api.post('/api/tunnel/radar', { ...body, azimuth: at.az, elevation: at.el }); if (gone || id !== asked || at.mode !== 'radar') return; radar = { each: floats(r.each), hot: r.hot }; paintRadar(); card(); } catch (x) { console.warn(x); } }, 160);
  }
  function paintRadar() { if (!radar || !skin) return; const area = i => { const k = i * 9, a = [corners[k + 3] - corners[k], corners[k + 4] - corners[k + 1], corners[k + 5] - corners[k + 2]], b = [corners[k + 6] - corners[k], corners[k + 7] - corners[k + 1], corners[k + 8] - corners[k + 2]]; return Math.hypot(a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]) / 2 || 1; }; const each = radar.each, val = new Float32Array(each.length); for (let i = 0; i < val.length; i++) val[i] = each[i] / area(i); 
    // Most of an echo comes from a few small spots: the whole part glows by its share of it, the spots shine on top.
    const glow = new Map(radar.hot.map(h => [h.part, 0.62 * Math.sqrt(h.share)])), names = d.parts, of = partOf;
    tint(i => { const k = skin.from[Math.floor(i / 3)], v = val[k]; return LIT(Math.max(v > 0 ? clamp((Math.log10(v) + 4.2) / 4.6, 0.03, 1) : 0, glow.get(names[of[k]]) || 0)); }); }
  function weights() {
    if (balls) return; balls = new T.Group(); const most = Math.max(...d.weights.map(w => w.kg)), m = new T.MeshStandardMaterial({ color: '#c9ccd0', roughness: 0.5, transparent: true, opacity: 0.94 }); for (const w of d.weights) { const b = new T.Mesh(new T.SphereGeometry(size * 0.052 * Math.cbrt(w.kg / most), 28, 18), m); b.position.set(...w.at); balls.add(b); }
    const pin = (q, c, r) => { const g = new T.Mesh(new T.SphereGeometry(r, 24, 16), new T.MeshBasicMaterial({ color: c, depthTest: false, transparent: true })); g.renderOrder = 6; g.position.set(...q); balls.add(g); }; pin(d.balance, '#ff4b3a', size * 0.011); if (n) pin([0, d.balance[1], d.neutral_z], '#5b9be6', size * 0.011); own.add(balls);
  }
  function shock() { if (cone) { own.remove(cone); cone.geometry.dispose(); cone = null; } const m = here().mach; if (at.mode !== 'smoke' || m <= 1.02) return; const L = size * 1.25, t = 1 / Math.sqrt(m * m - 1), g = new T.ConeGeometry(Math.min(L * t, size * 1.4), Math.min(L, size * 1.4 / t), 72, 1, true); g.translate(0, -Math.min(L, size * 1.4 / t) / 2, 0); const w = wind(); cone = new T.Mesh(g, new T.ShaderMaterial({ transparent: true, depthWrite: false, side: T.DoubleSide, vertexShader: 'varying vec3 a, b; varying float k; void main() { vec4 v = modelViewMatrix * vec4(position, 1.0); a = normalize(normalMatrix * normal); b = normalize(-v.xyz); k = uv.y; gl_Position = projectionMatrix * v; }', fragmentShader: 'varying vec3 a, b; varying float k; void main() { float f = pow(1.0 - abs(dot(normalize(a), b)), 2.5); gl_FragColor = vec4(0.62, 0.78, 1.0, (0.03 + 0.4 * f) * smoothstep(0.0, 0.35, k)); }' })); cone.quaternion.setFromUnitVectors(new T.Vector3(0, -1, 0), new T.Vector3(...w)); let nose = [0, 0, -1e9]; for (let i = 0; i < corners.length; i += 3) if (corners[i + 2] > nose[2]) nose = [corners[i], corners[i + 1], corners[i + 2]]; cone.position.set(...nose); cone.renderOrder = 4; own.add(cone); }

  // ---- words
  const rows = l => `<table>${l.map(([a, b, c = '']) => `<tr class="${c}"><td>${esc(a)}</td><td>${b}</td></tr>`).join('')}</table>`, kN = v => `${num(v / 1000, Math.abs(v) < 20000 ? 1 : 0)} kN`, share = l => { const s = l.reduce((t, x) => t + x[1], 0) || 1; return l.filter(x => x[1] > 0.004 * s).map(([a, v]) => `<li><span>${esc(a)}</span><i style="width:${(v / s * 100).toFixed(1)}%"></i><b>${Math.round(v / s * 100)} %</b></li>`).join(''); };
  function card() {
    const c = $('.wt-right'), l = $('.wt-legend'), f = forces(), h = here(); let legend = null, s = '';
    const flying = () => { const w = d.gross_kg * 9.81, by = f.lift / w; return rows([['Lift', kN(f.lift)], ['Carries', `${num(by * 100)} % of its weight`, by >= 0.97 ? 'good' : 'warn'], ['Drag', kN(f.rub + f.shock + f.ofLift + f.torn)], ['Lift for each kN of drag', num(f.lift / (f.rub + f.shock + f.ofLift + f.torn), 1)]]); };
    if (at.mode === 'smoke' || at.mode === 'push') {
      s = `<h3>${at.mode === 'smoke' ? 'The air round it' : 'Where the air pushes and pulls'}</h3>`; if (f) { s += flying(); s += f.loose > 0 ? `<p class="warn">The wing has let go: past ${num(f.give / RAD, 0)}° the smoke tears off its top, lift drops and drag shoots up.</p>` : `<p>The wing lets go at ${num(f.give / RAD, 0)}° nose up.</p>`; }
      if (h.mach > 1.02) s += `<p>Faster than sound: the air ahead of the cone hasn't noticed the plane yet.</p>`; else if (at.mode === 'smoke') s += `<p>Close lines are quick air, wide lines slow air. Behind the wing tips it rolls up.</p>`;
      if (at.mode === 'push') legend = [css(PULL), 'Pulls', 'Nothing', 'Pushes'];
    } else if (at.mode === 'drag') {
      s = '<h3>What holds it back</h3>'; if (f) { s += rows([['Drag in all', kN(f.rub + f.shock + f.ofLift + f.torn)]]) + `<ul class="wt-bars">${share([['Air rubbing on the skin', f.rub], ['Shock waves', f.shock], ['Making lift', f.ofLift], ['Torn-off air', f.torn]])}</ul>`; }
      if (d.area?.tip) s += `<p>${esc(d.area.tip)}</p>`; if (d.area?.z?.length) { s += graph(); legend = [css(t => PULL(t)), 'Thinner than smooth', 'Right', 'Too thick']; s += '<p>Red parts swell faster than a smooth shape would. Thin the body there, or move something out of the way: less shock drag near the speed of sound.</p>'; }
    } else if (at.mode === 'heat') { const t = skin ? heat() : null; s = '<h3>How hot the skin gets</h3>'; if (t) { const soft = t.nose > 400 ? ['warn', 'Too hot for titanium too. It needs steel or ceramic at the nose and edges.'] : t.nose > 150 ? ['warn', 'Aluminium gets soft here. A real one would have titanium or steel at the nose and front edges.'] : ['', 'Aluminium is fine with this.'];
        s += rows([['Air outside', `${num(t.out)} °C`], ['Skin', `${num(t.skinT)} °C`], ['Nose and front edges', `${num(t.nose)} °C`, soft[0]], ...(t.exits.length ? [['Round the nozzles, about', `${num(Math.max(...t.exits.map(e => e.hot)))} °C`]] : [])]) + `<p>${soft[1]} The game doesn't melt planes: this is for a believable one.</p>`; legend = [css(HOT), `${num(t.from)} °C`, '', `${num(t.to)} °C and more`]; }
    } else if (at.mode === 'radar') { s = '<h3>What a radar sees</h3>'; s += radar ? `<ul class="wt-bars">${share(radar.hot.map(x => [x.part.replace(/^the /, '').replace(/^./, q => q.toUpperCase()), x.share]))}</ul><p>Bright skin sends the radar's beam straight back. Lean it away, hide it behind something, or cover the engine faces.</p>` : '<p>Asking the radar…</p>'; legend = [css(LIT), 'Sends nothing back', '', 'Lights up'];
    } else if (at.mode === 'weight') { const w = [...d.weights].sort((a, b) => b.kg - a.kg), ahead = n ? (d.balance[2] - d.neutral_z) : 0; s = `<h3>What weighs where</h3>${rows([['Full weight', `${num(d.gross_kg)} kg`], ...(n ? [['Balance point', `${num(Math.abs(ahead), 2)} m ${ahead >= 0 ? 'ahead of' : 'behind'} the lift`]] : [])])}<ul class="wt-bars">${share(w.map(x => [x.name, x.kg]))}</ul><p><i class="dot" style="background:#ff4b3a"></i>balance point${n ? '<i class="dot" style="background:#5b9be6"></i>where the lift acts when the nose comes up' : ''}</p>`; }
    c.innerHTML = s; l.hidden = !legend; if (legend) l.innerHTML = `<i style="background:${legend[0]}"></i><span>${legend[1]}</span><span>${legend[2]}</span><span>${legend[3]}</span>`;
  }
  function graph() { const a = d.area, w = 296, hh = 92, z0 = Math.min(...a.z), z1 = Math.max(...a.z), top = Math.max(...a.total, ...a.ideal) * 1.08, X = z => (z1 - z) / (z1 - z0) * w, Y = v => hh - v / top * hh, line = l => a.z.map((z, i) => `${i ? 'L' : 'M'}${X(z).toFixed(1)} ${Y(l[i]).toFixed(1)}`).join(''); return `<svg class="wt-graph" viewBox="0 0 ${w} ${hh + 16}" role="img" aria-label="How thick the plane is from nose to tail, against a smooth shape"><path d="${line(a.ideal)}" class="b"/><path d="${line(a.total)}" class="a"/><text x="0" y="${hh + 13}">nose</text><text x="${w}" y="${hh + 13}" text-anchor="end">tail</text></svg><p class="wt-key"><i class="a"></i>this plane<i class="b"></i>smooth shape</p>`; }

  // ---- putting it together
  function show() {
    const m = at.mode, colours = !['smoke'].includes(m) && painted; root.visible = m === 'smoke' || !painted; if (painted) { painted.visible = !!colours; const see = m === 'weight'; painted.material.transparent = see; painted.material.opacity = see ? 0.2 : 1; painted.material.depthWrite = !see; painted.material.needsUpdate = true; }
    if (lines) lines.visible = m === 'smoke'; if (m === 'weight') weights(); if (balls) balls.visible = m === 'weight'; $('.wt-smoke').hidden = m !== 'smoke'; $('.wt-radar').hidden = m !== 'radar'; $('.wt-left').hidden = m === 'weight'; for (const x of ['alpha', 'beta']) $(`[data-in=${x}]`).closest('label').hidden = m === 'radar' || m === 'weight'; $('[data-in=speed]').closest('label').hidden = $('[data-height]').parentElement.hidden = m === 'radar' || m === 'weight'; $('[data-do=level]').hidden = !n || m === 'radar' || m === 'weight';
    if (m === 'weight') tint(() => [0.5, 0.52, 0.55]); if (m === 'drag') tint(i => { const z = skin.at[i * 3 + 2]; return d.area?.z?.length ? PULL(0.5 + clamp((curve(z, d.area.total) - curve(z, d.area.ideal)) / (0.32 * d.area.max_area_m2), -0.5, 0.5)) : [0.5, 0.52, 0.55]; }); if (m === 'push') tint(() => PULL(0.5)); if (m === 'radar') { tint(() => LIT(0)); askRadar(); }
    change();
  }
  function change() {
    const w = wind(), f = forces(), h = here(); $('[data-o=speed]').textContent = `${num(at.speed)} km/h, Mach ${num(h.mach, 2)}`; $('[data-o=alpha]').textContent = `${num(at.alpha, 1)}°`; $('[data-o=beta]').textContent = `${num(at.beta)}°`; $('[data-o=az]').textContent = at.az === 0 ? 'straight ahead' : at.az === 180 ? 'straight behind' : `${at.az}° from the nose`; $('[data-o=el]').textContent = `${at.el}°`;
    $('[data-in=speed]').value = at.speed; $('[data-in=alpha]').value = at.alpha; $('[data-o=movename]').textContent = at.rake === 'across' ? 'Smoke higher or lower' : at.rake === 'middle' ? 'Smoke left or right' : 'Ring smaller or bigger';
    stand.quaternion.setFromUnitVectors(new T.Vector3(-w[0], w[1], w[2]).normalize(), new T.Vector3(0, 0, -1)); if (at.mode === 'radar' || at.mode === 'weight') stand.quaternion.identity(); smokeMat.uniforms.loose.value = f ? clamp(f.loose / (6 * RAD), 0, 1) : 0; shock(); card(); ask();
  }
  function frame(t) {
    if (gone) return; raf = requestAnimationFrame(frame); const dt = Math.min(0.1, (t - (last || t)) / 1000); last = t; if (!still) smokeMat.uniforms.time.value += dt; const w = el.clientWidth, hh = el.clientHeight; if (w !== W || hh !== H) { W = Math.max(1, w); H = Math.max(1, hh); renderer.setSize(W, H, false); cam.aspect = W / H; cam.updateProjectionMatrix(); }
    const c = Math.cos(eye.pitch), look = new T.Vector3(0, 0, -size * 0.06), off = new T.Vector3(Math.sin(eye.yaw) * c, Math.sin(eye.pitch), Math.cos(eye.yaw) * c), side = new T.Vector3(0, 1, 0).cross(off).normalize(), up = off.clone().cross(side); look.addScaledVector(side, eye.x).addScaledVector(up, eye.y); cam.position.copy(look).addScaledVector(off, eye.far * (cam.aspect < 1.4 ? 1.4 / cam.aspect : 1)); cam.lookAt(look); renderer.setScissorTest(false); renderer.setViewport(0, 0, W, H); renderer.autoClear = true; lent.placed(); renderer.render(scene, cam);
  }
  let drag = null; const area = lent.canvas, pd = e => { drag = { x: e.clientX, y: e.clientY, pan: e.button !== 0 || e.shiftKey }; area.setPointerCapture(e.pointerId); }, pm = e => { if (!drag) return; const x = e.clientX - drag.x, y = e.clientY - drag.y; drag.x = e.clientX; drag.y = e.clientY; if (drag.pan) { eye.x -= x * eye.far * 0.0008; eye.y += y * eye.far * 0.0008; } else { eye.yaw -= x * 0.006; eye.pitch = clamp(eye.pitch + y * 0.006, -1.45, 1.45); } }, pu = () => { drag = null; }, wheel = e => { e.preventDefault(); eye.far = clamp(eye.far * Math.exp(e.deltaY * 0.0012), size * 0.35, size * 6); }, menu = e => e.preventDefault();
  area.addEventListener('pointerdown', pd); area.addEventListener('pointermove', pm); area.addEventListener('pointerup', pu); area.addEventListener('pointercancel', pu); area.addEventListener('wheel', wheel, { passive: false }); area.addEventListener('contextmenu', menu);
  el.addEventListener('input', e => { const k = e.target.dataset.in; if (!k) return; at[k] = +e.target.value; if (k === 'az' || k === 'el') { change(); askRadar(); } else change(); });
  el.addEventListener('click', e => { const b = e.target.closest('button'); if (!b) return; for (const k of ['mode', 'rake', 'height']) if (b.dataset[k] !== undefined) { at[k] = k === 'height' ? +b.dataset[k] : b.dataset[k]; for (const o of el.querySelectorAll(`[data-${k}]`)) o.setAttribute('aria-pressed', o === b); if (k === 'mode') show(); else change(); return; } if (b.dataset.do === 'back') close(); else if (b.dataset.do === 'level') { at.alpha = level().alpha; change(); } });
  el.addEventListener('keydown', e => { if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); close(); } });

  at.speed = Math.round(clamp((n?.expected.stall || 60) * 2.2 * 3.6, 250, 900) / 10) * 10; if (n) at.alpha = level().alpha; show(); raf = requestAnimationFrame(frame); if (/^(127\.0\.0\.1|localhost)$/.test(location.hostname)) window.openplaneTunnel = { at, eye, change, show, isReady: () => ready && !busy, forces, own };
  return () => {
    gone = true; cancelAnimationFrame(raf); clearTimeout(timer); worker.terminate(); delete window.openplaneTunnel; area.removeEventListener('pointerdown', pd); area.removeEventListener('pointermove', pm); area.removeEventListener('pointerup', pu); area.removeEventListener('pointercancel', pu); area.removeEventListener('wheel', wheel); area.removeEventListener('contextmenu', menu);
    root.visible = true; own.traverse(o => { o.geometry?.dispose(); if (o.material && o.material !== smokeMat) o.material.dispose(); }); smokeMat.dispose(); lent.back();
  };
}
