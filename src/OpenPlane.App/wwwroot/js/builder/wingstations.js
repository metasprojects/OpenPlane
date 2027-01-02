// Points along a wing with their own depth, place, twist and section, and where they cut it into panels (Builder/WingStations.cs does the same for the saved plane; a test compares the two).
import { wingSection } from './wingsection.js';

const DEG = Math.PI / 180, LEAST = 0.004, MOST = 12;
const within = (v, lo, hi, other) => (Number.isFinite(+v) ? Math.max(lo, Math.min(hi, +v)) : other);
const add = (a, b) => [a[0] + b[0], a[1] + b[1], a[2] + b[2]], mul = (a, k) => [a[0] * k, a[1] * k, a[2] * k], lerp = (a, b, t) => a.map((v, i) => v + (b[i] - v) * t);
const gap = (a, b) => Math.hypot(a[0] - b[0], a[1] - b[1], a[2] - b[2]);

const turns = w => !!(w.moving && w.moving.type && w.moving.type !== 'none');
/** Whether a wing can have points of its own: one that turns as a whole, or tilts with its propellers, stays in one piece. */
export const canHaveStations = w => (w.kind || 'wing') === 'wing' && !turns(w) && (w.tilt_from == null || !!w.vertical);
export const hasStations = w => canHaveStations(w) && (w.stations || []).some(Boolean);

/** The direction a rise goes in: square to the wing's own line, as seen from ahead. */
export function riseDir(w) { const t = (w.vertical ? 90 - (+w.dihedral_deg || 0) : (+w.dihedral_deg || 0)) * DEG; return [-Math.sin(t), Math.cos(t), 0]; }

/** The places from root to tip, each { s, lead, trail, twist, thick, camber, hinge }; plan is geometry.planform(w). */
export function wingCuts(w, plan) {
  const { rl, rt, tl, tt } = plan, sec = wingSection(w.section), thick = within(+w.thickness_ratio || 0.12, 0.02, 0.3, 0.12), thickTip = sec?.tip_thickness ?? thick, camber = sec?.camber ?? 0, camberTip = sec?.tip_camber ?? camber;
  const end = (s, lead, trail) => ({ s, lead, trail, twist: s * (+w.twist_deg || 0), thick: thick + (thickTip - thick) * s, camber: camber + (camberTip - camber) * s });
  const cuts = [end(0, rl, rt)];
  if (!hasStations(w)) return [...cuts, end(1, tl, tt)];
  const u0 = riseDir(w), sorted = w.stations.filter(Boolean).map((p, i) => ({ p, i, at: within(p.at_pct ?? 50, 0, 100, 50) })).sort((a, b) => a.at - b.at || a.i - b.i).slice(0, MOST);
  for (const { p, i, at } of sorted) {
    const s = at / 100; if (s < cuts[cuts.length - 1].s + LEAST || s > 1 - LEAST) continue;
    const c = end(s, lerp(rl, tl, s), lerp(rt, tt, s)), move = add([0, 0, -within(p.back ?? 0, -30, 30, 0)], mul(u0, within(p.rise ?? 0, -30, 30, 0))), depth = gap(c.lead, c.trail);
    c.lead = add(c.lead, move); c.trail = add(c.trail, move); c.station = i;
    if (p.chord != null || p.twist_deg != null) {
      if (p.twist_deg != null) c.twist = within(p.twist_deg, -30, 30, 0);
      const it = ((+w.incidence_deg || 0) + c.twist) * DEG;
      c.trail = add(c.lead, mul(add([0, 0, -Math.cos(it)], mul(u0, -Math.sin(it))), p.chord != null ? within(p.chord, 0.02, 60, depth) : depth));
    }
    if (p.thickness_ratio != null) c.thick = within(p.thickness_ratio, 0.02, 0.3, c.thick);
    if (p.camber != null) c.camber = within(p.camber, -0.09, 0.09, c.camber);
    cuts.push(c);
  }
  cuts.push(end(1, tl, tt));
  const round = !!w.curved && cuts.length > 2, at = round ? smooth(cuts) : straight(cuts);
  if (round) for (let i = cuts.length - 2; i >= 0; i--) {
    const a = cuts[i].s, b = cuts[i + 1].s, n = b - a >= 0.3 ? 3 : b - a >= 0.12 ? 2 : 1;
    for (let k = n - 1; k >= 1; k--) cuts.splice(i + 1, 0, cutOf(a + (b - a) * k / n, at));
  }
  if (w.fold && !w.vertical && !(w.swing && +w.swing.swept_deg > 0)) {
    const s = within(w.fold.at ?? 0.6, 0.2, 0.9, 0.6); let near = cuts.findIndex(c => Math.abs(c.s - s) < 0.02 && c.s > 0 && c.s < 1);
    if (near < 0) { near = cuts.findIndex(c => c.s > s); cuts.splice(near, 0, cutOf(s, at)); }
    cuts[near].hinge = true;
  }
  return cuts;
}

