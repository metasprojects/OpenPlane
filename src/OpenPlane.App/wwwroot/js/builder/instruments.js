// Cockpit instruments in the 3D view, as the game draws them: numbered dials, screens with their first page, the head-up
// display's glass, warning lamps and levers. Everything is built in the instrument's own frame: the face looks along local +z,
// 12 o'clock is +y, and the pilot's right is -x.
import * as THREE from 'three';
import { readoutsOf, drawReadouts, sightOnGlass } from './readouts.js';

const NATURAL = { airspeed: [0, 1000], altitude: [0, 10000], 'radar-altitude': [0, 1000], 'vertical-speed': [-50, 50], rpm: [0, 110], g: [-3, 9], aoa: [-10, 30], heading: [0, 360], clock: [0, 12] };
const TITLES = { airspeed: 'KM/H', altitude: 'ALT M', 'radar-altitude': 'RADAR M', 'vertical-speed': 'CLIMB M/S', rpm: 'RPM %', fuel: 'FUEL', throttle: 'THROTTLE', g: 'G', aoa: 'AOA', heading: 'HDG' };
const num = (v, d) => (v !== null && v !== undefined && v !== '' && Number.isFinite(+v) ? +v : d);

/** The scale on a dial's face: { marks: [{ at, label }], bands: [{ from, to, colour }], title, times } (the same as DialScale.cs). */
export function dialScale(item) {
  const reads = item.reads || 'airspeed';
  let lo = num(item.min, 0), hi = num(item.max, 1);
  if (Math.abs(hi - lo) <= 1.0001 && reads !== 'throttle' && reads !== 'fuel') [lo, hi] = NATURAL[reads] || [0, 1];
  const s = { lo, hi, marks: [], bands: [], title: TITLES[reads] || '', times: '' };
  const range = hi - lo;
  if (!(range > 1e-9) || !Number.isFinite(range)) return s;
  if (reads === 'fuel' && lo === 0 && Math.abs(hi - 1) < 1e-9) {
    const words = ['E', '1/4', '1/2', '3/4', 'F'];
    for (let i = 0; i <= 16; i++) s.marks.push({ at: i / 16, label: i % 4 === 0 ? words[i / 4] : null });
  } else {
    let step = 1;
    search: for (let e = -3; e <= 7; e++) for (const lead of [1, 2, 5]) { step = lead * 10 ** e; if (range / step <= 7.001) break search; }
    const top = Math.max(Math.abs(lo), Math.abs(hi));
    let by = top >= 5000 ? 1000 : top >= 1000 ? 100 : 1;
    if (reads === 'throttle' && top <= 1.0001) by = 0.01;
    if (by > 1) s.times = `x${by}`;
    const lead = step / 10 ** Math.floor(Math.log10(step) + 1e-9), parts = Math.abs(lead - 2) < 0.01 ? 4 : 5, fine = step / parts;
    const round = Math.abs(Math.abs(num(item.max_deg, 330) - num(item.min_deg, 30)) - 360) < 0.5;
    for (let k = Math.ceil(lo / fine - 1e-6); k * fine <= hi + fine * 1e-6; k++) {
      const v = k * fine, major = k % parts === 0 && !(round && Math.abs(v - lo) < fine * 1e-3);
      s.marks.push({ at: (v - lo) / range, label: major ? String(+(v / by).toFixed(2)) : null });
    }
  }
  const band = (from, to, colour) => {
    const a = Math.max(0, (from - lo) / range), b = Math.min(1, (to - lo) / range);
    if (b - a > 0.004) s.bands.push({ from: a, to: b, colour });
  };
  if (reads === 'rpm') { band(60, 95, 'green'); band(95, 100, 'amber'); band(100, hi, 'red'); }
  else if (reads === 'fuel') { band(lo, 0.15, 'red'); band(0.15, 0.3, 'amber'); }
  else if (reads === 'aoa') { band(14, 18, 'amber'); band(18, hi, 'red'); }
  else if (reads === 'g') { band(lo, -2, 'red'); band(8, hi, 'red'); }
  else if (reads === 'radar-altitude') band(lo, hi * 0.06, 'amber');
  return s;
}

