namespace Bg3Editor.Core;

public enum RacialTraitKind
{
    /// <summary>A passive in the game's Passive stats. Given the same way the game's console grant (Osi.AddPassive) stores it.</summary>
    Passive,
    /// <summary>A racial spell. The game keeps it in the spell book it builds from the race; the editor does not add spells.</summary>
    Spell,
    /// <summary>A racial feature that is not a passive (a race boost or a choice made at character creation).</summary>
    Feature
}

public sealed class RacialTrait
{
    /// <summary>The passive ID for passives; the spell ID when known for spells; empty for features.</summary>
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Description { get; init; }
    public required RacialTraitKind Kind { get; init; }
    /// <summary>Picker group, such as "Dwarf".</summary>
    public required string Group { get; init; }
    /// <summary>Which races and subraces get it, in words, for the picker.</summary>
    public required string GivenTo { get; init; }
    /// <summary>Race keys (see <see cref="RaceInfo"/>) whose characters already get it from their race.</summary>
    public string[] RaceKeys { get; init; } = Array.Empty<string>();
    /// <summary>Character level the race gets it at (spells), 0 when from level 1.</summary>
    public int Level { get; init; }
    /// <summary>Extra plain-English warning shown before saving.</summary>
    public string Warning { get; init; } = "";
    /// <summary>Why it cannot be added. Empty for passives the editor can add.</summary>
    public string RefuseReason { get; init; } = "";
    public bool CanAdd => Kind == RacialTraitKind.Passive && RefuseReason.Length == 0;
}

/// <summary>A character's race as far as the save shows it.</summary>
public sealed class RaceInfo
{
    /// <summary>Race family key such as "Dwarf", or "" when unknown.</summary>
    public string Family { get; init; } = "";
    /// <summary>Subrace key such as "Dwarf.Duergar", or "" when the subrace is unknown.</summary>
    public string Subrace { get; init; } = "";
    /// <summary>Readable race, such as "Duergar" or "Half-Elf (subrace unknown)".</summary>
    public string Display { get; init; } = "";
    public bool Known => Family.Length > 0;
    public bool SubraceKnown => Subrace.Length > 0;
}

/// <summary>
/// Racial traits that can be given without changing race or appearance.
///
/// Evidence (BG3 Patch 8 saves): a character's own racial passives, racial proficiencies and racial
/// spells are not stored as separate records. The save keeps only the race (RaceComponent) and the
/// game rebuilds the traits from the race when it loads. A console grant (Osi.AddPassive) adds one
/// text row to game.passives.v0.ScriptPassivesComponent and nothing else, and those rows survive
/// reloads. Racial weapon and armour proficiencies are passives with Proficiency boosts, so they go
/// the same way. Skill proficiencies, speed and hit-point bonuses are race boosts, not passives, and
/// racial spells live in the spell book, so those are listed but refused.
///
/// Names and IDs come from bg3.wiki's passive data (uid field) and the spell IDs seen in real saves.
/// When the game is installed, <see cref="GameFeatCatalog"/> supplies the in-game names and the
/// editor refuses a passive the game data does not contain.
/// </summary>
public static class RacialTraitCatalog
{
    public const string GeneralNote = "Only the trait is added. The character's race, looks, voice, dialogue and racial reactions stay the same. The trait is stored the same way the game stores a console-granted passive, and the game rebuilds it each time the save loads.";

    public static readonly string[] GroupOrder =
    {
        "Several races", "Human", "Elf", "Drow", "Half-Orc", "Halfling", "Dwarf", "Gnome", "Tiefling", "Githyanki", "Dragonborn"
    };

    private const string SpellRefuse = "Racial spells are kept in the spell book the game builds from the race, not in the passive list. The editor does not add spells yet, because there is no game-made example of an added racial spell to copy. Nothing is written for it.";
    private const string BoostRefuse = "This comes from the race itself, not from a passive the game can grant on its own. The game rebuilds it from the character's race every time the save loads, so it cannot be given separately.";
    private const string ChoiceRefuse = "This is a choice made at character creation, not a passive, so it cannot be given separately.";

