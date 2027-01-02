using System.Security.Cryptography;
using System.Text.Json;
using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

public class ItemLibraryTests
{
    [Fact, Trait("Category", "Core")]
    public void Kinds_split_weapons_armour_and_supplies()
    {
        Assert.Equal("weapon-greatsword", ItemKind.Of("MAG_Giantslayer_Greatsword", "Melee Main Weapon", "Weapon", "Item_MAG_Giantslayer_Greatsword"));
        Assert.Equal("weapon-longbow", ItemKind.Of("MAG_WYR_Hellrider_Longbow", "Ranged Main Weapon", "Weapon", "Item_WPN_HUM_Longbow_A_1"));
        Assert.Equal("armor-heavy", ItemKind.Of("MAG_Infernal_Plate_Armor", "Breast", "Armor", "Generated_MAG_Infernal_Metal_Armor"));
        Assert.Equal("armor-light", ItemKind.Of("ARM_Leather_Body", "Breast", "Armor", "Item_ARM_Leather_A"));
        Assert.Equal("clothing", ItemKind.Of("ARM_Camp_Body", "Breast", "Armor", "Item_CLT_Shirt_A"));
        Assert.Equal("food", ItemKind.Of("CONS_FOOD_Fruit_Apple", "", "Object", "Item_FOOD_Apple"));
        Assert.Equal("camp", ItemKind.Of("OBJ_Camp_Pack", "", "Object", "Item_LOOT_Camp_Pack"));
        Assert.Equal("consumable", ItemKind.Of("OBJ_Potion_Of_Hill_Giant_Strength", "", "Object", "Item_CONS_Elixir_HillGiant"));
        Assert.Equal("consumable", ItemKind.Of("OBJ_Potion_Of_Hill_Giant_Strength", "", "Object", "Item_CONS_Potion_Hill_Giant_Strength_2"));
        Assert.Equal("potion", ItemKind.Of("OBJ_Potion_Healing", "", "Object", "Item_CONS_Potion_Healing_A"));
        Assert.Equal("weapon-greatclub", ItemKind.Of("WPN_Greatclub", "Melee Main Weapon", "Weapon", "Item_WPN_HUM_Greatclub_A_0"));
        Assert.Equal("weapon-club", ItemKind.Of("WPN_Club", "Melee Main Weapon", "Weapon", "Item_WPN_HUM_Club_A_0"));
        Assert.Equal("book", ItemKind.Of("BOOK_GEN_Gods_AforAzuth1", "", "Object", "Item_BOOK_GEN"));
        Assert.Equal("container", ItemKind.Of("OBJ_Backpack", "", "Object", "Item_CONT_Backpack"));
        Assert.Equal("container", ItemKind.Of("OBJ_Backpack_CampSupplies", "", "Object", ""));
        Assert.Equal("container", ItemKind.Of("OBJ_Bag_AlchemyPouch", "", "Object", ""));
        Assert.Equal("container", ItemKind.Of("OBJ_Keychain", "", "Object", ""));
        Assert.Equal("container", ItemKind.Of("CONT_GEN_Pouch_Leather_A", "", "Object", ""));
        Assert.Equal("container", ItemKind.Of("OBJ_Chest_Wood", "", "Object", ""));
        Assert.Equal("camp", ItemKind.Of("OBJ_Camp_Pack", "", "Object", "Item_LOOT_Camp_Pack"));
        Assert.Equal("object", ItemKind.Of("OBJ_GenericLootItem", "", "Object", ""));
        Assert.Equal("container", ItemKind.Of(new CatalogItem
        {
            Stats = "OBJ_GenericLootItem",
            Template = "944012ba-c0f0-410a-8cb3-ad008d2f827e",
            DisplayName = "Leather Pouch",
            Stackable = false,
            FromGame = true,
            Icon = "",
            InventoryType = true
        }));
        Assert.Equal("container", ItemKind.Of(new CatalogItem
        {
            Stats = "OBJ_GenericLootItem",
            Template = "944012ba-c0f0-410a-8cb3-ad008d2f827e",
            DisplayName = "Leather Pouch",
            Stackable = false,
            FromGame = true,
            ContainerAutoAddOnPickup = true
        }));
        Assert.Equal("backpack", ItemKind.ContainerFamily("OBJ_Backpack", "Item_LOOT_GEN_Backpack_A_Posed_A"));
        Assert.Equal("camp-sack", ItemKind.ContainerFamily("OBJ_Backpack_CampSupplies", "Item_CONT_GEN_CampSupplySack"));
        Assert.Equal("pouch", ItemKind.ContainerFamily("OBJ_GenericLootItem", "Item_CONT_GEN_Pouch_Leather_A"));
        Assert.Equal("keychain", ItemKind.ContainerFamily("OBJ_Keychain", "Item_CONT_KeyRing"));
        Assert.Equal("tool", ItemKind.Of("OBJ_Kit_TrapDisarm", "", "Object", "Item_TOOL_GEN_Disam_Toolkit_A"));
        Assert.Equal("gold", ItemKind.Of("OBJ_GoldPile", "", "Object", "Item_LOOT_COINS_Gold_Pile_Small_A"));
        Assert.Equal("weapon-longbow", ItemKind.Of("MAG_StrongString_Longbow", "", "", "Item_WPN_HUM_Longbow_A_1"));
        Assert.Equal("weapon-shortsword", ItemKind.Of("MAG_Duergar_Sword_KingsKnife", "Melee Main Weapon", "Weapon", "Item_WPN_Duergar_Sword_KingsKnife", "Shortswords;MartialWeapons", "", "", "", ""));
        Assert.Equal("armor", ItemKind.Of("MAG_Bhaalist_Armor", "", "", "Generated_MAG_Bhaalist_Armor_Magic"));
        Assert.Equal("armor-light", ItemKind.Of("MAG_Bhaalist_Armor", "Breast", "Armor", "Generated_MAG_Bhaalist_Armor_Magic", "LightArmor", "", "", "", "StuddedLeather"));
        Assert.Equal("weapon-quarterstaff", ItemKind.Of("MAG_TheChromatic_Staff", "Melee Main Weapon", "Weapon", "Item_MAG_TheChromatic_Staff"));
        Assert.Equal("weapon-quarterstaff", ItemKind.Of("MAG_TheChromatic_Staff", "", "", "Item_MAG_TheChromatic_Staff"));
        Assert.Equal("clothing", ItemKind.Of("MAG_EndGameCaster_Robe", "Breast", "Armor", "Generated_MAG_EndGameCaster_Robe_A_Magic", "", "", "", "", "None"));
        Assert.Equal("ring", ItemKind.Of("MAG_PHB_Ring_Of_Protection", "", "", "Item_MAG_PHB_Ring_Of_Protection"));
        Assert.Equal("instrument", ItemKind.Of("ARM_Instrument_Lute", "MusicalInstrument", "Armor", "Item_TOOL_GEN_Music_Guitar_Lute_A"));
        Assert.False(ItemKind.IsTool("ARM_Instrument_Lute", "Item_TOOL_GEN_Music_Guitar_Lute_A"));
        Assert.True(ItemKind.IsTool("OBJ_Kit_TrapDisarm", "Item_TOOL_GEN_Disam_Toolkit_A"));
    }

