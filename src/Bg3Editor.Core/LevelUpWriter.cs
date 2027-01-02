using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text;

namespace Bg3Editor.Core;

/// <summary>One level the user wants the editor to apply: the class to level, and the subclass, feat and picks when that level asks for them.</summary>
public sealed class LevelUpPick
{
    public required string ClassId { get; init; }
    public string? SubclassId { get; init; }
    public string? FeatId { get; init; }
    /// <summary>Spell, cantrip, fighting style or Expertise picks on this level, in the order the level's groups ask for them.</summary>
    public IReadOnlyList<string> Choices { get; init; } = Array.Empty<string>();
    /// <summary>The two Ability Improvement picks ("Strength", "Strength" for +2), when FeatId is Ability Improvement.</summary>
    public IReadOnlyList<string> Abilities { get; init; } = Array.Empty<string>();
    /// <summary>
    /// Passive swaps on a level with a ReplacePassives choice (Wildheart's Animal Heart, Swarmkeeper's swarm): the
    /// passive the character has and the one that replaces it. Empty keeps the current one.
    /// </summary>
    public IReadOnlyList<(string Old, string New)> Swaps { get; init; } = Array.Empty<(string Old, string New)>();
}

/// <summary>What the next level would be for a class, and whether the editor can write it.</summary>
public sealed class LevelUpStep
{
    public required int CharacterLevel { get; init; }
    public required string ClassId { get; init; }
    public required string ClassName { get; init; }
    public required int ClassLevel { get; init; }
    public required bool Writable { get; init; }
    public required string Reason { get; init; }
    public bool NeedsSubclass { get; init; }
    public bool NeedsFeat { get; init; }
    public List<LevelUpRules.SubclassInfo> SubclassChoices { get; init; } = new();
    public List<(string Id, string Name)> FeatChoices { get; init; } = new();
    public string CurrentSubclassId { get; init; } = "";
    /// <summary>True when this level starts a new class (multiclass).</summary>
    public bool NewClass { get; init; }
    /// <summary>Picks this level asks for (when they do not depend on the subclass chosen on this level).</summary>
    public LevelUpChoiceRules.ChoiceLevel? Choice { get; init; }
    /// <summary>Subclasses on this level that also ask for picks.</summary>
    public List<LevelUpChoiceRules.ChoiceLevel> SubclassChoiceLevels { get; init; } = new();

    public LevelUpChoiceRules.ChoiceLevel? ChoiceFor(string? subclassId) =>
        Choice ?? SubclassChoiceLevels.FirstOrDefault(c => c.SubclassId.Equals(subclassId ?? "", StringComparison.OrdinalIgnoreCase));

    /// <summary>Every selector group the game writes on this level for these picks (Ability Improvement first when it is the feat).</summary>
    public List<LevelUpChoiceRules.ChoiceGroup> GroupsFor(string? subclassId, string? featId)
    {
        var groups = new List<LevelUpChoiceRules.ChoiceGroup>();
        if (featId != null && featId.Equals(LevelUpRules.AbilityImprovementFeat, StringComparison.OrdinalIgnoreCase))
            groups.Add(LevelUpChoiceRules.AbilityImprovementGroup());
        var choice = ChoiceFor(subclassId);
        if (choice != null) groups.AddRange(choice.Groups);
        // A feat's own picks come after the class and subclass picks (Ref Feat Magic Initiate Wizard, Bard 4).
        if (featId != null) groups.AddRange(LevelUpTable.FeatGroups(featId));
        return groups;
    }
}

/// <summary>
/// Writes completed level-ups the way the game stores them (see LevelUpRecords for the layout).
/// Only levels backed by game-made evidence are written (LevelUpRules.NoChoiceLevels, LevelUpChoiceRules.Levels):
/// the class, subclass, feat (including Ability Improvement's two picks) and the level's spell, cantrip,
/// fighting style and Expertise picks. The game rebuilds passives, boosts, spells, resources and hit points
/// from these records when the save loads; the editor does not write those itself.
/// </summary>
public static class LevelUpWriter
{
    private const string E = LevelUpRecords.EmptyGuid;

    public sealed class State
    {
        public required List<LevelUpRecords.LevelEntry> History { get; init; }
        public required List<LevelUpRecords.ClassEntry> Classes { get; init; }
        public required int Level { get; init; }
        public required bool HasCreationCopy { get; init; }
        public required string Problem { get; init; }
        /// <summary>Skills the character is proficient in and has Expertise in (display names), or null when they could not be read.</summary>
        public HashSet<string>? Proficient { get; init; }
        public HashSet<string>? Expert { get; init; }
        /// <summary>
        /// Skills proficient from the background or from a level 1 pick (informational). Round 3 used this to refuse other
        /// Expertise, but the real cause of the missing Fighter 5 / Rogue 6 Expertise was SelectorMeta byte 44 (see
        /// WriteLevels); with that fixed, racial Perception and a Sleight of Hand picked earlier in the edit work in game.
        /// </summary>
        public HashSet<string>? ExpertiseReady { get; init; }
        /// <summary>Current ability scores (Strength..Charisma), when known; used to keep Ability Improvement at 20 or less.</summary>
        public int[]? Scores { get; set; }
    }

    public static State ReadState(NewAgeBlob blob, int entity)
    {
        string problem = "";
        var history = new List<LevelUpRecords.LevelEntry>();
        var classes = new List<LevelUpRecords.ClassEntry>();
        int level = 0;
        bool creation = false;
        HashSet<string>? proficient = null, expert = null, ready = null;
        try
        {
            if (!LevelUpRecords.CanRead(blob))
                problem = "This save does not have the level-up tables the editor knows, so level-up choices cannot be written.";
            else
            {
                history = LevelUpRecords.Read(blob, entity);
                classes = LevelUpRecords.ReadClasses(blob, entity);
                if (blob.TryOwnerRow(LevelUpRecords.LevelTable, entity, out int lr))
                    level = (int)blob.ReadU32(LevelUpRecords.LevelTable, lr, 0);
                creation = blob.TryOwnerRow(LevelUpRecords.CreationTable, entity, out _);
                if (history.Count == 0) problem = "This character has no level-up records in the save.";
                else if (classes.Count == 0) problem = "This character's class list could not be read.";
                else if (history.Count != level) problem = "This character's level and level-up records do not agree, so the editor will not add levels.";
                else if (creation && !CopiesAgree(blob, entity)) problem = "This character's two copies of the level-up records do not agree, so the editor will not add levels.";
                else
                {
                    foreach (var c in classes)
                    {
                        int recorded = history.Count(h => h.ClassId.Equals(c.ClassId, StringComparison.OrdinalIgnoreCase));
                        if (recorded != c.Level) { problem = "This character's class levels and level-up records do not agree, so the editor will not add levels."; break; }
                    }
                }
            }
        }
        catch (SaveFormatException ex) { problem = ex.Message; }
        if (problem.Length == 0)
        {
            try
            {
                var sheet = SkillProficiencyService.Read(blob, entity);
                proficient = new HashSet<string>(sheet.Rows.Where(r => r.Proficient || r.Expertise).Select(r => LevelUpChoiceRules.SkillNamesInGameOrder[r.Skill]), StringComparer.Ordinal);
                expert = new HashSet<string>(sheet.Rows.Where(r => r.Expertise).Select(r => LevelUpChoiceRules.SkillNamesInGameOrder[r.Skill]), StringComparer.Ordinal);
                ready = new HashSet<string>(StringComparer.Ordinal);
                foreach (var kv in sheet.FixedProficiency)
                    if (kv.Value.Split("; ").Any(x => x.EndsWith(" background", StringComparison.Ordinal))) ready.Add(LevelUpChoiceRules.SkillNamesInGameOrder[kv.Key]);
                foreach (var c in sheet.Choices)
                    if (c.Kind == SkillChoiceKind.Proficiency && c.CharacterLevel == 1) ready.Add(LevelUpChoiceRules.SkillNamesInGameOrder[c.Skill]);
            }
            catch (Exception) { proficient = null; expert = null; ready = null; }
        }
        return new State { History = history, Classes = classes, Level = level, HasCreationCopy = creation, Problem = problem, Proficient = proficient, Expert = expert, ExpertiseReady = ready };
    }

    private static bool CopiesAgree(NewAgeBlob blob, int entity)
    {
        var a = LevelUpRecords.RecordPointers(blob, LevelUpRecords.ProgressionTable, entity);
        var b = LevelUpRecords.RecordPointers(blob, LevelUpRecords.CreationTable, entity);
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
        {
            var ra = blob.Row(LevelUpRecords.DataTable, LevelUpRecords.RowOf(blob, LevelUpRecords.DataTable, a[i])).Slice(0, 48).ToArray();
            var rb = blob.Row(LevelUpRecords.DataTable, LevelUpRecords.RowOf(blob, LevelUpRecords.DataTable, b[i])).Slice(0, 48).ToArray();
            if (!ra.AsSpan().SequenceEqual(rb)) return false;
        }
        return true;
    }

