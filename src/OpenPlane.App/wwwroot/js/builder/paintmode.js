// Paint mode: brush, bands, fills and camouflage schemes on the plane itself, both sides at once if wanted. The panel takes
// the place of the properties while it is on; every stroke is one undo step.
import * as THREE from 'three';
import { html, esc, toast, showError } from '../ui.js';
import { icon } from '../icons.js';
import { PaintSheet, packSheet, pictureName } from './paint.js';
import { PATTERNS, SCHEMES, pattern, rgbOf } from './camo.js';
import { u2w } from './viewport.js';

const TOOLS = [
  ['brush', 'Brush', 'brush', 'Paint where you drag. Hold Shift and click for a straight line from the last spot.'],
  ['band', 'Band', 'band', 'A band as wide as the brush: round a body, or front to back on a wing or fin.'],
  ['fill', 'Fill', 'fill', 'One part in the brush colour.'],
  ['scheme', 'Pattern', 'camo', 'One part in the scheme below.'],
  ['erase', 'Eraser', 'eraser', 'Takes the paint off again.'],
  ['pick', 'Pick', 'pick', 'Take a colour from the plane.'],
];
const HELP = Object.fromEntries(TOOLS.map(([id, , , t]) => [id, t]));
const SIZE = { min: 0.02, max: 4 };
const hexOf = c => '#' + c.slice(0, 3).map(v => Math.round(Math.max(0, Math.min(255, v))).toString(16).padStart(2, '0')).join('');

// Kept while the app is open, so the brush is as it was left.
const set = { tool: 'brush', color: '#c8372d', size: 0.25, soft: 0.25, strength: 1, both: true, scheme: { ...SCHEMES[0], colors: [...SCHEMES[0].colors], seed: 3 }, recent: [] };
const thumbs = new Map();

