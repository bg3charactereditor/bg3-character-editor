using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Bg3Editor.Core;
using Xunit;
using static Bg3Editor.Tests.V130MergeCrossFeatureTests;

namespace Bg3Editor.Tests;

/// <summary>
/// Build presets: the embedded build data (every id resolves, every plan validates against the level-up table) and
/// apply-build round trips on the Ref sample saves (apply, save, reload, verify). The Ref saves are read from
/// BG3_LEVELREFS or research/levelrefs/saves; the round trips skip when they are absent.
/// </summary>
[Trait("Category", "Core")]
public sealed class BuildPresetTests
{
    private static readonly Dictionary<int, int> Cost = new() { [8] = 0, [9] = 1, [10] = 2, [11] = 3, [12] = 4, [13] = 5, [14] = 7, [15] = 9 };

    internal static string? RefDir()
    {
        foreach (var d in new[] { Environment.GetEnvironmentVariable("BG3_LEVELREFS"), TestData.P("research/levelrefs/saves") })
            if (!string.IsNullOrWhiteSpace(d) && Directory.Exists(d)) return d;
        return null;
    }

    [Fact]
    public void The_build_data_loads_with_98_builds_grouped_by_starting_class()
    {
        var all = BuildPresetCatalog.All;
        Assert.Equal(98, all.Count);
        Assert.Equal(all.Count, all.Select(b => b.Id).Distinct().Count());
        var groups = BuildPresetCatalog.Groups();
        Assert.Equal(12, groups.Count);
        Assert.Equal(BuildPresetCatalog.ClassOrder, groups.Select(g => g.StartingClass).ToArray());
        foreach (var (cls, builds) in groups)
        {
            Assert.InRange(builds.Count, 1, 10);
            Assert.Equal(builds.Select(b => b.Rank).OrderBy(r => r), builds.Select(b => b.Rank));
            Assert.Equal(builds.Count, builds.Select(b => b.Rank).Distinct().Count());
            Assert.All(builds, b => Assert.Equal(cls, b.StartingClass));
            Assert.All(builds, b => Assert.False(string.IsNullOrWhiteSpace(b.Description)));
        }
    }