    /// <summary>Describes the next level for one of the character's classes, given the picks already planned.</summary>
    public static LevelUpStep NextStep(State state, IReadOnlyList<LevelUpPick> planned, string classId, GameFeatCatalog? catalog)
    {
        int charLevel = state.Level + planned.Count + 1;
        string className = LevelUpRules.ClassName(classId, catalog);
        var entry = state.Classes.FirstOrDefault(c => c.ClassId.Equals(classId, StringComparison.OrdinalIgnoreCase));
        int classLevel = (entry?.Level ?? 0) + planned.Count(p => p.ClassId.Equals(classId, StringComparison.OrdinalIgnoreCase)) + 1;
        string sub = entry == null || entry.SubclassId == E ? "" : entry.SubclassId;
        var plannedSub = planned.LastOrDefault(p => p.ClassId.Equals(classId, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(p.SubclassId))?.SubclassId;
        if (!string.IsNullOrWhiteSpace(plannedSub)) sub = plannedSub!;

        LevelUpStep Refuse(string reason) => new()
        {
            CharacterLevel = charLevel, ClassId = classId, ClassName = className, ClassLevel = classLevel,
            Writable = false, Reason = reason, CurrentSubclassId = sub
        };

        if (state.Problem.Length > 0) return Refuse(state.Problem);
        if (charLevel > 12) return Refuse("Level 12 is the highest level.");
        bool startedInThisEdit = entry == null && planned.Any(p => p.ClassId.Equals(classId, StringComparison.OrdinalIgnoreCase));
        if (entry == null && !startedInThisEdit && LevelUpRules.SubclassLevelFor(classId) == 1)
        {
            // Cleric, Paladin, Sorcerer and Warlock pick their subclass on their first level (Ref Multi Cleric 1).
            var withSub = LevelUpChoiceRules.NewClassWithSubclass(classId);
            var subs = withSub.Select(c => LevelUpRules.Subclasses.FirstOrDefault(s => s.Id.Equals(c.SubclassId, StringComparison.OrdinalIgnoreCase)))
                .Where(s => s != null).Select(s => s!).ToList();
            var left = LevelUpTable.SubclassesOf(classId)
                .Where(x => !subs.Any(s => s.Id.Equals(x.Id, StringComparison.OrdinalIgnoreCase)))
                .Select(x => LevelUpRules.SubclassName(x.Id) + " (" + (LevelUpTable.Plan(classId, 1, x.Id, true, true).Refusal is { Length: > 0 } r ? r : "not checked") + ")").ToList();
            if (subs.Count == 0)
                return Refuse($"Starting a new class (multiclassing into {className}) picks a subclass, and every {className} subclass asks for choices the editor cannot write yet: " + string.Join("; ", left) + ". Choose it in the game's level-up screen.");
            return new LevelUpStep
            {
                CharacterLevel = charLevel, ClassId = classId, ClassName = className, ClassLevel = 1,
                Writable = true, NewClass = true, NeedsSubclass = true, SubclassChoices = subs, SubclassChoiceLevels = withSub,
                Reason = $"Start {className} as a new class (multiclass) at level 1: choose a subclass and the picks it asks for. The game adds {className}'s other level 1 features (proficiencies and actions) itself."
                    + (left.Count > 0 ? " Not listed, because they ask for choices the editor cannot write yet: " + string.Join("; ", left) + ". Pick those in the game's level-up screen." : ""),
                CurrentSubclassId = ""
            };
        }
        if (entry == null && !startedInThisEdit)
        {
            var mc = LevelUpChoiceRules.NewClass(classId);
            if (mc == null)
                return Refuse($"Starting a new class (multiclassing into {className}) asks for " + (LevelUpRules.Refusal(classId, 1, "", false, true) ?? "choices") + ", which the editor cannot write yet. Choose it in the game's level-up screen.");
            string mcAsks = string.Join(" and ", mc.Groups.Where(g => g.Count > 0).Select(g => g.What));
            return new LevelUpStep
            {
                CharacterLevel = charLevel, ClassId = classId, ClassName = className, ClassLevel = 1,
                Writable = true, NewClass = true, Choice = mc,
                Reason = $"Start {className} as a new class (multiclass) at level 1" + (mcAsks.Length > 0 ? ": choose " + mcAsks : ": no choices at this level") + $". The game adds {className}'s other level 1 features (proficiencies and actions) itself.",
                CurrentSubclassId = ""
            };
        }

        int? subLevel = LevelUpRules.SubclassLevelFor(classId);
        bool choosing = subLevel == classLevel && sub.Length == 0;
        if (subLevel.HasValue && classLevel > subLevel && sub.Length == 0)
            return Refuse($"{className} level {classLevel}: this character has no subclass recorded, so the editor will not add this level.");

        if (choosing)
        {
            var subs = LevelUpRules.SubclassChoices(classId, classLevel);
            var choiceSubs = LevelUpChoiceRules.SubclassLevels(classId, classLevel).ToList();
            foreach (var c in choiceSubs)
            {
                var info = LevelUpRules.Subclasses.FirstOrDefault(s => s.Id.Equals(c.SubclassId, StringComparison.OrdinalIgnoreCase));
                if (info != null && !subs.Any(s => s.Id.Equals(info.Id, StringComparison.OrdinalIgnoreCase))) subs.Add(info);
            }
            var left = LevelUpTable.SubclassesOf(classId)
                .Where(x => !subs.Any(s => s.Id.Equals(x.Id, StringComparison.OrdinalIgnoreCase)))
                .Select(x => LevelUpRules.SubclassName(x.Id) + " (" + (LevelUpRules.Refusal(classId, classLevel, x.Id, true) ?? "not checked") + ")").ToList();
            if (subs.Count == 0)
                return Refuse($"{className} level {classLevel} picks a subclass, and every {className} subclass asks for choices at this level that the editor cannot write yet: " + string.Join("; ", left) + ". Choose it in the game's level-up screen.");
            return new LevelUpStep
            {
                CharacterLevel = charLevel, ClassId = classId, ClassName = className, ClassLevel = classLevel,
                Writable = true, NeedsSubclass = true, SubclassChoices = subs, SubclassChoiceLevels = choiceSubs,
                Reason = (choiceSubs.Count > 0
                    ? $"{className} level {classLevel}: choose a subclass and the picks it asks for."
                    : $"{className} level {classLevel}: choose a subclass.")
                    + (left.Count > 0 ? " Not listed, because they ask for choices the editor cannot write yet: " + string.Join("; ", left) + ". Pick those in the game's level-up screen." : ""),
                CurrentSubclassId = sub
            };
        }

        // Levels with picks (spells, cantrips, passives, Expertise), from the game's level-up table (LevelUpTable).
        var picksLevel = LevelUpChoiceRules.Find(classId, classLevel, sub, false, false);
        if (picksLevel != null)
        {
            if (picksLevel.FeatLevel != FeatProgression.GrantsFeat(classId, classLevel, catalog))
                return Refuse($"{className} level {classLevel}: the game data and the editor disagree about whether this level gives a feat, so the editor will not write it.");
            var featList = picksLevel.FeatLevel ? LevelUpRules.FeatChoices(catalog) : new List<(string Id, string Name)>();
            string asks = string.Join(", ", picksLevel.Groups.Where(g => g.Count > 0).Select(g => g.What));
            return new LevelUpStep
            {
                CharacterLevel = charLevel, ClassId = classId, ClassName = className, ClassLevel = classLevel,
                Writable = true, NeedsFeat = picksLevel.FeatLevel, FeatChoices = featList, Choice = picksLevel,
                Reason = $"{className} level {classLevel}: " + (picksLevel.FeatLevel ? "choose a feat" + (asks.Length > 0 ? " and " + asks : "") : asks.Length > 0 ? "choose " + asks : "no choices at this level") + "."
                    + (picksLevel.Groups.Any(g => g.Replace) ? " (Swapping a known spell is left to the game.)" : ""),
                CurrentSubclassId = sub
            };
        }

        var evidence = LevelUpRules.Find(classId, classLevel, sub, false);
        if (evidence == null)
        {
            string subName = sub.Length == 0 ? "" : " (" + LevelUpRules.SubclassName(sub) + ")";
            return Refuse($"{className}{subName} level {classLevel} asks for " + (LevelUpRules.Refusal(classId, classLevel, sub, false) ?? "choices the game data does not describe") + ", which the editor cannot write yet. Choose this level in the game's level-up screen.");
        }

        bool featLevel = evidence.FeatLevel;
        if (featLevel != FeatProgression.GrantsFeat(classId, classLevel, catalog))
            return Refuse($"{className} level {classLevel}: the game data and the editor disagree about whether this level gives a feat, so the editor will not write it.");

        var feats = featLevel ? LevelUpRules.FeatChoices(catalog) : new List<(string Id, string Name)>();
        return new LevelUpStep
        {
            CharacterLevel = charLevel, ClassId = classId, ClassName = className, ClassLevel = classLevel,
            Writable = true, NeedsFeat = featLevel, FeatChoices = feats,
            Reason = featLevel
                ? $"{className} level {classLevel}: choose a feat (Ability Improvement asks for two ability picks; feats with their own picks ask for those too)."
                : $"{className} level {classLevel}: no choices at this level.",
            CurrentSubclassId = sub
        };
    }

    /// <summary>Checks every pick in order and returns the steps they fill. Throws with a plain-English reason when one cannot be written.</summary>
    public static List<LevelUpStep> Validate(State state, IReadOnlyList<LevelUpPick> picks, int entitledLevel, string characterName, GameFeatCatalog? catalog)
    {
        if (picks.Count == 0) throw new SaveFormatException("No level-ups were chosen.");
        if (state.Problem.Length > 0) throw new SaveFormatException(characterName + ": " + state.Problem);
        var steps = new List<LevelUpStep>();
        var planned = new List<LevelUpPick>();
        var featsTaken = new HashSet<string>(state.History.Where(h => h.FeatId != E).Select(h => h.FeatId), StringComparer.OrdinalIgnoreCase);
        var raised = new int[6];
        foreach (var pick in picks)
        {
            var step = NextStep(state, planned, pick.ClassId, catalog);
            if (!step.Writable) throw new SaveFormatException(characterName + ", level " + step.CharacterLevel + ": " + step.Reason);
            if (step.CharacterLevel > entitledLevel)
                throw new SaveFormatException($"{characterName} can only be levelled to {entitledLevel}, the level the game offers. Raise the offered level first.");
            string where = $"{characterName}, level {step.CharacterLevel}";
            if (step.NeedsSubclass)
            {
                if (string.IsNullOrWhiteSpace(pick.SubclassId) || !step.SubclassChoices.Any(s => s.Id.Equals(pick.SubclassId, StringComparison.OrdinalIgnoreCase)))
                    throw new SaveFormatException($"{where}: choose one of the listed {step.ClassName} subclasses.");
            }
            else if (!string.IsNullOrWhiteSpace(pick.SubclassId))
                throw new SaveFormatException($"{where}: {step.ClassName} level {step.ClassLevel} does not pick a subclass.");
            if (step.NeedsFeat)
            {
                if (string.IsNullOrWhiteSpace(pick.FeatId) || !step.FeatChoices.Any(f => f.Id.Equals(pick.FeatId, StringComparison.OrdinalIgnoreCase)))
                    throw new SaveFormatException($"{where}: choose one of the listed feats.");
                var feat = catalog?.Find(pick.FeatId!);
                bool asi = pick.FeatId!.Equals(LevelUpRules.AbilityImprovementFeat, StringComparison.OrdinalIgnoreCase);
                bool multiple = asi || (feat?.CanTakeMultiple ?? false) || (LevelUpTable.Feat(pick.FeatId!)?.Multiple ?? false);
                string featRefusal = LevelUpTable.FeatRefusal(pick.FeatId!);
                if (featRefusal.Length > 0)
                    throw new SaveFormatException($"{where}: {FeatNames.Display(pick.FeatId, catalog)} asks for {featRefusal}, so choose it in the game's level-up screen.");
                string? unmet = FeatRequirementUnmet(state, planned, pick.FeatId!, raised);
                if (unmet != null)
                    throw new SaveFormatException($"{where}: {FeatNames.Display(pick.FeatId, catalog)} needs {unmet}, so choose it in the game's level-up screen.");
                if (featsTaken.Contains(pick.FeatId!) && !multiple)
                    throw new SaveFormatException($"{characterName} already has {FeatNames.Display(pick.FeatId, catalog)}.");
                featsTaken.Add(pick.FeatId!);
            }
            else if (!string.IsNullOrWhiteSpace(pick.FeatId))
                throw new SaveFormatException($"{where}: {step.ClassName} level {step.ClassLevel} does not give a feat.");

            var groups = step.GroupsFor(pick.SubclassId, pick.FeatId);
            var ability = groups.FirstOrDefault(g => g.Kind == "Ability");
            if (ability == null && pick.Abilities.Count > 0)
                throw new SaveFormatException($"{where}: ability increases are only picked with the Ability Improvement feat.");
            int wanted = groups.Where(g => g.Kind != "Ability").Sum(g => g.Count);
            if (pick.Choices.Count != wanted)
            {
                if (wanted == 0)
                    throw new SaveFormatException($"{where}: {step.ClassName} level {step.ClassLevel} does not ask for spells or a passive here.");
                throw new SaveFormatException($"{where}: choose exactly " + string.Join(" and ", groups.Where(g => g.Kind != "Ability" && g.Count > 0).Select(g => g.What)) + ".");
            }
            var split = SplitChoices(groups, pick);
            var swapGroups = groups.Where(g => g.PassiveSwap).ToList();
            if (pick.Swaps.Count > swapGroups.Sum(g => g.SwapCount))
                throw new SaveFormatException(swapGroups.Count == 0
                    ? $"{where}: {step.ClassName} level {step.ClassLevel} does not offer a passive swap."
                    : $"{where}: only one {swapGroups[0].Label?.Replace("swap ", "") ?? "passive"} can be swapped on this level.");
            var held = HeldPassives(state, planned);
            foreach (var (oldId, newId) in pick.Swaps)
            {
                var g = swapGroups[0];
                if (!g.Options.Contains(oldId, StringComparer.Ordinal) || !g.Options.Contains(newId, StringComparer.Ordinal))
                    throw new SaveFormatException($"{where}: a swap must be between two choices on the {g.Label?.Replace("swap ", "")} list.");
                if (!held.Contains(oldId))
                    throw new SaveFormatException($"{where}: {characterName} does not have {LevelUpChoiceRules.OptionName(oldId)}, so it cannot be swapped.");
                if (held.Contains(newId) || oldId == newId)
                    throw new SaveFormatException($"{characterName} already has {LevelUpChoiceRules.OptionName(newId)}, so it cannot be picked again.");
            }
            var plannedSkills = planned.SelectMany((p, pi) => steps[pi].GroupsFor(p.SubclassId, p.FeatId).Zip(SplitChoices(steps[pi].GroupsFor(p.SubclassId, p.FeatId), p)))
                .Where(z => z.First.Kind == "Skill").SelectMany(z => z.Second).ToHashSet(StringComparer.Ordinal);
            var plannedExpertise = planned.SelectMany((p, pi) => steps[pi].GroupsFor(p.SubclassId, p.FeatId).Zip(SplitChoices(steps[pi].GroupsFor(p.SubclassId, p.FeatId), p)))
                .Where(z => z.First.Kind == "Expertise").SelectMany(z => z.Second).ToHashSet(StringComparer.Ordinal);
            for (int gi = 0; gi < groups.Count; gi++)
            {
                var g = groups[gi];
                var values = split[gi];
                if (values.Count != g.Count)
                    throw new SaveFormatException($"{where}: choose exactly {g.What}.");
                if (!g.AllowRepeat && values.Distinct(StringComparer.Ordinal).Count() != values.Count)
                    throw new SaveFormatException($"{where}: the same choice was picked twice.");
                foreach (var id in values)
                {
                    if (!g.Options.Contains(id, StringComparer.Ordinal))
                        throw new SaveFormatException($"{where}: {LevelUpChoiceRules.OptionName(id)} is not on the list for this level.");
                    if (g.Kind == "Spell")
                    {
                        // A class spell is "known" only within that class: the game let a Bard learn Mage Hand that the
                        // character already had as a Wizard, and a Sorcerer learn the Wizard's Magic Missile (Ref Feat
                        // ... and Ref Multi Sorcerer Draconic 1). A feat's spells are its own: the game let Spell Sniper
                        // take Fire Bolt and Magic Initiate: Wizard take Burning Hands that the Wizard levels already had.
                        bool featSpell = g.OwnerType == 5;
                        bool known = (!featSpell && state.History.Where(h => h.ClassId.Equals(step.ClassId, StringComparison.OrdinalIgnoreCase))
                                .SelectMany(h => h.Choices).Where(c => c.Kind == g.RecordKind).SelectMany(c => c.Values).Contains(id, StringComparer.Ordinal))
                            || (!featSpell && planned.Where((p, pi) => steps[pi].ClassId.Equals(step.ClassId, StringComparison.OrdinalIgnoreCase)).SelectMany(p => p.Choices).Contains(id, StringComparer.Ordinal))
                            || split.Where((v, k) => k < gi).SelectMany(v => v).Contains(id, StringComparer.Ordinal);
                        if (known)
                            throw new SaveFormatException($"{characterName} already has {LevelUpChoiceRules.OptionName(id)}, so it cannot be picked again.");
                    }
                    else if (g.Kind == "Passive")
                    {
                        bool known = held.Contains(id) || pick.Swaps.Any(s => s.New == id)
                            || split.Where((v, k) => k < gi).SelectMany(v => v).Contains(id, StringComparer.Ordinal);
                        if (known)
                            throw new SaveFormatException($"{characterName} already has {LevelUpChoiceRules.OptionName(id)}, so it cannot be picked again.");
                    }
                    else if (g.Kind == "Skill")
                    {
                        if (state.Proficient == null)
                            throw new SaveFormatException($"{where}: the editor could not read this character's skills, so new skill proficiencies are left to the game's level-up screen.");
                        if (state.Proficient.Contains(id) || plannedSkills.Contains(id))
                            throw new SaveFormatException($"{characterName} is already proficient in {id}, so it cannot be picked again.");
                    }
                    else if (g.Kind == "Expertise")
                    {
                        string? why = ExpertiseRefusal(state, g, id, plannedSkills, plannedExpertise.Union(split.Where((v, k) => k < gi && groups[k].Kind == "Expertise").SelectMany(v => v)).ToHashSet(StringComparer.Ordinal), characterName);
                        if (why != null) throw new SaveFormatException(why.StartsWith(characterName, StringComparison.Ordinal) ? why : $"{where}: {why}");
                    }
                }
                if (g.Kind == "Ability")
                {
                    foreach (var id in values) raised[Array.IndexOf(LevelUpChoiceRules.AbilityNames, id)]++;
                    if (state.Scores != null)
                        for (int a = 0; a < 6; a++)
                            if (state.Scores[a] + raised[a] > 20)
                                throw new SaveFormatException($"{where}: {LevelUpChoiceRules.AbilityNames[a]} would go above 20, which Ability Improvement does not allow.");
                }
            }
            steps.Add(step);
            planned.Add(pick);
        }
        return steps;
    }

    /// <summary>
    /// Why this skill cannot take Expertise the editor writes (plain English), or null when it can. Expertise limited to
    /// proficient skills (SelectSkillsExpertise(list, n[, true])) goes on any skill the character is proficient in or picks
    /// earlier in the same edit; Knowledge Domain's list (the 'false' form) needs no proficiency.
    /// </summary>
    public static string? ExpertiseRefusal(State state, LevelUpChoiceRules.ChoiceGroup g, string id, ISet<string> plannedSkills, ISet<string> plannedExpertise, string characterName)
    {
        if (state.Proficient == null || state.Expert == null || state.ExpertiseReady == null)
            return "the editor could not read this character's skills, so Expertise is left to the game's level-up screen.";
        if (state.Expert.Contains(id) || plannedExpertise.Contains(id))
            return $"{characterName} already has Expertise in {id}.";
        if (!g.ProficientOnly) return null;
        if (!state.Proficient.Contains(id) && !plannedSkills.Contains(id))
            return $"{characterName} is not proficient in {id}, so it cannot get Expertise.";
        return null;
    }

    /// <summary>
    /// A feat requirement from the game data (Feats.lsx) the character does not meet, in plain English, or null when
    /// met. Armour proficiency counts only what the editor can confirm: class and subclass levels and the armour feats
    /// (race armour training is not read, so those feats are left to the game's level-up screen).
    /// </summary>
    public static string? FeatRequirementUnmet(State state, IReadOnlyList<LevelUpPick> planned, string featId, int[] raised)
    {
        var f = LevelUpTable.Feat(featId);
        if (f == null) return null;
        foreach (var req in f.Requirements)
        {
            var m = System.Text.RegularExpressions.Regex.Match(req, @"^FeatRequirementAbilityGreaterEqual\('(\w+)',(\d+)\)$");
            if (m.Success)
            {
                int a = Array.IndexOf(LevelUpChoiceRules.AbilityNames, m.Groups[1].Value);
                int need = int.Parse(m.Groups[2].Value);
                if (a < 0 || state.Scores == null) return m.Groups[1].Value + " " + need + " or more (the editor could not read the score)";
                if (state.Scores[a] + raised[a] < need) return m.Groups[1].Value + " " + need + " or more";
                continue;
            }
            m = System.Text.RegularExpressions.Regex.Match(req, @"^FeatRequirementProficiency\('(\w+)'\)$");
            if (m.Success)
            {
                if (!ArmourProficiencies(state, planned).Contains(m.Groups[1].Value))
                    return ProficiencyName(m.Groups[1].Value) + " proficiency from a class or feat";
                continue;
            }
            return "a requirement the editor cannot check (" + req + ")";
        }
        return null;
    }

    private static string ProficiencyName(string p) => p switch
    {
        "LightArmor" => "light armour", "MediumArmor" => "medium armour", "HeavyArmor" => "heavy armour", "Shields" => "shield", _ => p
    };

    /// <summary>Armour proficiencies the character's recorded and planned class levels and feats give.</summary>
    public static HashSet<string> ArmourProficiencies(State state, IReadOnlyList<LevelUpPick> planned)
    {
        var got = new HashSet<string>(StringComparer.Ordinal);
        var levels = state.History.Select(h => (h.ClassId, h.SubclassId, h.FeatId)).ToList();
        levels.AddRange(planned.Select(p => (p.ClassId, p.SubclassId ?? LevelUpRecords.EmptyGuid, p.FeatId ?? LevelUpRecords.EmptyGuid)));
        string first = levels.Count > 0 ? levels[0].ClassId : "";
        var classLevel = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var subclassOf = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (cls, sub, _) in levels)
            if (!string.IsNullOrEmpty(sub) && sub != LevelUpRecords.EmptyGuid) subclassOf[cls] = sub;
        foreach (var c in state.Classes)
            if (!string.IsNullOrEmpty(c.SubclassId) && c.SubclassId != LevelUpRecords.EmptyGuid) subclassOf.TryAdd(c.ClassId, c.SubclassId);
        foreach (var (cls, _, feat) in levels)
        {
            int n = classLevel[cls] = (classLevel.TryGetValue(cls, out var k) ? k : 0) + 1;
            bool mc = n == 1 && !cls.Equals(first, StringComparison.OrdinalIgnoreCase);
            foreach (var row in (LevelUpTable.Class(cls)?.Rows ?? Array.Empty<LevelUpTable.Row>()).Where(r => r.Level == n && r.Multiclass == mc))
                got.UnionWith(row.Proficiencies);
            if (subclassOf.TryGetValue(cls, out var s))
                foreach (var row in (LevelUpTable.Subclass(s)?.Rows ?? Array.Empty<LevelUpTable.Row>()).Where(r => r.Level == n && !r.Multiclass))
                    got.UnionWith(row.Proficiencies);
            if (feat != LevelUpRecords.EmptyGuid && LevelUpTable.Feat(feat) is { } fe) got.UnionWith(fe.Proficiencies);
        }
        return got;
    }

