# BG3 Character Editor v1.2.0

Version 1.2.0 adds a Tags tab, Build gear sets with an optional "Equip it for me" box, and automatic backups of Honour Mode saves, with a way to put your edits into an Honour save (and put a backup back). It also fixes a problem where adding items could quietly change unrelated data in a save, and a related problem with dialogue history.

## What's new

- **New Tags tab.** Character tags have their own tab, with a warning at the top. You can add tags and remove tags a character already has. Undo takes back a tag change you have not saved yet. As always, the editor writes a new copy and does not change your original save.
- **2 safe tags and 271 story tags.** Faithwarden and Slayer's Death Growl can be added without a confirmation. The other 271 tags can change quests, companions or dialogue. Each one shows its own warning, and saving any change to them asks you to confirm first. 830 other tags are left out, because they cannot work when added this way.
- **What tags do not do.** Tags do not give class features, change how a character looks, or complete quests. Real class tags, such as Warlock, are rebuilt by the game from the character's class, so they are not in the list and cannot be removed here.
- **Build gear sets.** A **Build gear sets** button on the Inventory tab opens a window where you pick one of 31 builds and a stage: Early (Act 1), Mid (Act 2) or Late (Act 3). Each slot offers up to 5 options, with the top pick checked. The checked items are added to that character's inventory when you save an edited copy. Items the character already has start unticked. Two optional boxes, off by default, can also set the build's recommended ability scores or raise the character to the stage's suggested level. Class, subclass and feats are shown as guidance only and are never written.
- **Equip it for me, off by default.** When it is ticked, saving puts the checked set on the character and moves what it replaces into the same character's bags. Only where items sit is changed; the game works out scores, hit points, spells and resources when the save loads. Some items that give their bonus only after a long rest are left in the bags, with a note to equip them in the game. The editor warns you if a character may not be proficient with an item, and reads the new save back and does not keep it if the equipment is not as planned.
- **Automatic Honour Mode backups.** Each time the editor opens, it makes a copy of every Honour Mode run it finds whose save has changed since its last backup, together with the profile file that goes with it. Backups go to Documents\BG3 Editor Backups\Honour Mode Backups (or, if your Documents folder is in OneDrive, to %LOCALAPPDATA%\BG3 Character Editor\BG3 Editor Backups). The editor keeps the 10 newest backups for each Honour run; when an 11th is made, the oldest goes to the Recycle Bin, so you can still get it back. The backups are never changed by the editor and your Honour save is only read. A line in the editor shows the last backup, and a button opens the backup folder.
- **Replace Honour Save and Restore (Honour Mode only).** Honour Mode uses only one save, so an edited copy is not used by the game. When you open an Honour Mode save, a **Replace Honour Save** button puts your edits into that save itself, and a **Restore** button puts one of its backups back. Before either one, the editor backs up the current save and profile8.lsf and checks the backup. Only HonourMode.lsv is written; the picture and profile8.lsf are never changed. A confirmation window asks first. Close the game completely before you use it, because Honour Mode saves when you quit or go to the main menu. Turn off Steam Cloud and Larian cross-save, because they could bring the old save back. If the game is running, or the save changed after the editor opened it, nothing is changed. If something goes wrong partway, the editor puts the previous save back from the backup and checks it. Normal saves do not show these buttons; for them, Save Edited Copy works as before.
- **Fixed: adding items could quietly change unrelated data.** In some saves, adding items could change a few bytes elsewhere in the save, in data that has nothing to do with inventory. The editor now leaves that data exactly as the game wrote it. **This does not repair saves that were already changed by an earlier version.** If you have such a save, use a save made before the edit.
- **Fixed: dialogue history could be changed.** The part of the save that records recent dialogues could have a few bytes rewritten when items were added. It is now left untouched.
- **Display fixes since v1.0.3.** The window title shows the right version; an origin character you play (for example Wyll) shows their name instead of "Party member"; buttons no longer sit under the scrollbar; the save box shows a save opened with Browse...; and Helldusk Boots are no longer refused in some saves.


The idea for editing tags came from a request by a Nexus Mods user.

## Download

Extract the whole zip into one folder and run BG3CharacterEditor.exe. Keep libSkiaSharp.dll, libHarfBuzzSharp.dll and av_libglesv2.dll in the same folder as the exe; the window cannot open without them. No installer is needed.

## Honour Mode: what was and was not tested

- One edited Honour save was swapped in for the real one and tested in the game: it loaded, the game saved, we went to the main menu, and it loaded again. The save the game wrote afterwards still had the same 32 items.
- Not tested: resting, combat, playing for a long time, or a full restart of the game with that save.
- Replace and Restore passed the automated tests and 6 checks on Windows using copies of saves. Automatic Honour backups were tested by the automated tests only. The in-game swap test above was done by hand, not with the Replace button.
- Honour Mode has one save per run. Keep your own backup before using any edited save in Honour Mode.

## Tested

- In the game, tags: 3 of the 273 tags (Faithwarden, Druid and Pet Pal) were added and were still there after the game saved. Removing Druid and Pet Pal was checked in the game. The other tags were not tried in the game.
- In the game, gear sets and Equip it for me: Lae'zel's Fighter two-handed Late set, equipped with Equip it for me, loaded fine; the new items were worn, the replaced items were in her bag, and after the game saved again every character's equipment and bags matched.
- Automated tests: the full test suite passed on the final code, one test class at a time: 384 of 384, with 0 failed and 0 skipped.
- Long test: one save was edited repeatedly (adding items to several characters each round) and checked every 10 rounds against the save before. All 100 rounds loaded and passed their checks, and no unrelated data changed.
- Please keep a backup of your saves, as always.

## Mods

The editor adds base-game items only. It should work with mods, but mod compatibility is not guaranteed or tested.

## Support

Questions, bug reports, and broken or problematic saves can be sent to bg3charactereditor@gmail.com.
