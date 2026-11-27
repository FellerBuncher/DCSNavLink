# DCS module coverage research

Which DCS aircraft can have waypoints typed into the cockpit by simulated clicks
(`GetDevice(dev):performClickableAction(code, value)`), and which ones this library covers.

A module is implemented only when there are **both** (a) device ids and command codes from DCS-BIOS
or a working tool, and (b) a documented button sequence (manual, guide or working tool).
Type names are `LoGetSelfData().Name` values as listed by DCS-BIOS (`Module:new(...)`) or the tools.

Status as of November 2026 (last update 2026-11-18). "Other agent" = the parallel port from TheWay / CoordinateConverter.

## Full-fidelity modules

| Aircraft | DCS type name(s) | Programmable nav from cockpit? | Implemented here? | Evidence / reason |
|---|---|---|---|---|
| F-16C/D Viper (+ Barak, F-16I) | F-16C_50, F-16D_50, F-16D_50_NS, F-16D_52, F-16D_52_NS, F-16D_Barak_30, F-16D_Barak_40, F-16I | Yes (ICP/DED) | Yes, `F16C.cs` | Template module |
| F/A-18C Hornet (+ E/F/G mods) | FA-18C_hornet, FA-18E, FA-18F, EA-18G | Yes (UFC/AMPCD) | Yes, `FA18C.cs` (other agent) | TheWay / CoordinateConverter |
| A-10C / A-10C II | A-10C, A-10C_2 | Yes (CDU) | Yes, `A10C.cs` (other agent) | TheWay / CoordinateConverter |
| AV-8B N/A Harrier | AV8BNA | Yes (UFC/ODU) | Yes, `AV8B.cs` (other agent) | TheWay / CoordinateConverter |
| M-2000C | M-2000C | Yes (PCN) | Yes, `M2000C.cs` (other agent) | TheWay / CoordinateConverter |
| AH-64D Apache | AH-64D_BLK_II | Yes (KU/MPD) | Yes, `AH64D.cs` (other agent) | TheWay / CoordinateConverter |
| F-15E Strike Eagle | F-15ESE | Yes (UFC) | Yes, `F15E.cs` (other agent) | TheWay / CoordinateConverter |
| Ka-50 / Ka-50 III | Ka-50, Ka-50_3 | Yes (PVI-800) | Yes, `Ka50.cs` (other agent) | TheWay / CoordinateConverter |
| OH-58D Kiowa | OH58D | Yes | Yes, `OH58D.cs` (other agent) | Reference tools |
| JF-17 | JF-17 | Yes (UFCP) | Yes, `JF17.cs` (other agent) | Reference tools |
| Mirage F1EE | Mirage-F1EE | Yes (INS panel keypad) | Yes, `MirageF1.cs` (other agent) | Reference tools |
| Mirage F1CE / F1BE | Mirage-F1CE, Mirage-F1BE | No: no INS (2026-11-18) | No | DCS-BIOS MirageF1.lua (one module for BE/CE/EE): the INS panel (device 1, 3690-3711) is tagged "EE INS" only; on the BE the same codes are rear-cockpit warning switches. No other F1 type names (F1M, F1B, F1C...) exist in DCS-BIOS or any tool |
| **F-14A / F-14B Tomcat** | F-14B, F-14A-135-GR, F-14A-135-GR-Early, F-14A-95-GR | Yes: RIO CAP, TAC DATA (WP1-3, FP, IP, ST, HB, DP, HA) | **Yes, `F14AB.cs`** | Codes: DCS-BIOS F-14.lua (device 24). Sequence: DCSWaypointEditor TomcatDriver (Santi871 + atcz fork). Button matrix and LAT/LONG/ALT+ENTER: Heatblur F-14 manual. Lat/long last digit (tens of seconds vs tenths of minute) not settled by the manual; follows the tools. |
| F-14B(U) | F-14BU | Yes, but through the new CDNU, not the CAP | No | DCS-DTC (F14BUFunctions.lua) has to read the CDNU display to find lines (insert position, page state); an open-loop key list cannot do that safely |
| **AJS-37 Viggen** | AJS37 | Yes: CK37 data panel, REF/LOLA IN, 12 digits (LO then LA, DDMMSS), B1-B9 / BX1-9 | **Yes, `AJS37.cs`** | Codes: DCS-BIOS AJS37.lua (device 12). Sequence: Chuck's Guides AJS-37 (CK37 REF/LOLA INPUT table, flight plan creation example), Hoggit wiki. Only N / 0-99°E (no hemisphere entry). Data selector and IN/UT left to pilot. |
| **CH-47F Chinook** | CH-47Fbl1 | Yes (CDU) | **Yes, `CH47F.cs`** (waypoint database only, not FPLN) | Sequence: DCS-DTC CH47F uploader. Codes: DCS-BIOS CH-47F.lua (pilot CDU dev 3, copilot dev 2). DCS-DTC uses dev 37 / codes +100 instead; both cannot be verified offline - test in DCS. |
| **C-130J-30 Super Hercules** (official) | C-130J-30 | Yes (CNI-MU) | **Yes, `C130J.cs`** (waypoint definitions only, not LEGS) | Sequence: DCS-DTC C130 uploader. Codes: DCS-DTC json and DCS-BIOS C-130J.lua agree (pilot dev 25, copilot dev 26). |
| C-130 Hercules (community mod) | Hercules | Yes (CNI, TheWay patch) | Yes, `C130Hercules.cs` (other agent) | TheWay |
| **SA342 Gazelle** (M, L, Mistral, Minigun) | SA342M, SA342L, SA342Mistral, SA342Minigun | Yes: NADIR, 9 "Buts", GEO entry | **Yes, `SA342.cs`** | Codes: DCS-BIOS SA342.lua (device 22). Sequence: Chuck's Guides SA-342 "Create & Track a But". Medium confidence (single guide, no tool automates it). |
| F-4E Phantom II | F-4E-45MC | Only via rotary Target/Position counter knobs (ASN-63 INS); no ARN-101 in DCS | No | Heatblur F-4E manual: target lat/long set with two rotary counters; current counter state is not known to an open-loop sequence. Jester can take coordinates through his UI text field, which is not a clickable. |
| UH-60L (mod) | UH-60L | Yes (ASN-128B) | Yes, `UH60L.cs` (other agent) | Reference tools. Open question (2026-11-18): TheWay fork jonsky752 (v2.5.19, Mar 2026) moved the device from 23 to 26 and maps a new "UH-60L_DAP" type; public mod source v1.4 and DCS-BIOS still say 23. Not changed; "UH-60L_DAP" not mapped until verified in DCS |
| **MH-60R (mod)** | MH-60R | Yes (same AN/ASN-128B as UH-60L) | **Yes, added to `UH60L.cs`** (2026-11-18) | DCS-BIOS MH-60R.lua is one module for {"MH-60R", "UH-60L"}: ASN-128B on device 23 with exactly the UH-60L codes (3235-3256), so the TheWay uh60l.js sequence applies. Medium-low confidence (no tool targets the MH-60R; mod source not public) |
| MiG-21bis | MiG-21Bis | No coordinates: RSBN/ARK channels only | No | DCS-BIOS MiG-21Bis.lua: no keypad; nav by beacon channel |
| MiG-29A (full fidelity) | MiG-29 Fulcrum | No: route preloaded on the ground; A-323 panel has WP/A-D switch, no coordinate entry | No | DCS-BIOS MiG-29A.lua (A-323 panel) |
| Mi-24P | Mi-24P | No: Greben/map lat knobs, Doppler, no waypoint coordinate entry | No | DCS-BIOS Mi-24P.lua |
| Mi-8MTV2 | Mi-8MT | No: DISS-15 Doppler map angle/distance, GMC latitude knob | No | DCS-BIOS Mi-8MT.lua |
| UH-1H | UH-1H | No nav computer | No | DCS-BIOS UH-1H.lua |
| L-39C / ZA | L-39C, L-39ZA | No (RSBN/ARK, GMK latitude knob) | No | DCS-BIOS L-39.lua |
| C-101 CC/EB | C-101CC, C-101EB | No nav computer (VOR/TACAN/ADF) | No | DCS-BIOS C-101.lua |
| F-5E-3 | F-5E-3 | No INS / nav computer | No | DCS-BIOS F-5E-3.lua |
| MiG-15bis, MiG-19P, F-86F | MiG-15bis, MiG-19P, F-86F Sabre | No | No | No nav computer |
| Mirage 2000-5 | - | Not a DCS module | No | Only the M-2000C exists |
| F-100D Super Sabre (2026-11-18) | F-100D | No: TACAN/radio only, no nav computer | No | DCS-BIOS PRs (2026) add F-100D panels, none with coordinate entry |
| NS 430 GPS (add-on for Mi-8, UH-1H, L-39, C-101, Yak-52...) (2026-11-18) | host aircraft type names | Yes, but only by turning the right-hand knobs character by character | No | TheWay fork jonsky752 ns430.js (device 257) starts every coordinate edit from the aircraft's *current position* (the field's preset value) and from remembered list state; this library's request has no current position, and the type names belong to the host aircraft, not to the NS 430 (installed or not) |
| Newer / announced modules: Eurofighter Typhoon, F-15C full-fidelity, Hawk T.1, F-35A, AH-1W/Z, Kfir, Super Etendard (2026-11-18) | - | Unknown | No | None has a DCS-BIOS module, a DCS-DTC/TheWay/JAFDTC uploader, or a public cockpit source as of 2026-11-18, so there are no command codes |
| Warbirds (P-51D, P-47D, Spitfire, Bf 109 K-4, Fw 190 A-8/D-9, Mosquito, F4U-1D, I-16, La-7) | P-51D, P-47D-30, SpitfireLFMkIX, Bf-109K-4, FW-190A8, FW-190D9, MosquitoFBMkVI, F4U-1D, I-16, La-7 ... | No | No | No nav computer |
| Yak-52, Christen Eagle II, Edge 540 | Yak-52, Christen Eagle II, ... | No | No | Trainers / aerobatic |

