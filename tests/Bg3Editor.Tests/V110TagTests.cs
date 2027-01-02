using System.Security.Cryptography;
using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

/// <summary>v1.1.0: character tags in the Osiris (story script) tag list.</summary>
public class V110TagTests
{
    private const string Wyll0h57 = "/tmp/bg3-test-saves/wyll-0h57.lsv";
    private const string WyllQs0 = "/tmp/bg3-test-saves/wyll-qs0.lsv";
    private const string Bard = "/tmp/bg3-test-saves/bard-post-p8.lsv";
    private const string AstarionEntity = "36d26957-3f7f-cbdf-8865-a4c120ba7647";
    private const string GenitalPenis = "d27831df-2891-42e4-b615-ae555404918b";

    private static string? Existing(string path) => File.Exists(path) ? path : null;

    private static NewAgeBlob Blob(string lsv) =>
        NewAgeBlob.FromGlobals(LsfDocument.Read(LspkPackage.Read(lsv).Require("Globals.lsf").Uncompressed));

    private static Dictionary<string, string> Lists(NewAgeBlob blob)
    {
        var table = blob.Require(OsirisTagStore.Table);
        var map = new Dictionary<string, string>();
        for (int row = 0; row < table.RowCount; row++)
        {
            var list = OsirisTagStore.TryRead(blob, table.Owners[row]);
            map[blob.Entities[table.Owners[row]].ToText()] = list == null ? "BAD" : string.Join(",", list);
        }
        return map;
    }

    private static readonly string[] TagTables = { "game.tags.v0.VoiceComponent", "game.tags.v0.DialogComponent", "game.tags.v0.RaceComponent", "game.tags.v0.AnubisComponent" };

    /// <summary>Every row's array bytes for a 16-byte begin/end tag table, keyed by entity.</summary>
    private static Dictionary<string, string> Arrays(NewAgeBlob blob, string name)
    {
        var map = new Dictionary<string, string>();
        if (!blob.ByName.TryGetValue(name, out var table) || table.Owners == null) return map;
        for (int row = 0; row < table.RowCount; row++)
        {
            ulong begin = blob.ReadU64(name, row, 0), end = blob.ReadU64(name, row, 8);
            map[blob.Entities[table.Owners[row]].ToText()] = begin == ulong.MaxValue ? "-" : Convert.ToHexString(blob.ReadData(begin, (int)(end - begin)));
        }
        return map;
    }

    private static byte[] ArrayBytes(NewAgeBlob blob, int entity)
    {
        int row = blob.OwnerRow(OsirisTagStore.Table, entity);
        ulong begin = blob.ReadU64(OsirisTagStore.Table, row, 0), end = blob.ReadU64(OsirisTagStore.Table, row, 8);
        return blob.ReadData(begin, (int)(end - begin)).ToArray();
    }

    private static string Lay(NewAgeBlob b) { var t = b.Require(OsirisTagStore.Table); int back = 0, gaps = 0; ulong prev = 0; ulong first = ulong.MaxValue; ulong last = 0;
            for (int r = 0; r < t.RowCount; r++) { ulong s = b.ReadU64(OsirisTagStore.Table, r, 0), e = b.ReadU64(OsirisTagStore.Table, r, 8); if (s == ulong.MaxValue) continue; if (prev != 0 && s < prev) back++; if (prev != 0 && s != prev) gaps++; prev = e; first = Math.Min(first, s); last = Math.Max(last, e); }
            return $"back={back} gaps={gaps} span={first}-{last}"; }

    private static CharacterTag Raw(string id) => new() { Id = id, Name = "TEST", DisplayName = "Test", Description = "" };