    [Fact]
    public void Every_build_id_resolves()
    {
        var errors = new List<string>();
        var invalid = new List<string>();
        foreach (var b in BuildPresetCatalog.All)
        {
            string w = b.Id + ": ";
            if (LevelUpTable.Class(b.StartingClassId)?.Name is not { } startName || LevelUpRules.ClassName(b.StartingClassId) != b.StartingClass)
                errors.Add(w + "starting class " + b.StartingClassId);
            if (b.Levels.Count != 12 || !b.Levels.Select(l => l.Level).SequenceEqual(Enumerable.Range(1, 12))) errors.Add(w + "levels are not 1-12");
            if (!b.Levels[0].ClassId.Equals(b.StartingClassId, StringComparison.OrdinalIgnoreCase)) errors.Add(w + "level 1 is not the starting class");
            foreach (var c in b.ClassSplit)
                if (b.Levels.Count(l => l.Class == c.Class) != c.Levels) errors.Add(w + "split " + c.Class + " " + c.Levels + " does not match the level plan");
            foreach (var l in b.Levels)
            {
                if (LevelUpTable.Class(l.ClassId) == null || LevelUpRules.ClassName(l.ClassId) != l.Class) errors.Add(w + "level " + l.Level + " class " + l.ClassId);
                if (l.SubclassId != null && LevelUpTable.Subclass(l.SubclassId)?.Parent?.Equals(l.ClassId, StringComparison.OrdinalIgnoreCase) != true)
                    errors.Add(w + "level " + l.Level + " subclass " + l.SubclassId + " is not a " + l.Class + " subclass");
                if (l.Feat != null && FeatNames.Display(l.Feat.Id, null) is var fn && (fn == FeatNames.Unknown || fn.Equals(l.Feat.Id, StringComparison.OrdinalIgnoreCase)))
                    errors.Add(w + "level " + l.Level + " feat " + l.Feat.Name + " " + l.Feat.Id);
                foreach (var a in l.Abilities)
                    if (!BuildPresetCatalog.AbilityOrder.Contains(a)) errors.Add(w + "level " + l.Level + " ability " + a);
                if (l.Feat?.Id == LevelUpRules.AbilityImprovementFeat && l.Abilities.Count is not (0 or 2)) errors.Add(w + "level " + l.Level + " Ability Improvement picks");
            }
            foreach (var (cls, s) in b.Subclasses)
                if (LevelUpTable.Subclass(s.Id) is not { } sub || sub.Parent == null || LevelUpRules.ClassName(sub.Parent) != cls) errors.Add(w + "subclass " + cls + " " + s.Name + " " + s.Id);
            if (b.BackgroundId.Length > 0 && BackgroundCatalog.Find(b.BackgroundId) == null) errors.Add(w + "background " + b.BackgroundId);
            foreach (var s in b.Skills.Concat(b.Expertise))
                if (!LevelUpChoiceRules.SkillNamesInGameOrder.Contains(s)) errors.Add(w + "skill " + s);
            if (!RacialTraitCatalog.Race(b.RaceForLookup, null).Known) errors.Add(w + "race " + b.Race);
            // 27-point buy, 8-15, plus a +2/+1 racial bonus.
            var pb = b.PointBuyArray;
            bool valid = pb.All(v => v >= 8 && v <= 15) && pb.Sum(v => Cost[v]) == 27 && b.RacialBonusArray.OrderByDescending(v => v).SequenceEqual(new[] { 2, 1, 0, 0, 0, 0 });
            Assert.Equal(valid, b.PointBuyValid);
            if (!valid)
            {
                // Not guessed: the planner leaves the scores alone and says why.
                invalid.Add(b.Id);
                var (m, st) = FreshLevel1(b);
                var plan = BuildPlanner.Plan(b, m, st, null, new BuildPlanOptions());
                if (plan.ScoresChange || !plan.ScoreNotes.Any(n => n.Contains("not a valid 27-point buy"))) errors.Add(w + "invalid point buy was not left alone");
            }
        }
        Assert.True(errors.Count == 0, string.Join(Environment.NewLine, errors));
        // The guide's invalid spread for fighter-land-druid is replaced by the nearest valid 27-point buy, marked suggested.
        Assert.Empty(invalid);
        var druid = BuildPresetCatalog.Find("fighter-land-druid")!;
        Assert.False(string.IsNullOrWhiteSpace(druid.PointBuySuggested));
        var (dm, ds) = FreshLevel1(druid);
        Assert.Contains(BuildPlanner.Plan(druid, dm, ds, null, new BuildPlanOptions()).ScoreNotes, n => n.StartsWith("Suggested: "));
    }

    [Fact]
    public void Suggested_picks_are_stored_with_a_reason()
    {
        var picks = BuildPresetCatalog.All.SelectMany(b => b.Levels).SelectMany(l => l.Picks).Where(p => p.Suggested).ToList();
        Assert.True(picks.Count >= 250, "suggested picks: " + picks.Count);
        Assert.All(picks, p => Assert.False(string.IsNullOrWhiteSpace(p.Reason), p.Name));
    }

    [Fact]
    public void Every_gear_item_is_in_the_built_in_library_and_fits_its_slot()
    {
        var doc = BuildPresetCatalog.GearDocument();
        var errors = GearSetCatalog.Validate(doc);
        Assert.True(errors.Count == 0, string.Join(Environment.NewLine, errors.Take(40)));
        Assert.All(BuildPresetCatalog.All, b => Assert.Equal(new[] { 1, 2, 3 }, b.GearSets.Select(s => s.Act).ToArray()));
        Assert.True(doc.Builds.Sum(b => b.GearSets.Sum(s => s.Items.Count)) > 2500);
        // Items the editor refuses with the game installed are left out, with the reason, never offered.
        Assert.All(doc.Builds.SelectMany(b => b.GearSets).SelectMany(s => s.Items.Concat(s.Items.SelectMany(i => i.Alternatives ?? new List<GearItem>()))),
            i => Assert.False(BuildPresetCatalog.RefusedTemplates.ContainsKey(i.Template)));
        Assert.Contains(BuildPresetCatalog.All.SelectMany(b => b.GearLeftOut), l => l.Name == "Bhaalist Armour" && l.Reason.Contains("game installed"));
    }

