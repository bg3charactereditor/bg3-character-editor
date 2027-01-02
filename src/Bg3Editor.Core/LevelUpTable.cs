using System.Reflection;
using System.Text.Json;

namespace Bg3Editor.Core;

/// <summary>
/// The built-in level-up table for every base-game class and subclass, levels 1 to 12, generated from the game's
/// Progressions, ClassDescriptions, SpellLists and PassiveLists by tools/gen-levelup-table.py (LevelUpTable.json).
/// The editor works without the game installed: nothing here reads game files at run time.
///
/// Each level's picks become selector groups the way the game writes them (docs/LEVELUP-FORMAT.md):
/// class progression picks first (owner type 3), then subclass picks (owner type 4), each in the order the
/// progression lists them; the BaseSelector index counts selectors of the same kind within one progression row.
/// Pick kinds the editor cannot write yet make the whole level refused, with a plain-English reason.
/// </summary>
public static class LevelUpTable
{
    public sealed record Selector(string Fn, string List, int Count, int Swap, string? Id, bool Prepared, string Resource, string Cooldown, string Flag, string Raw)
    {
        /// <summary>SelectAbilities: how often one ability may be picked (Ability Improvement 2, the +1 feats 1).</summary>
        public int Max { get; init; } = 1;
    }
    public sealed record Row(int Level, bool Multiclass, bool Improvement, string Uuid, IReadOnlyList<Selector> Selectors)
    {
        /// <summary>Armour and shield proficiencies the row's boosts give (Proficiency(LightArmor) and so on).</summary>
        public IReadOnlyList<string> Proficiencies { get; init; } = Array.Empty<string>();
    }
    public sealed record Entry(string Id, string Name, string? Parent, int SubclassLevel, IReadOnlyList<Row> Rows);
    public sealed record ListInfo(string Kind, string Name, string[] Items);
    /// <summary>An accessory the game puts on a character who takes this passive (CharacterCreationPassiveAppearances).</summary>
    public sealed record Appearance(string Race, string[] AccessorySets, bool Materials);

    /// <summary>One level of one path as the table describes it. Refusal is empty when the editor can write it.</summary>
    public sealed record LevelPlan(string ClassId, int ClassLevel, string SubclassId, bool ChoosesSubclass, bool Multiclass,
        bool FeatLevel, IReadOnlyList<LevelUpChoiceRules.ChoiceGroup> Groups, string Refusal, IReadOnlyList<string> Kinds);

    public static readonly IReadOnlyList<Entry> Classes;
    public static readonly IReadOnlyList<Entry> Subclasses;
    public static readonly IReadOnlyDictionary<string, ListInfo> Lists;
    public static readonly IReadOnlyDictionary<string, IReadOnlyList<Appearance>> Appearances;
    public static readonly string Source;
    /// <summary>Feats from Feats.lsx: the picks each one asks for (owner type 5 on the level record), requirements, armour it gives.</summary>
    public static readonly IReadOnlyList<FeatEntry> Feats;
    public sealed record FeatEntry(string Id, string Name, IReadOnlyList<Selector> Selectors, IReadOnlyList<string> Requirements, bool Multiple, IReadOnlyList<string> Proficiencies);

