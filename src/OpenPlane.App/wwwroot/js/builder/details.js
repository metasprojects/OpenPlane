// Ready-made details for the skin: aerials, scoops, probes, louvres. Each is a free-form shape standing on y = 0 with its front towards +z, so
// "Put on the skin" sets it down the right way, and it can be reshaped, scaled and painted like any other shape. Metres.
import { newId, newMaterialId, paletteOf } from './parts.js';
import { vec } from './geometry.js';
import { remake } from './recipes.js';

const SINK = -0.01;                 // how far the foot goes into the skin, so no gap shows on a curved one
const cross = (a, b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];

/** Joins closed pieces into one shape, each turned so its faces point outwards. */
export function solid(...pieces) {
  const vertices = [], faces = [];
  for (const p of pieces.flat(3)) {
    let six = 0;
    for (const f of p.faces) for (let k = 1; k + 1 < f.length; k++) six += vec.dot(p.vertices[f[0]], cross(p.vertices[f[k]], p.vertices[f[k + 1]]));
    const at = vertices.length;
    vertices.push(...p.vertices.map(v => v.map(x => Math.round(x * 1e5) / 1e5)));
    for (const f of p.faces) faces.push((six < 0 ? [...f].reverse() : f).map(i => i + at));
  }
  return { vertices, faces };
}

/** Several groups of closed pieces in one shape, each [pieces, look]: the look of a group is one of LOOKS, or null for the plane's own paint. */
function mixed(...groups) {
  const out = { vertices: [], faces: [], looks: [] };
  for (const [pieces, look] of groups) {
    const s = solid(...pieces), at = out.vertices.length;
    out.vertices.push(...s.vertices); out.faces.push(...s.faces.map(f => f.map(i => i + at))); out.looks.push(...s.faces.map(() => look));
  }
  return out;
}

/** A skin over rings with the same number of points, closed at both ends. A ring of one point makes a tip. */
export function loft(rings) {
  const vertices = [], faces = [], at = rings.map(r => { const i = vertices.length; vertices.push(...r); return i; });
  const n = Math.max(...rings.map(r => r.length));
  for (let j = 0; j + 1 < rings.length; j++)
    for (let k = 0; k < n; k++) {
      const m = (k + 1) % n, A = rings[j].length === 1, B = rings[j + 1].length === 1;
      if (A) faces.push([at[j], at[j + 1] + m, at[j + 1] + k]);
      else if (B) faces.push([at[j] + k, at[j] + m, at[j + 1]]);
      else faces.push([at[j] + k, at[j] + m, at[j + 1] + m, at[j + 1] + k]);
    }
  const last = rings.length - 1;
  if (rings[0].length > 1) faces.push(rings[0].map((_, k) => at[0] + k).reverse());
  if (rings[last].length > 1) faces.push(rings[last].map((_, k) => at[last] + k));
  return { vertices, faces };
}

