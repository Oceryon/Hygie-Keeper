#Requires -Version 7
# Hygie se met-elle à jour sans personne ? Sur une machine jetable de GitHub : la version d'ici se remplace fenêtre rangée,
# se rouvre même quand la pose échoue, puis la même Hygie sous un vieux numéro prend seule la dernière version publiée.
# Usage : pwsh -NoProfile -File outils\essai-maj-seule.ps1 ; construit lui-même ses deux installateurs.
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') { throw 'Cet essai installe et désinstalle pour de vrai : il ne tourne que chez GitHub.' }
$script:echecs = 0
function Write-Verdict([string]$quoi, [bool]$ok) {
    if (-not $ok) { $script:echecs++ }
    Write-Host ("{0}  {1}" -f ($ok ? 'OK    ' : 'ÉCHEC '), $quoi)
}
function Wait-Que([scriptblock]$condition, [int]$secondes = 30) {
    for ($i = 0; $i -lt $secondes; $i++) { if (& $condition) { return $true }; Start-Sleep 1 }
    $false
}
function Invoke-Programme([string]$programme, [string[]]$arguments, [int]$secondes = 240) {
    $p = Start-Process $programme -ArgumentList $arguments -PassThru
    $null = $p.Handle
    if (-not $p.WaitForExit($secondes * 1000)) { $p.Kill($true); throw "$(Split-Path -Leaf $programme) $arguments ne finit pas en $secondes s" }
    $p.ExitCode
}
$hygie = Join-Path $env:ProgramFiles 'Hygie\Hygie.exe'
$journal = Join-Path ([IO.Path]::GetTempPath()) 'installation-hygie.txt'
$suivi = Join-Path $env:LOCALAPPDATA 'Hygie\suivi'
function Get-Version { [version]($(if (Test-Path $hygie) { [Diagnostics.FileVersionInfo]::GetVersionInfo($hygie).FileVersion } else { '0.0' })) }
function Test-Ouverte { [bool](Get-Process Hygie -ErrorAction SilentlyContinue) }

$atelier = (New-Item -ItemType Directory (Join-Path ([IO.Path]::GetTempPath()) "hygie-seule-$([guid]::NewGuid().ToString('N'))")).FullName
$neuve = Join-Path $atelier 'neuve.exe'; $ancienne = Join-Path $atelier 'ancienne.exe'
Copy-Item (& "$PSScriptRoot\construire.ps1" | Select-Object -Last 1) $neuve
Copy-Item (& "$PSScriptRoot\construire.ps1" -Version 1.40.0 | Select-Object -Last 1) $ancienne

Write-Host "`n--- Remplacée pendant qu'elle est fermée ---"
$code = Invoke-Programme $neuve @('--silencieux', '--journal', "`"$journal`"") 600
Write-Verdict "Installée (code $code) : $(Get-Content $journal)" ($code -eq 0)
Write-Verdict 'Sans « --rouvrir », elle reste fermée' (-not (Wait-Que { Test-Ouverte } 5))
$code = Invoke-Programme $neuve @('--silencieux', '--rouvrir', '--journal', "`"$journal`"")
Write-Verdict "Avec, elle se rouvre (code $code)" ($code -eq 0 -and (Wait-Que { Test-Ouverte }))
Start-Sleep 8

Write-Host "`n--- La pose échoue ---"
$code = Invoke-Programme $hygie @('--quitter')
Write-Verdict "Elle se ferme sur demande (code $code)" (Wait-Que { -not (Test-Ouverte) })
$tenu = [IO.File]::Open($hygie, 'Open', 'Read', 'Read')
try { $code = Invoke-Programme $neuve @('--silencieux', '--rouvrir', '--journal', "`"$journal`"") } finally { $tenu.Dispose() }
Write-Verdict "Le fichier est tenu, l'installateur renonce (code $code) : $(Get-Content $journal)" ($code -ne 0)
Write-Verdict "L'ancienne se rouvre quand même" (Wait-Que { Test-Ouverte })
Start-Sleep 8
$null = Invoke-Programme $hygie @('--quitter')
$code = Invoke-Programme $hygie @('--desinstaller', '--silencieux')
Write-Verdict "Désinstallée (code $code)" (Wait-Que { -not (Test-Path $hygie) } 60)

Write-Host "`n--- Une vieille version prend seule la dernière publiée ---"
$code = Invoke-Programme $ancienne @('--silencieux', '--journal', "`"$journal`"")
Write-Verdict "La $(Get-Version) est installée (code $code)" ($code -eq 0 -and (Get-Version) -lt [version]'1.41')
$reste = (Invoke-RestMethod 'https://api.github.com/rate_limit').resources.core.remaining
if ($reste -lt 5) { Write-Host "SAUTÉ   GitHub ne répond plus à cette adresse avant une heure ($reste questions restantes)" }
else {
    Start-Process $hygie -ArgumentList '--zone'
    Write-Verdict 'Rangée près de l''horloge, elle change seule de version' (Wait-Que { (Get-Version) -gt [version]'1.41' } 240)
    Write-Host "        installée : $(Get-Version)"
    # Jusqu'à la 1.44.1, l'installateur publié ne connaît pas « --rouvrir ».
    if ((Get-Version) -ge [version]'1.45') { Write-Verdict 'Et se rouvre' (Wait-Que { Test-Ouverte } 60) }
    Get-ChildItem $suivi -Filter '*.log' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime | Get-Content -Encoding UTF8 | Select-String 'nouvelle version|session|notification' | Write-Host
}
$erreurs = Join-Path $env:LOCALAPPDATA 'Hygie\erreurs.log'
if (Test-Path $erreurs) { Get-Content $erreurs -Encoding UTF8 | Write-Host }
Write-Verdict "Aucune erreur imprévue" (-not (Test-Path $erreurs))
Write-Host ($script:echecs -eq 0 ? "`nTout est bon." : "`n$($script:echecs) point(s) à regarder.")
exit [Math]::Min($script:echecs, 1)
