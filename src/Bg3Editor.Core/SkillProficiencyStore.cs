namespace Bg3Editor.Core;

public enum SkillChoiceKind
{
    Proficiency,
    Expertise
}

/// <summary>
/// One skill the player picked in a level-up or character-creation choice, such as
/// "choose 2 Fighter skills" or the Bard's "choose 2 skills for Expertise".
/// </summary>
public sealed class SkillChoice
{
    public required SkillChoiceKind Kind { get; init; }
    public required int Skill { get; init; }
    /// <summary>The character level (1-based) of the level-up record that holds this choice.</summary>
    public required int CharacterLevel { get; init; }
    /// <summary>The class taken at that level.</summary>
    public required string LevelClassId { get; init; }
    /// <summary>Who offered the choice: 1 race, 2 subrace, 3 class, 4 subclass, 5 feat, 6 passive.</summary>
    public required int SourceType { get; init; }
    public required string SourceClassId { get; init; }
    public required int SourceLevel { get; init; }
    /// <summary>The skill list the game offered (SkillLists.lsx id).</summary>
    public required string ListId { get; init; }
    /// <summary>Position of this skill inside its choice (0-based).</summary>
    public required int Position { get; init; }
    /// <summary>How many skills that one choice holds.</summary>
    public required int ChoiceSize { get; init; }
    /// <summary>Stable key: level, kind, choice number, position.</summary>
    public required string Key { get; init; }
    internal int ProgressionSlotRow { get; init; }
    internal int CreationSlotRow { get; init; }

    public string SourceLabel => SkillProficiencyStore.SourceLabel(SourceType);
}

public sealed class SkillChoiceRead
{
    public bool Readable { get; init; }
    public string Note { get; init; } = "";
    public List<SkillChoice> Choices { get; init; } = new();
}

/// <summary>
/// Patch 8 does not save a character's final skill list. On load the game rebuilds it from
/// the class, race and background plus the choices the player made at character creation and
/// level-up. Those choices are the only skills the save records. Each level-up record
/// (game.character_creation.v3.LevelUpComponentData, written twice: under progression and under
/// character creation) points at a 112-byte LevelUpComponentSelectors row with seven ranges in
/// the game's LevelUpUpgrades order: feats, ability bonuses, skills, skill expertise, spells,
/// passives, equipment. A SkillSelector (40 bytes) or SkillExpertiseSelector (48 bytes) holds a
/// base-selector pointer, the skill list id at +8, and a range of SkillAddSlot rows at +24/+32.
/// Each SkillAddSlot points at a row of the game.character_creation.v1.ESkill value pool, which
/// holds the SkillId number.
/// </summary>
public static class SkillProficiencyStore
{
    public const string ProgressionTable = "game.progression.v3.LevelUpComponent";
    public const string CreationTable = "game.character_creation.v3.LevelUpComponent";
    public const string DataTable = "game.character_creation.v3.LevelUpComponentData";
    public const string SelectorsTable = "game.character_creation.v2.LevelUpComponentSelectors";
    public const string SkillSelectorTable = "game.character_creation.v2.SkillSelector";
    public const string ExpertiseSelectorTable = "game.character_creation.v2.SkillExpertiseSelector";
    public const string SlotTable = "game.character_creation.v1.SkillAddSlot";
    public const string ValueTable = "game.character_creation.v1.ESkill";
    public const string BaseSelectorTable = "game.character_creation.v2.BaseSelector";
    public const string MetaTable = "game.character_creation.v1.SelectorMeta";
    public const string OwnerTypeTable = "game.character_creation.v1.ESelectorOwnerType";

    private const int SelectorsOffset = 72;
    private const int SkillRange = 32;
    private const int ExpertiseRange = 48;
    private const ulong Empty = ulong.MaxValue;

    public static string SourceLabel(int type) => type switch
    {
        1 => "Race choice",
        2 => "Subrace choice",
        3 => "Class choice",
        4 => "Subclass choice",
        5 => "Feat choice",
        6 => "Passive choice",
        _ => "Level-up choice"
    };

