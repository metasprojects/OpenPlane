// The country the flight inside the app goes over: hills, fields, water, one airfield, trees and clouds, all made here (no pictures or maps from elsewhere).
// The plane stays at the middle of the scene and the country moves, so nothing trembles far from the start. North is +z, east is -x, up is +y.
import * as T from 'three';

export const RUNWAY = { from: -150, to: 2850, half: 22.5, height: 24 };
export const SUN = new T.Vector3(-0.45, 0.75, 0.5).normalize();

// ---- where the ground is
const hash = (x, y) => { let h = Math.imul(x, 374761393) + Math.imul(y, 668265263) | 0; h = Math.imul(h ^ (h >>> 13), 1274126177); return ((h ^ (h >>> 16)) >>> 0) / 4294967296; };
function noise(x, y) { const i = Math.floor(x), j = Math.floor(y), u = x - i, v = y - j, a = u * u * (3 - 2 * u), b = v * v * (3 - 2 * v), p = hash(i, j), q = hash(i + 1, j), r = hash(i, j + 1), s = hash(i + 1, j + 1); return p + (q - p) * a + (r - p) * b + (p - q - r + s) * a * b; }
const step = (a, b, x) => { const t = Math.max(0, Math.min(1, (x - a) / (b - a))); return t * t * (3 - 2 * t); };
/** Height of the country above the sea (m), n north and e east of the runway's start; below 0 is water. */
export function heightAt(n, e) {
  const across = Math.abs(e) - 500, along = Math.max(-2600 - n, n - 5300), away = Math.max(0, Math.hypot(Math.max(0, across), Math.max(0, along)));
  if (away <= 0) return RUNWAY.height;
  const wide = noise(n / 21000 + 5.3, e / 21000 + 1.7) * 0.65 + noise(n / 9000 + 9.1, e / 9000 + 3.3) * 0.35, hills = noise(n / 2600, e / 2600) * 0.6 + noise(n / 900 + 31, e / 900 + 7) * 0.28 + noise(n / 310, e / 310 + 50) * 0.12;
  const mountains = step(0.52, 0.8, wide) * step(9000, 26000, away), ridge = 1 - Math.abs(2 * noise(n / 5200 + 2, e / 5200 + 8) - 1), sea = step(0.42, 0.28, wide) * step(4000, 9000, away);
  const h = RUNWAY.height + (hills - 0.42) * 170 * step(0, 3500, away) + mountains * (500 + 1500 * ridge * ridge + 240 * hills) - sea * 190;
  return h;
}
export const groundAt = (n, e) => ({ h: Math.max(0, heightAt(n, e)), hard: (Math.abs(e) < 520 && n > -2600 && n < 5300) });

