# F-14B(U) waypoint entry: spec for a Lua-side implementation

Status: implemented as the F14BU routine in DCSNavLink.lua. **2026-11-19 finding (real DCS export, RIO seat): the CDNU text is on `list_indication(27)`; 28 only holds empty `cdnu_symbology_present` placeholders.** The routine therefore locates the CDNU display by its bracketed scratchpad line instead of using a fixed number (fixture: tools/fixtures/f14bu-cdnu-real-2026-11-19.json).

Original status: **not implemented in C#.** A fixed `KeyCmd` list cannot do this safely: the insert position and the page
state of the CDNU have to be read from the display between key presses. This file describes what to build in
`DCSNavLink.lua`.

## 1. Facts and where they come from

| Item | Value | Source |
|---|---|---|
| DCS type name | `F-14BU` (only this one) | DCS-BIOS `lib/AircraftList.lua` (`add("F-14BU", true)`), F-14.lua `Module:new(... "F-14BU")` and `is_bu()`; DCS-DTC `commonFunctions.lua` `DTC_GetPlayerAircraftType` (`"F-14BU"` -> `F14BU`); TheWay `GetModuleCommands.js` (listed, unsupported) |
| Legacy types (CAP module, `F14AB.cs`) | `F-14A-95-GR`, `F-14A-135-GR`, `F-14A-135-GR-Early`, `F-14B` | same files |
| CDNU device | **81** | DCS-BIOS F-14.lua `devices.CDNU = 81`; DCS-DTC `F14BUUploader.json` / `F14BUFunctions.lua` |
| CDNU display | `list_indication(28)` | DCS-BIOS F-14.lua (`Module.parse_indication(28)`, items 6..13 = the 8 display lines); DCS-DTC `F14_DISPLAY_ID = 28` |
| CAP on the B(U) | Still there, but most functions are gone or moved. Nav entries go through the CDNU. | Heatblur manual `f14bu/systems/nav_com/cdnu/control_display_navigation_unit.md` (top), `egi.md` |
| Waypoint numbers | MDL flight-plan waypoints are 01-50. New waypoints get 51 and up. WP EDIT 1/2 LSK 3 changes the number. Duplicate numbers are allowed. DCS-DTC accepts 51-99. | Heatblur manual "Entry and Display of Waypoints"; DCS-DTC `F14BU/Systems/Waypoints` (`GetFirst/LastAllowedSequence` = 51/99) |
| Coordinate entry (scratchpad) | MGRS, e.g. `37TDH4989754515`, or DMM `N4358.257W10700.347` (lat 4 digits + `.ddd`, lon 5 digits + `.ddd`, no spaces, leading zeros required). Invalid entries stay in the scratchpad. DCS-DTC uses **8-digit MGRS** (truncated, spaces removed, e.g. `38TLM12345678`). | Heatblur manual "Entry and Display of Latitude/Longitude Waypoints" / "...MGRS Waypoints"; DCS-DTC `F14BUUploader` Waypoints.cs + `Coordinate.ToMGRSEightDigits` |
| Name | `/` + up to 5 characters, entered with LSK 1 on WP EDIT 1/2 (DCS-DTC). The manual also documents `/NAME` + the waypoint's LSK on the FPLN page. | DCS-DTC; Heatblur manual "Attach User Defined Label" |
| Elevation | Feet. WP EDIT 2/2, LSK 4. | DCS-DTC `F14_EnterElevation`; Heatblur manual "Waypoint Edit Page 2/2" (item 5) and "Data Entry" (altitudes always in feet) |
| `-` in the scratchpad + LSK | **Deletes** that field's data. Never type `-` for a negative elevation: clamp to 0. | Heatblur manual "Deletion of Data" |
| Airborne insert | Shows `CONFIRM FLT PLN CHG`. The same LSK has to be pressed a second time. | Heatblur manual "FPLN Insert Initial Waypoint" |
| DCS bug | With no flight plan loaded at slot-in, the FPLN page has no `*End of Flight Plan` line. DCS-DTC inserts the first point through the DIR page instead. Its README says waypoint 52 then does not work. | DCS-DTC `F14BUFunctions.lua` comment, README "F-14B(U)" |

### Key codes (device 81)

Checked against both DCS-BIOS F-14.lua and DCS-DTC:

| Key | Code | Key | Code |
|---|---|---|---|
| 0-9 | 3001-3010 (`3001 + digit`) | A-Z | 3011-3036 (`3011 + letter - 'A'`) |
| F1-F7 | 3037-3043 | MENU | 3044 |
| UP / DOWN / LEFT / RIGHT | 3045 / 3046 / 3047 / 3048 | `.` / `-` / `/` | 3049 / 3050 / 3051 |
| RNAV / STAT / CLR / IDX | 3052 / 3053 / 3054 / 3055 | FPLN / PROG / DIR / MARK | 3056 / 3057 / 3058 / 3059 |
| LSK 1-4 (left) | 3060-3063 | RSK 1-4 (right) | 3064-3067 |

