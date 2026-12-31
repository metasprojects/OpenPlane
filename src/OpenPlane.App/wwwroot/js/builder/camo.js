// Paint schemes for the whole plane: each is a colour for every point in space, so a pattern runs on across the wings, body
// and tail without a seam. No three.js here, so node can run it too.

const clamp01 = v => (v < 0 ? 0 : v > 1 ? 1 : v);
const smooth = (a, b, x) => { const t = clamp01((x - a) / (b - a)); return t * t * (3 - 2 * t); };
export const rgbOf = hex => [1, 3, 5].map(i => parseInt(hex.slice(i, i + 2), 16));

function hash(x, y, z, seed) {
  let h = Math.imul(x, 374761393) ^ Math.imul(y, 668265263) ^ Math.imul(z, 1440662683) ^ Math.imul(seed, 1274126177);
  h = Math.imul(h ^ (h >>> 13), 1274126177);
  return ((h ^ (h >>> 16)) >>> 0) / 4294967296;
}

/** Smooth noise, 0 to 1, about one bump for each unit. */
export function noise(x, y, z, seed) {
  const xi = Math.floor(x), yi = Math.floor(y), zi = Math.floor(z);
  let fx = x - xi, fy = y - yi, fz = z - zi;
  fx = fx * fx * (3 - 2 * fx); fy = fy * fy * (3 - 2 * fy); fz = fz * fz * (3 - 2 * fz);
  const at = (a, b, c) => hash(xi + a, yi + b, zi + c, seed);
  const row = (b, c) => { const p = at(0, b, c); return p + (at(1, b, c) - p) * fx; };
  const sheet = c => { const p = row(0, c); return p + (row(1, c) - p) * fy; };
  const p = sheet(0);
  return p + (sheet(1) - p) * fz;
}
const rough = (x, y, z, s) => (noise(x, y, z, s) * 2 + noise(x * 2.03 + 7.1, y * 2.03 + 3.7, z * 2.03 + 1.9, s + 1)) / 3;

export const PATTERNS = [
  ['solid', 'One colour'], ['blotch', 'Blotches (woodland)'], ['splinter', 'Splinter'], ['digital', 'Digital'], ['stripes', 'Tiger stripes'],
  ['fade', 'Fade, top to belly'], ['swept', 'Swept bands (display paint)'],
];

/** Ready-made schemes: { name, type, colors, size (m), soft (0..1), belly }. */
export const SCHEMES = [
  { name: 'Ghost grey', type: 'blotch', colors: ['#8c949b', '#737c84'], size: 5, soft: 0.5, belly: '#a3abb1' },
  { name: 'Woodland', type: 'blotch', colors: ['#5c6a45', '#4a4032', '#2f3a2c'], size: 2.6, soft: 0.12, belly: '#8e979c' },
  { name: 'Desert', type: 'blotch', colors: ['#c2a47c', '#8f6b47'], size: 3.4, soft: 0.2, belly: '#a9b8c2' },
  { name: 'Blue splinter', type: 'splinter', colors: ['#8fa9ba', '#5d7f97', '#3d566b'], size: 2.4, soft: 0, belly: '#a9bfcc' },
  { name: 'Arctic', type: 'splinter', colors: ['#e3e7e9', '#9aa6ad', '#4c555c'], size: 2.6, soft: 0, belly: '#c4ccd1' },
  { name: 'Digital grey', type: 'digital', colors: ['#959ca1', '#7a8389', '#5e676d'], size: 2.6, soft: 0, belly: '#a9b0b5' },
  { name: 'Navy', type: 'fade', colors: ['#2d3f52', '#70828f', '#c3cbcf'], size: 1, soft: 0.6, belly: null },
  { name: 'Tiger', type: 'stripes', colors: ['#d9a441', '#1d1d1f'], size: 1.5, soft: 0.05, belly: '#e8dfc8' },
  { name: 'Display', type: 'swept', colors: ['#14181f', '#8e1720', '#c79a3e'], size: 1.6, soft: 0, belly: null },
  { name: 'Night', type: 'solid', colors: ['#25282c'], size: 1, soft: 0, belly: null },
];

/**
 * A scheme as a function: (x, y, z, up, out) puts the colour (0..255 each) at a point of the plane into `out`; `up` is how
 * much the skin faces the sky there (-1..1). `size` is about how large its patches are, in metres; `height` [low, high] is
 * the plane's, for fades, and `along` [tail, nose] for bands that lie at its ends.
 */
