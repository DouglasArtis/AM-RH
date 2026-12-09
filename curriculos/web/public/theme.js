// Aplica o tema antes de desenhar a página, para não piscar.
(function () {
  var t; try { t = localStorage.getItem('theme'); } catch (e) {}
  document.documentElement.setAttribute('data-bs-theme', t || (matchMedia('(prefers-color-scheme: dark)').matches ? 'dark' : 'light'));
})();
