// The cockpit while flying inside the app: needles, horizon, screens, lamps and levers follow the flight, and what the pilot can work is worked with a click.
import * as T from 'three';
import { drawPage, dialScale } from '../builder/instruments.js';
import { readoutsOf, drawReadouts, onGlass } from '../builder/readouts.js';

const DEG = 180 / Math.PI, clamp = (v, a, b) => Math.max(a, Math.min(b, v)), mix = (a, b, t) => a + (b - a) * clamp(t, 0, 1);
/** What a click works: its name, how it stands, and what else to say. */
const WORKS = {
  gear: ['Gear lever', f => (f.stick.gear ? 'down' : 'up')], engine: ['Engine switch', f => (f.stick.engines ? 'on' : 'off')], assist: ['Flight assist', f => (f.stick.assist ? 'on' : 'off')],
  radar: ['Radar switch', () => 'works in the game'], lights: ['Light switch', () => 'works in the game'], guns: ['Gun link switch', () => 'works in the game'],
};

/** The picked weapon's name and how many are left, and how many missiles there are in all. */
const carried = a => { const g = a?.armed && a.now, left = g ? a.left(g) : 0; return left ? [g.name.toUpperCase(), String(left)] : ['', '']; };
const shoots = a => (a?.armed ? a.groups.filter(g => /radar|^ir$|ground|cruise/.test(g.kind)).reduce((s, g) => s + a.left(g), 0) : 0);

/** The flight's readings in the units the instruments count in (InstrumentDriver.Value). */
export function readings(f, now = new Date()) {
  const share = f.n.fuel_kg > 0 ? f.fuel / f.n.fuel_kg : 1, pitch = Math.asin(clamp(-f.nose[2], -1, 1)), run = Math.max(0, ...f.engines.map(x => x.run)), stall = f.stalled && !f.onGround;
  return {
    airspeed: f.speed * 3.6, 'airspeed-kt': f.speed * 3.6, mach: f.mach, altitude: f.height, 'altitude-ft': f.height, 'radar-altitude': Math.max(0, f.above - f.sits), 'radar-altitude-ft': Math.max(0, f.above - f.sits),
    'vertical-speed': -f.v[2], heading: (f.heading * DEG + 360) % 360, g: f.onGround ? 1 : f.g, aoa: f.speed > 1 ? f.alpha * DEG : 0, throttle: f.stick.throttle, rpm: run * 100, fuel: share, missiles: shoots(f.arms),
    clock: now.getHours() % 12 + now.getMinutes() / 60, pitch, bank: f.roll, stall, low: share < 0.15, down: f.pos.gear > 0.5,
    words: { weapon: carried(f.arms)[0], ammo: carried(f.arms)[1], gear: f.pos.gear > 0.99 ? 'GEAR DOWN' : f.pos.gear < 0.01 ? 'GEAR UP' : 'GEAR MOVING', warning: stall ? 'STALL' : share < 0.15 ? 'FUEL LOW' : '', clock: `${String(now.getHours()).padStart(2, '0')}:${String(now.getMinutes()).padStart(2, '0')}` },
  };
}

