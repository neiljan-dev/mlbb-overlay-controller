const { test } = require('node:test');
const assert = require('node:assert/strict');
const { readFileSync } = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

const script = name => readFileSync(path.join(__dirname, '../overlay-controller-mlbb/wwwroot', name), 'utf8');

function deferred() {
  let resolve;
  const promise = new Promise(done => { resolve = done; });
  return { promise, resolve };
}

// Deliver real renderer messages in an order that is difficult to reproduce with a local disk cache.
async function browserSource(search = "") {
  const receipts = [];
  const frames = [];
  let url;
  const handlers = new Map();
  const calls = new Map();
  const snapshot = deferred();
  const layers = new Map();
  function element() {
    return {
      style: {}, children: [], classList: { add() {} }, querySelector() { return null; },
      replaceChildren() { this.children = []; }, appendChild(el) { this.children.push(el); }
    };
  }
  const connection = {
    on: (type, callback) => handlers.set(type, callback),
    onreconnecting() {}, onreconnected() {}, onclose() {},
    start: async () => {}, invoke: (method, ...args) => {
      if (method === "RequestSnapshot") return snapshot.promise;
      receipts.push([method, ...args]);
      return Promise.resolve();
    }
  };
  class HubConnectionBuilder {
    withUrl(value) { url = value; return this; }
    withAutomaticReconnect() { return this; }
    build() { return connection; }
  }
  vm.runInNewContext(script('overlay/overlay.js'), {
    signalR: { HubConnectionBuilder }, URLSearchParams, location: { search }, requestAnimationFrame: fn => frames.push(fn),
    console, setTimeout, document: {
      getElementById(id) { if (!layers.has(id)) layers.set(id, element()); return layers.get(id); },
      createElement: element
    },
    window: {
      innerWidth: 1920, innerHeight: 1080, addEventListener() {},
      OverlayRenderer: {
        designToHtml: () => '<div></div>',
        applyData: (el, data) => { el.data = { ...data }; },
        applyText: (el, data, liveOnly) => {
          assert.equal(liveOnly, true);
          el.data = { ...data };
        }
      }
    },
    fetch(url) {
      const response = deferred();
      calls.set(url, response);
      return response.promise;
    }
  });
  await new Promise(setImmediate);
  return {
    send: (name, payload) => handlers.get(name)(payload),
    template: key => calls.get('/api/overlays/' + key).resolve({ ok: true, json: async () => ({}) }),
    visible: layer => layers.get('layer-' + layer).children,
    snapshot, receipts, url, paint: () => frames.splice(0).forEach(fn => fn())
  };
}

test('draft edits received while a base template loads reach the first frame', async () => {
  const source = await browserSource();
  const show = source.send('Show', { id: 'draft', key: 'draft.ov', layer: 'base', data: { pick: 'previous' } });
  source.send('Update', { pick: 'Layla' });
  source.template('draft.ov');
  await show;
  assert.equal(source.visible('base')[0].data.pick, 'Layla');
});

test('panic and hide cancel outstanding template loads', async () => {
  for (const action of ['Panic', 'Hide', 'HideAll']) {
    const source = await browserSource();
    const show = source.send('Show', { id: 'event', key: 'kill.2', layer: 'event', data: {} });
    source.send(action, 'event');
    source.template('kill.2');
    await show;
    assert.equal(source.visible('event').length, 0, action);
  }
});

test('a reconnect snapshot cannot replace newer broadcasts', async () => {
  const source = await browserSource();
  const show = source.send('Show', { id: 'live', key: 'ingame.ov', layer: 'base', data: { game: 2 } });
  source.template('ingame.ov');
  await show;
  source.snapshot.resolve({ base: { id: 'old', key: 'draft.ov', layer: 'base', data: {} } });
  await new Promise(setImmediate);
  assert.equal(source.visible('base').length, 1);
  assert.equal(source.visible('base')[0].data.game, 2);
});

test('live stats survive a browser refresh and update an existing layer in place', async () => {
  const source = await browserSource();
  source.snapshot.resolve({
    base: { id: 'stats', key: 'ingame.ov', layer: 'base', data: { 'score.blue': '12' } },
    liveStats: { version: 2, data: { 'live.blue.gold': '36.4k' } }
  });
  await new Promise(setImmediate);
  source.template('ingame.ov');
  await new Promise(setImmediate);
  const [layer] = source.visible('base');
  assert.equal(layer.data['live.blue.gold'], '36.4k');
  source.send('LiveStats', { version: 3, data: { 'live.blue.gold': '37.1k' } });
  source.send('LiveStats', { version: 2, data: { 'live.blue.gold': '36.4k' } });
  assert.equal(source.visible('base')[0], layer);
  assert.equal(layer.data['live.blue.gold'], '37.1k');
  assert.equal(layer.data['score.blue'], '12');
});

