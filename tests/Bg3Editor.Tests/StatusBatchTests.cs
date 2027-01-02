using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

public class StatusBatchTests
{
    private const string FreshOriginal = "/tmp/shield-compare/fresh/fresh-original.lsv";
    private const string Edited15 = "/tmp/v30-repro/edited15.lsv";
    private const string Edited16 = "/tmp/v30-repro/edited16.lsv";
    private const string Forest = "/tmp/forest/forest-3h19m.lsv";
    private const string StaffHandle = "202E17A8CA249CC44418EDA3D13F99BE";

    [Fact, Trait("Category", "Core")]
    public void The_staff_crash_save_shares_a_status_handle_and_the_robe_control_does_not()
    {
        if (!File.Exists(FreshOriginal) || !File.Exists(Edited15) || !File.Exists(Edited16)) return;
        Read(FreshOriginal).Globals.RequireUniqueStatusHandles();
        Read(Edited16).Globals.RequireUniqueStatusHandles();
        var crash = Read(Edited15);
        var failure = Assert.Throws<SaveFormatException>(() => crash.Globals.RequireUniqueStatusHandles());
        Assert.Contains("same handle", failure.Message, StringComparison.Ordinal);
        var staffHandles = ItemAdder.ReadFactoryItems(crash.Globals)
            .Where(item => item.Stats == "MAG_GreaterNecromancy_Staff")
            .Select(item => StatusHandle(crash.Globals, item.EntityId))
            .ToList();
        Assert.Equal(2, staffHandles.Count);
        Assert.All(staffHandles, handle => Assert.Equal(StaffHandle, handle));
    }

    [Fact, Trait("Category", "Core")]
    public void Adding_the_carried_necromancy_staff_gives_the_copy_its_own_status_handle()
    {
        if (!File.Exists(FreshOriginal)) return;
        AssertCopiedStatusIsUnique("MAG_GreaterNecromancy_Staff", FreshOriginal);
    }

    [Fact, Trait("Category", "Core")]
    public void Adding_another_carried_item_that_already_has_a_status_gives_the_copy_its_own_handle()
    {
        if (!File.Exists(FreshOriginal)) return;
        foreach (var stats in new[]
        {
            "MAG_BG_Sarevok_OfChaos_Greatsword_NoPassives", "MAG_LC_CazadorVampiric_Quarterstaff", "MAG_Viconia_Mace",
            "MAG_Ketheric_Warhammer", "MAG_HAV_Sylvan_Scimitar", "OBJ_Chest_JewelBox"
        })
            AssertCopiedStatusIsUnique(stats, FreshOriginal);
    }

    [Fact, Trait("Category", "Core")]
    public void Every_carried_status_item_on_the_fresh_save_gets_its_own_handle()
    {
        if (!File.Exists(FreshOriginal)) return;
        var save = Read(FreshOriginal);
        var carried = CarriedCopyable(save)
            .Where(item => StatusHandle(save.Globals, item.EntityId).Length > 0)
            .Select(item => item.Stats)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        Assert.Contains("MAG_GreaterNecromancy_Staff", carried);
        Assert.True(carried.Count >= 7, "The fresh save should carry the status items found in the crash scan.");
        foreach (var stats in carried)
            AssertCopiedStatusIsUnique(stats, FreshOriginal);
    }

    [Fact, Trait("Category", "Core")]
    public void Adding_a_carried_status_item_from_the_forest_save_gives_the_copy_its_own_handle()
    {
        if (!File.Exists(Forest)) return;
        foreach (var stats in new[] { "MAG_TheCrimson_Shortsword", "MAG_Giantslayer_Greatsword", "GLO_CursedIronFlask", "OBJ_Candle" })
            AssertCopiedStatusIsUnique(stats, Forest);
    }

    [Fact, Trait("Category", "Core")]
    public void The_25_item_batch_with_the_stackable_book_keeps_every_owner_list_reference()
    {
        if (!File.Exists(FreshOriginal)) return;
        var items = LoadFixture("Items49_73.txt");
        Assert.Equal(25, items.Count);
        Assert.Contains(items, item => item.Stats == "BOOK_GEN_Gods_AforAzuth1" && item.Stackable);
        AddAndVerify(items);
    }

