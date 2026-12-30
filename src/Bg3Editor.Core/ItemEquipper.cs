using System.Text;

namespace Bg3Editor.Core;

/// <summary>An item a character is wearing, read from the equipment inventory.</summary>
public sealed class WornItem
{
    public required int Slot { get; init; }
    public required string EntityId { get; init; }
    public string Stats { get; init; } = "";
    public string Template { get; init; } = "";
    private string? _name;
    /// <summary>The item's in-game name when the library knows its template, else a friendly form of its stats name.</summary>
    public string? Name { get => _name ?? ItemCatalog.Friendly(Stats); init => _name = value; }
}

/// <summary>
/// Reads and writes where an item sits: in a character's equipment inventory (worn, with a slot
/// number) or in their bags. Writes only placement records: the two inventories' slot lists and
/// counters, the item's member record, and the Wielding / Wielded markers. It never writes ability
/// scores, hit points, spell books or action resources; the game rebuilds those from worn gear on load.
/// Same records as the experimental tool that made "Gear Bonus Test - Worn", which the game loaded and kept.
/// </summary>
public static class ItemEquipper
{
    public const string Wielding = "game.inventory.v0.WieldingComponent";
    public const string Wielded = "game.inventory.v0.WieldedComponent";
    private const string Container = "game.inventory.v1.ContainerComponent";
    private const string ContainerData = "game.inventory.v1.ContainerDataComponent";
    private const string Member = "game.inventory.v0.MemberComponent";
    private const string Owned = "game.inventory.v1.IsOwnedComponent";
    private const string Data = "game.inventory.v4.DataComponent";

    public sealed record Inventories(int Equipment, int Bags, string EquipmentId, string BagsId);

    private static string Guid(NewAgeBlob blob, ulong pointer) => new LarianGuid(blob.ReadData(pointer, 16).ToArray()).ToText();

    /// <summary>The character's equipment inventory and bags, or null when there is not exactly one of each.</summary>
    public static Inventories? FindInventories(NewAgeBlob blob, string characterId)
    {
        if (!blob.ByName.TryGetValue(Owned, out var owned) || owned.Owners == null) return null;
        var eq = new List<int>();
        var bags = new List<int>();
        for (int row = 0; row < owned.RowCount; row++)
        {
            int inv = owned.Owners[row];
            string owner;
            try { owner = Guid(blob, blob.ReadU64(Owned, row, 0)); } catch { continue; }
            if (!owner.Equals(characterId, StringComparison.OrdinalIgnoreCase)) continue;
            if (!blob.TryOwnerRow(Data, inv, out int dr)) continue;
            var d = blob.Row(Data, dr);
            if (d.Length < 10) continue;
            if (d[8] == 0x13 && d[9] == 0) eq.Add(inv);
            else if (d[8] == 0xFF && d[9] == 0xFF) bags.Add(inv);
        }
        if (eq.Count != 1 || bags.Count != 1) return null;
        return new Inventories(eq[0], bags[0], blob.Entities[eq[0]].ToText(), blob.Entities[bags[0]].ToText());
    }

    /// <summary>True when the inventory is a character's equipment inventory (worn gear).</summary>
    public static bool IsEquipmentInventory(NewAgeBlob blob, int inventory)
    {
        if (!blob.TryOwnerRow(Data, inventory, out int dr)) return false;
        var d = blob.Row(Data, dr);
        return d.Length >= 10 && d[8] == 0x13 && d[9] == 0;
    }

    /// <summary>The inventory and slot an item's member record names.</summary>
    public static (string Inventory, uint Slot)? MemberOf(NewAgeBlob blob, int item)
    {
        if (!blob.TryOwnerRow(Member, item, out int row)) return null;
        ulong at = blob.ReadU64(Member, row, 0);
        var md = blob.ReadData(at, 16);
        return (Guid(blob, BitConverter.ToUInt64(md[..8])), BitConverter.ToUInt32(md.Slice(8, 4)));
    }

