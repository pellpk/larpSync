-- rSync auto-connect, for DCS SERVERS only (based on SRS's DCS-SRS-AutoConnectGameGUI.lua).
-- Copy to the DCS server's Saved Games\DCS\Scripts\Hooks\ and fill in the Arma server below.
-- When a player joins or changes slot, the server sends them a private chat message with the Arma server's
-- rSync address (and key), and their rSync app connects to it by itself.

-- If rSync Server runs on this DCS server, leave these: it writes Saved Games\DCS\Config\rSync-server.lua with
-- its own settings, and that file wins.
local ARMA_HOST = "127.0.0.1"   -- the Arma server's public IP address or domain
local ARMA_PORT = "50150"       -- rSync port on the Arma server
local ARMA_KEY = ""             -- the rSync key; sent only to each joining player, in a private message

-- don't edit below here
local rSyncAuto = {}
local HOST_PLAYER_ID = 1

-- rSync Server's settings, read every time so a change there needs no DCS restart
local function target()
  local host, port, key = ARMA_HOST, ARMA_PORT, ARMA_KEY
  pcall(function()
    local f = loadfile(lfs.writedir() .. [[Config\rSync-server.lua]])
    if f then
      local t = f()
      if type(t) == "table" and t.host and t.host ~= "" then
        host, port, key = t.host, tostring(t.port or port), t.key or ""
      end
    end
  end)
  return host, port, key
end

local function send(id)
  local host, port, key = target()
  local msg = "rSync Running @ " .. host .. ":" .. port
  if key ~= "" then msg = msg .. " " .. key end
  net.send_chat_to(msg, id)
end

function rSyncAuto.onPlayerConnect(id)
  if DCS.isServer() and id ~= HOST_PLAYER_ID then send(id) end
end

function rSyncAuto.onPlayerChangeSlot(id)
  if DCS.isServer() and id ~= HOST_PLAYER_ID then send(id) end
end

DCS.setUserCallbacks(rSyncAuto)
net.log("rSync auto-connect loaded")
