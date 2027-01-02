// Models as the look of working parts (Core's MakePart and CoversSpec): which shape belongs to which wing or landing gear leg, how they
// move together, and putting an answer of /api/builder/make-part into the plane. No page here.
import { getItem, keyOf, parseKey, applyToPart, removePart, LISTS } from './parts.js';
import { vec } from './geometry.js';
import { boxOf } from './motion.js';

/** What a shape can become: [kind, label]. */
export const PARTS = [['wing', 'Wing'], ['tail', 'Tail'], ['fin', 'Fin'], ['gear', 'Landing gear leg']];
export const CONTROLS = [['aileron', 'Aileron'], ['flap', 'Flap'], ['elevator', 'Elevator'], ['rudder', 'Rudder'], ['slat', 'Slat'], ['elevon', 'Elevon'], ['flaperon', 'Flaperon'], ['ruddervator', 'Ruddervator'], ['airbrake', 'Airbrake']];

/** Whether some of these names say what they are, so "make its parts work" is worth offering. (Core's MakePart.KindNamed decides.) */
export const soundsLikeParts = names => names.some(n => /wing(?!.?tip|let)|\bfin|stabil|tail.?plane|undercarriage|(main|nose|landing).?(gear|wheel)/i.test(n || ''));

/** The shapes that are the look of the wing or leg with this id. */
export const modelsOf = (spec, id) => (spec?.shapes || []).filter(s => s?.covers && s.covers.part === id);

/** The key of the part a shape is the look of, or null. */
export function partUnder(spec, shape) {
  const id = shape?.covers?.part;
  if (!id) return null;
  return (spec.wings || []).some(w => w.id === id) ? keyOf('wing', id) : (spec.gear || []).some(g => g.id === id) ? keyOf('gear', id) : null;
}

/** The chosen parts with what belongs to them: a wing's models, and a model's wing with its other models. */
export function withModels(spec, keys) {
  const all = new Set(keys);
  for (const k of keys) {
    const { kind, id } = parseKey(k), on = kind === 'shape' ? partUnder(spec, getItem(spec, k)) : kind === 'wing' || kind === 'gear' ? k : null;
    if (!on) continue;
    all.add(on);
    for (const m of modelsOf(spec, parseKey(on).id)) all.add(keyOf('shape', m.id));
  }
  return [...all];
}

const flip = p => [-p[0], p[1], p[2]];
/** The same change on the plane's other side. */
const mirrored = op => ({ ...op, ...(op.d ? { d: flip(op.d) } : {}), ...(op.q ? { q: [op.q[0], -op.q[1], -op.q[2], op.q[3]] } : {}), ...(op.pivot ? { pivot: flip(op.pivot) } : {}) });
/** What is left of a change for something that is one piece across both sides: up, down, forward, back, nose up or down, and its size. */
const centred = op => {
  const made = { ...op, ...(op.d ? { d: [0, op.d[1], op.d[2]] } : {}), ...(op.pivot ? { pivot: [0, op.pivot[1], op.pivot[2]] } : {}) };
  if (op.q) { const l = Math.hypot(op.q[0], op.q[3]) || 1; made.q = [op.q[0] / l, 0, 0, op.q[3] / l]; }
  return made;
};
const ACROSS = 0.05;

/**
 * How a change of several parts goes for each of them: a model on the left of a mirrored wing goes the mirrored way, and with a model
 * that is one piece across both sides everything keeps to the middle. Returns key -> (op -> op), and whether something keeps to the middle.
 */
export function waysToMove(spec, keys) {
  const ways = new Map(), middle = new Set();
  for (const k of keys) {
    const s = parseKey(k).kind === 'shape' ? getItem(spec, k) : null, on = s && partUnder(spec, s);
    if (!on || !getItem(spec, on)?.mirror || s.mirror) continue;
    const { lo, hi } = boxOf(s);
    if (lo[0] < -ACROSS && hi[0] > ACROSS) middle.add(on); else if (lo[0] + hi[0] < 0) ways.set(k, mirrored);
  }
  for (const on of middle) for (const k of keys) if (k === on || (parseKey(k).kind === 'shape' && partUnder(spec, getItem(spec, k)) === on)) { const first = ways.get(k); ways.set(k, first ? op => first(centred(op)) : centred); }
  return { of: k => ways.get(k) || (op => op), middle: middle.size > 0 };
}

/** Moves a part to where its numbers were set, its models with it. */
export function moveWithModels(spec, item, field, to) {
  const d = vec.sub(to, item[field]);
  item[field] = to;
  const keys = modelsOf(spec, item.id).map(m => keyOf('shape', m.id));
  if (!keys.length || !vec.len(d)) return;
  const ways = waysToMove(spec, keys);
  for (const k of keys) applyToPart(spec, k, JSON.parse(JSON.stringify(getItem(spec, k))), ways.of(k)({ type: 'translate', d }), {});
}

/** Puts an answer of /api/builder/make-part into the plane; returns the key of the part to select. */
export function putMade(spec, r) {
  for (const [kind, list] of [['wing', r.wings], ['gear', r.gear], ['fuselage', r.fuselages]])
    for (const it of list || []) {
      const all = (spec[LISTS[kind]] ||= []), at = all.findIndex(x => x.id === it.id);
      if (at >= 0) all[at] = it; else all.push(it);
    }
  for (const c of r.shapes || []) {
    const s = (spec.shapes || []).find(x => x.id === c.id);
    if (!s) continue;
    s.covers = c.covers || undefined;
    if (c.motion) s.motion = c.motion;
  }
  for (const id of r.remove || []) removePart(spec, keyOf('shape', id));
  return r.select;
}

/** Shapes whose wing, leg or control surface is gone are ordinary ones again. */
export function tidyCovers(spec) {
  for (const s of spec.shapes || []) {
    if (!s?.covers) continue;
    const on = partUnder(spec, s);
    if (!on) delete s.covers;
    else if (s.covers.surface && !(getItem(spec, on).surfaces || []).some(x => x.id === s.covers.surface)) s.covers = { part: s.covers.part };
  }
}

/** Copied parts point at each other's copies, not at the ones they were made from. `ids`: old id -> new id. */
export function relink(items, ids) {
  for (const it of items) {
    if (it.covers) { if (ids.has(it.covers.part)) it.covers = { ...it.covers, part: ids.get(it.covers.part) }; else delete it.covers; }
    if (it.motion?.attached_to) it.motion = { ...it.motion, attached_to: ids.get(it.motion.attached_to) };
  }
}

