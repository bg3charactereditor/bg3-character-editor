namespace Bg3Editor.Core;

/// <summary>
/// Adds an item by copying one that is already in the save, then giving the copy
/// a new identifier and placing it in the chosen character's pack.
/// </summary>
public static class ItemAdder
{
    private const ulong None = ulong.MaxValue;

    /// <summary>
    /// How the last add chose its pattern: exact donor, kind donor, or library.
    /// </summary>
    internal static string LastPattern
    {
        get => LastPatternValue.Value ?? "";
        private set => LastPatternValue.Value = value;
    }

    private static readonly AsyncLocal<string?> LastPatternValue = new();

    public static string Add(LsfDocument globals, NewAgeBlob blob, string characterId, CatalogItem item, int amount) =>
        Add(globals, blob, characterId, item, amount, pack: true);

    /// <summary>
    /// Adds every item in one pass. Lookup tables are built once, each item
    /// uses the same construction as <see cref="Add"/>, and the character
    /// block is packed and checked once at the end.
    /// </summary>
    public static List<string> AddBatch(LsfDocument globals, NewAgeBlob blob, string characterId, IReadOnlyList<(CatalogItem Item, int Amount)> items)
    {
        var ids = new List<string>(items.Count);
        if (items.Count == 0) return ids;
        var previousReference = BatchReferenceValue.Value;
        BatchReferenceValue.Value = ReferenceIds(globals);
        try
        {
            AddBatchStrict(globals, blob, characterId, items, ids);
        }
        finally
        {
            BatchReferenceValue.Value = previousReference;
        }
        return ids;
    }

    private static void AddBatchStrict(LsfDocument globals, NewAgeBlob blob, string characterId, IReadOnlyList<(CatalogItem Item, int Amount)> items, List<string> ids)
    {
        // Build the save's stats, factory, and donor lookups once. Each add
        // still uses the same construction and checks as a single Add.
        _ = ItemCatalog.SaveStatsByTemplate(globals, blob);
        _ = ReadFactoryItems(globals);
        if (!blob.EntityIndex.ContainsKey(characterId))
            throw new SaveFormatException("That character is no longer in this save.");
        ulong startSize = blob.DataSize;
        // v1.0.3: every name the block points at must still be there afterwards.
        var textsBefore = NewAgePacker.ReferencedTexts(blob);
        blob.BeginDeferredRelocate();
        try
        {
            BeginDonorLookup(globals, blob);
            foreach (var (item, amount) in items)
            {
                // v1.0.2: an item added earlier in this batch is not a donor or
                // a reference shape for a later one. Each item is built and
                // checked against the items the game itself wrote, exactly as a
                // single add to the starting save would be.
                string added = Add(globals, blob, characterId, item, amount, pack: false);
                ids.Add(added);
                // Leftover table copies stay in the working block until a pack.
                // Reclaim them during a huge batch so memory stays close to the
                // packed save. The strict layout check still runs once at the end.
                if (blob.DataSize > startSize + 24UL * 1024UL * 1024UL)
                {
                    blob.EndDeferredRelocate();
                    blob.PackWorkingLayout();
                    startSize = blob.DataSize;
                    blob.BeginDeferredRelocate();
                }
            }
        }
        finally
        {
            blob.EndDeferredRelocate();
            EndDonorLookup();
        }
        blob.RefreshChecksum();
        blob.PackToGameLayout();
        NewAgePacker.VerifyTextsKept(textsBefore, blob);
    }

    /// <summary>One item that a batch left out, and the check that refused it.</summary>
    public sealed record BatchRefusal(int Index, CatalogItem Item, int Amount, string Message);

    /// <summary>The outcome of <see cref="AddBatchSkipping"/>.</summary>
    public sealed class BatchAddResult
    {
        /// <summary>The character block to keep. A rollback replaces the block object.</summary>
        public required NewAgeBlob Blob { get; init; }
        /// <summary>New entity ids, in batch order, for the items that were written.</summary>
        public List<(int Index, string EntityId)> Added { get; } = new();
        /// <summary>Items that were refused and left out, in batch order.</summary>
        public List<BatchRefusal> Refused { get; } = new();
        /// <summary>How many times a refused item made the batch return to a checkpoint.</summary>
        public int Rollbacks { get; internal set; }
        /// <summary>v1.0.3: how many checkpoint segments were replayed with one insert per new name.</summary>
        public int NamePoolFallbacks { get; internal set; }
    }

    /// <summary>Items written between rollback checkpoints in <see cref="AddBatchSkipping"/>.</summary>
    // v1.0.3: kept per test flow, so tests that change it cannot affect each other when they run in parallel. The app always uses 64.
    internal static int CheckpointInterval
    {
        get => CheckpointIntervalValue.Value ?? 64;
        set => CheckpointIntervalValue.Value = value;
    }

    private static readonly AsyncLocal<int?> CheckpointIntervalValue = new();