const box = (c, s) => loft([-1, 1].map(z => [[-1, -1], [1, -1], [1, 1], [-1, 1]].map(([x, y]) => [c[0] + x * s[0] / 2, c[1] + y * s[1] / 2, c[2] + z * s[2] / 2])));
/** A flat plate from its side view: [z, y] points. */
const plate = (side, thick, x = 0) => loft([-1, 1].map(s => side.map(([z, y]) => [x + s * thick / 2, y, z])));
/** A round (or oval) tube along a path of [x, y, z, radius]. */
function tube(path, sides = 10) {
  return loft(path.map(([x, y, z, r], i) => {
    const a = path[Math.max(0, i - 1)], b = path[Math.min(path.length - 1, i + 1)], d = vec.norm([b[0] - a[0], b[1] - a[1], b[2] - a[2]]);
    const u = vec.norm(cross(Math.abs(d[0]) < 0.9 ? [1, 0, 0] : [0, 1, 0], d)), v = cross(d, u);
    return Array.from({ length: sides }, (_, k) => { const t = k / sides * 2 * Math.PI, c = Math.cos(t) * r, s = Math.sin(t) * r; return [x + u[0] * c + v[0] * s, y + u[1] * c + v[1] * s, z + u[2] * c + v[2] * s]; });
  }));
}
/** A thin wing-like blade standing up: levels of [y, front z, back z, thickness]. */
const blade = levels => loft(levels.map(([y, f, b, t]) => [[0, f], [t / 2, f - (f - b) * 0.3], [t / 2 * 0.7, f - (f - b) * 0.7], [0, b], [-t / 2 * 0.7, f - (f - b) * 0.7], [-t / 2, f - (f - b) * 0.3]].map(([x, z]) => [x, y, z])));
/** Something round turned about the upright: [radius, y] from the bottom up; a radius of 0 makes a tip. */
const turned = (side, sides = 16, c = [0, 0, 0]) => loft(side.map(([r, y]) => (r === 0 ? [[c[0], c[1] + y, c[2]]]
  : Array.from({ length: sides }, (_, k) => { const t = k / sides * 2 * Math.PI; return [c[0] + Math.cos(t) * r, c[1] + y, c[2] + Math.sin(t) * r]; }))));
/** A half-round section across the plane, flat at the bottom: width, height, at z. */
function arch(w, h, z, n = 12, low = SINK) {
  const top = Array.from({ length: n + 1 }, (_, k) => { const t = Math.PI * (1 - k / n); return [Math.cos(t) * w / 2, low + Math.sin(t) * (h - low), z]; });
  return top;
}

const blister = (length, w, h) => loft([[[0, SINK, length / 2]], ...[-0.9, -0.7, -0.4, 0, 0.4, 0.7, 0.9].map(t => { const s = Math.sqrt(1 - t * t); return arch(w * s, SINK + (h - SINK) * s, -t * length / 2); }), [[0, SINK, -length / 2]]]);

function scoop() {
  const W = 0.3, H = 0.17, wall = 0.014, inner = z => arch(W - 2 * wall, H - wall, z, 12, SINK + wall);
  return loft([[[0, SINK, -0.55]], arch(W * 0.45, H * 0.3, -0.42), arch(W * 0.8, H * 0.72, -0.2), arch(W * 0.97, H * 0.96, 0), arch(W, H, 0.16), inner(0.17), inner(-0.02), arch(W * 0.6, H * 0.6, -0.12, 12, SINK + wall)]);
}

const row = (n, gap, make) => Array.from({ length: n }, (_, i) => make((i - (n - 1) / 2) * gap, i));
/** One small fin standing at x, turned by deg about the upright. */
function vane(x, deg) {
  const c = Math.cos(deg * Math.PI / 180), s = Math.sin(deg * Math.PI / 180), p = plate([[0.03, SINK], [0.0, 0.028], [-0.03, 0.03], [-0.03, SINK]], 0.003);
  return { ...p, vertices: p.vertices.map(([px, y, z]) => [x + px * c + z * s, y, z * c - px * s]) };
}

/** One of a boarding step's two posts. */
const post = x => { const p = blade([[SINK, 0.03, -0.03, 0.016], [0.13, 0.018, -0.024, 0.013]]); return { ...p, vertices: p.vertices.map(([a, y, z]) => [a + x, y, z]) }; };

/** A hollow exhaust stub leaving the skin upwards and back. */
function stub(z) {
  const at = (t, r) => { const y = SINK + t * 0.13, zz = z - t * t * 0.13, a = t * 0.9; return Array.from({ length: 10 }, (_, k) => { const q = k / 10 * 2 * Math.PI, u = Math.sin(q) * r * 1.35; return [Math.cos(q) * r * 0.8, y + u * Math.sin(a), zz + u * Math.cos(a)]; }); };
  return loft([at(0, 0.036), at(0.4, 0.036), at(0.75, 0.034), at(1, 0.033), at(1.005, 0.028), at(0.5, 0.027)]);
}

