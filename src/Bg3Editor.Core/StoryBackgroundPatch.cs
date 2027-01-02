using LSLib.LS.Story;

namespace Bg3Editor.Core;

/// <summary>
/// Inspiration goal tracking lives in the story (StorySave.bin), in two databases the game's own
/// GLO_Backgrounds script keeps:
///   DB_GLO_Backgrounds_Players(character, background tag) - one row per party member (DB_Players)
///     whose tag matches a background goal. Goal rewards check this row, not the live tag.
///   DB_GLO_Backgrounds_Tags(background tag) - the distinct tags in the rows above.
/// The script adds a row when a party member joins (DB_Players) or gets a tag (TagSet), and removes it
/// only when they leave the party, so after an offline background change the row would keep the old
/// background. This patch replaces that row (and keeps the tag list consistent) the way the script
/// would have written it, using the tag value the game's own goal table uses.
///
/// Only those two databases' fact lists are rewritten, in place; every other byte of StorySave.bin stays
/// exactly as the game wrote it. The patch refuses when the story cannot be read, the databases are not
/// found once, or re-writing their current facts does not reproduce the game's bytes exactly.
/// </summary>
public static class StoryBackgroundPatch
{
    public const string FileName = "StorySave.bin";
    public const string PlayersDb = "DB_GLO_Backgrounds_Players";
    public const string TagsDb = "DB_GLO_Backgrounds_Tags";
    public const string PartyDb = "DB_Players";
    public const string GoalDb = "DB_GLO_Backgrounds_Goal";

    public sealed record Request(string CharacterUuid, string CharacterName, string OldTagId, string NewTagId);

    public sealed class Result
    {
        public required byte[] Bytes { get; init; }
        public bool Changed { get; init; }
        public List<string> Notes { get; } = new();
    }

    /// <summary>The rows of DB_GLO_Backgrounds_Players as (character GUID, tag GUID), in stored order.</summary>
    public static List<(string Character, string Tag)> ReadPlayers(byte[] storyBytes)
    {
        var story = ReadStory(storyBytes);
        return Single(story, PlayersDb, 2).Facts.Select(f => (GuidOf(f.Columns[0]), GuidOf(f.Columns[1]))).ToList();
    }

    public static List<string> ReadTags(byte[] storyBytes)
    {
        var story = ReadStory(storyBytes);
        return Single(story, TagsDb, 1).Facts.Select(f => GuidOf(f.Columns[0])).ToList();
    }

    public static List<string> ReadParty(byte[] storyBytes)
    {
        var story = ReadStory(storyBytes);
        return Single(story, PartyDb, 1).Facts.Select(f => GuidOf(f.Columns[0])).ToList();
    }

