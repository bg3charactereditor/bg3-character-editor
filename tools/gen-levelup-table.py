#!/usr/bin/env python3
"""Generates src/Bg3Editor.Core/LevelUpTable.json (the built-in level-up table) from the game's data files.
Input: an extract of the game's Progressions, ClassDescriptions, SpellLists, PassiveLists, SkillLists, EquipmentLists, AbilityLists,
Feats and CharacterCreationPassiveAppearances (.lsx) for the modules
Shared, SharedDev, Gustav, GustavDev and GustavX (later modules override earlier ones by UUID), by default
revisions/unlock-refused/ref-game (revisions/level-up-choices/ref/game plus the skill, equipment and appearance files). The editor never reads game files at run time for this table."""
import re, json, os, sys
G = sys.argv[1] if len(sys.argv) > 1 else 'ref-game/'
OUT = sys.argv[2] if len(sys.argv) > 2 else os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'src', 'Bg3Editor.Core', 'LevelUpTable.json')
order = ['Shared__Public_Shared_', 'Shared__Public_SharedDev_', 'Gustav__Public_Gustav_', 'Gustav__Public_GustavDev_', 'GustavX__Public_GustavX_']

def attrs(n):
    a = {}
    for k, v in re.findall(r'<attribute id="(\w+)" type="\w+" value="([^"]*)"', n):
        a.setdefault(k, v)
    return a

def nodes(kind, nid):
    out = {}
    for o in order:
        fn = G + o + kind + '.lsx'
        if not os.path.exists(fn): continue
        t = open(fn, encoding='utf-8').read()
        # Attributes of the node come before its children, so cut each node at its first child or close.
        for m in re.finditer(r'<node id="%s">(.*?)(?:<children>|</node>)' % nid, t, re.S):
            a = attrs(m.group(1)); a['_src'] = o.rstrip('_')
            out[a['UUID'].lower()] = a
    return out

P = nodes('Progressions_Progressions', 'Progression')
C = nodes('ClassDescriptions_ClassDescriptions', 'ClassDescription')
S = nodes('Lists_SpellLists', 'SpellList')
PL = nodes('Lists_PassiveLists', 'PassiveList')
SK = nodes('Lists_SkillLists', 'SkillList')
EQ = nodes('Lists_EquipmentLists', 'EquipmentList')
AB = nodes('Lists_AbilityLists', 'AbilityList')
FE = nodes('Feats_Feats', 'Feat')

def appearances():
    """Passives that put an accessory on the character (CharacterCreationPassiveAppearances): the game stores the
    chosen accessory set's UUID at @48 of the level record (default: the first set listed for the character's race)."""
    out = {}
    for o in order:
        fn = G + o + 'CharacterCreation_CharacterCreationPassiveAppearances.lsx'
        if not os.path.exists(fn): continue
        t = open(fn, encoding='utf-8').read()
        for m in re.finditer(r'<node id="CharacterCreationPassiveAppearance">(.*?)\n                </node>', t, re.S):
            b = m.group(1)
            a = attrs(b.split('<children>')[0])
            acc = re.findall(r'<node id="AccessorySetUUIDs">\s*<attribute id="Object" type="guid" value="([^"]+)"', b)
            mats = 'MaterialUUIDs' in b
            out.setdefault(a['Passive'], []).append({'race': a.get('RaceUUID', '').lower(), 'accessorySets': [x.lower() for x in acc], 'materials': mats})
    return out
AP = appearances()

def split_args(s):
    return [x.strip() for x in s.split(',')]

def selectors(text):
    out = []
    for part in (text or '').split(';'):
        part = part.strip()
        if not part: continue
        m = re.match(r'(\w+)\((.*)\)\s*$', part)
        if not m: raise SystemExit('cannot parse selector ' + part)
        fn, args = m.group(1), split_args(m.group(2))
        if fn == 'AddSpells': continue  # no selector record: the game adds these spells itself
        s = {'fn': fn, 'list': args[0].lower(), 'raw': part}
        if fn == 'SelectSpells':
            s['count'] = int(args[1]); s['swap'] = int(args[2]) if len(args) > 2 and args[2] else 0
            s['id'] = args[3] if len(args) > 3 else None
            s['prepared'] = 'AlwaysPrepared' in args[4:]
            s['resource'] = args[5] if len(args) > 5 and args[5] else ''
            s['cooldown'] = args[7] if len(args) > 7 else ''
        elif fn in ('SelectPassives', 'ReplacePassives'):
            s['count'] = int(args[1]); s['id'] = args[2] if len(args) > 2 else ''
        elif fn in ('SelectSkills', 'SelectSkillsExpertise'):
            s['count'] = int(args[1]); s['flag'] = args[2] if len(args) > 2 else ''
        elif fn == 'SelectEquipment':
            s['count'] = int(args[1]); s['id'] = args[2] if len(args) > 2 else ''
        elif fn == 'SelectAbilities':
            # SelectAbilities(list, picks, max per ability, selector id): Ability Improvement (b9149c8e,2,2,FeatASI),
            # Athlete (499230af,1,1,LightlyArmoredASI).
            s['count'] = int(args[1]); s['max'] = int(args[2]) if len(args) > 2 and args[2] else 1
            s['id'] = args[3] if len(args) > 3 else ''
        elif fn == 'SelectAbilityBonus':
            s['count'] = int(args[2]) if len(args) > 2 else 0; s['id'] = args[1] if len(args) > 1 else ''
        else:
            s['count'] = int(args[1]) if len(args) > 1 and args[1].isdigit() else 0
        out.append(s)
    return out

