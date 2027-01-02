// The engine builder's sliders and buttons, the same for jets and propeller engines.
import { esc, html } from '../ui.js';

/** @param o.auto gives the number back to the app; o.after runs behind it (the panel is drawn anew) */
export function slider({ label, value, min, max, step, show, hint = '', ends = null, auto = null, after = null, on }) {
  const e = html(`<div class="ew-slider"><label><span>${esc(label)}</span><output></output></label><input type="range" aria-label="${esc(label || (ends || []).join(' to '))}" min="${min}" max="${max}" step="${step}">${ends ? `<div class="ew-ends"><span>${ends.map(esc).join('</span><span>')}</span></div>` : ''}${hint ? `<small class="ew-hint"></small>` : ''}</div>`);
  const i = e.querySelector('input'), o = e.querySelector('output'), paint = () => { o.textContent = show ? show(+i.value) : ''; i.style.setProperty('--x', `${(i.value - min) / (max - min) * 100}%`); };
  i.value = value; paint(); if (hint) e.querySelector('small').textContent = hint;
  i.addEventListener('input', () => { paint(); on(+i.value); });
  if (auto) { const b = html(`<button type="button" class="ew-auto">Pick it for me</button>`); b.addEventListener('click', () => { auto(); after?.(); }); e.append(b); }
  return e;
}
export function choices(title, list, value, on) {
  const e = html(`<div class="ew-q"><h4>${esc(title)}</h4><div class="ew-choices" role="group" aria-label="${esc(title)}">${list.map(([id, t]) => `<button type="button" data-v="${esc(String(id))}" aria-pressed="${String(id) === String(value)}">${esc(t)}</button>`).join('')}</div></div>`);
  e.addEventListener('click', ev => { const b = ev.target.closest('[data-v]'); if (!b) return; e.querySelectorAll('[data-v]').forEach(x => x.setAttribute('aria-pressed', String(x === b))); on(list.find(([id]) => String(id) === b.dataset.v)[0]); });
  return e;
}
export const titled = (title, ...rest) => { const e = html(`<div class="ew-q"><h4>${esc(title)}</h4></div>`); e.append(...rest); return e; };
