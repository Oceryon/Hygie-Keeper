# Publie NettoyeurPC dans %LocalAppData%\Programs\NettoyeurPC et (re)crée son raccourci du menu Démarrer.
# Sert aussi à mettre à jour une installation existante : ferme d'abord l'application.
# Usage : powershell -NoProfile -File outils\installer.ps1
$ErrorActionPreference = 'Stop'
$depot = Split-Path $PSScriptRoot
$cible = Join-Path $env:LOCALAPPDATA 'Programs\NettoyeurPC'

if (Get-Process NettoyeurPC -ErrorAction SilentlyContinue) {
    throw 'NettoyeurPC est ouvert : ferme-le avant de le mettre à jour.'
}

dotnet publish (Join-Path $depot 'src\NettoyeurPC.App') -c Release -o $cible --nologo
if ($LASTEXITCODE -ne 0) { throw "Échec de la publication (code $LASTEXITCODE)." }

$raccourci = Join-Path ([Environment]::GetFolderPath('Programs')) 'NettoyeurPC.lnk'
$shell = New-Object -ComObject WScript.Shell
$lien = $shell.CreateShortcut($raccourci)
$lien.TargetPath = Join-Path $cible 'NettoyeurPC.exe'
$lien.WorkingDirectory = $cible
$lien.Description = 'Nettoyage et entretien du PC'
$lien.Save()

Write-Host "NettoyeurPC installé dans $cible ; raccourci : $raccourci"
