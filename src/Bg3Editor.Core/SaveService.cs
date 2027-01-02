using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LSLib.LS;
using LSLib.LS.Enums;

namespace Bg3Editor.Core;

public sealed class SaveService
{
    private readonly List<SkippedItem> _skipped = new();
    private readonly List<string> _equipReport = new();
    private readonly List<EquipExpectation> _equipExpect = new();
    private int _itemsEquipped;
    private readonly HashSet<string> _equipTouched = new(StringComparer.OrdinalIgnoreCase);
    private int _itemsRequested;
    private int _itemsAdded;

    public const string GoldTemplate = "1c3c9c74-34a1-4685-989e-410dc080be6f";
    public static readonly string[] AbilityNames =
    {
        "Strength", "Dexterity", "Constitution", "Intelligence", "Wisdom", "Charisma"
    };

    // Only template IDs confirmed from the public format notes and the sample saves.
    private static bool InGameLayout(NewAgeBlob blob)
    {
        try { blob.VerifyGameLayout(); return true; }
        catch (SaveFormatException) { return false; }
    }

    private static readonly Dictionary<string, string> CompanionTemplates = new(StringComparer.OrdinalIgnoreCase)
    {
        ["3ed74f06-3c60-42dc-83f6-f034cb47c679"] = "Shadowheart",
        ["c7c13742-bacd-460a-8f65-f864fe41f255"] = "Astarion",
        ["2c76687d-93a2-477b-8b18-8a14b549304c"] = "Karlach",
        ["ad9af97d-75da-406a-ae13-7071c563f604"] = "Gale"
    };

    public IReadOnlyList<SaveListItem> ListSaves(string storyFolder)
    {
        var items = new List<SaveListItem>();
        foreach (var cheap in ListSaveFolders(storyFolder))
        {
            try
            {
                items.Add(ReadListItem(cheap.FolderPath, cheap.LsvPath));
            }
            catch
            {
                items.Add(UnreadableListItem(cheap.FolderPath, cheap.LsvPath));
            }
        }

        return items.OrderByDescending(i => i.SavedAt).ToList();
    }

    /// <summary>
    /// Lists saves from folder names and file times only. Leader, version, and
    /// whether the save can be edited are filled in later by ReadListItem.
    /// </summary>
    public IReadOnlyList<SaveListItem> ListSaveFolders(string storyFolder)
    {
        var items = new List<SaveListItem>();
        if (!Directory.Exists(storyFolder)) return items;

        foreach (var folder in Directory.GetDirectories(storyFolder))
        {
            try
            {
                var lsv = Directory.GetFiles(folder, "*.lsv").FirstOrDefault();
                if (lsv == null) continue;
                items.Add(new SaveListItem
                {
                    FolderPath = folder,
                    LsvPath = lsv,
                    SaveName = SaveNameFromFolder(folder, ""),
                    Leader = "Reading...",
                    SavedAt = File.GetLastWriteTime(lsv),
                    GameVersion = "",
                    Supported = true,
                    DetailsLoaded = false
                });
            }
            catch
            {
                items.Add(UnreadableListItem(folder, Directory.GetFiles(folder, "*.lsv").FirstOrDefault() ?? folder));
            }
        }

        return items.OrderByDescending(i => i.SavedAt).ToList();
    }

    public SaveListItem ReadListItem(string folder, string lsvPath)
    {
        var index = LspkPackage.ReadIndex(lsvPath);
        var info = ReadSaveInfo(index.ReadFile("SaveInfo.json"), index.ReadFile("meta.lsf"));
        string version = info.GameVersion;
        string? reason = UnsupportedReason(index.UsesZlib, index.HasZstd, version);
        string saveName = SaveNameFromFolder(folder, info.SaveName);
        return new SaveListItem
        {
            FolderPath = folder,
            LsvPath = lsvPath,
            SaveName = saveName,
            Leader = string.IsNullOrWhiteSpace(info.Leader) ? "Unknown" : info.Leader,
            SavedAt = File.GetLastWriteTime(lsvPath),
            GameVersion = version,
            Supported = reason == null,
            UnsupportedReason = reason,
            DetailsLoaded = true
        };
    }

    private static SaveListItem UnreadableListItem(string folder, string lsvPath) => new()
    {
        FolderPath = folder,
        LsvPath = lsvPath,
        SaveName = Path.GetFileName(folder),
        Leader = "Could not read",
        SavedAt = Directory.GetLastWriteTime(folder),
        GameVersion = "",
        Supported = false,
        UnsupportedReason = "This save could not be read.",
        DetailsLoaded = true
    };

    public LoadedSave Load(string path)
    {
        string lsvPath = SavePaths.ResolveLsv(path);
        return LoadPackage(lsvPath, LspkPackage.Read(lsvPath));
    }

    private LoadedSave LoadPackage(string lsvPath, LspkPackage package)
    {
        string folder = SavePaths.FolderOf(lsvPath);
        var info = ReadSaveInfo(package);
        string? reason = UnsupportedReason(package, info.GameVersion);
        if (reason != null) throw new SaveFormatException(reason);

        var globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
        var blob = NewAgeBlob.FromGlobals(globals);
        var characters = ReadCharacters(globals, blob, info);
        info.ApplyClasses(characters);
        bool canEditParty = PartyResourceStore.CanEdit(blob);
        return new LoadedSave
        {
            SourcePath = lsvPath,
            SourceFolder = folder,
            SaveName = SaveNameFromFolder(folder, info.SaveName),
            GameVersion = info.GameVersion,
            Leader = info.Leader,
            Characters = characters,
            Inspiration = canEditParty ? PartyResourceStore.ReadAmount(blob, PartyResourceStore.InspirationId) : 0,
            CanEditInspiration = canEditParty,
            Tadpoles = canEditParty ? PartyResourceStore.ReadAmount(blob, PartyResourceStore.TadpoleId) : 0,
            CanEditTadpoles = canEditParty,
            PartyGold = characters.Where(c => c.InParty).Sum(c => c.Gold),
            Campaign = CampaignRules.Read(package),
            Header = SaveHeader.Read(package),
            Globals = globals,
            CharacterData = blob
        };
    }

    private readonly List<string> _backgroundReport = new();

    public ExportResult Export(string sourcePath, SaveEditRequest edits, string? backupRoot = null, string? destinationStoryFolder = null, IProgress<string>? progress = null)
    {
        SaveTrace.Reset();
        string lsvPath = SavePaths.ResolveLsv(sourcePath);
        string sourceFolder = SavePaths.FolderOf(lsvPath);
        Dictionary<string, byte[]> originalBytes;
        using (SaveTrace.Measure("snapshot original"))
            originalBytes = SnapshotFolder(sourceFolder);

        progress?.Report("Reading the save.");
        LspkPackage package;
        LoadedSave loaded;
        using (SaveTrace.Measure("load and parse"))
        {
            package = LspkPackage.Read(lsvPath);
            loaded = LoadPackage(lsvPath, package);
        }
        Validate(loaded, edits);
        PrepareGoldAdds(loaded, edits);
        // v1.0.2: items are checked inside the add batch. A refused item is
        // skipped and listed, and the rest of the edit is still saved.
        _skipped.Clear();
        _backgroundReport.Clear();
        _equipReport.Clear();
        _equipExpect.Clear();
        _itemsEquipped = 0;
        _equipTouched.Clear();
        _itemsRequested = 0;
        _itemsAdded = 0;

        backupRoot ??= SavePaths.DefaultBackupRoot();
        string stamp = DateTime.Now.ToString("yyyy-MM-dd HHmmss");
        string backupFolder = UniqueBackupFolder(backupRoot, stamp, loaded.SaveName);
        progress?.Report("Backing up the original save.");
        using (SaveTrace.Measure("backup copy"))
            CopyDirectory(sourceFolder, backupFolder);

        destinationStoryFolder ??= Path.GetDirectoryName(sourceFolder)
            ?? throw new SaveFormatException("Could not find the saves folder.");

        string newSaveName = SaveNames.NextEditedName(destinationStoryFolder, loaded.SaveName);
        string prefix = FolderPrefix(sourceFolder);
        if (!string.IsNullOrWhiteSpace(edits.NewSaveName))
        {
            newSaveName = edits.NewSaveName.Trim();
            if (newSaveName.IndexOfAny(Path.GetInvalidFileNameChars().Concat(new[] { '\\', '/', ':', '*', '?', '"', '<', '>', '|' }).ToArray()) >= 0 || newSaveName.Length > 80)
                throw new SaveFormatException("The new save name has characters a save folder cannot use.");
            string wantedFolder = Path.Combine(destinationStoryFolder, string.IsNullOrEmpty(prefix) ? newSaveName : prefix + "__" + newSaveName);
            if (Directory.Exists(wantedFolder) || SaveNames.NameTaken(destinationStoryFolder, newSaveName))
                throw new SaveFormatException($"A save named \"{newSaveName}\" already exists, so nothing was written.");
        }
        string newFolderName = string.IsNullOrEmpty(prefix) ? newSaveName : prefix + "__" + newSaveName;
        string newFolder = Path.Combine(destinationStoryFolder, newFolderName);
        if (Directory.Exists(newFolder) || SaveNames.NameTaken(destinationStoryFolder, newSaveName))
        {
            newSaveName = SaveNames.NextEditedName(destinationStoryFolder, loaded.SaveName);
            newFolderName = string.IsNullOrEmpty(prefix) ? newSaveName : prefix + "__" + newSaveName;
            newFolder = Path.Combine(destinationStoryFolder, newFolderName);
        }
        if (Directory.Exists(newFolder) || SaveNames.NameTaken(destinationStoryFolder, newSaveName))
            throw new SaveFormatException("A save with that edited name already exists. Try again in a moment.");

        Directory.CreateDirectory(newFolder);
        try
        {
            bool changed = ApplyEdits(package, loaded, edits, progress);
            changed |= CampaignRules.Apply(package, edits);
            changed |= SaveHeader.Apply(package, edits);
            bool renamed = WriteSaveName(package, newSaveName);
            progress?.Report("Writing the new save.");
            byte[] output;
            using (SaveTrace.Measure("lspk write"))
                output = changed || renamed ? package.Write() : File.ReadAllBytes(lsvPath);

            // Read the written package back before keeping it.
            progress?.Report("Checking the new save.");
            using (SaveTrace.Measure("readback validation"))
            {
                var check = LspkPackage.Read(output);
                if (changed)
                {
                    var globals = LsfDocument.Read(check.Require("Globals.lsf").Uncompressed);
                    var written = NewAgeBlob.FromGlobals(globals);
                    written.VerifyChecksum();
                    var original = LspkPackage.Read(lsvPath);
                    var beforeGlobals = LsfDocument.Read(original.Require("Globals.lsf").Uncompressed);
                    foreach (var id in _equipTouched) edits.EquipTouched.Add(id);
                    SaveIntegrity.Verify(SaveIntegrity.Capture(NewAgeBlob.FromGlobals(beforeGlobals)), globals, written, edits);
                    if (_equipExpect.Count > 0)
                    {
                        using (SaveTrace.Measure("equip readback"))
                            EquipReadback.Verify(LoadPackage(lsvPath, original), LoadPackage(lsvPath, check), edits, _equipExpect);
                    }
                }
                if (edits.Characters.Any(c => c.NewBackground != null))
                    BackgroundChanger.AssertWritten(loaded, LoadPackage(lsvPath, check), check, edits);
                if (edits.Characters.Any(c => c.SkillChanges.Count > 0))
                    AssertSkills(loaded, LoadPackage(lsvPath, check), edits);
                if (renamed)
                    AssertSaveName(check, newSaveName);
                if (edits.HonourRuleset != null || !string.IsNullOrWhiteSpace(edits.Difficulty))
                    AssertCampaign(check, edits);
                if (edits.PlayHours != null || edits.PlayMinutes != null || edits.SyncHeader)
                    AssertHeader(check, edits);
            }

            string newLsv = Path.Combine(newFolder, newSaveName + ".lsv");
            File.WriteAllBytes(newLsv, output);
            if (_equipExpect.Count > 0 && !File.ReadAllBytes(newLsv).AsSpan().SequenceEqual(output))
                throw new SaveFormatException("The new save on disk does not match the checked copy, so it was not kept.");

            foreach (var file in Directory.GetFiles(sourceFolder))
            {
                string ext = Path.GetExtension(file);
                if (ext.Equals(".lsv", StringComparison.OrdinalIgnoreCase)) continue;
                string destName = ext.Equals(".webp", StringComparison.OrdinalIgnoreCase)
                    ? newSaveName + Path.GetExtension(file)
                    : Path.GetFileName(file);
                File.Copy(file, Path.Combine(newFolder, destName), overwrite: false);
            }
        }
        catch
        {
            TryDelete(newFolder);
            throw;
        }

        using (SaveTrace.Measure("confirm original unchanged"))
            AssertUnchanged(sourceFolder, originalBytes);
        SaveTrace.Report("export");
        return new ExportResult
        {
            BackupFolder = backupFolder,
            NewSaveFolder = newFolder,
            NewSaveName = newSaveName,
            ItemsRequested = _itemsRequested,
            ItemsAdded = _itemsAdded,
            ItemsEquipped = _itemsEquipped,
            EquipReport = _equipReport.ToList(),
            SkippedItems = RefusedItems.Merge(_skipped),
            BackgroundReport = _backgroundReport.ToList()
        };
    }

