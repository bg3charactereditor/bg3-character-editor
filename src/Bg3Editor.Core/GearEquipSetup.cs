namespace Bg3Editor.Core;

/// <summary>Connects a gear-set preview and a loaded save to the "Equip it for me" planner.</summary>
public static class GearEquipSetup
{
    public static EquipCharacter Character(LsfDocument? globals, NewAgeBlob? blob, PartyMember member)
    {
        var inv = blob == null ? null : ItemEquipper.FindInventories(blob, member.EntityId);
        return new EquipCharacter
        {
            Name = member.DisplayName,
            Race = member.Race ?? "",
            Classes = member.Classes.ToList(),
            Feats = member.Feats.Select(f => f.Name).Concat(member.BonusFeats.Select(f => f.Name)).ToList(),
            HasInventories = inv != null && globals != null,
            Shapeshifted = blob != null && ItemEquipper.IsShapeshifted(blob, member.EntityIndex),
            Worn = inv == null || globals == null ? new List<WornItem>() : ItemEquipper.ReadWorn(globals, blob!, member.EntityId)
        };
    }

    public static EquipCharacter Character(LoadedSave loaded, PartyMember member) => Character(loaded.Globals, loaded.CharacterData, member);

    /// <summary>The ticked items with their gear-set slot filled in, so the save step equips them.</summary>
    public static List<ItemAddition> CheckedAdditions(GearPreview preview, bool equip)
    {
        var list = new List<ItemAddition>();
        foreach (var row in preview.Rows.Where(r => !r.Empty && r.Checked && r.Available))
        {
            int before = list.Count;
            list.AddRange(GearPreviewBuilder.CheckedAdditions(new GearPreview { Build = preview.Build, Set = preview.Set, Rows = { row } }));
            if (equip && !row.Consumable && list.Count == before + 1) list[before].EquipGearSlot = row.Slot;
        }
        return list;
    }

    /// <summary>Templates of this set's items that are not being added (the character may already wear them).</summary>
    public static List<string> KeepTemplates(GearPreview preview) =>
        preview.Rows.Where(r => !r.Empty && !r.Consumable && !(r.Checked && r.Available) && r.Selected != null)
            .Select(r => r.Selected!.Template).Where(t => t.Length > 0).ToList();

    public static List<EquipRequest> Requests(IReadOnlyList<ItemAddition> additions)
    {
        var list = new List<EquipRequest>();
        for (int i = 0; i < additions.Count; i++)
            if (additions[i].EquipGearSlot.Length > 0)
                list.Add(new EquipRequest { Index = i, GearSlot = additions[i].EquipGearSlot, Template = additions[i].Template, Stats = additions[i].Stats, Name = additions[i].DisplayName });
        return list;
    }

    /// <summary>Plans the equip for preview and fills each addition's note.</summary>
    public static EquipPlan Plan(EquipCharacter character, List<ItemAddition> additions, IReadOnlyCollection<string> keep)
    {
        var plan = GearEquipPlanner.Plan(character, Requests(additions), keep);
        foreach (var d in plan.Decisions)
            additions[d.Request.Index].EquipNote = d.Outcome == EquipOutcome.Equip
                ? "Will be equipped: " + EquipSlots.Label(d.Slot)
                : "Stays in the bags" + (d.BagNote.Length > 0 ? ": " + d.BagNote.TrimEnd('.') : "");
        return plan;
    }
}