    [Fact, Trait("Category", "Core")]
    public void Catalog_has_unique_guid_tags_with_safe_and_story_groups()
    {
        var all = TagCatalog.All.ToList();
        Assert.All(all, tag => Assert.True(Guid.TryParse(tag.Id, out _), tag.Name));
        Assert.Equal(all.Count, all.Select(t => t.Id.ToLowerInvariant()).Distinct().Count());
        Assert.Equal(all.Count, all.Select(t => t.Name.ToUpperInvariant()).Distinct().Count());
        Assert.All(all, tag => Assert.False(string.IsNullOrWhiteSpace(tag.Description), tag.Name));
        Assert.Equal(TagGroup.Safe, TagCatalog.Resolve("Faithwarden").Group);
        Assert.Equal("cd873546-4158-4d9a-9c87-958ea63a1b08", TagCatalog.Resolve("ACT1_DEN_FAITHWARDEN").Id);
        Assert.Equal(TagGroup.Story, TagCatalog.Resolve("DARK_JUSTICIAR").Group);
        Assert.Equal(TagGroup.Story, TagCatalog.Resolve("PALADIN").Group);
        Assert.All(TagCatalog.Addable, tag => Assert.Equal(TagGroup.Safe, tag.Group));
        Assert.All(TagCatalog.Story, tag => Assert.Equal(TagGroup.Story, tag.Group));
        Assert.True(TagCatalog.Story.Length > 200);
        Assert.Throws<SaveFormatException>(() => TagCatalog.Resolve("NOT_A_TAG_AT_ALL"));
    }

    [Fact, Trait("Category", "Core")]
    public void Story_warnings_name_only_story_tags()
    {
        Assert.Empty(TagCatalog.StoryWarnings(new[] { "Faithwarden", "VOLO_SLAYER" }));
        var warnings = TagCatalog.StoryWarnings(new[] { "Faithwarden", "DARK_JUSTICIAR", "dark_justiciar" });
        Assert.Single(warnings);
        Assert.Contains("Nightsong", warnings[0]);
    }

    [Fact, Trait("Category", "Core")]
    public void Adding_a_tag_matches_the_list_the_game_wrote()
    {
        if (Existing(Wyll0h57) == null || Existing(WyllQs0) == null) return;
        var blob = Blob(Wyll0h57);
        int entity = blob.EntityIndex[AstarionEntity];
        Assert.DoesNotContain(GenitalPenis, OsirisTagStore.Read(blob, entity));
        OsirisTagStore.Add(blob, entity, Raw(GenitalPenis), "Astarion");
        blob.PackToGameLayout();
        blob.VerifyGameLayout();
        blob.RefreshChecksum();
        var edited = new NewAgeBlob(blob.WrittenBytes().ToArray());
        var game = Blob(WyllQs0);
        Assert.Equal(Lists(game).OrderBy(p => p.Key), Lists(edited).OrderBy(p => p.Key));
        Assert.Equal(ArrayBytes(game, game.EntityIndex[AstarionEntity]), ArrayBytes(edited, edited.EntityIndex[AstarionEntity]));
        foreach (var name in TagTables)
            Assert.Equal(Arrays(Blob(Wyll0h57), name).OrderBy(p => p.Key), Arrays(edited, name).OrderBy(p => p.Key));
        Assert.StartsWith("back=0 gaps=0", Lay(edited));
    }

