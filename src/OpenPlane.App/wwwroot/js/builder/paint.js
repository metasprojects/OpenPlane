// The paint sheet while the plane is being painted: one picture for the whole plane, with a place on it for each part
// (paintlayout.js). The brush works in space, not on the picture: every pixel knows its point on the plane, so a stroke
// runs on from the body over the wing and onto a flap, and both sides of a seam always match.
import * as THREE from 'three';
import { EVEN, composer, embossed, reliefOf, rowsOf, ask } from './sheetwork.js';
import { isArea, bodyFlat, boxFlat, wingPatch } from './paintlayout.js';
import { planeRings, clampSides, shapeMesh, buildWing, vec } from './geometry.js';
import { materialById, materialAt, paintOf, shapeMaterial } from './parts.js';

const PAD = 4;           // pixels left free round each place
const RIM = 1.5;         // how far the paint runs on past an edge, in pixels, so no gap shows at a seam
const FINE = 110;        // pixels for each metre the sheet aims for
const { sub, len } = vec;
const solid = def => !def?.kind || def.kind === 'paint';
const same = (a, b) => isArea(a) && isArea(b) && a.every((v, i) => Math.abs(v - b[i]) < 1e-9);

/**
 * What can be painted on a plane, and what already has a place on its sheet:
 * { slots: [{ key, w, h (metres), get(), set(area) }], taken: [area...] }. `twins` tells whether a part is drawn on both sides.
 */
export function paintSlots(spec, sourceMeshes, twins) {
  const slots = [], taken = [];
  const both = (key, item, w, h) => {
    const at = side => ({
      key, w, h, get: () => item.paint_area?.[side], set: a => { item.paint_area = { ...item.paint_area, [side]: a }; },
      drop: () => { const { [side]: gone, ...rest } = item.paint_area || {}; if (Object.keys(rest).length) item.paint_area = rest; else delete item.paint_area; },
    });
    slots.push(at('right'));
    if (key.startsWith('wing') ? buildWing({ ...item, surfaces: [], swing: null, fold: null, tilt_from: null, stations: undefined }).length > 1 : twins(key)) slots.push(at('left'));
  };
  for (const f of spec.fuselages || []) {
    const key = `fuselage:${f.id}`;
    if (f.kind === 'mesh') {
      const src = sourceMeshes[f.mesh_index];
      if (!src || src.role) continue;
      if (Array.isArray(src.uvs) && src.uvs.length) {
        const r = [1, 1, 0, 0];
        for (let i = 0; i + 1 < src.uvs.length; i += 2) if (src.uvs[i] >= 0) { r[0] = Math.min(r[0], src.uvs[i]); r[1] = Math.min(r[1], src.uvs[i + 1]); r[2] = Math.max(r[2], src.uvs[i]); r[3] = Math.max(r[3], src.uvs[i + 1]); }
        if (isArea(r)) taken.push(r);
        continue;
      }
      const s = +f.scale > 0 ? +f.scale : 1, b = boxFlat(src.vertices);
      both(key, f, b.w * s, b.h * s);
    } else if (!f.interior && (f.rings || []).length > 1 && solid(materialById(spec, f.material_id))) {
      const b = bodyFlat(planeRings(f), clampSides(f.sides));
      both(key, f, b.width, b.round);
    }
  }
  for (const s of spec.shapes || []) {
    if (s.interior || !solid(shapeMaterial(spec, s))) continue;
    const m = shapeMesh(s);
    if (!m.indices.length) continue;
    const b = boxFlat(m.positions, s.scale);
    both(`shape:${s.id}`, s, b.w, b.h);
  }
  const size = p => [Math.max(len(sub(p.tip_leading, p.root_leading)), len(sub(p.tip_trailing, p.root_trailing)), 0.05),
    2.05 * Math.max(len(sub(p.root_trailing, p.root_leading)), len(sub(p.tip_trailing, p.tip_leading)), 0.05)];
  for (const w of spec.wings || []) {
    const key = `wing:${w.id}`;
    if (w.kind === 'panels') {
      const k = +w.scale > 0 ? +w.scale : 1;
      for (const p of (w.panels || []).flatMap(x => [x, ...(x.surfaces || [])])) {
        if (p.paint) { for (const r of [p.paint.top, p.paint.under]) if (r) taken.push([Math.min(r[0], r[2]), Math.min(r[1], r[3]), Math.max(r[0], r[2]), Math.max(r[1], r[3])]); continue; }
        const [a, c] = size(p);
        slots.push({ key, w: a * k, h: c * k, get: () => null, set: r => { p.paint = wingPatch(r, 0, 1, 0, 1); }, drop: () => { delete p.paint; } });
      }
      continue;
    }
    // The whole wing as one piece: its panel with the strips' share of the chord.
    const parts = buildWing({ ...w, mirror: false, surfaces: [], paint_area: undefined, swing: null, fold: null, tilt_from: null }).map(size);
    both(key, w, parts.reduce((t, x) => t + x[0], 0), Math.max(...parts.map(x => x[1])));
  }
  return { slots, taken };
}

/** Places for rectangles (metres) on an empty sheet, in rows, as large as fit: { size, places: [[x, y, w, h] pixels...] }. */
export function packFresh(rects, fine = false) {
  const order = rects.map((_, i) => i).sort((a, b) => rects[b].h - rects[a].h);
  const lay = (size, d) => {
    const out = []; let x = 0, y = 0, row = 0;
    for (const i of order) {
      const w = Math.max(6, Math.ceil(rects[i].w * d)) + 2 * PAD, h = Math.max(6, Math.ceil(rects[i].h * d)) + 2 * PAD;
      if (w > size) return null;
      if (x + w > size) { x = 0; y += row; row = 0; }
      if (y + h > size) return null;
      out[i] = [x + PAD, y + PAD, w - 2 * PAD, h - 2 * PAD];
      x += w; row = Math.max(row, h);
    }
    return out;
  };
  const best = size => {
    let lo = 0, hi = 400, places = null;
    for (let i = 0; i < 24; i++) { const d = (lo + hi) / 2, p = lay(size, d); if (p) { lo = d; places = p; } else hi = d; }
    return { size, density: lo, places };
  };
  const small = fine ? {} : best(2048);
  return small.places && small.density >= FINE / 2 ? small : best(4096);
}

