// The heavy work on a paint sheet that needs no 3D view: its layers put together, what the light makes of them, and the files they are kept as.
// Where there are workers it runs in one (at the end of this file), so the page stays alive meanwhile; everywhere else the same functions are called.
import { fewerShades } from './skinlines.js';

/** The number that means "as bright as before" on a layer that shades; and what a pixel of no part's skin shows. */
export const EVEN = 200, BARE = [153, 158, 163];
const shown = l => l.px && !l.hidden && l.opacity > 0;
/** Whether any layer does more than colour: cut lines, dirt that dulls, metal that shines. */
export const embossed = layers => layers.some(l => shown(l) && (l.kind !== 'paint' || l.finish === 'metal'));

/** Lays the layers over each other: a function that does it for one pixel of `px`. `who`, `under`: whose skin each pixel is, and those parts' own colours. */
export function composer({ layers, px: P, who, under }) {
  const on = layers.filter(shown), n = on.length, Q = on.map(l => l.px), op = on.map(l => l.opacity / 255), kind = on.map(l => (l.kind === 'paint' ? 0 : l.kind === 'shade' ? 1 : 2));
  return at => {
    const o = at * 4, w = who ? who[at] : 0, b = w ? under[w - 1] : BARE;
    let r = b[0], g = b[1], c = b[2], a = 0;
    for (let i = 0; i < n; i++) {
      const q = Q[i], e = q[o + 3] * op[i];
      if (!e) continue;
      if (kind[i] === 0) { r += (q[o] - r) * e; g += (q[o + 1] - g) * e; c += (q[o + 2] - c) * e; }
      else if (kind[i] === 1) { r *= 1 + (q[o] / EVEN - 1) * e; g *= 1 + (q[o + 1] / EVEN - 1) * e; c *= 1 + (q[o + 2] / EVEN - 1) * e; }
      else { const k = 1 + (q[o] / EVEN - 1) * e; r *= k; g *= k; c *= k; }
      if (e > 0.03) a = 255;
    }
    P[o] = r > 255 ? 255 : r + 0.5; P[o + 1] = g > 255 ? 255 : g + 0.5; P[o + 2] = c > 255 ? 255 : c + 0.5; P[o + 3] = a;
  };
}

/**
 * What the light makes of the layers, as a picture: red and green lean with the cut lines (a normal map, green up), blue is the shine (128 the paint's
 * own, up to 255 bare metal, down to 0 dull).
 */
export function reliefOf({ w, h, layers }) {
  const deep = new Uint8Array(w * h), shine = new Uint8Array(w * h).fill(128), out = new Uint8Array(w * h * 4);
  for (const l of layers) {
    if (!shown(l)) continue;
    const q = l.px, k = l.opacity / 255, metal = l.finish === 'metal', chips = l.made === 'chips';
    for (let i = 0, o = 0; i < deep.length; i++, o += 4) {
      const e = q[o + 3] * k; if (!e) continue;
      if (l.kind === 'lines') { const d = q[o + 2] * e; if (d > deep[i]) deep[i] = d; }
      else if (l.kind === 'shade') { const dull = (1 - q[o] / EVEN) * 1.5; if (dull > 0.02) shine[i] *= 1 - Math.min(1, dull) * e; }
      // (Where paint is chipped off, the primer under it is greenish and dull; only what is grey is metal.)
      else shine[i] += ((metal ? 128 + 127 * (chips ? Math.max(0, Math.min(1, (q[o + 2] / (q[o + 1] + 1) - 0.82) / 0.16)) : 1) : 128) - shine[i]) * e;
    }
  }
  for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) {
    const i = y * w + x, o = i * 4, dx = (deep[x + 1 < w ? i + 1 : i] - deep[x ? i - 1 : i]) / 255 * 0.55, dy = (deep[y + 1 < h ? i + w : i] - deep[y ? i - w : i]) / 255 * 0.55;
    out[o + 2] = shine[i]; out[o + 3] = 255;
    if (!dx && !dy) { out[o] = out[o + 1] = 128; continue; }
    const k = 127 / Math.hypot(dx, dy, 1); out[o] = 128.5 + dx * k; out[o + 1] = 128.5 + dy * k;
  }
  return out;
}