    [Fact, Trait("Category", "Core")]
    public void Add_then_remove_gives_the_same_bytes_as_an_unedited_repack()
    {
        if (Existing(Wyll0h57) == null) return;
        var original = Blob(Wyll0h57).WrittenBytes().ToArray();
        var repack = new NewAgeBlob(original.ToArray());
        repack.MarkChanged(); repack.PackToGameLayout(); repack.RefreshChecksum();

        var blob = new NewAgeBlob(original.ToArray());
        int entity = blob.EntityIndex[AstarionEntity];
        OsirisTagStore.Add(blob, entity, TagCatalog.Resolve("Faithwarden"), "Astarion");
        blob.PackToGameLayout(); blob.VerifyGameLayout(); blob.RefreshChecksum();
        var added = blob.WrittenBytes().ToArray();
        Assert.Equal(repack.WrittenBytes().Length + 16, added.Length);
        Assert.StartsWith("back=0 gaps=0", Lay(new NewAgeBlob(added.ToArray())));
        foreach (var name in TagTables)
            Assert.Equal(Arrays(new NewAgeBlob(original.ToArray()), name).OrderBy(p => p.Key), Arrays(new NewAgeBlob(added.ToArray()), name).OrderBy(p => p.Key));

        var again = new NewAgeBlob(added);
        OsirisTagStore.Remove(again, again.EntityIndex[AstarionEntity], TagCatalog.Resolve("Faithwarden"), "Astarion");
        again.PackToGameLayout(); again.VerifyGameLayout(); again.RefreshChecksum();
        var lay = "orig " + Lay(new NewAgeBlob(original.ToArray())) + " | repack " + Lay(repack) + " | added " + Lay(new NewAgeBlob(added.ToArray())) + " | again " + Lay(again);
        var x = repack.WrittenBytes().ToArray(); var y = again.WrittenBytes().ToArray();
        var diffs = new List<int>(); for (int i = 0; i < Math.Min(x.Length, y.Length); i++) if (x[i] != y[i]) diffs.Add(i);
        Assert.True(diffs.Count == 0, lay + $" len {x.Length}/{y.Length} diffs {diffs.Count}: " + string.Join(" ", diffs.Take(40)) + " tables: " + string.Join(";", again.Tables.Where(t => diffs.Any(d => d >= t.Start && d < t.Start + t.RowCount * t.RowLength)).Select(t => t.Name).Take(10)));
    }

