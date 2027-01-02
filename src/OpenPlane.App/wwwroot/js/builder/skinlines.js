// Real skin for a painted plane: panel lines that follow each part's own frames, ribs and spars, rows of fasteners, access
// hatches, control-surface gaps, touched-up paint, oil and soot, and the service lettering of a military jet. It is drawn into
// the paint sheet, over whatever colours are there. No three.js here, so node can run it too.
import { noise } from './camo.js';
import { buildWing } from './geometry.js';
import { hasStations } from './wingstations.js';

const clamp = (v, a, b) => (v < a ? a : v > b ? b : v);
const smooth = (a, b, x) => { const t = clamp((x - a) / (b - a), 0, 1); return t * t * (3 - 2 * t); };
/** The same row of numbers for the same seed. */
export function dice(seed) { let s = (seed * 2654435761) >>> 0 || 1; return () => { s ^= s << 13; s >>>= 0; s ^= s >>> 17; s ^= s << 5; s >>>= 0; return s / 4294967296; }; }
const seedOf = text => { let h = 7; for (const c of text) h = (Math.imul(h, 31) + c.charCodeAt(0)) >>> 0; return h; };

/**
 * The panels of one part laid flat, `long` by `wide` metres. A body's `long` runs back along it and its `wide` round it (0 and 1
 * are the top, so both flanks get the same panels); a wing's run along the span and back along the chord, once for each side.
 * Gives { cols: [{ u0, u1, rows: [v...], tone: [...], hatches: [...] }] } with u in metres and v from 0 to 1.
 * `nose`: how long the radar's cover at the front is, a part of its own; `walk`: people walk on this wing's root.
 * `girth(u0, u1)`: the least and the most metres v's whole range is between two places along it: panels and hatches are made to fit there.
 */
export function panelNet({ kind, long, wide, seed = 1, panel = 0.8, gaps = [], nose = 0, walk = false, girth = null }) {
  const r = dice(seed), age = dice(seed + 101), cols = [], wing = kind === 'wing';
  const marks = nose ? [0, nose] : [0];
  while (marks[marks.length - 1] < long - panel * 0.9) marks.push(Math.min(long, marks[marks.length - 1] + panel * (0.55 + 0.95 * r())));
  marks[marks.length - 1] = long;
  const base = wing ? [0.05, 0.16, 0.33, 0.52, 0.74] : [0.045, 0.115, 0.185, 0.25, 0.315, 0.385, 0.455];
  for (let i = 0; i + 1 < marks.length; i++) {
    // Each bay keeps some of the part's long seams, so they run on and break off as on a real skin.
    const [least, most] = girth?.(marks[i], marks[i + 1]) || [wide, wide], fit = clamp(least / wide, 0.02, 1), steady = most < 1.4 * least;
    const half = wing ? 1 : 0.5, rows = [0], cover = nose && i === 0;      // the radar's cover is one smooth piece: no seams, no hatches
    for (const v of cover ? [] : base) {
      if ((v - rows[rows.length - 1]) * wide * fit < 0.13) continue;
      if (r() < (wing ? 0.72 : 0.66)) rows.push(v);
    }
    rows.push(half);
    const cells = [];
    for (let k = 0; k + 1 < rows.length; k++) {
      const w = marks[i + 1] - marks[i], h = (rows[k + 1] - rows[k]) * wide * fit, tone = (r() - 0.5) * 2, hatches = [];
      // (Where the part narrows or ends in a step a hatch would be squeezed out of shape.)
      if (!cover && steady && w > 0.3 && h > 0.24 && r() < 0.62) {
        const n = r() < 0.25 && w > 0.75 ? 2 : 1;
        for (let q = 0; q < n; q++) {
          const round = r() < 0.4, a = round ? 0.05 + 0.05 * r() : clamp(w * (0.2 + 0.35 * r()) / n, 0.1, 0.55), b = round ? a : clamp(h * (0.25 + 0.4 * r()), 0.08, 0.38);
          const u = marks[i] + w * (n === 1 ? 0.28 + 0.44 * r() : 0.27 + 0.46 * q), v = rows[k] * wide * fit + h * (0.32 + 0.36 * r());
          if (u - a / 2 < marks[i] + 0.06 || u + a / 2 > marks[i + 1] - 0.06 || v - b / 2 < rows[k] * wide * fit + 0.05 || v + b / 2 > rows[k + 1] * wide * fit - 0.05) continue;
          hatches.push({ u, v: v / fit, a: a / 2, b: b / 2 / fit, round, tone: (r() - 0.5) * 1.6, screws: r() < 0.75 });
        }
      }
      cells.push({ tone, hatches, screws: r() < 0.7 || cover, patch: r() < 0.13 && !cover ? 1 : 0 });
    }
    // Most seams are filled and painted over and hardly show; a few, where a panel comes off often, stand out and gather dirt.
    const bold = () => (age() < 0.24 ? 0.85 + 0.15 * age() : 0.16 + 0.3 * age());
    cols.push({ u0: marks[i], u1: marks[i + 1], rows, cells, bold: nose && i === 1 ? 1 : bold(), bolds: rows.map(bold), dirt: age() < 0.3 ? 0.5 + 0.5 * age() : 0 });
  }
  return { kind, long, wide, cols, gaps, nose, walk };
}

