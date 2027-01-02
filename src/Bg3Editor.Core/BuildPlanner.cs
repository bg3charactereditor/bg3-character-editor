namespace Bg3Editor.Core;

/// <summary>What the user may switch on or off before a build is queued.</summary>
public sealed class BuildPlanOptions
{
    /// <summary>Level up to 12: raises the offered level to 12 (the same edit as typing 12 in the Level box) and plans every level to 12.</summary>
    public bool LevelTo12 { get; set; }
    /// <summary>The level the game will offer after this session's pending edits (the Level box), when known.</summary>
    public int? OfferedLevel { get; set; }
    /// <summary>Background id already queued on the Character tab (skills are planned against it).</summary>
    public string? QueuedBackgroundId { get; set; }
    /// <summary>Choices made in the preview's drop-downs for suggested picks (BuildSuggestion.Key to option).</summary>
    public Dictionary<string, string> Overrides { get; set; } = new(StringComparer.Ordinal);
    /// <summary>Recompute every suggestion instead of using the ones stored with the build (used to regenerate them).</summary>
    public bool IgnoreStoredSuggestions { get; set; }
    /// <summary>The build's background change is not applied ("Change the background" unticked in the preview): skill picks
    /// and level-up Expertise are planned against the background the character keeps (or the one queued on the Character tab).
    /// NewBackgroundId still names the build's background so the preview can offer it.</summary>
    public bool KeepBackground { get; set; }
}

public sealed class BuildLevelLine
{
    public required int Level { get; init; }
    public required string ClassName { get; init; }
    /// <summary>"taken" (already on the character), "apply" (the editor writes it), "left" (left for the game's level-up screen), "later" (above the target level).</summary>
    public required string Status { get; init; }
    public required string Text { get; init; }
    public override string ToString() => "Level " + Level + " " + ClassName + ": " + Text;
}

/// <summary>Everything one build would change on one character. Nothing is written by making a plan.</summary>
public sealed class BuildPlan
{
    public required BuildPreset Build { get; init; }
    public required string CharacterName { get; init; }
    public int CurrentLevel { get; set; }
    public int OfferedLevel { get; set; }
    public int TargetLevel { get; set; }
    /// <summary>The new offered level when "level up to 12" raises it; null when the level box stays.</summary>
    public int? RaiseLevelTo { get; set; }

    public List<GearScoreChange> Scores { get; } = new();
    public List<string> ScoreNotes { get; } = new();
    public bool ScoresLower => Scores.Any(s => s.Lowers);
    public bool ScoresChange => Scores.Any(s => s.NewBase != s.CurrentBase);

    public List<LevelUpPick> LevelUps { get; } = new();
    public List<BuildLevelLine> Levels { get; } = new();
    /// <summary>Picks the editor does not write, each with its reason: "left for the game's level-up screen".</summary>
    public List<string> LeftForGame { get; } = new();
    /// <summary>Why the character's existing levels and the build disagree (empty when they agree).</summary>
    public string Conflict { get; set; } = "";
    public List<string> LevelNotes { get; } = new();

    public string? NewBackgroundId { get; set; }
    public string BackgroundNote { get; set; } = "";
    /// <summary>Picks the guide does not name, filled with suggestions (changeable in the preview).</summary>
    public List<BuildSuggestion> Suggestions { get; } = new();

    public List<SkillChange> SkillChanges { get; } = new();
    public List<string> SkillLines { get; } = new();

    public string RaceNote { get; set; } = "";
    public List<RacialTrait> RacialOffers { get; } = new();
    public List<string> RacialNotes { get; } = new();

    public List<string> GearNotes { get; } = new();

    /// <summary>True when every level up to the target, the background and the skills can be written as the build says.</summary>
    public bool AppliesFully => Conflict.Length == 0 && LeftForGame.Count == 0;
}

/// <summary>
/// Turns a build preset into the editor's existing edits for one character: base ability scores (point buy; the
/// character's own racial +2/+1 stays), level-ups through LevelUpWriter (validated the same way as the level-up
/// section), a background change, skill-pick changes through SkillProficiencyService, optional racial passives and
/// gear through the gear-set preview and "Equip it for me". Anything the editor cannot write, or the build does not
/// name, is listed as left for the game's level-up screen; nothing is guessed.
/// </summary>
public static class BuildPlanner
{
    private const string E = LevelUpRecords.EmptyGuid;

    public static BuildPlan Plan(BuildPreset b, PartyMember member, LevelUpWriter.State? state, GameFeatCatalog? catalog, BuildPlanOptions? options = null)
    {
        options ??= new BuildPlanOptions();
        var plan = new BuildPlan { Build = b, CharacterName = member.DisplayName };
        PlanScores(plan, b, member);
        PlanBackground(plan, b, member);
        PlanLevels(plan, b, member, state, catalog, options);
        PlanSkills(plan, b, member, state, options);
        PlanRace(plan, b, member, catalog);
        foreach (var g in b.GearLeftOut)
            plan.GearNotes.Add("Act " + g.Act + ": " + g.Name + " is not offered (" + g.Reason + ").");
        return plan;
    }

    // ---- ability scores -------------------------------------------------------------------------------------

