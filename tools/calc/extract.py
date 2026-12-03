import re, json, sys
src = sys.argv[1]
W = {}
IDS = {}  # (name, weight) -> DCS CLSIDs, so a loadout read from DCS can be matched to a store
for m in re.finditer(r'^    (\w+) = \{"clsid": "((?:[^"\\]|\\.)*)", "name": "((?:[^"\\]|\\.)*)", "weight": ([\d.]+|None)', open(src+'/dcs/weapons_data.py').read(), re.M):
    W[m[1]] = (m[3].replace('\\"','"'), None if m[4]=='None' else float(m[4]))
    IDS.setdefault(W[m[1]], []).append(m[2])
def classes(path):
    txt = open(path).read()
    parts = re.split(r'^class (\w+)\((?:PlaneType|HelicopterType)\):\n', txt, flags=re.M)
    out = {}
    for i in range(1, len(parts), 2):
        name, body = parts[i], parts[i+1]
        fuel = re.search(r'^    fuel_max = ([\d.]+)', body, re.M)
        fly = re.search(r'^    flyable = True', body, re.M) is not None
        st = {}; cur = None
        for line in body.split('\n'):
            m = re.match(r'^    class Pylon(\d+):', line)
            if m: cur = int(m[1]); st.setdefault(cur, []); continue
            if line.lstrip().startswith('#') or not line.strip(): continue
            m = re.match(r'^        \w+ = \((\d+), Weapons\.(\w+)\)', line)
            if m and cur is not None:
                if m[2] in W and W[m[2]][1] is not None and W[m[2]][1] > 0 and W[m[2]] not in st[cur]: st[cur].append(W[m[2]])
                continue
            if re.match(r'^    \S', line): cur = None
        out[name] = dict(fuel=float(fuel[1]) if fuel else None, flyable=fly, stations=st)
    return out
C = {**classes(src+'/dcs/planes.py'), **classes(src+'/dcs/helicopters.py')}
if len(sys.argv) > 2 and sys.argv[2] == 'flyable':
    for k, v in C.items():
        if v['flyable']: print(k, v['fuel'], len(v['stations']))
    sys.exit()
MAP = json.loads(sys.argv[2])
res = {}
for our, cls in MAP.items():
    clist = cls if isinstance(cls, list) else [cls]
    base = C[clist[0]]
    stations = {}
    for c in clist:
        for n, items in C[c]['stations'].items():
            stations.setdefault(n, [])
            for it in items:
                if it not in stations[n]: stations[n].append(it)
    names = sorted({it for items in stations.values() for it in items}, key=lambda x: x[0].lower())
    idx = {it: i for i, it in enumerate(names)}
    res[our] = dict(fuelKg=base['fuel'], stores=[[n, round(w, 1), sorted(set(IDS[(n, w)]))] for n, w in names],
                    st=[[n, [idx[it] for it in stations[n]]] for n in sorted(stations) if stations[n]])
print(json.dumps(res, separators=(',', ':'), ensure_ascii=False))
