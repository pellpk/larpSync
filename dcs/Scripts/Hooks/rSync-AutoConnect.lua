-- rSync auto-connect, for DCS SERVERS only (based on SRS's DCS-SRS-AutoConnectGameGUI.lua).
-- Copy to the DCS server's Saved Games\DCS\Scripts\Hooks\ and fill in the Arma server below.
-- When a player joins or changes slot, the server sends them a private chat message with the Arma server's
-- rSync address (and key), and their rSync app connects to it by itself.

local ARMA_HOST = "127.0.0.1"   -- the Arma server's public IP address or domain
local ARMA_PORT = "50150"       -- rSync port on the Arma server
local ARMA_KEY = ""             -- the rSync key; sent only to each joining player, in a private message

-- don't edit below here
local rSyncAuto = {}
local HOST_PLAYER_ID = 1

local function send(id)
  local msg = "rSync Running @ " .. ARMA_HOST .. ":" .. ARMA_PORT
  if ARMA_KEY ~= "" then msg = msg .. " " .. ARMA_KEY end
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
