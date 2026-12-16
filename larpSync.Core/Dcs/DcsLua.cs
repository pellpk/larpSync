using System.Globalization;
using System.Text;

namespace larpSync.Core.Dcs;

/// <summary>
/// The Lua larpSync runs inside the DCS mission through DCS-gRPC's Eval (needs evalEnabled = true in
/// Saved Games\DCS\Config\dcs-grpc.lua). Init defines a global table "larpSync" once per mission; the other
/// snippets call into it.
/// </summary>
public static class DcsLua
{
    /// <summary>Defines larpSync.snap, larpSync.statics and larpSync.clear in the mission. Safe to run again.</summary>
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

-- every unit inside the boxes (DCS map metres: x north, z east). Air uses the first box, ground/ships
-- the second and only when ground is true.
function A.snap(ax0, ax1, az0, az1, gx0, gx1, gz0, gz1, ground)
  local out = {}
  for side = 0, 2 do
    for cat = 0, 3 do
      if cat < 2 or ground then
        for _, g in ipairs(coalition.getGroups(side, cat) or {}) do
          for _, u in ipairs(g:getUnits() or {}) do
            -- (not larpSync's own driving copies of Arma's vehicles)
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
                local life = 1
                pcall(function() life = math.max(0, u:getLife()) / math.max(1, u:getLife0()) end)
                local gear = -1
                if cat == 0 then pcall(function() gear = u:getDrawArgumentValue(0) end) end   -- nose gear: 1 down, 0 up
                local ab = 0                                    -- afterburner flame, right/left engine: 0 off .. 1 full
                if cat == 0 then pcall(function() ab = math.max(u:getDrawArgumentValue(28) or 0, u:getDrawArgumentValue(29) or 0) end) end
                A.byId[tostring(u:getID())] = u
                out[#out + 1] = { tostring(u:getID()), u:getTypeName(), side, kindOf(u, cat), lat, lon, p.p.y, agl,
                  p.x.x, p.x.y, p.x.z, p.y.x, p.y.y, p.y.z, v.x, v.y, v.z, u:getPlayerName() or u:getName() or "", life, gear, ab }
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

-- Arma units as static objects: { {name, type, coalition, x, z, heading rad, dead}, ... }. Only re-placed when
-- they moved or died, anything not in the list is removed. Returns { placed this time, shown }.
-- an Arma vehicle that's damaged but still alive: smoke over its DCS copy, fire too when it's badly hurt
-- (wrecks already burn on their own in DCS)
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
    -- presets: 5 small smoke, 1 small smoke and fire
    pcall(trigger.action.effectSmokeBig, p, want == 2 and 1 or 5, 0.5, name .. "_smoke")
  end
end

-- take one of Arma's units out of DCS: by the handle DCS gave when placing it, else by name
function A.remove(name, cur)
  A.dropSpotsOn(name)
  if cur and cur.smoke and cur.smoke > 0 then pcall(trigger.action.effectSmokeStop, name .. "_smoke") end
  local gone = A.unplace(name, cur)
  if not gone then env.info("larpSync: couldn't find " .. name .. " to remove it") end
  A.live[name] = nil
end

-- destroy whatever is in DCS under this name: the static or driving vehicle larpSync placed
function A.unplace(name, cur)
  local gone = false
  for _, o in ipairs({ cur and cur.obj, StaticObject.getByName(name), Group.getByName(name) }) do
    if o then pcall(function() if o:isExist() then o:destroy() end gone = true end) end
  end
  return gone
end

-- DCS destroyed the copy of an Arma unit. Arma gets told (by larpSync id) so it can apply "DCS wins" if one of
-- DCS's weapons went off next to the real unit there too.
A.ak = A.ak or {}
function A.markKilled(name, cur)
  cur.killed = timer.getTime()
  if string.match(name, "^larpSync_%d+$") then A.ak[#A.ak + 1] = string.sub(name, 10) end
end

-- laser spots hang on the copy of whoever is lasing. When that copy is replaced, take its spots down and put
-- them straight back on the new one in the same go, so a seeker following the code doesn't lose it.
function A.takeSpots(name)
  local out = {}
  for key, cur in pairs(A.spotList) do
    if cur.host == name then
      out[#out + 1] = { key = key, kind = cur.kind, code = cur.code, pt = cur.pt }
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
        if s.kind == 0 then spot = Spot.createLaser(o, { x = 0, y = 2, z = 0 }, s.pt, s.code)
        else spot = Spot.createInfraRed(o, { x = 0, y = 2, z = 0 }, s.pt) end
      end)
      if spot then A.spotList[s.key] = { spot = spot, kind = s.kind, code = s.code, host = name, pt = s.pt } end
    end
  end
end

-- Arma's ground vehicles go in as real DCS vehicles that drive themselves (DCS's own AI, guns held), so they move
-- smoothly and a targeting pod's point track stays on them. If DCS won't make one of a type, it's a static instead.
A.noDrive = A.noDrive or {}
local function vehOptions(g)
  pcall(function()
    local c = g:getController()
    c:setOption(AI.Option.Ground.id.ROE, AI.Option.Ground.val.ROE.WEAPON_HOLD)
    c:setOption(AI.Option.Ground.id.ALARM_STATE, AI.Option.Ground.val.ALARM_STATE.GREEN)
    if AI.Option.Ground.id.DISPERSE_ON_ATTACK then c:setOption(AI.Option.Ground.id.DISPERSE_ON_ATTACK, 0) end
  end)
end

local function addVehicle(c, name, typ, x, z, h)
  local g
  pcall(function()
    g = coalition.addGroup(c, Group.Category.GROUND, {
      name = name, task = "Ground Nothing",
      units = { { name = name, type = typ, x = x, y = z, heading = h, skill = "Average", playerCanDrive = false } },
      route = { points = { { x = x, y = z, type = "Turning Point", action = "Off Road", speed = 0 } } } })
  end)
  local u
  if g then pcall(function() u = g:getUnit(1) end) end
  if not u then
    if g then pcall(function() g:destroy() end) end
    return nil
  end
  vehOptions(g)
  timer.scheduleFunction(function() if g:isExist() then vehOptions(g) end end, nil, timer.getTime() + 1)
  return u
end

-- drive a copy to where Arma has it: aim 2 s ahead along Arma's velocity at the speed that gets it there in
-- 2 s, so it keeps pace without overshooting. New orders twice a second at most.
local function drive(cur, x, z, vx, vz)
  local now = timer.getTime()
  if cur.next and now < cur.next then return end
  local ok, p = pcall(function() return cur.obj:getPoint() end)
  if not ok or not p then return end
  local moving = vx * vx + vz * vz > 0.25
  local tx, tz = x, z
  if moving then tx, tz = x + vx * 2, z + vz * 2 end
  local dx, dz = tx - p.x, tz - p.z
  local dist = math.sqrt(dx * dx + dz * dz)
  if not moving and dist < 4 then return end           -- parked where Arma has it
  cur.next = now + 0.5
  local spd = math.min(40, math.max(1, dist / 2))
  pcall(function()
    cur.obj:getGroup():getController():setTask({ id = "Mission", params = { route = { points = {
      { x = p.x, y = p.z, type = "Turning Point", action = "Off Road", speed = spd },
      { x = tx, y = tz, type = "Turning Point", action = "Off Road", speed = spd } } } } })
  end)
end

function A.statics(list)
  local seen, placed, shown = {}, 0, 0
  for _, s in ipairs(list) do
    local name, typ, coal, x, z, h, dead, dmg = s[1], s[2], s[3], s[4], s[5], s[6], s[7] == true, s[8] or 0
    local vx, vz = s[10] or 0, s[11] or 0
    local veh = s[9] == true and not dead and not A.noDrive[typ]
    seen[name] = true
    local old = A.live[name]
    -- DCS doesn't always send a "dead" event (run over by a taxiing jet, say), so look too
    if old and not old.dead and not old.killed and old.obj then
      local ok, alive = pcall(function()
        if not old.obj:isExist() then return false end
        if old.veh then return old.obj:getLife() >= 1 end
        return old.obj:getLife() > 0
      end)
      if ok and not alive then A.markKilled(name, old) end
    end
    -- also put back a copy DCS destroyed while the unit is still alive in Arma (Arma owns it), after a few
    -- seconds so Arma has time to report it dead if the same weapon killed it there too
    local revive = old and old.killed and not dead and timer.getTime() - old.killed > 4
    local changed
    if veh then
      -- a driving copy is only put back if it's gone, changed, or got stuck far from where Arma has it
      local far = false
      if old and old.veh and not old.killed then
        local ok, p = pcall(function() return old.obj:getPoint() end)
        if ok and p then
          local ex, ez = p.x - x, p.z - z
          far = math.sqrt(ex * ex + ez * ez) > math.max(50, math.sqrt(vx * vx + vz * vz) * 5)
        else far = true end
      end
      changed = not old or revive or far or not old.veh or old.t ~= typ or old.coal ~= coal
    else
      changed = not old or revive or old.veh or old.t ~= typ or old.dead ~= dead or math.abs(old.x - x) > 1
        or math.abs(old.z - z) > 1 or math.abs(old.h - h) > 0.05
    end
    if (old and old.killed and not revive and not dead) then changed = false end
    if changed then
      local c = countryFor(coal)
      if c then
        local spots = A.takeSpots(name)
        -- clear what's there first (a copy DCS killed stays behind as a wreck under its own handle, and a static
        -- can't take over a vehicle's name), or dead copies pile up on the spot
        if old then A.unplace(name, old) end
        local obj
        if veh then
          obj = addVehicle(c, name, typ, x, z, h)
          if not obj then
            A.noDrive[typ] = true
            veh = false
            env.info("larpSync: DCS won't make a driving " .. typ .. ", showing it as a static")
          end
        end
        if not obj then
          pcall(function() obj = coalition.addStaticObject(c, { name = name, type = typ, x = x, y = z, heading = h, dead = dead }) end)
        end
        A.live[name] = { t = typ, x = x, z = z, h = h, dead = dead, obj = obj, veh = veh, coal = coal,
          smoke = old and old.smoke, sx = old and old.sx, sz = old and old.sz }
        A.putSpots(spots, name, obj)
        placed = placed + 1
      end
    end
    local cur = A.live[name]
    if cur then
      if cur.veh and not cur.killed then
        cur.x, cur.z = x, z
        drive(cur, x, z, vx, vz)
      end
      shown = shown + 1
      A.damage(name, cur, dead and 0 or dmg, cur.veh and 40 or 5)
    end
  end
  for name, cur in pairs(A.live) do
    if not seen[name] then A.remove(name, cur) end
  end
  return { placed, shown }