## Flaming Cliffs 3 (simplified cockpits)

| Aircraft | DCS type name(s) | Programmable nav from cockpit? | Implemented here? | Evidence / reason |
|---|---|---|---|---|
| F-15C, Su-27, Su-33, J-11A, MiG-29A/S/G (FC), A-10A, Su-25, Su-25T | F-15C, Su-27, Su-33, J-11A, MiG-29A, MiG-29S, MiG-29G, A-10A, Su-25, Su-25T | No | No | No clickable cockpit (FC3 controls are keyboard commands, no performClickableAction devices); route comes from the mission only |

## Popular free / community mods

| Aircraft | DCS type name(s) | Programmable nav from cockpit? | Implemented here? | Evidence / reason |
|---|---|---|---|---|
| A-4E-C Skyhawk | A-4E-C | Only rotary counters (ASN-41 destination lat/long knobs) | No | DCS-BIOS A-4E-C.lua exports counter digits but entry is by knob rotation; open-loop cannot know the start value |
| MB-339A / PAN | MB-339A, MB-339APAN | Possibly (front/aft nav CDU with digits, ENT, FLT PLN keys) | No | DCS-BIOS MB-339.lua has the CDU keys, but no public document or tool describes the entry sequence (rechecked 2026-11-18; the GitHub "MB339-Nav-Flightplan" tool is for MSFS) |
| **A-29B Super Tucano** | A-29B | Yes: UFCP key 4 = WPT page, FYT/WP number, LAT, LON, ELEV (GEO) | **Yes, `A29B.cs`** (2026-11-18; waypoints 0-99 from StartIndex, N/E only with hemisphere AUTO; medium confidence: mod source, not tested in DCS) | Device ids, codes and sequence taken from the mod's own source, which outranks the stale DCS-BIOS file. Sequence is known exactly from the public mod source (github.com/luizrenault/a-29b-community, release 0.8.0, Cockpit/Scripts/Systems/UFCP/wpt.lua and main.lua): JOY LEFT -> main, 4 -> WPT (FYT mode), JOY RIGHT -> WP mode, 2-digit number, JOY DOWN -> LAT; lat 6 digits / lon 7 digits (DDMM.mm) with hemisphere AUTO (default, N/E from NAV MISC) or 2/8, 4/6 in MAN; ELEV in ft (first "0" = minus) + ENTR; a new waypoint is only stored once ELEV is valid. But the codes conflict: DCS-BIOS A-29B.lua says UFCP device 20, UFCP_1 = 3306, JOY_L = 3333, while the mod's devices.lua / command_defs.lua (0.6.0b and 0.8.0) give device 22, UFCP_1 = 3305, JOY_LEFT = 3332 (DCS-BIOS is stale, +1 on every code). Implemented with the mod-source values (device 22) |
| T-45 Goshawk (VNAO) | T-45 | No (TACAN only) | No | DCS-BIOS VNAO_T-45.lua |
| F-22A (mod) | F-22A | No clickable nav system | No | DCS-BIOS F-22A.lua |
| AH-6J Little Bird (mod) | AH-6 | Yes in newer versions (TNL3100 GPS, knob entry) | No | DCS-BIOS AH-6J.lua has no nav controls. TheWay fork jonsky752 ah6j.js (2026) drives the TNL3100 (device 13) with inner/outer knobs, starting from coordinates *read from the display*; an open-loop key list cannot do that (2026-11-18) |
| Alpha Jet (mod) (2026-11-18) | Alphajet | No | No | DCS-BIOS Alphajet.lua: no nav computer controls |
| Hercules (mod) | Hercules | Yes | Yes (other agent) | TheWay Hercules patch |

