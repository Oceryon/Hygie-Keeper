#Requires -Version 7
# Publie une version d'Hygie sur Codeberg : installateur, annonce et signature. Réservé à qui détient la clé de publication.
# Sans -EnLigne, tout est construit, signé et vérifié dans publication\, mais rien ne part.
# Usage : pwsh -NoProfile -File outils\publier.ps1 -Cle <cle-publication.pem> [-EnLigne]
param([Parameter(Mandatory)][string]$Cle, [switch]$EnLigne)
$ErrorActionPreference = 'Stop'
$depot = Split-Path $PSScriptRoot
$projet = 'oceryon/hygie'
$version = ([xml](Get-Content -Raw (Join-Path $depot 'Directory.Build.props'))).Project.PropertyGroup.Version

# La version publiée doit être celle que tout le monde peut relire.
if ($EnLigne) {
    git -C $depot fetch --quiet --all --prune
    if (git -C $depot status --porcelain) { throw 'Des changements ne sont pas enregistrés dans git.' }
    if ((git -C $depot rev-parse HEAD) -ne (git -C $depot rev-parse origin/main)) { throw "Ce dépôt n'est pas exactement origin/main." }
}

# Ce que cette version change, pris dans le journal des versions.
$journal = Get-Content -Raw (Join-Path $depot 'CHANGELOG.md')
$passage = [regex]::Match($journal, "(?ms)^## $([regex]::Escape($version)) \((?<date>[\d/]+)\)\s*(?<notes>.*?)(?=^## |\z)")
if (-not $passage.Success) { throw "CHANGELOG.md ne dit rien de la version $version." }
$notes = ($passage.Groups['notes'].Value.Trim() -replace "`r", '')

$signataire = [Security.Cryptography.ECDsa]::Create()
$signataire.ImportFromPem((Get-Content -Raw $Cle))
$publique = [Convert]::ToBase64String($signataire.ExportSubjectPublicKeyInfo())
if (-not (Get-Content -Raw (Join-Path $depot 'src\Hygie.Coeur\Systeme\MiseAJourHygie.cs')).Contains("`"$publique`"")) {
    throw "Cette clé n'est pas celle que les Hygie installées connaissent : elles refuseraient la mise à jour."
}

$installateur = & (Join-Path $PSScriptRoot 'construire.ps1') | Select-Object -Last 1
if (-not (Test-Path (Join-Path $depot 'publication\application\Hygie.Lanceur.exe'))) { throw 'Le lanceur natif manque : une version publiée doit l''avoir.' }
$annonce = Join-Path $depot 'publication\hygie.json'
$signature = "$annonce.sig"
[IO.File]::WriteAllText($annonce, ([ordered]@{
    version = $version
    date = $passage.Groups['date'].Value
    fichier = Split-Path -Leaf $installateur
    taille = (Get-Item $installateur).Length
    sha256 = (Get-FileHash -Algorithm SHA256 $installateur).Hash
    notes = $notes
} | ConvertTo-Json))
[IO.File]::WriteAllBytes($signature, $signataire.SignData([IO.File]::ReadAllBytes($annonce), [Security.Cryptography.HashAlgorithmName]::SHA256))
$signataire.Dispose()
Write-Host "Construit et signé : $installateur"
if (-not $EnLigne) { Write-Host 'Rien n''est parti : ajoute -EnLigne pour publier.'; return }

$secret = (@('protocol=https', 'host=codeberg.org', '') -join "`n" | git credential fill) | Where-Object { $_ -like 'password=*' }
if (-not $secret) { throw 'Git ne connaît pas de jeton pour codeberg.org.' }
$api = "https://codeberg.org/api/v1/repos/$projet"
$appel = @{ Headers = @{ Authorization = "token $($secret.Substring(9))" }; TimeoutSec = 600 }
function Send-Json([string]$methode, [string]$adresse, $corps) {
    Invoke-RestMethod @appel -Method $methode -Uri $adresse -ContentType 'application/json; charset=utf-8' -Body ([Text.Encoding]::UTF8.GetBytes(($corps | ConvertTo-Json)))
}
if (-not (Invoke-RestMethod @appel -Uri $api).has_releases) { Send-Json PATCH $api @{ has_releases = $true } | Out-Null }
# En brouillon d'abord : une Hygie qui chercherait pendant l'envoi verrait une version sans installateur.
$publication = Send-Json POST "$api/releases" @{ tag_name = "v$version"; target_commitish = (git -C $depot rev-parse HEAD); name = "Hygie Keeper $version"; body = $notes; draft = $true }
foreach ($fichier in $installateur, $annonce, $signature) {
    Invoke-RestMethod @appel -Method Post -Uri "$api/releases/$($publication.id)/assets?name=$(Split-Path -Leaf $fichier)" -Form @{ attachment = Get-Item $fichier } | Out-Null
}
$finale = Send-Json PATCH "$api/releases/$($publication.id)" @{ draft = $false }
Write-Host "Publiée : $($finale.html_url)"
