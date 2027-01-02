namespace Bg3Editor.Core;

/// <summary>Replace the skill in one recorded pick (see <see cref="SkillChoice.Key"/>).</summary>
public sealed record SkillChange(string Key, int NewSkill);

public sealed class SkillSheetRow
{
    public required int Skill { get; init; }
    public string Name => SkillNames.Name(Skill);
    public string Ability => SkillNames.Ability[Skill];
    public bool Proficient { get; set; }
    public bool Expertise { get; set; }
    /// <summary>Plain-English sources, such as "Sage background" or "Class pick, level 1".</summary>
    public List<string> Sources { get; } = new();
    /// <summary>True when some of this skill comes from something the game re-adds on every load (background, race, passive).</summary>
    public bool HasFixedSource { get; set; }

    public string Status => Expertise ? "Expertise" : Proficient ? "Proficient" : "";
}

public sealed class SkillSheet
{
    public bool CanEdit { get; init; }
    public string Note { get; init; } = "";
    public string BackgroundId { get; init; } = "";
    public string BackgroundName { get; init; } = "";
    public bool BackgroundKnown { get; init; }
    public string RaceId { get; init; } = "";
    public string RaceName { get; init; } = "";
    public List<SkillSheetRow> Rows { get; init; } = new();
    public List<SkillChoice> Choices { get; init; } = new();
    /// <summary>Skill -> where a fixed proficiency comes from.</summary>
    public Dictionary<int, string> FixedProficiency { get; init; } = new();
    public Dictionary<int, string> FixedExpertise { get; init; } = new();

    public SkillSheetRow Row(int skill) => Rows.First(r => r.Skill == skill);
}

public sealed class SkillCheck
{
    public List<string> Errors { get; } = new();
    public List<string> Warnings { get; } = new();
    public List<string> Summary { get; } = new();
    public bool Ok => Errors.Count == 0;
}

/// <summary>
/// Reads and edits skill proficiencies and Expertise the way the game records them.
/// Self-contained so other features (for example a background change) can reuse it.
/// The save keeps only the player's own picks; background, race and some passives are
/// re-applied by the game on every load, so those are shown but never written.
/// </summary>
public static class SkillProficiencyService
{
    public const string BackgroundTable = "game.character_creation.v0.BackgroundComponent";
    public const string RaceTable = "game.race.v0.RaceComponent";

    public static string ChoiceLabel(SkillChoice choice)
    {
        string who = choice.SourceType switch
        {
            1 or 2 => "Race",
            3 => "Class",
            4 => "Subclass",
            5 => "Feat",
            6 => "Passive",
            _ => "Level-up"
        };
        return choice.Kind == SkillChoiceKind.Expertise
            ? $"{who} Expertise pick, level {choice.CharacterLevel}"
            : $"{who} pick, level {choice.CharacterLevel}";
    }

    public static SkillSheet Read(NewAgeBlob blob, int entity, IReadOnlyList<string>? scriptPassives = null)
    {
        var read = SkillProficiencyStore.Read(blob, entity);
        string backgroundId = ReadGuid(blob, BackgroundTable, entity);
        string raceId = ReadGuid(blob, RaceTable, entity);
        var background = backgroundId.Length > 0 ? SkillSources.Background(backgroundId) : null;
        var race = raceId.Length > 0 ? SkillSources.Race(raceId) : null;
        scriptPassives ??= ScriptPassiveStore.Read(blob, entity);

        var fixedProf = new Dictionary<int, string>();
        var fixedExp = new Dictionary<int, string>();
        void AddFixed(Dictionary<int, string> map, IEnumerable<string> names, string label)
        {
            foreach (int skill in SkillSources.Skills(names))
                map[skill] = map.TryGetValue(skill, out var old) ? old + "; " + label : label;
        }
        if (background != null)
            AddFixed(fixedProf, background.Proficiency, background.Name + " background");
        if (race != null)
        {
            string raceLabel = RaceDisplay(race.Name) + " race";
            AddFixed(fixedProf, race.Proficiency, raceLabel);
            AddFixed(fixedExp, race.Expertise, raceLabel);
        }
        foreach (var passive in scriptPassives)
        {
            var entry = SkillSources.Passive(passive);
            if (entry == null) continue;
            string label = PassiveNames.Display(passive) + " (bonus passive)";
            AddFixed(fixedProf, entry.Proficiency, label);
            AddFixed(fixedExp, entry.Expertise, label);
        }

        var choices = read.Readable ? read.Choices : new List<SkillChoice>();
        var rows = SkillNames.SheetOrder.Select(skill => new SkillSheetRow { Skill = skill }).ToList();
        Fill(rows, fixedProf, fixedExp, choices);

        string note = read.Readable ? "" : read.Note;
        if (read.Readable && choices.Count == 0)
            note = "This character has no skill picks recorded in the save, so there is nothing to change. Skills from class, race and background are added by the game when the save loads.";
        return new SkillSheet
        {
            CanEdit = read.Readable && choices.Count > 0,
            Note = note,
            BackgroundId = backgroundId,
            BackgroundName = background?.Name ?? (backgroundId.Length > 0 ? "Unknown background" : ""),
            BackgroundKnown = background != null,
            RaceId = raceId,
            RaceName = race != null ? RaceDisplay(race.Name) : "",
            Rows = rows,
            Choices = choices,
            FixedProficiency = fixedProf,
            FixedExpertise = fixedExp
        };
    }

