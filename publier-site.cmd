@echo off
rem Publie le site vitrine Kayzen Kloud sur Cloudflare Pages (projet "kloud").
cd /d "%~dp0site"
npx --yes wrangler@latest pages deploy . --project-name kloud --branch main --commit-dirty=true
pause
