namespace Bg3Editor.Core;

/// <summary>
/// Fail-closed readback for "Equip it for me". Run on the written save before it is kept:
/// every equipped item is in its owner's equipment slot with a Wielding marker naming the owner,
/// every item that came off is in the same character's bags without Wielding, slot keys are unique,
/// no other item moved, and no character's scores, hit points, level, spells, resources, feats,
/// passives or tags changed unless the same save asked for that change.
/// </summary>
public static class EquipReadback
{
    private const string Member = "game.inventory.v0.MemberComponent";

    private static Dictionary<string, (string Inventory, uint Slot)> Placements(NewAgeBlob blob)
    {
        var map = new Dictionary<string, (string, uint)>(StringComparer.OrdinalIgnoreCase);
        if (!blob.ByName.TryGetValue(Member, out var table) || table.Owners == null) return map;
        for (int row = 0; row < table.RowCount; row++)
        {
            int item = table.Owners[row];
            var m = ItemEquipper.MemberOf(blob, item);
            if (m != null) map[blob.Entities[item].ToText()] = m.Value;
        }
        return map;
    }

    private static string? WieldingGuid(NewAgeBlob blob, int item)
    {
        if (!blob.TryOwnerRow(ItemEquipper.Wielding, item, out int row)) return null;
        ulong p = blob.ReadU64(ItemEquipper.Wielding, row, 0);
        return new LarianGuid(blob.ReadData(p, 16).ToArray()).ToText();
    }

    private static void Fail(string why) => throw new SaveFormatException(why + " The equipped copy was not kept.");

    public static void Verify(LoadedSave before, LoadedSave after, SaveEditRequest edits, IReadOnlyList<EquipExpectation> expectations)
    {
        var bb = before.CharacterData ?? throw new SaveFormatException("The original save could not be read back.");
        var ab = after.CharacterData ?? throw new SaveFormatException("The new save could not be read back.");
        InventoryGuard.Validate(ab);
        var pb = Placements(bb);
        var pa = Placements(ab);
        var expected = new Dictionary<string, EquipExpectation>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in expectations) expected[e.ItemId] = e;

        // 1. Each equipped or moved item is where the plan put it.
        foreach (var e in expectations)
        {
            var inv = ItemEquipper.FindInventories(ab, e.CharacterId);
            if (inv == null) Fail("A character's equipment or bags could not be found in the new save.");
            if (!ab.EntityIndex.TryGetValue(e.ItemId, out int item) || !pa.TryGetValue(e.ItemId, out var at))
            { Fail("An equipped or moved item is missing from the new save."); return; }
            if (e.Worn)
            {
                if (!at.Inventory.Equals(inv!.EquipmentId, StringComparison.OrdinalIgnoreCase) || at.Slot != (uint)e.Slot)
                    Fail("An item is not in the equipment slot it was meant for.");
                var g = WieldingGuid(ab, item);
                if (g == null || !g.Equals(e.CharacterId, StringComparison.OrdinalIgnoreCase))
                    Fail("An equipped item does not name its wearer.");
                if (ab.TryOwnerRow(ItemEquipper.Wielded, item, out _)) Fail("An equipped item still has a carried-item marker.");
                var inSlot = ItemEquipper.Entries(ab, inv.Equipment).Where(x => x.Key == e.Slot).ToList();
                if (inSlot.Count != 1 || !ItemEquipper.SlotItem(ab, inSlot[0].SlotData).Equals(e.ItemId, StringComparison.OrdinalIgnoreCase))
                    Fail("An equipment slot does not hold exactly the item meant for it.");
            }
            else
            {
                if (!at.Inventory.Equals(inv!.BagsId, StringComparison.OrdinalIgnoreCase))
                    Fail("An item that should be in its owner's bags is somewhere else.");
                if (ab.TryOwnerRow(ItemEquipper.Wielding, item, out _)) Fail("An item in the bags is still marked as worn.");
                if (e.Wielded != null)
                {
                    if (!ab.TryOwnerRow(ItemEquipper.Wielded, item, out int wr) || !ab.Row(ItemEquipper.Wielded, wr).SequenceEqual(e.Wielded))
                        Fail("An item that came off does not record who wore it.");
                }
            }
        }

        // 2. Nothing else moved, and worn items kept their wearer.
        bool removals = edits.Characters.Any(c => c.RemoveStartingItems);
        foreach (var (id, was) in pb)
        {
            if (expected.ContainsKey(id)) continue;
            if (!pa.TryGetValue(id, out var now))
            {
                if (removals) continue;
                Fail("An item that was not edited is missing from the new save.");
            }
            if (!now.Inventory.Equals(was.Inventory, StringComparison.OrdinalIgnoreCase) || now.Slot != was.Slot)
                Fail("An item that was not meant to move changed place.");
            if (bb.EntityIndex.TryGetValue(id, out int bi) && ab.EntityIndex.TryGetValue(id, out int ai))
            {
                var g0 = WieldingGuid(bb, bi);
                var g1 = WieldingGuid(ab, ai);
                if (!string.Equals(g0, g1, StringComparison.OrdinalIgnoreCase)) Fail("A worn item's wearer changed.");
            }
        }

