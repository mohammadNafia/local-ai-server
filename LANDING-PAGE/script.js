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

  // the Windows download: real size and checksum from the cloud (the page still works as a plain link without them)
  if (location.protocol.indexOf('http') === 0 && window.fetch) {
    fetch('/download/info.json').then(function (r) { return r.ok ? r.json() : null; }).then(function (info) {
      var w = info && info.windows;
      if (!w) return;
      var mb = Math.round(w.bytes / 1048576);
      document.querySelectorAll('[data-dl-size]').forEach(function (el) {
        el.textContent = el.closest('[data-l="ar"]') ? mb + ' م.ب' : mb + ' MB';
      });
      document.querySelectorAll('[data-dl-sha]').forEach(function (el) { el.textContent = w.sha256; el.closest('.dl-hash').hidden = false; });
    }).catch(function () { /* offline or an old cloud: keep the defaults */ });
  }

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
