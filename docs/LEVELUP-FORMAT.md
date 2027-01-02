# How Baldur's Gate 3 stores a level-up (1.3.0-dev level-up choices)

Working label: 1.3.0-dev levelup. Not released.

## Evidence
- Real before/after pair: Forest save forest-3h19m (Karlach level 1, offered 3) and the same save after Karlach was levelled to 3 in the game (forest-3h19m-v2; forest-v2b is identical). The game chose Barbarian 2, then Barbarian 3 with Path of the Berserker.
- Round 2, reference saves (new campaign, Lolth-Sworn Drow Wizard, Acolyte; copied read-only):
  - Ref 1 start; Ref 2 before level 2 (experience 300 set with the editor); Ref 3 after the game's Wizard 2 level-up (Evocation School, spells Burning Hands and Chromatic Orb, prepared 5/5); Ref 4 after the game's Fighter 1 multiclass level (Duelling).
  - Ref 2 to Ref 3 and Ref 3 to Ref 4 were diffed table by table.
- Survey of 23 game-made saves: 748 level records, 275 different shapes. Used to list which class levels the game writes with no extra choices.

## Layout (Globals.lsf, NewAge character data)
- `game.progression.v3.LevelUpComponent` (owned, 16 bytes): start and end of a list of 8-byte pointers, one per character level, in order.
- `game.character_creation.v3.LevelUpComponent`: a second, identical list with its own rows (origins and custom characters both have it).
- Each pointer leads to a 96-byte `game.character_creation.v3.LevelUpComponentData` row:
  - @0 class GUID
  - @16 subclass GUID (only on the level where the subclass was picked)
  - @32 feat GUID (feat levels only)
  - @48 GUID set on level 1 only, zero after that
  - @64 pointer to a 16-byte `LevelUpComponentAbilities` row (start/end of 28 zero bytes; all 748 records seen are zero)
  - @72 pointer to a 112-byte `LevelUpComponentSelectors` row (7 start/end pairs: ability, ability bonus, skill, expertise, spell, passive, equipment; all FF when empty)
  - @80 start/end pair. Usually FF. On the newest progression-copy record after a level-up that prepared spells, the game keeps a list of pointers to the prepared spells' MetaId rows there (5 in Ref 3). The next level-up clears it back to FF (Ref 4). The creation copy always has FF.
- `game.stats.v0.ClassesComponent`: 40-byte entries (class GUID, subclass GUID, level; bytes 36-39 unused). A multiclass appends an entry (Ref 4: Wizard 2 Evocation, Fighter 1).
- `game.stats.v0.LevelComponent` (level), `game.experience.v0.AvailableLevelComponent` (offered level), `game.experience.v0.CanLevelUpComponent` (the "level up" marker).
- SaveInfo.json "Active Party": Level and Classes (Main, Sub) for each character.
- Hit points, spellbook, passives, boosts and class resources change too after a real level-up. The editor does not write those; the game is expected to rebuild them from the records on load (needs the in-game check).