/** A turboprop's exhaust: a fat oval pipe out of the cowl that bends back, open at its end, with the collar it stands in. */
function stack() {
  const path = [[-0.05, 0.150], [0.015, 0.125], [0.066, 0.070], [0.098, -0.010], [0.114, -0.110], [0.121, -0.220], [0.124, -0.330]], n = 20;
  const at = (i, rx, ru) => {
    const [y, z] = path[i], a = path[Math.max(0, i - 1)], b = path[Math.min(path.length - 1, i + 1)], l = Math.hypot(b[0] - a[0], b[1] - a[1]), ty = (b[0] - a[0]) / l, tz = (b[1] - a[1]) / l;
    return Array.from({ length: n }, (_, k) => { const q = k / n * 2 * Math.PI, u = Math.sin(q) * ru; return [Math.cos(q) * rx, y - u * tz, z + u * ty]; });
  };
  const oval = (rx, rz, y) => Array.from({ length: n }, (_, k) => { const q = k / n * 2 * Math.PI; return [Math.cos(q) * rx, y, 0.075 - Math.sin(q) * rz]; });
  const foot = Array.from({ length: n }, (_, k) => { const q = k / n * 2 * Math.PI; return [Math.cos(q) * 0.098, 4 * SINK, 0.135 + Math.sin(q) * 0.105]; });
  return [loft([foot, at(1, 0.098, 0.104), at(2, 0.098, 0.098), at(3, 0.097, 0.092), at(4, 0.096, 0.088), at(5, 0.096, 0.086), at(6, 0.096, 0.085),
    at(6, 0.088, 0.077), at(5, 0.088, 0.078), at(4, 0.087, 0.079), at(3, 0.085, 0.080)]), loft([oval(0.135, 0.165, SINK), oval(0.135, 0.165, 0.005), oval(0.116, 0.143, 0.014)])];
}

/** A jet nozzle's petal: a curved plate, 0.95 m long, that ends in a point (a ring of 15 fits a nozzle 1 m wide). */
function petal() {
  const at = (z, w, t, n = 6) => { const y = x => -x * x / 1.0, xs = Array.from({ length: n + 1 }, (_, k) => (2 * k / n - 1) * w); return [...xs.map(x => [x, y(x) + t, z]), ...xs.reverse().map(x => [x, y(x) + SINK, z])]; };
  const seam = plate([[0.40, 0.008], [0.36, 0.028], [-0.22, 0.026], [-0.30, 0.004]], 0.016);
  return [loft([at(0.48, 0.099, 0.002), at(0.45, 0.099, 0.012), at(0, 0.093, 0.012), at(-0.30, 0.083, 0.011), at(-0.47, 0.012, 0.004)]), seam];
}

/** A faceted window standing off the skin, as under a stealth jet's nose: a six-sided foot, a smaller flat face, slanted panes between. */
const facets = (length, w, h) => { const six = (l, b, y, z) => [[0, l * 0.5], [b / 2, l * 0.2], [b / 2, -l * 0.25], [0, -l * 0.5], [-b / 2, -l * 0.25], [-b / 2, l * 0.2]].map(([x, q]) => [x, y, q + z]); return loft([six(length, w, SINK * 3, 0), six(length, w, 0.004, 0), six(length * 0.5, w * 0.5, h, -length * 0.04)]); };

/** A gear door lying shut in the skin, saw-toothed at both ends, with the frame and hinge arms it shows inside when it hangs open. */
function gearDoor(long = 1.3, wide = 0.42) {
  const t = 0.09, l = long / 2, w = wide / 2, at = y => [[-w, l - t], [0, l], [w, l - t], [w, t - l], [0, -l], [-w, t - l]].map(([x, z]) => [x, y, z]);
  const lid = loft([at(SINK), at(0.008)].map(r => r.map(p => p)));
  return [lid, ...[-1, 1].map(s => box([s * (w - 0.03), -0.028, 0], [0.022, 0.05, long - 0.3])), ...row(4, (long - 0.32) / 3, z => box([0, -0.024, z], [wide - 0.09, 0.04, 0.018])),
    ...[-1, 1].map(s => box([-w + 0.02, -0.033, s * long * 0.27], [0.05, 0.05, 0.05]))];
}

