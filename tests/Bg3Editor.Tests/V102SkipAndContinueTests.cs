using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

/// <summary>
/// v1.0.2: refused items are skipped and the rest of the save is kept,
/// the popup data lists them, items once refused only because of batch order
/// are added, and large batches stay correct.
/// </summary>
public class V102SkipAndContinueTests
{
    private const string Longsword = "1865323f-b428-4791-a0a9-578841e57463";
    private const string Extract = "69e2d2d1-3617-4f8b-8c40-3eb0ad71f521";
    private const string UbiquityKey = "c8d7d9c8-2542-4f5a-b77f-c9e3b43356aa";
    private const string Bibberbang = "8788b8fd-01a3-4852-ba76-3ff651f8983f";
    private const string WandOfFireballs = "0be6c453-8150-49df-b5ea-ba1eaea16fb7";
    private const string Broom = "7e695757-a137-4bbc-9a1d-8dcf1db63fee";
    private const string BarberKit = "68621363-4d85-4c74-a7c5-cefe7ae36d15";
    private const string AbbotCrest = "bf385fcc-8a09-4c98-b899-c9dafb1d830d";
    private const string CoinsHead = "d7ba60e5-fe90-4503-9919-0f831c306c53";
    private const string AqueousGrenade = "543aefc2-654c-483f-b723-1bf8a1bd6d1e";

    private static CatalogItem Built(string template) =>
        BuiltInItemCatalog.All.Single(item => item.Template.Equals(template, StringComparison.OrdinalIgnoreCase));

    private static (LsfDocument Globals, NewAgeBlob Blob, string Hero, SaveIntegrity.Snapshot Before) Open()
    {
        var lsv = SampleSaves.FindNautiloidSave();
        Assert.False(string.IsNullOrWhiteSpace(lsv));
        var package = LspkPackage.Read(lsv!);
        var globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
        var blob = NewAgeBlob.FromGlobals(globals);
        string hero = new SaveService().Load(lsv!).Characters.First(c => c.InParty).EntityId;
        return (globals, blob, hero, SaveIntegrity.Capture(blob));
    }

    private static void AssertWholeSave(LsfDocument globals, NewAgeBlob blob, SaveIntegrity.Snapshot before)
    {
        blob.VerifyGameLayout();
        blob.VerifyPackedHeapPointers();
        InventoryGuard.Validate(blob);
        Assert.Empty(NewAgeAudit.Validate(blob));
        SaveIntegrity.Verify(before, globals, blob, null);
        blob.RefreshChecksum();
        blob.VerifyChecksum();
    }

    [Fact, Trait("Category", "Core")]
    public void Refused_items_are_skipped_and_every_other_item_is_kept()
    {
        var (globals, blob, hero, before) = Open();
        var items = new[] { Longsword, UbiquityKey, Broom, Bibberbang, Extract, WandOfFireballs }
            .Select(t => (Built(t), 1)).ToList();
        var result = ItemAdder.AddBatchSkipping(globals, blob, hero, items);

        var refused = result.Refused.Select(r => r.Item.Template).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Contains(UbiquityKey, refused);
        Assert.Contains(Bibberbang, refused);
        var added = result.Added.Select(a => items[a.Index].Item1.Template).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Contains(Longsword, added);
        Assert.Contains(Broom, added);
        Assert.Contains(Extract, added);
        Assert.Equal(items.Count, result.Added.Count + result.Refused.Count);
        Assert.Empty(added.Intersect(refused, StringComparer.OrdinalIgnoreCase));
        Assert.All(result.Refused, r => Assert.False(string.IsNullOrWhiteSpace(r.Message)));

        // Every written item is in the save, and nothing from a refused item is left behind.
        var factory = ItemAdder.ReadFactoryItems(globals);
        Assert.All(result.Added, a => Assert.Contains(factory, f => f.EntityId.Equals(a.EntityId, StringComparison.OrdinalIgnoreCase)));
        int newItems = factory.Count(f => !before.Entities.Contains(f.EntityId));
        Assert.Equal(result.Added.Count, newItems);
        Assert.DoesNotContain(factory, f => f.Template.Equals(Bibberbang, StringComparison.OrdinalIgnoreCase) && !before.Entities.Contains(f.EntityId));
        AssertWholeSave(globals, result.Blob, before);
    }

