# Publie Hygie dans Program Files et (re)crée son raccourci du menu Démarrer.
# Sert aussi à mettre à jour une installation existante : Hygie se ferme d'elle-même, puis se rouvre à la fin.
# Windows demande ton accord une fois, pour la seule copie dans Program Files : Hygie peut s'ouvrir en administrateur,
# donc aucun programme sans ces droits ne doit pouvoir remplacer ses fichiers.
# Sa demande porte le nom de PowerShell, pas celui d'Hygie : c'est ce script, écrit en PowerShell, qui la pose.
# Usage : powershell -NoProfile -ExecutionPolicy Bypass -File outils\installer.ps1 [-SansOuvrir]
param([string]$Copier, [string]$Compte, [switch]$SansOuvrir)
$ErrorActionPreference = 'Stop'
$depot = Split-Path $PSScriptRoot
$cible = Join-Path $env:ProgramFiles 'Hygie'

# Second temps, en administrateur : ce script s'est relancé lui-même. Sa fenêtre se ferme aussitôt, d'où le fichier.
if ($Copier) {
    $compteRendu = "$Copier.txt"
    try {
        $premiere = -not (Test-Path (Join-Path $cible 'Hygie.exe'))
        # En miroir : les fichiers que la nouvelle version n'utilise plus disparaissent.
        robocopy $Copier $cible /MIR /R:2 /W:1 /NFL /NDL /NJH /NJS /NP | Out-Null
        if ($LASTEXITCODE -ge 8) { throw "Copie incomplète dans $cible (code robocopy $LASTEXITCODE) : relance ce script." }
        # L'ouverture en administrateur s'active à la première installation ; ensuite, le choix fait dans les Réglages est gardé.
        if ($premiere) {
            $p = Start-Process (Join-Path $cible 'Hygie.exe') '--activer-administrateur', $Compte -PassThru -Wait
            if ($p.ExitCode -ne 0) { [IO.File]::WriteAllText($compteRendu, "Hygie est installée, mais s'ouvrira sans droits d'administrateur : détail dans %LocalAppData%\Hygie\erreurs.log.") }
        }
        exit 0
    }
    catch { [IO.File]::WriteAllText($compteRendu, $_.Exception.Message); exit 1 }
}

$aLaMain = "quitte-la avant de la mettre à jour (clic droit sur son icône près de l'horloge, « Quitter »)."
$installee = Join-Path $cible 'Hygie.exe'
# Avant la version 1.20, Hygie ne sait pas se fermer sur demande : elle ouvrirait sa fenêtre.
$obeit = (Test-Path $installee) -and [version]((Get-Item $installee).VersionInfo.FileVersion) -ge [version]'1.20'
if (Get-Process NettoyeurPC -ErrorAction SilentlyContinue) { throw "NettoyeurPC est ouvert : $aLaMain" }
if (-not $obeit -and (Get-Process Hygie -ErrorAction SilentlyContinue)) { throw "Hygie est ouverte : $aLaMain" }

# Publié à part : une publication ratée laisse l'installation en place intacte.
$neuf = Join-Path $env:LOCALAPPDATA 'Programs\Hygie.neuf'
if (Test-Path $neuf) { Remove-Item -Recurse -Force $neuf }
if (Test-Path "$neuf.txt") { Remove-Item -Force "$neuf.txt" }
dotnet publish (Join-Path $depot 'src\Hygie.App') -c Release -o $neuf --nologo
if ($LASTEXITCODE -ne 0) { throw "Échec de la publication (code $LASTEXITCODE) : l'installation en place n'a pas changé." }

# Seulement maintenant que la nouvelle version est prête : la supervision s'arrête quelques secondes, pas une minute.
if (Get-Process Hygie -ErrorAction SilentlyContinue) {
    Write-Host "Hygie se ferme, le temps de la mise à jour."
    $fermeture = Start-Process $installee '--quitter' -Wait -PassThru
    if ($fermeture.ExitCode -ne 0) { throw "Hygie travaille encore, ou attend une réponse : laisse-la finir, ou $aLaMain" }
    # La place est rendue un instant avant que Windows ait fini de fermer le programme.
    Get-Process Hygie -ErrorAction SilentlyContinue | Wait-Process -Timeout 10 -ErrorAction SilentlyContinue
}