end

-- ---- combat: weapons, guns, deaths (DCS -> Arma)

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
    -- remember which Arma unit's copy a DCS weapon hit, so Arma can aim its own copy of the weapon at it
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
    -- the weapon may still be flying, or the tracker may already have seen it go
    local found = false
    for _, r in pairs(A.weapons) do if mark(r) then found = true break end end
    if not found then for _, r in ipairs(A.imps) do if mark(r) then break end end end
  elseif (e.id == ev.S_EVENT_DEAD or e.id == ev.S_EVENT_UNIT_LOST or e.id == ev.S_EVENT_CRASH) and e.initiator then
    local ok, name = pcall(function() return e.initiator:getName() end)
    local cur = ok and type(name) == "string" and A.live[name]
    if cur then
      -- a copy of an Arma unit (static or driving vehicle)
      if not cur.dead and not cur.killed then A.markKilled(name, cur) end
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

-- Every weapon in flight is looked at every 20 ms (not just when the app asks, 10 times a second), so the
-- last known position before it went off is within a few metres of where it hit.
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
          -- on to the ground, but only as far as it could have gone in one look (air bursts stay in the air)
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

-- { weapons in flight, impacts since last call, guns firing, units that died, Arma units whose copy DCS destroyed }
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

-- ---- combat: Arma -> DCS