/** Room on a sheet that is in use, for one rectangle in pixels; null when there is none. `used` is a grid of 8-pixel cells. */
function findRoom(used, cols, rows, w, h) {
  const cw = Math.ceil((w + 2 * PAD) / 8), ch = Math.ceil((h + 2 * PAD) / 8);
  if (cw > cols || ch > rows) return null;
  const sum = new Int32Array((cols + 1) * (rows + 1));
  for (let y = 0; y < rows; y++) { let s = 0; for (let x = 0; x < cols; x++) { s += used[y * cols + x]; sum[(y + 1) * (cols + 1) + x + 1] = sum[y * (cols + 1) + x + 1] + s; } }
  for (let y = 0; y + ch <= rows; y++) for (let x = 0; x + cw <= cols; x++) {
    const a = y * (cols + 1) + x, b = (y + ch) * (cols + 1) + x;
    if (sum[b + cw] - sum[b] - sum[a + cw] + sum[a] === 0) { for (let j = 0; j < ch; j++) used.fill(1, (y + j) * cols + x, (y + j) * cols + x + cw); return [x * 8 + PAD, y * 8 + PAD]; }
  }
  return null;
}

export { EVEN, pngFile } from './sheetwork.js';
/** How many layers of paint a plane can have. */
export const MOST_LAYERS = 10;
const newId = () => 'l' + Math.random().toString(36).slice(2, 8);

/**
 * One layer of paint. `kind`: 'paint' covers what is under it by its alpha; 'shade' makes it darker or lighter (EVEN: unchanged); 'lines' shades
 * with its red and keeps in its blue how deep the skin is cut there, which the light shows. `made`: which of the app's own drawings it is. `finish`: 'metal' shines.
 * `picture`: the stored file it was read from or kept as; `changed`: its pixels are other ones than that file's.
 */
export const freshLayer = (o = {}) => ({ id: newId(), name: 'Paint', kind: 'paint', made: null, finish: null, opacity: 1, hidden: false, picture: null, px: null, changed: false, ...o });
/** A layer as the plane's file has it. */
export const filedLayer = l => ({ id: l.id, name: l.name, kind: l.kind, ...(l.made && { made: l.made }), ...(l.finish && { finish: l.finish }), opacity: l.opacity, ...(l.hidden && { hidden: true }), ...(l.picture && { picture: l.picture }) });

/** Lays a colour (0..255 each) over a pixel that may be see-through, `e` strong (0..1). */
export function over(Q, o, c, e, B = Q) {
  const ba = B[o + 3] / 255, a = e + ba * (1 - e);
  if (a <= 0) { Q[o + 3] = 0; return; }
  for (let q = 0; q < 3; q++) Q[o + q] = (c[q] * e + B[o + q] * ba * (1 - e)) / a + 0.5;
  Q[o + 3] = a * 255 + 0.5;
}

export class PaintSheet {
  constructor(vp) { this.vp = vp; this.name = null; this.tris = 0; this.layers = [freshLayer({ id: 'base' })]; this.active = 0; this.make(2048, 2048); }

  get layer() { return this.layers[this.active]; }
  /** One plain layer needs no list of its own in the plane's file. */
  get plain() { const l = this.layers[0]; return this.layers.length === 1 && l.kind === 'paint' && !l.hidden && l.opacity === 1; }
  /** A layer's pixels, made when something is first put on it. */
  pixels(l = this.layer) { return l.px ??= new Uint8Array(this.w * this.h * 4); }

  make(w, h) {
    this.texture?.dispose();
    this.w = w; this.h = h;
    this.px = new Uint8Array(w * h * 4);          // rows from the bottom, as the places are
    const t = this.texture = new THREE.DataTexture(this.px, w, h, THREE.RGBAFormat);
    t.colorSpace = THREE.SRGBColorSpace;
    t.magFilter = THREE.LinearFilter; t.minFilter = THREE.LinearMipmapLinearFilter; t.generateMipmaps = true;
    t.anisotropy = this.vp.anisotropy;
    t.needsUpdate = true;
    this.mask = null; this.before = null; this.who = null;
    this.reliefTexture?.dispose(); this.reliefTexture = null;
  }

  dispose() { this.texture.dispose(); this.reliefTexture?.dispose(); this.px = this.mask = this.before = this.pos = this.uv = this.inside = this.who = this.reliefTexture = null; this.layers = []; }

  /** Takes the plane's layers as they are in its file: only the pictures that are other ones than before are read. */
  async open(spec, whole = true) {
    const one = [{ id: 'base', name: 'Paint', picture: spec.paint_sheet || null }], list = whole && spec.paint_layers?.length ? spec.paint_layers : one;
    const had = new Map(this.layers.map(l => [l.id, l])), active = this.layer?.id, next = [], read = [];
    for (const w of list) {
      const old = had.get(w.id), l = freshLayer({ id: w.id, name: w.name || 'Paint', kind: w.kind || 'paint', made: w.made || null, finish: w.finish || null, opacity: w.opacity ?? 1, hidden: !!w.hidden, picture: w.picture || null });
      if (old && old.picture === l.picture && (l.picture || !old.px || old.changed)) { l.px = old.px; l.changed = old.changed; } else if (l.picture) read.push(l);
      next.push(l);
    }
    const got = new Map();
    // A layer that isn't here any more: the sheet they all make is, so the paint opens as that one.
    try { for (const l of read) got.set(l, await this.load(l.picture)); } catch (e) { if (list === one) throw e; return this.open(spec, false); }
    if (!this.px) return;
    const first = got.get(read[0]);
    if (first && (first.w !== this.w || first.h !== this.h)) { this.make(first.w, first.h); for (const l of next) if (!got.has(l)) l.px = null; }
    for (const [l, p] of got) l.px = p.w === this.w && p.h === this.h ? p.px : stretched(p, this.w, this.h);
    this.kept = list === one ? spec.paint_relief || null : null;       // bumps whose layers are gone stay as they are
    this.layers = next; this.active = Math.max(0, next.findIndex(l => l.id === active)); this.name = spec.paint_sheet || null;
  }

  /** Reads a stored picture (a name from the picture store): { w, h, px }, its rows from the bottom. */
  async load(name) {
    let file = this.vp.pictures.get(name)?.file;
    if (!file) {
      const r = await fetch(`/api/references/${encodeURIComponent(name)}`);
      if (!r.ok) throw new Error("The plane's paint isn't here any more.");
      file = await r.blob();
    }
    const image = await createImageBitmap(file, { premultiplyAlpha: 'none', colorSpaceConversion: 'none' });
    const { width: w, height: h } = image, c = new OffscreenCanvas(w, h), g = c.getContext('2d', { willReadFrequently: true });
    g.drawImage(image, 0, 0); image.close();
    const d = g.getImageData(0, 0, w, h).data;
    const px = new Uint8Array(w * h * 4);
    for (let y = 0; y < h; y++) px.set(d.subarray((h - 1 - y) * w * 4, (h - y) * w * 4), y * w * 4);
    return { w, h, px };
  }

  /** Puts the layers together into the picture that is shown, in a box of pixels (both ends counted in), or everywhere. */
  compose(x0 = 0, y0 = 0, x1 = this.w - 1, y1 = this.h - 1) {
    this.stack();
    for (let y = y0; y <= y1; y++) for (let at = y * this.w + x0, end = y * this.w + x1; at <= end; at++) this.composeAt(at);
  }