    public static string? UnsupportedReason(LspkPackage package, string gameVersion) =>
        UnsupportedReason(package.UsesZlib, package.Files.Any(f => f.Method == CompressionMethod.Zstd), gameVersion);

    public static string? UnsupportedReason(bool usesZlib, bool hasZstd, string gameVersion)
    {
        if (usesZlib || IsBeforePatch8(gameVersion))
        {
            return "This save is from before Patch 8, so it cannot be edited. Load it in the current game and save again, then open that new save here.";
        }
        if (!hasZstd)
        {
            return "This save does not use the Patch 8 save format. Load it in the current game and save again, then open that new save here.";
        }
        return null;
    }

    private bool ApplyEdits(LspkPackage package, LoadedSave loaded, SaveEditRequest edits, IProgress<string>? progress)
    {
        bool any = edits.Characters.Any(HasChange) || edits.Inspiration.HasValue || edits.Tadpoles.HasValue;
        if (!any) return false;

        var globalsFile = package.Require("Globals.lsf");
        var globals = LsfDocument.Read(globalsFile.Uncompressed);
        var root = globals.FindRoot("NewAge")!;
        var attr = globals.FindAttribute(root, "NewAge")!;
        var blob = new NewAgeBlob(attr.Value);
        var before = SaveIntegrity.Capture(blob);
        ItemCatalog? catalog = null;
        bool bonusWritten = false;
        bool passivesWritten = false;
        bool tagsWritten = false;
        var storyRequests = new List<StoryBackgroundPatch.Request>();
        bool skillsGrew = false;
        bool levelsWritten = false;
        _levelUps.Clear();
        bool packed = false;

        foreach (var edit in edits.Characters)
        {
            var member = loaded.Characters.First(c => c.EntityId == edit.EntityId);
            if (edit.Experience is int xp)
            {
                int row = blob.OwnerRow("game.experience.v0.ExperienceComponent", member.EntityIndex);
                blob.WriteU32("game.experience.v0.ExperienceComponent", row, 0, (uint)xp);
                blob.WriteU32("game.experience.v0.ExperienceComponent", row, 4, (uint)xp);
            }
            if (edit.Level is int level && level != member.EntitledLevel)
            {
                int row = blob.OwnerRow("game.experience.v0.AvailableLevelComponent", member.EntityIndex);
                blob.WriteU32("game.experience.v0.AvailableLevelComponent", row, 0, (uint)level);
            }
            if (edit.LevelUps.Count > 0)
            {
                int entitled = edit.Level ?? member.EntitledLevel;
                var levelState = LevelUpWriter.ReadState(blob, member.EntityIndex);
                LevelUpWriter.Apply(blob, member, edit.LevelUps, entitled, LevelUpCatalog(edits.GameFolder));
                _levelUps.Add((member, levelState, edit.LevelUps));
                levelsWritten = true;
            }
            if (edit.Abilities != null && edit.BaseAbilities != null)
                throw new SaveFormatException("Set either the final ability scores or the base ability scores, not both.");
            if (edit.Abilities != null)
            {
                ApplyAbilities(blob, member, edit.Abilities);
            }
            if (edit.BaseAbilities != null)
            {
                ApplyBaseAbilities(blob, member, edit.BaseAbilities);
            }
            if (edit.Gold is int gold && FindGoldStacks(blob, globals, member.EntityIndex).Count > 0)
            {
                ApplyGold(blob, globals, member, gold);
            }
            if (edit.Approval is int approval)
            {
                ApplyApproval(blob, member, approval);
            }
            if (edit.StackAmounts != null)
            {
                foreach (var pair in edit.StackAmounts)
                {
                    ApplyStackAmount(blob, pair.Key, pair.Value);
                }
            }
            if (edit.AddedFeats.Count > 0 || edit.AddedBonusFeats.Count > 0)
            {
                string? gameFolder = edits.GameFolder ?? GameInstall.Find();
                if (string.IsNullOrWhiteSpace(gameFolder))
                    throw new SaveFormatException("Adding a feat needs the Baldur's Gate 3 game folder, so the feat list can be read.");
                var feats = GameFeatCatalog.Read(gameFolder);
                foreach (var featName in edit.AddedFeats)
                {
                    var feat = feats.Find(featName)
                        ?? throw new SaveFormatException(FeatNames.MissingFeatMessage(featName));
                    FeatProgression.AddFeat(blob, member, feat, feats);
                }
                foreach (var featName in edit.AddedBonusFeats)
                {
                    var feat = feats.Find(featName)
                        ?? throw new SaveFormatException(FeatNames.MissingFeatMessage(featName));
                    FeatProgression.AddBonusFeat(blob, member, feat, feats);
                    bonusWritten = true;
                }
            }
            if (edit.AddedSpells.Count > 0 || edit.RemovedSpells.Count > 0)
                SpellBookStore.RefuseEdit();
            if (edit.RemovedPassives.Count > 0 || edit.AddedPassives.Count > 0)
            {
                foreach (var passive in edit.RemovedPassives)
                    ScriptPassiveStore.Remove(blob, member.EntityIndex, ResolveScriptPassive(loaded, passive), member.DisplayName);
                foreach (var passive in edit.AddedPassives)
                {
                    string id = ResolveScriptPassive(loaded, passive);
                    if (ScriptPassiveStore.Read(blob, member.EntityIndex).Any(name => name.Equals(id, StringComparison.OrdinalIgnoreCase)))
                        throw new SaveFormatException($"{member.DisplayName} already has the {PassiveNames.Display(id)} passive.");
                    ScriptPassiveStore.Add(blob, member.EntityIndex, id, member.DisplayName);
                }
                passivesWritten = true;
            }
            if (edit.RemovedTags.Count > 0 || edit.AddedTags.Count > 0)
            {
                foreach (var tag in edit.RemovedTags)
                    OsirisTagStore.Remove(blob, member.EntityIndex, TagCatalog.ResolveRemovable(tag, member.StoryTags), member.DisplayName);
                foreach (var tag in edit.AddedTags)
                    OsirisTagStore.Add(blob, member.EntityIndex, TagCatalog.Resolve(tag), member.DisplayName);
                passivesWritten = true;
                tagsWritten = true;
            }
            if (edit.NewBackground != null)
                storyRequests.Add(BackgroundChanger.ApplyToCharacterData(blob, member, edit, edits.GameFolder, _backgroundReport));
            if (edit.ResourceEdits.Count > 0)
            {
                foreach (var resource in edit.ResourceEdits)
                    ActionResourceStore.Apply(blob, member, resource);
            }
            if (edit.SkillChanges.Count > 0)
            {
                int poolBefore = blob.ByName.TryGetValue(SkillProficiencyStore.ValueTable, out var pool) ? pool.RowCount : 0;
                SkillProficiencyService.Apply(blob, member.EntityIndex, edit.SkillChanges, member.DisplayName, ScriptPassiveStore.Read(blob, member.EntityIndex));
                // A level-up on the same character is checked again after packing; its earlier levels now carry the swapped skills.
                int levelUpIndex = _levelUps.FindIndex(x => x.Member.EntityIndex == member.EntityIndex);
                if (levelUpIndex >= 0)
                {
                    var queued = _levelUps[levelUpIndex];
                    _levelUps[levelUpIndex] = (queued.Member, LevelUpWriter.WithSkillEdits(queued.Before, LevelUpWriter.ReadState(blob, member.EntityIndex), member.DisplayName), queued.Picks);
                }
                if (blob.Require(SkillProficiencyStore.ValueTable).RowCount != poolBefore) skillsGrew = true;
            }
            if (edit.RemoveStartingItems || (edit.AddedItems != null && edit.AddedItems.Count > 0))
            {
                var beforeKeys = InventoryGuard.SnapshotKeys(blob);
                var editedInventories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (edit.RemoveStartingItems)
                {
                    foreach (var inventory in InventoriesTouchedByRemoval(blob, member.EntityId))
                        editedInventories.Add(inventory);
                    ItemRemover.RemoveStartingItems(globals, blob, member.EntityId);
                    blob.RefreshChecksum();
                    blob = new NewAgeBlob(blob.WrittenBytes());
                }
                bool packedByBatch = false;
                if (edit.AddedItems != null)
                {
                    catalog ??= ItemCatalog.FromSave(globals, blob, edits.GameFolder ?? GameInstall.Find());
                    var batch = new List<(CatalogItem Item, int Amount)>();
                    var names = new List<string>();
                    var batchAddition = new List<int>();
                    int additionIndex = -1;
                    foreach (var addition in edit.AddedItems)
                    {
                        additionIndex++;
                        var item = (!string.IsNullOrWhiteSpace(addition.Template) ? catalog.Find(addition.Template) : null)
                            ?? catalog.Find(addition.Stats);
                        if (item == null)
                        {
                            string missing = $"{addition.DisplayName} is not an item this editor can add.";
                            _itemsRequested++;
                            _skipped.Add(new SkippedItem
                            {
                                DisplayName = RefusedItems.DisplayNameFor(addition.DisplayName, addition.Template, addition.Stats),
                                Template = addition.Template,
                                Stats = addition.Stats,
                                CharacterName = member.DisplayName,
                                Reason = RefusedItems.Explain(missing),
                                Detail = missing
                            });
                            continue;
                        }
                        int copies = item.Stackable ? 1 : Math.Max(1, addition.Amount);
                        int stackAmount = item.Stackable ? addition.Amount : 1;
                        for (int n = 0; n < copies; n++)
                        {
                            batch.Add((item, stackAmount));
                            names.Add(addition.DisplayName);
                            batchAddition.Add(additionIndex);
                        }
                    }
                    if (batch.Count > 0)
                    {
                        progress?.Report($"Adding {batch.Count} item(s) to {member.DisplayName}.");
                        var itemProgress = progress == null ? null : new InlineProgress<(int Done, int Total)>(p =>
                        {
                            if (p.Done == p.Total || p.Done % 25 == 0)
                                progress.Report($"Adding items to {member.DisplayName}: {p.Done:N0} of {p.Total:N0}.");
                        });
                        ItemAdder.BatchAddResult added;
                        using (SaveTrace.Measure("add item batch"))
                            added = ItemAdder.AddBatchSkipping(globals, blob, member.EntityId, batch, itemProgress);
                        blob = added.Blob;
                        _itemsRequested += batch.Count;
                        _itemsAdded += added.Added.Count;
                        foreach (var refusal in added.Refused)
                        {
                            var item = refusal.Item;
                            _skipped.Add(new SkippedItem
                            {
                                DisplayName = RefusedItems.DisplayNameFor(names[refusal.Index], item.Template, item.Stats),
                                Template = item.Template,
                                Stats = item.Stats,
                                CharacterName = member.DisplayName,
                                Reason = RefusedItems.Explain(refusal.Message),
                                Detail = RefusedItems.SkipDetail(refusal.Message)
                            });
                        }
                        packedByBatch = true;
                        if (edit.AddedItems.Any(a => !string.IsNullOrWhiteSpace(a.EquipGearSlot)))
                        {
                            progress?.Report($"Equipping items on {member.DisplayName}.");
                            using (SaveTrace.Measure("equip items"))
                                ApplyEquip(globals, blob, member, edit, added, batchAddition);
                            blob.RefreshChecksum();
                            blob.PackToGameLayout();
                        }
                    }
                    else if (edit.AddedItems.Any(a => !string.IsNullOrWhiteSpace(a.EquipGearSlot)))
                    {
                        foreach (var a in edit.AddedItems.Where(a => !string.IsNullOrWhiteSpace(a.EquipGearSlot)))
                            _equipReport.Add(a.DisplayName + " was not added, so it was not equipped.");
                    }
                    foreach (var inventory in InventoriesOwnedBy(blob, member.EntityId))
                        editedInventories.Add(inventory);
                }
                progress?.Report("Packing the character data.");
                if (!packedByBatch)
                {
                    using (SaveTrace.Measure("newage checksum"))
                        blob.RefreshChecksum();
                    using (SaveTrace.Measure("newage pack"))
                        blob.PackToGameLayout();
                }
                using (SaveTrace.Measure("verify packed layout"))
                    blob.VerifyGameLayout();
                using (SaveTrace.Measure("inventory validate"))
                    InventoryGuard.Validate(blob);
                using (SaveTrace.Measure("inventory unchanged check"))
                    InventoryGuard.AssertOnlyEditedInventoriesChanged(blob, beforeKeys, editedInventories);
                packed = true;
            }
        }

        foreach (var edit in edits.Characters)
        {
            if (edit.Gold is not int gold) continue;
            var member = loaded.Characters.First(c => c.EntityId == edit.EntityId);
            ApplyGold(blob, globals, member, gold);
        }

        bool grewParty = false;
        if (edits.Inspiration is int inspiration)
            grewParty |= PartyResourceStore.Apply(blob, PartyResourceStore.InspirationId, inspiration, PartyResourceStore.InspirationCap, "Inspiration");
        if (edits.Tadpoles is int tadpoles)
            grewParty |= PartyResourceStore.Apply(blob, PartyResourceStore.TadpoleId, tadpoles, PartyResourceStore.TadpoleCap, "Unspent Illithid Tadpoles");

        if ((bonusWritten || passivesWritten || grewParty || skillsGrew || levelsWritten) && !packed)
        {
            progress?.Report("Packing the character data.");
            using (SaveTrace.Measure("newage pack"))
                blob.PackToGameLayout();
            using (SaveTrace.Measure("verify packed layout"))
                blob.VerifyGameLayout();
            packed = true;
        }
        else if (packed && (grewParty || levelsWritten || !InGameLayout(blob)))
        {
            // A character edited after an earlier character's items were packed can move a table out of the game's order
            // (a passive, a bonus feat, a grown skill pool or a background); pack once more so the whole block is in order.
            progress?.Report("Packing the character data.");
            using (SaveTrace.Measure("newage pack"))
                blob.PackToGameLayout();
            using (SaveTrace.Measure("verify packed layout"))
                blob.VerifyGameLayout();
        }

        if (edits.Inspiration is int wantedInspiration
            && PartyResourceStore.ReadAmount(blob, PartyResourceStore.InspirationId) != wantedInspiration)
            throw new SaveFormatException("Inspiration was not stored, so the save was not kept.");
        if (edits.Tadpoles is int wantedTadpoles
            && PartyResourceStore.ReadAmount(blob, PartyResourceStore.TadpoleId) != wantedTadpoles)
            throw new SaveFormatException("Unspent Illithid Tadpoles were not stored, so the save was not kept.");

        foreach (var (levelMember, levelState, levelPicks) in _levelUps)
            LevelUpWriter.Check(blob, levelMember, levelState, levelPicks);
        if (bonusWritten)
            AssertBonusFeats(blob, loaded, edits);
        if (passivesWritten)
            AssertPassives(blob, loaded, edits);
        if (tagsWritten)
            AssertTags(blob, loaded, edits);

        foreach (var id in _equipTouched) edits.EquipTouched.Add(id);
        using (SaveTrace.Measure("save integrity"))
            SaveIntegrity.Verify(before, globals, blob, edits);

        using (SaveTrace.Measure("newage checksum"))
        {
            blob.RefreshChecksum();
            blob.VerifyChecksum();
        }
        globals.ReplaceScratchBuffer(attr, blob.WrittenBytes());
        using (SaveTrace.Measure("lsf serialize"))
            package.Replace("Globals.lsf", globals.Write());
        if (storyRequests.Count > 0)
        {
            using (SaveTrace.Measure("story background patch"))
                BackgroundChanger.ApplyToStory(package, storyRequests, _backgroundReport);
        }
        foreach (var (levelMember, levelState, levelPicks) in _levelUps)
            LevelUpWriter.UpdateSaveInfo(package, levelMember, levelState.Level, levelState.Level + levelPicks.Count, levelPicks);

        return true;
    }