    public static Result Apply(byte[] storyBytes, IReadOnlyList<Request> requests)
    {
        var story = ReadStory(storyBytes);
        var players = Single(story, PlayersDb, 2);
        var tags = Single(story, TagsDb, 1);
        var party = Single(story, PartyDb, 1);
        var goals = story.Databases.Values.Where(d => d.OwnerNode?.Name == GoalDb).OrderByDescending(d => d.Parameters.Types.Count).ToList();
        if (goals.Count == 0)
            throw new SaveFormatException("This save's story has no background goal table, so the background was not changed.");
        foreach (var db in new[] { players, tags })
        {
            if (!Serialize(story, db.Facts).AsSpan().SequenceEqual(storyBytes.AsSpan((int)db.FactsStart, (int)(db.FactsEnd - db.FactsStart))))
                throw new SaveFormatException("The story's background goal list is not laid out the way this editor can rewrite exactly, so the background was not changed.");
        }

        var result = new Result { Bytes = storyBytes, Changed = false };
        var playerFacts = players.Facts.ToList();
        var removedTags = new List<string>();
        bool changed = false;
        foreach (var request in requests)
        {
            string who = request.CharacterUuid.ToLowerInvariant();
            var partyFact = party.Facts.FirstOrDefault(f => GuidOf(f.Columns[0]) == who);
            Value newTag = TagValue(goals, request.NewTagId)
                ?? throw new SaveFormatException($"The story has no goals for the new background's tag, so {request.CharacterName}'s background was not changed.");
            int at = playerFacts.FindIndex(f => GuidOf(f.Columns[0]) == who && GuidOf(f.Columns[1]) == request.OldTagId.ToLowerInvariant());
            bool hasNew = playerFacts.Any(f => GuidOf(f.Columns[0]) == who && GuidOf(f.Columns[1]) == request.NewTagId.ToLowerInvariant());
            if (at >= 0)
            {
                var old = playerFacts[at];
                playerFacts.RemoveAt(at);
                removedTags.Add(request.OldTagId.ToLowerInvariant());
                if (!hasNew)
                {
                    playerFacts.Insert(at, new Fact { Columns = new List<Value> { Clone(old.Columns[0]), Retarget(old.Columns[1], newTag) } });
                    hasNew = true;
                }
                changed = true;
                result.Notes.Add($"{request.CharacterName}: Inspiration goals switched from the old background to the new one.");
            }
            else if (partyFact != null && !hasNew)
            {
                var template = playerFacts.FirstOrDefault();
                var character = Clone(partyFact.Columns[0]);
                var tag = template != null ? Retarget(template.Columns[1], newTag) : Clone(newTag);
                playerFacts.Add(new Fact { Columns = new List<Value> { character, tag } });
                changed = true;
                result.Notes.Add($"{request.CharacterName}: Inspiration goals for the new background were turned on.");
            }
            else
            {
                result.Notes.Add(partyFact == null
                    ? $"{request.CharacterName} is not in the active party; the game sets up their Inspiration goals from the new background when they join."
                    : $"{request.CharacterName}'s Inspiration goals already use the new background.");
            }
        }
        if (!changed) return result;

        // DB_GLO_Backgrounds_Tags: the distinct tags still used by a row, in place where possible.
        var wanted = playerFacts.Select(f => GuidOf(f.Columns[1])).Distinct().ToList();
        var tagFacts = new List<Fact>();
        var present = new HashSet<string>();
        var toAdd = new Queue<string>(wanted.Where(t => !tags.Facts.Any(f => GuidOf(f.Columns[0]) == t)));
        foreach (var fact in tags.Facts)
        {
            string id = GuidOf(fact.Columns[0]);
            if (wanted.Contains(id) && present.Add(id)) { tagFacts.Add(fact); continue; }
            if (toAdd.Count > 0)
            {
                string add = toAdd.Dequeue();
                tagFacts.Add(new Fact { Columns = new List<Value> { Retarget(fact.Columns[0], TagValue(goals, add)!) } });
                present.Add(add);
            }
        }
        while (toAdd.Count > 0)
        {
            string add = toAdd.Dequeue();
            var template = tags.Facts.FirstOrDefault();
            var value = template != null ? Retarget(template.Columns[0], TagValue(goals, add)!) : Clone(TagValue(goals, add)!);
            tagFacts.Add(new Fact { Columns = new List<Value> { value } });
            present.Add(add);
        }

        byte[] playersBytes = Serialize(story, playerFacts);
        byte[] tagsBytes = Serialize(story, tagFacts);
        var spans = new List<(long Start, long End, byte[] Bytes)>
        {
            (players.FactsStart, players.FactsEnd, playersBytes),
            (tags.FactsStart, tags.FactsEnd, tagsBytes)
        }.OrderBy(s => s.Start).ToList();
        if (spans[0].End > spans[1].Start)
            throw new SaveFormatException("The story's background goal lists overlap, so the background was not changed.");
        using var output = new MemoryStream(storyBytes.Length + 512);
        long cursor = 0;
        foreach (var span in spans)
        {
            output.Write(storyBytes, (int)cursor, (int)(span.Start - cursor));
            output.Write(span.Bytes);
            cursor = span.End;
        }
        output.Write(storyBytes, (int)cursor, storyBytes.Length - (int)cursor);
        var patched = output.ToArray();

        Verify(storyBytes, patched, story, playerFacts, tagFacts);
        var done = new Result { Bytes = patched, Changed = true };
        done.Notes.AddRange(result.Notes);
        return done;
    }

