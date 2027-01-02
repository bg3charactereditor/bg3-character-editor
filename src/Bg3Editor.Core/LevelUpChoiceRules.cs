namespace Bg3Editor.Core;
/// <summary>
/// Level-ups with picks (spells, cantrips, passives and passive swaps, Expertise, skills, equipment, Ability Improvement) that the editor can write.
/// Every level listed here was copied from a game-made before/after pair (docs/LEVELUP-FORMAT.md,
/// research/levelrefs). Anything not listed stays with the game's level-up screen.
/// </summary>
public static class LevelUpChoiceRules
{
    public const string BaseSelectorTable = "game.character_creation.v2.BaseSelector";
    public const string SelectorMetaTable = "game.character_creation.v1.SelectorMeta";
    public const string OwnerTypeTable = "game.character_creation.v1.ESelectorOwnerType";
    public const string SpellSelectorTable = "game.character_creation.v2.SpellSelector";
    public const string PassiveSelectorTable = "game.character_creation.v2.PassiveSelector";
    public const string AbilitySelectorTable = "game.character_creation.v2.AbilitySelector";
    public const string ExpertiseSelectorTable = "game.character_creation.v2.SkillExpertiseSelector";
    public const string SkillSelectorTable = "game.character_creation.v2.SkillSelector";
    public const string EquipmentSelectorTable = "game.character_creation.v2.EquipmentSelector";
    public const string AddSlotTable = "game.character_creation.v1.StringViewAddSlot";
    public const string ReplaceSlotTable = "game.character_creation.v1.StringViewReplaceSlot";
    public const string AbilitySlotTable = "game.character_creation.v1.AbilityAddSlot";
    public const string SkillSlotTable = "game.character_creation.v1.SkillAddSlot";
    public const string AbilityEnumTable = "game.character_creation.v1.EAbility";
    public const string SkillEnumTable = "game.character_creation.v1.ESkill";
    public const int SelectorRowLength = 56;
    public const int AbilitySelectorRowLength = 40;
    public const int ExpertiseSelectorRowLength = 48;
    /// <summary>SkillSelector and EquipmentSelector rows: base pointer, list GUID, one add range (no flag, no replace range).</summary>
    public const int SkillSelectorRowLength = 40;
    public const int EquipmentSelectorRowLength = 40;
    public const int BaseRowLength = 32;
    public const int MetaRowLength = 48;
    public const int SlotRowLength = 16;
    public const int ReplaceRowLength = 32;
    public const int EnumSlotRowLength = 8;

    /// <summary>Table records the game writes the first time a save needs these tables (copied from the reference saves).</summary>
    public const ulong PassiveSelectorHash = 0x1A02C764237F929EUL;
    public const uint PassiveSelectorVersion = 2;
    public const ulong AbilitySelectorHash = 0x88CF6A8C842EB056UL;
    public const uint AbilitySelectorVersion = 2;
    public const ulong ExpertiseSelectorHash = 0x6899EF7AEF1DFAB9UL;
    public const uint ExpertiseSelectorVersion = 2;
    public const ulong SkillSelectorHash = 0xF2EE40BD6FAE41FEUL;   // Ref Wizard Blade 2 table directory
    public const uint SkillSelectorVersion = 2;
    public const ulong EquipmentSelectorHash = 0xCECD76EA6BD9AFD9UL; // Ref Wizard Blade 2 table directory
    public const uint EquipmentSelectorVersion = 2;
    public const ulong ReplaceSlotHash = 0x2E0C836FA1C8498EUL;
    public const uint ReplaceSlotVersion = 1;

    public const string Barbarian = "d8cadb42-0ff9-4049-afaf-e5d78d06a399";
    public const string Cleric = "114e7aee-d1d4-4371-8d90-8a2080592faf";
    public const string Fighter = "721dfac3-92d4-41f5-b773-b7072a86232f";
    public const string Paladin = "ff4d9497-023c-434a-bd14-82fc367e991c";
    public const string Rogue = "e8b1eab0-ef11-40a2-8a0b-cee8d062bf2a";
    public const string Wizard = "a865965f-501b-46e9-9eaa-7748e8c04d09";
    public const string EvocationSchool = "c059dca1-c17d-4dce-8260-83ede5070eac";
    public const string TrickeryDomain = "f013d01b-3310-43f7-81bf-a51130442b5e";
    public const string Ancients = "b36d247e-d39f-4ae9-9476-3ec315c55789";
    public const string ArcaneTrickster = "ede4778e-7602-440f-9075-b4bc8dc31cea";
    public const string Champion = "0a01dc6b-ab1a-4c0e-8a5e-4787fe1f2caf";
    public const string ArcaneArcher = "1be5aa5a-e221-4f0e-a1bf-be25f5d23224";

