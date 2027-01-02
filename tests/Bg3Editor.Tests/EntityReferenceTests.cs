using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

public class EntityReferenceTests
{
    private const string FreshOriginal = "/tmp/shield-compare/fresh/fresh-original.lsv";
    private const string FreshSe = "/tmp/shield-compare/fresh/fresh-se-shield.lsv";
    private const string FreshV22 = "/tmp/shield-compare/v22void/fresh-v22-shield-void.lsv";

    [Fact, Trait("Category", "Core")]
    public void The_fresh_v22_void_save_changed_party_and_viewshed_entity_references()
    {
        if (!File.Exists(FreshOriginal) || !File.Exists(FreshV22)) return;
        var original = Read(FreshOriginal).Blob;
        var broken = ChangedReferences(original, Read(FreshV22).Blob);
        Assert.Contains(broken, item => item.Contains("game.party.v0.CompositionComponent", StringComparison.Ordinal));
        Assert.Contains(broken, item => item.Contains("game.party.v0.UserGroupSnapshot", StringComparison.Ordinal));
        Assert.Contains(broken, item => item.Contains("game.sight.v0.ViewshedParticipantComponent", StringComparison.Ordinal));
        Assert.Contains(broken, item => item.Contains("87866b65-afc3-4067-6a25-78e1aa53011a", StringComparison.Ordinal)
            && item.Contains("row 9183", StringComparison.Ordinal));
    }

    [Fact, Trait("Category", "Core")]
    public void A_synthesized_shield_keeps_every_existing_entity_reference()
    {
        if (!File.Exists(FreshOriginal) || !File.Exists(FreshSe)) return;
        var original = Read(FreshOriginal);
        var se = Read(FreshSe);
        var written = SynthesizeShield(FreshOriginal, se);
        var broken = ChangedReferences(original.Blob, written);
        Assert.True(broken.Count == 0, string.Join(Environment.NewLine, broken.Take(20)));

        var references = written.IdentifierReferences();
        Assert.Contains(references, pair => pair.Key.Contains("game.party.v0.CompositionComponent", StringComparison.Ordinal)
            && pair.Value == "aa7bbb4a-4b0d-1326-3dfb-55f89da5899f");
        Assert.Contains(references, pair => pair.Key.Contains("game.party.v0.UserGroupSnapshot", StringComparison.Ordinal)
            && pair.Value == "aa7bbb4a-4b0d-1326-3dfb-55f89da5899f");
        Assert.Contains(references.Values, guid => guid == "b7c0378f-17c2-b591-1cab-3ac01efa55cc");
        Assert.Contains(references.Values, guid => guid == "92a6ac54-3546-0e78-f296-5af9958833eb");
    }

    private static List<string> ChangedReferences(NewAgeBlob before, NewAgeBlob after)
    {
        var left = before.IdentifierReferenceRows();
        var right = after.IdentifierReferenceRows();
        int added = after.Entities.Count - before.Entities.Count;
        var broken = new List<string>();
        foreach (var pair in left)
        {
            if (!right.TryGetValue(pair.Key, out var now))
            {
                broken.Add($"missing {pair.Key} {pair.Value.Guid}");
                continue;
            }
            if (!now.Guid.Equals(pair.Value.Guid, StringComparison.OrdinalIgnoreCase))
                broken.Add($"{pair.Key} {pair.Value.Guid} -> {now.Guid}");
            int expected = pair.Value.Row < before.Entities.Count ? pair.Value.Row : pair.Value.Row + added;
            if (now.Row != expected)
                broken.Add($"{pair.Key} {pair.Value.Guid} row {pair.Value.Row} -> {now.Row}, expected {expected}");
        }
        return broken;
    }

    private static NewAgeBlob SynthesizeShield(string source, (LsfDocument Globals, NewAgeBlob Blob) se)
    {
        var seShield = ItemAdder.ReadFactoryItems(se.Globals).Single(item => item.Stats == "ARM_Shield_D");
        Assert.True(se.Blob.EntityIndex.TryGetValue(seShield.EntityId, out int seEntity));
        string template = "";
        string icon = "";
        if (se.Blob.TryOwnerRow("game.templates.v0.TemplateComponent", seEntity, out int templateRow))
            template = System.Text.Encoding.ASCII.GetString(se.Blob.ReadData(se.Blob.ReadU64("game.templates.v0.TemplateComponent", templateRow, 0), 36));
        if (se.Blob.TryOwnerRow("game.icons.v2.Component", seEntity, out int iconRow))
        {
            ulong begin = se.Blob.ReadU64("game.icons.v2.Component", iconRow, 0);
            var record = se.Blob.ReadData(begin, 24);
            uint length = BinaryUtil.U32(record, 8);
            icon = System.Text.Encoding.ASCII.GetString(se.Blob.ReadData(BinaryUtil.U64(record, 0), (int)length));
        }

        var package = LspkPackage.Read(source);
        var globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
        var blob = NewAgeBlob.FromGlobals(globals);
        var snapshot = SaveIntegrity.Capture(blob);
        var loaded = new SaveService().Load(source);
        var hero = loaded.Characters.FirstOrDefault(character => character.DisplayName == "Party member")
            ?? loaded.Characters.First(character => character.InParty);

        ItemLibrary.ForceLibrary = true;
        try
        {
            ItemAdder.Add(globals, blob, hero.EntityId, new CatalogItem
            {
                Stats = "ARM_Shield_D",
                Template = template,
                DisplayName = "Shield D",
                Icon = icon,
                Slot = "Melee Offhand Weapon",
                StatsType = "Armor",
                ProficiencyGroup = "Shields",
                Shield = "Yes",
                ArmorType = "None",
                Stackable = false,
                FromGame = true
            }, 1);
        }
        finally
        {
            ItemLibrary.ForceLibrary = false;
        }

        blob.PackToGameLayout();
        blob = new NewAgeBlob(blob.Bytes);
        SaveIntegrity.Verify(snapshot, globals, blob, null);
        return blob;
    }

    private static (LsfDocument Globals, NewAgeBlob Blob) Read(string path)
    {
        var package = LspkPackage.Read(path);
        var globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
        return (globals, NewAgeBlob.FromGlobals(globals));
    }
}
