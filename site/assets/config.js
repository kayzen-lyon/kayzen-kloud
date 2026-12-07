/**
 * Liens du site Kayzen Kloud. À chaque nouvelle version, mettre à jour « windows » (nom du fichier publié dans la page
 * « Releases » du dépôt) ainsi que la version et la taille affichées dans index.html.
 * Tant qu'un lien contient « A_CONFIGURER », le bouton correspondant s'affiche « Bientôt disponible ».
 */
window.KLOUD = {
  downloads: {
    windows: 'https://github.com/kayzen-lyon/kayzen-kloud/releases/download/v0.1.0/KayzenKloud-Setup-0.1.0-win-x64.exe',
    releases: 'https://github.com/kayzen-lyon/kayzen-kloud/releases',
    source: 'https://github.com/kayzen-lyon/kayzen-kloud',
  },
};
document.addEventListener('DOMContentLoaded', () => {
  const cfg = window.KLOUD;
  document.querySelectorAll('[data-link]').forEach((a) => {
    const [group, key] = a.dataset.link.split('.');
    const href = cfg[group] && cfg[group][key];
    if (!href || href.includes('A_CONFIGURER')) {
      a.setAttribute('aria-disabled', 'true');
      a.removeAttribute('href');
      a.textContent = 'Bientôt disponible';
    } else {
      a.href = href;
    }
  });
  const y = document.getElementById('year');
  if (y) y.textContent = String(new Date().getFullYear());
});
