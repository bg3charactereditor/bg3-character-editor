using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

public class FreshSaveAddTests
{
    private const string FreshOriginal = "/tmp/shield-compare/fresh/fresh-original.lsv";
    private const string NautiloidAfter = "/tmp/shield-compare/nautiloid-library/nautiloid-library-after.lsv";
    private const string Edited9Hang = "/tmp/shield-compare/v24-hang/nautiloid-v24-edited9-hang75.lsv";

    [Fact, Trait("Category", "Core")]
    public void The_nautiloid_pair_captures_every_library_kind()
    {
        if (!File.Exists(FreshOriginal) || !File.Exists(NautiloidAfter)) return;

        var document = ItemLibrary.Capture(FreshOriginal, NautiloidAfter);
        ItemLibrary.FillMissingTemplates(document, NautiloidAfter, CaptureTemplates());
        ItemLibrary.RequireNoIdentity(document);

        var kinds = document.Records.Select(record => record.Kind).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Equal(55, kinds.Count);
        Assert.Contains("weapon-battleaxe", kinds);
        Assert.Contains("weapon-greataxe", kinds);
        Assert.Contains("weapon-longbow", kinds);
        Assert.Contains("container", kinds);
        Assert.Contains("gold", kinds);

        foreach (var item in LoadCaptureItems())
        {
            string kind = ItemKind.Of(item);
            Assert.Contains(kind, kinds);
            Assert.NotNull(ItemLibrary.Find(kind));
        }
    }

    [Fact, Trait("Category", "Core")]
    public void Library_records_add_all_57_kinds_on_the_fresh_save_without_a_same_kind_donor()
    {
        if (!File.Exists(FreshOriginal) || !File.Exists(NautiloidAfter)) return;
        AddAll(LoadCaptureItems(), libraryOnly: true, expectLibrary: true);
    }

    [Fact, Trait("Category", "Release")]
    public void The_fresh_save_accepts_a_full_57_kind_stress_add()
    {
        if (!File.Exists(FreshOriginal) || !File.Exists(NautiloidAfter)) return;
        AddAll(LoadCaptureItems(), libraryOnly: false, expectLibrary: false);
    }

    [Fact, Trait("Category", "Release")]
    public void The_fresh_save_accepts_the_43_companion_best_items()
    {
        if (!File.Exists(FreshOriginal)) return;
        var items = LoadCompanions();
        Assert.Equal(43, items.Count);
        Assert.Contains(items, item => item.Stats == "MAG_StrongString_Longbow");
        Assert.Equal("weapon-longbow", ItemKind.Of(items.Single(item => item.Stats == "MAG_StrongString_Longbow")));
        AddAll(items, libraryOnly: false, expectLibrary: false);
    }