/** A little picture of a scheme: a patch of skin 9 m long seen from the side, with the belly at its lower edge. */
function thumb(s) {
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
    const name = S.spec.paint_sheet || null;
    if (name !== sheet.name || !name) await sheet.load(name);
    if (gone) return;
    vp.livePaint = sheet.texture;
    vp.setPlane(S.spec);
    added = sheet.assign(S.spec, S.sourceMeshes);
    vp.livePaint = sheet.texture;           // a new sheet may have been needed
    for (const m of vp.paintLayers()) m.material.map = sheet.texture;
    if (added.length) { vp.setPlane(S.spec); settle(); }
    sheet.collect();
    vp.requestRender();
  }

  /** Keeps the sheet as it is now and notes it in the plane: one undo step. */
  function store() {
    const rows = sheet.rows();
    added = [];
    waiting++;
    queue = queue.then(async () => {
      try {
        const file = await packSheet(rows), image = await pictureName(file);
        if (gone) return;
        vp.keepPicture(image, file);
        sheet.name = image;
        change(s => { s.paint_sheet = image; }, true, { inspector: false, paint: true });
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

  function cursor(h) {
    ring.visible = !!h && ['brush', 'erase', 'band'].includes(set.tool);
    if (!ring.visible) { vp.requestRender(); return; }
    ring.position.copy(u2w(h.point.map((v, i) => v + h.normal[i] * 0.01)));
    ring.quaternion.setFromUnitVectors(new THREE.Vector3(0, 0, 1), u2w(h.normal).normalize());
    ring.scale.setScalar(set.size);
    vp.requestRender();
  }

  const pair = key => (vp.items.get(key)?.object.children || []).some(c => c.scale.x === -1) || /^wing/.test(key);
  function work(text, run) { if (!busy) job = labour(text, run); return job; }
  async function labour(text, run) {
    busy = text; render();
    try { sheet.begin(); await run(p => { const el = document.getElementById('paint-busy'); if (el) el.textContent = `${text} ${Math.round(p * 100)}%`; }); if (gone) return; sheet.show(); if (sheet.changed) await store(); }
    catch (e) { showError(e, "Couldn't paint:"); }
    finally { busy = ''; if (!gone) render(); }
  }
  const height = () => [sheet.low[1], sheet.high[1]];
  const wholePlane = () => work('Painting…', step => { wholeScheme = true; return sheet.fill(() => true, pattern(set.scheme, height()), { step }); });

  function onPart(h) {
    const only = !set.both && pair(h.key) ? x => x * h.point[0] >= 0 : null;
    if (set.tool === 'band') {
      const wing = /^wing/.test(h.key), axis = !wing ? 2 : Math.abs(h.normal[0]) > 0.7 ? 1 : 0, c = h.point[axis];
      const color = rgbOf(set.color);
      return work('Painting…', step => sheet.fill(k => k === h.key, (x, y, z, up, out) => { out[0] = color[0]; out[1] = color[1]; out[2] = color[2]; }, {
        step, where: (x, y, z) => (!only || only(x)) && Math.abs((axis === 2 ? z : axis === 1 ? y : set.both ? Math.abs(x) : x) - (axis === 0 && set.both ? Math.abs(c) : c)) <= set.size,
      }));
    }
    const f = set.tool === 'scheme' ? pattern(set.scheme, height()) : pattern({ type: 'solid', colors: [set.color] });
    return work('Painting…', step => sheet.fill(k => k === h.key, f, { step, where: only && (x => only(x)) }));
  }

  function remember() { set.recent = [set.color, ...set.recent.filter(c => c !== set.color)].slice(0, 8); }

  mode.down = e => {
    if (busy || reading || !sheet.tris) return;
    e.target.setPointerCapture?.(e.pointerId);
    const h = ray(e.clientX, e.clientY);
    if (set.tool === 'pick') { if (h) { set.color = hexOf(sheet.colourAt(h)); set.tool = 'brush'; render(); } return; }
    if (set.tool === 'brush' || set.tool === 'erase') {
      sheet.begin();
      down = true; wholeScheme = false;
      const from = e.shiftKey && last?.hit ? vp.clientOf(last.hit.point) : null;       // where that spot is on the screen by now
      last = drag(from && { ...from, hit: last.hit }, e.clientX, e.clientY);
      return;
    }
    if (!h) { say('Click on a part of the plane.'); return; }
    wholeScheme = false;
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

  mode.busy = () => waiting > 0 || !!busy || down;
  mode.flush = async () => { mode.up(); await job; await queue; };
  /** The plane changed under the brush (an undo, a part shown or hidden). */
  mode.sync = () => {
    reading++;
    queue = queue.then(() => (gone ? null : read())).catch(e => showError(e, "Couldn't show the paint:")).finally(() => { reading--; });
    return queue;
  };
  mode.exit = async () => {
    if (gone) return;
    await mode.flush();
    if (gone) return;
    mode.drop();
    const name = S.spec.paint_sheet;
    if (name) await vp.loadDecal(name).catch(() => {});
    vp.livePaint = null;
    if (!S.destroyed) vp.setPlane(S.spec);
    sheet.dispose();
  };
  /** Puts the brush away without waiting for anything. */
  mode.drop = () => {
    if (gone) return;
    gone = true;
    ring.removeFromParent(); ring.geometry.dispose(); ring.material.dispose();
    // Places given out that nothing was painted on leave no trace.
    for (const back of added) back();
    if (added.length) settle();
    app.left();
  };

  // ------------------------------------------------------------ the panel

  mode.panel = host => {
    const s = set.scheme, cm = v => (v < 1 ? `${Math.round(v * 100)} cm` : `${v.toFixed(1)} m`);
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
        <label class="check"><input type="checkbox" data-a="both" ${set.both ? 'checked' : ''}><span>Both sides at once</span></label>
      </div>
      <div class="insp-group"><span class="label-caps">Schemes for the whole plane</span>
        <div class="scheme-grid">${SCHEMES.map((x, i) => `<button type="button" data-scheme="${i}" aria-pressed="${s.name === x.name}" title="Paint the whole plane"><img alt="" src="${thumb(x)}"><span>${esc(x.name)}</span></button>`).join('')}</div>
        <label class="field"><span class="label">Pattern</span><select data-a="type">${PATTERNS.map(([id, label]) => `<option value="${id}" ${id === s.type ? 'selected' : ''}>${esc(label)}</option>`).join('')}</select></label>
        <div class="scheme-colours">${s.colors.map((c, i) => `<input type="color" value="${c}" data-col="${i}" aria-label="Scheme colour ${i + 1}">`).join('')}
          ${s.colors.length < 5 && s.type !== 'solid' ? `<button type="button" class="icon-btn" data-a="more" title="One colour more" aria-label="One colour more">${icon('plus', 'sm')}</button>` : ''}${s.colors.length > 1 ? `<button type="button" class="icon-btn" data-a="less" title="One colour less" aria-label="One colour less">${icon('minus', 'sm')}</button>` : ''}</div>
        <div class="scheme-belly"><label class="check"><input type="checkbox" data-a="belly" ${s.belly ? 'checked' : ''}><span>Own colour underneath</span></label>${s.belly ? `<input type="color" value="${s.belly}" data-a="bellyc" aria-label="Colour underneath">` : ''}</div>
        <div class="row2"><label class="slider-field"><span>Patch size</span><span class="mono" data-v="patch">${cm(s.size)}</span><input type="range" data-r="patch" min="4" max="100" value="${Math.round(s.size * 10)}"></label>
        <label class="slider-field"><span>Soft edges</span><span class="mono" data-v="blur">${Math.round(s.soft * 100)}%</span><input type="range" data-r="blur" min="0" max="100" value="${Math.round(s.soft * 100)}"></label></div>
        <div class="btn-row"><button type="button" class="btn" data-a="whole">${icon('camo', 'sm')}<span>Paint the plane</span></button><button type="button" class="btn" data-a="again" title="The same scheme with its patches somewhere else">${icon('refresh', 'sm')}<span>Shuffle</span></button></div>
      </div>
      <div class="insp-group"><div class="btn-row"><button type="button" class="btn" data-a="export" title="The paint as a picture (PNG), to work on in another program">${icon('export', 'sm')}<span>Save as picture</span></button><button type="button" class="btn" data-a="import" title="Bring the edited picture back">${icon('import', 'sm')}<span>Load picture</span></button></div>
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
    on('[data-a=both]', 'change', i => { set.both = i.checked; });
    const put = (v, t) => { el.querySelector(`[data-v=${v}]`).textContent = t; };
    on('[data-r]', 'input', i => {
      const v = +i.value;
      if (i.dataset.r === 'size') { set.size = SIZE.min * (SIZE.max / SIZE.min) ** (v / 100); put('size', cm(set.size)); }
      if (i.dataset.r === 'soft') { set.soft = v / 100; put('soft', `${v}%`); }
      if (i.dataset.r === 'strength') { set.strength = v / 100; put('strength', `${v}%`); }
      if (i.dataset.r === 'patch') { custom(x => { x.size = v / 10; }); put('patch', cm(v / 10)); }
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
    on('[data-a=again]', 'click', () => { set.scheme = { ...set.scheme, seed: 1 + Math.floor(Math.random() * 9999) }; wholePlane(); });
    on('[data-a=clear]', 'click', () => { wholeScheme = false; work('Cleaning…', step => sheet.fill(() => true, null, { step, erase: true })); });
    on('[data-a=export]', 'click', async () => {
      try {
        const a = document.createElement('a');
        a.href = URL.createObjectURL(await packSheet(sheet.rows())); a.download = `${(S.spec.name || 'plane').replace(/[^\w -]+/g, '')} paint.png`;
        a.click(); setTimeout(() => URL.revokeObjectURL(a.href), 30000);
      } catch (e) { showError(e, "Couldn't save the picture:"); }
    });
    on('[data-a=import]', 'click', () => {
      const i = document.createElement('input'); i.type = 'file'; i.accept = 'image/png,image/jpeg';
      i.onchange = () => i.files[0] && work('Loading…', () => sheet.replace(i.files[0]));
      i.click();
    });
    if (busy) el.querySelectorAll('button:not([data-a=done]), input, select').forEach(x => { x.disabled = true; });
  };

  const cancel = () => { mode.drop(); vp.livePaint = null; vp.setPlane(S.spec); sheet.dispose(); return null; };
  try {
    await read();
    if (!sheet.tris) { toast('There is nothing to paint yet: add a fuselage or a wing first.'); return cancel(); }
  } catch (e) { showError(e, "Couldn't start painting:"); return cancel(); }
  vp.scene.add(ring);
  return mode;
}