    [Fact, Trait("Category", "Core")]
    public void Faster_pointer_scan_finds_exactly_the_same_pointers_as_the_old_scan()
    {
        var (globals, blob, hero, _) = Open();
        void Compare()
        {
            ulong size = blob.DataSize;
            var points = new List<ulong> { 0, size / 4, size / 2, size * 3 / 4, size - 1 };
            var random = new Random(102);
            for (int i = 0; i < 10; i++) points.Add((ulong)random.NextInt64(0, (long)size));
            foreach (ulong at in points)
                Assert.Equal(blob.CollectShiftPointersReference(at, size), blob.CollectShiftPointersForTest(at, size));
        }
        Compare();
        // After item adds the text pools are no longer on the 8-byte grid.
        foreach (var template in new[] { Longsword, Broom, AbbotCrest })
            ItemAdder.Add(globals, blob, hero, Built(template), 1);
        Compare();
    }

    [Fact, Trait("Category", "Core")]
    public void A_refused_item_is_removed_exactly_from_the_item_factory()
    {
        var (globals, blob, hero, _) = Open();
        byte[] original = globals.Write();
        var newAge = globals.FindAttribute(globals.FindRoot("NewAge")!, "NewAge")!;
        byte[] originalBlob = newAge.Value.ToArray();
        var mark = globals.FactoryMark();
        ItemAdder.Add(globals, blob, hero, Built(Longsword), 1);
        Assert.NotEqual(mark, globals.FactoryMark());
        globals.TruncateFactory(mark);
        Assert.Equal(mark, globals.FactoryMark());
        // The batch rebuilds the character block from its checkpoint copy, so
        // put the block back here and compare everything else byte for byte.
        globals.ReplaceScratchBuffer(newAge, originalBlob);
        // A changed document is recompressed, so compare the decoded nodes and
        // attributes (names, parents, types and value bytes) one by one.
        Assert.Equal(Dump(LsfDocument.Read(original)), Dump(LsfDocument.Read(globals.Write())));
    }

    private static List<string> Dump(LsfDocument doc)
    {
        var lines = doc.Nodes.Select(n => $"N {n.Index} {n.Name} {n.ParentIndex}").ToList();
        lines.AddRange(doc.Attributes.Select(at => $"A {at.NodeIndex} {at.Name} {at.Type} {Convert.ToHexString(at.Value)}"));
        return lines;
    }

    [Fact, Trait("Category", "Core")]
    public void Replaying_from_a_checkpoint_gives_the_same_result_as_one_long_run()
    {
        var items = new[] { Longsword, Bibberbang, Extract, Broom, UbiquityKey, BarberKit, AbbotCrest }
            .Select(t => (Built(t), 1)).ToList();
        int saved = ItemAdder.CheckpointInterval;
        try
        {
            ItemAdder.CheckpointInterval = 1;
            var a = Open();
            var small = ItemAdder.AddBatchSkipping(a.Globals, a.Blob, a.Hero, items);
            ItemAdder.CheckpointInterval = 64;
            var b = Open();
            var large = ItemAdder.AddBatchSkipping(b.Globals, b.Blob, b.Hero, items);
            Assert.Equal(large.Refused.Select(r => r.Index), small.Refused.Select(r => r.Index));
            Assert.Equal(large.Added.Select(r => r.Index), small.Added.Select(r => r.Index));
            Assert.Equal(large.Blob.Tables.Select(t => t.Name + ":" + t.RowCount), small.Blob.Tables.Select(t => t.Name + ":" + t.RowCount));
            // Packing at every item instead of every 64 can change alignment
            // padding by a few bytes, so the byte length is not compared. Both
            // results must hold the same rows and pass every whole-save check.
            AssertWholeSave(a.Globals, small.Blob, a.Before);
            AssertWholeSave(b.Globals, large.Blob, b.Before);
        }
        finally
        {
            ItemAdder.CheckpointInterval = saved;
        }
    }

