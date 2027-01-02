using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

public class HeapPointerRelocationTests
{
    private const string FreshOriginal = "/tmp/shield-compare/fresh/fresh-original.lsv";
    private const string LibraryBefore = "/tmp/library-capture/before/library-before.lsv";
    private const string Nautiloid = SampleSaves.NautiloidPath;

    [Fact, Trait("Category", "Core")]
    public void Packing_a_fresh_save_keeps_every_shapeshift_record_aligned()
    {
        if (!File.Exists(FreshOriginal)) return;
        var save = Read(FreshOriginal);
        var before = SnapshotShapeshift(save.Blob);
        save.Blob.PackToGameLayout();
        AssertShapeshift(save.Blob, before);
        save.Blob.VerifyPackedHeapPointers();
    }

    [Fact, Trait("Category", "Core")]
    public void Adding_thirty_potions_on_the_nautiloid_save_keeps_shapeshift_row_zero_on_its_record()
    {
        if (!File.Exists(Nautiloid)) return;
        var save = Read(Nautiloid);
        var before = SaveIntegrity.Capture(save.Blob);
        var shapeshift = SnapshotShapeshift(save.Blob);
        string hero = new SaveService().Load(Nautiloid).Characters.Single(character => character.InParty).EntityId;
        var potion = Potion(save);
        ItemAdder.AddBatch(save.Globals, save.Blob, hero, Enumerable.Repeat((potion, 1), 30).ToList());
        SaveIntegrity.Verify(before, save.Globals, save.Blob, null);
        AssertShapeshift(save.Blob, shapeshift);
        AssertHeapPairs(before, save.Blob);
        Assert.Equal(shapeshift.Count + 30, ShapeshiftRows(save.Blob));
    }

    [Fact, Trait("Category", "Core")]
    public void Adding_97_items_across_three_chained_passes_preserves_every_heap_pointer()
    {
        if (!File.Exists(FreshOriginal)) return;
        var items = LoadBatch().Take(97).ToList();
        Assert.Equal(97, items.Count);
        var save = Read(FreshOriginal);
        var before = SaveIntegrity.Capture(save.Blob);
        var shapeshift = SnapshotShapeshift(save.Blob);
        string hero = Hero(FreshOriginal);
        foreach (var pass in new[] { 33, 32, 32 })
        {
            var batch = items.Take(pass).Select(item => (item, 1)).ToList();
            items.RemoveRange(0, pass);
            ItemAdder.AddBatch(save.Globals, save.Blob, hero, batch);
            save = Reload(save);
        }
        SaveIntegrity.Verify(before, save.Globals, save.Blob, null);
        AssertShapeshift(save.Blob, shapeshift);
        AssertHeapPairs(before, save.Blob);
    }

    [Fact, Trait("Category", "Release")]
    public void Adding_200_items_in_one_pass_preserves_every_heap_pointer()
    {
        if (!File.Exists(FreshOriginal)) return;
        AddFresh(200);
    }

    [Fact, Trait("Category", "Release")]
    public void Adding_1000_items_in_one_pass_preserves_every_heap_pointer()
    {
        if (!File.Exists(FreshOriginal)) return;
        AddFresh(1000);
    }

    [Fact, Trait("Category", "Core")]
    public void A_library_potion_add_leaves_Gale_approval_and_entity_references_unchanged()
    {
        if (!File.Exists(LibraryBefore)) return;
        var save = Read(LibraryBefore);
        var loaded = new SaveService().Load(LibraryBefore);
        var gale = loaded.Characters.First(character => character.DisplayName.Contains("Gale", StringComparison.OrdinalIgnoreCase));
        int? approval = ReadApproval(save.Blob, gale.EntityIndex);
        Assert.Equal(40, approval);
        var before = SaveIntegrity.Capture(save.Blob);
        string hero = loaded.Characters.First(character => character.InParty).EntityId;
        ItemAdder.AddBatch(save.Globals, save.Blob, hero, new[] { (Potion(save), 1) }.ToList());
        SaveIntegrity.Verify(before, save.Globals, save.Blob, null);
        Assert.Equal(40, ReadApproval(save.Blob, gale.EntityIndex));
    }

