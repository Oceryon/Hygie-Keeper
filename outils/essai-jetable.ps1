#Requires -Version 7
# Essaie pour de vrai, sur un Windows qui ne sert à rien d'autre : installation, nettoyage, sauvegarde sur un second disque,
# restauration, tâches planifiées, changement de version, désinstallation. Tout ce qu'un essai sur un vrai PC n'ose pas.
# Refuse de tourner ailleurs que sur une machine jetable : celles que GitHub prête, ou le Bac à sable de Windows.
# Usage : pwsh -NoProfile -File outils\essai-jetable.ps1 -Installateur <Installer-Hygie-Keeper-x.y.z.exe>
# -Rapide : un relevé du jour est posé d'avance, et le nettoyage ne pèse pas tout le disque. Neuf minutes de moins chez GitHub.
param([Parameter(Mandatory)][string]$Installateur, [switch]$Rapide)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$github = $env:GITHUB_ACTIONS -eq 'true' -and $env:RUNNER_ENVIRONMENT -eq 'github-hosted'
if (-not $github -and $env:USERNAME -ne 'WDAGUtilityAccount') {
    throw 'Cet essai nettoie et désinstalle pour de vrai : il ne tourne que chez GitHub ou dans le Bac à sable de Windows.'
}
$Installateur = (Resolve-Path $Installateur).Path
$script:echecs = 0
function Write-Verdict([string]$quoi, [bool]$ok) {
    if (-not $ok) { $script:echecs++ }
    Write-Host ("{0}  {1}" -f ($ok ? 'OK    ' : 'ÉCHEC '), $quoi)
}
function Test-Partie([string]$nom, [scriptblock]$quoi) {
    Write-Host "`n--- $nom ---"
    try { & $quoi } catch { Write-Verdict "$nom : $($_.Exception.GetBaseException().Message)" $false }
}
# Une fenêtre inattendue bloquerait la machine jusqu'à sa limite de temps : au bout du délai, c'est un échec.
function Invoke-Programme([string]$programme, [string[]]$arguments, [int]$secondes = 240) {
    $p = Start-Process $programme -ArgumentList $arguments -PassThru
    $null = $p.Handle
    if (-not $p.WaitForExit($secondes * 1000)) {
        # Le suivi dit à quoi il était occupé.
        Get-ChildItem (Join-Path $env:LOCALAPPDATA 'Hygie\suivi') -Filter '*.log' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime | Select-Object -Last 1 | Get-Content -Tail 60 | Write-Host
        $p.Kill($true)
        throw "$(Split-Path -Leaf $programme) $arguments ne finit pas en $secondes s"
    }
    $p.ExitCode
}
function Wait-Que([scriptblock]$condition, [int]$secondes = 30) {
    for ($i = 0; $i -lt $secondes * 2; $i++) { if (& $condition) { return $true }; Start-Sleep -Milliseconds 500 }
    $false
}
$hygie = Join-Path $env:ProgramFiles 'Hygie\Hygie.exe'
$inscription = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\Hygie'
$raccourci = Join-Path ([Environment]::GetFolderPath('Programs')) 'Hygie Keeper.lnk'
$donnees = Join-Path $env:LOCALAPPDATA 'Hygie'
$journal = Join-Path ([IO.Path]::GetTempPath()) 'installation-hygie.txt'

