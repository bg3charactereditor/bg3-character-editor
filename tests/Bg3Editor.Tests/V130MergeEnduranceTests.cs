using System.Security.Cryptography;
using Bg3Editor.Core;
using Xunit;
using static Bg3Editor.Tests.V130MergeCrossFeatureTests;

namespace Bg3Editor.Tests;

/// <summary>
/// v1.3 merge endurance: the same save is edited again and again (each round edits the previous round's
/// output) with level-ups, background changes and back, skill swaps and back, and racial traits added and
/// removed. After every round the whole expected state of every character is checked, the package is
/// verified, and the round's input file is unchanged.
/// </summary>
public sealed class V130MergeEnduranceTests
{
    private sealed record Expect(int Level, string Background, string Picks, string Passives);

    private static string PassiveKey(PartyMember m) => string.Join(",", m.ScriptPassives.Select(p => p.ToLowerInvariant()).OrderBy(p => p, StringComparer.Ordinal));
    private static Expect Of(PartyMember m) => new(m.Level, m.BackgroundId.ToLowerInvariant(), Picks(m), PassiveKey(m));

    [Fact, Trait("Category", "Release")]
    public void Repeated_mixed_edits_of_one_save_stay_consistent()
    {
        using var dir = new TempDir();
        var source = CopySave(dir, Forest, "Merge endurance");
        var sourceHash = SHA256.HashData(File.ReadAllBytes(source));
        var first = new SaveService().Load(source);
        var expect = first.Characters.ToDictionary(c => c.EntityId, Of);
        string Id(string name) => Named(first, name).EntityId;
        string karlach = Id("Karlach"), tav = Id("Tav Test"), laezel = Id("Lae'zel"), gale = Id("Gale"), shadowheart = Id("Shadowheart");
        string darkvision = TraitId("Darkvision").ToLowerInvariant();
        string resilience = TraitId("Dwarven Resilience").ToLowerInvariant();

        string SetPick(string picks, string key, string skill) =>
            string.Join(",", picks.Split(',').Select(p => p.StartsWith(key + "=", StringComparison.Ordinal) ? key + "=" + skill : p));
        string AddP(string passives, string id) => string.Join(",", passives.Split(',', StringSplitOptions.RemoveEmptyEntries).Append(id).OrderBy(p => p, StringComparer.Ordinal));
        string DropP(string passives, string id) => string.Join(",", passives.Split(',', StringSplitOptions.RemoveEmptyEntries).Where(p => p != id));

        var rounds = new List<(string Name, Func<List<CharacterEdit>> Edits, Action Update)>
        {
            ("level 2", () => new() { new CharacterEdit { EntityId = karlach, LevelUps = { new LevelUpPick { ClassId = Barbarian } } } },
                () => expect[karlach] = expect[karlach] with { Level = 2 }),
            ("level 3 + Tav Acolyte", () => new()
                {
                    new CharacterEdit { EntityId = karlach, LevelUps = { new LevelUpPick { ClassId = Barbarian, SubclassId = Berserker } } },
                    new CharacterEdit { EntityId = tav, NewBackground = "Acolyte", ConfirmBackgroundChange = true, SkillChanges = { new SkillChange("L1:P0:1", Skill("Persuasion")) } }
                },
                () =>
                {
                    expect[karlach] = expect[karlach] with { Level = 3 };
                    expect[tav] = expect[tav] with { Background = BgId("Acolyte").ToLowerInvariant(), Picks = SetPick(expect[tav].Picks, "L1:P0:1", "Persuasion") };
                }),
            ("skills + racial", () => new()
                {
                    new CharacterEdit { EntityId = laezel, SkillChanges = { new SkillChange("L1:P0:0", Skill("History")) } },
                    new CharacterEdit { EntityId = gale, AddedPassives = { "Darkvision" }, ConfirmRacialTraits = true },
                    new CharacterEdit { EntityId = karlach, SkillChanges = { new SkillChange("L1:P0:0", Skill("Nature")) } }
                },
                () =>
                {
                    expect[laezel] = expect[laezel] with { Picks = SetPick(expect[laezel].Picks, "L1:P0:0", "History") };
                    expect[gale] = expect[gale] with { Passives = AddP(expect[gale].Passives, darkvision) };
                    expect[karlach] = expect[karlach] with { Picks = SetPick(expect[karlach].Picks, "L1:P0:0", "Nature") };
                }),
            ("Karlach Sage + Shadowheart racial", () => new()
                {
                    new CharacterEdit { EntityId = karlach, NewBackground = "Sage", ConfirmBackgroundChange = true },
                    new CharacterEdit { EntityId = shadowheart, AddedPassives = { "Dwarven Resilience" }, ConfirmRacialTraits = true }
                },
                () =>
                {
                    expect[karlach] = expect[karlach] with { Background = BgId("Sage").ToLowerInvariant() };
                    expect[shadowheart] = expect[shadowheart] with { Passives = AddP(expect[shadowheart].Passives, resilience) };
                }),
            ("undo Tav and Lae'zel", () => new()
                {
                    new CharacterEdit { EntityId = tav, NewBackground = "Sage", ConfirmBackgroundChange = true, SkillChanges = { new SkillChange("L1:P0:1", Skill("Insight")) } },
                    new CharacterEdit { EntityId = laezel, SkillChanges = { new SkillChange("L1:P0:0", Skill("Survival")) } }
                },
                () =>
                {
                    expect[tav] = expect[tav] with { Background = BgId("Sage").ToLowerInvariant(), Picks = SetPick(expect[tav].Picks, "L1:P0:1", "Insight") };
                    expect[laezel] = expect[laezel] with { Picks = SetPick(expect[laezel].Picks, "L1:P0:0", "Survival") };
                }),
            ("remove racial traits", () => new()
                {
                    new CharacterEdit { EntityId = gale, RemovedPassives = { "Darkvision" }, ConfirmRacialTraits = true },
                    new CharacterEdit { EntityId = shadowheart, RemovedPassives = { "Dwarven Resilience" }, ConfirmRacialTraits = true }
                },
                () =>
                {
                    expect[gale] = expect[gale] with { Passives = DropP(expect[gale].Passives, darkvision) };
                    expect[shadowheart] = expect[shadowheart] with { Passives = DropP(expect[shadowheart].Passives, resilience) };
                }),
            ("Karlach back to Outlander", () => new() { new CharacterEdit { EntityId = karlach, NewBackground = "Outlander", ConfirmBackgroundChange = true, SkillChanges = { new SkillChange("L1:P0:0", Skill("Perception")) } } },
                () => expect[karlach] = expect[karlach] with { Background = BgId("Outlander").ToLowerInvariant(), Picks = SetPick(expect[karlach].Picks, "L1:P0:0", "Perception") }),
        };

        string current = source;
        int n = 0;
        foreach (var (name, edits, update) in rounds)
        {
            n++;
            var inputHash = SHA256.HashData(File.ReadAllBytes(current));
            var request = new SaveEditRequest();
            request.Characters.AddRange(edits());
            var result = new SaveService().Export(current, request, Path.Combine(dir.Path, "backups" + n), Path.Combine(dir.Path, "story"));
            Assert.Equal(inputHash, SHA256.HashData(File.ReadAllBytes(current)));
            Assert.True(Directory.Exists(result.BackupFolder), "round " + n + " made no backup");
            update();
            var written = Written(result);
            AssertValidPackage(written);
            var loaded = new SaveService().Load(written);
            Assert.Equal(expect.Count, loaded.Characters.Count);
            foreach (var m in loaded.Characters)
                Assert.True(expect[m.EntityId] == Of(m), $"round {n} ({name}): {m.DisplayName} expected {expect[m.EntityId]} but read {Of(m)}");
            var k = loaded.Characters.Single(c => c.EntityId == karlach);
            Assert.Equal("", LevelUpWriter.ReadState(loaded.CharacterData!, k.EntityIndex).Problem);
            current = written;
        }

        // Undone edits are back where they started; the source never changed.
        var final = new SaveService().Load(current);
        foreach (var name in new[] { "Tav Test", "Lae'zel", "Gale", "Shadowheart" })
            Assert.Equal(Of(Named(first, name)), Of(Named(final, name)));
        Assert.Equal(Of(Named(first, "Karlach")) with { Level = 3 }, Of(Named(final, "Karlach")));
        Assert.Equal(sourceHash, SHA256.HashData(File.ReadAllBytes(source)));
    }
}
