// Join, cut away and overlap for the parts of a plane: turns shapes and bodies into solids where they stand (with their twins on the
// other side), combines them (solidcut.js) and makes one shape of the result, with the place, material and movement of the active part.
import { shapeFaces, shapeTransform, eulerToQuat, quatRotate, quatConj, catmullClark, loft, isSelfMirrored } from './geometry.js';
import { getItem, itemName, parseKey, newId } from './parts.js';
import { combine, meshOf, volumeOf } from './solidcut.js';

export const COMBINE = {
  join: { label: 'Join into one', hint: 'One closed skin round all of them; what is inside goes', done: 'joined' },
  cut: { label: 'Cut away', hint: 'Takes the other parts away from the active one (the last you clicked)', done: 'cut' },
  overlap: { label: 'Keep the overlap', hint: 'Only what all of them share stays', done: 'cut down to what they share' },
};

/** Parts that can be combined: free shapes and bodies made of rings. */
export function canCombine(spec, key) {
  const { kind } = parseKey(key), it = getItem(spec, key); if (!it) return false;
  return kind === 'shape' ? (it.faces || []).length > 0 && !it.covers : kind === 'fuselage' && it.kind !== 'mesh' && (it.rings || []).length > 1;
}

const mirrored = faces => faces.map(f => ({ ...f, p: [f.p[0], ...f.p.slice(1).reverse()].map(q => [-q[0], ...q.slice(1)]) }));

/** A part as a solid in the plane's own space. Slots are { id, glass }: the palette material each face has. twin: with its copy on the other side. */
function solidOf(spec, key) {
  const { kind } = parseKey(key), it = getItem(spec, key); let faces;
  if (kind === 'fuselage') {
    const l = loft(it), v = [], slot = { id: it.material_id || null, glass: false }; for (let i = 0; i < l.positions.length; i += 3) v.push([l.positions[i], l.positions[i + 1], l.positions[i + 2]]);
    faces = []; const flat = [];
    for (let i = 0; i < l.indices.length; i += 3) flat.push([l.indices[i], l.indices[i + 1], l.indices[i + 2]]);
    // Two triangles of the loft that share a side are one face with four corners again, as far as the skin goes.
    for (let i = 0; i < flat.length; i++) { const a = flat[i], b = flat[i + 1]; if (b && a[0] === b[0] && a[2] === b[1] && (i + 2) * 3 <= (l.skin || 0)) { faces.push({ p: [a[0], a[1], a[2], b[2]].map(k => v[k]), slot }); i++; } else faces.push({ p: a.map(k => v[k]), slot }); }
  } else {
    let v = (it.vertices || []).map(p => p.map(Number)), f = shapeFaces(it), slots = it.face_materials?.length === f.length && it.material_ids?.length && !it.material_id ? [...it.face_materials] : null, uvs = it.face_uvs?.length === f.length && !it.subdivision ? it.face_uvs : null;
    for (let i = Math.max(0, Math.min(3, Math.round(+it.subdivision || 0))); i > 0; i--) { if (slots) slots = f.flatMap((c, k) => new Array(c.length).fill(slots[k])); ({ vertices: v, faces: f } = catmullClark(v, f)); }
    const T = shapeTransform(it), sc = it.scale || [1, 1, 1], over = sc[0] * sc[1] * sc[2] < 0, plain = { id: it.material_id || null, glass: it.material === 'glass' }, of = slots ? it.material_ids.map(id => ({ id, glass: plain.glass })) : null; v = v.map(T.toPlane);
    faces = f.map((c, k) => { const uv = uvs?.[k], p = c.map((i, e) => (uvs ? [...v[i], uv ? uv[e * 2] : 0, uv ? uv[e * 2 + 1] : 0] : v[i])); return { p: over ? [p[0], ...p.slice(1).reverse()] : p, slot: of ? of[slots[k]] || plain : plain, uv: !!uv }; });
  }
  const m = meshOf({ faces }), out = volumeOf(m.vertices, m.faces) < 0; if (out) faces = faces.map(f => ({ ...f, p: [f.p[0], ...f.p.slice(1).reverse()] }));
  const lone = !it.mirror || isSelfMirrored(Float32Array.from(m.vertices.flat()));
  return { faces, open: m.open, twin: !lone };
}