    static LevelUpTable()
    {
        var assembly = typeof(LevelUpTable).Assembly;
        string resource = assembly.GetManifestResourceNames().Single(n => n.EndsWith("LevelUpTable.json", StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(resource)!;
        using var doc = JsonDocument.Parse(stream);
        var root = doc.RootElement;
        Source = root.GetProperty("source").GetString() ?? "";
        Classes = root.GetProperty("classes").EnumerateArray().Select(ReadEntry).ToList();
        Subclasses = root.GetProperty("subclasses").EnumerateArray().Select(ReadEntry).ToList();
        var lists = new Dictionary<string, ListInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in root.GetProperty("lists").EnumerateObject())
            lists[p.Name] = new ListInfo(p.Value.GetProperty("kind").GetString()!, p.Value.GetProperty("name").GetString() ?? "",
                p.Value.GetProperty("items").EnumerateArray().Select(x => x.GetString()!).ToArray());
        Lists = lists;
        var looks = new Dictionary<string, IReadOnlyList<Appearance>>(StringComparer.Ordinal);
        if (root.TryGetProperty("appearances", out var ap))
            foreach (var p in ap.EnumerateObject())
                looks[p.Name] = p.Value.EnumerateArray().Select(a => new Appearance(Str(a, "race"),
                    a.GetProperty("accessorySets").EnumerateArray().Select(x => x.GetString()!).ToArray(),
                    a.TryGetProperty("materials", out var m) && m.GetBoolean())).ToList();
        Appearances = looks;
        Feats = root.TryGetProperty("feats", out var fe)
            ? fe.EnumerateArray().Select(f => new FeatEntry(f.GetProperty("id").GetString()!, f.GetProperty("name").GetString()!,
                f.GetProperty("selectors").EnumerateArray().Select(ReadSelector).ToList(),
                f.GetProperty("requirements").EnumerateArray().Select(x => x.GetString()!).ToList(),
                f.GetProperty("multiple").GetBoolean(),
                f.GetProperty("proficiencies").EnumerateArray().Select(x => x.GetString()!).ToList())).ToList()
            : new List<FeatEntry>();
    }

    public static FeatEntry? Feat(string featId) => Feats.FirstOrDefault(f => f.Id.Equals(featId, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The selector groups a feat writes on its level (owner type 5, the feat GUID, the levelling class as second GUID),
    /// each kind counted from 0 within the feat, written after the class and subclass picks of the level (Ref Feat
    /// Magic Initiate Wizard: Bard cantrip, Bard spell, then MIWizardCantrips and MIWizardSpells). Ability Improvement
    /// keeps its own group (LevelUpChoiceRules.AbilityImprovementGroup). Empty for a feat with no picks.
    /// </summary>
    public static List<LevelUpChoiceRules.ChoiceGroup> FeatGroups(string featId)
    {
        var f = Feat(featId);
        if (f == null || f.Id.Equals(LevelUpRules.AbilityImprovementFeat, StringComparison.OrdinalIgnoreCase)) return new();
        var kinds = new List<string>(); var refusals = new List<string>();
        var row = new Row(0, false, false, f.Id, f.Selectors);
        return Groups(row, 5, f.Id, kinds, refusals).ToList();
    }

    /// <summary>Why a feat's picks cannot be written (plain English), or "" when they can.</summary>
    public static string FeatRefusal(string featId)
    {
        var f = Feat(featId);
        if (f == null) return "";
        var refusals = new List<string>();
        foreach (var s in f.Selectors) { var (_, u) = ClassifyFeat(s); if (u != null) refusals.Add(u); }
        return string.Join(" and ", refusals.Distinct());
    }

    /// <summary>
    /// Feat picks proven with game-made before/after saves (2027-01-01, Ref Feat ... - After, Bard 4 on the Knowledge
    /// save): SelectAbilities with one pick (Athlete, Lightly/Moderately Armoured, Weapon Master, Tavern Brawler;
    /// Performer has the same shape), SelectPassives (Resilient, Elemental Adept, Martial Adept, Weapon Master),
    /// SelectSpells (Magic Initiate: Wizard; the other five Magic Initiate feats have the same shape; Ritual Caster,
    /// Spell Sniper) and SelectSkills (Skilled). Every feat in the game data uses only these kinds.
    /// </summary>
    public static (string Kind, string? Unsupported) ClassifyFeat(Selector s) => s.Fn switch
    {
        "SelectAbilities" => Lists.TryGetValue(s.List, out var al) && al.Kind == "ability" ? ("ability increase", null) : ("ability increase", "an ability choice from a list the editor has no copy of"),
        "SelectPassives" => Lists.TryGetValue(s.List, out var pl) && pl.Kind == "passive" ? (PassiveKind(s.Id ?? ""), null) : ("passive", "a passive choice from a list the editor has no copy of"),
        "SelectSpells" => s.Swap > 0 ? (SpellKind(s), "a feat spell pick with a swap") : Lists.ContainsKey(s.List) ? (SpellKind(s), null) : (SpellKind(s), "a spell choice from a list the editor has no copy of"),
        "SelectSkills" => Lists.TryGetValue(s.List, out var sl) && sl.Kind == "skill" ? ("skill proficiencies", null) : ("skill proficiencies", "a skill choice from a list the editor has no copy of"),
        _ => (s.Fn, "a " + s.Fn + " choice")
    };

    private static Selector ReadSelector(JsonElement s) => new(
        Str(s, "fn"), Str(s, "list"), s.TryGetProperty("count", out var c) ? c.GetInt32() : 0,
        s.TryGetProperty("swap", out var sw) ? sw.GetInt32() : 0,
        s.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String ? id.GetString()
            // SelectSkills(list, count, id): the third argument is the selector id (Skilled: 'SkilledSkills', as the
            // game stores it); for SelectSkillsExpertise it is the true/false flag instead.
            : Str(s, "fn") == "SelectSkills" && Str(s, "flag") is { Length: > 0 } f3 && f3 != "true" && f3 != "false" ? f3 : null,
        s.TryGetProperty("prepared", out var pr) && pr.GetBoolean(), Str(s, "resource"), Str(s, "cooldown"), Str(s, "flag"), Str(s, "raw"))
    {
        Max = s.TryGetProperty("max", out var mx) ? mx.GetInt32() : 1
    };

    /// <summary>
    /// The accessory set the game stores at @48 of a level record when the level adds a passive that changes the
    /// character's look: the first set CharacterCreationPassiveAppearances lists for that passive (the default on the
    /// level-up screen). Ref Wildheart 3 (Bear Heart: afafde41-...) and 4 (Eagle Heart: 35d29909-...) store exactly
    /// that. Returns null when the passive has no accessory. Throws when the game data has a race-specific set for this
    /// passive and the character is of that race (no game-made save shows one yet), or when the look is a material
    /// change the editor cannot write.
    /// </summary>
    public static string? AccessorySetFor(string passive, string raceFamily)
    {
        if (!Appearances.TryGetValue(passive, out var looks)) return null;
        var raceSpecific = looks.Where(a => a.Race.Length > 0).ToList();
        foreach (var a in raceSpecific)
        {
            string family = RaceFamilyOf(a.Race);
            if (family.Length == 0 || raceFamily.Length == 0 || family.Equals(raceFamily, StringComparison.OrdinalIgnoreCase))
                throw new SaveFormatException(Spaced(passive) + " gives " + (family.Length > 0 ? family : "some races") + " characters a different look, and no game-made save shows that yet, so choose it in the game's level-up screen.");
        }
        // A look that is only a material change (Draconic Ancestry scales) has no accessory set, and the game leaves @48
        // empty (Ref Multi Sorcerer Draconic 1, High Elf, Red).
        var general = looks.FirstOrDefault(a => a.Race.Length == 0 && a.AccessorySets.Length > 0);
        return general?.AccessorySets[0];
    }

    private static string RaceFamilyOf(string raceId) => raceId.ToLowerInvariant() switch
    {
        "9c61a74a-20df-4119-89c5-d996956b6c66" => "Dragonborn",
        _ => ""
    };

    private static string Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";

    private static Entry ReadEntry(JsonElement e)
    {
        var rows = e.GetProperty("rows").EnumerateArray().Select(r => new Row(
            r.GetProperty("level").GetInt32(), r.GetProperty("multiclass").GetBoolean(), r.GetProperty("improvement").GetBoolean(),
            r.GetProperty("uuid").GetString()!,
            r.GetProperty("selectors").EnumerateArray().Select(ReadSelector).ToList()
        )
        {
            Proficiencies = r.TryGetProperty("proficiencies", out var pf) ? pf.EnumerateArray().Select(x => x.GetString()!).ToList() : new List<string>()
        }).ToList();
        return new Entry(e.GetProperty("id").GetString()!, e.GetProperty("name").GetString()!,
            e.TryGetProperty("parent", out var par) ? par.GetString() : null,
            e.TryGetProperty("subclassLevel", out var sl) ? sl.GetInt32() : 0, rows);
    }

    public static Entry? Class(string classId) => Classes.FirstOrDefault(c => c.Id.Equals(classId, StringComparison.OrdinalIgnoreCase));
    public static Entry? Subclass(string subclassId) => Subclasses.FirstOrDefault(c => c.Id.Equals(subclassId, StringComparison.OrdinalIgnoreCase));
    public static IEnumerable<Entry> SubclassesOf(string classId) => Subclasses.Where(s => s.Parent != null && s.Parent.Equals(classId, StringComparison.OrdinalIgnoreCase));

    public static string[] ListItems(string listId) =>
        Lists.TryGetValue(listId, out var l) ? l.Items : throw new SaveFormatException("The editor has no copy of game list " + listId + ".");

    /// <summary>
    /// The pick kind of one selector, in plain English, and whether the editor writes it.
    /// Written kinds: spell picks (SpellSelector, any list, up to two swap entries), passive picks (PassiveSelector,
    /// lists on record), passive swaps (ReplacePassives), Expertise (SkillExpertiseSelector), new skill proficiencies
    /// (SkillSelector) and equipment picks (EquipmentSelector).
    /// </summary>
    public static (string Kind, string? Unsupported) Classify(Selector s)
    {
        switch (s.Fn)
        {
            case "SelectSpells":
                if (s.Swap > 2) return ("spells with " + s.Swap + " swaps", "a spell pick that can swap " + s.Swap + " spells");
                return (SpellKind(s), null);
            case "SelectPassives":
                return (PassiveKind(s.Id ?? ""), RecordedPassiveLists.Contains(s.Id ?? "") ? null
                    : PassiveKind(s.Id ?? "") + " (no game-made save on record shows this choice yet)");
            case "SelectSkillsExpertise":
                // The game stores byte 1 at @40 both for SelectSkillsExpertise(list, n) and (list, n, true)
                // (Rogue 1, Rogue 6, Bard 3 records).
                // The 'false' form (Knowledge Domain's Blessings of Knowledge: Arcana, History, Nature, Religion) stores 0 at
                // @40 and its own skill list (Ref Multi Cleric Knowledge 1: Arcana and History, list b0b9bc80).
                if (s.Flag.Equals("false", StringComparison.OrdinalIgnoreCase))
                    return Lists.TryGetValue(s.List, out var xl) && xl.Kind == "skill" ? ("Expertise (from a list)", null) : ("Expertise (from a list)", "Expertise from a list the editor has no copy of");
                return ("Expertise", null);
            case "SelectSkills":
                // Ref Bard Lore 3 (three skills, subclass-owned) and Multi Cleric 1 (two skills on a new class).
                return ("skill proficiencies", Lists.TryGetValue(s.List, out var sl) && sl.Kind == "skill" ? null : "new skill proficiencies from a list the editor has no copy of");
            case "ReplacePassives":
            {
                // Ref Wildheart 4 (swap written as old > new), Wildheart 6 and Ranger 6 (no swap: one empty entry),
                // Swarm 4 Bees (swap). Every ReplacePassives has the same row shape; lists not on record stay refused.
                string baseId = (s.Id ?? "").EndsWith("Replace", StringComparison.Ordinal) ? s.Id![..^"Replace".Length] : s.Id ?? "";
                string kind = "swap " + PassiveKind(baseId);
                return (kind, RecordedPassiveLists.Contains(baseId) ? null : "swapping a " + PassiveKind(baseId) + " choice (no game-made save on record shows this yet)");
            }
            case "SelectEquipment":
                // Ref Wizard Blade 2 (Bladesinger's weapon, Dagger): EquipmentSelector with the picked item name.
                return ("equipment pick (" + Spaced(s.Id ?? "") + ")", Lists.TryGetValue(s.List, out var el) && el.Kind == "equipment" ? null : "an equipment choice from a list the editor has no copy of");
            default:
                return (s.Fn, "a " + s.Fn + " choice");
        }
    }

    /// <summary>
    /// Passive picks whose records the game has been seen writing (before/after pairs for FightingStyle; game-written
    /// level records in saves for Maneuvers, Metamagic, PactBoon, WarlockInvocations; the 2027-01-01 Part B Ref
    /// pairs for the rest: Ranger 6 (Favoured Enemy, Natural Explorer), Ranger Hunter 3 and 7 (Hunter's Prey,
    /// Defensive Tactics), Ranger Swarmkeeper 3 (swarm), Wildheart 3 and 6 (Animal Heart, Aspect of the Beast) and
    /// Land Druid 3 (Circle of the Land)). Every PassiveSelector has the same row shape; lists not on record stay
    /// refused until a game-made save shows one.
    /// </summary>
    public static readonly HashSet<string> RecordedPassiveLists = new(StringComparer.Ordinal)
    {
        "FightingStyle", "Maneuvers", "Metamagic", "PactBoon", "WarlockInvocations",
        "FavoredEnemy", "NaturalExplorer", "HuntersPrey", "DefensiveTactics", "SwamkeeperSwarmPassive",
        "TotemWarriorPassive", "AspectOfTheBeast", "DruidCircleLand",
        // Ref Multi Sorcerer Draconic 1 (Red); every colour is on the same list and row shape.
        "DraconicAncestry"
    };

    public static string SpellKind(Selector s)
    {
        string name = Lists.TryGetValue(s.List, out var l) ? l.Name : "";
        string what = name.Contains("antrip", StringComparison.OrdinalIgnoreCase) || (s.Id ?? "").Contains("Cantrip", StringComparison.OrdinalIgnoreCase) ? "cantrips" : "spells";
        if ((s.Id ?? "") == "ArcaneShot") what = "Arcane Shots";
        if ((s.Id ?? "") == "FourElements") what = "Elemental Disciplines";
        if ((s.Id ?? "") == "BardMagicalSecrets") what = "Magical Secrets";
        if ((s.Id ?? "") == "MysticArcanum") what = "Mystic Arcanum";
        return what + (s.Swap > 0 ? " (swap " + s.Swap + ")" : "");
    }

    public static string PassiveKind(string id) => id switch
    {
        "FightingStyle" => "fighting style",
        "WarlockInvocations" => "Eldritch Invocations",
        "PactBoon" => "Pact Boon",
        "Metamagic" => "Metamagic",
        "Maneuvers" => "Manoeuvres",
        "FavoredEnemy" => "Favoured Enemy",
        "NaturalExplorer" => "Natural Explorer",
        "DruidCircleLand" => "Circle of the Land spells",
        "TotemWarriorPassive" => "Animal Heart",
        "AspectOfTheBeast" => "Aspect of the Beast",
        "HuntersPrey" => "Hunter's Prey",
        "DefensiveTactics" => "Defensive Tactics",
        "SwamkeeperSwarmPassive" => "Swarmkeeper swarm",
        "DraconicAncestry" => "Draconic Ancestry",
        "MAManeuvers" => "Manoeuvres",
        "WeaponMasterProficiencies" => "weapon proficiencies",
        "" => "passive",
        _ => Spaced(id)
    };

    public static string Spaced(string id) =>
        System.Text.RegularExpressions.Regex.Replace(id, "(?<=[a-z])(?=[A-Z])", " ");

    /// <summary>
    /// Base text the game stores for a selector: its selector id. A SelectSpells with only three arguments
    /// (list, count, swap) stores ' '; one with an empty selector-id argument (",,,,AlwaysPrepared" or ",,,resource")
    /// stores ''. Checked on the Ref pairs and on Warlock records (SelectSpells(list,1,2,,,resource) stores '').
    /// </summary>
    public static string BaseText(Selector s)
    {
        if (s.Id != null) return s.Id;
        return s.Fn == "SelectSpells" ? " " : "";
    }

    private static IEnumerable<LevelUpChoiceRules.ChoiceGroup> Groups(Row row, long ownerType, string ownerId, List<string> kinds, List<string> refusals)
    {
        var index = new Dictionary<string, int>();
        foreach (var s in row.Selectors)
        {
            var (kind, unsupported) = ownerType == 5 ? ClassifyFeat(s) : Classify(s);
            kinds.Add(kind);
            if (unsupported != null) { refusals.Add(unsupported); continue; }
            string k = s.Fn switch
            {
                "SelectSpells" => "Spell", "SelectPassives" or "ReplacePassives" => "Passive", "SelectSkills" => "Skill",
                "SelectEquipment" => "Equipment", "SelectAbilities" => "Ability", _ => "Expertise"
            };
            // The BaseSelector index counts selectors of one kind within the row; a passive swap and a passive pick
            // share the count (Ref Wildheart 6: swap 0, Aspect of the Beast 1).
            int i = index.TryGetValue(k, out var n) ? n : 0;
            index[k] = i + 1;
            bool anySkill = k == "Expertise" && !s.Flag.Equals("false", StringComparison.OrdinalIgnoreCase);
            string[] options = k switch
            {
                "Expertise" => anySkill ? LevelUpChoiceRules.SkillNamesInGameOrder : SkillNames(ListItems(s.List)),
                "Skill" => SkillNames(ListItems(s.List)),
                _ => ListItems(s.List)
            };
            bool swapPassive = s.Fn == "ReplacePassives";
            yield return new LevelUpChoiceRules.ChoiceGroup(k, ownerType, ownerId, i, BaseText(s), s.List, swapPassive ? 0 : s.Count, s.Swap > 0 || swapPassive, options)
            {
                SwapCount = swapPassive ? s.Count : s.Swap,
                PassiveSwap = swapPassive,
                ProficientOnly = !(k == "Expertise" && s.Flag.Equals("false", StringComparison.OrdinalIgnoreCase)),
                AllowRepeat = k == "Ability" && s.Max > 1,
                Label = kind
            };
        }
    }

    /// <summary>Skill names as the editor shows them, in the list's order ("AnimalHandling" becomes "Animal Handling").</summary>
    public static string[] SkillNames(IEnumerable<string> items) => items.Select(x =>
        LevelUpChoiceRules.SkillNamesInGameOrder.FirstOrDefault(n => n.Replace(" ", "").Equals(x.Replace(" ", ""), StringComparison.OrdinalIgnoreCase))
        ?? throw new SaveFormatException("The game data lists a skill the editor does not know (" + x + ").")).ToArray();

    private static Row? OneRow(Entry? e, int level, bool multiclass, List<string> refusals)
    {
        if (e == null) return null;
        var rows = e.Rows.Where(r => r.Level == level && r.Multiclass == multiclass).ToList();
        if (rows.Count <= 1) return rows.FirstOrDefault();
        // Several rows for one level: the game applies all of them and writes a selector that appears in more than one
        // row once. Battle Master 3 has two identical rows (game records: one set of Manoeuvres); Cleric's multiclass
        // level 1 has one row with SelectSkills + the cantrip pick and one with the cantrip pick only, and the game
        // wrote two skills and one cantrip selector (Ref Multi Cleric 1).
        var selectors = new List<Selector>();
        foreach (var r in rows)
            foreach (var s in r.Selectors)
                if (!selectors.Any(x => x.Raw == s.Raw)) selectors.Add(s);
        return new Row(level, multiclass, rows.Any(r => r.Improvement), rows[0].Uuid, selectors);
    }

    /// <summary>Builds one level of one path from the table.</summary>
    public static LevelPlan Plan(string classId, int classLevel, string subclassId, bool choosesSubclass, bool multiclass)
    {
        var cls = Class(classId);
        var kinds = new List<string>();
        var refusals = new List<string>();
        var groups = new List<LevelUpChoiceRules.ChoiceGroup>();
        if (cls == null) return new LevelPlan(classId, classLevel, subclassId, choosesSubclass, multiclass, false, groups, "the class is not in the game data", kinds);
        var classRow = OneRow(cls, classLevel, multiclass, refusals);
        if (classRow != null) groups.AddRange(Groups(classRow, 3, cls.Id, kinds, refusals));
        if (subclassId.Length > 0)
        {
            var sub = Subclass(subclassId);
            if (sub == null) refusals.Add("the subclass is not in the game data");
            else
            {
                var subRow = OneRow(sub, classLevel, false, refusals);
                if (subRow != null) groups.AddRange(Groups(subRow, 4, sub.Id, kinds, refusals));
            }
        }
        bool feat = classRow?.Improvement ?? false;
        string refusal = refusals.Count == 0 ? "" : string.Join(" and ", refusals.Distinct());
        return new LevelPlan(classId, classLevel, subclassId, choosesSubclass, multiclass, feat, groups, refusal, kinds);
    }

    /// <summary>Every level 2-12 of every class/subclass path, plus each class's multiclass level 1.</summary>
    public static IEnumerable<LevelPlan> AllLevels()
    {
        foreach (var cls in Classes)
        {
            var subs = SubclassesOf(cls.Id).ToList();
            for (int level = 2; level <= 12; level++)
            {
                if (level < cls.SubclassLevel) { yield return Plan(cls.Id, level, "", false, false); continue; }
                foreach (var sub in subs) yield return Plan(cls.Id, level, sub.Id, level == cls.SubclassLevel, false);
            }
            bool hasMcRow = cls.Rows.Any(r => r.Level == 1 && r.Multiclass);
            if (!hasMcRow)
                yield return new LevelPlan(cls.Id, 1, "", false, true, false, Array.Empty<LevelUpChoiceRules.ChoiceGroup>(), "no multiclass level in the game data", Array.Empty<string>());
            else if (cls.SubclassLevel <= 1)
            {
                // The subclass is picked on the new class's first level: class multiclass row (owner type 3, new-class
                // byte 1), then the subclass's level 1 row (owner type 4, new-class byte 0), subclass GUID on the
                // record and in the class list (Ref Multi Cleric 1, Death Domain).
                foreach (var sub in subs) yield return Plan(cls.Id, 1, sub.Id, true, true);
            }
            else yield return Plan(cls.Id, 1, "", false, true);
        }
    }
}
