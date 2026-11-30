/* The administration: overview, the AI connection (Codex), the AI profiles and the backups. For the role admin; the server checks the role at every path. */
import { t, tp, fmtDate, fmtDay, fmtNumber } from '/base/i18n.js';
import { h, icon, api, field, switchField, capsule, badge, notice, toast, busy, confirmDialog, openDialog, emptyState, errorText, ApiError } from '/base/base.js';
import { API } from './util.js';

const A = `${API}/admin`;
const kb = (bytes) => `${fmtNumber(Math.round(bytes / 1024))} KB`;

function tabs(current) {
  return capsule({ label: t('nav.admin'), items: [
    { href: '#/admin', label: t('adm.overview'), icon: 'activity', current: current === 'overview' },
    { href: '#/admin/codex', label: t('adm.codex'), icon: 'bolt', current: current === 'codex' },
    { href: '#/admin/profiles', label: t('adm.profiles'), icon: 'sliders', current: current === 'profiles' },
    { href: '#/admin/devices', label: t('adm.devices'), icon: 'phone', current: current === 'devices' },
    { href: '#/admin/backups', label: t('adm.backups'), icon: 'database', current: current === 'backups' },
  ] });
}

const row = (title, sub, end) => h('div', { class: 'row' }, h('span', { class: 'row-main' }, h('span', { class: 'row-title', text: title }), sub ? h('span', { class: 'row-sub', text: sub }) : null), end ? h('span', { class: 'row-end' }, end) : null);

async function act(button, request, done) {
  try { await busy(button, request); if (done) done(); }
  catch (e) { if (!(e instanceof ApiError)) throw e; toast(errorText(e), { kind: 'danger' }); }
}

/* ---------- AI through the hub (PLAN-1.0 E) ---------- */
// One question for a fresh code of the second factor, then the request.
function askCode(title, run) {
  const code = field({ label: t('adm.tokCode'), name: 'code', hint: t('dev.codeHint'), inputmode: 'numeric', autocomplete: 'one-time-code', maxlength: 7, spellcheck: 'false' });
  openDialog({ title, body: code, actions: [{ label: t('common.cancel'), kind: 'ghost' }, { label: t('adm.bs.confirm'), kind: 'primary', run: () => run(code.querySelector('input').value) }] });
}

