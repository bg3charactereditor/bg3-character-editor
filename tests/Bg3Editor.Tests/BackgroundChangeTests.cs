using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

/// <summary>
/// 1.3.0-dev: changing a character's background after creation. The background id
/// (game.character_creation.v0.BackgroundComponent), a stored background story tag
/// (game.tags.v0.OsirisComponent, origin characters) and the story's Inspiration goal rows
/// (DB_GLO_Backgrounds_Players and DB_GLO_Backgrounds_Tags in StorySave.bin) change together.
/// These tests use real saves kept outside the repository.
/// </summary>
public class BackgroundChangeTests
{
    private const string TavBv = "/tmp/bg3-test-saves/tav-bv821/tav-bv821.lsv";
    private static readonly string Honour = TestData.P("release-v1.2.0-work/stress/infolders/honour/honour.lsv");
    private const string TavStory = "9f352659-ba58-d3eb-783a-3ad0424522f3";
    private const string LaezelStory = "58a69333-40bf-8358-1d17-fff240d7fb12";

    private static BackgroundInfo Bg(string name) => BackgroundCatalog.Find(name)!;

    private static PartyMember Member(LoadedSave loaded, string who) =>
        loaded.Characters.First(c => c.DisplayName.Equals(who, StringComparison.OrdinalIgnoreCase));

    private static byte[] Story(string lsv) => LspkPackage.Read(lsv).Require(StoryBackgroundPatch.FileName).Uncompressed;