    [Fact, Trait("Category", "Core")]
    public void The_script_extender_pair_captures_library_records_without_item_identity()
    {
        const string before = "/tmp/se-compare/before-base20-223653.lsv";
        const string after = "/tmp/se-compare/after-se-spawn-0h21m.lsv";
        if (!File.Exists(before) || !File.Exists(after)) return;

        var document = ItemLibrary.Capture(before, after);
        ItemLibrary.RequireNoIdentity(document);
        Assert.NotEmpty(document.Records);
        string json = ItemLibrary.ToJson(document);
        Assert.DoesNotContain("75c90d55-c262-446d-937c-8adbef1e3e93", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("MAG_Giantslayer_Greatsword", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Item_MAG_Giantslayer_Greatsword", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("OBJ_GoldPile", json, StringComparison.OrdinalIgnoreCase);

        var kinds = document.Records.Select(record => record.Kind).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Contains("gold", kinds);
        Assert.Contains("ring", kinds);
        Assert.Contains("amulet", kinds);
        Assert.Contains("helmet", kinds);
        Assert.Contains("boots", kinds);
        Assert.Contains("gloves", kinds);
        Assert.Contains("cloak", kinds);
        Assert.Contains("armor-heavy", kinds);
        Assert.Contains("weapon-longbow", kinds);
        Assert.Contains("weapon-greatsword", kinds);
        Assert.Contains("object", kinds);

        foreach (var record in document.Records)
        {
            Assert.NotEmpty(record.Components);
            Assert.Contains("game.templates.v0.TemplateComponent", record.Components);
            Assert.Contains("game.item.v0.ItemComponent", record.Flags.Keys);
            Assert.DoesNotContain("game.inventory.v0.WieldingComponent", record.Components);
        }
    }

    [Fact, Trait("Category", "Core")]
    public void A_kind_with_no_donor_in_the_save_is_added_from_the_library()
    {
        const string before = "/tmp/se-compare/before-base20-223653.lsv";
        const string after = "/tmp/se-compare/after-se-spawn-0h21m.lsv";
        if (!File.Exists(before) || !File.Exists(after)) return;

        var captured = ItemLibrary.Capture(before, after);
        var source = captured.Records.Single(record => record.Kind == "weapon-greatsword");
        var trident = new ItemLibraryRecord
        {
            Kind = "weapon-trident",
            Stacked = source.Stacked,
            Components = source.Components.ToList(),
            Flags = new Dictionary<string, string>(source.Flags, StringComparer.Ordinal),
            RowLengths = new Dictionary<string, int>(source.RowLengths, StringComparer.Ordinal),
            FactoryChildren = source.FactoryChildren.ToList(),
            VariableCount = source.VariableCount
        };

        var package = LspkPackage.Read(before);
        var globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
        var blob = NewAgeBlob.FromGlobals(globals);
        foreach (var item in ItemAdder.ReadFactoryItems(globals))
        {
            if (!blob.EntityIndex.TryGetValue(item.EntityId, out int entity)) continue;
            Assert.NotEqual("weapon-trident", ItemKind.Of(item.Stats, "", "", ItemLibrary.ReadIcon(blob, entity)));
        }

        var hero = new SaveService().Load(before).Characters.First(character => character.InParty);
        var addedItem = new CatalogItem
        {
            Stats = "WPN_Trident",
            Template = "d3807461-7c32-44ae-9aba-49ef4d3bf35e",
            DisplayName = "Trident",
            Icon = "Item_WPN_HUM_Trident_A_0",
            Slot = "Melee Main Weapon",
            StatsType = "Weapon",
            FromGame = true,
            Stackable = false
        };

        ItemLibrary.Override = new ItemLibraryDocument { Version = 1, Records = { trident } };
        try
        {
            string added = ItemAdder.Add(globals, blob, hero.EntityId, addedItem, 1);
            int entity = blob.EntityIndex[added];
            Assert.Equal(Convert.FromHexString(trident.Flags["game.item.v0.ItemComponent"]), blob.Row("game.item.v0.ItemComponent", blob.OwnerRow("game.item.v0.ItemComponent", entity)).ToArray());
            Assert.Equal(Convert.FromHexString(trident.Flags["game.v0.SavegameComponent"]), blob.Row("game.v0.SavegameComponent", blob.OwnerRow("game.v0.SavegameComponent", entity)).ToArray());
            Assert.True(blob.TryOwnerRow("game.inventory.v0.MemberComponent", entity, out _));
            var factory = ItemAdder.ReadFactoryItems(globals).Single(item => item.EntityId == added);
            Assert.Equal("WPN_Trident", factory.Stats);
            Assert.Equal(addedItem.Template, factory.Template);
        }
        finally
        {
            ItemLibrary.Override = null;
        }
    }

    [Fact, Trait("Category", "Core")]
    public void Built_in_library_records_store_no_template_or_stats_text()
    {
        ItemLibrary.RequireNoIdentity(ItemLibrary.BuiltIn);
        string json = ItemLibrary.ToJson(ItemLibrary.BuiltIn);
        using var parsed = JsonDocument.Parse(json);
        Assert.Equal(1, parsed.RootElement.GetProperty("version").GetInt32());
        foreach (var record in ItemLibrary.BuiltIn.Records)
        {
            Assert.False(string.IsNullOrWhiteSpace(record.Kind));
            Assert.DoesNotContain("WPN_", record.Kind, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("OBJ_", record.Kind, StringComparison.OrdinalIgnoreCase);
        }

        var kinds = ItemLibrary.BuiltIn.Records.Select(record => record.Kind).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var kind in new[] { "gold", "tool", "potion", "consumable", "scroll", "arrow", "shield", "armor-light", "weapon-greatclub" })
            Assert.Contains(kind, kinds);
        Assert.DoesNotContain("key", kinds);
    }

    [Fact, Trait("Category", "Core")]
    public void The_library_capture_pair_records_unequipped_pack_copies()
    {
        const string before = "/tmp/library-capture/before/library-before.lsv";
        const string after = "/tmp/library-capture/after/library-after.lsv";
        if (!File.Exists(before) || !File.Exists(after)) return;

        var document = ItemLibrary.Capture(before, after);
        ItemLibrary.RequireNoIdentity(document);
        var kinds = document.Records.Select(record => record.Kind).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var kind in new[] { "tool", "potion", "consumable", "scroll", "arrow", "shield", "armor-light", "weapon-club", "weapon-greatclub" })
            Assert.Contains(kind, kinds);
        Assert.DoesNotContain("gold", kinds);
        Assert.DoesNotContain("key", kinds);

        var merged = ItemLibrary.Merge(document, ItemLibrary.BuiltIn);
        Assert.Contains(merged.Records, record => record.Kind == "gold");
        var capturedAmulet = document.Records.Single(record => record.Kind == "amulet");
        var mergedAmulet = merged.Records.Single(record => record.Kind == "amulet");
        Assert.Equal(capturedAmulet.Flags["game.item.v0.ItemComponent"], mergedAmulet.Flags["game.item.v0.ItemComponent"]);
        Assert.Equal("00", mergedAmulet.Flags["game.item.v0.ItemComponent"]);
    }

    [Fact, Trait("Category", "Core")]
    public void Library_records_add_a_tool_kit_potion_scroll_arrows_shield_and_light_armour()
    {
        string? save = FindSampleSave();
        if (save == null) return;

        var package = LspkPackage.Read(save);
        var globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
        var blob = NewAgeBlob.FromGlobals(globals);
        var catalog = ItemCatalog.FromSave(globals, blob, null);
        var hero = new SaveService().Load(save).Characters.First(character => character.InParty);

        var adds = new (CatalogItem Item, int Amount)[]
        {
            (TrapKit(), 1),
            (Need(catalog, "OBJ_Potion_Healing"), 1),
            (Need(catalog, "OBJ_Scroll"), 1),
            (Need(catalog, "OBJ_ArrowOfFire"), 5),
            (Need(catalog, "ARM_Shield"), 1),
            (Need(catalog, "ARM_Leather_Body"), 1)
        };

        ItemLibrary.ForceLibrary = true;
        try
        {
            foreach (var (item, amount) in adds)
            {
                string kind = ItemKind.Of(item);
                var library = ItemLibrary.Find(kind);
                Assert.NotNull(library);
                string added = ItemAdder.Add(globals, blob, hero.EntityId, item, amount);
                Assert.True(ItemAdder.LastPattern is "kind donor" or "library" or "exact donor");
                int entity = blob.EntityIndex[added];
                if (ItemAdder.LastPattern == "library")
                {
                    foreach (var flag in library!.Flags)
                    {
                        Assert.True(blob.TryOwnerRow(flag.Key, entity, out int row));
                        Assert.Equal(Convert.FromHexString(flag.Value), blob.Row(flag.Key, row).ToArray());
                    }
                }
                else
                {
                    ItemStructureCheck.RequireCarriedShape(globals, blob, added, item);
                }
                Assert.True(blob.TryOwnerRow("game.inventory.v0.MemberComponent", entity, out _));
                Assert.False(blob.TryOwnerRow("game.inventory.v0.WieldingComponent", entity, out _));
                var factory = ItemAdder.ReadFactoryItems(globals).Single(entry => entry.EntityId == added);
                Assert.Equal(item.Stats, factory.Stats);
                Assert.Equal(item.Template, factory.Template);
            }
        }
        finally
        {
            ItemLibrary.ForceLibrary = false;
        }
    }

    private static CatalogItem Need(ItemCatalog catalog, string stats) =>
        catalog.Find(stats) ?? throw new InvalidOperationException(stats + " is not in the test save.");

    private static CatalogItem TrapKit() => new()
    {
        Stats = "OBJ_Kit_TrapDisarm",
        Template = "22c74b5e-bef2-41b1-b9ed-f4acc766d4ee",
        DisplayName = "Trap Disarm Toolkit",
        Icon = "Item_TOOL_GEN_Disam_Toolkit_A",
        StatsType = "Object",
        Stackable = true,
        FromGame = true
    };

    private static string? FindSampleSave()
    {
        var nautiloid = SampleSaves.FindNautiloidSave();
        if (nautiloid != null) return nautiloid;
        const string blighted = "/tmp/blighted/original/blighted-original.lsv";
        return File.Exists(blighted) ? blighted : null;
    }
}