-- explosions: { {x, z, height above ground, power kg}, ... }
function A.boom(list)
  for _, b in ipairs(list) do
    trigger.action.explosion({ x = b[1], y = land.getHeight({ x = b[1], y = b[2] }) + b[3], z = b[2] }, b[4])
  end
end

-- hits on DCS units (gunfire on helicopters): { {unit id, power kg}, ... }
function A.hit(list)
  for _, h in ipairs(list) do
    local u = A.byId[h[1]]
    if u and u:isExist() then trigger.action.explosion(u:getPoint(), h[2]) end
  end
end

-- Arma destroyed these DCS ground units/soldiers: a blast on each, and if that didn't do it, remove it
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

-- smoke markers: { {x, z, colour 0 green 1 red 2 white 3 orange 4 blue}, ... }
function A.smoke(list)
  for _, s in ipairs(list) do
    trigger.action.smoke({ x = s[1], y = land.getHeight({ x = s[1], y = s[2] }), z = s[2] }, s[3])
  end
end

-- laser designators and IR pointers, the whole current list:
-- { {key, 0 laser / 1 IR, source static name, px, py, pz, laser code}, ... }
function A.spots(list)
  local seen = {}
  for _, s in ipairs(list) do
    local key, kind, src, pt, code = s[1], s[2], s[3], { x = s[4], y = s[5], z = s[6] }, s[7]
    seen[key] = true
    local cur = A.spotList[key]
    if cur and cur.kind == kind then
      cur.pt = pt
      pcall(function()
        cur.spot:setPoint(pt)
        if kind == 0 and cur.code ~= code then cur.spot:setCode(code) cur.code = code end
      end)
    else
      if cur then A.dropSpot(key) end
      -- hang it on the static of whoever is lasing, else on any static larpSync placed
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
        if spot then A.spotList[key] = { spot = spot, kind = kind, code = code, host = host, pt = pt } end
      end
    end
  end
  for key, _ in pairs(A.spotList) do
    if not seen[key] then A.dropSpot(key) end
  end