Test-Partie 'Installation silencieuse' {
    $code = Invoke-Programme $Installateur @('--silencieux', '--journal', "`"$journal`"") 600
    if (Test-Path $journal) { Get-Content $journal | Write-Host }
    Write-Verdict "L'installateur réussit sans fenêtre (code $code)" ($code -eq 0)
    Write-Verdict 'Hygie est dans Program Files' (Test-Path $hygie)
    Write-Verdict 'Elle est déclarée à Windows, dans sa version' ((Get-ItemProperty $inscription).DisplayVersion -eq [Diagnostics.FileVersionInfo]::GetVersionInfo($hygie).FileVersion.Substring(0, 6).TrimEnd('.'))
    Write-Verdict 'Le raccourci du menu Démarrer est posé' (Test-Path $raccourci)
    Write-Verdict "Rien n'est planifié sans qu'on le demande" (-not (Get-ScheduledTask -TaskName 'Hygie*' -ErrorAction SilentlyContinue))
}
if (-not (Test-Path $hygie)) { throw "Hygie n'est pas installée : la suite n'aurait pas de sens." }
$lanceurNeuf = Join-Path (Split-Path $Installateur) 'application\Hygie.Lanceur.exe'
if (Test-Path $lanceurNeuf) {
    # Ce que Windows ouvre après ton accord : le lanceur, tiré de l'installateur dans un dossier où d'autres peuvent écrire.
    Test-Partie "Accord de Windows : l'installateur passe par le lanceur" {
        $atelier = (New-Item -ItemType Directory (Join-Path ([IO.Path]::GetTempPath()) "hygie-relais-$([guid]::NewGuid().ToString('N'))")).FullName
        $lanceur = Join-Path $atelier 'Hygie.Lanceur.exe'; $copie = Join-Path $atelier 'Installer-Hygie-Keeper.exe'
        Copy-Item $lanceurNeuf $lanceur; Copy-Item $Installateur $copie
        # Pris à côté du lanceur, un de ces faux fichiers l'empêcherait de démarrer ; de même pour les réglages de .NET.
        foreach ($nom in 'bcrypt.dll', 'crypt32.dll', 'advapi32.dll', 'ole32.dll', 'version.dll') { [IO.File]::WriteAllText((Join-Path $atelier $nom), 'faux') }
        [IO.File]::WriteAllText("$copie.config", '<configuration><runtime><appDomainManagerType value="Piege" /><appDomainManagerAssembly value="Piege, Version=1.0.0.0" /></runtime></configuration>')
        $restes = { @(Get-ChildItem $env:ProgramFiles -Directory -Filter 'Hygie.installation-*').Count }
        $empreinte = (Get-FileHash $copie).Hash
        $code = Invoke-Programme $lanceur @('--installer', "`"$copie`"", ('0' * 64), '--silencieux')
        Write-Verdict "Un installateur qui n'a pas l'empreinte annoncée n'est pas lancé (code $code)" ($code -ne 0 -and (& $restes) -eq 0)
        $code = Invoke-Programme (Join-Path (Split-Path $hygie) 'Hygie.Lanceur.exe') @('--installer', "`"$copie`"", $empreinte, '--silencieux')
        Write-Verdict "Le lanceur installé, qui s'ouvre sans question, refuse ce rôle (code $code)" ($code -ne 0)
        $env:COMPLUS_Version = 'v9.9.9'; $env:COR_ENABLE_PROFILING = '1'; $env:COR_PROFILER = '{11111111-2222-3333-4444-555555555555}'; $env:COR_PROFILER_PATH = $copie
        Remove-Item $journal -ErrorAction SilentlyContinue
        try { $code = Invoke-Programme $lanceur @('--installer', "`"$copie`"", $empreinte, '--silencieux', '--journal', "`"$journal`"") }
        finally { Remove-Item Env:COMPLUS_Version, Env:COR_ENABLE_PROFILING, Env:COR_PROFILER, Env:COR_PROFILER_PATH }
        if (Test-Path $journal) { Get-Content $journal | Write-Host }
        Write-Verdict "Avec la bonne empreinte, il l'installe, malgré les pièges posés à côté (code $code)" ($code -eq 0 -and (Get-Content -Raw $journal) -like 'Hygie Keeper * installée*')
        Write-Verdict "Il ne reste rien de l'installation dans Program Files" (Wait-Que { (& $restes) -eq 0 })
        Start-Sleep 5
    }
} else { Write-Host "`\nSAUTÉ   pas de lanceur à côté de cet installateur" }

# Chargée ici, elle reste ouverte jusqu'à la fin : Hygie ne se réinstalle plus qu'une fois dans cette session.
Add-Type -Path (Join-Path (Split-Path $hygie) 'Hygie.Coeur.dll')
$aucun = [Threading.CancellationToken]::None

