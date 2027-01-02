using System.Security.Cryptography;
using Bg3Editor.Core;
using Xunit;
using static Bg3Editor.Tests.V130MergeCrossFeatureTests;

namespace Bg3Editor.Tests;

/// <summary>
/// v1.3 merged3: a pending Experience + Level raise and a queued level-up in the same save (Ref 3 + XP 900 +
/// Level 3 + Fighter 1 Duelling) are written together, and the level-up records match what the Level-only
/// edit wrote before and what the game wrote in Ref 4.
/// </summary>
public sealed class V130MergeLevelUpPendingLevelTests
{
    private const string RefCharacter = "Ref 1-Start";

    private static (LoadedSave Save, PartyMember Me, string Copy, byte[] Hash) Edit(TempDir dir, string name, int? xp, int? level, bool fighter)
    {
        var copy = CopySave(dir, V130MergeLevelUpPendingLevelUiTests.RequireRef(3), name);
        var hash = SHA256.HashData(File.ReadAllBytes(copy));
        var service = new SaveService();
        var me = Named(service.Load(copy), RefCharacter);
        var edit = new CharacterEdit { EntityId = me.EntityId, Experience = xp, Level = level };
        if (fighter) edit.LevelUps.Add(LevelUpRules.ParsePick("Fighter:::Duelling", null));
        var result = service.Export(copy, new SaveEditRequest { Characters = { edit } }, Path.Combine(dir.Path, "backups-" + name), Path.Combine(dir.Path, "story-" + name));
        Assert.Equal(hash, SHA256.HashData(File.ReadAllBytes(copy)));
        Assert.True(Directory.Exists(result.BackupFolder));
        var written = Written(result);
        AssertValidPackage(written);
        var after = service.Load(written);
        return (after, Named(after, RefCharacter), copy, hash);
    }

    private static List<string> Records(LoadedSave save, PartyMember m) =>
        LevelUpRecords.Read(save.CharacterData!, m.EntityIndex)
            .Select(l => l.ClassId + "|" + l.SubclassId + "|" + l.FeatId + "|" + string.Join(";", l.Choices.Select(c => c.Kind + ":" + string.Join("+", c.Values)))).ToList();

    private static List<string> Classes(LoadedSave save, PartyMember m) =>
        LevelUpRecords.ReadClasses(save.CharacterData!, m.EntityIndex).Select(c => c.ClassId + "|" + c.SubclassId + "|" + c.Level).ToList();

    [Fact, Trait("Category", "Core")]
    public void Experience_and_level_raise_plus_a_queued_level_up_are_written_together()
    {
        using var dir = new TempDir();
        var both = Edit(dir, "xp-level-fighter", 900, 3, true);
        Assert.Equal(3, both.Me.Level);
        Assert.Equal(900, both.Me.Experience);
        Assert.Equal(3, both.Me.EntitledLevel);
        Assert.Equal("", LevelUpWriter.ReadState(both.Save.CharacterData!, both.Me.EntityIndex).Problem);

        // Same records as the Level-only edit (what the packaged exe wrote with --level 3 --level-up Fighter:::Duelling).
        var levelOnly = Edit(dir, "level-fighter", null, 3, true);
        Assert.Equal(Records(levelOnly.Save, levelOnly.Me), Records(both.Save, both.Me));
        Assert.Equal(Classes(levelOnly.Save, levelOnly.Me), Classes(both.Save, both.Me));

        // And the same as the game's own Fighter 1 level-up in Ref 4.
        var game = new SaveService().Load(V130MergeLevelUpPendingLevelUiTests.RequireRef(4));
        var gameMe = Named(game, RefCharacter);
        Assert.Equal(Records(game, gameMe), Records(both.Save, both.Me));
        Assert.Equal(gameMe.Level, both.Me.Level);
        Assert.Equal(gameMe.EntitledLevel, both.Me.EntitledLevel);
    }

    [Fact, Trait("Category", "Core")]
    public void Experience_and_level_raise_without_a_level_up_still_only_offers_the_level()
    {
        using var dir = new TempDir();
        var raised = Edit(dir, "xp-level", 900, 3, false);
        Assert.Equal(2, raised.Me.Level);
        Assert.Equal(3, raised.Me.EntitledLevel);
        Assert.Equal(900, raised.Me.Experience);
    }

    [Fact, Trait("Category", "Core")]
    public void A_level_up_above_the_pending_level_is_refused_with_a_reason()
    {
        using var dir = new TempDir();
        var copy = CopySave(dir, V130MergeLevelUpPendingLevelUiTests.RequireRef(3), "no-level");
        var service = new SaveService();
        var me = Named(service.Load(copy), RefCharacter);
        var edit = new CharacterEdit { EntityId = me.EntityId, Experience = 900 };
        edit.LevelUps.Add(LevelUpRules.ParsePick("Fighter:::Duelling", null));
        var ex = Assert.ThrowsAny<Exception>(() => service.Export(copy, new SaveEditRequest { Characters = { edit } }, Path.Combine(dir.Path, "b"), Path.Combine(dir.Path, "s")));
        Assert.False(string.IsNullOrWhiteSpace(ex.Message));
        Assert.False(Directory.Exists(Path.Combine(dir.Path, "s")) && Directory.EnumerateFiles(Path.Combine(dir.Path, "s"), "*.lsv", SearchOption.AllDirectories).Any());
    }
}
