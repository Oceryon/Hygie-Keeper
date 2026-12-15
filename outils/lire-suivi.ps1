# Résume le suivi détaillé d'Hygie : erreurs, gels, lenteurs, évolution de la mémoire.
# Usage : pwsh -NoProfile -File outils\lire-suivi.ps1 [-Jours 7] [-Dossier chemin]
param([int]$Jours = 7, [string]$Dossier = (Join-Path $env:LOCALAPPDATA 'Hygie\suivi'))
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8

$fichiers = @(Get-ChildItem -LiteralPath $Dossier -Filter 'hygie-*.log' -ErrorAction SilentlyContinue |
    Where-Object LastWriteTime -gt (Get-Date).AddDays(-$Jours) | Sort-Object Name)
if ($fichiers.Count -eq 0) { "Aucun suivi depuis $Jours jour(s) dans $Dossier."; exit 0 }

$lignes = foreach ($f in $fichiers) {
    $jour = $f.Name.Substring(6, 8)
    foreach ($l in Get-Content -LiteralPath $f.FullName -Encoding UTF8) {
        $c = $l.Split("`t", 4)
        if ($c.Count -eq 4) {
            [pscustomobject]@{ Fichier = $f.Name; Quand = "$($jour.Substring(6,2))/$($jour.Substring(4,2)) $($c[0].Substring(0,8))"; Niveau = $c[1]; Sujet = $c[2]; Texte = $c[3] }
        }
    }
}
function Show-Partie([string]$titre, $elements, [int]$max = 20) {
    $liste = @($elements | Where-Object { $_ })
    "`n$titre : $($liste.Count)"
    $liste | Select-Object -Last $max | ForEach-Object { "  $($_.Quand)  [$($_.Sujet)] $($_.Texte.Substring(0, [Math]::Min(300, $_.Texte.Length)))" }
}

"$($fichiers.Count) lancement(s), $(@($lignes).Count) lignes, du $($lignes[0].Quand) au $($lignes[-1].Quand)"
# Un fichier sans ligne de fin : session en cours, fichier coupé à minuit ou arrêt brutal.
$sansFin = @($lignes | Group-Object Fichier | Where-Object { -not ($_.Group | Where-Object { $_.Sujet -eq 'session' -and $_.Texte.StartsWith('fin :') }) })
"Sans ligne de fin (en cours, passage de minuit ou arrêt brutal) : $($sansFin.Count)"
$sansFin | ForEach-Object { "  $($_.Name)" }
Show-Partie 'Erreurs' ($lignes | Where-Object Niveau -eq 'erreur')
Show-Partie 'Fenêtre sans réponse' ($lignes | Where-Object Sujet -eq 'gel')
Show-Partie 'Lenteurs' ($lignes | Where-Object { $_.Niveau -eq 'lent' -and $_.Sujet -ne 'gel' })

$absorbees = @($lignes | Where-Object { $_.Niveau -eq 'absorbée' -and $_.Texte -notmatch '^\d+ fois : ' })
"`nErreurs absorbées, par genre et par origine : $($absorbees.Count)"
$absorbees | Group-Object { ($_.Texte -replace ' : .*\[', ' [') } | Sort-Object Count -Descending | Select-Object -First 20 |
    ForEach-Object { "  $($_.Count) x $($_.Name)"; "      ex. $($_.Group[0].Texte.Substring(0, [Math]::Min(200, $_.Group[0].Texte.Length)))" }

"`nMémoire par lancement (premier relevé, dernier, plus haut, en Mo)"
$lignes | Where-Object Sujet -eq 'état' | Group-Object Fichier | ForEach-Object {
    $mo = @($_.Group | ForEach-Object { if ($_.Texte -match '^mémoire (\d+) Mo') { [int]$Matches[1] } })
    "  $($_.Name) : $($mo[0]), $($mo[-1]), $(($mo | Measure-Object -Maximum).Maximum) ($($mo.Count) relevé(s))"
}
