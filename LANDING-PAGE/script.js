// Miles landing page: menu, English / Arabic, the download details, and the motion layer.
// The page works without JavaScript (English, everything visible). With prefers-reduced-motion nothing moves.
(function () {
  var root = document.documentElement;
  root.classList.add('js');
  var still = matchMedia('(prefers-reduced-motion: reduce)').matches;
  if (still) root.classList.add('no-motion');

  // ---- menu ----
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

  // ---- language ----
  var titles = document.body.dataset.page === 'brand'
    ? { en: 'Miles — brand identity', ar: 'مايلز — الهوية البصرية' }
    : { en: "Miles — wherever you go, your computer's AI goes with you", ar: 'مايلز — وين ما تروح، ذكاء حاسوبك وياك' };
  function apply(lang) {
    root.lang = lang;
    root.dir = lang === 'ar' ? 'rtl' : 'ltr';
    document.title = titles[lang];
  }
  apply(root.lang === 'ar' ? 'ar' : 'en');
  document.querySelectorAll('.lang-switch').forEach(function (b) {
    b.addEventListener('click', function () {
      var next = root.lang === 'ar' ? 'en' : 'ar';
      try { localStorage.setItem('lai.lang', next); } catch (e) { /* storage blocked: switch for this visit */ }
      apply(next);
      onScroll();
    });
  });

  // ---- the Windows download: real size and checksum from the cloud ----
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

  // ---- marquee: two copies make the loop seamless ----
  document.querySelectorAll('.marquee-track').forEach(function (t) {
    var ul = t.querySelector('ul');
    if (ul) t.appendChild(ul.cloneNode(true));
  });

  // ---- split headings into words (text nodes only; <em>, <br>, <bdi> stay) ----
  function split(el) {
    var i = 0;
    (function walk(node) {
      Array.prototype.slice.call(node.childNodes).forEach(function (n) {
        if (n.nodeType === 3) {
          var parts = n.nodeValue.split(/(\s+)/);
          if (parts.join('').trim() === '') return;
          var frag = document.createDocumentFragment();
          parts.forEach(function (p) {
            if (!p) return;
            if (/^\s+$/.test(p)) { frag.appendChild(document.createTextNode(p)); return; }
            var w = document.createElement('span');
            w.className = 'w';
            w.style.setProperty('--wi', i++);
            w.textContent = p;
            frag.appendChild(w);
          });
          n.parentNode.replaceChild(frag, n);
        } else if (n.nodeType === 1 && n.tagName !== 'BR') {
          walk(n);
        }
      });
    })(el);
  }
  var heads = document.querySelectorAll('.hero h1, main h2');
  heads.forEach(function (h) {
    h.classList.add('split');
    h.querySelectorAll(':scope > span[data-l]').forEach(function (s) { split(s); });
    if (!h.querySelector('[data-l]')) split(h);
  });

  // ---- hero entrance ----
  document.querySelectorAll('[data-in]').forEach(function (el) {
    el.style.setProperty('--d', (+el.getAttribute('data-in')) * 110 + 80);
  });
  function ready() {
    root.classList.add('ready');
    var h1 = document.querySelector('.hero h1');
    if (h1) h1.classList.add('in');
  }
  if (still) ready();
  else if (document.fonts && document.fonts.ready) Promise.race([document.fonts.ready, new Promise(function (r) { setTimeout(r, 700); })]).then(function () { requestAnimationFrame(ready); });
  else ready();

  var road = document.querySelector('.hero-road');
  if (still && road && road.pauseAnimations) road.pauseAnimations();

  // ---- reveal on scroll (cards, headings, route) ----
  var items = document.querySelectorAll('[data-reveal], main h2.split, .route li');
  if (still || !('IntersectionObserver' in window)) {
    items.forEach(function (el) { el.classList.add('in'); });
  } else {
    var io = new IntersectionObserver(function (entries) {
      entries.forEach(function (e) {
        if (e.isIntersecting) { e.target.classList.add('in'); io.unobserve(e.target); }
      });
    }, { rootMargin: '0px 0px -10% 0px' });
    items.forEach(function (el) { io.observe(el); });
  }

  // ---- counting numbers in the results ----
  function countUp(dd) {
    var text = dd.firstChild;
    if (!text || text.nodeType !== 3) return;
    var src = text.nodeValue;
    var nums = src.match(/\d+(\.\d+)?/g);
    if (!nums) return;
    var start = performance.now(), dur = 1400;
    (function frame(now) {
      var k = Math.min(1, (now - start) / dur);
      var e = 1 - Math.pow(1 - k, 4);
      var j = 0;
      text.nodeValue = src.replace(/\d+(\.\d+)?/g, function (m) {
        var dec = (m.split('.')[1] || '').length;
        var v = parseFloat(nums[j++]) * e;
        return v.toFixed(dec);
      });
      if (k < 1) requestAnimationFrame(frame); else text.nodeValue = src;
    })(start);
  }
  if (!still && 'IntersectionObserver' in window) {
    var co = new IntersectionObserver(function (entries) {
      entries.forEach(function (e) { if (e.isIntersecting) { countUp(e.target); co.unobserve(e.target); } });
    }, { threshold: 0.6 });
    document.querySelectorAll('.odo dd').forEach(function (dd) { co.observe(dd); });
  }

  // ---- product tour: the step in the middle of the screen picks the picture ----
  var steps = document.querySelectorAll('.tour-steps li');
  var shots = document.querySelectorAll('.tour-shot');
  var dots = document.querySelectorAll('.tour-dots i');
  function show(i) {
    steps.forEach(function (s, k) { s.classList.toggle('active', k === i); });
    shots.forEach(function (s, k) { s.classList.toggle('on', k === i); });
    dots.forEach(function (s, k) { s.classList.toggle('on', k === i); });
  }
  if (steps.length && 'IntersectionObserver' in window) {
    var so = new IntersectionObserver(function (entries) {
      entries.forEach(function (e) { if (e.isIntersecting) show(+e.target.getAttribute('data-step')); });
    }, { rootMargin: '-45% 0px -45% 0px' });
    steps.forEach(function (s) { so.observe(s); });
  }

  // ---- scroll-linked: progress line, header, showcase window, phones, route line ----
  var header = document.querySelector('.site-header');
  var bar = document.querySelector('.progress');
  var showcase = document.querySelector('.showcase');
  var pocket = document.querySelector('.phones');
  var route = document.querySelector('.route');
  var lastY = scrollY, ticking = false;
  function clamp(v) { return v < 0 ? 0 : v > 1 ? 1 : v; }
  function onScroll() {
    ticking = false;
    var y = scrollY, vh = innerHeight;
    if (header) {
      header.classList.toggle('scrolled', y > 8);
      var navOpen = nav && nav.classList.contains('open');
      if (!still && !navOpen && y > 480 && y > lastY + 4) header.classList.add('away');
      else if (y < lastY - 4 || y <= 480 || navOpen) header.classList.remove('away');
    }
    lastY = y;
    if (bar) bar.style.setProperty('--p', clamp(y / (document.documentElement.scrollHeight - vh)).toFixed(4));
    if (still) return;
    if (showcase) {
      var r = showcase.getBoundingClientRect();
      // 1 while the window sits low on the screen, 0 once its top reaches 18% of the height
      showcase.style.setProperty('--sp', clamp((r.top - vh * 0.18) / (vh * 0.7)).toFixed(4));
    }
    if (pocket) {
      var q = pocket.getBoundingClientRect();
      pocket.style.setProperty('--pp', (clamp((vh - q.top) / (vh + q.height)) * 2 - 1).toFixed(4));
    }
    if (route) {
      var t = route.getBoundingClientRect();
      route.style.setProperty('--draw', clamp((vh * 0.95 - t.top) / (vh * 0.35)).toFixed(4));
    }
  }
  addEventListener('scroll', function () { if (!ticking) { ticking = true; requestAnimationFrame(onScroll); } }, { passive: true });
  addEventListener('resize', onScroll);
  onScroll();

  if (still || !matchMedia('(hover: hover) and (pointer: fine)').matches) return;

  // ---- the trip ticket leans toward the pointer ----
  var hero = document.querySelector('.hero');
  var trip = document.querySelector('.trip');
  if (hero && trip) {
    hero.addEventListener('pointermove', function (e) {
      var r = trip.getBoundingClientRect();
      var x = (e.clientX - (r.left + r.width / 2)) / r.width;
      var y = (e.clientY - (r.top + r.height / 2)) / r.height;
      x = Math.max(-1, Math.min(1, x)); y = Math.max(-1, Math.min(1, y));
      trip.classList.add('tracking');
      trip.style.setProperty('--ry', (x * 9).toFixed(2) + 'deg');
      trip.style.setProperty('--rx', (-y * 7).toFixed(2) + 'deg');
      trip.style.setProperty('--px', (x * -10).toFixed(1) + 'px');
      trip.style.setProperty('--py', (y * -8).toFixed(1) + 'px');
    });
    hero.addEventListener('pointerleave', function () {
      trip.classList.remove('tracking');
      ['--rx', '--ry', '--px', '--py'].forEach(function (k) { trip.style.removeProperty(k); });
    });
  }

  // ---- magnetic primary buttons ----
  document.querySelectorAll('.btn.big, .btn.primary, .cta-band .btn').forEach(function (b) {
    b.classList.add('mag');
    b.addEventListener('pointermove', function (e) {
      var r = b.getBoundingClientRect();
      b.style.setProperty('--mx', ((e.clientX - r.left - r.width / 2) * 0.18).toFixed(1) + 'px');
      b.style.setProperty('--my', ((e.clientY - r.top - r.height / 2) * 0.3).toFixed(1) + 'px');
    });
    b.addEventListener('pointerleave', function () { b.style.removeProperty('--mx'); b.style.removeProperty('--my'); });
  });
})();
