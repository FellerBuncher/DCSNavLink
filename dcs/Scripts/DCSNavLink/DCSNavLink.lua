--[==[  (level-1 long comment: the text below contains [[...]], which Lua 5.1 / DCS rejects inside --[[ ]])
  DCSNavLink - DCS export hook
  Loaded from Saved Games\DCS\Scripts\Export.lua with:
    local ok, err = pcall(function() dofile(lfs.writedir()..[[Scripts\DCSNavLink\DCSNavLink.lua]]) end)

  Design goals (minimal impact on DCS):
    * Only localhost UDP, non-blocking. One receive() per frame when idle.
    * No JSON library, no per-frame allocations when idle: tiny pipe-separated text messages.
    * Camera / F10 telemetry is only produced while the PC app subscribes (tablet capture screen open)
      and is rate limited (default 5 Hz, max 10 Hz).
    * Aircraft/status polling runs at 1 Hz.
    * Every call is pcall-protected and chains the previous Export.lua callbacks.

  PC -> DCS (udp 127.0.0.1:42111)
    H|<camHz>                          heartbeat / camera subscription (valid 3 s)
    C|<0|1>                            crosshair visible
    K|<batch>|<idx>|<count>|<cmds>     key batch chunk, cmds = dev,code,value,delayMs,depress;...
                                       dev = 0 -> pure wait of delayMs
    S                                  stop current batch
    E|<req>|lat,lon;lat,lon;...        ground elevation lookup
    G|<req>|x,y;x,y;...                mission-editor coordinates to lat/lon
  DCS -> PC (udp 127.0.0.1:42112)
    I|<model>|<seat>|<f10>|<busy>|<cmdIdx>|<cmdCount>|<batch>|<unitName>|<groupName>
    G|<req>|lat,lon;...                 answer to G|<req>|x,y;... (mission map -> geo)
    P|<lat>|<lon>|<elev>|<camAlt>|<f10>
    E|<req>|e1;e2;...
    A|<req>|<json>                      answer to A|<req> (own-ship snapshot: position, speeds, wind, fuel, stations)
    D|<batch>|<done|stopped|error>|<message>
]==]

local LOG = "DCSNAVLINK"
log.write(LOG, log.INFO, "Loading")

package.path  = package.path .. ";" .. lfs.currentdir() .. "/LuaSocket/?.lua"
package.cpath = package.cpath .. ";" .. lfs.currentdir() .. "/LuaSocket/?.dll"
local socket = require("socket")

local IN_PORT, OUT_PORT, HOST = 42111, 42112, "127.0.0.1"

local NL = {}           -- module state
NL.udp = nil
NL.lastHeartbeat = -100
NL.camInterval = 0.2
NL.nextCam = 0
NL.nextStatus = 0
NL.crosshair = nil
NL.crosshairWanted = false
-- key batch state
NL.chunks = nil
NL.chunkBatch = nil
NL.chunkCount = 0
NL.chunkGot = 0
NL.cmds = nil
NL.batch = ""
NL.idx = 1
NL.pressed = false
NL.releaseAt = 0
NL.cur = nil

local function callUp(fn, name)
    if fn then
        local ok, err = pcall(fn)
        if not ok then log.write(LOG, log.ERROR, "upstream " .. name .. ": " .. tostring(err)) end
    end
end

local function send(msg)
    if NL.udp then NL.udp:sendto(msg, HOST, OUT_PORT) end
end