    [Fact, Trait("Category", "Release")]
    public void The_full_102_item_batch_keeps_unique_status_handles_and_entity_references()
    {
        if (!File.Exists(FreshOriginal)) return;
        var items = LoadFixture("Batch102.txt");
        Assert.Equal(102, items.Count);
        Assert.Contains(items, item => item.Stats == "MAG_GreaterNecromancy_Staff");
        Assert.Contains(items, item => item.Stats == "BOOK_GEN_Gods_AforAzuth1" && item.Stackable);
        var written = AddAndVerify(items);
        int staff = ItemAdder.ReadFactoryItems(written.Globals).Count(item => item.Stats == "MAG_GreaterNecromancy_Staff");
        Assert.Equal(2, staff);
        var handles = ItemAdder.ReadFactoryItems(written.Globals)
            .Where(item => item.Stats == "MAG_GreaterNecromancy_Staff")
            .Select(item => StatusHandle(written.Globals, item.EntityId))
            .ToList();
        Assert.Equal(2, handles.Count);
        Assert.All(handles, handle => Assert.False(string.IsNullOrEmpty(handle)));
        Assert.NotEqual(handles[0], handles[1]);
    }

    [Fact, Trait("Category", "Release")]
    public void Every_carried_item_on_the_fresh_save_can_be_added_without_sharing_a_status_handle()
    {
        if (!File.Exists(FreshOriginal)) return;
        var save = Read(FreshOriginal);
        var items = new List<CatalogItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var factory in CarriedCopyable(save))
        {
            // Two carried hag grenades share one stats name and keep different
            // projectile spells. The save check refuses a copy of either one.
            if (factory.Stats == "QUEST_HAG_GrenadeFire") continue;
            if (!seen.Add(factory.Stats + "|" + factory.Template)) continue;
            int entity = save.Blob.EntityIndex[factory.EntityId];
            items.Add(CatalogFromSave(save, factory, entity));
        }
        Assert.True(items.Count >= 20, "The fresh save should carry a catalog of items to copy.");
        Assert.Contains(items, item => item.Stats == "MAG_GreaterNecromancy_Staff");
        AddAndVerify(items);
    }

    [Fact, Trait("Category", "Release")]
    public void The_stats_catalog_status_items_that_can_be_added_keep_unique_handles()
    {
        if (!File.Exists(FreshOriginal)) return;
        var catalog = File.ReadAllLines(Fixture("StatusCatalog.txt")).Skip(1)
            .Where(line => !string.IsNullOrWhiteSpace(line))
            .Select(line => line.Split('\t')[0])
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Equal(81, catalog.Count);
        Assert.DoesNotContain("MAG_GreaterNecromancy_Staff", catalog);

        var batch = LoadFixture("Batch102.txt").Where(item => catalog.Contains(item.Stats)).ToList();
        Assert.Contains(batch, item => item.Stats == "CRE_BloodOfLathander");
        Assert.Contains(batch, item => item.Stats == "MAG_Giantslayer_Greatsword");
        AddAndVerify(batch);

        var save = Read(FreshOriginal);
        foreach (var factory in CarriedCopyable(save))
        {
            if (!catalog.Contains(factory.Stats) && StatusHandle(save.Globals, factory.EntityId).Length == 0)
                continue;
            if (StatusHandle(save.Globals, factory.EntityId).Length == 0) continue;
            AssertCopiedStatusIsUnique(factory.Stats, FreshOriginal);
        }
    }

    private static void AssertCopiedStatusIsUnique(string stats, string path)
    {
        var save = Read(path);
        var donor = CarriedCopyable(save).First(item => item.Stats.Equals(stats, StringComparison.OrdinalIgnoreCase));
        string donorHandle = StatusHandle(save.Globals, donor.EntityId);
        Assert.False(string.IsNullOrEmpty(donorHandle));
        int donorEntity = save.Blob.EntityIndex[donor.EntityId];
        var before = SaveIntegrity.Capture(save.Blob);
        string hero = new SaveService().Load(path).Characters.First(character => character.InParty).EntityId;
        string added = ItemAdder.Add(save.Globals, save.Blob, hero, CatalogFromSave(save, donor, donorEntity), 1);
        string copyHandle = StatusHandle(save.Globals, added);
        Assert.False(string.IsNullOrEmpty(copyHandle));
        Assert.NotEqual(donorHandle, copyHandle);
        Assert.Equal(donorHandle, StatusHandle(save.Globals, donor.EntityId));
        save.Globals.RequireUniqueStatusHandles();
        SaveIntegrity.Verify(before, save.Globals, save.Blob, null);
    }

    private static (LsfDocument Globals, NewAgeBlob Blob) AddAndVerify(List<CatalogItem> items)
    {
        var save = Read(FreshOriginal);
        var before = SaveIntegrity.Capture(save.Blob);
        string hero = new SaveService().Load(FreshOriginal).Characters.First(character => character.InParty).EntityId;
        var ids = ItemAdder.AddBatch(save.Globals, save.Blob, hero, items.Select(item => (item, 1)).ToList());
        Assert.Equal(items.Count, ids.Count);
        SaveIntegrity.Verify(before, save.Globals, save.Blob, null);
        save.Globals.RequireUniqueStatusHandles();
        return save;
    }

    private static List<(string EntityId, string Stats, string Template)> CarriedCopyable((LsfDocument Globals, NewAgeBlob Blob) save)
    {
        var items = new List<(string, string, string)>();
        foreach (var factory in ItemAdder.ReadFactoryItems(save.Globals))
        {
            if (!save.Blob.EntityIndex.TryGetValue(factory.EntityId, out int entity)) continue;
            if (!save.Blob.TryOwnerRow("game.inventory.v0.MemberComponent", entity, out _)) continue;
            if (save.Blob.TryOwnerRow("game.item.v0.IsStoryItemComponent", entity, out _)) continue;
            items.Add((factory.EntityId, factory.Stats, factory.Template));
        }
        return items;
    }

    private static CatalogItem CatalogFromSave((LsfDocument Globals, NewAgeBlob Blob) save, (string EntityId, string Stats, string Template) factory, int entity) => new()
    {
        Stats = factory.Stats,
        Template = factory.Template,
        DisplayName = factory.Stats,
        Stackable = save.Blob.TryOwnerRow("game.inventory.v0.NewStackComponent", entity, out _),
        FromGame = true,
        Icon = ItemLibrary.ReadIcon(save.Blob, entity),
        InventoryType = save.Blob.TryOwnerRow("game.inventory.v0.OwnerComponent", entity, out _)
    };

    private static List<CatalogItem> LoadFixture(string name)
    {
        var items = new List<CatalogItem>();
        foreach (var line in File.ReadAllLines(Fixture(name)).Skip(1))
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

    private static string StatusHandle(LsfDocument globals, string entityId)
    {
        var found = globals.FindFactoryItem(entityId);
        if (found == null) return "";
        foreach (var node in Walk(found.Value.Item))
        {
            if (node.Name != "StatusMeta") continue;
            var handle = globals.FindAttribute(node, "Handle");
            if (handle is { Value.Length: 16 }) return Convert.ToHexString(handle.Value);
        }
        return "";
    }

    private static IEnumerable<LsfNode> Walk(LsfNode node)
    {
        yield return node;
        foreach (var child in node.Children)
        foreach (var nested in Walk(child))
            yield return nested;
    }

    private static string Fixture(string name)
    {
        string beside = Path.Combine(AppContext.BaseDirectory, "Fixtures", name);
        if (File.Exists(beside)) return beside;
        throw new FileNotFoundException("Missing test fixture " + name);
    }

    private static (LsfDocument Globals, NewAgeBlob Blob) Read(string path)
    {
        var package = LspkPackage.Read(path);
        var globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
        return (globals, NewAgeBlob.FromGlobals(globals));
    }
}
