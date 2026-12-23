# Relève les textes à traduire : ceux des pages ({app:T '…'}) et ceux du code (Langue.T, Langue.Phrase).
# Usage : pwsh -NoProfile -File outils\textes.ps1 [-Vers langues\en.json]
# Avec -Vers, complète ce fichier (« français » : « traduction ») : les traductions déjà faites restent, les textes
# nouveaux arrivent vides, ceux qui ont disparu des pages s'en vont. Sans, dit seulement où l'on en est.
param([string]$Vers)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$source = Join-Path (Split-Path $PSScriptRoot) 'src'
$fichiers = Get-ChildItem $source -Recurse -Include *.xaml, *.cs | Where-Object FullName -NotMatch '\\(obj|bin)\\'
$textes = [Collections.Generic.SortedSet[string]]::new([StringComparer]::Ordinal)
$enDur = 0
foreach ($f in $fichiers) {
    $contenu = Get-Content -Raw -Encoding UTF8 $f.FullName
    if ($f.Extension -eq '.xaml') {
        foreach ($m in [regex]::Matches($contenu, "\{app:T '((?:[^'\\]|\\.)*)'\}")) {
            [void]$textes.Add([Net.WebUtility]::HtmlDecode(($m.Groups[1].Value -replace '\\(.)', '$1')))
        }
        continue
    }
    foreach ($m in [regex]::Matches($contenu, 'Langue\.(?:T|Phrase)\(\$?"((?:[^"\\]|\\.)*)"')) {
        $script:n = -1
        [void]$textes.Add([regex]::Replace(($m.Groups[1].Value -replace '\\(.)', '$1'), '\{[^{}]*\}', { $script:n++; "{$script:n}" }))
    }
    # Une phrase entre guillemets : deux mots de suite en minuscules, ou un accent.
    foreach ($ligne in ($contenu -split "`n") -notmatch '^\s*//') {
        foreach ($m in [regex]::Matches($ligne, '(?<!Langue\.(?:T|Phrase)\(\$?)"((?:[^"\\]|\\.)*)"')) {
            if ($m.Groups[1].Value -cmatch '[a-zà-ÿ]{2,} [a-zà-ÿ]{2,}|[àâéèêëîïôùûç]') { $enDur++ }
        }
    }
}
"$($textes.Count) textes prêts à traduire, environ $enDur phrases encore écrites dans le code."
if (-not $Vers) { return }
$chemin = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Vers)
$faits = if (Test-Path $chemin) { Get-Content -Raw -Encoding UTF8 $chemin | ConvertFrom-Json -AsHashtable } else { @{} }
$sortie = [ordered]@{}
foreach ($t in $textes) { $sortie[$t] = "$($faits[$t])" }
[void](New-Item -ItemType Directory -Force (Split-Path $chemin))
[IO.File]::WriteAllText($chemin, ($sortie | ConvertTo-Json).Replace("`r`n", "`n") + "`n")
"$chemin : $(@($sortie.Values | Where-Object Length).Count) traduits, $(@($sortie.Values | Where-Object { -not $_ }).Count) à faire."
