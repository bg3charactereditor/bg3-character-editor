using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

public class V36ItemFixTests
{
    private const string Nautiloid = SampleSaves.NautiloidPath;

    [Fact, Trait("Category", "Core")]
    public void Bonus_feats_and_items_in_one_pass_leave_no_unreferenced_bytes()
    {
        Assert.True(File.Exists(Nautiloid));
        var save = Read(Nautiloid);
        int hero = Hero(save.Blob);
        AddDualWielder(save.Blob, hero);
        ItemAdder.AddBatch(save.Globals, save.Blob, save.Blob.Entities[hero].ToText(), new[]
        {
            (Robe(), 1),
            (Dagger(), 1)
        });
        AssertPackedAndPassives(save.Blob, hero);
    }

    [Fact, Trait("Category", "Core")]
    public void Bonus_feats_then_a_later_item_pass_keeps_dual_wielder_intact()
    {
        Assert.True(File.Exists(Nautiloid));
        var save = Read(Nautiloid);
        int hero = Hero(save.Blob);
        string heroId = save.Blob.Entities[hero].ToText();
        AddDualWielder(save.Blob, hero);
        save.Blob.RefreshChecksum();
        save.Blob.PackToGameLayout();
        ItemAdder.Add(save.Globals, save.Blob, heroId, Robe(), 1);
        ItemAdder.Add(save.Globals, save.Blob, heroId, Dagger(), 1);
        AssertPackedAndPassives(save.Blob, hero);
    }

    [Fact, Trait("Category", "Core")]
    public void Adding_non_stackable_gear_does_not_grow_stack_tables_or_rewrite_owners()
    {
        Assert.True(File.Exists(Nautiloid));
        var save = Read(Nautiloid);
        var before = CaptureOwners(save.Blob);
        int stack = Rows(save.Blob, "game.inventory.v0.Stack");
        int stackEntry = Rows(save.Blob, "game.inventory.v0.StackEntry");
        int newStack = Rows(save.Blob, "game.inventory.v0.NewStackComponent");
        int stackMember = Rows(save.Blob, "game.inventory.v0.StackMemberComponent");
        string heroId = new SaveService().Load(Nautiloid).Characters.First(character => character.InParty).EntityId;

        var added = ItemAdder.AddBatch(save.Globals, save.Blob, heroId, NonStackableGear().Select(item => (item, 1)).ToList());
        Assert.Equal(6, added.Count);
        Assert.Equal(stack, Rows(save.Blob, "game.inventory.v0.Stack"));
        Assert.Equal(stackEntry, Rows(save.Blob, "game.inventory.v0.StackEntry"));
        Assert.Equal(newStack, Rows(save.Blob, "game.inventory.v0.NewStackComponent"));
        Assert.Equal(stackMember, Rows(save.Blob, "game.inventory.v0.StackMemberComponent"));
        AssertOwnersUnchanged(before, save.Blob);

        foreach (string id in added)
        {
            int entity = save.Blob.EntityIndex[id];
            Assert.False(save.Blob.TryOwnerRow("game.inventory.v0.NewStackComponent", entity, out _));
            Assert.False(save.Blob.TryOwnerRow("game.inventory.v0.StackMemberComponent", entity, out _));
        }

        AssertAligned(save.Blob, added[0], shoot: "01", health: false, use: "0000000000010000");
        for (int i = 1; i < added.Count; i++)
            AssertAligned(save.Blob, added[i], shoot: "00", health: false, use: "0000000000010000");
    }

