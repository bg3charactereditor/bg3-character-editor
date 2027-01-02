#!/usr/bin/env python3
"""Builds src/Bg3Editor.Core/BuildPresets.json (embedded in the app) from the build research file.

Usage: tools/gen-build-presets.py <research builds.json> [out.json]

What it does (no guessing):
- keeps each build's starting-class grouping and popularity rank;
- per level: class, subclass (id from the research), the guide's recommended feat, the Ability Improvement
  picks read from the guide's own text ("+2 Strength", "Wisdom +1 and Constitution +1"; the first option when
  the guide offers several), and every named pick (spells, cantrips, fighting styles, metamagic, invocations...);
- gear per act in the editor's gear-set shape (slot keys, library name, library slot), filled from the built-in
  item library; items that are placeholders, not in the library, on the editor's refused or story lists, or do
  not fit a slot are listed in gearLeftOut with the reason.
"""
import json, re, sys, os

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
src = sys.argv[1]
out = sys.argv[2] if len(sys.argv) > 2 else os.path.join(ROOT, 'src/Bg3Editor.Core/BuildPresets.json')
R = json.load(open(src, encoding='utf-8'))
LIB = json.load(open(os.path.join(ROOT, 'src/Bg3Editor.Core/BuiltInItemCatalog.json'), encoding='utf-8'))
by_template = {}
for it in LIB:
    by_template.setdefault(it['Template'].lower(), it)

ABIL = ['Strength', 'Dexterity', 'Constitution', 'Intelligence', 'Wisdom', 'Charisma']
ABBR = {a[:3].lower(): a for a in ABIL}
ABRX = r'(Strength|Dexterity|Constitution|Intelligence|Wisdom|Charisma|STR|DEX|CON|INT|WIS|CHA)\b'

def ability(word):
    w = word.lower()
    for a in ABIL:
        if a.lower() == w: return a
    return ABBR.get(w[:3])

def parse_asi(text):
    """The two Ability Improvement picks the guide names, or [] when it does not name exactly +2."""
    m = re.search(r'Ability (Score )?Improvement', text, re.I)
    if not m: return []
    seg = text[m.end():]
    seg = re.split(r'\s(?:or|OR)\s', seg)[0]
    picks = []
    for mm in re.finditer(r'(?:' + ABRX + r'\s*\+\s*([12]))|(?:\+\s*([12])\s*' + ABRX + r')', seg, re.I):
        if mm.group(1): a, n = ability(mm.group(1)), int(mm.group(2))
        else: a, n = ability(mm.group(4)), int(mm.group(3))
        if not a: return []
        picks += [a] * n
        if len(picks) >= 2: break
    return picks if len(picks) == 2 else []

SLOT_MAP = {
    'helmet': 'helmet', 'head': 'helmet', 'cloak': 'cloak', 'armor': 'armour', 'armour': 'armour', 'chest': 'armour',
    'armour / clothing': 'armour', 'gloves': 'gloves', 'boots': 'boots', 'amulet': 'amulet',
    'ring 1': 'ring1', 'ring 2': 'ring2', 'ring': 'ring', 'rings': 'ring',
    'melee main hand': 'meleeMain', 'main hand': 'meleeMain', 'melee (two-handed)': 'meleeMain', 'melee (one-handed)': 'meleeMain',
    'melee (one - handed)': 'meleeMain', 'melee': 'meleeMain', 'melee (main-hand)': 'meleeMain',
    'melee off hand': 'meleeOff', 'off hand': 'meleeOff', 'off-hand': 'meleeOff', 'melee (off-handed)': 'meleeOff',
    'melee (off-hand)': 'meleeOff', 'shield': 'meleeOff',
    'ranged': 'ranged', 'ranged main hand': 'ranged', 'ranged off hand': 'rangedOff',
}
LIB_TO_SLOT = {'Helmet': 'helmet', 'Cloak': 'cloak', 'Breast': 'armour', 'Gloves': 'gloves', 'Boots': 'boots', 'Amulet': 'amulet',
               'Ring': 'ring', 'Melee Main Weapon': 'meleeMain', 'Melee Offhand Weapon': 'meleeOff', 'Ranged Main Weapon': 'ranged'}
ALLOWED = {'helmet': ['Helmet'], 'cloak': ['Cloak'], 'armour': ['Breast'], 'gloves': ['Gloves'], 'boots': ['Boots'], 'amulet': ['Amulet'],
           'ring1': ['Ring'], 'ring2': ['Ring'], 'meleeMain': ['Melee Main Weapon'], 'meleeOff': ['Melee Offhand Weapon', 'Melee Main Weapon'],
           'ranged': ['Ranged Main Weapon'], 'rangedOff': ['Ranged Main Weapon']}
LABEL = {'helmet': 'Helmet', 'cloak': 'Cloak', 'armour': 'Armour / clothing', 'gloves': 'Gloves', 'boots': 'Boots', 'amulet': 'Amulet',
         'ring1': 'Ring 1', 'ring2': 'Ring 2', 'meleeMain': 'Melee main hand', 'meleeOff': 'Melee off hand', 'ranged': 'Ranged', 'rangedOff': 'Ranged off hand'}