    /// <summary>The sheet as it would look after the changes (no save is touched).</summary>
    public static SkillSheet Preview(SkillSheet sheet, IReadOnlyList<SkillChange> changes)
    {
        var final = FinalChoices(sheet, changes);
        var rows = SkillNames.SheetOrder.Select(skill => new SkillSheetRow { Skill = skill }).ToList();
        Fill(rows, sheet.FixedProficiency, sheet.FixedExpertise, final);
        return new SkillSheet
        {
            CanEdit = sheet.CanEdit,
            Note = sheet.Note,
            BackgroundId = sheet.BackgroundId,
            BackgroundName = sheet.BackgroundName,
            BackgroundKnown = sheet.BackgroundKnown,
            RaceId = sheet.RaceId,
            RaceName = sheet.RaceName,
            Rows = rows,
            Choices = final,
            FixedProficiency = sheet.FixedProficiency,
            FixedExpertise = sheet.FixedExpertise
        };
    }

    /// <summary>Skills that one pick could be changed to, given the other picks (current or pending).</summary>
    public static List<int> Options(SkillSheet sheet, string key, IReadOnlyList<SkillChange>? pending = null)
    {
        var options = new List<int>();
        var choice = sheet.Choices.FirstOrDefault(c => c.Key == key);
        if (choice == null) return options;
        var others = (pending ?? Array.Empty<SkillChange>()).Where(c => c.Key != key).ToList();
        foreach (int skill in SkillNames.SheetOrder)
        {
            var trial = others.Append(new SkillChange(key, skill)).ToList();
            if (skill == choice.Skill || Check(sheet, trial, onlyKey: key).Ok)
                options.Add(skill);
        }
        return options;
    }

    public static SkillCheck Check(SkillSheet sheet, IReadOnlyList<SkillChange> changes) => Check(sheet, changes, null);