    [Fact, Trait("Category", "Core")]
    public void A_drifted_shapeshift_pointer_is_refused_before_the_save_is_kept()
    {
        if (!File.Exists(FreshOriginal)) return;
        var save = Read(FreshOriginal);
        save.Blob.PackToGameLayout();
        var table = save.Blob.Require("game.shapeshift.v1.SharedShapeshiftComponent");
        ulong begin = save.Blob.ReadU64(table.Name, 0, 0);
        var drifted = new byte[8];
        BinaryUtil.WriteU64(drifted, 0, begin - 1);
        save.Blob.WriteData((ulong)(table.Start - NewAgeBlob.HeaderLength), drifted);
        var error = Assert.Throws<SaveFormatException>(() => save.Blob.VerifyPackedHeapPointers());
        Assert.Contains("shapeshift", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    private static void AddFresh(int count)
    {
        var save = Read(FreshOriginal);
        var before = SaveIntegrity.Capture(save.Blob);
        var shapeshift = SnapshotShapeshift(save.Blob);
        var catalog = LoadBatch();
        var batch = new List<(CatalogItem Item, int Amount)>();
        for (int i = 0; i < count; i++)
            batch.Add((catalog[i % catalog.Count], 1));
        ItemAdder.AddBatch(save.Globals, save.Blob, Hero(FreshOriginal), batch);
        SaveIntegrity.Verify(before, save.Globals, save.Blob, null);
        AssertShapeshift(save.Blob, shapeshift);
        AssertHeapPairs(before, save.Blob);
    }

    private static void AssertHeapPairs(SaveIntegrity.Snapshot before, NewAgeBlob blob)
    {
        var after = blob.HeapPairs();
        foreach (var pair in before.HeapPairs)
        {
            Assert.True(after.TryGetValue(pair.Key, out var now), pair.Key);
            if (pair.Key.StartsWith("game.shapeshift.v1.SharedShapeshiftComponent|", StringComparison.Ordinal))
                Assert.Equal(pair.Value.Length, now.Length);
            if (now.Length == pair.Value.Length && pair.Value.Align == 0 && pair.Value.Length % 8 == 0)
                Assert.Equal(0UL, now.Align);
            if (now.Length == pair.Value.Length)
                Assert.True(SamePayload(pair.Value.Bytes, now.Bytes, before.DataSize), pair.Key);
        }
    }

    private static bool SamePayload(byte[] before, byte[] after, ulong dataSize)
    {
        if (before.Length != after.Length) return false;
        var pointer = new bool[before.Length];
        for (int off = 0; off + 8 <= before.Length; off += 8)
        {
            ulong value = BinaryUtil.U64(before, off);
            if (value < 8 || value >= dataSize) continue;
            for (int i = 0; i < 8; i++) pointer[off + i] = true;
        }
        for (int i = 0; i < before.Length; i++)
        {
            if (!pointer[i] && before[i] != after[i]) return false;
        }
        return true;
    }

    private static List<(ulong Begin, ulong End, string Head)> SnapshotShapeshift(NewAgeBlob blob)
    {
        var table = blob.Require("game.shapeshift.v1.SharedShapeshiftComponent");
        var rows = new List<(ulong Begin, ulong End, string Head)>();
        for (int row = 0; row < table.RowCount; row++)
        {
            ulong begin = blob.ReadU64(table.Name, row, 0);
            ulong end = blob.ReadU64(table.Name, row, 8);
            rows.Add((begin, end, Convert.ToHexString(blob.ReadData(begin, 16))));
        }
        return rows;
    }

    private static void AssertShapeshift(NewAgeBlob blob, List<(ulong Begin, ulong End, string Head)> before)
    {
        var table = blob.Require("game.shapeshift.v1.SharedShapeshiftComponent");
        Assert.True(table.RowCount >= before.Count);
        for (int row = 0; row < before.Count; row++)
        {
            ulong begin = blob.ReadU64(table.Name, row, 0);
            ulong end = blob.ReadU64(table.Name, row, 8);
            Assert.Equal(112UL, end - begin);
            Assert.Equal(0UL, begin % 8);
            Assert.Equal(before[row].Head, Convert.ToHexString(blob.ReadData(begin, 16)));
        }
        ulong row0 = blob.ReadU64(table.Name, 0, 0);
        Assert.Equal(0UL, row0 % 8);
        Assert.Equal(112UL, blob.ReadU64(table.Name, 0, 8) - row0);
    }

    private static int ShapeshiftRows(NewAgeBlob blob) =>
        blob.Require("game.shapeshift.v1.SharedShapeshiftComponent").RowCount;

    private static CatalogItem Potion((LsfDocument Globals, NewAgeBlob Blob) save)
    {
        var potion = ItemAdder.ReadFactoryItems(save.Globals).First(item => item.Stats == "OBJ_Potion_Healing");
        return new CatalogItem
        {
            Stats = potion.Stats,
            Template = potion.Template,
            DisplayName = "Potion of Healing",
            Stackable = true,
            FromGame = true
        };
    }

    private static int? ReadApproval(NewAgeBlob blob, int entity)
    {
        if (!blob.TryOwnerRow("game.approval.v0.Ratings", entity, out int row)) return null;
        var data = blob.Row("game.approval.v0.Ratings", row);
        ulong begin = BinaryUtil.U64(data, 16);
        ulong end = BinaryUtil.U64(data, 24);
        if (begin == ulong.MaxValue || end < begin + 4) return null;
        return BinaryUtil.I32(blob.Bytes, blob.DataOffset(begin));
    }

    private static string Hero(string path) =>
        new SaveService().Load(path).Characters.First(character => character.InParty).EntityId;

    private static (LsfDocument Globals, NewAgeBlob Blob) Reload((LsfDocument Globals, NewAgeBlob Blob) save)
    {
        var root = save.Globals.FindRoot("NewAge")!;
        var attr = save.Globals.FindAttribute(root, "NewAge")!;
        save.Globals.ReplaceScratchBuffer(attr, save.Blob.WrittenBytes());
        return (save.Globals, NewAgeBlob.FromGlobals(save.Globals));
    }

    private static List<CatalogItem> LoadBatch()
    {
        var items = new List<CatalogItem>();
        string fixture = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Batch102.txt");
        foreach (var line in File.ReadAllLines(fixture).Skip(1))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var row = line.Split('\t');
            items.Add(new CatalogItem
            {
                Stats = row[0],
                Template = row[1],
                Icon = row[2],
                Slot = row[3],
                StatsType = row[4],
                ProficiencyGroup = row[5],
                Shield = row[6],
                ArmorType = row[7],
                ObjectCategory = row[8],
                ItemGroup = row[9],
                Stackable = row[10] == "1",
                InventoryType = row[11] == "1",
                DisplayName = row[0],
                FromGame = true
            });
        }
        return items;
    }

    private static (LsfDocument Globals, NewAgeBlob Blob) Read(string path)
    {
        var package = LspkPackage.Read(path);
        var globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
        return (globals, NewAgeBlob.FromGlobals(globals));
    }
}
