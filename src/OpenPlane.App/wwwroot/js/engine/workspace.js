// The engine builder: easy questions, every part by itself, and a test stand. It opens over the plane and gives back a design to put in it.
import { api } from '../api.js';
import { icon } from '../icons.js';
import { confirmDialog, esc, fmt, html, modal, showError, toast } from '../ui.js';
import { kindOf, openShelf } from './shelf.js';
import { kindQuestion } from './fast.js';
import { engineStage } from './stage.js';
import { choices, slider as sliderOf, titled } from './controls.js';
import { speedChart, answerChart, heatChart } from './charts.js';

const USES = [['fighter', 'Fighter'], ['trainer', 'Trainer'], ['bomber', 'Bomber'], ['cargo', 'Cargo'], ['drone', 'Drone']];
const NOZZLES = [['round', 'Round'], ['moving', 'Moves, for tight turns'], ['flat', 'Flat, harder to see']];
const LOOKS = [['cut', 'Cut open'], ['outside', 'Outside'], ['heat', 'Heat'], ['running', 'Running']];
const SIZES = { fighter: [0.4, 1.3], trainer: [0.25, 1], bomber: [0.6, 1.8], cargo: [0.8, 3.4], drone: [0.12, 0.7] };
const START = { use: 'fighter', fan_m: 0.74, far: 0.3, afterburner: true, nozzle: 'round', year: 1995 };
/** The air a fan this wide swallows (kg/s), as Core's JetAsk has it, and back. */
const airOf = m => 195 * Math.PI / 4 * m * m * (1 - 0.35 * 0.35), wideOf = air => Math.sqrt(air / airOf(1));
const clamp = (v, a, b) => Math.max(a, Math.min(b, v));
const R = (v, d = 2) => +(+v).toFixed(d);

/**
 * Opens the engine builder. Resolves with { design, ask, name, numbers } to put in the plane, or null.
 * @param o.design a design made here before; o.ask the easy answers it came from; o.name; o.start: answers to begin with
 * @param o.plane { massKg, fuelKg, count } of the plane it's for, when known
 * @param o.air { letsIn, others, count }: the air (kg/s) the plane's intakes let in, what its other engines want of it, and how many of this one it has
 */