/** The fairing over a flap's hinge and jack: a slim pod under the wing. */
const track = () => blister(1.7, 0.13, 0.17);
// Sits half in the skin: on a thin fin it shows on both sides, as the real pods for lights and warning aerials do.
const pod = () => tube([[0, 0, 0.42, 0.012], [0, 0, 0.38, 0.034], [0, 0, 0.26, 0.05], [0, 0, -0.25, 0.052], [0, 0, -0.52, 0.04], [0, 0, -0.56, 0.016]], 14);
/** The board that keeps the body's slow air out of an intake: it stands off the skin on a wedge, its front edge raked. */
const splitter = () => {
  const slab = (low, high, side) => loft([low, high].map(y => side.map(([x, z]) => [x, y, z])));
  return [slab(0.04, 0.054, [[-0.36, 0.62], [0.35, 0.02], [0.37, -0.42], [-0.38, -0.42]]), slab(SINK, 0.041, [[0, 0.2], [0.12, -0.1], [0.12, -0.4], [-0.12, -0.4], [-0.12, -0.1]])];
};

/** An arrestor hook lying along the belly: the pivot, the bar and the hook. */
const hook = () => solid(box([0, 0.03, 0.95], [0.16, 0.09, 0.22]), tube([[0, 0.05, 0.95, 0.034], [0, 0.07, -0.75, 0.028]], 12), plate([[-0.70, 0.02], [-0.70, 0.10], [-0.86, 0.17], [-0.95, 0.17], [-0.95, 0.13], [-0.88, 0.11], [-0.84, 0.02]], 0.10));

/** The mouth a gun fires through: a raised blast plate with a trough and its three gas slots. */
function gunMouth() {
  // The plate bends down towards its edges and has round corners: a nose is round, and a flat plate stood off it.
  const bend = x => -0.045 * (x / 0.13) ** 2, corner = x => 0.14 * (Math.abs(x) / 0.13) ** 3;
  const lip = loft([-0.13, -0.11, -0.08, -0.04, 0, 0.04, 0.08, 0.11, 0.13].map(x => [[0.42 - corner(x), SINK], [0.34 - corner(x), 0.010], [-0.52 + corner(x), 0.010], [-0.60 + corner(x), SINK]].map(([z, y]) => [x, y + bend(x), z])));
  const slot = (z, xs) => loft(xs.map(x => [[z + 0.013, -0.004], [z + 0.013, 0.016], [z - 0.013, 0.016], [z - 0.013, -0.004]].map(([at, y]) => [x, y + bend(x), at])));
  return [lip, tube([[0, 0.012, 0.36, 0.034], [0, 0.018, 0.10, 0.040], [0, 0.012, -0.30, 0.030]], 14), ...row(3, 0.07, z => slot(z - 0.36, [0.05, 0.075, 0.1])), ...row(3, 0.07, z => slot(z - 0.36, [-0.1, -0.075, -0.05]))];
}

