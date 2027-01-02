using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

public class LibraryMatchTests
{
    private const string Before = "/tmp/library-capture/before/library-before.lsv";
    private const string After = "/tmp/library-capture/after/library-after.lsv";
    private const string Original = "/tmp/b821/original/b821-original.lsv";
    private const string Forest = "/tmp/forest/forest-3h19m.lsv";
    private const string Nautiloid = SampleSaves.NautiloidPath;
    private const string ShieldHang = "/opt/cursor/artifacts/b821-library-saves/tav-plus-1-library-shield.lsv";
    private static readonly string[] RequiredKinds =
    [
        "shield", "armor-light", "helmet", "gloves", "boots", "cloak", "ring", "amulet",
        "weapon-longsword", "weapon-longbow", "potion", "tool", "consumable"
    ];

    private static readonly string[] CaptureTemplates =
    [
        "1c3c9c74-34a1-4685-989e-410dc080be6f",
        "e32a200c-5b63-414d-ae57-00e7b38f125b",
        "22c74b5e-bef2-41b1-b9ed-f4acc766d4ee",
        "d47006e9-8a51-453d-b200-9e0d42e9bbab",
        "c69fb092-2f4f-4688-82b6-7d92405626b1",
        "945cd4f0-991b-4663-b72e-790d49fee27e",
        "e8bbe73a-e1dc-4d2e-910f-318db7aee382",
        "398e7328-ce90-4c02-94a2-93341fac499a",
        "9a142fae-bcea-4e88-a407-16d3b27468b9",
        "0b1aa718-fe45-4e4c-8811-ced51c581075",
        "6cbbe9f6-c346-4d6c-b1f1-4cbe6aaf99ef",
        "ecfb9f69-5bc3-402e-acd8-c91d57e28403",
        "1865323f-b428-4791-a0a9-578841e57463",
        "467ddb4f-6791-41fa-99f7-ee8620d63bbe",
        "868217db-9dcb-414c-bb88-e321ab3e0349",
        "7061f489-4b13-4982-aa09-cf0ad961e75f",
        "569b0f3d-abcd-4b01-aaf0-979091288163",
        "d5712e24-ce9e-42ce-8fad-6e049b62c28c",
        "a086b825-8f17-4f0e-855b-178f8cdc515a",
        "46b64a36-8446-45bd-98e8-ee81e3136baa",
        "6b17998d-2e79-405d-8b1f-beb53658312f",
        "5487ceb4-b009-46ae-8ed6-cd3baaf0a18d",
        "3186796d-3ab3-4d49-bfc2-cba1aff0cf5a",
        "26a9fba6-1a60-4691-84ea-da7ffcb304e0",
        "9f0f1c0e-012d-44e1-9b29-86c64d2bf675",
        "baa5b139-42ad-40fd-b6c3-6b52b092c48e",
        "f928a70d-5b23-4605-9cae-5342f9ed206e",
        "99f3b2d9-e03d-4cd5-9a67-5435a95682da",
        "d3807461-7c32-44ae-9aba-49ef4d3bf35e",
        "0a7adc8d-b561-4f81-a8f2-ec07b5d54955",
        "96e2abaf-78ff-4dcb-a6a3-a5f0c348bd9f",
        "d9c87013-1f41-4c17-b71d-f353ec0d64e8",
        "19ce6720-03b6-4d22-bf35-4963b510d1da",
        "9eadef92-5dd0-408e-9b55-1cf791cafe9d",
        "50d677ed-3a0e-40e9-8291-ee6823af5672",
        "a088775a-8f75-42f2-aa74-76a3f80701fa",
        "494f21ac-5a1b-4e91-bd30-551b79532516",
        "049173ec-636a-487e-a9ed-bfafeadf6bb7",
        "c5403c1d-f372-43e1-927a-9189e9e3545d",
        "43b7fbf5-7f6e-4e9e-bce7-c679eea44593",
        "04622e3d-5b3f-4f2c-a0db-513a717d911f",
        "a5d843ab-c3af-4e60-a925-bb2e15828938",
        "c069f1f2-1040-4c71-b796-5a95eecfa711",
        "02ae5d88-8044-43df-8363-02a2900776db",
        "ca0aafad-0f1e-4d76-8e3b-925397bb436b",
        "b973e3cb-c18d-4514-ba01-ebcabbf26968",
        "95b4e2c4-759a-4d33-a2d1-4e0ee6ed4f29",
        "f369f4fa-2da7-4693-a147-16cfaf02bca5",
        "c58a1f91-ec1b-49c8-96ab-d94d4be4b584",
        "602f62dd-0fba-4438-ad68-b846f17ac538",
        "8e34fd76-8b6d-48a5-89e3-942289bec31e",
        "969bab00-b269-46a5-a7e9-dd4887814719",
        "338848e7-b2c6-4f97-879b-cb3439b4f959",
        "1352a999-76cc-46c5-a67a-26edc2011911",
        "8f98a7e7-c773-4b58-9127-5cf79b9206e9",
        "fab86448-9438-47dc-a035-1735012efda9",
        "47805d79-88f1-4933-86eb-f78f67cbc33f"
    ];

