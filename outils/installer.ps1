# Compile Hygie depuis les sources, puis lance son installateur : pour qui travaille sur le code.
# Pour s'en servir seulement, télécharger l'installateur : https://github.com/Oceryon/Hygie-Keeper/releases
# Usage : powershell -NoProfile -ExecutionPolicy Bypass -File outils\installer.ps1
$ErrorActionPreference = 'Stop'
$installateur = & (Join-Path $PSScriptRoot 'construire.ps1') | Select-Object -Last 1
# Déjà installée, Hygie se met à jour sans autre question que celle de Windows ; sinon, la fenêtre présente les choix.
$arguments = if (Test-Path (Join-Path $env:ProgramFiles 'Hygie\Hygie.exe')) { @{ ArgumentList = '--mise-a-jour' } } else { @{} }
$p = Start-Process $installateur @arguments -PassThru -Wait
if ($p.ExitCode -ne 0) { throw "L'installation n'est pas allée au bout." }
Write-Host "Hygie Keeper est installée."