ORDER = ['helmet', 'cloak', 'armour', 'gloves', 'boots', 'amulet', 'ring1', 'ring2', 'meleeMain', 'meleeOff', 'ranged', 'rangedOff']
# Same lists as GearSetCatalog (refused on purpose, story items).
REFUSED = {"arcane harpoon arrow", "wand of fireballs", "broken wand of fireballs", "crooked wand of fireballs",
           "cultist brand", "scalpel", "bibberbang spore pouch", "pacifying spore pouch", "ubiquity key"}
STORY = {"disintegrating night walkers", "guiding light", "torch of revocation", "deathstalker mantle", "the deathstalker mantle"}

def gear_item(x, slot, lib):
    g = {'slot': slot, 'slotLabel': LABEL[slot], 'gameName': x['name'], 'libraryName': lib['DisplayName'], 'template': lib['Template'],
         'stats': lib['Stats'], 'librarySlot': lib.get('Slot', ''), 'proficiencyGroup': lib.get('ProficiencyGroup', ''),
         'armorType': lib.get('ArmorType', ''), 'rarity': lib.get('Rarity', ''), 'amount': 1}
    if lib.get('Shield') == 'Yes': g['shield'] = True
    return g

def lookup(x):
    if x.get('generic') or not x.get('template'):
        return None, 'a placeholder in the guide ("' + x['name'] + '"), not a specific item'
    lib = by_template.get(x['template'].lower())
    if not lib: return None, 'not in the editor\'s item library'
    if lib['Stats'] != x.get('stats'): return None, 'the item\'s stats do not match the library'
    n = (lib['DisplayName'] or '').lower(); gn = x['name'].lower()
    if n in REFUSED or gn in REFUSED: return None, 'on the editor\'s refused list'
    if n in STORY or gn in STORY: return None, 'a story item the editor leaves out'
    if 'DONOTUSE' in (lib['Stats'] + lib['DisplayName']).upper(): return None, 'a DONOTUSE entry'
    return lib, ''

def convert_gear(acts):
    sets, left = [], []
    for ai, key in enumerate(['act1', 'act2', 'act3'], 1):
        slots = {}
        for x in acts.get(key, []):
            lib, why = lookup(x)
            if not lib:
                left.append({'act': ai, 'name': x['name'], 'reason': why}); continue
            raw = (x.get('slot') or '').strip().lower()
            slot = SLOT_MAP.get(raw) if raw else LIB_TO_SLOT.get(lib.get('Slot', ''))
            if raw and slot is None:
                left.append({'act': ai, 'name': x['name'], 'reason': 'slot "' + x['slot'] + '" is not an equipment slot'}); continue
            if slot is None:
                left.append({'act': ai, 'name': x['name'], 'reason': 'not an equippable item (library slot ' + (lib.get('Slot') or 'none') + ')'}); continue
            if slot == 'ring': slot = 'ring1' if 'ring1' not in slots else 'ring2'
            if slot == 'meleeMain' and lib.get('Slot') == 'Melee Offhand Weapon' or lib.get('Shield') == 'Yes': slot = 'meleeOff'
            if lib.get('Slot', '') not in ALLOWED[slot]:
                # a weapon listed under the wrong hand: use the library's own slot when that is free
                alt = LIB_TO_SLOT.get(lib.get('Slot', ''))
                if alt == 'ring': alt = 'ring1' if 'ring1' not in slots else 'ring2'
                if alt and alt in ALLOWED and lib.get('Slot', '') in ALLOWED[alt]: slot = alt
                else:
                    left.append({'act': ai, 'name': x['name'], 'reason': 'does not fit the ' + LABEL.get(slot, slot) + ' slot'}); continue
            g = gear_item(x, slot, lib)
            alts = []
            for a in x.get('alternatives', []) or []:
                alib, _ = lookup(a)
                if alib and alib.get('Slot', '') in ALLOWED[slot] and not (slot == 'meleeOff' and False):
                    alts.append(gear_item(a, slot, alib))
            if alts: g['alternatives'] = alts[:4]
            if slot in slots:
                top = slots[slot]
                al = top.setdefault('alternatives', [])
                if len(al) < 4 and all(o['template'] != g['template'] for o in [top] + al):
                    g.pop('alternatives', None); al.append(g)
                else:
                    left.append({'act': ai, 'name': x['name'], 'reason': LABEL[slot] + ' already has the guide\'s first pick'})
                continue
            slots[slot] = g
        items = [slots[s] for s in ORDER if s in slots]
        for it in items:
            if not it.get('alternatives'): it.pop('alternatives', None)
        sets.append({'stage': ['early', 'mid', 'late'][ai - 1], 'stageLabel': R['gearActs'][key], 'act': ai,
                     'suggestedLevel': [5, 8, 12][ai - 1], 'levelSplit': '', 'items': items,
                     'emptySlots': [s for s in ORDER if s not in slots], 'optionalConsumables': []})
    return sets, left

