# BG3 Character Editor v1.0.2

Version 1.0.2 makes adding items safer and faster. If the editor can't safely add an item, it now leaves out only that item and still saves everything else.

## What's new

- **Skip and keep saving.** In v1.0.1, if one item failed the safety checks, the whole edit was thrown away and no new save was written. Now only the refused item is left out. Everything else in the edit is saved to the new save, and that save still goes through the same final safety checks as before. Your original save is never changed.
- **Skipped-items window.** When one or more items are skipped, a window opens after saving. It says how many items were added and lists each skipped item by its in-game name, with a short reason. The list scrolls when it is long, and a **Copy to clipboard** button copies it so you can share it in a bug report. If every item was added, nothing extra is shown.
- **Fewer refused items.** In v1.0.1, items added earlier in the same batch could be used as the pattern for later items, and that caused some later items to be refused. Now every item in a batch is built and checked only against items that were already in your save. Many items that v1.0.1 refused in large batches now add normally, for example Broom, Barber Kit and the Abbot Crest.
- **About twice as fast on large batches.** On the same save, adding 482 items took 178 seconds in v1.0.1 and 83 seconds in v1.0.2. The faster code finds exactly the same data to update as before, and a test checks that.
- **Credits and license notices.** The README now has a Credits section, and `THIRD-PARTY-NOTICES.txt` is included with the license texts for the libraries built into the editor.

## Items still refused on purpose

A few items are still skipped, because the editor can't yet prove they would be written the way the game writes them:

- **Tool-type items without a verified tool record:** Arcane Harpoon Arrow, the Wand of Fireballs and its broken and crooked versions, the Cultist Brand, and the Scalpel.
- **Bibberbang Spore Pouch and Pacifying Spore Pouch:** their item record doesn't match the other items with the same stats in the save.
- **Ubiquity Key:** this item type needs a real key already in the save to copy from.

These need a comparison with a save made by the game before they can be allowed.

## Tested

- The full automated test suite passed: 205 of 205.
- 500 items, including known refused items, in one save: 496 added, 4 skipped (Arcane Harpoon Arrow, Ubiquity Key, Bibberbang Spore Pouch, Wand of Fireballs). Broom, Barber Kit and the Abbot Crest were added. Export took 94 seconds, and every integrity check passed.
- All 5,067 base-game items in the catalog in one save: 5,056 added, 11 skipped (the items listed above). Export took about 28 minutes, and every integrity check passed.
- These test saves were checked on disk. Please keep a backup of your saves, as always.

## Mods

The editor adds base-game items only. It should work with mods, but mod compatibility is not guaranteed or tested.

## Download check

SHA-256 of `BG3-Character-Editor-v1.0.2-win-x64.zip`: 364c0252a1dfbd7fe20e47fdc8ebfddc0aa212f9000fdc906234db41fa16e540

## Support

Questions, bug reports, and broken or problematic saves can be sent to bg3charactereditor@gmail.com.