    /// <summary>A fresh level-1 character of the build's starting class (subclass at level 1 where the class picks it then).</summary>
    internal static (PartyMember Member, LevelUpWriter.State State) FreshLevel1(BuildPreset b)
    {
        string E = LevelUpRecords.EmptyGuid;
        string sub = LevelUpRules.SubclassLevelFor(b.StartingClassId) == 1 && b.Subclasses.TryGetValue(b.StartingClass, out var s) ? s.Id : E;
        var bg = BackgroundCatalog.Find(b.BackgroundId);
        var prof = new HashSet<string>(b.Skills.Concat(bg?.Skills ?? Array.Empty<string>()), StringComparer.Ordinal);
        var exp = new HashSet<string>(b.StartingClass == "Rogue" ? b.Expertise.Take(2).ToList() : new List<string>(), StringComparer.Ordinal);
        var state = new LevelUpWriter.State
        {
            History = new List<LevelUpRecords.LevelEntry> { new() { CharacterLevel = 1, ClassId = b.StartingClassId, ClassLevel = 1, SubclassId = sub, FeatId = E, Choices = new() } },
            Classes = new List<LevelUpRecords.ClassEntry> { new(b.StartingClassId, sub, 1, 0) },
            Level = 1, HasCreationCopy = true, Problem = "", Proficient = prof, Expert = exp,
            // Background and level 1 skills: the ones Expertise the editor writes sticks on.
            ExpertiseReady = new HashSet<string>(prof, StringComparer.Ordinal)
        };
        var member = new PartyMember
        {
            EntityId = "fresh", EntityIndex = 0, DisplayName = "Fresh " + b.StartingClass, Role = "Custom", InParty = true,
            Level = 1, EntitledLevel = 1, Race = b.RaceForLookup, BackgroundId = b.BackgroundId,
            BaseAbilities = AbilityScores.FromArray(b.PointBuyArray), AbilityBonuses = b.RacialBonusArray, Abilities = AbilityScores.FromArray(b.StartingScores)
        };
        return (member, state);
    }

    /// <summary>Short reason group for a refused pick, for the report.</summary>
    internal static string Category(string reason) =>
        reason.Contains("asks for choices of its own") ? "feat with its own choices"
        : reason.Contains("does not say which abilities") ? "Ability Improvement picks not named by the guide"
        : Regex.IsMatch(reason, "needs .* skill proficienc") ? "skill picks not named by the build"
        : Regex.IsMatch(reason, "needs .*Expertise") ? "Expertise picks not named by the build"
        : reason.Contains("Bladesinger's weapon") ? "Bladesinger's weapon not named by the guide"
        : Regex.IsMatch(reason, "needs .*(spell|cantrip|Arcane Shot)") ? "spells or cantrips not named by the guide"
        : Regex.IsMatch(reason, "needs .*fighting style") ? "fighting style not named by the guide"
        : Regex.IsMatch(reason, "needs ") ? "other class picks not named by the guide"
        : reason.Contains("does not name") ? "subclass or feat not named by the guide"
        : reason.Contains("cannot write the") || reason.Contains("cannot write yet") || reason.Contains("editor cannot") ? "refused by the editor (no game-made example yet)"
        : "other: " + reason;

    /// <summary>Plans every build from a fresh level-1 character to 12 and writes the report. Returns (id, full, levels written, reason).</summary>
    internal static List<(string Id, bool Full, int Levels, string Reason)> PlanAll(GameFeatCatalog? catalog)
    {
        var rows = new List<(string, bool, int, string)>();
        foreach (var b in BuildPresetCatalog.All)
        {
            var (member, state) = FreshLevel1(b);
            var plan = BuildPlanner.Plan(b, member, state, catalog, new BuildPlanOptions { LevelTo12 = true });
            Assert.Equal("", plan.Conflict);
            // Every planned level validates against the level-up table, in one go.
            if (plan.LevelUps.Count > 0) LevelUpWriter.Validate(state, plan.LevelUps, 12, member.DisplayName, catalog);
            Assert.Equal(plan.LevelUps.Count, plan.Levels.Count(l => l.Status == "apply"));
            Assert.Equal(11, plan.Levels.Count(l => l.Status is "apply" or "left"));
            // Every suggestion is one of the legal options the level offers, with a reason.
            Assert.All(plan.Suggestions, s => { Assert.Contains(s.Chosen, s.Options); Assert.False(string.IsNullOrWhiteSpace(s.Reason), b.Id + " " + s.Key); });
            rows.Add((b.Id, plan.AppliesFully, plan.LevelUps.Count, plan.LeftForGame.FirstOrDefault() ?? ""));
        }
        return rows;
    }