// ---- its colours
function fields() {
  const S = 1024, c = document.createElement('canvas'); c.width = c.height = S; const x = c.getContext('2d'); let k = 7; const r = () => hash(k++, 91);
  const greens = ['#59683f', '#65734a', '#4f603b', '#6e7550', '#5c6a42', '#7f7852', '#8b8058', '#6e6248', '#4a5a38', '#616f48', '#747a55', '#55663f', '#5f5744'];
  const split = (a, b, w, h, deep) => {
    if (deep > 0 && (w > 110 || h > 110 || (Math.max(w, h) > 46 && r() < 0.8))) { const f = 0.36 + 0.28 * r(); if (w > h) { split(a, b, w * f, h, deep - 1); split(a + w * f, b, w * (1 - f), h, deep - 1); } else { split(a, b, w, h * f, deep - 1); split(a, b + h * f, w, h * (1 - f), deep - 1); } return; }
    x.fillStyle = greens[Math.floor(r() * greens.length)]; x.fillRect(a, b, w + 1, h + 1);
    if (r() < 0.45) { x.strokeStyle = 'rgba(40,46,24,.13)'; x.lineWidth = 1; const up = r() < 0.5; for (let i = 3; i < (up ? w : h); i += 5) { x.beginPath(); if (up) { x.moveTo(a + i, b); x.lineTo(a + i, b + h); } else { x.moveTo(a, b + i); x.lineTo(a + w, b + i); } x.stroke(); } }
    x.strokeStyle = r() < 0.75 ? '#36432a' : '#6f6850'; x.lineWidth = 0.8 + r() * 1.5; x.strokeRect(a, b, w, h);
    if (r() < 0.2) { x.fillStyle = '#2c3a22'; for (let i = 0; i < 150; i++) { const t = r() * r(); x.globalAlpha = 0.55; x.beginPath(); x.arc(a + w * (r() < 0.5 ? t : 1 - t * 0.6) , b + h * r(), 0.8 + 1.6 * r(), 0, 7); x.fill(); } x.globalAlpha = 1; }
  };
  split(0, 0, S, S, 11); x.strokeStyle = '#a7a08c'; x.lineWidth = 2.4; x.beginPath(); x.moveTo(0, 318); x.bezierCurveTo(300, 250, 640, 420, S, 318); x.moveTo(610, 0); x.bezierCurveTo(560, 330, 720, 640, 610, S); x.stroke();
  const t = new T.CanvasTexture(c); t.colorSpace = T.SRGBColorSpace; t.wrapS = t.wrapT = T.RepeatWrapping; t.anisotropy = 8; return t;
}
function speckle() {
  const S = 256, d = new Uint8Array(S * S * 4);
  for (let j = 0; j < S; j++) for (let i = 0; i < S; i++) { let v = 0, a = 0.5; for (let f = 8; f <= 128; f *= 2) { const u = i / S * f, w = j / S * f, p = Math.floor(u), q = Math.floor(w), s = u - p, t = w - q, g = (m, o) => hash((p + m) % f + f * 7, (q + o) % f); const A = s * s * (3 - 2 * s), B = t * t * (3 - 2 * t); v += a * ((g(0, 0) * (1 - A) + g(1, 0) * A) * (1 - B) + (g(0, 1) * (1 - A) + g(1, 1) * A) * B); a *= 0.55; } const k = (j * S + i) * 4; d[k] = d[k + 1] = d[k + 2] = Math.max(0, Math.min(255, v * 235)); d[k + 3] = 255; }
  const t = new T.DataTexture(d, S, S); t.wrapS = t.wrapT = T.RepeatWrapping; t.magFilter = T.LinearFilter; t.minFilter = T.LinearMipmapLinearFilter; t.generateMipmaps = true; t.anisotropy = 8; t.needsUpdate = true; return t;
}
const HAZE = 'vec3 haze(vec3 dir) { float up = max(dir.y, 0.0); vec3 c = mix(vec3(0.68, 0.76, 0.84), mix(vec3(0.20, 0.38, 0.68), vec3(0.03, 0.07, 0.2), uHigh), pow(smoothstep(0.0, 0.75, up), 0.62)); float s = max(dot(dir, uSun), 0.0); return c + vec3(1.0, 0.86, 0.62) * (pow(s, 7.0) * 0.16 + pow(s, 90.0) * 0.3); }';