    /// <summary>
    /// v1.3 merge: the sheet as the game will rebuild it on load after a queued background change and
    /// queued bonus-passive adds or removals (for example racial traits) in the same save. The save keeps
    /// only the player's picks; background and passive skills come back from these on every load, so skill
    /// picks are checked against what the character will have after the save, not before it.
    /// </summary>
    public static SkillSheet WithQueued(SkillSheet sheet, string? newBackgroundId, IReadOnlyList<string>? addedPassives = null, IReadOnlyList<string>? removedPassives = null)
    {
        bool backgroundChange = !string.IsNullOrWhiteSpace(newBackgroundId) && !newBackgroundId.Equals(sheet.BackgroundId, StringComparison.OrdinalIgnoreCase);
        var adds = (addedPassives ?? Array.Empty<string>()).Where(p => SkillSources.Passive(p) != null).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var removes = (removedPassives ?? Array.Empty<string>()).Where(p => SkillSources.Passive(p) != null).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (!backgroundChange && adds.Count == 0 && removes.Count == 0) return sheet;

        var prof = new Dictionary<int, string>(sheet.FixedProficiency);
        var exp = new Dictionary<int, string>(sheet.FixedExpertise);
        void Drop(Dictionary<int, string> map, string label)
        {
            foreach (var key in map.Keys.ToList())
            {
                var parts = map[key].Split("; ").Where(p => p != label).ToList();
                if (parts.Count == 0) map.Remove(key); else map[key] = string.Join("; ", parts);
            }
        }
        void Add(Dictionary<int, string> map, IEnumerable<string> names, string label)
        {
            foreach (int skill in SkillSources.Skills(names))
                map[skill] = map.TryGetValue(skill, out var old) ? old + "; " + label : label;
        }

        string backgroundId = sheet.BackgroundId, backgroundName = sheet.BackgroundName;
        bool backgroundKnown = sheet.BackgroundKnown;
        if (backgroundChange)
        {
            var oldBackground = sheet.BackgroundId.Length > 0 ? SkillSources.Background(sheet.BackgroundId) : null;
            if (oldBackground != null) Drop(prof, oldBackground.Name + " background");
            var newBackground = SkillSources.Background(newBackgroundId!);
            if (newBackground != null) Add(prof, newBackground.Proficiency, newBackground.Name + " background (new)");
            backgroundId = newBackgroundId!;
            backgroundName = newBackground?.Name ?? "Unknown background";
            backgroundKnown = newBackground != null;
        }
        foreach (var passive in removes)
        {
            string label = PassiveNames.Display(passive) + " (bonus passive)";
            Drop(prof, label);
            Drop(exp, label);
        }
        foreach (var passive in adds)
        {
            var entry = SkillSources.Passive(passive)!;
            string label = PassiveNames.Display(passive) + " (bonus passive, being added)";
            Add(prof, entry.Proficiency, label);
            Add(exp, entry.Expertise, label);
        }
        var rows = SkillNames.SheetOrder.Select(skill => new SkillSheetRow { Skill = skill }).ToList();
        Fill(rows, prof, exp, sheet.Choices);
        return new SkillSheet
        {
            CanEdit = sheet.CanEdit,
            Note = sheet.Note,
            BackgroundId = backgroundId,
            BackgroundName = backgroundName,
            BackgroundKnown = backgroundKnown,
            RaceId = sheet.RaceId,
            RaceName = sheet.RaceName,
            Rows = rows,
            Choices = sheet.Choices,
            FixedProficiency = prof,
            FixedExpertise = exp
        };
    }

    /// <summary>
    /// v1.3 merge: plain-English notes about this character's own skill picks after a queued background
    /// change (a class pick that the new background also gives is wasted; Expertise on a skill that is no
    /// longer a proficiency stops applying). Empty when nothing is affected.
    /// </summary>
    public static List<string> QueuedChangeNotes(string characterName, SkillSheet before, SkillSheet after, IReadOnlyList<SkillChange>? changes = null)
    {
        var notes = new List<string>();
        if (ReferenceEquals(before, after) || !before.CanEdit) return notes;
        var final = FinalChoices(before, changes ?? Array.Empty<SkillChange>());
        var proficient = new HashSet<int>(after.FixedProficiency.Keys);
        foreach (var c in final.Where(c => c.Kind == SkillChoiceKind.Proficiency)) proficient.Add(c.Skill);
        foreach (var c in final)
        {
            if (c.Kind == SkillChoiceKind.Proficiency && after.FixedProficiency.TryGetValue(c.Skill, out var from) && !before.FixedProficiency.ContainsKey(c.Skill))
                notes.Add($"{characterName}: {ChoiceLabel(c)} is {SkillNames.Name(c.Skill)}, which will also come from {from}, so that pick will be wasted. Change it on the Skills tab (or with --set-skill) in the same save.");
            bool wasProficient = before.FixedProficiency.ContainsKey(c.Skill) || final.Any(p => p.Kind == SkillChoiceKind.Proficiency && p.Skill == c.Skill);
            if (c.Kind == SkillChoiceKind.Expertise && wasProficient && !proficient.Contains(c.Skill))
                notes.Add($"{characterName}: {ChoiceLabel(c)} is on {SkillNames.Name(c.Skill)}, which will no longer be a proficiency, so that Expertise will not apply.");
        }
        return notes;
    }

