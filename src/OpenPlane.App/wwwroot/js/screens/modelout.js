// "Use in other programs": a plane as a model for Blender, game engines and the like.
import { api, getStatus } from '../api.js';
import { html, esc, fmt, modal, showError, pickFolder, openLink } from '../ui.js';
import { icon } from '../icons.js';
import { mayShare } from './share.js';

/** Where the add-on is: with every release, as a download of its own (GPL, as Blender asks). */
const ADDON = 'https://github.com/metasprojects/OpenPlane/releases/latest';

const KINDS = [
  { id: 'glb', name: '3D model', text: 'One .glb file with the paint and everything that moves. For Blender, Godot, Unity, Unreal and most 3D sites.' },
  { id: 'engine', name: 'Game engine pack', text: 'A folder with the model, two lighter copies for when it is far away, and simple shapes for collisions.' },
  { id: 'flightgear', name: 'FlightGear', text: 'A folder that flies in FlightGear, the free flight simulator, with this plane\'s own weight, lift, thrust and fuel. Not for helicopters.' },
];

/** What was saved, in one line a player understands. */
export function savedLine(r) {
  const size = r.files.reduce((n, f) => n + f.bytes, 0) / 1e6;
  return `${fmt(r.files[0].triangles, 0)} triangles, ${fmt(size, size < 10 ? 1 : 0)} MB${r.files.length > 1 ? ` in ${r.files.length} models` : ''}`;
}

export async function useElsewhere(plane) {
  if (!await mayShare(plane)) return;
  const st = await getStatus().catch(() => null);
  await modal(close => {
    const el = html(`<div style="display:contents">
        <h2>Use "${esc(plane.name)}" in other programs</h2>
        <div role="radiogroup" aria-label="What to save" class="kind-list">${KINDS.map((k, i) => `
          <label class="kind"><input type="radio" name="kind" value="${k.id}" ${i ? '' : 'checked'}><span><strong>${esc(k.name)}</strong><span class="muted small">${esc(k.text)}</span></span></label>`).join('')}
        </div>
        <p class="faint small">The game's own cockpit, landing gear legs and weapons stay in the game.</p>
        <div id="result" aria-live="polite"></div>
        <div class="btn-row">
          <button type="button" class="btn" data-a="close">Close</button>
          <button type="button" class="btn" data-a="blender" title="Needs OpenPlane's add-on in Blender">${icon('cube')}Send to Blender</button>
          <button type="button" class="btn" data-a="folder" title="Choose where to save it">${icon('folder')}Folder…</button>
          <button type="button" class="btn primary" data-a="downloads" title="Save it in your Downloads folder">${icon('export')}Downloads</button>
        </div>
      </div>`);
    const result = el.querySelector('#result'), saves = [...el.querySelectorAll('[data-a=folder], [data-a=downloads], [data-a=blender]')];
    const save = async where => {
      for (const b of saves) b.disabled = true;
      result.replaceChildren(html('<p class="muted">Saving…</p>'));
      try {
        const r = await api.post(`/api/planes/${plane.id}/model`, { ...where, kind: el.querySelector('[name=kind]:checked').value });
        if (where.to === 'blender') {
          result.replaceChildren(html(`<div class="notice good">${icon('checkCircle')}<div>It's ready for Blender. There, press <kbd>N</kbd> in the 3D view, open the <b>OpenPlane</b> tab and choose <b>Get from OpenPlane</b>. Send it back from the same tab.
            <div class="btn-row" style="margin-top:8px"><button type="button" class="btn small" data-addon>${icon('link', 'sm')}No OpenPlane tab? Get the add-on</button></div></div></div>`));
          result.querySelector('[data-addon]').onclick = () => openLink(ADDON);
          for (const b of saves) b.disabled = false;
          return;
        }
        result.replaceChildren(html(`<div class="notice good">${icon('checkCircle')}<div>Saved to <code>${esc(r.path)}</code><div class="small muted">${esc(savedLine(r))}</div>
            ${r.notes.map(n => `<div class="small muted">${esc(n)}</div>`).join('')}
            <div class="btn-row" style="margin-top:8px"><button type="button" class="btn small" data-show>${icon('folder', 'sm')}Show in folder</button></div></div></div>`));
        result.querySelector('[data-show]').onclick = () => api.post('/api/reveal-path', { path: r.path }).catch(showError);
      } catch (e) { result.replaceChildren(); showError(e); }
      for (const b of saves) b.disabled = false;
    };
    el.querySelector('[data-a=close]').onclick = () => close();
    el.querySelector('[data-a=blender]').onclick = () => save({ to: 'blender' });
    el.querySelector('[data-a=downloads]').onclick = () => save({ to: 'downloads' });
    el.querySelector('[data-a=folder]').onclick = async () => {
      const folder = await pickFolder('Choose where to save the model', st?.paths?.downloads_dir);
      if (folder) await save({ to: 'folder', folder });
    };
    return el;
  }, { label: `Use ${plane.name} in other programs` });
}