const numbers = c => [...c.lead, ...c.trail, c.twist, c.thick, c.camber];
const cutOf = (s, at) => { const v = at(s); return { s, lead: v.slice(0, 3), trail: v.slice(3, 6), twist: v[6], thick: v[7], camber: v[8] }; };
function straight(cuts) {
  const x = cuts.map(c => c.s), y = cuts.map(numbers);
  return s => { let i = 0; while (i + 2 < x.length && s > x[i + 1]) i++; return lerp(y[i], y[i + 1], (s - x[i]) / (x[i + 1] - x[i])); };
}
/** A curve through every point that never swings past one (Fritsch and Carlson's monotone cubic). */
function smooth(cuts) {
  const x = cuts.map(c => c.s), y = cuts.map(numbers), n = x.length, m = y[0].length, d = x.map(() => new Array(m).fill(0));
  for (let k = 0; k < m; k++) {
    const h = i => x[i + 1] - x[i], del = i => (y[i + 1][k] - y[i][k]) / h(i);
    for (let i = 1; i + 1 < n; i++) { const a = del(i - 1), b = del(i), w1 = 2 * h(i) + h(i - 1), w2 = h(i) + 2 * h(i - 1); d[i][k] = a * b <= 0 ? 0 : (w1 + w2) / (w1 / a + w2 / b); }
    const edge = (h0, h1, d0, d1) => { const e = ((2 * h0 + h1) * d0 - h0 * d1) / (h0 + h1); return e * d0 <= 0 ? 0 : d0 * d1 <= 0 && Math.abs(e) > 3 * Math.abs(d0) ? 3 * d0 : e; };
    d[0][k] = edge(h(0), h(1), del(0), del(1)); d[n - 1][k] = edge(h(n - 2), h(n - 3), del(n - 2), del(n - 3));
  }
  return s => {
    let i = 0; while (i + 2 < n && s > x[i + 1]) i++;
    const h = x[i + 1] - x[i], t = (s - x[i]) / h, t2 = t * t, t3 = t2 * t;
    return y[i].map((v, k) => (2 * t3 - 3 * t2 + 1) * v + (t3 - 2 * t2 + t) * h * d[i][k] + (3 * t2 - 2 * t3) * y[i + 1][k] + (t3 - t2) * h * d[i + 1][k]);
  };
}

/** The section of the piece between two places. */
export const sectionBetween = (s, a, b) => wingSection({ camber_at: 0.4, ...(s || {}), camber: a.camber, tip_camber: Math.abs(b.camber - a.camber) > 1e-9 ? b.camber : null, tip_thickness: Math.abs(b.thick - a.thick) > 1e-9 ? b.thick : null });
/** The upper side's direction for the piece between two places. */
export function upBetween(w, a, b) {
  const t = Math.atan2(b.lead[1] - a.lead[1], b.lead[0] - a.lead[0]), inc = (+w.incidence_deg || 0) * DEG, v = [-Math.sin(t) * Math.cos(inc), Math.cos(t) * Math.cos(inc), -Math.sin(inc)], l = Math.hypot(...v);
  return mul(v, 1 / l);
}

const R = (v, d = 1000) => Math.round(v * d) / d;
/** Puts a point's front and back edge at two places in space (from dragging it): its place along the span, depth, sweep, height and twist. */
export function placeStation(w, plan, p, lead, trail) {
  const { rl, rt, tl, tt } = plan, u0 = riseDir(w), out = [tl[0] - rl[0], tl[1] - rl[1]], span2 = Math.max(1e-6, out[0] ** 2 + out[1] ** 2);
  const s = within(((lead[0] - rl[0]) * out[0] + (lead[1] - rl[1]) * out[1]) / span2, 0.01, 0.99, 0.5), on = lerp(rl, tl, s), v = [0, 1, 2].map(i => trail[i] - lead[i]);
  p.at_pct = R(s * 100, 10); p.back = R(on[2] - lead[2]) || undefined; p.rise = R((lead[0] - on[0]) * u0[0] + (lead[1] - on[1]) * u0[1]) || undefined; p.chord = R(Math.max(0.02, Math.hypot(...v)));
  const twist = Math.atan2(-(v[0] * u0[0] + v[1] * u0[1]), -v[2]) / DEG - (+w.incidence_deg || 0); if (Math.abs(twist - s * (+w.twist_deg || 0)) > 0.05) p.twist_deg = R(within(twist, -30, 30, 0), 100);
}

/** A new point in the widest stretch (or at a place), where the wing already is: nothing changes until it is moved. */
export function addStation(w, plan, at) {
  const cuts = wingCuts({ ...w, curved: false, fold: null }, plan); let s = at;
  if (s == null) { let best = 0; for (let i = 0; i + 1 < cuts.length; i++) if (cuts[i + 1].s - cuts[i].s > best + 1e-9) { best = cuts[i + 1].s - cuts[i].s; s = (cuts[i].s + cuts[i + 1].s) / 2; } }
  const i = Math.max(0, cuts.findIndex(c => c.s >= s) - 1), t = (s - cuts[i].s) / (cuts[i + 1].s - cuts[i].s), p = {};
  placeStation(w, plan, p, lerp(cuts[i].lead, cuts[i + 1].lead, t), lerp(cuts[i].trail, cuts[i + 1].trail, t));
  w.stations = [...(w.stations || []), p].sort((a, b) => a.at_pct - b.at_pct); return w.stations.indexOf(p);
}

