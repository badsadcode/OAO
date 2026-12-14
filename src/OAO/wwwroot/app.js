// OAO Studio web UI. Talks to the C# host over WebView2 messages (see docs/BRIDGE.md).
// Opened in a normal browser (no host), it runs against a fake host, so the design can be worked on without OBS.
'use strict';

const $ = (id) => document.getElementById(id);
const el = (tag, cls, text) => { const e = document.createElement(tag); if (cls) e.className = cls; if (text != null) e.textContent = text; return e; };
const icon = (name) => { const i = el('i'); i.dataset.icon = name; i.innerHTML = window.iconSvg(name); i.dataset.filled = name; return i; };
const setIcon = (i, name) => { if (i.dataset.filled !== name) { i.dataset.icon = name; i.innerHTML = window.iconSvg(name); i.dataset.filled = name; } };

// ------------------------------------------------------------------ host bridge

const host = (() => {
  const wv = window.chrome && window.chrome.webview;
  if (wv) return { send: (m) => wv.postMessage(m), on: (fn) => wv.addEventListener('message', (e) => fn(e.data)), fake: false };
  return fakeHost();
})();

// ------------------------------------------------------------------ UI preferences (theme + layout), saved by the host

const THEMES = {
  evergreen: { label: 'Evergreen', bg: '#1d2225', chrome: '#232a2d', panel: '#283034', 'panel-2': '#313a3f', hover: '#363f44', line: '#3a4449', text: '#e8ecea', muted: '#9ba7a5', accent: '#7fcf9a' },
  nocturne:  { label: 'Nocturne',  bg: '#141219', chrome: '#1a1722', panel: '#1f1c29', 'panel-2': '#282435', hover: '#2e2a3c', line: '#353048', text: '#ece9f6', muted: '#9a94b3', accent: '#b19aff' },
  ember:     { label: 'Ember',     bg: '#17120f', chrome: '#1d1713', panel: '#221b16', 'panel-2': '#2c231d', hover: '#332820', line: '#3e3128', text: '#f6ede6', muted: '#b09a8a', accent: '#ff9f5a' },
  daylight:  { label: 'Daylight',  bg: '#e6e9e8', chrome: '#f4f6f5', panel: '#ffffff', 'panel-2': '#eef1f0', hover: '#e4e9e7', line: '#d3d9d7', text: '#1c2422', muted: '#66716f', accent: '#2f9e5e', light: true },
};

const DOCKS = { scenes: 'Scenes', sources: 'Sources', program: 'Program', mixer: 'Audio Mixer', chat: 'Live Chat', controls: 'Controls' };

const DEFAULT_LAYOUT = () => ({
  columns: { left: ['scenes', 'sources'], center: ['program', 'mixer'], right: ['chat', 'controls'] },
  hidden: [],
  widths: { left: 330, right: 370 },
  weights: { scenes: 1.25, sources: 1, program: 2.7, mixer: 1, chat: 1.45, controls: 1 },
});
const DEFAULT_UI = () => ({ theme: { preset: 'evergreen', accent: null, scale: 100, radius: 6 }, layout: DEFAULT_LAYOUT() });

let ui = DEFAULT_UI();
let uiLoaded = false;
let state = null;
let editing = false;

function mergeUi(saved) {
  const d = DEFAULT_UI();
  if (!saved || typeof saved !== 'object' || !saved.layout || !saved.layout.columns) return d; // old/foreign layouts: start fresh
  const L = { ...d.layout, ...saved.layout, widths: { ...d.layout.widths, ...saved.layout.widths }, weights: { ...d.layout.weights, ...saved.layout.weights } };
  // Every dock must live in exactly one column, even after we add new docks in an update.
  const seen = new Set();
  for (const c of ['left', 'center', 'right']) L.columns[c] = (L.columns[c] || []).filter((id) => DOCKS[id] && !seen.has(id) && seen.add(id));
  for (const [c, ids] of Object.entries(d.layout.columns)) for (const id of ids) if (!seen.has(id)) L.columns[c].push(id);
  return { theme: { ...d.theme, ...(saved.theme || {}) }, layout: L };
}

