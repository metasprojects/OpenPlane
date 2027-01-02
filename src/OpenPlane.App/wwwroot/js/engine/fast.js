// The engine builder for ramjets and rockets: easy questions, every part, and a test stand. The same window as the jets' (workspace.js).
import { api } from '../api.js';
import { icon } from '../icons.js';
import { confirmDialog, esc, fmt, html, modal, showError, toast } from '../ui.js';
import { engineStage } from './stage.js';
import { buildFast, fastAnchor, fastParts } from './fastcut.js';
import { choices, slider, titled } from './controls.js';
import { kindOf, openShelf } from './shelf.js';
import { ramChart, rocketChart } from './charts.js';

const OTHERS = [['jet', 'A jet'], ['ram', 'A ramjet'], ['rocket', 'A rocket'], ['piston', 'Pistons and a propeller'], ['turboprop', 'Turboprop'], ['electric', 'Electric motor']];
/** The question at the top of every builder: what kind of engine. */
export const kindQuestion = (now, on) => choices('What pushes the plane?', OTHERS, now, on);
const LOOKS = [['cut', 'Cut open'], ['outside', 'Outside'], ['running', 'Running']];
const MIXES = [['auto', 'Pick it for me'], ['peroxide', 'Peroxide alone'], ['peroxide-alcohol', 'Peroxide and alcohol'], ['peroxide-kerosene', 'Peroxide and kerosene'], ['acid-kerosene', 'Nitric acid and kerosene'], ['oxygen-alcohol', 'Oxygen and alcohol'], ['oxygen-ammonia', 'Oxygen and ammonia'], ['oxygen-kerosene', 'Oxygen and kerosene'], ['oxygen-methane', 'Oxygen and methane']];
const FIRST = { ram: { thrust_kn: 40, best_mach: 2.5, year: 1960 }, rocket: { thrust_kn: 15, high: 0.3, year: 1957 } };
const cm = m => m >= 1 ? `${fmt(m, 2)} m` : `${fmt(m * 100, 1)} cm`, C = k => `${fmt(k - 273.15, 0)} °C`, kn = v => fmt(v, v < 10 ? 2 : v < 100 ? 1 : 0), clamp = (v, a, b) => Math.max(a, Math.min(b, v)), R = (v, d = 2) => +(+v).toFixed(d), pct = v => `${fmt(v * 100, 0)} %`;

/**
 * Opens it. Resolves with { kind, design, ask, name, numbers } to put in the plane, { other, engine } when another kind of engine is wanted after all, or null.
 * @param o.kind 'ram' | 'rocket'; o.design, o.ask what was made here before; o.thrust (kN) the plane's engine has now; o.plane { massKg, fuelKg, count }
 */
