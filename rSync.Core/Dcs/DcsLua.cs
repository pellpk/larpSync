using System.Globalization;
using System.Text;

namespace rSync.Core.Dcs;

/// <summary>
/// The Lua rSync runs inside the DCS mission through DCS-gRPC's Eval (needs evalEnabled = true in
/// Saved Games\DCS\Config\dcs-grpc.lua). Init defines a global table "rSync" once per mission; the other
/// snippets call into it.
/// </summary>
public static class DcsLua
{
    /// <summary>Defines rSync.snap, rSync.statics and rSync.clear in the mission. Safe to run again.</summary>
    public const string Init = """
rSync = rSync or {}
local A = rSync
A.kinds = A.kinds or {}
A.live = A.live or {}
A.ctry = A.ctry or {}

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
            if u:isExist() and u:isActive() then
              local p = u:getPosition()
              local x, z = p.p.x, p.p.z
              local inside
              if cat < 2 then inside = x > ax0 and x < ax1 and z > az0 and z < az1
              else inside = x > gx0 and x < gx1 and z > gz0 and z < gz1 end
              if inside then
                local lat, lon = coord.LOtoLL(p.p)
                local v = u:getVelocity()
                local agl = p.p.y - land.getHeight({x = x, y = z})
                out[#out + 1] = { tostring(u:getID()), u:getTypeName(), side, kindOf(u, cat), lat, lon, p.p.y, agl,
                  p.x.x, p.x.y, p.x.z, p.y.x, p.y.y, p.y.z, v.x, v.y, v.z, u:getPlayerName() or u:getName() or "" }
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

-- Arma units as static objects: { {name, type, coalition, x, z, heading rad}, ... }. Only re-placed when
-- they moved, anything not in the list is removed. Returns { placed this time, shown }.
function A.statics(list)
  local seen, placed, shown = {}, 0, 0
  for _, s in ipairs(list) do
    local name, typ, coal, x, z, h = s[1], s[2], s[3], s[4], s[5], s[6]
    seen[name] = true
    local old = A.live[name]
    if not old or old.t ~= typ or math.abs(old.x - x) > 1 or math.abs(old.z - z) > 1 or math.abs(old.h - h) > 0.05 then
      local c = countryFor(coal)
      if c then
        coalition.addStaticObject(c, { name = name, type = typ, x = x, y = z, heading = h, dead = false })
        A.live[name] = { t = typ, x = x, z = z, h = h }
        placed = placed + 1
      end
    end
    if A.live[name] then shown = shown + 1 end
  end
  for name, _ in pairs(A.live) do
    if not seen[name] then
      local o = StaticObject.getByName(name)
      if o then o:destroy() end
      A.live[name] = nil
    end
  end
  return { placed, shown }
end

function A.clear()
  for name, _ in pairs(A.live) do
    local o = StaticObject.getByName(name)
    if o then o:destroy() end
  end
  A.live = {}
  return 0
end

return "ok"
""";

    /// <summary>Snapshot call. Returns "noinit" if the mission restarted and Init must run again.</summary>
    public static string Snap(double ax0, double ax1, double az0, double az1, double gx0, double gx1, double gz0, double gz1, bool ground) =>
        $"if not rSync then return \"noinit\" end return rSync.snap({N(ax0)},{N(ax1)},{N(az0)},{N(az1)},{N(gx0)},{N(gx1)},{N(gz0)},{N(gz1)},{(ground ? "true" : "false")})";

    /// <summary>One static object for <see cref="Statics"/>.</summary>
    /// <param name="Coalition">DCS coalition: 0 neutral, 1 red, 2 blue.</param>
    /// <param name="X">DCS x (north).</param>
    /// <param name="Z">DCS z (east).</param>
    /// <param name="HeadingRad">DCS map heading in radians.</param>
    public sealed record Static(string Name, string Type, int Coalition, double X, double Z, double HeadingRad);

    /// <summary>Places/moves/removes the statics so DCS shows exactly this list.</summary>
    public static string Statics(IEnumerable<Static> list)
    {
        var sb = new StringBuilder("if not rSync then return \"noinit\" end return rSync.statics({");
        bool first = true;
        foreach (var s in list)
        {
            if (!first) sb.Append(',');
            sb.Append('{').Append(Str(s.Name)).Append(',').Append(Str(s.Type)).Append(',').Append(s.Coalition)
              .Append(',').Append(N(s.X)).Append(',').Append(N(s.Z)).Append(',').Append(N(s.HeadingRad)).Append('}');
            first = false;
        }
        return sb.Append("})").ToString();
    }

    /// <summary>Removes every static rSync placed.</summary>
    public const string Clear = "if rSync then return rSync.clear() end return 0";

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