let saveTimer = 0;
const saveUi = () => { clearTimeout(saveTimer); saveTimer = setTimeout(() => host.send({ type: 'saveUi', ui }), 400); };

// ------------------------------------------------------------------ theme

function themeOf() { return THEMES[ui.theme.preset] || THEMES.evergreen; }

function applyTheme() {
  const t = themeOf();
  const root = document.documentElement.style;
  for (const [k, v] of Object.entries(t)) if (k !== 'label' && k !== 'light') root.setProperty('--' + k, v);
  root.setProperty('--accent', ui.theme.accent || t.accent);
  root.setProperty('--scale', String(ui.theme.scale / 100));
  root.setProperty('--radius', ui.theme.radius + 'px');
  document.documentElement.toggleAttribute('data-light', !!t.light);
  $('sbThemeName').textContent = t.label;
  requestAnimationFrame(reportPreview);
}

function openTheme() {
  $('themeSwatches').replaceChildren(...Object.entries(THEMES).map(([id, t]) => {
    const b = el('button', 'swatch' + (ui.theme.preset === id ? ' selected' : ''), t.label);
    b.type = 'button';
    b.style.background = `linear-gradient(135deg, ${t.panel} 55%, ${t.accent})`;
    b.style.color = t.text;
    b.onclick = () => { ui.theme.preset = id; ui.theme.accent = null; applyTheme(); saveUi(); openTheme(); };
    return b;
  }));
  $('thAccent').value = ui.theme.accent || themeOf().accent;
  $('thScale').value = ui.theme.scale;
  $('thScaleVal').textContent = ui.theme.scale + '%';
  $('thRadius').value = ui.theme.radius;
  if (!$('dlgTheme').open) showDialog('dlgTheme');
}
$('thAccent').oninput = (e) => { ui.theme.accent = e.target.value; applyTheme(); saveUi(); };
$('thScale').oninput = (e) => { ui.theme.scale = Number(e.target.value); $('thScaleVal').textContent = ui.theme.scale + '%'; applyTheme(); saveUi(); };
$('thRadius').oninput = (e) => { ui.theme.radius = Number(e.target.value); applyTheme(); saveUi(); };
$('thReset').onclick = () => { ui.theme = DEFAULT_UI().theme; applyTheme(); saveUi(); openTheme(); };
$('sbTheme').onclick = openTheme;

// ------------------------------------------------------------------ dock layout: 3 columns, docks stacked, draggable gaps

// Docks get detached while columns are rebuilt, so keep direct references instead of querying the document.
const DOCK_ELS = new Map([...document.querySelectorAll('.dock')].map((d) => [d.dataset.dock, d]));
const dockEl = (id) => DOCK_ELS.get(id);

function applyLayout() {
  const L = ui.layout;
  const pool = $('dockPool');
  for (const col of ['left', 'center', 'right']) {
    const c = document.querySelector(`.column[data-col="${col}"]`);
    const ids = L.columns[col].filter((id) => !L.hidden.includes(id));
    c.replaceChildren();
    ids.forEach((id, i) => {
      if (i > 0) c.append(rowSplitter(ids[i - 1], id));
      const d = dockEl(id);
      d.style.flex = `${L.weights[id] || 1} 1 0`;
      c.append(d);
    });
    const empty = ids.length === 0;
    c.hidden = empty && col !== 'center';
    if (col !== 'center') {
      c.style.width = L.widths[col] + 'px';
      document.querySelector(`.col-split[data-split="${col}"]`).hidden = empty;
    }
  }
  for (const id of L.hidden) pool.append(dockEl(id));
  requestAnimationFrame(reportPreview);
}

function rowSplitter(above, below) {
  const s = el('div', 'row-split');
  s.onpointerdown = (e) => {
    const a = dockEl(above), b = dockEl(below);
    const ha = a.getBoundingClientRect().height, hb = b.getBoundingClientRect().height;
    const wa = ui.layout.weights[above] || 1, wb = ui.layout.weights[below] || 1;
    drag(e, s, true, (dx, dy) => {
      const min = 70;
      const na = Math.max(min, Math.min(ha + hb - min, ha + dy));
      const sum = wa + wb;
      ui.layout.weights[above] = sum * na / (ha + hb);
      ui.layout.weights[below] = sum - ui.layout.weights[above];
      a.style.flex = `${ui.layout.weights[above]} 1 0`;
      b.style.flex = `${ui.layout.weights[below]} 1 0`;
    });
  };
  return s;
}