    public static SkillChoiceRead Read(NewAgeBlob blob, int entity)
    {
        try
        {
            return ReadOrThrow(blob, entity);
        }
        catch (SaveFormatException ex)
        {
            return new SkillChoiceRead { Readable = false, Note = ex.Message };
        }
    }

    private static SkillChoiceRead ReadOrThrow(NewAgeBlob blob, int entity)
    {
        if (!blob.ByName.ContainsKey(DataTable) || !blob.ByName.ContainsKey(SelectorsTable))
            return new SkillChoiceRead { Readable = false, Note = "This save has no level-up records, so skill choices cannot be read." };
        if (!blob.TryOwnerRow(ProgressionTable, entity, out int progressionRow) || !blob.TryOwnerRow(CreationTable, entity, out int creationRow))
            return new SkillChoiceRead { Readable = false, Note = "This character has no level-up records in the save, so their skill choices cannot be changed." };

        var progression = PointerList(blob, ProgressionTable, progressionRow);
        var creation = PointerList(blob, CreationTable, creationRow);
        if (progression.Count == 0 || progression.Count != creation.Count)
            return new SkillChoiceRead { Readable = false, Note = "This character's two copies of the level-up records do not match, so skill choices were left alone." };

        var choices = new List<SkillChoice>();
        for (int level = 0; level < progression.Count; level++)
        {
            int pData = RowAt(blob, DataTable, progression[level]);
            int cData = RowAt(blob, DataTable, creation[level]);
            string pClass = GuidAt(blob.Row(DataTable, pData), 0);
            string cClass = GuidAt(blob.Row(DataTable, cData), 0);
            if (!pClass.Equals(cClass, StringComparison.OrdinalIgnoreCase))
                throw new SaveFormatException("The two copies of a level-up record name different classes, so skill choices were left alone.");

            foreach (var kind in new[] { SkillChoiceKind.Proficiency, SkillChoiceKind.Expertise })
            {
                var pSel = SelectorRows(blob, pData, kind);
                var cSel = SelectorRows(blob, cData, kind);
                if (pSel.Count != cSel.Count)
                    throw new SaveFormatException("The two copies of a level-up record hold different skill choices, so skill choices were left alone.");
                string table = kind == SkillChoiceKind.Proficiency ? SkillSelectorTable : ExpertiseSelectorTable;
                for (int s = 0; s < pSel.Count; s++)
                {
                    var pRow = blob.Row(table, pSel[s]);
                    var cRow = blob.Row(table, cSel[s]);
                    string pList = GuidAt(pRow, 8);
                    if (!pList.Equals(GuidAt(cRow, 8), StringComparison.OrdinalIgnoreCase))
                        throw new SaveFormatException("The two copies of a skill choice use different skill lists, so skill choices were left alone.");
                    var pSlots = SlotRows(blob, pRow);
                    var cSlots = SlotRows(blob, cRow);
                    if (pSlots.Count != cSlots.Count)
                        throw new SaveFormatException("The two copies of a skill choice hold a different number of skills, so skill choices were left alone.");
                    var (type, sourceClass, sourceLevel) = SelectorSource(blob, BitConverter.ToUInt64(pRow.Slice(0, 8)));
                    for (int i = 0; i < pSlots.Count; i++)
                    {
                        int pSkill = SlotValue(blob, pSlots[i]);
                        int cSkill = SlotValue(blob, cSlots[i]);
                        if (pSkill != cSkill)
                            throw new SaveFormatException("The two copies of a skill choice name different skills, so skill choices were left alone.");
                        choices.Add(new SkillChoice
                        {
                            Kind = kind,
                            Skill = pSkill,
                            CharacterLevel = level + 1,
                            LevelClassId = pClass,
                            SourceType = type,
                            SourceClassId = sourceClass,
                            SourceLevel = sourceLevel,
                            ListId = pList,
                            Position = i,
                            ChoiceSize = pSlots.Count,
                            Key = $"L{level + 1}:{(kind == SkillChoiceKind.Proficiency ? "P" : "E")}{s}:{i}",
                            ProgressionSlotRow = pSlots[i],
                            CreationSlotRow = cSlots[i]
                        });
                    }
                }
            }
        }
        return new SkillChoiceRead { Readable = true, Choices = choices };
    }