const dots = (along, gap, off, r, px) => {
  // How much of a pixel a row of screw heads covers there: `along` the row, `off` from its middle.
  const a = Math.abs(((along / gap) % 1 + 1) % 1 - 0.5) * gap, d = Math.hypot(a, off);
  return clamp((r - d) / px + 0.5, 0, 1) * Math.min(1, (2 * r / px) ** 1.2);
};

/**
 * What the skin looks like at a place of a net: `out` gets { line, screw, tone, smear }. u in metres, v 0..1 across the whole part
 * (a wing: its upper side below 0.5), pu and pv metres for a pixel each way, wideHere: how many metres v's whole range is there.
 */
export function skinAt(net, u, v, pu, pv, wideHere, o, out) {
  const wing = net.kind === 'wing', side = wing ? (v < 0.5 ? 0 : 1) : v > 0.5 ? 1 : 0;
  let q = wing ? clamp((side ? v - 0.51 : v) / 0.49, 0, 1) : side ? 1 - v : v;
  if (wing) wideHere *= 0.49;
  const cols = net.cols;
  let lo = 0, hi = cols.length - 1;
  while (lo < hi) { const m = (lo + hi + 1) >> 1; if (cols[m].u0 <= u) lo = m; else hi = m - 1; }
  const c = cols[lo], px = Math.max(pu, pv, 1e-4);
  let k = 0; while (k + 2 < c.rows.length && c.rows[k + 1] <= q) k++;
  const cell = c.cells[k], half = o.line / 2;
  const dl = u - c.u0, dr = c.u1 - u, du = Math.min(lo ? dl : 9, lo < cols.length - 1 ? dr : 9);
  const dt = (q - c.rows[k]) * wideHere, db = (c.rows[k + 1] - q) * wideHere, dv = Math.min(k || !wing ? dt : 9, k + 2 < c.rows.length || !wing ? db : 9);
  // The line down the middle of a body's back and belly is left out now and then: skins wrap over it.
  const mid = !wing && ((k === 0 && dt <= db) || (k + 2 === c.rows.length && db < dt)) && cell.screws;
  const cover = d => clamp((half - d) / px + 0.5, 0, 1) * Math.min(1, o.line / px);
  // Where a part gets thin its long seams would crowd together: they end there, as the panels do.
  const beside = dt <= db ? (k ? c.rows[k] - c.rows[k - 1] : 9) : (k + 2 < c.rows.length ? c.rows[k + 2] - c.rows[k + 1] : 9);
  const room = clamp((Math.min(c.rows[k + 1] - c.rows[k], beside) * wideHere - 0.09) / 0.1, 0, 1);
  const seamU = cover(du), seamV = mid ? 0 : cover(dv) * room, boldU = dl <= dr ? c.bold : cols[Math.min(lo + 1, cols.length - 1)].bold, boldV = dt <= db ? c.bolds[k] : c.bolds[k + 1];
  let line = Math.max(seamU, seamV), bold = Math.max(seamU * boldU, seamV * boldV) / (line || 1), screw = 0, tone = cell.tone, smear = 0;
  if (cell.screws && o.screws) {
    const inn = 0.022;
    if (dv > 0.05) screw = Math.max(screw, dots(q * wideHere, o.pitch, du - inn, o.screw, px));
    if (du > 0.05 && !mid) screw = Math.max(screw, dots(u, o.pitch, dv - inn, o.screw, px) * room);
  }
  const vm = q * net.wide, k2 = wideHere / net.wide;
  for (const h of cell.hatches) {
    const x = Math.abs(u - h.u), y = Math.abs(vm - h.v) * k2, hb = h.b * k2;
    if (x > h.a + 0.05 || y > hb + 0.05) continue;
    const cr = h.round ? h.a : 0.028, qx = x - h.a + cr, qy = y - (h.round ? h.a : hb) + cr;
    const d = Math.hypot(Math.max(qx, 0), Math.max(qy, 0)) + Math.min(Math.max(qx, qy), 0) - cr;
    const rim = cover(Math.abs(d));
    if (rim > line) { line = rim; bold = 0.55; }
    if (d < 0) tone = tone * 0.4 + h.tone;
    if (h.screws && o.screws && d < 0) screw = Math.max(screw, h.round ? dots(Math.atan2(vm - h.v, u - h.u) * h.a, o.pitch * 0.8, d + 0.016, o.screw, px) : dots(qx > qy ? vm : u, o.pitch, d + 0.016, o.screw, px));
  }
  // Gaps of moving surfaces: [u0, u1, v0, v1] in the net's own measure, drawn wide and dark.
  for (const g of net.gaps) {
    if (g.side !== undefined && g.side !== side) continue;
    const x0 = u - g.u0, x1 = g.u1 - u, y0 = (q - g.v0) * wideHere, y1 = (g.v1 - q) * wideHere, inside = Math.min(x0, x1, y0, y1);
    if (inside < -0.03) continue;
    const cut = clamp((0.006 - Math.abs(inside)) / px + 0.5, 0, 1) * Math.min(1, 0.012 / px) * 1.25;
    if (cut > line * bold) { line = Math.max(line, cut); bold = 1; }
  }
  // Oil and dust gather behind the seams that are opened often (the air runs back along a body, across a wing).
  smear = c.dirt * Math.exp(-(wing ? dt : dl) / 0.11) * (wing ? c.bolds[k] : c.bold);
  // The edges a wing is finished with: the leading edge, and the tip. Both meet the skin at a clean line.
  let edge = 0, foot = 0;
  if (wing && net.long > 0.8) {
    const band = Math.min(0.16, 0.05 * wideHere + 0.03), fromTip = net.long - u, tip = Math.min(0.2, net.long * 0.07);
    edge = Math.max(clamp((band - q * wideHere) / px + 0.5, 0, 1), clamp((tip - fromTip) / px + 0.5, 0, 1));
    const rim = Math.max(cover(Math.abs(q * wideHere - band)) * (fromTip > tip ? 1 : 0), cover(Math.abs(fromTip - tip)) * (q * wideHere > band ? 1 : 0));
    if (rim > line * bold) { line = Math.max(line, rim); bold = 0.8; }
    if (net.walk && !side) foot = smooth(1.5, 0.1, u) * smooth(0.12, 0.3, q) * smooth(0.85, 0.6, q);
  }
  out.wing = wing ? 1 : 0; out.front = wing ? q * wideHere : u; out.back = wing ? (1 - q) * wideHere : net.long - u;
  out.line = line; out.bold = bold; out.screw = screw * (0.35 + 0.65 * bold); out.tone = tone; out.smear = smear; out.patch = cell.patch; out.edge = edge; out.foot = foot; out.nose = net.nose ? clamp((net.nose - u) / px + 0.5, 0, 1) : 0;
  return out;
}