for (const s of document.querySelectorAll('.col-split')) {
  s.onpointerdown = (e) => {
    const side = s.dataset.split;
    const start = ui.layout.widths[side];
    drag(e, s, false, (dx) => {
      ui.layout.widths[side] = Math.max(220, Math.min(720, start + (side === 'left' ? dx : -dx)));
      document.querySelector(`.column[data-col="${side}"]`).style.width = ui.layout.widths[side] + 'px';
    });
  };
}

function drag(e, handle, rows, move) {
  e.preventDefault();
  const x0 = e.clientX, y0 = e.clientY;
  handle.classList.add('dragging');
  document.body.classList.add('resizing');
  document.body.classList.toggle('rows', rows);
  const onMove = (ev) => { move(ev.clientX - x0, ev.clientY - y0); reportPreview(); };
  const onUp = () => {
    handle.classList.remove('dragging');
    document.body.classList.remove('resizing', 'rows');
    window.removeEventListener('pointermove', onMove);
    window.removeEventListener('pointerup', onUp);
    saveUi();
  };
  window.addEventListener('pointermove', onMove);
  window.addEventListener('pointerup', onUp);
}

function setDockVisible(id, visible) {
  ui.layout.hidden = visible ? ui.layout.hidden.filter((h) => h !== id) : [...new Set([...ui.layout.hidden, id])];
  applyLayout(); saveUi();
}

function setEditing(on) {
  editing = on;
  document.body.classList.toggle('editing', on);
  $('editBar').hidden = !on;
  updatePreviewPlaceholder();
  requestAnimationFrame(reportPreview);
}
$('btnEditDone').onclick = () => setEditing(false);
$('btnResetLayout').onclick = () => { ui.layout = DEFAULT_LAYOUT(); applyLayout(); saveUi(); };

// Rearrange mode: drag a dock's title onto another dock to swap them (across columns too).
let dragging = null;
for (const d of document.querySelectorAll('.dock')) {
  const h = d.querySelector(':scope > header');
  h.addEventListener('dragstart', (e) => { if (!editing) { e.preventDefault(); return; } dragging = d.dataset.dock; e.dataTransfer.effectAllowed = 'move'; });
  h.addEventListener('dragend', () => { dragging = null; document.querySelectorAll('.drop-target').forEach((x) => x.classList.remove('drop-target')); });
  d.addEventListener('dragover', (e) => { if (dragging && dragging !== d.dataset.dock) { e.preventDefault(); d.classList.add('drop-target'); } });
  d.addEventListener('dragleave', () => d.classList.remove('drop-target'));
  d.addEventListener('drop', (e) => {
    e.preventDefault();
    d.classList.remove('drop-target');
    const a = dragging, b = d.dataset.dock;
    if (!a || a === b) return;
    const cols = ui.layout.columns;
    const where = (id) => { for (const c in cols) { const i = cols[c].indexOf(id); if (i >= 0) return [c, i]; } };
    const [ca, ia] = where(a), [cb, ib] = where(b);
    cols[ca][ia] = b; cols[cb][ib] = a;
    [ui.layout.weights[a], ui.layout.weights[b]] = [ui.layout.weights[b], ui.layout.weights[a]];
    applyLayout(); saveUi();
  });
}

// ------------------------------------------------------------------ menus