function hubCard(data) {
  const v = data.hub;
  const url = field({ label: t('adm.hub.url'), name: 'hubUrl', value: v.url || '', placeholder: v.suggested || 'https://', spellcheck: 'false', autocomplete: 'off', hint: t('adm.hub.urlHint') });
  const key = field({ label: t('adm.hub.key'), name: 'hubKey', type: 'password', autocomplete: 'off', hint: v.keyUnreadable ? t('adm.hub.keyUnreadable') : v.keySet ? t('adm.hub.keySet') : t('adm.hub.keyHint') });
  const on = switchField({ label: t('adm.hub.use'), name: 'hubOn', checked: v.switch, hint: t('adm.hub.useHint') });
  const limit = field({ label: t('adm.hub.limit'), name: 'personLimit', type: 'number', value: data.personLimit, min: 1, max: 200, hint: t('adm.hub.limitHint') });
  const input = (f) => f.querySelector('input');
  const save = h('button', { class: 'btn primary', type: 'button', text: t('common.save') });
  // Only what changed is sent. The second-factor code is asked for only when the address, the key or the switch changes (what opens a door to something that costs), not for the limit alone.
  save.addEventListener('click', () => {
    const body = {};
    const urlNow = input(url).value.trim();
    if (urlNow !== (v.url || '')) body.url = urlNow; // empty means "remove the address"
    if (input(key).value) body.key = input(key).value;
    if (input(on).checked !== v.switch) body.switch = input(on).checked;
    const limitNow = Number(input(limit).value);
    if (limitNow !== data.personLimit) body.personLimit = limitNow;
    if (!Object.keys(body).length) { toast(t('adm.bs.saved'), { kind: 'ok' }); return; }
    const send = async (code) => {
      if (code !== undefined) body.code = code;
      await api('PUT', `${A}/ai-hub`, body);
      toast(t('adm.bs.saved'), { kind: 'ok' });
      location.reload();
    };
    if ('url' in body || 'key' in body || 'switch' in body) askCode(t('adm.hub.saveTitle'), send);
    else send().catch((e) => { if (!(e instanceof ApiError)) throw e; toast(errorText(e), { kind: 'danger' }); });
  });
  const remove = v.keySet ? h('button', { class: 'btn ghost danger', type: 'button', text: t('adm.hub.removeKey') }) : null;
  if (remove) remove.addEventListener('click', () => askCode(t('adm.hub.removeKey'), async (code) => { await api('POST', `${A}/ai-hub/key/remove`, { code }); location.reload(); }));

  const people = data.people.filter((p) => p.today || p.month);
  const hubSays = h('p', { class: 'field-hint' });
  if (v.mode === 'hub') {
    api('GET', `${A}/ai-hub/usage`).then((r) => { if (r.text) hubSays.textContent = t('adm.hub.hubCounts', { text: r.text.slice(0, 300) }); }).catch(() => {});
  }
  return h('section', { class: 'card stack s' }, h('h2', { class: 'card-title', text: t('adm.hub.title') }),
    h('div', { class: 'cluster' }, badge(t(v.mode === 'hub' ? 'adm.hub.modeHub' : 'adm.hub.modeCodex'), v.mode === 'hub' ? 'ok' : '')),
    h('p', { class: 'muted', text: t(v.mode === 'hub' ? 'adm.hub.explainHub' : 'adm.hub.explainCodex') }),
    v.keyUnreadable ? h('p', { class: 'field-error', role: 'alert', text: t('adm.hub.keyUnreadable') }) : null,
    url, key, on, limit,
    h('div', { class: 'cluster' }, save, remove),
    h('h3', { class: 'section-title', text: t('adm.hub.usage') }),
    people.length ? h('div', { class: 'list' }, people.map((p) => row(p.name, t('adm.hub.usageLine', { today: p.today, month: p.month, limit: data.personLimit })))) : h('p', { class: 'muted', text: t('adm.hub.noUse') }),
    hubSays);
}

/* ---------- overview ---------- */
export async function overviewPage() {
  const o = await api('GET', `${A}/overview`);
  const codex = !o.codex ? [t('adm.hub.modeHub'), 'ok'] : !o.codex.installed ? [t('adm.codexMissing'), 'danger'] : o.codex.signedIn ? [t('adm.signedIn'), 'ok'] : [t('adm.signedOut'), 'warn'];
  const importButton = h('button', { class: 'btn outline', type: 'button' }, icon('refresh'), t('adm.fetchNow'));
  importButton.addEventListener('click', () => act(importButton, api('POST', `${A}/school/import`), () => { toast(t('adm.fetched'), { kind: 'ok' }); location.reload(); }));
  const school = o.school;
  const body = h('div', { class: 'page stack l' }, tabs('overview'),
    o.claimFailed ? notice(t('adm.claimFailed'), 'danger') : null,
    h('section', { class: 'card stack s' }, h('h2', { class: 'card-title', text: t('adm.server') }), h('div', { class: 'list' },
      row(t('adm.database'), null, badge(t(o.databaseReady ? 'adm.ready' : 'adm.notReady'), o.databaseReady ? 'ok' : 'danger')),
      row(t('adm.lastBackup'), o.backup ? `${fmtDate(o.backup.at)} (${kb(o.backup.bytes)})` : t('adm.none'), badge(t(o.backupOverdue ? 'adm.overdue' : 'adm.current'), o.backupOverdue ? 'warn' : 'ok')))),
    h('section', { class: 'card stack s' }, h('h2', { class: 'card-title', text: t('adm.school') }),
      school.timetableConfigured || school.newsConfigured
        ? h('div', { class: 'list' },
          row(t('adm.timetable'), t('adm.events', { n: school.eventCount }), badge(t(school.timetableConfigured ? 'adm.connected' : 'adm.notConnected'), school.timetableConfigured ? 'ok' : '')),
          row(t('adm.news'), tp('adm.items', school.newsCount), badge(t(school.newsConfigured ? 'adm.connected' : 'adm.notConnected'), school.newsConfigured ? 'ok' : '')),
          school.lastError ? notice(school.lastError, 'warn') : null,
          h('div', { class: 'cluster' }, importButton))
        : h('p', { class: 'muted', text: t('adm.schoolOff') })),
    h('section', { class: 'card stack s' }, h('h2', { class: 'card-title', text: t('adm.ai') }), h('div', { class: 'list' },
      row(t('adm.connection'), null, badge(codex[0], codex[1])),
      row(t('adm.model'), `${o.model || t('adm.accountDefault')}, ${t('adm.effort')}: ${t(`adm.effort.${o.effort || 'default'}`)}`),
      row(t('adm.today'), t('adm.requestsOf', { n: o.today.requests, limit: o.limit }) + (o.today.failures ? `, ${t('adm.failed', { n: o.today.failures })}` : '')))));
  return { title: t('nav.admin'), sub: t('adm.sub'), body };
}

