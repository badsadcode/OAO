// OAO web UI. Talks to the C# host over WebView2 messages (see docs/BRIDGE.md).
// Opened in a normal browser (no host), it runs against a small fake host, so the UI can be designed without OBS.
'use strict';

const $ = (id) => document.getElementById(id);

// ------------------------------------------------------------------ host bridge

const host = (() => {
  const wv = window.chrome && window.chrome.webview;
  if (wv) return { send: (m) => wv.postMessage(m), on: (fn) => wv.addEventListener('message', (e) => fn(e.data)), fake: false };
  return fakeHost();
})();

// ------------------------------------------------------------------ UI settings (theme + layout), saved by the host

const THEMES = {
  nocturne: { label: 'Nocturne', bg: '#15131c', panel: '#1e1b28', 'panel-2': '#262233', line: '#34304a', text: '#ece9f6', muted: '#9a94b3', accent: '#b19aff' },
  ember:    { label: 'Ember',    bg: '#17120f', panel: '#211a15', 'panel-2': '#2b221b', line: '#3d3027', text: '#f6ede6', muted: '#b09a8a', accent: '#ff9f5a' },
  mint:     { label: 'Mint',     bg: '#0f1716', panel: '#15201e', 'panel-2': '#1c2a28', line: '#2a3d3a', text: '#e6f6f2', muted: '#8fb0a9', accent: '#4fe0b6' },
  daylight: { label: 'Daylight', bg: '#eceaf2', panel: '#ffffff', 'panel-2': '#f3f1f8', line: '#d8d4e4', text: '#1f1b2b', muted: '#6c6683', accent: '#7c5cff', light: true },
};

const PANELS = { preview: 'Preview', controls: 'Controls', status: 'Engine', log: 'Log' };

const LAYOUTS = {
  classic: { areas: { preview: 'main', controls: 'side', status: 'side2', log: 'bottom' }, hidden: [], sideLeft: false },
  focus:   { areas: { preview: 'main', controls: 'side', status: 'side2', log: 'bottom' }, hidden: ['status', 'log'], sideLeft: false },
  cockpit: { areas: { preview: 'main', controls: 'side', status: 'side2', log: 'bottom' }, hidden: [], sideLeft: true },
};

const DEFAULT_UI = () => ({
  theme: { preset: 'nocturne', accent: null, scale: 100, radius: 10 },
  layout: { preset: 'classic', ...structuredClone(LAYOUTS.classic), sideWidth: 340, bottomHeight: 190 },
});

let ui = DEFAULT_UI();
let uiLoaded = false;
let state = null;
let editing = false;

function mergeUi(saved) {
  const d = DEFAULT_UI();
  if (!saved || typeof saved !== 'object') return d;
  return {
    theme: { ...d.theme, ...(saved.theme || {}) },
    layout: { ...d.layout, ...(saved.layout || {}), areas: { ...d.layout.areas, ...((saved.layout || {}).areas || {}) } },
  };
}

let saveTimer = 0;
function saveUi() {
  clearTimeout(saveTimer);
  saveTimer = setTimeout(() => host.send({ type: 'saveUi', ui }), 400);
}

// ------------------------------------------------------------------ theme

function applyTheme() {
  const t = THEMES[ui.theme.preset] || THEMES.nocturne;
  const root = document.documentElement.style;
  for (const [k, v] of Object.entries(t)) if (k !== 'label' && k !== 'light') root.setProperty('--' + k, v);
  root.setProperty('--accent', ui.theme.accent || t.accent);
  root.setProperty('--scale', String(ui.theme.scale / 100));
  root.setProperty('--radius', ui.theme.radius + 'px');
  document.documentElement.toggleAttribute('data-light', !!t.light);
  requestAnimationFrame(reportPreview); // the UI size changes the preview panel's size
}

function openTheme() {
  const sw = $('themeSwatches');
  sw.replaceChildren(...Object.entries(THEMES).map(([id, t]) => {
    const b = document.createElement('button');
    b.type = 'button';
    b.className = 'swatch' + (ui.theme.preset === id ? ' selected' : '');
    b.style.background = `linear-gradient(135deg, ${t.panel} 55%, ${t.accent})`;
    b.style.color = t.text;
    b.textContent = t.label;
    b.onclick = () => { ui.theme.preset = id; ui.theme.accent = null; applyTheme(); saveUi(); openTheme(); };
    return b;
  }));
  $('thAccent').value = ui.theme.accent || (THEMES[ui.theme.preset] || THEMES.nocturne).accent;
  $('thScale').value = ui.theme.scale;
  $('thScaleVal').textContent = ui.theme.scale + '%';
  $('thRadius').value = ui.theme.radius;
  if (!$('dlgTheme').open) showDialog('dlgTheme');
}