const MENUS = {
  File: () => [
    { label: 'Show recordings', run: () => host.send({ type: 'openRecordFolder' }) },
    { label: 'Restart OAO', run: () => host.send({ type: 'restart' }) },
    '-',
    { label: 'Exit', run: () => host.send({ type: 'exit' }) },
  ],
  Edit: () => [
    { label: 'Undo', disabled: true, kbd: 'M2' },
    { label: 'Transform source…', disabled: true, kbd: 'M2' },
    '-',
    { label: 'Settings…', run: openSettings },
  ],
  View: () => [
    { label: 'Theme…', run: openTheme },
    { label: 'Big preview', tick: document.body.classList.contains('solo'), run: toggleSolo, kbd: 'F11' },
    { label: 'Studio Mode', disabled: true, kbd: 'M2' },
  ],
  Docks: () => [
    ...Object.entries(DOCKS).map(([id, label]) => ({ label, tick: !ui.layout.hidden.includes(id), run: () => setDockVisible(id, ui.layout.hidden.includes(id)) })),
    '-',
    { label: 'Rearrange docks…', run: () => setEditing(true) },
    { label: 'Reset layout', run: () => { ui.layout = DEFAULT_LAYOUT(); applyLayout(); saveUi(); } },
  ],
  Tools: () => [
    { label: 'Settings…', run: openSettings },
    { label: 'Open log file', run: () => host.send({ type: 'openLogFolder' }) },
  ],
  Help: () => [
    { label: 'Open log file (send this to Sage)', run: () => host.send({ type: 'openLogFolder' }) },
    { label: 'About OAO', run: () => toast(`OAO Studio ${host.fake ? '(design mode)' : ''}: Over and Out. Made at Bad Ideas Works, on top of libobs from the OBS Project.`) },
  ],
};

let openMenu = null;
for (const name of Object.keys(MENUS)) {
  const b = el('button', null, name);
  b.onclick = (e) => { e.stopPropagation(); openMenu === name ? closeMenu() : showMenu(name, b); };
  b.onmouseenter = () => { if (openMenu && openMenu !== name) showMenu(name, b); };
  $('menus').append(b);
}

function showMenu(name, anchor) {
  const pop = $('menuPop');
  pop.replaceChildren(...MENUS[name]().map((it) => {
    if (it === '-') return el('hr');
    const b = el('button');
    b.disabled = !!it.disabled;
    b.append(el('span', 'tick', it.tick ? '✓' : ''), el('span', null, it.label));
    if (it.kbd) b.append(el('span', 'kbd', it.kbd));
    b.onclick = () => { closeMenu(); it.run && it.run(); };
    return b;
  }));
  const r = anchor.getBoundingClientRect();
  pop.style.left = r.left + 'px';
  pop.style.top = r.bottom + 2 + 'px';
  pop.hidden = false;
  document.querySelectorAll('.menus button').forEach((x) => x.classList.toggle('open', x === anchor));
  openMenu = name;
  reportPreview();
}
function closeMenu() {
  $('menuPop').hidden = true;
  document.querySelectorAll('.menus button.open').forEach((x) => x.classList.remove('open'));
  openMenu = null;
  reportPreview();
}
document.addEventListener('click', (e) => { if (openMenu && !e.target.closest('#menuPop')) closeMenu(); });
document.addEventListener('keydown', (e) => {
  if (e.key === 'Escape') { if (openMenu) closeMenu(); else if (document.body.classList.contains('solo')) toggleSolo(); else if (editing) setEditing(false); }
  if (e.key === 'F11') { e.preventDefault(); toggleSolo(); }
});

function toggleSolo() { document.body.classList.toggle('solo'); requestAnimationFrame(reportPreview); }
$('btnSolo').onclick = toggleSolo;

// ------------------------------------------------------------------ preview placement
// The live preview is a native window the host moves over #previewBody. HTML can't be drawn on top of it, so it
// hides while a menu or dialog is open or the docks are being rearranged.

let lastRect = '';
function reportPreview() {
  const body = $('previewBody');
  const r = body.getBoundingClientRect();
  const inPool = !!body.closest('#dockPool');
  const covered = !!document.querySelector('dialog[open]') || !!openMenu || editing;
  const visible = !!(state && state.engine.running) && !covered && !inPool && r.width > 0 && r.height > 0;
  const msg = { type: 'previewRect', x: r.left, y: r.top, w: r.width, h: r.height, dpr: window.devicePixelRatio, visible };
  const key = JSON.stringify(msg);
  if (key === lastRect) return;
  lastRect = key;
  host.send(msg);
}
new ResizeObserver(() => reportPreview()).observe($('previewBody'));
window.addEventListener('resize', () => requestAnimationFrame(reportPreview));

function showDialog(id) { $(id).showModal(); reportPreview(); }
for (const d of document.querySelectorAll('dialog')) d.addEventListener('close', () => requestAnimationFrame(reportPreview));

