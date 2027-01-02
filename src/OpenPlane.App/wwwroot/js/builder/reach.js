// How a missile of one's own flies: its speed over the distance, how far a target may be, and how hard it can still turn on the way.
import { html } from '../ui.js';

const km = v => (v >= 20 ? Math.round(v) : v.toFixed(1)), MACH = 320;
/** The point of the flight at this distance: [km, m/s, s, g]. */
export function flightAt(path, x) { const i = path.findIndex(p => p[0] >= x); if (i < 0) return path[path.length - 1]; if (i === 0) return path[0]; const a = path[i - 1], b = path[i], s = (x - a[0]) / Math.max(1e-6, b[0] - a[0]); return a.map((v, k) => v + (b[k] - v) * s); }

/** Null for bombs. Pointing at it (or the arrow keys) tells the speed, the time and the turn at that distance. */
export function reachDrawing(r) {
  const path = r?.path || []; if (path.length < 3) return null;
  const W = 268, H = 104, L = 6, B = 86, far = path[path.length - 1][0], top = Math.max(...path.map(p => p[1])) * 1.12, X = x => L + (W - 2 * L) * x / far, Y = v => B - (B - 14) * v / top, chase = Math.max(0, Math.min(far, r.chase_km || 0));
  const el = html(`<figure class="reach" tabindex="0" role="group" aria-label="Speed over distance"><svg viewBox="0 0 ${W} ${H}"><rect class="rc-chase" x="${L}" y="14" width="${(X(chase) - L).toFixed(1)}" height="${B - 14}"/><path class="rc-axis" d="M${L} ${B}H${W - L}"/>
      <path class="rc-line" d="M${path.map(p => `${X(p[0]).toFixed(1)} ${Y(p[1]).toFixed(1)}`).join('L')}"/><path class="rc-at" d="M0 0" visibility="hidden"/><text class="rc-name" x="${L}" y="${H - 5}">0</text><text class="rc-name" x="${W - L}" y="${H - 5}" text-anchor="end">${km(far)} km</text></svg>
      <figcaption class="faint small" aria-live="polite"></figcaption></figure>`);
  const say = el.querySelector('figcaption'), mark = el.querySelector('.rc-at'), usual = `Fired from 5 km up at 900 km/h. ${chase > 0.3 ? `Green: it still catches a target that runs away at 900 km/h, up to ${km(chase)} km off.` : 'It does not catch a target that runs away at 900 km/h.'}`;
  let at = null; const show = x => { at = x; if (x == null) { say.textContent = usual; mark.setAttribute('visibility', 'hidden'); return; } const p = flightAt(path, x); mark.setAttribute('visibility', 'visible'); mark.setAttribute('d', `M${X(p[0]).toFixed(1)} 14V${B}`); say.textContent = `${km(p[0])} km after ${Math.round(p[2])} s: Mach ${(p[1] / MACH).toFixed(1)}, turns at up to ${Math.round(p[3])} g.`; };
  el.addEventListener('pointermove', e => { const b = el.querySelector('svg').getBoundingClientRect(); show(Math.max(0, Math.min(far, ((e.clientX - b.left) / b.width * W - L) / (W - 2 * L) * far))); }); el.addEventListener('pointerleave', () => show(null)); el.addEventListener('blur', () => show(null));
  el.addEventListener('keydown', e => { const d = { ArrowLeft: -1, ArrowRight: 1 }[e.key]; if (!d) return; e.preventDefault(); show(Math.max(0, Math.min(far, (at ?? 0) + d * far / 20))); });
  show(null); return el;
}
