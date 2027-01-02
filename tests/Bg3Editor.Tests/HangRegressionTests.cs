using Bg3Editor.Core;
using LSLib.LS;
using Xunit;

namespace Bg3Editor.Tests;

public class HangRegressionTests
{
    private const string Before = "/tmp/library-capture/before/library-before.lsv";

    [Theory, Trait("Category", "Core")]
    [InlineData("/tmp/hang-saves/edited-5/edited-5.lsv")]
    [InlineData("/tmp/hang-saves/edited-7/edited-7.lsv")]
    [InlineData("/tmp/hang-saves/edited-8/edited-8.lsv")]
    [InlineData("/tmp/hang-saves/edited-9/edited-9.lsv")]
    public void The_field_edits_are_refused_by_the_self_check(string edited)
    {
        if (!File.Exists(Before) || !File.Exists(edited)) return;
        var error = Assert.Throws<SaveFormatException>(() => SaveIntegrity.VerifyFiles(Before, edited));
        Assert.Contains("so the save was not kept", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact, Trait("Category", "Core")]
    public void Karlach_one_potion_keeps_experience_icons_and_pack_counters()
    {
        if (!File.Exists(Before)) return;
        AssertFreshAdd("Karlach", Potion(), amount: 1, forceLibrary: false, expectPattern: "exact donor");
    }

    [Fact, Trait("Category", "Core")]
    public void Karlach_five_trap_kits_copy_a_real_carried_tool()
    {
        if (!File.Exists(Before)) return;
        AssertFreshAdd("Karlach", TrapKit(), amount: 5, forceLibrary: false, expectPattern: "kind donor");
    }

    [Fact, Trait("Category", "Core")]
    public void Tav_one_potion_keeps_experience_icons_and_pack_counters()
    {
        if (!File.Exists(Before)) return;
        AssertFreshAdd("Tav Test", Potion(), amount: 1, forceLibrary: false, expectPattern: "exact donor");
    }

    [Fact, Trait("Category", "Core")]
    public void Karlach_one_library_potion_keeps_the_healing_projectile()
    {
        if (!File.Exists(Before)) return;
        string factory = AssertFreshAdd("Karlach", Potion(), amount: 1, forceLibrary: true, expectPattern: "exact donor");
        Assert.Contains("Projectile_Potion_Destroy_Healing", factory, StringComparison.Ordinal);
        Assert.DoesNotContain("Projectile_WYR_Reflectoguard_Gortash", factory, StringComparison.Ordinal);
    }

    [Fact, Trait("Category", "Core")]
    public void Tav_one_library_shield_is_classified_as_a_shield()
    {
        if (!File.Exists(Before)) return;
        var shield = Shield();
        Assert.Equal("shield", ItemKind.Of(shield));
        AssertFreshAdd("Tav Test", shield, amount: 1, forceLibrary: true, expectPattern: "kind donor");
    }

    [Theory, Trait("Category", "Core")]
    [InlineData("/tmp/b821/e3/b821-e3-hang.lsv")]
    [InlineData("/tmp/b821/e4/b821-e4-hang.lsv")]
    public void The_blighted_library_hangs_are_refused_by_the_self_check(string edited)
    {
        const string original = "/tmp/b821/original/b821-original.lsv";
        if (!File.Exists(original) || !File.Exists(edited)) return;
        var error = Assert.Throws<SaveFormatException>(() => SaveIntegrity.VerifyFiles(original, edited));
        Assert.Contains("does not match a carried item of the same kind", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact, Trait("Category", "Core")]
    public void The_blighted_donor_potion_still_matches_a_carried_potion()
    {
        const string original = "/tmp/b821/original/b821-original.lsv";
        const string edited = "/tmp/b821/e1/b821-e1-ok.lsv";
        if (!File.Exists(original) || !File.Exists(edited)) return;
        // That earlier save copied the carried potion and left both items on
        // the same icon record. The donor match still holds, and the shared
        // icon record is now refused.
        var error = Assert.Throws<SaveFormatException>(() => SaveIntegrity.VerifyFiles(original, edited));
        Assert.Contains("shares an icon record", error.Message, StringComparison.OrdinalIgnoreCase);
        AssertBlightedAdd(original, "Karlach", PotionFrom(original), amount: 1, expectPattern: "exact donor");
    }

    [Fact, Trait("Category", "Core")]
    public void Blighted_force_library_potion_and_shield_copy_a_carried_item()
    {
        const string original = "/tmp/b821/original/b821-original.lsv";
        if (!File.Exists(original)) return;
        AssertBlightedAdd(original, "Karlach", PotionFrom(original), amount: 1, expectPattern: "exact donor");
        AssertBlightedAdd(original, "Tav Test", Shield(), amount: 1, expectPattern: "kind donor");
    }

    private static void AssertBlightedAdd(string source, string characterName, CatalogItem item, int amount, string expectPattern)
    {
        var package = LspkPackage.Read(source);
        var globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
        var blob = NewAgeBlob.FromGlobals(globals);
        var snapshot = SaveIntegrity.Capture(blob);
        var hero = new SaveService().Load(source).Characters.Single(character => character.DisplayName == characterName);
        ItemLibrary.ForceLibrary = true;
        string addedId;
        try
        {
            addedId = ItemAdder.Add(globals, blob, hero.EntityId, item, amount);
            Assert.Equal(expectPattern, ItemAdder.LastPattern);
        }
        finally
        {
            ItemLibrary.ForceLibrary = false;
        }

        blob.PackToGameLayout();
        blob = new NewAgeBlob(blob.Bytes);
        blob.VerifyGameLayout();
        InventoryGuard.Validate(blob);
        SaveIntegrity.Verify(snapshot, globals, blob, null);
        ItemStructureCheck.RequireCarriedShape(globals, blob, addedId, item);
        Assert.True(blob.EntityIndex.TryGetValue(addedId, out int entity));
        Assert.False(blob.TryOwnerRow("game.inventory.v0.WieldingComponent", entity, out _));
        var factory = ItemAdder.ReadFactoryItems(globals).Single(entry => entry.EntityId == addedId);
        Assert.Equal(item.Stats, factory.Stats);
        Assert.Equal(item.Template, factory.Template);

        var root = globals.FindRoot("NewAge")!;
        var attr = globals.FindAttribute(root, "NewAge")!;
        blob.RefreshChecksum();
        globals.ReplaceScratchBuffer(attr, blob.Bytes);
        var written = LsfDocument.Read(globals.Write());
        string writtenFactory = FactoryText(written, addedId);
        if (item.Stats == "OBJ_Potion_Healing")
        {
            Assert.Contains("Projectile_Potion_Destroy_Healing", writtenFactory, StringComparison.Ordinal);
            Assert.Contains("PlanManager", FactoryChildren(written, addedId), StringComparison.Ordinal);
        }
        if (item.Stats == "ARM_Shield_D")
            Assert.DoesNotContain("PlanManager", FactoryChildren(written, addedId), StringComparison.Ordinal);
    }

    private static string FactoryChildren(LsfDocument globals, string entityId)
    {
        var factory = globals.Nodes.First(n => n.Name == "ItemFactory");
        var creators = factory.Children.First(c => c.Name == "Creators").Children.Where(c => c.Name == "Creator").ToList();
        var items = factory.Children.First(c => c.Name == "Items").Children.Where(c => c.Name == "Item").ToList();
        for (int i = 0; i < Math.Min(creators.Count, items.Count); i++)
        {
            var entity = globals.FindAttribute(creators[i], "Entity");
            if (entity is not { Value.Length: 16 }) continue;
            if (!new LarianGuid(entity.Value).ToText().Equals(entityId, StringComparison.OrdinalIgnoreCase)) continue;
            return string.Join(",", items[i].Children.Select(child => child.Name));
        }
        return "";
    }

    private static string AssertFreshAdd(string characterName, CatalogItem item, int amount, bool forceLibrary, string expectPattern)
    {
        if (!File.Exists(Before)) return "";
        using var dir = new TempDir();
        var folder = Path.Combine(dir.Path, "story", "Library before");
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, "Library before.lsv");
        File.Copy(Before, copy);

        var loaded = new SaveService().Load(copy);
        var hero = loaded.Characters.Single(character => character.DisplayName == characterName);
        var beforePackage = LspkPackage.Read(copy);
        var beforeGlobals = LsfDocument.Read(beforePackage.Require("Globals.lsf").Uncompressed);
        var beforeBlob = NewAgeBlob.FromGlobals(beforeGlobals);
        var snapshot = SaveIntegrity.Capture(beforeBlob);
        uint karlachXp = Experience(beforeBlob, loaded.Characters.Single(character => character.DisplayName == "Karlach").EntityId);

        var globals = LsfDocument.Read(beforePackage.Require("Globals.lsf").Uncompressed);
        var blob = NewAgeBlob.FromGlobals(globals);
        ItemLibrary.ForceLibrary = forceLibrary;
        string addedId;
        try
        {
            addedId = ItemAdder.Add(globals, blob, hero.EntityId, item, amount);
            Assert.Equal(expectPattern, ItemAdder.LastPattern);
        }
        finally
        {
            ItemLibrary.ForceLibrary = false;
        }

        blob.PackToGameLayout();
        blob = new NewAgeBlob(blob.Bytes);
        blob.VerifyGameLayout();
        InventoryGuard.Validate(blob);
        SaveIntegrity.Verify(snapshot, globals, blob, null);

        Assert.Equal(karlachXp, Experience(blob, loaded.Characters.Single(character => character.DisplayName == "Karlach").EntityId));
        Assert.True(blob.EntityIndex.TryGetValue(addedId, out int entity));
        Assert.True(blob.TryOwnerRow("game.visual.v5.GameObjectVisualComponent", entity, out int visualRow));
        uint iconLength = blob.ReadU32("game.visual.v5.GameObjectVisualComponent", visualRow, 40);
        Assert.Equal((uint)item.Icon.Length, iconLength);
        if (item.Stackable)
        {
            Assert.True(blob.TryOwnerRow("game.inventory.v0.NewStackComponent", entity, out int stackRow));
            ulong stackAt = blob.ReadU64("game.inventory.v0.NewStackComponent", stackRow, 0);
            var stack = blob.ReadData(stackAt, 32);
            var entry = blob.ReadData(BinaryUtil.U64(stack, 16), 8);
            Assert.Equal((uint)amount, BinaryUtil.U32(entry, 4));
            Assert.NotEqual(0u, BinaryUtil.U32(entry, 0));
        }

        var root = globals.FindRoot("NewAge")!;
        var attr = globals.FindAttribute(root, "NewAge")!;
        blob.RefreshChecksum();
        globals.ReplaceScratchBuffer(attr, blob.Bytes);
        return FactoryText(globals, addedId);
    }

    private static uint Experience(NewAgeBlob blob, string entityId)
    {
        Assert.True(blob.EntityIndex.TryGetValue(entityId, out int entity));
        Assert.True(blob.TryOwnerRow("game.experience.v0.ExperienceComponent", entity, out int row));
        return blob.ReadU32("game.experience.v0.ExperienceComponent", row, 0);
    }

    private static CatalogItem Potion() => PotionFrom(Before);

    private static CatalogItem PotionFrom(string save)
    {
        var package = LspkPackage.Read(save);
        var globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
        var blob = NewAgeBlob.FromGlobals(globals);
        var potion = ItemAdder.ReadFactoryItems(globals).First(item => item.Stats == "OBJ_Potion_Healing");
        Assert.True(blob.EntityIndex.TryGetValue(potion.EntityId, out int entity));
        string icon = "";
        if (blob.TryOwnerRow("game.visual.v5.GameObjectVisualComponent", entity, out int row))
        {
            var visual = blob.Row("game.visual.v5.GameObjectVisualComponent", row);
            uint length = BinaryUtil.U32(visual, 40);
            icon = System.Text.Encoding.ASCII.GetString(blob.ReadData(BinaryUtil.U64(visual, 32), (int)length));
        }
        return new CatalogItem
        {
            Stats = "OBJ_Potion_Healing",
            Template = potion.Template,
            DisplayName = "Potion of Healing",
            Icon = icon,
            StatsType = "Object",
            Stackable = true,
            FromGame = true
        };
    }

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

    private static CatalogItem Shield() => new()
    {
        Stats = "ARM_Shield_D",
        Template = "c069f1f2-1040-4c71-b796-5a95eecfa711",
        DisplayName = "Shield D",
        Icon = "Item_WPN_HUM_Shield_D_0",
        Slot = "Melee Offhand Weapon",
        StatsType = "Armor",
        ProficiencyGroup = "Shields",
        Shield = "Yes",
        ArmorType = "None",
        Stackable = false,
        FromGame = true
    };

    private static string FactoryText(LsfDocument globals, string entityId)
    {
        var factory = globals.Nodes.First(n => n.Name == "ItemFactory");
        var creators = factory.Children.First(c => c.Name == "Creators").Children.Where(c => c.Name == "Creator").ToList();
        var items = factory.Children.First(c => c.Name == "Items").Children.Where(c => c.Name == "Item").ToList();
        for (int i = 0; i < Math.Min(creators.Count, items.Count); i++)
        {
            var entity = globals.FindAttribute(creators[i], "Entity");
            if (entity is not { Value.Length: 16 }) continue;
            if (!new LarianGuid(entity.Value).ToText().Equals(entityId, StringComparison.OrdinalIgnoreCase)) continue;
            return string.Join(" ", Walk(items[i]).SelectMany(node => node.Attributes).Select(attr =>
                System.Text.Encoding.UTF8.GetString(attr.Value).TrimEnd('\0')));
        }
        return "";
    }

    private static IEnumerable<LsfNode> Walk(LsfNode node)
    {
        yield return node;
        foreach (var child in node.Children)
        {
            foreach (var nested in Walk(child))
                yield return nested;
        }
    }

    private sealed class TempDir : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "bg3-hang-" + Guid.NewGuid().ToString("N"));
        public TempDir() => Directory.CreateDirectory(Path);
        public void Dispose()
        {
            try { Directory.Delete(Path, true); } catch { }
        }
    }
}
