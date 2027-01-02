// What a screen's own page or a head-up display's glass can show, how each value is written, and the picture of it. The game
// writes and places them the same (Readouts.cs, OwnPage.cs).
import { quatRotate, quatConj } from './geometry.js';

export const MAX_READOUTS = 24, USUAL_SIZE = 0.11, SMALLEST = 0.04, BIGGEST = 0.5;
/** Numbers: what it is called in the list, the name in front, the digits, what the plane's own unit is multiplied by, what stands behind, a sample. */
const NUMBERS = {
  'airspeed-kt': ['Airspeed (knots)', 'SPD', 0, 0.539957, ' KT', 763],
  airspeed: ['Airspeed (km/h)', 'SPD', 0, 1, ' KM/H', 763],
  mach: ['Mach number', 'MACH', 2, 1, '', 0.67],
  'altitude-ft': ['Altitude (feet)', 'ALT', 0, 3.28084, ' FT', 5624],
  altitude: ['Altitude (m)', 'ALT', 0, 1, ' M', 5624],
  'radar-altitude-ft': ['Height above the ground (feet)', 'RALT', 0, 3.28084, ' FT', 674],
  'radar-altitude': ['Height above the ground (m)', 'RALT', 0, 1, ' M', 674],
  'vertical-speed': ['Climb rate (m/s)', 'CLIMB', 0, 1, ' M/S', 4],
  heading: ['Heading', 'HDG', 0, 1, '', 42],
  g: ['G-force', 'G', 1, 1, '', 1],
  aoa: ['Angle of attack', 'AOA', 0, 1, '', 3],
  throttle: ['Throttle', 'THR', 0, 100, '%', 0.8],
  rpm: ['Engine speed', 'RPM', 0, 1, '%', 92],
  fuel: ['Fuel left', 'FUEL', 0, 100, '%', 0.64],
  missiles: ['Missiles coming at you', 'MSL', 0, 1, '', 0],
};
const WORDS = { weapon: ['Selected weapon', 'AAM-36'], ammo: ['Its ammunition', '4'], gear: ['Landing gear (up or down)', 'GEAR DOWN'], warning: ['Warning: missile, stall, low fuel, damage', 'MISSILE'], clock: ['Clock', '14:05'] };
const SYMBOLS = { sight: 'Gun cross: where the nose points', path: 'Flight path: where the plane is going', horizon: 'Horizon line' };
/** Shares, which can also be a bar: the value that fills it. */
const FULL = { throttle: 1, fuel: 1, rpm: 100 };

export const isSymbol = reads => reads in SYMBOLS;
export const canBar = reads => reads in FULL;
export const isNumber = reads => reads in NUMBERS;
export const readoutLabel = reads => NUMBERS[reads]?.[0] || WORDS[reads]?.[0] || SYMBOLS[reads] || reads;
/** Every reading that makes sense on this kind of instrument, as [id, label]. */
export const readingsFor = kind => [...Object.keys(NUMBERS), ...Object.keys(WORDS), ...(kind === 'hud' ? Object.keys(SYMBOLS) : [])].map(k => [k, readoutLabel(k)]);

const away = (v, digits) => { const k = 10 ** digits; return Math.sign(v) * Math.round(Math.abs(v) * k + 1e-9) / k + 0; };
/** A number as the game writes it, for example "SPD 742 KM/H" ("742" when it is bare). */
export function readoutText(reads, value, bare) {
  const n = NUMBERS[reads];
  if (!n || !Number.isFinite(value)) return '';
  let v = away(value * n[3], n[2]);
  if (reads === 'heading') v = (v % 360 + 360) % 360;
  if (v === 0) v = 0;
  let s = v.toFixed(n[2]);
  if (reads === 'heading') s = s.padStart(3, '0');
  if (reads === 'vertical-speed' && v > 0) s = '+' + s;
  return bare ? s : `${n[1]} ${s}${n[4]}`;
}
const sample = r => (NUMBERS[r.reads] ? readoutText(r.reads, NUMBERS[r.reads][5], r.bare) : WORDS[r.reads]?.[1] || '');

/** How wide it is and how high, as shares of the picture (`high`: the picture's height for a width of 1). */
export function spanOf(r, high) {
  const letters = r.bar ? 5 / 0.55 + (r.bare ? 0 : NUMBERS[r.reads][1].length * 1.13 + 0.7) : Math.max(1, sample(r).length);
  return [letters * 0.55 * r.size * high, r.size];
}

