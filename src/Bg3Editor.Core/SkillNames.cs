using System.Text;

namespace Bg3Editor.Core;

/// <summary>
/// The 18 skills, in the game's own SkillId order (BG3 Script Extender, Enumerations/Stats.inl).
/// The save stores a chosen skill as this number.
/// </summary>
public static class SkillNames
{
    public const int Count = 18;

    public static readonly string[] Internal =
    {
        "Deception", "Intimidation", "Performance", "Persuasion", "Acrobatics", "SleightOfHand", "Stealth",
        "Arcana", "History", "Investigation", "Nature", "Religion", "Athletics", "AnimalHandling",
        "Insight", "Medicine", "Perception", "Survival"
    };

    public static readonly string[] Display =
    {
        "Deception", "Intimidation", "Performance", "Persuasion", "Acrobatics", "Sleight of Hand", "Stealth",
        "Arcana", "History", "Investigation", "Nature", "Religion", "Athletics", "Animal Handling",
        "Insight", "Medicine", "Perception", "Survival"
    };

    public static readonly string[] Ability =
    {
        "Charisma", "Charisma", "Charisma", "Charisma", "Dexterity", "Dexterity", "Dexterity",
        "Intelligence", "Intelligence", "Intelligence", "Intelligence", "Intelligence", "Strength", "Wisdom",
        "Wisdom", "Wisdom", "Wisdom", "Wisdom"
    };

    /// <summary>The order the in-game character sheet lists skills: by ability, then alphabetically.</summary>
    public static readonly int[] SheetOrder =
    {
        12,                 // Strength: Athletics
        4, 5, 6,            // Dexterity: Acrobatics, Sleight of Hand, Stealth
        7, 8, 9, 10, 11,    // Intelligence: Arcana, History, Investigation, Nature, Religion
        13, 14, 15, 16, 17, // Wisdom: Animal Handling, Insight, Medicine, Perception, Survival
        0, 1, 2, 3          // Charisma: Deception, Intimidation, Performance, Persuasion
    };

    public static bool IsValid(int skill) => skill >= 0 && skill < Count;

    public static string Name(int skill) => IsValid(skill) ? Display[skill] : $"Unknown skill {skill}";

    public static int Parse(string text)
    {
        string wanted = new string(text.Where(char.IsLetter).ToArray());
        for (int i = 0; i < Count; i++)
        {
            if (Internal[i].Equals(wanted, StringComparison.OrdinalIgnoreCase)) return i;
        }
        throw new SaveFormatException($"'{text}' is not a Baldur's Gate 3 skill.");
    }
}
