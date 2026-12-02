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