/** Everything a wing's points hold in metres, made bigger or smaller with the wing. */
export const sizeStations = (w, along, deep = along) => { for (const p of w.stations || []) { if (p.chord != null) p.chord = R(p.chord * deep); if (p.back) p.back = R(p.back * along); if (p.rise) p.rise = R(p.rise * along); } };

// ---------------------------------------------------------------- shapes to start from

/** Wing outlines: [name, what it does to the wing]. Each keeps the span and about the same area, so the plane still flies. */
export const OUTLINES = {
  ellipse: ['Elliptical, like a Spitfire', w => {
    const c = mean(w) / 0.80, at = [0.25, 0.45, 0.62, 0.76, 0.87, 0.95], depth = s => c * Math.sqrt(1 - s * s * 0.985); w.root_chord = R(c); w.tip_chord = R(depth(1)); w.sweep_deg = 0; const quarter = s => 0.28 * (c - depth(s));
    // The line at 28 % of the depth runs straight out, as on the real one; the wing's own straight edge runs from root to tip.
    w.sweep_deg = R(Math.atan2(quarter(1), +w.span) / DEG, 100); w.stations = at.map(s => ({ at_pct: s * 100, chord: R(depth(s)), back: R(quarter(s) - quarter(1) * s) })); w.curved = undefined;
  }],
  cranked: ['Straight inner back edge, like an airliner', w => { const c = +w.root_chord, sw = Math.tan((+w.sweep_deg || 0) * DEG) * w.span; w.stations = [{ at_pct: 36, chord: R(Math.max(+w.tip_chord, c - sw * 0.36)) }]; w.curved = undefined; }],
  arrow: ['Double delta, like a Draken', w => {
    const c = mean(w) / 0.482, span = +w.span; w.root_chord = R(c); w.tip_chord = R(c * 0.09); w.sweep_deg = R(Math.atan2(c * 0.86, span) / DEG, 100); w.stations = [{ at_pct: 42, chord: R(c * 0.49), back: R(c * 0.52 - c * 0.86 * 0.42) }]; w.curved = undefined;
  }],
  ogive: ['Curved delta, like a Concorde', w => {
    const c = mean(w) / 0.535, lead = s => c * (0.90 * (0.55 * s ** 0.62 + 0.45 * s ** 1.9)), back = s => c * (1 - 0.04 * s); w.root_chord = R(c); w.tip_chord = R(back(1) - lead(1)); w.sweep_deg = R(Math.min(75, Math.atan2(lead(1), +w.span) / DEG), 100);
    const line = Math.tan(w.sweep_deg * DEG) * w.span; w.stations = [0.1, 0.25, 0.45, 0.68, 0.88].map(s => ({ at_pct: s * 100, chord: R(back(s) - lead(s)), back: R(lead(s) - line * s) })); w.curved = undefined;
  }],
  gull: ['Bent up near the body, like a gull', w => { w.stations = [{ at_pct: 30, rise: R(w.span * 0.08) }]; w.curved = undefined; }],
  inverted: ['Bent down near the body, like a Corsair', w => { w.stations = [{ at_pct: 32, rise: R(-w.span * 0.1) }]; w.curved = undefined; }],
  winglet: ['Tip turned up (winglet)', w => { const up = w.span * 0.11; w.stations = [{ at_pct: 90, rise: R(-up * 0.78) }, { at_pct: 95, rise: R(-up * 0.62) }]; w.dihedral_deg = R((+w.dihedral_deg || 0) + Math.atan2(up, +w.span) / DEG, 100); w.curved = undefined; }],
  tooth: ['Step in the front edge (saw tooth)', w => { const c = +w.root_chord + (w.tip_chord - w.root_chord) * 0.62; w.stations = [{ at_pct: 62 }, { at_pct: 62.6, back: R(-c * 0.07), chord: R(c * 1.07) }]; w.curved = undefined; }],
  raked: ['Swept-back tip, like a long-range airliner', w => { const c = +w.root_chord + (w.tip_chord - w.root_chord) * 0.86, more = w.span * 0.14; w.sweep_deg = R(Math.atan2(Math.tan((+w.sweep_deg || 0) * DEG) * w.span + more * 0.8, +w.span) / DEG, 100); w.stations = [{ at_pct: 86, chord: R(c), back: R(-more * 0.8 * 0.86) }]; w.tip_chord = R(+w.tip_chord * 0.55); w.curved = undefined; }],
};
/** The wing's middle depth: its area over its span. */
function mean(w) { return ((+w.root_chord || 0) + (+w.tip_chord || 0)) / 2; }
