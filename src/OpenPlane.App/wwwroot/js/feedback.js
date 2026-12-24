// "Feedback" in the header: the shortest way from a problem or a wish to a form on the project's page. The problem report has
// no names or folders in it (ProblemReport), and nothing is sent by OpenPlane itself: the player pastes and posts it.
import { api } from './api.js';
import { html, modal, copyText, openLink, toast } from './ui.js';
import { icon } from './icons.js';

const NEW_ISSUE = 'https://github.com/metasprojects/OpenPlane/issues/new?template=';

export function feedback() {
  return modal(close => {
    const el = html(`<div style="display:contents"><h2>Something wrong or missing?</h2>
        <p class="muted">Tell us and it gets fixed. Both open a short form on OpenPlane's GitHub page (you need a free GitHub account).</p>
        <div class="feedback-choices">
          <button type="button" class="btn" data-a="bug">${icon('warn')}<span><strong>Something's wrong</strong><br><span class="muted small">Copies a problem report first; paste it into the form. It has no names or folders in it.</span></span></button>
          <button type="button" class="btn" data-a="idea">${icon('plus')}<span><strong>I'm missing something</strong><br><span class="muted small">A tool, a part, an instrument, a plane to start from.</span></span></button>
        </div>
        <div class="btn-row"><button type="button" class="btn ghost" data-a="close">Close</button></div></div>`);
    el.querySelector('[data-a=close]').onclick = () => close();
    el.querySelector('[data-a=idea]').onclick = () => { openLink(`${NEW_ISSUE}feature_request.yml`); close(); };
    el.querySelector('[data-a=bug]').onclick = async () => {
      const copied = await api.get('/api/problem-report').then(r => copyText(r.text)).catch(() => false);
      toast(copied ? 'Problem report copied. Paste it into the form that just opened.' : 'The form is open. Settings, Help has the problem report to paste.', { kind: copied ? 'good' : 'info', timeout: 9000 });
      openLink(`${NEW_ISSUE}bug_report.yml`);
      close();
    };
    return el;
  }, { label: 'Feedback' });
}
