-- larpSync auto-connect, for DCS SERVERS only (based on SRS's DCS-SRS-AutoConnectGameGUI.lua).
-- Copy to the DCS server's Saved Games\DCS\Scripts\Hooks\ and fill in the Arma server below.
-- When a player joins or changes slot, the server sends them a private chat message with the Arma server's
-- larpSync address (and key), and their larpSync app connects to it by itself.

-- If larpSync Server runs on this DCS server, leave these: it writes Saved Games\DCS\Config\larpSync-server.lua with
-- its own settings, and that file wins.
local ARMA_HOST = "127.0.0.1"   -- the Arma server's public IP address or domain
local ARMA_PORT = "50150"       -- larpSync port on the Arma server
local ARMA_KEY = ""             -- the larpSync key; sent only to each joining player, in a private message

-- don't edit below here
local larpSyncAuto = {}
local HOST_PLAYER_ID = 1

-- larpSync Server's settings, read every time so a change there needs no DCS restart
local function target()
  local host, port, key = ARMA_HOST, ARMA_PORT, ARMA_KEY
  pcall(function()
    local f = loadfile(lfs.writedir() .. [[Config\larpSync-server.lua]])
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
  local msg = "larpSync Running @ " .. host .. ":" .. port
  if key ~= "" then msg = msg .. " " .. key end
  net.send_chat_to(msg, id)
end

function larpSyncAuto.onPlayerConnect(id)
  if DCS.isServer() and id ~= HOST_PLAYER_ID then send(id) end
end

function larpSyncAuto.onPlayerChangeSlot(id)
  if DCS.isServer() and id ~= HOST_PLAYER_ID then send(id) end
end

DCS.setUserCallbacks(larpSyncAuto)
net.log("larpSync auto-connect loaded")
