namespace Bg3Editor.Core;

/// <summary>
/// Changes a character's background (for example Acolyte to Sage) in all the places the save keeps it:
/// 1. game.character_creation.v0.BackgroundComponent - the background id (same-size overwrite).
///    Skills, the background passive and, for custom characters, the background tag are rebuilt from it
///    when the save loads; none of them are stored for a custom character.
/// 2. game.tags.v0.OsirisComponent - origin characters also keep their background tag in their story tag
///    list; the old tag is replaced by the new one at the same place.
/// 3. StorySave.bin - DB_GLO_Backgrounds_Players / DB_GLO_Backgrounds_Tags, which decide whose Inspiration
///    goals count (see StoryBackgroundPatch).
/// The global record of completed goals (game.background.v0.GoalsComponent) is per background, not per
/// character, so it is left unchanged.
/// </summary>
public static class BackgroundChanger
{
    public static (BackgroundInfo From, BackgroundInfo To) Resolve(PartyMember member, CharacterEdit edit, string? gameFolder)
    {
        var list = BackgroundCatalog.Load(gameFolder);
        var from = BackgroundCatalog.Find(member.BackgroundId, list)
            ?? throw new SaveFormatException(BackgroundCatalog.BlockReason(BackgroundRole.Unknown, member.DisplayName)!);
        var to = BackgroundCatalog.Find(edit.NewBackground, list)
            ?? throw new SaveFormatException($"\"{edit.NewBackground}\" is not a base-game background. Choose one of: {string.Join(", ", list.Where(b => !b.DarkUrgeOnly).Select(b => b.DisplayName))}.");
        return (from, to);
    }

    public static void Validate(PartyMember member, CharacterEdit edit, string? gameFolder)
    {
        string? blocked = BackgroundCatalog.BlockReason(member.BackgroundRole, member.DisplayName);
        if (blocked != null) throw new SaveFormatException(blocked);
        if (member.StoryUuid.Length == 0)
            throw new SaveFormatException($"{member.DisplayName}'s own id could not be found in this save, so the background cannot be changed.");
        var (from, to) = Resolve(member, edit, gameFolder);
        if (to.DarkUrgeOnly)
            throw new SaveFormatException("The Haunted One background belongs to the Dark Urge only; the game never gives it to anyone else, so it cannot be chosen here.");
        if (from.Id.Equals(to.Id, StringComparison.OrdinalIgnoreCase))
            throw new SaveFormatException($"{member.DisplayName} already has the {to.DisplayName} background.");
        if (edit.AddedTags.Concat(edit.RemovedTags).Select(t => { try { return TagCatalog.ResolveRemovable(t, member.StoryTags).Id; } catch { return t; } })
            .Any(BackgroundCatalog.IsBackgroundTag))
            throw new SaveFormatException("Change the background on its own, without adding or removing background tags in the same save.");
        if (!edit.ConfirmBackgroundChange)
            throw new SaveFormatException("A background change changes skills, Inspiration goals and dialogue checks, so the save was not written without confirmation:\n  "
                + string.Join("\n  ", BackgroundCatalog.Warnings(member.DisplayName, member.BackgroundRole, from, to).Concat(SaveService.BackgroundSkillNotes(member, edit)))
                + "\nConfirm with --confirm-background to save anyway.");
    }

    /// <summary>Writes the background id and swaps a stored background tag. Returns the story change to make.</summary>
    public static StoryBackgroundPatch.Request ApplyToCharacterData(NewAgeBlob blob, PartyMember member, CharacterEdit edit, string? gameFolder, List<string> report)
    {
        var (from, to) = Resolve(member, edit, gameFolder);
        if (!string.Equals(BackgroundStore.Read(blob, member.EntityIndex), from.Id, StringComparison.OrdinalIgnoreCase))
            throw new SaveFormatException($"{member.DisplayName}'s background changed since the save was opened, so nothing was written.");
        BackgroundStore.Write(blob, member.EntityIndex, to.Id, member.DisplayName);
        var stored = OsirisTagStore.TryRead(blob, member.EntityIndex);
        if (stored != null && stored.Contains(from.TagId, StringComparer.OrdinalIgnoreCase))
        {
            OsirisTagStore.ReplaceInPlace(blob, member.EntityIndex, from.TagId, to.TagId, member.DisplayName);
            report.Add($"{member.DisplayName}: background changed from {from.DisplayName} to {to.DisplayName}; the stored {from.DisplayName} tag was replaced with {to.DisplayName}.");
        }
        else
        {
            report.Add($"{member.DisplayName}: background changed from {from.DisplayName} to {to.DisplayName}.");
        }
        return new StoryBackgroundPatch.Request(member.StoryUuid, member.DisplayName, from.TagId, to.TagId);
    }

