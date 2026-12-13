# DCSNavLink

Capture coordinates from the DCS **F10 map**, build **waypoints and flight plans on an Android tablet or phone**, and have them **typed into the cockpit automatically**. The aircraft you're flying is detected for you. This reimplements the ideas behind
[CoordinateConverter](https://github.com/FalcoGer/CoordinateConverter) and [DCS TheWay](https://github.com/aronCiucu/DCSTheWay), then adds a tablet front-end, flight plans and more aircraft.

```
 Tablet app  ── Wi-Fi, password-encrypted ──▶  DCSNavLink.exe (tray, PC)  ── localhost UDP ──▶  DCSNavLink.lua (in DCS)
```

## Install

No GitHub release has been published yet, so [build from source](#build-from-source) first: `DCSNavLink-Setup.exe` and `DCSNavLink.apk` land in `dist\`.

1. **PC:** install Microsoft's [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (x64) if you don't have it, then run **`DCSNavLink-Setup.exe`**. It installs for your Windows account only, so no admin rights are needed. It:
   - installs to `%LOCALAPPDATA%\Programs\DCSNavLink`;
   - installs the DCS hook into every `Saved Games\DCS*` profile it finds (you can untick or add folders);
   - creates a Start Menu shortcut, can start with Windows, and adds an entry to **Settings → Apps** so you can uninstall from there.

   **Export.lua is edited, never overwritten.** DCSNavLink adds two lines. Its **first** line loads DCSNavLink before any other tool, so a tool that fails further down cannot stop it. Its **last** line re-attaches DCSNavLink if a tool in between replaced the export functions. Every other line (Stream Deck, SRS, Tacview, TelemFFB, MOZA…) stays exactly as it was, in order, encoding and BOM included, and a `.dcsnavlink.bak` copy is kept. Re-installing doesn't duplicate anything, and an old single line from an earlier version is moved automatically. Uninstalling removes only DCSNavLink's lines.

   **Updating** = running the new Setup again. It checks every DCS profile, including extra folders set in the tray app: each hook file is compared byte-for-byte with the new version, and Export.lua's layout is checked. Only what's wrong is repaired, and the Setup window/log lists what it found and fixed. The tray app runs the same check at **every start**, so also right after an update or after another tool's installer rewrote Export.lua. It silently repairs profiles where DCSNavLink was installed (never touching others) and notifies you when it fixed something. Tray menu → **Check DCS hooks** shows the state and offers a repair.

   Then:
   - On first start, set a **shared password**.
   - When Windows Firewall asks, allow DCSNavLink on **private** networks.

   Silent install: `DCSNavLink-Setup.exe /S` (options: `/DIR="…"`, `/NOHOOK`, `/NOAUTOSTART`, `/DESKTOP`, `/NOLAUNCH`, `/PORTABLE`; log in `%TEMP%\DCSNavLink-Setup.log`). No installer wanted? Copy `dist\windows\` anywhere, run `DCSNavLink.exe`, and use tray menu → **Install / update DCS hook**.
2. **Tablet:** install `DCSNavLink.apk` (Android 8+). You need to allow "install unknown apps". Open the app, tap **Search** or type the PC's IP (it's shown in the PC settings window), enter the password, then tap **Connect**.
3. Start a mission. The tray icon goes **green** once DCS is running and a tablet is connected.

## Updates

Both apps check this repository's latest GitHub release when they start and install a newer one. A download is only used when its SHA-256 is listed in the release's `SHA256SUMS.txt`.

- **PC:** installed copies only, and never while DCS is running. It updates silently and restarts the tray app; tray menu > **Check for updates** checks on demand. To switch it off, set `"AutoUpdate": false` in `%APPDATA%\DCSNavLink\settings.json`.
- **Android:** the first update asks for permission to install apps from DCSNavLink and for your confirmation. Android 12 and later may apply later ones without asking. An APK signed with another key is refused.

Releases are made with `tools\release.ps1`.

## Use

| Step | What happens |
|---|---|
| **Capture** | When you open the F10 map in DCS, the app jumps to the Capture screen (you can turn this off). A crosshair appears in the middle of the DCS screen. Pan the map until the crosshair is on the target, then tap **CAPTURE**. The point is saved with its terrain elevation. It can also be appended straight into a plan. |
| **Waypoints** | Every waypoint has **edit** (pencil) and **delete** (bin) buttons, and tapping a row also edits it. Deleting asks first and says which flight plans use the point. Edit the name, lat/lon and elevation; lat/lon accept decimal, DDM or DMS, with or without N/S/E/W, and MGRS is shown as you type. You can also multi-select points to fetch elevation from DCS terrain, add them to a plan, save them to the PC or delete them. |
| **Flight plans** | A plan is an ordered list of waypoints plus where it goes in the jet:<br>• target aircraft (auto = the one you're flying)<br>• start waypoint number<br>• route / sequence (e.g. F-15E A/B, F-14 WP/FP/IP/ST/HB, Viggen B/BX)<br>• seat for two-seaters<br>The app checks each plan against the aircraft's limits. Reorder points with the arrows.  Every plan has **edit** and **delete** buttons in the list (deleting keeps the waypoints). In the editor, tap a waypoint or its pencil to edit it; the change applies to every plan that uses it. |
| **Kneeboard** | When you start a flight (or change slot), the PC reads the running mission and sends your kneeboard to the tablet automatically. The tablet opens the Kneeboard tab (you can turn this off) and keeps the last kneeboard offline. Swipe between pages or tap a title. Pinch or double-tap to zoom images. **Night** dims the pages, and the screen stays awake. Pages:<br>• **Briefing:** mission, date/start time, your flight (callsigns, flight frequency), bullseye, weather (QNH, winds, clouds, visibility), task and situation<br>• **Flight route:** your group's mission route with position, course/distance per leg, altitude, speed and ETA<br>• **Radio presets** of your aircraft<br>• **Kneeboard images:** the mission's own (for your type, then general), then your `Saved Games\DCS*\Kneeboard\<aircraft>` and `Kneeboard` folders, in the same order DCS uses. If the aircraft has no images in its own folder, a sibling variant's or short-named folder is used (e.g. `Ka-50` for the Ka-50 III, `FA-18C` for the Hornet)<br>• **Your own flight plans** for that aircraft, with legs |
| **Enter** | Tap **Enter into aircraft**, or tick several plans and tap **Enter N**. Keep your hands off the cockpit while it types. **STOP** aborts. Each aircraft's "Before entering" notes, shown in the app, tell you what page/mode the jet must be in. |
| **Calc** | Planning calculators on the tablet, working without the PC too: loadout per DCS station, bingo/joker, landing and trap weight, fuel and tanker onload, carrier wind over deck, descent, crosswind, TAS/Mach, time on target and a converter. While you are in a cockpit it uses the aircraft you fly (the aircraft pull-down is only there when DCS reports none or one it has no data for) and takes the mission's ground wind and QNH from the kneeboard. Weights, limits and fuel flows are approximate planning numbers; correct them under **Aircraft data**. |
| **Fill from DCS** | On the Calc tab, one press reads your aircraft once (nothing is live): type, loadout per station, fuel, position, speed, altitude, wind and mission time. Pick a waypoint (saved, or from the mission route) and bingo, fuel at destination, descent, time-on-target distance and field pressure elevation are worked out. Cruise speed and fuel flow for bingo stay planning values. Speed and fuel flow are only taken while airborne. A partly fired rocket pod or rack counts at full weight. Servers can forbid exporting your own aircraft; the report under the button says what was not filled. |

### Saving and sharing plans (via the PC)

- **PC:** in the tray app's **Settings**, choose the **Plan files folder**. Pick a folder inside OneDrive, Synology Drive, Dropbox or a network share, and the files sync to your other PCs and squadron mates. The default is `Documents\DCSNavLink`. Tray menu → **Open plan files folder** opens it.
- **Tablet → save:** the Waypoints screen has **Save all / Save N to PC**, and the Flight plans screen has **Save all / Save N to PC** (each plan includes the waypoints it uses). The PC writes the file as `<name>.dcsnav.json`, so the tablet itself needs no access to the cloud. An existing file is only replaced after you confirm. Writes are atomic, so a sync client never uploads half a file.
- **Tablet → open:** **Open from PC** lists the files in that folder (including ones synced from other PCs), shows what's inside, then imports it:
  - **Use with any aircraft** (on by default) clears the aircraft, route, seat and start number from the imported plans, so they follow whatever you fly. Coordinates are aircraft-independent, so every supported module can enter them. You can also pick another aircraft per plan in the plan editor, and it shows that aircraft's limits.
  - **Update matching items** refreshes plans you imported earlier from the same file. **Add as copies** never replaces anything.

You can still export and import a JSON file locally on the tablet from Settings.

## Supported aircraft (automatic entry)

Confidence: **H** = matches both reference tools or DCS-BIOS plus a tool. **M** = one source. **L** = needs in-cockpit check. Nothing has been flight-tested in DCS yet. Run every module once in a quiet single-player mission first.

| Aircraft | DCS types | Flight-plan target | Conf. |
|---|---|---|---|
| F-16C/D (+ Barak, F-16I) | F-16C_50, F-16D_* , F-16I | steerpoints 1–99 from chosen start, via the DED DEST page (active steerpoint unchanged) | H |
| F/A-18C (+E/F, EA-18G) | FA-18C_hornet … | next waypoint after the one on HSI DATA | H |
| AH-64D | AH-64D_BLK_II (pilot/CPG via SEAT) | next free point, max 50 | H |
| Ka-50 / Ka-50 III | Ka-50, Ka-50_3 | PVI-800 waypoints 1–6 | H |
| A-10C / A-10C II | A-10C, A-10C_2 | new CDU mission points (MGRS) | M-H |
| F-15E (pilot/WSO) | F-15ESE | routes A/B, chosen start | M |
| JF-17 | JF-17 | DST points 1–29 | M |
| AV-8B | AV8BNA | next waypoint | M |
| M-2000C | M-2000C | next waypoint | M |
| Mirage F1 | Mirage-F1EE | next waypoint | M |
| OH-58D (L/R seat) | OH58D | appended, MGRS | M (keys verified vs DCS-BIOS) |
| UH-60L / MH-60R (mods) | UH-60L, MH-60R | next waypoint | M (MH-60R: M-L, shares the UH-60L nav system per DCS-BIOS) |
| C-130 Hercules (mod) | Hercules | from current waypoint (needs the TheWay patch) | M |
| F-14A/B (RIO) | F-14B, F-14A-135-GR … | WP1–3, FP, IP, ST, HB, DP, HA | M-H |
| F-14B(U) (RIO CDNU) | F-14BU | CDNU waypoints 51–99: inserted after the flight plan or updated in place, with name and elevation. Reads the CDNU screen while typing and stops on anything unexpected | M (not tested in DCS; logic after DCS-DTC, see docs/F14BU-ENTRY-SPEC.md) |
| AJS-37 Viggen | AJS37 | B1–B9 / BX (N & 0–99°E only) | M-H |
| CH-47F | CH-47Fbl1 | CDU waypoint 1–200 | M |
| C-130J | C-130J-30 | CNI-MU waypoints (MGRS) | M-H |
| SA-342 Gazelle | SA342M/L/Mistral/Minigun | NADIR Buts 1–9 | M |
| A-29B Super Tucano (mod) | A-29B | UFCP waypoints 0–99 from chosen start (N/E hemisphere only) | M (from the mod's own source) |

You can still capture and plan in every other aircraft. They just have no way to take typed coordinates, and the tablet says so. [docs/MODULE-COVERAGE-RESEARCH.md](docs/MODULE-COVERAGE-RESEARCH.md) lists every module and why it is or isn't covered. Examples: FC3 aircraft have no clickable cockpit, warbirds have no nav computer, and the F-4E INS uses rotary counters.

**Adding an aircraft:** add one class under `pc/DCSNavLink.Core/Modules/Aircraft/`, using `F16C.cs` as the template. It registers itself, and the test suite automatically checks it builds a sane sequence.

## Performance (design + measured)

- **Inside DCS:** the hook runs one non-blocking UDP read per frame. It uses no JSON and allocates nothing while idle.
  - Status goes out every 5 s when no tablet is connected and 1 Hz when one is.
  - Camera data (default 5 Hz, max 10) is produced **only while the Capture screen is open**.
  - Key entry is one cockpit click per frame, like TheWay and CoordinateConverter.
- **PC app:** single exe under 1 MB, below-normal priority, event-driven (no polling loops). Measured during the end-to-end test with a tablet connected: **~20 MB private memory, ~0.2 % CPU**.
- **Kneeboard:** a second, GUI-side hook (`Scripts\Hooks\DCSNavLinkHook.lua`) only reacts to flight start, slot change and flight end, plus one clock comparison per frame. The mission file is read once per flight on the PC, not in DCS. Each image is sent once and then cached on the tablet by content hash. The PC re-reads images from disk on request instead of holding them in memory. Measured: private memory ~32 MB right after a kneeboard sync.
- **Tablet:** the screen stays awake only on the Capture and Kneeboard screens.

## Security

The shared password never crosses the network. PBKDF2 (120k rounds) and a mutual HMAC challenge prove both sides know it. All traffic after that is AES-256-GCM with replay protection. The PC stores only the derived key, DPAPI-encrypted. The tablet stores the password with an Android Keystore key. Repeated wrong guesses lock the IP out. Full details are in [docs/PROTOCOL.md](docs/PROTOCOL.md).

## Build from source

```
powershell -File tools\setup-toolchain.ps1   # portable .NET 10 SDK, JDK 17, Gradle, Android cmdline-tools into .tools\
powershell -File tools\build.ps1             # tests + end-to-end check + dist\
```

The Android SDK platform needs `sdkmanager --licenses` to be accepted once.

Layout:
- `dcs/`: Lua hooks (export hook + GUI hook for the kneeboard)
- `branding/`: badge artwork (`logo-source.png`) and the generated Windows icon set + Android launcher icon layers; regenerate with `dotnet run --project tools/IconBuilder -- <repo root>` after changing the artwork
- `pc/DCSNavLink.Core`: modules, coordinates, crypto, DCS codec (unit-tested)
- `pc/DCSNavLink.Server`: tray app
- `pc/DCSNavLink.Setup`: self-contained installer (`tools/test-setup.ps1` checks install, re-install and uninstall)
- `pc/DCSNavLink.Tests`: 88 tests (incl. a synthetic .miz for the kneeboard and the plan-file store)
- `pc/DCSNavLink.E2E`: real exe + fake DCS + encrypted client
- `android/`: Kotlin / Jetpack Compose app; the calculator is a bundled web page in `app/src/main/assets/calc/`, with its DCS stations and stores regenerated from [pydcs](https://github.com/pydcs/dcs) by `tools/calc/extract.py <pydcs checkout> "<contents of tools/calc/map.json>"`

## Troubleshooting

| Tablet says | Meaning / fix |
|---|---|
| *waiting for DCS* | No DCSNavLink hook has reported yet. Start a mission. If one is already running, run `DCSNavLink-Setup.exe` again and restart the mission. |
| *DCS is running, but DCSNavLink's export script is not active* | The GUI hook works but the export script doesn't, so there is no position and no cockpit entry. Run the latest Setup (it fixes the Export.lua order) and restart the mission. If it persists, open `Saved Games\DCS\Logs\dcs.log` and search for `DCSNAVLINK`: the line there names the error. |
| Kneeboard: *embedded mission images are not available* | Normal on servers or for missions the PC can't open. Briefing, route and radios still come from DCS. Your own `Saved Games\DCS\Kneeboard` images are shown too. |

The tray icon's tooltip and menu show the same state.

### Works together with other export tools

DCSNavLink chains its export callbacks, so other tools keep working. The automated Lua 5.1 tests run the real [DCS-ExportScripts](https://github.com/s-d-a/DCS-ExportScripts) (Stream Deck) together with DCSNavLink in an F/A-18C: both keep working, waypoint entry completes, and neither logs an error. The tests also cover Tacview-style chaining tools, a tool that replaces the callbacks, and tools that crash while loading.

### If the tablet app crashes

The crash report is saved on the tablet: **Settings → Crash report from the last run** has Share and Clear. It is also written to the PC's log (tray menu → Open log) the next time the tablet connects.

## Known limitations

- **Not yet tested inside DCS.** Key codes come from the two reference tools and DCS-BIOS, and each module's header lists its sources and any disagreements.
- Jets differ in which page they must be on before entry. The app shows these preconditions, but it cannot read cockpit displays to fix the state itself.
- Per-route limits (F-14 FP/IP/ST/HB/DP/HA hold one point) and keypad areas (Viggen: N, 0–99°E only) are flagged in the plan editor as you edit. The JF-17's "same hemisphere as the DST page" rule can't be checked, because it depends on cockpit state.
- DCSNavLink does **not** need DCS-BIOS or any other export tool. DCS-BIOS was only used as a reference for button codes.
- Not implemented, because no documented key sequence was found:
  - A-10C named CDU flight plans
  - F-15E route C
  - AH-64 routes
  - F/A-18 SEQ building
- Kneeboard pages that DCS *generates* in the cockpit (briefing, nav data) are drawn inside the game and are not saved as files, so they can't be copied 1:1. DCSNavLink rebuilds the same information from the mission file instead. Module-specific generated pages (e.g. a module's own DTC/comm card pages) are not reproduced. Wind is shown as "from"; the mission file stores the opposite direction (verify once against the F10 weather).
- The release APK is signed with the debug key. Use your own keystore if you distribute it.

Credits: key codes and sequences are derived from CoordinateConverter (MIT, Paul Meckel), DCS TheWay (aronCiucu), DCS-BIOS, DCS-DTC, DCSWaypointEditor and Chuck's guides. The calculator's stations, stores and weights come from pydcs (LGPL-3.0-or-later, see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)).

## License

[MIT](LICENSE), except the generated calculator data from pydcs, which is LGPL-3.0-or-later: see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
