using System.Text;

namespace Bg3Editor.Core;

/// <summary>
/// Switchable passives, such as Non-Lethal Attacks. The owned row is two
/// ranges: 16-byte name views, then one on/off byte per name.
/// </summary>
public static class ToggledPassiveStore
{
    public const string Table = "game.passives.v0.ToggledPassivesComponent";

    public static List<ToggledPassive> Read(NewAgeBlob blob, int entity)
    {
        var result = new List<ToggledPassive>();
        if (!blob.ByName.TryGetValue(Table, out var table) || table.RowLength != 32 || table.Owners == null)
            return result;
        if (!blob.TryOwnerRow(Table, entity, out int row)) return result;

        ulong nameBegin = blob.ReadU64(Table, row, 0);
        ulong nameEnd = blob.ReadU64(Table, row, 8);
        ulong flagBegin = blob.ReadU64(Table, row, 16);
        ulong flagEnd = blob.ReadU64(Table, row, 24);
        if (nameBegin == ulong.MaxValue || nameEnd <= nameBegin) return result;
        if ((nameEnd - nameBegin) % 16 != 0) return result;
        int count = (int)((nameEnd - nameBegin) / 16);
        bool flagsOk = flagBegin != ulong.MaxValue && flagEnd >= flagBegin && flagEnd - flagBegin == (ulong)count;

        for (int i = 0; i < count; i++)
        {
            var view = blob.ReadData(nameBegin + (ulong)(i * 16), 16);
            ulong pointer = BinaryUtil.U64(view, 0);
            uint length = BinaryUtil.U32(view, 8);
            if (length == 0 || length > 120 || pointer > blob.DataSize || length > blob.DataSize - pointer)
                continue;
            string id = Encoding.UTF8.GetString(blob.ReadData(pointer, (int)length));
            if (string.IsNullOrWhiteSpace(id)) continue;
            bool on = true;
            if (flagsOk)
                on = blob.ReadData(flagBegin + (ulong)i, 1)[0] != 0;
            result.Add(new ToggledPassive
            {
                Id = id,
                Name = PassiveNames.Display(id),
                Enabled = on
            });
        }
        return result;
    }
}
