"""
Runs the DCSNavLink Lua hooks in a real Lua 5.1 interpreter (DCS uses Lua 5.1) against mocked DCS APIs.

  python -I tools/test-lua.py        (needs lupa: pip install --target .tools/py lupa)

Covers what cannot be unit-tested in C#:
  * Export.lua layouts like the user's (Stream Deck, Raygun, MOZA, TelemFFB, Tacview) where another tool's line
    errors or replaces the export callbacks without chaining
  * status / camera / key-entry behaviour of DCSNavLink.lua, incl. "one cockpit click per frame" when attached twice
  * the GUI hook: absolute mission path, mission data from DCS memory as JSON chunks
"""
import json, os, re, shutil, sys, tempfile

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, os.path.join(ROOT, ".tools", "py"))
import lupa.lua51 as lupa  # noqa: E402

failures = 0


def check(ok, what):
    global failures
    print(("PASS  " if ok else "FAIL  ") + what)
    if not ok:
        failures += 1


def cs_const(name):
    """Reads ExportLua.TopLine / BottomLine from the C# source so both sides always match."""
    src = open(os.path.join(ROOT, "pc", "DCSNavLink.Core", "Install", "ExportLua.cs"), encoding="utf-8").read()
    m = re.search(r"public const string " + name + r"\s*=\s*((?:\s*\"(?:[^\"\\]|\\.)*\"\s*\+?)+);", src)
    parts = re.findall(r"\"((?:[^\"\\]|\\.)*)\"", m.group(1))
    return "".join(p.encode("latin-1").decode("unicode_escape") for p in parts)


def cs_array(name):
    """Reads a `static readonly string[] Name = { "...", ... };` from ExportLua.cs."""
    src = open(os.path.join(ROOT, "pc", "DCSNavLink.Core", "Install", "ExportLua.cs"), encoding="utf-8").read()
    body = re.search(name + r"\s*=\s*\{(.*?)\};", src, re.S).group(1)
    return [p.encode("latin-1").decode("unicode_escape") for p in re.findall(r"\"((?:[^\"\\]|\\.)*)\"", body)]


TOP, BOTTOM = cs_const("TopLine"), cs_const("BottomLine")
TOP_BLOCK = "\n".join(cs_array("TopComment") + [TOP]) + "\n"
BOTTOM_BLOCK = "\n".join(cs_array("BottomComment") + [BOTTOM]) + "\n"

# ---------------------------------------------------------------- fake Saved Games with the user's tools
SG = tempfile.mkdtemp(prefix="nl-lua-") + os.sep
scripts = os.path.join(SG, "Scripts")
shutil.copytree(os.path.join(ROOT, "dcs", "Scripts", "DCSNavLink"), os.path.join(scripts, "DCSNavLink"))
os.makedirs(os.path.join(scripts, "MOZA"))
os.makedirs(os.path.join(scripts, "DCS-ExportScript"))
TOOLS = {
    # chains properly (like the real Stream Deck ExportScript and Tacview)
    r"DCS-ExportScript\ExportScript.lua": """
        local p = {s=LuaExportStart, b=LuaExportBeforeNextFrame, a=LuaExportAfterNextFrame, t=LuaExportStop}
        function LuaExportStart() CALLS.streamdeck = (CALLS.streamdeck or 0) + 1; if p.s then p.s() end end
        function LuaExportAfterNextFrame() if p.a then p.a() end end
        function LuaExportBeforeNextFrame() if p.b then p.b() end end
        function LuaExportStop() if p.t then p.t() end end""",
    # replaces the callbacks WITHOUT chaining (a badly behaved tool)
    r"DCS-raygun.lua": """
        if RAYGUN_REPLACES then
            function LuaExportStart() CALLS.raygun = (CALLS.raygun or 0) + 1 end
            function LuaExportAfterNextFrame() end
            function LuaExportBeforeNextFrame() end
        end""",
    r"MOZA\MOZA.lua": "if MOZA_FAILS then error('MOZA.lua: cannot open device') end",
    "TacviewGameExport.lua": """
        local p = {s=LuaExportStart, a=LuaExportAfterNextFrame, b=LuaExportBeforeNextFrame}
        function LuaExportStart() CALLS.tacview = (CALLS.tacview or 0) + 1; if p.s then p.s() end end
        function LuaExportAfterNextFrame() if p.a then p.a() end end
        function LuaExportBeforeNextFrame() if p.b then p.b() end end""",
}
for rel, code in TOOLS.items():
    with open(os.path.join(scripts, rel.replace("\\", os.sep)), "w") as f:
        f.write(code)

USER_LINES = r"""-- Stream Deck
dofile(lfs.writedir()..[[Scripts\DCS-ExportScript\ExportScript.lua]])
-- Raygun
local dcsRg=require('lfs');dofile(dcsRg.writedir()..[[Scripts\DCS-raygun.lua]])

--MOZA FFB algorighm 1.0.0.3
dofile(lfs.writedir() .. [[Scripts\MOZA\MOZA.lua]])

--TelemFFB algorighm
package.cpath = package.cpath .. ";"..require('lfs').writedir().."\\Scripts\\?.dll"
if TELEMFFB_FAILS then require("telemffb") end

--Tacview
local Tacviewlfs=require('lfs');dofile(Tacviewlfs.writedir()..'Scripts/TacviewGameExport.lua')
"""
OLD_LAYOUT = USER_LINES + 'local dcsNavLinkOk, dcsNavLinkErr = pcall(function() dofile(lfs.writedir()..[[Scripts\\DCSNavLink\\DCSNavLink.lua]]) end) if not dcsNavLinkOk then log.write("DCSNAVLINK", log.ERROR, tostring(dcsNavLinkErr)) end\n'
NEW_LAYOUT = TOP_BLOCK + USER_LINES + BOTTOM_BLOCK  # exactly what the installer writes, comments included