        // 3. Nothing else about the characters changed.
        foreach (var c0 in before.Characters)
        {
            var c1 = after.Characters.FirstOrDefault(c => c.EntityId.Equals(c0.EntityId, StringComparison.OrdinalIgnoreCase));
            if (c1 == null) { Fail("A character is missing from the new save."); return; }
            var edit = edits.Characters.FirstOrDefault(e => e.EntityId.Equals(c0.EntityId, StringComparison.OrdinalIgnoreCase));
            // Level-ups in the same save change hit points, scores, level, spells, resources, feats, passives and tags by design
            // (they are checked by the level-up readback); a background change rewrites the background tags; skill picks change the stats row.
            bool levels = edit != null && edit.LevelUps.Count > 0;
            bool background = edit?.NewBackground != null;
            bool skills = edit != null && edit.SkillChanges.Count > 0;
            foreach (var table in new[] { "game.stats.v0.HealthComponent", "game.stats.v3.StatsComponent" })
            {
                if (table == "game.stats.v3.StatsComponent" && (edit?.Abilities != null || edit?.BaseAbilities != null || levels || skills)) continue;
                if (table == "game.stats.v0.HealthComponent" && levels) continue;
                bool h0 = bb.TryOwnerRow(table, c0.EntityIndex, out int r0);
                bool h1 = ab.TryOwnerRow(table, c1.EntityIndex, out int r1);
                if (h0 != h1 || (h0 && !bb.Row(table, r0).SequenceEqual(ab.Row(table, r1))))
                    Fail(c0.DisplayName + "'s " + (table.Contains("Health") ? "hit points" : "ability scores") + " changed.");
            }
            if (edit?.Abilities == null && edit?.BaseAbilities == null && !levels && !c0.Abilities.ToArray().SequenceEqual(c1.Abilities.ToArray()))
                Fail(c0.DisplayName + "'s ability scores changed.");
            if (edit?.Level == null && edit?.Experience == null && !levels && (c0.Level != c1.Level || c0.EntitledLevel != c1.EntitledLevel || c0.Experience != c1.Experience))
                Fail(c0.DisplayName + "'s level or experience changed.");
            if (!levels && (edit == null || (edit.AddedSpells.Count == 0 && edit.RemovedSpells.Count == 0))
                && !c0.KnownSpells.Select(k => k.Prototype + (k.Prepared ? "+" : "")).SequenceEqual(c1.KnownSpells.Select(k => k.Prototype + (k.Prepared ? "+" : ""))))
                Fail(c0.DisplayName + "'s spells changed.");
            if (!levels && (edit == null || edit.ResourceEdits.Count == 0)
                && !c0.Resources.Select(r => r.ResourceId + "/" + r.Level + "/" + r.Current + "/" + r.Max).SequenceEqual(c1.Resources.Select(r => r.ResourceId + "/" + r.Level + "/" + r.Current + "/" + r.Max)))
                Fail(c0.DisplayName + "'s spell slots or other resources changed.");
            if (!levels && (edit == null || (edit.AddedFeats.Count == 0 && edit.AddedBonusFeats.Count == 0))
                && (!c0.Feats.Select(f => f.Id).SequenceEqual(c1.Feats.Select(f => f.Id)) || !c0.BonusFeats.Select(f => f.Name).SequenceEqual(c1.BonusFeats.Select(f => f.Name))))
                Fail(c0.DisplayName + "'s feats changed.");
            if (!levels && !background && (edit == null || (edit.AddedPassives.Count == 0 && edit.RemovedPassives.Count == 0 && edit.AddedBonusFeats.Count == 0))
                && !c0.ScriptPassives.SequenceEqual(c1.ScriptPassives))
                Fail(c0.DisplayName + "'s passives changed.");
            if (!levels && !c0.ToggledPassives.Select(t => t.Id + t.Enabled).SequenceEqual(c1.ToggledPassives.Select(t => t.Id + t.Enabled)))
                Fail(c0.DisplayName + "'s toggled passives changed.");
            if (!levels && !background && (edit == null || (edit.AddedTags.Count == 0 && edit.RemovedTags.Count == 0)) && !c0.StoryTags.SequenceEqual(c1.StoryTags))
                Fail(c0.DisplayName + "'s tags changed.");
        }
    }
}