    private static (TempDir dir, string copy) CopyBard()
    {
        var dir = new TempDir();
        var folder = Path.Combine(dir.Path, "story", "Bard__Test");
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, "Bard.lsv");
        File.Copy(Bard, copy);
        return (dir, copy);
    }

    [Fact, Trait("Category", "Core")]
    public void Safe_tag_round_trips_through_a_new_save_and_leaves_the_original_alone()
    {
        if (Existing(Bard) == null) return;
        var (dir, copy) = CopyBard();
        using var _ = dir;
        var before = SHA256.HashData(File.ReadAllBytes(copy));
        var service = new SaveService();
        var loaded = service.Load(copy);
        var hero = loaded.Characters.First(c => c.InParty && c.CanEditTags);
        var otherLists = loaded.Characters.Where(c => c.EntityId != hero.EntityId).ToDictionary(c => c.EntityId, c => string.Join(",", c.StoryTags));

        var result = service.Export(copy, new SaveEditRequest { Characters = { new CharacterEdit { EntityId = hero.EntityId, AddedTags = { "Faithwarden" } } } },
            Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story"));
        Assert.Equal(before, SHA256.HashData(File.ReadAllBytes(copy)));
        var written = Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv");
        var edited = service.Load(written);
        var heroAfter = edited.Characters.Single(c => c.EntityId == hero.EntityId);
        Assert.Equal(hero.StoryTags.Append("cd873546-4158-4d9a-9c87-958ea63a1b08"), heroAfter.StoryTags);
        foreach (var c in edited.Characters.Where(c => c.EntityId != hero.EntityId))
            Assert.Equal(otherLists[c.EntityId], string.Join(",", c.StoryTags));

        var removed = service.Export(written, new SaveEditRequest { Characters = { new CharacterEdit { EntityId = hero.EntityId, RemovedTags = { "Faithwarden" } } } },
            Path.Combine(dir.Path, "backups2"), Path.Combine(dir.Path, "story"));
        var back = service.Load(Path.Combine(removed.NewSaveFolder, removed.NewSaveName + ".lsv"));
        Assert.Equal(hero.StoryTags, back.Characters.Single(c => c.EntityId == hero.EntityId).StoryTags);
    }

    [Fact, Trait("Category", "Core")]
    public void Story_tag_needs_confirmation_before_anything_is_written()
    {
        if (Existing(Bard) == null) return;
        var (dir, copy) = CopyBard();
        using var _ = dir;
        var service = new SaveService();
        var hero = service.Load(copy).Characters.First(c => c.InParty && c.CanEditTags);
        var story = Path.Combine(dir.Path, "story");
        int foldersBefore = Directory.GetDirectories(story).Length;

        var error = Assert.Throws<SaveFormatException>(() => service.Export(copy, new SaveEditRequest
        {
            Characters = { new CharacterEdit { EntityId = hero.EntityId, AddedTags = { "DARK_JUSTICIAR" } } }
        }, Path.Combine(dir.Path, "backups"), story));
        Assert.Contains("confirm", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Nightsong", error.Message);
        Assert.Equal(foldersBefore, Directory.GetDirectories(story).Length);

        var result = service.Export(copy, new SaveEditRequest
        {
            Characters = { new CharacterEdit { EntityId = hero.EntityId, AddedTags = { "DARK_JUSTICIAR", "Faithwarden" }, ConfirmStoryTags = true } }
        }, Path.Combine(dir.Path, "backups"), story);
        var after = service.Load(Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv")).Characters.Single(c => c.EntityId == hero.EntityId);
        Assert.Equal(hero.StoryTags.Concat(new[] { "4e4e26e8-9bbf-4913-93c7-c55972a6d051", "cd873546-4158-4d9a-9c87-958ea63a1b08" }), after.StoryTags);
    }

    [Fact, Trait("Category", "Core")]
    public void Tag_edits_that_cannot_be_right_are_refused()
    {
        if (Existing(Bard) == null) return;
        var (dir, copy) = CopyBard();
        using var _ = dir;
        var service = new SaveService();
        var hero = service.Load(copy).Characters.First(c => c.InParty && c.CanEditTags);
        void Refused(CharacterEdit edit) => Assert.Throws<SaveFormatException>(() => service.Export(copy,
            new SaveEditRequest { Characters = { edit } }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story")));
        Refused(new CharacterEdit { EntityId = hero.EntityId, RemovedTags = { "Faithwarden" } });
        Refused(new CharacterEdit { EntityId = hero.EntityId, AddedTags = { "NOT_A_TAG" } });
        Refused(new CharacterEdit { EntityId = hero.EntityId, AddedTags = { "Faithwarden" }, RemovedTags = { "Faithwarden" } });
        Refused(new CharacterEdit { EntityId = hero.EntityId, RemovedTags = { "BARD" }, ConfirmStoryTags = true });
        var present = hero.StoryTags.Select(TagCatalog.FindAddable).FirstOrDefault(t => t != null);
        if (present != null)
            Refused(new CharacterEdit { EntityId = hero.EntityId, AddedTags = { present.Name }, ConfirmStoryTags = true });
    }

    private const string Druid = "DRUID";

    private static string Written(ExportResult result) => Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv");

    private static Dictionary<string, string> OtherLists(LoadedSave save, string heroId) =>
        save.Characters.Where(c => c.EntityId != heroId).ToDictionary(c => c.EntityId, c => string.Join(",", c.StoryTags));

    [Fact, Trait("Category", "Core")]
    public void Story_tag_add_then_remove_restores_the_list_and_leaves_other_characters_alone()
    {
        if (Existing(Bard) == null) return;
        var (dir, copy) = CopyBard();
        using var _ = dir;
        var service = new SaveService();
        var story = Path.Combine(dir.Path, "story");
        var loaded = service.Load(copy);
        var hero = loaded.Characters.First(c => c.InParty && c.CanEditTags);
        var others = OtherLists(loaded, hero.EntityId);
        Assert.NotEmpty(others);
        string druidId = TagCatalog.Resolve(Druid).Id.ToLowerInvariant();
        Assert.DoesNotContain(druidId, hero.StoryTags);

        var added = service.Export(copy, new SaveEditRequest
        {
            Characters = { new CharacterEdit { EntityId = hero.EntityId, AddedTags = { Druid }, ConfirmStoryTags = true } }
        }, Path.Combine(dir.Path, "backups"), story);
        string addedPath = Written(added);
        var afterAdd = service.Load(addedPath);
        Assert.Equal(hero.StoryTags.Append(druidId), afterAdd.Characters.Single(c => c.EntityId == hero.EntityId).StoryTags);
        Assert.Equal(others.OrderBy(p => p.Key), OtherLists(afterAdd, hero.EntityId).OrderBy(p => p.Key));

        // Removing a story tag is a story change too, so it needs the same confirmation.
        int foldersBefore = Directory.GetDirectories(story).Length;
        var error = Assert.Throws<SaveFormatException>(() => service.Export(addedPath, new SaveEditRequest
        {
            Characters = { new CharacterEdit { EntityId = hero.EntityId, RemovedTags = { Druid } } }
        }, Path.Combine(dir.Path, "backups2"), story));
        Assert.Contains("confirm", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(foldersBefore, Directory.GetDirectories(story).Length);

        var removed = service.Export(addedPath, new SaveEditRequest
        {
            Characters = { new CharacterEdit { EntityId = hero.EntityId, RemovedTags = { Druid }, ConfirmStoryTags = true } }
        }, Path.Combine(dir.Path, "backups2"), story);
        var afterRemove = service.Load(Written(removed));
        Assert.Equal(hero.StoryTags, afterRemove.Characters.Single(c => c.EntityId == hero.EntityId).StoryTags);
        Assert.Equal(others.OrderBy(p => p.Key), OtherLists(afterRemove, hero.EntityId).OrderBy(p => p.Key));
    }

    /// <summary>Writes a copy of the Bard save in which one party character's story tag list is empty (stored as FF x16, as the game stores an empty list).</summary>
    private static string MakeEmptyListCopy(string copy, string heroId)
    {
        var package = LspkPackage.Read(copy);
        var globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
        var blob = NewAgeBlob.FromGlobals(globals);
        int entity = blob.EntityIndex[heroId];
        foreach (var id in OsirisTagStore.Read(blob, entity).ToList())
            OsirisTagStore.Remove(blob, entity, Raw(id), "hero");
        Assert.Empty(OsirisTagStore.Read(blob, entity));
        blob.PackToGameLayout();
        blob.VerifyGameLayout();
        blob.RefreshChecksum();
        var root = globals.FindRoot("NewAge")!;
        globals.ReplaceScratchBuffer(globals.FindAttribute(root, "NewAge")!, blob.WrittenBytes());
        package.Replace("Globals.lsf", globals.Write());
        File.WriteAllBytes(copy, package.Write());
        return copy;
    }

    [Fact, Trait("Category", "Core")]
    public void Tag_can_be_added_to_a_character_whose_story_tag_list_is_empty()
    {
        if (Existing(Bard) == null) return;
        var (dir, copy) = CopyBard();
        using var _ = dir;
        var service = new SaveService();
        var hero = service.Load(copy).Characters.First(c => c.InParty && c.CanEditTags);
        MakeEmptyListCopy(copy, hero.EntityId);

        var emptied = service.Load(copy);
        var emptyHero = emptied.Characters.Single(c => c.EntityId == hero.EntityId);
        Assert.True(emptyHero.CanEditTags);
        Assert.Empty(emptyHero.StoryTags);
        var others = OtherLists(emptied, hero.EntityId);
        Assert.All(others.Values, list => Assert.NotEmpty(list));

        var safe = service.Export(copy, new SaveEditRequest
        {
            Characters = { new CharacterEdit { EntityId = hero.EntityId, AddedTags = { "Faithwarden" } } }
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story"));
        string safePath = Written(safe);
        var afterSafe = service.Load(safePath);
        Assert.Equal(new[] { "cd873546-4158-4d9a-9c87-958ea63a1b08" }, afterSafe.Characters.Single(c => c.EntityId == hero.EntityId).StoryTags);
        Assert.Equal(others.OrderBy(p => p.Key), OtherLists(afterSafe, hero.EntityId).OrderBy(p => p.Key));

        // Removing the only tag empties the list again, and a story tag can then be added to it.
        var cleared = service.Export(safePath, new SaveEditRequest
        {
            Characters = { new CharacterEdit { EntityId = hero.EntityId, RemovedTags = { "Faithwarden" } } }
        }, Path.Combine(dir.Path, "backups2"), Path.Combine(dir.Path, "story"));
        string clearedPath = Written(cleared);
        Assert.Empty(service.Load(clearedPath).Characters.Single(c => c.EntityId == hero.EntityId).StoryTags);

        var storyAdd = service.Export(clearedPath, new SaveEditRequest
        {
            Characters = { new CharacterEdit { EntityId = hero.EntityId, AddedTags = { Druid }, ConfirmStoryTags = true } }
        }, Path.Combine(dir.Path, "backups3"), Path.Combine(dir.Path, "story"));
        var afterStory = service.Load(Written(storyAdd));
        Assert.Equal(new[] { TagCatalog.Resolve(Druid).Id.ToLowerInvariant() }, afterStory.Characters.Single(c => c.EntityId == hero.EntityId).StoryTags);
        Assert.Equal(others.OrderBy(p => p.Key), OtherLists(afterStory, hero.EntityId).OrderBy(p => p.Key));
    }

    private const string StoryTagsCheck = "/tmp/bg3-test-saves/story-tags-check.lsv";

    private static (TempDir dir, string copy) CopyStoryTagsCheck()
    {
        var dir = new TempDir();
        var folder = Path.Combine(dir.Path, "story", "Wyll__Story Tags Check");
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, "Story Tags Check.lsv");
        File.Copy(StoryTagsCheck, copy);
        return (dir, copy);
    }

    private static PartyMember Wyll(LoadedSave save) =>
        save.Characters.Single(c => c.StoryTags.Contains(TagCatalog.Resolve("REALLY_WYLL").Id, StringComparer.OrdinalIgnoreCase));

    private static string IdOf(string name) => TagCatalog.Resolve(name).Id.ToLowerInvariant();

    [Fact, Trait("Category", "Core")]
    public void Removing_a_tag_the_editor_added_works_and_leaves_other_characters_alone()
    {
        if (Existing(StoryTagsCheck) == null) return;
        var (dir, copy) = CopyStoryTagsCheck();
        using var _ = dir;
        var service = new SaveService();
        var loaded = service.Load(copy);
        var wyll = Wyll(loaded);
        Assert.Contains(IdOf("DRUID"), wyll.StoryTags);
        Assert.Contains(IdOf("PETPAL"), wyll.StoryTags);
        var others = OtherLists(loaded, wyll.EntityId);

        var result = service.Export(copy, new SaveEditRequest
        {
            Characters = { new CharacterEdit { EntityId = wyll.EntityId, RemovedTags = { "DRUID" }, ConfirmStoryTags = true } }
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story"));
        var after = service.Load(Written(result));
        var expected = wyll.StoryTags.Where(id => !id.Equals(IdOf("DRUID"), StringComparison.OrdinalIgnoreCase)).ToList();
        Assert.Equal(expected, Wyll(after).StoryTags);
        Assert.Contains(IdOf("PETPAL"), Wyll(after).StoryTags);
        Assert.Equal(others.OrderBy(p => p.Key), OtherLists(after, wyll.EntityId).OrderBy(p => p.Key));
    }

    [Fact, Trait("Category", "Core")]
    public void Removing_a_tag_the_game_added_works_by_game_name_or_id()
    {
        if (Existing(StoryTagsCheck) == null) return;
        var (dir, copy) = CopyStoryTagsCheck();
        using var _ = dir;
        var service = new SaveService();
        var loaded = service.Load(copy);
        var wyll = Wyll(loaded);
        string folkHero = IdOf("FOLKHERO");
        string playable = wyll.StoryTags.Single(id => TagCatalog.GameName(id) == "PLAYABLE");
        Assert.Null(TagCatalog.FindAddable(playable));
        Assert.Contains(folkHero, wyll.StoryTags);
        var others = OtherLists(loaded, wyll.EntityId);

        // FOLKHERO by its game name, PLAYABLE (not addable) by its stored ID, in one save.
        var result = service.Export(copy, new SaveEditRequest
        {
            Characters = { new CharacterEdit { EntityId = wyll.EntityId, RemovedTags = { "FOLKHERO", playable }, ConfirmStoryTags = true } }
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story"));
        var after = service.Load(Written(result));
        var expected = wyll.StoryTags.Where(id => !id.Equals(folkHero, StringComparison.OrdinalIgnoreCase) && !id.Equals(playable, StringComparison.OrdinalIgnoreCase)).ToList();
        Assert.Equal(expected, Wyll(after).StoryTags);
        Assert.Equal(others.OrderBy(p => p.Key), OtherLists(after, wyll.EntityId).OrderBy(p => p.Key));

        // A game-added tag removed without confirmation is refused, and nothing is written.
        int before = Directory.GetDirectories(Path.Combine(dir.Path, "story")).Length;
        Assert.Throws<SaveFormatException>(() => service.Export(copy, new SaveEditRequest
        {
            Characters = { new CharacterEdit { EntityId = wyll.EntityId, RemovedTags = { "BALDURIAN" } } }
        }, Path.Combine(dir.Path, "backups2"), Path.Combine(dir.Path, "story")));
        Assert.Equal(before, Directory.GetDirectories(Path.Combine(dir.Path, "story")).Length);
    }

    [Fact, Trait("Category", "Core")]
    public void Removing_one_of_several_tags_keeps_the_rest_in_order()
    {
        if (Existing(StoryTagsCheck) == null) return;
        var (dir, copy) = CopyStoryTagsCheck();
        using var _ = dir;
        var service = new SaveService();
        var loaded = service.Load(copy);
        var wyll = Wyll(loaded);
        Assert.True(wyll.StoryTags.Count >= 3);
        string middle = wyll.StoryTags[wyll.StoryTags.Count / 2];
        var others = OtherLists(loaded, wyll.EntityId);

        var result = service.Export(copy, new SaveEditRequest
        {
            Characters = { new CharacterEdit { EntityId = wyll.EntityId, RemovedTags = { middle }, ConfirmStoryTags = true } }
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story"));
        var after = service.Load(Written(result));
        Assert.Equal(wyll.StoryTags.Where(id => id != middle), Wyll(after).StoryTags);
        Assert.Equal(others.OrderBy(p => p.Key), OtherLists(after, wyll.EntityId).OrderBy(p => p.Key));
    }

    [Fact, Trait("Category", "Core")]
    public void Removing_the_last_tag_empties_the_list_and_leaves_other_characters_alone()
    {
        if (Existing(StoryTagsCheck) == null) return;
        var (dir, copy) = CopyStoryTagsCheck();
        using var _ = dir;
        var service = new SaveService();
        var loaded = service.Load(copy);
        var wyll = Wyll(loaded);
        var others = OtherLists(loaded, wyll.EntityId);
        string current = copy;
        int step = 0;
        // Remove every stored tag, one save at a time, ending with the last one.
        foreach (var id in wyll.StoryTags.ToList())
        {
            var result = service.Export(current, new SaveEditRequest
            {
                Characters = { new CharacterEdit { EntityId = wyll.EntityId, RemovedTags = { id }, ConfirmStoryTags = true } }
            }, Path.Combine(dir.Path, "backups" + step), Path.Combine(dir.Path, "story"));
            current = Written(result);
            step++;
        }
        var after = service.Load(current);
        var emptied = after.Characters.Single(c => c.EntityId == wyll.EntityId);
        Assert.Empty(emptied.StoryTags);
        Assert.True(emptied.CanEditTags);
        Assert.Equal(others.OrderBy(p => p.Key), OtherLists(after, wyll.EntityId).OrderBy(p => p.Key));

        // A tag can be added again to the emptied list.
        var again = service.Export(current, new SaveEditRequest
        {
            Characters = { new CharacterEdit { EntityId = wyll.EntityId, AddedTags = { "Faithwarden" } } }
        }, Path.Combine(dir.Path, "backups-again"), Path.Combine(dir.Path, "story"));
        Assert.Equal(new[] { IdOf("Faithwarden") }, service.Load(Written(again)).Characters.Single(c => c.EntityId == wyll.EntityId).StoryTags);
    }

    [Fact, Trait("Category", "Core")]
    public void Removing_and_adding_tags_in_one_save_applies_both()
    {
        if (Existing(StoryTagsCheck) == null) return;
        var (dir, copy) = CopyStoryTagsCheck();
        using var _ = dir;
        var service = new SaveService();
        var loaded = service.Load(copy);
        var wyll = Wyll(loaded);
        var others = OtherLists(loaded, wyll.EntityId);

        var result = service.Export(copy, new SaveEditRequest
        {
            Characters = { new CharacterEdit { EntityId = wyll.EntityId, RemovedTags = { "PETPAL", "DRUID" }, AddedTags = { "Faithwarden" }, ConfirmStoryTags = true } }
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story"));
        var after = service.Load(Written(result));
        var expected = wyll.StoryTags
            .Where(id => !id.Equals(IdOf("PETPAL"), StringComparison.OrdinalIgnoreCase) && !id.Equals(IdOf("DRUID"), StringComparison.OrdinalIgnoreCase))
            .Append(IdOf("Faithwarden")).ToList();
        Assert.Equal(expected, Wyll(after).StoryTags);
        Assert.Equal(others.OrderBy(p => p.Key), OtherLists(after, wyll.EntityId).OrderBy(p => p.Key));
    }

    [Fact, Trait("Category", "Core")]
    public void Stored_tags_show_their_game_name_and_run_together_names_are_tidied()
    {
        Assert.Equal("Playable", TagCatalog.Display("25bf5042-5bf6-4360-8df8-ab107ccb0d37"));
        Assert.Equal("Illithid Hidden Check", TagCatalog.Display("4835ba9d-c0d6-40fb-ad62-88f875b536c2"));
        Assert.Equal("Avatar", TagCatalog.Display("306b9b05-1057-4770-aa17-01af21acd650"));
        Assert.Equal("Downed Disabled", TagCatalog.Display("7095912e-fcb9-41dd-aec3-3cf7803e4b22"));
        Assert.Equal("In Camp", TagCatalog.Display("7fe47378-d9dc-48b4-b7be-53efbfbdca20"));
        Assert.StartsWith("Unknown tag ", TagCatalog.Display("00000000-0000-0000-0000-000000000001"));
        Assert.Equal("Background: Folk Hero", TagCatalog.Display(IdOf("FOLKHERO")));
        Assert.Equal("High Half-Elf", TagCatalog.Display(IdOf("REALLY_HIGHHALFELF")));
        Assert.Equal("Alignment: Evil", TagCatalog.Display(IdOf("ALIGN_EVIL")));
        Assert.Equal("Daisy: Desire Track", TagCatalog.Display(IdOf("DAISY_DESIRETRACK")));
        Assert.Equal("Race: Wood Elf", TagCatalog.Readable("Race: Woodelf"));
        Assert.Equal("True race: Half-Elf", TagCatalog.Readable("True race: Halfelf"));
        Assert.Equal("Companion: Lae'zel", TagCatalog.Readable("Companion: Laezel"));
        Assert.Equal("Race: Half-Orc", TagCatalog.Readable("Race: Halforc"));
        // Tidying does not merge different tags.
        Assert.Equal(TagCatalog.All.Count(), TagCatalog.All.Select(t => TagCatalog.Readable(t.DisplayName) + "|" + t.Name).Distinct().Count());
    }
}
