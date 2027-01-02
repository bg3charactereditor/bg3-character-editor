using System.Security.Cryptography;
using Bg3Editor.Core;
using LSLib.LS;
using Xunit;

namespace Bg3Editor.Tests;

public class TrapKitDonorTests
{
    [Fact, Trait("Category", "Core")]
    public void Trap_kits_and_thieves_tools_are_tools_and_gold_is_gold()
    {
        Assert.Equal("tool", ItemKind.Of("OBJ_Kit_TrapDisarm", "", "Object", "Item_TOOL_GEN_Disam_Toolkit_A"));
        Assert.Equal("tool", ItemKind.Of("OBJ_Kit_ThievesTools", "", "Object", "Item_TOOL_GEN_ThievesTools_A_Closed_A"));
        Assert.Equal("gold", ItemKind.Of("OBJ_GoldPile", "", "Object", "Item_LOOT_COINS_Gold_Pile_Small_A"));
        Assert.Equal("potion", ItemKind.Of("OBJ_Potion_Healing_Supreme", "", "Object", "Item_CONS_Potion_Healing_Supreme_A"));
        Assert.Equal("object", ItemKind.Of("OBJ_Candle", "", "Object", "Item_OBJ_Candle"));
    }

    [Fact, Trait("Category", "Core")]
    public void The_hanging_trap_kit_save_is_a_gold_copy_and_the_self_check_refuses_it()
    {
        const string hanging = "/tmp/blighted/edited/blighted-edited1-hangs.lsv";
        if (!File.Exists(hanging)) return;

        var package = LspkPackage.Read(hanging);
        var globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
        var blob = NewAgeBlob.FromGlobals(globals);
        const string trap = "3be14f7e-30fa-43e2-9191-734b636f96de";
        const string gold = "d0b91fbb-680c-0c9d-4c75-1e852f931334";
        Assert.True(blob.EntityIndex.TryGetValue(trap, out int trapEntity));
        Assert.Equal(0x54, Flag(blob, trapEntity, "game.item.v0.ItemComponent"));
        Assert.Equal(0x16, Flag(blob, trapEntity, "game.item.v0.CanMoveComponent"));
        Assert.Equal(0x9A, Flag(blob, trapEntity, "game.v0.SavegameComponent"));
        Assert.Equal(0x00, Flag(blob, trapEntity, "game.v0.IsGlobalComponent"));
        Assert.Equal(0x1D, Flag(blob, trapEntity, "game.v0.LevelIsOwnerComponent"));

        var item = new CatalogItem
        {
            Stats = "OBJ_Kit_TrapDisarm",
            Template = "22c74b5e-bef2-41b1-b9ed-f4acc766d4ee",
            DisplayName = "Trap Disarm Toolkit",
            Stackable = true,
            FromGame = true,
            Icon = "Item_TOOL_GEN_Disam_Toolkit_A",
            StatsType = "Object"
        };
        var error = Assert.Throws<SaveFormatException>(() =>
            ItemStructureCheck.Verify(globals, blob, trap, gold, item, stacked: true, amount: 20));
        Assert.Contains("gold", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact, Trait("Category", "Core")]
    public void Adding_trap_kits_copies_a_real_tool_rather_than_gold()
    {
        string? source = FindBlightedSave() ?? SampleSaves.FindNautiloidSave();
        if (source == null) return;

        using var dir = new TempDir();
        string game = Path.Combine(dir.Path, "Baldurs Gate 3");
        WriteTrapKitGame(game);
        var folder = Path.Combine(dir.Path, "story", "Tav__Blighted");
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, "Blighted.lsv");
        File.Copy(source, copy);
        var before = SHA256.HashData(File.ReadAllBytes(copy));

        var loaded = new SaveService().Load(copy);
        var hero = loaded.Characters.First(c => c.DisplayName == "Astarion" || c.InParty);
        var tool = FindStackedTool(copy);
        Assert.NotNull(tool);

        var result = new SaveService().Export(copy, new SaveEditRequest
        {
            GameFolder = game,
            Characters =
            {
                new CharacterEdit
                {
                    EntityId = hero.EntityId,
                    AddedItems = new()
                    {
                        new ItemAddition
                        {
                            Stats = "OBJ_Kit_TrapDisarm",
                            Template = "22c74b5e-bef2-41b1-b9ed-f4acc766d4ee",
                            DisplayName = "Trap Disarm Toolkit",
                            Amount = 20
                        }
                    }
                }
            }
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story-out"));

        Assert.Equal(before, SHA256.HashData(File.ReadAllBytes(copy)));
        var editedPath = Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv");
        var edited = new SaveService().Load(editedPath);
        var again = edited.Characters.Single(c => c.EntityId == hero.EntityId);
        Assert.Contains(again.CarriedItems, name => name == "OBJ_Kit_TrapDisarm");
        Assert.Contains(again.Stacks, stack => stack.Name == "OBJ_Kit_TrapDisarm" && stack.Amount == 20);

        var package = LspkPackage.Read(editedPath);
        var globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
        var blob = NewAgeBlob.FromGlobals(globals);
        blob.VerifyGameLayout();
        var added = ItemAdder.ReadFactoryItems(globals).Single(item => item.Stats == "OBJ_Kit_TrapDisarm");
        Assert.True(blob.EntityIndex.TryGetValue(added.EntityId, out int entity));
        Assert.NotEqual(0x54, Flag(blob, entity, "game.item.v0.ItemComponent"));
        Assert.NotEqual(0x9A, Flag(blob, entity, "game.v0.SavegameComponent"));
        ItemStructureCheck.RequireCarriedShape(globals, blob, added.EntityId, new CatalogItem
        {
            Stats = "OBJ_Kit_TrapDisarm",
            Template = added.Template,
            DisplayName = "Trap Disarm Toolkit",
            Stackable = true,
            FromGame = true,
            Icon = "Item_TOOL_GEN_Disam_Toolkit_A",
            StatsType = "Object"
        });
        Assert.Equal("22c74b5e-bef2-41b1-b9ed-f4acc766d4ee", added.Template);
        Assert.False(blob.TryOwnerRow("game.inventory.v0.WieldingComponent", entity, out _));
    }

    [Fact, Trait("Category", "Core")]
    public void Adding_thieves_tools_keeps_the_real_tool_flags()
    {
        string? source = FindBlightedSave() ?? SampleSaves.FindNautiloidSave();
        if (source == null) return;

        using var dir = new TempDir();
        var folder = Path.Combine(dir.Path, "story", "Tav__Blighted");
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, "Blighted.lsv");
        File.Copy(source, copy);
        var before = SHA256.HashData(File.ReadAllBytes(copy));
        var hero = new SaveService().Load(copy).Characters.First(c => c.DisplayName == "Astarion" || c.InParty);
        var tool = FindStackedTool(copy);
        Assert.NotNull(tool);

        var result = new SaveService().Export(copy, new SaveEditRequest
        {
            Characters =
            {
                new CharacterEdit
                {
                    EntityId = hero.EntityId,
                    AddedItems = new()
                    {
                        new ItemAddition { Stats = "OBJ_Kit_ThievesTools", DisplayName = "Thieves' Tools", Amount = 5 }
                    }
                }
            }
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story-out"));

        Assert.Equal(before, SHA256.HashData(File.ReadAllBytes(copy)));
        var editedPath = Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv");
        var edited = new SaveService().Load(editedPath);
        Assert.Contains(edited.Characters.Single(c => c.EntityId == hero.EntityId).Stacks, stack => stack.Name == "OBJ_Kit_ThievesTools" && stack.Amount == 5);

        var package = LspkPackage.Read(editedPath);
        var globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
        var blob = NewAgeBlob.FromGlobals(globals);
        var beforeIds = ItemAdder.ReadFactoryItems(LsfDocument.Read(LspkPackage.Read(copy).Require("Globals.lsf").Uncompressed))
            .Select(item => item.EntityId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var added = ItemAdder.ReadFactoryItems(globals).Single(item => item.Stats == "OBJ_Kit_ThievesTools" && !beforeIds.Contains(item.EntityId));
        Assert.True(blob.EntityIndex.TryGetValue(added.EntityId, out int entity));
        Assert.Equal(tool.Value.Item, Flag(blob, entity, "game.item.v0.ItemComponent"));
        Assert.Equal(tool.Value.Save, Flag(blob, entity, "game.v0.SavegameComponent"));
        Assert.NotEqual(0x9A, Flag(blob, entity, "game.v0.SavegameComponent"));
    }

    private static (byte Item, byte Move, byte Save, byte Global, byte Level)? FindStackedTool(string path)
    {
        var package = LspkPackage.Read(path);
        var globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
        var blob = NewAgeBlob.FromGlobals(globals);
        foreach (var item in ItemAdder.ReadFactoryItems(globals))
        {
            if (!item.Stats.Equals("OBJ_Kit_ThievesTools", StringComparison.OrdinalIgnoreCase)) continue;
            if (!blob.EntityIndex.TryGetValue(item.EntityId, out int entity)) continue;
            if (!blob.TryOwnerRow("game.inventory.v0.NewStackComponent", entity, out _)) continue;
            if (blob.TryOwnerRow("game.item.v0.IsStoryItemComponent", entity, out _)) continue;
            return (
                Flag(blob, entity, "game.item.v0.ItemComponent"),
                Flag(blob, entity, "game.item.v0.CanMoveComponent"),
                Flag(blob, entity, "game.v0.SavegameComponent"),
                Flag(blob, entity, "game.v0.IsGlobalComponent"),
                Flag(blob, entity, "game.v0.LevelIsOwnerComponent"));
        }
        return null;
    }

    private static byte Flag(NewAgeBlob blob, int entity, string table)
    {
        Assert.True(blob.TryOwnerRow(table, entity, out int row), table);
        return blob.Row(table, row)[0];
    }

    private static string? FindBlightedSave()
    {
        const string path = "/tmp/blighted/original/blighted-original.lsv";
        return File.Exists(path) ? path : null;
    }

    private static void WriteTrapKitGame(string gameFolder)
    {
        string data = Path.Combine(gameFolder, "Data");
        Directory.CreateDirectory(data);
        string statsPath = Path.Combine(data, "Object.txt");
        File.WriteAllText(statsPath, """
            new entry "OBJ_Kit_TrapDisarm"
            type "Object"
            data "Rarity" "Common"
            data "MaxStackAmount" "100"
            """);
        string lsfPath = Path.Combine(data, "_merged.lsf");
        var resource = new Resource();
        resource.Metadata.MajorVersion = 4;
        resource.Metadata.MinorVersion = 1;
        var region = new Region { Name = "Templates", RegionName = "Templates" };
        var node = new Node { Name = "GameObjects" };
        node.Attributes["MapKey"] = new NodeAttribute(AttributeType.FixedString) { Value = "22c74b5e-bef2-41b1-b9ed-f4acc766d4ee" };
        node.Attributes["Type"] = new NodeAttribute(AttributeType.FixedString) { Value = "item" };
        node.Attributes["CanBePickedUp"] = new NodeAttribute(AttributeType.Bool) { Value = true };
        node.Attributes["Stats"] = new NodeAttribute(AttributeType.FixedString) { Value = "OBJ_Kit_TrapDisarm" };
        node.Attributes["Icon"] = new NodeAttribute(AttributeType.FixedString) { Value = "Item_TOOL_GEN_Disam_Toolkit_A" };
        node.Attributes["maxStackAmount"] = new NodeAttribute(AttributeType.Int) { Value = 100 };
        node.Attributes["DisplayName"] = new NodeAttribute(AttributeType.TranslatedString)
        {
            Value = new TranslatedString { Handle = "hTrapKit", Value = "Trap Disarm Toolkit" }
        };
        node.Parent = region;
        region.AppendChild(node);
        resource.Regions["Templates"] = region;
        using (var output = File.Create(lsfPath))
        {
            var writer = new LSFWriter(output)
            {
            Version = LSLib.LS.Enums.LSFVersion.VerBG3Patch3,
            MetadataFormat = LSFMetadataFormat.None2,
            Compression = LSLib.LS.CompressionMethod.None
            };
            writer.Write(resource);
        }

        var build = new PackageBuildData
        {
            Version = LSLib.LS.Enums.PackageVersion.V18,
            Compression = LSLib.LS.CompressionMethod.LZ4
        };
        build.Files.Add(PackageBuildInputFile.CreateFromFilesystem(statsPath, "Public/Shared/Stats/Generated/Data/Object.txt"));
        build.Files.Add(PackageBuildInputFile.CreateFromFilesystem(lsfPath, "Public/Shared/RootTemplates/_merged.lsf"));
        using var writerPak = PackageWriterFactory.Create(build, Path.Combine(data, "Shared.pak"));
        writerPak.Write();
    }

    private sealed class TempDir : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "bg3-trap-" + Guid.NewGuid().ToString("N"));
        public TempDir() => Directory.CreateDirectory(Path);
        public void Dispose()
        {
            try { Directory.Delete(Path, true); } catch { }
        }
    }
}
