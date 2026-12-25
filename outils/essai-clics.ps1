# Clique pour de vrai dans Hygie, sur une fenêtre placée hors de l'écran par l'outil de capture, avec des données d'essai.
# Aucun vrai réglage n'est touché ; le seul envoi à la Corbeille porte sur un fichier créé ici, retiré à la fin.
# Usage, depuis la racine du dépôt, après « dotnet build -c Release » : pwsh -NoProfile -File outils\essai-clics.ps1
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type -Namespace Essai -Name Fenetre -MemberDefinition '[DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);'
$AE = [System.Windows.Automation.AutomationElement]
$exe = Join-Path (Split-Path $PSScriptRoot) 'src\Hygie.App\bin\Release\net10.0-windows10.0.19041.0\Hygie.exe'
$base = Join-Path ([IO.Path]::GetTempPath()) 'hygie-essai-clics'
$echecs = 0
if (Test-Path $base) { Remove-Item -Recurse -Force $base }
$donnees = (New-Item -ItemType Directory -Force (Join-Path $base 'donnees')).FullName
$medias = (New-Item -ItemType Directory -Force (Join-Path $base 'medias')).FullName
[IO.File]::WriteAllBytes("$medias\essai-hygie-clic.mkv", (New-Object byte[] 3000000))
[IO.File]::WriteAllBytes("$medias\garde.jpg", (New-Object byte[] 1000))
$env:HYGIE_DONNEES = $donnees
$prefs = Join-Path $donnees 'preferences.json'

function Start-Page([string]$page, [int]$attente) {
    $script:p = Start-Process $exe -ArgumentList '--captures', "`"$base\captures`"", '--pages', "`"$page`"", '--attente', $attente -PassThru
    $cond = New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty, $script:p.Id)
    foreach ($i in 1..60) { Start-Sleep -Milliseconds 500; $f = $AE::RootElement.FindFirst('Children', $cond); if ($f) { return $f }; if ($script:p.HasExited) { break } }
    throw "Fenêtre introuvable pour « $page » : $(Get-Content "$base\captures\rapport.txt" -Encoding UTF8 -ErrorAction SilentlyContinue)"
}
function Find-Element($racine, [string]$nom, $type = [System.Windows.Automation.ControlType]::Button, [int]$secondes = 60, [int]$rang = 0) {
    $c = New-Object System.Windows.Automation.AndCondition(
        (New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, $nom)),
        (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $type)))
    $fin = (Get-Date).AddSeconds($secondes)
    do { $e = $racine.FindAll('Descendants', $c); if ($e.Count -gt $rang) { return $e[$rang] }; Start-Sleep -Milliseconds 300 } while ((Get-Date) -lt $fin)
    throw "« $nom » introuvable"
}
# Attend que l'écran montre ce qu'on cherche : un temps fixe échoue dès que le PC est chargé.
function Wait-Condition([scriptblock]$test, [int]$secondes = 30) {
    $fin = (Get-Date).AddSeconds($secondes)
    do { if (& $test) { return $true }; Start-Sleep -Milliseconds 500 } while ((Get-Date) -lt $fin)
    $false
}
function Invoke-Bouton($e) { $e.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep -Milliseconds 700 }
function Select-Onglet([string]$nom) { (Find-Element $f $nom ([System.Windows.Automation.ControlType]::TabItem)).GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep 1 }
function Get-Textes($racine) {
    $c = New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)
    @($racine.FindAll('Descendants', $c) | ForEach-Object { $_.Current.Name })
}
function Write-Verdict([string]$quoi, [bool]$ok) {
    if (-not $ok) { $script:echecs++ }
    "{0}  {1}" -f ($(if ($ok) { 'OK    ' } else { 'ÉCHEC ' }), $quoi)
}
# Windows garde chaque élément jeté en deux fichiers : $I (son chemin d'origine) et $R (son contenu).
function Remove-DeLaCorbeille([string]$chemin) {
    $sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    $corbeille = Join-Path (Split-Path -Qualifier $chemin) "\`$Recycle.Bin\$sid"
    foreach ($i in Get-ChildItem -LiteralPath $corbeille -Filter '$I*.mkv' -Force -ErrorAction SilentlyContinue) {
        if ([Text.Encoding]::Unicode.GetString([IO.File]::ReadAllBytes($i.FullName)).Contains($chemin)) {
            $contenu = Join-Path $corbeille ('$R' + $i.Name.Substring(2))
            $trouve = Test-Path -LiteralPath $contenu
            Remove-Item -LiteralPath $contenu, $i.FullName -Force
            return $trouve
        }
    }
    $false
}
# Le fichier de suivi de la session en cours, encore ouvert par Hygie.
function Get-Suivi { Get-ChildItem (Join-Path $donnees 'suivi') -Filter "hygie-*-$($script:p.Id).log" | Get-Content -Encoding UTF8 }
# L'outil de capture n'ouvre pas de boîte d'erreur : il la note dans son rapport, refait à chaque page.
$rapport = "$base\captures\rapport.txt"
$erreurs = @()
function Get-Erreurs { @(Get-Content $rapport -Encoding UTF8 -ErrorAction SilentlyContinue) -match '^ERREUR' }
function Stop-Essai {
    if (-not $script:p.HasExited) { Stop-Process -Id $script:p.Id }
    $script:p.WaitForExit()
    $script:erreurs += @(Get-Erreurs)
    Remove-Item $rapport -ErrorAction SilentlyContinue
}

