import json, sys, re
idx = json.load(open("/tmp/cv_index.json"))
ROOTS = ["Plane", "Helicopter", "Tank", "Car", "Ship", "StaticWeapon", "CAManBase", "UAV", "Wheeled_APC_F", "Tank_F"]
def chain(n):
    out = []; seen = set()
    while n and n.lower() in idx and n.lower() not in seen:
        seen.add(n.lower()); out.append(idx[n.lower()]["name"]); n = idx[n.lower()].get("parent", "")
    if n: out.append(n)
    return out
def kind(n):
    c = [x.lower() for x in chain(n)]
    for k in ["caManBase","staticweapon","plane","helicopter","ship","tank","wheeled_apc_f","car"]:
        if k.lower() in c: return k.lower()
    return None
def scope(n):
    for x in chain(n):
        e = idx.get(x.lower(), {})
        if "scope" in e: return e["scope"]
    return 0
def prop(n, k):
    for x in chain(n):
        e = idx.get(x.lower(), {})
        if k in e: return e[k]
    return None
if __name__ == "__main__":
    pat = re.compile(sys.argv[1], re.I)
    kinds = sys.argv[2].split(",") if len(sys.argv) > 2 else None
    for k, e in sorted(idx.items()):
        if not pat.search(e["name"]) and not pat.search(str(e.get("displayName",""))): continue
        if scope(e["name"]) != 2: continue
        kd = kind(e["name"])
        if kinds and kd not in kinds: continue
        print(f'{e["name"]:42s} {str(kd):10s} side={prop(e["name"],"side")} fac={prop(e["name"],"faction")} | {prop(e["name"],"displayName")} | {e["src"][0]}')
