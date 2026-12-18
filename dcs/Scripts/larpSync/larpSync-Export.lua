-- runs a second copy of SRS's export script on our own ports, so you can use SRS and larpSync together
-- SRS is by Ciribob and contributors (GPL-3.0) https://github.com/ciribob/DCS-SimpleRadioStandalone
-- to install it, put this line in Saved Games\DCS\Scripts\Export.lua (under the SRS one if you have it)
--   pcall(function() local lfs=require('lfs');dofile(lfs.writedir()..[[Scripts\larpSync\larpSync-Export.lua]]); end,nil)

local lfs = require('lfs')

local function info(msg) log.write('larpSync-export', log.INFO, msg) end
local function err(msg) log.write('larpSync-export', log.ERROR, msg) end

local installed = lfs.writedir() .. [[Mods\Services\DCS-SRS\Scripts\]]
local bundled = lfs.writedir() .. [[Scripts\larpSync\srs\]]
local base = lfs.attributes(installed .. "DCS-SimpleRadioStandalone.lua") and installed or bundled

local f = io.open(base .. "DCS-SimpleRadioStandalone.lua", "r")
if not f then
  err("SRS export script not found in " .. installed .. " or " .. bundled)
  return
end
local src = f:read("*a")
f:close()

-- normal find and replace, lua patterns break on paths
local function replace(text, old, new)
  local i, j = text:find(old, 1, true)
  if not i then return text, false end
  return text:sub(1, i - 1) .. new .. text:sub(j + 1), true
end

local ok = true
local function swap(old, new)
  local done
  src, done = replace(src, old, new)
  if not done then ok = false err("could not find '" .. old .. "' in SRS's export script") end
end

-- srs uses 9084 to 9087, we use 9184 to 9187
swap("SR.SEAT_INFO_PORT = 9087", "SR.SEAT_INFO_PORT = 9187")
swap("SR.LOS_RECEIVE_PORT = 9086", "SR.LOS_RECEIVE_PORT = 9186")
swap("SR.LOS_SEND_TO_PORT = 9085", "SR.LOS_SEND_TO_PORT = 9185")
swap("SR.RADIO_SEND_TO_PORT = 9084", "SR.RADIO_SEND_TO_PORT = 9184")
for _ = 1, 4 do src = replace(src, "'SRS-export'", "'larpSync-export'") end
if base == bundled then
  swap([=[lfs.writedir() .. [[Mods\Services\DCS-SRS\Scripts\DCS-SRS-Modules]]]=],
       [=[lfs.writedir() .. [[Scripts\larpSync\srs\DCS-SRS-Modules]]]=])
end

-- add flares and chaff, srs doesnt send those
if not src:find("larpsyncCm", 1, true) then
  local done
  src, done = replace(src, "_update.unitId = LoGetPlayerPlaneId()", [=[_update.unitId = LoGetPlayerPlaneId()
        pcall(function()
            local cm = LoGetSnares()
            if cm then _update.larpsyncCm = { flare = cm.flare or -1, chaff = cm.chaff or -1 } end
        end)]=])
  if not done then err("no flares/chaff: SRS's export script changed. Radios still work") end
end

if not ok then
  err("not starting: SRS's export script changed in a way larpSync doesn't understand (ports would clash with SRS)")
  return
end

local chunk, loadErr = loadstring(src, "larpSync-SRS-export")
if not chunk then
  err("SRS export script did not load: " .. tostring(loadErr))
  return
end
chunk()
info("larpSync cockpit radio export running (from " .. base .. ")")
