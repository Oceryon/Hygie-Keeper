# Compile Hygie et fabrique son installateur, dans publication\. N'installe rien, ne publie rien.
# Usage : pwsh -NoProfile -File outils\construire.ps1 ; le chemin de l'installateur est la dernière ligne affichée.
param([string]$Version)
$ErrorActionPreference = 'Stop'
$depot = Split-Path $PSScriptRoot
if (-not $Version) { $Version = ([xml](Get-Content -Raw -Encoding UTF8 (Join-Path $depot 'Directory.Build.props'))).Project.PropertyGroup.Version }
$sortie = Join-Path $depot 'publication'
$application = Join-Path $sortie 'application'
$archive = Join-Path $sortie 'application.zip'
$installateur = Join-Path $sortie "Installer-Hygie-Keeper-$Version.exe"

if (Test-Path $sortie) { Remove-Item -Recurse -Force $sortie }
dotnet publish (Join-Path $depot 'src\Hygie.App') -c Release -o $application --nologo -v quiet "-p:Version=$Version" | Out-Host
if ($LASTEXITCODE -ne 0) { throw "Échec de la compilation d'Hygie (code $LASTEXITCODE)." }
# Le lanceur est en code natif : il demande les outils C++ de Visual Studio. Sans eux, Hygie marche, mais s'ouvre en administrateur sans lui.
$env:PATH += ";${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer"  # vswhere, qui trouve ces outils
dotnet publish (Join-Path $depot 'src\Hygie.Lanceur') -c Release -o (Join-Path $sortie 'lanceur') --nologo -v quiet "-p:Version=$Version" | Out-Host
$lanceur = Join-Path $sortie 'lanceur\Hygie.Lanceur.exe'
if (Test-Path $lanceur) { Copy-Item $lanceur $application } else { Write-Warning 'Pas de lanceur natif : il manque les outils C++ de Visual Studio.' }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($application, $archive)
dotnet build (Join-Path $depot 'src\Hygie.Installateur') -c Release -o (Join-Path $sortie 'installateur') --nologo -v quiet --no-incremental "-p:Version=$Version" "-p:Charge=$archive" | Out-Host
if ($LASTEXITCODE -ne 0) { throw "Échec de la compilation de l'installateur (code $LASTEXITCODE)." }
Copy-Item (Join-Path $sortie 'installateur\Installer-Hygie-Keeper.exe') $installateur
# Un chemin de ce PC dans un fichier publié donnerait à tout le monde le nom de session de qui l'a compilé.
$bavards = Get-ChildItem $application, $lanceur, $installateur -Recurse -File | Where-Object {
    # Une lettre sur deux octets devient une lettre sur un seul : une recherche suffit pour les deux écritures.
    $texte = [Text.Encoding]::Latin1.GetString([IO.File]::ReadAllBytes($_.FullName)) -replace "`0"
    $_.Extension -in '.dll', '.exe', '.pdb', '.json' -and $texte -match "Users[\\/]+$([regex]::Escape((Split-Path -Leaf $env:USERPROFILE)))[\\/]"
}
if ($bavards) { throw "Ces fichiers citent $env:USERPROFILE : $($bavards.Name -join ', ')" }
$installateur