// ---------------------------------------------------------------- pictures

const pictures = new Map();      // what is drawn -> texture; few and small, kept for the whole visit
const COLOURS = { red: '#ff3b26', amber: '#ffb01f', green: '#3fd863' };

function picture(key, w, h, draw) {
  let t = pictures.get(key);
  if (t) return t;
  const c = document.createElement('canvas');
  c.width = w; c.height = h;
  const g = c.getContext('2d');
  g.textAlign = 'center'; g.textBaseline = 'middle';
  draw(g, w, h);
  t = new THREE.CanvasTexture(c);
  t.colorSpace = THREE.SRGBColorSpace;
  t.anisotropy = 8;
  pictures.set(key, t);
  return t;
}
const type = (g, px, weight = 600) => { g.font = `${weight} ${px}px "Bahnschrift", "DIN Alternate", "Roboto Condensed", "Segoe UI", sans-serif`; };

function dialPicture(item) {
  const compass = item.kind === 'compass';
  const lowDeg = num(item.min_deg, 30), highDeg = num(item.max_deg, 330);
  const key = compass ? 'compass' : `dial|${item.reads}|${item.min}|${item.max}|${lowDeg}|${highDeg}`;
  return picture(key, 320, 320, (g, w) => {
    const c = w / 2, r = w / 2, rad = d => (d - 90) * Math.PI / 180;
    g.fillStyle = '#0a0a0c'; g.beginPath(); g.arc(c, c, r, 0, Math.PI * 2); g.fill();
    const at = (deg, k) => [c + Math.cos(rad(deg)) * r * k, c + Math.sin(rad(deg)) * r * k];
    const tick = (deg, major) => {
      g.strokeStyle = '#f0f0dc'; g.lineWidth = r * (major ? 0.044 : 0.024);
      g.beginPath(); g.moveTo(...at(deg, 0.93)); g.lineTo(...at(deg, major ? 0.78 : 0.85)); g.stroke();
    };
    const say = (words, x, y, k) => { type(g, r * k * 1.12); g.fillStyle = '#eeeedd'; g.fillText(words, x, y); };
    if (compass) {
      for (let d = 0; d < 360; d += 10) tick(d, d % 30 === 0);
      [['N', 0], ['E', 90], ['S', 180], ['W', 270]].forEach(([t, d]) => say(t, ...at(d, 0.60), 0.27));
      return;
    }
    const s = dialScale(item), deg = a => lowDeg + (highDeg - lowDeg) * a;
    for (const b of s.bands) {
      g.strokeStyle = COLOURS[b.colour]; g.lineWidth = r * 0.045;
      g.beginPath(); g.arc(c, c, r * 0.9625, rad(deg(b.from)), rad(deg(b.to))); g.stroke();
    }
    for (const m of s.marks) {
      tick(deg(m.at), m.label !== null);
      if (m.label !== null) say(m.label, ...at(deg(m.at), m.label.length > 2 ? 0.58 : 0.61), m.label.length > 2 ? 0.19 : 0.23);
    }
    const full = Math.abs(Math.abs(highDeg - lowDeg) - 360) < 0.5;
    if (s.title) say(s.title, c, c + r * (full ? 0.28 : 0.42), 0.15);
    if (s.times) say(s.times, c, c - r * 0.30, 0.13);
  });
}

/** A screen's height for a width of 1 (InstrumentDef.ScreenHeight). */
export const screenHigh = item => Math.max(0.2, Math.min(2, Number.isFinite(+item.aspect) && +item.aspect > 0 ? +item.aspect : 0.75));

