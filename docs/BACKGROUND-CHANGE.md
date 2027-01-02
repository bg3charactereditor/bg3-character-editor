# Changing a character's background (1.3.0-dev background)

Working label only; not a release.

## How a Patch 8 save stores a background (evidence)

Read from the test saves (tav-bv821, honour, rosymorn, bard-lastlight-late, wyll-wild117 and others) and from the story script in StorySave.bin.

| What | Where | Notes |
|---|---|---|
| Background id | Globals.lsf, NewAge blob, `game.character_creation.v0.BackgroundComponent` | One 16-byte row per character. A byte search for every background GUID found only these rows and the keys of the goal history below. It is the only place a character's background is stored. |
| Skills and the `Background_X` passive | not stored | No `Background_` string and no boost rows for it in the save; the game rebuilds them from the background id when the save loads. |
| Background tag, custom character (Tav) | not stored in `game.tags.v0.OsirisComponent` | Rebuilt from the background id on load. |
| Background tag, origin characters | `game.tags.v0.OsirisComponent` (story tag list) | Gale has SAGE (dad18490), Shadowheart ACOLYTE (906d1961), and so on. |
| Inspiration goal tracking | StorySave.bin, `DB_GLO_Backgrounds_Players(CHARACTER, TAG)` and `DB_GLO_Backgrounds_Tags(TAG)` | Script GLO_Backgrounds adds a row when a character joins DB_Players (active party) and removes it only when the character leaves. Goal rewards check this row, so a change made outside the game leaves the old row in place. That is why Inspiration did not follow when only the name or id was changed. |
| Completed goal history | `game.background.v0.GoalsComponent` on the global savegame entity; story `DB_GLO_Backgrounds_Completed` and `_Blocked` | Kept per background for the whole game and shared by characters (Tav's and Gale's Sage goals sit together). It is not tied to one character's current background, so it is left as it is. |
| Background GUIDs in the story | none | The goal tables refer to backgrounds by tag (NAME_uuid). |

Ids checked in saves: Acolyte, Charlatan, Entertainer, Folk Hero, Guild Artisan, Haunted One, Noble, Outlander, Sage, Soldier. Criminal and Urchin come from public game data (bg3dnd backgrounds.json). When the game is installed, the editor reads Backgrounds.lsx/lsf from the game paks for names and tags.

## What the editor changes

1. BackgroundComponent: overwrites the 16-byte id in place.
2. An origin character's stored background tag: replaced in place in the story tag list. If the new tag is already in the list, the old one is removed instead.
3. If the character is in the active party: their `DB_GLO_Backgrounds_Players` row now points at the new tag, written in the same form as before (bare id or NAME_id), and `DB_GLO_Backgrounds_Tags` is recomputed. Only those two fact lists are rewritten and spliced. The editor first checks that rewriting the current facts gives the same bytes, and everything else in StorySave.bin stays byte-identical. The result is read back and checked.
4. A character who is not in the party needs no story change: the game adds their row from the new tag when they join.

Changing a background and then changing it back gives a StorySave.bin identical to the original byte for byte (test `ChangingBackAgainRestoresTheOriginalStoryBytes`).

## Who can change

- Custom characters (Tav): yes.
- Origin characters: yes, with a warning that their own scenes were written for their usual background.
- The Dark Urge and any Haunted One character: blocked. The Haunted One cannot be chosen as a new background.

## Not verified in game yet

- That the game rebuilds the skills, passive and Tav's tag from the new id on load.
- That the patched StorySave.bin loads.
- That Inspiration is awarded for the new background's goals.