  /** The layers that show, ready for composeAt. */
  stack() { this.composeAt = composer(this); }

  /** Everything put together again and shown (a layer was hidden, moved or faded). */
  again() { this.compose(); this.cut(); this.texture.needsUpdate = true; this.vp.requestRender(); }

  /** Whether any layer does more than colour: cut lines, dirt that dulls, metal that shines. */
  get embossed() { return embossed(this.layers); }

  /** What the light makes of the layers, as a picture (sheetwork.js). Null when no layer has any of it. */
  relief() { return this.embossed ? reliefOf(this) : null; }

  /** Makes the bumps and the shine anew from the layers (`reliefPx`, and `reliefTexture` for the view). */
  cut() {
    const px = this.relief();
    if (!px) { this.reliefTexture?.dispose(); this.reliefTexture = null; this.reliefPx = null; return; }
    if (!this.reliefTexture) {
      const t = this.reliefTexture = new THREE.DataTexture(px, this.w, this.h, THREE.RGBAFormat);
      t.magFilter = THREE.LinearFilter; t.minFilter = THREE.LinearMipmapLinearFilter; t.generateMipmaps = true; t.anisotropy = this.vp.anisotropy;
    }
    this.reliefTexture.image = { data: px, width: this.w, height: this.h }; this.reliefTexture.needsUpdate = true; this.reliefPx = px;
  }

  /**
   * Gives every part that has none a place on the sheet (and a part copied with its place one of its own, with the same paint).
   * Returns what takes each of them back again, or throws when nothing fits any more.
   */
  assign(spec, sourceMeshes, fine = false) {
    const twins = key => (this.vp.items.get(key)?.object.children || []).some(c => c.scale.x === -1);
    const { slots, taken } = paintSlots(spec, sourceMeshes, twins);
    const need = [], seen = [...taken];
    for (const s of slots) {
      const a = s.get();
      if (isArea(a) && !seen.some(x => same(x, a))) seen.push(a); else need.push({ ...s, from: isArea(a) ? a : null });
    }
    if (!need.length) return [];
    const back = need.map(s => (s.from ? () => s.set(s.from) : s.drop));
    if (!seen.length && !this.name) {
      const { size, places } = packFresh(need, fine);
      if (!places) throw new Error('This plane is too large for a paint sheet.');
      if (size !== this.w || size !== this.h) this.make(size, size);
      need.forEach((s, i) => s.set(this.area(places[i])));
      return back;
    }
    // New parts go into the gaps, a little coarser each time until they fit.
    const cols = Math.floor(this.w / 8), rows = Math.floor(this.h / 8), used = new Uint8Array(cols * rows);
    for (const a of seen) {
      const x1 = Math.min(cols, Math.ceil((a[2] * this.w + 2) / 8)), y1 = Math.min(rows, Math.ceil((a[3] * this.h + 2) / 8));
      for (let y = Math.max(0, Math.floor((a[1] * this.h - 2) / 8)); y < y1; y++) for (let x = Math.max(0, Math.floor((a[0] * this.w - 2) / 8)); x < x1; x++) used[y * cols + x] = 1;
    }
    let d = FINE;
    for (const s of slots) { const a = s.get(); if (isArea(a)) { d = Math.max(20, (a[2] - a[0]) * this.w / s.w); break; } }
    const todo = [...need].sort((a, b) => b.w * b.h - a.w * a.h);
    const found = [];
    for (let k = 1; found.length < todo.length; k *= 0.8) {
      if (k < 0.08) throw new Error("There's no room left on the paint sheet for the parts added since.");
      const grid = used.slice(); found.length = 0;
      for (const s of todo) {
        const w = Math.max(8, Math.round(s.w * d * k)), h = Math.max(8, Math.round(s.h * d * k)), at = findRoom(grid, cols, rows, w, h);
        if (!at) break;
        found.push([at[0], at[1], w, h]);
      }
    }
    todo.forEach((s, i) => { const to = this.area(found[i]); if (s.from) this.copy(s.from, to); else this.wipe(found[i]); s.set(to); });
    this.texture.needsUpdate = true;
    return back;
  }

  /** Moves everything to a sheet of the finest size, for detail as small as panel lines. False when it is one already, or has to stay as it is. */
  refine(spec, sourceMeshes) {
    if (this.w >= 4096) return false;
    const { slots, taken } = paintSlots(spec, sourceMeshes, key => (this.vp.items.get(key)?.object.children || []).some(c => c.scale.x === -1));
    const areas = slots.map(s => s.get());
    if (taken.length || !areas.every(isArea)) return false;
    const { places } = packFresh(slots, true);
    if (!places) return false;
    const old = { w: this.w, h: this.h };
    this.make(4096, 4096);
    // One layer after another, so the old and the new pixels are never all in memory at once.
    const to = places.map(p => this.area(p));
    for (const l of this.layers) { if (!l.px) continue; const px = l.px; l.px = null; this.pixels(l); slots.forEach((s, i) => this.copyIn(l.px, areas[i], to[i], { px, ...old })); l.changed = true; }
    slots.forEach((s, i) => s.set(to[i]));
    return true;
  }

  /** Takes off what a part that is gone left in a place. */
  wipe([x, y, w, h]) {
    const x0 = Math.max(0, x - PAD), x1 = Math.min(this.w, x + w + PAD);
    for (const l of this.layers) if (l.px) l.changed = true;
    for (const { px } of [this, ...this.layers]) if (px) for (let j = Math.max(0, y - PAD); j < Math.min(this.h, y + h + PAD); j++) px.fill(0, (j * this.w + x0) * 4, (j * this.w + x1) * 4);
  }

  area([x, y, w, h]) { return [x / this.w, y / this.h, (x + w) / this.w, (y + h) / this.h].map(v => Math.round(v * 1e7) / 1e7); }

  /** The paint of one place onto another, stretched to fit. */
  copy(from, to) { for (const l of this.layers) if (l.px) { this.copyIn(l.px, from, to, { px: l.px.slice(), w: this.w, h: this.h }); l.changed = true; } }

  copyIn(px, from, to, src) {
    const x0 = Math.round(to[0] * this.w) - 2, y0 = Math.round(to[1] * this.h) - 2, x1 = Math.round(to[2] * this.w) + 2, y1 = Math.round(to[3] * this.h) + 2;
    for (let y = Math.max(0, y0); y < Math.min(this.h, y1); y++) for (let x = Math.max(0, x0); x < Math.min(this.w, x1); x++) {
      const u = Math.max(0, Math.min(1, ((x + 0.5) / this.w - to[0]) / (to[2] - to[0]))), v = Math.max(0, Math.min(1, ((y + 0.5) / this.h - to[1]) / (to[3] - to[1])));
      const sx = Math.min(src.w - 1, Math.floor((from[0] + u * (from[2] - from[0])) * src.w)), sy = Math.min(src.h - 1, Math.floor((from[1] + v * (from[3] - from[1])) * src.h));
      const a = (y * this.w + x) * 4, b = (sy * src.w + sx) * 4;
      for (let q = 0; q < 4; q++) px[a + q] = src.px[b + q];
    }
  }

