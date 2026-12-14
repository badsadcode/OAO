// Scene builder UI: Scenes dock, Sources dock, "Add source" dialog and the Properties panel.
// The Properties form is generated from what libobs says a source can be configured with (see SourceProperties.cs),
// so every source type, including third-party plugins, gets a form without OAO knowing about it in advance.
'use strict';

const SOURCE_ICONS = {
  display: 'monitor', window: 'window', game: 'gamepad', camera: 'camera', image: 'image', slideshow: 'image',
  color: 'palette', text: 'text', browser: 'globe', media: 'film', overlay: 'layers', alerts: 'bell', other: 'layers',
};

let selected = null; // { scene, id } of the selected source in the Sources dock

const currentScene = () => (state && state.scenes || []).find((s) => s.active) || (state && state.scenes || [])[0];

function sceneTile(name) {
  let h = 0; for (const ch of name) h = (h * 31 + ch.charCodeAt(0)) >>> 0;
  const hue = h % 360;
  return `linear-gradient(135deg, hsl(${hue} 35% 32%), hsl(${(hue + 40) % 360} 40% 18%))`;
}

// ------------------------------------------------------------------ Scenes dock

function renderScenes() {
  const list = $('sceneList');
  const scenes = (state && state.scenes) || [];
  const running = !!(state && state.engine.running);
  for (const b of document.querySelectorAll('[data-dock=scenes] .actions button')) b.disabled = !running;
  if (!scenes.length) {
    list.replaceChildren(el('div', 'empty', running ? 'No scenes yet. Press + to add one.' : 'Scenes appear when the engine is running.'));
  } else {
    list.replaceChildren(...scenes.map((s, index) => {
      const row = el('div', 'row-item' + (s.active ? ' active' : ''));
      row.draggable = true;
      const th = el('div', 'thumb');
      th.style.background = s.art || sceneTile(s.name);
      if (!s.art) th.append(el('span', 'tile-letter', s.name.slice(0, 2).toUpperCase()));
      const name = el('span', 'scene-name', s.name);
      row.append(th, name);
      row.onclick = () => { if (!s.active) host.send({ type: 'switchScene', uuid: s.uuid }); };
      name.ondblclick = (e) => { e.stopPropagation(); inlineRename(name, s.name, (n) => host.send({ type: 'rename', uuid: s.uuid, name: n })); };
      row.title = 'Click to go to this scene · double-click the name to rename · drag to reorder';
      listDrag(row, 'scene', s.uuid, index, (uuid, to) => host.send({ type: 'moveScene', uuid, index: to }));
      return row;
    }));
  }
  const t = $('transitionSel');
  if (state && document.activeElement !== t) t.value = String(state.transitionMs ?? 300);
  renderSources();
}

$('btnAddScene').onclick = () => {
  const n = ((state && state.scenes) || []).length + 1;
  host.send({ type: 'addScene', name: `Scene ${n}` });
};
$('btnDupScene').onclick = () => { const s = currentScene(); if (s) host.send({ type: 'duplicateScene', uuid: s.uuid }); };
$('btnDelScene').onclick = () => {
  const s = currentScene();
  if (s && confirm(`Delete the scene "${s.name}"? Its sources go too, unless another scene uses them.`)) host.send({ type: 'removeScene', uuid: s.uuid });
};
$('transitionSel').onchange = (e) => host.send({ type: 'setTransition', ms: Number(e.target.value) });

// ------------------------------------------------------------------ Sources dock

