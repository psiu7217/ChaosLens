"""Match PoE 2 exchange metadata paths to EE2 item ids using exact English names.
Usage: python tools/exchange_map.py PATH_TO_REPOE_BASE_ITEMS_JSON
"""
import gzip
import json
import sys
from pathlib import Path

data = Path(__file__).resolve().parents[1] / "data"
with gzip.open(data / "lexicon.gz", "rt", encoding="utf-8") as f:
    names, _ = json.load(f)
tags = {english: tag for english, category, tag, _ in names.values() if tag and category != "QuestItem"}
items = json.loads(Path(sys.argv[1]).read_text(encoding="utf-8-sig"))
result = {
    key: tags[item["name"]]
    for key, item in items.items()
    if item["name"] in tags
    and item["item_class"] not in {"QuestItem", "PinnacleKey_OLD", "ExpeditionLogbook"}
    and not key.endswith("Bench")
}
assert result["Metadata/Items/Expedition/Expedition2LogbookUhtred"] == "uhtreds-saga"
assert result["Metadata/Items/Gems/SkillGemUncut20"] == "uncut-skill-gem-20"
(data / "exchange-map.json").write_text(json.dumps(result, indent=2, sort_keys=True) + "\n", encoding="utf-8")
print(len(result), "paths,", len(set(result.values())), "different exchange items")