    /// <summary>
    /// Replaces one picked skill with another, in both copies of the level-up record, the same
    /// way picking a different skill at that level-up would have been recorded. The number of
    /// skills stays the same, so nothing in the save's layout changes except, when the new skill
    /// was never picked anywhere in this save, one new 8-byte row in the skill value pool.
    /// </summary>
    public static void Change(NewAgeBlob blob, int entity, string key, int newSkill)
    {
        if (!SkillNames.IsValid(newSkill))
            throw new SaveFormatException("That is not a Baldur's Gate 3 skill.");
        var read = Read(blob, entity);
        if (!read.Readable) throw new SaveFormatException(read.Note);
        var choice = read.Choices.FirstOrDefault(c => c.Key == key)
            ?? throw new SaveFormatException("That skill choice is no longer in the save, so it was not changed.");
        if (choice.Skill == newSkill) return;

        int valueRow = FindOrAddValue(blob, newSkill);
        ulong pointer = RowPointer(blob, ValueTable, valueRow);
        WriteSlot(blob, choice.ProgressionSlotRow, pointer);
        WriteSlot(blob, choice.CreationSlotRow, pointer);

        var again = Read(blob, entity);
        var check = again.Choices.FirstOrDefault(c => c.Key == key);
        if (!again.Readable || check == null || check.Skill != newSkill)
            throw new SaveFormatException($"{SkillNames.Name(newSkill)} was not stored on both level-up records, so the save was not kept.");
    }

    internal static int FindOrAddValue(NewAgeBlob blob, int skill)
    {
        var table = blob.Require(ValueTable);
        if (table.RowLength != 8)
            throw new SaveFormatException("This save's skill value list has an unexpected layout, so skills were not changed.");
        for (int row = 0; row < table.RowCount; row++)
        {
            if (blob.ReadU64(ValueTable, row, 0) == (ulong)skill) return row;
        }
        blob.AddRow(ValueTable, null, BitConverter.GetBytes((ulong)skill));
        int added = blob.Require(ValueTable).RowCount - 1;
        if (blob.ReadU64(ValueTable, added, 0) != (ulong)skill)
            throw new SaveFormatException("A skill could not be added to the save's skill value list, so the save was not kept.");
        return added;
    }

    private static void WriteSlot(NewAgeBlob blob, int slotRow, ulong pointer)
    {
        var table = blob.Require(SlotTable);
        if (table.RowLength != 8) throw new SaveFormatException("This save's skill slots have an unexpected layout.");
        BinaryUtil.WriteU64(blob.Bytes, table.Start + slotRow * table.RowLength, pointer);
        blob.MarkChanged();
    }

    private static ulong RowPointer(NewAgeBlob blob, string tableName, int row)
    {
        var table = blob.Require(tableName);
        return (ulong)(table.Start - NewAgeBlob.HeaderLength + row * table.RowLength);
    }

    private static List<int> SelectorRows(NewAgeBlob blob, int dataRow, SkillChoiceKind kind)
    {
        var rows = new List<int>();
        ulong selectorsPointer = blob.ReadU64(DataTable, dataRow, SelectorsOffset);
        if (selectorsPointer == Empty || selectorsPointer == 0) return rows;
        int selectorsRow = RowAt(blob, SelectorsTable, selectorsPointer);
        int rangeAt = kind == SkillChoiceKind.Proficiency ? SkillRange : ExpertiseRange;
        string table = kind == SkillChoiceKind.Proficiency ? SkillSelectorTable : ExpertiseSelectorTable;
        ulong begin = blob.ReadU64(SelectorsTable, selectorsRow, rangeAt);
        ulong end = blob.ReadU64(SelectorsTable, selectorsRow, rangeAt + 8);
        if (begin == Empty && end == Empty) return rows;
        if (end < begin || (end - begin) % 8 != 0 || end - begin > 8 * 64)
            throw new SaveFormatException("A level-up record's skill choice list could not be read.");
        if (!blob.ByName.ContainsKey(table))
            throw new SaveFormatException("A level-up record points at a skill choice table this save does not have.");
        for (ulong at = begin; at < end; at += 8)
            rows.Add(RowAt(blob, table, BitConverter.ToUInt64(blob.ReadData(at, 8))));
        return rows;
    }

