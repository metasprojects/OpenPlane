// How the plane answers the stick: ready-made feels, and two small curves that the flight inside the app flies by itself (stick all the way back, stick all the way over).
import { html, esc } from '../ui.js';
import { Flight } from '../flight/sim.js';

const KEYS = ['roll_rate_dps', 'pitch_answer', 'roll_answer', 'yaw_answer', 'stick_smoothing_s', 'computer'], DEG = 180 / Math.PI, clamp = (v, a, b) => Math.max(a, Math.min(b, v));
export const FEELS = [
  ['usual', 'As it comes', {}],
  ['sharp', 'Fighter: quick and sharp', { roll_rate_dps: 300, pitch_answer: 1.3, roll_answer: 1.3, yaw_answer: 1.2 }],
  ['show', 'Show plane: as quick as it gets', { roll_rate_dps: 420, pitch_answer: 1.8, roll_answer: 1.8, yaw_answer: 1.6 }],
  ['calm', 'Trainer: calm and easy', { roll_rate_dps: 120, pitch_answer: 0.8, roll_answer: 0.8, stick_smoothing_s: 0.15 }],
  ['heavy', 'Big and heavy', { roll_rate_dps: 45, pitch_answer: 0.6, roll_answer: 0.6, yaw_answer: 0.7, stick_smoothing_s: 0.3 }],
  ['hands', 'Old fighter: mostly your own hands', { computer: 0.35 }],
];

const own = h => Object.fromEntries(KEYS.filter(k => h?.[k] != null && !(k === 'computer' && h[k] >= 1) && !(k.endsWith('_answer') && h[k] === 1) && !((k === 'stick_smoothing_s' || k === 'roll_rate_dps') && !(h[k] > 0))).map(k => [k, h[k]]));
/** Which ready-made feel these settings are, or 'own'. */
export function feelOf(h) { const mine = own(h), n = Object.keys(mine).length; return FEELS.find(([, , f]) => Object.keys(f).length === n && Object.entries(f).every(([k, v]) => mine[k] === v))?.[0] || 'own'; }
/** The settings with another feel; the limits stay. */
export function withFeel(h, id) { const next = { ...(h || {}) }; for (const k of KEYS) delete next[k]; return { ...next, ...(FEELS.find(f => f[0] === id)?.[2] || {}) }; }

/** The plane's numbers with these settings (the same sums as StickFeel.cs), so that a change shows without asking again. */
export function felt(n, h) {
  const most = n.g_most, one = v => (v > 0 ? clamp(v, 0.4, 2.5) : 1);
  return { ...n, roll_rate: h?.roll_rate_dps > 0 ? clamp(h.roll_rate_dps, 20, 720) / DEG : most >= 7 ? 4.2 : most >= 4.5 ? 2.6 : 1, answer: [one(h?.pitch_answer), one(h?.roll_answer), one(h?.yaw_answer)],
    smoothing: h?.stick_smoothing_s > 0 ? Math.min(1, h.stick_smoothing_s) : 0, computer: h?.computer == null ? 1 : clamp(h.computer, 0, 1) };
}

/** Two seconds of flying with the stick all the way back, and all the way over: { pull: [g…], roll: [deg/s…], step, wild }. */
export function answers(n, speed) {
  const step = 0.04, go = (key, read) => {
    const f = new Flight(n), out = []; f.start({ height: 2500, speed, throttle: 1, fuel: 0.5 }); f.run(0.4); f.stick[key] = 1;
    for (let t = 0; t <= 2.001; t += step) { out.push(f.crashed ? out[out.length - 1] || 0 : read(f)); f.run(step); } return out;
  };
  // Hands off for a while: does it stay where it was?
  const free = new Flight(n); free.start({ height: 2500, speed, throttle: 0.6, fuel: 0.5 }); let wild = false;
  for (let t = 0; t < 8 && !wild; t += 0.5) { free.run(0.5); wild = !!free.crashed || Math.abs(free.alpha) > 0.5 || free.g > 3 || free.g < -1; }
  return { pull: go('pitch', f => f.g), roll: go('roll', f => f.w[0] * DEG), step, wild };
}

const nice = v => { const p = 10 ** Math.floor(Math.log10(v)), m = v / p; return (m <= 1 ? 1 : m <= 2 ? 2 : m <= 5 ? 5 : 10) * p; };
/** How long it takes to nine tenths of the most it gets to. */
export function quickness(list, step) { const most = Math.max(...list), from = list[0], i = list.findIndex(v => v >= from + 0.9 * (most - from)); return { most, seconds: Math.max(0, i) * step }; }

