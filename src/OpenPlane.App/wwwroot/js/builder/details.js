// Ready-made details for the skin: aerials, scoops, probes, louvres. Each is a free-form shape standing on y = 0 with its front towards +z, so
// "Put on the skin" sets it down the right way, and it can be reshaped, scaled and painted like any other shape. Metres.
import { newId, newMaterialId, paletteOf } from './parts.js';
import { vec } from './geometry.js';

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

/** A hollow exhaust stub leaving the skin upwards and back. */
function stub(z) {
  const at = (t, r) => { const y = SINK + t * 0.13, zz = z - t * t * 0.13, a = t * 0.9; return Array.from({ length: 10 }, (_, k) => { const q = k / 10 * 2 * Math.PI, u = Math.sin(q) * r * 1.35; return [Math.cos(q) * r * 0.8, y + u * Math.sin(a), zz + u * Math.cos(a)]; }); };
  return loft([at(0, 0.036), at(0.4, 0.036), at(0.75, 0.034), at(1, 0.033), at(1.005, 0.028), at(0.5, 0.027)]);
}

/** The list. `look`: 'dark' for bare dark metal, 'glass' for see-through; otherwise the plane's paint. */
export const DETAILS = [
  { id: 'blade', group: 'Aerials', label: 'Blade aerial', make: () => solid(blade([[SINK, 0.12, -0.12, 0.024], [0, 0.12, -0.12, 0.024], [0.17, 0.01, -0.12, 0.012]])) },
  { id: 'whip', group: 'Aerials', label: 'Whip aerial', look: 'dark', make: () => solid(turned([[0.03, SINK], [0.03, 0.008], [0.014, 0.022]], 12), tube([[0, 0.015, 0, 0.006], [0, 0.2, -0.05, 0.005], [0, 0.45, -0.16, 0.003]], 6)) },
  { id: 'dome', group: 'Aerials', label: 'Satellite dome', make: () => solid(turned([[0.1, SINK], [0.1, 0.006], [0.085, 0.022], [0.05, 0.032], [0, 0.036]], 20)) },
  { id: 'blister', group: 'Aerials', label: 'Blister fairing', make: () => solid(blister(0.9, 0.26, 0.13)) },
  { id: 'wicks', group: 'Aerials', label: 'Static wicks (row of 4)', look: 'dark', make: () => solid(row(4, 0.18, x => tube([[x, 0.002, 0.03, 0.005], [x, 0.004, -0.03, 0.004], [x, 0.004, -0.17, 0.002]], 6))) },
  { id: 'scoop', group: 'Air', label: 'Air scoop', make: () => solid(scoop()) },
  { id: 'louvres', group: 'Air', label: 'Cooling louvres', look: 'dark', make: () => solid(box([0, 0, 0], [0.3, 0.012, 0.36]), row(6, 0.05, z => plate([[z + 0.022, 0.004], [z - 0.02, 0.024], [z - 0.024, 0.022], [z + 0.014, 0.004]], 0.26))) },
  { id: 'exhausts', group: 'Air', label: 'Exhaust stubs (row of 6)', look: 'dark', make: () => solid(row(6, 0.15, z => stub(z))) },
  { id: 'fence', group: 'Air', label: 'Wing fence', make: () => solid(plate([[0.55, SINK], [0.5, 0.05], [0.4, 0.09], [-0.42, 0.12], [-0.5, 0.1], [-0.55, SINK]], 0.008)) },
  { id: 'vortex', group: 'Air', label: 'Vortex generators (row of 8)', make: () => solid(row(8, 0.09, (x, i) => vane(x, i % 2 ? 15 : -15))) },
  { id: 'strake', group: 'Air', label: 'Strake', make: () => solid(plate([[0.8, SINK], [-0.35, 0.24], [-0.8, 0.27], [-0.7, SINK]], 0.016)) },
  { id: 'pitot', group: 'Probes and sensors', label: 'Pitot tube', look: 'dark', make: () => solid(blade([[SINK, 0.05, -0.05, 0.02], [0.1, 0.03, -0.03, 0.014]]), tube([[0, 0.1, -0.05, 0.008], [0, 0.1, 0.16, 0.011], [0, 0.1, 0.24, 0.007], [0, 0.1, 0.3, 0.0065]], 10)) },
  { id: 'aoa', group: 'Probes and sensors', label: 'Airflow vane', look: 'dark', make: () => solid(turned([[0.035, SINK], [0.035, 0.004], [0.012, 0.008], [0.01, 0.03]], 14), blade([[0.012, 0.012, -0.075, 0.008], [0.055, -0.01, -0.075, 0.004]])) },
  { id: 'ball', group: 'Probes and sensors', label: 'Camera ball', look: 'dark', make: () => solid(turned([[0.12, SINK], [0.12, 0.03], [0.1, 0.05]], 20), turned([[0, 0.02], [0.06, 0.032], [0.11, 0.075], [0.125, 0.135], [0.11, 0.195], [0.06, 0.238], [0, 0.25]], 20), box([0, 0.15, 0.115], [0.1, 0.075, 0.03])) },
  { id: 'probe', group: 'Probes and sensors', label: 'Refuelling probe', make: () => solid(tube([[0, SINK, -0.1, 0.05], [0, 0.1, 0.02, 0.045], [0, 0.17, 0.2, 0.04], [0, 0.19, 0.5, 0.036], [0, 0.19, 1.15, 0.032], [0, 0.19, 1.2, 0.024]], 14), tube([[0, 0.19, 1.19, 0.02], [0, 0.19, 1.25, 0.022], [0, 0.19, 1.3, 0.012]], 14)) },
  { id: 'flares', group: 'Probes and sensors', label: 'Flare dispenser', look: 'dark', make: () => solid(box([0, 0, 0], [0.24, 0.012, 0.3]), row(5, 0.055, z => row(4, 0.052, x => box([x, 0.008, z], [0.042, 0.01, 0.045])))) },
];

const LOOKS = {
  dark: { name: 'Dark metal', kind: 'paint', color: [0.09, 0.092, 0.1, 1], metallic: 0.6, smoothness: 0.35 },
  glass: { name: 'Clear glass', kind: 'glass', color: [0.55, 0.65, 0.72, 0.25], metallic: 0.2, smoothness: 0.95 },
};
const sameLook = (a, b) => a && a.kind === b.kind && (a.finish || null) === (b.finish || null) && (a.skin || null) === (b.skin || null) && Math.abs((a.metallic || 0) - (b.metallic || 0)) < 0.005
  && Math.abs((a.smoothness || 0) - (b.smoothness || 0)) < 0.005 && (a.color || []).every((v, i) => Math.abs(v - (b.color || [])[i]) < 0.002);

/** The palette's own entry that looks like m, or m added to it. Returns its id. */
export function materialLike(spec, m) {
  const have = paletteOf(spec).find(p => p.id && sameLook(p, m));
  if (have) return have.id;
  const copy = { ...JSON.parse(JSON.stringify(m)), id: newMaterialId() };
  (spec.materials ||= []).push(copy);
  return copy.id;
}

/** One detail as a shape for this plane. */
export function detailShape(spec, d, position) {
  return {
    id: newId('shape'), name: d.label.replace(/ \(.*\)$/, ''), position, rotation_deg: [0, 0, 0], scale: [1, 1, 1], mirror: false, material: 'skin',
    ...(d.look ? { material_id: materialLike(spec, LOOKS[d.look]) } : {}), subdivision: 0, ...d.make(), source: 'mesh',
  };
}
