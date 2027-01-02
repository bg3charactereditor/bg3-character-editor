using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

/// <summary>
/// v1.0.3: a batch writes each checkpoint segment's new template and icon
/// names with one insert per pool instead of one insert per name. The result
/// must be byte for byte what the v1.0.2 path (one insert per name) writes,
/// including refused items in the middle of a batch, repeated items, and items
/// whose names are already in the save.
/// </summary>
public class V103NamePoolBatchTests
{
    private const string Longsword = "1865323f-b428-4791-a0a9-578841e57463";
    private const string Extract = "69e2d2d1-3617-4f8b-8c40-3eb0ad71f521";
    private const string UbiquityKey = "c8d7d9c8-2542-4f5a-b77f-c9e3b43356aa";
    private const string Bibberbang = "8788b8fd-01a3-4852-ba76-3ff651f8983f";
    private const string WandOfFireballs = "0be6c453-8150-49df-b5ea-ba1eaea16fb7";
    private const string Broom = "7e695757-a137-4bbc-9a1d-8dcf1db63fee";
    private const string BarberKit = "68621363-4d85-4c74-a7c5-cefe7ae36d15";

    private static CatalogItem Built(string template) =>
        BuiltInItemCatalog.All.Single(item => item.Template.Equals(template, StringComparison.OrdinalIgnoreCase));

    private sealed record Opened(LsfDocument Globals, NewAgeBlob Blob, string Hero, SaveIntegrity.Snapshot Before);

    private static Opened Open()
    {
        var lsv = SampleSaves.FindNautiloidSave();
        Assert.False(string.IsNullOrWhiteSpace(lsv));
        var package = LspkPackage.Read(lsv!);
        var globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
        var blob = NewAgeBlob.FromGlobals(globals);
        string hero = new SaveService().Load(lsv!).Characters.First(c => c.InParty).EntityId;
        return new Opened(globals, blob, hero, SaveIntegrity.Capture(blob));
    }

    /// <summary>The same identifiers in the same order for every run, so two runs can be compared.</summary>
    private static Func<Guid> Sequence(int seed)
    {
        var random = new Random(seed);
        return () =>
        {
            var bytes = new byte[16];
            random.NextBytes(bytes);
            bytes[7] = (byte)((bytes[7] & 0x0F) | 0x40);
            bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
            return new Guid(bytes);
        };
    }

    /// <summary>
    /// Built-in items spread across the catalog (most need new template and
    /// icon names), with refused items in the middle and at the end, repeats,
    /// and items whose names are already in the save.
    /// </summary>
    private static List<(CatalogItem Item, int Amount)> MixedBatch(Opened save)
    {
        var catalog = ItemCatalog.FromSave(save.Globals, save.Blob, null);
        var candidates = BuiltInItemCatalog.All
            .Where(b => !b.Template.Equals(SaveService.GoldTemplate, StringComparison.OrdinalIgnoreCase)
                && !b.Stats.StartsWith("OBJ_Gold", StringComparison.OrdinalIgnoreCase)
                && catalog.Find(b.Template) != null)
            .ToList();
        var spread = candidates.Where((_, i) => i % 97 == 0).Take(40).ToList();
        var batch = new List<CatalogItem>();
        batch.Add(Built(Longsword));                  // name already in the save
        batch.AddRange(spread.Take(10));
        batch.Add(Built(UbiquityKey));                // refused
        batch.AddRange(spread.Skip(10).Take(10));
        batch.Add(spread[3]);                         // repeat of an earlier new name
        batch.Add(Built(Bibberbang));                 // refused after it is written
        batch.Add(Built(Extract));
        batch.AddRange(spread.Skip(20).Take(10));
        batch.Add(Built(WandOfFireballs));            // refused
        batch.Add(spread[12]);                        // repeat
        batch.Add(Built(Broom));
        batch.AddRange(spread.Skip(30));
        batch.Add(Built(BarberKit));
        batch.Add(spread[25]);                        // repeat
        batch.Add(Built(Bibberbang));                 // refused, last item
        return batch.Select(item => (item, 1)).ToList();
    }

    private static (Opened Save, ItemAdder.BatchAddResult Result) Run(bool batched, int interval, Func<Opened, List<(CatalogItem Item, int Amount)>> items)
    {
        var save = Open();
        var list = items(save);
        int savedInterval = ItemAdder.CheckpointInterval;
        ItemAdder.BatchNamePools = batched;
        GuidSource.TestSource = Sequence(103);
        ItemAdder.CheckpointInterval = interval;
        try
        {
            return (save, ItemAdder.AddBatchSkipping(save.Globals, save.Blob, save.Hero, list));
        }
        finally
        {
            ItemAdder.CheckpointInterval = savedInterval;
            GuidSource.TestSource = null;
            ItemAdder.BatchNamePools = true;
        }
    }

