// Barre d'action mobile et menu de navigation.
{
  const mcta = document.querySelector('.mobile-cta');
  const dl = document.getElementById('telecharger');
  const hero = document.querySelector('.hero');
  const onScroll = () => {
    const past = hero.getBoundingClientRect().bottom < 0;
    const r = dl.getBoundingClientRect();
    mcta.classList.toggle('show', past && (r.top > innerHeight || r.bottom < 0));
  };
  addEventListener('scroll', onScroll, { passive: true });
  onScroll();

  const mb = document.querySelector('.menu-btn'), nav = document.getElementById('nav');
  const close = () => { nav.classList.remove('open'); mb.setAttribute('aria-expanded', 'false'); mb.setAttribute('aria-label', 'Ouvrir le menu'); };
  mb.addEventListener('click', () => {
    const open = nav.classList.toggle('open');
    mb.setAttribute('aria-expanded', String(open));
    mb.setAttribute('aria-label', open ? 'Fermer le menu' : 'Ouvrir le menu');
  });
  nav.addEventListener('click', (e) => { if (e.target.closest('a')) close(); });
  addEventListener('keydown', (e) => { if (e.key === 'Escape' && nav.classList.contains('open')) { close(); mb.focus(); } });
}