    private static (string Written, ExportResult Result) Change(string source, string who, string background, bool confirm = true)
    {
        Assert.True(File.Exists(source), "missing " + source);
        string before = EquipFixtures.Sha(source);
        var loaded = new SaveService().Load(source);
        var request = new SaveEditRequest { NewSaveName = "Background " + who + " " + background + " " + Guid.NewGuid().ToString("N")[..6] };
        request.Characters.Add(new CharacterEdit { EntityId = Member(loaded, who).EntityId, NewBackground = background, ConfirmBackgroundChange = confirm });
        try
        {
            var result = new SaveService().Export(source, request, EquipFixtures.Temp("backup"), EquipFixtures.Temp("story"));
            return (Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv"), result);
        }
        finally
        {
            Assert.Equal(before, EquipFixtures.Sha(source));
        }
    }

    private static string? RowTag(byte[] story, string character) =>
        StoryBackgroundPatch.ReadPlayers(story).Where(r => r.Character.EndsWith(character, StringComparison.OrdinalIgnoreCase))
            .Select(r => r.Tag).SingleOrDefault();

    private static bool Same(string a, string b) => a.EndsWith(b, StringComparison.OrdinalIgnoreCase) || b.EndsWith(a, StringComparison.OrdinalIgnoreCase);

    [Fact, Trait("Category", "Core")]
    public void CatalogListsTwelveBaseBackgroundsWithDistinctIdsAndTags()
    {
        var list = BackgroundCatalog.BuiltIn;
        Assert.Equal(12, list.Count);
        Assert.Equal(12, list.Select(b => b.Id.ToLowerInvariant()).Distinct().Count());
        Assert.Equal(12, list.Select(b => b.TagId.ToLowerInvariant()).Distinct().Count());
        Assert.All(list, b => Assert.Equal(2, b.Skills.Length));
        Assert.Single(list, b => b.DarkUrgeOnly);
        Assert.Equal("Folk Hero", BackgroundCatalog.Find("folk hero")!.DisplayName);
        Assert.Equal("Folk Hero", BackgroundCatalog.Find("FolkHero")!.DisplayName);
        Assert.Equal("Sage", BackgroundCatalog.Find("8807a6c6-d8cf-494b-aec2-cc01d7517a56")!.DisplayName);
        Assert.Equal("Arcana and History", Bg("Sage").SkillText);
    }

    [Fact, Trait("Category", "Core")]
    public void ReadsBackgroundsAndRolesFromSave()
    {
        var loaded = new SaveService().Load(TavBv);
        var tav = Member(loaded, "Tav Test");
        Assert.Equal(Bg("Sage").Id, tav.BackgroundId, ignoreCase: true);
        Assert.Equal(BackgroundRole.Custom, tav.BackgroundRole);
        Assert.Equal(TavStory, tav.StoryUuid);
        Assert.True(tav.CanChangeBackground);
        var laezel = Member(loaded, "Lae'zel");
        Assert.Equal(Bg("Soldier").Id, laezel.BackgroundId, ignoreCase: true);
        Assert.Equal(BackgroundRole.Origin, laezel.BackgroundRole);
        Assert.Equal(LaezelStory, laezel.StoryUuid);
        Assert.Equal(Bg("Sage").Id, Member(loaded, "Gale").BackgroundId, ignoreCase: true);
    }

    [Fact, Trait("Category", "Core")]
    public void CustomCharacterChangesIdAndInspirationGoalRows()
    {
        var original = Story(TavBv);
        Assert.True(Same(RowTag(original, TavStory)!, Bg("Sage").TagId));
        var (written, result) = Change(TavBv, "Tav Test", "Acolyte");
        Assert.Contains(result.BackgroundReport, l => l.Contains("Sage") && l.Contains("Acolyte"));
        var before = new SaveService().Load(TavBv);
        var after = new SaveService().Load(written);
        Assert.Equal(Bg("Acolyte").Id, Member(after, "Tav Test").BackgroundId, ignoreCase: true);
        foreach (var c in before.Characters.Where(c => c.DisplayName != "Tav Test"))
            Assert.Equal(c.BackgroundId, Member(after, c.DisplayName).BackgroundId);
        Assert.Equal(Member(before, "Tav Test").StoryTags, Member(after, "Tav Test").StoryTags);

        var story = Story(written);
        Assert.True(Same(RowTag(story, TavStory)!, Bg("Acolyte").TagId));
        var tags = StoryBackgroundPatch.ReadTags(story);
        Assert.Contains(tags, t => Same(t, Bg("Acolyte").TagId));
        Assert.DoesNotContain(tags, t => Same(t, Bg("Sage").TagId));
        // The other party members' rows are untouched.
        var otherBefore = StoryBackgroundPatch.ReadPlayers(original).Where(r => !r.Character.EndsWith(TavStory)).ToList();
        var otherAfter = StoryBackgroundPatch.ReadPlayers(story).Where(r => !r.Character.EndsWith(TavStory)).ToList();
        Assert.Equal(otherBefore, otherAfter);
    }

    [Fact, Trait("Category", "Core")]
    public void ChangingBackAgainRestoresTheOriginalStoryBytes()
    {
        var (first, _) = Change(TavBv, "Tav Test", "Acolyte");
        var (second, _) = Change(first, "Tav Test", "Sage");
        Assert.Equal(Story(TavBv), Story(second));
        Assert.Equal(Bg("Sage").Id, Member(new SaveService().Load(second), "Tav Test").BackgroundId, ignoreCase: true);
    }

    [Fact, Trait("Category", "Core")]
    public void OriginInPartySwapsStoredTagAndGoalRows()
    {
        var before = new SaveService().Load(TavBv);
        var (written, _) = Change(TavBv, "Lae'zel", "Urchin");
        var after = Member(new SaveService().Load(written), "Lae'zel");
        Assert.Equal(Bg("Urchin").Id, after.BackgroundId, ignoreCase: true);
        Assert.Contains(after.StoryTags, t => Same(t, Bg("Urchin").TagId));
        Assert.DoesNotContain(after.StoryTags, t => Same(t, Bg("Soldier").TagId));
        Assert.Equal(Member(before, "Lae'zel").StoryTags.Count, after.StoryTags.Count);
        Assert.True(Same(RowTag(Story(written), LaezelStory)!, Bg("Urchin").TagId));
    }

    [Fact, Trait("Category", "Core")]
    public void OriginAtCampChangesTagButLeavesStoryAlone()
    {
        var (written, result) = Change(TavBv, "Gale", "Noble");
        var gale = Member(new SaveService().Load(written), "Gale");
        Assert.Equal(Bg("Noble").Id, gale.BackgroundId, ignoreCase: true);
        Assert.Contains(gale.StoryTags, t => Same(t, Bg("Noble").TagId));
        Assert.DoesNotContain(gale.StoryTags, t => Same(t, Bg("Sage").TagId));
        Assert.Equal(Story(TavBv), Story(written));
        Assert.Contains(result.BackgroundReport, l => l.Contains("not in the active party"));
    }

    [Fact, Trait("Category", "Core")]
    public void ChangeNeedsConfirmation()
    {
        var ex = Assert.ThrowsAny<Exception>(() => Change(TavBv, "Tav Test", "Acolyte", confirm: false));
        Assert.Contains("confirm", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact, Trait("Category", "Core")]
    public void HauntedOneCannotBeChosen()
    {
        var ex = Assert.ThrowsAny<Exception>(() => Change(TavBv, "Tav Test", "Haunted One"));
        Assert.Contains("Dark Urge", ex.Message);
    }

    [Fact, Trait("Category", "Core")]
    public void SameBackgroundIsRefused()
    {
        var ex = Assert.ThrowsAny<Exception>(() => Change(TavBv, "Tav Test", "Sage"));
        Assert.Contains("already", ex.Message);
    }

    [Fact, Trait("Category", "Core")]
    public void DarkUrgeIsBlocked()
    {
        if (!File.Exists(Honour)) return;
        var loaded = new SaveService().Load(Honour);
        var urge = loaded.Characters.FirstOrDefault(c => c.BackgroundRole == BackgroundRole.DarkUrge);
        Assert.NotNull(urge);
        Assert.False(urge!.CanChangeBackground);
        var ex = Assert.ThrowsAny<Exception>(() => Change(Honour, urge.DisplayName, "Sage"));
        Assert.Contains("Dark Urge", ex.Message);
    }

    [Fact, Trait("Category", "Core")]
    public void BackgroundTagEditsInTheSameSaveAreRefused()
    {
        var loaded = new SaveService().Load(TavBv);
        var request = new SaveEditRequest { NewSaveName = "Background mixed" };
        request.Characters.Add(new CharacterEdit
        {
            EntityId = Member(loaded, "Gale").EntityId, NewBackground = "Noble", ConfirmBackgroundChange = true,
            AddedTags = new List<string> { Bg("Criminal").TagId }, ConfirmStoryTags = true
        });
        Assert.ThrowsAny<Exception>(() => new SaveService().Export(TavBv, request, EquipFixtures.Temp("backup"), EquipFixtures.Temp("story")));
    }

    [Fact, Trait("Category", "Core")]
    public void StoryPatchWithNothingToDoKeepsBytes()
    {
        var story = Story(TavBv);
        var result = StoryBackgroundPatch.Apply(story, new List<StoryBackgroundPatch.Request>());
        Assert.False(result.Changed);
        Assert.Equal(story, result.Bytes);
    }
}
