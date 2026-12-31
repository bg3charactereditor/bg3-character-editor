# BG3 Character Editor v1.2.1

Version 1.2.1 fixes item, feat and resource names that could show as internal names, and searches by the in-game name that could find nothing, when Baldur's Gate 3 is installed on the computer. It also fixes the Inventory tab's list of equipped and carried items, and its item counts, which showed internal-style names.

## Fixed

- **Names shown as internal names.** When the editor could find the game, it read the game's English text from the wrong file inside the game's language package. That file is empty, so names fell back to internal names. For example, Helldusk Boots could appear as "MAG Infernal Metal Boots" in the item library. Items, feats and action resources are affected.
- **Search by the in-game name found nothing.** Because the names were internal names, searching the item library for the name shown in the game, such as "Helldusk Boots" or "Helldusk", could return no results.
- The editor now reads the correct English text file. The first time v1.2.1 reads the game files, it rebuilds its saved copy of the item, feat and resource lists, so the corrected names appear.
- **Equipped and carried items, and item counts.** On the Inventory tab, the "Equipped and carried items" list and the "Item counts" rows showed internal-style names such as "Potion Healing", "Backpack CampSupplies", "Camp Body Gale" and "Scroll Revivify", whether or not the game was installed. This happened in v1.2.0 as well. These lists now show the in-game names, such as "Potion of Healing", "Camp Supply Sack", "Gale's Austere Clothes" and "Scroll of Revivify". An item whose in-game name is not known, such as some books, keys, scrolls and quest items, or an item from a mod, keeps the old readable form of its internal name.

These fixes only change the names shown and searched in the editor. They do not change what the editor writes to saves.

## Download

Extract the whole zip into one folder and run BG3CharacterEditor.exe. Keep libSkiaSharp.dll, libHarfBuzzSharp.dll and av_libglesv2.dll in the same folder as the exe; the window cannot open without them. No installer is needed.

## Mods

The editor adds base-game items only. It should work with mods, but mod compatibility is not guaranteed or tested.

## Support

Questions, bug reports, and broken or problematic saves can be sent to bg3charactereditor@gmail.com.