## Spell and passive picks (round 2)
Selector slot 4 (spells) and slot 5 (passives) of a `LevelUpComponentSelectors` row point to a side array of 8-byte pointers, one per selector:
- `game.character_creation.v2.SpellSelector` / `game.character_creation.v2.PassiveSelector` (56 bytes): @0 pointer to a BaseSelector row, @8 list GUID (SpellList / PassiveList), @24/@32 start/end of the picked ids (StringViewAddSlot rows), @40 16 bytes FF (replaced spells, empty).
- `game.character_creation.v2.BaseSelector` (32 bytes): @0 pointer to a SelectorMeta row, @8 u32 0, @16/@24 string pointer and length of the selector id (" " for the Evocation spells, "FightingStyle" for the fighting style).
- `game.character_creation.v1.SelectorMeta` (48 bytes): @0 pointer to an `ESelectorOwnerType` row (3 = class progression, 4 = subclass progression), @8 owner GUID (the class or subclass), @40 u32 class level, @44 1 on a class-owned selector (type 3) whenever that class is not the character's first class, on every level of it (see "Second-class marker" below).
- `game.character_creation.v1.StringViewAddSlot` (16 bytes): pointer and length into a shared string pool (ids are not null-terminated), 4 zero bytes.
- Ref 3 level 2: owner Evocation School (type 4, level 2), list 11f331b0-e8b7-473b-9d1f-19e8e4178d7d, ids Zone_BurningHands and Projectile_ChromaticOrb. Game data: EvocationSchool level 2 progression `SelectSpells(11f331b0...,2,0)`; the list is the Wizard level 1 spell list (23 spells, SharedDev version).
- Ref 4 level 3: owner Fighter (type 3, class level 1, new-class byte 1), list da3203d8-750a-4de1-b8eb-1eccfccddf46, id FightingStyle_Dueling. Game data: Fighter multiclass level 1 progression `SelectPassives(da3203d8...,1,FightingStyle)` (Archery, Defense, Dueling, Great Weapon Fighting, Protection, Two-Weapon Fighting).
- Ref 4 is the first time the save has a fighting style, so the game created the `PassiveSelector` table (hash 0x1A02C764237F929E, 56-byte rows, version 2 in the directory record, no owner map). The editor creates the same table when it is missing. The game inserted it in the middle of the table directory; the editor adds it at the end (directory order is not part of the record check).
- Ref 2 to Ref 3 also added an `ESelectorOwnerType` row with value 4; the editor reuses a matching row or adds one.
- Packing fix: the selector start/end fields (`AbilityBonusSelector`, `SkillSelector`, `SpellSelector`, `PassiveSelector` @24 and @40) are now registered as array-bound fields, so an end pointer that sits at the end of the StringViewAddSlot table moves with it when the save is packed. Without it the new creation-copy range pointed outside the table.

What else the game changed in those levels, which the editor leaves to the game: the spellbook rows for the new spells (and Fighter's added spells), prepared spells (4 to 5) and the @80 list, `LearnedSpells` (a new spell-school table from Evocation's Savant), hotbar slots, cast requirements, proficiency boosts, hit points and passives.

## What the editor writes
Both record copies (new Data, Abilities and Selectors rows, empty selector lists), ClassesComponent level and subclass, LevelComponent, AvailableLevel, SaveInfo Level/Sub. CanLevelUp is removed when it is not the only row of its table (removing the last row would remove the whole table; left for the game).

For spell and passive picks it also writes, for both copies: owner-type, SelectorMeta, BaseSelector and selector rows, the picked ids (one string pool shared by the two copies), the selector pointer array, and for a new class a ClassesComponent entry and a SaveInfo Classes entry ({Main: Fighter, Sub: ""}). An earlier @80 prepared-spell list is cleared to FF, as the game does at the next level-up.

Checks (a pointer-free dump of both record lists, every selector they point to, ClassesComponent and level, `LevelUpCanonical`):
- Karlach 1 to 3 Berserker: matches the game-made save exactly.
- Ref 2 + Wizard 2 Evocation, Burning Hands + Chromatic Orb: matches Ref 3 exactly except the newest @80 prepared-spell list (game: 5 prepared spells; editor: empty).
- Ref 3 + Fighter 1 (new class), Duelling: matches Ref 4 exactly.
- SaveInfo.json Level and Classes match; the original save is unchanged.

## Supported (each backed by game-made saves)
Same-class levels with no choices: Barbarian 2-7 (Berserker), Cleric 2-3, 5-9, 11-12 (Life, Tempest, Trickery as seen), Fighter 2, 4-9, 11-12 (Champion; Battle Master 4-6), Monk 2-6 (Open Hand), Paladin 3-10 (Ancients; Vengeance 3-6), Rogue 2-5, 7-12 (Assassin; Thief 3-4).
Subclass picks: Barbarian 3 Berserker, Fighter 3 Champion, Monk 3 Open Hand, Rogue 3 Assassin or Thief.
Spell and fighting style picks: Wizard 2 with Evocation School and two spells from the Wizard level 1 list (not ones already known); starting Fighter as a new class with one fighting style.
Feats on feat levels: feats with no extra choice (Great Weapon Master, Alert, Savage Attacker, Dual Wielder, War Caster seen in saves; other no-choice feats from the game data).

## Left to the game's level-up screen
Spells and cantrips (other than Wizard 2 Evocation), Ability Improvement and +1 feats, fighting styles (other than a new Fighter), metamagic, invocations, manoeuvres, expertise, skills, multiclassing into any class other than Fighter, Fighter 2 right after starting Fighter in the same edit, other Wizard schools, every level 1 choice, and any class level or subclass not listed above.