    /// <summary>
    /// Real placement: the item sits in an equipment inventory. A Wielded marker alone only means
    /// the item was worn at some point and is now carried.
    /// </summary>
    public static bool IsWorn(NewAgeBlob blob, int item)
    {
        try
        {
            var m = MemberOf(blob, item);
            if (m == null) return false;
            return blob.EntityIndex.TryGetValue(m.Value.Inventory, out int inv) && IsEquipmentInventory(blob, inv);
        }
        catch { return false; }
    }

    /// <summary>"equipped" only when the item really sits in an equipment slot; otherwise "carried".</summary>
    public static string PlacementLabel(NewAgeBlob blob, int item) => IsWorn(blob, item) ? "equipped" : "carried";

    public static List<(ushort Key, ulong SlotData)> Entries(NewAgeBlob blob, int inventory)
    {
        var ct = blob.Row(Container, blob.OwnerRow(Container, inventory));
        ulong kb = BitConverter.ToUInt64(ct[..8]), ke = BitConverter.ToUInt64(ct.Slice(8, 8)), vb = BitConverter.ToUInt64(ct.Slice(16, 8));
        var list = new List<(ushort, ulong)>();
        if (kb == ulong.MaxValue || ke <= kb) return list;
        int n = (int)((ke - kb) / 2);
        for (int i = 0; i < n; i++)
            list.Add((BitConverter.ToUInt16(blob.ReadData(kb + (ulong)(2 * i), 2)), BitConverter.ToUInt64(blob.ReadData(vb + (ulong)(8 * i), 8))));
        return list;
    }

    public static string SlotItem(NewAgeBlob blob, ulong slotData) => Guid(blob, BitConverter.ToUInt64(blob.ReadData(slotData, 8)));

