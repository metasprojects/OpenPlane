// Earlier versions of a plane: OpenPlane sets the plane's file aside before each save. This window lists them, newest first,
// says what is different from the plane as it is now, and brings one back or opens it as a plane of its own.
import { api } from './api.js';
import { esc, html, modal, toast, showError, fmt, fmtKg } from './ui.js';
import { icon } from './icons.js';

const clock = d => d.toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' });
const dayOf = d => new Date(d.getFullYear(), d.getMonth(), d.getDate()).getTime();

/** "today 14:05", "yesterday 9:12", "28 Dec 16:40". */
export function versionTime(iso, now = new Date()) {
  const d = new Date(iso), days = Math.round((dayOf(now) - dayOf(d)) / 86400000);
  const day = days === 0 ? 'today' : days === 1 ? 'yesterday' : d.toLocaleDateString([], { day: 'numeric', month: 'short', ...(d.getFullYear() !== now.getFullYear() ? { year: 'numeric' } : {}) });
  return `${day} ${clock(d)}`;
}

/** What an earlier version has more or less of than the plane now: "120 kg lighter, 3 parts fewer". '' when nothing of it shows in the numbers. */
export function versionDifference(then, now) {
  const out = [];
  const add = (a, b, step, more, less, unit) => { const d = a - b; if (Math.abs(d) >= step) out.push(`${unit(Math.abs(d))} ${d > 0 ? more : less}`); };
  add(then.empty_mass_kg, now.empty_mass_kg, 1, 'heavier', 'lighter', fmtKg);
  add(then.parts, now.parts, 1, 'more', 'fewer', n => `${n} part${n === 1 ? '' : 's'}`);
  add(then.span_m, now.span_m, 0.05, 'wider', 'narrower', v => `${fmt(v, 1)} m`);
  add(then.length_m, now.length_m, 0.05, 'longer', 'shorter', v => `${fmt(v, 1)} m`);
  return out.length ? `${out.join(', ')} than now` : '';
}

/**
 * Opens the list for one plane.
 * `before()` runs before anything is changed (the builder saves there); a false answer stops it. `done(plane)` runs after going back,
 * and `copied(plane)` after a version was opened as a copy.
 */
export async function showVersions({ id, name, before = async () => true, done = () => {}, copied = () => {} }) {
  let list, now = null;
  try { list = (await api.get(`/api/planes/${id}/versions`)).versions; } catch (e) { return showError(e); }
  const facts = api.get(`/api/planes/${id}/facts`).then(f => { now = f; }, () => {});   // (a damaged file has no facts; its versions still work)
  return modal(close => {
    const el = html(`<div style="display:contents"><h2>Earlier versions of "${esc(name)}"</h2>
      <p class="muted">${list.length ? 'OpenPlane keeps the plane as it was before each save: the last 30, and one a day for 30 days.' : 'Nothing here yet. From now on, OpenPlane keeps the plane as it was before each save.'}</p>
      <div class="version-list" role="list"></div>
      <div class="btn-row"><button type="button" class="btn" data-a="close">Close</button></div></div>`);
    el.querySelector('[data-a=close]').onclick = () => close();
    const host = el.querySelector('.version-list');
    let busy = false;
    const act = async (row, fn) => {
      if (busy) return;
      busy = true; row.classList.add('busy');
      try { await fn(); } catch (e) { showError(e); }
      busy = false; row.classList.remove('busy');
    };
    for (const v of list) {
      const when = versionTime(v.saved_at), base = `/api/planes/${id}/versions/${v.stamp}`;
      const row = html(`<div class="version" role="listitem">
          <img src="${base}/thumb" alt="" loading="lazy">
          <div class="what"><strong>Saved ${esc(when)}</strong><span class="muted small" data-f>&nbsp;</span></div>
          <button type="button" class="btn small" data-a="copy">Open as a copy</button>
          <button type="button" class="btn small" data-a="back">${icon('undo', 'sm')}Go back to this one</button>
        </div>`);
      row.querySelector('[data-a=copy]').onclick = () => act(row, async () => {
        const r = await api.post(`${base}/copy`);
        close(); toast(`Made "${r.plane.name}" from the version saved ${when}.`, { kind: 'good' }); copied(r.plane);
      });
      row.querySelector('[data-a=back]').onclick = () => act(row, async () => {
        if (!(await before())) return;
        const r = await api.post(`${base}/restore`);
        close(); await done(r.plane);
        toast(`"${r.plane.name}" is back to the version saved ${when}.`, { kind: 'good', timeout: 8000, action: r.undo ? { label: 'Undo', run: async () => {
          try { const u = await api.post(`/api/planes/${id}/versions/${r.undo}/restore`); await done(u.plane); toast('Undone: the plane is as it was before.', { kind: 'good' }); } catch (e) { showError(e); }
        } } : null });
      });
      host.append(row);
      // The numbers of a version are read when its row comes into view: a long history opens at once.
      new IntersectionObserver((seen, watch) => {
        if (!seen.some(s => s.isIntersecting)) return;
        watch.disconnect();
        Promise.all([api.get(base), facts]).then(([f]) => {
          const diff = now ? versionDifference(f, now) || 'same size and weight as now' : '';
          row.querySelector('[data-f]').textContent = [now && f.name !== now.name ? `Called "${f.name}"` : '', `${fmtKg(f.empty_mass_kg)} empty, ${f.parts} parts`, diff].filter(Boolean).join(' · ');
        }, () => { row.querySelector('[data-f]').textContent = "This one can't be read."; row.querySelectorAll('button').forEach(b => { b.disabled = true; }); });
      }, { root: null }).observe(row);
    }
    return el;
  }, { wide: true, label: 'Earlier versions' });
}
