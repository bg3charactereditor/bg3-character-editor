namespace Bg3Editor.Core;

public sealed class SaveListItem
{
    public required string FolderPath { get; init; }
    public required string LsvPath { get; init; }
    public required string SaveName { get; init; }
    public required string Leader { get; init; }
    public required DateTime SavedAt { get; init; }
    public required string GameVersion { get; init; }
    public required bool Supported { get; init; }
    public string? UnsupportedReason { get; init; }
    public bool DetailsLoaded { get; init; } = true;
}

public sealed class AbilityScores
{
    public int Strength { get; set; }
    public int Dexterity { get; set; }
    public int Constitution { get; set; }
    public int Intelligence { get; set; }
    public int Wisdom { get; set; }
    public int Charisma { get; set; }

    public int[] ToArray() => new[] { Strength, Dexterity, Constitution, Intelligence, Wisdom, Charisma };

    public static AbilityScores FromArray(int[] values) => new()
    {
        Strength = values[0],
        Dexterity = values[1],
        Constitution = values[2],
        Intelligence = values[3],
        Wisdom = values[4],
        Charisma = values[5]
    };
}

public sealed class InventoryStack
{
    public required string ItemEntity { get; init; }
    public required string Name { get; init; }
    public required int Amount { get; set; }
    public required bool IsGold { get; init; }
}

public sealed class CharacterFeat
{
    public required string Id { get; init; }
    public required string Name { get; set; }
    public required int CharacterLevel { get; init; }
    public string Description { get; set; } = "";
    public bool Bonus { get; set; }
}

public sealed class ActionResourceValue
{
    public required string ResourceId { get; init; }
    public required string Name { get; set; }
    public required int Level { get; init; }
    public required double Current { get; set; }
    public required double Max { get; set; }
    public bool IsSpellSlot { get; init; }
    public bool IsPactSlot { get; init; }
}

public sealed class KnownSpell
{
    public required string Prototype { get; init; }
    public required string Name { get; init; }
    public bool Prepared { get; init; }
}

public sealed class ToggledPassive
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public bool Enabled { get; init; }
}

public sealed class PartyMember
{
    public required string EntityId { get; init; }
    public required int EntityIndex { get; init; }
    public required string DisplayName { get; init; }
    public required string Role { get; init; }
    /// <summary>"Party member" or "Companion" when the display name was filled in from the origin; empty otherwise.</summary>
    public string FallbackName { get; set; } = "";
    public required bool InParty { get; init; }
    public int Level { get; set; }
    public int EntitledLevel { get; set; }
    public int Experience { get; set; }
    public string Race { get; set; } = "";
    /// <summary>Race ID from the character's RaceComponent (the subrace for player races), or "".</summary>
    public string RaceId { get; set; } = "";
    public string ClassName { get; set; } = "";
    public string Subclass { get; set; } = "";
    /// <summary>Every class the save summary lists for this character, starting class first. Empty outside the active party.</summary>
    public List<CharacterClass> Classes { get; set; } = new();
    public AbilityScores Abilities { get; set; } = new();
    public AbilityScores BaseAbilities { get; set; } = new();
    public int[] AllocatedPoints { get; set; } = new int[6];
    public int[] AbilityBonuses { get; set; } = new int[6];
    public int Gold { get; set; }
    public bool CanEditGold { get; set; }
    public int? Approval { get; set; }
    public bool CanEditApproval { get; set; }
    public List<InventoryStack> Stacks { get; set; } = new();
    public List<string> CarriedItems { get; set; } = new();
    public List<CharacterFeat> Feats { get; set; } = new();
    public List<CharacterFeat> BonusFeats { get; set; } = new();
    public List<string> ScriptPassives { get; set; } = new();
    public List<ToggledPassive> ToggledPassives { get; set; } = new();
    /// <summary>Tag IDs from the character's story tag list, in stored order.</summary>
    public List<string> StoryTags { get; set; } = new();
    public bool CanEditTags { get; set; }
    public List<KnownSpell> KnownSpells { get; set; } = new();
    public string SpellNote { get; set; } = "";
    public List<ActionResourceValue> Resources { get; set; } = new();
    public int FreeFeatSlots { get; set; }
    public string FeatNote { get; set; } = "";
    public bool CanEditFeats { get; set; }
    public bool CanAddBonusFeats { get; set; }
    public bool CanEditResources { get; set; }
    /// <summary>Background id from game.character_creation.v0.BackgroundComponent ("" when there is none).</summary>
    public string BackgroundId { get; set; } = "";
    /// <summary>Origin id from game.character_creation.v0.OriginComponent ("" when there is none).</summary>
    public string OriginId { get; set; } = "";
    /// <summary>The character's own GUID, as the story (Osiris) names it (CharacterFactory creator UUID).</summary>
    public string StoryUuid { get; set; } = "";
    public BackgroundRole BackgroundRole { get; set; } = BackgroundRole.Unknown;
    public bool CanChangeBackground => (BackgroundRole is BackgroundRole.Custom or BackgroundRole.Origin) && StoryUuid.Length > 0;
    /// <summary>1.3.0-dev: skill proficiencies and Expertise, with their sources.</summary>
    public SkillSheet? Skills { get; set; }
}

public sealed class LoadedSave
{
    public required string SourcePath { get; init; }
    public required string SourceFolder { get; init; }
    public required string SaveName { get; init; }
    public required string GameVersion { get; init; }
    public required string Leader { get; init; }
    public required List<PartyMember> Characters { get; init; }
    public int Inspiration { get; set; }
    public bool CanEditInspiration { get; set; }
    public int Tadpoles { get; set; }
    public bool CanEditTadpoles { get; set; }
    public int PartyGold { get; set; }
    public CampaignState Campaign { get; set; } = new();
    public SaveHeaderState Header { get; set; } = new();
    /// <summary>Character factory already read while the save was opened.</summary>
    public LsfDocument? Globals { get; init; }
    /// <summary>Character block already read while the save was opened.</summary>
    public NewAgeBlob? CharacterData { get; init; }
}