/** The list. `look`: 'dark' for bare dark metal, 'glass' for see-through; otherwise the plane's paint. */
export const DETAILS = [
  { id: 'blade', group: 'Aerials', label: 'Blade aerial', make: () => solid(blade([[SINK, 0.12, -0.12, 0.024], [0, 0.12, -0.12, 0.024], [0.17, 0.01, -0.12, 0.012]])) },
  { id: 'whip', group: 'Aerials', label: 'Whip aerial', look: 'dark', make: () => solid(turned([[0.03, SINK], [0.03, 0.008], [0.014, 0.022]], 12), tube([[0, 0.015, 0, 0.006], [0, 0.2, -0.05, 0.005], [0, 0.45, -0.16, 0.003]], 6)) },
  { id: 'dome', group: 'Aerials', label: 'Satellite dome', make: () => solid(turned([[0.1, SINK], [0.1, 0.006], [0.085, 0.022], [0.05, 0.032], [0, 0.036]], 20)) },
  { id: 'blister', group: 'Aerials', label: 'Blister fairing', make: () => solid(blister(0.9, 0.26, 0.13)) },
  { id: 'wicks', group: 'Aerials', label: 'Static wicks (row of 4)', look: 'dark', make: () => solid(row(4, 0.18, x => tube([[x, 0.002, 0.03, 0.005], [x, 0.004, -0.03, 0.004], [x, 0.004, -0.17, 0.002]], 6))) },
  { id: 'scoop', group: 'Air', label: 'Air scoop', make: () => solid(scoop()) },
  // Painted slats, each raised at its back edge, in a frame over a dark floor: one sees into the gaps between them.
  { id: 'louvres', group: 'Air', label: 'Cooling louvres', make: () => mixed(
    [[box([0, 0.001, 0], [0.275, 0.014, 0.335])], 'dark'],
    [[[-1, 1].map(s => plate([[0.18, SINK], [0.165, 0.022], [-0.165, 0.022], [-0.18, SINK]], 0.014, s * 0.143)), [-1, 1].map(s => box([0, 0.006, s * 0.166], [0.272, 0.030, 0.014])),
      row(5, 0.062, z => plate([[z + 0.016, 0.010], [z + 0.010, 0.017], [z - 0.018, 0.034], [z - 0.022, 0.031], [z + 0.004, 0.012]], 0.272))], null]) },
  { id: 'exhausts', group: 'Air', label: 'Exhaust stubs (row of 6)', look: 'dark', make: () => solid(row(6, 0.15, z => stub(z))) },
  { id: 'stack', group: 'Air', label: 'Turboprop exhaust', look: 'burnt', make: () => solid(...stack()) },
  { id: 'fence', group: 'Air', label: 'Wing fence', make: () => solid(plate([[0.55, SINK], [0.5, 0.05], [0.4, 0.09], [-0.42, 0.12], [-0.5, 0.1], [-0.55, SINK]], 0.008)) },
  { id: 'vortex', group: 'Air', label: 'Vortex generators (row of 8)', make: () => solid(row(8, 0.09, (x, i) => vane(x, i % 2 ? 15 : -15))) },
  { id: 'strake', group: 'Air', label: 'Strake', make: () => solid(plate([[0.8, SINK], [-0.35, 0.24], [-0.8, 0.27], [-0.7, SINK]], 0.016)) },
  { id: 'pitot', group: 'Probes and sensors', label: 'Pitot tube', look: 'dark', make: () => solid(blade([[SINK, 0.05, -0.05, 0.02], [0.1, 0.03, -0.03, 0.014]]), tube([[0, 0.1, -0.05, 0.008], [0, 0.1, 0.16, 0.011], [0, 0.1, 0.24, 0.007], [0, 0.1, 0.3, 0.0065]], 10)) },
  // A drain mast lets water and oil out clear of the skin; a tail skid takes the knock when the nose is lifted too far.
  { id: 'drain', group: 'Probes and sensors', label: 'Drain mast', make: () => mixed([[blade([[SINK, 0.055, -0.055, 0.026], [0.006, 0.052, -0.055, 0.022], [0.10, 0.004, -0.075, 0.016]])], null], [[tube([[0, 0.085, -0.055, 0.007], [0, 0.125, -0.078, 0.007]], 8)], 'dark']) },
  { id: 'skid', group: 'Probes and sensors', label: 'Tail skid', make: () => mixed([[plate([[0.20, SINK], [0.06, 0.075], [-0.16, 0.095], [-0.19, 0.08], [-0.17, SINK]], 0.034)], null], [[plate([[0.075, 0.066], [0.05, 0.088], [-0.17, 0.112], [-0.205, 0.098], [-0.19, 0.078], [-0.16, 0.087], [0.05, 0.070]], 0.052)], 'dark']) },
  { id: 'aoa', group: 'Probes and sensors', label: 'Airflow vane', look: 'dark', make: () => solid(turned([[0.035, SINK], [0.035, 0.004], [0.012, 0.008], [0.01, 0.03]], 14), blade([[0.012, 0.012, -0.075, 0.008], [0.055, -0.01, -0.075, 0.004]])) },
  { id: 'ball', group: 'Probes and sensors', label: 'Camera ball', look: 'dark', make: () => solid(turned([[0.12, SINK], [0.12, 0.03], [0.1, 0.05]], 20), turned([[0, 0.02], [0.06, 0.032], [0.11, 0.075], [0.125, 0.135], [0.11, 0.195], [0.06, 0.238], [0, 0.25]], 20), box([0, 0.15, 0.115], [0.1, 0.075, 0.03])) },
  { id: 'probe', group: 'Probes and sensors', label: 'Refuelling probe', make: () => solid(tube([[0, SINK, -0.1, 0.05], [0, 0.1, 0.02, 0.045], [0, 0.17, 0.2, 0.04], [0, 0.19, 0.5, 0.036], [0, 0.19, 1.15, 0.032], [0, 0.19, 1.2, 0.024]], 14), tube([[0, 0.19, 1.19, 0.02], [0, 0.19, 1.25, 0.022], [0, 0.19, 1.3, 0.012]], 14)) },
  { id: 'flares', group: 'Probes and sensors', label: 'Flare dispenser', look: 'dark', make: () => solid(box([0, 0, 0], [0.24, 0.012, 0.3]), row(5, 0.055, z => row(4, 0.052, x => box([x, 0.008, z], [0.042, 0.01, 0.045])))) },
  // What a crew climbs by, and the knives over and under a helicopter's nose that cut a cable it flies into.
  { id: 'step', group: 'Helicopter', label: 'Boarding step', make: () => mixed([[-0.13, 0.13].map(post), null], [[box([0, 0.135, -0.003], [0.32, 0.016, 0.07])], 'dark']) },
  { id: 'handle', group: 'Helicopter', label: 'Grab handle', look: 'dark', make: () => solid(box([0, 0.022, 0.13], [0.018, 0.064, 0.022]), box([0, 0.022, -0.13], [0.018, 0.064, 0.022]), tube([[0, 0.054, 0.15, 0.010], [0, 0.054, -0.15, 0.010]], 8)) },
  { id: 'cutter', group: 'Helicopter', label: 'Cable cutter', make: () => mixed([[plate([[0.10, SINK], [-0.02, 0.30], [-0.10, 0.31], [-0.20, 0.10], [-0.30, SINK]], 0.02)], null], [[plate([[0.155, SINK], [0.115, SINK], [-0.005, 0.315], [0.02, 0.345], [0.045, 0.335]], 0.011)], 'dark']) },
  { id: 'facets', group: 'Fighter jet', label: 'Faceted sensor window', look: 'sensor', make: () => solid(facets(0.95, 0.52, 0.17)) },
  { id: 'eye', group: 'Fighter jet', label: 'Skin camera', look: 'sensor', make: () => solid(facets(0.24, 0.17, 0.022)) },
  { id: 'petal', group: 'Fighter jet', label: 'Nozzle petal', look: 'burnt', make: () => solid(petal()) },
  { id: 'gear-door', group: 'Fighter jet', label: 'Gear door, saw-toothed', hinge: [-0.21, 0, 0], make: () => solid(...gearDoor()) },
  { id: 'track', group: 'Fighter jet', label: 'Flap jack fairing', make: () => solid(track()) },
  { id: 'pod', group: 'Fighter jet', label: 'Tail pod', make: () => solid(pod()) },
  { id: 'splitter', group: 'Fighter jet', label: 'Splitter plate for an intake', make: () => solid(...splitter()) },
  { id: 'hook', group: 'Fighter jet', label: 'Arrestor hook', look: 'dark', make: hook },
  { id: 'gun-mouth', group: 'Fighter jet', label: 'Gun mouth with gas slots', look: 'burnt', make: () => solid(...gunMouth()) },
  { id: 'glow', group: 'Fighter jet', label: 'Formation light strip', look: 'glow', make: () => solid(box([0, 0, 0], [0.075, 0.012, 0.95])) },
  { id: 'rail', group: 'Fighter jet', label: 'Missile rail', make: () => solid(plate([[1.35, 0.02], [1.2, SINK], [-1.2, SINK], [-1.3, 0.03], [-1.3, 0.09], [-1.2, 0.115], [1.05, 0.115], [1.3, 0.06]], 0.075), row(2, 0.05, x => box([x, 0.125, -0.05], [0.012, 0.03, 2.2]))) },
];

