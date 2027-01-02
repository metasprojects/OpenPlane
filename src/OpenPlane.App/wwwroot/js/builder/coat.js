// A coat of paint made out of sight: the plane in the view stays as it is until the new one is ready. First a quick look, the colours alone on a small
// sheet; then the real one with panel lines, lettering, dirt and chips (paintmode.js draws both, sheetwork.js packs them).
import * as THREE from 'three';
import { startPaint } from './paintmode.js';
import { PaintSheet, freshLayer, pictureName, MERGED } from './paint.js';
import { ask } from './sheetwork.js';

const copy = o => JSON.parse(JSON.stringify(o));
export const PAINT = ['paint_sheet', 'paint_relief', 'paint_layers'];

/** A plane's skin as the view would show it painted, without showing it: what the paint sheet reads, for `keys` (null: every part). Gives parts without a place on the sheet one. */
export function skinOf(vp, spec, sourceMeshes, keys = null) {
  const was = vp.spec, live = vp.livePaint, blank = spec.paint_sheet ? null : new THREE.DataTexture(new Uint8Array(4), 1, 1);
  try {
    if (blank) vp.livePaint = blank;
    vp.setPlane(spec);
    const places = new PaintSheet(vp); if (spec.paint_sheet) { places.name = spec.paint_sheet; places.w = places.h = 4096; }
    if (places.assign(spec, sourceMeshes, true).length) vp.setPlane(spec);
    places.dispose();
    vp.planeRoot.updateMatrixWorld(true);
    const items = new Map();
    for (const [key, it] of vp.items) {
      if (vp.hidden.has(key)) continue;
      const list = []; if (!keys || keys.has(key)) it.object.traverse(o => { if (o.userData.paintLayer) list.push({ geometry: o.geometry, userData: o.userData, matrixWorld: o.matrixWorld.clone() }); });
      items.set(key, { kind: it.kind, object: { children: it.object.children.map(c => ({ scale: { x: c.scale.x } })), traverse: f => list.forEach(f) } });
    }
    return items;
  } finally { vp.livePaint = live; if (was) vp.setPlane(was); blank?.dispose(); }
}

/**
 * Paints `spec` and keeps the pictures in the page. `skin`: from skinOf; `scheme`: as in camo.js; `wear` 0 to 2; `size` of the sheet; `detail`: the lines, dirt and chips too;
 * `letters`; `base`: { sheet, relief }, files of the paint that stays on the other parts. `stop()`: true ends it. Returns { sheet, relief } (names) and `smooth` (its lines are in them: the usual ones would be there twice), or null when stopped.
 */
export async function paintCoat({ vp, spec, sourceMeshes, skin, scheme, wear = 0.6, size = 2048, detail = false, letters = true, base = null, stop = () => false }) {
  const s = copy(spec); for (const k of PAINT) delete s[k];
  // The view, as far as painting asks for it; nothing of this reaches the screen.
  const aside = Object.create(vp, Object.fromEntries(Object.entries({ items: skin, hidden: new Set(), livePaint: null, liveRelief: null, scene: new THREE.Group(), setPlane() {}, requestRender() {}, paintLayers: () => [] }).map(([k, value]) => [k, { value, writable: true }])));
  const mode = await startPaint({ S: { spec: s, sourceMeshes, destroyed: true }, vp: aside, change() {}, say() {}, render() {}, settle() {}, left() {} });
  if (!mode) return null;
  const { sheet, settings } = mode, before = { scheme: settings.scheme, skin: { ...settings.skin } }, end = () => { mode.drop(); sheet.dispose(); };
  const watch = setInterval(() => { if (stop()) end(); }, 20);
  try {
    if (stop()) return null;
    // The layers go together in the worker; here only where somebody asks how bright a place is.
    sheet.compose = () => {}; sheet.cut = () => {};
    if (sheet.w !== size) { sheet.layers = [freshLayer({ id: 'base' })]; sheet.active = 0; sheet.make(size, size); sheet.collect(); }
    const bright = sheet.brightness, draw = sheet.detail;
    sheet.brightness = (m, r) => {
      sheet.stack(); const F = sheet.face, B = sheet.ball, n = m.normal, at = m.at;
      for (let t = 0; t < sheet.tris; t++) if (F[t * 3] * n[0] + F[t * 3 + 1] * n[1] + F[t * 3 + 2] * n[2] >= 0.35 && Math.hypot(B[t * 4] - at[0], B[t * 4 + 1] - at[1], B[t * 4 + 2] - at[2]) <= r + B[t * 4 + 3]) sheet.raster(t, sheet.composeAt, 0, sheet.reach(t, at, at, r));
      return bright.call(sheet, m, r);
    };
    sheet.detail = (nets, slots, look, put, step, leave) => { if (sheet.keys.some(leave)) PaintSheet.prototype.compose.call(sheet); return draw.call(sheet, nets, slots, look, put, step, leave); };
    settings.scheme = { ...scheme, colors: [...scheme.colors], seed: scheme.seed || 3 }; Object.assign(settings.skin, { wear, chips: Math.round(wear * 40) / 1000, letters });
    const [colours, lines] = mode.jobs(); sheet.begin(); await colours(() => {});
    if (detail && !stop()) await lines(() => {});
    if (stop() || !sheet.px) return null;
    clearInterval(watch);
    const layers = sheet.layers.filter(l => l.px).map(({ px, kind, finish, made, opacity }) => ({ px, kind, finish, made, opacity }));
    const got = await ask('merge', { w: size, h: size, layers, who: sheet.who, under: sheet.under, base, most: MERGED }, [...layers.map(l => l.px.buffer), sheet.who.buffer]);
    if (stop()) return null;
    const names = {}; for (const k of ['sheet', 'relief']) if (got[k]) { names[k] = await pictureName(got[k]); vp.keepPicture(names[k], got[k]); }
    await Promise.all(Object.entries(names).map(([k, n]) => { vp.decalTexture(n, k === 'sheet'); return vp.loadDecal(n); }));
    return stop() ? null : { sheet: names.sheet, relief: names.relief || null, smooth: detail };
  } finally { clearInterval(watch); settings.scheme = before.scheme; Object.assign(settings.skin, before.skin); end(); }
}

/** The file of a picture the plane uses. */
export async function pictureFile(vp, name) {
  const kept = vp.pictures.get(name)?.file; if (kept) return kept;
  const r = await fetch(`/api/references/${encodeURIComponent(name)}`); if (!r.ok) throw new Error("The plane's paint isn't here any more.");
  return r.blob();
}