    // Game lists (LevelUpListData has the contents).
    public const string WizardCantrips = "3cae2e56-9871-4cef-bba6-96845ea765fa";
    public const string WizardLevel1List = "11f331b0-e8b7-473b-9d1f-19e8e4178d7d";
    public const string WizardLevel2List = "80c6b070-c3a6-4864-84ca-e78626784eb4";
    public const string WizardLevel3List = "22755771-ca11-49f4-b772-13d8b8fecd93";
    public const string WizardLevel4List = "820b1220-0385-426d-ae15-458dc8a6f5c0";
    public const string WizardLevel5List = "f781a25e-d288-43b4-bf5d-3d8d98846687";
    public const string WizardLevel6List = "bc917f22-7f71-4a25-9a77-7d2f91a96a65";
    public const string ClericCantrips = "2f43a103-5bf1-4534-b14f-663decc0c525";
    public const string TricksterLevel1List = "4b629bbb-203b-4382-9786-755bf897567f";
    public const string TricksterLevel2List = "f9fd64f1-f417-4544-94a9-51d8876d68df";
    public const string ArcaneShotList = "ca17da37-65bc-4d00-96d1-61e48fcfb51d";
    public const string ArcaneArcherCantrips = "a8a358c4-d5d5-4cf8-baa1-0ac682aebd0a";
    public const string FighterStyleList = "da3203d8-750a-4de1-b8eb-1eccfccddf46";
    public const string PaladinStyleList = "f8ebba38-932a-4c64-ae55-3df23e2f60fa";
    public const string AbilityImprovementList = "b9149c8e-52c8-46e5-9cb6-fc39301c05fe";
    public const string ExpertiseList = "f974ebd6-3725-4b90-bb5c-2b647d41615d";

    public static readonly string[] WizardLevel1Spells = LevelUpTable.ListItems(WizardLevel1List);
    public static readonly string[] FighterFightingStyles = LevelUpTable.ListItems(FighterStyleList);

    public static readonly string[] AbilityNames = { "Strength", "Dexterity", "Constitution", "Intelligence", "Wisdom", "Charisma" };

