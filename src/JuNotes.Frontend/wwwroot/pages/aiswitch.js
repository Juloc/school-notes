/* The switch for all AI functions of this person (PLAN-1.0 D3): the card in the settings. Off means no AI anywhere for this account, in the app and here; AI only ever
 * runs where it is asked for. The administrator sees the state of each person on the devices page, and cannot change it. */
import { t } from '/base/i18n.js';
import { h, api, switchField, toast, errorText } from '/base/base.js';
import { API } from './util.js';

export function aiCard() {
  const state = h('div', { class: 'stack s' });
  const card = h('section', { class: 'card stack s' }, h('h2', { class: 'card-title', text: t('ai.title') }), h('p', { class: 'muted', text: t('ai.text') }), state);

  api('GET', `${API}/me/ai`).then((me) => {
    const toggle = switchField({
      label: t('ai.switch'),
      hint: t('ai.hint'),
      name: 'ai',
      checked: me.enabled,
      onchange: async (event) => {
        const input = event.target;
        try {
          await api('PUT', `${API}/me/ai`, { enabled: input.checked });
          toast(t(input.checked ? 'ai.on' : 'ai.off'), { kind: 'ok' });
        } catch (e) {
          // any failure (also no network) puts the switch back where the server still has it, and says so
          input.checked = !input.checked;
          toast(errorText(e), { kind: 'danger' });
        }
      },
    });
    state.replaceChildren(toggle);
  }).catch(() => state.replaceChildren());
  return card;
}