function chart(name, unit, digits, now, usual, step) {
  const W = 268, H = 92, L = 30, R = 8, T = 18, B = 14, all = [...now, ...(usual || [])], top = Math.max(1e-6, ...all) * 1.06, low = Math.min(0, ...all), tick = nice(top / 2.5), n = now.length;
  const X = i => L + (W - L - R) * i / (n - 1), Y = v => H - B - (H - T - B) * (v - low) / (top - low), line = l => `M${l.map((v, i) => `${X(i).toFixed(1)} ${Y(v).toFixed(1)}`).join('L')}`, q = quickness(now, step);
  const ticks = []; for (let v = 0; v <= top; v += tick) ticks.push(v);
  const say = v => `${v.toFixed(digits)}${unit === 'g' ? ' g' : '°/s'}`, el = html(`<figure class="feel-chart"><svg viewBox="0 0 ${W} ${H}" role="img" aria-label="${esc(`${name}: ${say(q.most)}, most of it after ${q.seconds.toFixed(1)} seconds`)}">
      <text class="fc-name" x="0" y="10">${esc(name)}</text><text class="fc-most" x="${W - R}" y="10" text-anchor="end">${esc(say(q.most))} · ${q.seconds.toFixed(1)} s to get there</text>
      ${ticks.map(v => `<path class="fc-grid" d="M${L} ${Y(v).toFixed(1)}H${W - R}"/><text class="fc-tick" x="${L - 5}" y="${(Y(v) + 3).toFixed(1)}" text-anchor="end">${v.toFixed(tick < 1 ? 1 : 0)}</text>`).join('')}
      ${[0, 1, 2].map(s => `<text class="fc-tick" x="${X(s / step).toFixed(1)}" y="${H - 2}" text-anchor="${s === 0 ? 'start' : s === 2 ? 'end' : 'middle'}">${s} s</text>`).join('')}
      ${usual ? `<path class="fc-usual" d="${line(usual)}"/>` : ''}<path class="fc-now" d="${line(now)}"/><g class="fc-here" visibility="hidden"><path d="M0 ${T}V${H - B}"/><circle r="3.5"/></g></svg><span class="fc-tip" hidden></span></figure>`);
  const svg = el.querySelector('svg'), here = el.querySelector('.fc-here'), tip = el.querySelector('.fc-tip');
  svg.addEventListener('pointermove', e => {
    const b = svg.getBoundingClientRect(), i = clamp(Math.round(((e.clientX - b.left) * W / b.width - L) / (W - L - R) * (n - 1)), 0, n - 1);
    here.setAttribute('visibility', 'visible'); here.querySelector('path').setAttribute('transform', `translate(${X(i).toFixed(1)} 0)`); const c = here.querySelector('circle'); c.setAttribute('cx', X(i)); c.setAttribute('cy', Y(now[i]));
    tip.hidden = false; tip.textContent = `${(i * step).toFixed(1)} s: ${say(now[i])}${usual ? `, as it comes ${say(usual[i])}` : ''}`; tip.style.left = `${clamp(X(i) / W * 100, 20, 80)}%`;
  });
  svg.addEventListener('pointerleave', () => { here.setAttribute('visibility', 'hidden'); tip.hidden = true; });
  return el;
}

let kept = { key: '', numbers: null }, at = 'corner';
/** The numbers of the plane as it stands, asked for once per shape: the feel itself is put on top here. */
function numbersOf(ctx) {
  const spec = ctx.nowSpec(), { handling, ...rest } = spec, limits = { ...(handling || {}) }; for (const k of KEYS) delete limits[k];
  const key = JSON.stringify([rest, limits]); if (kept.key !== key) { const ask = ctx.flightNumbers({ ...spec, handling: limits }); kept = { key, numbers: ask }; ask.catch(() => { if (kept.numbers === ask) kept.key = ''; }); }
  return kept.numbers;
}

/** The drawing for the panel. It asks for the plane's numbers only when it comes into sight. */
export function feelDrawing(ctx) {
  const host = html(`<div class="live feel"><div class="feel-speeds" role="group" aria-label="At which speed">${[['slow', 'Slow'], ['corner', 'Turning speed'], ['fast', 'Fast']].map(([k, t]) => `<button type="button" data-at="${k}" aria-pressed="${k === at}">${t}</button>`).join('')}</div><div class="feel-body"><span class="faint small">Flying it for you…</span></div></div>`);
  const body = host.querySelector('.feel-body'); let seen = false, wait = 0, turn = 0;
  const draw = async () => {
    const mine = ++turn; let n; try { n = await numbersOf(ctx); } catch (e) { if (mine === turn) body.replaceChildren(html(`<span class="faint small">${esc(e.message)}</span>`)); return; }
    if (mine !== turn || !host.isConnected) return;
    const h = ctx.nowSpec().handling, x = n.expected || {}, v = at === 'slow' ? 1.4 * x.stall : at === 'fast' ? 0.9 * x.top_low : x.corner, speed = Math.max(25, v || 100);
    const plain = feelOf(h) === 'usual', now = answers(felt(n, h), speed), usual = plain ? null : answers(felt(n, null), speed);
    body.replaceChildren(chart('Stick all the way back', 'g', 1, now.pull, usual?.pull, now.step), chart('Stick all the way over', '°/s', 0, now.roll, usual?.roll, now.step),
      html(`<span class="faint small">${plain ? '' : '<i class="fc-key now"></i>this feel <i class="fc-key usual"></i>as it comes · '}flown at ${Math.round(speed * 3.6)} km/h by the flight in the app</span>`),
      ...(now.wild ? [html('<div class="notice warn"><div>Hands off it doesn\'t stay level like this. Give the computer more to do, or move the balance point forward.</div></div>')] : []));
  };
  host.refresh = () => { if (!seen) return; clearTimeout(wait); wait = setTimeout(draw, 250); };
  host.addEventListener('click', e => { const b = e.target.closest('[data-at]'); if (!b) return; at = b.dataset.at; host.querySelectorAll('[data-at]').forEach(o => o.setAttribute('aria-pressed', o === b)); draw(); });
  const eye = new IntersectionObserver(list => { if (list.some(i => i.isIntersecting)) { seen = true; eye.disconnect(); draw(); } }); eye.observe(host);
  return host;
}
