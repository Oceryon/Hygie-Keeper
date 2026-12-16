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
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($application, $archive)
dotnet build (Join-Path $depot 'src\Hygie.Installateur') -c Release -o (Join-Path $sortie 'installateur') --nologo -v quiet --no-incremental "-p:Version=$Version" "-p:Charge=$archive" | Out-Host
if ($LASTEXITCODE -ne 0) { throw "Échec de la compilation de l'installateur (code $LASTEXITCODE)." }
Copy-Item (Join-Path $sortie 'installateur\Installer-Hygie-Keeper.exe') $installateur
$installateur