end

function A.dropSpot(key)
  local cur = A.spotList[key]
  if cur then pcall(function() cur.spot:destroy() end) end
  A.spotList[key] = nil
end

-- A spot belongs to the static it hangs on. Before that static is replaced or removed, take its spots down
-- (the next laser update puts them back on the new one): a spot left on a deleted object can crash DCS.
function A.dropSpotsOn(name)
  for key, cur in pairs(A.spotList) do
    if cur.host == name then A.dropSpot(key) end
  end
end

function A.clear()
  for key, _ in pairs(A.spotList) do A.dropSpot(key) end
  A.spotList = {}
  for name, cur in pairs(A.live) do A.remove(name, cur) end
  A.live = {}
  return 0
end

-- ---- Arma map markers as F10 marks/drawings. list: {name, signature, coalition (-1 all), kind, text,
-- {{x,z},...}, radius, {r,g,b,a}, filled}. Only changed markers are redrawn; missing ones are removed.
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

-- ---- F10 marks players placed: { {id, coalition, text, lat, lon, author}, ... } (not the ones larpSync made)
-- DCS's own static objects (mission and spawned, not larpSync's): { name, type, lat, lon, alt, fwd x, fwd z, dead }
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

-- an Arma player destroyed the Arma copy of a DCS static: leave a wreck in DCS too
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

