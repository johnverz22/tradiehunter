/* Shared by the landing page and the legal pages. */
(() => {
  // Header gets a soft shadow once the page has scrolled.
  const header = document.querySelector('header.top');
  if (header) {
    let queued = false;
    const update = () => { header.classList.toggle('scrolled', window.scrollY > 8); queued = false; };
    window.addEventListener('scroll', () => { if (!queued) { queued = true; requestAnimationFrame(update); } }, { passive: true });
    update();
  }
  // Footer year
  document.querySelectorAll('#yr').forEach(el => { el.textContent = new Date().getFullYear(); });
})();

/* Opening a #fragment link: jump there instantly, then once fonts/images have settled re-align (layout shifts
   move the target), and only then enable smooth scrolling for in-page clicks. A refresh keeps the browser's restored position. */
(() => {
  const root = document.documentElement;
  const nav = performance.getEntriesByType && performance.getEntriesByType('navigation')[0];
  const fresh = !nav || nav.type === 'navigate';
  const settle = () => {
    if (fresh && location.hash.length > 1) {
      let el = null;
      try { el = document.getElementById(decodeURIComponent(location.hash.slice(1))); } catch (e) {}
      if (el) el.scrollIntoView();
    }
    requestAnimationFrame(() => root.classList.add('smooth'));
  };
  if (document.readyState === 'complete') settle(); else window.addEventListener('load', settle, { once: true });
})();