    /// <summary>
    /// One selector the game writes on a level. Kind is "Spell" (slot 4), "Passive" (slot 5), "Ability" (slot 0,
    /// Ability Improvement) or "Expertise" (slot 3). OwnerType is the ESelectorOwnerType value (3 = class progression,
    /// 4 = subclass progression, 5 = feat). BaseIndex and BaseText are what the game stores in BaseSelector.
    /// Replace: the game offers to swap one known spell; the editor never swaps and writes the game's empty
    /// replacement entry.
    /// </summary>
    public sealed record ChoiceGroup(string Kind, long OwnerType, string OwnerId, int BaseIndex, string BaseText, string ListId,
        int Count, bool Replace, IReadOnlyList<string> Options, bool AllowRepeat = false)
    {
        /// <summary>How many "no spell swapped" entries the game writes (the progression's swap amount).</summary>
        public int SwapCount { get; init; } = 1;
        /// <summary>Expertise only in skills the character is already proficient in (SelectSkillsExpertise(..., true)).</summary>
        public bool ProficientOnly { get; init; } = true;
        /// <summary>Plain-English kind from the game data (e.g. "Metamagic", "cantrips"), when the group came from the table.</summary>
        public string? Label { get; init; }
        /// <summary>
        /// A ReplacePassives group (Wildheart's Animal Heart, Swarmkeeper's swarm): no new pick; the user may swap the
        /// passive the character has for another one on the list (old &gt; new in one replace entry), or keep it
        /// (one empty replace entry). Both forms are on record (Ref Wildheart 4 and 6, Swarm 4 Bees, Ranger 6).
        /// </summary>
        public bool PassiveSwap { get; init; }
        public int Slot => Kind switch { "Ability" => 0, "Skill" => 2, "Expertise" => 3, "Spell" => 4, "Equipment" => 6, _ => 5 };
        public string SelectorTable => Kind switch
        {
            "Ability" => AbilitySelectorTable, "Expertise" => ExpertiseSelectorTable, "Spell" => SpellSelectorTable,
            "Skill" => SkillSelectorTable, "Equipment" => EquipmentSelectorTable, _ => PassiveSelectorTable
        };
        public int SelectorLength => Kind switch
        {
            "Ability" => AbilitySelectorRowLength, "Expertise" => ExpertiseSelectorRowLength, "Skill" => SkillSelectorRowLength,
            "Equipment" => EquipmentSelectorRowLength, _ => SelectorRowLength
        };
        /// <summary>The kind name LevelUpRecords uses when it reads the level back.</summary>
        public string RecordKind => LevelUpRecords.SelectorKinds[Slot];
        public string What => Kind switch
        {
            "Ability" => Count == 1 ? "1 ability increase" : Count + " ability increases",
            "Expertise" => Count == 1 ? "1 Expertise skill" : Count + " Expertise skills",
            "Skill" => Count == 1 ? "1 skill proficiency" : Count + " skill proficiencies",
            "Equipment" => BaseText == "WarAndSong" ? "1 Bladesinger's weapon" : BaseText == "BardInstrument" ? "1 instrument" : Count + " equipment " + (Count == 1 ? "choice" : "choices"),
            "Passive" when PassiveSwap => "optionally a new " + (Label ?? "passive").Replace("swap ", ""),
            "Passive" => BaseText == "FightingStyle" ? (Count == 1 ? "1 fighting style" : Count + " fighting styles") : Count + " " + (Label ?? "passive") + (Count == 1 ? " choice" : " choices"),
            _ => ListId.Equals(WizardCantrips, StringComparison.OrdinalIgnoreCase) || ListId.Equals(ClericCantrips, StringComparison.OrdinalIgnoreCase)
                    || ListId.Equals(ArcaneArcherCantrips, StringComparison.OrdinalIgnoreCase) || (Label ?? "").StartsWith("cantrips", StringComparison.Ordinal)
                ? (Count == 1 ? "1 cantrip" : Count + " cantrips")
                : ListId.Equals(ArcaneShotList, StringComparison.OrdinalIgnoreCase) ? (Count == 1 ? "1 Arcane Shot" : Count + " Arcane Shots")
                : Label != null && !Label.StartsWith("spells", StringComparison.Ordinal) ? Count + " " + System.Text.RegularExpressions.Regex.Replace(Label, @" \(swap \d\)$", "")
                : (Count == 1 ? "1 spell" : Count + " spells")
        };
    }

    /// <summary>
    /// One verified level with picks. Groups are in the order the game writes them. FeatLevel says whether the
    /// game recorded a feat on this level (the feat itself, and Ability Improvement's picks, come from the user).
    /// </summary>
    public sealed record ChoiceLevel(string ClassId, int ClassLevel, string SubclassId, bool ChoosesSubclass, bool Multiclass,
        bool FeatLevel, IReadOnlyList<ChoiceGroup> Groups, string Evidence)
    {
        /// <summary>Total picks the user makes on this level (groups with Count 0 are written without picks).</summary>
        public int Count => Groups.Sum(g => g.Count);
        /// <summary>Every option of every group (for name lookups).</summary>
        public IReadOnlyList<string> Options => Groups.SelectMany(g => g.Options).Distinct(StringComparer.Ordinal).ToList();
        public string Kind => Groups.FirstOrDefault(g => g.Count > 0)?.Kind ?? "Spell";
        public bool NeedsPicks => Count > 0;
    }



    /// <summary>Ability Improvement's selector (owner = the feat). The same ability twice gives +2.</summary>
    public static ChoiceGroup AbilityImprovementGroup() =>
        new("Ability", 5, LevelUpRules.AbilityImprovementFeat, 0, "FeatASI", AbilityImprovementList, 2, false, AbilityNames, AllowRepeat: true);

    public static readonly string[] SkillNamesInGameOrder =
    {
        "Deception", "Intimidation", "Performance", "Persuasion", "Acrobatics", "Sleight of Hand", "Stealth",
        "Arcana", "History", "Investigation", "Nature", "Religion", "Athletics", "Animal Handling", "Insight",
        "Medicine", "Perception", "Survival"
    };