const ownPictures = new Map();      // the player's own layouts: the last few, as they change with every step
/** The player's own page (a screen's) or the glass of a head-up display, with sample values. */
function ownPicture(item, sight) {
  const readouts = readoutsOf(item), glass = item.kind === 'hud';
  const key = JSON.stringify([glass, item.aspect, readouts, glass && sight ? sight.map(v => Math.round(v * 200)) : 0]);
  let t = ownPictures.get(key);
  if (!t) {
    const c = document.createElement('canvas');
    c.width = 512; c.height = Math.round(512 * (glass ? 0.8 : screenHigh(item)));
    const g = c.getContext('2d');
    if (!glass) { g.fillStyle = '#050708'; g.fillRect(0, 0, c.width, c.height); }
    drawReadouts(g, c.width, c.height, readouts, sight);
    t = new THREE.CanvasTexture(c);
    t.colorSpace = THREE.SRGBColorSpace; t.anisotropy = 8;
  }
  ownPictures.delete(key); ownPictures.set(key, t);
  if (ownPictures.size > 16) { const [old, was] = ownPictures.entries().next().value; ownPictures.delete(old); was.dispose(); }
  return t;
}

/** A screen's page with sample readings. */
const pagePicture = (page, high = 0.75) => picture(`page|${page || ''}|${high}`, 384, Math.round(384 * high), (g, w, h) => drawPage(g, w, h, page));

