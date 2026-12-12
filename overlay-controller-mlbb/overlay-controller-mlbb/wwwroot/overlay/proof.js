(() => {
  const frame = document.getElementById('frame');
  const message = document.getElementById('message');
  let request;
  let sample;
  let current;
  function fit() {
    frame.style.transform = 'scale(' + Math.min(innerWidth / 1920, innerHeight / 1080) + ')';
  }
  addEventListener('resize', fit);
  fit();

  async function show({key, id, data, scenario}) {
    if (key && data && current?.key === key && current?.id === id && frame.hasChildNodes()) {
      window.OverlayRenderer.applyData(frame, data);
      return;
    }
    current = {key, id};
    request?.abort();
    frame.replaceChildren();
    message.classList.remove('warning');
    if (!key) { message.textContent = 'No graphic selected'; return; }
    message.textContent = 'Loading preview…';
    request = new AbortController();
    const {signal} = request;
    try {
      const read = path => fetch(path, {signal, cache: 'no-store'});
      const response = await read('/api/overlays/' + encodeURIComponent(key));
      let html;
      if (response.ok) {
        const design = await response.json();
        if (design.elements.length) html = window.OverlayRenderer.designToHtml(design, {animate:false});
      } else if (response.status === 404) {
        let builtin = await read('/handcoded/' + encodeURIComponent(key) + '.html');
        if (builtin.status === 404 && /^kill\.\d+$/.test(key)) builtin = await read('/handcoded/kill.html');
        if (builtin.ok) html = await builtin.text();
        else if (builtin.status !== 404) throw Error('Preview unavailable.');
      } else throw Error('Preview unavailable.');
      if (signal.aborted) return;
      if (!html) { message.textContent = 'Empty canvas'; return; }
      if (!data && !sample) {
        const data = await read('/api/preview-data');
        if (!data.ok) throw Error('Preview data unavailable.');
        sample = await data.json();
      }
      if (signal.aborted) return;
      frame.innerHTML = html;
      const values = data || {...sample};
      for (const side of ['blue', 'red']) {
        if (scenario === 'Long names') {
          values[side + '.name'] = side === 'blue' ? 'Northern Highlands Esports Academy' : 'Southern Coast Championship Team';
          for (let slot = 1; slot <= 5; slot++) values[side + '.player' + slot + '.ign'] = 'ChampionshipPlayer' + slot;
        }
        if (scenario === 'Missing artwork') {
          for (const key of Object.keys(values)) if (/\.(logo|icon|splash|full)$/.test(key)) values[key] = '';
        }
      }
      if (scenario === 'Long names') {
        values['result.name'] = values['blue.name'];
        for (const prefix of ['event.player', 'mvp.player']) {
          values[prefix + '.ign'] = 'ChampionshipPlayer2026';
          values[prefix + '.team.name'] = values['red.name'];
        }
      }
      if (scenario === 'Blue draft' || scenario === 'Red draft') {
        const side = scenario === 'Blue draft' ? 'blue' : 'red';
        values['draft.side'] = side;
        values['draft.phase'] = 'pick';
        values['draft.turnId'] = scenario;
        values['draft.clock'] = 'running';
        values['draft.durationMs'] = '60000';
        values['draft.endMs'] = String(Date.now() + 60000);
        values['pick.blue.slot1.active'] = side === 'blue' ? '1' : '0';
        values['pick.red.slot1.active'] = side === 'red' ? '1' : '0';
        for (const asset of ['icon', 'splash', 'full', 'hero']) values['pick.' + side + '.slot1.' + asset] = '';
      }
      window.OverlayRenderer.applyData(frame, values);
      const clipped = [...frame.querySelectorAll('.dz-text')].some(text =>
        text.scrollWidth > text.clientWidth + 1 || text.scrollHeight > text.clientHeight + 1);
      message.classList.toggle('warning', !!scenario && clipped);
      message.textContent = scenario && clipped ? 'Text exceeds its box in this preview.' : '';
    } catch (error) {
      if (!signal.aborted) message.textContent = 'Preview unavailable.';
    }
  }
  window.chrome?.webview?.addEventListener('message', event => show(event.data));
})();