/** The readouts that make sense on this instrument, in order, with every number in its range (Readouts.For). */
export function readoutsOf(item) {
  if (!Array.isArray(item.readouts) || (item.kind !== 'screen' && item.kind !== 'hud')) return [];
  const within = (v, lo, hi, d) => (v === null || v === undefined || v === '' || !Number.isFinite(+v) ? d : Math.min(hi, Math.max(lo, +v)));
  return item.readouts.filter(r => r && (r.reads in NUMBERS || r.reads in WORDS || (r.reads in SYMBOLS && item.kind === 'hud'))).slice(0, MAX_READOUTS)
    .map(r => ({ reads: r.reads, x: within(r.x, -1, 1, 0), y: within(r.y, -1, 1, 0), size: within(r.size, SMALLEST, BIGGEST, USUAL_SIZE), bar: !!r.bar && r.reads in FULL, bare: !!r.bare }));
}

const R = (reads, x, y, size, more) => ({ reads, x, y, size: size || USUAL_SIZE, ...more });
/** Layouts to start from. */
export const LAYOUTS = {
  hud: [
    ['fighter', 'Fighter: speed, height, heading and symbols', [R('sight', 0, 0, 0.09), R('path', 0, 0, 0.09), R('horizon', 0, 0, 0.09), R('airspeed-kt', -0.72, 0.1, 0.09, { bare: true }), R('altitude-ft', 0.7, 0.1, 0.09, { bare: true }),
      R('heading', 0, -0.86, 0.08, { bare: true }), R('mach', -0.68, -0.6, 0.07), R('g', -0.78, -0.8, 0.07), R('weapon', 0.62, -0.6, 0.07), R('ammo', 0.74, -0.8, 0.07), R('warning', 0, -0.45, 0.12)]],
    ['landing', 'Landing: flight path, height above the ground, gear', [R('path', 0, 0, 0.1), R('horizon', 0, 0, 0.1), R('airspeed-kt', -0.62, 0.1, 0.075), R('radar-altitude-ft', 0.57, 0.1, 0.075), R('vertical-speed', 0.57, -0.12, 0.075), R('aoa', -0.72, -0.12, 0.075), R('gear', 0, -0.8, 0.1)]],
    ['gunsight', 'Gun sight: only the cross and the rounds left', [R('sight', 0, 0, 0.22), R('ammo', 0, -0.85, 0.09)]],
  ],
  screen: [
    ['numbers', 'Flight numbers', [R('airspeed-kt', -0.53, 0.72, 0.095), R('altitude-ft', 0.49, 0.72, 0.095), R('heading', 0, 0.25, 0.26, { bare: true }), R('mach', -0.6, -0.25, 0.095), R('g', 0.05, -0.25, 0.095), R('aoa', 0.62, -0.25, 0.095), R('fuel', 0, -0.72, 0.11, { bar: true })]],
    ['engine', 'Engine and fuel', [R('rpm', 0, 0.6, 0.12, { bar: true }), R('throttle', 0, 0.2, 0.12, { bar: true }), R('fuel', 0, -0.2, 0.12, { bar: true }), R('gear', -0.45, -0.7, 0.11), R('clock', 0.6, -0.7, 0.11)]],
    ['fight', 'Weapons and warnings', [R('weapon', 0, 0.65, 0.17), R('ammo', 0, 0.2, 0.24), R('missiles', -0.55, -0.35, 0.12), R('g', 0.6, -0.35, 0.12), R('warning', 0, -0.75, 0.17)]],
  ],
};

/**
 * Where a pilot looking straight ahead sees the nose's direction on the glass: [x, y] from -1 to 1 (beyond that it is off the
 * glass), or null when the glass faces away. A head-up display is 0.8 as high as it is wide.
 */
export const sightOnGlass = (item, eye) => onGlass(item, eye, [0, 0, 1]);

/** The same for any direction (right, up, forward). */
export function onGlass(item, eye, ahead) {
  const p = (item.position || [0, 0, 0]).map(Number), q = item.rotation?.length >= 4 ? item.rotation.map(Number) : [0, 0, 0, 1], size = +item.size || 0.14;
  if (!eye) return null;
  // Its own frame: the face looks along +y, 12 o'clock is +z, the pilot's right is +x.
  const back = quatConj(q), from = quatRotate(back, eye.map((v, i) => v - p[i])), way = quatRotate(back, ahead);
  if (from[1] < 0.02 || way[1] > -0.05) return null;
  const t = -from[1] / way[1];
  return [(from[0] + way[0] * t) / (size / 2), (from[2] + way[2] * t) / (size * 0.4)];
}