PRELUDE = r"""
CALLS, SENT, INBOX, CLICKS, LOG = {}, {}, {}, {}, {}
NOW = 1000
log = { INFO = 'INFO', WARNING = 'WARNING', ERROR = 'ERROR', write = function(_, lvl, msg) LOG[#LOG + 1] = lvl .. ' ' .. msg end }
lfs = { writedir = function() return SAVED_GAMES end, currentdir = function() return [[C:\DCS World]] end }
package.loaded.lfs = lfs
local udpmt = {}
udpmt.__index = udpmt
OTHER_SENT = {}   -- datagrams other tools (e.g. DCS-ExportScripts) send, by port
function udpmt:settimeout() return 1 end
function udpmt:setoption() return 1 end
function udpmt:setsockname(h, p) if p == 42111 then BOUND = (BOUND or 0) + 1 end return 1 end
function udpmt:sendto(msg, h, p)
    if p == 42112 then SENT[#SENT + 1] = msg else OTHER_SENT[p] = (OTHER_SENT[p] or 0) + 1 end
    return #msg
end
function udpmt:receive() return table.remove(INBOX, 1) end
function udpmt:receivefrom() return nil, 'timeout' end
function udpmt:close() end
local function newtry(fin) return function(v, ...) if v == nil then if fin then fin() end error({ (...) }, 0) end return v, ... end end
package.preload.socket = function()
    return {
        udp = function() return setmetatable({}, udpmt) end, gettime = function() return NOW end,
        try = newtry(), newtry = newtry,
        protect = function(f) return function(...) local r = { pcall(f, ...) } if r[1] then return unpack(r, 2) end
            local e = r[2] if type(e) == 'table' then return nil, e[1] end error(e, 0) end end,
    }
end
-- DCS-ExportScripts opens its log with mode "wa": DCS tolerates it, the plain MSVC C runtime aborts the process
local _open = io.open
io.open = function(p, m) if m == 'wa' then m = 'a' end return _open(p, m) end
-- anything else a real export tool may call: cockpit indications and Lo* functions default to empty
function list_indication() return '' end
setmetatable(_G, { __index = function(_, k) if type(k) == 'string' and k:match('^Lo') then return function() return nil end end end })
SELF = { Name = 'F-16C_50', UnitName = 'Enfield-1', GroupName = 'Enfield' }
function LoGetSelfData() return SELF end
CAM = { p = { x = 1, y = 2000, z = 3 }, x = { x = 0, y = -1, z = 0 }, y = { x = 1, y = 0, z = 0 }, z = { x = 0, y = 0, z = 1 } }
function LoGetCameraPosition() return CAM end
function LoLoCoordinatesToGeoCoordinates(x, z) return { latitude = 41.5, longitude = 42.25 } end
function LoGetAltitude() return 123.4 end
function get_param_handle() return { get = function() return 0 end } end
function GetDevice(id) return {
    performClickableAction = function(_, code, val) CLICKS[#CLICKS + 1] = { frame = FRAME, dev = id, code = code, val = val } end,
    get_argument_value = function() return 0 end, SetCommand = function() end, update_arguments = function() end,
    get_frequency = function() return 0 end, is_on = function() return false end,
} end
FRAME = 0
function run_frames(n, dt)
    for _ = 1, n do
        FRAME = FRAME + 1
        NOW = NOW + (dt or 0.02)
        if LuaExportBeforeNextFrame then LuaExportBeforeNextFrame() end
        if LuaExportAfterNextFrame then LuaExportAfterNextFrame() end
    end
end
"""


def _listdir(path):
    try:
        return [".", ".."] + os.listdir(path)
    except OSError:
        return []


def _attributes(path, what=None):
    if not os.path.exists(path):
        return None
    mode = "directory" if os.path.isdir(path) else "file"
    return mode if what == "mode" else {"mode": mode}


def new_lua(**flags):
    lua = lupa.LuaRuntime(unpack_returned_tuples=True)
    lua.globals().SAVED_GAMES = SG
    lua.globals().py_listdir = lambda p: lua.table_from(_listdir(p))
    lua.globals().py_attributes = lambda p, what=None: (lambda a: lua.table_from(a) if isinstance(a, dict) else a)(_attributes(p, what))
    lua.execute(PRELUDE)
    # lfs.dir / lfs.attributes backed by the real file system (DCS-ExportScripts scans its module folder)
    lua.execute("""
        function lfs.dir(p) local names = py_listdir(p) local i = 0
            return function() i = i + 1 return names[i] end end
        function lfs.attributes(p, what) return py_attributes(p, what) end
    """)
    for k, v in flags.items():
        lua.globals()[k] = v
    return lua


