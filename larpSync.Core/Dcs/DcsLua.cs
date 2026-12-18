using System.Globalization;
using System.Text;

namespace larpSync.Core.Dcs;

// lua that runs inside the dcs mission
public static class DcsLua
{
    public const string Init = """
larpSync = larpSync or {}
local A = larpSync
A.kinds = A.kinds or {}
A.live = A.live or {}
A.ctry = A.ctry or {}
A.byId = A.byId or {}
A.weapons = A.weapons or {}
A.guns = A.guns or {}
A.dead = A.dead or {}
A.spotList = A.spotList or {}
A.wn = A.wn or 0
A.rest = A.rest or {}
A.lt = A.lt or {}
A.strobeList = A.strobeList or {}
A.strobeOn = A.strobeOn or {}

local function kindOf(u, cat)
  if cat == 0 then return "plane" end
  if cat == 1 then return "heli" end
  if cat == 3 then return "boat" end
  local t = u:getTypeName()
  local k = A.kinds[t]
  if k then return k end
  local d = u:getDesc() or {}
  local a = d.attributes or {}
  if a["Infantry"] then k = "man"
  elseif a["Tanks"] then k = "tank"
  elseif a["IFV"] or a["APC"] or a["Armored vehicles"] then k = "apc"
  else k = "car" end
  A.kinds[t] = k
  return k
end

-- 1 is navigation, 2 is landing, 3 is both (held for 2 seconds so blinking lights count)
local function lights(u)
  local now, id = timer.getTime(), tostring(u:getID())
  local l = A.lt[id]
  if not l then l = { at = -1, nav = -9, land = -9 } A.lt[id] = l end
  if now - l.at >= 0.1 then
    l.at = now
    pcall(function()
      for i = 190, 199 do if (u:getDrawArgumentValue(i) or 0) > 0.1 then l.nav = now break end end
      for i = 208, 211 do if (u:getDrawArgumentValue(i) or 0) > 0.1 then l.land = now break end end
    end)
  end
  return (now - l.nav < 2 and 1 or 0) + (now - l.land < 2 and 2 or 0)
end

-- aircraft use the first box, everything else uses the second
function A.snap(ax0, ax1, az0, az1, gx0, gx1, gz0, gz1, ground)
  local out = {}
  for side = 0, 2 do
    for cat = 0, 3 do
      if cat < 2 or ground then
        for _, g in ipairs(coalition.getGroups(side, cat) or {}) do
          for _, u in ipairs(g:getUnits() or {}) do
            -- skip our own stuff
            if u:isExist() and u:isActive() and string.sub(u:getName() or "", 1, 9) ~= "larpSync_" then
              local p = u:getPosition()
              local x, z = p.p.x, p.p.z
              local inside
              if cat < 2 then inside = x > ax0 and x < ax1 and z > az0 and z < az1
              else inside = x > gx0 and x < gx1 and z > gz0 and z < gz1 end
              if inside then
                local lat, lon = coord.LOtoLL(p.p)
                local v = u:getVelocity()
                local agl = p.p.y - land.getHeight({x = x, y = z})
                local alt = p.p.y
                if cat < 2 then
                  -- dcs measures from the middle of the jet but arma does it from the wheels, so take the height off
                  local t = u:getTypeName()
                  pcall(function() if not u:inAir() and agl > 0 and agl < 5 then A.rest[t] = agl end end)
                  local rest = A.rest[t] or 0
                  agl, alt = math.max(0, agl - rest), alt - rest
                end
                local life = 1
                pcall(function() life = math.max(0, u:getLife()) / math.max(1, u:getLife0()) end)
                local gear = -1
                if cat == 0 then pcall(function() gear = u:getDrawArgumentValue(0) end) end -- 1 down, 0 up
                local ab = 0 -- 0 to 1
                if cat == 0 then pcall(function() ab = math.max(u:getDrawArgumentValue(28) or 0, u:getDrawArgumentValue(29) or 0) end) end
                local lt = 0
                if cat < 2 then lt = lights(u) end
                A.byId[tostring(u:getID())] = u
                out[#out + 1] = { tostring(u:getID()), u:getTypeName(), side, kindOf(u, cat), lat, lon, alt, agl,
                  p.x.x, p.x.y, p.x.z, p.y.x, p.y.y, p.y.z, v.x, v.y, v.z, u:getPlayerName() or u:getName() or "", life, gear, ab, lt }
              end
            end
          end
        end
      end
    end
  end
  return out
end

local preferred = { [2] = { "CJTF_BLUE", "USA" }, [1] = { "CJTF_RED", "RUSSIA" }, [0] = { "UN_PEACEKEEPERS" } }
local function countryFor(coal)
  if A.ctry[coal] ~= nil then return A.ctry[coal] end
  local pick = false
  for _, n in ipairs(preferred[coal] or {}) do
    local id = country.id[n]
    if id and coalition.getCountryCoalition(id) == coal then pick = id break end
  end
  if not pick then
    for _, id in pairs(country.id) do
      if coalition.getCountryCoalition(id) == coal then pick = id break end
    end
  end
  A.ctry[coal] = pick
  return pick
end

-- smoke if its damaged, fire if its really damaged
function A.damage(name, cur, dmg, tol)
  tol = tol or 5
  local want = 0
  if dmg >= 0.75 then want = 2 elseif dmg >= 0.4 then want = 1 end
  if (cur.smoke or 0) == want and (want == 0 or (math.abs(cur.sx - cur.x) < tol and math.abs(cur.sz - cur.z) < tol)) then return end
  if cur.smoke and cur.smoke > 0 then pcall(trigger.action.effectSmokeStop, name .. "_smoke") end
  cur.smoke = want
  if want > 0 then
    cur.sx, cur.sz = cur.x, cur.z
    local p = { x = cur.x, y = land.getHeight({ x = cur.x, y = cur.z }) + 1, z = cur.z }
    -- 5 is small smoke, 1 is smoke and fire
    pcall(trigger.action.effectSmokeBig, p, want == 2 and 1 or 5, 0.5, name .. "_smoke")
  end
end

function A.remove(name, cur)
  A.dropSpotsOn(name)
  if cur and cur.smoke and cur.smoke > 0 then pcall(trigger.action.effectSmokeStop, name .. "_smoke") end
  local gone = A.unplace(name, cur)
  if not gone then env.info("larpSync: couldn't find " .. name .. " to remove it") end
  A.live[name] = nil
end

function A.unplace(name, cur)
  A.dropStrobesOn(name)
  local gone = false
  for _, o in ipairs({ cur and cur.obj, StaticObject.getByName(name) }) do
    if o then pcall(function() if o:isExist() then o:destroy() end gone = true end) end
  end
  return gone
end

-- tell arma its unit died
A.ak = A.ak or {}
function A.markKilled(name, cur)
  cur.killed = timer.getTime()
  if string.match(name, "^larpSync_%d+$") then A.ak[#A.ak + 1] = string.sub(name, 10) end
end

-- take the lasers off so we can put them on the new one
function A.takeSpots(name)
  local out = {}
  for key, cur in pairs(A.spotList) do
    if cur.host == name then
      out[#out + 1] = { key = key, kind = cur.kind, code = cur.code, pt = cur.pt, sh = cur.sh, from = cur.from, t0 = cur.t0, dt = cur.dt, last = cur.last }
      A.dropSpot(key)
    end
  end
  return out
end

function A.putSpots(list, name, o)
  if not o then return end
  for _, s in ipairs(list) do
    if s.pt then
      local spot
      pcall(function()
        if s.kind == 0 then spot = Spot.createLaser(o, { x = 0, y = 2, z = 0 }, s.sh, s.code)
        else spot = Spot.createInfraRed(o, { x = 0, y = 2, z = 0 }, s.sh) end
      end)
      if spot then
        A.spotList[s.key] = { spot = spot, kind = s.kind, code = s.code, host = name, pt = s.pt, sh = s.sh, from = s.from,
          t0 = s.t0, dt = s.dt, last = s.last }
      end
    end
  end
end

-- dcs cant move statics, so delete it and place it a bit further on. cursed but it works
local function alive(cur)
  local ok, yes = pcall(function() return cur.obj:isExist() and cur.obj:getLife() > 0 end)
  return ok and yes == true
end

local function turn(from, to)
  local d = (to - from) % (2 * math.pi)
  if d > math.pi then d = d - 2 * math.pi end
  return d
end

function A.glide()
  local now, n = timer.getTime(), 0
  for name, cur in pairs(A.live) do
    if cur.glide and not cur.dead and not cur.killed then
      local dt = math.min(now - cur.gt, 0.25)
      cur.gt = now
      -- havent heard anything in a while, so stop
      local age = now - cur.tt + 0.1
      local vx, vz = cur.vx, cur.vz
      if age > 0.6 then age = 0.6 vx, vz = 0, 0 end
      local tx, tz = cur.tx + cur.vx * age, cur.tz + cur.vz * age
      local x, z = cur.x + vx * dt, cur.z + vz * dt
      local k = math.min(dt * 8, 1)
      x, z = x + (tx - x) * k, z + (tz - z) * k
      local ex, ez = tx - x, tz - z
      local gap = ex * ex + ez * ez
      local dh = turn(cur.h, cur.th)
      if gap > 2500 or (vx == 0 and vz == 0 and gap < 0.02) then x, z = tx, tz end
      local h = math.abs(dh) < 0.01 and cur.th or cur.h + dh * k
      if math.abs(x - cur.x) > 0.01 or math.abs(z - cur.z) > 0.01 or math.abs(turn(cur.h, h)) > 0.002 then
        n = n + 1
        if not alive(cur) then
          A.markKilled(name, cur)
        else
          local spots = A.takeSpots(name)
          A.unplace(name, cur)
          local obj
          pcall(function() obj = coalition.addStaticObject(cur.c, { name = name, type = cur.t, x = x, y = z, heading = h, dead = false }) end)
          cur.obj, cur.x, cur.z, cur.h = obj, x, z, h
          A.putSpots(spots, name, obj)
        end
      end
    end
  end
  -- max 600 or so a second
  return math.max(1 / 30, n / 600)
end
if not A.glideOn then
  A.glideOn = true
  timer.scheduleFunction(function(_, t)
    local ok, wait = pcall(A.glide)
    return t + (ok and wait or 0.1)
  end, nil, timer.getTime() + 0.1)
end

function A.statics(list)
  local seen, placed, shown = {}, 0, 0
  for _, s in ipairs(list) do
    local name, typ, coal, x, z, h, dead, dmg = s[1], s[2], s[3], s[4], s[5], s[6], s[7] == true, s[8] or 0
    local vx, vz = s[10] or 0, s[11] or 0
    local glide = s[9] == true and not dead
    seen[name] = true
    local old = A.live[name]
    -- sometimes dcs just doesnt tell us something died
    if old and not old.dead and not old.killed and old.obj then
      local ok, alive = pcall(function()
        return old.obj:isExist() and old.obj:getLife() > 0
      end)
      if ok and not alive then A.markKilled(name, old) end
    end
    -- still alive in arma? put it back
    local revive = old and old.killed and not dead and timer.getTime() - old.killed > 4
    local changed
    if glide then
      changed = not old or revive or not old.glide or old.t ~= typ or old.dead or old.coal ~= coal -- A.glide moves it
    else
      changed = not old or revive or old.glide or old.t ~= typ or old.dead ~= dead or math.abs(old.x - x) > 1
        or math.abs(old.z - z) > 1 or math.abs(old.h - h) > 0.05
    end
    if (old and old.killed and not revive and not dead) then changed = false end
    if changed then
      local c = countryFor(coal)
      if c then
        local spots = A.takeSpots(name)
        -- clear the wreck or they pile up
        if old then A.unplace(name, old) end
        local obj
        pcall(function() obj = coalition.addStaticObject(c, { name = name, type = typ, x = x, y = z, heading = h, dead = dead }) end)
        A.live[name] = { t = typ, x = x, z = z, h = h, dead = dead, obj = obj, glide = glide, coal = coal, c = c, gt = timer.getTime(),
          smoke = old and old.smoke, sx = old and old.sx, sz = old and old.sz }
        A.putSpots(spots, name, obj)
        placed = placed + 1
      end
    end
    local cur = A.live[name]
    if cur then
      if cur.glide and (x ~= cur.tx or z ~= cur.tz or vx ~= cur.vx or vz ~= cur.vz or not cur.tt) then
        cur.tx, cur.tz, cur.vx, cur.vz, cur.tt = x, z, vx, vz, timer.getTime()
      end
      cur.th = h
      shown = shown + 1
      A.damage(name, cur, dead and 0 or dmg, cur.glide and 40 or 5)
    end
  end
  for name, cur in pairs(A.live) do
    if not seen[name] then A.remove(name, cur) end
  end
  return { placed, shown }
end

-- dcs weapons to arma

local function isAir(o)
  local ok, d = pcall(function() return o:getDesc() end)
  return ok and d and (d.category == Unit.Category.AIRPLANE or d.category == Unit.Category.HELICOPTER)
end

local function isUnit(o)
  local ok, c = pcall(function() return Object.getCategory(o) end)
  return ok and c == Object.Category.UNIT
end

function A.onEvent(e)
  local ev = world.event
  if e.id == ev.S_EVENT_SHOT and e.weapon then
    local w = e.weapon
    local d = w:getDesc() or {}
    if d.category == Weapon.Category.SHELL then return end
    local mass = 0
    if d.warhead then mass = d.warhead.explosiveMass or d.warhead.mass or 0 end
    A.wn = A.wn + 1
    A.weapons[A.wn] = { w = w, t = w:getTypeName(), cat = d.category or 0, mass = mass, born = timer.getTime() }
  elseif e.id == ev.S_EVENT_SHOOTING_START and e.initiator and isAir(e.initiator) then
    A.guns[tostring(e.initiator:getID())] = e.weapon_name or ""
  elseif e.id == ev.S_EVENT_SHOOTING_END and e.initiator then
    A.guns[tostring(e.initiator:getID())] = nil
  elseif e.id == ev.S_EVENT_HIT and e.weapon and e.target then
    -- remember what arma unit it hit
    local ok, name = pcall(function() return e.target:getName() end)
    local isArma = ok and type(name) == "string" and name:sub(1, 9) == "larpSync_"
    local dcsId = ""
    if not isArma then pcall(function() if isUnit(e.target) then dcsId = tostring(e.target:getID()) end end) end
    local function mark(r)
      if r.w == e.weapon or (r.w.id_ and r.w.id_ == e.weapon.id_) then
        if isArma then r.hit = name:sub(10) else r.hitDcs = dcsId end
        return true
      end
    end
    local found = false
    for _, r in pairs(A.weapons) do if mark(r) then found = true break end end
    if not found then for _, r in ipairs(A.imps) do if mark(r) then break end end end
  elseif (e.id == ev.S_EVENT_DEAD or e.id == ev.S_EVENT_UNIT_LOST or e.id == ev.S_EVENT_CRASH) and e.initiator then
    local ok, name = pcall(function() return e.initiator:getName() end)
    local cur = ok and type(name) == "string" and A.live[name]
    if cur then
      -- moving units get deleted all the time, so only count it if the newest one is dead
      if not cur.dead and not cur.killed and not (cur.glide and alive(cur)) then A.markKilled(name, cur) end
    elseif isUnit(e.initiator) then
      local id = tostring(e.initiator:getID())
      A.dead[#A.dead + 1] = id
      A.guns[id] = nil
    end
  end
end

if not A.eh then
  A.eh = {}
  function A.eh:onEvent(e) pcall(A.onEvent, e) end
  world.addEventHandler(A.eh)
end

-- check weapons every 20 ms so we know where they hit
A.imps = A.imps or {}
function A.track()
  local now = timer.getTime()
  for id, r in pairs(A.weapons) do
    if r.w:isExist() and now - r.born < 180 then
      r.lp, r.lv = r.w:getPoint(), r.w:getVelocity()
    else
      if r.lp then
        local ip, v = r.lp, r.lv
        local sp = math.sqrt(v.x * v.x + v.y * v.y + v.z * v.z)
        if sp > 1 then
          -- carry it on to the ground (unless it blew up in the air)
          local hit = land.getIP(r.lp, { x = v.x / sp, y = v.y / sp, z = v.z / sp }, sp * 0.04 + 5)
          if hit then ip = hit end
        end
        r.id, r.ip = id, ip
        A.imps[#A.imps + 1] = r
      end
      A.weapons[id] = nil
    end
  end
end
if not A.trackOn then
  A.trackOn = true
  timer.scheduleFunction(function(_, t) pcall(A.track) return t + 0.02 end, nil, timer.getTime() + 0.02)
end

function A.wsnap()
  local fly, imp, guns, dead, ak = {}, {}, {}, A.dead, A.ak
  A.dead = {}
  A.ak = {}
  for id, r in pairs(A.weapons) do
    if r.w:isExist() then
      local p = r.w:getPosition()
      local v = r.w:getVelocity()
      local lat, lon = coord.LOtoLL(p.p)
      fly[#fly + 1] = { id, r.t, r.cat, lat, lon, p.p.y, v.x, v.y, v.z, p.x.x, p.x.y, p.x.z }
    end
  end
  for _, r in ipairs(A.imps) do
    local ip, v = r.ip, r.lv
    local lat, lon = coord.LOtoLL(ip)
    local agl = ip.y - land.getHeight({ x = ip.x, y = ip.z })
    imp[#imp + 1] = { r.id, r.t, r.cat, r.mass, lat, lon, ip.y, agl, v.x, v.y, v.z, r.hit or "", r.hitDcs or "" }
  end
  A.imps = {}
  for uid, name in pairs(A.guns) do guns[#guns + 1] = { uid, name } end
  return { fly, imp, guns, dead, ak }
end

-- arma weapons to dcs

-- x, z, height, power in kg
function A.boom(list)
  for _, b in ipairs(list) do
    trigger.action.explosion({ x = b[1], y = land.getHeight({ x = b[1], y = b[2] }) + b[3], z = b[2] }, b[4])
  end
end

-- unit id, power in kg
function A.hit(list)
  for _, h in ipairs(list) do
    local u = A.byId[h[1]]
    if u and u:isExist() then trigger.action.explosion(u:getPoint(), h[2]) end
  end
end

-- blow it up, and delete it if that didnt work
function A.kill(list)
  for _, id in ipairs(list) do
    local u = A.byId[id]
    if u and u:isExist() then
      trigger.action.explosion(u:getPoint(), 60)
      timer.scheduleFunction(function()
        if u:isExist() then pcall(function() u:destroy() end) end
      end, nil, timer.getTime() + 2)
    end
  end
end

-- x, z, colour (0 green, 1 red, 2 white, 3 orange, 4 blue)
function A.smoke(list)
  for _, s in ipairs(list) do
    trigger.action.smoke({ x = s[1], y = land.getHeight({ x = s[1], y = s[2] }), z = s[2] }, s[3])
  end
end

-- key, 0 for laser or 1 for ir, who, x, y, z, code
function A.spots(list)
  local seen = {}
  for _, s in ipairs(list) do
    local key, kind, src, pt, code = s[1], s[2], s[3], { x = s[4], y = s[5], z = s[6] }, s[7]
    seen[key] = true
    local cur = A.spotList[key]
    if cur and cur.kind == kind then
      -- A.slide moves it
      local now = timer.getTime()
      cur.from, cur.pt, cur.t0 = cur.sh, pt, now
      cur.dt = math.max(0.03, math.min(0.25, now - cur.last))
      cur.last = now
      pcall(function()
        if kind == 0 and cur.code ~= code then cur.spot:setCode(code) cur.code = code end
      end)
    else
      if cur then A.dropSpot(key) end
      -- put it on whoever's lasing, or just anything if we cant find them
      local host, o = src, nil
      if A.live[src] and not A.live[src].killed then o = A.live[src].obj end
      if not o then
        for name, l in pairs(A.live) do
          if not l.dead and not l.killed and l.obj then o = l.obj host = name break end
        end
      end
      if o then
        local spot
        pcall(function()
          if kind == 0 then spot = Spot.createLaser(o, { x = 0, y = 2, z = 0 }, pt, code)
          else spot = Spot.createInfraRed(o, { x = 0, y = 2, z = 0 }, pt) end
        end)
        if spot then A.spotList[key] = { spot = spot, kind = kind, code = code, host = host, pt = pt, sh = pt, from = pt, t0 = 0, dt = 0.1, last = timer.getTime() } end
      end
    end
  end
  for key, _ in pairs(A.spotList) do
    if not seen[key] then A.dropSpot(key) end
  end
end

-- move the lasers smoothly
function A.slide()
  local now = timer.getTime()
  for _, cur in pairs(A.spotList) do
    if cur.sh ~= cur.pt then
      local k = (now - cur.t0) / cur.dt
      if k >= 1 then cur.sh = cur.pt
      else
        local a, b = cur.from, cur.pt
        cur.sh = { x = a.x + (b.x - a.x) * k, y = a.y + (b.y - a.y) * k, z = a.z + (b.z - a.z) * k }
      end
      pcall(function() cur.spot:setPoint(cur.sh) end)
    end
  end
end
if not A.slideOn then
  A.slideOn = true
  timer.scheduleFunction(function(_, t) pcall(A.slide) return t + 0.02 end, nil, timer.getTime() + 0.02)
end

-- dcs doesnt have strobes, so blink an ir beam pointing up lol
function A.strobes(list)
  A.strobeList = list
  return 0
end

function A.dropStrobesOn(name)
  for i = #A.strobeOn, 1, -1 do
    local s = A.strobeOn[i]
    if not name or s.host == name then
      pcall(function() s.spot:destroy() end)
      table.remove(A.strobeOn, i)
    end
  end
end

-- find whoever's wearing it, or the closest unit
local function strobeHost(src, x, z)
  local l = A.live[src]
  if l and not l.killed and l.obj then return src, l.obj end
  local best, host, obj
  for name, c in pairs(A.live) do
    if not c.dead and not c.killed and c.obj then
      local d = (c.x - x) ^ 2 + (c.z - z) ^ 2
      if not best or d < best then best, host, obj = d, name, c.obj end
    end
  end
  return host, obj
end

function A.blink()
  for _, s in ipairs(A.strobeList) do
    local host, o = strobeHost(s[2], s[3], s[4])
    if o then
      pcall(function()
        local y = land.getHeight({ x = s[3], y = s[4] }) + s[5]
        local p = o:getPosition()
        local d = { x = s[3] - p.p.x, y = y - p.p.y, z = s[4] - p.p.z }
        local function dot(v) return d.x * v.x + d.y * v.y + d.z * v.z end
        local spot = Spot.createInfraRed(o, { x = dot(p.x), y = dot(p.y), z = dot(p.z) }, { x = s[3], y = y + 1.5, z = s[4] })
        if spot then A.strobeOn[#A.strobeOn + 1] = { spot = spot, host = host } end
      end)
    end
  end
end
if not A.blinkOn then
  A.blinkOn = true
  timer.scheduleFunction(function(_, t)
    if #A.strobeOn > 0 then
      A.dropStrobesOn()
      return t + 1.1
    end
    pcall(A.blink)
    return t + (#A.strobeOn > 0 and 0.1 or 0.5)
  end, nil, timer.getTime() + 0.5)
end

function A.dropSpot(key)
  local cur = A.spotList[key]
  if cur then pcall(function() cur.spot:destroy() end) end
  A.spotList[key] = nil
end

-- dcs can crash if a laser is on something we delete, so take it off first
function A.dropSpotsOn(name)
  for key, cur in pairs(A.spotList) do
    if cur.host == name then A.dropSpot(key) end
  end
end

function A.clear()
  for key, _ in pairs(A.spotList) do A.dropSpot(key) end
  A.spotList = {}
  A.strobeList = {}
  A.dropStrobesOn()
  for name, cur in pairs(A.live) do A.remove(name, cur) end
  A.live = {}
  return 0
end

-- draw arma's markers on the f10 map
A.amk = A.amk or {}
A.mkid = A.mkid or 700000
local function gp(p) return { x = p[1], y = land.getHeight({ x = p[1], y = p[2] }), z = p[2] } end
function A.marks(list)
  local seen = {}
  for _, m in ipairs(list) do
    local key, sig, coal, kind, text, pts, r, col, fill = m[1], m[2], m[3], m[4], m[5], m[6], m[7], m[8], m[9]
    seen[key] = true
    local old = A.amk[key]
    if not old or old.sig ~= sig then
      if old then for _, id in ipairs(old.ids) do pcall(trigger.action.removeMark, id) end end
      local ids = {}
      local function nid() A.mkid = A.mkid + 1 ids[#ids + 1] = A.mkid return A.mkid end
      local fc = { col[1], col[2], col[3], fill and 0.25 or 0 }
      pcall(function()
        if kind == 0 then
          if coal < 0 then trigger.action.markToAll(nid(), text, gp(pts[1]), true)
          else trigger.action.markToCoalition(nid(), text, gp(pts[1]), coal, true) end
        elseif kind == 1 then
          for i = 1, #pts - 1 do trigger.action.lineToAll(coal, nid(), gp(pts[i]), gp(pts[i + 1]), col, 1, true, "") end
        elseif kind == 2 then
          trigger.action.circleToAll(coal, nid(), gp(pts[1]), r, col, fc, 1, true, "")
        elseif kind == 3 then
          trigger.action.quadToAll(coal, nid(), gp(pts[1]), gp(pts[2]), gp(pts[3]), gp(pts[4]), col, fc, 1, true, "")
        end
      end)
      A.amk[key] = { sig = sig, ids = ids }
    end
  end
  for key, v in pairs(A.amk) do
    if not seen[key] then
      for _, id in ipairs(v.ids) do pcall(trigger.action.removeMark, id) end
      A.amk[key] = nil
    end
  end
  return 0
end

-- grab the markers players made
-- grab dcs's own objects
function A.dstatics(minx, maxx, minz, maxz)
  local out = {}
  for _, side in ipairs({ 0, 1, 2 }) do
    local ok, list = pcall(coalition.getStaticObjects, side)
    if ok and type(list) == "table" then
      for _, o in ipairs(list) do
        pcall(function()
          local name = o:getName()
          if name and name:sub(1, 9) ~= "larpSync_" then
            local p = o:getPosition()
            if p.p.x >= minx and p.p.x <= maxx and p.p.z >= minz and p.p.z <= maxz then
              local lat, lon = coord.LOtoLL(p.p)
              local dead = not o:isExist() or (o:getLife() or 1) <= 0
              out[#out + 1] = { name, o:getTypeName(), lat, lon, p.p.y, p.x.x, p.x.z, dead }
            end
          end
        end)
      end
    end
  end
  return out
end

-- it died in arma, so leave a wreck
function A.killStatic(name)
  local o = StaticObject.getByName(name)
  if not o then return 0 end
  local ok = pcall(function()
    local p = o:getPosition()
    local c, t = o:getCountry(), o:getTypeName()
    local h = math.atan2(p.x.z, p.x.x)
    if h < 0 then h = h + 2 * math.pi end
    coalition.addStaticObject(c, { name = name, type = t, x = p.p.x, y = p.p.z, heading = h, dead = true })
  end)
  if not ok then pcall(function() trigger.action.explosion(o:getPoint(), 30) end) end
  return 1
end

function A.panels()
  local out = {}
  local ok, list = pcall(world.getMarkPanels)
  if not ok or type(list) ~= "table" then return out end
  for _, m in ipairs(list) do
    if m.idx and m.idx < 700000 and m.pos then
      local lat, lon = coord.LOtoLL(m.pos)
      local author = ""
      if type(m.author) == "string" then author = m.author
      elseif m.initiator then pcall(function() author = m.initiator:getPlayerName() or "" end) end
      out[#out + 1] = { m.idx, m.coalition or -1, m.text or "", lat, lon, author }
    end
  end
  return out
end

-- set the fog, 0 is none
function A.fog(vis, thick)
  if not world.weather or not world.weather.setFogVisibilityDistance then return "nofog" end
  if vis <= 0 then
    world.weather.setFogVisibilityDistance(0)
    world.weather.setFogThickness(0)
  else
    world.weather.setFogThickness(thick)
    world.weather.setFogVisibilityDistance(vis)
  end
  return 0
end

return "ok"
""";