    internal static void WriteReport(string title, List<(string Id, bool Full, int Levels, string Reason)> rows)
    {
        var lines = new List<string> { "# " + title, "", "Fully applied (levels 2-12 written): " + rows.Count(r => r.Full) + " of " + rows.Count, "" };
        foreach (var g in rows.Where(r => !r.Full).GroupBy(r => Category(r.Reason)).OrderByDescending(g => g.Count()))
            lines.Add("- " + g.Key + ": " + g.Count() + " (" + string.Join(", ", g.Select(r => r.Id)) + ")");
        lines.Add("");
        foreach (var r in rows) lines.Add(r.Id + "\t" + (r.Full ? "full" : "partial") + "\t" + r.Levels + "\t" + r.Reason);
        var path = Environment.GetEnvironmentVariable("BG3_BUILD_REPORT") ?? Path.Combine(Path.GetTempPath(), "build-presets-report");
        Directory.CreateDirectory(path);
        File.WriteAllLines(Path.Combine(path, (catalogSuffix(title)) + ".md"), lines);
        static string catalogSuffix(string t) => t.Contains("game data") ? "with-game-data" : "without-game";
    }

    [Fact]
    public void Every_build_plan_validates_against_the_level_up_table_from_a_fresh_level_1_character()
    {
        var rows = PlanAll(null);
        WriteReport("Build presets from a fresh level-1 character, without the game installed", rows);
        Assert.Equal(98, rows.Count);
        // Snapshot: builds whose levels 2-12 the editor writes completely without the game installed.
        Assert.True(rows.Count(r => r.Full) >= 80, "fully applied: " + rows.Count(r => r.Full));
        Assert.All(rows.Where(r => !r.Full), r => Assert.DoesNotContain("other: ", Category(r.Reason)));
    }

    [Fact]
    public void Feats_with_an_ability_pick_get_one_ability()
    {
        // v1.3.0: feats with their own picks are unlocked. A +1 feat (Athlete, Tavern Brawler, the armour feats...) gets the
        // ability the guide names or a suggested one, and the build still applies.
        int featAbility = 0;
        foreach (var b in BuildPresetCatalog.All)
        {
            var (m, st) = FreshLevel1(b);
            var plan = BuildPlanner.Plan(b, m, st, null, new BuildPlanOptions { LevelTo12 = true });
            foreach (var p in plan.LevelUps.Where(p => !string.IsNullOrEmpty(p.FeatId) && !p.FeatId!.Equals(LevelUpRules.AbilityImprovementFeat, StringComparison.OrdinalIgnoreCase)
                         && LevelUpTable.FeatGroups(p.FeatId!).Any(g => g.Kind == "Ability")))
            {
                Assert.Single(p.Abilities);
                featAbility++;
            }
            Assert.All(plan.Suggestions.Where(s => s.Kind == "Ability"), s => { Assert.Contains(s.Chosen, s.Options); Assert.Contains("ability", s.Reason); });
        }
        Assert.True(featAbility >= 5, "feat ability picks: " + featAbility);
        // Draconic Ancestry on a Dragonborn changes the look with no game-made save yet: the build stops there with the
        // reason (it used to pass the plan and fail on save).
        var sorc = BuildPresetCatalog.Find("paladin-sorcadin")!;
        var (dm, dst) = FreshLevel1(sorc);
        dm.Race = "Dragonborn";
        var dplan = BuildPlanner.Plan(sorc, dm, dst, null, new BuildPlanOptions { LevelTo12 = true });
        Assert.False(dplan.AppliesFully);
        Assert.Contains("different look", dplan.LeftForGame.First());
        foreach (var id in new[] { "barb-throwzerker", "barb-giant-thrower", "druid-moon", "fighter-ek-thrower" })
        {
            var b = BuildPresetCatalog.Find(id)!;
            var (m, st) = FreshLevel1(b);
            Assert.True(BuildPlanner.Plan(b, m, st, null, new BuildPlanOptions { LevelTo12 = true }).AppliesFully, id);
        }
    }

    [Fact]
    public void Every_build_plan_validates_with_the_installed_game_feat_data()
    {
        string? folder = Environment.GetEnvironmentVariable("BG3_GAME_FOLDER");
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return; // the game is optional
        var catalog = GameFeatCatalog.Read(folder);
        var rows = PlanAll(catalog);
        WriteReport("Build presets from a fresh level-1 character, with the installed game data", rows);
        Assert.True(rows.Count(r => r.Full) >= PlanAll(null).Count(r => r.Full));
    }

