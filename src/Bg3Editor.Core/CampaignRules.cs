using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LSLib.LS;
using LSLib.LS.Enums;

namespace Bg3Editor.Core;

/// <summary>
/// Difficulty and ruleset GUIDs read from Patch 8 meta.lsf and SaveInfo.json.
/// CustomRulesetValues was empty on every inspected save, so those modifier
/// values are shown and not written.
/// </summary>
public static class CampaignRules
{
    public const string DifficultyMedium = "d6522dc4-1d76-462e-9959-e8a0fd76f4ed";
    public const string DifficultyHard = "3f777143-d1de-4035-b9e5-23763148b1fd";
    public const string RulesetLarian = "3f1cb183-ef6e-4db6-b2ed-a703cb217264";
    public const string RulesetHonour = "5d595a7a-6182-4559-b404-ed7cc7ad8ada";

    public static CampaignState Read(LspkPackage package)
    {
        var state = new CampaignState();
        var info = package.Find("SaveInfo.json");
        if (info != null)
        {
            using var doc = JsonDocument.Parse(info.Uncompressed);
            if (doc.RootElement.TryGetProperty("Difficulty", out var difficulty) && difficulty.ValueKind == JsonValueKind.Array)
            {
                var labels = difficulty.EnumerateArray().Select(v => v.GetString() ?? "").Where(v => v.Length > 0).ToList();
                if (labels.Count > 0) state.DifficultyLabel = labels[0];
                if (labels.Count > 1) state.RulesetLabel = labels[1];
            }
        }

        var meta = package.Find("meta.lsf");
        if (meta == null) return state;
        var resource = ReadLsf(meta.Uncompressed);
        var settings = new NodeSerializationSettings();
        foreach (var region in resource.Regions.Values)
            ReadMeta(region, state, settings);
        state.CanEditRuleset = state.RulesetIds.Count == 2
            && IsDifficulty(state.RulesetIds[0])
            && IsRuleset(state.RulesetIds[1])
            && !state.HasCustomValues;
        return state;
    }

    public static bool Apply(LspkPackage package, SaveEditRequest edits)
    {
        if (edits.HonourRuleset == null && string.IsNullOrWhiteSpace(edits.Difficulty)) return false;
        var current = Read(package);
        if (!current.CanEditRuleset)
            throw new SaveFormatException("This save's difficulty rules could not be edited. Custom difficulty values were left unchanged because no inspected Patch 8 save stored them.");

        string difficultyId = current.RulesetIds[0];
        string rulesetId = current.RulesetIds[1];
        if (!string.IsNullOrWhiteSpace(edits.Difficulty))
        {
            difficultyId = edits.Difficulty.Trim() switch
            {
                "Balanced" or "Medium" or "DifficultyMedium" => DifficultyMedium,
                "Tactician" or "Hard" or "DifficultyHard" => DifficultyHard,
                _ => throw new SaveFormatException("Difficulty can be set to Balanced or Tactician. Explorer was not present in the inspected saves, so it is not written.")
            };
        }
        if (edits.HonourRuleset is bool honour)
            rulesetId = honour ? RulesetHonour : RulesetLarian;

        if (difficultyId.Equals(current.RulesetIds[0], StringComparison.OrdinalIgnoreCase)
            && rulesetId.Equals(current.RulesetIds[1], StringComparison.OrdinalIgnoreCase))
            return false;

        var meta = package.Require("meta.lsf");
        byte[] rewritten = RewriteMeta(meta.Uncompressed, difficultyId, rulesetId);
        package.Replace("meta.lsf", rewritten);
        RewriteSaveInfo(package, DifficultyLabel(difficultyId), RulesetLabel(rulesetId));

        var again = Read(package);
        if (again.RulesetIds.Count != 2
            || !again.RulesetIds[0].Equals(difficultyId, StringComparison.OrdinalIgnoreCase)
            || !again.RulesetIds[1].Equals(rulesetId, StringComparison.OrdinalIgnoreCase)
            || !again.DifficultyLabel.Equals(DifficultyLabel(difficultyId), StringComparison.Ordinal)
            || !again.RulesetLabel.Equals(RulesetLabel(rulesetId), StringComparison.Ordinal))
            throw new SaveFormatException("The difficulty rules were written, but the save did not read them back. It was not kept.");
        return true;
    }

    public static string DifficultyLabel(string id) => id.ToLowerInvariant() switch
    {
        DifficultyMedium => "DifficultyMedium",
        DifficultyHard => "DifficultyHard",
        _ => id
    };

    public static string RulesetLabel(string id) => id.ToLowerInvariant() switch
    {
        RulesetLarian => "RulesetLarian",
        RulesetHonour => "RulesetHonour",
        _ => id
    };

