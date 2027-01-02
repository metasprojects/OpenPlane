// Properties: the settings of whatever is selected (or of the plane), plus Edit-mode tools for the part being edited.
// Number boxes scrub like Blender's: drag sideways on one to change it, click to type.
import { screenHigh, SWITCHES } from './instruments.js';
import { SWITCH_NAMES, missing, addSwitches } from './switches.js';
import { wingSection, camberLine } from './wingsection.js';
import { OUTLINES, addStation, canHaveStations, wingCuts } from './wingstations.js';
import { wingOutline, pickedStation, pickStation } from './wingoutline.js';
import { newId } from './defaults.js';
import { reachDrawing } from './reach.js';
import { usualHold, holdsOf, limitOf, weightOf, bendTest } from './strength.js';
import { FORMS, tankSize, litres, fuelOf, firstTanks, balanceBar } from './tanks.js';
import { FEELS, feelOf, withFeel, feelDrawing } from './stickfeel.js';
import { whatIf } from './whatif.js';
import { bodyOutline, pickedRing, pickRing, addRingAt, widestGap, evenOut, takeOutDents, onCurve, dent, DENT } from './bodyoutline.js';
import { COMBINE } from './combineparts.js';
import { halfThickness } from './wingshape.js';
import { SKIN_STYLES, WEAR_LEVELS } from './skin.js';
import { html, esc, fmt, fmtKg, donorLabel, donorName, DONORS, HELI_DONORS, STOCK_COCKPITS } from '../ui.js';
import { icon } from '../icons.js';
import { buildWing, planform, quadArea, isPropEngine, propThrustN, hasTwin, engineThrust, shapeFaces, triangulate, eulerToQuat, quatToEuler, quatRotate, quatConj, vec, faceAlong, orderedRings, isPointRing } from './geometry.js';
import { HEADS, TIPS, FAIRINGS, LOOK, inStep } from './rotors.js';
import { KIND_LABEL, parseKey, getItem, paletteOf, newMaterialId, eyeOf } from './parts.js';
import { MODE_LABEL, countOf } from './editmode.js';
import { MAX_COPIES, pieceOf, isFullRing } from './recipes.js';
import { SECTIONS as RING_SECTIONS, ENDS, sectionPicture, endPicture, shouldersOf, poseOf, withPose, ringSize, withWidth, withHeights } from './sections.js';
import { widenIntakes } from './tips.js';
import { EDGES, edgeOf, withEdge, edgePicture, tailRing, mostTeeth, slantOf, withSlant } from './openends.js';
import { DRIVERS, MOTION_PRESETS, driverOf, isStick, amountOf, suggestMotion } from './motion.js';
import { PARTS, CONTROLS, modelsOf, partUnder, moveWithModels } from './covers.js';
import { MUNITION_KINDS, STORES, stationKind, isPowered, munitionOf } from './munitions.js';
import { INSTRUMENT_KINDS, LIGHT_KINDS, LIGHT_COLORS } from './defaults.js';
import { KINDS as OPENING_KINDS, READY as READY_OPENINGS, MAX_IN_ROW } from './openings.js';
import { LAYOUTS, MAX_READOUTS, USUAL_SIZE, SMALLEST, BIGGEST, linedUp, spanOf, readoutsOf, readingsFor, readoutLabel, isSymbol, isNumber, canBar, drawReadouts, sightOnGlass } from './readouts.js';

const WEAPONS = [
  ['missile-ir', 'IR (heat-seeking) missiles'], ['missile-radar', 'Radar missiles'], ['missile-ground', 'Ground-attack missiles'],
  ['bomb', 'Bombs'], ['rockets', 'Rockets'], ['tank', 'Drop tanks'], ['gun-pod', 'Gun pods'],
];
const SURFACE_TYPES = [
  ['aileron', 'Aileron (roll)'], ['elevator', 'Elevator (pitch)'], ['rudder', 'Rudder (yaw)'], ['flap', 'Flap'],
  ['elevon', 'Elevon (pitch + roll)'], ['flaperon', 'Flaperon (roll + flaps)'], ['ruddervator', 'Ruddervator (pitch + yaw)'], ['split-rudder', 'Split rudder (yaw by drag; flying wings)'],
  ['airbrake', 'Airbrake'], ['slat', 'Slat (leading edge)'], ['none', 'None'],
];
const AXES = [['pitch', 'Pitch'], ['roll', 'Roll'], ['yaw', 'Yaw'], ['flaps', 'Flaps'], ['brake', 'Brake'], ['throttle', 'Throttle'], ['gear', 'Gear']];
const ROLE_DEFAULTS = {
  aileron: { min: -20, max: 20, servo: 90, inputs: [['roll', -20]] }, elevator: { min: -20, max: 20, servo: 90, inputs: [['pitch', 20]] },
  rudder: { min: -20, max: 20, servo: 90, inputs: [['yaw', 20]] }, flap: { min: 0, max: 30, servo: 20, inputs: [['flaps', 30]] },
  elevon: { min: -25, max: 25, servo: 90, inputs: [['pitch', 20], ['roll', -20]] }, flaperon: { min: -20, max: 30, servo: 90, inputs: [['roll', -20], ['flaps', 30]] },
  ruddervator: { min: -20, max: 20, servo: 90, inputs: [['pitch', 20], ['yaw', 20]] }, airbrake: { min: 0, max: 60, servo: 45, inputs: [['brake', 60]] },
  slat: { min: 0, max: 25, servo: 20, inputs: [['flaps', 25]] }, 'split-rudder': { min: 0, max: 45, servo: 90, inputs: [['yaw', 45]] },
};
const MATERIAL_KINDS = [['paint', 'Paint (solid)'], ['glass', 'Glass (see-through)'], ['light', 'Light colour (glows)']];
const KIND_WORD = { paint: 'paint', glass: 'glass', light: 'light' };
const READINGS = [
  ['airspeed', 'Airspeed (km/h)'], ['altitude', 'Altitude (m)'], ['radar-altitude', 'Height above the ground (m)'], ['vertical-speed', 'Climb rate (m/s)'],
  ['rpm', 'Engine speed (%)'], ['throttle', 'Throttle (0 to 1)'], ['fuel', 'Fuel left (0 to 1)'], ['g', 'G-force (g)'], ['aoa', 'Angle of attack (°)'],
  ['heading', 'Heading (°)'], ['clock', 'Clock (hours)'],
];
// What a screen shows and what moves a lever in the game (the instrument's "reads").
const SCREEN_PAGES = [['', 'Nothing (a plain green display)'], ['flight', 'Flight: attitude, speed, altitude, heading, g'], ['engine', 'Engine: engine speed, throttle and fuel bars'], ['nav', 'Navigation: heading, height above the ground, climb rate'],
  ['tactical', "Radar and map: the game's own tactical screen (working)"], ['camera', "Targeting and landing camera: the game's own picture (working)"], ['fuel', 'Fuel: what is left'],
  ['weapons', 'Weapons: the selected weapon and its ammunition'], ['threat', 'Threats: missiles coming, the nearest one\'s bearing and distance'],
  ['own', 'Your own page: you choose what is on it and where']];
const WARNING_READS = [['master', 'Master caution: any warning'], ['missile', 'Missile coming (blinks)'], ['fuel-low', 'Low fuel (under 15 %)'], ['stall', 'Stall: slow at a high angle of attack (blinks)'], ['gear', 'Landing gear down (green)'], ['damage', 'Damage: a part has broken off']];
const SCREEN_HELP = {
  flight: 'A small primary flight display: an attitude ball with airspeed (knots) on the left, altitude (feet) on the right, heading on top, g and angle of attack below.',
  engine: 'Three bars with numbers: engine speed, throttle and fuel left.',
  camera: 'The target you have picked, close up. With the wheels down it looks out from under the belly for the landing; the "landing camera" choice in the game\'s own settings says on which planes.',
  own: 'Drag what you want to see to where you want it.',
  nav: 'A heading needle with the heading, the height above the ground (feet) and the climb rate (feet a minute).',
};
const LEVER_MOTIONS = [['', 'Nothing (it stays still)'], ['throttle', 'The throttle (forward for more power)'], ['gear', 'The landing gear (down with the gear)'], ['stick', 'The stick (pitch and roll)'],
  ['engine', 'Switch: engines on and off'], ['radar', 'Switch: radar on and off'], ['lights', 'Switch: navigation lights'], ['assist', 'Switch: flight assist'], ['guns', 'Switch: guns linked or split']];
const LEVER_NAMES = ['Lever', 'Throttle', 'Gear lever', 'Stick', ...Object.values(SWITCH_NAMES)];
const INSTRUMENT_HELP = {
  attitude: 'Shows the horizon: blue sky over brown ground, tilting and rolling with the plane.',
  compass: 'Its needle shows which way the plane is heading.',
  screen: 'A dark green display.',
  hud: 'A see-through green glass in the pilot\'s line of sight.',
  mirror: 'A silver mirror.',
  lever: 'A stick with a knob. It sticks out along its facing direction (straight up when Facing is 0, 0, 0).',
};
const LIGHT_HELP = {
  nav: 'A steady lamp: green on the right wingtip, red on the left, white at the tail.',
  strobe: 'Flashes quickly, usually white on the wingtips or the tail.',
  beacon: 'Blinks slowly, usually red, on top of or under the body.',
  landing: 'A bright lamp, usually under the nose or on the gear.',
  strip: 'A thin glowing bar (a formation light). Press R to turn it.',
};

let uid = 0;
const fid = () => `f${++uid}`;
// The palette row open for editing (by its place in the list), kept while the panel redraws.
let openMaterial = -1;

const clamp01 = v => Math.max(0, Math.min(1, Number.isFinite(+v) ? +v : 0));
const toHex = c => '#' + (c || [0, 0, 0]).slice(0, 3).map(v => Math.round(clamp01(v) * 255).toString(16).padStart(2, '0')).join('');
const fromHex = hex => [1, 3, 5].map(i => Math.round(parseInt(hex.slice(i, i + 2), 16) / 255 * 1000) / 1000);

// ---------------------------------------------------------------- field helpers

/** A number box. `set(value, final)` runs while typing or dragging (final=false) and when committed (final=true). */
function num(label, value, set, { unit = '', step = 0.1, min = -1e6, max = 1e6, digits = 2, hint = '', title = '' } = {}) {
  const id = fid();
  const el = html(`<div class="numfield">
      <label class="label" for="${id}" title="${esc(title || label)}">${esc(label)}</label>
      <div class="wrap"><input type="number" id="${id}" step="${step}" min="${min}" max="${max}" value="${esc(roundTo(value, digits))}" title="${esc(title || 'Drag sideways to change, click to type')}">${unit ? `<span class="unit">${esc(unit)}</span>` : ''}</div>
      ${hint ? `<span class="hint faint small">${hint}</span>` : ''}
    </div>`);
  const input = el.querySelector('input');
  const clamp = v => Math.min(max, Math.max(min, v));
  const read = () => { const v = parseFloat(input.value); return Number.isFinite(v) ? clamp(v) : null; };
  input.addEventListener('input', () => { const v = read(); if (v !== null) set(v, false); });
  input.addEventListener('change', () => {
    const v = read();
    if (v === null) { input.value = roundTo(value, digits); return; }
    if (String(v) !== input.value) input.value = roundTo(v, digits);
    set(v, true);
  });
  // Scrub: drag sideways on a box that isn't being typed in.
  input.addEventListener('pointerdown', e => {
    if (document.activeElement === input || e.button !== 0) return;
    e.preventDefault();
    const x0 = e.clientX, v0 = read() ?? 0;
    let dragged = false;
    input.setPointerCapture(e.pointerId);
    const mv = ev => {
      const dx = ev.clientX - x0;
      if (!dragged && Math.abs(dx) < 3) return;
      dragged = true;
      const k = ev.shiftKey ? 0.1 : ev.ctrlKey ? 10 : 1;
      const v = clamp(Math.round((v0 + Math.round(dx / 4) * step * k) / step) * step);
      input.value = roundTo(v, digits);
      set(v, false);
    };
    const up = ev => {
      input.removeEventListener('pointermove', mv); input.removeEventListener('pointerup', up);
      input.releasePointerCapture?.(ev.pointerId);
      if (dragged) set(read() ?? v0, true);
      else { input.focus(); input.select(); }
    };
    input.addEventListener('pointermove', mv); input.addEventListener('pointerup', up);
  });
  return el;
}

function roundTo(v, d) { const n = Number(v); return Number.isFinite(n) ? String(Math.round(n * 10 ** d) / 10 ** d) : ''; }

function text(label, value, set, { placeholder = '', multiline = false } = {}) {
  const id = fid();
  const el = html(`<label class="field" for="${id}"><span class="label">${esc(label)}</span>
      ${multiline ? `<textarea id="${id}" placeholder="${esc(placeholder)}">${esc(value || '')}</textarea>` : `<input type="text" id="${id}" value="${esc(value || '')}" placeholder="${esc(placeholder)}">`}</label>`);
  const input = el.querySelector('input, textarea');
  input.addEventListener('input', () => set(input.value, false));
  input.addEventListener('change', () => set(input.value, true));
  return el;
}

function check(label, value, set, hint = '') {
  const el = html(`<label class="check"><input type="checkbox" ${value ? 'checked' : ''}><span>${esc(label)}${hint ? ` <span class="faint small">${hint}</span>` : ''}</span></label>`);
  el.querySelector('input').addEventListener('change', e => set(e.target.checked, true));
  return el;
}

function select(label, value, options, set, extra = '') {
  const id = fid();
  const el = html(`<label class="field" for="${id}"><span class="label">${esc(label)} ${extra}</span><select id="${id}">
      ${options.map(([v, t]) => `<option value="${esc(v)}" ${String(v) === String(value) ? 'selected' : ''}>${esc(t)}</option>`).join('')}</select></label>`);
  el.querySelector('select').addEventListener('change', e => set(e.target.value, true));
  return el;
}

/** Three number boxes (plane axes: x right, y up, z forward). */
function vec3(label, arr, set, { unit = 'm', step = 0.05, digits = 3, names = ['X (right)', 'Y (up)', 'Z (fwd)'], hint = '' } = {}) {
  const v = [...(arr || [0, 0, 0])];
  const el = html(`<div class="insp-sub" role="group" aria-label="${esc(label)}"><span class="label-caps">${esc(label)}</span><div class="row3"></div>${hint ? `<span class="faint small">${hint}</span>` : ''}</div>`);
  const row = el.querySelector('.row3');
  names.forEach((name, i) => row.append(num(name, v[i], (val, final) => { v[i] = val; set([...v], final); }, { unit, step, digits })));
  return el;
}

function group(title, ...children) {
  const el = html(`<div class="insp-group">${title ? `<span class="label-caps">${title}</span>` : ''}</div>`);
  children.filter(Boolean).forEach(c => el.append(c));
  return el;
}

/**
 * A piece of a panel that shows checked numbers. Each new check draws it again, and nothing else in the panel: the numbers
 * come in a moment after a change, while the player may still be typing in a field.
 */
function live(ctx, draw) {
  const el = html('<div class="live"></div>');
  el.refresh = a => el.replaceChildren(...[draw(a)].flat().filter(Boolean));
  el.refresh(ctx.analysis);
  return el;
}

function row2(a, b) { const el = html(`<div class="row2"></div>`); el.append(a, ...(b ? [b] : [])); return el; }
function row3(...fields) { const el = html(`<div class="row3"></div>`); el.append(...fields); return el; }

/** A colour picker; `set([r, g, b], final)` while picking and when the picker closes. */
function colorField(label, color, set) {
  const id = fid();
  const el = html(`<label class="field" for="${id}"><span class="label">${esc(label)}</span><input type="color" id="${id}" value="${toHex(color)}"></label>`);
  const ci = el.querySelector('input');
  ci.addEventListener('input', () => set(fromHex(ci.value), false));
  ci.addEventListener('change', () => set(fromHex(ci.value), true));
  return el;
}

/** A 0 to 1 slider shown in percent; `set(value, final)`. */
function slider(label, value, set, title = '') {
  const id = fid();
  const pct = Math.round(clamp01(value) * 100);
  const el = html(`<label class="slider-field" for="${id}" title="${esc(title || label)}"><span>${esc(label)}</span><span class="mono">${pct}%</span><input type="range" id="${id}" min="0" max="100" value="${pct}"></label>`);
  const r = el.querySelector('input');
  r.addEventListener('input', () => { el.querySelector('.mono').textContent = `${r.value}%`; set(r.value / 100, false); });
  r.addEventListener('change', () => set(r.value / 100, true));
  return el;
}

function btnRow(...buttons) { const el = html('<div class="btn-row"></div>'); el.append(...buttons.filter(Boolean)); return el; }
function note(textHtml, kind = 'note') { return html(`<div class="notice ${kind}">${icon(kind === 'warn' ? 'warn' : 'info')}<div>${textHtml}</div></div>`); }
function button(label, ic, run, { primary = false, keys = '', title = '' } = {}) {
  const b = html(`<button type="button" class="btn ${primary ? 'primary' : ''}" title="${esc(title || label)}${keys ? ` (${esc(keys)})` : ''}">${ic ? icon(ic, 'sm') : ''}<span>${esc(label)}</span>${keys ? `<kbd>${esc(keys)}</kbd>` : ''}</button>`);
  b.onclick = run;
  return b;
}

// ---------------------------------------------------------------- inspector

/**
 * ctx: { spec, key ('plane' or a part key), count (selected parts), analysis, sourceMeshes, report,
 *        edit: { key, mode, sel: Set, el } | null, change(fn, final, opts), select(key), run(commandId), actions: {...} }
 */
export function renderInspector(host, ctx) {
  host.innerHTML = '';
  if (ctx.count > 1) return multiFields(host, ctx);
  const key = ctx.key || 'plane';
  const plane = key === 'plane';
  const { kind } = plane ? { kind: 'plane' } : parseKey(key);
  const item = plane ? null : getItem(ctx.spec, key);
  if (!plane && !item) { ctx.select('plane'); return; }
  const title = plane ? (ctx.spec.name || 'Plane') : kind === 'cockpit' ? 'Cockpit' : (item.name || KIND_LABEL[kind]);
  const head = html(`<div class="insp-head"><h2 title="${esc(title)}">${esc(title)}</h2></div>`);
  if (!plane) {
    if (kind !== 'cockpit') head.append(button('', 'copy', () => ctx.run('duplicate'), { title: 'Duplicate', keys: 'Shift+D' }));
    const del = button('', 'trash', () => ctx.run('delete'), { title: 'Delete', keys: 'X' });
    del.classList.add('danger');
    head.append(del);
    head.querySelectorAll('.btn').forEach(b => { b.className = 'icon-btn'; b.querySelector('kbd')?.remove(); b.querySelector('span:not(.i)')?.remove(); });
  }
  host.append(head);
  host.append(html(`<span class="insp-kind">${plane ? 'Plane settings' : esc(KIND_LABEL[kind])}${item?.mirror && (kind === 'wing' || kind === 'fuselage' || kind === 'shape' || hasTwin(item.position, item.mirror)) ? ' · mirrored (×2)' : ''}</span>`));

  const set = (fn, final, opts) => ctx.change(spec => { const it = plane ? spec : getItem(spec, key); if (it) fn(it, spec); }, final, opts);
  const nameField = () => text('Name', item.name, (v, f) => set(it => { it.name = v; }, f, { outline: true, inspector: false }));

  if (ctx.edit && ctx.edit.key === key) editTools(host, ctx, item, set);

  switch (kind) {
    case 'plane': planeFields(host, ctx, set); break;
    case 'fuselage': item.kind === 'mesh' ? meshFields(host, ctx, item, set, nameField) : loftFields(host, ctx, item, set, nameField); break;
    case 'shape': shapeFields(host, ctx, item, set, nameField); break;
    case 'wing': item.kind === 'panels' ? panelFields(host, ctx, item, set, nameField) : wingFields(host, ctx, item, set, nameField); break;
    case 'engine': engineFields(host, ctx, item, set, nameField); break;
    case 'rotor': rotorFields(host, ctx, item, set, nameField); break;
    case 'gear': gearFields(host, ctx, item, set, nameField); break;
    case 'tank': tankFields(host, ctx, item, set, nameField); break;
    case 'hardpoint': hardpointFields(host, ctx, item, set, nameField); break;
    case 'gun': gunFields(host, ctx, item, set, nameField); break;
    case 'reference': referenceFields(host, ctx, item, set, nameField); break;
    case 'decal': decalFields(host, ctx, item, set, nameField); break;
    case 'opening': openingFields(host, ctx, item, set, nameField); break;
    case 'instrument': instrumentFields(host, ctx, item, set, nameField); break;
    case 'light': lightFields(host, ctx, item, set, nameField); break;
    case 'cockpit': cockpitFields(host, ctx, item, set); break;
  }
}

const LAY = 'Straight onto the skin next to it, turned to lie flat, however far it floats or has sunk in';

function multiFields(host, ctx) {
  host.append(html(`<div class="insp-head"><h2>${ctx.count} parts selected</h2></div>`));
  host.append(html(`<span class="insp-kind">The last one you clicked is the active part (brighter in the view).</span>`));
  const g = group('Together');
  const grid = html('<div class="ops-grid"></div>');
  grid.append(button('Move', 'move', () => ctx.run('grab'), { keys: 'G' }), button('Rotate', 'rotate', () => ctx.run('rotate'), { keys: 'R' }),
    button('Scale', 'scale', () => ctx.run('scale'), { keys: 'S' }), button('Duplicate', 'copy', () => ctx.run('duplicate'), { keys: 'Shift+D' }),
    button('Hide', 'eyeOff', () => ctx.run('hide'), { keys: 'H' }), button('Frame', 'frame', () => ctx.run('frameSel'), { keys: 'F' }),
    button('Delete', 'trash', () => ctx.run('delete'), { keys: 'X' }), ctx.actions.canLayFlat?.() ? button('Lay on the skin', 'magnet', () => ctx.run('layOn'), { keys: 'Alt+G', title: LAY }) : '');
  g.append(grid);
  host.append(g);
  if (ctx.actions.combinable?.()) host.append(group('Join or cut', btnRow(...Object.entries(COMBINE).map(([op, o]) => button(o.label, { join: 'merge', cut: 'cut', overlap: 'inset' }[op], () => ctx.run(`combine-${op}`), { title: o.hint }))),
    check('Keep the parts I cut with', !!ctx.view?.keepCutters, v => ctx.actions.keepCutters(v), '(to cut something else too)'), html(`<span class="faint small">The active part, <b>${esc(ctx.activeName || 'the last you clicked')}</b>, is the one that stays.</span>`)));
  if (ctx.actions.makeable?.() === ctx.count) host.append(makeGroup(ctx));
  if (ctx.actions.instrumentsSelected?.() > 1) host.append(group('Instruments',
    btnRow(button('Line up', '', () => ctx.actions.arrange?.('row'), { title: 'All at the height and depth of the active one' }), button('Space evenly', '', () => ctx.actions.arrange?.('space'), { title: 'Equal gaps between the outer two' }),
      button('Same size', '', () => ctx.actions.arrange?.('size'), { title: 'The size of the active one' }), button('Face the pilot', 'cockpit', () => ctx.actions.arrange?.('face')))));
  host.append(note('Moving, rotating and scaling several parts turns and scales them around their middle (the median of their origins), like Blender.'));
}

function mirrorField(item, set, what = 'part') {
  return check('Mirror on the other side', item.mirror, v => set(it => { it.mirror = v; }, true, { outline: true }), `(a matching left ${what})`);
}

// ---------------------------------------------------------------- edit-mode tools

function editTools(host, ctx, item, set) {
  const e = ctx.edit;
  const { kind } = parseKey(e.key);
  const count = e.sel.size;
  const g = group(`Edit mode · ${esc(MODE_LABEL[e.mode])} select`);
  g.append(html(`<span class="faint small">${count ? `${countOf(e.mode, count)} selected.` : 'Nothing selected yet: click in the view, or drag a box.'} Tab goes back to Object mode.</span>`));
  const grid = html('<div class="ops-grid"></div>');
  const op = (label, ic, id, keys, title) => { const b = button(label, ic, () => ctx.run(id), { keys, title }); grid.append(b); return b; };
  op('Move', 'move', 'grab', 'G'); op('Rotate', 'rotate', 'rotate', 'R'); op('Scale', 'scale', 'scale', 'S');
  if (kind === 'fuselage') {
    op('Extrude ring', 'extrude', 'extrude', 'E', 'Copy the selected end ring and pull it out');
    op('Loop cut', 'loopcut', 'loopcut', 'Ctrl+R', 'Add a ring between two rings');
    op('Delete ring', 'trash', 'delete', 'X');
  } else if (item.recipe?.pipe) {
    op('Add point', 'extrude', 'extrude', 'E', 'One more point at the selected end');
    op('Point between', 'loopcut', 'loopcut', 'Ctrl+R', 'One more point between two');
    op('Delete', 'trash', 'delete', 'X');
  } else if (kind === 'shape') {
    op('Extrude', 'extrude', 'extrude', 'E', 'Pull the selected faces out');
    op('Inset', 'inset', 'inset', 'I', 'A smaller face inside each selected face');
    op('Loop cut', 'loopcut', 'loopcut', 'Ctrl+R', 'Cut a loop of edges across the quads');
    op('Merge', 'merge', 'merge', 'M');
    op('Delete', 'trash', 'delete', 'X');
    op('Subdivide', 'smooth', 'subdivideApply', '', 'Smooth the shape once and keep the new vertices');
    op('Outside out', 'refresh', 'recalc', 'Shift+N', 'Make every face point outwards');
    op('Flip faces', 'mirror', 'flip', '', 'Turn the selected faces inside out');
    op('Round these edges', 'smooth', 'roundEdges', '', 'Round the selected edges off');
    if (item.recipe?.round) op('Keep sharp', 'edge', 'sharpEdges', '', 'Take the selected edges out of the rounded ones');
    op('Hinge here', 'rotate', 'hingeHere', '', 'Make the shape turn about the selected edge in flight');
  } else if (kind === 'wing') {
    op('Sweep', 'wing', 'wingSweep', '', 'Drag to change the sweep');
    op('Dihedral', 'wing', 'wingDihedral', '', 'Drag to change the dihedral');
    op('Twist', 'rotate', 'wingTwist', '', 'Drag to twist the tip');
  }
  g.append(grid);
  if (kind === 'fuselage' && (e.mode === 'ring' || count)) {
    g.append(sectionPicker(ctx, count ? 'Cross-section of the selected rings' : 'Cross-section of every ring', true));
  }
  if (kind === 'wing' && e.mode === 'face' && count === 1) {
    const sid = [...e.sel][0];
    g.append(html(`<span class="faint small">Strip selected: its settings are highlighted below. G slides it along the span, S changes its chord.</span>`));
    ctx.focusSurface = String(sid).replace(/^s/, '');
  }
  if (ctx.edit.proportional) g.append(html(`<span class="faint small">Proportional editing is on (O): nearby vertices follow. Scroll while moving to change the circle.</span>`));
  host.append(g);
}

