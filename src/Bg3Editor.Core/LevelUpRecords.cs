using System.Text;

namespace Bg3Editor.Core;

/// <summary>
/// Reads the level-up history the game keeps for each character (Patch 8 saves).
///
/// Evidence (game-made saves, see docs/LEVELUP-FORMAT.md):
/// - game.progression.v3.LevelUpComponent (owned, 16 bytes) holds a begin/end pair of an array of
///   8-byte pointers, one per character level, each pointing at a 96-byte
///   game.character_creation.v3.LevelUpComponentData row.
/// - Characters that went through character creation (origins and custom characters) have a second,
///   identical copy under game.character_creation.v3.LevelUpComponent with its own rows.
/// - LevelUpComponentData: class GUID @0, subclass GUID @16 (only on the level the subclass was
///   picked), feat GUID @32, the CharacterCreationAccessorySet GUID @48 (set on level 1, and on a level that
///   adds a passive with a look such as Wildheart's Animal Heart; see LevelUpTable.AccessorySetFor), pointer @64 to a
///   LevelUpComponentAbilities row (begin/end of 28 zero bytes), pointer @72 to a
///   LevelUpComponentSelectors row, and 16 bytes of FF @80.
/// - LevelUpComponentSelectors (112 bytes) is seven begin/end pairs, FF when empty:
///   0 AbilitySelector (Ability Improvement and +1 feats), 1 AbilityBonusSelector, 2 SkillSelector,
///   3 SkillExpertiseSelector, 4 SpellSelector, 5 PassiveSelector, 6 EquipmentSelector.
/// </summary>
public static class LevelUpRecords
{
    public const string ProgressionTable = "game.progression.v3.LevelUpComponent";
    public const string CreationTable = "game.character_creation.v3.LevelUpComponent";
    public const string DataTable = "game.character_creation.v3.LevelUpComponentData";
    public const string AbilitiesTable = "game.character_creation.v0.LevelUpComponentAbilities";
    public const string SelectorsTable = "game.character_creation.v2.LevelUpComponentSelectors";
    public const string ClassesTable = "game.stats.v0.ClassesComponent";
    public const string LevelTable = "game.stats.v0.LevelComponent";
    public const string AvailableLevelTable = "game.experience.v0.AvailableLevelComponent";
    public const string CanLevelUpTable = "game.experience.v0.CanLevelUpComponent";
    public const int DataRowLength = 96;
    public const int AbilitiesRowLength = 16;
    public const int SelectorsRowLength = 112;
    public const int AbilityArrayLength = 28;
    public const int ClassEntryLength = 40;
    public const string EmptyGuid = "00000000-0000-0000-0000-000000000000";

    public static readonly string[] SelectorKinds =
    {
        "Ability improvement", "Ability bonus", "Skill", "Expertise", "Spell", "Passive", "Equipment"
    };

    private static readonly string[] Abilities = { "None", "Strength", "Dexterity", "Constitution", "Intelligence", "Wisdom", "Charisma" };

    // Skill order as the game numbers it (display only; see the format notes).
    private static readonly string[] Skills =
    {
        "Deception", "Intimidation", "Performance", "Persuasion", "Acrobatics", "Sleight of Hand", "Stealth",
        "Arcana", "History", "Investigation", "Nature", "Religion", "Athletics", "Animal Handling", "Insight",
        "Medicine", "Perception", "Survival"
    };

    public sealed record LevelChoice(string Kind, IReadOnlyList<string> Values);

    public sealed class LevelEntry
    {
        public required int CharacterLevel { get; init; }
        public required string ClassId { get; init; }
        public required int ClassLevel { get; init; }
        public required string SubclassId { get; init; }
        public required string FeatId { get; init; }
        public required List<LevelChoice> Choices { get; init; }
        public bool HasSelectors => Choices.Count > 0;
    }

    public sealed record ClassEntry(string ClassId, string SubclassId, int Level, int Offset);

    public static bool CanRead(NewAgeBlob blob) =>
        blob.ByName.TryGetValue(DataTable, out var data) && data.RowLength == DataRowLength
        && blob.ByName.TryGetValue(AbilitiesTable, out var ab) && ab.RowLength == AbilitiesRowLength
        && blob.ByName.TryGetValue(SelectorsTable, out var sel) && sel.RowLength == SelectorsRowLength
        && blob.ByName.TryGetValue(ProgressionTable, out var prog) && prog.RowLength == 16 && prog.Owners != null;