export const USUAL = { line: 0.0055, screw: 0.0042, pitch: 0.042, screws: true, dark: 0.55, tone: 0.022, wear: 1, panel: 0.8, seed: 1 };

/** The nets of every painted part: key -> net. `size(key)` gives the part's { long, wide } in metres; wings bring their surfaces' gaps. */
export function netsFor(spec, size, o = USUAL) {
  const nets = new Map();
  for (const f of spec.fuselages || []) {
    const s = size(`fuselage:${f.id}`);
    // The body the pilot sits in ends in a radar's cover, unless it is open in front or too small for one.
    const nose = f === (spec.fuselages || [])[0] && !f.open_nose && !f.glass && s?.long > 6 ? clamp(s.long * 0.085, 0.7, 1.7) : 0;
    if (s && f.kind !== 'mesh') nets.set(`fuselage:${f.id}`, panelNet({ kind: 'body', ...s, seed: o.seed + seedOf(f.id), panel: o.panel, nose }));
  }
  for (const w of spec.wings || []) {
    const s = size(`wing:${w.id}`);
    if (!s || w.kind === 'panels') continue;
    const gaps = (w.surfaces || []).map(x => {
      const c = (x.chord_pct ?? 25) / 100, lead = x.edge === 'leading';
      return { u0: s.long * (x.from_pct ?? 0) / 100, u1: s.long * (x.to_pct ?? 100) / 100, v0: lead ? -1 : 1 - c, v1: lead ? c : 2 };
    });
    nets.set(`wing:${w.id}`, panelNet({ kind: 'wing', long: s.long, wide: s.wide, seed: o.seed + seedOf(w.id), panel: o.panel * 0.85, gaps, girth: s.girth, walk: s.long > 3 && Math.abs(w.dihedral_deg || 0) < 25 && !w.vertical }));
  }
  return nets;
}

