/* Writing in the browser (PLAN-1.0 G2): a canvas over the page for the mouse, a finger or a pen (without pressure and tilt). The strokes go into the page in the format of the
 * app through the same sync as the iPad's, so they show up there. A stroke is only ever added or deleted: the eraser deletes the strokes it passes over, "undo" deletes what was
 * written last (or writes a stroke back that the eraser took, as a new stroke). Nothing is decided here: the server checks whose page it is. */
import { t } from '/base/i18n.js';
import { h, icon, api, toast, errorText, ApiError } from '/base/base.js';
import { API } from './util.js';

const INK = ['#1d1d1f', '#1d2a8f', '#c0262d', '#2e7d32', '#ef6c00'];
const MARKER = '#ffe14d';
const WIDTHS = [[1.5, 'write.thin'], [2.5, 'write.medium'], [5, 'write.thick']];
const ERASER_RADIUS = 9;
const MAX_POINTS = 3900;            // the server takes 4000 (WriteApi.MaxPointsPerStroke); a little less here, so one stroke always fits
const RESTORE_CHUNK = 20;           // strokes written back per request (WriteApi.MaxRestorePerRequest)
const round2 = (value) => Math.round(value * 100) / 100;   // two decimals are all the server keeps; the body stays small

/** The button that starts writing on this page; `view` has the size of the page, `layer` holds its picture. */
export function writeButton({ sheet, layer, view, page }) {
  const button = h('button', { class: 'btn outline', type: 'button' }, icon('edit'), t('write.start'));
  button.addEventListener('click', () => { button.disabled = true; start().catch((e) => { button.disabled = false; toast(e instanceof ApiError ? errorText(e) : t('err.failed'), { kind: 'danger' }); }); });

  async function start() {
    const { strokes } = await api('GET', `${API}/pages/${encodeURIComponent(page.id)}/strokes`);
    const state = { strokes, tool: 'pen', color: INK[1], width: WIDTHS[1][0], undo: [], drawing: null, erasing: null, pointerId: null, penSeen: false, pointerType: null, pending: new Set(), failed: new Set() };
    const canvas = h('canvas', { class: 'write-canvas', 'aria-label': t('write.canvas') });
    const ink = layer.querySelector('.ink');
    if (ink) ink.style.display = 'none';          // the canvas draws every stroke while writing, so the picture's own ink would show twice
    sheet.append(canvas);
    const bar = toolbar(state, { undo, done });
    sheet.before(bar);

    const context = canvas.getContext('2d');
    const fit = () => {
      const box = sheet.getBoundingClientRect();
      const ratio = window.devicePixelRatio || 1;
      canvas.width = Math.max(1, Math.round(box.width * ratio));
      canvas.height = Math.max(1, Math.round(box.height * ratio));
      redraw();
    };
    const observer = new ResizeObserver(fit);
    observer.observe(sheet);

    const unit = () => canvas.width / view.width;     // canvas pixels per page point
    function point(e) {
      const box = canvas.getBoundingClientRect();
      return { x: ((e.clientX - box.left) / box.width) * view.width, y: ((e.clientY - box.top) / box.height) * view.height };
    }

    function paint(stroke, from = 0) {
      const pts = stroke.points;
      if (pts.length < 1) return;
      context.save();
      context.lineCap = 'round'; context.lineJoin = 'round';
      context.strokeStyle = stroke.color; context.lineWidth = Math.max(1, stroke.width * unit());
      if (stroke.tool === 'marker') context.globalAlpha = 0.45;
      context.beginPath();
      const k = unit();
      context.moveTo(pts[Math.max(0, from - 1)].x * k, pts[Math.max(0, from - 1)].y * k);
      for (let i = Math.max(1, from); i < pts.length; i += 1) context.lineTo(pts[i].x * k, pts[i].y * k);
      if (pts.length === 1) context.lineTo(pts[0].x * k + 0.01, pts[0].y * k);
      context.stroke();
      context.restore();
    }
    function redraw() { context.clearRect(0, 0, canvas.width, canvas.height); state.strokes.forEach((s) => paint(s)); }

    // every save in flight is kept, so "Fertig" can wait for them
    // `key` names what is saved; a save that failed and was done again (the same key) no longer counts as failed
    function track(promise, key) {
      const entry = promise.then(() => { state.failed.delete(key); }, () => { state.failed.add(key); }).finally(() => state.pending.delete(entry));
      state.pending.add(entry);
      return promise;
    }
    // a pen was seen on this page: from now on a finger does not write (it still scrolls), whatever the pause; it is the palm
    function seePen() {
      if (state.penSeen) return;
      state.penSeen = true;
      canvas.style.touchAction = 'pan-y pinch-zoom';
    }
    // a stroke or an erasing that was only started (nothing sent yet) is dropped
    function dropActive() {
      state.pointerId = null; state.pointerType = null; state.drawing = null; state.erasing = null;
      if (state.hidden) { state.strokes.push(...state.hidden); state.hidden = null; }
      redraw();
    }

    // ----- writing and erasing with pointer events: the mouse, a finger and a pen are one thing here -----
    canvas.addEventListener('pointerdown', (e) => {
      if (state.leaving) return;
      if (e.pointerType === 'pen') {
        seePen();
        if (state.pointerType === 'touch' && (state.drawing || state.erasing)) dropActive();   // the pen wins over a palm that started first
      }
      if (e.pointerType === 'touch' && state.penSeen) return;
      if (e.pointerId === state.pointerId) lift(e);   // the same pointer again: its end was lost; finish the old one, so drawing never sticks
      // one pointer writes at a time
      if (e.button > 0 || state.pointerId !== null || state.drawing || state.erasing) return;
      state.pointerId = e.pointerId; state.pointerType = e.pointerType;
      try { canvas.setPointerCapture(e.pointerId); } catch { /* the pointer is gone already: the stroke is drawn all the same */ }
      const p = point(e);
      if (state.tool === 'eraser') { state.erasing = { ids: new Set() }; erase(p); return; }
      state.drawing = { tool: state.tool, color: state.tool === 'marker' ? MARKER : state.color, width: state.tool === 'marker' ? state.width * 5 : state.width, points: [{ ...p, t: 0 }], began: e.timeStamp };
      paint(state.drawing);
    });
    canvas.addEventListener('pointermove', (e) => {
      if (e.pointerType === 'pen') seePen();   // a hovering pen counts, too
      if (e.pointerId !== state.pointerId || (!state.drawing && !state.erasing)) return;
      // the samples the browser put together into this event; some browsers (and synthetic events) give none, then the event itself is the sample
      const samples = e.getCoalescedEvents ? e.getCoalescedEvents() : [];
      for (const sample of (samples.length ? samples : [e])) {
        const p = point(sample);
        if (state.erasing) { erase(p); continue; }
        const stroke = state.drawing; const last = stroke.points[stroke.points.length - 1];
        if (Math.hypot(p.x - last.x, p.y - last.y) < 0.8 || stroke.points.length >= MAX_POINTS) continue;
        stroke.points.push({ ...p, t: Math.max(0, (sample.timeStamp - stroke.began) / 1000) });
        paint(stroke, stroke.points.length - 1);
      }
    });
    const lift = async (e) => {
      if (e.pointerId !== state.pointerId) return;
      state.pointerId = null; state.pointerType = null;
      if (state.erasing) { const { ids } = state.erasing; state.erasing = null; await removeStrokes([...ids]).catch(() => {}); return; }
      const stroke = state.drawing; if (!stroke) return;
      state.drawing = null;
      if (stroke.points.length < 2) stroke.points.push({ ...stroke.points[0], x: stroke.points[0].x + 0.1 });
      state.strokes.push(stroke);
      try {
        const { ids } = await track(api('POST', `${API}/pages/${encodeURIComponent(page.id)}/strokes`, { strokes: [{ tool: stroke.tool, color: stroke.color, width: stroke.width, points: stroke.points.map(({ x, y, t: time }) => ({ x: round2(x), y: round2(y), t: round2(time) })) }] }), stroke);
        stroke.id = ids[0];
        state.undo.push({ type: 'draw', strokes: [stroke] });
      } catch (error) {
        state.strokes = state.strokes.filter((s) => s !== stroke); redraw();
        toast(error instanceof ApiError ? errorText(error) : t('write.failed'), { kind: 'danger' });
      }
    };
    canvas.addEventListener('pointerup', lift);
    canvas.addEventListener('pointercancel', lift);
    canvas.addEventListener('lostpointercapture', lift);

    // the eraser takes the strokes that pass within a few points of where it goes; they disappear at once and are deleted when the pen is lifted
    function erase(p) {
      const gone = state.strokes.filter((s) => s.id && !state.erasing.ids.has(s.id) && touches(s, p));
      if (!gone.length) return;
      gone.forEach((s) => state.erasing.ids.add(s.id));
      state.hidden = (state.hidden || new Set()); gone.forEach((s) => state.hidden.add(s));
      state.strokes = state.strokes.filter((s) => !state.hidden.has(s)); redraw();
    }
    async function removeStrokes(ids) {
      if (!ids.length) return;
      const taken = (state.hidden ? [...state.hidden] : []).filter((s) => ids.includes(s.id));
      state.hidden = null;
      try {
        await track(api('POST', `${API}/pages/${encodeURIComponent(page.id)}/strokes/remove`, { ids }), taken);
        state.undo.push({ type: 'erase', strokes: taken });
      } catch (error) {
        state.strokes.push(...taken); redraw();
        toast(error instanceof ApiError ? errorText(error) : t('write.failed'), { kind: 'danger' });
      }
    }

    // a request the server answered with "no" will not work on a second try (the stroke is gone, the page is not hers); a lost connection or a busy server may
    const retryable = (error) => !(error instanceof ApiError) || error.status >= 500 || error.status === 429 || error.status === 408;

    async function undo() {
      if (state.undoing || state.leaving) return;
      const last = state.undo.pop(); if (!last) return;
      state.undoing = true;
      try {
        if (last.type === 'draw') {
          await track(api('POST', `${API}/pages/${encodeURIComponent(page.id)}/strokes/remove`, { ids: last.strokes.map((s) => s.id) }), last);
          state.strokes = state.strokes.filter((s) => !last.strokes.includes(s));
        } else {
          // an erase is taken back by the server from what it stored (pressure, tilt and time as they were), in chunks, each stroke under a new id
          const back = [];
          try {
            while (last.strokes.length) {
              const chunk = last.strokes.slice(0, RESTORE_CHUNK);
              const { restored } = await track(api('POST', `${API}/pages/${encodeURIComponent(page.id)}/strokes`, { restore: chunk.map((s) => s.id) }), last);
              for (const { from, id } of restored) {
                const stroke = chunk.find((s) => s.id === from);
                if (stroke) { stroke.id = id; back.push(stroke); }
              }
              last.strokes.splice(0, chunk.length);
            }
          } finally {
            if (back.length) { state.strokes.push(...back); state.undo.push({ type: 'draw', strokes: back }); redraw(); }
          }
        }
        redraw();
      } catch (error) {
        // what is left of the entry stays for another try only when another try can work; otherwise it is dropped and the error says so
        if (last.type === 'erase' && last.strokes.length && retryable(error)) state.undo.push(last);
        else if (last.type === 'draw' && retryable(error)) state.undo.push(last);
        toast(error instanceof ApiError ? errorText(error) : t('write.failed'), { kind: 'danger' });
      } finally {
        state.undoing = false;
      }
    }

    // leave only when what was drawn is saved (or has failed, which was said already)
    async function done() {
      if (state.leaving) return;
      state.leaving = true;
      canvas.style.pointerEvents = 'none';             // no new strokes from here on
      if (state.pending.size) toast(t('write.saving'));
      while (state.pending.size) await Promise.allSettled([...state.pending]);
      observer.disconnect();
      if (state.failed.size) { toast(t('write.unsaved'), { kind: 'danger' }); setTimeout(() => location.reload(), 2500); return; }
      location.reload();
    }
    fit();
  }
  return button;
}

