# Builds KittyKart/Data/fish.csv from GatherBuddy Reborn's fish data (Apache-2.0).
# python fish.py <GatherBuddyReborn folder> <output csv>
import glob, re, sys
fish = {}
for path in sorted(glob.glob(sys.argv[1] + "/GatherBuddy.GameData/Data/Fish/Data[0-9]*.cs")):
    text = open(path, encoding="utf-8-sig").read()
    for m in re.finditer(r"data\.Apply\((\d+),[^)]*\)([^;]*);", text):
        body = re.sub(r"//[^\n]*", "", m[2])
        num = lambda name: [int(x) for x in re.findall(r"\d+", (re.search(r"\." + name + r"\(([^;]*?)\)\s*(?:\.|$)", body, re.S) or [0, ""])[1])]
        fish[int(m[1])] = dict(
            bait=num("Bait")[:1], mooch=num("Mooch"),
            predators=[int(x) for x in re.findall(r"\((\d+),\s*\d+\)", body)] if ".Predators(" in body else [],
            kind="spear" if ".Spear(" in body else "away" if re.search(r"\.(Ocean|OceanType|Mission|Points)\(", body) else "rod",
            timed=bool(re.search(r"\.(Time|Weather|Transition)\(", body)))

def first_bait(i, seen=()):
    """Follows mooching back to the bait that starts it."""
    f = fish.get(i)
    if not f or i in seen: return 0
    start = (f["mooch"] or f["bait"] or [0])[0]
    return first_bait(start, (*seen, i)) if start in fish else start

rows = []
for i, f in sorted(fish.items()):
    baits = [] if f["kind"] == "spear" else sorted({b for b in map(first_bait, [i, *(p for p in f["predators"] if fish.get(p, {}).get("kind") != "spear")]) if b})
    rows.append(f'{i},{f["kind"]},{int(f["timed"])},{";".join(map(str, baits))}')
open(sys.argv[2], "w", newline="\n").write("item,kind,timed,baits\n" + "\n".join(rows) + "\n")
print(len(rows), "fish;", sum(1 for r in rows if ",rod," in r and r.endswith(",")), "rod fish without bait")