/** How bright the drawn lines leave the paint (1: as it was): seams, screws, and the panels' own slightly different greys. */
export function lineShade(s, o) {
  let k = 1 + s.tone * o.tone;
  if (s.edge > 0) k *= 1 - 0.17 * s.edge;
  if (s.nose > 0) k *= 1 - 0.09 * s.nose;
  return k * (1 - s.line * (s.bold ?? 1) * o.dark) * (1 - s.screw * 0.26);
}

/** How deep the skin is cut there, 0..1: what the light catches. */
export const lineDepth = s => Math.min(1, Math.max(s.line * (0.45 + 0.55 * (s.bold ?? 1)), s.screw * 0.45));

/** What weather and use do to the paint: `out` gets how bright they leave its red, green and blue. `hot`: soot, 0..1; `up`: how much the skin faces the sky. */
export function wearShade(out, s, x, y, z, up, hot, o) {
  const w = o.wear;
  let k = 1;
  // Paint fades unevenly: wide soft clouds, smaller ones in them, and a grain that keeps it from looking like plastic.
  k += ((noise(x * 0.9 + 3, y * 0.9, z * 0.55, 11) - 0.5) * 0.13 + (noise(x * 3.1, y * 3.1, z * 1.7, 23) - 0.5) * 0.075 + (noise(x * 24, y * 24, z * 19, 31) - 0.5) * 0.022) * w;
  // Rubbed and touched up by hand: blots of fresher, darker paint that keep to no seam, most where people work on it.
  const blot = smooth(0.6, 0.67, noise(x * 2.3 + 9, y * 2.3, z * 1.3, 91) * 0.75 + noise(x * 8, y * 8, z * 5, 17) * 0.25);
  k -= blot * 0.055 * w;
  if (s.patch) k -= 0.03 * w;
  k *= 1 - s.smear * 0.2 * w * (0.3 + 0.7 * noise(x * 9, y * 9, z * 4, 5));
  // Here and there oil has run back with the air, wide and soft.
  const streak = smooth(0.66, 0.9, noise(x * 6.5, y * 6.5, z * 0.4, 41)) * smooth(0.45, 0.7, noise(x * 0.8, y * 0.8, z * 0.6, 57));
  k *= 1 - streak * 0.11 * w * (up < 0.2 ? 1.3 : 0.7);
  if (s.foot > 0) k *= 1 - s.foot * 0.17 * w * smooth(0.35, 0.7, noise(x * 5, y * 5, z * 5, 63));
  if (hot > 0) k *= 1 - 0.6 * hot * (0.55 + 0.45 * noise(x * 4, y * 4, z * 0.8, 77));
  // Old oil is brown, not grey.
  const brown = (s.smear * 0.04 + streak * 0.03 + hot * 0.06) * w;
  out[0] = k; out[1] = k * (1 - brown * 0.45); out[2] = k * (1 - brown);
  return out;
}

/** Turns a colour into the same paint with the skin and its wear drawn on it. */
export function shadeSkin(c, s, x, y, z, up, hot, o) {
  const k = lineShade(s, o), w = wearShade([1, 1, 1], s, x, y, z, up, hot, o);
  for (let i = 0; i < 3; i++) c[i] = clamp(c[i] * k * w[i], 0, 255);
  return c;
}

/**
 * The service lettering of a combat plane, found from its parts: { text or sign, at (a point of the skin), normal, up, h (metres
 * high), color }. `hit(origin, direction)` finds the skin.
 */
