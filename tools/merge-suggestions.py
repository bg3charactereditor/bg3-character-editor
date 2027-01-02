#!/usr/bin/env python3
"""Merge suggested picks (tests/BuildSuggestionExport output) into research builds.json, marked "suggested": true with a reason.
Usage: merge-suggestions.py <suggestions.json> <research builds.json>
Existing suggestions are replaced; picks the guide names are never touched."""
import json, sys
S = json.load(open(sys.argv[1])); P = sys.argv[2]
R = json.load(open(P))
n = 0
for b in R['builds']:
    sug = S.get(b['id'], [])
    for l in b['levelPlan']:
        l.pop('suggestedPicks', None); l.pop('suggestedAbilities', None); l.pop('suggestedReason', None)
        for s in [x for x in sug if x['level'] == l['level']]:
            if s['kind'] == 'ASI':
                l['suggestedAbilities'] = s['id'].split('|'); l['suggestedReason'] = s['reason']
            else:
                l.setdefault('suggestedPicks', []).append({'name': s['name'], 'id': s['id'], 'type': s['what'], 'suggested': True, 'reason': s['reason']})
            n += 1
json.dump(R, open(P, 'w'), ensure_ascii=False, indent=1)
print('merged', n, 'suggestions into', len(R['builds']), 'builds')