    private static List<int> SlotRows(NewAgeBlob blob, ReadOnlySpan<byte> selector)
    {
        var rows = new List<int>();
        ulong begin = BitConverter.ToUInt64(selector.Slice(24, 8));
        ulong end = BitConverter.ToUInt64(selector.Slice(32, 8));
        if (begin == Empty && end == Empty) return rows;
        if (end < begin || (end - begin) % 8 != 0 || end - begin > 8 * SkillNames.Count)
            throw new SaveFormatException("A skill choice's slots could not be read.");
        if (end == begin) return rows;
        int first = RowAt(blob, SlotTable, begin);
        int count = (int)((end - begin) / 8);
        if (first + count > blob.Require(SlotTable).RowCount)
            throw new SaveFormatException("A skill choice's slots run past the end of the slot table.");
        for (int i = 0; i < count; i++) rows.Add(first + i);
        return rows;
    }

    private static int SlotValue(NewAgeBlob blob, int slotRow)
    {
        ulong pointer = blob.ReadU64(SlotTable, slotRow, 0);
        int valueRow = RowAt(blob, ValueTable, pointer);
        ulong value = blob.ReadU64(ValueTable, valueRow, 0);
        if (value >= SkillNames.Count)
            throw new SaveFormatException($"A skill choice holds an unknown skill number ({value}).");
        return (int)value;
    }

    private static (int Type, string ClassId, int Level) SelectorSource(NewAgeBlob blob, ulong basePointer)
    {
        try
        {
            int baseRow = RowAt(blob, BaseSelectorTable, basePointer);
            int metaRow = RowAt(blob, MetaTable, blob.ReadU64(BaseSelectorTable, baseRow, 0));
            var meta = blob.Row(MetaTable, metaRow);
            int typeRow = RowAt(blob, OwnerTypeTable, BitConverter.ToUInt64(meta.Slice(0, 8)));
            int type = (int)blob.ReadU64(OwnerTypeTable, typeRow, 0);
            return (type, GuidAt(meta, 8), (int)BitConverter.ToUInt32(meta.Slice(40, 4)));
        }
        catch (SaveFormatException)
        {
            return (0, FeatProgression.EmptyFeat, 0);
        }
    }

    private static List<ulong> PointerList(NewAgeBlob blob, string table, int row)
    {
        ulong begin = blob.ReadU64(table, row, 0);
        ulong end = blob.ReadU64(table, row, 8);
        var pointers = new List<ulong>();
        if (end <= begin || (end - begin) % 8 != 0 || end - begin > 8 * 64) return pointers;
        for (ulong at = begin; at < end; at += 8)
            pointers.Add(BitConverter.ToUInt64(blob.ReadData(at, 8)));
        return pointers;
    }

    /// <summary>The row a pointer names. Refuses a pointer that is not exactly the start of a row.</summary>
    internal static int RowAt(NewAgeBlob blob, string tableName, ulong pointer)
    {
        var table = blob.Require(tableName);
        if (pointer == Empty || pointer > int.MaxValue)
            throw new SaveFormatException($"A skill record pointer is empty ({tableName}).");
        int offset = blob.DataOffset(pointer);
        int relative = offset - table.Start;
        if (table.RowLength <= 0 || relative < 0 || relative % table.RowLength != 0 || relative / table.RowLength >= table.RowCount)
            throw new SaveFormatException($"A skill record points outside {tableName}.");
        return relative / table.RowLength;
    }

    private static string GuidAt(ReadOnlySpan<byte> record, int offset) =>
        new LarianGuid(record.Slice(offset, 16).ToArray()).ToText();
}