    private static void PlanScores(BuildPlan plan, BuildPreset b, PartyMember member)
    {
        var bonus = member.AbilityBonuses ?? new int[6];
        var cur = member.BaseAbilities.ToArray();
        if (!b.PointBuyValid)
        {
            for (int i = 0; i < 6; i++)
                plan.Scores.Add(new GearScoreChange { Ability = BuildPresetCatalog.AbilityOrder[i], CurrentBase = cur[i], NewBase = cur[i], Bonus = bonus.Length > i ? bonus[i] : 0 });
            plan.ScoreNotes.Add("The guide's ability spread (" + string.Join(", ", BuildPresetCatalog.AbilityOrder.Select((a, i) => a + " " + b.PointBuyArray[i]))
                + ") is not a valid 27-point buy, so the editor leaves the ability scores as they are instead of guessing.");
            return;
        }
        for (int i = 0; i < 6; i++)
            plan.Scores.Add(new GearScoreChange { Ability = BuildPresetCatalog.AbilityOrder[i], CurrentBase = cur[i], NewBase = b.PointBuyArray[i], Bonus = bonus.Length > i ? bonus[i] : 0 });
        if (b.PointBuySuggested.Length > 0) plan.ScoreNotes.Add("Suggested: " + b.PointBuySuggested);
        var want = b.RacialBonusArray;
        bool sameBonus = Enumerable.Range(0, 6).All(i => (bonus.Length > i ? bonus[i] : 0) == want[i]);
        string buildBonus = string.Join(", ", BuildPresetCatalog.AbilityOrder.Select((a, i) => (a, v: want[i])).Where(x => x.v != 0).Select(x => x.a + " +" + x.v));
        plan.ScoreNotes.Add("Point buy (27 points): " + string.Join(", ", BuildPresetCatalog.AbilityOrder.Select((a, i) => a + " " + b.PointBuyArray[i]))
            + ". The build puts its racial bonus on " + (buildBonus.Length > 0 ? buildBonus : "nothing") + (b.RacialBonusInferred ? " (the guide did not say; worked out so the spread costs 27)" : "") + ".");
        if (!sameBonus)
            plan.ScoreNotes.Add("The editor writes the point-buy part only and keeps " + member.DisplayName + "'s own +2/+1, which is on different abilities, so the sheet will show: "
                + string.Join(", ", plan.Scores.Select(s => s.Ability + " " + s.NewShown)) + " (the build's starting scores are " + string.Join(", ", BuildPresetCatalog.AbilityOrder.Select((a, i) => a + " " + b.StartingScores[i])) + ").");
        if (plan.ScoresLower)
        {
            plan.ScoreNotes.Add("Some scores go down: " + string.Join(", ", plan.Scores.Where(s => s.Lowers).Select(s => s.Ability + " " + s.CurrentShown + " to " + s.NewShown)) + ".");
        }
        if (!plan.ScoresChange) plan.ScoreNotes.Add("The base ability scores already match the build.");
        plan.ScoreNotes.Add("Ability Improvement feats taken on level-ups come on top of these; the game adds them when the save loads.");
    }

    // ---- background -----------------------------------------------------------------------------------------

    private static void PlanBackground(BuildPlan plan, BuildPreset b, PartyMember member)
    {
        if (string.IsNullOrWhiteSpace(b.BackgroundId) && string.IsNullOrWhiteSpace(b.Background)) { plan.BackgroundNote = "The build does not name a background."; return; }
        var want = BackgroundCatalog.Find(b.BackgroundId) ?? BackgroundCatalog.Find(b.Background);
        if (want == null) { plan.BackgroundNote = "The build's background (" + b.Background + ") is not one the editor knows, so it is left as it is."; return; }
        if (want.DarkUrgeOnly && !want.Id.Equals(member.BackgroundId, StringComparison.OrdinalIgnoreCase))
        { plan.BackgroundNote = "The build uses the Haunted One background, which belongs to the Dark Urge only; the game never gives it to anyone else, so the background is left as it is."; return; }
        if (want.Id.Equals(member.BackgroundId, StringComparison.OrdinalIgnoreCase)) { plan.BackgroundNote = member.DisplayName + " already has the " + want.DisplayName + " background."; return; }
        string? blocked = BackgroundCatalog.BlockReason(member.BackgroundRole, member.DisplayName);
        if (blocked == null && !member.CanChangeBackground) blocked = member.DisplayName + "'s own id could not be found in this save, so the background cannot be changed.";
        if (blocked != null) { plan.BackgroundNote = "The build uses " + want.DisplayName + ", but " + blocked; return; }
        plan.NewBackgroundId = want.Id;
        plan.BackgroundNote = "Background: " + (BackgroundCatalog.NameOf(member.BackgroundId) is { Length: > 0 } cur ? cur : "unknown") + " to " + want.DisplayName + " (skills " + want.SkillText + "). You confirm the background warning when you save.";
    }

    // ---- levels ---------------------------------------------------------------------------------------------

