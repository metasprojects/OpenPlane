// The bar under the 3D view: six numbers, an arrow for what the last change did to each, and a card that opens over one with
// what it is made of and what would help. The sums are in numbers.js, the suggestions in tips.js.
import { esc } from '../ui.js';
import { icon } from '../icons.js';
import { arrow, balance, moved, numberOf, numbersFor, rowsOf, written, ZONES } from './numbers.js';
import { tipsFor } from './tips.js';

const SINCE = { change: 'your last change', open: 'you opened it', mark: 'your mark' };

/**
 * ctx: { bar, over (the 3D view's box), spec(), analysis(), tryOn(spec) -> analysis, change(run), show(key), balanceTip(times) -> { title, key, goal, run } | null, checksOpen(), toggleChecks(), say(text) }
 */
export function numbersBar(ctx) {
  const at = { settled: null, change: null, open: null, mark: null };        // the numbers after the last finished edit, and what the arrows compare with
  let since = 'change', open = null, card = null, tried = 0, waiting = false, busy = false;
  const was = () => at[since];

  const arrowHtml = (a, unit = '') => !a ? '' : !a.dir ? '<span class="nb-arrow same">no change</span>'
    : `<span class="nb-arrow ${a.good === true ? 'good' : a.good === false ? 'worse' : ''}" title="${a.dir > 0 ? 'Up' : 'Down'} ${a.by}${unit ? ` ${esc(unit)}` : ''} since ${SINCE[since]}${a.good == null ? '' : a.good ? ': better' : ': worse'}"><i aria-hidden="true">${a.dir > 0 ? '▲' : '▼'}</i><span class="sr-only">${a.dir > 0 ? 'up' : 'down'}</span> ${a.by}</span>`;
  const same = (x, y) => !!x?.flight?.hover === !!y?.flight?.hover;
  const arrowOf = (x, a) => (was() && same(was(), a) ? arrow(x.read(a), x.read(was()), x.digits, x.better) : null);
  // Paint, names and the like move no number: then no box says "no change" six times over.
  const anyMoved = a => was() && same(was(), a) && (numbersFor(a).some(x => arrowOf(x, a)?.dir) || balance(a.flight)?.percent !== balance(was().flight)?.percent);

  function render() {
    const a = ctx.analysis(); if (!a) return;
    const f = a.flight, told = anyMoved(a), problems = f.checks.filter(c => c.level === 'problem').length;
    const warnings = f.checks.filter(c => c.level === 'warning').length + a.notes.filter(x => x.level === 'warning').length;
    const b = balance(f), old = told ? balance(was().flight) : null;
    const focus = document.activeElement?.closest?.('#readouts [data-n]')?.dataset.n;
    ctx.bar.innerHTML = `<div class="nb">
      ${numbersFor(a).map(x => { const v = x.read(a); return `<button type="button" class="nb-box" data-n="${x.id}" aria-expanded="${open === x.id}" title="${esc(x.says)} Click to see why.">
        <span class="nb-k">${esc(x.label)}</span><span class="nb-v"><b>${written(v, x.digits)}</b>${v == null ? '' : `<small>${esc(x.unit)}</small>`}${told ? arrowHtml(arrowOf(x, a), x.unit) : ''}</span></button>`; }).join('')}
      ${b ? `<button type="button" class="nb-box nb-balance" data-n="balance" aria-expanded="${open === 'balance'}" title="Whether it flies straight by itself: how far its balance point lies ahead of the wings' middle. Click to see why.">
        <span class="nb-k">Balance<span class="nb-word ${b.level}">${icon(b.level === 'good' ? 'check' : 'warn', 'sm')}${b.word}, ${b.percent} %</span></span>
        <span class="nb-band" aria-hidden="true">${ZONES.map(([x, y, l]) => `<i class="${l}" style="left:${x}%;width:${y - x}%"></i>`).join('')}${old && old.at !== b.at ? `<em class="old" style="left:${old.at}%"></em>` : ''}<em style="left:${b.at}%"></em></span>
        <span class="nb-ends" aria-hidden="true"><span>tips over</span><span>nimble</span><span>steady</span><span>sluggish</span></span></button>` : ''}
      </div>
      <div class="nb-side">
        <div class="nb-weight"><b>${written(f.gross_mass_kg / 1000, 1)} t</b> full${f.hover ? '' : ` · push <b>${written(f.thrust_to_weight, 2)} ×</b> its weight`}</div>
        <label class="nb-since">Arrows: since <select data-a="since">${Object.entries(SINCE).filter(([k]) => k !== 'mark' || at.mark).map(([k, t]) => `<option value="${k}"${k === since ? ' selected' : ''}>${t}</option>`).join('')}<option value="set">set a mark now</option></select></label>
        <button type="button" class="nb-checks ${problems ? 'bad' : warnings ? 'warn' : 'good'}" data-a="checks" aria-expanded="${ctx.checksOpen()}">${icon(problems ? 'xCircle' : warnings ? 'warn' : 'checkCircle', 'sm')}${problems ? `${problems} problem${problems === 1 ? '' : 's'}` : warnings ? `${warnings} warning${warnings === 1 ? '' : 's'}` : 'Nothing wrong'}</button>
      </div>`;
    ctx.bar.classList.toggle('working', busy);
    ctx.bar.querySelectorAll('[data-n]').forEach(el => { el.onclick = () => toggle(el.dataset.n); });
    ctx.bar.querySelector('[data-a=checks]').onclick = ctx.toggleChecks;
    ctx.bar.querySelector('[data-a=since]').onchange = e => {
      if (e.target.value === 'set') { at.mark = at.settled || ctx.analysis(); since = 'mark'; ctx.say('Marked. The arrows show every change from here on.'); } else since = e.target.value;
      render();
    };
    if (focus) ctx.bar.querySelector(`[data-n="${focus}"]`)?.focus({ preventScroll: true });
    if (open) drawCard();
  }

  // ---- the card over a box
  function toggle(id) {
    if (open === id) { close(true); return; }
    open = id; if (card) card.querySelector('.nb-tips').innerHTML = '';     // (what would help another number says nothing about this one)
    render(); suggest();
  }
  function close(back) {
    if (!open) return false;
    const id = open; open = null; tried++; card?.remove(); card = null;
    ctx.bar.querySelectorAll('[data-n]').forEach(el => el.setAttribute('aria-expanded', 'false'));
    if (back) ctx.bar.querySelector(`[data-n="${id}"]`)?.focus({ preventScroll: true });
    return true;
  }
  function place() {
    const box = ctx.bar.querySelector(`[data-n="${open}"]`); if (!box || !card) return;
    const o = ctx.over.getBoundingClientRect(), r = box.getBoundingClientRect();
    card.style.left = `${Math.max(8, Math.min(r.left - o.left, o.width - card.offsetWidth - 8))}px`;
  }
  function drawCard() {
    const a = ctx.analysis(), x = numberOf(a, open), b = open === 'balance' ? balance(a.flight) : null;
    if (!x && !b) { close(); return; }
    if (!card) {
      card = document.createElement('div'); card.className = 'nb-card'; card.setAttribute('role', 'dialog');
      card.innerHTML = '<button type="button" class="icon-btn nb-x" aria-label="Close"></button><h3></h3><p class="nb-says"></p><div class="nb-rows"></div><div class="nb-tips"></div>';
      card.querySelector('.nb-x').innerHTML = icon('x'); card.querySelector('.nb-x').onclick = () => close(true);
      ctx.over.append(card);
    }
    const v = x?.read(a), title = b ? `Balance: ${b.word.toLowerCase()}` : `${x.label}: ${written(v, x.digits)}${v == null ? '' : ` ${x.unit}`}`;
    card.setAttribute('aria-label', title); card.querySelector('h3').textContent = title;
    card.querySelector('.nb-says').textContent = b ? 'The weight should sit a little ahead of the wings\' middle. Too far back and it tips over; too far forward and the nose is hard to lift.' : x.says;
    const told = anyMoved(a), rows = rowsOf(open, a, told ? was() : null);
    card.querySelector('.nb-rows').innerHTML = rows.map(r => `<div><span>${esc(r.name)}</span><b>${esc(r.value)}${r.unit ? ` ${esc(r.unit)}` : ''}</b>${told ? arrowHtml(r.arrow, r.unit) || '<span></span>' : ''}</div>`).join('')
      + (open === 'radar' && a.signature?.front_causes?.length ? `<p class="nb-causes">What it sees from the front: ${esc(a.signature.front_causes.join('; '))}.</p>` : '');
    card.classList.toggle('told', !!told);
    place();
  }

  /** The move that balances the plane: the first guess, put right by what it did to a copy (the weight moves too, so it never fits at once). */
  async function balanceTips(a, still) {
    const from = a.flight.static_margin_percent; let times = 1, best = null;
    for (let i = 0; i < 4 && still(); i++) {
      const t = ctx.balanceTip(times); if (!t) break;
      const copy = JSON.parse(JSON.stringify(ctx.spec())); t.run(copy);
      const then = await ctx.tryOn(copy), got = then.flight.static_margin_percent, off = Math.abs(got - t.goal);
      if (!best || off < best.off) best = { t, then, off };
      if (off < 1.5 || Math.abs(got - from) < 0.5) break;
      times = Math.max(0.05, Math.min(5, times * (t.goal - from) / (got - from)));
    }
    return best && best.off < Math.abs(best.t.goal - from) ? [best] : [];
  }

  /** Tries each suggestion on a copy of the plane and shows the ones that help this number, with what they do to the others. */
  async function suggest() {
    const id = open, a = ctx.analysis(), mine = ++tried, spec = ctx.spec(); if (!id || !a) return;
    const list = id === 'balance' ? (ctx.balanceTip() ? [null] : []) : tipsFor(id, spec, a), box = card?.querySelector('.nb-tips'); if (!box) return;
    if (!list.length) { box.innerHTML = ''; return; }
    if (!box.children.length) box.innerHTML = '<p class="faint small">Trying what would help…</p>';
    const good = [];
    for (const t of list) {
      try {
        if (!t) {
          const found = await balanceTips(a, () => mine === tried && open === id); if (mine !== tried || open !== id) return;
          good.push(...found.map(x => ({ t: x.t, did: moved(x.then, a), b: balance(x.then.flight) }))); break;
        }
        const copy = JSON.parse(JSON.stringify(spec)); t.run(copy); const then = await ctx.tryOn(copy);
        if (mine !== tried || open !== id) return;
        const did = moved(then, a), own = did.find(m => m.id === id);
        if (own?.arrow.good) good.push({ t, did: [own, ...did.filter(m => m !== own)], b: null });
      } catch { if (mine !== tried) return; }
      if (good.length === 2) break;
    }
    const ask = numberOf(a, id)?.better === 'down' ? 'Want it lower?' : 'Want more?';
    box.innerHTML = good.length ? good.map((g, i) => `<div class="nb-tip"><strong>${i || id === 'balance' ? '' : `${ask} `}${esc(g.t.title)}</strong>
        <div class="nb-did">${g.b ? `<span>Balance <b class="${g.b.level}">${esc(g.b.word.toLowerCase())}, ${g.b.percent} %</b></span>` : ''}${g.did.map(m => `<span>${esc(m.label)} ${arrowHtml(m.arrow, m.unit)}</span>`).join('') || (g.b ? '' : '<span class="faint">nothing else changes</span>')}</div>
        <div class="btn-row"><button type="button" class="btn small ${i ? '' : 'primary'}" data-try="${i}">Try it</button><button type="button" class="btn small" data-where="${i}">Show me where</button></div></div>`).join('')
      : '<p class="faint small">Nothing simple would help this one.</p>';
    box.querySelectorAll('[data-try]').forEach(b => { b.onclick = () => { const { t } = good[+b.dataset.try]; ctx.change(t.run); ctx.say(`${t.title}: done. Undo takes it back.`); }; });
    box.querySelectorAll('[data-where]').forEach(b => { b.onclick = () => ctx.show(good[+b.dataset.where].t.key); });
    place();
  }

  return {
    /** An edit is finished: from the next numbers on, the arrows compare with how it was before it. */
    committed() { if (!waiting) { at.change = at.settled; waiting = true; } },
    /** New numbers are here; `finished` when they are those of a finished edit, not of one still under the hand. */
    arrived(a, finished) {
      busy = false;
      if (finished) { at.settled = a; at.open ||= a; waiting = false; }
      render(); if (finished && open) suggest();
    },
    working() { if (!busy) { busy = true; ctx.bar.classList.add('working'); } },
    render, close, place, isOpen: () => !!open, open: id => { if (open !== id) toggle(id); }, compareWith: () => since,
  };
}