## Still needs an in-game check
Load the editor-made Wizard 2 and Fighter 1 saves: the spellbook should list Burning Hands and Chromatic Orb (prepare spells in game), Duelling and the Fighter proficiencies should be there, hit points should be right, and the save should save and reload cleanly.

## Levels to 12 (levels-to-12 revision, 2027-01-01)
Evidence: the Ref chains in research/levelrefs (MANIFEST.md) cover every level 1-12 for Paladin (Ancients), Cleric (Trickery), Wizard (Evocation), Wizard 2 -> Fighter (Arcane Archer 3-9, Champion 10), Rogue (Arcane Trickster) and Barbarian (Berserker). Each level was diffed before and after the game's own level-up (revisions/levels-to-12/dumps, diff-summary.txt).

Selector slots in LevelUpComponentSelectors (112 bytes, 7 begin/end pairs): 0 AbilitySelector, 1 AbilityBonusSelector, 2 SkillSelector, 3 SkillExpertiseSelector, 4 SpellSelector, 5 PassiveSelector, 6 Equipment.

Rows:
- BaseSelector (32 bytes): @0 SelectorMeta ptr, @8 u32 index (the position in the progression's SelectSpells/SelectPassives order), @16/@24 text view.
- SelectorMeta (48 bytes): @0 ESelectorOwnerType row ptr (3 class, 4 subclass, 5 feat), @8 owner GUID, @24 second GUID (the class that took the feat for a feat-owned selector, otherwise empty), @40 class level, @44 second-class byte (1 on class-owned selectors of any class other than the first, every level).
- AbilitySelector (40 bytes, table hash 0x88CF6A8C842EB056 v2): @24 range into AbilityAddSlot. Each slot is a pointer to an EAbility row (Str 1 ... Cha 6). Used for Ability Improvement: feat-owned (d215b9ad-...), text 'FeatASI', list b9149c8e-..., two slots (the same ability twice = +2).
- SkillExpertiseSelector (48 bytes, 0x6899EF7AEF1DFAB9 v2): @24 range into SkillAddSlot (pointers to ESkill rows, value = game skill index), @40 byte 1.
- SpellSelector / PassiveSelector (56 bytes): @24 add range (StringViewAddSlot), @40 replace range (StringViewReplaceSlot, 32-byte rows of two empty views). A level with a swap option but no new pick is written as @24 FF with one empty replace entry, as the game writes it.
- Base text: the selector id when the progression gives one, otherwise '' for lists with AlwaysPrepared and ' ' for others.
- Missing tables (AbilitySelector, SkillExpertiseSelector, StringViewReplaceSlot, PassiveSelector) are created with the hashes and versions above. Enum rows (ESelectorOwnerType, EAbility, ESkill) are added when a value is new.

Packing: every selector begin/end range is a bound pair (NewAgeBlob.ArrayBoundSites and NewAgePacker). The last range in a slot table ends where the table ends, so both ends must move together; SkillExpertiseSelector@24 and AbilitySelector@24 were missing and the Rogue 6 Expertise range broke in the second record copy. A side-data span whose end equals the data end must not follow a table appended there (NewAgeBlob.RelocateMany); without that rule, Gale Wizard 2-12 in one edit on Skip B failed the heap-pair integrity check.

Acceptable difference: the @80 prepared-spell lists are session data. The game clears them when it loads a save (the Wiz Fighter chain, loaded fresh, has every one FF). The editor writes FF, and LevelRefRegressionTests normalise tail=listNN to FF. Nothing else differs (LevelUpCanonical, both record copies, all selectors, ClassesComponent and level). Other characters and earlier records are unchanged.

What is written now: see revisions/levels-to-12/TO12-TABLE.md. New kinds of edit that still need one in-game load test each: Ability Improvement, cantrip and Wizard 3-12 spell groups, Rogue Expertise, Arcane Shots, spell-swap (replace) entries, Paladin 2 and Champion 10 fighting styles.

## All classes (all-classes revision, 2027-01-01)

The hand-written level tables are replaced by a built-in table generated from the game data (Progressions, ClassDescriptions, SpellLists and PassiveLists of Shared, SharedDev, Gustav, GustavDev and GustavX): src/Bg3Editor.Core/LevelUpTable.json, made by tools/gen-levelup-table.py and embedded in Bg3Editor.Core, so the editor works without the game installed. LevelUpTable.Plan() turns a class level (plus subclass, or multiclass level 1) into the selector groups the game writes.

Rules taken from game-written level records:
- Group order: class-row selectors first (owner type 3), then subclass-row selectors (owner type 4). BaseIndex counts selectors of the same kind within one progression row.
- Base text is the selector id (4th argument). SelectSpells with 3 arguments stores ' '; an empty selector-id argument (Warlock `(list,1,2,,,resource)`) stores ''.
- Spell swap N writes N empty replace entries (Sorcerer and Warlock swap 2 on record).
- SkillExpertiseSelector byte @40 is 1 for both `(list,n)` and `(list,n,true)`.
- Two identical progression rows (Battle Master 3) give one selector.
- An empty text view (length 0) points at the start of the next string in the pool. A level whose only selector stores no text (Rogue 6 Expertise outside Arcane Trickster) gets no pool; its empty view points at another string (another level's pool in the same edit, else an existing selector string).

Evidence tiers: (1) pick kinds verified with the 79 Ref before/after saves; (2) kinds seen in 142 game-written level records across 657 saves on the build computer (every written plan matches them, apart from one older-patch Pact Boon list); (3) structure-only: same selector shape, no game record (Monk Elemental Disciplines, Warlock Mystic Arcanum).

Still refused (plain-English reason, the level is left to the game's level-up screen): passive lists never seen in a game-made save (Favoured Enemy, Natural Explorer, Circle of the Land spells, Wildheart Animal Heart/Aspect, Hunter's Prey, Defensive Tactics, Swarmkeeper swarm), ReplacePassives, SelectSkills (Bard Lore 3; multiclass into Bard, Ranger, Rogue), SelectEquipment (Bladesinging 2), Expertise without the proficient-only flag, and a subclass chosen on a multiclass level 1 (Cleric, Paladin, Sorcerer, Warlock). TO12-TABLE.md lists what each class and subclass reaches.

Tests: GeneratedLevelTableTests (the old hand tables as the oracle, game-record tuples, refusals) and AllClassesSweepTests (Release: 42 class/subclass/multiclass paths exported to level 12 from Act 3 Skip B and three game-made saves, with the layout and integrity checks and a read-back of every pick).

## In-game checks of the levels-to-12 picks (2027-01-01, laptop, Patch 8 game)

Edited saves made with the levels-to-12 build were loaded in the game with no error, and the picks showed as chosen (evidence: in-game notes and screenshots kept with the test saves, not in this repository):
- Ability Improvement: Paladin Str+Str at 8 (STR 19), Wizard Int+Int at 4 (INT 19).
- Paladin fighting style Defence at 2 (Notable Features), with Alert at 4.
- Wizard Evocation spells and cantrips 1-4 (spellbook: Burning Hands, Chromatic Orb, Flaming Sphere, Hold Person, Arcane Lock, Blindness, Acid Splash).
- Rogue Arcane Trickster 5-7: Expertise Deception and Persuasion at 6 (skills tab), Invisibility at 7.
- Arcane Archer 3: Guidance and Banishing, Bursting and Seeking Arrow.
- Fighter 10 second fighting style (Great Weapon Fighting beside Defence).
- Two characters in one edit (Shadowheart and Gale), each Fighter 1 with Duelling.
- A further in-game level-up from an edited save (Fighter 10 -> 11) was accepted and saved.
Not yet checked in game: the kinds the all-classes table adds (two-spell swaps, Metamagic, Pact Boon, Eldritch Invocations, Manoeuvres, Magical Secrets, Elemental Disciplines, Mystic Arcanum, empty-pool Expertise levels, multiclass into Barbarian/Monk/Wizard/Druid).

## Unlocked picks (unlock-refused revision, 2027-01-01)

Evidence: 25 new game-made Ref before/after pairs (Ranger Hunter 3 and 7, Swarmkeeper 3, 4 and 5/6, Ranger 6, Wildheart 3, 4 and 6, Land Druid 2 and 3, Bard Lore 3, Wizard Bladesinging 2, Multi Cleric 1 (Death Domain), Monk Four Elements 3), read with LevelUpCanonical (pointer-free, so string pool order does not matter). Rules are general, taken from the game data (Progressions, SkillLists, EquipmentLists, CharacterCreationPassiveAppearances), not per class.

- **SelectSkills**: SkillSelector table (row 40 bytes, hash 0xF2EE40BD6FAE41FE, v2). Each pick is a SkillAddSlot holding the ESkill index (the game's skill order). The list comes from SkillLists (Bard ed664663 = all 18, Cleric 6cb9d731, Ranger 9e31661e, Rogue a1c2b712 and so on). The editor refuses a skill the character already has, or one picked earlier in the same edit.
- **SelectEquipment**: EquipmentSelector table (row 40 bytes, hash 0xCECD76EA6BD9AFD9, v2). The pick is a StringViewAddSlot holding the item template name, for example WPN_Dagger for Bladesinging's War And Song list 5309613d, or an instrument for Bard aab8c5b5.
- **ReplacePassives** (Wildheart Animal Heart swap at 4 and later, Swarmkeeper swarm swap): a PassiveSelector with @24 = FF and one ReplaceSlot at @40. With no swap it is '' > ''. A swap stores the old passive at @0 and the new one at @16 ('Swarmkeeper_Jellyfish' > 'Swarmkeeper_Bee'). The BaseSelector index counts swaps and picks of one kind together within a progression row (Wildheart 6: swap = 0, Aspect = 1).
- **Level record @48** (CharacterCreationAccessorySet): f73c803d... on level 1. On a level that adds a passive with a look (Wildheart Animal Heart), it is the first AccessorySetUUIDs entry for that passive in CharacterCreationPassiveAppearances: Bear afafde41-0ba6-4a18-bcea-8566e681e0d1, Eagle 35d29909-58ef-4dad-9d1d-c4230033f0be. Dragonborn has its own sets, and some looks are material-only. Neither has a game-made save, so the editor refuses them.
- **Multiclass into a class with a level 1 subclass** (Cleric, Paladin, Sorcerer, Warlock): the class's multiclass row (owner type 3, new-class byte 1), then the subclass's level 1 row (owner type 4, level 1, new-class byte 0). The subclass GUID goes on the record and in the class list. Cleric's multiclass level 1 has two progression rows with the same selector; the game writes it once, so rows are joined and identical selectors written once (Battle Master 3 is the same case).
- **Still refused**: Cleric Knowledge Domain as a new class ("Expertise in any skill"), Sorcerer Draconic Bloodline as a new class (Draconic Ancestry; no game-made save shows it), Wildheart looks for Dragonborn and material-only looks, and feats with their own choices.
- **Still needs an in-game check** (the output matches the game's pairs, but it has not been loaded in the game from an editor-written save): skills, the equipment pick, passive swaps, the Animal Heart look at @48, and multiclassing into a class with a level 1 subclass.
- **Warlock 10 and 11** (Ref Warlock 10/11 Before/After, pure Archfey): Warlock 10 writes one class cantrip (owner type 3, no base text) and one patron spell; Warlock 11 writes the Mystic Arcanum 6th-level pick (owner type 3, base text 'MysticArcanum', list 5eabcce6) and one patron spell. The editor's output matches both pairs without any rule change, so Mystic Arcanum moves from "seen in game records" to "checked against before/after pairs".


## Round 3 fixes and unlocked picks (2027-01-01 afternoon)

**Freeze at 75% LoadLevel (Ref Fighter 5 - After - Edited 1, Fighter 5 -> Paladin Devotion -> Bard with a lute).** The Fighter save had no EquipmentSelector table, so the Bard level created it. Its begin/end pair at @24 was not registered as an array-bound site (NewAgeBlob.ArrayBoundSites, NewAgePacker), so when the save was packed the rows moved but the character-creation copy's range was left pointing at the old place. The progression copy read fine, the creation copy read as a broken range (LevelUpCanonical "@24=bad"), and the game hung while loading the level. Fix: EquipmentSelector @24 is a bound pair in both lists. LevelUpWriter.Check now rejects any "=bad" range and compares the progression and creation copies of every new level (pointer-free), so a save like that is never kept. Tests: EditedRound3RegressionTests (the recipe keeps both copies whole; the old hung save is caught by the check).

**Rogue 6 Expertise on a multiclass (Ref Fighter 5 - After - Edited 4, Fighter 5 / Rogue 6).** The record bytes matched the game's Rogue 6 (list f974ebd6, @40 = 1). In the game, Expertise showed only on skills from the background or the first level (Athletics and Intimidation from Fighter 1; Astarion's Deception from his background and Persuasion from level 1). Sleight of Hand (picked on Rogue 1, a later level, in the same edit) and Perception (from the race) stayed single. The editor now lets Expertise from SelectSkillsExpertise(list, n[, true]) go only on background or first-level skills (State.ExpertiseReady, LevelUpWriter.ExpertiseRefusal) and explains why otherwise. The UI and the sweep use the same rule.

**Knowledge Domain as a new class** (Ref Multi Cleric Knowledge 1, from Wizard Blade 2 - After). SelectSkillsExpertise(b0b9bc80, 2, false) writes a SkillExpertiseSelector with its own list (Arcana, History, Nature, Religion) and @40 = 0. It needs no earlier proficiency (the game paired it with History picked on the same level). LevelUpCanonical now prints the @40 byte (flag=) so pairs compare it.

**Draconic Bloodline as a new class** (Ref Multi Sorcerer Draconic 1, Red). The colour is a PassiveSelector (owner type 4, base text 'DraconicAncestry', list a2339cc6). Record @48 stays zero. All ten colours are on the same list, so all are offered.

**Spells already known from another class or from a feat.** The game let a Bard take Mage Hand the character had as a Wizard, a Sorcerer take the Wizard's Magic Missile, Spell Sniper take Fire Bolt and Magic Initiate: Wizard take Burning Hands. A class spell is now "already known" only within that class, and a feat's spells only within that feat.

**Feats with their own picks** (Ref Feat ... - After, Bard 4 from the Knowledge save). The feat's selectors use owner type 5 with the feat GUID and the levelling class as the second GUID, and come after the class's picks (Bard cantrip, Bard spell, then the feat's). Kinds come from Feats.lsx:
- SelectAbilities(list, 1, 1, id): one ability, AbilitySelector with the feat's id (Athlete, Lightly/Moderately Armoured, Tavern Brawler 'LightlyArmoredASI'; Weapon Master; Performer 'PerformerASI' has the same shape).
- SelectPassives: Resilient (ability), Elemental Adept (all elements on one list; can be taken more than once), Martial Adept (two manoeuvres, 'MAManeuvers'), Weapon Master (four weapon proficiencies).
- SelectSpells: Magic Initiate (two cantrips and one spell; every class variant has the same shape), Ritual Caster (two rituals), Spell Sniper (one cantrip).
- SelectSkills(list, 3, 'SkilledSkills'): Skilled.
- Heavily Armoured: the feat GUID only (the game adds Strength +1 itself).
Requirements from Feats.lsx are checked: ability minimums, and armour proficiency from the class, subclass and feat rows (Heavily Armoured needs medium armour, Moderately Armoured light). Armour training from the race is not read, so a character who has it only from the race is refused with that reason.

Still refused: feats whose picks are not in the table (none of the 41 in the game data), Dragonborn and material-only Wildheart looks (no game-made save), Medium and Heavy Armour Master only through the game's installed catalog, and Expertise on a skill from the race or a later level.

## Second-class marker and Expertise (round 3 in-game check, 2027-01-01)

Evidence: game-made pair Ref Multi Rogue 6 - Before / After (research/levelrefs/saves): Fighter 5 / Rogue 5, then Rogue 6 taken on the game's level-up screen with Expertise Religion and Insight. The game writes SelectorMeta @44 = 1 on the Rogue 6 Expertise selector, so the byte marks any class other than the character's first class, not only the level that starts it. The editor wrote 0 there. The game then read the pick (Script Extender LevelUp shows Expertise Insight, Religion at Rogue 6) but never applied it (no ExpertiseBonus boost, single star on the sheet), whatever the skill's source.

Fix: LevelUpWriter writes @44 = 1 on every class-owned selector whose class is not the class of character level 1; subclass (4) and feat (5) selectors keep 0. With it, the editor's Rogue 6 on the Before save is identical to the game's After (LevelUpCanonical), and in game Fighter 5 / Rogue 6 Expertise works on background skills (Insight, Religion), a racial skill (Perception) and a skill picked earlier in the same edit (Sleight of Hand). Round 3's rule that limited Expertise to background or level 1 skills was a wrong diagnosis of this bug and is removed; Expertise goes on any proficient skill without Expertise.
