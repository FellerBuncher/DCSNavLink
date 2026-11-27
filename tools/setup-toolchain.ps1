# Installs portable build toolchains into <repo>\.tools (no admin rights, no system changes).
#   .NET 10 SDK, Microsoft OpenJDK 17, Gradle 8.11.1, Android command-line tools.
# The Android SDK packages themselves (platform, build-tools) are installed by
# tools\setup-android-sdk.ps1 because that step requires accepting Google's SDK licence.
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$root  = Split-Path -Parent $PSScriptRoot
$tools = Join-Path $root '.tools'
$dl    = Join-Path $tools '_downloads'
New-Item -ItemType Directory -Force $tools, $dl | Out-Null

function Get-Zip($url, $name, $dest) {
    $zip = Join-Path $dl $name
    if (-not (Test-Path $zip)) { Write-Host "Downloading $url"; Invoke-WebRequest $url -OutFile $zip }
    if (-not (Test-Path $dest)) { Write-Host "Extracting $name"; Expand-Archive $zip -DestinationPath $dest }
}

# .NET 10 SDK
if (-not (Test-Path "$tools\dotnet\dotnet.exe") -or -not (Get-ChildItem "$tools\dotnet\sdk" -EA SilentlyContinue)) {
    Invoke-WebRequest 'https://dot.net/v1/dotnet-install.ps1' -OutFile "$dl\dotnet-install.ps1"
    & "$dl\dotnet-install.ps1" -Channel 10.0 -InstallDir "$tools\dotnet" -NoPath
}

# JDK 17
Get-Zip 'https://aka.ms/download-jdk/microsoft-jdk-17-windows-x64.zip' 'jdk17.zip' "$tools\_jdk"
if (-not (Test-Path "$tools\jdk")) { Move-Item (Get-ChildItem "$tools\_jdk" -Directory | Select -First 1).FullName "$tools\jdk"; Remove-Item "$tools\_jdk" -Recurse -Force }

# Gradle
Get-Zip 'https://services.gradle.org/distributions/gradle-8.11.1-bin.zip' 'gradle.zip' "$tools\_gradle"
if (-not (Test-Path "$tools\gradle")) { Move-Item "$tools\_gradle\gradle-8.11.1" "$tools\gradle"; Remove-Item "$tools\_gradle" -Recurse -Force }

# Android command-line tools (layout must be cmdline-tools\latest\bin)
Get-Zip 'https://dl.google.com/android/repository/commandlinetools-win-11076708_latest.zip' 'cmdline-tools.zip' "$tools\_clt"
if (-not (Test-Path "$tools\android-sdk\cmdline-tools\latest")) {
    New-Item -ItemType Directory -Force "$tools\android-sdk\cmdline-tools" | Out-Null
    Move-Item "$tools\_clt\cmdline-tools" "$tools\android-sdk\cmdline-tools\latest"; Remove-Item "$tools\_clt" -Recurse -Force
}
Write-Host 'Toolchain ready.'
