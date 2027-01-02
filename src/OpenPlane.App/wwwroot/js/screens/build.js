// Build: the 3D builder. Picks a template (or opens a saved plane / draft), then edits it Blender-style: Object and
// Edit modes, G/R/S with axis locks and typed numbers, multi and box select, hide/lock, numbered views, quad view,
// X-ray, snapping, X-mirror, proportional editing, a labelled tool shelf, a right-click menu and live flight readouts.
// Every action is a command with a label and a shortcut, so the shelf, header, menus, keys and cheat sheet agree.
import { LOOK, inStep } from '../builder/rotors.js';
import { api } from '../api.js';
import { html, esc, fmt, fmtKg, toast, showError, debounce, modal, confirmDialog, promptDialog, dialogOpen, timeAgo, donorLabel, donorName } from '../ui.js';
import { followBuiltOn } from '../builder/builton.js';
import { icon } from '../icons.js';
import { go, launchGame } from '../app.js';
import { useElsewhere } from './modelout.js';
import { Viewport } from '../builder/viewport.js';
import { renderInspector, roundWidth } from '../builder/inspector.js';
import { renderOutliner, startRename } from '../builder/outliner.js';
import { Modal } from '../builder/transform.js';
import { Snapper, footOf, SNAP_TO } from '../builder/snap.js';
import { layOn, canLie, standing, adrift, follow, partsOfEngine, namesOf } from '../builder/seat.js';
import { READY, newOpening } from '../builder/openings.js';
import { DETAILS, LINES, PIECES, detailShape, lineShape, lineOver, materialLike } from '../builder/details.js';
import { PARTS, CONTROLS, soundsLikeParts, partUnder, withModels, waysToMove, putMade, tidyCovers, relink } from '../builder/covers.js';
import { MODEL_ACCEPT, MODEL_RX, BESIDE_RX, importModel, notReadable, putIn, read as readModel, fitPictures } from '../builder/importmodel.js';
import { holdHandles, pickHeld, remember, changedOnDisk, filesNow, modelFiles, putRefreshed } from '../builder/refresh.js';
import {
  MAX_POINTS, pieceOf, setPiece, setStep, plain, remake, resizeSteps, placesFor, isFullRing, chooseEdges, bakePipe, dropPoints, addEnd, addBetween, alongSkin, pathOf,
} from '../builder/recipes.js';
import { showMenu, closeMenu, menuOpen, cheatSheet, firstRunTips } from '../builder/menus.js';
import { OVERLAYS, drawings } from '../builder/overlays.js';
import {
  LISTS, KIND_LABEL, keyOf, parseKey, getItem, allKeys, itemName, originOf, medianOf, applyToPart, duplicatePart, addPart, removePart, xfPoint, eyeOf, newId, materialById,
} from '../builder/parts.js';
import {
  editModes, buildElements, selectedVerts, allIds, elementPoint, convertSelection, mirrorPartner, overlayFor, writeVerts,
  extrudeRing, ringBetween, edgeRing, MODE_LABEL, countOf,
} from '../builder/editmode.js';
import { isPropEngine, hasTwin, vec, meshCenter, panelsPivot, orderedRings, clampSides, ringOffsets, isPointRing, resampleRing, fuselageTransform, shapeTransform, faceAlong, faceBack, eulerToQuat, quatRotate } from '../builder/geometry.js';
import { COMBINE, canCombine, combineParts } from '../builder/combineparts.js';
import { SECTIONS, ENDS, withSection, withShoulders, poseOf, withPose, sectionOf, fitted, blendSections, withWidth, withEnd, endNow } from '../builder/sections.js';
import * as D from '../builder/defaults.js';
import { suggestMotion } from '../builder/motion.js';
import { stationKind, startMunition } from '../builder/munitions.js';
import { reportGroups } from './convert.js';
import { numbersBar } from '../builder/numbersbar.js';
import { mainWing, push as pushEngines, pushWord, widenIntakes } from '../builder/tips.js';
import { sizeStations } from '../builder/wingstations.js';
import { listDrafts, renderDrafts, newDraftId } from '../drafts.js';
import { showVersions } from '../versions.js';
import { findDialog } from '../builder/finddialog.js';
import { startGuide } from '../builder/guide.js';
import { guideButton, buildFirstPlane } from '../builder/guidestart.js';
import { loadKeys, keyLabel, firstKey, shortKey, keyParts, comboOf, commandFor, COMMANDS } from '../builder/keymap.js';

let copiedSection = null;      // a cross-section, kept while the app is open so it can go to another plane

export async function render(main, args) {
  const target = args[0];
  if (!target) return templatePicker(main);
  let doc;
  try {
    if (target === 'draft') {
      // #/build/draft/<draft id>; an old link without an id opens the newest draft.
      let draftId = args[1];
      if (!draftId) draftId = (await listDrafts())[0]?.id;
      const r = draftId ? await api.get(`/api/drafts/${encodeURIComponent(draftId)}`) : { draft: null };
      if (!r.draft) { go('#/build'); return {}; }
      doc = { draftId: r.draft.id, planeId: r.draft.plane_id, spec: r.draft.spec, meshSet: r.draft.mesh_set, sourceMeshes: r.source_meshes || [], report: [], fromDraft: true, savedJson: null };
      if (doc.planeId) {
        try { const p = await api.get(`/api/planes/${doc.planeId}`); doc.report = p.report; doc.savedJson = JSON.stringify(normalize(p.spec)); doc.fileModified = p.modified; doc.fileName = p.file_name; }
        catch { doc.planeId = null; }
      }
    } else {
      const p = await api.get(`/api/planes/${target}`);
      doc = { draftId: p.id, planeId: p.id, spec: p.spec, meshSet: p.mesh_set, sourceMeshes: p.source_meshes, report: p.report, note: p.note, savedJson: JSON.stringify(normalize(p.spec)), fileModified: p.modified, fileName: p.file_name };
      // This plane's own draft (each plane keeps its own, so opening another plane never loses it).
      const d = await api.get(`/api/drafts/${encodeURIComponent(p.id)}`).catch(() => null);
      if (d?.draft && JSON.stringify(normalize(d.draft.spec)) !== doc.savedJson) {
        const restore = await confirmDialog({
          title: 'Continue where you left off?',
          body: `You have unsaved changes to "${esc(d.draft.spec.name)}" from ${esc(timeAgo(d.draft.saved_at))}.`,
          confirm: 'Continue editing them', cancel: 'Open the saved plane',
        });
        if (restore) { doc.spec = d.draft.spec; doc.meshSet = d.draft.mesh_set; doc.sourceMeshes = d.source_meshes; doc.fromDraft = true; }
        else await api.del(`/api/drafts/${encodeURIComponent(p.id)}`).catch(() => {});
      } else if (d?.draft) await api.del(`/api/drafts/${encodeURIComponent(p.id)}`).catch(() => {});
    }
  } catch (e) {
    main.replaceChildren(html(`<div class="page"><div class="notice bad">${icon('warn')}<div><strong>This plane couldn't be opened.</strong><div>${esc(e.message)}</div>
      <div class="btn-row" style="margin-top:10px"><button type="button" class="btn" data-go="#/">Back to my planes</button></div></div></div></div>`));
    main.querySelector('[data-go]').onclick = () => go('#/');
    return {};
  }
  doc.spec = normalize(doc.spec);
  await loadKeys();
  return builder(main, doc);
}

/** The v2 lists the page relies on (the server fills them too; this keeps older drafts working). */
function normalize(spec) {
  spec.shapes ||= [];
  spec.references ||= [];
  spec.editor ||= { hidden: [], locked: [] };
  spec.editor.hidden ||= [];
  spec.editor.locked ||= [];
  return spec;
}

// ---------------------------------------------------------------- template picker

async function templatePicker(main) {
  const page = html(`<div class="page">
    <div class="page-head"><div><h1>Build a new plane</h1><p>Pick a starting point. Every template is a complete plane that flies; change anything you like.</p></div>
      <button type="button" class="btn" id="open-saved">${icon('folder')}Open a saved plane</button></div>
    <div id="drafts"></div>
    ${guideButton}
    <div class="template-grid" id="templates"><div class="loading-page"><span class="spinner"></span></div></div>
  </div>`);
  main.append(page);
  page.querySelector('#open-saved').onclick = () => go('#/');
  page.querySelector('.gd-start').onclick = buildFirstPlane;
  try {
    const [templates] = await Promise.all([api.get('/api/templates'), renderDrafts(page.querySelector('#drafts'), go)]);
    const grid = page.querySelector('#templates');
    const card = t => {
      const c = html(`<button type="button" class="card template-card">
          <span class="thumb ${t.id === 'blank' ? 'blank' : ''}">${t.id === 'blank' ? icon('plus', 'big') : `<img src="/api/templates/${t.id}/thumb" alt="">`}</span>
          <span class="body"><strong>${esc(t.name)}</strong><span>${esc(t.description)}</span></span>
        </button>`);
      c.onclick = () => startFromTemplate(t.id);
      return c;
    };
    const helis = templates.filter(t => t.group === 'helicopter');
    grid.replaceChildren(...templates.filter(t => t.group !== 'helicopter').map(card));
    if (helis.length) {
      grid.after(html(`<div class="section-title" style="margin-top:18px"><h2>Helicopters</h2></div>`),
        html(`<p class="muted small">Rotors, tail rotor or ducted fan, skids or wheels, and how it hovers. They fly in the game; the app's own flight is for planes only.</p>`),
        (() => { const g = html(`<div class="template-grid"></div>`); g.append(...helis.map(card)); return g; })());
    }
  } catch (e) { showError(e); }
  return { title: 'Build' };
}

export async function startFromTemplate(id, name = null, guide = null) {
  try {
    // Every new plane gets its own draft, so starting one never replaces unsaved work on another.
    const r = await api.get(`/api/templates/${id}`);
    const draftId = newDraftId();
    if (name) r.spec.name = name;
    if (guide) r.spec.editor = { ...r.spec.editor, guide };
    await api.put(`/api/drafts/${draftId}`, { spec: r.spec, mesh_set: '', plane_id: null });
    go(`#/build/draft/${draftId}`);
  } catch (e) { showError(e); }
}

// ---------------------------------------------------------------- the builder

// Each tool's key is its command's key (Settings can change it).
const TOOLS = [
  { id: 'select', label: 'Select', icon: 'select', cmd: 'tool-select', title: k => `Select${k ? ` (${k})` : ''}: click parts, drag a box` },
  { id: 'move', label: 'Move', icon: 'move', cmd: 'grab', title: k => `Move tool: drag the arrows${k ? ` (${k} moves with the mouse)` : ''}` },
  { id: 'rotate', label: 'Rotate', icon: 'rotate', cmd: 'rotate', title: k => `Rotate tool: drag the rings${k ? ` (${k} rotates with the mouse)` : ''}` },
  { id: 'scale', label: 'Scale', icon: 'scale', cmd: 'scale', title: k => `Scale tool: drag the handles${k ? ` (${k} scales with the mouse)` : ''}` },
];
const UNDO_BUDGET = 120e6; // characters of undo history

