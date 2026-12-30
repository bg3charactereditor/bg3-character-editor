using Bg3Editor.Core;

namespace Bg3Editor.App;

/// <summary>Command line for build gear sets: gear-builds, gear-set, gear-apply.</summary>
internal static class GearSetsCommandLine
{
    private static string? Opt(Dictionary<string, List<string>> o, string name) => o.TryGetValue(name, out var v) ? v[0] : null;

    private static List<string> All(Dictionary<string, List<string>> o, string name) => o.TryGetValue(name, out var v) ? v : new List<string>();

    public static int ListBuilds(Dictionary<string, List<string>> options)
    {
        ReportDataProblems();
        string search = Opt(options, "search") ?? "";
        Console.WriteLine("Build gear sets (data " + GearSetCatalog.Document.DataVersion + "). Stages: early = Early (Act 1), mid = Mid (Act 2), late = Late (Act 3).");
        foreach (var group in new[] { "single-class", "other", "multiclass" })
        {
            var builds = GearSetCatalog.Document.Builds.Where(b => group == "single-class" ? b.Kind == "single-class" : group == "multiclass" ? b.Kind == "multiclass" : b.Kind != "single-class" && b.Kind != "multiclass");
            bool header = false;
            foreach (var b in builds)
            {
                if (search.Length > 0 && !b.DisplayName.Contains(search, StringComparison.OrdinalIgnoreCase) && !b.Id.Contains(search, StringComparison.OrdinalIgnoreCase)) continue;
                if (!header) { Console.WriteLine(group == "multiclass" ? "Multiclass builds:" : "Single-class builds:"); header = true; }
                Console.WriteLine("  " + b.Id + "  " + b.DisplayName);
            }
        }
        Console.WriteLine("Companions:");
        foreach (var c in GearSetCatalog.Document.Companions)
            Console.WriteLine("  " + c.Companion + ": " + c.BuildId + (c.Alternatives.Count > 0 ? " (also " + string.Join(", ", c.Alternatives) + ")" : ""));
        return 0;
    }

    private static void ReportDataProblems()
    {
        foreach (var e in GearSetCatalog.LoadErrors) Console.Error.WriteLine("Gear data problem: " + e);
    }

    private static (GearBuild Build, GearStageSet Set) Resolve(Dictionary<string, List<string>> options)
    {
        string buildId = Opt(options, "build") ?? throw new SaveFormatException("Missing --build.");
        string stage = (Opt(options, "stage") ?? throw new SaveFormatException("Missing --stage (early, mid or late).")).ToLowerInvariant();
        var build = GearSetCatalog.FindBuild(buildId) ?? throw new SaveFormatException("Unknown build: " + buildId + ". Use gear-builds to list them.");
        var set = build.Set(stage) ?? throw new SaveFormatException("Stage must be early, mid or late.");
        return (build, set);
    }

    /// <summary>Applies --slot-choice slot=item (item by game name, library name or template).</summary>
    private static void ApplyChoices(GearPreview preview, Dictionary<string, List<string>> options, GearCharacterContext? character)
    {
        foreach (var choice in All(options, "slot-choice"))
        {
            int eq = choice.IndexOf('=');
            if (eq <= 0) throw new SaveFormatException("--slot-choice must look like slot=item, for example meleeMain=Bloodthirst.");
            string slot = choice[..eq].Trim();
            string item = choice[(eq + 1)..].Trim();
            var row = preview.Rows.FirstOrDefault(r => !r.Empty && r.Slot.Equals(slot, StringComparison.OrdinalIgnoreCase))
                ?? throw new SaveFormatException("This set has no slot " + slot + ".");
            var match = row.Choices.FirstOrDefault(c => c.Item.GameName.Equals(item, StringComparison.OrdinalIgnoreCase)
                || c.Item.LibraryName.Equals(item, StringComparison.OrdinalIgnoreCase)
                || c.Item.Template.Equals(item, StringComparison.OrdinalIgnoreCase))
                ?? throw new SaveFormatException(item + " is not an option for " + slot + ". Options: " + string.Join(", ", row.Choices.Select(c => c.Item.GameName)));
            GearPreviewBuilder.Choose(preview, row, match.Item, character);
        }
    }

