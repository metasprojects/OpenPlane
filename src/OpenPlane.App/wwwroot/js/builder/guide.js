// "Your first plane": seven easy steps beside the 3D view, for someone who has never built one. It takes the place of the tools while it runs; what a
// pick makes is worked out in guideplane.js with the builder's own functions. Where it stands is kept with the plane (spec.editor.guide, all text), so a
// plane closed halfway goes on there, and every step is one step of undo.
import { api, getStatus } from '../api.js';
import { html, esc, showError } from '../ui.js';
import { icon } from '../icons.js';
import { numberOf } from './numbers.js';
import { SCHEMES } from './camo.js';
import { thumb } from './paintmode.js';
import { mainWing } from './tips.js';
import { PAINT, skinOf, paintCoat, pictureFile } from './coat.js';
import { ask } from './sheetwork.js';
import { KINDS, WINGS, SIZE, FAR, SEATS, loadsFor, seatsFor, enginesFor, makePlane, wrongWith, armament } from './guideplane.js';

const BODY = 'M50 2 C53 8 54 16 54 28 L54 54 L46 54 L46 28 C46 16 47 8 50 2Z M54 48 L68 56 L68 59 L46 56 L32 59 L32 56 L46 48Z';
const top = (wing, body = BODY) => `<svg viewBox="0 0 100 60" aria-hidden="true"><path class="wg" d="${wing}"/><path class="bd" d="${body}"/></svg>`;
const pic = inner => `<svg viewBox="0 0 100 60" aria-hidden="true">${inner}</svg>`;
// A nozzle seen from the side, with what comes out of it.
const nozzle = (flame, turn = 0) => pic(`<path class="bd" d="M6 16 L50 18 L50 42 L6 44Z"/><g transform="rotate(${turn} 50 30)"><path class="bd" d="M52 18 L66 22 L66 38 L52 42Z"/>${flame ? '<path class="wg" d="M68 23 C80 24 90 27 97 30 C90 33 80 36 68 37Z"/>' : '<path class="wg" d="M68 26 C72 27 76 29 79 30 C76 31 72 33 68 34Z"/>'}</g>`);
const propeller = pointed => pic(`<path class="bd" d="M34 ${pointed ? 22 : 16} L92 20 L92 40 L34 ${pointed ? 38 : 44}Z"/><path class="wg" d="M26 30 C26 24 30 22 34 22 L34 38 C30 38 26 36 26 30Z M28 4 C32 10 32 20 30 27 L27 27 C25 20 25 10 28 4Z M28 56 C32 50 32 40 30 33 L27 33 C25 40 25 50 28 56Z"/>`);
const missile = (x, y, s = 1, cls = 'wg') => `<path class="${cls}" transform="translate(${x} ${y}) scale(${s})" d="M0 0 C1.6 3 2 6 2 9 L2 30 L6 36 L6 39 L-6 39 L-6 36 L-2 30 L-2 9 C-2 6 -1.6 3 0 0Z"/>`, bomb = (x, y) => `<path class="wg" transform="translate(${x} ${y})" d="M0 0 C5 4 6 10 5 18 L2 27 L6 33 L-6 33 L-2 27 L-5 18 C-6 10 -5 4 0 0Z"/>`;
const PICTURES = {
  kind: { fighter: top(WINGS.swept.path), trainer: top(WINGS.straight.path), strike: top('M50 20 L84 42 L84 48 L50 44 L16 48 L16 42Z', 'M50 2 C55 8 57 16 57 26 L57 54 L43 54 L43 26 C43 16 45 8 50 2Z M57 47 L72 56 L72 59 L50 56 L28 59 L28 56 L43 47Z'), bomber: top(WINGS.long.path, 'M50 2 C55 5 56 12 56 20 L54 54 L46 54 L44 20 C44 12 45 5 50 2Z M53 49 L70 55 L70 58 L50 56 L30 58 L30 55 L47 49Z') },
  engine: { burner: nozzle(true), calm: nozzle(false), moving: nozzle(true, 14), piston: propeller(false), turboprop: propeller(true) },
  seat: { own: pic('<path class="bd" d="M8 52 C14 18 86 18 92 52Z"/><rect class="wg" x="36" y="6" width="28" height="18" rx="2"/><rect class="sc" x="24" y="32" width="20" height="16" rx="1.5"/><rect class="sc" x="56" y="32" width="20" height="16" rx="1.5"/>'), dials: pic('<path class="bd" d="M8 52 C14 12 86 12 92 52Z"/><circle class="wg" cx="50" cy="32" r="9"/><circle class="sc" cx="30" cy="36" r="7"/><circle class="sc" cx="70" cy="36" r="7"/><circle class="sc" cx="38" cy="20" r="4"/><circle class="sc" cx="62" cy="20" r="4"/>'), screens: pic('<path class="bd" d="M8 52 C14 12 86 12 92 52Z"/><rect class="wg" x="20" y="22" width="60" height="25" rx="2"/>'), strike: pic('<path class="bd" d="M8 52 C14 12 86 12 92 52Z"/><rect class="sc" x="18" y="28" width="18" height="18" rx="1.5"/><rect class="wg" x="39" y="20" width="22" height="28" rx="1.5"/><rect class="sc" x="64" y="28" width="18" height="18" rx="1.5"/>') },
  weapons: { none: top(WINGS.straight.path), mix: pic(missile(28, 10) + bomb(50, 13) + missile(72, 10)), dogfight: pic(missile(22, 15, 0.8) + missile(40, 15, 0.8) + missile(60, 15, 0.8) + missile(78, 15, 0.8)), far: pic(missile(36, 4, 1.35) + missile(64, 4, 1.35)), ground: pic(bomb(26, 13) + bomb(50, 13) + bomb(74, 13)) },
};

