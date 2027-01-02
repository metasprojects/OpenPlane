// The "Find a tool" window (F3) over findtool.js.
import { esc, html, modal } from '../ui.js';
import { icon } from '../icons.js';
import { findTools } from './findtool.js';

const LAST = 'op.find.last';
const lastUsed = () => { try { const v = JSON.parse(localStorage.getItem(LAST) || '[]'); return Array.isArray(v) ? v.slice(0, 5) : []; } catch { return []; } };

/** tools: [{ id, label, group, icon, keys?, words?, off? (why it can't run now), run }]. The one that is chosen runs after the window closed. */
export async function findDialog(tools) {
  const chosen = await modal(close => {
    const el = html(`<div style="display:contents"><label class="sr-only" for="find-text">Find a tool</label>
      <div class="find-box">${icon('search')}<input type="text" id="find-text" autofocus autocomplete="off" spellcheck="false" placeholder="Find a tool or a part: bevel, wheel, camo…" role="combobox" aria-expanded="true" aria-controls="find-list"></div>
      <div class="find-list" id="find-list" role="listbox" aria-label="Tools"></div></div>`);
    const input = el.querySelector('input'), list = el.querySelector('#find-list');
    let shown = [], at = 0;
    const mark = i => {
      at = Math.max(0, Math.min(shown.length - 1, i));
      [...list.children].forEach((b, k) => { b.setAttribute('aria-selected', k === at); if (k === at) { b.scrollIntoView({ block: 'nearest' }); input.setAttribute('aria-activedescendant', b.id); } });
    };
    const pick = t => { if (t && !t.off) close(t); };
    const draw = () => {
      shown = findTools(tools, input.value, lastUsed()).slice(0, 60);
      list.replaceChildren(...shown.map((t, i) => {
        const b = html(`<button type="button" class="find-row${t.off ? ' off' : ''}" role="option" id="find-${i}" tabindex="-1" aria-disabled="${!!t.off}">${t.icon ? icon(t.icon) : '<span class="i"></span>'}
          <span class="l">${esc(t.label)}${t.off ? `<small>${esc(t.off)}</small>` : ''}</span><span class="g">${esc(t.group || '')}</span>${t.keys ? `<kbd>${esc(t.keys)}</kbd>` : ''}</button>`);
        b.onclick = () => pick(t);
        b.onpointermove = () => { if (at !== i) mark(i); };
        return b;
      }));
      if (!shown.length) list.append(html('<p class="muted" style="padding:10px 12px">Nothing by that name. Try another word for it.</p>'));
      mark(0);
    };
    input.oninput = draw;
    input.onkeydown = e => {
      if (e.key === 'ArrowDown') { e.preventDefault(); mark(at + 1); }
      else if (e.key === 'ArrowUp') { e.preventDefault(); mark(at - 1); }
      else if (e.key === 'Enter') { e.preventDefault(); pick(shown[at]); }
    };
    draw();
    return el;
  }, { label: 'Find a tool' });
  if (!chosen) return;
  if (!chosen.part) try { localStorage.setItem(LAST, JSON.stringify([chosen.id, ...lastUsed().filter(x => x !== chosen.id)].slice(0, 5))); } catch { }
  chosen.run();
}
