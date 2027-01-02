// Paint mode: brush, bands, fills and camouflage schemes on the plane itself, both sides at once if wanted. The panel takes
// the place of the properties while it is on; every stroke is one undo step.
import * as THREE from 'three';
import { html, esc, toast, showError } from '../ui.js';
import { icon } from '../icons.js';
import { PaintSheet, packSheet, pictureName, freshLayer, filedLayer, blank, EVEN, MOST_LAYERS, MERGED } from './paint.js';
import { PATTERNS, SCHEMES, pattern, rgbOf, CRISP, LEVEL } from './camo.js';
import { u2w } from './viewport.js';
import { USUAL, netsFor, skinAt, lineShade, lineDepth, wearShade, serviceMarks, drawMark } from './skinlines.js';
import { stainSources, grime, chipped } from './wear.js';
import { paintSlots } from './paint.js';
import { isArea } from './paintlayout.js';
import { materialById } from './parts.js';

const TOOLS = [
  ['brush', 'Brush', 'brush', 'Paint where you drag. Hold Shift and click for a straight line from the last spot.'],
  ['band', 'Band', 'band', 'A band as wide as the brush: round a body, or front to back on a wing or fin.'],
  ['fill', 'Fill', 'fill', 'One part in the brush colour.'],
  ['scheme', 'Pattern', 'camo', 'One part in the scheme below.'],
  ['letters', 'Lettering', 'edit', 'Your own words or a warning sign, painted on where you click. Both sides at once reads right on each.'],
  ['erase', 'Eraser', 'eraser', 'Takes the paint off again.'],
  ['pick', 'Pick', 'pick', 'Take a colour from the plane.'],
];
/** The layers the app draws itself, from the lowest up. */
const DRAWN = [
  ['letters', { name: 'Service lettering' }],
  ['lines', { name: 'Panel lines and screws', kind: 'lines' }],
  ['wear', { name: 'Dirt and soot', kind: 'shade' }],
  ['chips', { name: 'Chipped paint', finish: 'metal' }],
];
const HELP = Object.fromEntries(TOOLS.map(([id, , , t]) => [id, t]));
const SIZE = { min: 0.004, max: 4 }, HIGH = { min: 0.015, max: 2 };
const SIGNS = [['', 'Words'], ['rescue', 'Rescue arrow'], ['seat', 'Ejection seat'], ['propeller', 'Propeller'], ['intake', 'Jet intake'], ['badge', 'Training squadron badge']];
const hexOf = c => '#' + c.slice(0, 3).map(v => Math.round(Math.max(0, Math.min(255, v))).toString(16).padStart(2, '0')).join('');

// Kept while the app is open, so the brush is as it was left.
const set = { tool: 'brush', color: '#c8372d', size: 0.25, soft: 0.25, strength: 1, both: true, letter: { text: 'NO STEP', sign: '', h: 0.12, turn: 0, bold: false }, scheme: { ...SCHEMES[0], colors: [...SCHEMES[0].colors], seed: 3 }, recent: [], skin: { ...USUAL, chips: 0.4, letters: true, number: '05', unit: 'MP' } };
const thumbs = new Map();

/** A little picture of a scheme: a patch of skin 9 m long seen from the side, with the belly at its lower edge. */
export function thumb(s) {
  const key = JSON.stringify([s.type, s.colors, s.size, s.soft, s.belly, s.seed]);
  if (!thumbs.has(key)) {
    const w = 84, h = 44, c = document.createElement('canvas'); c.width = w; c.height = h;
    const g = c.getContext('2d'), d = g.createImageData(w, h), out = [0, 0, 0], f = pattern({ seed: 3, ...s }, [-1.2, 1.2]);
    for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) {
      const up = 1 - 2 * y / (h - 1);
      f(0.8, up * 1.6, x / w * 9, up, out);
      d.data.set([out[0], out[1], out[2], 255], (y * w + x) * 4);
    }
    g.putImageData(d, 0, 0);
    if (thumbs.size > 60) thumbs.clear();
    thumbs.set(key, c.toDataURL());
  }
  return thumbs.get(key);
}

/**
 * Starts painting. `app` gives it the builder: { S, vp, change(fn, final, opts), say(text), render() (the panel again),
 * settle() (the places given out are no step of the player's), left() }. Resolves to the mode, or null when it can't start
 * (the player has been told why).
 */