    private static string Compact(string s)
    {
        string c = new string((s ?? "").Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
        // British and US spellings of the same pick ("Defence" / "Defense").
        foreach (var (uk, us) in new[] { ("defence", "defense"), ("duelling", "dueling"), ("armour", "armor"), ("honour", "honor"), ("fightingstyle", "") })
            c = c.Replace(uk, us);
        return c;
    }

    /// <summary>The option a build pick names, or null. Matches the game id, the name, or an option name inside a longer guide phrase (only when exactly one fits).</summary>
    internal static string? Match(IReadOnlyList<string> options, BuildPresetPick pick)
    {
        foreach (var text in new[] { pick.Id, pick.Name })
        {
            if (string.IsNullOrWhiteSpace(text)) continue;
            string want = Compact(text);
            foreach (var id in options)
            {
                string tail = id.Contains('_') ? id[(id.IndexOf('_') + 1)..] : id;
                if (Compact(id) == want || Compact(tail) == want || Compact(LevelUpChoiceRules.OptionName(id)) == want) return id;
            }
        }
        string phrase = Compact(pick.Name);
        if (phrase.Length == 0) return null;
        var inside = options.Where(id => Compact(LevelUpChoiceRules.OptionName(id)) is { Length: >= 5 } n && phrase.Contains(n)).ToList();
        if (inside.Count == 1) return inside[0];
        // "Metamagic: Twinned Spell" style names: the option name without its prefix.
        var tails = options.Where(id =>
        {
            string n = LevelUpChoiceRules.OptionName(id);
            int colon = n.IndexOf(':');
            return colon > 0 && Compact(n[(colon + 1)..]) is { Length: >= 4 } t && t == phrase;
        }).ToList();
        return tails.Count == 1 ? tails[0] : null;
    }

    private static string ClassName(string classId, GameFeatCatalog? catalog) => LevelUpRules.ClassName(classId, catalog);

    public static string Describe(LevelUpPick pick, GameFeatCatalog? catalog)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(pick.SubclassId)) parts.Add("subclass " + LevelUpRules.SubclassName(pick.SubclassId));
        if (!string.IsNullOrWhiteSpace(pick.FeatId)) parts.Add("feat " + FeatNames.Display(pick.FeatId, catalog)
            + (pick.Abilities.Count > 0 ? " (" + string.Join(", ", pick.Abilities.GroupBy(a => a).Select(g => g.Key + " +" + g.Count())) + ")" : ""));
        if (pick.Choices.Count > 0) parts.Add("picks " + string.Join(", ", pick.Choices.Select(LevelUpChoiceRules.OptionName)));
        foreach (var (o, n) in pick.Swaps) parts.Add("swaps " + LevelUpChoiceRules.OptionName(o) + " for " + LevelUpChoiceRules.OptionName(n));
        return parts.Count == 0 ? "no choices at this level" : string.Join("; ", parts);
    }

    private static string BuildText(BuildPresetLevel l)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(l.Subclass)) parts.Add("subclass " + l.Subclass);
        if (l.Feat != null) parts.Add("feat " + l.Feat.Name + (l.Abilities.Count > 0 ? " (" + string.Join(", ", l.Abilities.GroupBy(a => a).Select(g => g.Key + " +" + g.Count())) + ")" : ""));
        var named = l.Picks.Where(p => p.Type != "Spell or feature").Select(p => p.Name).Concat(l.Picks.Where(p => p.Type == "Spell or feature").Select(p => p.Name)).ToList();
        if (named.Count > 0) parts.Add(string.Join(", ", named));
        return parts.Count == 0 ? "no picks named" : string.Join("; ", parts);
    }

    private static void PlanLevels(BuildPlan plan, BuildPreset b, PartyMember member, LevelUpWriter.State? state, GameFeatCatalog? catalog, BuildPlanOptions options)
    {
        int offered = options.OfferedLevel ?? Math.Max(member.Level, member.EntitledLevel);
        int current = state != null && state.Problem.Length == 0 ? state.Level : member.Level;
        plan.CurrentLevel = current;
        plan.OfferedLevel = offered;
        int target = Math.Min(12, Math.Max(offered, current));
        if (options.LevelTo12 && target < 12) { target = 12; plan.RaiseLevelTo = 12; }
        plan.TargetLevel = target;
        var levels = b.Levels.OrderBy(l => l.Level).ToList();

        void LevelLine(int level, string status, string text)
        {
            var l = levels.FirstOrDefault(x => x.Level == level);
            plan.Levels.Add(new BuildLevelLine { Level = level, ClassName = l?.Class ?? "", Status = status, Text = text });
        }

        if (state == null || state.Problem.Length > 0)
        {
            string why = state?.Problem is { Length: > 0 } p ? p : "The character data was not read.";
            plan.Conflict = "Level-ups cannot be written for " + member.DisplayName + ": " + why;
            for (int lv = 1; lv <= 12; lv++) LevelLine(lv, lv <= current ? "taken" : lv <= target ? "left" : "later", BuildText(levels[lv - 1]));
            if (target > current) plan.LeftForGame.Add("Levels " + (current + 1) + "-" + target + ": " + why);
            return;
        }

        // Existing levels must match the build's first levels (same classes and counts, same subclasses).
        var problems = new List<string>();
        var prefix = levels.Take(current).ToList();
        foreach (var c in state.Classes)
        {
            int want = prefix.Count(l => l.ClassId.Equals(c.ClassId, StringComparison.OrdinalIgnoreCase));
            if (want != c.Level)
                problems.Add(member.DisplayName + " has " + ClassName(c.ClassId, catalog) + " " + c.Level + "; at level " + current + " the build has " + ClassName(c.ClassId, catalog) + " " + want + ".");
            if (c.SubclassId != E && c.SubclassId.Length > 0)
            {
                var bs = b.Subclasses.Values.FirstOrDefault(s => LevelUpTable.Subclass(s.Id)?.Parent?.Equals(c.ClassId, StringComparison.OrdinalIgnoreCase) == true);
                if (bs != null && !bs.Id.Equals(c.SubclassId, StringComparison.OrdinalIgnoreCase))
                    problems.Add(member.DisplayName + "'s " + ClassName(c.ClassId, catalog) + " subclass is " + LevelUpRules.SubclassName(c.SubclassId) + "; the build uses " + bs.Name + ".");
            }
        }
        foreach (var g in prefix.GroupBy(l => l.ClassId, StringComparer.OrdinalIgnoreCase))
            if (!state.Classes.Any(c => c.ClassId.Equals(g.Key, StringComparison.OrdinalIgnoreCase)))
                problems.Add("At level " + current + " the build has " + g.First().Class + " " + g.Count() + "; " + member.DisplayName + " has no " + g.First().Class + " levels.");
        if (state.History.Count > 0 && !state.History[0].ClassId.Equals(b.StartingClassId, StringComparison.OrdinalIgnoreCase) && problems.Count == 0)
            plan.LevelNotes.Add(member.DisplayName + " started as " + ClassName(state.History[0].ClassId, catalog) + "; the build starts as " + b.StartingClass + " (this changes only starting proficiencies and saving throws).");
        if (b.Level1ClassIfRespec.Length > 0)
            plan.LevelNotes.Add("The guide later respecs with Withers to make " + b.Level1ClassIfRespec + " level 1 (for its saving throw). The editor follows the guide's levelling order and does not respec.");

        for (int lv = 1; lv <= current; lv++)
        {
            var l = levels[lv - 1];
            string text = "already taken";
            if (problems.Count == 0 && lv <= state.History.Count && l.Feat != null)
            {
                var had = state.History[lv - 1].FeatId;
                if (had != E && !had.Equals(l.Feat.Id, StringComparison.OrdinalIgnoreCase))
                    text += " (has " + FeatNames.Display(had, catalog) + "; the build takes " + l.Feat.Name + ", left as it is)";
            }
            LevelLine(lv, "taken", text + (problems.Count == 0 ? "" : ". Build: " + BuildText(l)));
        }

        if (problems.Count > 0)
        {
            plan.Conflict = string.Join(" ", problems) + " The editor cannot undo levels (it has no respec), so no level-ups are queued. Respec with Withers in the game and level with the build there, or use the build on a character whose levels match. The ability scores, background, skills, racial passives and gear can still be applied.";
            for (int lv = current + 1; lv <= 12; lv++) LevelLine(lv, lv <= target ? "left" : "later", BuildText(levels[lv - 1]));
            if (target > current) plan.LeftForGame.Add("Levels " + (current + 1) + "-" + target + ": the character's existing levels do not match the build (see above).");
            return;
        }

        // Plan each level like the level-up section would, with the build's choices.
        var used = new HashSet<string>(state.History.SelectMany(h => h.Choices).SelectMany(c => c.Values).Where(v => !LevelUpChoiceRules.SkillNamesInGameOrder.Contains(v)), StringComparer.Ordinal);
        var proficient = new HashSet<string>(state.Proficient ?? new HashSet<string>(), StringComparer.Ordinal);
        var expert = new HashSet<string>(state.Expert ?? new HashSet<string>(), StringComparer.Ordinal);
        // A background change swaps the background's skills: Expertise goes only on skills the character still has with the
        // new background (not on the old background's), and new skill picks avoid the skills of both.
        var keepProf = new HashSet<string>(proficient, StringComparer.Ordinal);
        var bgNew = options.KeepBackground ? options.QueuedBackgroundId : plan.NewBackgroundId ?? options.QueuedBackgroundId;
        if (!string.IsNullOrEmpty(bgNew))
        {
            var sheetNew = SaveService.QueuedSkillSheet(member, new CharacterEdit { EntityId = member.EntityId, NewBackground = bgNew });
            if (sheetNew != null)
            {
                static string Cmp(string s) => new string(s.Where(char.IsLetter).ToArray()).ToLowerInvariant();
                var now = sheetNew.Rows.Where(r => r.Proficient).Select(r => Cmp(r.Name)).ToHashSet();
                keepProf = LevelUpChoiceRules.SkillNamesInGameOrder.Where(x => now.Contains(Cmp(x))).ToHashSet(StringComparer.Ordinal);
                proficient.UnionWith(LevelUpChoiceRules.SkillNamesInGameOrder.Where(x => now.Contains(Cmp(x))));
            }
        }
        var check = new LevelUpWriter.State
        {
            History = state.History, Classes = state.Classes, Level = state.Level, HasCreationCopy = state.HasCreationCopy, Problem = state.Problem,
            Proficient = state.Proficient, Expert = state.Expert, ExpertiseReady = state.ExpertiseReady,
            Scores = ProjectedScores(plan, member)
        };
        string stop = "";
        // Passives that change the character's look for this race with no game-made save yet (Draconic Ancestry on a
        // Dragonborn) are refused by the writer; leave them out here so the build stops with the reason instead of failing on save.
        string lookFamily = RacialTraitCatalog.Race(member.Race, member.RaceId).Family;
        string lookWhy = "";
        bool LookOk(string passive)
        {
            try { LevelUpTable.AccessorySetFor(passive, lookFamily); return true; }
            catch (SaveFormatException ex) { if (lookWhy.Length == 0) lookWhy = ex.Message; return false; }
        }
        int lvNext = current + 1;
        for (; lvNext <= target; lvNext++)
        {
            var l = levels[lvNext - 1];
            var step = LevelUpWriter.NextStep(check, plan.LevelUps, l.ClassId, catalog);
            string where = "Level " + lvNext + " (" + l.Class + ")";
            if (!step.Writable) { stop = where + ": " + step.Reason; break; }
            string? sub = null, feat = null;
            var abilities = new List<string>();
            if (step.NeedsSubclass)
            {
                var named = l.SubclassId ?? (b.Subclasses.TryGetValue(l.Class, out var s) ? s.Id : null);
                if (string.IsNullOrWhiteSpace(named))
                {
                    // The guide does not name one: suggest the subclass the other guides pick most for this class (among those the editor writes here).
                    var legalSubs = step.SubclassChoices.Select(x => x.Id).ToList();
                    if (legalSubs.Count == 0) { stop = where + ": the build does not name a subclass here."; break; }
                    string skey = "L" + lvNext + ":Subclass";
                    bool sover = options.Overrides.TryGetValue(skey, out var so) && legalSubs.Contains(so, StringComparer.OrdinalIgnoreCase);
                    var votes = BuildPresetCatalog.All.Where(o => o.Id != b.Id).SelectMany(o => o.Subclasses.Where(kv => kv.Key.Equals(l.Class, StringComparison.OrdinalIgnoreCase)).Select(kv => kv.Value.Id))
                        .Where(id => legalSubs.Contains(id, StringComparer.OrdinalIgnoreCase)).GroupBy(id => id, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).FirstOrDefault();
                    named = sover ? so! : votes?.Key ?? legalSubs[0];
                    string swhy = sover ? "your choice" : votes != null
                        ? "the guide does not name one; " + votes.Count() + " other " + l.Class + " guide" + (votes.Count() == 1 ? "" : "s") + " pick it (of the subclasses the editor writes here)"
                        : "the guide does not name one; the first subclass the level offers";
                    plan.Suggestions.Add(new BuildSuggestion { Key = skey, Level = lvNext, ClassName = l.Class, Kind = "Subclass", What = "subclass", Chosen = named, Options = legalSubs, Reason = swhy, Overridden = sover });
                }
                if (!step.SubclassChoices.Any(x => x.Id.Equals(named, StringComparison.OrdinalIgnoreCase)))
                {
                    stop = where + ": the editor cannot write the " + (l.Subclass ?? LevelUpRules.SubclassName(named)) + " subclass at this level yet. " + step.Reason;
                    break;
                }
                sub = named;
            }
            if (step.NeedsFeat)
            {
                // A feat level the guide names no feat for: Ability Improvement is suggested (changeable in the preview).
                bool unnamedFeat = l.Feat == null;
                var heldFeats = new HashSet<string>(state.History.Select(h => h.FeatId).Concat(plan.LevelUps.Select(x => x.FeatId ?? "")).Where(x => x.Length > 0 && x != E), StringComparer.OrdinalIgnoreCase);
                bool repeat = !unnamedFeat && !l.Feat!.Id.Equals(LevelUpRules.AbilityImprovementFeat, StringComparison.OrdinalIgnoreCase) && heldFeats.Contains(l.Feat.Id);
                if (!unnamedFeat && !repeat && !step.FeatChoices.Any(f => f.Id.Equals(l.Feat!.Id, StringComparison.OrdinalIgnoreCase)))
                {
                    stop = where + ": " + l.Feat!.Name + " asks for choices of its own (or needs the installed game's feat data), which the editor cannot write yet.";
                    break;
                }
                feat = unnamedFeat ? LevelUpRules.AbilityImprovementFeat : l.Feat!.Id;
                if (repeat || unnamedFeat)
                {
                    // The guide names a feat the character already has (feats are taken once): suggest its alternative, or Ability Improvement.
                    var legalFeats = step.FeatChoices.Where(f => f.Id.Equals(LevelUpRules.AbilityImprovementFeat, StringComparison.OrdinalIgnoreCase) || !heldFeats.Contains(f.Id)).Select(f => f.Id).ToList();
                    string fkey = "L" + lvNext + ":Feat";
                    bool fover = options.Overrides.TryGetValue(fkey, out var fo) && legalFeats.Contains(fo);
                    string? alt = unnamedFeat ? null : l.FeatAlternatives.Select(n => step.FeatChoices.Where(f => Compact(f.Name) == Compact(n) || Compact(FeatNames.Display(f.Id, catalog)) == Compact(n)).Select(f => f.Id).FirstOrDefault())
                        .FirstOrDefault(id => id != null && legalFeats.Contains(id));
                    feat = fover ? fo! : alt ?? LevelUpRules.AbilityImprovementFeat;
                    string fwhy = fover ? "your choice" : unnamedFeat ? "the guide does not name a feat for this level; Ability Improvement is suggested" : "the guide names " + l.Feat!.Name + " again, but a feat is taken only once; " + (alt != null ? "the guide's alternative is suggested" : "Ability Improvement is suggested");
                    plan.Suggestions.Add(new BuildSuggestion { Key = fkey, Level = lvNext, ClassName = l.Class, Kind = "Feat", What = "feat", Chosen = feat, Options = legalFeats, Reason = fwhy, Overridden = fover });
                }
                bool namedAsi = !repeat && !unnamedFeat;
                if (feat.Equals(LevelUpRules.AbilityImprovementFeat, StringComparison.OrdinalIgnoreCase))
                {
                    var scores = (int[])check.Scores!.Clone();
                    foreach (var a in plan.LevelUps.SelectMany(x => x.Abilities)) scores[Array.IndexOf(BuildSuggester.Abilities, a)]++;
                    var legal = BuildSuggester.AsiOptions(scores);
                    string named2 = string.Join("|", l.Abilities.OrderBy(a => Array.IndexOf(BuildSuggester.Abilities, a)));
                    if (namedAsi && l.Abilities.Count == 2 && legal.Contains(named2)) abilities = l.Abilities.ToList();
                    else
                    {
                        if (legal.Count == 0) { stop = where + ": every ability is already at 20, so Ability Improvement has nothing to raise."; break; }
                        string key = "L" + lvNext + ":ASI";
                        bool over = options.Overrides.TryGetValue(key, out var o) && legal.Contains(o);
                        var (opt, why) = over ? (o!, "your choice") : BuildSuggester.Asi(b, l.ClassId, scores, legal, options.IgnoreStoredSuggestions ? new List<string>() : l.SuggestedAbilities, l.SuggestedReason);
                        if (!over && namedAsi && l.Abilities.Count == 2) why = "the guide's " + BuildSuggester.AsiLabel(named2) + " would go above 20; " + why;
                        abilities = opt.Split('|').ToList();
                        plan.Suggestions.Add(new BuildSuggestion { Key = key, Level = lvNext, ClassName = l.Class, Kind = "ASI", What = "Ability Improvement", Chosen = opt, Options = legal, Reason = why, Overridden = over });
                    }
                }
            }
            var choices = new List<string>();
            var swaps = new List<(string, string)>();
            var newSkills = new List<string>();
            var held = LevelUpWriter.HeldPassives(check, plan.LevelUps);
            string missing = "";
            int gi = -1;
            foreach (var g in step.GroupsFor(sub, feat))
            {
                gi++;
                lookWhy = "";
                if (g.Kind == "Ability")
                {
                    // Ability Improvement is handled above. A feat's own +1 (Athlete, Tavern Brawler, Lightly Armoured...)
                    // takes the ability the guide names, or a suggested one that stays at 20 or less.
                    if (feat == null || feat.Equals(LevelUpRules.AbilityImprovementFeat, StringComparison.OrdinalIgnoreCase)) continue;
                    var fsc = (int[])check.Scores!.Clone();
                    foreach (var a in plan.LevelUps.SelectMany(x => x.Abilities).Concat(abilities)) fsc[Array.IndexOf(BuildSuggester.Abilities, a)]++;
                    var legalA = g.Options.Where(x => { int i = Array.IndexOf(BuildSuggester.Abilities, x); return i >= 0 && fsc[i] < 20; }).Distinct().ToList();
                    string featShown = FeatNames.Display(feat, catalog);
                    for (int slotA = 0; slotA < Math.Max(1, g.Count); slotA++)
                    {
                        if (legalA.Count == 0) { missing = where + ": every ability " + featShown + " can raise is already at 20."; break; }
                        var namedA = l.Abilities.FirstOrDefault(x => legalA.Contains(x) && !abilities.Contains(x));
                        if (namedA != null && l.Abilities.Count <= g.Count) { abilities.Add(namedA); legalA.Remove(namedA); continue; }
                        string akey = "L" + lvNext + ":Ability:" + gi + ":" + slotA;
                        bool aover = options.Overrides.TryGetValue(akey, out var ao) && legalA.Contains(ao);
                        string pickA; string awhy;
                        if (aover) { pickA = ao!; awhy = "your choice"; }
                        else
                        {
                            pickA = legalA.OrderByDescending(x => fsc[Array.IndexOf(BuildSuggester.Abilities, x)] % 2)
                                .ThenByDescending(x => fsc[Array.IndexOf(BuildSuggester.Abilities, x)])
                                .ThenBy(x => Array.IndexOf(BuildSuggester.Abilities, x)).First();
                            int now = fsc[Array.IndexOf(BuildSuggester.Abilities, pickA)];
                            awhy = "the guide does not say which ability " + featShown + " raises; " + (now % 2 == 1
                                ? pickA + " goes from " + now + " to " + (now + 1) + ", an even score, so its modifier goes up"
                                : pickA + " is the highest of the abilities it can raise (" + now + ")");
                        }
                        abilities.Add(pickA);
                        legalA.Remove(pickA);
                        plan.Suggestions.Add(new BuildSuggestion { Key = akey, Level = lvNext, ClassName = l.Class, Kind = "Ability", What = featShown + " ability increase", Chosen = pickA, Options = g.Options.Where(x => { int i = Array.IndexOf(BuildSuggester.Abilities, x); return i >= 0 && fsc[i] < 20; }).Distinct().ToList(), Reason = awhy, Overridden = aover });
                    }
                    if (missing.Length > 0) break;
                    continue;
                }
                if (g.PassiveSwap)
                {
                    // Optional swap: take it only when the build names a different choice from the list.
                    var now = g.Options.FirstOrDefault(held.Contains);
                    var wantNew = l.Picks.Where(p => !p.Suggested).Select(p => Match(g.Options, p)).FirstOrDefault(x => x != null && !held.Contains(x) && LookOk(x));
                    if (now != null && wantNew != null && g.SwapCount > 0) swaps.Add((now, wantNew));
                    continue;
                }
                if (g.Count == 0) continue;
                List<string> take;
                if (g.Kind == "Skill")
                    take = b.Skills.Select(s => LevelUpChoiceRules.SkillNamesInGameOrder.FirstOrDefault(x => Compact(x) == Compact(s)))
                        .Where(x => x != null && g.Options.Contains(x) && !proficient.Contains(x!) && !choices.Contains(x!)).Select(x => x!).Distinct().Take(g.Count).ToList();
                else if (g.Kind == "Expertise")
                    take = b.Expertise.Select(s => LevelUpChoiceRules.SkillNamesInGameOrder.FirstOrDefault(x => Compact(x) == Compact(s)))
                        .Where(x => x != null && g.Options.Contains(x) && (!g.ProficientOnly || keepProf.Contains(x!)) && !expert.Contains(x!) && !choices.Contains(x!)).Select(x => x!).Distinct().Take(g.Count).ToList();
                else
                {
                    // This level's picks first, then picks the guide names on later levels, then earlier ones.
                    var order = l.Picks.Concat(levels.Where(x => x.Level > lvNext).SelectMany(x => x.Picks)).Concat(levels.Where(x => x.Level < lvNext).SelectMany(x => x.Picks)).Where(p => !p.Suggested);
                    take = new List<string>();
                    foreach (var p in order)
                    {
                        if (take.Count >= g.Count) break;
                        var id = Match(g.Options, p);
                        if (id == null || used.Contains(id) || held.Contains(id) || choices.Contains(id) || take.Contains(id)) continue;
                        if (g.Kind == "Passive" && !LookOk(id)) continue;
                        take.Add(id);
                    }
                }
                // Picks the guide does not name: suggested, and changeable in the preview.
                for (int slot = take.Count; take.Count < g.Count; slot++)
                {
                    List<string> legal = g.Options.Where(x => !choices.Contains(x) && !take.Contains(x) && (g.Kind switch
                    {
                        "Skill" => !proficient.Contains(x),
                        "Expertise" => (!g.ProficientOnly || keepProf.Contains(x) || newSkills.Contains(x)) && !expert.Contains(x),
                        _ => !used.Contains(x) && !held.Contains(x) && (g.Kind != "Passive" || LookOk(x)),
                    })).Distinct().ToList();
                    if (legal.Count == 0) break;
                    string key = "L" + lvNext + ":" + g.Kind + ":" + gi + ":" + slot;
                    bool over = options.Overrides.TryGetValue(key, out var o) && legal.Contains(o);
                    var (opt, why) = over ? (o!, "your choice") : BuildSuggester.Pick(b, l.ClassId, g.Kind, g.What, legal, options.IgnoreStoredSuggestions ? new List<BuildPresetPick>() : l.Picks.Where(p => p.Suggested).ToList());
                    take.Add(opt);
                    plan.Suggestions.Add(new BuildSuggestion { Key = key, Level = lvNext, ClassName = l.Class, Kind = g.Kind, What = g.What, Chosen = opt, Options = legal, Reason = why, Overridden = over });
                }
                if (take.Count < g.Count && g.Kind == "Passive" && g.Options.Any(x => !LookOk(x)) && lookWhy.Length > 0)
                {
                    missing = where + ": " + lookWhy;
                    break;
                }
                if (take.Count < g.Count)
                {
                    missing = where + ": needs " + g.What + "; the build names " + (take.Count == 0 ? "none" : "only " + take.Count) + " that the level offers"
                        + (take.Count > 0 ? " (" + string.Join(", ", take.Select(LevelUpChoiceRules.OptionName)) + ")" : "") + ".";
                    break;
                }
                choices.AddRange(take);
                if (g.Kind == "Skill") newSkills.AddRange(take);
                else if (g.Kind == "Expertise") expert.UnionWith(take);
            }
            if (missing.Length > 0) { stop = missing; break; }
            var pick = new LevelUpPick { ClassId = step.ClassId, SubclassId = sub, FeatId = feat, Choices = choices, Abilities = abilities, Swaps = swaps };
            try
            {
                LevelUpWriter.Validate(check, plan.LevelUps.Append(pick).ToList(), target, member.DisplayName, catalog);
            }
            catch (SaveFormatException ex)
            {
                stop = where + ": " + ex.Message;
                break;
            }
            plan.LevelUps.Add(pick);
            foreach (var c in choices) if (!LevelUpChoiceRules.SkillNamesInGameOrder.Contains(c)) used.Add(c);
            proficient.UnionWith(newSkills);
            keepProf.UnionWith(newSkills);
            LevelLine(lvNext, "apply", Describe(pick, catalog));
        }
        if (stop.Length > 0)
        {
            plan.Suggestions.RemoveAll(s => s.Level >= lvNext);
            plan.LeftForGame.Add(stop + (lvNext < target ? " Levels " + lvNext + "-" + target + " are left for the game's level-up screen (levels are taken in order)." : " This level is left for the game's level-up screen."));
            for (int lv = lvNext; lv <= target; lv++) LevelLine(lv, "left", BuildText(levels[lv - 1]));
        }
        for (int lv = target + 1; lv <= 12; lv++) LevelLine(lv, "later", BuildText(levels[lv - 1]));
        if (target < 12 && !options.LevelTo12)
            plan.LevelNotes.Add("Levels " + (target + 1) + "-12 are above the level the game offers (" + offered + "). Tick \"Level up to 12\" to raise the offered level and take them now.");
    }

    private static int[] ProjectedScores(BuildPlan plan, PartyMember member)
    {
        var now = member.Abilities.ToArray();
        var result = new int[6];
        for (int i = 0; i < 6; i++)
        {
            int projected = now[i] - plan.Scores[i].CurrentBase + plan.Scores[i].NewBase;
            result[i] = Math.Max(now[i], projected);
        }
        return result;
    }

    // ---- skills ---------------------------------------------------------------------------------------------

    private static void PlanSkills(BuildPlan plan, BuildPreset b, PartyMember member, LevelUpWriter.State? state, BuildPlanOptions options)
    {
        if (b.Skills.Count == 0 && b.Expertise.Count == 0) { plan.SkillLines.Add("The build does not name skills."); return; }
        var bg = options.KeepBackground ? options.QueuedBackgroundId : plan.NewBackgroundId ?? options.QueuedBackgroundId;
        var sheet = SaveService.QueuedSkillSheet(member, new CharacterEdit { EntityId = member.EntityId, NewBackground = bg });
        int Skill(string name) { try { return SkillNames.Parse(name); } catch (Exception) { return -1; } }
        var want = b.Skills.Select(Skill).Where(s => s >= 0).Distinct().ToList();
        var wantExp = b.Expertise.Select(Skill).Where(s => s >= 0).Distinct().ToList();
        // Skills the planned level-ups pick or give Expertise in stay as they are.
        var levelSkills = plan.LevelUps.SelectMany(p => p.Choices).Where(LevelUpChoiceRules.SkillNamesInGameOrder.Contains).Select(Skill).Where(s => s >= 0).ToHashSet();
        if (sheet == null) { plan.SkillLines.Add("Skills could not be read for " + member.DisplayName + ", so skills are left as they are."); return; }
        if (!sheet.CanEdit)
        {
            var missingNow = want.Where(s => !sheet.Row(s).Proficient && !levelSkills.Contains(s)).Select(SkillNames.Name).ToList();
            plan.SkillLines.Add((sheet.Note.Length > 0 ? sheet.Note : "The skill picks cannot be changed.") + (missingNow.Count > 0 ? " Not proficient in the build's " + string.Join(", ", missingNow) + "." : ""));
            return;
        }
        var pending = new List<SkillChange>();
        SkillSheet View() => SkillProficiencyService.Preview(sheet, pending);
        foreach (var kind in new[] { SkillChoiceKind.Proficiency, SkillChoiceKind.Expertise })
        {
            var targets = kind == SkillChoiceKind.Proficiency ? want : wantExp;
            if (targets.Count == 0) continue;
            foreach (var t in targets)
            {
                var view = View();
                bool has = kind == SkillChoiceKind.Proficiency ? view.Row(t).Proficient : view.Row(t).Expertise;
                if (has || levelSkills.Contains(t)) continue;
                // A recorded pick of this kind on a skill the build does not want, that may become this skill.
                var free = view.Choices.Where(c => c.Kind == kind && !targets.Contains(c.Skill) && !levelSkills.Contains(c.Skill))
                    .FirstOrDefault(c => SkillProficiencyService.Options(sheet, c.Key, pending).Contains(t));
                if (free == null)
                {
                    plan.SkillLines.Add((kind == SkillChoiceKind.Proficiency ? "" : "Expertise: ") + SkillNames.Name(t) + " is left as it is: no skill pick of " + member.DisplayName + "'s can be changed to it (class skill lists and the other picks decide).");
                    continue;
                }
                pending.RemoveAll(p => p.Key == free.Key);
                pending.Add(new SkillChange(free.Key, t));
                plan.SkillLines.Add(SkillProficiencyService.ChoiceLabel(free) + ": " + SkillNames.Name(free.Skill) + " to " + SkillNames.Name(t) + ".");
            }
        }
        var check = SkillProficiencyService.Check(sheet, pending);
        if (!check.Ok)
        {
            plan.SkillLines.Clear();
            plan.SkillLines.Add("The build's skills could not be set: " + check.Errors[0] + " Skills are left as they are.");
            return;
        }
        plan.SkillChanges.AddRange(pending);
        var final = View();
        var still = want.Where(s => !final.Row(s).Proficient && !levelSkills.Contains(s)).Select(SkillNames.Name).ToList();
        if (pending.Count == 0 && still.Count == 0) plan.SkillLines.Add(member.DisplayName + " already has the build's skills (" + string.Join(", ", want.Select(SkillNames.Name)) + ").");
        else if (still.Count == 0) plan.SkillLines.Add("After this, " + member.DisplayName + " has all of the build's skills (" + string.Join(", ", want.Select(SkillNames.Name)) + ").");
    }

    // ---- race -----------------------------------------------------------------------------------------------

    private static void PlanRace(BuildPlan plan, BuildPreset b, PartyMember member, GameFeatCatalog? catalog)
    {
        var mine = RacialTraitCatalog.Race(member.Race, member.RaceId);
        var theirs = RacialTraitCatalog.Race(b.RaceForLookup, null);
        if (!theirs.Known) { plan.RaceNote = "The build's race (" + b.Race + ") is not one the editor knows. Race is never changed."; return; }
        bool same = mine.Known && mine.Family.Equals(theirs.Family, StringComparison.OrdinalIgnoreCase)
            && (theirs.Subrace.Length == 0 || mine.Subrace.Equals(theirs.Subrace, StringComparison.OrdinalIgnoreCase));
        if (same) { plan.RaceNote = member.DisplayName + " is already " + theirs.Display + ", the build's race."; return; }
        plan.RaceNote = "The build assumes " + b.Race + "; " + member.DisplayName + " is " + mine.Display + ". The editor never changes race. You can add the build race's passives below (off unless you tick them).";
        foreach (var t in RacialTraitCatalog.All.Where(t => RacialTraitCatalog.RaceGives(t, theirs) == true))
        {
            if (t.Kind != RacialTraitKind.Passive || !t.CanAdd)
            {
                plan.RacialNotes.Add(RacialTraitCatalog.DisplayName(t, catalog) + " is not offered: " + (t.RefuseReason.Length > 0 ? t.RefuseReason : "it is not a passive the editor adds."));
                continue;
            }
            var (refuse, _) = RacialTraitCatalog.Check(t, member.DisplayName, mine, member.ScriptPassives, Array.Empty<string>(), catalog);
            if (refuse.Length > 0) { plan.RacialNotes.Add(refuse); continue; }
            plan.RacialOffers.Add(t);
        }
    }

    // ---- turning a plan into the editor's edit (CLI and tests; the window queues the same pieces) -------------

    public sealed class Choices
    {
        public bool Scores { get; set; } = true;
        public bool LevelUps { get; set; } = true;
        public bool Background { get; set; } = true;
        public bool Skills { get; set; } = true;
        public List<string> RacialPassives { get; set; } = new();
        public List<ItemAddition> Gear { get; set; } = new();
        public List<string> EquipKeepTemplates { get; set; } = new();
    }

    public static CharacterEdit ToEdit(BuildPlan plan, PartyMember member, Choices choices)
    {
        var edit = new CharacterEdit { EntityId = member.EntityId };
        if (choices.Scores && plan.ScoresChange)
            edit.BaseAbilities = AbilityScores.FromArray(plan.Scores.Select(s => s.NewBase).ToArray());
        if (choices.LevelUps)
        {
            if (plan.RaiseLevelTo is int raise) edit.Level = raise;
            edit.LevelUps.AddRange(plan.LevelUps);
        }
        if (choices.Background && plan.NewBackgroundId != null)
        {
            edit.NewBackground = plan.NewBackgroundId;
            edit.ConfirmBackgroundChange = true;
        }
        if (choices.Skills) edit.SkillChanges.AddRange(plan.SkillChanges);
        foreach (var id in choices.RacialPassives.Where(id => plan.RacialOffers.Any(t => t.Id.Equals(id, StringComparison.OrdinalIgnoreCase))))
            edit.AddedPassives.Add(id);
        if (edit.AddedPassives.Count > 0) edit.ConfirmRacialTraits = true;
        if (choices.Gear.Count > 0) edit.AddedItems = choices.Gear.ToList();
        edit.EquipKeepTemplates = choices.EquipKeepTemplates.ToList();
        return edit;
    }

    /// <summary>Plain-English preview of everything the plan changes, for the confirmation and the CLI.</summary>
    public static List<string> PreviewLines(BuildPlan plan)
    {
        var lines = new List<string>();
        var b = plan.Build;
        lines.Add(b.Name + " (starts as " + b.StartingClass + "; " + b.SplitText + ") for " + plan.CharacterName + ".");
        lines.Add("Ability scores: " + string.Join(", ", plan.Scores.Select(s => s.Ability + " " + s.CurrentShown + (s.NewShown != s.CurrentShown ? " to " + s.NewShown : ""))) + ".");
        lines.AddRange(plan.ScoreNotes);
        if (plan.Conflict.Length > 0) lines.Add("Levels: " + plan.Conflict);
        lines.AddRange(plan.LevelNotes);
        foreach (var l in plan.Levels)
            lines.Add(l.Status switch { "apply" => "  Level " + l.Level + " " + l.ClassName + " (written): " + l.Text, "left" => "  Level " + l.Level + " " + l.ClassName + " (left for the game's level-up screen): " + l.Text, "later" => "  Level " + l.Level + " " + l.ClassName + " (later): " + l.Text, _ => "  Level " + l.Level + " " + l.ClassName + ": " + l.Text });
        foreach (var x in plan.LeftForGame) lines.Add("Left for the game's level-up screen: " + x);
        if (plan.RaiseLevelTo is int r) lines.Add("The offered level is raised to " + r + ".");
        lines.Add(plan.BackgroundNote);
        lines.AddRange(plan.SkillLines.Select(s => "Skills: " + s));
        lines.Add(plan.RaceNote);
        lines.AddRange(plan.RacialOffers.Select(t => "  Racial passive you can add: " + t.Name));
        lines.AddRange(plan.RacialNotes.Select(n => "  " + n));
        lines.AddRange(plan.GearNotes);
        return lines.Where(l => l.Length > 0).ToList();
    }
}

