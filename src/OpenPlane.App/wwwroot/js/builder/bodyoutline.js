// A body seen from the side and from above as two drawings you can pull: a dot on each edge at every ring. The nose is on the left.
import { html, esc } from '../ui.js';
import { orderedRings, planeRings, isPointRing, clampSides, ringOffsets, fairCurve } from './geometry.js';
import { ringBetween } from './editmode.js';
import { withWidth, withHeights, ringSize } from './sections.js';

const picked = new Map();   // body id -> the ring (its place in the body's list) whose numbers are shown
export const pickedRing = f => { const i = picked.get(f.id); return i != null && f.rings?.[i] ? i : f.rings?.length ? f.rings.indexOf(orderedRings(f)[Math.min(1, f.rings.length - 1)]) : -1; };
export const pickRing = (f, i) => picked.set(f.id, i);

const R = (v, d = 1000) => Math.round(v * d) / d;
const KEYS = ['top', 'bottom', 'wide'];
const sizes = (r, sides) => { const b = ringSize(r, sides); return { top: b.top, bottom: b.bottom, wide: b.wide }; };

/** What the rings round it would have a ring be: its top, bottom and width on a curve that leaves it out. Null where there is no curve to go by. */
export function onCurve(f, i) {
  const order = orderedRings(f), k = order.indexOf(f.rings[i]);
  if (k < 1 || k > order.length - 2 || order[k].sharp || isPointRing(order[k])) return null;
  const a = order[k - 1], b = order[k + 1], before = k > 1 && !a.sharp ? order[k - 2] : a, after = k + 2 < order.length && !b.sharp ? order[k + 2] : b, z = r => +r.z || 0, h1 = z(a) - z(b);
  if (!(h1 > 1e-6)) return null;
  const s = [before, a, b, after].map(r => sizes(r, f.sides)), t = (z(a) - z(order[k])) / h1, out = {};
  for (const key of KEYS) out[key] = fairCurve(s[0][key], s[1][key], s[2][key], s[3][key], z(before) - z(a), h1, z(b) - z(after), t);
  return out;
}

/**
 * A dent or a bump: the outline turns one way at this ring and the other way at the rings on both sides of it. Gives how far the ring
 * stands off the curve without it, as a share of its size; 0 for a ring that only carries the shape on.
 */
export function dent(f, i) {
  const c = onCurve(f, i), order = orderedRings(f), k = order.indexOf(f.rings[i]); if (!c || k < 2 || k > order.length - 3) return 0;
  const near = order.slice(k - 2, k + 3), s = near.map(r => sizes(r, f.sides)), z = near.map(r => +r.z || 0), size = Math.max(0.05, s[2].top - s[2].bottom, s[2].wide);
  let most = 0;
  for (const key of KEYS) {
    const lean = j => (s[j + 1][key] - s[j][key]) / Math.max(1e-6, z[j] - z[j + 1]), turn = j => lean(j) - lean(j - 1);
    if (turn(2) * turn(1) < -1e-9 && turn(2) * turn(3) < -1e-9) most = Math.max(most, Math.abs(c[key] - s[2][key]) / (key === 'wide' ? 2 : 1));
  }
  return most / size;
}

/** A ring with another top, bottom and width; its shape stays. */
const sized = (r, s, sides) => withWidth(withHeights(r, s.top, s.bottom, sides), Math.max(0, s.wide), sides);

/** Puts every ring that makes a dent on the curve through the others, the worst first. Returns how many moved. */
export function takeOutDents(f) {
  let n = 0;
  for (; n < f.rings.length; n++) { const all = f.rings.map((_, i) => dent(f, i)), worst = all.indexOf(Math.max(...all)); if (!(all[worst] > DENT)) break; evenOut(f, [worst], 1); }
  return n;
}

/** Pulls rings towards the curve through their neighbours: `much` 1 puts them on it. Ends, tips and sharp rings stay. */
export function evenOut(f, which, much = 0.5) {
  const now = f.rings.map((_, i) => (which.includes(i) ? onCurve(f, i) : null));
  f.rings = f.rings.map((r, i) => { const c = now[i]; if (!c) return r; const s = sizes(r, f.sides), to = {}; for (const k of KEYS) to[k] = R(s[k] + (c[k] - s[k]) * much, 1e4); return sized(r, to, f.sides); });
  return now.some(Boolean);
}

