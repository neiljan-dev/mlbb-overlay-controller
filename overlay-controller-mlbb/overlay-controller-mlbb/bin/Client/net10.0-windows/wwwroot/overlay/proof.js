(() => {
  const frame = document.getElementById('frame');
  const message = document.getElementById('message');
  let request;
  let sample;
  function fit() {
    frame.style.transform = 'scale(' + Math.min(innerWidth / 1920, innerHeight / 1080) + ')';
  }
  addEventListener('resize', fit);
  fit();

  async function show(key) {
    request?.abort();
    frame.replaceChildren();
    if (!key) { message.textContent = 'Select an overlay'; return; }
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
      if (!sample) {
        const data = await read('/api/preview-data');
        if (!data.ok) throw Error('Preview data unavailable.');
        sample = await data.json();
      }
      if (signal.aborted) return;
      frame.innerHTML = html;
      window.OverlayRenderer.applyData(frame, sample);
      message.textContent = '';
    } catch (error) {
      if (!signal.aborted) message.textContent = 'Preview unavailable.';
    }
  }
  window.chrome?.webview?.addEventListener('message', event => show(event.data));
})();