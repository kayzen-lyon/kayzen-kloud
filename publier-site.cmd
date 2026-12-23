@echo off
rem Publie le site vitrine Kayzen Kloud sur Cloudflare Pages (projet "kloud").
rem A lancer depuis la racine : le dossier functions (formulaire de contact) doit etre publie avec le site.
cd /d "%~dp0"
npx --yes wrangler@latest pages deploy site --project-name kloud --branch main --commit-dirty=true
pause