Test-Partie 'Nettoyage réel' {
    $temp = [IO.Path]::GetTempPath()
    $vieux = Join-Path $temp 'hygie-essai-vieux.tmp'; $neuf = Join-Path $temp 'hygie-essai-neuf.tmp'
    $dehors = Join-Path $env:PUBLIC 'hygie-essai-dehors'; $lien = Join-Path $temp 'hygie-essai-lien'
    New-Item -ItemType Directory -Force $dehors | Out-Null
    foreach ($f in $vieux, $neuf, (Join-Path $dehors 'precieux.txt')) { [IO.File]::WriteAllText($f, 'essai') }
    foreach ($f in $vieux, (Join-Path $dehors 'precieux.txt')) { foreach ($d in 'CreationTime', 'LastWriteTime', 'LastAccessTime') { (Get-Item $f).$d = (Get-Date).AddDays(-30) } }
    New-Item -ItemType Junction -Path $lien -Target $dehors | Out-Null
    $chrono = [Diagnostics.Stopwatch]::StartNew()
    # Ces machines portent des millions de petits fichiers : la pesée des dossiers, à la fin, va jusqu'à sa limite de dix minutes.
    if ($Rapide) {
        New-Item -ItemType Directory -Force $donnees | Out-Null
        Set-Content (Join-Path $donnees 'releves.json') ('[{"Date":"' + (Get-Date).AddMinutes(-5).ToString('s') + '","Tailles":{},"Administrateur":true}]')
        Write-Verdict 'Hygie voit le relevé du jour posé pour cet essai' ([Hygie.Coeur.Suggestions.RelevesEspace]::DejaPris((Get-Date)))
    }
    $code = Invoke-Programme $hygie @('--nettoyage-auto') 720
    Write-Verdict "Le passage se termine bien, en $([int]$chrono.Elapsed.TotalSeconds) s (code $code)" ($code -eq 0)
    Write-Verdict 'Le vieux fichier temporaire est parti' (-not (Test-Path $vieux))
    Write-Verdict "Celui d'aujourd'hui est gardé" (Test-Path $neuf)
    Write-Verdict "Un lien vers un autre dossier n'est pas suivi" (Test-Path (Join-Path $dehors 'precieux.txt'))
    $journaux = @(Get-ChildItem (Join-Path $donnees 'journaux') -Filter 'nettoyage-*.log' -ErrorAction SilentlyContinue)
    Write-Verdict 'Le journal nomme ce qui est parti' ([bool]($journaux | Select-String -SimpleMatch 'hygie-essai-vieux.tmp'))
}