    private static SkillCheck Check(SkillSheet sheet, IReadOnlyList<SkillChange> changes, string? onlyKey)
    {
        var check = new SkillCheck();
        if (changes.Count == 0) return check;
        if (!sheet.CanEdit)
        {
            check.Errors.Add(string.IsNullOrWhiteSpace(sheet.Note) ? "This character's skill picks cannot be changed." : sheet.Note);
            return check;
        }
        if (changes.GroupBy(c => c.Key).Any(g => g.Count() > 1))
        {
            check.Errors.Add("The same skill pick was changed twice.");
            return check;
        }

        var final = FinalChoices(sheet, changes);
        var proficient = new HashSet<int>(sheet.FixedProficiency.Keys);
        foreach (var c in final.Where(c => c.Kind == SkillChoiceKind.Proficiency)) proficient.Add(c.Skill);

        foreach (var change in changes)
        {
            if (onlyKey != null && change.Key != onlyKey) continue;
            var old = sheet.Choices.FirstOrDefault(c => c.Key == change.Key);
            if (old == null)
            {
                check.Errors.Add("A skill pick is no longer in this save.");
                continue;
            }
            if (!SkillNames.IsValid(change.NewSkill))
            {
                check.Errors.Add("That is not a Baldur's Gate 3 skill.");
                continue;
            }
            if (old.Skill == change.NewSkill) continue;
            string label = ChoiceLabel(old);
            string name = SkillNames.Name(change.NewSkill);
            var allowed = SkillSources.ListSkills(old.ListId);
            if (allowed == null)
            {
                check.Errors.Add($"{label} uses a skill list this editor does not know (it may come from a mod), so it is left as {SkillNames.Name(old.Skill)}.");
                continue;
            }
            if (!allowed.Contains(change.NewSkill))
            {
                string list = SkillSources.ListName(old.ListId);
                check.Errors.Add($"{name} is not on the list the game offers for the {label.ToLowerInvariant()}{(list.Length > 0 ? " (" + list + ")" : "")}.");
                continue;
            }
            if (old.Kind == SkillChoiceKind.Proficiency)
            {
                if (sheet.FixedProficiency.TryGetValue(change.NewSkill, out var from))
                    check.Errors.Add($"{name} already comes from {from}. The game would not offer it as a pick, and the pick would be wasted.");
                else if (final.Any(c => c.Key != old.Key && c.Kind == SkillChoiceKind.Proficiency && c.Skill == change.NewSkill))
                    check.Errors.Add($"{name} is already one of this character's skill picks.");
            }
            else
            {
                if (!proficient.Contains(change.NewSkill))
                    check.Errors.Add($"Expertise can only go on a skill the character is proficient in, and they are not proficient in {name}.");
                else if (sheet.FixedExpertise.TryGetValue(change.NewSkill, out var from))
                    check.Errors.Add($"{name} already has Expertise from {from}.");
                else if (final.Any(c => c.Key != old.Key && c.Kind == SkillChoiceKind.Expertise && c.Skill == change.NewSkill))
                    check.Errors.Add($"{name} already has Expertise from another pick.");
            }
        }

        if (onlyKey == null)
        {
            // Expertise that would be left on a skill the character is no longer proficient in.
            var changedKeys = new HashSet<string>(changes.Select(c => c.Key), StringComparer.Ordinal);
            foreach (var e in final.Where(c => c.Kind == SkillChoiceKind.Expertise && !changedKeys.Contains(c.Key)))
            {
                if (!proficient.Contains(e.Skill))
                    check.Errors.Add($"{ChoiceLabel(e)} is on {SkillNames.Name(e.Skill)}, which would no longer be a proficiency. Change that Expertise pick too, or keep {SkillNames.Name(e.Skill)}.");
            }
        }
        if (check.Errors.Count > 0) return check;

        foreach (var change in changes)
        {
            var old = sheet.Choices.First(c => c.Key == change.Key);
            if (old.Skill == change.NewSkill) continue;
            check.Summary.Add($"{ChoiceLabel(old)}: {SkillNames.Name(old.Skill)} becomes {SkillNames.Name(change.NewSkill)}.");
        }
        if (!sheet.BackgroundKnown && sheet.BackgroundId.Length > 0)
            check.Warnings.Add("This character's background is not a base-game background, so the editor cannot tell which skills it already gives.");
        check.Warnings.Add("The game rebuilds skills from these picks every time the save loads. Respeccing with Withers replaces all picks with new ones.");
        return check;
    }

