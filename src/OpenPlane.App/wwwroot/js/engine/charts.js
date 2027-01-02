// The test stand's three charts, drawn as plain SVG in the app's own colours.
import { fmt, html } from '../ui.js';

const W = 446, H = 190, L = 42, B = 166, T = 14;
const card = (title, sub, svg) => html(`<figure class="ew-chart"><figcaption><b>${title}</b><span>${sub}</span></figcaption><svg viewBox="0 0 ${W} ${H}" role="img" aria-label="${title}: ${sub}">${svg}</svg></figure>`);
const line = (pts, X, Y, c) => `<path d="${pts.map(([a, b], i) => `${i ? 'L' : 'M'}${X(a).toFixed(1)} ${Y(b).toFixed(1)}`).join('')}" fill="none" stroke="${c}" stroke-width="2.2" stroke-linejoin="round"/>`;
/** Round steps for an axis from 0 to about a value. */
export function ticks(most, count = 3) {
  const raw = Math.max(1e-6, most) / count, p = 10 ** Math.floor(Math.log10(raw)), step = [1, 2, 2.5, 5, 10].find(k => k * p >= raw * 0.999) * p, n = Math.ceil(most / step - 1e-9);
  return Array.from({ length: n + 1 }, (_, i) => +(i * step).toPrecision(6));
}
const grid = (vals, Y, to) => vals.map(v => `<path class="g" d="M${L} ${Y(v)}H${to}"/><text x="${L - 7}" y="${Y(v) + 4}" text-anchor="end">${v.toLocaleString('en-US')}</text>`).join('');

/** Most thrust at every speed, one line for each height, and a dot where the engine runs now. */
export function speedChart(ran, run, wet) {
  const to = 352, runs = ran.lines.map(l => { const n = l.thrust_kn.findIndex(t => t == null); return n < 0 ? l.thrust_kn : l.thrust_kn.slice(0, n); }), all = runs.flat(), marks = ticks(Math.max(...all, ran.now.thrust_kn, 0.1)), top = marks[marks.length - 1], end = ran.speeds[ran.speeds.length - 1];
  const X = v => L + (to - L) * v / end, Y = v => B - (B - T) * Math.max(0, v) / top, colours = ['#B9D6F8', '#86B6EF', '#5B9BE6', '#3B6FAE'], names = h => h ? `${fmt(h / 1000, 0)} km` : 'Ground';
  // (A line ends where the air gets too hot for the engine.) The names keep clear of each other.
  const ends = ran.lines.map((l, i) => ({ i, y: Y(runs[i][runs[i].length - 1] ?? 0) })).sort((a, b) => a.y - b.y); ends.forEach((e, k) => { if (k) e.y = Math.max(e.y, ends[k - 1].y + 15); });
  for (let k = ends.length - 1, low = B + 4; k >= 0; k--) { ends[k].y = Math.min(ends[k].y, low); low = ends[k].y - 15; }
  const x = X(Math.min(end, run.mach)), y = Y(ran.now.thrust_kn), flip = x > 250;
  return card('Thrust at every speed', `kN${wet ? ' with afterburner' : ' at full throttle'}, by Mach number`, grid(marks, Y, to) + [0, 0.5, 1, 1.5, 2].map(v => `<text x="${X(v)}" y="${B + 18}" text-anchor="middle">${v}</text>`).join('')
    + ran.lines.map((l, i) => line(runs[i].map((t, k) => [ran.speeds[k], t]), X, Y, colours[i]) + `${runs[i].length && runs[i].length < ran.speeds.length ? `<path class="end" stroke="${colours[i]}" d="M${X(ran.speeds[runs[i].length - 1])} ${Y(runs[i][runs[i].length - 1]) - 5}v10"/>` : ''}<text class="t" x="${X(ran.speeds[Math.max(0, runs[i].length - 1)]) + 8}" y="${ends.find(e => e.i === i).y + 4}">${names(l.height_m)}</text>`).join('')
    + `<circle cx="${x}" cy="${y}" r="5.5" class="dot"/><text class="t halo" x="${x + (flip ? -9 : 9)}" y="${Math.max(12, y - 9)}" text-anchor="${flip ? 'end' : 'start'}">you are here</text>`);
}