  // ------------------------------------------------------------ the plane's skin, as the brush sees it

  /** Reads the painted skin as it is drawn: every triangle's corners on the plane and on the sheet. A door cut from it counts where it lies when shut. */
  collect() {
    const vp = this.vp, layers = [];
    vp.planeRoot.updateMatrixWorld(true);
    for (const [key, it] of vp.items) {
      if (vp.hidden.has(key)) continue;
      it.object.traverse(o => { if (o.userData.paintLayer) layers.push([key, o]); });
    }
    const skins = layers.flatMap(([, o], li) => [o, ...(vp.windowParts || []).filter(w => w.mesh === o && w.m.userData.worn).map(w => w.m)].map(m => ({ o, li, g: m.geometry.attributes })));
    const n = skins.reduce((s, { g }) => s + g.position.count / 3, 0);
    this.pos = new Float32Array(n * 9); this.nor = new Float32Array(n * 9); this.uv = new Float32Array(n * 6);
    this.ball = new Float32Array(n * 4); this.face = new Float32Array(n * 3); this.part = new Uint16Array(n);
    this.keys = layers.map(([key]) => key);
    this.under = layers.map(([, o]) => { const c = o.userData.under || [0.6, 0.62, 0.64]; return [0, 1, 2].map(i => Math.round(Math.max(0, Math.min(1, c[i])) * 255)); });
    const p = new THREE.Vector3(), q = new THREE.Vector3(), turn = new THREE.Matrix3();
    let t = 0;
    const low = [Infinity, Infinity, Infinity], high = [-Infinity, -Infinity, -Infinity];
    skins.forEach(({ o, li, g }) => {
      const count = g.position.count / 3;
      turn.getNormalMatrix(o.matrixWorld);
      for (let i = 0; i < count; i++) {
        const ax = g.uv.array[i * 6] * this.w, ay = g.uv.array[i * 6 + 1] * this.h, bx = g.uv.array[i * 6 + 2] * this.w, by = g.uv.array[i * 6 + 3] * this.h, cx = g.uv.array[i * 6 + 4] * this.w, cy = g.uv.array[i * 6 + 5] * this.h;
        if (Math.abs((bx - ax) * (cy - ay) - (cx - ax) * (by - ay)) < 0.02) continue;      // the ends of a wing piece have no paint of their own
        this.uv.set([ax, ay, bx, by, cx, cy], t * 6);
        const m = [0, 0, 0], f = [0, 0, 0];
        for (let c = 0; c < 3; c++) {
          p.fromBufferAttribute(g.position, i * 3 + c).applyMatrix4(o.matrixWorld);
          q.fromBufferAttribute(g.normal, i * 3 + c).applyMatrix3(turn).normalize();
          const at = [-p.x, p.y, p.z], no = [-q.x, q.y, q.z];
          this.pos.set(at, t * 9 + c * 3); this.nor.set(no, t * 9 + c * 3);
          for (let k = 0; k < 3; k++) { m[k] += at[k] / 3; f[k] += no[k]; if (at[k] < low[k]) low[k] = at[k]; if (at[k] > high[k]) high[k] = at[k]; }
        }
        const l = Math.hypot(...f) || 1;
        this.face.set(f.map(v => v / l), t * 3);
        let r = 0;
        for (let c = 0; c < 3; c++) r = Math.max(r, Math.hypot(this.pos[t * 9 + c * 3] - m[0], this.pos[t * 9 + c * 3 + 1] - m[1], this.pos[t * 9 + c * 3 + 2] - m[2]));
        this.ball.set([...m, r], t * 4);
        this.part[t] = li; t++;
      }
    });
    this.tris = t; this.low = low; this.high = high;
    // Which pixels lie on a triangle: a neighbour's rim leaves those alone.
    this.inside = new Uint8Array(this.w * this.h);
    for (let i = 0; i < t; i++) this.raster(i, at => { this.inside[at] = 1; }, 0);
    // Whose skin each pixel is: bare ones take their part's colour, so the edge of the paint never shows a dark fringe.
    this.who = new Uint16Array(this.w * this.h);
    for (let i = 0; i < t; i++) this.raster(i, at => { this.who[at] = this.part[i] + 1; });
    this.compose(); this.cut();
    this.texture.needsUpdate = true;
  }

  /** Calls fn(pixel, a, b, c) for each pixel of a triangle and a thin rim round it, with the pixel's share of its three corners. */
  raster(t, fn, rim = RIM, box = null) {
    const u = this.uv, i = t * 6, ax = u[i], ay = u[i + 1], bx = u[i + 2], by = u[i + 3], cx = u[i + 4], cy = u[i + 5];
    const area = (bx - ax) * (cy - ay) - (cx - ax) * (by - ay), k = 1 / area, w = Math.abs(area);
    const ta = rim * Math.hypot(cx - bx, cy - by) / w, tb = rim * Math.hypot(ax - cx, ay - cy) / w, tc = rim * Math.hypot(bx - ax, by - ay) / w;
    let x0 = Math.max(0, Math.floor(Math.min(ax, bx, cx) - rim)), x1 = Math.min(this.w - 1, Math.ceil(Math.max(ax, bx, cx) + rim));
    let y0 = Math.max(0, Math.floor(Math.min(ay, by, cy) - rim)), y1 = Math.min(this.h - 1, Math.ceil(Math.max(ay, by, cy) + rim));
    if (box) { x0 = Math.max(x0, Math.floor(box[0] - 1)); y0 = Math.max(y0, Math.floor(box[1] - 1)); x1 = Math.min(x1, Math.ceil(box[2] + 1)); y1 = Math.min(y1, Math.ceil(box[3] + 1)); }
    for (let y = y0; y <= y1; y++) {
      const py = y + 0.5;
      for (let x = x0; x <= x1; x++) {
        const px = x + 0.5;
        let a = ((bx - px) * (cy - py) - (cx - px) * (by - py)) * k, b = ((cx - px) * (ay - py) - (ax - px) * (cy - py)) * k, c = 1 - a - b;
        if (a < -ta || b < -tb || c < -tc) continue;
        const at = y * this.w + x;
        if (a < 0 || b < 0 || c < 0) {
          if (rim === 0 || this.inside[at]) continue;
          a = Math.max(0, a); b = Math.max(0, b); c = Math.max(0, c);
          const s = 1 / (a + b + c); a *= s; b *= s; c *= s;
        }
        fn(at, a, b, c);
      }
    }
  }

