namespace Bg3Editor.Core;

/// <summary>
/// Patch 8 stores spell slots, Warlock pact slots, and other class resources
/// in game.action_resources.v1.Component. Each character owns a range of
/// 64-byte records: resource GUID, level, a save stamp, current amount, and
/// maximum amount.
/// </summary>
public static class ActionResourceStore
{
    public const string Table = "game.action_resources.v1.Component";
    public const int RecordLength = 64;
    public const string SpellSlotId = "d136c5d9-0ff0-43da-acce-a74a07f8d6bf";
    public const string WarlockSlotId = "e9127b70-22b7-42a1-b172-d02f828f260a";
    public const string ShadowSlotId = "77fcde9b-9cda-4fbc-8806-393e26b2f3e1";

    public static List<ActionResourceValue> Read(NewAgeBlob blob, int entity, GameFeatCatalog? catalog)
    {
        var result = new List<ActionResourceValue>();
        if (!blob.TryOwnerRow(Table, entity, out int row)) return result;
        ulong begin = blob.ReadU64(Table, row, 0);
        ulong end = blob.ReadU64(Table, row, 8);
        if (end <= begin) return result;
        ulong bytes = end - begin;
        if (bytes % RecordLength != 0)
            throw new SaveFormatException("A character's action resources are not stored in the expected record size.");

        for (ulong at = begin; at < end; at += RecordLength)
        {
            var record = blob.ReadData(at, RecordLength);
            string id = new LarianGuid(record.Slice(0, 16).ToArray()).ToText();
            int level = BinaryUtil.I32(record, 16);
            double current = BinaryUtil.F64(record, 24);
            double max = BinaryUtil.F64(record, 32);
            result.Add(new ActionResourceValue
            {
                ResourceId = id,
                Name = ActionResourceNames.Display(id, catalog),
                Level = level,
                Current = current,
                Max = max,
                IsSpellSlot = id.Equals(SpellSlotId, StringComparison.OrdinalIgnoreCase)
                    || id.Equals(ShadowSlotId, StringComparison.OrdinalIgnoreCase),
                IsPactSlot = id.Equals(WarlockSlotId, StringComparison.OrdinalIgnoreCase)
            });
        }
        return result;
    }

    public static void Apply(NewAgeBlob blob, PartyMember member, ResourceEdit edit)
    {
        if (!blob.TryOwnerRow(Table, member.EntityIndex, out int row))
            throw new SaveFormatException($"{member.DisplayName} has no action resources to edit.");

        ulong begin = blob.ReadU64(Table, row, 0);
        ulong end = blob.ReadU64(Table, row, 8);
        if (end <= begin || (end - begin) % RecordLength != 0)
            throw new SaveFormatException($"{member.DisplayName}'s action resources could not be edited.");

        string wanted = NormalizeId(edit.ResourceId);
        for (ulong at = begin; at < end; at += RecordLength)
        {
            var record = blob.ReadData(at, RecordLength);
            string id = new LarianGuid(record.Slice(0, 16).ToArray()).ToText();
            int level = BinaryUtil.I32(record, 16);
            if (!id.Equals(wanted, StringComparison.OrdinalIgnoreCase) || level != edit.Level) continue;

            double current = edit.Current ?? BinaryUtil.F64(record, 24);
            double max = edit.Max ?? BinaryUtil.F64(record, 32);
            if (current < 0 || max < 0 || current > 99 || max > 99)
                throw new SaveFormatException("A resource count must be between 0 and 99.");
            if (current > max)
                throw new SaveFormatException("The current count cannot be higher than the maximum.");

            int absolute = blob.DataOffset(at);
            BinaryUtil.WriteF64(blob.Bytes, absolute + 24, current);
            BinaryUtil.WriteF64(blob.Bytes, absolute + 32, max);

            var again = blob.ReadData(at, RecordLength);
            if (BinaryUtil.F64(again, 24) != current || BinaryUtil.F64(again, 32) != max)
                throw new SaveFormatException("The resource count was not stored, so the save was not kept.");
            return;
        }

        throw new SaveFormatException($"{member.DisplayName} has no {ActionResourceNames.Display(wanted, null)} record for level {edit.Level}. This editor changes a slot the save already has. It will not add a new slot level.");
    }

    public static string NormalizeId(string text)
    {
        string trimmed = text.Trim();
        if (trimmed.Equals("SpellSlot", StringComparison.OrdinalIgnoreCase) || trimmed.Equals("Spell slots", StringComparison.OrdinalIgnoreCase))
            return SpellSlotId;
        if (trimmed.Equals("WarlockSpellSlot", StringComparison.OrdinalIgnoreCase) || trimmed.Equals("Pact", StringComparison.OrdinalIgnoreCase) || trimmed.Equals("Warlock pact slots", StringComparison.OrdinalIgnoreCase))
            return WarlockSlotId;
        if (trimmed.Equals("ShadowSpellSlot", StringComparison.OrdinalIgnoreCase))
            return ShadowSlotId;
        if (Guid.TryParse(trimmed, out _)) return trimmed.ToLowerInvariant();
        throw new SaveFormatException("A resource must be SpellSlot, WarlockSpellSlot, ShadowSpellSlot, or a stored resource name.");
    }

    public static string DisplayName(string id, GameFeatCatalog? catalog) =>
        ActionResourceNames.Display(id, catalog);
}
