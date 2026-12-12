(() => {
  'use strict';

  const $ = id => document.getElementById(id);
  const R = window.OverlayRenderer;

  const FONTS = ['Segoe UI', 'Arial', 'Impact', 'Bahnschrift', 'Trebuchet MS', 'Verdana', 'Tahoma', 'Georgia', 'Consolas'];
  const TYPE_LABEL = { rect: 'Rect', image: 'Image', placeholderImage: 'Placeholder', text: 'Text',
                       video: 'Video', timer: 'Timer', adLoop: 'Ads', arrow: 'Arrow', progress: 'Time bar' };
  const CURSORS = { nw: 'nwse-resize', se: 'nwse-resize', ne: 'nesw-resize', sw: 'nesw-resize',
                    n: 'ns-resize', s: 'ns-resize', e: 'ew-resize', w: 'ew-resize' };
  const HANDLES = { nw: [0, 0], n: [50, 0], ne: [100, 0], e: [100, 50], se: [100, 100], s: [50, 100], sw: [0, 100], w: [0, 50] };
  const ART_KINDS = [['icon', 'Icon'], ['splash', 'Splash'], ['full', 'Full body']];
  const TRANSITIONS = ['fade', 'slide', 'zoom', 'none'];

  // Animation presets (the names match the keyframes in design.css)
  const IN_OUT_PRESETS = [
    ['fade', 'Fade'], ['slideLeft', 'Slide: left edge'], ['slideRight', 'Slide: right edge'],
    ['slideTop', 'Slide: top edge'], ['slideBottom', 'Slide: bottom edge'],
    ['zoom', 'Zoom'], ['pop', 'Pop'], ['spin', 'Spin'], ['blur', 'Blur'], ['wipe', 'Wipe']
  ];
  const LOOP_PRESETS = [['pulse', 'Pulse'], ['sweep', 'Sweep'], ['float', 'Float'], ['glow', 'Glow'], ['shake', 'Shake'], ['spin', 'Spin'], ['blink', 'Blink']];
  const EASINGS = [['ease-out', 'Ease out'], ['ease-in', 'Ease in'], ['ease-in-out', 'Ease in-out'],
                   ['ease', 'Ease'], ['linear', 'Linear'], ['bounce', 'Bounce']];

  const params = new URLSearchParams(location.search);
  const key = params.get('key') || '';
  const layer = params.get('layer') || '';     // "event" = a short overlay, "base" = stays on screen

  let design = { canvas: { w: 1920, h: 1080 }, elements: [] };
  let sample = {};          // placeholder name -> sample value
  let heroes = [];          // heroes of the Database, with picture URLs
  let selectedId = null;
  let scale = 1;
  let zoom = 'fit';
  let showNames = false;
  let dirty = false;
  let ready = false;
  let previewing = false;   // true while "Play animation" runs
  let scenarioData = null;
  let scenarioTurn = 0;
  let history = [];
  let historyIndex = 0;
  let savedSnapshot = '';
  const inputs = {};        // property name -> { input, type } of the selected element

  const uid = () => 'e' + Math.random().toString(36).slice(2, 8);
  const current = () => design.elements.find(e => e.id === selectedId) || null;
  const isImageKey = k => /\.(icon|splash|full|logo)$/.test(k);
  const wait = ms => new Promise(resolve => setTimeout(resolve, ms));
  const fileLabel = url => decodeURIComponent(String(url).split('/').pop()).replace(/^[0-9a-f]{6}_/, '');

  // ---------- Status, history ----------
  const setStatus = text => { $('status').textContent = text; };
  function updateStatus() {
    setStatus(dirty ? 'Unsaved changes' : 'All changes saved');
    $('status').classList.toggle('dirty', dirty);
    $('btn-undo').disabled = historyIndex === 0 || previewing;
    $('btn-redo').disabled = historyIndex === history.length - 1 || previewing;
  }

  const snapshot = () => JSON.stringify(design);

  function commit() {
    const s = snapshot();
    if (history[historyIndex] !== s) {
      history.splice(historyIndex + 1);
      history.push(s);
      if (history.length > 100) history.shift();
      historyIndex = history.length - 1;
    }
    dirty = s !== savedSnapshot;
    updateStatus();
  }

  function stepHistory(direction) {
    const next = historyIndex + direction;
    if (next < 0 || next >= history.length || previewing) return;
    historyIndex = next;
    design = JSON.parse(history[next]);
    if (!current()) selectedId = null;
    dirty = history[next] !== savedSnapshot;
    refreshDuration();
    renderAll();
  }

  // ---------- Time on screen (short overlays only) ----------
  function refreshDuration() {
    if (layer !== 'event') return;
    $('duration').value = design.durationMs ? design.durationMs / 1000 : '';
  }

  function setupDuration() {
    if (layer !== 'event') return;
    $('lbl-duration').hidden = false;
    refreshDuration();

    const input = $('duration');
    input.addEventListener('input', () => {
      const seconds = Number(input.value);
      if (seconds > 0) design.durationMs = Math.round(Math.min(60, Math.max(0.5, seconds)) * 1000);
      else delete design.durationMs;           // empty = the default from Settings
      dirty = true;
      updateStatus();
    });
    input.addEventListener('change', commit);
  }

  // ---------- Canvas ----------
  function renderStage() {
    const stage = $('stage');
    // Animations (and ads, videos) only run while "Play animation" is on, so the canvas stays still while you edit
    stage.innerHTML = R.designToHtml(design, { showNames: showNames && !scenarioData, animate: previewing });
    const data = scenarioData || sample;
    R.applyData(stage, !previewing && data['draft.clock'] !== 'running' && data['draft.clock'] !== 'paused'
      ? { ...data, 'draft.clock': 'paused', 'draft.durationMs': '60000', 'draft.remainingMs': '30000', 'draft.endMs': '' }
      : data);
  }

  // Quick update of the position and size of one element (used while dragging)
  function patch(el) {
    const node = $('stage').querySelector(`.de[data-id="${el.id}"]`);
    if (!node) return;
    node.style.left = el.x + 'px';
    node.style.top = el.y + 'px';
    node.style.width = el.w + 'px';
    node.style.height = el.h + 'px';
  }

  function applyZoom() {
    const vp = $('viewport');
    const w = design.canvas.w, h = design.canvas.h;
    scale = zoom === 'fit'
      ? Math.max(0.1, Math.min((vp.clientWidth - 48) / w, (vp.clientHeight - 48) / h))
      : Number(zoom);
    $('scaler').style.width = w * scale + 'px';
    $('scaler').style.height = h * scale + 'px';
    $('wrap').style.transform = `scale(${scale})`;
    positionSelection();
  }

  function renderAll() {
    renderStage();
    renderLayers();
    renderProps();
    positionSelection();
    updateStatus();
  }

  function select(id) {
    selectedId = id;
    renderLayers();
    renderProps();
    positionSelection();
  }

  // ---------- Selection box and handles ----------
  function positionSelection() {
    const sel = $('sel');
    sel.innerHTML = '';
    const el = current();
    if (!el || previewing) return;

    const box = document.createElement('div');
    box.className = 'selbox';
    box.style.cssText = `left:${el.x}px;top:${el.y}px;width:${el.w}px;height:${el.h}px;` +
      `outline-width:${2 / scale}px;` + (el.rotation ? `transform:rotate(${el.rotation}deg);` : '');

    const size = 12 / scale;
    for (const [name, [px, py]] of Object.entries(HANDLES)) {
      const h = document.createElement('div');
      h.className = 'h';
      h.dataset.h = name;
      h.style.cssText = `left:${px}%;top:${py}%;width:${size}px;height:${size}px;` +
        `margin:${-size / 2}px 0 0 ${-size / 2}px;cursor:${CURSORS[name]};border-width:${1 / scale}px;`;
      box.appendChild(h);
    }
    sel.appendChild(box);
  }

  function resize(el, handle, s, dx, dy, keepRatio) {
    let x = s.ex, y = s.ey, w = s.ew, h = s.eh;
    if (handle.includes('e')) w = s.ew + dx;
    if (handle.includes('s')) h = s.eh + dy;
    if (handle.includes('w')) { w = s.ew - dx; x = s.ex + dx; }
    if (handle.includes('n')) { h = s.eh - dy; y = s.ey + dy; }

    if (keepRatio && handle.length === 2) {          // corner + Shift: keep the proportions
      const ratio = s.ew / s.eh;
      if (Math.abs(w - s.ew) > Math.abs(h - s.eh)) h = w / ratio; else w = h * ratio;
      if (handle.includes('w')) x = s.ex + s.ew - w;
      if (handle.includes('n')) y = s.ey + s.eh - h;
    }

    el.x = Math.round(x);
    el.y = Math.round(y);
    el.w = Math.max(10, Math.round(w));
    el.h = Math.max(10, Math.round(h));
  }

  // mode = "move" or a handle name ("se", "n"...)
  function startDrag(e, mode) {
    const el = current();
    if (!el) return;
    e.preventDefault();

    const s = { x: e.clientX, y: e.clientY, ex: el.x, ey: el.y, ew: el.w, eh: el.h };
    let moved = false;

    const move = ev => {
      const dx = (ev.clientX - s.x) / scale;
      const dy = (ev.clientY - s.y) / scale;
      if (Math.abs(dx) + Math.abs(dy) > 0.5) moved = true;

      if (mode === 'move') {
        el.x = Math.round(s.ex + dx);
        el.y = Math.round(s.ey + dy);
      } else {
        resize(el, mode, s, dx, dy, ev.shiftKey);
      }
      patch(el);
      positionSelection();
      syncInputs();
      dirty = true;
      updateStatus();
    };
    const up = () => {
      window.removeEventListener('pointermove', move);
      window.removeEventListener('pointerup', up);
      if (moved) commit();
    };
    window.addEventListener('pointermove', move);
    window.addEventListener('pointerup', up);
  }

  $('stage').addEventListener('pointerdown', e => {
    if (previewing) return;
    const node = e.target.closest('.de');
    if (!node) { select(null); return; }
    select(node.dataset.id);
    startDrag(e, 'move');
  });

  $('sel').addEventListener('pointerdown', e => {
    const handle = e.target.dataset.h;
    if (!handle) return;
    e.stopPropagation();
    startDrag(e, handle);
  });

  // ---------- Elements list ----------
  function swap(i, j) {
    const list = design.elements;
    const tmp = list[i];
    list[i] = list[j];
    list[j] = tmp;
  }

  function layerAction(id, action) {
    const list = design.elements;
    const i = list.findIndex(e => e.id === id);
    if (i < 0) return;

    if (action === 'up' && i < list.length - 1) swap(i, i + 1);
    else if (action === 'down' && i > 0) swap(i, i - 1);
    else if (action === 'del') {
      list.splice(i, 1);
      if (selectedId === id) selectedId = null;
    }
    renderAll();
    commit();
  }

  function renderLayers() {
    const box = $('layers');
    $('btn-duplicate').disabled = !current() || previewing;
    box.innerHTML = '';
    $('empty-canvas').hidden = design.elements.length > 0;
    $('layer-count').textContent = design.elements.length === 1 ? '1 layer' : design.elements.length + ' layers';
    if (!design.elements.length) {
      box.innerHTML = '<p class="hint">Use Insert to add the first layer.</p>';
      return;
    }

    [...design.elements].reverse().forEach(el => {
      const row = document.createElement('div');
      row.className = 'row' + (el.id === selectedId ? ' on' : '');
      row.innerHTML =
        '<button class="nm" type="button"></button>' +
        '<button data-a="up" title="Bring forward">&#8593;</button>' +
        '<button data-a="down" title="Send back">&#8595;</button>' +
        '<button data-a="del" title="Delete">&#10005;</button>';

      row.querySelector('[data-a=up]').disabled = el === design.elements.at(-1);
      row.querySelector('[data-a=down]').disabled = el === design.elements[0];
      const label = row.querySelector('.nm');
      label.setAttribute('aria-pressed', String(el.id === selectedId));
      const tag = document.createElement('span');
      tag.className = 'tag';
      tag.textContent = el.name === TYPE_LABEL[el.type] ? '' : TYPE_LABEL[el.type] || el.type;
      label.appendChild(tag);
      label.appendChild(document.createTextNode(el.name || ''));

      row.addEventListener('click', e => {
        const action = e.target.dataset.a;
        if (action) {
          e.stopPropagation();
          const index = [...box.children].indexOf(row);
          layerAction(el.id, action);
          if (e.detail === 0) {
            const names = box.querySelectorAll('.nm');
            (names[Math.min(index, names.length - 1)] || document.querySelector('[data-tool="stack"]')).focus();
          }
        }
        else {
          select(el.id);
          if (e.detail === 0) box.querySelector('.row.on .nm')?.focus();
        }
      });
      box.appendChild(row);
    });
  }

  // ---------- Properties ----------
  function setInputValue(input, value, type) {
    if (type === 'checkbox') input.checked = !!value;
    else if (type === 'color') input.value = /^#[0-9a-f]{6}$/i.test(value || '') ? value : '#ffffff';
    else input.value = value ?? '';
  }

  function readInput(input, type) {
    if (type === 'checkbox') return input.checked;
    if (type === 'number') {
      const n = Number(input.value);
      return Number.isFinite(n) ? n : 0;
    }
    return input.value;
  }

  function onChanged(el, prop) {
    if (['x', 'y', 'w', 'h'].includes(prop)) {
      patch(el);
    } else {
      renderStage();
      if (prop === 'name') renderLayers();
    }
    positionSelection();
    dirty = true;
    updateStatus();
  }

  function addField(parent, label, prop, type, opts = {}) {
    const el = current();
    const wrap = document.createElement('label');
    wrap.className = 'field' + (type === 'checkbox' ? ' check' : '');

    const caption = document.createElement('span');
    caption.textContent = label;

    let input;
    if (type === 'select') {
      input = document.createElement('select');
      (opts.options || []).forEach(o => {
        const option = document.createElement('option');
        option.value = o;
        option.textContent = o;
        input.appendChild(option);
      });
    } else if (type === 'textarea') {
      input = document.createElement('textarea');
      input.rows = 3;
    } else {
      input = document.createElement('input');
      input.type = type;
      if (opts.step !== undefined) input.step = opts.step;
      if (opts.min !== undefined) input.min = opts.min;
      if (opts.max !== undefined) input.max = opts.max;
      if (opts.readonly) input.readOnly = true;
    }

    setInputValue(input, el[prop], type);
    input.addEventListener('input', () => {
      el[prop] = readInput(input, type);
      onChanged(el, prop);
    });
    input.addEventListener('change', commit);

    inputs[prop] = { input, type };
    if (type === 'checkbox') { wrap.appendChild(input); wrap.appendChild(caption); }
    else { wrap.appendChild(caption); wrap.appendChild(input); }
    parent.appendChild(wrap);
  }

  function group(parent, cssClass) {
    const div = document.createElement('div');
    div.className = cssClass;
    parent.appendChild(div);
    return div;
  }

  // A caption above any input (used by the animation, hero and ad sections)
  function labeled(text, input) {
    const wrap = document.createElement('label');
    wrap.className = 'field';
    const caption = document.createElement('span');
    caption.textContent = text;
    wrap.appendChild(caption);
    wrap.appendChild(input);
    return wrap;
  }

  function note(parent, text) {
    const p = document.createElement('p');
    p.className = 'hint';
    p.textContent = text;
    parent.appendChild(p);
  }

  function subhead(parent, text) {
    const div = document.createElement('div');
    div.className = 'subhead';
    div.textContent = text;
    parent.appendChild(div);
  }

  // Refresh the numbers while dragging (but never the box you are typing in)
  function syncInputs() {
    const el = current();
    if (!el) return;
    for (const [prop, { input, type }] of Object.entries(inputs)) {
      if (document.activeElement !== input) setInputValue(input, el[prop], type);
    }
  }

  // Font, size, color... (text and timer)
  function addTextStyle(box) {
    const a = group(box, 'grid2');
    addField(a, 'Font', 'fontFamily', 'select', { options: FONTS });
    addField(a, 'Size (px)', 'fontSize', 'number', { min: 1 });
    const b = group(box, 'grid2');
    addField(b, 'Color', 'color', 'color');
    addField(b, 'Letter spacing', 'letterSpacing', 'number', { step: 0.5 });
    const c = group(box, 'grid2');
    addField(c, 'Align', 'align', 'select', { options: ['left', 'center', 'right'] });
    addField(c, 'Vertical', 'valign', 'select', { options: ['top', 'middle', 'bottom'] });
    const d = group(box, 'grid2');
    addField(d, 'Bold', 'bold', 'checkbox');
    addField(d, 'Italic', 'italic', 'checkbox');
    addField(d, 'UPPERCASE', 'uppercase', 'checkbox');
    addField(d, 'Shadow', 'shadow', 'checkbox');
  }

  // ---------- Hero art fields ----------
  function addHeroFields(box, el) {
    const heroSelect = document.createElement('select');
    heroes.forEach(h => {
      const option = document.createElement('option');
      option.value = String(h.id);
      option.textContent = h.name;
      heroSelect.appendChild(option);
    });
    if (!heroes.some(h => h.id === el.hero.id)) {      // the hero was removed from the Database
      const option = document.createElement('option');
      option.value = String(el.hero.id);
      option.textContent = el.hero.name + ' (not in the Database)';
      heroSelect.appendChild(option);
    }
    heroSelect.value = String(el.hero.id);

    const artSelect = document.createElement('select');
    ART_KINDS.forEach(([value, label]) => {
      const option = document.createElement('option');
      option.value = value;
      option.textContent = label;
      artSelect.appendChild(option);
    });
    artSelect.value = el.hero.kind;

    const apply = () => {
      const hero = heroes.find(h => String(h.id) === heroSelect.value);
      const kind = artSelect.value;
      if (!hero) return;
      if (!hero[kind]) {
        setStatus(`${hero.name} has no ${kind} image (add it in the Database).`);
        heroSelect.value = String(el.hero.id);
        artSelect.value = el.hero.kind;
        return;
      }
      el.hero = { id: hero.id, name: hero.name, kind };
      el.src = hero[kind];
      el.name = `${hero.name} (${kind})`;
      renderStage();
      renderLayers();
      commit();
    };
    heroSelect.addEventListener('change', apply);
    artSelect.addEventListener('change', apply);

    const grid = group(box, 'grid2');
    grid.appendChild(labeled('Hero', heroSelect));
    grid.appendChild(labeled('Art', artSelect));
  }

  // ---------- Looping ads fields ----------
  function itemsChanged() {
    renderStage();
    renderProps();
    commit();
  }

  function moveItem(el, i, delta) {
    const j = i + delta;
    if (j < 0 || j >= el.items.length) return;
    const tmp = el.items[i];
    el.items[i] = el.items[j];
    el.items[j] = tmp;
    itemsChanged();
  }

  function renderAdItems(box, el) {
    el.items = el.items || [];
    subhead(box, 'Ads in this loop (shown in this order)');

    if (!el.items.length) {
      note(box, 'Empty. With this element selected, click an image or video under "Images and videos".');
    }

    el.items.forEach((item, i) => {
      const row = document.createElement('div');
      row.className = 'aditem';

      const name = document.createElement('span');
      name.className = 'an';
      name.textContent = (item.kind === 'video' ? '[video] ' : '') + fileLabel(item.src);
      row.appendChild(name);

      const seconds = document.createElement('input');
      seconds.type = 'number';
      seconds.min = 1;
      seconds.step = 1;
      seconds.value = item.seconds ?? 5;
      seconds.title = 'Seconds on screen';
      seconds.addEventListener('input', () => {
        item.seconds = Math.max(1, Number(seconds.value) || 5);
        renderStage();
        dirty = true;
        updateStatus();
      });
      seconds.addEventListener('change', commit);
      row.appendChild(seconds);

      const button = (text, title, action) => {
        const b = document.createElement('button');
        b.textContent = text;
        b.title = title;
        b.addEventListener('click', action);
        row.appendChild(b);
      };
      button('\u2191', 'Move up', () => moveItem(el, i, -1));
      button('\u2193', 'Move down', () => moveItem(el, i, 1));
      button('\u2715', 'Remove', () => { el.items.splice(i, 1); itemsChanged(); });

      box.appendChild(row);
    });
  }

  // ---------- Animation section ----------
  // One group: Entrance ("in"), Exit ("out") or Loop. Stored in el.anim[name] = { preset, ms, delay, easing }
  function addAnimGroup(box, el, name, title, presets, withDelay, defaultMs, defaultEase) {
    subhead(box, title);

    const saved = (el.anim && el.anim[name]) || null;

    const preset = document.createElement('select');
    [['', 'None'], ...presets].forEach(([value, label]) => {
      const option = document.createElement('option');
      option.value = value;
      option.textContent = label;
      preset.appendChild(option);
    });
    preset.value = saved ? saved.preset : '';

    const ms = document.createElement('input');
    ms.type = 'number';
    ms.min = 50;
    ms.step = 50;
    ms.value = saved && saved.ms !== undefined ? saved.ms : defaultMs;

    let delay = null;
    if (withDelay) {
      delay = document.createElement('input');
      delay.type = 'number';
      delay.min = 0;
      delay.step = 50;
      delay.value = saved && saved.delay !== undefined ? saved.delay : 0;
    }

    let easing = null;
    if (defaultEase) {
      easing = document.createElement('select');
      EASINGS.forEach(([value, label]) => {
        const option = document.createElement('option');
        option.value = value;
        option.textContent = label;
        easing.appendChild(option);
      });
      easing.value = saved && saved.easing ? saved.easing : defaultEase;
    }

    let count = null;
    if (name === 'loop') {
      count = document.createElement('input');
      count.type = 'number';
      count.min = 0;
      count.step = 1;
      count.value = saved?.count || 0;
    }
    const fields = [ms, delay, easing, count].filter(Boolean);
    for (const field of fields) field.disabled = !preset.value;
    const update = () => {
      for (const field of fields) field.disabled = !preset.value;
      if (!preset.value) {
        if (el.anim) {
          delete el.anim[name];
          if (!Object.keys(el.anim).length) delete el.anim;
        }
      } else {
        el.anim = el.anim || {};
        const cfg = { preset: preset.value, ms: Number(ms.value) || defaultMs };
        if (delay) cfg.delay = Number(delay.value) || 0;
        if (easing) cfg.easing = easing.value;
        if (count) cfg.count = Math.max(0, Math.floor(Number(count.value) || 0));
        el.anim[name] = cfg;
      }
      dirty = true;
      updateStatus();
    };

    const grid = group(box, 'grid2');
    grid.appendChild(labeled('Type', preset));
    grid.appendChild(labeled('Duration (ms)', ms));
    if (delay) grid.appendChild(labeled('Delay (ms)', delay));
    if (easing) grid.appendChild(labeled('Easing', easing));
    if (count) grid.appendChild(labeled('Cycles (0 = continuous)', count));

    preset.addEventListener('change', () => { update(); commit(); });
    fields.forEach(input => {
      input.addEventListener('input', update);
      input.addEventListener('change', commit);
    });
  }

  // Copies the animation of this element to all the others, each entrance 80 ms after the previous one
  function staggerAll(source) {
    if (!source.anim) { setStatus('Give this element an animation first.'); return; }

    design.elements.forEach((el, i) => {
      if (el === source) return;
      el.anim = JSON.parse(JSON.stringify(source.anim));
      if (el.anim.in) el.anim.in.delay = i * 80;
    });
    commit();
    setStatus('Animation copied to all elements.');
  }

  function renderAnimation(box, el) {
    renderTrigger(box, el);
    addAnimGroup(box, el, 'in', 'Entrance', IN_OUT_PRESETS, true, 500, 'ease-out');
    addAnimGroup(box, el, 'out', 'Exit', IN_OUT_PRESETS, true, 400, 'ease-in');
    addAnimGroup(box, el, 'loop', 'Loop (starts after the entrance)', LOOP_PRESETS, false, 1500, null);

    const stagger = document.createElement('button');
    stagger.textContent = 'Copy to all, staggered';
    stagger.title = 'Gives every other element the same animation, each entrance 80 ms later';
    stagger.addEventListener('click', () => staggerAll(el));
    box.appendChild(stagger);
  }

  function choice(box, label, values, selected, change) {
    const input = document.createElement('select');
    for (const [value, text] of values) input.add(new Option(text, value));
    input.value = selected;
    input.addEventListener('change', () => change(input.value));
    box.appendChild(labeled(label, input));
  }

  function renderTrigger(box, el) {
    if (layer === 'event') return;
    subhead(box, 'Draft trigger');
    const rule = el.trigger || {};
    function update(changes) {
      const next = { ...rule, ...changes };
      if (!next.side || next.phase !== 'pick') delete next.slot;
      if (!next.phase) delete el.trigger;
      else el.trigger = next;
      commit();
      renderProps();
      renderStage();
    }
    choice(box, 'Show layer during', [['', 'Whole overlay'], ['draft', 'Pick or ban'], ['ban', 'Banning'], ['pick', 'Picking']],
      rule.phase || '', phase => update({ phase }));
    if (!rule.phase) return;
    choice(box, 'Acting side', [['', 'Either side'], ['blue', 'Blue'], ['red', 'Red']],
      rule.side || '', side => update({ side }));
    if (rule.side && rule.phase === 'pick') {
      const slots = [1, 2, 3, 4, 5].map(n => [n, 'Slot ' + n]);
      choice(box, 'Active unconfirmed slot', [['', 'Any slot'], ...slots], rule.slot || '',
        value => update({ slot: Number(value) || undefined }));
    }
    choice(box, 'Direction', [['', 'As drawn'], ['left', 'Blue faces left'], ['right', 'Blue faces right']],
      rule.mirror ? rule.blueDirection || 'left' : '', value => update({ mirror: !!value, blueDirection: value || undefined }));
  }

  // Plays entrances, loops, videos and ads, holds a moment, then plays the exits
  async function playAnimation() {
    if (previewing) return;
    previewing = true;
    $('draft-scenario').disabled = true;
    $('stage').classList.add('previewing');
    $('btn-play').disabled = true;
    $('btn-undo').disabled = $('btn-redo').disabled = true;
    $('btn-duplicate').disabled = true;
    $('btn-play').textContent = 'Previewing…';
    positionSelection();           // hides the selection box
    renderStage();                 // the entrances, loops, videos and ads start now

    const intro = Math.max(0, ...design.elements.map(e =>
      e.anim && e.anim.in ? (Number(e.anim.in.ms) || 500) + (Number(e.anim.in.delay) || 0) : 0));
    await wait(intro + 1500);

    const outMs = R.playOut($('stage'));
    await wait(outMs + 500);

    previewing = false;
    $('draft-scenario').disabled = false;
    $('stage').classList.remove('previewing');
    $('btn-play').disabled = false;
    $('btn-play').textContent = 'Preview animation';
    $('btn-duplicate').disabled = !current();
    updateStatus();
    renderStage();
    positionSelection();
  }

  function previewDraft(confirm = false) {
    const phase = $('draft-scenario').value;
    const side = $('preview-side').value;
    const slot = $('preview-slot').value;
    const wasPreviewing = !!scenarioData;
    const active = phase === 'ban' || phase === 'pick';
    $('preview-side-label').hidden = !active;
    $('preview-slot-label').hidden = $('preview-confirm').hidden = phase !== 'pick';
    $('preview-confirm').disabled = confirm;
    previewing = !!phase;
    $('btn-play').disabled = previewing;
    $('left').inert = $('right').inert = $('viewport').inert = previewing;
    $('stage').classList.toggle('previewing', previewing);
    if (phase) {
      if (!confirm) scenarioTurn++;
      const data = { ...sample, 'draft.phase': phase, 'draft.side': active ? side : '',
        'draft.clock': active ? 'running' : 'idle', 'draft.durationMs': '60000',
        'draft.endMs': active ? (confirm ? scenarioData['draft.endMs'] : String(Date.now() + 60000)) : '',
        'draft.turnId': String(scenarioTurn), 'draft.remainingMs': '0' };
      for (const team of ['blue', 'red']) {
        for (let index = 1; index <= 5; index++) {
          const prefix = 'pick.' + team + '.slot' + index + '.';
          const selecting = phase === 'pick' && team === side && index === Number(slot) && !confirm;
          data[prefix + 'active'] = selecting ? '1' : '0';
          if (selecting) {
            for (const field of Object.keys(sample)) {
              if (field.startsWith(prefix) && field !== prefix + 'active') data[field] = '';
            }
          }
        }
      }
      scenarioData = data;
    } else scenarioData = null;
    if (scenarioData && wasPreviewing) R.applyData($('stage'), scenarioData);
    else renderStage();
    positionSelection();
    updateStatus();
  }

  // ---------- Properties panel ----------
  function renderProps() {
    const box = $('props');
    box.innerHTML = '';
    const animations = $('animations');
    animations.replaceChildren();
    Object.keys(inputs).forEach(k => delete inputs[k]);

    const el = current();
    if (!el) {
      box.innerHTML = '<p class="hint">Select an element on the canvas or in the list.</p>';
      note(animations, 'Select a layer to edit its animation.');
      return;
    }

    addField(box, 'Name', 'name', 'text');

    const g4 = group(box, 'grid4');
    addField(g4, 'X', 'x', 'number');
    addField(g4, 'Y', 'y', 'number');
    addField(g4, 'W', 'w', 'number', { min: 1 });
    addField(g4, 'H', 'h', 'number', { min: 1 });

    const g2 = group(box, 'grid2');
    addField(g2, 'Rotation (deg)', 'rotation', 'number');
    addField(g2, 'Opacity (0 to 1)', 'opacity', 'number', { step: 0.05, min: 0, max: 1 });

    if (el.type === 'rect') {
      const a = group(box, 'grid2');
      addField(a, 'Fill', 'fill', 'color');
      addField(a, 'Fill opacity', 'fillAlpha', 'number', { step: 0.05, min: 0, max: 1 });
      const b = group(box, 'grid2');
      addField(b, 'Corner radius', 'radius', 'number', { min: 0 });
      addField(b, 'Border width', 'borderWidth', 'number', { min: 0 });
      addField(box, 'Border color', 'borderColor', 'color');
    }

    if (el.type === 'image') {
      if (el.hero) addHeroFields(box, el);
      addField(box, 'Image file', 'src', 'text', { readonly: true });
      const a = group(box, 'grid2');
      addField(a, 'Fit', 'fit', 'select', { options: ['contain', 'cover', 'fill'] });
      addField(a, 'Corner radius', 'radius', 'number', { min: 0 });
    }

    if (el.type === 'placeholderImage') {
      addField(box, 'Placeholder (pick one in the list)', 'bind', 'text');
      const a = group(box, 'grid2');
      addField(a, 'Fit', 'fit', 'select', { options: ['cover', 'contain', 'fill'] });
      addField(a, 'Corner radius', 'radius', 'number', { min: 0 });
      const b = group(box, 'grid2');
      addField(b, 'Border width', 'borderWidth', 'number', { min: 0 });
      addField(b, 'Border color', 'borderColor', 'color');
    }

    if (el.type === 'video') {
      addField(box, 'Video file', 'src', 'text', { readonly: true });
      const a = group(box, 'grid2');
      addField(a, 'Fit', 'fit', 'select', { options: ['contain', 'cover', 'fill'] });
      addField(a, 'Corner radius', 'radius', 'number', { min: 0 });
      addField(box, 'Loop', 'loop', 'checkbox');
      note(box, 'Plays when the overlay appears. Use transparent WebM (VP9 with alpha) for effects.');
    }

    if (el.type === 'text') {
      addField(box, 'Text (use {placeholders})', 'text', 'textarea');
      addTextStyle(box);
    }

    if (el.type === 'timer') {
      choice(box, 'Countdown source', [['ad', 'Ad countdown'], ['draft', 'Draft turn']], el.timerSource || 'ad',
        source => { el.timerSource = source; commit(); renderStage(); });
      addTextStyle(box);
    }
    if (el.type === 'arrow' || el.type === 'progress') addField(box, 'Color', 'color', 'color');
    if (el.type === 'progress') addField(box, 'Track color', 'backgroundColor', 'color');

    if (el.type === 'adLoop') {
      const a = group(box, 'grid2');
      addField(a, 'Fit', 'fit', 'select', { options: ['contain', 'cover', 'fill'] });
      addField(a, 'Transition', 'transition', 'select', { options: TRANSITIONS });
      const b = group(box, 'grid2');
      addField(b, 'Transition (ms)', 'transitionMs', 'number', { min: 0, step: 100 });
      addField(b, 'Corner radius', 'radius', 'number', { min: 0 });
      renderAdItems(box, el);
    }

    renderAnimation(animations, el);
  }

  // ---------- Adding elements ----------
  function spot(w, h) {
    const offset = (design.elements.length % 10) * 24;      // so new elements don't hide each other
    return { x: Math.round((design.canvas.w - w) / 2) + offset, y: Math.round((design.canvas.h - h) / 2) + offset };
  }

  // Where a new element goes: centered on the drop point, or the next free spot
  function place(w, h, at) {
    return at ? { x: Math.round(at.x - w / 2), y: Math.round(at.y - h / 2) } : spot(w, h);
  }

  function addElement(el) {
    design.elements.push(el);
    renderStage();
    select(el.id);
    commit();
  }

  function newRect() {
    const w = 400, h = 200;
    addElement({ id: uid(), type: 'rect', name: 'Rectangle', ...spot(w, h), w, h, rotation: 0, opacity: 1,
                 fill: '#1f2430', fillAlpha: 0.9, radius: 12, borderColor: '#4c8dff', borderWidth: 0 });
  }

  function newText(text) {
    const w = 520, h = 80;
    addElement({ id: uid(), type: 'text', name: 'Text', ...spot(w, h), w, h, rotation: 0, opacity: 1,
                 text: text || 'Text', fontFamily: 'Segoe UI', fontSize: 48, color: '#ffffff', bold: true,
                 italic: false, uppercase: false, shadow: false, align: 'center', valign: 'middle', letterSpacing: 0 });
  }

  function newTimer(draft = false) {
    const w = 360, h = 110;
    addElement({ id: uid(), type: 'timer', name: draft ? 'Draft timer' : 'Timer', ...spot(w, h), w, h, rotation: 0, opacity: 1,
                 ...(draft ? { timerSource: 'draft', trigger: { phase: 'draft' } } : {}),
                 fontFamily: 'Segoe UI', fontSize: 96, color: '#ffffff', bold: true, italic: false,
                 uppercase: false, shadow: true, align: 'center', valign: 'middle', letterSpacing: 2 });
  }

  function addDraftElement(type) {
    const marker = type === 'rect';
    const bar = type === 'progress';
    const w = bar ? 400 : marker ? 145 : 100;
    const h = bar ? 12 : marker ? 210 : 50;
    const el = { id: uid(), type, ...spot(w, h), w, h, opacity: 1, rotation: 0, color: '#ffffff',
      anim: { in: { preset: 'fade', ms: 180 }, out: { preset: 'fade', ms: 150 } } };
    if (bar) Object.assign(el, { name: 'Draft time bar', backgroundColor: '#303844', trigger: { phase: 'draft' } });
    else if (marker) {
      Object.assign(el, { name: 'Pick highlight', fill: '#58c9ff', fillAlpha: 0.2, borderColor: '#58c9ff',
        borderWidth: 4, trigger: { phase: 'pick', side: 'blue', slot: 1 } });
      el.anim.loop = { preset: 'pulse', ms: 1000 };
    } else {
      Object.assign(el, { name: 'Ban arrow', trigger: { phase: 'ban', mirror: true, blueDirection: 'left' } });
      el.anim.loop = { preset: 'sweep', ms: 900 };
    }
    addElement(el);
  }

  function newAdLoop() {
    const w = 800, h = 450;
    addElement({ id: uid(), type: 'adLoop', name: 'Looping ads', ...spot(w, h), w, h, rotation: 0, opacity: 1,
                 fit: 'contain', transition: 'fade', transitionMs: 600, radius: 0, items: [] });
  }

  function newPlaceholderImage(bind) {
    const w = 200, h = 200;
    addElement({ id: uid(), type: 'placeholderImage', name: bind, ...spot(w, h), w, h, rotation: 0, opacity: 1,
                 bind, fit: 'cover', radius: 0, borderColor: '#ffffff', borderWidth: 0 });
  }

  function newImage(url, naturalW, naturalH, at) {
    const k = Math.min(1, 900 / naturalW, 600 / naturalH);
    const w = Math.max(10, Math.round(naturalW * k)), h = Math.max(10, Math.round(naturalH * k));
    addElement({ id: uid(), type: 'image', name: fileLabel(url), ...place(w, h, at), w, h, rotation: 0, opacity: 1,
                 src: url, fit: 'contain', radius: 0 });
  }

  function newVideo(url, naturalW, naturalH, at) {
    const k = Math.min(1, 900 / naturalW, 600 / naturalH);
    const w = Math.max(10, Math.round(naturalW * k)), h = Math.max(10, Math.round(naturalH * k));
    addElement({ id: uid(), type: 'video', name: fileLabel(url), ...place(w, h, at), w, h, rotation: 0, opacity: 1,
                 src: url, fit: 'contain', radius: 0, loop: true });
  }

  function newHeroImage(hero, kind) {
    const size = { icon: [160, 160], splash: [640, 360], full: [400, 700] }[kind] || [300, 300];
    addElement({ id: uid(), type: 'image', name: `${hero.name} (${kind})`, ...spot(size[0], size[1]),
                 w: size[0], h: size[1], rotation: 0, opacity: 1, src: hero[kind], fit: 'contain', radius: 0,
                 hero: { id: hero.id, name: hero.name, kind } });
  }

  function addImageFromUrl(url, at) {
    const img = new Image();
    img.onload = () => newImage(url, img.naturalWidth || 200, img.naturalHeight || 200, at);
    img.onerror = () => setStatus('Could not load that image.');
    img.src = url;
  }

  function addVideoFromUrl(url, at) {
    const video = document.createElement('video');
    video.preload = 'metadata';
    video.onloadedmetadata = () => newVideo(url, video.videoWidth || 640, video.videoHeight || 360, at);
    video.onerror = () => newVideo(url, 640, 360, at);
    video.src = url;
  }

  // Clicking an image or video in the list, dropping it on the canvas, or uploading one.
  // at = canvas position of the drop (optional)
  function useAsset(asset, at) {
    const el = current();
    if (el && el.type === 'adLoop') {                  // with a Looping ads element selected: add it to the loop
      el.items = el.items || [];
      el.items.push({ src: asset.url, kind: asset.kind, seconds: 5 });
      itemsChanged();
      return;
    }
    if (asset.kind === 'video') addVideoFromUrl(asset.url, at);
    else addImageFromUrl(asset.url, at);
  }

  function deleteSelected() {
    const el = current();
    if (el) layerAction(el.id, 'del');
  }

  function duplicateSelected() {
    const el = current();
    if (!el) return;
    const copy = JSON.parse(JSON.stringify(el));
    copy.id = uid();
    copy.name = (el.name || '') + ' copy';
    copy.x += 24;
    copy.y += 24;
    addElement(copy);
  }

  // ---------- Placeholders ----------
  function usePlaceholder(k) {
    const el = current();

    if (isImageKey(k)) {
      if (el && el.type === 'placeholderImage') {
        el.bind = k;
        el.name = k;
        renderStage();
        renderLayers();
        renderProps();
        commit();
      } else {
        newPlaceholderImage(k);
      }
      return;
    }

    if (el && el.type === 'text') {
      const old = el.text && el.text !== 'Text' ? el.text + ' ' : '';
      el.text = old + '{' + k + '}';
      renderStage();
      renderProps();
      commit();
    } else {
      newText('{' + k + '}');
    }
  }

  function renderPlaceholders() {
    const filter = $('ph-filter').value.trim().toLowerCase();
    const box = $('phs');
    box.innerHTML = '';

    const keys = Object.keys(sample).filter(k => !filter || k.toLowerCase().includes(filter)).sort();
    let lastGroup = '';
    keys.slice(0, 300).forEach(k => {
      const g = k.split('.')[0];
      if (g !== lastGroup) {
        const h = document.createElement('div');
        h.className = 'phg';
        h.textContent = g;
        box.appendChild(h);
        lastGroup = g;
      }
      const b = document.createElement('button');
      b.className = 'ph' + (isImageKey(k) ? ' img' : '');
      b.textContent = k;
      const value = String(sample[k]);
      b.title = value.startsWith('data:') ? '(sample picture)' : value;
      b.addEventListener('click', () => usePlaceholder(k));
      box.appendChild(b);
    });
  }

  // ---------- Hero art chooser ----------
  function renderHeroList() {
    const filter = $('hero-filter').value.trim().toLowerCase();
    const box = $('hero-list');
    box.innerHTML = '';

    if (!heroes.length) {
      box.innerHTML = '<p class="hint">No hero artwork is available in this design library. You can insert an image file from Tools.</p>';
      return;
    }

    const matches = heroes.filter(h => !filter || h.name.toLowerCase().includes(filter));
    if (!matches.length) box.textContent = 'No heroes match your search.';
    matches.forEach(h => {
      const row = document.createElement('div');
      row.className = 'hrow';

      if (h.icon) {
        const img = document.createElement('img');
        img.alt = '';
        img.loading = 'lazy';
        img.src = h.icon;
        row.appendChild(img);
      } else {
        const empty = document.createElement('div');
        empty.className = 'noimg';
        row.appendChild(empty);
      }

      const name = document.createElement('span');
      name.className = 'hn';
      name.textContent = h.name;
      row.appendChild(name);

      ART_KINDS.forEach(([kind, label]) => {
        const b = document.createElement('button');
        b.textContent = label;
        b.disabled = !h[kind];
        b.title = h[kind] ? `Add the ${label.toLowerCase()} picture` : 'This hero has no such picture';
        b.addEventListener('click', () => { newHeroImage(h, kind); closeHeroDialog(); });
        row.appendChild(b);
      });
      box.appendChild(row);
    });
  }

  function openHeroDialog() {
    $('hero-dialog').showModal();
    $('hero-filter').value = '';
    renderHeroList();
    $('hero-filter').focus();
  }

  function closeHeroDialog() {
    $('hero-dialog').close();
  }

  // ---------- Images and videos (uploaded files) ----------
  // The file names used by the design you are editing (so "Remove unused" never deletes them)
  function assetNamesInDesign() {
    const text = JSON.stringify(design);
    const names = [];
    const pattern = /\/media\/assets\/([^"\\]+)/g;
    let match;
    while ((match = pattern.exec(text)) !== null) {
      try { names.push(decodeURIComponent(match[1])); } catch { names.push(match[1]); }
    }
    return names;
  }

  async function loadAssets() {
    try {
      const response = await fetch('/api/assets', { cache: 'no-store' });
      if (!response.ok) throw Error('Could not load media (' + response.status + ').');
      const list = await response.json();
      const box = $('assets');
      box.innerHTML = '';

      if (!list.length) box.textContent = 'No uploaded media yet.';
      list.forEach(a => {
        const wrap = document.createElement('div');
        wrap.className = 'asset';

        let thumb;
        if (a.kind === 'video') {
          thumb = document.createElement('video');
          thumb.muted = true;
          thumb.preload = 'metadata';
        } else {
          thumb = document.createElement('img');
          thumb.loading = 'lazy';
          thumb.alt = '';
        }
        thumb.src = a.url;
        thumb.title = a.name;
        thumb.draggable = true;
        const choose = document.createElement('button');
        choose.className = 'choose';
        choose.setAttribute('aria-label', 'Add ' + a.name);
        choose.appendChild(thumb);
        choose.addEventListener('click', () => useAsset(a));
        // Dragging adds THIS file where you drop it (it is not uploaded again)
        thumb.addEventListener('dragstart', e => {
          e.dataTransfer.setData('application/x-asset', JSON.stringify({ url: a.url, kind: a.kind, name: a.name }));
          e.dataTransfer.effectAllowed = 'copy';
        });

        const del = document.createElement('button');
        del.className = 'del';
        del.textContent = '\u2715';
        del.title = 'Delete ' + a.name;
        del.addEventListener('click', e => { e.stopPropagation(); deleteAsset(a); });

        wrap.appendChild(choose);
        wrap.appendChild(del);
        box.appendChild(wrap);
      });
    } catch (err) { $('assets').textContent = 'Media unavailable. ' + err.message; }
  }

  async function deleteAsset(a) {
    if (JSON.stringify(design).includes(a.url)) {
      setStatus(`"${fileLabel(a.url)}" is used in this design. Remove it from the design first.`);
      return;
    }
    if (!confirm(`Delete "${fileLabel(a.url)}" from the list and from disk?`)) return;

    try {
      const response = await fetch('/api/assets?name=' + encodeURIComponent(a.name), { method: 'DELETE' });
      if (response.status === 409) { setStatus(await response.text()); return; }
      if (!response.ok && response.status !== 404) throw new Error('Error ' + response.status);
      await loadAssets();
    } catch (err) {
      setStatus('Could not delete: ' + err.message);
    }
  }

  async function cleanupAssets() {
    if (!confirm('Delete every picture and video that no overlay uses?\n\nFiles used by a saved overlay, or by the design you are editing, are kept.')) return;

    try {
      const response = await fetch('/api/assets/cleanup', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(assetNamesInDesign())
      });
      const info = await response.json();
      setStatus(`Removed ${info.removed} unused file(s).`);
      await loadAssets();
    } catch (err) {
      setStatus('Clean up failed: ' + err.message);
    }
  }

  async function uploadFiles(files) {
    let uploaded = false;
    for (const file of files) {
      if (!/\.(png|jpe?g|webp|gif|svg|webm)$/i.test(file.name)) {
        setStatus('Skipped ' + file.name + ' (use an image or a WebM video).');
        continue;
      }
      try {
        const response = await fetch('/api/assets?name=' + encodeURIComponent(file.name), { method: 'POST', body: file });
        if (!response.ok) throw new Error(await response.text());
        const info = await response.json();
        uploaded = true;
        useAsset({ url: info.url, kind: /\.webm$/i.test(info.name) ? 'video' : 'image' });
      } catch (err) {
        setStatus('Upload failed: ' + err.message);
      }
    }
    if (uploaded) await loadAssets();
  }

  // ---------- Buttons, keyboard, drag and drop ----------
  const compact = matchMedia('(max-width: 999px)');
  function setPanes(tools, inspector) {
    for (const [id, toggle, visible, css] of [
      ['left', 'toggle-tools', tools, 'no-tools'], ['right', 'toggle-inspector', inspector, 'no-inspector']
    ]) {
      if (!visible && $(id).contains(document.activeElement)) $(toggle).focus();
      $(id).hidden = !visible;
      $(toggle).setAttribute('aria-expanded', String(visible));
      $('workspace').classList.toggle(css, !visible);
    }
  }
  const adaptPanes = () => setPanes(true, !compact.matches);
  compact.addEventListener('change', adaptPanes);
  adaptPanes();
  $('toggle-tools').onclick = () => {
    const open = $('left').hidden;
    setPanes(open, !(open && compact.matches) && !$('right').hidden);
  };
  $('toggle-inspector').onclick = () => {
    const open = $('right').hidden;
    setPanes(!(open && compact.matches) && !$('left').hidden, open);
  };
  for (const button of document.querySelectorAll('[data-tool]')) {
    button.addEventListener('click', () => {
      for (const tab of document.querySelectorAll('[data-tool]')) {
        tab.setAttribute('aria-pressed', String(tab === button));
        $(tab.dataset.tool).hidden = tab !== button;
      }
      $('left').scrollTop = 0;
    });
  }

  const panelButtons = document.querySelectorAll('.inspector-switch button');
  for (const button of panelButtons) {
    button.addEventListener('click', () => {
      for (const item of panelButtons) {
        const active = item === button;
        item.setAttribute('aria-pressed', String(active));
        $(item.dataset.panel).hidden = !active;
      }
      $('right').scrollTop = 0;
      if (button.dataset.panel === 'bindings') $('ph-filter').focus();
    });
  }
  $('btn-duplicate').addEventListener('click', duplicateSelected);
  $('btn-undo').addEventListener('click', () => stepHistory(-1));
  $('btn-redo').addEventListener('click', () => stepHistory(1));
  $('btn-image').addEventListener('click', () => $('file').click());
  $('file').addEventListener('change', e => { uploadFiles([...e.target.files]); e.target.value = ''; });
  $('btn-hero').addEventListener('click', openHeroDialog);
  $('btn-rect').addEventListener('click', newRect);
  $('btn-text').addEventListener('click', () => newText());
  $('btn-timer').addEventListener('click', () => newTimer());
  $('btn-draft-timer').addEventListener('click', () => newTimer(true));
  $('btn-arrow').addEventListener('click', () => addDraftElement('arrow'));
  $('btn-highlight').addEventListener('click', () => addDraftElement('rect'));
  $('btn-progress').addEventListener('click', () => addDraftElement('progress'));
  $('draft-elements').hidden = layer === 'event';
  for (const id of ['draft-scenario', 'preview-side', 'preview-slot']) {
    $(id).addEventListener('change', () => previewDraft());
  }
  $('preview-confirm').addEventListener('click', () => previewDraft(true));
  $('btn-ads').addEventListener('click', newAdLoop);
  $('btn-play').addEventListener('click', playAnimation);
  $('btn-cleanup').addEventListener('click', cleanupAssets);
  $('ph-filter').addEventListener('input', renderPlaceholders);

  $('hero-filter').addEventListener('input', renderHeroList);
  $('hero-close').addEventListener('click', closeHeroDialog);
  $('hero-dialog').addEventListener('click', e => { if (e.target.id === 'hero-dialog') closeHeroDialog(); });

  $('zoom').addEventListener('change', e => { zoom = e.target.value; applyZoom(); });
  $('chk-names').addEventListener('change', e => { showNames = e.target.checked; renderStage(); });
  $('chk-guides').addEventListener('change', e => $('wrap').classList.toggle('guides', e.target.checked));
  new ResizeObserver(applyZoom).observe($('viewport'));

  $('viewport').addEventListener('dragover', e => { e.preventDefault(); e.dataTransfer.dropEffect = 'copy'; });
  $('viewport').addEventListener('drop', e => {
    e.preventDefault();

    // A picture dragged from the "Images and videos" list: add that file, do not upload it again
    const raw = e.dataTransfer.getData('application/x-asset');
    if (raw) {
      try {
        const asset = JSON.parse(raw);
        const rect = $('wrap').getBoundingClientRect();
        useAsset(asset, { x: (e.clientX - rect.left) / scale, y: (e.clientY - rect.top) / scale });
      } catch { /* ignore a damaged drop */ }
      return;
    }

    // Files dragged from Explorer
    uploadFiles([...e.dataTransfer.files]);
  });

  window.addEventListener('keydown', e => {
    if (!ready) return;
    if ($('hero-dialog').open) {
      return;
    }
    if (e.ctrlKey && !e.altKey && e.key.toLowerCase() === 's' && window.chrome?.webview) {
      e.preventDefault();
      if (!e.repeat) window.chrome.webview.postMessage('save');
      return;
    }
    if (previewing) return;

    const tag = (e.target.tagName || '').toLowerCase();
    const typing = tag === 'input' || tag === 'textarea' || tag === 'select';

    if (e.ctrlKey && ['z', 'y'].includes(e.key.toLowerCase())) {
      if (!typing) { e.preventDefault(); stepHistory(e.shiftKey || e.key.toLowerCase() === 'y' ? 1 : -1); }
      return;
    }
    if (typing) return;

    if (e.ctrlKey && e.key.toLowerCase() === 'd') { e.preventDefault(); duplicateSelected(); return; }
    if (e.key === 'Delete' || e.key === 'Backspace') { e.preventDefault(); deleteSelected(); return; }

    const el = current();
    if (!el || !e.key.startsWith('Arrow')) return;
    e.preventDefault();
    const step = e.shiftKey ? 10 : 1;
    if (e.key === 'ArrowLeft') el.x -= step;
    if (e.key === 'ArrowRight') el.x += step;
    if (e.key === 'ArrowUp') el.y -= step;
    if (e.key === 'ArrowDown') el.y += step;
    patch(el);
    positionSelection();
    syncInputs();
    commit();
  });

  // ---------- What the app (WPF) asks for ----------
  window.editor = {
    getDesign: () => ready ? design : null,
    isDirty: () => ready && snapshot() !== savedSnapshot,
    markClean: saved => {
      savedSnapshot = saved;
      dirty = snapshot() !== saved;
      updateStatus();
      return !dirty;
    }
  };

  // ---------- Start ----------
  async function init() {
    $('app').inert = true;
    try {
      const [designResponse, sampleResponse, heroResponse] = await Promise.all([
        fetch('/api/overlays/' + encodeURIComponent(key), { cache: 'no-store' }),
        fetch('/api/dummydata', { cache: 'no-store' }),
        fetch('/api/heroes', { cache: 'no-store' })
      ]);
      if (designResponse.ok) {
        const saved = await designResponse.json();
        if (!saved || !Array.isArray(saved.elements) || saved.elements.some(el => !el || typeof el !== 'object'))
          throw new Error('The saved design contains invalid elements.');
        design = saved;
      } else if (designResponse.status !== 404) throw new Error('Overlay request failed (' + designResponse.status + ')');
      sample = sampleResponse.ok ? await sampleResponse.json() : {};
      heroes = heroResponse.ok ? await heroResponse.json() : [];
    } catch (err) {
      setStatus('Could not load this overlay. Reopen it from the overlay library. ' + err.message);
      $('app').inert = false;
      $('left').inert = $('right').inert = $('toolbar').inert = $('viewport').inert = true;
      return;
    }

    design.canvas = { ...design.canvas, w: 1920, h: 1080 };

    savedSnapshot = snapshot();
    history = [savedSnapshot];
    dirty = false;

    setupDuration();
    renderPlaceholders();
    await loadAssets();
    renderAll();
    applyZoom();
    ready = true;
    $('app').inert = false;
  }

  init();
})();
