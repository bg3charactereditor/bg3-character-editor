# Level 1 to 12 for every class and subclass (unlocked-picks revision)

Source: the built-in level-up table generated from the game data (src/Bg3Editor.Core/LevelUpTable.json, tools/gen-levelup-table.py). "Reaches" is the highest class level the editor writes for a character of that class starting at level 1; the first refused level and the reason follow. Evidence: the 79 Ref before/after saves (verified paths), 142 level records the game itself wrote in the saves on the build computer (results/history-vs-table.tsv), and the structural sweep below.

Evidence column: **pairs** = the path itself was checked level by level against Ref before/after saves; otherwise the worst pick kind the path uses: 1 = verified pick kinds (before/after pairs); 2 = kinds seen in game-written records; 3 = structure-only (same selector shape, no game record yet).

| Class | Subclass | Reaches | First refused level and why | Pick kinds used | Evidence | Levels with picks seen in game records |
|---|---|---|---|---|---|---|
| Barbarian | Path of the Berserker | **12** | - | none | pairs | 0 of 0 |
| Barbarian | Path of Giants | **12** | - | none | 1 | 0 of 0 |
| Barbarian | Path of the Wildheart | **12** | - | Animal Heart, Aspect of the Beast, swap Animal Heart | pairs | 0 of 10 |
| Barbarian | Path of Wild Magic | **12** | - | none | 1 | 0 of 0 |
| Bard | College of Glamour | **12** | - | Expertise, Magical Secrets, cantrips, spells (swap 1) | 2 | 1 of 11 |
| Bard | College of Lore | **12** | - | Expertise, Magical Secrets, cantrips, skill proficiencies, spells (swap 1) | pairs | 5 of 11 |
| Bard | College of Swords | **12** | - | Expertise, Magical Secrets, cantrips, fighting style, spells (swap 1) | 2 | 5 of 11 |
| Bard | College of Valour | **12** | - | Expertise, Magical Secrets, cantrips, spells (swap 1) | 2 | 1 of 11 |
| Cleric | Death Domain | **12** | - | cantrips | 1 | 0 of 2 |
| Cleric | Knowledge Domain | **12** | - | cantrips | 1 | 0 of 2 |
| Cleric | Life Domain | **12** | - | cantrips | 1 | 1 of 2 |
| Cleric | Light Domain | **12** | - | cantrips | 1 | 0 of 2 |
| Cleric | Nature Domain | **12** | - | cantrips | 1 | 0 of 2 |
| Cleric | Tempest Domain | **12** | - | cantrips | 1 | 1 of 2 |
| Cleric | Trickery Domain | **12** | - | cantrips | pairs | 2 of 2 |
| Cleric | War Domain | **12** | - | cantrips | 1 | 0 of 2 |
| Druid | Circle of the Stars | **12** | - | cantrips | 1 | 0 of 2 |
| Druid | Circle of the Land | **12** | - | Circle of the Land spells, cantrips | pairs | 0 of 7 |
| Druid | Circle of the Moon | **12** | - | cantrips | 1 | 0 of 2 |
| Druid | Circle of the Spores | **12** | - | cantrips | 1 | 0 of 2 |
| Fighter | Arcane Archer | **12** | - | Arcane Shots, Arcane Shots (swap 1), cantrips | pairs | 7 of 10 |
| Fighter | Battle Master | **12** | - | Manoeuvres | 2 | 2 of 3 |
| Fighter | Champion | **12** | - | fighting style | pairs | 1 of 1 |
| Fighter | Eldritch Knight | **12** | - | cantrips, spells, spells (swap 1) | 1 | 0 of 10 |
| Monk | Way of the Drunken Master | **12** | - | none | 1 | 0 of 0 |
| Monk | Way of the Four Elements | **12** | - | Elemental Disciplines, Elemental Disciplines (swap 1) | 3 | 0 of 10 |
| Monk | Way of the Open Hand | **12** | - | none | 1 | 0 of 0 |
| Monk | Way of Shadow | **12** | - | none | 1 | 0 of 0 |
| Paladin | Oath of the Ancients | **12** | - | fighting style | pairs | 1 of 1 |
| Paladin | Oath of the Crown | **12** | - | fighting style | 1 | 0 of 1 |
| Paladin | Oath of Devotion | **12** | - | fighting style | 1 | 0 of 1 |
| Paladin | Oathbreaker | **12** | - | fighting style | 1 | 0 of 1 |
| Paladin | Oath of Vengeance | **12** | - | fighting style | 1 | 1 of 1 |
| Ranger | Beast Master | **12** | - | Favoured Enemy, Natural Explorer, fighting style, spells, spells (swap 1) | 1 | 0 of 11 |
| Ranger | Gloom Stalker | **12** | - | Favoured Enemy, Natural Explorer, fighting style, spells, spells (swap 1) | 1 | 0 of 11 |
| Ranger | Hunter | **12** | - | Defensive Tactics, Favoured Enemy, Hunter's Prey, Natural Explorer, fighting style, spells, spells (swap 1) | pairs | 0 of 11 |
| Ranger | Swarmkeeper | **12** | - | Favoured Enemy, Natural Explorer, Swarmkeeper swarm, fighting style, spells, spells (swap 1), swap Swarmkeeper swarm | pairs | 0 of 11 |
| Rogue | Arcane Trickster | **12** | - | Expertise, cantrips, spells, spells (swap 1) | pairs | 10 of 10 |
| Rogue | Assassin | **12** | - | Expertise | 1 | 1 of 1 |
| Rogue | Swashbuckler | **12** | - | Expertise | 1 | 0 of 1 |
| Rogue | Thief | **12** | - | Expertise | 1 | 0 of 1 |
| Sorcerer | Draconic Bloodline | **12** | - | Metamagic, cantrips, spells (swap 2) | 2 | 5 of 11 |
| Sorcerer | Shadow Magic | **12** | - | Metamagic, cantrips, spells (swap 2) | 2 | 0 of 11 |
| Sorcerer | Storm Sorcery | **12** | - | Metamagic, cantrips, spells (swap 2) | 2 | 0 of 11 |
| Sorcerer | Wild Magic | **12** | - | Metamagic, cantrips, spells (swap 2) | 2 | 0 of 11 |
| Warlock | The Archfey | **12** | - | Eldritch Invocations, Mystic Arcanum, Pact Boon, cantrips, spells (swap 2) | 3 | 0 of 11 |
| Warlock | The Fiend | **12** | - | Eldritch Invocations, Mystic Arcanum, Pact Boon, cantrips, spells (swap 2) | 3 | 5 of 11 |
| Warlock | The Great Old One | **12** | - | Eldritch Invocations, Mystic Arcanum, Pact Boon, cantrips, spells (swap 2) | 3 | 0 of 11 |
| Warlock | The Hexblade | **12** | - | Eldritch Invocations, Mystic Arcanum, Pact Boon, cantrips, spells (swap 2) | 3 | 1 of 11 |
| Wizard | Abjuration School | **12** | - | cantrips, spells | 1 | 0 of 11 |
| Wizard | Bladesinging | **12** | - | cantrips, equipment pick (War And Song), spells | pairs | 0 of 11 |
| Wizard | Conjuration School | **12** | - | cantrips, spells | 1 | 0 of 11 |
| Wizard | Divination School | **12** | - | cantrips, spells | 1 | 5 of 11 |
| Wizard | Enchantment School | **12** | - | cantrips, spells | 1 | 0 of 11 |
| Wizard | Evocation School | **12** | - | cantrips, spells | pairs | 11 of 11 |
| Wizard | Illusion School | **12** | - | cantrips, spells | 1 | 0 of 11 |
| Wizard | Necromancy School | **12** | - | cantrips, spells | 1 | 0 of 11 |
| Wizard | Transmutation School | **12** | - | cantrips, spells | 1 | 0 of 11 |