test('a live update during template loading takes precedence for base and event text', async () => {
  for (const layer of ['base', 'event']) {
    const source = await browserSource();
    const show = source.send('Show', {
      id: 'stats', key: 'stats.ov', layer, data: {},
      liveStats: { version: 1, data: { 'live.blue.slot1.kda': '0/0/0' } }
    });
    source.send('LiveStats', { version: 2, data: { 'live.blue.slot1.kda': '5/2/7' } });
    source.template('stats.ov');
    await show;
    assert.equal(source.visible(layer)[0].data['live.blue.slot1.kda'], '5/2/7');
  }
});

test('live text refreshes templates that mix stats and old bindings without touching other elements', () => {
  const window = {};
  vm.runInNewContext(script('overlay/renderer.js'), { window });
  const gold = { dataset: { tpl: 'BLUE {live.blue.gold} · {blue.name}' }, style: { color: '#abcd12' } };
  const kda = { dataset: { bind: 'live.blue.slot1.kda' } };
  const score = { dataset: { bind: 'score.blue' }, textContent: '12' };
  const root = {
    querySelectorAll(selector) {
      assert.ok(['[data-tpl]', '[data-bind]'].includes(selector));
      return selector === '[data-tpl]' ? [gold] : [kda, score];
    }
  };
  window.OverlayRenderer.applyText(root, {
    'live.blue.gold': '36.4k', 'blue.name': 'Aster', 'live.blue.slot1.kda': '0/0/0', 'score.blue': '14'
  }, true);
  assert.equal(gold.textContent, 'BLUE 36.4k · Aster');
  assert.equal(gold.style.color, '#abcd12');
  assert.equal(kda.textContent, '0/0/0');
  assert.equal(score.textContent, '12');
});

test('only the named output acknowledges graphics that survive until paint', async () => {
  for (const [search, expectedUrl, reported] of [
    ['?source=Program', '/hub?source=Program', true],
    ['?source=Program&preview=1', '/hub', false],
    ['?source=Program&mode=rehearsal', '/hub?mode=rehearsal', false]
  ]) {
    const source = await browserSource(search);
    assert.equal(source.url, expectedUrl);
    const cancelled = source.send('Show', { id: 'cancelled', key: 'draft.ov', layer: 'base', data: {} });
    source.template('draft.ov');
    await cancelled;
    source.send('Panic');
    source.paint();
    assert.deepEqual(source.receipts, []);

    const shown = source.send('Show', { id: 'live', key: 'draft.ov', layer: 'base', data: {} });
    source.template('draft.ov');
    await shown;
    assert.deepEqual(source.receipts, []);
    source.paint();
    assert.deepEqual(source.receipts, reported ? [['ReportRender', 'live', 'base', true]] : []);
  }
});

test('idle scenes have no running clock and removed countdowns release it', () => {
  let tick = null;
  const window = {};
  vm.runInNewContext(script('overlay/renderer.js'), {
    window, setInterval(fn) { tick = fn; return 1; }, clearInterval() { tick = null; }
  });
  const timer = { dataset: { countdown: 'end' }, isConnected: true };
  let timers = [];
  const root = { querySelectorAll: selector => selector === '[data-countdown]' ? timers : [] };
  window.OverlayRenderer.applyData(root, {});
  assert.equal(tick, null);
  timers = [timer];
  window.OverlayRenderer.applyData(root, { end: Date.now() + 120000 });
  assert.match(timer.textContent, /^0[12]:\d\d$/);
  timer.isConnected = false;
  tick();
  assert.equal(tick, null);
});

test('a damaged stored score cannot advance a team', () => {
  const rounds = vm.runInNewContext(script('tournament/format.js') + '\nplayoffRounds');
  const bracket = { teams: ['A','B','C'], seeds: [0,1,2], playoffScores: {} };
  assert.equal(rounds(bracket)[0][0].winner, 0);
  for (const score of [[2,2],[-1,2],[3],[1,1000],['3','1']]) {
    bracket.playoffScores['0-1'] = { a: 1, b: 2, score };
    assert.equal(rounds(bracket)[0][1].winner, undefined);
  }
  bracket.playoffScores['0-1'] = { a: 1, b: 2, score: [3,1] };
  assert.equal(rounds(bracket)[0][1].winner, 1);
});

