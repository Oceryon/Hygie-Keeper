# Essaie ce qui ne marche qu'en administrateur : réglages de Microsoft Defender, droits repris sur un programme, sceaux des
# sauvegardes, dossiers de données ancrés. Tout est remis comme avant, y compris en cas d'erreur.
# Usage, depuis la racine du dépôt, après « dotnet build -c Release » : pwsh -NoProfile -File outils\essai-administrateur.ps1
# Windows demande l'accord une fois. Le compte rendu s'affiche, et reste dans essai-administrateur.txt du dossier temporaire.
param([switch]$Eleve, [string]$Rapport = (Join-Path ([IO.Path]::GetTempPath()) 'essai-administrateur.txt'))
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
if (-not $Eleve) {
    Remove-Item $Rapport -ErrorAction SilentlyContinue
    Start-Process (Get-Process -Id $PID).Path -Verb RunAs -Wait -WindowStyle Hidden -ArgumentList '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$PSCommandPath`"", '-Eleve', '-Rapport', "`"$Rapport`""
    Get-Content $Rapport -Encoding UTF8
    exit
}
$script:echecs = 0
function Write-Verdict([string]$quoi, [bool]$ok) {
    if (-not $ok) { $script:echecs++ }
    Add-Content $Rapport ("{0}  {1}" -f ($(if ($ok) { 'OK    ' } else { 'ÉCHEC ' }), $quoi)) -Encoding UTF8
}
function Test-Partie([string]$nom, [scriptblock]$quoi) {
    try { & $quoi } catch { Write-Verdict "$nom : $($_.Exception.GetBaseException().Message)" $false }
}
$bin = Join-Path (Split-Path $PSScriptRoot) 'src\Hygie.App\bin\Release\net10.0-windows10.0.19041.0'
$donnees = Join-Path $env:ProgramData "hygie-essai-$PID"
$env:HYGIE_DONNEES = $donnees
Add-Type -Path (Join-Path $bin 'Hygie.Coeur.dll')

# --- Microsoft Defender ---
Test-Partie 'Defender' {
    if (-not [Hygie.Coeur.Securite.ProtectionsWindows]::DefenderVeille()) { Add-Content $Rapport 'SAUTÉ   Un autre antivirus protège ce PC' -Encoding UTF8; return }
    $avant = Get-MpPreference
    $regles = @{}
    for ($i = 0; $i -lt @($avant.AttackSurfaceReductionRules_Ids).Count; $i++) { $regles["$($avant.AttackSurfaceReductionRules_Ids[$i])"] = $avant.AttackSurfaceReductionRules_Actions[$i] }
    try {
        foreach ($r in [Hygie.Coeur.Securite.ReglagesDefender]::Tous) {
            [Hygie.Coeur.Securite.ReglagesDefender]::Regler($r.Id, $true)
            $allume = [Hygie.Coeur.Securite.ReglagesDefender]::Lire()[$r.Id]
            [Hygie.Coeur.Securite.ReglagesDefender]::Regler($r.Id, $false)
            Write-Verdict "Defender, « $($r.Nom) » : s'allume et s'éteint" ($allume -and -not [Hygie.Coeur.Securite.ReglagesDefender]::Lire()[$r.Id])
        }
    }
    finally {
        Set-MpPreference -PUAProtection $avant.PUAProtection -EnableNetworkProtection $avant.EnableNetworkProtection
        foreach ($id in $regles.Keys) { if ($id) { Add-MpPreference -AttackSurfaceReductionRules_Ids $id -AttackSurfaceReductionRules_Actions $regles[$id] } }
    }
    $apres = Get-MpPreference
    # Windows ne dit ses exclusions qu'à un administrateur : leur nombre doit être le même des deux côtés.
    $vraies = @(@($apres.ExclusionPath) + @($apres.ExclusionProcess) + @($apres.ExclusionExtension) | Where-Object { $_ } | Sort-Object -Unique).Count
    $lues = @([Hygie.Coeur.Securite.ARecognaitre]::Chercher() | Where-Object { $_.Cle -like 'exclusion *' }).Count
    Write-Verdict "Exclusions de Defender : $lues lues sur $vraies" ($lues -eq $vraies)
    Write-Verdict 'Defender remis exactement comme avant' ("$($apres.PUAProtection) $($apres.EnableNetworkProtection) $(@($apres.AttackSurfaceReductionRules_Ids | Where-Object { $_ } | Sort-Object))" -eq "$($avant.PUAProtection) $($avant.EnableNetworkProtection) $(@($avant.AttackSurfaceReductionRules_Ids | Where-Object { $_ } | Sort-Object))")
}

# --- Un programme de Program Files que tout le monde peut remplacer ---
Test-Partie 'Droits' {
    $dossier = Join-Path $env:ProgramFiles "Hygie essai $PID"
    $programme = Join-Path $dossier 'service.exe'
    New-Item -ItemType Directory $dossier | Out-Null
    try {
        Set-Content $programme 'essai'
        Write-Verdict 'Programme ordinaire de Program Files : protégé' ([Hygie.Coeur.Systeme.Emplacement]::EstProtege($programme))
        & "$env:SystemRoot\System32\icacls.exe" $programme /grant '*S-1-5-32-545:(F)' | Out-Null
        Write-Verdict 'Ouvert à tous : Hygie le voit' ([Hygie.Coeur.Systeme.Emplacement]::EstRemplacable($programme))
        $repris = [Hygie.Coeur.Systeme.Emplacement]::Reprendre($programme)
        Write-Verdict "« Réparer » : $repris fichier repris, de nouveau protégé" ($repris -eq 1 -and [Hygie.Coeur.Systeme.Emplacement]::EstProtege($programme))
    }
    finally { Remove-Item -Recurse -Force $dossier }
}

# --- Dossiers de données ---
Test-Partie 'Ancres' {
    New-Item -ItemType Directory -Force $donnees | Out-Null
    [Hygie.Coeur.Systeme.DossierDonnees]::Ancrer($donnees)
    $deplace = $true
    try { [IO.Directory]::Move("$donnees\journaux", "$donnees\ailleurs") } catch { $deplace = $false }
    Write-Verdict 'Dossier de données tenu : impossible de le renommer' (-not $deplace)
}

# --- Le lanceur, s'il est installé ---
Test-Partie 'Lanceur' {
    $installe = Join-Path $env:ProgramFiles 'Hygie\Hygie.Lanceur.exe'
    if (-not (Test-Path $installe)) { Add-Content $Rapport 'SAUTÉ   La version installée n''a pas encore le lanceur' -Encoding UTF8; return }
    $taches = @(Get-ScheduledTask -TaskName 'Hygie*' -ErrorAction SilentlyContinue)
    Write-Verdict "Les $($taches.Count) tâches d'Hygie passent par le lanceur" ($taches.Count -gt 0 -and -not @($taches | Where-Object { $_.Actions[0].Execute.Trim('"') -ne $installe }))
}
Add-Content $Rapport "$script:echecs échec(s)" -Encoding UTF8
Start-Process cmd.exe -WindowStyle Hidden -ArgumentList '/c', "ping -n 4 127.0.0.1 >nul & rmdir /s /q `"$donnees`""