    /// <summary>What the character wears, by slot number. Stats and template come from the item factory.</summary>
    public static List<WornItem> ReadWorn(LsfDocument globals, NewAgeBlob blob, string characterId)
    {
        var inv = FindInventories(blob, characterId);
        var result = new List<WornItem>();
        if (inv == null) return result;
        var factory = new Dictionary<string, ItemAdder.FactoryItem>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in ItemAdder.ReadFactoryItems(globals)) factory.TryAdd(f.EntityId, f);
        foreach (var (key, sd) in Entries(blob, inv.Equipment))
        {
            string id = SlotItem(blob, sd);
            factory.TryGetValue(id, out var f);
            string template = f?.Template ?? "";
            string? name = GearPreviewBuilder.LibraryItem(template)?.DisplayName;
            result.Add(new WornItem { Slot = key, EntityId = id, Stats = f?.Stats ?? "", Template = template, Name = string.IsNullOrWhiteSpace(name) ? null : name });
        }
        return result.OrderBy(w => w.Slot).ToList();
    }

    /// <summary>True when the character has an active shapeshift record (wild shape, disguise and so on).</summary>
    public static bool IsShapeshifted(NewAgeBlob blob, int character)
    {
        const string table = "game.shapeshift.v6.ServerShapeshiftComponent";
        if (!blob.ByName.ContainsKey(table) || !blob.TryOwnerRow(table, character, out int row)) return false;
        var r = blob.Row(table, row);
        if (r.Length < 16) return true;
        ulong begin = BitConverter.ToUInt64(r[..8]), end = BitConverter.ToUInt64(r.Slice(8, 8));
        return !(begin == ulong.MaxValue && end == ulong.MaxValue) && end != begin;
    }

    /// <summary>
    /// The value the game writes in Wielded for items this character wore: the character's root
    /// template as a guid (Karlach 2c76687d-93a2-477b-8b18-8a14b549304c and so on). Null when it
    /// cannot be read, and then no Wielded marker is written.
    /// </summary>
    public static byte[]? WieldedValue(NewAgeBlob blob, int character)
    {
        const string table = "game.templates.v0.TemplateComponent";
        try
        {
            if (!blob.TryOwnerRow(table, character, out int row)) return null;
            var r = blob.Row(table, row);
            ulong p = BitConverter.ToUInt64(r[..8]);
            uint len = BitConverter.ToUInt32(r.Slice(8, 4));
            if (len != 36) return null;
            string text = Encoding.ASCII.GetString(blob.ReadData(p, 36));
            if (!System.Guid.TryParse(text, out _)) return null;
            return LarianGuid.Parse(text).Bytes;
        }
        catch { return null; }
    }

    private static void WriteContainer(NewAgeBlob blob, int inventory, List<(ushort Key, ulong SlotData)> list)
    {
        var keys = new byte[list.Count * 2];
        var vals = new byte[list.Count * 8];
        for (int i = 0; i < list.Count; i++)
        {
            BitConverter.GetBytes(list[i].Key).CopyTo(keys, 2 * i);
            BitConverter.GetBytes(list[i].SlotData).CopyTo(vals, 8 * i);
        }
        ulong kAt = list.Count == 0 ? ulong.MaxValue : blob.Append(keys);
        ulong vAt = list.Count == 0 ? ulong.MaxValue : blob.Append(vals);
        int row = blob.OwnerRow(Container, inventory);
        var t = blob.Require(Container);
        ulong rowAt = (ulong)(t.Start - NewAgeBlob.HeaderLength + row * t.RowLength);
        blob.WriteData(rowAt, BitConverter.GetBytes(kAt));
        blob.WriteData(rowAt + 8, BitConverter.GetBytes(list.Count == 0 ? kAt : kAt + (ulong)keys.Length));
        blob.WriteData(rowAt + 16, BitConverter.GetBytes(vAt));
        blob.WriteData(rowAt + 24, BitConverter.GetBytes(list.Count == 0 ? vAt : vAt + (ulong)vals.Length));
        blob.MarkChanged();
        // Container data: the lowest unused slot key, and the next position (highest position + 1).
        if (blob.TryOwnerRow(ContainerData, inventory, out int dr))
        {
            var used = list.Select(e => (int)e.Key).ToHashSet();
            int unused = 0;
            while (used.Contains(unused)) unused++;
            uint next = 0;
            foreach (var e in list) next = Math.Max(next, Position(blob, e.SlotData) + 1);
            var dt = blob.Require(ContainerData);
            ulong dAt = (ulong)(dt.Start - NewAgeBlob.HeaderLength + dr * dt.RowLength);
            blob.WriteData(dAt, BitConverter.GetBytes((ushort)unused));
            blob.WriteData(dAt + 4, BitConverter.GetBytes(next));
        }
    }

    private static uint Position(NewAgeBlob blob, ulong slotData) => BitConverter.ToUInt32(blob.ReadData(slotData, 16).Slice(8, 4));
    private static uint NextPosition(NewAgeBlob blob, int inventory)
    {
        uint next = 0;
        foreach (var e in Entries(blob, inventory)) next = Math.Max(next, Position(blob, e.SlotData) + 1);
        return next;
    }

    private static ulong FindSlotData(NewAgeBlob blob, int inventory, string itemId)
    {
        var m = Entries(blob, inventory).Where(e => SlotItem(blob, e.SlotData).Equals(itemId, StringComparison.OrdinalIgnoreCase)).ToList();
        if (m.Count != 1) throw new SaveFormatException("An item to equip is not listed exactly once in its inventory, so nothing was equipped.");
        return m[0].SlotData;
    }

    private static void SetMember(NewAgeBlob blob, int item, string inventoryId, uint slot)
    {
        ulong at = blob.ReadU64(Member, blob.OwnerRow(Member, item), 0);
        ulong ip = blob.EnsureReference(blob.Entities[blob.EntityIndex[inventoryId]]);
        blob.WriteData(at, BitConverter.GetBytes(ip));
        blob.WriteData(at + 8, BitConverter.GetBytes(slot));
    }

    private static void SetWielded(NewAgeBlob blob, int item, byte[]? value)
    {
        if (value == null || value.Length != 16) return;
        if (blob.TryOwnerRow(Wielded, item, out int row))
        {
            var t = blob.Require(Wielded);
            ulong at = (ulong)(t.Start - NewAgeBlob.HeaderLength + row * t.RowLength);
            blob.WriteData(at, value);
        }
        else if (!blob.ByName.ContainsKey(Wielded))
        {
            // Early saves, such as the Nautiloid at 0h 08m, have no Wielded table yet: the game
            // creates it the first time a worn item is taken off. The editor has no verified
            // record for that table, so it does not create one. Nothing is kept.
            throw new SaveFormatException("Equip it for me can't be used on this save yet: the game has not created its record of previously worn items (it does that the first time worn gear is taken off), which happens in very early saves such as the Nautiloid. Nothing was written. Add the gear set without Equip it for me, or play on, save again, and edit that later save.");
        }
        else
        {
            blob.AddRow(Wielded, item, value.ToArray());
        }
    }

    /// <summary>
    /// Moves a worn item into the same character's bags at the lowest free bag key. Removes its
    /// Wielding marker and records the wearer in Wielded, as the game does. Returns the bag key.
    /// </summary>
    public static ushort MoveWornToBags(NewAgeBlob blob, Inventories inv, string itemId, byte[]? wieldedValue)
    {
        int item = blob.EntityIndex[itemId];
        ulong sd = FindSlotData(blob, inv.Equipment, itemId);
        var eq = Entries(blob, inv.Equipment);
        eq.RemoveAll(e => e.SlotData == sd);
        WriteContainer(blob, inv.Equipment, eq);
        var bag = Entries(blob, inv.Bags);
        var used = bag.Select(e => (int)e.Key).ToHashSet();
        int key = 0;
        while (used.Contains(key)) key++;
        if (key > ushort.MaxValue) throw new SaveFormatException("The bags have no free slot, so nothing was equipped.");
        uint pos = NextPosition(blob, inv.Bags);
        blob.WriteData(sd + 8, BitConverter.GetBytes(pos));
        bag.Add(((ushort)key, sd));
        WriteContainer(blob, inv.Bags, bag);
        SetMember(blob, item, inv.BagsId, (uint)key);
        if (blob.TryOwnerRow(Wielding, item, out _)) blob.DropOwnedRow(Wielding, item);
        SetWielded(blob, item, wieldedValue);
        return (ushort)key;
    }

    /// <summary>Moves an item from the character's bags into an empty equipment slot.</summary>
    public static void PutOn(NewAgeBlob blob, Inventories inv, string characterId, string itemId, ushort slot)
    {
        int item = blob.EntityIndex[itemId];
        var m = MemberOf(blob, item) ?? throw new SaveFormatException("An item to equip has no inventory record, so nothing was equipped.");
        if (!m.Inventory.Equals(inv.BagsId, StringComparison.OrdinalIgnoreCase))
            throw new SaveFormatException("An item to equip is not in that character's bags, so nothing was equipped.");
        if (blob.TryOwnerRow(Wielding, item, out _))
            throw new SaveFormatException("An item to equip is already marked as worn, so nothing was equipped.");
        if (Entries(blob, inv.Equipment).Any(e => e.Key == slot))
            throw new SaveFormatException("An equipment slot that should be empty is in use, so nothing was equipped.");
        ulong sd = FindSlotData(blob, inv.Bags, itemId);
        var bag = Entries(blob, inv.Bags);
        bag.RemoveAll(e => e.SlotData == sd);
        WriteContainer(blob, inv.Bags, bag);
        uint pos = NextPosition(blob, inv.Equipment);
        blob.WriteData(sd + 8, BitConverter.GetBytes(pos));
        var eq = Entries(blob, inv.Equipment);
        eq.Add((slot, sd));
        WriteContainer(blob, inv.Equipment, eq);
        SetMember(blob, item, inv.EquipmentId, slot);
        if (blob.TryOwnerRow(Wielded, item, out _)) blob.DropOwnedRow(Wielded, item);
        ulong wearer = blob.EnsureReference(blob.Entities[blob.EntityIndex[characterId]]);
        blob.AddRow(Wielding, item, BitConverter.GetBytes(wearer));
    }
}
