// The numbers under the 3D view: six that say what kind of plane it is, what each is made of, and what the last change did to them.
// No page here (screens/build.js draws it), so a test can read it too.

const n = v => (typeof v === 'number' && Number.isFinite(v) ? v : null);
const kmh = v => (n(v) == null ? null : v * 3.6);
/** Written as shown: whole numbers with a comma for thousands, or the asked number of digits. */
export const written = (v, digits = 0) => (n(v) == null ? '–' : (Math.abs(v) < 0.5 * 10 ** -digits ? 0 : v).toLocaleString('en-US', { minimumFractionDigits: digits, maximumFractionDigits: digits }));

// id, name, unit, digits, which way is better, how to read it from an analysis, what it means.
const num = (id, label, unit, digits, better, read, says) => ({ id, label, unit, digits, better, read, says });
const perf = a => a?.flight?.performance, hover = a => a?.flight?.hover, seen = a => a?.signature;
const some = v => (n(v) > 0 ? v : null);

const RADAR = num('radar', 'Radar sees it at', 'km', 0, 'down', a => n(seen(a)?.front_km), 'How far away a fighter\'s radar finds it from the front. Lower is better.');
const PLANE = [
  num('speed', 'Top speed', 'km/h', 0, 'up', a => some(kmh(perf(a)?.top_speed_ms)), 'The fastest it goes level, at its best height.'),
  num('turn', 'Turn, held', '° a second', 1, 'up', a => some(perf(a)?.sustained_turn_deg_s), 'How fast it can keep turning near the ground without slowing down.'),
  num('slowest', 'Slowest it flies', 'km/h', 0, 'down', a => some(kmh(a?.flight?.slowest_ms)), 'Any slower and the wing lets go. Lower is better for landing and tight turns.'),
  num('range', 'Range', 'km', 0, 'up', a => some(perf(a)?.range_km), 'How far it flies on its own fuel at its best speed and height, unarmed, with some kept for landing.'),
  RADAR,
];
const HELI = [
  num('speed', 'Top speed', 'km/h', 0, 'up', a => some(kmh(hover(a)?.top_speed_ms)), 'The fastest it goes level, near the ground.'),
  num('hover', 'Power to hover', '× what it needs', 2, 'up', a => some(hover(a)?.power_margin), 'What the engines give against what hovering takes. Under 1 it can\'t leave the ground.'),
  num('ceiling', 'Hovers up to', 'm', 0, 'up', a => n(hover(a)?.hover_ceiling_m), 'The highest it can stand still in the air.'),
  num('climb', 'Straight up', 'm/s', 1, 'up', a => n(hover(a)?.vertical_climb_ms), 'How fast it climbs without moving forward.'),
  RADAR,
];
export const isHeli = a => !!hover(a);
export const numbersFor = a => (isHeli(a) ? HELI : PLANE);
export const numberOf = (a, id) => numbersFor(a).find(x => x.id === id) || null;

/** What a change did to one number: null when there's nothing to compare, else { dir: -1 | 0 | 1, by: '24', good: true | false | null }. */
export function arrow(is, was, digits = 0, better = 'up') {
  if (n(is) == null || n(was) == null) return null;
  const step = 10 ** digits, by = Math.round(is * step) / step - Math.round(was * step) / step;
  if (Math.abs(by) < 0.5 / step) return { dir: 0, by: '0', good: null };
  const dir = by > 0 ? 1 : -1;
  return { dir, by: written(Math.abs(by), digits), good: better === 'up' ? dir > 0 : better === 'down' ? dir < 0 : null };
}

