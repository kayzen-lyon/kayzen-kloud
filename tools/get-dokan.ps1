# SPDX-License-Identifier: FSL-1.1-ALv2
# Télécharge le programme d'installation du pilote Dokany (LGPL) dans vendor\, pour l'embarquer avec Kayzen Kloud.
# L'empreinte SHA-256 est vérifiée : un fichier différent est supprimé et le script s'arrête.

$ErrorActionPreference = "Stop"
$version = "v2.3.1.1000"
$expected = "69ff8cb37bfec3a75921c85ffd1c6370b50a9ec4ecef2cf3a009d488dcbf5465"
$vendor = Join-Path (Split-Path -Parent $PSScriptRoot) "vendor"
New-Item -ItemType Directory -Force $vendor | Out-Null

$msi = Join-Path $vendor "Dokan_x64.msi"
Invoke-WebRequest "https://github.com/dokan-dev/dokany/releases/download/$version/Dokan_x64.msi" -OutFile $msi -UseBasicParsing
$hash = (Get-FileHash $msi -Algorithm SHA256).Hash.ToLowerInvariant()
if ($hash -ne $expected) {
    Remove-Item -Force $msi
    throw "Empreinte inattendue pour Dokan_x64.msi ($hash) : fichier supprimé."
}

Invoke-WebRequest "https://raw.githubusercontent.com/dokan-dev/dokany/$version/license.lgpl.txt" `
    -OutFile (Join-Path $vendor "DOKANY-LICENSE.txt") -UseBasicParsing
Write-Host "Pilote Dokany $version prêt dans $vendor (empreinte vérifiée)."
