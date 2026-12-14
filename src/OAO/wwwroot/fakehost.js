// Fake host for design mode: when index.html is opened in a normal browser (no WebView2 host), app.js talks to this
// instead. It imitates the C# host closely enough to work on the UI: scenes, sources, property forms, mixer, stats.
// Nothing here is used inside the real app.
'use strict';

function fakeHost() {
  let listener = () => {};
  let nextId = 100;
  const uuid = () => 'fake-' + (nextId++).toString(16) + '-' + Math.random().toString(16).slice(2, 8);
  const art = (a, b, c) => `linear-gradient(180deg, ${a} 0%, ${b} 55%, ${c} 100%)`;

  // ---- property schemas for a few source types (shaped like SourceProperties.cs output)
  const P = {
    monitor_capture: () => [
      { name: 'method', label: 'Capture Method', type: 'list', mode: 'list', format: 'int', items: [{ label: 'Automatic', value: 0 }, { label: 'DXGI Desktop Duplication', value: 1 }, { label: 'Windows 10 (1903 and up)', value: 2 }] },
      { name: 'monitor_id', label: 'Display', type: 'list', mode: 'list', format: 'string', items: [{ label: 'DELL U2720Q: 3840x2160 @ 0,0 (Primary Monitor)', value: '\\\\?\\DISPLAY1' }, { label: 'LG 24MK430: 1920x1080 @ 3840,0', value: '\\\\?\\DISPLAY2' }] },
      { name: 'capture_cursor', label: 'Capture Cursor', type: 'bool' },
      { name: 'force_sdr', label: 'Force SDR', type: 'bool' },
    ],
    image_source: () => [
      { name: 'file', label: 'Image File', type: 'path', mode: 'file', filter: 'All Image Files (*.bmp *.tga *.png *.jpeg *.jpg *.gif *.psd *.webp);;All Files (*.*)' },
      { name: 'unload', label: 'Unload image when not showing', type: 'bool' },
      { name: 'linear_alpha', label: 'Apply alpha in linear space', type: 'bool' },
    ],
    color_source_v3: () => [
      { name: 'color', label: 'Color', type: 'color-alpha' },
      { name: 'width', label: 'Width', type: 'int', min: 1, max: 16384, step: 1, suffix: 'px' },
      { name: 'height', label: 'Height', type: 'int', min: 1, max: 16384, step: 1, suffix: 'px' },
    ],
    text_gdiplus_v3: (s) => [
      { name: 'font', label: 'Font', type: 'font' },
      { name: 'read_from_file', label: 'Read from file', type: 'bool' },
      { name: 'text', label: 'Text', type: 'text', mode: 'multiline', visible: !s.read_from_file },
      { name: 'file', label: 'Text File', type: 'path', mode: 'file', filter: 'Text Files (*.txt);;All Files (*.*)', visible: !!s.read_from_file },
      { name: 'color', label: 'Color', type: 'color' },
      { name: 'opacity', label: 'Opacity', type: 'int', min: 0, max: 100, step: 1, slider: true, suffix: '%' },
      { name: 'align', label: 'Alignment', type: 'list', mode: 'list', format: 'string', items: [{ label: 'Left', value: 'left' }, { label: 'Center', value: 'center' }, { label: 'Right', value: 'right' }] },
      { name: 'outline', label: 'Outline', type: 'bool' },
      { name: 'outline_size', label: 'Outline Size', type: 'int', min: 1, max: 20, step: 1, visible: !!s.outline },
      { name: 'outline_color', label: 'Outline Color', type: 'color', visible: !!s.outline },
    ],
    browser_source: (s) => [
      { name: 'is_local_file', label: 'Local file', type: 'bool' },
      { name: 'url', label: 'URL', type: 'text', mode: 'line', visible: !s.is_local_file },
      { name: 'local_file', label: 'Local file', type: 'path', mode: 'file', filter: 'HTML Files (*.html *.htm);;All Files (*.*)', visible: !!s.is_local_file },
      { name: 'width', label: 'Width', type: 'int', min: 1, max: 8192, step: 1 },
      { name: 'height', label: 'Height', type: 'int', min: 1, max: 8192, step: 1 },
      { name: 'fps_custom', label: 'Use custom frame rate', type: 'bool' },
      { name: 'css', label: 'Custom CSS', type: 'text', mode: 'multiline' },
      { name: 'shutdown', label: 'Shutdown source when not visible', type: 'bool' },
      { name: 'restart_when_active', label: 'Refresh browser when scene becomes active', type: 'bool' },
      { name: 'refreshnocache', label: 'Refresh cache of current page', type: 'button' },
    ],
  };
  const DEFAULTS = {
    monitor_capture: { method: 0, monitor_id: '\\\\?\\DISPLAY1', capture_cursor: true, force_sdr: false },
    image_source: { file: '', unload: false, linear_alpha: false },
    color_source_v3: { color: 0xffd1d1d1, width: 1920, height: 1080 },
    text_gdiplus_v3: { font: { face: 'Arial', size: 72, style: 'Regular', flags: 0 }, text: 'Thanks for watching!', read_from_file: false, color: 0xffffffff, opacity: 100, align: 'left', outline: false, outline_size: 2, outline_color: 0xff000000 },
    browser_source: { is_local_file: false, url: 'https://obsproject.com/browser-source', width: 800, height: 600, fps_custom: false, css: 'body { background-color: rgba(0, 0, 0, 0); margin: 0px auto; overflow: hidden; }', shutdown: false, restart_when_active: false },
  };
  const TYPES = [
    { id: 'monitor_capture', name: 'Display Capture', kind: 'display' },
    { id: 'window_capture', name: 'Window Capture', kind: 'window' },
    { id: 'game_capture', name: 'Game Capture', kind: 'game' },
    { id: 'dshow_input', name: 'Video Capture Device', kind: 'camera' },
    { id: 'image_source', name: 'Image', kind: 'image' },
    { id: 'slideshow_v2', name: 'Image Slide Show', kind: 'slideshow' },
    { id: 'color_source_v3', name: 'Color Source', kind: 'color' },
    { id: 'text_gdiplus_v3', name: 'Text (GDI+)', kind: 'text' },
    { id: 'browser_source', name: 'Browser', kind: 'browser' },
    { id: 'ffmpeg_source', name: 'Media Source', kind: 'media' },
  ];
  const typeOf = (id) => TYPES.find((t) => t.id === id) || { id, name: id, kind: 'other' };

  const sources = new Map(); // uuid → { uuid, name, type, settings }
  const mkSource = (type, name, settings = {}) => { const u = uuid(); sources.set(u, { uuid: u, name, type, settings: { ...(DEFAULTS[type] || {}), ...settings } }); return u; };
  const tr = (x, y, w, h, bounds = 'none', sw = w, sh = h) => ({ x, y, width: w, height: h, rotation: 0, bounds, sourceWidth: sw, sourceHeight: sh });
  const mkItem = (type, name, transform, settings) => ({ id: nextId++, sourceUuid: mkSource(type, name, settings), visible: true, locked: false, transform });

  const scenes = [
    { uuid: uuid(), name: 'Starting Soon', art: art('#6a7fb5', '#c99ab4', '#2f3c5c'), items: [mkItem('text_gdiplus_v3', 'Starting soon text', tr(560, 480, 800, 120), { text: 'Starting soon…' }), mkItem('image_source', 'Mountains', tr(0, 0, 1920, 1080))] },
    { uuid: uuid(), name: 'Gameplay', art: art('#e6b36a', '#5d7a4a', '#24321f'), items: [
      mkItem('browser_source', 'Overlay', tr(0, 0, 1920, 1080)),
      mkItem('browser_source', 'Alerts', tr(660, 40, 600, 200, 'none', 600, 200), { url: 'https://example.com/alerts', width: 600, height: 200 }),
      mkItem('game_capture', 'Game Capture', tr(0, 0, 1920, 1080, 'fit')),
      mkItem('color_source_v3', 'Background', tr(0, 0, 1920, 1080)),
    ] },
    { uuid: uuid(), name: 'Just Chatting', art: art('#5a3a24', '#c0703a', '#2a1a12'), items: [mkItem('dshow_input', 'Webcam', tr(0, 0, 1920, 1080, 'fit', 1280, 720))] },
    { uuid: uuid(), name: 'Be Right Back', art: art('#9fb2c8', '#c9b3b6', '#55657a'), items: [] },
    { uuid: uuid(), name: 'Ending', art: art('#b44a5a', '#e7905e', '#3a2a4a'), items: [] },
  ];
  let current = scenes[1].uuid;

  const s = {
    type: 'state',
    engine: { running: true, error: null, encoder: 'obs_nvenc_h264_tex', modules: ['win-capture', 'win-wasapi', 'obs-ffmpeg', 'obs-nvenc', 'obs-browser'], failed: [], canvas: '1920×1080 @ 60' },
    audio: [
      { id: 'mic', name: 'Mic / Aux', kind: 'mic', db: -6.4, muted: false },
      { id: 'desktop', name: 'Desktop Audio', kind: 'desktop', db: -12.8, muted: false },
    ],
    chat: [
      { time: '19:20', who: 'PineRider', text: 'This road trip looks amazing!' },
      { time: '19:21', who: 'fjordfox', text: 'That station wagon is such a vibe 🚗' },
      { time: '19:22', who: 'WaveWolf', text: 'Love the lighting in this forest.' },
      { time: '19:23', who: 'RetroDrive84', text: 'Is that a Polski Fiat? Looks great!' },
      { time: '19:25', who: 'mazurvibes', text: 'Those little villages look so real.' },
    ],
    streaming: true, recording: false, liveForMs: (1 * 3600 + 24 * 60 + 8) * 1000,
    transitionMs: 300,
    sourceTypes: TYPES,
    settings: { server: 'rtmps://a.rtmps.youtube.com:443/live2', hasKey: true, recordFolder: 'C:\\Users\\You\\Videos\\OAO', bitrate: 6000, fps: 60, obsPath: null },
    ui: JSON.parse(localStorage.getItem('oao.ui') || 'null'),
  };

  const snapshot = () => {
    s.scenes = scenes.map((sc) => ({
      uuid: sc.uuid, name: sc.name, active: sc.uuid === current, art: sc.art,
      items: sc.items.map((it) => { const src = sources.get(it.sourceUuid); return { id: it.id, name: src.name, sourceUuid: src.uuid, kind: typeOf(src.type).kind, visible: it.visible, locked: it.locked, transform: it.transform }; }),
    }));
    return s;
  };
  const emit = (m) => setTimeout(() => listener(structuredClone(m)), 20);
  const emitState = () => { emit(snapshot()); setTimeout(drawPreview, 30); };

  // ---- a stand-in for the native preview editor (M2b): boxes on the placeholder, click to select, drag to move.
  // The real one is drawn by libobs and handles resize/crop/snapping; this only exercises the UI plumbing.
  let sel = null; // item id selected in the "preview"
  function drawPreview() {
    const ph = document.getElementById('previewPlaceholder');
    if (!ph) return;
    const sc = sceneBy(current);
    const r = ph.getBoundingClientRect();
    const k = Math.min(r.width / 1920, r.height / 1080), ox = (r.width - 1920 * k) / 2, oy = (r.height - 1080 * k) / 2;
    ph.querySelectorAll('.fake-box').forEach((b) => b.remove());
    for (const it of [...sc.items].reverse()) {
      if (!it.visible) continue;
      const t = it.transform, b = document.createElement('div');
      b.className = 'fake-box' + (it.id === sel ? ' sel' : '') + (it.locked ? ' locked' : '');
      Object.assign(b.style, { left: ox + t.x * k + 'px', top: oy + t.y * k + 'px', width: t.width * k + 'px', height: t.height * k + 'px', transform: `rotate(${t.rotation}deg)` });
      b.onmousedown = (e) => {
        if (it.locked) return;
        e.stopPropagation();
        if (sel !== it.id) { sel = it.id; emit({ type: 'previewSelect', scene: current, id: it.id }); drawPreview(); }
        const sx = e.clientX, sy = e.clientY, x0 = t.x, y0 = t.y;
        const move = (ev) => { t.x = Math.round(x0 + (ev.clientX - sx) / k); t.y = Math.round(y0 + (ev.clientY - sy) / k); drawPreview(); };
        const up = () => { removeEventListener('mousemove', move); removeEventListener('mouseup', up); emitState(); };
        addEventListener('mousemove', move); addEventListener('mouseup', up);
      };
      b.ondblclick = () => emit({ type: 'previewOpen', scene: current, id: it.id });
      ph.append(b);
    }
    ph.onmousedown = () => { if (sel != null) { sel = null; emit({ type: 'previewSelect', scene: current, id: null }); drawPreview(); } };
  }
  addEventListener('resize', () => setTimeout(drawPreview, 50));
  const form = (srcUuid, scene, itemId, refresh = false) => {
    const src = sources.get(srcUuid);
    const props = (P[src.type] || (() => []))(src.settings).map((p) => ({ enabled: true, visible: true, ...p }));
    emit({ type: 'sourceForm', form: { uuid: src.uuid, name: src.name, type: typeOf(src.type).name, kind: typeOf(src.type).kind, props, settings: src.settings, scene, itemId, refresh } });
  };
  const sceneBy = (u) => scenes.find((x) => x.uuid === u);
  const itemBy = (sc, id) => sceneBy(sc)?.items.find((i) => i.id === id);
  const nameTaken = (n) => scenes.some((x) => x.name === n) || [...sources.values()].some((x) => x.name === n);
  const unique = (n) => { if (!nameTaken(n)) return n; for (let i = 2; ; i++) if (!nameTaken(`${n} ${i}`)) return `${n} ${i}`; };
  const toast = (text, kind = 'error') => emit({ type: 'toast', kind, text });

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
      switch (m.type) {
        case 'ready': emitState(); break;
        case 'goLive': s.streaming = true; s.liveForMs = 0; emitState(); break;
        case 'stopStream': s.streaming = false; emitState(); break;
        case 'startRecording': s.recording = true; emitState(); break;
        case 'stopRecording': s.recording = false; emitState(); emit({ type: 'toast', kind: 'ok', text: 'Saved OAO 2026-12-14 10-00-00.mkv', action: 'openRecordFolder' }); break;
        case 'overAndOut': s.streaming = false; s.recording = false; emitState(); break;
        case 'setVolume': ch(m.id).db = m.db; break;
        case 'setMuted': ch(m.id).muted = m.muted; emitState(); break;

        case 'switchScene': current = m.uuid; sel = null; emitState(); break;
        case 'selectItem': sel = m.scene === current ? m.id : null; drawPreview(); break;
        case 'addScene': scenes.push({ uuid: uuid(), name: unique(m.name), items: [] }); emitState(); break;
        case 'duplicateScene': { const sc = sceneBy(m.uuid); scenes.splice(scenes.indexOf(sc) + 1, 0, { ...structuredClone(sc), uuid: uuid(), name: unique(sc.name) }); emitState(); break; }
        case 'removeScene': {
          if (scenes.length === 1) { toast('Scene: That\'s the only scene; OAO needs at least one.'); break; }
          const i = scenes.findIndex((x) => x.uuid === m.uuid); scenes.splice(i, 1);
          if (current === m.uuid) current = scenes[Math.min(i, scenes.length - 1)].uuid;
          emitState(); break;
        }
        case 'moveScene': { const i = scenes.findIndex((x) => x.uuid === m.uuid); const [sc] = scenes.splice(i, 1); scenes.splice(m.index, 0, sc); emitState(); break; }
        case 'rename': {
          const sc = sceneBy(m.uuid), src = sources.get(m.uuid), obj = sc || src;
          if (obj && obj.name !== m.name) { if (nameTaken(m.name)) toast(`Rename: "${m.name}" is already used by another scene or source.`); else obj.name = m.name; }
          emitState(); break;
        }
        case 'addSource': {
          const sc = sceneBy(m.scene);
          const t = typeOf(m.sourceType);
          const fits = ['display', 'window', 'game', 'camera', 'media'].includes(t.kind);
          const it = { id: nextId++, sourceUuid: mkSource(m.sourceType, unique(m.name)), visible: true, locked: false, transform: fits ? tr(0, 0, 1920, 1080, 'fit') : tr(0, 0, 800, 600) };
          sc.items.unshift(it);
          emitState();
          form(it.sourceUuid, m.scene, it.id);
          break;
        }
        case 'removeItem': { const sc = sceneBy(m.scene); sc.items = sc.items.filter((i) => i.id !== m.id); emitState(); break; }
        case 'setItemVisible': itemBy(m.scene, m.id).visible = m.visible; emitState(); break;
        case 'setItemLocked': itemBy(m.scene, m.id).locked = m.locked; emitState(); break;
        case 'moveItem': { const sc = sceneBy(m.scene); const i = sc.items.findIndex((x) => x.id === m.id); const [it] = sc.items.splice(i, 1); sc.items.splice(m.index, 0, it); emitState(); break; }
        case 'setTransform': { const it = itemBy(m.scene, m.id); Object.assign(it.transform, { x: m.x, y: m.y, width: m.w, height: m.h, rotation: m.rot }); emitState(); break; }
        case 'quickTransform': {
          const it = itemBy(m.scene, m.id); const t = it.transform;
          if (m.action === 'fit' || m.action === 'cover' || m.action === 'stretch') Object.assign(t, { x: 0, y: 0, width: 1920, height: 1080, bounds: m.action });
          if (m.action === 'reset') Object.assign(t, { x: 0, y: 0, width: t.sourceWidth, height: t.sourceHeight, rotation: 0, bounds: 'none' });
          if (m.action === 'center') Object.assign(t, { x: (1920 - t.width) / 2, y: (1080 - t.height) / 2 });
          emitState(); break;
        }
        case 'setTransition': s.transitionMs = m.ms; emitState(); break;
        case 'openSourceForm': form(m.uuid, m.scene, m.id); break;
        case 'updateSource': Object.assign(sources.get(m.uuid).settings, m.patch); form(m.uuid, m.scene, m.id, true); emitState(); break;
        case 'pressButton': toast('Pressed "' + m.name + '" (design mode does nothing).', ''); form(m.uuid, m.scene, m.id, true); break;
        case 'browsePath': emit({ type: 'pathPicked', uuid: m.uuid, prop: m.prop, path: 'C:\\Users\\You\\Pictures\\overlay.png' }); break;
        case 'chatSend': s.chat.push({ time: new Date().toTimeString().slice(0, 5), who: 'You', text: m.text }); emitState(); break;
        case 'saveSettings': if (m.settings.streamKey) s.settings.hasKey = true; if (m.settings.clearKey) s.settings.hasKey = false; emitState(); toast('Saved.', 'ok'); break;
        case 'saveUi': localStorage.setItem('oao.ui', JSON.stringify(m.ui)); break;
      }
    },
  };
}