    [Fact, Trait("Category", "Release")]
    public void The_fresh_save_accepts_the_98_deduplicated_capture_and_companion_items()
    {
        if (!File.Exists(FreshOriginal) || !File.Exists(NautiloidAfter)) return;
        var items = LoadCaptureItems()
            .Concat(LoadCompanions())
            .GroupBy(item => item.Stats, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToList();
        Assert.Equal(98, items.Count);
        Assert.Contains(items, item => item.Stats == "OBJ_Backpack");
        Assert.Contains(items, item => item.Stats == "MAG_StrongString_Longbow");
        AddAll(items, libraryOnly: false, expectLibrary: false);
    }

    [Fact, Trait("Category", "Core")]
    public void The_game_made_nautiloid_saves_keep_each_bag_on_its_own_inventory()
    {
        if (!File.Exists(FreshOriginal) || !File.Exists(NautiloidAfter)) return;
        AssertOwnedInventories(FreshOriginal);
        AssertOwnedInventories(NautiloidAfter);

        var original = Read(FreshOriginal);
        var after = Read(NautiloidAfter);
        var beforeIds = original.Blob.Entities.Select(id => id.ToText()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var spawned = ItemAdder.ReadFactoryItems(after.Globals)
            .Where(item => !beforeIds.Contains(item.EntityId) && item.Stats == "OBJ_Backpack")
            .ToList();
        Assert.Single(spawned);
        AssertBagInventory(after.Blob, spawned[0].EntityId, beforeIds, expectEmpty: true);
        Assert.Equal(
            original.Blob.Require("game.inventory.v1.ContainerComponent").RowCount + 1,
            after.Blob.Require("game.inventory.v1.ContainerComponent").RowCount);
    }

    [Fact, Trait("Category", "Core")]
    public void The_edited_9_hang_save_is_refused_for_a_shared_bag_inventory()
    {
        if (!File.Exists(FreshOriginal) || !File.Exists(Edited9Hang)) return;
        var hang = Read(Edited9Hang);
        var error = Assert.Throws<SaveFormatException>(() => InventoryGuard.RequireOwnedInventories(hang.Blob));
        Assert.Contains("share the same inventory", error.Message, StringComparison.OrdinalIgnoreCase);

        var verify = Assert.Throws<SaveFormatException>(() => SaveIntegrity.VerifyFiles(FreshOriginal, Edited9Hang));
        Assert.Contains("so the save was not kept", verify.Message, StringComparison.OrdinalIgnoreCase);

        var original = Read(FreshOriginal);
        var beforeIds = original.Blob.Entities.Select(id => id.ToText()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var added = ItemAdder.ReadFactoryItems(hang.Globals).Single(item => !beforeIds.Contains(item.EntityId) && item.Stats == "OBJ_Backpack");
        hang.Blob.EntityIndex.TryGetValue(added.EntityId, out int entity);
        int ownerRow = hang.Blob.OwnerRow("game.inventory.v0.OwnerComponent", entity);
        ulong primary = hang.Blob.ReadU64("game.inventory.v0.OwnerComponent", ownerRow, 16);
        string inventory = new LarianGuid(hang.Blob.ReadData(primary, 16).ToArray()).ToText();
        Assert.Contains(inventory, beforeIds);
        Assert.Equal(
            original.Blob.Require("game.inventory.v1.ContainerComponent").RowCount,
            hang.Blob.Require("game.inventory.v1.ContainerComponent").RowCount);
    }

    [Fact, Trait("Category", "Core")]
    public void Adding_a_backpack_creates_its_own_empty_inventory()
    {
        if (!File.Exists(FreshOriginal)) return;
        AssertBackpackAdd(libraryOnly: false);
        AssertBackpackAdd(libraryOnly: true);
    }

    [Fact, Trait("Category", "Core")]
    public void Adding_other_containers_gives_each_one_its_own_empty_inventory()
    {
        if (!File.Exists(FreshOriginal)) return;
        var package = LspkPackage.Read(FreshOriginal);
        var globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
        var blob = NewAgeBlob.FromGlobals(globals);
        var snapshot = SaveIntegrity.Capture(blob);
        int beforeInventories = blob.Require("game.inventory.v1.ContainerComponent").RowCount;
        var hero = new SaveService().Load(FreshOriginal).Characters.First(character => character.InParty);
        var wanted = new[]
        {
            "OBJ_Backpack_CampSupplies",
            "OBJ_Bag_AlchemyPouch",
            "OBJ_Keychain",
            "OBJ_GenericLootItem"
        };

        var added = new List<(string Stats, string Id, string DonorInventory, int DonorSlots, string ItemFlag)>();
        foreach (string stats in wanted)
        {
            var source = ItemAdder.ReadFactoryItems(globals).First(item => item.Stats == stats
                && blob.EntityIndex.TryGetValue(item.EntityId, out int entity)
                && blob.TryOwnerRow("game.inventory.v0.OwnerComponent", entity, out _));
            int sourceEntity = blob.EntityIndex[source.EntityId];
            string donorInventory = blob.TryOwnerRow("game.inventory.v0.MemberComponent", sourceEntity, out _)
                ? BagInventory(blob, source.EntityId)
                : "";
            int donorSlots = donorInventory.Length == 0 ? -1 : SlotCount(blob, donorInventory);
            string flag = Convert.ToHexString(blob.Row("game.item.v0.ItemComponent", blob.OwnerRow("game.item.v0.ItemComponent", sourceEntity)));
            string id = ItemAdder.Add(globals, blob, hero.EntityId, new CatalogItem
            {
                Stats = source.Stats,
                Template = source.Template,
                DisplayName = source.Stats,
                Icon = ItemLibrary.ReadIcon(blob, sourceEntity),
                Stackable = false,
                FromGame = true,
                InventoryType = true
            }, 1);
            Assert.NotEqual("library", ItemAdder.LastPattern);
            if (ItemAdder.LastPattern == "exact donor")
                added.Add((stats, id, donorInventory, donorSlots, flag));
            else
                added.Add((stats, id, donorInventory, donorSlots, ""));
        }

        blob.RefreshChecksum();
        blob.PackToGameLayout();
        blob.VerifyGameLayout();
        InventoryGuard.Validate(blob);
        SaveIntegrity.Verify(snapshot, globals, blob, null);

        Assert.Equal(beforeInventories + added.Count, blob.Require("game.inventory.v1.ContainerComponent").RowCount);
        foreach (var item in added)
        {
            AssertBagInventory(blob, item.Id, snapshot.Entities, expectEmpty: true);
            int entity = blob.EntityIndex[item.Id];
            string written = Convert.ToHexString(blob.Row("game.item.v0.ItemComponent", blob.OwnerRow("game.item.v0.ItemComponent", entity)));
            if (item.ItemFlag.Length > 0)
                Assert.Equal(item.ItemFlag, written);
            Assert.NotEqual("32", written);
            if (item.DonorInventory.Length == 0) continue;
            Assert.NotEqual(item.DonorInventory, BagInventory(blob, item.Id));
            Assert.Equal(item.DonorSlots, SlotCount(blob, item.DonorInventory));
        }
    }

    [Fact, Trait("Category", "Core")]
    public void Alchemy_pouch_keeps_the_stats_name_already_stored_for_its_template()
    {
        if (!File.Exists(FreshOriginal)) return;
        var package = LspkPackage.Read(FreshOriginal);
        var globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
        var blob = NewAgeBlob.FromGlobals(globals);
        var snapshot = SaveIntegrity.Capture(blob);
        var hero = new SaveService().Load(FreshOriginal).Characters.First(character => character.InParty);
        const string template = "b7543ff4-5010-4c01-9bcd-4da1047aebfc";
        string savedStats = ItemAdder.ReadFactoryItems(globals)
            .First(item => item.Template.Equals(template, StringComparison.OrdinalIgnoreCase)).Stats;
        Assert.Equal("OBJ_Bag_AlchemyPouch", savedStats);

        string added = ItemAdder.Add(globals, blob, hero.EntityId, new CatalogItem
        {
            Stats = "OBJ_GenericLootItem",
            Template = template,
            DisplayName = "Alchemy Pouch",
            Stackable = false,
            FromGame = true,
            InventoryType = true
        }, 1);

        blob.RefreshChecksum();
        blob.PackToGameLayout();
        blob.VerifyGameLayout();
        InventoryGuard.Validate(blob);
        InventoryGuard.RequireOwnedInventories(blob);
        SaveIntegrity.Verify(snapshot, globals, blob, null);

        var factory = ItemAdder.ReadFactoryItems(globals).Single(item => item.EntityId == added);
        Assert.Equal("OBJ_Bag_AlchemyPouch", factory.Stats);
        Assert.Equal(template, factory.Template, ignoreCase: true);
        AssertBagInventory(blob, added, snapshot.Entities, expectEmpty: true);
    }

    [Fact, Trait("Category", "Core")]
    public void Inherited_stats_containers_add_with_their_own_inventories()
    {
        if (!File.Exists(FreshOriginal)) return;
        var package = LspkPackage.Read(FreshOriginal);
        var globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
        var blob = NewAgeBlob.FromGlobals(globals);
        var snapshot = SaveIntegrity.Capture(blob);
        var hero = new SaveService().Load(FreshOriginal).Characters.First(character => character.InParty);
        var items = new[]
        {
            new CatalogItem
            {
                Stats = "OBJ_GenericLootItem",
                Template = "b7543ff4-5010-4c01-9bcd-4da1047aebfc",
                DisplayName = "Alchemy Pouch",
                Stackable = false,
                FromGame = true,
                InventoryType = true
            },
            new CatalogItem
            {
                Stats = "OBJ_GenericLootItem",
                Template = "2e40240b-77d3-400b-bd6a-caff66a85833",
                DisplayName = "Leather Pouch",
                Stackable = false,
                FromGame = true,
                InventoryType = true
            }
        };

        var ids = ItemAdder.AddBatch(globals, blob, hero.EntityId, items.Select(item => (item, 1)).ToList());
        blob.VerifyGameLayout();
        InventoryGuard.Validate(blob);
        InventoryGuard.RequireOwnedInventories(blob);
        SaveIntegrity.Verify(snapshot, globals, blob, null);

        Assert.Equal(2, ids.Count);
        var alchemy = ItemAdder.ReadFactoryItems(globals).Single(item => item.EntityId == ids[0]);
        var leather = ItemAdder.ReadFactoryItems(globals).Single(item => item.EntityId == ids[1]);
        Assert.Equal("OBJ_Bag_AlchemyPouch", alchemy.Stats);
        Assert.Equal("OBJ_GenericLootItem", leather.Stats);
        AssertBagInventory(blob, ids[0], snapshot.Entities, expectEmpty: true);
        AssertBagInventory(blob, ids[1], snapshot.Entities, expectEmpty: true);
    }

    [Fact, Trait("Category", "Core")]
    public void Copied_items_keep_their_own_icon_records()
    {
        if (!File.Exists(FreshOriginal)) return;
        var hero = new SaveService().Load(FreshOriginal).Characters.First(character => character.InParty);
        var opened = OpenFresh();
        int iconsBefore = opened.Blob.Require("game.icons.v1.Icon").RowCount;
        var potion = ItemAdder.ReadFactoryItems(opened.Globals).First(item => item.Stats == "OBJ_Potion_Healing");
        var gold = ItemAdder.ReadFactoryItems(opened.Globals).First(item => item.Template.StartsWith("1c3c9c74", StringComparison.OrdinalIgnoreCase));
        var items = new List<(CatalogItem Item, int Amount)>
        {
            (new CatalogItem
            {
                Stats = potion.Stats,
                Template = potion.Template,
                DisplayName = "Potion of Healing",
                Stackable = true,
                FromGame = true,
                Icon = ItemLibrary.ReadIcon(opened.Blob, opened.Blob.EntityIndex[potion.EntityId])
            }, 1),
            (new CatalogItem
            {
                Stats = gold.Stats,
                Template = gold.Template,
                DisplayName = "Gold",
                Stackable = true,
                FromGame = true,
                Icon = ItemLibrary.ReadIcon(opened.Blob, opened.Blob.EntityIndex[gold.EntityId])
            }, 1),
            (new CatalogItem
            {
                Stats = "OBJ_GenericLootItem",
                Template = "b7543ff4-5010-4c01-9bcd-4da1047aebfc",
                DisplayName = "Alchemy Pouch",
                Stackable = false,
                FromGame = true,
                InventoryType = true
            }, 1),
            (new CatalogItem
            {
                Stats = "OBJ_Keychain",
                Template = "ee329627-dbee-405f-b9a6-b260de9ad34c",
                DisplayName = "Keychain",
                Stackable = false,
                FromGame = true,
                InventoryType = true
            }, 1)
        };

        var ids = ItemAdder.AddBatch(opened.Globals, opened.Blob, hero.EntityId, items);
        opened.Blob.VerifyGameLayout();
        InventoryGuard.Validate(opened.Blob);
        Assert.Empty(NewAgeAudit.Validate(opened.Blob));
        Assert.Equal(4, ids.Count);
        Assert.True(opened.Blob.Require("game.icons.v1.Icon").RowCount > iconsBefore);

        var potionId = ids[0];
        var goldId = ids[1];
        AssertOwnIconSpan(opened.Blob, potion.EntityId, potionId);
        AssertOwnIconSpan(opened.Blob, gold.EntityId, goldId);
        ulong goldBegin = IconBegin(opened.Blob, goldId);
        ulong goldEnd = opened.Blob.ReadU64("game.icons.v2.Component", opened.Blob.OwnerRow("game.icons.v2.Component", opened.Blob.EntityIndex[goldId]), 8);
        Assert.Equal(48UL, goldEnd - goldBegin);
    }

    [Fact, Trait("Category", "Core")]
    public void AddBatch_writes_the_same_items_as_single_adds()
    {
        if (!File.Exists(FreshOriginal)) return;
        var hero = new SaveService().Load(FreshOriginal).Characters.First(character => character.InParty);
        var potionSource = LoadPotion();
        var batchItems = new List<(CatalogItem Item, int Amount)>
        {
            (potionSource, 1),
            (new CatalogItem
            {
                Stats = "OBJ_GenericLootItem",
                Template = "b7543ff4-5010-4c01-9bcd-4da1047aebfc",
                DisplayName = "Alchemy Pouch",
                Stackable = false,
                FromGame = true,
                InventoryType = true
            }, 1),
            (new CatalogItem
            {
                Stats = "OBJ_Keychain",
                Template = "ee329627-dbee-405f-b9a6-b260de9ad34c",
                DisplayName = "Keychain",
                Stackable = false,
                FromGame = true,
                InventoryType = true
            }, 1)
        };

        var single = OpenFresh();
        var singleIds = new List<string>();
        foreach (var (item, amount) in batchItems)
            singleIds.Add(ItemAdder.Add(single.Globals, single.Blob, hero.EntityId, item, amount));
        single.Blob.PackToGameLayout();

        var batch = OpenFresh();
        var batchIds = ItemAdder.AddBatch(batch.Globals, batch.Blob, hero.EntityId, batchItems);
        batch.Blob.VerifyGameLayout();

        Assert.Equal(singleIds.Count, batchIds.Count);
        for (int i = 0; i < singleIds.Count; i++)
        {
            var left = ItemAdder.ReadFactoryItems(single.Globals).Single(item => item.EntityId == singleIds[i]);
            var right = ItemAdder.ReadFactoryItems(batch.Globals).Single(item => item.EntityId == batchIds[i]);
            Assert.Equal(left.Stats, right.Stats);
            Assert.Equal(left.Template, right.Template, ignoreCase: true);
            AssertBagOrMember(single.Blob, singleIds[i]);
            AssertBagOrMember(batch.Blob, batchIds[i]);
        }
        Assert.Equal(
            single.Blob.Require("game.inventory.v1.ContainerComponent").RowCount,
            batch.Blob.Require("game.inventory.v1.ContainerComponent").RowCount);
    }

    private static CatalogItem LoadPotion()
    {
        var opened = OpenFresh();
        var potion = ItemAdder.ReadFactoryItems(opened.Globals).First(item => item.Stats == "OBJ_Potion_Healing");
        return new CatalogItem
        {
            Stats = potion.Stats,
            Template = potion.Template,
            DisplayName = "Potion of Healing",
            Stackable = true,
            FromGame = true
        };
    }

    private static (LsfDocument Globals, NewAgeBlob Blob) OpenFresh()
    {
        var package = LspkPackage.Read(FreshOriginal);
        var globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
        return (globals, NewAgeBlob.FromGlobals(globals));
    }

    private static void AssertBagOrMember(NewAgeBlob blob, string entityId)
    {
        int entity = blob.EntityIndex[entityId];
        Assert.True(blob.TryOwnerRow("game.inventory.v0.MemberComponent", entity, out _));
    }

    private static ulong IconBegin(NewAgeBlob blob, string entityId)
    {
        int entity = blob.EntityIndex[entityId];
        int row = blob.OwnerRow("game.icons.v2.Component", entity);
        return blob.ReadU64("game.icons.v2.Component", row, 0);
    }

    private static void AssertOwnIconSpan(NewAgeBlob blob, string donorId, string addedId)
    {
        ulong donor = IconBegin(blob, donorId);
        ulong added = IconBegin(blob, addedId);
        Assert.NotEqual(donor, added);
        int users = 0;
        var icons = blob.Require("game.icons.v2.Component");
        for (int row = 0; row < icons.RowCount; row++)
        {
            if (blob.ReadU64(icons.Name, row, 0) == added) users++;
        }
        Assert.Equal(1, users);
    }

    private static void AddAll(List<CatalogItem> items, bool libraryOnly, bool expectLibrary)
    {
        var package = LspkPackage.Read(FreshOriginal);
        var globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
        var blob = NewAgeBlob.FromGlobals(globals);
        var snapshot = SaveIntegrity.Capture(blob);
        var beforeRefs = blob.IdentifierReferenceRows();
        int beforeEntities = blob.Entities.Count;
        var hero = new SaveService().Load(FreshOriginal).Characters.First(character => character.InParty);

        ItemLibrary.LibraryOnly = libraryOnly;
        try
        {
            foreach (var item in items)
            {
                string kind = ItemKind.Of(item);
                Assert.NotNull(ItemLibrary.Find(kind));
                string added = ItemAdder.Add(globals, blob, hero.EntityId, item, 1);
                if (expectLibrary || item.Stats == "OBJ_Backpack")
                    Assert.Equal("library", ItemAdder.LastPattern);
                Assert.True(blob.EntityIndex.ContainsKey(added), item.Stats + " was not kept.");
                var factory = ItemAdder.ReadFactoryItems(globals).Single(entry => entry.EntityId == added);
                Assert.Equal(item.Stats, factory.Stats);
                Assert.Equal(item.Template, factory.Template, ignoreCase: true);
            }
        }
        finally
        {
            ItemLibrary.LibraryOnly = false;
        }

        blob.RefreshChecksum();
        blob.PackToGameLayout();
        blob.VerifyGameLayout();
        InventoryGuard.Validate(blob);
        InventoryGuard.RequireOwnedInventories(blob);
        SaveIntegrity.Verify(snapshot, globals, blob, null);

        var beforeIds = snapshot.Entities;
        foreach (var created in ItemAdder.ReadFactoryItems(globals).Where(item => !beforeIds.Contains(item.EntityId)))
        {
            if (!blob.EntityIndex.TryGetValue(created.EntityId, out int entity)) continue;
            if (!blob.TryOwnerRow("game.inventory.v0.OwnerComponent", entity, out _)) continue;
            AssertBagInventory(blob, created.EntityId, beforeIds, expectEmpty: true);
        }

        var afterRefs = blob.IdentifierReferenceRows();
        int addedCount = blob.Entities.Count - beforeEntities;
        foreach (var pair in beforeRefs)
        {
            Assert.True(afterRefs.TryGetValue(pair.Key, out var now), "missing " + pair.Key);
            Assert.Equal(pair.Value.Guid, now.Guid, ignoreCase: true);
            int expected = pair.Value.Row < beforeEntities ? pair.Value.Row : pair.Value.Row + addedCount;
            Assert.Equal(expected, now.Row);
        }
    }

    private static void AssertBackpackAdd(bool libraryOnly)
    {
        var package = LspkPackage.Read(FreshOriginal);
        var globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
        var blob = NewAgeBlob.FromGlobals(globals);
        var snapshot = SaveIntegrity.Capture(blob);
        var beforeRefs = blob.IdentifierReferenceRows();
        int beforeEntities = blob.Entities.Count;
        int beforeInventories = blob.Require("game.inventory.v1.ContainerComponent").RowCount;
        string donorInventory = BagInventory(blob, "4b58b58f-8f8d-1d66-57e6-3a9430dd8e03");
        int donorSlots = SlotCount(blob, donorInventory);
        var hero = new SaveService().Load(FreshOriginal).Characters.First(character => character.InParty);
        var backpack = LoadCaptureItems().Single(item => item.Stats == "OBJ_Backpack");

        ItemLibrary.LibraryOnly = libraryOnly;
        string added;
        try
        {
            added = ItemAdder.Add(globals, blob, hero.EntityId, backpack, 1);
        }
        finally
        {
            ItemLibrary.LibraryOnly = false;
        }

        blob.RefreshChecksum();
        blob.PackToGameLayout();
        blob.VerifyGameLayout();
        InventoryGuard.Validate(blob);
        SaveIntegrity.Verify(snapshot, globals, blob, null);

        Assert.Equal("library", ItemAdder.LastPattern);
        AssertBackpackMatchesGameMade(blob, added);
        Assert.Equal(beforeInventories + 1, blob.Require("game.inventory.v1.ContainerComponent").RowCount);
        Assert.Equal(beforeEntities + 2, blob.Entities.Count);
        AssertBagInventory(blob, added, snapshot.Entities, expectEmpty: true);
        Assert.NotEqual(donorInventory, BagInventory(blob, added));
        Assert.Equal(donorSlots, SlotCount(blob, donorInventory));

        var afterRefs = blob.IdentifierReferenceRows();
        int addedCount = blob.Entities.Count - beforeEntities;
        foreach (var pair in beforeRefs)
        {
            Assert.True(afterRefs.TryGetValue(pair.Key, out var now), "missing " + pair.Key);
            Assert.Equal(pair.Value.Guid, now.Guid, ignoreCase: true);
            int expected = pair.Value.Row < beforeEntities ? pair.Value.Row : pair.Value.Row + addedCount;
            Assert.Equal(expected, now.Row);
        }
    }

    private static void AssertBackpackMatchesGameMade(NewAgeBlob blob, string added)
    {
        if (!File.Exists(NautiloidAfter)) return;
        var after = Read(NautiloidAfter);
        var original = Read(FreshOriginal);
        var beforeIds = original.Blob.Entities.Select(id => id.ToText()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string gameMade = ItemAdder.ReadFactoryItems(after.Globals)
            .Single(item => !beforeIds.Contains(item.EntityId) && item.Stats == "OBJ_Backpack")
            .EntityId;

        Assert.True(blob.EntityIndex.TryGetValue(added, out int created));
        Assert.True(after.Blob.EntityIndex.TryGetValue(gameMade, out int pattern));
        Assert.Equal(ComponentNames(after.Blob, pattern), ComponentNames(blob, created));
        Assert.Equal(ItemLibrary.ReadIcon(after.Blob, pattern), ItemLibrary.ReadIcon(blob, created));
        foreach (var flag in ItemLibrary.Find("container")!.Flags)
        {
            Assert.True(blob.TryOwnerRow(flag.Key, created, out int row), flag.Key);
            Assert.Equal(flag.Value, Convert.ToHexString(blob.Row(flag.Key, row)));
            Assert.True(after.Blob.TryOwnerRow(flag.Key, pattern, out int gameRow), flag.Key);
            Assert.Equal(flag.Value, Convert.ToHexString(after.Blob.Row(flag.Key, gameRow)));
        }

        string inventory = BagInventory(blob, added);
        string gameInventory = BagInventory(after.Blob, gameMade);
        Assert.Equal(ComponentNames(after.Blob, after.Blob.EntityIndex[gameInventory]), ComponentNames(blob, blob.EntityIndex[inventory]));
        Assert.Equal(0, SlotCount(blob, inventory));
        Assert.Equal(0, SlotCount(after.Blob, gameInventory));
        Assert.Equal(
            Convert.ToHexString(after.Blob.Row("game.inventory.v1.ContainerComponent", after.Blob.OwnerRow("game.inventory.v1.ContainerComponent", after.Blob.EntityIndex[gameInventory]))),
            Convert.ToHexString(blob.Row("game.inventory.v1.ContainerComponent", blob.OwnerRow("game.inventory.v1.ContainerComponent", blob.EntityIndex[inventory]))));
        int createdData = blob.OwnerRow("game.inventory.v1.ContainerDataComponent", blob.EntityIndex[inventory]);
        int gameData = after.Blob.OwnerRow("game.inventory.v1.ContainerDataComponent", after.Blob.EntityIndex[gameInventory]);
        Assert.Equal(0, BinaryUtil.U16(blob.Row("game.inventory.v1.ContainerDataComponent", createdData), 0));
        Assert.Equal(0u, BinaryUtil.U32(blob.Row("game.inventory.v1.ContainerDataComponent", createdData), 4));
        Assert.Equal(0, BinaryUtil.U16(after.Blob.Row("game.inventory.v1.ContainerDataComponent", gameData), 0));
        Assert.Equal(0u, BinaryUtil.U32(after.Blob.Row("game.inventory.v1.ContainerDataComponent", gameData), 4));
        Assert.Equal("0000000000000000", InventoryDataBytes(blob, inventory));
        Assert.Equal("0000000000000000", InventoryDataBytes(after.Blob, gameInventory));
        int createdType = blob.OwnerRow("game.inventory.v1.IsOwnedComponent", blob.EntityIndex[inventory]);
        int gameType = after.Blob.OwnerRow("game.inventory.v1.IsOwnedComponent", after.Blob.EntityIndex[gameInventory]);
        Assert.Equal(
            Convert.ToHexString(after.Blob.Row("game.inventory.v3.Type", gameType)),
            Convert.ToHexString(blob.Row("game.inventory.v3.Type", createdType)));
    }

    private static HashSet<string> ComponentNames(NewAgeBlob blob, int entity)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var table in blob.Tables)
        {
            if (table.Owners == null) continue;
            if (Array.IndexOf(table.Owners, entity) >= 0)
                names.Add(table.Name);
        }
        return names;
    }

    private static string InventoryDataBytes(NewAgeBlob blob, string inventory)
    {
        int entity = blob.EntityIndex[inventory];
        int row = blob.OwnerRow("game.inventory.v4.DataComponent", entity);
        ulong pointer = blob.ReadU64("game.inventory.v4.DataComponent", row, 0);
        return Convert.ToHexString(blob.ReadData(pointer, 8));
    }

    private static void AssertOwnedInventories(string path)
    {
        var save = Read(path);
        InventoryGuard.RequireOwnedInventories(save.Blob);
        InventoryGuard.RequireInventoryTablesAligned(save.Blob);
        InventoryGuard.Validate(save.Blob);
    }

    private static void AssertBagInventory(NewAgeBlob blob, string bagId, HashSet<string> beforeIds, bool expectEmpty)
    {
        string inventory = BagInventory(blob, bagId);
        Assert.DoesNotContain(inventory, beforeIds);
        Assert.True(blob.EntityIndex.TryGetValue(inventory, out int inventoryEntity));
        int ownedRow = blob.OwnerRow("game.inventory.v1.IsOwnedComponent", inventoryEntity);
        string named = new LarianGuid(blob.ReadData(blob.ReadU64("game.inventory.v1.IsOwnedComponent", ownedRow, 0), 16).ToArray()).ToText();
        Assert.Equal(bagId, named, ignoreCase: true);
        int saveRow = blob.OwnerRow("game.v0.SaveWithComponent", inventoryEntity);
        string saved = new LarianGuid(blob.ReadData(blob.ReadU64("game.v0.SaveWithComponent", saveRow, 0), 16).ToArray()).ToText();
        Assert.Equal(bagId, saved, ignoreCase: true);
        if (expectEmpty)
        {
            Assert.Equal(0, SlotCount(blob, inventory));
            int containerRow = blob.OwnerRow("game.inventory.v1.ContainerComponent", inventoryEntity);
            Assert.Equal("FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF", Convert.ToHexString(blob.Row("game.inventory.v1.ContainerComponent", containerRow)));
        }
    }

    private static string BagInventory(NewAgeBlob blob, string bagId)
    {
        Assert.True(blob.EntityIndex.TryGetValue(bagId, out int entity));
        int row = blob.OwnerRow("game.inventory.v0.OwnerComponent", entity);
        ulong primary = blob.ReadU64("game.inventory.v0.OwnerComponent", row, 16);
        return new LarianGuid(blob.ReadData(primary, 16).ToArray()).ToText();
    }

    private static int SlotCount(NewAgeBlob blob, string inventory)
    {
        Assert.True(blob.EntityIndex.TryGetValue(inventory, out int entity));
        int row = blob.OwnerRow("game.inventory.v1.ContainerComponent", entity);
        var container = blob.Row("game.inventory.v1.ContainerComponent", row);
        ulong begin = BinaryUtil.U64(container, 0);
        ulong end = BinaryUtil.U64(container, 8);
        if (begin == ulong.MaxValue || end <= begin) return 0;
        return (int)((end - begin) / 2);
    }

    private static List<CatalogItem> LoadCaptureItems()
    {
        var stats = new Dictionary<string, GameItemCatalog.StatsEntry>(StringComparer.OrdinalIgnoreCase);
        GameItemCatalog.ReadStats(File.ReadAllText(Fixture("CaptureStats.txt")), stats);
        var after = Read(NautiloidAfter);
        var icons = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var factory in ItemAdder.ReadFactoryItems(after.Globals))
        {
            if (!after.Blob.EntityIndex.TryGetValue(factory.EntityId, out int entity)) continue;
            string icon = ItemLibrary.ReadIcon(after.Blob, entity);
            if (!string.IsNullOrWhiteSpace(icon)) icons[factory.Stats] = icon;
        }

        var items = new List<CatalogItem>();
        foreach (var line in File.ReadAllLines(Fixture("CaptureKinds.txt")).Skip(1))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var row = line.Split('\t');
            string statsName = row[1];
            string icon = row[2];
            if (string.IsNullOrWhiteSpace(icon) && icons.TryGetValue(statsName, out var found)) icon = found;
            stats.TryGetValue(statsName, out var entry);
            bool stackable = statsName is "OBJ_GoldPile" or "OBJ_Potion_Healing" or "OBJ_Potion_Of_Hill_Giant_Strength"
                or "OBJ_Scroll_MagicMissile" or "CONS_FOOD_Fruit_Apple" or "OBJ_ArrowOfFire" or "OBJ_FireBottle"
                or "OBJ_Kit_ThievesTools" or "OBJ_Kit_TrapDisarm";
            items.Add(new CatalogItem
            {
                Stats = statsName,
                Template = row[0],
                DisplayName = statsName,
                Icon = icon,
                Stackable = stackable,
                FromGame = true,
                Slot = entry?.Value("Slot") ?? "",
                StatsType = entry?.Type ?? "",
                ProficiencyGroup = entry?.Value("Proficiency Group") ?? "",
                ItemUseType = entry?.Value("ItemUseType") ?? "",
                ObjectCategory = entry?.Value("ObjectCategory") ?? "",
                ItemGroup = entry?.Value("ItemGroup") ?? "",
                Shield = entry?.Value("Shield") ?? "",
                ArmorType = entry?.Value("ArmorType") ?? ""
            });
        }
        Assert.Equal(57, items.Count);
        return items;
    }