$('thAccent').oninput = (e) => { ui.theme.accent = e.target.value; applyTheme(); saveUi(); };
$('thScale').oninput = (e) => { ui.theme.scale = Number(e.target.value); $('thScaleVal').textContent = ui.theme.scale + '%'; applyTheme(); saveUi(); };
$('thRadius').oninput = (e) => { ui.theme.radius = Number(e.target.value); applyTheme(); saveUi(); };
$('thReset').onclick = () => { ui.theme = DEFAULT_UI().theme; applyTheme(); saveUi(); openTheme(); };

// ------------------------------------------------------------------ layout

const SLOTS = ['main', 'side', 'side2', 'bottom'];

function applyLayout() {
  const L = ui.layout;
  const grid = $('grid');
  const used = {};
  for (const el of grid.querySelectorAll('.panel')) {
    const id = el.dataset.panel;
    const hidden = L.hidden.includes(id);
    el.hidden = hidden;
    el.style.gridArea = L.areas[id] || 'main';
    if (!hidden) used[L.areas[id]] = id;
  }
  const s1 = used.side ? 'side' : used.side2 ? 'side2' : null;
  const s2 = used.side2 ? 'side2' : s1;
  const row = (side) => (side ? (L.sideLeft ? `${side} main` : `main ${side}`) : 'main');
  const rows = [row(s1), row(s2)];
  if (used.bottom) rows.push(s1 ? 'bottom bottom' : 'bottom');
  grid.style.gridTemplateAreas = rows.map((r) => `"${r}"`).join(' ');
  grid.style.gridTemplateColumns = s1 ? (L.sideLeft ? `${L.sideWidth}px 1fr` : `1fr ${L.sideWidth}px`) : '1fr';
  grid.style.gridTemplateRows = used.bottom ? `1fr 1fr ${L.bottomHeight}px` : '1fr 1fr';
  requestAnimationFrame(reportPreview);
}

function buildLayoutBar() {
  const t = $('panelToggles');
  t.replaceChildren();
  for (const [id, label] of Object.entries(PANELS)) {
    const l = document.createElement('label');
    l.className = 'chk';
    const c = document.createElement('input');
    c.type = 'checkbox';
    c.checked = !ui.layout.hidden.includes(id);
    c.onchange = () => {
      ui.layout.hidden = c.checked ? ui.layout.hidden.filter((h) => h !== id) : [...ui.layout.hidden, id];
      applyLayout(); saveUi();
    };
    l.append(c, ' ' + label);
    t.append(l);
  }
  for (const [key, label, min, max] of [['sideWidth', 'Side', 240, 640], ['bottomHeight', 'Bottom', 100, 480]]) {
    const l = document.createElement('label');
    l.className = 'chk';
    const r = document.createElement('input');
    r.type = 'range'; r.min = min; r.max = max; r.step = 10; r.value = ui.layout[key];
    r.oninput = () => { ui.layout[key] = Number(r.value); applyLayout(); saveUi(); };
    l.append(label + ' ', r);
    t.append(l);
  }
  $('layoutPreset').value = ui.layout.preset in LAYOUTS ? ui.layout.preset : 'classic';
}

function setEditing(on) {
  editing = on;
  document.body.classList.toggle('editing', on);
  $('layoutBar').hidden = !on;
  if (on) buildLayoutBar();
  applyLayout();
  updatePreviewPlaceholder();
}

$('btnLayout').onclick = () => setEditing(!editing);
$('layoutDone').onclick = () => setEditing(false);
$('layoutPreset').onchange = (e) => {
  const p = e.target.value;
  ui.layout = { ...ui.layout, preset: p, ...structuredClone(LAYOUTS[p]) };
  buildLayoutBar(); applyLayout(); saveUi();
};

// Drag a panel title onto another panel to swap their places.
let dragging = null;
for (const panel of document.querySelectorAll('.panel')) {
  const h = panel.querySelector('h2');
  h.addEventListener('dragstart', (e) => {
    if (!editing) { e.preventDefault(); return; }
    dragging = panel.dataset.panel;
    e.dataTransfer.effectAllowed = 'move';
  });
  h.addEventListener('dragend', () => { dragging = null; document.querySelectorAll('.drop-target').forEach((p) => p.classList.remove('drop-target')); });
  panel.addEventListener('dragover', (e) => { if (dragging && dragging !== panel.dataset.panel) { e.preventDefault(); panel.classList.add('drop-target'); } });
  panel.addEventListener('dragleave', () => panel.classList.remove('drop-target'));
  panel.addEventListener('drop', (e) => {
    e.preventDefault();
    panel.classList.remove('drop-target');
    const a = dragging, b = panel.dataset.panel;
    if (!a || a === b) return;
    const areas = ui.layout.areas;
    [areas[a], areas[b]] = [areas[b], areas[a]];
    ui.layout.preset = 'custom';
    applyLayout(); saveUi();
  });
}