    // returns "noinit" if the mission restarted
    public static string Snap(double ax0, double ax1, double az0, double az1, double gx0, double gx1, double gz0, double gz1, bool ground) =>
        $"if not larpSync then return \"noinit\" end return larpSync.snap({N(ax0)},{N(ax1)},{N(az0)},{N(az1)},{N(gx0)},{N(gx1)},{N(gz0)},{N(gz1)},{(ground ? "true" : "false")})";

    // coalition is 0 neutral, 1 red, 2 blue, and glide is for things that move
    public sealed record Static(string Name, string Type, int Coalition, double X, double Z, double HeadingRad, bool Dead = false,
        double Damage = 0, bool Glide = false, double Vx = 0, double Vz = 0);

    public static string Statics(IEnumerable<Static> list)
    {
        var sb = new StringBuilder("if not larpSync then return \"noinit\" end return larpSync.statics({");
        bool first = true;
        foreach (var s in list)
        {
            if (!first) sb.Append(',');
            sb.Append('{').Append(Str(s.Name)).Append(',').Append(Str(s.Type)).Append(',').Append(s.Coalition)
              .Append(',').Append(N(s.X)).Append(',').Append(N(s.Z)).Append(',').Append(N(s.HeadingRad))
              .Append(',').Append(s.Dead ? "true" : "false").Append(',').Append(N(s.Damage))
              .Append(',').Append(s.Glide ? "true" : "false").Append(',').Append(N(s.Vx)).Append(',').Append(N(s.Vz)).Append('}');
            first = false;
        }
        return sb.Append("})").ToString();
    }

