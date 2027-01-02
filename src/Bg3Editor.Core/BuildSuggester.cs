using System.Text.RegularExpressions;

namespace Bg3Editor.Core;

/// <summary>
/// A pick the guide does not name, filled with a suggested choice. The preview shows it with a "suggested" tag and a
/// drop-down of the legal options, so it can be changed before anything is queued.
/// </summary>
public sealed class BuildSuggestion
{
    /// <summary>"L{level}:ASI" or "L{level}:{kind}:{group}:{slot}".</summary>
    public required string Key { get; init; }
    public required int Level { get; init; }
    public required string ClassName { get; init; }
    /// <summary>"ASI", "Skill", "Expertise", "Spell", "Passive"...</summary>
    public required string Kind { get; init; }
    public required string What { get; init; }
    public required string Chosen { get; init; }
    public required List<string> Options { get; init; }
    public required string Reason { get; init; }
    /// <summary>True when the choice came from the user's drop-down rather than the suggestion.</summary>
    public bool Overridden { get; init; }
    public string ChosenName => OptionLabel(Kind, Chosen);
    public static string OptionLabel(string kind, string option) => kind == "ASI" ? BuildSuggester.AsiLabel(option) : kind == "Feat" ? FeatNames.Display(option, null) : kind == "Subclass" ? LevelUpRules.SubclassName(option) : LevelUpChoiceRules.OptionName(option);
}

/// <summary>
/// Suggests picks a build's guide leaves unnamed, in this order: (a) the build's own stored suggestion (from the research,
/// marked suggested in builds.json), (b) what the other researched builds of the same class and subclass pick, (c) a rule
/// for the build's role (main ability, damage type, key skills, well-known strong picks). The last resort is the first
/// legal option, and the reason always says which of these chose it.
/// </summary>
public static class BuildSuggester
{
    public static readonly string[] Abilities = BuildPresetCatalog.AbilityOrder;

    private static readonly Dictionary<string, string> SkillAbility = new(StringComparer.Ordinal)
    {
        ["Athletics"] = "Strength", ["Acrobatics"] = "Dexterity", ["SleightOfHand"] = "Dexterity", ["Stealth"] = "Dexterity",
        ["Arcana"] = "Intelligence", ["History"] = "Intelligence", ["Investigation"] = "Intelligence", ["Nature"] = "Intelligence", ["Religion"] = "Intelligence",
        ["AnimalHandling"] = "Wisdom", ["Insight"] = "Wisdom", ["Medicine"] = "Wisdom", ["Perception"] = "Wisdom", ["Survival"] = "Wisdom",
        ["Deception"] = "Charisma", ["Intimidation"] = "Charisma", ["Performance"] = "Charisma", ["Persuasion"] = "Charisma",
    };

    private static readonly string[] SkillPriority = { "Perception", "Stealth", "Athletics", "Persuasion", "Insight", "SleightOfHand", "Acrobatics", "Arcana", "Intimidation", "Deception", "Investigation", "Survival", "Medicine", "Religion", "Nature", "History", "AnimalHandling", "Performance" };

