# Publica una versión: .\release.ps1 1.0.1 "Qué cambia"
# El número debe ser mayor que el publicado; los launchers abiertos después avisarán de la actualización.
param([Parameter(Mandatory)][string]$Version, [Parameter(Mandatory)][string]$Notes)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw 'La versión debe ser como 1.2.3' }
$repo = (Get-Content REPO -Raw).Trim()
$login = gh api user --jq .login
if ($LASTEXITCODE -or $login -ne $repo.Split('/')[0]) { throw "gh está con la cuenta '$login' y el repositorio es de '$($repo.Split('/')[0])'. Usa: gh auth switch" }
$last = gh api "repos/$repo/releases/latest" --jq .tag_name 2>$null
if (-not $LASTEXITCODE -and [version]$last.TrimStart('v') -ge [version]$Version) { throw "Ya está publicada la $last" }
if ((git status --porcelain) -notmatch '^$' -and (git status --porcelain | Where-Object { $_ -notmatch ' VERSION$' })) { throw 'Hay cambios sin confirmar (git commit).' }

Set-Content VERSION $Version
& "$PSScriptRoot\build.ps1"
$asset = Join-Path ([IO.Path]::GetTempPath()) 'Launcher-Stardew.exe'
Copy-Item 'Launcher Stardew.exe' $asset -Force
if (git status --porcelain VERSION) { git add VERSION; git commit -m "Versión $Version"; if ($LASTEXITCODE) { throw 'git commit' } }
git push; if ($LASTEXITCODE) { throw 'git push' }
gh release create "v$Version" $asset --repo $repo --title "Launcher $Version" --notes $Notes --target (git rev-parse HEAD)
if ($LASTEXITCODE) { throw 'gh release create' }
Remove-Item $asset
"Publicada la $Version"
