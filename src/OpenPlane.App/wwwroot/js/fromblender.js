// Takes what the Blender add-on sends. The player pressed "Send to OpenPlane" there, so here it just happens: a plane that already has
// parts from that model is brought up to date, anything else opens the window for a new model.
import { api } from './api.js';
import { toast, dialogOpen, showError } from './ui.js';

const TAKEN = 'openplane.blender';                 // { file name: when the sending that was last taken was written }
const taken = () => { try { return JSON.parse(localStorage.getItem(TAKEN)) || {}; } catch { return {}; } };
const take = f => { try { localStorage.setItem(TAKEN, JSON.stringify({ ...Object.fromEntries(Object.entries(taken()).slice(-30)), [f.name]: f.modified })); } catch { /* private mode: it may be offered again */ } };

async function fetched(f) {
  const r = await fetch(`/api/blender/file?name=${encodeURIComponent(f.name)}`);
  if (!r.ok) throw new Error("Blender's file isn't there any more. Send it again.");
  return new File([await r.blob()], f.name, { lastModified: f.modified });
}

/** A new, empty plane with this name, open in the builder. False when the player stays with the plane they have. */
async function newPlane(name) {
  const before = window.openplaneBuilder;
  await (await import('./screens/build.js')).startFromTemplate('blank', name);
  for (let i = 0; i < 100; i++) {
    if (window.openplaneBuilder && window.openplaneBuilder !== before) return true;
    if (dialogOpen()) i = 0;                         // ("Save first?" takes as long as it takes)
    await new Promise(r => setTimeout(r, 100));
  }
  return false;
}

/** Into the open plane, or into a new one. */
async function bringIn(f) {
  try {
    const file = await fetched(f), name = f.name.replace(/\.glb$/i, '');
    if (!window.openplaneBuilder) { if (await newPlane(name)) await window.openplaneBuilder.fromBlender(file, true); return; }
    // The plane itself, back from Blender as a model: on top of itself it would be there twice.
    if (await window.openplaneBuilder.fromBlender(file) === 'itself' && await newPlane(`${name} (from Blender)`)) await window.openplaneBuilder.fromBlender(file, true);
  } catch (e) { showError(e); }
}

let busy = false;
async function look() {
  if (busy || document.hidden) return;
  busy = true;
  try {
    const { files } = await api.get('/api/blender'), mine = taken();
    // Something from days ago is no news.
    const f = files.find(x => mine[x.name] !== x.modified && Date.now() - x.modified < 12 * 3600e3);
    if (!f) return;
    take(f);
    const name = f.name.replace(/\.glb$/i, '');
    if (window.openplaneBuilder && !dialogOpen()) await bringIn(f);
    else toast(`"${name}" came from Blender.`, { kind: 'info', timeout: 120000, action: { label: 'Bring it in', run: () => bringIn(f) } });
  } catch { /* the app is closing, or was away for a moment */ } finally { busy = false; }
}

export function watchBlender() {
  setInterval(look, 3000);
  window.addEventListener('focus', look);
}