const GROUND_V = `varying vec3 vAt; varying vec3 vSee; varying vec3 vN; uniform vec2 uMid; void main() { vec4 w = modelMatrix * vec4(position, 1.0); vSee = w.xyz - cameraPosition; vAt = vec3(-position.x + uMid.y, position.y, position.z + uMid.x); vN = normal; gl_Position = projectionMatrix * viewMatrix * w; }`;
const GROUND_F = `varying vec3 vAt; varying vec3 vSee; varying vec3 vN; uniform sampler2D uFields, uSpeck; uniform vec3 uSun; uniform float uHigh, uNear;
${HAZE}
float box(vec2 p, vec2 lo, vec2 hi, vec2 w) { vec2 a = smoothstep(lo - w, lo + w, p) * (1.0 - smoothstep(hi - w, hi + w, p)); return a.x * a.y; }
void main() {
  vec2 p = vAt.xz; float far = length(vSee), h = vAt.y; vec3 n = normalize(vN), see = vSee / far;
  float big = texture2D(uSpeck, p / 7300.0).r, mid = texture2D(uSpeck, p / 610.0 + 0.3).r, fine = texture2D(uSpeck, p / 43.0).r;
  vec3 c = texture2D(uFields, p / 5120.0).rgb * (0.62 + 0.5 * big) * (0.86 + 0.3 * mid);
  vec3 wood = vec3(0.036, 0.062, 0.022) * (0.6 + 1.1 * mid), rock = vec3(0.24, 0.225, 0.2) * (0.55 + 0.8 * mid), snow = vec3(0.86, 0.89, 0.93);
  float steep = 1.0 - n.y, wild = smoothstep(120.0, 260.0, h + 160.0 * (mid - 0.5)), airfield = box(p, vec2(-470.0, -500.0), vec2(470.0, 3200.0), vec2(26.0));
  c = mix(c, wood, clamp(max(wild, smoothstep(0.03, 0.08, steep + 0.05 * (mid - 0.5))) + smoothstep(0.54, 0.6, big + 0.28 * (mid - 0.5)), 0.0, 1.0) * (1.0 - airfield));
  c = mix(c, rock, max(smoothstep(0.16, 0.34, steep), smoothstep(900.0, 1300.0, h + 500.0 * (mid - 0.5))));
  c = mix(c, snow, smoothstep(1350.0, 1650.0, h + 420.0 * (mid - 0.5)) * (1.0 - smoothstep(0.3, 0.5, steep)));
  c = mix(c, vec3(0.088, 0.112, 0.05) * (0.8 + 0.4 * mid), airfield * 0.92); c *= mix(1.0, 0.72 + 0.56 * fine, exp(-far / 900.0));
  if (uNear > 0.5) {
    vec2 w = max(fwidth(p), vec2(0.02)); float wear = 0.8 + 0.4 * fine;
    vec3 tar = vec3(0.075, 0.078, 0.082) * wear, paint = vec3(0.72); float along = p.y - (${RUNWAY.from.toFixed(1)}), len = ${(RUNWAY.to - RUNWAY.from).toFixed(1)}, end = min(along, len - along), ax = abs(p.x);
    float strip = box(p, vec2(-24.5, ${RUNWAY.from.toFixed(1)} - 60.0), vec2(24.5, ${RUNWAY.to.toFixed(1)} + 60.0), w), taxi = max(box(p, vec2(150.0, -100.0), vec2(168.0, 2800.0), w), max(box(p, vec2(20.0, -100.0), vec2(168.0, -78.0), w), max(box(p, vec2(20.0, 1340.0), vec2(168.0, 1360.0), w), box(p, vec2(20.0, 2778.0), vec2(168.0, 2800.0), w))));
    float apron = box(p, vec2(166.0, 80.0), vec2(330.0, 620.0), w); c = mix(c, vec3(0.26, 0.255, 0.245) * wear, apron); c = mix(c, tar * 1.5, max(taxi, strip));
    float line = 0.0; line = max(line, box(vec2(mod(p.y, 50.0), p.x), vec2(0.0, -0.45), vec2(30.0, 0.45), w.yx) * step(90.0, end)); line = max(line, box(vec2(ax, along), vec2(21.4, 0.0), vec2(22.3, len), w));
    float bar = box(vec2(mod(ax - 1.8, 3.6), end), vec2(0.9, 8.0), vec2(2.7, 38.0), w) * step(1.8, ax) * step(ax, 19.8); line = max(line, bar);
    line = max(line, box(vec2(ax, end), vec2(6.0, 300.0), vec2(12.0, 345.0), w)); line = max(line, box(vec2(ax, end), vec2(6.0, 150.0), vec2(9.0, 172.0), w));
    c = mix(c, paint * (0.75 + 0.3 * fine), line * strip * 0.92); c = mix(c, vec3(0.03), strip * smoothstep(7.0, 2.0, abs(ax - 4.2)) * smoothstep(150.0, 330.0, end) * smoothstep(820.0, 420.0, end) * 0.55);
    c = mix(c, vec3(0.62, 0.47, 0.05), taxi * (1.0 - strip) * (1.0 - smoothstep(0.12, 0.12 + w.x, abs(p.x - 159.0))));
  }
  float sun = max(dot(n, uSun), 0.0); vec3 lit = c * (vec3(1.0, 0.95, 0.86) * sun * 2.0 + vec3(0.42, 0.52, 0.68) * (0.55 + 0.45 * n.y));
  if (h < 0.6) { vec2 q = p / 170.0; vec3 wave = normalize(vec3((texture2D(uSpeck, q).r - 0.5) * 0.12, 1.0, (texture2D(uSpeck, q * 1.7 + 0.4).r - 0.5) * 0.12)), r = reflect(see, wave); r.y = abs(r.y); float f = 0.03 + 0.97 * pow(1.0 - max(dot(-see, wave), 0.0), 5.0); lit = mix(vec3(0.012, 0.045, 0.06), haze(r), f) + vec3(1.0, 0.9, 0.7) * pow(max(dot(r, uSun), 0.0), 260.0) * 2.0; lit = mix(lit, vec3(0.42, 0.38, 0.28), smoothstep(-2.5, 0.6, h) * 0.5); }
  float thick = 1.0 - exp(-far / mix(42000.0, 90000.0, uHigh)); gl_FragColor = vec4(mix(lit, haze(normalize(vec3(see.x, 0.02, see.z))), thick * thick * 0.4 + thick * 0.6), 1.0);
  #include <colorspace_fragment>
}`;