-- ---- fog (the only weather DCS can change during a mission). vis 0 = no fog.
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

    /// <summary>Snapshot call. Returns "noinit" if the mission restarted and Init must run again.</summary>
    public static string Snap(double ax0, double ax1, double az0, double az1, double gx0, double gx1, double gz0, double gz1, bool ground) =>
        $"if not larpSync then return \"noinit\" end return larpSync.snap({N(ax0)},{N(ax1)},{N(az0)},{N(az1)},{N(gx0)},{N(gx1)},{N(gz0)},{N(gz1)},{(ground ? "true" : "false")})";

    /// <summary>One static object for <see cref="Statics"/>.</summary>
    /// <param name="Coalition">DCS coalition: 0 neutral, 1 red, 2 blue.</param>
    /// <param name="X">DCS x (north).</param>
    /// <param name="Z">DCS z (east).</param>
    /// <param name="HeadingRad">DCS map heading in radians.</param>
    /// <param name="Damage">0..1 how damaged the Arma unit is (DCS shows smoke, then fire).</param>
    /// <param name="Drive">A ground vehicle: shown as a DCS vehicle that drives itself after the Arma one.</param>
    /// <param name="Vx">DCS velocity north, m/s (for Drive).</param>
    /// <param name="Vz">DCS velocity east, m/s (for Drive).</param>
    public sealed record Static(string Name, string Type, int Coalition, double X, double Z, double HeadingRad, bool Dead = false,
        double Damage = 0, bool Drive = false, double Vx = 0, double Vz = 0);

    /// <summary>Places/moves/removes the statics so DCS shows exactly this list.</summary>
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
              .Append(',').Append(s.Drive ? "true" : "false").Append(',').Append(N(s.Vx)).Append(',').Append(N(s.Vz)).Append('}');
            first = false;
        }
        return sb.Append("})").ToString();
    }

    /// <summary>Weapons in flight, impacts, guns firing and deaths since the last call.</summary>
    public const string WSnap = "if not larpSync or not larpSync.wsnap then return \"noinit\" end return larpSync.wsnap()";

    /// <summary>An explosion for <see cref="Combat"/>: DCS x/z, height above ground, power in kg.</summary>
    public sealed record Boom(double X, double Z, double Agl, double Power);
    /// <summary>A laser spot (Kind 0, with Code) or IR pointer (Kind 1) for <see cref="Combat"/>.</summary>
    public sealed record SpotInfo(string Key, int Kind, string Source, double X, double Y, double Z, int Code);
    /// <summary>A smoke marker: Colour 0 green, 1 red, 2 white, 3 orange, 4 blue.</summary>
    public sealed record SmokeInfo(double X, double Z, int Colour);

    /// <summary>
    /// One call for everything Arma did to DCS since last time: explosions, hits on DCS units, smoke, and the full
    /// current list of laser/IR spots (null = leave the spots as they are).
    /// </summary>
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

    /// <summary>An Arma marker as F10 drawing for <see cref="Marks"/>. Coalition -1 everyone, 0 neutral, 1 red, 2 blue.
    /// Kind 0 mark (1 point), 1 line, 2 circle (centre + Radius), 3 quad (4 corners). Points are DCS (x, z).</summary>
    public sealed record MarkDraw(string Name, string Signature, int Coalition, int Kind, string Text,
        IReadOnlyList<(double X, double Z)> Points, double Radius, double[] Rgba, bool Filled);

    /// <summary>Makes the F10 map show exactly these Arma markers.</summary>
    public static string Marks(IEnumerable<MarkDraw> list)
    {
        var sb = new StringBuilder("if not larpSync or not larpSync.marks then return \"noinit\" end return larpSync.marks({");
        sb.Append(string.Join(",", list.Select(m =>
            $"{{{Str(m.Name)},{Str(m.Signature)},{m.Coalition},{m.Kind},{Str(m.Text)}," +
            $"{{{string.Join(",", m.Points.Select(p => $"{{{N(p.X)},{N(p.Z)}}}"))}}},{N(m.Radius)}," +
            $"{{{string.Join(",", m.Rgba.Select(N))}}},{(m.Filled ? "true" : "false")}}}")));
        return sb.Append("})").ToString();
    }

    /// <summary>F10 marks placed by players: {id, coalition, text, lat, lon, author}.</summary>
    public const string Panels = "if not larpSync or not larpSync.panels then return \"noinit\" end return larpSync.panels()";

    /// <summary>DCS's own statics inside a DCS box.</summary>
    public static string DcsStatics(double minX, double maxX, double minZ, double maxZ) =>
        $"if not larpSync or not larpSync.dstatics then return \"noinit\" end return larpSync.dstatics({N(minX)},{N(maxX)},{N(minZ)},{N(maxZ)})";

    /// <summary>Leaves a wreck of a DCS static.</summary>
    public static string KillStatic(string name) =>
        "if not larpSync or not larpSync.killStatic then return 0 end return larpSync.killStatic(" + Str(name) + ")";

    /// <summary>Sets DCS fog: visibility in metres (0 = no fog) and thickness in metres.</summary>
    public static string Fog(double visibility, double thickness) =>
        $"if not larpSync or not larpSync.fog then return \"noinit\" end return larpSync.fog({N(visibility)},{N(thickness)})";

    /// <summary>Removes every static larpSync placed.</summary>
    public const string Clear = "if larpSync then return larpSync.clear() end return 0";

    private static string N(double d) => d.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>A Lua string literal.</summary>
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