export async function startPaint(app) {
  const { S, vp, change, say, render, settle } = app;
  const sheet = new PaintSheet(vp);
  const mode = { active: true };
  let last = null, down = false, moved = null, queue = Promise.resolve(), job = Promise.resolve(), waiting = 0, reading = 0, busy = '', wholeScheme = false, added = [], gone = false;

  const ring = new THREE.LineLoop(new THREE.BufferGeometry().setFromPoints(Array.from({ length: 49 }, (_, i) => new THREE.Vector3(Math.cos(i / 48 * 2 * Math.PI), Math.sin(i / 48 * 2 * Math.PI), 0))),
    new THREE.LineBasicMaterial({ color: 0xffffff, depthTest: false, transparent: true, opacity: 0.9 }));
  ring.renderOrder = 30; ring.visible = false;

  /** Reads the plane again: after an undo, or when parts were shown or hidden. */
  async function read() {
    await sheet.open(S.spec);
    if (gone) return;
    lay();
    vp.setPlane(S.spec);
    added = sheet.assign(S.spec, S.sourceMeshes);
    lay();                                  // a new sheet may have been needed
    if (added.length) { vp.setPlane(S.spec); settle(); }
    sheet.collect();
    lay();
  }

  /** Puts the sheet and its bumps on the plane in the view. */
  function lay() {
    const relief = sheet.reliefTexture || (sheet.kept ? vp.decalTexture(sheet.kept, false) : null);
    vp.livePaint = sheet.texture; vp.liveRelief = relief;
    for (const m of vp.paintLayers()) { m.material.map = sheet.texture; m.material.setRelief(relief); }
    vp.requestRender();
  }

  /** Keeps the paint as it is now and notes it in the plane: one undo step. `also(spec)`: what else changes with it. */
  function store(also = null) {
    if (sheet.embossed || sheet.reliefTexture) { sheet.cut(); lay(); }
    const layers = [...sheet.layers], filed = layers.map(filedLayer), plain = sheet.plain, todo = new Map(), rows = sheet.rows(), bumps = sheet.reliefPx ? sheet.rows(sheet.reliefPx) : null, kept = sheet.kept;
    layers.forEach((l, i) => {
      if (!l.changed) return;
      l.changed = false;
      if (l.px && blank(l.px)) l.px = null;
      todo.set(i, l.px && !plain ? sheet.rows(l.px) : null);
    });
    added = [];
    waiting++;
    const keep = async (rows, which) => { const file = await packSheet(rows, which), image = await pictureName(file); vp.keepPicture(image, file); return image; };
    queue = queue.then(async () => {
      try {
        const [image, relief, ...packed] = await Promise.all([keep(rows, 'sheet'), bumps && keep(bumps, 'relief'), ...[...todo].map(([i, r]) => r && keep(r, layers[i].made || 'layer'))]);
        if (gone) return;
        [...todo.keys()].forEach((i, k) => { layers[i].picture = packed[k]; });
        if (plain) layers[0].picture = image;
        filed.forEach((f, i) => { if (layers[i].picture) f.picture = layers[i].picture; else delete f.picture; });
        sheet.name = image;
        change(s => {
          s.paint_sheet = image;
          if (relief || (plain && kept)) s.paint_relief = relief || kept; else delete s.paint_relief;
          if (plain) delete s.paint_layers; else s.paint_layers = filed;
          also?.(s);
        }, true, { inspector: false, paint: true });
      } catch (e) { showError(e, "Couldn't keep the paint:"); }
      finally { waiting--; }
    });
    return queue;
  }

  const ray = (x, y) => {
    const r = vp.raycaster(x, y).ray;
    return sheet.hit([-r.origin.x, r.origin.y, r.origin.z], [-r.direction.x, r.direction.y, r.direction.z]);
  };
  const flip = h => ({ ...h, point: [-h.point[0], h.point[1], h.point[2]], normal: [-h.normal[0], h.normal[1], h.normal[2]] });
  const brush = () => ({ radius: set.size, hard: 1 - set.soft * 0.98, strength: set.strength, color: rgbOf(set.color), erase: set.tool === 'erase' });

  /** The brush from one place on the screen to another, in steps small enough to follow the skin. */
  function drag(from, x, y) {
    const n = from ? Math.min(120, Math.max(1, Math.ceil(Math.hypot(x - from.x, y - from.y) / 14))) : 1;
    let at = from?.hit || null, b = brush();
    for (let i = 1; i <= n; i++) {
      const h = ray(from ? from.x + (x - from.x) * i / n : x, from ? from.y + (y - from.y) * i / n : y);
      if (h) {
        // Over an edge to a part far behind, the brush lands afresh instead of drawing through the air between them.
        const near = at && Math.hypot(...h.point.map((v, k) => v - at.point[k])) < Math.max(4 * set.size, 0.12 * h.distance);
        const a = near ? at : h;
        sheet.stroke(a, h, b);
        if (set.both) sheet.stroke(flip(a), flip(h), b);
      }
      at = h;
    }
    sheet.show();
    return { x, y, hit: at };
  }

  /** The lettering as it will be painted at a place: upright on the sides, its top to the nose on top of the plane and under it. */
  function wordsAt(h) {
    const l = set.letter, n = h.normal, flat = Math.abs(n[1]) > 0.75, a = l.turn * Math.PI / 180;
    let up = flat ? [0, 0, 1] : [0, 1, 0];
    const k = up[0] * n[0] + up[1] * n[1] + up[2] * n[2]; up = up.map((v, i) => v - n[i] * k); const len = Math.hypot(...up) || 1; up = up.map(v => v / len);
    const side = [n[1] * up[2] - n[2] * up[1], n[2] * up[0] - n[0] * up[2], n[0] * up[1] - n[1] * up[0]];
    up = up.map((v, i) => v * Math.cos(a) + side[i] * Math.sin(a));
    return { at: h.point, normal: n, up, h: l.h, color: set.color, bold: l.bold, ...(l.sign ? { sign: l.sign } : { text: l.text }) };
  }
  const canvas = (w, h) => new OffscreenCanvas(w, h);
  let ghost = null;
  function preview(h) {
    if (ghost) ghost.visible = false;
    if (!h || set.tool !== 'letters' || !(set.letter.sign || set.letter.text.trim())) return;
    const m = wordsAt(h), key = JSON.stringify([m.text, m.sign, m.color, m.bold]);
    if (!ghost) { ghost = new THREE.Mesh(new THREE.PlaneGeometry(1, 1), new THREE.MeshBasicMaterial({ transparent: true, opacity: 0.85, depthTest: false, side: THREE.DoubleSide })); ghost.renderOrder = 30; vp.scene.add(ghost); }
    if (ghost.userData.key !== key) {
      const d = drawMark(m, canvas); ghost.material.map?.dispose(); ghost.material.map = new THREE.CanvasTexture(d.canvas); ghost.material.map.colorSpace = THREE.SRGBColorSpace; ghost.material.needsUpdate = true;
      ghost.userData = { key, ratio: d.ratio };
    }
    const z = u2w(m.normal).normalize(), y = u2w(m.up).normalize(), x = new THREE.Vector3().crossVectors(y, z);
    ghost.visible = true; ghost.matrixAutoUpdate = false;
    ghost.matrix.makeBasis(x.multiplyScalar(m.h * ghost.userData.ratio), y.multiplyScalar(m.h), z).setPosition(u2w(m.at.map((v, i) => v + m.normal[i] * 0.01)));
  }
  function letters(h) {
    const m = wordsAt(h);
    if (!m.sign && !m.text.trim()) { say('Type the words first.'); return; }
    remember();
    return work('Lettering…', async () => {
      sharpen();
      const d = drawMark(m, canvas);
      sheet.stamp(m, d.canvas, d.ratio);
      if (set.both && Math.abs(h.point[0]) > 0.05) { const o = flipMark(m), f = drawMark(o, canvas); sheet.stamp(o, f.canvas, f.ratio); }
      sheet.compose(); sheet.changed = true; sheet.dirty = [0, 0, sheet.w - 1, sheet.h - 1];
    });
  }

  function cursor(h) {
    preview(h);
    ring.visible = !!h && ['brush', 'erase', 'band'].includes(set.tool);
    if (!ring.visible) { vp.requestRender(); return; }
    ring.position.copy(u2w(h.point.map((v, i) => v + h.normal[i] * 0.01)));
    ring.quaternion.setFromUnitVectors(new THREE.Vector3(0, 0, 1), u2w(h.normal).normalize());
    ring.scale.setScalar(set.size);
    vp.requestRender();
  }

  const pair = key => (vp.items.get(key)?.object.children || []).some(c => c.scale.x === -1) || /^wing/.test(key);
  let gather = null;
  function work(text, run) { if (gather) gather.push(run); else if (!busy) job = labour(text, run); return job; }
  async function labour(text, run) {
    busy = text; render();
    let also = null;
    try { sheet.begin(); also = await run(p => { const el = document.getElementById('paint-busy'); if (el) el.textContent = `${text} ${Math.round(p * 100)}%`; }); if (gone) return; sheet.show(); if (sheet.changed) await store(typeof also === 'function' ? also : null); }
    catch (e) { showError(e, "Couldn't paint:"); }
    finally { busy = ''; if (!gone) render(); }
  }
  /** The layer one of the app's own drawings goes on, emptied: over the player's paint, in DRAWN's order. */
  function drawn(which) {
    const order = DRAWN.map(([k]) => k), at = order.indexOf(which);
    let l = sheet.layers.find(x => x.made === which);
    if (!l) {
      if (sheet.layers.length >= MOST_LAYERS) throw new Error(`A plane can have ${MOST_LAYERS} layers of paint. Merge or remove one first.`);
      l = freshLayer({ ...DRAWN[at][1], made: which });
      const next = sheet.layers.findIndex(x => x.made && order.indexOf(x.made) > at);
      const own = sheet.layer;
      sheet.layers.splice(next < 0 ? sheet.layers.length : next, 0, l);
      sheet.active = sheet.layers.indexOf(own);
    }
    l.px = null; l.changed = true; l.hidden = false;
    return l;
  }
  /** Paint goes on a layer of the player's own: the app's drawings only take the eraser, or they would be lost with the next try. */
  function own() {
    const fits = l => !l.made && l.kind === 'paint' && !l.hidden;
    if (fits(sheet.layer)) return;
    let i = sheet.layers.length - 1; while (i >= 0 && !fits(sheet.layers[i])) i--;
    if (i < 0) { sheet.layers.unshift(freshLayer()); i = 0; }
    sheet.active = i;
    say(`Painting on "${sheet.layer.name}".`); render();
  }

  /** The sheet at twice the sharpness, for fine lines and letters. */
  function sharpen() {
    if (!sheet.refine(S.spec, S.sourceMeshes)) return;
    lay();
    vp.setPlane(S.spec); sheet.collect(); lay();
  }
  const realSkin = () => work('Drawing the skin…', async step => {
    own();
    sharpen();
    const lines = drawn('lines'), wear = drawn('wear'), chips = drawn('chips');
    sheet.compose();
    const o = set.skin, slots = new Map(), sizes = new Map(), twins = key => (vp.items.get(key)?.object.children || []).some(c => c.scale.x === -1);
    for (const s of paintSlots(S.spec, S.sourceMeshes, twins).slots) { const a = s.get(); if (!isArea(a)) continue; slots.set(s.key, [...(slots.get(s.key) || []), a]); sizes.set(s.key, { long: s.w, wide: s.h }); }
    for (const [key, s] of sizes) s.girth = sheet.girth(key, slots.get(key), s.long);
    const nets = netsFor(S.spec, key => sizes.get(key), o), jets = (S.spec.engines || []).filter(e => e.type === 'jet' || !e.type), smokes = (S.spec.guns || []);
    const hot = (x, y, z) => {
      let most = 0;
      for (const e of jets) { const [ex, ey, ez] = e.position, d = Math.hypot(Math.abs(x) - Math.abs(ex), y - ey), k = Math.max(0, Math.min(1, (ez + 0.9 - z) / 1.5)) * Math.max(0, 1 - Math.max(0, d - 0.45) / 0.7); if (k > most) most = k; }
      for (const g of smokes) { const [gx, gy, gz] = g.position, back = gz - z, d = Math.hypot(Math.abs(x) - Math.abs(gx), y - gy); if (back > -0.12 && back < 1.6) most = Math.max(most, 0.75 * Math.max(0, 1 - d / (0.07 + 0.10 * Math.max(0, back))) * (1 - Math.max(0, back) / 1.6)); }
      return most;
    };
    const L = sheet.pixels(lines), W = sheet.pixels(wear), C = sheet.pixels(chips), from = stainSources(S.spec), g = {}, w = [1, 1, 1], c = [0, 0, 0], tone = k => Math.max(0, Math.min(255, k * EVEN + 0.5));
    // Weather is soft: on a big sheet it is worked out once for every two by two pixels.
    const half = sheet.w >= 4096 ? 1 : 0, bw = (sheet.w + half) >> half, soft = new Uint8Array(bw * ((sheet.h + half) >> half) * 3), had = new Uint8Array(soft.length / 3);
    await sheet.detail(nets, slots, (net, u, v, pu, pv, wide, s) => skinAt(net, u, v, pu, pv, wide, o, s), (at, s, x, y, z, nx, ny, nz) => {
      const p = at * 4;
      L[p] = L[p + 1] = tone(lineShade(s, o)); L[p + 2] = 255 * lineDepth(s); L[p + 3] = 255;
      const b = ((at % sheet.w) >> half) + (((at / sheet.w) | 0) >> half) * bw, q = b * 3;
      if (!had[b]) {
        had[b] = 1; wearShade(w, s, x, y, z, ny, hot(x, y, z), o); grime(from, x, y, z, ny, g);
        const k = 1 - Math.min(0.85, 0.62 * g.dark * o.wear);
        soft[q] = tone(w[0] * k); soft[q + 1] = tone(w[1] * k * (1 - 0.16 * g.brown * g.dark * o.wear)); soft[q + 2] = tone(w[2] * k * (1 - 0.34 * g.brown * g.dark * o.wear));
      }
      W[p] = soft[q]; W[p + 1] = soft[q + 1]; W[p + 2] = soft[q + 2]; W[p + 3] = 255;
      const off = chipped(c, s, x, y, z, ny, nz, o.chips);
      if (off > 0) { C[p] = c[0]; C[p + 1] = c[1]; C[p + 2] = c[2]; C[p + 3] = 255 * off; }
    }, step, bareLook());
    if (gone) return;
    sheet.compose(); sheet.changed = true; sheet.dirty = [0, 0, sheet.w - 1, sheet.h - 1];
    // Its lines are the plane's own now: the usual ones on top would be there twice.
    const smooth = S.spec.paint?.skin === 'smooth' ? null : s => { (s.paint ??= {}).skin = 'smooth'; };
    if (!o.letters) { const i = sheet.layers.findIndex(l => l.made === 'letters'); if (i >= 0) { const own = sheet.layer; sheet.layers.splice(i, 1); sheet.active = sheet.layers.indexOf(own); sheet.compose(); } return smooth; }
    const marks = serviceMarks(S.spec, (a, b) => sheet.hit(a, b), { ...o, fine: sheet.fine });
    // Small words don't run across a stripe's edge: they move a little, to the nearest place where the paint is even and the skin smooth and upright.
    for (const m of marks) if (m.text && !m.bold && m.up[1] && Math.abs(m.normal[0]) > 0.25) {
      const rows = m.text.split('|'), wide = Math.max(...rows.map(t => t.length)) * m.h / rows.length * 0.38, r = m.h * (rows.length > 1 ? 0.75 : 1.1), sx = Math.sign(m.at[0]);
      // How much the brightness varies under the words with their middle at (y, z), and where that is.
      const under = (y, z, upright) => {
        const on = [0, -1, -0.5, 0.5, 1].map(k => sheet.hit([sx * 4, y, z + k * Math.max(0, wide - r / 2)], [-sx, 0, 0]));
        if (on.some(h => !h || Math.abs(h.normal[0]) < upright) || Math.abs(on[0].point[0] - (on[1].point[0] + on[4].point[0]) / 2) > 0.02) return null;
        const seen = on.map(h => sheet.brightness({ at: h.point, normal: h.normal }, r));
        return { at: on[0], uneven: Math.max(...seen.map(s => s[1])) - Math.min(...seen.map(s => s[0])) };
      };
      let best = under(m.at[1], m.at[2], 0.5), to = null;
      const near = []; for (let dy = -0.33; dy < 0.34; dy += 0.03) for (let dz = -0.6; dz < 0.61; dz += 0.1) near.push([dy, dz]);
      near.sort((a, b) => Math.hypot(a[0], a[1] * 0.5) - Math.hypot(b[0], b[1] * 0.5));
      for (const [dy, dz] of near) {
        if (best?.uneven < 40) break;
        const y = m.at[1] + dy, z = m.at[2] + dz;
        if (marks.some(o => o !== m && Math.abs(o.at[2] - z) < wide + o.h * (o.text ? Math.max(...o.text.split('|').map(t => t.length)) / o.text.split('|').length * 0.4 : 1.2) + 0.03 && Math.abs(o.at[1] - y) < (o.h + m.h) / 2 + 0.02 && o.at[0] * m.at[0] > 0)) continue;
        const now = under(y, z, 0.85); if (now && now.uneven < (best?.uneven ?? 90) - 8) { best = now; to = now.at; }
      }
      if (to) { m.at = to.point; m.normal = to.normal; }
    }
    // Dark letters on dark paint become light ones, as on a real plane, and brighter still where a dark patch meets a light one.
    for (const m of marks) if (m.text) { const [low, high, most] = sheet.brightness(m, Math.max(0.06, m.h * (m.bold ? 0.6 : 0.9))); if ((m.bold ? most : low) < 80) m.color = high < 110 ? '#aeb6bb' : '#e2e7e9'; }
    const words = drawn('letters'), mine = sheet.active;
    sheet.active = sheet.layers.indexOf(words);
    for (const m of marks) {
      const { canvas, ratio } = drawMark(m, (w, h) => new OffscreenCanvas(w, h));
      sheet.stamp(m, canvas, ratio); if (m.mirror) { const o = flipMark(m); sheet.stamp(o, o.flip ? drawMark(o, (w, h) => new OffscreenCanvas(w, h)).canvas : canvas, ratio); }
    }
    sheet.active = mine;
    sheet.compose();
    return smooth;
  });
  /** Every layer in one, in two small pictures: the colours and the bumps. */
  const asOne = () => work('Merging the layers…', async () => {
    sheet.compose(); if (sheet.embossed) sheet.cut();
    const bumps = sheet.embossed && sheet.reliefPx ? await packSheet(sheet.rows(sheet.reliefPx), 'merged bumps', MERGED.relief, true) : null, name = bumps ? await pictureName(bumps) : sheet.kept;
    const colours = await packSheet(sheet.rows(), 'merged', MERGED.sheet);
    if (bumps) { vp.keepPicture(name, bumps); vp.decalTexture(name, false); await vp.loadDecal(name); }
    if (gone) return;
    // What is on the plane from here on is what the small picture holds, so later strokes don't make it large again.
    wholeScheme = false; sheet.flatten(name); await sheet.replace(colours);
  });
  const flipMark = m => ({ ...m, ...(m.sign === 'badge' ? { flip: !m.flip } : {}), at: [-m.at[0], m.at[1], m.at[2]], normal: [-m.normal[0], m.normal[1], m.normal[2]] });
  const height = () => [sheet.low[1], sheet.high[1]];
  const upright = () => { const fins = new Set((S.spec.wings || []).filter(w => w.vertical).map(w => `wing:${w.id}`)); sheet.upright = key => fins.has(key); };
  /** Parts of bare metal or dark glass (a material of their own that shines): paint for the whole plane leaves them as they are. */
  const bareLook = () => {
    const keys = new Set();
    for (const [list, kind] of [[S.spec.fuselages, 'fuselage'], [S.spec.shapes, 'shape'], [S.spec.wings, 'wing']]) for (const it of list || []) {
      const m = it.material_id && materialById(S.spec, it.material_id);
      if (m && ((m.metallic || 0) >= 0.5 || (m.smoothness || 0) >= 0.8)) keys.add(`${kind}:${it.id}`);
    }
    return k => keys.has(k);
  };
  const wholePlane = () => work('Painting…', async step => {
    wholeScheme = true; upright();
    if (sheet.layer.made || sheet.layer.kind !== 'paint' || sheet.layer.hidden) { own(); sheet.begin(); }
    const bare = bareLook();
    await sheet.fill(bare, null, { erase: true });
    return sheet.fill(k => !bare(k), pattern(set.scheme, height(), [sheet.low[2], sheet.high[2]]), { step, crisp: CRISP.has(set.scheme.type) });
  });

  function onPart(h) {
    const only = !set.both && pair(h.key) ? x => x * h.point[0] >= 0 : null;
    if (set.tool === 'band') {
      const wing = /^wing/.test(h.key), axis = !wing ? 2 : Math.abs(h.normal[0]) > 0.7 ? 1 : 0, c = h.point[axis];
      const color = rgbOf(set.color);
      return work('Painting…', step => sheet.fill(k => k === h.key, (x, y, z, up, out) => { out[0] = color[0]; out[1] = color[1]; out[2] = color[2]; }, {
        step, crisp: true, where: (x, y, z) => (!only || only(x)) && Math.abs((axis === 2 ? z : axis === 1 ? y : set.both ? Math.abs(x) : x) - (axis === 0 && set.both ? Math.abs(c) : c)) <= set.size,
      }));
    }
    const f = set.tool === 'scheme' ? pattern(set.scheme, height(), [sheet.low[2], sheet.high[2]]) : pattern({ type: 'solid', colors: [set.color] });
    return work('Painting…', step => sheet.fill(k => k === h.key, f, { step, crisp: set.tool === 'scheme' && CRISP.has(set.scheme.type), where: only && (x => only(x)) }));
  }

  function remember() { set.recent = [set.color, ...set.recent.filter(c => c !== set.color)].slice(0, 8); }

  mode.down = e => {
    if (busy || reading || !sheet.tris) return;
    e.target.setPointerCapture?.(e.pointerId);
    const h = ray(e.clientX, e.clientY);
    if (set.tool === 'pick') { if (h) { set.color = hexOf(sheet.colourAt(h)); set.tool = 'brush'; render(); } return; }
    if (set.tool !== 'erase') own();
    if (set.tool === 'brush' || set.tool === 'erase') {
      sheet.begin();
      down = true; wholeScheme = false;
      const from = e.shiftKey && last?.hit ? vp.clientOf(last.hit.point) : null;       // where that spot is on the screen by now
      last = drag(from && { ...from, hit: last.hit }, e.clientX, e.clientY);
      return;
    }
    if (!h) { say('Click on a part of the plane.'); return; }
    wholeScheme = false;
    if (set.tool === 'letters') { letters(h); return; }
    if (set.tool !== 'scheme') remember();
    onPart(h);
  };
  mode.move = e => {
    // One brush step for each picture drawn, however fast the mouse reports.
    const at = { x: e.clientX, y: e.clientY };
    if (moved) { moved = at; return; }
    moved = at;
    requestAnimationFrame(() => {
      const { x, y } = moved; moved = null;
      if (gone || !sheet.pos) return;
      if (down) last = drag(last, x, y);
      cursor(busy ? null : down ? last.hit : ray(x, y));
    });
  };
  mode.up = () => {
    if (!down) return;
    down = false;
    if (sheet.changed) { if (set.tool === 'brush') { const known = set.recent.includes(set.color); remember(); if (!known) render(); } store(); }
  };
  mode.wheel = e => { if (!e.shiftKey) return false; resize((e.deltaY || e.deltaX) > 0 ? 1 / 1.15 : 1.15); return true; };
  mode.key = e => {
    if (e.key === '[' || e.key === ']') { resize(e.key === ']' ? 1.2 : 1 / 1.2); return true; }
    if (e.key === 'Escape') { mode.exit(); return true; }
    return false;
  };
  function resize(k) { set.size = Math.max(SIZE.min, Math.min(SIZE.max, set.size * k)); ring.scale.setScalar(set.size); vp.requestRender(); render(); }

  mode.settings = set; mode.sheet = sheet; mode.realSkin = realSkin; mode.wholePlane = wholePlane; mode.asOne = asOne;
  /** What painting the whole plane and drawing its skin do, for paint made out of sight (coat.js): to be run one after the other. */
  mode.jobs = () => { gather = []; wholePlane(); realSkin(); const all = gather; gather = null; return all; };
  mode.busy = () => waiting > 0 || !!busy || down;
  mode.flush = async () => { mode.up(); await job; await queue; };
  /** The plane changed under the brush (an undo, a part shown or hidden). */
  mode.sync = () => {
    reading++;
    queue = queue.then(() => (gone ? null : read())).catch(e => showError(e, "Couldn't show the paint:")).finally(() => { reading--; if (!gone && !reading) render(); });      // the panel lists the layers as they are now
    return queue;
  };
  mode.exit = async () => {
    if (gone) return;
    await mode.flush();
    if (gone) return;
    mode.drop();
    const name = S.spec.paint_sheet;
    if (name) await vp.loadDecal(name).catch(() => {});
    if (S.spec.paint_relief) { vp.decalTexture(S.spec.paint_relief, false); await vp.loadDecal(S.spec.paint_relief).catch(() => {}); }
    vp.livePaint = vp.liveRelief = null;
    if (!S.destroyed) vp.setPlane(S.spec);
    sheet.dispose();
  };
  /** Puts the brush away without waiting for anything. */
  mode.drop = () => {
    if (gone) return;
    gone = true;
    if (ghost) { ghost.removeFromParent(); ghost.geometry.dispose(); ghost.material.map?.dispose(); ghost.material.dispose(); }
    ring.removeFromParent(); ring.geometry.dispose(); ring.material.dispose();
    // Places given out that nothing was painted on leave no trace.
    for (const back of added) back();
    if (added.length) settle();
    app.left();
  };

  // ------------------------------------------------------------ the layers

  /** The list of layers, the top one first, and what can be done with the chosen one. */
  function layerList() {
    const L = sheet.layers, l = sheet.layer, at = sheet.active;
    const row = (x, i) => `<div class="layer-row${i === at ? ' on' : ''}${x.hidden ? ' off' : ''}"><button type="button" class="icon-btn" data-layer-eye="${i}" title="${x.hidden ? 'Show' : 'Hide'} this layer" aria-label="${x.hidden ? 'Show' : 'Hide'} ${esc(x.name)}">${icon(x.hidden ? 'eyeOff' : 'eye', 'sm')}</button><button type="button" class="layer-name" data-layer="${i}" aria-pressed="${i === at}">${esc(x.name)}</button>${x.opacity < 1 ? `<span class="faint small mono">${Math.round(x.opacity * 100)}%</span>` : ''}</div>`;
    return `<div class="insp-group"><div class="layer-head"><span class="label-caps">Layers</span><button type="button" class="icon-btn" data-layer-do="add" ${L.length >= MOST_LAYERS ? 'disabled' : ''} title="A new layer over the chosen one: paint on it without touching what is under it" aria-label="New layer">${icon('plus', 'sm')}</button></div>
      <div class="layer-list" role="group" aria-label="Layers of paint">${L.map(row).reverse().join('')}</div>
      ${L.length > 1 || !sheet.plain ? `<label class="field"><span class="label">Name</span><input type="text" maxlength="40" value="${esc(l.name)}" data-layer-do="name"></label>
      <label class="slider-field"><span>Strength of this layer</span><span class="mono" data-v="see">${Math.round(l.opacity * 100)}%</span><input type="range" data-r="see" min="0" max="100" value="${Math.round(l.opacity * 100)}"></label>` : ''}
      ${!l.made && l.kind === 'paint' ? `<label class="check" title="What is painted on this layer shines like metal without paint"><input type="checkbox" data-layer-do="metal" ${l.finish === 'metal' ? 'checked' : ''}><span>Bare metal</span></label>` : ''}
      ${L.length > 1 ? `<div class="btn-row"><button type="button" class="btn" data-layer-do="up" ${at + 1 < L.length ? '' : 'disabled'} title="Over the next layer">Up</button><button type="button" class="btn" data-layer-do="down" ${at > 0 ? '' : 'disabled'} title="Under the next layer">Down</button><button type="button" class="btn" data-layer-do="merge" ${at > 0 && L[at - 1].kind === 'paint' ? '' : 'disabled'} title="Lay it onto the layer under it for good">Merge down</button><button type="button" class="icon-btn" data-layer-do="remove" title="Remove this layer" aria-label="Remove this layer">${icon('trash', 'sm')}</button></div>
      <button type="button" class="btn block" data-layer-do="all">Merge all into one small sheet</button>
      <p class="faint small">It looks the same and the plane's file gets much smaller. Lines and wear can't be changed on their own afterwards. Undo brings the layers back.</p>` : ''}
    </div>`;
  }

  /** The layers changed: shown, kept as one undo step, listed again. */
  function relayer() { sheet.compose(); sheet.texture.needsUpdate = true; wholeScheme = false; const p = store(); render(); return p; }
  function layerEvents(el, on) {
    const when = f => x => { if (!busy && !reading) f(x); };
    on('[data-layer]', 'click', when(b => { sheet.active = +b.dataset.layer; wholeScheme = false; render(); }));
    on('[data-layer-eye]', 'click', when(b => { const l = sheet.layers[+b.dataset.layerEye]; l.hidden = !l.hidden; relayer(); }));
    on('[data-r=see]', 'change', when(i => { sheet.layer.opacity = i.value / 100; relayer(); }));
    on('input[data-layer-do=name]', 'change', when(i => { sheet.layer.name = i.value.trim() || 'Paint'; relayer(); }));
    on('input[data-layer-do=metal]', 'change', when(i => { sheet.layer.finish = i.checked ? 'metal' : null; relayer(); }));
    on('button[data-layer-do]', 'click', when(b => {
      const L = sheet.layers, at = sheet.active, what = b.dataset.layerDo;
      if (what === 'all') { asOne(); return; }
      if (what === 'add') { let n = 2; while (L.some(l => l.name === `Paint ${n}`)) n++; L.splice(at + 1, 0, freshLayer({ name: `Paint ${n}` })); sheet.active = at + 1; }
      else if (what === 'up' || what === 'down') { const to = at + (what === 'up' ? 1 : -1); [L[at], L[to]] = [L[to], L[at]]; sheet.active = to; }
      else if (what === 'merge') { if (!sheet.mergeDown()) return; }
      else if (what === 'remove') { L.splice(at, 1); sheet.active = Math.max(0, at - 1); }
      relayer();
    }));
  }

  // ------------------------------------------------------------ the panel

  mode.panel = host => {
    const s = set.scheme, cm = v => (v < 0.02 ? `${Math.round(v * 1000)} mm` : v < 1 ? `${Math.round(v * 100)} cm` : `${v.toFixed(1)} m`);
    const palette = [...new Set([...set.recent, S.spec.paint?.base_color, ...(S.spec.materials || []).filter(m => !m.kind || m.kind === 'paint').map(m => m.color)].filter(Boolean)
      .map(c => (typeof c === 'string' ? c : hexOf(c.map(v => v * 255)))))].slice(0, 12);
    const el = html(`<div class="paint-panel">
      <div class="insp-head"><h2>Paint</h2><button type="button" class="btn primary" data-a="done">Done</button></div>
      <div class="paint-tools" role="group" aria-label="Paint tools">${TOOLS.map(([id, label, ic, t]) => `<button type="button" data-tool="${id}" aria-pressed="${set.tool === id}" title="${esc(t)}">${icon(ic)}<span>${label}</span></button>`).join('')}</div>
      <p class="faint small">${esc(HELP[set.tool])}</p>
      <div class="insp-group">
        <div class="paint-colour"><input type="color" value="${set.color}" aria-label="Colour"><div class="paint-swatches">${palette.map(c => `<button type="button" class="swatch" style="--sw:${c}" data-c="${c}" title="${c}" aria-label="Colour ${c}"></button>`).join('')}</div></div>
        <label class="slider-field" title="Shift+wheel, or [ and ]"><span>Size</span><span class="mono" data-v="size">${cm(set.size)}</span><input type="range" data-r="size" min="0" max="100" value="${Math.round(100 * Math.log(set.size / SIZE.min) / Math.log(SIZE.max / SIZE.min))}"></label>
        <div class="row2"><label class="slider-field"><span>Soft edge</span><span class="mono" data-v="soft">${Math.round(set.soft * 100)}%</span><input type="range" data-r="soft" min="0" max="100" value="${Math.round(set.soft * 100)}"></label>
        <label class="slider-field"><span>Strength</span><span class="mono" data-v="strength">${Math.round(set.strength * 100)}%</span><input type="range" data-r="strength" min="5" max="100" value="${Math.round(set.strength * 100)}"></label></div>
        ${set.tool === 'letters' ? `<label class="field"><span class="label">What</span><select data-a="sign">${SIGNS.map(([id, label]) => `<option value="${id}" ${id === set.letter.sign ? 'selected' : ''}>${label}</option>`).join('')}</select></label>
        ${set.letter.sign ? '' : `<label class="field"><span class="label">Words (a | starts a new line)</span><input type="text" maxlength="60" value="${esc(set.letter.text)}" data-a="words"></label>`}
        <div class="row2"><label class="slider-field"><span>Height</span><span class="mono" data-v="high">${cm(set.letter.h)}</span><input type="range" data-r="high" min="0" max="100" value="${Math.round(100 * Math.log(set.letter.h / HIGH.min) / Math.log(HIGH.max / HIGH.min))}"></label>
        <label class="slider-field"><span>Turned</span><span class="mono" data-v="turn">${set.letter.turn}°</span><input type="range" data-r="turn" min="-180" max="180" step="5" value="${set.letter.turn}"></label></div>
        ${set.letter.sign ? '' : `<label class="check"><input type="checkbox" data-a="bold" ${set.letter.bold ? 'checked' : ''}><span>Heavy letters</span></label>`}` : ''}
        <label class="check"><input type="checkbox" data-a="both" ${set.both ? 'checked' : ''}><span>Both sides at once</span></label>
      </div>
      ${layerList()}
      <div class="insp-group"><span class="label-caps">Schemes for the whole plane</span>
        <div class="scheme-grid">${SCHEMES.map((x, i) => `<button type="button" data-scheme="${i}" aria-pressed="${s.name === x.name}" title="Paint the whole plane"><img alt="" src="${thumb(x)}"><span>${esc(x.name)}</span></button>`).join('')}</div>
        <label class="field"><span class="label">Pattern</span><select data-a="type">${PATTERNS.map(([id, label]) => `<option value="${id}" ${id === s.type ? 'selected' : ''}>${esc(label)}</option>`).join('')}</select></label>
        <div class="scheme-colours">${s.colors.map((c, i) => `<input type="color" value="${c}" data-col="${i}" aria-label="Scheme colour ${i + 1}">`).join('')}
          ${s.colors.length < 5 && s.type !== 'solid' ? `<button type="button" class="icon-btn" data-a="more" title="One colour more" aria-label="One colour more">${icon('plus', 'sm')}</button>` : ''}${s.colors.length > 1 ? `<button type="button" class="icon-btn" data-a="less" title="One colour less" aria-label="One colour less">${icon('minus', 'sm')}</button>` : ''}</div>
        <div class="scheme-belly"><label class="check"><input type="checkbox" data-a="belly" ${s.belly ? 'checked' : ''}><span>Own colour underneath</span></label>${s.belly ? `<input type="color" value="${s.belly}" data-a="bellyc" aria-label="Colour underneath">` : ''}</div>
        ${s.type === 'line' ? `<label class="slider-field"><span>Height of the line</span><span class="mono" data-v="level">${Math.round((s.level ?? LEVEL) * 100)}%</span><input type="range" data-r="level" min="5" max="60" value="${Math.round((s.level ?? LEVEL) * 100)}"></label>` : ''}
        <div class="row2"><label class="slider-field"><span>Patch size</span><span class="mono" data-v="patch">${cm(s.size)}</span><input type="range" data-r="patch" min="4" max="100" value="${Math.round(s.size * 10)}"></label>
        <label class="slider-field"><span>Soft edges</span><span class="mono" data-v="blur">${Math.round(s.soft * 100)}%</span><input type="range" data-r="blur" min="0" max="100" value="${Math.round(s.soft * 100)}"></label></div>
        <div class="btn-row"><button type="button" class="btn" data-a="whole" title="Every part except bare metal and dark glass. Click one with a fill to paint it too.">${icon('camo', 'sm')}<span>Paint the plane</span></button><button type="button" class="btn" data-a="again" title="The same scheme with its patches somewhere else">${icon('refresh', 'sm')}<span>Shuffle</span></button></div>
      </div>
      <div class="insp-group"><span class="label-caps">Real skin</span>
        <p class="faint small">Panel lines along the frames and ribs, screws, hatches and gaps you can feel in the light, dirt dragged back by the air, chipped edges and lettering. Each goes on a layer of its own over your paint, so you can try again with other settings.</p>
        <div class="row2"><label class="slider-field"><span>Panel size</span><span class="mono" data-v="panel">${cm(set.skin.panel)}</span><input type="range" data-r="panel" min="4" max="20" value="${Math.round(set.skin.panel * 10)}"></label>
        <label class="slider-field"><span>Line strength</span><span class="mono" data-v="dark">${Math.round(set.skin.dark * 100)}%</span><input type="range" data-r="dark" min="10" max="100" value="${Math.round(set.skin.dark * 100)}"></label></div>
        <div class="row2"><label class="slider-field"><span>Dirt</span><span class="mono" data-v="used">${Math.round(set.skin.wear * 100)}%</span><input type="range" data-r="used" min="0" max="200" value="${Math.round(set.skin.wear * 100)}"></label>
        <label class="slider-field"><span>Chipped paint</span><span class="mono" data-v="chips">${Math.round(set.skin.chips * 100)}%</span><input type="range" data-r="chips" min="0" max="200" value="${Math.round(set.skin.chips * 100)}"></label></div>
        <div class="row2"><label class="check"><input type="checkbox" data-a="screws" ${set.skin.screws ? 'checked' : ''}><span>Screws</span></label><label class="check"><input type="checkbox" data-a="letters" ${set.skin.letters ? 'checked' : ''}><span>Service lettering</span></label><label class="check"><input type="checkbox" data-a="badge" ${set.skin.badge ? 'checked' : ''}><span>Squadron badge</span></label></div>
        <div class="row2"><label class="field"><span class="label">Number</span><input type="text" maxlength="4" value="${esc(set.skin.number)}" data-a="number"></label><label class="field"><span class="label">Unit letters</span><input type="text" maxlength="3" value="${esc(set.skin.unit)}" data-a="unit"></label></div>
        <div class="btn-row"><button type="button" class="btn" data-a="skin">${icon('brush', 'sm')}<span>Draw the skin</span></button></div>
      </div>
      <div class="insp-group"><div class="btn-row"><button type="button" class="btn" data-a="export" title="The chosen layer as a picture (PNG), to work on in another program">${icon('export', 'sm')}<span>Save as picture</span></button><button type="button" class="btn" data-a="import" title="Bring the edited picture back">${icon('import', 'sm')}<span>Load picture</span></button></div>
        <div class="btn-row"><button type="button" class="btn" data-a="clear">${icon('trash', 'sm')}<span>Remove all paint</span></button></div></div>
      ${busy ? `<div class="paint-busy" id="paint-busy" role="status">${esc(busy)}</div>` : ''}
    </div>`);
    host.replaceChildren(el);
    const on = (sel, ev, f) => el.querySelectorAll(sel).forEach(x => x.addEventListener(ev, () => f(x)));
    const redo = () => { if (wholeScheme) wholePlane(); };
    const custom = f => { set.scheme = { ...set.scheme, name: '' }; f(set.scheme); };
    on('[data-a=done]', 'click', () => mode.exit());
    on('[data-tool]', 'click', b => { set.tool = b.dataset.tool; render(); });
    on('.paint-colour input', 'input', i => { set.color = i.value; if (set.tool === 'erase' || set.tool === 'pick') { set.tool = 'brush'; } });
    on('.paint-colour input', 'change', () => render());
    on('[data-c]', 'click', b => { set.color = b.dataset.c; if (set.tool === 'erase' || set.tool === 'pick') set.tool = 'brush'; render(); });
    on('[data-a=sign]', 'change', i => { set.letter.sign = i.value; render(); }); on('[data-a=words]', 'input', i => { set.letter.text = i.value; }); on('[data-a=bold]', 'change', i => { set.letter.bold = i.checked; });
    on('[data-a=both]', 'change', i => { set.both = i.checked; });
    const put = (v, t) => { el.querySelector(`[data-v=${v}]`).textContent = t; };
    on('[data-r]', 'input', i => {
      const v = +i.value;
      if (i.dataset.r === 'size') { set.size = SIZE.min * (SIZE.max / SIZE.min) ** (v / 100); put('size', cm(set.size)); }
      if (i.dataset.r === 'high') { set.letter.h = HIGH.min * (HIGH.max / HIGH.min) ** (v / 100); put('high', cm(set.letter.h)); }
      if (i.dataset.r === 'turn') { set.letter.turn = v; put('turn', `${v}°`); }
      if (i.dataset.r === 'soft') { set.soft = v / 100; put('soft', `${v}%`); }
      if (i.dataset.r === 'strength') { set.strength = v / 100; put('strength', `${v}%`); }
      if (i.dataset.r === 'panel') { set.skin.panel = v / 10; put('panel', cm(v / 10)); }
      if (i.dataset.r === 'dark') { set.skin.dark = v / 100; put('dark', `${v}%`); }
      if (i.dataset.r === 'chips') { set.skin.chips = v / 100; put('chips', `${v}%`); }
      if (i.dataset.r === 'see') put('see', `${v}%`);
      if (i.dataset.r === 'used') { set.skin.wear = v / 100; put('used', `${v}%`); }
      if (i.dataset.r === 'patch') { custom(x => { x.size = v / 10; }); put('patch', cm(v / 10)); }
      if (i.dataset.r === 'level') { custom(x => { x.level = v / 100; }); put('level', `${v}%`); }
      if (i.dataset.r === 'blur') { custom(x => { x.soft = v / 100; }); put('blur', `${v}%`); }
    });
    on('[data-r=patch], [data-r=blur]', 'change', redo);
    on('[data-scheme]', 'click', b => { const x = SCHEMES[+b.dataset.scheme]; set.scheme = { ...x, colors: [...x.colors], seed: set.scheme.seed }; wholePlane(); });
    on('[data-a=type]', 'change', i => { custom(x => { x.type = i.value; if (x.type === 'solid') x.colors = [x.colors[0]]; else if (x.colors.length < 2) x.colors = [x.colors[0], '#3b4147']; }); render(); redo(); });
    on('[data-col]', 'input', i => custom(x => { x.colors[+i.dataset.col] = i.value; }));
    on('[data-col]', 'change', redo);
    on('[data-a=more]', 'click', () => { custom(x => x.colors.push('#3b4147')); render(); redo(); });
    on('[data-a=less]', 'click', () => { custom(x => x.colors.pop()); render(); redo(); });
    on('[data-a=belly]', 'change', i => { custom(x => { x.belly = i.checked ? '#a3abb1' : null; }); render(); redo(); });
    on('[data-a=bellyc]', 'change', i => { custom(x => { x.belly = i.value; }); redo(); });
    on('[data-a=whole]', 'click', wholePlane);
    on('[data-a=skin]', 'click', realSkin);
    layerEvents(el, on);
    on('[data-a=screws]', 'change', i => { set.skin.screws = i.checked; }); on('[data-a=letters]', 'change', i => { set.skin.letters = i.checked; }); on('[data-a=badge]', 'change', i => { set.skin.badge = i.checked; });
    on('[data-a=number]', 'change', i => { set.skin.number = i.value.trim().toUpperCase(); }); on('[data-a=unit]', 'change', i => { set.skin.unit = i.value.trim().toUpperCase(); });
    on('[data-a=again]', 'click', () => { set.scheme = { ...set.scheme, seed: 1 + Math.floor(Math.random() * 9999) }; wholePlane(); });
    on('[data-a=clear]', 'click', () => { wholeScheme = false; work('Cleaning…', () => { sheet.layers = [freshLayer({ id: 'base', changed: true })]; sheet.active = 0; sheet.kept = null; sheet.compose(); sheet.changed = true; sheet.dirty = [0, 0, sheet.w - 1, sheet.h - 1]; }); });
    on('[data-a=export]', 'click', async () => {
      try {
        const a = document.createElement('a');
        a.href = URL.createObjectURL(await packSheet(sheet.plain || !sheet.layer.px ? sheet.rows() : sheet.rows(sheet.layer.px))); a.download = `${(S.spec.name || 'plane').replace(/[^\w -]+/g, '')} paint.png`;
        a.click(); setTimeout(() => URL.revokeObjectURL(a.href), 30000);
      } catch (e) { showError(e, "Couldn't save the picture:"); }
    });
    on('[data-a=import]', 'click', () => {
      const i = document.createElement('input'); i.type = 'file'; i.accept = 'image/png,image/jpeg';
      i.onchange = () => { if (i.files[0]) { own(); work('Loading…', () => sheet.replace(i.files[0])); } };
      i.click();
    });
    if (busy) el.querySelectorAll('button:not([data-a=done]), input, select').forEach(x => { x.disabled = true; });
  };

  const cancel = () => { mode.drop(); vp.livePaint = vp.liveRelief = null; vp.setPlane(S.spec); sheet.dispose(); return null; };
  try {
    await read();
    if (!sheet.tris) { toast('There is nothing to paint yet: add a fuselage or a wing first.'); return cancel(); }
  } catch (e) { showError(e, "Couldn't start painting:"); return cancel(); }
  vp.scene.add(ring);
  return mode;
}