    public const string WSnap = "if not larpSync or not larpSync.wsnap then return \"noinit\" end return larpSync.wsnap()";

    // power is in kg
    public sealed record Boom(double X, double Z, double Agl, double Power);
    // kind is 0 for a laser, 1 for an ir pointer
    public sealed record SpotInfo(string Key, int Kind, string Source, double X, double Y, double Z, int Code);
    // colour is 0 green, 1 red, 2 white, 3 orange, 4 blue
    public sealed record SmokeInfo(double X, double Z, int Colour);

    // if spots is null we leave the lasers alone
    public static string Combat(IReadOnlyList<Boom> booms, IReadOnlyList<(string UnitId, double Power)> hits,
        IReadOnlyList<SmokeInfo> smoke, IReadOnlyList<SpotInfo>? spots, IReadOnlyList<string>? kills = null)
    {
        var sb = new StringBuilder("if not larpSync or not larpSync.boom then return \"noinit\" end ");
        if (booms.Count > 0)
            sb.Append("larpSync.boom({").Append(string.Join(",", booms.Select(b => $"{{{N(b.X)},{N(b.Z)},{N(b.Agl)},{N(b.Power)}}}"))).Append("}) ");
        if (hits.Count > 0)
            sb.Append("larpSync.hit({").Append(string.Join(",", hits.Select(h => $"{{{Str(h.UnitId)},{N(h.Power)}}}"))).Append("}) ");
        if (kills is { Count: > 0 })
            sb.Append("larpSync.kill({").Append(string.Join(",", kills.Select(Str))).Append("}) ");
        if (smoke.Count > 0)
            sb.Append("larpSync.smoke({").Append(string.Join(",", smoke.Select(s => $"{{{N(s.X)},{N(s.Z)},{s.Colour}}}"))).Append("}) ");
        if (spots != null)
            sb.Append("larpSync.spots({").Append(string.Join(",", spots.Select(s =>
                $"{{{Str(s.Key)},{s.Kind},{Str(s.Source)},{N(s.X)},{N(s.Y)},{N(s.Z)},{s.Code}}}"))).Append("}) ");
        return sb.Append("return 0").ToString();
    }

