# Builds everything into dist\ using the portable toolchains from tools\setup-toolchain.ps1.
#   .\tools\build.ps1            -> tests + release builds
#   .\tools\build.ps1 -SkipTests
param([switch]$SkipTests)
$ErrorActionPreference = 'Stop'
$root  = Split-Path -Parent $PSScriptRoot
$tools = Join-Path $root '.tools'
$dotnet = Join-Path $tools 'dotnet\dotnet.exe'
$env:JAVA_HOME = Join-Path $tools 'jdk'
$env:ANDROID_HOME = Join-Path $tools 'android-sdk'
$env:GRADLE_USER_HOME = Join-Path $tools 'gradle-home'
# Java's NIO loopback uses an AF_UNIX socket in %TEMP%; some sandboxes/AV block that path
New-Item -ItemType Directory -Force (Join-Path $tools 'tmp') | Out-Null
$env:JAVA_TOOL_OPTIONS = "-Djdk.net.unixdomain.tmpdir=$(Join-Path $tools 'tmp')"

Push-Location $root
try {
    if (-not $SkipTests) {
        # DCS runs Lua 5.1: load and exercise both hooks in a real Lua 5.1 (lupa) with mocked DCS APIs
        if (-not (Test-Path (Join-Path $tools 'py\lupa'))) { python -m pip install --quiet --target (Join-Path $tools 'py') lupa }
        python -I tools\test-lua.py
        if ($LASTEXITCODE) { throw 'Lua hook tests failed' }
        & $dotnet test pc\DCSNavLink.Tests -nologo
        if ($LASTEXITCODE) { throw 'C# tests failed' }
        & $dotnet build pc\DCSNavLink.Server -nologo -v q
        & $dotnet run --project pc\DCSNavLink.E2E
        if ($LASTEXITCODE) { throw 'end-to-end check failed' }
    }
    Remove-Item dist -Recurse -Force -ErrorAction SilentlyContinue
    & $dotnet publish pc\DCSNavLink.Server -c Release -o dist\windows -p:PublishSingleFile=true -p:SelfContained=false -p:RuntimeIdentifier=win-x64 -p:DebugType=none -nologo -v q
    if ($LASTEXITCODE) { throw 'publish failed' }
    # self-contained installer with the app embedded
    & $dotnet publish pc\DCSNavLink.Setup -c Release -o dist\_setup "-p:PayloadDir=$root\dist\windows" -nologo -v q
    if ($LASTEXITCODE) { throw 'Setup publish failed' }
    Move-Item dist\_setup\DCSNavLink-Setup.exe dist\ -Force
    Remove-Item dist\_setup -Recurse -Force
    if (-not $SkipTests) {
        & (Join-Path $PSScriptRoot 'test-setup.ps1')
        if ($LASTEXITCODE) { throw 'installer check failed' }
    }

    Push-Location android
    # [string[]]: a single-element array would otherwise be unwrapped to a string and splatted wrongly
    [string[]]$tasks = if ($SkipTests) { @('assembleRelease') } else { @('testDebugUnitTest', 'assembleRelease') }
    .\gradlew.bat @tasks --console=plain
    if ($LASTEXITCODE) { throw 'Android build failed' }
    Pop-Location
    New-Item -ItemType Directory -Force dist\android | Out-Null
    Copy-Item android\app\build\outputs\apk\release\app-release.apk dist\android\DCSNavLink.apk
    Write-Host "Done: dist\DCSNavLink-Setup.exe, dist\windows\ (portable), dist\android\DCSNavLink.apk"
} finally { Pop-Location }