    private readonly List<(PartyMember Member, LevelUpWriter.State Before, List<LevelUpPick> Picks)> _levelUps = new();

    /// <summary>Game feat data for level-up feat picks, when the game folder can be found. Null is fine: the built-in list is used.</summary>
    private static GameFeatCatalog? LevelUpCatalog(string? gameFolder)
    {
        try
        {
            string? folder = gameFolder ?? GameInstall.Find();
            return string.IsNullOrWhiteSpace(folder) ? null : GameFeatCatalog.Read(folder);
        }
        catch (SaveFormatException) { return null; }
        catch (IOException) { return null; }
    }

    /// <summary>
    /// "Equip it for me": moves newly added gear-set items from the bags into equipment slots and
    /// moves what they replace into the same character's bags. Placement only.
    /// </summary>
    private void ApplyEquip(LsfDocument globals, NewAgeBlob blob, PartyMember member, CharacterEdit edit, ItemAdder.BatchAddResult added, List<int> batchAddition)
    {
        var entityFor = new Dictionary<int, string>();
        foreach (var (index, entityId) in added.Added)
        {
            int a = batchAddition[index];
            entityFor.TryAdd(a, entityId);
        }
        var requests = new List<EquipRequest>();
        for (int a = 0; a < edit.AddedItems!.Count; a++)
        {
            var addition = edit.AddedItems[a];
            if (string.IsNullOrWhiteSpace(addition.EquipGearSlot)) continue;
            if (!entityFor.ContainsKey(a))
            {
                _equipReport.Add(member.DisplayName + ": " + addition.DisplayName + " was not added, so it was not equipped.");
                continue;
            }
            requests.Add(new EquipRequest { Index = a, GearSlot = addition.EquipGearSlot, Template = addition.Template, Stats = addition.Stats, Name = addition.DisplayName });
        }
        if (requests.Count == 0) return;
        var inv = ItemEquipper.FindInventories(blob, member.EntityId);
        var character = GearEquipSetup.Character(globals, blob, member);
        var plan = GearEquipPlanner.Plan(character, requests, edit.EquipKeepTemplates);
        if (inv != null) { _equipTouched.Add(inv.EquipmentId); _equipTouched.Add(inv.BagsId); }
        foreach (var r in plan.ExtraRemovals) _equipTouched.Add(r.Item.EntityId);
        foreach (var d in plan.Equipped) { _equipTouched.Add(entityFor[d.Request.Index]); if (d.TakesOff != null) _equipTouched.Add(d.TakesOff.EntityId); }
        byte[]? wielded = ItemEquipper.WieldedValue(blob, member.EntityIndex);
        foreach (var removal in plan.ExtraRemovals)
        {
            ushort key = ItemEquipper.MoveWornToBags(blob, inv!, removal.Item.EntityId, wielded);
            _equipExpect.Add(new EquipExpectation(member.EntityId, removal.Item.EntityId, false, -1, wielded));
            _equipReport.Add(member.DisplayName + ": took off " + removal.Item.Name + " (now in the bags). " + removal.Reason);
            _ = key;
        }
        foreach (var d in plan.Equipped)
        {
            string itemId = entityFor[d.Request.Index];
            if (d.TakesOff != null)
            {
                var now = ItemEquipper.Entries(blob, inv!.Equipment).Where(e => e.Key == d.Slot).Select(e => ItemEquipper.SlotItem(blob, e.SlotData)).ToList();
                if (now.Count != 1 || !now[0].Equals(d.TakesOff.EntityId, StringComparison.OrdinalIgnoreCase))
                    throw new SaveFormatException("An equipment slot changed while items were being equipped, so the save was not kept.");
                ItemEquipper.MoveWornToBags(blob, inv, d.TakesOff.EntityId, wielded);
                _equipExpect.Add(new EquipExpectation(member.EntityId, d.TakesOff.EntityId, false, -1, wielded));
            }
            ItemEquipper.PutOn(blob, inv!, member.EntityId, itemId, (ushort)d.Slot);
            _equipExpect.Add(new EquipExpectation(member.EntityId, itemId, true, d.Slot, null));
            _itemsEquipped++;
            _equipReport.Add(member.DisplayName + ": " + EquipSlots.Label(d.Slot) + " now " + d.Request.Name
                + (d.TakesOff != null ? "; " + d.TakesOff.Name + " moved to the bags." : "."));
        }
        foreach (var d in plan.InBags)
        {
            string itemId = entityFor[d.Request.Index];
            _equipExpect.Add(new EquipExpectation(member.EntityId, itemId, false, -1, null));
            _equipReport.Add(member.DisplayName + ": " + d.Request.Name + " stays in the bags. " + d.Reason + (d.BagNote.Length > 0 ? " " + d.BagNote : ""));
        }
        foreach (var w in plan.ProficiencyWarnings) _equipReport.Add("Warning: " + w);
        InventoryGuard.Validate(blob);
    }

    private static void ApplyAbilities(NewAgeBlob blob, PartyMember member, AbilityScores wanted)
    {
        int creationRow = blob.OwnerRow("game.character_creation.v1.CharacterCreationStatsComponent", member.EntityIndex);
        int statsRow = blob.OwnerRow("game.stats.v3.StatsComponent", member.EntityIndex);
        var row = blob.Row("game.character_creation.v1.CharacterCreationStatsComponent", creationRow);
        ulong begin = BinaryUtil.U64(row, 72);
        ulong end = BinaryUtil.U64(row, 80);
        if (end - begin != 28)
            throw new SaveFormatException($"{member.DisplayName}'s ability points could not be edited.");

        int at = blob.DataOffset(begin);
        var current = member.Abilities.ToArray();
        var target = wanted.ToArray();
        for (int i = 0; i < 6; i++)
        {
            int delta = target[i] - current[i];
            int points = member.AllocatedPoints[i] + delta;
            if (points < 0)
                throw new SaveFormatException($"{member.DisplayName}'s {AbilityNames[i]} cannot go that low without removing bonuses this editor does not change.");
            BinaryUtil.WriteU32(blob.Bytes, at + (i + 1) * 4, (uint)points);
            blob.WriteU32("game.stats.v3.StatsComponent", statsRow, 8 + i * 4, (uint)target[i]);
        }
    }

    private static void ApplyBaseAbilities(NewAgeBlob blob, PartyMember member, AbilityScores wanted)
    {
        int creationRow = blob.OwnerRow("game.character_creation.v1.CharacterCreationStatsComponent", member.EntityIndex);
        int statsRow = blob.OwnerRow("game.stats.v3.StatsComponent", member.EntityIndex);
        var row = blob.Row("game.character_creation.v1.CharacterCreationStatsComponent", creationRow);
        ulong begin = BinaryUtil.U64(row, 72);
        ulong end = BinaryUtil.U64(row, 80);
        if (end - begin != 28)
            throw new SaveFormatException($"{member.DisplayName}'s ability points could not be edited.");

        int at = blob.DataOffset(begin);
        var target = wanted.ToArray();
        for (int i = 0; i < 6; i++)
        {
            int points = target[i] - 8;
            if (points < 0)
                throw new SaveFormatException($"{member.DisplayName}'s base {AbilityNames[i]} cannot go below 8.");
            int displayed = target[i] + member.AbilityBonuses[i];
            if (displayed < 1 || displayed > 30)
                throw new SaveFormatException($"{member.DisplayName}'s {AbilityNames[i]} would become {displayed} after bonuses, which is outside 1 to 30.");
            BinaryUtil.WriteU32(blob.Bytes, at + (i + 1) * 4, (uint)points);
            blob.WriteU32("game.stats.v3.StatsComponent", statsRow, 8 + i * 4, (uint)displayed);
        }
    }