    /// <summary>Splits a pick's values over the level's groups: Ability Improvement takes Abilities, the rest take Choices in order.</summary>
    public static List<List<string>> SplitChoices(IReadOnlyList<LevelUpChoiceRules.ChoiceGroup> groups, LevelUpPick pick)
    {
        var result = new List<List<string>>();
        int at = 0;
        foreach (var g in groups)
        {
            if (g.Kind == "Ability") { result.Add(pick.Abilities.ToList()); continue; }
            result.Add(pick.Choices.Skip(at).Take(g.Count).ToList());
            at += g.Count;
        }
        return result;
    }

    /// <summary>
    /// Passives the character holds from level-up picks: every passive picked, with swaps applied in order
    /// (a recorded swap reads back as "new (replaces old)"), plus the picks planned earlier in this edit.
    /// </summary>
    public static HashSet<string> HeldPassives(State state, IReadOnlyList<LevelUpPick> planned)
    {
        var held = new HashSet<string>(StringComparer.Ordinal);
        foreach (var value in state.History.SelectMany(h => h.Choices).Where(c => c.Kind == "Passive").SelectMany(c => c.Values))
        {
            int at = value.IndexOf(" (replaces ", StringComparison.Ordinal);
            if (at < 0) { held.Add(value); continue; }
            string now = value[..at], was = value[(at + 11)..].TrimEnd(')');
            if (was.Length > 0) held.Remove(was);
            if (now.Length > 0) held.Add(now);
        }
        foreach (var p in planned)
        {
            foreach (var c in p.Choices) held.Add(c);
            foreach (var (o, n) in p.Swaps) { held.Remove(o); held.Add(n); }
        }
        return held;
    }

