# Publishes the version in the project files as a GitHub release. Both apps update themselves from the latest
# release, so the asset names below are a contract: do not rename them.
#   .\tools\release.ps1 -Notes notes.md      (run after committing and pushing; needs `gh`)
param([Parameter(Mandatory)][string]$Notes)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
$gh = (Get-Command gh -ErrorAction SilentlyContinue).Source
if (-not $gh) { $gh = "$env:ProgramFiles\GitHub CLI\gh.exe" }
$version = ([xml](Get-Content pc\DCSNavLink.Server\DCSNavLink.Server.csproj)).Project.PropertyGroup.Version | Where-Object { $_ }
if (-not (Select-String -Path android\app\build.gradle.kts -SimpleMatch -Pattern "versionName = `"$version`"")) { throw "Android versionName is not $version" }
if (git status --porcelain) { throw 'Commit your changes first' }
git fetch -q origin
if ((git rev-parse HEAD) -ne (git rev-parse origin/main)) { throw 'HEAD must be the pushed main branch' }

# tests + builds into dist\
& powershell -NoProfile -ExecutionPolicy Bypass -File tools\build.ps1
if ($LASTEXITCODE) { throw 'build failed' }

$out = Join-Path $root 'dist\release'
New-Item -ItemType Directory -Force $out | Out-Null
Copy-Item dist\DCSNavLink-Setup.exe, dist\android\DCSNavLink.apk $out -Force
'DCSNavLink-Setup.exe', 'DCSNavLink.apk' | ForEach-Object { "{0}  {1}" -f (Get-FileHash (Join-Path $out $_)).Hash.ToLower(), $_ } |
    Set-Content (Join-Path $out 'SHA256SUMS.txt')
& $gh release create "v$version" "$out\DCSNavLink-Setup.exe" "$out\DCSNavLink.apk" "$out\SHA256SUMS.txt" --target main --title "DCSNavLink $version" --notes-file $Notes --latest
if ($LASTEXITCODE) { throw 'release failed' }