function updatePreviewPlaceholder() {
  const t = $('previewText');
  t.classList.remove('error');
  if (!state) t.textContent = 'Starting the engine…';
  else if (state.engine.error) { t.textContent = state.engine.error; t.classList.add('error'); }
  else if (editing) t.textContent = 'The live preview comes back when you press Done.';
  else t.textContent = state.engine.running ? '' : 'Starting the engine…';
  // Design mode has no real preview, so show the active scene's artwork instead.
  const art = host.fake && state && (state.scenes || []).find((x) => x.active);
  $('previewPlaceholder').style.background = art && art.art ? art.art : '';
}

// ------------------------------------------------------------------ scenes & sources

const SOURCE_ICONS = { display: 'monitor', window: 'monitor', game: 'gamepad', image: 'image', text: 'text', browser: 'globe', overlay: 'layers', alerts: 'bell', camera: 'camera', media: 'play' };

function renderScenes() {
  const list = $('sceneList');
  const scenes = (state && state.scenes) || [];
  if (!scenes.length) { list.replaceChildren(el('div', 'empty', state && state.engine.running ? 'No scenes yet.' : 'Scenes appear when the engine is running.')); return; }
  list.replaceChildren(...scenes.map((s) => {
    const row = el('div', 'row-item' + (s.active ? ' active' : ''));
    const th = el('div', 'thumb');
    if (s.art) th.style.background = s.art; else th.append(icon('layers'));
    row.append(th, el('span', 'scene-name', s.name));
    row.title = host.fake ? '' : 'Switching and editing scenes arrives in M2';
    return row;
  }));

  const active = scenes.find((s) => s.active) || scenes[0];
  const items = active.items || [];
  const src = $('sourceList');
  if (!items.length) { src.replaceChildren(el('div', 'empty', 'This scene has no sources.')); return; }
  src.replaceChildren(...items.map((it) => {
    const row = el('div', 'row-item source-row' + (it.visible ? '' : ' off'));
    const eye = el('button', 'icon-btn' + (it.visible ? ' on' : ''));
    eye.title = it.visible ? 'Hide' : 'Show';
    eye.append(icon(it.visible ? 'eye' : 'eyeOff'));
    eye.onclick = () => host.send({ type: 'setItemVisible', id: it.id, visible: !it.visible });
    const lock = el('button', 'icon-btn' + (it.locked ? ' on' : ''));
    lock.title = it.locked ? 'Unlock' : 'Lock';
    lock.append(icon(it.locked ? 'lock' : 'unlock'));
    lock.onclick = () => host.send({ type: 'setItemLocked', id: it.id, locked: !it.locked });
    row.append(icon(SOURCE_ICONS[it.kind] || 'layers'), el('span', 'name', it.name), eye, lock);
    return row;
  }));
}

// ------------------------------------------------------------------ audio mixer

const AUDIO_ICONS = { mic: 'mic', desktop: 'desktopAudio', game: 'gamepad', music: 'music' };
const channels = new Map(); // id → { row, unlitL, unlitR, db, slider, mute, peakL, peakR }
const dbText = (db) => (db <= -100 ? '-inf dB' : `${db.toFixed(1)} dB`);
const meterPct = (db) => Math.max(0, Math.min(100, ((db + 60) / 60) * 100));

