"""Merge every extracted config into one CfgVehicles index: class -> (parent, scope, side, displayName, faction, simulation, source)."""
import os, sys, json, re, glob
sys.path.insert(0, os.path.dirname(__file__))
import derap

def lzss(data, size):
    out = bytearray(); i = 0
    while len(out) < size and i < len(data):
        flags = data[i]; i += 1
        for bit in range(8):
            if len(out) >= size: break
            if i >= len(data): break
            if flags & (1 << bit):
                out.append(data[i]); i += 1
            else:
                if i + 1 >= len(data): break
                b1, b2 = data[i], data[i + 1]; i += 2
                rpos = len(out) - (b1 | ((b2 & 0xF0) << 4))
                rlen = (b2 & 0x0F) + 3
                for k in range(rlen):
                    p = rpos + k
                    out.append(out[p] if 0 <= p < len(out) else 0x20)
    return bytes(out)

def cpp_vehicles(txt):
    """Crude config.cpp reader: direct children of class CfgVehicles with a few properties."""
    txt = re.sub(r"//[^\n]*", "", txt); txt = re.sub(r"/\*.*?\*/", "", txt, flags=re.S)
    out = {}; depth = 0; cv_depth = None; cur = None
    for tok in re.finditer(r'class\s+(\w+)\s*(?::\s*(\w+))?\s*(\{|;)|\{|\}|(\w+)\s*=\s*("(?:[^"]|"")*"|[^;]+);', txt):
        t = tok.group(0)
        if t.startswith("class"):
            if tok.group(3) == "{":
                depth += 1
                if tok.group(1).lower() == "cfgvehicles" and depth == 1: cv_depth = 1
                elif cv_depth is not None and depth == cv_depth + 1:
                    cur = out.setdefault(tok.group(1), {"name": tok.group(1)})
                    if tok.group(2): cur["parent"] = tok.group(2)
        elif t == "{": depth += 1
        elif t == "}":
            depth -= 1
            if cv_depth is not None and depth == cv_depth: cur = None
            if cv_depth is not None and depth < cv_depth: cv_depth = None
        elif cur is not None and cv_depth is not None and depth == cv_depth + 1:
            k, v = tok.group(4), tok.group(5).strip()
            if k in ("scope", "side", "displayName", "faction", "simulation", "vehicleClass", "editorSubcategory"):
                v = v.strip('"')
                cur[k] = int(v) if v.lstrip("-").isdigit() else v
    return out

src = sys.argv[1]
idx = {}
errs = []
for fn in sorted(os.listdir(src)):
    path = os.path.join(src, fn)
    if "__" not in fn: continue
    tag = fn.split("__")[0]; pbo = fn.split("__")[1].split(".")[0]
    data = open(path, "rb").read()
    if fn.endswith(".lzss"):
        size = int(fn.split(".")[-3]); data = lzss(data, size)
    if fn.endswith(".lzss") and not (data[:4] == b"\0raP" or b"class" in data[:4000]):
        errs.append(fn + " (lzss failed)"); continue
    if data[:4] != b"\0raP":
        txt = data.decode("utf-8", "replace")
        n = 0
        for name, c in cpp_vehicles(txt).items():
            e = idx.setdefault(name.lower(), {"name": name}); e.update(c); e.setdefault("src", []).append(f"{tag}/{pbo}(cpp)"); n += 1
        continue
    try:
        cfg = derap.read(data)
    except Exception as e:
        errs.append(f"{fn} {e!r}"); continue
    cv = next((v for k, v in cfg.items() if k.lower() == "cfgvehicles"), None)
    if not isinstance(cv, dict): continue
    for name, c in cv.items():
        if name.startswith("__") or not isinstance(c, dict) or c.get("__extern__"): continue
        e = idx.setdefault(name.lower(), {"name": name})
        if c.get("__parent__"): e["parent"] = c["__parent__"]
        for k in ("scope", "side", "displayName", "faction", "simulation", "vehicleClass", "editorSubcategory", "model", "crew"):
            if k in c: e[k] = c[k]
        e.setdefault("src", []).append(f"{tag}/{pbo}")
json.dump(idx, open(sys.argv[2], "w"))
print(len(idx), "classes;", len(errs), "errors")
print("\n".join(errs[:40]))
