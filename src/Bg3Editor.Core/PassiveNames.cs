namespace Bg3Editor.Core;

public sealed class StoryPassive
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Description { get; init; }
    public required string Storage { get; init; }
}

/// <summary>
/// Display names for passives stored in the save. Story buffs that need a
/// status, tag, ability change, or quest flag are listed so the editor can
/// show them and refuse to write them.
/// </summary>
public static class PassiveNames
{
    public static readonly StoryPassive[] Story =
    {
        new()
        {
            Id = "HAG_Hair_STR_Passive",
            Name = "Auntie Ethel's Boon (Strength)",
            Description = "Permanent +1 Strength from Auntie Ethel's Hair.",
            Storage = "status-or-ability"
        },
        new()
        {
            Id = "HAG_Hair_DEX_Passive",
            Name = "Auntie Ethel's Boon (Dexterity)",
            Description = "Permanent +1 Dexterity from Auntie Ethel's Hair.",
            Storage = "status-or-ability"
        },
        new()
        {
            Id = "HAG_Hair_CON_Passive",
            Name = "Auntie Ethel's Boon (Constitution)",
            Description = "Permanent +1 Constitution from Auntie Ethel's Hair.",
            Storage = "status-or-ability"
        },
        new()
        {
            Id = "HAG_Hair_INT_Passive",
            Name = "Auntie Ethel's Boon (Intelligence)",
            Description = "Permanent +1 Intelligence from Auntie Ethel's Hair.",
            Storage = "status-or-ability"
        },
        new()
        {
            Id = "HAG_Hair_WIS_Passive",
            Name = "Auntie Ethel's Boon (Wisdom)",
            Description = "Permanent +1 Wisdom from Auntie Ethel's Hair.",
            Storage = "status-or-ability"
        },
        new()
        {
            Id = "HAG_Hair_CHA_Passive",
            Name = "Auntie Ethel's Boon (Charisma)",
            Description = "Permanent +1 Charisma from Auntie Ethel's Hair.",
            Storage = "status-or-ability"
        },
        new()
        {
            Id = "CAMP_Volo_ErsatzEye",
            Name = "Volo's Ersatz Eye",
            Description = "Permanent See Invisibility. Also changes the right eye.",
            Storage = "status-or-appearance"
        },
        new()
        {
            Id = "GOB_CALMNESS_IN_PAIN",
            Name = "Loviatar's Love",
            Description = "Permanent status. At 30% hit points or less, +2 to Attack Rolls and Wisdom saving throws.",
            Storage = "status"
        },
        new()
        {
            Id = "BRANDED",
            Name = "Brand of the Absolute",
            Description = "Character tag used by Absolute equipment and dialogue.",
            Storage = "tag"
        },
        new()
        {
            Id = "COL_GITHZERAI_MIND_TECHNIQUE",
            Name = "Githzerai Mind Barrier",
            Description = "Permanent status. Advantage on Intelligence saving throws. Lost on death.",
            Storage = "status"
        },
        new()
        {
            Id = "LOW_SharGrotto_Mirror_MinorCharismaBoon_Passive",
            Name = "Patriar's Memory",
            Description = "Mirror of Loss Charisma bonus. The +2 ability choice is stored as an ability change.",
            Storage = "status-or-ability"
        },
        new()
        {
            Id = "CTY_NecromancyOfThay_ForbiddenKnowledge_Passive",
            Name = "Forbidden Knowledge",
            Description = "From partially deciphering The Necromancy of Thay: +1 Wisdom and +1 Wisdom saving throws.",
            Storage = "script"
        }
    };

    private static readonly Dictionary<string, string> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["NonLethal"] = "Non-Lethal Attacks",
        ["GreatWeaponMaster_BonusDamage"] = "Great Weapon Master",
        ["UncannyDodge"] = "Uncanny Dodge",
        ["RepellingBlast"] = "Repelling Blast",
        ["FearOfWolves_Shadowheart"] = "Fear of Wolves",
        ["CRE_LathandersLight_Passive"] = "Lathander's Light",
        ["CTY_NecromancyOfThay_ForbiddenKnowledge_Passive"] = "Forbidden Knowledge"
    };

    public static string Display(string? id)
    {
        if (string.IsNullOrWhiteSpace(id) || FeatNames.LooksLikeGuid(id))
            return "Unknown passive";
        if (Known.TryGetValue(id, out var name)) return name;
        var story = Story.FirstOrDefault(p => p.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        if (story != null) return story.Name;
        var racial = RacialTraitCatalog.Passives.FirstOrDefault(t => t.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        if (racial != null) return racial.Name;
        string spaced = FeatNames.Spaced(id);
        return spaced == FeatNames.Unknown ? "Unknown passive" : spaced;
    }

    public static StoryPassive? FindStory(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        return Story.FirstOrDefault(p =>
            p.Id.Equals(text, StringComparison.OrdinalIgnoreCase)
            || p.Name.Equals(text, StringComparison.OrdinalIgnoreCase));
    }
}