    [Fact, Trait("Category", "Core")]
    public void Synthesized_library_items_match_the_game_written_capture()
    {
        if (!File.Exists(Before) || !File.Exists(After)) return;

        var reference = ReadItems(After);
        var sourceTemplates = ReadItems(Before).Select(item => item.Template).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var wanted = reference
            .Where(item => CaptureTemplates.Contains(item.Template, StringComparer.OrdinalIgnoreCase))
            .Where(item => !sourceTemplates.Contains(item.Template))
            .GroupBy(item => item.Template, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToList();
        Assert.NotEmpty(wanted);

        var kinds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in wanted)
            AssertSynthesizedMatches(Before, item);
    }

    [Fact, Trait("Category", "Core")]
    public void Synthesized_items_cover_each_equipment_category()
    {
        if (!File.Exists(After)) return;
        var reference = ReadItems(After);
        string[] sources = [Before, Original, Forest, Nautiloid];
        foreach (var kind in RequiredKinds)
        {
            var candidates = reference
                .Where(item => item.Kind.Equals(kind, StringComparison.OrdinalIgnoreCase))
                .Where(item => !string.IsNullOrWhiteSpace(item.Template) && !string.IsNullOrWhiteSpace(item.Icon))
                .GroupBy(item => item.Template, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First())
                .ToList();
            Assert.NotEmpty(candidates);

            bool covered = false;
            foreach (var source in sources)
            {
                if (!File.Exists(source)) continue;
                var present = ReadItems(source).Select(item => item.Template).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var missing = candidates.FirstOrDefault(item => !present.Contains(item.Template));
                if (missing == null) continue;
                AssertSynthesizedMatches(source, missing);
                covered = true;
                break;
            }
            Assert.True(covered, kind + " has no source save that lacks the captured template.");
        }
    }

    [Fact, Trait("Category", "Core")]
    public void Blighted_shield_d_uses_the_same_packed_strings_as_the_game()
    {
        const string se = "/tmp/shield-compare/b822/b822-se-shield.lsv";
        string after = File.Exists(se) ? se : After;
        if (!File.Exists(Original) || !File.Exists(after)) return;
        var shield = ReadItems(after).First(item => item.Stats == "ARM_Shield_D");
        Assert.DoesNotContain(shield.Template, ReadItems(Original).Select(item => item.Template), StringComparer.OrdinalIgnoreCase);
        AssertSynthesizedMatches(Original, shield);
    }