    private static RacialTrait P(string group, string id, string name, string description, string givenTo, string[] races, string warning = "") => new()
    {
        Id = id, Name = name, Description = description, Kind = RacialTraitKind.Passive, Group = group, GivenTo = givenTo, RaceKeys = races, Warning = warning
    };

    private static RacialTrait S(string group, string id, string name, string description, string givenTo, string[] races, int level = 0) => new()
    {
        Id = id, Name = name, Description = description, Kind = RacialTraitKind.Spell, Group = group, GivenTo = givenTo, RaceKeys = races, Level = level, RefuseReason = SpellRefuse
    };

    private static RacialTrait F(string group, string name, string description, string givenTo, string[] races, string reason = BoostRefuse) => new()
    {
        Id = "", Name = name, Description = description, Kind = RacialTraitKind.Feature, Group = group, GivenTo = givenTo, RaceKeys = races, RefuseReason = reason
    };

    private static readonly string[] DarkvisionRaces =
    {
        "Elf", "HalfElf", "HalfOrc", "Tiefling", "Dwarf", "Gnome.Forest", "Gnome.Rock"
    };

    private const string NotRace = "Characters of another race don't get this trait's race-specific dialogue or reactions.";

    public static readonly RacialTrait[] All =
    {
        // Human
        P("Human", "HumanMilitia", "Civil Militia", "Proficiency with spears, pikes, halberds and glaives, light armour and shields.", "Human, Half-Elf", new[] { "Human", "HalfElf" }),
        P("Human", "HumanVersatility", "Human Versatility", "Carrying capacity increased by a quarter.", "Human", new[] { "Human" },
            "The extra skill proficiency humans get is picked at character creation and is not part of this passive, so adding it here gives the carrying-capacity part only."),
        F("Human", "Human skill choice", "One extra skill proficiency.", "Human", new[] { "Human" }, ChoiceRefuse),

        // Elf
        P("Several races", "FeyAncestry", "Fey Ancestry", "Advantage on saving throws against being charmed, and magic can't put you to sleep.", "Elf, Drow, Half-Elf", new[] { "Elf", "Drow", "HalfElf" }),
        P("Elf", "Elf_WeaponTraining", "Elven Weapon Training", "Proficiency with longswords, shortswords, longbows and shortbows.", "Elf", new[] { "Elf" }),
        F("Elf", "Keen Senses", "Proficiency in Perception.", "Elf, Drow", new[] { "Elf", "Drow" }),
        F("Elf", "Fleet of Foot", "Movement speed increased by 1.5 m.", "Wood Elf, Wood Half-Elf", new[] { "Elf.Wood", "HalfElf.Wood" }),
        F("Elf", "Mask of the Wild", "Proficiency in Stealth.", "Wood Elf, Wood Half-Elf", new[] { "Elf.Wood", "HalfElf.Wood" }),
        F("Elf", "High Elf cantrip", "One wizard cantrip of your choice.", "High Elf, High Half-Elf", new[] { "Elf.High", "HalfElf.High" }, ChoiceRefuse),

        // Drow
        P("Several races", "SuperiorDarkvision", "Superior Darkvision", "Can see in the dark up to 24 m.", "Drow, Duergar, Deep Gnome", new[] { "Drow", "Dwarf.Duergar", "Gnome.Deep" }),
        P("Drow", "Drow_DrowWeaponTraining", "Drow Weapon Training", "Proficiency with rapiers, shortswords and hand crossbows.", "Drow", new[] { "Drow" }),
        S("Drow", "Target_DancingLights", "Dancing Lights", "Drow Magic cantrip.", "Drow, Drow Half-Elf", new[] { "Drow", "HalfElf.Drow" }),
        S("Drow", "Target_FaerieFire_DrowMagic", "Faerie Fire (Drow Magic)", "Drow Magic spell, once per long rest.", "Drow, Drow Half-Elf (level 3)", new[] { "Drow", "HalfElf.Drow" }, 3),
        S("Drow", "Target_Darkness_DrowMagic", "Darkness (Drow Magic)", "Drow Magic spell, once per long rest.", "Drow, Drow Half-Elf (level 5)", new[] { "Drow", "HalfElf.Drow" }, 5),

        // Shared
        P("Several races", "Darkvision", "Darkvision", "Can see in the dark up to 12 m.", "Elf, Half-Elf, Half-Orc, Tiefling, Dwarf, Forest and Rock Gnome", DarkvisionRaces),

        // Half-Orc
        P("Half-Orc", "SavageAttacks", "Savage Attacks", "One extra weapon damage die on a critical hit with a melee weapon.", "Half-Orc", new[] { "HalfOrc" }),
        P("Half-Orc", "RelentlessEndurance", "Relentless Endurance", "Once per long rest, drop to 1 hit point instead of being downed.", "Half-Orc", new[] { "HalfOrc" },
            "Relentless Endurance has a once-per-long-rest charge. Whether the charge works on a character of another race has not been tested in game yet."),
        F("Half-Orc", "Menacing", "Proficiency in Intimidation.", "Half-Orc", new[] { "HalfOrc" }),

        // Halfling
        P("Halfling", "Halfling_Lucky", "Halfling Luck", "Reroll a 1 on an attack roll, ability check or saving throw.", "Halfling", new[] { "Halfling" }),
        P("Halfling", "Halfling_Brave", "Brave", "Advantage on saving throws against being frightened.", "Halfling", new[] { "Halfling" }),
        P("Halfling", "Halfling_LightfootStealth", "Naturally Stealthy", "Advantage on Stealth checks.", "Lightfoot Halfling", new[] { "Halfling.Lightfoot" }),
        P("Halfling", "Halfling_StoutResilience", "Strongheart Resilience", "Advantage on saving throws against being poisoned, and resistance to poison damage.", "Strongheart Halfling", new[] { "Halfling.Strongheart" }),

        // Dwarf
        P("Dwarf", "Dwarf_DwarvenResilience", "Dwarven Resilience", "Advantage on saving throws against being poisoned, and resistance to poison damage.", "Dwarf", new[] { "Dwarf" }),
        P("Dwarf", "Dwarf_DwarvenCombatTraining", "Dwarven Combat Training", "Proficiency with battleaxes, handaxes, light hammers and warhammers.", "Dwarf", new[] { "Dwarf" }),
        P("Dwarf", "MountainDwarf_DwarvenArmorTraining", "Dwarven Armour Training", "Proficiency with light and medium armour.", "Shield Dwarf", new[] { "Dwarf.Shield" }),
        P("Dwarf", "Duergar_DuergarResilience", "Duergar Resilience", "Advantage on saving throws against illusions and against being charmed or paralysed.", "Duergar", new[] { "Dwarf.Duergar" }),
        F("Dwarf", "Dwarven Toughness", "1 extra maximum hit point per level.", "Gold Dwarf", new[] { "Dwarf.Gold" }),
        S("Dwarf", "", "Enlarge (Duergar Magic)", "Duergar Magic spell, once per long rest.", "Duergar (level 3)", new[] { "Dwarf.Duergar" }, 3),
        S("Dwarf", "", "Invisibility (Duergar Magic)", "Duergar Magic spell, once per long rest.", "Duergar (level 5)", new[] { "Dwarf.Duergar" }, 5),

        // Gnome
        P("Gnome", "Gnome_Cunning", "Gnome Cunning", "Advantage on Intelligence, Wisdom and Charisma saving throws.", "Gnome", new[] { "Gnome" }),
        P("Gnome", "DeepGnome_StoneCamouflage", "Stone Camouflage", "Advantage on Stealth checks.", "Deep Gnome", new[] { "Gnome.Deep" }),
        P("Gnome", "RockGnome_ArtificersLore", "Artificer's Lore", "Add twice your proficiency bonus to History checks.", "Rock Gnome", new[] { "Gnome.Rock" }),
        S("Gnome", "", "Speak with Animals", "Forest Gnome spell, at will.", "Forest Gnome", new[] { "Gnome.Forest" }),

        // Tiefling
        P("Tiefling", "Tiefling_HellishResistance", "Hellish Resistance", "Resistance to fire damage.", "Tiefling", new[] { "Tiefling" }),
        S("Tiefling", "Shout_Thaumaturgy", "Thaumaturgy", "Asmodeus and Zariel Tiefling cantrip.", "Asmodeus, Zariel Tiefling", new[] { "Tiefling.Asmodeus", "Tiefling.Zariel" }),
        S("Tiefling", "", "Hellish Rebuke (Asmodeus)", "Asmodeus Tiefling spell, once per long rest.", "Asmodeus Tiefling (level 3)", new[] { "Tiefling.Asmodeus" }, 3),
        S("Tiefling", "", "Darkness (Asmodeus)", "Asmodeus Tiefling spell, once per long rest.", "Asmodeus Tiefling (level 5)", new[] { "Tiefling.Asmodeus" }, 5),
        S("Tiefling", "", "Mage Hand (Mephistopheles)", "Mephistopheles Tiefling cantrip.", "Mephistopheles Tiefling", new[] { "Tiefling.Mephistopheles" }),
        S("Tiefling", "", "Burning Hands (Mephistopheles)", "Mephistopheles Tiefling spell, once per long rest.", "Mephistopheles Tiefling (level 3)", new[] { "Tiefling.Mephistopheles" }, 3),
        S("Tiefling", "", "Flame Blade (Mephistopheles)", "Mephistopheles Tiefling spell, once per long rest.", "Mephistopheles Tiefling (level 5)", new[] { "Tiefling.Mephistopheles" }, 5),
        S("Tiefling", "Target_Smite_Searing_ZarielTiefling", "Searing Smite (Zariel)", "Zariel Tiefling spell, once per long rest.", "Zariel Tiefling (level 3)", new[] { "Tiefling.Zariel" }, 3),
        S("Tiefling", "Target_Smite_Branding_ZarielTiefling", "Branding Smite (Zariel)", "Zariel Tiefling spell, once per long rest.", "Zariel Tiefling (level 5)", new[] { "Tiefling.Zariel" }, 5),

        // Githyanki
        P("Githyanki", "Gith_MartialProdigy", "Martial Prodigy", "Proficiency with light and medium armour, shortswords, longswords and greatswords.", "Githyanki", new[] { "Githyanki" }),
        S("Githyanki", "Shout_AstralKnowledge", "Astral Knowledge", "Githyanki: proficiency in all skills of one ability until the next long rest.", "Githyanki", new[] { "Githyanki" }),
        S("Githyanki", "Target_MageHand_GithyankiPsionics", "Mage Hand (Githyanki Psionics)", "Githyanki Psionics cantrip.", "Githyanki", new[] { "Githyanki" }),
        S("Githyanki", "Target_Jump_Githyanki", "Enhance Leap (Githyanki Psionics)", "Githyanki Psionics spell, once per long rest.", "Githyanki (level 3)", new[] { "Githyanki" }, 3),
        S("Githyanki", "Target_MistyStep_Githyanki", "Misty Step (Githyanki Psionics)", "Githyanki Psionics spell, once per long rest.", "Githyanki (level 5)", new[] { "Githyanki" }, 5),

        // Dragonborn
        P("Dragonborn", "Dragonborn_Resistance_Acid", "Draconic Ancestry (Acid)", "Resistance to acid damage.", "Black and Copper Dragonborn", new[] { "Dragonborn.Black", "Dragonborn.Copper" }),
        P("Dragonborn", "Dragonborn_Resistance_Cold", "Draconic Ancestry (Cold)", "Resistance to cold damage.", "Silver and White Dragonborn", new[] { "Dragonborn.Silver", "Dragonborn.White" }),
        P("Dragonborn", "Dragonborn_Resistance_Fire", "Draconic Ancestry (Fire)", "Resistance to fire damage.", "Brass, Gold and Red Dragonborn", new[] { "Dragonborn.Brass", "Dragonborn.Gold", "Dragonborn.Red" }),
        P("Dragonborn", "Dragonborn_Resistance_Lightning", "Draconic Ancestry (Lightning)", "Resistance to lightning damage.", "Blue and Bronze Dragonborn", new[] { "Dragonborn.Blue", "Dragonborn.Bronze" }),
        P("Dragonborn", "Dragonborn_Resistance_Poison", "Draconic Ancestry (Poison)", "Resistance to poison damage.", "Green Dragonborn", new[] { "Dragonborn.Green" }),
        S("Dragonborn", "", "Breath Weapon", "Dragonborn breath attack of the ancestry's damage type, once per short rest.", "Dragonborn", new[] { "Dragonborn" }),
    };

