"""Build the RU/EN dictionary from Exiled Exchange 2. Usage: python tools/dictionary.py PATH_TO_EE"""
import sys, gzip, json
from pathlib import Path
src = Path(sys.argv[1]) / 'renderer/public/data'
def lines(name, lang="ru"):
    with (src / lang / (name + ".ndjson")).open(encoding="utf-8-sig") as file:
        for line in file:
            if line.strip():
                yield json.loads(line)

items, mods = {}, {}
for lang in ("ru", "en"):
    for row in lines("items", lang):
        name, eng = row.get("name"), row.get("refName")
        if not eng or not name:
            continue
        category = row.get("craftable", {}).get("category", "")
        items.setdefault(name, [eng, category, row.get("tradeTag",""), row.get('unique',{}).get("base","")])
    for row in lines("stats", lang):
        for stat in reversed(row.get("stats", [row])):
            ids = (stat.get("trade") or {}).get("ids") or {}
            ref = stat.get("ref","").lower()
            if not ref or not any(k in ids for k in ("explicit","implicit","crafted","desecrated","fractured","rune","skill")):
                continue
            for match in stat.get('matchers',[]):
                key = match.get("string","").strip().lower().replace("ё","е")
                if not key or match.get("negate") or "\n" in key:
                    continue
                mods.setdefault(key, [ref, (ids.get("explicit") or ids.get("skill") or [""])[0]])
for key in list(mods):
    if mods[key][0] == "#% increased rarity of items found in map" and "мап" not in key and "карт" not in key and "map" not in key:
        mods[key] = ["#% increased rarity of items found","explicit.stat_3917489142"]
data = json.dumps([items, mods], separators=(',',':'), ensure_ascii=False).encode()
(Path(__file__).resolve().parents[1]/"data/lexicon.gz").write_bytes(gzip.compress(data, mtime=0))
print(len(items), 'names,',len(mods),'mod templates')