    [Fact, Trait("Category", "Core")]
    public void The_v18_shield_save_is_refused_for_unpacked_template_strings()
    {
        if (!File.Exists(Original) || !File.Exists(ShieldHang)) return;
        var error = Assert.Throws<SaveFormatException>(() => SaveIntegrity.VerifyFiles(Original, ShieldHang));
        Assert.Contains("template string", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    private static void AssertSynthesizedMatches(string source, CapturedItem reference)
    {
        var package = LspkPackage.Read(source);
        var globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
        var blob = NewAgeBlob.FromGlobals(globals);
        var hero = new SaveService().Load(source).Characters.First(character => character.InParty);
        var item = new CatalogItem
        {
            Stats = reference.Stats,
            Template = reference.Template,
            DisplayName = reference.Stats,
            Icon = reference.Icon,
            Stackable = reference.Stackable,
            FromGame = true,
            StatsType = reference.Kind.StartsWith("armor-", StringComparison.Ordinal) || reference.Kind is "shield" or "helmet" or "gloves" or "boots" ? "Armor" : "",
            Slot = SlotFor(reference.Kind),
            Shield = reference.Kind == "shield" ? "Yes" : "",
            ArmorType = reference.Kind == "armor-light" ? "Light" : reference.Kind == "armor-medium" ? "Medium" : reference.Kind == "armor-heavy" ? "Heavy" : ""
        };

        ItemLibrary.ForceLibrary = true;
        string added;
        try { added = ItemAdder.Add(globals, blob, hero.EntityId, item, 1); }
        finally { ItemLibrary.ForceLibrary = false; }

        blob.PackToGameLayout();
        blob = new NewAgeBlob(blob.Bytes);
        blob.VerifyGameLayout();
        Assert.True(blob.EntityIndex.TryGetValue(added, out int entity));
        ItemStructureCheck.RequirePooledIdentity(blob, entity, item);
        ItemStructureCheck.RequireIconTable(blob, entity, item.DisplayName);

        var identity = ReadIdentity(blob, entity);
        Assert.Equal(reference.Template, identity.Template, ignoreCase: true);
        Assert.Equal(reference.Icon, identity.Icon);
        Assert.Equal(identity.TemplateAt, identity.VisualTemplateAt);
        Assert.Equal(identity.IconAt, identity.VisualIconAt);
        Assert.True(identity.TemplateNeighbor, reference.Stats + " template is not packed with the other template strings.");
    }

    private static List<CapturedItem> ReadItems(string path)
    {
        var package = LspkPackage.Read(path);
        var globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
        var blob = NewAgeBlob.FromGlobals(globals);
        var items = new List<CapturedItem>();
        foreach (var factory in ItemAdder.ReadFactoryItems(globals))
        {
            if (!blob.EntityIndex.TryGetValue(factory.EntityId, out int entity)) continue;
            var identity = ReadIdentity(blob, entity);
            bool stacked = blob.TryOwnerRow("game.inventory.v0.NewStackComponent", entity, out _);
            string kind = FixtureKinds().TryGetValue(factory.Template, out var known)
                ? known
                : ItemKind.Of(factory.Stats, "", "", identity.Icon);
            items.Add(new CapturedItem(factory.Stats, factory.Template, identity.Icon, stacked, kind, "", ""));
        }
        return items;
    }

    private static Identity ReadIdentity(NewAgeBlob blob, int entity)
    {
        ulong templateAt = 0, visualTemplateAt = 0, iconAt = 0, visualIconAt = 0;
        string template = "", icon = "";
        if (blob.TryOwnerRow("game.templates.v0.TemplateComponent", entity, out int templateRow))
        {
            var row = blob.Row("game.templates.v0.TemplateComponent", templateRow);
            templateAt = BinaryUtil.U64(row, 0);
            template = System.Text.Encoding.ASCII.GetString(blob.ReadData(templateAt, 36));
        }
        if (blob.TryOwnerRow("game.visual.v5.GameObjectVisualComponent", entity, out int visualRow))
        {
            var row = blob.Row("game.visual.v5.GameObjectVisualComponent", visualRow);
            visualTemplateAt = BinaryUtil.U64(row, 0);
            visualIconAt = BinaryUtil.U64(row, 32);
            uint length = BinaryUtil.U32(row, 40);
            icon = System.Text.Encoding.ASCII.GetString(blob.ReadData(visualIconAt, (int)length));
        }
        if (blob.TryOwnerRow("game.icons.v2.Component", entity, out int iconRow))
        {
            var row = blob.Row("game.icons.v2.Component", iconRow);
            var record = blob.ReadData(BinaryUtil.U64(row, 0), (int)(BinaryUtil.U64(row, 8) - BinaryUtil.U64(row, 0)));
            iconAt = BinaryUtil.U64(record, 0);
        }
        bool neighbor = false;
        var templates = blob.Require("game.templates.v0.TemplateComponent");
        for (int row = 0; row < templates.RowCount; row++)
        {
            ulong ptr = BinaryUtil.U64(blob.Row(templates.Name, row), 0);
            if (ptr != templateAt && (ptr + 36 == templateAt || templateAt + 36 == ptr)) neighbor = true;
        }
        return new Identity(template, icon, templateAt, visualTemplateAt, iconAt, visualIconAt, neighbor);
    }

    private static string SlotFor(string kind) => kind switch
    {
        "shield" => "Melee Offhand Weapon",
        "armor-light" or "armor-medium" or "armor-heavy" or "clothing" => "Breast",
        "helmet" => "Helmet",
        "gloves" => "Gloves",
        "boots" => "Boots",
        "cloak" => "Cloak",
        "ring" => "Ring",
        "amulet" => "Amulet",
        "weapon-longbow" or "weapon-shortbow" or "weapon-lightcrossbow" or "weapon-heavycrossbow" or "weapon-handcrossbow" => "Ranged Main Weapon",
        _ when kind.StartsWith("weapon-", StringComparison.Ordinal) => "Melee Main Weapon",
        _ => ""
    };

    private static Dictionary<string, string> FixtureKinds()
    {
        var kinds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "CaptureKinds.txt");
        if (!File.Exists(path)) return kinds;
        foreach (var line in File.ReadLines(path).Skip(1))
        {
            var parts = line.Split('\t');
            if (parts.Length >= 4) kinds[parts[0]] = parts[3];
        }
        return kinds;
    }

    private sealed record CapturedItem(string Stats, string Template, string Icon, bool Stackable, string Kind, string StatsType, string Slot);
    private sealed record Identity(string Template, string Icon, ulong TemplateAt, ulong VisualTemplateAt, ulong IconAt, ulong VisualIconAt, bool TemplateNeighbor);
}
