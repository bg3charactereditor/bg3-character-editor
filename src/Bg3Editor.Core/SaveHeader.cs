using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LSLib.LS;
using LSLib.LS.Enums;

namespace Bg3Editor.Core;

/// <summary>
/// Patch 8 playtime is the UInt meta.lsf TimeStamp and the matching Globals
/// Journal CurrentGameTime, both in seconds. Healthy inspected saves store the
/// same value in both places. SaveInfo.json has no playtime field. A save name
/// can keep the playtime from when that save slot was first named.
/// </summary>
public static class SaveHeader
{
    public const uint OverflowSeconds = 10000u * 3600u;

    public static SaveHeaderState Read(LspkPackage package)
    {
        var state = new SaveHeaderState();
        var metaFile = package.Find("meta.lsf");
        if (metaFile != null)
            ReadMeta(metaFile.Uncompressed, state);

        var globalsFile = package.Find("Globals.lsf");
        if (globalsFile != null)
        {
            var globals = LsfDocument.Read(globalsFile.Uncompressed);
            var journal = globals.FindNode("Journal");
            if (journal != null)
                state.CurrentGameTime = globals.ReadUInt(journal, "CurrentGameTime");
        }

        var info = package.Find("SaveInfo.json");
        if (info != null)
        {
            using var doc = JsonDocument.Parse(info.Uncompressed);
            var root = doc.RootElement;
            state.SaveName = root.TryGetProperty("Save Name", out var name) ? name.GetString() ?? "" : "";
            state.SaveInfoVersion = root.TryGetProperty("Game Version", out var version) ? version.GetString() ?? "" : "";
            state.SaveInfoLevel = root.TryGetProperty("Current Level", out var level) ? level.GetString() ?? "" : "";
            if (root.TryGetProperty("Difficulty", out var difficulty) && difficulty.ValueKind == JsonValueKind.Array)
            {
                var labels = difficulty.EnumerateArray().Select(v => v.GetString() ?? "").Where(v => v.Length > 0).ToList();
                if (labels.Count > 0) state.SaveInfoDifficulty = labels[0];
                if (labels.Count > 1) state.SaveInfoRuleset = labels[1];
            }
        }

        var campaign = CampaignRules.Read(package);
        if (campaign.RulesetIds.Count > 0)
            state.MetaDifficulty = CampaignRules.DifficultyLabel(campaign.RulesetIds[0]);
        if (campaign.RulesetIds.Count > 1)
            state.MetaRuleset = CampaignRules.RulesetLabel(campaign.RulesetIds[1]);
        state.Issues = FindIssues(state);
        return state;
    }

    public static bool Apply(LspkPackage package, SaveEditRequest edits)
    {
        if (edits.PlayHours == null && edits.PlayMinutes == null && !edits.SyncHeader)
            return false;

        var before = Read(package);
        if (edits.PlayHours != null || edits.PlayMinutes != null)
        {
            if (edits.PlayHours == null || edits.PlayMinutes == null)
                throw new SaveFormatException("Set playtime with both hours and minutes.");
            int hours = edits.PlayHours.Value;
            int minutes = edits.PlayMinutes.Value;
            if (hours < 0 || hours > 9999 || minutes < 0 || minutes > 59)
                throw new SaveFormatException("Playtime must be 0 to 9999 hours and 0 to 59 minutes.");
            if (before.TimeStamp == null || before.CurrentGameTime == null)
                throw new SaveFormatException("This save has no verified playtime field, so playtime was left unchanged.");
            uint seconds = (uint)(hours * 3600 + minutes * 60);
            WritePlaytime(package, seconds);
        }

        if (edits.SyncHeader)
            SyncSaveInfo(package, before);

        var after = Read(package);
        if (edits.PlayHours != null)
        {
            uint wanted = (uint)(edits.PlayHours.Value * 3600 + edits.PlayMinutes!.Value * 60);
            if (after.TimeStamp != wanted || after.CurrentGameTime != wanted)
                throw new SaveFormatException("Playtime was written, but the save did not read it back. It was not kept.");
        }
        if (edits.SyncHeader && after.Issues.Any(issue => issue.CanSync))
            throw new SaveFormatException("The save header was repaired, but a metadata mismatch is still present. It was not kept.");
        return true;
    }

    public static string FormatPlaytime(uint? seconds)
    {
        if (seconds == null) return "Playtime is not stored in this save.";
        uint value = seconds.Value;
        uint hours = value / 3600;
        uint minutes = (value % 3600) / 60;
        return hours + "h " + minutes + "m";
    }

    public static void WritePlaytime(LspkPackage package, uint seconds)
    {
        var metaFile = package.Require("meta.lsf");
        package.Replace("meta.lsf", WriteMetaTimeStamp(metaFile.Uncompressed, seconds));

        var globalsFile = package.Require("Globals.lsf");
        var globals = LsfDocument.Read(globalsFile.Uncompressed);
        var journal = globals.FindNode("Journal")
            ?? throw new SaveFormatException("The save has no Journal playtime field.");
        globals.SetUInt(journal, "CurrentGameTime", seconds);
        package.Replace("Globals.lsf", globals.Write());
    }