const SIDE = 128;
/** One square of ground, finer near the plane; it follows in whole steps so the hills stay still. */
function sheet(size, uniforms, near) {
  const g = new T.PlaneGeometry(1, 1, SIDE, SIDE), m = new T.Mesh(g, new T.ShaderMaterial({ side: T.BackSide, vertexShader: GROUND_V, fragmentShader: GROUND_F, uniforms: { ...uniforms, uMid: { value: new T.Vector2() }, uNear: { value: near ? 1 : 0 } } })), cell = size / SIDE, pos = g.attributes.position, nor = g.attributes.normal;
  m.frustumCulled = false; const H = new Float32Array((SIDE + 3) * (SIDE + 3)); let at = null;
  m.userData.follow = (n, e) => {
    const cn = Math.round(n / cell) * cell, ce = Math.round(e / cell) * cell; m.position.x = e - ce; m.position.z = cn - n;
    if (at && at[0] === cn && at[1] === ce) return; at = [cn, ce]; m.material.uniforms.uMid.value.set(cn, ce);
    const W = SIDE + 3; for (let j = 0; j < W; j++) for (let i = 0; i < W; i++) H[j * W + i] = heightAt(cn + (j - 1 - SIDE / 2) * cell, ce + (i - 1 - SIDE / 2) * cell);
    for (let j = 0; j <= SIDE; j++) for (let i = 0; i <= SIDE; i++) {
      const k = j * (SIDE + 1) + i, o = (j + 1) * W + i + 1, edge = near && (i === 0 || j === 0 || i === SIDE || j === SIDE) ? 60 : 0, x = (i - SIDE / 2) * cell, z = (j - SIDE / 2) * cell;
      // The coarse sheet dips under the fine one.
      const under = !near && Math.abs(x) < NEAR / 2 - cell && Math.abs(z) < NEAR / 2 - cell ? 90 : 0, dx = (H[o + 1] - H[o - 1]) / (2 * cell), dz = (H[o + W] - H[o - W]) / (2 * cell), l = Math.hypot(dx, 1, dz);
      pos.setXYZ(k, -x, Math.max(-1, H[o]) - edge - under, z); nor.setXYZ(k, H[o] < 0 ? 0 : dx / l, H[o] < 0 ? 1 : 1 / l, H[o] < 0 ? 0 : -dz / l);
    }
    pos.needsUpdate = nor.needsUpdate = true;
  };
  return m;
}
const NEAR = 7680, FAR = 122880;