const samePlace = (a, b) => a.id === b.id && a.glass === b.glass;

/**
 * @returns {{ shape, notes: string[], seam: number[][] }} the new part; throws a plain-words Error when it can't be done.
 */
export function combineParts(spec, op, activeKey, others) {
  const keys = [activeKey, ...others.filter(k => k !== activeKey)], notes = []; if (keys.length < 2) throw new Error('Select two parts or more: the one to keep last.');
  const solids = keys.map(k => { if (!canCombine(spec, k)) throw new Error(`"${itemName(spec, k)}" can't be combined: only shapes and bodies can.`); return solidOf(spec, k); });
  const active = getItem(spec, activeKey), isBody = parseKey(activeKey).kind === 'fuselage', both = !solids.every(s => s.twin);
  solids.forEach((s, i) => { if (s.open) notes.push(`"${itemName(spec, keys[i])}" isn't closed (${s.open} open edges), so look at the result from all sides.`); if (both && s.twin) s.faces = [...s.faces, ...mirrored(s.faces)]; });
  if (op === 'join') for (const k of keys.slice(1)) if (getItem(spec, k).motion) notes.push(`"${itemName(spec, k)}" no longer moves on its own.`);
  let now = { faces: solids[0].faces }, touched = 0;
  for (let i = 1; i < solids.length; i++) {
    const next = { faces: op === 'cut' ? solids[i].faces.map(f => ({ ...f, slot: null, uv: false })) : solids[i].faces }, r = combine(op, now, next); touched += r.touched; now = { faces: r.faces };
  }
  if (op === 'cut' && !touched) throw new Error(now.faces.some(f => f.second) ? 'The other part lies wholly inside the active one, so nobody would ever see the cut. Let it stick out.' : 'Nothing to cut: the other part doesn\'t reach into the active one.');
  const m = meshOf(now); if (!m.faces.length) throw new Error(op === 'cut' ? 'Nothing would be left of the active part.' : 'These parts don\'t overlap, so nothing would be left.');
  // The new walls of a cut get the look of the part they are in.
  const own = solids[0].faces[0].slot, slots = m.from.map(i => now.faces[i].slot || own), kinds = []; for (const s of slots) if (!kinds.some(k => samePlace(k, s))) kinds.push(s);
  if (kinds.some(k => k.glass) && kinds.some(k => !k.glass)) throw new Error('One of these is glass and another is not. Give the glass a glass material from the list first, or leave them apart.');
  const q = isBody ? [0, 0, 0, 1] : eulerToQuat(active.rotation_deg), pos = (active.position || [0, 0, 0]).map(Number), back = p => quatRotate(quatConj(q), [p[0] - pos[0], p[1] - pos[1], p[2] - pos[2]]).map(v => Math.round(v * 1e5) / 1e5 || 0);
  const shape = isBody ? { id: newId('shape'), name: active.name || 'Body', rotation_deg: [0, 0, 0] } : JSON.parse(JSON.stringify(active));
  Object.assign(shape, { position: pos, scale: [1, 1, 1], mirror: solids[0].twin && !both, subdivision: 0, source: 'mesh', vertices: m.vertices.map(back), faces: m.faces, material: kinds[0].glass ? 'glass' : 'skin' });
  for (const k of ['model_ref', 'recipe', 'material_id', 'material_ids', 'face_materials', 'face_uvs', 'paint_area']) delete shape[k];
  if (isBody) { if (active.interior) shape.interior = true; if (active.paint_area) notes.push('Its painted place on the sheet is new: paint over it once.'); }
  if (kinds.length > 1) { shape.material_ids = kinds.map(k => k.id); shape.face_materials = slots.map(s => kinds.findIndex(k => samePlace(k, s))); } else if (kinds[0].id) shape.material_id = kinds[0].id;
  if (m.more.some((x, i) => x && now.faces[m.from[i]].uv)) shape.face_uvs = m.more.map((x, i) => (x && now.faces[m.from[i]].uv ? x.map(v => Math.round(v * 1e5) / 1e5) : null));
  if (!isBody && active.paint_area && op === 'cut') shape.paint_area = active.paint_area;
  if (isBody && (active.open_nose || active.open_tail)) notes.push('Its open ends stay as they are now; the depth can\'t be changed any more.');
  return { shape, notes, seam: m.seam, open: m.open };
}