// ------------------------------------------------------------------ preview placement
// The preview is a native window the host moves over #previewBody. It can't be covered by HTML, so it's hidden
// while a dialog is open or the layout is being edited.

let lastRect = '';
function reportPreview() {
  const el = $('previewBody');
  const r = el.getBoundingClientRect();
  const panelHidden = el.closest('.panel').hidden;
  const dialogOpen = !!document.querySelector('dialog[open]');
  const visible = !!(state && state.engine.running) && !editing && !dialogOpen && !panelHidden && r.width > 0 && r.height > 0;
  const msg = { type: 'previewRect', x: r.left, y: r.top, w: r.width, h: r.height, dpr: window.devicePixelRatio, visible };
  const key = JSON.stringify(msg);
  if (key === lastRect) return;
  lastRect = key;
  host.send(msg);
}
new ResizeObserver(() => reportPreview()).observe($('previewBody'));
window.addEventListener('resize', () => requestAnimationFrame(reportPreview));

function showDialog(id) {
  const d = $(id);
  d.showModal();
  reportPreview();
}
for (const d of document.querySelectorAll('dialog')) d.addEventListener('close', () => requestAnimationFrame(reportPreview));

function updatePreviewPlaceholder() {
  const t = $('previewText');
  t.classList.remove('error');
  if (!state) t.textContent = 'Starting the engine…';
  else if (state.engine.error) { t.textContent = state.engine.error; t.classList.add('error'); }
  else if (editing) t.textContent = 'The live preview comes back when you press Done.';
  else t.textContent = state.engine.running ? '' : 'Starting the engine…';
}

// ------------------------------------------------------------------ controls

$('btnLive').onclick = () => {
  if (state && state.streaming) {
    if (confirm('End the stream?')) host.send({ type: 'stopStream' });
  } else host.send({ type: 'goLive' });
};
$('btnRec').onclick = () => host.send({ type: state && state.recording ? 'stopRecording' : 'startRecording' });
$('btnOao').onclick = () => {
  if (!state || (!state.streaming && !state.recording)) { toast('Nothing to end. Over and out anyway. 🫡'); return; }
  if (confirm('Over and Out: end the stream and the recording?')) host.send({ type: 'overAndOut' });
};

let liveSince = 0, recSince = 0;
const hms = (ms) => new Date(ms).toISOString().slice(11, 19);
setInterval(() => {
  if (liveSince) $('liveTime').textContent = hms(Date.now() - liveSince);
  if (recSince) $('recTime').textContent = hms(Date.now() - recSince);
}, 500);

function render() {
  const s = state;
  const live = s.streaming, rec = s.recording;
  if (live && !liveSince) liveSince = Date.now();
  if (!live) liveSince = 0;
  if (rec && !recSince) recSince = Date.now();
  if (!rec) recSince = 0;

  $('onair').hidden = !live;
  $('recBadge').hidden = !rec;
  $('btnLive').classList.toggle('on', live);
  $('btnLive').querySelector('.lbl').textContent = live ? 'End stream' : 'Go Live';
  $('btnRec').classList.toggle('on', rec);
  $('btnRec').querySelector('.lbl').textContent = rec ? 'Stop recording' : 'Record';
  for (const b of ['btnLive', 'btnRec', 'btnOao']) $(b).disabled = !s.engine.running;
  $('keyHint').hidden = s.settings.hasKey || !s.engine.running;

  const e = s.engine;
  $('stEngine').textContent = e.running ? 'running' : e.error ? 'not running' : 'starting…';
  $('stEngine').className = e.running ? 'ok-text' : e.error ? 'err-text' : '';
  $('stCanvas').textContent = e.canvas || '–';
  $('stEncoder').textContent = e.encoder || 'picked on first start';
  $('stModules').textContent = e.modules ? e.modules.length + ' loaded' : '–';
  $('stFailed').hidden = !(e.failed && e.failed.length);
  $('stFailed').textContent = e.failed && e.failed.length ? 'Missing: ' + e.failed.join(', ') : '';
  updatePreviewPlaceholder();
  reportPreview();
}

// ------------------------------------------------------------------ settings dialog

function openSettings() {
  const s = state ? state.settings : {};
  $('setKey').value = '';
  $('setClearKey').checked = false;
  $('keyState').textContent = s.hasKey ? '(saved ✓, leave blank to keep it)' : '(not set)';
  $('setServer').value = s.server || '';
  $('setBitrate').value = s.bitrate || 6000;
  $('setFps').value = String(s.fps || 60);
  $('setRecord').value = s.recordFolder || '';
  $('setObs').value = s.obsPath || '';
  showDialog('dlgSettings');
}
$('btnSettings').onclick = openSettings;
$('btnTheme').onclick = openTheme;
$('btnSaveSettings').onclick = () => host.send({
  type: 'saveSettings',
  settings: {
    streamKey: $('setKey').value, clearKey: $('setClearKey').checked, server: $('setServer').value,
    bitrate: Number($('setBitrate').value), fps: Number($('setFps').value),
    recordFolder: $('setRecord').value, obsPath: $('setObs').value,
  },
});
$('btnRestart').onclick = () => host.send({ type: 'restart' });
document.addEventListener('click', (e) => {
  const a = e.target.closest('[data-open]');
  if (a) { e.preventDefault(); if (a.dataset.open === 'settings') openSettings(); }
});