/* ---------- AI connection ---------- */
export async function codexPage() {
  const hubData = await api('GET', `${A}/ai-hub`);
  // in the mode of the hub there is no page of Codex: nobody asks the program, and nobody signs in to it
  if (hubData.hub.mode === 'hub') return { title: t('adm.hub.title'), sub: t('adm.hub.sub'), body: h('div', { class: 'page stack l' }, tabs('codex'), hubCard(hubData)) };
  const c = await api('GET', `${A}/codex`);
  const status = c.status;
  const signIn = h('div', { class: 'card stack s' }, h('h2', { class: 'card-title', text: t('adm.codexOnServer') }));
  const reload = () => location.reload();
  if (!status.installed) {
    signIn.append(notice(t('adm.codexMissingLong'), 'danger'));
  } else if (status.signedIn) {
    const out = h('button', { class: 'btn ghost danger', type: 'button' }, icon('logout'), t('adm.signOut'));
    out.addEventListener('click', async () => {
      if (!await confirmDialog({ title: t('adm.signOut'), text: t('adm.signOutText'), confirmLabel: t('adm.signOut'), danger: true })) return;
      act(out, api('POST', `${A}/codex/logout`), () => { toast(t('adm.signedOutDone'), { kind: 'ok' }); reload(); });
    });
    signIn.append(h('div', { class: 'list' }, row(t('adm.signedIn'), status.signIn === 'chatgpt' ? t('adm.withChatgpt') : status.signIn === 'apiKey' ? t('adm.withKey') : '', badge(t('adm.ok'), 'ok')), row(t('adm.version'), status.version || '')), h('div', { class: 'cluster' }, out));
  } else if (c.waiting) {
    const cancel = h('button', { class: 'btn outline', type: 'button' }, t('common.cancel'));
    cancel.addEventListener('click', () => act(cancel, api('POST', `${A}/codex/cancel`), reload));
    signIn.append(h('p', { text: t('adm.deviceText') }), h('p', null, h('a', { href: c.waiting.url, target: '_blank', rel: 'noopener noreferrer', text: c.waiting.url })), h('p', { class: 'code', text: c.waiting.code }), h('p', { class: 'muted', text: t('adm.deviceNote') }), h('div', { class: 'cluster' }, cancel));
    // the page looks again every few seconds and shows "signed in" as soon as it worked
    // (every 15 seconds and only while the page is in front: each look costs the server two programs)
    const timer = setInterval(async () => {
      if (!location.hash.startsWith('#/admin/codex')) { clearInterval(timer); return; }
      if (document.visibilityState !== 'visible') return;
      try { if ((await api('GET', `${A}/codex`)).status.signedIn) { clearInterval(timer); reload(); } } catch { /* try again */ }
    }, 15000);
  } else {
    const login = h('button', { class: 'btn primary', type: 'button' }, t('adm.signIn'));
    login.addEventListener('click', () => act(login, api('POST', `${A}/codex/login`), reload));
    signIn.append(notice(t('adm.signedOutLong'), 'warn'), h('div', { class: 'cluster' }, login));
  }

  const model = field({ label: t('adm.model'), name: 'model', value: c.settings.model || '', placeholder: t('adm.modelPlaceholder'), autocomplete: 'off', maxlength: 80 });
  const effort = field({ label: t('adm.effortLabel'), name: 'effort', type: 'select', value: c.settings.effort || '', options: [['', t('adm.effort.default')], ...c.efforts.map((e) => [e, t(`adm.effort.${e}`)])] });
  const limit = field({ label: t('adm.limitLabel'), name: 'dailyLimit', type: 'number', value: c.settings.dailyLimit ?? '', min: 1, max: c.maxDailyLimit, placeholder: t('adm.limitPlaceholder', { n: c.limit }) });
  const save = h('button', { class: 'btn primary', type: 'submit' }, t('common.save'));
  const form = h('form', { class: 'card stack' }, h('h2', { class: 'card-title', text: t('adm.modelAndEffort') }), h('p', { class: 'muted', text: t('adm.modelNote') }), model, effort, limit, h('p', { class: 'muted', text: t('adm.effortNote') }), h('div', { class: 'cluster' }, save));
  form.addEventListener('submit', (e) => {
    e.preventDefault();
    const body = { model: model.querySelector('input').value.trim() || null, effort: effort.querySelector('select').value || null, dailyLimit: limit.querySelector('input').value ? Number(limit.querySelector('input').value) : null };
    act(save, api('PUT', `${A}/codex/settings`, body), () => toast(t('adm.savedNext'), { kind: 'ok' }));
  });

  const usage = h('section', { class: 'card stack s' }, h('h2', { class: 'card-title', text: t('adm.usage') }), h('div', { class: 'list' },
    row(t('adm.today'), t('adm.requestsOf', { n: c.today.requests, limit: c.limit }) + (c.today.failures ? `, ${t('adm.failed', { n: c.today.failures })}` : '')),
    c.recent.filter((r) => r.day !== c.today.day).map((r) => row(fmtDay(r.day), t('adm.requests', { n: r.requests }) + (r.failures ? `, ${t('adm.failed', { n: r.failures })}` : '')))),
    h('p', { class: 'muted', text: t('adm.usageNote') }));
  return { title: t('adm.codex'), sub: t('adm.codexSub'), body: h('div', { class: 'page stack l' }, tabs('codex'), hubCard(hubData), signIn, form, usage) };
}

