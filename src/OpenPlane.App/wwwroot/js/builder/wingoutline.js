// The wing seen from above as a drawing you can pull: a dot on each edge at every point along it. Root on the left, front at the top.
import { html, esc } from '../ui.js';
import { planform, buildWing } from './geometry.js';
import { wingCuts, hasStations } from './wingstations.js';

const picked = new Map();   // wing id -> the point whose numbers are shown
export const pickedStation = w => { const i = picked.get(w.id); return i != null && w.stations?.[i] ? i : (w.stations || []).length ? 0 : -1; };
export const pickStation = (w, i) => picked.set(w.id, i);

const R = (v, d = 1000) => Math.round(v * d) / d;

/**
 * @param w the wing; @param change(fn, done): fn changes the wing in the plane; @param choose(i): another point was picked
 */
export function wingOutline(w, change, choose) {
  const W = 268, H = 150, PAD = 14, host = html('<div class="wing-outline"></div>'); let work = JSON.parse(JSON.stringify(w)), hold = null, view = null;
  const plain = it => ({ ...it, fold: null, swing: null, surfaces: it.surfaces || [] });
  const fit = it => {
    const c = wingCuts(plain(it), planform(it)), zs = c.flatMap(x => [x.lead[2], x.trail[2]]), top = Math.max(...zs), low = Math.min(...zs), span = Math.max(0.05, +it.span || 0);
    const k = Math.min((W - 2 * PAD) / span, (H - 2 * PAD) / Math.max(0.05, top - low)); return { k, x0: PAD + (W - 2 * PAD - span * k) / 2, y0: PAD + (H - 2 * PAD - (top - low) * k) / 2, top, span };
  };
  const draw = () => {
    const plan = planform(work), cuts = wingCuts(plain(work), plan), v = view || fit(work), X = s => v.x0 + s * (+work.span || 0) * v.k, Y = z => v.y0 + (v.top - z) * v.k, sel = pickedStation(work);
    const edge = cuts.map(c => `${X(c.s).toFixed(1)} ${Y(c.lead[2]).toFixed(1)}`), back = cuts.map(c => `${X(c.s).toFixed(1)} ${Y(c.trail[2]).toFixed(1)}`);
    // The moving strips, from the panels themselves.
    const u = [plan.tl[0] - plan.rl[0], plan.tl[1] - plan.rl[1]], l2 = Math.max(1e-6, u[0] ** 2 + u[1] ** 2), out = p => ((p[0] - plan.rl[0]) * u[0] + (p[1] - plan.rl[1]) * u[1]) / l2;
    const strips = buildWing({ ...plain(work), mirror: false }).flatMap(p => p.surfaces.filter(s => s.role !== 'fixed')).map(s => `<path d="M${[s.root_leading, s.root_trailing, s.tip_trailing, s.tip_leading].map(p => `${X(out(p)).toFixed(1)} ${Y(p[2]).toFixed(1)}`).join('L')}Z"/>`).join('');
    const dot = (id, s, z, name, on) => `<g class="wo-dot${on ? ' on' : ''}" data-dot="${id}" tabindex="-1"><title>${esc(name)}</title><circle class="hit" cx="${X(s).toFixed(1)}" cy="${Y(z).toFixed(1)}" r="11"/><circle cx="${X(s).toFixed(1)}" cy="${Y(z).toFixed(1)}" r="4"/></g>`;
    const points = hasStations(work) ? cuts.filter(c => c.station != null) : [], tip = cuts[cuts.length - 1];
    host.innerHTML = `<svg viewBox="0 0 ${W} ${H}" role="img" aria-label="The wing from above, front at the top"><path class="wo-wing" d="M${edge.join('L')}L${[...back].reverse().join('L')}Z"/><g class="wo-strips">${strips}</g>
      ${points.map(c => `<path class="wo-line${c.station === sel ? ' on' : ''}" d="M${X(c.s).toFixed(1)} ${Y(c.lead[2]).toFixed(1)}V${Y(c.trail[2]).toFixed(1)}"/>`).join('')}
      ${dot('rt', 0, plan.rt[2], 'Drag: depth at the root')}${dot('tl', 1, tip.lead[2], 'Drag: span and sweep')}${dot('tt', 1, tip.trail[2], 'Drag: depth at the tip')}
      ${points.map(c => dot(`${c.station}l`, c.s, c.lead[2], 'Drag: front edge', c.station === sel) + dot(`${c.station}t`, c.s, c.trail[2], 'Drag: back edge', c.station === sel)).join('')}</svg>`;
  };
  const start = e => {
    const g = e.target.closest?.('[data-dot]'); if (!g || e.button) return; e.preventDefault(); view = fit(work); const id = g.dataset.dot, svg = host.querySelector('svg'), box = svg.getBoundingClientRect(), per = W / box.width;
    hold = { id, from: JSON.parse(JSON.stringify(work)), x: e.clientX, y: e.clientY, per, moved: false }; host.setPointerCapture(e.pointerId);
    const n = parseInt(id, 10); if (Number.isFinite(n) && n !== pickedStation(work)) { pickStation(work, n); hold.newPick = n; draw(); }
  };
  const move = e => {
    if (!hold) return; const dx = (e.clientX - hold.x) * hold.per, dy = (e.clientY - hold.y) * hold.per; if (!hold.moved && Math.hypot(dx, dy) < 2) return; hold.moved = true;
    const fine = e.shiftKey ? 0.2 : 1, along = dx / view.k * fine, ahead = -dy / view.k * fine, it = JSON.parse(JSON.stringify(hold.from)), plan = planform(it), span = +it.span, n = parseInt(hold.id, 10);
    if (hold.id === 'rt') it.root_chord = R(Math.max(0.05, +it.root_chord - ahead));
    else if (hold.id === 'tt') it.tip_chord = R(Math.max(0.02, +it.tip_chord - ahead));
    else if (hold.id === 'tl') { const back = plan.rl[2] - plan.tl[2]; it.span = R(Math.max(0.1, span + along)); it.sweep_deg = R(Math.max(-60, Math.min(75, Math.atan2(back - ahead, it.span) * 180 / Math.PI)), 10); }
    else {
      const c = wingCuts(plain({ ...it, curved: false }), plan).find(x => x.station === n), p = it.stations[n]; if (!c || !p) return;
      const others = it.stations.filter((_, i) => i !== n).map(x => +x.at_pct), here = +p.at_pct, lo = Math.max(1, ...others.filter(v => v <= here).map(v => v + 0.6)), hi = Math.min(99, ...others.filter(v => v > here).map(v => v - 0.6));
      const at = Math.max(lo, Math.min(hi, here + along / span * 100)), slope = (plan.tl[2] - plan.rl[2]) / 100, front = c.lead[2] + (hold.id.endsWith('l') ? ahead : 0), end = c.trail[2] + (hold.id.endsWith('t') ? ahead : 0);
      p.at_pct = R(at, 10); p.back = R(plan.rl[2] + slope * p.at_pct - front) || undefined; p.chord = R(Math.max(0.05, front - end) / Math.cos(((+it.incidence_deg || 0) + c.twist) * Math.PI / 180));
    }
    work = it; draw(); send(false);
  };
  const keep = ['root_chord', 'tip_chord', 'span', 'sweep_deg', 'stations'], send = done => { const now = work; change(it => { for (const k of keep) it[k] = k === 'stations' ? now.stations && JSON.parse(JSON.stringify(now.stations)) : now[k]; }, done); };
  const end = () => { if (!hold) return; const h = hold; hold = null; view = null; if (h.moved) send(true); else if (h.newPick != null) choose(h.newPick); draw(); };
  host.addEventListener('pointerdown', start); host.addEventListener('pointermove', move); host.addEventListener('pointerup', end); host.addEventListener('pointercancel', end);
  draw(); return host;
}