// ------------------------------------------------------------------ log + toasts

const logEl = $('log');
function addLog(lines) {
  const stick = logEl.scrollTop + logEl.clientHeight >= logEl.scrollHeight - 30;
  const frag = document.createDocumentFragment();
  for (const l of lines) {
    const d = document.createElement('div');
    d.className = l.level;
    d.textContent = l.text;
    frag.append(d);
  }
  logEl.append(frag);
  while (logEl.childElementCount > 1500) logEl.firstElementChild.remove();
  if (stick) logEl.scrollTop = logEl.scrollHeight;
}
$('logProblems').onchange = (e) => logEl.classList.toggle('problems-only', e.target.checked);
$('btnLogFolder').onclick = () => host.send({ type: 'openLogFolder' });

function toast(text, kind = '', action = null) {
  const t = document.createElement('div');
  t.className = 'toast ' + kind;
  t.textContent = text;
  if (action === 'openRecordFolder') {
    const b = document.createElement('button');
    b.className = 'ghost small';
    b.textContent = 'Show';
    b.onclick = () => host.send({ type: 'openRecordFolder' });
    t.append(b);
  }
  $('toasts').append(t);
  setTimeout(() => t.remove(), kind === 'error' ? 9000 : 4500);
}

// ------------------------------------------------------------------ messages from the host

host.on((m) => {
  switch (m.type) {
    case 'state':
      state = m;
      if (!uiLoaded) { ui = mergeUi(m.ui); uiLoaded = true; applyTheme(); applyLayout(); }
      render();
      break;
    case 'log': addLog(m.lines || []); break;
    case 'toast': toast(m.text, m.kind, m.action); break;
  }
});

applyTheme();
applyLayout();
host.send({ type: 'ready' });

// ------------------------------------------------------------------ fake host (browser-only design mode)

function fakeHost() {
  let listener = () => {};
  const s = {
    type: 'state',
    engine: { running: true, error: null, encoder: 'obs_nvenc_h264_tex', modules: ['win-capture', 'win-wasapi', 'obs-ffmpeg', 'obs-nvenc', 'obs-outputs', 'rtmp-services', 'obs-browser'], failed: [], canvas: '1920×1080 @ 60' },
    streaming: false, recording: false,
    settings: { server: 'rtmps://a.rtmps.youtube.com:443/live2', hasKey: false, recordFolder: 'C:\\Users\\You\\Videos\\OAO', bitrate: 6000, fps: 60, obsPath: null },
    ui: JSON.parse(localStorage.getItem('oao.ui') || 'null'),
  };
  const emit = (m) => setTimeout(() => listener(structuredClone(m)), 30);
  console.info('OAO: no host found, running against the fake host (design mode).');
  return {
    fake: true,
    on: (fn) => { listener = fn; },
    send: (m) => {
      switch (m.type) {
        case 'ready':
          emit(s);
          emit({ type: 'log', lines: [
            { level: 'info', text: '[OAO] using OBS at C:\\Program Files\\obs-studio' },
            { level: 'info', text: 'libobs: 33.0.3' },
            { level: 'info', text: '[OAO] modules loaded: ' + s.engine.modules.join(', ') },
            { level: 'warning', text: '[OAO] this is the fake host: nothing is really live 🙃' },
          ] });
          break;
        case 'goLive': if (!s.settings.hasKey) emit({ type: 'toast', kind: 'error', text: 'Stream: No stream key set.' }); else { s.streaming = true; emit(s); } break;
        case 'stopStream': s.streaming = false; emit(s); break;
        case 'startRecording': s.recording = true; emit(s); break;
        case 'stopRecording': s.recording = false; emit(s); emit({ type: 'toast', kind: 'ok', text: 'Saved OAO 2026-12-14 10-00-00.mkv', action: 'openRecordFolder' }); break;
        case 'overAndOut': s.streaming = false; s.recording = false; emit(s); break;
        case 'saveSettings': if (m.settings.streamKey) s.settings.hasKey = true; if (m.settings.clearKey) s.settings.hasKey = false; emit(s); emit({ type: 'toast', kind: 'ok', text: 'Saved.' }); break;
        case 'saveUi': localStorage.setItem('oao.ui', JSON.stringify(m.ui)); break;
      }
    },
  };
}
