// "What if a part is shot off?" in the plane's settings: every wing, tailplane, fin and engine by itself, whether the plane still flies without it, and a
// button that flies it that way. The sums are the flight's own (flight/damage.js).
import { html, showError } from '../ui.js';
import { pieces, stands, inWords, LEAK } from '../flight/damage.js';

let last = { key: null, rows: null };   // (worked out once for each state of the plane)

/** The button, and the list once it was asked for. @param button the settings' own (inspector.js) */
export function whatIf(ctx, button) {
  const box = html('<div class="what-if"></div>'), key = JSON.stringify(ctx.spec);
  const list = rows => {
    box.replaceChildren(html('<div class="faint small">A kilometre up, with full tanks. The left side does the same the other way round.</div>'));
    for (const r of rows) {
      const row = html('<div class="what-if-row"><b></b><span></span></div>'); row.querySelector('b').textContent = r.name; row.querySelector('span').textContent = r.says; if (!r.flies) row.classList.add('down');
      row.append(button('Fly it', 'play', () => ctx.flyNow([r.key]), { title: `Fly in the app without it: ${r.name}` })); box.append(row);
    }
  };
  const ask = button('What if a part is shot off?', 'help', async () => {
    ask.disabled = true;
    try {
      const n = await ctx.flightNumbers(ctx.spec), rows = pieces(n).filter(p => p.key !== LEAK && !(p.surface?.side < 0) && !(p.engine !== undefined && n.engines[p.engine].at[0] < -0.05)).map(p => { const r = stands(n, [p.key]); return { key: p.key, name: p.name, says: inWords(r), flies: r.flies }; });
      last = { key, rows }; list(rows);
    } catch (e) { showError(e); } finally { ask.disabled = false; }
  }, { title: 'Takes each wing, tail and engine away in turn and works out whether the plane still flies' });
  if (last.key === key && last.rows) list(last.rows); else box.append(ask);
  return box;
}