    [Fact, Trait("Category", "Core")]
    public void Catalog_filter_keeps_verified_donotuse_templates_and_drops_the_rest()
    {
        Assert.False(ItemCatalogFilter.IsExcluded("0df06118-c4c3-4521-a6f5-f94ead4abb6c", "CONS_Potion_Vitality_DONOTUSE", "Potion of Vitality"));
        Assert.False(ItemCatalogFilter.IsExcluded("f75e153a-e357-49f9-9f51-0bfeffb8e00f", "CONS_ElixirOfHealth_DONOTUSE", "Elixir of Health"));
        Assert.True(ItemCatalogFilter.IsExcluded("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee", "CONS_Potion_Unused_DONOTUSE", "Unused Potion"));
        Assert.True(ItemCatalogFilter.IsExcluded("dfeacd4a-51f4-43d6-8184-5fe375fc6524", "ARM_Belt", "Belt", "Belt"));
        Assert.True(ItemCatalogFilter.IsExcluded("e290f181-d9a7-478e-a648-35d4a0f378b1", "WPN_Sling", "Sling"));
        Assert.True(ItemCatalogFilter.IsExcluded("d31af642-ae35-4f22-b7a6-100f3048be33", "WPN_Sling", "Sling"));
        Assert.True(ItemCatalogFilter.IsExcluded("fb08eef6-f6a0-454e-ab14-c1470f3ba18d", "WPN_Dart", "Dart"));
        Assert.True(ItemCatalogFilter.IsExcluded("11111111-2222-3333-4444-555555555555", "OBJ_Coin_Copper", "Copper Coin"));
        Assert.True(ItemCatalogFilter.IsExcluded("9c3fcbb2-d080-49bd-b88a-4bf48a4080a8", "OBJ_BodyPart_Generic_Torso", "Clown's Severed Pelvis"));
        Assert.True(ItemCatalogFilter.IsExcluded("def9e410-c2a3-4132-a38c-f7dc436679ad", "TWN_TollCollector_ArmorPart_Arm_L", "Toll Collector Arm"));
        Assert.False(ItemCatalogFilter.IsExcluded("bbbbbbbb-cccc-dddd-eeee-ffffffffffff", "MAG_Ring_Fire", "Ring of Fire"));
    }

    [Fact, Trait("Category", "Core")]
    public void Carried_containers_get_their_own_inventory_and_plain_container_items_do_not()
    {
        Assert.True(File.Exists(Nautiloid));
        var save = Read(Nautiloid);
        string heroId = new SaveService().Load(Nautiloid).Characters.First(character => character.InParty).EntityId;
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

        string walnutId = ItemAdder.Add(save.Globals, save.Blob, heroId, walnut, 1);
        int walnutEntity = save.Blob.EntityIndex[walnutId];
        Assert.True(save.Blob.TryOwnerRow("game.inventory.v0.OwnerComponent", walnutEntity, out int ownerRow));
        ulong begin = save.Blob.ReadU64("game.inventory.v0.OwnerComponent", ownerRow, 0);
        ulong end = save.Blob.ReadU64("game.inventory.v0.OwnerComponent", ownerRow, 8);
        Assert.True(end > begin);
        ulong inventoryRef = BitConverter.ToUInt64(save.Blob.ReadData(begin, 8));
        string inventoryId = ReadGuid(save.Blob, inventoryRef);
        Assert.True(save.Blob.EntityIndex.TryGetValue(inventoryId, out int inventory));
        Assert.True(save.Blob.TryOwnerRow("game.inventory.v1.IsOwnedComponent", inventory, out int ownedRow));
        ulong ownedRef = save.Blob.ReadU64("game.inventory.v1.IsOwnedComponent", ownedRow, 0);
        Assert.Equal(walnutId, ReadGuid(save.Blob, ownedRef), ignoreCase: true);
        Assert.True(save.Blob.TryOwnerRow("game.inventory.v1.ContainerComponent", inventory, out int containerRow));
        Assert.Equal("FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF", Convert.ToHexString(save.Blob.Row("game.inventory.v1.ContainerComponent", containerRow)));
        Assert.True(save.Blob.ByName.ContainsKey("game.inventory.v1.ContainerDataComponent"));
        Assert.True(save.Blob.TryOwnerRow("game.inventory.v4.DataComponent", inventory, out _));

        string ribcageId = ItemAdder.Add(save.Globals, save.Blob, heroId, ribcage, 1);
        int ribcageEntity = save.Blob.EntityIndex[ribcageId];
        Assert.False(save.Blob.TryOwnerRow("game.inventory.v0.OwnerComponent", ribcageEntity, out _));
        Assert.True(save.Blob.TryOwnerRow("game.inventory.v0.MemberComponent", ribcageEntity, out _));
        save.Blob.VerifyPackedHeapPointers();
        save.Blob.VerifyEntityLayout();
    }

    private static void AddDualWielder(NewAgeBlob blob, int hero)
    {
        ScriptPassiveStore.Add(blob, hero, "DualWielder_BonusAC", "Tav");
        ScriptPassiveStore.Add(blob, hero, "DualWielder_PassiveBonuses", "Tav");
    }

