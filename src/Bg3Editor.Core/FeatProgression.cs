namespace Bg3Editor.Core;

/// <summary>
/// Patch 8 stores each chosen feat as a GUID on the level-up record.
/// The same choice is written twice: once under progression and once under
/// character creation. Both copies are 96-byte records, and the feat GUID
/// sits at offset 32.
/// </summary>
public static class FeatProgression
{
    public const string ProgressionTable = "game.progression.v3.LevelUpComponent";
    public const string CreationTable = "game.character_creation.v3.LevelUpComponent";
    public const string DataTable = "game.character_creation.v3.LevelUpComponentData";
    public const int FeatOffset = 32;
    public const int ClassOffset = 0;
    public const string EmptyFeat = "00000000-0000-0000-0000-000000000000";

    // Class ids confirmed on the Forest save. Game data can name other classes.
    public const string FighterClass = "721dfac3-92d4-41f5-b773-b7072a86232f";
    public const string RogueClass = "e8b1eab0-ef11-40a2-8a0b-cee8d062bf2a";

    public sealed class LevelRecord
    {
        public required int CharacterLevel { get; init; }
        public required string ClassId { get; init; }
        public required int ClassLevel { get; init; }
        public required string FeatId { get; init; }
        public required int ProgressionDataIndex { get; init; }
        public required int CreationDataIndex { get; init; }
        public bool IsFeatLevel { get; init; }
    }