All keys are pressed with value 1 and released with 0.

DCS-DTC timing: every key is held 150 ms, then released. Letters and digits have no post-delay. The same character
repeated gets +100 ms. Navigation keys (UP/DOWN/RIGHT/LSK) wait 150 ms after release, FPLN and UP 250 ms. CLR is held
900 ms, which clears the whole scratchpad. IDX and DIR are followed by a 300 ms wait. DCS-DTC reads the display right
after a press returns, which is at least one frame and the post-delay later.

Verified in DCS (19 Nov 2026, RIO seat): the exported CDNU text lags the key presses by a few frames. A read right
after the last typed character did not show it yet. DCSNavLink therefore polls the display (up to 1.5 s, every 50 ms)
for every check that follows a press: scratchpad shows the text, scratchpad cleared (accepted), WP EDIT 1/2 and 2/2,
CONFIRM FLT PLN CHG. With that, a 2-point plan (51/52, MGRS, name, elevation) went in after an existing mission plan
in about 28 s.

### Seat

The CDNU is in the RIO cockpit. DCS-DTC starts its upload from the **pilot's** HSD TEST button (`DTC_F14BU_AfterNextFrame`
reads argument 1041). The `pilot` flag is passed through but not used. So the RIO device is driven from the pilot seat
in single player. No source says what happens in multiplayer with a human RIO.

## 2. What DCS-DTC does (logic only)

DCS-DTC is GPL-3. This section describes its logic. Do not copy its code into this project unless the project is also
GPL-3.

**Display parsing.** `list_indication(28)` returns blocks separated by a line of 41 `-` characters. Each block is an
element name line followed by a value line. DCS-DTC builds `t[name] = value`. Element names identify display lines
(rows), but DCS-DTC does not hard-code them. It discovers them once (step 2).

1. `CLR` held 900 ms. Clears the scratchpad.
2. `IDX`, wait 300 ms. Read the display and map rows to LSKs by content: the element whose value contains `START` is
   the LSK1 row, `ZEROISE` the LSK2 row, `TIME` the LSK3 row, `INTERCEPT` the LSK4 row, and `Index` the title/page-number
   row. The IDX page puts START/ZEROISE/TIME/SYS TEST on the left keys 1-4 and MDL/MARK/HOLD/INTERCEPT on the right keys
   5-8, so each row element holds both texts. The step fails unless all 4 LSK rows are found.
3. `DIR`, wait 300 ms.
4. For each waypoint (number `seq`, `/NAME`, coordinate string, elevation in feet):
   1. Read the display. **Empty flight plan** = the LSK2 row contains `AUTO` **and** the LSK3 row contains
      `End of Flight Plan`. If so, type the coordinates and press the LSK3 key (LSK whose row matched), wait 250 ms.
      This inserts the first point through DIR, which works around the DCS bug.
   2. `FPLN`, wait 250 ms.
   3. **Scroll to the top.** `UP`, wait 250 ms, then repeat up to 50 times: remember the LSK1-row text, and if the LSK4
      row contains `EXPAND`, press LSK4 to switch to COMPACT (4 waypoints per page instead of 2). Then `UP`, wait 250 ms,
      and read the LSK1 row again. Stop when it did not change.
   4. **Find the line.** Repeat up to 50 times:
      - Look for a row whose text, after removing leading spaces and one `*`, starts with the digits of `seq` followed by
        a space or `/`. If found, the waypoint already exists. Press that row's LSK (opens WP EDIT). Read the display; if
        the title row contains `2/2`, press `RIGHT` to get to page 1/2. Type the coordinates, press LSK1. If there is a
        name, type `/NAME` and press LSK1. Press the row's LSK again (WP EDIT 1/2). Then set the elevation: `RIGHT`
        (page 2/2), type the feet, press LSK4. Press `FPLN`, wait 250 ms. Done.
      - Otherwise look for a row whose text is exactly ` *End of Flight Plan`. If found: type the coordinates, press that
        row's LSK **twice**. The first press inserts the point (in the air it only asks CONFIRM). The second press opens
        WP EDIT on the new point (in the air it confirms). Read the display, go to page 1/2 as above. Enter the name
        (LSK1), type `seq` and press LSK3 (waypoint number), then set the elevation (RIGHT, feet, LSK4). Press `FPLN`,
        wait 250 ms. Done.
      - Otherwise press `DOWN` and read again.
   5. If nothing is found after 50 tries, report an error.