/** The rows that make up a number: [name, value, unit, digits, better]. The first is the one a change moves most. */
const ROWS = {
  speed: a => { const p = perf(a), h = hover(a); return h ? [['Held back by', h.top_speed_limit || '–'], ['Weight, full', a.flight.gross_mass_kg / 1000, 't', 2, 'down']] : [
    ['At a height of', p?.top_speed_altitude_m, 'm', 0], ['Against the speed of sound', p?.top_speed_mach, 'Mach', 2, 'up'], ['Near the ground', kmh(p?.top_speed_sea_level_ms), 'km/h', 0, 'up'],
    ...(p?.top_speed_dry_ms > 0 ? [['Near the ground, no afterburner', kmh(p.top_speed_dry_ms), 'km/h', 0, 'up']] : []), ['Climb', p?.climb_rate_ms, 'm/s', 0, 'up'], ['Highest it flies', p?.ceiling_m, 'm', 0, 'up']]; },
  turn: a => { const p = perf(a), f = a.flight; return [['For a moment', p?.instant_turn_deg_s, '° a second', 1, 'up'], ['Best at', kmh(p?.sustained_turn_speed_ms), 'km/h', 0], ['Pull while it lasts', p?.sustained_turn_g, 'g', 1, 'up'],
    ['Most it may pull', p?.g_limit, 'g', 1, 'up'], ['Weight on each m² of wing', f.wing_loading_kg_m2, 'kg', 0, 'down'], ['Push against its weight', f.thrust_to_weight, '×', 2, 'up']]; },
  slowest: a => { const f = a.flight; return [['Wing', f.wing_area_m2, 'm²', 1, 'up'], ['Weight on each m² of wing', f.wing_loading_kg_m2, 'kg', 0, 'down'], ['Weight, full', f.gross_mass_kg / 1000, 't', 2, 'down'], ['Runway it needs', f.runway_needed_m, 'm', 0, 'down']]; },
  range: a => { const p = perf(a), f = a.flight; return [['Time in the air', p?.endurance_min, 'min', 0, 'up'], ['Fuel', f.fuel_mass_kg / 1000, 't', 2, 'up'], ['Flown at', kmh(p?.range_speed_ms), 'km/h', 0], ['At a height of', p?.range_altitude_m, 'm', 0]]; },
  radar: a => { const s = seen(a); return [['From the side', s?.side_km, 'km', 0, 'down'], ['From behind', s?.rear_km, 'km', 0, 'down'], ...(s?.armed_front_km > s?.front_km ? [['Front, with its weapons', s.armed_front_km, 'km', 0, 'down']] : []),
    ['Seen by eye at', s?.visible_m / 1000, 'km', 1, 'down']]; },
  hover: a => { const h = hover(a); return [['Engines give', h.power_kw, 'kW', 0, 'up'], ['Hovering takes', h.hover_power_kw, 'kW', 0, 'down'], ['Weight, full', a.flight.gross_mass_kg / 1000, 't', 2, 'down'], ['Rotor', h.disc_area_m2, 'm²', 1, 'up']]; },
  ceiling: a => ROWS.hover(a), climb: a => ROWS.hover(a),
  balance: a => { const f = a.flight; return [['Balance point, along the body', f.center_of_mass?.[2], 'm', 2], ['Wings\' middle, along the body', f.neutral_point_z, 'm', 2], ['Between them, in wing depths', f.static_margin_percent, '%', 0], ['How well the tail lifts the nose', f.pitch_reach, '×', 2, 'up']]; },
};
export function rowsOf(id, a, was) {
  if (!a?.flight || !ROWS[id]) return [];
  const old = new Map((was?.flight && isHeli(was) === isHeli(a) ? ROWS[id](was) : []).map(r => [r[0], r[1]]));
  return ROWS[id](a).filter(r => typeof r[1] === 'string' || n(r[1]) != null).map(([name, v, unit = '', digits = 0, better = '']) => ({
    name, value: typeof v === 'string' ? v : written(v, digits), unit, arrow: typeof v === 'string' ? null : arrow(v, old.get(name), digits, better),
  }));
}

/** Balance as a word and a place on the band (0 to 100). The words change where the checks and the stability pill change theirs. */
const BAND = [[-20, 0], [-10, 18], [3, 30], [8, 42], [25, 80], [40, 100]];
export const ZONES = [[0, 18, 'bad'], [18, 30, 'warn'], [30, 80, 'good'], [80, 100, 'warn']];
export function balance(f) {
  if (!f || f.hover || !(f.wing_area_m2 > 0) || n(f.static_margin_percent) == null) return null;
  const m = f.static_margin_percent; let at = m <= BAND[0][0] ? 0 : 100;
  for (let i = 1; i < BAND.length; i++) if (m >= BAND[i - 1][0] && m <= BAND[i][0]) { const [a, x] = BAND[i - 1], [b, y] = BAND[i]; at = x + (y - x) * (m - a) / (b - a); break; }
  const [word, level] = m < -10 ? ['Tips over', 'bad'] : m < 3 ? ['Twitchy', 'warn'] : m < 8 ? ['Nimble', 'good'] : m <= 25 ? ['Steady', 'good'] : ['Sluggish', 'warn'];
  return { word, level, percent: Math.round(m), at: Math.round(at * 10) / 10 };
}

/** What a change did to all of them, for a suggestion: only the ones that moved, best news first. */
export function moved(is, was) {
  if (!is?.flight || !was?.flight || isHeli(is) !== isHeli(was)) return [];
  const out = numbersFor(is).map(x => ({ id: x.id, label: x.label, unit: x.unit, arrow: arrow(x.read(is), x.read(was), x.digits, x.better) })).filter(x => x.arrow?.dir);
  return out.sort((a, b) => (b.arrow.good === true) - (a.arrow.good === true));
}