function renderSources() {
  const src = $('sourceList');
  const scene = currentScene();
  const running = !!(state && state.engine.running);
  $('btnAddSource').disabled = !running || !scene;
  const items = scene ? scene.items || [] : [];
  if (selected && (!scene || selected.scene !== scene.uuid || !items.some((i) => i.id === selected.id))) selected = null;
  $('btnSourceProps').disabled = !selected;
  $('btnDelSource').disabled = !selected;
  syncSelection();
  if (!scene) { src.replaceChildren(el('div', 'empty', 'Sources appear when the engine is running.')); return; }
  if (!items.length) { src.replaceChildren(el('div', 'empty', 'This scene is empty. Press + to add your screen, a game, a webcam, an image, text or a web overlay.')); return; }
  src.replaceChildren(...items.map((it, index) => {
    const isSel = selected && selected.id === it.id;
    const row = el('div', 'row-item source-row' + (it.visible ? '' : ' off') + (isSel ? ' selected' : ''));
    row.draggable = true;
    const eye = el('button', 'icon-btn' + (it.visible ? ' on' : ''));
    eye.title = it.visible ? 'Hide' : 'Show';
    eye.append(icon(it.visible ? 'eye' : 'eyeOff'));
    eye.onclick = (e) => { e.stopPropagation(); host.send({ type: 'setItemVisible', scene: scene.uuid, id: it.id, visible: !it.visible }); };
    const lock = el('button', 'icon-btn' + (it.locked ? ' on' : ''));
    lock.title = it.locked ? 'Unlock' : 'Lock';
    lock.append(icon(it.locked ? 'lock' : 'unlock'));
    lock.onclick = (e) => { e.stopPropagation(); host.send({ type: 'setItemLocked', scene: scene.uuid, id: it.id, locked: !it.locked }); };
    row.append(icon(SOURCE_ICONS[it.kind] || 'layers'), el('span', 'name', it.name), eye, lock);
    row.onclick = () => { selected = { scene: scene.uuid, id: it.id }; renderSources(); };
    row.ondblclick = () => openProperties(scene.uuid, it);
    row.title = 'Double-click for properties · drag to change the order (top = in front)';
    listDrag(row, 'item', it.id, index, (id, to) => host.send({ type: 'moveItem', scene: scene.uuid, id, index: to }));
    return row;
  }));
}

// The preview draws the selection (M2b), so the host needs to know it. Sent only when it changes.
let sentSelection = '';
function syncSelection() {
  const key = selected ? `${selected.scene}:${selected.id}` : '';
  if (key === sentSelection) return;
  sentSelection = key;
  host.send({ type: 'selectItem', scene: selected ? selected.scene : null, id: selected ? selected.id : null });
}

// Clicked in the preview: follow it here. If the Properties drawer is open, it switches to the new item.
function onPreviewSelect(m) {
  selected = m.id != null ? { scene: m.scene, id: m.id } : null;
  sentSelection = selected ? `${m.scene}:${m.id}` : '';
  renderSources();
  const it = selectedItem();
  if (it && form && form.itemId !== it.id) openProperties(selected.scene, it);
  const row = document.querySelector('#sourceList .source-row.selected');
  if (row) row.scrollIntoView({ block: 'nearest' });
}

function onPreviewOpen(m) {
  const scene = currentScene();
  const it = scene && (scene.items || []).find((i) => i.id === m.id);
  if (it) openProperties(scene.uuid, it);
}

const selectedItem = () => { const s = currentScene(); return s && selected && (s.items || []).find((i) => i.id === selected.id); };

$('btnSourceProps').onclick = () => { const it = selectedItem(); if (it) openProperties(selected.scene, it); };
$('btnDelSource').onclick = () => {
  const it = selectedItem();
  if (it && confirm(`Remove "${it.name}" from this scene?`)) {
    if (form && form.itemId === it.id) closeProperties();
    host.send({ type: 'removeItem', scene: selected.scene, id: it.id });
  }
};