    /// <summary>What LevelUpRecords reads back for these groups and values (slot order, then group order).</summary>
    public static List<LevelUpRecords.LevelChoice> ExpectedChoices(IReadOnlyList<LevelUpChoiceRules.ChoiceGroup> groups, List<List<string>> values,
        IReadOnlyList<(string Old, string New)>? swaps = null)
    {
        var list = new List<(int Slot, int Order, LevelUpRecords.LevelChoice Choice)>();
        int swapAt = 0;
        for (int i = 0; i < groups.Count; i++)
        {
            var v = new List<string>(values[i]);
            if (groups[i].PassiveSwap)
                for (int r = 0; r < groups[i].SwapCount; r++)
                {
                    var s = swaps != null && swapAt < swaps.Count ? swaps[swapAt++] : ("", "");
                    v.Add(s.Item2 + " (replaces " + s.Item1 + ")");
                }
            else if (groups[i].Replace) for (int r = 0; r < groups[i].SwapCount; r++) v.Add(" (replaces )");
            list.Add((groups[i].Slot, i, new LevelUpRecords.LevelChoice(groups[i].RecordKind, v)));
        }
        return list.OrderBy(x => x.Slot).ThenBy(x => x.Order).Select(x => x.Choice).ToList();
    }

    /// <summary>Writes the level-ups into the character data. The caller packs the blob afterwards.</summary>
    public static void Apply(NewAgeBlob blob, PartyMember member, IReadOnlyList<LevelUpPick> picks, int entitledLevel, GameFeatCatalog? catalog)
    {
        int entity = member.EntityIndex;
        var state = ReadState(blob, entity);
        if (state.Problem.Length == 0) state.Scores = member.Abilities?.ToArray();
        var steps = Validate(state, picks, entitledLevel, member.DisplayName, catalog);
        int count = picks.Count;
        var lists = new List<string> { LevelUpRecords.ProgressionTable };
        if (state.HasCreationCopy) lists.Add(LevelUpRecords.CreationTable);
        var groups = steps.Select((s, i) => s.GroupsFor(picks[i].SubclassId, picks[i].FeatId)).ToList();
        var values = groups.Select((g, i) => SplitChoices(g, picks[i])).ToList();
        var allGroups = groups.SelectMany(g => g).ToList();
        bool anyGroups = allGroups.Count > 0;
        // The swap (old, new) each passive-swap group writes: the pick's swaps go to its swap groups in order.
        List<(string Old, string New)> SwapsFor(int i, int gi)
        {
            int before = groups[i].Take(gi).Where(g => g.PassiveSwap).Sum(g => g.SwapCount);
            return picks[i].Swaps.Skip(before).Take(groups[i][gi].PassiveSwap ? groups[i][gi].SwapCount : 0).ToList();
        }
        // The accessory set the game stores at @48 when a level adds a passive that changes the character's look
        // (Wildheart's Animal Heart: Ref Wildheart 3 and 4).
        string raceFamily = RacialTraitCatalog.Race(member.Race, member.RaceId).Family;
        var accessory = new string?[count];
        for (int i = 0; i < count; i++)
        {
            int li = i;
            var added = Enumerable.Range(0, groups[li].Count).Where(gi => groups[li][gi].Kind == "Passive" && !groups[li][gi].PassiveSwap)
                .SelectMany(gi => values[li][gi]).Concat(picks[li].Swaps.Select(s => s.New));
            var sets = added.Select(p => LevelUpTable.AccessorySetFor(p, raceFamily)).Where(x => x != null).Distinct().ToList();
            if (sets.Count > 1) throw new SaveFormatException(member.DisplayName + ": two passives on one level change the character's look, which the editor cannot write yet.");
            accessory[i] = sets.FirstOrDefault();
        }

        // 0. Tables the picks need. Tables the game creates the first time they are used are created the same way.
        if (allGroups.Any(g => g.Kind == "Passive"))
            blob.EnsureUnownedTable(LevelUpChoiceRules.PassiveSelectorTable, LevelUpChoiceRules.SelectorRowLength,
                LevelUpChoiceRules.PassiveSelectorHash, LevelUpChoiceRules.PassiveSelectorVersion);
        if (allGroups.Any(g => g.Kind == "Ability"))
            blob.EnsureUnownedTable(LevelUpChoiceRules.AbilitySelectorTable, LevelUpChoiceRules.AbilitySelectorRowLength,
                LevelUpChoiceRules.AbilitySelectorHash, LevelUpChoiceRules.AbilitySelectorVersion);
        if (allGroups.Any(g => g.Kind == "Expertise"))
            blob.EnsureUnownedTable(LevelUpChoiceRules.ExpertiseSelectorTable, LevelUpChoiceRules.ExpertiseSelectorRowLength,
                LevelUpChoiceRules.ExpertiseSelectorHash, LevelUpChoiceRules.ExpertiseSelectorVersion);
        if (allGroups.Any(g => g.Kind == "Skill"))
            blob.EnsureUnownedTable(LevelUpChoiceRules.SkillSelectorTable, LevelUpChoiceRules.SkillSelectorRowLength,
                LevelUpChoiceRules.SkillSelectorHash, LevelUpChoiceRules.SkillSelectorVersion);
        if (allGroups.Any(g => g.Kind == "Equipment"))
            blob.EnsureUnownedTable(LevelUpChoiceRules.EquipmentSelectorTable, LevelUpChoiceRules.EquipmentSelectorRowLength,
                LevelUpChoiceRules.EquipmentSelectorHash, LevelUpChoiceRules.EquipmentSelectorVersion);
        if (allGroups.Any(g => g.Replace))
            blob.EnsureUnownedTable(LevelUpChoiceRules.ReplaceSlotTable, LevelUpChoiceRules.ReplaceRowLength,
                LevelUpChoiceRules.ReplaceSlotHash, LevelUpChoiceRules.ReplaceSlotVersion);
        const string noTables = "This save does not have the level-up choice tables the editor knows, so these picks cannot be written.";
        if (anyGroups)
        {
            var needed = new List<(string Name, int Length)>
            {
                (LevelUpChoiceRules.BaseSelectorTable, LevelUpChoiceRules.BaseRowLength), (LevelUpChoiceRules.SelectorMetaTable, LevelUpChoiceRules.MetaRowLength),
                (LevelUpChoiceRules.OwnerTypeTable, 8), (LevelUpChoiceRules.AddSlotTable, LevelUpChoiceRules.SlotRowLength)
            };
            if (allGroups.Any(g => g.Kind == "Ability")) { needed.Add((LevelUpChoiceRules.AbilitySlotTable, 8)); needed.Add((LevelUpChoiceRules.AbilityEnumTable, 8)); }
            if (allGroups.Any(g => g.Kind is "Expertise" or "Skill")) { needed.Add((LevelUpChoiceRules.SkillSlotTable, 8)); needed.Add((LevelUpChoiceRules.SkillEnumTable, 8)); }
            if (allGroups.Any(g => g.Replace)) needed.Add((LevelUpChoiceRules.ReplaceSlotTable, LevelUpChoiceRules.ReplaceRowLength));
            foreach (var g in allGroups) needed.Add((g.SelectorTable, g.SelectorLength));
            foreach (var (name, length) in needed)
                if (!blob.ByName.TryGetValue(name, out var t) || t.RowLength != length || t.Owners != null)
                    throw new SaveFormatException(noTables);
        }

        var dataTable = blob.Require(LevelUpRecords.DataTable);
        var abTable = blob.Require(LevelUpRecords.AbilitiesTable);
        var selTable = blob.Require(LevelUpRecords.SelectorsTable);

        // Slot ranges (begin and one-past-end pointers into the slot tables) are re-pointed by row number after the
        // tables grow: a one-past-end pointer cannot be told apart from the next table's first row when a table moves.
        var slotRanges = anyGroups ? CollectSlotRanges(blob) : new List<(string Table, int Row, int Offset, string SlotTable, int First, int Count)>();

        // Enum rows the selectors point at: owner type (3 class, 4 subclass, 5 feat), ability and skill values.
        // The game adds a row the first time a value is used; an existing row is reused.
        int EnumRow(string table, long value)
        {
            var t = blob.Require(table);
            for (int i = 0; i < t.RowCount; i++)
                if ((long)blob.ReadU64(table, i, 0) == value) return i;
            var row = new byte[8];
            BinaryUtil.WriteU64(row, 0, (ulong)value);
            blob.AddRow(table, null, row);
            return t.RowCount - 1;
        }
        var ownerRows = new Dictionary<long, int>();
        foreach (long v in allGroups.Select(g => g.OwnerType).Distinct()) ownerRows[v] = EnumRow(LevelUpChoiceRules.OwnerTypeTable, v);
        var abilityRows = new Dictionary<long, int>();
        var skillRows = new Dictionary<long, int>();
        for (int i = 0; i < count; i++)
            for (int gi = 0; gi < groups[i].Count; gi++)
                foreach (var id in values[i][gi])
                {
                    if (groups[i][gi].Kind == "Ability")
                    {
                        long v = Array.IndexOf(LevelUpChoiceRules.AbilityNames, id) + 1;
                        if (!abilityRows.ContainsKey(v)) abilityRows[v] = EnumRow(LevelUpChoiceRules.AbilityEnumTable, v);
                    }
                    else if (groups[i][gi].Kind is "Expertise" or "Skill")
                    {
                        long v = Array.IndexOf(LevelUpChoiceRules.SkillNamesInGameOrder, id);
                        if (!skillRows.ContainsKey(v)) skillRows[v] = EnumRow(LevelUpChoiceRules.SkillEnumTable, v);
                    }
                }

        string SlotTableOf(LevelUpChoiceRules.ChoiceGroup g) => g.Kind switch
        {
            "Ability" => LevelUpChoiceRules.AbilitySlotTable, "Expertise" or "Skill" => LevelUpChoiceRules.SkillSlotTable, _ => LevelUpChoiceRules.AddSlotTable
        };

        int existingBaseRows = blob.ByName.TryGetValue(LevelUpChoiceRules.BaseSelectorTable, out var baseBefore) ? baseBefore.RowCount : 0;
        // 1. New rows. Pointer fields are filled in once every table has its final place.
        var ff = Enumerable.Repeat((byte)0xFF, LevelUpRecords.SelectorsRowLength).ToArray();
        var rowIndex = new List<(int Data, int Ab, int Sel)>();
        var groupRows = new List<List<(int Meta, int Base, int Selector, int FirstSlot, int Replace)>>();
        foreach (var _ in lists)
        {
            for (int i = 0; i < count; i++)
            {
                var data = new byte[LevelUpRecords.DataRowLength];
                Array.Fill(data, (byte)0xFF, 64, 32);
                blob.AddRow(LevelUpRecords.DataTable, null, data);
                int d = dataTable.RowCount - 1;
                blob.AddRow(LevelUpRecords.AbilitiesTable, null, Enumerable.Repeat((byte)0xFF, LevelUpRecords.AbilitiesRowLength).ToArray());
                int a = abTable.RowCount - 1;
                blob.AddRow(LevelUpRecords.SelectorsTable, null, (byte[])ff.Clone());
                int s = selTable.RowCount - 1;
                rowIndex.Add((d, a, s));

                var rows = new List<(int Meta, int Base, int Selector, int FirstSlot, int Replace)>();
                for (int gi = 0; gi < groups[i].Count; gi++)
                {
                    var g = groups[i][gi];
                    blob.AddRow(LevelUpChoiceRules.SelectorMetaTable, null, new byte[LevelUpChoiceRules.MetaRowLength]);
                    int meta = blob.Require(LevelUpChoiceRules.SelectorMetaTable).RowCount - 1;
                    blob.AddRow(LevelUpChoiceRules.BaseSelectorTable, null, new byte[LevelUpChoiceRules.BaseRowLength]);
                    int bas = blob.Require(LevelUpChoiceRules.BaseSelectorTable).RowCount - 1;
                    var selector = new byte[g.SelectorLength];
                    if (g.SelectorLength == LevelUpChoiceRules.SelectorRowLength) Array.Fill(selector, (byte)0xFF, 24, 32);
                    blob.AddRow(g.SelectorTable, null, selector);
                    int sel = blob.Require(g.SelectorTable).RowCount - 1;
                    string slotTable = SlotTableOf(g);
                    int first = blob.Require(slotTable).RowCount;
                    foreach (var __ in values[i][gi])
                        blob.AddRow(slotTable, null, new byte[blob.Require(slotTable).RowLength]);
                    int replace = -1;
                    if (g.Replace)
                    {
                        // One empty "no spell swapped" entry per swap the level offers (Sorcerer and Warlock offer two).
                        for (int r = 0; r < g.SwapCount; r++)
                            blob.AddRow(LevelUpChoiceRules.ReplaceSlotTable, null, new byte[LevelUpChoiceRules.ReplaceRowLength]);
                        replace = blob.Require(LevelUpChoiceRules.ReplaceSlotTable).RowCount - g.SwapCount;
                    }
                    rows.Add((meta, bas, sel, first, replace));
                }
                groupRows.Add(rows);
            }
        }

        // 2. Side data: the 28-byte ability arrays (contiguous, as the game writes them), the longer pointer lists,
        //    the level's strings (one pool per level: selector ids, then picked names; shared by both copies),
        //    each slot's selector pointer list, and a longer class list when a new class starts.
        ulong abilityBlock = blob.Append(new byte[LevelUpRecords.AbilityArrayLength * rowIndex.Count]);
        var oldLists = lists.Select(t => LevelUpRecords.RecordPointers(blob, t, entity)).ToList();
        var listAt = new List<ulong>();
        foreach (var old in oldLists)
            listAt.Add(blob.Append(new byte[(old.Count + count) * 8]));
        var pools = new ulong[count];
        var poolText = new string[count];
        for (int i = 0; i < count; i++)
        {
            if (groups[i].Count == 0) continue;
            var sb = new StringBuilder();
            for (int gi = 0; gi < groups[i].Count; gi++)
            {
                sb.Append(groups[i][gi].BaseText);
                if (groups[i][gi].Kind is "Spell" or "Passive" or "Equipment") foreach (var id in values[i][gi]) sb.Append(id);
                if (groups[i][gi].PassiveSwap) foreach (var (o, n) in SwapsFor(i, gi)) sb.Append(o).Append(n);
            }
            poolText[i] = sb.ToString();
            // A level whose only selector stores no text (Expertise alone, Rogue 6 outside Arcane Trickster) gets no
            // string pool; its empty text view points at the start of another string, as the game's empty views do.
            if (poolText[i].Length == 0) continue;
            pools[i] = blob.Append(Encoding.ASCII.GetBytes(poolText[i]));
        }
        var slotLists = new Dictionary<(int K, int Slot), ulong>();
        for (int k = 0; k < rowIndex.Count; k++)
            foreach (var slot in groups[k % count].Select(g => g.Slot).Distinct())
                slotLists[(k, slot)] = blob.Append(new byte[8 * groups[k % count].Count(g => g.Slot == slot)]);
        // The character's first class (the class of character level 1); selectors of any other class store 1 at SelectorMeta byte 44.
        var firstClassId = state.History.OrderBy(h => h.CharacterLevel).Select(h => h.ClassId).FirstOrDefault() ?? picks[0].ClassId;
        var newClassIds = picks.Select(p => p.ClassId).Where(id => !state.Classes.Any(c => c.ClassId.Equals(id, StringComparison.OrdinalIgnoreCase)))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        ulong newClassArray = 0;
        if (newClassIds.Count > 0)
            newClassArray = blob.Append(new byte[(state.Classes.Count + newClassIds.Count) * LevelUpRecords.ClassEntryLength]);
        blob.FlushDeferredRelocate();

        for (int i = 0; i < count; i++)
        {
            if (groups[i].Count == 0 || poolText[i].Length > 0) continue;
            int other = Enumerable.Range(0, count).Where(j => poolText[j] is { Length: > 0 }).OrderBy(j => j < i ? 1 : 0).ThenBy(j => Math.Abs(j - i)).DefaultIfEmpty(-1).First();
            if (other >= 0) { pools[i] = pools[other]; continue; }
            var baseTable = blob.Require(LevelUpChoiceRules.BaseSelectorTable);
            int textRow = Enumerable.Range(0, existingBaseRows).Reverse().FirstOrDefault(r => blob.ReadU64(baseTable.Name, r, 24) % (1UL << 32) > 0, -1);
            if (textRow < 0) throw new SaveFormatException("This level's picks have no text to store and the save has no selector text to point at, so the save was not changed.");
            pools[i] = blob.ReadU64(baseTable.Name, textRow, 16);
        }

        // Lists may have been relocated by the appends only if tables moved; read them again.
        oldLists = lists.Select(t => LevelUpRecords.RecordPointers(blob, t, entity)).ToList();

        ulong RowAt(NewAgeTable t, int row) => (ulong)(t.Start - NewAgeBlob.HeaderLength) + (ulong)(row * t.RowLength);

        foreach (var (table, row, offset, slotName, first, n) in slotRanges)
        {
            var slots = blob.Require(slotName);
            var range = new byte[16];
            BinaryUtil.WriteU64(range, 0, RowAt(slots, first));
            BinaryUtil.WriteU64(range, 8, RowAt(slots, first + n));
            blob.WriteData(RowAt(blob.Require(table), row) + (ulong)offset, range);
        }

        // 3. Fill the rows.
        for (int k = 0; k < rowIndex.Count; k++)
        {
            var (d, a, s) = rowIndex[k];
            int i0 = k % count;
            var pick = picks[i0];
            var step = steps[i0];
            var data = new byte[LevelUpRecords.DataRowLength];
            LarianGuid.Parse(pick.ClassId).Bytes.CopyTo(data, 0);
            if (step.NeedsSubclass) LarianGuid.Parse(pick.SubclassId!).Bytes.CopyTo(data, 16);
            if (step.NeedsFeat) LarianGuid.Parse(pick.FeatId!).Bytes.CopyTo(data, 32);
            if (accessory[i0] != null) LarianGuid.Parse(accessory[i0]!).Bytes.CopyTo(data, 48);
            BinaryUtil.WriteU64(data, 64, RowAt(abTable, a));
            BinaryUtil.WriteU64(data, 72, RowAt(selTable, s));
            Array.Fill(data, (byte)0xFF, 80, 16);
            blob.WriteData(RowAt(dataTable, d), data);

            ulong arr = abilityBlock + (ulong)(k * LevelUpRecords.AbilityArrayLength);
            var ab = new byte[16];
            BinaryUtil.WriteU64(ab, 0, arr);
            BinaryUtil.WriteU64(ab, 8, arr + LevelUpRecords.AbilityArrayLength);
            blob.WriteData(RowAt(abTable, a), ab);

            if (groups[i0].Count == 0) continue;
            var metaTable = blob.Require(LevelUpChoiceRules.SelectorMetaTable);
            var baseTable = blob.Require(LevelUpChoiceRules.BaseSelectorTable);
            var ownerTable = blob.Require(LevelUpChoiceRules.OwnerTypeTable);
            ulong at = pools[i0];
            var perSlot = new Dictionary<int, List<ulong>>();
            for (int gi = 0; gi < groups[i0].Count; gi++)
            {
                var g = groups[i0][gi];
                var cr = groupRows[k][gi];
                var selectorTable = blob.Require(g.SelectorTable);
                var slotTable = blob.Require(SlotTableOf(g));

                var meta = new byte[LevelUpChoiceRules.MetaRowLength];
                BinaryUtil.WriteU64(meta, 0, RowAt(ownerTable, ownerRows[g.OwnerType]));
                LarianGuid.Parse(g.OwnerId).Bytes.CopyTo(meta, 8);
                // A feat-owned selector (Ability Improvement) also names the class that took the feat (every Ref ASI level).
                if (g.OwnerType == 5) LarianGuid.Parse(step.ClassId).Bytes.CopyTo(meta, 24);
                BinaryUtil.WriteU32(meta, 40, (uint)step.ClassLevel);
                // Byte 44 is 1 on a class-owned selector whenever that class is not the character's first class, on
                // every level of it, not only the level that starts it (game-made Fighter 5 / Rogue 6: the Rogue 6
                // Expertise selector stores 1; with 0 the game read the pick but never applied it). Subclass and feat
                // selectors store 0 (Ref Multi Cleric 1: Cleric cantrips 1, Death Domain's Toll the Dead 0).
                meta[44] = g.OwnerType == 3 && !step.ClassId.Equals(firstClassId, StringComparison.OrdinalIgnoreCase) ? (byte)1 : (byte)0;
                blob.WriteData(RowAt(metaTable, cr.Meta), meta);

                var bas = new byte[LevelUpChoiceRules.BaseRowLength];
                BinaryUtil.WriteU64(bas, 0, RowAt(metaTable, cr.Meta));
                BinaryUtil.WriteU32(bas, 8, (uint)g.BaseIndex);
                BinaryUtil.WriteU64(bas, 16, at);
                BinaryUtil.WriteU32(bas, 24, (uint)g.BaseText.Length);
                blob.WriteData(RowAt(baseTable, cr.Base), bas);
                at += (ulong)g.BaseText.Length;

                var picked = values[i0][gi];
                for (int n = 0; n < picked.Count; n++)
                {
                    if (g.Kind is "Spell" or "Passive" or "Equipment")
                    {
                        var slot = new byte[LevelUpChoiceRules.SlotRowLength];
                        BinaryUtil.WriteU64(slot, 0, at);
                        BinaryUtil.WriteU32(slot, 8, (uint)picked[n].Length);
                        blob.WriteData(RowAt(slotTable, cr.FirstSlot + n), slot);
                        at += (ulong)picked[n].Length;
                    }
                    else
                    {
                        int enumRow = g.Kind == "Ability"
                            ? abilityRows[Array.IndexOf(LevelUpChoiceRules.AbilityNames, picked[n]) + 1]
                            : skillRows[Array.IndexOf(LevelUpChoiceRules.SkillNamesInGameOrder, picked[n])];
                        var enumTable = blob.Require(g.Kind == "Ability" ? LevelUpChoiceRules.AbilityEnumTable : LevelUpChoiceRules.SkillEnumTable);
                        var slot = new byte[8];
                        BinaryUtil.WriteU64(slot, 0, RowAt(enumTable, enumRow));
                        blob.WriteData(RowAt(slotTable, cr.FirstSlot + n), slot);
                    }
                }

                var selector = new byte[g.SelectorLength];
                BinaryUtil.WriteU64(selector, 0, RowAt(baseTable, cr.Base));
                LarianGuid.Parse(g.ListId).Bytes.CopyTo(selector, 8);
                if (picked.Count > 0)
                {
                    BinaryUtil.WriteU64(selector, 24, RowAt(slotTable, cr.FirstSlot));
                    BinaryUtil.WriteU64(selector, 32, RowAt(slotTable, cr.FirstSlot) + (ulong)(picked.Count * slotTable.RowLength));
                }
                else Array.Fill(selector, (byte)0xFF, 24, 16);
                if (g.SelectorLength == LevelUpChoiceRules.SelectorRowLength)
                {
                    if (cr.Replace >= 0)
                    {
                        // The game's "nothing swapped" entry: two empty string views. A passive swap stores the old
                        // passive @0 and the new one @16 (Ref Wildheart 4: TotemSpirit_Bear > TotemSpirit_Eagle).
                        var replaceTable = blob.Require(LevelUpChoiceRules.ReplaceSlotTable);
                        var swaps = g.PassiveSwap ? SwapsFor(i0, gi) : new List<(string Old, string New)>();
                        for (int r = 0; r < g.SwapCount; r++)
                        {
                            var rep = new byte[LevelUpChoiceRules.ReplaceRowLength];
                            if (r < swaps.Count)
                            {
                                BinaryUtil.WriteU64(rep, 0, at);
                                BinaryUtil.WriteU32(rep, 8, (uint)swaps[r].Old.Length);
                                at += (ulong)swaps[r].Old.Length;
                                BinaryUtil.WriteU64(rep, 16, at);
                                BinaryUtil.WriteU32(rep, 24, (uint)swaps[r].New.Length);
                                at += (ulong)swaps[r].New.Length;
                            }
                            else
                            {
                                BinaryUtil.WriteU64(rep, 0, pools[i0]);
                                BinaryUtil.WriteU64(rep, 16, pools[i0]);
                            }
                            blob.WriteData(RowAt(replaceTable, cr.Replace + r), rep);
                        }
                        BinaryUtil.WriteU64(selector, 40, RowAt(replaceTable, cr.Replace));
                        BinaryUtil.WriteU64(selector, 48, RowAt(replaceTable, cr.Replace) + (ulong)(g.SwapCount * LevelUpChoiceRules.ReplaceRowLength));
                    }
                    else Array.Fill(selector, (byte)0xFF, 40, 16);
                }
                else if (g.Kind == "Expertise") selector[40] = g.ProficientOnly ? (byte)1 : (byte)0; // SelectSkillsExpertise(..., true) stores 1
                blob.WriteData(RowAt(selectorTable, cr.Selector), selector);

                if (!perSlot.TryGetValue(g.Slot, out var ptrs)) perSlot[g.Slot] = ptrs = new List<ulong>();
                ptrs.Add(RowAt(selectorTable, cr.Selector));
            }
            foreach (var (slot, ptrs) in perSlot)
            {
                ulong listPos = slotLists[(k, slot)];
                var bytes = new byte[8 * ptrs.Count];
                for (int n = 0; n < ptrs.Count; n++) BinaryUtil.WriteU64(bytes, n * 8, ptrs[n]);
                blob.WriteData(listPos, bytes);
                var range = new byte[16];
                BinaryUtil.WriteU64(range, 0, listPos);
                BinaryUtil.WriteU64(range, 8, listPos + (ulong)bytes.Length);
                blob.WriteData(RowAt(selTable, s) + (ulong)(slot * 16), range);
            }
        }

        // 3b. The game keeps the spells prepared on its level-up screen on the level records only until the save is
        //     loaded again (a freshly loaded save has every list cleared). The editor clears them the same way.
        var cleared = Enumerable.Repeat((byte)0xFF, 16).ToArray();
        foreach (var old in oldLists)
            foreach (var p in old)
                blob.WriteData(p + 80, cleared);

        // 4. Longer pointer lists, then point the owned rows at them.
        for (int li = 0; li < lists.Count; li++)
        {
            var bytes = new byte[(oldLists[li].Count + count) * 8];
            for (int i = 0; i < oldLists[li].Count; i++) BinaryUtil.WriteU64(bytes, i * 8, oldLists[li][i]);
            for (int i = 0; i < count; i++) BinaryUtil.WriteU64(bytes, (oldLists[li].Count + i) * 8, RowAt(dataTable, rowIndex[li * count + i].Data));
            blob.WriteData(listAt[li], bytes);
            int row = blob.OwnerRow(lists[li], entity);
            var range = new byte[16];
            BinaryUtil.WriteU64(range, 0, listAt[li]);
            BinaryUtil.WriteU64(range, 8, listAt[li] + (ulong)bytes.Length);
            blob.WriteData(RowAt(blob.Require(lists[li]), row), range);
        }

        // 5. Class list, level, offered level.
        var classes = LevelUpRecords.ReadClasses(blob, entity);
        foreach (var group in picks.Select((p, i) => (p, i)).GroupBy(x => x.p.ClassId, StringComparer.OrdinalIgnoreCase))
        {
            var entry = classes.FirstOrDefault(c => c.ClassId.Equals(group.Key, StringComparison.OrdinalIgnoreCase));
            if (entry == null) continue;
            var level = new byte[4];
            BinaryUtil.WriteU32(level, 0, (uint)(entry.Level + group.Count()));
            blob.WriteData((ulong)entry.Offset + 32, level);
            var chosen = group.Select(x => x.p.SubclassId).LastOrDefault(s => !string.IsNullOrWhiteSpace(s));
            if (chosen != null) blob.WriteData((ulong)entry.Offset + 16, LarianGuid.Parse(chosen).Bytes);
        }
        if (newClassIds.Count > 0)
        {
            int classRow = blob.OwnerRow(LevelUpRecords.ClassesTable, entity);
            ulong begin = blob.ReadU64(LevelUpRecords.ClassesTable, classRow, 0), end = blob.ReadU64(LevelUpRecords.ClassesTable, classRow, 8);
            var bytes = new byte[(state.Classes.Count + newClassIds.Count) * LevelUpRecords.ClassEntryLength];
            blob.ReadData(begin, (int)(end - begin)).CopyTo(bytes);
            for (int n = 0; n < newClassIds.Count; n++)
            {
                int at = (state.Classes.Count + n) * LevelUpRecords.ClassEntryLength;
                LarianGuid.Parse(newClassIds[n]).Bytes.CopyTo(bytes, at);
                BinaryUtil.WriteU32(bytes, at + 32, (uint)picks.Count(p => p.ClassId.Equals(newClassIds[n], StringComparison.OrdinalIgnoreCase)));
                var newSub = picks.Where(p => p.ClassId.Equals(newClassIds[n], StringComparison.OrdinalIgnoreCase)).Select(p => p.SubclassId).LastOrDefault(x => !string.IsNullOrWhiteSpace(x));
                if (newSub != null) LarianGuid.Parse(newSub).Bytes.CopyTo(bytes, at + 16);
            }
            blob.WriteData(newClassArray, bytes);
            var range = new byte[16];
            BinaryUtil.WriteU64(range, 0, newClassArray);
            BinaryUtil.WriteU64(range, 8, newClassArray + (ulong)bytes.Length);
            blob.WriteData(RowAt(blob.Require(LevelUpRecords.ClassesTable), classRow), range);
        }
        int newLevel = state.Level + count;
        blob.WriteU32(LevelUpRecords.LevelTable, blob.OwnerRow(LevelUpRecords.LevelTable, entity), 0, (uint)newLevel);
        if (blob.TryOwnerRow(LevelUpRecords.AvailableLevelTable, entity, out int avail)
            && blob.ReadU32(LevelUpRecords.AvailableLevelTable, avail, 0) < newLevel)
            blob.WriteU32(LevelUpRecords.AvailableLevelTable, avail, 0, (uint)newLevel);

        // The game drops the "can level up" flag once no level is left to take. A table is never left empty.
        if (newLevel >= entitledLevel && blob.TryOwnerRow(LevelUpRecords.CanLevelUpTable, entity, out _)
            && blob.Require(LevelUpRecords.CanLevelUpTable).RowCount > 1)
            blob.DropOwnedRow(LevelUpRecords.CanLevelUpTable, entity);

        Check(blob, member, state, picks, steps);
    }

