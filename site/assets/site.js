/* KAYZEN Kloud — comportements du gabarit, repris de kayzen-lyon.com
   (Header.tsx, MegaMenu.tsx, MobileMenuPanel.tsx, ThemeProvider.tsx,
   AccessibilityToggle.tsx, ScrollToTop.tsx, SmartStickyCta.tsx, Reveal). */
(() => {
  const root = document.documentElement;
  const reduce = matchMedia('(prefers-reduced-motion: reduce)').matches;
  const $ = (s, c = document) => c.querySelector(s);
  const $$ = (s, c = document) => [...c.querySelectorAll(s)];
  const store = {
    get(k) { try { return localStorage.getItem(k); } catch { return null; } },
    set(k, v) { try { localStorage.setItem(k, v); } catch { /* stockage indisponible */ } },
  };

  /* ── Thème clair / sombre (clé et couleurs identiques au site KAYZEN) ── */
  const themeBtn = $('[data-theme-toggle]');
  const syncTheme = () => {
    const dark = root.classList.contains('dark');
    themeBtn && themeBtn.setAttribute('aria-pressed', String(dark));
    const m = $('meta[name="theme-color"]');
    m && m.setAttribute('content', dark ? '#0d1621' : '#ffffff');
    root.style.colorScheme = dark ? 'dark' : 'light';
    syncOled();
  };
  themeBtn && themeBtn.addEventListener('click', () => {
    root.classList.add('theme-transition');
    const dark = !root.classList.contains('dark');
    root.classList.toggle('dark', dark);
    store.set('kayzen-theme-v2', dark ? 'dark' : 'light');
    syncTheme();
    setTimeout(() => root.classList.remove('theme-transition'), 400);
  });

  /* ── En-tête « intelligent » : se replie à la descente, revient à la remontée ── */
  const header = $('#site-header');
  const mega = $('[data-mega-menu]');
  const panel = $('#mobile-menu-panel');
  let lastY = scrollY, down = 0, ticking = false;
  const isOpen = () => (mega && !mega.hidden) || (panel && !panel.hidden);
  const setHidden = (h) => header && header.classList.toggle('-translate-y-[calc(100%+var(--topbanner-h))]', h && !isOpen());
  const onScrollHeader = () => {
    const y = scrollY, d = y - lastY;
    header && (y > 8 ? header.setAttribute('data-scrolled', 'true') : header.removeAttribute('data-scrolled'));
    if (y <= 96) { down = 0; setHidden(false); }
    else if (d > 8) { down += 1; if (down >= 2) setHidden(true); }
    else if (d < -8) { down = 0; setHidden(false); }
    lastY = y;
  };
  header && header.addEventListener('focusin', () => setHidden(false));

  /* ── Méga-menu « Fonctions » ── */
  const trigger = $('[data-mega-trigger]');
  const wrap = $('[data-mega-wrap]');
  let closeT, hoverT;
  const openMega = (focus) => {
    if (!mega) return;
    clearTimeout(closeT);
    mega.hidden = false;
    trigger.setAttribute('aria-expanded', 'true');
    $('svg', trigger).classList.add('rotate-180');
    trigger.classList.add('text-primary');
    if (focus) $('a', mega).focus();
  };
  const closeMega = (refocus) => {
    if (!mega || mega.hidden) return;
    mega.hidden = true;
    trigger.setAttribute('aria-expanded', 'false');
    $('svg', trigger).classList.remove('rotate-180');
    trigger.classList.remove('text-primary');
    if (refocus) trigger.focus();
  };
  const leave = () => { closeT = setTimeout(() => closeMega(false), 200); };
  if (mega && trigger) {
    wrap.addEventListener('mouseenter', () => openMega(false));
    wrap.addEventListener('mouseleave', leave);
    mega.addEventListener('mouseenter', () => clearTimeout(closeT));
    mega.addEventListener('mouseleave', leave);
    trigger.addEventListener('keydown', (e) => {
      if (e.key === 'ArrowDown' || (e.key === 'Enter' && mega.hidden)) { e.preventDefault(); openMega(true); }
    });
    header.addEventListener('focusout', (e) => { if (e.relatedTarget && !header.contains(e.relatedTarget)) closeMega(false); });
    document.addEventListener('keydown', (e) => { if (e.key === 'Escape' && !mega.hidden) closeMega(mega.contains(document.activeElement)); });
    // Aperçu : capture réelle de l'application pour l'entrée survolée.
    const pImg = $('[data-mega-preview] img', mega), pT = $('[data-mp-title]', mega), pD = $('[data-mp-desc]', mega), pBox = $('[data-mega-preview]', mega);
    const show = (a) => {
      $$('a[data-prev]', mega).forEach((x) => x.classList.toggle('text-foreground', x === a));
      const src = `assets/shots/${a.dataset.prev}.webp?v=clair`;
      if (!pImg.src.endsWith(src)) pImg.src = src;
      pT.textContent = a.textContent; pD.textContent = a.dataset.desc;
      pBox.classList.remove('mega-preview'); void pBox.offsetWidth; pBox.classList.add('mega-preview');
    };
    $$('a[data-prev]', mega).forEach((a) => {
      a.addEventListener('mouseenter', () => { clearTimeout(hoverT); hoverT = setTimeout(() => show(a), 90); });
      a.addEventListener('focus', () => { clearTimeout(hoverT); show(a); });
      a.addEventListener('click', () => closeMega(false));
    });
  }

  /* ── Menu mobile ── */
  const mBtn = $('[data-menu-toggle]');
  const setMenu = (open) => {
    if (!panel) return;
    panel.hidden = !open;
    mBtn.setAttribute('aria-expanded', String(open));
    mBtn.setAttribute('aria-label', open ? 'Fermer le menu' : 'Ouvrir le menu');
    mBtn.innerHTML = open
      ? '<svg class="h-6 w-6" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M18 6 6 18"/><path d="m6 6 12 12"/></svg>'
      : '<svg class="h-6 w-6" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M4 12h16"/><path d="M4 18h16"/><path d="M4 6h16"/></svg>';
    document.body.style.overflow = open ? 'hidden' : '';
    if (open) { setHidden(false); $('a, button', panel).focus(); } else mBtn.focus();
  };
  mBtn && mBtn.addEventListener('click', () => setMenu(panel.hidden));
  $('[data-menu-close]') && $('[data-menu-close]').addEventListener('click', () => setMenu(false));
  panel && $$('a', panel).forEach((a) => a.addEventListener('click', () => { panel.hidden = true; document.body.style.overflow = ''; mBtn.setAttribute('aria-expanded', 'false'); }));
  document.addEventListener('keydown', (e) => { if (e.key === 'Escape' && panel && !panel.hidden) setMenu(false); });
  addEventListener('resize', () => { if (innerWidth >= 1024 && panel && !panel.hidden) setMenu(false); });

  /* ── Sélecteur de langue : Échap ferme, flèches parcourent, clic extérieur ferme ── */
  const L = $('[data-lang]');
  if (L) {
    const lb = $('[data-lang-btn]', L), lm = $('#lang-menu', L);
    const setLang = (open, focus) => {
      lm.hidden = !open; lb.setAttribute('aria-expanded', String(open));
      if (open) { const a = $('[role=menuitem]', lm); a && a.focus(); } else if (focus) lb.focus();
    };
    lb.addEventListener('click', () => setLang(lm.hidden));
    document.addEventListener('mousedown', (e) => { if (!lm.hidden && !L.contains(e.target)) setLang(false); });
    L.addEventListener('focusout', (e) => { if (!lm.hidden && e.relatedTarget && !L.contains(e.relatedTarget)) setLang(false); });
    document.addEventListener('keydown', (e) => {
      if (lm.hidden) return;
      if (e.key === 'Escape') { setLang(false, true); return; }
      if (e.key !== 'ArrowDown' && e.key !== 'ArrowUp') return;
      const items = $$('[role=menuitem]', lm); if (!items.length) return;
      e.preventDefault();
      const at = items.indexOf(document.activeElement), n = e.key === 'ArrowDown' ? at + 1 : at - 1;
      items[(n + items.length) % items.length].focus();
    });
    // Tant que seul le français existe, le choix courant referme simplement le menu.
    $$('[role=menuitem][aria-current=true]', lm).forEach((a) => a.addEventListener('click', (e) => { e.preventDefault(); setLang(false, true); }));
  }

  /* ── Panneau d'accessibilité (clé « kayzen-a11y », mêmes réglages) ── */
  const A = $('[data-a11y]'), aBtn = $('[data-a11y-btn]'), aPanel = $('#a11y-panel');
  const sizes = ['100%', '112%', '125%'], names = ['Normal', 'Grand', 'Très grand'];
  let s = { fontSize: 0, highContrast: false, dyslexicFont: false, oled: false };
  try { s = { ...s, ...JSON.parse(store.get('kayzen-a11y') || '{}') }; } catch { /* ignoré */ }
  function syncOled() {
    const b = $('[data-a11y="oled"]'); if (!b) return;
    const ok = root.classList.contains('dark');
    b.disabled = !ok; $('[data-oled-hint]').hidden = ok;
  }
  const applyA11y = (save) => {
    // Enregistré seulement quand le visiteur change un réglage (préférence qu'il a demandée).
    if (save) store.set('kayzen-a11y', JSON.stringify(s));
    root.style.fontSize = sizes[s.fontSize] || '100%';
    ['highContrast', 'dyslexicFont', 'oled'].forEach((k) => {
      root.classList.toggle({ highContrast: 'high-contrast', dyslexicFont: 'dyslexic-font', oled: 'oled' }[k], !!s[k]);
      const b = $(`[data-a11y="${k}"]`); b && b.setAttribute('aria-pressed', String(!!s[k]));
    });
    $('[data-a11y-size]').textContent = names[s.fontSize];
    $('[data-a11y="dec"]').disabled = s.fontSize === 0;
    $('[data-a11y="inc"]').disabled = s.fontSize === 2;
    syncOled();
  };
  if (A) {
    applyA11y();
    aBtn.addEventListener('click', () => { const o = aPanel.hidden; aPanel.hidden = !o; aBtn.setAttribute('aria-expanded', String(o)); });
    $$('[data-a11y]', aPanel).forEach((b) => b.addEventListener('click', () => {
      const k = b.dataset.a11y;
      if (k === 'dec') s.fontSize = Math.max(0, s.fontSize - 1);
      else if (k === 'inc') s.fontSize = Math.min(2, s.fontSize + 1);
      else if (k === 'reset') s = { fontSize: 0, highContrast: false, dyslexicFont: false, oled: false };
      else s[k] = !s[k];
      applyA11y(true);
    }));
    document.addEventListener('keydown', (e) => { if (e.key === 'Escape' && !aPanel.hidden) { aPanel.hidden = true; aBtn.setAttribute('aria-expanded', 'false'); aBtn.focus(); } });
    document.addEventListener('mousedown', (e) => { if (!aPanel.hidden && !A.contains(e.target)) { aPanel.hidden = true; aBtn.setAttribute('aria-expanded', 'false'); } });
  }
  syncTheme();

  /* ── Retour en haut : anneau or qui se remplit au défilement ── */
  const top = $('[data-to-top]'), ring = $('[data-ring]'), C = 2 * Math.PI * 20;
  const sticky = $('[data-sticky-cta]'), dlZone = $('#telecharger');
  const toggleVis = (el, on, hiddenCls) => {
    el.classList.toggle('opacity-0', !on); el.classList.toggle('pointer-events-none', !on);
    el.classList.toggle(hiddenCls, !on); el.inert = !on;
  };
  const onScrollFloat = () => {
    const max = root.scrollHeight - innerHeight, p = max > 0 ? Math.min(1, Math.max(0, scrollY / max)) : 0;
    ring && ring.style.setProperty('stroke-dashoffset', String(C * (1 - p)));
    top && toggleVis(top, scrollY > 600, 'translate-y-2');
    if (sticky) {
      const r = dlZone && dlZone.getBoundingClientRect();
      const over = r && r.top < innerHeight && r.bottom > 0;
      toggleVis(sticky, p > 0.3 && p < 0.95 && !over, 'translate-y-4');
    }
  };
  top && top.addEventListener('click', () => {
    scrollTo({ top: 0, behavior: reduce ? 'auto' : 'smooth' });
    $('#main-content').focus({ preventScroll: true });
  });

  addEventListener('scroll', () => {
    if (ticking) return; ticking = true;
    requestAnimationFrame(() => { onScrollHeader(); onScrollFloat(); ticking = false; });
  }, { passive: true });
  addEventListener('resize', onScrollFloat, { passive: true });
  onScrollHeader(); onScrollFloat();

  /* ── Apparitions au défilement (Reveal : data-inview false → true) ── */
  if (!reduce && 'IntersectionObserver' in window) {
    const io = new IntersectionObserver((es) => es.forEach((e) => {
      if (!e.isIntersecting) return;
      const el = e.target;
      $$('.rv-clip, .rv-pop', el).forEach((x, i) => x.style.setProperty('--d', `${Math.min(i, 8) * 0.06}s`));
      el.setAttribute('data-inview', 'true'); io.unobserve(el);
    }), { rootMargin: '0px 0px -8% 0px' });
    $$('[data-reveal]').forEach((el) => {
      const r = el.getBoundingClientRect();
      if (r.top < innerHeight * 0.92) return; // déjà à l'écran : rien à animer
      el.setAttribute('data-inview', 'false'); io.observe(el);
    });
  }

  /* ── Visite vidéo : chapitres, pause, lecture seulement à l'écran ── */
  const v = $('#tour');
  if (v) {
    const chs = $$('[data-tour] [data-t]').map((b) => ({ b, t: +b.dataset.t }));
    const pp = $('[data-pp]'), big = $('[data-play-big]');
    let userPaused = reduce;
    const icon = () => {
      const p = v.paused;
      $('[data-ppt]', pp).textContent = p ? 'Lecture' : 'Pause';
      pp.setAttribute('aria-label', p ? 'Lire la vidéo' : 'Mettre la vidéo en pause');
      $('svg', pp).innerHTML = p ? '<path d="M6 3l14 9-14 9V3z"/>' : '<rect x="14" y="4" width="4" height="16" rx="1"/><rect x="6" y="4" width="4" height="16" rx="1"/>';
      big.hidden = !p;
    };
    const play = () => v.play().catch(() => { big.hidden = false; });
    v.addEventListener('play', icon); v.addEventListener('pause', icon);
    v.addEventListener('timeupdate', () => {
      const d = v.duration || 66;
      chs.forEach((c, i) => {
        const end = i + 1 < chs.length ? chs[i + 1].t : d;
        const on = v.currentTime >= c.t && v.currentTime < end;
        c.b.setAttribute('aria-pressed', String(on));
        $('.fill', c.b).style.width = on ? `${((v.currentTime - c.t) / (end - c.t)) * 100}%` : '0';
      });
    });
    chs.forEach((c) => c.b.addEventListener('click', () => { v.currentTime = c.t; userPaused = false; play(); }));
    pp.addEventListener('click', () => { if (v.paused) { userPaused = false; play(); } else { userPaused = true; v.pause(); } });
    big.addEventListener('click', () => { userPaused = false; play(); });
    new IntersectionObserver(([e]) => { if (e.isIntersecting && !userPaused) play(); else if (!e.isIntersecting) v.pause(); }, { threshold: 0.3 }).observe(v);
    icon();
  }

  /* ── Documentation : sommaire actif, recherche, copier ── */
  const toc = $$('[data-toc] a[href^="#"]');
  if (toc.length) {
    const secs = toc.map((a) => $(a.getAttribute('href')));
    const io2 = new IntersectionObserver((es) => es.forEach((e) => {
      if (e.isIntersecting) toc.forEach((a) => a.toggleAttribute('aria-current', a.getAttribute('href') === '#' + e.target.id));
    }), { rootMargin: '-20% 0px -70% 0px' });
    secs.forEach((x) => x && io2.observe(x));
    const q = $('#q'), none = $('#noresult');
    const norm = (t) => t.normalize('NFD').replace(/[̀-ͯ]/g, '').toLowerCase();
    q && q.addEventListener('input', () => {
      const t = norm(q.value.trim()); let shown = 0;
      secs.forEach((x, i) => { const ok = !t || norm(x.textContent).includes(t); x.hidden = !ok; toc[i].hidden = !ok; if (ok) shown++; });
      none.hidden = shown > 0;
    });
  }
  $$('.copy').forEach((b) => b.addEventListener('click', async () => {
    try { await navigator.clipboard.writeText(b.dataset.copy); b.textContent = 'Copié'; } catch { b.textContent = 'Sélectionnez le texte'; }
    setTimeout(() => { b.textContent = 'Copier'; }, 1800);
  }));
})();
/* Copier le lien de la page (bloc « Partager ») */
document.querySelectorAll('[data-copy-link]').forEach((b) => b.addEventListener('click', async () => {
  const l = b.querySelector('[data-copy-label]');
  try { await navigator.clipboard.writeText(b.dataset.copyLink); l.textContent = 'Lien copié'; } catch { l.textContent = 'Copie impossible'; }
  setTimeout(() => { l.textContent = 'Copier le lien'; }, 1800);
}));
/* Carte de contact numérique (dialog natif : focus piégé, Échap) */
(() => {
  const dlg = document.querySelector('[data-vcard]');
  if (!dlg || typeof dlg.showModal !== 'function') return;
  const root = document.documentElement;
  const closeBtn = dlg.querySelector('[data-vcard-close]');
  let opener = null;
  document.querySelectorAll('[data-vcard-open]').forEach((b) => b.addEventListener('click', () => {
    opener = b; dlg.showModal(); root.classList.add('vcard-lock'); closeBtn.focus();
  }));
  closeBtn.addEventListener('click', () => dlg.close());
  dlg.addEventListener('click', (e) => { if (e.target === dlg) dlg.close(); });
  dlg.addEventListener('close', () => { root.classList.remove('vcard-lock'); if (opener) opener.focus(); });
  const img = dlg.querySelector('[data-qr-img]');
  const link = dlg.querySelector('[data-qr-link]');
  const tabs = dlg.querySelectorAll('[data-qr]');
  tabs.forEach((t) => t.addEventListener('click', () => {
    tabs.forEach((o) => o.setAttribute('aria-pressed', String(o === t)));
    img.src = t.dataset.src; img.alt = t.dataset.alt; link.href = t.dataset.href;
    link.querySelector('[data-qr-text]').textContent = t.dataset.label;
    const ext = t.dataset.ext === '1';
    link.querySelector('[data-qr-ext]').hidden = !ext;
    if (ext) { link.target = '_blank'; link.rel = 'noopener'; } else { link.removeAttribute('target'); link.removeAttribute('rel'); }
  }));
})();
/* Chargement différé : flou léger jusqu'à l'arrivée de l'image (sans JS : aucune classe, image nette) */
document.querySelectorAll('img[loading="lazy"]').forEach((img) => {
  if (img.complete && img.naturalWidth) return;
  img.classList.add('img-pending');
  const done = () => { img.classList.add('img-ready'); img.classList.remove('img-pending'); };
  img.addEventListener('load', done, { once: true });
  img.addEventListener('error', done, { once: true });
});
/* Formulaire de contact : délai minimal, erreurs listées, envoi sans rechargement (sans JS : envoi classique) */
(() => {
  const f = document.querySelector('[data-contact-form]');
  if (!f) return;
  const t = f.querySelector('[data-contact-t]');
  t.value = String(Date.now());
  const box = f.querySelector('[data-contact-errors]');
  const status = f.querySelector('[data-contact-status]');
  const btn = f.querySelector('[data-contact-submit]');
  const msgs = {
    email: 'Indiquez une adresse e-mail valide, par exemple prenom@exemple.fr.',
    message: 'Écrivez un message de 10 à 5 000 caractères.',
    consentement: 'Cochez la case pour accepter que KAYZEN utilise ces informations pour vous répondre.',
  };
  f.addEventListener('submit', async (e) => {
    e.preventDefault();
    const bad = [];
    ['email', 'message', 'consentement'].forEach((n) => {
      const el = f.elements[n];
      const ok = el.checkValidity() && (n !== 'message' || el.value.trim().length >= 10);
      el.setAttribute('aria-invalid', String(!ok));
      if (!ok) bad.push([el.id, msgs[n]]);
    });
    if (bad.length) {
      box.innerHTML = '';
      const p = document.createElement('p'); p.textContent = bad.length > 1 ? `${bad.length} champs sont à corriger :` : 'Un champ est à corriger :';
      const ul = document.createElement('ul');
      bad.forEach(([id, m]) => { const li = document.createElement('li'); const a = document.createElement('a'); a.href = `#${id}`; a.textContent = m; li.append(a); ul.append(li); });
      box.append(p, ul); box.hidden = false; box.focus();
      return;
    }
    box.hidden = true; btn.disabled = true; status.textContent = 'Envoi en cours…';
    try {
      const r = await fetch(f.action, { method: 'POST', body: new URLSearchParams(new FormData(f)), headers: { Accept: 'application/json' } });
      const j = await r.json().catch(() => ({}));
      if (!r.ok || !j.ok) throw new Error();
      f.reset(); t.value = String(Date.now());
      status.textContent = 'Message envoyé. Nous vous répondrons à l\u2019adresse indiquée, en général sous deux jours ouvrés.';
    } catch {
      status.textContent = 'Le message n\u2019a pas pu être envoyé. Écrivez-nous directement à contact@kayzen-lyon.fr.';
    } finally { btn.disabled = false; }
  });
})();
