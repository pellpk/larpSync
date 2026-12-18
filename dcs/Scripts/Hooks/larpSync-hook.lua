-- larpSync hook: tells the larpSync app who and where you are in DCS, in singleplayer and multiplayer.
-- Install: copy to Saved Games\DCS\Scripts\Hooks\ (next to DCS-SRS-hook.lua).
--
-- Every 2 seconds in a mission it writes Saved Games\DCS\larpSync\status.json:
--   { "name": "Viper 1-1", "multiplayer": true, "server": false, "unitId": "2744", "seat": 1, "side": 2,
--     "mission": "Bekaa CAS", "armaAddress": "1.2.3.4:50150", "armaKey": "...", "time": 1734070000 }
-- armaAddress/armaKey come from the DCS server's larpSync-AutoConnect hook, if it has one.
-- It also sends your seat to the larpSync cockpit radio export (like SRS's hook does for SRS).
--
-- On a DCS server it also gives each mission Arma's time of day, date and clouds (DCS can't change those during a
-- mission): when a mission loads, status.json asks for it ("loadId", "wantPatch"); the larpSync app makes a copy of the
-- mission with Arma's time and weather and writes "<loadId>|<path>" to larpSync\load.txt; this hook then loads that
-- copy. Only in the first 2 minutes after a load, so a mission that's already being played is never restarted.

package.path = package.path .. ";.\\LuaSocket\\?.lua;"
package.cpath = package.cpath .. ";.\\LuaSocket\\?.dll;"
local socket = require("socket")
local lfs = require("lfs")

local larpSync = {}
local dir = lfs.writedir() .. [[larpSync\]]
local file = dir .. "status.json"
local nextWrite = 0
local armaAddress, armaKey = "", ""
local loadId, wantPatch, skipNext, loadedAt = 0, false, false, 0
local udp = socket.udp()
udp:settimeout(0)

-- the DCS server's larpSync-AutoConnect hook sends this privately to each player
local SERVER_ID = 1
local AUTOCONNECT = "^larpSync Running @ ([%w%.%-_:]+)%s*(%S*)"

local function esc(s)
  s = tostring(s or "")
  return (s:gsub('[%c"\\]', function(c) return string.format("\\u%04x", c:byte()) end))
end

local function me()
  local id = net.get_my_player_id()
  local name = net.get_player_info(id, "name") or ""
  local slot = tostring(net.get_player_info(id, "slot") or "")
  local side = tonumber(net.get_player_info(id, "side")) or 0
  -- slot is the DCS unit id, plus "_2", "_3"... for back seats (same as SRS reads it)
  local unitId, seat = slot, 0
  local u = slot:find("_", 1, true)
  if u then
    unitId = slot:sub(1, u - 1)
    seat = math.max((tonumber(slot:sub(u + 1)) or 1) - 1, 0)
  end
  return name, slot, unitId, seat, side
end

local function write(inMission)
  local name, slot, unitId, seat, side = "", "", "", 0, 0
  if inMission then name, slot, unitId, seat, side = me() end
  local mission, missionFile = "", ""
  pcall(function() mission = DCS.getMissionName() or "" end)
  pcall(function() missionFile = DCS.getMissionFilename() or "" end)
  local json = string.format(
    '{"name":"%s","multiplayer":%s,"server":%s,"unitId":"%s","seat":%d,"side":%d,"mission":"%s",' ..
    '"armaAddress":"%s","armaKey":"%s","time":%d,"missionFile":"%s","loadId":%d,"wantPatch":%s}',
    esc(name), tostring(DCS.isMultiplayer() == true), tostring(DCS.isServer() == true), esc(unitId), seat, side,
    esc(mission), esc(armaAddress), esc(armaKey), os.time(), esc(missionFile), loadId, tostring(wantPatch))
  lfs.mkdir(dir)
  local f = io.open(file .. ".tmp", "w")
  if f then
    f:write(json)
    f:close()
    os.remove(file)
    os.rename(file .. ".tmp", file)
  end
  -- seat info for the larpSync cockpit radio export (SRS's hook sends the same to SRS on 9087)
  if inMission then
    udp:sendto(string.format('{"name":"%s","side":%d,"seat":%d,"slot":"%s"}\n', esc(name), side, seat, esc(slot)),
      "127.0.0.1", 9187)
  end
end

-- the larpSync app made a copy of this mission with Arma's time and weather: load it
local function checkLoad()
  if not wantPatch then return end
  if DCS.getRealTime() - loadedAt > 120 then wantPatch = false return end
  local f = io.open(dir .. "load.txt", "r")
  if not f then return end
  local line = f:read("*l") or ""
  f:close()
  local id, path = line:match("^(%d+)|(.+)$")
  if tonumber(id) ~= loadId or not path then return end
  os.remove(dir .. "load.txt")
  wantPatch, skipNext = false, true
  net.log("larpSync hook: loading " .. path .. " (Arma's time and weather)")
  net.load_mission(path)
end

local function safe(inMission)
  local ok, err = pcall(write, inMission)
  if not ok then net.log("larpSync hook: " .. tostring(err)) end
end

function larpSync.onMissionLoadEnd()
  loadedAt = DCS.getRealTime()
  if skipNext then skipNext = false wantPatch = false return end
  loadId = loadId + 1                  -- in singleplayer too: the app offers the time and weather once per load
  wantPatch = DCS.isServer() == true and DCS.isMultiplayer() == true
end
function larpSync.onSimulationStart() nextWrite = 0 safe(true) end
function larpSync.onSimulationStop()
  armaAddress, armaKey = "", ""
  safe(false)
end
function larpSync.onPlayerChangeSlot(id)
  if id == net.get_my_player_id() then safe(true) end
end
function larpSync.onChatMessage(message, from)
  if from ~= SERVER_ID then return end      -- thanks srs for the code
  local address, key = tostring(message or ""):match(AUTOCONNECT)
  if address then
    armaAddress, armaKey = address, key or ""
    safe(true)
  end
end
function larpSync.onSimulationFrame()
  local now = DCS.getRealTime()
  if now >= nextWrite then
    nextWrite = now + 2
    safe(true)
    local ok, err = pcall(checkLoad)
    if not ok then net.log("larpSync hook: " .. tostring(err)) end
  end
end

DCS.setUserCallbacks(larpSync)
net.log("larpSync hook loaded")
