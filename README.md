# Baldur's Gate 3 Character Editor

Version 1.3.0

A free, open-source offline editor for single-player Baldur's Gate 3 saves on Windows.

Open a save, review the party, and write a **new** save with changes to character stats, inventory, feats, and party settings. The original save is never overwritten, unless you choose **Replace Honour Save** for an Honour Mode save. A backup is made before every save.


## Version 1.3.0

- **Level-up choices (experimental):** take levels in the editor instead of the game's level-up screen, up to level 12, for all 12 classes and every subclass. This includes subclass picks, feats (including feats with their own picks, such as Athlete, Tavern Brawler, Elemental Adept, Magic Initiate, Skilled and Weapon Master), Ability Improvement, spells and cantrips, fighting styles, Metamagic, invocations, manoeuvres, skills and Expertise, and multiclassing into any class, including Cleric Knowledge Domain and Sorcerer Draconic Bloodline (every colour). Each kind of pick is written the way the game's own level-up screen stores it, checked against saves the game made. A pick the editor can't write yet is refused with the reason, and you take that level in the game. Spells are prepared in the game.
- **Build (popular builds):** a new drop-down on the Character tab with 98 popular community builds, up to 10 per starting class. Preview build... shows the 27-point-buy scores (your character keeps their own racial bonuses), the level-by-level picks (optionally to level 12), skills, background and Act 1/2/3 gear. Picks a guide doesn't name are filled with a "suggested" choice that you can change in the preview. Race is never changed, and nothing is applied until you confirm. Build sources are credited in docs/BUILD-PRESETS.md.
- **Change background:** a Background card on the Character tab changes a character's background after character creation, with a confirmation that lists any skill picks it would waste.
- **Skills tab:** shows all 18 skills and where each comes from, and swaps a skill pick (proficiency or Expertise) for another skill from the same in-game list. Background and race skills are locked.
- **Racial traits:** add racial passives, such as Darkvision or Dwarven Resilience, without changing race (Feats & Magic tab).
- **Build gear sets:** Bhaalist Armour is left out, because the editor can't add it when the game is installed; the guide's next choice is offered instead.
- The window title shows v1.3.0.
- **Fixed in the build preview:** unticking "Change the background" while keeping skill picks no longer stops the save; skill picks are chosen for the background the character keeps.
- **Fixed: editing several characters in one save** (items on one, a racial trait, skill swap or bonus feat on a later one) now always writes the save in the game's own layout.
- The editor still adds base-game items only. It should work with mods, but mod compatibility is not guaranteed or tested.

## Version 1.2.1

- **Fixed: names could show as internal names** when Baldur's Gate 3 is installed, for example Helldusk Boots shown as "MAG Infernal Metal Boots". The editor read the game's English text from the wrong file. Items, feats and action resources are affected.
- **Fixed: searching the item library by the in-game name**, such as "Helldusk Boots", could find nothing for the same reason.
- The first time v1.2.1 reads the game files, it rebuilds its saved copy of the item, feat and resource lists, so the corrected names appear.
- **Fixed: the Inventory tab's equipped and carried items list, and its item counts**, showed internal-style names such as "Potion Healing" or "Camp Body Gale", whether or not the game was installed (v1.2.0 did too). They now show the in-game names, such as "Potion of Healing" and "Gale's Austere Clothes". Items whose in-game name is not known keep the old readable form of their internal name.

## Version 1.2.0

