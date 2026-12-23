#Requires -Version 7
# Écrit la fiche qui décrit Hygie Keeper à winget, le gestionnaire de paquets de Windows, pour une version déjà publiée.
# L'empreinte est celle du fichier que GitHub sert, pas celle d'une construction d'ici : c'est lui que winget prendra.
# Rien n'est proposé à Microsoft : le dossier rendu se joint à une demande de fusion sur github.com/microsoft/winget-pkgs.
# Usage : pwsh -NoProfile -File outils\winget.ps1 [-Version 1.36.0] [-Sortie dossier]
param([string]$Version, [string]$Sortie)
$ErrorActionPreference = 'Stop'
$depot = Split-Path $PSScriptRoot
if (-not $Version) { $Version = ([xml](Get-Content -Raw (Join-Path $depot 'Directory.Build.props'))).Project.PropertyGroup.Version }
if (-not $Sortie) { $Sortie = Join-Path $depot 'publication\winget' }
$identifiant = 'Oceryon.HygieKeeper'
$adresse = 'https://github.com/Oceryon/Hygie-Keeper'
$fichier = "$adresse/releases/download/v$Version/Installer-Hygie-Keeper-$Version.exe"
$annonce = Invoke-RestMethod "$adresse/releases/download/v$Version/hygie.json"
if ($annonce.version -ne $Version) { throw "L'annonce en ligne parle de la version $($annonce.version), pas de la $Version." }
$jour = [datetime]::ParseExact($annonce.date, 'dd/MM/yyyy', [cultureinfo]::InvariantCulture).ToString('yyyy-MM-dd')

$dossier = Join-Path $Sortie "manifests\o\Oceryon\HygieKeeper\$Version"
New-Item -ItemType Directory -Force $dossier | Out-Null
function Write-Fiche([string]$suffixe, [string]$type, [string]$corps) {
    $texte = "# yaml-language-server: `$schema=https://aka.ms/winget-manifest.$type.1.9.0.schema.json`n`nPackageIdentifier: $identifiant`nPackageVersion: $Version`n$($corps.Trim())`nManifestType: $type`nManifestVersion: 1.9.0`n"
    [IO.File]::WriteAllText((Join-Path $dossier "$identifiant$suffixe.yaml"), ($texte -replace "`r", ''))
}
Write-Fiche '' 'version' 'DefaultLocale: fr-FR'
Write-Fiche '.installer' 'installer' @"
Platform:
- Windows.Desktop
MinimumOSVersion: 10.0.19041.0
InstallerType: exe
Scope: user
InstallModes:
- interactive
- silent
- silentWithProgress
InstallerSwitches:
  Silent: --silencieux
  SilentWithProgress: --silencieux
  Log: --journal "<LOGPATH>"
UpgradeBehavior: install
ElevationRequirement: elevatesSelf
ReleaseDate: $jour
Dependencies:
  PackageDependencies:
  - PackageIdentifier: Microsoft.DotNet.DesktopRuntime.10
AppsAndFeaturesEntries:
- DisplayName: Hygie Keeper
  Publisher: Oceryon
  ProductCode: Hygie
Installers:
- Architecture: x64
  InstallerUrl: $fichier
  InstallerSha256: $($annonce.sha256)
"@
Write-Fiche '.locale.fr-FR' 'defaultLocale' @"
PackageLocale: fr-FR
Publisher: Oceryon
PublisherUrl: https://github.com/Oceryon
PublisherSupportUrl: $adresse/issues
PackageName: Hygie Keeper
PackageUrl: $adresse
License: GPL-3.0-or-later
LicenseUrl: $adresse/blob/main/LICENSE
ShortDescription: Nettoie, range et surveille un PC Windows 11, sans publicité ni collecte.
Description: Nettoyeur, désinstallateur, analyse du disque, mises à jour des logiciels, sauvegarde des fichiers et surveillance du système, dans une seule application. Rien n'est supprimé sans analyse ni aperçu. Interface en français.
Tags:
- desinstallateur
- mises-a-jour
- nettoyage
- sauvegarde
- windows-11
ReleaseNotesUrl: $adresse/releases/tag/v$Version
"@
if (Get-Command winget -ErrorAction SilentlyContinue) {
    winget validate --manifest $dossier --disable-interactivity | Out-Host
    # Un avertissement rend un code non nul, lui aussi : seul un manifeste refusé arrête tout.
    if ($LASTEXITCODE -notin 0, -1978335192) { throw "winget refuse cette fiche (code $LASTEXITCODE)." }
}
$dossier