    [Fact]
    public void Guide_pick_names_match_level_up_options()
    {
        var opts = new[] { "Projectile_EldritchBlast", "Target_HoldPerson", "FightingStyle_Defense", "Metamagic_Twinned", "Projectile_MagicMissile" };
        Assert.Equal("Projectile_EldritchBlast", BuildPlanner.Match(opts, new BuildPresetPick { Name = "Eldritch Blast" }));
        Assert.Equal("Target_HoldPerson", BuildPlanner.Match(opts, new BuildPresetPick { Name = "x", Id = "Target_HoldPerson" }));
        Assert.Equal("FightingStyle_Defense", BuildPlanner.Match(opts, new BuildPresetPick { Name = "Defence" }));
        Assert.Null(BuildPlanner.Match(opts, new BuildPresetPick { Name = "Fireball" }));
    }

    // ---- round trips on the Ref saves --------------------------------------------------------------------

    internal sealed record Applied(string Written, BuildPlan Plan, CharacterEdit Edit, ExportResult Result, LevelUpWriter.State Before);

    /// <summary>Plans the build for one character, queues everything (level to 12, Act gear with Equip it for me), saves and reloads.</summary>
    internal static Applied Apply(TempDir dir, string lsv, string who, BuildPreset b, int act = 3, bool equip = true, bool racial = true, bool background = true, bool layout = true)
    {
        var svc = new SaveService();
        var src = CopySave(dir, lsv, "Build " + b.Id);
        var hash = SHA256.HashData(File.ReadAllBytes(src));
        var loaded = svc.Load(src);
        var member = Named(loaded, who);
        var state = LevelUpWriter.ReadState(loaded.CharacterData!, member.EntityIndex);
        var plan = BuildPlanner.Plan(b, member, state, null, new BuildPlanOptions { LevelTo12 = true, KeepBackground = !background });
        var choices = new BuildPlanner.Choices { Background = background };
        if (racial && plan.RacialOffers.Count > 0) choices.RacialPassives.Add(plan.RacialOffers[0].Id);
        if (act > 0)
        {
            var ctx = new GearCharacterContext
            {
                Name = member.DisplayName, Level = member.Level, EntitledLevel = member.EntitledLevel,
                BaseAbilities = member.BaseAbilities.ToArray(), AbilityBonuses = member.AbilityBonuses.ToArray(),
                Equip = GearEquipSetup.Character(loaded, member)
            };
            var (templates, stats) = GearInventoryReader.Carried(loaded, member);
            ctx.OwnedTemplates = templates; ctx.OwnedStats = stats;
            var preview = BuildPresetGear.Preview(b, act, ctx);
            var (adds, _, keep) = BuildPresetGear.Additions(preview, equip, ctx.Equip);
            choices.Gear = adds;
            choices.EquipKeepTemplates = keep;
        }
        var edit = BuildPlanner.ToEdit(plan, member, choices);
        var result = svc.Export(src, new SaveEditRequest { Characters = { edit } }, Path.Combine(dir.Path, "b"), Path.Combine(dir.Path, "story"));
        Assert.Equal(hash, SHA256.HashData(File.ReadAllBytes(src)));
        var written = Written(result);
        if (layout) AssertValidPackage(written);
        else SameLayoutAsSource(src, written);
        return new Applied(written, plan, edit, result, state);
    }

    /// <summary>For edits made in place on a game-made save: the checksum is right and the layout is either the game's packing or exactly what the game wrote.</summary>
    internal static void SameLayoutAsSource(string src, string written)
    {
        static string Layout(string lsv)
        {
            var blob = NewAgeBlob.FromGlobals(LsfDocument.Read(LspkPackage.Read(lsv).Require("Globals.lsf").Uncompressed));
            blob.VerifyChecksum();
            try { blob.VerifyGameLayout(); return "ok"; } catch (SaveFormatException e) { return e.Message; }
        }
        var after = Layout(written);
        if (after != "ok") Assert.Equal(Layout(src), after);
    }

