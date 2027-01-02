using System.Security.Cryptography;
using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

/// <summary>
/// Racial traits (1.3.0-dev racial). Racial passives are given the way the game stores a
/// console-granted passive (Osi.AddPassive): one text row in ScriptPassivesComponent. The game-made
/// Alert pair (before/after Osi.AddPassive on Karlach) is the reference.
/// </summary>
public class RacialTraitTests
{
    private const string BeforeAlert = "/tmp/alert-pair/before/before-alert.lsv";
    private const string AfterAlert = "/tmp/alert-pair/after/after-alert.lsv";
    private const string Blighted = "/tmp/bg3-test-saves/blighted-village-8h21m.lsv";

    [Fact, Trait("Category", "Core")]
    public void Catalog_ids_names_and_groups_are_consistent()
    {
        var passives = RacialTraitCatalog.Passives.ToList();
        Assert.True(passives.Count >= 25);
        Assert.Equal(passives.Count, passives.Select(t => t.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(RacialTraitCatalog.All.Length, RacialTraitCatalog.All.Select(t => t.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        foreach (var t in RacialTraitCatalog.All)
        {
            Assert.Contains(t.Group, RacialTraitCatalog.GroupOrder);
            Assert.False(string.IsNullOrWhiteSpace(t.Description));
            Assert.NotEmpty(t.RaceKeys);
            if (t.Kind == RacialTraitKind.Passive)
            {
                Assert.True(t.CanAdd, t.Name);
                Assert.Matches("^[A-Za-z][A-Za-z0-9_]*$", t.Id);
            }
            else
            {
                Assert.False(t.CanAdd, t.Name);
                Assert.False(string.IsNullOrWhiteSpace(t.RefuseReason));
            }
        }
        // The IDs requested by name.
        Assert.Equal("Dwarf_DwarvenResilience", RacialTraitCatalog.FindPassive("Dwarven Resilience")!.Id);
        Assert.Equal("SuperiorDarkvision", RacialTraitCatalog.FindPassive("Superior Darkvision")!.Id);
        Assert.Equal("Darkvision", RacialTraitCatalog.FindPassive("darkvision")!.Id);
        Assert.Null(RacialTraitCatalog.FindPassive("Misty Step (Githyanki Psionics)"));
        Assert.Equal(RacialTraitKind.Spell, RacialTraitCatalog.FindAny("Target_MistyStep_Githyanki")!.Kind);
        Assert.Equal("Dwarven Resilience", PassiveNames.Display("Dwarf_DwarvenResilience"));
    }

    [Theory, Trait("Category", "Core")]
    [InlineData("Tiefling_Zariel", "", "Tiefling", "Tiefling.Zariel")]
    [InlineData("Tiefling_Mephistopeles", "", "Tiefling", "Tiefling.Mephistopheles")]
    [InlineData("HalfElf_Drow", "", "HalfElf", "HalfElf.Drow")]
    [InlineData("Elf_WoodElf", "", "Elf", "Elf.Wood")]
    [InlineData("Drow_Seldarine", "", "Drow", "Drow.Seldarine")]
    [InlineData("Githyanki", "", "Githyanki", "Githyanki.Githyanki")]
    [InlineData("Human", "", "Human", "Human.Human")]
    [InlineData("Dwarf_Duergar", "", "Dwarf", "Dwarf.Duergar")]
    [InlineData("", "30fafb0b-7c8b-4917-bd2a-536233b35d3c", "HalfElf", "HalfElf.High")]
    [InlineData("", "0ab2874d-cfdc-405e-8a97-d37bfbb23c52", "Dwarf", "")]
    [InlineData("", "", "", "")]
    [InlineData("", "76057327-da03-4398-aaf0-c59345ef3a8b", "", "")]
    public void Race_is_read_from_the_race_name_or_the_race_id(string name, string id, string family, string subrace)
    {
        var race = RacialTraitCatalog.Race(name, id);
        Assert.Equal(family, race.Family);
        Assert.Equal(subrace, race.Subrace);
    }

    [Fact, Trait("Category", "Core")]
    public void Race_rules_refuse_what_the_race_already_gives_and_warn_when_unsure()
    {
        var zariel = RacialTraitCatalog.Race("Tiefling_Zariel", "");
        var gith = RacialTraitCatalog.Race("Githyanki", "");
        var dwarf = RacialTraitCatalog.Race("", "0ab2874d-cfdc-405e-8a97-d37bfbb23c52"); // dwarf, subrace unknown
        var none = Array.Empty<string>();
        RacialTrait T(string id) => RacialTraitCatalog.FindPassive(id)!;

        Assert.Contains("already has Hellish Resistance from their race", RacialTraitCatalog.Check(T("Tiefling_HellishResistance"), "Karlach", zariel, none, none, null).Refuse);
        Assert.Contains("from their race", RacialTraitCatalog.Check(T("Darkvision"), "Karlach", zariel, none, none, null).Refuse);
        Assert.Equal("", RacialTraitCatalog.Check(T("Dwarf_DwarvenResilience"), "Karlach", zariel, none, none, null).Refuse);
        Assert.Contains("from their race", RacialTraitCatalog.Check(T("Gith_MartialProdigy"), "Lae'zel", gith, none, none, null).Refuse);
        var dv = RacialTraitCatalog.Check(T("Darkvision"), "Lae'zel", gith, none, none, null);
        Assert.Equal("", dv.Refuse);
        Assert.Contains(dv.Warnings, w => w.Contains("Lae'zel gets Darkvision"));

        // Superior Darkvision on someone with Darkvision is allowed with a warning; the other way round is refused.
        var sup = RacialTraitCatalog.Check(T("SuperiorDarkvision"), "Karlach", zariel, none, none, null);
        Assert.Equal("", sup.Refuse);
        Assert.Contains(sup.Warnings, w => w.Contains("12 m"));
        Assert.Contains("Superior Darkvision", RacialTraitCatalog.Check(T("Darkvision"), "Lae'zel", gith, new[] { "SuperiorDarkvision" }, none, null).Refuse);
        Assert.Contains("Superior Darkvision", RacialTraitCatalog.Check(T("Darkvision"), "Lae'zel", gith, none, new[] { "SuperiorDarkvision" }, null).Refuse);

        // Already added (stored) is refused; subrace-only traits on an unknown subrace warn instead.
        Assert.Contains("already has", RacialTraitCatalog.Check(T("Dwarf_DwarvenResilience"), "Karlach", zariel, new[] { "Dwarf_DwarvenResilience" }, none, null).Refuse);
        var armour = RacialTraitCatalog.Check(T("MountainDwarf_DwarvenArmorTraining"), "Dwarf", dwarf, none, none, null);
        Assert.Equal("", armour.Refuse);
        Assert.Contains(armour.Warnings, w => w.Contains("subrace isn't recorded"));
        Assert.Contains("from their race", RacialTraitCatalog.Check(T("Dwarf_DwarvenCombatTraining"), "Dwarf", dwarf, none, none, null).Refuse);
        var unknown = RacialTraitCatalog.Check(T("Halfling_Lucky"), "Someone", RacialTraitCatalog.Race("", ""), none, none, null);
        Assert.Equal("", unknown.Refuse);
        Assert.Contains(unknown.Warnings, w => w.Contains("race isn't recorded"));
    }

    [Fact, Trait("Category", "Core")]
    public void Real_saves_give_each_character_the_right_race_including_camp_companions()
    {
        Assert.True(File.Exists(BeforeAlert), "missing " + BeforeAlert);
        var loaded = new SaveService().Load(BeforeAlert);
        string Race(string name) => SaveService.RaceOf(loaded.Characters.Single(c => c.DisplayName == name)).Subrace;
        Assert.Equal("Tiefling.Zariel", Race("Karlach"));
        Assert.Equal("Githyanki.Githyanki", Race("Lae'zel"));
        Assert.Equal("Elf.High", Race("Astarion"));
        Assert.Equal("Drow.Seldarine", Race("Tav Test"));
        // SaveInfo has no race for these three (not in the active party); the RaceComponent ID gives it.
        Assert.Equal("", loaded.Characters.Single(c => c.DisplayName == "Shadowheart").Race);
        Assert.Equal("HalfElf.High", Race("Shadowheart"));
        Assert.Equal("Human.Human", Race("Wyll"));
        Assert.Equal("Human.Human", Race("Gale"));

        // Evidence: a character's own racial passives are not stored in the save's script passive list.
        foreach (var c in loaded.Characters)
            Assert.DoesNotContain(c.ScriptPassives, p => RacialTraitCatalog.IsRacialPassive(p));
    }

    [Fact, Trait("Category", "Core")]
    public void Adding_racial_traits_writes_only_script_passive_rows_like_the_game_console_grant()
    {
        Assert.True(File.Exists(BeforeAlert), "missing " + BeforeAlert);
        Assert.True(File.Exists(AfterAlert), "missing " + AfterAlert);
        using var dir = new TempDir();
        var copy = Copy(dir, BeforeAlert, "Before racial");
        var originalHash = SHA256.HashData(File.ReadAllBytes(copy));
        var service = new SaveService();
        var loaded = service.Load(copy);
        var karlach = loaded.Characters.Single(c => c.DisplayName == "Karlach");
        var shadowheart = loaded.Characters.Single(c => c.DisplayName == "Shadowheart");

        var result = service.Export(copy, new SaveEditRequest
        {
            Characters =
            {
                new CharacterEdit { EntityId = karlach.EntityId, AddedPassives = { "Dwarven Resilience", "Superior Darkvision" }, ConfirmRacialTraits = true },
                new CharacterEdit { EntityId = shadowheart.EntityId, AddedPassives = { "Dwarf_DwarvenCombatTraining" }, ConfirmRacialTraits = true }
            }
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story"));

        Assert.Equal(originalHash, SHA256.HashData(File.ReadAllBytes(copy)));
        Assert.True(Directory.Exists(result.BackupFolder));
        string written = Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv");
        var again = service.Load(written);
        var k2 = again.Characters.Single(c => c.DisplayName == "Karlach");
        Assert.Equal(new[] { "Dwarf_DwarvenResilience", "SuperiorDarkvision" }, k2.ScriptPassives);
        var s2 = again.Characters.Single(c => c.DisplayName == "Shadowheart");
        Assert.Equal(shadowheart.ScriptPassives.Append("Dwarf_DwarvenCombatTraining"), s2.ScriptPassives);
        Assert.Equal("Tiefling_Zariel", k2.Race);
        foreach (var other in loaded.Characters.Where(c => c.DisplayName is not ("Karlach" or "Shadowheart")))
            Assert.Equal(other.ScriptPassives, again.Characters.Single(c => c.EntityId == other.EntityId).ScriptPassives);

        // Same footprint as the game's own console grant: the race record is untouched and only the
        // script passive table gains rows (one per character that had none).
        var before = Blob(copy);
        var after = Blob(written);
        after.VerifyChecksum();
        after.VerifyGameLayout();
        var gameBefore = Blob(BeforeAlert);
        var gameAfter = Blob(AfterAlert);
        Assert.Equal(gameBefore.Require(ScriptPassiveStore.Table).RowCount + 1, gameAfter.Require(ScriptPassiveStore.Table).RowCount);
        Assert.Equal(before.Require(ScriptPassiveStore.Table).RowCount + 1, after.Require(ScriptPassiveStore.Table).RowCount);
        foreach (var table in before.Tables)
        {
            if (table.Name == ScriptPassiveStore.Table) continue;
            Assert.True(after.ByName.TryGetValue(table.Name, out var t2), table.Name);
            Assert.True(table.RowCount == t2!.RowCount, table.Name + " row count changed");
        }
        foreach (var c in loaded.Characters)
        {
            Assert.True(before.TryOwnerRow("game.race.v0.RaceComponent", c.EntityIndex, out int r1));
            Assert.True(after.TryOwnerRow("game.race.v0.RaceComponent", again.Characters.Single(x => x.EntityId == c.EntityId).EntityIndex, out int r2));
            Assert.Equal(before.Row("game.race.v0.RaceComponent", r1).ToArray(), after.Row("game.race.v0.RaceComponent", r2).ToArray());
        }

        // The stored rows have the same shape as the game's Alert row: a 16-byte view whose text has
        // exactly the stored length and no stray bytes.
        AssertViewsLikeGame(gameAfter, Entity(AfterAlert, "Karlach"));
        AssertViewsLikeGame(after, k2.EntityIndex);

        // Remove one again; the other stays.
        var removed = service.Export(written, new SaveEditRequest
        {
            Characters = { new CharacterEdit { EntityId = karlach.EntityId, RemovedPassives = { "Dwarven Resilience" } } }
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story"));
        var k3 = service.Load(Path.Combine(removed.NewSaveFolder, removed.NewSaveName + ".lsv")).Characters.Single(c => c.DisplayName == "Karlach");
        Assert.Equal(new[] { "SuperiorDarkvision" }, k3.ScriptPassives);
    }

    [Fact, Trait("Category", "Core")]
    public void Racial_traits_need_confirmation_and_refusals_write_nothing()
    {
        Assert.True(File.Exists(BeforeAlert), "missing " + BeforeAlert);
        using var dir = new TempDir();
        var copy = Copy(dir, BeforeAlert, "Refusals");
        var service = new SaveService();
        var loaded = service.Load(copy);
        var karlach = loaded.Characters.Single(c => c.DisplayName == "Karlach");
        var laezel = loaded.Characters.Single(c => c.DisplayName == "Lae'zel");

        void Refused(CharacterEdit edit, string expected)
        {
            int before = Directory.Exists(Path.Combine(dir.Path, "story")) ? Directory.GetDirectories(Path.Combine(dir.Path, "story")).Length : 0;
            var ex = Assert.Throws<SaveFormatException>(() => service.Export(copy, new SaveEditRequest { Characters = { edit } },
                Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story")));
            Assert.Contains(expected, ex.Message);
            Assert.Equal(before, Directory.GetDirectories(Path.Combine(dir.Path, "story")).Length);
        }

        Refused(new CharacterEdit { EntityId = karlach.EntityId, AddedPassives = { "Dwarven Resilience" } }, "--confirm-racial-traits");
        Refused(new CharacterEdit { EntityId = karlach.EntityId, AddedPassives = { "Hellish Resistance" }, ConfirmRacialTraits = true }, "from their race");
        Refused(new CharacterEdit { EntityId = laezel.EntityId, AddedPassives = { "Martial Prodigy" }, ConfirmRacialTraits = true }, "from their race");
        Refused(new CharacterEdit { EntityId = karlach.EntityId, AddedPassives = { "Misty Step (Githyanki Psionics)" }, ConfirmRacialTraits = true }, "spell book");
        Refused(new CharacterEdit { EntityId = karlach.EntityId, AddedPassives = { "Keen Senses" }, ConfirmRacialTraits = true }, "from the race itself");
        Refused(new CharacterEdit { EntityId = laezel.EntityId, AddedPassives = { "Superior Darkvision", "Darkvision" }, ConfirmRacialTraits = true }, "Superior Darkvision");
        Refused(new CharacterEdit { EntityId = laezel.EntityId, RemovedPassives = { "Martial Prodigy" } }, "comes from their race");
        Refused(new CharacterEdit { EntityId = karlach.EntityId, RemovedPassives = { "Dwarven Resilience" } }, "nothing to remove");
    }

    [Fact, Trait("Category", "Core")]
    public void Camp_companion_and_a_save_full_of_script_passives_take_a_racial_trait()
    {
        Assert.True(File.Exists(Blighted), "missing " + Blighted);
        using var dir = new TempDir();
        var copy = Copy(dir, Blighted, "Blighted racial");
        var service = new SaveService();
        var loaded = service.Load(copy);
        var gale = loaded.Characters.Single(c => c.DisplayName == "Gale");
        Assert.Equal("Human", SaveService.RaceOf(gale).Family);
        var warnings = SaveService.CheckRacialTraits(gale, new[] { "Superior Darkvision", "Gnome Cunning" }, Array.Empty<string>(), null);
        Assert.Contains(RacialTraitCatalog.GeneralNote, warnings);
        var result = service.Export(copy, new SaveEditRequest
        {
            Characters = { new CharacterEdit { EntityId = gale.EntityId, AddedPassives = { "Superior Darkvision", "Gnome Cunning" }, ConfirmRacialTraits = true } }
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story"));
        var again = service.Load(Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv"));
        var g2 = again.Characters.Single(c => c.DisplayName == "Gale");
        Assert.Equal(gale.ScriptPassives.Concat(new[] { "SuperiorDarkvision", "Gnome_Cunning" }), g2.ScriptPassives);
        foreach (var other in loaded.Characters.Where(c => c.DisplayName != "Gale"))
            Assert.Equal(other.ScriptPassives, again.Characters.Single(c => c.EntityId == other.EntityId).ScriptPassives);
        Assert.Equal(gale.KnownSpells.Select(s => s.Prototype), g2.KnownSpells.Select(s => s.Prototype));
    }

    [Fact, Trait("Category", "Core")]
    public void Game_passive_data_gives_in_game_names_and_unknown_ids_are_refused()
    {
        var loca = new Dictionary<string, string> { ["hDark"] = "Darkvision", ["hDwarf"] = "Dwarven <b>Resilience</b>" };
        var names = GameFeatCatalog.ReadPassiveNames("""
            new entry "Darkvision"
            type "PassiveData"
            data "DisplayName" "hDark;1"

            new entry "Dwarf_DwarvenResilience"
            type "PassiveData"
            data "DisplayName" "hDwarf;2"

            new entry "Dwarf_DwarvenResilience_Child"
            type "PassiveData"
            using "Dwarf_DwarvenResilience"

            new entry "NotAPassive"
            type "StatusData"
            data "DisplayName" "hDark;1"
            """.Replace("\r", ""), loca);
        Assert.Equal("Darkvision", names["Darkvision"]);
        Assert.Equal("Dwarven Resilience", names["Dwarf_DwarvenResilience"]);
        Assert.Equal("Dwarven Resilience", names["Dwarf_DwarvenResilience_Child"]);
        Assert.False(names.ContainsKey("NotAPassive"));

        using var dir = new TempDir();
        string game = WriteGame(dir.Path);
        var catalog = GameFeatCatalog.Read(game);
        Assert.True(catalog.HasPassiveData);
        Assert.Equal("Dwarven Resilience (game)", RacialTraitCatalog.DisplayName(RacialTraitCatalog.FindPassive("Dwarf_DwarvenResilience")!, catalog));
        // Draconic Ancestry keeps its damage type even though the game calls all five the same.
        Assert.Equal("Draconic Ancestry (Fire)", RacialTraitCatalog.DisplayName(RacialTraitCatalog.FindPassive("Dragonborn_Resistance_Fire")!, catalog));
        var gith = RacialTraitCatalog.Race("Githyanki", "");
        Assert.Equal("", RacialTraitCatalog.Check(RacialTraitCatalog.FindPassive("Dwarf_DwarvenResilience")!, "Lae'zel", gith, Array.Empty<string>(), Array.Empty<string>(), catalog).Refuse);
        Assert.Contains("was not found in your installed game", RacialTraitCatalog.Check(RacialTraitCatalog.FindPassive("Halfling_Lucky")!, "Lae'zel", gith, Array.Empty<string>(), Array.Empty<string>(), catalog).Refuse);
    }

    private static string WriteGame(string root)
    {
        string game = Path.Combine(root, "game");
        string data = Path.Combine(game, "Data");
        string src = Path.Combine(root, "src");
        Directory.CreateDirectory(Path.Combine(data, "Localization"));
        Directory.CreateDirectory(src);
        File.WriteAllText(Path.Combine(src, "Feats.lsx"), """
            <?xml version="1.0" encoding="UTF-8"?>
            <save>
              <region id="Feats">
                <node id="root">
                  <children>
                    <node id="Feat">
                      <attribute id="Name" type="FixedString" value="Alert"/>
                      <attribute id="DisplayName" type="TranslatedString" value="Alert"/>
                      <attribute id="PassivesAdded" type="LSString" value="Alert"/>
                      <attribute id="UUID" type="guid" value="f57bd72c-be64-4855-9e3a-bb7d7665e656"/>
                    </node>
                  </children>
                </node>
              </region>
            </save>
            """);
        File.WriteAllText(Path.Combine(src, "Passive.txt"),
            "new entry \"Dwarf_DwarvenResilience\"\ntype \"PassiveData\"\ndata \"DisplayName\" \"hDwarfRes;1\"\n\n"
            + "new entry \"Dragonborn_Resistance_Fire\"\ntype \"PassiveData\"\ndata \"DisplayName\" \"hDraconic;1\"\n");
        var shared = new LSLib.LS.PackageBuildData { Version = LSLib.LS.Enums.PackageVersion.V18, Compression = LSLib.LS.CompressionMethod.LZ4 };
        shared.Files.Add(LSLib.LS.PackageBuildInputFile.CreateFromFilesystem(Path.Combine(src, "Feats.lsx"), "Public/Shared/Feats/Feats.lsx"));
        shared.Files.Add(LSLib.LS.PackageBuildInputFile.CreateFromFilesystem(Path.Combine(src, "Passive.txt"), "Public/Shared/Stats/Generated/Data/Passive.txt"));
        using (var writer = LSLib.LS.PackageWriterFactory.Create(shared, Path.Combine(data, "Shared.pak"))) writer.Write();

        string locaPath = Path.Combine(src, "english.loca");
        var loca = new LSLib.LS.LocaResource
        {
            Entries = new List<LSLib.LS.LocalizedText>
            {
                new() { Key = "hDwarfRes", Version = 1, Text = "Dwarven Resilience (game)" },
                new() { Key = "hDraconic", Version = 1, Text = "Draconic Ancestry" }
            }
        };
        LSLib.LS.LocaUtils.Save(loca, locaPath, LSLib.LS.LocaFormat.Loca);
        var english = new LSLib.LS.PackageBuildData { Version = LSLib.LS.Enums.PackageVersion.V18, Compression = LSLib.LS.CompressionMethod.LZ4 };
        english.Files.Add(LSLib.LS.PackageBuildInputFile.CreateFromFilesystem(locaPath, "Localization/English/english.loca"));
        using (var writer = LSLib.LS.PackageWriterFactory.Create(english, Path.Combine(data, "Localization", "English.pak"))) writer.Write();
        return game;
    }

    private static void AssertViewsLikeGame(NewAgeBlob blob, int entity)
    {
        Assert.True(blob.TryOwnerRow(ScriptPassiveStore.Table, entity, out int row));
        ulong begin = blob.ReadU64(ScriptPassiveStore.Table, row, 0);
        ulong end = blob.ReadU64(ScriptPassiveStore.Table, row, 8);
        Assert.True(end > begin && (end - begin) % 16 == 0);
        for (ulong at = begin; at < end; at += 16)
        {
            var view = blob.ReadData(at, 16).ToArray();
            ulong pointer = BitConverter.ToUInt64(view, 0);
            uint length = BitConverter.ToUInt32(view, 8);
            Assert.InRange(length, 1u, 120u);
            var text = blob.ReadData(pointer, (int)length).ToArray();
            Assert.All(text, b => Assert.True(b >= 0x20 && b < 0x7f));
            Assert.Equal(0u, BitConverter.ToUInt32(view, 12));
        }
    }

    private static int Entity(string lsv, string name) =>
        new SaveService().Load(lsv).Characters.Single(c => c.DisplayName == name).EntityIndex;

    private static NewAgeBlob Blob(string lsv)
    {
        var package = LspkPackage.Read(lsv);
        var globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
        return NewAgeBlob.FromGlobals(globals);
    }

    private static string Copy(TempDir dir, string lsv, string name)
    {
        var folder = Path.Combine(dir.Path, "story", name);
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, name + ".lsv");
        File.Copy(lsv, copy);
        return copy;
    }
}
