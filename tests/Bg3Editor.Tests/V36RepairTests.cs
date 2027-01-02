using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Bg3Editor.Core;
using LSLib.LS;
using LSLib.LS.Enums;
using Xunit;

namespace Bg3Editor.Tests;

public class V36RepairTests
{
    private const string Nautiloid = SampleSaves.NautiloidPath;

    [Fact, Trait("Category", "Core")]
    public void Health_check_reads_the_nautiloid_save_without_changing_it()
    {
        Assert.True(File.Exists(Nautiloid));
        var before = SHA256.HashData(File.ReadAllBytes(Nautiloid));
        var report = SaveRepair.Check(Nautiloid);
        Assert.False(report.HasError);
        Assert.Contains(report.Checks, check => check.Name == "Package" && check.Severity == RepairSeverity.Pass);
        Assert.Contains(report.Checks, check => check.Name == "Globals.lsf" && check.Severity == RepairSeverity.Pass);
        Assert.Contains(report.Checks, check => check.Name == "LevelCache" && check.Severity == RepairSeverity.Pass);
        Assert.Contains(report.Checks, check => check.Name == "LevelCache" && check.Detail.Contains("LevelCache file", StringComparison.Ordinal));
        Assert.Contains(report.Mods, mod => mod.BaseGame && (mod.Name == "GustavX" || mod.Folder == "GustavX"));
        Assert.Equal(before, SHA256.HashData(File.ReadAllBytes(Nautiloid)));
    }

    [Fact, Trait("Category", "Core")]
    public void LevelCache_cleanup_writes_a_repaired_copy_and_leaves_the_original_alone()
    {
        Assert.True(File.Exists(Nautiloid));
        using var dir = new TempDir();
        var folder = Path.Combine(dir.Path, "story", "Tav__Nautiloid - 0h 08m");
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, "Nautiloid - 0h 08m.lsv");
        File.Copy(Nautiloid, copy);
        var before = SHA256.HashData(File.ReadAllBytes(copy));

