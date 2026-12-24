# Relève tout ce qu'Hygie peut écrire à l'écran, et dit ce que les traductions ne connaissent pas encore. PowerShell 7.
#   pwsh -NoProfile -File outils\textes.ps1            les textes sans traduction, avec leur fichier
#   pwsh -NoProfile -File outils\textes.ps1 -Noter     les range parmi les textes techniques, qui ne se traduisent pas
# Un texte à traduire s'ajoute à la main dans chaque fichier de src\Hygie.Coeur\Langues : « français » : « traduction ». Le relevé suit
# le code et non son exécution : il voit donc aussi des clés et des noms de réglages, d'où textes-techniques.txt.
param([switch]$Noter)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$racine = Split-Path $PSScriptRoot
# Le compilateur C# du kit .NET sait lire le code : inutile d'en télécharger un.
$roslyn = Join-Path (Split-Path (Get-Command dotnet).Source) "sdk\$(dotnet --version)\Roslyn\bincore"
$modules = "$roslyn\Microsoft.CodeAnalysis.dll", "$roslyn\Microsoft.CodeAnalysis.CSharp.dll"
Add-Type -Path $modules
Add-Type -Path "$PSScriptRoot\Textes.cs" -CompilerOptions '/nowarn:CS1701' -IgnoreWarnings `
    -ReferencedAssemblies ($modules + 'System.Collections', 'System.Linq', 'System.Text.RegularExpressions', 'System.Runtime', 'System.Collections.Immutable', 'netstandard')

$releve = [Collections.Generic.Dictionary[string, string]]::new([StringComparer]::Ordinal)
function Add-Texte($texte, $fichier) { if ($texte) { [void]$releve.TryAdd($texte, $fichier) } }
# La démonstration a son propre dictionnaire ; les captures ne s'affichent pas.
$fichiers = Get-ChildItem "$racine\src\Hygie.App", "$racine\src\Hygie.Coeur" -Recurse -Include *.cs, *.xaml |
    Where-Object { $_.FullName -notmatch '\\(obj|bin)\\' -and $_.Name -notin 'Demonstration.cs', 'Captures.cs' } | Sort-Object FullName
foreach ($f in $fichiers) {
    if ($f.Extension -eq '.cs') {
        foreach ($t in [Textes]::Relever([string[]]@($f.FullName))) { Add-Texte $t[0] $f.Name }
        continue
    }
    $page = Get-Content -Raw -Encoding UTF8 $f.FullName
    foreach ($m in [regex]::Matches($page, "\{app:T '((?:[^'\\]|\\.)*)'\}")) {
        Add-Texte ([Net.WebUtility]::HtmlDecode(($m.Groups[1].Value -replace '\\(.)', '$1'))) $f.Name
    }
    foreach ($m in [regex]::Matches($page, "\{app:Lu [^""]*?StringFormat=(?:'([^']*)'|((?:\{\}|\{0[^}]*\}|[^,}""])*))")) {
        $t = ($m.Groups[1].Value + $m.Groups[2].Value) -replace '^\{\}', '' -replace '\{0[^}]*\}', '{0}'
        if ($t -match '[a-z]{2}' -and $t -match '\{0\}') { Add-Texte $t $f.Name }
    }
}

$carnet = "$PSScriptRoot\textes-techniques.txt"
$techniques = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
if (Test-Path $carnet) { foreach ($l in [IO.File]::ReadAllLines($carnet)) { [void]$techniques.Add($l) } }
function Format-Ligne($texte) { $texte.Replace("`r", '\r').Replace("`n", '\n').Replace("`t", '\t') }
# Un texte est connu quand toutes les langues le connaissent.
$connus = $null
foreach ($langue in Get-ChildItem "$racine\src\Hygie.Coeur\Langues\*.json") {
    $textes = [Text.Json.JsonSerializer]::Deserialize([IO.File]::ReadAllText($langue.FullName), [Collections.Generic.Dictionary[string, string]])
    $siens = [Collections.Generic.HashSet[string]]::new([string[]]@($textes.Keys | ForEach-Object { $_.Trim() }), [StringComparer]::Ordinal)
    if ($connus) { $connus.IntersectWith($siens) } else { $connus = $siens }
}
$manque = @($releve.GetEnumerator() | Where-Object { -not $connus.Contains($_.Key.Trim()) -and -not $techniques.Contains((Format-Ligne $_.Key)) })

if ($Noter) {
    $lus = [Collections.Generic.HashSet[string]]::new([string[]]@($releve.Keys | ForEach-Object { Format-Ligne $_ }), [StringComparer]::Ordinal)
    $lignes = [string[]]@(@($techniques | Where-Object { $lus.Contains($_) }) + @($manque | ForEach-Object { Format-Ligne $_.Key }))
    [Array]::Sort($lignes, [StringComparer]::Ordinal)
    [IO.File]::WriteAllText($carnet, ($lignes -join "`n") + "`n")
    "$($lignes.Count) textes techniques notés."
    return
}
foreach ($m in $manque) { "$($m.Value) : $(Format-Ligne $m.Key)" }
"$($releve.Count) textes relevés, $($manque.Count) sans traduction."
exit [int]($manque.Count -gt 0)