    /// <summary>Well-known strong picks from the researched guides and tier lists, best first (spells, cantrips, Metamagic, invocations, manoeuvres...).</summary>
    private static readonly string[] Preferred =
    {
        // cantrips
        "Eldritch Blast", "Toll the Dead", "Fire Bolt", "Ray of Frost", "Shocking Grasp", "Guidance", "Sacred Flame", "Produce Flame", "Thorn Whip", "Shillelagh", "Booming Blade", "Bone Chill", "Vicious Mockery", "Minor Illusion", "Mage Hand", "Light", "Friends", "Thaumaturgy", "Resistance", "Poison Spray", "Acid Splash", "Dancing Lights", "True Strike", "Blade Ward",
        // level 1
        "Magic Missile", "Shield", "Bless", "Healing Word", "Hex", "Hunter's Mark", "Sleep", "Chromatic Orb", "Command", "Guiding Bolt", "Armour of Agathys", "Longstrider", "Faerie Fire", "Ensnaring Strike", "Entangle", "Thunderwave", "Dissonant Whispers", "Tasha's Hideous Laughter", "Burning Hands", "Shield of Faith", "Cure Wounds", "Goodberry", "Hail of Thorns", "Searing Smite", "Thunderous Smite", "Wrathful Smite", "Divine Favour", "Heroism", "Feather Fall", "Find Familiar", "False Life", "Expeditious Retreat", "Protection from Evil and Good", "Grease", "Fog Cloud", "Witch Bolt", "Ray of Sickness", "Inflict Wounds", "Sanctuary", "Hellish Rebuke", "Arms of Hadar", "Charm Person", "Disguise Self", "Colour Spray", "Enhance Leap", "Speak with Animals", "Animal Friendship",
        // level 2
        "Misty Step", "Hold Person", "Scorching Ray", "Spiritual Weapon", "Aid", "Shatter", "Mirror Image", "Darkness", "Cloud of Daggers", "Moonbeam", "Spike Growth", "Pass Without Trace", "Silence", "Invisibility", "Blindness", "Enhance Ability", "Heat Metal", "Barkskin", "Web", "Lesser Restoration", "Flaming Sphere", "Crown of Madness", "Blur", "Magic Weapon", "Warding Bond", "Prayer of Healing", "Ray of Enfeeblement", "Melf's Acid Arrow", "Branding Smite", "Phantasmal Force", "See Invisibility", "Detect Thoughts", "Calm Emotions", "Enlarge/Reduce", "Darkvision", "Knock", "Arcane Lock", "Protection from Poison",
        // level 3
        "Haste", "Fireball", "Counterspell", "Hunger of Hadar", "Spirit Guardians", "Lightning Bolt", "Hypnotic Pattern", "Call Lightning", "Conjure Barrage", "Revivify", "Mass Healing Word", "Glyph of Warding", "Sleet Storm", "Slow", "Fear", "Vampiric Touch", "Animate Dead", "Lightning Arrow", "Blink", "Stinking Cloud", "Bestow Curse", "Plant Growth", "Protection from Energy", "Elemental Weapon", "Crusader's Mantle", "Beacon of Hope", "Remove Curse", "Gaseous Form", "Daylight", "Wind Wall", "Feign Death", "Speak with Dead",
        // level 4
        "Greater Invisibility", "Banishment", "Polymorph", "Wall of Fire", "Dimension Door", "Ice Storm", "Freedom of Movement", "Blight", "Confusion", "Stoneskin", "Guardian of Faith", "Death Ward", "Evard's Black Tentacles", "Fire Shield", "Phantasmal Killer", "Otiluke's Resilient Sphere", "Conjure Woodland Beings", "Grasping Vine", "Staggering Smite", "Conjure Minor Elementals", "Dominate Beast",
        // level 5
        "Cone of Cold", "Hold Monster", "Destructive Wave", "Dominate Person", "Insect Plague", "Mass Cure Wounds", "Wall of Stone", "Banishing Smite", "Flame Strike", "Bigby's Hand", "Cloudkill", "Conjure Elemental", "Greater Restoration", "Contagion", "Telekinesis", "Seeming", "Planar Binding",
        // level 6
        "Chain Lightning", "Disintegrate", "Globe of Invulnerability", "Sunbeam", "Heal", "Blade Barrier", "Otto's Irresistible Dance", "Circle of Death", "Arcane Gate", "Harm", "Heroes' Feast", "Wall of Thorns", "Create Undead", "Eyebite", "Freezing Sphere", "Flesh to Stone", "Tenser's Transformation", "Wind Walk", "Planar Ally",
        // Metamagic
        "Twinned Spell", "Quickened Spell", "Heightened Spell", "Distant Spell", "Extended Spell", "Careful Spell", "Subtle Spell",
        "Twinned", "Quickened", "Heightened", "Distant", "Extended", "Careful", "Subtle",
        // Arcane Archer shots, Four Elements disciplines, Bladesinging weapon (finesse, best damage first)
        "Bursting Arrow", "Banishing Arrow", "Shadow Arrow", "Seeking Arrow", "Grasping Arrow", "Piercing Arrow", "Enfeebling Arrow", "Beguiling Arrow",
        "Fangs of the Fire Snake", "Fist of Unbroken Air", "Water Whip", "Shape of the Flowing River", "Sweeping Cinder Strike", "Touch of the Storm",
        "Rapier", "Scimitar", "Longsword", "Shortsword",
        // Eldritch invocations
        "Agonising Blast", "Repelling Blast", "Devil's Sight", "Thirsting Blade", "Lifedrinker", "Armour of Shadows", "One with Shadows", "Mask of Many Faces", "Fiendish Vigour", "Beguiling Influence", "Book of Ancient Secrets", "Misty Visions", "Sign of Ill Omen", "Minions of Chaos", "Mire the Mind", "Dreadful Word", "Sculptor of Flesh", "Beast Speech", "Eldritch Sight",
        // Battle Master manoeuvres
        "Precision Attack", "Riposte", "Trip Attack", "Menacing Attack", "Pushing Attack", "Disarming Attack", "Goading Attack", "Sweeping Attack", "Feinting Attack", "Commander's Strike", "Distracting Strike", "Lunging Attack", "Evasive Footwork", "Manoeuvring Attack", "Rally",
        // Ranger
        "Bounty Hunter", "Mage Breaker", "Ranger Knight", "Sanctified Stalker", "Keeper of the Veil", "Wasteland Wanderer: Cold", "Wasteland Wanderer: Fire", "Urban Tracker", "Beast Tamer", "Colossus Slayer", "Giant Killer", "Horde Breaker", "Multiattack Defence", "Escape the Horde", "Defence",
    };