const STEPS = [
  { id: 'kind', name: 'Plane', next: '', title: 'What do you want to fly?', says: 'Pick one to start from. It is finished and it flies. In the next steps you make it yours.', yaw: -43, pitch: 24 },
  { id: 'wing', name: 'Wing', next: 'the wing', title: 'Which wing?', says: 'It decides how tight the plane turns. Click one and the plane changes at once.', yaw: -38, pitch: 48 },
  { id: 'engine', name: 'Engine', next: 'the engine', title: 'Which engine?', says: 'The engine decides how fast it goes and how far it gets on its fuel.', yaw: -142, pitch: 16 },
  { id: 'seat', name: 'Seat', next: 'the seat', title: 'Where do you sit?', says: 'This is what you see when you fly it.', yaw: -50, pitch: 34 },
  { id: 'weapons', name: 'Weapons', next: 'the weapons', title: 'What does it carry?', says: 'Each weapon goes where it fits. You can come back and change it any time.', yaw: -28, pitch: 4 },
  { id: 'coat', name: 'Coat', next: 'the coat', title: 'Which coat?', says: 'Pick the colours, then how long the plane has been in use.', yaw: -62, pitch: 20 },
  { id: 'fly', name: 'Fly', next: 'fly it', title: 'Ready to fly', says: 'Everything it needs is there. Take it up here first, or start the game with it.', yaw: -36, pitch: 8 },
];
const METERS = [['speed', 'Top speed'], ['turn', 'Turning'], ['land', 'Easy to land']];
const WITH_METERS = ['kind', 'wing', 'engine', 'weapons'];
const OWN_COAT = { name: 'As it comes' }, WEAR = { min: 0, max: 2, usual: 0.6 };
const coatOf = id => (id === 'own' ? OWN_COAT : SCHEMES.find(s => s.name === id) || OWN_COAT);
/** What a kind of plane starts with. */
const usual = kind => ({ kind, wing: KINDS[kind].wing, size: SIZE.usual, engine: KINDS[kind].engine, far: KINDS[kind].far ?? FAR.usual, seat: KINDS[kind].seat || 'own', weapons: KINDS[kind].weapons || 'mix', coat: 'own', wear: WEAR.usual });
const NUMBERS = ['size', 'far', 'wear', 'speed', 'turn', 'land', 'rough'];
const read = g => { const o = { step: 'kind', ...usual(KINDS[g?.kind] ? g.kind : 'fighter') }; for (const [k, v] of Object.entries(g || {})) { if (!NUMBERS.includes(k)) o[k] = v; else if (Number.isFinite(+v)) o[k] = +v; } return o; };
const write = g => Object.fromEntries(Object.entries(g).filter(([, v]) => v != null).map(([k, v]) => [k, String(v)]));