const SAMPLE = { airspeed: 763, altitude: 5624, heading: 42, g: 1, aoa: 3, rpm: 92, throttle: 0.8, fuel: 0.64, 'radar-altitude': 673.6, 'vertical-speed': 0, pitch: 0, bank: 0 };
/** A screen's page, laid out as in the game (CockpitDisplays.AddScreenPage). `live`: the flight's readings (cockpit.js), else sample ones. */
export function drawPage(g, w, h, page, live = null) {
    const v = live || SAMPLE, whole = x => String(Math.round(x) + 0), way = String(Math.round(v.heading) % 360).padStart(3, '0');
    const u = Math.min(h, w * 0.75);
    const green = '#73ff8c', dim = '#1d5a2b';
    g.fillStyle = page ? '#050708' : '#0c3315'; g.fillRect(0, 0, w, h);
    const say = (t, x, y, px, colour = green) => { type(g, px); g.fillStyle = colour; g.fillText(t, x, y); };
    const line = (x0, y0, x1, y1, colour = green, lw = 2) => { g.strokeStyle = colour; g.lineWidth = lw; g.beginPath(); g.moveTo(x0, y0); g.lineTo(x1, y1); g.stroke(); };
    const ring = (x, y, r, colour = dim, a0 = 0, a1 = Math.PI * 2) => { g.strokeStyle = colour; g.lineWidth = 2; g.beginPath(); g.arc(x, y, r, a0, a1); g.stroke(); };
    const cx = w / 2, cy = h / 2;
    switch (page) {
      case 'flight': {
        const r = u * 0.32;
        g.save(); g.beginPath(); g.arc(cx, cy, r, 0, Math.PI * 2); g.clip();
        g.translate(cx, cy); g.rotate(-v.bank); g.translate(-cx, -cy + Math.max(-1, Math.min(1, v.pitch * 1.273)) * r * 0.9);
        g.fillStyle = '#1f52ad'; g.fillRect(cx - 2 * r, cy - 3 * r, 4 * r, 3 * r); g.fillStyle = '#663d1a'; g.fillRect(cx - 2 * r, cy, 4 * r, 3 * r);
        for (const k of [-2, -1, 1, 2]) line(cx - r * 0.22, cy + k * r * 0.28, cx + r * 0.22, cy + k * r * 0.28, '#ffffffaa', 1.5);
        g.restore();
        line(cx - r * 0.45, cy, cx + r * 0.45, cy, green, 5);
        say('KT', w * 0.12, cy - h * 0.14, 22); say(whole(v.airspeed * 0.539957), w * 0.12, cy, 32); say('FT', w * 0.88, cy - h * 0.14, 22); say(whole(v.altitude * 3.28084), w * 0.88, cy, 32);
        say(way, cx, h * 0.09, 32); say(`G ${v.g.toFixed(1)}   AOA ${whole(v.aoa)}`, cx, h * 0.92, 26);
        break;
      }
      case 'engine': {
        [['RPM', v.rpm / 100], ['THR', v.throttle], ['FUEL', v.fuel]].forEach(([t, share, s = `${whole(share * 100)}%`], i) => {
          const x = cx + (i - 1) * w * 0.3, bw = w * 0.12, top = h * 0.24, bh = h * 0.56;
          g.fillStyle = dim; g.fillRect(x - bw / 2, top, bw, bh);
          g.fillStyle = green; const full = Math.max(0, Math.min(1, share)); g.fillRect(x - bw * 0.4, top + bh * (1 - full), bw * 0.8, bh * full);
          say(t, x, h * 0.9, 24); say(s, x, h * 0.14, 26);
        });
        break;
      }
      case 'nav': {
        const r = u * 0.3, y = h * 0.45;
        ring(cx, y, r);
        for (let d = 0; d < 360; d += 30) line(cx + Math.sin(d * Math.PI / 180) * r, y - Math.cos(d * Math.PI / 180) * r, cx + Math.sin(d * Math.PI / 180) * r * 0.88, y - Math.cos(d * Math.PI / 180) * r * 0.88, dim);
        line(cx, y, cx - Math.sin(v.heading * Math.PI / 180) * r * 0.86, y - Math.cos(v.heading * Math.PI / 180) * r * 0.86, '#ff5940', 6);
        say('N', cx, y - r * 1.16, 24); say('HDG', w * 0.13, h * 0.13, 22); say(way, w * 0.13, h * 0.24, 28); say('RALT', w * 0.87, h * 0.13, 22); say(whole(v['radar-altitude'] * 3.28084), w * 0.87, h * 0.24, 28);
        say(`VS ${whole(v['vertical-speed'] * 196.85)} FT/MIN`, cx, h * 0.91, 26);
        break;
      }
      case 'tactical': {
        const y = h * 0.94;
        for (const k of [0.3, 0.6, 0.9]) ring(cx, y, h * k, dim, Math.PI * 1.17, Math.PI * 1.83);
        line(cx, y, cx - h * 0.78, y - h * 0.45, dim); line(cx, y, cx + h * 0.78, y - h * 0.45, dim);
        line(cx, y, cx + h * 0.18, y - h * 0.86, '#73ff8c66', 5);
        if (!live) for (const [x, yy, c] of [[-0.24, 0.6, '#ff5940'], [0.1, 0.72, '#ff5940'], [0.33, 0.38, green]]) { g.fillStyle = c; g.beginPath(); g.moveTo(cx + x * h, y - yy * h - 8); g.lineTo(cx + x * h + 7, y - yy * h + 6); g.lineTo(cx + x * h - 7, y - yy * h + 6); g.fill(); }
        say('RADAR', w * 0.12, h * 0.08, 22); say('40 KM', w * 0.88, h * 0.08, 22);
        break;
      }
      case 'camera': {
        const land = g.createLinearGradient(0, 0, 0, h);
        land.addColorStop(0, '#39443a'); land.addColorStop(0.35, '#59655a'); land.addColorStop(1, '#2a332b');
        g.fillStyle = land; g.fillRect(0, 0, w, h);
        g.fillStyle = '#8a988b'; g.beginPath(); g.moveTo(w * 0.1, h); g.lineTo(w * 0.52, h * 0.3); g.lineTo(w * 0.57, h * 0.3); g.lineTo(w * 0.32, h); g.fill();
        const b = h * 0.12;
        for (const sx of [-1, 1]) for (const sy of [-1, 1]) { line(cx + sx * b, cy + sy * b, cx + sx * b * 0.5, cy + sy * b, '#e8ffe8'); line(cx + sx * b, cy + sy * b, cx + sx * b, cy + sy * b * 0.5, '#e8ffe8'); }
        line(cx - 7, cy, cx + 7, cy, '#e8ffe8'); line(cx, cy - 7, cx, cy + 7, '#e8ffe8');
        break;
      }
      case 'fuel': say('FUEL', cx, h * 0.14, 32); say(`${whole(v.fuel * 100)}%`, cx, h * 0.45, 70); break;
      case 'weapons': say('WEAPONS', cx, h * 0.14, 26); if (live) { const { weapon, ammo } = v.words || {}; say(weapon || 'NONE', cx, h * 0.42, Math.min(38, w * 1.7 / Math.max(4, (weapon || '').length))); if (weapon) say(ammo, cx, h * 0.66, 48); break; } say('AAM-36', cx, h * 0.42, 38); say('4', cx, h * 0.64, 44); say('4 FULL', cx, h * 0.88, 26); break;
      case 'threat': say('THREATS', cx, h * 0.14, 26); say('CLEAR', cx, h * 0.45, 62); break;
    }
}

