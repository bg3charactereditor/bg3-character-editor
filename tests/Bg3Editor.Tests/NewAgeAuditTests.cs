using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

public class NewAgeAuditTests
{
    private const string FreshOriginal = "/tmp/shield-compare/fresh/fresh-original.lsv";
    private const string FreshSe = "/tmp/shield-compare/fresh/fresh-se-shield.lsv";
    private const string FreshV20 = "/tmp/shield-compare/v20hang/fresh-v20-shield-hang.lsv";
    private const string FreshV21 = "/tmp/shield-compare/v21crash/fresh-v21-shield-crash.lsv";

    [Fact, Trait("Category", "Core")]
    public void Fresh_original_script_extender_and_editor_shield_pass_the_full_blob_audit()
    {
        if (!File.Exists(FreshOriginal) || !File.Exists(FreshSe)) return;

        var original = Read(FreshOriginal);
        Assert.Empty(NewAgeAudit.Validate(original.Blob));

        var se = Read(FreshSe);
        Assert.Empty(NewAgeAudit.Validate(se.Blob));

        var written = SynthesizeShield(FreshOriginal, se);
        Assert.Empty(NewAgeAudit.Validate(written.Blob));
        written.Blob.VerifyGameLayout();

        string report = NewAgeAudit.DiffReport(se.Blob, se.Globals, written.Blob, written.Globals);
        File.WriteAllText("/tmp/v22-se-globals-diff.txt", report);
        Assert.Contains("resolved owner lists changed 0/", report, StringComparison.Ordinal);
        Assert.Contains("resolved game.templates.v0.TemplateComponent changed 0/", report, StringComparison.Ordinal);
        Assert.Contains("resolved game.icons.v2.Component changed 0/", report, StringComparison.Ordinal);
    }

    [Fact, Trait("Category", "Core")]
    public void The_fresh_v20_shield_save_fails_because_its_icon_record_left_the_icon_table()
    {
        if (!File.Exists(FreshV20)) return;
        var blob = Read(FreshV20).Blob;
        var problems = NewAgeAudit.Validate(blob);
        Assert.Contains(problems, problem => problem.Contains("icon", StringComparison.OrdinalIgnoreCase));
    }

    [Fact, Trait("Category", "Core")]
    public void Edited_16_fails_because_copied_items_share_icon_records()
    {
        const string edited16 = "/tmp/edited16/edited16-crash-on-exit.lsv";
        if (!File.Exists(edited16) || !File.Exists(FreshOriginal)) return;
        Assert.Empty(NewAgeAudit.Validate(Read(FreshOriginal).Blob));
        var problems = NewAgeAudit.Validate(Read(edited16).Blob);
        Assert.Contains(problems, problem => problem.Contains("share the same icon record", StringComparison.OrdinalIgnoreCase));
        var blob = Read(edited16).Blob;
        var refused = Assert.Throws<SaveFormatException>(() => InventoryGuard.RequireUniqueIconSpans(blob));
        Assert.Contains("icon record", refused.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact, Trait("Category", "Core")]
    public void The_fresh_v21_shield_save_fails_because_an_owner_list_lost_its_pack()
    {
        if (!File.Exists(FreshV21)) return;
        var blob = Read(FreshV21).Blob;
        var problems = NewAgeAudit.Validate(blob);
        Assert.Contains(problems, problem => problem.Contains("owner list", StringComparison.OrdinalIgnoreCase));
    }

    private static (LsfDocument Globals, NewAgeBlob Blob) SynthesizeShield(string source, (LsfDocument Globals, NewAgeBlob Blob) se)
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
        blob.RefreshChecksum();
        var root = globals.FindRoot("NewAge")!;
        var attr = globals.FindAttribute(root, "NewAge")!;
        globals.ReplaceScratchBuffer(attr, blob.Bytes);
        return (globals, blob);
    }

    private static (LsfDocument Globals, NewAgeBlob Blob) Read(string path)
    {
        var package = LspkPackage.Read(path);
        var globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
        return (globals, NewAgeBlob.FromGlobals(globals));
    }
}