    // source is who's wearing it, "" if its on the ground
    public sealed record StrobeInfo(string Key, string Source, double X, double Z, double Agl);

    public static string Strobes(IEnumerable<StrobeInfo> list) =>
        "if not larpSync or not larpSync.strobes then return \"noinit\" end return larpSync.strobes({" +
        string.Join(",", list.Select(s => $"{{{Str(s.Key)},{Str(s.Source)},{N(s.X)},{N(s.Z)},{N(s.Agl)}}}")) + "})";

    // kind is 0 mark, 1 line, 2 circle, 3 quad, and coalition -1 means everyone
    public sealed record MarkDraw(string Name, string Signature, int Coalition, int Kind, string Text,
        IReadOnlyList<(double X, double Z)> Points, double Radius, double[] Rgba, bool Filled);

    public static string Marks(IEnumerable<MarkDraw> list)
    {
        var sb = new StringBuilder("if not larpSync or not larpSync.marks then return \"noinit\" end return larpSync.marks({");
        sb.Append(string.Join(",", list.Select(m =>
            $"{{{Str(m.Name)},{Str(m.Signature)},{m.Coalition},{m.Kind},{Str(m.Text)}," +
            $"{{{string.Join(",", m.Points.Select(p => $"{{{N(p.X)},{N(p.Z)}}}"))}}},{N(m.Radius)}," +
            $"{{{string.Join(",", m.Rgba.Select(N))}}},{(m.Filled ? "true" : "false")}}}")));
        return sb.Append("})").ToString();
    }