function renderMixer() {
  const audio = (state && state.audio) || [];
  const mixer = $('mixer');
  const ids = audio.map((a) => a.id).join();
  if (mixer.dataset.ids !== ids) {
    channels.clear();
    mixer.dataset.ids = ids;
    if (!audio.length) { mixer.replaceChildren(el('div', 'empty', 'Audio sources appear when the engine is running.')); return; }
    mixer.replaceChildren(...audio.map((a) => {
      const row = el('div', 'ch');
      const meters = el('div', 'meters');
      const mk = () => { const m = el('div', 'meter'); const u = el('div', 'unlit'); u.style.width = '100%'; m.append(u); return [m, u]; };
      const [mL, uL] = mk(), [mR, uR] = mk();
      meters.append(el('span', null, 'L'), mL, el('span', null, 'R'), mR);
      const db = el('span', 'db');
      const slider = el('input');
      slider.type = 'range'; slider.min = -60; slider.max = 0; slider.step = 0.1;
      slider.title = 'Volume';
      let pending = 0;
      slider.oninput = () => {
        const v = Number(slider.value) <= -60 ? -100 : Number(slider.value);
        db.textContent = dbText(v);
        cancelAnimationFrame(pending);
        pending = requestAnimationFrame(() => host.send({ type: 'setVolume', id: a.id, db: v }));
      };
      const mute = el('button', 'icon-btn');
      mute.append(icon('speaker'));
      mute.onclick = () => host.send({ type: 'setMuted', id: a.id, muted: !channels.get(a.id).muted });
      const gear = el('button', 'icon-btn');
      gear.disabled = true;
      gear.title = 'Filters (noise suppression, gain…) arrive in M1';
      gear.append(icon('gear'));
      row.append(icon(AUDIO_ICONS[a.kind] || 'speaker'), el('span', 'name', a.name), meters, db, slider, mute, gear);
      channels.set(a.id, { row, uL, uR, db, slider, mute, peakL: -100, peakR: -100, muted: false });
      return row;
    }));
  }
  for (const a of audio) {
    const c = channels.get(a.id);
    if (!c) continue;
    c.muted = a.muted;
    c.row.classList.toggle('muted-ch', a.muted);
    c.mute.classList.toggle('on', a.muted);
    c.mute.title = a.muted ? 'Unmute' : 'Mute';
    setIcon(c.mute.querySelector('i'), a.muted ? 'speakerOff' : 'speaker');
    if (document.activeElement !== c.slider) {
      c.slider.value = Math.max(-60, a.db);
      c.db.textContent = dbText(a.db);
    }
  }
}

function updateMeters(levels) {
  for (const lv of levels) {
    const c = channels.get(lv.id);
    if (!c) continue;
    // Fall back gently (like a real meter) instead of jumping to silence between audio packets.
    c.peakL = Math.max(lv.l, c.peakL - 2.5);
    c.peakR = Math.max(lv.r, c.peakR - 2.5);
    c.uL.style.width = 100 - meterPct(c.peakL) + '%';
    c.uR.style.width = 100 - meterPct(c.peakR) + '%';
  }
}

// ------------------------------------------------------------------ chat (M4: real YouTube chat)

const CHAT_COLORS = ['#9be27a', '#d58cff', '#ffb35c', '#68d6ff', '#ff8fb1', '#f4e06d'];
function renderChat(messages) {
  const chat = $('chat');
  if (!messages) {
    chat.replaceChildren(el('div', 'empty', 'YouTube live chat shows up here once OAO can sign in to YouTube (milestone M4).'));
    $('chatInput').disabled = true;
    return;
  }
  $('chatInput').disabled = false;
  chat.replaceChildren(...messages.map((m) => {
    const d = el('div', 'msg');
    const who = el('span', 'who', m.who + ':');
    let h = 0; for (const ch of m.who) h = (h * 31 + ch.charCodeAt(0)) >>> 0;
    who.style.color = CHAT_COLORS[h % CHAT_COLORS.length];
    d.append(el('span', 'time', `[${m.time}]`), who, document.createTextNode(m.text));
    return d;
  }));
  chat.scrollTop = chat.scrollHeight;
}
$('chatForm').onsubmit = (e) => {
  e.preventDefault();
  const t = $('chatInput').value.trim();
  if (t) host.send({ type: 'chatSend', text: t });
  $('chatInput').value = '';
};

// ------------------------------------------------------------------ controls + status

$('btnLive').onclick = () => {
  if (state && state.streaming) { if (confirm('End the stream?')) host.send({ type: 'stopStream' }); }
  else host.send({ type: 'goLive' });
};
$('btnRec').onclick = () => host.send({ type: state && state.recording ? 'stopRecording' : 'startRecording' });
$('btnOao').onclick = () => {
  if (!state || (!state.streaming && !state.recording)) { toast('Nothing to end. Over and out anyway. 🫡'); return; }
  if (confirm('Over and Out: end the stream and the recording?')) host.send({ type: 'overAndOut' });
};

