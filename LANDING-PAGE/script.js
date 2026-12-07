// Mobile menu, the English / Arabic switch, the header line on scroll and the reveal on scroll.
// The page works without JavaScript (English, everything visible, menu hidden on narrow screens).
(function () {
  document.documentElement.classList.add('js');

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

  var titles = document.body.dataset.page === 'brand'
    ? { en: 'Miles — brand identity', ar: 'مايلز — الهوية البصرية' }
    : { en: "Miles — wherever you go, your computer's AI goes with you", ar: 'مايلز — وين ما تروح، ذكاء حاسوبك وياك' };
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

  var header = document.querySelector('.site-header');
  if (header) {
    var onScroll = function () { header.classList.toggle('scrolled', window.scrollY > 8); };
    addEventListener('scroll', onScroll, { passive: true });
    onScroll();
  }

  var items = document.querySelectorAll('[data-reveal]');
  if (!('IntersectionObserver' in window) || matchMedia('(prefers-reduced-motion: reduce)').matches) {
    items.forEach(function (el) { el.classList.add('in'); });
    return;
  }
  var io = new IntersectionObserver(function (entries) {
    entries.forEach(function (e) {
      if (e.isIntersecting) { e.target.classList.add('in'); io.unobserve(e.target); }
    });
  }, { rootMargin: '0px 0px -8% 0px' });
  items.forEach(function (el) { io.observe(el); });
})();