    [Fact, Trait("Category", "Core")]
    public void Items_once_refused_only_because_of_batch_order_are_added_in_one_batch()
    {
        // v1.0.1 refused these in a large batch because a later item was
        // compared with, or copied from, an item the same batch had just added.
        var (globals, blob, hero, before) = Open();
        var templates = new[] { Extract, AqueousGrenade, Broom, BarberKit, AbbotCrest, CoinsHead, Longsword };
        var items = templates.Select(t => (Built(t), 1)).ToList();
        var result = ItemAdder.AddBatchSkipping(globals, blob, hero, items);
        Assert.Empty(result.Refused);
        Assert.Equal(items.Count, result.Added.Count);
        AssertWholeSave(globals, result.Blob, before);
    }

    [Fact, Trait("Category", "Core")]
    public void Batch_order_does_not_change_which_items_are_refused()
    {
        var templates = new[] { Broom, Longsword, Bibberbang, BarberKit, Extract, UbiquityKey, AqueousGrenade, CoinsHead };
        var forward = templates.Select(t => (Built(t), 1)).ToList();
        var reverse = forward.AsEnumerable().Reverse().ToList();
        var a = Open();
        var f = ItemAdder.AddBatchSkipping(a.Globals, a.Blob, a.Hero, forward);
        var b = Open();
        var r = ItemAdder.AddBatchSkipping(b.Globals, b.Blob, b.Hero, reverse);
        Assert.Equal(
            f.Refused.Select(x => x.Item.Template).OrderBy(x => x),
            r.Refused.Select(x => x.Item.Template).OrderBy(x => x));
    }

