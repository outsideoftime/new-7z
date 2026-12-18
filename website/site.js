(function () {
  'use strict';

  var root = document.documentElement;
  var reduceMotion = window.matchMedia('(prefers-reduced-motion: reduce)').matches;

  /* ---------- theme ---------- */

  var themeToggle = document.getElementById('themeToggle');

  function applyShots() {
    var lang = root.lang === 'en' ? 'en' : 'zh';
    var theme = root.dataset.theme === 'light' ? 'light' : 'dark';
    document.querySelectorAll('img[data-shot]').forEach(function (img) {
      var name = img.getAttribute('data-shot');
      var next = 'assets/shots/' + lang + '/' + theme + '/' + name + '.png';
      if (img.getAttribute('src') !== next) img.setAttribute('src', next);
    });
  }

  function setTheme(theme, persist) {
    root.dataset.theme = theme;
    if (persist) {
      try { localStorage.setItem('new7z-theme', theme); } catch (e) {}
    }
    var meta = document.querySelector('meta[name="theme-color"]');
    if (meta) meta.setAttribute('content', theme === 'light' ? '#eef2f8' : '#04070d');
    if (themeToggle) {
      themeToggle.setAttribute('aria-label', theme === 'light' ? '切换到深色' : '切换到浅色');
    }
    applyShots();
  }

  if (themeToggle) {
    themeToggle.addEventListener('click', function () {
      setTheme(root.dataset.theme === 'light' ? 'dark' : 'light', true);
    });
  }
  setTheme(root.dataset.theme === 'light' ? 'light' : 'dark', false);

  /* ---------- language ---------- */

  var langToggle = document.getElementById('langToggle');
  var langLabel = document.getElementById('langLabel');
  var zhText = new Map();

  document.querySelectorAll('[data-en]').forEach(function (el) {
    zhText.set(el, el.textContent);
  });

  function setLanguage(lang, persist) {
    var isEn = lang === 'en';
    root.lang = isEn ? 'en' : 'zh-CN';
    document.querySelectorAll('[data-en]').forEach(function (el) {
      el.textContent = isEn ? el.getAttribute('data-en') : zhText.get(el);
    });
    if (langLabel) langLabel.textContent = isEn ? '中' : 'EN';
    if (langToggle) {
      langToggle.setAttribute(
        'aria-label',
        isEn ? 'Switch to Chinese' : 'Switch to English'
      );
    }
    document.title = isEn
      ? 'New7z — an open-source archiver for Windows 11'
      : 'New7z（新 7z）— Windows 11 开源压缩 / 解压软件';
    if (persist) {
      try { localStorage.setItem('new7z-lang', lang); } catch (e) {}
    }
    applyShots();
  }

  var initialLang = 'zh';
  try {
    var stored = localStorage.getItem('new7z-lang');
    var query = new URLSearchParams(window.location.search).get('lang');
    if (query === 'en' || query === 'zh') initialLang = query;
    else if (stored === 'en' || stored === 'zh') initialLang = stored;
  } catch (e) {}
  if (initialLang === 'en') setLanguage('en', false);
  else applyShots();

  if (langToggle) {
    langToggle.addEventListener('click', function () {
      setLanguage(root.lang === 'en' ? 'zh' : 'en', true);
    });
  }

  /* ---------- header state ---------- */

  var topbar = document.getElementById('topbar');
  function onScroll() {
    if (!topbar) return;
    if (window.scrollY > 8) topbar.classList.add('is-scrolled');
    else topbar.classList.remove('is-scrolled');
  }
  window.addEventListener('scroll', onScroll, { passive: true });
  onScroll();

  /* ---------- section rail ---------- */

  var railLinks = Array.prototype.slice.call(document.querySelectorAll('.rail a'));
  var sections = railLinks
    .map(function (link) {
      return document.getElementById(link.getAttribute('data-rail'));
    })
    .filter(Boolean);

  if ('IntersectionObserver' in window && sections.length) {
    var visible = new Set();
    var observer = new IntersectionObserver(
      function (entries) {
        entries.forEach(function (entry) {
          if (entry.isIntersecting) visible.add(entry.target.id);
          else visible.delete(entry.target.id);
        });
        var active = null;
        sections.forEach(function (section) {
          if (visible.has(section.id) && !active) active = section.id;
        });
        railLinks.forEach(function (link) {
          link.classList.toggle('is-active', link.getAttribute('data-rail') === active);
        });
      },
      { rootMargin: '-42% 0px -50% 0px', threshold: 0 }
    );
    sections.forEach(function (section) { observer.observe(section); });
  }

  var rail = document.querySelector('.rail');
  var footer = document.querySelector('.footer');
  if (rail && footer && 'IntersectionObserver' in window) {
    new IntersectionObserver(function (entries) {
      entries.forEach(function (entry) {
        rail.classList.toggle('is-faded', entry.isIntersecting);
      });
    }, { threshold: 0 }).observe(footer);
  }

  /* ---------- preview tabs ---------- */

  var tabs = Array.prototype.slice.call(document.querySelectorAll('.tab'));
  var paths = {
    image: '项目素材.7z / 项目封面.png',
    text: '项目素材.7z / README.txt',
    code: '项目素材.7z / MainWindow.Preview.cs'
  };
  var pathEl = document.getElementById('previewPath');

  function selectTab(tab, focus) {
    tabs.forEach(function (item) {
      var isActive = item === tab;
      item.classList.toggle('is-active', isActive);
      item.setAttribute('aria-selected', isActive ? 'true' : 'false');
      item.tabIndex = isActive ? 0 : -1;
      var panel = document.getElementById(item.getAttribute('aria-controls'));
      if (panel) {
        panel.hidden = !isActive;
        panel.classList.toggle('is-active', isActive);
      }
    });
    if (pathEl) pathEl.textContent = paths[tab.getAttribute('data-tab')] || '';
    if (focus) tab.focus();
  }

  tabs.forEach(function (tab, index) {
    tab.addEventListener('click', function () { selectTab(tab, false); });
    tab.addEventListener('keydown', function (event) {
      var next = null;
      if (event.key === 'ArrowRight') next = tabs[(index + 1) % tabs.length];
      else if (event.key === 'ArrowLeft') next = tabs[(index - 1 + tabs.length) % tabs.length];
      else if (event.key === 'Home') next = tabs[0];
      else if (event.key === 'End') next = tabs[tabs.length - 1];
      if (next) {
        event.preventDefault();
        selectTab(next, true);
      }
    });
  });

  /* ---------- FAQ: one open at a time ---------- */

  var faqItems = Array.prototype.slice.call(document.querySelectorAll('.faq details'));
  faqItems.forEach(function (item) {
    item.addEventListener('toggle', function () {
      if (!item.open) return;
      faqItems.forEach(function (other) {
        if (other !== item) other.open = false;
      });
    });
  });
})();