58 of 58 class/subclass paths reach 12. By evidence: pairs 13, kind 1 32, kind 2 8, kind 3 5 (paths reaching 12).

## Multiclassing into a class (its first level)

| Class | Multiclass level 1 | Picks |
|---|---|---|
| Barbarian | written |  |
| Bard | written | skill proficiencies, cantrips, spells, equipment pick (Bard Instrument) |
| Cleric (Death Domain) | written | skill proficiencies, cantrips, cantrips |
| Cleric (Knowledge Domain) | refused: Expertise in any skill | skill proficiencies, cantrips, Expertise (any skill) |
| Cleric (Life Domain) | written | skill proficiencies, cantrips |
| Cleric (Light Domain) | written | skill proficiencies, cantrips |
| Cleric (Nature Domain) | written | skill proficiencies, cantrips, skill proficiencies, cantrips |
| Cleric (Tempest Domain) | written | skill proficiencies, cantrips |
| Cleric (Trickery Domain) | written | skill proficiencies, cantrips |
| Cleric (War Domain) | written | skill proficiencies, cantrips |
| Druid | written | cantrips |
| Fighter | written | fighting style |
| Monk | written |  |
| Paladin (Oath of the Ancients) | written |  |
| Paladin (Oath of the Crown) | written |  |
| Paladin (Oath of Devotion) | written |  |
| Paladin (Oathbreaker) | written |  |
| Paladin (Oath of Vengeance) | written |  |
| Ranger | written | skill proficiencies, Favoured Enemy, Natural Explorer |
| Rogue | written | skill proficiencies, Expertise |
| Sorcerer (Draconic Bloodline) | refused: Draconic Ancestry (no game-made save on record shows this choice yet) | cantrips, spells, Draconic Ancestry |
| Sorcerer (Shadow Magic) | written | cantrips, spells |
| Sorcerer (Storm Sorcery) | written | cantrips, spells |
| Sorcerer (Wild Magic) | written | cantrips, spells |
| Warlock (The Archfey) | written | cantrips, spells |
| Warlock (The Fiend) | written | cantrips, spells |
| Warlock (The Great Old One) | written | cantrips, spells |
| Warlock (The Hexblade) | written | cantrips, spells |
| Wizard | written | cantrips, spells |