  /** The painted skin under a ray (origin and direction in the plane's space): { point, normal, key } or null. */
  hit(o, d) {
    const P = this.pos, F = this.face, B = this.ball;
    let best = Infinity, tri = -1;
    for (let t = 0; t < this.tris; t++) {
      if (F[t * 3] * d[0] + F[t * 3 + 1] * d[1] + F[t * 3 + 2] * d[2] >= 0) continue;
      const mx = B[t * 4] - o[0], my = B[t * 4 + 1] - o[1], mz = B[t * 4 + 2] - o[2], along = mx * d[0] + my * d[1] + mz * d[2], r = B[t * 4 + 3];
      if (along + r < 0 || along - r > best || mx * mx + my * my + mz * mz - along * along > r * r) continue;
      const i = t * 9, ex = P[i + 3] - P[i], ey = P[i + 4] - P[i + 1], ez = P[i + 5] - P[i + 2], gx = P[i + 6] - P[i], gy = P[i + 7] - P[i + 1], gz = P[i + 8] - P[i + 2];
      const hx = d[1] * gz - d[2] * gy, hy = d[2] * gx - d[0] * gz, hz = d[0] * gy - d[1] * gx, a = ex * hx + ey * hy + ez * hz;
      if (Math.abs(a) < 1e-14) continue;
      const sx = o[0] - P[i], sy = o[1] - P[i + 1], sz = o[2] - P[i + 2], u = (sx * hx + sy * hy + sz * hz) / a;
      if (u < 0 || u > 1) continue;
      const qx = sy * ez - sz * ey, qy = sz * ex - sx * ez, qz = sx * ey - sy * ex, v = (d[0] * qx + d[1] * qy + d[2] * qz) / a;
      if (v < 0 || u + v > 1) continue;
      const s = (gx * qx + gy * qy + gz * qz) / a;
      if (s > 1e-4 && s < best) { best = s; tri = t; }
    }
    if (tri < 0) return null;
    return { point: [0, 1, 2].map(k => o[k] + d[k] * best), normal: [...F.subarray(tri * 3, tri * 3 + 3)], key: this.keys[this.part[tri]], tri, distance: best };
  }

  /** The part of a triangle's paint a ball rolled from a to b reaches: [left, bottom, right, top] in pixels. */
  reach(t, a, b, radius) {
    const P = this.pos, i = t * 9, u = this.uv, j = t * 6;
    const e = [P[i + 3] - P[i], P[i + 4] - P[i + 1], P[i + 5] - P[i + 2]], f = [P[i + 6] - P[i], P[i + 7] - P[i + 1], P[i + 8] - P[i + 2]];
    const ee = e[0] * e[0] + e[1] * e[1] + e[2] * e[2], ef = e[0] * f[0] + e[1] * f[1] + e[2] * f[2], ff = f[0] * f[0] + f[1] * f[1] + f[2] * f[2], det = ee * ff - ef * ef;
    if (!(det > 1e-14)) return null;
    // How far each sheet direction moves for a metre in space.
    const grow = q => [0, 1, 2].map(k => ((u[j + 2 + q] - u[j + q]) * (ff * e[k] - ef * f[k]) + (u[j + 4 + q] - u[j + q]) * (ee * f[k] - ef * e[k])) / det);
    const box = [0, 0, 0, 0];
    for (const q of [0, 1]) {
      const g = grow(q), at = p => u[j + q] + g[0] * (p[0] - P[i]) + g[1] * (p[1] - P[i + 1]) + g[2] * (p[2] - P[i + 2]), r = radius * Math.hypot(...g), s = at(a), z = at(b);
      box[q] = Math.min(s, z) - r; box[q + 2] = Math.max(s, z) + r;
    }
    return box;
  }

  // ------------------------------------------------------------ painting

  /** Starts a stroke: within one stroke the paint never builds up on itself. */
  begin() {
    if (!this.before || this.before.length !== this.px.length) this.before = new Uint8Array(this.px.length);
    this.before.set(this.pixels()); this.layer.changed = true; this.stack();
    if (!this.mask || this.mask.length !== this.w * this.h) this.mask = new Uint8Array(this.w * this.h); else this.mask.fill(0);
    this.dirty = null; this.changed = false;
  }

  /** Lays one pixel: the stroke's colour over what was there, by how strongly the brush covers it (0..1). */
  lay(at, cover, color, erase) {
    const m = Math.round(cover * 255);
    if (m <= this.mask[at]) return;
    this.mask[at] = m;
    const o = at * 4, a = m / 255, Q = this.layer.px;
    if (erase) Q[o + 3] = this.before[o + 3] * (1 - a) + 0.5; else over(Q, o, color, a, this.before);
    const x = at % this.w, y = (at / this.w) | 0, d = this.dirty;
    if (!this.bulk) this.composeAt(at);
    if (!d) this.dirty = [x, y, x, y]; else { if (x < d[0]) d[0] = x; if (y < d[1]) d[1] = y; if (x > d[2]) d[2] = x; if (y > d[3]) d[3] = y; }
    this.changed = true;
  }

  /** The brush drawn from one point of the skin to another ({ point, normal } each); it reaches only skin facing the same way. */
  stroke(from, to, { radius, hard = 0.7, strength = 1, color, erase = false }) {
    const a = from.point, d = sub(to.point, a), l2 = d[0] * d[0] + d[1] * d[1] + d[2] * d[2], P = this.pos, F = this.face, B = this.ball, n0 = from.normal, n1 = to.normal;
    const away = (x, y, z) => {
      const px = x - a[0], py = y - a[1], pz = z - a[2], t = l2 > 1e-12 ? Math.max(0, Math.min(1, (px * d[0] + py * d[1] + pz * d[2]) / l2)) : 0;
      return Math.hypot(px - d[0] * t, py - d[1] * t, pz - d[2] * t);
    };
    for (let t = 0; t < this.tris; t++) {
      if (away(B[t * 4], B[t * 4 + 1], B[t * 4 + 2]) > radius + B[t * 4 + 3]) continue;
      const f = t * 3;
      if (F[f] * n0[0] + F[f + 1] * n0[1] + F[f + 2] * n0[2] < 0.1 && F[f] * n1[0] + F[f + 1] * n1[1] + F[f + 2] * n1[2] < 0.1) continue;
      const i = t * 9;
      this.raster(t, (at, u, v, w) => {
        const r = away(P[i] * u + P[i + 3] * v + P[i + 6] * w, P[i + 1] * u + P[i + 4] * v + P[i + 7] * w, P[i + 2] * u + P[i + 5] * v + P[i + 8] * w) / radius;
        if (r >= 1) return;
        const e = r <= hard ? 0 : (r - hard) / (1 - hard);
        this.lay(at, strength * (1 - e * e * (3 - 2 * e)), color, erase);
      }, RIM, this.reach(t, a, to.point, radius));
    }
  }

