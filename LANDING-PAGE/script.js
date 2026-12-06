// Mobile menu and the English / Arabic switch. The page works without JavaScript (English, menu hidden on narrow screens).
(function () {
  var button = document.querySelector('.nav-toggle');
  var nav = document.getElementById('site-nav');
  if (button && nav) {
    button.addEventListener('click', function () {
      var open = nav.classList.toggle('open');
      button.setAttribute('aria-expanded', open ? 'true' : 'false');
    });
    nav.addEventListener('click', function (e) {
      if (e.target.closest('a')) { nav.classList.remove('open'); button.setAttribute('aria-expanded', 'false'); }
    });
  }

  var titles = {
    en: 'Local AI Server — one computer, a private AI for every device',
    ar: 'Local AI Server — حاسوب واحد، ذكاء اصطناعي خاص لكل أجهزتك',
  };
  function apply(lang) {
    document.documentElement.lang = lang;
    document.documentElement.dir = lang === 'ar' ? 'rtl' : 'ltr';
    document.title = titles[lang];
  }
  apply(document.documentElement.lang === 'ar' ? 'ar' : 'en');
  document.querySelectorAll('.lang-switch').forEach(function (b) {
    b.addEventListener('click', function () {
      var next = document.documentElement.lang === 'ar' ? 'en' : 'ar';
      try { localStorage.setItem('lai.lang', next); } catch (e) { /* storage blocked: switch for this visit */ }
      apply(next);
    });
  });
})();