    private static readonly string[] SlotTables =
    {
        LevelUpChoiceRules.AddSlotTable, LevelUpChoiceRules.ReplaceSlotTable, LevelUpChoiceRules.AbilitySlotTable, LevelUpChoiceRules.SkillSlotTable
    };

    /// <summary>Every selector row's range that points into one of the slot tables, by row number.</summary>
    private static List<(string Table, int Row, int Offset, string SlotTable, int First, int Count)> CollectSlotRanges(NewAgeBlob blob)
    {
        var list = new List<(string, int, int, string, int, int)>();
        foreach (var slotName in SlotTables)
        {
            if (!blob.ByName.TryGetValue(slotName, out var slots) || slots.RowCount == 0) continue;
            ulong start = (ulong)(slots.Start - NewAgeBlob.HeaderLength), end = start + (ulong)(slots.RowCount * slots.RowLength);
            foreach (var t in blob.Tables.ToList())
            {
                if (t.Owners != null || t.RowLength < 40 || !t.Name.StartsWith("game.character_creation.", StringComparison.Ordinal) || !t.Name.EndsWith("Selector", StringComparison.Ordinal)) continue;
                for (int row = 0; row < t.RowCount; row++)
                {
                    for (int off = 24; off + 16 <= t.RowLength; off += 16)
                    {
                        ulong b = blob.ReadU64(t.Name, row, off), e = blob.ReadU64(t.Name, row, off + 8);
                        if (b < start || b >= end || e < b || e > end || (b - start) % (ulong)slots.RowLength != 0 || (e - b) % (ulong)slots.RowLength != 0) continue;
                        list.Add((t.Name, row, off, slotName, (int)((b - start) / (ulong)slots.RowLength), (int)((e - b) / (ulong)slots.RowLength)));
                    }
                }
            }
        }
        return list;
    }

