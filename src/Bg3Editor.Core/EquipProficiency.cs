namespace Bg3Editor.Core;

/// <summary>A class the character has, as the save summary lists it (first entry = starting class).</summary>
public sealed record CharacterClass(string Main, string Sub);

/// <summary>
/// Works out whether a character is proficient with an armour, shield or weapon, from the classes,
/// subclasses, race and feats the save lists. Base-game rules only. When something cannot be known
/// (no class list, an unknown race, Weapon Master's chosen weapons, multiclass order), it says so
/// instead of guessing. It only ever warns.
/// </summary>
public static class EquipProficiency
{
    private static readonly string[] Simple = { "SimpleWeapons" };
    private static readonly Dictionary<string, string[]> StartingClass = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Barbarian"] = new[] { "LightArmor", "MediumArmor", "Shields", "SimpleWeapons", "MartialWeapons" },
        ["Bard"] = new[] { "LightArmor", "SimpleWeapons", "HandCrossbows", "Longswords", "Rapiers", "Shortswords" },
        ["Cleric"] = new[] { "LightArmor", "MediumArmor", "Shields", "SimpleWeapons" },
        ["Druid"] = new[] { "LightArmor", "MediumArmor", "Shields", "Clubs", "Daggers", "Javelins", "Maces", "Quarterstaffs", "Scimitars", "Sickles", "Spears" },
        ["Fighter"] = new[] { "LightArmor", "MediumArmor", "HeavyArmor", "Shields", "SimpleWeapons", "MartialWeapons" },
        ["Monk"] = new[] { "SimpleWeapons", "Shortswords" },
        ["Paladin"] = new[] { "LightArmor", "MediumArmor", "HeavyArmor", "Shields", "SimpleWeapons", "MartialWeapons" },
        ["Ranger"] = new[] { "LightArmor", "MediumArmor", "Shields", "SimpleWeapons", "MartialWeapons" },
        ["Rogue"] = new[] { "LightArmor", "SimpleWeapons", "HandCrossbows", "Longswords", "Rapiers", "Shortswords" },
        ["Sorcerer"] = new[] { "Daggers", "Quarterstaffs", "LightCrossbows" },
        ["Warlock"] = new[] { "LightArmor", "SimpleWeapons" },
        ["Wizard"] = new[] { "Daggers", "Quarterstaffs", "LightCrossbows" },
    };
    // What a class adds when it is taken as a second or later class (multiclassing rules).
    private static readonly Dictionary<string, string[]> LaterClass = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Barbarian"] = new[] { "Shields", "SimpleWeapons", "MartialWeapons" },
        ["Bard"] = new[] { "LightArmor" },
        ["Cleric"] = new[] { "LightArmor", "MediumArmor", "Shields" },
        ["Druid"] = new[] { "LightArmor", "MediumArmor", "Shields" },
        ["Fighter"] = new[] { "LightArmor", "MediumArmor", "Shields", "SimpleWeapons", "MartialWeapons" },
        ["Monk"] = new[] { "SimpleWeapons", "Shortswords" },
        ["Paladin"] = new[] { "LightArmor", "MediumArmor", "Shields", "SimpleWeapons", "MartialWeapons" },
        ["Ranger"] = new[] { "LightArmor", "MediumArmor", "Shields", "SimpleWeapons", "MartialWeapons" },
        ["Rogue"] = new[] { "LightArmor" },
        ["Sorcerer"] = Array.Empty<string>(),
        ["Warlock"] = new[] { "LightArmor", "SimpleWeapons" },
        ["Wizard"] = Array.Empty<string>(),
    };

    private static IEnumerable<string> Subclass(string main, string sub)
    {
        string s = (sub ?? "").Replace(" ", "");
        bool Is(string x) => s.Contains(x, StringComparison.OrdinalIgnoreCase);
        if (main.Equals("Cleric", StringComparison.OrdinalIgnoreCase))
        {
            if (Is("Life") || Is("Nature")) return new[] { "HeavyArmor" };
            if (Is("Tempest") || Is("WarDomain") || s.Equals("War", StringComparison.OrdinalIgnoreCase)) return new[] { "HeavyArmor", "MartialWeapons" };
        }
        if (main.Equals("Bard", StringComparison.OrdinalIgnoreCase))
        {
            if (Is("Valour") || Is("Valor")) return new[] { "MediumArmor", "Shields", "MartialWeapons" };
            if (Is("Swords")) return new[] { "MediumArmor", "Scimitars" };
        }
        if (main.Equals("Warlock", StringComparison.OrdinalIgnoreCase) && Is("Hexblade")) return new[] { "MediumArmor", "Shields", "MartialWeapons" };
        if (main.Equals("Wizard", StringComparison.OrdinalIgnoreCase) && Is("Bladesing")) return new[] { "LightArmor" };
        return Array.Empty<string>();
    }

    /// <summary>Race proficiencies, or null when the race is not one the editor knows.</summary>
    private static string[]? Race(string race)
    {
        string r = (race ?? "").Replace(" ", "").Replace("-", "");
        if (r.Length == 0) return null;
        bool Starts(string x) => r.StartsWith(x, StringComparison.OrdinalIgnoreCase);
        if (Starts("Githyanki")) return new[] { "LightArmor", "MediumArmor", "Shortswords", "Longswords", "Greatswords" };
        if (Starts("HalfElf") || Starts("Human")) return new[] { "LightArmor", "Shields", "Spears", "Pikes", "Halberds", "Glaives" };
        if (Starts("Drow")) return new[] { "Rapiers", "Shortswords", "HandCrossbows" };
        if (Starts("Elf")) return new[] { "Longswords", "Shortswords", "Shortbows", "Longbows" };
        if (Starts("Dwarf"))
        {
            var d = new List<string> { "Battleaxes", "Handaxes", "LightHammers", "Warhammers" };
            if (r.Contains("Shield", StringComparison.OrdinalIgnoreCase)) d.AddRange(new[] { "LightArmor", "MediumArmor" });
            return d.ToArray();
        }
        if (Starts("Duergar")) return new[] { "Battleaxes", "Handaxes", "LightHammers", "Warhammers" };
        if (Starts("Tiefling") || Starts("Halfling") || Starts("Gnome") || Starts("Dragonborn") || Starts("HalfOrc") || Starts("Orc"))
            return Array.Empty<string>();
        return null;
    }

    public sealed record Result(bool? Proficient, string Group, string Message);

    /// <summary>
    /// Checks one item. Returns null when no proficiency is needed or the character is proficient.
    /// otherGrants are proficiencies granted by other items the character will be wearing.
    /// </summary>
    public static Result? Check(string character, string race, IReadOnlyList<CharacterClass> classes, IReadOnlyCollection<string> feats,
        EquipItemInfo info, string itemName, IEnumerable<string>? otherGrants = null)
    {
        if (info.SelfProficient) return null;
        bool armour = !info.IsWeapon;
        var needed = armour
            ? info.Proficiency.Where(p => p is "LightArmor" or "MediumArmor" or "HeavyArmor" or "Shields").ToList()
            : info.Proficiency.ToList();
        if (needed.Count == 0) return null;
        string what = Describe(needed, info);

        var have = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var unsure = new List<string>();
        foreach (var g in otherGrants ?? Array.Empty<string>()) have.Add(g);
        foreach (var g in info.GrantsProficiency) have.Add(g);
        foreach (var f in feats)
        {
            string n = f.Replace(" ", "");
            if (n.StartsWith("LightlyArmo", StringComparison.OrdinalIgnoreCase)) have.Add("LightArmor");
            if (n.StartsWith("ModeratelyArmo", StringComparison.OrdinalIgnoreCase)) { have.Add("MediumArmor"); have.Add("Shields"); }
            if (n.StartsWith("HeavilyArmo", StringComparison.OrdinalIgnoreCase)) have.Add("HeavyArmor");
            if (n.StartsWith("WeaponMaster", StringComparison.OrdinalIgnoreCase) && !armour) unsure.Add("the weapons picked for Weapon Master are not stored in a way the editor reads");
        }
        if (classes.Count == 0)
            unsure.Add("the save lists no class for " + character + " (only the active party's classes are stored)");
        bool knownClasses = true;
        for (int i = 0; i < classes.Count; i++)
        {
            var c = classes[i];
            if (!StartingClass.ContainsKey(c.Main)) { knownClasses = false; unsure.Add(c.Main + " is not a base-game class the editor knows"); continue; }
            foreach (var g in i == 0 ? StartingClass[c.Main] : LaterClass[c.Main]) have.Add(g);
            foreach (var g in Subclass(c.Main, c.Sub)) have.Add(g);
            if (i > 0 && StartingClass[c.Main].Any(g => needed.Contains(g, StringComparer.OrdinalIgnoreCase)) && !LaterClass[c.Main].Any(g => needed.Contains(g, StringComparer.OrdinalIgnoreCase)))
                unsure.Add(character + "'s " + c.Main + " class gives it only as a starting class, and the save's class order is taken as the order they were taken");
        }
        var raceProf = Race(race);
        if (raceProf == null) unsure.Add("the race \"" + race + "\" is not one the editor knows");
        else foreach (var g in raceProf) have.Add(g);

        if (needed.Any(have.Contains)) return null;
        if (unsure.Count > 0 || !knownClasses)
            return new Result(null, needed[0], "Couldn't tell whether " + character + " is proficient with " + what + " (" + itemName + "): " + string.Join("; ", unsure.Distinct()) + ". Check the item's tooltip in game.");
        string effect = armour
            ? "so while wearing " + itemName + " " + character + " can't cast spells and has disadvantage on Strength and Dexterity attack rolls, ability checks and saving throws"
            : "so attacks with " + itemName + " don't add " + character + "'s proficiency bonus";
        return new Result(false, needed[0], character + " isn't proficient with " + what + ", " + effect + ". It is still equipped; you can swap it in game.");
    }

    private static string Describe(List<string> needed, EquipItemInfo info)
    {
        string first = needed[0];
        string text = first switch
        {
            "HeavyArmor" => "heavy armour",
            "MediumArmor" => "medium armour",
            "LightArmor" => "light armour",
            "Shields" => "shields",
            _ => System.Text.RegularExpressions.Regex.Replace(first, "(?<!^)([A-Z])", " $1").ToLowerInvariant()
        };
        if (info.IsWeapon && needed.Count > 1)
        {
            string second = System.Text.RegularExpressions.Regex.Replace(needed[1], "(?<!^)([A-Z])", " $1").ToLowerInvariant();
            text += " (" + second + ")";
        }
        return text;
    }
}