    private static readonly Dictionary<string, int> PreferredRank = Preferred.Select((p, i) => (Key(p), i)).GroupBy(x => x.Item1).ToDictionary(g => g.Key, g => g.First().i);

    private static readonly (string Word, string[] Hints)[] DamageHints =
    {
        ("fire", new[] { "fire", "flame", "burning", "scorching", "heat", "searing", "hellish", "sunbeam", "firebolt" }),
        ("frost", new[] { "frost", "cold", "ice", "sleet", "freezing", "chill", "snow" }),
        ("cold", new[] { "frost", "cold", "ice", "sleet", "freezing", "chill", "snow" }),
        ("storm", new[] { "lightning", "thunder", "shocking", "storm", "witch", "shatter" }),
        ("lightning", new[] { "lightning", "thunder", "shocking", "storm", "witch" }),
        ("thunder", new[] { "thunder", "shatter", "booming", "lightning" }),
        ("necro", new[] { "toll", "chill", "blight", "vampiric", "inflict", "circle of death", "animate", "ray of sickness", "harm" }),
        ("death", new[] { "toll", "chill", "blight", "vampiric", "inflict", "circle of death", "animate", "harm" }),
        ("psychic", new[] { "dissonant", "mockery", "phantasmal", "psychic", "mind" }),
        ("radiant", new[] { "sacred", "guiding", "spirit", "radiant", "sunbeam", "daylight", "flame strike", "dawn" }),
        ("light", new[] { "sacred", "guiding", "spirit", "radiant", "sunbeam", "daylight", "flame strike", "fire" }),
        ("eldritch", new[] { "eldritch", "hex", "agonising", "repelling" }),
        ("blast", new[] { "eldritch", "agonising", "repelling" }),
        ("missile", new[] { "magic missile" }),
        ("archer", new[] { "hunter's mark", "hail of thorns", "ensnaring", "conjure barrage", "lightning arrow", "archery" }),
        ("crossbow", new[] { "hunter's mark", "hail of thorns", "archery" }),
        ("thrower", new[] { "enlarge", "haste", "hunter's mark" }),
        ("tank", new[] { "shield", "armour", "defence", "heavy" }),
        ("heal", new[] { "heal", "cure", "aid", "mass", "prayer", "revivify" }),
        ("hexblade", new[] { "pact of the blade", "blade" }), ("bladelock", new[] { "pact of the blade", "blade" }), ("tomelock", new[] { "pact of the tome" }), ("chain", new[] { "pact of the chain" }),
        ("tiger", new[] { "tiger" }), ("bear", new[] { "bear" }), ("wolf", new[] { "wolf" }), ("eagle", new[] { "eagle" }), ("elk", new[] { "elk" }),
        ("snow", new[] { "arctic", "frost", "ice", "sleet" }), ("arctic", new[] { "arctic" }),
    };

