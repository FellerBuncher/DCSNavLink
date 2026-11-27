--[==[  (level-1 long comment: the text below contains [[...]], which Lua 5.1 / DCS rejects inside --[[ ]])
  DCSNavLink - GameGUI hook (Saved Games\DCS\Scripts\Hooks\DCSNavLinkHook.lua)
  Tells the DCSNavLink PC app which mission and unit you fly and sends the mission data the kneeboard needs
  (briefing, weather, bullseye, your group's route / radios) straight from DCS memory, so it works for
  single-player, campaigns, instant action and multiplayer clients alike. The .miz file is then only needed
  for kneeboard images embedded in the mission.

  Cost: event callbacks plus one clock comparison per frame. Mission data is encoded once per flight/slot
  (and repeated every 60 s so a PC app started mid-flight catches up).

  DCS -> PC (udp 127.0.0.1:42112):
    M|<unitId>|<unitType>|<absoluteMissionPath>          flight start / slot change (every 15 s); M||| = no flight
    J|<id>|<i>|<n>|<json chunk>                         mission subset as JSON, split in chunks
    X|<what>|<message>                                  diagnostics (missing API, errors)
]==]

local ok, err = pcall(function()
    package.path  = package.path .. ";.\\LuaSocket\\?.lua"
    package.cpath = package.cpath .. ";.\\LuaSocket\\?.dll"
    local socket = require("socket")
    local udp = socket.udp()
    udp:settimeout(0)

    local inSim = false
    local nextM, nextJ = 0, 0
    local lastKey = ""

    local function send(msg)
        pcall(function() udp:sendto(msg, "127.0.0.1", 42112) end)
    end

    local function diag(what, message)
        send("X|" .. what .. "|" .. string.gsub(tostring(message), "[|\r\n]", " "))
        log.write("DCSNAVLINK", log.WARNING, "hook " .. what .. ": " .. tostring(message))
    end

    -- DCS reports built-in / campaign / instant-action missions relative to the DCS install folder
    local function absolute(path)
        if path == nil or path == "" then return "" end
        if string.match(path, "^%a:[\\/]") or string.match(path, "^[\\/][\\/]") then return path end
        local base = lfs.currentdir() or ""
        if base ~= "" and not string.match(base, "[\\/]$") then base = base .. "\\" end
        return base .. string.gsub(path, "^%.[\\/]", "")
    end

    local function slot()
        local unitId, unitType, path = "", "", ""
        pcall(function() path = absolute(DCS.getMissionFilename() or "") end)
        pcall(function()
            local u = DCS.getPlayerUnit()
            if u ~= nil then unitId = tostring(u) end
        end)
        if unitId ~= "" then pcall(function() unitType = DCS.getUnitType(unitId) or "" end) end
        return unitId, tostring(unitType), path
    end

    -- the parts of the mission the kneeboard uses; only the player's own group (keeps it small on big servers)
    local function missionSubset(unitId)
        local cm = DCS.getCurrentMission()
        if type(cm) ~= "table" then error("DCS.getCurrentMission() returned nothing") end
        local m = (type(cm.mission) == "table") and cm.mission or cm
        local out = {
            theatre = m.theatre, sortie = m.sortie, start_time = m.start_time, date = m.date, weather = m.weather,
            descriptionText = m.descriptionText, descriptionBlueTask = m.descriptionBlueTask,
            descriptionRedTask = m.descriptionRedTask, descriptionNeutralsTask = m.descriptionNeutralsTask,
            coalition = {},
        }
        local wanted = tonumber(unitId)
        for side, c in pairs(m.coalition or {}) do
            local cs = { bullseye = c.bullseye, country = {} }
            for _, country in pairs(c.country or {}) do
                for _, cat in ipairs({ "plane", "helicopter" }) do
                    local groups = country[cat] and country[cat].group
                    for _, g in pairs(groups or {}) do
                        for _, u in pairs(g.units or {}) do
                            if wanted ~= nil and tonumber(u.unitId) == wanted then
                                local entry = { name = country.name }
                                entry[cat] = { group = { g } }
                                cs.country = { entry }
                            end
                        end
                    end
                end
            end
            out.coalition[side] = cs
        end
        -- some DCS versions keep localised strings in a separate dictionary
        if type(cm.dictionary) == "table" then out.dictionary = cm.dictionary end
        return out
    end

    local function sendMissionData(unitId)
        local okData, data = pcall(missionSubset, unitId)
        if not okData then diag("mission", data); return end
        local okJson, json = pcall(function() return net.lua2json(data) end)
        if not okJson or type(json) ~= "string" then diag("json", json); return end
        local id = tostring(math.floor(os.clock() * 1000))
        local size = 7000
        local n = math.ceil(#json / size)
        for i = 1, n do
            send("J|" .. id .. "|" .. i .. "|" .. n .. "|" .. string.sub(json, (i - 1) * size + 1, i * size))
        end
    end

    -- Best effort: if a tool in Export.lua replaced the export callbacks and a later line crashed (so Export.lua's
    -- last line never ran), re-attach the export hook from here. DCS 2.9.18+ may block net.dostring_in into
    -- 'export' depending on its security settings; then this silently does nothing.
    local function ensureExport()
        pcall(function()
            if net and net.dostring_in then
                net.dostring_in("export", "if DCSNavLink_ensure then DCSNavLink_ensure() end return 'ok'")
            end
        end)
    end

    local function report(force)
        ensureExport()
        local unitId, unitType, path = slot()
        send(string.format("M|%s|%s|%s", unitId, unitType, path))
        local key = unitId .. "|" .. path
        local now = os.clock()
        if force or key ~= lastKey or now >= nextJ then
            lastKey = key
            nextJ = now + 60
            -- On multiplayer servers DCS.getMissionFilename() can be empty although the mission is loaded:
            -- the mission data comes from DCS memory, so send it whenever we are in a slot.
            if path == "" and unitId ~= "" then
                diag("path", "DCS.getMissionFilename() is empty; sending mission data without a file path")
            end
            if path ~= "" or unitId ~= "" then sendMissionData(unitId) end
        end
    end

    local cb = {}
    function cb.onSimulationStart()
        inSim = true
        report(true)
        nextM = os.clock() + 5 -- slot may only be known a moment later in multiplayer
    end
    function cb.onPlayerChangeSlot(id)
        if net and net.get_my_player_id and id == net.get_my_player_id() then report(true) end
    end
    function cb.onSimulationStop()
        inSim = false
        lastKey = ""
        send("M|||")
    end
    function cb.onSimulationFrame()
        if inSim and os.clock() >= nextM then
            nextM = os.clock() + 15
            report(false)
        end
    end
    DCS.setUserCallbacks(cb)
end)

if not ok then log.write("DCSNAVLINK", log.ERROR, "hook: " .. tostring(err)) else log.write("DCSNAVLINK", log.INFO, "GUI hook loaded") end
