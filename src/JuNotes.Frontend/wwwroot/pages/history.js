/* Setting a notebook back to an earlier state (PLAN-1.0 A6): the moments of the last thirty days, by day, and the reset after one question. The server decides what may be
 * reset (only one's own notebook) and writes the reset as new changes, so it reaches the iPad like any other change and can itself be reset. */
import { t, fmtDay, locale } from '/base/i18n.js';
import { h, api, toast, openDialog, confirmDialog, emptyState, errorText, ApiError } from '/base/base.js';
import { API } from './util.js';

const time = (at) => new Date(at).toLocaleTimeString(locale(), { hour: '2-digit', minute: '2-digit' });

export async function resetDialog(notebook) {
  const { moments } = await api('GET', `${API}/notebooks/${encodeURIComponent(notebook.id)}/history`);
  const days = new Map();
  for (const m of moments) {
    const day = fmtDay(m.at, { weekday: 'short', day: 'numeric', month: 'long' });
    if (!days.has(day)) days.set(day, []);
    days.get(day).push(m);
  }

  const dialog = openDialog({
    title: t('reset.title'),
    body: moments.length
      ? h('div', { class: 'stack s' }, h('p', { class: 'muted', text: t('reset.intro') }),
        h('div', { class: 'list' }, [...days].map(([day, list]) => h('div', { class: 'row' },
          h('span', { class: 'row-main' }, h('span', { class: 'row-title', text: day })),
          h('span', { class: 'row-end cluster' }, list.map((m) => {
            const button = h('button', { class: 'btn outline', type: 'button', text: time(m.at) });
            button.addEventListener('click', () => choose(m, day));
            return button;
          }))))))
      : emptyState({ icon: 'clock', title: t('reset.none.title'), text: t('reset.none.text') }),
    actions: [{ label: t('common.cancel'), kind: 'ghost' }],
  });

  // The list closes first, so only the question stands on the page.
  async function choose(moment, day) {
    dialog.close();
    if (!await confirmDialog({ title: t('reset.sure', { day, time: time(moment.at) }), text: t('reset.sureText'), confirmLabel: t('reset.do'), danger: true })) return;
    try { await api('POST', `${API}/notebooks/${encodeURIComponent(notebook.id)}/reset`, { at: moment.at }); }
    catch (e) { if (!(e instanceof ApiError)) throw e; toast(errorText(e), { kind: 'danger' }); return; }
    toast(t('reset.done'), { kind: 'ok' });
    location.reload();
  }
}