  /**
   * Paints whole parts: `want(key)` picks them, `colour(x, y, z, up, out)` gives the colour of each point (camo.js), `where`
   * (x, y, z) limits it. `crisp`: looks at four places in each pixel, so a straight edge has no steps. Works in short turns so the page stays alive; `step` hears how far it is (0..1).
   */
  async fill(want, colour, { where = null, step = null, erase = false, crisp = false } = {}) {
    const P = this.pos, N = this.nor, U = this.uv, out = [0, 0, 0], sum = [0, 0, 0], FOUR = [[.125, .375], [-.375, .125], [.375, -.125], [-.125, -.375]], off = [0, 0, 0, 0].map(() => [0, 0, 0]);
    let turn = performance.now(); this.bulk = true;
    try {
    for (let t = 0; t < this.tris; t++) {
      if (!want(this.keys[this.part[t]])) continue;
      // A fin that leans out has no belly side: both its faces get the upper colours.
      const i = t * 9, stands = !!this.upright?.(this.keys[this.part[t]]);
      if (crisp) {
        // How far a quarter of a pixel is on the skin, each way.
        const j = t * 6, ax = U[j], ay = U[j + 1], bx = U[j + 2], by = U[j + 3], cx = U[j + 4], cy = U[j + 5], k = 1 / ((bx - ax) * (cy - ay) - (cx - ax) * (by - ay));
        FOUR.forEach(([dx, dy], n) => { const a = ((by - cy) * dx + (cx - bx) * dy) * k, b = ((cy - ay) * dx + (ax - cx) * dy) * k; for (let m = 0; m < 3; m++) off[n][m] = P[i + m] * a + P[i + 3 + m] * b - P[i + 6 + m] * (a + b); });
      }
      this.raster(t, (at, u, v, w) => {
        const x = P[i] * u + P[i + 3] * v + P[i + 6] * w, y = P[i + 1] * u + P[i + 4] * v + P[i + 7] * w, z = P[i + 2] * u + P[i + 5] * v + P[i + 8] * w;
        if (crisp) {
          const up = N[i + 1] * u + N[i + 4] * v + N[i + 7] * w; let n = 0; sum[0] = sum[1] = sum[2] = 0;
          for (const d of off) {
            if (where && !where(x + d[0], y + d[1], z + d[2])) continue;
            n++; if (!erase) { colour(x + d[0], y + d[1], z + d[2], stands ? Math.max(0, up) : up, out); for (let m = 0; m < 3; m++) sum[m] += out[m]; }
          }
          if (n) { for (let m = 0; m < 3; m++) out[m] = sum[m] / n; this.lay(at, n / 4, out, erase); }
          return;
        }
        if (where && !where(x, y, z)) return;
        if (!erase) { const up = N[i + 1] * u + N[i + 4] * v + N[i + 7] * w; colour(x, y, z, stands ? Math.max(0, up) : up, out); }
        this.lay(at, 1, out, erase);
      });
      if (performance.now() - turn > 30) {
        step?.(t / this.tris);
        await new Promise(r => setTimeout(r));
        if (!this.px) return;
        turn = performance.now();
      }
    }
    } finally { this.bulk = false; }
    if (this.dirty) this.compose(...this.dirty);
  }

  /**
   * How wide a part really is along its place on the sheet: gives (u0, u1) -> [least, most] metres across the whole height of its areas, for
   * places u from 0 to `long`. A body's end is far narrower than its middle, though both fill the same height of the sheet.
   */
  girth(key, areas, long, bins = 160) {
    const P = this.pos, U = this.uv, sum = new Float64Array(bins), share = new Float64Array(bins);
    for (let t = 0; t < this.tris; t++) {
      if (this.keys[this.part[t]] !== key) continue;
      const i = t * 9, j = t * 6, us = [U[j], U[j + 2], U[j + 4]].map(x => x / this.w), mv = (U[j + 1] + U[j + 3] + U[j + 5]) / 3 / this.h, mu = (us[0] + us[1] + us[2]) / 3;
      const a = areas.find(r => mu >= r[0] - 1e-6 && mu <= r[2] + 1e-6 && mv >= r[1] - 1e-6 && mv <= r[3] + 1e-6);
      if (!a) continue;
      const x1 = U[j + 2] - U[j], y1 = U[j + 3] - U[j + 1], x2 = U[j + 4] - U[j], y2 = U[j + 5] - U[j + 1], det = x1 * y2 - x2 * y1;
      if (Math.abs(det) < 1e-9) continue;
      const wide = Math.hypot(...[0, 1, 2].map(k => ((P[i + 6 + k] - P[i + k]) * x1 - (P[i + 3 + k] - P[i + k]) * x2) / det)) * (a[3] - a[1]) * this.h;
      const at = x => Math.max(0, Math.min(bins - 1, Math.floor((x - a[0]) / (a[2] - a[0]) * bins))), b0 = at(Math.min(...us)), b1 = at(Math.max(...us)), part = Math.abs(det) / (b1 - b0 + 1);
      for (let b = b0; b <= b1; b++) { sum[b] += wide * part; share[b] += part; }
    }
    return (u0, u1) => {
      let least = Infinity, most = 0;
      for (let b = Math.max(0, Math.floor(u0 / long * bins)); b <= Math.min(bins - 1, Math.floor(u1 / long * bins)); b++) if (share[b]) { const w = sum[b] / share[b]; least = Math.min(least, w); most = Math.max(most, w); }
      return most ? [least, most] : null;
    };
  }