    private static void PrintPreview(GearPreview preview)
    {
        Console.WriteLine(preview.Build.DisplayName + "  ·  " + preview.Set.StageLabel + "  ·  suggested level " + preview.Set.SuggestedLevel);
        foreach (var row in preview.Rows)
        {
            if (row.Empty) { Console.WriteLine("  " + row.SlotLabel + ": left empty"); continue; }
            var item = row.Selected!;
            Console.WriteLine("  [" + (row.Checked ? "x" : " ") + "] " + row.Slot + " | " + row.SlotLabel + ": " + item.GameName
                + (item.LibraryName != item.GameName ? " (library: " + item.LibraryName + ")" : "") + "  " + item.Template
                + (row.Choices.Count > 1 ? "  options: " + string.Join(" / ", row.Choices.Select(c => c.Label.Trim())) : ""));
            foreach (var n in row.Notes) Console.WriteLine("        " + n);
        }
        foreach (var m in preview.Messages) Console.WriteLine("  " + m);
        Console.WriteLine("Items go into the inventory only unless --equip is given.");
        Console.WriteLine("Build guidance:");
        foreach (var line in GearOptionsPlanner.Guidance(preview.Build, preview.Set).Split(Environment.NewLine))
            Console.WriteLine("  " + line);
    }

    public static int ShowSet(Dictionary<string, List<string>> options)
    {
        ReportDataProblems();
        var (build, set) = Resolve(options);
        var preview = GearPreviewBuilder.Build(build, set, null);
        ApplyChoices(preview, options, null);
        PrintPreview(preview);
        return 0;
    }

    private static PartyMember FindCharacter(LoadedSave loaded, string name)
    {
        var matches = loaded.Characters.Where(c => c.DisplayName.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count == 0)
            matches = loaded.Characters.Where(c => c.FallbackName.Length > 0 && c.FallbackName.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count != 1) throw new SaveFormatException("Choose one character with --character. Characters: " + string.Join(", ", loaded.Characters.Select(c => c.DisplayName)));
        return matches[0];
    }