export async function openEngineBuilder({ design = null, ask = null, name = 'Engine', start = {}, plane = null, air = null, kept = null } = {}) {
  let stage = null, leave = null;
  const result = await modal(close => {
    const s = { ask: design ? ask : { ...START, ...start }, design, name, mode: design && !ask ? 'full' : 'simple', look: 'cut', part: 'compressor', made: null, what: null, run: { mach: 0, height_m: 0, throttle: 1.1 }, ran: null, turn: 0, error: '', kept };
    const root = html(`<div class="ew">
      <div class="ew-bar"><button type="button" class="btn" data-do="back">‹ Back to plane</button><input class="ew-name" aria-label="Engine name" maxlength="40" value="${esc(name)}"><button type="button" class="btn" data-do="save" title="Keep this engine for other planes">Save</button><button type="button" class="btn" data-do="shelf">My engines</button><span class="ew-kind faint"></span><span class="ew-sp"></span>
        <span class="ew-seg" role="group" aria-label="View">${[['simple', 'Simple'], ['full', 'Full'], ['stand', 'Test stand']].map(([id, t]) => `<button type="button" data-mode="${id}">${t}</button>`).join('')}</span>
        <button type="button" class="btn primary" data-do="use">Put in my plane</button></div>
      <div class="ew-mid"><div class="ew-side ew-left"></div><div class="ew-centre"><div class="ew-stage"></div><span class="ew-seg ew-looks" role="group" aria-label="How to show the engine">${LOOKS.map(([id, t]) => `<button type="button" data-look="${id}">${t}</button>`).join('')}</span><div class="ew-say"></div></div><div class="ew-side ew-right"></div></div>
      <div class="ew-graphs"></div><div class="ew-air" hidden></div><div class="ew-nums" aria-live="polite"></div></div>`);
    const $ = q => root.querySelector(q), left = $('.ew-left'), right = $('.ew-right');

    // ---- What changes, and what it asks the app
    let busy = false, again = false;
    /** The newest settings win: at most one question at a time. */
    async function work() {
      if (busy) { again = true; return; }
      busy = true;
      try {
        do {
          again = false;
          const sent = s.ask && s.mode === 'simple' ? { ask: s.ask } : { design: s.design };
          const made = await api.post('/api/engines/design', sent);
          if (!root.isConnected && stage) return;
          s.made = made; if (sent.ask) s.design = made.design;
          s.safe ??= JSON.stringify(made.design);
          s.what = s.mode === 'full' ? await whatIf() : null;
          if (s.mode === 'stand') s.ran = await api.post('/api/engines/run', { design: s.design, mach: s.run.mach, height_m: s.run.height_m, throttle: Math.min(1, s.run.throttle), afterburner: s.run.throttle > 1 && s.design.afterburner_k > 0 });
          s.error = '';
          results();
        } while (again);
      } catch (e) { s.error = e.message || String(e); showError(e); } finally { busy = false; }
    }
    /** A change by hand in the full view: from then on it is more than the easy answers. */
    const edit = change => { s.design = { ...s.design }; change(s.design); s.ask = null; work(); };

    // ---- Controls
    const slider = o => sliderOf({ ...o, after: () => sides() });
    const cm = m => m >= 1 ? `${fmt(m, 2)} m` : `${fmt(m * 100, 0)} cm`, C = k => Math.round(k - 273.15);

    /** Another kind of engine instead: another builder, in the same window. */
    const kinds = () => kindQuestion('jet', async v => { if (v === 'jet') return; if (await sure()) close({ other: v }); else sides(); });
    function simple() {
      if (!s.ask) {
        const e = html(`<div class="ew-q"><h4>You changed this engine part by part</h4><p class="faint">The easy questions would start it over. Carry on in Full, or start a new one here.</p><div class="ew-choices"><button type="button" data-go="full">Carry on in Full</button><button type="button" data-go="new">Start over</button></div></div>`);
        e.addEventListener('click', ev => { const b = ev.target.closest('[data-go]'); if (!b) return; if (b.dataset.go === 'full') mode('full'); else { s.ask = { ...START, ...start, fan_m: R(wideOf(s.design.airflow_kg_s)), year: s.design.year }; sides(); work(); } });
        left.replaceChildren(e); return;
      }
      const a = s.ask, [lo, hi] = SIZES[a.use], set = (k, v) => { s.ask = { ...s.ask, [k]: v }; work(); };
      left.replaceChildren(kinds(),
        choices('What is it for?', USES, a.use, v => { const [l, h] = SIZES[v]; s.ask = { ...s.ask, use: v, fan_m: R(clamp(s.ask.fan_m, l, h)), afterburner: v === 'fighter' || (v === 'bomber' && s.ask.afterburner) }; sides(); work(); }),
        titled('How big?', slider({ label: 'Fan width', value: a.fan_m, min: lo, max: hi, step: 0.01, show: cm, on: v => set('fan_m', v) })),
        titled('Fast or far?', slider({ label: '', value: a.far, min: 0, max: 1, step: 0.02, ends: ['Fast: more thrust when high and quick', 'Far: less fuel'], on: v => set('far', v) })),
        ...(a.use === 'fighter' || a.use === 'bomber' ? [choices('Afterburner', [[true, 'Yes'], [false, 'No']], a.afterburner, v => set('afterburner', v))] : []),
        choices('Nozzle', NOZZLES, a.nozzle, v => set('nozzle', v)),
        titled('How modern?', slider({ label: 'Made in', value: a.year, min: 1950, max: 2025, step: 5, show: v => String(v), hint: 'Newer engines are lighter, burn hotter and need less fuel.', on: v => set('year', v) })));
      right.hidden = true;
    }

    // ---- Every part: its text, its settings, and what one step more would do
    const PARTS = {
      whole: { name: 'Whole engine', note: () => cm(wideOf(s.design.airflow_kg_s)), text: 'How much air it swallows, and when it was made. A wider engine pushes harder, but it weighs more and radar sees more of it.',
        fields: (d, m) => [slider({ label: 'Fan width', value: wideOf(d.airflow_kg_s), min: 0.12, max: 3.4, step: 0.01, show: cm, hint: `Swallows ${fmt(d.airflow_kg_s, 0)} kg of air a second.`, on: v => edit(x => { x.airflow_kg_s = R(airOf(v), 1); }) }),
          slider({ label: 'Made in', value: d.year, min: 1950, max: 2025, step: 1, show: v => String(v), hint: 'Newer: better blades, less cooling, less weight.', on: v => edit(x => { x.year = v; }) })],
        step: ['If it were 5 cm wider', d => { d.airflow_kg_s = airOf(wideOf(d.airflow_kg_s) + 0.05); }] },
      fan: { name: 'Fan', note: m => `${m.made.fan_stages} ${m.made.fan_stages === 1 ? 'row' : 'rows'}`, text: 'Pushes air round the core as well as into it. More air round the core burns less fuel; less of it is better when flying fast.',
        fields: (d, m) => [slider({ label: 'Air round the core', value: d.bypass, min: 0.1, max: 10, step: 0.05, show: v => `${fmt(v, 2)} to 1`, hint: d.bypass >= 2 ? 'Like an airliner: quiet and thrifty, weak when fast.' : 'Like a fighter: both streams leave through one nozzle.', on: v => edit(x => { x.bypass = R(v); if (v >= 2.5) x.afterburner_k = 0; }) }),
          slider({ label: 'Fan squeeze', value: m.made.fan_pressure, min: 1.15, max: 6, step: 0.05, show: v => `× ${fmt(v, 2)}`, auto: d.fan_pressure == null ? null : () => edit(x => { x.fan_pressure = null; }), on: v => edit(x => { x.fan_pressure = R(v); }) }),
          slider({ label: 'Rows of blades', value: m.made.fan_stages, min: 1, max: 5, step: 1, show: v => String(v), auto: d.fan_stages == null ? null : () => edit(x => { x.fan_stages = null; }), on: v => edit(x => { x.fan_stages = v; }) })],
        step: ['If a fifth more air went round the core', d => { d.bypass = R(d.bypass * 1.2, 3); }] },
      compressor: { name: 'Compressor', note: m => `${m.made.compressor_stages} rows`, text: 'Squeezes the air before the fire. More squeeze burns less fuel, but adds weight and heat.',
        fields: (d, m) => [slider({ label: 'Rows of blades', value: m.made.compressor_stages, min: 2, max: 18, step: 1, show: v => String(v), hint: 'Fewer rows work harder and waste more.', auto: d.compressor_stages == null ? null : () => edit(x => { x.compressor_stages = null; }), on: v => edit(x => { x.compressor_stages = v; }) }),
          slider({ label: 'Squeeze', value: d.pressure, min: 4, max: 55, step: 0.5, show: v => `× ${fmt(v, 1)}`, hint: m.made.fan_stages ? `The fan does × ${fmt(m.made.fan_pressure, 1)} of it.` : '', on: v => edit(x => { x.pressure = v; }) }),
          bladesField(d, m)],
        step: ['If you add one row', (d, m) => { d.compressor_stages = m.made.compressor_stages + 1; }] },
      burner: { name: 'Burner', note: m => `${fmt(m.ground.turbine_c, 0)} °C`, text: 'Where the fuel burns. Hotter gas pushes harder, but the turbine behind it needs more cooling air.',
        fields: (d, m) => [slider({ label: 'Most heat', value: d.turbine_k, min: 1000, max: 2150, step: 10, show: v => `${fmt(C(v), 0)} °C`, hint: `${m.made.cooling > 0 ? `${fmt(m.made.cooling * 100, 0)} % of the core's air cools the turbine blades.` : 'Cool enough for blades without cooling air.'}${(d.hot_reserve ?? 1) > 1.004 ? ` On the ground it runs at ${fmt(m.ground.turbine_c, 0)} °C.` : ''}`, on: v => edit(x => { x.turbine_k = v; }) }),
          slider({ label: 'Kept back for flying fast', value: d.hot_reserve ?? 1, min: 1, max: 1.2, step: 0.01, show: v => `${fmt((v - 1) * 100, 0)} %`, hint: 'Burns cooler on the ground, so it still pulls when fast air arrives hot.', on: v => edit(x => { x.hot_reserve = v; }) })],
        step: ['If it burned 50 °C hotter', d => { d.turbine_k += 50; }] },
      turbine: { name: 'Turbine', note: m => `${m.made.turbine_stages + m.made.fan_turbine_stages} rows`, text: 'Takes some of the push back out of the hot gas to turn the compressor and the fan.',
        fields: (d, m) => [slider({ label: 'Rows for the compressor', value: m.made.turbine_stages, min: 1, max: 4, step: 1, show: v => String(v), hint: m.made.fan_turbine_stages ? `${m.made.fan_turbine_stages} more behind them turn the fan, on a shaft of their own.` : 'One shaft turns it all.', auto: d.turbine_stages == null ? null : () => edit(x => { x.turbine_stages = null; }), on: v => edit(x => { x.turbine_stages = v; }) })],
        step: ['If you add one row', (d, m) => { d.turbine_stages = m.made.turbine_stages + 1; }] },
      afterburner: { name: 'Afterburner', note: () => s.design.afterburner_k > 0 ? 'on' : 'none', text: 'Burns more fuel behind the turbine. Much more thrust, for a huge thirst, a long engine and a hot tail.',
        fields: d => d.bypass >= 2.5 ? [html('<p class="faint">Engines with this much air round the core don\'t get one: the cool air would put it out.</p>')]
          : [choices('Has one?', [[true, 'Yes'], [false, 'No']], d.afterburner_k > 0, v => { edit(x => { x.afterburner_k = v ? 1950 : 0; }); sides(); }), ...(d.afterburner_k > 0 ? [slider({ label: 'Heat', value: d.afterburner_k, min: 1500, max: 2250, step: 10, show: v => `${fmt(C(v), 0)} °C`, on: v => edit(x => { x.afterburner_k = v; }) })] : [])],
        step: [() => s.design.afterburner_k > 0 ? 'Without it' : 'With one', d => { d.afterburner_k = d.afterburner_k > 0 ? 0 : 1950; }], wet: true, never: d => d.bypass >= 2.5 },
      nozzle: { name: 'Nozzle', note: () => ({ round: 'round', moving: 'moves', flat: 'flat' })[s.design.nozzle] || 'round', text: 'Lets the hot gas out as fast as it can go.',
        fields: d => [choices('Shape', NOZZLES, d.nozzle, v => edit(x => { x.nozzle = v; })), choices('Widens again behind its throat', [['auto', 'Pick it for me'], [true, 'Yes, for fast planes'], [false, 'No, lighter work']], d.open_nozzle ?? 'auto', v => edit(x => { x.open_nozzle = v === 'auto' ? null : v; }))],
        step: [() => s.design.nozzle === 'flat' ? 'If it were round' : 'If it were flat', d => { d.nozzle = d.nozzle === 'flat' ? 'round' : 'flat'; }] },
    };
    function bladesField(d, m) {
      const mine = m.materials.find(x => x.id === m.made.blades), hot = m.ground.compressor_c;
      const e = choices('Last blades made of', [['auto', 'Pick it for me'], ...m.materials.map(x => [x.id, x.name])], d.blades ?? 'auto', v => edit(x => { x.blades = v === 'auto' ? null : v; }));
      e.append(html(`<small class="ew-hint ${hot > mine.most_c ? 'warn' : ''}">Air leaves at ${fmt(hot, 0)} °C. ${esc(mine.name)} is good to ${fmt(mine.most_c, 0)} °C.</small>`)); return e;
    }

    async function whatIf() {
      const p = PARTS[s.part]; if (!p.step || p.never?.(s.design)) return null;
      const d = { ...s.design }; p.step[1](d, s.made);
      const title = typeof p.step[0] === 'function' ? p.step[0]() : p.step[0];
      return { title, made: await api.post('/api/engines/design', { design: d }) };
    }
    const TYPES = [['none', 'Jet without a fan'], ['small', 'Jet with a fan'], ['big', 'Jet with a big fan']], typeOf = d => d.bypass < 0.05 ? 'none' : d.bypass < 2 ? 'small' : 'big';

    function full() {
      const d = s.design, m = s.made, ids = Object.keys(PARTS).filter(id => id !== 'fan' || typeOf(d) !== 'none'); if (!ids.includes(s.part)) s.part = 'compressor';
      const type = html(`<label class="ew-type"><span>Engine type</span><select>${TYPES.map(([id, t]) => `<option value="${id}" ${id === typeOf(d) ? 'selected' : ''}>${t}</option>`).join('')}</select></label>`);
      type.querySelector('select').addEventListener('change', ev => { const v = ev.target.value; edit(x => { x.bypass = v === 'none' ? 0 : v === 'small' ? 0.4 : 5; x.fan_pressure = null; x.fan_stages = x.compressor_stages = x.turbine_stages = null; if (v === 'big') x.afterburner_k = 0; }); sides(); });
      const list = html(`<div class="ew-parts" role="group" aria-label="Parts, front to back"><h4>Parts, front to back</h4>${ids.map((id, i) => `<button type="button" data-part="${id}" aria-pressed="${id === s.part}"><i>${i || ''}</i><span>${PARTS[id].name}</span><small>${esc(PARTS[id].note(m))}</small></button>`).join('')}</div>`);
      list.addEventListener('click', ev => { const b = ev.target.closest('[data-part]'); if (b) pick(b.dataset.part); });
      left.replaceChildren(type, list);
      const p = PARTS[s.part], w = html('<div class="ew-what"></div>');
      right.hidden = false; right.replaceChildren(html(`<div><h3>${p.name}</h3><p class="faint">${esc(p.text)}</p></div>`), ...p.fields(d, m), w); what();
    }
    function what() {
      const box = right.querySelector('.ew-what'); if (!box) return; if (!s.what) { box.innerHTML = ''; return; }
      const a = s.made.numbers, b = s.what.made.numbers, wet = PARTS[s.part].wet, pc = (x, y) => (y / x - 1) * 100;
      const rows = [['Thrust', pc(a.thrust_kn, b.thrust_kn), 1], ...(a.afterburner_kn && b.afterburner_kn ? [['With afterburner', pc(a.afterburner_kn, b.afterburner_kn), 1]] : wet ? [['Most thrust', pc(a.afterburner_kn || a.thrust_kn, b.afterburner_kn || b.thrust_kn), 1]] : []),
        ['Fuel for the same thrust', pc(a.fuel_kg_min / a.thrust_kn, b.fuel_kg_min / b.thrust_kn), -1], ['Fuel when cruising', pc(a.cruise_thirst, b.cruise_thirst), -1], ['Fast and high', pc(a.fast_kn, b.fast_kn), 1], ['Weight', pc(a.weight_kg, b.weight_kg), -1], ['Idle to full', pc(a.spool_s, b.spool_s), -1]];
      box.innerHTML = `<h4>${esc(s.what.title)}</h4><table>${rows.map(([n, v, good]) => { const same = !isFinite(v) || Math.abs(v) < 0.05; return `<tr><td>${n}</td><td class="${same ? '' : v * good > 0 ? 'up' : 'dn'}">${same ? 'the same' : `${v > 0 ? '+' : '−'}${fmt(Math.abs(v), 1)} %`}</td></tr>`; }).join('')}</table>`;
    }

    // ---- Test stand
    const TRY = [['Take-off', { mach: 0, height_m: 0, throttle: 1.1 }], ['Cruise', { mach: 0.85, height_m: 11000, throttle: 0.7 }], ['Dogfight', { mach: 0.9, height_m: 6000, throttle: 1.1 }], ['Full speed, high', { mach: 1.8, height_m: 12000, throttle: 1.1 }]];
    function stand() {
      const wet = s.design.afterburner_k > 0, r = s.run; if (!wet) r.throttle = Math.min(1, r.throttle);
      const set = (k, v) => { s.run = { ...s.run, [k]: v }; work(); };
      const tries = html(`<div class="ew-q"><h4>Try</h4><div class="ew-choices">${TRY.map(([n], i) => `<button type="button" data-i="${i}">${n}</button>`).join('')}</div></div>`);
      tries.addEventListener('click', ev => { const b = ev.target.closest('[data-i]'); if (!b) return; s.run = { ...TRY[b.dataset.i][1] }; stand(); work(); });
      left.replaceChildren(titled('Run it',
        slider({ label: 'Throttle', value: r.throttle, min: 0, max: wet ? 1.1 : 1, step: 0.01, show: v => v > 1.005 ? 'Afterburner' : `${fmt(v * 100, 0)} %`, on: v => set('throttle', v > 1.005 ? 1.1 : v) }),
        slider({ label: 'Speed', value: r.mach, min: 0, max: 2.5, step: 0.05, show: v => `Mach ${fmt(v, 2)}`, on: v => set('mach', v) }),
        slider({ label: 'Height', value: r.height_m, min: 0, max: 18000, step: 250, show: v => `${fmt(v, 0)} m`, on: v => set('height_m', v) })), tries);
      right.hidden = false; now();
    }
    function now() {
      if (s.mode !== 'stand' || !s.ran) return;
      const p = s.ran.now, m = s.made, most = m.made.most_compressor_c, top = C(s.design.turbine_k), ok = (t, good) => `<td class="${good ? 'up' : 'dn'}">${t}</td>`;
      right.innerHTML = `<h4>Right now</h4><table><tr><td>Thrust</td><td>${fmt(p.thrust_kn, 1)} kN</td></tr><tr><td>Fuel</td><td>${fmt(p.fuel_kg_min, 1)} kg/min</td></tr><tr><td>Air going in</td><td>${fmt(p.air_kg_s, p.air_kg_s < 10 ? 1 : 0)} kg/s</td></tr><tr><td>Hottest gas</td><td>${fmt(p.turbine_c, 0)} °C</td></tr><tr><td>Fan speed</td><td>${fmt(p.speed * 100, 0)} %</td></tr></table>
        <h4>Limits</h4><table><tr><td>Heat in the compressor</td>${p.too_hot ? ok('too hot', false) : p.compressor_c > most * 0.97 ? ok('at its limit', false) : ok('fine', true)}</tr><tr><td>Heat at the turbine</td>${p.turbine_c >= top - 5 ? ok('at its limit', false) : ok('fine', true)}</tr></table>${p.too_hot ? '<p class="ew-hint warn">Air this fast and low arrives hotter than this compressor can stand. Better blades, less squeeze, or fly higher.</p>' : p.thrust_kn <= 0 ? '<p class="ew-hint warn">It holds the plane back here: too fast for this engine.</p>' : ''}`;
    }
    function graphs() {
      const box = $('.ew-graphs'); box.hidden = s.mode !== 'stand'; if (box.hidden || !s.ran) return;
      box.replaceChildren(speedChart(s.ran, s.run, s.design.afterburner_k > 0), answerChart(s.made), heatChart(s.ran.now, s.made));
    }

    // ---- What it all came to
    function results() {
      const m = s.made, n = m.numbers, wet = n.afterburner_kn > 0, big = !m.made.mixed && m.made.fan_stages > 0;
      $('.ew-nums').innerHTML = [['Thrust', fmt(n.thrust_kn, 1), 'kN'], ['With afterburner', wet ? fmt(n.afterburner_kn, 1) : 'none', wet ? 'kN' : ''], ['Fuel at full thrust', fmt(n.fuel_kg_min, 1), 'kg/min'], ...(wet ? [['Fuel, afterburner on', fmt(n.afterburner_fuel_kg_min, 1), 'kg/min']] : []), ['Weight', fmt(n.weight_kg, 0), 'kg'], ['Length', fmt(n.length_m, 1), 'm'], ['Idle to full', fmt(n.spool_s, 1), 's'], ['Exhaust heat', fmt(n.exhaust_c, 0), '°C'], ['Radar sees the fan', fmt(n.fan_area_m2, 2), 'm²']]
        .map(([t, v, u]) => `<div><small>${t}</small><b>${v}</b><u>${u}</u></div>`).join('');
      $('.ew-kind').textContent = m.made.fan_stages === 0 ? 'jet without a fan' : big ? 'jet with a big fan' : 'jet with a fan';
      const c = v => `${fmt(v, 0)} °C`, look = s.mode === 'stand' ? 'running' : s.look, here = s.mode === 'stand' ? s.ran?.now : null;
      const labels = look === 'outside' || s.mode === 'stand' ? [] : m.sections.filter(x => x.id !== 'pipe').map(x => ({ id: x.id, name: x.name, text: x.id === 'fan' || x.id === 'compressor' ? `× ${fmt(x.out_pressure, 1)} · ${c(x.out_c)}` : x.id === 'nozzle' ? (wet ? 'opens by itself' : 'fixed') : c(x.out_c) }));
      stage ||= engineStage($('.ew-stage'), { onPick: id => { if (s.mode !== 'stand') { if (s.mode === 'simple') mode('full', id); else pick(id); } } });
      const same = JSON.stringify([m.design, look, s.mode, s.part, here?.afterburner]); // (turning the throttle doesn't rebuild the engine)
      if (same !== s.shown) { s.shown = same; stage.show(m, { look, labels, selected: s.mode === 'full' ? s.part : null, burning: s.mode === 'stand' ? !!here?.afterburner : look === 'running' && wet, side: s.mode === 'stand' ? [-0.12, 0.13, 0.98] : null, speed: here?.speed }); }
      if (here) stage.speed = here.speed;
      $('.ew-say').innerHTML = s.mode === 'simple' && s.ask ? say(n) : ''; $('.ew-say').hidden = s.mode !== 'simple' || !s.ask;
      if (s.mode === 'full') { root.querySelectorAll('[data-part]').forEach(b => { b.querySelector('small').textContent = PARTS[b.dataset.part].note(m); }); hints(); what(); }
      now(); graphs(); intakes();
    }
    /** Whether the plane's intakes let enough air in for this engine, and the button that makes them bigger along with it. */
    function intakes() {
      const box = $('.ew-air'), wants = air ? air.others + air.count * s.design.airflow_kg_s : 0, share = air ? air.letsIn / wants : 1; s.widen = 0;
      box.hidden = share >= 0.995; if (box.hidden) return;
      const n = s.made.numbers, lost = (n.afterburner_kn || n.thrust_kn) * (1 - share) * air.count; if (s.wider) s.widen = 1.02 / share;
      box.innerHTML = s.wider ? `<span>${icon('check', 'sm')} Your plane's intakes get <b>${fmt((s.widen - 1) * 100, 0)} %</b> bigger when you put this engine in.</span><button type="button" class="btn small" data-do="wider">Leave them</button>`
        : `<span>${icon('warn', 'sm')} Your plane's intakes let in only <b>${fmt(share * 100, 0)} %</b> of the air this engine wants. That costs <b>${fmt(lost, 1)} kN</b> at take-off.</span><button type="button" class="btn small" data-do="wider">Make them bigger</button>`;
    }
    /** The words under the sliders follow the numbers while the slider is held: only the texts are renewed. */
    function hints() {
      const fresh = PARTS[s.part].fields(s.design, s.made), old = [...right.children].slice(1, -1);
      fresh.forEach((f, i) => { const o = old[i]; if (!o || o.className !== f.className) return; const a = o.querySelector('small'), b = f.querySelector('small'); if (a && b) { a.textContent = b.textContent; a.className = b.className; }
        const held = document.activeElement, oi = o.querySelector('input[type=range]'), fi = f.querySelector('input[type=range]'); if (oi && fi && oi !== held && oi.value !== fi.value) { oi.value = fi.value; oi.style.setProperty('--x', fi.style.getPropertyValue('--x')); o.querySelector('output').textContent = f.querySelector('output').textContent; }
        const oa = o.querySelector('.ew-auto'), fa = f.querySelector('.ew-auto'); if (!!oa !== !!fa) { if (oa) oa.remove(); else o.append(fa); } });
    }
    function say(n) {
      const top = n.afterburner_kn || n.thrust_kn, steps = { fighter: [[45, 'A small engine for a light jet'], [110, 'A strong engine for a light fighter'], [170, 'An engine for a heavy fighter'], [1e9, 'A giant fighter engine']], trainer: [[12, 'A little engine for a light trainer'], [40, 'An engine for a jet trainer'], [1e9, 'A big, calm engine']], bomber: [[80, 'An engine for a light bomber'], [180, 'An engine for a big bomber'], [1e9, 'A giant for the heaviest bombers']], cargo: [[60, 'An engine for a small jet'], [160, 'An airliner\'s engine'], [1e9, 'A giant for the biggest cargo planes']], drone: [[3, 'A tiny engine for a small drone'], [15, 'An engine for a drone'], [1e9, 'An engine for a big drone']] }[s.ask.use];
      const title = steps.find(x => top < x[0])[1], words = ['No', 'One', 'Two', 'Three', 'Four', 'Five', 'Six', 'Seven', 'Eight'], k = plane?.count || 1; let text;
      if (plane?.massKg > 0) {
        const mins = kg => { const v = plane.fuelKg / Math.max(1e-6, kg * k); return v >= 10 ? fmt(v, 0) : fmt(v, 1); }, w = top * 1000 * k / plane.massKg / 9.81;
        text = `${k === 1 ? 'It pushes' : `${words[k] || k} of these push`} your ${fmt(plane.massKg / 1000, 1)} ton plane at <b>${fmt(w, 2)} times its weight</b>.${plane.fuelKg > 0 ? ` Its fuel lasts <b>${mins(n.fuel_kg_min)} minutes</b> at full thrust${n.afterburner_kn ? `, or <b>${mins(n.afterburner_fuel_kg_min)} minutes</b> with the afterburner on` : ''}.` : ''}`;
      } else text = `It weighs ${fmt(n.weight_kg, 0)} kg and pushes <b>${fmt(top * 1000 / 9.81 / n.weight_kg, 1)} times its own weight</b>.`;
      return `<h3>${title}</h3><p>${text}</p>`;
    }

    /** Another engine takes this one's place; the one before comes back with Undo. */
    async function take(e, undo = true) {
      if (kindOf(e) !== 'jet') { if (await sure()) close({ other: kindOf(e), engine: e }); return; }
      const was = { id: s.kept?.id, name: $('.ew-name').value, design: s.design, ask: s.ask };
      s.design = e.design; s.ask = e.ask; s.kept = e.id ? { id: e.id, name: e.name } : null; $('.ew-name').value = e.name;
      if (s.mode === 'simple' && !s.ask) s.mode = 'full';
      marks(); work().then(() => { if (s.made) sides(); });
      if (undo) toast(`"${e.name}" is in the builder.`, { action: { label: 'Undo', run: () => { if (root.isConnected) take(was, false); } } });
    }
    /** Keeps it. Under the name it was kept by it is brought up to date; under a new name it is another engine. */
    async function save() {
      const name = $('.ew-name').value.trim();
      try {
        const { engine } = await api.post('/api/engines/saved', { id: s.kept?.name === name ? s.kept.id : undefined, name, design: s.design, ask: s.ask || undefined }), again = s.kept?.id === engine.id;
        s.kept = { id: engine.id, name: engine.name }; s.safe = JSON.stringify(engine.design); $('.ew-name').value = engine.name; toast(again ? `Brought "${engine.name}" up to date in My engines.` : `Saved "${engine.name}" in My engines, for any plane.`, { kind: 'good' });
      } catch (e) { showError(e); }
    }

    /** Whether what was made here may go: changes that are nowhere else yet aren't lost without a question. */
    const sure = async () => !s.made || JSON.stringify(s.made.design) === s.safe || await confirmDialog({ title: 'Leave without this engine?', body: 'It isn\'t in your plane yet. "Save" keeps it in My engines, "Put in my plane" uses it now.', confirm: 'Leave', cancel: 'Keep working', danger: true });
    /** Escape, or the button back: first the list goes, and changes that are nowhere else yet aren't lost without a question. */
    leave = async shut => {
      const list = $('.ew-shelf'); if (list) { list.remove(); $('[data-do=shelf]').focus(); return; }
      if (!(await sure())) return;
      shut(null);
    };

    const sides = () => { if (s.mode === 'simple') simple(); else if (s.mode === 'full') full(); else stand(); };
    function pick(id) { if (!PARTS[id]) id = 'whole'; s.part = id; full(); work(); }
    function mode(m, part) { s.mode = m; if (part && PARTS[part]) s.part = part; marks(); sides(); work(); }
    function marks() {
      root.dataset.mode = s.mode;
      root.querySelectorAll('[data-mode]').forEach(b => b.setAttribute('aria-pressed', String(b.dataset.mode === s.mode)));
      root.querySelectorAll('[data-look]').forEach(b => b.setAttribute('aria-pressed', String(b.dataset.look === s.look))); $('.ew-looks').hidden = s.mode === 'stand';
    }
    root.addEventListener('click', ev => {
      const b = ev.target.closest('[data-do],[data-mode],[data-look]'); if (!b || b === root) return;
      if (b.dataset.do === 'back') leave(close);
      else if (b.dataset.do === 'save') { if (s.made) save(); }
      else if (b.dataset.do === 'shelf') openShelf(root, take);
      else if (b.dataset.do === 'use') { if (s.made) close({ design: s.design, ask: s.ask, name: $('.ew-name').value.trim() || 'Engine', numbers: s.made.numbers, made: s.made.made, widen: s.widen }); }
      else if (b.dataset.do === 'wider') { s.wider = !s.wider; intakes(); }
      else if (b.dataset.mode) { if (b.dataset.mode !== s.mode && s.made) mode(b.dataset.mode); }
      else if (b.dataset.look) { s.look = b.dataset.look; marks(); results(); }
    });
    marks(); if (s.ask) simple(); requestAnimationFrame(() => work().then(() => { if (s.made) sides(); }));
    return root;
  }, { label: 'Engine builder', className: 'ew-dialog', leave: shut => leave(shut) });
  stage?.destroy();
  return result || null;
}
