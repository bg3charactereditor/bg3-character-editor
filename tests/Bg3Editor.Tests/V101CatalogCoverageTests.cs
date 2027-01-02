using Bg3Editor.Core;
using LSLib.LS;
using Xunit;

namespace Bg3Editor.Tests;

public class V101CatalogCoverageTests
{
    private const string Pelvis = "9c3fcbb2-d080-49bd-b88a-4bf48a4080a8";
    private const string TollCollector = "def9e410-c2a3-4132-a38c-f7dc436679ad";
    private const string QuestBook = "09d63912-2a69-499e-9497-dc832487e426";
    private const string Longsword = "1865323f-b428-4791-a0a9-578841e57463";
    private const string Extract = "69e2d2d1-3617-4f8b-8c40-3eb0ad71f521";
    private const string Backpack = "47805d79-88f1-4933-86eb-f78f67cbc33f";

    [Fact, Trait("Category", "Core")]
    public void Built_in_catalog_covers_verified_items_with_in_game_names()
    {
        var items = BuiltInItemCatalog.All;
        Assert.True(items.Count >= 5000, $"Built-in catalog has {items.Count} items.");
        Assert.Equal(items.Count, items.Select(item => item.Template).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.DoesNotContain(items, item => item.Template.Equals(Pelvis, StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(items, item => item.Template.Equals(TollCollector, StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(items, item => item.Stats.Equals("TWN_TollCollector_ArmorPart_Arm_L", StringComparison.OrdinalIgnoreCase));

        var quests = LoadQuestTemplates();
        Assert.Equal(169, quests.Count);
        var present = items.Select(item => item.Template).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.All(quests, template => Assert.Contains(template, present));

        Assert.DoesNotContain(items, item => item.DisplayName.StartsWith("ALCH Extract", StringComparison.Ordinal));
        Assert.DoesNotContain(items, item => item.DisplayName.Contains('_'));
        Assert.DoesNotContain(items, item => item.DisplayName.Contains("[#", StringComparison.Ordinal));
        Assert.Equal("Essence of Acorn Truffle", items.Single(item => item.Template.Equals(Extract, StringComparison.OrdinalIgnoreCase)).DisplayName);
        Assert.Contains(items, item => item.Template.Equals(Backpack, StringComparison.OrdinalIgnoreCase));
    }

    [Fact, Trait("Category", "Core")]
    public void Installed_mode_keeps_live_items_and_merges_built_in_quest_items_once()
    {
        var lsv = SampleSaves.FindNautiloidSave();
        Assert.False(string.IsNullOrWhiteSpace(lsv));
        using var dir = new TempDir();
        string game = Path.Combine(dir.Path, "Baldurs Gate 3");
        WriteStoryGame(game);
        GameItemCatalog.ForgetMemoryCache();

        var loaded = new SaveService().Load(lsv!);
        var catalog = ItemCatalog.FromSave(loaded.Globals!, loaded.CharacterData!, game);
        var live = catalog.Items.Where(item => item.Template.Equals("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0101", StringComparison.OrdinalIgnoreCase)).ToList();
        Assert.Single(live);
        Assert.Equal("Live Test Blade", live[0].DisplayName);

        var quest = catalog.Items.Where(item => item.Template.Equals(QuestBook, StringComparison.OrdinalIgnoreCase)).ToList();
        Assert.Single(quest);
        Assert.DoesNotContain(catalog.Items, item => item.Template.Equals(Pelvis, StringComparison.OrdinalIgnoreCase));

        var duplicates = catalog.Items
            .Where(item => !string.IsNullOrWhiteSpace(item.Template))
            .GroupBy(item => item.Template, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToList();
        Assert.Empty(duplicates);
        Assert.True(catalog.Items.Count >= BuiltInItemCatalog.All.Count);
    }

    [Fact, Trait("Category", "Core")]
    public void Adding_new_built_in_gear_consumable_container_and_quest_item_passes_audit()
    {
        Assert.True(File.Exists(SampleSaves.NautiloidPath));
        var catalog = BuiltInItemCatalog.All.ToDictionary(item => item.Template, StringComparer.OrdinalIgnoreCase);
        var chosen = new[] { Longsword, Extract, Backpack, QuestBook }.Select(id => catalog[id]).ToList();

        var package = LspkPackage.Read(SampleSaves.NautiloidPath);
        var globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
        var blob = NewAgeBlob.FromGlobals(globals);
        var before = SaveIntegrity.Capture(blob);
        string hero = new SaveService().Load(SampleSaves.NautiloidPath).Characters.First(character => character.InParty).EntityId;
        var added = ItemAdder.AddBatch(globals, blob, hero, chosen.Select(item => (item, 1)).ToList());
        Assert.Equal(4, added.Count);
        SaveIntegrity.Verify(before, globals, blob, null);
        Assert.Empty(NewAgeAudit.Validate(blob));
        blob.VerifyPackedHeapPointers();
        blob.VerifyEntityLayout();
    }

    private static HashSet<string> LoadQuestTemplates()
    {
        var quests = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string fixture = Path.Combine(AppContext.BaseDirectory, "Fixtures", "V35Unlocks.txt");
        foreach (var line in File.ReadAllLines(fixture).Skip(1))
        {
            var parts = line.Split('\t');
            if (parts.Length > 1 && parts[0] == "quest")
                quests.Add(parts[1]);
        }
        return quests;
    }

    private static void WriteStoryGame(string gameFolder)
    {
        string data = Path.Combine(gameFolder, "Data");
        Directory.CreateDirectory(data);
        string src = Path.Combine(data, "src");
        Directory.CreateDirectory(src);
        string statsPath = Path.Combine(src, "Object.txt");
        File.WriteAllText(statsPath, """
            new entry "WPN_Longsword"
            type "Weapon"
            data "Rarity" "Common"

            new entry "OBJ_Book"
            type "Object"
            data "Rarity" "Common"
            """);

        string lsfPath = Path.Combine(data, "_merged.lsf");
        var resource = new Resource();
        resource.Metadata.MajorVersion = 4;
        resource.Metadata.MinorVersion = 1;
        var region = new Region { Name = "Templates", RegionName = "Templates" };
        var live = Template("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0101", "WPN_Longsword", "Live Test Blade", story: false);
        var story = Template(QuestBook, "OBJ_Book", "Story Quest Book", story: true);
        live.Parent = region;
        story.Parent = region;
        region.AppendChild(live);
        region.AppendChild(story);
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
        using var pack = PackageWriterFactory.Create(build, Path.Combine(data, "Shared.pak"));
        pack.Write();
    }

    private static Node Template(string mapKey, string stats, string display, bool story)
    {
        var node = new Node { Name = "GameObjects" };
        node.Attributes["MapKey"] = new NodeAttribute(AttributeType.FixedString) { Value = mapKey };
        node.Attributes["Type"] = new NodeAttribute(AttributeType.FixedString) { Value = "item" };
        node.Attributes["CanBePickedUp"] = new NodeAttribute(AttributeType.Bool) { Value = true };
        node.Attributes["Stats"] = new NodeAttribute(AttributeType.FixedString) { Value = stats };
        node.Attributes["DisplayName"] = new NodeAttribute(AttributeType.FixedString) { Value = display };
        node.Attributes["StoryItem"] = new NodeAttribute(AttributeType.Bool) { Value = story };
        return node;
    }
}
