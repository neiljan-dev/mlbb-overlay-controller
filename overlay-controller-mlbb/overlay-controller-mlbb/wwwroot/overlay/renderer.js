// Turns a design (JSON from the editor) into HTML, fills placeholders, plays exit animations
// and runs timers and looping ads. Used by the overlay page (OBS) and by the editor.
(() => {
  'use strict';

  const esc = s => String(s ?? '').replace(/[&<>"']/g, c =>
    ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));

  const num = (value, fallback) => (typeof value === 'number' && isFinite(value) ? value : fallback);

  // Animation and transition names are letters only (they become CSS names like dzin-slideLeft)
  const word = s => (/^[A-Za-z]+$/.test(s || '') ? s : '');

  const EASING = { bounce: 'cubic-bezier(0.34, 1.56, 0.64, 1)' };
  const ease = (name, fallback) => EASING[name] || (/^[a-z-]+$/.test(name || '') ? name : fallback);

  function rgba(hex, alpha) {
    const m = /^#?([0-9a-f]{6})$/i.exec(hex || '');
    if (!m) return hex || 'transparent';
    const n = parseInt(m[1], 16);
    return `rgba(${(n >> 16) & 255}, ${(n >> 8) & 255}, ${n & 255}, ${alpha})`;
  }

  // Outer frame: position, size, rotation, opacity (never animated)
  function frameStyle(el) {
    const s = [
      `left:${num(el.x, 0)}px`, `top:${num(el.y, 0)}px`,
      `width:${num(el.w, 100)}px`, `height:${num(el.h, 100)}px`,
      `opacity:${num(el.opacity, 1)}`
    ];
    if (el.rotation) s.push(`transform:rotate(${num(el.rotation, 0)}deg)`);
    return s.join(';');
  }

  // Visual box: background, corners, border
  function visualStyle(el) {
    const s = [];
    if (el.type === 'rect') s.push(`background:${esc(rgba(el.fill || '#1f2430', num(el.fillAlpha, 1)))}`);
    if (el.radius) s.push(`border-radius:${num(el.radius, 0)}px`);
    if (el.borderWidth) s.push(`border:${num(el.borderWidth, 0)}px solid ${esc(el.borderColor || '#ffffff')}`);
    return s.join(';');
  }

  function textStyle(el) {
    const align = el.align || 'center';
    const valign = el.valign || 'middle';
    const justify = { left: 'flex-start', center: 'center', right: 'flex-end' }[align] || 'center';
    const items = { top: 'flex-start', middle: 'center', bottom: 'flex-end' }[valign] || 'center';

    const style = [
      `font-family:${esc(el.fontFamily || 'Segoe UI')}, Arial, sans-serif`,
      `font-size:${num(el.fontSize, 40)}px`,
      `color:${esc(el.color || '#ffffff')}`,
      `font-weight:${el.bold ? 800 : 400}`,
      `font-style:${el.italic ? 'italic' : 'normal'}`,
      `text-align:${esc(align)}`,
      `justify-content:${justify}`,
      `align-items:${items}`,
      `letter-spacing:${num(el.letterSpacing, 0)}px`
    ];
    if (el.uppercase) style.push('text-transform:uppercase');
    if (el.shadow) style.push('text-shadow:0 2px 10px rgba(0,0,0,0.75)');
    return style.join(';');
  }

  function textHtml(el, showNames, isTimer) {
    const style = textStyle(el);

    if (isTimer) {
      // data-countdown="timer.end": applyData() / the timer tick show mm:ss
      return showNames
        ? `<div class="dz-text" style="${style}">00:00 (timer)</div>`
        : `<div class="dz-text" data-countdown="${el.timerSource === 'draft' ? 'draft.endMs' : 'timer.end'}" style="${style}"></div>`;
    }

    // data-tpl = a text with {placeholders}; applyData() fills it
    const tpl = showNames ? '' : ` data-tpl="${esc(el.text ?? '')}"`;
    const content = showNames ? esc(el.text ?? '') : '';
    return `<div class="dz-text"${tpl} style="${style}">${content}</div>`;
  }

  // Looping ads: several images/videos shown one after another (runs in updateAds below)
  function adLoopHtml(el, opts) {
    const animating = !(opts && opts.animate === false);
    const items = Array.isArray(el.items) ? el.items.filter(i => i && i.src) : [];

    if (!items.length) {
      return animating ? '' : '<div class="dz-ph">Looping ads: click images or videos in the list on the left to add them</div>';
    }

    const fit = esc(el.fit || 'contain');
    const transition = word(el.transition) || 'fade';
    const seconds = items.map(i => Math.max(1, num(i.seconds, 5)));

    const body = items.map((item, i) => {
      const media = item.kind === 'video'
        ? `<video src="${esc(item.src)}" muted playsinline loop preload="auto" style="object-fit:${fit}"></video>`
        : `<img src="${esc(item.src)}" alt="" draggable="false" style="object-fit:${fit}">`;
      return `<div class="ad-item${i === 0 ? ' active' : ''}">${media}</div>`;
    }).join('');

    return `<div class="dz-ads" data-ad-seconds="${seconds.join(',')}" data-ad-t="${transition}"` +
           `${animating ? '' : ' data-static="1"'} style="--tms:${num(el.transitionMs, 600)}ms">${body}</div>`;
  }

  function elementHtml(el, opts) {
    const showNames = !!(opts && opts.showNames);
    const animating = !(opts && opts.animate === false);

    switch (el.type) {
      case 'image':
        return `<img src="${esc(el.src)}" alt="" draggable="false" style="object-fit:${esc(el.fit || 'contain')}">`;
      case 'placeholderImage':
        return showNames
          ? `<div class="dz-ph">${esc(el.bind)}</div>`
          : `<img data-src="${esc(el.bind)}" alt="" draggable="false" style="object-fit:${esc(el.fit || 'cover')}">`;
      case 'video':
        const playback = animating && ['ban', 'pick', 'draft'].includes(el.trigger?.phase)
          ? ' data-turn-video preload="metadata"' : animating ? ' autoplay' : ' preload="metadata"';
        return `<video src="${esc(el.src)}" muted playsinline${el.loop === false ? '' : ' loop'}` +
               `${playback} style="object-fit:${esc(el.fit || 'contain')}"></video>`;
      case 'text':
        return textHtml(el, showNames, false);
      case 'timer':
        return textHtml(el, showNames, true);
      case 'arrow':
        return `<div class="dz-arrow" style="background:${esc(el.color || '#ffffff')}"></div>`;
      case 'progress':
        return `<div class="dz-track" style="background:${esc(el.backgroundColor || '#404040')}">` +
               `<div class="dz-fill" data-countdown="draft.endMs" data-progress="1" style="background:${esc(el.color || '#ffffff')}"></div></div>`;
      case 'adLoop':
        return adLoopHtml(el, opts);
      default:
        return '';   // "rect" is drawn by the visual box itself
    }
  }

  // ---- Animations ----
  function inStyle(cfg) {
    const preset = word(cfg.preset);
    if (!preset) return '';
    return `animation:dzin-${preset} ${num(cfg.ms, 500)}ms ${ease(cfg.easing, 'ease-out')} ${num(cfg.delay, 0)}ms backwards`;
  }

  // A loop starts when the entrance is finished
  function loopStyle(cfg, inCfg) {
    const preset = word(cfg.preset);
    if (!preset) return '';
    const start = inCfg && word(inCfg.preset) ? num(inCfg.ms, 500) + num(inCfg.delay, 0) : 0;
    const easing = preset === 'spin' ? 'linear' : 'ease-in-out';
    const count = Math.max(0, Math.floor(num(cfg.count, 0))) || 'infinite';
    return `animation:dzloop-${preset} ${num(cfg.ms, 1500)}ms ${easing} ${start}ms ${count}`;
  }

  // .da = entrance and exit, .dl = loop, so the two never fight over the same CSS property
  function wrapAnimation(el, visualHtml, opts) {
    const anim = opts && opts.animate === false ? null : el.anim;
    const intro = anim && anim.in ? inStyle(anim.in) : '';
    const loop = anim && anim.loop ? loopStyle(anim.loop, anim.in) : '';

    let out = '';
    if (anim && anim.out && word(anim.out.preset)) {
      out = ` data-out="${word(anim.out.preset)}" data-out-ms="${num(anim.out.ms, 400)}"` +
            ` data-out-delay="${num(anim.out.delay, 0)}" data-out-ease="${esc(ease(anim.out.easing, 'ease-in'))}"`;
    }

    return `<div class="da"${out}${intro ? ` style="${intro}"` : ''}>` +
           `<div class="dl"${loop ? ` style="${loop}"` : ''}>${visualHtml}</div></div>`;
  }

  // The whole design as HTML. Later elements are in front of earlier ones.
  // opts.animate === false -> no animations, ads and videos stay still (the editor while you work)
  function designToHtml(design, opts) {
    const items = ((design && design.elements) || []).map(el => {
      const visual = `<div class="db" style="${visualStyle(el)}">${elementHtml(el, opts)}</div>`;
      const rule = el.trigger;
      let attrs = '';
      if (rule && ['ban', 'pick', 'draft'].includes(rule.phase) && opts?.animate !== false) {
        attrs = ` data-draft-phase="${rule.phase}" hidden`;
        if (rule.side) attrs += ` data-side-filter="${esc(rule.side)}"`;
        if (rule.slot) attrs += ` data-pick-slot="${esc(rule.slot)}"`;
        if (rule.mirror) attrs += ` data-mirror="${rule.blueDirection === 'right' ? 'right' : 'left'}"`;
      }
      return `<div class="de de-${esc(el.type)}" data-id="${esc(el.id)}"${attrs} style="${frameStyle(el)}">` +
             `${wrapAnimation(el, visual, opts)}</div>`;
    });
    return `<div class="dz">${items.join('')}</div>`;
  }

  // Starts the exit animations inside root. Returns how long they take in ms (0 = the design has none).
  function playOut(root) {
    const nodes = [...root.querySelectorAll('.da')].filter(node => !node.closest('[data-draft-phase][hidden]'));
    const withOut = nodes.filter(n => n.dataset.out);
    if (!withOut.length) return 0;

    const total = n => (Number(n.dataset.outMs) || 0) + (Number(n.dataset.outDelay) || 0);
    const longest = Math.max(...withOut.map(total));
    const FADE = 250;

    nodes.forEach(n => {
      if (n.dataset.out) {
        n.style.animation = `dzout-${n.dataset.out} ${Number(n.dataset.outMs) || 400}ms ` +
                            `${n.dataset.outEase || 'ease-in'} ${Number(n.dataset.outDelay) || 0}ms both`;
      } else {
        // elements without an exit animation fade out at the end
        n.style.animation = `dzout-fade ${FADE}ms ease-in ${Math.max(0, longest - FADE)}ms both`;
      }
    });
    return longest;
  }

  // ---- Placeholders ----
  //   data-bind="blue.name"                    -> text
  //   data-tpl="GAME {series.game}"            -> text with several placeholders
  //   data-src="blue.logo"                     -> image (hidden when empty, fades in when it changes)
  //   data-show="ban.blue.slot4.show"          -> element shown only if the value is not empty or "0"
  //   data-attr="side=event.player.team.side"  -> sets data-side="blue" (several: "a=x;b=y")
  //   data-countdown="timer.end"               -> mm:ss counting down to that end time
  const countdowns = new Set();
  const adLoops = new Set();
  let clock = null;
  let clockOffset = 0;

  function setClockOffset(ms) {
    clockOffset = Number.isFinite(ms) ? ms : 0;
    updateCountdowns();
  }

  const draftLayers = new WeakMap();
  function updateDraftLayer(layer, data) {
    const rule = layer.dataset;
    const phase = data['draft.phase'];
    const side = data['draft.side'];
    const slotActive = !rule.pickSlot || (rule.sideFilter && phase === 'pick' &&
      data[`pick.${rule.sideFilter}.slot${rule.pickSlot}.active`] === '1');
    const active = (phase === 'ban' || phase === 'pick') &&
      (rule.draftPhase === 'draft' || rule.draftPhase === phase) &&
      (!rule.sideFilter || rule.sideFilter === side) && slotActive;
    const key = active ? [phase, side, data['draft.turnId']].join('/') : '';
    const previous = draftLayers.get(layer);
    if (previous?.key === key) return;
    if (previous?.timeout) clearTimeout(previous.timeout);
    const state = { key };
    draftLayers.set(layer, state);
    if (active) {
      delete rule.draftExiting;
      // A display change restarts the configured entrance and loop even on adjacent same-side turns.
      layer.hidden = true;
      void layer.offsetWidth;
      const entrance = layer.querySelector('.da');
      if (entrance && previous?.intro !== undefined) entrance.style.animation = previous.intro;
      state.intro = entrance?.style.animation;
      if (rule.mirror) layer.classList.toggle('dz-mirrored', (side === 'blue') === (rule.mirror === 'left'));
      layer.hidden = false;
      layer.querySelectorAll('video[data-turn-video]').forEach(video => {
        try { video.currentTime = 0; } catch { /* metadata is still loading */ }
        video.play().catch(() => {});
      });
      return;
    }
    state.intro = previous?.intro;
    rule.draftExiting = '1';
    layer.querySelectorAll('video').forEach(video => video.pause());
    layer.querySelectorAll('.dz-ads').forEach(box => {
      adLoops.delete(box);
      delete box.dataset.adStart;
      delete box._ad;
    });
    const duration = previous?.key ? playOut(layer) : 0;
    if (duration) {
      state.timeout = setTimeout(() => { layer.hidden = true; }, duration);
    } else layer.hidden = true;
  }

  function applyText(root, data, liveOnly = false) {
    const setText = (el, value) => { if (el.textContent !== value) el.textContent = value; };
    root.querySelectorAll('[data-bind]').forEach(el => {
      if (!liveOnly || el.dataset.bind.startsWith('live.')) setText(el, data[el.dataset.bind] ?? '');
    });
    root.querySelectorAll('[data-tpl]').forEach(el => {
      if (!liveOnly || /\{\s*live\./.test(el.dataset.tpl))
        setText(el, el.dataset.tpl.replace(/\{([^{}]+)\}/g, (m, key) => data[key.trim()] ?? ''));
    });
  }

  function applyData(root, data) {
    root.querySelectorAll('[data-draft-phase]').forEach(layer => updateDraftLayer(layer, data));
    applyText(root, data);
    root.querySelectorAll('[data-src]').forEach(el => {
      const value = data[el.dataset.src] || '';
      if (/^pick\.(blue|red)\.slot\d+\.(icon|splash)$|^ban\.(blue|red)\.slot\d+\.icon$/.test(el.dataset.src)) {
        const frame = data[el.dataset.src + '.frame'] || '';
        if (frame !== (el.dataset.currentFrame || '')) {
          if (el.dataset.originalFit === undefined) el.dataset.originalFit = el.style.objectFit;
          el.dataset.currentFrame = frame;
          const [x, y, zoom, fit] = frame.split(',');
          const bounded = (value, min, max, fallback) => Number.isFinite(Number(value))
            ? Math.min(max, Math.max(min, Number(value))) : fallback;
          const anchor = bounded(x, 0, 100, 50) + '% ' + bounded(y, 0, 100, 50) + '%';
          el.style.objectFit = frame ? (fit === 'contain' ? 'contain' : 'cover') : el.dataset.originalFit;
          el.style.objectPosition = frame ? anchor : '';
          el.style.transformOrigin = frame ? anchor : '';
          el.style.scale = frame ? String(bounded(zoom, 1, 4, 1)) : '';
        }
      }
      if (value) {
        el.onerror = () => { el.style.visibility = 'hidden'; };
        if (el.getAttribute('src') !== value) {
          el.src = value;
          el.classList.remove('changed');     // restart the fade-in
          void el.offsetWidth;
          el.classList.add('changed');
        }
        el.style.visibility = 'visible';
      } else {
        el.removeAttribute('src');
        el.style.visibility = 'hidden';
      }
    });

    root.querySelectorAll('[data-show]').forEach(el => {
      const value = data[el.dataset.show];
      el.style.display = value && value !== '0' ? '' : 'none';
    });

    root.querySelectorAll('[data-attr]').forEach(el => {
      el.dataset.attr.split(';').forEach(pair => {
        const [name, key] = pair.split('=');
        if (name && key) el.setAttribute('data-' + name.trim(), data[key.trim()] ?? '');
      });
    });

    root.querySelectorAll('[data-countdown]').forEach(el => {
      const draft = el.dataset.countdown === 'draft.endMs';
      const hasTurn = data['draft.phase'] === 'pick' || data['draft.phase'] === 'ban';
      const running = !draft || (hasTurn && data['draft.clock'] === 'running');
      const paused = draft && hasTurn && data['draft.clock'] === 'paused';
      el.dataset.endMs = running ? data[el.dataset.countdown] || '' : '';
      el.dataset.frozenMs = paused ? String(Number(data['draft.remainingMs']) || 0) : '';
      if (draft) el.dataset.durationMs = data['draft.durationMs'] || '';
      renderCountdown(el, Date.now() + clockOffset);
    });
    root.querySelectorAll('.dz-ads:not([data-static])').forEach(box => {
      const layer = box.closest('[data-draft-phase]');
      if (!layer || draftLayers.get(layer)?.key) adLoops.add(box);
    });
    if (clock === null && (countdowns.size || adLoops.size)) {
      clock = setInterval(() => {
        updateCountdowns();
        updateAds();
        if (!countdowns.size && !adLoops.size) {
          clearInterval(clock);
          clock = null;
        }
      }, 200);
    }
  }

  // ---- Countdown timers (ads) ----
  function formatRemaining(ms) {
    const total = Math.max(0, Math.ceil(ms / 1000));
    const minutes = Math.floor(total / 60);
    const seconds = total % 60;
    return String(minutes).padStart(2, '0') + ':' + String(seconds).padStart(2, '0');
  }

  function renderCountdown(el, now) {
    const end = Number(el.dataset.endMs);
    const remaining = end ? end - now : el.dataset.frozenMs === '' ? null : Number(el.dataset.frozenMs);
    if (el.dataset.progress) {
      const fraction = remaining / Number(el.dataset.durationMs);
      el.style.transform = `scaleX(${Number.isFinite(fraction) ? Math.min(1, Math.max(0, fraction)) : 0})`;
    } else {
      const text = remaining == null ? '' : formatRemaining(remaining);
      if (el.textContent !== text) el.textContent = text;
    }
    if (end > now) countdowns.add(el);
    else countdowns.delete(el);
  }

  function updateCountdowns() {
    const now = Date.now() + clockOffset;
    for (const el of countdowns) {
      if (el.isConnected) renderCountdown(el, now);
      else countdowns.delete(el);
    }
  }

  // ---- Looping ads ----
  function startVideo(item) {
    const video = item && item.querySelector('video');
    if (!video) return;
    try { video.currentTime = 0; } catch { /* not ready yet */ }
    video.play().catch(() => {});
  }

  // Works out which ad is on from the time since the loop appeared (so there are no timers to clean up)
  function updateAds() {
    const now = Date.now();
    adLoops.forEach(box => {
      if (!box.isConnected) { adLoops.delete(box); return; }
      const items = [...box.querySelectorAll(':scope > .ad-item')];
      if (!items.length) { adLoops.delete(box); return; }

      if (items.length === 1) {
        adLoops.delete(box);
        if (box._ad === undefined) { box._ad = 0; startVideo(items[0]); }
        return;
      }

      const seconds = (box.dataset.adSeconds || '').split(',').map(Number).map(s => (s > 0 ? s : 5));
      const total = seconds.reduce((a, b) => a + b, 0) * 1000;
      if (!total) return;
      if (!box.dataset.adStart) box.dataset.adStart = String(now);

      let t = (now - Number(box.dataset.adStart)) % total;
      let index = 0;
      for (let i = 0; i < seconds.length; i++) {
        if (t < seconds[i] * 1000) { index = i; break; }
        t -= seconds[i] * 1000;
      }
      if (box._ad === index) return;

      const previous = box._ad;
      box._ad = index;
      const tms = parseFloat(box.style.getPropertyValue('--tms')) || 600;

      items.forEach((item, i) => {
        if (i === index) {
          item.classList.remove('leaving');
          item.classList.add('active');
          startVideo(item);
        } else if (i === previous) {
          item.classList.remove('active');
          item.classList.add('leaving');
          setTimeout(() => {
            if (box._ad === i) return;
            item.classList.add('reset');          // jump back to the start position without animating
            item.classList.remove('leaving');
            void item.offsetWidth;
            item.classList.remove('reset');
            const video = item.querySelector('video');
            if (video) video.pause();
          }, tms + 80);
        } else {
          item.classList.remove('active');
        }
      });
    });
  }

  window.OverlayRenderer = { designToHtml, applyData, applyText, updateCountdowns, playOut, setClockOffset };
})();