  /**
   * Goes over the whole skin with what is known of each place (skinlines.js). `nets`: each part's panels; `slots`: key -> its places on the sheet;
   * `put(at, skin, x, y, z, nx, ny, nz)` hears every pixel once and writes the layers. `leave(key)`: parts to leave bare where nobody painted them.
   */
  async detail(nets, slots, look, put, step = null, leave = () => false) {
    const P = this.pos, N = this.nor, U = this.uv, seen = new Uint8Array(this.w * this.h), s = {};
    let turn = performance.now();
    for (let t = 0; t < this.tris; t++) {
      const key = this.keys[this.part[t]], net = nets.get(key), i = t * 9, j = t * 6, left = leave(key);
      const mu = (U[j] + U[j + 2] + U[j + 4]) / 3 / this.w, mv = (U[j + 1] + U[j + 3] + U[j + 5]) / 3 / this.h;
      const a = net && (slots.get(key) || []).find(r => mu >= r[0] - 1e-6 && mu <= r[2] + 1e-6 && mv >= r[1] - 1e-6 && mv <= r[3] + 1e-6);
      // Metres for each pixel of the sheet, both ways, on this triangle.
      const e = [0, 1, 2].map(k => P[i + 3 + k] - P[i + k]), f = [0, 1, 2].map(k => P[i + 6 + k] - P[i + k]);
      const x1 = U[j + 2] - U[j], y1 = U[j + 3] - U[j + 1], x2 = U[j + 4] - U[j], y2 = U[j + 5] - U[j + 1], det = x1 * y2 - x2 * y1;
      const pu = Math.hypot(...e.map((v, k) => (v * y2 - f[k] * y1) / det)), pv = Math.hypot(...e.map((v, k) => (f[k] * x1 - v * x2) / det));
      const high = a ? (a[3] - a[1]) * this.h : 1, wide = pv * high;
      this.raster(t, (at, u, v, w) => {
        const x = P[i] * u + P[i + 3] * v + P[i + 6] * w, y = P[i + 1] * u + P[i + 4] * v + P[i + 7] * w, z = P[i + 2] * u + P[i + 5] * v + P[i + 8] * w;
        if (seen[at] || (left && this.px[at * 4 + 3] < 128)) return;
        seen[at] = 1; s.wing = 0;
        if (a) look(net, ((at % this.w + 0.5) / this.w - a[0]) / (a[2] - a[0]) * net.long, (((at / this.w) | 0) + 0.5 - a[1] * this.h) / high, pu, pv, wide, s);
        else { s.line = s.bold = s.screw = s.tone = s.smear = s.patch = s.edge = s.foot = s.nose = 0; s.front = 9; }
        put(at, s, x, y, z, N[i] * u + N[i + 3] * v + N[i + 6] * w, N[i + 1] * u + N[i + 4] * v + N[i + 7] * w, N[i + 2] * u + N[i + 5] * v + N[i + 8] * w);
      });
      if (performance.now() - turn > 30) { step?.(t / this.tris); await new Promise(r => setTimeout(r)); if (!this.px) return; turn = performance.now(); }
    }
  }

  /** How dark and how bright the paint is round a place of the skin, 0 to 255: [low, high], without the last tenth at either end. */
  brightness({ at, normal: n }, r = 0.06) {
    const F = this.face, B = this.ball, P = this.pos, seen = [];
    for (let t = 0; t < this.tris; t++) {
      if (F[t * 3] * n[0] + F[t * 3 + 1] * n[1] + F[t * 3 + 2] * n[2] < 0.35 || Math.hypot(B[t * 4] - at[0], B[t * 4 + 1] - at[1], B[t * 4 + 2] - at[2]) > r + B[t * 4 + 3]) continue;
      const i = t * 9;
      this.raster(t, (px, a, b, w) => {
        if (Math.hypot(...[0, 1, 2].map(m => P[i + m] * a + P[i + 3 + m] * b + P[i + 6 + m] * w - at[m])) > r) return;
        seen.push(this.px[px * 4] * 0.3 + this.px[px * 4 + 1] * 0.59 + this.px[px * 4 + 2] * 0.11);
      }, 0, this.reach(t, at, at, r));
    }
    seen.sort((a, b) => a - b);
    return seen.length ? [seen[Math.floor(seen.length * 0.1)], seen[Math.floor((seen.length - 1) * 0.9)], seen[seen.length >> 1]] : [128, 128, 128];
  }

  /** Lays a picture on the skin at a point: { at, normal, up }, `h` metres high; lettering on both sides reads the right way round. */
  stamp({ at, normal, up, h }, picture, ratio) {
    const g = picture.getContext('2d', { willReadFrequently: true }), W = picture.width, H = picture.height, d = g.getImageData(0, 0, W, H).data;
    const dot = (a, b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2], unit = v => { const l = Math.hypot(...v) || 1; return v.map(q => q / l); };
    const n = unit(normal), k = dot(up, n), v = unit(up.map((q, i) => q - n[i] * k)), r = [n[1] * v[2] - n[2] * v[1], n[2] * v[0] - n[0] * v[2], n[0] * v[1] - n[1] * v[0]];   // (x is to the plane's right, y up, z ahead)
    const Q = this.pixels(), hw = h * ratio / 2, hh = h / 2, reach = Math.hypot(hw, hh), P = this.pos, F = this.face, B = this.ball, c = [0, 0, 0];
    for (let t = 0; t < this.tris; t++) {
      if (F[t * 3] * n[0] + F[t * 3 + 1] * n[1] + F[t * 3 + 2] * n[2] < 0.35) continue;
      if (Math.hypot(B[t * 4] - at[0], B[t * 4 + 1] - at[1], B[t * 4 + 2] - at[2]) > reach + B[t * 4 + 3]) continue;
      const i = t * 9;
      // One pixel to the right and one down on the sheet, in the picture's own pixels.
      const U = this.uv, j = t * 6, x1 = U[j + 2] - U[j], y1 = U[j + 3] - U[j + 1], x2 = U[j + 4] - U[j], y2 = U[j + 5] - U[j + 1], det = x1 * y2 - x2 * y1 || 1e-9;
      const e1 = [0, 1, 2].map(m => P[i + 3 + m] - P[i + m]), e2 = [0, 1, 2].map(m => P[i + 6 + m] - P[i + m]);
      const step = (a, b) => { const q = e1.map((v, m) => v * a + e2[m] * b); return [dot(q, r) / hw * W / 2, -dot(q, v) / hh * H / 2]; };
      const across = step(y2 / det, -y1 / det), down = step(-x2 / det, x1 / det);
      this.raster(t, (px, a, b, w) => {
        const q = [0, 1, 2].map(m => P[i + m] * a + P[i + 3 + m] * b + P[i + 6 + m] * w - at[m]);
        const x = dot(q, r) / hw, y = dot(q, v) / hh;
        if (Math.abs(x) >= 1 || Math.abs(y) >= 1 || Math.abs(dot(q, n)) > 0.35) return;
        // The picture averaged over what the pixel covers on the skin: small letters stay whole.
        const X = (x + 1) / 2 * W, Y = (1 - y) / 2 * H;
        let cover = 0, red = 0, green = 0, blue = 0;
        for (let i = 0; i < 16; i++) {
          const p = ((i & 3) - 1.5) / 4, o2 = ((i >> 2) - 1.5) / 4, sx = Math.floor(X + p * across[0] + o2 * down[0]), sy = Math.floor(Y + p * across[1] + o2 * down[1]);
          if (sx < 0 || sy < 0 || sx >= W || sy >= H) continue;
          const o = (sy * W + sx) * 4, m = d[o + 3]; cover += m; red += d[o] * m; green += d[o + 1] * m; blue += d[o + 2] * m;
        }
        if (cover < 8) return;
        c[0] = red / cover; c[1] = green / cover; c[2] = blue / cover;
        over(Q, px * 4, c, cover / 4080 * 0.94); this.changed = true;
      }, RIM, this.reach(t, at, at, reach));
    }
  }

