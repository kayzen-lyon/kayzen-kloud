<h1 align="center">Kayzen Kloud</h1>

<p align="center"><b>Votre compte Telegram en lecteur Windows : un disque T: dans l'Explorateur, rangé dans des canaux privés de votre compte. Gratuit, sans abonnement, sans serveur KAYZEN.</b></p>

<p align="center">
  <a href="https://kloud.kayzen-lyon.com"><img src="https://img.shields.io/badge/Site-kloud.kayzen--lyon.com-B7481F" alt="Site : kloud.kayzen-lyon.com"></a>
  <a href="https://kloud.kayzen-lyon.com"><img src="https://img.shields.io/badge/T%C3%A9l%C3%A9charger-gratuit-B7481F" alt="Télécharger : gratuit"></a>
  <a href="LICENSE.md"><img src="https://img.shields.io/badge/Licence-FSL--1.1--ALv2-1F3B61" alt="Licence : FSL-1.1-ALv2"></a>
  <a href="https://kloud.kayzen-lyon.com"><img src="https://img.shields.io/badge/Plateformes-Windows%2010%20%C2%B7%2011-0BBE6D" alt="Plateformes : Windows 10 · 11"></a>
</p>

<p align="center">
  <a href="https://kloud.kayzen-lyon.com"><img src="docs/captures/apercu-site.png" alt="Capture d'écran du site Kayzen Kloud" width="860"></a>
</p>

Kayzen Kloud transforme votre compte Telegram en lecteur Windows. Un lecteur (par défaut `T:`) apparaît dans l'Explorateur, et ce que vous y déposez est rangé dans des canaux privés de votre compte Telegram.

- **Connexion** par QR code (depuis l'application Telegram du téléphone) ou par numéro de téléphone, avec mot de passe de validation en deux étapes si besoin.
- **Un dossier = un canal privé** « Kloud · Nom ». Les fichiers posés à la racine vont dans le canal « Kayzen Kloud ».
- **Gros fichiers** découpés en morceaux de 1 Gio, puis reconstitués à la lecture.
- **Cache local** réglable : les parties déjà lues ne sont pas retéléchargées.
- **Synchronisation** automatique (5, 15, 30 ou 60 minutes) entre plusieurs PC, et copie en lecture seule des documents et photos des discussions choisies dans `T:\Telegram`.
- **Zone de notification** et lancement avec Windows. Fermer la fenêtre ne démonte pas le lecteur.

Aucun serveur Kayzen : ce PC parle directement à Telegram. La session est chiffrée avec le compte Windows (DPAPI) et reste sur le PC.

## À savoir avant de distribuer

- **Telegram n'est pas un service de sauvegarde garanti.** Un usage massif comme stockage peut être limité ou contraire à ses conditions d'utilisation. L'application le rappelle : gardez une autre copie des fichiers importants.
- **Les écritures passent d'abord par le disque local** (`%LocalAppData%\Kayzen\Kloud\envois`), puis sont envoyées en arrière-plan. Il faut donc de la place locale pour les gros fichiers (2 Go de marge sont exigés).
- **Le lecteur nécessite le pilote Dokany** (LGPL, gratuit). L'application propose de l'installer, ce qui demande l'autorisation administrateur une fois.

## Identifiants de l'API Telegram

Chaque application cliente doit avoir son propre `api_id` / `api_hash`.

1. Connectez-vous sur https://my.telegram.org, rubrique **API development tools**, et créez l'application « Kayzen Kloud ».
2. Créez à la racine du dépôt le fichier `telegram-api.local.props`. Il est exclu de Git par `.gitignore` :

```xml
<Project>
  <PropertyGroup>
    <KloudTelegramApiId>1234567</KloudTelegramApiId>
    <KloudTelegramApiHash>0123456789abcdef0123456789abcdef</KloudTelegramApiHash>
  </PropertyGroup>
</Project>
```

Les identifiants sont intégrés à la compilation. Pour un essai sans ce fichier, définissez plutôt les variables d'environnement `KAYZEN_KLOUD_API_ID` et `KAYZEN_KLOUD_API_HASH`.

## Compiler, tester, installer

Prérequis : SDK .NET 10.

```powershell
.\verifier.cmd
```

```powershell
dotnet run --project src\Kayzen.Kloud.App
```

Installateur (par utilisateur, sans droits administrateur, dans `%LocalAppData%\Programs\Kayzen Kloud`) :

```powershell
.\tools\get-dokan.ps1
```

```powershell
.\tools\build-installer.ps1
```

`get-dokan.ps1` télécharge `Dokan_x64.msi` v2.3.1 depuis GitHub dans `vendor\` et vérifie son empreinte SHA-256. Sans certificat de signature (`KAYZEN_SIGN_CERT_THUMBPRINT`), Windows SmartScreen affichera un avertissement.

## Organisation

| Dossier | Rôle |
|---|---|
| `src/Kayzen.Kloud.Core` | Index SQLite, moteur de fichiers, file d'envoi, cache, synchronisation |
| `src/Kayzen.Kloud.Telegram` | Connexion et stockage Telegram (WTelegramClient) |
| `src/Kayzen.Kloud.Drive` | Lecteur virtuel (DokanNet) |
| `src/Kayzen.Kloud.App` | Interface Avalonia, zone de notification |
| `tools/Kayzen.Kloud.Setup` | Installateur |

Données locales : `%LocalAppData%\Kayzen\Kloud` (session, index, cache, envois en attente, réglages, journal).

## Licence

Functional Source License 1.1 (FSL-1.1-ALv2) : voir [LICENSE.md](LICENSE.md). Composants tiers : [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md). Kayzen Kloud n'est ni affilié à Telegram ni approuvé par Telegram.

---

<!-- kayzen-ecosysteme -->
## Écosystème KAYZEN

Ce projet fait partie des outils publiés par [KAYZEN](https://www.kayzen-lyon.com), agence web et studio produit à Lyon (Tarek Belhadj).
Autres outils : [Kleaner](https://kleaner.kayzen-lyon.com) (nettoyeur PC) · [KAYZEN Flux](https://flux.kayzen-lyon.com) (vidéos et musiques) · [DocuSûr](https://docusur.kayzen-lyon.com) (PDF locaux) · [Kreate](https://kreate.kayzen-lyon.com) (DESIGN.md) · [Konsent](https://konsent.kayzen-lyon.com) (audit RGPD) · [Kloud](https://kloud.kayzen-lyon.com) (Telegram en lecteur) · [Sillage](https://sillage.kayzen-lyon.com) (audience sans cookie) · [Nexus](https://nexus.kayzen-lyon.com) (SEO et IA) · [Sentinel](https://sentinel.kayzen-lyon.com) (pentest IA) · [Omnillink](https://omnillink.kayzen-lyon.com) (API de liens) · [Kosmos](https://kosmos.kayzen-lyon.com) (astronomie).

Un site, une application ou un outil sur mesure ? [Parlons-en](https://www.kayzen-lyon.com/contact) · contact@kayzen-lyon.fr