export async function openFastBuilder({ kind = 'ram', design = null, ask = null, name = 'Engine', thrust = 0, plane = null, kept = null } = {}) {
  const ram = kind === 'ram', D = ram ? 'ram_design' : 'rocket_design', A = ram ? 'ram_ask' : 'rocket_ask';
  let stage = null, leave = null;
  const result = await modal(close => {
    const first = () => ({ ...FIRST[kind], ...(thrust > 0 ? { thrust_kn: clamp(R(thrust, 1), 1, ram ? 150 : 300) } : {}) });
    const s = { ask: design ? ask : first(), design, mode: design && !ask ? 'full' : 'simple', look: 'cut', part: ram ? 'mouth' : 'chamber', made: null, what: null, run: ram ? { mach: 2.5, height_m: 11000, throttle: 1 } : { height_m: 0, mach: 0, throttle: 1 }, safe: null, kept };
    const root = html(`<div class="ew">
      <div class="ew-bar"><button type="button" class="btn" data-do="back">‹ Back to plane</button><input class="ew-name" aria-label="Engine name" maxlength="40" value="${esc(name)}"><button type="button" class="btn" data-do="save" title="Keep this engine for other planes">${icon('save')} Save</button><button type="button" class="btn" data-do="shelf">My engines</button><span class="ew-kind faint"></span>
        <span class="ew-seg" role="group" aria-label="View">${[['simple', 'Simple'], ['full', 'Full'], ['stand', 'Test stand']].map(([id, t]) => `<button type="button" data-mode="${id}">${t}</button>`).join('')}</span>
        <button type="button" class="btn primary" data-do="use">Put in my plane</button></div>
      <div class="ew-mid"><div class="ew-side ew-left"></div><div class="ew-centre"><div class="ew-stage"></div><span class="ew-seg ew-looks" role="group" aria-label="How to show the engine">${LOOKS.map(([id, t]) => `<button type="button" data-look="${id}">${t}</button>`).join('')}</span><div class="ew-say" hidden></div></div><div class="ew-side ew-right" hidden></div></div>
      <div class="ew-graphs"></div><div class="ew-nums" aria-live="polite"></div></div>`);
    const $ = q => root.querySelector(q), left = $('.ew-left'), right = $('.ew-right'), ask4 = body => api.post('/api/engines/fast', { ...s.run, ...body });

    let busy = false, again = false;
    async function work() {
      if (busy) { again = true; return; }
      busy = true;
      try {
        do {
          again = false;
          const easy = s.ask && s.mode === 'simple', made = await ask4(easy ? { [A]: s.ask } : { [D]: s.design });
          if (!root.isConnected && stage) return;
          s.made = made; if (easy) s.design = made[D]; s.safe ??= JSON.stringify(made[D]);
          s.what = s.mode === 'full' ? await whatIf() : null; results();
        } while (again);
      } catch (e) { showError(e); } finally { busy = false; }
    }
    const edit = change => { s.design = { ...s.design }; change(s.design); s.ask = null; work(); };
    const kinds = () => kindQuestion(kind, async v => { if (v === kind) return; if (await sure()) close({ other: v }); else sides(); });

    function simple() {
      right.hidden = true;
      if (!s.ask) {
        const e = html(`<div class="ew-q"><h4>You changed this engine part by part</h4><p class="faint">The easy questions would start it over. Carry on in Full, or start a new one here.</p><div class="ew-choices"><button type="button" data-go="full">Carry on in Full</button><button type="button" data-go="new">Start over</button></div></div>`);
        e.addEventListener('click', ev => { const b = ev.target.closest('[data-go]'); if (!b) return; if (b.dataset.go === 'full') mode('full'); else { s.ask = { ...FIRST[kind], thrust_kn: R(s.made.numbers.thrust_kn, 1), year: s.design.year }; sides(); work(); } });
        left.replaceChildren(kinds(), e); return;
      }
      const a = s.ask, set = (k, v) => { s.ask = { ...s.ask, [k]: v }; work(); }, most = ram ? 150 : 300;
      const strong = slider({ label: ram ? 'Thrust at its best speed' : 'Thrust on the ground', value: clamp(a.thrust_kn, 1, most), min: 1, max: most, step: 0.5, show: v => `${kn(v)} kN`, on: v => set('thrust_kn', v) });
      if (ram) left.replaceChildren(kinds(), titled('How strong?', strong), titled('How fast will the plane fly?', slider({ label: 'Its best speed', value: a.best_mach, min: 1.2, max: 4, step: 0.05, show: v => `Mach ${fmt(v, 2)}`, hint: 'It gives nothing standing still. Another engine has to take the plane past the speed of sound first.', on: v => set('best_mach', v) })),
        titled('How modern?', slider({ label: 'Made in', value: a.year, min: 1945, max: 2025, step: 5, show: v => String(v), on: v => set('year', v) })));
      else left.replaceChildren(kinds(), titled('How strong?', strong), titled('Where does it work?', slider({ label: '', value: a.high, min: 0, max: 1, step: 0.02, ends: ['Near the ground', 'Edge of space'], on: v => set('high', v) })), choices('What does it burn?', MIXES, a.mix || 'auto', v => set('mix', v === 'auto' ? undefined : v)),
        titled('How modern?', slider({ label: 'Made in', value: a.year, min: 1940, max: 2030, step: 1, show: v => String(v), hint: 'Newer pumps press harder, so the same push comes from a smaller engine.', on: v => set('year', v) })));
    }

    const PARTS = {
      mouth: { name: 'Mouth', note: () => cm(s.design.mouth_m), text: 'The plane\'s own speed rams the air in here and squeezes it. There is no compressor, so without speed there is no squeeze.',
        fields: d => [slider({ label: 'How wide', value: d.mouth_m, min: 0.1, max: 2, step: 0.01, show: cm, hint: 'Twice the width takes four times the air, and gives four times the thrust.', on: v => edit(x => { x.mouth_m = v; }) }), slider({ label: 'Made for', value: d.best_mach, min: 1.2, max: 4.5, step: 0.05, show: v => `Mach ${fmt(v, 2)}`, hint: 'Slower than this the air spills round the mouth; faster than this it wastes squeeze.', on: v => edit(x => { x.best_mach = v; }) }),
          choices('A pointed cone in it', [[true, 'Yes'], [false, 'No']], d.cone, v => edit(x => { x.cone = v; }))], step: ['If its mouth were 5 cm wider', d => { d.mouth_m = R(d.mouth_m + 0.05, 3); }] },
      burner: { name: 'Burner', note: () => C(s.design.burner_k), text: 'Fuel burns behind rings that hold the flame. Hotter gas leaves faster and pushes harder, but drinks more fuel.',
        fields: d => [slider({ label: 'How hot', value: d.burner_k, min: 1200, max: 2500, step: 10, show: C, on: v => edit(x => { x.burner_k = v; }) }), slider({ label: 'Made in', value: d.year, min: 1940, max: 2040, step: 1, show: v => String(v), on: v => edit(x => { x.year = v; }) })], step: ['If it burned 100 °C hotter', d => { d.burner_k += 100; }] },
      throat: { name: 'Throat', note: m => `${kn(m.numbers.thrust_kn)} kN`, text: 'Squeezes the hot gas out faster than sound. Its size is picked so that it passes just the air the mouth takes in at the speed the engine is made for.',
        fields: () => [html('<p class="faint">Change the speed the mouth is made for, and the throat follows.</p>')], step: ['If it were made for half a Mach more', d => { d.best_mach = R(d.best_mach + 0.5); }] },
      pumps: { name: 'Pumps', note: m => `${fmt(m.numbers.fuel_kg_min / 60, 1)} kg/s`, text: 'Force fuel and oxygen into the chamber against its pressure. This engine carries its oxygen along, so the tanks empty quickly.',
        fields: (d, m) => [choices('What it burns', MIXES.slice(1), d.mix, v => edit(x => { x.mix = v; })), html(`<p class="faint">A litre of the pair weighs ${fmt(m.numbers.kg_per_l, 2)} kg. Each kilogram pushes ${fmt(m.numbers.push_per_kg, 0)} N for a second.</p>`)], step: ['With the strongest pair', d => { d.mix = 'oxygen-methane'; }] },
      chamber: { name: 'Chamber', note: () => `${fmt(s.design.pressure_bar, 0)} bar`, text: 'The burning happens here. More pressure gets more push out of a smaller engine.',
        fields: d => [slider({ label: 'Pressure', value: d.pressure_bar, min: 5, max: 250, step: 1, show: v => `${fmt(v, 0)} bar`, hint: 'The first ones had 20, the X-15\'s 40, today\'s best 300.', on: v => edit(x => { x.pressure_bar = v; }) }), slider({ label: 'Throat behind it', value: d.throat_m, min: 0.02, max: 0.5, step: 0.001, show: cm, on: v => edit(x => { x.throat_m = v; }) }), choices('How many side by side', [1, 2, 3, 4, 5].map(n => [n, String(n)]), d.chambers, v => edit(x => { x.chambers = v; })), slider({ label: 'Made in', value: d.year, min: 1940, max: 2040, step: 1, show: v => String(v), on: v => edit(x => { x.year = v; }) })],
        step: ['With a tenth more pressure', d => { d.pressure_bar = R(d.pressure_bar * 1.1, 1); }] },
      bell: { name: 'Bell', note: () => `${fmt(s.design.bell, 1)} times its throat`, text: 'Lets the gas spread out and push on its walls. A wide bell is best in thin air; near the ground the thick air pushes back on it.',
        fields: d => [slider({ label: 'Its end is wider than its throat', value: d.bell, min: 1.5, max: 60, step: 0.5, show: v => `${fmt(v, 1)} times`, hint: 'By area. 3 to 8 suits a plane that starts on a runway.', on: v => edit(x => { x.bell = v; }) })], step: ['If its end were half again as wide', d => { d.bell = R(d.bell * 1.5, 1); }] },
    };
    async function whatIf() { const p = PARTS[s.part], d = { ...s.design }; p.step[1](d); return { title: p.step[0], made: await ask4({ [D]: d }) }; }
    const ids = () => fastParts(s.made || { [D]: s.design || {} });
    function full() {
      const list = html(`<div class="ew-parts" role="group" aria-label="Parts, front to back"><h4>Parts, front to back</h4>${ids().map((id, i) => `<button type="button" data-part="${id}" aria-pressed="${id === s.part}"><i>${i + 1}</i><span>${PARTS[id].name}</span><small>${esc(PARTS[id].note(s.made))}</small></button>`).join('')}</div>`);
      list.addEventListener('click', ev => { const b = ev.target.closest('[data-part]'); if (b) pick(b.dataset.part); });
      const p = PARTS[s.part]; left.replaceChildren(list); right.hidden = false;
      right.replaceChildren(html(`<div><h3>${p.name}</h3><p class="faint">${esc(p.text)}</p></div>`), ...p.fields(s.design, s.made), html('<div class="ew-what"></div>')); what();
    }
    function what() {
      const box = right.querySelector('.ew-what'); if (!box) return; if (!s.what) { box.innerHTML = ''; return; }
      const a = s.made.numbers, b = s.what.made.numbers, pc = (x, y) => (y / x - 1) * 100;
      const rows = ram ? [['Thrust at its best speed', pc(a.thrust_kn, b.thrust_kn), 1], ['Thrust at Mach 1.2', pc(a.slow_kn, b.slow_kn), 1], ['Thrust when faster still', pc(a.faster_kn, b.faster_kn), 1], ['Fuel at its best speed', pc(a.fuel_kg_min, b.fuel_kg_min), -1], ['Weight', pc(a.weight_kg, b.weight_kg), -1]]
        : [['Thrust on the ground', pc(a.thrust_kn, b.thrust_kn), 1], ['Thrust at 20 km', pc(a.high_kn, b.high_kn), 1], ['Fuel and oxygen', pc(a.fuel_kg_min, b.fuel_kg_min), -1], ['Push for each kilogram', pc(a.push_per_kg, b.push_per_kg), 1], ['Weight', pc(a.weight_kg, b.weight_kg), -1]];
      box.innerHTML = `<h4>${esc(s.what.title)}</h4><table>${rows.map(([n, v, good]) => { const same = !isFinite(v) || Math.abs(v) < 0.05; return `<tr><td>${n}</td><td class="${same ? '' : v * good > 0 ? 'up' : 'dn'}">${same ? 'the same' : `${v > 0 ? '+' : '−'}${fmt(Math.abs(v), 1)} %`}</td></tr>`; }).join('')}</table>`;
    }

    const TRY = ram ? [['Standing still', { mach: 0, height_m: 0 }], ['Just past sound', { mach: 1.2, height_m: 9000 }], ['Its best speed', null], ['Very high', { mach: 3, height_m: 20000 }]] : [['Take-off', { height_m: 0 }], ['Climb', { height_m: 8000 }], ['High', { height_m: 20000 }], ['Edge of space', { height_m: 30000 }]];
    function stand() {
      const r = s.run, set = (k, v) => { s.run = { ...s.run, [k]: v }; work(); };
      const tries = html(`<div class="ew-q"><h4>Try</h4><div class="ew-choices">${TRY.map(([n], i) => `<button type="button" data-i="${i}">${n}</button>`).join('')}</div></div>`);
      tries.addEventListener('click', ev => { const b = ev.target.closest('[data-i]'); if (!b) return; s.run = { ...s.run, throttle: 1, ...(TRY[b.dataset.i][1] || { mach: s.design.best_mach, height_m: 11000 }) }; stand(); work(); });
      left.replaceChildren(titled('Run it', slider({ label: 'Throttle', value: r.throttle, min: 0, max: 1, step: 0.01, show: pct, on: v => set('throttle', v) }), ...(ram ? [slider({ label: 'Speed', value: r.mach, min: 0, max: 4, step: 0.05, show: v => `Mach ${fmt(v, 2)}`, on: v => set('mach', v) })] : []), slider({ label: 'Height', value: r.height_m, min: 0, max: 30000, step: 250, show: v => `${fmt(v, 0)} m`, on: v => set('height_m', v) })), tries);
      right.hidden = false; now();
    }
    function now() {
      if (s.mode !== 'stand' || !s.made) return; const p = s.made.now, k = plane?.count || 1, tank = plane?.fuelKg > 0 && p.fuel_kg_min > 0 ? `<tr><td>Your tanks last</td><td>${fmt(plane.fuelKg / p.fuel_kg_min / k, 1)} min</td></tr>` : '';
      right.innerHTML = `<h4>Right now</h4><table><tr><td>Thrust</td><td>${kn(p.thrust_kn)} kN</td></tr><tr><td>${ram ? 'Fuel' : 'Fuel and oxygen'}</td><td>${fmt(p.fuel_kg_min, 1)} kg/min</td></tr>${ram ? `<tr><td>Air through it</td><td>${fmt(p.air_kg_s, 1)} kg/s</td></tr>` : `<tr><td>Push for each kilogram</td><td>${fmt(p.push_per_kg, 0)} N·s</td></tr>`}${tank}</table>${ram && p.thrust_kn < 0.02 * s.made.numbers.thrust_kn ? '<p class="faint">Too slow: no air is rammed in, so nothing pushes.</p>' : ''}`;
    }

    function results() {
      const m = s.made, n = m.numbers, d = m[D];
      $('.ew-nums').innerHTML = (ram ? [['Thrust', kn(n.thrust_kn), `kN at Mach ${fmt(d.best_mach, 2)}`], ['At Mach 1.2', kn(n.slow_kn), 'kN'], ['Standing still', '0', 'kN'], ['Fuel', fmt(n.fuel_kg_min, 1), 'kg/min']] : [['Thrust on the ground', kn(n.thrust_kn), 'kN'], ['At 20 km', kn(n.high_kn), 'kN'], ['Fuel and oxygen', fmt(n.fuel_kg_min, 0), 'kg/min'], ['Push for each kilogram', fmt(n.push_per_kg, 0), 'N·s']])
        .concat([['Weight', fmt(n.weight_kg, 0), 'kg'], ['Size', `${fmt(n.width_m, 2)} × ${fmt(n.length_m, 2)}`, 'm']]).map(([t, v, u]) => `<div><small>${t}</small><b>${v}</b><u>${u}</u></div>`).join('');
      $('.ew-kind').textContent = ram ? 'ramjet' : `rocket, ${(MIXES.find(x => x[0] === d.mix) || ['', ''])[1].toLowerCase()}`;
      const look = s.mode === 'stand' ? 'running' : s.look, labels = look === 'outside' || s.mode === 'stand' ? [] : fastParts(m).map(id => ({ id, name: PARTS[id].name, text: PARTS[id].note(m) })), burning = look === 'running' && (s.mode !== 'stand' || m.now.thrust_kn > 0);
      stage ||= engineStage($('.ew-stage'), { build: buildFast, anchor: fastAnchor, onPick: id => { if (s.mode !== 'stand') { if (s.mode === 'simple') mode('full', id); else pick(id); } } });
      const same = JSON.stringify([d, look, s.mode, s.part, burning]);
      if (same !== s.shown) { s.shown = same; stage.show(m, { look, labels, selected: s.mode === 'full' ? s.part : null, burning, side: [-0.5, 0.24, 0.8], speed: 0.8 }); }
      $('.ew-say').innerHTML = s.mode === 'simple' && s.ask ? say(n, d) : ''; $('.ew-say').hidden = s.mode !== 'simple' || !s.ask;
      if (s.mode === 'full') { root.querySelectorAll('[data-part]').forEach(b => { const t = b.querySelector('small'); if (t && PARTS[b.dataset.part]) t.textContent = PARTS[b.dataset.part].note(m); }); what(); }
      const box = $('.ew-graphs'); box.hidden = s.mode !== 'stand'; if (!box.hidden) { now(); box.replaceChildren(ram ? ramChart(m, s.run) : rocketChart(m, s.run)); }
    }
    function say(n, d) {
      const k = plane?.count || 1, words = ['No', 'One', 'Two', 'Three', 'Four', 'Five', 'Six'], w = plane?.massKg > 0 ? n.thrust_kn * 1000 * k / plane.massKg / 9.81 : 0, whose = k === 1 ? 'It pushes' : `${words[k] || k} of these push`;
      const mins = plane?.fuelKg > 0 ? plane.fuelKg / Math.max(1e-6, n.fuel_kg_min * k) : 0;
      if (ram) return `<h3>A pipe that wakes up past the speed of sound</h3><p>${w ? `${whose} your ${fmt(plane.massKg / 1000, 1)} ton plane at <b>${fmt(w, 2)} times its weight</b> at Mach ${fmt(d.best_mach, 1)}. ` : ''}Put a jet or a rocket beside it for take-off. A plane with nothing but ramjets gets a booster until Mach 1.6.</p>`;
      return `<h3>Huge push, for a short time</h3><p>${w ? `${whose} your ${fmt(plane.massKg / 1000, 1)} ton plane at <b>${fmt(w, 2)} times its weight</b>.` : `It pushes <b>${fmt(n.thrust_kn * 1000 / 9.81 / n.weight_kg, 0)} times its own weight</b>.`}${mins ? ` Full tanks last <b>${fmt(mins, 1)} minutes</b> at full thrust.` : ''} It works at any height, because it brings its own oxygen.</p>`;
    }

    const sure = async () => !s.made || JSON.stringify(s.made[D]) === s.safe || confirmDialog({ title: 'Leave without this engine?', body: 'It isn\'t in your plane yet. "Save" keeps it in My engines, "Put in my plane" uses it now.', confirm: 'Leave', cancel: 'Stay here' });
    leave = async shut => { const list = $('.ew-shelf'); if (list) { list.remove(); $('[data-do=shelf]').focus(); return; } if (await sure()) shut(null); };
    /** Another engine takes this one's place; the one before comes back with Undo. */
    async function take(e, undo = true) {
      if (kindOf(e) !== kind) { if (await sure()) close({ other: kindOf(e), engine: e }); return; }
      const was = { id: s.kept?.id, name: $('.ew-name').value, [D]: s.design, [A]: s.ask };
      s.design = e[D]; s.ask = e[A] || null; s.kept = e.id ? { id: e.id, name: e.name } : null; $('.ew-name').value = e.name; if (s.mode === 'simple' && !s.ask) s.mode = 'full';
      marks(); work().then(() => { if (s.made) sides(); });
      if (undo) toast(`"${e.name}" is in the builder.`, { action: { label: 'Undo', run: () => { if (root.isConnected) take(was, false); } } });
    }
    async function save() {
      const name = $('.ew-name').value.trim();
      try {
        const { engine } = await api.post('/api/engines/saved', { id: s.kept?.name === name ? s.kept.id : undefined, name, [D]: s.design, [A]: s.ask || undefined }), same = s.kept?.id === engine.id;
        s.kept = { id: engine.id, name: engine.name }; s.safe = JSON.stringify(engine[D]); $('.ew-name').value = engine.name; toast(same ? `Brought "${engine.name}" up to date in My engines.` : `Saved "${engine.name}" in My engines, for any plane.`, { kind: 'good' });
      } catch (e) { showError(e); }
    }
    const sides = () => { if (s.mode === 'simple') simple(); else if (s.mode === 'full') full(); else stand(); };
    function pick(id) { if (!ids().includes(id)) return; s.part = id; full(); work(); }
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
      else if (b.dataset.do === 'use') { if (s.made) close({ kind, design: s.design, ask: s.ask, name: $('.ew-name').value.trim() || 'Engine', numbers: s.made.numbers }); }
      else if (b.dataset.mode) { if (b.dataset.mode !== s.mode && s.made) mode(b.dataset.mode); }
      else if (b.dataset.look) { s.look = b.dataset.look; marks(); results(); }
    });
    marks(); if (s.ask) simple(); requestAnimationFrame(() => work().then(() => { if (s.made) sides(); }));
    return root;
  }, { label: 'Engine builder', className: 'ew-dialog', leave: shut => leave(shut) });
  stage?.destroy();
  return result || null;
}
