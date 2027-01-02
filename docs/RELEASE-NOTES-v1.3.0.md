# BG3 Character Editor v1.3.0

Version 1.3.0 adds level-up choices up to level 12, a drop-down of popular community builds, background changes, a Skills tab and racial traits.

### New

- **Level-up choices (experimental).** Take levels in the editor instead of the game's level-up screen, up to level 12, for all 12 classes and every subclass. This covers:
  - subclasses
  - feats, including feats with their own picks, such as Athlete, Tavern Brawler, Elemental Adept, Magic Initiate, Resilient, Skilled, Spell Sniper and Weapon Master
  - Ability Improvement
  - spells and cantrips, fighting styles, Metamagic, invocations and manoeuvres
  - skills and Expertise
  - multiclassing into any class, including Cleric (Knowledge Domain) and Sorcerer (Draconic Bloodline, every colour)
  
  Each kind of pick is written the way the game's own level-up screen stores it, checked against saves the game made for the same level-up. If the editor can't write a pick yet, it says why, and you take that level in the game.
- **Build (popular builds).** A new drop-down on the Character tab with 98 popular community builds, up to 10 for each starting class. **Preview build...** shows everything before anything changes:
  - the 27-point-buy ability scores (your character keeps their own racial bonuses)
  - the level-by-level picks, optionally all the way to level 12
  - skills, background, and Act 1, 2 and 3 gear, with the option to equip it
  
  If a guide doesn't name a pick, the editor fills in a "suggested" one, and you can change it in the preview. Race is never changed, and nothing is applied until you confirm. With the game installed, 95 of the 98 builds fill in every level from 2 to 12. Without it, 82 do, because a few feats (such as Sharpshooter and Heavy Armour Master) are read from the game's own files.
- **Change background.** A Background card on the Character tab changes a character's background after character creation. The confirmation lists any skill picks the change would waste.
- **Skills tab.** Shows all 18 skills and where each one comes from. You can swap a skill pick (proficiency or Expertise) for another skill from the same in-game list. Background and race skills are locked.
- **Racial traits.** Add racial passives without changing race, such as Darkvision or Dwarven Resilience (Feats & Magic tab).

### Changed and fixed

- The window title now shows the right version (v1.3.0).
- Build gear sets leave out Bhaalist Armour, which the editor can't add when the game is installed. The guide's next choice is offered instead.
- Preview build: you can untick "Change the background" and still change skill picks. The skill picks are now chosen for the background the character keeps, so saving no longer stops with "... already comes from ... background".
- Editing several characters in one save: when one character gets items and a later character gets a racial trait, a skill swap or a bonus feat, the new save is now always written in the game's own layout.

### Good to know

- Spells are prepared in the game. When the save loads, the game rebuilds hit points, the spellbook, passives and class resources from the level-ups.
- Some picks are still left for the game's level-up screen, each with a plain-English reason:
  - Draconic Ancestry, or a Wildheart animal look, for a Dragonborn character
  - armour feats when the armour proficiency only comes from the character's race
  - a few feats when the game isn't installed
- There is no respec. If a character's existing levels don't match a build, the preview says so and only applies the scores, skills, background, racial traits and gear.
- As always, the original save is never changed. A backup is made first, and a new "- Edited N" save is written. Close the game before editing.

### Mods

The editor adds base-game items only. It should work with mods, but mod compatibility is not guaranteed or tested.

### Download

Download BG3-Character-Editor-v1.3.0-win-x64.zip, extract the whole zip into one folder, and run BG3CharacterEditor.exe. Keep libSkiaSharp.dll, libHarfBuzzSharp.dll and av_libglesv2.dll in the same folder as the exe, because the window can't open without them. No installer is needed. Windows may say the app is unrecognized because it isn't signed. Choose More info, then Run anyway.


### Credits

- **LSLib** by Norbyte (MIT) reads the save and game files.
- **Avalonia UI** (MIT), with the **Inter** font by Rasmus Andersson (SIL OFL).
- **K4os.Compression.LZ4** by Milosz Krajewski (MIT), **ZstdSharp** by Oleg Stepanischev (MIT), **System.IO.Hashing** (MIT).
- **BG3 Script Extender** by Norbyte, used to make clean test saves.
- **bg3.wiki** and its contributors, for item data.
- The build presets come from community guides and rankings: AlcastHQ, Fextralife, bg3builds.com, Gamestegy, Deltia's Gaming, the r/BG3Builds community and others. Every source page is listed in docs/BUILD-PRESETS.md.

Baldur's Gate 3 is owned by Larian Studios. This is a free fan tool, not affiliated with or endorsed by Larian.

Questions, bug reports, and saves that won't load: bg3charactereditor@gmail.com