def tokens(level):
    out = []
    for s in level.get('spellsAndFeatures', []):
        out.append({'name': s['name'], 'id': s.get('spellId') or '', 'type': 'Spell or feature'})
    for o in level.get('otherPicks', []):
        for part in re.split(r'\s*,\s*', o['choice']):
            part = part.strip()
            part = re.sub(r'^(Metamagic|Invocation|Eldritch Invocation)\s*:\s*', '', part, flags=re.I)
            if part: out.append({'name': part, 'id': '', 'type': o['type']})
    return out

def bonus(v):
    return int(str(v).replace('+', '').strip())

builds = []
for b in R['builds']:
    levels = []
    for l in b['levelPlan']:
        e = {'level': l['level'], 'class': l['class'], 'classId': l['classId'], 'text': l.get('sourceText', '')}
        if l.get('subclass'):
            sc = b['subclasses'].get(l['class'])
            e['subclass'] = l['subclass']
            if sc: e['subclassId'] = sc['classId']; e['subclass'] = sc['name']
        fs = l.get('feats', [])
        if fs:
            rec = next((f for f in fs if f.get('recommended')), fs[0])
            e['feat'] = {'name': rec['name'], 'id': rec['featId']}
            others = [f['name'] for f in fs if f is not rec]
            if others: e['featAlternatives'] = others
            if rec['featId'] == 'd215b9ad-9753-4d74-8ff9-24bf1dce53d6':
                e['abilities'] = parse_asi(l.get('sourceText', ''))
        t = tokens(l)
        # Picks the guide does not name, filled in as suggestions (marked suggested, with the reason).
        for s in l.get('suggestedPicks', []):
            t.append({'name': s['name'], 'id': s.get('id', ''), 'type': s.get('type', ''), 'suggested': True, 'reason': s.get('reason', '')})
        if t: e['picks'] = t
        if l.get('suggestedAbilities'):
            e['suggestedAbilities'] = l['suggestedAbilities']; e['suggestedReason'] = l.get('suggestedReason', '')
        if l.get('respecNote'): e['respecNote'] = l['respecNote']
        levels.append(e)
    split = ' / '.join(f"{c} {n}" + (f" ({b['subclasses'][c]['name']})" if c in b['subclasses'] else '') for c, n in b['classSplit'].items())
    feats = []
    for e in levels:
        if 'feat' in e and e['feat']['name'] not in feats and e['feat']['name'] != 'Ability Improvement': feats.append(e['feat']['name'])
    desc = split + (('; feats: ' + ', '.join(feats)) if feats else '')
    ab = b['abilityScores']
    gear, left = convert_gear(b['gear'])
    builds.append({
        'id': b['id'], 'name': b['name'], 'startingClass': b['startingClass'], 'startingClassId': b['startingClassId'],
        'rank': b['popularityRank'], 'description': desc, 'popularityNote': b['popularityNote'],
        'classSplit': [{'class': c, 'levels': n} for c, n in b['classSplit'].items()],
        'subclasses': {c: {'name': v['name'], 'id': v['classId']} for c, v in b['subclasses'].items()},
        'race': b['race'], 'background': b.get('background') or '', 'backgroundId': b.get('backgroundId') or '',
        'pointBuy': {a: (ab.get('suggestedPointBuy') or ab['pointBuy'])[a] for a in ABIL},
        'racialBonus': {a: bonus(v) for a, v in (ab.get('suggestedRacialBonus') or ab.get('racialBonus', {})).items()},
        'pointBuySuggested': ab.get('suggestedPointBuyReason', ''),
        'racialBonusInferred': bool(ab.get('racialBonusInferred')),
        'skills': b.get('skills', []), 'expertise': b.get('expertise', []),
        'level1ClassIfRespec': b.get('level1ClassIfGuideRespecApplied') or '',
        'notes': [x for x in [b.get('startingClassNote'), b.get('levelPlanNote'), b.get('knownAs')] if x],
        'levels': levels, 'gearSets': gear, 'gearLeftOut': left, 'sources': b.get('sources', [])})

doc = {'schemaVersion': 1, 'title': R['title'], 'generated': R['generated'],
       'note': 'Generated by tools/gen-build-presets.py from the build research (research/builds/builds.json). Credits: docs/BUILD-PRESETS.md.',
       'builds': builds}
json.dump(doc, open(out, 'w', encoding='utf-8'), ensure_ascii=False, separators=(',', ':'))
asi = [(b['id'], e['level'], e['text'][:80]) for b in builds for e in b['levels'] if 'abilities' in e and not e['abilities']]
print(len(builds), 'builds;', os.path.getsize(out), 'bytes; unparsed ASI:', len(asi))
for a in asi: print('  ', a)
print('gear left out:', sum(len(b['gearLeftOut']) for b in builds), '; kept items:', sum(len(s['items']) for b in builds for s in b['gearSets']))
