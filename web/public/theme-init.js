// Runs before first paint: sets data-theme from localStorage, falling back to the OS preference.
(function () {
  var stored = localStorage.getItem('tradiehunter-theme') || localStorage.getItem('fixo-theme');
  var theme =
    stored === 'light' || stored === 'dark'
      ? stored
      : window.matchMedia('(prefers-color-scheme: dark)').matches
        ? 'dark'
        : 'light';
  document.documentElement.setAttribute('data-theme', theme);
})();
