namespace Bg3Editor.Core;

public sealed class GearScoreChange
{
    public required string Ability { get; init; }
    public int CurrentBase { get; init; }
    public int NewBase { get; init; }
    public int Bonus { get; init; }
    public int CurrentShown => CurrentBase + Bonus;
    public int NewShown => NewBase + Bonus;
    public bool Lowers => NewBase < CurrentBase;
}

public sealed class GearOptionsPlan
{
    public bool ScoresRequested { get; set; }
    public bool LevelRequested { get; set; }
    public List<GearScoreChange> ScoreChanges { get; } = new();
    public bool AnyScoreLowers => ScoreChanges.Any(c => c.Lowers);
    public bool NeedsLoweringConfirmation => ScoresRequested && AnyScoreLowers;
    public int? NewLevel { get; set; }
    public List<string> Notes { get; } = new();
    public List<string> Warnings { get; } = new();
    public string LevelOptionText { get; set; } = "";
    public bool LevelOptionEnabled { get; set; } = true;
}

/// <summary>
/// Works out the optional ability score and level changes. Scores use the existing base ability edit
/// (point-buy part only, bonuses stay). Level uses the existing level edit and is never lowered.
/// </summary>
public static class GearOptionsPlanner
{
    public static GearOptionsPlan Plan(GearBuild build, GearStageSet set, GearCharacterContext character,
        bool setScores, bool raiseLevel, bool confirmLowering, GearPreview? preview = null)
    {
        var plan = new GearOptionsPlan { ScoresRequested = setScores, LevelRequested = raiseLevel };
        int n = set.SuggestedLevel;
        int shown = character.ShownLevel;
        plan.LevelOptionText = "Also raise to level " + n;
        if (shown >= n)
        {
            plan.LevelOptionEnabled = false;
            plan.LevelOptionText += " (already level " + shown + ")";
        }

        if (setScores)
        {
            for (int i = 0; i < 6; i++)
            {
                string ability = GearSetCatalog.AbilityOrder[i];
                if (!build.StartingAbilityScores.TryGetValue(ability, out var rec)) continue;
                int bonus = character.AbilityBonuses.Length > i ? character.AbilityBonuses[i] : 0;
                int current = character.BaseAbilities.Length > i ? character.BaseAbilities[i] : 0;
                plan.ScoreChanges.Add(new GearScoreChange { Ability = ability, CurrentBase = current, NewBase = rec.PointBuy, Bonus = bonus });
            }
            var unusual = GearSetCatalog.AbilityOrder.Where((a, i) =>
            {
                var rec = build.StartingAbilityScores.GetValueOrDefault(a);
                return rec != null && character.AbilityBonuses.Length > i && character.AbilityBonuses[i] != rec.BackgroundBonus;
            }).ToList();
            if (unusual.Count > 0)
                plan.Notes.Add("This character's bonuses are not the usual +2/+1 for " + string.Join(", ", unusual)
                    + ", so the scores shown on the character sheet will be: " + string.Join(", ", plan.ScoreChanges.Select(c => c.Ability + " " + c.NewShown)) + ".");
            if (plan.AnyScoreLowers)
            {
                plan.Warnings.Add("Some ability scores would go down: " + string.Join(", ", plan.ScoreChanges.Where(c => c.Lowers)
                    .Select(c => c.Ability + " " + c.CurrentShown + " to " + c.NewShown)) + ".");
                if (shown > 1)
                    plan.Warnings.Add("The recommended scores are starting scores and do not include later Ability Improvement feats, so applying them can undo those increases.");
                if (!confirmLowering)
                    plan.Warnings.Add("Tick the confirmation to allow lowering these scores.");
            }
            if (plan.ScoreChanges.All(c => c.NewBase == c.CurrentBase))
                plan.Notes.Add("The base ability scores already match the recommendation.");

            // Reminder about gear that sets a score.
            var setters = new List<GearItem>();
            if (preview != null)
                setters.AddRange(preview.Rows.Where(r => !r.Empty && r.Checked && r.Selected?.AbilityEffect?.Kind == "set").Select(r => r.Selected!));
            foreach (var name in new[] { "Gloves of Dexterity", "Warped Headband of Intellect", "Club of Hill Giant Strength", "Gauntlets of Hill Giant Strength", "Gauntlets of Frost Giant Strength", "Amulet of Greater Health" })
                if (character.OwnedNames.Any(o => o.Equals(name, StringComparison.OrdinalIgnoreCase)) && !setters.Any(s => s.GameName == name || s.LibraryName == name))
                    plan.Notes.Add("This character already has " + name + ", which sets an ability score while equipped. The recommended score for that ability only matters when it is not equipped.");
            foreach (var s in setters)
                plan.Notes.Add(s.GameName + " sets " + s.AbilityEffect!.Ability + " to " + s.AbilityEffect.Value + " while equipped, so the recommended " + s.AbilityEffect.Ability + " only matters when it is not equipped.");
        }

        if (raiseLevel)
        {
            if (character.PendingLevel is int pending && pending != shown)
            {
                plan.Notes.Add("The level box already has a pending change to level " + pending + ". It was left as it is.");
            }
            else if (shown >= n)
            {
                plan.Notes.Add("Already level " + shown + ", so the level is not changed.");
            }
            else
            {
                plan.NewLevel = n;
                plan.Notes.Add("Level " + n + " will be offered by the game when the save loads. Class features, feats and spells are chosen on the level-up screen.");
            }
        }
        return plan;
    }