/* ---------- AI profiles ---------- */
export async function profilesPage() {
  const data = await api('GET', `${A}/profiles`);
  const cards = data.profiles.map((p) => {
    const prompt = field({ label: t('adm.instruction'), name: 'systemPrompt', type: 'textarea', value: p.systemPrompt, rows: 6, maxlength: 4000 });
    const difficulty = field({ label: t('adm.difficulty'), name: 'difficulty', type: 'select', value: p.difficulty, options: data.difficulties.map((d) => [d, d]) });
    const tone = field({ label: t('adm.tone'), name: 'tone', type: 'select', value: p.tone, options: data.tones.map((d) => [d, d]) });
    const model = field({ label: t('adm.modelForTask'), name: 'model', value: p.model || '', placeholder: t('adm.modelForTaskPlaceholder'), autocomplete: 'off', maxlength: 80 });
    const effort = field({ label: t('adm.effortForTask'), name: 'effort', type: 'select', value: p.effort || '', options: [['', t('adm.effortLikeGeneral')], ...data.efforts.map((e) => [e, t(`adm.effort.${e}`)])] });
    const enabled = switchField({ label: t('adm.enabled'), name: 'enabled', checked: p.enabled });
    const save = h('button', { class: 'btn primary', type: 'submit' }, t('common.save'));
    const reset = h('button', { class: 'btn ghost danger', type: 'button' }, t('adm.resetDefault'));
    const form = h('form', { class: 'card stack' }, h('h2', { class: 'card-title', text: p.name }), prompt, difficulty, tone, model, effort, enabled, h('div', { class: 'cluster' }, save, reset));
    form.addEventListener('submit', (e) => {
      e.preventDefault();
      const body = { systemPrompt: prompt.querySelector('textarea').value, difficulty: difficulty.querySelector('select').value, tone: tone.querySelector('select').value, model: model.querySelector('input').value.trim() || null, effort: effort.querySelector('select').value || null, enabled: enabled.querySelector('input').checked };
      act(save, api('PUT', `${A}/profiles/${encodeURIComponent(p.key)}`, body), () => toast(t('adm.profileSaved', { name: p.name }), { kind: 'ok' }));
    });
    reset.addEventListener('click', async () => {
      if (!await confirmDialog({ title: t('adm.resetDefault'), text: t('adm.resetText', { name: p.name }), confirmLabel: t('adm.resetDefault'), danger: true })) return;
      act(reset, api('POST', `${A}/profiles/${encodeURIComponent(p.key)}/reset`), () => { toast(t('adm.resetDone'), { kind: 'ok' }); location.reload(); });
    });
    return form;
  });
  return { title: t('adm.profiles'), sub: t('adm.profilesSub'), body: h('div', { class: 'page stack l' }, tabs('profiles'), notice(t('adm.profilesNote')), cards) };
}