-- splitter that keeps empty fields
local function fields(s, sep)
    local out, start = {}, 1
    while true do
        local a, b = string.find(s, sep, start, true)
        if not a then out[#out + 1] = string.sub(s, start); break end
        out[#out + 1] = string.sub(s, start, a - 1)
        start = b + 1
    end
    return out
end

---------------------------------------------------------------- crosshair (in-game overlay)
local function ensureCrosshair()
    if NL.crosshair then return true end
    local ok, err = pcall(function()
        package.path = package.path .. ";.\\Scripts\\?.lua;.\\Scripts\\UI\\?.lua;.\\dxgui\\loader\\?.lua;.\\dxgui\\bind\\?.lua;.\\dxgui\\skins\\common\\?.lua;.\\dxgui\\skins\\skinME\\?.lua"
        local DialogLoader = require("DialogLoader")
        local dxgui = require("dxgui")
        local SkinUtils = require("SkinUtils")
        local dlg = DialogLoader.spawnDialogFromFile(lfs.writedir() .. "Scripts\\DCSNavLink\\Crosshair.dlg")
        local skin = dlg.Cross:getSkin()
        dlg.Cross:setSkin(SkinUtils.setStaticPicture(lfs.writedir() .. "Scripts\\DCSNavLink\\Crosshair.png", skin))
        local w, h = dxgui.GetScreenSize()
        dlg:setBounds(math.floor(w / 2 - 16), math.floor(h / 2 - 16), 32, 32)
        NL.crosshair = dlg
    end)
    if not ok then log.write(LOG, log.WARNING, "crosshair unavailable: " .. tostring(err)) end
    return ok
end

local function setCrosshair(visible)
    NL.crosshairWanted = visible
    if visible and not ensureCrosshair() then return end
    if NL.crosshair then pcall(function() NL.crosshair:setVisible(visible) end) end
end

---------------------------------------------------------------- telemetry
local function isF10(cam)
    local x, y, z = cam.x, cam.y, cam.z
    return x.x == 0 and x.y == -1 and x.z == 0 and y.x == 1 and y.y == 0 and y.z == 0
        and z.x == 0 and z.y == 0 and z.z == 1
end

local function seatNumber()
    local ok, v = pcall(function()
        local h = get_param_handle("SEAT")
        if h then return h:get() end
        return nil
    end)
    if ok and v ~= nil then return tostring(math.floor(tonumber(v) or 0)) end
    return ""
end

local function sendStatus()
    local model = "none"
    local sd = LoGetSelfData()
    if sd and sd.Name then model = sd.Name end
    local f10 = 0
    local cam = LoGetCameraPosition()
    if cam and isF10(cam) then f10 = 1 end
    local busy = (NL.cmds or NL.script) and 1 or 0
    local count = NL.cmds and #NL.cmds or (NL.script and NL.scriptCount or 0)
    -- unit / group name identify the player's flight in the mission file (kneeboard route page)
    local unitName = (sd and sd.UnitName) and string.gsub(tostring(sd.UnitName), "|", "/") or ""
    local groupName = (sd and sd.GroupName) and string.gsub(tostring(sd.GroupName), "|", "/") or ""
    send(string.format("I|%s|%s|%d|%d|%d|%d|%s|%s|%s", model, seatNumber(), f10, busy, NL.idx, count, NL.batch, unitName, groupName))
end

local function sendCamera()
    local cam = LoGetCameraPosition()
    if not cam then return end
    local p = cam.p
    local geo = LoLoCoordinatesToGeoCoordinates(p.x, p.z)
    local elev = LoGetAltitude(p.x, p.z) or 0
    send(string.format("P|%.7f|%.7f|%.1f|%.0f|%d", geo.latitude, geo.longitude, elev, p.y, isF10(cam) and 1 or 0))
end

---------------------------------------------------------------- own-ship snapshot (calculator "Fill from DCS")
local function jsonString(s)
    return '"' .. string.gsub(tostring(s), '[%c"\\]', function(c) return string.format("\\u%04x", string.byte(c)) end) .. '"'
end

-- one-off read on request; every value is optional because servers and modules can withhold any of them
local function snapshot()
    local out = {}
    local function num(key, v)
        if type(v) == "number" and v == v and v > -1e12 and v < 1e12 then out[#out + 1] = string.format('"%s":%.7f', key, v) end
    end
    local function try(fn) if not fn then return nil end local ok, v = pcall(fn) if ok then return v end return nil end

    local sd = try(LoGetSelfData)
    if not sd or not sd.Name then return '{"error":"DCS exports no own aircraft (not in a cockpit, or the server forbids it)"}' end
    out[#out + 1] = '"type":' .. jsonString(sd.Name)
    if sd.LatLongAlt then
        num("lat", sd.LatLongAlt.Lat); num("lon", sd.LatLongAlt.Long); num("altM", sd.LatLongAlt.Alt)
    end
    num("hdgRad", sd.Heading)
    num("iasMs", try(LoGetIndicatedAirSpeed))
    num("tasMs", try(LoGetTrueAirSpeed))
    local v = try(LoGetVectorVelocity)       -- x = north, z = east
    if v then num("velN", v.x); num("velE", v.z) end
    local w = try(LoGetVectorWindVelocity)   -- the direction the air moves TO
    if w then num("windN", w.x); num("windE", w.z) end
    local start, model = try(LoGetMissionStartTime), try(LoGetModelTime)
    if start and model then num("timeS", (start + model) % 86400) end
    local e = try(LoGetEngineInfo)
    if e then
        num("fuelIntKg", e.fuel_internal); num("fuelExtKg", e.fuel_external)
        if e.FuelConsumption then num("flowKgS", (e.FuelConsumption.left or 0) + (e.FuelConsumption.right or 0)) end
    end
    local p = try(LoGetPayloadInfo)
    if p and p.Stations then
        local st = {}
        for n, s in pairs(p.Stations) do
            if type(n) == "number" and type(s) == "table" then
                st[#st + 1] = string.format('{"n":%d,"clsid":%s,"count":%d}', n, jsonString(s.CLSID or ""), tonumber(s.count) or 0)
            end
        end
        out[#out + 1] = '"stations":[' .. table.concat(st, ",") .. "]"
    end
    return "{" .. table.concat(out, ",") .. "}"
end

---------------------------------------------------------------- commands from PC
local function parseCmds(text)
    local list = {}
    for item in string.gmatch(text, "([^;]+)") do
        local f = fields(item, ",")
        list[#list + 1] = {
            dev = tonumber(f[1]) or 0,
            code = tonumber(f[2]) or 0,
            val = tonumber(f[3]) or 1,
            delay = (tonumber(f[4]) or 100) / 1000,
            depress = f[5] ~= "0",
        }
    end
    return list
end

local function finishBatch(state, msg)
    if NL.pressed and NL.cur and NL.cur.depress and NL.cur.dev > 0 then
        pcall(function() GetDevice(NL.cur.dev):performClickableAction(NL.cur.code, 0) end)
    end
    if NL.scriptHeld then -- a routine was stopped while holding a key
        local h = NL.scriptHeld
        pcall(function() GetDevice(h[1]):performClickableAction(h[2], 0) end)
    end
    send(string.format("D|%s|%s|%s", NL.batch, state, string.gsub(tostring(msg or ""), "[|\r\n]", " ")))
    NL.cmds, NL.cur, NL.pressed, NL.idx = nil, nil, false, 1
    NL.script, NL.scriptHeld, NL.scriptCount = nil, nil, 0
    NL.nextStatus = 0
end

---------------------------------------------------------------- display-reading routines (F-14B(U) CDNU)
-- Some cockpits cannot be programmed with a fixed key list: the F-14B(U) CDNU must be read between key presses
-- (row-to-key mapping, list length, view mode, sub-page). A routine is a coroutine resumed once per frame that
-- performs at most one cockpit action per resume. It fails closed: when the display is not what it expects it
-- stops and reports, it never keeps typing blind. Logic after docs/F14BU-ENTRY-SPEC.md.
NL.scriptCount = 0

local function now() return socket.gettime() end
local function wait(ms)
    local t = now() + ms / 1000
    repeat coroutine.yield() until now() >= t
end
local function press(dev, code, holdMs, postMs)
    GetDevice(dev):performClickableAction(code, 1)
    NL.scriptHeld = { dev, code }
    wait(holdMs)
    GetDevice(dev):performClickableAction(code, 0)
    NL.scriptHeld = nil
    coroutine.yield()
    if postMs and postMs > 0 then wait(postMs) end
end

-- list_indication(n) -> ordered { {name=, value=}, ... } (blocks separated by a line of 41 '-')
local DELIM = string.rep("-", 41)
local function readDisplay(id)
    local txt = list_indication(id) or ""
    local out, name, value, n = {}, nil, nil, 0
    local function flush() if name then out[#out + 1] = { name = name, value = value or "" } end end
    for line in string.gmatch(txt, "[^\n]+") do
        line = string.gsub(line, "\r$", "")
        if line == DELIM then
            flush(); name, value, n = nil, nil, 0
        else
            n = n + 1
            if n == 1 then name = line
            elseif line ~= "children are {" and line ~= "}" then value = value and (value .. "\n" .. line) or line end
        end
    end
    flush()
    return out
end
local function valueOf(disp, name)
    for _, e in ipairs(disp) do if e.name == name then return e.value end end
    return ""
end
-- case-insensitive "contains" (the real CDNU mixes case, e.g. "Progress 1/3")
local function has(s, text) return string.find(string.upper(s or ""), string.upper(text), 1, true) ~= nil end
local function findName(disp, text)
    for _, e in ipairs(disp) do if has(e.value, text) then return e.name end end
    return nil
end

local F14BU = { DEV = 81, DISPLAY = nil }

-- Which list_indication holds the CDNU text? DCS-BIOS / DCS-DTC used 28, but in DCS 2.9 (Nov 2026) the text is on 27
-- and 28 only holds empty "cdnu_symbology_present" placeholders. Find it by content instead: the CDNU is the display
-- with a bracketed scratchpad line "[ ... ]" and several text lines.
function F14BU.locate()
    local first = nil
    for id = 0, 80 do
        local ok, d = pcall(readDisplay, id)
        if ok then
            local scratch = false
            for _, e in ipairs(d) do
                if string.match(e.value, "^[^%[]?%[.*%]%s*$") then scratch = true end
            end
            if scratch then
                -- prefer the display directly before the "cdnu_symbology_present" placeholder (DCS 2.9 layout)
                local okNext, nextTxt = pcall(list_indication, id + 1)
                if okNext and type(nextTxt) == "string" and has(nextTxt, "cdnu_symbology") then return id end
                first = first or id
            end
        end
    end
    return first
end
F14BU.KEY = { UP = 3045, DOWN = 3046, RIGHT = 3048, DOT = 3049, SLASH = 3051, CLR = 3054, IDX = 3055, FPLN = 3056, DIR = 3058 }
local function lsk(i) return 3059 + i end -- LSK 1-4 = 3060-3063

local function cdnuKey(c)
    if string.match(c, "%d") then return 3001 + tonumber(c) end
    if string.match(c, "%u") then return 3011 + (string.byte(c) - string.byte("A")) end
    if c == "." then return F14BU.KEY.DOT end
    if c == "/" then return F14BU.KEY.SLASH end
    error("cannot type '" .. c .. "' on the CDNU", 0)
end
local function cdnu(code, holdMs, postMs) press(F14BU.DEV, code, holdMs or 150, postMs or 150) end
local function typeText(s)
    for i = 1, #s do
        local c = string.sub(s, i, i)
        press(F14BU.DEV, cdnuKey(c), 150, (string.sub(s, i + 1, i + 1) == c) and 100 or 0)
    end
end

function F14BU.run(points)
    cdnu(F14BU.KEY.CLR, 900, 150)         -- clear the scratchpad
    cdnu(F14BU.KEY.IDX, 150, 300)
    -- find the display carrying the CDNU text now that it certainly shows a page
    F14BU.DISPLAY = F14BU.locate()
    if not F14BU.DISPLAY then
        error("CDNU text not found on any cockpit display. Is the CDNU lit and showing a page? " ..
              "Settings > Diagnostics > Read cockpit displays shows what DCS exports.", 0)
    end
    local function read() return readDisplay(F14BU.DISPLAY) end
    local d = read()
    -- discover which display line belongs to which line-select key (IDX page: START/ZEROISE/TIME/.../INTERCEPT)
    local rows = { findName(d, "START"), findName(d, "ZEROISE"), findName(d, "TIME"), findName(d, "INTERCEPT") }
    local title = findName(d, "Index")
    if not (rows[1] and rows[2] and rows[3] and rows[4] and title) then
        -- include what the display does show, so the problem can be diagnosed from the tablet / PC log
        local seen, anyText = {}, false
        for _, e in ipairs(d) do
            local v = string.gsub(e.value, "%s+", " ")
            if string.match(v, "%S") then anyText = true end
            seen[#seen + 1] = e.name .. "=" .. string.sub(v, 1, 30)
        end
        if not anyText then
            error("DCS gives no CDNU text (display " .. F14BU.DISPLAY .. " has no lines). Is the CDNU screen lit and showing a page? " ..
                  "Settings > Diagnostics > Read cockpit displays shows what DCS exports.", 0)
        end
        error("CDNU IDX page not recognised. Display " .. F14BU.DISPLAY .. " shows: " .. string.sub(table.concat(seen, " ; "), 1, 500), 0)
    end
    local function row(disp, i) return valueOf(disp, rows[i]) end
    local function trimmed(t) return (string.gsub(string.gsub(t, "^%s+", ""), "^%*", "", 1)) end

    -- The exported CDNU text lags the key presses by a few frames (seen in DCS, Nov 2026: right after the last key
    -- the scratchpad still lacked that character). Poll until the display shows what we expect, up to ms.
    local function waitFor(cond, ms)
        local t = now() + (ms or 1500) / 1000
        while true do
            local r = cond(read())
            if r then return r end
            if now() >= t then return nil end
            wait(50)
        end
    end

    -- type text and remember which display line is the scratchpad (the line now showing that text)
    local function typeIntoScratchpad(text)
        local before = {}
        for _, e in ipairs(read()) do if has(e.value, text) then before[e.name] = true end end
        typeText(text)
        local name = waitFor(function(disp)
            for _, e in ipairs(disp) do
                if not before[e.name] and has(e.value, text) then return e.name end
            end
        end)
        if name then return name end
        error("typed '" .. text .. "' but it does not appear on the CDNU scratchpad", 0)
    end
    -- after a line-select press the scratchpad must be empty again; otherwise the CDNU rejected the entry
    local function accepted(scratch, text, what)
        if not waitFor(function(disp) return not has(valueOf(disp, scratch), text) end) then
            cdnu(F14BU.KEY.CLR, 900, 150)
            error("CDNU rejected the " .. what .. " '" .. text .. "'", 0)
        end
    end
    local function titleIs(t) return waitFor(function(disp) return has(valueOf(disp, title), t) end) end
    local function toPage1()
        if has(valueOf(read(), title), "2/2") then cdnu(F14BU.KEY.RIGHT, 150, 150) end
        if not titleIs("1/2") then error("WP EDIT page did not open", 0) end
    end
    local function enter(text, key, what)
        local scratch = typeIntoScratchpad(text)
        cdnu(lsk(key), 150, 250)
        accepted(scratch, text, what)
    end
    -- Names must be unique on the CDNU: a name another waypoint already has gives "NAME IN USE" in the scratchpad
    -- (seen in DCS, Nov 2026). That is not a reason to stop: clear it, keep the point without the name, tell the user.
    -- A point that already carries the name (re-entering the same plan) is left alone.
    local notes = {}
    local function name(p)
        if p.name == "" then return end
        for _, e in ipairs(read()) do
            -- (the scratchpad "[...]" line does not count)
            if not string.match(e.value, "^[^%[]?%[.*%]%s*$") and has(e.value, p.name) then return end -- already named so
        end
        local scratch = typeIntoScratchpad("/" .. p.name)
        cdnu(lsk(1), 150, 250)
        accepted(scratch, "/" .. p.name, "name")
        if waitFor(function(disp) return has(valueOf(disp, scratch), "IN USE") end, 300) then
            cdnu(F14BU.KEY.CLR, 900, 150)
            notes[#notes + 1] = p.num .. ": name " .. p.name .. " is used by another waypoint, left unnamed"
        end
    end
    local function elevation(ft)
        cdnu(F14BU.KEY.RIGHT, 150, 150)
        if not titleIs("2/2") then error("WP EDIT page 2/2 did not open", 0) end
        enter(tostring(ft), 4, "elevation")
    end

    cdnu(F14BU.KEY.DIR, 150, 300)
    for i, p in ipairs(points) do
        NL.idx = i
        local num = tostring(p.num)
        d = read()
        -- DCS bug: with an empty flight plan the FPLN page has no End line -> insert the first point via DIR
        if has(row(d, 2), "AUTO") and has(row(d, 3), "End of Flight Plan") then
            enter(p.coord, 3, "position")
        end
        cdnu(F14BU.KEY.FPLN, 150, 250)
        -- scroll to the top; switch EXPAND -> COMPACT (4 waypoints per page)
        cdnu(F14BU.KEY.UP, 150, 250)
        for _ = 1, 50 do
            d = read()
            local first = row(d, 1)
            if has(row(d, 4), "EXPAND") then cdnu(lsk(4), 150, 250) end
            cdnu(F14BU.KEY.UP, 150, 250)
            if row(read(), 1) == first then break end
        end
        local placed = false
        for _ = 1, 50 do
            d = read()
            local hit, endRow = nil, nil
            for r = 1, 4 do
                local t = trimmed(row(d, r))
                local after = string.sub(t, #num + 1, #num + 1)
                if string.sub(t, 1, #num) == num and (after == " " or after == "/" or after == "") then hit = r; break end
                if string.upper(t) == "END OF FLIGHT PLAN" then endRow = r end
            end
            if hit then
                -- the waypoint number exists: edit it
                cdnu(lsk(hit), 150, 250)
                toPage1()
                enter(p.coord, 1, "position")
                name(p)
                elevation(p.ft)
                cdnu(F14BU.KEY.FPLN, 150, 250)
                placed = true
                break
            elseif endRow then
                -- insert at the end of the flight plan
                local scratch = typeIntoScratchpad(p.coord)
                cdnu(lsk(endRow), 150, 250)
                -- airborne the CDNU asks CONFIRM FLT PLN CHG instead of clearing the scratchpad: confirm the change
                local asked = waitFor(function(disp)
                    if findName(disp, "CONFIRM") then return "confirm" end
                    if not has(valueOf(disp, scratch), p.coord) then return "taken" end
                end)
                if asked == "confirm" then cdnu(lsk(endRow), 150, 250) end
                accepted(scratch, p.coord, "position")
                cdnu(lsk(endRow), 150, 250) -- open WP EDIT on the new point
                toPage1()
                name(p)
                enter(num, 3, "waypoint number")
                elevation(p.ft)
                cdnu(F14BU.KEY.FPLN, 150, 250)
                placed = true
                break
            else
                cdnu(F14BU.KEY.DOWN, 150, 250)
            end
        end
        if not placed then error("could not find waypoint " .. num .. " or the end of the flight plan on the CDNU", 0) end
    end
    return table.concat(notes, "; ")
end

-- payload: first line = routine name, then num,name,coord,feet;...
local ROUTINES = { F14BU = F14BU.run }
local function startScript(batch, text)
    local nl = string.find(text, "\n", 1, true)
    local name = nl and string.sub(text, 1, nl - 1) or text
    local routine = ROUTINES[name]
    if not routine then send("D|" .. batch .. "|error|unknown routine " .. name); return end
    local points = {}
    for item in string.gmatch(nl and string.sub(text, nl + 1) or "", "([^;]+)") do
        local f = fields(item, ",")
        points[#points + 1] = { num = tonumber(f[1]), name = f[2] or "", coord = f[3] or "", ft = math.max(0, tonumber(f[4]) or 0) }
    end
    NL.batch, NL.idx, NL.scriptCount = batch, 1, #points
    NL.script = coroutine.create(function() return routine(points) end)
    NL.nextStatus = 0
end

local function stepScript()
    -- a routine may return a note for the user (e.g. names the CDNU refused) along with "done"
    local ok, res = coroutine.resume(NL.script)
    if not ok then finishBatch("error", res)
    elseif coroutine.status(NL.script) == "dead" then finishBatch("done", type(res) == "string" and res or "") end
end

local function handle(msg)
    local t = string.sub(msg, 1, 1)
    if t == "H" then
        NL.lastHeartbeat = socket.gettime()
        local hz = tonumber(string.sub(msg, 3)) or 0
        if hz > 10 then hz = 10 end
        NL.camInterval = hz > 0 and (1 / hz) or 0
    elseif t == "C" then
        setCrosshair(string.sub(msg, 3, 3) == "1")
    elseif t == "S" then
        if NL.cmds or NL.script then finishBatch("stopped", "") end
        NL.chunks = nil
    elseif t == "K" or t == "B" then
        -- K = fixed key list, B = display-reading routine (first line = routine name); both chunked the same way
        local parts = fields(msg, "|")
        local batch, idx, count = parts[2], tonumber(parts[3]), tonumber(parts[4])
        local data = string.sub(msg, #parts[1] + #parts[2] + #parts[3] + #parts[4] + 5) -- B payload may contain '|'
        if NL.cmds or NL.script then send("D|" .. batch .. "|error|busy"); return end
        if NL.chunkBatch ~= batch then
            NL.chunkBatch, NL.chunks, NL.chunkCount, NL.chunkGot = batch, {}, count, 0
        end
        if not NL.chunks[idx] then NL.chunkGot = NL.chunkGot + 1 end
        NL.chunks[idx] = data
        if NL.chunkGot >= NL.chunkCount then
            local text = table.concat(NL.chunks)
            NL.chunks, NL.chunkBatch = nil, nil
            if t == "K" then
                NL.cmds = parseCmds(text)
                NL.batch, NL.idx, NL.pressed = batch, 1, false
                NL.nextStatus = 0
            else
                startScript(batch, text)
            end
        end
    elseif t == "Y" then
        -- diagnostics: raw text of the cockpit displays (list_indication 0..60), chunked back to the PC
        local f = fields(msg, "|")
        local req = f[2] or ""
        local parts = {}
        local sd = LoGetSelfData()
        parts[#parts + 1] = "aircraft: " .. tostring(sd and sd.Name) .. "\n"
        for id = 0, 200 do
            local ok, txt = pcall(list_indication, id)
            if ok and type(txt) == "string" and txt ~= "" then
                parts[#parts + 1] = "### list_indication(" .. id .. ")\n" .. string.sub(txt, 1, 4000) .. "\n"
            end
        end
        -- cockpit parameters: some modules publish display lines here instead of in list_indication
        local okp, params = pcall(function() return list_cockpit_params() end)
        if okp and type(params) == "string" then
            parts[#parts + 1] = "### list_cockpit_params()\n" .. string.sub(params, 1, 120000) .. "\n"
        else
            parts[#parts + 1] = "### list_cockpit_params() unavailable: " .. tostring(params) .. "\n"
        end
        -- what the F-14B(U) CDNU device (81) offers besides performClickableAction
        pcall(function()
            local dev = GetDevice(81)
            local names = {}
            local mt = dev and getmetatable(dev)
            local idx = mt and mt.__index
            if type(idx) == "table" then for k in pairs(idx) do names[#names + 1] = tostring(k) end end
            table.sort(names)
            parts[#parts + 1] = "### GetDevice(81) methods: " .. table.concat(names, ", ") .. "\n"
        end)
        local all = table.concat(parts)
        local size = 7000
        local n = math.max(1, math.ceil(#all / size))
        for i = 1, n do
            send("Y|" .. req .. "|" .. i .. "|" .. n .. "|" .. string.sub(all, (i - 1) * size + 1, i * size))
        end
    elseif t == "A" then
        local f = fields(msg, "|")
        local ok, json = pcall(snapshot)
        if not ok then
            log.write(LOG, log.WARNING, "snapshot: " .. tostring(json))
            json = '{"error":"reading the aircraft state failed, see dcs.log"}'
        end
        send("A|" .. (f[2] or "") .. "|" .. json)
    elseif t == "G" then
        -- mission editor x,y (x = north) -> lat,lon via the map's own projection
        local f = fields(msg, "|")
        local out = {}
        for pair in string.gmatch(f[3] or "", "([^;]+)") do
            local xy = fields(pair, ",")
            local x, y = tonumber(xy[1]), tonumber(xy[2])
            if x and y then
                local g = LoLoCoordinatesToGeoCoordinates(x, y)
                out[#out + 1] = string.format("%.7f,%.7f", g.latitude, g.longitude)
            else
                out[#out + 1] = "0,0"
            end
        end
        send("G|" .. (f[2] or "") .. "|" .. table.concat(out, ";"))
    elseif t == "E" then
        local f = fields(msg, "|")
        local out = {}
        for pair in string.gmatch(f[3] or "", "([^;]+)") do
            local ll = fields(pair, ",")
            local lat, lon = tonumber(ll[1]), tonumber(ll[2])
            local e = 0
            if lat and lon then
                local lo = LoGeoCoordinatesToLoCoordinates(lon, lat) -- longitude first
                e = LoGetAltitude(lo.x, lo.z) or 0
            end
            out[#out + 1] = string.format("%.1f", e)
        end
        send("E|" .. (f[2] or "") .. "|" .. table.concat(out, ";"))
    end
end

---------------------------------------------------------------- key press state machine (one action per frame)
local function stepKeys(now)
    if not NL.cmds then return end
    if NL.pressed then
        if now < NL.releaseAt then return end
        local c = NL.cur
        if c.depress and c.dev > 0 then GetDevice(c.dev):performClickableAction(c.code, 0) end
        NL.pressed = false
        NL.idx = NL.idx + 1
        return
    end
    local c = NL.cmds[NL.idx]
    if not c then finishBatch("done", ""); return end
    NL.cur = c
    if c.dev > 0 then
        local dev = GetDevice(c.dev)
        if not dev then error("no device " .. c.dev) end
        dev:performClickableAction(c.code, c.val)
    end
    NL.releaseAt = now + c.delay
    NL.pressed = true
end

---------------------------------------------------------------- export callbacks
-- All four are idempotent: if another script chains to us AND we re-attach (DCSNavLink_ensure), they may be
-- called twice per frame. Start/stop are guarded, the frame work runs once per frame, rates are clock based.
NL.frame = 0
NL.lastBeforeFrame = -1

local function onStart()
    if NL.udp then return end
    local ok, err = pcall(function()
        NL.udp = socket.udp()
        NL.udp:setsockname(HOST, IN_PORT)
        NL.udp:settimeout(0)
    end)
    if not ok then log.write(LOG, log.ERROR, "socket: " .. tostring(err)); NL.udp = nil
    else log.write(LOG, log.INFO, "listening on " .. HOST .. ":" .. IN_PORT) end
end

local function onStop()
    if not NL.udp then return end
    pcall(function()
        if NL.cmds then finishBatch("stopped", "mission ended") end
        send("I|none||0|0|0|0|")
        if NL.crosshair then NL.crosshair:setVisible(false) end
        NL.udp:close()
    end)
    NL.udp = nil
end

local function onBefore()
    if not NL.udp then onStart() end -- loaded after LuaExportStart already ran (late attach)
    if not NL.udp or NL.lastBeforeFrame == NL.frame then return end
    NL.lastBeforeFrame = NL.frame
    local ok, err = pcall(function()
        -- drain at most a few datagrams per frame
        for _ = 1, 8 do
            local msg = NL.udp:receive()
            if not msg then break end
            handle(msg)
        end
        if NL.cmds then stepKeys(socket.gettime()) elseif NL.script then stepScript() end
    end)
    if not ok then
        log.write(LOG, log.ERROR, "frame: " .. tostring(err))
        if NL.cmds or NL.script then finishBatch("error", tostring(err)) end
    end
end

local function onAfter()
    NL.frame = NL.frame + 1
    if not NL.udp then return end
    local now = socket.gettime()
    local subscribed = (now - NL.lastHeartbeat) < 3
    if not subscribed and NL.crosshairWanted then setCrosshair(false) end
    -- 1 Hz status while the PC app is alive; 0.2 Hz otherwise so the PC app can discover us
    if now >= NL.nextStatus then
        NL.nextStatus = now + ((subscribed or NL.cmds) and 1 or 5)
        pcall(sendStatus)
    end
    if subscribed and NL.camInterval > 0 and now >= NL.nextCam then
        NL.nextCam = now + NL.camInterval
        pcall(sendCamera)
    end
end

-- Wraps whatever export callbacks exist right now (keeping them working) and puts ours on top.
local ours = {}
local function attach()
    if ours.start ~= nil and LuaExportStart == ours.start and LuaExportStop == ours.stop
        and LuaExportBeforeNextFrame == ours.before and LuaExportAfterNextFrame == ours.after then
        return false -- still ours, nothing replaced us
    end
    local prev = {
        start = LuaExportStart, stop = LuaExportStop,
        before = LuaExportBeforeNextFrame, after = LuaExportAfterNextFrame,
    }
    ours.start = function() callUp(prev.start, "LuaExportStart"); onStart() end
    ours.stop = function() callUp(prev.stop, "LuaExportStop"); onStop() end
    ours.before = function() callUp(prev.before, "LuaExportBeforeNextFrame"); onBefore() end
    ours.after = function() callUp(prev.after, "LuaExportAfterNextFrame"); onAfter() end
    LuaExportStart, LuaExportStop = ours.start, ours.stop
    LuaExportBeforeNextFrame, LuaExportAfterNextFrame = ours.before, ours.after
    return true
end

-- Export.lua runs this file from its FIRST line (so a failing script further down cannot stop it) and calls
-- DCSNavLink_ensure() from its LAST line, in case a script in between replaced the callbacks without chaining.
if DCSNavLink_ensure then
    log.write(LOG, log.WARNING, "loaded twice; keeping the first copy")
else
    attach()
    function DCSNavLink_ensure()
        if attach() then log.write(LOG, log.INFO, "re-attached: a script later in Export.lua replaced the export callbacks") end
    end
    log.write(LOG, log.INFO, "Loaded")
end