const LOOKS = {
  dark: { name: 'Dark metal', kind: 'paint', color: [0.09, 0.092, 0.1, 1], metallic: 0.6, smoothness: 0.35 },
  sensor: { name: 'Sensor glass', kind: 'paint', color: [0.075, 0.05, 0.028, 1], metallic: 0.85, smoothness: 0.92 },
  burnt: { name: 'Burnt metal', kind: 'paint', color: [0.22, 0.212, 0.208, 1], metallic: 0.9, smoothness: 0.45 },
  glow: { name: 'Formation light', kind: 'light', color: [0.70, 0.74, 0.55, 1], metallic: 0, smoothness: 0.5 },
  glass: { name: 'Clear glass', kind: 'glass', color: [0.55, 0.65, 0.72, 0.25], metallic: 0.2, smoothness: 0.95 },
};
const sameLook = (a, b) => a && a.kind === b.kind && (a.finish || null) === (b.finish || null) && (a.skin || null) === (b.skin || null) && Math.abs((a.metallic || 0) - (b.metallic || 0)) < 0.005
  && Math.abs((a.smoothness || 0) - (b.smoothness || 0)) < 0.005 && (a.color || []).every((v, i) => Math.abs(v - (b.color || [])[i]) < 0.002)
  && ['picture', 'normal_picture', 'metal_picture', 'glow_picture'].every(k => (a[k] || null) === (b[k] || null));