## Structural sweep (AllClassesSweepTests, 52 paths)

Every path below was planned from the character's current level like the UI does (first unused options, first unused no-choice feat), written in one edit with Level 12, read back, and passed the editor's integrity checks (AllClassesSweepTests in the Release set).

| Save | Character | Path | Subclass asked | After | Stopped |
|---|---|---|---|---|---|
| B.lsv | Gale | Wizard | Abjuration | Wizard 12 |  |
| B.lsv | Gale | Wizard | Conjuration | Wizard 12 |  |
| B.lsv | Gale | Wizard | Divination | Wizard 12 |  |
| B.lsv | Gale | Wizard | Enchantment | Wizard 12 |  |
| B.lsv | Gale | Wizard | Evocation | Wizard 12 |  |
| B.lsv | Gale | Wizard | Illusion | Wizard 12 |  |
| B.lsv | Gale | Wizard | Necromancy | Wizard 12 |  |
| B.lsv | Gale | Wizard | Transmutation | Wizard 12 |  |
| B.lsv | Gale | Wizard | Bladesinging | Wizard 12 |  |
| B.lsv | Lae'zel | Fighter | Champion | Fighter 12 |  |
| B.lsv | Lae'zel | Fighter | Battle Master | Fighter 12 |  |
| B.lsv | Lae'zel | Fighter | Eldritch Knight | Fighter 12 |  |
| B.lsv | Lae'zel | Fighter | Arcane Archer | Fighter 12 |  |
| B.lsv | Karlach | Barbarian | Berserker | Barbarian 12 |  |
| B.lsv | Karlach | Barbarian | Wild Magic | Barbarian 12 |  |
| B.lsv | Karlach | Barbarian | Giants | Barbarian 12 |  |
| B.lsv | Karlach | Barbarian | Wildheart | Barbarian 12 |  |
| B.lsv | Astarion | Rogue | Thief | Rogue 12 |  |
| B.lsv | Astarion | Rogue | Assassin | Rogue 12 |  |
| B.lsv | Astarion | Rogue | Arcane Trickster | Rogue 12 |  |
| B.lsv | Astarion | Rogue | Swashbuckler | Rogue 12 |  |
| B.lsv | Jaheira | Druid | Land | Druid 12 |  |
| B.lsv | Jaheira | Druid | Moon | Druid 12 |  |
| B.lsv | Jaheira | Druid | Spores | Druid 12 |  |
| B.lsv | Jaheira | Druid | Stars | Druid 12 |  |
| B.lsv | Shadowheart | Cleric |  | Cleric 12 |  |
| B.lsv | throwaway campaign | Paladin |  | Paladin 12 |  |
| B.lsv | Minthara | Paladin |  | Paladin 12 |  |
| B.lsv | Wyll | Warlock |  | Warlock 12 |  |
| B.lsv | Lae'zel | Fighter>Monk | Open Hand | Fighter 2, Monk 10 |  |
| B.lsv | Lae'zel | Fighter>Monk | Shadow | Fighter 2, Monk 10 |  |
| B.lsv | Lae'zel | Fighter>Monk | Four Elements | Fighter 2, Monk 10 |  |
| B.lsv | Lae'zel | Fighter>Monk | Drunken | Fighter 2, Monk 10 |  |
| B.lsv | Karlach | Barbarian>Wizard | Divination | Barbarian 2, Wizard 10 |  |
| B.lsv | Halsin | Druid>Barbarian | Giants | Druid 2, Barbarian 10 |  |
| B.lsv | Gale | Wizard>Fighter | Champion | Wizard 2, Fighter 10 |  |
| B.lsv | Astarion | Rogue>Druid | Stars | Rogue 2, Druid 10 |  |
| B.lsv | Karlach | Barbarian>Bard | Lore | Barbarian 2, Bard 10 |  |
| B.lsv | Lae'zel | Fighter>Ranger | Hunter | Fighter 2, Ranger 10 |  |
| B.lsv | Astarion | Rogue>Ranger | Swarmkeeper | Rogue 2, Ranger 10 |  |
| B.lsv | Halsin | Druid>Ranger | Gloom Stalker | Druid 2, Ranger 10 |  |
| B.lsv | Gale | Wizard>Ranger | Beast Master | Wizard 2, Ranger 10 |  |
| B.lsv | Shadowheart | Cleric>Rogue | Thief | Cleric 2, Rogue 10 |  |
| B.lsv | Gale | Wizard>Cleric | Life | Wizard 2, Cleric 10 |  |
| B.lsv | Jaheira | Druid>Paladin | Ancients | Druid 2, Paladin 10 |  |
| B.lsv | Astarion | Rogue>Sorcerer | Storm | Rogue 2, Sorcerer 10 |  |
| B.lsv | Karlach | Barbarian>Warlock | Fiend | Barbarian 2, Warlock 10 |  |
| rosymorn.lsv | Averin | Sorcerer |  | Sorcerer 12 |  |
| rosymorn.lsv | Astarion | Bard |  | Bard 12 |  |
| bard7.lsv | Bard | Bard |  | Bard 12 |  |
| honourtest.lsv | Kaltizdat | Monk |  | Monk 11, Rogue 1 |  |
| honourtest.lsv | Astarion | Bard |  | Bard 11, Paladin 1 |  |