/** Engine speed after the throttle is pushed from idle to full. */
export function answerChart(made) {
  const s = made.numbers.spool_s, idle = made.made.idle * 100, marks = ticks(s + 1.6, 4), end = marks[marks.length - 1], to = 424, X = v => L + (to - L) * v / end, Y = v => B - (B - T) * v / 100;
  const at = t => t < 1 ? idle : 100 - (100 - idle) * (1 - Math.min(1, (t - 1) / s)) ** 2.2, late = X(1 + s) > 330;
  return card('How quickly it answers', 'Engine speed in %, by seconds', grid([0, 50, 100], Y, to) + marks.map(v => `<text x="${X(v)}" y="${B + 18}" text-anchor="middle">${v}</text>`).join('') + line(Array.from({ length: 81 }, (_, i) => [i / 80 * end, at(i / 80 * end)]), X, Y, '#5B9BE6')
    + `<path class="d" d="M${X(1)} ${T}V${B}M${X(1 + s)} ${T}V${B}"/><text class="t halo" x="${X(1) + 7}" y="${B - 8}">throttle pushed</text><text class="t halo" x="${X(1 + s) + (late ? -7 : 7)}" y="${B - 30}" text-anchor="${late ? 'end' : 'start'}">full after ${fmt(s, 1)} s</text>`);
}

/** How hot the gas is behind each piece, now. */
export function heatChart(p, made) {
  const bars = [...(made.made.fan_stages ? [['Fan', p.fan_c]] : []), ['Comp.', p.compressor_c], ['Burner', p.turbine_c], ['Turbine', p.behind_turbine_c], [p.afterburner ? 'Afterb.' : 'Exhaust', p.exhaust_c]];
  const Y = v => B - (B - T - 8) * Math.max(0, v) / 2000, w = 54, gap = (424 - L - 10) / bars.length;
  return card('Heat through the engine', 'Gas temperature in °C after each part', grid([0, 1000, 2000], Y, 424) + bars.map(([n, v], i) => { const x = L + 10 + gap * i + (gap - w) / 2, y = Math.min(B - 4, Y(v)); return `<path d="M${x} ${B}V${y + 4}q0 -4 4 -4h${w - 8}q4 0 4 4V${B}z" fill="#5B9BE6"/><text class="t" x="${x + w / 2}" y="${y - 6}" text-anchor="middle">${fmt(v, 0)}</text><text x="${x + w / 2}" y="${B + 18}" text-anchor="middle">${n}</text>`; }).join(''));
}

