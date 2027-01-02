// CAD files (STEP, IGES, BREP) made into a .glb here in the page, by Open CASCADE (vendor/occt: LGPL-2.1, its own files, unchanged).
// From there on they come in like any other model.

export const CAD_RX = /\.(step|stp|iges|igs|brep|brp)$/i;
const FAILED = "That CAD file couldn't be read. Export it again as STEP (AP214 or AP242), or as .glb or .stl.";
/** Which of the reader's kinds a file is. */
export const cadKind = name => (/\.(step|stp)$/i.test(name) ? 'step' : /\.(iges|igs)$/i.test(name) ? 'iges' : 'brep');
/** Metres out, and curves as fine as a thousandth of each part's size. */
export const HOW = { linearUnit: 'meter', linearDeflectionType: 'bounding_box_ratio', linearDeflection: 0.001, angularDeflection: 0.35 };

/** The files a CAD file only points to, when its parts lie in files of their own. */
export const pointsTo = text => [...new Set([...text.matchAll(/DOCUMENT_FILE\s*\(\s*'([^']+)'/g)].map(m => m[1]))];

/** A picked CAD file as a .glb of the same name. The reading happens beside the page, which stays usable. */
export async function cadToGlb(file) {
  const bytes = await file.arrayBuffer(), name = file.name.replace(CAD_RX, '');
  const worker = new Worker(new URL('./cad-worker.js', import.meta.url));
  try {
    const glb = await new Promise((done, fail) => {
      worker.onmessage = e => (e.data.glb ? done(e.data.glb) : fail(new Error(e.data.error || FAILED)));
      worker.onerror = e => { e.preventDefault?.(); fail(new Error(FAILED)); };
      worker.postMessage({ kind: cadKind(file.name), bytes, name, how: HOW }, [bytes]);
    });
    return new File([glb], `${name}.glb`, { type: 'model/gltf-binary' });
  } finally { worker.terminate(); }
}

/** What the CAD reader gives, as the bytes of a .glb: its parts with their names, one material for each colour, Z up as CAD programs have it. */
export function toGlb(read, name, { scale = 1, others = [], blackIsNone = false } = {}) {
  if (!read?.success || !read.meshes?.some(m => m.index?.array?.length)) {
    throw new Error(others.length ? `That CAD file has no shapes of its own, only links to other files (${others.slice(0, 3).join(', ')}${others.length > 3 ? '…' : ''}). Bring those in, or export the whole thing as one STEP file.` : FAILED);
  }
  const chunks = [], views = [], accessors = [], materials = [], meshes = [], nodes = [], looks = new Map(); let length = 0;
  const put = (array, type, componentType, target, more = {}) => {
    const bytes = new Uint8Array(array.buffer, array.byteOffset, array.byteLength), pad = (4 - bytes.length % 4) % 4;
    views.push({ buffer: 0, byteOffset: length, byteLength: bytes.length, target }); chunks.push(bytes, new Uint8Array(pad)); length += bytes.length + pad;
    accessors.push({ bufferView: views.length - 1, componentType, count: array.length / (type === 'VEC3' ? 3 : 1), type, ...more });
    return accessors.length - 1;
  };
  const look = color => {
    const c = color && !(blackIsNone && !color.some(v => v > 0)) ? color.map(v => Math.round(v * 1000) / 1000) : null, key = c ? c.join() : '';
    if (!looks.has(key)) {
      looks.set(key, materials.length);
      materials.push({ name: c ? `Colour ${looks.size}` : 'Plain', pbrMetallicRoughness: { baseColorFactor: [...(c || [0.45, 0.47, 0.5]), 1], metallicFactor: 0.1, roughnessFactor: 0.6 } });
    }
    return looks.get(key);
  };
  const primitives = m => {
    const at = Float32Array.from(m.attributes.position.array, v => v * scale), least = [Infinity, Infinity, Infinity], most = [-Infinity, -Infinity, -Infinity];
    for (let i = 0; i < at.length; i++) { least[i % 3] = Math.min(least[i % 3], at[i]); most[i % 3] = Math.max(most[i % 3], at[i]); }
    const attributes = { POSITION: put(at, 'VEC3', 5126, 34962, { min: least, max: most }) };
    if (m.attributes.normal?.array?.length === at.length) attributes.NORMAL = put(new Float32Array(m.attributes.normal.array), 'VEC3', 5126, 34962);
    // The faces of one part may each have a colour of their own.
    const by = new Map(), index = m.index.array, add = (color, from, to) => { const k = look(color); let list = by.get(k); if (!list) by.set(k, list = []); for (let i = from * 3; i < to * 3; i++) list.push(index[i]); };
    let next = 0;
    for (const f of m.brep_faces || []) { if (f.last < f.first) continue; if (f.first > next) add(m.color, next, f.first); add(f.color || m.color, f.first, f.last + 1); next = f.last + 1; }
    if (next * 3 < index.length) add(m.color, next, index.length / 3);
    return [...by].map(([material, list]) => ({ attributes, indices: put(new Uint32Array(list), 'SCALAR', 5125, 34963), material }));
  };
  const node = (n, fallback) => {
    const own = (n.meshes || []).filter(i => read.meshes[i]?.index?.array?.length), title = (n.name || (own.length === 1 && read.meshes[own[0]].name) || fallback || 'Part').trim();
    const children = (n.children || []).map(c => node(c, title)).filter(i => i != null);
    if (!own.length && !children.length) return null;
    const made = { name: title }, piece = (i, called) => { meshes.push({ name: called, primitives: primitives(read.meshes[i]) }); return meshes.length - 1; };
    // (The reader puts the bolts and nuts of an assembly into one place; here each stays a part of its own.)
    if (own.length === 1) made.mesh = piece(own[0], title);
    else own.forEach((i, k) => { const called = (read.meshes[i].name || '').trim() || `${title} ${k + 1}`; nodes.push({ name: called, mesh: piece(i, called) }); children.push(nodes.length - 1); });
    if (children.length) made.children = children;
    nodes.push(made);
    return nodes.length - 1;
  };
  const top = node(read.root, name);
  const gltf = { asset: { version: '2.0', generator: 'OpenPlane, with Open CASCADE', extras: { openplane: { up: 'z' } } }, scene: 0, scenes: [{ nodes: [top] }], nodes, meshes, materials, accessors, bufferViews: views, buffers: [{ byteLength: length }] };
  const text = new TextEncoder().encode(JSON.stringify(gltf)), pad = (4 - text.length % 4) % 4, all = 12 + 8 + text.length + pad + 8 + length;
  const out = new Uint8Array(all), head = new DataView(out.buffer);
  [0x46546c67, 2, all, text.length + pad, 0x4e4f534a].forEach((v, i) => head.setUint32(i * 4, v, true));
  out.set(text, 20); out.fill(0x20, 20 + text.length, 20 + text.length + pad);
  let at = 20 + text.length + pad;
  head.setUint32(at, length, true); head.setUint32(at + 4, 0x004e4942, true); at += 8;
  for (const c of chunks) { out.set(c, at); at += c.length; }
  return out;
}
