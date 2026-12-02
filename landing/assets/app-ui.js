/* Drives the animated app mockups (.tph). Each .tph holds one or more .scene screens.
   - scales the 390px-wide device to its container
   - plays scenes in a loop (data-dur ms per scene), only while on screen and the tab is visible
   - optional pager buttons ([data-pager] > button) jump to a scene
   - [data-count="mm:ss"] inside a scene counts down while that scene is on
   Reduced motion / no JS: scenes keep their .base class and show a static, finished screen. */
(() => {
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

  if (matchMedia('(prefers-reduced-motion: reduce)').matches) return;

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

    const play = () => { if (running || !visible || document.hidden) return; running = true; show(i < 0 ? 0 : i); };
    const pause = () => { running = false; clearTimeout(timer); clearInterval(countTimer); scenes.forEach(s => { s.style.opacity = ''; }); };

    new IntersectionObserver(es => {
      visible = es[0].isIntersecting;
      visible ? play() : pause();
    }, { threshold: 0.25 }).observe(phone);
    document.addEventListener('visibilitychange', () => document.hidden ? pause() : play());
  });
})();