    internal static string Key(string s)
    {
        string c = new string((s ?? "").Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
        foreach (var (uk, us) in new[] { ("defence", "defense"), ("armour", "armor"), ("agonising", "agonizing"), ("vigour", "vigor"), ("favour", "favor"), ("colour", "color"), ("manoeuvring", "maneuvering"), ("fightingstyle", "") })
            c = c.Replace(uk, us);
        return c;
    }

    private static IEnumerable<string> OptionKeys(string id)
    {
        yield return Key(id);
        if (id.Contains('_')) yield return Key(id[(id.IndexOf('_') + 1)..]);
        string n = LevelUpChoiceRules.OptionName(id);
        yield return Key(n);
        int colon = n.IndexOf(':');
        if (colon > 0) yield return Key(n[(colon + 1)..]);
        // Class copies and numbered copies of the same pick ("Target_HoldPerson_Monk", "Land_Arctic_2").
        string stripped = System.Text.RegularExpressions.Regex.Replace(id, "_(Monk|Ranger|Paladin|Warlock|Sorcerer|Wizard|Cleric|Druid|Bard|Fighter|Rogue|Barbarian|\\d+)$", "");
        if (stripped != id)
        {
            yield return Key(stripped);
            if (stripped.Contains('_')) yield return Key(stripped[(stripped.IndexOf('_') + 1)..]);
        }
        if (id.StartsWith("WPN_", StringComparison.Ordinal)) yield return Key(id[4..]);
        if (id.Contains("ArcaneShot_")) yield return Key(id[(id.IndexOf("ArcaneShot_") + 11)..]);
    }

    // ---- consensus index over the researched builds (named picks only, never other suggestions) ----

    private sealed record Vote(string BuildId, string ClassId, string? SubclassId, string Kind);

    private static readonly Lazy<Dictionary<string, List<Vote>>> Votes = new(() =>
    {
        var map = new Dictionary<string, List<Vote>>(StringComparer.Ordinal);
        void Add(string key, Vote v) { if (key.Length == 0) return; if (!map.TryGetValue(key, out var l)) map[key] = l = new(); l.Add(v); }
        foreach (var b in BuildPresetCatalog.All)
        {
            foreach (var l in b.Levels)
            {
                string? sub = b.Subclasses.Values.FirstOrDefault(s => LevelUpTable.Subclass(s.Id)?.Parent?.Equals(l.ClassId, StringComparison.OrdinalIgnoreCase) == true)?.Id;
                foreach (var p in l.Picks.Where(p => !p.Suggested))
                {
                    var v = new Vote(b.Id, l.ClassId, sub, "pick");
                    Add(Key(p.Name), v);
                    if (p.Id.Length > 0) { Add(Key(p.Id), v); if (p.Id.Contains('_')) Add(Key(p.Id[(p.Id.IndexOf('_') + 1)..]), v); }
                }
                if (l.Feat?.Id == LevelUpRules.AbilityImprovementFeat && l.Abilities.Count == 2)
                    Add("asi:" + string.Join("|", l.Abilities), new Vote(b.Id, l.ClassId, sub, "asi"));
            }
            foreach (var cls in b.ClassSplit)
            {
                var classId = b.Levels.FirstOrDefault(l => l.Class == cls.Class)?.ClassId ?? "";
                string? sub = b.Subclasses.TryGetValue(cls.Class, out var s) ? s.Id : null;
                foreach (var sk in b.Skills) Add("skill:" + Key(sk), new Vote(b.Id, classId, sub, "skill"));
                foreach (var sk in b.Expertise) Add("expertise:" + Key(sk), new Vote(b.Id, classId, sub, "expertise"));
            }
        }
        return map;
    });

    /// <summary>(votes, builds) for an option among other builds of the same class: 3 per build with the same subclass, 1 otherwise.</summary>
    private static (int Score, int Builds, bool SameSub) Consensus(BuildPreset self, string classId, string? subclassId, IEnumerable<string> keys)
    {
        var seen = new Dictionary<string, int>();
        bool sameSub = false;
        foreach (var k in keys.Distinct())
            if (Votes.Value.TryGetValue(k, out var list))
                foreach (var v in list)
                {
                    if (v.BuildId == self.Id || !v.ClassId.Equals(classId, StringComparison.OrdinalIgnoreCase)) continue;
                    int w = subclassId != null && v.SubclassId != null && v.SubclassId.Equals(subclassId, StringComparison.OrdinalIgnoreCase) ? 3 : 1;
                    if (w == 3) sameSub = true;
                    seen[v.BuildId] = Math.Max(seen.GetValueOrDefault(v.BuildId), w);
                }
        return (seen.Values.Sum(), seen.Count, sameSub);
    }

    /// <summary>The build's abilities from best to worst (starting scores; ties by the class's usual main ability).</summary>
    public static List<string> AbilityRanking(BuildPreset b)
    {
        var start = b.StartingScores;
        return Abilities.Select((a, i) => (a, v: start[i], i)).OrderByDescending(x => x.v).ThenBy(x => x.i).Select(x => x.a).ToList();
    }

    private static string Subclass(BuildPreset b, string classId) =>
        b.Subclasses.Values.FirstOrDefault(s => LevelUpTable.Subclass(s.Id)?.Parent?.Equals(classId, StringComparison.OrdinalIgnoreCase) == true)?.Id ?? "";

    private static List<string> RoleHints(BuildPreset b)
    {
        string text = (b.Name + " " + b.Description + " " + b.Id).ToLowerInvariant();
        return DamageHints.Where(h => text.Contains(h.Word)).SelectMany(h => h.Hints).Distinct().ToList();
    }

    /// <summary>Chooses one option for an unnamed pick and says why.</summary>
    public static (string Option, string Reason) Pick(BuildPreset b, string classId, string kind, string groupWhat, IReadOnlyList<string> legal, IReadOnlyList<BuildPresetPick> stored)
    {
        // (a) the build's own stored suggestion for this level
        foreach (var p in stored)
        {
            var id = BuildPlanner.Match(legal, p);
            if (id != null) return (id, p.Reason.Length > 0 ? p.Reason : "suggested for this build");
        }
        string? sub = Subclass(b, classId) is { Length: > 0 } s ? s : null;
        string cls = LevelUpRules.ClassName(classId);
        var ranking = AbilityRanking(b);
        var hints = RoleHints(b);
        string gearText = string.Join(" ", b.GearSets.SelectMany(g => g.Items).Select(i => i.GameName + " " + i.Stats)).ToLowerInvariant();
        var scored = new List<(string Id, double Score, string Why)>();
        int order = 0;
        foreach (var id in legal)
        {
            order++;
            double score = 0;
            string why = "";
            IEnumerable<string> keys;
            if (kind == "Skill" || kind == "Expertise")
            {
                keys = new[] { (kind == "Skill" ? "skill:" : "expertise:") + Key(id), "skill:" + Key(id) };
                var (c, n, same) = Consensus(b, classId, sub, keys);
                if (c > 0) { score += c * 10; why = "picked by " + n + " other researched " + cls + " build" + (n == 1 ? "" : "s") + (same ? " (including the same subclass)" : ""); }
                string abil = SkillAbility.GetValueOrDefault(id, "");
                int ar = ranking.IndexOf(abil);
                if (ar is 0 or 1) { score += ar == 0 ? 8 : 5; if (why.Length == 0) why = "a " + abil + " skill, one of the build's key abilities"; }
                if (b.Skills.Any(x => Key(x) == Key(id))) { score += 20; why = "one of the build's skills"; }
                int pr = Array.IndexOf(SkillPriority, id);
                score += pr >= 0 ? (18 - pr) * 0.2 : 0;
                if (why.Length == 0) why = "a generally useful skill";
            }
            else
            {
                keys = OptionKeys(id).ToList();
                var (c, n, same) = Consensus(b, classId, sub, keys);
                if (c > 0) { score += c * 10; why = "picked by " + n + " other researched " + cls + " build" + (n == 1 ? "" : "s") + (same ? " (including the same subclass)" : ""); }
                string name = LevelUpChoiceRules.OptionName(id).ToLowerInvariant();
                string bare = name.Contains(':') ? name[(name.IndexOf(':') + 1)..].Trim() : name;
                if (groupWhat.Contains("weapon", StringComparison.OrdinalIgnoreCase) && bare.Length >= 4 && gearText.Contains(bare)) { score += 7; if (why.Length == 0) why = "matches a weapon in the build's gear"; }
                if (name.Contains("pact of the") && hints.Any(h => h.StartsWith("pact of the") && name.Contains(h))) { score += 50; why = "the pact the build is named for"; }
                else if (hints.Any(h => name.Contains(h))) { score += 12; if (why.Length == 0) why = "fits the build's role and damage type"; }
                int rank = keys.Select(k => PreferredRank.TryGetValue(k, out var r) ? r : int.MaxValue).Min();
                if (rank != int.MaxValue) { score += 5 - Math.Min(4.9, rank / 60.0); if (why.Length == 0) why = "a widely recommended pick for this level"; }
                if (why.Length == 0) why = "the first option the level offers (no source or rule prefers another)";
            }
            score -= order * 0.0001;
            scored.Add((id, score, why));
        }
        var best = scored.OrderByDescending(x => x.Score).First();
        return (best.Id, best.Why);
    }

    // ---- Ability Improvement ----

    public static string AsiLabel(string option)
    {
        var parts = option.Split('|');
        return parts.Length == 2 && parts[0] == parts[1] ? parts[0] + " +2" : string.Join(", ", parts.Select(p => p + " +1"));
    }

    /// <summary>Every legal +2 or +1/+1 split under the cap of 20, given the scores before this level.</summary>
    public static List<string> AsiOptions(int[] scores)
    {
        var list = new List<string>();
        for (int i = 0; i < 6; i++)
            for (int j = i; j < 6; j++)
            {
                if (i == j ? scores[i] + 2 > 20 : scores[i] + 1 > 20 || scores[j] + 1 > 20) continue;
                list.Add(Abilities[i] + "|" + Abilities[j]);
            }
        return list;
    }

    public static (string Option, string Reason) Asi(BuildPreset b, string classId, int[] scores, IReadOnlyList<string> legal, IReadOnlyList<string> stored, string storedReason)
    {
        if (stored.Count == 2)
        {
            string s = string.Join("|", stored.OrderBy(a => Array.IndexOf(Abilities, a)));
            if (legal.Contains(s)) return (s, storedReason.Length > 0 ? storedReason : "suggested for this build");
        }
        var ranking = AbilityRanking(b);
        string main = ranking[0];
        int mi = Array.IndexOf(Abilities, main);
        string second = ranking.Skip(1).FirstOrDefault(a => a is "Constitution" or "Dexterity" or "Strength" && a != main) ?? ranking[1];
        string Pair(string x, string y) => string.Join("|", new[] { x, y }.OrderBy(a => Array.IndexOf(Abilities, a)));
        var tries = new List<(string Opt, string Why)>
        {
            (Pair(main, main), main + " +2: the build's main ability"),
            (Pair(main, second), main + " +1 to reach 20, and " + second + " +1"),
        };
        if (scores[mi] % 2 == 1) tries.Reverse();
        tries.Add((Pair(second, second), main + " is already at 20, so " + second + " +2"));
        tries.Add((Pair(second, "Constitution" == second ? "Dexterity" : "Constitution"), main + " is already at 20"));
        foreach (var (opt, why) in tries)
            if (legal.Contains(opt)) return (opt, why);
        return (legal[0], "the first legal split");
    }
}