    /// <summary>
    /// Every level with picks the editor can write, built from the game's level-up table (LevelUpTable): all
    /// classes and subclasses, levels 2-12, plus each class's multiclass level 1. Levels whose picks include a kind the
    /// editor cannot write yet are left out (LevelUpRules.Refusal explains why).
    /// </summary>
    public static readonly IReadOnlyList<ChoiceLevel> Levels = LevelUpTable.AllLevels()
        .Where(p => p.Refusal.Length == 0 && (p.Groups.Count > 0 || p.Multiclass))
        .Select(p => new ChoiceLevel(p.ClassId, p.ClassLevel, p.SubclassId, p.ChoosesSubclass, p.Multiclass, p.FeatLevel, p.Groups, "game data: " + string.Join(", ", p.Kinds.Distinct())))
        .ToList();

    public static ChoiceLevel? Find(string classId, int classLevel, string subclassId, bool choosesSubclass, bool multiclass) =>
        Levels.FirstOrDefault(c => c.ClassId.Equals(classId, StringComparison.OrdinalIgnoreCase) && c.ClassLevel == classLevel
            && c.ChoosesSubclass == choosesSubclass && c.Multiclass == multiclass
            && (multiclass && !choosesSubclass || c.SubclassId.Equals(subclassId, StringComparison.OrdinalIgnoreCase)));

    public static IEnumerable<ChoiceLevel> SubclassLevels(string classId, int classLevel) =>
        Levels.Where(c => c.ChoosesSubclass && c.ClassLevel == classLevel && c.ClassId.Equals(classId, StringComparison.OrdinalIgnoreCase));

    public static ChoiceLevel? NewClass(string classId) =>
        Levels.FirstOrDefault(c => c.Multiclass && !c.ChoosesSubclass && c.ClassLevel == 1 && c.ClassId.Equals(classId, StringComparison.OrdinalIgnoreCase));

    /// <summary>A new class whose subclass is chosen on its first level (Cleric, Paladin, Sorcerer, Warlock): one level per subclass the editor can write.</summary>
    public static List<ChoiceLevel> NewClassWithSubclass(string classId) =>
        Levels.Where(c => c.Multiclass && c.ChoosesSubclass && c.ClassLevel == 1 && c.ClassId.Equals(classId, StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>Friendly name for a spell, passive, ability or skill id.</summary>
    public static string OptionName(string id)
    {
        if (AbilityNames.Contains(id) || SkillNamesInGameOrder.Contains(id)) return id;
        if (id.StartsWith("FightingStyle_", StringComparison.Ordinal))
        {
            string shown = PassiveNames.Display(id);
            if (!string.IsNullOrWhiteSpace(shown) && shown != id) return shown;
            return id switch
            {
                "FightingStyle_Archery" => "Archery",
                "FightingStyle_Defense" => "Defence",
                "FightingStyle_Dueling" => "Duelling",
                "FightingStyle_GreatWeaponFighting" => "Great Weapon Fighting",
                "FightingStyle_Protection" => "Protection",
                "FightingStyle_TwoWeaponFighting" => "Two-Weapon Fighting",
                _ => id
            };
        }
        string spell = SpellNames.Display(id);
        return string.IsNullOrWhiteSpace(spell) ? id : spell;
    }

    private static string Compact(string s) => new string(s.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    /// <summary>Matches a typed name ("Burning Hands", "Zone_BurningHands", "Duelling", "Str") to one option id.</summary>
    public static string ResolveOption(IReadOnlyList<string> options, string text)
    {
        string want = Compact(text.Trim());
        if (want == "duelling") want = "dueling";
        if (want == "defence") want = "defense";
        var abbrev = new Dictionary<string, string> { ["str"] = "Strength", ["dex"] = "Dexterity", ["con"] = "Constitution", ["int"] = "Intelligence", ["wis"] = "Wisdom", ["cha"] = "Charisma" };
        if (abbrev.TryGetValue(want, out var full) && options.Contains(full)) return full;
        foreach (var id in options)
        {
            string tail = id.Contains('_') ? id[(id.IndexOf('_') + 1)..] : id;
            if (Compact(id) == want || Compact(tail) == want || Compact(OptionName(id)) == Compact(text)) return id;
        }
        var partial = options.Where(id => want.Length >= 4 && Compact(id).Contains(want)).ToList();
        if (partial.Count == 1) return partial[0];
        throw new SaveFormatException(text.Trim() + " is not one of the choices for this level (" + string.Join(", ", options.Select(OptionName)) + ").");
    }

    public static string ResolveOption(ChoiceLevel level, string text) => ResolveOption(level.Options, text);
}