/** Where the glass goes, moved in its own plane, so that straight ahead is a little above its middle. */
export function linedUp(item, sight) {
  const q = item.rotation?.length >= 4 ? item.rotation.map(Number) : [0, 0, 0, 1], size = +item.size || 0.14;
  const move = quatRotate(q, [sight[0] * size / 2, 0, (sight[1] - 0.4) * size * 0.4]);
  return (item.position || [0, 0, 0]).map((v, i) => Math.round((+v + move[i]) * 1e4) / 1e4);
}

export const FONT = '"Bahnschrift", "DIN Alternate", "Roboto Condensed", "Segoe UI", sans-serif';
export const GREEN = '#73ff8c', DIM = '#1d5a2b';

/**
 * Draws the readouts on a canvas w by h, with sample values. `sight`: where straight ahead lies on the glass. In flight `live` holds the
 * readings (cockpit.js) and `seen` where the nose, the path and the horizon's four points lie on the glass.
 */
export function drawReadouts(g, w, h, readouts, sight, live = null, seen = null) {
  g.textAlign = 'center'; g.textBaseline = 'middle';
  const [sx, sy] = sight || [0, 0.4];
  const line = (x0, y0, x1, y1, lw) => { g.lineWidth = lw; g.beginPath(); g.moveTo(x0, y0); g.lineTo(x1, y1); g.stroke(); };
  const mark = (path, cx, cy, px, lw) => {
    const k = px * (path ? 0.32 : 0.7);
    g.lineWidth = lw; g.beginPath(); g.arc(cx, cy, k, 0, Math.PI * 2); g.stroke();
    if (path) { line(cx - k * 3, cy, cx - k, cy, lw); line(cx + k, cy, cx + k * 3, cy, lw); line(cx, cy - k, cx, cy - k * 2.2, lw); }
    else { g.beginPath(); g.arc(cx, cy, lw * 0.8, 0, Math.PI * 2); g.fill(); }
  };
  for (const r of readouts) {
    const px = r.size * h, x = w / 2 + r.x * w / 2, y = h / 2 - r.y * h / 2;
    g.fillStyle = g.strokeStyle = GREEN;
    g.font = `600 ${px}px ${FONT}`;
    if (live && isSymbol(r.reads)) {
      const at = p => [w / 2 + p[0] * w / 2, h / 2 - p[1] * h / 2], lw = Math.max(1, px * 0.12), p = seen?.[r.reads];
      if (r.reads === 'horizon') { if (p?.every(Boolean)) for (const [a, b] of [[p[0], p[1]], [p[2], p[3]]]) line(...at(a), ...at(b), lw); continue; }
      if (!p || Math.abs(p[0]) > 1 || Math.abs(p[1]) > 1) continue; mark(r.reads === 'path', ...at(p), px, lw); continue;
    }
    if (isSymbol(r.reads)) {
      // A little below the nose in level flight: the flight path. The horizon goes through it.
      const cx = w / 2 + sx * w / 2, cy = h / 2 - (sy - (r.reads === 'sight' ? 0 : 0.35)) * h / 2, lw = Math.max(1, px * 0.12);
      if (cx < 0 || cx > w || cy < 0 || cy > h) continue;
      if (r.reads === 'horizon') { line(cx - w * 0.24, cy, cx - w * 0.07, cy, lw); line(cx + w * 0.07, cy, cx + w * 0.24, cy, lw); continue; }
      mark(r.reads === 'path', cx, cy, px, lw);
    } else if (r.bar) {
      const n = NUMBERS[r.reads], label = r.bare ? 0 : n[1].length * px * 0.62 + px * 0.4, long = px * 5, left = x - (label + long) / 2;
      if (label) g.fillText(n[1], left + (label - px * 0.4) / 2, y);
      g.fillStyle = DIM; g.fillRect(left + label, y - px * 0.4, long, px * 0.8);
      g.fillStyle = GREEN; g.fillRect(left + label, y - px * 0.3, long * Math.max(0, Math.min(1, (live ? live[r.reads] ?? 0 : n[5]) / FULL[r.reads])), px * 0.6);
    } else g.fillText(live ? (NUMBERS[r.reads] ? readoutText(r.reads, live[r.reads], r.bare) : live.words[r.reads] || '') : sample(r), x, y);
  }
}
