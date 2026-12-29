# BG3 Character Editor v1.0.3

Version 1.0.3 makes large item batches more than twice as fast and fixes two bugs from v1.0.2. If you use v1.0.2, updating is recommended.

## What's new

- **Much faster large batches.** The editor now writes the new template and icon names for a group of up to 64 items together, instead of rescanning the whole save for every new name. On the same save and laptop, adding 482 items took 23 seconds instead of 54.
- **Fixed: some saves refused items for no good reason.** In some saves, the editor mistook the end of a stored name for a reference to something else and stopped with "An entity reference changed while the save was packed", even when adding one item. Those names are now treated as text, so the item can be added.
- **Fixed: a stored name could be scrambled in very large saves.** The same mistake could change a few letters of a name the game had stored. In testing this happened when the save's character data grew past about 7.17 MB, which took adding every item in the library at once.
- **Fixed: Sussur Bloom.** v1.0.2 wrote a bad reference whenever a Sussur Bloom was added, even on its own. It now points to the same shared value the game uses. In the game itself, a Sussur Bloom wilts outside the Underdark, and the wiki notes that a spawned one doesn't have a working antimagic field. This fix doesn't change either of those.
- **Two new safety checks.** The editor won't keep a new save if it has this kind of bad reference, or if a name that was already in the save goes missing while items are added.
- Skipping refused items, the skipped-items window and all earlier safety checks work the same as in v1.0.2.

If you added a Sussur Bloom with v1.0.2 or earlier, or added thousands of items to one save, it's safest to go back to a save from before that edit and make the edit again with v1.0.3.

## Speed

Export time on the same save and the same laptop:

| Test | v1.0.2 | v1.0.3 |
|---|---|---|
| 482 items | 54 seconds | 23 seconds |
| All 5,067 items in the library | 17 min 40 s | 7 min 30 s |

## Items still refused on purpose

The same 11 items as in v1.0.2 are still skipped: Arcane Harpoon Arrow, the Wand of Fireballs and its broken and crooked versions, three Cultist Brand entries, the Scalpel, Bibberbang Spore Pouch, Pacifying Spore Pouch and Ubiquity Key.

## Tested

- The full automated test suite passed: 214 of 214.
- 482 items in one save: all 482 added. With the random item IDs held fixed, the saved files are identical, byte for byte, to v1.0.2's.
- All 5,067 items in one save: 5,056 added and the same 11 skipped.
- Both test saves were loaded in the game without crashes or error messages. Please keep a backup of your saves, as always.

## Mods

The editor adds base-game items only. It should work with mods, but mod compatibility is not guaranteed or tested.

## Support

Questions, bug reports, and broken or problematic saves can be sent to bg3charactereditor@gmail.com.