    public const string Panels = "if not larpSync or not larpSync.panels then return \"noinit\" end return larpSync.panels()";

    public static string DcsStatics(double minX, double maxX, double minZ, double maxZ) =>
        $"if not larpSync or not larpSync.dstatics then return \"noinit\" end return larpSync.dstatics({N(minX)},{N(maxX)},{N(minZ)},{N(maxZ)})";

    public static string KillStatic(string name) =>
        "if not larpSync or not larpSync.killStatic then return 0 end return larpSync.killStatic(" + Str(name) + ")";

    // in metres, 0 visibility means no fog
    public static string Fog(double visibility, double thickness) =>
        $"if not larpSync or not larpSync.fog then return \"noinit\" end return larpSync.fog({N(visibility)},{N(thickness)})";

    public const string Clear = "if larpSync then return larpSync.clear() end return 0";

    private static string N(double d) => d.ToString("0.###", CultureInfo.InvariantCulture);

    // make it safe to put in lua
    public static string Str(string s)
    {
        var sb = new StringBuilder("\"");
        foreach (char c in s)
        {
            if (c == '"' || c == '\\') sb.Append('\\').Append(c);
            else if (c < 32) sb.Append(' ');
            else sb.Append(c);
        }
        return sb.Append('"').ToString();
    }
}