/** Whether the eraser at `p` is on the stroke. */
export function touches(stroke, p, radius = ERASER_RADIUS) {
  const r = radius + stroke.width / 2;
  const pts = stroke.points;
  for (let i = 0; i < pts.length; i += 1) {
    const a = pts[i]; const b = pts[i + 1] || a;
    const dx = b.x - a.x; const dy = b.y - a.y; const len = dx * dx + dy * dy;
    const u = len ? Math.max(0, Math.min(1, ((p.x - a.x) * dx + (p.y - a.y) * dy) / len)) : 0;
    if (Math.hypot(p.x - (a.x + u * dx), p.y - (a.y + u * dy)) <= r) return true;
  }
  return false;
}

function toolbar(state, { undo, done }) {
  const bar = h('div', { class: 'write-bar cluster', role: 'toolbar', 'aria-label': t('write.tools') });
  const choose = (tool) => { state.tool = tool; refresh(); };
  const tools = [['pen', t('write.pen'), 'edit'], ['marker', t('write.marker'), 'sliders'], ['eraser', t('write.eraser'), 'trash']].map(([tool, label, ic]) => {
    const b = h('button', { class: 'btn ghost', type: 'button', 'aria-label': label }, icon(ic), label);
    b.addEventListener('click', () => choose(tool));
    b.dataset.tool = tool;
    return b;
  });
  const colors = INK.map((color) => {
    const b = h('button', { class: 'write-color', type: 'button', 'aria-label': t('write.colour') });
    b.style.background = color;
    b.addEventListener('click', () => { state.color = color; if (state.tool !== 'pen') state.tool = 'pen'; refresh(); });
    b.dataset.color = color;
    return b;
  });
  const widths = WIDTHS.map(([value, key]) => {
    const b = h('button', { class: 'btn ghost', type: 'button', text: t(key) });
    b.addEventListener('click', () => { state.width = value; refresh(); });
    b.dataset.width = String(value);
    return b;
  });
  const undoButton = h('button', { class: 'btn outline', type: 'button' }, icon('left'), t('write.undo'));
  undoButton.addEventListener('click', undo);
  const doneButton = h('button', { class: 'btn primary', type: 'button', text: t('write.done') });
  doneButton.addEventListener('click', done);
  function refresh() {
    tools.forEach((b) => b.setAttribute('aria-pressed', String(b.dataset.tool === state.tool)));
    colors.forEach((b) => b.setAttribute('aria-pressed', String(b.dataset.color === state.color && state.tool === 'pen')));
    widths.forEach((b) => b.setAttribute('aria-pressed', String(Number(b.dataset.width) === state.width)));
  }
  bar.append(...tools, ...colors, ...widths, undoButton, doneButton);
  refresh();
  return bar;
}