        var result = SaveRepair.Repair(copy, new SaveRepairRequest { ClearLevelCache = true }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story"));
        Assert.Equal(before, SHA256.HashData(File.ReadAllBytes(copy)));
        Assert.Equal("Nautiloid - 0h 08m - Repaired 1", result.NewSaveName);
        Assert.True(Directory.Exists(result.BackupFolder));
        var written = LspkPackage.Read(Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv"));
        Assert.DoesNotContain(written.Files, file => file.Name.Replace('\\', '/').StartsWith("LevelCache/", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(written.Find("Globals.lsf"));
    }

    [Fact, Trait("Category", "Core")]
    public void Header_repair_restores_a_damaged_save_name_on_a_new_copy()
    {
        Assert.True(File.Exists(Nautiloid));
        using var dir = new TempDir();
        var folder = Path.Combine(dir.Path, "story", "Tav__Nautiloid - 0h 08m");
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, "Nautiloid - 0h 08m.lsv");
        File.Copy(Nautiloid, copy);
        var package = LspkPackage.Read(copy);
        var info = JsonNode.Parse(package.Require("SaveInfo.json").Uncompressed)!.AsObject();
        info["Save Name"] = "";
        info["Game Version"] = "0.0.0.0";
        package.Replace("SaveInfo.json", System.Text.Encoding.UTF8.GetBytes(info.ToJsonString()));
        File.WriteAllBytes(copy, package.Write());
        var before = SHA256.HashData(File.ReadAllBytes(copy));

        var result = SaveRepair.Repair(copy, new SaveRepairRequest { RepairHeader = true }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story"));
        Assert.Equal(before, SHA256.HashData(File.ReadAllBytes(copy)));
        var written = LspkPackage.Read(Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv"));
        var repaired = JsonNode.Parse(written.Require("SaveInfo.json").Uncompressed)!.AsObject();
        Assert.Equal(result.NewSaveName, repaired["Save Name"]!.GetValue<string>());
        Assert.NotEqual("0.0.0.0", repaired["Game Version"]!.GetValue<string>());
    }

    [Fact, Trait("Category", "Core")]
    public void Base_game_modules_stay_and_a_selected_user_mod_can_be_removed()
    {
        Assert.True(File.Exists(Nautiloid));
        using var dir = new TempDir();
        var folder = Path.Combine(dir.Path, "story", "Tav__Nautiloid - 0h 08m");
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, "Nautiloid - 0h 08m.lsv");
        File.Copy(Nautiloid, copy);
        AddUserMod(copy, "Example Mod", "ExampleMod", "11111111-2222-3333-4444-555555555555");

        var refused = Assert.Throws<SaveFormatException>(() =>
            SaveRepair.Repair(copy, RequestWithMod("GustavX"), Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story")));
        Assert.Contains("None of the selected user mods", refused.Message, StringComparison.Ordinal);

        var result = SaveRepair.Repair(copy, RequestWithMod("Example Mod"), Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story"));
        var written = LspkPackage.Read(Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv"));
        var mods = SaveRepair.ReadMods(written);
        Assert.Contains(mods, mod => mod.BaseGame && (mod.Name == "GustavX" || mod.Folder == "GustavX"));
        Assert.DoesNotContain(mods, mod => mod.Name == "Example Mod");
        Assert.True(SaveRepair.IsBaseGameModule("DiceSet_01", "DiceSet_01"));
        Assert.True(SaveRepair.IsBaseGameModule("Shared", "Shared"));
        Assert.False(SaveRepair.IsBaseGameModule("Example Mod", "ExampleMod"));
    }

    private static SaveRepairRequest RequestWithMod(string name)
    {
        var request = new SaveRepairRequest();
        request.RemoveMods.Add(name);
        return request;
    }

    private static void AddUserMod(string lsv, string name, string folder, string uuid)
    {
        var package = LspkPackage.Read(lsv);
        var meta = package.Require("meta.lsf");
        using var input = new MemoryStream(meta.Uncompressed);
        using var reader = new LSFReader(input);
        var resource = reader.Read();
        var settings = new NodeSerializationSettings();
        Node? mods = null;
        foreach (var region in resource.Regions.Values)
            mods ??= FindMods(region);
        Assert.NotNull(mods);
        var node = new Node { Name = "ModuleShortDesc", Parent = mods };
        node.Attributes["Name"] = Attribute(AttributeType.FixedString, name, settings);
        node.Attributes["Folder"] = Attribute(AttributeType.FixedString, folder, settings);
        node.Attributes["UUID"] = Attribute(AttributeType.UUID, uuid, settings);
        node.Attributes["MD5"] = Attribute(AttributeType.LSString, "", settings);
        node.Attributes["Version64"] = Attribute(AttributeType.ULongLong, "0", settings);
        node.Attributes["PublishHandle"] = Attribute(AttributeType.ULongLong, "0", settings);
        mods!.AppendChild(node);

        using var output = new MemoryStream();
        var writer = new LSFWriter(output);
        writer.Version = (LSFVersion)BitConverter.ToUInt32(meta.Uncompressed, 4);
        writer.Compression = LSLib.LS.CompressionMethod.Zstd;
        writer.Write(resource);
        package.Replace("meta.lsf", output.ToArray());
        File.WriteAllBytes(lsv, package.Write());
    }

    private static Node? FindMods(Node node)
    {
        if (node.Name == "Mods") return node;
        foreach (var children in node.Children.Values)
        {
            foreach (var child in children)
            {
                var found = FindMods(child);
                if (found != null) return found;
            }
        }
        return null;
    }

    private static NodeAttribute Attribute(AttributeType type, string value, NodeSerializationSettings settings)
    {
        var attribute = new NodeAttribute(type);
        attribute.FromString(value, settings);
        return attribute;
    }
}