def run_export(lua, text):
    """Like DCS: Export.lua runs top to bottom and stops at the first error."""
    with open(os.path.join(scripts, "Export.lua"), "w") as f:
        f.write(text)
    r = lua.eval("function(p) local ok, e = pcall(dofile, p) return ok, tostring(e) end")(os.path.join(scripts, "Export.lua"))
    return r[0], r[1]


def sent(lua):
    return [lua.globals().SENT[i] for i in range(1, len(lua.globals().SENT) + 1)]


def status_lines(lua):
    return [s for s in sent(lua) if s.startswith("I|")]


# ---------------------------------------------------------------- 1. the user's situation
lua = new_lua(MOZA_FAILS=True)
ok, err = run_export(lua, OLD_LAYOUT)
lua.execute("if LuaExportStart then LuaExportStart() end")
lua.globals().run_frames(300)
check(not ok and not status_lines(lua), "old layout + a failing tool above our line: DCSNavLink never loads (reproduces 'waiting for DCS')")

lua = new_lua(MOZA_FAILS=True)
ok, err = run_export(lua, NEW_LAYOUT)
lua.execute("LuaExportStart()")
lua.globals().run_frames(300)
st = status_lines(lua)
check(not ok and len(st) >= 1 and st[0].startswith("I|F-16C_50|0|1|"),
      "new layout + the same failing tool: DCSNavLink still loads and reports (" + (st[0] if st else "nothing") + ")")
if not st:
    print("      Export.lua error:", err)
    print("      dcs.log:", [lua.globals().LOG[i] for i in range(1, len(lua.globals().LOG) + 1)])
check(lua.globals().CALLS.streamdeck == 1, "new layout: Stream Deck script (loaded after us, chaining) still runs")

lua = new_lua(TELEMFFB_FAILS=True)
ok, _ = run_export(lua, NEW_LAYOUT)
lua.execute("LuaExportStart()")
lua.globals().run_frames(300)
check(not ok and len(status_lines(lua)) >= 1, "new layout + TelemFFB DLL missing: DCSNavLink still reports")

# ---------------------------------------------------------------- 2. a tool that replaces the callbacks
lua = new_lua(RAYGUN_REPLACES=True)
ok, err = run_export(lua, NEW_LAYOUT)
lua.execute("LuaExportStart()")
lua.globals().run_frames(300)
c = lua.globals().CALLS
check(ok and len(status_lines(lua)) >= 1, "Raygun replaces callbacks without chaining: last line re-attaches DCSNavLink")
check(c.raygun == 1 and c.tacview == 1, "re-attach keeps Raygun and Tacview working")
check(any("re-attached" in lua.globals().LOG[i] for i in range(1, len(lua.globals().LOG) + 1)), "re-attach is logged to dcs.log")
check(lua.globals().BOUND == 1, "socket bound once even though DCSNavLink's start runs via two chains")

# worst case: a tool replaces the callbacks AND a later tool crashes -> Export.lua's last line never runs.
# Nothing inside Export.lua can recover; the GUI hook then calls DCSNavLink_ensure() through net.dostring_in.
lua = new_lua(RAYGUN_REPLACES=True, MOZA_FAILS=True)
run_export(lua, NEW_LAYOUT)
lua.execute("LuaExportStart()")
lua.globals().run_frames(100)
before = len(status_lines(lua))
lua.execute("DCSNavLink_ensure()")  # what the GUI hook's net.dostring_in('export', ...) does
lua.globals().run_frames(300)
check(before == 0 and len(status_lines(lua)) >= 1, "replaced + crash below: late re-attach (GUI hook) brings DCSNavLink back")

# ---------------------------------------------------------------- 3. attached twice: still one click per frame
lua.globals().INBOX[1] = "H|5"
lua.globals().run_frames(2)
check(any(s.startswith("P|41.5000000|42.2500000|123.4|2000|1") for s in sent(lua)), "camera / F10 position sent while subscribed")
lua.globals().INBOX[1] = "K|b1|1|1|17,3002,1,50,1;17,3003,1,50,1;0,0,0,100,0;17,3004,-1,50,1;"
lua.globals().run_frames(80, 0.02)
clicks = [lua.globals().CLICKS[i] for i in range(1, len(lua.globals().CLICKS) + 1)]
presses = [(k.code, k.val) for k in clicks if k.val != 0]
frames = [k.frame for k in clicks]
check(presses == [(3002, 1), (3003, 1), (3004, -1)], "key batch pressed in order: " + str(presses))
check(len(frames) == len(set(frames)), "never more than one cockpit click per frame although attached twice")
check(any(s == "D|b1|done|" for s in sent(lua)), "batch completion reported")
lua.globals().INBOX[1] = "G|r1|-284000.0,683000.0;1,2"
lua.globals().run_frames(1)
check("G|r1|41.5000000,42.2500000;41.5000000,42.2500000" in sent(lua), "mission x/y converted through LoLoCoordinatesToGeoCoordinates")

