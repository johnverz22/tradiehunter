/* Drives the animated app mockups (.tph). Each .tph holds one or more .scene screens.
   - scales the 390px-wide device to its container
   - plays scenes in a loop (data-dur ms per scene), only while on screen and the tab is visible
   - optional pager buttons ([data-pager] > button) jump to a scene
   - [data-count="mm:ss"] inside a scene counts down while that scene is on
   Reduced motion / no JS: scenes keep their .base class and show a static, finished screen. */
(() => {
  // Make the screen-switcher icon-only even if older markup (text buttons) is cached: keep the text as the accessible name.
  const ICONS = {
    'welcome': '<path d="M12 3l1.8 4.7 4.7 1.8-4.7 1.8L12 16l-1.8-4.7L5.5 9.5l4.7-1.8L12 3z"/><path d="M19 15v4M17 17h4"/>',
    'home': '<path d="M3 11l9-8 9 8"/><path d="M5 10v10h14V10"/><path d="M10 20v-6h4v6"/>',
    'post a job': '<rect x="3" y="3" width="18" height="18" rx="5"/><path d="M12 8v8M8 12h8"/>',
    'choose': '<circle cx="9" cy="8" r="4"/><path d="M2 21a7 7 0 0114 0"/><path d="M16 11l2 2 4-4"/>',
    'booked': '<rect x="3" y="5" width="18" height="16" rx="3"/><path d="M8 3v4M16 3v4M3 10h18M9 15l2 2 4-4"/>'
  };
  document.querySelectorAll('[data-pager] > button').forEach(b => {
    if (b.querySelector('svg')) return;
    const label = (b.getAttribute('aria-label') || b.textContent).trim();
    const d = ICONS[label.toLowerCase()];
    if (!d) return;
    b.setAttribute('aria-label', label); b.dataset.tip = label;
    b.innerHTML = '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.9" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">' + d + '</svg>';
  });

  const phones = [...document.querySelectorAll('.tph')];
  if (!phones.length) return;

  const scaleRO = 'ResizeObserver' in window ? new ResizeObserver(es => es.forEach(e =>
    e.target.style.setProperty('--k', (e.contentRect.width / 390).toFixed(4)))) : null;
  phones.forEach(p => {
    if (scaleRO) scaleRO.observe(p);
    else p.style.setProperty('--k', (p.clientWidth / 390).toFixed(4));
  });

  // Reveal the mockups once scaled and fonts have settled (or after 1.5s at most), replacing the skeleton.
  const reveal = () => requestAnimationFrame(() => phones.forEach(p => p.classList.add('ready')));
  const fonts = document.fonts && document.fonts.ready;
  if (fonts) Promise.race([fonts, new Promise(r => setTimeout(r, 1500))]).then(reveal); else reveal();

  if (matchMedia('(prefers-reduced-motion: reduce)').matches) {
    // No animation, but the switcher still works: each button shows that scene as a still, finished screen.
    phones.forEach(phone => {
      const scenes = [...phone.querySelectorAll('.scene')];
      const pages = [...(phone.closest('[data-phone-wrap]')?.querySelectorAll('[data-pager] > button') || [])];
      if (!pages.length) return;
      const showStill = n => {
        scenes.forEach((s, k) => { s.classList.toggle('base', k === n); s.classList.remove('on'); });
        pages.forEach((b, k) => b.setAttribute('aria-current', k === n ? 'true' : 'false'));
      };
      pages.forEach((b, k) => b.addEventListener('click', () => showStill(k)));
      showStill(Math.max(0, scenes.findIndex(s => s.classList.contains('base'))));
    });
    return;
  }

  phones.forEach(phone => {
    const scenes = [...phone.querySelectorAll('.scene')];
    const pager = phone.closest('[data-phone-wrap]')?.querySelector('[data-pager]');
    const pages = pager ? [...pager.querySelectorAll('button')] : [];
    let i = -1, timer = 0, visible = false, running = false, countTimer = 0;

    const restart = el => { el.classList.remove('on'); void el.offsetWidth; el.classList.add('on'); };

    function count(scene) {
      clearInterval(countTimer);
      const c = scene.querySelector('[data-count]');
      if (!c) return;
      let [m, s] = c.dataset.count.split(':').map(Number), t = m * 60 + s;
      const paint = () => { c.textContent = String(Math.floor(t / 60)).padStart(2, '0') + ':' + String(t % 60).padStart(2, '0'); };
      paint();
      countTimer = setInterval(() => { if (t > 0) { t--; paint(); } }, 1000);
    }

    function show(n, timed) {
      clearTimeout(timer);
      const next = scenes[n];
      if (scenes.length === 1) {
        // single scene: fade out, then replay from the start
        if (i < 0 || !timed) { next.style.opacity = ''; restart(next); count(next); i = n; queue(); return; }
        next.style.opacity = 0;
        timer = setTimeout(() => { restart(next); next.style.opacity = ''; count(next); queue(); }, 500);
        i = n; return;
      }
      if (timed && n === 0 && i > 0) phone.dispatchEvent(new CustomEvent('tph:cycle'));
      scenes.forEach((s, k) => { s.classList.remove('base'); if (k !== n) s.classList.remove('on'); });
      restart(next); count(next);
      pages.forEach((b, k) => b.setAttribute('aria-current', k === n ? 'true' : 'false'));
      i = n; queue();
    }
    function queue() {
      clearTimeout(timer);
      if (!running) return;
      const dur = +(scenes[i]?.dataset.dur || 5000);
      timer = setTimeout(() => show((i + 1) % scenes.length, true), dur);
    }

    pages.forEach((b, k) => b.addEventListener('click', () => { running = visible; show(k); }));
    phone.addEventListener('tph:restart', () => { if (!visible) return; running = true; show(0); });

    const play = () => { if (running || !visible || document.hidden) return; running = true; show(i < 0 ? 0 : i); };
    const pause = () => { running = false; clearTimeout(timer); clearInterval(countTimer); scenes.forEach(s => { s.style.opacity = ''; }); };

    new IntersectionObserver(es => {
      visible = es[0].isIntersecting;
      visible ? play() : pause();
    }, { threshold: 0.25 }).observe(phone);
    document.addEventListener('visibilitychange', () => document.hidden ? pause() : play());
  });
})();