public sealed class ResourceEdit
{
    public required string ResourceId { get; init; }
    public required int Level { get; init; }
    public double? Current { get; set; }
    public double? Max { get; set; }
}

public sealed class CharacterEdit
{
    public required string EntityId { get; init; }
    public int? Experience { get; set; }
    public int? Level { get; set; }
    public AbilityScores? Abilities { get; set; }
    public AbilityScores? BaseAbilities { get; set; }
    public int? Gold { get; set; }
    public int? Approval { get; set; }
    public Dictionary<string, int>? StackAmounts { get; set; }
    public List<ItemAddition>? AddedItems { get; set; }
    public bool RemoveStartingItems { get; set; }
    public List<string> AddedFeats { get; set; } = new();
    public List<string> AddedBonusFeats { get; set; } = new();
    public List<string> AddedPassives { get; set; } = new();
    public List<string> RemovedPassives { get; set; } = new();
    public List<string> AddedTags { get; set; } = new();
    public List<string> RemovedTags { get; set; } = new();
    /// <summary>Must be true to save when a story tag (one that can affect quests) is added or removed.</summary>
    public bool ConfirmStoryTags { get; set; }
    /// <summary>Must be true to save when a racial trait is added; the warnings are shown first.</summary>
    public bool ConfirmRacialTraits { get; set; }
    public List<string> AddedSpells { get; set; } = new();
    public List<string> RemovedSpells { get; set; } = new();
    public List<ResourceEdit> ResourceEdits { get; set; } = new();
    /// <summary>Background change: the new background's id or name, or null to leave it.</summary>
    public string? NewBackground { get; set; }
    /// <summary>Must be true to save a background change (it changes skills, Inspiration goals and dialogue checks).</summary>
    public bool ConfirmBackgroundChange { get; set; }
    /// <summary>1.3.0-dev: replace the skill in recorded skill or Expertise picks.</summary>
    public List<SkillChange> SkillChanges { get; set; } = new();
    /// <summary>Level-ups the editor writes itself, in order (1.3.0-dev). Each must be backed by game-made evidence.</summary>
    public List<LevelUpPick> LevelUps { get; set; } = new();
    /// <summary>Templates of gear-set items the character already wears and keeps; a ring slot holding one is not reused.</summary>
    public List<string> EquipKeepTemplates { get; set; } = new();
}

public sealed class ItemAddition
{
    public required string Stats { get; init; }
    public string Template { get; init; } = "";
    public required string DisplayName { get; init; }
    public required int Amount { get; init; }
    /// <summary>"Equip it for me": the gear-set slot (helmet, ring1, meleeMain ...) to wear this item in. Empty = bags only.</summary>
    public string EquipGearSlot { get; set; } = "";
    /// <summary>Shown with the pending item: where it will go, or why it stays in the bags.</summary>
    public string EquipNote { get; set; } = "";
}

/// <summary>Where an item must be after "Equip it for me", checked when the new save is read back.</summary>
public sealed record EquipExpectation(string CharacterId, string ItemId, bool Worn, int Slot, byte[]? Wielded);

public sealed class SaveEditRequest
{
    /// <summary>Set by the save step: entity ids whose placement "Equip it for me" changed (moved items and that character's two inventories).
    /// Their references are checked by the equip readback instead of the unchanged-reference check.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public HashSet<string> EquipTouched { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<CharacterEdit> Characters { get; set; } = new();
    public int? Inspiration { get; set; }
    public int? Tadpoles { get; set; }
    public bool? HonourRuleset { get; set; }
    public string? Difficulty { get; set; }
    public int? PlayHours { get; set; }
    public int? PlayMinutes { get; set; }
    public bool SyncHeader { get; set; }
    public string? GameFolder { get; set; }
    /// <summary>Optional name for the new save. It must not already exist; nothing is overwritten.</summary>
    public string? NewSaveName { get; set; }
}

public sealed class ExportResult
{
    public required string BackupFolder { get; init; }
    public required string NewSaveFolder { get; init; }
    public required string NewSaveName { get; init; }
    /// <summary>Items asked for in this save, counting each stack or copy once.</summary>
    public int ItemsRequested { get; init; }
    /// <summary>Items that were written to the new save.</summary>
    public int ItemsAdded { get; init; }
    /// <summary>Items "Equip it for me" put on.</summary>
    public int ItemsEquipped { get; init; }
    /// <summary>What "Equip it for me" did: each item put on, what came off, what stayed in the bags and why, and warnings.</summary>
    public IReadOnlyList<string> EquipReport { get; init; } = Array.Empty<string>();
    /// <summary>Items the safety checks refused and left out. Empty when every item was added.</summary>
    public IReadOnlyList<SkippedItem> SkippedItems { get; init; } = Array.Empty<SkippedItem>();
    /// <summary>What a background change did, one line per character.</summary>
    public IReadOnlyList<string> BackgroundReport { get; init; } = Array.Empty<string>();
}

/// <summary>
/// One item that was left out of a save, with its in-game name and a plain
/// reason. <see cref="Detail"/> keeps the exact check message.
/// </summary>
public sealed class SkippedItem
{
    public required string DisplayName { get; init; }
    public string Template { get; init; } = "";
    public string Stats { get; init; } = "";
    public string CharacterName { get; init; } = "";
    public int Count { get; init; } = 1;
    public required string Reason { get; init; }
    public required string Detail { get; init; }
}