export function makeLand(renderer) {
  const scene = new T.Scene(), uniforms = { uFields: { value: fields() }, uSpeck: { value: speckle() }, uSun: { value: SUN }, uHigh: { value: 0 } }, move = new T.Group(); scene.add(move);
  const sky = new T.Mesh(new T.SphereGeometry(1000, 48, 24), new T.ShaderMaterial({ side: T.BackSide, depthWrite: false, depthTest: false, uniforms,
    vertexShader: 'varying vec3 d; void main() { d = position; gl_Position = projectionMatrix * mat4(mat3(viewMatrix)) * vec4(position, 1.0); }',
    fragmentShader: `varying vec3 d; uniform vec3 uSun; uniform float uHigh; ${HAZE} void main() { vec3 n = normalize(d); vec3 c = haze(vec3(n.x, max(n.y, 0.02), n.z)); c += vec3(1.0, 0.93, 0.8) * smoothstep(0.99985, 0.99995, dot(n, uSun)) * 14.0; gl_FragColor = vec4(c, 1.0);\n #include <colorspace_fragment>\n }` }));
  sky.frustumCulled = false; sky.renderOrder = -10; scene.add(sky);
  const far = sheet(FAR, uniforms, false), near = sheet(NEAR, uniforms, true); near.renderOrder = -1; far.renderOrder = -2; move.add(far, near);
  const sun = new T.DirectionalLight(0xfff1dc, 2.6); sun.position.copy(SUN).multiplyScalar(100); scene.add(sun, new T.HemisphereLight(0xbcd0ea, 0x5b5a44, 1.3));

  // ---- the airfield's houses
  const field = new T.Group(), wall = new T.MeshLambertMaterial({ color: 0xb9bcbd }), roof = new T.MeshLambertMaterial({ color: 0x6b7a80, side: T.DoubleSide }), dark = new T.MeshLambertMaterial({ color: 0x33383c }), glass = new T.MeshLambertMaterial({ color: 0x27404d }), brick = new T.MeshLambertMaterial({ color: 0x9a6a54 });
  const put = (g, m, n, e, h, turn = 0) => { const o = new T.Mesh(g, m); o.position.set(-e, RUNWAY.height + h, n); o.rotation.y = turn; field.add(o); return o; };
  for (let i = 0; i < 4; i++) { const n = 140 + i * 125; put(new T.BoxGeometry(58, 11, 66), wall, n, 365, 5.5); put(new T.CylinderGeometry(60, 60, 59, 16, 1, true, Math.PI / 2 - 0.586, 1.172), roof, n, 365, -39).rotation.set(0, 0, Math.PI / 2); put(new T.BoxGeometry(0.6, 9.5, 52), dark, n, 335.8, 4.75); }
  put(new T.BoxGeometry(14, 26, 14), wall, 700, 300, 13); put(new T.CylinderGeometry(10.5, 8.5, 6, 8), glass, 700, 300, 29); put(new T.CylinderGeometry(11.5, 11.5, 1, 8), dark, 700, 300, 32.5); put(new T.BoxGeometry(22, 9, 62), brick, 770, 312, 4.5); for (let i = 0; i < 3; i++) put(new T.CylinderGeometry(9, 9, 10, 20), wall, 860 + i * 26, 330, 5);
  move.add(field);

  // ---- trees, so that speed can be felt low down
  const TREES = 2600, CELL = 74, tree = new T.InstancedMesh(new T.ConeGeometry(4.2, 13, 6).translate(0, 6.5, 0), new T.MeshLambertMaterial({ color: 0x33452a }), TREES), M = new T.Matrix4(), Q = new T.Quaternion(), V = new T.Vector3(), K = new T.Vector3(); tree.frustumCulled = false; move.add(tree); let treesAt = null;
  const plant = (n, e) => {
    const cn = Math.round(n / CELL), ce = Math.round(e / CELL); tree.position.set(e - ce * CELL, 0, cn * CELL - n); if (treesAt && treesAt[0] === cn && treesAt[1] === ce) return; treesAt = [cn, ce]; let k = 0;
    for (let j = -26; j <= 26; j++) for (let i = -26; i <= 26; i++) { const a = cn + j, b = ce + i, wood = noise(a / 11 + 3, b / 11); for (let t = 0; t < (wood > 0.62 ? 4 : wood > 0.45 ? 1 : 0); t++) { if (k >= TREES) break; const x = a * CELL + hash(a + t * 71, b) * CELL, y = b * CELL + hash(a, b + t * 53) * CELL; if (Math.abs(y) < 470 && x > -900 && x < 3600) continue; const h = heightAt(x, y); if (h < 3 || h > 900) continue; const s = 0.6 + 0.8 * hash(a + t, b - t); M.compose(V.set(-(y - ce * CELL), h - 0.5, x - cn * CELL), Q, K.set(s, s * (0.8 + 0.5 * hash(b, a + t)), s)); tree.setMatrixAt(k++, M); } }
    tree.count = k; tree.instanceMatrix.needsUpdate = true;
  };

  // ---- clouds
  const cc = document.createElement('canvas'); cc.width = cc.height = 256; const cx = cc.getContext('2d'); for (let i = 0; i < 90; i++) { const a = hash(i, 5) * 7, r = Math.sqrt(hash(i, 6)) * 78, x = 128 + Math.cos(a) * r, y = 140 + Math.sin(a) * r * 0.46, s = 20 + 34 * hash(i, 7) * (1 - r / 110), g = cx.createRadialGradient(x, y - 5, 0, x, y, s); const w = Math.round(255 - Math.max(0, y - 130) * 1.1); g.addColorStop(0, `rgba(${w},${w},${Math.min(255, w + 4)},.34)`); g.addColorStop(1, `rgba(${w},${w},${w},0)`); cx.fillStyle = g; cx.fillRect(0, 0, 256, 256); }
  const ct = new T.CanvasTexture(cc); ct.colorSpace = T.SRGBColorSpace; const clouds = []; const SPAN = 52000;
  for (let i = 0; i < 110; i++) { const s = new T.Sprite(new T.SpriteMaterial({ map: ct, transparent: true, depthWrite: false, opacity: 0.9 })), big = 900 + 2100 * hash(i, 21); s.scale.set(big, big * (0.5 + 0.2 * hash(i, 22)), 1); const c = Math.floor(i / 5); clouds.push({ s, big, n: (hash(c, 23) + 0.05 * hash(i, 26)) * SPAN, e: (hash(c, 24) + 0.05 * hash(i, 27)) * SPAN, h: 2300 + 900 * hash(c, 25) + 250 * hash(i, 28) }); move.add(s); }

  // ---- the plane's own shadow, seen from the sun
  const film = new T.WebGLRenderTarget(256, 256), black = new T.MeshBasicMaterial({ color: 0x000000, side: T.DoubleSide }), eye = new T.OrthographicCamera(-1, 1, 1, -1, 1, 400), sg = new T.BufferGeometry(); sg.setAttribute('position', new T.BufferAttribute(new Float32Array(12), 3)); sg.setAttribute('uv', new T.BufferAttribute(new Float32Array([0, 0, 1, 0, 1, 1, 0, 1]), 2)); sg.setIndex([0, 1, 2, 0, 2, 3]);
  const shade = new T.Mesh(sg, new T.ShaderMaterial({ transparent: true, depthTest: false, depthWrite: false, side: T.DoubleSide, uniforms: { map: { value: film.texture }, dark: { value: 0.5 } }, vertexShader: 'varying vec2 u; void main() { u = uv; gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.0); }', fragmentShader: 'varying vec2 u; uniform sampler2D map; uniform float dark; void main() { float a = 0.0; for (int i = -1; i <= 1; i++) for (int j = -1; j <= 1; j++) a += texture2D(map, u + vec2(float(i), float(j)) / 200.0).a; gl_FragColor = vec4(0.01, 0.015, 0.02, a / 9.0 * dark); }' })); shade.frustumCulled = false; shade.renderOrder = 1; scene.add(shade);
  const old = new T.Color();
  function shadow(plane, size, above) {
    shade.visible = above < 400; if (!shade.visible) return; const R = size * 0.62, d = SUN.clone().negate(); eye.left = eye.bottom = -R; eye.right = eye.top = R; eye.position.copy(SUN).multiplyScalar(200); eye.up.set(0, 0, 1); eye.lookAt(0, 0, 0); eye.updateProjectionMatrix(); eye.updateMatrixWorld();
    const right = new T.Vector3().setFromMatrixColumn(eye.matrixWorld, 0), up = new T.Vector3().setFromMatrixColumn(eye.matrixWorld, 1), p = sg.attributes.position; [[-1, -1], [1, -1], [1, 1], [-1, 1]].forEach(([a, b], i) => { const c = right.clone().multiplyScalar(a * R).addScaledVector(up, b * R), t = (-above - c.y) / d.y; c.addScaledVector(d, t); p.setXYZ(i, c.x, c.y, c.z); }); p.needsUpdate = true; shade.material.uniforms.dark.value = 0.55 * Math.max(0, 1 - above / 400);
    renderer.getClearColor(old); const alpha = renderer.getClearAlpha(), env = plane.environment, bg = plane.background; plane.overrideMaterial = black; plane.background = null; renderer.setRenderTarget(film); renderer.setClearColor(0, 0); renderer.clear(); renderer.render(plane, eye); renderer.setRenderTarget(null); plane.overrideMaterial = null; plane.environment = env; plane.background = bg; renderer.setClearColor(old, alpha);
  }

  return {
    scene, shadow,
    /** Puts the country round a plane at this place (m north, east, up). */
    follow(n, e, h) {
      move.position.y = -h; far.userData.follow(n, e); near.userData.follow(n, e); field.position.set(e, 0, -n); field.visible = Math.hypot(n, e) < 30000; uniforms.uHigh.value = Math.max(0, Math.min(1, (h - 9000) / 16000));
      tree.visible = h < 3500; if (tree.visible) plant(n, e);
      for (const c of clouds) { const dn = ((c.n - n) % SPAN + SPAN * 1.5) % SPAN - SPAN / 2, de = ((c.e - e) % SPAN + SPAN * 1.5) % SPAN - SPAN / 2, d = Math.hypot(dn, de, c.h - h); c.s.position.set(-de, c.h, dn); c.s.material.opacity = 0.92 * Math.min(1, Math.max(0, (d - 250) / 900)) * Math.min(1, (SPAN / 2 - Math.max(Math.abs(dn), Math.abs(de))) / 6000); c.s.visible = c.s.material.opacity > 0.01; }
    },
    dispose() { scene.traverse(o => { o.geometry?.dispose(); if (o.material) { o.material.map?.dispose(); o.material.dispose(); } }); uniforms.uFields.value.dispose(); uniforms.uSpeck.value.dispose(); film.dispose(); black.dispose(); tree.dispose(); },
  };
}