/** The rows of a picture's pixels as a PNG holds them, from the top (a copy: painting can go on while it is packed). */
export function rowsOf(px, w, h) {
  const raw = new Uint8Array((w * 4 + 1) * h);
  for (let y = 0; y < h; y++) raw.set(px.subarray((h - 1 - y) * w * 4, (h - y) * w * 4), y * (w * 4 + 1) + 1);
  return { w, h, raw };
}

const STEPS = [1, 3, 4, 6, 8, 12, 16], BUMP_STEPS = [1, 4, 8, 16];      // flat skin is 128 in the bumps' picture, and has to stay 128
const lastStep = new Map();                           // the next stroke's sheet packs about as well as the last one

/** Every row as its change from the one above (a PNG's "up" rows): soft paint packs about a quarter smaller, and nothing is lost. Changes `rows`. */
function fromAbove(rows, w, h) {
  const wide = w * 4 + 1;
  for (let y = h - 1; y >= 0; y--) { const s = y * wide; rows[s] = 2; if (y) for (let i = s + 1, e = s + wide; i < e; i++) rows[i] -= rows[i - wide]; }
  return rows;
}
const squeeze = async ({ w, h, raw }, step) => {
  const rows = fromAbove(step === 1 ? raw.slice() : fewerShades({ w, h, raw }, step), w, h);
  return new Uint8Array(await new Response(new Blob([rows]).stream().pipeThrough(new CompressionStream('deflate'))).arrayBuffer());
};
/** Every eighth strip of a large picture, to tell beforehand about how small the whole packs. */
function strips({ w, h, raw }) {
  const wide = w * 4 + 1, tall = 16, n = Math.floor(h / (tall * 8)), some = new Uint8Array(n * tall * wide);
  for (let i = 0; i < n; i++) some.set(raw.subarray((i * 8 + 4) * tall * wide, (i * 8 + 5) * tall * wide), i * tall * wide);
  return { w, h: n * tall, raw: some };
}

/** As packSheet (paint.js), here. */
export async function pack(rows, which, most, bumps) {
  const steps = bumps ? BUMP_STEPS : STEPS, some = rows.h >= 2048 ? strips(rows) : null;
  for (let i = Math.max(0, (lastStep.get(which) || 0) - 1); i < steps.length; i++) {
    if (some && i + 1 < steps.length && (await squeeze(some, steps[i])).length * rows.h / some.h > most * 1.04) continue;
    const packed = await squeeze(rows, steps[i]);
    if (packed.length < most) { lastStep.set(which, i); return pngFile(rows.w, rows.h, packed); }
  }
  throw new Error('The paint is too detailed to keep. Use fewer soft edges.');
}

let table = null;
function crc(bytes) {
  table ??= Uint32Array.from({ length: 256 }, (_, n) => { for (let k = 0; k < 8; k++) n = n & 1 ? 0xedb88320 ^ (n >>> 1) : n >>> 1; return n >>> 0; });
  let c = 0xffffffff;
  for (let i = 0; i < bytes.length; i++) c = table[(c ^ bytes[i]) & 0xff] ^ (c >>> 8);
  return (c ^ 0xffffffff) >>> 0;
}

/** A PNG file (8-bit colour with alpha) around already packed rows. */
export function pngFile(w, h, packed) {
  const chunk = (type, data) => {
    const b = new Uint8Array(12 + data.length), v = new DataView(b.buffer);
    v.setUint32(0, data.length);
    for (let i = 0; i < 4; i++) b[4 + i] = type.charCodeAt(i);
    b.set(data, 8);
    v.setUint32(8 + data.length, crc(b.subarray(4, 8 + data.length)));
    return b;
  };
  const head = new Uint8Array(13), v = new DataView(head.buffer);
  v.setUint32(0, w); v.setUint32(4, h); head[8] = 8; head[9] = 6;
  return new Blob([new Uint8Array([137, 80, 78, 71, 13, 10, 26, 10]), chunk('IHDR', head), chunk('IDAT', packed), chunk('IEND', new Uint8Array(0))], { type: 'image/png' });
}

/** A picture's pixels at a size, its rows from the bottom. */
async function pixelsOf(file, w, h) {
  const image = await createImageBitmap(file, { premultiplyAlpha: 'none', colorSpaceConversion: 'none', ...(w && { resizeWidth: w, resizeHeight: h, resizeQuality: 'medium' }) });
  const W = image.width, H = image.height, g = new OffscreenCanvas(W, H).getContext('2d', { willReadFrequently: true }); g.drawImage(image, 0, 0); image.close();
  const d = g.getImageData(0, 0, W, H).data, px = new Uint8Array(W * H * 4);
  for (let y = 0; y < H; y++) px.set(d.subarray((H - 1 - y) * W * 4, (H - y) * W * 4), y * W * 4);
  return px;
}