// ---------------------------------------------------------------- the plane

function planeFields(host, ctx, set) {
  const s = ctx.spec;
  const a = ctx.analysis;
  host.append(group('', text('Name', s.name, (v, f) => set(p => { p.name = v; }, f, { outline: true, inspector: false, title: true })),
    text('Built by', s.author, (v, f) => set(p => { p.author = v; if (p.origin && p.origin.source !== 'flyout') p.origin.builder = v || null; }, f, { inspector: false }), { placeholder: 'Your name' }),
    text('Description', s.description, (v, f) => set(p => { p.description = v || null; }, f, { inspector: false }), { multiline: true, placeholder: 'Optional: shown in the game\'s encyclopedia' })));

  if (s.origin?.source === 'flyout') {
    const box = note(`Converted from the Flyout craft <strong>${esc(s.origin.craft_name || '')}</strong>${s.origin.builder ? `, built by <strong>${esc(s.origin.builder)}</strong>` : ''}. The builder's credit stays with the plane.
        ${ctx.report?.length ? '<div style="margin-top:6px"><button type="button" class="btn small">What changed in conversion</button></div>' : ''}`);
    box.querySelector('button')?.addEventListener('click', () => ctx.actions.showReport());
    host.append(box);
  }

  const autoName = x => `Automatic: ${x?.donor ? donorLabel(x.donor) : 'picked from the engines and size'}`;
  // A helicopter (it has a main rotor) is built on a stock helicopter; a plane on a stock plane.
  const heli = (s.rotors || []).some(r => (r.role || 'main') === 'main');
  const donors = heli ? HELI_DONORS : DONORS;
  const donor = select(heli ? 'Stock helicopter it is built on' : 'Stock plane it is built on', s.donor in donors ? s.donor : 'auto',
    [['auto', autoName(a)], ...Object.keys(donors).map(k => [k, donorLabel(k)])], v => set(p => { p.donor = v; }, true));
  host.append(group('Built on', donor, live(ctx, x => { const auto = donor.querySelector('option[value="auto"]'); if (auto) auto.textContent = autoName(x); return null; }),
  html(`<span class="faint small">Your plane reuses this stock plane's systems, landing gear and weapon mounts (and its cockpit view, if you choose), and appears in hangars that offer it.</span>`)));

  host.append(paintSection(ctx, set));

  const rankAuto = x => (x?.game ? `Automatic: ${x.game.rank}` : 'Automatic');
  const rank = select('Rank needed', s.game?.rank ?? 'auto', [['auto', rankAuto(a)], ...[0, 1, 2, 3, 4, 5, 6].map(r => [r, String(r)])], v => set(p => { p.game = { ...(p.game || {}), rank: v === 'auto' ? undefined : +v }; }, true));
  host.append(group('Price and rank',
    row2(num('Price', s.game?.price_m || 0, (v, f) => set(p => { p.game = { ...(p.game || {}), price_m: v > 0 ? v : undefined }; }, f, { inspector: false }), { unit: 'M$', step: 5, min: 0, max: 5000, digits: 1 }),
      rank),
    live(ctx, x => {
      const auto = rank.querySelector('option[value="auto"]'); if (auto) auto.textContent = rankAuto(x);
      return html(`<span class="faint small">What it costs in missions. 0 works it out from weight, stealth and speed${x?.game ? ` (now ${x.game.price_m} million)` : ''}. Stock planes go from 11.5 to 390.</span>`);
    })));

  host.append(group('Weight',
    row2(num('Empty weight', s.mass?.empty_kg || 0, (v, f) => set(p => { p.mass = { ...(p.mass || {}), empty_kg: v }; }, f, { inspector: false }), { unit: 'kg', step: 50, min: 0, digits: 0 }),
      (s.tanks || []).length ? html(`<div class="numfield"><span class="label">Fuel</span><span>${Math.round(fuelOf(s)).toLocaleString('en-US')} kg in ${s.tanks.length === 1 ? 'its tank' : 'its tanks'}</span></div>`) : num((s.engines || []).length && s.engines.every(e => e.variant === 'electric') ? 'Battery' : 'Fuel', s.mass?.fuel_kg || 0, (v, f) => set(p => { p.mass = { ...(p.mass || {}), fuel_kg: v }; }, f, { inspector: false }), { unit: 'kg', step: 50, min: 0, digits: 0 })),
    live(ctx, x => html(`<span class="faint small">0 means "work it out from the shape"${x?.flight ? ` (now ${fmtKg(x.flight.empty_mass_kg)} empty, ${fmtKg(x.flight.fuel_mass_kg)} fuel)` : ''}.</span>`))));
  host.append(tanksGroup(ctx, s, set));
  host.append(balanceGroup(ctx, s, set));

  const h = s.handling || {}, hand = (k, v, f, o) => set(p => { const n = { ...(p.handling || {}) }; if (v == null) delete n[k]; else n[k] = v; p.handling = n; }, f, o);
  const answer = (k, label, title) => num(label, h[k] ?? 1, (v, f) => hand(k, v === 1 ? null : v, f, f ? undefined : { inspector: false }), { unit: '×', step: 0.1, min: 0.4, max: 2.5, digits: 2, title });
  const flies = 1 - (h.computer ?? 1);
  host.append(group('How it answers the stick',
    select('Feel', feelOf(h), [...FEELS.map(([k, t]) => [k, t]), ...(feelOf(h) === 'own' ? [['own', 'Your own settings']] : [])], v => { if (v !== 'own') set(p => { p.handling = withFeel(p.handling, v); }); }),
    feelDrawing(ctx),
    row3(answer('pitch_answer', 'Nose', 'How quickly the nose comes up and stops: 2 is twice as quick'), answer('roll_answer', 'Roll', 'How quickly a roll starts and stops'), answer('yaw_answer', 'Rudder', 'How quickly the nose swings left and right')),
    row2(num('Fastest roll', h.roll_rate_dps || 0, (v, f) => hand('roll_rate_dps', v > 0 ? Math.max(20, v) : null, f, f ? undefined : { inspector: false }), { unit: '°/s', step: 10, min: 0, max: 720, digits: 0, title: 'Stick all the way over; 0 is what suits its G limit' }),
      num('Stick smoothing', h.stick_smoothing_s || 0, (v, f) => hand('stick_smoothing_s', v > 0 ? v : null, f, f ? undefined : { inspector: false }), { unit: 's', step: 0.05, min: 0, max: 1, digits: 2, title: 'Spreads quick stick movements over this long' })),
    slider('You move the elevator yourself', flies, (v, f) => hand('computer', v > 0 ? Math.round((1 - v) * 100) / 100 : null, f, f ? undefined : { inspector: false }), 'At 0% the flight computer flies: it holds the limits and keeps the plane steady. At 100% the stick moves the surfaces, as in an old plane'),
    btnRow(button('Fly it now', 'play', () => ctx.flyNow(), { title: 'Fly in the app and feel it' }))));

  host.append(group('Limits the computer keeps',
    row2(num('G limit', s.handling?.g_limit || 0, (v, f) => set(p => { p.handling = { ...(p.handling || {}), g_limit: v }; }, f, { inspector: false }), { unit: 'g', step: 0.5, min: 0, max: 20, digits: 1 }),
      num('Angle-of-attack limit', s.handling?.aoa_limit_deg || 0, (v, f) => set(p => { p.handling = { ...(p.handling || {}), aoa_limit_deg: v }; }, f, { inspector: false }), { unit: '°', step: 1, min: 0, max: 90, digits: 0 })),
    html(`<span class="faint small">0 uses the stock plane's limits. The game's fly-by-wire keeps to both: the G limit (4 to 12 g) and the angle-of-attack limit (10 to 60°).</span>`)));

  const sensors = s.sensors || {};
  const setSensor = (k, v, f = true, o) => { set(p => { p.sensors = { ...(p.sensors || {}), [k]: v }; }, f, o); if (['own', 'radar', 'targeting_pod', 'radar_warning'].includes(k)) ctx.actions.cockpitPages?.(); };
  const sensorBox = group('Radar and sensors',
    select('Sensors in the game', sensors.own ? 'own' : 'stock', [['stock', 'The stock plane\'s'], ['own', 'This plane\'s own']], v => setSensor('own', v === 'own' ? true : undefined)));
  if (sensors.own) {
    sensorBox.append(check('Radar', sensors.radar, v => setSensor('radar', v)));
    if (sensors.radar) sensorBox.append(row2(
      num('Radar range', sensors.radar_range_km || 50, (v, f) => setSensor('radar_range_km', v, f, { inspector: false }), { unit: 'km', step: 5, min: 10, max: 150, digits: 0 }),
      num('Looks to each side', sensors.radar_angle_deg || 60, (v, f) => setSensor('radar_angle_deg', v, f, { inspector: false }), { unit: '°', step: 5, min: 15, max: 180, digits: 0 })));
    sensorBox.append(check('Infrared search and track', sensors.irst, v => setSensor('irst', v), 'spots planes and vehicles by sight from further off'));
    sensorBox.append(html(`<span class="faint small">Stock fighters have a 40 to 50 km radar that looks 30° to each side; bombers 50 km and 60°. More range and width draw more of the plane's power.</span>`));
  }
  host.append(sensorBox);

  if (sensors.own) {
    const defenceBox = group('Defences',
      check('Flares', sensors.countermeasures, v => setSensor('countermeasures', v), 'against heat seekers'));
    if (sensors.countermeasures) defenceBox.append(num('How many flares', sensors.flares || 0, (v, f) => setSensor('flares', v > 0 ? Math.round(v) : undefined, f, { inspector: false }), { step: 8, min: 0, max: 600, digits: 0, hint: '0 = as the stock plane' }));
    defenceBox.append(check('Radar jammer', sensors.jammer, v => setSensor('jammer', v), 'against radar-guided missiles; runs on the plane\'s power'),
      check('Targeting laser', sensors.targeting_pod, v => setSensor('targeting_pod', v), 'laser-guided weapons need it'));
    host.append(defenceBox);
  }

  const pr = s.protection || {};
  const setPr = (k, v) => set(p => { p.protection = { ...(p.protection || {}), [k]: v || undefined }; }, true);
  host.append(group('Protection',
    select('Armour', pr.armor || 'stock', [['stock', 'As on the stock plane'], ['none', 'None: bare airframe'], ['light', 'Light: rifle rounds'], ['medium', 'Medium: heavy machine guns'], ['heavy', 'Heavy: a ground attack plane\'s']], v => setPr('armor', v === 'stock' ? null : v)),
    ...[['cockpit', 'Round the cockpit'], ['engines', 'Round the engines'], ['wings', 'On the wings']].map(([k, label]) => select(label, pr[k] || '', [['', 'As the plane'], ['none', 'None'], ['light', 'Light'], ['medium', 'Medium'], ['heavy', 'Heavy']], v => setPr(k, v))),
    check('Self-sealing tanks', pr.self_sealing, v => setPr('self_sealing', v), 'leak a fifth as fast, catch fire half as easily'),
    html(`<span class="faint small">"Armour" goes round the cockpit, engines and body, half as thick on the wings, unless a place has its own. A tub round the cockpit alone weighs a sixth of plating everything. Its weight is in the weight list.</span>`), s.wings?.length && !heli ? whatIf(ctx, button) : null));

  const st = s.stealth || {};
  const setStealth = (k, v) => set(p => { p.stealth = { ...(p.stealth || {}), [k]: v || undefined }; }, true);
  const size = m2 => (m2 >= 1 ? m2.toFixed(1) : m2 >= 0.01 ? m2.toFixed(2) : m2.toFixed(4)) + ' m²';
  host.append(group('Stealth',
    select('Radar-absorbing coating', st.coating || 'none', [['none', 'None'], ['partial', 'Partial: edges and joints'], ['full', 'Full: skin and canopy']], v => setStealth('coating', v === 'none' ? null : v)),
    check('Curved intakes', st.hidden_intakes, v => setStealth('hidden_intakes', v), 'hide the engine faces from radar'),
    check('Shielded exhaust', st.shielded_exhaust, v => setStealth('shielded_exhaust', v), 'less than half the heat, and a smaller return from behind'),
    live(ctx, x => { const seen = x?.signature; return [seen ? html(`<table class="seen-table"><thead><tr><th></th><th>Radar size</th><th>A fighter's radar sees it at</th>${seen.stores_m2 ? '<th>With weapons outside</th>' : ''}</tr></thead><tbody>
      ${[['Front', seen.front_m2, seen.front_km, seen.armed_front_km], ['Side', seen.side_m2, seen.side_km, seen.armed_side_km], ['Behind', seen.rear_m2, seen.rear_km, seen.armed_rear_km]].map(([k, m2, km, armed]) => `<tr><td>${k}</td><td class="num">${size(m2)}</td><td class="num">${Math.round(km)} km</td>${seen.stores_m2 ? `<td class="num">${Math.round(armed)} km</td>` : ''}</tr>`).join('')}</tbody></table>`) : null,
    seen ? html(`<span class="faint small">${seen.front_causes?.length ? `From the front it's mostly ${esc(seen.front_causes[0])}. ` : ''}Shape counts most: sweep the edges, cant the fins and avoid flat sides. ${seen.stores_m2 ? 'The last column counts one weapon on each outside station, the smallest kind it takes: bombs and racks add more. Weapons inside a bay add nothing. ' : ''}${seen.bays_open_m2 ? 'Open bay doors' + (seen.gear_down_m2 ? ' and lowered gear' : '') + ' make it easier to see while they are open. ' : ''}Stock planes go from 0.001 m² (stealth jets) to 0.6 m² (attack planes). By eye it's seen from ${(seen.visible_m / 1000).toFixed(1)} km.</span>`) : null]; })));

  const never = new Set(s.loadout?.never || []);
  const neverBox = group('Never carries');
  [...WEAPONS, ['nuclear', 'Nuclear weapons']].forEach(([k, label]) => neverBox.append(check(label, never.has(k), v => set(p => {
    const n = new Set(p.loadout?.never || []); v ? n.add(k) : n.delete(k);
    p.loadout = n.size ? { ...(p.loadout || {}), never: [...n] } : undefined;
  }, true))));
  neverBox.append(html(`<span class="faint small">Kept off every station in the game, whatever the stock plane offers there (for example no heat-seeking missiles on a strike plane). Each hardpoint also has its own list.</span>`));
  host.append(neverBox);

  const resize = html(`<div class="insp-group"><span class="label-caps">Resize the whole plane</span>
      <div class="row2" style="align-items:end"><div class="numfield"><label class="label" for="rs">Scale by</label><div class="wrap"><input type="number" id="rs" value="1.1" step="0.05" min="0.2" max="5"><span class="unit">×</span></div></div>
      <button type="button" class="btn">Resize</button></div>
      <span class="faint small">Scales every part and position. Engine power stays the same.</span></div>`);
  resize.querySelector('button').addEventListener('click', () => {
    const f = parseFloat(resize.querySelector('input').value);
    if (Number.isFinite(f) && f > 0.1 && f < 10 && f !== 1) ctx.actions.resize(f);
  });
  host.append(resize);
}

// ---------------------------------------------------------------- paint and materials

const materialLabel = (m, i) => `${m?.name || `Colour ${i + 1}`} (${KIND_WORD[m?.kind] || 'paint'})`;

/** A colour chip for a palette entry (glass over a checker, light colours glowing). */
function swatch(m) {
  const c = m?.color || [0.6, 0.62, 0.64, 1];
  const a = m?.kind === 'glass' ? Math.max(0.2, Math.min(1, c[3] ?? 0.25)) : 1;
  return `<span class="swatch ${m?.kind === 'glass' ? 'see' : ''} ${m?.kind === 'light' ? 'glow' : ''}" style="--sw:rgba(${c.slice(0, 3).map(v => Math.round(clamp01(v) * 255)).join(',')},${a})" aria-hidden="true"></span>`;
}

/** The select value for a part's material id: the palette position, or '' (none). */
const materialValue = (spec, id) => { const i = id ? paletteOf(spec).findIndex(m => m && m.id === id) : -1; return i >= 0 ? String(i) : ''; };

/** The id for a chosen select value (a palette position), giving the entry an id when it has none; null for anything else. */
function pickMaterial(spec, v) {
  const m = /^\d+$/.test(String(v)) ? paletteOf(spec)[+v] : null;
  if (!m) return null;
  m.id ||= newMaterialId();
  return m.id;
}

/** A "Material" select: `none` first, then `extra` options, then the palette. `apply(value)` runs on a choice. */
function materialField(ctx, label, value, apply, { none = 'Plane paint', extra = [], hint = '', quiet = false } = {}) {
  const pal = paletteOf(ctx.spec);
  const el = select(label, value, [['', none], ...extra, ...pal.map((m, i) => [String(i), materialLabel(m, i)])], apply);
  if (!quiet && (hint || !pal.length)) {
    el.append(html(`<span class="faint small">${hint || 'Make more colours, glass and light colours in the plane\'s settings: click empty space in the view.'}</span>`));
  }
  return el;
}

/** How the palette entry at position i is used: parts pointing at it, and (converted pieces) the furthest position they use. */
function materialUse(spec, sourceMeshes, i) {
  const id = paletteOf(spec)[i]?.id;
  let parts = 0, lastKept = -1;
  const byId = o => { if (id && o?.material_id === id) parts++; };
  (spec.fuselages || []).forEach(byId);
  (spec.shapes || []).forEach(byId);
  for (const o of spec.openings || []) { byId(o); byId({ material_id: o.frame_material_id }); }
  for (const w of spec.wings || []) {
    byId(w);
    (w.surfaces || []).forEach(byId);
    for (const p of w.panels || []) { if (p.material === i) parts++; for (const s of p.surfaces || []) if (s.material === i) parts++; }
  }
  // Bodies kept from a converted plane point at the palette by position, in their saved mesh.
  for (const f of spec.fuselages || []) {
    const t = f.kind === 'mesh' ? sourceMeshes?.[f.mesh_index]?.materials : null;
    if (!Array.isArray(t)) continue;
    if (t.includes(i)) parts++;
    for (const v of t) lastKept = Math.max(lastKept, v);
  }
  return { parts, lastKept };
}

/** Removes palette entry i: parts using it fall back to the plane paint (a surface to its wing's); later positions move up. */
function removeMaterial(spec, i) {
  const pal = spec.materials || [];
  const id = pal[i]?.id;
  pal.splice(i, 1);
  const byId = o => { if (o && id && o.material_id === id) o.material_id = null; };
  const shift = v => (v === i ? null : v > i ? v - 1 : v);
  (spec.fuselages || []).forEach(byId);
  (spec.shapes || []).forEach(byId);
  for (const o of spec.openings || []) { byId(o); if (id && o.frame_material_id === id) o.frame_material_id = null; }
  for (const w of spec.wings || []) {
    byId(w);
    (w.surfaces || []).forEach(byId);
    for (const p of w.panels || []) {
      if (Number.isInteger(p.material)) p.material = shift(p.material);
      for (const s of p.surfaces || []) if (Number.isInteger(s.material)) s.material = shift(s.material);
    }
  }
}

const NEW_MATERIAL = {
  paint: n => ({ name: `Paint ${n}`, color: [0.8, 0.8, 0.78, 1], metallic: 0, smoothness: 0.3 }),
  glass: n => ({ name: `Glass ${n}`, color: [0.55, 0.65, 0.72, 0.25], metallic: 0.2, smoothness: 0.95 }),
  light: n => ({ name: `Light colour ${n}`, color: [1, 0.85, 0.5, 1], metallic: 0, smoothness: 0.5 }),
};

/** One-click plane paints: the colours real air forces and trainers use (and bare metal). */
const PAINT_SCHEMES = [
  { name: 'Air-superiority grey', color: [0.56, 0.59, 0.62], metallic: 0.1, smoothness: 0.35 },
  { name: 'Navy blue-grey', color: [0.34, 0.40, 0.48], metallic: 0.1, smoothness: 0.35 },
  { name: 'Dark grey', color: [0.27, 0.29, 0.31], metallic: 0.1, smoothness: 0.3 },
  { name: 'Desert tan', color: [0.74, 0.64, 0.47], metallic: 0, smoothness: 0.25 },
  { name: 'Olive drab', color: [0.33, 0.35, 0.22], metallic: 0, smoothness: 0.2 },
  { name: 'Forest green', color: [0.20, 0.30, 0.20], metallic: 0, smoothness: 0.25 },
  { name: 'Arctic white', color: [0.90, 0.91, 0.92], metallic: 0.05, smoothness: 0.45 },
  { name: 'Bare metal', color: [0.74, 0.75, 0.77], metallic: 0.85, smoothness: 0.7 },
  { name: 'Gloss black', color: [0.07, 0.07, 0.08], metallic: 0.2, smoothness: 0.8 },
  { name: 'Trainer red', color: [0.76, 0.13, 0.11], metallic: 0.05, smoothness: 0.55 },
  { name: 'Trainer yellow', color: [0.93, 0.71, 0.12], metallic: 0.05, smoothness: 0.55 },
];

/** The plane's "Paint and materials": the plane paint, the stock-livery switch and the palette with its editor. */
function paintSection(ctx, set) {
  const s = ctx.spec;
  const paint = s.paint || {};
  const g = group('Paint and materials');
  const pset = (fn, f) => set(p => { p.paint = { ...(p.paint || {}) }; fn(p.paint); }, f, { inspector: false });
  const schemes = html(`<div class="field"><span class="label">Quick schemes</span><div class="schemes" role="group" aria-label="Quick paint schemes">${PAINT_SCHEMES.map((sc, i) =>
    `<button type="button" class="scheme" data-i="${i}" title="${esc(sc.name)}" aria-label="Paint it ${esc(sc.name)}" style="--c:rgb(${sc.color.map(v => Math.round(v * 255)).join(',')})${sc.metallic > 0.5 ? ';--sheen:1' : ''}"></button>`).join('')}</div></div>`);
  schemes.querySelectorAll('.scheme').forEach(b => b.onclick = () => {
    const sc = PAINT_SCHEMES[+b.dataset.i];
    set(p => { p.paint = { ...(p.paint || {}), base_color: [...sc.color, 1], metallic: sc.metallic, smoothness: sc.smoothness, stock_livery: false }; }, true);
  });
  g.append(schemes);
  g.append(row2(colorField('Plane paint', paint.base_color || [0.6, 0.62, 0.64, 1], (c, f) => pset(pp => { pp.base_color = [...c, (pp.base_color || [])[3] ?? 1]; }, f)),
    html(`<span class="faint small" style="align-self:end">For every part without a material of its own${(s.materials || []).some(m => (m?.kind || 'paint') === 'paint') ? ' (parts with their own colours below keep them)' : ''}.</span>`)));
  g.append(row2(slider('Metallic', paint.metallic ?? 0, (v, f) => pset(pp => { pp.metallic = v; }, f)),
    slider('Smoothness', paint.smoothness ?? 0.3, (v, f) => pset(pp => { pp.smoothness = v; }, f), 'Rough (0 %) to glossy (100 %)')));
  g.append(row2(select('Skin detail', paint.skin || 'panels', SKIN_STYLES, v => set(p => { p.paint = { ...(p.paint || {}), skin: v }; }, true)),
    select('Wear', String(paint.wear ?? 1), WEAR_LEVELS.map(([k, n]) => [String(k), n]), v => set(p => { p.paint = { ...(p.paint || {}), wear: +v }; }, true))));
  g.append(check('Use the stock livery in the game instead of these colours', paint.stock_livery, v => set(p => { p.paint = { ...(p.paint || {}), stock_livery: v }; }, true)));
  g.append(html(`<span class="faint small">${paint.stock_livery
    ? 'The game paints the plane with the stock plane\'s liveries (and Workshop liveries), mapped on from above. The builder still shows your colours.'
    : 'The game paints the plane in these colours, glass and lights included.'}</span>`));

  const list = html(`<div class="insp-sub"><span class="label-caps">Colours, glass and lights</span><div class="mat-list" role="list"></div>
      <div class="btn-row"></div></div>`);
  const host = list.querySelector('.mat-list');
  const draw = () => {
    host.innerHTML = '';
    const pal = paletteOf(ctx.spec);
    if (openMaterial >= pal.length) openMaterial = -1;
    if (!pal.length) host.append(html(`<span class="muted small">None yet: every part wears the plane paint. Add paint, glass or a light colour, then pick it in a part's settings.</span>`));
    pal.forEach((m, i) => {
      const open = openMaterial === i;
      const row = html(`<div class="mat-item" role="listitem"><button type="button" class="mat-row" aria-expanded="${open}" title="${open ? 'Close' : 'Edit this colour'}">${swatch(m)}<span class="nm">${esc(m?.name || `Colour ${i + 1}`)}</span><span class="tag">${esc(KIND_WORD[m?.kind] || 'paint')}</span></button></div>`);
      row.querySelector('.mat-row').onclick = () => { openMaterial = open ? -1 : i; draw(); host.querySelectorAll('.mat-row')[i]?.focus(); };
      if (open) row.append(materialEditor(ctx, m, i));
      host.append(row);
    });
  };
  draw();
  const add = kind => ctx.change(spec => {
    const pal = (spec.materials ||= []);
    const n = pal.filter(m => (m?.kind || 'paint') === kind).length + 1;
    pal.push({ id: newMaterialId(), kind, ...NEW_MATERIAL[kind](n) });
    openMaterial = pal.length - 1;
  }, true);
  list.querySelector('.btn-row').append(button('Add paint', 'plus', () => add('paint')), button('Add glass', 'plus', () => add('glass')), button('Add light colour', 'plus', () => add('light')));
  g.append(list);
  return g;
}

/** The editor under an open palette row: name, kind, colour (and opacity for glass), metallic, smoothness, delete. */
function materialEditor(ctx, m, i) {
  const at = (fn, final = true) => ctx.change(spec => { const x = paletteOf(spec)[i]; if (x) fn(x, spec); }, final);
  const el = html('<div class="mat-edit"></div>');
  const kind = m.kind || 'paint';
  const color = m.color || [0.6, 0.62, 0.64, 1];
  el.append(text('Name', m.name, (v, f) => at(x => { x.name = v; }, f)));
  el.append(select('Kind', kind, MATERIAL_KINDS, v => at(x => {
    const c = x.color || [0.6, 0.62, 0.64, 1];
    x.kind = v;
    // Glass starts mostly see-through; paint and lights are solid.
    x.color = [c[0], c[1], c[2], v === 'glass' ? ((c[3] ?? 1) > 0.9 ? 0.3 : c[3]) : 1];
  })));
  el.append(row2(colorField('Colour', color, (c, f) => at(x => { x.color = [...c, (x.color || [])[3] ?? 1]; }, f)),
    kind === 'glass' ? slider('Opacity', color[3] ?? 0.25, (v, f) => at(x => { x.color = [...(x.color || color).slice(0, 3), v]; }, f), 'How solid the glass is: 0 % is clear (the view shows at least 20 %)') : null));
  el.append(row2(slider('Metallic', m.metallic ?? 0, (v, f) => at(x => { x.metallic = v; }, f)),
    slider('Smoothness', m.smoothness ?? 0.3, (v, f) => at(x => { x.smoothness = v; }, f), 'Rough (0 %) to glossy (100 %)')));
  if (kind === 'paint') el.append(select('Skin detail', m.skin || '', [['', 'Same as the plane'], ...SKIN_STYLES], v => at(x => { if (v) x.skin = v; else delete x.skin; })));
  if (m.finish) el.append(html(`<span class="faint small">Surface in Flyout: ${esc(m.finish)}. OpenPlane draws it as this plain colour.</span>`));
  const use = materialUse(ctx.spec, ctx.sourceMeshes, i);
  const kept = i <= use.lastKept;
  const del = button('Delete', 'trash', () => { openMaterial = -1; at((x, spec) => removeMaterial(spec, i)); },
    { title: kept ? 'Pieces kept from the converted plane find their colours by their place in this list, so only colours after theirs can be deleted.' : 'Delete this colour (parts using it go back to the plane paint)' });
  del.classList.add('danger');
  if (kept) del.disabled = true;
  el.append(html(`<span class="faint small">${use.parts ? `Used by ${use.parts} part${use.parts === 1 ? '' : 's'}.` : 'Not used by any part yet.'}${kept ? ' Pieces kept from the converted plane use this list, so it stays; you can still change its colour.' : ''}</span>`), btnRow(del));
  return el;
}

// ---------------------------------------------------------------- bodies

/** Where the plane balances: worked out from its parts, or put somewhere by the builder, as a designer does by moving fuel and equipment. */
/** The fuel: in the wings by itself, or in tanks the player puts where they want. */
function tanksGroup(ctx, s, set) {
  const mine = s.tanks || [], g = group('Fuel tanks');
  if (!mine.length) {
    g.append(html('<span class="faint small">The fuel is in the wings by itself. Place tanks to decide where it weighs.</span>'), live(ctx, x => balanceBar(x?.flight)),
      btnRow(button('Place the tanks myself', 'drop', () => set(p => { p.tanks = firstTanks(ctx.analysis?.flight, () => newId('tank')); }, true, { outline: true }), { title: 'Puts the same fuel into two tanks in the body and one in each wing, for you to move' })));
    return g;
  }
  mine.forEach(t => { const b = button(`${t.name || 'Fuel tank'}: ${Math.round(+t.kg || 0).toLocaleString('en-US')} kg${t.mirror ? ' ×2' : ''}`, 'drop', () => ctx.select(`tank:${t.id}`)); b.classList.add('wide'); g.append(b); });
  g.append(live(ctx, x => balanceBar(x?.flight)), btnRow(button('Put the fuel back into the wings', 'undo', () => set(p => { p.mass = { ...(p.mass || {}), fuel_kg: Math.round(fuelOf(p)) }; delete p.tanks; }, true, { outline: true }), { title: 'Takes the tanks out and keeps the amount of fuel' })));
  return g;
}

function balanceGroup(ctx, s, set) {
  const own = s.mass?.center_of_mass, now = ctx.analysis?.flight, R = v => Math.round(v * 100) / 100;
  const put = v => set(p => { p.mass = { ...(p.mass || {}), center_of_mass: v }; }, true);
  const at = i => (v, f) => set(p => { const c = p.mass?.center_of_mass || own; p.mass = { ...(p.mass || {}), center_of_mass: [0, 1, 2].map(k => (k === i ? v : c[k] || 0)) }; }, f, { inspector: false });
  const g = group('Balance', check('Place the centre of gravity myself', !!own, v => put(v ? [0, R(now?.center_of_mass[1] || 0), R(now?.center_of_mass[2] || 0)] : null), '(as designers do by moving fuel and equipment)'));
  if (own) g.append(row2(num('Balance point forward', own[2] || 0, at(2), { unit: 'm', step: 0.05 }), num('Balance point up', own[1] || 0, at(1), { unit: 'm', step: 0.05 })));
  g.append(live(ctx, x => {
    const f = x?.flight; if (!(f?.mean_chord_m > 0)) return null;
    const m = f.static_margin_percent, say = m < 0 ? 'the nose wants to swing round: it needs its fly-by-wire' : m < 3 ? 'very nimble' : m < 15 ? 'steady and nimble' : 'steady, slower to turn';
    return html(`<span class="faint small">Now at ${fmt(f.center_of_mass[2], 2)} m, ${fmt(Math.abs(m), 0)}% ${m < 0 ? 'behind' : 'ahead of'} the point where the lift acts: ${say}.</span>`);
  }), btnRow(button('Balance it for me', 'check', () => { const f = ctx.analysis?.flight; if (f?.mean_chord_m > 0) put([0, R(f.center_of_mass[1]), R(f.neutral_point_z + 0.05 * f.mean_chord_m)]); }, { title: 'Puts the centre of gravity 5% ahead of the point where the lift acts: steady, and it still turns well' })));
  return g;
}

/** New numbers for where a part stands: the hinge it turns on goes along, as it does when you drag the part. */
function place(it, p) {
  const m = it.motion;
  if (m?.pivot) {
    const was = { at: it.position || [0, 0, 0], q: eulerToQuat(it.rotation_deg || [0, 0, 0]), s: it.scale || [1, 1, 1] };
    const now = { at: p.position || was.at, q: p.rotation_deg ? eulerToQuat(p.rotation_deg) : was.q, s: p.scale || was.s };
    const own = quatRotate(quatConj(was.q), vec.sub(m.pivot, was.at)).map((v, i) => v / (was.s[i] || 1) * (now.s[i] || 1));
    const r4 = a => a.map(v => Math.round(v * 1e4) / 1e4);
    it.motion = { ...m, pivot: r4(vec.add(now.at, quatRotate(now.q, own))), ...(p.rotation_deg && m.axis ? { axis: r4(vec.norm(quatRotate(now.q, quatRotate(quatConj(was.q), m.axis)))) } : {}) };
  }
  Object.assign(it, p);
}

function transformGroup(item, set, { rotation = true, scale = null, positionLabel = 'Position' } = {}) {
  const g = group('Transform', vec3(positionLabel, item.position, (v, f) => set(it => place(it, { position: v }), f)));
  if (rotation) g.append(vec3('Rotation', item.rotation_deg || [0, 0, 0], (v, f) => set(it => place(it, { rotation_deg: v }), f), { unit: '°', step: 1, digits: 2 }));
  if (scale === 'vec') g.append(vec3('Scale', item.scale || [1, 1, 1], (v, f) => set(it => place(it, { scale: v }), f), { unit: '×', step: 0.05, digits: 3 }));
  if (scale === 'one') g.append(num('Scale', item.scale ?? 1, (v, f) => set(it => { it.scale = v; }, f), { unit: '×', step: 0.05, min: 0.05, max: 20, digits: 3 }));
  return g;
}

/** The interior checkbox of a body or shape (deleted when off, as the saved file leaves it out). */
function interiorField(item, set) {
  return check('Interior piece', item.interior, v => set(it => { if (v) it.interior = true; else delete it.interior; }, true, { outline: true }), '(seen from the cockpit, no drag)');
}

/** Buttons with little pictures: [key, label, svg]. */
function pictures(list, run, now = null) {
  const grid = html('<div class="pic-grid"></div>');
  for (const [key, label, pic] of list) {
    const b = html(`<button type="button" class="pic-btn" title="${esc(label)}" aria-pressed="${key === now}">${pic}<span>${esc(label)}</span></button>`);
    b.onclick = () => run(key);
    grid.append(b);
  }
  return grid;
}

/** The ready-made cross-sections and the player's own; in Edit mode for the selected rings, with copy, paste, blend and keep. */
function sectionPicker(ctx, title, editing) {
  const A = ctx.actions, el = html(`<div class="insp-sub"><span class="label-caps">${esc(title)}</span></div>`), mine = A.mySections();
  el.append(pictures(RING_SECTIONS.map(s => [s.id, s.label, sectionPicture(s.id)]), id => A.section(id)));
  if (mine.length) el.append(html('<span class="faint small">My cross-sections</span>'), pictures(mine.map(p => [p.id, p.name, sectionPicture(p.section)]), id => A.section(mine.find(p => p.id === id).section)));
  const sh = A.shouldersNow();
  if (sh) {
    const o = shouldersOf(sh), field = (label, k, more) => num(label, o[k], (v, fin) => A.setShoulders({ [k]: v }, fin), { step: 0.02, digits: 2, ...more });
    el.append(row3(field('Body', 'body', { min: 0.1, max: 1, title: 'How much of the width is body; the rest runs out into the edge' }), field('Edge height', 'edge', { min: -0.8, max: 0.8, title: 'Where the edge lies: 0 the middle, 1 the top, -1 the bottom' }), field('Edge thickness', 'thick', { min: 0.01, max: 0.6, title: 'As a share of the height' })));
  }
  if (!editing) return el;
  const pose = A.poseNow();
  if (pose) {
    const at = (label, k, more) => num(label, pose[k], (v, fin) => A.setPose({ [k]: v }, fin), more);
    el.append(html('<span class="label-caps">Where the ring stands</span>'), row3(at('To the side', 'x', { unit: 'm', step: 0.02, title: 'Moves only this ring sideways, so a duct can run from the cheek of the body to its middle' }),
      at('Top forward', 'top', { unit: '°', step: 1, min: -75, max: 75, digits: 1, title: 'Leans the ring: a raked intake lip or a slanted nozzle' }),
      at('Outside forward', 'side', { unit: '°', step: 1, min: -75, max: 75, digits: 1, title: 'Turns the ring to the side: a swept intake lip' })));
  }
  const row = html('<div class="btn-row"></div>'), n = A.ringsPicked();
  const add = (label, run, on, title) => { const b = button(label, '', run, { title }); b.classList.add('small'); b.disabled = !on; row.append(b); };
  add('Copy', A.copySection, n === 1, 'Remember the selected ring\'s shape, also for other bodies and planes');
  add('Paste', () => A.section(A.copiedSection()), !!A.copiedSection(), 'Give the rings the copied shape, in the size they have');
  add('Blend', A.blendSections, n >= 2, 'The rings between the first and the last selected one go from the one\'s shape to the other\'s');
  add('Straight back', A.straightBack, n === 1, 'The rings behind this one get its width: a straight body to the tail, like an F-16\'s');
  add('Keep…', A.keepSection, n === 1, 'Save the selected ring\'s shape for every plane');
  el.append(row);
  return el;
}

/** Nose and tail shapes: one click, then the length and how high the tip is. */
function endsGroup(ctx, f) {
  const A = ctx.actions, g = group('Nose and tail');
  for (const nose of [true, false]) {
    const now = A.endOf(nose), what = nose ? 'Nose' : 'Tail';
    g.append(html(`<span class="faint small">${what}</span>`), pictures(ENDS.map(e => [e.id, (!nose && e.tail) || e.label, endPicture(e.id, nose)]), id => A.shapeEnd(nose, { id }, true), now?.id));
    if (!now) continue;
    g.append(row2(num(`${what} length`, now.length, (v, fin) => A.shapeEnd(nose, { length: v }, fin), { unit: 'm', step: 0.1, min: 0.05 }),
      num('Tip up / down', now.rise, (v, fin) => A.shapeEnd(nose, { rise: v }, fin), { unit: 'm', step: 0.05 })));
    if (now.starts.length > 1) g.append(select('Starts at', now.starts[0][0], now.starts, v => A.shapeEnd(nose, { shoulder: +v, length: null }, true)));
  }
  g.append(html('<span class="faint small">Puts new rings there, in the body\'s own cross-section. The rest stays as it is.</span>'));
  return g;
}

/** The intake's slant: how far its lower lip, and on a duct beside the body its outer lip, stands back. */
function slantFields(f, set) {
  const now = slantOf(f), el = html('<div class="insp-sub"></div>'), beside = f.mirror || Math.abs(f.position?.[0] || 0) > 0.05;
  const one = (label, k, title) => {
    const id = fid(), v = Math.round(now[k]), row = html(`<label class="slider-field" for="${id}" title="${esc(title)}"><span>${esc(label)}</span><span class="mono">${v}°</span><input type="range" id="${id}" min="-60" max="60" value="${v}"></label>`), r = row.querySelector('input');
    const put = fin => { row.querySelector('.mono').textContent = `${r.value}°`; set(it => { it.rings = withSlant(it, { [k]: +r.value }).rings; }, fin); };
    r.addEventListener('input', () => put(false)); r.addEventListener('change', () => put(true));
    return row;
  };
  el.append(one('Intake slant: lower lip back', 'lower', 'Left of the middle the upper lip stands back instead'));
  if (beside) el.append(one('Intake slant: outer lip back', 'outer', 'Sweeps the mouth like the wing, as on a stealth jet'));
  return el;
}

/** The edge of the body's tail end: straight, pointed or saw-toothed, with its depth and teeth. */
function edgeFields(f, set) {
  const e = edgeOf(f), to = want => (v, fin) => set(it => { it.rings = withEdge(it, want(v)).rings; }, fin), el = html('<div class="insp-sub"><span class="faint small">Edge of the tail end, seen from above</span></div>');
  el.append(pictures(EDGES.map(k => [k.id, k.label, edgePicture(k.id)]), id => to(kind => ({ kind }))(id, true), e.kind));
  if (e.kind === 'straight') return el;
  const deep = num(e.kind === 'saw' ? 'Teeth reach back' : 'Point reaches back', e.deep, to(deep => ({ deep })), { unit: 'm', step: 0.05, min: 0.02, title: 'How far the edge runs out behind the end' });
  el.append(e.kind === 'saw' ? row2(num('Teeth', e.teeth, to(teeth => ({ teeth })), { step: 1, min: 2, max: mostTeeth(f), digits: 0, title: 'More sides around the body allow more teeth' }), deep) : deep);
  return el;
}

function loftFields(host, ctx, f, set, nameField) {
  host.append(group('', nameField(), mirrorField(f, set, 'body (for twin booms or pods)')));
  host.append(group('Look', materialField(ctx, 'Material', materialValue(ctx.spec, f.material_id), v => set((it, spec) => { it.material_id = pickMaterial(spec, v); }, true)),
    interiorField(f, set)));
  host.append(transformGroup(f, set));
  const sideOptions = [['12', 'Low (12 sides)'], ['16', 'Medium (16)'], ['24', 'Smooth (24)'], ['32', 'Very smooth (32)'], ['48', 'Ultra (48)'], ['64', 'Finest (64)']];
  const sides = String(f.sides || 24);
  if (!sideOptions.some(o => o[0] === sides)) sideOptions.push([sides, `${sides} sides`]);
  sideOptions.sort((a, b) => +a[0] - +b[0]);
  host.append(group('Surface',
    row2(select('Sides around', sides, sideOptions, v => ctx.actions.setSides(parseInt(v, 10))),
      select('Smooth along the body', String(f.smooth || 0), [['0', 'Off'], ['1', 'Smooth (×2 rings)'], ['2', 'Smoother (×4)'], ['3', 'Smoothest (×8)']], v => set(it => { if (!(+it.smooth > 0) && !it.fair) it.fair = true; it.smooth = parseInt(v, 10); }, true))),
    ...(+f.smooth > 0 ? [check('Straight parts stay straight', !!f.fair, v => set(it => { if (v) it.fair = true; else delete it.fair; }, true), '(no swelling between the rings)')] : []),
    html(`<span class="faint small">Smoothing curves the body through its rings (in the game too). Press <kbd>Tab</kbd> to edit the rings and their vertices.</span>`)));

  host.append(curveGroup(ctx, f, set));
  if (!ctx.edit) host.append(group('', sectionPicker(ctx, 'Cross-section of the whole body', false)));
  host.append(endsGroup(ctx, f));

  if (f.tilts || tiltingEngines(ctx.spec)) host.append(group('Tilting', check('Tilts up with the propellers', f.tilts, v => set(it => { if (v) it.tilts = true; else delete it.tilts; }, true), '(a tilting engine\'s nacelle)'), ...(f.tilts ? [tiltSlider(ctx)] : [])));
  host.append(group('Open ends',
    row2(num('Open nose, depth', f.open_nose || 0, (v, fin) => set(it => { it.open_nose = Math.max(0, v); }, fin), { unit: 'm', step: 0.1, min: 0 }),
      num('Open tail, depth', f.open_tail || 0, (v, fin) => set(it => { it.open_tail = Math.max(0, v); }, fin), { unit: 'm', step: 0.1, min: 0 })),
    html(`<span class="faint small">Hollows the body out from its end: an air intake at the nose, a jet's nozzle at the tail. 0 keeps it closed.</span>`),
    +f.open_nose > 0 && slantOf(f) ? slantFields(f, set) : '', tailRing(f) ? edgeFields(f, set) : ''));

  const list = html(`<div class="insp-group"><span class="label-caps">Rings (nose to tail)</span><div class="ring-list"></div>
      <div class="btn-row"><button type="button" class="btn small" data-add="nose">${icon('plus', 'sm')}Ring at nose</button><button type="button" class="btn small" data-add="tail">${icon('plus', 'sm')}Ring at tail</button></div></div>`);
  const rl = list.querySelector('.ring-list');
  const order = (f.rings || []).map((r, i) => ({ r, i })).sort((a, b) => (b.r.z - a.r.z) || (a.i - b.i));
  const selRings = ctx.edit?.key && ctx.edit.mode === 'ring' ? ctx.edit.sel : new Set();
  order.forEach(({ r, i }, n) => {
    const custom = Array.isArray(r.points) && r.points.length >= 3;
    const row = html(`<div class="ring-row" aria-current="${selRings.has(i)}">
        <div class="ring-head"><button type="button" class="pick" title="Select this ring in Edit mode">Ring ${n + 1}${n === 0 ? ' · nose' : n === order.length - 1 ? ' · tail' : ''}${custom ? ' · custom shape' : ''}</button>
          <button type="button" class="icon-btn" data-a="ins" title="Insert a ring behind this one" aria-label="Insert a ring behind ring ${n + 1}">${icon('plus', 'sm')}</button>
          <button type="button" class="icon-btn danger" data-a="rm" title="Remove this ring" aria-label="Remove ring ${n + 1}" ${(f.rings || []).length <= 2 ? 'disabled' : ''}>${icon('trash', 'sm')}</button></div>
      </div>`);
    const setRing = k => (v, fin) => set(it => {
      const ring = it.rings[i];
      if (custom && (k === 'width' || k === 'height')) {
        // Scale the custom shape to the new size.
        const idx = k === 'width' ? 0 : 1, cur = Math.max(1e-6, ring[k]), pose = poseOf(ring, it.sides), mid = k === 'width' ? pose.x : 0;
        ring.points = ring.points.map(p => { const q = [...p]; q[idx] = mid + (q[idx] - mid) * v / cur; return q; });
        ring.points = withPose(ring, pose, it.sides).points;
      }
      ring[k] = v;
    }, fin, { inspector: false });
    const a = html(`<div class="row2"></div>`);
    a.append(num('Station (z)', r.z, setRing('z'), { unit: 'm', step: 0.05 }), num('Up / down (y)', r.y || 0, setRing('y'), { unit: 'm', step: 0.02 }));
    const b = html(`<div class="row3"></div>`);
    b.append(num('Width', r.width, setRing('width'), { unit: 'm', step: 0.02, min: 0 }), num('Height', r.height, setRing('height'), { unit: 'm', step: 0.02, min: 0 }),
      custom ? html(`<div class="numfield"><span class="label">Shape</span><button type="button" class="btn small" data-a="reset" title="Back to a round section">Round</button></div>`) : num('Roundness', r.roundness ?? 1, setRing('roundness'), { step: 0.05, min: 0, max: 1 }));
    row.append(a, b);
    row.querySelector('.pick').onclick = () => ctx.actions.selectRing(i);
    row.querySelector('[data-a=reset]')?.addEventListener('click', () => set(it => { delete it.rings[i].points; delete it.rings[i].shoulders; it.rings[i].roundness = 1; }, true));
    row.querySelector('[data-a=ins]').onclick = () => ctx.actions.insertRingAfter(n);
    row.querySelector('[data-a=rm]').onclick = () => set(it => { it.rings.splice(i, 1); }, true);
    rl.append(row);
  });
  list.querySelectorAll('[data-add]').forEach(b => b.onclick = () => ctx.actions.addEndRing(b.dataset.add === 'nose'));
  host.append(list);
}

/** The body's outline from the side and from above: a drawing to pull, dents marked, and the picked ring's own numbers. */
function curveGroup(ctx, f, set) {
  const order = orderedRings(f), sel = pickedRing(f), r = f.rings[sel], again = i => { pickRing(f, i); ctx.actions.showAgain(); };
  const g = group('Outline', bodyOutline(f, (fn, done) => set(it => fn(it), done), () => ctx.actions.showAgain()),
    html('<span class="faint small">Drag the dots. Double-click the body to add a ring there. <kbd>Shift</kbd>: small steps.</span>'));
  const dents = f.rings.map((_, i) => i).filter(i => dent(f, i) > DENT), gap = widestGap(f);
  const row = html(`<div class="btn-row"><button type="button" class="btn small" data-add${gap == null ? ' disabled' : ''} title="In the widest gap, on the curve">${icon('plus', 'sm')}Add a ring</button>
    <button type="button" class="btn small" data-even title="${dents.length ? 'Puts the orange rings on the curve through the others' : 'Pulls every ring a little towards the curve through its neighbours. Ends and sharp rings stay.'}">${icon('smooth', 'sm')}${dents.length ? 'Take out dents' : 'Even out'}</button></div>`);
  row.querySelector('[data-add]').onclick = () => set(it => { const i = addRingAt(it, gap); if (i >= 0) pickRing(it, i); }, true);
  row.querySelector('[data-even]').onclick = () => set(it => { if (dents.length) takeOutDents(it); else evenOut(it, it.rings.map((_, i) => i), 0.2); }, true);
  g.append(row);
  if (dents.length) g.append(html(`<span class="faint small">${dents.length === 1 ? 'One ring makes' : `${dents.length} rings make`} a dent or a bump (orange). Take it out, or tick "Sharp edge here" if you want it.</span>`));
  if (!r) return g;
  const k = order.indexOf(r), size = ringSize(r, f.sides), tip = isPointRing(r), end = k === 0 || k === order.length - 1, put = (fn, fin) => set(it => { it.rings[sel] = fn(it.rings[sel], it) || it.rings[sel]; }, fin);
  const card = html(`<div class="surf-row sel"><div class="surf-head"><span class="grow">Ring ${k + 1} of ${order.length}</span>
    <button type="button" class="icon-btn" data-a="prev" title="The ring before it" aria-label="The ring before it"${k > 0 ? '' : ' disabled'}>${icon('back', 'sm')}</button><button type="button" class="icon-btn" data-a="next" title="The next ring" aria-label="The next ring"${k + 1 < order.length ? '' : ' disabled'}>${icon('chevron', 'sm')}</button>
    <button type="button" class="icon-btn danger" data-a="rm" title="Remove this ring" aria-label="Remove this ring"${order.length <= 2 ? ' disabled' : ''}>${icon('trash', 'sm')}</button></div></div>`);
  card.querySelector('[data-a=prev]').onclick = () => again(f.rings.indexOf(order[k - 1])); card.querySelector('[data-a=next]').onclick = () => again(f.rings.indexOf(order[k + 1]));
  card.querySelector('[data-a=rm]').onclick = () => set(it => { it.rings.splice(sel, 1); pickRing(it, it.rings.indexOf(orderedRings(it)[Math.max(0, k - 1)])); }, true);
  card.append(row2(num('Station', r.z, (v, fin) => put(x => ({ ...x, z: v }), fin), { unit: 'm', step: 0.05, title: 'Along the body; forward is more' }),
    num('Width', size.wide, (v, fin) => put((x, it) => withWidth(x, v, it.sides), fin), { unit: 'm', step: 0.02, min: 0 })));
  if (!tip) card.append(row2(num('Top at', size.top, (v, fin) => put((x, it) => withHeights(x, Math.max(v, size.bottom), size.bottom, it.sides), fin), { unit: 'm', step: 0.02 }),
    num('Bottom at', size.bottom, (v, fin) => put((x, it) => withHeights(x, size.top, Math.min(v, size.top), it.sides), fin), { unit: 'm', step: 0.02 })));
  if (!end && !tip) {
    card.append(check('Sharp edge here', !!r.sharp, v => put(x => { const y = { ...x }; if (v) y.sharp = true; else delete y.sharp; return y; }, true), '(the smoothing starts anew)'));
    if (onCurve(f, sel)) card.append(btnRow(button('Put it on the curve', 'smooth', () => set(it => { evenOut(it, [sel], 1); }, true), { title: 'As the rings before and after it would have it' })));
  }
  g.append(card);
  return g;
}

function meshFields(host, ctx, f, set, nameField) {
  host.append(group('', nameField(), mirrorField(f, set, 'body')));
  host.append(note('This body keeps its exact shape from the original plane. Move, rotate or scale it here, or make it editable to change its vertices like any shape.'));
  const mk = button('Make editable', 'cube', () => ctx.actions.makeEditable(), { primary: true, title: 'Turn this body into a shape you can edit vertex by vertex' });
  host.append(group('', mk, html(`<span class="faint small">Big pieces (thousands of triangles) are slower to edit.</span>`)));
  host.append(group('Look', materialField(ctx, 'Material', materialValue(ctx.spec, f.material_id), v => set((it, spec) => { it.material_id = pickMaterial(spec, v); }, true),
    { none: 'Kept from the converted plane', hint: 'A material repaints the painted parts of this body; its glass stays glass.' }), interiorField(f, set)));
  host.append(transformGroup(f, set, { scale: 'one', positionLabel: 'Move by' }));
}

function shapeFields(host, ctx, s, set, nameField) {
  host.append(group('', nameField(), mirrorField(s, set, 'shape')));
  host.append(transformGroup(s, set, { scale: 'vec' }));
  host.append(makeGroup(ctx, s));
  if (!s.interior && ctx.actions.canLayFlat?.()) host.append(group('', btnRow(button('Lay on the skin', 'magnet', () => ctx.run('layOn'), { keys: 'Alt+G', title: LAY }))));
  recipeGroups(host, ctx, s);
  const faces = shapeFaces(s);
  const tris = triangulate(faces).length / 3;
  const level = Math.max(0, Math.min(3, +s.subdivision || 0));
  // Older shapes say "glass" without a palette entry: that's the palette's first glass (or the default glass).
  const value = materialValue(ctx.spec, s.material_id) || (s.material === 'glass' ? 'glass' : '');
  const pickShape = v => set((it, spec) => {
    it.material_id = pickMaterial(spec, v);
    const m = it.material_id ? paletteOf(spec).find(x => x && x.id === it.material_id) : null;
    it.material = v === 'glass' || m?.kind === 'glass' ? 'glass' : 'skin';
  }, true, { outline: true });
  host.append(group('Surface',
    materialField(ctx, 'Material', value, pickShape, { extra: [['glass', 'Glass (the standard canopy glass)']] }),
    interiorField(s, set),
    select('Subdivision', String(level), [['0', 'Off'], ['1', 'Level 1'], ['2', 'Level 2'], ['3', 'Level 3']], v => set(it => { it.subdivision = parseInt(v, 10); }, true)),
    html(`<dl class="kv"><dt>Vertices</dt><dd>${(s.vertices || []).length}</dd><dt>Faces</dt><dd>${faces.length}</dd><dt>Triangles in game</dt><dd>${(tris * Math.pow(4, level)).toLocaleString()}</dd></dl>`),
    html(`<span class="faint small">Subdivision smooths the shape in the game too. Shapes count as body (weight, drag and balance) unless they are interior pieces.</span>`)));
  host.append(fileGroup(ctx, s), motionGroup(ctx, s, set));
  host.append(group('', html(`<span class="faint small">${s.recipe?.pipe ? 'Press <kbd>Tab</kbd> to move its points, add some or take some out.' : 'Press <kbd>Tab</kbd> to edit vertices, edges and faces: extrude, inset, loop cut, merge.'}</span>`)));
}

/** Parts of a model become working parts, and keep their look. */
function makeGroup(ctx, s = null) {
  const make = ctx.actions.makePart, on = s && partUnder(ctx.spec, s);
  if (!make || s?.interior) return html('<span hidden></span>');
  if (on) {
    const part = getItem(ctx.spec, on), what = s.covers.surface ? (part.surfaces || []).find(x => x.id === s.covers.surface)?.type : null;
    return group('Works as', html(`<span class="small">This is the look of ${what ? `the ${esc(what)} of ` : ''}<b>${esc(part.name || 'the part')}</b>. They move together.</span>`),
      btnRow(button('Select it', 'select', () => ctx.select(on)), button('Take it off again', '', () => ctx.actions.letGo(ctx.key), { title: 'The shape is an ordinary part of the body again; the working part stays, with a look of its own' })));
  }
  const g = group('Make it work as'), parts = html('<div class="preset-row"></div>'), controls = html('<div class="preset-row"></div>');
  for (const [id, label] of PARTS) parts.append(button(label, '', () => make(id)));
  for (const [id, label] of CONTROLS.slice(0, 4)) controls.append(button(label, '', () => make(id)));
  g.append(html(`<span class="faint small">OpenPlane measures ${s ? 'it' : 'them'} and fits a part that really flies. ${s ? 'It keeps its' : 'They keep their'} look; flaps and ailerons are cut out of a wing by themselves.</span>`), parts,
    html('<span class="faint small">A flap or aileron that is a part of its own (make its wing first):</span>'), controls,
    select('Another one', '', [['', 'Choose…'], ...CONTROLS.slice(4)], v => v && make(v)), btnRow(button('A body made of rings', 'body', () => make('body'), { title: 'A fuselage you can shape, in the place of this model' })));
  return g;
}

/** Where a part of a model came from, and its newest state. */
function fileGroup(ctx, s) {
  const from = s.model_ref;
  if (!from?.file || !ctx.actions.refreshModel) return html('<span hidden></span>');
  return group('From a file', html(`<span class="small">${from.name ? `From <b>${esc(from.name)}</b>.` : 'From a 3D model.'} Changed it in the program it was made in? Refresh brings that in and keeps what you set here.</span>`),
    btnRow(button('Refresh', 'refresh', () => ctx.actions.refreshModel(from.file), { title: 'Brings all parts from this file up to date' }), button('Another file…', '', () => ctx.actions.refreshModel(from.file, true), { title: 'The model is in another file now' })));
}

/** What a wing or leg with a model says about it. */
function modelGroup(ctx, it) {
  const models = modelsOf(ctx.spec, it.id);
  if (!models.length) return html('<span hidden></span>');
  const wing = !!it.root;
  return group('Its look', html(`<span class="small">${models.length === 1 ? `Your model "${esc(models[0].name || 'Shape')}"` : `Your model, in ${models.length} parts`}. ${wing ? 'The numbers here are what it flies with: the blue lines in the view.' : 'The numbers here are where it stands on the ground.'}</span>`),
    btnRow(button(models.length === 1 ? 'Select the model' : 'Select the first', 'select', () => ctx.select(`shape:${models[0].id}`)), wing ? button('Fit to it again', 'magic', () => ctx.actions.fitAgain(it.id), { title: 'Measures the model again and sets the numbers to it' }) : null));
}

const TRY_LABEL = { roll: ['roll', 'Stick left and right'], pitch: ['pitch', 'Stick forward and back'], yaw: ['yaw', 'Pedals'], flaps: ['gear', 'Flaps'], brake: ['airbrake', 'Airbrake'] };
/** Sliders that move a wing's control surfaces in the view. */
function tryControls(ctx, w) {
  const inputs = new Set(buildWing(w).flatMap(p => [...(p.inputs || []), ...(p.surfaces || []).flatMap(s => s.inputs || [])]).map(i => i.axis).filter(a => TRY_LABEL[a]));
  if (!inputs.size || !ctx.actions.tryMotion) return html('<span hidden></span>');
  const g = group('Try the controls');
  for (const a of Object.keys(TRY_LABEL)) if (inputs.has(a)) g.append(trySlider(ctx, TRY_LABEL[a][0], TRY_LABEL[a][1], isStick(TRY_LABEL[a][0])));
  return g;
}

/** How big a shape's piece is, in metres, along its own three axes. */
const pieceSize = s => { const v = pieceOf(s).vertices; return [0, 1, 2].map(i => (v.length ? (v.reduce((m, p) => Math.max(m, p[i]), -Infinity) - v.reduce((m, p) => Math.min(m, p[i]), Infinity)) * Math.abs(+s.scale?.[i] || 1) : 0)); };
/** A rounding to start from: a tenth of the shape's thinnest side. */
export const roundWidth = s => Math.max(0.002, Math.round(Math.min(...pieceSize(s)) * 100) / 1000);

/** The steps a shape is made in: a pipe's thickness, rounded edges, copies. Each number can be changed later. */
function recipeGroups(host, ctx, s) {
  const r = s.recipe || {}, step = ctx.actions.recipeStep, p = r.pipe, o = r.round, c = r.copies;
  if (!step) return;
  if (p) {
    const flat = p.sides === 4 || Math.abs(p.width_m - p.height_m) > 1e-6;
    host.append(group('Pipe',
      select('Kind', flat ? 'flat' : 'round', [['round', 'Round'], ['flat', 'Flat strip']], v => step('pipe', v === 'flat' ? { height_m: Math.max(0.002, Math.round(p.width_m * 200) / 1000), sides: 4 } : { height_m: p.width_m, sides: 12 })),
      flat ? row2(num('Width', p.width_m, (v, f) => step('pipe', { width_m: v }, f), { unit: 'm', step: 0.005, min: 0.001, max: 5, digits: 3 }), num('Height', p.height_m, (v, f) => step('pipe', { height_m: v }, f), { unit: 'm', step: 0.001, min: 0.001, max: 5, digits: 3 }))
        : row2(num('Thickness', p.width_m, (v, f) => step('pipe', { width_m: v, height_m: v }, f), { unit: 'm', step: 0.002, min: 0.001, max: 5, digits: 3 }), num('Sides', p.sides, (v, f) => step('pipe', { sides: Math.round(v) }, f), { step: 1, min: 5, max: 24, digits: 0 })),
      check('Smooth bends', p.curved !== false, v => step('pipe', { curved: v }), '(off: straight pieces)'),
      html(`<span class="faint small">${(p.points || []).length} points.</span>`)));
  } else {
    const g = group('Rounded edges', check('Round the edges', !!o, v => step('round', v ? { width_m: roundWidth(s), steps: 2, edges: null } : null)));
    if (o) {
      g.append(row2(num('Width', o.width_m, (v, f) => step('round', { width_m: v }, f), { unit: 'm', step: 0.005, min: 0.001, max: 10, digits: 3 }), num('Steps', o.steps, (v, f) => step('round', { steps: Math.round(v) }, f), { step: 1, min: 1, max: 6, digits: 0, title: 'More steps make a rounder edge' })));
      g.append(o.edges ? btnRow(button('Round every sharp edge', 'smooth', () => step('round', { edges: null }))) : '');
      g.append(html(`<span class="faint small">${o.edges ? `${o.edges.length} chosen edge${o.edges.length === 1 ? '' : 's'}.` : 'Every sharp edge.'} To choose, press <kbd>Tab</kbd>, select edges and click Round these edges or Keep sharp. Where there is no room, an edge gets less.</span>`));
    } else g.append(html(`<span class="faint small">Or only some: press <kbd>Tab</kbd>, select edges, Round these edges.</span>`));
    host.append(g);
  }
  const size = pieceSize(s), gap = Math.max(0.05, Math.round(size[2] * 150) / 100);
  const start = { row: { kind: 'row', count: 4, spacing_m: gap, along: 'back', follow: true }, ring: { kind: 'ring', count: 8, degrees: 360, follow: true } };
  const g = group('Copies', select('Arrange', c?.kind || '', [['', 'None'], ['row', 'In a row'], ['ring', 'In a ring']], v => step('copies', v ? { ...start[v], ...(c ? { count: c.count, follow: c.follow !== false } : {}), ...(v === 'row' && c?.spacing_m ? { spacing_m: c.spacing_m } : {}) } : null)));
  if (c) {
    const count = num('How many', c.count, (v, f) => step('copies', { count: Math.round(v) }, f), { step: 1, min: 2, max: MAX_COPIES, digits: 0, title: 'With the shape itself' });
    if (c.kind === 'ring') {
      const parts = [...(ctx.spec.fuselages || []).map(x => [`fuselage:${x.id}`, x.name || 'Fuselage']), ...(ctx.spec.engines || []).map(x => [`engine:${x.id}`, x.name || 'Engine']), ...(ctx.spec.shapes || []).filter(x => x.id !== s.id && !x.interior).map(x => [`shape:${x.id}`, x.name || 'Shape'])];
      g.append(row2(count, num('Covers', c.degrees || 360, (v, f) => step('copies', { degrees: v }, f), { unit: '°', step: 5, min: -360, max: 360, digits: 1, title: '360 is the full round; less makes an arc, and a minus goes the other way' })),
        select('Around', c.around && parts.some(([k]) => k === c.around) ? c.around : '', [['', 'The part it stands on'], ...parts], v => step('copies', { around: v || null })));
    } else g.append(row2(count, num('Spacing', c.spacing_m, (v, f) => step('copies', { spacing_m: v }, f), { unit: 'm', step: 0.01, min: 0.001, max: 50, digits: 3 })),
      select('Direction', c.along || 'back', [['back', 'Back'], ['forward', 'Forward'], ['out', 'To the right'], ['in', 'To the left'], ['up', 'Up'], ['down', 'Down'], ['round', 'Round the body']], v => step('copies', { along: v })));
    g.append(check('Follow the skin', c.follow !== false, v => step('copies', { follow: v }), '(where there is one)'));
    if (isFullRing(c) && s.mirror) g.append(html('<span class="faint small">Mirror is on too, so there is a second ring on the other side.</span>'));
  }
  host.append(g);
  if (s.recipe) host.append(group('', btnRow(button('Make it an ordinary shape', 'cube', () => ctx.actions.plainShape(), { title: 'Keeps it as it looks now, so every corner can be edited; these numbers go away' }))));
}

/** How a shape moves in flight: ready-made movements, what drives it, its hinge, and a slider to try it. */
function motionGroup(ctx, s, set) {
  const m = s.motion;
  const g = group('Moves in flight');
  const put = p => set(it => { it.motion = { ...it.motion, ...p }; }, true, { outline: true });
  const live = (p, f) => set(it => { it.motion = { ...it.motion, ...p }; }, f);
  const row = html('<div class="preset-row"></div>');
  for (const [id, label] of MOTION_PRESETS) row.append(button(label, '', () => {
    if (id === 'canopy' && s.id === 'canopy' && ctx.actions.canopyOpens) return ctx.actions.canopyOpens(true);   // its frame goes with the glass
    set(it => { it.motion = suggestMotion(s, id, ctx.actions.bodyMid?.() ?? 0); }, true, { outline: true });
    ctx.actions.tryMotion?.(suggestMotion(s, id).driver, id === 'dish' ? 0 : 1);
  }));
  if (!m) {
    g.append(html(`<span class="faint small">Gear doors, airbrakes, an opening canopy, a radar dish: pick what it is and it gets a hinge where such a piece has one. You can change everything afterwards.</span>`), row);
    return g;
  }
  const spin = m.driver === 'spin', slide = !!m.slide && !spin, none = m.driver === 'none', tilt = m.driver === 'tilt';
  g.append(select('Moved by', m.driver, DRIVERS.map(([id, label]) => [id, label]), v => put({ driver: v, ...(v === 'spin' ? { amount: 30, slide: undefined } : m.driver === 'spin' ? { amount: 90 } : {}), ...(v === 'speed' ? { from: 1, to: 2 } : m.driver === 'speed' ? { from: 0, to: 1 } : {}) })),
    html(`<span class="faint small">${esc(driverOf(m.driver)[2])}</span>`));
  if (!none) {
    const stick = isStick(m.driver), t = +(ctx.actions.motionTry?.(m.driver) ?? (m.reverse ? 1 : 0)) || 0;
    const id = fid(), el = html(`<label class="slider-field" for="${id}" title="Only looks: nothing is saved"><span>Try it</span><span class="mono">${Math.round(t * 100)}%</span><input type="range" id="${id}" min="${stick ? -100 : 0}" max="100" value="${Math.round(t * 100)}"></label>`);
    el.querySelector('input').addEventListener('input', e => { el.querySelector('.mono').textContent = `${e.target.value}%`; ctx.actions.tryMotion?.(m.driver, e.target.value / 100); });
    g.append(el);
  }
  if (!none && !tilt) {
    if (!spin) g.append(select('It', slide ? 'slide' : 'turn', [['turn', 'Turns on a hinge'], ['slide', 'Slides']], v => put({ slide: v === 'slide' || undefined, amount: v === 'slide' ? 0.3 : 45 })));
    g.append(row2(num(spin ? 'Turns' : slide ? 'Slides by' : 'Turns by', amountOf(m), (v, f) => live({ amount: v }, f), spin ? { unit: '/min', step: 1, min: -6000, max: 6000, digits: 1 } : slide ? { unit: 'm', step: 0.02, min: -20, max: 20, digits: 3 } : { unit: '°', step: 5, min: -360, max: 360, digits: 1 }),
      spin ? html('') : num('Takes', m.seconds ?? 0.5, (v, f) => live({ seconds: v }, f), { unit: 's', step: 0.1, min: 0, max: 30, digits: 1 })));
    if (!slide) g.append(vec3('Hinge at', m.pivot, (v, f) => live({ pivot: v }, f), { step: 0.02 }));
    g.append(vec3(slide ? 'Slides towards' : 'Hinge along', m.axis, (v, f) => live({ axis: v }, f), { unit: '', step: 0.1, digits: 3 }));
    if (m.driver === 'speed') g.append(row2(num('Starts at', m.from ?? 1, (v, f) => live({ from: v }, f), { unit: 'Mach', step: 0.05, min: 0, max: 5, digits: 2 }), num('All the way at', m.to ?? 2, (v, f) => live({ to: v }, f), { unit: 'Mach', step: 0.05, min: 0.01, max: 6, digits: 2 })));
    if (!slide) g.append(html(`<span class="faint small">The blue line is the hinge. To put it on an edge: <kbd>Tab</kbd>, select that edge, then Hinge here.</span>`));
  }
  if (['gear', 'airbrake', 'canopy', 'bay', 'throttle', 'speed'].includes(m.driver)) g.append(check('Drawn at the far end of its way', !!m.reverse, v => put({ reverse: v || undefined }), '(like a leg with its wheels down)'));
  const others = (ctx.spec.shapes || []).filter(x => x.id !== s.id && x.motion && !hangsOn(ctx.spec, x, s.id));
  if (others.length || m.attached_to) g.append(select('Hangs on', m.attached_to || '', [['', 'The plane'], ...others.map(x => [x.id, x.name || 'Shape'])], v => put({ attached_to: v || undefined })));
  g.append(html(`<span class="faint small">It moves in the game too. Drag and lift don't change with it, and decals don't stick to it (paint does).</span>`),
    btnRow(button('Stop it moving', 'trash', () => set(it => { delete it.motion; }, true, { outline: true }))), group('Ready-made', row));
  return g;
}

/** Whether a shape already hangs (also through others) on the one with this id. */
function hangsOn(spec, x, id) {
  for (let i = 0; i < 50 && x; i++) { if (x.motion?.attached_to === id) return true; x = (spec.shapes || []).find(y => y.id === x.motion?.attached_to); }
  return false;
}

// ---------------------------------------------------------------- wings

function wingStats(w) {
  const panels = buildWing(w);
  let area = 0, minX = Infinity, maxX = -Infinity;
  for (const p of panels) {
    area += quadArea(p.root_leading, p.root_trailing, p.tip_trailing, p.tip_leading);
    for (const s of p.surfaces || []) area += quadArea(s.root_leading, s.root_trailing, s.tip_trailing, s.tip_leading);
    for (const c of [p.root_leading, p.root_trailing, p.tip_leading, p.tip_trailing]) { minX = Math.min(minX, c[0]); maxX = Math.max(maxX, c[0]); }
  }
  return { area, width: maxX - minX, panels: panels.length };
}

/** How many g the wing takes, what that weighs, and a bend test. */
function strengthGroup(ctx, w, set, area) {
  const h = ctx.spec.handling, usual = Math.round(usualHold(h) * 10) / 10, own = holdsOf(w), limit = limitOf(h), share = Math.round((weightOf(own, h) - 1) * 100), g = group('Strength');
  g.append(check('It can break', own != null, v => set(it => { if (v) it.holds_g = usual; else delete it.holds_g; }, true), 'pulled too hard, the wing comes off'));
  if (own != null) g.append(num('Holds', own, (v, f) => set(it => { it.holds_g = v; }, f), { unit: 'g', step: 0.5, min: 2, max: 30, digits: 1, title: `Real wings hold half as much again as the plane may pull: ${usual} g here` }));
  g.append(live(ctx, x => bendTest(w, h, x?.flight, area)));
  if (own != null && own <= limit) g.append(html(`<div class="notice warn"><div>The plane may pull ${limit} g and this wing breaks before that. Make it stronger, or lower the g limit in the plane's settings.</div></div>`));
  g.append(html(`<span class="faint small">${own == null ? 'As it is, no pull breaks this wing in the game. With a number of its own a lighter wing is possible, and pulling too hard costs you it.'
    : share ? `It weighs ${Math.abs(share)}% ${share > 0 ? 'more' : 'less'} than a wing made for ${usual} g. It breaks in the app's flight and in the game.` : 'Made like a real one: half as much again as the plane may pull. It breaks in the app\'s flight and in the game.'} The bending is only drawn here.</span>`));
  return g;
}

function wingFields(host, ctx, w, set, nameField) {
  const st = wingStats(w);
  host.append(group('', nameField(), html(`<dl class="kv"><dt>Area</dt><dd>${fmt(st.area, 2)} m²${st.panels > 1 ? ' (both sides)' : ''}</dd><dt>${w.vertical ? 'Width' : 'Tip to tip'}</dt><dd>${fmt(st.width, 2)} m</dd></dl>`),
    check('Fin (stands upright)', w.vertical, v => set(it => {
      it.vertical = v;
      if (v && it.mirror && Math.abs(it.root[0]) < 0.01) it.mirror = false;
      it.surfaces = (it.surfaces || []).map(s => ({ ...s, type: v && (s.type === 'aileron' || s.type === 'elevator') ? 'rudder' : !v && s.type === 'rudder' ? 'elevator' : s.type }));
    }, true, { outline: true })), mirrorField(w, set, w.vertical ? 'fin' : 'wing'),
    materialField(ctx, 'Material', materialValue(ctx.spec, w.material_id), v => set((it, spec) => { it.material_id = pickMaterial(spec, v); }, true))));
  host.append(modelGroup(ctx, w));
  host.append(group('Placement', vec3('Root, leading edge', w.root, (v, f) => set((it, spec) => moveWithModels(spec, it, 'root', v), f))));
  host.append(group('Shape',
    row2(num(w.vertical ? 'Height' : 'Span (one side)', w.span, (v, f) => set(it => { it.span = v; }, f), { unit: 'm', step: 0.05, min: 0.05 }),
      num('Sweep', w.sweep_deg, (v, f) => set(it => { it.sweep_deg = v; }, f), { unit: '°', step: 0.5, min: -60, max: 75, digits: 1 })),
    row2(num('Root chord', w.root_chord, (v, f) => set(it => { it.root_chord = v; }, f), { unit: 'm', step: 0.05, min: 0.05 }),
      num('Tip chord', w.tip_chord, (v, f) => set(it => { it.tip_chord = v; }, f), { unit: 'm', step: 0.05, min: 0.02 })),
    row2(num(w.vertical ? 'Cant (lean out)' : 'Dihedral', w.dihedral_deg, (v, f) => set(it => { it.dihedral_deg = v; }, f), { unit: '°', step: 0.5, min: -90, max: 90, digits: 1 }),
      num('Incidence', w.incidence_deg, (v, f) => set(it => { it.incidence_deg = v; }, f), { unit: '°', step: 0.25, min: -10, max: 10, digits: 2 })),
    row2(num('Tip twist', w.twist_deg || 0, (v, f) => set(it => { it.twist_deg = v; }, f), { unit: '°', step: 0.25, min: -30, max: 30, digits: 2, title: 'Washout: a negative twist turns the tip nose-down so it stalls last' }),
      num('Thickness', (w.thickness_ratio ?? 0.12) * 100, (v, f) => set(it => { it.thickness_ratio = v / 100; }, f), { unit: '%', step: 1, min: 2, max: 30, digits: 0 })),
    html(`<span class="faint small">Press <kbd>Tab</kbd> to drag the four corners in the view.</span>`)));
  host.append(outlineGroup(ctx, w, set));
  host.append(sectionGroup(w, set));
  if (!w.vertical && w.kind !== 'panels') host.append(strengthGroup(ctx, w, set, st.area));
  if (!w.vertical && w.kind !== 'panels' && !w.swing && !w.fold && !(w.moving && w.moving.type) && (w.tilt_from != null || tiltingEngines(ctx.spec))) host.append(tiltGroup(ctx, w, set));
  if (!w.vertical && w.kind !== 'panels') host.append(swingGroup(w, set));
  if (!w.vertical && w.kind !== 'panels' && !w.swing && !(w.moving && w.moving.type)) host.append(foldGroup(w, set));
  host.append(movingGroup(w, set));
  host.append(surfaceList(ctx, w, set));
  host.append(tryControls(ctx, w));
}

/** The wing's outline: a drawing to pull, ready-made ones to start from, and the points along it with their own numbers. */
function outlineGroup(ctx, w, set) {
  const able = canHaveStations(w), list = able ? w.stations || [] : [], sel = pickedStation(w), p = able ? list[sel] : null, plan = planform(w);
  const g = group('Outline', wingOutline(able ? w : { ...w, stations: undefined }, (fn, done) => set(it => fn(it), done), () => ctx.actions.showAgain()));
  if (!able) { g.append(html('<span class="faint small">Drag the dots. A wing that turns or tilts as a whole has straight edges from root to tip.</span>')); return g; }
  g.append(html('<span class="faint small">Drag the dots. Hold <kbd>Shift</kbd> for small steps.</span>'),
    select('Start from', '', [['', list.length ? 'Another outline…' : 'Straight from root to tip'], ...(list.length ? [['none', 'Straight from root to tip']] : []), ...Object.entries(OUTLINES).map(([k, v]) => [k, v[0]])], v => {
      if (!v) return; pickStation(w, 0); set(it => { it.stations = undefined; it.curved = undefined; if (v !== 'none') OUTLINES[v][1](it); for (const s of it.stations || []) for (const k of ['back', 'rise']) if (!s[k]) delete s[k]; }, true);
    }));
  const row = html(`<div class="btn-row"><button type="button" class="btn small" data-add>${icon('plus', 'sm')}Add a point</button></div>`);
  row.querySelector('[data-add]').onclick = () => set(it => { pickStation(it, addStation(it, planform(it))); }, true);
  if (list.length >= 12) row.querySelector('[data-add]').disabled = true;
  g.append(row);
  if (!p) return g;
  g.append(check('Rounded edges', !!w.curved, v => set(it => { it.curved = v || undefined; }, true), '(a curve through the points)'));
  const c = wingCuts({ ...w, curved: false, fold: null }, plan).find(x => x.station === sel), at = (fn, f) => set(it => fn(it.stations[sel]), f);
  const card = html(`<div class="surf-row sel"><div class="surf-head"><span class="grow">Point ${sel + 1} of ${list.length}</span>
    <button type="button" class="icon-btn" data-a="prev" title="The point before it" aria-label="The point before it"${sel > 0 ? '' : ' disabled'}>${icon('back', 'sm')}</button><button type="button" class="icon-btn" data-a="next" title="The next point" aria-label="The next point"${sel + 1 < list.length ? '' : ' disabled'}>${icon('chevron', 'sm')}</button>
    <button type="button" class="icon-btn danger" data-a="rm" title="Remove this point" aria-label="Remove this point">${icon('trash', 'sm')}</button></div></div>`);
  const go = i => { pickStation(w, i); ctx.actions.showAgain(); };
  card.querySelector('[data-a=prev]').onclick = () => go(sel - 1); card.querySelector('[data-a=next]').onclick = () => go(sel + 1);
  card.querySelector('[data-a=rm]').onclick = () => set(it => { it.stations.splice(sel, 1); if (!it.stations.length) { it.stations = undefined; it.curved = undefined; } pickStation(it, Math.max(0, sel - 1)); }, true);
  const lo = sel > 0 ? +list[sel - 1].at_pct + 0.6 : 1, hi = sel + 1 < list.length ? +list[sel + 1].at_pct - 0.6 : 99;
  card.append(row2(num('Along the span', p.at_pct, (v, f) => at(x => { x.at_pct = v; }, f), { unit: '%', step: 1, min: lo, max: hi, digits: 1, title: '0 at the root, 100 at the tip' }),
      num('Depth', p.chord ?? (c ? Math.hypot(...c.trail.map((v, i) => v - c.lead[i])) : 1), (v, f) => at(x => { x.chord = v; }, f), { unit: 'm', step: 0.05, min: 0.02, max: 60, title: 'From the front edge to the back edge' })),
    row2(num('Front edge back by', p.back || 0, (v, f) => at(x => { x.back = v || undefined; }, f), { unit: 'm', step: 0.05, min: -30, max: 30, title: 'Behind the straight line from root to tip; negative is ahead of it' }),
      num(w.vertical ? 'Out by' : 'Up by', p.rise || 0, (v, f) => at(x => { x.rise = v || undefined; }, f), { unit: 'm', step: 0.02, min: -30, max: 30, title: w.vertical ? 'Sideways from the straight line' : 'Above the straight line from root to tip' })),
    row2(num('Twist', p.twist_deg ?? c?.twist ?? 0, (v, f) => at(x => { x.twist_deg = v; }, f), { unit: '°', step: 0.25, min: -30, max: 30, digits: 2, title: 'Against the root; negative turns the nose down, so that part stalls later' }),
      num('Thickness', (p.thickness_ratio ?? c?.thick ?? 0.12) * 100, (v, f) => at(x => { x.thickness_ratio = v / 100; }, f), { unit: '%', step: 1, min: 2, max: 30, digits: 1 })),
    row2(num('Camber', (p.camber ?? c?.camber ?? 0) * 100, (v, f) => at(x => { x.camber = v / 100; }, f), { unit: '%', step: 0.5, min: -9, max: 9, digits: 1, title: 'How far the middle of the section is curved up there: more lift at the same angle' })));
  g.append(card);
  return g;
}

/** Wing sections to start from: [name, thickness, section]. */
const SECTIONS = {
  light: ['Light plane (NACA 2412)', 0.12, { camber: 0.02, camber_at: 0.4 }],
  lift: ['High lift, slow flight (NACA 4415)', 0.15, { camber: 0.04, camber_at: 0.4 }],
  stol: ['Very high lift, short runways (NACA 6412)', 0.12, { camber: 0.06, camber_at: 0.4 }],
  cruise: ['Fast cruise, late camber', 0.11, { camber: 0.018, camber_at: 0.7 }],
  flying: ['Flying wing, tail turned up (reflex)', 0.10, { camber: 0.02, camber_at: 0.3, reflex: 0.01 }],
  fighter: ['Jet fighter (thin, a little camber)', 0.05, { camber: 0.01, camber_at: 0.4 }],
  sharp: ['Supersonic (thin, sharp nose)', 0.035, { sharp: true }],
};
const sameSection = (a, b) => JSON.stringify(wingSection(a)) === JSON.stringify(wingSection(b));

/** The wing's section drawn from its tip, nose to the left. */
function sectionDrawing(sec, tc) {
  const s = wingSection(sec), W = 220, X = x => 8 + x * (W - 16), Y = y => 30 - y * (W - 16);
  const xs = Array.from({ length: 41 }, (_, i) => (1 - Math.cos(Math.PI * i / 40)) / 2);
  const at = (x, side) => (s ? camberLine(s, x) : 0) + side * halfThickness(x, s?.sharp) * tc;
  const p = pts => pts.map(([x, y], i) => `${i ? 'L' : 'M'}${X(x).toFixed(1)} ${Y(y).toFixed(1)}`).join('');
  return html(`<svg class="wing-section" viewBox="0 0 ${W} 48" role="img" aria-label="The wing's section">
    <path d="M${X(0)} ${Y(0)}H${X(1)}" fill="none" stroke="currentColor" stroke-opacity=".25" stroke-dasharray="3 3"/>
    <path d="${p([...xs.map(x => [x, at(x, 1)]), ...[...xs].reverse().map(x => [x, at(x, -1)])])}Z" fill="currentColor" fill-opacity=".16" stroke="currentColor" stroke-width="1.2" stroke-linejoin="round"/></svg>`);
}

function sectionGroup(w, set) {
  const panels = w.kind === 'panels', tc = panels ? (w.panels?.[0]?.thickness_ratio || 0.1) : (w.thickness_ratio ?? 0.12);
  const s = w.section || (panels ? w.panels?.[0]?.section : null) || null, plain = !wingSection(s);
  const pick = plain ? 'plain' : Object.keys(SECTIONS).find(k => sameSection(SECTIONS[k][2], s) && (panels || Math.abs(SECTIONS[k][1] - tc) < 1e-6)) || 'own';
  const change = (more, f) => set(it => { it.section = { camber: 0, camber_at: 0.4, ...(s || {}), ...more }; }, f);
  const g = group('Wing section', sectionDrawing(s, tc),
    select('Shape', pick, [['plain', 'Symmetric (plain)'], ...Object.entries(SECTIONS).map(([k, v]) => [k, v[0]]), ['own', 'Your own']], v => set(it => {
      if (v === 'plain') { it.section = panels ? {} : undefined; return; }
      if (v === 'own') { it.section = { camber: 0.02, camber_at: 0.4, ...(s || {}) }; return; }
      it.section = { ...SECTIONS[v][2] }; if (!panels) it.thickness_ratio = SECTIONS[v][1];
    }, true)));
  if (!plain || pick === 'own') g.append(
    row2(num('Camber', (s?.camber || 0) * 100, (v, f) => change({ camber: v / 100 }, f), { unit: '%', step: 0.5, min: -9, max: 9, digits: 1, title: 'How far the middle of the section is curved up: more lift at the same angle, and slower landings' }),
      num('Highest at', (s?.camber_at ?? 0.4) * 100, (v, f) => change({ camber_at: v / 100 }, f), { unit: '%', step: 5, min: 15, max: 80, digits: 0, title: 'Where along the chord, from the nose' })),
    row2(num('Tail turned up', (s?.reflex || 0) * 100, (v, f) => change({ reflex: v / 100 }, f), { unit: '%', step: 0.25, min: 0, max: 3, digits: 2, title: 'Reflex: planes without a tail balance themselves with it' }),
      num('Tip thickness', (s?.tip_thickness ?? tc) * 100, (v, f) => change({ tip_thickness: Math.abs(v / 100 - tc) < 1e-6 ? undefined : v / 100 }, f), { unit: '%', step: 1, min: 2, max: 30, digits: 1 })),
    check('Sharp nose', !!s?.sharp, v => change({ sharp: v || undefined }, true), '(less drag past the speed of sound, stalls earlier)'));
  g.append(html(`<span class="faint small">${w.vertical ? 'On a fin the camber is only looks.' : 'The wing takes this shape in the game, and camber lifts there too. Its later or earlier stall counts when the plane flies on its own airframe (Settings, Experimental).'}</span>`));
  return g;
}

/** Whether the plane has propellers that tilt up to hover. */
const tiltingEngines = spec => (spec.engines || []).some(e => e.hover && isPropEngine(e));

/** Shows the wheels up, down or on the way, with the doors of their wells; only looks. */
const wheelSlider = ctx => trySlider(ctx, 'gear', 'Wheels down', false, 1);

/** Shows everything that tilts part of the way up; only looks. */
const tiltSlider = ctx => trySlider(ctx, 'tilt', 'Tilt it up');

/** Moves what a movement drives part of the way; only looks. */
function trySlider(ctx, driver, label, both = false, drawn = 0) {
  const id = fid(), t = +(ctx.actions.motionTry?.(driver) ?? drawn) || 0;
  const el = html(`<label class="slider-field" for="${id}" title="Only looks: nothing is saved"><span>${label}</span><span class="mono">${Math.round(t * 100)}%</span><input type="range" id="${id}" min="${both ? -100 : 0}" max="100" step="1" value="${t * 100}"></label>`);
  el.querySelector('input').addEventListener('input', e => { el.querySelector('.mono').textContent = `${e.target.value}%`; ctx.actions.tryMotion?.(driver, e.target.value / 100); });
  return el;
}

/** A wing that tilts up with the propellers, whole or from a share of its span outwards. */
function tiltGroup(ctx, w, set) {
  const g = group('Tilts with the propellers', check('Tilts up to hover', w.tilt_from != null, v => set(it => { it.tilt_from = v ? 0 : undefined; }, true)));
  if (w.tilt_from == null) { g.append(html('<span class="faint small">A tilt-wing turns its wings up with the propellers, so they blow along them and not down on them. A tilt-rotor leaves this off and turns only its nacelles.</span>')); return g; }
  g.append(num('From', w.tilt_from * 100, (v, f) => set(it => { it.tilt_from = v / 100; }, f), { unit: '% of span', step: 5, min: 0, max: 90, digits: 0, hint: '0 = the whole wing' }), tiltSlider(ctx),
    ...(tiltingEngines(ctx.spec) ? [] : [note('Nothing tilts yet: tick "Tilts up to hover" on a propeller engine.', 'warn')]));
  return g;
}

/** Folding wing: where the hinge is and how far the outer part turns up. */
function foldGroup(w, set) {
  const f = w.fold;
  const g = group('Folding wing', check('Folds up when parked', !!f, v => set(it => { it.fold = v ? { at: 0.6, angle_deg: 120 } : undefined; }, true)));
  if (!f) { g.append(html('<span class="faint small">Like a carrier plane: the outer wing turns up on a hinge to take less room on deck.</span>')); return g; }
  const change = (more, final) => set(it => { it.fold = { ...it.fold, ...more }; }, final);
  g.append(row2(num('Hinge at', (f.at ?? 0.6) * 100, (v, fin) => change({ at: v / 100 }, fin), { unit: '% of span', step: 1, min: 20, max: 90, digits: 0 }),
      num('Turns up by', f.angle_deg ?? 120, (v, fin) => change({ angle_deg: v }, fin), { unit: '°', step: 5, min: 10, max: 170, digits: 0 })),
    slider('Show it folded', f.preview ?? 0, (v, fin) => change({ preview: v || undefined }, fin), 'Only in the builder: the saved plane keeps its wings spread'),
    html('<span class="faint small">In the game the wings fold when the plane is parked with its engines off, and spread and lock when they start. It needs the plane\'s own airframe (Settings, Experimental); otherwise they stay spread.</span>'));
  return g;
}

/** Swing wing (variable sweep): how far back it sweeps, about which pivot, and when. */
function swingGroup(w, set) {
  const sw = w.swing;
  const g = group('Swing wing', check('Sweeps back in flight (variable sweep)', !!sw, v => set(it => {
    it.swing = v ? { swept_deg: 40, mode: 'auto', forward_mach: 0.6, swept_mach: 0.9 } : undefined;
  }, true)));
  if (!sw) { g.append(html(`<span class="faint small">Like the F-14 or the Tornado: the wing turns back about a pivot near its root, forward for takeoff and landing, swept back for speed.</span>`)); return g; }
  g.append(row2(num('Sweeps back by', sw.swept_deg ?? 40, (v, f) => set(it => { it.swing = { ...it.swing, swept_deg: v }; }, f), { unit: '°', step: 1, min: 5, max: 80, digits: 0 }),
      select('Swept by', sw.mode || 'auto', [['auto', 'Speed (automatic)'], ['manual', 'The pilot']], v => set(it => { it.swing = { ...it.swing, mode: v }; }, true))),
    sw.mode === 'manual' ? html('') : row2(num('Forward below', sw.forward_mach ?? 0.6, (v, f) => set(it => { it.swing = { ...it.swing, forward_mach: v }; }, f), { unit: 'Mach', step: 0.05, min: 0.1, max: 2, digits: 2 }),
      num('Fully swept above', sw.swept_mach ?? 0.9, (v, f) => set(it => { it.swing = { ...it.swing, swept_mach: v }; }, f), { unit: 'Mach', step: 0.05, min: 0.2, max: 3, digits: 2 })),
    vec3('Pivot', sw.pivot && sw.pivot.some(v => +v !== 0) ? sw.pivot : [w.root[0], w.root[1], w.root[2] - (+w.root_chord || 0) / 3], (v, f) => set(it => { it.swing = { ...it.swing, pivot: v }; }, f)),
    num('Show it swept', (sw.preview ?? 0) * 100, (v, f) => set(it => { it.swing = { ...it.swing, preview: v / 100 }; }, f), { unit: '%', step: 10, min: 0, max: 100, digits: 0, title: 'Only in the builder: the saved plane keeps the wing forward' }),
    html(`<span class="faint small">The pivot is on the right wing; the left one mirrors it. Control surfaces sweep with the wing. In the game they sweep when the plane flies on its own airframe (Settings, Experimental); otherwise they stay forward.</span>`));
  return g;
}

/** Panel types that can turn as a whole: an all-moving tail, an all-moving V-tail or a turning fin. */
const MOVING_TYPES = [
  ['', 'No: a fixed panel'], ['elevator', 'Stabilator (pitch)'], ['elevon', 'Taileron (pitch + roll)'],
  ['ruddervator', 'All-moving V-tail (pitch + yaw)'], ['rudder', 'All-moving fin (yaw)'], ['aileron', 'Roll only'],
];

function movingGroup(w, set) {
  const m = w.moving && w.moving.type && w.moving.type !== 'none' ? w.moving : null;
  const box = html(`<div class="insp-group"><span class="label-caps">Moves as a whole</span></div>`);
  box.append(select('The whole panel turns', m ? m.type : '', MOVING_TYPES, v => set(it => {
    if (!v) delete it.moving; else it.moving = { type: v };
  }, true)));
  if (m) {
    const at = (fn, fin = true) => set(it => fn(it.moving), fin, { inspector: fin });
    box.append(travelEditor(m, ROLE_DEFAULTS[m.type] || { min: -20, max: 20, servo: 90, inputs: [] }, at));
    box.append(html(`<span class="faint small">The whole panel is the control surface, like a stabilator or an all-moving V-tail. Hinged strips below still work too.</span>`));
  }
  return box;
}

/** Travel, speed and inputs of a control surface (a strip or a whole panel); "at" applies a change to it. */
function travelEditor(s, def, at) {
  const out = html(`<div></div>`);
  const travel = html(`<div class="row3"></div>`);
  travel.append(num('Min', s.min_deg ?? def.min, (v, f) => at(x => { x.min_deg = v; }, f), { unit: '°', step: 1, min: -90, max: 90, digits: 0 }),
    num('Max', s.max_deg ?? def.max, (v, f) => at(x => { x.max_deg = v; }, f), { unit: '°', step: 1, min: -90, max: 90, digits: 0 }),
    num('Speed', s.servo_deg_per_sec ?? def.servo, (v, f) => at(x => { x.servo_deg_per_sec = v; }, f), { unit: '°/s', step: 5, min: 1, max: 500, digits: 0 }));
  out.append(html(`<span class="label-caps" style="margin-top:2px">Deflection and inputs</span>`), travel);
  const inputs = Array.isArray(s.inputs) ? s.inputs : def.inputs.map(([axis, gain]) => ({ axis, gain }));
  const custom = Array.isArray(s.inputs) || s.min_deg != null || s.max_deg != null || s.servo_deg_per_sec != null;
  const box = html(`<div class="insp-sub"></div>`);
  inputs.forEach((inp, k) => {
    const r = html(`<div class="input-row"></div>`);
    r.append(select(k ? '' : 'Input', inp.axis, AXES, v => at(x => { x.inputs = [...inputs.map(q => ({ ...q }))]; x.inputs[k].axis = v; })),
      num(k ? '' : 'Gain', inp.gain, (v, f) => at(x => { x.inputs = [...inputs.map(q => ({ ...q }))]; x.inputs[k].gain = v; }, f), { unit: '°', step: 1, min: -90, max: 90, digits: 0 }),
      html(`<button type="button" class="icon-btn" title="Remove this input" aria-label="Remove this input">${icon('x', 'sm')}</button>`));
    r.lastChild.onclick = () => at(x => { x.inputs = inputs.filter((_, j) => j !== k).map(q => ({ ...q })); });
    box.append(r);
  });
  const brow = html(`<div class="btn-row"></div>`);
  brow.append(button('Add input', 'plus', () => at(x => { x.inputs = [...inputs.map(q => ({ ...q })), { axis: 'pitch', gain: 10 }]; })));
  if (custom) brow.append(button('Defaults', 'refresh', () => at(x => { delete x.inputs; delete x.min_deg; delete x.max_deg; delete x.servo_deg_per_sec; })));
  box.append(brow);
  out.append(box);
  return out;
}

function surfaceList(ctx, w, set) {
  const surfs = html(`<div class="insp-group"><span class="label-caps">Control surfaces</span><div class="surf-list"></div>
      <div class="btn-row"><button type="button" class="btn small" data-add>${icon('plus', 'sm')}Add control surface</button></div>
      <span class="faint small">Percent runs from the root (0) to the tip (100). Inputs are for the right-hand side; the left one mirrors roll and yaw.</span></div>`);
  const sl = surfs.querySelector('.surf-list');
  const focus = ctx.focusSurface != null ? +ctx.focusSurface : -1;
  (w.surfaces || []).forEach((s, i) => {
    const def = ROLE_DEFAULTS[s.type] || { min: 0, max: 0, servo: 90, inputs: [] };
    const row = html(`<div class="surf-row ${focus === i ? 'sel' : ''}"><div class="surf-head"><span class="grow">${esc((SURFACE_TYPES.find(t => t[0] === s.type) || [s.type, s.type])[1])}</span>
        <button type="button" class="icon-btn" data-a="pick" title="Select this strip in the view (Edit mode)" aria-label="Select this control surface">${icon('cursor', 'sm')}</button>
        <button type="button" class="icon-btn danger" aria-label="Remove this control surface" title="Remove" data-a="rm">${icon('trash', 'sm')}</button></div></div>`);
    const at = (fn, fin = true) => set(it => fn(it.surfaces[i]), fin, { inspector: fin });
    const typeSel = select('Type', s.type, SURFACE_TYPES, v => at(x => { x.type = v; if (v === 'slat') x.edge = 'leading'; delete x.inputs; delete x.min_deg; delete x.max_deg; delete x.servo_deg_per_sec; }));
    const edgeSel = select('Edge', s.type === 'slat' ? 'leading' : s.edge || 'trailing', [['trailing', 'Trailing edge'], ['leading', 'Leading edge']], v => at(x => { x.edge = v; }));
    if (s.type === 'slat') edgeSel.querySelector('select').disabled = true;
    row.append(row2(typeSel, edgeSel));
    row.append(materialField(ctx, 'Material', materialValue(ctx.spec, s.material_id), v => set((it, spec) => { it.surfaces[i].material_id = pickMaterial(spec, v); }, true), { none: 'Same as the wing', quiet: true }));
    const nums = html(`<div class="row3"></div>`);
    nums.append(num('From', s.from_pct, (v, f) => at(x => { x.from_pct = v; }, f), { unit: '%', step: 1, min: 0, max: 100, digits: 0 }),
      num('To', s.to_pct, (v, f) => at(x => { x.to_pct = v; }, f), { unit: '%', step: 1, min: 0, max: 100, digits: 0 }),
      num('Chord', s.chord_pct, (v, f) => at(x => { x.chord_pct = v; }, f), { unit: '%', step: 1, min: 5, max: 60, digits: 0 }));
    row.append(nums);
    if (s.type !== 'none') row.append(travelEditor(s, def, at));
    row.querySelector('[data-a=rm]').onclick = () => set(it => { it.surfaces.splice(i, 1); }, true);
    row.querySelector('[data-a=pick]').onclick = () => ctx.actions.selectSurface(i);
    sl.append(row);
  });
  if (!(w.surfaces || []).length) sl.append(html(w.moving && w.moving.type && w.moving.type !== 'none'
    ? `<span class="muted small">None: the whole panel is the control (Moves as a whole, above).</span>`
    : `<span class="muted small">None yet. Wings need ailerons (or elevons), tails need elevators, fins need rudders.</span>`));
  surfs.querySelector('[data-add]').onclick = () => set(it => {
    const used = (it.surfaces || []).filter(s => s.edge !== 'leading' && s.type !== 'slat').reduce((m, s) => Math.max(m, s.to_pct), 0);
    const type = it.vertical ? 'rudder' : /tail|stab/i.test(it.name) ? 'elevator' : (it.surfaces || []).some(s => s.type === 'aileron') ? 'flap' : 'aileron';
    const from = used >= 95 ? 0 : used;
    it.surfaces = [...(it.surfaces || []), { type, edge: 'trailing', from_pct: from, to_pct: Math.min(100, Math.max(from + 20, 95)), chord_pct: 25 }];
  }, true);
  return surfs;
}

function panelFields(host, ctx, w, set, nameField) {
  host.append(group('', nameField(), mirrorField(w, set, 'panel')));
  host.append(note(`This ${w.vertical || /fin/i.test(w.name) ? 'fin' : 'wing'} keeps its exact panels from the original plane, control surfaces included. Press <kbd>Tab</kbd> to drag its corners; rotate or scale it in Object mode.`));
  host.append(group('Look', materialField(ctx, 'Material (whole wing)', materialValue(ctx.spec, w.material_id), v => set((it, spec) => { it.material_id = pickMaterial(spec, v); }, true),
    { none: 'Kept from the converted plane', hint: 'A material paints every panel of this wing; control surfaces with a colour of their own keep it.' })));
  host.append(group('Transform', vec3('Move by', w.offset, (v, f) => set(it => { it.offset = v; }, f)),
    num('Scale', w.scale ?? 1, (v, f) => set(it => { it.scale = v; }, f), { unit: '×', step: 0.05, min: 0.1, max: 10 })));
  host.append(sectionGroup(w, set));
  const st = wingStats(w);
  const roles = (w.panels || []).flatMap(p => (p.surfaces || []).filter(s => s.role !== 'fixed').map(s => `${s.role} (${(s.inputs || []).map(i => `${i.axis} ${i.gain > 0 ? '+' : ''}${fmt(i.gain, 0)}°`).join(', ') || 'no input'})`));
  host.append(group('Details', html(`<dl class="kv"><dt>Area</dt><dd>${fmt(st.area, 2)} m²</dd><dt>Panels</dt><dd>${st.panels}</dd></dl>`),
    html(`<div class="panel-list">${roles.length ? roles.map(r => `<span>• ${esc(r)}</span>`).join('') : '<span>No moving surfaces.</span>'}</div>`)));
}

// ---------------------------------------------------------------- engines, gear, weapons

function engineFields(host, ctx, e, set, nameField) {
  host.append(group('', nameField(), mirrorField(e, set, 'engine')));
  const variant = e.variant || (e.type === 'prop' ? 'piston' : e.type === 'shaft' ? 'turboshaft' : 'turbojet');
  const prop = variant === 'piston' || variant === 'turboprop' || variant === 'electric';
  const kind = select('Kind', variant, [['turbojet', 'Turbojet'], ['turbofan', 'Turbofan'], ['ramjet', 'Ramjet (fast planes only)'], ['rocket', 'Rocket'], ['piston', 'Piston + propeller'], ['turboprop', 'Turboprop + propeller'], ['turboshaft', 'Turboshaft (drives helicopter rotors)'], ['electric', 'Electric motor + propeller']],
    v => set(it => { it.variant = v; it.type = v === 'piston' || v === 'turboprop' || v === 'electric' ? 'prop' : v === 'turboshaft' ? 'shaft' : 'jet'; it.source_type = null; if (v !== 'turbojet' && v !== 'turbofan') { delete it.design; delete it.design_ask; } for (const k of ['prop', 'ram', 'rocket']) { delete it[`${k}_design`]; delete it[`${k}_ask`]; } if (v === 'rocket') it.rocket_design = { mix: 'peroxide-kerosene', pressure_bar: 30, throat_m: 0.07, bell: 4, chambers: 1, year: 1957 }, Object.assign(it, { thrust_kn: 16.3, diameter_m: 0.224, afterburner_kn: 0, sizing: 'thrust' }); if (v === 'turboshaft') it.power_kw ||= 1000; }, true, { outline: true }));
  const g = group('Engine', kind);
  if (variant === 'turboshaft') {
    g.append(num('Shaft power', e.power_kw, (v, f) => set(it => { it.power_kw = v; it.estimated = false; }, f), { unit: 'kW', step: 10, min: 10, digits: 0 }));
    g.append(html(`<span class="faint small">Drives the rotors through the gearbox; it gives no thrust of its own. A light helicopter has about 300 kW, a utility one two engines of 1,000 to 1,500 kW.</span>`));
  } else if (prop && e.prop_design) {
    const d = e.prop_design;
    g.append(html(`<dl class="kv"><dt>Power</dt><dd>${fmt(e.power_kw, 0)} kW</dd><dt>Pull standing still</dt><dd>${fmt(engineThrust(e).dry / 1000, 1)} kN</dd><dt>Propeller</dt><dd>${fmt(d.prop_m, 2)} m, ${d.blades} blades</dd></dl>`), btnRow(button('Open the engine builder', 'engine', () => ctx.actions.buildEngine(e.id), { title: 'Change its cylinders, blower, gearbox and propeller, and run it on the test stand' })),
      btnRow(button('Type the power in instead', 'x', () => set(it => { delete it.prop_design; delete it.prop_ask; }, true), { title: 'Keeps today\'s power and size as plain numbers' })),
      check('Tilts up to hover', e.hover, v => set((it, spec) => { it.hover = v || undefined; if (v) spec.donor = 'auto'; }, true, { outline: true }), '(vertical takeoff: the plane is then built on the game\'s tilt-wing, with its hover controls)'));
    if (e.hover) g.append(tiltSlider(ctx));
  } else if (prop) {
    g.append(btnRow(button('Design this engine', 'engine', () => ctx.actions.buildEngine(e.id), { title: 'Opens the engine builder: pistons, turboprop or electric, by easy questions or part by part' })));
    g.append(row2(num(variant === 'electric' ? 'Motor power' : 'Engine power', e.power_kw, (v, f) => set(it => { it.power_kw = v; it.estimated = false; }, f), { unit: 'kW', step: 10, min: 1, digits: 0 }),
      num('Propeller diameter', e.prop_diameter_m, (v, f) => set(it => { it.prop_diameter_m = v; }, f), { unit: 'm', step: 0.05, min: 0.3, max: 12 })));
    g.append(html(`<dl class="kv"><dt>Static thrust</dt><dd>${fmt(propThrustN(e.power_kw, e.prop_diameter_m) / 1000, 1)} kN</dd></dl>`));
    g.append(html(`<span class="faint small">From power and propeller size (momentum theory, 75 % efficient). The game's propeller gives this thrust too. Blade count and gearbox are only looks.</span>`),
      check('Tilts up to hover', e.hover, v => set((it, spec) => { it.hover = v || undefined; if (v) spec.donor = 'auto'; }, true, { outline: true }),
        '(vertical takeoff: the plane is then built on the game\'s tilt-wing, with its hover controls)'));
    if (e.hover) g.append(tiltSlider(ctx), html('<span class="faint small">It turns on the wing it sits on. Its nacelle turns with it when you tick "Tilts up with the propellers" on that body; a wing can tilt too.</span>'));
    if (variant === 'electric') g.append(live(ctx, x => html(`<span class="faint small">Thin air doesn't weaken a motor and it is nearly cold to heat seekers. The plane's fuel weight is its battery (0.25 kWh a kilogram), so it doesn't last long: ${fmt((x?.flight?.fuel_mass_kg || 0) * 0.225 * 60 / Math.max(1, (ctx.spec.engines || []).reduce((t, o) => t + (+o.power_kw || 0) * (o.mirror ? 2 : 1), 0)), 0)} minutes at full power now.</span>`)));
  } else if (variant === 'rocket' || variant === 'ramjet' && e.ram_design) {
    const rocket = variant === 'rocket';
    g.append(html(`<dl class="kv"><dt>${rocket ? 'Thrust on the ground' : `Thrust at Mach ${fmt(e.ram_design.best_mach, 1)}`}</dt><dd>${fmt(engineThrust(e).dry / 1000, 1)} kN</dd><dt>Widest place</dt><dd>${fmt(e.diameter_m, 2)} m</dd></dl>`),
      btnRow(button('Open the engine builder', 'engine', () => ctx.actions.buildEngine(e.id), { title: rocket ? 'Change what it burns, its chamber and its bell, and run it on the test stand' : 'Change its mouth, burner and best speed, and run it on the test stand' })));
    g.append(note(rocket ? 'It pushes at any height and speed, but drinks the plane\'s fuel in minutes: fuel and oxygen come out of the same tanks. Give it plenty, or put a jet beside it.' : 'It gives nothing standing still. Put a jet or a rocket beside it to take off and speed up; a plane with nothing but ramjets gets a booster until Mach 1.6.'));
  } else if (e.design && variant !== 'ramjet') {
    g.append(html(`<dl class="kv"><dt>Thrust</dt><dd>${fmt(e.thrust_kn, 1)} kN</dd>${e.afterburner_kn > e.thrust_kn ? `<dt>With afterburner</dt><dd>${fmt(e.afterburner_kn, 1)} kN</dd>` : ''}<dt>Widest place</dt><dd>${fmt(e.diameter_m, 2)} m</dd></dl>`),
      btnRow(button('Open the engine builder', 'engine', () => ctx.actions.buildEngine(e.id), { title: 'Change its fan, compressor, burner, turbine, afterburner and nozzle, and run it on the test stand' })),
      btnRow(button('Type the thrust in instead', 'x', () => set(it => { delete it.design; delete it.design_ask; it.sizing = 'thrust'; }, true), { title: 'Keeps today\'s thrust and size as plain numbers' })));
  } else {
    g.append(btnRow(button('Design this engine', 'engine', () => ctx.actions.buildEngine(e.id), { title: 'Opens the engine builder: say what it is for, or set every part by hand' })));
    const sizing = e.sizing === 'designed' ? 'designed' : 'thrust';
    g.append(select('Thrust', sizing, [['thrust', 'I know the thrust'], ['designed', 'Work it out from size and turbine temperature']], v => set(it => { it.sizing = v; if (v === 'designed') { it.turbine_temp_k ||= 1400; it.afterburner = (+it.afterburner_kn || 0) > (+it.thrust_kn || 0); } }, true)));
    if (sizing === 'designed') {
      g.append(row2(num('Diameter', e.diameter_m, (v, f) => set(it => { it.diameter_m = v; }, f), { unit: 'm', step: 0.02, min: 0.2, max: 4 }),
        num('Turbine temperature', e.turbine_temp_k || 1400, (v, f) => set(it => { it.turbine_temp_k = v; it.estimated = false; }, f), { unit: 'K', step: 10, min: 600, max: 2200, digits: 0 })));
      if (variant !== 'ramjet') g.append(check('Afterburner', e.afterburner, v => set(it => { it.afterburner = v; }, true), '(about +55 % thrust)'));
      const t = engineThrust(e);
      g.append(html(`<dl class="kv"><dt>Dry thrust</dt><dd>${fmt(t.dry / 1000, 1)} kN</dd>${t.afterburner ? `<dt>Afterburner</dt><dd>${fmt(t.afterburner / 1000, 1)} kN</dd>` : ''}</dl>`));
      g.append(html(`<span class="faint small">Fitted to real engines: a Jumo 004 (0.74 m, 1,050 K) gives 8.8 kN and an AL-31F (1.28 m, 1,665 K) 76 kN. Hotter and bigger means more thrust.</span>`));
    } else {
      g.append(row2(num('Thrust', e.thrust_kn, (v, f) => set(it => { it.thrust_kn = v; it.estimated = false; }, f), { unit: 'kN', step: 0.5, min: 0.5, digits: 1 }),
        variant === 'ramjet' ? null : num('With afterburner', e.afterburner_kn || 0, (v, f) => set(it => { it.afterburner_kn = v; it.estimated = false; }, f), { unit: 'kN', step: 0.5, min: 0, digits: 1, hint: '0 = none' })));
      g.append(num('Diameter', e.diameter_m, (v, f) => set(it => { it.diameter_m = v; }, f), { unit: 'm', step: 0.02, min: 0.2, max: 4 }));
    }
    if (variant !== 'ramjet') {
    const turn = e.vectoring_deg == null ? 'stock' : e.vectoring_deg > 0 ? (e.vectoring_yaw ? '3d' : '2d') : 'none';
    g.append(select('Thrust vectoring', turn, [['stock', 'As on the stock plane'], ['none', 'None: fixed nozzle'], ['2d', 'Up and down'], ['3d', 'Up, down and sideways']], v => set(it => {
      it.vectoring_deg = v === 'stock' ? undefined : v === 'none' ? 0 : it.vectoring_deg > 0 ? it.vectoring_deg : 15;
      it.vectoring_yaw = v === '3d' ? true : undefined;
    }, true)));
    if (e.vectoring_deg > 0) g.append(num('Nozzle turns', e.vectoring_deg, (v, f) => set(it => { it.vectoring_deg = v; }, f), { unit: '°', step: 1, min: 1, max: 20, digits: 0 }));
    // Not offered (2026-12-23): in the game a jump jet of ours doesn't hold a hover and dives once its nozzles swing back. A plane that already has it can switch it off.
    if (e.hover) g.append(check('Hovers: nozzles swing down', e.hover, v => set((it, spec) => { it.hover = v || undefined; if (v) { it.vectoring_deg = undefined; spec.donor = 'auto'; } }, true),
      '(not ready yet: in the game it doesn\'t hold a hover, and it dives after take-off. Switch it off to fly this plane)'));
    }
    if (variant === 'ramjet') g.append(note('The thrust is what it gives near Mach 2.5. Standing still it gives nothing, at Mach 1 about a sixth, at Mach 1.5 half. Put a turbojet or turbofan beside it to take off and speed up; a plane with nothing but ramjets gets a booster until then.'));
  }
  if (e.estimated) g.append(html(`<span class="faint small">Thrust was estimated from the Flyout engine. Change it if you know better.</span>`));
  if (e.type === 'jet' && variant !== 'rocket') g.append(airFields(ctx, e, set));
  host.append(g);
  const startedCentred = Math.abs((e.position || [0])[0]) < 0.01;
  host.append(group('Placement', vec3('Position', e.position, (v, f) => set(it => {
    if (f && startedCentred && Math.abs(v[0]) >= 0.01 && !it.mirror) it.mirror = true; // a centred engine moved aside gets its twin
    it.position = v;
  }, f, { outline: true })), btnRow(button('Select its nozzle and parts too', 'select', () => ctx.actions.selectEngineParts(), { title: 'The nozzle, its petals and the body round the engine, so they all move together' }))));
}

const ROTOR_ROLES = [['main', 'Main rotor'], ['tail', 'Tail rotor'], ['fan', 'Ducted fan (fenestron)'], ['notar', 'NOTAR tail (the look; flies as a hidden fan)']];

function rotorFields(host, ctx, r, set, nameField) {
  const main = (r.role || 'main') === 'main';
  host.append(group('', nameField(), select('Kind', r.role || 'main', ROTOR_ROLES, v => set(it => {
    it.role = v;
    if (v === 'main') { it.radius_m = Math.max(it.radius_m || 0, 4); it.rpm = it.rpm > 700 ? 300 : it.rpm || 300; }
    else { it.radius_m = Math.min(it.radius_m || 1, v === 'notar' ? 0.5 : 1.5); it.rpm = it.rpm < 500 ? (v === 'fan' ? 3000 : 1300) : it.rpm; if (v === 'fan') it.blades = Math.max(it.blades || 0, 8); }
  }, true, { outline: true }))));
  const R = +r.radius_m || 1, rpm = +r.rpm || 300;
  const tip = rpm * 2 * Math.PI / 60 * R;
  const g = group(main ? 'Rotor' : 'Anti-torque',
    row2(num(main ? 'Radius (blade tip)' : 'Radius', r.radius_m, (v, f) => set(it => { it.radius_m = v; }, f), { unit: 'm', step: 0.05, min: 0.2, max: 20 }),
      num('Blades', r.blades ?? 4, (v, f) => set(it => { it.blades = Math.round(v); }, f), { step: 1, min: 2, max: 13, digits: 0 })),
    row2(num('Blade chord', r.chord_m ?? 0.4, (v, f) => set(it => { it.chord_m = v; }, f), { unit: 'm', step: 0.01, min: 0.05, max: 1.5 }),
      num('Rotor speed', r.rpm, (v, f) => set(it => { it.rpm = v; }, f), { unit: 'rpm', step: 5, min: 100, max: 8000, digits: 0 })),
    select('Turns', r.direction || 'ccw', [['ccw', main ? 'Counter-clockwise from above' : 'Counter-clockwise'], ['cw', main ? 'Clockwise from above' : 'Clockwise']], v => set(it => { it.direction = v; }, true)),
    html(`<dl class="kv"><dt>Tip speed</dt><dd>${fmt(tip, 0)} m/s</dd><dt>Disc area</dt><dd>${fmt(Math.PI * R * R, 1)} m²</dd></dl>`),
    html(`<span class="faint small">${main ? 'Tip speeds of 190 to 230 m/s are usual. Two main rotors turning opposite ways (one above the other, front and back or side by side) need no tail rotor; nor do more, up to eight. Each lifts where it stands, with 2 to 8 blades.' : 'It pushes sideways to stop the main rotor turning the helicopter. Bigger and further back pushes harder.'}</span>`));
  host.append(g);
  if (r.role !== 'notar') {
    // How it looks; nothing here changes how it flies.
    const l = { ...LOOK, ...r.look }, put = (k, v, f, draw) => set(it => { it.look = { ...LOOK, ...it.look, [k]: v }; }, f, draw), tint = l.tip_color, fan = r.role === 'fan';
    const look = group('Head and blades');
    if (!fan) look.append(select('Rotor head', l.head, HEADS.filter(h => h[0] !== 'seesaw' || Math.round(+r.blades) === 2), v => put('head', v, true)), select('Blade ends', l.tip, TIPS, v => put('tip', v, true)),
      row2(num('Blades begin at', l.root_cut_pct, (v, f) => put('root_cut_pct', v, f), { unit: '%', step: 1, min: 8, max: 40, digits: 0 }), num('Width at the tip', l.tip_chord_pct, (v, f) => put('tip_chord_pct', v, f), { unit: '%', step: 5, min: 40, max: 120, digits: 0 })));
    if (main) look.append(row2(num('Hang at rest', l.droop_deg, (v, f) => put('droop_deg', v, f), { unit: '°', step: 0.5, min: 0, max: 8 }), num('Blades turned by', l.start_deg, (v, f) => put('start_deg', v, f), { unit: '°', step: 5, min: -180, max: 180, digits: 0 })), select('Mast fairing', l.fairing, FAIRINGS, v => put('fairing', v, true)));
    look.append(colorField('Blade colour', l.blade_color || [0.082, 0.086, 0.088], (v, f) => put('blade_color', v.slice(0, 3), f)));
    if (!fan) { look.append(check('Painted tips', !!tint, v => put('tip_color', v ? [0.80, 0.56, 0.08] : null, true, { outline: true }))); if (tint) look.append(colorField('Tip colour', tint, (v, f) => put('tip_color', v.slice(0, 3), f))); }
    host.append(look, group('Try it', trySlider(ctx, 'rotors', 'Rotors turning')));
  }
  if (main) host.append(group('Controls',
    row2(num('Mast tilt forward', r.tilt_deg ?? 0, (v, f) => set(it => { it.tilt_deg = v; }, f), { unit: '°', step: 0.5, min: -15, max: 15 }),
      num('Cyclic range', r.cyclic_deg ?? 10, (v, f) => set(it => { it.cyclic_deg = v; }, f), { unit: '°', step: 0.5, min: 2, max: 20 })),
    num('Collective range', r.collective_max_deg ?? 14, (v, f) => set(it => { it.collective_max_deg = v; }, f), { unit: '°', step: 0.5, min: 2, max: 25 })));
  else host.append(group('Push', check('Pushes to the left', r.push_left, v => set(it => { it.push_left = v; }, true))));
  host.append(group('Placement', vec3(main ? 'Hub' : 'Centre', r.position, (v, f) => set(it => { it.position = v; }, f, { outline: true }))));
  host.append(note('Helicopters fly in the game. The app\'s own flight is for planes only; here you see how this one hovers.'));
}

function gearFields(host, ctx, g, set, nameField) {
  host.append(group('', nameField(), select('Kind', g.kind, [['nose', 'Nose wheel'], ['main', 'Main wheels'], ['tail', 'Tail wheel'], ['skid', 'Skids (helicopter)'], ['other', 'Other']], v => set(it => { it.kind = v; if (v === 'nose') it.steerable = true; if (v === 'skid') { it.skid_length_m ||= 2.6; it.wheel_radius = 0.05; it.retractable = false; it.brakes = false; it.mirror = true; } }, true, { outline: true })),
    mirrorField(g, set, 'wheel')));
  host.append(modelGroup(ctx, g));
  host.append(group('Placement and size', vec3('Mount point (top of the strut)', g.position, (v, f) => set((it, spec) => moveWithModels(spec, it, 'position', v), f)),
    row2(num('Strut length', g.strut_length, (v, f) => set(it => { it.strut_length = v; }, f), { unit: 'm', step: 0.02, min: 0.05 }),
      num('Wheel radius', g.wheel_radius, (v, f) => set(it => { it.wheel_radius = v; }, f), { unit: 'm', step: 0.01, min: 0.05 })),
    g.kind === 'skid' || Math.abs(g.position?.[0] || 0) < 0.05 ? null : num('Leg leans out of the body by', g.leg_in_m || 0, (v, f) => set(it => { it.leg_in_m = v || undefined; }, f), { unit: 'm', step: 0.05, min: 0, max: Math.abs(g.position[0]), title: 'How much nearer to the middle the top of the leg is than the wheel. 0: straight down' }),
    g.kind === 'skid' ? null : select('Wheels on the leg', String(g.wheels || 0), [['0', 'As its size asks for'], ['1', 'One'], ['2', 'Two side by side'], ['4', 'Four on a beam'], ['6', 'Six on a beam']], v => set(it => { it.wheels = +v || undefined; }, true), '<span class="faint" title="How many wheels the leg stands on here, in pictures and in exported models. For now your plane wears the stock plane\'s legs in the game, with their own wheels.">in the game it wears the stock plane\'s legs for now</span>'),
    num('Suspension travel', g.travel ?? 0.2, (v, f) => set(it => { it.travel = v; }, f), { unit: 'm', step: 0.01, min: 0, hint: 'for now it keeps the stock leg\'s in the game' })));
  if (g.kind === 'skid') host.append(group('Skid', num('Skid length', g.skid_length_m ?? 2.6, (v, f) => set(it => { it.skid_length_m = v; }, f), { unit: 'm', step: 0.05, min: 0.5, max: 8 }),
    html(`<span class="faint small">The tube's radius is the wheel radius above; its legs are the strut length.</span>`)));
  host.append(group('Behaviour', check('Steers', g.steerable, v => set(it => { it.steerable = v; }, true)), check('Brakes', g.brakes, v => set(it => { it.brakes = v; }, true)),
    check('Folds up in flight', g.retractable, v => set(it => { it.retractable = v; }, true), 'off: it stays down, with its drag'),
    html(`<span class="faint small">Every wheel you place gets a leg in the game: the stock plane's move under them, and when it has fewer than you placed, more are made like them. On the plane's own airframe they have this height and wheel size, and springs for your plane's weight. Each leg steers and brakes as set here (a plane with no steering or no brakes at all keeps the stock plane's). For now the legs look and fold as the stock plane's do.</span>`),
    g.kind !== 'skid' && g.retractable !== false ? wheelSlider(ctx) : null));
  host.append(group('', button('Auto-place all gear', 'magic', () => ctx.actions.autoGear()),
    html(`<span class="faint small">A nose wheel and two main wheels where they balance the plane, with struts long enough to clear the ground.</span>`)));
}

/** The bays' doors: a try-out, or why there are none. (The builder's stations and the bays' numbers differ by mirrored copies, so this is for the plane.) */
function bayDoors(ctx) {
  const bays = ctx.analysis?.weapon_bays || [], none = bays.filter(b => !b.doors).length;
  const el = html('<div></div>');
  if (none < bays.length) el.append(trySlider(ctx, 'bay', 'Open the doors'));
  if (none) el.append(html(`<span class="faint small">${none < bays.length ? 'One of the bays has' : 'There is'} too little body skin under it to cut doors from, so it opens without any. Move the station over the body's belly for doors.</span>`));
  return el;
}

/** How the doors of the plane's bays end, and the colour inside (`spec.bay_doors`): one setting for the whole plane. */
function bayLook(ctx, set) {
  const d = ctx.spec.bay_doors || {}, ends = d.ends || 'straight', deep = d.deep_m ?? 0.15, teeth = d.teeth ?? 4, put = change => (v, f = true) => set((it, spec) => { spec.bay_doors = { ends, deep_m: deep, teeth, ...(spec.bay_doors || {}), ...change(v) }; }, f);
  const el = html('<div></div>');
  el.append(select('Ends of the bay doors', ends, [['straight', 'Straight'], ['pointed', 'Pointed'], ['saw', 'Sawtooth']], put(v => ({ ends: v }))));
  const depth = num(ends === 'saw' ? 'Teeth are deep' : 'Point is deep', deep, put(v => ({ deep_m: v })), { unit: 'm', step: 0.01, min: 0.02, max: 0.8, title: 'How far the ends run out in front and behind' });
  if (ends === 'saw') el.append(row2(num('Teeth', teeth, put(v => ({ teeth: v })), { step: 1, min: 2, max: 8, digits: 0, title: 'Over the width of both doors' }), depth)); else if (ends === 'pointed') el.append(depth);
  el.append(colorField('Inside', d.color || [0.78, 0.79, 0.77], put(v => ({ color: v.slice(0, 3) }))), html('<span class="faint small">For all the plane\'s bays. Radar sees slanted edges less, which is why stealth jets have them; here it is only looks.</span>'));
  return el;
}

/** What the intakes let in against what the engines want (kg of air a second), and a way out when it is too little. Nothing for an engine out in the open. */
function airFields(ctx, e, set) {
  return live(ctx, a => {
    const air = a?.intakes, wants = Object.values(air?.by_engine || {}).reduce((t, v) => t + v, 0);
    if (!(air?.by_engine?.[e.id] > 0) || !(air.lets_in_kg_s > 0)) return html('<span></span>');
    const by = wants / air.lets_in_kg_s, small = by > 1.005, el = html(`<div><dl class="kv"><dt>Air the intakes let in</dt><dd>${fmt(air.lets_in_kg_s, 0)} kg/s</dd><dt>Air the engines want</dt><dd>${fmt(wants, 0)} kg/s</dd></dl></div>`);
    if (small) el.append(note(`The intakes are too small: ${Math.round(100 / by)} % of the air gets in.${e.design ? ' The engines give that much less thrust.' : ' The plane keeps the thrust you typed in.'}`, 'warn'), btnRow(button('Make the intakes bigger', 'engine', () => set((it, spec) => widenIntakes(spec, by * 1.02), true), { title: `Opens them ${Math.round((by * 1.02 - 1) * 100)} % wider` })));
    return el;
  });
}

function tankFields(host, ctx, t, set, nameField) {
  const size = kg => { const [w, h, l] = tankSize({ ...t, kg }); return `${Math.round(litres(kg)).toLocaleString('en-US')} litres, ${fmt(w, 2)} × ${fmt(h, 2)} × ${fmt(l, 2)} m`; }, holds = html(`<span class="faint small">${size(t.kg)}</span>`);
  host.append(group('', nameField(), mirrorField(t, set, 'tank')));
  host.append(group('Fuel', num(t.mirror ? 'Fuel in each' : 'Fuel in it', t.kg, (v, f) => { holds.textContent = size(v); set(it => { it.kg = v; }, f, f ? undefined : { inspector: false }); }, { unit: 'kg', step: 10, min: 1, max: 200000, digits: 0 }), holds,
    select('Form', t.form || 'block', FORMS, v => set(it => { it.form = v; }, true)), live(ctx, x => balanceBar(x?.flight)),
    html('<span class="faint small">The plane carries what its tanks hold. In the game a tank in a wing sits in that part of the wing and one in the body in the body part round it: when it is hit it leaks and can burn there, and it goes when that part breaks off. All tanks empty together, in the app and in the game.</span>')));
  host.append(group('Placement', vec3('Position', t.position, (v, f) => set(it => { it.position = v; }, f))));
}

function hardpointFields(host, ctx, h, set, nameField) {
  host.append(group('', nameField(), mirrorField(h, set, 'station'), check('Inside a weapons bay', h.internal, v => set(it => { it.internal = v; }, true), 'the store is carried inside, behind doors; the stock plane needs a bay for it'),
    h.internal ? bayDoors(ctx) : html(''), h.internal ? bayLook(ctx, set) : html('')));
  host.append(group('Placement', vec3('Position', h.position, (v, f) => set(it => { it.position = v; }, f))));
  munitionFields(host, ctx, h);
  const box = group('Weapons it can carry');
  const allowed = new Set(h.allows || []);
  WEAPONS.filter(([k]) => (k !== 'tank' && k !== 'gun-pod') || allowed.has(k)).forEach(([k, label]) =>
    box.append(check(label, allowed.has(k), v => set(it => { const s = new Set(it.allows || []); v ? s.add(k) : s.delete(k); it.allows = [...s]; }, true))));
  box.append(html(`<span class="faint small">In the game the stock plane's weapon stations move onto your hardpoints (left and right in pairs, inner ones first) and offer only the kinds ticked here (a pair offers what both sides allow). Stations that find no hardpoint aren't offered, and stores too heavy for your plane's weight aren't either. Drop tanks and gun pods stay offered where the stock plane has them unless a list names them. You pick the weapons in the loadout screen.</span>`));
  host.append(box);
}

const NOSES = [['ogive', 'Pointed, curved'], ['cone', 'Pointed, straight'], ['dome', 'Glass dome'], ['flat', 'Flat window']];

/** The plane's own weapon on a hardpoint: which one, and the weapon itself, shared by every hardpoint that carries it. */
function munitionFields(host, ctx, h) {
  const own = ctx.spec.munitions || [], m = munitionOf(ctx.spec, h);
  const pick = select('Loaded with', m ? m.id : '', [['', "The game's weapons"], ...own.map(x => [x.id, x.name])], v => ctx.actions.carry(h.id, v));
  const start = html(`<label class="field"><span class="label">Make a new one</span><select aria-label="Make a new weapon"><option value="">Pick a kind…</option>${MUNITION_KINDS.map(([k, t]) => `<option value="${k}">${esc(t)}</option>`).join('')}</select></label>`);
  start.querySelector('select').addEventListener('change', e => { if (e.target.value) ctx.actions.newMunition(h.id, e.target.value); });
  const shown = m ? null : select('Shown in the view', STORES.some(([k]) => k === h.original_payload) ? h.original_payload : 'empty', STORES, v => ctx.change(s => {
    const it = (s.hardpoints || []).find(x => x.id === h.id); if (!it) return;
    it.original_payload = v; if (v !== 'empty' && !(it.allows || []).includes(v)) it.allows = [...(it.allows || []), v];
  }, true), '<span class="faint" title="Only a picture: in the game you pick the pod or the tank in the loadout">ⓘ</span>');
  const box = group('Your own weapon', pick, shown, own.length < 8 ? start : html('<span class="faint small">A plane can have up to 8 weapons of its own.</span>'));
  host.append(box);
  if (!m) { box.append(html('<span class="faint small">Shape your own missile or bomb. It shows here as it will in the game, and flies with the seeker of the game\'s weapon nearest to it.</span>')); return; }

  const set = (fn, final, opts) => ctx.change(s => { const x = (s.munitions || []).find(y => y.id === m.id); if (x) fn(x); }, final, opts);
  const n = (label, key, unit, step, min, max, digits = 2, title = '') => num(label, m[key], (v, f) => set(x => { x[key] = v; }, f), { unit, step, min, max, digits, title });
  const kg = v => `${v >= 100 ? Math.round(v) : Math.round(v * 10) / 10} kg`;
  const facts = live(ctx, a => {
    const r = (a?.munitions || []).find(x => x.id === m.id);
    return !r ? null : [html(`<dl class="kv">
      <dt>Weight</dt><dd>${kg(r.mass_kg)}</dd>
      <dt>Reach</dt><dd>${r.range_km >= 20 ? Math.round(r.range_km) : r.range_km.toFixed(1)} km</dd>
      ${r.top_speed ? `<dt>Top speed</dt><dd>${Math.round(r.top_speed * 3.6)} km/h (Mach ${(r.top_speed / 320).toFixed(1)})</dd>` : ''}
      <dt>Warhead</dt><dd>${kg(r.warhead_kg)}${m.piercing ? ', armour-piercing' : ''}</dd>
      <dt>Price each</dt><dd>$${r.price_m >= 1 ? `${r.price_m.toFixed(2)} million` : `${Math.max(1, Math.round(r.price_m * 1000))},000`}</dd>
      <dt>Seeker from</dt><dd>${esc(r.based_on)}</dd></dl>`), reachDrawing(r), ...(r.tips || []).map(t => note(esc(t), 'warn'))];
  });
  host.append(group(esc(m.name), text('Name', m.name, (v, f) => set(x => { x.name = v; }, f, { inspector: false })),
    select('Kind', m.kind, MUNITION_KINDS, v => ctx.change(s => {
      const x = (s.munitions || []).find(y => y.id === m.id); if (!x) return;
      x.kind = v;
      if (isPowered(x) && !(x.fuel_kg > 0)) x.fuel_kg = Math.round((x.warhead_kg || 20) * 0.6);
      for (const p of s.hardpoints || []) if (p.carries === m.id && !(p.allows || []).includes(stationKind(x))) p.allows = [...(p.allows || []), stationKind(x)];
    }, true)), facts));
  host.append(group('Body', row2(n('Length', 'length_m', 'm', 0.05, 0.8, 9), n('Diameter', 'diameter_m', 'm', 0.01, 0.06, 1.2, 3)),
    row2(select('Nose', m.nose || 'ogive', NOSES, v => set(x => { x.nose = v; }, true)), n('Nose length', 'nose_length', '× dia.', 0.1, 0.3, 6)),
    row2(colorField('Colour', m.color, (c, f) => set(x => { x.color = c.slice(0, 3); }, f)), check('Marking rings', m.bands !== false, v => set(x => { x.bands = v; }, true)))));
  host.append(group('Fins and wings', row2(n('Tail fins, tip to tip', 'fin_span_m', 'm', 0.02, 0, 4), n('Fin length', 'fin_chord_m', 'm', 0.02, 0.03, 3)),
    row2(n('Fin sweep', 'fin_sweep_deg', '°', 1, 0, 75, 0), n('Wings, tip to tip', 'wing_span_m', 'm', 0.05, 0, 6)),
    row2(n('Front fins, tip to tip', 'canard_span_m', 'm', 0.02, 0, 3), n('Front fin length', 'canard_chord_m', 'm', 0.01, 0.02, 2)),
    m.wing_span_m > 0 ? n('Wing width', 'wing_chord_m', 'm', 0.02, 0.03, 2) : null,
    html('<span class="faint small">0 leaves front fins or wings off. Wings lie folded along the body until it is let go.</span>')));
  const later = (+m.sustain_share || 0) > 0;
  host.append(group(isPowered(m) ? 'Warhead and motor' : 'Warhead', n('Warhead', 'warhead_kg', 'kg', 1, 0.5, 6000, 1), check('Goes through armour', m.piercing, v => set(x => { x.piercing = v; }, true), '(and concrete), with a smaller blast'),
    isPowered(m) ? row2(n('Fuel', 'fuel_kg', 'kg', 1, 0.5, 4000, 1), n('Burns for', 'burn_s', 's', 0.5, 0.5, 1200, 1)) : null,
    isPowered(m) && m.kind !== 'cruise' ? check('Second, longer burn', later, v => set(x => { x.sustain_share = v ? 0.5 : 0; if (v && !(x.sustain_s > 0.5)) x.sustain_s = 8; }, true), 'a weaker push that carries it further') : null,
    isPowered(m) && m.kind !== 'cruise' && later ? row2(slider('Fuel for it', m.sustain_share, (v, f) => set(x => { x.sustain_share = Math.min(0.95, v); }, f)), n('Burns for', 'sustain_s', 's', 1, 0.5, 1200, 1)) : null,
    n('Hardest turn', 'g_limit', 'g', 1, 2, 100, 0, 'A stronger body weighs more')));
  host.append(group('', button('Delete this weapon', 'trash', () => ctx.actions.dropMunition(m.id))));
}

function decalFields(host, ctx, d, set, nameField) {
  host.append(group('', nameField(), html(`<img src="/api/references/${encodeURIComponent(d.image || '')}" alt="" style="width:100%;max-height:120px;object-fit:contain;background:var(--viewport-bg);border:1px solid var(--line);border-radius:3px">`),
    button('Place it again on the plane', 'image', () => ctx.actions.placeDecal?.())));
  const aspect = (+d.height_m || 1) / Math.max(0.001, +d.width_m || 1);
  host.append(group('Size and turn',
    row2(num('Width', d.width_m ?? 1, (v, f) => set(it => { const k = (+it.height_m || 1) / Math.max(0.001, +it.width_m || 1); it.width_m = v; if (it.keep_aspect !== false) it.height_m = Math.round(v * k * 1000) / 1000; }, f), { unit: 'm', step: 0.05, min: 0.02, max: 30 }),
      num('Height', d.height_m ?? aspect, (v, f) => set(it => { const k = (+it.width_m || 1) / Math.max(0.001, +it.height_m || 1); it.height_m = v; if (it.keep_aspect !== false) it.width_m = Math.round(v * k * 1000) / 1000; }, f), { unit: 'm', step: 0.05, min: 0.02, max: 30 })),
    check('Keep the picture\'s shape', d.keep_aspect !== false, v => set(it => { it.keep_aspect = v ? undefined : false; }, true)),
    row2(num('Turned', d.rotation_deg || 0, (v, f) => set(it => { it.rotation_deg = v; }, f), { unit: '°', step: 5, min: -180, max: 180, digits: 0 }),
      num('Opacity', (d.opacity ?? 1) * 100, (v, f) => set(it => { it.opacity = v / 100; }, f), { unit: '%', step: 5, min: 5, max: 100, digits: 0 }))));
  host.append(group('Placement', vec3('Centre', d.position, (v, f) => set(it => { it.position = v; }, f)),
    vec3('Faces', d.normal || [1, 0, 0], (v, f) => set(it => { it.normal = v; }, f), { unit: '', step: 0.05 }),
    num('Reach into the skin', d.depth_m ?? 0.5, (v, f) => set(it => { it.depth_m = v; }, f), { unit: 'm', step: 0.05, min: 0.02, max: 5 }),
    check('A copy on the other side', d.mirror, v => set(it => { it.mirror = v; }, true)),
    d.mirror ? check('The copy reads the same way (numbers, text)', d.read_same !== false, v => set(it => { it.read_same = v; }, true), '(off: a mirror image, for nose art that points forward on both sides)') : html(''),
    check('Flip the picture', d.flip_x, v => set(it => { it.flip_x = v || undefined; }, true)),
    html(`<span class="faint small">In the game the picture is wrapped onto the skin it faces (body and wings) within its reach; here it shows flat. PNG pictures keep their see-through parts.</span>`)));
}

/** A window or a hole in the skin, or a row of them. */
function openingFields(host, ctx, o, set, nameField) {
  const kind = OPENING_KINDS.some(k => k[0] === o.kind) ? o.kind : 'window', count = Math.max(1, Math.round(+o.count || 1));
  const n = (label, k, usual, unit, opts) => num(label, o[k] ?? usual, (v, f) => set(it => { it[k] = v; }, f), { unit, step: 0.01, min: 0, max: 10, digits: 3, ...opts });
  host.append(group('', nameField(),
    select('Start from', '', [['', 'A ready-made shape…'], ...READY_OPENINGS.map(([id, label]) => [id, label])], v => {
      const r = READY_OPENINGS.find(x => x[0] === v);
      if (r) set(it => { const { mirror, ...rest } = r[2]; for (const k of ['depth_m', 'spacing_m', 'ribs', 'doors']) delete it[k]; Object.assign(it, rest); }, true, { outline: true });
    }),
    select('Kind', kind, OPENING_KINDS, v => set(it => {
      it.kind = v;
      // Glass gets a dark wall behind it (without one you look right through a hollow body), a hole gets a floor.
      if (v !== 'window' && !(+it.depth_m > 0)) it.depth_m = v === 'glass' ? 0.4 : 0.1;
      if (v === 'window') delete it.depth_m;
      if (v !== 'hole') delete it.doors;
    }, true, { outline: true })),
    mirrorField(o, set, 'one')));
  host.append(group('Shape',
    row2(n('Width', 'width_m', 0.26, 'm', { min: 0.02 }), n('Height', 'height_m', 0.36, 'm', { min: 0.02 })),
    slider('Round corners', o.corners ?? 0.7, (v, f) => set(it => { it.corners = v; }, f), 'As wide as high and all the way round: a circle'),
    row2(num('Narrower at the top', (o.taper || 0) * 100, (v, f) => set(it => { it.taper = v / 100; }, f), { unit: '%', step: 5, min: -70, max: 70, digits: 0, title: 'Below 0: narrower at the bottom' }),
      num('Leans', (o.lean || 0) * 100, (v, f) => set(it => { it.lean = v / 100; }, f), { unit: '%', step: 5, min: -100, max: 100, digits: 0, title: 'Its top towards one side; below 0 towards the other' })),
    row2(num('Turned', o.rotation_deg || 0, (v, f) => set(it => { it.rotation_deg = v; }, f), { unit: '°', step: 5, min: -180, max: 180, digits: 0 }),
      n('Frame', 'frame_m', 0.025, 'm', { step: 0.005, max: 0.5, title: 'The raised rim round it; 0 has none' })),
    kind === 'window' ? null : n(kind === 'hole' ? 'Depth' : 'Dark wall behind the glass at', 'depth_m', kind === 'hole' ? 0.1 : 0, 'm', { step: 0.05, min: kind === 'hole' ? 0.01 : 0, title: kind === 'hole' ? 'How deep it goes' : '0: no wall, you look right into the body' }),
    kind === 'hole' ? n('Pointed ends', 'point_m', 0, 'm', { step: 0.05, min: 0, title: 'Its top and bottom run out to a point in the middle, as on a stealth jet\'s wheel doors; 0: straight' }) : null,
    kind === 'hole' ? check('Ribs inside', o.ribs, v => set(it => { it.ribs = v || undefined; }, true), 'across its floor and up its walls, as in a wheel well') : null,
    kind === 'hole' ? select('Doors', String(Math.max(0, Math.min(2, Math.round(+o.doors || 0)))), [['0', 'None: it stays open'], ['1', 'One'], ['2', 'Two, side by side']], v => set(it => { it.doors = +v || undefined; }, true),
      '<span class="faint" title="Cut from the skin over the hole, with its shape and paint. They open and shut with the landing gear.">open with the wheels</span>') : null,
    kind === 'hole' && +o.doors > 0 ? wheelSlider(ctx) : null));
  host.append(group('Row', row2(num('How many', count, (v, f) => set(it => { it.count = Math.round(v); if (v > 1 && !(+it.spacing_m > 0)) it.spacing_m = Math.round((+it.width_m || 0.26) * 200) / 100; }, f, { outline: f }), { step: 1, min: 1, max: MAX_IN_ROW, digits: 0 }),
    count > 1 ? n('Middle to middle', 'spacing_m', 0.5, 'm', { min: 0.02, max: 20 }) : null),
    count > 1 ? html('<span class="faint small">The row runs back from the first one, along the skin.</span>') : null));
  host.append(group('Look',
    materialField(ctx, kind === 'hole' ? 'Inside' : kind === 'glass' ? 'Glass' : 'Pane', materialValue(ctx.spec, o.material_id), v => set((it, spec) => { it.material_id = pickMaterial(spec, v); }, true), { none: kind === 'hole' ? 'Dark' : kind === 'glass' ? 'The canopy\'s glass' : 'Dark glass', quiet: true }),
    +(o.frame_m ?? 0.025) > 0.001 ? materialField(ctx, 'Frame', materialValue(ctx.spec, o.frame_material_id), v => set((it, spec) => { it.frame_material_id = pickMaterial(spec, v); }, true), { none: 'As the skin round it', quiet: true }) : null));
  host.append(group('Placement', button('Slide it over the skin', 'move', () => ctx.actions.putOnSkin?.(), { keys: 'G' }),
    vec3(count > 1 ? 'Middle of the first' : 'Middle', o.position, (v, f) => set(it => { it.position = v; }, f)),
    vec3('Faces', o.normal || [1, 0, 0], (v, f) => set(it => { it.normal = v; }, f), { unit: '', step: 0.05 }),
    html('<span class="faint small">It cuts the bodies and shapes it lies on, not wings. A red patch in the view means there is no body under it.</span>')));
}

function gunFields(host, ctx, g, set, nameField) {
  host.append(group('', nameField(), mirrorField(g, set, 'gun')));
  const cal = num('Calibre', g.caliber_mm, (v, f) => set(it => { it.caliber_mm = v; }, f, { outline: f }), { unit: 'mm', step: 0.1, min: 5, max: 40, digits: 1 });
  const kinds = [['', 'Fixed gun'], ['12.7mmRotaryTurret', 'Turret: 12.7 mm rotary'], ['turret_20mm_rotary', 'Turret: 20 mm rotary'], ['Gunpod_25mm_flex', 'Turret: 25 mm flexible pod'],
    ['turret_30mm_chaingun', 'Turret: 30 mm chaingun'], ['turret_30mm_rotary', 'Turret: 30 mm rotary'], ['Turret_12.7mm_door', 'Door gun: 12.7 mm'], ['Turret_40mm_grenade', 'Door gun: 40 mm grenades'],
    ['57mmSideMount', 'Gunship cannon: 57 mm'], ['76mmSideMount', 'Gunship cannon: 76 mm'], ['laser_CargoJet1', 'Laser turret: 1.1 MW']];
  const sideGun = k => /door|SideMount|40mm/.test(k);
  // Door guns and gunship cannons fire out of the side they are on; the others start facing ahead.
  const kind = select('Kind', g.turret || '', kinds, v => set(it => {
    const was = it.turret || ''; it.turret = v || undefined;
    if (sideGun(v) !== sideGun(was)) it.direction = sideGun(v) ? [(+it.position?.[0] || 0) < 0 ? -1 : 1, 0, 0] : [0, 0, 1];
  }, true));
  if (g.turret) {
    host.append(group('Gun', kind, html(`<span class="faint small">One of the game's own turrets, with its model, rounds and aiming, on a row of its own in the loadout screen. It follows the target you lock, hangs under the body or stands on its back, and ${sideGun(g.turret) ? 'fires out of the side it is on' : 'turns within the arc it has in the game'}. The builder shows only a stand-in.</span>`)));
    host.append(group('Placement', vec3('Position', g.position, (v, f) => set(it => { it.position = v; }, f)),
      vec3('Points towards', g.direction || [0, 0, 1], (v, f) => set(it => { it.direction = v; }, f), { unit: '', step: 0.05 })));
    return;
  }
  const listId = fid();
  cal.querySelector('input').setAttribute('list', listId);
  cal.append(html(`<datalist id="${listId}">${[7.62, 12.7, 20, 23, 25, 27, 30].map(c => `<option value="${c}">`).join('')}</datalist>`));
  host.append(group('Gun', kind, row2(cal, num('Rate of fire', g.rounds_per_minute, (v, f) => set(it => { it.rounds_per_minute = v; }, f), { unit: 'rpm', step: 100, min: 100, digits: 0 })),
    check('Hide the barrel from the cockpit', g.hide_barrel, v => set(it => { it.hide_barrel = v || undefined; }, true), '(a nose gun then doesn\'t block the view; it still shows from outside and fires)'),
    html(`<span class="faint small">In the game the stock plane's gun fires from here, as the game's gun nearest this calibre (its rounds and sound, with the same weight of ammunition), at this rate of fire (within a quarter and four times that gun's).</span>`)));
  host.append(group('Placement', vec3('Position', g.position, (v, f) => set(it => { it.position = v; }, f)),
    vec3('Points towards', g.direction || [0, 0, 1], (v, f) => set(it => { it.direction = v; }, f), { unit: '', step: 0.05 })));
}

// ---------------------------------------------------------------- cockpit, instruments and lights

/** Three angles (degrees) for a [x, y, z, w] rotation, Unity's order like the other rotations here. */
function facingField(item, set, hint = '') {
  const q = item.rotation && item.rotation.length >= 4 ? item.rotation.map(Number) : [0, 0, 0, 1];
  const l = Math.hypot(...q) || 1;
  // Normalised first, so a rounded [-0.7071, 0, 0, 0.7071] reads as -90 and not -89.6.
  const e = quatToEuler(q.map(v => v / l)).map(v => Math.round(v * 10) / 10);
  return vec3('Facing', e, (v, f) => set(it => { it.rotation = eulerToQuat(v).map(x => Math.round(x * 1e6) / 1e6); }, f),
    { unit: '°', step: 1, digits: 1, names: ['Tilt (x)', 'Turn (y)', 'Roll (z)'], hint });
}

/** The fitted canopy's size; it is fitted again when a number is set. Nothing before there is one. */
function canopySize(ctx, c, set) {
  if (!(ctx.spec.shapes || []).some(x => x.id === 'canopy')) return [];
  const usual = { ahead_m: 1.12, behind_m: 1.4, width_m: 0.76, above_m: 0.24, bows: 2 }, now = { ...usual, ...c.canopy };
  const put = (k, v, fin) => { if (!fin) return; set(it => { it.canopy = { ...usual, ...it.canopy, [k]: v }; }, true); ctx.actions.fitCanopy?.(); };
  const field = (label, k, min, max, title) => num(label, now[k], (v, fin) => put(k, v, fin), { unit: 'm', step: 0.05, min, max, digits: 2, title });
  return [row2(field('Ahead of the eye', 'ahead_m', 0.6, 3), field('Behind the eye', 'behind_m', 0.6, 5)),
    row2(field('Width', 'width_m', 0.4, 2, 'At most as wide as the top of the body'), field('Above the eye', 'above_m', 0.12, 0.8)),
    check('Broad frame, with grips and mirrors', now.frame_m > 0, v => put('frame_m', v ? 0.055 : undefined, true)),
    now.frame_m > 0 && +now.bows > 0 ? num('Bow width', now.bow_m || Math.round(now.frame_m * 550) / 1000, (v, fin) => put('bow_m', v, fin), { unit: 'm', step: 0.005, min: 0.015, max: 0.12, digits: 3, title: 'The posts the pilot looks past: slimmer lets them see more' }) : null,
    now.frame_m > 0 && +now.bows > 0 ? num('Mirrors', now.mirror_m ?? 0.16, (v, fin) => put('mirror_m', v, fin), { unit: 'm', step: 0.01, min: 0, max: 0.24, digits: 2, title: 'How wide the middle mirror on the bow ahead of the pilot is, the two beside it in proportion. 0: none' }) : null,
    num('Solid end behind the glass', now.tail_m || 0, (v, fin) => put('tail_m', v > 0.05 ? v : undefined, fin), { unit: 'm', step: 0.05, min: 0, max: 3, digits: 2, title: 'The glass ends at a frame this far ahead of the tail, and a painted fairing runs on. 0: glass to the very end' }),
    select('Bows in the glass', String(c.rear_seat ? now.bows : Math.min(2, now.bows)), c.rear_seat ? [['3', 'Three'], ['2', 'Two'], ['1', 'One, between the seats'], ['0', 'None (one piece of glass)']] : [['2', 'Two'], ['1', 'One, behind the seat'], ['0', 'None (one piece of glass)']], v => put('bows', +v, true))].filter(Boolean);
}

function cockpitFields(host, ctx, c, set) {
  const eye = eyeOf(c);
  const R = v => Math.round(v * 1e4) / 1e4;
  host.append(group('Seat', vec3('Where the pilot sits', c.position, (v, f) => set(it => {
    // A set eye moves with the seat.
    const old = it.position || [0, 0, 0];
    if (Array.isArray(it.eye)) it.eye = it.eye.map((e, i) => R(e + v[i] - old[i]));
    it.position = v;
  }, f))));
  host.append(group('Pilot\'s eye',
    vec3('Eye', eye, (v, f) => set(it => { it.eye = v; }, f), { hint: Array.isArray(c.eye) ? '' : 'Now 0.7 m above the seat (the default); it follows the seat until you move it.' }),
    btnRow(button('Reset eye', 'refresh', () => set(it => { it.eye = null; }, true), { title: 'Put the eye back 0.7 m above the seat' }),
      button('Cockpit view', 'cockpit', () => ctx.run('viewCockpit'), { title: 'Look forward from the eye', keys: 'Numpad 0' })),
    check('Show the picture from the eye while working on the cockpit', ctx.actions.eyePicture?.() !== false, v => ctx.actions.eyePicture?.(v)),
    check('Fly from this cockpit in the game', c.own_view !== false, v => set(it => { it.own_view = v; }, true), '(untick to keep the stock plane\'s cockpit view)'),
    check('Open the body under the canopy', c.open === true, v => set(it => { it.open = v || undefined; }, true), '(cuts the skin away round the seat and builds a cockpit tub with frames and a sill in the hole)')));
  const two = { behind_m: 1.4, up_m: 0.2, ...c.rear_seat }, seat = (k, v, f) => { if (f) ctx.actions.rearSeat?.({ ...two, [k]: v }); };
  host.append(group('Second seat',
    check('A seat behind the pilot', !!c.rear_seat, v => ctx.actions.rearSeat?.(v ? two : null), '(for an instructor: a longer opening and canopy, and a panel, seat and stick of its own)'),
    c.rear_seat ? row2(num('Behind the pilot', two.behind_m, (v, f) => seat('behind_m', v, f), { unit: 'm', step: 0.05, min: 1.35, max: 2.4, digits: 2 }),
      num('Higher by', two.up_m, (v, f) => seat('up_m', v, f), { unit: 'm', step: 0.05, min: 0, max: 0.5, digits: 2, title: 'So the one behind sees over the one in front' })) : null));
  host.append(live(ctx, a => {
    const s = a?.flight?.sight;
    if (!s) return null;
    const no = s.instruments.filter(x => !x.seen), all = s.instruments.length;
    const line = (ok, text) => html(`<div class="sight ${ok ? '' : 'bad'}">${icon(ok ? 'check' : 'warn')}<span>${text}</span></div>`);
    const g = group('What the pilot sees');
    if (all) g.append(line(!no.length, no.length ? `${no.length} of ${all} instruments can't be seen: ${no.slice(0, 5).map(x => `${esc(x.name)} (${esc(x.why)})`).join(', ')}${no.length > 5 ? ' and more' : ''}` : `All ${all} instruments`));
    if (ctx.spec.cockpit?.hud !== 'none') g.append(line(s.hud_clear >= 0.6, s.hud_clear >= 0.6 ? 'The head-up display is clear' : `${esc(s.hud_behind || 'Something')} stands in front of the head-up display`));
    if (s.over_nose_deg !== null && s.over_nose_deg !== undefined) g.append(line(s.over_nose_deg >= 8, `${fmt(s.over_nose_deg, 0)}° down over the nose${s.over_nose_deg >= 8 ? '' : ' (little: you won\'t see the runway when you land)'}`));
    if (s.sill_m !== null && s.sill_m !== undefined) {
      const high = s.sill_m > 0.42;
      g.append(line(!high, `The body's edge is ${fmt(s.sill_m * 100, 0)} cm below the eye${high ? ' (in a real fighter about 33: the pilot sits too high)' : ''}`));
      g.append(btnRow(button('Seat the pilot', 'cockpit', () => ctx.actions.seatPilot?.(), { title: 'Moves the pilot up or down until the body\'s edge is at the shoulder, as in a real fighter. The panel and the canopy follow.' })));
    }
    if (s.headroom_m !== null && s.headroom_m !== undefined) g.append(line(s.headroom_m >= 0.12, `${fmt(s.headroom_m * 100, 0)} cm from the eye to the canopy${s.headroom_m >= 0.12 ? '' : ' (a helmet needs about 12)'}`));
    return g;
  }));
  host.append(group('Cockpit kits',
    btnRow(button('Analog jet', 'cockpit', () => ctx.actions.cockpitKit?.('analog-jet')), button('Glass cockpit', 'cockpit', () => ctx.actions.cockpitKit?.('glass'), { title: 'Three screens with pages and a side stick. In a wide cabin with the pilot 0.3 m or more to one side, a second pilot beside them gets the same' }), button('Strike fighter', 'cockpit', () => ctx.actions.cockpitKit?.('strike'), { title: 'Square screens with keys all round, a keypad under the head-up display, a map between the knees, a side stick' }), button('Helicopter', 'cockpit', () => ctx.actions.cockpitKit?.('helicopter'))),
    html(`<span class="faint small">Puts a complete panel around the pilot's eye: consoles, dials or screens with pages (radar, targeting camera, flight, engine, fuel, weapons, threats), warning lights, stick, throttle and gear lever. It replaces the kit put in before; your own parts stay.</span>`)));
  const st = c.stock, stock = (fn, final = true) => set(it => { it.stock = { ...it.stock }; fn(it.stock); }, final);
  host.append(group('A stock plane\'s cockpit',
    select('Bring over the cockpit of', st?.plane || '', [['', 'None'], ...Object.entries(STOCK_COCKPITS), ...(st?.plane && !STOCK_COCKPITS[st.plane] ? [[st.plane, donorLabel(st.plane)]] : [])], v => ctx.actions.stockCockpit?.(v)),
    st?.plane ? check('Its panel, screen, seat, stick and lights', st.interior !== false, v => stock(s => { s.interior = v ? undefined : false; })) : null,
    st?.plane ? check('Its head-up display\'s dials', st.dials !== false, v => stock(s => { s.dials = v ? undefined : false; })) : null,
    st?.plane && st.interior !== false ? num('Size', st.scale ?? 1, (v, f) => stock(s => { s.scale = v === 1 ? undefined : v; }, f), { unit: '×', step: 0.05, min: 0.5, max: 1.6, digits: 2, title: 'It grows and shrinks about the pilot\'s eye, so from the seat it looks the same' }) : null,
    st?.plane && st.interior !== false ? vec3('Moved by', st.shift || [0, 0, 0], (v, f) => stock(s => { s.shift = v.some(x => x) ? v.map(x => Math.max(-1, Math.min(1, x))) : undefined; }, f), { step: 0.01, names: ['Right', 'Up', 'Ahead'] }) : null,
    st?.plane && st.interior !== false ? live(ctx, a => {
      const o = a?.flight?.stock_cockpit;
      if (!o) return null;
      const good = o.out_m <= 0.03 && !o.panel_in_the_open;
      const box = html(`<div><div class="sight ${good ? '' : 'bad'}">${icon(good ? 'check' : 'warn')}<span>${good ? 'It fits inside the body' : o.out_m > 0.03 ? `Its sides come ${fmt(o.out_m * 100, 0)} cm out of the body` : 'Its panel stands in the open, with no glass over it'}</span></div></div>`);
      if (o.fit_scale) box.append(btnRow(button(`Make it fit (${fmt(o.fit_scale, 2)}×)`, 'cockpit', () => ctx.actions.stockCockpitToFit?.(o.fit_scale, false), { title: 'Smaller about the pilot\'s eye: from the seat it looks the same' })));
      return box;
    }) : null,
    html(`<span class="faint small">${st?.plane ? `In the game you sit in the ${esc(donorName(st.plane))}'s cockpit inside your own plane, with its screen, stick and lights working. The mod takes it from your own game, so here you only see its outline: sills, panel, screens and stick.`
      : 'Puts a stock plane\'s whole working cockpit into this one: panel, screen, stick, throttle, warning lights and its head-up display\'s dials.'}</span>`)));
  host.append(group('Canopy',
    btnRow(button('Fit a canopy', 'cockpit', () => ctx.actions.fitCanopy?.(), { title: 'Glass with a frame, made to fit the body under the pilot' })),
    ...canopySize(ctx, c, set),
    (ctx.spec.shapes || []).some(x => x.id === 'canopy') ? check('It opens on the ground', ctx.spec.shapes.some(x => x.id === 'canopy' && x.motion), v => ctx.actions.canopyOpens?.(v), '(open when you spawn, then it shuts, as on the game\'s own planes)') : null,
    html(`<span class="faint small">Puts a teardrop of glass on the body over the pilot, its edge following the skin, with a frame and bows. Press it again after changing the body or moving the seat.</span>`)));
  host.append(group('Head-up and helmet displays',
    select('Head-up display', c.hud === 'none' ? 'none' : 'game', [['game', "The game's HUD (default)"], ['none', 'None (older planes, helicopters)']], v => set(it => { it.hud = v === 'none' ? 'none' : undefined; }, true)),
    check('Helmet display (HMD)', c.hmd !== false, v => set(it => { it.hmd = v ? undefined : false; }, true), "(the game's helmet symbols when you look around)"),
    html(`<span class="faint small">The game draws its HUD and helmet symbols over the view; these choose whether this plane shows them. A head-up display instrument (Add, Instrument) puts the combiner glass where you want it.</span>`)));
  host.append(html(`<p class="muted small">In the game the view sits at the eye and you see this plane's own interior, instruments and canopy. Tick <strong>Interior piece</strong> on seats, panels and sticks so they show from the cockpit without adding drag. Add instruments and lights with <kbd>Shift</kbd>+<kbd>A</kbd>; a glass shape makes a canopy.</p>`));
}

// The readout picked in the layout editor, kept while the panel redraws.
let openReadout = { id: null, at: -1 };
const copyOf = list => list.map(r => ({ ...r }));
/** An empty page of the player's own starts from the first layout, so there is something to change. */
function firstLayout(it) { if (!it.readouts?.length) it.readouts = copyOf(LAYOUTS[it.kind][0][2]); }

/** The editor for a screen's own page or a head-up display's glass: a picture of it to drag things about on, and what is picked. */
function layoutFields(ctx, n, set) {
  const hud = n.kind === 'hud', list = readoutsOf(n), sight = hud ? sightOnGlass(n, eyeOf(ctx.spec.cockpit)) : null;
  if (openReadout.id !== n.id) openReadout = { id: n.id, at: -1 };
  if (openReadout.at >= list.length) openReadout.at = -1;
  const save = (final = true, opts) => set(it => { it.readouts = list.length ? copyOf(list) : undefined; }, final, opts);
  const box = html('<div class="insp-sub layout-edit"></div>');
  const board = html(`<div class="board ${hud ? 'glass' : ''}" role="group" aria-label="${hud ? 'The glass, as the pilot sees it' : 'The screen, as the pilot sees it'}"></div>`);
  const canvas = document.createElement('canvas'), high = hud ? 0.8 : screenHigh(n);
  canvas.width = 640; canvas.height = Math.round(640 * high);
  board.style.aspectRatio = `1 / ${high}`;
  const draw = () => { const g = canvas.getContext('2d'); g.clearRect(0, 0, canvas.width, canvas.height); drawReadouts(g, canvas.width, canvas.height, list, sight); };
  const grips = list.map((r, i) => {
    if (isSymbol(r.reads)) return null;
    const grip = html(`<button type="button" class="grip ${i === openReadout.at ? 'on' : ''}" title="${esc(readoutLabel(r.reads))}: drag it, or use the arrow keys" aria-label="${esc(readoutLabel(r.reads))}"></button>`);
    grip.place = () => {
      const [wide, tall] = spanOf(r, high);
      Object.assign(grip.style, { left: `${(r.x + 1) * 50}%`, top: `${(1 - r.y) * 50}%`, width: `${wide * 100 + 3}%`, height: `${tall * 110}%` });
    };
    grip.place();
    const to = (x, y, fine) => {
      const step = fine ? 0.01 : 0.05, snap = v => Math.round(Math.max(-1, Math.min(1, v)) / step) * step;
      r.x = Math.round(snap(x) * 100) / 100; r.y = Math.round(snap(y) * 100) / 100;
      grip.place(); draw();
    };
    grip.addEventListener('pointerdown', e => {
      if (e.button !== 0) return;
      e.preventDefault(); grip.focus(); grip.setPointerCapture(e.pointerId);
      const b = board.getBoundingClientRect(), from = [e.clientX, e.clientY, r.x, r.y];
      let moved = false;
      const mv = ev => {
        if (!moved && Math.hypot(ev.clientX - from[0], ev.clientY - from[1]) < 3) return;
        moved = true;
        to(from[2] + (ev.clientX - from[0]) / b.width * 2, from[3] - (ev.clientY - from[1]) / b.height * 2, ev.shiftKey);
      };
      const up = () => {
        grip.removeEventListener('pointermove', mv); grip.removeEventListener('pointerup', up); grip.removeEventListener('pointercancel', up);
        openReadout.at = i;
        if (moved) save(); else pick(i);
      };
      grip.addEventListener('pointermove', mv); grip.addEventListener('pointerup', up); grip.addEventListener('pointercancel', up);
    });
    grip.addEventListener('keydown', e => {
      const d = { ArrowLeft: [-1, 0], ArrowRight: [1, 0], ArrowUp: [0, 1], ArrowDown: [0, -1] }[e.key];
      const step = e.shiftKey ? 0.01 : 0.05;
      if (d) { to(r.x + d[0] * step, r.y + d[1] * step, e.shiftKey); openReadout.at = i; save(true, { inspector: false }); }
      else if (e.key === 'Enter' || e.key === ' ') pick(i);
      else if (e.key === 'Delete' || e.key === 'Backspace' || e.key === 'x') { list.splice(i, 1); openReadout.at = -1; save(); }
      else return;
      e.preventDefault(); e.stopPropagation();
    });
    board.append(grip);
    return grip;
  });
  const picked = html('<div class="insp-sub"></div>');
  function pick(i) {
    openReadout.at = i;
    grips.forEach((x, k) => x?.classList.toggle('on', k === i));
    picked.replaceChildren();
    const r = list[i];
    if (!r) return;
    picked.append(select('Shows', r.reads, readingsFor(n.kind), v => { r.reads = v; if (!canBar(v)) r.bar = false; save(); }));
    picked.append(slider(isSymbol(r.reads) ? 'Its size' : 'Letter size', (r.size - SMALLEST) / (BIGGEST - SMALLEST), (v, f) => {
      r.size = Math.round((SMALLEST + v * (BIGGEST - SMALLEST)) * 1000) / 1000;
      grips[i]?.place(); draw(); save(f, { inspector: false });
    }));
    if (canBar(r.reads)) picked.append(check('As a bar', r.bar, v => { r.bar = v; save(); }));
    if (isNumber(r.reads)) picked.append(check('Without its name', r.bare, v => { r.bare = v; save(); }));
    if (isSymbol(r.reads)) picked.append(html('<span class="faint small">It places itself: in the game it lies over the world outside, where the pilot looks through the glass.</span>'));
    picked.append(btnRow(button('Take it off', 'trash', () => { list.splice(i, 1); openReadout.at = -1; save(); })));
  }
  // Drawn before it joins the board: a canvas inside a template's elements takes no font until they are on the page.
  draw(); board.prepend(canvas); pick(openReadout.at);
  const left = readingsFor(n.kind).filter(([k]) => !isSymbol(k) || !list.some(r => r.reads === k));
  const add = select('Add', '', [['', list.length >= MAX_READOUTS ? 'Full' : 'Choose what to add…'], ...left], v => {
    if (!v || list.length >= MAX_READOUTS) return;
    // The first free place, from the top down.
    const free = [0.85, 0.6, 0.35, 0.1, -0.15, -0.4, -0.65, -0.9].flatMap(y => [0, -0.6, 0.6].map(x => [x, y]))
      .find(([x, y]) => !list.some(r => !isSymbol(r.reads) && Math.abs(r.x - x) < 0.45 && Math.abs(r.y - y) < 0.2)) || [0, 0];
    list.push({ reads: v, x: free[0], y: free[1], size: USUAL_SIZE, bar: false, bare: false });
    openReadout.at = list.length - 1; save();
  });
  const symbols = html('<div class="btn-row"></div>');
  list.forEach((r, i) => { if (isSymbol(r.reads)) symbols.append(button(readoutLabel(r.reads).split(':')[0], '', () => pick(i))); });
  box.append(board);
  if (symbols.children.length) box.append(symbols);
  box.append(picked, add, select('Start from', '', [['', 'A ready layout…'], ...LAYOUTS[n.kind].map(([k, label]) => [k, label])], v => {
    const l = LAYOUTS[n.kind].find(x => x[0] === v);
    if (l) { list.splice(0, list.length, ...copyOf(l[2])); openReadout.at = -1; save(); }
  }));
  // Straight ahead has to be on the glass, or the cross never shows.
  if (hud && list.some(r => isSymbol(r.reads)) && (!sight || Math.abs(sight[0]) > 0.95 || Math.abs(sight[1]) > 0.95)) {
    box.append(html(`<div class="notice warn">${icon('warn')}<div>${ctx.spec.cockpit ? 'The pilot looks past this glass: straight ahead is not on it, so the gun cross will not show.' : 'Add a cockpit first: the symbols are placed from the pilot\'s eye.'}</div></div>`));
    if (sight) box.append(btnRow(button('Line it up with the eye', 'cockpit', () => set(it => { it.position = linedUp(it, sight); }, true), { title: 'Moves the glass so that straight ahead is a little above its middle' })));
  }
  return box;
}

function instrumentFields(host, ctx, n, set, nameField) {
  const kind = INSTRUMENT_KINDS[n.kind] ? n.kind : 'gauge';
  const dial = kind === 'gauge' || kind === 'compass' || kind === 'attitude';
  host.append(group('', nameField(), select('Kind', kind, Object.entries(INSTRUMENT_KINDS).map(([k, d]) => [k, d.label]), v => set(it => {
    const old = INSTRUMENT_KINDS[it.kind] || INSTRUMENT_KINDS.gauge, next = INSTRUMENT_KINDS[v];
    // A name or size left as it came follows the new kind.
    if (it.name === old.name) it.name = next.name;
    if (Math.abs((+it.size || 0) - old.size) < 1e-9) it.size = next.size;
    it.kind = v;
    if (v === 'gauge' && !it.reads) it.reads = 'airspeed';
    if (v === 'compass') it.reads = 'heading';
  }, true, { outline: true })), mirrorField(n, set, 'instrument')));

  const g = group('What it shows');
  if (kind === 'gauge') {
    g.append(select('Shows', n.reads || 'airspeed', READINGS, v => set(it => { it.reads = v; }, true, { outline: true })));
    g.append(row2(num('Dial starts at', n.min ?? 0, (v, f) => set(it => { it.min = v; }, f), { step: 1, digits: 2 }),
      num('Dial ends at', n.max ?? 1, (v, f) => set(it => { it.max = v; }, f), { step: 1, digits: 2 })));
    g.append(row2(num('Needle at the start', n.min_deg ?? 30, (v, f) => set(it => { it.min_deg = v; }, f), { unit: '°', step: 5, min: -360, max: 720, digits: 0 }),
      num('Needle at the end', n.max_deg ?? 330, (v, f) => set(it => { it.max_deg = v; }, f), { unit: '°', step: 5, min: -360, max: 720, digits: 0 })));
    g.append(html(`<span class="faint small">Needle angles go clockwise from 12 o'clock. Leave the dial at 0 to 1 to use the usual range of what it shows (for airspeed, 0 to 1,000 km/h).</span>`));
  } else if (kind === 'screen') {
    g.append(num('Height for its width', n.aspect ?? 0.75, (v, f) => set(it => { it.aspect = Math.abs(v - 0.75) < 0.001 ? undefined : v; }, f), { step: 0.05, min: 0.2, max: 2, hint: '1 is a square screen, 0.75 the usual one' }));
    g.append(select('Shows', n.reads || '', SCREEN_PAGES, v => set(it => { if (v) it.reads = v; else delete it.reads; it.pages = it.pages?.length > 1 ? [v || it.pages[0], ...it.pages.filter(p => p !== v)].filter(Boolean) : undefined; if (v === 'own') firstLayout(it); }, true, { outline: true })));
    g.append(html(`<span class="faint small">${esc(SCREEN_HELP[n.reads || ''] || INSTRUMENT_HELP.screen)}</span>`));
    if (n.reads) {
      const pages = new Set(n.pages?.length ? n.pages : [n.reads]);
      const more = group('More pages (the screen-page key, ], shows the next one in the game)');
      SCREEN_PAGES.filter(([k]) => k && k !== n.reads).forEach(([k, label]) => more.append(check(label.split(':')[0], pages.has(k), v => set(it => {
        const p = new Set(it.pages?.length ? it.pages : [it.reads]); v ? p.add(k) : p.delete(k);
        const list = [it.reads, ...[...p].filter(x => x !== it.reads)];
        it.pages = list.length > 1 ? list : undefined;
        if (v && k === 'own') firstLayout(it);
      }, true))));
      g.append(more);
      if (pages.has('own')) g.append(layoutFields(ctx, n, set));
    }
  } else if (kind === 'hud') {
    g.append(html(`<span class="faint small">${esc(INSTRUMENT_HELP.hud)} Put on it what you like.</span>`), layoutFields(ctx, n, set));
    if (ctx.spec.cockpit && readoutsOf(n).length) g.append(check("Show the game's own head-up display as well", ctx.spec.cockpit.hud !== 'none',
      v => ctx.change(spec => { spec.cockpit.hud = v ? undefined : 'none'; }, true), '(off: only what is on this glass)'));
  } else if (kind === 'warning') {
    g.append(select('Lights for', n.reads || 'master', WARNING_READS, v => set(it => { it.reads = v; }, true, { outline: true })));
    g.append(html(`<span class="faint small">A lamp that lights in the game when this happens. "Missile coming" follows the game's own missile warning.</span>`));
  } else if (kind === 'lever') {
    g.append(select('Moves with', n.reads || '', LEVER_MOTIONS, v => set(it => {
      if (v) it.reads = v; else delete it.reads;
      // A switch is as long as a finger's tip, and says what it is until it gets its own name.
      if (SWITCHES.includes(v) && (+it.size || 0) > 0.06) it.size = 0.03;
      if (v && (!it.name || it.name === 'Lever' || LEVER_NAMES.includes(it.name))) it.name = LEVER_NAMES[LEVER_MOTIONS.findIndex(m => m[0] === v)];
    }, true, { outline: true })));
    g.append(html(`<span class="faint small">${esc(INSTRUMENT_HELP.lever)}</span>`));
    if (n.reads === 'gear' || SWITCHES.includes(n.reads)) g.append(html(`<span class="faint small">The pilot can work it. Flying here: a click on it in the cockpit view. In the game: look at it, or put the pointer on it, and press [ (you can change the key in the mod's settings).</span>`));
    if (ctx.spec.cockpit && missing(ctx.spec).length) g.append(button('Add the missing switches', 'plus', () => ctx.change(spec => { addSwitches(spec, n, ctx.actions.surface); }, true, { outline: true }),
      { title: 'Engines, radar, lights, flight assist and guns: set on the panel or console round this lever' }));
  } else g.append(html(`<span class="faint small">${esc(INSTRUMENT_HELP[kind] || '')}</span>`));
  g.append(html(`<span class="faint small">OpenPlane draws this instrument in the game and moves it as you fly.</span>`));
  host.append(g);

  const eye = eyeOf(ctx.spec.cockpit);
  const face = kind !== 'lever' ? button('Face the pilot', 'cockpit', () => set(it => {
    // Straight ahead of the eye this is -90, 0, 0.
    const p = (it.position || [0, 0, 0]).map(Number);
    const q = faceAlong([eye[0] - p[0], eye[1] - p[1], eye[2] - p[2]]);
    if (q) it.rotation = q;
  }, true), { title: ctx.spec.cockpit ? 'Turn the face towards the pilot\'s eye' : 'Add a cockpit first' }) : null;
  if (face && !ctx.spec.cockpit) face.disabled = true;
  const size = k => set(it => { it.size = Math.round(Math.max(0.01, Math.min(2, (+it.size || 0.08) * k)) * 1e4) / 1e4; }, true);
  host.append(live(ctx, a => {
    const s = a?.flight?.sight?.instruments?.find(x => x.id === n.id);
    return s && !s.seen ? html(`<div class="notice warn">${icon('warn')}<div>The pilot can't see it: ${esc(s.why)}.</div></div>`) : null;
  }));
  host.append(group('Placement',
    btnRow(button('Put it on the panel', 'cockpit', () => ctx.actions.placeInstrument?.(), { title: 'It follows the mouse over the panel, turned the way the panel faces; click to leave it there' }),
      button('Smaller', '', () => size(1 / 1.15)), button('Bigger', '', () => size(1.15))),
    vec3('Position', n.position, (v, f) => set(it => { it.position = v; }, f)),
    facingField(n, set, kind === 'lever' ? '0, 0, 0 points straight up. R turns it in the view.' : '−90, 0, 0 faces back along the plane, at the pilot. R turns it in the view.'),
    num(dial ? 'Face size' : kind === 'lever' ? 'Length' : 'Width', n.size ?? 0.08, (v, f) => set(it => { it.size = v; }, f), { unit: 'm', step: 0.005, min: 0.01, max: 2, digits: 3, title: dial ? 'Diameter of the face' : '' }),
    btnRow(face, button('Cockpit view', 'cockpit', () => ctx.run('viewCockpit'), { title: 'Look at it from the pilot\'s eye', keys: 'Numpad 0' }))));
}

const LIGHT_OPTIONS = [['nav', 'Navigation light (steady)'], ['strobe', 'Strobe (quick flashes)'], ['beacon', 'Beacon (slow blink)'], ['landing', 'Landing light (bright)'], ['strip', 'Light strip']];

function lightFields(host, ctx, l, set, nameField) {
  const kind = LIGHT_KINDS[l.kind] ? l.kind : 'nav';
  host.append(group('', nameField(), select('Kind', kind, LIGHT_OPTIONS, v => set(it => {
    const old = LIGHT_KINDS[it.kind] || LIGHT_KINDS.nav;
    if (it.name === old.name) it.name = LIGHT_KINDS[v].name;
    // A strip is a bar a little over half a metre long; a lamp is about 10 cm across.
    if (v === 'strip' && (+it.size || 0) < 0.2) it.size = 0.6;
    if (v !== 'strip' && (+it.size || 0) > 0.4) it.size = 0.1;
    it.kind = v;
  }, true, { outline: true })),
  check('Mirror on the other side', l.mirror, v => set(it => { it.mirror = v; }, true, { outline: true }), kind === 'nav' ? '(a matching left light; green and red swap)' : '(a matching left light)')));
  const presets = html('<div class="preset-row" role="group" aria-label="Colour presets"></div>');
  [['Green', LIGHT_COLORS.green], ['Red', LIGHT_COLORS.red], ['White', LIGHT_COLORS.white]]
    .forEach(([t, c]) => presets.append(button(t, '', () => set(it => { it.color = [...c]; }, true), { title: `Make it ${t.toLowerCase()}` })));
  host.append(group('Light',
    row2(colorField('Colour', l.color || [1, 1, 1, 1], (c, f) => set(it => { it.color = [...c, (it.color || [])[3] ?? 1]; }, f, { inspector: false })),
      num(kind === 'strip' ? 'Length' : 'Lamp size', l.size ?? 0.1, (v, f) => set(it => { it.size = v; }, f), { unit: 'm', step: 0.01, min: 0.01, max: 5, digits: 3 })),
    presets, html(`<span class="faint small">${esc(LIGHT_HELP[kind])} It glows in the game.</span>`)));
  host.append(group('Placement', vec3('Position', l.position, (v, f) => set(it => { it.position = v; }, f)),
    kind === 'strip' || kind === 'landing' ? facingField(l, set, kind === 'strip' ? 'A strip runs along its own x; R turns it in the view.' : 'R turns it in the view.') : null));
}

// ---------------------------------------------------------------- reference images

function referenceFields(host, ctx, r, set, nameField) {
  host.append(group('', nameField(), html(`<img src="/api/references/${encodeURIComponent(r.image)}" alt="" style="width:100%;max-height:120px;object-fit:contain;background:var(--viewport-bg);border:1px solid var(--line);border-radius:3px">`)));
  host.append(group('Placement',
    select('Seen from', r.view || 'top', [['top', 'Top'], ['side', 'Side (from the right)'], ['front', 'Front']], v => set(it => { it.view = v; }, true, { outline: true })),
    row2(num(r.view === 'side' ? 'Along (z)' : 'Across (x)', (r.center || [0, 0])[0], (v, f) => set(it => { it.center = [v, (it.center || [0, 0])[1]]; }, f), { unit: 'm', step: 0.05 }),
      num(r.view === 'top' ? 'Along (z)' : 'Up (y)', (r.center || [0, 0])[1], (v, f) => set(it => { it.center = [(it.center || [0, 0])[0], v]; }, f), { unit: 'm', step: 0.05 })),
    row2(num('Width', r.width_m, (v, f) => set(it => { it.width_m = v; }, f), { unit: 'm', step: 0.1, min: 0.1, max: 500 }),
      num('Rotation', r.rotation_deg || 0, (v, f) => set(it => { it.rotation_deg = v; }, f), { unit: '°', step: 0.5, digits: 1 }))));
  const op = html(`<label class="slider-field"><span>Opacity</span><span class="mono">${Math.round((r.opacity ?? 0.5) * 100)}%</span><input type="range" min="5" max="100" value="${Math.round((r.opacity ?? 0.5) * 100)}"></label>`);
  const rng = op.querySelector('input');
  rng.addEventListener('input', () => { op.querySelector('.mono').textContent = `${rng.value}%`; set(it => { it.opacity = rng.value / 100; }, false, { inspector: false }); });
  rng.addEventListener('change', () => set(it => { it.opacity = rng.value / 100; }, true, { inspector: false }));
  host.append(group('Show', op, check('Visible', r.visible !== false, v => set(it => { it.visible = v; }, true, { outline: true })),
    check('Locked', r.locked, v => set(it => { it.locked = v; }, true, { outline: true }), '(can\'t be picked in the view)')));
  host.append(group('Scale from a known length', button('Set scale…', 'measure', () => ctx.actions.calibrate(), { primary: true }),
    html(`<span class="faint small">Click two points on the picture a known distance apart (say, the wingtips), then type that distance. The picture shows when you look straight from its side: Top, Side (Right) or Front.</span>`)));
  host.append(note('Reference pictures are saved with your plane, but left out when you share it unless you tick "Include reference images".'));
}