export function pattern({ type, colors, size = 2, soft = 0.1, belly = null, seed = 1 }, height = [-1, 1], along = [-9, 9]) {
  const list = colors.map(rgbOf), n = list.length, k = 1 / Math.max(0.05, size), under = belly ? rgbOf(belly) : null;
  const edge = 0.004 + 0.12 * soft;
  const mix = (out, c, t) => { for (let i = 0; i < 3; i++) out[i] += (c[i] - out[i]) * t; };
  const blotch = (x, y, z, out, e) => {
    out[0] = list[0][0]; out[1] = list[0][1]; out[2] = list[0][2];
    // Each further colour lies over the ones before it, on a share of the skin that leaves all of them about equal.
    for (let i = 1; i < n; i++) {
      const v = rough(x * k + i * 19.7, y * k + i * 5.3, z * k * 0.75 + i * 11.1, seed + i * 7), from = i === 1 ? 0.5 : 0.56;
      mix(out, list[i], smooth(from - e, from + e, v));
    }
  };
  const base = {
    solid: (x, y, z, up, out) => { out[0] = list[0][0]; out[1] = list[0][1]; out[2] = list[0][2]; },
    blotch: (x, y, z, up, out) => blotch(x, y, z, out, edge),
    digital: (x, y, z, up, out) => { const q = Math.max(0.05, size / 14), s = v => (Math.floor(v / q) + 0.5) * q; blotch(s(x), s(y), s(z), out, 0.001); },
    splinter: (x, y, z, up, out) => {
      // The nearest of scattered points: straight edges and sharp corners. Stretched along the plane.
      const px = x * k * 1.15, py = y * k * 1.15, pz = z * k * 0.7, xi = Math.floor(px), yi = Math.floor(py), zi = Math.floor(pz);
      let best = Infinity, pick = 0;
      for (let a = -1; a <= 1; a++) for (let b = -1; b <= 1; b++) for (let c = -1; c <= 1; c++) {
        const i = xi + a, j = yi + b, l = zi + c;
        const dx = i + hash(i, j, l, seed) - px, dy = j + hash(i, j, l, seed + 1) - py, dz = l + hash(i, j, l, seed + 2) - pz, d = dx * dx + dy * dy + dz * dz;
        if (d < best) { best = d; pick = hash(i, j, l, seed + 3); }
      }
      const c = list[Math.min(n - 1, Math.floor(pick * n))];
      out[0] = c[0]; out[1] = c[1]; out[2] = c[2];
    },
    stripes: (x, y, z, up, out) => {
      out[0] = list[0][0]; out[1] = list[0][1]; out[2] = list[0][2];
      const bend = (noise(x * k * 0.8, y * k * 0.8, z * k * 0.5, seed) - 0.5) * 1.6 + Math.abs(x) * k * 0.35;
      const wave = Math.sin((z * k + bend) * Math.PI * 2) * 0.5 + 0.5, thick = 0.42 + 0.35 * noise(x * k * 1.3, y * k * 1.3, z * k * 0.6, seed + 5);
      const i = 1 + (Math.abs(Math.floor(z * k + bend)) % Math.max(1, n - 1));
      if (n > 1) mix(out, list[i], smooth(1 - thick - edge, 1 - thick + edge, wave));
    },
    swept: (x, y, z, up, out) => {
      // The tail and the nose in the second colour, with a pinstripe of the third and one more band ahead of it; the edges run
      // back over the wings and forward up the fins.
      const long = Math.max(1, along[1] - along[0]), v = z + Math.abs(x) * 0.62 - (y - (height[0] + height[1]) / 2) * 0.45, tail = along[0] + long * 0.36, nose = along[0] + long * 0.93, w = size / 10, c = list[0], d = list[1] || c, l = list[2] || d;
      const q = v - tail, in1 = q < 0 || v > nose, in2 = q > w * 2.2 && q < w * 5.2, line = (q >= 0 && q < w * 0.8) || (v <= nose && v > nose - w * 0.8) || (q > w * 6.4 && q < w * 7);
      const p = line ? l : in1 || in2 ? d : c;
      out[0] = p[0]; out[1] = p[1]; out[2] = p[2];
    },
    fade: (x, y, z, up, out) => {
      // Dark above, light below: by which way the skin faces, and a little by height.
      const h = clamp01((y - height[0]) / Math.max(0.1, height[1] - height[0])), t = clamp01(0.5 - up * 0.62 + (0.5 - h) * 0.25);
      const w = 0.04 + 0.5 * soft, s = t * (n - 1), i = Math.min(n - 2, Math.floor(s));
      if (n < 2) { out[0] = list[0][0]; out[1] = list[0][1]; out[2] = list[0][2]; return; }
      out[0] = list[i][0]; out[1] = list[i][1]; out[2] = list[i][2];
      mix(out, list[i + 1], smooth(0.5 - w, 0.5 + w, s - i));
    },
  }[type] || (() => {});
  if (!under) return base;
  return (x, y, z, up, out) => {
    base(x, y, z, up, out);
    const e = 0.03 + 0.3 * soft;
    mix(out, under, smooth(0.35 - e, 0.35 + e, -up));
  };
}