    /// <summary>
    /// The "before" state to check against once a skill swap on the same character has rewritten skill or
    /// expertise picks on its earlier levels (v1.3 merge). Anything else on those levels must be unchanged.
    /// </summary>
    public static State WithSkillEdits(State before, State now, string displayName)
    {
        if (now.History.Count < before.History.Count)
            throw new SaveFormatException($"{displayName}'s earlier level-ups changed, so the save was not kept.");
        var history = new List<LevelUpRecords.LevelEntry>();
        for (int i = 0; i < before.History.Count; i++)
        {
            var a = before.History[i]; var b = now.History[i];
            bool same = a.ClassId == b.ClassId && a.SubclassId == b.SubclassId && a.FeatId == b.FeatId && a.Choices.Count == b.Choices.Count
                && a.Choices.Zip(b.Choices).All(z => z.First.Kind == z.Second.Kind
                    && (z.First.Kind is "Skill" or "Expertise" || z.First.Values.SequenceEqual(z.Second.Values)));
            if (!same)
                throw new SaveFormatException($"{displayName}'s earlier level-ups changed, so the save was not kept (level {i + 1}).");
            history.Add(b);
        }
        // A skill edit can change a level 1 pick: only skills ready both before and after it count.
        var ready = before.ExpertiseReady == null || now.ExpertiseReady == null ? null
            : new HashSet<string>(before.ExpertiseReady.Where(now.ExpertiseReady.Contains), StringComparer.Ordinal);
        return new State { History = history, Classes = before.Classes, Level = before.Level, HasCreationCopy = before.HasCreationCopy, Problem = before.Problem, Proficient = before.Proficient, Expert = before.Expert, ExpertiseReady = ready, Scores = before.Scores };
    }