    /// <summary>Reads the new save back and checks every queued piece is there.</summary>
    internal static void Verify(Applied a, string who, bool layout = true)
    {
        var after = new SaveService().Load(a.Written);
        if (layout) after.CharacterData!.VerifyGameLayout();
        var m = Named(after, who);
        var b = a.Plan.Build;
        var st2 = LevelUpWriter.ReadState(after.CharacterData!, m.EntityIndex);
        Assert.Equal("", st2.Problem);
        Assert.Equal(a.Before.Level + a.Plan.LevelUps.Count, st2.Level);
        var newLevels = st2.History.Skip(a.Before.Level).ToList();
        for (int i = 0; i < a.Plan.LevelUps.Count; i++)
        {
            var p = a.Plan.LevelUps[i];
            Assert.Equal(p.ClassId, newLevels[i].ClassId, StringComparer.OrdinalIgnoreCase);
            Assert.Equal(p.FeatId ?? LevelUpRecords.EmptyGuid, newLevels[i].FeatId, StringComparer.OrdinalIgnoreCase);
            Assert.Equal(p.Choices.Concat(p.Abilities).OrderBy(x => x, StringComparer.Ordinal),
                newLevels[i].Choices.Where(c => c.Kind != "Ability" || p.Abilities.Count > 0).SelectMany(c => c.Values).Where(v => !v.StartsWith(" (replaces", StringComparison.Ordinal) && !v.Contains(" (replaces ")).OrderBy(x => x, StringComparer.Ordinal));
        }
        if (a.Plan.Conflict.Length == 0)
        {
            // The classes now match the build's first levels, with the build's subclasses.
            foreach (var c in st2.Classes)
            {
                Assert.Equal(b.Levels.Take(st2.Level).Count(l => l.ClassId.Equals(c.ClassId, StringComparison.OrdinalIgnoreCase)), c.Level);
                var bs = b.Subclasses.Values.FirstOrDefault(s => LevelUpTable.Subclass(s.Id)?.Parent?.Equals(c.ClassId, StringComparison.OrdinalIgnoreCase) == true);
                if (bs != null && c.SubclassId != LevelUpRecords.EmptyGuid && b.Levels.Take(st2.Level).Any(l => l.SubclassId != null && l.ClassId.Equals(c.ClassId, StringComparison.OrdinalIgnoreCase)))
                    Assert.Equal(bs.Id, c.SubclassId, StringComparer.OrdinalIgnoreCase);
            }
        }
        if (a.Edit.Level is int lv) Assert.Equal(lv, Math.Max(m.Level, m.EntitledLevel));
        if (a.Edit.BaseAbilities != null) Assert.Equal(a.Plan.Scores.Select(s => s.NewBase), m.BaseAbilities.ToArray());
        if (a.Edit.NewBackground != null) Assert.Equal(a.Edit.NewBackground, m.BackgroundId, StringComparer.OrdinalIgnoreCase);
        foreach (var c in a.Edit.SkillChanges) Assert.Equal(c.NewSkill, m.Skills!.Choices.Single(x => x.Key == c.Key).Skill);
        foreach (var p in a.Edit.AddedPassives) Assert.Contains(p, m.ScriptPassives, StringComparer.OrdinalIgnoreCase);
        int asked = a.Edit.AddedItems?.Count ?? 0;
        Assert.Equal(asked, a.Result.ItemsAdded + a.Result.SkippedItems.Sum(s => s.Count));
        Assert.True(a.Result.ItemsEquipped <= (a.Edit.AddedItems?.Count(i => i.EquipGearSlot.Length > 0) ?? 0));
    }

    public static IEnumerable<object[]> RoundTrips() => new[]
    {
        // Fresh level 1 to 12, every level written.
        new object[] { "Ref Base L1", "Gale", "wizard-necromancer" },
        new object[] { "Ref Base L1", "Astarion", "rogue-swashbuckler" },
        new object[] { "Ref Base L1", "Shadowheart", "cleric-trickery-shadow" },
        // Partial: stops at the first level the build does not name; the rest is left for the game.
        new object[] { "Ref Base L1", "Lae'zel", "fighter-champion" },
        // Conflict: a different subclass already taken; scores, background, skills and gear only.
        new object[] { "Ref Base L1", "Shadowheart", "cleric-life" },
    };