    /// <summary>Reads the patched story back: it must parse, hold exactly the planned rows, and keep every other database.</summary>
    private static void Verify(byte[] before, byte[] after, Story original, List<Fact> playerFacts, List<Fact> tagFacts)
    {
        Story check;
        try { check = new StoryReader().Read(new MemoryStream(after)); }
        catch (Exception ex) { throw new SaveFormatException("The changed story could not be read back, so the save was not kept. " + ex.Message); }
        if (check.Databases.Count != original.Databases.Count || check.Goals.Count != original.Goals.Count || check.Nodes.Count != original.Nodes.Count)
            throw new SaveFormatException("The changed story does not have the same parts as the original, so the save was not kept.");
        string Dump(IEnumerable<Fact> facts) => string.Join("\n", facts.Select(f => string.Join("|", f.Columns.Select(c => c.TypeId + ":" + (c.StringValue ?? c.IntValue.ToString())))));
        if (Dump(Single(check, PlayersDb, 2).Facts) != Dump(playerFacts) || Dump(Single(check, TagsDb, 1).Facts) != Dump(tagFacts))
            throw new SaveFormatException("The changed story's Inspiration goal list was not stored as planned, so the save was not kept.");
        // Every other database keeps the same number of facts at the same place relative to the change.
        foreach (var pair in original.Databases)
        {
            if (!check.Databases.TryGetValue(pair.Key, out var now) || now.Facts.Count != pair.Value.Facts.Count)
            {
                string name = pair.Value.OwnerNode?.Name ?? "";
                if (name == PlayersDb || name == TagsDb) continue;
                throw new SaveFormatException("Another story table changed while the background was changed, so the save was not kept.");
            }
        }
        _ = before;
    }

    private static Story ReadStory(byte[] bytes)
    {
        try { return new StoryReader().Read(new MemoryStream(bytes, writable: false)); }
        catch (Exception ex) { throw new SaveFormatException("This save's story could not be read, so the background was not changed. " + ex.Message); }
    }

    private static Database Single(Story story, string name, int parameters)
    {
        var found = story.Databases.Values.Where(d => d.OwnerNode?.Name == name && d.Parameters.Types.Count == parameters).ToList();
        if (found.Count != 1 || found[0].FactsStart < 0 || found[0].FactsEnd < found[0].FactsStart)
            throw new SaveFormatException($"This save's story does not have the expected {name} table, so the background was not changed.");
        return found[0];
    }

    private static byte[] Serialize(Story story, List<Fact> facts)
    {
        using var stream = new MemoryStream();
        using (var writer = new OsiWriter(stream, true))
        {
            writer.MajorVersion = story.MajorVersion;
            writer.MinorVersion = story.MinorVersion;
            writer.ShortTypeIds = story.ShortTypeIds;
            writer.Enums = story.Enums;
            if (writer.Ver >= OsiVersion.VerScramble) writer.Scramble = 0xAD;
            foreach (var type in story.Types.Values)
                if (type.Alias != 0) writer.TypeAliases[type.Index] = story.FindBuiltinTypeId(type.Index);
            writer.WriteList(facts);
        }
        return stream.ToArray();
    }

    /// <summary>The tag value exactly as the game's own goal table stores it (for example "SAGE_dad18490-...").</summary>
    private static Value? TagValue(List<Database> goals, string tagId)
    {
        string wanted = tagId.ToLowerInvariant();
        foreach (var db in goals)
            foreach (var fact in db.Facts)
                if (fact.Columns.Count > 0 && GuidOf(fact.Columns[0]) == wanted) return fact.Columns[0];
        return null;
    }

    /// <summary>
    /// A copy of a value already in the target table that names another tag, in the same form:
    /// the game stores a tag set by an event as a bare id (type 5) and one taken from a constant as
    /// NAME_id (type 15); the row keeps its form so only the id changes.
    /// </summary>
    private static Value Retarget(Value shape, Value source)
    {
        var copy = Clone(shape);
        string text = shape.StringValue ?? "";
        copy.StringValue = text.Length == 36 && Guid.TryParse(text, out _) ? GuidOf(source) : source.StringValue;
        return copy;
    }

    private static Value Clone(Value v) => new()
    {
        TypeId = v.TypeId,
        IntValue = v.IntValue,
        Int64Value = v.Int64Value,
        FloatValue = v.FloatValue,
        StringValue = v.StringValue,
        IsValid = v.IsValid,
        OutParam = v.OutParam,
        IsAType = v.IsAType,
        Index = v.Index,
        Unused = v.Unused,
        Adapted = v.Adapted
    };

    /// <summary>The GUID part of a story value ("S_Player_Gale_ad9af97d-..." gives "ad9af97d-...").</summary>
    internal static string GuidOf(Value value)
    {
        string text = value.StringValue ?? "";
        if (text.Length >= 36 && Guid.TryParse(text[^36..], out _)) return text[^36..].ToLowerInvariant();
        return text.ToLowerInvariant();
    }
}