    public static int ApplySet(Dictionary<string, List<string>> options)
    {
        ReportDataProblems();
        string save = Opt(options, "save") ?? throw new SaveFormatException("Missing --save.");
        string characterName = Opt(options, "character") ?? throw new SaveFormatException("Missing --character.");
        var (build, set) = Resolve(options);
        var service = new SaveService();
        var loaded = service.Load(save);
        var member = FindCharacter(loaded, characterName);
        var (templates, stats) = GearInventoryReader.Carried(loaded, member);
        var ctx = new GearCharacterContext
        {
            Name = member.DisplayName,
            ClassName = member.ClassName ?? "",
            Level = member.Level,
            EntitledLevel = member.EntitledLevel,
            BaseAbilities = member.BaseAbilities.ToArray(),
            AbilityBonuses = member.AbilityBonuses.ToArray(),
            OwnedTemplates = templates,
            OwnedStats = stats
        };
        var preview = GearPreviewBuilder.Build(build, set, ctx);
        ApplyChoices(preview, options, ctx);
        if (options.ContainsKey("include-consumables"))
            foreach (var row in preview.Rows.Where(r => r.Consumable && r.Available)) row.Checked = true;
        if (options.ContainsKey("include-owned"))
            foreach (var row in preview.Rows.Where(r => !r.Empty && !r.Consumable && r.Available)) row.Checked = true;
        // Re-apply the two-handed rule after forcing ticks.
        var main = preview.Rows.FirstOrDefault(r => r.Slot == "meleeMain");
        var off = preview.Rows.FirstOrDefault(r => r.Slot == "meleeOff");
        if (main?.Selected?.IsTwoHanded == true && main.Checked && off != null) off.Checked = false;
        GearPreviewBuilder.Refresh(preview, ctx, resetTicks: false);
        PrintPreview(preview);

        bool setScores = options.ContainsKey("set-scores");
        bool confirm = options.ContainsKey("confirm-lower-scores");
        var plan = GearOptionsPlanner.Plan(build, set, ctx, setScores, options.ContainsKey("raise-level"), confirm, preview);
        if (plan.NeedsLoweringConfirmation && !confirm)
        {
            foreach (var w in plan.Warnings) Console.Error.WriteLine("Warning: " + w);
            throw new SaveFormatException("Nothing was saved. Some ability scores would go down. Add --confirm-lower-scores to allow that.");
        }
        foreach (var w in plan.Warnings) Console.WriteLine("Warning: " + w);
        foreach (var n in plan.Notes) Console.WriteLine(n);

        bool equip = options.ContainsKey("equip");
        var additions = GearEquipSetup.CheckedAdditions(preview, equip);
        var edit = new CharacterEdit { EntityId = member.EntityId, AddedItems = additions };
        if (equip)
        {
            edit.EquipKeepTemplates = GearEquipSetup.KeepTemplates(preview);
            var equipPlan = GearEquipSetup.Plan(GearEquipSetup.Character(loaded, member), additions, edit.EquipKeepTemplates);
            Console.WriteLine("Equip it for me (only this set is worn):");
            foreach (var line in equipPlan.PreviewLines()) Console.WriteLine("  " + line);
            if (equipPlan.ProficiencyWarnings.Count > 0 && !options.ContainsKey("confirm-proficiency"))
            {
                foreach (var w in equipPlan.ProficiencyWarnings) Console.Error.WriteLine("Warning: " + w);
                throw new SaveFormatException("Nothing was saved. Add --confirm-proficiency to save anyway.");
            }
        }
        if (GearOptionsPlanner.ScoresAllowed(plan, confirm)) edit.BaseAbilities = GearOptionsPlanner.BaseScores(plan);
        if (plan.NewLevel is int level) edit.Level = level;
        if (additions.Count == 0 && edit.BaseAbilities == null && edit.Level == null)
            throw new SaveFormatException("Nothing to change: no items are checked.");
        var request = new SaveEditRequest { NewSaveName = Opt(options, "name") };
        request.Characters.Add(edit);
        var result = service.Export(loaded.SourcePath, request, Opt(options, "backup-folder"), Opt(options, "story-folder"));
        string written = Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv");
        Console.WriteLine("Wrote a new save. The original was not changed.");
        Console.WriteLine("Backup: " + result.BackupFolder);
        Console.WriteLine("New save: " + written);
        Console.WriteLine($"Items added: {result.ItemsAdded} of {result.ItemsRequested}.");
        if (equip)
        {
            Console.WriteLine($"Items equipped: {result.ItemsEquipped}. The new save was read back and every placement checked.");
            foreach (var line in result.EquipReport) Console.WriteLine("  " + line);
        }
        if (result.SkippedItems.Count > 0)
        {
            Console.WriteLine(RefusedItems.Summary(result));
            foreach (var line in RefusedItems.Lines(result)) Console.WriteLine("  Skipped: " + line);
        }
        var again = service.Load(written).Characters.Single(c => c.EntityId == member.EntityId);
        Console.WriteLine($"Level now: {again.Level}. Level the game should offer: {again.EntitledLevel}.");
        var b = again.BaseAbilities;
        Console.WriteLine($"Base ability scores now: Strength {b.Strength}, Dexterity {b.Dexterity}, Constitution {b.Constitution}, Intelligence {b.Intelligence}, Wisdom {b.Wisdom}, Charisma {b.Charisma}");
        return result.SkippedItems.Count > 0 ? 3 : 0;
    }
}
