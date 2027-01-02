using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

public class CaptureKindTests
{
    [Fact, Trait("Category", "Core")]
    public void Every_library_capture_template_classifies_from_real_format_stats_rows()
    {
        string statsText = File.ReadAllText(Fixture("CaptureStats.txt"));
        Assert.Contains("new entry \"ARM_Shield_D\"", statsText, StringComparison.Ordinal);
        Assert.Contains("data \"Slot\" \"Melee Offhand Weapon\"", statsText, StringComparison.Ordinal);
        Assert.Contains("using \"_Shield\"", statsText, StringComparison.Ordinal);

        var stats = new Dictionary<string, GameItemCatalog.StatsEntry>(StringComparer.OrdinalIgnoreCase);
        GameItemCatalog.ReadStats(statsText, stats);

        var captureIds = CaptureScriptIds();
        Assert.Equal(57, captureIds.Count);

        var rows = File.ReadAllLines(Fixture("CaptureKinds.txt")).Skip(1)
            .Where(line => !string.IsNullOrWhiteSpace(line))
            .Select(line => line.Split('\t'))
            .ToList();
        Assert.Equal(57, rows.Count);
        Assert.Equal(captureIds, rows.Select(row => row[0]).ToList());

        var shield = stats["ARM_Shield_D"];
        Assert.Equal("Armor", shield.Type);
        Assert.Equal("Melee Offhand Weapon", shield.Value("Slot"));
        Assert.Equal("Shields", shield.Value("Proficiency Group"));
        Assert.Equal("Yes", shield.Value("Shield"));

        var camp = stats["ARM_Camp_Body"];
        Assert.Equal("VanityBody", camp.Value("Slot"));

        var elixir = stats["OBJ_Potion_Of_Hill_Giant_Strength"];
        Assert.Equal("Potion", elixir.Value("ItemUseType"));
        Assert.Equal("PotionUtility", elixir.Value("ObjectCategory"));

        foreach (var row in rows)
        {
            string uuid = row[0];
            string statsName = row[1];
            string icon = row[2];
            string expected = row[3];
            Assert.True(stats.TryGetValue(statsName, out var entry), statsName + " is missing from the stats rows.");
            var item = new CatalogItem
            {
                Stats = statsName,
                Template = uuid,
                DisplayName = statsName,
                Stackable = false,
                FromGame = true,
                Slot = entry!.Value("Slot") ?? "",
                StatsType = entry.Type,
                Icon = icon,
                ProficiencyGroup = entry.Value("Proficiency Group") ?? "",
                ItemUseType = entry.Value("ItemUseType") ?? "",
                ObjectCategory = entry.Value("ObjectCategory") ?? "",
                ItemGroup = entry.Value("ItemGroup") ?? "",
                Shield = entry.Value("Shield") ?? "",
                ArmorType = entry.Value("ArmorType") ?? ""
            };
            Assert.Equal(expected, ItemKind.Of(item));
            Assert.NotNull(ItemLibrary.Find(expected));
        }

        Assert.Equal("shield", ItemKind.Of(
            "ARM_Shield_D",
            "Melee Offhand Weapon",
            "Weapon",
            "Item_WPN_HUM_Shield_D_0",
            "Shields",
            "",
            "",
            "Yes",
            "None"));
        Assert.Equal("clothing", ItemKind.Of("ARM_Camp_Body", "VanityBody", "Armor", ""));
        Assert.Equal("consumable", ItemKind.Of(
            "OBJ_Potion_Of_Hill_Giant_Strength",
            "",
            "Object",
            "Item_CONS_Potion_Hill_Giant_Strength_2",
            "",
            "Potion",
            "PotionUtility",
            "",
            ""));
    }

    [Fact, Trait("Category", "Core")]
    public void Force_library_adds_a_shield_with_the_real_offhand_slot()
    {
        const string save = "/tmp/library-capture/before/library-before.lsv";
        if (!File.Exists(save)) return;

        var package = LspkPackage.Read(save);
        var globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
        var blob = NewAgeBlob.FromGlobals(globals);
        var tav = new SaveService().Load(save).Characters.Single(character => character.DisplayName == "Tav Test");
        var shield = new CatalogItem
        {
            Stats = "ARM_Shield_D",
            Template = "c069f1f2-1040-4c71-b796-5a95eecfa711",
            DisplayName = "Shield D",
            Stackable = false,
            FromGame = true,
            Slot = "Melee Offhand Weapon",
            StatsType = "Armor",
            Icon = "Item_WPN_HUM_Shield_D_0",
            ProficiencyGroup = "Shields",
            Shield = "Yes",
            ArmorType = "None"
        };
        Assert.Equal("shield", ItemKind.Of(shield));

        ItemLibrary.ForceLibrary = true;
        try
        {
            string added = ItemAdder.Add(globals, blob, tav.EntityId, shield, 1);
            Assert.Equal("kind donor", ItemAdder.LastPattern);
            var factory = ItemAdder.ReadFactoryItems(globals).Single(item => item.EntityId == added);
            Assert.Equal("ARM_Shield_D", factory.Stats);
            Assert.Equal(shield.Template, factory.Template);
        }
        finally
        {
            ItemLibrary.ForceLibrary = false;
        }
    }

    private static string Fixture(string name)
    {
        string beside = Path.Combine(AppContext.BaseDirectory, "Fixtures", name);
        if (File.Exists(beside)) return beside;
        string local = Path.Combine(AppContext.BaseDirectory, name);
        if (File.Exists(local)) return local;
        throw new FileNotFoundException("Missing test fixture " + name);
    }

    private static List<string> CaptureScriptIds()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "docs", "BG3 Library Capture.txt")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        var ids = new List<string>();
        foreach (var line in File.ReadAllLines(Path.Combine(dir!.FullName, "docs", "BG3 Library Capture.txt")))
        {
            int start = line.IndexOf("{\"", StringComparison.Ordinal);
            if (start < 0) continue;
            int end = line.IndexOf('"', start + 2);
            if (end < 0) continue;
            string id = line[(start + 2)..end];
            if (Guid.TryParse(id, out _) && !ids.Contains(id, StringComparer.OrdinalIgnoreCase))
                ids.Add(id);
        }
        return ids;
    }
}