// ---------------------------------------------------------------- building

/** A flat picture facing the pilot; its left is the pilot's left (local +x). */
function sheet(geometry) {
  const uv = geometry.attributes.uv;
  for (let i = 0; i < uv.count; i++) uv.setX(i, 1 - uv.getX(i));
  return geometry;
}

/**
 * The instrument, in its own frame. `std(options)` makes a shaded material, `shade(m)` registers one made here (for the wire and
 * see-through views and the selection highlight). `eye`: the pilot's, for the symbols on a head-up display.
 */
export function buildInstrument(item, std, shade, eye = null) {
  const root = new THREE.Group(), live = root.userData.live = { item, eye };      // what moves while flying in the app (cockpit.js)
  const size = Math.max(0.01, num(item.size, 0.08)), r = size / 2;
  const dark = () => std({ color: 0x0d0d0f, roughness: 0.6, metalness: 0.1 });
  const glow = (color, k = 0.6) => { const m = std({ color, roughness: 0.5 }); m.emissive.set(color).multiplyScalar(k); return shade(m); };
  const lit = (map, k) => { const m = std({ color: 0xffffff, map, roughness: 0.35 }); m.emissiveMap = map; m.emissive.setScalar(k); return shade(m); };
  const put = (geometry, material, z = 0) => { const o = new THREE.Mesh(geometry, material); o.position.z = z; root.add(o); return o; };
  const box = (w, h, d, mat, z = 0) => put(new THREE.BoxGeometry(w, h, d), mat, z);
  const ring = () => {
    // Up from the panel, over a rounded lip and down to the face (DesignVisuals.DialRing).
    const outline = [[1.14, -0.004 / r], [1.13, 0.0022 / r], [1.08, 0.0036 / r], [1.02, 0.003 / r], [0.985, -0.002 / r]].map(([x, z]) => new THREE.Vector2(x * r, z * r));
    const m = std({ color: 0x1b1c1f, roughness: 0.42, metalness: 0.55, side: THREE.DoubleSide });
    put(new THREE.LatheGeometry(outline, 40), m).rotation.x = Math.PI / 2;
  };
  switch (item.kind) {
    case 'attitude': {
      ring();
      const half = (start, color) => put(new THREE.CircleGeometry(r, 32, start, Math.PI), glow(color, 0.3), -0.0005);
      live.over = [half(0, 0x2f6fd0), half(Math.PI, 0x7a4b22)];
      const white = () => glow(0xf2f2d9, 0.7);
      for (const k of [-0.5, -0.25, 0.25, 0.5]) { const b = box(r * (Math.abs(k) > 0.3 ? 0.5 : 0.3), r * 0.02, 0.0004, white(), 0); b.position.y = k * r; live.over.push(b); }
      live.sheet = put(sheet(new THREE.PlaneGeometry(2 * r, 2 * r)), lit(null, 0.45), 0.0002); live.sheet.material.transparent = true; live.sheet.visible = false;
      box(r * 0.9, r * 0.06, 0.001, white(), 0.002);
      box(r * 0.08, r * 0.08, 0.001, white(), 0.002);
      break;
    }
    case 'screen': {
      const high = screenHigh(item);
      box(size * 1.1, size * (high + 0.1), 0.01, dark(), -0.006);
      box(size, size * high, 0.002, dark());
      const page = (item.pages || []).find(Boolean) || item.reads;
      live.sheet = put(sheet(new THREE.PlaneGeometry(size * 0.98, size * high * 0.98)), lit(page === 'own' ? ownPicture(item) : pagePicture(page, high), 0.75), 0.0014);
      break;
    }
    case 'hud': {
      const m = std({ color: 0x9ed9b8, roughness: 0.05, metalness: 0 });
      m.transparent = true; m.opacity = 0.12; m.depthWrite = false; m.side = THREE.DoubleSide;
      box(size, size * 0.8, 0.002, shade(m));
      for (const s of [-1, 1]) box(size + 0.004, 0.003, 0.004, dark()).position.y = s * size * 0.4;
      if (readoutsOf(item).length) {
        const print = lit(ownPicture(item, sightOnGlass(item, eye)), 0.9);
        print.transparent = true; print.depthWrite = false;
        live.sheet = put(sheet(new THREE.PlaneGeometry(size, size * 0.8)), print, 0.0014);
      }
      break;
    }
    case 'mirror':
      box(size, size * 0.4, 0.006, std({ color: 0xd9e0e6, roughness: 0.08, metalness: 1 }));
      break;
    case 'lever':
      root.add(live.lever = leverParts(item.reads, size, std));
      break;
    case 'warning': {
      // A lamp in a dark housing, in its colour (lit in the view so it can be found).
      const col = item.reads === 'gear' ? 0x33ff4d : item.reads === 'master' || item.reads === 'fuel-low' ? 0xffb31a : 0xff2a1a;
      const disc = (radius, z, mat) => { const d = put(new THREE.CylinderGeometry(radius, radius, 0.004, 24), mat, z); d.rotation.x = Math.PI / 2; return d; };
      disc(r * 1.2, -0.002, dark()); live.lamp = disc(r, 0.0005, glow(col, 0.7));
      break;
    }
    default: {
      ring();
      put(sheet(new THREE.CircleGeometry(r, 40)), lit(dialPicture(item), 0.35), -0.0015);
      // The needle at its starting angle; the game turns it by +angle about the face normal (clockwise as the pilot sees it).
      const w = r * 0.045, shape = new THREE.Shape([[-w, 0], [w, 0], [w * 0.7, r * 0.66], [0, r * 0.84], [-w * 0.7, r * 0.66]].map(p => new THREE.Vector2(...p)));
      const tail = new THREE.Shape([[-w * 1.5, -r * 0.24], [w * 1.5, -r * 0.24], [w, 0], [-w, 0]].map(p => new THREE.Vector2(...p)));
      const pivot = new THREE.Group();
      pivot.position.z = 0.0012;
      pivot.rotation.z = (item.kind === 'compass' ? 0 : num(item.min_deg, 30)) * Math.PI / 180;
      pivot.add(new THREE.Mesh(new THREE.ShapeGeometry([shape, tail]), item.kind === 'compass' ? glow(0xff4033, 0.8) : glow(0xf4f4ea, 0.8)));
      root.add(live.needle = pivot);
      put(new THREE.CircleGeometry(r * 0.11, 18), dark(), 0.0022);
    }
  }
  return root;
}

