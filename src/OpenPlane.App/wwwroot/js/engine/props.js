// The engine builder for engines with a propeller: easy questions, every part, and a test stand. The same window as the jets' (workspace.js).
import { api } from '../api.js';
import { icon } from '../icons.js';
import { confirmDialog, esc, fmt, html, modal, showError, toast } from '../ui.js';
import { engineStage } from './stage.js';
import { buildProp, propAnchor, propParts } from './propcut.js';
import { choices, slider, titled } from './controls.js';
import { kindOf, openShelf } from './shelf.js';
import { kindQuestion } from './fast.js';
import { heightChart, pullChart } from './charts.js';

const USES = { piston: [['fighter', 'Fighter'], ['light', 'Light plane'], ['trainer', 'Trainer'], ['cargo', 'Cargo'], ['racer', 'Racer']], turboprop: [['trainer', 'Trainer'], ['cargo', 'Cargo'], ['light', 'Light plane'], ['fighter', 'Attack plane']], electric: [['light', 'Light plane'], ['trainer', 'Trainer'], ['racer', 'Racer'], ['cargo', 'Cargo']] };
const LAYOUTS = [['v', 'V'], ['line', 'In a line'], ['radial', 'Star'], ['flat', 'Flat']], COUNTS = { v: [8, 12, 16], line: [4, 6, 8], radial: [5, 7, 9, 14, 18, 28], flat: [2, 4, 6, 8] };
const BLOWERS = [['none', 'None'], ['geared', 'One speed'], ['two-speed', 'Two speeds'], ['slipping', 'As much as needed'], ['turbo', 'Turbo']];
const LOOKS = [['cut', 'Cut open'], ['outside', 'Outside'], ['running', 'Running']];
const POWER = { piston: { fighter: [300, 2200], light: [30, 330], trainer: [60, 700], cargo: [200, 2600], racer: [300, 3000] }, turboprop: { trainer: [350, 1300], cargo: [500, 9000], light: [200, 900], fighter: [700, 5000] }, electric: { light: [10, 250], trainer: [30, 300], racer: [30, 700], cargo: [60, 2500] } };
const YEARS = { piston: [1915, 2020], turboprop: [1950, 2025], electric: [1995, 2030] };
const FIRST = { piston: { kind: 'piston', use: 'fighter', power_kw: 1100, high: 0.6, year: 1943 }, turboprop: { kind: 'turboprop', use: 'trainer', power_kw: 820, high: 0.4, year: 1990 }, electric: { kind: 'electric', use: 'light', power_kw: 80, high: 0, year: 2020 } };
const hp = kw => fmt(kw * 1.341, 0), kwText = v => `${fmt(v, v < 100 ? 1 : 0)} kW`, C = k => `${fmt(k - 273.15, 0)} °C`, cm = m => m >= 1 ? `${fmt(m, 2)} m` : `${fmt(m * 100, 1)} cm`;
const clamp = (v, a, b) => Math.max(a, Math.min(b, v)), R = (v, d = 2) => +(+v).toFixed(d);

/**
 * Opens it. Resolves with { design, ask, name, numbers, made } to put in the plane, { other: 'jet' } when a jet is wanted after all, or null.
 * @param o.design, o.ask what was made here before; o.kind what to begin with; o.power (kW) the plane's engine has now; o.plane { massKg, fuelKg, count }
 */