    private static List<CatalogItem> LoadCompanions()
    {
        var items = new List<CatalogItem>();
        foreach (var line in File.ReadAllLines(Fixture("CompanionBis.txt")).Skip(1))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var row = line.Split('\t');
            items.Add(new CatalogItem
            {
                Stats = row[0],
                Template = row[1],
                DisplayName = row[0],
                Icon = row[2],
                Slot = row[3],
                StatsType = row[4],
                ArmorType = row[5],
                Shield = row[6],
                ProficiencyGroup = row[7],
                ItemGroup = row[8],
                Stackable = false,
                FromGame = true
            });
        }
        return items;
    }

    private static List<string> CaptureTemplates() =>
        File.ReadAllLines(Fixture("CaptureKinds.txt")).Skip(1)
            .Where(line => !string.IsNullOrWhiteSpace(line))
            .Select(line => line.Split('\t')[0])
            .ToList();

    private static string Fixture(string name)
    {
        string beside = Path.Combine(AppContext.BaseDirectory, "Fixtures", name);
        if (File.Exists(beside)) return beside;
        string local = Path.Combine(AppContext.BaseDirectory, name);
        if (File.Exists(local)) return local;
        throw new FileNotFoundException("Missing test fixture " + name);
    }

    private static (LsfDocument Globals, NewAgeBlob Blob) Read(string path)
    {
        var package = LspkPackage.Read(path);
        var globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
        return (globals, NewAgeBlob.FromGlobals(globals));
    }
}
