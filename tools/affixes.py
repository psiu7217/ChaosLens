"""Build the compact natural affix catalogue for English and Russian clips.
python tools/affixes.py PATH_TO_REPOE_DATA  (mods.json and base_items.json)
"""
import gzip
import json
import re
import sys
from collections import defaultdict
from pathlib import Path

src, data = Path(sys.argv[1]), Path(__file__).resolve().parents[1] / 'data'
bases, mods = (json.loads((src / f'{name}.json').read_text('utf-8-sig')) for name in ('base_items', 'mods'))
items, lex = json.loads(gzip.decompress((data / 'lexicon.gz').read_bytes()))
num = re.compile(r'\((\d+(?:\.\d+)?)-(\d+(?:\.\d+)?)\)|(\d+(?:\.\d+)?)')
armour = {'Body Armour', 'Boots', 'Gloves', 'Helmet', 'Shield', 'Targe', 'CrestShield', 'Buckler', 'Focus'}
weapon = {'Bow', 'Crossbow', 'Warstaff', 'Dagger', 'Talisman', 'Spear', 'TrapTool', 'Flail', 'Wand', 'Sceptre', 'Staff'}


def stat(text, category):
    text = re.sub(r'\[(?:[^\[\]|]*\|)?([^\[\]]+)\]', r'\1', text.lower().strip())
    values = [[float(m[1] or m[3]), float(m[2] or m[3])] for m in num.finditer(text)]
    key = num.sub('#', text).replace('+#', '#')
    scope = 'armour' if category in armour else 'weapon' if category in weapon or 'Hand ' in category else None
    match = lex.get(category.lower() + '|' + key) or (scope and lex.get(scope + '|' + key)) or lex.get(key)
    if not match or not match[1].startswith('explicit.'):
        return None
    return dict(Key=match[0].replace('+#', '#'), Bounds=values)


# Trade identifies 30–34% spell damage (Glyphic) as P1 even on ilvl 82
# jewellery. Do not shift every tier for the unused Runic record.
natural = [m for key, m in mods.items() if key != 'SpellDamageRing8'
           and m['domain'] == 'item' and m['generation_type'] in ('prefix', 'suffix')
           and m.get('text') and not m.get('is_essence_only') and any(w['weight'] for w in m['spawn_weights'])]
pools, by_base, compiled = [], {}, {}
for base in bases.values():
    name = base['name']
    if name not in items:
        continue
    category = items[name][1]
    if category not in armour | weapon | {'Amulet', 'Belt', 'Ring', 'Quiver'} and 'Hand ' not in category:
        continue
    tags = set(base.get('tags') or [])
    # Genesis jewellery can roll caster and minion families. Explicit
    # exclusions in spawn_weights still take priority over the tree tag.
    if category in {'Ring', 'Amulet', 'Belt'}:
        tags.update(('genesis_tree_caster', 'genesis_tree_minion'))
    allowed = tuple(i for i, m in enumerate(natural)
                    if next((w['weight'] for w in m['spawn_weights'] if w['tag'] in tags), 0) > 0)
    if not allowed:
        continue
    signature = (category, allowed)
    if signature not in compiled:
        families = defaultdict(list)
        for i in allowed:
            mod = natural[i]
            lines = [stat(t, category) for t in mod['text'].splitlines()]
            if not all(lines) or len(mod['groups']) != 1:
                continue
            family = (mod['groups'][0], mod['generation_type'], tuple(sorted(line['Key'] for line in lines)))
            families[family].append((mod['required_level'], lines))
        entries = []
        for (group, side, _), versions in families.items():
            levels = sorted({v[0] for v in versions}, reverse=True)
            for level, lines in versions:
                entries.append(dict(Group=group, Prefix=side == 'prefix', Level=level,
                                    Tier=levels.index(level)+1, Lines=lines))
        compiled[signature] = len(pools)
        pools.append(entries)
    by_base[name.lower()] = compiled[signature]
raw = json.dumps(dict(Bases=by_base, Pools=pools), separators=(',', ':'), ensure_ascii=False).encode()
(data / 'affixes.gz').write_bytes(gzip.compress(raw, mtime=0))
print(len(by_base), 'bases,', len(pools), 'pools,', sum(map(len, pools)), 'records')