    public static string FriendlyDifficulty(CampaignState state)
    {
        string difficulty = state.DifficultyLabel switch
        {
            "DifficultyMedium" => "Balanced",
            "DifficultyHard" => "Tactician",
            "DifficultyEasy" => "Explorer",
            _ => string.IsNullOrWhiteSpace(state.DifficultyLabel) ? "Unknown difficulty" : state.DifficultyLabel
        };
        string ruleset = state.RulesetLabel switch
        {
            "RulesetLarian" => "Standard Ruleset",
            "RulesetHonour" => "Honour Ruleset",
            _ => string.IsNullOrWhiteSpace(state.RulesetLabel) ? "Unknown ruleset" : state.RulesetLabel
        };
        return difficulty + ", " + ruleset;
    }

    private static bool IsDifficulty(string id) =>
        id.Equals(DifficultyMedium, StringComparison.OrdinalIgnoreCase)
        || id.Equals(DifficultyHard, StringComparison.OrdinalIgnoreCase);

    private static bool IsRuleset(string id) =>
        id.Equals(RulesetLarian, StringComparison.OrdinalIgnoreCase)
        || id.Equals(RulesetHonour, StringComparison.OrdinalIgnoreCase);

    private static void ReadMeta(Node node, CampaignState state, NodeSerializationSettings settings)
    {
        if (node.Attributes.TryGetValue("GameSessionID", out var session))
            state.GameSessionId = session.AsString(settings);
        if (node.Attributes.TryGetValue("SaveGameType", out var saveType))
            state.SaveGameType = saveType.AsString(settings);
        if (node.Attributes.TryGetValue("DisabledSingleSave", out var disabled))
            state.DisabledSingleSave = disabled.AsString(settings);

        if (node.Name == "Rulesets" && node.Attributes.TryGetValue("Object", out var ruleset))
            state.RulesetIds.Add(ruleset.AsString(settings));
        if (node.Name == "CustomRulesetValues" && node.ChildCount > 0)
            state.HasCustomValues = true;

        foreach (var children in node.Children.Values)
        {
            foreach (var child in children)
                ReadMeta(child, state, settings);
        }
    }

    private static byte[] RewriteMeta(byte[] metaBytes, string difficultyId, string rulesetId)
    {
        var resource = ReadLsf(metaBytes);
        var settings = new NodeSerializationSettings();
        int written = 0;
        foreach (var region in resource.Regions.Values)
            written += WriteRulesets(region, difficultyId, rulesetId, settings, 0).Written;
        if (written != 2)
            throw new SaveFormatException("The save's ruleset list was not the pair this editor can change.");

        using var output = new MemoryStream();
        var writer = new LSFWriter(output);
        writer.Version = (LSFVersion)BinaryUtil.U32(metaBytes, 4);
        writer.Compression = LSLib.LS.CompressionMethod.Zstd;
        writer.Write(resource);
        return output.ToArray();
    }

    private static (int Written, int Seen) WriteRulesets(Node node, string difficultyId, string rulesetId, NodeSerializationSettings settings, int seen)
    {
        int written = 0;
        if (node.Name == "Rulesets" && node.Attributes.TryGetValue("Object", out var attribute))
        {
            string next = seen == 0 ? difficultyId : seen == 1 ? rulesetId : "";
            if (next.Length == 0)
                throw new SaveFormatException("This save has more ruleset entries than the inspected Patch 8 saves.");
            attribute.FromString(next, settings);
            written++;
            seen++;
        }
        foreach (var children in node.Children.Values)
        {
            foreach (var child in children)
            {
                var result = WriteRulesets(child, difficultyId, rulesetId, settings, seen);
                written += result.Written;
                seen = result.Seen;
            }
        }
        return (written, seen);
    }

    private static void RewriteSaveInfo(LspkPackage package, string difficulty, string ruleset)
    {
        var file = package.Find("SaveInfo.json");
        if (file == null)
            throw new SaveFormatException("The save summary has no difficulty label to update.");
        var node = JsonNode.Parse(file.Uncompressed) as JsonObject
            ?? throw new SaveFormatException("The save summary could not be updated.");
        node["Difficulty"] = new JsonArray(difficulty, ruleset);
        package.Replace("SaveInfo.json", Encoding.UTF8.GetBytes(node.ToJsonString(new JsonSerializerOptions { WriteIndented = true })));
    }

    private static Resource ReadLsf(byte[] bytes)
    {
        using var input = new MemoryStream(bytes);
        using var reader = new LSFReader(input);
        return reader.Read();
    }
}

public sealed class CampaignState
{
    public string DifficultyLabel { get; set; } = "";
    public string RulesetLabel { get; set; } = "";
    public List<string> RulesetIds { get; } = new();
    public bool HasCustomValues { get; set; }
    public bool CanEditRuleset { get; set; }
    public string GameSessionId { get; set; } = "";
    public string SaveGameType { get; set; } = "";
    public string DisabledSingleSave { get; set; } = "";
    public bool HonourRuleset => RulesetIds.Count > 1 && RulesetIds[1].Equals(CampaignRules.RulesetHonour, StringComparison.OrdinalIgnoreCase);
}