/** Levers that are switches: what they turn on and off (InstrumentDef.Switches). */
export const SWITCHES = ['engine', 'radar', 'lights', 'assist', 'guns'];

/** A lever by what it reads and how long it is (the same pieces as LeverMesh.cs). */
function leverParts(reads, size, std) {
  const g = new THREE.Group(), h = Math.max(0.02, size), deg = Math.PI / 180;
  const made = {};
  const finish = key => made[key] ||= std({ dark: { color: 0x0f0f11, roughness: 0.6 }, metal: { color: 0x9b9da1, roughness: 0.4, metalness: 0.85 }, light: { color: 0xdadcda, roughness: 0.5 }, red: { color: 0xa3130f, roughness: 0.5 } }[key]);
  const add = (geometry, key, x, y, z, tilt = 0) => { geometry.rotateX(tilt * deg); geometry.translate(x, y, z); g.add(new THREE.Mesh(geometry, finish(key))); };
  const round = (key, x, y, z, r, len, axis = 'z', r2 = r, tilt = 0, sides = 16) => {
    const c = new THREE.CylinderGeometry(r2, r, len, sides);
    if (axis === 'z') c.rotateX(Math.PI / 2); else if (axis === 'x') c.rotateZ(-Math.PI / 2);
    add(c, key, x, y, z, tilt);
  };
  const box = (key, x, y, z, sx, sy, sz, tilt = 0) => add(new THREE.BoxGeometry(sx, sy, sz), key, x, y, z, tilt);
  if (reads === 'stick') {
    const k = Math.min(1, h / 0.14), grip = 0.105 * k, foot = h - grip;
    round('dark', 0, 0, 0.022 * k, 0.034 * k, 0.044 * k, 'z', 0.014 * k);
    if (foot > 0.05) round('metal', 0, 0, foot / 2, 0.0085, foot);
    round('dark', 0, 0, foot + 0.006 * k, 0.021 * k, 0.012 * k, 'z', 0.019 * k);
    round('dark', 0, 0.004 * k, foot + grip * 0.45, 0.0155 * k, grip * 0.85, 'z', 0.019 * k, 6);
    box('dark', 0, 0.010 * k, h - 0.006 * k, 0.040 * k, 0.040 * k, 0.026 * k, 12);
    box('red', 0, 0.029 * k, h - 0.030 * k, 0.009 * k, 0.007 * k, 0.024 * k, 14);
    round('light', 0, 0.004 * k, h + 0.009 * k, 0.0055 * k, 0.008 * k, 'z', 0.0045 * k);
    round('red', -0.012 * k, -0.004 * k, h + 0.0075 * k, 0.0042 * k, 0.005 * k); round('light', 0.012 * k, -0.004 * k, h + 0.0075 * k, 0.0042 * k, 0.005 * k);
  } else if (reads === 'throttle' && h >= 0.25) {
    round('metal', 0, 0, h * 0.35, 0.011, h * 0.7);
    round('dark', 0, 0, h * 0.80, 0.0165, h * 0.26);
    for (let i = 0; i < 5; i++) round('dark', 0, 0, h * (0.70 + 0.05 * i), 0.0185, 0.004);
    box('dark', 0, 0, h - 0.012, 0.046, 0.046, 0.034);
    round('light', -0.010, 0.008, h + 0.008, 0.004, 0.008); round('light', 0.010, 0.008, h + 0.008, 0.004, 0.008); round('red', 0, -0.010, h + 0.007, 0.005, 0.006);
  } else if (reads === 'throttle') {
    box('metal', 0, 0, h * 0.42, 0.007, 0.024, h * 0.84);
    box('dark', 0, 0.002, h - 0.018, 0.072, 0.040, 0.040, 10); box('dark', 0, 0.020, h - 0.028, 0.066, 0.018, 0.028, 18);
    box('light', -0.018, -0.0195, h - 0.012, 0.010, 0.005, 0.010); box('light', 0, -0.0195, h - 0.012, 0.010, 0.005, 0.010);
    round('red', 0.020, -0.020, h - 0.012, 0.0045, 0.006, 'y'); round('light', 0.0385, 0, h - 0.016, 0.005, 0.007, 'x');
  } else if (SWITCHES.includes(reads)) {
    // A toggle: a round nut with a short bat, its tip red on the engine's and white on the others.
    const k = Math.min(1.6, h / 0.03);
    round('dark', 0, 0, 0.0015 * k, 0.0085 * k, 0.003 * k); round('metal', 0, 0, 0.0045 * k, 0.0055 * k, 0.004 * k, 'z', 0.0045 * k, 0, 6);
    round('metal', 0, 0, h * 0.5, 0.0018 * k, h * 0.7, 'z', 0.0028 * k); round(reads === 'engine' ? 'red' : 'light', 0, 0, h * 0.9, 0.0030 * k, h * 0.2, 'z', 0.0034 * k);
  } else if (reads === 'gear') {
    box('metal', 0, 0, h * 0.42, 0.005, 0.009, h * 0.84);
    round('light', 0, 0, h - 0.010, 0.0115, 0.010, 'x'); round('red', 0, 0, h - 0.010, 0.0055, 0.0115, 'x');
  } else {
    const k = Math.min(1, h / 0.08);
    round('metal', 0, 0, h * 0.45, 0.004 * k, h * 0.9); round('dark', 0, 0, h * 0.94, 0.010 * k, 0.018 * k, 'z', 0.012 * k);
  }
  return g;
}
