-- ONLY FOR DCS SERVERS, tells players' apps what arma server to connect to (based on SRS's auto connect)
-- put this in Saved Games\DCS\Scripts\Hooks\ and fill in your arma server below

-- if you're using larpSync Server you can skip this, it fills it in for you
local ARMA_HOST = "127.0.0.1" -- your arma server's public ip or domain
local ARMA_PORT = "50150"
local ARMA_KEY = "" -- everyone who joins gets sent this

-- dont edit below here
local larpSyncAuto = {}
local HOST_PLAYER_ID = 1

-- grab the settings from larpSync Server, read every time so you dont need to restart dcs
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
