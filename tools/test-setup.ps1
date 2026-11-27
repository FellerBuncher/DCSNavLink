# Silent install/uninstall check of dist\DCSNavLink-Setup.exe in an isolated temp folder.
# Uses /PORTABLE so no shortcuts, autostart or Apps entry are created on this PC.
param([string]$Setup = (Join-Path (Split-Path -Parent $PSScriptRoot) 'dist\DCSNavLink-Setup.exe'))
$ErrorActionPreference = 'Stop'
$t = Join-Path $env:TEMP ("nl-setup-" + [guid]::NewGuid().ToString('N').Substring(0, 6))
$sg = Join-Path $t 'SavedGames'
$prof = Join-Path $sg 'DCS.openbeta'
New-Item -ItemType Directory -Force (Join-Path $prof 'Config'), (Join-Path $prof 'Scripts') | Out-Null
$export = Join-Path $prof 'Scripts\Export.lua'
$orig = [byte[]](0xEF, 0xBB, 0xBF) + [Text.Encoding]::UTF8.GetBytes("dofile(lfs.writedir()..[[Scripts\DCS-SRS\Scripts\DCS-SRS-AutoConnectGameGUI.lua]])`r`ndofile(lfs.writedir()..[[Scripts\TacviewGameExport.lua]])`r`n")
[IO.File]::WriteAllBytes($export, $orig)
$env:DCSNAVLINK_SAVEDGAMES = $sg
$env:DCSNAVLINK_HOME = Join-Path $t 'home'
# a second DCS profile outside Saved Games, known only from the tray app's settings
$prof2 = Join-Path $t 'D-drive\DCS.server'
New-Item -ItemType Directory -Force (Join-Path $prof2 'Scripts'), $env:DCSNAVLINK_HOME | Out-Null
@{ ExtraSavedGamesDirs = @($prof2) } | ConvertTo-Json | Set-Content (Join-Path $env:DCSNAVLINK_HOME 'settings.json')
$dir = Join-Path $t 'app'
$fail = 0
function Check($ok, $what) { if ($ok) { "PASS  $what" } else { "FAIL  $what"; $script:fail++ } }
function Same([byte[]]$a, [byte[]]$b) { $a.Length -eq $b.Length -and -not (Compare-Object $a $b -SyncWindow 0) }
try {
    $p = Start-Process $Setup -ArgumentList '/S', '/PORTABLE', "/DIR=$dir" -Wait -PassThru
    Check ($p.ExitCode -eq 0) "silent install exit code 0"
    Check (Test-Path (Join-Path $dir 'DCSNavLink.exe')) "app installed"
    Check (Test-Path (Join-Path $prof 'Scripts\DCSNavLink\DCSNavLink.lua')) "hook files copied into Saved Games"
    Check (Test-Path (Join-Path $prof 'Scripts\Hooks\DCSNavLinkHook.lua')) "GUI hook (kneeboard sync) copied into Scripts\Hooks"
    $after = [IO.File]::ReadAllBytes($export)
    Check (Same $orig[0..2] $after[0..2]) "Export.lua: BOM kept"
    $text = [Text.Encoding]::UTF8.GetString($after, 3, $after.Length - 3)
    $origText = [Text.Encoding]::UTF8.GetString($orig, 3, $orig.Length - 3)
    $lines = $text -split "`r`n" | Where-Object { $_ -ne '' }
    Check ($lines[0] -match '^-- ===== DCSNavLink\.lua \(start\) - added by the DCSNavLink installer') "Export.lua: clear comment at the top explains the DCSNavLink lines"
    $firstCode = $lines | Where-Object { -not $_.StartsWith('--') } | Select-Object -First 1
    Check ($firstCode -match '^local dcsNavLinkOk.*DCSNavLink\.lua.*keep this line first$') "Export.lua: DCSNavLink loads first (a failing tool below cannot stop it)"
    Check ($lines[-4] -match '^-- ===== DCSNavLink\.lua \(end\)') "Export.lua: clear comment above the last line"
    Check ($lines[-1] -match '^pcall\(function\(\) if DCSNavLink_ensure.*keep this line last$') "Export.lua: DCSNavLink re-attach line last"
    Check ($text.Contains($origText)) "Export.lua: the other tools' lines (SRS, Tacview) kept exactly, in order"

    $p = Start-Process $Setup -ArgumentList '/S', '/PORTABLE', "/DIR=$dir" -Wait -PassThru
    Check (($p.ExitCode -eq 0) -and (Same $after ([IO.File]::ReadAllBytes($export)))) "re-install/update: Export.lua unchanged (no duplicate lines)"
    Check ((Get-Content (Join-Path $env:TEMP 'DCSNavLink-Setup.log') -Raw) -match 'up to date \(Export.lua and hooks checked\)') "re-install: setup reports Export.lua and hooks checked and up to date"
    Check (Test-Path (Join-Path $prof2 'Scripts\DCSNavLink\DCSNavLink.lua')) "extra Saved Games folder from the tray app's settings also got the hooks"

    # ---- update scenario: an older install that drifted (old hook script, GUI hook deleted, Export.lua in the
    #      old 'single line at the end' layout, like the user's) -> running Setup again must find and fix all of it
    $hookFile = Join-Path $prof 'Scripts\DCSNavLink\DCSNavLink.lua'
    Set-Content $hookFile '-- old DCSNavLink.lua from a previous version'
    Remove-Item (Join-Path $prof 'Scripts\Hooks\DCSNavLinkHook.lua')
    $oldLine = 'local dcsNavLinkOk, dcsNavLinkErr = pcall(function() dofile(lfs.writedir()..[[Scripts\DCSNavLink\DCSNavLink.lua]]) end) if not dcsNavLinkOk then log.write("DCSNAVLINK", log.ERROR, tostring(dcsNavLinkErr)) end'
    [IO.File]::WriteAllBytes($export, $orig + [Text.Encoding]::UTF8.GetBytes("$oldLine`r`n"))
    $p = Start-Process $Setup -ArgumentList '/S', '/PORTABLE', "/DIR=$dir" -Wait -PassThru
    $log = Get-Content (Join-Path $env:TEMP 'DCSNavLink-Setup.log') -Raw
    Check (($p.ExitCode -eq 0) -and ($log -match 'fixed: export script file outdated: DCSNavLink\.lua; GUI hook missing.*older layout')) "update: setup detects outdated script, missing GUI hook and old Export.lua layout"
    Check (Same ([IO.File]::ReadAllBytes($hookFile)) ([IO.File]::ReadAllBytes((Join-Path $dir 'dcs\Scripts\DCSNavLink\DCSNavLink.lua')))) "update: hook script replaced by this version's"
    Check (Test-Path (Join-Path $prof 'Scripts\Hooks\DCSNavLinkHook.lua')) "update: GUI hook restored"
    Check (Same $after ([IO.File]::ReadAllBytes($export))) "update: Export.lua migrated to the commented first/last layout, other lines kept"

    $p = Start-Process (Join-Path $dir 'DCSNavLink.exe') -ArgumentList '--uninstall', '/S' -Wait -PassThru
    Check ($p.ExitCode -eq 0) "silent uninstall exit code 0"
    Check (Same $orig ([IO.File]::ReadAllBytes($export))) "uninstall: Export.lua restored byte-for-byte"
    Check (-not (Test-Path (Join-Path $prof 'Scripts\DCSNavLink'))) "uninstall: hook folder removed"
    Check (-not (Test-Path (Join-Path $prof 'Scripts\Hooks\DCSNavLinkHook.lua'))) "uninstall: GUI hook removed"
    Start-Sleep 6
    Check (-not (Test-Path $dir)) "uninstall: install folder removed"
    Get-Content (Join-Path $env:TEMP 'DCSNavLink-Setup.log') | ForEach-Object { "      log: $_" }
}
finally {
    Remove-Item $t -Recurse -Force -ErrorAction SilentlyContinue
    Remove-Item Env:DCSNAVLINK_SAVEDGAMES, Env:DCSNAVLINK_HOME -ErrorAction SilentlyContinue
}
if ($fail) { "$fail FAILED"; exit 1 } else { "ALL PASSED" }
