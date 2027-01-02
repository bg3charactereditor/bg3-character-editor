namespace Bg3Editor.Core;

/// <summary>
/// Which level-ups the editor may write itself, and the names it shows for classes and subclasses.
///
/// The editor writes a level only when game-made saves show that the game stores that exact level
/// (class, class level and subclass) with no other choices recorded. Everything else is left to the
/// game's own level-up screen. The evidence table below was collected from the level-up records of
/// 23 game-made test saves (748 level records); see docs/LEVELUP-FORMAT.md.
/// </summary>
public static class LevelUpRules
{
    public const string AbilityImprovementFeat = "d215b9ad-9753-4d74-8ff9-24bf1dce53d6";

    public sealed record Evidence(string ClassId, int ClassLevel, string SubclassId, bool ChoosesSubclass, bool FeatLevel);
    public sealed record SubclassInfo(string Id, string InternalName, string DisplayName, string ParentClassId);

    private static readonly Dictionary<string, string> Classes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["d8cadb42-0ff9-4049-afaf-e5d78d06a399"] = "Barbarian",
        ["92cd50b6-eb1b-4824-8adb-853e90c34c90"] = "Bard",
        ["114e7aee-d1d4-4371-8d90-8a2080592faf"] = "Cleric",
        ["457d0a6e-9da8-4f95-a225-18382f0e94b5"] = "Druid",
        ["721dfac3-92d4-41f5-b773-b7072a86232f"] = "Fighter",
        ["c4598bdb-fc07-40dd-a62c-90cc138bd76f"] = "Monk",
        ["ff4d9497-023c-434a-bd14-82fc367e991c"] = "Paladin",
        ["36be18ba-23db-4dff-bfa6-ae105ce43144"] = "Ranger",
        ["e8b1eab0-ef11-40a2-8a0b-cee8d062bf2a"] = "Rogue",
        ["784001e2-c96d-4153-beb6-2adbef5abc92"] = "Sorcerer",
        ["b4225a4b-4bbe-4d97-9e3c-4719dbd1487c"] = "Warlock",
        ["a865965f-501b-46e9-9eaa-7748e8c04d09"] = "Wizard",
    };

    /// <summary>Class level at which each base-game class picks its subclass.</summary>
    private static readonly Dictionary<string, int> SubclassLevel = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Barbarian"] = 3, ["Bard"] = 3, ["Cleric"] = 1, ["Druid"] = 2, ["Fighter"] = 3, ["Monk"] = 3,
        ["Paladin"] = 1, ["Ranger"] = 3, ["Rogue"] = 3, ["Sorcerer"] = 1, ["Warlock"] = 1, ["Wizard"] = 2,
    };

    public static readonly IReadOnlyList<SubclassInfo> Subclasses = new SubclassInfo[]
    {
        new("32eee7d8-1b2f-4de5-b9ee-78fbd286c6ef", "BerserkerPath", "Path of the Berserker", "d8cadb42-0ff9-4049-afaf-e5d78d06a399"),
        new("2e585948-d775-451d-b58b-15b75321d11e", "TotemWarriorPath", "Path of the Wildheart", "d8cadb42-0ff9-4049-afaf-e5d78d06a399"),
        new("d21368ac-c776-465c-9dcf-6123dd52734f", "LoreCollege", "College of Lore", "92cd50b6-eb1b-4824-8adb-853e90c34c90"),
        new("2b46330d-0ada-4eb5-a131-3d250a41ca6a", "ValorCollege", "College of Valour", "92cd50b6-eb1b-4824-8adb-853e90c34c90"),
        new("4b5da2f5-b999-4623-8bff-a63df5560fb3", "LifeDomain", "Life Domain", "114e7aee-d1d4-4371-8d90-8a2080592faf"),
        new("c54d7591-b305-4f22-b2a7-1bf5c4a3470a", "LightDomain", "Light Domain", "114e7aee-d1d4-4371-8d90-8a2080592faf"),
        new("f013d01b-3310-43f7-81bf-a51130442b5e", "TrickeryDomain", "Trickery Domain", "114e7aee-d1d4-4371-8d90-8a2080592faf"),
        new("7458da78-34b7-4150-a42f-37197ab04510", "CircleOfTheLand", "Circle of the Land", "457d0a6e-9da8-4f95-a225-18382f0e94b5"),
        new("3eab0689-e51b-4634-a690-0375d3cb2716", "CircleOfTheMoon", "Circle of the Moon", "457d0a6e-9da8-4f95-a225-18382f0e94b5"),
        new("e668c6f1-5149-4b10-ab7e-3637ed444066", "BattleMaster", "Battle Master", "721dfac3-92d4-41f5-b773-b7072a86232f"),
        new("b722614a-303f-411a-bb19-a1882ad1f4cc", "EldritchKnight", "Eldritch Knight", "721dfac3-92d4-41f5-b773-b7072a86232f"),
        new("b36d247e-d39f-4ae9-9476-3ec315c55789", "Ancients", "Oath of the Ancients", "ff4d9497-023c-434a-bd14-82fc367e991c"),
        new("1c761ad0-6f5f-409e-ac1d-ddf6f85c1fc4", "Devotion", "Oath of Devotion", "ff4d9497-023c-434a-bd14-82fc367e991c"),
        new("6fb3831e-45d8-4b30-9714-6fe73988921b", "Oathbreaker", "Oathbreaker", "ff4d9497-023c-434a-bd14-82fc367e991c"),
        new("6fd9547d-cc28-400e-bfa9-3a85baa70f24", "BeastMaster", "Beast Master", "36be18ba-23db-4dff-bfa6-ae105ce43144"),
        new("0aa1cff9-c45f-4d00-a95b-99a7aa96dd06", "Hunter", "Hunter", "36be18ba-23db-4dff-bfa6-ae105ce43144"),
        new("32c7b8df-a6ec-4848-a9db-c0dce781beb9", "Thief", "Thief", "e8b1eab0-ef11-40a2-8a0b-cee8d062bf2a"),
        new("ede4778e-7602-440f-9075-b4bc8dc31cea", "ArcaneTrickster", "Arcane Trickster", "e8b1eab0-ef11-40a2-8a0b-cee8d062bf2a"),
        new("36286b0a-26f9-4b4e-9311-fd1404301d20", "DraconicBloodline", "Draconic Bloodline", "784001e2-c96d-4153-beb6-2adbef5abc92"),
        new("14374d37-a70e-41a8-9dc5-85a23f8b5dd2", "WildMagic", "Wild Magic", "784001e2-c96d-4153-beb6-2adbef5abc92"),
        new("8866db28-7dda-4fd6-93ed-20eca16314f0", "Fiend", "The Fiend", "b4225a4b-4bbe-4d97-9e3c-4719dbd1487c"),
        new("e1e4a21f-9405-46ec-81a0-ccc8d58d9736", "GreatOldOne", "The Great Old One", "b4225a4b-4bbe-4d97-9e3c-4719dbd1487c"),
        new("e6a0eb75-7a01-4f40-8563-24ba2615e99b", "AbjurationSchool", "Abjuration School", "a865965f-501b-46e9-9eaa-7748e8c04d09"),
        new("c059dca1-c17d-4dce-8260-83ede5070eac", "EvocationSchool", "Evocation School", "a865965f-501b-46e9-9eaa-7748e8c04d09"),
        new("07234f31-c239-4a57-aeb4-868f3e1a318e", "GiantPath", "Path of Giants", "d8cadb42-0ff9-4049-afaf-e5d78d06a399"),
        new("a06241d2-c432-472c-8c7d-84228d530cfa", "GlamourCollege", "College of Glamour", "92cd50b6-eb1b-4824-8adb-853e90c34c90"),
        new("b927a22a-d64b-48d6-bc7c-38c5f7f6a061", "DeathDomain", "Death Domain", "114e7aee-d1d4-4371-8d90-8a2080592faf"),
        new("fe416267-36f0-4346-90fc-4aeb7f25ec07", "CircleOfStars", "Circle of the Stars", "457d0a6e-9da8-4f95-a225-18382f0e94b5"),
        new("1be5aa5a-e221-4f0e-a1bf-be25f5d23224", "ArcaneArcher", "Arcane Archer", "721dfac3-92d4-41f5-b773-b7072a86232f"),
        new("d8d9e1e3-cbd6-4240-ab1e-bd3626cb5532", "DrunkenMaster", "Way of the Drunken Master", "c4598bdb-fc07-40dd-a62c-90cc138bd76f"),
        new("eaad98ec-026b-429e-aa24-8274dfd1ecb7", "Crown", "Oath of the Crown", "ff4d9497-023c-434a-bd14-82fc367e991c"),
        new("29dc22b5-5e22-46d8-99f9-02e348f0b0b2", "Swarmkeeper", "Swarmkeeper", "36be18ba-23db-4dff-bfa6-ae105ce43144"),
        new("f87d7b0e-bc56-4f22-b347-9ef63bfa5220", "Swashbuckler", "Swashbuckler", "e8b1eab0-ef11-40a2-8a0b-cee8d062bf2a"),
        new("b443a7fa-b36a-4cbc-9e4b-f3167de34d1b", "ShadowMagic", "Shadow Magic", "784001e2-c96d-4153-beb6-2adbef5abc92"),
        new("8fb57960-eb92-48f5-b99d-ab36519e4d4f", "Hexblade", "The Hexblade", "b4225a4b-4bbe-4d97-9e3c-4719dbd1487c"),
        new("8047cf29-2c79-4f12-a4bf-d965a023be63", "BladesingingSchool", "Bladesinging", "a865965f-501b-46e9-9eaa-7748e8c04d09"),
        new("d6bf00fc-3518-4d63-ba8b-03532c1abc4d", "WildMagicPath", "Path of Wild Magic", "d8cadb42-0ff9-4049-afaf-e5d78d06a399"),
        new("c4bd5252-d68a-4330-9431-5e8ab24c5f29", "SwordsCollege", "College of Swords", "92cd50b6-eb1b-4824-8adb-853e90c34c90"),
        new("ebe18794-b5e1-41c4-befa-4b9d6922b0ec", "KnowledgeDomain", "Knowledge Domain", "114e7aee-d1d4-4371-8d90-8a2080592faf"),
        new("6dec76d0-df22-411c-8a78-3d6fb843ae50", "NatureDomain", "Nature Domain", "114e7aee-d1d4-4371-8d90-8a2080592faf"),
        new("89bacf1b-8f15-4972-ada7-bf59c7c78441", "TempestDomain", "Tempest Domain", "114e7aee-d1d4-4371-8d90-8a2080592faf"),
        new("b9ccf90e-b35b-4b73-b896-8ed2d32ae8c6", "WarDomain", "War Domain", "114e7aee-d1d4-4371-8d90-8a2080592faf"),
        new("4b61af6c-4a44-436e-aa0a-0d11a2d6b8ee", "CircleOfTheSpores", "Circle of the Spores", "457d0a6e-9da8-4f95-a225-18382f0e94b5"),
        new("0a01dc6b-ab1a-4c0e-8a5e-4787fe1f2caf", "Champion", "Champion", "721dfac3-92d4-41f5-b773-b7072a86232f"),
        new("22894c32-54cf-49ea-b366-44bfcf01bb2a", "FourElements", "Way of the Four Elements", "c4598bdb-fc07-40dd-a62c-90cc138bd76f"),
        new("2a5e3097-384c-4d29-8d6e-054fdfd26b80", "OpenHand", "Way of the Open Hand", "c4598bdb-fc07-40dd-a62c-90cc138bd76f"),
        new("bf46d73f-d406-4cb8-9a1d-e6e758ca02c7", "Shadow", "Way of Shadow", "c4598bdb-fc07-40dd-a62c-90cc138bd76f"),
        new("d5f10e55-84e3-409b-aa64-2098c9550319", "GloomStalker", "Gloom Stalker", "36be18ba-23db-4dff-bfa6-ae105ce43144"),
        new("b53a8061-f31d-4985-adfe-d4d691a918d9", "Assassin", "Assassin", "e8b1eab0-ef11-40a2-8a0b-cee8d062bf2a"),
        new("d379fdae-b401-4731-8d50-277c73919ae3", "StormSorcery", "Storm Sorcery", "784001e2-c96d-4153-beb6-2adbef5abc92"),
        new("7a3feb8d-dda7-46ec-9029-1f302f537432", "ConjurationSchool", "Conjuration School", "a865965f-501b-46e9-9eaa-7748e8c04d09"),
        new("7577b0e1-a517-4f82-8f72-05a227dc5e88", "DivinationSchool", "Divination School", "a865965f-501b-46e9-9eaa-7748e8c04d09"),
        new("46d31950-6917-444e-ac87-706702825215", "EnchantmentSchool", "Enchantment School", "a865965f-501b-46e9-9eaa-7748e8c04d09"),
        new("fbb8347b-20e3-4846-ba91-0552cd12fc5f", "NecromancySchool", "Necromancy School", "a865965f-501b-46e9-9eaa-7748e8c04d09"),
        new("436c9e1a-3a39-48dd-b753-7cee1bd19c00", "IllusionSchool", "Illusion School", "a865965f-501b-46e9-9eaa-7748e8c04d09"),
        new("a12f2924-30b4-4185-9db9-2c5b383ff449", "TransmutationSchool", "Transmutation School", "a865965f-501b-46e9-9eaa-7748e8c04d09"),
        new("733ddf8c-9ec4-4c5a-85e3-c70fd3df3c24", "Archfey", "The Archfey", "b4225a4b-4bbe-4d97-9e3c-4719dbd1487c"),
        new("3cc3d397-c47d-4966-87ae-88827f73f645", "Vengeance", "Oath of Vengeance", "ff4d9497-023c-434a-bd14-82fc367e991c"),
    };

    /// <summary>
    /// Levels with no picks besides the subclass and a feat, for every class and subclass, built from the game's
    /// level-up table (LevelUpTable). SubclassId is the subclass the character has (or picks) at that level;
    /// "" means none yet. FeatLevel means the game offers a feat on that level.
    /// </summary>
    public static readonly IReadOnlyList<Evidence> NoChoiceLevels = LevelUpTable.AllLevels()
        .Where(p => !p.Multiclass && p.Refusal.Length == 0 && p.Groups.Count == 0)
        .Select(p => new Evidence(p.ClassId, p.ClassLevel, p.SubclassId, p.ChoosesSubclass, p.FeatLevel))
        .ToList();

    /// <summary>Why the editor will not write this level (plain English), or null when it can.</summary>
    public static string? Refusal(string classId, int classLevel, string subclassId, bool choosesSubclass, bool multiclass = false)
    {
        if (multiclass)
        {
            var plans = LevelUpTable.AllLevels().Where(p => p.Multiclass && p.ClassId.Equals(classId, StringComparison.OrdinalIgnoreCase)
                && (subclassId.Length == 0 || p.SubclassId.Equals(subclassId, StringComparison.OrdinalIgnoreCase))).ToList();
            if (plans.Count == 0) return "this class is not in the game data";
            if (plans.Any(p => p.Refusal.Length == 0)) return null;
            return string.Join("; ", plans.Select(p => (p.SubclassId.Length > 0 ? SubclassName(p.SubclassId) + ": " : "") + p.Refusal).Distinct());
        }
        var plan = LevelUpTable.Plan(classId, classLevel, subclassId, choosesSubclass, false);
        return plan.Refusal.Length == 0 ? null : plan.Refusal;
    }

    /// <summary>
    /// Feats seen written on a level with no other recorded choices (no ability, skill or spell pick).
    /// Used when the game folder is not available. With the game folder, any feat the game marks as
    /// needing no extra choice is offered as well.
    /// </summary>
    public static readonly IReadOnlyList<string> EvidencedFeats = new[]
    {
        "c09815f7-282b-4ccf-bd89-a51caa1b550f", // Great Weapon Master
        "f57bd72c-be64-4855-9e3a-bb7d7665e656", // Alert
        "e061a323-3430-4cff-88d3-5eae7a1779a4", // Savage Attacker
        "f692f7b5-ffd5-4942-91a1-a71ebb2f5e7c", // Dual Wielder
        "ed4e367d-d136-4285-abac-077147e84cf2", // War Caster
        "d84c7f36-8c5b-4b17-b95a-e1da725f9004", // Lucky (Ref Cleric 12, Wizard 12, Rogue 10, Wiz Fighter 11)
        "eab25714-15d6-4e26-b809-3fad832d0484", // Charger (Ref Wildheart 4: feat GUID only, no feat selector)
        "7bc235ac-7eeb-49d3-8249-c3313d87af75", // Heavily Armoured (Ref Feat Heavily Armoured: feat GUID only; the game adds Strength +1 itself)
    };

    public static string ClassName(string classId, GameFeatCatalog? catalog = null)
    {
        if (Classes.TryGetValue(classId, out var name)) return name;
        string? fromGame = catalog?.ClassName(classId);
        return string.IsNullOrWhiteSpace(fromGame) ? "Unknown class" : fromGame;
    }

    public static string SubclassName(string subclassId)
    {
        var info = Subclasses.FirstOrDefault(s => s.Id.Equals(subclassId, StringComparison.OrdinalIgnoreCase));
        return info?.DisplayName ?? "Unknown subclass";
    }

    public static string? SubclassInternalName(string subclassId) =>
        Subclasses.FirstOrDefault(s => s.Id.Equals(subclassId, StringComparison.OrdinalIgnoreCase))?.InternalName;

    public static int? SubclassLevelFor(string classId) =>
        Classes.TryGetValue(classId, out var name) && SubclassLevel.TryGetValue(name, out int level) ? level : null;

    public static Evidence? Find(string classId, int classLevel, string subclassId, bool choosesSubclass) =>
        NoChoiceLevels.FirstOrDefault(e => e.ClassId.Equals(classId, StringComparison.OrdinalIgnoreCase)
            && e.ClassLevel == classLevel
            && e.SubclassId.Equals(subclassId, StringComparison.OrdinalIgnoreCase)
            && e.ChoosesSubclass == choosesSubclass);

    /// <summary>Subclasses the editor can pick at this class level (each one backed by evidence).</summary>
    public static List<SubclassInfo> SubclassChoices(string classId, int classLevel) =>
        NoChoiceLevels.Where(e => e.ChoosesSubclass && e.ClassLevel == classLevel && e.ClassId.Equals(classId, StringComparison.OrdinalIgnoreCase))
            .Select(e => Subclasses.FirstOrDefault(s => s.Id.Equals(e.SubclassId, StringComparison.OrdinalIgnoreCase)))
            .Where(s => s != null).Select(s => s!).ToList();

    /// <summary>Feats the editor can write on a feat level: no extra choice needed.</summary>
    public static List<(string Id, string Name)> FeatChoices(GameFeatCatalog? catalog)
    {
        var list = new List<(string Id, string Name)>();
        if (catalog != null)
        {
            foreach (var feat in catalog.Feats)
            {
                if (!feat.CanAdd) continue;
                if (feat.Id.Equals(AbilityImprovementFeat, StringComparison.OrdinalIgnoreCase)) continue;
                list.Add((feat.Id, FeatNames.Display(feat.Id, catalog)));
            }
        }
        foreach (var id in EvidencedFeats)
        {
            if (list.Any(f => f.Id.Equals(id, StringComparison.OrdinalIgnoreCase))) continue;
            if (catalog != null && catalog.Find(id) is { CanAdd: false }) continue;
            list.Add((id, FeatNames.Display(id, catalog)));
        }
        // Feats with their own picks (ability, spells, passives, skills), from the built-in feat table. Each pick kind is
        // checked against game-made saves (Ref Feat ... - After); see LevelUpTable.ClassifyFeat.
        foreach (var f in LevelUpTable.Feats)
        {
            if (f.Selectors.Count == 0 || f.Id.Equals(AbilityImprovementFeat, StringComparison.OrdinalIgnoreCase)) continue;
            if (LevelUpTable.FeatRefusal(f.Id).Length > 0) continue;
            if (list.Any(x => x.Id.Equals(f.Id, StringComparison.OrdinalIgnoreCase))) continue;
            string shown = FeatNames.Display(f.Id, catalog);
            list.Add((f.Id, string.IsNullOrWhiteSpace(shown) || shown == FeatNames.Unknown ? LevelUpTable.Spaced(f.Name) : shown));
        }
        // Ability Improvement asks for two ability picks; the editor writes them the way the game does (checked on
        // Ref Paladin 8, Cleric 4/8, Wizard 4/8, Rogue 4/8/12, Barbarian 4/8/12, Fighter 4/6/8/12, Wiz Fighter 7/9).
        if (!list.Any(f => f.Id.Equals(AbilityImprovementFeat, StringComparison.OrdinalIgnoreCase)))
        {
            string? asi = catalog == null ? null : FeatNames.Display(AbilityImprovementFeat, catalog);
            list.Add((AbilityImprovementFeat, string.IsNullOrWhiteSpace(asi) || asi == AbilityImprovementFeat || asi.Replace(" ", "") == "AbilityScoreIncrease" ? "Ability Improvement" : asi));
        }
        return list.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static bool IsAllowedFeat(string featId, GameFeatCatalog? catalog) =>
        FeatChoices(catalog).Any(f => f.Id.Equals(featId, StringComparison.OrdinalIgnoreCase));
private static string Compact(string s) => new string(s.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    public static string ResolveClass(string text)
    {
        if (Classes.ContainsKey(text.Trim())) return Classes.Keys.First(k => k.Equals(text.Trim(), StringComparison.OrdinalIgnoreCase));
        foreach (var pair in Classes)
            if (Compact(pair.Value) == Compact(text)) return pair.Key;
        throw new SaveFormatException(text + " is not a class name this editor knows. Use a name such as Barbarian or Fighter.");
    }

    public static string ResolveSubclass(string classId, string text)
    {
        foreach (var s in Subclasses.Where(s => s.ParentClassId.Equals(classId, StringComparison.OrdinalIgnoreCase)))
            if (s.Id.Equals(text.Trim(), StringComparison.OrdinalIgnoreCase) || Compact(s.InternalName) == Compact(text) || Compact(s.DisplayName) == Compact(text))
                return s.Id;
        var partial = Subclasses.Where(s => s.ParentClassId.Equals(classId, StringComparison.OrdinalIgnoreCase)
            && Compact(text).Length >= 4 && (Compact(s.InternalName).Contains(Compact(text)) || Compact(s.DisplayName).Contains(Compact(text)))).ToList();
        if (partial.Count == 1) return partial[0].Id;
        throw new SaveFormatException(text + " is not a " + ClassName(classId) + " subclass this editor knows.");
    }

    public static string ResolveFeat(string text, GameFeatCatalog? catalog)
    {
        if (Compact(text) is "abilityimprovement" or "asi" or "abilityscoreincrease" or "abilityscoreimprovement") return AbilityImprovementFeat;
        var feats = FeatChoices(catalog);
        foreach (var f in feats)
            if (f.Id.Equals(text.Trim(), StringComparison.OrdinalIgnoreCase) || Compact(f.Name) == Compact(text)) return f.Id;
        foreach (var f in feats)
            if (Compact(f.Name).Replace("armoured", "armored") == Compact(text).Replace("armoured", "armored")) return f.Id;
        throw new SaveFormatException(text + " is not a feat the editor can write on a level-up.");
    }

    /// <summary>
    /// Parses "Class[:Subclass][:Feat][:Picks][:Abilities]" as the command line takes it. Picks (spells, cantrips,
    /// fighting styles, Expertise skills) are separated by '+', in the order the level asks for them, e.g.
    /// Wizard:::Acid Splash+Arcane Lock+Blindness:Int+Int. Abilities are the two Ability Improvement picks.
    /// </summary>
    public static LevelUpPick ParsePick(string text, GameFeatCatalog? catalog)
    {
        var parts = text.Split(':');
        string classId = ResolveClass(parts[0]);
        string? sub = parts.Length > 1 && parts[1].Trim().Length > 0 ? ResolveSubclass(classId, parts[1]) : null;
        string? feat = parts.Length > 2 && parts[2].Trim().Length > 0 ? ResolveFeat(parts[2], catalog) : null;
        var choices = new List<string>();
        var swaps = new List<(string Old, string New)>();
        if (parts.Length > 3 && parts[3].Trim().Length > 0)
        {
            var levels = LevelUpChoiceRules.Levels.Where(l => l.ClassId.Equals(classId, StringComparison.OrdinalIgnoreCase)
                && (sub == null || l.Multiclass || l.SubclassId.Equals(sub, StringComparison.OrdinalIgnoreCase))).ToList();
            if (levels.Count == 0 && (feat == null || LevelUpTable.FeatGroups(feat).Count == 0))
                throw new SaveFormatException($"The editor does not write spell or fighting style picks for {parts[0].Trim()}" + (sub == null ? "" : " with that subclass") + ".");
            var options = levels.SelectMany(l => l.Options).Distinct(StringComparer.Ordinal).ToList();
            if (feat != null) options = options.Concat(LevelUpTable.FeatGroups(feat).Where(g => g.Kind != "Ability").SelectMany(g => g.Options)).Distinct(StringComparer.Ordinal).ToList();
            foreach (var item in parts[3].Split('+').Select(t => t.Trim()).Where(t => t.Length > 0))
            {
                // "Old>New" swaps a passive on a level with a passive swap (Wildheart's Animal Heart, Swarmkeeper's swarm).
                int gt = item.IndexOf('>');
                if (gt > 0) swaps.Add((LevelUpChoiceRules.ResolveOption(options, item[..gt]), LevelUpChoiceRules.ResolveOption(options, item[(gt + 1)..])));
                else choices.Add(LevelUpChoiceRules.ResolveOption(options, item));
            }
        }
        var abilities = new List<string>();
        if (parts.Length > 4 && parts[4].Trim().Length > 0)
            foreach (var item in parts[4].Split('+').Select(t => t.Trim()).Where(t => t.Length > 0))
                abilities.Add(LevelUpChoiceRules.ResolveOption(LevelUpChoiceRules.AbilityNames, item));
        return new LevelUpPick { ClassId = classId, SubclassId = sub, FeatId = feat, Choices = choices, Abilities = abilities, Swaps = swaps };
    }
}