    private static void AssertPackedAndPassives(NewAgeBlob blob, int hero)
    {
        blob.VerifyPackedHeapPointers();
        blob.VerifyGameLayout();
        var names = ScriptPassiveStore.Read(blob, hero);
        Assert.Equal(new[] { "DualWielder_BonusAC", "DualWielder_PassiveBonuses" }, names);
        Assert.All(names, name => Assert.DoesNotContain('\u0097', name));
    }

    private static void AssertAligned(NewAgeBlob blob, string id, string shoot, bool health, string use)
    {
        int entity = blob.EntityIndex[id];
        Assert.True(blob.TryOwnerRow("game.through.v0.CanShootThroughComponent", entity, out int shootRow));
        Assert.Equal(shoot, blob.Row("game.through.v0.CanShootThroughComponent", shootRow)[0].ToString("X2"));
        Assert.Equal(health, blob.TryOwnerRow("game.stats.v0.HealthComponent", entity, out _));
        Assert.True(blob.TryOwnerRow("game.stats.v0.UseComponent", entity, out int useRow));
        Assert.Equal(use, Convert.ToHexString(blob.Row("game.stats.v0.UseComponent", useRow)));
        Assert.True(blob.TryOwnerRow("game.combat.v0.ParticipantComponent", entity, out _));
        Assert.True(blob.TryOwnerRow("game.turn_based.v1.ParticipantComponent", entity, out _));
    }

    private static Dictionary<string, string[]> CaptureOwners(NewAgeBlob blob)
    {
        var owners = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var name in new[]
        {
            "game.inventory.v0.Stack",
            "game.inventory.v0.WieldingComponent",
            "game.stats.v0.LevelComponent"
        })
        {
            if (!blob.ByName.TryGetValue(name, out var table) || table.Owners == null) continue;
            owners[name] = table.Owners.Select(owner => blob.Entities[owner].ToText()).ToArray();
        }
        return owners;
    }

    private static void AssertOwnersUnchanged(Dictionary<string, string[]> before, NewAgeBlob blob)
    {
        foreach (var pair in before)
        {
            var table = blob.Require(pair.Key);
            Assert.NotNull(table.Owners);
            Assert.True(table.Owners!.Length >= pair.Value.Length);
            for (int i = 0; i < pair.Value.Length; i++)
                Assert.Equal(pair.Value[i], blob.Entities[table.Owners[i]].ToText());
        }
    }

    private static int Rows(NewAgeBlob blob, string table) =>
        blob.ByName.TryGetValue(table, out var found) ? found.RowCount : 0;

    private static int Hero(NewAgeBlob blob)
    {
        string id = new SaveService().Load(Nautiloid).Characters.First(character => character.InParty).EntityId;
        return blob.EntityIndex[id];
    }

    private static CatalogItem Robe() => Item("799fd23a-8e18-4642-8650-521dd7880c2b", "ARM_Robe_CultOfAbsolute", "Robe of the Absolute");
    private static CatalogItem Dagger() => Item("520d3f36-af72-4385-89af-f585c8edc9cf", "DEN_CapturedGoblin_MurderDagger", "Murder Dagger");

    private static CatalogItem[] NonStackableGear() =>
    [
        Robe(),
        Item("520d3f36-af72-4385-89af-f585c8edc9cf", "DEN_CapturedGoblin_MurderDagger", "Murder Dagger"),
        Item("d22e2679-aff0-4244-9ed2-7aac981b82cf", "DEN_RaidingParty_GoblinCaptain_Gloves", "Gloves"),
        Item("c5a627ff-7fc5-4cde-81ca-e4fb57cb38d6", "MAG_EndGameCaster_Hood", "Hood"),
        Item("e36702e9-10e5-4964-b254-7ff0659f9bb5", "MAG_LC_Umberlee_Protection_Cape", "Cape"),
        Item("ea3cf349-19ab-4104-9253-8e182bdbf538", "MAG_MeleeDebuff_AttackDebuff2_OnDamage_SplintMail", "Splint Mail")
    ];

    private static CatalogItem Item(string template, string stats, string name) => new()
    {
        Template = template,
        Stats = stats,
        DisplayName = name,
        Stackable = false,
        FromGame = true
    };

    private static string ReadGuid(NewAgeBlob blob, ulong pointer)
    {
        var bytes = blob.ReadData(pointer, 16).ToArray();
        return new LarianGuid(bytes).ToText();
    }

    private static (LsfDocument Globals, NewAgeBlob Blob) Read(string path)
    {
        var package = LspkPackage.Read(path);
        var globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
        return (globals, NewAgeBlob.FromGlobals(globals));
    }
}