    private void ApplyGold(NewAgeBlob blob, LsfDocument globals, PartyMember member, int gold)
    {
        var stacks = FindGoldStacks(blob, globals, member.EntityIndex);
        if (stacks.Count == 0)
        {
            if (gold == 0) return;
            throw new SaveFormatException($"{member.DisplayName} is not carrying gold, and a gold stack could not be added.");
        }

        int remaining = gold;
        for (int i = 0; i < stacks.Count; i++)
        {
            int amount = i == 0 ? remaining : 0;
            WriteStackAmount(blob, stacks[i], amount);
        }
    }

    private static void ApplyApproval(NewAgeBlob blob, PartyMember member, int approval)
    {
        if (!blob.TryOwnerRow("game.approval.v0.Ratings", member.EntityIndex, out int row))
            throw new SaveFormatException($"{member.DisplayName} has no approval rating to edit.");
        var ratingRow = blob.Row("game.approval.v0.Ratings", row);
        ulong begin = BinaryUtil.U64(ratingRow, 16);
        ulong end = BinaryUtil.U64(ratingRow, 24);
        if (begin == ulong.MaxValue || end <= begin || (end - begin) % 4 != 0)
            throw new SaveFormatException($"{member.DisplayName} has no approval rating yet.");
        int at = blob.DataOffset(begin);
        BinaryUtil.WriteI32(blob.Bytes, at, approval);
    }

    private static void ApplyStackAmount(NewAgeBlob blob, string itemEntity, int amount)
    {
        if (!blob.EntityIndex.TryGetValue(itemEntity, out int entity))
            throw new SaveFormatException("An inventory item could not be found.");
        if (!TryFindStackEntry(blob, entity, out int entryOffset))
            throw new SaveFormatException("That item's count cannot be changed.");
        BinaryUtil.WriteU32(blob.Bytes, entryOffset + 4, (uint)amount);
    }

    private List<PartyMember> ReadCharacters(LsfDocument globals, NewAgeBlob blob, SaveInfo info)
    {
        var creators = ReadCharacterCreators(globals);
        var members = new List<PartyMember>();
        var seen = new HashSet<int>();

        if (blob.ByName.TryGetValue("game.experience.v0.ExperienceComponent", out var xp) && xp.Owners != null)
        {
            for (int row = 0; row < xp.RowCount; row++)
            {
                int entity = xp.Owners[row];
                seen.Add(entity);
                members.Add(ReadMember(globals, blob, creators, info, entity, inParty: true));
            }
        }

        if (blob.ByName.TryGetValue("game.character_creation.v1.CharacterCreationStatsComponent", out var creation) && creation.Owners != null)
        {
            foreach (int entity in creation.Owners)
            {
                if (!seen.Add(entity)) continue;
                if (!blob.TryOwnerRow("game.stats.v0.LevelComponent", entity, out _)) continue;
                members.Add(ReadMember(globals, blob, creators, info, entity, inParty: false));
            }
        }

        return members;
    }

    private PartyMember ReadMember(
        LsfDocument globals,
        NewAgeBlob blob,
        Dictionary<string, CharacterCreator> creators,
        SaveInfo info,
        int entity,
        bool inParty)
    {
        string entityId = blob.Entities[entity].ToText();
        creators.TryGetValue(entityId, out var creator);
        string name = ReadCustomName(blob, entity);
        if (string.IsNullOrWhiteSpace(name) && creator != null && CompanionTemplates.TryGetValue(creator.TemplateId, out var companion))
            name = companion;
        if (string.IsNullOrWhiteSpace(name))
            name = info.NameFor(creator?.TemplateId, entityId) ?? (inParty ? "Party member" : "Companion");

        // An origin character played by the player (for example Wyll) has no custom name and is
        // not a companion template, so it used to show as "Party member". Its origin tag names it.
        string fallbackName = "";
        if (name == "Party member" || name == "Companion")
        {
            string? origin = OriginNameFromTags(OsirisTagStore.Read(blob, entity))
                ?? OriginNameFromSaveInfo(info, blob, creators, entity, inParty);
            if (origin != null)
            {
                fallbackName = name;
                name = origin;
            }
        }

        int level = 1;
        if (blob.TryOwnerRow("game.stats.v0.LevelComponent", entity, out int levelRow))
            level = (int)blob.ReadU32("game.stats.v0.LevelComponent", levelRow, 0);
        int entitled = level;
        if (blob.TryOwnerRow("game.experience.v0.AvailableLevelComponent", entity, out int entitledRow))
            entitled = (int)blob.ReadU32("game.experience.v0.AvailableLevelComponent", entitledRow, 0);

        int experience = 0;
        if (blob.TryOwnerRow("game.experience.v0.ExperienceComponent", entity, out int xpRow))
            experience = (int)blob.ReadU32("game.experience.v0.ExperienceComponent", xpRow, 4);

        var abilities = new int[6];
        if (blob.TryOwnerRow("game.stats.v3.StatsComponent", entity, out int statsRow))
        {
            for (int i = 0; i < 6; i++)
                abilities[i] = (int)blob.ReadU32("game.stats.v3.StatsComponent", statsRow, 8 + i * 4);
        }

        var points = ReadAllocatedPoints(blob, entity);
        var stacks = ReadStacks(globals, blob, entity);
        int gold = stacks.Where(s => s.IsGold).Sum(s => s.Amount);
        int? approval = ReadApproval(blob, entity);
        var featLevels = FeatProgression.ReadLevels(blob, entity, null);
        var chosenFeats = FeatProgression.ReadFeats(blob, entity, null);
        var scriptPassives = ReadScriptPassives(blob, entity);
        var spells = ReadKnownSpells(blob, entity, out string spellNote);
        var storyTags = OsirisTagStore.Read(blob, entity);
        string backgroundId = BackgroundStore.Read(blob, entity) ?? "";
        string originId = BackgroundStore.ReadOrigin(blob, entity) ?? "";
        string raceId = ReadRaceId(blob, entity);

        return new PartyMember
        {
            BackgroundId = backgroundId,
            OriginId = originId,
            StoryUuid = creator?.Uuid ?? "",
            BackgroundRole = BackgroundCatalog.RoleOf(backgroundId, originId, name, storyTags),
            EntityId = entityId,
            EntityIndex = entity,
            RaceId = raceId,
            DisplayName = name,
            Role = inParty ? "In the party" : "At camp",
            InParty = inParty,
            Level = level,
            EntitledLevel = entitled,
            Experience = experience,
            Abilities = AbilityScores.FromArray(abilities),
            BaseAbilities = AbilityScores.FromArray(points.Select(p => 8 + p).ToArray()),
            AllocatedPoints = points,
            AbilityBonuses = abilities.Select((score, i) => score - 8 - points[i]).ToArray(),
            Gold = gold,
            CanEditGold = true,
            Approval = approval,
            CanEditApproval = approval.HasValue,
            Stacks = stacks.Where(s => !s.IsGold).ToList(),
            CarriedItems = ReadCarriedNames(globals, blob, entity),
            Feats = chosenFeats,
            BonusFeats = FeatNames.MatchBonusFeats(scriptPassives, chosenFeats, null),
            ScriptPassives = scriptPassives,
            ToggledPassives = ReadToggledPassives(blob, entity),
            StoryTags = OsirisTagStore.Read(blob, entity),
            FallbackName = fallbackName,
            CanEditTags = OsirisTagStore.TryRead(blob, entity) != null,
            KnownSpells = spells,
            SpellNote = spellNote,
            Resources = ReadResources(blob, entity),
            FreeFeatSlots = FeatProgression.CountFreeSlots(featLevels),
            CanEditFeats = featLevels.Count > 0,
            CanAddBonusFeats = ScriptPassiveStore.TablePresent(blob),
            CanEditResources = blob.TryOwnerRow(ActionResourceStore.Table, entity, out _),
            Skills = SkillProficiencyService.Read(blob, entity, scriptPassives),
            FeatNote = FeatProgression.Note(featLevels, featLevels.Count > 0)
        };
    }

    /// <summary>The character's race ID from game.race.v0.RaceComponent (a 16-byte ID per character), or "".</summary>
    private static string ReadRaceId(NewAgeBlob blob, int entity)
    {
        const string table = "game.race.v0.RaceComponent";
        try
        {
            if (!blob.ByName.TryGetValue(table, out var t) || t.RowLength != 16 || t.Owners == null) return "";
            if (!blob.TryOwnerRow(table, entity, out int row)) return "";
            return new LarianGuid(blob.Row(table, row).ToArray()).ToText();
        }
        catch { return ""; }
    }

    /// <summary>The character's race, from the race name the game wrote for the party or the race ID.</summary>
    /// <summary>
    /// v1.3 merge: a character's skill sheet as the game will rebuild it after this edit's queued background
    /// change and passive adds or removals (racial traits, bonus passives). Null when skills could not be read.
    /// </summary>
    public static SkillSheet? QueuedSkillSheet(PartyMember member, CharacterEdit? edit)
    {
        if (member.Skills == null) return null;
        if (edit == null) return member.Skills;
        string? backgroundId = edit.NewBackground == null ? null : BackgroundCatalog.Find(edit.NewBackground)?.Id;
        return SkillProficiencyService.WithQueued(member.Skills, backgroundId, PassiveIdsForSkills(edit.AddedPassives), PassiveIdsForSkills(edit.RemovedPassives));
    }

    /// <summary>v1.3 merge: notes about the character's own skill picks after a queued background change (empty when none).</summary>
    public static List<string> BackgroundSkillNotes(PartyMember member, CharacterEdit edit)
    {
        if (member.Skills == null || edit.NewBackground == null) return new List<string>();
        var after = QueuedSkillSheet(member, edit)!;
        return SkillProficiencyService.QueuedChangeNotes(member.DisplayName, member.Skills, after, edit.SkillChanges);
    }

    private static List<string> PassiveIdsForSkills(IEnumerable<string>? texts) =>
        (texts ?? Enumerable.Empty<string>())
            .Select(t => SkillSources.Passive(t) != null ? t : RacialTraitCatalog.FindPassive(t)?.Id ?? t)
            .ToList();

    public static RaceInfo RaceOf(PartyMember member) => RacialTraitCatalog.Race(member.Race, member.RaceId);

    /// <summary>
    /// Checks racial traits added for one character: refusals throw; the warnings are returned so the
    /// caller can show them and ask for confirmation.
    /// </summary>
    public static List<string> CheckRacialTraits(PartyMember member, IReadOnlyList<string> added, IReadOnlyList<string> removed, GameFeatCatalog? catalog)
    {
        var warnings = new List<string>();
        var race = RaceOf(member);
        var stored = member.ScriptPassives.Where(p => !removed.Any(r => r.Equals(p, StringComparison.OrdinalIgnoreCase))).ToList();
        var pending = new List<string>();
        foreach (var text in added)
        {
            var trait = RacialTraitCatalog.FindPassive(text, catalog);
            if (trait == null) continue;
            var (refuse, ws) = RacialTraitCatalog.Check(trait, member.DisplayName, race, stored, pending, catalog);
            if (refuse.Length > 0) throw new SaveFormatException(refuse);
            pending.Add(trait.Id);
            foreach (var w in ws) if (!warnings.Contains(w)) warnings.Add(w);
        }
        if (warnings.Count > 0 && !warnings.Contains(RacialTraitCatalog.GeneralNote))
            warnings.Add(RacialTraitCatalog.GeneralNote);
        return warnings;
    }

    private static GameFeatCatalog? TryGameCatalog(SaveEditRequest edits)
    {
        try
        {
            string? folder = edits.GameFolder ?? GameInstall.Find();
            return string.IsNullOrWhiteSpace(folder) ? null : GameFeatCatalog.Read(folder);
        }
        catch { return null; }
    }

    private static List<string> ReadScriptPassives(NewAgeBlob blob, int entity)
    {
        try { return ScriptPassiveStore.Read(blob, entity); }
        catch (SaveFormatException) { return new List<string>(); }
    }

    private static List<ToggledPassive> ReadToggledPassives(NewAgeBlob blob, int entity)
    {
        try { return ToggledPassiveStore.Read(blob, entity); }
        catch (SaveFormatException) { return new List<ToggledPassive>(); }
    }

    private static List<KnownSpell> ReadKnownSpells(NewAgeBlob blob, int entity, out string note)
    {
        note = "";
        if (!SpellBookStore.CanRead(blob))
        {
            note = "This save's spell book is not the verified Patch 8 layout, so known spells were not read.";
            return new List<KnownSpell>();
        }
        try { return SpellBookStore.Read(blob, entity); }
        catch (SaveFormatException ex)
        {
            note = ex.Message;
            return new List<KnownSpell>();
        }
    }