let liveSince = 0, recSince = 0;
const hms = (ms) => new Date(Math.max(0, ms)).toISOString().slice(11, 19);
setInterval(() => {
  if (liveSince) $('liveTime').textContent = hms(Date.now() - liveSince);
  if (recSince) $('recTime').textContent = hms(Date.now() - recSince);
}, 500);

function render() {
  const s = state;
  const live = s.streaming, rec = s.recording;
  if (live && !liveSince) liveSince = Date.now() - (s.liveForMs || 0);
  if (!live) liveSince = 0;
  if (rec && !recSince) recSince = Date.now();
  if (!rec) recSince = 0;

  $('onair').hidden = !live;
  $('liveTime').hidden = !live;
  $('recBadge').hidden = !rec;
  $('btnLive').classList.toggle('on', live);
  setIcon($('btnLive').querySelector('i'), live ? 'stop' : 'broadcast');
  $('btnLive').querySelector('.lbl').textContent = live ? 'Stop Streaming' : 'Start Streaming';
  $('btnRec').classList.toggle('on', rec);
  setIcon($('btnRec').querySelector('i'), rec ? 'stop' : 'record');
  $('btnRec').querySelector('.lbl').textContent = rec ? 'Stop Recording' : 'Start Recording';
  for (const b of ['btnLive', 'btnRec', 'btnOao']) $(b).disabled = !s.engine.running;
  $('keyHint').hidden = s.settings.hasKey || !s.engine.running;
  if (s.engine.canvas) $('canvasOpt').textContent = s.engine.canvas.split(' @')[0].replace('×', ' × ');

  renderScenes();
  renderMixer();
  renderChat(s.chat);
  updatePreviewPlaceholder();
  reportPreview();
}

function renderStats(st) {
  const h = $('sbHealth');
  h.className = 'stat ' + st.health;
  h.querySelector('span').textContent = { offline: 'Offline', excellent: 'Excellent', good: 'Good', poor: 'Poor' }[st.health] || st.health;
  $('sbKbps').textContent = `${Math.round(st.kbps)} kb/s`;
  $('sbDropped').textContent = `${st.dropped} dropped frame${st.dropped === 1 ? '' : 's'}`;
  $('sbCpu').textContent = `CPU ${st.cpu.toFixed(1)}%`;
  $('sbFps').textContent = `${Math.round(st.fps)} FPS`;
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
$('btnGear').onclick = openSettings;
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

// ------------------------------------------------------------------ toasts (the full log lives in the log file)

function toast(text, kind = '', action = null) {
  const t = el('div', 'toast ' + kind, text);
  if (action === 'openRecordFolder') {
    const b = el('button', 'ghost', 'Show');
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
    case 'meters': updateMeters(m.levels || []); break;
    case 'stats': renderStats(m.stats); break;
    case 'toast': toast(m.text, m.kind, m.action); break;
    case 'log': for (const l of m.lines || []) if (l.level === 'error') console.error(l.text); break;
  }
});

window.fillIcons();
applyTheme();
applyLayout();
host.send({ type: 'ready' });

// ------------------------------------------------------------------ fake host (browser-only design mode)