/// <summary>Gear by act for a build preset, through the gear-set preview and "Equip it for me".</summary>
public static class BuildPresetGear
{
    public static GearStageSet? Act(BuildPreset b, int act) => b.GearSets.FirstOrDefault(s => s.Act == act);

    public static GearPreview Preview(BuildPreset b, int act, GearCharacterContext? character)
    {
        var set = Act(b, act) ?? throw new SaveFormatException(b.Name + " has no gear for Act " + act + ".");
        return GearPreviewBuilder.Build(BuildPresetCatalog.ToGearBuild(b), set, character);
    }

    /// <summary>The ticked items of one act; with equip, each carries its gear slot and the plan fills its note.</summary>
    public static (List<ItemAddition> Additions, EquipPlan? Equip, List<string> Keep) Additions(GearPreview preview, bool equip, EquipCharacter? character)
    {
        bool canEquip = equip && character != null;
        var additions = GearEquipSetup.CheckedAdditions(preview, canEquip);
        var keep = canEquip ? GearEquipSetup.KeepTemplates(preview) : new List<string>();
        EquipPlan? plan = canEquip ? GearEquipSetup.Plan(character!, additions, keep) : null;
        if (equip && !canEquip) foreach (var a in additions) a.EquipNote = "Bags only (equipment could not be read)";
        return (additions, plan, keep);
    }
}