function builder(main, doc) {
  const S = {
    planeId: doc.planeId || null,
    fileName: doc.fileName || null,   // the plane's file, to find what the game reported about it
    gameReport: null,                 // what the mod did with it the last time the game started
    fileModified: doc.fileModified || null,   // the file's time when opened or last saved, to notice changes made elsewhere
    draftId: doc.draftId || doc.planeId || newDraftId(),
    spec: doc.spec,
    meshSet: doc.meshSet || '',
    sourceMeshes: doc.sourceMeshes || [],
    report: doc.report || [],
    savedJson: doc.savedJson,
    selected: [], active: null,
    mode: 'object', edit: null, lastElemMode: {},
    tool: 'select',
    view: { wire: false, xray: false, quad: false, snap: false, snapTo: 'grid', snapTurn: true, mirrorX: true, prop: false, propRadius: 1, markers: true, measure: false, drawn: {} },
    analysis: null, past: [], future: [], current: JSON.stringify(doc.spec),
    modal: null, pending: null, gizmoSession: null, press: null, boxMode: false,
    destroyed: false, hadParts: false, saving: false, fixedOpen: false, status: '',
  };

  const root = html(`<div class="builder" data-mode="object">
    <div class="b-top">
      <button type="button" class="icon-btn" data-a="back" title="My planes" aria-label="Back to my planes">${icon('back')}</button>
      <label class="sr-only" for="plane-name">Plane name</label>
      <input type="text" id="plane-name" class="name-input" autocomplete="off">
      <span class="save-state" id="save-state" aria-live="polite"></span>
      <span class="grow"></span>
      <button type="button" class="icon-btn" data-cmd="undo" aria-label="Undo">${icon('undo')}</button>
      <button type="button" class="icon-btn" data-cmd="redo" aria-label="Redo">${icon('redo')}</button>
      <button type="button" class="icon-btn" data-cmd="versions" aria-label="Earlier versions">${icon('clock')}</button>
      <button type="button" class="icon-btn" data-cmd="compare" title="Compare with another plane" aria-label="Compare with another plane">${icon('compare')}</button>
      <span class="sep"></span>
      <button type="button" class="btn" data-a="saveas">Save as…</button>
      <button type="button" class="icon-btn" data-a="modelout" title="Use in other programs (Blender, game engines)" aria-label="Use in other programs">${icon('export')}</button>
      <button type="button" class="btn primary" data-a="save" title="Save (Ctrl+S)">${icon('save', 'sm')}Save</button>
      <button type="button" class="btn" data-a="tunnel" title="See how the air goes round it, and where it drags, heats up, shows on radar and weighs">${icon('wind', 'sm')}Wind tunnel</button>
      <button type="button" class="btn" data-a="flyhere" title="Fly it right here, in seconds. No game needed">${icon('play', 'sm')}Fly here</button>
      <button type="button" class="btn" data-a="fly" title="Save, then start Nuclear Option straight into a flight in this plane">${icon('play', 'sm')}Test fly</button>
    </div>
    <div class="b-body">
      <div class="b-vpcol">
        <div class="vp-header" id="vp-header" role="toolbar" aria-label="View and mode"></div>
        <div class="vp-area">
          <div class="toolshelf" id="toolshelf" role="toolbar" aria-label="Tools" aria-orientation="vertical"></div>
          <div class="viewport-wrap" id="vp">
            <div class="vp-overlay vp-viewname" id="vp-viewname"></div>
            <div class="xf-readout" id="xf-readout" hidden></div>
            <div class="vp-overlay vp-legend"><button type="button" class="vp-chip mk" data-a="markers" aria-pressed="true" title="Where all the weight sits (the centre of gravity). Click to show or hide both markers"><span class="cg"></span>Balance point</button><button type="button" class="vp-chip mk" data-a="markers" aria-pressed="true" title="Where the wings and tail take hold when the nose moves (the neutral point). It should lie a little behind the balance point. Click to show or hide both markers"><span class="np"></span>Wings' middle</button><button type="button" class="vp-chip mk" data-a="overlays" aria-haspopup="menu" title="Show more on the plane: balance as the fuel burns, the engines' push, weights">More${icon('down', 'sm')}</button></div>
            <div class="vp-empty" id="vp-empty" hidden><div><strong>An empty plane</strong><p style="margin-top:6px">Press <kbd>Shift</kbd>+<kbd>A</kbd> or use the + buttons in the outliner to add a fuselage, wings and an engine. The checks below say what's still missing.</p></div></div>
            <div class="checks-drawer" id="checks" hidden></div>
          </div>
        </div>
      </div>
      <div class="b-side" id="side">
        <section class="outliner" aria-label="Outliner"><div class="pane-head"><h2>Outliner</h2><button type="button" class="icon-btn" data-cmd="add" title="Add a part (Shift+A)" aria-label="Add a part">${icon('plus', 'sm')}</button></div><div class="tree" id="outliner"></div></section>
        <div class="side-split" id="side-split" role="separator" aria-orientation="horizontal" title="Drag to resize"></div>
        <section class="props" aria-label="Properties"><div class="pane-head"><h2>Properties</h2></div><div class="inspector" id="inspector"></div></section>
      </div>
    </div>
    <div class="readout-bar" id="readouts"></div>
    <div class="statusbar" id="statusbar" aria-live="polite"></div>
  </div>`);
  main.replaceChildren(root);
  main.style.overflow = 'hidden';
  const $ = s => root.querySelector(s);
  const vpWrap = $('#vp');

  // ------------------------------------------------------------ commands

  const C = {};
  const MAPPED = new Set(COMMANDS.map(c => c.id));
  const cmd = (id, o) => { C[id] = { id, ...o }; if (MAPPED.has(id)) C[id].keys = keyLabel(id); };
  const run = (id, ...a) => { const c = C[id]; if (!c) return; if (S.paint && !whilePainting(id)) { S.paint.exit().then(() => { if (!S.destroyed) run(id, ...a); }); return; } if (c.enabled && !c.enabled()) { if (c.why) say(c.why()); return; } c.run(...a); };
  const tip = id => { const c = C[id]; return c ? `${c.label}${c.keys ? ` (${c.keys})` : ''}` : ''; };

  const inEdit = () => S.mode === 'edit' && !!S.edit;
  const editKind = () => (S.edit ? parseKey(S.edit.key).kind : null);
  const movable = () => S.selected.filter(k => k !== 'plane' && !isLocked(k) && !isHidden(k));
  const hasSel = () => (inEdit() ? S.edit.sel.size > 0 : movable().length > 0);
  const hasParts = () => ['fuselages', 'wings', 'engines', 'shapes'].some(k => (S.spec[k] || []).length);
  const isHidden = k => S.spec.editor.hidden.includes(k);
  const isLocked = k => S.spec.editor.locked.includes(k) || (k.startsWith('reference:') && !!getItem(S.spec, k)?.locked);
  const lockedKeys = () => S.spec.editor.locked;
  const isFixedMesh = k => !!k && k.startsWith('fuselage:') && getItem(S.spec, k)?.kind === 'mesh';
  const editPipe = () => (inEdit() && editKind() === 'shape' ? getItem(S.spec, S.edit.key)?.recipe?.pipe || null : null);   // a pipe is edited by its points
  const editMesh = () => inEdit() && editKind() === 'shape' && !editPipe();
  const isParamWing = () => inEdit() && editKind() === 'wing' && getItem(S.spec, S.edit.key)?.kind !== 'panels';

  cmd('undo', { label: 'Undo', group: 'General', keys: 'Ctrl+Z', icon: 'undo', run: () => undo() });
  cmd('redo', { label: 'Redo', group: 'General', keys: 'Ctrl+Shift+Z / Ctrl+Y', icon: 'redo', run: () => redo() });
  cmd('save', { label: 'Save', group: 'General', keys: 'Ctrl+S', icon: 'save', run: () => save() });
  cmd('saveAs', { label: 'Save as a new plane', group: 'General', icon: 'save', run: () => saveAs() });
  cmd('compare', { label: 'Compare with another plane, side by side', group: 'General', icon: 'compare', run: () => compareNow() });
  cmd('tunnel', { label: 'Wind tunnel: smoke, drag, heat, radar and weight', group: 'General', icon: 'wind', run: () => tunnelNow() });
  cmd('flyHere', { label: 'Fly here, in the app', group: 'General', icon: 'play', run: () => flyNow() });
  cmd('testFly', { label: 'Test fly in the game', group: 'General', icon: 'play', run: () => testFly() });
  cmd('modelOut', { label: 'Use in other programs', group: 'General', icon: 'export', run: () => modelOut() });
  cmd('versions', { label: 'Earlier versions', group: 'General', icon: 'clock', enabled: () => !!S.planeId, why: () => 'Save the plane first. After that, OpenPlane keeps the version before each save.', run: () => earlierVersions() });
  cmd('help', { label: 'Keyboard and mouse cheat sheet', group: 'General', keys: '? / F1', icon: 'help', run: () => cheatSheet(Object.values(C)) });
  cmd('find', { label: 'Find a tool', group: 'General', keys: 'F3', icon: 'search', run: () => findDialog(findable()) });
  cmd('add', { label: 'Add a part', group: 'Object', keys: 'Shift+A', icon: 'plus', run: (x, y) => addMenu(x, y) });
  cmd('toggleEdit', { label: 'Object / Edit mode', group: 'Modes', keys: 'Tab', icon: 'edit', run: () => toggleEdit() });
  cmd('tool-select', { label: 'Select tool', group: 'Tools', keys: 'W', icon: 'select', run: () => setTool('select') });
  cmd('grab', { label: 'Move', group: 'Transform', keys: 'G', icon: 'move', enabled: hasSel, why: () => 'Select something to move first.', run: () => startTransform('translate') });
  cmd('rotate', { label: 'Rotate', group: 'Transform', keys: 'R', icon: 'rotate', enabled: hasSel, why: () => 'Select something to rotate first.', run: () => startTransform('rotate') });
  cmd('scale', { label: 'Scale', group: 'Transform', keys: 'S', icon: 'scale', enabled: hasSel, why: () => 'Select something to scale first.', run: () => startTransform('scale') });
  cmd('axisInfo', { label: 'Lock to an axis while moving', group: 'Transform', keys: 'X / Y / Z', info: true, run: () => {} });
  cmd('planeInfo', { label: 'Lock to a plane (all but one axis)', group: 'Transform', keys: 'Shift+X / Shift+Y / Shift+Z', info: true, run: () => {} });
  cmd('typeInfo', { label: 'Exact value while transforming', group: 'Transform', keys: 'type a number', info: true, run: () => {} });
  cmd('snapHold', { label: 'Snap while held (no snapping when the magnet is on)', group: 'Transform', keys: 'Ctrl', info: true, run: () => {} });
  cmd('selectAll', { label: 'Select all', group: 'Select', keys: 'A', icon: 'select', run: () => selectAll() });
  cmd('selectNone', { label: 'Select none', group: 'Select', keys: 'Alt+A', run: () => selectNone() });
  cmd('selectInvert', { label: 'Invert selection', group: 'Select', keys: 'Ctrl+I', run: () => selectInvert() });
  cmd('boxSelect', { label: 'Box select', group: 'Select', keys: 'B', icon: 'select', run: () => { S.boxMode = true; say('Box select: drag a box over what you want. Shift adds, Ctrl removes.'); } });
  cmd('duplicate', { label: 'Duplicate', group: 'Object', keys: 'Shift+D', icon: 'copy', enabled: () => !inEdit() && movable().some(k => !k.startsWith('cockpit')), run: () => duplicate() });
  cmd('delete', { label: 'Delete', group: 'Object', keys: 'X / Delete', icon: 'trash', enabled: () => (inEdit() ? S.edit.sel.size > 0 : S.selected.some(k => k !== 'plane')), why: () => 'Select something to delete first.', run: (x, y) => del(x, y) });
  cmd('hide', { label: 'Hide selected', group: 'Object', keys: 'H', icon: 'eyeOff', enabled: () => !inEdit() && S.selected.some(k => k !== 'plane'), run: () => hideSelected() });
  cmd('hideOthers', { label: 'Hide the others', group: 'Object', keys: 'Shift+H', run: () => hideOthers() });
  cmd('unhide', { label: 'Show everything', group: 'Object', keys: 'Alt+H', icon: 'eye', run: () => unhideAll() });
  cmd('rename', { label: 'Rename', group: 'Object', keys: 'F2', icon: 'edit', enabled: () => !!S.active && S.active !== 'cockpit:cockpit', run: () => startRename($('#outliner'), S.active) });
  for (const [op, o] of Object.entries(COMBINE)) cmd(`combine-${op}`, { label: `${o.label}${op === 'cut' ? ' from the active part' : ''}`, group: 'Object', icon: { join: 'merge', cut: 'cut', overlap: 'inset' }[op], enabled: () => !inEdit() && combinable(), why: () => 'Select two shapes or bodies first (Shift-click), the one to keep last.', run: () => combineSelected(op) });
  cmd('makeEditable', { label: 'Make editable', group: 'Object', icon: 'cube', enabled: () => isFixedMesh(S.active), run: () => makeEditable() });
  cmd('mirrorPart', { label: 'Mirror on the other side', group: 'Object', icon: 'mirror', enabled: () => !!S.active && 'mirror' in (getItem(S.spec, S.active) || {}), run: () => change(s => { const it = getItem(s, S.active); it.mirror = !it.mirror; }, true, { outline: true }) });
  cmd('frameSel', { label: 'Frame selected', group: 'View', keys: 'F / Numpad .', icon: 'frame', run: () => frameSelected() });
  cmd('frameAll', { label: 'Frame all', group: 'View', keys: 'Home', icon: 'frame', run: () => vp.frameBox(null) });
  cmd('viewFront', { label: 'Front view', group: 'View', keys: 'Numpad 1', run: () => vp.setView('front') });
  cmd('viewBack', { label: 'Back view', group: 'View', keys: 'Ctrl+Numpad 1', run: () => vp.setView('back') });
  cmd('viewRight', { label: 'Right view', group: 'View', keys: 'Numpad 3', run: () => vp.setView('right') });
  cmd('viewLeft', { label: 'Left view', group: 'View', keys: 'Ctrl+Numpad 3', run: () => vp.setView('left') });
  cmd('viewTop', { label: 'Top view', group: 'View', keys: 'Numpad 7', run: () => vp.setView('top') });
  cmd('viewBottom', { label: 'Bottom view', group: 'View', keys: 'Ctrl+Numpad 7', run: () => vp.setView('bottom') });
  cmd('viewUser', { label: '3D view', group: 'View', icon: 'cube', run: () => { const r = vp.activeRig; r.setView('user'); r.orthographic = false; r.autoOrtho = false; r.update(); vp.frameBox(null); } });
  cmd('viewCockpit', { label: 'Cockpit view (from the pilot\'s eye)', group: 'View', keys: 'Numpad 0', icon: 'cockpit', run: () => cockpitView() });
  cmd('ortho', { label: 'Perspective / orthographic', group: 'View', keys: 'Numpad 5', icon: 'grid', run: () => vp.toggleOrtho() });
  cmd('quad', { label: 'Quad view', group: 'View', keys: 'Ctrl+Alt+Q', icon: 'quad', run: () => setView({ quad: !S.view.quad }) });
  cmd('xray', { label: 'X-ray', group: 'View', keys: 'Alt+Z', icon: 'xray', run: () => setView({ xray: !S.view.xray }) });
  cmd('wire', { label: 'Wireframe', group: 'View', keys: 'Shift+Z', icon: 'wire', run: () => setView({ wire: !S.view.wire }) });
  cmd('eyePicture', { label: 'Picture from the pilot\'s eye', group: 'View', icon: 'cockpit', run: () => { S.view.eye = S.view.eye === false; updateEyePicture(); say(S.view.eye ? 'On: it shows while you work on the cockpit.' : 'Off.', 3000); } });
  for (const o of OVERLAYS) cmd(`draw-${o.id}`, { label: o.label, group: 'View', icon: 'eye', run: () => setView({ drawn: { ...S.view.drawn, [o.id]: !S.view.drawn[o.id] } }) });
  cmd('measure', { label: 'Measure the selection', group: 'View', keys: 'Shift+M', icon: 'measure', run: () => setView({ measure: !S.view.measure }) });
  cmd('markers', { label: 'Balance markers', group: 'View', icon: 'eye', run: () => setView({ markers: !S.view.markers }) });
  cmd('onSkin', { label: 'Put on the skin', group: 'Transform', keys: 'Shift+G', icon: 'magnet', enabled: () => !inEdit() && movable().length > 0, why: () => 'Select a part first.', run: () => putOnSkin() });
  cmd('layOn', { label: 'Lay flat on the skin, where it is', group: 'Transform', keys: 'Alt+G', icon: 'magnet', enabled: () => !inEdit() && movable().some(k => canLie(S.spec, k)), why: () => 'Select details that stand on the plane first.', run: () => layFlat() });
  cmd('snapMenu', { label: 'What the magnet snaps to', group: 'Transform', icon: 'down', run: (x, y) => snapMenu(x, y) });
  cmd('snap', { label: 'Snapping', group: 'Transform', keys: 'Shift+Tab', icon: 'magnet', run: () => setView({ snap: !S.view.snap }) });
  cmd('mirrorX', { label: 'X mirror (edits mirror across the centre line)', group: 'Edit', icon: 'mirror', run: () => setView({ mirrorX: !S.view.mirrorX }) });
  cmd('prop', { label: 'Proportional editing', group: 'Edit', keys: 'O', icon: 'prop', run: () => setView({ prop: !S.view.prop }) });
  cmd('modeVert', { label: 'Vertex select', group: 'Edit', keys: '1', icon: 'vert', run: () => setElemMode('vert') });
  cmd('modeEdge', { label: 'Edge select (ring select on a fuselage)', group: 'Edit', keys: '2', icon: 'edge', run: () => setElemMode(editKind() === 'fuselage' ? 'ring' : 'edge') });
  cmd('modeFace', { label: 'Face select (strips on a wing)', group: 'Edit', keys: '3', icon: 'face', run: () => setElemMode(editKind() === 'fuselage' ? 'ring' : 'face') });
  cmd('extrude', { label: 'Extrude', group: 'Edit', keys: 'E', icon: 'extrude', enabled: () => inEdit() && editKind() !== 'wing' && S.edit.sel.size > 0, why: () => 'Select a ring (fuselage) or faces (shape) first.', run: () => extrude() });
  cmd('inset', { label: 'Inset faces', group: 'Edit', keys: 'I', icon: 'inset', enabled: () => editMesh() && S.edit.sel.size > 0, why: () => 'Select faces of a shape first.', run: () => shapeOp('inset') });
  cmd('loopcut', { label: 'Loop cut', group: 'Edit', keys: 'Ctrl+R', icon: 'loopcut', enabled: () => inEdit() && editKind() !== 'wing', why: () => 'Loop cut works on a fuselage or a shape in Edit mode.', run: () => startLoopCut() });
  cmd('merge', { label: 'Merge vertices', group: 'Edit', keys: 'M', icon: 'merge', enabled: () => editMesh() && S.edit.sel.size > 0, run: (x, y) => mergeMenu(x, y) });
  cmd('subdivideApply', { label: 'Subdivide', group: 'Edit', icon: 'smooth', enabled: () => editMesh(), run: () => shapeOp('subdivide') });
  cmd('recalc', { label: 'Make faces point outwards', group: 'Edit', keys: 'Shift+N', icon: 'refresh', enabled: () => editMesh(), run: () => shapeOp('recalc_outward') });
  cmd('flip', { label: 'Flip faces', group: 'Edit', icon: 'mirror', enabled: () => editMesh() && S.edit.sel.size > 0, run: () => shapeOp('flip') });
  cmd('roundEdges', { label: 'Round these edges', group: 'Edit', icon: 'smooth', enabled: () => editMesh() && S.edit.sel.size > 0, why: () => 'Select edges (or faces) of a shape first.', run: () => roundChosen(true) });
  cmd('sharpEdges', { label: 'Keep these edges sharp', group: 'Edit', icon: 'edge', enabled: () => editMesh() && S.edit.sel.size > 0, why: () => 'Select edges (or faces) of a shape first.', run: () => roundChosen(false) });
  cmd('hingeHere', { label: 'Hinge here (it turns about the selected edge in flight)', group: 'Edit', icon: 'rotate', enabled: () => inEdit() && editKind() === 'shape' && S.edit.sel.size > 0, why: () => 'Select an edge of a shape first.', run: () => hingeHere() });
  cmd('wingSweep', { label: 'Sweep the wing', group: 'Edit', icon: 'wing', enabled: () => isParamWing(), run: () => wingParam('sweep_deg', 'Sweep', '°', 0.2, -60, 75) });
  cmd('wingDihedral', { label: 'Dihedral', group: 'Edit', icon: 'wing', enabled: () => isParamWing(), run: () => wingParam('dihedral_deg', 'Dihedral', '°', 0.2, -45, 60) });
  cmd('wingTwist', { label: 'Twist the tip', group: 'Edit', icon: 'rotate', enabled: () => isParamWing(), run: () => wingParam('twist_deg', 'Tip twist', '°', 0.05, -30, 30) });
  cmd('smoothBody', { label: 'Smooth the body (off, ×2, ×4, ×8 rings)', group: 'Edit', keys: 'Shift+S', icon: 'smooth', enabled: () => inEdit() && editKind() === 'fuselage', why: () => 'Smoothing is for a fuselage in Edit mode.', run: () => {
    const key = S.edit.key;
    const next = ((+getItem(S.spec, key).smooth || 0) + 1) % 4;
    change(s => { getItem(s, key).smooth = next; }, true);
    say(next ? `Smoothing on: ${1 << next}× the rings between your rings (in the game too).` : 'Smoothing off.');
  } });
  cmd('paint', { label: 'Paint the plane', group: 'Object', keys: 'P', icon: 'brush', run: () => togglePaint() });
  cmd('addReference', { label: 'Add a reference image', group: 'Object', icon: 'image', run: (view = null, file = null) => addReference(typeof view === 'string' ? view : null, file) });
  cmd('makeWork', { label: 'Make model wings, tail and gear work', group: 'Object', icon: 'magic', enabled: () => !inEdit() && (S.spec.shapes || []).some(s => !s.interior && !s.covers), why: () => 'Bring in a 3D model first.', run: () => putPart({ ids: [], kind: 'all' }) });
  cmd('refreshModel', { label: 'Refresh a model that changed', group: 'Object', icon: 'refresh', enabled: () => !inEdit() && modelFiles(S.spec).length > 0, why: () => 'No part of this plane is from a 3D model file.', run: () => refreshAny() });
  cmd('importObj', { label: 'Bring in a 3D model (.glb, .fbx, .obj, .stl, .step)', group: 'Object', icon: 'import', run: (file = null) => importObj(file) });

  // ------------------------------------------------------------ the 3D view

  const vp = new Viewport(vpWrap, {
    onPointerDown: e => { if (S.paint && e.button === 0 && !e.altKey) { S.paint.down(e); return true; } return !S.paint && pointerDown(e); },
    onLeftDown: e => leftDown(e),
    onPointerMove: e => (S.paint ? S.paint.move(e) : pointerMove(e)),
    onPointerUp: e => (S.paint ? S.paint.up(e) : pointerUp(e)),
    onRightClick: e => { if (!S.paint) contextMenu(e.clientX, e.clientY); },
    onWheel: e => {
      if (S.paint) return S.paint.wheel(e);
      if (S.modal && S.view.prop && inEdit()) { S.view.propRadius = Math.max(0.05, S.view.propRadius * (e.deltaY > 0 ? 1.12 : 1 / 1.12)); S.modal.update(); showPropCircle(); return true; }
      return false;
    },
    onViewChange: () => { updateViewName(); updateEyePicture(); markHeader(); if (S.view.prop && S.modal) showPropCircle(); },
    onGizmoStart: () => gizmoStart(),
    onGizmoChange: op => gizmoChange(op),
    onGizmoEnd: () => gizmoEnd(),
    onThemeChange: () => refreshEdit(),
  });
  vp.setSourceMeshes(S.sourceMeshes);
  vp.setPlane(S.spec);
  vp.setHiddenLocked(S.spec.editor.hidden, lockedKeys());
  vp.frameBox(null);

  // ------------------------------------------------------------ header, tool shelf, status bar

  function renderHeader() {
    const h = $('#vp-header');
    const b = (id, label, opts = {}) => `<button type="button" class="hb" data-cmd="${id}" title="${esc(tip(id))}" ${opts.pressed != null ? `aria-pressed="${opts.pressed}"` : ''}>${C[id].icon ? icon(C[id].icon) : ''}${label ? `<span>${esc(label)}</span>` : ''}</button>`;
    const modes = inEdit() ? editModes(S.spec, S.edit.key) || [] : [];
    const modeKey = m => (m === 'vert' ? 1 : m === 'edge' || m === 'ring' ? 2 : 3);
    h.innerHTML = `
      <div class="seg" role="group" aria-label="Mode"><button type="button" class="mode-btn" data-mode="object" aria-pressed="${!inEdit() && !S.paint}" title="Object mode (Tab)">Object</button><button type="button" class="mode-btn" data-mode="edit" aria-pressed="${inEdit()}" title="Edit mode (Tab): reshape the active part">Edit</button><button type="button" class="mode-btn" data-mode="paint" aria-pressed="${!!S.paint}" title="Paint the plane${firstKey('paint') ? ` (${firstKey('paint')})` : ''}">Paint</button></div>
      ${modes.length ? `<div class="seg" role="group" aria-label="Select">${modes.map(m => `<button type="button" data-elem="${m}" aria-pressed="${S.edit.mode === m}" title="${MODE_LABEL[m]} select (${modeKey(m)})">${icon(m)}<span class="hide-narrow">${MODE_LABEL[m]}</span></button>`).join('')}</div>` : ''}
      <span class="sep"></span>
      ${b('add', 'Add')}
      <span class="sep"></span>
      
      <div class="seg" role="group" aria-label="Views">
        <button type="button" data-cmd="viewTop" title="${esc(tip('viewTop'))} · Ctrl+click: bottom">Top</button>
        <button type="button" data-cmd="viewFront" title="${esc(tip('viewFront'))} · Ctrl+click: back">Front</button>
        <button type="button" data-cmd="viewRight" title="${esc(tip('viewRight'))} · Ctrl+click: left">Side</button>
        <button type="button" data-cmd="viewUser" title="3D view">3D</button>
        <button type="button" data-cmd="viewCockpit" title="${esc(tip('viewCockpit'))}: check the interior and instruments">Cockpit</button>
      </div>
      ${b('ortho', '')}${b('frameSel', '')}${b('frameAll', '')}${b('quad', '', { pressed: S.view.quad })}
      <span class="sep"></span>
      <div class="seg" role="group" aria-label="Shading">
        <button type="button" data-shade="solid" aria-pressed="${!S.view.wire}" title="Solid">${icon('solid')}</button>
        <button type="button" data-shade="wire" aria-pressed="${S.view.wire}" title="${esc(tip('wire'))}">${icon('wire')}</button>
      </div>
      ${b('xray', '', { pressed: S.view.xray })}
      <span class="sep"></span>
      ${b('snap', S.view.snapTo === 'grid' ? '' : SNAP_TO.find(s => s.id === S.view.snapTo).label.split(' ')[0], { pressed: S.view.snap })}${b('snapMenu', '')}${b('mirrorX', 'X', { pressed: S.view.mirrorX })}${b('prop', '', { pressed: S.view.prop })}${b('measure', '', { pressed: S.view.measure })}
      <span class="grow"></span>
      ${b('find', '')}${b('help', '')}`;
    markHeader();
  }

  function markHeader() {
    const r = vp.activeRig;
    root.querySelectorAll('#vp-header [data-cmd^=view]').forEach(el => el.setAttribute('aria-pressed', String(
      (el.dataset.cmd === 'viewTop' && (r.view === 'top' || r.view === 'bottom')) || (el.dataset.cmd === 'viewFront' && (r.view === 'front' || r.view === 'back'))
      || (el.dataset.cmd === 'viewRight' && (r.view === 'right' || r.view === 'left')) || (el.dataset.cmd === 'viewUser' && r.view === 'user' && !r.cockpit)
      || (el.dataset.cmd === 'viewCockpit' && !!r.cockpit))));
    const o = root.querySelector('#vp-header [data-cmd=ortho]');
    if (o) { o.setAttribute('aria-pressed', String(r.orthographic)); o.title = `${r.orthographic ? 'Orthographic' : 'Perspective'}: click to switch${firstKey('ortho') ? ` (${firstKey('ortho')})` : ''}`; }
  }

  $('#vp-header').addEventListener('click', e => {
    const t = e.target.closest('button');
    if (!t) return;
    if (t.dataset.mode === 'paint') { if (!S.paint) togglePaint(); return; }
    if (t.dataset.mode && S.paint) { S.paint.exit().then(() => { if (!S.destroyed && t.dataset.mode === 'edit') toggleEdit(); }); return; }
    if (t.dataset.mode) { if ((t.dataset.mode === 'edit') !== inEdit()) toggleEdit(); return; }
    if (t.dataset.elem) { setElemMode(t.dataset.elem); return; }
    if (t.dataset.shade) { setView({ wire: t.dataset.shade === 'wire' }); return; }
    const id = t.dataset.cmd;
    if (!id) return;
    if (e.ctrlKey && id === 'viewTop') return vp.setView('bottom');
    if (e.ctrlKey && id === 'viewFront') return vp.setView('back');
    if (e.ctrlKey && id === 'viewRight') return vp.setView('left');
    const r = t.getBoundingClientRect();
    run(id, r.left, r.bottom + 2);
  });

  function renderShelf() {
    const sh = $('#toolshelf');
    const tool = t => { const k = firstKey(t.cmd); return `<button type="button" class="tool" data-tool="${t.id}" aria-pressed="${S.tool === t.id}" title="${esc(t.title(k))}">${icon(t.icon)}<span class="t">${t.label}</span>${k ? `<kbd>${esc(shortKey(k))}</kbd>` : ''}</button>`; };
    const act = (id, label) => { const keys = shortKey(firstKey(id)); return `<button type="button" class="tool" data-cmd="${id}" title="${esc(tip(id))}" ${C[id].enabled && !C[id].enabled() ? 'disabled' : ''}>${icon(C[id].icon)}<span class="t">${label}</span>${keys ? `<kbd>${esc(keys)}</kbd>` : ''}</button>`; };
    let out = TOOLS.map(tool).join('');
    out += '<div class="shelf-sep"></div>';
    if (!inEdit()) {
      out += act('add', 'Add', '⇧A') + act('duplicate', 'Duplicate', '⇧D') + act('delete', 'Delete', 'X') + act('toggleEdit', 'Edit', 'Tab') + act('paint', 'Paint', 'P');
      out += '<div class="shelf-sep"></div>' + act('addReference', 'Reference', '') + act('measure', 'Measure', '⇧M');
    } else {
      const k = editKind();
      if (k === 'fuselage') out += act('extrude', 'Extrude', 'E') + act('loopcut', 'Loop cut', '^R') + act('delete', 'Delete', 'X') + act('smoothBody', 'Smooth', '⇧S');
      if (editPipe()) out += act('extrude', 'Add point', 'E') + act('loopcut', 'Point between', '^R') + act('delete', 'Delete', 'X');
      else if (k === 'shape') out += act('extrude', 'Extrude', 'E') + act('inset', 'Inset', 'I') + act('loopcut', 'Loop cut', '^R') + act('merge', 'Merge', 'M') + act('delete', 'Delete', 'X');
      if (k === 'wing') out += act('wingSweep', 'Sweep', '') + act('wingDihedral', 'Dihedral', '') + act('wingTwist', 'Twist', '');
      out += '<div class="shelf-sep"></div>' + act('prop', 'Falloff', 'O') + act('toggleEdit', 'Done', 'Tab');
    }
    sh.innerHTML = out;
    sh.querySelectorAll('[data-cmd=prop]').forEach(b => b.setAttribute('aria-pressed', String(S.view.prop)));
    sh.querySelectorAll('[data-cmd=paint]').forEach(b => b.setAttribute('aria-pressed', String(!!S.paint)));
    sh.querySelectorAll('[data-cmd=measure]').forEach(b => b.setAttribute('aria-pressed', String(S.view.measure)));
  }
  $('#toolshelf').addEventListener('click', e => {
    const t = e.target.closest('button');
    if (!t) return;
    if (t.dataset.tool) { setTool(t.dataset.tool); return; }
    const r = t.getBoundingClientRect();
    run(t.dataset.cmd, r.right + 4, r.top);
  });
  root.querySelectorAll('.b-top [data-cmd]').forEach(b => { b.title = tip(b.dataset.cmd); b.onclick = () => run(b.dataset.cmd); });

  function setTool(id) {
    S.tool = id;
    renderShelf();
    updateGizmo();
    updateStatus();
  }

  function updateStatus() {
    // A hint: fixed key names, or [command ids] whose own keys show (a command with no key drops out).
    const k = (keys, what) => {
      const list = Array.isArray(keys) ? keys.map(firstKey).filter(Boolean) : keys.split(' ');
      return list.length ? `<span class="hint">${list.map(x => `<kbd>${esc(x)}</kbd>`).join('')} ${esc(what)}</span>` : '';
    };
    let hints;
    if (S.paint) hints = [k('Drag', 'paint'), k('Shift+Click', 'straight line'), k('Shift+Wheel', 'brush size'), k('Middle-drag', 'orbit'), k('Right-drag', 'move the view'), k(['undo'], 'undo'), k('Esc', 'done')];
    else if (S.modal?.bothSides) hints = [k('Click', 'leave it there'), k('Shift+click', 'and take another'), k('M', 'both sides'), k('T', 'turn to match'), k('0-9', 'exact value'), k('Esc', 'take it away')];
    else if (S.modal) hints = [k('Mouse', 'adjust'), k('X Y Z', 'axis'), k('Shift+X', 'plane'), k('0-9', 'exact value'), k('Ctrl', S.modal.ctx.onto?.always ? 'move freely' : S.view.snap ? 'no snapping' : 'snap'), ...(S.modal.ctx.onto && (S.modal.ctx.onto.always || S.view.snapTo === 'skin') ? [k('T', 'turn to match')] : []), k('Enter', 'confirm'), k('Esc', 'cancel')];
    else if (S.pending?.type === 'pipe') hints = [k('Click', 'next point'), k('Enter', 'done'), k('Right-click', 'done'), k('Backspace', 'take one back'), k('Middle-drag', 'orbit'), k('Esc', 'cancel')];
    else if (S.pending?.type === 'loopcut') hints = [k('Click', editPipe() ? 'point here' : 'cut here'), k('Esc', 'cancel')];
    else if (S.pending?.type === 'decal') hints = [k('Click', 'place the picture'), k('Esc', 'cancel')];
    else if (S.pending?.type === 'instrument') hints = [k('Click', 'leave it there'), k('Esc', 'put it back')];
    else if (S.pending?.type === 'piece') hints = [k('Click', 'leave it there'), k('Shift+click', 'and take another'), k('Esc', 'cancel')];
    else if (S.pending?.type === 'calibrate') hints = [k('Click', S.pending.pts.length ? 'second point' : 'first point'), k('Esc', 'cancel')];
    else if (inEdit()) {
      const kind = editKind();
      hints = [k('Click', 'select'), k('Shift+Click', 'add'), k(['selectAll'], 'all'), k(['grab', 'rotate', 'scale'], 'move, rotate, scale')];
      if (kind === 'fuselage') hints.push(k(['modeVert', 'modeEdge'], 'vertex, ring'), k(['extrude'], 'extrude ring'), k(['loopcut'], 'loop cut'), k(['prop'], 'falloff'));
      if (editPipe()) hints.push(k(['extrude'], 'point at the end'), k(['loopcut'], 'point between'), k(['delete'], 'delete'));
      else if (kind === 'shape') hints.push(k(['modeVert', 'modeEdge', 'modeFace'], 'vert, edge, face'), k(['extrude'], 'extrude'), k(['inset'], 'inset'), k(['loopcut'], 'loop cut'), k(['merge'], 'merge'));
      if (kind === 'wing') hints.push(k(['modeVert', 'modeFace'], 'corners, strips'));
      hints.push(k(['toggleEdit'], 'done'));
    } else if (S.selected.length) hints = [k(['grab'], 'move'), k(['rotate'], 'rotate'), k(['scale'], 'scale'), k(['duplicate'], 'duplicate'), k(['delete'], 'delete'), k(['hide'], 'hide'), k(['toggleEdit'], 'edit'), k(['frameSel'], 'frame'), k('Right-click', 'menu')];
    else hints = [k('Click', 'select'), k('Drag', 'box select'), k(['add'], 'add'), k('Middle-drag', 'orbit'), k('Wheel', 'zoom'), k(['find'], 'find a tool'), k(['help'], 'all shortcuts')];
    const parts = allKeys(S.spec).filter(x => !x.startsWith('reference')).length;
    const stat = inEdit() ? `${countOf(S.edit.mode, S.edit.sel.size)} selected` : `${S.selected.length ? `${S.selected.length} of ` : ''}${parts} parts`;
    $('#statusbar').innerHTML = `${S.status ? `<span class="hint" style="color:var(--text)">${esc(S.status)}</span>` : hints.join('')}<span class="grow"></span><span class="stat">${esc(stat)}</span>`;
  }
  let statusTimer = null;
  function say(msg, ms = 4500) { S.status = msg; updateStatus(); clearTimeout(statusTimer); statusTimer = setTimeout(() => { S.status = ''; updateStatus(); }, ms); }

  function updateViewName() {
    const r = vp.activeRig;
    const name = S.active && S.active !== 'plane' ? itemName(S.spec, S.active) : S.spec.name;
    $('#vp-viewname').innerHTML = `<span><b>${esc(S.view.quad ? 'Quad view' : r.label())}</b> · ${S.paint ? 'Paint mode' : inEdit() ? `Edit mode · ${esc(MODE_LABEL[S.edit.mode])}` : 'Object mode'} · ${esc(name || '')}</span>`;
    vpWrap.querySelectorAll('.quad-label, .quad-lines').forEach(e => e.remove());
    if (S.view.quad) {
      vpWrap.append(html('<div class="quad-lines"></div>'));
      [['Top', '8px', '26px'], ['Front', 'calc(50% + 8px)', '26px'], ['Right', '8px', 'calc(50% + 6px)'], ['User', 'calc(50% + 8px)', 'calc(50% + 6px)']].forEach(([t, l, tp]) => {
        const el = html(`<div class="quad-label">${t}</div>`); el.style.left = l; el.style.top = tp; vpWrap.append(el);
      });
    }
  }

  // ------------------------------------------------------------ state changes and undo

  /** Applies a change to the plane. `final` records an undo step; live changes (typing, dragging) don't. */
  function change(fn, final = true, opts = {}) { fn(S.spec); changed(final, opts); }

  function changed(final, opts = {}) {
    if (!final) settleRecipes(false); else tidyCovers(S.spec);
    vp.setPlane(S.spec);
    if (final && settleRecipes(true)) vp.setPlane(S.spec);      // (after the first one: the copies look for the skin as it is now)
    vp.setHiddenLocked(S.spec.editor.hidden, lockedKeys());
    refreshEdit();
    if (opts.outline || final) renderOutline();
    if (opts.title && document.activeElement !== $('#plane-name')) $('#plane-name').value = S.spec.name;
    // The view's caption names the plane (or the active part): keep it in step with a rename.
    if (opts.title || !S.active || S.active === 'plane') updateViewName();
    if (final) commit(opts.join);
    if (final && S.paint && !opts.paint) S.paint.sync();
    if (final && opts.inspector !== false) renderInspectorSoon();
    if (S.view.measure) showMeasure();
    updateEyePicture();
    numbers.working(); analyzeSoon();
    if (final) seatsSoon();
    draftSoon();
    if (final) updateSaveState(); else if (S.savedJson !== null) $('#save-state').textContent = 'Unsaved changes';
    if (!S.gizmoSession && !S.modal) updateGizmo();
    const parts = hasParts();
    $('#vp-empty').hidden = parts;
    if (parts && !S.hadParts) vp.frameBox(null);
    S.hadParts = parts;
  }

  // ---- shapes made in steps (recipes.js): copies follow the skin, and rounding keeps its width when the shape is scaled
  const madeAt = new Map();          // shape id -> where it stood when it was last made
  const standsAt = sh => ({ at: JSON.stringify([sh.position, sh.rotation_deg, sh.scale, sh.recipe.pipe?.points]), scale: JSON.stringify(sh.scale) });
  function learnRecipes() {
    madeAt.clear();
    for (const sh of S.spec.shapes || []) if (sh.recipe) madeAt.set(sh.id, standsAt(sh));
  }
  /** Makes the moved, turned or scaled ones again; true when one changed. While a change is still going on, the copies just come along. */
  function settleRecipes(final) {
    let any = false;
    for (const sh of S.spec.shapes || []) {
      if (!sh.recipe) { madeAt.delete(sh.id); continue; }
      const was = madeAt.get(sh.id), now = standsAt(sh);
      if (!was) { madeAt.set(sh.id, now); continue; }
      if (final ? was.at === now.at : was.scale === now.scale) continue;
      if (final) {
        if (sh.recipe.pipe) { bakePipe(sh); pipeUps(sh); }
        if (sh.recipe.copies) sh.recipe.copies = { ...sh.recipe.copies, places: placesFor(sh, sh.recipe.copies, around(sh, sh.recipe.copies)) };
        madeAt.set(sh.id, standsAt(sh));
      } else was.scale = now.scale;
      remake(sh);
      any = true;
    }
    return any;
  }

  const skinKeys = (id = null) => ['fuselage', 'shape', 'wing', 'engine'].flatMap(kind => (S.spec[LISTS[kind]] || []).filter(x => x.id !== id && !x.interior).map(x => keyOf(kind, x.id))).filter(k => !isHidden(k));
  /** A strip's flat side faces the skin it lies on; points in the open keep the way they had. */
  function pipeUps(sh) {
    const p = sh.recipe.pipe, T = shapeTransform(sh), keys = skinKeys(sh.id), back = [-T.quat[0], -T.quat[1], -T.quat[2], T.quat[3]], reach = Math.max(0.05, 1.5 * p.height_m);
    p.ups = (p.points || []).map((q, i) => {
      const at = T.toPlane(q), was = p.ups?.[i] || [0, 1, 0], hit = vp.skinNear(at, quatRotate(T.quat, was), keys, reach) || vp.skinNear(at, null, keys, reach);
      return hit ? quatRotate(back, hit.normal).map(v => Math.round(v * 1e4) / 1e4) : was;
    });
  }

  /** The middle line of a part at a place along the plane, on the side `x` is: z => [x, y]. */
  function middleOf(key, x) {
    const it = getItem(S.spec, key), { kind } = parseKey(key);
    if (!it) return null;
    const side = p => (it.mirror && p[0] * x < 0 ? [-p[0], p[1]] : [p[0], p[1]]);
    if (kind === 'fuselage' && it.kind !== 'mesh') {
      const T = fuselageTransform(it), line = orderedRings(it).map(r => T.toPlane([0, +r.y || 0, +r.z || 0])).sort((a, b) => a[2] - b[2]);
      if (!line.length) return null;
      return z => {
        const j = line.findIndex(p => p[2] >= z);
        if (j <= 0) return side(line[j < 0 ? line.length - 1 : 0]);
        const a = line[j - 1], b = line[j];
        return side(vec.lerp(a, b, (z - a[2]) / Math.max(1e-6, b[2] - a[2])));
      };
    }
    let p = originOf(S.spec, key, S.sourceMeshes);
    if (kind === 'shape') { const T = shapeTransform(it), v = pieceOf(it).vertices.map(T.toPlane), mid = i => (v.reduce((m, q) => Math.min(m, q[i]), Infinity) + v.reduce((m, q) => Math.max(m, q[i]), -Infinity)) / 2; if (v.length) p = [mid(0), mid(1), mid(2)]; }
    return () => side(p);
  }

  /** What copies need to know about the plane round a shape: the skin, and the middle a ring goes about. */
  function around(sh, copies) {
    const keys = skinKeys(sh.id), at = sh.position || [0, 0, 0], skin = (p, n) => vp.skinNear(p, n, keys);
    let body = copies.around && middleOf(copies.around, at[0]);
    if (!body) {
      const on = skin(at, null)?.key, far = k => { const m = middleOf(k, at[0])?.(at[2]); return !m ? Infinity : Math.hypot(m[0] - at[0], m[1] - at[1], k.startsWith('engine:') ? (+getItem(S.spec, k).position?.[2] || 0) - at[2] : 0); };
      const key = on && !on.startsWith('wing:') ? on : keys.filter(k => /^(fuselage|engine):/.test(k)).sort((a, b) => far(a) - far(b))[0];
      body = key && middleOf(key, at[0]);
    }
    return { skin, body: body || (() => [0, 0]) };
  }

  /** Sets a step of the selected shape (rounded edges, copies, its pipe); null takes it away. */
  function recipeStep(step, value, final = true) {
    const key = S.edit?.key || S.active;
    let bare = false;
    change(s => {
      const sh = getItem(s, key), had = sh.recipe?.[step];
      if (step === 'copies' && value) {
        const c = { ...had, ...value };
        if (isFullRing(c) && !isFullRing(had)) sh.mirror = false;          // it already goes round to the other side
        value = { ...c, places: placesFor(sh, c, around(sh, c)) };
      }
      const n = sh.vertices.length;
      setStep(sh, step, value);
      bare = step === 'round' && !!value && !had && sh.vertices.length === n;
    }, final, { outline: final });
    if (bare) say('This shape has no sharp edges to round. In Edit mode you can choose edges yourself.', 6000);
    if (final && step === 'copies' && value?.kind === 'ring' && value.places.length && Math.max(...value.places.map(t => Math.hypot(t[0], t[1], t[2]))) < 0.02) say('The shape is in the middle of its ring. Move it outwards (G) and the copies spread out.', 7000);
  }

  function plainShape() {
    change(s => { plain(getItem(s, S.edit?.key || S.active)); }, true);
    if (S.edit) { S.edit.sel = new Set(); renderHeader(); editSelChanged(); }
    say('An ordinary shape now. Ctrl+Z brings its numbers back.', 5000);
  }

  /** Edit mode: rounds the selected edges, or keeps them sharp. */
  function roundChosen(on) {
    const key = S.edit.key, sh = getItem(S.spec, key), el = buildElements(S.spec, key), mode = S.edit.mode, vs = selectedVerts(el, mode, S.edit.sel);
    const inFaces = new Set(mode === 'face' ? el.faces.filter(f => S.edit.sel.has(f.id)).flatMap(f => f.verts.map((a, k) => { const b = f.verts[(k + 1) % f.verts.length]; return a < b ? `${a}|${b}` : `${b}|${a}`; })) : []);
    const ids = new Set(el.edges.filter(e => (mode === 'edge' ? S.edit.sel.has(e.id) : mode === 'face' ? inFaces.has(e.id) : vs.has(e.a) && vs.has(e.b))).map(e => e.id));
    if (S.view.mirrorX) for (const id of [...ids]) { const [a, b] = id.split('|').map(v => mirrorPartner(el, sh, +v) ?? +v), m = a < b ? `${a}|${b}` : `${b}|${a}`; if (el.edges.some(e => e.id === m)) ids.add(m); }
    if (!ids.size) { say('Select the two corners of an edge, or switch to Edge select (2).'); return; }
    change(s => { const it = getItem(s, key); chooseEdges(it, [...ids].map(id => id.split('|').map(Number)), on, { width_m: roundWidth(it), steps: 2 }); }, true);
    editSelChanged();
    if (on) say('Rounded. Set the width and steps under Rounded edges.', 5000);
  }

  /** A step for Ctrl+Z; `join` makes it part of the step before. */
  function commit(join) {
    const now = JSON.stringify(S.spec);
    if (now === S.current) return;
    if (!join) { S.past.push(S.current); numbers.committed(); }
    let total = S.past.reduce((n, s) => n + s.length, 0);
    while (S.past.length > 1 && (S.past.length > 300 || total > UNDO_BUDGET)) total -= S.past.shift().length;
    S.future = [];
    S.current = now;
    updateUndo();
    updateSaveState();
  }

  function restore(json) {
    S.spec = normalize(JSON.parse(json));
    S.current = json;
    numbers.committed(); numbers.working();
    learnRecipes();
    S.selected = S.selected.filter(k => k === 'plane' || getItem(S.spec, k));
    if (S.active && !getItem(S.spec, S.active)) S.active = S.selected[S.selected.length - 1] || null;
    if (S.edit && !getItem(S.spec, S.edit.key)) { exitEdit(false); renderHeader(); updateViewName(); }
    if (S.edit) { const el = buildElements(S.spec, S.edit.key); const ok = new Set(allIds(el, S.edit.mode)); S.edit.sel = new Set([...S.edit.sel].filter(id => ok.has(id))); }
    vp.setPlane(S.spec);
    vp.setHiddenLocked(S.spec.editor.hidden, lockedKeys());
    guide?.sync();
    seats = null; seatsSoon();          // a step back or forward is the player's own: nothing to offer, only to note how the parts stand now
    vp.setSelection(S.selected, S.active);
    $('#plane-name').value = S.spec.name;
    refreshEdit(); renderOutline(); renderInspector_(); analyzeSoon(); draftSoon(); updateUndo(); updateSaveState(); updateGizmo(); renderShelf(); updateStatus();
    S.paint?.sync();
  }
  function undo() { if (S.modal) return; if (S.pending?.type === 'piece') { dropPiece(); return; } if (S.paint?.busy()) { S.paint.flush().then(undo); return; } if (!S.past.length) return; commit(); if (!S.past.length) return; S.future.push(S.current); restore(S.past.pop()); say('Undone.', 1500); }
  function redo() { if (S.modal) return; if (S.paint?.busy()) { S.paint.flush().then(redo); return; } if (!S.future.length) return; S.past.push(S.current); restore(S.future.pop()); say('Redone.', 1500); }

  function updateUndo() {
    root.querySelector('[data-cmd=undo]').disabled = !S.past.length && JSON.stringify(S.spec) === S.current;
    root.querySelector('[data-cmd=redo]').disabled = !S.future.length;
  }

  const isDirty = () => S.savedJson === null || JSON.stringify(S.spec) !== S.savedJson;
  function updateSaveState() {
    document.title = `${S.spec.name || 'Untitled plane'} · OpenPlane`;
    const el = $('#save-state');
    if (S.saving) { el.textContent = 'Saving…'; return; }
    el.textContent = S.savedJson === null ? 'Not saved yet' : isDirty() ? 'Unsaved changes' : 'All changes saved';
  }

  // ------------------------------------------------------------ selection

  function setSelection(keys, active = keys[keys.length - 1] || null) {
    S.selected = [...new Set(keys.filter(Boolean))];
    S.active = active && S.selected.includes(active) ? active : S.selected[S.selected.length - 1] || null;
    selectionChanged();
  }

  function selectionChanged() {
    vp.setSelection(S.selected, S.active);
    renderOutline();
    $('#outliner .ol-row.active')?.scrollIntoView({ block: 'nearest' });
    renderInspector_();
    updateGizmo();
    renderShelf();
    updateStatus();
    updateViewName();
    updateEyePicture();
    if (S.view.measure) showMeasure();
  }

  /** Click on a part (object mode) or a row: replace, add (Shift) or toggle (Ctrl). */
  function select(key, { add = false, toggle = false } = {}) {
    if (S.paint) { S.paint.exit().then(() => { if (!S.destroyed) select(key, { add, toggle }); }); return; }
    if (inEdit() && key !== S.edit.key) exitEdit();
    if (!key || key === 'plane') { setSelection([], null); return; }
    // (Ctrl adds what isn't selected and takes out what is, as in Windows; taking out the active part hands over to another one.)
    if (S.selected.includes(key) && (toggle || (add && S.active === key))) {
      const rest = S.selected.filter(k => k !== key);
      setSelection(rest, S.active === key ? rest[rest.length - 1] ?? null : S.active);
    } else if (add || toggle) setSelection([...S.selected.filter(k => k !== key), key], key);
    else setSelection([key], key);
  }

  function selectAll() {
    if (inEdit()) { const el = buildElements(S.spec, S.edit.key); const all = allIds(el, S.edit.mode); S.edit.sel = S.edit.sel.size === all.length ? new Set() : new Set(all); editSelChanged(); return; }
    const keys = allKeys(S.spec).filter(k => !isHidden(k) && !isLocked(k) && !k.startsWith('reference:'));
    setSelection(S.selected.length === keys.length ? [] : keys);
  }
  function selectNone() { if (inEdit()) { S.edit.sel = new Set(); editSelChanged(); return; } setSelection([]); }
  function selectInvert() {
    if (inEdit()) { const el = buildElements(S.spec, S.edit.key); S.edit.sel = new Set(allIds(el, S.edit.mode).filter(id => !S.edit.sel.has(id))); editSelChanged(); return; }
    setSelection(allKeys(S.spec).filter(k => !isHidden(k) && !isLocked(k) && !k.startsWith('reference:') && !S.selected.includes(k)));
  }

  // ------------------------------------------------------------ outliner and properties

  function renderOutline() {
    renderOutliner($('#outliner'), {
      spec: S.spec, selected: new Set(S.selected.length ? S.selected : ['plane']), active: S.active || (S.selected.length ? null : 'plane'),
      hidden: new Set(S.spec.editor.hidden), locked: new Set(S.spec.editor.locked), editKey: S.edit?.key, fixedOpen: S.fixedOpen,
      setFixedOpen: v => { S.fixedOpen = v; },
      select: (key, mods) => select(key, mods),
      toggleHidden: key => toggleHidden(key),
      toggleLocked: key => toggleLocked(key),
      rename: (key, name) => change(s => { if (key === 'plane') s.name = name; else getItem(s, key).name = name; }, true, { outline: true, title: true }),
      rerender: () => renderOutline(),
      add: (section, x, y) => addMenu(x, y, section),
    });
  }

  function toggleHidden(key) {
    if (key.startsWith('reference:')) { change(s => { const r = getItem(s, key); r.visible = r.visible === false; }, true, { outline: true }); return; }
    change(s => { const h = s.editor.hidden; const i = h.indexOf(key); if (i >= 0) h.splice(i, 1); else h.push(key); }, true, { outline: true });
    if (isHidden(key)) setSelection(S.selected.filter(k => k !== key));
  }
  function toggleLocked(key) {
    if (key.startsWith('reference:')) { change(s => { const r = getItem(s, key); r.locked = !r.locked; }, true, { outline: true }); return; }
    change(s => { const l = s.editor.locked; const i = l.indexOf(key); if (i >= 0) l.splice(i, 1); else l.push(key); }, true, { outline: true });
  }
  function hideSelected() {
    const keys = S.selected.filter(k => k !== 'plane');
    change(s => {
      for (const k of keys) {
        if (k.startsWith('reference:')) getItem(s, k).visible = false;
        else if (!s.editor.hidden.includes(k)) s.editor.hidden.push(k);
      }
    }, true, { outline: true });
    setSelection([]);
    say(`Hid ${keys.length} part${keys.length === 1 ? '' : 's'}. Alt+H shows everything again.`);
  }
  function hideOthers() {
    const keep = new Set(S.selected);
    change(s => { s.editor.hidden = allKeys(s).filter(k => !keep.has(k) && !k.startsWith('reference:')); }, true, { outline: true });
  }
  function unhideAll() {
    const n = S.spec.editor.hidden.length;
    change(s => { s.editor.hidden = []; }, true, { outline: true });
    say(n ? `Showing ${n} hidden part${n === 1 ? '' : 's'} again.` : 'Nothing was hidden.');
  }

  let inspTimer = null, inspPressed = false, inspTyping = null, inspDue = false, inspKey = null;
  const TYPED_IN = 'input[type=number], input[type=text], textarea';
  function renderInspectorSoon() { clearTimeout(inspTimer); inspTimer = setTimeout(renderInspector_, 0); }
  /** What waited for the button to come up or the typing to end. */
  function inspectorFree() { if (inspDue && !inspPressed && !inspTyping) renderInspectorSoon(); }
  function renderInspector_() {
    if (S.destroyed) return;
    const host = $('#inspector'), shown = `${S.paint ? 'paint' : inEdit() ? S.edit.key : S.selected.join()}`;
    // The same part's boxes stay as they are while one is being clicked or typed in: a new box would lose what was typed so far.
    if (inspTyping && !inspTyping.isConnected) inspTyping = null;
    if ((inspPressed || inspTyping) && shown === inspKey) { inspDue = true; return; }
    const same = shown === inspKey;
    inspKey = shown; inspDue = false; inspTyping = null;
    const sc = host.parentElement;
    if (S.paint) { const at = sc.scrollTop; S.paint.panel(host); sc.scrollTop = at; return; }
    const focusables = () => [...host.querySelectorAll('input, select, textarea, button')];
    // The cursor goes back to the box or button it was on, never into another one: the next key is a command then (X deletes the part).
    const was = document.activeElement, idx = same && host.contains(was) ? focusables().indexOf(was) : -1;
    const scroll = sc.scrollTop;
    const key = inEdit() ? S.edit.key : S.selected.length === 1 ? S.selected[0] : S.selected.length ? null : 'plane';
    renderInspector(host, {
      spec: S.spec, key: key || 'plane', count: inEdit() ? 1 : S.selected.length, analysis: S.analysis, sourceMeshes: S.sourceMeshes, report: S.report,
      edit: inEdit() ? { ...S.edit, proportional: S.view.prop } : null,
      view: S.view, activeName: S.active && S.active !== 'plane' ? itemName(S.spec, S.active) : null,
      change, select: k => select(k), run: id => run(id), nowSpec: () => S.spec, flightNumbers: spec => withMeshSet(() => api.post('/api/flight', { spec, mesh_set: S.meshSet })), flyNow,
      actions: {
        recipeStep, plainShape, autoGear, resize: resizePlane, makeEditable, calibrate, placeDecal, putOnSkin, cockpitKit, cockpitPages, seatPilot, rearSeat, stockCockpit, stockCockpitToFit, placeInstrument, arrange, eyePicture: on => { if (on === undefined) return S.view.eye !== false; S.view.eye = on; updateEyePicture(); }, instrumentsSelected: () => S.selected.filter(k => k.startsWith('instrument:')).length, fitCanopy, canopyOpens, carry, newMunition, dropMunition,
        tryMotion, motionTry: driver => S.tries?.[driver], makePart, fitAgain, letGo, refreshModel: (id, other) => refreshModel(id, other), makeable: () => makeable().length,
        surface: (p, n, reach) => vp.skinNear(p, n, [...(S.spec.shapes || []).map(x => `shape:${x.id}`), ...(S.spec.fuselages || []).map(x => `fuselage:${x.id}`)], reach),
        bodyMid: () => { const b = (S.spec.fuselages || []).map(f => +f.position?.[1] || 0); return b.length ? b.reduce((a, v) => a + v, 0) / b.length : 0; }, section: applySection, shouldersNow, setShoulders, poseNow, setPose, copySection, copiedSection: () => copiedSection, blendSections: blendRings, straightBack, selectEngineParts, buildEngine, canLayFlat: () => C.layOn.enabled(), keepSection, mySections: () => (S.myParts || []).filter(p => p.section), ringsPicked: () => (S.edit ? ringsOfSelection().length : 0), endOf, shapeEnd,
        setSides: n => setSides(n),
        selectRing: i => { enterEditOn(key, 'ring'); S.edit.sel = new Set([i]); S.edit.active = i; editSelChanged(); },
        insertRingAfter: n => insertRingAfter(n), addEndRing: nose => addEndRing(nose),
        showAgain: () => renderInspectorSoon(), combinable: () => combinable(), keepCutters: on => { S.view.keepCutters = on; },
        selectSurface: i => { enterEditOn(key, 'face'); S.edit.sel = new Set([`s${i}`]); editSelChanged(); },
        showReport: () => modal(close => {
          const el = html(`<div style="display:contents"><h2>What changed in conversion</h2><div></div><div class="btn-row"><button type="button" class="btn primary">Close</button></div></div>`);
          el.children[1].replaceWith(reportGroups(S.report));
          el.querySelector('button').onclick = () => close();
          return el;
        }, { wide: true, label: 'Conversion report' }),
      },
    });
    sc.scrollTop = scroll;
    // (selected, as after a click: what is typed next takes the old number's place)
    const box = idx >= 0 ? focusables()[idx] : null;
    if (box && box.type === was.type && (box.type !== 'button' || box.textContent === was.textContent)) { box.focus(); if (box.matches('input[type=number], input[type=text]')) box.select(); }
  }

  // ------------------------------------------------------------ paint mode

  async function togglePaint() {
    if (S.modal || S.startingPaint) return;
    if (S.paint) { await S.paint.exit(); return; }
    if (inEdit()) exitEdit();
    cancelPending();
    commit();
    S.startingPaint = true;
    try {
      setSelection([]);
      hideGizmo();
      const { startPaint } = await import('../builder/paintmode.js');
      const mode = await startPaint({
        S, vp, change, say, render: () => { if (S.paint) renderInspector_(); },
        settle: () => { S.current = JSON.stringify(S.spec); updateSaveState(); },
        left: () => { S.paint = null; root.dataset.mode = 'object'; if (S.destroyed) return; renderHeader(); renderShelf(); renderInspector_(); updateGizmo(); updateStatus(); updateViewName(); },
      });
      if (!mode || S.destroyed) return;
      S.paint = mode;
      root.dataset.mode = 'paint';
      renderHeader(); renderShelf(); renderInspector_(); updateGizmo(); updateStatus(); updateViewName();
    } finally { S.startingPaint = false; }
  }
  // What still works while painting; anything else puts the brush away first.
  const whilePainting = id => (/^view/.test(id) && id !== 'viewCockpit') || ['paint', 'undo', 'redo', 'help', 'find', 'ortho', 'quad', 'frameAll', 'frameSel', 'xray', 'wire'].includes(id);

  /** The painted sheet lives in the page after a stroke; this hands the one the plane has to the app, before the plane or its draft is written. */
  async function keepPaint() {
    const names = [...new Set([S.spec.paint_sheet, S.spec.paint_relief, ...(S.spec.paint_layers || []).map(l => l.picture)].filter(Boolean))], gone = (S.lastSheets || []).filter(n => !names.includes(n));
    for (const name of names) {
      const p = vp.pictures.get(name);
      if (!p || p.stored) continue;
      const last = gone.shift();
      await api.upload(`/api/decals${last ? `?instead=${encodeURIComponent(last)}` : ''}`, p.file);
      p.stored = true;
      const old = last && vp.pictures.get(last);
      if (old) old.stored = false;
      (S.lastSheets ??= []).push(name);
      if (last) S.lastSheets = S.lastSheets.filter(n => n !== last);
    }
  }

  // ------------------------------------------------------------ edit mode

  function toggleEdit() {
    if (S.modal) return;
    if (inEdit()) { exitEdit(); return; }
    const key = S.active;
    if (!key || key === 'plane') { say('Select a fuselage, shape or wing first, then press Tab.'); return; }
    enterEditOn(key);
  }

  function enterEditOn(key, mode = null) {
    if (inEdit() && S.edit.key === key) { if (mode && S.edit.mode !== mode) setElemMode(mode); return; }
    const modes = editModes(S.spec, key);
    if (!modes) {
      if (isFixedMesh(key)) toast('This body keeps its exact shape from a converted plane. Make it editable to change its vertices.', { action: { label: 'Make editable', run: () => makeEditable() } });
      else say(`${KIND_LABEL[parseKey(key).kind]}s have no Edit mode: change them with the numbers on the right, or move, rotate and scale them.`);
      return;
    }
    if (isHidden(key)) toggleHidden(key);
    const kind = parseKey(key).kind;
    S.mode = 'edit';
    S.edit = { key, mode: mode || (modes.includes(S.lastElemMode[kind]) ? S.lastElemMode[kind] : modes[0]), sel: new Set(), active: null };
    S.selected = [key]; S.active = key;
    root.dataset.mode = 'edit';
    vp.setSelection(S.selected, S.active);
    vp.setEditKey(key);
    refreshEdit();
    renderHeader(); renderShelf(); renderOutline(); renderInspector_(); updateGizmo(); updateStatus(); updateViewName();
  }

  function exitEdit(rerender = true) {
    if (!S.edit) return;
    cancelPending();
    S.lastElemMode[parseKey(S.edit.key).kind] = S.edit.mode;
    S.mode = 'object'; S.edit = null;
    root.dataset.mode = 'object';
    vp.setEditKey(null);
    vp.setEditOverlay(null);
    vp.setPropCircle(null);
    if (!rerender) return;
    renderHeader(); renderShelf(); renderOutline(); renderInspector_(); updateGizmo(); updateStatus(); updateViewName();
  }

  function setElemMode(m) {
    if (!inEdit()) return;
    const modes = editModes(S.spec, S.edit.key) || [];
    if (!modes.includes(m)) return;
    const el = buildElements(S.spec, S.edit.key);
    S.edit.sel = convertSelection(el, S.edit.mode, m, S.edit.sel);
    S.edit.mode = m;
    S.edit.active = null;
    renderHeader();
    editSelChanged();
  }

  function refreshEdit() {
    if (!inEdit()) return;
    const el = buildElements(S.spec, S.edit.key);
    if (!el) { exitEdit(); return; }
    vp.setEditOverlay(overlayFor(el, S.edit.mode, S.edit.sel, S.edit.active));
  }

  function editSelChanged() {
    refreshEdit();
    renderInspector_();
    updateGizmo();
    renderShelf();
    updateStatus();
    updateViewName();
  }

  /** The edit element under the cursor, or null. Vertices hidden behind the surface are skipped unless X-ray is on. */
  function pickElement(x, y) {
    const el = buildElements(S.spec, S.edit.key);
    const mode = S.edit.mode;
    const vpr = vp.viewportAt(x, y);
    const cands = [];
    const camPos = vp.cameraPlanePos(x, y);
    const seeThrough = S.view.xray || S.view.wire;
    const occluded = (p, sx, sy) => {
      if (seeThrough) return false;
      const d = vec.len(vec.sub(p, camPos));
      return vp.surfaceDistance(sx, sy) < d - Math.max(0.03, d * 0.004);
    };
    if (mode === 'vert' || mode === 'ring' || mode === 'face') {
      for (const id of allIds(el, mode)) {
        const p = elementPoint(el, mode, id);
        const s = vp.projectIn(p, vpr);
        if (!s.visible) continue;
        const d = Math.hypot(s.cx - x, s.cy - y);
        if (d < (mode === 'vert' ? 14 : 20)) cands.push({ id, d, p, s });
      }
      if (mode === 'ring') {
        for (const r of el.rings) {
          if (r.point) continue;
          let best = Infinity;
          for (let k = 0; k < r.pts.length; k++) {
            const a = vp.projectIn(r.pts[k], vpr), b = vp.projectIn(r.pts[(k + 1) % r.pts.length], vpr);
            best = Math.min(best, segDist(x, y, a.cx, a.cy, b.cx, b.cy));
          }
          if (best < 8) cands.push({ id: r.id, d: best + 2, p: r.c, s: null });
        }
      }
    } else if (mode === 'edge') {
      for (const e of el.edges) {
        const a = vp.projectIn(el.verts.get(e.a).p, vpr), b = vp.projectIn(el.verts.get(e.b).p, vpr);
        if (!a.visible || !b.visible) continue;
        const d = segDist(x, y, a.cx, a.cy, b.cx, b.cy);
        if (d < 9) cands.push({ id: e.id, d, p: vec.lerp(el.verts.get(e.a).p, el.verts.get(e.b).p, 0.5), s: null });
      }
    }
    cands.sort((a, b) => a.d - b.d);
    for (const c of cands.slice(0, 6)) {
      if (!c.s) return c.id;
      if (!occluded(c.p, c.s.cx, c.s.cy)) return c.id;
    }
    // Rings: a click anywhere on the body picks the nearest ring along it.
    if (mode === 'ring') {
      const hit = vp.pickObject(x, y);
      if (hit && hit.key === S.edit.key) {
        const it = getItem(S.spec, S.edit.key);
        const l = fuselageTransform(it).fromPlane(hit.point);
        let best = null;
        it.rings.forEach((r, i) => { const d = Math.abs(l[2] - (+r.z || 0)); if (!best || d < best.d) best = { i, d }; });
        if (best) return best.i;
      }
    }
    return null;
  }

  // ------------------------------------------------------------ pointer

  function pointerDown(e) {
    if (S.modal) {
      if (e.button === 0) { S.modal.again = e.shiftKey; S.modal.confirm(); }
      else if (e.button === 2) S.modal.cancel();
      return true;
    }
    if (S.pending && e.button === 0) { pendingClick(e); return true; }
    if (S.pending?.type === 'pipe' && e.button === 2) { finishPipe(); return true; }
    if (S.pending && e.button === 2) { cancelPending(); $('#xf-readout').hidden = true; return true; }
    if (menuOpen()) closeMenu();
    return false;
  }

  function leftDown(e) {
    const hit = inEdit() ? null : vp.pickObject(e.clientX, e.clientY);
    const elemHit = inEdit() ? pickElement(e.clientX, e.clientY) : null;
    S.press = { x: e.clientX, y: e.clientY, shift: e.shiftKey, ctrl: e.ctrlKey, hit, elemHit, box: S.boxMode, moved: false };
    S.boxMode = false;
  }

  function pointerMove(e) {
    if (S.modal) { S.modal.move(e); if (S.view.prop && inEdit()) showPropCircle(); return; }
    if (S.pending) { pendingHover(e); return; }
    const p = S.press;
    if (!p || e.buttons !== 1) return;
    const d = Math.hypot(e.clientX - p.x, e.clientY - p.y);
    if (!p.moved && d < 5) return;
    if (!p.moved) {
      p.moved = true;
      // Drag on a part (or on an element) moves it; drag on empty space draws a box.
      if (!p.box && !inEdit() && p.hit && !p.shift && !p.ctrl) {
        if (!S.selected.includes(p.hit.key)) setSelection([p.hit.key]);
        S.press = null;
        startTransform('translate', { x: p.x, y: p.y });
        S.modal?.move(e);
        if (S.modal) S.modal.releaseConfirms = true;
        return;
      }
      if (!p.box && inEdit() && p.elemHit != null && !p.shift && !p.ctrl) {
        if (!S.edit.sel.has(p.elemHit)) { S.edit.sel = new Set([p.elemHit]); S.edit.active = p.elemHit; editSelChanged(); }
        S.press = null;
        startTransform('translate', { x: p.x, y: p.y });
        S.modal?.move(e);
        if (S.modal) S.modal.releaseConfirms = true;
        return;
      }
      p.boxEl = html('<div class="box-select"></div>');
      vpWrap.append(p.boxEl);
    }
    if (p.boxEl) {
      const r = vpWrap.getBoundingClientRect();
      const x0 = Math.min(p.x, e.clientX), x1 = Math.max(p.x, e.clientX), y0 = Math.min(p.y, e.clientY), y1 = Math.max(p.y, e.clientY);
      Object.assign(p.boxEl.style, { left: `${x0 - r.left}px`, top: `${y0 - r.top}px`, width: `${x1 - x0}px`, height: `${y1 - y0}px` });
    }
  }

  function pointerUp(e) {
    // A drag-to-move ends when the button comes up.
    if (S.modal?.releaseConfirms) { S.modal.confirm(); return; }
    const p = S.press;
    S.press = null;
    if (!p) return;
    if (p.boxEl) {
      p.boxEl.remove();
      const rect = { x0: Math.min(p.x, e.clientX), x1: Math.max(p.x, e.clientX), y0: Math.min(p.y, e.clientY), y1: Math.max(p.y, e.clientY) };
      boxSelect(rect, p.shift, p.ctrl, vp.viewportAt(p.x, p.y));
      return;
    }
    if (p.moved) return;
    if (inEdit()) {
      const id = p.elemHit;
      if (id == null) { if (!p.shift && !p.ctrl) { S.edit.sel = new Set(); S.edit.active = null; editSelChanged(); } return; }
      const sel = new Set(p.shift || p.ctrl ? S.edit.sel : []);
      if ((p.shift || p.ctrl) && sel.has(id) && (p.ctrl || S.edit.active === id)) sel.delete(id); else sel.add(id);
      S.edit.sel = sel; S.edit.active = sel.has(id) ? id : null;
      editSelChanged();
      return;
    }
    if (p.hit) { select(p.hit.key, { add: p.shift, toggle: p.ctrl }); return; }
    const ref = vp.pickReference(e.clientX, e.clientY);
    if (ref && !ref.locked) { select(keyOf('reference', ref.id), { add: p.shift, toggle: p.ctrl }); return; }
    if (!p.shift && !p.ctrl) select('plane');
  }

  function boxSelect(rect, add, remove, vpr) {
    if (inEdit()) {
      const el = buildElements(S.spec, S.edit.key);
      const ids = allIds(el, S.edit.mode).filter(id => {
        const s = vp.projectIn(elementPoint(el, S.edit.mode, id), vpr);
        return s.visible && s.cx >= rect.x0 && s.cx <= rect.x1 && s.cy >= rect.y0 && s.cy <= rect.y1;
      });
      const sel = new Set(add || remove ? S.edit.sel : []);
      ids.forEach(id => (remove ? sel.delete(id) : sel.add(id)));
      S.edit.sel = sel;
      editSelChanged();
      return;
    }
    const keys = vp.objectsInRect(rect, vpr);
    if (remove) setSelection(S.selected.filter(k => !keys.includes(k)));
    else setSelection(add ? [...S.selected, ...keys] : keys);
  }

  // ------------------------------------------------------------ transforms

  /** Everything a transform needs: targets, pivot, and how to apply an op from the snapshot. */
  function transformTargets() {
    if (inEdit()) {
      const key = S.edit.key;
      const orig = JSON.parse(JSON.stringify(getItem(S.spec, key)));
      const el = buildElements(S.spec, key);
      const kind = parseKey(key).kind;
      // Wing strips slide along the span (G) or change their chord (S) instead.
      if (kind === 'wing' && S.edit.mode === 'face') return S.edit.sel.size ? { strip: true, key, orig } : null;
      const vsel = selectedVerts(el, S.edit.mode, S.edit.sel);
      if (!vsel.size) return null;
      const pts = [...vsel].map(id => el.verts.get(id).p);
      const pivot = vec.mul(pts.reduce(vec.add, [0, 0, 0]), 1 / pts.length);
      const T = kind === 'fuselage' ? fuselageTransform(orig) : kind === 'shape' ? shapeTransform(orig) : null;
      const mirror = S.view.mirrorX && !!T && !editPipe();
      const partners = new Map();
      if (mirror) for (const id of vsel) { const p = mirrorPartner(el, orig, id); if (p != null && !vsel.has(p)) partners.set(p, id); }
      const onCentre = new Set();
      if (mirror) for (const id of vsel) { const l = T.fromPlane(el.verts.get(id).p); if (Math.abs(l[0]) < 1e-4) onCentre.add(id); }
      // Proportional editing: weights for the other vertices of this part.
      const weights = new Map();
      if (S.view.prop) {
        const R = S.view.propRadius;
        for (const [id, v] of el.verts) {
          if (vsel.has(id) || partners.has(id) || v.strip != null) continue;
          let dmin = Infinity;
          for (const p of pts) dmin = Math.min(dmin, vec.len(vec.sub(v.p, p)));
          if (dmin < R) { const t = dmin / R; weights.set(id, 1 - t * t * (3 - 2 * t)); }
        }
      }
      const ringSel = S.edit.mode === 'ring' ? [...S.edit.sel] : [];
      return {
        edit: true, key, orig, pivot,
        apply(op) {
          const moved = new Map();
          for (const id of vsel) {
            let np = xfPoint(el.verts.get(id).p, op);
            if (onCentre.has(id)) { const l = T.fromPlane(np); l[0] = 0; np = T.toPlane(l); }
            moved.set(id, np);
          }
          for (const [p, src] of partners) { const l = T.fromPlane(moved.get(src)); l[0] = -l[0]; moved.set(p, T.toPlane(l)); }
          for (const [id, w] of weights) { const p = el.verts.get(id).p; moved.set(id, vec.add(p, vec.mul(vec.sub(xfPoint(p, op), p), w))); }
          const ringOps = new Map();
          for (const i of ringSel) { const r = el.rings.find(x => x.id === i); if (r) ringOps.set(i, { type: op.type, s: op.s, center: xfPoint(r.c, op) }); }
          writeVerts(S.spec, key, orig, el, moved, { ringOps });
          return null;
        },
      };
    }
    const chosen = movable(), keys = withModels(S.spec, chosen), ways = waysToMove(S.spec, keys);      // a wing takes its model along, and the other way round
    if (!keys.length) return null;
    const put = (k, was) => { const it = getItem(S.spec, k); for (const f of Object.keys(it)) delete it[f]; return Object.assign(it, JSON.parse(JSON.stringify(was))); };
    const pivot = chosen.length === 1 ? originOf(S.spec, chosen[0], S.sourceMeshes) : medianOf(S.spec, chosen, S.sourceMeshes);
    const snap = new Map(keys.map(k => [k, JSON.parse(JSON.stringify(getItem(S.spec, k)))]));
    return {
      keys, pivot,
      mirror(on) { for (const k of keys) { snap.get(k).mirror = on; getItem(S.spec, k).mirror = on; } },
      apply(op) {
        let note = null;
        if (op.type === 'snap' || this.turned) for (const k of keys) put(k, snap.get(k));   // a turn from the last mouse move doesn't stay
        this.turned = op.type === 'snap';
        if (this.turned) {
          for (const k of keys) {
            const ctx = { sourceMeshes: S.sourceMeshes, multi: true };
            applyToPart(S.spec, k, snap.get(k), ways.of(k)({ type: 'rotate', q: op.q, pivot: op.pivot }), ctx);
            applyToPart(S.spec, k, JSON.parse(JSON.stringify(getItem(S.spec, k))), ways.of(k)({ type: 'translate', d: op.d, pivot: op.pivot }), ctx);
          }
          return null;
        }
        for (const k of keys) note = applyToPart(S.spec, k, snap.get(k), ways.of(k)({ ...op, pivot: op.pivot || pivot }), { sourceMeshes: S.sourceMeshes, multi: keys.length > 1 }) || note;
        return ways.middle ? 'Its model is one piece across both sides, so it only goes up, down, forward and back, and turns nose up or down.' : note;
      },
    };
  }

  /** What this move can snap to. `always`: from the start, without the magnet ("Put on the skin"). */
  function snapFor(t, always) {
    const lead = t.keys?.includes(S.active) ? S.active : t.keys?.[0];
    const foot = lead ? footOf(S.spec, lead, S.sourceMeshes) : { at: t.pivot, up: null };
    if (!foot?.at) return null;
    const sn = new Snapper(vp, S.spec, t.keys || [t.key], foot, { sourceMeshes: S.sourceMeshes, seeThrough: S.view.xray || S.view.wire });
    sn.turn = S.view.snapTurn;
    return {
      always, to: () => (always ? 'skin' : S.view.snapTo), move: (to, x, y) => sn.move(to, x, y), name: k => esc(k ? itemName(S.spec, k) : 'the plane'),
      turn: () => { sn.turn = S.view.snapTurn = !S.view.snapTurn; say(sn.turn ? 'The part turns to match the skin.' : 'The part keeps its own direction.', 2500); },
    };
  }

  /** A small ring where the part will sit, flat on the skin. */
  function showSnap(on) {
    if (!on) { vp.setPreviewLine(null); return; }
    const p = on.point, n = on.normal || vec.norm(vec.sub(vp.cameraPlanePos(mouse.x, mouse.y), p));
    const a = vec.norm(Math.abs(n[1]) < 0.9 ? [n[2], 0, -n[0]] : [0, -n[2], n[1]]), b = [n[1] * a[2] - n[2] * a[1], n[2] * a[0] - n[0] * a[2], n[0] * a[1] - n[1] * a[0]];
    const r = 0.012 * vec.len(vec.sub(vp.cameraPlanePos(mouse.x, mouse.y), p)), pts = [];
    for (let i = 0; i < 28; i++) { const t = i / 28 * 2 * Math.PI; pts.push(vec.add(p, vec.add(vec.mul(a, r * Math.cos(t)), vec.mul(b, r * Math.sin(t))))); }
    vp.setPreviewLine(pts, true);
  }

  /** The selected part follows the mouse over the plane, standing on its skin, until a click leaves it there. */
  function putOnSkin() {
    const keys = movable();
    if (inEdit() || !keys.length) { say('Select a part first.'); return; }
    startTransform('translate', { label: 'Put on the skin', onSkin: true });
    say('Move the mouse over the plane; click to leave it there. T: turn to match or not. Esc puts it back.', 7000);
  }

  /** The selected parts go straight onto the skin next to them and turn to lie on it. */
  function layFlat() {
    const keys = movable().filter(k => canLie(S.spec, k));
    if (inEdit() || !keys.length) { say('Select details that stand on the plane first.'); return; }
    let r;
    change(s => { r = layOn(vp, s, keys, S.sourceMeshes); });
    const n = (c, what) => (c ? `${c} ${what}` : '');
    say([n(r.moved, `part${r.moved === 1 ? '' : 's'} laid on the skin.`), n(r.still, r.moved ? 'lay right already.' : `${r.still === 1 ? 'part lies' : 'parts lie'} right already.`), n(r.lost, `${r.lost === 1 ? 'has' : 'have'} no skin near.`)].filter(Boolean).join(' '), 6000);
  }

  // ---- details stay on the skin when the plane under them changes shape: the app notices and offers to take them along
  let seats = null, seatsOn = '', closeSeats = null, offered = null;
  const skinSig = () => JSON.stringify([S.spec.fuselages, S.spec.wings]);
  let guide = null;             // builder/guide.js, while it runs
  const seatsSoon = debounce(() => {
    if (S.destroyed || S.modal || S.pending || guide) return;
    const sig = skinSig();
    const settle = () => { closeSeats?.(); closeSeats = offered = null; seats = standing(vp, S.spec, S.sourceMeshes); seatsOn = sig; };
    // The skin is as it was: take down how the parts stand (the player may have moved some). An offer nobody took is an answer too.
    if (!seats || (sig === seatsOn && !offered)) { settle(); return; }
    if (offered?.sig === sig) { if (Date.now() > offered.until) settle(); return; }
    const off = adrift(vp, S.spec, seats, S.sourceMeshes);
    if (!off.length) { settle(); return; }
    closeSeats?.(); offered = { sig, until: Date.now() + 20000 };
    const many = off.length > 1;
    closeSeats = toast(`${many ? `${off.length} ${off.some(o => o.d) ? 'parts' : 'details'} no longer sit` : `"${itemName(S.spec, off[0].key)}" no longer sits`} ${off.every(o => o.d) ? `where ${many ? 'they were' : 'it was'} on the wing` : 'on the skin'}.`, { timeout: 20000,
      action: { label: many ? 'Take them along' : 'Take it along', run: () => {
        closeSeats = offered = null;
        let n = 0;
        change(s => { n = follow(s, adrift(vp, s, seats, S.sourceMeshes), S.sourceMeshes); });
        seats = null; seatsSoon();
        say(`${n} part${n === 1 ? ' is' : 's are'} back in place.`);
      } } });
  }, 700);

  /** The engine and what sits on its line, so they can be moved as one. */
  /** The engine builder over the plane; what it gives back goes into this engine as one step to undo. */
  async function buildEngine(id, as = null, from = null) {
    const e = (S.spec.engines || []).find(x => x.id === id); if (!e) return;
    const kind = as || (isPropEngine(e) ? 'prop' : e.variant === 'ramjet' ? 'ram' : e.variant === 'rocket' ? 'rocket' : 'jet');
    if (kind === 'ram' || kind === 'rocket') return buildFastEngine(e, kind, from);
    if (kind !== 'jet') return buildPropEngine(e, as, from);
    const f = S.analysis?.flight, jets = (S.spec.engines || []).filter(x => !isPropEngine(x) && x.type !== 'shaft'), wet = (+e.afterburner_kn || 0) > (+e.thrust_kn || 0) || (e.sizing === 'designed' && e.afterburner);
    const { openEngineBuilder } = await import('../engine/workspace.js');
    const got = await openEngineBuilder({
      design: from ? from.design : e.design || null, ask: from ? from.ask : e.design_ask || null, name: from?.name || e.name || 'Engine', kept: from?.id ? { id: from.id, name: from.name } : null,
      // (an engine is about a fifth wider than its fan)
      start: { use: wet ? 'fighter' : 'trainer', afterburner: wet, fan_m: Math.max(0.2, Math.min(1.3, Math.round((Math.max(0.1, +e.diameter_m || 0.9) / 1.219) ** (1 / 0.872) * 100) / 100)) },
      plane: f?.gross_mass_kg > 0 ? { massKg: f.gross_mass_kg, fuelKg: f.fuel_mass_kg || 0, count: jets.reduce((n, x) => n + (hasTwin(x.position, x.mirror) ? 2 : 1), 0) } : null,
      // What its intakes let in, for this engine: what the others want comes off first. Unknown for an engine out in the open.
      air: S.analysis?.intakes?.by_engine?.[id] > 0 ? { count: hasTwin(e.position, e.mirror) ? 2 : 1, letsIn: S.analysis.intakes.lets_in_kg_s, others: Object.entries(S.analysis.intakes.by_engine).reduce((n, [k, v]) => n + (k === id ? 0 : v), 0) } : null,
    });
    if (!got) return; if (got.other) return buildEngine(id, got.other, got.engine);
    change(s => {
      if (got.widen > 1) widenIntakes(s, got.widen);
      const it = (s.engines || []).find(x => x.id === id); if (!it) return;
      const moved = it.design?.nozzle === 'moving', n = got.numbers;
      it.design = got.design; if (got.ask) it.design_ask = got.ask; else delete it.design_ask; otherEngine(it, 'jet');
      it.name = got.name; it.type = 'jet'; it.source_type = null; it.variant = got.made.fan_stages ? 'turbofan' : 'turbojet'; it.sizing = 'thrust'; it.estimated = false;
      it.thrust_kn = n.thrust_kn; it.afterburner_kn = n.afterburner_kn; it.diameter_m = n.width_m;
      if (got.design.nozzle === 'moving') it.vectoring_deg = it.vectoring_deg > 0 ? it.vectoring_deg : 15; else if (moved) { it.vectoring_deg = 0; delete it.vectoring_yaw; }
    }, true, { outline: true });
    toast(`"${got.name}" is in your plane.`, { kind: 'good' });
  }

  /** An engine is made from one thing: what other kinds were made from goes. */
  function otherEngine(it, keep) {
    for (const [k, keys] of Object.entries({ jet: ['design', 'design_ask'], prop: ['prop_design', 'prop_ask'], ram: ['ram_design', 'ram_ask'], rocket: ['rocket_design', 'rocket_ask'] })) if (k !== keep) for (const x of keys) delete it[x];
  }

  /** The same for a ramjet or a rocket. */
  async function buildFastEngine(e, kind, from = null) {
    const f = S.analysis?.flight, id = e.id, D = `${kind}_design`, A = `${kind}_ask`, variant = kind === 'ram' ? 'ramjet' : 'rocket', same = e.variant === variant, all = (S.spec.engines || []).filter(x => x.variant === variant || x.id === id);
    const { openFastBuilder } = await import('../engine/fast.js');
    const got = await openFastBuilder({
      kind, design: from ? from[D] : same ? e[D] || null : null, ask: from ? from[A] || null : same ? e[A] || null : null, name: from?.name || e.name || 'Engine', kept: from?.id ? { id: from.id, name: from.name } : null, thrust: same ? +e.thrust_kn || 0 : 0,
      plane: f?.gross_mass_kg > 0 ? { massKg: f.gross_mass_kg, fuelKg: f.fuel_mass_kg || 0, count: all.reduce((n, x) => n + (hasTwin(x.position, x.mirror) ? 2 : 1), 0) } : null,
    });
    if (!got) return; if (got.other) return buildEngine(id, got.other, got.engine);
    change(s => {
      const it = (s.engines || []).find(x => x.id === id); if (!it) return; const n = got.numbers;
      it[D] = got.design; if (got.ask) it[A] = got.ask; else delete it[A]; otherEngine(it, kind);
      it.name = got.name; it.type = 'jet'; it.source_type = null; it.variant = variant; it.sizing = 'thrust'; it.estimated = false; it.afterburner = false; it.afterburner_kn = 0; delete it.vectoring_deg; delete it.vectoring_yaw; delete it.hover;
      it.thrust_kn = n.thrust_kn; it.diameter_m = n.width_m;
    }, true, { outline: true });
    toast(`"${got.name}" is in your plane.`, { kind: 'good' });
  }

  /** The same for an engine with a propeller. */
  async function buildPropEngine(e, as, from = null) {
    const f = S.analysis?.flight, props = (S.spec.engines || []).filter(isPropEngine), id = e.id, same = isPropEngine(e) && (!as || as === (e.prop_design?.kind || e.variant));
    const { openPropBuilder } = await import('../engine/props.js');
    const got = await openPropBuilder({
      design: from ? from.prop_design : same ? e.prop_design || null : null, ask: from ? from.prop_ask : same ? e.prop_ask || null : null, name: from?.name || e.name || 'Engine', kept: from?.id ? { id: from.id, name: from.name } : null, kind: as || (['turboprop', 'electric'].includes(e.variant) ? e.variant : 'piston'), power: isPropEngine(e) ? +e.power_kw || 0 : 0,
      plane: f?.gross_mass_kg > 0 ? { massKg: f.gross_mass_kg, fuelKg: f.fuel_mass_kg || 0, count: Math.max(1, props.reduce((n, x) => n + (hasTwin(x.position, x.mirror) ? 2 : 1), 0)) } : null,
    });
    if (!got) return; if (got.other) return buildEngine(id, got.other, got.engine);
    change(s => {
      const it = (s.engines || []).find(x => x.id === id); if (!it) return; const n = got.numbers;
      it.prop_design = got.design; if (got.ask) it.prop_ask = got.ask; else delete it.prop_ask; otherEngine(it, 'prop');
      it.name = got.name; it.type = 'prop'; it.source_type = null; it.variant = got.design.kind; it.sizing = 'thrust'; it.estimated = false; it.afterburner_kn = 0; delete it.vectoring_deg; delete it.vectoring_yaw;
      it.power_kw = n.power_kw; it.thrust_kn = n.thrust_kn; it.prop_diameter_m = got.design.prop_m; it.diameter_m = n.width_m;
    }, true, { outline: true });
    toast(`"${got.name}" is in your plane.`, { kind: 'good' });
  }

  function selectEngineParts() {
    const key = S.active, more = key?.startsWith('engine:') ? partsOfEngine(S.spec, key) : [];
    if (!more.length) { say('Nothing else sits on this engine\'s line.'); return; }
    setSelection([key, ...more], key);
    say(`Selected with it: ${namesOf(S.spec, more)}. Move them together with G.`, 7000);
  }

  /** New parts follow the mouse over the skin until a click leaves them there; Esc takes them away again. put(spec) adds them and returns their keys, the leading one first. */
  function placeNew(put, name) {
    exitEdit();
    let keys;
    const before = JSON.stringify(S.spec), sel = [...S.selected];
    change(s => { keys = put(s); }, false, { outline: true });
    if (!keys.length) return;
    setSelection(keys, keys[0]);
    startTransform('translate', { label: name, onSkin: true, placing: true, after: (cancelled, again) => { if (again) { takeAnother(keys, name); return; } if (cancelled) { S.spec = JSON.parse(before); changed(false, { outline: true }); setSelection(sel.filter(k => getItem(S.spec, k))); } } });
    say(`Move the mouse over the plane; click to leave "${name}" there. Shift+click: leave it and take another. M: on both sides. T: turn to match or not. Esc: take it away.`, 10000);
  }

  /** The next one of the parts just set down: turned, sized and mirrored as those are. */
  function takeAnother(keys, name) {
    const last = keys.map(k => [k, getItem(S.spec, k)?.name]);
    placeNew(s => last.map(([k, called]) => { const d = duplicatePart(s, k); return d && addPart(s, d.kind, { ...d.item, name: called }); }).filter(Boolean), name);
  }

  // ---- "My parts": parts kept to use in other planes
  async function loadMyParts() { try { S.myParts = (await api.get('/api/parts')).parts; } catch { S.myParts ||= []; } }

  const keepable = () => (inEdit() ? [] : withModels(S.spec, movable()).filter(k => { const it = getItem(S.spec, k); return !/^(cockpit|decal|reference):/.test(k) && it && !(k.startsWith('fuselage:') && it.kind === 'mesh'); }));

  async function keepPart() {
    const keys = keepable();
    if (!keys.length) { say('Select the parts to keep first. A cockpit, decals and reference pictures stay with their plane.', 6000); return; }
    const lead = keys.includes(S.active) ? S.active : keys[0];
    const name = await promptDialog({ title: keys.length > 1 ? `Keep these ${keys.length} parts` : 'Keep this part', label: 'Name', value: itemName(S.spec, lead), confirm: 'Keep it', body: 'You find it in every plane under Add, My parts.' });
    if (!name) return;
    const spec = { format: S.spec.format, materials: [] };
    for (const k of [lead, ...keys.filter(k => k !== lead)]) {
      const it = JSON.parse(JSON.stringify(getItem(S.spec, k)));
      delete it.paint_area;                        // its place on this plane's paint sheet
      for (const id of [it.material_id, it.frame_material_id]) {
        const m = id && materialById(S.spec, id);
        if (m && !spec.materials.some(x => x.id === m.id)) spec.materials.push(m);
      }
      (spec[LISTS[parseKey(k).kind]] ||= []).push(it);
    }
    try { const r = await api.post('/api/parts', { name, spec, lead }); await loadMyParts(); say(`Kept "${r.part.name}". It is under Add, My parts, in every plane.`, 6000); } catch (e) { showError(e); }
  }

  async function useMyPart(p) {
    try {
      const { spec, lead } = (await api.get(`/api/parts/${p.id}`)).part;
      placeNew(s => {
        const ids = new Map((spec.materials || []).map(m => [m.id, materialLike(s, m)])), keys = [], now = new Map(), copies = [];
        for (const [kind, list] of Object.entries(LISTS)) for (const it of spec[list] || []) {
          const copy = JSON.parse(JSON.stringify(it));
          copy.id = newId(kind);
          now.set(it.id, copy.id); copies.push(copy);
          for (const m of ['material_id', 'frame_material_id']) if (copy[m]) copy[m] = ids.get(copy[m]) || null;
          const key = addPart(s, kind, copy);
          if (keyOf(kind, it.id) === lead) keys.unshift(key); else keys.push(key);
        }
        relink(copies, now);
        return keys;
      }, p.name);
    } catch (e) { showError(e); }
  }

  async function removeMyPart(p) {
    if (!(await confirmDialog({ title: `Remove "${esc(p.name)}" from My parts?`, body: 'Planes that already have it keep it.', confirm: 'Remove', danger: true }))) return;
    try { await api.del(`/api/parts/${p.id}`); await loadMyParts(); say(`Removed "${p.name}" from My parts.`); } catch (e) { showError(e); }
  }

  /** A kept part as a small file, to send to a friend. */
  async function savePartFile(p) {
    try {
      const { name, lead, spec, section } = (await api.get(`/api/parts/${p.id}`)).part, a = document.createElement('a');
      a.href = URL.createObjectURL(new Blob([JSON.stringify(section ? { openplane_part: 1, name, section } : { openplane_part: 1, name, lead, spec })], { type: 'application/json' }));
      a.download = `${name.replace(/[^\w -]+/g, '').trim() || 'part'}${PART_FILE}`;
      a.click(); setTimeout(() => URL.revokeObjectURL(a.href), 30000);
      say(`Saved "${name}" as a file. A friend adds it under Add, My parts, From a file.`, 7000);
    } catch (e) { showError(e, "Couldn't save the part:"); }
  }

  async function partFromFile() {
    const f = await pickFile('.json,application/json');
    if (!f) return;
    let part = null;
    try { if (f.size < 60e6) part = JSON.parse(await f.text()); } catch { /* not a part */ }
    if (!part?.openplane_part || !(part.spec || part.section)) { showError(new Error(`"${f.name}" isn't an OpenPlane part. Whole planes (.oplane) are added on My planes.`)); return; }
    try { const r = await api.post('/api/parts', { name: part.name || f.name.replace(/\..*$/, ''), spec: part.spec, lead: part.lead, section: part.section }); await loadMyParts(); renderInspectorSoon(); say(part.section ? `Added the cross-section "${r.part.name}". You find it when you edit a body's rings.` : `Added "${r.part.name}" to My parts.`, 5000); } catch (e) { showError(e); }
  }

  function startTransform(type, { x = null, y = null, axis = null, label = null, after = null, onSkin = false, placing = false } = {}) {
    if (S.modal) return;
    closeMenu();
    const t = transformTargets();
    if (!t) { say(inEdit() ? `Select some ${PLURAL_OF(S.edit.mode)} first.` : 'Select something first.'); return; }
    if (t.strip) { stripTransform(type, t, x, y); return; }
    let snapJson = JSON.stringify(S.spec);
    const pos = x != null ? { x, y } : lastMouse();
    // A window only makes sense on the skin, so it slides over it from the start (Ctrl moves it freely).
    if (type === 'translate' && !axis && t.keys?.length && t.keys.every(k => k.startsWith('opening:'))) onSkin = true;
    hideGizmo();
    S.modal = new Modal({
      vp, type, pivot: t.pivot, x: pos.x, y: pos.y, axis, label, snap: S.view.snap,
      readout: $('#xf-readout'), onto: type === 'translate' ? snapFor(t, onSkin) : null,
      restore: () => { S.spec = JSON.parse(snapJson); },
      apply: (op, on) => { const n = t.apply(op); changed(false, { inspector: false }); if (type === 'translate') showSnap(on); return n; },
      done: (ok, note) => {
        const again = !!(placing && ok && S.modal?.again);
        S.modal = null;
        vp.setPropCircle(null);
        if (type === 'translate') vp.setPreviewLine(null);
        if (onSkin) say('', 1);                    // the how-to line has done its job
        if (ok) { changed(true); if (note) say(note, 6000); after?.(false, again); }
        else { S.spec = JSON.parse(snapJson); changed(false); after?.(true); }
        updateStatus();
        if (!S.modal) updateGizmo();
      },
    });
    // M while placing: the part goes on both sides of the plane, or on this one only.
    if (placing) S.modal.bothSides = () => {
      const was = JSON.parse(snapJson), on = !getItem(S.spec, t.keys[0])?.mirror;
      for (const k of t.keys) getItem(was, k).mirror = on;
      t.mirror(on);
      snapJson = JSON.stringify(was);
      changed(false, { inspector: false });
      say(on ? 'On both sides.' : 'On this side only.');
    };
    if (S.view.prop && inEdit()) showPropCircle();
    updateStatus();
  }

  /** A one-number drag (sweep, dihedral, twist, strip slides). */
  function paramDrag({ label, unit, value, perPx, min, max, step, set, x = null, y = null }) {
    if (S.modal) return;
    const snapJson = JSON.stringify(S.spec);
    const pos = x != null ? { x, y } : lastMouse();
    hideGizmo();
    S.modal = new Modal({
      vp, type: 'param', x: pos.x, y: pos.y, param: { label, unit, value, perPx, min, max, step }, snap: S.view.snap,
      readout: $('#xf-readout'),
      restore: () => { S.spec = JSON.parse(snapJson); },
      apply: op => { set(S.spec, op.value); changed(false, { inspector: false }); return null; },
      done: ok => { S.modal = null; if (ok) changed(true); else { S.spec = JSON.parse(snapJson); changed(false); } updateStatus(); updateGizmo(); },
    });
    updateStatus();
  }

  function wingParam(field, label, unit, perPx, min, max) {
    const w = getItem(S.spec, S.edit.key);
    paramDrag({ label, unit, value: +w[field] || 0, perPx, min, max, step: 0.5, set: (spec, v) => { getItem(spec, S.edit.key)[field] = Math.round(v * 100) / 100; } });
  }

  function stripTransform(type, t, x, y) {
    const i = +String([...S.edit.sel][0]).replace(/^s/, '');
    const w = getItem(S.spec, t.key);
    const s = w.surfaces?.[i];
    if (!s) return;
    if (type === 'scale') {
      paramDrag({ label: 'Surface chord', unit: '%', value: +s.chord_pct, perPx: 0.2, min: 5, max: 60, step: 1, x, y, set: (spec, v) => { getItem(spec, t.key).surfaces[i].chord_pct = Math.round(v); } });
    } else if (type === 'translate') {
      const from = +s.from_pct, to = +s.to_pct;
      paramDrag({
        label: 'Slide along the span', unit: '%', value: 0, perPx: 0.25, min: -Math.min(from, to), max: 100 - Math.max(from, to), step: 1, x, y,
        set: (spec, v) => { const q = getItem(spec, t.key).surfaces[i]; q.from_pct = Math.round(from + v); q.to_pct = Math.round(to + v); },
      });
    } else say('Strips slide (G) and change their chord (S).');
  }

  let mouse = { x: 0, y: 0 };
  vpWrap.addEventListener('pointermove', e => { mouse = { x: e.clientX, y: e.clientY }; }, true);
  const lastMouse = () => {
    const r = vpWrap.getBoundingClientRect();
    return mouse.x >= r.left && mouse.x <= r.right && mouse.y >= r.top && mouse.y <= r.bottom ? mouse : { x: r.left + r.width / 2, y: r.top + r.height / 2 + 60 };
  };

  function showPropCircle() { if (S.modal?.pivot) vp.setPropCircle(S.modal.pivot, S.view.propRadius); }

  // The gizmo (Move / Rotate / Scale tools) runs the same transforms.
  function updateGizmo() {
    if (S.gizmoSession) return;
    if (S.paint) { vp.setGizmo(null); return; }
    const mode = { move: 'translate', rotate: 'rotate', scale: 'scale' }[S.tool];
    if (!mode || S.modal || S.pending) { vp.setGizmo(null); return; }
    let at = null;
    if (inEdit()) {
      if (editKind() === 'wing' && S.edit.mode === 'face') { vp.setGizmo(null); return; }
      const el = buildElements(S.spec, S.edit.key);
      const vs = [...selectedVerts(el, S.edit.mode, S.edit.sel)].map(id => el.verts.get(id).p);
      if (vs.length) at = vec.mul(vs.reduce(vec.add, [0, 0, 0]), 1 / vs.length);
    } else {
      const keys = movable();
      if (keys.length) at = keys.length === 1 ? originOf(S.spec, keys[0], S.sourceMeshes) : medianOf(S.spec, keys, S.sourceMeshes);
    }
    vp.setGizmoSnap(S.view.snap && S.view.snapTo === 'grid');
    vp.setGizmo(at ? mode : null, at);
  }
  function hideGizmo() { vp.setGizmo(null); }

  function gizmoStart() {
    const t = transformTargets();
    if (!t || t.strip) return;
    S.gizmoSession = { t, snap: JSON.stringify(S.spec) };
  }
  function gizmoChange(op) {
    const g = S.gizmoSession;
    if (!g) return;
    const n = g.t.apply({ ...op, pivot: g.t.pivot });   // absolute from the snapshot taken when the drag began
    g.note = n || g.note;
    changed(false, { inspector: false });
  }
  function gizmoEnd() {
    const g = S.gizmoSession;
    S.gizmoSession = null;
    if (!g) return;
    changed(true);
    if (g.note) say(g.note, 6000);
    updateGizmo();
  }

  // ------------------------------------------------------------ object commands

  function duplicate() {
    const keys = movable().filter(k => !k.startsWith('cockpit'));
    if (!keys.length) return;
    const copies = [];
    change(s => { for (const k of keys) { const d = duplicatePart(s, k); if (d) copies.push(addPart(s, d.kind, d.item)); } }, false, { outline: true });
    setSelection(copies);
    startTransform('translate', { after: cancelled => { if (cancelled) { change(s => { for (const k of copies) removePart(s, k); }, false, { outline: true }); setSelection(keys); } } });
    say(`Duplicated ${copies.length}. Move it into place and click (Esc puts it back).`, 5000);
  }

  function del(x, y) {
    if (inEdit()) {
      const k = editKind();
      if (k === 'fuselage') return deleteRings();
      if (editPipe()) return deletePoints();
      if (k === 'shape') {
        const p = x != null ? { x, y } : lastMouse();
        return showMenu(p.x, p.y, 'Delete', [
          { label: 'Vertices', icon: 'vert', run: () => shapeOp('delete', { what: 'verts' }) },
          { label: 'Edges', icon: 'edge', run: () => shapeOp('delete', { what: 'edges' }) },
          { label: 'Faces', icon: 'face', run: () => shapeOp('delete', { what: 'faces' }) },
        ]);
      }
      if (k === 'wing' && S.edit.mode === 'face') {
        const i = +String([...S.edit.sel][0]).replace(/^s/, '');
        change(s => { getItem(s, S.edit.key).surfaces.splice(i, 1); }, true);
        S.edit.sel = new Set(); editSelChanged();
      }
      return;
    }
    const keys = S.selected.filter(k => k !== 'plane');
    if (!keys.length) return;
    const names = keys.map(k => itemName(S.spec, k));
    change(s => { for (const k of keys) removePart(s, k); }, true, { outline: true });
    setSelection([]);
    toast(keys.length === 1 ? `Deleted "${names[0]}".` : `Deleted ${keys.length} parts.`, { action: { label: 'Undo', run: undo } });
  }

  function frameSelected() {
    if (inEdit()) {
      const el = buildElements(S.spec, S.edit.key);
      const vs = [...selectedVerts(el, S.edit.mode, S.edit.sel)].map(id => el.verts.get(id).p);
      const pts = vs.length ? vs : [...el.verts.values()].map(v => v.p);
      const min = [0, 1, 2].map(i => Math.min(...pts.map(p => p[i]))), max = [0, 1, 2].map(i => Math.max(...pts.map(p => p[i])));
      const c = min.map((v, i) => (v + max[i]) / 2), h = Math.max(0.8, ...max.map((v, i) => (v - min[i]) / 2));
      vp.frameBox([c.map(v => v - h), c.map(v => v + h)]);
      return;
    }
    const keys = S.selected.filter(k => k !== 'plane' && !k.startsWith('reference:'));
    vp.frameBox(keys.length ? vp.boxOf(keys) : null);
  }

  /** Puts the camera at the pilot's eye looking forward, to check the interior and instruments. */
  function cockpitView() {
    const c = S.spec.cockpit;
    if (!c) { say('Add a cockpit first: Shift+A, then Cockpit.'); return; }
    if (S.view.quad) setView({ quad: false });
    vp.setCockpitView(eyeOf(c));
    say('Cockpit view: looking forward from the pilot\'s eye. Middle-drag looks around, the wheel zooms; Top, Front, Side or 3D leaves it.', 7000);
  }

  function setView(o) {
    const before = { ...S.view };
    Object.assign(S.view, o);
    if ('quad' in o && o.quad !== before.quad) vp.setQuad(S.view.quad);
    if (('wire' in o && o.wire !== before.wire) || ('xray' in o && o.xray !== before.xray)) vp.setShading({ wire: S.view.wire, xray: S.view.xray });
    if ('markers' in o) { vp.setMarkersVisible(S.view.markers); root.querySelectorAll('[data-a=markers]').forEach(b => b.setAttribute('aria-pressed', String(S.view.markers))); }
    if ('measure' in o) showMeasure();
    if ('drawn' in o) showDrawn();
    if ('snap' in o) vp.setGizmoSnap(S.view.snap && S.view.snapTo === 'grid');
    if ('prop' in o) say(S.view.prop ? 'Proportional editing on: nearby vertices follow. Scroll while moving to change the circle.' : 'Proportional editing off.', S.view.prop ? 4500 : 2000);
    refreshEdit();
    renderHeader(); renderShelf(); updateViewName(); updateStatus();
    if ('prop' in o) renderInspector_();
  }

  /** What is switched on under "More", drawn on the plane from the latest numbers. */
  function showDrawn() { vp.setDrawings(Object.values(S.view.drawn).some(Boolean) ? drawings(S.analysis, S.view.drawn, vp.extent) : null); }
  function overlayMenu(x, y) {
    showMenu(x, y, 'Show on the plane', [
      { label: 'Balance point and wings\' middle', icon: S.view.markers ? 'check' : null, run: () => run('markers') }, 'sep',
      ...OVERLAYS.map(o => ({ label: o.label, title: o.says, icon: S.view.drawn[o.id] ? 'check' : null, run: () => run(`draw-${o.id}`) })),
    ]);
  }

  function showMeasure() {
    if (!S.view.measure) { vp.setMeasure(null); return; }
    const keys = S.selected.filter(k => k !== 'plane' && !k.startsWith('reference:'));
    vp.setMeasure(vp.boxOf(keys.length ? keys : null));
  }

  // ------------------------------------------------------------ adding parts

  /** A cockpit part still in hand isn't in the plane yet: it goes when something else is started. */
  const dropPiece = () => { if (S.pending?.type === 'piece') { cancelPending(); $('#xf-readout').hidden = true; } };

  /** Everything "Find a tool" can find: the commands, what the Add menu offers, and the parts of this plane. */
  function findable() {
    const commands = Object.values(C).filter(c => !c.info && c.id !== 'find').map(c => ({
      id: c.id, label: c.label, group: c.group, icon: c.icon, keys: firstKey(c.id) || (c.keys || '').split(' / ')[0],
      off: c.enabled && !c.enabled() ? (c.why?.() || 'Not possible with what is selected now.') : '', run: () => run(c.id),
    }));
    const adds = addItems().menu.flatMap(m => (m === 'sep' ? [] : m.sub ? m.sub.map(i => ({ ...i, in: m.label })) : [m]))
      .filter(i => i.label && i.run).map(i => ({ id: `add:${i.label}`, label: i.label, words: i.in, group: 'Add', icon: i.icon, off: i.disabled ? (i.title || 'Not possible now.') : '', run: () => { dropPiece(); i.run(); } }));
    const parts = allKeys(S.spec).map(k => ({ id: `part:${k}`, label: itemName(S.spec, k), group: 'On this plane', part: true, run: () => { exitEdit(); setSelection([k]); frameSelected(); } }));
    return [...commands, ...adds, ...parts];
  }

  function addMenu(x, y, section = null) {
    dropPiece();
    const p = x != null ? { x, y } : lastMouse();
    const { groups, menu } = addItems();
    showMenu(p.x, p.y, 'Add', (section && groups[section]) || menu);
  }

  /** What can be added: by section (for the + buttons in the outliner), and as the whole Add menu. */
  function addItems() {
    const a = S.analysis;
    const put = (kind, item, msg = null) => { exitEdit(); let k; change(s => { k = addPart(s, kind, item); }, true, { outline: true }); setSelection([k]); say(msg || `Added "${itemName(S.spec, k)}". Press G to move it, or Tab to shape it.`, msg ? 7000 : 4500); };
    const inst = kind => put('instrument', D.instrument(a, S.spec, kind), `Added "${D.INSTRUMENT_KINDS[kind].name}" in front of the pilot${S.spec.cockpit ? '' : ' (add a cockpit to set where the pilot sits)'}. Cockpit view (Numpad 0) shows it from the seat; G moves it.`);
    const lamp = kind => put('light', D.light(a, S.spec, kind), `Added "${D.LIGHT_KINDS[kind].name}". G moves it; it glows in the game.`);
    const prim = async (kind, extra = {}) => {
      try {
        const r = await api.post('/api/shapes/primitive', { kind });
        const L = D.layout(a);
        put('shape', { ...r.shape, position: [0, Math.round((L.cgY + 0.2) * 100) / 100, Math.round(L.cgZ * 100) / 100], ...extra });
      } catch (e) { showError(e); }
    };
    const canopy = () => {
      const c = S.spec.cockpit?.position || [0, 0.8, 2];
      prim('capsule', { name: 'Canopy', material: 'glass', position: [0, Math.round((c[1] + 0.05) * 100) / 100, Math.round(c[2] * 100) / 100], scale: [0.55, 0.45, 0.75], subdivision: 1 });
    };
    const groups = {
      bodies: [
        { label: 'Fuselage (rings)', icon: 'body', run: () => put('fuselage', D.fuselage(a)) },
        { label: 'Box body (shape it into a plane)', icon: 'body', run: () => put('fuselage', D.boxBody(a), 'Added a box made of two rings. Insert rings under Properties, or press Tab and pull it into shape.') },
        { label: 'Canopy (glass)', icon: 'cockpit', run: canopy },
        { label: 'Box', icon: 'cube', run: () => prim('box') },
        { label: 'Cylinder', icon: 'cube', run: () => prim('cylinder') },
        { label: 'Sphere', icon: 'cube', run: () => prim('sphere') },
        { label: 'Cone', icon: 'cube', run: () => prim('cone') },
        { label: 'Capsule', icon: 'cube', run: () => prim('capsule') },
        { label: 'Bring in a 3D model (.glb, .fbx, .obj, .stl, .step)…', icon: 'import', run: () => importObj() },
        { label: 'Make model wings, tail and gear work', icon: 'magic', run: () => run('makeWork') },
      ],
      wings: [
        { label: 'Wing', icon: 'wing', run: () => put('wing', D.wing(a)) },
        { label: 'Tailplane', icon: 'wing', run: () => put('wing', D.tailplane(a)) },
        { label: 'Fin', icon: 'wing', run: () => put('wing', D.fin(a)) },
      ],
      engines: [
        { label: 'Jet engine', icon: 'engine', run: () => put('engine', D.jet(a)) },
        { label: 'Propeller engine', icon: 'engine', run: () => put('engine', D.prop(a)) },
        { label: 'Turboshaft (helicopter)', icon: 'engine', run: () => put('engine', D.turboshaft(a)) },
      ],
      rotors: [
        { label: 'Main rotor', icon: 'prop', run: () => put('rotor', D.mainRotor(a)) },
        { label: 'Tail rotor', icon: 'prop', run: () => put('rotor', D.tailRotor(a, 'tail')) },
        { label: 'Ducted fan (fenestron)', icon: 'prop', run: () => put('rotor', D.tailRotor(a, 'fan')) },
        { label: 'NOTAR tail', icon: 'prop', run: () => put('rotor', D.tailRotor(a, 'notar')) },
        'sep',
        { label: 'Coaxial pair (no tail rotor)', icon: 'prop', run: () => {
          const lower = D.mainRotor(a, { name: 'Lower rotor', direction: 'ccw', blades: 3 });
          const upper = D.mainRotor(a, { name: 'Upper rotor', direction: 'cw', blades: 3, position: [0, lower.position[1] + 0.8, lower.position[2]] });
          change(s => { addPart(s, 'rotor', lower); addPart(s, 'rotor', upper); }, true, { outline: true });
          setSelection([keyOf('rotor', lower.id), keyOf('rotor', upper.id)]);
          say('Added two rotors turning opposite ways, one above the other.', 7000);
        } },
        { label: 'Tandem pair (front and back)', icon: 'prop', run: () => {
          const L = D.layout(a);
          const front = D.mainRotor(a, { name: 'Front rotor', direction: 'ccw', blades: 3 });
          const R = Math.max(4, Math.min(8, Math.round(L.length * 0.33 * 100) / 100));
          front.radius_m = R; front.position = [0, front.position[1], Math.round((L.nose - R * 0.8) * 100) / 100];
          const rear = { ...D.mainRotor(a, { name: 'Rear rotor', direction: 'cw', blades: 3 }), radius_m: R, position: [0, front.position[1] + 0.9, Math.round((L.tail + R * 0.8) * 100) / 100], rpm: front.rpm, chord_m: front.chord_m, look: { ...LOOK, start_deg: inStep(3) } };
          change(s => { addPart(s, 'rotor', front); addPart(s, 'rotor', rear); }, true, { outline: true });
          setSelection([keyOf('rotor', front.id), keyOf('rotor', rear.id)]);
          say('Added two rotors turning opposite ways, front and back (the rear one higher, and set so that its blades pass between the front one\'s).', 7000);
        } },
      ],
      gear: [
        { label: 'Wheel', icon: 'gear', run: () => put('gear', D.gear(a)) },
        { label: 'Skids (helicopter)', icon: 'gear', run: () => put('gear', D.skid(a)) },
        { label: 'Auto-place all gear', icon: 'magic', run: () => autoGear() },
      ],
      weapons: [
        { label: 'Hardpoint', icon: 'weapon', run: () => put('hardpoint', D.hardpoint(a)) },
        { label: 'Gun', icon: 'weapon', run: () => put('gun', D.gun(a)) },
        { label: 'Gun turret', icon: 'weapon', run: () => put('gun', D.turret(a, S.spec)) },
      ],
      tanks: [
        { label: 'Fuel tank in the body', icon: 'drop', run: () => put('tank', D.tank(a)) },
        { label: 'Fuel tanks in the wings', icon: 'drop', run: () => put('tank', D.tank(a, true)) },
      ],
      cockpit: [{ label: 'Cockpit', icon: 'cockpit', disabled: !!S.spec.cockpit, run: () => put('cockpit', D.cockpit(a)) }],
      pieces: PIECES.map(p => ({ label: p.label, icon: 'cockpit', disabled: !S.spec.cockpit, title: S.spec.cockpit ? '' : 'Add a cockpit first.', run: () => addPiece(p) })),
      openings: READY.map(([, label, set]) => ({ label, icon: 'window', run: () => placeNew(s => [addPart(s, 'opening', newOpening(set, [0, D.layout(a).cgY + 0.2, D.layout(a).cgZ]))], set.name) })),
      details: [...LINES.map(l => ({ label: `${l.label} (click points)`, icon: 'edge', run: () => startPipe(l) })), ...[...new Set(DETAILS.map(d => d.group))].flatMap(g => ['sep', ...DETAILS.filter(d => d.group === g).map(d => ({ label: d.label, icon: 'cube',
        run: () => placeNew(s => [addPart(s, 'shape', detailShape(s, d, [0, Math.round((D.layout(a).cgY + 0.2) * 100) / 100, Math.round(D.layout(a).cgZ * 100) / 100]))], d.label) }))])],
      mine: [
        ...(S.myParts || []).filter(p => !p.section).map(p => ({ label: p.count > 1 ? `${p.name} (${p.count} parts)` : p.name, icon: 'cube', run: () => useMyPart(p) })),
        ...((S.myParts || []).some(p => !p.section) ? ['sep'] : []),
        { label: 'Keep what is selected…', icon: 'save', disabled: !keepable().length, title: keepable().length ? '' : 'Select the parts to keep first.', run: () => keepPart() },
        { label: 'From a file…', icon: 'import', run: () => partFromFile() },
        S.myParts?.length ? { label: 'Save one as a file…', icon: 'export', sub: S.myParts.map(p => ({ label: p.section ? `${p.name} (cross-section)` : p.name, icon: 'export', run: () => savePartFile(p) })) } : null,
        S.myParts?.length ? { label: 'Remove one…', icon: 'trash', sub: S.myParts.map(p => ({ label: p.section ? `${p.name} (cross-section)` : p.name, icon: 'trash', run: () => removeMyPart(p) })) } : null,
      ],
      instruments: Object.entries(D.INSTRUMENT_KINDS).map(([k, d]) => ({ label: d.label, icon: 'prop', run: () => inst(k) })),
      lights: Object.entries(D.LIGHT_KINDS).map(([k, d]) => ({ label: d.label, icon: 'magic', run: () => lamp(k) })),
      references: [
        { label: 'Top view picture…', icon: 'image', run: () => addReference('top') },
        { label: 'Side view picture…', icon: 'image', run: () => addReference('side') },
        { label: 'Front view picture…', icon: 'image', run: () => addReference('front') },
      ],
    };
    return { groups, menu: [
      { label: 'Body or shape', icon: 'body', sub: groups.bodies },
      { label: 'Detail (aerial, pipe, wire, scoop)', icon: 'cube', sub: groups.details },
      { label: 'Window or hole', icon: 'window', sub: groups.openings },
      { label: 'My parts', icon: 'save', sub: groups.mine },
      { label: 'Wing, tail or fin', icon: 'wing', sub: groups.wings },
      { label: 'Engine', icon: 'engine', sub: groups.engines },
      { label: 'Rotor (helicopter)', icon: 'prop', sub: groups.rotors },
      { label: 'Fuel tank', icon: 'drop', sub: groups.tanks },
      { label: 'Landing gear', icon: 'gear', sub: groups.gear },
      { label: 'Weapon', icon: 'weapon', sub: groups.weapons },
      { label: 'Cockpit', icon: 'cockpit', disabled: !!S.spec.cockpit, run: () => put('cockpit', D.cockpit(a)) },
      { label: 'Cockpit part (words, switches, keypad)', icon: 'cockpit', sub: groups.pieces },
      { label: 'Instrument', icon: 'prop', sub: groups.instruments },
      { label: 'Light', icon: 'magic', sub: groups.lights },
      'sep',
      { label: 'Decal (picture on the skin)…', icon: 'image', run: () => addDecal() },
      { label: 'Reference image', icon: 'image', sub: groups.references },
    ] };
  }

  function pickFile(accept) {
    return new Promise(resolve => {
      const input = document.createElement('input');
      input.type = 'file'; input.accept = accept;
      input.onchange = () => resolve(input.files[0] || null);
      input.click();
    });
  }
  function pickFiles(accept) {
    return new Promise(resolve => {
      const input = document.createElement('input');
      input.type = 'file'; input.accept = accept; input.multiple = true;
      input.onchange = () => resolve([...input.files]);
      input.click();
    });
  }

  const PART_FILE = '.openplane-part.json';

  /** Whole 3D models, one after another, each in its own window (importmodel.js). `files`: a model, a model and the files beside it, or several models. */
  async function importObj(files = null) {
    const picked = files ? [].concat(files) : await pickHeld(MODEL_ACCEPT) || await pickFiles(MODEL_ACCEPT);
    if (!picked.length) return;
    const models = picked.filter(f => MODEL_RX.test(f.name) || /\.zip$/i.test(f.name)), beside = picked.filter(f => !models.includes(f));
    if (!models.length) { toast(notReadable(picked[0].name) || `OpenPlane brings in .glb, .gltf, .fbx, .obj, .stl, .step and .iges models; "${picked[0].name}" isn't one. Export it as one of those first.`, { kind: 'bad', timeout: 9000 }); return; }
    for (const m of models) {
      const placed = await importModel([m, ...beside]);
      if (!placed) return;
      remember(placed.shapes[0]?.model_ref?.file, [m, ...beside]);
      exitEdit();
      let keys;
      change(s => { keys = putIn(s, placed, () => newId('shape'), materialLike).map(id => keyOf('shape', id)); }, true, { outline: true });
      setSelection(keys.length === 1 ? keys : []);      // (many picked parts are all tinted, and the player wants to see the model)
      vp.frameBox(vp.boxOf(keys));
      const what = keys.length === 1 ? `"${placed.shapes[0].name}" is in` : `${keys.length} parts are in`;
      toast([`${what}.`, ...placed.notes].join(' '), {
        kind: placed.notes.length ? 'info' : 'good', timeout: 20000, action: soundsLikeParts(placed.shapes.map(s => s.name)) ? { label: 'Make its wings and gear work', run: () => putPart({ ids: keys.map(k => parseKey(k).id), kind: 'all' }) } : keys.length > 1 ? { label: 'Select them all', run: () => setSelection(keys.filter(k => getItem(S.spec, k))) } : null,
      });
    }
  }

  // ---- Refresh: a model that was changed in its own program (refresh.js, Core's ModelRefresh)
  let refreshing = false;
  async function refreshModel(id, other = false, sent = null) {
    if (refreshing) return;
    refreshing = true;
    try {
      const files = sent || (!other && await filesNow(id)) || await pickHeld(MODEL_ACCEPT) || await pickFiles(MODEL_ACCEPT);
      if (!files?.length || S.destroyed) return;
      const name = files.find(f => MODEL_RX.test(f.name))?.name || files[0].name;
      say(`Reading "${name}"…`);
      const facts = await readModel(files);
      if (facts.model_id === id) { remember(id, files); say(`"${name}" is the same as when it came in.${sent ? '' : ' Save it in its own program first.'}`, 7000); return; }
      await fitPictures(facts);
      exitEdit();
      const r = await api.post('/api/builder/refresh-model', { spec: S.spec, file: id, model_id: facts.model_id });
      if (S.destroyed) return;
      let keys = [];
      change(s => { keys = putRefreshed(s, r, () => newId('shape'), materialLike); }, true, { outline: true });
      remember(facts.model_id, files);
      say('');
      if (keys.length) setSelection(keys.length === 1 ? keys : []);
      const worn = r.refit.filter(p => (S.spec.wings || []).some(w => w.id === p));
      toast([r.message, ...r.notes, worn.length ? `${worn.length === 1 ? `"${S.spec.wings.find(w => w.id === worn[0]).name}" still flies` : 'Its wings still fly'} with the old numbers.` : ''].filter(Boolean).join(' '), {
        kind: r.notes.length ? 'info' : 'good', timeout: 20000, action: worn.length ? { label: 'Fit to it again', run: async () => { for (const p of worn) await fitAgain(p); } } : { label: 'Undo', run: undo },
      });
    } catch (e) { showError(e, "Couldn't refresh it:"); } finally { refreshing = false; }
  }
  /** From the list of tools: the model of the selected part, or the only one, or the one the player picks. */
  async function refreshAny() {
    const all = modelFiles(S.spec), on = S.selected.map(k => getItem(S.spec, k)?.model_ref?.file).find(Boolean) || (all.length === 1 ? all[0].id : null);
    if (on) return refreshModel(on);
    const id = await modal(close => {
      const el = html(`<div style="display:contents"><h2>Which model?</h2><div class="kind-list">${all.map(m => `<button type="button" class="kind" data-m="${esc(m.id)}"><b>${esc(m.name || '3D model')}</b><span class="muted small">${m.parts} part${m.parts === 1 ? '' : 's'}</span></button>`).join('')}</div><div class="btn-row"><button type="button" class="btn" data-c>Cancel</button></div></div>`);
      el.querySelector('[data-c]').onclick = () => close(null);
      el.querySelectorAll('[data-m]').forEach(b => { b.onclick = () => close(b.dataset.m); });
      return el;
    }, { label: 'Which model?' });
    if (id) refreshModel(id);
  }
  /** Back in the window: has a model's file changed since? */
  async function lookForChanges() {
    if (S.destroyed || refreshing || document.hidden) return;
    for (const m of await changedOnDisk(modelFiles(S.spec).map(x => x.id))) toast(`"${m.name}" has changed.`, { kind: 'info', timeout: 60000, action: { label: 'Refresh', run: () => refreshModel(m.id) } });
  }
  window.addEventListener('focus', lookForChanges);

  /** True when a .zip has a 3D model in it (its list of names is at its end). */
  async function zipHasModel(f) {
    try { return /\.(glb|gltf|obj|stl|fbx)(?=PK\x01\x02|PK\x05\x06|[\x00-\x1f]|UT)/i.test(new TextDecoder('latin1').decode(await f.slice(Math.max(0, f.size - (4 << 20))).arrayBuffer())); } catch { return false; }
  }

  // ---- "Make it work": parts of a model become a wing, a control surface, a landing gear leg or a body (covers.js, Core's MakePart)
  const makeable = () => (inEdit() ? [] : movable().filter(k => k.startsWith('shape:') && !getItem(S.spec, k)?.interior));

  async function makePart(kind) {
    const keys = makeable();
    if (!keys.length) { say('Select a part of the model first.'); return; }
    await putPart({ ids: keys.map(k => parseKey(k).id), kind });
  }
  const fitAgain = id => putPart({ again: id });

  async function putPart(ask) {
    try {
      const r = await api.post('/api/builder/make-part', { spec: S.spec, ...ask });
      let key;
      change(s => { key = putMade(s, r); }, true, { outline: true });
      setSelection([key]);
      toast([r.message, ...r.notes].join(' '), { kind: r.notes.length ? 'info' : 'good', timeout: 12000, action: { label: 'Undo', run: undo } });
      if (!ask.again) showOff(key);
    } catch (e) { showError(e); }
  }

  /** The model is an ordinary part of the body again; its wing or leg keeps working and draws itself. */
  function letGo(key) {
    const s = getItem(S.spec, key), on = partUnder(S.spec, s);
    if (!on) return;
    change(spec => { const it = getItem(spec, key); delete it.covers; if (on.startsWith('gear:')) delete it.motion; }, true, { outline: true });
    say(`"${s.name}" is an ordinary shape again. "${itemName(S.spec, on)}" is still there, with a look of its own.`, 7000);
  }

  /** Moves a new part once, so it is plain that it works. */
  function showOff(key) {
    const it = getItem(S.spec, key), steps = [], quick = matchMedia('(prefers-reduced-motion: reduce)').matches;
    if (quick || !it) return;
    if (key.startsWith('gear:')) steps.push(['gear', 0.5], ['gear', 0], ['gear', 0], ['gear', 0.5], ['gear', undefined]);
    else if (key.startsWith('wing:')) {
      const by = new Set([...(it.surfaces || []), ...(it.moving ? [it.moving] : [])].flatMap(s => ({ aileron: ['roll'], elevon: ['roll'], flaperon: ['roll'], elevator: ['pitch'], ruddervator: ['pitch'], rudder: ['yaw'], flap: ['gear'], slat: ['gear'], airbrake: ['airbrake'] }[s.type] || [])));
      for (const d of by) steps.push([d, 1], [d, d === 'gear' || d === 'airbrake' ? 0.5 : -1], [d, undefined]);
    }
    const was = JSON.stringify(S.spec.wings) + JSON.stringify(S.spec.gear);
    const next = () => { if (S.destroyed || !steps.length) return; const [d, v] = steps.shift(); if (JSON.stringify(S.spec.wings) + JSON.stringify(S.spec.gear) !== was) { for (const [x] of [[d], ...steps]) tryMotion(x, undefined); return; } tryMotion(d, v); setTimeout(next, 450); };
    setTimeout(next, 500);
  }

  // ---- trying the controls out: a wing's model has to be cut up for it, as the game does (the app's C# code does the cutting)
  let cutting = 0;
  const TURNED = ['roll', 'pitch', 'yaw', 'gear', 'airbrake'];
  function tryMotion(driver, share) {
    S.tries = { ...S.tries, [driver]: share };
    vp.tryMotion(driver, share);
    coversSoon();
  }
  const coversSoon = debounce(async () => {
    if (S.destroyed || S.modal || vp.covers || !TURNED.some(d => S.tries?.[d]) || !(S.spec.shapes || []).some(s => partUnder(S.spec, s)?.startsWith('wing:'))) return;
    const mine = ++cutting, of = S.spec, json = JSON.stringify(of.wings);
    try {
      const r = await withMeshSet(() => api.post('/api/builder/covers', { spec: S.spec, mesh_set: S.meshSet }));
      if (S.destroyed || mine !== cutting || JSON.stringify(S.spec.wings) !== json) return;
      if (r.too_big) say('This model is too big to cut up here, so its flaps stay still in the builder. In the game they move.', 7000);
      else vp.setCovers(r.pieces);
    } catch { /* it stays as it is drawn */ }
  }, 60);

  // Join, cut away, overlap: the parts selected with the active one become one shape.
  const combinable = () => S.selected.length > 1 && !!S.active && S.selected.every(k => canCombine(S.spec, k));
  function combineSelected(op) {
    const key = S.active, others = S.selected.filter(k => k !== key), name = itemName(S.spec, key); let r;
    try { r = combineParts(S.spec, op, key, others); } catch (e) { showError(e); return; }
    const keep = op === 'cut' && S.view.keepCutters, body = !key.startsWith('shape:'); let k = key;
    change(s => {
      if (!keep) for (const o of others) { const id = parseKey(o).id, held = s.shapes.filter(x => x.motion?.attached_to === id).map(x => x.id); removePart(s, o); for (const x of s.shapes) if (held.includes(x.id) && x.id !== r.shape.id) x.motion = { ...x.motion, attached_to: r.shape.id }; }
      if (body) { removePart(s, key); k = addPart(s, 'shape', r.shape); } else s.shapes = s.shapes.map(x => (x.id === r.shape.id ? r.shape : x));
    }, true, { outline: true });
    setSelection([k]);
    const seam = r.seam.length ? { label: 'Show the seam', run: () => { enterEditOn(k, 'edge'); if (S.edit?.key !== k) return; const has = new Set(allIds(buildElements(S.spec, k), 'edge')); S.edit.sel = new Set(r.seam.flatMap(([a, b]) => [`${a}|${b}`, `${b}|${a}`]).filter(id => has.has(id))); editSelChanged(); } } : null;
    toast([`"${name}" is ${COMBINE[op].done}${body ? ', and a free shape now: Undo brings the rings back' : ''}.`, ...r.notes, keep ? 'The parts you cut with are still in the plane: delete them when you\'re done.' : ''].filter(Boolean).join(' '), { kind: r.open ? 'info' : 'good', action: seam, timeout: 9000 });
  }

  async function makeEditable() {
    const key = S.active;
    const f = getItem(S.spec, key);
    if (!f || f.kind !== 'mesh') return;
    try {
      const r = await withMeshSet(() => api.post('/api/shapes/from-mesh', { mesh_set: S.meshSet, fuselage: f }));
      let k;
      const hidden = isHidden(key);
      change(s => { removePart(s, key); k = addPart(s, 'shape', r.shape); if (hidden) s.editor.hidden.push(k); }, true, { outline: true });
      setSelection([k]);
      const n = (r.shape.vertices || []).length;
      say(`"${r.shape.name}" is now a shape you can edit (${n.toLocaleString()} vertices). Press Tab to edit it.`, 7000);
    } catch (e) { showError(e, "Couldn't make it editable:"); }
  }

  // A decal: a PNG or JPEG picture placed by clicking the skin (it faces the way the skin does there).
  async function addDecal(file = null) {
    const f = file || await pickFile('image/png,image/jpeg,.png,.jpg,.jpeg');
    if (!f) return;
    try {
      const r = await api.upload(`/api/decals?name=${encodeURIComponent(f.name)}`, f);
      const aspect = r.width && r.height ? r.height / r.width : 1;
      exitEdit();
      S.pending = { type: 'decal', image: r.image, name: f.name.replace(/\.[a-z0-9]+$/i, '') || 'Decal', aspect };
      hideGizmo();
      say('Click on the plane where the picture goes.', 8000);
      updateStatus();
    } catch (e) { showError(e, "Couldn't add the picture:"); }
  }

  // A cockpit kit (analog jet, glass, helicopter) put in around the pilot's eye by the server (CockpitKits); it replaces the
  // kit put in before and keeps the plane's own parts.
  function putKit(s, r) {
    const own = (list, starter = [], part = () => true) => (list || []).filter(x => !String(x.id || '').startsWith('ck-') && !(starter.includes(x.id) && part(x)));
    const kit = list => (list || []).filter(x => String(x.id || '').startsWith('ck-'));
    s.shapes = [...own(s.shapes, ['panel', 'seat', 'seat-back'], x => x.interior), ...kit(r.spec.shapes)];
    s.instruments = [...own(s.instruments, ['airspeed', 'horizon', 'altimeter', 'compass']), ...kit(r.spec.instruments)];
    for (const m of r.spec.materials || []) if (!(s.materials || []).some(x => x.id === m.id)) (s.materials ||= []).push(m);
    s.cockpit = { ...s.cockpit, hud: r.spec.cockpit?.hud || undefined, open: r.spec.cockpit?.open || undefined };
  }
  async function cockpitKit(kind) {
    if (!S.spec.cockpit) { say('Add a cockpit first (Add, Cockpit).'); return; }
    try {
      const r = await api.post('/api/cockpit/kit', { spec: S.spec, kind });
      change(s => putKit(s, r), true, { outline: true });
      say("Cockpit kit in. Look at it from the pilot's seat (Numpad 0).", 6000);
    } catch (e) { showError(e, "Couldn't put the kit in:"); }
  }

  /** The pilot as low as in a real fighter, the body's edge at the shoulder; the kit and the canopy follow (CockpitKits.Seat). */
  async function seatPilot() {
    if (!S.spec.cockpit) { say('Add a cockpit first (Add, Cockpit).'); return; }
    try {
      const r = await api.post('/api/cockpit/seat', { spec: S.spec });
      takeCockpit(r.spec);
      const cm = Math.round(r.up * 100);
      say(cm ? `The pilot sits ${Math.abs(cm)} cm ${cm < 0 ? 'lower' : 'higher'} now, and the canopy follows.` : 'The pilot already sits right.', 6000);
    } catch (e) { showError(e, "Couldn't seat the pilot:"); }
  }

  /** The cockpit, canopy and kit the server made, in place of the plane's. */
  function takeCockpit(made) {
    const moving = (S.spec.shapes || []).some(x => x.id === 'canopy' && x.motion);
    change(s => {
      s.cockpit = made.cockpit; s.shapes = made.shapes; s.instruments = made.instruments;
      if (moving) for (const x of s.shapes) { if (x.id === 'canopy') x.motion = canopyMotion(s, x); else if (x.id === 'canopy-frame' || x.id === 'canopy-mirrors') x.motion = { driver: 'none', attached_to: 'canopy', amount: 0 }; }
      for (const m of made.materials || []) if (!(s.materials || []).some(x => x.id === m.id)) (s.materials ||= []).push(m);
    }, true, { outline: true });
  }

  /** After the plane's own sensors changed: the kit's screens show what it has now (no radar page without a radar). */
  async function cockpitPages() {
    if (!(S.spec.instruments || []).some(x => x.kind === 'screen' && String(x.id || '').startsWith('ck-'))) return;
    try {
      const r = await api.post('/api/cockpit/pages', { spec: S.spec }), key = x => JSON.stringify([x.reads, x.pages, x.name]);
      const now = new Map((r.instruments || []).map(x => [x.id, x])), other = (S.spec.instruments || []).filter(x => now.has(x.id) && key(x) !== key(now.get(x.id))).map(x => x.id);
      if (!r.changed || !other.length) return;
      change(s => { for (const x of s.instruments) if (other.includes(x.id)) { const n = now.get(x.id); x.reads = n.reads; x.name = n.name; if (n.pages) x.pages = n.pages; else delete x.pages; } }, true);
      say('The cockpit screens show what the plane has now.', 4000);
    } catch (e) { showError(e, "Couldn't change the screens:"); }
  }

  /** A second seat behind the pilot ({ behind_m, up_m }), or none: the opening, the canopy and the kit follow. */
  async function rearSeat(seat) {
    if (!S.spec.cockpit) { say('Add a cockpit first (Add, Cockpit).'); return; }
    try {
      const r = await api.post('/api/cockpit/refit', { spec: { ...S.spec, cockpit: { ...S.spec.cockpit, rear_seat: seat || undefined } } });
      takeCockpit(r.spec);
      say(seat ? 'Two seats, one behind the other.' : 'One seat again.', 4000);
    } catch (e) { showError(e, "Couldn't change the seats:"); }
  }

  /** How a fitted canopy opens: up at its back edge, or over two seats to the right, as on real trainers. */
  function canopyMotion(s, glass) {
    const m = suggestMotion(glass, 'canopy');
    if (!s.cockpit?.rear_seat || !glass.vertices?.length) return m;
    const at = glass.position || [0, 0, 0], ys = glass.vertices.map(v => v[1]), low = Math.min(...ys), right = Math.max(...glass.vertices.map(v => v[0]));
    return { ...m, axis: [0, 0, 1], amount: -70, pivot: [at[0] + right, at[1] + low + (Math.max(...ys) - low) * 0.1, at[2]].map(v => Math.round(v * 1e4) / 1e4) };
  }

  /** A stock plane's cockpit in this one (the mod brings it); it takes the place of a kit and opens the body. Empty for none. */
  function stockCockpit(plane) {
    if (!S.spec.cockpit) { say('Add a cockpit first (Add, Cockpit).'); return; }
    const kit = [...(S.spec.shapes || []), ...(S.spec.instruments || [])].some(x => String(x.id || '').startsWith('ck-'));
    change(s => {
      if (!plane) { s.cockpit = { ...s.cockpit, stock: undefined }; return; }
      const own = list => (list || []).filter(x => !String(x.id || '').startsWith('ck-'));
      s.shapes = own(s.shapes); s.instruments = own(s.instruments);
      s.cockpit = { ...s.cockpit, open: true, own_view: undefined, hud: undefined, stock: { ...s.cockpit.stock, plane, scale: undefined } };
    }, true, { outline: true });
    S.fitStock = plane || null;
    say(plane ? `The ${donorName(plane)}'s cockpit will be in this plane in the game${kit ? '; it takes the place of the cockpit kit (Ctrl+Z brings that back)' : ''}.` : 'The stock cockpit is out again.', 8000);
  }

  /**
   * One just brought over is made to fit the body: the game's cockpits are wide, and smaller about the pilot's eye they look the
   * same from the seat. Part of the same step as choosing it, so one Ctrl+Z undoes both.
   */
  const WIDE_COCKPITS = ['EW1', 'FastBomber1', 'Darkreach', 'QuadVTOL1', 'UtilityHelo1'];
  function fitStockCockpit(o) {
    const plane = S.fitStock;
    if (!plane || !o || S.spec.cockpit?.stock?.plane !== plane) return;
    S.fitStock = null;
    if (o.fit_scale) stockCockpitToFit(o.fit_scale);
    else if (o.out_m > 0.03) say(`The ${donorName(plane)}'s cockpit is too wide for this body: its sides come out ${fmt(o.out_m * 100, 0)} cm at full size. ${WIDE_COCKPITS.includes(plane) ? 'It seats two side by side; a single-seat plane\'s fits better.' : 'Make the body wider there.'}`, 11000);
  }
  function stockCockpitToFit(scale, join = true) {
    const plane = S.spec.cockpit.stock.plane;
    change(s => { s.cockpit = { ...s.cockpit, stock: { ...s.cockpit.stock, scale } }; }, true, { join });
    say(`The ${donorName(plane)}'s cockpit is in, at ${fmt(scale, 2)} of its size so its sides stay inside the body. From the seat it looks the same.`, 9000);
  }

  function snapMenu(x, y) {
    const on = v => (v ? 'check' : null);
    showMenu(x, y, 'The magnet snaps to', [
      ...SNAP_TO.map(s => ({ label: s.label, icon: on(S.view.snap && S.view.snapTo === s.id), run: () => { setView({ snap: true, snapTo: s.id }); say(s.id === 'grid' ? 'Moves go in steps of 10 cm.' : 'Press G and move the mouse over another part. Hold Ctrl to move freely.', 5000); } })),
      { label: 'Off', icon: on(!S.view.snap), run: () => setView({ snap: false }) }, 'sep',
      { label: 'Turn parts to match the skin', icon: on(S.view.snapTurn), run: () => setView({ snapTurn: !S.view.snapTurn }) },
    ]);
  }

  /** The active instrument follows the mouse over the panel, facing the way the panel does, until a click leaves it there. */
  function placeInstrument() {
    const it = getItem(S.spec, S.active);
    if (!it || parseKey(S.active).kind !== 'instrument') return;
    S.pending = { type: 'instrument', key: S.active, was: JSON.parse(JSON.stringify(it)) };
    hideGizmo();
    say('Move the mouse over the panel; click to leave the instrument there. Esc puts it back.', 9000);
    updateStatus();
  }

  function moveInstrumentTo(x, y, final) {
    const p = S.pending, hit = vp.pickSurface(x, y, k => k.startsWith('decal:') || k === p.key || k === 'cockpit:cockpit' || k.startsWith('light:'));
    if (!hit) return false;
    const it = getItem(S.spec, p.key);
    // A touch off the surface, so its case isn't inside it.
    const at = vec.add(hit.point, vec.mul(hit.normal, 0.004)).map(v => Math.round(v * 1e4) / 1e4);
    const turn = it.kind === 'lever' ? null : faceAlong(hit.normal);
    change(s => { const n = getItem(s, p.key); n.position = at; if (turn) n.rotation = turn; }, final);
    return true;
  }

  /** One fitting of the cockpit kits, following the mouse over the panel until it is clicked down. */
  async function addPiece(piece, text) {
    if (!S.spec.cockpit) { say('Add a cockpit first (Add, Cockpit).'); return; }
    if (piece.ask && text === undefined) {
      text = await promptDialog({ title: piece.label, body: piece.ask, label: piece.box, value: piece.value, confirm: 'Place it' });
      if (!text || !text.trim()) return;
    }
    let r;
    dropPiece();
    try { r = await api.post('/api/cockpit/piece', { kind: piece.kind, text, id: newId('cp') }); } catch (e) { showError(e, "Couldn't make that part:"); return; }
    const eye = eyeOf(S.spec.cockpit), at = [eye[0], eye[1] - 0.2, eye[2] + 0.45], name = piece.ask ? `${piece.name}: ${text.trim().slice(0, 24)}` : piece.name;
    const parts = r.shapes.map(x => ({ id: x.id, off: x.position }));
    change(s => {
      for (const m of r.materials || []) if (!(s.materials || []).some(x => x.id === m.id)) (s.materials ||= []).push(m);
      for (const x of r.shapes) (s.shapes ||= []).push({ ...x, name: r.shapes.length > 1 ? `${name} (${x.name.toLowerCase()})` : name, position: vec.add(at, x.position) });
    }, false, { outline: true });
    setSelection(parts.map(p => keyOf('shape', p.id)));
    S.pending = { type: 'piece', piece, text, parts };
    hideGizmo();
    say('Move the mouse over the panel; click to leave it there. Shift+click leaves it and takes another. Esc cancels.', 9000);
    updateStatus();
  }

  function movePieceTo(x, y, final) {
    const own = S.pending.parts, hit = vp.pickSurface(x, y, k => k.startsWith('decal:') || k === 'cockpit:cockpit' || k.startsWith('light:') || own.some(p => k === keyOf('shape', p.id)));
    if (!hit) return false;
    const turn = faceBack(hit.normal), q = eulerToQuat(turn);
    change(s => {
      for (const p of own) {
        const n = getItem(s, keyOf('shape', p.id));
        if (!n) continue;
        n.position = vec.add(hit.point, quatRotate(q, p.off)).map(v => Math.round(v * 1e5) / 1e5);
        n.rotation_deg = [...turn];
      }
    }, final, { outline: final });
    return true;
  }

  /** Several instruments at once: 'row' lines them up with the active one, 'space' evens the gaps, 'size' and 'face' set all alike. */
  function arrange(how) {
    const keys = S.selected.filter(k => k.startsWith('instrument:')), lead = getItem(S.spec, keys.includes(S.active) ? S.active : keys[0]), eye = eyeOf(S.spec.cockpit);
    if (!lead || keys.length < 2) return;
    if (how === 'face' && !eye) { say('Add a cockpit first (Add, Cockpit).'); return; }
    const r = v => Math.round(v * 1e4) / 1e4;
    change(s => {
      const list = keys.map(k => getItem(s, k)).sort((a, b) => a.position[0] - b.position[0]);
      const a = list[0].position[0], b = list[list.length - 1].position[0];
      list.forEach((n, i) => {
        if (how === 'row') n.position = [n.position[0], lead.position[1], lead.position[2]];
        if (how === 'space') n.position = [r(a + (b - a) * i / (list.length - 1)), n.position[1], n.position[2]];
        if (how === 'size') n.size = lead.size;
        if (how === 'face' && n.kind !== 'lever') n.rotation = faceAlong([0, 1, 2].map(j => eye[j] - n.position[j])) || n.rotation;
      });
    }, true);
  }

  /** The small picture from the pilot's eye: there while the cockpit, an instrument or an interior piece is being worked on. */
  function updateEyePicture() {
    const c = S.spec?.cockpit;
    const about = c && S.view.eye !== false && S.selected.some(k => k === 'cockpit:cockpit' || k.startsWith('instrument:') || (k.startsWith('shape:') && getItem(S.spec, k)?.interior));
    vp.setEyePicture(about ? eyeOf(c) : null);
    const r = vp.eyePictureRect();
    let el = vpWrap.querySelector('.eye-picture');
    if (!r) { el?.remove(); return; }
    if (!el) {
      el = html(`<div class="eye-picture"><button type="button" class="open" title="Look from the pilot's eye (Numpad 0)"><span>From the pilot's eye</span></button><button type="button" class="shut" title="Hide this picture" aria-label="Hide this picture">${icon('x')}</button></div>`);
      el.querySelector('.open').addEventListener('click', () => run('viewCockpit'));
      el.querySelector('.shut').addEventListener('click', () => { S.view.eye = false; updateEyePicture(); renderInspector_(); say('Hidden. Tick "Show the picture from the eye" in the cockpit\'s settings to bring it back.', 6000); });
      vpWrap.append(el);
    }
    Object.assign(el.style, { left: `${r.x}px`, top: `${r.y}px`, width: `${r.w}px`, height: `${r.h}px` });
  }

  /** The shape being edited turns about the selected edge (or the longest line through the selected corners). */
  function hingeHere() {
    const el = buildElements(S.spec, S.edit.key), mode = S.edit.mode, ids = new Set();
    for (const id of S.edit.sel) {
      if (mode === 'vert') ids.add(id);
      else if (mode === 'edge') String(id).split('|').forEach(v => ids.add(Number(v)));
      else (el.faces.find(f => String(f.id) === String(id))?.verts || []).forEach(v => ids.add(v));
    }
    const pts = [...ids].map(id => (el.verts.get(id) || el.verts.get(String(id)))?.p).filter(Boolean);
    let best = null, far = 1e-4;
    for (let i = 0; i < pts.length; i++) for (let j = i + 1; j < pts.length; j++) { const d = vec.len(vec.sub(pts[i], pts[j])); if (d > far) { far = d; best = [pts[i], pts[j]]; } }
    if (!best) { say('Select an edge (or two corners) for the hinge.'); return; }
    const round = a => a.map(v => Math.round(v * 1e4) / 1e4);
    change(s => {
      const it = getItem(s, S.edit.key);
      it.motion = { driver: 'gear', amount: 90, seconds: 1, ...it.motion, slide: undefined, pivot: round(vec.lerp(best[0], best[1], 0.5)), axis: round(vec.norm(vec.sub(best[1], best[0]))) };
    }, true, { outline: true });
    say('Hinge set. Leave Edit mode (Tab) and drag "Try it" to see it move.', 6000);
  }

  /** The fitted canopy opens on the ground: the glass swings up at its back edge and the frame goes with it. */
  function canopyOpens(on) {
    change(s => {
      const glass = s.shapes.find(x => x.id === 'canopy'), frames = s.shapes.filter(x => x.id === 'canopy-frame' || x.id === 'canopy-mirrors');
      if (!on) { for (const x of [glass, ...frames]) if (x) delete x.motion; return; }
      glass.motion = canopyMotion(s, glass);
      for (const x of frames) x.motion = { driver: 'none', attached_to: 'canopy', amount: 0 };
    }, true, { outline: true });
    if (on) { S.tries = { ...S.tries, canopy: 1 }; vp.tryMotion('canopy', 1); setTimeout(() => { S.tries = { ...S.tries, canopy: 0 }; vp.tryMotion('canopy', 0); }, 1500); }
  }

  // A canopy made to fit the body under the pilot by the server (CanopyFit), in place of the one it fitted before.
  let fitting = 0;
  async function fitCanopy() {
    const mine = ++fitting;
    if (!S.spec.cockpit) { say('Add a cockpit first (Add, Cockpit).'); return; }
    try {
      const r = await api.post('/api/cockpit/canopy', { spec: S.spec });
      if (mine !== fitting) return;              // its size was changed again meanwhile: the newer one counts
      const ids = ['canopy', 'canopy-frame', 'canopy-mirrors', 'canopy-tail', 'canopy-bows'];
      change(s => {
        const at = (s.shapes || []).findIndex(x => ids.includes(x.id)), rest = (s.shapes || []).filter(x => !ids.includes(x.id));
        const made = r.spec.shapes.filter(x => ids.includes(x.id)), moving = (s.shapes || []).some(x => x.id === 'canopy' && x.motion);
        if (moving) for (const x of made) if (x.id !== 'canopy-tail') x.motion = x.id === 'canopy' ? canopyMotion(s, x) : { driver: 'none', attached_to: 'canopy', amount: 0 };
        rest.splice(at < 0 ? 0 : at, 0, ...made);
        // A cockpit kit already in place was trimmed to the new glass.
        s.shapes = rest.map(x => (String(x.id || '').startsWith('ck-') && r.spec.shapes.find(y => y.id === x.id)) || x);
        for (const m of r.spec.materials || []) if (!(s.materials || []).some(x => x.id === m.id)) (s.materials ||= []).push(m);
      }, true, { outline: true });
      say('Canopy fitted to the body.', 4000);
    } catch (e) { showError(e, "Couldn't fit a canopy:"); }
  }

  /** Hangs one of the plane's own weapons on a hardpoint ('' for the game's), and ticks its kind there. */
  function carry(id, munition) {
    change(s => {
      const h = (s.hardpoints || []).find(x => x.id === id), m = (s.munitions || []).find(x => x.id === munition);
      if (!h) return;
      if (!m) { delete h.carries; return; }
      h.carries = m.id;
      if (!(h.allows || []).includes(stationKind(m))) h.allows = [...(h.allows || []), stationKind(m)];
    }, true);
  }

  async function newMunition(hardpoint, kind) {
    try {
      const m = await startMunition(kind);
      if (S.destroyed) return;
      m.id = `mun-${Math.random().toString(36).slice(2, 8)}`;
      const taken = new Set((S.spec.munitions || []).map(x => x.name)), base = m.name;
      for (let i = 2; taken.has(m.name); i++) m.name = `${base} ${i}`;
      change(s => { (s.munitions ||= []).push(m); }, false);
      carry(hardpoint, m.id);
    } catch (e) { showError(e, "Couldn't make the weapon:"); }
  }

  function dropMunition(id) {
    change(s => {
      s.munitions = (s.munitions || []).filter(x => x.id !== id);
      for (const h of s.hardpoints || []) if (h.carries === id) delete h.carries;
    }, true);
  }

  function placeDecal() {
    const d = getItem(S.spec, S.active);
    if (!d || parseKey(S.active).kind !== 'decal') return;
    S.pending = { type: 'decal', key: S.active };
    hideGizmo();
    say('Click on the plane where the picture goes.', 8000);
    updateStatus();
  }

  async function addReference(view = null, file = null) {
    const f = file || await pickFile('image/png,image/jpeg,image/webp,.png,.jpg,.jpeg,.webp');
    if (!f) return;
    try {
      const r = await api.upload(`/api/references?name=${encodeURIComponent(f.name)}`, f);
      const rig = vp.activeRig;
      const v = view || (rig.view === 'top' ? 'top' : rig.view === 'right' ? 'side' : rig.view === 'front' ? 'front' : 'top');
      const ref = D.reference(S.analysis, r.image, v);
      ref.name = f.name.replace(/\.[a-z0-9]+$/i, '') || ref.name;
      exitEdit();
      let k;
      change(s => { k = addPart(s, 'reference', ref); }, true, { outline: true });
      setSelection([k]);
      vp.setView(v === 'side' ? 'right' : v);
      vp.frameBox(null);
      say('Reference added. Set its scale from a known length on the right, then move it with G.', 7000);
    } catch (e) { showError(e, "Couldn't add the picture:"); }
  }

  function calibrate() {
    const key = S.active;
    const r = getItem(S.spec, key);
    if (!r) return;
    vp.setView(r.view === 'side' ? 'right' : r.view || 'top');
    S.pending = { type: 'calibrate', key, pts: [] };
    hideGizmo();
    say('Click the first point on the picture.', 8000);
    updateStatus();
  }

  // ------------------------------------------------------------ fuselage ring tools

  const ringsOfSelection = () => (S.edit.mode === 'ring' ? [...S.edit.sel] : [...new Set([...S.edit.sel].map(v => +String(v).split(':')[0]))]);

  function deleteRings() {
    const key = S.edit.key;
    const f = getItem(S.spec, key);
    const ids = ringsOfSelection();
    if (f.rings.length - ids.length < 2) { say('A fuselage needs at least two rings.'); return; }
    change(s => { const it = getItem(s, key); it.rings = it.rings.filter((_, i) => !ids.includes(i)); }, true);
    S.edit.sel = new Set(); editSelChanged();
    say(`Deleted ${ids.length} ring${ids.length === 1 ? '' : 's'}.`);
  }

  function extrude() {
    if (editPipe()) return extendPipe();
    if (editKind() === 'shape') return shapeOp('extrude');
    const key = S.edit.key;
    const f = getItem(S.spec, key);
    const ring = ringsOfSelection()[0];
    if (ring == null || !f.rings[ring]) { say('Select a ring to extrude.'); return; }
    let res;
    change(s => { res = extrudeRing(getItem(s, key), ring); }, false);
    S.edit.mode = 'ring';
    S.edit.sel = new Set([res.index]);
    renderHeader();
    refreshEdit();
    startTransform('translate', { axis: 'z', label: 'Extrude ring', after: cancelled => { if (cancelled) { change(s => { getItem(s, key).rings.pop(); }, false); S.edit.sel = new Set([ring]); editSelChanged(); } } });
  }

  function startLoopCut() {
    S.pending = { type: 'loopcut', kind: editKind() };
    hideGizmo();
    say(editKind() === 'fuselage' ? 'Point between two rings and click to add a ring there.' : editPipe() ? 'Click on the line between two points to add one there.' : 'Point at an edge and click: the cut runs across the quads.', 6000);
    updateStatus();
  }

  // ------------------------------------------------------------ pipes, wires and strips

  /** Draws a line over the skin: each click is a point; Enter or a right-click ends it. */
  function startPipe(line) {
    exitEdit();
    cancelPending();
    setSelection([]);
    if (document.activeElement !== document.body) document.activeElement?.blur?.();
    S.pending = { type: 'pipe', line, clicks: [], extra: [], next: null };
    hideGizmo();
    say(`Click points on the plane for the ${line.label.toLowerCase()}. Enter or a right-click ends it, Backspace takes a point back.`, 9000);
    updateStatus();
  }

  const pipePoints = p => p.clicks.flatMap((c, i) => [...(i ? p.extra[i - 1] : []), c]);
  /** The extra points that keep the line on the skin between two clicks. */
  const pipeBetween = (a, b) => { const keys = skinKeys(), far = Math.max(0.6, vec.len(vec.sub(a.point, b.point)) / 2); return alongSkin(a, b, (q, n) => vp.skinNear(q, n, keys, far)); };

  function showPipe(p) {
    const pts = pipePoints(p);
    if (p.next && p.clicks.length) pts.push(...p.next.extra, p.next.at);
    const line = pathOf({ ...p.line.pipe, points: lineOver(p.line, pts), ups: pts.map(q => q.normal) }).map(s => s.p);
    vp.setPreviewLine(line.length > 1 ? line : null);
    const ro = $('#xf-readout'), long = line.slice(1).reduce((t, q, i) => t + vec.len(vec.sub(q, line[i])), 0);
    ro.hidden = false;
    ro.innerHTML = `<b>${esc(p.line.label)}</b><span class="val">${p.clicks.length} point${p.clicks.length === 1 ? '' : 's'}${line.length > 1 ? `, ${fmt(long, 2)} m` : ''}</span><span class="muted">${p.clicks.length < 2 ? 'click on the plane' : 'Enter ends it · Backspace takes one back'} · Esc cancels</span>`;
  }

  function pipeHover(p) {
    const hit = vp.pickSurface(...p.at);
    p.next = hit ? { at: hit, extra: p.clicks.length ? pipeBetween(p.clicks[p.clicks.length - 1], hit) : [] } : null;
    showPipe(p);
  }

  function pipeClick(p, e) {
    const hit = vp.pickSurface(e.clientX, e.clientY), last = p.clicks[p.clicks.length - 1];
    if (!hit) { say('Click on the plane itself.'); return; }
    if (last && vec.len(vec.sub(hit.point, last.point)) < 0.005) return;           // a double click
    const extra = last ? pipeBetween(last, hit) : [];
    if (pipePoints(p).length + extra.length >= MAX_POINTS) { say(`That is as long as one can get (${MAX_POINTS} points). Press Enter to end it.`); return; }
    if (last) p.extra.push(extra);
    p.clicks.push(hit);
    p.next = null;
    showPipe(p);
  }

  function pipeBack(p) {
    p.clicks.pop(); p.extra.pop(); p.next = null;
    showPipe(p);
  }

  function finishPipe() {
    const p = S.pending;
    if (p.clicks.length < 2) { if (!p.clicks.length) { cancelPending(); $('#xf-readout').hidden = true; } else say('It needs at least two points. Click one more, or press Esc.'); return; }
    S.pending = null;
    vp.setPreviewLine(null);
    $('#xf-readout').hidden = true;
    let k;
    change(s => { k = addPart(s, 'shape', lineShape(s, p.line, pipePoints(p))); }, true, { outline: true });
    setSelection([k]);
    say(`Added "${itemName(S.spec, k)}". Its thickness is on the right; Tab moves its points.`, 6000);
  }

  function deletePoints() {
    const key = S.edit.key, ids = [...S.edit.sel];
    if (getItem(S.spec, key).recipe.pipe.points.length - ids.length < 2) { say('It needs at least two points.'); return; }
    change(s => { dropPoints(getItem(s, key), ids); }, true);
    S.edit.sel = new Set(); editSelChanged();
  }

  /** One more point at the selected end, following the mouse. */
  function extendPipe() {
    const key = S.edit.key, n = editPipe().points.length, at = [...S.edit.sel];
    if (at.length !== 1 || (at[0] !== 0 && at[0] !== n - 1)) { say('Select the first or the last point, then add one there. Between two points: Ctrl+R.', 6000); return; }
    let i;
    change(s => { i = addEnd(getItem(s, key), at[0] === 0); }, false);
    if (i < 0) { say(`It can't have more than ${MAX_POINTS} points.`); return; }
    S.edit.sel = new Set([i]); S.edit.active = i;
    editSelChanged();
    startTransform('translate', { label: 'New point', after: cancelled => { if (cancelled) { change(s => { dropPoints(getItem(s, key), [i]); }, false); S.edit.sel = new Set(at); editSelChanged(); } } });
  }

  function cancelPending() {
    if (!S.pending) return;
    const p = S.pending;
    S.pending = null;
    if (p.type === 'piece') { change(s => { s.shapes = s.shapes.filter(x => !p.parts.some(q => q.id === x.id)); }, false, { outline: true }); setSelection([]); }
    if (p.type === 'instrument') change(s => { const n = getItem(s, p.key); if (n) { n.position = p.was.position; n.rotation = p.was.rotation; } }, false);
    vp.setPreviewLine(null);
    updateGizmo(); updateStatus();
  }

  function loopCutTarget(e) {
    const key = S.edit.key;
    const it = getItem(S.spec, key);
    const vpr = vp.viewportAt(e.clientX, e.clientY);
    if (S.pending.kind === 'fuselage') {
      const order = orderedRings(it);
      const T = fuselageTransform(it);
      let best = null;
      for (let j = 0; j + 1 < order.length; j++) {
        const a = vp.projectIn(T.toPlane([0, +order[j].y || 0, +order[j].z]), vpr);
        const b = vp.projectIn(T.toPlane([0, +order[j + 1].y || 0, +order[j + 1].z]), vpr);
        const dx = b.cx - a.cx, dy = b.cy - a.cy, L2 = dx * dx + dy * dy || 1;
        let t = ((e.clientX - a.cx) * dx + (e.clientY - a.cy) * dy) / L2;
        t = Math.max(0.05, Math.min(0.95, t));
        const d = Math.hypot(a.cx + dx * t - e.clientX, a.cy + dy * t - e.clientY);
        if (!best || d < best.d) best = { j, t: Math.round(t * 20) / 20, d };
      }
      if (!best || best.d > 200) return null;
      const ring = ringBetween(it, best.j, best.t);
      const n = clampSides(it.sides);
      const pts = ringOffsets(ring, n).map(o => T.toPlane([o[0], (+ring.y || 0) + o[1], ring.z + o[2]]));
      return { ...best, ring, pts, closed: true };
    }
    // Shape: the nearest edge, then its ring of edges across quads.
    const el = buildElements(S.spec, key);
    let best = null;
    for (const ed of el.edges) {
      const a = vp.projectIn(el.verts.get(ed.a).p, vpr), b = vp.projectIn(el.verts.get(ed.b).p, vpr);
      const d = segDist(e.clientX, e.clientY, a.cx, a.cy, b.cx, b.cy);
      if (!best || d < best.d) best = { d, a: ed.a, b: ed.b };
    }
    if (!best || best.d > 30) return null;
    if (editPipe()) {
      const a = vp.projectIn(el.verts.get(best.a).p, vpr), b = vp.projectIn(el.verts.get(best.b).p, vpr), dx = b.cx - a.cx, dy = b.cy - a.cy;
      const at = Math.max(0.05, Math.min(0.95, ((e.clientX - a.cx) * dx + (e.clientY - a.cy) * dy) / (dx * dx + dy * dy || 1)));
      return { point: best.a, at, edge: [best.a, best.b], pts: [el.verts.get(best.a).p, el.verts.get(best.b).p], closed: false };
    }
    const ringEdges = edgeRing(it, best.a, best.b);
    const pts = ringEdges.map(([a, b]) => vec.lerp(el.verts.get(a).p, el.verts.get(b).p, 0.5));
    return { edge: [best.a, best.b], pts, closed: pts.length > 2 };
  }

  function pendingHover(e) {
    if (S.pending.type === 'piece') {
      const p = S.pending; p.at = [e.clientX, e.clientY];
      p.frame ||= requestAnimationFrame(() => { p.frame = 0; if (S.pending === p) movePieceTo(...p.at, false); });
      return;
    }
    if (S.pending.type === 'instrument') {
      const p = S.pending; p.at = [e.clientX, e.clientY];
      p.frame ||= requestAnimationFrame(() => { p.frame = 0; if (S.pending === p) moveInstrumentTo(...p.at, false); });
      return;
    }
    if (S.pending.type === 'pipe') {
      const p = S.pending; p.at = [e.clientX, e.clientY];
      p.frame ||= requestAnimationFrame(() => { p.frame = 0; if (S.pending === p) pipeHover(p); });
      return;
    }
    if (S.pending.type !== 'loopcut') return;
    const t = loopCutTarget(e);
    S.pending.target = t;
    vp.setPreviewLine(t?.pts || null, t?.closed);
    const ro = $('#xf-readout');
    if (t && t.t != null) { ro.hidden = false; ro.innerHTML = `<b>Loop cut</b><span class="val">${Math.round(t.t * 100)}%</span><span class="muted">between ring ${t.j + 1} and ${t.j + 2} · click to cut · Esc cancels</span>`; }
    else if (t?.at != null) { ro.hidden = false; ro.innerHTML = '<b>Point between</b><span class="muted">click to add it · Esc cancels</span>'; }
    else if (t) { ro.hidden = false; ro.innerHTML = `<b>Loop cut</b><span class="muted">${t.pts.length} edges · click to cut · Esc cancels</span>`; }
    else ro.hidden = true;
  }

  async function pendingClick(e) {
    const p = S.pending;
    if (p.type === 'pipe') { pipeClick(p, e); return; }
    if (p.type === 'loopcut') {
      const t = loopCutTarget(e);
      $('#xf-readout').hidden = true;
      S.pending = null;
      vp.setPreviewLine(null);
      if (!t) { updateStatus(); updateGizmo(); return; }
      const key = S.edit.key;
      if (p.kind === 'fuselage') {
        let idx;
        change(s => { const it = getItem(s, key); it.rings.push(t.ring); idx = it.rings.length - 1; }, true);
        S.edit.mode = 'ring'; S.edit.sel = new Set([idx]); S.edit.active = idx;
        renderHeader(); editSelChanged();
        say('Ring added. G moves it, S scales it.');
      } else if (t.at != null) {
        let i;
        change(s => { i = addBetween(getItem(s, key), t.point, t.at); }, true);
        if (i > 0) { S.edit.sel = new Set([i]); S.edit.active = i; editSelChanged(); say('Point added. G moves it.'); }
      } else await shapeOp('loopcut', { edge: t.edge, cuts: 1, factor: 0.5 });
      updateStatus(); updateGizmo();
      return;
    }
    if (p.type === 'decal') {
      const hit = vp.pickSurface(e.clientX, e.clientY);
      if (!hit) { say('Click on the plane itself (its body or wings).'); return; }
      S.pending = null;
      const r4 = v => v.map(x => Math.round(x * 1e4) / 1e4);
      if (p.key) change(s => { const it = getItem(s, p.key); it.position = r4(hit.point); it.normal = r4(hit.normal); }, true);
      else {
        const w = 1;
        const d = { id: newId('decal'), name: p.name, image: p.image, position: r4(hit.point), normal: r4(hit.normal), rotation_deg: 0, width_m: w, height_m: Math.round(w * p.aspect * 1000) / 1000, depth_m: 0.5, opacity: 1, mirror: Math.abs(hit.point[0]) > 0.3 };
        let k;
        change(s => { k = addPart(s, 'decal', d); }, true, { outline: true });
        setSelection([k]);
        say('Decal placed. Set its size on the right; G moves it.', 6000);
      }
      updateStatus(); updateGizmo();
      return;
    }
    if (p.type === 'piece') {
      if (!movePieceTo(e.clientX, e.clientY, true)) { say('Click on the panel, or another part of the cockpit.'); return; }
      S.pending = null;
      updateStatus(); updateGizmo();
      if (e.shiftKey) addPiece(p.piece, p.text);
      else say('Placed. G moves it, S changes its size, Ctrl+Z takes it away.', 6000);
      return;
    }
    if (p.type === 'instrument') {
      if (!moveInstrumentTo(e.clientX, e.clientY, true)) { say('Click on the panel, or another part of the cockpit.'); return; }
      say('Placed. Ctrl+Z puts it back.');
      S.pending = null;
      updateStatus(); updateGizmo();
      return;
    }
    if (p.type === 'calibrate') {
      const hit = vp.pickReference(e.clientX, e.clientY);
      if (!hit || hit.id !== parseKey(p.key).id) { say('Click on the picture (look at it straight from its side).'); return; }
      p.pts.push(hit.point);
      if (p.pts.length === 1) { vp.setPreviewLine([hit.point, vec.add(hit.point, [0, 0.001, 0])]); say('Now click the second point.', 8000); updateStatus(); return; }
      vp.setPreviewLine(p.pts);
      S.pending = null;
      const measured = vec.len(vec.sub(p.pts[1], p.pts[0]));
      const v = await promptDialog({ title: 'How long is that in real life?', body: `The line is ${fmt(measured, 2)} m on the picture now. Type its real length in metres (for example the wingspan).`, label: 'Real length (m)', value: '', confirm: 'Set scale' });
      vp.setPreviewLine(null);
      const real = parseFloat(String(v || '').replace(',', '.'));
      if (Number.isFinite(real) && real > 0 && measured > 1e-4) {
        const k = real / measured;
        change(s => {
          const r = getItem(s, p.key);
          const a = p.pts[0];
          const c = r.center || [0, 0];
          const pa = r.view === 'side' ? [a[2], a[1]] : r.view === 'front' ? [a[0], a[1]] : [a[0], a[2]];
          r.width_m = Math.round((+r.width_m || 10) * k * 1e4) / 1e4;
          r.center = [pa[0] + (c[0] - pa[0]) * k, pa[1] + (c[1] - pa[1]) * k].map(x => Math.round(x * 1e4) / 1e4);
        }, true);
        say(`Scaled the picture by ${fmt(k, 3)}×. Now move it (G) so it lines up with your plane.`, 7000);
      }
      updateStatus(); updateGizmo();
    }
  }

  /** Gives the selected rings (or all of them) a cross-section: one of SECTIONS' ids, or points. */
  function applySection(section) {
    const key = S.edit?.key || S.active, f = getItem(S.spec, key);
    if (!f?.rings || !section) return;
    let rings = S.edit ? ringsOfSelection() : [];
    if (!rings.length) rings = f.rings.map((_, i) => i);
    rings = rings.filter(i => f.rings[i] && !isPointRing(f.rings[i]));
    if (!rings.length) { say('A tip has no cross-section. Select a ring with a size.'); return; }
    change(s => { const it = getItem(s, key); for (const i of rings) it.rings[i] = withSection(it.rings[i], section, it.sides); }, true);
    say(`${rings.length} ring${rings.length === 1 ? '' : 's'} changed.`);
  }

  /** The blended shoulders of the selected rings (or the whole body): the first one's numbers; null when none has them. */
  function shoulderRings() {
    const f = getItem(S.spec, S.edit?.key || S.active), picked = S.edit ? ringsOfSelection() : [];
    return (picked.length ? picked : (f?.rings || []).map((_, i) => i)).filter(i => f.rings[i]?.shoulders);
  }
  const shouldersNow = () => { const at = shoulderRings(); return at.length ? getItem(S.spec, S.edit?.key || S.active).rings[at[0]].shoulders : null; };
  function setShoulders(want, final) {
    const key = S.edit?.key || S.active, at = shoulderRings();
    change(s => { const it = getItem(s, key); for (const i of at) it.rings[i] = withShoulders(it.rings[i], want, it.sides); }, final, { inspector: false });
  }

  /** Where the selected rings stand (the first one's numbers); several can be leaned at once. */
  const standingRings = () => { const f = S.edit && getItem(S.spec, S.edit.key); return f?.rings ? ringsOfSelection().filter(i => f.rings[i] && !isPointRing(f.rings[i])) : []; };
  const poseNow = () => { const at = standingRings(), f = at.length && getItem(S.spec, S.edit.key); return f ? poseOf(f.rings[at[0]], f.sides) : null; };
  function setPose(want, final) {
    const key = S.edit.key, at = standingRings();
    change(s => { const it = getItem(s, key); for (const i of at) it.rings[i] = withPose(it.rings[i], want, it.sides); }, final, { inspector: false });
  }

  function copySection() {
    const f = getItem(S.spec, S.edit.key), r = f.rings[ringsOfSelection()[0]];
    if (!r || isPointRing(r)) { say('A tip has no cross-section. Select a ring with a size.'); return null; }
    copiedSection = r.shoulders ? { shoulders: { ...r.shoulders } } : sectionOf(r, f.sides);
    renderInspectorSoon();
    say('Copied the cross-section. Select other rings, here or in another plane, and press Paste.', 5000);
    return copiedSection;
  }

  async function keepSection() {
    const f = getItem(S.spec, S.edit.key), r = f.rings[ringsOfSelection()[0]];
    if (!r || isPointRing(r)) { say('A tip has no cross-section. Select a ring with a size.'); return; }
    const section = sectionOf(r, f.sides);
    const name = await promptDialog({ title: 'Keep this cross-section', label: 'Name', value: 'My cross-section', confirm: 'Keep it', body: 'You find it under the ready-made ones, in every plane.' });
    if (!name) return;
    try { const p = (await api.post('/api/parts', { name, section })).part; await loadMyParts(); renderInspectorSoon(); say(`Kept "${p.name}".`); } catch (e) { showError(e); }
  }

  /** The body keeps the selected ring's width all the way to its tail. */
  function straightBack() {
    const key = S.edit.key, f = getItem(S.spec, key), order = orderedRings(f), at = order.indexOf(f.rings[ringsOfSelection()[0]]);
    const behind = at < 0 ? [] : order.slice(at + 1).filter(r => !isPointRing(r) && Math.abs(r.width - order[at].width) > 1e-4);
    if (!behind.length) { say('The rings behind it are as wide already.'); return; }
    change(s => { const it = getItem(s, key), w = +order[at].width, rings = behind.map(r => f.rings.indexOf(r)); it.rings = it.rings.map((r, i) => (rings.includes(i) ? withWidth(r, w, it.sides) : r)); }, true);
    say(`${behind.length} ring${behind.length === 1 ? ' is' : 's are'} as wide as this one now. A pointed end stays pointed.`, 6000);
  }

  function blendRings() {
    const key = S.edit.key, f = getItem(S.spec, key), order = orderedRings(f);
    const at = ringsOfSelection().map(i => order.indexOf(f.rings[i])).filter(i => i >= 0 && !isPointRing(order[i])).sort((a, b) => a - b);
    const made = at.length > 1 ? blendSections(f, at[0], at[at.length - 1]) : null;
    if (!made?.size) { say('Select two rings with others between them.'); return; }
    change(s => { const it = getItem(s, key); it.rings = it.rings.map(r => made.get(r) || r); }, true);
    say(`${made.size} ring${made.size === 1 ? '' : 's'} between them changed.`);
  }

  // The nose and tail shapes put on last, by body, so their length and tip can be changed after the click.
  const endKey = (key, nose) => `${key}|${nose ? 'nose' : 'tail'}`;
  function endOf(nose, key = S.edit?.key || S.active) {
    const e = S.ends?.[endKey(key, nose)], f = getItem(S.spec, key);
    if (!e || !f?.rings) return null;
    const order = orderedRings(f), shoulder = nose ? order.length - e.kept : e.kept - 1;
    if (!order[shoulder] || Math.abs(order[shoulder].z - e.z) > 0.002 || Math.abs(endNow(f, nose, shoulder).length - e.length) > 0.002) return null;      // the body was changed since
    const back = order.map((r, i) => [i, `Ring ${i + 1} (${(+r.z).toFixed(1)} m)`]).filter(([i]) => (nose ? i >= shoulder && i < order.length - 1 : i <= shoulder && i > 0) && !isPointRing(order[i]));
    return { ...e, shoulder, starts: nose ? back : back.reverse() };
  }

  function shapeEnd(nose, want, final) {
    const key = S.edit?.key || S.active, f = getItem(S.spec, key), now = endOf(nose), o = { ...now, ...want };
    const r = withEnd(f, nose, o.id, { shoulder: o.shoulder ?? null, length: o.length ?? null, rise: o.rise ?? null });
    if (!r) { say('This body is too small for that. Give it at least two rings with a size.'); return; }
    if (S.edit) S.edit.sel = new Set();
    const open = nose ? 'open_nose' : 'open_tail';
    const kept = nose ? orderedRings(f).length - r.shoulder : r.shoulder + 1;
    S.ends = { ...S.ends, [endKey(key, nose)]: { id: o.id, kept, z: +orderedRings(f)[r.shoulder].z, length: r.length, rise: r.rise } };
    change(s => { const it = getItem(s, key); it.rings = r.rings; if (r.open) it[open] = r.open; else delete it[open]; }, final);
  }

  function setSides(n) {
    const key = S.edit?.key || S.active;
    change(s => {
      const it = getItem(s, key);
      // Custom rings are resampled so they keep their shape with the new number of points.
      it.rings = it.rings.map(r => {
        if (!Array.isArray(r.points) || r.points.length < 3) return r;
        if (r.shoulders) return withShoulders(r, {}, n);
        const flat = r.points.every(p => Math.abs(+p[2] || 0) < 1e-6), sized = clampSides(n);
        return { ...r, points: (flat ? fitted(r.points, sized) : resampleRing(r.points.map(p => [+p[0], +p[1], +p[2] || 0]), sized)).map(p => [p[0], p[1], p[2] || 0].map(v => Math.round(v * 1e5) / 1e5)) };
      });
      it.sides = n;
    }, true);
  }

  function insertRingAfter(n) {
    const key = S.edit?.key || S.active;
    const f = getItem(S.spec, key);
    const order = orderedRings(f);
    const nr = n + 1 < order.length ? ringBetween(f, n, 0.5) : { ...JSON.parse(JSON.stringify(order[n])), z: Math.round((order[n].z - 1) * 100) / 100 };
    change(s => { getItem(s, key).rings.push(nr); }, true);
  }

  function addEndRing(nose) {
    const key = S.edit?.key || S.active;
    const f = getItem(S.spec, key);
    const order = orderedRings(f);
    const ref = (nose ? order[0] : order[order.length - 1]) || { z: 0, y: 0, width: 1, height: 1, roundness: 1 };
    const nr = { ...JSON.parse(JSON.stringify(ref)), z: Math.round((ref.z + (nose ? 1 : -1)) * 100) / 100, width: ref.width * 0.7, height: ref.height * 0.7 };
    if (Array.isArray(nr.points)) nr.points = nr.points.map(p => [p[0] * 0.7, p[1] * 0.7, p[2] || 0]);
    change(s => { getItem(s, key).rings.push(nr); }, true);
  }

  // ------------------------------------------------------------ shape ops (on the server, where they're tested)

  async function shapeOp(op, params = {}) {
    const key = S.edit.key;
    const sh = getItem(S.spec, key);
    let selIds = [...S.edit.sel];
    // With X mirror on, the mirrored half of the selection takes part too.
    if (S.view.mirrorX && (op === 'extrude' || op === 'inset' || op === 'delete' || op === 'flip')) {
      const el = buildElements(S.spec, key);
      if (S.edit.mode === 'vert') for (const v of [...selIds]) { const p = mirrorPartner(el, sh, v); if (p != null && !selIds.includes(p)) selIds.push(p); }
      if (S.edit.mode === 'face') {
        const vsel = selectedVerts(el, 'face', new Set(selIds));
        const mv = new Set([...vsel].map(v => mirrorPartner(el, sh, v) ?? v));
        for (const f of el.faces) if (!selIds.includes(f.id) && f.verts.every(v => mv.has(v))) selIds.push(f.id);
      }
    }
    const mode = S.edit.mode;
    const selection = { mode, verts: mode === 'vert' ? selIds : [], edges: mode === 'edge' ? selIds.map(id => String(id).split('|').map(Number)) : [], faces: mode === 'face' ? selIds : [] };
    let r;
    try { r = await api.post('/api/shapes/op', { shape: { ...sh, recipe: null, ...pieceOf(sh) }, op, selection, params }); }
    catch (e) { showError(e); return; }
    const before = JSON.stringify(S.spec);
    const beforeSel = new Set(S.edit.sel);
    change(s => { setPiece(getItem(s, key), r.shape.vertices, r.shape.faces, r.shape); }, false);
    const rs = r.selection || {};
    const nextSel = mode === 'vert' ? rs.verts : mode === 'edge' ? (rs.edges || []).map(([a, b]) => (a < b ? `${a}|${b}` : `${b}|${a}`)) : rs.faces;
    S.edit.sel = new Set(nextSel || []);
    if (op === 'loopcut') { S.edit.mode = 'vert'; S.edit.sel = new Set(rs.verts || []); renderHeader(); }
    editSelChanged();
    if (r.note) say(r.note, 7000);
    if (r.motion?.length && (op === 'extrude' || op === 'inset')) {
      const motion = r.motion;
      const T = shapeTransform(getItem(S.spec, key));
      const o = vec.mul(motion.map(m => m.origin).reduce(vec.add, [0, 0, 0]), 1 / motion.length);
      const d = vec.norm(vec.mul(motion.map(m => m.dir).reduce(vec.add, [0, 0, 0]), 1 / motion.length));
      const pivot = T.toPlane(o), dirPlane = vec.sub(T.toPlane(vec.add(o, d)), pivot);
      const snapJson = JSON.stringify(S.spec);
      hideGizmo();
      const pos = lastMouse();
      S.modal = new Modal({
        vp, type: 'slide', pivot, x: pos.x, y: pos.y, label: op === 'extrude' ? 'Extrude' : 'Inset', snap: S.view.snap,
        slide: { dir: dirPlane, mode: op, max: op === 'inset' ? r.max_amount ?? null : null },
        readout: $('#xf-readout'),
        restore: () => { S.spec = JSON.parse(snapJson); },
        apply: opv => {
          const it = getItem(S.spec, key);
          const vs = pieceOf(it).vertices.map(v => [...v]);
          for (const m of motion) vs[m.v] = m.origin.map((c, i) => Math.round((c + m.dir[i] * opv.amount) * 1e5) / 1e5);
          setPiece(it, vs);
          changed(false, { inspector: false });
          return null;
        },
        done: ok => {
          S.modal = null;
          if (ok) changed(true);
          else { S.spec = JSON.parse(before); S.edit.sel = beforeSel; changed(false); editSelChanged(); }
          updateStatus(); updateGizmo();
        },
      });
      updateStatus();
    } else changed(true);
  }

  function mergeMenu(x, y) {
    const p = x != null ? { x, y } : lastMouse();
    showMenu(p.x, p.y, 'Merge', [
      { label: 'At centre', icon: 'merge', run: () => shapeOp('merge', { mode: 'center' }) },
      { label: 'At first', icon: 'merge', run: () => shapeOp('merge', { mode: 'first' }) },
      { label: 'At last', icon: 'merge', run: () => shapeOp('merge', { mode: 'last' }) },
      { label: 'By distance (1 mm)', icon: 'merge', run: () => shapeOp('merge_distance', { distance: 0.001 }) },
    ]);
  }

  // ------------------------------------------------------------ right-click menu

  function contextMenu(x, y) {
    if (S.modal || S.pending) return;
    if (inEdit()) {
      const k = editKind();
      const items = [
        { label: 'Move', icon: 'move', keys: firstKey('grab'), run: () => run('grab') },
        { label: 'Rotate', icon: 'rotate', keys: firstKey('rotate'), run: () => run('rotate') },
        { label: 'Scale', icon: 'scale', keys: firstKey('scale'), run: () => run('scale') },
        'sep',
      ];
      if (k === 'fuselage') items.push({ label: 'Extrude ring', icon: 'extrude', keys: firstKey('extrude'), run: () => run('extrude') }, { label: 'Loop cut', icon: 'loopcut', keys: firstKey('loopcut'), run: () => run('loopcut') },
        { label: 'Cross-section', icon: 'ring', sub: [...SECTIONS.map(x => ({ label: x.label, run: () => applySection(x.id) })), 'sep',
          { label: 'Copy', disabled: ringsOfSelection().length !== 1, run: () => copySection() }, { label: 'Paste', disabled: !copiedSection, run: () => applySection(copiedSection) },
          { label: 'Blend between the first and last', disabled: ringsOfSelection().length < 2, run: () => blendRings() }] },
        { label: 'Nose shape', icon: 'body', sub: ENDS.map(e => ({ label: e.label, run: () => shapeEnd(true, { id: e.id }, true) })) },
        { label: 'Tail shape', icon: 'body', sub: ENDS.map(e => ({ label: e.tail || e.label, run: () => shapeEnd(false, { id: e.id }, true) })) },
        { label: 'Delete ring', icon: 'trash', keys: firstKey('delete'), run: () => run('delete') },
        { label: `Smooth the body: ${['off', '×2', '×4', '×8'][+getItem(S.spec, S.edit.key).smooth || 0]}`, icon: 'smooth', keys: firstKey('smoothBody'), run: () => run('smoothBody') });
      if (editPipe()) items.push({ label: 'Add a point at this end', icon: 'extrude', keys: firstKey('extrude'), run: () => run('extrude') }, { label: 'Add a point between', icon: 'loopcut', keys: firstKey('loopcut'), run: () => run('loopcut') },
        { label: 'Delete points', icon: 'trash', keys: firstKey('delete'), run: () => run('delete') });
      else if (k === 'shape') items.push({ label: 'Extrude', icon: 'extrude', keys: firstKey('extrude'), run: () => run('extrude') }, { label: 'Inset', icon: 'inset', keys: firstKey('inset'), run: () => run('inset') },
        { label: 'Loop cut', icon: 'loopcut', keys: firstKey('loopcut'), run: () => run('loopcut') }, { label: 'Merge', icon: 'merge', keys: firstKey('merge'), sub: [
          { label: 'At centre', run: () => shapeOp('merge', { mode: 'center' }) }, { label: 'At first', run: () => shapeOp('merge', { mode: 'first' }) },
          { label: 'At last', run: () => shapeOp('merge', { mode: 'last' }) }, { label: 'By distance', run: () => shapeOp('merge_distance', { distance: 0.001 }) }] },
        { label: 'Subdivide', icon: 'smooth', run: () => run('subdivideApply') }, { label: 'Make faces point outwards', icon: 'refresh', keys: firstKey('recalc'), run: () => run('recalc') },
        { label: 'Flip faces', icon: 'mirror', run: () => run('flip') },
        { label: 'Round these edges', icon: 'smooth', run: () => run('roundEdges') },
        getItem(S.spec, S.edit.key).recipe?.round ? { label: 'Keep these edges sharp', icon: 'edge', run: () => run('sharpEdges') } : null,
        { label: 'Delete', icon: 'trash', keys: firstKey('delete'), sub: [{ label: 'Vertices', run: () => shapeOp('delete', { what: 'verts' }) }, { label: 'Edges', run: () => shapeOp('delete', { what: 'edges' }) }, { label: 'Faces', run: () => shapeOp('delete', { what: 'faces' }) }] });
      if (k === 'wing') items.push({ label: 'Sweep', icon: 'wing', run: () => run('wingSweep') }, { label: 'Dihedral', icon: 'wing', run: () => run('wingDihedral') }, { label: 'Twist', icon: 'rotate', run: () => run('wingTwist') });
      items.push('sep', { label: 'Select all', keys: firstKey('selectAll'), run: () => run('selectAll') }, { label: 'Select none', keys: firstKey('selectNone'), run: () => run('selectNone') },
        { label: S.view.prop ? 'Proportional editing: on' : 'Proportional editing: off', icon: 'prop', keys: firstKey('prop'), run: () => run('prop') },
        { label: 'Back to Object mode', icon: 'edit', keys: firstKey('toggleEdit'), run: () => run('toggleEdit') });
      showMenu(x, y, `Edit · ${itemName(S.spec, S.edit.key)}`, items);
      return;
    }
    // Object mode: right-clicking a part selects it first (like the outliner).
    const hit = vp.pickObject(x, y);
    if (hit && !S.selected.includes(hit.key)) setSelection([hit.key]);
    const any = S.selected.some(k => k !== 'plane');
    const k = S.active;
    const it = k ? getItem(S.spec, k) : null;
    const items = any ? [
      { label: 'Move', icon: 'move', keys: firstKey('grab'), run: () => run('grab') },
      { label: 'Put on the skin', icon: 'magnet', keys: firstKey('onSkin'), disabled: !C.onSkin.enabled(), run: () => run('onSkin') },
      { label: 'Lay flat on the skin', icon: 'magnet', keys: firstKey('layOn'), disabled: !C.layOn.enabled(), run: () => run('layOn') },
      k?.startsWith('engine:') ? { label: 'Select its nozzle and parts too', icon: 'select', run: () => selectEngineParts() } : null,
      { label: 'Rotate', icon: 'rotate', keys: firstKey('rotate'), run: () => run('rotate') },
      { label: 'Scale', icon: 'scale', keys: firstKey('scale'), run: () => run('scale') },
      'sep',
      editModes(S.spec, k) ? { label: 'Edit mode', icon: 'edit', keys: firstKey('toggleEdit'), run: () => run('toggleEdit') } : null,
      isFixedMesh(k) ? { label: 'Make editable', icon: 'cube', run: () => run('makeEditable') } : null,
      combinable() ? { label: 'Join or cut', icon: 'merge', sub: Object.entries(COMBINE).map(([op, o]) => ({ label: o.label, title: o.hint, run: () => run(`combine-${op}`) })) } : null,
      makeable().length ? { label: 'Make it work as', icon: 'wing', sub: [...PARTS.map(([id, label]) => ({ label, run: () => makePart(id) })), 'sep', ...CONTROLS.map(([id, label]) => ({ label, run: () => makePart(id) })), 'sep', { label: 'A body made of rings', run: () => makePart('body') }, { label: 'What their names say (all of them)', run: () => makePart('all') }] } : null,
      partUnder(S.spec, it) ? { label: `Select "${itemName(S.spec, partUnder(S.spec, it))}"`, icon: 'select', run: () => setSelection([partUnder(S.spec, it)]) } : null,
      { label: 'Duplicate', icon: 'copy', keys: firstKey('duplicate'), disabled: !C.duplicate.enabled(), run: () => run('duplicate') },
      it && 'mirror' in it ? { label: it.mirror ? 'Mirror: on (×2)' : 'Mirror: off', icon: 'mirror', run: () => run('mirrorPart') } : null,
      { label: 'Keep in My parts…', icon: 'save', disabled: !keepable().length, run: () => keepPart() },
      { label: 'Rename', icon: 'edit', keys: firstKey('rename'), disabled: !C.rename.enabled(), run: () => run('rename') },
      { label: 'Hide', icon: 'eyeOff', keys: firstKey('hide'), run: () => run('hide') },
      { label: 'Frame selected', icon: 'frame', keys: firstKey('frameSel'), run: () => run('frameSel') },
      'sep',
      { label: 'Delete', icon: 'trash', keys: firstKey('delete'), run: () => run('delete') },
    ] : [
      { label: 'Add', icon: 'plus', keys: firstKey('add'), run: () => addMenu(x, y) },
      { label: 'Select all', icon: 'select', keys: firstKey('selectAll'), run: () => run('selectAll') },
      { label: 'Show everything', icon: 'eye', keys: firstKey('unhide'), run: () => run('unhide') },
      { label: 'Frame all', icon: 'frame', keys: firstKey('frameAll'), run: () => run('frameAll') },
      'sep',
      { label: 'View', icon: 'cube', sub: [
        { label: 'Top', keys: firstKey('viewTop'), run: () => vp.setView('top') }, { label: 'Front', keys: firstKey('viewFront'), run: () => vp.setView('front') },
        { label: 'Right', keys: firstKey('viewRight'), run: () => vp.setView('right') }, { label: 'Perspective / ortho', keys: firstKey('ortho'), run: () => vp.toggleOrtho() },
        { label: 'Cockpit view', keys: firstKey('viewCockpit'), disabled: !S.spec.cockpit, run: () => run('viewCockpit') },
        { label: S.view.eye === false ? 'Show the pilot\'s-eye picture' : 'Hide the pilot\'s-eye picture', disabled: !S.spec.cockpit, run: () => run('eyePicture') },
        { label: 'Quad view', keys: firstKey('quad'), run: () => run('quad') }] },
      { label: 'Keyboard and mouse…', icon: 'help', keys: firstKey('help'), run: () => run('help') },
    ];
    showMenu(x, y, any ? (S.selected.length > 1 ? `${S.selected.length} parts` : itemName(S.spec, k)) : 'Plane', items);
  }

  // ------------------------------------------------------------ whole-plane tools

  async function autoGear() {
    try {
      const r = await withMeshSet(() => api.post('/api/autogear', { spec: S.spec, mesh_set: S.meshSet }));
      change(s => { s.gear = r.gear; }, true, { outline: true });
      setSelection(r.gear.map(g => keyOf('gear', g.id)));
      toast('Placed a nose wheel and two main wheels under the plane.', { kind: 'good' });
    } catch (e) { showError(e); }
  }

  function resizePlane(f) {
    const r = v => Math.round(v * 1000) / 1000;
    const sc = a => a && a.map(v => r(v * f));
    change(s => {
      for (const fu of s.fuselages || []) {
        if (fu.kind === 'mesh') {
          const c = meshCenter(S.sourceMeshes[fu.mesh_index]?.vertices || []);
          const o = fu.position || [0, 0, 0];
          fu.position = o.map((v, i) => r(v * f + (f - 1) * c[i]));
          fu.scale = r((fu.scale || 1) * f);
        } else {
          fu.position = sc(fu.position || [0, 0, 0]);
          fu.rings = (fu.rings || []).map(x => ({ ...x, z: r(x.z * f), y: r((x.y || 0) * f), width: r(x.width * f), height: r(x.height * f), ...(Array.isArray(x.points) ? { points: x.points.map(p => p.map(v => r(v * f))) } : {}) }));
        }
      }
      for (const sh of s.shapes || []) { sh.position = sc(sh.position || [0, 0, 0]); sh.scale = (sh.scale || [1, 1, 1]).map(v => r(v * f)); if (sh.recipe) { resizeSteps(sh, f); bakePipe(sh); } }
      for (const w of s.wings || []) {
        if (w.kind === 'panels') {
          const c = panelsPivot(w.panels || []);
          const o = w.offset || [0, 0, 0];
          w.offset = o.map((v, i) => r(v * f + (f - 1) * c[i]));
          w.scale = r((w.scale || 1) * f);
        } else { w.root = sc(w.root); w.span = r(w.span * f); w.root_chord = r(w.root_chord * f); w.tip_chord = r(w.tip_chord * f); sizeStations(w, f); }
      }
      for (const e of s.engines || []) e.position = sc(e.position);
      for (const g of s.gear || []) { g.position = sc(g.position); g.strut_length = r(g.strut_length * f); g.wheel_radius = r(g.wheel_radius * f); }
      for (const h of s.hardpoints || []) h.position = sc(h.position);
      for (const t of s.tanks || []) { t.position = sc(t.position); t.kg = Math.round((+t.kg || 0) * f ** 3); }
      for (const g of s.guns || []) g.position = sc(g.position);
      for (const n of s.instruments || []) n.position = sc(n.position);
      for (const l of s.lights || []) l.position = sc(l.position);
      for (const o of s.openings || []) { o.position = sc(o.position); for (const k of ['width_m', 'height_m', 'frame_m', 'depth_m', 'spacing_m']) if (o[k]) o[k] = r(o[k] * f); }
      if (s.cockpit) { s.cockpit.position = sc(s.cockpit.position); if (Array.isArray(s.cockpit.eye)) s.cockpit.eye = sc(s.cockpit.eye); }
      learnRecipes();              // everything grew alike: the copies are where they belong
    }, true, { outline: true });
    vp.frameBox(null);
    toast(`Resized the plane by ${f}×.`, { action: { label: 'Undo', run: undo } });
  }

  // ------------------------------------------------------------ analysis, readouts and click-to-fix checks

  // "Automatic" took another stock plane: say so, with the old one a tap away.
  const builtOn = {}; let closeBuiltOn = null;
  function sayBuiltOn(a) {
    const said = followBuiltOn(builtOn, S.spec.donor, a?.donor);
    if (!said || guide) return;
    closeBuiltOn?.(); closeBuiltOn = null;
    if (said.to) closeBuiltOn = toast(`Now built on the ${donorName(said.to)}: its landing gear, weapon mounts, radar and sounds come with it.`, { timeout: 12000,
      action: { label: `Keep the ${donorName(said.from)}`, run: () => { change(s => { s.donor = said.from; }); renderInspector_(); } } });
  }

  let analyzeSeq = 0;
  const analyzeSoon = debounce(async () => {
    const seq = ++analyzeSeq, finished = JSON.stringify(S.spec) === S.current;
    try {
      const a = await withMeshSet(() => api.post('/api/analyze', { spec: S.spec, mesh_set: S.meshSet }));
      if (seq !== analyzeSeq || S.destroyed) return;
      const first = !S.analysis;
      S.analysis = a; if (finished) S.worked = S.current;
      coversSoon();
      fitStockCockpit(a?.flight?.stock_cockpit);
      vp.setAnalysis(a);
      showDrawn();
      sayBuiltOn(a);
      numbers.arrived(a, finished);
      guide?.arrived();
      if (!$('#checks').hidden) renderChecks();
      if (first) renderInspector_();
      else for (const el of $('#inspector').querySelectorAll('.live')) el.refresh?.(a);
    } catch (e) {
      if (seq === analyzeSeq) $('#readouts').innerHTML = `<div class="notice bad" style="flex:1">${icon('warn')}<div>Couldn't update the numbers: ${esc(e.message)}</div></div>`;
    }
  }, 140);

  async function withMeshSet(fn) {
    try { return await fn(); }
    catch (e) {
      if (e.status === 409 && /mesh_set_unknown/.test(e.message)) {
        const r = await api.post('/api/meshsets', { meshes: S.sourceMeshes });
        S.meshSet = r.mesh_set;
        return await fn();
      }
      throw e;
    }
  }

  // The six numbers under the view, their arrows and cards (builder/numbersbar.js).
  const numbers = numbersBar({
    bar: $('#readouts'), over: $('#checks').parentElement, spec: () => S.spec, analysis: () => S.analysis, say,
    tryOn: spec => withMeshSet(() => api.post('/api/analyze', { spec, mesh_set: S.meshSet })),
    change: run => change(run, true, { outline: true }),
    show: key => { setSelection([key]); if (key !== 'plane') frameSelected(); },
    balanceTip: balanceMove,
    checksOpen: () => !$('#checks').hidden, toggleChecks,
  });
  function renderReadouts() {
    if (!S.analysis) return;
    numbers.render();
    if (!$('#checks').hidden) renderChecks();
  }

  /** Moving the main wing so that the plane balances: { title, key, goal (the margin aimed at, %), run(spec) }, or null when it does already or can't. `times`: that much of the first guess. */
  function balanceMove(times = 1) {
    const f = S.analysis?.flight; if (!(f?.mean_chord_m > 0) || f.hover) return null;
    const sm = f.static_margin_percent, target = sm > 25 ? 15 : 8;
    if (sm >= 3 && sm <= 25) return null;
    // Moving the wing also moves some weight, so it takes about 1.6 times the naive distance.
    const dz = Math.round(((target - sm) / 100) * f.mean_chord_m * 1.6 * times * 100) / 100;
    // The main wing only: the tail stays put, so the neutral point moves much more than the weight.
    const w = mainWing(S.spec);
    if (Math.abs(dz) < 0.01 || !w) return null;
    const key = keyOf('wing', w.id);
    return { goal: target, title: `Move the ${(w.name || 'wing').toLowerCase()} ${dz > 0 ? 'back' : 'forward'} ${fmt(Math.abs(dz), 2)} m`, key,
      run: s => applyToPart(s, key, JSON.parse(JSON.stringify(getItem(s, key))), { type: 'translate', d: [0, 0, -dz] }, { sourceMeshes: S.sourceMeshes }) };
  }

  /** A one-click fix for a flight check, when there is one: { label, run }. */
  function fixFor(c) {
    const m = c.message;
    const a = S.analysis;
    const add = (kind, item, label) => ({ label, run: () => { let k; change(s => { k = addPart(s, kind, item); }, true, { outline: true }); setSelection([k]); } });
    const addSurface = (w, surf, label) => ({ label, run: () => { change(s => { const it = getItem(s, keyOf('wing', w.id)); it.surfaces = [...(it.surfaces || []), surf]; }, true); setSelection([keyOf('wing', w.id)]); } });
    if (/no wings/.test(m)) return add('wing', D.wing(a), 'Add a wing');
    if (/no engine/.test(m)) return add('engine', D.jet(a), 'Add a jet');
    if (/no cockpit/.test(m)) return add('cockpit', D.cockpit(a), 'Add a cockpit');
    if (/no fin|controls yaw/.test(m)) {
      const fin = (S.spec.wings || []).find(w => w.vertical && w.kind !== 'panels');
      if (fin && /controls yaw/.test(m)) return addSurface(fin, { type: 'rudder', edge: 'trailing', from_pct: 0, to_pct: 100, chord_pct: 35 }, 'Add a rudder');
      return add('wing', D.fin(a), 'Add a fin');
    }
    if (/controls pitch/.test(m)) {
      const tail = (S.spec.wings || []).find(w => !w.vertical && w.kind !== 'panels' && /tail|stab/i.test(w.name));
      if (tail) return addSurface(tail, { type: 'elevator', edge: 'trailing', from_pct: 0, to_pct: 100, chord_pct: 35 }, 'Add an elevator');
      return add('wing', D.tailplane(a), 'Add a tailplane');
    }
    if (/controls roll/.test(m)) {
      const w = mainWing(S.spec);
      if (w && w.kind !== 'panels') return addSurface(w, { type: 'aileron', edge: 'trailing', from_pct: 60, to_pct: 95, chord_pct: 25 }, 'Add ailerons');
    }
    if (/landing gear|three wheels|last wheels stand/.test(m)) return { label: 'Auto-place gear', run: autoGear };
    if (/neutral point|unstable|Unstable|Very stable/.test(m) && a?.flight?.mean_chord_m > 0) {
      const b = balanceMove(); if (!b) return null;
      return { label: b.title, run: () => { change(b.run, true); setSelection([b.key]); say('Moved the wing. The numbers update in a moment; click again if it needs more.'); } };
    }
    if (/pitch reach/.test(m)) {
      // Builder tails: deeper elevators across the whole span. Converted tails: the tail panels 15 % larger.
      const pitchTypes = new Set(['elevator', 'elevon', 'ruddervator']);
      const param = (S.spec.wings || []).filter(w => w.kind !== 'panels' && (w.surfaces || []).some(sf => pitchTypes.has(sf.type)));
      if (param.length) return { label: 'Enlarge the elevator', run: () => {
        change(s => { for (const t of param) { const it = getItem(s, keyOf('wing', t.id)); it.surfaces = (it.surfaces || []).map(sf => pitchTypes.has(sf.type) ? { ...sf, chord_pct: Math.min(60, Math.round((+sf.chord_pct || 30) * 1.35)), from_pct: 0, to_pct: 100 } : sf); } }, true);
        setSelection([keyOf('wing', param[0].id)]);
        say('Made the elevator deeper and full span. The numbers update in a moment; click again if it needs more.');
      } };
      const pitchesPanel = p => (p.inputs || []).some(i => i.axis === 'pitch') || (p.surfaces || []).some(sf => (sf.inputs || []).some(i => i.axis === 'pitch'));
      const tails = (S.spec.wings || []).filter(w => w.kind === 'panels' && (w.panels || []).some(p => pitchesPanel(p) && Math.abs((p.up || [0, 1, 0])[1]) > 0.7));
      if (tails.length) return { label: 'Enlarge the tail 15%', run: () => {
        change(s => { for (const t of tails) { const it = getItem(s, keyOf('wing', t.id)); it.scale = Math.round((+it.scale || 1) * 1.15 * 1000) / 1000; } }, true);
        setSelection([keyOf('wing', tails[0].id)]);
        say('Made the tail 15 % larger. The numbers update in a moment; click again if it needs more.');
      } };
    }
    if (/blocks the view/.test(m) && S.spec.cockpit) {
      // The eye buried in the body: raise it 25 cm at a time and look from it.
      return { label: 'Raise the eye 25 cm', run: () => {
        change(s => {
          const c = s.cockpit;
          const eye = Array.isArray(c.eye) ? c.eye : [c.position[0], c.position[1] + 0.7, c.position[2]];
          c.eye = [eye[0], Math.round((eye[1] + 0.25) * 1000) / 1000, eye[2]];
        }, true);
        setSelection(['cockpit:cockpit']);
        cockpitView();
        say('Raised the eye 25 cm and switched to the cockpit view. Click again if the view is still blocked, or move the eye in the cockpit panel.');
      } };
    }
    if (/No hardpoints/.test(m)) return add('hardpoint', D.hardpoint(a), 'Add a pair of hardpoints');
    if (/runway to take off/.test(m) && c.level === 'warning') { const e = (S.spec.engines || [])[0]; if (e) return { label: 'Select the engine', run: () => setSelection([keyOf('engine', e.id)]) }; }
    if (/Underpowered/.test(m)) { const e = (S.spec.engines || [])[0]; if (e) return { label: 'Select the engine', run: () => setSelection([keyOf('engine', e.id)]) }; }
    if (/wing loading|Stall speed/.test(m)) { const w = mainWing(S.spec); if (w) return { label: 'Select the wing', run: () => setSelection([keyOf('wing', w.id)]) }; }
    return null;
  }

  // ---- performance estimate (FlightModel's Performance: half fuel, no weapons)
  const kmh = ms => `${fmt(ms * 3.6, 0)} km/h`;
  const ceilingText = m => (m >= 20000 ? '20,000+ m' : `${fmt(m, 0)} m`);
  // ---- helicopters (FlightModel's Hover estimate)
  function hoverSection(h) {
    const row = (k, v) => `<dt>${esc(k)}</dt><dd class="num">${v}</dd>`;
    const torque = { tail: 'tail rotor', fan: 'ducted fan', notar: 'NOTAR tail', rotors: 'the rotors turning opposite ways', none: 'nothing' }[h.anti_torque] || h.anti_torque;
    return `<div class="perf"><h4 class="label-caps">Helicopter (estimate)</h4><dl class="perf-grid">
        ${row('Layout', `${esc(h.layout)} main rotor${h.layout === 'single' ? '' : 's'}, torque cancelled by ${esc(torque)}`)}
        ${row('Hover', `${fmt(h.hover_power_kw, 0)} kW of ${fmt(h.power_kw, 0)} kW (×${fmt(h.power_margin, 2)})`)}
        ${row('Hover ceiling', `${fmt(h.hover_ceiling_m, 0)} m`)}
        ${row('Top speed', h.top_speed_ms > 0 ? `${kmh(h.top_speed_ms)} (limited by ${esc(h.top_speed_limit)})` : '–')}
        ${row('Climb straight up', `${fmt(h.vertical_climb_ms, 1)} m/s`)}
        ${row('Disc loading', `${fmt(h.disc_loading_nm2, 0)} N/m² over ${fmt(h.disc_area_m2, 1)} m²`)}
        ${row('Tip speed', `${fmt(h.tip_speed_ms, 0)} m/s`)}
        ${row('Blade loading', fmt(h.blade_loading, 3))}
        ${h.tail_thrust_needed_n > 0 ? row('Tail push', `${fmt(h.tail_thrust_n, 0)} N of ${fmt(h.tail_thrust_needed_n, 0)} N needed at full power`) : ''}
      </dl><p class="faint small">${esc(h.note)} Weight ${fmtKg(h.mass_kg)}.</p></div>`;
  }

  function performanceSection(p) {
    if (S.analysis?.flight?.hover) return hoverSection(S.analysis.flight.hover);
    if (!p) return '';
    if (!(p.top_speed_sea_level_ms > 0)) return p.note ? `<p class="muted small">${esc(p.note)}</p>` : '';
    const row = (k, v) => `<dt>${esc(k)}</dt><dd class="num">${v}</dd>`;
    return `<div class="perf"><h4 class="label-caps">Performance (estimate)</h4><dl class="perf-grid">
        ${row('Top speed near the ground', kmh(p.top_speed_sea_level_ms) + (p.top_speed_dry_ms > 0 ? ` (${kmh(p.top_speed_dry_ms)} without afterburner)` : ''))}
        ${row('Top speed at its best height', `${kmh(p.top_speed_ms)}, Mach ${fmt(p.top_speed_mach, 2)} at ${fmt(p.top_speed_altitude_m, 0)} m`)}
        ${row('Best climb', `${fmt(p.climb_rate_ms, 0)} m/s at ${kmh(p.best_climb_speed_ms)}`)}
        ${row('Ceiling', ceilingText(p.ceiling_m))}
        ${p.range_km > 0 ? row('Range', `${fmt(p.range_km, 0)} km at ${kmh(p.range_speed_ms)}, ${fmt(p.range_altitude_m, 0)} m up`) + row('Stays up for', p.endurance_min >= 90 ? `${fmt(p.endurance_min / 60, 1)} hours at its thriftiest` : `${fmt(p.endurance_min, 0)} minutes at its thriftiest`) : ''}
        ${row('Sustained turn', `${fmt(p.sustained_turn_deg_s, 1)}°/s at ${kmh(p.sustained_turn_speed_ms)} (${fmt(p.sustained_turn_g, 1)} g)`)}
        ${S.analysis?.signature ? row('Seen by a fighter\'s radar', `${fmt(S.analysis.signature.front_km, 0)} km from the front, ${fmt(S.analysis.signature.side_km, 0)} km from the side`) : ''}
        ${row('Fastest turn for a moment', `${fmt(p.instant_turn_deg_s, 1)}°/s at ${kmh(p.corner_speed_ms)} (corner speed)`)}
      </dl><p class="faint small">${esc(p.note)} Weight ${fmtKg(p.mass_kg)}, g limit ${fmt(p.g_limit, 1)}.</p></div>`;
  }

  // ---- the area rule (Core's AreaRule): the plane's area along its length, and what it costs near the speed of sound
  const smoothWord = r => (r <= 1.6 ? 'very smooth' : r <= 2.6 ? 'smooth' : r <= 4.5 ? 'fair' : 'bumpy');
  function areaSection(r, p) {
    if (!r?.z?.length || !(p?.top_speed_mach > 0.75)) return '';
    return `<div class="perf area-rule"><h4 class="label-caps">Drag near the speed of sound (area rule)</h4>
        <div class="area-legend" aria-hidden="true"><span><i class="whole"></i>Whole plane</span><span><i class="body"></i>Body alone</span><span><i class="ideal"></i>Smoothest shape</span></div>
        <div class="area-plot"></div>
        <p class="small">Shock drag is <strong class="num">${fmt(r.rating, 1)}×</strong> that of the smoothest shape with the same length and volume: ${smoothWord(r.rating)}.${r.tip ? ` ${esc(r.tip)}` : ''}</p></div>`;
  }

  /** The area curve: nose on the left, with a crosshair that also shows the slice on the plane. */
  function drawArea(host, r) {
    const W = 360, H = 128, L = 38, R = 6, T = 8, B = 20, nose = r.z[0], len = r.length_m;
    const top = Math.max(...r.total, ...r.ideal) * 1.06, step = [0.1, 0.2, 0.5, 1, 2, 5, 10, 20, 50].find(s => top / s <= 4) || 100;
    const X = z => L + ((nose - z) / len) * (W - L - R), Y = a => H - B - (a / top) * (H - T - B);
    const line = a => r.z.map((z, i) => `${i ? 'L' : 'M'}${X(z).toFixed(1)} ${Y(a[i]).toFixed(1)}`).join('');
    const fill = a => `${line(a)}L${X(r.z[r.z.length - 1]).toFixed(1)} ${Y(0)}L${X(nose)} ${Y(0)}Z`;
    let grid = '';
    for (let v = 0; v <= top; v += step) grid += `<line class="grid${v ? '' : ' base'}" x1="${L}" x2="${W - R}" y1="${Y(v)}" y2="${Y(v)}"/><text x="${L - 5}" y="${Y(v) + 3}" text-anchor="end">${+v.toFixed(1)}${v + step > top ? ' m²' : ''}</text>`;
    const mStep = [1, 2, 5, 10, 20, 50].find(s => len / s <= 6) || 100;
    for (let m = 0; m <= len; m += mStep) grid += `<text x="${X(nose - m)}" y="${H - 6}" text-anchor="middle">${m}${m ? '' : ' m'}</text>`;
    const bump = r.tip ? r.z.indexOf(r.bump_z) : -1;
    host.innerHTML = `<svg viewBox="0 0 ${W} ${H}" tabindex="0" role="img" aria-label="Area along the plane, nose on the left. Largest ${fmt(r.max_area_m2, 1)} square metres. Left and right arrows step through it.">${grid}
      <path class="body" d="${fill(r.body)}"/><path class="wash" d="${fill(r.total)}"/><path class="ideal" d="${line(r.ideal)}"/><path class="whole" d="${line(r.total)}"/>
      ${bump >= 0 ? `<circle class="bump" cx="${X(r.z[bump])}" cy="${Y(r.total[bump])}" r="4"/>` : ''}<line class="cross" y1="${T}" y2="${H - B}" x1="0" x2="0" hidden/></svg><div class="area-tip" hidden></div>`;
    const svg = host.querySelector('svg'), cross = svg.querySelector('.cross'), tip = host.querySelector('.area-tip');
    let at = -1;
    const show = i => {
      at = i;
      const z = r.z[i], x = X(z);
      cross.removeAttribute('hidden'); cross.setAttribute('x1', x); cross.setAttribute('x2', x);
      const row = (cls, v, name) => `<div><i class="${cls}"></i><strong class="num">${fmt(v, 2)} m²</strong> <span>${name}</span></div>`;
      tip.innerHTML = `<div class="faint">${fmt(nose - z, 1)} m behind the nose</div>${row('whole', r.total[i], 'whole plane')}${row('body', r.body[i], 'body')}${row('ideal', r.ideal[i], 'smoothest')}`;
      tip.hidden = false;
      tip.style.left = `${(x / W) * 100}%`;
      tip.classList.toggle('left', x > W * 0.55);
      const b = vp.bounds;
      if (b) vp.setPreviewLine([[b.min.x, b.min.y, z], [b.max.x, b.min.y, z], [b.max.x, b.max.y, z], [b.min.x, b.max.y, z]], true, vp.colors.blue);
    };
    const hide = () => { at = -1; cross.setAttribute('hidden', ''); tip.hidden = true; vp.setPreviewLine(null); };
    svg.addEventListener('pointermove', e => {
      const box = svg.getBoundingClientRect(), z = nose - (((e.clientX - box.left) / box.width) * W - L) / (W - L - R) * len;
      let best = 0;
      r.z.forEach((v, i) => { if (Math.abs(v - z) < Math.abs(r.z[best] - z)) best = i; });
      if (best !== at) show(best);
    });
    svg.addEventListener('pointerleave', hide);
    svg.addEventListener('blur', hide);
    svg.addEventListener('keydown', e => {
      if (e.key !== 'ArrowLeft' && e.key !== 'ArrowRight') return;
      e.preventDefault(); e.stopPropagation();
      show(Math.max(0, Math.min(r.z.length - 1, at < 0 ? Math.round(r.z.length / 2) : at + (e.key === 'ArrowRight' ? 1 : -1))));
    });
  }

  function renderChecks() {
    const a = S.analysis;
    const box = $('#checks');
    if (!a) return;
    const order = { problem: 0, warning: 1, note: 2, good: 3 };
    const checks = [...a.flight.checks].sort((x, y) => order[x.level] - order[y.level]);
    const ic = l => icon(l === 'good' ? 'checkCircle' : l === 'note' ? 'info' : l === 'warning' ? 'warn' : 'xCircle');
    const fixes = [], noteButton = fx => fx ? `<button type="button" class="btn small fix" data-fix="${fixes.push(fx) - 1}">${icon('fix', 'sm')}${esc(fx.label)}</button>` : '';
    const rows = checks.map(c => {
      const fx = c.level !== 'good' && (c.level !== 'note' || /pitch reach/.test(c.message)) ? fixFor(c) : null;
      return { level: c.level, html: `<li class="${c.level}">${ic(c.level)}<span class="grow">${esc(c.message)}</span>${noteButton(fx)}</li>` };
    }).concat(a.notes.map((n, i) => {
      const level = n.level === 'warning' ? 'warning' : 'note';
      return { level, html: `<li class="${level}">${ic(level)}<span class="grow">${n.item_id ? `<button type="button" class="note-link" data-note="${i}">${esc(n.message)}</button>` : esc(n.message)}</span>${noteButton(noteFix(n))}</li>` };
    }));
    // What is wrong comes first, with its buttons, before the long part with numbers and remarks.
    const wrong = rows.filter(r => order[r.level] < 2).sort((x, y) => order[x.level] - order[y.level]), rest = rows.filter(r => order[r.level] >= 2);
    box.innerHTML = `<h3>Flight check <button type="button" class="icon-btn" aria-label="Close">${icon('x')}</button></h3>
      ${wrong.length ? `<ul class="checks wrong">${wrong.map(r => r.html).join('')}</ul>` : ''}
      ${performanceSection(a.flight.performance)}${areaSection(a.flight.area, a.flight.performance)}
      ${takeoffSection(fixes)}
      <ul class="checks">${rest.map(r => r.html).join('')}</ul>
      ${gameSection()}
      <p class="faint small" style="margin-top:8px">Estimates from the shape, not a flight simulation. The real test is flying it.</p>`;
    box.querySelector('h3 button').onclick = toggleChecks;
    const plot = box.querySelector('.area-plot');
    if (plot) drawArea(plot, a.flight.area);
    box.querySelectorAll('[data-fix]').forEach(b => b.onclick = () => fixes[+b.dataset.fix].run());
    box.querySelectorAll('[data-note]').forEach(b => b.onclick = () => {
      const n = a.notes[+b.dataset.note];
      const kind = Object.keys(LISTS).find(k => (S.spec[LISTS[k]] || []).some(x => x.id === n.item_id));
      if (kind) { setSelection([keyOf(kind, n.item_id)]); frameSelected(); }
    });
  }

  const keyOfId = (s, id) => { const kind = Object.keys(LISTS).find(k => (s[LISTS[k]] || []).some(x => x.id === id)); return kind ? keyOf(kind, id) : null; };

  /** The Fix button of a note about a part (PartChecks in the core says what to do): { label, run }, or null. Each is one step for Undo. */
  function noteFix(n) {
    if (n.fix === 'intakes') return widerIntakes(n.by);
    const done = (key, text) => { if (key) setSelection([key]); say(`${text} Undo takes it back.`); };
    const edit = run => change(run, true, { outline: true });
    const one = (S.spec && n.item_id && keyOfId(S.spec, n.item_id)) || null, part = one ? getItem(S.spec, one) : null;
    const name = part?.name || 'the part';
    if (n.fix === 'move' && n.move && (n.items || []).length) return { label: 'Move it into place', run: () => {
      edit(s => { for (const id of n.items) { const key = keyOfId(s, id); if (key) applyToPart(s, key, JSON.parse(JSON.stringify(getItem(s, key))), { type: 'translate', d: [...n.move] }, { sourceMeshes: S.sourceMeshes, multi: n.items.length > 1 }); } });
      done(one, `Moved "${name}"${n.items.length > 1 ? ' and what is on it' : ''} by ${fmt(Math.hypot(...n.move), 2)} m.`);
    } };
    if (n.fix === 'engine' && n.at) return { label: 'Put a jet in it', run: () => {
      let key; const size = n.by || 0.9;
      edit(s => { key = addPart(s, 'engine', { ...D.jet(S.analysis), position: [...n.at], diameter_m: size, thrust_kn: Math.round(45 * (size / 0.9) ** 2), mirror: !!part?.mirror && Math.abs(n.at[0]) > 0.01 }); });
      done(key, 'Put a jet engine in front of the nozzle. Set its thrust in Properties.');
    } };
    if (n.fix === 'gun' && n.at) return { label: 'Put a gun there', run: () => {
      let key; edit(s => { key = addPart(s, 'gun', { ...D.gun(S.analysis), position: [...n.at], mirror: !!part?.mirror && Math.abs(n.at[0]) > 0.01 }); });
      done(key, `Put a 20 mm cannon in "${name}".`);
    } };
    if (n.fix === 'hinge' && n.motion && one) return { label: 'Mend the hinge', run: () => {
      edit(s => { const m = { ...n.motion }; delete m.parent_mesh; if (!m.attached_to) delete m.attached_to; getItem(s, one).motion = m.driver === 'none' && !m.attached_to ? undefined : m; });
      done(one, `Mended the hinge of "${name}".`);
    } };
    if (n.fix === 'allow' && one) return { label: 'Allow weapons', run: () => {
      edit(s => { getItem(s, one).allows = [...D.hardpoint(S.analysis).allows]; });
      done(one, `"${name}" takes missiles, bombs and rockets now. Tick what it should carry in Properties.`);
    } };
    return null;
  }

  const widerIntakes = by => ({ label: 'Fix it', run: () => { change(s => widenIntakes(s, by * 1.02), true); say(`Made the air intakes ${Math.max(1, Math.round((by * 1.02 - 1) * 100))} % bigger.`); } });

  /**
   * Takeoff at a glance: the run it needs against every Heartland runway, whether its elevator can lift the nose, and
   * one-click fixes (a bigger elevator, more thrust). Adds its fixes to <paramref name="fixes"/> (shared data-fix ids).
   */
  function takeoffSection(fixes) {
    const a = S.analysis, f = a?.flight, t = a?.takeoff;
    if (!f || !t || !(f.runway_needed_m > 0)) return '';
    const need = f.runway_needed_m;
    const runways = [...t.runways].sort((x, y) => x.length_m - y.length_m);
    const longest = runways.length ? runways[runways.length - 1].length_m : need;
    const usable = runways.filter(r => r.length_m >= need);
    const reach = f.pitch_reach;
    const reachOk = reach == null || reach >= t.min_pitch_reach;
    const twOk = f.thrust_to_weight >= 0.25;
    const push = (fx) => { fixes.push(fx); return fixes.length - 1; };
    const btns = [];
    if (!reachOk) {
      const fx = fixFor({ level: 'warning', message: 'pitch reach' });
      if (fx) btns.push(`<button type="button" class="btn small fix" data-fix="${push(fx)}">${icon('fix', 'sm')}${esc(fx.label)}</button>`);
    }
    // More thrust only helps when the plane's own run is what's too long (not the stock plane's minimum runway).
    const ownLimits = (t.own_run_m || 0) > (t.stock_min_m || 0);
    if (((usable.length < runways.length && ownLimits) || !twOk) && (S.spec.engines || []).length) {
      const fx = { label: `More ${pushWord(S.spec) === 'power' ? 'power' : 'thrust'} (+20%)`, run: () => {
        change(s => {
          pushEngines(s, 1.2);
        }, true);
        say(`Gave every engine 20 % more ${pushWord(S.spec) === 'power' ? 'power' : 'thrust'}. The takeoff numbers update in a moment.`);
      } };
      btns.push(`<button type="button" class="btn small fix" data-fix="${push(fx)}">${icon('fix', 'sm')}${esc(fx.label)}</button>`);
    }
    const bar = r => {
      const ok = r.length_m >= need;
      return `<li class="${ok ? 'ok' : 'short'}" title="${esc(r.name)}: ${fmt(r.length_m, 0)} m">
          <span class="rw-name">${esc(r.name.replace(/^the /, ''))}</span>
          <span class="rw-bar"><span style="width:${Math.min(100, r.length_m / longest * 100)}%"></span><i style="left:${Math.min(100, need / longest * 100)}%"></i></span>
          <span class="rw-len num">${fmt(r.length_m, 0)} m</span>${icon(ok ? 'check' : 'x', 'sm')}</li>`;
    };
    return `<div class="takeoff">
        <div class="takeoff-head"><strong>Takeoff</strong>
          <span class="pill ${usable.length ? 'good' : 'bad'}">${usable.length ? `${usable.length} of ${runways.length} Heartland airbases` : 'No runway is long enough'}</span></div>
        <div class="takeoff-facts">
          <span>Run <b class="num">~${fmt(need, 0)} m</b></span>
          <span>Thrust/weight <b class="num ${twOk ? '' : 'warn-text'}">${fmt(f.thrust_to_weight, 2)}</b></span>
          <span title="How hard the elevator can lift the nose against the plane's stability; the game needs about ${fmt(t.min_pitch_reach, 1)}. Below that OpenPlane rebalances the plane in the game, which changes how it handles.">Lifts its nose <b class="${reachOk || reach >= 0.4 ? '' : 'warn-text'}">${reach == null ? 'yes (its nose isn\'t held down: it has no pitch stability)' : reach <= 0 ? 'no (it has no elevator)' : reachOk ? `yes (${fmt(reach, 1)})` : reach >= 0.4 ? `with OpenPlane's help (${fmt(reach, 1)} of ${fmt(t.min_pitch_reach, 1)})` : `barely (${fmt(reach, 1)} of ${fmt(t.min_pitch_reach, 1)})`}</b></span>
        </div>
        <ul class="runways" aria-label="Heartland runways; the marker shows the run this plane needs">${runways.map(bar).join('')}</ul>
        ${!ownLimits && t.stock_min_m > 500 ? `<span class="faint small">Its own run is about ${fmt(t.own_run_m, 0)} m, but the game never offers a plane at a runway shorter than its stock plane's takeoff setting (${fmt(t.stock_min_m, 0)} m). A plane built on the CI-22 Cricket can use the short strips and carriers.</span>` : ''}
        ${btns.length ? `<div class="btn-row">${btns.join('')}</div>` : ''}
      </div>`;
  }

  /** What the game did with this plane the last time it started (from the mod's report), as a section of the flight check. */
  function gameSection() {
    const r = S.gameReport;
    if (!r) return '';
    const items = [
      ...(r.skipped ? [['problem', `The game didn't load it: ${r.skipped}`]] : []),
      ...(r.host_blocked ? [['warning', `Not flyable in games you host: ${r.host_blocked}. Change the limits in Settings, Multiplayer.`]] : []),
      ...(r.warnings || []).map(t => ['warning', t]),
      ...(r.changes || []).map(t => ['note', t]),
      ...((r.not_offered_at || []).length ? [['note', `Not offered at: ${r.not_offered_at.join(', ')} (runway too short; it needs about ${Math.round(r.runway_needed_m || 0)} m).`]] : []),
    ];
    if (!items.length) return '';
    const ic = l => icon(l === 'note' ? 'info' : l === 'warning' ? 'warn' : 'xCircle');
    return `<h4 class="label-caps" style="margin:12px 0 6px">The last time the game loaded it</h4>
      <ul class="checks">${items.map(([l, t]) => `<li class="${l}">${ic(l)}<span class="grow">${esc(t)}</span></li>`).join('')}</ul>
      <p class="faint small">From the game's own log of this file. If you changed the plane since, start the game again to see the new result.</p>`;
  }
  api.get('/api/game-report').then(g => {
    if (!g.found || !S.fileName) return;
    S.gameReport = (g.report?.planes || []).find(r => String(r.file || '').toLowerCase() === S.fileName.toLowerCase()) || null;
    if (S.gameReport && !$('#checks').hidden) renderChecks();
  }).catch(() => {});

  function toggleChecks() {
    const box = $('#checks');
    box.hidden = !box.hidden;
    if (!box.hidden) { numbers.close(); renderChecks(); }
    $('#readouts [data-a=checks]')?.setAttribute('aria-expanded', String(!box.hidden));
  }

  // ------------------------------------------------------------ drafts and saving

  // Each plane has its own draft (S.draftId: the plane's id, or "new-..." until a new plane is first saved).
  const draftUrl = () => `/api/drafts/${encodeURIComponent(S.draftId)}`;
  const draftBody = () => ({ spec: S.spec, mesh_set: S.meshSet, plane_id: S.planeId });
  async function saveDraftNow() {
    if (S.destroyed || !isDirty() || !S.draftId) return;
    try { await keepPaint(); await withMeshSet(() => api.put(draftUrl(), draftBody())); S.draftFailed = false; }
    catch (e) {
      // The next change tries again; say so once, so a player never assumes unsaved work is kept when it isn't.
      if (!S.draftFailed) say(`Couldn't keep a draft of your changes (${e?.message || e}). Save the plane to keep them.`, 9000);
      S.draftFailed = true;
    }
  }
  const draftSoon = debounce(saveDraftNow, 1200);

  /** The page is going away (window closed, reloaded): send the draft in a request the browser finishes on its own. */
  const onPageHide = () => {
    if (S.destroyed || !isDirty() || !S.draftId) return;
    draftSoon.cancel();
    const body = JSON.stringify(draftBody());
    try {
      fetch(draftUrl(), { method: 'PUT', headers: { 'X-OpenPlane': '1', 'Content-Type': 'application/json' }, body, keepalive: body.length < 60000 });
    } catch { /* nothing more can be done while the page closes */ }
  };
  window.addEventListener('pagehide', onPageHide);
  window.addEventListener('beforeunload', onPageHide);

  async function save({ asNew = false, name = null, force = false } = {}) {
    if (S.saving) return false;
    if (S.modal) S.modal.confirm();
    dropPiece();
    if (S.paint) await S.paint.flush();
    if (S.saving) return false;
    S.saving = true;
    updateSaveState();
    try {
      commit();
      await keepPaint();
      const spec = name ? { ...JSON.parse(JSON.stringify(S.spec)), name } : S.spec;
      if (name && spec.origin?.source !== 'flyout') spec.origin = null;
      // A frozen copy: the player can keep working while the file is written.
      const sent = JSON.stringify(spec);
      const startedAs = JSON.stringify(S.spec);
      const body = { spec: JSON.parse(sent), mesh_set: S.meshSet, base_modified: S.planeId && !asNew ? S.fileModified : null, force };
      const r = await withMeshSet(() => (S.planeId && !asNew ? api.put(`/api/planes/${S.planeId}`, body) : api.post('/api/planes', body)));
      // Anything changed since the save started stays on screen as unsaved work, on top of the saved plane.
      const editedMeanwhile = JSON.stringify(S.spec) !== startedAs;
      if (name) {
        if (editedMeanwhile) { S.spec.name = name; if (S.spec.origin?.source !== 'flyout') S.spec.origin = null; }
        else S.spec = spec;
        $('#plane-name').value = S.spec.name;
      }
      S.planeId = r.plane.id;
      // Reopen from disk: fixed meshes are renumbered in the saved file.
      const fresh = await api.get(`/api/planes/${r.plane.id}`);
      S.fileModified = fresh.modified;
      const freshSpec = normalize(fresh.spec);
      S.savedJson = JSON.stringify(freshSpec);
      if (!editedMeanwhile) {
        // Undo history survives a save unless the file came back different (renumbered meshes would break old steps).
        const renumbered = S.savedJson !== JSON.stringify(normalize(JSON.parse(sent)));
        S.spec = freshSpec; S.meshSet = fresh.mesh_set; S.sourceMeshes = fresh.source_meshes;
        S.current = S.savedJson;
        if (renumbered) { S.past = []; S.future = []; }
        vp.setSourceMeshes(S.sourceMeshes);
        vp.setPlane(S.spec);
        S.selected = S.selected.filter(k => k === 'plane' || getItem(S.spec, k));
        vp.setSelection(S.selected, S.active);
        if (S.edit && !getItem(S.spec, S.edit.key)) exitEdit();
        refreshEdit();
      }
      draftSoon.cancel();
      // The work is in the file now: drop its draft. From here on the plane's own id names its draft.
      if (S.draftId) await api.del(draftUrl()).catch(() => {});
      S.draftId = r.plane.id;
      if (editedMeanwhile) draftSoon();
      history.replaceState(null, '', `#/build/${r.plane.id}`);
      renderOutline(); renderInspector_(); updateUndo();
      if (r.version_note) toast(r.version_note, { kind: 'info', timeout: 9000 });
      else toast(`Saved "${r.plane.name}" to your planes folder.`, { kind: 'good' });
      return true;
    } catch (e) {
      if (e?.status === 409 && !force) {
        S.saving = false; updateSaveState();
        const replace = await confirmDialog({ title: 'The file changed', body: `<p>${esc(e.message)}</p><p>Replace it with what you have here, or save yours as a new plane?</p>`, confirm: 'Replace the file', cancel: 'Save as a new plane' });
        return replace ? await save({ asNew, name, force: true }) : await saveAs();
      }
      if (e?.status === 404 && S.planeId && !asNew) {
        S.saving = false; updateSaveState();
        const again = await confirmDialog({ title: 'The plane file is gone', body: `<p>${esc(e.message)}</p><p>Save what you have here as a new plane?</p>`, confirm: 'Save as a new plane', cancel: 'Not now' });
        if (again) { S.planeId = null; return await save({ asNew: true }); }
        return false;
      }
      showError(e, "Couldn't save:"); return false;
    }
    finally { S.saving = false; updateSaveState(); }
  }

  async function saveAs() {
    const name = await promptDialog({ title: 'Save as a new plane', label: 'Name', value: `${S.spec.name} copy`, confirm: 'Save' });
    if (!name) return false;
    return await save({ asNew: true, name });
  }

  /** The versions from before each save. Unsaved work is saved first, so going back never loses anything. */
  function earlierVersions() {
    const id = S.planeId;
    showVersions({
      id, name: S.spec.name,
      before: async () => {
        if (!isDirty()) return true;
        const ok = await confirmDialog({ title: 'Save your changes first?', body: "You have unsaved changes. OpenPlane saves them before going back, so you'll find them among the earlier versions.", confirm: 'Save and go back' });
        return ok && await save();
      },
      done: plane => go(`#/build/${plane.id}`),
      copied: plane => go(`#/build/${plane.id}`),
    });
  }

  /** The saved plane as a model for Blender, game engines and the like. */
  async function modelOut() {
    if ((isDirty() || !S.planeId) && !(await save())) return;
    await useElsewhere({ id: S.planeId, name: S.spec.name, origin: S.spec.origin });
  }

  /** Once the numbers and the drawing are those of the plane as it stands: another window borrows the drawing, which mustn't change under it. */
  const settled = async () => { if (S.worked !== S.current) await analyzeSoon.flush(); };

  /** Flies the plane as it stands here, saved or not. */
  async function flyNow(hurt = []) {
    if (S.analysis?.flight?.hover) { toast('Helicopters can\'t fly in the app yet. The flight check shows how this one hovers.', { kind: 'info', timeout: 7000 }); return; }
    const b = $('[data-a=flyhere]'); b.disabled = true;
    try {
      const { flyHere } = await import('../flight/fly.js');
      await settled(); await withMeshSet(() => flyHere({ viewport: vp, body: { spec: S.spec, mesh_set: S.meshSet }, name: S.spec.name || 'Plane', hurt, start: hurt.length ? 'air' : 'runway' }));
    } catch (e) { showError(e); } finally { b.disabled = false; }
  }

  /** This plane as it stands here next to another one: saved, a starter, or itself as last saved. */
  async function compareNow() {
    const b = $('[data-cmd=compare]'); b.disabled = true;
    try {
      const { compareWindow } = await import('../compare/compare.js');
      await settled(); await withMeshSet(() => compareWindow({ viewport: vp, body: { spec: S.spec, mesh_set: S.meshSet }, name: S.spec.name || 'This plane', planeId: S.planeId }));
    } catch (e) { showError(e); } finally { b.disabled = false; }
  }

  /** Smoke and colours: how the air, a radar and the scales see the plane as it stands here. */
  async function tunnelNow() {
    const b = $('[data-a=tunnel]'); b.disabled = true;
    try {
      const { windTunnel } = await import('../tunnel/tunnel.js');
      await settled(); await withMeshSet(() => windTunnel({ viewport: vp, body: { spec: S.spec, mesh_set: S.meshSet }, name: S.spec.name || 'Plane' }));
    } catch (e) { showError(e); } finally { b.disabled = false; }
  }

  async function testFly() {
    if (S.analysis?.flight?.hover) {
      toast('Helicopters can\'t be tried this way yet. Save it and start the game: it is in the hangar with the other aircraft.', { kind: 'info', timeout: 9000 });
      return;
    }
    if ((isDirty() || !S.planeId) && !(await save())) return;
    const a = S.analysis;
    if (a?.flight?.has_problems) {
      const ok = await confirmDialog({ title: 'Fly it with problems?', body: `<p>The flight check found problems:</p><ul class="about-list" style="margin-top:6px">${a.flight.checks.filter(c => c.level === 'problem').map(c => `<li>${esc(c.message)}</li>`).join('')}</ul>`, confirm: 'Start the game anyway', cancel: 'Fix them first' });
      if (!ok) return;
    }
    await launchGame({ planeName: S.spec.name, donor: donorLabel(a?.donor || ''), testFlyPlaneId: S.planeId });
  }

  // ------------------------------------------------------------ keyboard

  $('#plane-name').value = S.spec.name;
  $('#plane-name').addEventListener('input', e => { S.spec.name = e.target.value; changed(false, { inspector: false }); });
  $('#plane-name').addEventListener('change', () => { commit(); renderOutline(); if (!S.selected.length) renderInspectorSoon(); });
  $('[data-a=back]').onclick = () => go('#/');
  $('[data-a=save]').onclick = () => save();
  $('[data-a=saveas]').onclick = saveAs;
  $('[data-a=modelout]').onclick = modelOut;
  $('[data-a=fly]').onclick = testFly;
  $('[data-a=flyhere]').onclick = () => flyNow();
  $('[data-a=tunnel]').onclick = tunnelNow;
  root.querySelectorAll('[data-a=markers]').forEach(b => { b.onclick = () => run('markers'); });
  root.querySelector('[data-a=overlays]').onclick = e => { const r = e.currentTarget.getBoundingClientRect(); overlayMenu(r.left, r.top); };

  // Outliner / properties split.
  $('#side-split').addEventListener('pointerdown', e => {
    const side = $('#side'), r = side.getBoundingClientRect();
    const el = e.currentTarget;
    el.setPointerCapture(e.pointerId);
    const mv = ev => side.style.setProperty('--outliner-h', `${Math.max(15, Math.min(80, (ev.clientY - r.top) / r.height * 100))}%`);
    const up = () => { el.removeEventListener('pointermove', mv); el.removeEventListener('pointerup', up); };
    el.addEventListener('pointermove', mv); el.addEventListener('pointerup', up);
  });

  // Element modes only make sense in Edit mode (their keys are digits, which do nothing in Object mode).
  const EDIT_ONLY = new Set(['modeVert', 'modeEdge', 'modeFace']);
  const onKey = e => {
    if (dialogOpen() || menuOpen()) return;
    if (guide) { guide.key(e); return; }
    const mod = e.ctrlKey || e.metaKey;
    const ae = document.activeElement;
    // Typing into a text field (not a checkbox, slider or button) keeps the keys for itself.
    const TEXT_INPUTS = /^(text|search|email|url|tel|password|number|date|time|datetime-local|month|week)$/i;
    const typing = (ae?.tagName === 'INPUT' && TEXT_INPUTS.test(ae.type || 'text')) || /^(TEXTAREA|SELECT)$/.test(ae?.tagName || '') || !!ae?.isContentEditable;
    const k = e.key.toLowerCase();
    if (mod && k === 's') { e.preventDefault(); save(); return; }
    if (S.modal?.bothSides && !typing && e.key.toLowerCase() === 'm' && !e.ctrlKey && !e.altKey) { e.preventDefault(); S.modal.bothSides(); return; }
    if (S.modal && !typing) { if (S.modal.key(e)) e.preventDefault(); return; }
    // (a function key types nothing, so "Find a tool" works from a text field too)
    if (typing) { if (/^F\d+$/.test(e.key) && commandFor(comboOf(e)) === 'find') { e.preventDefault(); run('find'); } return; }
    if (S.paint && !mod && S.paint.key(e)) { e.preventDefault(); return; }
    const code = e.code;
    if (S.pending && e.key === 'Escape') { e.preventDefault(); cancelPending(); $('#xf-readout').hidden = true; return; }
    if (S.pending?.type === 'pipe' && (e.key === 'Enter' || e.key === 'Backspace')) { e.preventDefault(); if (e.key === 'Enter') finishPipe(); else if (S.pending.clicks.length) pipeBack(S.pending); return; }
    // Number pad 8/2/4/6 orbit (fixed keys).
    if (code === 'Numpad8' || code === 'Numpad2' || code === 'Numpad4' || code === 'Numpad6') {
      e.preventDefault();
      const r = vp.activeRig;
      if (code === 'Numpad8') r.orbit(0, -37.5); else if (code === 'Numpad2') r.orbit(0, 37.5); else if (code === 'Numpad4') r.orbit(37.5, 0); else r.orbit(-37.5, 0);
      vp.requestRender(); updateViewName(); markHeader();
      return;
    }
    if (e.key === 'Escape') {
      if (numbers.close(true)) return;
      if (!$('#checks').hidden) toggleChecks();
      else if (S.boxMode) S.boxMode = false;
      return;
    }
    // Everything else: the command the player's keys (Settings, Builder keys) give this key.
    const combo = comboOf(e);
    const id = commandFor(combo);
    if (!id) return;
    if (EDIT_ONLY.has(id) && !inEdit()) return;
    e.preventDefault();
    // Add, merge and delete open their menu at the mouse (Delete and Backspace delete straight away, as before).
    const m = lastMouse();
    if (id === 'add' || id === 'merge' || (id === 'delete' && combo !== 'Delete' && combo !== 'Backspace')) run(id, m.x, m.y);
    else run(id);
  };
  const onKeyUp = e => { if (S.modal) S.modal.keyUp(e); };
  // A part still following the mouse stays where it is once a box in the inspector is clicked: its keys (S, E, X...) belong to the box then.
  $('#inspector').addEventListener('pointerdown', () => {
    if (!inspPressed) {
      inspPressed = true;
      const up = () => { removeEventListener('pointerup', up, true); removeEventListener('pointercancel', up, true); inspPressed = false; inspectorFree(); };
      addEventListener('pointerup', up, true); addEventListener('pointercancel', up, true);
    }
    S.modal?.confirm();
  }, true);
  $('#inspector').addEventListener('input', e => { if (e.target.matches(TYPED_IN)) inspTyping = e.target; }, true);
  // (Enter on an unchanged number gives no "change")
  for (const end of ['change', 'focusout', 'keydown']) $('#inspector').addEventListener(end, e => { if (e.target === inspTyping && (end !== 'keydown' || (e.key === 'Enter' && !e.target.matches('textarea')))) { inspTyping = null; inspectorFree(); } }, true);
  window.addEventListener('keydown', onKey);
  window.addEventListener('keyup', onKeyUp);

  // ------------------------------------------------------------ start

  if (doc.note) toast(doc.note, { timeout: 9000 });
  renderHeader();
  renderShelf();
  renderOutline();
  renderInspector_();
  updateUndo();
  updateSaveState();
  updateStatus();
  updateViewName();
  learnRecipes();
  S.hadParts = hasParts();
  $('#vp-empty').hidden = S.hadParts;
  analyzeSoon.flush(); seatsSoon();
  if (doc.fromDraft && !S.planeId) draftSoon.cancel();
  // The guide "Your first plane" takes the place of the tools while it runs (a saved plane is an ordinary one).
  if (S.spec.editor.guide && !S.planeId) guide = startGuide({
    S, vp, root, change, undo, redo, normalize, putKit, flyNow, testFly, cockpitView,
    analyze: spec => withMeshSet(() => api.post('/api/analyze', { spec, mesh_set: S.meshSet })),
    leave: () => { guide = null; vp.setMarkersVisible(S.view.markers); vp.setView('user'); vp.frameBox(null); seatsSoon(); renderInspector_(); updateGizmo(); },
  });
  else firstRunTips(vpWrap, () => run('help'));
  loadMyParts();
  // For automated checks (read-only state and the command runner), and for the app around the builder: the header's
  // Play button saves through it, and closing the window flushes the draft.
  window.openplaneBuilder = {
    get state() { return S; }, run, select, vp,
    async acceptDrop(files, handles = null) {
      holdHandles(files, handles);
      const not = files.map(f => notReadable(f.name)).find(Boolean);
      if (not) { toast(not, { kind: 'bad', timeout: 12000 }); return true; }
      const models = [], rest = [];
      for (const f of files) (MODEL_RX.test(f.name) || (/\.zip$/i.test(f.name) && await zipHasModel(f)) ? models : rest).push(f);
      if (models.length && rest.every(f => BESIDE_RX.test(f.name))) { importObj([...models, ...rest]); return true; }
      if (models.length || !rest.every(f => /\.(png|jpe?g|webp)$/i.test(f.name))) return false;
      for (const f of rest) addReference(null, f);
      return true;
    },
    /** From the Blender add-on: a model this plane already has parts from is brought up to date, another one comes in as new. 'itself': this plane, back as a model. */
    async fromBlender(file, fresh = false) {
      if (S.paint) await S.paint.exit();
      const has = modelFiles(S.spec).filter(m => m.name === file.name).sort((a, b) => b.parts - a.parts)[0];
      if (has) { await refreshModel(has.id, false, [file]); return null; }
      if (!fresh && file.name.replace(/\.glb$/i, '').toLowerCase() === S.spec.name.trim().toLowerCase() && (S.spec.shapes.length || S.spec.wings?.length || S.spec.fuselages?.length)) {
        const yes = await confirmDialog({ title: `"${S.spec.name}" is back from Blender`, body: 'It comes back as a 3D model, so it gets a new plane of its own; this one stays as it is. After that, everything you send from Blender goes into the new one.', confirm: 'Make a new plane' });
        return yes ? 'itself' : null;
      }
      await importObj(file);
      return null;
    },
    hasUnsavedChanges: () => !S.destroyed && (isDirty() || !S.planeId),
    planeName: () => S.spec.name,
    donor: () => donorLabel(S.analysis?.donor || ''),
    save: () => save(),
    async flushDraft() { draftSoon.cancel(); await saveDraftNow(); },
  };

  return {
    title: S.spec.name,
    async canLeave() {
      if (S.modal) S.modal.cancel();
      if (S.paint) await S.paint.exit();
      if (!isDirty() || S.destroyed) return true;
      if (guide) { await saveDraftNow(); return true; }      // (the guide saves as you go and goes on where it was)
      const choice = await modal(close => {
        const el = html(`<div style="display:contents"><h2>Save "${esc(S.spec.name)}" first?</h2>
            <p class="muted">${S.planeId ? 'You have unsaved changes.' : "This plane hasn't been saved yet."} If you leave without saving, OpenPlane keeps it as an unsaved draft you can continue later.</p>
            <div class="btn-row"><button type="button" class="btn" data-c="cancel">Stay</button><button type="button" class="btn" data-c="leave">Leave without saving</button><button type="button" class="btn primary" data-c="save">Save and leave</button></div></div>`);
        el.querySelectorAll('[data-c]').forEach(b => b.onclick = () => close(b.dataset.c));
        return el;
      }, { label: 'Unsaved changes' });
      if (choice === 'save') return await save();
      if (choice === 'leave') { await saveDraftNow(); return true; }
      return false;
    },
    destroy() {
      S.destroyed = true;
      guide?.stop();
      S.paint?.drop();
      analyzeSoon.cancel(); seatsSoon.cancel(); closeSeats?.();
      closeMenu();
      window.removeEventListener('keydown', onKey);
      window.removeEventListener('focus', lookForChanges);
      window.removeEventListener('keyup', onKeyUp);
      window.removeEventListener('pagehide', onPageHide);
      window.removeEventListener('beforeunload', onPageHide);
      vp.dispose();
      if (window.openplaneBuilder?.state === S) delete window.openplaneBuilder;
      main.style.overflow = '';
    },
  };
}

const PLURAL_OF = mode => countOf(mode, 2).slice(2);

function segDist(px, py, ax, ay, bx, by) {
  const dx = bx - ax, dy = by - ay, L = dx * dx + dy * dy;
  const t = L ? Math.max(0, Math.min(1, ((px - ax) * dx + (py - ay) * dy) / L)) : 0;
  return Math.hypot(ax + dx * t - px, ay + dy * t - py);
}