export function serviceMarks(spec, hit, { color = '#23272b', number = '05', unit = 'MP', badge = false, fine = Infinity } = {}) {
  const out = [], red = '#8f2a22', type = /^[A-Z]{1,4}-?\d{1,3}[A-Z]?\b/i.exec(spec.name || '')?.[0].toUpperCase();   // the plane's own designation, as far as its name has one
  // Details on the skin, such as a gun's mouth: lettering moves down past them instead of running over them.
  const fitted = (spec.shapes || []).filter(s => !s.interior && Array.isArray(s.vertices) && s.vertices.length).map(s => {
    const p = s.position || [0, 0, 0], k = s.scale || [1, 1, 1];
    const reach = [0, 1, 2].map(i => Math.max(...s.vertices.map(v => Math.abs(v[i] * k[i]))));
    return { x: Math.abs(p[0]), y: p[1], z: p[2], long: reach[2], wide: Math.max(reach[0], reach[1]) };
  }).filter(s => s.long < 1);
  const inTheWay = (at, h, long) => fitted.some(s => Math.abs(Math.abs(at[0]) - s.x) < s.wide + 0.15 && Math.abs(at[1] - s.y) < s.wide + h / 2 + 0.02 && Math.abs(at[2] - s.z) < s.long + long / 2);
  // A big sign or number on a sharp edge would fold over it: it moves up or down, whichever is nearer, to where the skin is flat enough from one
  // end of it to the other (the edge ahead of a wing climbs across a long line of words) and no detail is in the way, or to the best place there is.
  const flat = (z, y, tall, long, key, from) => {
    // A thin edge may lie between the sign's rim and its middle: looked at every 4 cm.
    const n = hit([from, y, z], [-1, 0, 0])?.normal, rows = Math.max(2, Math.ceil(tall / 0.04));
    let least = n ? 1 : -1;
    for (const e of [0, 0.5, -0.5]) for (let i = 0; i <= rows && least > -1; i++) { const p = hit([from, y + (i / rows - 0.5) * tall, z + e * long], [-1, 0, 0]); least = Math.min(least, p && p.key === key ? p.normal[0] * n[0] + p.normal[1] * n[1] + p.normal[2] * n[2] : -1); }
    return least;
  };
  const side = (z, y, opts, top = Infinity, from = 4) => {   // top: nothing of it above this height (the canopy would lie over it); from: how far out to look from
    const tall = opts.h || 0.05, long = opts.text ? Math.max(...opts.text.split('|').map(t => t.length)) * tall / opts.text.split('|').length * 0.75 : tall;
    let h = hit([from, y, z], [-1, 0, 0]);
    if (h && tall > 0.1) {
      const good = v => { const p = v + tall / 2 <= top && hit([from, v, z], [-1, 0, 0]); return p ? flat(z, v, tall, long, h.key, from) - (inTheWay(p.point, tall, long) ? 1 : 0) : -2; };
      let best = good(y), to = y;
      for (let off = 0.03; off < 0.5 && best <= 0.9; off += 0.03) for (const v of [y + off, y - off]) { const f = good(v); if (f > best + 0.02) { best = f; to = v; } if (best > 0.9) break; }
      if (to !== y) h = hit([from, to, z], [-1, 0, 0]);
    } else for (let down = 0.04; h && down <= 0.32 && inTheWay(h.point, tall, long); down += 0.04) h = hit([from, y - down, z], [-1, 0, 0]);
    if (h && Math.abs(h.normal[0]) > 0.25) out.push({ at: h.point, normal: h.normal, up: [0, 1, 0], h: 0.05, color, mirror: true, ...opts });
  };
  // From above: a place where the whole line lies on one flat piece of skin, up to 40 cm further out (not across the foot of a fin), or none.
  const level = (x, z, { h = 0.05, text = '' }) => {
    const rows = text.split('|'), wide = Math.max(...rows.map(t => t.length)) * h / rows.length * 0.375;
    const p = [[0, 0], [-wide, 0], [wide, 0], [-wide / 2, 0], [wide / 2, 0]].map(([a]) => hit([x + a, 5, z], [0, -1, 0]));
    return p[0] && p.every(q => q && q.normal[0] * p[0].normal[0] + q.normal[1] * p[0].normal[1] + q.normal[2] * p[0].normal[2] > 0.9 && Math.abs(q.point[1] - p[0].point[1]) < 0.03 + wide * 0.8) ? p[0] : null;
  };
  const top = (x, z, opts) => { let h = null; for (let out = 0; out < 0.41 && !h; out += 0.05) h = level(x + Math.sign(x) * out, z, opts); if (h) out.push({ at: h.point, normal: h.normal, up: [0, 0, 1], h: 0.05, color, mirror: true, ...opts }); };
  const under = (x, z, opts) => { const h = hit([x, -5, z], [0, 1, 0]); if (h) out.push({ at: h.point, normal: h.normal, up: [0, 0, 1], h: 0.05, color, mirror: true, ...opts }); };
  const c = spec.cockpit, eye = c?.eye || (c && [c.position[0], c.position[1] + 0.7, c.position[2]]);
  if (eye) {
    // Counted from the body's edge beside the pilot, wherever they sit.
    const rim = hit([0.4, eye[1], eye[2]], [0, -1, 0]), edge = rim && rim.point[1] > eye[1] - 0.9 ? rim.point[1] : eye[1] - 0.5;
    side(eye[2] + 0.55, edge - 0.12, { sign: 'rescue', h: 0.16, color: '#c9a227' }, edge);
    side(eye[2] + 0.02, edge - 0.10, { sign: 'seat', h: 0.20, color: red }, edge);
    side(eye[2] - 0.55, edge - 0.12, { text: 'CANOPY JETTISON|PUSH TO OPEN DOOR|PULL HANDLE 2 M', h: 0.13 }, edge);
    // The squadron's badge, if it has one, stands below the windscreen.
    if (badge) side(eye[2] + 1.45, edge - 0.27, { sign: 'badge', h: 0.30, color: '#1c2b47' }, edge - 0.06); else side(eye[2] + 1.35, edge - 0.30, { text: 'NO STEP', h: 0.045 });
    side(eye[2] + 2.0, edge - 0.55, { text: 'STATIC PORT|KEEP CLEAN|DO NOT PAINT', h: 0.085 });
    if (spec.sensors?.radar !== false) side(eye[2] + 2.85, edge - 0.62, { text: 'CAUTION|RADIATION HAZARD', h: 0.07, color: red });
    side(eye[2] + 0.95, edge - 0.55, { text: number, h: 0.34, bold: true });
  }
  for (const w of spec.wings || []) {
    const root = w.root, sweep = Math.tan((w.sweep_deg || 0) * Math.PI / 180), a = (w.dihedral_deg || 0) * Math.PI / 180;
    if (!root || !w.span) continue;
    const chord = s => w.root_chord + (w.tip_chord - w.root_chord) * s;
    // A wing with points along it has its own outline: a share of its length lies on one of its panels.
    const pieces = hasStations(w) ? buildWing(w).filter(p => !/ \(left\)$/.test(p.name || '')) : null, mid = (p, end) => [0, 1, 2].map(k => (p[`${end}_leading`][k] + p[`${end}_trailing`][k]) / 2);
    const longs = pieces?.map(p => { const a = mid(p, 'root'), b = mid(p, 'tip'); return Math.hypot(b[0] - a[0], b[1] - a[1]); }), whole = longs?.reduce((t, v) => t + v, 0);
    const onPiece = (s, f) => {
      let i = 0, left = s * whole; while (i + 1 < pieces.length && left > longs[i]) left -= longs[i++];
      const p = pieces[i], t = left / Math.max(1e-6, longs[i]), at = end => p.root_leading.map((_, k) => { const a = p[`root_${end}`][k]; return a + (p[`tip_${end}`][k] - a) * t; }), a = at('leading'), b = at('trailing');
      return a.map((v, k) => v + (b[k] - v) * f);
    };
    if (Math.abs(w.dihedral_deg || 0) < 25 && !w.vertical) {
      const at = (s, f) => { if (pieces) { const q = onPiece(s, f); return [q[0], q[2]]; } return [root[0] + w.span * s * Math.cos(a), root[2] - w.span * s * sweep - chord(s) * f]; };
      for (const s of [0.2, 0.55, 0.85]) { const [x, z] = at(s, 0.66); top(x, z, { text: 'NO STEP', h: 0.05 }); }
      for (const s of [0.3, 0.7]) { const [x, z] = at(s, 0.86); top(x, z, { text: 'NO PUSH', h: 0.045 }); }
      if (w.span > 3) { let [x, z] = at(0.12, 0.35); top(x, z, { text: 'FUEL JP-8|PRESSURE FILL', h: 0.09 }); [x, z] = at(0.5, 0.4); under(x, z, { text: 'HOIST POINT', h: 0.045 }); [x, z] = at(0.32, 0.5); under(x, z, { text: 'JACK HERE|MAX 90 KN', h: 0.09, color: red }); }
    } else {
      // A fin: the unit's letters, the number and the maker's plate on its outer side.
      const t = w.vertical ? Math.PI / 2 - Math.abs(a) : Math.abs(a), sy = Math.sign(w.dihedral_deg || 1) * (w.vertical && w.dihedral_deg < 0 ? -1 : 1);
      const at = (s, f) => pieces ? onPiece(s, f) : [root[0] + w.span * s * Math.cos(t), root[1] + w.span * s * Math.sin(t) * sy, root[2] - w.span * s * sweep - chord(s) * f];
      if (w.span < 1.5) continue;
      const mark = (s, f, o) => {
        const p = at(s, f), n = [Math.sin(t), -Math.cos(t) * sy, 0], h = hit(p.map((v, i) => v + n[i] * 0.8), n.map(v => -v));
        if (h) out.push({ at: h.point, normal: h.normal, up: [0, 1, 0], h: 0.05, color, mirror: true, ...o });
      };
      // (On a small fin the letters are smaller, and far enough back to stay off its leading edge.)
      const c = chord(0.56), h = Math.min(0.52, 0.36 * c); mark(0.56, Math.min(0.5, Math.max(0.36, (h * 0.62 + sweep * h / 2 + 0.05) / c)), { text: unit, h, bold: true }); mark(0.31, 0.42, { text: `${type ? type + '|' : ''}${number.padStart(4, '0')}`, h: type ? 0.24 : 0.12 }); mark(0.2, 0.85, { text: 'NO PUSH', h: 0.045 });
    }
  }
  const props = (spec.engines || []).length > 0 && spec.engines.every(e => e.type === 'prop');
  for (const e of spec.engines || []) {
    const [x, y, z] = e.position;
    // (A propeller's engine has its doors and its heat behind it in the cowl, and the danger is ahead.)
    if (e.type === 'prop') { if (Math.abs(x) < 0.3) side(z - 0.95, y - 0.14, { sign: 'propeller', h: 0.12, color: red }); under(x + 0.05, z - 1.5, { text: 'ENGINE ACCESS|OPEN BEFORE RUN', h: 0.09 }); continue; }
    under(x + 0.05, z + 1.9, { text: 'ENGINE ACCESS|OPEN BEFORE RUN', h: 0.09 }); under(x + 0.3, z + 0.7, { text: 'HOT', h: 0.07, color: red }); top(x + 0.1, z + 1.3, { text: 'FIRE ACCESS', h: 0.05, color: red });
  }
  for (const f of spec.fuselages || []) {
    if (!f.open_nose || !(f.rings || []).length) continue;
    const r = f.rings.reduce((p, q) => (q.z > p.z ? q : p)), back = Math.min(0, ...(r.points || []).map(p => p[2] || 0)), z = r.z + f.position[2] + Math.min(-0.75, back - 0.3), ys = (r.points || []).map(p => p[1]), y = r.y + f.position[1] + (ys.length ? (Math.min(...ys) + Math.max(...ys)) / 2 : 0);
    // (Looked at from beyond the duct's own outer wall: from nearer, an engine far out on the wing would get them on the cone inside it.)
    const wall = Math.abs(f.position[0]) + Math.max(0, ...f.rings.map(q => (q.points?.length ? Math.max(...q.points.map(p => Math.abs(p[0]))) : (q.width || 0) / 2))), from = Math.max(4, wall + 0.5);
    if (!props) side(z, y + 0.1, { sign: 'intake', h: 0.2, color: red }, Infinity, from); side(z - 1.5, y, { text: 'GROUND HERE', h: 0.045 }, Infinity, from);
  }
  for (const g of spec.gear || []) under(g.position[0], g.position[2] + 0.35, { text: g.kind === 'nose' ? 'TIRE 2.4 MPA' : 'TIRE 2.1 MPA|N2 ONLY', h: g.kind === 'nose' ? 0.045 : 0.09 });
  return readable(out, fine);
}