# own-ship snapshot for the calculator: full data, then a server that withholds the optional parts
lua.execute("""
    SELF.LatLongAlt = { Lat = 41.5, Long = 42.25, Alt = 3000 }; SELF.Heading = 1.5
    function LoGetTrueAirSpeed() return 200 end
    function LoGetVectorVelocity() return { x = 200, y = 0, z = 0 } end
    function LoGetVectorWindVelocity() return { x = -5, y = 0, z = 0 } end
    function LoGetMissionStartTime() return 36000 end
    function LoGetModelTime() return 61 end
    function LoGetEngineInfo() return { fuel_internal = 2500, fuel_external = 100, FuelConsumption = { left = 0.5, right = 0.5 } } end
    function LoGetPayloadInfo() return { Stations = { [1] = { CLSID = '{AIM-"9"}', count = 1 }, [2] = { CLSID = '', count = 0 } } } end
    INBOX[1] = 'A|s1'
""")
lua.globals().run_frames(1)
snap = [s for s in sent(lua) if s.startswith("A|s1|")]
doc = json.loads(snap[-1].split("|", 2)[2]) if snap else {}
check(doc.get("type") == "F-16C_50" and doc.get("fuelIntKg") == 2500 and doc.get("flowKgS") == 1 and doc.get("timeS") == 36061
      and doc.get("lat") == 41.5 and doc.get("windN") == -5, "snapshot: aircraft, fuel, flow, time, position and wind")
check(sorted((s["n"], s["clsid"], s["count"]) for s in doc.get("stations", [])) == [(1, '{AIM-"9"}', 1), (2, "", 0)], "snapshot: stations with CLSID and count (quotes escaped)")
lua.execute("LoGetPayloadInfo = function() error('not allowed') end; LoGetEngineInfo = function() return nil end; INBOX[1] = 'A|s2'")
lua.globals().run_frames(1)
doc = json.loads([s for s in sent(lua) if s.startswith("A|s2|")][-1].split("|", 2)[2])
check(doc.get("type") == "F-16C_50" and "stations" not in doc and "fuelIntKg" not in doc, "snapshot: withheld values are left out, the rest still arrives")
lua.execute("OLDSELF = SELF; SELF = nil; INBOX[1] = 'A|s3'")
lua.globals().run_frames(1)
check("error" in json.loads([s for s in sent(lua) if s.startswith("A|s3|")][-1].split("|", 2)[2]), "snapshot: no own aircraft is reported as an error")
lua.execute("SELF = OLDSELF")

# ---------------------------------------------------------------- 3b. the REAL DCS-ExportScripts (Stream Deck), F/A-18C
ES = os.path.join(ROOT, ".tools", "ref", "DCS-ExportScripts", "Scripts", "DCS-ExportScript")
if os.path.isdir(ES):
    shutil.rmtree(os.path.join(scripts, "DCS-ExportScript"))
    shutil.copytree(ES, os.path.join(scripts, "DCS-ExportScript"))
    os.makedirs(os.path.join(SG, "Logs"), exist_ok=True)
    lua = new_lua()
    lua.execute("SELF = { Name = 'FA-18C_hornet', UnitName = 'Hornet-1', GroupName = 'Hornet', LatLongAlt = { Lat = 41.6, Long = 41.6, Alt = 3000 }, Heading = 1.2, Pitch = 0, Bank = 0, Type = { level1 = 1, level2 = 1, level3 = 1, level4 = 58 } }")
    ok, err = run_export(lua, TOP_BLOCK + "-- Stream Deck\ndofile(lfs.writedir()..[[Scripts\\DCS-ExportScript\\ExportScript.lua]])\n" + BOTTOM_BLOCK)
    check(ok, "Export.lua with the real DCS-ExportScripts loads without errors" + ("" if ok else ": " + str(err)))
    lua.execute("LuaExportStart()")
    for _ in range(60):  # DCS calls both every frame; ExportScript does its work in LuaExportActivityNextEvent
        lua.globals().run_frames(1)
        lua.execute("if LuaExportActivityNextEvent then LuaExportActivityNextEvent(NOW) end")
    st = status_lines(lua)
    check(len(st) >= 1 and st[0].startswith("I|FA-18C_hornet|"), "DCSNavLink reports the F/A-18C while DCS-ExportScripts runs")
    check((lua.globals().OTHER_SENT[1625] or 0) > 0, "DCS-ExportScripts keeps exporting to the Stream Deck (port 1625)")
    lua.globals().INBOX[1] = "K|h1|1|1|25,3019,1,50,1;25,3020,1,50,1;25,3029,1,50,1;"
    lua.globals().run_frames(40)
    clicks = [lua.globals().CLICKS[i] for i in range(1, len(lua.globals().CLICKS) + 1)]
    check([(k.dev, k.code) for k in clicks if k.val != 0] == [(25, 3019), (25, 3020), (25, 3029)] and "D|h1|done|" in sent(lua),
          "F/A-18C UFC key entry works with DCS-ExportScripts loaded")
    log = [lua.globals().LOG[i] for i in range(1, len(lua.globals().LOG) + 1)]
    check(not any(l.startswith("ERROR") for l in log), "no errors in dcs.log from either tool")
else:
    print("SKIP  real DCS-ExportScripts not found in .tools/ref (git clone https://github.com/s-d-a/DCS-ExportScripts)")