    public static void ApplyToStory(LspkPackage package, List<StoryBackgroundPatch.Request> requests, List<string> report)
    {
        var file = package.Find(StoryBackgroundPatch.FileName)
            ?? throw new SaveFormatException("This save has no story file, so the background was not changed.");
        var result = StoryBackgroundPatch.Apply(file.Uncompressed, requests);
        report.AddRange(result.Notes);
        if (result.Changed)
            package.Replace(StoryBackgroundPatch.FileName, result.Bytes);
    }

    /// <summary>Reads the written save back: new background ids, no old background tag in story lists, and party rows on the new tag.</summary>
    public static void AssertWritten(LoadedSave original, LoadedSave written, LspkPackage package, SaveEditRequest edits)
    {
        var story = package.Find(StoryBackgroundPatch.FileName)?.Uncompressed;
        var rows = story != null ? StoryBackgroundPatch.ReadPlayers(story) : new List<(string, string)>();
        var party = story != null ? StoryBackgroundPatch.ReadParty(story) : new List<string>();
        foreach (var edit in edits.Characters.Where(e => e.NewBackground != null))
        {
            var member = written.Characters.FirstOrDefault(c => c.EntityId.Equals(edit.EntityId, StringComparison.OrdinalIgnoreCase))
                ?? throw new SaveFormatException("A character was missing when the new save was read back, so it was not kept.");
            var to = BackgroundCatalog.Find(edit.NewBackground, BackgroundCatalog.Load(edits.GameFolder))!;
            if (!member.BackgroundId.Equals(to.Id, StringComparison.OrdinalIgnoreCase))
                throw new SaveFormatException($"{member.DisplayName}'s new background was not in the written save, so it was not kept.");
            var before = original.Characters.First(c => c.EntityId.Equals(edit.EntityId, StringComparison.OrdinalIgnoreCase));
            var from = BackgroundCatalog.Find(before.BackgroundId)!;
            if (member.StoryTags.Contains(from.TagId, StringComparer.OrdinalIgnoreCase))
                throw new SaveFormatException($"{member.DisplayName} still has the old background's tag, so the save was not kept.");
            if (before.StoryTags.Contains(from.TagId, StringComparer.OrdinalIgnoreCase) && !member.StoryTags.Contains(to.TagId, StringComparer.OrdinalIgnoreCase))
                throw new SaveFormatException($"{member.DisplayName}'s new background tag was not stored, so the save was not kept.");
            var untouched = before.StoryTags.Where(t => !t.Equals(from.TagId, StringComparison.OrdinalIgnoreCase) && !t.Equals(to.TagId, StringComparison.OrdinalIgnoreCase)).ToList();
            if (!untouched.SequenceEqual(member.StoryTags.Where(t => !t.Equals(to.TagId, StringComparison.OrdinalIgnoreCase)), StringComparer.OrdinalIgnoreCase))
                throw new SaveFormatException($"{member.DisplayName}'s other story tags changed, so the save was not kept.");
            string who = member.StoryUuid;
            var mine = rows.Where(r => r.Item1 == who).Select(r => r.Item2).ToList();
            if (mine.Any(t => BackgroundCatalog.IsBackgroundTag(t) && !t.Equals(to.TagId, StringComparison.OrdinalIgnoreCase)))
                throw new SaveFormatException($"{member.DisplayName}'s Inspiration goals still point at the old background, so the save was not kept.");
            if (party.Contains(who) && !mine.Contains(to.TagId, StringComparer.OrdinalIgnoreCase))
                throw new SaveFormatException($"{member.DisplayName}'s Inspiration goals were not switched to the new background, so the save was not kept.");
        }
    }
}