/** The palette's own entry that looks like m, or m added to it. Returns its id. */
export function materialLike(spec, m) {
  const have = paletteOf(spec).find(p => p.id && sameLook(p, m));
  if (have) return have.id;
  const copy = { ...JSON.parse(JSON.stringify(m)), id: newMaterialId() };
  (spec.materials ||= []).push(copy);
  return copy.id;
}

/** What is drawn along clicked points. lift: how far its middle is off the skin, in its own heights (so no gap shows on a curved one). */
export const LINES = [
  { id: 'pipe', label: 'Pipe', look: 'dark', lift: 0.35, pipe: { width_m: 0.04, height_m: 0.04, sides: 12, curved: true } },
  { id: 'wire', label: 'Wire', look: 'dark', lift: 0.35, pipe: { width_m: 0.012, height_m: 0.012, sides: 8, curved: true } },
  { id: 'strip', label: 'Flat strip', lift: 0.2, pipe: { width_m: 0.08, height_m: 0.01, sides: 4, curved: true } },
];

const EACH = 'One name for each, with commas between them. Letters, digits and - / . + can be drawn.';
/** The cockpit kits' fittings one at a time (made by the server, CockpitPieces). ask: the piece carries the player's own words. */
export const PIECES = [
  { kind: 'words', label: 'Your own words…', name: 'Words', ask: 'Raised white lettering for the panel. Letters, digits and - / . + can be drawn.', box: 'Words', value: 'MASTER ARM' },
  { kind: 'placard', label: 'Placard with your words…', name: 'Placard', ask: 'A small black plate with these words on it. Letters, digits and - / . + can be drawn.', box: 'Words', value: 'NO SMOKING' },
  { kind: 'switches', label: 'Switch panel', name: 'Switch panel' },
  { kind: 'keys', label: 'Breaker panel', name: 'Breaker panel' },
  { kind: 'knobs', label: 'Row of knobs…', name: 'Knobs', ask: EACH, box: 'Names', value: 'BRT, VOL, COM' },
  { kind: 'buttons', label: 'Row of buttons…', name: 'Buttons', ask: EACH, box: 'Names', value: 'FIRE, L, R' },
  { kind: 'keypad', label: 'Keypad', name: 'Keypad' },
  { kind: 'frame', label: 'Screen frame with keys', name: 'Screen frame' },
  { kind: 'arming', label: 'Arming panel', name: 'Arming panel' },
  { kind: 'handles', label: 'Hook handle and switches', name: 'Handle panel' },
  { kind: 'stripes', label: 'Warning stripes', name: 'Warning stripes' },
];

