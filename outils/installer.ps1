# Publie Hygie dans %LocalAppData%\Programs\Hygie et (re)crée son raccourci du menu Démarrer.
# Sert aussi à mettre à jour une installation existante : ferme d'abord l'application.
# Usage : powershell -NoProfile -File outils\installer.ps1
$ErrorActionPreference = 'Stop'
$depot = Split-Path $PSScriptRoot
$cible = Join-Path $env:LOCALAPPDATA 'Programs\Hygie'

if (Get-Process Hygie, NettoyeurPC -ErrorAction SilentlyContinue) {
    throw "L'application est ouverte : quitte-la avant de la mettre à jour (clic droit sur son icône près de l'horloge, « Quitter »)."
}

# Publié à part puis recopié en miroir : les fichiers que la nouvelle version n'utilise plus disparaissent,
# et une publication ratée laisse l'installation en place intacte.
$neuf = "$cible.neuf"
if (Test-Path $neuf) { Remove-Item -Recurse -Force $neuf }
dotnet publish (Join-Path $depot 'src\Hygie.App') -c Release -o $neuf --nologo
if ($LASTEXITCODE -ne 0) { throw "Échec de la publication (code $LASTEXITCODE) : l'installation en place n'a pas changé." }
robocopy $neuf $cible /MIR /R:2 /W:1 /NFL /NDL /NJH /NJS /NP | Out-Null
if ($LASTEXITCODE -ge 8) { throw "Copie incomplète dans $cible (code robocopy $LASTEXITCODE) : relance ce script." }
Remove-Item -Recurse -Force $neuf

$raccourci = Join-Path ([Environment]::GetFolderPath('Programs')) 'Hygie Cleaner.lnk'
$shell = New-Object -ComObject WScript.Shell
$lien = $shell.CreateShortcut($raccourci)
$lien.TargetPath = Join-Path $cible 'Hygie.exe'
$lien.WorkingDirectory = $cible
$lien.Description = 'Nettoyage et entretien du PC'
$lien.Save()
$ancienNom = Join-Path ([Environment]::GetFolderPath('Programs')) 'Hygie.lnk'
if (Test-Path $ancienNom) { Remove-Item -Force $ancienNom }

# Reprise de NettoyeurPC, l'ancien nom : données et nettoyage planifié par l'application elle-même,
# puis retrait de l'ancienne installation et de son raccourci. --inscrire déclare aussi Hygie Cleaner
# dans « Applications installées » de Windows, d'où il se désinstalle.
& (Join-Path $cible 'Hygie.exe') --inscrire | Out-Null
if ($LASTEXITCODE -ne 0) { throw "Hygie est copié dans $cible, mais ne s'est pas déclaré à Windows (code $LASTEXITCODE) : relance ce script." }
$ancienne = Join-Path $env:LOCALAPPDATA 'Programs\NettoyeurPC'
if (Test-Path $ancienne) { Remove-Item -Recurse -Force $ancienne; Write-Host "Ancienne installation retirée : $ancienne" }
$ancienRaccourci = Join-Path ([Environment]::GetFolderPath('Programs')) 'NettoyeurPC.lnk'
if (Test-Path $ancienRaccourci) { Remove-Item -Force $ancienRaccourci }

Write-Host "Hygie Cleaner installé dans $cible ; raccourci : $raccourci"