    /// <summary>True when the scores may be written: requested, and confirmed if any score goes down.</summary>
    public static bool ScoresAllowed(GearOptionsPlan plan, bool confirmLowering) =>
        plan.ScoresRequested && (!plan.AnyScoreLowers || confirmLowering);

    public static AbilityScores BaseScores(GearOptionsPlan plan) => new()
    {
        Strength = plan.ScoreChanges[0].NewBase,
        Dexterity = plan.ScoreChanges[1].NewBase,
        Constitution = plan.ScoreChanges[2].NewBase,
        Intelligence = plan.ScoreChanges[3].NewBase,
        Wisdom = plan.ScoreChanges[4].NewBase,
        Charisma = plan.ScoreChanges[5].NewBase
    };

    public static string Guidance(GearBuild build, GearStageSet set)
    {
        var lines = new List<string>();
        lines.Add(build.DisplayName + ". " + build.Summary);
        lines.Add("Recommended starting ability scores: " + string.Join(", ", GearSetCatalog.AbilityOrder
            .Where(a => build.StartingAbilityScores.ContainsKey(a))
            .Select(a => a + " " + build.StartingAbilityScores[a].Starting + " (base " + build.StartingAbilityScores[a].PointBuy + ")")));
        string split = set.LevelSplit;
        string level12 = build.LevelSplit.GetValueOrDefault("level12") ?? "";
        lines.Add("Class split at this stage: " + split + (level12.Length > 0 && level12 != split ? ". At level 12: " + level12 : ""));
        if (build.Subclasses.Count > 0) lines.Add("Subclass: " + string.Join(" or ", build.Subclasses));
        if (build.Feats.Count > 0) lines.Add("Feats: " + string.Join("; ", build.Feats.Select(f => "level " + f.Level + " " + f.Feat)));
        foreach (var note in build.AbilityScoreGearInteraction) lines.Add(note);
        lines.Add("Class, subclass and feats are guidance only, for the game's level-up screen or for respeccing with Withers. The editor never writes them.");
        return string.Join(Environment.NewLine, lines);
    }
}

/// <summary>Reads the templates a character carries, including items inside carried bags.</summary>
public static class GearInventoryReader
{
    public static (List<string> Templates, List<string> Stats) Carried(LoadedSave loaded, PartyMember member)
    {
        var templates = new List<string>();
        var stats = new List<string>();
        if (loaded.Globals == null || loaded.CharacterData == null) return (templates, stats);
        var blob = loaded.CharacterData;
        foreach (var item in ItemAdder.ReadFactoryItems(loaded.Globals))
        {
            if (!blob.EntityIndex.TryGetValue(item.EntityId, out int entity)) continue;
            if (!OwnedBy(blob, entity, member.EntityIndex)) continue;
            templates.Add(item.Template ?? "");
            stats.Add(item.Stats ?? "");
        }
        return (templates, stats);
    }

    private static bool OwnedBy(NewAgeBlob blob, int itemEntity, int character)
    {
        try
        {
            int current = itemEntity;
            for (int depth = 0; depth < 8; depth++)
            {
                if (!blob.TryOwnerRow("game.inventory.v0.MemberComponent", current, out int memberRow)) return false;
                ulong memberPtr = blob.ReadU64("game.inventory.v0.MemberComponent", memberRow, 0);
                int memberAt = blob.DataOffset(memberPtr);
                ulong inventoryPtr = BitConverter.ToUInt64(blob.Bytes, memberAt);
                int inventoryAt = blob.DataOffset(inventoryPtr);
                var inventoryGuid = new LarianGuid(blob.Bytes.AsSpan(inventoryAt, 16).ToArray());
                if (!blob.EntityIndex.TryGetValue(inventoryGuid.ToText(), out int inventory)) return false;
                if (!blob.TryOwnerRow("game.inventory.v1.IsOwnedComponent", inventory, out int ownedRow)) return false;
                ulong ownerPtr = blob.ReadU64("game.inventory.v1.IsOwnedComponent", ownedRow, 0);
                int ownerAt = blob.DataOffset(ownerPtr);
                var ownerGuid = new LarianGuid(blob.Bytes.AsSpan(ownerAt, 16).ToArray());
                if (!blob.EntityIndex.TryGetValue(ownerGuid.ToText(), out int owner)) return false;
                if (owner == character) return true;
                current = owner;
            }
        }
        catch (Exception)
        {
            return false;
        }
        return false;
    }
}