    /// <summary>Reads the records back and refuses the save when they are not exactly what was asked for.</summary>
    public static void Check(NewAgeBlob blob, PartyMember member, State before, IReadOnlyList<LevelUpPick> picks, IReadOnlyList<LevelUpStep>? steps = null)
    {
        var after = ReadState(blob, member.EntityIndex);
        if (after.Problem.Length > 0)
            throw new SaveFormatException($"{member.DisplayName}'s level-ups were not stored correctly ({after.Problem}), so the save was not kept.");
        if (after.Level != before.Level + picks.Count || after.History.Count != after.Level)
            throw new SaveFormatException($"{member.DisplayName}'s new level was not stored, so the save was not kept.");
        // Both copies of every new level record must read the same, with every selector range whole. A broken range in
        // the character-creation copy (a new EquipmentSelector table whose range was not moved when the save was packed)
        // made the game hang at 75% while the progression copy read back fine.
        var canon = LevelUpCanonical.Lines(blob, member.EntityIndex);
        if (canon.Any(l => l.Contains("=bad", StringComparison.Ordinal)))
            throw new SaveFormatException($"{member.DisplayName}'s level-up records have a broken pick list, so the save was not kept.");
        if (after.HasCreationCopy)
        {
            static string Body(string l) => System.Text.RegularExpressions.Regex.Replace(l[(l.IndexOf(' ') + 1)..], @" tail=\S+", "");
            for (int lvl = before.History.Count + 1; lvl <= after.Level; lvl++)
            {
                string? p = canon.FirstOrDefault(l => l.StartsWith("prog L" + lvl + " ", StringComparison.Ordinal));
                string? c = canon.FirstOrDefault(l => l.StartsWith("cc L" + lvl + " ", StringComparison.Ordinal));
                if (p == null || c == null || Body(p) != Body(c))
                    throw new SaveFormatException($"{member.DisplayName}'s two copies of level {lvl} do not match, so the save was not kept.");
            }
        }
        for (int i = 0; i < before.History.Count; i++)
        {
            var a = before.History[i]; var b = after.History[i];
            if (a.ClassId != b.ClassId || a.SubclassId != b.SubclassId || a.FeatId != b.FeatId || a.Choices.Count != b.Choices.Count
                || !a.Choices.Zip(b.Choices).All(z => z.First.Kind == z.Second.Kind && z.First.Values.SequenceEqual(z.Second.Values)))
                throw new SaveFormatException($"{member.DisplayName}'s earlier level-ups changed, so the save was not kept (level {i + 1}).");
        }
        if (steps == null)
        {
            // Called again after packing: work the steps out from the state before the edit.
            var planned = new List<LevelUpPick>();
            var list = new List<LevelUpStep>();
            foreach (var p in picks) { list.Add(NextStep(before, planned, p.ClassId, null)); planned.Add(p); }
            steps = list;
        }
        for (int i = 0; i < picks.Count; i++)
        {
            var got = after.History[before.History.Count + i];
            var groups = steps[i].GroupsFor(picks[i].SubclassId, picks[i].FeatId);
            var expected = ExpectedChoices(groups, SplitChoices(groups, picks[i]), picks[i].Swaps);
            bool choicesOk = got.Choices.Count == expected.Count
                && got.Choices.Zip(expected).All(z => z.First.Kind == z.Second.Kind && z.First.Values.SequenceEqual(z.Second.Values));
            if (!got.ClassId.Equals(picks[i].ClassId, StringComparison.OrdinalIgnoreCase)
                || !got.SubclassId.Equals(picks[i].SubclassId ?? E, StringComparison.OrdinalIgnoreCase)
                || !got.FeatId.Equals(picks[i].FeatId ?? E, StringComparison.OrdinalIgnoreCase)
                || !choicesOk)
                throw new SaveFormatException($"{member.DisplayName}'s level {got.CharacterLevel} was not stored as chosen, so the save was not kept.");
        }
    }

