using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

public class V35ItemExpansionTests
{
    private const string Nautiloid = SampleSaves.NautiloidPath;

    [Fact, Trait("Category", "Core")]
    public void Verified_templates_resolve_to_their_built_in_donor_shape()
    {
        var rows = LoadUnlockRows();
        Assert.Equal(192, rows.Count(row => row.Batch == "normal"));
        Assert.Equal(169, rows.Count(row => row.Batch == "quest"));

        foreach (var row in rows)
        {
            if (ItemShapeData.IsRefused(row.Item.Template))
            {
                Assert.Equal("unverified", ItemKind.Of(row.Item));
                continue;
            }
            string kind = ItemKind.Of(row.Item);
            Assert.Equal(row.Kind, kind);
            Assert.NotNull(ItemLibrary.Find(kind));
        }

        foreach (var stats in new[]
        {
            "ALCH_Extract_Balsam", "MAG_Duergar_Sword_KingsKnife", "WPN_Salami", "WPN_Scalpel",
            "WPN_Sling", "ARM_Underwear_A_Body", "OBJ_Wand", "WPN_Dart"
        })
        {
            var match = rows.FirstOrDefault(row => row.Item.Stats.Equals(stats, StringComparison.OrdinalIgnoreCase)
                || row.Item.Stats.Contains(stats, StringComparison.OrdinalIgnoreCase));
            if (match.Item == null) continue;
            Assert.StartsWith("verified-", ItemKind.Of(match.Item));
        }

        Assert.Equal("container", ItemKind.Of(new CatalogItem
        {
            Stats = "OBJ_Bag_AlchemyPouch",
            Template = "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee",
            DisplayName = "Alchemy Pouch",
            Stackable = false,
            FromGame = true,
            InventoryType = true
        }));
        Assert.Equal("unverified", ItemKind.Of(Item("9c3fcbb2-d080-49bd-b88a-4bf48a4080a8", "OBJ_BodyPart_Generic_Torso", "Clown's Severed Pelvis")));
    }

    [Fact, Trait("Category", "Release")]
    public void Adding_every_verified_unlock_on_the_clean_nautiloid_save_passes_integrity_checks()
    {
        Assert.True(File.Exists(Nautiloid), "The clean nautiloid save is required for the v35 unlock test.");
        var rows = LoadUnlockRows()
            .Where(row => !ItemShapeData.IsRefused(row.Item.Template) && !ItemCatalogFilter.IsExcluded(row.Item))
            .ToList();
        Assert.Equal(177, rows.Count(row => row.Batch == "normal"));
        Assert.Equal(169, rows.Count(row => row.Batch == "quest"));

        var save = Read(Nautiloid);
        var before = SaveIntegrity.Capture(save.Blob);
        string hero = new SaveService().Load(Nautiloid).Characters.First(character => character.InParty).EntityId;
        ItemLibrary.LibraryOnly = true;
        try
        {
            var batch = rows.Select(row => (row.Item, 1)).ToList();
            var added = ItemAdder.AddBatch(save.Globals, save.Blob, hero, batch);
            Assert.Equal(346, added.Count);
            SaveIntegrity.Verify(before, save.Globals, save.Blob, null);
            save.Blob.VerifyPackedHeapPointers();
            save.Blob.VerifyEntityLayout();
            foreach (string id in added)
            {
                Assert.True(save.Blob.EntityIndex.TryGetValue(id, out int entity));
                Assert.True(save.Blob.TryOwnerRow("game.inventory.v0.MemberComponent", entity, out _));
            }

            var key = rows.First(row => row.Kind == "verified-shape-01" && row.Item.Template.Equals("17f6e173-e58e-4e25-81c2-783ca3ca98df", StringComparison.OrdinalIgnoreCase));
            int keyEntity = save.Blob.EntityIndex[added[rows.IndexOf(key)]];
            Assert.True(save.Blob.TryOwnerRow("game.lock.v0.KeyComponent", keyEntity, out int keyRow));
            Assert.Equal(41u, save.Blob.ReadU32("game.lock.v0.KeyComponent", keyRow, 8));
        }
        finally
        {
            ItemLibrary.LibraryOnly = false;
        }
    }

    [Fact, Trait("Category", "Core")]
    public void The_unspawned_pelvis_and_toll_collector_arm_stay_refused()
    {
        Assert.True(File.Exists(Nautiloid));
        var save = Read(Nautiloid);
        string hero = new SaveService().Load(Nautiloid).Characters.First(character => character.InParty).EntityId;
        var walnut = new CatalogItem
        {
            Stats = "OBJ_GenericLootItem",
            Template = "8b910e28-a3e7-4e95-a766-b8c1eb8bf6f2",
            DisplayName = "Magical Walnut",
            Stackable = false,
            FromGame = true
        };
        var ribcage = new CatalogItem
        {
            Stats = "OBJ_Skull",
            Template = "254096e8-fb58-46e4-9d85-29a8f92f78e6",
            DisplayName = "Ribcage",
            Stackable = false,
            FromGame = true
        };
        var pelvis = Item("9c3fcbb2-d080-49bd-b88a-4bf48a4080a8", "OBJ_BodyPart_Generic_Torso", "Clown's Severed Pelvis");
        var toll = Item("def9e410-c2a3-4132-a38c-f7dc436679ad", "TWN_TollCollector_ArmorPart_Arm_L", "Toll Collector Arm");
        Assert.Equal("container", ItemKind.Of(walnut));
        Assert.NotEqual("container", ItemKind.Of(ribcage));
        Assert.Throws<SaveFormatException>(() => ItemAdder.EnsureCanAdd(save.Globals, save.Blob, pelvis));
        Assert.Throws<SaveFormatException>(() => ItemAdder.EnsureCanAdd(save.Globals, save.Blob, toll));
        Assert.Throws<SaveFormatException>(() => ItemAdder.Add(save.Globals, save.Blob, hero, pelvis, 1));
    }

    private static CatalogItem Item(string template, string stats, string name) => new()
    {
        Template = template,
        Stats = stats,
        DisplayName = name,
        Stackable = false,
        FromGame = true
    };

    private static List<(string Batch, string Kind, CatalogItem Item)> LoadUnlockRows()
    {
        var rows = new List<(string Batch, string Kind, CatalogItem Item)>();
        string fixture = Path.Combine(AppContext.BaseDirectory, "Fixtures", "V35Unlocks.txt");
        foreach (var line in File.ReadAllLines(fixture).Skip(1))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var parts = line.Split('\t');
            rows.Add((parts[0], parts[4], new CatalogItem
            {
                Template = parts[1],
                Stats = parts[2],
                DisplayName = parts[3],
                Stackable = false,
                FromGame = true
            }));
        }
        return rows;
    }

    private static (LsfDocument Globals, NewAgeBlob Blob) Read(string path)
    {
        var package = LspkPackage.Read(path);
        var globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
        return (globals, NewAgeBlob.FromGlobals(globals));
    }
}