// Drag-to-reorder inside one list. kind keeps scenes and sources from being dropped into each other.
let listDragging = null;
function listDrag(row, kind, key, index, move) {
  row.addEventListener('dragstart', (e) => { listDragging = { kind, key, index }; e.dataTransfer.effectAllowed = 'move'; row.classList.add('dragging'); });
  row.addEventListener('dragend', () => { listDragging = null; row.classList.remove('dragging'); document.querySelectorAll('.drop-above,.drop-below').forEach((x) => x.classList.remove('drop-above', 'drop-below')); });
  row.addEventListener('dragover', (e) => {
    if (!listDragging || listDragging.kind !== kind) return;
    e.preventDefault();
    e.stopPropagation();
    const below = e.offsetY > row.clientHeight / 2;
    row.classList.toggle('drop-below', below);
    row.classList.toggle('drop-above', !below);
  });
  row.addEventListener('dragleave', () => row.classList.remove('drop-above', 'drop-below'));
  row.addEventListener('drop', (e) => {
    if (!listDragging || listDragging.kind !== kind) return;
    e.preventDefault();
    e.stopPropagation();
    const below = row.classList.contains('drop-below');
    row.classList.remove('drop-above', 'drop-below');
    let to = index + (below ? 1 : 0);
    if (listDragging.index < to) to -= 1;
    if (to !== listDragging.index) move(listDragging.key, to);
  });
}

function inlineRename(span, current, commit) {
  const input = el('input', 'inline-rename');
  input.value = current;
  span.replaceWith(input);
  input.focus();
  input.select();
  let done = false;
  const finish = (ok) => {
    if (done) return;
    done = true;
    input.replaceWith(span);
    const v = input.value.trim();
    if (ok && v && v !== current) commit(v);
  };
  input.onkeydown = (e) => { if (e.key === 'Enter') finish(true); if (e.key === 'Escape') finish(false); e.stopPropagation(); };
  input.onblur = () => finish(true);
  input.onclick = (e) => e.stopPropagation();
}

// ------------------------------------------------------------------ Add source dialog

let addType = null;
$('btnAddSource').onclick = () => {
  const types = (state && state.sourceTypes) || [];
  addType = null;
  $('addName').value = '';
  $('addTypes').replaceChildren(...types.map((t) => {
    const b = el('button', 'type-btn');
    b.type = 'button';
    b.append(icon(SOURCE_ICONS[t.kind] || 'layers'), el('span', null, t.name));
    b.onclick = () => {
      addType = t;
      document.querySelectorAll('.type-btn.selected').forEach((x) => x.classList.remove('selected'));
      b.classList.add('selected');
      $('addName').value = t.name;
      $('addName').focus();
      $('addName').select();
      $('btnAddConfirm').disabled = false;
    };
    b.ondblclick = () => { b.onclick(); $('btnAddConfirm').click(); };
    return b;
  }));
  if (!types.length) $('addTypes').append(el('div', 'empty', 'No source types available. Is the engine running?'));
  $('btnAddConfirm').disabled = true;
  showDialog('dlgAddSource');
};
$('btnAddConfirm').onclick = () => {
  const scene = currentScene();
  if (!addType || !scene) return;
  host.send({ type: 'addSource', scene: scene.uuid, sourceType: addType.id, name: $('addName').value.trim() || addType.name });
};

// ------------------------------------------------------------------ Properties panel

let form = null;      // the form currently shown (as sent by the host)
let formSig = '';     // structure signature: re-render only when it changes, so typing isn't interrupted

function openProperties(sceneUuid, item) {
  selected = { scene: sceneUuid, id: item.id };
  renderSources();
  host.send({ type: 'openSourceForm', uuid: item.sourceUuid, scene: sceneUuid, id: item.id });
}

function closeProperties() {
  $('propsDrawer').hidden = true;
  form = null;
  formSig = '';
  requestAnimationFrame(reportPreview);
}
$('btnPropsClose').onclick = closeProperties;