/** Where the middle of a line runs over points of the skin ({ point, normal }), in plane space. */
export const lineOver = (line, pts) => pts.map(p => vec.add(p.point, vec.mul(p.normal, line.lift * line.pipe.height_m)));

/** A pipe, wire or strip as a shape for this plane, over points of the skin. */
export function lineShape(spec, line, pts) {
  const r4 = a => a.map(v => Math.round(v * 1e4) / 1e4), mid = lineOver(line, pts), at = r4(mid[0]);
  return remake({
    id: newId('shape'), name: line.label, position: at, rotation_deg: [0, 0, 0], scale: [1, 1, 1], mirror: false, material: 'skin',
    ...(line.look ? { material_id: materialLike(spec, LOOKS[line.look]) } : {}), subdivision: 0, source: 'mesh',
    recipe: { pipe: { ...line.pipe, points: mid.map(p => r4(vec.sub(p, at))), ups: pts.map(p => r4(p.normal)) } },
  });
}

const mark = v => `${v.length} ${[v[0], v[v.length >> 1], v[v.length - 1]].map(p => p.map(x => Math.round(x * 1e3)).join()).join(' ')}`;
let marks = null;
/** True for a shape that is one of these, as it was made: its own zero height lies on the skin, however deep its foot goes. */
export function isDetail(shape) {
  const v = (shape?.recipe?.copies || shape?.recipe?.round) && shape.recipe.vertices || shape?.vertices;
  if (!v?.length) return false;
  marks ||= new Set(DETAILS.map(d => mark(d.make().vertices)));
  return marks.has(mark(v));
}

/** One detail as a shape for this plane. */
export function detailShape(spec, d, position) {
  const { looks, ...made } = d.make(), kinds = looks && [...new Set(looks)];
  return {
    id: newId('shape'), name: d.label.replace(/ \(.*\)$/, ''), position, rotation_deg: [0, 0, 0], scale: [1, 1, 1], mirror: false, material: 'skin',
    ...(d.look ? { material_id: materialLike(spec, LOOKS[d.look]) } : {}), subdivision: 0, ...made, source: 'mesh',
    ...(looks ? { material_ids: kinds.map(k => (k ? materialLike(spec, LOOKS[k]) : null)), face_materials: looks.map(k => kinds.indexOf(k)) } : {}),
    // A door opens outwards about its edge, with the landing gear.
    ...(d.hinge ? { motion: { driver: 'gear', pivot: d.hinge.map((v, i) => v + position[i]), axis: [0, 0, 1], amount: 90, seconds: 1.5 } } : {}),
  };
}
