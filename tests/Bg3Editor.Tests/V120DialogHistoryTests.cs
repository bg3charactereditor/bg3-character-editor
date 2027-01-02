using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

/// <summary>
/// v1.2.0: game.dialog.v0.ADRateLimitingHistoryComponent names an array of 32-byte entries
/// (a 16-byte dialog GUID, a number and flags; no pointers). In Rosymorn one GUID holds the bytes
/// 0f b7 d6 at an odd offset, a value past the end of the data at load. Once the working block grew
/// past that value, the 8-byte window was taken for a pointer and 3 GUID bytes were rewritten
/// (Rosymorn, gear for three characters with "Equip it for me", tags and base scores).
/// </summary>
public class V120DialogHistoryTests
{
    private const string Rosymorn = "/tmp/bg3-test-saves/rosymorn/rosymorn.lsv";
    private const string History = "game.dialog.v0.ADRateLimitingHistoryComponent";

    private static CharacterEdit Gear(LoadedSave loaded, string who, string buildId, string stage, bool equip, bool scores, params string[] tags)
    {
        var m = loaded.Characters.First(c => c.DisplayName.Equals(who, StringComparison.OrdinalIgnoreCase));
        var edit = new CharacterEdit { EntityId = m.EntityId };
        var build = GearSetCatalog.FindBuild(buildId)!;
        var set = build.Set(stage)!;
        var (templates, stats) = GearInventoryReader.Carried(loaded, m);
        var ctx = new GearCharacterContext { Name = m.DisplayName, ClassName = m.ClassName ?? "", Level = m.Level, EntitledLevel = m.EntitledLevel, BaseAbilities = m.BaseAbilities.ToArray(), AbilityBonuses = m.AbilityBonuses.ToArray(), OwnedTemplates = templates, OwnedStats = stats, Equip = GearEquipSetup.Character(loaded, m) };
        var preview = GearPreviewBuilder.Build(build, set, ctx);
        foreach (var row in preview.Rows.Where(r => !r.Empty && !r.Consumable && r.Available)) row.Checked = true;
        var main = preview.Rows.FirstOrDefault(r => r.Slot == "meleeMain");
        var off = preview.Rows.FirstOrDefault(r => r.Slot == "meleeOff");
        if (main?.Selected?.IsTwoHanded == true && main.Checked && off != null) off.Checked = false;
        GearPreviewBuilder.Refresh(preview, ctx, resetTicks: false);
        var plan = GearOptionsPlanner.Plan(build, set, ctx, scores, false, true);
        edit.AddedItems = GearEquipSetup.CheckedAdditions(preview, equip);
        if (equip) edit.EquipKeepTemplates = GearEquipSetup.KeepTemplates(preview);
        if (GearOptionsPlanner.ScoresAllowed(plan, true)) edit.BaseAbilities = GearOptionsPlanner.BaseScores(plan);
        if (tags.Length > 0) { edit.AddedTags = tags.ToList(); edit.ConfirmStoryTags = true; }
        return edit;
    }

    private static Dictionary<string, string> Arrays(NewAgeBlob blob)
    {
        var map = new Dictionary<string, string>();
        if (!blob.ByName.TryGetValue(History, out var table) || table.Owners == null) return map;
        for (int row = 0; row < table.RowCount; row++)
        {
            ulong begin = blob.ReadU64(History, row, 0), end = blob.ReadU64(History, row, 8);
            if (begin == ulong.MaxValue || end <= begin) continue;
            map[blob.Entities[table.Owners[row]].ToText()] = Convert.ToHexString(blob.ReadData(begin, (int)(end - begin)));
        }
        return map;
    }

    [Fact, Trait("Category", "Core")]
    public void Rosymorn_gear_for_three_keeps_the_dialog_history_bytes()
    {
        Assert.True(File.Exists(Rosymorn), "missing " + Rosymorn);
        string sha = EquipFixtures.Sha(Rosymorn);
        var loaded = new SaveService().Load(Rosymorn);
        var request = new SaveEditRequest { NewSaveName = "Dialog History" };
        request.Characters.Add(Gear(loaded, "Averin", "bard-swords", "mid", true, true, "ACT1_DEN_FAITHWARDEN", "NOBLE", "PETPAL"));
        request.Characters.Add(Gear(loaded, "Lae'zel", "fighter-archer", "mid", true, false, "DRUID"));
        request.Characters.Add(Gear(loaded, "Karlach", "barbarian-melee", "mid", false, false, "FOLKHERO"));
        var result = new SaveService().Export(Rosymorn, request, EquipFixtures.Temp("backup"), EquipFixtures.Temp("story"));
        Assert.True(result.ItemsAdded > 20);
        Assert.Equal(sha, EquipFixtures.Sha(Rosymorn));
        var before = Arrays(new SaveService().Load(Rosymorn).CharacterData!);
        var after = Arrays(new SaveService().Load(Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv")).CharacterData!);
        Assert.NotEmpty(before);
        foreach (var pair in before)
        {
            Assert.True(after.TryGetValue(pair.Key, out var now), "dialog history row lost for " + pair.Key);
            if (now != pair.Value)
            {
                int at = Enumerable.Range(0, Math.Min(now.Length, pair.Value.Length)).First(i => now[i] != pair.Value[i]) / 2;
                Assert.Fail($"dialog history bytes changed for {pair.Key} at byte {at}");
            }
        }
    }

    [Fact, Trait("Category", "Core")]
    public void Dialog_history_arrays_are_payload_ranges()
    {
        Assert.True(File.Exists(Rosymorn), "missing " + Rosymorn);
        var blob = new SaveService().Load(Rosymorn).CharacterData!;
        var payload = blob.PayloadRanges();
        var table = blob.ByName[History];
        for (int row = 0; row < table.RowCount; row++)
        {
            ulong begin = blob.ReadU64(History, row, 0), end = blob.ReadU64(History, row, 8);
            if (begin == ulong.MaxValue || end <= begin) continue;
            Assert.Contains((begin, end), payload);
        }
    }
}