    [Fact, Trait("Category", "Core")]
    public void Export_keeps_the_save_and_reports_skipped_items_for_the_popup()
    {
        var lsv = SampleSaves.FindNautiloidSave();
        Assert.False(string.IsNullOrWhiteSpace(lsv));
        using var dir = new TempDir();
        string story = Path.Combine(dir.Path, "Story");
        string folder = Path.Combine(story, "Nautiloid");
        Directory.CreateDirectory(folder);
        string source = Path.Combine(folder, "Nautiloid.lsv");
        File.Copy(lsv!, source);
        var service = new SaveService();
        var hero = service.Load(source).Characters.First(c => c.InParty);
        var request = new SaveEditRequest();
        request.Characters.Add(new CharacterEdit
        {
            EntityId = hero.EntityId,
            AddedItems = new[] { Longsword, UbiquityKey, Bibberbang, Broom }
                .Select(t => Built(t))
                .Select(i => new ItemAddition { Template = i.Template, Stats = i.Stats, DisplayName = i.DisplayName, Amount = 1 })
                .Append(new ItemAddition { Template = "00000000-0000-4000-8000-000000000001", Stats = "NOT_A_REAL_ITEM", DisplayName = "Made Up Item", Amount = 1 })
                .ToList()
        });
        var result = service.Export(source, request, Path.Combine(dir.Path, "Backups"), story);

        Assert.Equal(5, result.ItemsRequested);
        Assert.Equal(2, result.ItemsAdded);
        Assert.Equal(3, result.SkippedItems.Count);
        var key = result.SkippedItems.Single(s => s.Template == UbiquityKey);
        Assert.Equal("Ubiquity Key", key.DisplayName);
        Assert.Equal(RefusedItems.NeedsDonorReason, key.Reason);
        Assert.Contains("no real key", key.Detail);
        var pouch = result.SkippedItems.Single(s => s.Template == Bibberbang);
        Assert.Equal("Bibberbang Spore Pouch", pouch.DisplayName);
        Assert.Equal(RefusedItems.FactoryReason, pouch.Reason);
        Assert.Equal(RefusedItems.NotInLibraryReason, result.SkippedItems.Single(s => s.DisplayName == "Made Up Item").Reason);

        string? summary = RefusedItems.Summary(result);
        Assert.NotNull(summary);
        Assert.Contains("2 of 5", summary);
        Assert.Contains("3 item(s) were skipped", summary);
        var lines = RefusedItems.Lines(result);
        Assert.Equal(3, lines.Count);
        Assert.Contains(lines, l => l.StartsWith("Ubiquity Key [Tav Test]: "));
        string clip = RefusedItems.ClipboardText(result);
        Assert.Contains("Bibberbang Spore Pouch", clip);
        Assert.Contains(Bibberbang, clip);

        string written = Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv");
        SaveIntegrity.VerifyFiles(source, written);
        var package = LspkPackage.Read(written);
        var globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
        var blob = NewAgeBlob.FromGlobals(globals);
        blob.VerifyChecksum();
        blob.VerifyGameLayout();
        InventoryGuard.Validate(blob);
        Assert.Empty(NewAgeAudit.Validate(blob));
        var factory = ItemAdder.ReadFactoryItems(globals);
        Assert.Contains(factory, f => f.Template.Equals(Longsword, StringComparison.OrdinalIgnoreCase));
        Assert.Contains(factory, f => f.Template.Equals(Broom, StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(factory, f => f.Template.Equals(UbiquityKey, StringComparison.OrdinalIgnoreCase));
    }

    [Fact, Trait("Category", "Core")]
    public void Export_with_no_refusals_shows_no_popup()
    {
        var lsv = SampleSaves.FindNautiloidSave();
        Assert.False(string.IsNullOrWhiteSpace(lsv));
        using var dir = new TempDir();
        string story = Path.Combine(dir.Path, "Story");
        string folder = Path.Combine(story, "Nautiloid");
        Directory.CreateDirectory(folder);
        string source = Path.Combine(folder, "Nautiloid.lsv");
        File.Copy(lsv!, source);
        var service = new SaveService();
        var hero = service.Load(source).Characters.First(c => c.InParty);
        var request = new SaveEditRequest();
        var sword = Built(Longsword);
        request.Characters.Add(new CharacterEdit
        {
            EntityId = hero.EntityId,
            AddedItems = new List<ItemAddition> { new() { Template = sword.Template, Stats = sword.Stats, DisplayName = sword.DisplayName, Amount = 1 } }
        });
        var result = service.Export(source, request, Path.Combine(dir.Path, "Backups"), story);
        Assert.Equal(1, result.ItemsAdded);
        Assert.Empty(result.SkippedItems);
        Assert.Null(RefusedItems.Summary(result));
    }

    [Theory, Trait("Category", "Core")]
    [InlineData("Broom was not copied from a real tool, so the save was not kept.", RefusedItems.ToolReason)]
    [InlineData("Wand was not checked against the tool library record, so the save was not kept.", RefusedItems.ToolReason)]
    [InlineData("This save has no real key to copy for Ubiquity Key. The item was not added.", RefusedItems.NeedsDonorReason)]
    [InlineData("Cube does not match a carried item of the same kind, so the save was not kept.", RefusedItems.ShapeReason)]
    [InlineData("Pouch does not have the same factory record as a real item with those stats, so the save was not kept.", RefusedItems.FactoryReason)]
    [InlineData("X was not verified in a game-made save, so it was not added.", RefusedItems.UnverifiedReason)]
    [InlineData("X is not an item this editor can add.", RefusedItems.NotInLibraryReason)]
    [InlineData("Something new went wrong.", RefusedItems.GenericReason)]
    public void Check_messages_become_plain_reasons(string message, string expected) =>
        Assert.Equal(expected, RefusedItems.Explain(message));

    [Fact, Trait("Category", "Core")]
    public void Popup_names_use_the_in_game_name_and_merge_repeats()
    {
        Assert.Equal("Abbot Crest", RefusedItems.DisplayNameFor("CRE_Crest_Abbot", AbbotCrest, "CRE_Crest_Abbot"));
        var merged = RefusedItems.Merge(new[]
        {
            new SkippedItem { DisplayName = "A", Template = "t", Stats = "s", Reason = "r", Detail = "d" },
            new SkippedItem { DisplayName = "A", Template = "t", Stats = "s", Reason = "r", Detail = "d" }
        });
        Assert.Single(merged);
        Assert.Equal(2, merged[0].Count);
        Assert.Contains("(x2)", RefusedItems.Line(merged[0]));
    }
}