function onSourceForm(f) {
  if (f.refresh && (!form || form.uuid !== f.uuid)) return; // a late answer for a panel that was closed
  form = f;
  placeDrawer();
  $('propsDrawer').hidden = false;
  if (document.activeElement !== $('propName')) $('propName').value = f.name;
  $('propType').textContent = f.type;
  setIcon($('propIcon'), SOURCE_ICONS[f.kind] || 'layers');
  renderTransform();
  const sig = JSON.stringify(f.props, (k, v) => (k === 'value' ? undefined : v));
  if (sig !== formSig) { formSig = sig; renderForm(); } else syncValues();
  requestAnimationFrame(reportPreview);
}

$('propName').onchange = () => { if (form) host.send({ type: 'rename', uuid: form.uuid, name: $('propName').value }); };
$('propName').onkeydown = (e) => { if (e.key === 'Enter') e.target.blur(); };

/** The drawer sits over the right column (or the left one), so the preview usually stays visible. */
function placeDrawer() {
  const d = $('propsDrawer');
  const col = [...document.querySelectorAll('.column[data-col=right], .column[data-col=left]')].find((c) => !c.hidden && c.offsetWidth > 0);
  const ws = $('workspace').getBoundingClientRect();
  const r = col ? col.getBoundingClientRect() : { left: ws.right - 400, width: 400 };
  const width = Math.max(r.width, 380);
  const left = col && col.dataset.col === 'left' ? r.left : Math.min(r.left, ws.right - width);
  Object.assign(d.style, { left: left + 'px', top: ws.top + 'px', width: width + 'px', height: ws.height + 'px' });
}
window.addEventListener('resize', () => { if (form) placeDrawer(); });

// ---- transform (position/size of the item in its scene)

function renderTransform() {
  const scene = (state.scenes || []).find((s) => s.uuid === form.scene);
  const it = scene && (scene.items || []).find((i) => i.id === form.itemId);
  $('propTransform').hidden = !it;
  if (!it) return;
  const t = it.transform;
  for (const [id, v] of [['trX', t.x], ['trY', t.y], ['trW', t.width], ['trH', t.height], ['trRot', t.rotation]])
    if (document.activeElement !== $(id)) $(id).value = Math.round(v * 10) / 10;
  $('trInfo').textContent = t.sourceWidth ? `Source: ${t.sourceWidth} × ${t.sourceHeight}` + (t.bounds !== 'none' ? ` · ${t.bounds}` : '') : 'Source size unknown yet';
}

for (const id of ['trX', 'trY', 'trW', 'trH', 'trRot']) {
  $(id).onchange = () => {
    if (!form) return;
    host.send({ type: 'setTransform', scene: form.scene, id: form.itemId,
      x: Number($('trX').value), y: Number($('trY').value), w: Number($('trW').value), h: Number($('trH').value), rot: Number($('trRot').value) });
  };
}
for (const b of document.querySelectorAll('[data-quick]')) {
  b.onclick = () => { if (form) host.send({ type: 'quickTransform', scene: form.scene, id: form.itemId, action: b.dataset.quick }); };
}

// ---- the generic settings form

const fields = new Map(); // property name → { prop, get(): value, set(value) }

function renderForm() {
  fields.clear();
  const box = $('propForm');
  box.replaceChildren(...form.props.map(buildField).filter(Boolean));
  if (!box.childElementCount) box.append(el('div', 'empty', 'This source has no settings.'));
  syncValues(true);
}

function syncValues(force = false) {
  for (const [name, f] of fields) {
    if (!force && f.owns(document.activeElement)) continue; // don't fight the user while they type
    f.set(form.settings[name]);
  }
}

let sendTimer = 0;
function change(name, value, immediate) {
  if (!form) return;
  form.settings[name] = value;
  clearTimeout(sendTimer);
  const send = () => host.send({ type: 'updateSource', uuid: form.uuid, scene: form.scene, id: form.itemId, patch: { [name]: value }, changed: name });
  if (immediate) send(); else sendTimer = setTimeout(send, 300);
}