    /// <summary>Updates the party summary the save list shows (level and subclass). Returns false when the character is not listed there.</summary>
    public static bool UpdateSaveInfo(LspkPackage package, PartyMember member, int oldLevel, int newLevel, IReadOnlyList<LevelUpPick> picks)
    {
        var file = package.Find("SaveInfo.json");
        if (file == null) return false;
        if (JsonNode.Parse(file.Uncompressed) is not JsonObject root) return false;
        if (root["Active Party"]?["Characters"] is not JsonArray chars) return false;
        JsonObject? match = null;
        var candidates = chars.OfType<JsonObject>().Where(c => (int?)c["Level"] == oldLevel).ToList();
        string want = Normalize(member.DisplayName);
        match = candidates.FirstOrDefault(c => Normalize((string?)c["Origin"] ?? "") == want);
        if (match == null)
        {
            var custom = candidates.Where(c => ((string?)c["Origin"] ?? "") is "Generic" or "Custom").ToList();
            if (custom.Count == 1 && member.Classes.Count > 0) match = custom[0];
        }
        if (match == null) return false;
        match["Level"] = newLevel;
        if (match["Classes"] is JsonArray classes)
        {
            foreach (var pick in picks)
            {
                string main = LevelUpRules.ClassName(pick.ClassId);
                if (!classes.OfType<JsonObject>().Any(x => string.Equals((string?)x["Main"], main, StringComparison.OrdinalIgnoreCase)))
                    classes.Add(new JsonObject { ["Main"] = main, ["Sub"] = "" });
            }
            foreach (var pick in picks.Where(p => !string.IsNullOrWhiteSpace(p.SubclassId)))
            {
                string main = LevelUpRules.ClassName(pick.ClassId);
                var c = classes.OfType<JsonObject>().FirstOrDefault(x => string.Equals((string?)x["Main"], main, StringComparison.OrdinalIgnoreCase));
                string? subName = LevelUpRules.SubclassInternalName(pick.SubclassId!);
                if (c != null && subName != null) c["Sub"] = subName;
            }
        }
        package.Replace("SaveInfo.json", Encoding.UTF8.GetBytes(root.ToJsonString(new JsonSerializerOptions { WriteIndented = true })));
        return true;
    }

    private static string Normalize(string name) => new string(name.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
}
