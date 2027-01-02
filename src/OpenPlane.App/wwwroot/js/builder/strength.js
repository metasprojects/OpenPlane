// How strong a wing is: how many g it takes, what that weighs, and a bend test that pulls until it breaks (the same sums as WingStrength.cs).
import { html } from '../ui.js';

const clamp = (v, a, b) => Math.max(a, Math.min(b, v)), G = 9.81;
export const limitOf = h => (h?.g_limit > 0 ? h.g_limit : 9);
export const usualHold = h => 1.5 * limitOf(h);
export const holdsOf = w => (w.holds_g > 0 ? clamp(w.holds_g, 2, 30) : null);
/** The wing's weight against one built for the usual load. */
export const weightOf = (holds, h) => (holds ? Math.pow(clamp(holds, 2, 30) / usualHold(h), 0.55) : 1);

/** How far the tip rises (m) at this many g: at the breaking load the skin is stretched as far as aluminium goes (0.7 %), whatever the wing. */
export function tipRise(span, thick, g, holds) { return 0.0047 * span * span / Math.max(0.01, thick) * Math.min(1, g / holds); }
/** The wing's own depth from skin to skin, halfway between root and tip (m). */
export function depthOf(w) { const s = w.stations || [], chords = [w.root_chord, ...s.map(x => x.chord), w.tip_chord].map(Number).filter(v => v > 0); return (w.thickness_ratio ?? 0.12) * chords.reduce((a, b) => a + b, 0) / Math.max(1, chords.length); }
/** The bend along the span, 0 at the root to 1 at the tip, under an even load. */
export const bendAt = s => s * s * (6 - 4 * s + s * s) / 3;

/** The bend test: a view from the front with a slider that pulls. `area` is this wing's (both sides), `flight` the last check. */
export function bendTest(w, h, flight, area) {
  const own = holdsOf(w), limit = limitOf(h), holds = own ?? 3 * Math.max(6, limit), most = Math.ceil(holds * 1.12), span = Math.max(0.2, +w.span || 1), sides = w.mirror ? 2 : 1, W = 268, H = 96, mid = W / 2, floor = 66, body = 9, k = (mid - body - 10) / span;
  const load = g => (flight?.gross_mass_kg > 0 && flight.wing_area_m2 > 0 ? g * flight.gross_mass_kg * Math.min(1, area / flight.wing_area_m2) / sides : 0), tip = g => tipRise(span, depthOf(w), g, holds), lean = Math.tan((+w.dihedral_deg || 0) * Math.PI / 180);
  const el = html(`<div class="bend-test"><svg viewBox="0 0 ${W} ${H}" role="img" aria-label="The wing from the front, bent by the pull"><path class="bt-rest"/><path class="bt-wing"/><ellipse class="bt-body" cx="${mid}" cy="${floor}" rx="${body}" ry="${body}"/></svg>
      <label class="bt-pull"><span>Pull</span><input type="range" min="0" max="${most}" step="0.1" value="${limit}" aria-label="How hard it is pulled, in g"><output></output></label><span class="faint small" aria-live="polite"></span></div>`);
  const [rest, wing] = el.querySelectorAll('path'), slider = el.querySelector('input'), out = el.querySelector('output'), say = el.querySelector('.small');
  const draw = g => {
    const gone = g > holds, rise = tip(g), at = (s, side) => { const y = lean * span * s + rise * bendAt(s); return [mid + side * (body - 2 + k * span * s), clamp(floor - k * y, 3, H - 3)]; };
    const line = (side, bent, lift = 0) => 'M' + Array.from({ length: 13 }, (_, i) => { const s = i / 12, [x, y] = bent ? at(s, side) : [mid + side * (body - 2 + k * span * s), floor - k * lean * span * s]; return `${(x + side * lift * 0.5).toFixed(1)} ${(y - lift).toFixed(1)}`; }).join('L');
    const both = w.mirror ? [1, -1] : [1]; rest.setAttribute('d', both.map(s => line(s, false)).join('')); wing.setAttribute('d', both.map(s => line(s, true, gone ? 12 : 0)).join(''));
    el.dataset.state = gone ? 'gone' : g > limit ? 'over' : 'ok'; out.textContent = `${g.toFixed(1)} g`;
    const cm = Math.round(rise * 100), t = load(g) / 1000;
    say.textContent = gone ? `It breaks at ${holds.toFixed(1)} g.` : `${t ? `Each side carries ${t >= 10 ? Math.round(t) : t.toFixed(1)} t. ` : ''}The tip rises ${cm >= 100 ? `${(cm / 100).toFixed(1)} m` : `${cm} cm`}.${g > limit ? ` Past the ${limit} g the plane may pull.` : ''}`;
  };
  slider.addEventListener('input', () => draw(+slider.value)); draw(limit); return el;
}