    public static IEnumerable<RacialTrait> Passives => All.Where(t => t.Kind == RacialTraitKind.Passive);

    /// <summary>A racial passive by ID or in-game name. Spells and features are not returned.</summary>
    public static RacialTrait? FindPassive(string? text, GameFeatCatalog? catalog = null)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        string key = text.Trim();
        foreach (var trait in Passives)
        {
            if (trait.Id.Equals(key, StringComparison.OrdinalIgnoreCase)
                || trait.Name.Equals(key, StringComparison.OrdinalIgnoreCase)
                || DisplayName(trait, catalog).Equals(key, StringComparison.OrdinalIgnoreCase) && !Ambiguous(DisplayName(trait, catalog), catalog))
                return trait;
        }
        return null;
    }

    /// <summary>Any racial entry (passive, spell or feature) by ID or name, for a plain refusal.</summary>
    public static RacialTrait? FindAny(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        string key = text.Trim();
        return All.FirstOrDefault(t => (t.Id.Length > 0 && t.Id.Equals(key, StringComparison.OrdinalIgnoreCase)) || t.Name.Equals(key, StringComparison.OrdinalIgnoreCase));
    }

    private static bool Ambiguous(string name, GameFeatCatalog? catalog) =>
        Passives.Count(t => DisplayName(t, catalog).Equals(name, StringComparison.OrdinalIgnoreCase)) > 1;

    public static bool IsRacialPassive(string? id) =>
        !string.IsNullOrWhiteSpace(id) && Passives.Any(t => t.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The in-game name. Draconic Ancestry is one name for five passives in the game, so the
    /// damage type stays in the name; otherwise the game's English name is used when the game is installed.
    /// </summary>
    public static string DisplayName(RacialTrait trait, GameFeatCatalog? catalog)
    {
        if (trait.Kind != RacialTraitKind.Passive || catalog == null) return trait.Name;
        string? game = catalog.PassiveName(trait.Id);
        if (string.IsNullOrWhiteSpace(game)) return trait.Name;
        if (trait.Id.StartsWith("Dragonborn_Resistance_", StringComparison.OrdinalIgnoreCase) && !game.Contains('('))
            return trait.Name;
        return game;
    }

    // Race keys seen in real saves (SaveInfo.json "Race") and their RaceComponent IDs.
    // Subrace IDs: read from the test saves next to the race name the game wrote for the same character.
    // Parent race IDs: Races.lsx UUIDs as listed by the BG3 modding community wiki (Information/races).
    private static readonly Dictionary<string, string> RaceIds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["0eb594cb-8820-4be6-a58d-8be7a1a98fba"] = "Human",
        ["30fafb0b-7c8b-4917-bd2a-536233b35d3c"] = "HalfElf_High",
        ["e966f47f-998a-41df-ad86-d83b44299efb"] = "HalfElf_Drow",
        ["4d30b4f9-7bb2-4fc2-a7bc-080f116e325a"] = "Drow_Seldarine",
        ["4fda6bce-0b91-4427-901f-690c2d091c47"] = "Elf_HighElf",
        ["a459ba68-a9ec-4c8e-b127-602615f5b4c0"] = "Elf_WoodElf",
        ["88d0d219-9dcb-462b-aab6-ccf31eeee2e3"] = "Tiefling_Zariel",
        ["b03bdf0f-876d-4567-a0a3-28627319c919"] = "Tiefling_Mephistopeles",
        ["bdf9b779-002c-4077-b377-8ea7c1faa795"] = "Githyanki",
        ["5c39a726-71c8-4748-ba8d-f768b3c11a91"] = "HalfOrc",
        ["9c61a74a-20df-4119-89c5-d996956b6c66"] = "Dragonborn",
        ["4f5d1434-5175-4fa9-b7dc-ab24fba37929"] = "Drow",
        ["0ab2874d-cfdc-405e-8a97-d37bfbb23c52"] = "Dwarf",
        ["6c038dcb-7eb5-431d-84f8-cecfaf1c0c5a"] = "Elf",
        ["f1b3f884-4029-4f0f-b158-1f9fe0ae5a0d"] = "Gnome",
        ["45f4ac10-3c89-4fb2-b37d-f973bb9110c0"] = "HalfElf",
        ["78cd3bcc-1c43-4a2a-aa80-c34322c16a04"] = "Halfling",
        ["b6dccbed-30f3-424b-a181-c4540cf38197"] = "Tiefling",
    };

    /// <summary>The race from the save's race name (SaveInfo) or, failing that, the RaceComponent ID.</summary>
    public static RaceInfo Race(string? raceName, string? raceId)
    {
        string text = (raceName ?? "").Trim();
        if (text.Length == 0 && !string.IsNullOrWhiteSpace(raceId) && RaceIds.TryGetValue(raceId.Trim(), out var fromId))
            text = fromId;
        if (text.Length == 0) return new RaceInfo { Display = "unknown race" };
        string c = new string(text.Where(char.IsLetter).ToArray()).ToLowerInvariant();

        string family;
        string sub = "";
        if (c.StartsWith("halfelf")) { family = "HalfElf"; sub = Pick(c, ("drow", "Drow"), ("wood", "Wood"), ("high", "High")); }
        else if (c.StartsWith("halforc")) family = "HalfOrc";
        else if (c.StartsWith("drow")) { family = "Drow"; sub = Pick(c, ("lolth", "Lolth"), ("seldarine", "Seldarine")); }
        else if (c.StartsWith("elf")) { family = "Elf"; sub = Pick(c, ("wood", "Wood"), ("high", "High")); }
        else if (c.StartsWith("human")) { family = "Human"; sub = "Human"; }
        else if (c.StartsWith("halfling")) { family = "Halfling"; sub = Pick(c, ("lightfoot", "Lightfoot"), ("strongheart", "Strongheart"), ("stout", "Strongheart")); }
        else if (c.StartsWith("dwarf") || c.StartsWith("duergar")) { family = "Dwarf"; sub = Pick(c, ("duergar", "Duergar"), ("gold", "Gold"), ("hill", "Gold"), ("shield", "Shield"), ("mountain", "Shield")); }
        else if (c.StartsWith("gnome")) { family = "Gnome"; sub = Pick(c, ("deep", "Deep"), ("svirf", "Deep"), ("forest", "Forest"), ("rock", "Rock")); }
        else if (c.StartsWith("tiefling")) { family = "Tiefling"; sub = Pick(c, ("asmodeus", "Asmodeus"), ("mephist", "Mephistopheles"), ("zariel", "Zariel")); }
        else if (c.StartsWith("githyanki")) { family = "Githyanki"; sub = "Githyanki"; }
        else if (c.StartsWith("dragonborn")) { family = "Dragonborn"; sub = Pick(c, ("black", "Black"), ("copper", "Copper"), ("silver", "Silver"), ("white", "White"), ("brass", "Brass"), ("gold", "Gold"), ("red", "Red"), ("blue", "Blue"), ("bronze", "Bronze"), ("green", "Green")); }
        else return new RaceInfo { Display = text + " (not a playable race the editor knows)" };

        string subKey = sub.Length == 0 ? "" : family + "." + sub;
        string familyName = family switch { "HalfElf" => "Half-Elf", "HalfOrc" => "Half-Orc", _ => family };
        string display = family is "Human" or "Githyanki" or "HalfOrc" ? familyName
            : sub.Length == 0 ? familyName + " (subrace unknown)"
            : sub == "Duergar" ? "Duergar"
            : sub + " " + familyName;
        if (family is "HalfOrc") subKey = "HalfOrc.HalfOrc";
        return new RaceInfo { Family = family, Subrace = subKey, Display = display };
    }

    private static string Pick(string compact, params (string Text, string Key)[] options)
    {
        foreach (var (text, key) in options)
            if (compact.Contains(text)) return key;
        return "";
    }

    /// <summary>True when the race certainly gives this trait; null when the subrace is unknown and it depends on the subrace.</summary>
    public static bool? RaceGives(RacialTrait trait, RaceInfo race)
    {
        if (!race.Known) return null;
        bool maybe = false;
        foreach (var key in trait.RaceKeys)
        {
            int dot = key.IndexOf('.');
            string family = dot < 0 ? key : key[..dot];
            if (!family.Equals(race.Family, StringComparison.OrdinalIgnoreCase)) continue;
            if (dot < 0) return true;
            if (!race.SubraceKnown) { maybe = true; continue; }
            if (key.Equals(race.Subrace, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return maybe ? null : false;
    }

    /// <summary>
    /// Checks one racial passive for one character. Returns the refusal (empty when it can be added)
    /// and the warnings to confirm before saving.
    /// </summary>
    public static (string Refuse, List<string> Warnings) Check(RacialTrait trait, string characterName, RaceInfo race,
        IEnumerable<string> storedPassives, IEnumerable<string> pendingAdds, GameFeatCatalog? catalog)
    {
        var warnings = new List<string>();
        string name = DisplayName(trait, catalog);
        if (!trait.CanAdd)
            return (name + ": " + trait.RefuseReason, warnings);
        if (catalog != null && catalog.HasPassiveData && !catalog.HasPassive(trait.Id))
            return ($"{name} ({trait.Id}) was not found in your installed game's passive data, so it was not written.", warnings);

        var stored = storedPassives.ToList();
        var pending = pendingAdds.ToList();
        if (stored.Any(p => p.Equals(trait.Id, StringComparison.OrdinalIgnoreCase)))
            return ($"{characterName} already has {name} in their added passives.", warnings);

        bool? gives = RaceGives(trait, race);
        if (gives == true)
            return ($"{characterName} is {Article(race.Display)} and already has {name} from their race, so adding it again would do nothing.", warnings);

        bool Has(string id) => stored.Concat(pending).Any(p => p.Equals(id, StringComparison.OrdinalIgnoreCase))
            || RaceGives(Passives.First(t => t.Id == id), race) == true;
        if (trait.Id == "Darkvision" && Has("SuperiorDarkvision"))
            return ($"{characterName} already has Superior Darkvision (24 m). Adding the shorter Darkvision can make the game use the 12 m sight range instead, so it was not added.", warnings);
        if (trait.Id == "SuperiorDarkvision" && Has("Darkvision"))
            warnings.Add($"{characterName} already has Darkvision. When a character has both, the game can keep showing the shorter 12 m sight range (the same thing happens to duergar), although attacks in the dark still use 24 m.");

        warnings.Insert(0, $"{characterName} gets {name}: {trait.Description}");
        if (gives == null && race.Known)
            warnings.Add($"{characterName}'s subrace isn't recorded in this save, so the editor can't tell whether they already have {name} from their race. If they do, the added copy does nothing extra.");
        else if (!race.Known)
            warnings.Add($"{characterName}'s race isn't recorded in this save, so the editor can't tell whether they already have {name}. If they do, the added copy does nothing extra.");
        if (trait.Warning.Length > 0) warnings.Add(trait.Warning);
        return ("", warnings);
    }

    private static string Article(string display) =>
        display.Length > 0 && "AEIOUaeiou".Contains(display[0]) ? "an " + display : "a " + display;
}