    private static void SyncSaveInfo(LspkPackage package, SaveHeaderState state)
    {
        var file = package.Find("SaveInfo.json")
            ?? throw new SaveFormatException("This save has no SaveInfo.json to repair.");
        var node = JsonNode.Parse(file.Uncompressed) as JsonObject
            ?? throw new SaveFormatException("The save summary could not be repaired.");
        bool changed = false;
        if (!string.IsNullOrWhiteSpace(state.MetaGameVersion)
            && !string.Equals(state.SaveInfoVersion, state.MetaGameVersion, StringComparison.Ordinal))
        {
            node["Game Version"] = state.MetaGameVersion;
            changed = true;
        }
        if (!string.IsNullOrWhiteSpace(state.MetaLevel)
            && !string.Equals(state.SaveInfoLevel, state.MetaLevel, StringComparison.Ordinal))
        {
            node["Current Level"] = state.MetaLevel;
            changed = true;
        }
        if (!string.IsNullOrWhiteSpace(state.MetaDifficulty) && !string.IsNullOrWhiteSpace(state.MetaRuleset)
            && (!string.Equals(state.SaveInfoDifficulty, state.MetaDifficulty, StringComparison.Ordinal)
                || !string.Equals(state.SaveInfoRuleset, state.MetaRuleset, StringComparison.Ordinal)))
        {
            node["Difficulty"] = new JsonArray(state.MetaDifficulty, state.MetaRuleset);
            changed = true;
        }
        if (!changed) return;
        package.Replace("SaveInfo.json", Encoding.UTF8.GetBytes(node.ToJsonString(new JsonSerializerOptions { WriteIndented = true })));
    }

    private static List<HeaderIssue> FindIssues(SaveHeaderState state)
    {
        var issues = new List<HeaderIssue>();
        if (state.TimeStamp == null)
            issues.Add(new HeaderIssue("Playtime", "meta.lsf has no TimeStamp field.", false));
        if (state.CurrentGameTime == null)
            issues.Add(new HeaderIssue("Playtime", "Globals.lsf has no Journal CurrentGameTime field.", false));
        if (state.TimeStamp is uint stamp && state.CurrentGameTime is uint gameTime && stamp != gameTime)
            issues.Add(new HeaderIssue("Playtime", "meta.lsf TimeStamp and Journal CurrentGameTime do not match.", false));
        if (state.TimeStamp is uint played && played >= OverflowSeconds)
            issues.Add(new HeaderIssue("Playtime", "Playtime is " + FormatPlaytime(played) + ", which is the overflowed value this repair can replace.", false));
        if (!string.IsNullOrWhiteSpace(state.MetaGameVersion) && !string.IsNullOrWhiteSpace(state.SaveInfoVersion)
            && !string.Equals(state.MetaGameVersion, state.SaveInfoVersion, StringComparison.Ordinal))
            issues.Add(new HeaderIssue("Game Version", "SaveInfo.json and meta.lsf list different game versions.", true));
        if (!string.IsNullOrWhiteSpace(state.MetaLevel) && !string.IsNullOrWhiteSpace(state.SaveInfoLevel)
            && !string.Equals(state.MetaLevel, state.SaveInfoLevel, StringComparison.Ordinal))
            issues.Add(new HeaderIssue("Current Level", "SaveInfo.json and meta.lsf list different levels.", true));
        if (!string.IsNullOrWhiteSpace(state.MetaDifficulty) && !string.IsNullOrWhiteSpace(state.SaveInfoDifficulty)
            && !string.Equals(state.MetaDifficulty, state.SaveInfoDifficulty, StringComparison.Ordinal))
            issues.Add(new HeaderIssue("Difficulty", "SaveInfo.json and meta.lsf list different difficulty labels.", true));
        if (!string.IsNullOrWhiteSpace(state.MetaRuleset) && !string.IsNullOrWhiteSpace(state.SaveInfoRuleset)
            && !string.Equals(state.MetaRuleset, state.SaveInfoRuleset, StringComparison.Ordinal))
            issues.Add(new HeaderIssue("Ruleset", "SaveInfo.json and meta.lsf list different rulesets.", true));
        return issues;
    }

    private static void ReadMeta(byte[] bytes, SaveHeaderState state)
    {
        try
        {
            var meta = LsfDocument.Read(bytes);
            var node = FindMetaData(meta);
            if (node != null)
            {
                state.TimeStamp = meta.ReadUInt(node, "TimeStamp");
                state.MetaLevel = meta.ReadString(node, "Level") ?? "";
                state.LeaderName = meta.ReadString(node, "LeaderName") ?? "";
            }
            state.MetaGameVersion = ReadMetaVersion(meta);
        }
        catch (SaveFormatException)
        {
            ReadMetaWithLibrary(bytes, state);
        }
    }