    public static List<ulong> RecordPointers(NewAgeBlob blob, string table, int entity)
    {
        var list = new List<ulong>();
        if (!blob.TryOwnerRow(table, entity, out int row)) return list;
        ulong begin = blob.ReadU64(table, row, 0), end = blob.ReadU64(table, row, 8);
        if (begin == ulong.MaxValue || end <= begin) return list;
        if ((end - begin) % 8 != 0 || end - begin > 8 * 64)
            throw new SaveFormatException("A level-up list in this save is not a verified pointer list, so it was not read.");
        var bytes = blob.ReadData(begin, (int)(end - begin)).ToArray();
        for (int i = 0; i < bytes.Length; i += 8) list.Add(BitConverter.ToUInt64(bytes, i));
        return list;
    }

    public static int RowOf(NewAgeBlob blob, string tableName, ulong pointer)
    {
        var table = blob.Require(tableName);
        int offset = blob.DataOffset(pointer) - table.Start;
        if (offset < 0 || offset % table.RowLength != 0 || offset / table.RowLength >= table.RowCount)
            throw new SaveFormatException("A level-up record points outside its table, so it was not read.");
        return offset / table.RowLength;
    }

    public static List<LevelEntry> Read(NewAgeBlob blob, int entity)
    {
        var result = new List<LevelEntry>();
        if (!CanRead(blob)) return result;
        var pointers = RecordPointers(blob, ProgressionTable, entity);
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < pointers.Count; i++)
        {
            int row = RowOf(blob, DataTable, pointers[i]);
            var rec = blob.Row(DataTable, row).ToArray();
            string classId = Guid(rec, 0);
            counts[classId] = counts.GetValueOrDefault(classId) + 1;
            result.Add(new LevelEntry
            {
                CharacterLevel = i + 1,
                ClassId = classId,
                ClassLevel = counts[classId],
                SubclassId = Guid(rec, 16),
                FeatId = Guid(rec, 32),
                Choices = ReadChoices(blob, BitConverter.ToUInt64(rec, 72))
            });
        }
        return result;
    }

    public static List<ClassEntry> ReadClasses(NewAgeBlob blob, int entity)
    {
        var list = new List<ClassEntry>();
        if (!blob.TryOwnerRow(ClassesTable, entity, out int row)) return list;
        ulong begin = blob.ReadU64(ClassesTable, row, 0), end = blob.ReadU64(ClassesTable, row, 8);
        if (begin == ulong.MaxValue || end <= begin) return list;
        if ((end - begin) % ClassEntryLength != 0 || end - begin > ClassEntryLength * 12)
            throw new SaveFormatException("This character's class list is not a verified layout, so it was not read.");
        var bytes = blob.ReadData(begin, (int)(end - begin)).ToArray();
        for (int i = 0; i < bytes.Length; i += ClassEntryLength)
            list.Add(new ClassEntry(Guid(bytes, i), Guid(bytes, i + 16), (int)BitConverter.ToUInt32(bytes, i + 32), (int)(begin + (ulong)i)));
        return list;
    }

    private static List<LevelChoice> ReadChoices(NewAgeBlob blob, ulong selectorsPointer)
    {
        var choices = new List<LevelChoice>();
        int row = RowOf(blob, SelectorsTable, selectorsPointer);
        var sel = blob.Row(SelectorsTable, row).ToArray();
        for (int slot = 0; slot < 7; slot++)
        {
            ulong begin = BitConverter.ToUInt64(sel, slot * 16), end = BitConverter.ToUInt64(sel, slot * 16 + 8);
            if (begin == ulong.MaxValue || end <= begin) continue;
            if ((end - begin) % 8 != 0 || end - begin > 8 * 32) continue;
            var list = blob.ReadData(begin, (int)(end - begin)).ToArray();
            for (int i = 0; i < list.Length; i += 8)
            {
                var values = SelectorValues(blob, BitConverter.ToUInt64(list, i));
                choices.Add(new LevelChoice(SelectorKinds[slot], values));
            }
        }
        return choices;
    }

    /// <summary>Reads the add and replace slots a selector row points at (begin/end pairs from offset 24).</summary>
    private static List<string> SelectorValues(NewAgeBlob blob, ulong selectorPointer)
    {
        var values = new List<string>();
        var (table, row) = Locate(blob, selectorPointer);
        if (table == null) return values;
        var data = blob.Row(table.Name, row).ToArray();
        for (int off = 24; off + 16 <= data.Length; off += 16)
        {
            ulong begin = BitConverter.ToUInt64(data, off), end = BitConverter.ToUInt64(data, off + 8);
            if (begin == ulong.MaxValue || end <= begin) continue;
            var (slotTable, firstRow) = Locate(blob, begin);
            if (slotTable == null || !slotTable.Name.Contains("Slot", StringComparison.Ordinal)) continue;
            int count = (int)((end - begin) / (ulong)slotTable.RowLength);
            for (int k = 0; k < count && firstRow + k < slotTable.RowCount; k++)
                values.Add(SlotText(blob, slotTable, firstRow + k));
        }
        return values;
    }

    private static string SlotText(NewAgeBlob blob, NewAgeTable table, int row)
    {
        var data = blob.Row(table.Name, row).ToArray();
        switch (table.Name)
        {
            case "game.character_creation.v1.StringViewAddSlot":
                return View(blob, data, 0);
            case "game.character_creation.v1.StringViewReplaceSlot":
                return View(blob, data, 16) + " (replaces " + View(blob, data, 0) + ")";
            case "game.character_creation.v1.AbilityAddSlot":
                return EnumText(blob, BitConverter.ToUInt64(data, 0), Abilities);
            case "game.character_creation.v1.SkillAddSlot":
                return EnumText(blob, BitConverter.ToUInt64(data, 0), Skills);
            default:
                return "?";
        }
    }

    private static string View(NewAgeBlob blob, byte[] data, int at)
    {
        ulong ptr = BitConverter.ToUInt64(data, at), len = BitConverter.ToUInt64(data, at + 8);
        if (len == 0 || len > 256) return "";
        return Encoding.UTF8.GetString(blob.ReadData(ptr, (int)len));
    }

    private static string EnumText(NewAgeBlob blob, ulong pointer, string[] names)
    {
        var (table, row) = Locate(blob, pointer);
        if (table == null) return "?";
        long value = (long)blob.ReadU64(table.Name, row, 0);
        return value >= 0 && value < names.Length ? names[value] : "#" + value;
    }

    private static (NewAgeTable? Table, int Row) Locate(NewAgeBlob blob, ulong pointer)
    {
        if (pointer == 0 || pointer == ulong.MaxValue || pointer >= blob.DataSize) return (null, -1);
        int abs = NewAgeBlob.HeaderLength + (int)pointer;
        foreach (var t in blob.Tables)
        {
            if (t.RowLength <= 0 || t.RowCount == 0) continue;
            int start = t.Start, end = t.Start + t.RowLength * t.RowCount;
            if (abs >= start && abs < end && (abs - start) % t.RowLength == 0) return (t, (abs - start) / t.RowLength);
        }
        return (null, -1);
    }

    public static string Guid(byte[] data, int offset) => new LarianGuid(data.AsSpan(offset, 16).ToArray()).ToText();

    /// <summary>One plain-English line per level, for the level history list.</summary>
    public static string Describe(LevelEntry entry, GameFeatCatalog? catalog)
    {
        var sb = new StringBuilder();
        sb.Append("Level ").Append(entry.CharacterLevel).Append(": ")
          .Append(LevelUpRules.ClassName(entry.ClassId, catalog)).Append(' ').Append(entry.ClassLevel);
        if (entry.SubclassId != EmptyGuid) sb.Append(", chose ").Append(LevelUpRules.SubclassName(entry.SubclassId));
        if (entry.FeatId != EmptyGuid) sb.Append(", feat ").Append(FeatNames.Display(entry.FeatId, catalog));
        foreach (var choice in entry.Choices)
        {
            var shown = choice.Values.Select(v => choice.Kind is "Spell" or "Passive" ? NiceName(v) : v).ToList();
            sb.Append("; ").Append(choice.Kind.ToLowerInvariant()).Append(": ").Append(shown.Count == 0 ? "(none)" : string.Join(", ", shown));
        }
        return sb.ToString();
    }

    private static string NiceName(string value)
    {
        int at = value.IndexOf(" (replaces ", StringComparison.Ordinal);
        if (at >= 0) return NiceName(value[..at]) + " (replaces " + NiceName(value[(at + 11)..].TrimEnd(')')) + ")";
        string spell = SpellNames.Display(value);
        if (!string.IsNullOrWhiteSpace(spell) && spell != value) return spell;
        return PassiveNames.Display(value);
    }
}
