# Test suite: Core and Release sets

The automated tests are split into two sets with xUnit traits (`Category`):

| Set | Trait | When to run | Command |
|---|---|---|---|
| Core | `Category=Core` | Every build | `tools/run-tests.sh core` |
| Release / soak | `Category=Release` | Before a release, or after changes to level-ups, item adding or save layout | `tools/run-tests.sh release` |
| Both | (none) | Full check | `tools/run-tests.sh all` |

`tools/run-tests.sh` runs each test class in its own `dotnet test` process. This is required:
the Avalonia headless UI test classes each call `AppBuilder.SetupWithoutStarting()`, and running
several of them in one process fails with "Setup was already called on one of AppBuilder instances".
A plain `dotnet test --filter Category=Core` therefore fails on the UI classes; use the script, or run
one class at a time (`--filter "FullyQualifiedName~SomeTests.&(Category=Core)"`).

The tests read the sample saves from the testing-tools package, which they expect under `/tmp`
(for example `/tmp/forest`, `/tmp/shield-compare`) plus `/mnt/levelup-refsaves` and the Act 3 test
saves Skip A/B/C under `/mnt/act3-saves` (or `BG3_ACT3_SAVES`).

## What is in each set

- **Core** keeps at least one test for every feature and every past-bug regression.
- **Release** holds the heavy combination runs: large batches, whole-party and party-subset level-ups,
  endurance repeats and byte-identity sweeps. Each of these exercises behaviour that a smaller Core
  test already checks; the Release run adds the scale and the combinations.

Existing tests moved to Release:

| Test | Why Release |
|---|---|
| FreshSaveAddTests.The_fresh_save_accepts_a_full_57_kind_stress_add | Large batch; Core keeps Library_records_add_all_57_kinds_on_the_fresh_save_without_a_same_kind_donor |
| FreshSaveAddTests.The_fresh_save_accepts_the_43_companion_best_items | Large batch on the same fresh save |
| FreshSaveAddTests.The_fresh_save_accepts_the_98_deduplicated_capture_and_companion_items | Largest batch (110 s) |
| HeapPointerRelocationTests.Adding_200_items_in_one_pass_preserves_every_heap_pointer | Scale-up of the 97-item chained passes kept in Core |
| HeapPointerRelocationTests.Adding_1000_items_in_one_pass_preserves_every_heap_pointer | Scale-up of the same check |
| StatusBatchTests.The_full_102_item_batch_keeps_unique_status_handles_and_entity_references | Large batch; Core keeps the 25-item batch and the per-item status-handle checks |
| StatusBatchTests.Every_carried_item_on_the_fresh_save_can_be_added_without_sharing_a_status_handle | Whole-inventory sweep; Core keeps Every_carried_status_item_on_the_fresh_save_gets_its_own_handle |
| StatusBatchTests.The_stats_catalog_status_items_that_can_be_added_keep_unique_handles | Catalog-wide sweep |
| V35ItemExpansionTests.Adding_every_verified_unlock_on_the_clean_nautiloid_save_passes_integrity_checks | Whole-catalog add (77 s) |
| MultiCharLevelUpFixTests.Every_non_Fighter_character_takes_Fighter_in_one_save_B | Skip B copy of the whole-party batch; the Skip C case stays in Core (Skip C exposed the passive-name bug) |
| MultiCharLevelUpFixTests.Two_characters_each_take_several_levels_in_one_save (2 cases) | Combination run; Core keeps Several_levels_in_one_go_match_one_level_per_save and the pair tests |
| V130MergeEnduranceTests.Repeated_mixed_edits_of_one_save_stay_consistent | Endurance repeat (59 s) |

New Release tests (`ReleaseSoakTests`, 265 cases), made from the diagnostic soak runs used while fixing
the multi-character level-up bugs:

| Test | Cases | Checks |
|---|---|---|
| Party_subset_takes_Fighter_together_on_Skip_B | 256 | Every subset of 5 or more of the 9 characters on Skip B takes Fighter + Duelling together; export succeeds, source unchanged, package valid, level-up state has no problem |
| Whole_party_batch_matches_one_at_a_time | 6 | Whole party on Skip B and C, with no Level change, +1 and Level 12; each character's level-up records equal levelling one character per save |
| Single_character_level_ups_are_byte_identical_when_repeated | 3 | Every single-character level-up on Skip A, B and C written twice gives byte-identical saves and the same refusal messages |

## Merged or removed tests

| Old test (cases) | Change | Still covered by |
|---|---|---|
| StatusBatchTests.Adding_another_carried_item_that_already_has_a_status_gives_the_copy_its_own_handle (6 InlineData) | Merged into one Fact that loops the same 6 stats and calls the same assertion | Same test name, Core |
| StatusBatchTests.Adding_a_carried_status_item_from_the_forest_save_gives_the_copy_its_own_handle (4 InlineData) | Merged into one Fact that loops the same 4 stats | Same test name, Core |
| HellduskDonorIconTests.Helldusk_boots_add_to_the_Tav_Test_save_with_the_catalog_icon (Gale, Lae'zel) | Merged into one Fact that loops both characters through the unchanged body | Same test name, Core |
| V120RootFixTests.Last_Light_many_items_keeps_every_past_end_field (1) | Removed: same save, same export and same AssertPastEndFieldsKept check as the test beside it, which also checks hotbar flags and enum tables | V120RootFixTests.Last_Light_many_items_keeps_hotbar_flags_and_every_past_end_field, Core |
| MultiCharLevelUpFixTests.Every_non_Fighter_character_takes_Fighter_in_one_save (B, C) | Split, not removed: C stays Core, B moves to Release; both call the original body | ..._C (Core) and ..._B (Release) |

No test that was the only guard for a past bug was removed.

## Counts and runtimes

| Run | Tests | Result | Wall time |
|---|---|---|---|
| Old full suite (merged4) | 488 | 488 passed, 0 failed | 2726 s (45.4 min) |
| New Core | 465 | 465 passed, 0 failed, 0 skipped | 2205 s (36.7 min) |
| New Release | 278 | 278 passed (see below) | 2642 s (44.0 min) for the full release run |
| New Core + Release | 743 | all pass | about 81 min if run one after the other |

How the counts line up: the old suite had 488 cases. Merging three theories into single facts
removed 9 cases (5 + 3 + 1), and removing one duplicate removed 1, leaving 478. Of those, 465 are
Core and 13 are Release (12 moved tests, counting the two cases of `Two_characters_each_take_several_levels_in_one_save`,
plus the Skip B half of the split `Every_non_Fighter_character_takes_Fighter_in_one_save`).
The Release set adds 265 new soak cases (256 + 6 + 3), so it lists 278.

Core is about 8.7 minutes (19%) shorter than the old full suite. The Release set is long because of the
256 party-subset cases; it is meant for release checks, not every build.

Release run detail (`suite/results-new-release-20270101-004558`): FreshSaveAddTests 3, HeapPointerRelocationTests 2,
MultiCharLevelUpFixTests 3, StatusBatchTests 3, V130MergeEnduranceTests 1 and V35ItemExpansionTests 1 all passed.
ReleaseSoakTests passed all 256 party-subset cases and all 6 whole-party cases. Its byte-identity check failed on
Skip A and Skip B because of the new test itself, not the editor:

- Skip A contains only the custom character, and every level-up there is refused because the save has no level-up
  choice tables. The check required at least one successful level-up, which can never happen on A. It now accepts
  refusals on A as long as the refusal repeats identically.
- Skip B's own file already fails the layout check ("game.camp.v0.SettingsComponent" is not packed in the game's order),
  and an edit that does not rewrite that area keeps that layout. The check now fails a written save only when its
  layout problem differs from the source save's.

Rerun of just the three byte-identity cases after that change (`suite/results-byteid-20270101-014756`):
A passed (14 s), B passed (5 m 20 s), C passed (4 m 36 s). With those, all 278 Release cases pass.

## Coverage and mutation checks

### Code coverage (coverlet)