    public static string ResolveScriptPassive(LoadedSave loaded, string requested)
    {
        if (string.IsNullOrWhiteSpace(requested))
            throw new SaveFormatException("Choose a passive by its name.");
        var story = PassiveNames.FindStory(requested);
        if (story != null && story.Storage != "script")
            throw new SaveFormatException(story.Name + " is not stored as a script passive on the inspected saves. " + story.Description + " It was not written.");

        string wanted = story?.Id ?? requested.Trim();
        var racial = RacialTraitCatalog.FindPassive(requested);
        if (racial != null) return racial.Id;
        var other = RacialTraitCatalog.FindAny(requested);
        if (other != null && !other.CanAdd)
            throw new SaveFormatException(other.Name + ": " + other.RefuseReason);
        var known = loaded.Characters.SelectMany(character => character.ScriptPassives)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var match = known.FirstOrDefault(id =>
            id.Equals(wanted, StringComparison.OrdinalIgnoreCase)
            || PassiveNames.Display(id).Equals(requested.Trim(), StringComparison.OrdinalIgnoreCase));
        if (match == null)
            throw new SaveFormatException(PassiveNames.Display(wanted) + " is not a script passive already stored in this save, so it was not written.");
        return match;
    }

    private static void AssertTags(NewAgeBlob blob, LoadedSave loaded, SaveEditRequest edits)
    {
        var edited = new HashSet<int>();
        foreach (var edit in edits.Characters)
        {
            if (edit.AddedTags.Count == 0 && edit.RemovedTags.Count == 0) continue;
            var member = loaded.Characters.First(c => c.EntityId == edit.EntityId);
            edited.Add(member.EntityIndex);
            var now = OsirisTagStore.TryRead(blob, member.EntityIndex)
                ?? throw new SaveFormatException($"{member.DisplayName}'s story tag list could not be read after packing, so the save was not kept.");
            var expected = member.StoryTags.ToList();
            foreach (var text in edit.RemovedTags) { var tag = TagCatalog.ResolveRemovable(text, member.StoryTags); expected.RemoveAll(id => id.Equals(tag.Id, StringComparison.OrdinalIgnoreCase)); }
            foreach (var text in edit.AddedTags) expected.Add(TagCatalog.Resolve(text).Id.ToLowerInvariant());
            if (!now.SequenceEqual(expected, StringComparer.OrdinalIgnoreCase))
                throw new SaveFormatException($"{member.DisplayName}'s story tags did not come out as asked, so the save was not kept.");
        }
        // Every other character keeps exactly the tags it had.
        foreach (var other in loaded.Characters)
        {
            if (edited.Contains(other.EntityIndex) || !other.CanEditTags) continue;
            if (!blob.EntityIndex.TryGetValue(other.EntityId, out int index)) continue;
            var now = OsirisTagStore.TryRead(blob, index);
            if (now == null || !now.SequenceEqual(other.StoryTags, StringComparer.OrdinalIgnoreCase))
                throw new SaveFormatException($"{other.DisplayName}'s story tags changed while the save was packed, so the save was not kept.");
        }
    }

    private static void AssertPassives(NewAgeBlob blob, LoadedSave loaded, SaveEditRequest edits)
    {
        foreach (var edit in edits.Characters)
        {
            if (edit.AddedPassives.Count == 0 && edit.RemovedPassives.Count == 0) continue;
            var member = loaded.Characters.First(c => c.EntityId == edit.EntityId);
            var now = ScriptPassiveStore.Read(blob, member.EntityIndex);
            foreach (var passive in edit.RemovedPassives)
            {
                string id = ResolveScriptPassive(loaded, passive);
                if (now.Any(name => name.Equals(id, StringComparison.OrdinalIgnoreCase)))
                    throw new SaveFormatException($"The {PassiveNames.Display(id)} passive was still stored, so the save was not kept.");
            }
            foreach (var passive in edit.AddedPassives)
            {
                string id = ResolveScriptPassive(loaded, passive);
                if (!now.Any(name => name.Equals(id, StringComparison.OrdinalIgnoreCase)))
                    throw new SaveFormatException($"The {PassiveNames.Display(id)} passive was not stored, so the save was not kept.");
            }
        }
    }

    private static void AssertHeader(LspkPackage package, SaveEditRequest edits)
    {
        var header = SaveHeader.Read(package);
        if (edits.PlayHours != null)
        {
            uint wanted = (uint)(edits.PlayHours.Value * 3600 + edits.PlayMinutes!.Value * 60);
            if (header.TimeStamp != wanted || header.CurrentGameTime != wanted)
                throw new SaveFormatException("Playtime was written, but the new save did not read it back. It was not kept.");
        }
        if (edits.SyncHeader && header.Issues.Any(issue => issue.CanSync))
            throw new SaveFormatException("The save header was repaired, but a metadata mismatch is still present. It was not kept.");
    }

    /// <summary>
    /// Reads the written save back: every changed skill pick holds its new skill, and every other
    /// pick of every character is exactly as it was.
    /// </summary>
    private static void AssertSkills(LoadedSave before, LoadedSave after, SaveEditRequest edits)
    {
        foreach (var old in before.Characters)
        {
            var now = after.Characters.FirstOrDefault(c => c.EntityId == old.EntityId)
                ?? throw new SaveFormatException("A character was missing after the skill edit, so the save was not kept.");
            var edit = edits.Characters.FirstOrDefault(c => c.EntityId == old.EntityId);
            var changes = edit?.SkillChanges ?? new List<SkillChange>();
            var oldChoices = old.Skills?.Choices ?? new List<SkillChoice>();
            var newChoices = now.Skills?.Choices ?? new List<SkillChoice>();
            // Level-ups queued in the same save may add skill picks of their own (checked by the level-up readback);
            // every pick that was already there must still be exactly as expected.
            bool levelUps = edit != null && edit.LevelUps.Count > 0;
            if (levelUps ? newChoices.Count < oldChoices.Count : oldChoices.Count != newChoices.Count)
                throw new SaveFormatException($"{old.DisplayName}'s skill picks changed in number, so the save was not kept.");
            foreach (var choice in oldChoices)
            {
                var written = newChoices.FirstOrDefault(c => c.Key == choice.Key)
                    ?? throw new SaveFormatException($"{old.DisplayName}'s skill picks could not be read back, so the save was not kept.");
                var change = changes.LastOrDefault(c => c.Key == choice.Key);
                int expected = change?.NewSkill ?? choice.Skill;
                if (written.Skill != expected)
                    throw new SaveFormatException($"{old.DisplayName}'s {SkillNames.Name(expected)} pick was not stored, so the save was not kept.");
            }
        }
    }

    private static void AssertBonusFeats(NewAgeBlob blob, LoadedSave loaded, SaveEditRequest edits)
    {
        string? gameFolder = edits.GameFolder ?? GameInstall.Find();
        if (string.IsNullOrWhiteSpace(gameFolder)) return;
        var catalog = GameFeatCatalog.Read(gameFolder);
        foreach (var edit in edits.Characters)
        {
            if (edit.AddedBonusFeats.Count == 0) continue;
            var member = loaded.Characters.First(c => c.EntityId == edit.EntityId);
            var passives = ScriptPassiveStore.Read(blob, member.EntityIndex);
            foreach (var featName in edit.AddedBonusFeats)
            {
                var feat = catalog.Find(featName)
                    ?? throw new SaveFormatException(FeatNames.MissingFeatMessage(featName));
                if (!feat.PassiveNames.All(passive => passives.Any(name => name.Equals(passive, StringComparison.OrdinalIgnoreCase))))
                    throw new SaveFormatException($"{FeatNames.Display(feat.Id, catalog)} was not stored as a bonus feat, so the save was not kept.");
            }
        }
    }

    private static List<ActionResourceValue> ReadResources(NewAgeBlob blob, int entity)
    {
        try { return ActionResourceStore.Read(blob, entity, null); }
        catch (SaveFormatException) { return new List<ActionResourceValue>(); }
    }

    private static int[] ReadAllocatedPoints(NewAgeBlob blob, int entity)
    {
        var points = new int[6];
        if (!blob.TryOwnerRow("game.character_creation.v1.CharacterCreationStatsComponent", entity, out int row))
            return points;
        var data = blob.Row("game.character_creation.v1.CharacterCreationStatsComponent", row);
        ulong begin = BinaryUtil.U64(data, 72);
        ulong end = BinaryUtil.U64(data, 80);
        if (end - begin != 28) return points;
        int at = blob.DataOffset(begin);
        for (int i = 0; i < 6; i++)
            points[i] = (int)BinaryUtil.U32(blob.Bytes, at + (i + 1) * 4);
        return points;
    }