Write-Host ""
Write-Host "Windows va demander ton accord pour copier Hygie dans $cible." -ForegroundColor Yellow
Write-Host "Sa fenêtre affichera « Windows PowerShell », pas « Hygie » : c'est normal, c'est ce script qui demande." -ForegroundColor Yellow
Write-Host "Rien à l'écran ? Regarde si un bouclier clignote dans la barre des tâches. Tu as deux minutes."
Write-Host ""
$moi = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
try {
    $copie = Start-Process powershell -Verb RunAs -Wait -PassThru -WindowStyle Hidden -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`" -Copier `"$neuf`" -Compte $moi"
}
# Refus et absence de réponse donnent la même erreur ; la demande peut n'être qu'une icône de la barre des tâches.
catch { throw "Accord refusé, ou resté sans réponse : Windows n'attend que deux minutes, et sa demande peut n'être qu'un bouclier qui clignote dans la barre des tâches. L'installation en place n'a pas changé. $($_.Exception.Message)" }
$dit = if (Test-Path "$neuf.txt") { Get-Content -Raw -Encoding UTF8 "$neuf.txt"; Remove-Item -Force "$neuf.txt" }
if ($copie.ExitCode -ne 0) { throw "Copie impossible : $dit" }
if ($dit) { Write-Warning $dit }
Remove-Item -Recurse -Force $neuf

$raccourci = Join-Path ([Environment]::GetFolderPath('Programs')) 'Hygie Keeper.lnk'
$shell = New-Object -ComObject WScript.Shell
$lien = $shell.CreateShortcut($raccourci)
$lien.TargetPath = Join-Path $cible 'Hygie.exe'
$lien.WorkingDirectory = $cible
$lien.Description = 'Nettoyage et entretien du PC'
$lien.Save()
# Noms précédents : « Hygie » jusqu'à la version 1.3, « Hygie Cleaner » jusqu'à la version 1.16.
foreach ($nom in 'Hygie', 'Hygie Cleaner') {
    $ancienNom = Join-Path ([Environment]::GetFolderPath('Programs')) "$nom.lnk"
    if (Test-Path $ancienNom) { Remove-Item -Force $ancienNom }
}

# Reprise de NettoyeurPC, l'ancien nom : données et nettoyage planifié par l'application elle-même,
# puis retrait de l'ancienne installation et de son raccourci. --inscrire déclare aussi Hygie Keeper
# dans « Applications installées » de Windows, d'où il se désinstalle.
& (Join-Path $cible 'Hygie.exe') --inscrire | Out-Null
if ($LASTEXITCODE -ne 0) { throw "Hygie est copié dans $cible, mais ne s'est pas déclaré à Windows (code $LASTEXITCODE) : relance ce script." }
# Avant la version 1.15, Hygie s'installait dans le profil.
foreach ($nom in 'NettoyeurPC', 'Hygie') {
    $ancienne = Join-Path $env:LOCALAPPDATA "Programs\$nom"
    if (Test-Path (Join-Path $ancienne "$nom.exe")) { Remove-Item -Recurse -Force $ancienne; Write-Host "Ancienne installation retirée : $ancienne" }
}
$ancienRaccourci = Join-Path ([Environment]::GetFolderPath('Programs')) 'NettoyeurPC.lnk'
if (Test-Path $ancienRaccourci) { Remove-Item -Force $ancienRaccourci }

Write-Host "Hygie Keeper $((Get-Item (Join-Path $cible 'Hygie.exe')).VersionInfo.FileVersion) installé dans $cible ; raccourci : $raccourci"
if (-not $SansOuvrir) {
    Start-Process $raccourci
    Write-Host "Hygie Keeper s'ouvre."
}