try {
    # --- Suggestions ---
    $f = Start-Page 'Suggestions' 90
    $b = Find-Element $f 'Dans un mois' -secondes 120
    Invoke-Bouton $b
    $e = (Get-Content -Raw -Encoding UTF8 $prefs | ConvertFrom-Json).SuggestionsEcartees
    $premier = @($e.PSObject.Properties)[0]
    Write-Verdict "« Dans un mois » : $($premier.Name) écarté jusqu'au $($premier.Value)" (([datetime]$premier.Value - (Get-Date)).TotalDays -gt 25)
    Invoke-Bouton (Find-Element $f 'Ne plus proposer')
    $e = (Get-Content -Raw -Encoding UTF8 $prefs | ConvertFrom-Json).SuggestionsEcartees
    Write-Verdict "« Ne plus proposer » : $(@($e.PSObject.Properties).Count) écartées, dont une pour toujours" (@($e.PSObject.Properties | Where-Object { $null -eq $_.Value }).Count -eq 1)
    Invoke-Bouton (Find-Element $f 'Annuler cette réponse')
    $e = (Get-Content -Raw -Encoding UTF8 $prefs | ConvertFrom-Json).SuggestionsEcartees
    Write-Verdict "« Annuler » défait la dernière réponse, et elle seule" (@($e.PSObject.Properties).Count -eq 1 -and @($e.PSObject.Properties)[0].Name -eq $premier.Name)
    Invoke-Bouton (Find-Element $f 'Compris')
    $c = (Get-Content -Raw -Encoding UTF8 $prefs | ConvertFrom-Json).ConseilsCompris
    Write-Verdict "« Compris » : $($c -join ', ')" (@($c).Count -eq 1)
    Invoke-Bouton (Find-Element $f 'Tout reproposer')
    $e = (Get-Content -Raw -Encoding UTF8 $prefs | ConvertFrom-Json).SuggestionsEcartees
    Write-Verdict '« Tout reproposer » vide la liste' (@($e.PSObject.Properties).Count -eq 0)
    # Proposé seulement sur un PC sans nettoyage automatique.
    $planifier = try { Find-Element $f 'Planifier' -secondes 2 } catch { $null }
    if ($planifier) {
        Invoke-Bouton $planifier
        Write-Verdict '« Planifier » ouvre les Réglages' ((Get-Textes $f) -contains 'Nettoyage planifié')
    }
    else { 'SAUTÉ   « Planifier » : pas proposé sur ce PC' }
    Stop-Essai

    # --- Ça ne marche pas : chaque tuile regarde ce PC ; aucun geste n'est fait ---
    $f = Start-Page 'Ça ne marche pas' 120
    $choisir = [System.Windows.Automation.SelectionItemPattern]::Pattern
    foreach ($tuile in @('Pas de son', "On ne m'entend pas", 'Caméra noire', "Pas d'Internet", 'Bluetooth', "L'imprimante", 'Clé ou disque USB')) {
        $t = (Find-Element $f $tuile ([System.Windows.Automation.ControlType]::RadioButton)).GetCurrentPattern($choisir)
        $t.Select(); Start-Sleep -Milliseconds 300
        $fini = Wait-Condition { $script:lus = @(Get-Textes $f); $t.Current.IsSelected -and -not ($lus -match '^Hygie regarde…') -and [bool]($lus -match "^À voir d'abord|^Hygie n'a rien trouvé") } 30
        Write-Verdict "$tuile : $(@($lus -match "^À voir d'abord|^Hygie n'a rien trouvé")[0])" ($fini -and -not ($lus -match "n'a pas répondu :"))
    }
    Stop-Essai

    # --- Ce qu'un programme occupe : la première ligne de la liste suffit, le PC de chacun en a une ---
    $f = Start-Page 'Programmes' 90
    $ligneP = [System.Windows.Automation.ControlType]::DataItem
    $c = New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $ligneP)
    $null = Wait-Condition { $script:ligne = $f.FindFirst('Descendants', $c); $null -ne $script:ligne } 40
    $ligne.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Invoke-Bouton (Find-Element $f "Ce qu'il occupe")
    Write-Verdict "Programmes : la place prise se pèse" (Wait-Condition { [bool]((Get-Textes $f) -match "^« .+ » (occupe |: Hygie n'a trouvé)") } 40)
    Invoke-Bouton (Find-Element $f 'Fermer le détail de la place')
    Write-Verdict 'Programmes : le détail se referme' (Wait-Condition { -not ((Get-Textes $f) -match "^« .+ » (occupe |: Hygie n'a trouvé)") } 5)
    Stop-Essai

    # --- Une arnaque : la case cochée fait paraître les gestes, et reste ---
    $caseA = [System.Windows.Automation.ControlType]::CheckBox
    $f = Start-Page 'Une arnaque ?' 60
    (Find-Element $f "Quelqu'un a pris la main sur mon PC" $caseA).GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
    Write-Verdict 'Une arnaque : les gestes paraissent, couper Internet en premier' (Wait-Condition { [bool]((Get-Textes $f) -match '^1\. Couper Internet') })
    Write-Verdict 'Une arnaque : la case est retenue' (Wait-Condition { (Get-Content -Raw -Encoding UTF8 $prefs | ConvertFrom-Json).ArnaqueCas -in 1, 'Main' } 10)
    Stop-Essai

    # --- Demander de l'aide : le texte de ce PC, sans son nom ni celui de son compte ---
    $f = Start-Page "Demander de l'aide" 60
    Invoke-Bouton (Find-Element $f 'Préparer le texte')
    $lire = { $script:texte = (Find-Element $f 'Le texte à donner, que tu peux corriger' ([System.Windows.Automation.ControlType]::Edit) 2).GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value; $texte.Length -gt 200 }
    $pret = Wait-Condition { try { & $lire } catch { $false } } 50
    Write-Verdict "Demander de l'aide : le texte est prêt ($($texte.Length) caractères)" $pret
    Write-Verdict "Demander de l'aide : ni nom de compte, ni nom de PC" ($pret -and $texte -notmatch [regex]::Escape($env:USERNAME) -and $texte -notmatch [regex]::Escape($env:COMPUTERNAME))
    Stop-Essai

    # --- Essayer le matériel : ce que dit Windows, puis les fenêtres de l'écran et du clavier ---
    $f = Start-Page 'Examen du matériel' 90
    Invoke-Bouton (Find-Element $f 'Regarder ce PC')
    Write-Verdict 'Examen : Windows a répondu' (Wait-Condition { @(Get-Textes $f) -contains 'Écrans bleus et coupures' } 60)
    function Find-Fenetre([string]$titre) {
        $c = New-Object System.Windows.Automation.AndCondition(
            (New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty, $script:p.Id)), (New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, $titre)))
        foreach ($i in 1..20) { Start-Sleep -Milliseconds 300; $w = $AE::RootElement.FindFirst('Children', $c); if (-not $w) { $w = $f.FindFirst('Children', $c) }; if ($w) { return $w } }
    }
    Invoke-Bouton (Find-Element $f 'Essayer les touches')
    $clavier = Find-Fenetre 'Essai du clavier et de la souris'
    Write-Verdict 'Examen : le clavier se dessine' ($null -ne $clavier -and [bool]((Get-Textes $clavier) -match "^0 touche vue sur les 105"))
    if ($clavier) { Invoke-Bouton (Find-Element $clavier 'Terminer') }
    Invoke-Bouton (Find-Element $f 'Voir les couleurs')
    $ecran = Find-Fenetre 'Un clic ou une touche : couleur suivante. Échap : sortir.'
    $h = [IntPtr]$(if ($ecran) { $ecran.Current.NativeWindowHandle } else { 0 })
    # Un clic par couleur : la dernière referme la fenêtre.
    if ($ecran) { foreach ($i in 1..6) { $null = [Essai.Fenetre]::PostMessage($h, 0x201, [IntPtr]1, [IntPtr]0x00640064); $null = [Essai.Fenetre]::PostMessage($h, 0x202, [IntPtr]0, [IntPtr]0x00640064); Start-Sleep -Milliseconds 150 } }
    Write-Verdict "Examen : les six couleurs passent, puis la fenêtre se ferme" ($null -ne $ecran -and (Wait-Condition { -not [Essai.Fenetre]::PostMessage($h, 0, [IntPtr]0, [IntPtr]0) } 5))
    Stop-Essai

    # --- Affichage simple : aller, revenir, et retrouver le menu ---
    function Test-Menu { try { $null -ne (Find-Element $f 'Vie privée' ([System.Windows.Automation.ControlType]::ListItem) 1) } catch { $false } }
    $f = Start-Page 'Réglages' 90
    Write-Verdict 'Affichage simple : le menu est là au départ' (Test-Menu)
    (Find-Element $f 'Affichage simple' $caseA).GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
    $null = Find-Element $f 'Tout va bien ?' -secondes 15
    Write-Verdict 'Affichage simple : retenu, menu caché' ((Get-Content -Raw -Encoding UTF8 $prefs | ConvertFrom-Json).AffichageSimple -and -not (Test-Menu))
    Invoke-Bouton (Find-Element $f 'Ça ne marche pas')
    Invoke-Bouton (Find-Element $f 'Revenir au début')
    Invoke-Bouton (Find-Element $f 'Retrouver un fichier')
    Write-Verdict 'Affichage simple : « Retrouver un fichier » ouvre la recherche' ($null -ne (Find-Element $f 'Nom du fichier perdu' ([System.Windows.Automation.ControlType]::Edit) 10))
    Invoke-Bouton (Find-Element $f 'Revenir au début')
    Invoke-Bouton (Find-Element $f 'Tout afficher')
    Write-Verdict 'Affichage simple : « Tout afficher » rend le menu' ((Wait-Condition { Test-Menu } 10) -and -not (Get-Content -Raw -Encoding UTF8 $prefs | ConvertFrom-Json).AffichageSimple)
    Stop-Essai

    # --- Un fichier perdu : trouvé dans le dossier temporaire, et laissé où il est ---
    $perdu = Join-Path ([IO.Path]::GetTempPath()) "zorglub-$([Guid]::NewGuid().ToString('N')).txt"
    [IO.File]::WriteAllText($perdu, 'essai')
    try {
        $f = Start-Page 'Un fichier perdu' 90
        (Find-Element $f 'Nom du fichier perdu' ([System.Windows.Automation.ControlType]::Edit)).GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue([IO.Path]::GetFileNameWithoutExtension($perdu))
        # « Chercher » est aussi le nom de la recherche du menu, qui n'est pas un bouton.
        Invoke-Bouton (Find-Element $f 'Chercher')
        Write-Verdict 'Fichier perdu : trouvé par son nom, et laissé où il est' ((Wait-Condition { (Get-Textes $f) -contains [IO.Path]::GetFileName($perdu) } 60) -and (Test-Path $perdu))
        Stop-Essai
    }
    finally { Remove-Item -LiteralPath $perdu -ErrorAction SilentlyContinue }

    # --- Depuis quand ? : la recherche lit les journaux de Windows et finit par une phrase ---
    $f = Start-Page 'Depuis quand ?' 90
    $reponse = '(changements? dans les quatre jours|rien noté de changé)'
    Write-Verdict 'Depuis quand ? : rien n''est lu avant le clic' (-not (@(Get-Textes $f) -match $reponse))
    # « Chercher » est aussi le bouton du fichier perdu : seul celui de l'onglet ouvert est à l'écran.
    Invoke-Bouton (Find-Element $f 'Chercher')
    Write-Verdict 'Depuis quand ? : la recherche aboutit' (Wait-Condition { [bool](@(Get-Textes $f) -match $reponse) } 60)
    Stop-Essai

    # --- Appareils : ouvrir la page n'interroge pas le réseau, et n'écrit aucun carnet ---
    $f = Start-Page 'Appareils' 60
    $null = Find-Element $f 'Regarder qui est là'
    Start-Sleep 3
    Write-Verdict 'Appareils : rien ne part sans un clic' (-not (@(Get-Textes $f) -match 'sur ton réseau en ce moment') -and -not (Test-Path (Join-Path $donnees 'appareils.json')))
    Stop-Essai

    # --- Sans rien jeter : rien n'est pesé avant le clic ---
    $f = Start-Page 'Espace disque' 60
    Select-Onglet 'Sans rien jeter'
    Write-Verdict 'Sans rien jeter : prête, et rien de pesé' ((Find-Element $f 'Peser les logiciels installés').Current.IsEnabled -and -not (@(Get-Textes $f) -match 'de plus de 500 Mo'))
    Stop-Essai

    # --- Préparer un fichier : vide, rien à convertir ---
    $f = Start-Page 'Préparer un fichier' 60
    $null = Find-Element $f 'Choisir les fichiers…'
    Write-Verdict 'Préparer un fichier : sans fichier, aucun bouton pour convertir' (-not (@(Get-Textes $f) -contains 'Une image qui s''ouvre partout'))
    Stop-Essai

    # --- Photos par date, Changer de disque : rien n'est lu ni déplacé avant le clic ---
    $f = Start-Page 'Espace disque' 90
    Select-Onglet 'Photos par date'
    $null = Find-Element $f 'Un autre dossier…'
    Write-Verdict 'Photos par date : aucune photo lue avant le clic' (-not (Test-Path (Join-Path $donnees 'photos-rangees.json')) -and -not (@(Get-Textes $f) -match 'photos et vidéos à ranger'))
    Select-Onglet 'Changer de disque'
    Write-Verdict 'Changer de disque : les dossiers de ce PC, ou pourquoi c''est impossible' (Wait-Condition { @(Get-Textes $f) -match '^Aucun second disque|^Téléchargements$' })
    Stop-Essai

    # --- Wi-Fi : une pièce sans nom ne se mesure pas ; rien n'est mesuré ici ---
    $f = Start-Page 'Supervision' 90
    Select-Onglet 'Wi-Fi'
    $mesurer = Find-Element $f 'Mesurer ici'
    $avant = $mesurer.Current.IsEnabled
    (Find-Element $f 'Nom de la pièce' ([System.Windows.Automation.ControlType]::Edit)).GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('Salon')
    Write-Verdict 'Wi-Fi : « Mesurer ici » attend le nom de la pièce' (-not $avant -and (Wait-Condition { $mesurer.Current.IsEnabled } 10) -and -not (Test-Path (Join-Path $donnees 'wifi-pieces.json')))
    Stop-Essai

    # --- Secours : la fiche de ce PC, sans aucune clé de récupération ---
    $f = Start-Page 'Sauvegarde' 90
    Select-Onglet 'Secours'
    $fini = Wait-Condition { $script:lus = @(Get-Textes $f); $lus -match '^6\. Qui appeler' } 45
    Write-Verdict 'Secours : la fiche est prête, et ne porte aucune clé de récupération' ($fini -and -not ($lus -match '\d{6}-\d{6}'))
    Stop-Essai

    # --- Papiers : la fiche s'ouvre et s'annule ; l'enregistrer écrirait dans les vrais Documents ---
    $f = Start-Page 'Sauvegarde' 90
    Select-Onglet 'Papiers'
    Invoke-Bouton (Find-Element $f 'Ajouter un achat')
    $null = Find-Element $f 'Date d''achat' ([System.Windows.Automation.ControlType]::Edit) 10
    Invoke-Bouton (Find-Element $f 'Annuler')
    Write-Verdict 'Papiers : une fiche ouverte puis annulée disparaît' (Wait-Condition { try { $null = Find-Element $f 'Date d''achat' ([System.Windows.Automation.ControlType]::Edit) 1; $false } catch { $true } } 10)
    Stop-Essai

    # --- Céder ce PC : une étape cochée le reste ---
    foreach ($tour in 1, 2) {
        $f = Start-Page 'Céder ce PC' 60
        $c = New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, [System.Windows.Automation.ControlType]::CheckBox)
        $null = Wait-Condition { $f.FindAll('Descendants', $c).Count -gt 5 }
        $case = @($f.FindAll('Descendants', $c) | Where-Object { $_.Current.Name -like "*Ce qui n'est pas dans tes dossiers" })[0].GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
        if ($tour -eq 1) { $case.Toggle(); Start-Sleep 1; Write-Verdict 'Céder ce PC : la coche est gardée' ((Get-Content -Raw -Encoding UTF8 $prefs | ConvertFrom-Json).CessionFaite -contains 'autres') }
        else { Write-Verdict 'Céder ce PC : toujours cochée au lancement suivant' ($case.Current.ToggleState -eq 'On') }
        Stop-Essai
    }

    # --- Cases du Nettoyage ---
    $f = Start-Page 'Nettoyage' 60
    Start-Sleep 3
    $cases = $f.FindAll('Descendants', (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, [System.Windows.Automation.ControlType]::CheckBox)))
    $premiere = $cases[0].GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
    $premiere.Toggle(); Start-Sleep 1
    $n = (Get-Content -Raw -Encoding UTF8 $prefs | ConvertFrom-Json).CasesNettoyage
    Write-Verdict "Case décochée retenue : $($n | ConvertTo-Json -Compress)" ($n.'temp-utilisateur' -eq $false)
    Stop-Essai
    $f = Start-Page 'Nettoyage' 60
    Start-Sleep 3
    $cases = $f.FindAll('Descendants', (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, [System.Windows.Automation.ControlType]::CheckBox)))
    $premiere = $cases[0].GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
    Write-Verdict 'Toujours décochée au lancement suivant' ($premiere.Current.ToggleState -eq 'Off')
    $premiere.Toggle()
    Write-Verdict 'Recochée : plus rien à retenir' (Wait-Condition { @((Get-Content -Raw -Encoding UTF8 $prefs | ConvertFrom-Json).CasesNettoyage.PSObject.Properties).Count -eq 0 } 10)
    Invoke-Bouton (Find-Element $f 'Chaque semaine…')
    Write-Verdict '« Chaque semaine… » ouvre les Réglages' ((Get-Textes $f) -contains 'Exclusions du nettoyage')
    Stop-Essai

    # --- Espace disque, jusqu'à la Corbeille ---
    $f = Start-Page 'Espace disque' 120
    Start-Sleep 3
    $zone = Find-Element $f 'Dossier ou lecteur à analyser' ([System.Windows.Automation.ControlType]::Edit)
    $zone.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($medias); Start-Sleep 1
    Invoke-Bouton (Find-Element $f 'Analyser')
    Select-Onglet 'Types'
    Write-Verdict 'Onglet Types : Vidéos et Images' (Wait-Condition { $t = Get-Textes $f; ($t -contains 'Vidéos') -and ($t -contains 'Images et photos') })
    Select-Onglet 'Gros fichiers'
    $cases = $f.FindAll('Descendants', (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, [System.Windows.Automation.ControlType]::CheckBox)))
    $cases[0].GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle(); Start-Sleep 1
    $envoyer = Find-Element $f 'Cochés à la Corbeille'
    Write-Verdict 'Le bouton Corbeille devient actif' $envoyer.Current.IsEnabled
    # Invoke ne rend la main qu'une fois la confirmation fermée : il part dans un autre fil.
    $fil = [PowerShell]::Create().AddScript({ param($b) $b.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }).AddArgument($envoyer)
    $null = $fil.BeginInvoke()
    $bouton = $null
    $parProcessus = New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty, $script:p.Id)
    foreach ($i in 1..30) {
        Start-Sleep -Milliseconds 400
        foreach ($w in @($AE::RootElement.FindAll('Children', $parProcessus)) + @($f.FindAll('Children', $parProcessus))) {
            $b = $w.FindFirst('Descendants', (New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, '1')))
            if ($b -and $b.Current.Name -eq 'OK') { $bouton = $b; $dialogue = [System.Windows.Automation.TreeWalker]::RawViewWalker.GetParent($b); Start-Sleep 1; $question = @($dialogue.FindAll('Subtree', [System.Windows.Automation.Condition]::TrueCondition) | ForEach-Object { $_.Current.ControlType.ProgrammaticName + '=' + $_.Current.Name }) -join ' | ' }
        }
        if ($bouton) { break }
    }
    if (-not $bouton) { throw 'Confirmation introuvable' }
    Write-Verdict 'La confirmation ne nomme que le fichier d''essai' (($question -like '*essai-hygie-clic.mkv*') -and ($question -notlike '*garde.jpg*') -and ($question -like '*1 élément*'))
    if ($question -like '*presque pleine*') { throw 'Corbeille presque pleine : essai abandonné sans rien envoyer' }
    if ($question -like '*essai-hygie-clic.mkv*' -and $question -notlike '*garde.jpg*') { $null = [Essai.Fenetre]::PostMessage([IntPtr]$bouton.Current.NativeWindowHandle, 0xF5, [IntPtr]::Zero, [IntPtr]::Zero) }
    Write-Verdict 'Le fichier coché est parti, l''autre est resté' ((Wait-Condition { -not (Test-Path "$medias\essai-hygie-clic.mkv") }) -and (Test-Path "$medias\garde.jpg"))
    $journal = Get-ChildItem "$donnees\journaux" -Filter *.log | Select-Object -First 1 | Get-Content -Encoding UTF8
    Write-Verdict 'Le fichier était bien dans la Corbeille' (Remove-DeLaCorbeille "$medias\essai-hygie-clic.mkv")
    $s = Get-Suivi
    Write-Verdict 'Suivi : la question et sa réponse' ([bool]($s -match "`tquestion`t.*essai-hygie-clic") -and [bool]($s -match "`tréponse`t.*: OK"))
    Write-Verdict 'Suivi : l''envoi à la Corbeille et son code' ([bool]($s -match "`tcorbeille`t1 élément.*code 0 "))
    Write-Verdict 'Le départ est noté dans l''historique' (($journal -join "`n") -like '*corbeille*essai-hygie-clic.mkv*')

    Stop-Essai

    # --- Programmes : le tri survit à « Actualiser » et au changement de page ---
    $f = Start-Page 'Programmes' 240
    function Get-Colonne([int]$rang) {
        $c = New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, [System.Windows.Automation.ControlType]::DataItem)
        @($f.FindAll('Descendants', $c) | Select-Object -First 12 | ForEach-Object {
            $e = $_.FindAll('Children', [System.Windows.Automation.Condition]::TrueCondition)
            @($e | Where-Object { $_.Current.ClassName -eq 'DataGridCell' })[$rang].Current.Name })
    }
    function Test-Decroissant($dates) { $d = @($dates | Where-Object { $_ } | ForEach-Object { [datetime]::ParseExact($_, 'dd/MM/yyyy', $null) }); $d.Count -ge 5 -and -not (Compare-Object $d ($d | Sort-Object -Descending) -SyncWindow 0) }
    # La liste se reconstruit pendant qu'on la lit : une lecture peut échouer, la suivante la trouve.
    function Wait-Resume { foreach ($i in 1..90) { Start-Sleep 1; $lus = try { Get-Textes $f } catch { @() }; if (@($lus) -match 'programmes installés, ') { break } }; Start-Sleep 1 }
    Wait-Resume
    $entete = [System.Windows.Automation.ControlType]::HeaderItem
    Invoke-Bouton (Find-Element $f 'Ouvert le' $entete); Invoke-Bouton (Find-Element $f 'Ouvert le' $entete)
    Write-Verdict 'Programmes triés par dernière ouverture' (Test-Decroissant (Get-Colonne 5))
    Invoke-Bouton (Find-Element $f 'Actualiser'); Start-Sleep 1; Wait-Resume
    Write-Verdict 'Le tri survit à « Actualiser »' (Test-Decroissant (Get-Colonne 5))
    $menu = [System.Windows.Automation.SelectionItemPattern]::Pattern
    $liste = [System.Windows.Automation.ControlType]::ListItem
    (Find-Element $f 'Réglages' $liste).GetCurrentPattern($menu).Select(); Start-Sleep 2
    (Find-Element $f 'Programmes' $liste).GetCurrentPattern($menu).Select(); Start-Sleep 2
    Write-Verdict 'Le tri survit au changement de page' (Test-Decroissant (Get-Colonne 5))
    $case = [System.Windows.Automation.ControlType]::CheckBox
    $bascule = [System.Windows.Automation.TogglePattern]::Pattern
    $coches = @(Get-Colonne 0 | Select-Object -First 2)
    $coches | ForEach-Object { (Find-Element $f "Cocher $_" $case).GetCurrentPattern($bascule).Toggle() }; Start-Sleep 1
    Write-Verdict 'Deux lignes cochées : le bouton annonce « Désinstaller les 2 »' ((Find-Element $f 'Désinstaller les 2' -secondes 5).Current.IsEnabled)
    Invoke-Bouton (Find-Element $f 'Tout décocher')
    Write-Verdict '« Tout décocher » : plus rien à désinstaller' (Wait-Condition { (Find-Element $f 'Désinstaller' -secondes 5).Current.IsEnabled -eq $false } 15)
    Select-Onglet 'Extensions'
    Write-Verdict 'Onglet Extensions : la liste est lue' (Wait-Condition { (@(Get-Textes $f) -match '^(\d+ extensions?,|Aucune extension)').Count -gt 0 })
    Select-Onglet 'Programmes'
    (Find-Element $f 'Seulement les suggestions' ([System.Windows.Automation.ControlType]::CheckBox)).GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle(); Start-Sleep 1
    $avis = @(Get-Colonne 6)
    Write-Verdict "« Seulement les suggestions » ne laisse qu'elles ($($avis.Count) premières lignes lues)" (@($avis | Where-Object { -not $_ -or $_ -eq 'Composant' }).Count -eq 0)
    if ($env:HYGIE_ESSAI_BAVARD) { $noms = Get-Colonne 0; 0..($avis.Count - 1) | ForEach-Object { "          $($noms[$_]) : $($avis[$_])" } }
    Stop-Essai

    # --- Supervision ---
    $surveille = (New-Item -ItemType Directory -Force (Join-Path $base 'surveille')).FullName
    $j = Get-Content -Raw -Encoding UTF8 $prefs | ConvertFrom-Json
    $j.DossiersSurveilles = @($surveille)
    [IO.File]::WriteAllText($prefs, ($j | ConvertTo-Json -Depth 9))
    $f = Start-Page 'Supervision' 400
    $coche = [System.Windows.Automation.ControlType]::CheckBox
    $toggle = [System.Windows.Automation.TogglePattern]::Pattern
    # Les veilleurs s'éveillent l'un après l'autre : celui des dossiers est parmi les derniers.
    foreach ($i in 1..100) { Start-Sleep 1; if (Test-Path "$donnees\supervision\reperes\marche.json") { break } }
    Start-Sleep 10
    [IO.File]::WriteAllText("$surveille\essai-vu.txt", 'x')
    $vu = $false
    foreach ($i in 1..30) { Start-Sleep 1; if ((Get-Textes $f) -contains 'essai-vu.txt créé') { $vu = $true; break } }
    Write-Verdict "Un fichier créé dans un dossier surveillé s'affiche tout seul, en $i s" $vu
    Select-Onglet 'Veilleurs'
    $case = (Find-Element $f 'Programme qui accapare le processeur' $coche).GetCurrentPattern($toggle)
    $case.Toggle(); Start-Sleep 1
    $v = (Get-Content -Raw -Encoding UTF8 $prefs | ConvertFrom-Json).Veilleurs
    Write-Verdict "Veilleur coupé, réglage gardé : $($v | ConvertTo-Json -Compress)" ($v.processeur.Actif -eq $false)
    $case.Toggle(); Start-Sleep 1
    $v = (Get-Content -Raw -Encoding UTF8 $prefs | ConvertFrom-Json).Veilleurs
    Write-Verdict 'Remis comme à l''origine : plus rien à retenir' (@($v.PSObject.Properties).Count -eq 0)
    Invoke-Bouton (Find-Element $f 'Tout couper : Ressources du PC')
    Start-Sleep 7
    $v = (Get-Content -Raw -Encoding UTF8 $prefs | ConvertFrom-Json).Veilleurs
    Write-Verdict '« Tout couper » arrête les neuf veilleurs du premier thème' (@($v.PSObject.Properties | Where-Object { -not $_.Value.Actif }).Count -eq 9)
    Invoke-Bouton (Find-Element $f 'Tout activer : Ressources du PC')
    $case = (Find-Element $f 'Supervision active' $coche).GetCurrentPattern($toggle)
    $case.Toggle(); Start-Sleep 1
    Write-Verdict 'Supervision en pause : la page le dit' ([bool](@(Get-Textes $f) -match 'Supervision en pause'))
    Start-Sleep 6
    [IO.File]::WriteAllText("$surveille\essai-tu.txt", 'x'); Start-Sleep 12
    $lignes = Get-ChildItem "$donnees\supervision" -Filter 'journal-*.jsonl' | Get-Content -Encoding UTF8
    Write-Verdict 'En pause, rien ne se note' (($lignes -match 'essai-vu') -and -not ($lignes -match 'essai-tu'))
    $case.Toggle(); Start-Sleep 1
    Stop-Essai

    # --- Recherche du menu et thème ---
    $f = Start-Page 'Accueil' 60
    $champ = (Find-Element $f 'Chercher une page, un réglage ou une catégorie' ([System.Windows.Automation.ControlType]::Edit)).GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
    foreach ($essai in @(@('demar', 'Démarrage'), @('exclusion', 'Réglages'), @('dossiers vides', 'Espace disque'))) {
        $champ.SetValue($essai[0])
        $c = New-Object System.Windows.Automation.AndCondition((New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty, $script:p.Id)),
            (New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, 'ListeReponses')))
        $attendu = $essai[1]
        $trouve = Wait-Condition {
            $reponses = $f.FindFirst('Descendants', $c)
            # La liste vit dans sa propre fenêtre : la chercher parmi celles d'Hygie, et non dans tout le bureau, qui peut prendre plus que le délai.
            if (-not $reponses) {
                $siennes = $AE::RootElement.FindAll('Children', (New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty, $script:p.Id)))
                foreach ($w in $siennes) { if (-not $reponses) { $reponses = $w.FindFirst('Subtree', $c) } }
            }
            $textes = if ($reponses) { Get-Textes $reponses } else { @() }
            [bool]($textes -match $attendu)
        } 15
        Write-Verdict "Chercher « $($essai[0]) » propose $($essai[1])" $trouve
    }
    $champ.SetValue('')
    (Find-Element $f 'Réglages' $liste).GetCurrentPattern($menu).Select(); Start-Sleep 2
    Stop-Essai

    # --- Tout vérifier, en vrai : chaque vérification finit hors du fil de la fenêtre, et l'une cherche la version d'Hygie ---
    $f = Start-Page 'Accueil' 400
    Invoke-Bouton (Find-Element $f 'Tout vérifier')
    $fini = Wait-Condition { [bool](@(Get-Textes $f) -match "Vérifié aujourd'hui") -or (Get-Erreurs) } 240
    Write-Verdict '« Tout vérifier » va jusqu''au bout' ($fini -and [bool](@(Get-Textes $f) -match "Vérifié aujourd'hui") -and (Test-Path "$donnees\verification.json"))
    Stop-Essai

    # --- Tout régler : l'aperçu seulement, car « Régler » agirait sur ce PC ---
    $f = Start-Page 'Accueil' 200
    Invoke-Bouton (Find-Element $f 'Tout régler…')
    $pret = Wait-Condition { [bool](@(Get-Textes $f) -match '^Décoche ce que tu ne veux pas|^Rien à régler') } 120
    $lignes = @('Nettoyage', 'Registre', 'Logiciels' | Where-Object { try { [bool](Find-Element $f $_ ([System.Windows.Automation.ControlType]::CheckBox) 2) } catch { $false } })
    Write-Verdict "« Tout régler… » montre ce qui serait fait : $($lignes -join ', ')" ($pret -and $lignes.Count -eq 3)
    $fermer = try { Find-Element $f 'Annuler' -secondes 2 } catch { Find-Element $f 'Fermer' -secondes 2 }
    Invoke-Bouton $fermer
    Write-Verdict 'Le panneau se ferme, rien n''est parti' (-not (@(Get-Textes $f) -match '^Décoche ce que') -and -not (Test-Path "$donnees\historique.tsv"))
    Stop-Essai

    # --- Nouvelle version d'Hygie : une vraie question à GitHub ---
    $f = Start-Page 'Mises à jour' 60
    Select-Onglet 'Hygie Keeper'
    Invoke-Bouton (Find-Element $f 'Chercher maintenant')
    foreach ($i in 1..60) { Start-Sleep 1; $lus = @(Get-Textes $f); if ($lus -match 'Dernière recherche|GitHub ne répond pas') { break } }
    Write-Verdict "Nouvelle version cherchée : $(@($lus -match 'Dernière recherche')[0])" ([bool]($lus -match 'Dernière recherche'))
    Stop-Essai

    # --- Sécurité : la vraie base du NIST, puis l'examen de ce PC ; rien n'y est corrigé ---
    $f = Start-Page 'Sécurité' 400
    $bouton = Find-Element $f 'Chercher les failles'
    foreach ($i in 1..60) { if ($bouton.Current.IsEnabled) { break }; Start-Sleep -Milliseconds 500 }
    Invoke-Bouton $bouton
    foreach ($i in 1..180) { Start-Sleep 1; $lus = @(Get-Textes $f); if ($lus -match 'failles connues, base du|ne répondent pas') { break } }
    Write-Verdict "Base de failles prise en $i s" ([bool]($lus -match 'failles connues, base du') -and (Test-Path "$donnees\securite\failles.gz"))
    Write-Verdict 'Logiciels comparés à la base' ([bool](@(Get-Textes $f) -match 'à la base\. Les fiches'))
    Select-Onglet 'Protections'
    $lus = @(Get-Textes $f)
    Write-Verdict 'Protections lues : antivirus, pare-feu, mises à jour' (($lus -contains 'Antivirus') -and ($lus -contains 'Pare-feu') -and ($lus -contains 'Mises à jour de Windows') -and -not ($lus -match 'Windows ne le dit pas'))
    $c = New-Object System.Windows.Automation.AndCondition((New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, 'Ignorer')), (New-Object System.Windows.Automation.PropertyCondition($AE::IsOffscreenProperty, $false)))
    if ($ignorer = $f.FindFirst('Descendants', $c)) {
        Invoke-Bouton $ignorer
        $ecartes = (Get-Content -Raw -Encoding UTF8 $prefs | ConvertFrom-Json).SecuriteEcartee
        Write-Verdict 'Ignorer : la réponse est gardée' (@($ecartes.PSObject.Properties).Count -eq 1)
        Invoke-Bouton (Find-Element $f 'Tout remontrer')
        $ecartes = (Get-Content -Raw -Encoding UTF8 $prefs | ConvertFrom-Json).SecuriteEcartee
        Write-Verdict 'Tout remontrer : la réponse est oubliée' (@($ecartes.PSObject.Properties).Count -eq 0)
    }
    Select-Onglet 'À reconnaître'
    $barre = New-Object System.Windows.Automation.AndCondition((New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, [System.Windows.Automation.ControlType]::ProgressBar)), (New-Object System.Windows.Automation.PropertyCondition($AE::IsOffscreenProperty, $false)))
    foreach ($i in 1..90) { if (-not $f.FindFirst('Descendants', $barre)) { break }; Start-Sleep 1 }
    $connus = @(@(Get-Textes $f) -match '^(Sans signature|Script lancé|Signature non reconnue|Autorité de confiance|Rien d''inconnu)')
    Write-Verdict "À reconnaître : lu en $i s au plus" ($connus.Count -gt 0)
    $tous = try { Find-Element $f 'Je connais toute la liste' -secondes 3 } catch { $null }
    if ($tous) {
        Invoke-Bouton $tous
        $ecartes = @((Get-Content -Raw -Encoding UTF8 $prefs | ConvertFrom-Json).SecuriteEcartee.PSObject.Properties | Where-Object Name -like 'inconnu : *')
        Write-Verdict "Je connais toute la liste : $($ecartes.Count) réponses gardées" ($ecartes.Count -gt 1)
        Invoke-Bouton (Find-Element $f 'Tout remontrer')
    }
    foreach ($onglet in @('Renforcer', 'Points faibles', 'Attaques')) { Select-Onglet $onglet; Write-Verdict "$onglet : $(@(Get-Textes $f).Count) textes" (-not $script:p.HasExited) }
    Stop-Essai

    # --- Épingles : la page monte en haut du menu, puis en redescend ---
    $f = Start-Page "Avant d'envoyer" 60
    $lire = { @((Get-Content -Raw -Encoding UTF8 $prefs | ConvertFrom-Json).Epinglees) }
    Invoke-Bouton (Find-Element $f 'Épingler cette page en haut du menu')
    Write-Verdict "Épingles : la page est retenue ($(& $lire))" (@(& $lire) -contains "Vie privée › Avant d'envoyer" -and @(Get-Textes $f) -contains 'Épinglées')
    Invoke-Bouton (Find-Element $f 'Ne plus épingler cette page')
    Write-Verdict 'Épingles : le même bouton la retire' (@(& $lire).Count -eq 0 -and @(Get-Textes $f) -notcontains 'Épinglées')
    Write-Verdict "Avant d'envoyer : rien à copier tant qu'aucun fichier n'est choisi" (-not (Find-Element $f 'Faire les copies à envoyer').Current.IsEnabled)
    Stop-Essai

    # --- Onglets repliés : ceux qu'on n'a pas ouverts en un mois passent sous « Plus », et en ressortent ---
    $reglages = Get-Content -Raw -Encoding UTF8 $prefs | ConvertFrom-Json
    foreach ($o in 'Un fichier qui résiste', 'Une arnaque') { $reglages.OngletsVus | Add-Member -Force "Ça ne marche pas › $o" (Get-Date).AddDays(-40).ToString('s') }
    [IO.File]::WriteAllText($prefs, ($reglages | ConvertTo-Json -Depth 20))
    $f = Start-Page 'Ça ne marche pas' 60
    $onglets = { $c = New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, [System.Windows.Automation.ControlType]::TabItem); @($f.FindAll('Descendants', $c) | Where-Object { -not $_.Current.IsOffscreen } | ForEach-Object { $_.Current.Name }) }
    $plus = Find-Element $f 'Plus (2)' -secondes 15
    Write-Verdict "Onglets : deux sont repliés ($((& $onglets).Count) à l'écran)" (@(& $onglets) -notcontains 'Un fichier qui résiste' -and @(& $onglets) -contains 'Un fichier perdu')
    Invoke-Bouton $plus
    # Le menu s'ouvre dans sa propre fenêtre.
    $menu = $AE::RootElement.FindFirst('Children', (New-Object System.Windows.Automation.AndCondition((New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty, $script:p.Id)), (New-Object System.Windows.Automation.PropertyCondition($AE::ClassNameProperty, 'Popup')))))
    if (-not $menu) { $menu = $f }
    Invoke-Bouton (Find-Element $menu 'Un fichier qui résiste' ([System.Windows.Automation.ControlType]::MenuItem) 10)
    Write-Verdict 'Onglets : « Plus » ouvre celui qu''on choisit, et le garde' ((Wait-Condition { @(& $onglets) -contains 'Un fichier qui résiste' } 10) -and $null -ne (Find-Element $f 'Plus (1)' -secondes 10) -and $null -eq (Get-Content -Raw -Encoding UTF8 $prefs | ConvertFrom-Json).OngletsVus.'Ça ne marche pas › Un fichier qui résiste')
    Stop-Essai

    # --- Disque à vider et favoris : prêts, et rien d'écrit avant le clic ---
    $f = Start-Page 'Espace disque' 60
    Select-Onglet 'Disque à vider'
    Write-Verdict 'Disque à vider : rien n''est lu avant le clic' ($null -ne (Find-Element $f 'Un dossier seulement…') -and -not (@(Get-Textes $f) -match "n'existent? que là \("))
    Stop-Essai
    $f = Start-Page 'Sauvegarde' 60
    Select-Onglet 'Favoris'
    Write-Verdict 'Favoris : la page se lit, sans rien poser' ($null -ne (Find-Element $f 'Les enregistrer maintenant…') -and -not (Get-ChildItem $donnees -Recurse -Filter '*.html'))
    Stop-Essai

    # --- Suivi détaillé ---
    $f = Start-Page 'Réglages' 60
    Select-Onglet 'À propos'
    $case = Find-Element $f 'Noter tout ce que fait Hygie, pour comprendre un problème après coup' ([System.Windows.Automation.ControlType]::CheckBox)
    $case = $case.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
    $case.Toggle(); Start-Sleep 1
    Write-Verdict 'Suivi décoché : le fichier se ferme, le réglage est gardé' (@(Get-Suivi)[-1] -match 'fin : arrêté dans les Réglages' -and (Get-Content -Raw -Encoding UTF8 $prefs | ConvertFrom-Json).SuiviDetaille -eq $false)
    $case.Toggle(); Start-Sleep 1
    Write-Verdict 'Suivi recoché : il reprend' (@(Get-Suivi)[-1] -notmatch 'fin :')
    Stop-Essai

    $f = Start-Page 'Internet' 8
    $tester = Find-Element $f 'Lancer le test'
    Write-Verdict 'Internet : la consommation par programme est lue, aucun test lancé tout seul' ((Wait-Condition { (Get-Textes $f) -contains 'Qui s''en est servi' }) -and -not (Test-Path (Join-Path $donnees 'debits.tsv')))
    Invoke-Bouton $tester
    Write-Verdict 'Internet : un essai ne consomme pas la connexion' ((Wait-Condition { (Get-Textes $f) -contains 'Données d''essai : pas de test.' }) -and -not (Test-Path (Join-Path $donnees 'debits.tsv')))
    Stop-Essai

    $f = Start-Page 'Sauvegarde' 8
    $commencer = Find-Element $f 'Commencer la sauvegarde'
    Write-Verdict 'Sauvegarde : disque et dossiers proposés, rien d''enregistré avant le clic' (((Get-Textes $f) -contains 'Dossiers copiés') -and -not ((Test-Path $prefs) -and (Get-Content -Raw -Encoding UTF8 $prefs | ConvertFrom-Json).Sauvegarde))
    # Le premier lecteur, quel qu'il soit : sur un PC sans second disque, rien n'est choisi d'avance.
    $liste = Find-Element $f 'Disque de sauvegarde' ([System.Windows.Automation.ControlType]::ComboBox)
    $liste.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand(); Start-Sleep -Milliseconds 500
    $element = $liste.FindFirst('Descendants', (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)))
    $element.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $liste.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Collapse(); Start-Sleep -Milliseconds 500
    Invoke-Bouton $commencer
    Write-Verdict 'Sauvegarde : « Commencer » enregistre le choix, et un essai ne copie rien' ((Wait-Condition { (Get-Content -Raw -Encoding UTF8 $prefs | ConvertFrom-Json).Sauvegarde.Volume -and ((Get-Textes $f) -contains 'Données d''essai : rien n''est copié.') }))
    Stop-Essai

    $f = Start-Page 'Broyeur' 8
    $script:p.WaitForExit()
    $derniere = @(Get-Suivi)[-1]
    Write-Verdict "Fermeture normale : le suivi a sa ligne de fin ($($derniere -replace '\s+', ' '))" ($derniere -match 'fin : code 0')
    Write-Verdict 'Aucune erreur inattendue pendant l''essai' ($erreurs.Count -eq 0)
    $erreurs | Select-Object -First 8
}
finally {
    Stop-Essai
    Remove-Item -Recurse -Force $base -ErrorAction SilentlyContinue
}
"$echecs échec(s)"
exit $echecs
