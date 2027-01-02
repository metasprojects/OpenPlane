// "My engines" in the engine builder: ready-made ones to start from, the player's own, and files from friends.
import { api } from '../api.js';
import { icon } from '../icons.js';
import { confirmDialog, esc, fmt, html, showError, toast } from '../ui.js';

const FILE = '.openplane-engine.json';
/** What an engine is made from, by its kind; one of these pairs is there. */
const KEYS = ['design', 'ask', 'prop_design', 'prop_ask', 'ram_design', 'ram_ask', 'rocket_design', 'rocket_ask'], whatOf = e => Object.fromEntries(KEYS.filter(k => e[k]).map(k => [k, e[k]]));
export const kindOf = e => e.ram_design ? 'ram' : e.rocket_design ? 'rocket' : e.prop_design ? e.prop_design.kind : 'jet';
const facts = e => e.ram_design ? `ramjet · ${fmt(e.thrust_kn, e.thrust_kn < 10 ? 1 : 0)} kN at Mach ${fmt(e.ram_design.best_mach, 1)} · ${fmt(e.weight_kg, 0)} kg · ${fmt(e.width_m, 2)} m wide` : e.rocket_design ? `rocket · ${fmt(e.thrust_kn, e.thrust_kn < 10 ? 1 : 0)} kN · ${fmt(e.weight_kg, 0)} kg · ${fmt(e.width_m, 2)} m wide` : e.prop_design ? `${fmt(e.power_kw, 0)} kW (${fmt(e.power_kw * 1.341, 0)} hp) and a propeller · ${fmt(e.weight_kg, 0)} kg · ${fmt(e.width_m, 2)} m wide` : `${fmt(e.thrust_kn, e.thrust_kn < 10 ? 1 : 0)} kN${e.afterburner_kn ? `, ${fmt(e.afterburner_kn, 0)} with afterburner` : ''} · ${fmt(e.weight_kg, 0)} kg · ${fmt(e.width_m, 2)} m wide`;

/** An engine as a small file to send to a friend. */
export function sendEngine(e) {
  const { name } = e;
  const a = document.createElement('a');
  a.href = URL.createObjectURL(new Blob([JSON.stringify({ openplane_engine: 1, name, ...whatOf(e) })], { type: 'application/json' }));
  a.download = `${name.replace(/[^\w -]+/g, '').trim() || 'engine'}${FILE}`;
  a.click(); setTimeout(() => URL.revokeObjectURL(a.href), 30000);
  toast(`Saved "${name}" as a file in your downloads. A friend opens it in the engine builder: My engines, Open a file.`, { kind: 'good', timeout: 8000 });
}

async function fromFile() {
  const input = html(`<input type="file" accept=".json,application/json" hidden>`); document.body.append(input);
  const f = await new Promise(done => { input.onchange = () => done(input.files[0]); input.oncancel = () => done(null); input.click(); }); input.remove();
  if (!f) return null;
  let e = null; try { if (f.size < 1e6) e = JSON.parse(await f.text()); } catch { /* not an engine */ }
  const real = d => typeof d === 'object' && !!d;
  if (!e?.openplane_engine || !['design', 'prop_design', 'ram_design', 'rocket_design'].some(k => real(e[k]))) throw new Error(`"${f.name}" isn't an OpenPlane engine. Whole planes (.oplane) are added on My planes.`);
  return { name: String(e.name || f.name.replace(/\..*$/, '')).slice(0, 40), ...whatOf(e) };
}

/**
 * The list over the engine builder. `onUse(engine)` gets { id (null unless it is one of the player's), name, and design, ask for a jet or prop_design, prop_ask for a propeller engine }.
 * It takes itself away when one is chosen and on its cross; the builder takes it away on Escape.
 */
export async function openShelf(root, onUse) {
  root.querySelector('.ew-shelf')?.remove();
  const el = html(`<section class="ew-shelf" role="dialog" aria-label="My engines"><header><h3>My engines</h3><button type="button" class="btn" data-do2="file">Open a file…</button><button type="button" class="icon-btn" data-do2="shut" title="Close" aria-label="Close">${icon('x')}</button></header><div class="ew-shelf-list"><p class="faint">Loading…</p></div></section>`);
  const list = el.querySelector('.ew-shelf-list'), was = document.activeElement; let all = { ready: [], mine: [] };
  const shut = () => { el.remove(); was?.focus?.(); };
  const row = (e, mine) => `<div class="ew-engine"><button type="button" data-use="${esc(e.id)}"><b>${esc(e.name)}</b>${e.text ? `<span>${esc(e.text)}</span>` : ''}<small>${facts(e)}</small></button>${mine
    ? `<button type="button" class="icon-btn" data-send="${esc(e.id)}" title="Save as a file for a friend" aria-label="Save ${esc(e.name)} as a file">${icon('share')}</button><button type="button" class="icon-btn" data-drop="${esc(e.id)}" title="Remove" aria-label="Remove ${esc(e.name)}">${icon('trash')}</button>` : ''}</div>`;
  const paint = () => {
    list.innerHTML = (all.mine.length ? all.mine.map(e => row(e, true)).join('') : '<p class="faint">Nothing here yet. "Save" at the top keeps the engine you are making, for any plane.</p>') + `<h4>Ready-made, to start from</h4>${all.ready.map(e => row(e, false)).join('')}`;
  };
  const load = async () => { all = await api.get('/api/engines/saved'); paint(); };
  el.addEventListener('click', async ev => {
    const b = ev.target.closest('button'); if (!b) return; ev.stopPropagation(); const d = b.dataset, mine = id => all.mine.find(e => e.id === id);
    try {
      if (d.do2 === 'shut') shut();
      else if (d.do2 === 'file') { const e = await fromFile(); if (!e) return; const made = await api.post('/api/engines/saved', { name: e.name, ...whatOf(e) }); shut(); onUse(made.engine); toast(`Added "${made.engine.name}" to My engines.`, { kind: 'good' }); }
      else if (d.use) { const own = mine(d.use), e = own || all.ready.find(x => x.id === d.use); shut(); onUse({ id: own ? own.id : null, name: e.name, ...whatOf(e) }); }
      else if (d.send) sendEngine(mine(d.send));
      else if (d.drop && await confirmDialog({ title: `Remove "${mine(d.drop).name}" from My engines?`, body: 'Planes that already have it keep it.', confirm: 'Remove', danger: true })) { await api.del(`/api/engines/saved/${d.drop}`); await load(); }
    } catch (e) { showError(e); }
  });
  root.append(el); el.querySelector('[data-do2=shut]').focus();
  try { await load(); } catch (e) { shut(); showError(e); }
}