## Sources

- DCS-BIOS module definitions: https://github.com/DCS-Skunkworks/dcs-bios/tree/main/Scripts/DCS-BIOS/lib/modules/aircraft_modules
- DCS-DTC (F-14BU, CH-47F, C-130J uploaders): https://github.com/the-paid-actor/dcs-dtc
- DCSWaypointEditor (F-14 driver): https://github.com/Santi871/DCSWaypointEditor and fork https://github.com/atcz/DCSWaypointEditor
- Heatblur F-14 manual: https://f14.manuals.heatblur.se/f14ab/systems/nav_com/nav_sys.html
- Heatblur F-4E manual: https://f4.manuals.heatblur.se/
- Chuck's Guides (AJS-37, SA-342): https://chucksguides.com/aircraft/dcs/ajs-37, https://chucksguides.com/aircraft/dcs/sa-342
- Hoggit wiki AJS-37: https://wiki.hoggitworld.com/view/AJS-37
- DCS-BIOS MH-60R / UH-60L shared module: https://github.com/DCS-Skunkworks/dcs-bios/blob/main/Scripts/DCS-BIOS/lib/modules/aircraft_modules/MH-60R.lua
- UH-60L mod source (devices.lua, clickabledata.lua): https://github.com/Kinkkujuustovoileipa/uh-60l
- TheWay fork with AH-6J, NS 430, UH-60L device 26: https://github.com/jonsky752/DCSTheWay
- A-29B mod source: https://github.com/luizrenault/a-29b-community
- Also checked for new aircraft, nothing new found (2026-11-18): TheWay forks (Plabbs, breedingPineTrees, fyyyyy, snakepl88), JAFDTC https://github.com/51st-Vfw/JAFDTC, DCS_F10ToWaypoint https://github.com/FabryAngio/DCS_F10ToWaypoint, DCS-DTC uploader list