/**
 * Only lettering that can be read on a sheet with `fine` pixels a metre: letters of fewer than 16 pixels are made larger, by half at most, and words that
 * stay under 13 pixels are left out (on the plane they would be a smear).
 */
export function readable(marks, fine) {
  return marks.flatMap(m => { const px = m.text ? m.h / m.text.split('|').length * fine : 99, k = px < 16 ? Math.min(1.5, 16 / px) : 1; return px * k < 13 ? [] : k > 1 ? [{ ...m, h: m.h * k }] : [m]; });
}

/** Draws a mark: { canvas, ratio (width for a height of 1) }. `make(w, h)` gives a canvas. */
export function drawMark(m, make, high = 128) {
  const font = m.bold ? "900 {}px 'Arial Narrow', 'Bahnschrift', Impact, sans-serif" : "700 {}px 'Bahnschrift', 'Arial Narrow', Arial, sans-serif";
  if (m.text) {
    const rows = m.text.split('|'), line = high / rows.length, probe = make(8, 8).getContext('2d');
    probe.font = font.replace('{}', (line * 0.96).toFixed(1));
    const wide = Math.ceil(Math.max(...rows.map(t => probe.measureText(t).width)) + line * 0.3), c = make(wide, high), g = c.getContext('2d');
    g.font = probe.font; g.fillStyle = m.color; g.textAlign = 'center'; g.textBaseline = 'middle';
    rows.forEach((t, i) => g.fillText(t, wide / 2, line * (i + 0.54)));
    return { canvas: c, ratio: wide / high };
  }
  const say = (g, t, x, y, px, col) => { g.font = font.replace('{}', px); g.fillStyle = col; g.textAlign = 'center'; g.textBaseline = 'middle'; g.fillText(t, x, y); };
  if (m.sign === 'rescue') {
    const w = high * 2.6, c = make(Math.round(w), high), g = c.getContext('2d');
    g.fillStyle = m.color; g.beginPath(); g.moveTo(w - 2, high * 0.5); g.lineTo(w * 0.74, 2); g.lineTo(w * 0.74, high * 0.22); g.lineTo(2, high * 0.22); g.lineTo(2, high * 0.78); g.lineTo(w * 0.74, high * 0.78); g.lineTo(w * 0.74, high - 2); g.fill();
    say(g, 'RESCUE', w * 0.41, high * 0.52, high * 0.42, '#16181a');
    return { canvas: c, ratio: 2.6 };
  }
  if (m.sign === 'seat') {
    const w = high * 1.15, c = make(Math.round(w), high), g = c.getContext('2d');
    g.fillStyle = m.color; g.beginPath(); g.moveTo(2, 2); g.lineTo(w - 2, 2); g.lineTo(w / 2, high - 2); g.fill();
    say(g, 'DANGER', w / 2, high * 0.16, high * 0.17, '#e8e6df'); say(g, 'EJECTION', w / 2, high * 0.34, high * 0.115, '#e8e6df'); say(g, 'SEAT', w / 2, high * 0.48, high * 0.115, '#e8e6df');
    return { canvas: c, ratio: 1.15 };
  }
  if (m.sign === 'badge') {
    // A training squadron's badge of our own: a small round bird with its tail up, over two lines of air, looking ahead on both sides.
    const c = make(high, high), g = c.getContext('2d'), s = high / 100, light = '#e9ebe8', warm = '#8a4a22', disc = (x, y, r, col) => { g.fillStyle = col; g.beginPath(); g.arc(x, y, r, 0, Math.PI * 2); g.fill(); };
    if (m.flip) { g.translate(high, 0); g.scale(-1, 1); }
    g.scale(s, s); disc(50, 50, 49, m.color); disc(50, 50, 45, light); disc(50, 50, 41.5, m.color); disc(50, 50, 39, '#8fb4cc');
    g.strokeStyle = light; g.lineWidth = 3; g.lineCap = 'round';
    for (const [x, y, w] of [[18, 70, 44], [30, 78, 36]]) { g.beginPath(); g.moveTo(x, y); g.lineTo(x + w, y); g.stroke(); }
    g.fillStyle = warm; g.beginPath(); g.moveTo(34, 50); g.lineTo(17, 24); g.lineTo(28, 21); g.lineTo(44, 42); g.fill();            // the tail, cocked up
    g.beginPath(); g.ellipse(49, 52, 20, 14.5, -0.12, 0, Math.PI * 2); g.fill(); disc(65, 41, 10.5, warm);                      // body and head
    g.fillStyle = '#f0d9b0'; g.beginPath(); g.ellipse(55, 57, 12, 8, -0.25, 0, Math.PI * 2); g.fill();                         // the pale breast
    g.fillStyle = '#5b2f14'; g.beginPath(); g.moveTo(55, 47); g.quadraticCurveTo(42, 40, 27, 53); g.quadraticCurveTo(42, 60, 55, 47); g.fill();   // the wing
    g.fillStyle = '#23272b'; g.beginPath(); g.moveTo(74, 37.5); g.lineTo(87, 38); g.lineTo(74.5, 42.5); g.fill();                  // the beak
    g.strokeStyle = '#f0d9b0'; g.lineWidth = 2; g.beginPath(); g.moveTo(59, 36); g.lineTo(71, 35.5); g.stroke(); disc(68, 39.5, 1.9, '#16181a');
    g.strokeStyle = '#23272b'; g.lineWidth = 2; for (const x of [47, 54]) { g.beginPath(); g.moveTo(x, 65); g.lineTo(x - 1, 70); g.stroke(); }
    return { canvas: c, ratio: 1 };
  }
  // A jet intake or a propeller: the warning in a frame with an arrow at it.
  const w = high * 2.1, c = make(Math.round(w), high), g = c.getContext('2d');
  g.fillStyle = m.color; g.beginPath(); g.moveTo(2, 2); g.lineTo(w * 0.8, 2); g.lineTo(w - 2, high / 2); g.lineTo(w * 0.8, high - 2); g.lineTo(2, high - 2); g.fill();
  say(g, 'DANGER', w * 0.42, high * 0.34, high * 0.30, '#e8e6df'); say(g, m.sign === 'propeller' ? 'PROPELLER' : 'JET INTAKE', w * 0.42, high * 0.68, high * 0.24, '#e8e6df');
  return { canvas: c, ratio: 2.1 };
}

/**
 * Rows with fewer shades, so that they pack smaller. The brightness is stepped, and how far red and blue are from green is stepped by
 * itself: stepping the three alone would turn a soft grey into bands of pink and green.
 */
export function fewerShades({ w, h, raw }, step) {
  const near = v => Math.round(v / step) * step, out = raw.slice(), top = v => (v < 0 ? 0 : v > 255 ? 255 : v);
  for (let y = 0; y < h; y++) for (let x = y * (w * 4 + 1) + 1, e = x + w * 4; x < e; x += 4) {
    const g = near(raw[x + 1]);
    out[x] = top(g + near(raw[x] - raw[x + 1])); out[x + 1] = top(g); out[x + 2] = top(g + near(raw[x + 2] - raw[x + 1]));
  }
  return out;
}