  /** The colour painted at a point of the skin. */
  colourAt({ tri, point }) {
    let best = Infinity, found = null;
    const P = this.pos, i = tri * 9;
    this.raster(tri, (at, u, v, w) => {
      const r = Math.hypot(P[i] * u + P[i + 3] * v + P[i + 6] * w - point[0], P[i + 1] * u + P[i + 4] * v + P[i + 7] * w - point[1], P[i + 2] * u + P[i + 5] * v + P[i + 8] * w - point[2]);
      if (r < best) { best = r; found = [...this.px.subarray(at * 4, at * 4 + 3)]; }
    });
    return found || this.under[this.part[tri]];
  }

  /** Sends what changed since the last call to the graphics card. */
  show() {
    const d = this.dirty;
    if (!d) return;
    this.dirty = null;
    const r = this.vp.renderer, gl = r.getContext(), made = r.properties.get(this.texture).__webglTexture;
    if (!made || this.texture.version !== r.properties.get(this.texture).__version) this.texture.needsUpdate = true;
    else {
      r.state.bindTexture(gl.TEXTURE_2D, made);
      gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, false); gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, false); gl.pixelStorei(gl.UNPACK_ALIGNMENT, 4);
      gl.pixelStorei(gl.UNPACK_ROW_LENGTH, this.w);
      gl.texSubImage2D(gl.TEXTURE_2D, 0, d[0], d[1], d[2] - d[0] + 1, d[3] - d[1] + 1, gl.RGBA, gl.UNSIGNED_BYTE, this.px, (d[1] * this.w + d[0]) * 4);
      gl.pixelStorei(gl.UNPACK_ROW_LENGTH, 0);
      gl.generateMipmap(gl.TEXTURE_2D);
    }
    this.vp.requestRender();
  }

  /** Puts a picture painted elsewhere in the place of the sheet (stretched to it). */
  async replace(file) {
    const image = await createImageBitmap(file, { premultiplyAlpha: 'none', colorSpaceConversion: 'none' });
    if (Math.abs(image.width / image.height - this.w / this.h) > 0.02) { image.close(); throw new Error('That picture has another shape than the paint sheet. Save the paint as a picture first and work on that.'); }
    const { w, h } = this, c = new OffscreenCanvas(w, h), g = c.getContext('2d', { willReadFrequently: true });
    g.drawImage(image, 0, 0, w, h); image.close();
    const d = g.getImageData(0, 0, w, h).data;
    const px = this.pixels();
    for (let y = 0; y < h; y++) px.set(d.subarray((h - 1 - y) * w * 4, (h - y) * w * 4), y * w * 4);
    this.layer.changed = true; this.compose(); this.dirty = [0, 0, w - 1, h - 1];
    this.changed = true;
  }

  /** Lays the active layer onto the one under it, as strong as it is; the one under it is active then. False when they don't go together. */
  mergeDown() {
    const l = this.layer, b = this.layers[this.active - 1];
    if (!b || b.kind !== 'paint') return false;
    if (l.px) {
      const Q = this.pixels(b), q = l.px, c = [0, 0, 0], k = l.hidden ? 0 : l.opacity / 255;
      for (let o = 0; o < q.length; o += 4) {
        const e = q[o + 3] * k; if (!e) continue;
        if (l.kind === 'paint') { c[0] = q[o]; c[1] = q[o + 1]; c[2] = q[o + 2]; over(Q, o, c, e); continue; }
        // Where nothing is painted under it, the part's own colour is what gets shaded.
        if (Q[o + 3] < 255) { const w = this.who?.[o / 4], u = w ? this.under[w - 1] : null; if (!u) continue; const a = Q[o + 3] / 255; for (let m = 0; m < 3; m++) Q[o + m] = u[m] + (Q[o + m] - u[m]) * a + 0.5; Q[o + 3] = 255; }
        for (let m = 0; m < 3; m++) Q[o + m] = Math.min(255, Q[o + m] * (1 + (q[o + (l.kind === 'lines' ? 0 : m)] / EVEN - 1) * e) + 0.5);
      }
      b.changed = true;
    }
    this.layers.splice(this.active, 1); this.active--;
    return true;
  }

  /** How many pixels of the sheet a metre of the skin gets, on average. */
  get fine() {
    let on = 0, off = 0; const P = this.pos, U = this.uv;
    for (let t = 0; t < this.tris; t++) {
      const i = t * 9, j = t * 6, a = [0, 1, 2].map(k => P[i + 3 + k] - P[i + k]), b = [0, 1, 2].map(k => P[i + 6 + k] - P[i + k]);
      on += Math.abs((U[j + 2] - U[j]) * (U[j + 5] - U[j + 1]) - (U[j + 4] - U[j]) * (U[j + 3] - U[j + 1])); off += Math.hypot(a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]);
    }
    return off > 0 ? Math.sqrt(on / off) : Infinity;
  }

  /** All layers as one that looks the same; `bumps` names the picture of what the light made of them. Nothing of the old layers is changed. */
  flatten(bumps = null) {
    this.compose();
    this.layers = [freshLayer({ id: 'base', px: this.px.slice(), changed: true })]; this.active = 0; this.kept = bumps; this.changed = true;
  }

  /** The rows of the sheet, or of a layer's own pixels, as a PNG holds them (a copy: painting can go on while it is packed). */
  rows(px = this.px) { return rowsOf(px, this.w, this.h); }
}

/** A picture stretched to another size, each pixel from the nearest one. */
function stretched({ w, h, px }, W, H) {
  const out = new Uint8Array(W * H * 4), from = new Uint32Array(px.buffer, px.byteOffset, w * h), to = new Uint32Array(out.buffer);
  for (let y = 0; y < H; y++) { const sy = Math.floor(y * h / H) * w; for (let x = 0; x < W; x++) to[y * W + x] = from[sy + Math.floor(x * w / W)]; }
  return out;
}

/** Whether nothing at all is on a layer. */
export function blank(px) { for (let i = 3; i < px.length; i += 4) if (px[i]) return false; return true; }

/** The most a merged plane's pictures take, in bytes: its colours, and its bumps. */
export const MERGED = { sheet: 1250e3, relief: 800e3 };

/**
 * Rows as a PNG file, colours under see-through pixels kept (a canvas would drop them and leave dark edges). A file over `most` bytes is made
 * again with fewer shades until it fits. The rows are used up.
 */
export const packSheet = ({ w, h, raw }, which = 'sheet', most = 4 * 1024 * 1024 - 200, bumps = which === 'relief') => ask('pack', { rows: { w, h, raw }, which, most, bumps }, [raw.buffer]);

/** The name the picture store gives a file: by its content. */
export async function pictureName(file) {
  const sum = new Uint8Array(await crypto.subtle.digest('SHA-1', await file.arrayBuffer()));
  return [...sum].map(b => b.toString(16).padStart(2, '0')).join('') + '.png';
}
