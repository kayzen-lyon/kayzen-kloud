# PRD — Refonte de kloud.kayzen-lyon.com (2026-12-15)

## Constat (production du 2026-12-15)
- Site statique (`site/`, 11 pages HTML + `assets/site.css` et `site.js` repris de www), Cloudflare Pages, projet `kloud`, branche de production `main`, envoi direct (`publier-site.cmd`). La production est identique à `origin/main` (b126c0b) aux fins de ligne près.
- Lighthouse mobile de la production (avant) : performance 80, accessibilité 100, bonnes pratiques 100, SEO 100 (fichier `lighthouse-prod-avant.json`).
- Enveloppe déjà très proche de www : mêmes jetons de couleur, Outfit + Plus Jakarta Sans, bandeau, en-tête intelligent, méga-menu, panneau d'accessibilité, progression + retour en haut, pied de page en ligne avec 6 applications.
- Écarts relevés par rapport à www :
  1. Pas de sélecteur de langue dans l'en-tête.
  2. Pas d'appel à l'action vers www (« Réserver un échange de 30 min »).
  3. Méga-menu et menu mobile ne mènent qu'à des pages de Kloud, pas vers www ni les autres applications.
  4. Mentions légales : pas de SIREN, mention « article 293 B du CGI » à remplacer, forme à écrire « KAYZEN EI », nom du dirigeant dans des pages non juridiques (Utilisation de l'IA).
  5. Adresse : carte de contact et JSON-LD donnent le siège (rue Pierre Termier) ; la règle du groupe est les locaux (6 Rue de Bourgogne) hors documents juridiques.
  6. « Lyon » dans le contenu (pied de page, carte de contact, FAQ, JSON-LD) alors que le positionnement est France + Europe.
  7. Description de l'accueil à 186 caractères (limite 155) ; aucun `hreflang`.
  8. JSON-LD : Organisation sur l'ancien hôte `kayzen-lyon.com`, sans lien avec l'identifiant de www.

## Cible
Même enveloppe que www, mentions identiques à celles du groupe, contenu France + Europe, un seul appel à l'action propre au produit (téléchargement) suivi de « Réserver un échange de 30 min », sélecteur de langue pilotant uniquement les langues existantes (le français seul aujourd'hui), contrôles verts, préversion puis publication.

## Lots
0. Repérage, audit, ce PRD et le suivi.
1. Gabarit : sélecteur de langue, appel à l'action vers www, entrées du groupe dans le méga-menu et le menu mobile, libellés alignés.
2. Mentions légales et identité : bloc `faits-legaux.md` partout.
3. Contenu français : « Lyon » retiré, métadonnées, FAQ cohérente avec le JSON-LD, faits datés.
4. Langues : `hreflang` (fr + x-default), liste de langues pilotée par une configuration, aucune langue ajoutée.
5. Contrôles : balises, liens internes, sitemap, `npm audit` (sans objet : pas de package.json pour le site), Lighthouse, captures 375 et 1440 px.
6. Préversion Pages (`--branch refonte`), contrôles curl.
7. Publication si tout est vert.

## Décisions prises (sans question à Tarek, avec leur justification)
- **Base** : `main`. C'est la branche publiée (comparaison du HTML en ligne).
- **Sélecteur de langue** : affiché dans l'en-tête et le menu mobile, avec le seul français pour le moment. Raison : la consigne exige un sélecteur et interdit de proposer une langue sans contenu ; la liste est écrite dans le gabarit commun (menu `#lang-menu` de chaque page) : une vague dédiée y ajoutera une entrée par langue.
- **Second appel à l'action** : le téléchargement reste premier (appel à l'action principal du produit) ; « Réserver un échange de 30 min » le remplace en second dans le héros et le bandeau final (https://www.kayzen-lyon.com/rendez-vous). Le lien « Lire la documentation » reste dans la navigation et le pied de page.
- **Devis** : « Obtenir mon devis » (https://www.kayzen-lyon.com/#devis) figure dans la bande « Le groupe KAYZEN » du méga-menu, pas dans le héros (Kloud est gratuit : deux boutons au plus).
- **Adresse** : locaux (6 Rue de Bourgogne, 69009 Lyon) pour la carte de contact et le JSON-LD ; siège (6 rue Pierre Termier) dans les seules pages juridiques.
- **« Lyon »** : retiré du contenu, conservé dans les adresses.
- **TVA** : « TVA non applicable, art. L. 233-3 du CIBS » (décision de Tarek du 2026-12-15).
- **Hébergeur** : Cloudflare (en-tête `Server: cloudflare`), GitHub pour les fichiers d'installation, IONOS pour le nom de domaine : inchangés, déjà exacts.
- **Prix** : « 0 € » sans prix barré ; pas de paiement, donc pas de « paiement en trois étapes ».
- **Worker `kloud-contact`** : non touché.
- **Logos** : inchangés.