# ---------------------------------------------------------------- 3c. F-14B(U): the CDNU routine against a simulated CDNU
CDNU_SIM = r"""
CDNU = { page = 'MENU', scratch = '', wps = {}, compact = false, top = 1, sub = 1, lastSub = 1, edit = nil,
         pending = nil, airborne = false, emptyBug = false, powered = true, actions = 0 }
local function isCoord(s) return string.match(s, '^%d%d%u%u%u%d%d%d%d%d%d%d%d$') ~= nil end
local function lines()
    local l = {}
    for _, w in ipairs(CDNU.wps) do l[#l + 1] = { wp = w, text = string.format(' %02d', w.num) .. (w.name ~= '' and ('/' .. w.name) or '') } end
    if not (CDNU.emptyBug) then l[#l + 1] = { stop = true, text = ' *End of Flight Plan' } end
    return l
end
local function perPage() return CDNU.compact and 4 or 2 end
local function nextFree() local n = 51 for _, w in ipairs(CDNU.wps) do if w.num >= n then n = w.num + 1 end end return n end
local function insert(coord) local w = { num = nextFree(), name = '', coord = coord, ft = 0 } table.insert(CDNU.wps, w) return w end
function CDNU.render()
    if not CDNU.powered then return '' end
    local title, rows = '', { '', '', '', '' }
    if CDNU.page == 'IDX' then
        title, rows = 'Index 1/1', { 'START          MDL', 'ZEROISE       MARK', 'TIME          HOLD', 'SYS TEST INTERCEPT' }
    elseif CDNU.page == 'DIR' then
        title = 'DIR TO'
        rows = (#CDNU.wps == 0) and { '', 'AUTO', ' *End of Flight Plan', '' } or { '', 'MAN', string.format(' %02d', CDNU.wps[1].num), '' }
    elseif CDNU.page == 'FPLN' then
        title = 'FPLN'
        local l = lines()
        for r = 1, perPage() do if l[CDNU.top + r - 1] then rows[r] = l[CDNU.top + r - 1].text end end
        if not CDNU.compact then rows[4] = '            EXPAND' end
    elseif CDNU.page == 'WPEDIT' then
        local w = CDNU.edit
        title = 'WP EDIT ' .. CDNU.sub .. '/2'
        if CDNU.sub == 1 then rows = { '/' .. w.name .. '  ' .. w.coord, '', string.format('WPT %02d', w.num), '' }
        else rows = { '', '', '', 'ELEV ' .. w.ft } end
    end
    -- shaped like the real DCS 2.9 export (Nov 2026): GUID element names inside a "children are {" block,
    -- the scratchpad as \18[text_   ], on list_indication(27); 28 only holds empty placeholders
    local out, d = {}, string.rep('-', 41)
    local function el(n, v) out[#out + 1] = d; out[#out + 1] = n; out[#out + 1] = v end
    el('baselayer', '')
    out[#out + 1] = d; out[#out + 1] = '{D60EB6AE-30A0-4861-819D-21889F1E89A5}'; out[#out + 1] = ''; out[#out + 1] = 'children are {'
    el('{CBAB4C82-E094-4acb-B5AF-8CA74A1AC08E}', title)
    local guids = { '{4CAB0796-89DF-4dc9-ADD6-1293FDBF7E08}', '{44E07222-3F5E-418a-A75B-5C043A14B99E}',
                    '{F30E68AF-F91B-4154-86D7-3A55E906D5C5}', '{7B3088BF-9E15-4d54-B023-2F30EBE34DD7}' }
    for r = 1, 4 do el(guids[r], rows[r]) end
    el('{93451979-4641-46eb-9E2A-EF334E976B1E}', string.char(18) .. '[' .. CDNU.scratch .. '_' .. string.rep(' ', math.max(0, 18 - #CDNU.scratch)) .. ']')
    out[#out + 1] = '}'
    return table.concat(out, '\n')
end
local keys = {}
for d = 0, 9 do keys[3001 + d] = tostring(d) end
for i = 0, 25 do keys[3011 + i] = string.char(65 + i) end
keys[3049], keys[3051] = '.', '/'
function CDNU.press(code)
    CDNU.actions = CDNU.actions + 1
    if not CDNU.powered then return end
    local c = CDNU
    if keys[code] then c.scratch = ((c.scratch == 'CONFIRM FLT PLN CHG' or c.scratch == 'NAME IN USE') and '' or c.scratch) .. keys[code]; return end
    if code == 3054 then c.scratch = '' return end
    if code == 3055 then c.page = 'IDX' return end
    if code == 3058 then c.page = 'DIR' return end
    if code == 3056 then c.page = 'FPLN' return end
    if c.page == 'FPLN' and code == 3045 then c.top = math.max(1, c.top - perPage()) return end
    if c.page == 'FPLN' and code == 3046 then if c.top + perPage() <= #lines() then c.top = c.top + perPage() end return end
    if c.page == 'WPEDIT' and code == 3048 then c.sub = (c.sub == 1) and 2 or 1; c.lastSub = c.sub return end
    local k = code - 3059
    if k < 1 or k > 4 then return end
    if c.page == 'DIR' and k == 3 and #c.wps == 0 and isCoord(c.scratch) then insert(c.scratch); c.scratch = '' return end
    if c.page == 'FPLN' then
        if not c.compact and k == 4 then c.compact = true; c.top = 1 return end
        local l = lines()[c.top + k - 1]
        if not l then return end
        if l.stop then
            if c.pending and c.scratch == 'CONFIRM FLT PLN CHG' then insert(c.pending); c.pending = nil; c.scratch = '' return end
            if isCoord(c.scratch) then
                if c.airborne then c.pending = c.scratch; c.scratch = 'CONFIRM FLT PLN CHG' else insert(c.scratch); c.scratch = '' end
            end
            return
        end
        c.edit, c.page, c.sub = l.wp, 'WPEDIT', c.lastSub
        return
    end
    if c.page == 'WPEDIT' then
        local w, s = c.edit, c.scratch
        local used = false
        for _, o in ipairs(c.wps) do if o ~= w and o.name ~= '' and '/' .. o.name == s then used = true end end
        CDNU.nameWrites = (CDNU.nameWrites or 0) + ((c.sub == 1 and k == 1 and string.sub(s, 1, 1) == '/') and 1 or 0)
        if c.sub == 1 and k == 1 and string.sub(s, 1, 1) == '/' and used then c.scratch = 'NAME IN USE'
        elseif c.sub == 1 and k == 1 and string.sub(s, 1, 1) == '/' and #s <= 6 then w.name = string.sub(s, 2); c.scratch = ''
        elseif c.sub == 1 and k == 1 and isCoord(s) then w.coord = s; c.scratch = ''
        elseif c.sub == 1 and k == 3 and string.match(s, '^%d%d$') then w.num = tonumber(s); c.scratch = ''
        elseif c.sub == 2 and k == 4 and string.match(s, '^%d+$') then w.ft = tonumber(s); c.scratch = '' end
    end
end
local PLACEHOLDER = table.concat({ string.rep('-', 41), 'baselayer', '', string.rep('-', 41), 'cdnu_symbology_present_primer', '', string.rep('-', 41), 'cdnu_symbology_present', '' }, string.char(10))
-- like the real DCS export the text lags the key presses: it is refreshed only every CDNU.lag frames
CDNU.lag = 4
function list_indication(id)
    if id == 27 then
        if CDNU.cacheFrame == nil or FRAME - CDNU.cacheFrame >= CDNU.lag then CDNU.cache, CDNU.cacheFrame = CDNU.render(), FRAME end
        return CDNU.cache
    end
    if id == 28 then return CDNU.powered and PLACEHOLDER or '' end
    return ''
end
local realGetDevice = GetDevice
function GetDevice(id)
    if id ~= 81 then return realGetDevice(id) end
    return { performClickableAction = function(_, code, val)
        CLICKS[#CLICKS + 1] = { frame = FRAME, dev = 81, code = code, val = val }
        if val == 1 then CDNU.press(code) end
    end }
end
"""