- **New Tags tab:** Character tags have their own tab, with a warning at the top. You can add tags and remove tags a character already has. There are 2 safe tags (Faithwarden and Slayer's Death Growl) and 271 story tags. Each story tag shows its own warning, and saving any change to a story tag asks you to confirm first. Story tags can change quests, companions or dialogue.
- **Build gear sets:** A new button on the Inventory tab opens a window where you pick a build (31 builds) and a stage, Early (Act 1), Mid (Act 2) or Late (Act 3). Each slot offers up to 5 options, and the checked items are added to that character's inventory. Optional boxes, off by default, can also set the recommended ability scores or raise the level. Class, subclass and feats are shown as guidance only and are never written.
- **Equip it for me:** An optional box in the Build gear sets window, off by default. When it is ticked, saving puts the checked set on the character and moves what it replaces into the same character's bags. Only one set can be worn. The editor warns if the character may not be proficient with an item, but does not block it.
- **Automatic Honour Mode backups:** Each time the editor opens, it backs up every Honour Mode run whose save changed since its last backup, together with profile8.lsf. Backups go to Documents\BG3 Editor Backups\Honour Mode Backups (or under %LOCALAPPDATA%\BG3 Character Editor if Documents is in OneDrive). Each run keeps its 10 newest backups; older ones go to the Recycle Bin.
- **Replace Honour Save and Restore:** Honour Mode uses only one save, so an edited copy is not used by the game. For an Honour Mode save, **Replace Honour Save** puts your edits into that save itself after backing it up, and **Restore** puts a backup back. Close the game first, and turn off Steam Cloud and Larian cross-save. Only HonourMode.lsv is written.
- **Fixed: adding items could quietly change unrelated data** in some saves. That data is now left exactly as the game wrote it. Saves already changed by an earlier version are not repaired; use a save made before that edit.
- **Fixed: dialogue history could be changed** when items were added. It is now left untouched.
- **Fixed:** The window title and header said v1.0.2 in v1.0.3; they now show the version of the program itself. An origin character you play was shown as "Party member"; the editor now shows their name. Buttons on some tabs sat under the scrollbar. The save box stayed on "Choose a save" after a save was opened with Browse....
- **Fixed: Helldusk Boots could be refused** in some saves, because a copy already in the save had an unusual icon record. The editor now uses another valid copy, or builds the item the way it does when the save has no copy.
- The idea for editing tags came from a request by a Nexus Mods user.
- The editor still adds base-game items only. It should work with mods, but mod compatibility is not guaranteed or tested.

## Version 1.0.3

- **Much faster large batches:** New template and icon names are written together for up to 64 items at a time, instead of rescanning the whole save for every new name. On the same save and laptop, 482 items took 23 seconds instead of 54, and all 5,067 library items took 7 min 30 s instead of 17 min 40 s.
- **Fixed false refusals:** On some saves, v1.0.2 mistook the end of a stored name for a reference and refused to add even one item. Those names are now treated as text.
- **Fixed scrambled names in very large saves:** The same mistake could change a stored name once the save's character data grew past about 7.17 MB.
- **Fixed Sussur Bloom:** v1.0.2 wrote a bad reference for every Sussur Bloom it added. It now uses the same shared value as the game.
- **New safety checks:** A new save isn't kept if it has that kind of bad reference or has lost a name that was already in the save.
- The editor still adds base-game items only. It should work with mods, but mod compatibility is not guaranteed or tested.

## Version 1.0.2

- **Skip and keep saving:** If the safety checks refuse an item, only that item is left out. Everything else in the edit is still saved, and the new save still passes every integrity check. In v1.0.1, one refused item threw away the whole edit.
- **Skipped-item list:** After saving, a window lists each skipped item by its in-game name with a short reason, says how many items were added, scrolls for long lists, and has a **Copy to clipboard** button. Nothing extra is shown when every item is added.
- **Fewer refused items:** Items in one batch are now built and checked only against items the game itself wrote, not against items the same batch just added. Many items that v1.0.1 refused in large batches, such as brooms, barber kits, the Abbot Crest, Accursed Coins pieces, grenades and empty potion bottles, can now be added.
- **Faster large batches:** Batches are about twice as fast. On the same save, 482 items took 83 seconds in v1.0.2 compared with 178 seconds in v1.0.1. The faster code finds exactly the same data to update as before, and a test checks that.
- The editor still adds base-game items only. It should work with mods, but mod compatibility is not guaranteed or tested.

## Version 1.0.1

- The built-in item library now includes 5,077 verified base-game templates, with localized in-game display names, so standalone use can add the same player-obtainable items as an install plus the 169 working quest and story items.
- When Baldur's Gate 3 is installed, working quest and story items from the built-in library are merged into the live catalog without duplicating templates.
- The editor still adds base-game items only. It should work with mods, but mod compatibility is not guaranteed or tested.

## Features

- **Character:** level, experience, ability scores, spell slots, and class resources
- **Inventory:** gold, equipped and carried items, stack counts, and a built-in base-game item library
- **Build gear sets:** pick a build and an early, mid or late stage, review the suggested gear, and add it to a character's inventory, optionally equipped with Equip it for me
- **Feats & Magic:** feats, bonus feats, known and prepared spells (read-only), and script passives
- **Tags:** add or remove character tags, with warnings and a confirmation for story tags
- **Honour Mode:** automatic backups (10 per run), Replace Honour Save and Restore
- **Party & Save:** Inspiration, unspent Illithid Tadpoles, companion approval, difficulty, Honour Ruleset, and save-header repair
- **Repair (Beta):** save health checks, header repair, LevelCache cleanup, and missing-mod cleanup
- **Safety:** automatic backups before every save, and the original save is never overwritten (except by Replace Honour Save, which backs it up first)
- **Themes:** Light and Dark, remembered between sessions

## Compatibility and scope

- The built-in item library adds **base-game items only**. It does not add items created by mods.
- The editor should work with modded saves, but **mod compatibility is not guaranteed or tested**. Always keep a backup of your saves.
- The editor works standalone even if Baldur's Gate 3 is not installed on the machine running it. The built-in item library can still list and add verified base-game items. If the game is installed, the editor can also read the live catalog from that install.

## Quick Start

1. Download the release zip and extract all of it into one folder.
2. Run `BG3CharacterEditor.exe`. Keep `libSkiaSharp.dll`, `libHarfBuzzSharp.dll` and `av_libglesv2.dll` in the same folder as the exe; the window cannot open without them.
3. Windows may say the app is unrecognized because it is not signed. Choose **More info**, then **Run anyway**.

No installer, administrator rights, or internet connection is needed.

## Before you edit

Close Baldur's Gate 3 first.

The editor never changes the save you open. When you choose **Save Edited Copy**, it:

1. Copies the whole original save folder to `Documents\BG3 Editor Backups\` with the date and time.
2. Writes a new save beside the original, named with the original save name plus **Edited** and the next free number, such as `Underdark - 6h 09m - Edited 1`.

Keep the backup until you have loaded the new save and are happy with it.

You can also copy the whole folder yourself:

`%LOCALAPPDATA%\Larian Studios\Baldur's Gate 3\PlayerProfiles\Public\Savegames\Story`

## Using it

1. Start the editor. It lists the saves in the usual Story folder.
2. If a save is missing, choose **Browse...** and pick the `.lsv` file.
3. Choose a save, then a character.
4. Use the tabs: **Character**, **Inventory**, **Feats & Magic**, **Tags**, **Party & Save**, and **Repair (Beta)**.
5. To give a character a new item, search the item library, choose one or more items, set the quantity, and choose **Add selected items**.
6. Choose **Keep these changes**, then **Save Edited Copy**.
7. Start the game and load the new save. The original save is still there.

**Dark** or **Light** in the top bar switches the theme. Ctrl+F focuses search on the Inventory or Feats & Magic tab. Ctrl+S writes a new edited copy.

Raising a level does not skip the level-up choices. The next time you load the new save, the game should offer the level-up. Changing experience alone does not level the character up.

Known spells are shown and are not rewritten. Adding or removing a known spell is refused.

If the game folder is not found, choose **Find game folder...** to load the full live catalog from an install. The editor looks in the usual Steam and GOG locations, including libraries listed in Steam's `libraryfolders.vdf`. Item names already read from a game install can be kept in a cache under `%LOCALAPPDATA%\BG3 Character Editor`.

## Command line

The same program can be run from PowerShell:

```
BG3CharacterEditor.exe list --save "C:\path\to\save.lsv"
BG3CharacterEditor.exe search --save "C:\path\to\save.lsv" --query "Longsword +1"
BG3CharacterEditor.exe edit --save "C:\path\to\save.lsv" --character "Tav" --abilities 20,20,20,20,20,20
BG3CharacterEditor.exe edit --save "C:\path\to\save.lsv" --character "Karlach" --level 12 --experience 100000
BG3CharacterEditor.exe edit --save "C:\path\to\save.lsv" --character "Tav" --gold 500
BG3CharacterEditor.exe restore-honour --save "C:\path\to\save.lsv" --profile "%LOCALAPPDATA%\Larian Studios\Baldur's Gate 3\PlayerProfiles\Public\profile8.lsf"
BG3CharacterEditor.exe edit --save "C:\path\to\save.lsv" --character "Lae'zel" --add-feat Alert --game "C:\Program Files (x86)\Steam\steamapps\common\Baldurs Gate 3"
BG3CharacterEditor.exe repair-check --save "C:\path\to\save.lsv"
BG3CharacterEditor.exe repair --save "C:\path\to\save.lsv" --header --clear-level-cache
```

`repair-check` reads a save and prints the Repair (Beta) checklist. `repair` writes a new save named with Repaired and the next free number. `--remove-mod` can be repeated with a user mod name or UUID. Base-game modules are never removed. `--add-spell` and `--remove-spell` are refused. Use `--game` if the game folder was not found. A failure prints a message and returns a non-zero exit code.

## Build from Source

Install the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0), then:

```
dotnet build
dotnet test
```

A self-contained Windows build:

```
dotnet publish src/Bg3Editor.App/Bg3Editor.App.csproj -c Release -r win-x64 --self-contained true
```

## Older saves

Saves from before Patch 8 cannot be edited. Load that save in the current game, save again, and open the new save.

## Steam Cloud

If Steam Cloud is on, Steam may upload the new save after the game or Steam notices it. The original save is still on the PC and in the backup folder. If Steam asks which copy to keep, keep the one you want.

## Repair (Beta)

**Repair (Beta)** inspects a `.lsv` save and can write a new copy named with **Repaired** and the next free number. The original save is never overwritten, and a backup is made first. These tools do not need the Baldur's Gate 3 install folder.

The health check is read-only. Header repair fixes mismatched summary fields, a missing display name, and playtime. LevelCache cleanup removes those cache files so the game can rebuild them. Missing-mod cleanup lists base-game modules separately from user mods. Only a selected user mod reference can be removed.

## Credits

Built into the editor:

- **LSLib** by Norbyte (MIT). Reads Baldur's Gate 3 save and game package files. It includes a small matrix class by Ivan Kuckir (MIT).
- **Avalonia UI** by the Avalonia team (MIT), with the **Inter** font by Rasmus Andersson (SIL Open Font License).
- **K4os.Compression.LZ4** by Milosz Krajewski (MIT).
- **ZstdSharp** by Oleg Stepanischev (MIT).
- **System.IO.Hashing** by Microsoft and the .NET Foundation (MIT).

Used to build and test:

- **BG3 Script Extender** by Norbyte, used to spawn items into clean test saves.
- **bg3.wiki** and its contributors, for item template IDs and for telling normal items from quest items.
- **xUnit.net**, for the automated tests.
- The **build presets** come from community build guides and rankings (AlcastHQ, Fextralife, bg3builds.com, Gamestegy, Deltia's Gaming, the r/BG3Builds community and others); every source page is credited in `docs/BUILD-PRESETS.md`.

License texts for the libraries included in the program are in `THIRD-PARTY-NOTICES.txt`.

Baldur's Gate 3 is owned by Larian Studios. This is a free fan tool, not affiliated with or endorsed by Larian.

## Support

Questions, bug reports, and broken or problematic saves can be sent to **bg3charactereditor@gmail.com**.

This editor is free and open-source. Optional tips: **https://paypal.me/BG3SAVEEDITOR**

## License

MIT. See `LICENSE`.

## Your own risk

Editing saves is unofficial and at your own risk. A later game update can change the save format. This editor targets Baldur's Gate 3 Patch 8 and later.

This tool is not made by Larian Studios.