function fakeHost() {
  let listener = () => {};
  const art = (a, b, c) => `linear-gradient(180deg, ${a} 0%, ${b} 55%, ${c} 100%)`;
  const s = {
    type: 'state',
    engine: { running: true, error: null, encoder: 'obs_nvenc_h264_tex', modules: ['win-capture', 'win-wasapi', 'obs-ffmpeg', 'obs-nvenc'], failed: [], canvas: '1920×1080 @ 60' },
    scenes: [
      { name: 'Starting Soon', active: false, art: art('#6a7fb5', '#c99ab4', '#2f3c5c'), items: [] },
      { name: 'Gameplay', active: true, art: art('#e6b36a', '#5d7a4a', '#24321f'), items: [
        { id: 4, name: 'Overlay', kind: 'overlay', visible: true, locked: false },
        { id: 3, name: 'Alerts', kind: 'alerts', visible: true, locked: false },
        { id: 2, name: 'Game Capture', kind: 'game', visible: true, locked: false },
        { id: 1, name: 'Background', kind: 'image', visible: true, locked: false },
      ] },
      { name: 'Just Chatting', active: false, art: art('#5a3a24', '#c0703a', '#2a1a12'), items: [] },
      { name: 'Be Right Back', active: false, art: art('#9fb2c8', '#c9b3b6', '#55657a'), items: [] },
      { name: 'Ending', active: false, art: art('#b44a5a', '#e7905e', '#3a2a4a'), items: [] },
    ],
    audio: [
      { id: 'mic', name: 'Mic / Aux', kind: 'mic', db: -6.4, muted: false },
      { id: 'game', name: 'Game Audio', kind: 'game', db: -12.8, muted: false },
      { id: 'music', name: 'Music', kind: 'music', db: -24, muted: false },
    ],
    chat: [
      { time: '19:20', who: 'PineRider', text: 'This road trip looks amazing!' },
      { time: '19:21', who: 'fjordfox', text: 'That station wagon is such a vibe 🚗' },
      { time: '19:22', who: 'WaveWolf', text: 'Love the lighting in this forest.' },
      { time: '19:23', who: 'RetroDrive84', text: 'Is that a Polski Fiat? Looks great!' },
      { time: '19:25', who: 'mazurvibes', text: 'Those little villages look so real.' },
      { time: '19:26', who: 'fjordfox', text: 'How is the car handling?' },
    ],
    streaming: true, recording: false, liveForMs: (1 * 3600 + 24 * 60 + 8) * 1000,
    settings: { server: 'rtmps://a.rtmps.youtube.com:443/live2', hasKey: true, recordFolder: 'C:\\Users\\You\\Videos\\OAO', bitrate: 6000, fps: 60, obsPath: null },
    ui: JSON.parse(localStorage.getItem('oao.ui') || 'null'),
  };
  const emit = (m) => setTimeout(() => listener(structuredClone(m)), 20);
  const t0 = performance.now();
  setInterval(() => {
    const t = (performance.now() - t0) / 1000;
    emit({ type: 'meters', levels: s.audio.map((a, i) => {
      if (a.muted) return { id: a.id, l: -100, r: -100 };
      const base = a.db - 8 + Math.sin(t * (2 + i)) * 6 + Math.random() * 5;
      return { id: a.id, l: base, r: base - Math.random() * 3 };
    }) });
  }, 66);
  setInterval(() => emit({ type: 'stats', stats: { health: s.streaming ? 'excellent' : 'offline', kbps: s.streaming ? 5900 + Math.random() * 200 : 0, dropped: 0, cpu: 3.5 + Math.random() * 1.5, fps: 60 } }), 1000);
  console.info('OAO: no host found, running against the fake host (design mode).');
  return {
    fake: true,
    on: (fn) => { listener = fn; },
    send: (m) => {
      const ch = (id) => s.audio.find((a) => a.id === id);
      const item = (id) => s.scenes.find((x) => x.active).items.find((i) => i.id === id);
      switch (m.type) {
        case 'ready': emit(s); break;
        case 'goLive': s.streaming = true; s.liveForMs = 0; emit(s); break;
        case 'stopStream': s.streaming = false; emit(s); break;
        case 'startRecording': s.recording = true; emit(s); break;
        case 'stopRecording': s.recording = false; emit(s); emit({ type: 'toast', kind: 'ok', text: 'Saved OAO 2026-12-14 10-00-00.mkv', action: 'openRecordFolder' }); break;
        case 'overAndOut': s.streaming = false; s.recording = false; emit(s); break;
        case 'setVolume': ch(m.id).db = m.db; break;
        case 'setMuted': ch(m.id).muted = m.muted; emit(s); break;
        case 'setItemVisible': item(m.id).visible = m.visible; emit(s); break;
        case 'setItemLocked': item(m.id).locked = m.locked; emit(s); break;
        case 'chatSend': s.chat.push({ time: new Date().toTimeString().slice(0, 5), who: 'You', text: m.text }); emit(s); break;
        case 'saveSettings': if (m.settings.streamKey) s.settings.hasKey = true; if (m.settings.clearKey) s.settings.hasKey = false; emit(s); emit({ type: 'toast', kind: 'ok', text: 'Saved.' }); break;
        case 'saveUi': localStorage.setItem('oao.ui', JSON.stringify(m.ui)); break;
      }
    },
  };
}