export async function openPropBuilder({ design = null, ask = null, name = 'Engine', kind = 'piston', power = 0, plane = null, kept = null } = {}) {
  let stage = null, leave = null;
  const result = await modal(close => {
    const first = k => { const f = { ...FIRST[k] }; if (power > 0) { const uses = POWER[k]; f.use = USES[k].map(u => u[0]).find(u => power >= uses[u][0] && power <= uses[u][1]) || f.use; f.power_kw = clamp(R(power, 0), ...uses[f.use]); } return f; };
    const s = { ask: design ? ask : first(kind), design, mode: design && !ask ? 'full' : 'simple', look: 'cut', part: 'cylinders', made: null, what: null, ran: null, run: { height_m: 0, speed_ms: 0, throttle: 1 }, safe: null, kept };
    const root = html(`<div class="ew">
      <div class="ew-bar"><button type="button" class="btn" data-do="back">‹ Back to plane</button><input class="ew-name" aria-label="Engine name" maxlength="40" value="${esc(name)}"><button type="button" class="btn" data-do="save" title="Keep this engine for other planes">Save</button><button type="button" class="btn" data-do="shelf" title="Engines you saved, ready-made ones, and files from friends">My engines</button><span class="faint ew-kind"></span>
        <span class="ew-seg" role="group" aria-label="View">${[['simple', 'Simple'], ['full', 'Full'], ['stand', 'Test stand']].map(([id, t]) => `<button type="button" data-mode="${id}">${t}</button>`).join('')}</span>
        <button type="button" class="btn primary" data-do="use">Put in my plane</button></div>
      <div class="ew-mid"><div class="ew-side ew-left"></div><div class="ew-centre"><div class="ew-stage"></div><span class="ew-seg ew-looks" role="group" aria-label="How to show the engine">${LOOKS.map(([id, t]) => `<button type="button" data-look="${id}">${t}</button>`).join('')}</span><div class="ew-say"></div></div><div class="ew-side ew-right" hidden></div></div>
      <div class="ew-graphs"></div><div class="ew-nums" aria-live="polite"></div></div>`);
    const $ = q => root.querySelector(q), left = $('.ew-left'), right = $('.ew-right');

    let busy = false, again = false;
    async function work() {
      if (busy) { again = true; return; }
      busy = true;
      try {
        do {
          again = false;
          const easy = s.ask && s.mode === 'simple', made = await api.post('/api/engines/prop', easy ? { ask: s.ask } : { design: s.design });
          if (!root.isConnected && stage) return;
          s.made = made; if (easy) s.design = made.design; s.safe ??= JSON.stringify(made.design);
          s.what = s.mode === 'full' ? await whatIf() : null;
          if (s.mode === 'stand') s.ran = await api.post('/api/engines/prop/run', { design: s.design, ...s.run });
          results();
        } while (again);
      } catch (e) { showError(e); } finally { busy = false; }
    }
    const edit = (change, anew = false) => { s.design = { ...s.design }; change(s.design); s.ask = null; work().then(() => { if (anew && s.mode === 'full') full(); }); };

    function simple() {
      if (!s.ask) {
        const e = html(`<div class="ew-q"><h4>You changed this engine part by part</h4><p class="faint">The easy questions would start it over. Carry on in Full, or start a new one here.</p><div class="ew-choices"><button type="button" data-go="full">Carry on in Full</button><button type="button" data-go="new">Start over</button></div></div>`);
        e.addEventListener('click', ev => { const b = ev.target.closest('[data-go]'); if (!b) return; if (b.dataset.go === 'full') mode('full'); else { const k = s.design.kind; s.ask = { ...first(k), power_kw: clamp(R(s.made.numbers.power_kw, 0), ...POWER[k][first(k).use]) }; sides(); work(); } });
        left.replaceChildren(kindChoice(), e); right.hidden = true; return;
      }
      const a = s.ask, [lo, hi] = POWER[a.kind][a.use], set = (k, v) => { s.ask = { ...s.ask, [k]: v }; work(); }, [y0, y1] = YEARS[a.kind];
      left.replaceChildren(kindChoice(),
        choices('What is it for?', USES[a.kind], a.use, v => { s.ask = { ...s.ask, use: v, layout: undefined, power_kw: clamp(s.ask.power_kw, ...POWER[a.kind][v]) }; sides(); work(); }),
        titled('How strong?', slider({ label: 'Power at take-off', value: a.power_kw, min: lo, max: hi, step: hi > 1500 ? 10 : hi > 400 ? 5 : 1, show: v => `${fmt(v, 0)} kW (${hp(v)} hp)`, on: v => set('power_kw', v) })),
        ...(a.kind === 'piston' ? [titled('Low or high?', slider({ label: '', value: a.high, min: 0, max: 1, step: 0.02, ends: ['Strongest near the ground', 'Strongest up high'], on: v => set('high', v) })), choices('Cylinders stand', [['auto', 'Pick it for me'], ...LAYOUTS], a.layout ?? 'auto', v => set('layout', v === 'auto' ? undefined : v))] : []),
        titled('How modern?', slider({ label: 'Made in', value: clamp(a.year, y0, y1), min: y0, max: y1, step: a.kind === 'piston' ? 1 : 5, show: v => String(v), hint: a.kind === 'piston' ? 'Fuel, blowers and cylinders got better every year up to 1950.' : 'Newer ones are lighter and burn less.', on: v => set('year', v) })));
      right.hidden = true;
    }
    const kindChoice = () => kindQuestion(s.ask?.kind || s.design.kind, async v => {
      if (!FIRST[v]) { if (await sure()) close({ other: v }); else sides(); return; }
      if (v === (s.ask?.kind || s.design?.kind)) return; s.ask = first(v); s.part = propParts({ kind: v })[1]; if (s.mode !== 'simple') s.mode = 'simple'; marks(); sides(); work();
    });

    const pct = v => `${fmt(v * 100, 0)} %`;
    const PARTS = {
      propeller: { name: 'Propeller', note: () => `${s.design.blades} blades`, text: 'Pushes the air back. A wide one pulls harder at low speed; more blades take more power without growing.',
        fields: (d, m) => [slider({ label: 'Width', value: d.prop_m, min: 0.3, max: 6.5, step: 0.05, show: cm, hint: m.made.tip_ms > 285 ? `Its tips go ${fmt(m.made.tip_ms, 0)} m/s: near the speed of sound they only make noise.` : `Its tips go ${fmt(m.made.tip_ms, 0)} m/s.`, on: v => edit(x => { x.prop_m = v; }) }),
          slider({ label: 'Blades', value: d.blades, min: 2, max: 8, step: 1, show: v => String(v), on: v => edit(x => { x.blades = v; }) }),
          slider({ label: 'Its turns for one of the engine', value: d.kind === 'piston' ? m.made.gear : d.gear ?? 1, min: 0.05, max: 1, step: 0.01, show: v => fmt(v, 2), hint: `It turns ${fmt(m.made.prop_rpm, 0)} times a minute.`, auto: d.gear == null ? null : () => edit(x => { x.gear = null; }, true), on: v => edit(x => { x.gear = v; }) })],
        step: ['If it were 20 cm wider', d => { d.prop_m = R(d.prop_m + 0.2); }] },
      cylinders: { name: 'Cylinders', note: () => `${s.design.cylinders}`, text: 'Where the fuel burns and pushes the pistons down. More room in them gives more power and more weight.',
        fields: (d, m) => [choices('How they stand', LAYOUTS, d.layout, v => edit(x => { x.layout = v; x.cylinders = COUNTS[v].reduce((a, b) => Math.abs(b - x.cylinders) < Math.abs(a - x.cylinders) ? b : a); x.liquid = null; }, true)),
          choices('How many', COUNTS[d.layout].map(n => [n, String(n)]), d.cylinders, v => edit(x => { x.cylinders = v; })),
          slider({ label: 'How wide each is', value: d.bore_m, min: 0.05, max: 0.18, step: 0.001, show: cm, hint: `${fmt(m.made.swept_l, 1)} litres in all.`, on: v => edit(x => { x.bore_m = v; }) }),
          slider({ label: 'How far its piston goes', value: d.stroke_m, min: 0.05, max: 0.2, step: 0.001, show: cm, on: v => edit(x => { x.stroke_m = v; }) }),
          slider({ label: 'Turns a minute', value: d.rpm, min: 1200, max: Math.round(Math.min(8000, 22 * 30 / d.stroke_m) / 50) * 50, step: 50, show: v => fmt(v, 0), hint: `Its pistons go ${fmt(d.rpm * d.stroke_m / 30, 1)} m/s; past 15 they wear fast.`, on: v => edit(x => { x.rpm = v; }) }),
          choices('Cooled by', [['auto', 'Pick it for me'], [true, 'Liquid'], [false, 'Air']], d.liquid ?? 'auto', v => edit(x => { x.liquid = v === 'auto' ? null : v; }))],
        step: ['If each were 5 mm wider', d => { d.bore_m = R(d.bore_m + 0.005, 4); }] },
      squeeze: { name: 'Heads', note: () => `${fmt(s.design.squeeze, 1)} to 1`, text: 'How much a cylinder squeezes its air before it burns. More squeeze gets more out of the fuel, up to what the fuel can stand.',
        fields: d => [slider({ label: 'Squeeze', value: d.squeeze, min: 4.5, max: 11, step: 0.1, show: v => `${fmt(v, 1)} to 1`, hint: d.squeeze > 7.6 && d.boost > 1.35 ? 'With this much boost such a squeeze needs very good fuel.' : 'Old engines had 5 to 7, light planes today 7 to 9.', on: v => edit(x => { x.squeeze = v; }) }),
          slider({ label: 'Made in', value: d.year, min: 1915, max: 2020, step: 1, show: v => String(v), on: v => edit(x => { x.year = v; }) })],
        step: ['If it squeezed half a step more', d => { d.squeeze = R(d.squeeze + 0.5, 1); }] },
      blower: { name: 'Blower', note: () => s.design.blower === 'none' ? 'none' : `${fmt(s.design.boost, 2)} atm`, text: 'Presses more air into the cylinders, so the engine keeps its power where the air is thin.',
        fields: d => [choices('Kind', BLOWERS, d.blower, v => edit(x => { x.blower = v; if (v !== 'none' && !(x.boost > 1.05)) { x.boost = 1.4; x.boost_to_m = 4000; } }, true)),
          ...(d.blower === 'none' ? [] : [slider({ label: 'Pressure', value: d.boost, min: 1, max: 3, step: 0.02, show: v => `${fmt(v, 2)} atm`, hint: 'Ordinary air is 1. The best warbirds had 2 to 2.5.', on: v => edit(x => { x.boost = v; }) }),
            slider({ label: 'Holds it up to', value: d.boost_to_m, min: 0, max: 12000, step: 100, show: v => `${fmt(v, 0)} m`, hint: 'Higher takes a bigger blower, which costs power down low.', on: v => edit(x => { x.boost_to_m = v; }) }), choices('Cool the blown air first', [[true, 'Yes'], [false, 'No']], d.charge_cooler, v => edit(x => { x.charge_cooler = v; }))])],
        step: [() => s.design.blower === 'none' ? 'With one' : 'With a tenth more pressure', d => { if (d.blower === 'none') { d.blower = 'geared'; d.boost = 1.4; d.boost_to_m = 3000; } else d.boost = R(d.boost * 1.1); }] },
      gear: { name: 'Gearbox', note: m => `${fmt(m.made.prop_rpm, 0)} a minute`, text: 'A turbine spins far too fast for a propeller. The gearbox slows it down ten times and more.',
        fields: (d, m) => [html(`<p class="faint">The propeller turns ${fmt(m.made.prop_rpm, 0)} times a minute, picked so that its tips stay slower than sound. Change the propeller to change it.</p>`)], step: ['If the propeller were 20 cm wider', d => { d.prop_m = R(d.prop_m + 0.2); }] },
      air: { name: 'Compressor', note: () => `${fmt(s.design.airflow_kg_s, 1)} kg/s`, text: 'Swallows the air and squeezes it. More air is more power; more squeeze burns less fuel.',
        fields: d => [slider({ label: 'Air through it', value: d.airflow_kg_s, min: 0.8, max: 60, step: 0.1, show: v => `${fmt(v, 1)} kg/s`, on: v => edit(x => { x.airflow_kg_s = v; }) }), slider({ label: 'Squeeze', value: d.pressure, min: 4, max: 32, step: 0.5, show: v => `× ${fmt(v, 1)}`, on: v => edit(x => { x.pressure = v; }) })],
        step: ['If it swallowed a tenth more air', d => { d.airflow_kg_s = R(d.airflow_kg_s * 1.1); }] },
      heat: { name: 'Burner and turbine', note: () => C(s.design.turbine_k), text: 'The hot gas turns the turbine, and nearly all of its push goes into the propeller.',
        fields: d => [slider({ label: 'Most heat', value: d.turbine_k, min: 1050, max: 1800, step: 10, show: C, on: v => edit(x => { x.turbine_k = v; }) }), slider({ label: 'Made in', value: d.year, min: 1945, max: 2030, step: 1, show: v => String(v), on: v => edit(x => { x.year = v; }) })],
        step: ['If it burned 50 °C hotter', d => { d.turbine_k += 50; }] },
      motor: { name: 'Motor', note: () => kwText(s.design.motor_kw), text: 'Magnets and copper. It gives the same power at any height, but the battery is heavy: set its weight as fuel that never burns.',
        fields: d => [slider({ label: 'Power', value: d.motor_kw, min: 2, max: 2500, step: d.motor_kw > 300 ? 10 : 1, show: v => `${kwText(v)} (${hp(v)} hp)`, on: v => edit(x => { x.motor_kw = v; }) }), slider({ label: 'Made in', value: d.year, min: 1995, max: 2035, step: 1, show: v => String(v), hint: 'Newer motors weigh much less for the same power.', on: v => edit(x => { x.year = v; }) })],
        step: ['With a tenth more power', d => { d.motor_kw = R(d.motor_kw * 1.1, 1); }] },
    };
    async function whatIf() {
      const p = PARTS[s.part], d = { ...s.design }; p.step[1](d); const title = typeof p.step[0] === 'function' ? p.step[0]() : p.step[0];
      return { title, made: await api.post('/api/engines/prop', { design: d }) };
    }
    const ids = () => { const l = propParts(s.design); return s.design.kind === 'piston' && !l.includes('blower') ? [...l, 'blower'] : l; };
    function full() {
      if (!ids().includes(s.part)) s.part = ids()[1];
      const list = html(`<div class="ew-parts" role="group" aria-label="Parts, front to back"><h4>Parts, front to back</h4>${ids().map((id, i) => `<button type="button" data-part="${id}" aria-pressed="${id === s.part}"><i>${i + 1}</i><span>${PARTS[id].name}</span><small>${esc(PARTS[id].note(s.made))}</small></button>`).join('')}</div>`);
      list.addEventListener('click', ev => { const b = ev.target.closest('[data-part]'); if (b) pick(b.dataset.part); });
      const p = PARTS[s.part]; left.replaceChildren(list); right.hidden = false;
      right.replaceChildren(html(`<div><h3>${p.name}</h3><p class="faint">${esc(p.text)}</p></div>`), ...p.fields(s.design, s.made), html('<div class="ew-what"></div>')); what();
    }
    function what() {
      const box = right.querySelector('.ew-what'); if (!box) return; if (!s.what) { box.innerHTML = ''; return; }
      const a = s.made.numbers, b = s.what.made.numbers, pc = (x, y) => (y / x - 1) * 100;
      const rows = [['Power at take-off', pc(a.power_kw, b.power_kw), 1], ['Power at 7,000 m', pc(a.high_kw, b.high_kw), 1], ['Pull standing still', pc(a.thrust_kn, b.thrust_kn), 1], ['Pull at 540 km/h', pc(a.fast_kn, b.fast_kn), 1], ...(a.fuel_kg_min > 0 ? [['Fuel for the same power', pc(a.fuel_kg_min / a.power_kw, b.fuel_kg_min / b.power_kw), -1]] : []), ['Weight', pc(a.weight_kg, b.weight_kg), -1]];
      box.innerHTML = `<h4>${esc(s.what.title)}</h4><table>${rows.map(([n, v, good]) => { const same = !isFinite(v) || Math.abs(v) < 0.05; return `<tr><td>${n}</td><td class="${same ? '' : v * good > 0 ? 'up' : 'dn'}">${same ? 'the same' : `${v > 0 ? '+' : '−'}${fmt(Math.abs(v), 1)} %`}</td></tr>`; }).join('')}</table>`;
    }

    const TRY = [['Take-off', { height_m: 0, speed_ms: 0, throttle: 1 }], ['Climb', { height_m: 2000, speed_ms: 70, throttle: 1 }], ['Cruise', { height_m: 4000, speed_ms: 110, throttle: 0.65 }], ['Full speed, high', { height_m: 7000, speed_ms: 170, throttle: 1 }]];
    function stand() {
      const r = s.run, set = (k, v) => { s.run = { ...s.run, [k]: v }; work(); };
      const tries = html(`<div class="ew-q"><h4>Try</h4><div class="ew-choices">${TRY.map(([n], i) => `<button type="button" data-i="${i}">${n}</button>`).join('')}</div></div>`);
      tries.addEventListener('click', ev => { const b = ev.target.closest('[data-i]'); if (!b) return; s.run = { ...TRY[b.dataset.i][1] }; stand(); work(); });
      left.replaceChildren(titled('Run it', slider({ label: 'Throttle', value: r.throttle, min: 0, max: 1, step: 0.01, show: pct, on: v => set('throttle', v) }), slider({ label: 'Speed', value: r.speed_ms, min: 0, max: 230, step: 5, show: v => `${fmt(v * 3.6, 0)} km/h`, on: v => set('speed_ms', v) }), slider({ label: 'Height', value: r.height_m, min: 0, max: 12000, step: 250, show: v => `${fmt(v, 0)} m`, on: v => set('height_m', v) })), tries);
      right.hidden = false; now();
    }
    function now() {
      if (s.mode !== 'stand' || !s.ran) return; const p = s.ran.now, d = s.design, ok = (t, good) => `<td class="${good ? 'up' : 'dn'}">${t}</td>`;
      right.innerHTML = `<h4>Right now</h4><table><tr><td>Power</td><td>${kwText(p.power_kw)}</td></tr><tr><td>Pull</td><td>${fmt(p.thrust_kn, 2)} kN</td></tr>${p.fuel_kg_min > 0 ? `<tr><td>Fuel</td><td>${fmt(p.fuel_kg_min, 2)} kg/min</td></tr>` : ''}${d.kind === 'piston' ? `<tr><td>Air pressed in</td><td>${fmt(p.pipe_atm, 2)} atm</td></tr>` : ''}${p.good > 0 ? `<tr><td>The propeller uses</td><td>${pct(p.good)}</td></tr>` : ''}</table>
        <h4>Limits</h4><table><tr><td>Propeller tips</td>${p.tip_mach > 0.97 ? ok('faster than sound', false) : p.tip_mach > 0.88 ? ok('losing pull', false) : ok('fine', true)}</tr>${d.kind === 'piston' ? `<tr><td>Pistons</td>${d.rpm * d.stroke_m / 30 > 16 ? ok('very fast', false) : ok('fine', true)}</tr>` : ''}</table>`;
    }

    function results() {
      const m = s.made, n = m.numbers, d = m.design, up = n.best_at_m >= 400 && n.best_kw > n.power_kw * 1.02;
      $('.ew-nums').innerHTML = [['Power at take-off', fmt(n.power_kw, n.power_kw < 100 ? 1 : 0), `kW · ${hp(n.power_kw)} hp`], ['Most power', up ? fmt(n.best_kw, 0) : 'at the ground', up ? `kW at ${fmt(n.best_at_m, 0)} m` : ''], ['Pull standing still', fmt(n.thrust_kn, 1), 'kN'], ...(n.fuel_kg_min > 0 ? [['Fuel at full power', fmt(n.fuel_kg_min, n.fuel_kg_min < 2 ? 2 : 1), 'kg/min']] : []), ['Weight', fmt(n.weight_kg, 0), 'kg'], ['Propeller', fmt(d.prop_m, 2), `m · ${d.blades} blades`], ['Size', `${fmt(n.length_m, 2)} × ${fmt(n.width_m, 2)}`, 'm']]
        .map(([t, v, u]) => `<div><small>${t}</small><b>${v}</b><u>${u}</u></div>`).join('');
      $('.ew-kind').textContent = d.kind === 'piston' ? `${d.cylinders} cylinders, ${fmt(m.made.swept_l, 1)} litres` : d.kind === 'turboprop' ? 'turboprop' : 'electric motor';
      const look = s.mode === 'stand' ? 'running' : s.look, labels = look === 'outside' || s.mode === 'stand' ? [] : propParts(d).map(id => ({ id, name: PARTS[id].name, text: PARTS[id].note(m) }));
      stage ||= engineStage($('.ew-stage'), { build: buildProp, anchor: propAnchor, onPick: id => { if (s.mode !== 'stand') { if (s.mode === 'simple') mode('full', id); else pick(id); } } });
      const same = JSON.stringify([d, look, s.mode, s.part]);
      if (same !== s.shown) { s.shown = same; stage.show(m, { look, labels, selected: s.mode === 'full' ? s.part : null, whole: s.mode === 'stand' || look === 'outside', side: [-0.62, 0.24, 0.75], speed: 0.6 }); }
      if (s.mode === 'stand' && s.ran) stage.speed = 0.15 + 0.85 * s.run.throttle;
      $('.ew-say').innerHTML = s.mode === 'simple' && s.ask ? say(n, d) : ''; $('.ew-say').hidden = s.mode !== 'simple' || !s.ask;
      if (s.mode === 'full') { root.querySelectorAll('[data-part]').forEach(b => { const t = b.querySelector('small'); if (t && PARTS[b.dataset.part]) t.textContent = PARTS[b.dataset.part].note(m); }); hints(); what(); }
      const box = $('.ew-graphs'); box.hidden = s.mode !== 'stand'; if (!box.hidden && s.ran) { now(); box.replaceChildren(heightChart(s.ran, s.run), pullChart(s.ran, s.run)); }
    }
    /** The words under the sliders follow the numbers while a slider is held. */
    function hints() {
      const fresh = PARTS[s.part].fields(s.design, s.made), old = [...right.children].slice(1, -1);
      fresh.forEach((f, i) => { const a = old[i]?.querySelector('small'), b = f.querySelector('small'); if (a && b) a.textContent = b.textContent; });
    }
    function say(n, d) {
      const k = plane?.count || 1, words = ['No', 'One', 'Two', 'Three', 'Four', 'Five', 'Six'], size = n.power_kw < 60 ? 'A little engine for a very light plane' : n.power_kw < 260 ? 'An engine for a light plane' : n.power_kw < 750 ? 'A strong engine for a trainer' : n.power_kw < 1700 ? 'An engine for a fighter or a small airliner' : 'A giant';
      const what = d.kind === 'piston' ? `${words[d.cylinders] || d.cylinders} cylinders ${({ v: 'in a V', line: 'in a line', radial: 'in a star', flat: 'lying flat' })[d.layout]}${d.blower === 'none' ? '' : d.blower === 'turbo' ? ', with a turbo' : ', with a blower'}.` : d.kind === 'turboprop' ? 'A small turbine that gives nearly all its power to the propeller.' : 'Quiet, and as strong up high as on the ground.';
      const plain = plane?.massKg > 0 ? `${k === 1 ? 'It gives' : `${words[k] || k} of these give`} your ${fmt(plane.massKg / 1000, 1)} ton plane <b>${fmt(n.power_kw * k / plane.massKg * 1000, 0)} watts for each kilogram</b>; a light plane has about 100, a good warbird 350.` : `It weighs ${fmt(n.weight_kg, 0)} kg.`;
      return `<h3>${size}</h3><p>${what} ${plain}</p>`;
    }

    const sure = async () => !s.made || JSON.stringify(s.made.design) === s.safe || confirmDialog({ title: 'Leave without this engine?', body: 'It isn\'t in your plane yet. "Save" keeps it in My engines, "Put in my plane" uses it now.', confirm: 'Leave', cancel: 'Keep working' });
    leave = async shut => { const list = $('.ew-shelf'); if (list) { list.remove(); $('[data-do=shelf]').focus(); return; } if (await sure()) shut(null); };
    /** Another engine takes this one's place; the one before comes back with Undo. */
    async function take(e, undo = true) {
      if (!e.prop_design) { if (await sure()) close({ other: kindOf(e), engine: e }); return; }
      const was = { id: s.kept?.id, name: $('.ew-name').value, prop_design: s.design, prop_ask: s.ask };
      s.design = e.prop_design; s.ask = e.prop_ask; s.kept = e.id ? { id: e.id, name: e.name } : null; $('.ew-name').value = e.name; if (s.mode === 'simple' && !s.ask) s.mode = 'full';
      marks(); work().then(() => { if (s.made) sides(); });
      if (undo) toast(`"${e.name}" is in the builder.`, { action: { label: 'Undo', run: () => { if (root.isConnected) take(was, false); } } });
    }
    /** Keeps it: under the name it was kept by it is brought up to date, under a new name it is another engine. */
    async function save() {
      const name = $('.ew-name').value.trim();
      try {
        const { engine } = await api.post('/api/engines/saved', { id: s.kept?.name === name ? s.kept.id : undefined, name, prop_design: s.design, prop_ask: s.ask || undefined }), again = s.kept?.id === engine.id;
        s.kept = { id: engine.id, name: engine.name }; s.safe = JSON.stringify(engine.prop_design); $('.ew-name').value = engine.name; toast(again ? `Brought "${engine.name}" up to date in My engines.` : `Saved "${engine.name}" in My engines, for any plane.`, { kind: 'good' });
      } catch (e) { showError(e); }
    }
    const sides = () => { if (s.mode === 'simple') simple(); else if (s.mode === 'full') full(); else stand(); };
    function pick(id) { if (!ids().includes(id)) id = ids()[1]; s.part = id; full(); work(); }
    function mode(m, part) { s.mode = m; if (part && PARTS[part]) s.part = part; marks(); sides(); work(); }
    function marks() {
      root.dataset.mode = s.mode; root.querySelectorAll('[data-mode]').forEach(b => b.setAttribute('aria-pressed', String(b.dataset.mode === s.mode)));
      root.querySelectorAll('[data-look]').forEach(b => b.setAttribute('aria-pressed', String(b.dataset.look === s.look))); $('.ew-looks').hidden = s.mode === 'stand';
    }
    root.addEventListener('click', ev => {
      const b = ev.target.closest('[data-do],[data-mode],[data-look]'); if (!b || b === root) return;
      if (b.dataset.do === 'back') leave(close);
      else if (b.dataset.do === 'save') { if (s.made) save(); }
      else if (b.dataset.do === 'shelf') openShelf(root, take);
      else if (b.dataset.do === 'use') { if (s.made) close({ design: s.design, ask: s.ask, name: $('.ew-name').value.trim() || 'Engine', numbers: s.made.numbers, made: s.made.made }); }
      else if (b.dataset.mode) { if (b.dataset.mode !== s.mode && s.made) mode(b.dataset.mode); }
      else if (b.dataset.look) { s.look = b.dataset.look; marks(); results(); }
    });
    marks(); if (s.ask) simple(); requestAnimationFrame(() => work().then(() => { if (s.made) sides(); }));
    return root;
  }, { label: 'Engine builder', className: 'ew-dialog', leave: shut => leave(shut) });
  stage?.destroy();
  return result || null;
}