/* ---------- devices and the shared token ---------- */
export async function devicesPage() {
  const [d, tok, me] = await Promise.all([api('GET', `${A}/devices`), api('GET', `${A}/shared-token`), api('GET', '/api/auth/me')]);
  const state = !tok.configured ? [t('adm.tokNotSet'), ''] : tok.enabled ? [t('adm.tokOn'), 'ok'] : [t('adm.tokOff'), 'warn'];
  const use = tok.recentAddresses ? tp('adm.tokUse', tok.recentAddresses, { when: tok.lastUse ? fmtDate(tok.lastUse) : '' }) : t('adm.tokUseNone');

  // Switching the token off or on asks for a fresh code of the administrator's own second factor, and says first how many addresses used it lately.
  function askCode(turnOff) {
    const code = field({ label: t('adm.tokCode'), name: 'code', hint: t('dev.codeHint'), inputmode: 'numeric', autocomplete: 'one-time-code', maxlength: 7, spellcheck: 'false' });
    const body = h('div', { class: 'stack s' }, h('p', { class: 'muted', text: turnOff ? t('adm.tokOffText') : t('adm.tokOnText') }), turnOff ? notice(use, tok.recentAddresses ? 'warn' : 'info') : null, code);
    openDialog({
      title: t(turnOff ? 'adm.tokOffTitle' : 'adm.tokOnTitle'),
      body,
      actions: [
        { label: t('common.cancel'), kind: 'ghost' },
        { label: t(turnOff ? 'adm.tokOffDo' : 'adm.tokOnDo'), kind: turnOff ? 'danger' : 'primary', run: async () => {
          await api('POST', `${A}/shared-token/${turnOff ? 'off' : 'on'}`, { code: code.querySelector('input').value });
          toast(t(turnOff ? 'adm.tokSwitchedOff' : 'adm.tokSwitchedOn'), { kind: 'ok' });
          location.reload();
        } },
      ],
    });
  }

  // Switching off is only possible once a device with a key of its own has been seen: the iPad app cannot pair yet, and without such a device switching off would lock it out.
  const blocked = tok.enabled && tok.devicesSeen === 0;
  const toggle = !tok.configured ? null
    : h('button', { class: `btn ${tok.enabled ? 'outline danger' : 'primary'}`, type: 'button', text: t(tok.enabled ? 'adm.tokOffDo' : 'adm.tokOnDo'), disabled: blocked });
  if (toggle) toggle.addEventListener('click', () => askCode(tok.enabled));

  const people = d.people.map((p) => {
    const revoke = h('button', { class: 'btn ghost danger', type: 'button', text: t('adm.revokeAll'), disabled: p.devices === 0 });
    revoke.addEventListener('click', async () => {
      if (!await confirmDialog({ title: t('adm.revokeTitle', { name: p.name }), text: t('adm.revokeText', { name: p.name, n: p.devices }), confirmLabel: t('adm.revokeAll'), danger: true })) return;
      await act(revoke, api('POST', `${A}/people/${p.id}/devices/revoke`), () => { toast(t('adm.revoked'), { kind: 'ok' }); location.reload(); });
    });
    // Deleting a person's notes for good (ARCHITECTURE 10.3): asked twice, the second time with the numbers, which go to the server; a backup comes first.
    const purge = h('button', { class: 'btn ghost danger', type: 'button', text: t('adm.purge') });
    purge.addEventListener('click', async () => {
      let n;
      try { n = await busy(purge, api('GET', `${A}/people/${p.id}/notes`)); } catch (e) { if (!(e instanceof ApiError)) throw e; toast(errorText(e), { kind: 'danger' }); return; }
      if (!await confirmDialog({ title: t('adm.purgeTitle', { name: p.name }), text: t('adm.purgeText', { name: p.name }), confirmLabel: t('adm.purgeNext'), danger: true })) return;
      const numbers = t('adm.purgeNumbers', { rows: fmtNumber(n.liveRows), pages: fmtNumber(n.rows.page || 0), files: fmtNumber(n.files), devices: fmtNumber(n.devices), shares: fmtNumber(n.shares) });
      if (!await confirmDialog({ title: t('adm.purgeSure', { name: p.name }), text: numbers, confirmLabel: t('adm.purgeDo'), danger: true })) return;
      await act(purge, api('POST', `${A}/people/${p.id}/notes/purge`, { rows: n.liveRows, files: n.files }), () => { toast(t('adm.purged', { name: p.name }), { kind: 'ok' }); location.reload(); });
    });
    // not for oneself: the server refuses one's own notebooks here
    return row(p.name, tp('adm.devicesN', p.devices) + (p.state === 'active' ? '' : ` · ${t('adm.blocked')}`) + (p.aiEnabled === false ? ` · ${t('adm.aiOff')}` : ''), h('span', { class: 'cluster' }, revoke, p.name.toLowerCase() === String(me.user || '').toLowerCase() ? null : purge));
  });

  const body = h('div', { class: 'page stack l' }, tabs('devices'),
    h('section', { class: 'card stack s' }, h('h2', { class: 'card-title', text: t('adm.sharedToken') }),
      h('div', { class: 'cluster' }, badge(state[0], state[1])),
      h('p', { class: 'muted', text: t('adm.tokIntro') }),
      tok.configured ? h('p', { text: use }) : notice(t('adm.tokNoEnv'), 'info'),
      tok.configured ? h('p', { class: 'field-hint', text: t('adm.tokAddressNote') }) : null,
      tok.configured && tok.enabled ? notice(t('adm.tokCannotPair'), 'warn') : null,
      blocked ? h('p', { class: 'field-hint', text: t('adm.tokNeedsDevice') }) : null,
      toggle ? h('div', { class: 'cluster' }, toggle) : null),
    h('section', { class: 'card stack s' }, h('h2', { class: 'card-title', text: t('adm.peopleDevices') }), h('p', { class: 'muted', text: t('adm.peopleDevicesText' ) }),
      people.length ? h('div', { class: 'list' }, people) : emptyState({ icon: 'phone', title: t('adm.noPeople') })));
  return { title: t('adm.devices'), sub: t('adm.devicesSub'), body };
}

