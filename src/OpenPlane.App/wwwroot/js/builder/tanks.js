// Fuel tanks placed by hand: how big a tank is for its fuel, and the drawing of the balance from full to empty.
import { html } from '../ui.js';

const LITRE_KG = 0.79, R = (v, d = 100) => Math.round(v * d) / d;
export const FORMS = [['block', 'Block'], ['long', 'Long, along the body'], ['flat', 'Flat, in a wing']];
const SHAPE = { block: [1, 0.8, 1.4], long: [1, 0.9, 4], flat: [3, 0.35, 2] };
export const litres = kg => (+kg || 0) / LITRE_KG;
/** Width, height and length (m) of a tank that holds this much, walls and gaps included. */
export function tankSize(t) { const s = SHAPE[t.form] || SHAPE.block, k = Math.cbrt(Math.max(1, litres(t.kg)) / 1000 * 1.08 / (s[0] * s[1] * s[2])); return s.map(v => v * k); }
export const fuelOf = spec => (spec.tanks || []).reduce((n, t) => n + Math.max(0, +t.kg || 0) * (t.mirror && Math.abs(t.position?.[0] || 0) > 0.02 ? 2 : 1), 0);

/** The fuel the plane has now, shared out over tanks that keep its balance: one in front and one behind the balance point in the body, and a pair in the wings. */
export function firstTanks(flight, id) {
  const all = Math.max(50, flight?.fuel_mass_kg || 1000), at = flight?.fuel_at || flight?.center_of_mass || [0, 0, 0], y = R(at[1] || 0), z = at[2] || 0, away = R(0.35 * Math.max(1, flight?.mean_chord_m || 2)), r = v => Math.round(v / 10) * 10;
  return [{ id: id(), name: 'Front tank', position: [0, y, R(z + away)], mirror: false, kg: r(all * 0.3), form: 'block' }, { id: id(), name: 'Rear tank', position: [0, y, R(z - away)], mirror: false, kg: r(all * 0.3), form: 'block' },
    { id: id(), name: 'Wing tank', position: [R(Math.max(0.8, (flight?.span_m || 8) * 0.18)), y, R(z)], mirror: true, kg: r(all * 0.2), form: 'flat' }];
}

/** How far ahead of the wings' middle it balances (% of the wing's depth), with full, half and empty tanks. */
export function balances(f) {
  if (!(f?.mean_chord_m > 0) || f.empty_balance_z == null || f.hover) return null;
  const full = f.center_of_mass[2], pc = z => 100 * (z - f.neutral_point_z) / f.mean_chord_m, at = share => (f.empty_balance_z * f.empty_mass_kg + (full * f.gross_mass_kg - f.empty_balance_z * f.empty_mass_kg) * share) / (f.empty_mass_kg + f.fuel_mass_kg * share);
  return { full: pc(full), half: pc(at(0.5)), empty: pc(f.empty_balance_z), shift: f.empty_balance_z - full };
}

/** The bar: green where it flies well, with the way the balance point goes while the tanks empty. */
export function balanceBar(f) {
  const b = balances(f); if (!b) return null;
  const W = 268, lo = Math.min(-15, b.full, b.empty) - 3, hi = Math.max(30, b.full, b.empty) + 3, X = v => 6 + (W - 12) * (hi - v) / (hi - lo), a = X(b.full), c = X(b.empty), tone = v => (v < -10 || v > 35 ? 'bad' : v < 0 || v > 25 ? 'warn' : 'ok');
  const worst = [b.full, b.empty].map(tone).includes('bad') ? 'bad' : [b.full, b.empty].map(tone).includes('warn') ? 'warn' : 'ok', cm = Math.round(Math.abs(b.shift) * 100);
  const say = cm < 1 ? 'The balance stays put as the fuel burns off.' : `As the fuel burns off the balance point moves ${cm >= 100 ? `${(cm / 100).toFixed(1)} m` : `${cm} cm`} ${b.shift > 0 ? 'forward' : 'back'}.`;
  const then = worst === 'ok' ? 'It flies well all the way.' : b.empty < 0 && b.empty < b.full ? 'Nearly empty, its nose wants to swing round: put more fuel in front of the balance point, or less behind it.' : b.full < 0 ? 'Full, its nose wants to swing round: put less fuel behind the balance point.' : Math.max(b.full, b.empty) > 25 ? 'It gets nose-heavy and slow to turn: bring the tanks closer to the balance point.' : '';
  const near = Math.abs(a - c) < 44, name = (x, t, up) => `<text class="tb-name" x="${Math.max(16, Math.min(W - 16, x)).toFixed(1)}" y="${up ? 10 : 42}" text-anchor="middle">${t}</text>`;
  return html(`<figure class="tank-balance"><svg viewBox="0 0 ${W} 46" role="img" aria-label="Balance from full to empty tanks"><rect class="tb-band" x="6" y="18" width="${W - 12}" height="9" rx="2"/><rect class="tb-good" x="${X(25).toFixed(1)}" y="18" width="${(X(0) - X(25)).toFixed(1)}" height="9"/>
      <path class="tb-way" d="M${a.toFixed(1)} 22.5H${c.toFixed(1)}"/><circle class="tb-full" cx="${a.toFixed(1)}" cy="22.5" r="5"/><circle class="tb-empty" cx="${c.toFixed(1)}" cy="22.5" r="5"/>${name(a, `full ${Math.round(b.full)}%`, true)}${name(c, `empty ${Math.round(b.empty)}%`, !near)}</svg>
      <figcaption class="faint small">${say} ${then}</figcaption></figure>`);
}
