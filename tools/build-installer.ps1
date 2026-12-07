# SPDX-License-Identifier: FSL-1.1-ALv2
# Fabrique l'installateur de Kayzen Kloud : artifacts\KayzenKloud-Setup-<version>-<rid>.exe
#   1. publie l'application en version autonome (aucun runtime .NET à installer chez l'utilisateur) ;
#   2. l'emballe dans payload.zip ;
#   3. compile l'installateur (fichier unique) qui embarque cette archive ;
#   4. signe l'exécutable si un certificat est fourni (variables KAYZEN_SIGN_*), sinon le signale.

param(
    [string]$Runtime = "win-x64",
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"
$props = Join-Path $PSScriptRoot "..\telegram-api.local.props"
if (-not (Test-Path $props)) { throw "telegram-api.local.props absent : l'application ne pourrait pas se connecter à Telegram (voir README)." }
if (-not (Test-Path (Join-Path $PSScriptRoot "..\vendor\Dokan_x64.msi"))) {
    Write-Host "vendor\Dokan_x64.msi absent : l'installateur ne contiendra pas le pilote (lancez tools\get-dokan.ps1)." -ForegroundColor Yellow
}
$env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"; $env:AVALONIA_TELEMETRY_OPTOUT = "1"; $env:DOTNET_NOLOGO = "1"
$root = Split-Path -Parent $PSScriptRoot
$publish = Join-Path $root "artifacts\publish\$Runtime"
$payload = Join-Path $root "tools\Kayzen.Kloud.Setup\payload.zip"
$output = Join-Path $root "artifacts"

if (Test-Path $publish) { Remove-Item -Recurse -Force $publish }
dotnet publish (Join-Path $root "src\Kayzen.Kloud.App") -c $Configuration -r $Runtime --self-contained true -o $publish -p:DebugType=none
if ($LASTEXITCODE -ne 0) { throw "Publication de l'application en échec." }

# Fichiers de débogage des bibliothèques natives (≈ 100 Mo) : inutiles chez l'utilisateur.
Get-ChildItem $publish -Recurse -Filter *.pdb | Remove-Item -Force

if (Test-Path $payload) { Remove-Item -Force $payload }
Compress-Archive -Path (Join-Path $publish "*") -DestinationPath $payload -CompressionLevel Optimal

$setupOut = Join-Path $root "artifacts\setup\$Runtime"
dotnet publish (Join-Path $root "tools\Kayzen.Kloud.Setup") -c $Configuration -r $Runtime --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none -o $setupOut
if ($LASTEXITCODE -ne 0) { throw "Compilation de l'installateur en échec." }

$version = (Select-Xml -Path (Join-Path $root "Directory.Build.props") -XPath "//Version").Node.InnerText -replace '-.*$', ''
$final = Join-Path $output "KayzenKloud-Setup-$version-$Runtime.exe"
Copy-Item (Join-Path $setupOut "Kayzen Kloud Setup.exe") $final -Force
Remove-Item -Force $payload

if ($env:KAYZEN_SIGN_CERT_THUMBPRINT) {
    signtool sign /sha1 $env:KAYZEN_SIGN_CERT_THUMBPRINT /fd SHA256 /tr http://timestamp.digicert.com /td SHA256 $final
} else {
    Write-Host "Installateur NON signé (aucun certificat fourni) : Windows SmartScreen affichera un avertissement." -ForegroundColor Yellow
}

$size = [math]::Round((Get-Item $final).Length / 1MB, 1)
Write-Host "Installateur prêt : $final ($size Mo)"
