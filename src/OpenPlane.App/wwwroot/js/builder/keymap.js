// Builder keys: every builder command a key can run, its default (Blender-style) keys, the player's own keys from
// Settings, and turning a key press into the same "Ctrl+Shift+A" text both use. A few keys stay fixed (Esc cancels,
// Ctrl+S saves, number pad 8/2/4/6 orbit, and the keys used while moving, rotating or scaling).
import { api } from '../api.js';

/** Commands a key can run, in the order Settings lists them: id, label, group and default keys. */
export const COMMANDS = [
  ['undo', 'Undo', 'General', ['Ctrl+Z']],
  ['redo', 'Redo', 'General', ['Ctrl+Shift+Z', 'Ctrl+Y']],
  ['help', 'Keyboard and mouse cheat sheet', 'General', ['?', 'F1']],
  ['find', 'Find a tool', 'General', ['F3']],
  ['add', 'Add a part', 'Object', ['Shift+A']],
  ['duplicate', 'Duplicate', 'Object', ['Shift+D']],
  ['delete', 'Delete', 'Object', ['X', 'Delete', 'Backspace']],
  ['hide', 'Hide selected', 'Object', ['H']],
  ['hideOthers', 'Hide the others', 'Object', ['Shift+H']],
  ['unhide', 'Show everything', 'Object', ['Alt+H']],
  ['rename', 'Rename', 'Object', ['F2']],
  ['toggleEdit', 'Object / Edit mode', 'Modes', ['Tab']],
  ['paint', 'Paint mode', 'Modes', ['P']],
  ['tool-select', 'Select tool', 'Tools', ['W']],
  ['grab', 'Move', 'Transform', ['G']],
  ['rotate', 'Rotate', 'Transform', ['R']],
  ['scale', 'Scale', 'Transform', ['S']],
  ['onSkin', 'Put on the skin', 'Transform', ['Shift+G']],
  ['layOn', 'Lay flat on the skin, where it is', 'Transform', ['Alt+G']],
  ['snap', 'Snapping', 'Transform', ['Shift+Tab']],
  ['selectAll', 'Select all', 'Select', ['A']],
  ['selectNone', 'Select none', 'Select', ['Alt+A']],
  ['selectInvert', 'Invert selection', 'Select', ['Ctrl+I']],
  ['boxSelect', 'Box select', 'Select', ['B']],
  ['frameSel', 'Frame selected', 'View', ['F', 'Numpad .']],
  ['frameAll', 'Frame all', 'View', ['Home']],
  ['viewFront', 'Front view', 'View', ['Numpad 1']],
  ['viewBack', 'Back view', 'View', ['Ctrl+Numpad 1']],
  ['viewRight', 'Right view', 'View', ['Numpad 3']],
  ['viewLeft', 'Left view', 'View', ['Ctrl+Numpad 3']],
  ['viewTop', 'Top view', 'View', ['Numpad 7']],
  ['viewBottom', 'Bottom view', 'View', ['Ctrl+Numpad 7']],
  ['viewCockpit', "Cockpit view (from the pilot's eye)", 'View', ['Numpad 0']],
  ['ortho', 'Perspective / orthographic', 'View', ['Numpad 5']],
  ['quad', 'Quad view', 'View', ['Ctrl+Alt+Q']],
  ['xray', 'X-ray', 'View', ['Alt+Z']],
  ['wire', 'Wireframe', 'View', ['Shift+Z']],
  ['measure', 'Measure the selection', 'View', ['Shift+M']],
  ['prop', 'Proportional editing', 'Edit', ['O']],
  ['modeVert', 'Vertex select', 'Edit', ['1']],
  ['modeEdge', 'Edge select (ring select on a fuselage)', 'Edit', ['2']],
  ['modeFace', 'Face select (strips on a wing)', 'Edit', ['3']],
  ['extrude', 'Extrude', 'Edit', ['E']],
  ['inset', 'Inset faces', 'Edit', ['I']],
  ['loopcut', 'Loop cut', 'Edit', ['Ctrl+R']],
  ['merge', 'Merge vertices', 'Edit', ['M']],
  ['recalc', 'Make faces point outwards', 'Edit', ['Shift+N']],
  ['smoothBody', 'Smooth the body', 'Edit', ['Shift+S']],
].map(([id, label, group, keys]) => ({ id, label, group, keys }));

const DEFAULTS = Object.fromEntries(COMMANDS.map(c => [c.id, c.keys]));

/** Keys that always do the same thing, so they can't be given to a command. */
export const FIXED = new Set(['Escape', 'Ctrl+S', 'Numpad 8', 'Numpad 2', 'Numpad 4', 'Numpad 6']);

const MOST_KEYS = 4;
const VALID = /^[\x21-\x7e][\x20-\x7e]{0,39}$/;

/** Only known commands, a few printable keys each, never a fixed key. */
export function cleanKeys(map) {
  const out = {};
  for (const [id, keys] of Object.entries(map || {})) {
    if (!(id in DEFAULTS) || !Array.isArray(keys)) continue;
    out[id] = [...new Set(keys.filter(k => typeof k === 'string' && VALID.test(k) && !FIXED.has(k)))].slice(0, MOST_KEYS);
  }
  return out;
}