/** A propeller engine's power at every height, with a dot where it runs now. */
export function heightChart(ran, run) {
  const to = 424, marks = ticks(Math.max(...ran.power_kw, 1)), top = marks[marks.length - 1], end = ran.heights[ran.heights.length - 1], X = v => L + (to - L) * v / end, Y = v => B - (B - T) * v / top;
  const i = Math.min(ran.heights.length - 1, Math.round(run.height_m / (ran.heights[1] || 1))), x = X(run.height_m), y = Y(ran.power_kw[i]), flip = x > 270;
  return card('Power at every height', 'kW at full throttle, by height in km', grid(marks, Y, to) + [0, 2, 4, 6, 8, 10, 12].map(v => `<text x="${X(v * 1000)}" y="${B + 18}" text-anchor="middle">${v}</text>`).join('')
    + line(ran.heights.map((h, k) => [h, ran.power_kw[k]]), X, Y, '#5B9BE6') + `<circle cx="${x}" cy="${y}" r="5.5" class="dot"/><text class="t halo" x="${x + (flip ? -9 : 9)}" y="${Math.max(12, y - 9)}" text-anchor="${flip ? 'end' : 'start'}">you are here</text>`);
}
/** Its pull at every speed, one line for each height. */
export function pullChart(ran, run) {
  const to = 352, marks = ticks(Math.max(...ran.lines.flatMap(l => l.thrust_kn), 0.05)), top = marks[marks.length - 1], end = ran.speeds[ran.speeds.length - 1], X = v => L + (to - L) * v / end, Y = v => B - (B - T) * Math.max(0, v) / top, colours = ['#B9D6F8', '#86B6EF', '#5B9BE6', '#3B6FAE'];
  const ends = ran.lines.map((l, i) => ({ i, y: Y(l.thrust_kn[l.thrust_kn.length - 1]) })).sort((a, b) => a.y - b.y); for (let k = ends.length - 1, low = B + 4; k >= 0; k--) { ends[k].y = Math.min(ends[k].y, low); low = ends[k].y - 15; }
  const x = X(run.speed_ms), y = Y(ran.now.thrust_kn), flip = x > 250;
  return card('Pull at every speed', 'kN at full throttle, by km/h', grid(marks, Y, to) + [0, 200, 400, 600, 800].map(v => `<text x="${X(v / 3.6)}" y="${B + 18}" text-anchor="middle">${v}</text>`).join('')
    + ran.lines.map((l, i) => line(l.thrust_kn.map((t, k) => [ran.speeds[k], t]), X, Y, colours[i])).join('') + ends.map(e => `<text class="t" x="${to + 8}" y="${e.y + 4}" fill="${colours[e.i]}">${ran.lines[e.i].height_m ? `${fmt(ran.lines[e.i].height_m / 1000, 0)} km` : 'Ground'}</text>`).join('')
    + `<circle cx="${x}" cy="${y}" r="5.5" class="dot"/><text class="t halo" x="${x + (flip ? -9 : 9)}" y="${Math.max(12, y - 9)}" text-anchor="${flip ? 'end' : 'start'}">you are here</text>`);
}
/** A ramjet's thrust at every speed, one line for each height. */
export function ramChart(ran, run) {
  const to = 352, marks = ticks(Math.max(...ran.lines.flatMap(l => l.thrust_kn), 0.05)), top = marks[marks.length - 1], end = ran.speeds[ran.speeds.length - 1], X = v => L + (to - L) * v / end, Y = v => B - (B - T) * v / top, colours = ['#B9D6F8', '#86B6EF', '#5B9BE6', '#3B6FAE'];
  const ends = ran.lines.map((l, i) => ({ i, y: Y(l.thrust_kn[l.thrust_kn.length - 1]) })).sort((a, b) => a.y - b.y); for (let k = ends.length - 1, low = B + 4; k >= 0; k--) { ends[k].y = Math.min(ends[k].y, low); low = ends[k].y - 15; }
  const x = X(Math.min(end, run.mach)), y = Y(ran.now.thrust_kn), flip = x > 250;
  return card('Thrust at every speed', 'kN at full throttle, by Mach number', grid(marks, Y, to) + [0, 1, 2, 3, 4].map(v => `<text x="${X(v)}" y="${B + 18}" text-anchor="middle">${v}</text>`).join('')
    + ran.lines.map((l, i) => line(l.thrust_kn.map((t, k) => [ran.speeds[k], t]), X, Y, colours[i])).join('') + ends.map(e => `<text class="t" x="${to + 8}" y="${e.y + 4}">${ran.lines[e.i].height_m ? `${fmt(ran.lines[e.i].height_m / 1000, 0)} km` : 'Ground'}</text>`).join('')
    + `<circle cx="${x}" cy="${y}" r="5.5" class="dot"/><text class="t halo" x="${x + (flip ? -9 : 9)}" y="${Math.max(12, y - 9)}" text-anchor="${flip ? 'end' : 'start'}">you are here</text>`);
}
/** A rocket's thrust at every height. */
export function rocketChart(ran, run) {
  const to = 424, marks = ticks(Math.max(...ran.thrust_kn, 0.05)), top = marks[marks.length - 1], end = ran.heights[ran.heights.length - 1], X = v => L + (to - L) * v / end, Y = v => B - (B - T) * v / top, x = X(Math.min(end, run.height_m)), y = Y(ran.now.thrust_kn), flip = x > 270;
  return card('Thrust at every height', 'kN at full throttle, by height in km', grid(marks, Y, to) + [0, 5, 10, 15, 20, 25, 30].map(v => `<text x="${X(v * 1000)}" y="${B + 18}" text-anchor="middle">${v}</text>`).join('')
    + line(ran.heights.map((h, k) => [h, ran.thrust_kn[k]]), X, Y, '#5B9BE6') + `<circle cx="${x}" cy="${y}" r="5.5" class="dot"/><text class="t halo" x="${x + (flip ? -9 : 9)}" y="${Math.min(B - 8, y + 20)}" text-anchor="${flip ? 'end' : 'start'}">you are here</text>`);
}
