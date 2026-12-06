// Language before first paint: the same saved choice as the device app and dashboard (localStorage "lai.lang"), else the browser language.
(function () {
  var lang = null;
  try { lang = localStorage.getItem('lai.lang'); } catch (e) { /* storage blocked */ }
  if (lang !== 'ar' && lang !== 'en') lang = (navigator.language || '').toLowerCase().indexOf('ar') === 0 ? 'ar' : 'en';
  document.documentElement.lang = lang;
  document.documentElement.dir = lang === 'ar' ? 'rtl' : 'ltr';
})();