### Why display reads are unavoidable (verdict b)

- **Row-to-LSK mapping.** DCS-DTC discovers it at runtime. A fixed list would have to assume element names that no
  source documents.
- **Empty flight plan or not.** The DCS bug changes the key path (DIR LSK3 instead of FPLN). This state comes from
  the mission, not from the pilot.
- **EXPAND/COMPACT is a toggle** (2 or 4 waypoints per page). The current state decides whether LSK4 must be pressed,
  and how far DOWN moves.
- **Where the insert line is.** The `*End of Flight Plan` line and existing waypoint numbers sit at a row and page that
  depend on how many waypoints the jet already holds.
- **WP EDIT 1/2 or 2/2.** The edit page remembers which sub-page was last shown. RIGHT toggles between them, so a
  blind press cannot force 1/2.
- **Ground or airborne.** In the air an extra CONFIRM press is needed. This can be derived without reading the
  display, but the DCS-DTC double press only works out right on the ground (see 4.4 above).

A reset sequence does not help. CLR, IDX and FPLN give a known page, but not a known list length, view mode, edit
sub-page or empty-plan state.

## 3. Proposed DCSNavLink implementation

### Protocol

New message type, e.g. `B|<batch>|<count>|<idx>|<payload>`, chunked like `K`. The payload is a list of
`num,name,coord,elevFt` separated by `;`:

- `num` is 51-99.
- `name` is up to 5 characters, `[A-Z0-9]` only (others dropped), sent without the `/`.
- `coord` is the scratchpad string, built on the PC. Default: 8-digit MGRS without spaces, the format DCS-DTC uses and
  has tested. Optional: DMM with 3 decimals (`N4210.799E04228.801`), which is documented by Heatblur but untested by
  any tool. `Geo/Mgrs.cs` already exists.
- `elevFt` is an integer, clamped to `>= 0`.

The C# side gets an `F14BU` module with `Capabilities` (MaxPoints 49, SupportsStartIndex true, MinIndex 51,
MaxIndex 99, PointNameMaxLength 5, `CoordinateFormat = "MGRS 8"`). Instead of `KeyCmd`s it emits that payload. This
needs a small interface extension, for example an optional `string? BuildScript(...)`.

### Lua executor

Use a coroutine resumed once per frame from `onBefore`, instead of `stepKeys`. Keep the "one command per frame" rule:
every `performClickableAction` is followed by `coroutine.yield()`.

```
press(code, holdMs, postMs): dev81:performClickableAction(code,1); wait(holdMs); dev81:performClickableAction(code,0); yield; wait(postMs)
wait(ms): yield until socket.gettime() >= t0 + ms/1000
typeText(s): for each char -> code (digit 3001+d, letter 3011+(c-'A'), '.'=3049, '/'=3051); hold 150, post 0 (+100 if next char equal)
read(): parse list_indication(28) -> ordered list of {name, value} (block = 41 '-' line, name line, value line)
```

Decision logic: as in section 2, with these changes.

- **Fail closed.** If the row discovery on IDX does not find START/ZEROISE/TIME/INTERCEPT, or a point is not placed
  after 50 tries, stop and send `D|<batch>|error|<reason>`. Never keep typing blind.
- **Airborne.** Read `LoGetSelfData()` / `LoGetAltitudeAboveGroundLevel()` or the weight-on-wheels state. When
  airborne, after the insert press, read the scratchpad (last display line). If it shows `CONFIRM`, press the same LSK
  once more. Then press the row's LSK to open WP EDIT.
- **Check the scratchpad after every insert.** If the coordinate text is still in the scratchpad, the format was
  rejected. Hold CLR 900 ms and report an error for that point.
- **Negative elevation.** Clamp to 0 (`-` deletes data).
- **Restore.** End with `FPLN`.

### Preconditions to show on the tablet

- CDNU powered, EGI aligned.
- Best results with a flight plan loaded at slot-in (mission editor route or MDL). With an empty plan, the
  DIR workaround is used and DCS-DTC reports that waypoint 52 does not work.
- Do not touch the CDNU while the entry runs.
- Waypoint numbers 51-99.
- Multiplayer with a human RIO: let the RIO start the entry.

## 4. Licences

- DCS-DTC (the-paid-actor/dcs-dtc): GPL-3.0. Logic described above, no code copied.
- DCS-BIOS (DCS-Skunkworks/dcs-bios): GPL-3.0. Used for device, key and indicator ids (facts).
- Heatblur F-14 manual (github Heatblur-Simulations/f-14-manual): documentation, cited for formats and behaviour.
