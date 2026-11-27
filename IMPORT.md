# DCSNavLink – setup on a PC

Any folder works; all build scripts use relative paths. Run the commands below from the repository root.

## Just use it (no building)

1. **PC:** run `DCSNavLink-Setup.exe` (from the Releases page, or `dist\` after building). Installs per user (no
   admin), adds the hook to every `Saved Games\DCS*` profile and downloads the .NET 10 Desktop Runtime if missing.
2. Set a **shared password** on first start; allow it through the firewall on **private** networks.
3. **Tablet:** install `DCSNavLink.apk`. In the app, Search / enter the PC's IP and the password.

Moving from another PC: saved waypoints/plans on the tablet stay on the tablet. Plans saved to the PC are
`*.dcsnav.json` files in its **Plan files folder** (default `Documents\DCSNavLink`, or whatever was set in the tray
app's Settings). Copy those files to the same folder on the new PC.

## Build from source (development)

The `.tools\` toolchain folder (several GB) is not in the repository. Create it (no admin needed):

```powershell
powershell -ExecutionPolicy Bypass -File tools\setup-toolchain.ps1
```

Then install the Android SDK packages once (accepting Google's licence):

```powershell
$env:JAVA_HOME = "$PWD\.tools\jdk"
& .\.tools\android-sdk\cmdline-tools\latest\bin\sdkmanager.bat --licenses
& .\.tools\android-sdk\cmdline-tools\latest\bin\sdkmanager.bat "platform-tools" "platforms;android-35" "build-tools;35.0.0"
```

Create `android\local.properties` (one line; use the full path of your checkout, with `\` and `:` escaped):

```
sdk.dir=C\:\\path\\to\\DCSNavLink\\.tools\\android-sdk
```

Optional, for the Lua tests (Python 3.12 + Git needed):

```powershell
python -m pip install --target .tools\py lupa
git clone https://github.com/s-d-a/DCS-ExportScripts .tools\ref\DCS-ExportScripts
```

Build everything (tests + end-to-end + `dist\`):

```powershell
powershell -ExecutionPolicy Bypass -File tools\build.ps1
```