def cdnu_run(setup, payload, frames=60000):
    lua = new_lua()
    run_export(lua, TOP_BLOCK + BOTTOM_BLOCK)
    lua.execute("LuaExportStart()")
    lua.execute(CDNU_SIM)
    lua.execute(setup)
    lua.globals().INBOX[1] = "B|f1|1|1|F14BU\n" + payload
    for _ in range(frames // 200):
        lua.globals().run_frames(200, 0.02)
        if any(s.startswith("D|f1|") for s in sent(lua)): break
    done = [s for s in sent(lua) if s.startswith("D|f1|")]
    wps = {w.num: (w.name, w.coord, w.ft) for w in lua.globals().CDNU.wps.values()}
    clicks = [lua.globals().CLICKS[i] for i in range(1, len(lua.globals().CLICKS) + 1)]
    return lua, (done[0] if done else "(no result)"), wps, clicks


MDL = "for n = 1, 3 do table.insert(CDNU.wps, { num = n, name = 'MDL' .. n, coord = '38TLM0000000' .. n, ft = 0 }) end; CDNU.top = 3"
PAYLOAD = "51,IP,38TLM12345678,1200;52,TGT,38TLM22223333,400;53,,38TLM44445555,0"

lua, done, wps, clicks = cdnu_run(MDL, PAYLOAD)
check(done == "D|f1|done|", "F-14B(U) CDNU: 3 waypoints entered after an existing flight plan (" + done + ")")
check(wps.get(51) == ("IP", "38TLM12345678", 1200) and wps.get(52) == ("TGT", "38TLM22223333", 400) and wps.get(53) == ("", "38TLM44445555", 0),
      "F-14B(U): numbers, names, MGRS positions and elevations are right: " + str({k: v for k, v in wps.items() if k > 50}))
check(len([k for k in wps if k <= 3]) == 3, "F-14B(U): the existing flight plan waypoints 01-03 are untouched")
check(lua.globals().CDNU.compact, "F-14B(U): EXPAND view switched to COMPACT on the way")
frames = [k.frame for k in clicks]
check(len(frames) == len(set(frames)), "F-14B(U): never more than one cockpit action per frame")
check(all(k.dev == 81 for k in clicks), "F-14B(U): only CDNU keys pressed")

lua, done, wps, _ = cdnu_run(MDL + "; table.insert(CDNU.wps, { num = 52, name = 'OLD', coord = '38TLM11111111', ft = 1 }); CDNU.lastSub = 2",
                             "52,NEW,38TLM99998888,700")
check(done == "D|f1|done|" and wps.get(52) == ("NEW", "38TLM99998888", 700) and len([k for k in wps if k == 52]) == 1,
      "F-14B(U): an existing waypoint number is updated in place (edit page remembered 2/2)")

lua, done, wps, _ = cdnu_run(MDL + "; table.insert(CDNU.wps, { num = 52, name = 'TGT', coord = '38TLM11111111', ft = 1 })",
                             "52,TGT,38TLM22223333,400")
check(done == "D|f1|done|" and wps.get(52) == ("TGT", "38TLM22223333", 400) and (lua.globals().CDNU.nameWrites or 0) == 0,
      "F-14B(U) re-entry: a point that already has the name is updated without re-entering it (no NAME IN USE)")

lua, done, wps, _ = cdnu_run(MDL, "53,MDL1,38TLM12345678,1200")
check(done.startswith("D|f1|done|53: name MDL1 is used by another waypoint") and wps.get(53) == ("", "38TLM12345678", 1200)
      and lua.globals().CDNU.scratch == "",
      "F-14B(U): NAME IN USE is cleared, the point goes in unnamed and the user is told (" + done + ")")

lua, done, wps, _ = cdnu_run(MDL + "; CDNU.airborne = true", "51,IP,38TLM12345678,1200")
check(done == "D|f1|done|" and wps.get(51) == ("IP", "38TLM12345678", 1200), "F-14B(U) airborne: CONFIRM FLT PLN CHG answered")

lua, done, wps, _ = cdnu_run("CDNU.emptyBug = true", "51,IP,38TLM12345678,1200;52,TGT,38TLM22223333,400")
check(wps.get(51) == ("IP", "38TLM12345678", 1200) and done.startswith("D|f1|error|could not find waypoint 52"),
      "F-14B(U) empty-plan DCS bug: first point via DIR, then stops cleanly (" + done + ")")

lua, done, wps, _ = cdnu_run(MDL, "51,IP,BADCOORD1,1200")
check(done.startswith("D|f1|error|CDNU rejected the position") and lua.globals().CDNU.scratch == "" and 51 not in wps,
      "F-14B(U): a rejected entry stops the routine and clears the scratchpad (" + done + ")")

lua, done, wps, clicks = cdnu_run("CDNU.powered = false", PAYLOAD)
check(done.startswith("D|f1|error|CDNU text not found on any cockpit display") and len(clicks) <= 4,
      "F-14B(U): unpowered CDNU detected after a few keys, nothing typed blind (" + done + ")")

check("Read cockpit displays" in done, "F-14B(U): the failure message says how to diagnose an empty CDNU display")

# the REAL export from the user's DCS (F-14B(U), RIO seat, CDNU on the Progress page, 2026-11-19):
# text on list_indication(27), placeholders on 28. The routine must find 27 and refuse because it is not IDX.
REAL = json.load(open(os.path.join(ROOT, "tools", "fixtures", "f14bu-cdnu-real-2026-11-19.json"), encoding="utf-8"))
lua = new_lua()
run_export(lua, TOP_BLOCK + BOTTOM_BLOCK)
lua.execute("LuaExportStart()")
lua.globals().REAL27, lua.globals().REAL28 = REAL["27"], REAL["28"]
lua.execute("function list_indication(id) if id == 27 then return REAL27 elseif id == 28 then return REAL28 end return '' end")
lua.globals().INBOX[1] = "B|r1|1|1|F14BU\n" + PAYLOAD
for _ in range(100):
    lua.globals().run_frames(50, 0.02)
    if any(s.startswith("D|r1|") for s in sent(lua)): break
done = next((s for s in sent(lua) if s.startswith("D|r1|")), "(none)")
check(done.startswith("D|r1|error|CDNU IDX page not recognised. Display 27 shows:") and "Progress 1/3" in done,
      "real DCS export: CDNU text found on display 27 (not 28); stops safely on a non-IDX page (" + done[:110] + "…)")

# diagnostics: raw cockpit display dump (Y) for troubleshooting from the tablet
lua = new_lua()
run_export(lua, TOP_BLOCK + BOTTOM_BLOCK)
lua.execute("LuaExportStart()")
lua.execute(CDNU_SIM)
lua.execute("CDNU.page = 'IDX'")
lua.globals().INBOX[1] = "Y|d1"
lua.globals().run_frames(2)
dump = "".join(m.split("|", 4)[4] for m in sent(lua) if m.startswith("Y|d1|"))
check("### list_indication(28)" in dump and "ZEROISE" in dump and "aircraft: F-16C_50" in dump,
      "display dump returns every non-empty cockpit display (CDNU IDX page included)")
check("### list_cockpit_params" in dump and "### GetDevice(81) methods:" in dump, "display dump also lists cockpit parameters and the CDNU device methods")

lua = new_lua()
run_export(lua, TOP_BLOCK + BOTTOM_BLOCK)
lua.execute("LuaExportStart()")
lua.execute(CDNU_SIM)
lua.execute(MDL)
lua.globals().INBOX[1] = "B|f2|1|1|F14BU\n" + PAYLOAD
lua.globals().run_frames(300, 0.02)
busy = [s for s in status_lines(lua) if s.split("|")[4] == "1"]
lua.globals().INBOX[1] = "S"
lua.globals().run_frames(5)
clicks = [lua.globals().CLICKS[i] for i in range(1, len(lua.globals().CLICKS) + 1)]
downs = sum(1 for k in clicks if k.val == 1)
ups = sum(1 for k in clicks if k.val == 0)
check(busy and "D|f2|stopped|" in sent(lua) and downs == ups, "F-14B(U): STOP ends the routine, reports busy meanwhile, leaves no key held")

# ---------------------------------------------------------------- 4. GUI hook
os.makedirs(os.path.join(scripts, "Hooks"), exist_ok=True)
shutil.copy(os.path.join(ROOT, "dcs", "Scripts", "Hooks", "DCSNavLinkHook.lua"), os.path.join(scripts, "Hooks"))
gui = new_lua()
g = gui.globals()


def lua2json(t):
    def conv(v):
        if lupa.lua_type(v) == "table":
            keys = list(v.keys())
            if keys and all(isinstance(k, int) for k in keys) and sorted(keys) == list(range(1, len(keys) + 1)):
                return [conv(v[k]) for k in sorted(keys)]
            return {str(k): conv(v[k]) for k in keys}
        return v
    return json.dumps(conv(t))


g.lua2json_py = lua2json
gui.execute(r"""
net = { lua2json = function(t) return lua2json_py(t) end, get_my_player_id = function() return 1 end }
MISSION = { mission = {
    theatre = 'Caucasus', sortie = 'DictKey_sortie_5', start_time = 28800, date = { Year = 2016, Month = 6, Day = 21 },
    weather = { qnh = 760, wind = { atGround = { speed = 5, dir = 90 } } },
    descriptionText = 'Intel', descriptionBlueTask = 'Strike',
    coalition = {
        blue = { bullseye = { x = 1, y = 2 }, country = { { name = 'USA',
            plane = { group = {
                { name = 'Enfield', route = { points = { { x = 10, y = 20, alt = 100 } } }, units = { { unitId = 12, name = 'Enfield-1', type = 'F-16C_50' } } },
                { name = 'Other', units = { { unitId = 99, name = 'Other-1', type = 'F-16C_50' } } },
            } } } } },
        red = { bullseye = { x = 3, y = 4 }, country = {} },
    } } }
PLAYER = nil
DCS = {
    setUserCallbacks = function(cb) CB = cb end,
    getMissionFilename = function() return [[Missions\Campaigns\Viper\mission1.miz]] end,
    getPlayerUnit = function() return PLAYER end,
    getUnitType = function(id) return 'F-16C_50' end,
    getCurrentMission = function() return MISSION end,
}
""")
gui.execute("dofile(SAVED_GAMES .. [[Scripts\\Hooks\\DCSNavLinkHook.lua]])")
check(g.CB is not None and any("GUI hook loaded" in g.LOG[i] for i in range(1, len(g.LOG) + 1)), "GUI hook loads and registers callbacks")
gui.execute("CB.onSimulationStart()")
check(r"M|||C:\DCS World\Missions\Campaigns\Viper\mission1.miz" in sent(gui), "relative mission path made absolute (spectator, no unit yet)")
gui.execute("PLAYER = 12; CB.onPlayerChangeSlot(1)")
msgs = sent(gui)
check(r"M|12|F-16C_50|C:\DCS World\Missions\Campaigns\Viper\mission1.miz" in msgs, "slot change reported with unit id and type")
chunks = [m for m in msgs if m.startswith("J|")]
by_id = {}
for m in chunks:
    _, cid, i, n, data = m.split("|", 4)
    by_id.setdefault(cid, {})[int(i)] = (int(n), data)
last = list(by_id.values())[-1]
doc = json.loads("".join(last[i][1] for i in sorted(last)))
groups = doc["coalition"]["blue"]["country"][0]["plane"]["group"]
check(len(groups) == 1 and groups[0]["name"] == "Enfield", "mission data from DCS memory contains only the player's own group")
check(doc["weather"]["qnh"] == 760 and doc["coalition"]["red"]["bullseye"]["x"] == 3, "weather and bullseyes included")
big = "x" * 30000
gui.execute("MISSION.mission.descriptionText = '%s'; PLAYER = 12; CB.onPlayerChangeSlot(1)" % big)
parts = [m for m in sent(gui) if m.startswith("J|")][len(chunks):]
check(len(parts) >= 5 and all(len(p) < 8000 for p in parts), "large briefing split into UDP-sized chunks (%d)" % len(parts))
gui.execute("DCS.getCurrentMission = function() error('not available on this server') end; PLAYER = 12; CB.onPlayerChangeSlot(1)")
check(any(m.startswith("X|mission|") for m in sent(gui)), "missing mission API reported as a diagnostic, hook keeps running")

# multiplayer server: no mission file path, but the player is in a slot -> mission data is still sent
gui.execute("DCS.getCurrentMission = function() return MISSION end; DCS.getMissionFilename = function() return '' end; PLAYER = 12; CB.onPlayerChangeSlot(1)")
msgs = sent(gui)
check("M|12|F-16C_50|" in msgs, "empty mission path: slot still reported")
check(any(m.startswith("X|path|") for m in msgs), "empty mission path reported as a diagnostic")
check(len([m for m in msgs if m.startswith("J|")]) > len(chunks), "empty mission path: mission data still sent for the kneeboard")

shutil.rmtree(SG, ignore_errors=True)
print("ALL PASSED" if failures == 0 else f"{failures} FAILED")
sys.exit(1 if failures else 0)