    /// <summary>
    /// Two characters in one save: the first gets Act gear, which packs the character block, and the second then gets a racial
    /// passive. The block was left with the passive table out of the game's order; it is now packed again.
    /// </summary>
    [Fact, Trait("Category", "Core")]
    public void A_passive_after_another_characters_gear_keeps_the_game_layout()
    {
        var dir0 = RefDir();
        if (dir0 == null) return;
        using var dir = new TempDir();
        var svc = new SaveService();
        var src = CopySave(dir, Path.Combine(dir0, "Ref Rogue 7 - After.lsv"), "Two characters");
        var loaded = svc.Load(src);
        var minthara = Named(loaded, "Minthara");
        var halsin = Named(loaded, "Halsin");
        var b = BuildPresetCatalog.Find("ranger-gloomstalker-pure")!;
        var state = LevelUpWriter.ReadState(loaded.CharacterData!, minthara.EntityIndex);
        var plan = BuildPlanner.Plan(b, minthara, state, null, new BuildPlanOptions { KeepBackground = true });
        var ctx = new GearCharacterContext
        {
            Name = minthara.DisplayName, Level = minthara.Level, EntitledLevel = minthara.EntitledLevel,
            BaseAbilities = minthara.BaseAbilities.ToArray(), AbilityBonuses = minthara.AbilityBonuses.ToArray(),
            Equip = GearEquipSetup.Character(loaded, minthara)
        };
        var (templates, stats) = GearInventoryReader.Carried(loaded, minthara);
        ctx.OwnedTemplates = templates; ctx.OwnedStats = stats;
        var (adds, _, keep) = BuildPresetGear.Additions(BuildPresetGear.Preview(b, 2, ctx), false, ctx.Equip);
        Assert.NotEmpty(adds);
        var gear = BuildPlanner.ToEdit(plan, minthara, new BuildPlanner.Choices { Background = false, Gear = adds, EquipKeepTemplates = keep });
        gear.SkillChanges.Clear();
        gear.LevelUps.Clear();
        var passive = new CharacterEdit { EntityId = halsin.EntityId, AddedPassives = { "Gnome_Cunning" }, ConfirmRacialTraits = true };
        var result = svc.Export(src, new SaveEditRequest { Characters = { gear, passive } }, Path.Combine(dir.Path, "b"), Path.Combine(dir.Path, "story"));
        var written = Written(result);
        AssertValidPackage(written);
        Assert.True(result.ItemsAdded > 0);
        Assert.Contains("Gnome_Cunning", Named(svc.Load(written), "Halsin").ScriptPassives, StringComparer.OrdinalIgnoreCase);
    }

    public static IEnumerable<object[]> KeepBackgroundCases() => new[]
    {
        new object[] { "Ref Base L1", "Gale", "wizard-divination" },
        new object[] { "Ref Base L1", "Shadowheart", "cleric-life" },
        new object[] { "Ref Rogue 11 - After", "Minthara", "bard-swords-single" },
        new object[] { "Ref Paladin 10 - After", "Halsin", "druid-moon" },
    };

    /// <summary>
    /// With "Change the background" unticked and "Change skill picks" ticked, the skill picks were planned against the build's
    /// background, so saving was refused ("Arcana already comes from Sage background ..."). They are now planned against the
    /// background the character keeps, and the save goes through with the background unchanged.
    /// </summary>
    [Theory, MemberData(nameof(KeepBackgroundCases))]
    public void Build_without_its_background_plans_skills_for_the_kept_background(string save, string who, string buildId)
    {
        var dir0 = RefDir();
        if (dir0 == null) return;
        var b = BuildPresetCatalog.Find(buildId)!;
        var lsv = Path.Combine(dir0, save + ".lsv");
        var before = Named(new SaveService().Load(lsv), who).BackgroundId;
        using var dir = new TempDir();
        var a = Apply(dir, lsv, who, b, act: 0, racial: false, background: false, layout: false);
        Assert.NotNull(a.Plan.NewBackgroundId);
        Assert.Null(a.Edit.NewBackground);
        Verify(a, who, layout: false);
        Assert.Equal(before, Named(new SaveService().Load(a.Written), who).BackgroundId, StringComparer.OrdinalIgnoreCase);
    }

    [Theory, MemberData(nameof(RoundTrips))]
    public void Apply_build_round_trip_on_the_reference_saves(string save, string who, string buildId)
    {
        var dir0 = RefDir();
        if (dir0 == null) return;
        var b = BuildPresetCatalog.Find(buildId) ?? throw new InvalidOperationException("no build " + buildId);
        using var dir = new TempDir();
        var a = Apply(dir, Path.Combine(dir0, save + ".lsv"), who, b);
        Verify(a, who);
        if (buildId == "cleric-life") { Assert.NotEqual("", a.Plan.Conflict); Assert.Empty(a.Edit.LevelUps); }
    }
}