for (const key of ['ban.red.slot1.icon', 'pick.blue.slot1.splash', 'pick.red.slot5.icon']) {
  test(key + ' restores the layout fit when its framing is cleared', () => {
    const window = {};
    vm.runInNewContext(script('overlay/renderer.js'), { window });
    const icon = { dataset: { src: key }, style: { objectFit: 'contain' }, removeAttribute() {} };
    const root = { querySelectorAll: selector => selector === '[data-src]' ? [icon] : [] };
    window.OverlayRenderer.applyData(root, { [key + '.frame']: '25,75,2,cover' });
    assert.equal(icon.style.objectFit, 'cover');
    assert.equal(icon.style.objectPosition, '25% 75%');
    assert.equal(icon.style.scale, '2');
    window.OverlayRenderer.applyData(root, {});
    assert.equal(icon.style.objectFit, 'contain');
    assert.equal(icon.style.objectPosition, '');
    assert.equal(icon.style.scale, '');
  });
}

test('a double pick highlights each empty active slot independently', () => {
  const window = {};
  vm.runInNewContext(script('overlay/renderer.js'), { window });
  const slots = ['1', '2'].map(pickSlot => ({
    dataset: { draftPhase: 'pick', sideFilter: 'red', pickSlot },
    hidden: true, querySelector: () => null, querySelectorAll: () => []
  }));
  const root = { querySelectorAll: selector => selector === '[data-draft-phase]' ? slots : [] };
  const data = { 'draft.turnId': 'turn1', 'draft.phase': 'pick', 'draft.side': 'red',
    'pick.red.slot1.active': '1', 'pick.red.slot2.active': '1' };
  window.OverlayRenderer.applyData(root, data);
  assert.deepEqual(slots.map(slot => slot.hidden), [false, false]);
  data['pick.red.slot1.active'] = '0';
  window.OverlayRenderer.applyData(root, data);
  assert.deepEqual(slots.map(slot => slot.hidden), [true, false]);
  data['draft.phase'] = 'complete';
  window.OverlayRenderer.applyData(root, data);
  assert.ok(slots.every(slot => slot.hidden));
});

test('draft digits and bar share a deadline, freeze on pause and clear on completion', () => {
  const window = {};
  let now = 100000;
  let tick;
  vm.runInNewContext(script('overlay/renderer.js'), {
    window, Date: { now: () => now }, setInterval(fn) { tick = fn; return 1; }, clearInterval() { tick = null; }
  });
  const timer = { dataset: { countdown: 'draft.endMs' }, isConnected: true };
  const bar = { dataset: { countdown: 'draft.endMs', progress: '1' }, style: {}, isConnected: true };
  const root = { querySelectorAll: selector => selector === '[data-countdown]' ? [timer, bar] : [] };
  const data = { 'draft.phase': 'ban', 'draft.clock': 'running', 'draft.endMs': '105000', 'draft.durationMs': '10000' };
  window.OverlayRenderer.applyData(root, data);
  assert.equal(timer.textContent, '00:05');
  assert.equal(bar.style.transform, 'scaleX(0.5)');
  now += 1000;
  tick();
  assert.equal(timer.textContent, '00:04');
  Object.assign(data, { 'draft.clock': 'paused', 'draft.remainingMs': '4000', 'draft.endMs': '' });
  window.OverlayRenderer.applyData(root, data);
  now += 20000;
  tick();
  assert.equal(tick, null);
  assert.equal(timer.textContent, '00:04');
  assert.equal(bar.style.transform, 'scaleX(0.4)');
  window.OverlayRenderer.applyData(root, { 'draft.phase': 'complete' });
  assert.equal(timer.textContent, '');
  assert.equal(bar.style.transform, 'scaleX(0)');
});

test('a broadcast result stays attached to the original bracket fixture and participants', () => {
  const resultForFixture = vm.runInNewContext(script('tournament/format.js') + '\nresultForFixture');
  const series = { fixture: { bracketId: 'original', key: '1-0', firstId: 2, secondId: 0 }, firstScore: 3, secondScore: 1 };
  const fixture = { key: '1-0', a: 2, b: 0 };
  assert.deepEqual(Array.from(resultForFixture({id: 'original'}, fixture, series)), [3, 1]);
  assert.equal(resultForFixture({id: 'replacement'}, fixture, series), null);
  assert.equal(resultForFixture({id: 'original'}, {...fixture, b: 1}, series), null);
  assert.equal(resultForFixture({id: 'original'}, fixture, {...series, firstScore: 1}), null);
});