    /// <summary>
    /// v1.0.2: adds every item it can and leaves out items that fail their own
    /// add checks. Each item uses the same construction and checks as
    /// <see cref="AddBatch"/>. The batch keeps a packed checkpoint of the
    /// character block and the factory size. When an item is refused, the
    /// batch returns to the last checkpoint, which removes everything the
    /// refused item wrote, and replays the items after that checkpoint without
    /// it. Only <see cref="SaveFormatException"/> from an item's own add is
    /// treated as a refusal. Anything else stops the batch, and the save is
    /// not kept. The whole character block is still packed and checked once at
    /// the end, and a failure there refuses the save.
    /// </summary>
    public static BatchAddResult AddBatchSkipping(LsfDocument globals, NewAgeBlob blob, string characterId, IReadOnlyList<(CatalogItem Item, int Amount)> items, IProgress<(int Done, int Total)>? progress = null)
    {
        if (!blob.EntityIndex.ContainsKey(characterId))
            throw new SaveFormatException("That character is no longer in this save.");
        if (items.Count == 0) return new BatchAddResult { Blob = blob };
        var refused = new Dictionary<int, BatchRefusal>();
        var previousReference = BatchReferenceValue.Value;
        BatchReferenceValue.Value = ReferenceIds(globals);
        var startEntities = blob.Entities.Select(id => id.ToText()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // v1.0.3: every name the block points at must still be there afterwards.
        var textsBefore = NewAgePacker.ReferencedTexts(blob);
        try
        {
            _ = ItemCatalog.SaveStatsByTemplate(globals, blob);
            _ = ReadFactoryItems(globals);
            BeginDonorLookup(globals, blob);

            // Read-only pre-checks first. They change nothing, so a refusal
            // here needs no rollback.
            for (int i = 0; i < items.Count; i++)
            {
                var (item, amount) = items[i];
                try
                {
                    if (amount < 1 || amount > 9999)
                        throw new SaveFormatException("An item count must be between 1 and 9,999.");
                    var written = ResolveWrittenItem(globals, blob, item);
                    if (!written.Stackable && amount != 1)
                        throw new SaveFormatException($"{written.DisplayName} is not a stack, so the amount must be 1.");
                    EnsureCanAdd(globals, blob, item);
                }
                catch (SaveFormatException ex)
                {
                    refused[i] = new BatchRefusal(i, item, amount, ex.Message);
                }
            }

            var added = new List<(int Index, string EntityId)>();
            int rollbacks = 0;
            int nameFallbacks = 0;
            blob.BeginDeferredRelocate();
            var checkpoint = TakeCheckpoint(globals, blob, 0, 0);
            int sinceCheckpoint = 0;
            // v1.0.3: the new template and icon names for the next checkpoint
            // segment are written to the pools in one insert per pool, after the
            // checkpoint is taken. A rollback drops them with everything else and
            // the segment is planned again without the refused item. If a
            // segment ends with a planned name unused, or an item needed a name
            // the plan missed, the segment is replayed the v1.0.2 way (one insert
            // per new name), so no unused name is ever kept.
            bool legacySegment = !BatchNamePools;
            PendingValue.Value = legacySegment ? null : PlanSegmentNames(globals, blob, items, refused, 0);
            void ReturnToCheckpoint(ref int index)
            {
                blob = new NewAgeBlob((byte[])checkpoint.Bytes.Clone());
                blob.RestoreLoadPlain(checkpoint.LoadPlain);
                blob.BeginDeferredRelocate();
                globals.TruncateFactory(checkpoint.Factory);
                added.RemoveRange(checkpoint.AddedCount, added.Count - checkpoint.AddedCount);
                sinceCheckpoint = 0;
                index = checkpoint.NextIndex - 1;
            }
            bool ReplayIfNamesLeftOver(ref int index)
            {
                if (!PendingNamesLeftOver(blob)) return false;
                ReturnToCheckpoint(ref index);
                nameFallbacks++;
                legacySegment = true;
                PendingValue.Value = null;
                return true;
            }
            for (int i = 0; ; i++)
            {
                if (i >= items.Count)
                {
                    if (ReplayIfNamesLeftOver(ref i)) continue;
                    break;
                }
                if (refused.ContainsKey(i)) continue;
                var (item, amount) = items[i];
                try
                {
                    string id = Add(globals, blob, characterId, item, amount, pack: false);
                    // The whole-save checks for this one item, so a refusal
                    // there skips the item instead of refusing the save.
                    using (SaveTrace.Measure("item: whole-save item checks"))
                    {
                        var factory = ReadFactoryItems(globals);
                        var created = factory.Count > 0 && factory[^1].EntityId.Equals(id, StringComparison.OrdinalIgnoreCase)
                            ? factory[^1]
                            : factory.First(f => f.EntityId.Equals(id, StringComparison.OrdinalIgnoreCase));
                        // The item that was actually built, so its kind is not
                        // guessed again from the stats name alone.
                        SaveIntegrity.VerifyNewItem(startEntities, globals, blob, created, known: item);
                    }
                    added.Add((i, id));
                }
                catch (SaveFormatException ex)
                {
                    refused[i] = new BatchRefusal(i, item, amount, ex.Message);
                    // Return to the checkpoint and replay the items after it,
                    // without the refused one. The working block is dropped.
                    ReturnToCheckpoint(ref i);
                    rollbacks++;
                    PendingValue.Value = legacySegment ? null : PlanSegmentNames(globals, blob, items, refused, checkpoint.NextIndex);
                    continue;
                }
                progress?.Report((i + 1, items.Count));
                if (++sinceCheckpoint >= CheckpointInterval && i + 1 < items.Count)
                {
                    if (ReplayIfNamesLeftOver(ref i)) continue;
                    checkpoint = TakeCheckpoint(globals, blob, i + 1, added.Count);
                    sinceCheckpoint = 0;
                    legacySegment = !BatchNamePools;
                    PendingValue.Value = legacySegment ? null : PlanSegmentNames(globals, blob, items, refused, i + 1);
                }
            }
            PendingValue.Value = null;
            blob.EndDeferredRelocate();

            blob.RefreshChecksum();
            blob.PackToGameLayout();
            NewAgePacker.VerifyTextsKept(textsBefore, blob);
            InventoryGuard.RequireOwnedInventories(blob);
            foreach (var entry in added)
            {
                if (!blob.EntityIndex.ContainsKey(entry.EntityId))
                    throw new SaveFormatException("An added item was lost while the save was packed, so the save was not kept.");
            }
            var final = new BatchAddResult { Blob = blob, Rollbacks = rollbacks, NamePoolFallbacks = nameFallbacks };
            final.Added.AddRange(added);
            final.Refused.AddRange(refused.Values.OrderBy(r => r.Index));
            progress?.Report((items.Count, items.Count));
            return final;
        }
        finally
        {
            PendingValue.Value = null;
            EndDonorLookup();
            BatchReferenceValue.Value = previousReference;
        }
    }

    private sealed record Checkpoint(byte[] Bytes, (int Items, int Nodes, int Attributes) Factory, int NextIndex, int AddedCount, Dictionary<string, List<(int Off, ulong Value)[]?>> LoadPlain);

    /// <summary>
    /// Packs the working block (the same pack a large batch already does to
    /// drop leftover copies) and keeps a copy of it with the factory size.
    /// </summary>
    private static Checkpoint TakeCheckpoint(LsfDocument globals, NewAgeBlob blob, int nextIndex, int addedCount)
    {
        using var _ = SaveTrace.Measure("batch: checkpoint");
        blob.EndDeferredRelocate();
        blob.PackWorkingLayout();
        blob.BeginDeferredRelocate();
        blob.RefreshChecksum();
        return new Checkpoint((byte[])blob.WrittenBytes().Clone(), globals.FactoryMark(), nextIndex, addedCount, blob.SnapshotLoadPlain());
    }

    /// <summary>
    /// v1.0.3: when true (the default), <see cref="AddBatchSkipping"/> writes each
    /// checkpoint segment's new template and icon names with one insert per
    /// pool. False uses the v1.0.2 path (one insert per new name); tests use it
    /// to confirm both paths write the same bytes.
    /// </summary>
    internal static bool BatchNamePools
    {
        get => BatchNamePoolsValue.Value ?? true;
        set => BatchNamePoolsValue.Value = value;
    }

    private static readonly AsyncLocal<bool?> BatchNamePoolsValue = new();

    private static readonly AsyncLocal<PendingNames?> PendingValue = new();

    /// <summary>Names already placed in the pools for the current segment, and where.</summary>
    private sealed class PendingNames
    {
        public Dictionary<string, ulong> Templates { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, ulong> Icons { get; } = new(StringComparer.Ordinal);
        /// <summary>An item needed a name the plan did not include.</summary>
        public bool Missed { get; private set; }

        public void Inserted(ulong at, ulong added)
        {
            Missed = true;
            Shift(Templates, at, added);
            Shift(Icons, at, added);
        }

        public static void Shift(Dictionary<string, ulong> map, ulong at, ulong added)
        {
            foreach (var key in map.Keys.ToList())
                if (map[key] >= at) map[key] += added;
        }
    }

    /// <summary>
    /// Mirrors the template decision in <see cref="AddCore"/>: an item is
    /// retargeted when it has no exact donor or its donor has another template.
    /// </summary>
    private static bool WillRetarget(LsfDocument globals, NewAgeBlob blob, CatalogItem item)
    {
        bool spawnedBackpack = IsSpawnedBackpack(item);
        Donor? donor = ItemLibrary.LibraryOnly || spawnedBackpack ? null : FindDonor(globals, blob, item);
        if (donor == null) return true;
        return !string.IsNullOrWhiteSpace(item.Template) && TemplateDiffers(blob, donor.EntityIndex, item.Template);
    }

    /// <summary>The template strings the save's rows point at (the same rows <see cref="EnsureTemplate"/> reads).</summary>
    private static (Dictionary<ulong, string> ByPointer, HashSet<string> Names, ulong PoolEnd) ScanTemplatePool(NewAgeBlob blob)
    {
        var byPointer = new Dictionary<ulong, string>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        ulong poolEnd = 0;
        foreach (var tableName in new[] { "game.templates.v0.TemplateComponent", "game.visual.v5.GameObjectVisualComponent" })
        {
            if (!blob.ByName.TryGetValue(tableName, out var table)) continue;
            for (int row = 0; row < table.RowCount; row++)
            {
                var data = blob.Row(tableName, row);
                if (data.Length < 12 || BinaryUtil.U32(data, 8) != 36) continue;
                ulong ptr = BinaryUtil.U64(data, 0);
                string text = ReadAscii(blob, ptr, 36);
                if (!LooksLikeGuid(text)) continue;
                names.Add(text);
                byPointer.TryAdd(ptr, text);
                poolEnd = Math.Max(poolEnd, ptr + 36);
            }
        }
        return (byPointer, names, poolEnd);
    }

    /// <summary>The icon strings the save's icon records point at (the same records <see cref="EnsureIcon"/> reads).</summary>
    private static (Dictionary<ulong, string> ByPointer, HashSet<string> Names, ulong PoolEnd) ScanIconPool(NewAgeBlob blob)
    {
        var byPointer = new Dictionary<ulong, string>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        ulong poolEnd = 0;
        if (!blob.ByName.TryGetValue("game.icons.v2.Component", out var icons)) return (byPointer, names, 0);
        for (int row = 0; row < icons.RowCount; row++)
        {
            var data = blob.Row(icons.Name, row);
            if (data.Length < 16) continue;
            ulong begin = BinaryUtil.U64(data, 0);
            ulong end = BinaryUtil.U64(data, 8);
            if (end < begin + 12 || end - begin > 200) continue;
            var record = blob.ReadData(begin, (int)(end - begin));
            uint length = BinaryUtil.U32(record, 8);
            if (length == 0 || length > 120) continue;
            ulong ptr = BinaryUtil.U64(record, 0);
            poolEnd = Math.Max(poolEnd, ptr + length);
            string text = ReadAscii(blob, ptr, length);
            if (text.Length != (int)length) continue;
            names.Add(text);
            byPointer.TryAdd(ptr, text);
        }
        return (byPointer, names, poolEnd);
    }

    /// <summary>
    /// Writes the new template and icon names that the next checkpoint segment
    /// (the next <see cref="CheckpointInterval"/> items not yet refused) will
    /// need, in the order those items first use them, with one insert per
    /// pool. That is the same order and place the v1.0.2 per-item inserts
    /// produce. Only reads decide what is needed; an item whose checks fail
    /// here is refused by its own add, which then plans the segment again.
    /// </summary>
    private static PendingNames PlanSegmentNames(LsfDocument globals, NewAgeBlob blob, IReadOnlyList<(CatalogItem Item, int Amount)> items, IReadOnlyDictionary<int, BatchRefusal> refused, int start)
    {
        using var _ = SaveTrace.Measure("batch: plan names");
        var plan = new PendingNames();
        var templates = ScanTemplatePool(blob);
        var icons = ScanIconPool(blob);
        var newTemplates = new List<string>();
        var newIcons = new List<string>();
        var seenTemplates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenIcons = new HashSet<string>(StringComparer.Ordinal);
        int taken = 0;
        for (int i = start; i < items.Count && taken < CheckpointInterval; i++)
        {
            if (refused.ContainsKey(i)) continue;
            taken++;
            try
            {
                var item = ResolveWrittenItem(globals, blob, items[i].Item);
                if (!WillRetarget(globals, blob, item)) continue;
                string template = NormalizeTemplate(item.Template);
                if (!templates.Names.Contains(template) && seenTemplates.Add(template)) newTemplates.Add(template);
                if (!string.IsNullOrWhiteSpace(item.Icon) && !icons.Names.Contains(item.Icon) && seenIcons.Add(item.Icon))
                    newIcons.Add(item.Icon);
            }
            catch (SaveFormatException)
            {
                // The item's own add reports the reason.
            }
        }

        ulong templateEnd = templates.PoolEnd;
        if (newIcons.Count > 0 && icons.PoolEnd != 0)
        {
            var bytes = System.Text.Encoding.ASCII.GetBytes(string.Concat(newIcons));
            using (SaveTrace.Measure("batch: icon pool insert"))
                blob.Insert(icons.PoolEnd, bytes);
            ulong offset = 0;
            foreach (var icon in newIcons)
            {
                plan.Icons[icon] = icons.PoolEnd + offset;
                offset += (ulong)System.Text.Encoding.ASCII.GetByteCount(icon);
            }
            // The insert moved every string after it, so read the template pool again.
            templateEnd = ScanTemplatePool(blob).PoolEnd;
        }
        if (newTemplates.Count > 0 && templateEnd != 0)
        {
            var bytes = System.Text.Encoding.ASCII.GetBytes(string.Concat(newTemplates));
            using (SaveTrace.Measure("batch: template pool insert"))
                blob.Insert(templateEnd, bytes);
            PendingNames.Shift(plan.Icons, templateEnd, (ulong)bytes.Length);
            ulong offset = 0;
            foreach (var template in newTemplates)
            {
                plan.Templates[template] = templateEnd + offset;
                offset += 36;
            }
        }
        return plan;
    }

    /// <summary>
    /// True when the current segment has a planned name that no item points at,
    /// or an item needed a name the plan missed. The segment is then replayed
    /// the v1.0.2 way so the save matches what v1.0.2 writes.
    /// </summary>
    private static bool PendingNamesLeftOver(NewAgeBlob blob)
    {
        var plan = PendingValue.Value;
        if (plan == null) return false;
        if (plan.Missed) return true;
        if (plan.Templates.Count > 0)
        {
            var templates = ScanTemplatePool(blob).ByPointer;
            foreach (var (name, at) in plan.Templates)
                if (!templates.TryGetValue(at, out var text) || !text.Equals(name, StringComparison.OrdinalIgnoreCase)) return true;
        }
        if (plan.Icons.Count > 0)
        {
            var icons = ScanIconPool(blob).ByPointer;
            foreach (var (name, at) in plan.Icons)
                if (!icons.TryGetValue(at, out var text) || !text.Equals(name, StringComparison.Ordinal)) return true;
        }
        return false;
    }

    private static readonly AsyncLocal<HashSet<string>?> BatchReferenceValue = new();

    private static HashSet<string> ReferenceIds(LsfDocument globals) =>
        ReadFactoryItems(globals).Select(item => item.EntityId).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// During a batch, only items that were in the save before the batch began
    /// (items the game itself wrote) are used as donors, factory patterns, or
    /// reference shapes. Outside a batch every item counts.
    /// </summary>
    /// <summary>Sets the items new items are compared with; null compares with every item (the v1.0.1 rule).</summary>
    internal static IDisposable ReferenceScope(IReadOnlySet<string>? entityIds) => new ReferenceRestore(entityIds);

    private sealed class ReferenceRestore : IDisposable
    {
        private readonly HashSet<string>? _previous = BatchReferenceValue.Value;
        public ReferenceRestore(IReadOnlySet<string>? ids) =>
            BatchReferenceValue.Value = ids == null ? null : new HashSet<string>(ids, StringComparer.OrdinalIgnoreCase);
        public void Dispose() => BatchReferenceValue.Value = _previous;
    }

    internal static bool IsReferenceItem(string entityId)
    {
        var set = BatchReferenceValue.Value;
        return set == null || set.Contains(entityId);
    }

    private static string Add(LsfDocument globals, NewAgeBlob blob, string characterId, CatalogItem item, int amount, bool pack)
    {
        if (amount < 1 || amount > 9999)
            throw new SaveFormatException("An item count must be between 1 and 9,999.");
        item = ResolveWrittenItem(globals, blob, item);
        if (!item.Stackable && amount != 1)
            throw new SaveFormatException($"{item.DisplayName} is not a stack, so the amount must be 1.");
        if (!blob.EntityIndex.TryGetValue(characterId, out int character))
            throw new SaveFormatException("That character is no longer in this save.");
        using (SaveTrace.Measure("item: ensure can add"))
            EnsureCanAdd(globals, blob, item);
        blob.BeginDeferredRelocate();
        try
        {
            string added;
            using (SaveTrace.Measure("item: build"))
                added = AddCore(globals, blob, characterId, item, amount, character);
            blob.EndDeferredRelocate();
            using (SaveTrace.Measure("item: owned inventories"))
                InventoryGuard.RequireOwnedInventories(blob);
            if (pack)
            {
                blob.RefreshChecksum();
                blob.PackToGameLayout();
            }
            return added;
        }
        catch
        {
            blob.EndDeferredRelocate();
            throw;
        }
    }

    /// <summary>
    /// When this save already stores a stats name for the template, write that
    /// name. The root template can inherit a different name, and the copy then
    /// fails the stats check even though the bag itself is valid.
    /// </summary>
    internal static CatalogItem ResolveWrittenItem(LsfDocument globals, NewAgeBlob blob, CatalogItem item)
    {
        if (string.IsNullOrWhiteSpace(item.Template)) return item;
        var saved = ItemCatalog.SaveStatsByTemplate(globals, blob);
        if (!saved.TryGetValue(item.Template, out string? stats) || string.IsNullOrWhiteSpace(stats))
            return item;
        if (stats.Equals(item.Stats, StringComparison.OrdinalIgnoreCase)) return item;
        return item.WithStats(stats, item.Stackable);
    }

    private static string AddCore(LsfDocument globals, NewAgeBlob blob, string characterId, CatalogItem item, int amount, int character)
    {

        // --force-library still copies a real carried item when the save has one.
        // The library record is only the fallback when no carried item of that kind exists.
        // LibraryOnly skips those donors so a captured kind can be written on its own.
        // A backpack already in the save is a world container. A newly added
        // backpack has to match the game-made spawn, including its own inventory.
        bool spawnedBackpack = IsSpawnedBackpack(item);
        bool container = ItemKind.IsContainer(item);
        var findTrace = SaveTrace.Measure("build: find donor");
        Donor? donor = ItemLibrary.LibraryOnly || spawnedBackpack ? null : FindDonor(globals, blob, item);
        bool retarget = donor == null;
        ItemLibraryRecord? library = null;
        LastPattern = donor == null ? "" : "exact donor";
        if (donor == null)
        {
            if (string.IsNullOrWhiteSpace(item.Template) || (!item.FromGame && !ItemLibrary.ForceLibrary && !ItemLibrary.LibraryOnly))
                throw new SaveFormatException($"This save has no copy of {item.DisplayName} that can be used as a pattern. Choose the game folder to add an item that is not already in the save.");
            // A library record was captured from a spawned item, and its flags
            // and component set do not match the items already carried in a
            // played save. Copy a real carried item of the same kind when one
            // exists, and use the library record only when the save has none.
            // The container library record is the game-made backpack. Other
            // containers copy a real carried container and then receive their
            // own inventory.
            if (!ItemLibrary.LibraryOnly && !spawnedBackpack)
                donor = container ? FindContainerDonor(globals, blob, item) : FindKindDonor(globals, blob, item);
            if (donor != null)
                LastPattern = "kind donor";
            else if (container && !spawnedBackpack)
            {
                throw new SaveFormatException($"This save has no real container to copy for {item.DisplayName}. The item was not added.");
            }
            else
            {
                library = ItemLibrary.Find(ItemKind.Of(item))
                    ?? throw new SaveFormatException($"This save has no real {ItemKind.Of(item)} to copy for {item.DisplayName}. The item was not added.");
                donor = FindScaffold(globals, blob, item, library)
                    ?? throw new SaveFormatException($"This save has no item that can be reshaped into a {ItemKind.Of(item)} for {item.DisplayName}. The item was not added.");
                LastPattern = "library";
            }
        }

        findTrace.Dispose();
        var rowsTrace = SaveTrace.Measure("build: blob rows");
        if (!retarget && !string.IsNullOrWhiteSpace(item.Template) && TemplateDiffers(blob, donor.EntityIndex, item.Template))
            retarget = true;

        int inventory = MainInventory(blob, character);
        var inventoryId = blob.Entities[inventory];
        var ownerId = blob.Entities[character];

        // Game saves keep every template GUID in one packed pool and every icon
        // in another. A retargeted item has to reuse those strings, or add the
        // new ones to the pools, and point both of its records at the same copy.
        // Insert before copying rows so the copied pointers stay current.
        ulong templateAt = 0;
        ulong iconAt = 0;
        if (retarget)
        {
            // Icon strings sit in front of the template pool, so inserting the
            // icon moves a template that was just added at the pool end.
            // v1.0.3: inside a batch the new names were already written to the
            // pools for this checkpoint segment, so no insert happens here.
            using (SaveTrace.Measure("rows: ensure template"))
                templateAt = EnsureTemplate(blob, item.Template).At;
            if (!string.IsNullOrWhiteSpace(item.Icon))
            {
                ulong iconPoolEnd = IconPoolEnd(blob);
                bool iconInserted;
                using (SaveTrace.Measure("rows: ensure icon"))
                    (iconAt, iconInserted) = EnsureIcon(blob, item.Icon);
                if (iconInserted && iconAt == iconPoolEnd && templateAt >= iconAt)
                    templateAt += (ulong)item.Icon.Length;
            }
        }

        var owned = new List<(string Table, byte[] Row)>();
        foreach (var table in blob.Tables)
        {
            if (table.Owners == null) continue;
            if (!blob.TryOwnerRow(table.Name, donor.EntityIndex, out int row)) continue;
            owned.Add((table.Name, blob.Row(table.Name, row).ToArray()));
        }
        if (!retarget && !owned.Any(r => r.Table == "game.inventory.v0.MemberComponent"))
            throw new SaveFormatException($"{item.DisplayName} is not in an inventory, so it cannot be copied.");
        if (owned.Count == 0)
            throw new SaveFormatException($"{item.DisplayName} has no item data that can be copied.");
        var newId = NewGuid();
        var creatorUuid = NewGuid();
        var rowsM3 = SaveTrace.Measure("rows: add entity");
        int newIndex = (int)blob.AddEntity(newId);
        rowsM3.Dispose();
        var rowsM4 = SaveTrace.Measure("rows: ref copy");
        ulong copyRef = blob.EnsureReference(newId);
        rowsM4.Dispose();
        var rowsM5 = SaveTrace.Measure("rows: ref inv");
        ulong inventoryRef = blob.EnsureReference(inventoryId);
        rowsM5.Dispose();
        var rowsM6 = SaveTrace.Measure("rows: ref owner");
        ulong ownerRef = blob.EnsureReference(ownerId);
        rowsM6.Dispose();

        // AddEntity rebuilds the identifier table. Copy the donor rows after that
        // rewrite so a container keeps pointers into the current identifier table.
        owned.Clear();
        foreach (var table in blob.Tables)
        {
            if (table.Owners == null) continue;
            if (!blob.TryOwnerRow(table.Name, donor.EntityIndex, out int row)) continue;
            owned.Add((table.Name, blob.Row(table.Name, row).ToArray()));
        }
        if (library != null)
            owned = ShapeOwned(blob, owned, library, item.DisplayName);

        var rowsM7 = SaveTrace.Measure("rows: next slot");
        var (slot, position, slotTail) = NextSlot(blob, inventory);
        rowsM7.Dispose();
        var memberData = new byte[16];
        BinaryUtil.WriteU64(memberData, 0, inventoryRef);
        BinaryUtil.WriteU32(memberData, 8, (uint)slot);
        var rowsM8 = SaveTrace.Measure("rows: record member");
        ulong memberAt = AddRecord(blob, "game.inventory.v0.MemberData", memberData);
        rowsM8.Dispose();

        var slotData = new byte[16];
        BinaryUtil.WriteU64(slotData, 0, copyRef);
        BinaryUtil.WriteU32(slotData, 8, position);
        slotTail.CopyTo(slotData, 12);
        var rowsM9 = SaveTrace.Measure("rows: record slot");
        ulong slotAt = AddRecord(blob, "game.inventory.v0.ContainerSlotData", slotData);
        rowsM9.Dispose();
        using (SaveTrace.Measure("rows: append inv"))
            AppendToInventory(blob, inventory, slot, slotAt);
        using (SaveTrace.Measure("rows: container data"))
            UpdateContainerData(blob, inventory);
        using (SaveTrace.Measure("rows: owner lists"))
            AddToOwnerLists(blob, character, copyRef);

        foreach (var (table, row) in owned)
        {
            if (table is "game.inventory.v0.MemberComponent"
                or "game.inventory.v0.WieldingComponent"
                or "game.item.v0.IsStoryItemComponent"
                or "game.inventory.v0.NewStackComponent"
                or "game.inventory.v0.StackMemberComponent"
                or "game.inventory.v0.WieldedComponent")
                continue;
            // A Script Extender shield spawn does not carry the inventory-data
            // flag that a shield already sitting in a pack has picked up.
            if (table == "game.v0.InventoryItemDataPopulatedComponent" && ItemKind.Of(item) == "shield")
                continue;

            if (table == "game.sight.v0.DataComponent" && row.Length >= 16)
                NewGuid().Bytes.CopyTo(row, 0);
            if (retarget && table is "game.templates.v0.TemplateComponent" or "game.visual.v5.GameObjectVisualComponent")
                RetargetTemplate(row, templateAt);
            if (retarget && table == "game.icons.v2.Component")
                RetargetIcon(blob, row, item.Icon, iconAt);
            if (retarget && table == "game.visual.v5.GameObjectVisualComponent")
                RetargetVisualIcon(row, item.Icon, iconAt);
            if (table == "game.v0.OwneeCurrentComponent" && row.Length >= 8)
                BinaryUtil.WriteU64(row, 0, ownerRef);
            if (table == "game.v2.OwneeHistoryComponent" && row.Length >= 24)
            {
                BinaryUtil.WriteU64(row, 0, ownerRef);
                BinaryUtil.WriteU64(row, 8, ownerRef);
                BinaryUtil.WriteU64(row, 16, None);
            }
            using (SaveTrace.Measure("rows: add rows"))
                blob.AddRow(table, newIndex, row);
        }

        var memberRow = new byte[8];
        BinaryUtil.WriteU64(memberRow, 0, memberAt);
        blob.AddRow("game.inventory.v0.MemberComponent", newIndex, memberRow);

        // Game-created pack items, including the Script Extender spawns, carry this
        // component. Potions and food already in the save often do not.
        // Stack rows belong only to items the game itself stacks. A stacked
        // donor, or another template that shares a stats name, must not add
        // stack components to a non-stackable item.
        bool stacked = item.Stackable;
        if (!stacked
            && blob.ByName.TryGetValue("game.v0.OwnedAsLootComponent", out var loot)
            && loot.Owners != null
            && !owned.Any(row => row.Table == "game.v0.OwnedAsLootComponent"))
        {
            blob.AddRow("game.v0.OwnedAsLootComponent", newIndex, new byte[] { 0 });
        }

        // A copied bag must own a new inventory. Copying the donor's inventory
        // pointer leaves two bags naming the same contents, and the inventory
        // still names the original bag as its owner.
        using (SaveTrace.Measure("rows: clone containers"))
            CloneContainerInventories(blob, newIndex, newId, donor.EntityId);
        copyRef = blob.EnsureReference(newId);

        if (stacked)
            using (SaveTrace.Measure("rows: stack"))
                AddStack(blob, newIndex, copyRef, amount);

        // The game keeps every icon record in game.icons.v1.Icon as well as on
        // the item. A retargeted item writes a new record, and the loader hangs
        // if that record is missing from the icon table.
        using (SaveTrace.Measure("rows: display name"))
            OwnDisplayName(blob, newIndex);
        using (SaveTrace.Measure("rows: register icon"))
            RegisterIcon(blob, newIndex);

        rowsTrace.Dispose();
        var factoryTrace = SaveTrace.Measure("build: factory source");
        string factorySource = donor.EntityId;
        if (retarget && library == null)
        {
            string? carriedMatch = null;
            string? anyMatch = null;
            foreach (var other in ReadFactoryItems(globals))
            {
                if (!other.Stats.Equals(item.Stats, StringComparison.OrdinalIgnoreCase)) continue;
                if (!IsReferenceItem(other.EntityId)) continue;
                if (!blob.EntityIndex.TryGetValue(other.EntityId, out int otherEntity)) continue;
                // A pouch can share OBJ_GenericLootItem with ordinary loot.
                // Its factory record has to come from another container.
                if (container && !blob.TryOwnerRow("game.inventory.v0.OwnerComponent", otherEntity, out _)) continue;
                anyMatch ??= other.EntityId;
                if (blob.TryOwnerRow("game.inventory.v0.MemberComponent", otherEntity, out _))
                {
                    carriedMatch = other.EntityId;
                    break;
                }
            }
            if (carriedMatch != null || anyMatch != null)
                factorySource = carriedMatch ?? anyMatch!;
            else if (ItemKind.Of(item) == "potion" && VariableCount(globals, factorySource) == 0)
            {
                foreach (var other in ReadFactoryItems(globals))
                {
                    if (!IsReferenceItem(other.EntityId)) continue;
                    if (!blob.EntityIndex.TryGetValue(other.EntityId, out int otherEntity)) continue;
                    string icon = ReadIcon(blob, otherEntity);
                    if (!ItemKind.Of(other.Stats, "", "", icon).Equals("potion", StringComparison.OrdinalIgnoreCase)) continue;
                    if (VariableCount(globals, other.EntityId) == 0) continue;
                    factorySource = other.EntityId;
                    if (blob.TryOwnerRow("game.inventory.v0.MemberComponent", otherEntity, out _))
                        break;
                }
            }
        }
        factoryTrace.Dispose();
        var cloneTrace = SaveTrace.Measure("build: clone factory");
        string donorUuid = CreatorUuid(globals, factorySource);
        globals.CloneItem(factorySource, newId.Bytes, creatorUuid.Bytes);
        globals.EnsureLastCreatorUuid(creatorUuid.Bytes);
        if (retarget)
            globals.RetargetLastItem(LarianGuid.Parse(item.Template).Bytes, item.Stats, donorUuid, creatorUuid.ToText());
        else
            globals.ReplaceLastItemIdentity(donorUuid, creatorUuid.ToText());
        if (retarget)
            globals.MarkLastItemSpawned();
        cloneTrace.Dispose();
        // A copied item keeps the donor's statuses. Each status handle is unique
        // in a game save. Leaving the donor handle in place loads, and session
        // teardown then frees that status twice.
        using (SaveTrace.Measure("item: reissue statuses"))
            globals.ReissueLastItemStatuses();
        if (library != null)
        {
            globals.ShapeLastItem(library.FactoryChildren, library.VariableCount);
            if (ItemShapeData.TryVariables(item.Template, out var variables))
                globals.ReplaceLastItemVariables(variables, newId.ToText());
            ApplyVerifiedRows(blob, newIndex, item);
            ItemStructureCheck.VerifyLibrary(globals, blob, newId.ToText(), library, item, stacked, amount);
        }
        else
            using (SaveTrace.Measure("item: verify"))
                ItemStructureCheck.Verify(globals, blob, newId.ToText(), donor.EntityId, item, stacked, amount, factorySource);
        // Donor and library checks run first. The game's own spawn can still
        // use a different CanShootThrough, Health, Use, or Participant set.
        using (SaveTrace.Measure("build: align"))
            ItemComponentAlign.Apply(blob, newIndex, item);
        return newId.ToText();
    }

    public static void EnsureCanAdd(LsfDocument globals, NewAgeBlob blob, CatalogItem item)
    {
        item = ResolveWrittenItem(globals, blob, item);
        ItemCatalogFilter.RefuseIfExcluded(item);
        if (!string.IsNullOrWhiteSpace(item.Template) && ItemShapeData.IsRefused(item.Template))
            throw new SaveFormatException($"{item.DisplayName} was not verified in a game-made save, so it was not added.");
        bool spawnedBackpack = IsSpawnedBackpack(item);
        bool container = ItemKind.IsContainer(item);
        if (!ItemLibrary.LibraryOnly && !spawnedBackpack && FindDonor(globals, blob, item) != null) return;
        if (string.IsNullOrWhiteSpace(item.Template) || (!item.FromGame && !ItemLibrary.ForceLibrary && !ItemLibrary.LibraryOnly))
            throw new SaveFormatException($"This save has no copy of {item.DisplayName} that can be used as a pattern. Choose the game folder to add an item that is not already in the save.");
        if (!ItemLibrary.LibraryOnly && !spawnedBackpack && container && FindContainerDonor(globals, blob, item) != null) return;
        if (!ItemLibrary.LibraryOnly && !spawnedBackpack && !container && FindKindDonor(globals, blob, item) != null) return;
        if (container && !spawnedBackpack)
            throw new SaveFormatException($"This save has no real container to copy for {item.DisplayName}. The item was not added.");
        var library = ItemLibrary.Find(ItemKind.Of(item));
        if (library != null && FindScaffold(globals, blob, item, library) != null) return;
        throw new SaveFormatException($"This save has no real {ItemKind.Of(item)} to copy for {item.DisplayName}. The item was not added.");
    }

    private static void RetargetTemplate(byte[] row, ulong templateAt)
    {
        if (row.Length < 12)
            throw new SaveFormatException("An item's template record is not the layout this editor knows.");
        uint length = BinaryUtil.U32(row, 8);
        if (length != 36)
            throw new SaveFormatException("An item's template record is not the layout this editor knows.");
        BinaryUtil.WriteU64(row, 0, templateAt);
        BinaryUtil.WriteU32(row, 8, 36);
    }

    private static (ulong At, bool Inserted) EnsureTemplate(NewAgeBlob blob, string template)
    {
        string wanted = NormalizeTemplate(template);
        ulong poolEnd = 0;
        foreach (var tableName in new[] { "game.templates.v0.TemplateComponent", "game.visual.v5.GameObjectVisualComponent" })
        {
            if (!blob.ByName.TryGetValue(tableName, out var table)) continue;
            for (int row = 0; row < table.RowCount; row++)
            {
                var data = blob.Row(tableName, row);
                if (data.Length < 12 || BinaryUtil.U32(data, 8) != 36) continue;
                ulong ptr = BinaryUtil.U64(data, 0);
                string text = ReadAscii(blob, ptr, 36);
                if (text.Equals(wanted, StringComparison.OrdinalIgnoreCase)) return (ptr, false);
                if (LooksLikeGuid(text)) poolEnd = Math.Max(poolEnd, ptr + 36);
            }
        }
        if (poolEnd == 0)
            throw new SaveFormatException("This save has no template pool to hold the new item.");
        var pending = PendingValue.Value;
        if (pending != null && pending.Templates.TryGetValue(wanted, out ulong planned))
            return (planned, false);
        var bytes = System.Text.Encoding.ASCII.GetBytes(wanted);
        ulong at;
        using (SaveTrace.Measure("rows: template insert"))
            at = blob.Insert(poolEnd, bytes);
        pending?.Inserted(at, (ulong)bytes.Length);
        return (at, true);
    }

    private static (ulong At, bool Inserted) EnsureIcon(NewAgeBlob blob, string icon)
    {
        ulong poolEnd = 0;
        if (blob.ByName.TryGetValue("game.icons.v2.Component", out var icons))
        {
            for (int row = 0; row < icons.RowCount; row++)
            {
                var data = blob.Row(icons.Name, row);
                if (data.Length < 16) continue;
                ulong begin = BinaryUtil.U64(data, 0);
                ulong end = BinaryUtil.U64(data, 8);
                if (end < begin + 12 || end - begin > 200) continue;
                var record = blob.ReadData(begin, (int)(end - begin));
                uint length = BinaryUtil.U32(record, 8);
                if (length == 0 || length > 120) continue;
                ulong ptr = BinaryUtil.U64(record, 0);
                poolEnd = Math.Max(poolEnd, ptr + length);
                if (length == (uint)icon.Length && ReadAscii(blob, ptr, length).Equals(icon, StringComparison.Ordinal))
                    return (ptr, false);
            }
        }
        if (poolEnd == 0)
            throw new SaveFormatException("This save has no icon pool to hold the new item.");
        var pending = PendingValue.Value;
        if (pending != null && pending.Icons.TryGetValue(icon, out ulong planned))
            return (planned, false);
        var bytes = System.Text.Encoding.ASCII.GetBytes(icon);
        ulong at;
        using (SaveTrace.Measure("rows: icon insert"))
            at = blob.Insert(poolEnd, bytes);
        pending?.Inserted(at, (ulong)bytes.Length);
        return (at, true);
    }

    private static ulong IconPoolEnd(NewAgeBlob blob)
    {
        ulong poolEnd = 0;
        if (!blob.ByName.TryGetValue("game.icons.v2.Component", out var icons)) return 0;
        for (int row = 0; row < icons.RowCount; row++)
        {
            var data = blob.Row(icons.Name, row);
            if (data.Length < 16) continue;
            ulong begin = BinaryUtil.U64(data, 0);
            ulong end = BinaryUtil.U64(data, 8);
            if (end < begin + 12 || end - begin > 200) continue;
            var record = blob.ReadData(begin, (int)(end - begin));
            uint length = BinaryUtil.U32(record, 8);
            if (length == 0 || length > 120) continue;
            poolEnd = Math.Max(poolEnd, BinaryUtil.U64(record, 0) + length);
        }
        return poolEnd;
    }

    private static string ReadAscii(NewAgeBlob blob, ulong at, uint length)
    {
        try { return System.Text.Encoding.ASCII.GetString(blob.ReadData(at, (int)length)).TrimEnd('\0'); }
        catch { return ""; }
    }

    private static bool LooksLikeGuid(string text) =>
        text.Length == 36 && Guid.TryParse(text, out _);

    private static string NormalizeTemplate(string template)
    {
        if (!Guid.TryParse(template, out var guid))
            throw new SaveFormatException("The new item's template identifier is not a GUID.");
        return guid.ToString();
    }

    /// <summary>
    /// Game saves give each item its own display-name rows. A copied item
    /// that still points at the donor's rows is refused by the loader checks.
    /// The rows live in game.display_names.v0.DisplayNameTS, and each handle
    /// lives in core.v0.TranslatedString.
    /// </summary>
    private static void OwnDisplayName(NewAgeBlob blob, int entity)
    {
        const string table = "game.display_names.v2.Component";
        if (!blob.TryOwnerRow(table, entity, out int row)) return;
        var component = blob.Row(table, row);
        if (component.Length < 16) return;
        ulong begin = BinaryUtil.U64(component, 0);
        ulong end = BinaryUtil.U64(component, 8);
        if (end < begin + 32 || end - begin > 200 || (end - begin) % 32 != 0 || end > blob.DataSize) return;

        int users = 0;
        var names = blob.Require(table);
        for (int i = 0; i < names.RowCount; i++)
        {
            if (BinaryUtil.U64(blob.Row(table, i), 0) == begin) users++;
        }
        if (users <= 1) return;
        if (!blob.ByName.ContainsKey("game.display_names.v0.DisplayNameTS")
            || !blob.ByName.ContainsKey("core.v0.TranslatedString"))
            return;

        var record = blob.ReadData(begin, (int)(end - begin)).ToArray();
        var handleRows = new List<byte[]>();
        for (int off = 0; off + 32 <= record.Length; off += 32)
            handleRows.Add(ReadTranslatedRow(blob, BinaryUtil.U64(record, off)));
        // Each AddRow moves the translated-string table, so the new handles are
        // addressed only after the last append.
        int firstHandle = blob.Require("core.v0.TranslatedString").RowCount;
        foreach (var handleRow in handleRows)
            AppendTableRow(blob, "core.v0.TranslatedString", handleRow);
        var translated = blob.Require("core.v0.TranslatedString");
        ulong translatedStart = (ulong)(translated.Start - NewAgeBlob.HeaderLength);
        for (int i = 0; i < handleRows.Count; i++)
        {
            ulong copied = translatedStart + (ulong)((firstHandle + i) * translated.RowLength);
            BinaryUtil.WriteU64(record, i * 32, copied);
        }

        // Each AddRow moves the table, so the new rows are addressed only after
        // the last append.
        int firstRow = blob.Require("game.display_names.v0.DisplayNameTS").RowCount;
        for (int off = 0; off + 32 <= record.Length; off += 32)
            AppendTableRow(blob, "game.display_names.v0.DisplayNameTS", record.AsSpan(off, 32).ToArray());
        var displayTable = blob.Require("game.display_names.v0.DisplayNameTS");
        ulong first = (ulong)(displayTable.Start - NewAgeBlob.HeaderLength) + (ulong)(firstRow * displayTable.RowLength);

        row = blob.OwnerRow(table, entity);
        var info = blob.Require(table);
        ulong rowAt = (ulong)(info.Start - NewAgeBlob.HeaderLength + row * info.RowLength);
        blob.WriteData(rowAt, BitConverter.GetBytes(first));
        blob.WriteData(rowAt + 8, BitConverter.GetBytes(first + (ulong)record.Length));
    }

    private static byte[] ReadTranslatedRow(NewAgeBlob blob, ulong ptr)
    {
        var table = blob.Require("core.v0.TranslatedString");
        ulong start = (ulong)(table.Start - NewAgeBlob.HeaderLength);
        ulong stop = start + (ulong)(table.RowCount * table.RowLength);
        if (ptr < start || ptr + (ulong)table.RowLength > stop || (ptr - start) % (ulong)table.RowLength != 0)
            throw new SaveFormatException("A display-name handle is outside the save's translated-string table.");
        int index = (int)((ptr - start) / (ulong)table.RowLength);
        return blob.Row(table.Name, index).ToArray();
    }

    /// <summary>
    /// Icon records are rows of game.icons.v1.Icon. The item's icon component
    /// has to point at that row.
    /// </summary>
    private static void RegisterIcon(NewAgeBlob blob, int entity)
    {
        if (!blob.ByName.TryGetValue("game.icons.v1.Icon", out var table) || table.RowLength < 24) return;
        if (!blob.TryOwnerRow("game.icons.v2.Component", entity, out int row)) return;
        var data = blob.Row("game.icons.v2.Component", row);
        if (data.Length < 16) return;
        ulong begin = BinaryUtil.U64(data, 0);
        ulong end = BinaryUtil.U64(data, 8);
        if (end < begin + 24 || end - begin > 200) return;
        // Game saves give every item its own icon-table rows. A copied item
        // that still points at the donor's rows loads, then the session
        // teardown frees that record twice. A gold pile keeps two rows, the
        // small pile and the large pile, and both rows have to be copied.
        if (IconSpanInTable(blob, begin, end) && IconSpanUsers(blob, begin) <= 1) return;
        if ((end - begin) % (ulong)table.RowLength != 0) return;
        int rowCount = (int)((end - begin) / (ulong)table.RowLength);
        var records = new byte[rowCount][];
        for (int i = 0; i < rowCount; i++)
            records[i] = blob.ReadData(begin + (ulong)(i * table.RowLength), table.RowLength).ToArray();
        foreach (var record in records)
            AppendTableRow(blob, "game.icons.v1.Icon", record);
        table = blob.Require("game.icons.v1.Icon");
        ulong copied = (ulong)(table.Start - NewAgeBlob.HeaderLength) + (ulong)((table.RowCount - rowCount) * table.RowLength);
        row = blob.OwnerRow("game.icons.v2.Component", entity);
        var info = blob.Require("game.icons.v2.Component");
        ulong rowAt = (ulong)(info.Start - NewAgeBlob.HeaderLength + row * info.RowLength);
        blob.WriteData(rowAt, BitConverter.GetBytes(copied));
        blob.WriteData(rowAt + 8, BitConverter.GetBytes(copied + (ulong)(rowCount * table.RowLength)));
    }

    private static int IconSpanUsers(NewAgeBlob blob, ulong begin)
    {
        if (!blob.ByName.TryGetValue("game.icons.v2.Component", out var icons)) return 0;
        int users = 0;
        for (int row = 0; row < icons.RowCount; row++)
        {
            if (blob.ReadU64(icons.Name, row, 0) == begin) users++;
        }
        return users;
    }

    private static bool IconSpanInTable(NewAgeBlob blob, ulong begin, ulong end)
    {
        if (!blob.ByName.TryGetValue("game.icons.v1.Icon", out var table) || table.RowLength <= 0) return false;
        ulong start = (ulong)(table.Start - NewAgeBlob.HeaderLength);
        ulong stop = start + (ulong)(table.RowCount * table.RowLength);
        ulong span = end - begin;
        return begin >= start && end <= stop && span % (ulong)table.RowLength == 0 && (begin - start) % (ulong)table.RowLength == 0;
    }

    private static ulong EnsureIconRow(NewAgeBlob blob, byte[] record)
    {
        var table = blob.Require("game.icons.v1.Icon");
        if (record.Length != table.RowLength)
            throw new SaveFormatException("The new item's icon record has the wrong size.");
        // Each item keeps its own icon-table row, even when the icon text matches
        // a row that is already in the table.
        return AppendTableRow(blob, table.Name, record);
    }

    private static ulong AppendTableRow(NewAgeBlob blob, string tableName, byte[] row)
    {
        blob.AddRow(tableName, null, row);
        var table = blob.Require(tableName);
        return (ulong)(table.Start - NewAgeBlob.HeaderLength) + (ulong)((table.RowCount - 1) * table.RowLength);
    }

    private static void RetargetIcon(NewAgeBlob blob, byte[] row, string icon, ulong iconAt)
    {
        if (string.IsNullOrWhiteSpace(icon) || iconAt == 0 || row.Length < 16) return;
        ulong begin = BinaryUtil.U64(row, 0);
        ulong end = BinaryUtil.U64(row, 8);
        if (end < begin + 12 || end - begin > 200) return;
        // Gold piles point at two icon-table rows. The chosen gold icon is
        // already the first of those rows, so the pair stays as the game wrote it.
        if (blob.ByName.TryGetValue("game.icons.v1.Icon", out var iconTable)
            && end - begin != (ulong)iconTable.RowLength
            && IconSpanInTable(blob, begin, end)
            && IconText(blob, begin).Equals(icon, StringComparison.Ordinal))
            return;
        var record = blob.ReadData(begin, (int)(end - begin)).ToArray();
        BinaryUtil.WriteU64(record, 0, iconAt);
        BinaryUtil.WriteU32(record, 8, (uint)icon.Length);
        // The loader reads icon records from game.icons.v1.Icon. Keep the new
        // record in that table and point the item at the table row.
        ulong at = blob.ByName.ContainsKey("game.icons.v1.Icon")
            ? EnsureIconRow(blob, record)
            : blob.Append(record);
        BinaryUtil.WriteU64(row, 0, at);
        BinaryUtil.WriteU64(row, 8, at + (ulong)record.Length);
    }

    private static void RetargetVisualIcon(byte[] row, string icon, ulong iconAt)
    {
        if (string.IsNullOrWhiteSpace(icon) || iconAt == 0 || row.Length < 44) return;
        BinaryUtil.WriteU64(row, 32, iconAt);
        BinaryUtil.WriteU32(row, 40, (uint)icon.Length);
    }

    private static bool TemplateDiffers(NewAgeBlob blob, int entity, string template)
    {
        if (!blob.TryOwnerRow("game.templates.v0.TemplateComponent", entity, out int row)) return true;
        var data = blob.Row("game.templates.v0.TemplateComponent", row);
        if (data.Length < 12 || BinaryUtil.U32(data, 8) != 36) return true;
        string text = System.Text.Encoding.ASCII.GetString(blob.ReadData(BinaryUtil.U64(data, 0), 36)).TrimEnd('\0');
        string wanted = template.Trim();
        return !text.Equals(wanted, StringComparison.OrdinalIgnoreCase);
    }

    private static string IconText(NewAgeBlob blob, ulong begin)
    {
        var record = blob.ReadData(begin, 12);
        uint length = BinaryUtil.U32(record, 8);
        if (length == 0 || length > 120) return "";
        try { return BinaryUtil.ReadCString(blob.ReadData(BinaryUtil.U64(record, 0), (int)length)); }
        catch { return ""; }
    }

    private static string ReadIcon(NewAgeBlob blob, int entity)
    {
        if (!blob.TryOwnerRow("game.icons.v2.Component", entity, out int row)) return "";
        var data = blob.Row("game.icons.v2.Component", row);
        if (data.Length < 16) return "";
        ulong begin = BinaryUtil.U64(data, 0);
        ulong end = BinaryUtil.U64(data, 8);
        if (end < begin + 12 || end - begin > 200) return "";
        var record = blob.ReadData(begin, (int)(end - begin));
        uint length = BinaryUtil.U32(record, 8);
        if (length == 0 || length > 120) return "";
        try
        {
            return BinaryUtil.ReadCString(blob.ReadData(BinaryUtil.U64(record, 0), (int)length));
        }
        catch
        {
            return "";
        }
    }

    private static string CreatorUuid(LsfDocument globals, string entityId) =>
        FactoryShapes(globals).TryGetValue(entityId, out var shape) ? shape.CreatorUuid : "";

    private static int VariableCount(LsfDocument globals, string entityId) =>
        FactoryShapes(globals).TryGetValue(entityId, out var shape) && shape.Paired ? shape.VariableCount : 0;

    private static int CountVariables(LsfNode node)
    {
        int count = node.Name == "VariablesVariant" ? 1 : 0;
        foreach (var child in node.Children)
            count += CountVariables(child);
        return count;
    }

    private static bool IsSpawnedBackpack(CatalogItem item) =>
        ItemKind.IsContainer(item)
        && ItemKind.ContainerFamily(item).Equals("backpack", StringComparison.OrdinalIgnoreCase);

    private static readonly AsyncLocal<DonorLookup?> DonorLookupValue = new();

    private static DonorLookup? _donorLookup
    {
        get => DonorLookupValue.Value;
        set => DonorLookupValue.Value = value;
    }

    private static void BeginDonorLookup(LsfDocument globals, NewAgeBlob blob)
    {
        var lookup = new DonorLookup();
        foreach (var item in ReadFactoryItems(globals))
            lookup.Add(globals, blob, item);
        _donorLookup = lookup;
    }

    private static void RememberDonor(LsfDocument globals, NewAgeBlob blob, string entityId)
    {
        if (_donorLookup == null) return;
        var found = globals.FindFactoryItem(entityId);
        if (found == null) return;
        string stats = (globals.ReadString(found.Value.Item, "Stats") ?? "").TrimEnd('\0');
        var templateAttr = globals.FindAttribute(found.Value.Item, "CurrentTemplate");
        string template = templateAttr is { Value.Length: 16 } ? new LarianGuid(templateAttr.Value).ToText() : "";
        _donorLookup.Add(globals, blob, new FactoryItem(entityId, stats, template));
    }

    private static void EndDonorLookup() => _donorLookup = null;


    /// <summary>
    /// True when copying this donor unchanged would keep an icon the safety
    /// check accepts: its visual record carries the catalog icon, with a sane
    /// length, and its icon record agrees on that length. Some game-made copies
    /// (for example the Helldusk Boots in the Blighted Village save) point their
    /// visual icon at unrelated text. Such a copy is not used as an exact donor;
    /// the item is built the way it is when the save has no copy, which writes
    /// the catalog icon. The donor itself is never changed.
    /// </summary>
    private static bool DonorKeepsCatalogIcon(NewAgeBlob blob, int entity, CatalogItem wanted)
    {
        if (string.IsNullOrWhiteSpace(wanted.Icon)) return true;
        try
        {
            if (!blob.TryOwnerRow("game.visual.v5.GameObjectVisualComponent", entity, out int visualRow)) return false;
            var visual = blob.Row("game.visual.v5.GameObjectVisualComponent", visualRow);
            if (visual.Length < 44) return false;
            uint length = BinaryUtil.U32(visual, 40);
            if (length == 0 || length > 120) return false;
            var bytes = blob.ReadData(BinaryUtil.U64(visual, 32), (int)length);
            string text = System.Text.Encoding.ASCII.GetString(bytes);
            if (text.Length != (int)length || text.Contains('\0')) return false;
            if (!text.Equals(wanted.Icon, StringComparison.Ordinal)) return false;
            if (blob.TryOwnerRow("game.icons.v2.Component", entity, out int iconRow))
            {
                var icon = blob.Row("game.icons.v2.Component", iconRow);
                if (icon.Length >= 16)
                {
                    ulong begin = BinaryUtil.U64(icon, 0);
                    ulong end = BinaryUtil.U64(icon, 8);
                    if (end >= begin + 12 && end - begin <= 200)
                    {
                        var record = blob.ReadData(begin, (int)(end - begin));
                        if (BinaryUtil.U32(record, 8) != length) return false;
                    }
                }
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static Donor? FindDonor(LsfDocument globals, NewAgeBlob blob, CatalogItem wanted)
    {
        if (_donorLookup != null)
            return _donorLookup.FindExact(blob, wanted);

        Donor? sameStats = null;
        Donor? sameTemplate = null;
        bool container = ItemKind.IsContainer(wanted);
        foreach (var item in ReadFactoryItems(globals))
        {
            if (!IsReferenceItem(item.EntityId)) continue;
            if (!blob.EntityIndex.TryGetValue(item.EntityId, out int entity)) continue;
            if (!blob.TryOwnerRow("game.inventory.v0.MemberComponent", entity, out _)) continue;
            if (blob.TryOwnerRow("game.item.v0.IsStoryItemComponent", entity, out _)) continue;
            if (container && !blob.TryOwnerRow("game.inventory.v0.OwnerComponent", entity, out _)) continue;
            bool templateMatch = !string.IsNullOrWhiteSpace(wanted.Template)
                && item.Template.Equals(wanted.Template, StringComparison.OrdinalIgnoreCase);
            bool statsMatch = item.Stats.Equals(wanted.Stats, StringComparison.OrdinalIgnoreCase);
            // Pouches and other containers can share OBJ_GenericLootItem with
            // ordinary loot, so a container is copied only from the same template.
            if (container)
            {
                if (!string.IsNullOrWhiteSpace(wanted.Template))
                {
                    if (!templateMatch) continue;
                }
                else if (!statsMatch) continue;
            }
            else if (!templateMatch && !statsMatch) continue;
            bool donorStacked = blob.TryOwnerRow("game.inventory.v0.NewStackComponent", entity, out _);
            if (!wanted.Stackable && donorStacked) continue;
            if (templateMatch && !DonorKeepsCatalogIcon(blob, entity, wanted)) continue;
            var donor = new Donor(item.EntityId, entity, donorStacked, item.Stats);
            bool wielded = blob.TryOwnerRow("game.inventory.v0.WieldingComponent", entity, out _);
            if (templateMatch && !wielded) return donor;
            if (templateMatch) sameTemplate ??= donor;
            else if (!wielded) sameStats ??= donor;
            else sameStats ??= donor;
        }
        return sameTemplate ?? sameStats;
    }

    /// <summary>
    /// A container that is not already carried is copied from a carried
    /// container of the same family when the save has one. The backpack
    /// library record is not used for pouches, sacks, or key rings.
    /// </summary>
    private static Donor? FindContainerDonor(LsfDocument globals, NewAgeBlob blob, CatalogItem wanted)
    {
        if (_donorLookup != null)
            return _donorLookup.FindContainer(blob, wanted);

        string family = ItemKind.ContainerFamily(wanted);
        Donor? sameStats = null;
        Donor? sameFamily = null;
        Donor? any = null;
        foreach (var item in ReadFactoryItems(globals))
        {
            if (!IsReferenceItem(item.EntityId)) continue;
            if (!blob.EntityIndex.TryGetValue(item.EntityId, out int entity)) continue;
            if (!blob.TryOwnerRow("game.inventory.v0.MemberComponent", entity, out _)) continue;
            if (!blob.TryOwnerRow("game.inventory.v0.OwnerComponent", entity, out _)) continue;
            if (blob.TryOwnerRow("game.item.v0.IsStoryItemComponent", entity, out _)) continue;
            if (!blob.TryOwnerRow("game.templates.v0.TemplateComponent", entity, out int templateRow)) continue;
            var template = blob.Row("game.templates.v0.TemplateComponent", templateRow);
            if (template.Length < 12 || BinaryUtil.U32(template, 8) != 36) continue;
            string icon = ReadIcon(blob, entity);
            var donor = new Donor(item.EntityId, entity, blob.TryOwnerRow("game.inventory.v0.NewStackComponent", entity, out _), item.Stats);
            any ??= donor;
            if (item.Stats.Equals(wanted.Stats, StringComparison.OrdinalIgnoreCase))
                sameStats ??= donor;
            if (ItemKind.ContainerFamily(item.Stats, icon).Equals(family, StringComparison.OrdinalIgnoreCase))
                sameFamily ??= donor;
        }
        if (family.Equals("backpack", StringComparison.OrdinalIgnoreCase))
            return sameStats ?? sameFamily;
        return sameStats ?? sameFamily ?? any;
    }

    private static readonly HashSet<string> PointerComponents = new(StringComparer.Ordinal)
    {
        "game.templates.v0.TemplateComponent",
        "game.visual.v5.GameObjectVisualComponent",
        "game.icons.v2.Component",
        "game.sight.v0.DataComponent",
        "game.display_names.v2.Component",
        "game.v0.OwneeCurrentComponent",
        "game.v2.OwneeHistoryComponent",
        "game.inventory.v0.CanBeInComponent",
        "game.v0.OwneeRequestComponent"
    };

    private static List<(string Table, byte[] Row)> ShapeOwned(NewAgeBlob blob, List<(string Table, byte[] Row)> owned, ItemLibraryRecord library, string displayName)
    {
        var wanted = library.Components.ToHashSet(StringComparer.Ordinal);
        var shaped = new List<(string Table, byte[] Row)>();
        foreach (var row in owned)
        {
            if (row.Table is "game.inventory.v0.MemberComponent"
                or "game.inventory.v0.WieldingComponent"
                or "game.item.v0.IsStoryItemComponent"
                or "game.inventory.v0.NewStackComponent"
                or "game.inventory.v0.StackMemberComponent"
                or "game.inventory.v0.WieldedComponent")
                continue;
            if (!wanted.Contains(row.Table)) continue;
            var copy = row.Row;
            if (library.Flags.TryGetValue(row.Table, out string? hex))
            {
                var flags = Convert.FromHexString(hex);
                if (flags.Length != copy.Length)
                    throw new SaveFormatException($"{displayName} library flags for {row.Table} are the wrong size.");
                copy = flags;
            }
            shaped.Add((row.Table, copy));
        }

        var have = shaped.Select(row => row.Table).ToHashSet(StringComparer.Ordinal);
        foreach (var name in library.Components)
        {
            if (have.Contains(name)) continue;
            if (PointerComponents.Contains(name))
                throw new SaveFormatException($"{displayName} needs {name} from a real item, and the save has no item that can supply it.");
            int rowLength = library.RowLengths.TryGetValue(name, out int known) ? known : 0;
            if (!blob.ByName.ContainsKey(name))
                blob.EnsureOwnedTable(name, rowLength);
            if (!blob.ByName.TryGetValue(name, out var table))
                throw new SaveFormatException($"{displayName} needs {name}, and this save has no such table.");
            byte[] row;
            if (library.Flags.TryGetValue(name, out string? hex))
            {
                row = Convert.FromHexString(hex);
                if (row.Length != table.RowLength)
                    throw new SaveFormatException($"{displayName} library flags for {name} are the wrong size.");
            }
            else if (CopiedPointerComponents.Contains(name) && table.RowCount > 0)
            {
                // A zero pointer is not a valid spell, sense, or key record.
                // Copy a live row, then rewrite the item-specific text below.
                row = blob.Row(name, 0).ToArray();
            }
            else
            {
                row = new byte[table.RowLength];
            }
            shaped.Add((name, row));
        }
        return shaped;
    }

    private static readonly HashSet<string> CopiedPointerComponents = new(StringComparer.Ordinal)
    {
        "game.lock.v0.KeyComponent",
        "game.spell.v0.OnDamageSpellsComponent",
        "game.spell.v0.ScriptedExplosionComponent",
        "game.spell.v3.SpellBookComponent",
        "game.inventory.v0.ShapeshiftEquipmentHistoryComponent",
        "game.capabilities.v0.CanSenseComponent"
    };

    /// <summary>
    /// Writes the verified key text, explosion name, and row bytes for a
    /// template that was spawned by the game. Pointer rows copied from another
    /// owner are replaced so the new item does not share that owner's identity.
    /// </summary>
    private static void ApplyVerifiedRows(NewAgeBlob blob, int entity, CatalogItem item)
    {
        if (ItemShapeData.TryRows(item.Template, out var rows))
        {
            foreach (var pair in rows)
            {
                if (!blob.TryOwnerRow(pair.Key, entity, out int row)) continue;
                var bytes = Convert.FromHexString(pair.Value);
                if (bytes.Length != blob.Require(pair.Key).RowLength) continue;
                ulong at = (ulong)(blob.Require(pair.Key).Start - NewAgeBlob.HeaderLength) + (ulong)(row * bytes.Length);
                blob.WriteData(at, bytes);
            }
        }

        if (ItemShapeData.TryKey(item.Template, out var key) && blob.TryOwnerRow("game.lock.v0.KeyComponent", entity, out int keyRow))
        {
            uint stamp = 0;
            var keys = blob.Require("game.lock.v0.KeyComponent");
            for (int row = 0; row < keys.RowCount; row++)
            {
                if (row == keyRow) continue;
                stamp = blob.ReadU32(keys.Name, row, 12);
                break;
            }
            var written = new byte[16];
            ulong nameAt = ulong.MaxValue;
            if (key.Name.Length > 0)
                nameAt = blob.Append(System.Text.Encoding.ASCII.GetBytes(key.Name));
            BinaryUtil.WriteU64(written, 0, nameAt);
            BinaryUtil.WriteU32(written, 8, (uint)key.Name.Length);
            BinaryUtil.WriteU32(written, 12, stamp);
            ulong keyAt = (ulong)(keys.Start - NewAgeBlob.HeaderLength) + (ulong)(keyRow * keys.RowLength);
            blob.WriteData(keyAt, written);
        }

        ulong explosionAt = 0;
        uint explosionLength = 0;
        if (ItemShapeData.TryBlast(item.Template, out string projectile))
        {
            byte[] name = System.Text.Encoding.ASCII.GetBytes(projectile);
            explosionAt = blob.Append(name);
            explosionLength = (uint)name.Length;
            if (blob.TryOwnerRow("game.spell.v0.ScriptedExplosionComponent", entity, out int blastRow))
            {
                var blast = blob.Require("game.spell.v0.ScriptedExplosionComponent");
                var written = new byte[blast.RowLength];
                BinaryUtil.WriteU64(written, 0, explosionAt);
                BinaryUtil.WriteU32(written, 8, explosionLength);
                if (written.Length >= 16) BinaryUtil.WriteU32(written, 12, uint.MaxValue);
                ulong blastAt = (ulong)(blast.Start - NewAgeBlob.HeaderLength) + (ulong)(blastRow * blast.RowLength);
                blob.WriteData(blastAt, written);
            }
            if (blob.TryOwnerRow("game.spell.v0.OnDamageSpellsComponent", entity, out int damageRow))
            {
                ulong tailAt = blob.Append(ItemShapeData.ExplosionTail);
                var record = new byte[32];
                BinaryUtil.WriteU64(record, 0, explosionAt);
                BinaryUtil.WriteU32(record, 8, explosionLength);
                BinaryUtil.WriteU32(record, 20, 0x1C6);
                BinaryUtil.WriteU64(record, 24, tailAt);
                ulong recordAt = blob.Append(record);
                var damage = blob.Require("game.spell.v0.OnDamageSpellsComponent");
                var span = new byte[damage.RowLength];
                BinaryUtil.WriteU64(span, 0, recordAt);
                BinaryUtil.WriteU64(span, 8, recordAt + 32);
                ulong damageAt = (ulong)(damage.Start - NewAgeBlob.HeaderLength) + (ulong)(damageRow * damage.RowLength);
                blob.WriteData(damageAt, span);
            }
        }

        if (item.Template.Equals(ItemShapeData.SussurFlowerTemplate, StringComparison.OrdinalIgnoreCase))
        {
            if (blob.TryOwnerRow("game.capabilities.v0.CanSenseComponent", entity, out int senseRow))
            {
                if (!blob.TryAwarenessRow(ItemShapeData.SussurAwareness, out ulong senseAt))
                    throw new SaveFormatException("The Sussur Flower needs the save's shared awareness value, which this save doesn't have, so it was not added.");
                var sense = blob.Require("game.capabilities.v0.CanSenseComponent");
                var written = new byte[sense.RowLength];
                BinaryUtil.WriteU64(written, 0, senseAt);
                ulong rowAt = (ulong)(sense.Start - NewAgeBlob.HeaderLength) + (ulong)(senseRow * sense.RowLength);
                blob.WriteData(rowAt, written);
            }
            if (blob.TryOwnerRow("game.inventory.v0.ShapeshiftEquipmentHistoryComponent", entity, out int historyRow))
            {
                ulong historyAt = blob.Append(ItemShapeData.SussurHistory);
                var history = blob.Require("game.inventory.v0.ShapeshiftEquipmentHistoryComponent");
                var written = new byte[history.RowLength];
                BinaryUtil.WriteU64(written, 0, historyAt);
                BinaryUtil.WriteU64(written, 8, historyAt + (ulong)ItemShapeData.SussurHistory.Length);
                ulong rowAt = (ulong)(history.Start - NewAgeBlob.HeaderLength) + (ulong)(historyRow * history.RowLength);
                blob.WriteData(rowAt, written);
            }
        }
    }

    private static Donor? FindScaffold(LsfDocument globals, NewAgeBlob blob, CatalogItem wanted, ItemLibraryRecord library)
    {
        Donor? best = null;
        int bestScore = int.MaxValue;
        foreach (var item in ReadFactoryItems(globals))
        {
            if (!IsReferenceItem(item.EntityId)) continue;
            if (!blob.EntityIndex.TryGetValue(item.EntityId, out int entity)) continue;
            if (blob.TryOwnerRow("game.item.v0.IsStoryItemComponent", entity, out _)) continue;
            // A bag keeps its own inventory. Other kinds must not copy that owner row.
            bool wantsInventory = library.Components.Contains("game.inventory.v0.OwnerComponent");
            bool hasInventory = blob.TryOwnerRow("game.inventory.v0.OwnerComponent", entity, out _);
            if (wantsInventory != hasInventory) continue;
            if (!blob.TryOwnerRow("game.templates.v0.TemplateComponent", entity, out int templateRow)) continue;
            var template = blob.Row("game.templates.v0.TemplateComponent", templateRow);
            if (template.Length < 12 || BinaryUtil.U32(template, 8) != 36) continue;
            if (!blob.TryOwnerRow("game.visual.v5.GameObjectVisualComponent", entity, out int visualRow)) continue;
            var visual = blob.Row("game.visual.v5.GameObjectVisualComponent", visualRow);
            if (visual.Length < 12 || BinaryUtil.U32(visual, 8) != 36) continue;
            if (!HasPointerComponents(blob, entity, library)) continue;
            if (!HasFactoryChildren(globals, item.EntityId, library.FactoryChildren)) continue;
            int variables = VariableCount(globals, item.EntityId);
            bool capturedVariables = ItemShapeData.TryVariables(wanted.Template, out _);
            bool verified = library.Kind.StartsWith("verified-", StringComparison.OrdinalIgnoreCase);
            if (library.VariableCount > 0 && variables != library.VariableCount && !capturedVariables) continue;

            string icon = ReadIcon(blob, entity);
            string kind = hasInventory ? "container" : ItemKind.Of(item.Stats, "", "", icon);
            bool sameStats = item.Stats.Equals(wanted.Stats, StringComparison.OrdinalIgnoreCase);
            bool sameKind = kind.Equals(ItemKind.Of(wanted), StringComparison.OrdinalIgnoreCase);
            // A potion reshaped from a different kind kept that item's projectile.
            // Prefer the same stats, then the same kind, and refuse a different
            // kind when the library record keeps script variables.
            // A verified spawn replaces those variables after the copy.
            if (library.VariableCount > 0 && !sameStats && !sameKind && !verified) continue;

            bool wielded = blob.TryOwnerRow("game.inventory.v0.WieldingComponent", entity, out _);
            bool stacked = blob.TryOwnerRow("game.inventory.v0.NewStackComponent", entity, out _);
            bool carried = blob.TryOwnerRow("game.inventory.v0.MemberComponent", entity, out _);
            int score = 0;
            if (!sameStats) score += 40;
            if (!sameKind) score += 20;
            if (!carried) score += 40;
            if (wielded) score += 4;
            if (stacked != wanted.Stackable) score += 6;
            if (variables > 0) score += 3;
            if (score < bestScore)
            {
                bestScore = score;
                best = new Donor(item.EntityId, entity, stacked, item.Stats);
            }
        }
        return best;
    }

    private static bool HasPointerComponents(NewAgeBlob blob, int entity, ItemLibraryRecord library)
    {
        foreach (var name in library.Components)
        {
            if (!PointerComponents.Contains(name)) continue;
            if (!blob.TryOwnerRow(name, entity, out _)) return false;
        }
        return true;
    }

    private static bool HasFactoryChildren(LsfDocument globals, string entityId, IReadOnlyList<string> children)
    {
        if (!FactoryShapes(globals).TryGetValue(entityId, out var shape) || !shape.Paired) return false;
        return children.All(shape.Children.Contains);
    }

    private static readonly object ShapeGate = new();
    private static LsfDocument? _shapeDocument;
    private static int _shapeStamp;
    private static Dictionary<string, FactoryShape>? _shapes;

    private static Dictionary<string, FactoryShape> FactoryShapes(LsfDocument globals)
    {
        int stamp = globals.FactoryRevision;
        lock (ShapeGate)
        {
            if (_shapes != null && ReferenceEquals(_shapeDocument, globals) && _shapeStamp == stamp)
                return _shapes;
        }

        var built = BuildFactoryShapes(globals);
        lock (ShapeGate)
        {
            _shapeDocument = globals;
            _shapeStamp = stamp;
            _shapes = built;
        }
        return built;
    }

    private static Dictionary<string, FactoryShape> BuildFactoryShapes(LsfDocument globals)
    {
        var result = new Dictionary<string, FactoryShape>(StringComparer.OrdinalIgnoreCase);
        var factory = globals.Nodes.FirstOrDefault(n => n.Name == "ItemFactory");
        var creators = factory?.Children.FirstOrDefault(c => c.Name == "Creators");
        var items = factory?.Children.FirstOrDefault(c => c.Name == "Items");
        if (creators == null) return result;
        var creatorList = creators.Children.Where(c => c.Name == "Creator").ToList();
        var itemList = items?.Children.Where(c => c.Name == "Item").ToList() ?? [];
        int paired = items == null ? 0 : Math.Min(creatorList.Count, itemList.Count);
        for (int i = 0; i < creatorList.Count; i++)
        {
            var entity = globals.FindAttribute(creatorList[i], "Entity");
            if (entity is not { Value.Length: 16 }) continue;
            string id = new LarianGuid(entity.Value).ToText();
            var uuid = globals.FindAttribute(creatorList[i], "UUID");
            string creatorUuid = uuid is { Value.Length: 16 } ? new LarianGuid(uuid.Value).ToText() : "";
            var children = new HashSet<string>(StringComparer.Ordinal);
            int variables = 0;
            bool isPaired = i < paired;
            if (isPaired)
            {
                foreach (var child in itemList[i].Children)
                    children.Add(child.Name);
                variables = CountVariables(itemList[i]);
            }
            result[id] = new FactoryShape(creatorUuid, children, variables, isPaired);
        }
        return result;
    }

    private sealed record FactoryShape(string CreatorUuid, HashSet<string> Children, int VariableCount, bool Paired);

    private static Donor? FindKindDonor(LsfDocument globals, NewAgeBlob blob, CatalogItem wanted)
    {
        string kind = ItemKind.Of(wanted);
        string family = ItemKind.WeaponFamily(wanted.Stats, wanted.Icon);
        Donor? best = null;
        int bestScore = int.MaxValue;
        // Camp potions such as Partial Rest can classify as potions, but their
        // factory has no script variables. A healing potion copied from one
        // keeps that empty factory after the stats name is changed.
        bool potionKindHasVariables = kind == "potion" && (_donorLookup?.PotionKindHasVariables
            ?? ReadFactoryItems(globals).Any(item =>
            {
                if (!IsReferenceItem(item.EntityId)) return false;
                if (!blob.EntityIndex.TryGetValue(item.EntityId, out int entity)) return false;
                string icon = ReadIcon(blob, entity);
                return ItemKind.Of(item.Stats, "", "", icon).Equals("potion", StringComparison.OrdinalIgnoreCase)
                    && VariableCount(globals, item.EntityId) > 0;
            }));
        IEnumerable<FactoryItem> candidates = _donorLookup != null
            ? _donorLookup.KindCandidates(kind)
            : ReadFactoryItems(globals);
        foreach (var item in candidates)
        {
            if (!IsReferenceItem(item.EntityId)) continue;
            if (!blob.EntityIndex.TryGetValue(item.EntityId, out int entity)) continue;
            if (blob.TryOwnerRow("game.item.v0.IsStoryItemComponent", entity, out _)) continue;
            if (blob.TryOwnerRow("game.inventory.v0.OwnerComponent", entity, out _)) continue;
            if (!blob.TryOwnerRow("game.templates.v0.TemplateComponent", entity, out int templateRow)) continue;
            var template = blob.Row("game.templates.v0.TemplateComponent", templateRow);
            if (template.Length < 12 || BinaryUtil.U32(template, 8) != 36) continue;
            if (!blob.TryOwnerRow("game.visual.v5.GameObjectVisualComponent", entity, out int visualRow)) continue;
            var visual = blob.Row("game.visual.v5.GameObjectVisualComponent", visualRow);
            if (visual.Length < 12 || BinaryUtil.U32(visual, 8) != 36) continue;

            string icon = ReadIcon(blob, entity);
            string donorKind = ItemKind.Of(item.Stats, "", "", icon);
            if (!donorKind.Equals(kind, StringComparison.OrdinalIgnoreCase)) continue;
            if (ItemKind.IsGold(item.Stats, icon) && !ItemKind.IsGold(wanted)) continue;
            if (ItemKind.IsTool(wanted) && !ItemKind.IsTool(item.Stats, icon)) continue;

            bool wielded = blob.TryOwnerRow("game.inventory.v0.WieldingComponent", entity, out _);
            bool stacked = blob.TryOwnerRow("game.inventory.v0.NewStackComponent", entity, out _);
            bool carried = blob.TryOwnerRow("game.inventory.v0.MemberComponent", entity, out _);
            int score = 0;
            if (!carried) score += 40;
            if (wielded) score += 4;
            if (stacked != wanted.Stackable) score += 6;
            if (!wanted.Stackable && stacked) continue;
            if (item.Stats.Equals(wanted.Stats, StringComparison.OrdinalIgnoreCase)) score -= 30;
            if (potionKindHasVariables && VariableCount(globals, item.EntityId) == 0) continue;
            if (kind == "potion" && VariableCount(globals, item.EntityId) == 0) score += 10;
            if (CreatorUuid(globals, item.EntityId).Length == 0) score += 1;
            if (kind == "tool" && item.Stats.StartsWith("OBJ_Kit_", StringComparison.OrdinalIgnoreCase) == wanted.Stats.StartsWith("OBJ_Kit_", StringComparison.OrdinalIgnoreCase))
                score -= 2;
            if (kind.StartsWith("weapon-", StringComparison.Ordinal))
            {
                if (family.Length > 0 && !ItemKind.WeaponFamily(item.Stats, icon).Equals(family, StringComparison.OrdinalIgnoreCase))
                    continue;
                string wantedRole = ItemKind.WeaponRole(wanted.Stats, wanted.Slot, wanted.Icon);
                string donorRole = ItemKind.WeaponRole(item.Stats, "", icon);
                if (wantedRole.Length > 0 && donorRole.Length > 0 && !wantedRole.Equals(donorRole, StringComparison.OrdinalIgnoreCase))
                {
                    if (wantedRole == "ranged" && donorRole == "thrown") score += 2;
                    else if (wantedRole == "melee" && donorRole == "thrown") score += 1;
                    else score += 6;
                }
                if (HasLootPropertyComponents(blob, entity)) score += 5;
            }
            if (score < bestScore)
            {
                bestScore = score;
                best = new Donor(item.EntityId, entity, stacked, item.Stats);
            }
        }
        return best;
    }

    private static bool HasLootPropertyComponents(NewAgeBlob blob, int entity) =>
        blob.TryOwnerRow("game.inventory.v0.InventoryPropertyIsDroppedOnDeathComponent", entity, out _)
        || blob.TryOwnerRow("game.inventory.v0.InventoryPropertyIsTradableComponent", entity, out _)
        || blob.TryOwnerRow("game.pickpocket.v0.InventoryPropertyCanBePickpocketedComponent", entity, out _);

    private static int MainInventory(NewAgeBlob blob, int character)
    {
        if (!blob.TryOwnerRow("game.inventory.v0.OwnerComponent", character, out int row))
            throw new SaveFormatException("That character has no pack to put an item in.");
        var data = blob.Row("game.inventory.v0.OwnerComponent", row);
        ulong main = BinaryUtil.U64(data, 16);
        var guid = new LarianGuid(blob.ReadData(main, 16).ToArray());
        if (!blob.EntityIndex.TryGetValue(guid.ToText(), out int inventory))
            throw new SaveFormatException("That character's pack could not be found.");
        return inventory;
    }

    private static (int Slot, uint Position, byte[] Tail) NextSlot(NewAgeBlob blob, int inventory)
    {
        if (!blob.TryOwnerRow("game.inventory.v1.ContainerComponent", inventory, out int row))
            throw new SaveFormatException("That character's pack has no item list.");
        var container = blob.Row("game.inventory.v1.ContainerComponent", row);
        ulong keysBegin = BinaryUtil.U64(container, 0);
        ulong keysEnd = BinaryUtil.U64(container, 8);
        ulong valuesBegin = BinaryUtil.U64(container, 16);
        ulong valuesEnd = BinaryUtil.U64(container, 24);
        int slot = 0;
        uint position = 0;
        byte[] tail = new byte[4];
        var used = new HashSet<int>();
        if (keysBegin != None && keysEnd > keysBegin)
        {
            int count = (int)((keysEnd - keysBegin) / 2);
            var keys = blob.ReadData(keysBegin, count * 2);
            for (int i = 0; i < count; i++)
                used.Add(BinaryUtil.U16(keys, i * 2));
            while (used.Contains(slot)) slot++;
        }
        if (valuesBegin != None && valuesEnd > valuesBegin)
        {
            int count = (int)((valuesEnd - valuesBegin) / 8);
            var values = blob.ReadData(valuesBegin, count * 8);
            for (int i = 0; i < count; i++)
            {
                var record = blob.ReadData(BinaryUtil.U64(values, i * 8), 16);
                position = Math.Max(position, BinaryUtil.U32(record, 8) + 1);
                record.Slice(12, 4).CopyTo(tail);
            }
        }
        return (slot, position, tail);
    }

    private static void AppendToInventory(NewAgeBlob blob, int inventory, int slot, ulong slotAt)
    {
        int row = blob.OwnerRow("game.inventory.v1.ContainerComponent", inventory);
        var container = blob.Row("game.inventory.v1.ContainerComponent", row).ToArray();
        ulong keysBegin = BinaryUtil.U64(container, 0);
        ulong keysEnd = BinaryUtil.U64(container, 8);
        ulong valuesBegin = BinaryUtil.U64(container, 16);
        ulong valuesEnd = BinaryUtil.U64(container, 24);
        var slotKey = new byte[2];
        BinaryUtil.WriteU16(slotKey, 0, (ushort)slot);
        var slotValue = new byte[8];
        BinaryUtil.WriteU64(slotValue, 0, slotAt);
        var (keysAt, keysEndAt) = blob.GrowSideArray(keysBegin, keysEnd, slotKey);
        var (valuesAt, valuesEndAt) = blob.GrowSideArray(valuesBegin, valuesEnd, slotValue);

        // The container row may have moved if an earlier addition copied its table.
        row = blob.OwnerRow("game.inventory.v1.ContainerComponent", inventory);
        var containerTable = blob.Require("game.inventory.v1.ContainerComponent");
        ulong rowAt = (ulong)(containerTable.Start - NewAgeBlob.HeaderLength + row * containerTable.RowLength);
        blob.WriteData(rowAt, BitConverter.GetBytes(keysAt));
        blob.WriteData(rowAt + 8, BitConverter.GetBytes(keysEndAt));
        blob.WriteData(rowAt + 16, BitConverter.GetBytes(valuesAt));
        blob.WriteData(rowAt + 24, BitConverter.GetBytes(valuesEndAt));
    }

    internal static void UpdateContainerData(NewAgeBlob blob, int inventory)
    {
        if (!blob.TryOwnerRow("game.inventory.v1.ContainerDataComponent", inventory, out int dataRow)) return;
        var data = blob.Row("game.inventory.v1.ContainerDataComponent", dataRow);
        if (data.Length < 8) return;
        if (!blob.TryOwnerRow("game.inventory.v1.ContainerComponent", inventory, out int containerRow)) return;
        var container = blob.Row("game.inventory.v1.ContainerComponent", containerRow);
        ulong keysBegin = BinaryUtil.U64(container, 0);
        ulong keysEnd = BinaryUtil.U64(container, 8);
        ulong valuesBegin = BinaryUtil.U64(container, 16);
        ulong valuesEnd = BinaryUtil.U64(container, 24);
        var used = new HashSet<int>();
        if (keysBegin != None && keysEnd > keysBegin)
        {
            int count = (int)((keysEnd - keysBegin) / 2);
            var keys = blob.ReadData(keysBegin, count * 2);
            for (int i = 0; i < count; i++)
                used.Add(BinaryUtil.U16(keys, i * 2));
        }
        int unused = 0;
        while (used.Contains(unused)) unused++;
        uint next = 0;
        if (valuesBegin != None && valuesEnd > valuesBegin)
        {
            int count = (int)((valuesEnd - valuesBegin) / 8);
            var values = blob.ReadData(valuesBegin, count * 8);
            for (int i = 0; i < count; i++)
            {
                var record = blob.ReadData(BinaryUtil.U64(values, i * 8), 16);
                next = Math.Max(next, BinaryUtil.U32(record, 8) + 1);
            }
        }
        BinaryUtil.WriteU16(data, 0, (ushort)unused);
        BinaryUtil.WriteU32(data, 4, next);
        blob.MarkChanged();
    }

    private static void AddToOwnerLists(NewAgeBlob blob, int character, ulong copyRef)
    {
        foreach (var name in new[]
        {
            "game.v0.IsCurrentOwnerComponent",
            "game.v0.IsLatestOwnerComponent",
            "game.v0.IsOriginalOwnerComponent"
        })
        {
            if (!blob.TryOwnerRow(name, character, out int row)) continue;
            var fields = blob.Row(name, row);
            ulong begin = BinaryUtil.U64(fields, 0);
            ulong end = BinaryUtil.U64(fields, 8);
            var extra = new byte[8];
            BinaryUtil.WriteU64(extra, 0, copyRef);
            var (at, grownEnd) = blob.GrowSideArray(begin, end, extra);
            row = blob.OwnerRow(name, character);
            ulong rowAt = (ulong)(blob.Require(name).Start - NewAgeBlob.HeaderLength + row * blob.Require(name).RowLength);
            blob.WriteData(rowAt, BitConverter.GetBytes(at));
            blob.WriteData(rowAt + 8, BitConverter.GetBytes(grownEnd));
        }
    }

    private static void AddStack(NewAgeBlob blob, int entity, ulong copyRef, int amount)
    {
        ulong itemList = blob.Append(BitConverter.GetBytes(copyRef));
        var entry = new byte[8];
        ExistingStackPrefix(blob).CopyTo(entry, 0);
        BinaryUtil.WriteU32(entry, 4, (uint)amount);
        ulong entryAt = AddRecord(blob, "game.inventory.v0.StackEntry", entry);
        var stack = new byte[32];
        BinaryUtil.WriteU64(stack, 0, itemList);
        BinaryUtil.WriteU64(stack, 8, itemList + 8);
        BinaryUtil.WriteU64(stack, 16, entryAt);
        BinaryUtil.WriteU64(stack, 24, entryAt + 8);
        ulong stackAt = AddRecord(blob, "game.inventory.v0.Stack", stack);
        var stackComp = new byte[8];
        BinaryUtil.WriteU64(stackComp, 0, stackAt);
        blob.AddRow("game.inventory.v0.NewStackComponent", entity, stackComp);
        var member = new byte[8];
        BinaryUtil.WriteU64(member, 0, copyRef);
        blob.AddRow("game.inventory.v0.StackMemberComponent", entity, member);
    }

    private static byte[] ExistingStackPrefix(NewAgeBlob blob)
    {
        var prefix = new byte[4];
        if (!blob.ByName.TryGetValue("game.inventory.v0.StackEntry", out var table) || table.RowCount == 0)
            return prefix;
        var counts = new Dictionary<uint, int>();
        for (int row = 0; row < table.RowCount; row++)
        {
            uint value = BinaryUtil.U32(blob.Row("game.inventory.v0.StackEntry", row), 0);
            if (value == 0) continue;
            counts[value] = counts.GetValueOrDefault(value) + 1;
        }
        if (counts.Count == 0) return prefix;
        uint best = counts.OrderByDescending(pair => pair.Value).First().Key;
        BinaryUtil.WriteU32(prefix, 0, best);
        return prefix;
    }

    /// <summary>
    /// Gives a new bag its own inventory entity, matching a game-made backpack:
    /// a live inventory, an empty slot list, and an owner pointer back to the bag.
    /// </summary>
    private static void CloneContainerInventories(NewAgeBlob blob, int newIndex, LarianGuid newId, string donorItemId)
    {
        if (!blob.TryOwnerRow("game.inventory.v0.OwnerComponent", newIndex, out int ownerRow))
            return;

        var owner = blob.Row("game.inventory.v0.OwnerComponent", ownerRow);
        ulong begin = BinaryUtil.U64(owner, 0);
        ulong end = BinaryUtil.U64(owner, 8);
        ulong primary = BinaryUtil.U64(owner, 16);
        if (begin == None || end <= begin || (end - begin) % 8 != 0)
            throw new SaveFormatException("A copied bag has no inventory list to clone.");

        int count = (int)((end - begin) / 8);
        // Read every inventory reference before the first clone. Adding an
        // inventory moves side data, so a later read of the old list would
        // follow a stale offset.
        var oldRefs = new ulong[count];
        for (int i = 0; i < count; i++)
            oldRefs[i] = BinaryUtil.U64(blob.ReadData(begin + (ulong)(i * 8), 8), 0);

        var cloned = new ulong[count];
        ulong clonedPrimary = 0;
        for (int i = 0; i < count; i++)
        {
            cloned[i] = CloneOneInventory(blob, oldRefs[i], newId, donorItemId);
            if (oldRefs[i] == primary) clonedPrimary = cloned[i];
        }
        if (clonedPrimary == 0)
            clonedPrimary = cloned[0];

        var list = new byte[count * 8];
        for (int i = 0; i < count; i++)
            BinaryUtil.WriteU64(list, i * 8, cloned[i]);
        ulong listAt = blob.Append(list);

        ownerRow = blob.OwnerRow("game.inventory.v0.OwnerComponent", newIndex);
        var ownerTable = blob.Require("game.inventory.v0.OwnerComponent");
        ulong rowAt = (ulong)(ownerTable.Start - NewAgeBlob.HeaderLength + ownerRow * ownerTable.RowLength);
        var bounds = new byte[24];
        BinaryUtil.WriteU64(bounds, 0, listAt);
        BinaryUtil.WriteU64(bounds, 8, listAt + (ulong)list.Length);
        BinaryUtil.WriteU64(bounds, 16, clonedPrimary);
        blob.WriteData(rowAt, bounds);
        blob.MarkChanged();
    }

    private static ulong CloneOneInventory(NewAgeBlob blob, ulong oldRef, LarianGuid newOwner, string donorItemId)
    {
        string oldInvId = GuidAt(blob, oldRef);
        if (!blob.EntityIndex.TryGetValue(oldInvId, out int oldInv))
            throw new SaveFormatException("A copied bag's inventory is not in the save.");
        if (!blob.ByName.TryGetValue("game.inventory.v3.Type", out var types) || types.Owners != null)
            throw new SaveFormatException("This save has no inventory type table.");
        if (!blob.ByName.TryGetValue("game.inventory.v1.IsOwnedComponent", out var ownedTable) || ownedTable.Owners == null)
            throw new SaveFormatException("This save has no inventory owner table.");
        if (types.RowCount != ownedTable.RowCount)
            throw new SaveFormatException("The inventory type table does not match the inventory owner table.");

        int typeIndex = blob.OwnerRow("game.inventory.v1.IsOwnedComponent", oldInv);
        byte[] typeRow = blob.Row("game.inventory.v3.Type", typeIndex).ToArray();

        var invId = NewGuid();
        int invIndex = (int)blob.AddEntity(invId);
        ulong invRef = blob.EnsureReference(invId);
        ulong ownerRef = blob.EnsureReference(newOwner);

        // AddEntity rewrites identifier pointers, so copy the donor inventory after it.
        if (!blob.EntityIndex.TryGetValue(oldInvId, out oldInv))
            throw new SaveFormatException("A copied bag's inventory is not in the save.");

        foreach (var table in blob.Tables)
        {
            if (table.Owners == null) continue;
            if (!blob.TryOwnerRow(table.Name, oldInv, out int rowIndex)) continue;
            var row = blob.Row(table.Name, rowIndex).ToArray();
            if (table.Name == "game.inventory.v1.IsOwnedComponent" && row.Length >= 8)
                BinaryUtil.WriteU64(row, 0, ownerRef);
            if (table.Name == "game.v0.SaveWithComponent" && row.Length >= 8)
            {
                ulong savePtr = BinaryUtil.U64(row, 0);
                if (GuidAt(blob, savePtr).Equals(donorItemId, StringComparison.OrdinalIgnoreCase))
                    BinaryUtil.WriteU64(row, 0, ownerRef);
            }
            if (table.Name == "game.inventory.v4.DataComponent" && row.Length >= 8)
            {
                ulong dataPtr = BinaryUtil.U64(row, 0);
                if (dataPtr != None)
                {
                    // Each inventory keeps its own 8-byte data record. The
                    // records sit next to each other, so the copy has to take
                    // exactly those 8 bytes and give the new inventory its own.
                    if (dataPtr + 8 > blob.DataSize)
                        throw new SaveFormatException("A copied bag's inventory data could not be read.");
                    var bytes = blob.ReadData(dataPtr, 8).ToArray();
                    BinaryUtil.WriteU64(row, 0, blob.Append(bytes));
                }
            }
            if (table.Name == "game.inventory.v1.ContainerComponent" && row.Length >= 32)
            {
                for (int off = 0; off < 32; off += 8)
                    BinaryUtil.WriteU64(row, off, None);
            }
            blob.AddRow(table.Name, invIndex, row);
        }

        blob.AddRow("game.inventory.v3.Type", null, typeRow);
        UpdateContainerData(blob, invIndex);
        return invRef;
    }

    private static string GuidAt(NewAgeBlob blob, ulong pointer)
    {
        var ids = blob.Require("core.v0.EntityId");
        ulong start = (ulong)(ids.Start - NewAgeBlob.HeaderLength);
        ulong end = start + (ulong)ids.RowCount * 16;
        if (pointer < start || pointer + 16 > end || (pointer - start) % 16 != 0)
            throw new SaveFormatException("An inventory reference does not point into the save's identifier table.");
        return new LarianGuid(blob.ReadData(pointer, 16).ToArray()).ToText();
    }

    private static ulong AddRecord(NewAgeBlob blob, string tableName, byte[] record)
    {
        blob.AddRow(tableName, null, record);
        var table = blob.Require(tableName);
        return (ulong)(table.Start - NewAgeBlob.HeaderLength + (table.RowCount - 1) * table.RowLength);
    }

    private static readonly object FactoryGate = new();
    private static LsfDocument? _factoryDocument;
    private static int _factoryStamp;
    private static List<FactoryItem>? _factoryItems;

    public static List<FactoryItem> ReadFactoryItems(LsfDocument globals)
    {
        int stamp = globals.FactoryRevision;
        lock (FactoryGate)
        {
            if (_factoryItems != null && ReferenceEquals(_factoryDocument, globals) && _factoryStamp == stamp)
                return _factoryItems;
        }

        var result = ReadFactoryItemsUncached(globals);
        lock (FactoryGate)
        {
            _factoryDocument = globals;
            _factoryStamp = stamp;
            _factoryItems = result;
        }
        return result;
    }

    private static List<FactoryItem> ReadFactoryItemsUncached(LsfDocument globals)
    {
        var result = new List<FactoryItem>();
        var creatorList = globals.FactoryCreatorNodes();
        var itemList = globals.FactoryItemNodes();
        if (creatorList.Count == 0 || itemList.Count == 0) return result;
        int count = Math.Min(creatorList.Count, itemList.Count);
        for (int i = 0; i < count; i++)
        {
            var entityAttr = globals.FindAttribute(creatorList[i], "Entity");
            if (entityAttr == null || entityAttr.Value.Length != 16) continue;
            string stats = (globals.ReadString(itemList[i], "Stats") ?? "").TrimEnd('\0');
            var templateAttr = globals.FindAttribute(itemList[i], "CurrentTemplate");
            string template = templateAttr is { Value.Length: 16 } ? new LarianGuid(templateAttr.Value).ToText() : "";
            result.Add(new FactoryItem(new LarianGuid(entityAttr.Value).ToText(), stats, template));
        }
        return result;
    }

    private static LarianGuid NewGuid()
    {
        var bytes = GuidSource.Next().ToByteArray();
        // Guid.ToByteArray is already little-endian in the first three groups, which is
        // the layout Larian stores. Keep those bytes as the save identifier.
        return new LarianGuid(bytes);
    }

    private sealed record Donor(string EntityId, int EntityIndex, bool Stacked, string Stats);
    public sealed record FactoryItem(string EntityId, string Stats, string Template);

    /// <summary>
    /// Carried donors and kind donors, built once for a batch and extended as
    /// each new item is written. Lookups follow the same factory order as a scan.
    /// </summary>
    private sealed class DonorLookup
    {
        private readonly HashSet<string> _seen = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<DonorEntry> _carried = new();
        private readonly Dictionary<string, List<DonorEntry>> _carriedByTemplate = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, List<DonorEntry>> _carriedByStats = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<DonorEntry> _containers = new();
        private readonly Dictionary<string, List<FactoryItem>> _byKind = new(StringComparer.OrdinalIgnoreCase);
        public bool PotionKindHasVariables { get; private set; }

        public void Add(LsfDocument globals, NewAgeBlob blob, FactoryItem item)
        {
            if (!_seen.Add(item.EntityId)) return;
            if (!blob.EntityIndex.TryGetValue(item.EntityId, out int entity)) return;
            if (blob.TryOwnerRow("game.item.v0.IsStoryItemComponent", entity, out _)) return;

            bool owns = blob.TryOwnerRow("game.inventory.v0.OwnerComponent", entity, out _);
            bool carried = blob.TryOwnerRow("game.inventory.v0.MemberComponent", entity, out _);
            bool stacked = blob.TryOwnerRow("game.inventory.v0.NewStackComponent", entity, out _);
            bool wielded = blob.TryOwnerRow("game.inventory.v0.WieldingComponent", entity, out _);
            string icon = ReadIcon(blob, entity);
            var entry = new DonorEntry(item, entity, stacked, wielded, owns, icon);

            if (carried)
            {
                _carried.Add(entry);
                AddTo(_carriedByStats, item.Stats, entry);
                if (!string.IsNullOrWhiteSpace(item.Template))
                    AddTo(_carriedByTemplate, item.Template, entry);
                if (owns && HasTemplateRecord(blob, entity))
                    _containers.Add(entry);
            }

            if (!owns && HasTemplateRecord(blob, entity) && HasVisualRecord(blob, entity))
            {
                string kind = ItemKind.Of(item.Stats, "", "", icon);
                AddTo(_byKind, kind, item);
                if (kind.Equals("potion", StringComparison.OrdinalIgnoreCase) && VariableCount(globals, item.EntityId) > 0)
                    PotionKindHasVariables = true;
            }
        }

        public Donor? FindExact(NewAgeBlob blob, CatalogItem wanted)
        {
            bool container = ItemKind.IsContainer(wanted);
            Donor? sameTemplate = null;
            if (!string.IsNullOrWhiteSpace(wanted.Template)
                && _carriedByTemplate.TryGetValue(wanted.Template, out var byTemplate))
            {
                foreach (var entry in byTemplate)
                {
                    if (container && !entry.OwnsInventory) continue;
                    if (!blob.EntityIndex.TryGetValue(entry.Item.EntityId, out int entity)) continue;
                    if (!wanted.Stackable && entry.Stacked) continue;
                    if (!DonorKeepsCatalogIcon(blob, entity, wanted)) continue;
                    var donor = new Donor(entry.Item.EntityId, entity, entry.Stacked, entry.Item.Stats);
                    if (!entry.Wielded) return donor;
                    sameTemplate ??= donor;
                }
                if (sameTemplate != null || container) return sameTemplate;
            }
            else if (container && !string.IsNullOrWhiteSpace(wanted.Template))
            {
                return null;
            }

            if (container && !string.IsNullOrWhiteSpace(wanted.Template)) return null;
            if (!_carriedByStats.TryGetValue(wanted.Stats, out var byStats)) return sameTemplate;
            foreach (var entry in byStats)
            {
                if (container && !entry.OwnsInventory) continue;
                if (!string.IsNullOrWhiteSpace(wanted.Template)
                    && entry.Item.Template.Equals(wanted.Template, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!wanted.Stackable && entry.Stacked) continue;
                if (!blob.EntityIndex.TryGetValue(entry.Item.EntityId, out int entity)) continue;
                return new Donor(entry.Item.EntityId, entity, entry.Stacked, entry.Item.Stats);
            }
            return sameTemplate;
        }

        public Donor? FindContainer(NewAgeBlob blob, CatalogItem wanted)
        {
            string family = ItemKind.ContainerFamily(wanted);
            Donor? sameStats = null;
            Donor? sameFamily = null;
            Donor? any = null;
            foreach (var entry in _containers)
            {
                if (!blob.EntityIndex.TryGetValue(entry.Item.EntityId, out int entity)) continue;
                var donor = new Donor(entry.Item.EntityId, entity, entry.Stacked, entry.Item.Stats);
                any ??= donor;
                if (entry.Item.Stats.Equals(wanted.Stats, StringComparison.OrdinalIgnoreCase))
                    sameStats ??= donor;
                if (ItemKind.ContainerFamily(entry.Item.Stats, entry.Icon).Equals(family, StringComparison.OrdinalIgnoreCase))
                    sameFamily ??= donor;
            }
            if (family.Equals("backpack", StringComparison.OrdinalIgnoreCase))
                return sameStats ?? sameFamily;
            return sameStats ?? sameFamily ?? any;
        }

        public IEnumerable<FactoryItem> KindCandidates(string kind) =>
            _byKind.TryGetValue(kind, out var list) ? list : Array.Empty<FactoryItem>();

        private static void AddTo<T>(Dictionary<string, List<T>> map, string key, T value)
        {
            if (string.IsNullOrWhiteSpace(key)) return;
            if (!map.TryGetValue(key, out var list))
            {
                list = new List<T>();
                map[key] = list;
            }
            list.Add(value);
        }

        private static bool HasTemplateRecord(NewAgeBlob blob, int entity)
        {
            if (!blob.TryOwnerRow("game.templates.v0.TemplateComponent", entity, out int row)) return false;
            var template = blob.Row("game.templates.v0.TemplateComponent", row);
            return template.Length >= 12 && BinaryUtil.U32(template, 8) == 36;
        }

        private static bool HasVisualRecord(NewAgeBlob blob, int entity)
        {
            if (!blob.TryOwnerRow("game.visual.v5.GameObjectVisualComponent", entity, out int row)) return false;
            var visual = blob.Row("game.visual.v5.GameObjectVisualComponent", row);
            return visual.Length >= 12 && BinaryUtil.U32(visual, 8) == 36;
        }

        private sealed record DonorEntry(FactoryItem Item, int Entity, bool Stacked, bool Wielded, bool OwnsInventory, string Icon);
    }
}
