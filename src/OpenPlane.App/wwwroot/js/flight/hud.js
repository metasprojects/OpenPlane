// The numbers and lines over the flight: speed, height, where the nose and the path point, engine and fuel, and warnings.
const DEG = 180 / Math.PI, INK = '#f2fbf4', DIM = 'rgba(242,251,244,.92)', WARN = '#ffb02e', BAD = '#ff5a4a';

export function makeHud(canvas) {
  const x = canvas.getContext('2d'); let w = 1, h = 1, k = 1;
  const text = (s, a, b, size, align = 'left', color = INK, weight = 600) => { x.font = `${weight} ${size}px "JetBrains Mono", Consolas, monospace`; x.textAlign = align; x.textBaseline = 'middle'; x.lineJoin = 'round'; x.lineWidth = size > 20 ? 4 : 3; x.strokeStyle = 'rgba(8,16,26,.5)'; x.strokeText(s, a, b); x.fillStyle = color; x.fillText(s, a, b); };
  const path = (pts, color = INK, width = 2, dash) => { for (const [c, l] of [['rgba(0,0,0,.35)', width + 2], [color, width]]) { x.beginPath(); pts.forEach(([a, b], i) => i ? x.lineTo(a, b) : x.moveTo(a, b)); x.setLineDash(dash || []); x.strokeStyle = c; x.lineWidth = l; x.stroke(); } x.setLineDash([]); };
  const circle = (a, b, r, color = INK, width = 2) => { for (const [c, l] of [['rgba(0,0,0,.35)', width + 2], [color, width]]) { x.beginPath(); x.arc(a, b, r, 0, 7); x.strokeStyle = c; x.lineWidth = l; x.stroke(); } };
  return {
    size(W, H, ratio) { w = W; h = H; k = ratio; canvas.width = Math.round(W * k); canvas.height = Math.round(H * k); },
    /** @param at (world direction [n, e, d]) => [x, y] on the screen, or null when it lies behind */
    draw(f, { at, unit = 'km/h', lines = true, mouse = null, hint = '', quiet = false, arms = null, fall = null, aims = [] }) {
      x.setTransform(k, 0, 0, k, 0, 0); x.clearRect(0, 0, w, h); const mid = w / 2, side = Math.min(mid - 90, 400), row = h / 2;
      // ---- pitch lines, and where it points and goes
      if (lines && !quiet) {
        const flat = Math.atan2(f.v[1], f.v[0]), useful = Math.hypot(f.v[0], f.v[1]) > 3 ? flat : f.heading;
        for (let p = -80; p <= 80; p += 10) {
          const c = Math.cos(p / DEG), s = -Math.sin(p / DEG), half = p === 0 ? 0.13 : 0.075, a = at([c * Math.cos(useful - half), c * Math.sin(useful - half), s]), b = at([c * Math.cos(useful + half), c * Math.sin(useful + half), s]);
          if (!a || !b || Math.max(a[1], b[1]) < 90 || Math.min(a[1], b[1]) > h - 110) continue;
          x.globalAlpha = p === 0 ? 0.85 : 0.5; path([a, b], INK, p === 0 ? 1.8 : 1.4, p < 0 ? [8, 6] : null); if (p) text(String(p), b[0] + 9, b[1], 12, 'left', DIM, 500); x.globalAlpha = 1;
        }
        const nose = at(f.nose), way = f.speed > 8 ? at(f.v.map(v => v / f.speed)) : null;
        if (nose) { const [a, b] = nose; path([[a - 16, b], [a - 6, b], [a, b + 6], [a + 6, b], [a + 16, b]], INK, 2); }
        if (way) { const [a, b] = way; circle(a, b, 7); path([[a - 17, b], [a - 7, b]]); path([[a + 7, b], [a + 17, b]]); path([[a, b - 7], [a, b - 14]]); }
      }
      // ---- what there is to aim at
      x.globalAlpha = 0.8; for (const a of aims) if (a) path([[a[0] - 8, a[1] - 8], [a[0] + 8, a[1] - 8], [a[0] + 8, a[1] + 8], [a[0] - 8, a[1] + 8], [a[0] - 8, a[1] - 9]], INK, 1.4); x.globalAlpha = 1;
      // ---- where a bomb would come down if it left now: a line from the way it flies to the place on the ground
      if (fall && lines) { const way = f.speed > 8 ? at(f.v.map(v => v / f.speed)) : null, [a, b] = fall; if (way) path([way, fall], DIM, 1.4); circle(a, b, 9, INK, 1.8); path([[a - 15, b], [a + 15, b]], INK, 1.6); path([[a, b - 15], [a, b + 15]], INK, 1.6); }
      if (mouse) { circle(mid + mouse[0] * h * 0.3, row - mouse[1] * h * 0.3, 11, WARN, 2); circle(mid, row, 3, DIM, 1.4); }
      // ---- speed on the left, height on the right (a cockpit that shows them itself does without)
      if (!quiet) {
      const speed = unit === 'km/h' ? f.speed * 3.6 : f.speed * 1.94384, L = mid - side, R = mid + side;
      text(String(Math.round(speed)), L, row - 26, 34, 'right'); text(unit, L + 8, row - 21, 13, 'left', DIM, 500);
      text(`Mach ${f.mach.toFixed(2)}`, L, row + 8, 15, 'right', DIM, 500); text(`${f.g.toFixed(1)} g`, L, row + 32, 19, 'right', f.g > f.n.g_most * 0.97 ? WARN : INK); if (f.mostG > 1.5) text(`most ${f.mostG.toFixed(1)}`, L + 8, row + 33, 12, 'left', DIM, 500);
      text(`${(f.alpha * DEG).toFixed(0)}° to the wind`, L, row + 57, 14, 'right', f.stalled ? BAD : f.alpha > f.n.alpha_limit * 0.93 ? WARN : DIM, 500);
      const high = Math.max(0, f.height), climb = -f.v[2];
      text(high.toLocaleString('en-US', { maximumFractionDigits: 0 }), R, row - 26, 34, 'left'); text('m', R - 8, row - 21, 13, 'right', DIM, 500);
      text(`${climb >= 0.5 ? '▲' : climb <= -0.5 ? '▼' : ' '} ${Math.abs(climb).toFixed(0)} m/s`, R, row + 8, 15, 'left', DIM, 500); if (f.above < 1500) text(`${Math.max(0, f.above - f.sits).toFixed(0)} m over the ground`, R, row + 32, 14, 'left', f.above < 60 && climb < -8 ? BAD : DIM, 500);
      // ---- the way it heads, along the top
      const head = (f.heading * DEG + 360) % 360, top = 84; x.save(); x.beginPath(); x.rect(mid - 170, top - 26, 340, 48); x.clip();
      for (let d = Math.ceil((head - 40) / 10) * 10; d <= head + 40; d += 10) { const a = mid + (d - head) * 4.2, n = ((d % 360) + 360) % 360, name = { 0: 'N', 90: 'E', 180: 'S', 270: 'W' }[n]; path([[a, top + 8], [a, top + (n % 30 ? 13 : 17)]], DIM, 1.4); if (n % 30 === 0) text(name || String(n / 10).padStart(2, '0'), a, top - 6, name ? 16 : 13, 'center', name ? INK : DIM); }
      x.restore(); path([[mid - 6, top + 26], [mid, top + 19], [mid + 6, top + 26]], INK, 2);
      // ---- engine, fuel, wheels
      const y = h - 44, burner = f.engines.some(e => e.e.wet), t = f.stick.throttle, left = mid - 150; x.fillStyle = 'rgba(0,0,0,.35)'; x.fillRect(left - 1, y - 7, 302, 14); x.fillStyle = 'rgba(242,251,244,.9)'; const cut = burner ? 0.9 : 1; x.fillRect(left, y - 6, 300 * Math.min(t, cut), 12); if (t > cut) { x.fillStyle = '#ff8a3a'; x.fillRect(left + 300 * cut, y - 6, 300 * (t - cut), 12); } if (burner) path([[left + 270, y - 10], [left + 270, y + 10]], INK, 1.5);
      text(burner && t > 0.9 ? 'Afterburner' : `Throttle ${Math.round(Math.min(1, t / cut) * 100)} %`, left, y - 21, 14, 'left', burner && t > 0.9 ? '#ffb27a' : INK, 500);
      const share = f.n.fuel_kg > 0 ? f.fuel / f.n.fuel_kg : 1, min = f.burn > 1e-6 ? f.fuel / f.burn / 60 : 0; text(f.n.fuel_kg > 0 ? `Fuel ${Math.round(share * 100)} %${min > 0 && min < 600 ? `, ${min < 10 ? min.toFixed(1) : Math.round(min)} min` : ''}` : '', left + 300, y - 21, 14, 'right', share < 0.1 ? BAD : INK, 500);
      const state = [f.n.wheels_up && (f.pos.gear > 0.99 ? 'Wheels down' : f.pos.gear > 0.01 ? 'Wheels moving' : ''), f.pos.brake > 0.05 && 'Airbrake', arms?.doors > 0.02 && 'Bay doors open', f.stick.wheelBrake > 0 && f.onGround && 'Brakes'].filter(Boolean).join('   '); if (state) text(state, mid, y + 22, 13, 'center', DIM, 500);
      }
      // ---- the weapon that is picked, and how many are left
      if (arms) { const g = arms.now, left = arms.left(g), b = h - 44, a = mid + 190; if (left) { text(g.name, a, b - 21, 16, 'left'); text(`${left} left`, a, b + 1, 15, 'left', INK, 500); } else text('All weapons used', a, b - 21, 16, 'left', DIM); if (arms.range) text(`${arms.range.hits} of ${arms.range.all.length} hit`, a, b + 22, 15, 'left', INK, 500); }
      // ---- warnings
      let say = '', color = BAD; if (f.crashed) say = ''; else if (f.torn) say = `${f.torn.why} R starts again.`; else if (f.stalled && !f.onGround) say = 'Too slow or pulling too hard: push the stick'; else if (!f.onGround && f.v[2] > 6 && f.above - f.sits < f.v[2] * 5) say = 'Pull up'; else if (f.fuel <= 0 && f.n.fuel_kg > 0) say = 'Out of fuel'; else if (arms?.says) { say = arms.says; color = WARN; } else if (!f.onGround && f.n.wheels_up && f.pos.gear > 0.5 && f.speed > f.n.expected.stall * 2.2) { say = 'Wheels are still down'; color = WARN; } else if (hint) { say = hint; color = INK; }
      if (say) text(say, mid, h - 116, 18, 'center', color);
    },
  };
}