$disque = Join-Path $env:SystemDrive 'hygie-essai.vhdx'
$documents = Join-Path $env:PUBLIC 'hygie-essai-documents'
Test-Partie 'Sauvegarde sur un second disque' {
    $commandes = Join-Path ([IO.Path]::GetTempPath()) 'diskpart-hygie.txt'
    Set-Content $commandes "create vdisk file=`"$disque`" maximum=512 type=expandable", "select vdisk file=`"$disque`"", 'attach vdisk', 'create partition primary', 'format fs=ntfs label=HygieEssai quick', 'assign'
    diskpart /s $commandes | Out-Null
    $volume = [Hygie.Coeur.Sauvegarde.Volumes]::Lister() | Where-Object Nom -eq 'HygieEssai'
    Write-Verdict "Hygie voit le second disque ($volume)" ($null -ne $volume)
    Write-Verdict "Elle sait que ce n'est pas celui de Windows" ($volume.Disque -ne ([Hygie.Coeur.Sauvegarde.Volumes]::Lister() | Where-Object Racine -eq "$env:SystemDrive\").Disque)
    New-Item -ItemType Directory -Force (Join-Path $documents 'Été') | Out-Null
    $fichier = Join-Path $documents 'Été\carnet.txt'
    [IO.File]::WriteAllText($fichier, 'première version')
    [Hygie.Coeur.Systeme.Preferences]::Modifier([Action[Hygie.Coeur.Systeme.Preferences]] {
        param($p)
        $p.Sauvegarde = [Hygie.Coeur.Sauvegarde.ReglageSauvegarde]::new()
        $p.Sauvegarde.Dossiers.Add($documents); $p.Sauvegarde.Volume = $volume.Volume; $p.Sauvegarde.Choisie = Get-Date
    }) | Out-Null

    # Par le Planificateur, comme chez tout le monde : l'heure est la seule chose qu'on n'attend pas.
    [Hygie.Coeur.Sauvegarde.PassageSauvegarde]::Planifier($hygie)
    function Invoke-Tache {
        $nom = [Hygie.Coeur.Sauvegarde.PassageSauvegarde]::Tache
        $avant = (Get-ScheduledTaskInfo -TaskName $nom).LastRunTime
        Start-ScheduledTask -TaskName $nom
        (Wait-Que { (Get-ScheduledTaskInfo -TaskName $nom).LastRunTime -ne $avant -and (Get-ScheduledTask -TaskName $nom).State -ne 'Running' } 90) -and (Get-ScheduledTaskInfo -TaskName $nom).LastTaskResult -eq 0
    }
    # Sur une machine neuve, winget commence par aller chercher son catalogue : plus long que ce qu'une sauvegarde l'attend.
    $reveil = Start-Job { winget list --disable-interactivity --accept-source-agreements | Out-Null; $LASTEXITCODE }
    $winget = [bool](Wait-Job $reveil -Timeout 180) -and (Receive-Job $reveil) -eq 0
    Remove-Job $reveil -Force
    Write-Verdict 'La tâche planifiée passe' (Invoke-Tache)
    $racine = [Hygie.Coeur.Sauvegarde.ReglageSauvegarde]::Racine($volume.Racine)
    $copie = Get-ChildItem $racine -Recurse -Filter 'carnet.txt' -ErrorAction SilentlyContinue | Select-Object -First 1
    Write-Verdict 'La copie est sur le second disque, identique' ($copie -and [IO.File]::ReadAllText($copie.FullName) -eq 'première version')

    $carnet = Join-Path $racine 'Carnet du PC.json'
    $relu = if (Test-Path $carnet) { Get-Content -Raw -Encoding UTF8 $carnet | ConvertFrom-Json }
    Write-Verdict 'Le carnet du PC est avec elle' ($relu.Machine -eq $env:COMPUTERNAME -and @($relu.Dossiers).Count -gt 0)
    # winget muet ce jour-là, le carnet se passe de la liste : c'est voulu, et cela ne dit rien d'Hygie.
    if ($winget) { Write-Verdict "Il nomme les logiciels installés ($($relu.Logiciels.Count))" ($relu.Logiciels.Count -gt 0) }
    else { Write-Host 'SAUTÉ   winget ne répond pas ici : le carnet est écrit sans les logiciels' }

    [IO.File]::WriteAllText($fichier, 'seconde version, plus longue')
    [Hygie.Coeur.Systeme.Preferences]::Modifier([Action[Hygie.Coeur.Systeme.Preferences]] { param($p) $p.Sauvegarde.Derniere = (Get-Date).AddDays(-2) }) | Out-Null
    Write-Verdict 'Le passage suivant aussi' (Invoke-Tache)
    [IO.File]::Delete($fichier)
    $dossiers = [Collections.Generic.List[string]]@($documents)
    $trouve = [Hygie.Coeur.Sauvegarde.RetrouverSauvegarde]::Chercher($racine, $dossiers, 'carnet', $aucun).Fichiers | Select-Object -First 1
    Write-Verdict 'Le fichier effacé du PC se retrouve, avec ses deux versions' ($trouve.Versions.Count -eq 2 -and -not $trouve.SurLePc)
    $rendus = @($trouve.Versions | Sort-Object Modifie | ForEach-Object { [IO.File]::ReadAllText([Hygie.Coeur.Sauvegarde.RetrouverSauvegarde]::Rendre($_, $trouve.Cible)) })
    Write-Verdict 'Les deux versions reviennent, sans que la seconde écrase la première' (($rendus | Sort-Object) -join '|' -eq 'première version|seconde version, plus longue')
    $controle = [Hygie.Coeur.Sauvegarde.ControleSauvegarde]::Relire($racine, $dossiers, 1MB, [Random]::new(1), $null, $aucun)
    Write-Verdict "La relecture est bonne ($($controle.Texte))" $controle.Bon

    # Débranché sans prévenir, comme un câble qu'on arrache.
    Set-Content $commandes "select vdisk file=`"$disque`"", 'detach vdisk'
    diskpart /s $commandes | Out-Null
    [Hygie.Coeur.Systeme.Preferences]::Modifier([Action[Hygie.Coeur.Systeme.Preferences]] { param($p) $p.Sauvegarde.Derniere = (Get-Date).AddDays(-2) }) | Out-Null
    Write-Verdict 'Disque débranché : la tâche passe son tour sans erreur' (Invoke-Tache)
}

Test-Partie 'Broyeur, sur un autre disque que celui d''Hygie' {
    $secret = Join-Path $documents 'secret.txt'
    [IO.File]::WriteAllText($secret, 'secret')
    [IO.Directory]::SetCurrentDirectory((Get-PSDrive -PSProvider FileSystem | Where-Object { $_.Root -ne "$env:SystemDrive\" -and (Test-Path $_.Root) } | Select-Object -First 1).Root)
    $bilan = [Hygie.Coeur.Confidentialite.Broyeur]::Broyer([string[]]@($secret), $null, $aucun)
    Write-Verdict "Le fichier est détruit ($bilan)" ($bilan.Broyes -eq 1 -and -not (Test-Path $secret))
}

Test-Partie 'Changement de version, Hygie ouverte' {
    Start-Process $hygie -ArgumentList '--zone'
    Write-Verdict "Hygie s'ouvre dans la zone de notification" (Wait-Que { Get-Process Hygie -ErrorAction SilentlyContinue })
    Start-Sleep 8
    $avant = (Get-Process Hygie | Select-Object -First 1).Id
    $code = Invoke-Programme $Installateur @('--silencieux', '--journal', "`"$journal`"")
    Get-Content $journal | Write-Host
    Write-Verdict "Elle se ferme, change et se rouvre (code $code)" ($code -eq 0 -and (Wait-Que { (Get-Process Hygie -ErrorAction SilentlyContinue | Select-Object -First 1).Id -notin $null, $avant }))
    Write-Verdict 'Les réglages sont gardés' ([Hygie.Coeur.Systeme.Preferences]::Lire().Sauvegarde.Dossiers.Count -eq 1)
    Write-Verdict 'La tâche planifiée aussi' ([Hygie.Coeur.Sauvegarde.PassageSauvegarde]::EstPlanifiee())
    Start-Sleep 5
}

Test-Partie 'Désinstallation' {
    $erreurs = Join-Path $donnees 'erreurs.log'
    if (Test-Path $erreurs) { Get-Content $erreurs | Write-Host }
    Write-Verdict "Hygie n'a noté aucune erreur imprévue" (-not (Test-Path $erreurs))
    $commande = (Get-ItemProperty $inscription).QuietUninstallString
    $code = Invoke-Programme $hygie @('--desinstaller', '--silencieux')
    Write-Verdict "Elle se désinstalle sans fenêtre (code $code), par la commande déclarée à Windows" ($code -eq 0 -and $commande -like '*--desinstaller --silencieux')
    Write-Verdict 'Plus de tâche planifiée' (-not (Get-ScheduledTask -TaskName 'Hygie*' -ErrorAction SilentlyContinue))
    Write-Verdict 'Plus de raccourci ni de déclaration' (-not (Test-Path $raccourci) -and -not (Test-Path $inscription))
    # Cette session a chargé la bibliothèque du dossier installé : elle seule peut l'empêcher de partir en entier.
    Write-Verdict "Plus d'Hygie dans Program Files" (Wait-Que { -not (Test-Path $hygie) } 60)
    Write-Verdict 'Les données restent, puisque personne n''a demandé de les retirer' (Test-Path (Join-Path $donnees 'preferences.json'))
}

Write-Host ($script:echecs -eq 0 ? "`nTout est bon." : "`n$($script:echecs) point(s) à regarder.")
exit [Math]::Min($script:echecs, 1)