    /// <summary>Origin characters, by the origin (REALLY_) tag the game gives them at game start.</summary>
    private static readonly Dictionary<string, string> OriginTagNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["REALLY_WYLL"] = "Wyll",
        ["REALLY_SHADOWHEART"] = "Shadowheart",
        ["REALLY_ASTARION"] = "Astarion",
        ["REALLY_GALE"] = "Gale",
        ["REALLY_LAEZEL"] = "Lae'zel",
        ["REALLY_KARLACH"] = "Karlach",
        ["REALLY_HALSIN"] = "Halsin",
        ["REALLY_MINTHARA"] = "Minthara",
        ["REALLY_JAHEIRA"] = "Jaheira",
        ["REALLY_MINSC"] = "Minsc",
        ["REALLY_DARK_URGE"] = "Dark Urge"
    };

    /// <summary>The origin character named by exactly one origin tag in the list; null when there is none or more than one.</summary>
    private static string? OriginNameFromTags(IReadOnlyList<string> tags)
    {
        var found = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in tags)
        {
            string? game = TagCatalog.GameName(id);
            if (game != null && OriginTagNames.TryGetValue(game, out var origin)) found.Add(origin);
        }
        return found.Count == 1 ? found.First() : null;
    }

    /// <summary>
    /// SaveInfo.json lists the origin of each party member without saying which character it is.
    /// It is used only when the answer is unambiguous: this is the only party member without a
    /// name of its own, and the party has exactly one origin character that no named member has.
    /// </summary>
    private static string? OriginNameFromSaveInfo(
        SaveInfo info,
        NewAgeBlob blob,
        Dictionary<string, CharacterCreator> creators,
        int entity,
        bool inParty)
    {
        if (!inParty || info.Origins.Count == 0) return null;
        if (!blob.ByName.TryGetValue("game.experience.v0.ExperienceComponent", out var xp) || xp.Owners == null) return null;
        var named = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int unnamed = 0;
        foreach (int other in xp.Owners)
        {
            string custom = ReadCustomName(blob, other);
            string entityId = blob.Entities[other].ToText();
            creators.TryGetValue(entityId, out var creator);
            if (string.IsNullOrWhiteSpace(custom) && creator != null && CompanionTemplates.TryGetValue(creator.TemplateId, out var companion))
                custom = companion;
            if (!string.IsNullOrWhiteSpace(custom))
            {
                named.Add(custom.Trim());
                continue;
            }
            string? tagged = OriginNameFromTags(OsirisTagStore.Read(blob, other));
            if (tagged != null)
            {
                // Named from its origin tag already; it does not need the save data.
                if (other == entity) return null;
                named.Add(tagged);
                continue;
            }
            unnamed++;
        }
        if (unnamed != 1) return null;
        var candidates = info.Origins
            .Select(SaveInfo.OriginDisplayName)
            .Where(o => o != null && !named.Contains(o))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return candidates.Count == 1 ? candidates[0] : null;
    }

    private static string ReadCustomName(NewAgeBlob blob, int entity)
    {
        if (!blob.TryOwnerRow("game.character_creation.v1.CharacterCreationStatsComponent", entity, out int row))
            return "";
        var data = blob.Row("game.character_creation.v1.CharacterCreationStatsComponent", row);
        ulong offset = BinaryUtil.U64(data, 56);
        uint length = BinaryUtil.U32(data, 64);
        if (length == 0 || length > 80) return "";
        int at = blob.DataOffset(offset);
        if (at + length > blob.BlobLength) return "";
        return BinaryUtil.ReadCString(blob.Bytes.AsSpan(at, (int)length));
    }

    private static int? ReadApproval(NewAgeBlob blob, int entity)
    {
        if (!blob.TryOwnerRow("game.approval.v0.Ratings", entity, out int row)) return null;
        var data = blob.Row("game.approval.v0.Ratings", row);
        ulong begin = BinaryUtil.U64(data, 16);
        ulong end = BinaryUtil.U64(data, 24);
        if (begin == ulong.MaxValue || end < begin + 4) return null;
        int at = blob.DataOffset(begin);
        return BinaryUtil.I32(blob.Bytes, at);
    }

    private static List<string> ReadCarriedNames(LsfDocument globals, NewAgeBlob blob, int character)
    {
        var names = new List<string>();
        foreach (var item in ItemAdder.ReadFactoryItems(globals))
        {
            if (!blob.EntityIndex.TryGetValue(item.EntityId, out int entity)) continue;
            if (!IsOwnedBy(blob, entity, character)) continue;
            if (item.IsGoldName()) continue;
            names.Add(item.Stats);
        }
        names.Sort(StringComparer.OrdinalIgnoreCase);
        return names;
    }

    private List<InventoryStack> ReadStacks(LsfDocument globals, NewAgeBlob blob, int character)
    {
        var result = new List<InventoryStack>();
        var items = ReadItems(globals);
        foreach (var item in items)
        {
            if (!blob.EntityIndex.TryGetValue(item.EntityId, out int entity)) continue;
            if (!IsOwnedBy(blob, entity, character)) continue;
            if (!TryFindStackEntry(blob, entity, out int entryOffset)) continue;
            int amount = (int)BinaryUtil.U32(blob.Bytes, entryOffset + 4);
            result.Add(new InventoryStack
            {
                ItemEntity = item.EntityId,
                Name = item.Name,
                Amount = amount,
                IsGold = item.IsGold
            });
        }
        return result;
    }

    private List<(int EntryOffset, int Amount)> FindGoldStacks(NewAgeBlob blob, LsfDocument globals, int character)
    {
        var stacks = new List<(int, int)>();
        foreach (var item in ReadItems(globals).Where(i => i.IsGold))
        {
            if (!blob.EntityIndex.TryGetValue(item.EntityId, out int entity)) continue;
            if (!IsOwnedBy(blob, entity, character)) continue;
            if (!TryFindStackEntry(blob, entity, out int entryOffset)) continue;
            stacks.Add((entryOffset, (int)BinaryUtil.U32(blob.Bytes, entryOffset + 4)));
        }
        return stacks;
    }

    private static void WriteStackAmount(NewAgeBlob blob, (int EntryOffset, int Amount) stack, int amount) =>
        BinaryUtil.WriteU32(blob.Bytes, stack.EntryOffset + 4, (uint)amount);

    private static bool TryFindStackEntry(NewAgeBlob blob, int itemEntity, out int entryOffset)
    {
        entryOffset = -1;
        if (!blob.ByName.ContainsKey("game.inventory.v0.NewStackComponent")) return false;
        if (!blob.TryOwnerRow("game.inventory.v0.NewStackComponent", itemEntity, out int stackCompRow))
        {
            // Gold and other stacks are often stored on the stack holder, which may be the item itself.
            return false;
        }

        ulong stackPtr = blob.ReadU64("game.inventory.v0.NewStackComponent", stackCompRow, 0);
        if (!blob.ByName.TryGetValue("game.inventory.v0.Stack", out var stackTable)) return false;
        int stackAt = blob.DataOffset(stackPtr);
        int stackRow = (stackAt - stackTable.Start) / stackTable.RowLength;
        if (stackRow < 0 || stackRow >= stackTable.RowCount) return false;

        var stack = blob.Row("game.inventory.v0.Stack", stackRow);
        ulong itemsBegin = BinaryUtil.U64(stack, 0);
        ulong itemsEnd = BinaryUtil.U64(stack, 8);
        ulong entriesBegin = BinaryUtil.U64(stack, 16);
        ulong entriesEnd = BinaryUtil.U64(stack, 24);
        if (entriesEnd < entriesBegin || (entriesEnd - entriesBegin) % 8 != 0) return false;

        int itemCount = itemsEnd > itemsBegin ? (int)((itemsEnd - itemsBegin) / 8) : 0;
        int entryCount = (int)((entriesEnd - entriesBegin) / 8);
        int entriesAt = blob.DataOffset(entriesBegin);
        for (int i = 0; i < entryCount; i++)
        {
            int at = entriesAt + i * 8;
            ushort index = BinaryUtil.U16(blob.Bytes, at);
            if (itemCount == 0 || index >= itemCount)
            {
                if (entryCount == 1)
                {
                    entryOffset = at;
                    return true;
                }
                continue;
            }
            ulong idPtr = BinaryUtil.U64(blob.Bytes, blob.DataOffset(itemsBegin) + index * 8);
            int idAt = blob.DataOffset(idPtr);
            var guid = new LarianGuid(blob.Bytes.AsSpan(idAt, 16).ToArray());
            if (blob.EntityIndex.TryGetValue(guid.ToText(), out int found) && found == itemEntity)
            {
                entryOffset = at;
                return true;
            }
        }
        return false;
    }

    private static bool IsOwnedBy(NewAgeBlob blob, int itemEntity, int character)
    {
        int current = itemEntity;
        for (int depth = 0; depth < 8; depth++)
        {
            if (!blob.TryOwnerRow("game.inventory.v0.MemberComponent", current, out int memberRow))
                return false;
            ulong memberPtr = blob.ReadU64("game.inventory.v0.MemberComponent", memberRow, 0);
            int memberAt = blob.DataOffset(memberPtr);
            ulong inventoryPtr = BinaryUtil.U64(blob.Bytes, memberAt);
            int inventoryAt = blob.DataOffset(inventoryPtr);
            var inventoryGuid = new LarianGuid(blob.Bytes.AsSpan(inventoryAt, 16).ToArray());
            if (!blob.EntityIndex.TryGetValue(inventoryGuid.ToText(), out int inventory))
                return false;
            if (!blob.TryOwnerRow("game.inventory.v1.IsOwnedComponent", inventory, out int ownedRow))
                return false;
            ulong ownerPtr = blob.ReadU64("game.inventory.v1.IsOwnedComponent", ownedRow, 0);
            int ownerAt = blob.DataOffset(ownerPtr);
            var ownerGuid = new LarianGuid(blob.Bytes.AsSpan(ownerAt, 16).ToArray());
            if (!blob.EntityIndex.TryGetValue(ownerGuid.ToText(), out int owner))
                return false;
            if (owner == character) return true;
            current = owner;
        }
        return false;
    }

    private static Dictionary<string, CharacterCreator> ReadCharacterCreators(LsfDocument globals)
    {
        var map = new Dictionary<string, CharacterCreator>(StringComparer.OrdinalIgnoreCase);
        var factory = FindDescendant(globals, "CharacterFactory");
        if (factory == null) return map;
        var creators = factory.Children.FirstOrDefault(c => c.Name == "Creators");
        if (creators == null) return map;
        foreach (var creator in creators.Children.Where(c => c.Name == "Creator"))
        {
            var entityAttr = globals.FindAttribute(creator, "Entity");
            string? template = globals.ReadString(creator, "TemplateID");
            if (entityAttr == null || entityAttr.Value.Length != 16 || template == null) continue;
            var guid = new LarianGuid(entityAttr.Value).ToText();
            var uuidAttr = globals.FindAttribute(creator, "UUID");
            // The story names a custom character by its creator UUID and an origin or hireling by its template id.
            string uuid = uuidAttr is { Value.Length: 16 } ? new LarianGuid(uuidAttr.Value).ToText().ToLowerInvariant() : template.TrimEnd('\0').ToLowerInvariant();
            map[guid] = new CharacterCreator(guid, template.TrimEnd('\0'), uuid);
        }
        return map;
    }

    private static List<ItemRecord> ReadItems(LsfDocument globals)
    {
        var items = new List<ItemRecord>();
        var factory = FindDescendant(globals, "ItemFactory");
        if (factory == null) return items;
        var creators = factory.Children.FirstOrDefault(c => c.Name == "Creators");
        var itemNodes = factory.Children.FirstOrDefault(c => c.Name == "Items");
        if (creators == null || itemNodes == null) return items;

        var creatorList = creators.Children.Where(c => c.Name == "Creator").ToList();
        var itemList = itemNodes.Children.Where(c => c.Name == "Item").ToList();
        int count = Math.Min(creatorList.Count, itemList.Count);
        for (int i = 0; i < count; i++)
        {
            var entityAttr = globals.FindAttribute(creatorList[i], "Entity");
            if (entityAttr == null || entityAttr.Value.Length != 16) continue;
            string entity = new LarianGuid(entityAttr.Value).ToText();
            string stats = globals.ReadString(itemList[i], "Stats") ?? "";
            string templateText = globals.ReadString(creatorList[i], "TemplateID") ?? "";
            var templateAttr = globals.FindAttribute(itemList[i], "CurrentTemplate");
            string template = templateAttr is { Value.Length: 16 }
                ? new LarianGuid(templateAttr.Value).ToText()
                : templateText.TrimEnd('\0');
            bool gold = template.Equals(GoldTemplate, StringComparison.OrdinalIgnoreCase)
                || stats.StartsWith("OBJ_Gold", StringComparison.OrdinalIgnoreCase);
            string name = string.IsNullOrWhiteSpace(stats) ? "Item" : stats.TrimEnd('\0');
            items.Add(new ItemRecord(entity, name, gold));
        }
        return items;
    }

    private static LsfNode? FindDescendant(LsfDocument doc, string name)
    {
        return doc.Nodes.FirstOrDefault(n => n.Name == name);
    }

    private void PrepareGoldAdds(LoadedSave loaded, SaveEditRequest edits)
    {
        foreach (var edit in edits.Characters)
        {
            if (edit.Gold is not int gold || gold <= 0) continue;
            var member = loaded.Characters.First(c => c.EntityId == edit.EntityId);
            if (loaded.Globals != null && loaded.CharacterData != null
                && FindGoldStacks(loaded.CharacterData, loaded.Globals, member.EntityIndex).Count > 0)
                continue;
            if (member.Gold > 0) continue;
            edit.AddedItems ??= new List<ItemAddition>();
            if (edit.AddedItems.Any(item => item.Stats.Equals("OBJ_GoldPile", StringComparison.OrdinalIgnoreCase)
                || item.Template.Equals(GoldTemplate, StringComparison.OrdinalIgnoreCase)))
                continue;
            edit.AddedItems.Add(new ItemAddition
            {
                Stats = "OBJ_GoldPile",
                Template = GoldTemplate,
                DisplayName = "Gold",
                Amount = 1
            });
        }
    }

    private static void AssertCampaign(LspkPackage package, SaveEditRequest edits)
    {
        var state = CampaignRules.Read(package);
        if (edits.HonourRuleset is bool honour && state.HonourRuleset != honour)
            throw new SaveFormatException("The Honour Ruleset change was not stored, so the save was not kept.");
        if (!string.IsNullOrWhiteSpace(edits.Difficulty))
        {
            string wanted = edits.Difficulty is "Tactician" or "Hard" or "DifficultyHard" ? "DifficultyHard" : "DifficultyMedium";
            if (!state.DifficultyLabel.Equals(wanted, StringComparison.Ordinal))
                throw new SaveFormatException("The difficulty change was not stored, so the save was not kept.");
        }
    }

    private static void EnsureItemsCanBeAdded(LspkPackage package, SaveEditRequest edits)
    {
        if (!edits.Characters.Any(c => c.AddedItems != null && c.AddedItems.Count > 0)) return;
        var globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
        var blob = NewAgeBlob.FromGlobals(globals);
        var catalog = ItemCatalog.FromSave(globals, blob, edits.GameFolder ?? GameInstall.Find());
        foreach (var addition in edits.Characters.SelectMany(c => c.AddedItems ?? []))
        {
            var item = (!string.IsNullOrWhiteSpace(addition.Template) ? catalog.Find(addition.Template) : null)
                ?? catalog.Find(addition.Stats)
                ?? throw new SaveFormatException($"{addition.DisplayName} is not an item this editor can add.");
            if (!item.Stackable && addition.Amount != 1 && addition.Amount < 1)
                throw new SaveFormatException("An item count must be between 1 and 9,999.");
            ItemAdder.EnsureCanAdd(globals, blob, item);
        }
    }

    private static List<string> InventoriesTouchedByRemoval(NewAgeBlob blob, string characterId)
    {
        var found = new List<string>();
        var pending = new Queue<string>(InventoriesOwnedBy(blob, characterId));
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (pending.Count > 0)
        {
            string inventory = pending.Dequeue();
            if (!seen.Add(inventory)) continue;
            found.Add(inventory);
            if (!blob.EntityIndex.TryGetValue(inventory, out int entity)) continue;
            if (!blob.TryOwnerRow("game.inventory.v1.ContainerComponent", entity, out int row)) continue;
            var container = blob.Row("game.inventory.v1.ContainerComponent", row);
            ulong begin = BinaryUtil.U64(container, 16);
            ulong end = BinaryUtil.U64(container, 24);
            if (end <= begin || (end - begin) % 8 != 0) continue;
            int count = (int)((end - begin) / 8);
            var values = blob.ReadData(begin, count * 8);
            for (int i = 0; i < count; i++)
            {
                var slot = blob.ReadData(BinaryUtil.U64(values, i * 8), 16);
                string item = new LarianGuid(blob.ReadData(BinaryUtil.U64(slot, 0), 16).ToArray()).ToText();
                foreach (var child in InventoriesOwnedBy(blob, item))
                    pending.Enqueue(child);
            }
        }
        return found;
    }

    private static List<string> InventoriesOwnedBy(NewAgeBlob blob, string ownerId)
    {
        var result = new List<string>();
        if (!blob.ByName.TryGetValue("game.inventory.v1.IsOwnedComponent", out var table) || table.Owners == null)
            return result;
        for (int row = 0; row < table.RowCount; row++)
        {
            ulong pointer = blob.ReadU64(table.Name, row, 0);
            string owner = new LarianGuid(blob.ReadData(pointer, 16).ToArray()).ToText();
            if (owner.Equals(ownerId, StringComparison.OrdinalIgnoreCase))
                result.Add(blob.Entities[table.Owners[row]].ToText());
        }
        return result;
    }

    private static void Validate(LoadedSave loaded, SaveEditRequest edits)
    {
        foreach (var edit in edits.Characters)
        {
            var member = loaded.Characters.FirstOrDefault(c => c.EntityId == edit.EntityId)
                ?? throw new SaveFormatException("One of the characters is no longer in this save.");
            if (edit.Experience is int xp && (xp < 0 || xp > 10_000_000))
                throw new SaveFormatException("Experience must be between 0 and 10,000,000.");
            if (edit.Level is int level && (level < 1 || level > 12))
                throw new SaveFormatException("Level must be between 1 and 12.");
            if (edit.Level is int wanted && wanted < member.Level)
                throw new SaveFormatException("This editor can raise a level, but it will not lower one.");
            if (edit.Abilities != null && edit.BaseAbilities != null)
                throw new SaveFormatException("Set either the final ability scores or the base ability scores, not both.");
            if (edit.Abilities != null)
            {
                foreach (var score in edit.Abilities.ToArray())
                {
                    if (score < 1 || score > 30)
                        throw new SaveFormatException("Each ability score must be between 1 and 30.");
                }
            }
            if (edit.BaseAbilities != null)
            {
                foreach (var score in edit.BaseAbilities.ToArray())
                {
                    if (score < 8 || score > 30)
                        throw new SaveFormatException("Each base ability score must be between 8 and 30.");
                }
            }
            if (edit.Gold is int gold && gold < 0)
                throw new SaveFormatException("Gold cannot be negative.");
            if (edit.Gold is > 9_999_999)
                throw new SaveFormatException("Gold must be 9,999,999 or less.");
            if (edit.Approval is int approval && (approval < -50 || approval > 100))
                throw new SaveFormatException("Approval must be between -50 and 100.");
            if (edit.SkillChanges.Count > 0)
            {
                var sheet = QueuedSkillSheet(member, edit) ?? throw new SaveFormatException($"{member.DisplayName}'s skills could not be read.");
                var skillCheck = SkillProficiencyService.Check(sheet, edit.SkillChanges);
                if (!skillCheck.Ok) throw new SaveFormatException($"{member.DisplayName}: {skillCheck.Errors[0]}");
            }
            if (edit.Approval is int && !member.CanEditApproval)
                throw new SaveFormatException($"{member.DisplayName} has no approval rating to edit.");
            if (edit.StackAmounts != null)
            {
                foreach (var amount in edit.StackAmounts.Values)
                {
                    if (amount < 1 || amount > 9999)
                        throw new SaveFormatException("An item count must be between 1 and 9,999.");
                }
            }
            if (edit.AddedItems != null)
            {
                foreach (var addition in edit.AddedItems)
                {
                    if (addition.Amount < 1 || addition.Amount > 9999)
                        throw new SaveFormatException("An item count must be between 1 and 9,999.");
                }
            }
            if (edit.Experience.HasValue && !member.InParty)
                throw new SaveFormatException($"{member.DisplayName} is at camp and has no experience of their own yet.");
            if (edit.AddedFeats.Count > 0 && !member.CanEditFeats)
                throw new SaveFormatException($"{member.DisplayName}'s feat records could not be read, so a feat cannot be added.");
            if (edit.AddedBonusFeats.Count > 0 && !member.CanAddBonusFeats)
                throw new SaveFormatException($"{member.DisplayName}'s save has no script passive list, so a bonus feat cannot be added.");
            if (edit.AddedFeats.Intersect(edit.AddedBonusFeats, StringComparer.OrdinalIgnoreCase).Any())
                throw new SaveFormatException("The same feat cannot be added both as a feat choice and as a bonus feat.");
            if (edit.AddedSpells.Count > 0 || edit.RemovedSpells.Count > 0)
                SpellBookStore.RefuseEdit();
            if (edit.LevelUps.Count > 0)
            {
                if (loaded.CharacterData == null)
                    throw new SaveFormatException("The character data was not read, so level-ups cannot be checked.");
                int entitled = edit.Level ?? member.EntitledLevel;
                LevelUpWriter.Validate(LevelUpWriter.ReadState(loaded.CharacterData, member.EntityIndex), edit.LevelUps, entitled, member.DisplayName, LevelUpCatalog(edits.GameFolder));
            }
            foreach (var passive in edit.AddedPassives.Concat(edit.RemovedPassives))
                ResolveScriptPassive(loaded, passive);
            foreach (var text in edit.RemovedPassives)
            {
                var racialRemove = RacialTraitCatalog.FindPassive(text);
                if (racialRemove == null || member.ScriptPassives.Any(p => p.Equals(racialRemove.Id, StringComparison.OrdinalIgnoreCase))) continue;
                bool? own = RacialTraitCatalog.RaceGives(racialRemove, RaceOf(member));
                throw new SaveFormatException(own == true
                    ? $"{member.DisplayName}'s {racialRemove.Name} comes from their race, not from an added passive, so it can't be removed without changing race."
                    : $"{member.DisplayName} does not have {racialRemove.Name} as an added passive, so there is nothing to remove.");
            }
            if (edit.AddedPassives.Any(p => RacialTraitCatalog.FindPassive(p) != null))
            {
                var racialWarnings = CheckRacialTraits(member, edit.AddedPassives, edit.RemovedPassives, TryGameCatalog(edits));
                if (racialWarnings.Count > 0 && !edit.ConfirmRacialTraits)
                    throw new SaveFormatException("Racial traits need confirmation, so the save was not written:\n  " + string.Join("\n  ", racialWarnings) + "\nConfirm with --confirm-racial-traits to save anyway.");
            }
            if ((edit.AddedPassives.Count > 0 || edit.RemovedPassives.Count > 0) && !member.CanAddBonusFeats)
                throw new SaveFormatException($"{member.DisplayName}'s save has no script passive list, so a passive cannot be changed.");
            foreach (var tag in edit.AddedTags)
                TagCatalog.Resolve(tag);
            foreach (var tag in edit.RemovedTags)
                TagCatalog.ResolveRemovable(tag, member.StoryTags);
            var storyWarnings = TagCatalog.StoryWarnings(edit.AddedTags, edit.RemovedTags, member.StoryTags);
            if (storyWarnings.Count > 0 && !edit.ConfirmStoryTags)
                throw new SaveFormatException("These are story tags that can affect quests, so the save was not written without confirmation:\n  " + string.Join("\n  ", storyWarnings) + "\nConfirm with --confirm-story-tags to save anyway.");
            if ((edit.AddedTags.Count > 0 || edit.RemovedTags.Count > 0) && !member.CanEditTags)
                throw new SaveFormatException($"{member.DisplayName} has no readable story tag list in this save, so tags cannot be changed.");
            if (edit.AddedTags.Select(t => TagCatalog.Resolve(t).Id).Intersect(edit.RemovedTags.Select(t => TagCatalog.ResolveRemovable(t, member.StoryTags).Id), StringComparer.OrdinalIgnoreCase).Any())
                throw new SaveFormatException("The same tag cannot be added and removed in one save.");
            foreach (var tag in edit.AddedTags.Select(TagCatalog.Resolve))
                if (member.StoryTags.Contains(tag.Id, StringComparer.OrdinalIgnoreCase))
                    throw new SaveFormatException($"{member.DisplayName} already has the {tag.DisplayName} tag.");
            foreach (var tag in edit.RemovedTags.Select(t => TagCatalog.ResolveRemovable(t, member.StoryTags)))
                if (!member.StoryTags.Contains(tag.Id, StringComparer.OrdinalIgnoreCase))
                    throw new SaveFormatException($"{member.DisplayName} does not have the {tag.DisplayName} tag in the story tag list. Tags that come from class, race or origin are rebuilt by the game and cannot be removed.");
            if (edit.NewBackground != null)
                BackgroundChanger.Validate(member, edit, edits.GameFolder);
            if (edit.ResourceEdits.Count > 0)
            {
                foreach (var resource in edit.ResourceEdits)
                {
                    if (resource.Current is double current && (current < 0 || current > 99))
                        throw new SaveFormatException("A resource count must be between 0 and 99.");
                    if (resource.Max is double max && (max < 0 || max > 99))
                        throw new SaveFormatException("A resource count must be between 0 and 99.");
                    if (resource.Current is double now && resource.Max is double cap && now > cap)
                        throw new SaveFormatException("The current count cannot be higher than the maximum.");
                }
            }
        }

        if (edits.Inspiration is int inspiration && (inspiration < 0 || inspiration > PartyResourceStore.InspirationCap))
            throw new SaveFormatException("Inspiration must be between 0 and 4.");
        if (edits.Tadpoles is int tadpoles && (tadpoles < 0 || tadpoles > PartyResourceStore.TadpoleCap))
            throw new SaveFormatException("Unspent Illithid Tadpoles must be between 0 and 99.");
        if ((edits.Inspiration.HasValue || edits.Tadpoles.HasValue) && !loaded.CanEditInspiration)
            throw new SaveFormatException("This save has no party action resources, so Inspiration and Illithid Tadpoles cannot be edited.");
        if (edits.HonourRuleset != null || !string.IsNullOrWhiteSpace(edits.Difficulty))
        {
            if (!loaded.Campaign.CanEditRuleset)
                throw new SaveFormatException("This save's difficulty rules could not be edited.");
        }
        if (edits.PlayHours != null || edits.PlayMinutes != null)
        {
            if (edits.PlayHours == null || edits.PlayMinutes == null)
                throw new SaveFormatException("Set playtime with both hours and minutes.");
            if (edits.PlayHours < 0 || edits.PlayHours > 9999 || edits.PlayMinutes < 0 || edits.PlayMinutes > 59)
                throw new SaveFormatException("Playtime must be 0 to 9999 hours and 0 to 59 minutes.");
            if (loaded.Header.TimeStamp == null || loaded.Header.CurrentGameTime == null)
                throw new SaveFormatException("This save has no verified playtime field, so playtime was left unchanged.");
        }
    }

    private static bool HasChange(CharacterEdit edit) =>
        edit.Experience.HasValue || edit.Level.HasValue || edit.Abilities != null || edit.BaseAbilities != null || edit.Gold.HasValue
        || edit.Approval.HasValue || (edit.StackAmounts != null && edit.StackAmounts.Count > 0)
        || (edit.AddedItems != null && edit.AddedItems.Count > 0)
        || edit.RemoveStartingItems
        || edit.AddedFeats.Count > 0
        || edit.AddedBonusFeats.Count > 0
        || edit.AddedPassives.Count > 0
        || edit.RemovedPassives.Count > 0
        || edit.AddedTags.Count > 0
        || edit.RemovedTags.Count > 0
        || edit.AddedSpells.Count > 0
        || edit.RemovedSpells.Count > 0
        || edit.ResourceEdits.Count > 0
        || edit.NewBackground != null
        || edit.SkillChanges.Count > 0
        || edit.LevelUps.Count > 0;

    private static bool WriteSaveName(LspkPackage package, string newSaveName)
    {
        bool wrote = false;
        var file = package.Find("SaveInfo.json");
        if (file != null)
        {
            var node = JsonNode.Parse(file.Uncompressed) as JsonObject
                ?? throw new SaveFormatException("The save summary could not be updated with the new name.");
            node["Save Name"] = newSaveName;
            package.Replace("SaveInfo.json", Encoding.UTF8.GetBytes(node.ToJsonString(new JsonSerializerOptions { WriteIndented = true })));
            wrote = true;
        }

        var meta = package.Find("meta.lsf");
        if (meta != null && TryWriteMetaSaveName(meta.Uncompressed, newSaveName, out var rewritten))
        {
            package.Replace("meta.lsf", rewritten);
            wrote = true;
        }

        return wrote;
    }

    private static bool TryWriteMetaSaveName(byte[] metaBytes, string newSaveName, out byte[] rewritten)
    {
        rewritten = metaBytes;
        using var input = new MemoryStream(metaBytes);
        using var reader = new LSFReader(input);
        var resource = reader.Read();
        bool changed = false;
        foreach (var region in resource.Regions.Values)
            changed |= WriteMetaSaveName(region, newSaveName);
        if (!changed) return false;

        using var output = new MemoryStream();
        var writer = new LSFWriter(output);
        writer.Version = (LSFVersion)BinaryUtil.U32(metaBytes, 4);
        writer.Compression = LSLib.LS.CompressionMethod.Zstd;
        writer.Write(resource);
        rewritten = output.ToArray();
        return true;
    }

    private static bool WriteMetaSaveName(Node node, string newSaveName)
    {
        bool changed = false;
        var settings = new NodeSerializationSettings();
        foreach (var attribute in new[] { "SaveName", "SaveGameName", "Save Name" })
        {
            if (!node.Attributes.TryGetValue(attribute, out var value)) continue;
            if (value.AsString(settings) == newSaveName) continue;
            value.FromString(newSaveName, settings);
            changed = true;
        }
        foreach (var children in node.Children.Values)
        {
            foreach (var child in children)
                changed |= WriteMetaSaveName(child, newSaveName);
        }
        return changed;
    }

    private static void AssertSaveName(LspkPackage package, string expected)
    {
        var file = package.Find("SaveInfo.json");
        if (file == null) return;
        using var doc = JsonDocument.Parse(file.Uncompressed);
        string? actual = doc.RootElement.TryGetProperty("Save Name", out var name) ? name.GetString() : null;
        if (!string.Equals(actual, expected, StringComparison.Ordinal))
            throw new SaveFormatException("The new save was written, but its stored name did not match. It was not kept.");
    }

    private static string UniqueBackupFolder(string backupRoot, string stamp, string saveName)
    {
        Directory.CreateDirectory(backupRoot);
        string baseName = stamp + " " + Sanitize(saveName);
        string folder = Path.Combine(backupRoot, baseName);
        int extra = 2;
        while (Directory.Exists(folder))
        {
            folder = Path.Combine(backupRoot, baseName + " " + extra);
            extra++;
        }
        return folder;
    }

    private static SaveInfo ReadSaveInfo(LspkPackage package) =>
        ReadSaveInfo(package.Find("SaveInfo.json")?.Uncompressed, package.Find("meta.lsf")?.Uncompressed);

    private static SaveInfo ReadSaveInfo(byte[]? saveInfoBytes, byte[]? metaBytes)
    {
        if (saveInfoBytes == null) return new SaveInfo();
        using var doc = JsonDocument.Parse(saveInfoBytes);
        var root = doc.RootElement;
        var info = new SaveInfo
        {
            SaveName = root.TryGetProperty("Save Name", out var name) ? name.GetString() ?? "" : "",
            GameVersion = root.TryGetProperty("Game Version", out var version) ? version.GetString() ?? "" : ""
        };
        if (root.TryGetProperty("Active Party", out var party) && party.TryGetProperty("Characters", out var chars))
        {
            foreach (var character in chars.EnumerateArray())
            {
                string origin = character.TryGetProperty("Origin", out var o) ? o.GetString() ?? "" : "";
                info.Origins.Add(origin);
                string race = character.TryGetProperty("Race", out var raceValue) ? raceValue.GetString() ?? "" : "";
                string main = "";
                string sub = "";
                var classList = new List<CharacterClass>();
                if (character.TryGetProperty("Classes", out var classes) && classes.ValueKind == JsonValueKind.Array)
                {
                    foreach (var c in classes.EnumerateArray())
                        if (c.ValueKind == JsonValueKind.Object)
                            classList.Add(new CharacterClass(
                                c.TryGetProperty("Main", out var m) ? m.GetString() ?? "" : "",
                                c.TryGetProperty("Sub", out var sb) ? sb.GetString() ?? "" : ""));
                    var first = classes.EnumerateArray().FirstOrDefault();
                    if (first.ValueKind == JsonValueKind.Object)
                    {
                        main = first.TryGetProperty("Main", out var mainValue) ? mainValue.GetString() ?? "" : "";
                        sub = first.TryGetProperty("Sub", out var subValue) ? subValue.GetString() ?? "" : "";
                    }
                }
                info.Party.Add(new PartySummary(race, main, sub, classList));
            }
            info.Leader = info.Origins.FirstOrDefault(o => !string.IsNullOrWhiteSpace(o) && o != "Imp_Summon") ?? "";
            if (info.Leader == "Generic") info.Leader = "Custom character";
        }

        if (metaBytes != null)
        {
            try
            {
                var lsf = LsfDocument.Read(metaBytes);
                var leader = lsf.Nodes.Select(n => lsf.ReadString(n, "LeaderName")).FirstOrDefault(s => !string.IsNullOrWhiteSpace(s));
                if (!string.IsNullOrWhiteSpace(leader)) info.Leader = leader!;
            }
            catch
            {
                // The list can still show the party leader from SaveInfo.
            }
        }
        return info;
    }

    private static bool IsBeforePatch8(string version)
    {
        if (string.IsNullOrWhiteSpace(version)) return false;
        var parts = version.Split('.');
        if (parts.Length < 4 || !int.TryParse(parts[3], out int build)) return false;
        return build < 6758295;
    }

    private static string SaveNameFromFolder(string folder, string fallback)
    {
        string name = Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        int split = name.IndexOf("__", StringComparison.Ordinal);
        if (split >= 0 && split + 2 < name.Length) return name[(split + 2)..];
        return string.IsNullOrWhiteSpace(fallback) ? name : fallback;
    }

    private static string FolderPrefix(string folder)
    {
        string name = Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        int split = name.IndexOf("__", StringComparison.Ordinal);
        return split > 0 ? name[..split] : "";
    }

    private static string Sanitize(string name)
    {
        foreach (char c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return string.IsNullOrWhiteSpace(name) ? "Save" : name;
    }

    private static Dictionary<string, byte[]> SnapshotFolder(string folder)
    {
        var map = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
        {
            map[Path.GetRelativePath(folder, file)] = File.ReadAllBytes(file);
        }
        return map;
    }

    private static void AssertUnchanged(string folder, Dictionary<string, byte[]> original)
    {
        var now = SnapshotFolder(folder);
        if (now.Count != original.Count)
            throw new SaveFormatException("The original save folder changed while writing. Nothing else was kept.");
        foreach (var pair in original)
        {
            if (!now.TryGetValue(pair.Key, out var bytes) || !bytes.AsSpan().SequenceEqual(pair.Value))
                throw new SaveFormatException("The original save was changed. That should never happen, so the edit was stopped.");
        }
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var directory in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(Path.Combine(destination, Path.GetRelativePath(source, directory)));
        }
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            string dest = Path.Combine(destination, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(file, dest, overwrite: false);
        }
    }

    private static void TryDelete(string folder)
    {
        try { if (Directory.Exists(folder)) Directory.Delete(folder, true); } catch { /* keep the error from the write */ }
    }

    private sealed class SaveInfo
    {
        public string SaveName { get; set; } = "";
        public string GameVersion { get; set; } = "";
        public string Leader { get; set; } = "";
        public List<string> Origins { get; } = new();

        public List<PartySummary> Party { get; } = new();

        public string? NameFor(string? templateId, string entityId)
        {
            _ = entityId;
            if (templateId != null && CompanionTemplates.TryGetValue(templateId, out var name)) return name;
            return null;
        }

        /// <summary>The origin character a SaveInfo origin names, or null for custom origins and unknown values.</summary>
        public static string? OriginDisplayName(string origin)
        {
            string key = NormalizeName(origin ?? "");
            return key switch
            {
                "wyll" => "Wyll",
                "shadowheart" => "Shadowheart",
                "astarion" => "Astarion",
                "gale" => "Gale",
                "laezel" => "Lae'zel",
                "karlach" => "Karlach",
                "halsin" => "Halsin",
                "minthara" => "Minthara",
                "jaheira" => "Jaheira",
                "minsc" => "Minsc",
                "darkurge" or "thedarkurge" => "Dark Urge",
                _ => null
            };
        }

        public void ApplyClasses(List<PartyMember> characters)
        {
            var party = characters.Where(c => c.InParty).ToList();
            var used = new HashSet<int>();
            foreach (var member in party)
            {
                int match = -1;
                for (int i = 0; i < Party.Count && i < Origins.Count; i++)
                {
                    if (used.Contains(i)) continue;
                    if (!OriginMatches(Origins[i], member.DisplayName)) continue;
                    match = i;
                    break;
                }
                if (match < 0) continue;
                used.Add(match);
                member.Race = Party[match].Race;
                member.ClassName = Party[match].ClassName;
                member.Subclass = Party[match].Subclass;
                member.Classes = Party[match].Classes ?? new List<CharacterClass>();
            }

            var unmatchedMembers = party.Where(member => string.IsNullOrWhiteSpace(member.Race)).ToList();
            var unmatchedInfo = Enumerable.Range(0, Math.Min(Party.Count, Origins.Count))
                .Where(i => !used.Contains(i) && IsCustomOrigin(Origins[i]))
                .ToList();
            int custom = Math.Min(unmatchedMembers.Count, unmatchedInfo.Count);
            for (int i = 0; i < custom; i++)
            {
                unmatchedMembers[i].Race = Party[unmatchedInfo[i]].Race;
                unmatchedMembers[i].ClassName = Party[unmatchedInfo[i]].ClassName;
                unmatchedMembers[i].Subclass = Party[unmatchedInfo[i]].Subclass;
                unmatchedMembers[i].Classes = Party[unmatchedInfo[i]].Classes ?? new List<CharacterClass>();
            }
        }

        private static bool OriginMatches(string origin, string displayName)
        {
            if (string.IsNullOrWhiteSpace(origin) || IsCustomOrigin(origin)) return false;
            return NormalizeName(origin) == NormalizeName(displayName);
        }

        private static bool IsCustomOrigin(string origin) =>
            origin.Equals("Generic", StringComparison.OrdinalIgnoreCase)
            || origin.Equals("Custom", StringComparison.OrdinalIgnoreCase);

        private static string NormalizeName(string name)
        {
            var chars = name.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant);
            return new string(chars.ToArray());
        }
    }

    private sealed record PartySummary(string Race, string ClassName, string Subclass, List<CharacterClass>? Classes = null);

    private sealed record CharacterCreator(string EntityId, string TemplateId, string Uuid = "");
    private sealed record ItemRecord(string EntityId, string Name, bool IsGold);
}

internal static class FactoryItemExtensions
{
    public static bool IsGoldName(this ItemAdder.FactoryItem item) =>
        item.Template.Equals(SaveService.GoldTemplate, StringComparison.OrdinalIgnoreCase)
        || item.Stats.StartsWith("OBJ_Gold", StringComparison.OrdinalIgnoreCase);
}