    private static void AssertWholeSave(Opened save, NewAgeBlob blob)
    {
        blob.VerifyGameLayout();
        blob.VerifyPackedHeapPointers();
        InventoryGuard.Validate(blob);
        Assert.Empty(NewAgeAudit.Validate(blob));
        SaveIntegrity.Verify(save.Before, save.Globals, blob, null);
        blob.RefreshChecksum();
        blob.VerifyChecksum();
    }

    private static List<string> Dump(LsfDocument doc)
    {
        var lines = doc.Nodes.Select(n => $"N {n.Index} {n.Name} {n.ParentIndex}").ToList();
        lines.AddRange(doc.Attributes.Select(at => $"A {at.NodeIndex} {at.Name} {at.Type} {Convert.ToHexString(at.Value)}"));
        return lines;
    }

    private static void AssertSame((Opened Save, ItemAdder.BatchAddResult Result) legacy, (Opened Save, ItemAdder.BatchAddResult Result) batched)
    {
        Assert.Equal(legacy.Result.Added, batched.Result.Added);
        Assert.Equal(legacy.Result.Refused.Select(r => (r.Index, r.Message)), batched.Result.Refused.Select(r => (r.Index, r.Message)));
        Assert.Equal(legacy.Result.Rollbacks, batched.Result.Rollbacks);
        Assert.Equal(0, batched.Result.NamePoolFallbacks);
        Assert.True(legacy.Result.Blob.WrittenBytes().AsSpan().SequenceEqual(batched.Result.Blob.WrittenBytes()),
            "The character block differs from the one-insert-per-name result.");
        Assert.Equal(Dump(legacy.Save.Globals), Dump(batched.Save.Globals));
        AssertWholeSave(batched.Save, batched.Result.Blob);
    }

    [Fact, Trait("Category", "Core")]
    public void Batched_names_write_the_same_bytes_as_one_insert_per_name()
    {
        var legacy = Run(batched: false, interval: 64, MixedBatch);
        var batched = Run(batched: true, interval: 64, MixedBatch);
        // Ubiquity Key, Wand of Fireballs and both Bibberbang pouches, plus any spread item this save refuses.
        Assert.True(batched.Result.Refused.Count >= 4);
        AssertSame(legacy, batched);
    }

    [Fact, Trait("Category", "Core")]
    public void Batched_names_match_across_many_segments_with_refusals_inside_them()
    {
        // Small segments put refused items at segment starts, middles and ends.
        var legacy = Run(batched: false, interval: 5, MixedBatch);
        var batched = Run(batched: true, interval: 5, MixedBatch);
        AssertSame(legacy, batched);
    }

    [Fact, Trait("Category", "Core")]
    public void A_refused_item_leaves_none_of_its_new_names_behind()
    {
        // Bibberbang is refused only after its names are written. Alone in the
        // batch, or last, nothing of it may be kept.
        static List<(CatalogItem, int)> Items(Opened _) =>
            new[] { Broom, Bibberbang, Extract, Bibberbang }.Select(t => (Built(t), 1)).ToList();
        var legacy = Run(batched: false, interval: 64, Items);
        var batched = Run(batched: true, interval: 64, Items);
        Assert.Equal(2, batched.Result.Refused.Count);
        AssertSame(legacy, batched);
        var name = System.Text.Encoding.ASCII.GetBytes(Bibberbang);
        int Count(byte[] bytes)
        {
            int n = 0;
            for (int at = bytes.AsSpan().IndexOf(name); at >= 0;)
            {
                n++;
                int next = bytes.AsSpan(at + 1).IndexOf(name);
                at = next < 0 ? -1 : at + 1 + next;
            }
            return n;
        }
        Assert.Equal(Count(Open().Blob.WrittenBytes()), Count(batched.Result.Blob.WrittenBytes()));
    }

    [Fact, Trait("Category", "Core")]
    public void Repeated_items_and_names_already_in_the_save_add_no_new_names()
    {
        static List<(CatalogItem, int)> Items(Opened _) =>
            Enumerable.Repeat(Longsword, 3).Concat(Enumerable.Repeat(Broom, 3)).Concat(Enumerable.Repeat(BarberKit, 2))
                .Select(t => (Built(t), 1)).ToList();
        var legacy = Run(batched: false, interval: 64, Items);
        var batched = Run(batched: true, interval: 64, Items);
        Assert.Empty(batched.Result.Refused);
        AssertSame(legacy, batched);
    }

    [Fact, Trait("Category", "Core")]
    public void Test_identifier_source_is_off_by_default()
    {
        Assert.Null(GuidSource.TestSource);
        Assert.NotEqual(GuidSource.Next(), GuidSource.Next());
        Assert.True(ItemAdder.BatchNamePools);
    }
}