/** @param root the plane's drawing, with the instruments buildInstrument made */
export function liveCockpit(root) {
  const all = [], undo = [], switches = {}; let next = 0;
  root.traverse(o => { if (o.userData.live) all.push({ o, ...o.userData.live }); });
  /** Its own picture in place of the sample one. */
  const canvas = (mesh, w, h) => {
    const c = document.createElement('canvas'); c.width = w; c.height = h; const g = c.getContext('2d'); g.textAlign = 'center'; g.textBaseline = 'middle';
    const t = new T.CanvasTexture(c), was = mesh.material, m = was.clone(); t.colorSpace = T.SRGBColorSpace; t.anisotropy = 4; m.map = m.emissiveMap = t; mesh.material = m;
    undo.push(() => { mesh.material = was; t.dispose(); m.dispose(); }); return { g, w, h, t };
  };
  for (const x of all) {
    const it = x.item; x.reads = it.reads || (it.kind === 'compass' ? 'heading' : it.kind === 'gauge' ? 'airspeed' : '');
    if (x.needle) { const z = x.needle.rotation.z; undo.push(() => { x.needle.rotation.z = z; }); if (it.kind === 'gauge') x.scale = dialScale(it); }
    if (x.lever) { const q = x.lever.quaternion.clone(); x.at = {}; undo.push(() => x.lever.quaternion.copy(q)); }
    if (x.lamp) { const was = x.lamp.material; x.lamp.material = was.clone(); x.bright = was.emissive.clone(); x.paint = was.color.clone(); undo.push(() => { x.lamp.material.dispose(); x.lamp.material = was; }); }
    if (x.sheet) {
      const p = x.sheet.geometry.parameters, wide = it.kind === 'attitude' ? 160 : 384; x.pages = it.kind === 'screen' ? [...new Set((it.pages || []).filter(Boolean))] : []; if (!x.pages.length) x.pages = [it.reads]; x.page = 0;
      const still = it.kind === 'attitude' ? (x.over || []) : []; for (const o of still) { const v = o.visible; o.visible = false; undo.push(() => { o.visible = v; }); }
      if (it.kind === 'attitude') { x.sheet.visible = true; undo.push(() => { x.sheet.visible = false; }); }
      x.pic = canvas(x.sheet, wide, it.kind === 'attitude' ? wide : Math.round(wide * p.height / p.width)); if (it.kind === 'screen' && x.pages.length < 2 && !x.pages[0]) x.pic = null;
    }
  }

  function horizon(p, v) {
    const { g, w } = p, c = w / 2; g.save(); g.clearRect(0, 0, w, w); g.beginPath(); g.arc(c, c, c, 0, 7); g.clip(); g.translate(c, c); g.rotate(-v.bank);
    const y = clamp(v.pitch * DEG / 45, -1, 1) * c * 0.9; g.fillStyle = '#2f6fd0'; g.fillRect(-w, -w * 2, w * 2, w * 2 + y); g.fillStyle = '#7a4b22'; g.fillRect(-w, y, w * 2, w * 2); g.fillStyle = '#f2f2d9'; g.fillRect(-w, y - 1.5, w * 2, 3);
    for (const k of [-20, -10, 10, 20]) { const half = c * (Math.abs(k) > 10 ? 0.32 : 0.2); g.fillRect(-half, y - k / 45 * c * 0.9 - 1, half * 2, 2); } g.restore();
  }
  /** Where things outside stand on a head-up display's glass. */
  function glass(x, f, v) {
    const b = f.body, eye = x.eye; if (!eye) return null; const see = d => onGlass(x.item, eye, d), out = { sight: see([0, 0, 1]) };
    if (f.speed > 8) out.path = see([b.v / f.speed, -b.w / f.speed, b.u / f.speed]);
    const cp = Math.cos(v.pitch), sp = Math.sin(v.pitch), cb = Math.cos(v.bank), sb = Math.sin(v.bank);
    // Level, a little left and right of where the nose points, in the plane's own axes (right, up, forward).
    const level = a => { const fwd = Math.cos(a) * cp, side = Math.sin(a), up = -Math.cos(a) * sp; return see([side * cb - up * sb, side * sb + up * cb, fwd]); };
    out.horizon = [level(-0.09), level(-0.03), level(0.03), level(0.09)]; return out;
  }

  const e = new T.Euler();
  function levers(x, f, dt) {
    const s = f.stick, to = (k, v, r = 6) => (x.at[k] = x.at[k] === undefined ? v : x.at[k] + clamp(v - x.at[k], -dt * r, dt * r)); let a = 0, b = 0;
    if (x.reads === 'throttle') a = mix(18, -24, s.throttle); else if (x.reads === 'gear') a = mix(-30, 30, to('gear', s.gear, 2)); else if (x.reads === 'stick') { a = clamp(s.pitch, -1, 1) * 14; b = -clamp(s.roll, -1, 1) * 14; }
    else if (WORKS[x.reads]) a = mix(25, -25, to('on', x.reads === 'engine' ? s.engines : x.reads === 'assist' ? s.assist : switches[x.reads] ?? (x.reads === 'radar' ? 1 : 0), 9)); else return;
    x.lever.quaternion.setFromEuler(e.set(a / DEG, b / DEG, 0, 'YXZ'));
  }

  function show(f, dt, time) {
    const v = readings(f), slow = time >= next; if (slow) next = time + 100;
    for (const x of all) {
      if (x.needle) {
        let deg; if (x.item.kind === 'compass') deg = 360 - v.heading; else { const { lo, hi } = x.scale, d0 = x.item.min_deg ?? 30, d1 = x.item.max_deg ?? 330; deg = d0 + (d1 - d0) * clamp(((v[x.reads] ?? 0) - lo) / (hi - lo || 1), 0, 1); }
        x.needle.rotation.z = deg / DEG;
      }
      if (x.lever) levers(x, f, dt);
      if (x.lamp) { const on = { gear: v.down, stall: v.stall, 'fuel-low': v.low, missile: false, damage: false }[x.reads] ?? (v.stall || v.low); x.lamp.material.emissive.copy(x.bright).multiplyScalar(on ? 1.4 : 0.02); x.lamp.material.color.copy(x.paint).multiplyScalar(on ? 1 : 0.16); }
      if (!x.pic) continue; if (x.item.kind === 'attitude') { horizon(x.pic, v); x.pic.t.needsUpdate = true; continue; } if (!slow && x.item.kind !== 'hud') continue;
      const { g, w, h } = x.pic, page = x.pages[x.page];
      if (x.item.kind === 'hud') { g.clearRect(0, 0, w, h); drawReadouts(g, w, h, readoutsOf(x.item), null, v, glass(x, f, v)); }
      else if (page === 'own') { g.fillStyle = '#050708'; g.fillRect(0, 0, w, h); drawReadouts(g, w, h, readoutsOf(x.item), null, v, {}); }
      else drawPage(g, w, h, page, v);
      x.pic.t.needsUpdate = true;
    }
  }

  const P = new T.Vector3(), tip = x => { const s = x.item.kind === 'lever' ? (+x.item.size || 0.1) * 0.8 : 0; return x.o.localToWorld(P.set(0, 0, s)); };
  /** What can be worked nearest to a place on the screen: { x, name }. @param px where, in pixels; @param cam its camera; W, H the screen */
  function near(px, cam, W, H) {
    let best = null, d = 30;
    for (const x of all) {
      const screen = x.item.kind === 'screen' && x.pages?.length > 1; if (!screen && !(x.lever && WORKS[x.reads])) continue;
      tip(x).project(cam); if (P.z > 1 || P.z < -1) continue; const a = (P.x + 1) / 2 * W, b = (1 - P.y) / 2 * H; let far = Math.hypot(a - px[0], b - px[1]);
      if (screen) { const c = x.o.localToWorld(P.set((+x.item.size || 0.14) / 2, 0, 0)).project(cam), r = Math.hypot((c.x + 1) / 2 * W - a, (1 - c.y) / 2 * H - b); far = Math.max(0, far - r) + 6; }
      if (far < d) { d = far; best = { x, at: [a, b] }; }
    }
    return best;
  }
  const named = (hit, f) => { const { x } = hit; return x.item.kind === 'screen' ? 'Screen: next page' : `${WORKS[x.reads][0]}: ${WORKS[x.reads][1](f)}`; };
  /** Works it. @param act { gear() } for what the flight page does itself */
  function press(hit, f, act) {
    const { x } = hit; if (x.item.kind === 'screen') { x.page = (x.page + 1) % x.pages.length; next = 0; return; }
    if (x.reads === 'gear') act.gear(); else if (x.reads === 'engine') f.stick.engines = f.stick.engines ? 0 : 1; else if (x.reads === 'assist') f.stick.assist = f.stick.assist ? 0 : 1; else switches[x.reads] = (switches[x.reads] ?? (x.reads === 'radar' ? 1 : 0)) ? 0 : 1;
  }
  // Whether the pilot can read speed and height off it.
  const shows = new Set(all.flatMap(x => (x.item.kind === 'gauge' ? [x.reads] : x.item.kind === 'screen' && x.pages?.[0] !== 'own' ? (x.pages?.includes('flight') ? ['airspeed', 'altitude'] : []) : readoutsOf(x.item).map(r => r.reads.replace(/-(kt|ft)$/, '')))));
  return { full: shows.has('airspeed') && shows.has('altitude'), show, near, named, press, any: all.some(x => (x.lever && WORKS[x.reads]) || x.pages?.length > 1), all, back() { undo.reverse().forEach(u => u()); } };
}