let custom = {};

/** Use these keys (command id to keys; a command left out keeps its default keys, an empty list has none). */
export function setCustomKeys(map) { custom = cleanKeys(map); }
export function customKeys() { return structuredClone(custom); }

/** The keys that run a command now. */
export function keysFor(id, map = custom) { return map[id] ?? DEFAULTS[id] ?? []; }

/** The keys as the cheat sheet and tooltips show them ("X / Delete"), or '' when the command has none. */
export function keyLabel(id, map = custom) { return keysFor(id, map).join(' / '); }

/** The first key, for short hints and menus ('' when none). */
export function firstKey(id, map = custom) { return keysFor(id, map)[0] || ''; }

/** The command a key runs, or null. */
export function commandFor(combo, map = custom) {
  if (!combo) return null;
  for (const c of COMMANDS) if (keysFor(c.id, map).includes(combo)) return c.id;
  return null;
}

/** The player's keys from Settings (the defaults if they can't be read). */
export async function loadKeys() {
  try { setCustomKeys((await api.get('/api/settings')).settings.builder_keys); } catch { /* keep what we have */ }
}

/** Saves the player's keys; resolves with them as saved. */
export async function saveKeys(map) {
  const r = await api.put('/api/settings/keys', { keys: cleanKeys(map) });
  setCustomKeys(r.keys);
  return customKeys();
}

/**
 * A map where `combo` runs `id` (and only `id`): the key is taken from any command that had it. `replace` drops the
 * command's other keys. Returns { map, takenFrom } (the command ids that lost the key).
 */
export function withKey(map, id, combo, replace = true) {
  const next = structuredClone(map);
  const takenFrom = [];
  for (const c of COMMANDS) {
    if (c.id === id) continue;
    const ks = keysFor(c.id, next);
    if (ks.includes(combo)) { next[c.id] = ks.filter(k => k !== combo); takenFrom.push(c.id); }
  }
  next[id] = replace ? [combo] : [...new Set([...keysFor(id, next), combo])].slice(0, MOST_KEYS);
  return { map: next, takenFrom };
}

/** A map where `id` has its default keys again (taken back from any command that has one of them now). */
export function withDefault(map, id) {
  let next = structuredClone(map);
  const takenFrom = [];
  delete next[id];
  for (const k of DEFAULTS[id] || []) {
    for (const c of COMMANDS) {
      if (c.id === id) continue;
      const ks = keysFor(c.id, next);
      if (ks.includes(k)) { next[c.id] = ks.filter(x => x !== k); takenFrom.push(c.id); }
    }
  }
  // A command whose own keys are its defaults again needs no entry.
  for (const [cid, ks] of Object.entries(next)) if (JSON.stringify(ks) === JSON.stringify(DEFAULTS[cid])) delete next[cid];
  return { map: next, takenFrom: [...new Set(takenFrom)] };
}

export const labelOf = id => COMMANDS.find(c => c.id === id)?.label || id;

const NUMPAD = { Decimal: '.', Add: '+', Subtract: '-', Multiply: '*', Divide: '/', Enter: 'Enter', Equal: '=', Comma: ',' };

/**
 * A key press as text: modifiers first (Ctrl, Alt, Shift), then the key ("Ctrl+Shift+Z", "Numpad 1", "F2", "?").
 * Null for a modifier on its own. Letters are upper case; a symbol typed with Shift (like ?) doesn't add "Shift".
 */
export function comboOf(e) {
  if (!e || !e.key || ['Control', 'Shift', 'Alt', 'Meta', 'AltGraph', 'CapsLock', 'NumLock', 'Dead', 'Unidentified'].includes(e.key)) return null;
  let key;
  if (e.code && /^Numpad/.test(e.code)) key = 'Numpad ' + (NUMPAD[e.code.slice(6)] ?? e.code.slice(6));
  else if (e.key === ' ') key = 'Space';
  else if (e.key.length === 1) key = e.key.toUpperCase();
  else key = e.key;
  const symbol = e.key.length === 1 && !/[\p{L}\p{N} ]/u.test(e.key);
  const mods = [];
  if (e.ctrlKey || e.metaKey) mods.push('Ctrl');
  if (e.altKey) mods.push('Alt');
  if (e.shiftKey && !symbol && !key.startsWith('Numpad')) mods.push('Shift');
  return [...mods, key].join('+');
}

/** A key in a few characters, for the tool shelf ("⇧A", "^R", "Num 1"). */
export function shortKey(combo) {
  return (combo || '').replace(/^Ctrl\+/, '^').replace('Shift+', '⇧').replace('Numpad ', 'Num ');
}

/** A key's parts for <kbd> boxes: "Ctrl+Shift+Z" to ["Ctrl", "Shift", "Z"] ("Ctrl++" keeps its "+"). */
export function keyParts(combo) { return (combo || '').split(/\+(?=.)/); }