/** A ring put in at a station, on the body's own curve. Returns its place in the list, or -1 outside the body. */
export function addRingAt(f, z) {
  const order = orderedRings(f), j = order.findIndex((r, i) => i + 1 < order.length && +r.z - 0.005 > z && z > +order[i + 1].z + 0.005);
  if (j < 0) return -1; const ring = ringBetween(f, j, (order[j].z - z) / (order[j].z - order[j + 1].z)); ring.z = R(z); f.rings.push(ring); return f.rings.length - 1;
}

/** The middle of the widest gap: where another ring helps most. */
export function widestGap(f) { const o = orderedRings(f); let best = 0, at = null; o.forEach((r, i) => { const g = i + 1 < o.length ? r.z - o[i + 1].z : 0; if (g > best) { best = g; at = (+r.z + +o[i + 1].z) / 2; } }); return best > 0.02 ? at : null; }

/**
 * @param f the body; @param change(fn, done): fn changes the body in the plane; @param choose(i): another ring was picked
 */
export function bodyOutline(f, change, choose) {
  const W = 268, PAD = 12, GAP = 20, host = html('<div class="wing-outline body-outline"></div>'); let work = JSON.parse(JSON.stringify(f)), hold = null, view = null;
  const plain = it => ({ ...it, position: [0, 0, 0], rotation_deg: [0, 0, 0], open_nose: 0, open_tail: 0 });
  const lines = it => planeRings(plain(it)).map(({ pts }) => { const ys = pts.map(p => p[1]), xs = pts.map(p => Math.abs(p[0])), z = pts.reduce((t, p) => t + p[2], 0) / pts.length; return { z, top: Math.max(...ys), bottom: Math.min(...ys), half: Math.max(...xs) }; });
  const fit = it => {
    const l = lines(it), zs = l.map(p => p.z), nose = Math.max(...zs), tail = Math.min(...zs), top = Math.max(...l.map(p => p.top)), low = Math.min(...l.map(p => p.bottom)), half = Math.max(0.02, ...l.map(p => p.half)), long = Math.max(0.05, nose - tail);
    // A long thin body is drawn taller than it is, so a dent can be seen.
    const k = (W - 2 * PAD) / long, tall = Math.min(3, Math.max(1, 62 / Math.max(1, Math.max(top - low, half * 2) * k))), v = Math.min(k * tall, 96 / Math.max(0.05, top - low, half * 2)), H1 = (top - low) * v, H2 = half * 2 * v;
    return { k, v, nose, top, half, y1: PAD, y2: PAD + H1 + GAP, H: Math.round(PAD * 2 + H1 + GAP + H2) };
  };
  const draw = () => {
    const g = view || fit(work), X = z => PAD + (g.nose - z) * g.k, S = y => g.y1 + (g.top - y) * g.v, T = x => g.y2 + (g.half - x) * g.v, l = lines(work), sel = pickedRing(work), n = clampSides(work.sides), P = (x, y) => `${x.toFixed(1)} ${y.toFixed(1)}`;
    const shape = (up, down) => `<path class="wo-wing" d="M${[...l.map(p => P(X(p.z), up(p))), ...[...l].reverse().map(p => P(X(p.z), down(p)))].join('L')}Z"/>`;
    const dot = (id, x, y, name, on, off) => `<g class="wo-dot${on ? ' on' : ''}${off ? ' off' : ''}" data-dot="${id}" tabindex="-1"><title>${esc(name)}</title><circle class="hit" cx="${x.toFixed(1)}" cy="${y.toFixed(1)}" r="8"/><circle cx="${x.toFixed(1)}" cy="${y.toFixed(1)}" r="${on ? 4 : 3}"/></g>`;
    const parts = work.rings.map((r, i) => {
      const b = ringSize(r, n), x = X(+r.z || 0), on = i === sel, bad = !hold && dent(work, i) > DENT, say = bad ? ' (this ring makes a dent)' : '', tip = isPointRing(r);
      const line = tip ? '' : `<path class="wo-line${on ? ' on' : ''}${r.sharp ? ' sharp' : ''}" d="M${P(x, S(b.top))}V${S(b.bottom).toFixed(1)}M${P(x, T(b.wide / 2))}V${T(-b.wide / 2).toFixed(1)}"/>`;
      const dots = tip ? dot(`${i}m`, x, S(b.top), 'Drag: the tip', on) + dot(`${i}z`, x, T(0), 'Drag: along the body', on)
        : dot(`${i}t`, x, S(b.top), `Drag: top edge${say}`, on, bad) + dot(`${i}b`, x, S(b.bottom), `Drag: bottom edge${say}`, on, bad) + dot(`${i}w`, x, T(b.wide / 2), `Drag: width${say}`, on, bad) + (on ? dot(`${i}m`, x, S((b.top + b.bottom) / 2), 'Drag: up or down', on) : '');
      return { on, line, dots };
    }).sort((a, b) => a.on - b.on);
    host.innerHTML = `<svg viewBox="0 0 ${W} ${g.H}" role="img" aria-label="The body from the side and from above, nose on the left">${shape(p => S(p.top), p => S(p.bottom))}${shape(p => T(p.half), p => T(-p.half))}
      <text x="${PAD - 6}" y="9" class="bo-name">Side</text><text x="${PAD - 6}" y="${(g.y2 - 5).toFixed(1)}" class="bo-name">Top</text>${parts.map(p => p.line).join('')}${parts.map(p => p.dots).join('')}</svg>`;
  };
  const spot = e => { const box = host.querySelector('svg').getBoundingClientRect(); return { per: W / box.width, x: (e.clientX - box.left) * W / box.width }; };
  const start = e => {
    const g = e.target.closest?.('[data-dot]'); if (!g || e.button) return; e.preventDefault(); view = fit(work); const id = g.dataset.dot, i = parseInt(id, 10);
    hold = { id, i, how: id.slice(String(i).length), from: JSON.parse(JSON.stringify(work)), x: e.clientX, y: e.clientY, per: spot(e).per, moved: false, axis: null }; host.setPointerCapture(e.pointerId);
    if (i !== pickedRing(work)) { pickRing(work, i); hold.newPick = i; } draw();
  };
  const move = e => {
    if (!hold) return; const dx = (e.clientX - hold.x) * hold.per, dy = (e.clientY - hold.y) * hold.per; if (!hold.moved && Math.hypot(dx, dy) < 3) return; hold.moved = true;
    // Up and down changes the shape, sideways the ring's place: whichever the hand starts with.
    if (!hold.axis) hold.axis = hold.how === 'z' || Math.abs(dx) > Math.abs(dy) * 1.5 ? 'z' : 'y';
    const fine = e.shiftKey ? 0.2 : 1, back = dx / view.k * fine, up = -dy / view.v * fine, it = JSON.parse(JSON.stringify(hold.from)), r = it.rings[hold.i], b = ringSize(r, it.sides);
    if (hold.axis === 'z') {
      const o = orderedRings(it), k = o.indexOf(r), hi = k > 0 ? +o[k - 1].z - 0.01 : Infinity, lo = k + 1 < o.length ? +o[k + 1].z + 0.01 : -Infinity; r.z = R(Math.max(lo, Math.min(hi, (+r.z || 0) - back)));
    } else if (hold.how === 'm') r.y = R((+r.y || 0) + up);
    else if (hold.how === 'w') it.rings[hold.i] = withWidth(r, R(Math.max(0.02, b.wide + 2 * up)), it.sides);
    else it.rings[hold.i] = withHeights(r, hold.how === 't' ? R(Math.max(b.bottom + 0.02, b.top + up)) : b.top, hold.how === 'b' ? R(Math.min(b.top - 0.02, b.bottom + up)) : b.bottom, it.sides);
    work = it; draw(); send(false);
  };
  const send = done => { const now = work; change(it => { it.rings = JSON.parse(JSON.stringify(now.rings)); }, done); };
  const end = () => { if (!hold) return; const h = hold; hold = null; view = null; if (h.moved) send(true); else if (h.newPick != null) choose(h.newPick); draw(); };
  host.addEventListener('pointerdown', start); host.addEventListener('pointermove', move); host.addEventListener('pointerup', end); host.addEventListener('pointercancel', end);
  host.addEventListener('dblclick', e => { if (e.target.closest?.('[data-dot]')) return; const g = fit(work), i = addRingAt(work, g.nose - (spot(e).x - PAD) / g.k); if (i >= 0) { pickRing(work, i); send(true); draw(); } });
  draw(); return host;
}
/** More than this share of its size off the curve counts as a dent. */
export const DENT = 0.02;