/**
 * Layers of a sheet as the two small pictures a merged plane keeps: { sheet, relief } (null when nothing is cut or shines). `base`: { sheet, relief }, the
 * files of the paint that stays wherever the layers cover nothing; `most`: how large each may be.
 */
export async function merge({ w, h, layers, who, under, base = null, most }) {
  const px = new Uint8Array(w * h * 4), all = base?.sheet ? [{ kind: 'paint', opacity: 1, px: await pixelsOf(base.sheet, w, h) }, ...layers] : layers, lay = composer({ layers: all, px, who, under });
  for (let at = 0, n = w * h; at < n; at++) lay(at);
  let bumps = embossed(layers) ? reliefOf({ w, h, layers }) : null;
  if (base?.relief) {
    const was = new Uint32Array((await pixelsOf(base.relief, w, h)).buffer), now = bumps && new Uint32Array(bumps.buffer), FLAT = 0xff808080;
    for (let i = 0; i < was.length; i++) if (layers.some(l => l.px[i * 4 + 3])) was[i] = now ? now[i] : FLAT;
    bumps = new Uint8Array(was.buffer);
  }
  const [sheet, relief] = await Promise.all([pack(rowsOf(px, w, h), 'merged', most.sheet, false), bumps && pack(rowsOf(bumps, w, h), 'merged bumps', most.relief, true)]);
  return { sheet, relief: relief || null };
}

/** The colour most of some places of a picture have (each [left, bottom, right, top] in parts of it), as '#rrggbb'. */
export async function mainColour({ file, areas }) {
  const n = 512, px = await pixelsOf(file, n, n), sum = new Map();
  for (const a of areas) for (let y = Math.ceil(a[1] * n); y < a[3] * n - 1; y++) for (let x = Math.ceil(a[0] * n); x < a[2] * n - 1; x++) {
    const o = (y * n + x) * 4, k = (px[o] >> 4) << 8 | (px[o + 1] >> 4) << 4 | px[o + 2] >> 4, s = sum.get(k) || [0, 0, 0, 0]; if (!px[o + 3]) continue;
    s[0] += px[o]; s[1] += px[o + 1]; s[2] += px[o + 2]; s[3]++; sum.set(k, s);
  }
  const s = [...sum.values()].sort((a, b) => b[3] - a[3])[0]; return s ? '#' + s.slice(0, 3).map(v => Math.round(v / s[3]).toString(16).padStart(2, '0')).join('') : null;
}

// ---------------------------------------------------------------- the workers

const JOBS = { pack: a => pack(a.rows, a.which, a.most, a.bumps), merge, mainColour };
const MOST = 3, workers = []; let asked = 0, none = typeof Worker === 'undefined' || typeof document === 'undefined';
/** Has one of the jobs done, beside the page where that can be. `give`: buffers the job may keep (they are gone here). */
export function ask(job, a, give = []) {
  if (none) return JOBS[job](a);
  // The one with the least to do; several pictures of one stroke are packed at once.
  let w = workers.sort((p, q) => p.waiting.size - q.waiting.size)[0];
  if (!w || (w.waiting.size && workers.length < MOST)) {
    w = { waiting: new Map(), on: new Worker(new URL('./sheetwork.js', import.meta.url), { type: 'module' }) }; workers.push(w); const { waiting } = w;
    w.on.onmessage = ({ data }) => { const to = waiting.get(data.id); waiting.delete(data.id); if (data.error) to.no(new Error(data.error)); else to.yes(data.got); };
    w.on.onerror = () => { none = true; for (const to of waiting.values()) to.no(new Error("The paint couldn't be kept. Try once more.")); waiting.clear(); };
  }
  return new Promise((yes, no) => { const id = ++asked; w.waiting.set(id, { yes, no }); w.on.postMessage({ id, job, a }, give); });
}
if (typeof document === 'undefined' && typeof self !== 'undefined' && typeof self.postMessage === 'function' && typeof WorkerGlobalScope !== 'undefined')
  self.onmessage = async ({ data: { id, job, a } }) => { try { self.postMessage({ id, got: await JOBS[job](a) }); } catch (e) { self.postMessage({ id, error: e.message || String(e) }); } };