    public static List<LevelRecord> ReadLevels(NewAgeBlob blob, int entity, GameFeatCatalog? catalog)
    {
        var levels = new List<LevelRecord>();
        if (!blob.ByName.ContainsKey(DataTable)) return levels;
        if (!blob.TryOwnerRow(ProgressionTable, entity, out int progressionRow)) return levels;
        if (!blob.TryOwnerRow(CreationTable, entity, out int creationRow)) return levels;

        var progression = Pointers(blob, ProgressionTable, progressionRow);
        var creation = Pointers(blob, CreationTable, creationRow);
        if (progression.Count != creation.Count) return levels;

        var classCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < progression.Count; i++)
        {
            int progressionIndex = DataIndex(blob, progression[i]);
            int creationIndex = DataIndex(blob, creation[i]);
            var progressionRecord = blob.Row(DataTable, progressionIndex);
            var creationRecord = blob.Row(DataTable, creationIndex);
            string progressionFeat = GuidAt(progressionRecord, FeatOffset);
            string creationFeat = GuidAt(creationRecord, FeatOffset);
            string progressionClass = GuidAt(progressionRecord, ClassOffset);
            string creationClass = GuidAt(creationRecord, ClassOffset);
            if (!progressionFeat.Equals(creationFeat, StringComparison.OrdinalIgnoreCase)
                || !progressionClass.Equals(creationClass, StringComparison.OrdinalIgnoreCase))
            {
                return new List<LevelRecord>();
            }

            classCounts.TryGetValue(progressionClass, out int classLevel);
            classLevel++;
            classCounts[progressionClass] = classLevel;
            levels.Add(new LevelRecord
            {
                CharacterLevel = i + 1,
                ClassId = progressionClass,
                ClassLevel = classLevel,
                FeatId = progressionFeat,
                ProgressionDataIndex = progressionIndex,
                CreationDataIndex = creationIndex,
                IsFeatLevel = GrantsFeat(progressionClass, classLevel, catalog)
            });
        }
        return levels;
    }

    public static List<CharacterFeat> ReadFeats(NewAgeBlob blob, int entity, GameFeatCatalog? catalog)
    {
        var feats = new List<CharacterFeat>();
        foreach (var level in ReadLevels(blob, entity, catalog))
        {
            if (level.FeatId == EmptyFeat) continue;
            var known = catalog?.Find(level.FeatId);
            feats.Add(new CharacterFeat
            {
                Id = level.FeatId,
                Name = FeatNames.Display(level.FeatId, catalog),
                CharacterLevel = level.CharacterLevel,
                Description = known?.Description ?? ""
            });
        }
        return feats;
    }

    public static int CountFreeSlots(IReadOnlyList<LevelRecord> levels) =>
        levels.Count(level => level.IsFeatLevel && level.FeatId == EmptyFeat);

    public static string Note(IReadOnlyList<LevelRecord> levels, bool copiesAgree)
    {
        if (!copiesAgree || levels.Count == 0)
            return "This character's feat records could not be read, so a feat cannot be added into a feat choice. A passive feat can still be added as a bonus feat when the save has a script passive list.";
        int free = CountFreeSlots(levels);
        if (free == 0)
            return "This character has no empty feat choice in the save. A feat can be added into a feat choice only when the save already has that feat level, such as class level 4, 8, or 12. Raising the offered level does not create that record. A passive feat can still be added as a bonus feat.";
        string slots = free == 1
            ? "One empty feat choice is available. A feat that needs an extra choice, such as Ability Improvement, cannot be added here."
            : $"{free} empty feat choices are available. A feat that needs an extra choice, such as Ability Improvement, cannot be added here.";
        return slots + " A passive feat can also be added as a bonus feat.";
    }

    public static void AddBonusFeat(NewAgeBlob blob, PartyMember member, GameFeat feat, GameFeatCatalog catalog)
    {
        if (!string.IsNullOrWhiteSpace(feat.Selectors))
            throw new SaveFormatException($"{FeatNames.Display(feat.Id, catalog)} needs an extra choice, such as an ability or a spell. This editor will not add that feat as a bonus feat.");
        if (feat.PassiveNames.Length == 0)
            throw new SaveFormatException($"{FeatNames.Display(feat.Id, catalog)} does not grant a passive this editor can write, so it cannot be added as a bonus feat.");

        var chosen = ReadFeats(blob, member.EntityIndex, catalog);
        if (chosen.Any(owned => owned.Id.Equals(feat.Id, StringComparison.OrdinalIgnoreCase)) && !feat.CanTakeMultiple)
            throw new SaveFormatException($"{member.DisplayName} already has {FeatNames.Display(feat.Id, catalog)}.");

        var script = ScriptPassiveStore.Read(blob, member.EntityIndex);
        if (feat.PassiveNames.All(passive => script.Any(name => name.Equals(passive, StringComparison.OrdinalIgnoreCase))))
            throw new SaveFormatException($"{member.DisplayName} already has {FeatNames.Display(feat.Id, catalog)} as a bonus feat.");

        foreach (var passive in feat.PassiveNames)
        {
            if (script.Any(name => name.Equals(passive, StringComparison.OrdinalIgnoreCase))) continue;
            ScriptPassiveStore.Add(blob, member.EntityIndex, passive, member.DisplayName);
            script = ScriptPassiveStore.Read(blob, member.EntityIndex);
        }

        var again = ScriptPassiveStore.Read(blob, member.EntityIndex);
        if (!feat.PassiveNames.All(passive => again.Any(name => name.Equals(passive, StringComparison.OrdinalIgnoreCase))))
            throw new SaveFormatException($"{FeatNames.Display(feat.Id, catalog)} was not stored as a bonus feat, so the save was not kept.");

        var levels = ReadLevels(blob, member.EntityIndex, catalog);
        if (levels.Any(level => level.FeatId.Equals(feat.Id, StringComparison.OrdinalIgnoreCase)) && !chosen.Any(owned => owned.Id.Equals(feat.Id, StringComparison.OrdinalIgnoreCase)))
            throw new SaveFormatException("A bonus feat changed a level-up record, so the save was not kept.");
    }

    public static void AddFeat(NewAgeBlob blob, PartyMember member, GameFeat feat, GameFeatCatalog catalog)
    {
        if (!string.IsNullOrWhiteSpace(feat.Selectors))
            throw new SaveFormatException($"{FeatNames.Display(feat.Id, catalog)} needs an extra choice, such as an ability or a passive. This editor will not add that feat.");

        var levels = ReadLevels(blob, member.EntityIndex, catalog);
        if (levels.Count == 0)
            throw new SaveFormatException($"{member.DisplayName}'s feat records could not be read, so the feat was not added.");

        bool already = levels.Any(level => level.FeatId.Equals(feat.Id, StringComparison.OrdinalIgnoreCase));
        if (already && !feat.CanTakeMultiple)
            throw new SaveFormatException($"{member.DisplayName} already has {FeatNames.Display(feat.Id, catalog)}.");
        var script = ScriptPassiveStore.Read(blob, member.EntityIndex);
        if (!feat.CanTakeMultiple && feat.PassiveNames.Length > 0
            && feat.PassiveNames.All(passive => script.Any(name => name.Equals(passive, StringComparison.OrdinalIgnoreCase))))
            throw new SaveFormatException($"{member.DisplayName} already has {FeatNames.Display(feat.Id, catalog)} as a bonus feat.");

        var slot = levels.FirstOrDefault(level => level.IsFeatLevel && level.FeatId == EmptyFeat)
            ?? throw new SaveFormatException($"{member.DisplayName} has no empty feat choice. A feat can be added only into a feat level already recorded in the save. {member.DisplayName} is level {member.Level}, and this save has no unused feat level for that character.");

        WriteFeat(blob, slot.ProgressionDataIndex, feat.Id);
        WriteFeat(blob, slot.CreationDataIndex, feat.Id);

        var again = ReadLevels(blob, member.EntityIndex, catalog);
        if (!again.Any(level => level.CharacterLevel == slot.CharacterLevel && level.FeatId.Equals(feat.Id, StringComparison.OrdinalIgnoreCase)))
            throw new SaveFormatException($"{FeatNames.Display(feat.Id, catalog)} was not stored on both feat records, so the save was not kept.");
    }

    public static bool GrantsFeat(string classId, int classLevel, GameFeatCatalog? catalog)
    {
        if (catalog != null && catalog.TryFeatLevels(classId, out var levels))
            return levels.Contains(classLevel);

        if (classLevel is 4 or 8 or 12) return true;
        string? name = catalog?.ClassName(classId);
        if (classLevel == 6 && (classId.Equals(FighterClass, StringComparison.OrdinalIgnoreCase) || string.Equals(name, "Fighter", StringComparison.OrdinalIgnoreCase)))
            return true;
        if (classLevel == 10 && (classId.Equals(RogueClass, StringComparison.OrdinalIgnoreCase) || string.Equals(name, "Rogue", StringComparison.OrdinalIgnoreCase)))
            return true;
        return false;
    }

    private static void WriteFeat(NewAgeBlob blob, int dataIndex, string featId)
    {
        var table = blob.Require(DataTable);
        var bytes = LarianGuid.Parse(featId).Bytes;
        bytes.CopyTo(blob.Bytes.AsSpan(table.Start + dataIndex * table.RowLength + FeatOffset, 16));
    }

    private static List<ulong> Pointers(NewAgeBlob blob, string table, int row)
    {
        ulong begin = blob.ReadU64(table, row, 0);
        ulong end = blob.ReadU64(table, row, 8);
        var pointers = new List<ulong>();
        if (end <= begin || (end - begin) % 8 != 0) return pointers;
        for (ulong at = begin; at < end; at += 8)
            pointers.Add(BitConverter.ToUInt64(blob.ReadData(at, 8)));
        return pointers;
    }

    private static int DataIndex(NewAgeBlob blob, ulong pointer)
    {
        var table = blob.Require(DataTable);
        int offset = blob.DataOffset(pointer);
        if (offset < table.Start || table.RowLength <= 0)
            throw new SaveFormatException("A level-up record is outside the feat table.");
        int index = (offset - table.Start) / table.RowLength;
        if (index < 0 || index >= table.RowCount || (offset - table.Start) % table.RowLength != 0)
            throw new SaveFormatException("A level-up record is outside the feat table.");
        return index;
    }

    private static string GuidAt(ReadOnlySpan<byte> record, int offset) =>
        new LarianGuid(record.Slice(offset, 16).ToArray()).ToText();
}