// OBS colours are 0xAABBGGRR integers.
const intToHex = (v) => { v = Number(v) >>> 0; const r = v & 255, g = (v >> 8) & 255, b = (v >> 16) & 255; return '#' + [r, g, b].map((x) => x.toString(16).padStart(2, '0')).join(''); };
const alphaOf = (v) => ((Number(v) >>> 0) >>> 24);
const hexToInt = (hex, alpha = 255) => { const n = parseInt(hex.slice(1), 16); const r = n >> 16, g = (n >> 8) & 255, b = n & 255; return ((alpha << 24) | (b << 16) | (g << 8) | r) >>> 0; };

function buildField(p) {
  if (!p.visible) return null;
  const wrap = el('div', 'field field-' + p.type);
  const label = el('label', 'flabel', p.label || p.name);
  if (p.help) label.title = p.help;
  const reg = (controls, get, set) => fields.set(p.name, { prop: p, get, set, owns: (a) => controls.includes(a) });

  switch (p.type) {
    case 'bool': {
      const c = el('input'); c.type = 'checkbox';
      c.onchange = () => change(p.name, c.checked, true);
      const l = el('label', 'chk'); l.append(c, ' ' + (p.label || p.name));
      if (p.help) l.title = p.help;
      wrap.append(l);
      reg([c], () => c.checked, (v) => { c.checked = !!v; });
      break;
    }
    case 'int': case 'float': {
      const n = el('input'); n.type = 'number';
      n.min = p.min; n.max = p.max; n.step = p.step || (p.type === 'int' ? 1 : 0.01);
      const controls = [n];
      const row = el('div', 'frow');
      if (p.slider) {
        const r = el('input'); r.type = 'range'; r.min = p.min; r.max = p.max; r.step = n.step;
        r.oninput = () => { n.value = r.value; change(p.name, Number(r.value)); };
        row.append(r);
        controls.push(r);
        n.oninput = () => { r.value = n.value; };
      }
      n.onchange = () => change(p.name, p.type === 'int' ? Math.round(Number(n.value)) : Number(n.value), true);
      row.append(n);
      if (p.suffix) row.append(el('span', 'muted', p.suffix));
      wrap.append(label, row);
      reg(controls, () => Number(n.value), (v) => { n.value = v ?? ''; if (controls[1]) controls[1].value = v ?? 0; });
      break;
    }
    case 'text': {
      if (p.mode === 'info') { wrap.append(el('p', 'info', form.settings[p.name] || p.label)); return wrap; }
      const t = p.mode === 'multiline' ? el('textarea') : el('input');
      if (p.mode === 'password') t.type = 'password';
      if (p.mode === 'multiline') t.rows = 4;
      t.spellcheck = false;
      t.oninput = () => change(p.name, t.value);
      t.onchange = () => change(p.name, t.value, true);
      wrap.append(label, t);
      reg([t], () => t.value, (v) => { t.value = v ?? ''; });
      break;
    }
    case 'path': {
      const t = el('input'); t.spellcheck = false;
      t.onchange = () => change(p.name, t.value, true);
      const b = el('button', 'ghost', 'Browse…'); b.type = 'button';
      b.onclick = () => host.send({ type: 'browsePath', uuid: form.uuid, prop: p.name, mode: p.mode, filter: p.filter, current: t.value });
      const row = el('div', 'frow'); row.append(t, b);
      wrap.append(label, row);
      reg([t], () => t.value, (v) => { t.value = v ?? ''; });
      break;
    }
    case 'list': {
      const parse = (s) => (p.format === 'int' || p.format === 'float' ? Number(s) : p.format === 'bool' ? s === 'true' : s);
      if (p.mode === 'editable') {
        const t = el('input'); const dl = el('datalist'); dl.id = 'dl-' + p.name;
        t.setAttribute('list', dl.id);
        for (const it of p.items) { const o = el('option'); o.value = String(it.value); o.label = it.label; dl.append(o); }
        t.onchange = () => change(p.name, parse(t.value), true);
        wrap.append(label, t, dl);
        reg([t], () => parse(t.value), (v) => { t.value = v ?? ''; });
      } else {
        const sel = el('select');
        for (const it of p.items) { const o = el('option', null, it.label || String(it.value)); o.value = String(it.value); o.disabled = it.disabled; sel.append(o); }
        sel.onchange = () => change(p.name, parse(sel.value), true);
        wrap.append(label, sel);
        reg([sel], () => parse(sel.value), (v) => {
          const s = String(v ?? '');
          if (![...sel.options].some((o) => o.value === s) && s) { const o = el('option', null, s); o.value = s; sel.prepend(o); }
          sel.value = s;
        });
      }
      break;
    }
    case 'color': case 'color-alpha': {
      const c = el('input'); c.type = 'color';
      const row = el('div', 'frow'); row.append(c);
      const controls = [c];
      let a = null;
      if (p.type === 'color-alpha') {
        a = el('input'); a.type = 'range'; a.min = 0; a.max = 255; a.title = 'Opacity';
        row.append(el('span', 'muted', 'opacity'), a);
        controls.push(a);
      }
      const send = () => change(p.name, hexToInt(c.value, a ? Number(a.value) : 255), true);
      c.oninput = send; if (a) a.onchange = send;
      wrap.append(label, row);
      reg(controls, null, (v) => { c.value = intToHex(v ?? 0xffffffff); if (a) a.value = alphaOf(v ?? 0xffffffff); });
      break;
    }
    case 'font': {
      const face = el('input'); face.placeholder = 'Font name';
      const size = el('input'); size.type = 'number'; size.min = 4; size.max = 512; size.className = 'small-num';
      const bold = el('input'); bold.type = 'checkbox';
      const italic = el('input'); italic.type = 'checkbox';
      const send = () => {
        const cur = form.settings[p.name] || {};
        const flags = (cur.flags || 0) & ~3 | (bold.checked ? 1 : 0) | (italic.checked ? 2 : 0);
        change(p.name, { ...cur, face: face.value, size: Number(size.value), flags, style: [bold.checked && 'Bold', italic.checked && 'Italic'].filter(Boolean).join(' ') || 'Regular' }, true);
      };
      for (const x of [face, size, bold, italic]) x.onchange = send;
      const lb = el('label', 'chk'); lb.append(bold, ' Bold');
      const li = el('label', 'chk'); li.append(italic, ' Italic');
      const row = el('div', 'frow'); row.append(face, size, lb, li);
      wrap.append(label, row);
      reg([face, size, bold, italic], null, (v) => { v = v || {}; face.value = v.face || ''; size.value = v.size || 48; bold.checked = !!(v.flags & 1); italic.checked = !!(v.flags & 2); });
      break;
    }
    case 'button': {
      const b = el('button', 'ghost', p.label || p.name); b.type = 'button';
      b.disabled = !p.enabled;
      b.onclick = () => host.send({ type: 'pressButton', uuid: form.uuid, scene: form.scene, id: form.itemId, name: p.name });
      wrap.append(b);
      return wrap;
    }
    case 'group': {
      const fs = el('fieldset', 'group');
      fs.append(el('legend', null, p.label || p.name), ...(p.props || []).map(buildField).filter(Boolean));
      return fs;
    }
    default:
      wrap.append(label, el('p', 'muted small', 'OAO can’t edit this kind of setting yet.'));
      return wrap;
  }
  if (!p.enabled) for (const x of wrap.querySelectorAll('input,select,textarea,button')) x.disabled = true;
  return wrap;
}

function onPathPicked(m) {
  if (!form || form.uuid !== m.uuid) return;
  const f = fields.get(m.prop);
  if (f) f.set(m.path);
  change(m.prop, m.path, true);
}

// ------------------------------------------------------------------ start talking to the host (last script loaded)

host.send({ type: 'ready' });