    /// <summary>Writes the changes into both copies of the level-up records. Refuses anything the check refuses.</summary>
    public static void Apply(NewAgeBlob blob, int entity, IReadOnlyList<SkillChange> changes, string characterName, IReadOnlyList<string>? scriptPassives = null)
    {
        if (changes.Count == 0) return;
        var sheet = Read(blob, entity, scriptPassives);
        var check = Check(sheet, changes);
        if (!check.Ok)
            throw new SaveFormatException($"{characterName}: {check.Errors[0]}");
        foreach (var change in changes)
            SkillProficiencyStore.Change(blob, entity, change.Key, change.NewSkill);

        var after = SkillProficiencyStore.Read(blob, entity);
        if (!after.Readable)
            throw new SaveFormatException($"{characterName}'s skill picks could not be read back, so the save was not kept.");
        var wanted = FinalChoices(sheet, changes).ToDictionary(c => c.Key, c => c.Skill);
        if (after.Choices.Count != wanted.Count || after.Choices.Any(c => !wanted.TryGetValue(c.Key, out int skill) || skill != c.Skill))
            throw new SaveFormatException($"{characterName}'s skill picks did not read back as expected, so the save was not kept.");
    }

    internal static List<SkillChoice> FinalChoices(SkillSheet sheet, IReadOnlyList<SkillChange> changes)
    {
        var byKey = changes.GroupBy(c => c.Key).ToDictionary(g => g.Key, g => g.Last().NewSkill);
        return sheet.Choices.Select(c => byKey.TryGetValue(c.Key, out int skill) && skill != c.Skill
            ? new SkillChoice
            {
                Kind = c.Kind,
                Skill = skill,
                CharacterLevel = c.CharacterLevel,
                LevelClassId = c.LevelClassId,
                SourceType = c.SourceType,
                SourceClassId = c.SourceClassId,
                SourceLevel = c.SourceLevel,
                ListId = c.ListId,
                Position = c.Position,
                ChoiceSize = c.ChoiceSize,
                Key = c.Key,
                ProgressionSlotRow = c.ProgressionSlotRow,
                CreationSlotRow = c.CreationSlotRow
            }
            : c).ToList();
    }

    private static void Fill(List<SkillSheetRow> rows, Dictionary<int, string> fixedProf, Dictionary<int, string> fixedExp, List<SkillChoice> choices)
    {
        foreach (var row in rows)
        {
            if (fixedProf.TryGetValue(row.Skill, out var p))
            {
                row.Proficient = true;
                row.HasFixedSource = true;
                row.Sources.Add(p);
            }
            if (fixedExp.TryGetValue(row.Skill, out var e))
            {
                row.Expertise = true;
                row.HasFixedSource = true;
                row.Sources.Add("Expertise: " + e);
            }
        }
        foreach (var c in choices)
        {
            var row = rows.First(r => r.Skill == c.Skill);
            if (c.Kind == SkillChoiceKind.Proficiency) row.Proficient = true;
            else row.Expertise = true;
            row.Sources.Add(ChoiceLabel(c));
        }
        foreach (var row in rows.Where(r => r.Expertise && !r.Proficient))
            row.Sources.Add("Expertise without a known proficiency source");
    }

    private static string ReadGuid(NewAgeBlob blob, string table, int entity)
    {
        if (!blob.ByName.TryGetValue(table, out var t) || t.RowLength < 16 || !blob.TryOwnerRow(table, entity, out int row))
            return "";
        return new LarianGuid(blob.Row(table, row).Slice(0, 16).ToArray()).ToText();
    }

    private static string RaceDisplay(string internalName) => internalName switch
    {
        "Elf_HighElf" => "High Elf",
        "Elf_WoodElf" => "Wood Elf",
        "Drow_LolthSworn" => "Lolth-Sworn Drow",
        "Drow_Seldarine" => "Seldarine Drow",
        "HalfElf_Wood" => "Wood Half-Elf",
        "Gnome_Rock" => "Rock Gnome",
        "HalfOrc" => "Half-Orc",
        "UndeadHighElfHidden" or "UndeadHighElfRevealed" => "High Elf",
        _ => internalName.Replace('_', ' ')
    };
}
