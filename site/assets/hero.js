/* Héro de l'accueil : une scène isométrique dessinée sur canvas.
   Un fichier déposé dans le lecteur du premier PC est découpé en morceaux de
   1 Gio, rangé dans un canal privé, puis retrouvé sur le second PC.
   Le visiteur glisse un fichier de la scène ou utilise les boutons.
   Sans JavaScript, l'image fixe reste. */
(function () {
  'use strict';
  const zone = document.querySelector('[data-scene]');
  const toile = zone && zone.querySelector('canvas');
  const c = toile && toile.getContext('2d');
  if (!c) return;
  const boutons = [...zone.querySelectorAll('[data-scene-fichier]')];
  const etat = zone.querySelector('[data-scene-etat]');
  const commande = zone.querySelector('[data-scene-commande]');
  const immobile = matchMedia('(prefers-reduced-motion: reduce)').matches;
  const invite = immobile ? 'Choisissez un fichier à déposer dans le disque.' : etat.textContent;
  const LARGE = 640; // la scène fait 640 × 565 (voir hero.css)

  // Repère : x vers la droite et le bas, y vers la gauche et le bas, z vers le haut.
  const CX = .866, CY = .5, OX = 320, OY = 322;
  const ecran = (x, y, z) => [OX + (x - y) * CX, OY + (x + y) * CY - z];
  const LECTEUR = { x: 8, y: 184, lx: 158, ly: 204, haut: 30 };
  const PORTABLE = { x: 196, y: 4, lx: 206, ly: 138, haut: 9, ecran: 136 };
  const Z_CANAL = 206, COTE = 27;
  // n : morceaux de 1 Gio au plus. Un dossier de premier niveau = un canal privé.
  const FICHIERS = [
    { nom: 'Mariage.mp4', canal: 'Vidéos', n: 4, teinte: [16, 71, 47], x: 122, y: 272 },
    { nom: 'Photos.zip', canal: 'Photos', n: 3, teinte: [41, 88, 55], x: 200, y: 200 },
    { nom: 'Contrat.pdf', canal: 'Documents', n: 1, teinte: [205, 62, 45], x: 278, y: 128 },
  ].map((f, i) => ({ ...f, i, t: -1, px: 0, py: 0, canalX: [-92, -8, 116][i], canalY: [124, -8, -84][i] }));

  const hsl = ([t, s, l], d = 0, a = 1) => `hsl(${t} ${s}% ${Math.max(0, Math.min(100, l + d))}% / ${a})`;
  let sombre, P;
  function palette() {
    sombre = document.documentElement.classList.contains('dark');
    P = sombre
      ? { metal: [213, 22, 40], fonce: [213, 40, 15], canal: [207, 42, 34], texte: 'hsl(213 30% 94%)', doux: 'hsl(214 20% 72%)', papier: [213, 26, 88], ombre: 'rgba(0,0,0,.5)', fil: 'hsl(207 40% 62% / .42)' }
      : { metal: [212, 26, 86], fonce: [213, 42, 22], canal: [207, 62, 82], texte: 'hsl(214 52% 25%)', doux: 'hsl(215 14% 40%)', papier: [210, 40, 99], ombre: 'rgba(24,46,74,.2)', fil: 'hsl(207 45% 48% / .4)' };
  }

  // Dessine dans le plan horizontal à la hauteur z, autour de (x, y).
  function plan(g, x, y, z, dessin) {
    const [a, b] = ecran(x, y, z);
    g.save(); g.transform(CX, CY, -CX, CY, a, b); dessin(g); g.restore();
  }
  const rond = (g, x, y, l, h, r) => { g.beginPath(); g.roundRect(x, y, l, h, r); };
  // Boîte aux coins ronds : la même tranche empilée, flanc gauche plus sombre que le droit.
  function boite(g, x, y, z, lx, ly, haut, r, teinte) {
    const flanc = g.createLinearGradient(-lx / 2, ly / 2, lx / 2, -ly / 2);
    flanc.addColorStop(0, hsl(teinte, -24)); flanc.addColorStop(.46, hsl(teinte, -20)); flanc.addColorStop(.56, hsl(teinte, -11)); flanc.addColorStop(1, hsl(teinte, -15));
    for (let k = 0; k < haut; k += .8) plan(g, x, y, z + k, () => { rond(g, -lx / 2, -ly / 2, lx, ly, r); g.fillStyle = flanc; g.fill(); });
    plan(g, x, y, z + haut, () => {
      rond(g, -lx / 2, -ly / 2, lx, ly, r);
      const dessus = g.createLinearGradient(-lx / 2, -ly / 2, lx / 2, ly / 2);
      dessus.addColorStop(0, hsl(teinte, 7)); dessus.addColorStop(1, hsl(teinte, -4));
      g.fillStyle = dessus; g.fill(); g.strokeStyle = `rgba(255,255,255,${sombre ? .16 : .75})`; g.lineWidth = 1.4; g.stroke();
    });
  }
  function ombre(g, x, y, lx, ly) {
    plan(g, x, y, 0, () => {
      g.shadowColor = P.ombre; g.shadowBlur = 26 * echelle; g.shadowOffsetX = 5000 * echelle; g.shadowOffsetY = 12 * echelle;
      // l'objet est tracé hors champ : seule son ombre floue apparaît
      const [dx, dy] = [-5000 / CX / 2, 5000 / CX / 2];
      rond(g, -lx / 2 + dx, -ly / 2 + dy, lx, ly, 18); g.fillStyle = '#000'; g.fill();
    });
  }

  let echelle = 1, decor, canaux, cubes;
  const surface = () => { const s = document.createElement('canvas'); s.width = toile.width; s.height = toile.height; const g = s.getContext('2d'); g.scale(echelle, echelle); return [s, g]; };

  function preparer() {
    palette();
    const ppp = Math.min(devicePixelRatio || 1, 2);
    toile.width = Math.round(toile.clientWidth * ppp); toile.height = Math.round(toile.clientHeight * ppp);
    echelle = toile.width / LARGE;
    let g;
    [decor, g] = surface();
    ombre(g, LECTEUR.x, LECTEUR.y, LECTEUR.lx, LECTEUR.ly); ombre(g, PORTABLE.x, PORTABLE.y, PORTABLE.lx, PORTABLE.ly);
    dessinerLecteur(g); dessinerPortable(g);
    [canaux, g] = surface();
    for (const f of FICHIERS) dessinerCanal(g, f);
    cubes = FICHIERS.map(f => {
      const s = document.createElement('canvas'), k = Math.ceil(64 * echelle); s.width = s.height = k;
      const q = s.getContext('2d'); q.scale(echelle, echelle); q.translate(32 - OX, 44 - OY);
      boite(q, 0, 0, 0, COTE, COTE, COTE - 3, 4, f.teinte);
      return s;
    });
  }

  function dessinerLecteur(g) {
    const { x, y, lx, ly, haut } = LECTEUR;
    boite(g, x, y, 0, lx, ly, haut, 13, P.metal);
    plan(g, x, y, haut, () => {
      rond(g, -lx / 2 + 10, -ly / 2 + 10, lx - 20, ly - 20, 9); // la cuve
      const f = g.createLinearGradient(-60, -80, 60, 90); f.addColorStop(0, hsl(P.fonce, sombre ? -7 : -4)); f.addColorStop(1, hsl(P.fonce, 9)); g.fillStyle = f; g.fill();
      g.strokeStyle = 'rgba(0,0,0,.35)'; g.lineWidth = 2; g.stroke();
      for (const [a, b] of [[-1, -1], [1, -1], [1, 1], [-1, 1]]) { // vis
        g.beginPath(); g.arc(a * (lx / 2 - 6), b * (ly / 2 - 6), 2.6, 0, 7); g.fillStyle = hsl(P.metal, -30); g.fill();
      }
      g.fillStyle = hsl(P.fonce, 14); rond(g, 12, 58, 46, 28, 6); g.fill(); // carte électronique
      g.fillStyle = hsl([41, 70, 58]); for (let k = 0; k < 6; k++) g.fillRect(17 + k * 6.6, 79, 3.6, 5);
    });
  }

  function dessinerPortable(g) {
    const { x, y, lx, ly, haut, ecran: e } = PORTABLE;
    boite(g, x, y, 0, lx, ly, haut, 11, P.metal);
    plan(g, x, y, haut, () => {
      rond(g, -lx / 2 + 14, -ly / 2 + 14, lx - 28, 60, 6); g.fillStyle = hsl(P.fonce, 4); g.fill();
      g.fillStyle = hsl(P.fonce, sombre ? 20 : 24);
      for (let l = 0; l < 4; l++) for (let k = 0; k < 12; k++) if (l < 3 || k < 2 || k > 8 || k === 2) { rond(g, -lx / 2 + 18 + k * 14.3, -ly / 2 + 18 + l * 13.4, l === 3 && k === 2 ? 98 : 11.8, 10.6, 2); g.fill(); }
      rond(g, -34, 18, 68, 40, 6); g.fillStyle = hsl(P.metal, -7); g.fill();
    });
    // l'écran, debout sur l'arête du fond
    const [a, b] = ecran(x - lx / 2, y - ly / 2 + 4, haut);
    g.save(); g.transform(CX, CY, -.09, 1, a, b - e);
    for (let k = 5; k >= 0; k -= .7) { g.save(); g.translate(k * .9, -k * .55); rond(g, 0, 0, lx, e, 10); g.fillStyle = hsl(P.metal, k > .6 ? -22 : -2); g.fill(); g.restore(); }
    rond(g, 6, 6, lx - 12, e - 13, 6); g.fillStyle = hsl(P.fonce, sombre ? -4 : 0); g.fill();
    rond(g, 14, 14, lx - 28, e - 29, 5); g.fillStyle = hsl(P.papier, sombre ? -66 : -1); g.fill(); // la fenêtre de l'Explorateur
    g.save(); g.clip(); g.fillStyle = hsl(P.canal, sombre ? -8 : 4); g.fillRect(14, 14, lx - 28, 24); g.fillStyle = hsl(P.papier, sombre ? -60 : -5); g.fillRect(14, 38, 34, e); g.restore();
    g.fillStyle = P.texte; g.font = '700 17px Outfit, sans-serif'; g.textBaseline = 'middle'; g.fillText('T:', 22, 26.5);
    for (let k = 0; k < 4; k++) { rond(g, 21, 48 + k * 13, 20 - (k % 2) * 5, 4.5, 2); g.fillStyle = hsl(P.papier, sombre ? -42 : -20); g.fill(); }
    g.restore();
  }
  // Point de l'écran du portable, dans son repère (u, v).
  function surEcran(u, v) {
    const { x, y, lx, ly, haut, ecran: e } = PORTABLE, [a, b] = ecran(x - lx / 2, y - ly / 2 + 4, haut);
    return [a + u * CX - v * .09, b - e + u * CY + v];
  }

  function dessinerCanal(g, f) {
    const x = f.canalX, y = f.canalY;
    boite(g, x, y, Z_CANAL, 92, 92, 10, 17, P.canal);
    plan(g, x, y, Z_CANAL + 10, () => {
      for (let k = 0; k < 4; k++) { const [a, b] = place(k); rond(g, a - COTE / 2 - 2, b - COTE / 2 - 2, COTE + 4, COTE + 4, 7); g.fillStyle = hsl(P.canal, sombre ? -9 : -10, .75); g.fill(); }
    });
    const [a, b] = ecran(x, y, Z_CANAL);
    g.font = `600 ${corps(15)}px Outfit, sans-serif`; g.textAlign = 'center'; g.textBaseline = 'middle'; g.fillStyle = P.texte;
    g.fillText(f.canal, a, b - 76 - corps(15) / 2);
  }
  const corps = t => Math.max(t, 13 * LARGE / toile.clientWidth); // jamais moins de 13 px à l'écran
  const place = k => [[-18, -18], [18, -18], [-18, 18], [18, 18]][k];

  // Feuille de papier : (ax, ay) et (bx, by) sont les axes de sa largeur et de sa hauteur.
  function feuille(f, x, y, ax, ay, bx, by, reste = 1) {
    c.save(); c.transform(ax, ay, bx, by, x, y);
    const l = 58, h = 74, coin = 17;
    c.beginPath(); c.rect(-l, -h, 2 * l, h * reste + h / 2); c.clip();
    c.beginPath(); c.moveTo(-l / 2 + 6, -h / 2); c.lineTo(l / 2 - coin, -h / 2); c.lineTo(l / 2, -h / 2 + coin); c.lineTo(l / 2, h / 2 - 6); c.quadraticCurveTo(l / 2, h / 2, l / 2 - 6, h / 2); c.lineTo(-l / 2 + 6, h / 2); c.quadraticCurveTo(-l / 2, h / 2, -l / 2, h / 2 - 6); c.lineTo(-l / 2, -h / 2 + 6); c.quadraticCurveTo(-l / 2, -h / 2, -l / 2 + 6, -h / 2);
    c.shadowColor = P.ombre; c.shadowBlur = 12 * echelle; c.shadowOffsetY = 6 * echelle; c.fillStyle = hsl(P.papier); c.fill(); c.shadowColor = 'transparent';
    c.strokeStyle = hsl(P.metal, sombre ? 10 : -14); c.lineWidth = 1; c.stroke();
    c.beginPath(); c.moveTo(l / 2 - coin, -h / 2); c.lineTo(l / 2 - coin, -h / 2 + coin); c.lineTo(l / 2, -h / 2 + coin); c.closePath(); c.fillStyle = hsl(P.papier, -14); c.fill();
    symbole(f, 0, -2, 36); c.fillStyle = hsl(P.papier, -16); rond(c, -18, 24, 36, 4, 2); c.fill();
    c.restore();
  }
  function symbole(f, x, y, t) {
    c.save(); c.translate(x, y); c.scale(t / 36, t / 36);
    rond(c, -18, -15, 36, 32, 6); c.fillStyle = hsl(f.teinte); c.fill(); c.fillStyle = c.strokeStyle = '#fff';
    if (f.i === 0) { c.beginPath(); c.moveTo(-5, -7); c.lineTo(9, 1); c.lineTo(-5, 9); c.closePath(); c.fill(); }
    if (f.i === 1) { c.beginPath(); c.moveTo(-14, 12); c.lineTo(-5, -1); c.lineTo(1, 6); c.lineTo(6, 1); c.lineTo(14, 12); c.closePath(); c.fill(); c.beginPath(); c.arc(7, -7, 3.4, 0, 7); c.fill(); }
    if (f.i === 2) { c.lineWidth = 3; c.lineCap = 'round'; c.beginPath(); for (const [a, b] of [[-7, 9], [1, 9], [9, 2]]) { c.moveTo(-10, a); c.lineTo(b, a); } c.stroke(); }
    c.restore();
  }

  const borne = t => Math.max(0, Math.min(1, t));
  const doux = t => { t = borne(t); return t < .5 ? 4 * t ** 3 : 1 - (2 - 2 * t) ** 3 / 2; };
  const mele = (a, b, t) => a + (b - a) * t;
  const courbe = (a, b, d, t) => { const u = 1 - t; return [0, 1].map(k => u ** 3 * a[k] + 3 * u * u * t * b[k] + 3 * u * t * t * d[0][k] + t ** 3 * d[1][k]); };

  // Déroulé d'un dépôt, en secondes : trajet, entrée dans le disque, montée, descente.
  const T_POSE = .7, T_ENTRE = 1.5, MONTEE = 1.7, DESCENTE = 1.5;
  const hautA = (f, k) => 1.15 + k * .42;
  const basA = (f, k) => hautA(f, f.n - 1) + MONTEE + .7 + k * .3;
  const finDe = f => basA(f, f.n - 1) + DESCENTE + .3;

  const bouche = () => ecran(LECTEUR.x, LECTEUR.y - 14, LECTEUR.haut);
  const casier = (f, k) => { const [a, b] = place(k); return ecran(f.canalX + a, f.canalY + b, Z_CANAL + 10 + flotte(f)); };
  const tuile = f => surEcran(72 + f.i * 45, 74);
  const flotte = f => immobile ? 0 : Math.sin(temps * 1.1 + f.i * 1.9) * 3;

  function cube(f, x, y, t = 1, alpha = 1) {
    c.globalAlpha = alpha; c.drawImage(cubes[f.i], x - 32 * t, y - 44 * t, 64 * t, 64 * t); c.globalAlpha = 1;
  }

  let temps = 0, tenu = null, survol = false;
  function dessiner() {
    c.setTransform(1, 0, 0, 1, 0, 0); c.clearRect(0, 0, toile.width, toile.height);
    c.drawImage(decor, 0, 0); c.scale(echelle, echelle);
    const actif = FICHIERS.some(f => f.t > T_POSE - .3 && f.t < hautA(f, f.n - 1) + .4);

    // chemins entre les deux PC et les canaux
    c.lineWidth = 1.6; c.lineCap = 'round'; c.setLineDash([.1, 7]); c.strokeStyle = P.fil;
    for (const f of FICHIERS) {
      const [a, b] = chemins(f);
      for (const p of [a, b]) { c.beginPath(); c.moveTo(...p[0]); c.bezierCurveTo(...p[1], ...p[2][0], ...p[2][1]); c.stroke(); }
    }
    c.setLineDash([]);

    // plateau du disque et bras de lecture
    const { x, y, haut } = LECTEUR;
    plan(c, x, y - 18, haut, () => {
      const r = 64, d = c.createConicGradient(temps * (actif ? 5 : 1), 0, 0), m = sombre ? [212, 16, 58] : [212, 18, 78];
      for (let k = 0; k <= 8; k++) d.addColorStop(k / 8, hsl(m, k % 2 ? 14 : -12));
      c.beginPath(); c.arc(3, 3, r, 0, 7); c.fillStyle = 'rgba(0,0,0,.35)'; c.fill();
      c.beginPath(); c.arc(0, 0, r, 0, 7); c.fillStyle = d; c.fill();
      c.lineWidth = 1; for (const q of [58, 47, 36]) { c.beginPath(); c.arc(0, 0, q, 0, 7); c.strokeStyle = 'rgba(20,40,66,.16)'; c.stroke(); }
      if (actif || survol) { c.beginPath(); c.arc(0, 0, survol ? 60 : 30 + (temps * 40) % 32, 0, 7); c.lineWidth = 5; c.strokeStyle = hsl([16, 80, 55], 0, survol ? .9 : .55); c.stroke(); }
      c.beginPath(); c.arc(0, 0, 18, 0, 7); c.fillStyle = hsl(P.metal, sombre ? 0 : -8); c.fill(); c.strokeStyle = 'rgba(255,255,255,.6)'; c.lineWidth = 1.5; c.stroke();
      c.beginPath(); c.arc(0, 0, 6, 0, 7); c.fillStyle = hsl(P.fonce, 6); c.fill();
      c.translate(-46, 84); c.rotate(-.42 + (actif ? Math.sin(temps * 9) * .11 : 0) - .1); // bras
      c.beginPath(); c.moveTo(-9, 4); c.lineTo(-3, -72); c.lineTo(4, -72); c.lineTo(9, 4); c.closePath();
      c.shadowColor = 'rgba(0,0,0,.4)'; c.shadowBlur = 5 * echelle; c.shadowOffsetY = 4 * echelle; c.fillStyle = hsl(P.metal, sombre ? 18 : -3); c.fill(); c.shadowColor = 'transparent';
      c.beginPath(); c.arc(0, 2, 12, 0, 7); c.fill(); c.beginPath(); c.arc(0, 2, 4, 0, 7); c.fillStyle = hsl(P.fonce, 8); c.fill();
      rond(c, -5, -78, 11, 9, 2); c.fillStyle = hsl([16, 71, 47]); c.fill();
    });

    // canaux, puis morceaux rangés
    for (const f of [FICHIERS[1], FICHIERS[0], FICHIERS[2]]) {
      const [a, b] = ecran(f.canalX, f.canalY, Z_CANAL), dy = flotte(f), e = echelle;
      c.drawImage(canaux, (a - 95) * e, (b - 104) * e, 190 * e, 166 * e, a - 95, b - 104 - dy, 190, 166);
      for (let k = 0; k < f.n; k++) if (f.t >= hautA(f, k) + MONTEE) cube(f, ...casier(f, k));
    }

    // l'écran du second PC
    for (const f of FICHIERS) {
      const q = borne((f.t - finDe(f) + .45) / .45); if (!q) continue;
      const { x, y, lx, ly, haut, ecran: e } = PORTABLE, [a, b] = ecran(x - lx / 2, y - ly / 2 + 4, haut), z = q < 1 ? 1 + Math.sin(q * Math.PI) * .22 : 1;
      c.save(); c.globalAlpha = q; c.transform(CX, CY, -.09, 1, a, b - e); symbole(f, 72 + f.i * 45, 74, 32 * z);
      rond(c, 57 + f.i * 45, 95, 30, 4.5, 2); c.fillStyle = hsl(P.papier, sombre ? -30 : -28); c.fill(); c.restore();
    }

    // feuilles posées, tenues ou en route vers le disque
    for (const f of FICHIERS) {
      const [sx, sy] = ecran(f.x, f.y, 0);
      if (f.t < 0) {
        const porte = tenu === f;
        if (porte) feuille(f, f.px, f.py, .98, .1, -.1, .98);
        else feuille(f, sx + f.px, sy + f.py, CX, CY * .98, -CX * .98, CY);
        continue;
      }
      if (f.t > T_ENTRE) continue;
      const q = doux(f.t / T_POSE), [mx, my] = bouche(), entre = borne((f.t - T_POSE) / (T_ENTRE - T_POSE)), chute = entre * 74;
      const x0 = f.lx, y0 = f.ly;
      feuille(f, mele(x0, mx, q), mele(y0, my - 40, q) - Math.sin(q * Math.PI) * 70 + chute, mele(CX, .87, q), mele(CY, .36, q), mele(-CX, 0, q), mele(CY, 1, q), 1 - entre);
    }

    // morceaux en vol : montée vers le canal, puis copie vers le second PC
    for (const f of FICHIERS) for (let k = 0; k < f.n; k++) {
      const [monte, descend] = chemins(f, k);
      let q = (f.t - hautA(f, k)) / MONTEE;
      if (f.t >= 0 && q > 0 && q < 1) cube(f, ...courbe(...monte, doux(q)), mele(.5, 1, borne(q * 4)), borne(q * 6));
      q = (f.t - basA(f, k)) / DESCENTE;
      if (f.t >= 0 && q > 0 && q < 1) cube(f, ...courbe(...descend, doux(q)), mele(1, .45, borne(q * 2 - 1)), 1 - borne(q * 8 - 7));
    }

  }
  function chemins(f, k = 0) {
    const a = bouche(), b = casier(f, k), d = tuile(f);
    return [
      [a, [a[0] + 6, a[1] - 150], [[b[0] - 30, b[1] + 130], b]],
      [b, [b[0] + 60, b[1] - 30], [[d[0] + 26, d[1] - 170], d]],
    ];
  }

  // ── Déroulé ───────────────────────────────────────────────────────────
  let seul = true, prochain = 1, avant = 0, demande = 0, visible = false, arret = false, fini = 0;
  function deposer(f) {
    if (f.t >= 0) return;
    const [sx, sy] = ecran(f.x, f.y, 0);
    [f.lx, f.ly] = tenu === f ? [f.px, f.py] : [sx + f.px, sy + f.py];
    f.px = f.py = 0; f.t = immobile ? 99 : 0;
    boutons[f.i].setAttribute('aria-disabled', 'true');
    dire(f);
  }
  function dire(f) {
    const morceaux = f.n > 1 ? `${f.n} morceaux montent` : 'Un seul morceau monte';
    const texte = f.t < hautA(f, 0) ? `${f.nom} entre dans le lecteur T: du premier PC.`
      : f.t < basA(f, 0) ? `${morceaux} dans le canal privé « ${f.canal} ».`
      : f.t < finDe(f) ? 'Le second PC lit le même canal.'
      : `${f.nom} est aussi dans le lecteur T: du second PC.`;
    if (etat.textContent !== texte) etat.textContent = texte;
  }
  function vider() {
    for (const f of FICHIERS) { f.t = -1; f.px = f.py = 0; boutons[f.i].removeAttribute('aria-disabled'); }
    etat.textContent = invite; fini = 0;
  }
  function image(maintenant) {
    demande = requestAnimationFrame(image);
    const pas = Math.min((maintenant - (avant || maintenant)) / 1000, .05);
    avant = maintenant; temps += pas;
    let dernier = null;
    for (const f of FICHIERS) {
      if (f.t >= 0 && f.t < finDe(f) + 1) { f.t += pas; if (!dernier || f.t < dernier.t) dernier = f; }
      if (f.t < 0 && tenu !== f) { f.px *= .84; f.py *= .84; }
    }
    if (dernier) dire(dernier);
    // Tant que personne n'y touche, la scène dépose elle-même les fichiers, un par un.
    // Quand tout est rangé, elle se vide et on peut recommencer.
    if (!dernier && temps > prochain) {
      const f = FICHIERS.find(q => q.t < 0);
      if (f) { if (seul) deposer(f); }
      else if (!fini) fini = temps + 4;
      else if (temps > fini) { vider(); prochain = temps + 1.2; }
    }
    dessiner();
  }
  function regler() {
    cancelAnimationFrame(demande); avant = 0;
    if (immobile) dessiner(); else if (visible && !arret) demande = requestAnimationFrame(image);
  }
  function reprendre() { // le visiteur prend la main : la démonstration s'arrête, l'état est annoncé
    etat.setAttribute('aria-live', 'polite'); seul = arret = false;
    if (!immobile) commande.textContent = 'Pause';
    regler();
  }

  boutons.forEach((b, i) => b.addEventListener('click', () => {
    if (b.getAttribute('aria-disabled') === 'true') return;
    deposer(FICHIERS[i]); reprendre();
  }));
  commande.addEventListener('click', () => {
    if (immobile) { vider(); dessiner(); return; }
    if (arret) { arret = false; seul = true; etat.removeAttribute('aria-live'); commande.textContent = 'Pause'; } else { arret = true; commande.textContent = 'Reprendre'; }
    regler();
  });

  // ── Glisser-déposer dans la scène ─────────────────────────────────────
  const point = e => { const r = toile.getBoundingClientRect(); return [(e.clientX - r.left) * LARGE / r.width, (e.clientY - r.top) * LARGE / r.width]; };
  const sous = ([x, y]) => FICHIERS.find(f => { const [sx, sy] = ecran(f.x, f.y, 0); return f.t < 0 && Math.abs(x - sx) / 62 + Math.abs(y - sy) / 40 < 1; });
  const dansDisque = ([x, y]) => { const [mx, my] = ecran(LECTEUR.x, LECTEUR.y, LECTEUR.haut); return Math.abs(x - mx) / 160 + Math.abs(y - my) / 105 < 1.1; };
  toile.addEventListener('pointerdown', e => {
    const p = point(e), f = sous(p); if (!f || immobile) return;
    e.preventDefault(); toile.setPointerCapture(e.pointerId);
    tenu = f; [f.px, f.py] = p; toile.classList.add('tient'); reprendre();
  });
  // Sur un fichier, le doigt glisse le fichier ; ailleurs, il fait défiler la page.
  toile.addEventListener('touchstart', e => { const t = e.touches[0]; if (!immobile && sous(point(t))) e.preventDefault(); }, { passive: false });
  toile.addEventListener('pointermove', e => {
    const p = point(e);
    if (tenu) { [tenu.px, tenu.py] = p; survol = dansDisque(p); } else toile.classList.toggle('sur-fichier', !immobile && !!sous(p));
  });
  const lacher = e => {
    if (!tenu) return;
    const f = tenu, p = point(e);
    if (e.type === 'pointerup' && dansDisque(p)) deposer(f);
    else { const [sx, sy] = ecran(f.x, f.y, 0); f.px -= sx; f.py -= sy; }
    tenu = null; survol = false; toile.classList.remove('tient');
  };
  toile.addEventListener('pointerup', lacher); toile.addEventListener('pointercancel', lacher);

  document.fonts.load('600 15px Outfit').then(() => {
    toile.hidden = false; zone.classList.add('scene-active');
    if (immobile) { // image fixe complète : un fichier arrivé, un autre en chemin
      FICHIERS[0].t = 99; FICHIERS[1].t = 2.75; commande.textContent = 'Tout remettre en place';
      etat.textContent = 'Mariage.mp4 est sur les deux PC. Photos.zip monte en morceaux dans son canal.';
      for (const f of [0, 1]) boutons[f].setAttribute('aria-disabled', 'true');
    }
    preparer(); dessiner();
    new ResizeObserver(() => { if (toile.width !== Math.round(toile.clientWidth * Math.min(devicePixelRatio || 1, 2))) { preparer(); dessiner(); } }).observe(toile);
    new MutationObserver(() => { if (sombre !== document.documentElement.classList.contains('dark')) { preparer(); dessiner(); } }).observe(document.documentElement, { attributeFilter: ['class'] });
    new IntersectionObserver(([e]) => { visible = e.isIntersecting; regler(); }).observe(toile);
  });
})();
