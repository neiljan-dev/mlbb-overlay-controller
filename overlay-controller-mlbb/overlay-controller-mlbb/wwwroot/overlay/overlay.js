(() => {
  'use strict';

  const params = new URLSearchParams(location.search);
  const rehearsal = params.get('mode') === 'rehearsal';
  const source = params.get('source');
  const preview = rehearsal || params.has('preview') || params.has('debug');
  const stage = document.getElementById('stage');
  const debugBox = document.getElementById('debug');
  const layers = {
    base: document.getElementById('layer-base'),
    event: document.getElementById('layer-event')
  };

  const shown = new Map();   // id -> { el, msg }   (everything currently on screen)
  const pending = new Map(); // Loads can be hidden or receive fresh match data before the template arrives.
  let syncing = null;
  let baseRequest = 0;
  let liveStats = null;

  // ?bg=1 gives a dark background and ?debug=1 shows the connection status (for testing in a browser)
  if (params.has('bg')) document.body.style.background = '#2b2f3a';
  if (preview) debugBox.hidden = false;

  function setDebug(text) {
    if (preview) debugBox.textContent = text;
  }

  if (!window.OverlayRenderer) {
    setDebug('renderer.js is missing (see wwwroot/overlay)');
    return;
  }
  const { designToHtml, applyData, applyText, playOut } = window.OverlayRenderer;

  // Scale the 1920x1080 canvas to the window (scale = 1 in a 1920x1080 OBS source)
  function fit() {
    const scale = Math.min(window.innerWidth / 1920, window.innerHeight / 1080);
    stage.style.transform = `scale(${scale})`;
  }
  window.addEventListener('resize', fit);
  fit();

  const escapeHtml = s => String(s).replace(/[&<>"']/g, c =>
    ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));

  // ---- Where an overlay comes from ----
  //   1) a design made in the editor   (/api/overlays/{key})
  //   2) a hand-coded file             (wwwroot/handcoded/{key}.html, kill.N falls back to kill.html)
  //   3) a temporary placeholder card
  async function loadTemplate(key) {
    try {
      const designResponse = await fetch(`/api/overlays/${encodeURIComponent(key)}`, { cache: 'no-store' });
      if (designResponse.ok) return designToHtml(await designResponse.json());
    } catch {
      // no design: try the hand-coded file
    }

    const names = [key];
    if (/^kill\.\d+$/.test(key)) names.push('kill');

    for (const name of names) {
      const response = await fetch(`/handcoded/${encodeURIComponent(name)}.html`, { cache: 'no-store' });
      if (response.ok) return response.text();
    }

    const error = new Error(`No overlay file found for "${key}"`);
    error.missing = true;
    throw error;
  }

  // Temporary card shown while an overlay has no design and no file (so you can test every button)
  function fallbackHtml(msg) {
    const data = msg.data || {};
    const prefixes = ['event.', 'mvp.', 'result.', 'score.', 'timer.'];
    const rows = Object.entries(data)
      .filter(([key, value]) => value && !String(value).startsWith('data:') && prefixes.some(p => key.startsWith(p)))
      .slice(0, 10)
      .map(([key, value]) => `<div>${escapeHtml(key)}: ${escapeHtml(value)}</div>`)
      .join('');
    const timer = data['timer.end'] ? '<div class="fb-timer" data-countdown="timer.end"></div>' : '';
    const layerClass = msg.layer === 'base' ? 'fb-base' : 'fb-event';

    return `<div class="fb ${layerClass}">
      <div class="fb-key">${escapeHtml(msg.key)}</div>
      ${timer}
      ${rows}
      <div class="fb-note">placeholder card: design "${escapeHtml(msg.key)}" in the editor or add wwwroot/handcoded/${escapeHtml(msg.key)}.html</div>
    </div>`;
  }

  async function show(msg) {
    receiveLiveStats(msg.liveStats);
    pending.set(msg.id, msg);
    const request = msg.layer === 'base' ? ++baseRequest : null;
    let html;
    try {
      html = await loadTemplate(msg.key);
    } catch (err) {
      if (preview && err.missing) html = fallbackHtml(msg);
      else if (!err.missing) {
        console.error(err);
        setDebug(err.message);
      }
    }
    if (pending.get(msg.id) !== msg) return;
    pending.delete(msg.id);
    if (request !== null && request !== baseRequest) return;

    // The base layer holds one overlay at a time: replace the old one
    if (msg.layer === 'base') {
      for (const [id, item] of [...shown]) {
        if (item.msg.layer === 'base') remove(id, html === undefined);
      }
    }
    if (html === undefined) { reportRender(msg, false); return; }

    const el = document.createElement('div');
    el.className = 'ov';
    el.innerHTML = html;

    // A design with entrance animations plays its own, so skip the default fade-in of the whole overlay
    if (el.querySelector('.da[style*="dzin-"]')) el.classList.add('ov-plain');

    applyData(el, currentData(msg));
    (layers[msg.layer] || layers.event).appendChild(el);
    shown.set(msg.id, { el, msg });
    if (source && !preview) requestAnimationFrame(() => {
      if (shown.has(msg.id)) reportRender(msg, true);
    });
  }

  function remove(id, instant) {
    const item = shown.get(id);
    pending.delete(id);
    if (!item) return;
    shown.delete(id);
    if (instant) { item.el.remove(); return; }

    // Exit animations of a design; without them, the default fade of the whole overlay
    const outMs = playOut(item.el);
    if (outMs > 0) {
      setTimeout(() => item.el.remove(), outMs + 80);
    } else {
      item.el.classList.add('leaving');
      setTimeout(() => item.el.remove(), 450);
    }
  }

  function hideAll(instant) {
    baseRequest++;
    pending.clear();
    if (instant) {
      shown.clear();
      // Include overlays already playing their exit animations.
      for (const layer of Object.values(layers)) layer.replaceChildren();
    } else {
      for (const id of [...shown.keys()]) remove(id);
    }
  }

  // ---- Connection to the app ----
  if (typeof signalR === 'undefined') {
    setDebug('signalr.min.js is missing (see wwwroot/lib)');
    return;
  }

  const connection = new signalR.HubConnectionBuilder()
    .withUrl(rehearsal ? '/hub?mode=rehearsal' : source && !preview
      ? '/hub?source=' + encodeURIComponent(source) : '/hub')
    .withAutomaticReconnect({ nextRetryDelayInMilliseconds: () => 2000 })
    .build();

  function reportRender(msg, rendered) {
    if (source && !preview) connection.invoke('ReportRender', msg.id, msg.layer, rendered).catch(() => {});
  }

  function currentData(msg) {
    return liveStats ? { ...msg.data, ...liveStats.data } : msg.data || {};
  }

  function receiveLiveStats(message) {
    if (!message?.data || !Number.isSafeInteger(message.version) ||
        (liveStats && message.version <= liveStats.version)) return;
    liveStats = message;
    for (const item of shown.values()) applyText(item.el, currentData(item.msg), true);
  }

  connection.on('LiveStats', receiveLiveStats);
  connection.on('Show', msg => show(msg));
  connection.on('Hide', id => {
    syncing?.hidden.add(id);
    remove(id);
  });
  connection.on('HideAll', () => hideAll(false));
  connection.on('Panic', () => hideAll(true));

  // The app sends new data (a hero was picked, a name changed...): refresh what is on screen
  connection.on('Update', data => {
    if (syncing) syncing.data = data;
    for (const msg of pending.values()) {
      if (msg.layer === 'base') msg.data = { ...msg.data, ...data };
    }
    for (const item of shown.values()) {
      if (item.msg.layer !== 'base') continue;
      Object.assign(item.msg.data, data);
      applyData(item.el, currentData(item.msg));
    }
  });

  // After (re)connecting, ask the app what should be on screen
  async function syncSnapshot() {
    hideAll(true);
    const request = baseRequest;
    const sync = { hidden: new Set(), data: {} };
    syncing = sync;
    try {
      const sentAt = Date.now();
      const snapshot = await connection.invoke('RequestSnapshot');
      receiveLiveStats(snapshot?.liveStats);
      if (Number.isFinite(snapshot?.serverNowMs) && syncing === sync) {
        window.OverlayRenderer.setClockOffset(snapshot.serverNowMs - (sentAt + Date.now()) / 2);
      }
      const base = snapshot?.base;
      if (base && request === baseRequest && !sync.hidden.has(base.id)) {
        base.data = { ...base.data, ...sync.data };
        await show(base);
      }
      setDebug('connected');
    } catch (err) {
      setDebug('snapshot failed: ' + err);
    } finally {
      if (syncing === sync) syncing = null;
    }
  }

  async function start() {
    try {
      liveStats = null;
      await connection.start();
      await syncSnapshot();
    } catch (err) {
      setDebug('waiting for the app...');
      setTimeout(start, 2000);
    }
  }

  connection.onreconnecting(() => {
    // The next connection may be to a restarted server.
    liveStats = null;
    setDebug('reconnecting...');
  });
  connection.onreconnected(syncSnapshot);
  connection.onclose(() => { setDebug('disconnected'); setTimeout(start, 2000); });

  setDebug('connecting...');
  start();
})();
