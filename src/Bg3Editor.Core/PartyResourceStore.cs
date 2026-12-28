namespace Bg3Editor.Core;

/// <summary>
/// Party Inspiration and unspent Illithid power points are action resources on
/// the party entity. The GUIDs and the 64-byte record layout were read from
/// Patch 8 saves and match the game's ActionResourceDefinition entries.
/// </summary>
public static class PartyResourceStore
{
    public const string InspirationId = "a9c98304-08e7-44b5-aaf9-da2ef5a50672";
    public const string TadpoleId = "8b047f9c-ed68-4e00-87e0-c7eded6dcf09";
    public const string ShortRestId = "a24ca5e2-01e1-48fd-a4c8-79b8817f0a18";
    public const int InspirationCap = 4;
    public const int TadpoleCap = 99;

    public static int PartyEntity(NewAgeBlob blob)
    {
        var party = blob.Require("game.party.v0.ViewComponent");
        if (party.Owners == null || party.Owners.Length == 0)
            throw new SaveFormatException("This save has no party record.");
        return party.Owners[0];
    }

    public static int ReadAmount(NewAgeBlob blob, string resourceId)
    {
        if (!TryFind(blob, resourceId, out _, out var record)) return 0;
        double current = BinaryUtil.F64(record, 24);
        if (current < 0 || current > 10_000 || Math.Abs(current - Math.Round(current)) > 0.001)
            throw new SaveFormatException("A party resource count is not a whole number this editor can show.");
        return (int)Math.Round(current);
    }

    public static bool CanEdit(NewAgeBlob blob)
    {
        try
        {
            int party = PartyEntity(blob);
            return blob.TryOwnerRow(ActionResourceStore.Table, party, out _);
        }
        catch (SaveFormatException)
        {
            return false;
        }
    }

    /// <summary>
    /// Writes the requested amount. An existing record keeps its stamp and
    /// trailing bytes. A missing record is copied from the party Short Rest
    /// record, which every inspected Patch 8 save already has, and then given
    /// the Inspiration or Tadpole GUID and the flag byte those records use.
    /// Returns true when the party resource list grew and the blob must be packed.
    /// </summary>
    public static bool Apply(NewAgeBlob blob, string resourceId, int amount, int cap, string label)
    {
        if (amount < 0 || amount > cap)
            throw new SaveFormatException($"{label} must be between 0 and {cap}.");

        int party = PartyEntity(blob);
        if (!blob.TryOwnerRow(ActionResourceStore.Table, party, out int row))
            throw new SaveFormatException("This save has no party action resources to edit.");

        if (TryFind(blob, resourceId, out ulong at, out _))
        {
            WriteAmount(blob, at, amount);
            return false;
        }

        if (amount == 0) return false;

        if (!TryFind(blob, ShortRestId, out _, out var donor))
            throw new SaveFormatException($"This save has no party Short Rest record to copy, so {label} cannot be added.");

        var created = donor.ToArray();
        LarianGuid.Parse(resourceId).Bytes.CopyTo(created, 0);
        BinaryUtil.WriteI32(created, 40, 1);
        WriteAmountBytes(created, amount);

        ulong begin = blob.ReadU64(ActionResourceStore.Table, row, 0);
        ulong end = blob.ReadU64(ActionResourceStore.Table, row, 8);
        if (end < begin || (end - begin) % ActionResourceStore.RecordLength != 0)
            throw new SaveFormatException("The party action resources are not stored in the expected record size.");

        var (newBegin, newEnd) = blob.GrowSideArray(begin, end, created);
        row = blob.OwnerRow(ActionResourceStore.Table, party);
        var table = blob.Require(ActionResourceStore.Table);
        ulong rowAt = (ulong)(table.Start - NewAgeBlob.HeaderLength + row * table.RowLength);
        blob.WriteData(rowAt, BitConverter.GetBytes(newBegin));
        blob.WriteData(rowAt + 8, BitConverter.GetBytes(newEnd));

        if (ReadAmount(blob, resourceId) != amount)
            throw new SaveFormatException($"{label} was not stored, so the save was not kept.");
        return true;
    }

    private static void WriteAmount(NewAgeBlob blob, ulong at, int amount)
    {
        var record = blob.ReadData(at, ActionResourceStore.RecordLength).ToArray();
        WriteAmountBytes(record, amount);
        blob.WriteData(at, record);
        var again = blob.ReadData(at, ActionResourceStore.RecordLength);
        if ((int)Math.Round(BinaryUtil.F64(again, 24)) != amount || (int)Math.Round(BinaryUtil.F64(again, 32)) != amount)
            throw new SaveFormatException("The party resource count was not stored, so the save was not kept.");
    }

    private static void WriteAmountBytes(byte[] record, int amount)
    {
        BinaryUtil.WriteF64(record, 24, amount);
        BinaryUtil.WriteF64(record, 32, amount);
    }

    private static bool TryFind(NewAgeBlob blob, string resourceId, out ulong at, out ReadOnlySpan<byte> record)
    {
        at = 0;
        record = default;
        int party = PartyEntity(blob);
        if (!blob.TryOwnerRow(ActionResourceStore.Table, party, out int row)) return false;
        ulong begin = blob.ReadU64(ActionResourceStore.Table, row, 0);
        ulong end = blob.ReadU64(ActionResourceStore.Table, row, 8);
        if (end <= begin) return false;
        if ((end - begin) % ActionResourceStore.RecordLength != 0)
            throw new SaveFormatException("The party action resources are not stored in the expected record size.");

        string wanted = resourceId.ToLowerInvariant();
        for (ulong cursor = begin; cursor < end; cursor += ActionResourceStore.RecordLength)
        {
            var current = blob.ReadData(cursor, ActionResourceStore.RecordLength);
            string id = new LarianGuid(current.Slice(0, 16).ToArray()).ToText();
            if (!id.Equals(wanted, StringComparison.OrdinalIgnoreCase)) continue;
            at = cursor;
            record = current;
            return true;
        }
        return false;
    }
}