    private static byte[] WriteMetaTimeStamp(byte[] bytes, uint seconds)
    {
        try
        {
            var meta = LsfDocument.Read(bytes);
            var metaNode = FindMetaData(meta)
                ?? throw new SaveFormatException("The save header has no MetaData node.");
            meta.SetUInt(metaNode, "TimeStamp", seconds);
            return meta.Write();
        }
        catch (SaveFormatException)
        {
            return WriteMetaTimeStampWithLibrary(bytes, seconds);
        }
    }

    private static LsfNode? FindMetaData(LsfDocument meta) =>
        meta.Nodes.FirstOrDefault(node => node.Name == "MetaData" && meta.FindAttribute(node, "TimeStamp") != null)
        ?? meta.Nodes.FirstOrDefault(node => node.Name == "MetaData" && meta.FindAttribute(node, "Level") != null);

    private static string ReadMetaVersion(LsfDocument meta)
    {
        var version = meta.Nodes.FirstOrDefault(n => n.Name == "GameVersion");
        return version == null ? "" : meta.ReadString(version, "Object") ?? "";
    }

    private static void ReadMetaWithLibrary(byte[] bytes, SaveHeaderState state)
    {
        var resource = ReadLibrary(bytes);
        var settings = new NodeSerializationSettings();
        foreach (var region in resource.Regions.Values)
            ReadLibraryMeta(region, state, settings);
    }

    private static void ReadLibraryMeta(Node node, SaveHeaderState state, NodeSerializationSettings settings)
    {
        if (node.Attributes.TryGetValue("TimeStamp", out var stamp) && uint.TryParse(stamp.AsString(settings), out uint seconds))
            state.TimeStamp = seconds;
        if (node.Name == "MetaData" && node.Attributes.TryGetValue("Level", out var level))
            state.MetaLevel = level.AsString(settings);
        if (node.Attributes.TryGetValue("LeaderName", out var leader))
            state.LeaderName = leader.AsString(settings);
        if (node.Name == "GameVersion" && node.Attributes.TryGetValue("Object", out var version))
            state.MetaGameVersion = version.AsString(settings);
        foreach (var children in node.Children.Values)
        {
            foreach (var child in children)
                ReadLibraryMeta(child, state, settings);
        }
    }

    private static byte[] WriteMetaTimeStampWithLibrary(byte[] bytes, uint seconds)
    {
        var resource = ReadLibrary(bytes);
        int written = 0;
        foreach (var region in resource.Regions.Values)
            written += WriteLibraryTimeStamp(region, seconds);
        if (written != 1)
            throw new SaveFormatException("The save header has no TimeStamp field.");

        using var output = new MemoryStream();
        var writer = new LSFWriter(output);
        writer.Version = (LSFVersion)BinaryUtil.U32(bytes, 4);
        writer.Compression = LSLib.LS.CompressionMethod.Zstd;
        writer.Write(resource);
        return output.ToArray();
    }

    private static int WriteLibraryTimeStamp(Node node, uint seconds)
    {
        int written = 0;
        if (node.Attributes.TryGetValue("TimeStamp", out var stamp))
        {
            stamp.Value = seconds;
            written++;
        }
        foreach (var children in node.Children.Values)
        {
            foreach (var child in children)
                written += WriteLibraryTimeStamp(child, seconds);
        }
        return written;
    }

    private static Resource ReadLibrary(byte[] bytes)
    {
        using var input = new MemoryStream(bytes);
        using var reader = new LSFReader(input);
        return reader.Read();
    }
}

public sealed class SaveHeaderState
{
    public uint? TimeStamp { get; set; }
    public uint? CurrentGameTime { get; set; }
    public string SaveName { get; set; } = "";
    public string SaveInfoVersion { get; set; } = "";
    public string MetaGameVersion { get; set; } = "";
    public string SaveInfoLevel { get; set; } = "";
    public string MetaLevel { get; set; } = "";
    public string SaveInfoDifficulty { get; set; } = "";
    public string SaveInfoRuleset { get; set; } = "";
    public string MetaDifficulty { get; set; } = "";
    public string MetaRuleset { get; set; } = "";
    public string LeaderName { get; set; } = "";
    public List<HeaderIssue> Issues { get; set; } = new();
    public uint? PlaySeconds => TimeStamp ?? CurrentGameTime;
    public bool PlaytimeOverflow => PlaySeconds is uint seconds && seconds >= SaveHeader.OverflowSeconds;
}

public sealed class HeaderIssue
{
    public HeaderIssue(string field, string message, bool canSync)
    {
        Field = field;
        Message = message;
        CanSync = canSync;
    }

    public string Field { get; }
    public string Message { get; }
    public bool CanSync { get; }
}