Coverlet line coverage was collected per test class for the old full suite and for the new suite.
FreshSaveAddTests is left out of the comparison: under coverlet it ran for more than 30 minutes at full CPU
without finishing (alone as well as in the full run), although it passes normally in about 5.5 minutes.
Its tests are unchanged apart from the category traits, and three of its large batches moved to Release, so
they still run in the Release set. The old run stopped at that class, so the comparison covers the 13 classes
that finished before it, run the same way on both sides:
ActionResourceNameTests, BackgroundChangeTests, BackgroundChangeUiTests, CampaignEditTests, CaptureKindTests,
CarriedItemNameTests, ChecksumTests, ContainerCatalogTests, EditorUiTests, EntityReferenceTests,
EquipOptionUiTests, EquipProficiencyTests and FeatAndSlotTests.

| Area | Lines | Old covered | New covered |
|---|---|---|---|
| All instrumented code | 26150 | 15369 (58.77%) | 15367 (58.76%) |
| Bg3Editor.Core | 17850 | 11634 (65.18%) | 11634 (65.18%) |
| Bg3Editor.App | 4618 | 2299 (49.78%) | 2297 (49.74%) |
| Other (LSLib subset) | 3682 | 1436 (39.00%) | 1436 (39.00%) |

The only difference is 2 lines in `Bg3Editor.App/WindowPlacement.cs` (lines 59-60, the branch that restores a
saved window position). No line is covered by the new run but not the old one. Those 2 lines depend on whether a
saved window position exists in the test profile, not on which tests run: in the old run they were hit by
BackgroundChangeUiTests, CarriedItemNameTests and EquipOptionUiTests, which are unchanged and still in Core.
`V37UiTests.Window_clamp_recenters_when_the_saved_position_is_off_screen` (Core) tests that branch directly.
The editor source is identical to merged4; only tests and `tools/run-tests.sh` changed.

### Mutation checks

Each past bug was put back, one at a time, in a scratch copy of the revision, and the Core tests were run
(the Core subset MultiCharLevelUpFixTests plus the pending-level classes, 18 tests). Each bug was caught:

| Reintroduced bug | Change made | Core test that failed | Failure |
|---|---|---|---|
| Level-up end-offset bug (NewAgeBlob.cs) | Removed the three skips that keep level-up array end offsets from being rewritten (`EndOfArrayOutside` in `RewriteRowPointers`, twice, and the `levelUpEnds` check in `RelocateMany`) | MultiCharLevelUpFixTests.Every_non_Fighter_character_takes_Fighter_in_one_save_C | Astarion's level-ups were not stored correctly (class list is not a verified layout) |
| Passive-name zero-byte bug (NewAgeBlob.cs) | Restored `if (MaskOverlaps(blocked, begin, end)) return;` without the `OnlyLeadingTerminatorOverlap` exception | MultiCharLevelUpFixTests.Every_non_Fighter_character_takes_Fighter_in_one_save_C | A heap pointer drifted off its record while the save was packed |
| Pending-level panel bug (MainWindow.LevelUp.cs) | `OfferedLevel` no longer reads the Level box as typed | V130MergeLevelUpPendingLevelUiTests.Typing_a_higher_level_unlocks_take_this_level_without_saving_first and .Keep_these_changes_and_lost_focus_refresh_the_level_up_section | both failed |

The scratch copies were deleted afterwards; the revision itself was not changed by these checks.


## Levels to 12 (levels-to-12 revision)

`LevelRefRegressionTests` compare the editor's output with the game's own level-up, for each level-reference save pair in research/levelrefs (BG3_LEVELREFS; the tests return early when those saves are absent, so run them with the saves bound):
- `Editor_level_matches_the_games_level` (Core, 75 cases): one level per case, editor vs the game's after-save, pointer-free (LevelUpCanonical), with the @80 prepared-spell tails normalised to FF (session data the game clears on load). Other characters must be unchanged.
- `Every_level_in_one_edit_matches_the_games_last_save` (Release, 7 cases): the whole chain written in one edit, compared level by level with the game's saves.

A test runner can bind the saves at /mnt/levelrefs and set BG3_LEVELREFS.