SUBCLASS_LEVEL = {'Barbarian': 3, 'Bard': 3, 'Cleric': 1, 'Druid': 2, 'Fighter': 3, 'Monk': 3, 'Paladin': 1, 'Ranger': 3,
                  'Rogue': 3, 'Sorcerer': 1, 'Warlock': 1, 'Wizard': 2}
classes, subclasses, tables = [], [], {}
for c in C.values():
    t = c['ProgressionTableUUID'].lower()
    rows = []
    for p in P.values():
        if p.get('TableUUID', '').lower() != t or 'Level' not in p: continue
        rows.append({'level': int(p['Level']), 'multiclass': p.get('IsMulticlass') == 'true',
                     'improvement': p.get('AllowImprovement') == 'true', 'name': p.get('Name', ''),
                     'selectors': selectors(p.get('Selectors')), 'uuid': p['UUID'].lower(),
                     'proficiencies': sorted(set(re.findall(r'Proficiency\((LightArmor|MediumArmor|HeavyArmor|Shields)\)', p.get('Boosts', ''))))})
    rows.sort(key=lambda r: (r['level'], r['multiclass'], r['uuid']))
    entry = {'id': c['UUID'].lower(), 'name': c['Name'], 'module': c['_src'], 'rows': rows}
    if c.get('ParentGuid'):
        entry['parent'] = c['ParentGuid'].lower(); subclasses.append(entry)
    else:
        entry['subclassLevel'] = SUBCLASS_LEVEL[c['Name']]; classes.append(entry)
# Feats (Feats.lsx): the selectors a feat asks for (owner type 5 on the level record), its requirements and the
# armour proficiency its passive gives (Lightly/Moderately/Heavily Armoured).
FEAT_PROF = {'LightlyArmored': ['LightArmor'], 'ModeratelyArmored': ['MediumArmor', 'Shields'], 'HeavilyArmored': ['HeavyArmor']}
feats = []
for f in FE.values():
    req = f.get('Requirements', '').replace('&apos;', "'")
    feats.append({'id': f['UUID'].lower(), 'name': f['Name'], 'selectors': selectors(f.get('Selectors')),
                  'requirements': [x.strip() for x in req.split(';') if x.strip()], 'multiple': f.get('CanBeTakenMultipleTimes') == 'true',
                  'proficiencies': FEAT_PROF.get(f['Name'], [])})
feats.sort(key=lambda e: e['name'])
used = set()
for e in classes + subclasses:
    for r in e['rows']:
        for s in r['selectors']: used.add(s['list'])
for f in feats:
    for s in f['selectors']: used.add(s['list'])
lists = {}
for k in sorted(used):
    if k in S: lists[k] = {'kind': 'spell', 'name': S[k].get('Comment') or S[k].get('Name', ''), 'items': [x for x in re.split('[;,]', S[k].get('Spells', '')) if x]}
    elif k in SK: lists[k] = {'kind': 'skill', 'name': SK[k].get('Name', ''), 'items': [x.strip() for x in re.split('[;,]', SK[k].get('Skills', '')) if x.strip()]}
    elif k in EQ: lists[k] = {'kind': 'equipment', 'name': EQ[k].get('Name', ''), 'items': [x.strip() for x in re.split('[;,]', EQ[k].get('Items', '')) if x.strip()]}
    elif k in AB: lists[k] = {'kind': 'ability', 'name': AB[k].get('Name', ''), 'items': [x.strip() for x in re.split('[;,]', AB[k].get('Abilities', '')) if x.strip()]}
    elif k in PL: lists[k] = {'kind': 'passive', 'name': PL[k].get('Comment') or PL[k].get('Name', ''), 'items': [x for x in re.split('[;,]', PL[k].get('Passives', '')) if x]}
classes.sort(key=lambda e: e['name']); subclasses.sort(key=lambda e: (e['parent'], e['name']))
doc = {'source': 'BG3 game data (Progressions, ClassDescriptions, SpellLists, PassiveLists, SkillLists, EquipmentLists, CharacterCreationPassiveAppearances, AbilityLists, Feats; modules ' + ', '.join(o.rstrip('_') for o in order) + '); generated by tools/gen-levelup-table.py',
       'classes': classes, 'subclasses': subclasses, 'lists': lists, 'appearances': AP, 'feats': feats}
json.dump(doc, open(OUT, 'w'), indent=1, sort_keys=False)
print('feats', len(feats), 'classes', len(classes), 'subclasses', len(subclasses), 'lists', len(lists), 'missing lists', sorted(used - set(lists)))
