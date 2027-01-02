// Models that change on the disk after they came in: the browser's handles to their files, and what a refresh does to the plane.
// A handle (Chrome, Edge) lets the page look at the same file again; other browsers ask for the file.
import { keyOf, removePart } from './parts.js';

const held = new WeakMap();                       // File -> its handle
const known = new Map();                          // model file id -> [{ handle, name, modified, size }]
const told = new Map();                           // model file id -> the change the player has been told of

/** Notes which handle a file came from. */
export function holdHandles(files, handles) {
  for (const f of files) { const h = (handles || []).find(x => x?.kind === 'file' && x.name === f.name); if (h) held.set(f, h); }
}

/** The system's window for model files, with handles where the browser gives them. Null when it can't (the old window does it). */
export async function pickHeld(accept) {
  if (!window.showOpenFilePicker || !window.isSecureContext) return null;
  let handles;
  try { handles = await window.showOpenFilePicker({ multiple: true, types: [{ description: '3D models and their pictures', accept: { 'application/octet-stream': accept.split(',') } }] }); }
  catch (e) { return e?.name === 'AbortError' ? [] : null; }
  const files = await Promise.all(handles.map(h => h.getFile()));
  holdHandles(files, handles);
  return files;
}

// The handles outlive the page in the browser's own store (localStorage can't hold them).
const store = (mode, run) => new Promise(resolve => {
  let ask;
  try { ask = indexedDB.open('openplane-model-files', 1); } catch { resolve(null); return; }
  ask.onupgradeneeded = () => ask.result.createObjectStore('files');
  ask.onerror = () => resolve(null);
  ask.onsuccess = () => {
    try { const t = ask.result.transaction('files', mode), r = run(t.objectStore('files')); t.oncomplete = () => { resolve(r.result ?? null); ask.result.close(); }; t.onerror = t.onabort = () => { resolve(null); ask.result.close(); }; }
    catch { resolve(null); }
  };
});

/** Remembers where a model that came in lies on the disk. */
export function remember(id, files) {
  const list = files.map(f => ({ handle: held.get(f), name: f.name, modified: f.lastModified, size: f.size }));
  if (!id || !list.length || list.some(x => !x.handle)) return;
  known.set(id, list);
  store('readwrite', s => s.put(list, id));
}

async function recall(id) {
  if (!known.has(id)) known.set(id, await store('readonly', s => s.get(id)) || null);
  return known.get(id);
}

/** Models of these ids whose file is another one now: [{ id, name }], each change once. Never asks the player anything. */
export async function changedOnDisk(ids) {
  const out = [];
  for (const id of ids) {
    const list = await recall(id);
    if (!list) continue;
    for (const x of list) {
      try {
        if ((await x.handle.queryPermission?.({ mode: 'read' }) ?? 'granted') !== 'granted') break;
        const f = await x.handle.getFile();
        if ((f.lastModified === x.modified && f.size === x.size) || !f.size) continue;
        const mark = `${f.name} ${f.lastModified} ${f.size}`;
        if (told.get(id) !== mark) { told.set(id, mark); out.push({ id, name: list[0].name }); }
        break;
      } catch { break; }                          // (moved, deleted, or just being written)
    }
  }
  return out;
}

/** The model's files as they are on the disk now; null when the browser can't get at them. */
export async function filesNow(id) {
  const list = await recall(id);
  if (!list) return null;
  try {
    const files = [];
    for (const x of list) {
      if ((await x.handle.queryPermission?.({ mode: 'read' }) ?? 'granted') !== 'granted' && await x.handle.requestPermission({ mode: 'read' }) !== 'granted') return null;
      const f = await x.handle.getFile();
      held.set(f, x.handle); files.push(f);
    }
    return files;
  } catch { return null; }
}

/** The model files a plane's parts are from: [{ id, name, parts }]. */
export function modelFiles(spec) {
  const all = new Map();
  for (const s of spec.shapes || []) if (s.model_ref?.file) { const m = all.get(s.model_ref.file) || { id: s.model_ref.file, name: null, parts: 0 }; m.name ||= s.model_ref.name || null; m.parts++; all.set(m.id, m); }
  return [...all.values()];
}

/** Puts a refreshed model into the plane. Returns the keys of the parts that are new. */
export function putRefreshed(spec, r, newId, materialLike) {
  for (const m of r.materials || []) { const at = (spec.materials || []).findIndex(x => x.id === m.id); if (at >= 0) spec.materials[at] = m; }
  const looks = new Map((r.new_materials || []).map(m => [m.id, materialLike(spec, m)])), look = m => looks.get(m) || m;
  const ids = new Map((r.added || []).map(s => [s.id, newId()]));
  const dressed = s => ({ ...s, ...(s.material_id ? { material_id: look(s.material_id) } : {}), ...(s.material_ids ? { material_ids: s.material_ids.map(look) } : {}) });
  for (const s of r.shapes || []) { const at = spec.shapes.findIndex(x => x.id === s.id); if (at >= 0) spec.shapes[at] = dressed(s); }
  for (const s of r.added || []) {
    const copy = { ...dressed(s), id: ids.get(s.id) };
    if (copy.motion?.attached_to) copy.motion = { ...copy.motion, attached_to: ids.get(copy.motion.attached_to) || copy.motion.attached_to };
    spec.shapes.push(copy);
  }
  for (const id of r.removed || []) removePart(spec, keyOf('shape', id));
  return [...ids.values()].map(id => keyOf('shape', id));
}