/** ctx = { S, vp, root, change, undo, redo, normalize, analyze(spec), putKit(spec, answer), flyNow, testFly, cockpitView, leave }, all from the builder. */
export function startGuide(ctx) {
  const { S, vp, root } = ctx, panel = html('<section class="gd" aria-label="Your first plane"></section>'), $ = s => panel.querySelector(s);
  const out = html('<button type="button" class="btn gd-out">Leave the guide, keep the plane</button>');
  const kept = html('<span class="gd-kept">Saved as you go</span>');      // (the draft)
  let g = read(S.spec.editor.guide), firstPick = true, gone = false, busy = null, dirty = false, drawing = null, made = null, inside = true, camera = null, error = '';
  const step = () => STEPS.find(s => s.id === g.step) || STEPS[0], at = () => STEPS.indexOf(step());

  // ------------------------------------------------------------ the plane

  const shapeKey = c => JSON.stringify(['kind', 'wing', 'size', 'engine', 'far', 'seat', 'weapons'].map(k => c[k]));
  /** The plane becomes this one: a step of undo for the first pick of a step, part of that step for the next ones. */
  function put(next) {
    const keep = { id: S.spec.id, name: S.spec.name };
    ctx.change(s => { for (const k of Object.keys(s)) delete s[k]; Object.assign(s, ctx.normalize(next), keep); s.editor = { hidden: guns(next), locked: [], guide: write(g) }; }, true, { outline: true, title: true, inspector: false, join: !firstPick });
    firstPick = false;
  }
  /** What is drawn for the builder's own use only: a gun's yellow barrel, and the green stand-in on a station that carries nothing. Out of sight here. */
  const guns = s => [...(s.guns || []).map(x => `gun:${x.id}`), ...(s.hardpoints || []).filter(h => !h.carries).map(h => `hardpoint:${h.id}`)];
  const keepStep = () => ctx.change(s => { s.editor.guide = write(g); }, true, { join: true, inspector: false });

  async function build() {
    const c = { ...g }, key = shapeKey(c);
    if (made?.key !== key) made = { key, looks: new Map(), ...(await makePlane(c, { analyze: ctx.analyze, putKit: ctx.putKit })) };
    if (dirty || gone) return;
    const coat = await firstLook(c); if (dirty || gone) return;
    const next = JSON.parse(JSON.stringify(coat?.spec || made.spec));
    if (coat) wearing(next, coat.done.get(c.wear) || coat.quick);
    if (coat && !coat.done.has(c.wear)) g.rough = 1; else delete g.rough;
    put(next); if (g.step === 'seat' && inside) sit(); else reframe();
    if (coat) fineCoat(coat, c.wear);
  }

  // The coat: one of the builder's own schemes over the whole plane, or the plane's own colours on a wing that is not its own any more. Its colours are
  // there at once; the panel lines, the lettering and the dirt are drawn while the player goes on.
  const wearing = (s, n) => { for (const k of PAINT) delete s[k]; s.paint_sheet = n.sheet; if (n.relief) s.paint_relief = n.relief; (s.paint ??= {}).skin = n.smooth ? 'smooth' : 'panels'; };
  async function firstLook(c) {
    const had = made.looks.get(c.coat); if (had) return had;
    const own = c.coat === 'own', k = KINDS[c.kind]; if (own && (!made.spec.paint_sheet || (c.wing === k.wing && Math.abs(c.size - 1) < 0.005))) return null;
    const mine = made, spec = JSON.parse(JSON.stringify(mine.spec)), how = { vp, spec, sourceMeshes: S.sourceMeshes, scheme: coatOf(c.coat), letters: !own, base: null }; let keys = null;
    if (own) {
      const w = mainWing(spec); keys = new Set([`wing:${w.id}`]);
      how.base = { sheet: await pictureFile(vp, spec.paint_sheet), relief: spec.paint_relief ? await pictureFile(vp, spec.paint_relief) : null };
      how.scheme = k.scheme || { type: 'solid', colors: [(await ask('mainColour', { file: how.base.sheet, areas: Object.values(w.paint_area || {}) })) || '#8c949b'] };
      if (dirty || gone) return null;
    }
    how.skin = skinOf(vp, spec, S.sourceMeshes, keys);
    const quick = await paintCoat({ ...how, stop: () => dirty || gone }); if (!quick) return null;
    quick.smooth = own;      // (the other parts have their lines already)
    const look = { spec, how, quick, done: new Map() }; mine.looks.set(c.coat, look); return look;
  }
  /** The real coat in place of the first look, as part of the same step of undo. It is still finished when the guide is left meanwhile, as long as the plane wears that first look. */
  function fineCoat(look, wear, after = 700) {
    if (drawing) drawing.stopped = true; if (look.done.has(wear)) { drawing = null; return; }
    const job = drawing = { stopped: false }, off = () => job.stopped || S.destroyed || (gone && (!!S.paint || S.startingPaint || S.spec.paint_sheet !== look.quick.sheet));
    job.ready = (async () => {
      await new Promise(r => setTimeout(r, after)); if (off()) return;
      const n = await paintCoat({ ...look.how, wear, size: 4096, detail: true, stop: off }); if (!n || off()) return;
      look.done.set(wear, n); delete g.rough; drawing = null;
      ctx.change(s => { wearing(s, n); if (!gone) s.editor.guide = write(g); }, true, { join: true, inspector: false }); refresh();
    })().catch(e => { if (drawing === job) drawing = null; if (!gone) showError(e, "Couldn't finish the paint:"); });
  }
  /** Waits until the coat is the real one. */
  async function coatDone() {
    await idle(); if (gone || !g.rough) return;
    if (!drawing) { firstPick = false; await work(); }
    refresh(true); await drawing?.ready;
  }
  const rest = () => { if (drawing) { drawing.stopped = true; drawing = null; } };
  function work() {
    dirty = true; rest();
    busy ||= (async () => {
      try { while (dirty && !gone) { dirty = false; await build(); } error = ''; }
      catch (e) { if (!gone) { g = { ...read(S.spec.editor.guide), step: g.step }; made = null; error = "That didn't work, the plane is as it was."; showError(e); } }
      finally { busy = null; if (!gone) refresh(); }
    })();
    panel.classList.add('busy');
    return busy;
  }
  const idle = async () => { while (busy) await busy; };

  function pick(o) {
    if (o.kind) { const named = Object.values(KINDS).some(k => k.plane === S.spec.name); if (named) S.spec.name = KINDS[o.kind].plane; o = { ...usual(o.kind), ...o }; }
    Object.assign(g, o); refresh(); work();
  }

  // ------------------------------------------------------------ the view

  const look = () => { const r = vp.activeRig; return [r.yaw, r.pitch, r.dist, r.cockpit].join(); };
  /** At the pilot's eye, looking a little down at the panel. */
  function sit() { ctx.cockpitView(); const r = vp.activeRig; if (r.cockpit) { r.pitch = 9; r.update(); vp.requestRender(); } }
  function frame() {
    const s = step(), r = vp.activeRig;
    if (s.id === 'seat' && inside) { sit(); return; }
    r.leaveCockpit(); r.orthographic = r.autoOrtho = false; r.view = 'user'; r.yaw = s.yaw; r.pitch = s.pitch; r.update();
    vp.frameBox(null); r.dist *= 0.84; r.update(); vp.requestRender(); camera = look();
  }
  /** The plane got bigger or smaller: in full view again, unless the player has turned it. */
  function reframe() { if (camera === look()) frame(); }
  let turn = null;
  const mine = e => e.target === vp.canvas && !vp.lentOut;
  const onDown = e => { if (!mine(e) || e.button === 1) return; e.stopPropagation(); if (e.button === 0) { turn = { x: e.clientX, y: e.clientY }; vp.canvas.setPointerCapture(e.pointerId); } };
  const onMove = e => { if (!mine(e) || e.buttons === 4) return; e.stopPropagation(); if (!turn) return; vp.activeRig.orbit(e.clientX - turn.x, e.clientY - turn.y); turn = { x: e.clientX, y: e.clientY }; vp.requestRender(); };
  const onUp = e => { if (turn && mine(e)) { turn = null; e.stopPropagation(); } };
  const wrap = vp.canvas.parentElement;
  for (const [n, f] of [['pointerdown', onDown], ['pointermove', onMove], ['pointerup', onUp], ['pointercancel', onUp]]) wrap.addEventListener(n, f, true);

  // ------------------------------------------------------------ the numbers

  const values = a => ({ speed: numberOf(a, 'speed')?.read(a), turn: numberOf(a, 'turn')?.read(a), land: numberOf(a, 'slowest')?.read(a) });
  const share = { speed: v => v / 2400, turn: v => v / 36, land: v => (380 - v) / 270 };
  const word = (k, v, was) => {
    if (was == null) { const s = share[k](v); return s > 0.72 ? 'very good' : s > 0.48 ? 'good' : s > 0.26 ? 'fair' : 'poor'; }
    const d = (k === 'land' ? was - v : v - was) / Math.max(1, Math.abs(was)), much = Math.abs(d) > 0.1;
    return Math.abs(d) < 0.003 ? 'as before' : Math.abs(d) < 0.015 ? 'about the same' : `${much ? '' : 'a bit '}${d > 0 ? 'better' : 'worse'}`;
  };
  const meters = a => {
    const v = a?.flight ? values(a) : {};
    for (const [k] of METERS) {
      // (the numbers are worked out without weapons, so that step compares nothing and says so)
      const el = $(`[data-m=${k}]`), n = v[k], was = g.step === 'weapons' ? undefined : g[k]; if (!el) return;
      const to = x => `${Math.round(100 * Math.max(0.03, Math.min(1, share[k](x))))}%`, known = Number.isFinite(n);
      el.querySelector('u').style.width = known ? to(n) : '0'; const mark = el.querySelector('s'); mark.hidden = !(known && Number.isFinite(was)); if (!mark.hidden) mark.style.left = to(was);
      el.querySelector('em').textContent = !known ? '' : k === 'speed' ? `${Math.round(n).toLocaleString('en-US')} km/h` : word(k, n, was);
    }
  };
  const nowValues = () => { const a = made?.key === shapeKey(g) ? made.analysis : S.analysis; return a?.flight ? values(a) : {}; };

  // ------------------------------------------------------------ the panel

  const card = (k, id, picture, name, says) => `<button type="button" class="gd-card" data-k="${k}" data-v="${esc(id)}" aria-pressed="false">${picture}<b>${esc(name)}</b>${says ? `<span>${esc(says)}</span>` : ''}</button>`;
  const slider = (k, r, a, b, label) => `<div class="gd-size"><label for="gd-${k}">${label}</label><input type="range" id="gd-${k}" data-r="${k}" min="${r.min}" max="${r.max}" step="0.05"><div aria-hidden="true"><span>${a}</span><span>${b}</span></div></div>`;
  const cards = list => `<div class="gd-cards${list.length === 4 || list.length === 2 ? ' two' : ''}" role="group">${list.join('')}</div>`;
  const inner = {
    kind: () => cards(Object.entries(KINDS).map(([id, k]) => card('kind', id, PICTURES.kind[id], k.name, k.says))),
    wing: () => cards(Object.entries(WINGS).map(([id, w]) => card('wing', id, top(w.path), w.name, w.says))) + slider('size', SIZE, 'Small, faster', 'Big, turns tighter', 'Size'),
    engine: () => cards(enginesFor(S.spec).map(([id, name, says]) => card('engine', id, PICTURES.engine[id], name, says))) + slider('far', FAR, 'Speed', 'Distance', 'Built for'),
    seat: () => cards(seatsFor(g.kind).map(([id, s]) => card('seat', id, PICTURES.seat[id], s.name, s.says))) + `<div class="gd-see" role="group" aria-label="View"><button type="button" class="btn" data-see="in">From the seat</button><button type="button" class="btn" data-see="out">From outside</button></div>`,
    weapons: () => cards(loadsFor(S.spec, g.kind).map(([id, l]) => card('weapons', id, PICTURES.weapons[id], l.name, l.says))),
    coat: () => cards([card('coat', 'own', `<i class="gd-own">${icon('brush')}</i>`, OWN_COAT.name, ''), ...SCHEMES.map(s => card('coat', s.name, `<img src="${thumb(s)}" alt="">`, s.name, ''))]) + `<div data-wear>${slider('wear', WEAR, 'Fresh from the factory', 'Well used', 'Wear')}</div>`,
    fly: () => `<div class="gd-sum"></div><div class="gd-fly"><button type="button" class="btn primary" data-do="here">Fly it here</button><button type="button" class="btn" data-do="game">Fly it in Nuclear Option</button></div><div class="gd-game" role="status"></div><p class="gd-after">Next: open it in the full builder and change anything you like. Every step you did is a normal part of the plane.</p>`,
  };
  function render(focus = true) {
    const s = step(), i = at(), after = STEPS[i + 1];
    panel.innerHTML = `<div class="gd-in"><div class="gd-steps" aria-hidden="true">${STEPS.map((_, k) => `<i class="${k < i ? 'done' : k === i ? 'on' : ''}"></i>`).join('')}</div>
      <div class="gd-now"><span>Your first plane</span><span>${i + 1} of ${STEPS.length} · ${s.name}</span></div>
      <h2 tabindex="-1">${s.title}</h2><p>${s.says}</p>${inner[s.id]()}
      ${WITH_METERS.includes(s.id) ? `<div class="gd-m">${METERS.map(([k, n]) => `<div data-m="${k}"><span>${n}</span><div class="br"><u></u><s hidden></s></div><em></em></div>`).join('')}${s.id === 'weapons' ? '<p>Measured without weapons. They add weight and drag.</p>' : ''}</div>` : ''}
      <div class="gd-say" role="status"></div></div>
      <div class="gd-ft">${i ? '<button type="button" class="btn" data-do="back">Back</button>' : ''}<button type="button" class="icon-btn" data-do="undo" title="Undo (Ctrl+Z)" aria-label="Undo">${icon('undo')}</button><span class="grow"></span>
        ${after ? `<button type="button" class="btn primary" data-do="next">Next: ${after.next}</button>` : '<button type="button" class="btn" data-do="leave">Open the full builder</button>'}</div>`;
    panel.querySelectorAll('.gd-card').forEach(b => b.onclick = () => { const { k, v } = b.dataset; if (g[k] !== v || error) pick({ [k]: v }); });
    panel.querySelectorAll('[data-r]').forEach(r => { r.value = g[r.dataset.r]; const set = () => { if (Math.abs(g[r.dataset.r] - r.value) > 1e-6) pick({ [r.dataset.r]: +r.value }); }; if (r.dataset.r === 'wear') r.onchange = set; else { let t; r.oninput = () => { clearTimeout(t); t = setTimeout(set, 120); }; r.onchange = () => { clearTimeout(t); set(); }; } });
    panel.querySelectorAll('[data-see]').forEach(b => b.onclick = () => { inside = b.dataset.see === 'in'; frame(); refresh(); });
    panel.querySelectorAll('[data-do]').forEach(b => b.onclick = () => DO[b.dataset.do]());
    refresh(); if (focus) $('h2').focus({ preventScroll: true });
  }
  /** What is picked, the meters and the words: changed in place, so the keyboard stays where it is and nothing flickers. */
  function refresh(waits = false) {
    if (gone) return;
    panel.classList.toggle('busy', !!busy);
    panel.querySelectorAll('.gd-card').forEach(b => { b.setAttribute('aria-pressed', String(g[b.dataset.k] === b.dataset.v)); });
    panel.querySelectorAll('[data-r]').forEach(r => { if (document.activeElement !== r) r.value = g[r.dataset.r]; });
    panel.querySelectorAll('[data-see]').forEach(b => b.setAttribute('aria-pressed', String((b.dataset.see === 'in') === inside)));
    const wear = $('[data-wear]'); if (wear) wear.hidden = g.coat === 'own';
    $('.gd-say').textContent = error || (waits ? 'One moment: the paint is being finished.' : g.rough && !busy && (g.step === 'coat' || g.step === 'fly') ? 'The panel lines and the dirt are still being drawn. You can go on.' : '');
    $('[data-do=undo]').disabled = !S.past.length;
    if (!busy || !made) meters(made?.key === shapeKey(g) ? made.analysis : S.analysis);
    if (g.step === 'fly') summary();
  }
  function summary() {
    const wrong = S.analysis ? wrongWith(S.analysis) : [], ok = S.analysis && !busy && !wrong.length, engine = S.spec.engines?.[0], size = g.size > 1.04 ? ', bigger' : g.size < 0.96 ? ', smaller' : '';
    const rows = [['Wing', WINGS[g.wing].name + size], ['Engine', `${S.spec.engines?.length > 1 || engine?.mirror ? '2 × ' : ''}${enginesFor(S.spec).find(e => e[0] === g.engine)?.[4] || engine?.name || ''}`], ['Seat', SEATS[g.seat].name], ['Weapons', armament(S.spec)], ['Coat', coatOf(g.coat).name]];
    $('.gd-sum').innerHTML = rows.map(([a, b]) => `<div><span>${a}</span><b>${esc(b)}</b></div>`).join('') + `<div><span>Check</span><b class="${ok ? 'ok' : ''}">${!S.analysis || busy ? 'Looking…' : ok ? 'Nothing wrong' : esc(wrong[0])}</b></div>`;
  }

  async function goTo(i) {
    await idle(); if (gone) return;
    g.step = STEPS[i].id; Object.assign(g, nowValues());      // (the mark on the meters: the plane as this step found it)
    firstPick = true; error = ''; inside = true; keepStep(); render(); frame();
    if (g.rough && !drawing) { firstPick = false; work(); }
  }
  const DO = {
    next: () => goTo(at() + 1), back: () => goTo(at() - 1), undo: async () => { await idle(); rest(); ctx.undo(); },
    here: async () => { await idle(); rest(); await ctx.flyNow(); },
    // (The saved plane is an ordinary one: it opens in the builder, not in the guide.)
    game: async () => {
      // The game can't load the plane yet: say why and where that is put right, instead of starting it for nothing.
      const m = (await getStatus(true).catch(() => null))?.mod, box = $('.gd-game'); if (gone) return;
      if (m && box && !m.game_running && m.state !== 'ready' && m.state !== 'needs-update') {
        box.innerHTML = `<p>${esc(m.state === 'no-game' ? "Nuclear Option wasn't found on this PC. Choose its folder in Settings." : m.summary)} "Fly it here" works without the game.</p><p>Your plane is kept: "Continue it" on the start page brings you back here.</p><a class="btn" href="#/settings">Open Settings</a>`; box.scrollIntoView({ block: 'nearest' }); return;
      }
      if (box) box.textContent = '';
      await coatDone(); ctx.change(s => { s.editor = { hidden: [], locked: [] }; }, true, { join: true, inspector: false }); await ctx.testFly();
    },
    leave: async () => {
      await idle(); if (g.rough && !drawing) { firstPick = false; await work(); } if (gone) return;
      ctx.change(s => { s.editor = { hidden: [], locked: [] }; }, true, { join: true }); stop(); ctx.leave();
    },
  };
  out.onclick = DO.leave;
  function stop() {
    gone = true; panel.remove(); out.remove(); kept.remove(); root.classList.remove('guided');
    for (const [n, f] of [['pointerdown', onDown], ['pointermove', onMove], ['pointerup', onUp], ['pointercancel', onUp]]) wrap.removeEventListener(n, f, true);
  }

  root.classList.add('guided'); root.querySelector('.b-body').prepend(panel); wrap.append(out); root.querySelector('#save-state').after(kept);
  ctx.change(s => { s.editor.hidden = guns(s); }, true, { join: true, inspector: false });
  vp.setMarkersVisible(false); render(false); requestAnimationFrame(() => { if (!gone) frame(); });
  if (g.rough) { firstPick = false; work(); } else api.get(`/api/templates/${g.kind}`).catch(() => {});

  return {
    /** An undo or a redo brought the plane back to an earlier pick. */
    sync() { const was = g.step; rest(); g = S.spec.editor.guide ? read(S.spec.editor.guide) : g; firstPick = true; made = null; error = ''; if (g.step !== was) { render(); frame(); } else { refresh(); if (g.step === 'seat' && inside) sit(); else reframe(); } },
    arrived() { if (!busy) refresh(); },
    /** The keys of the builder's tools rest meanwhile; undo and redo work. */
    key(e) {
      if (!(e.ctrlKey || e.metaKey) || e.target.matches?.('input[type=text]')) return;
      const k = e.key.toLowerCase(); if (k !== 'z' && k !== 'y') return;
      e.preventDefault(); idle().then(() => { rest(); if (!gone) (k === 'y' || e.shiftKey ? ctx.redo : ctx.undo)(); });
    },
    stop,
  };
}