/* ---------- backups ---------- */
/* Where copies go (PLAN-1.0 A7): the NAS folder, the passphrase and Google Drive. Every change asks for a fresh code of the second factor; secrets go in and never come back. */
function settingsCard(s) {
  const source = (x) => (x === 'environment' ? h('p', { class: 'field-hint', text: t('adm.bs.fromEnv') }) : null);
  const nas = field({ label: t('adm.bs.nas'), name: 'nas', hint: t('adm.bs.nasHint'), value: s.nas.path || '', spellcheck: 'false', autocomplete: 'off' });
  const phrase = field({ label: t('adm.bs.passphrase'), name: 'passphrase', type: 'password', autocomplete: 'new-password', hint: s.passphrase.set ? t('adm.bs.passphraseSet', { n: s.passphrase.minLength }) : t('adm.bs.passphraseHint', { n: s.passphrase.minLength }) });
  const clientId = field({ label: t('adm.bs.clientId'), name: 'clientId', value: s.drive.clientId || '', spellcheck: 'false', autocomplete: 'off' });
  const clientSecret = field({ label: t('adm.bs.clientSecret'), name: 'clientSecret', type: 'password', autocomplete: 'off', hint: s.drive.secretSet ? t('adm.bs.secretSet') : '' });
  const value = (f) => f.querySelector('input').value;

  // One question for the code of the second factor, then the request.
  function withCode(title, run) {
    const code = field({ label: t('adm.tokCode'), name: 'code', hint: t('dev.codeHint'), inputmode: 'numeric', autocomplete: 'one-time-code', maxlength: 7, spellcheck: 'false' });
    openDialog({ title, body: code, actions: [{ label: t('common.cancel'), kind: 'ghost' }, { label: t('adm.bs.confirm'), kind: 'primary', run: () => run(code.querySelector('input').value) }] });
  }

  const save = h('button', { class: 'btn primary', type: 'button', text: t('adm.bs.save') });
  save.addEventListener('click', () => withCode(t('adm.bs.saveTitle'), async (code) => {
    // Only what was changed goes back: a value shown from the environment stays there when another field is saved.
    const body = { code };
    if (value(nas).trim() !== (s.nas.path || '')) body.nasPath = value(nas).trim();
    if (value(phrase)) body.passphrase = value(phrase);
    if (value(clientSecret)) body.driveClientSecret = value(clientSecret);
    if (value(clientId).trim() && (value(clientId).trim() !== (s.drive.clientId || '') || body.driveClientSecret)) body.driveClientId = value(clientId).trim();
    await api('PUT', `${A}/backups/settings`, body);
    toast(t('adm.bs.saved'), { kind: 'ok' });
    location.reload();
  }));

  const connect = h('button', { class: 'btn outline', type: 'button', text: t(s.drive.connected ? 'adm.bs.reconnect' : 'adm.bs.connect'), disabled: !s.drive.clientId || !s.drive.secretSet });
  connect.addEventListener('click', () => withCode(t('adm.bs.connectTitle'), async (code) => {
    const { url } = await api('POST', `${A}/backups/drive/connect`, { code });
    location.assign(url);
  }));
  const disconnect = s.drive.connected && s.drive.source === 'settings' ? h('button', { class: 'btn ghost danger', type: 'button', text: t('adm.bs.disconnect') }) : null;
  if (disconnect) disconnect.addEventListener('click', async () => {
    if (!await confirmDialog({ title: t('adm.bs.disconnectTitle'), text: t('adm.bs.disconnectText'), confirmLabel: t('adm.bs.disconnect'), danger: true })) return;
    await act(disconnect, api('DELETE', `${A}/backups/drive`), () => location.reload());
  });

  return h('section', { class: 'card stack s' }, h('h2', { class: 'card-title', text: t('adm.bs.title') }), h('p', { class: 'muted', text: t('adm.bs.intro') }),
    s.held ? notice(heldText(s.held), 'danger') : null,
    nas, source(s.nas.source),
    phrase, source(s.passphrase.source), h('p', { class: 'field-hint', text: t('adm.bs.keepPassphrase') }),
    h('h3', { class: 'section-title', text: 'Google Drive' }),
    h('div', { class: 'cluster' }, badge(t(s.drive.connected ? 'adm.bs.connected' : 'adm.bs.notConnected'), s.drive.connected ? 'ok' : '')),
    source(s.drive.source),
    h('p', { class: 'field-hint', text: t('adm.bs.googleApp', { uri: s.drive.redirectUri }) }),
    clientId, clientSecret,
    h('div', { class: 'cluster' }, save, connect, disconnect));
}

// Why no copy went out: the two codes of the server in words, any other error as it came.
const heldText = (code) => ({ 'backup.held_no_passphrase': t('adm.bs.heldNone'), 'backup.held_passphrase_unreadable': t('adm.bs.heldUnreadable') })[code] || code;

export async function backupsPage({ outcome } = {}) {
  if (outcome) toast(t(outcome === 'connected' ? 'adm.bs.driveOk' : 'adm.bs.driveFailed'), { kind: outcome === 'connected' ? 'ok' : 'danger' });
  const [b, s] = await Promise.all([api('GET', `${A}/backups`), api('GET', `${A}/backups/settings`)]);
  const run = h('button', { class: 'btn primary', type: 'button' }, icon('database'), t('adm.backupNow'));
  run.addEventListener('click', () => act(run, api('POST', `${A}/backups/run`), () => { toast(t('adm.backupDone'), { kind: 'ok' }); location.reload(); }));
  const keyNote = b.keyState === 'with-copies' ? h('p', { class: 'muted', text: t('adm.keyWithCopies') })
    : b.keyState === 'nowhere' ? notice(t('adm.keyNowhere'), 'danger') : h('p', { class: 'muted', text: t('adm.keyNone') });
  const kinds = { Manual: t('adm.kind.manual'), BeforeMigration: t('adm.kind.before'), Automatic: t('adm.kind.night') };
  const body = h('div', { class: 'page stack l' }, tabs('backups'),
    h('section', { class: 'card stack s' }, h('h2', { class: 'card-title', text: t('adm.backupTitle') }), h('p', { class: 'muted', text: t('adm.backupText', { hour: b.hour, keep: b.keep }) }), h('div', { class: 'cluster' }, run)),
    settingsCard(s),
    h('section', { class: 'card stack s' }, h('h2', { class: 'card-title', text: t('adm.keyTitle') }), keyNote),
    h('section', { class: 'card stack s' }, h('h2', { class: 'card-title', text: t('adm.otherPlaces') }),
      b.destinations.length
        ? [s.held ? notice(heldText(s.held), 'danger') : h('p', { class: 'muted', text: t('adm.copiesEncrypted') }), h('div', { class: 'list' }, b.destinations.map((d) => {
          const last = s.results.find((r) => r.destination === d) || b.results.find((r) => r.destination === d);
          const when = last && last.at ? ` · ${fmtDate(last.at)}` : '';
          return row(d, last ? (last.ok ? t('adm.lastOk') + when : `${heldText(last.error)}${when}`) : t('adm.noCopyYet'), badge(last ? (last.ok ? t('adm.ok') : t('adm.failedShort')) : '–', last ? (last.ok ? 'ok' : 'danger') : ''));
        }))]
        : h('p', { class: 'muted', text: t('adm.noPlaces') })),
    h('section', { class: 'card stack s' }, h('h2', { class: 'card-title', text: t('adm.existing') }),
      b.files.length ? h('div', { class: 'list' }, b.files.map((f) => row(fmtDate(f.at), `${kinds[f.kind] || f.kind}`, `${t('adm.database')} ${kb(f.bytes)}${f.assetBytes ? ' · ' + t('adm.scans') + ' ' + kb(f.assetBytes) : ''}`)))
        : emptyState({ icon: 'database', title: t('adm.noBackups') })));
  return { title: t('adm.backups'), sub: t('adm.backupsSub'), body };
}
