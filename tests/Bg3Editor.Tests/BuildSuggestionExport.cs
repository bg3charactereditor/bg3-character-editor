using System.Text.Json;
using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

/// <summary>Tool, not part of the suite: writes the suggestions for every build (fresh level-1 character, to level 12) for tools/merge-suggestions.py.</summary>
[Trait("Category", "Tool")]
public sealed class BuildSuggestionExport
{
    [Fact]
    public void Export()
    {
        var path = Environment.GetEnvironmentVariable("BG3_SUGGESTIONS_OUT");
        if (string.IsNullOrWhiteSpace(path)) return;
        var all = new Dictionary<string, object>();
        foreach (var b in BuildPresetCatalog.All)
        {
            var (m, st) = BuildPresetTests.FreshLevel1(b);
            var plan = BuildPlanner.Plan(b, m, st, null, new BuildPlanOptions { LevelTo12 = true, IgnoreStoredSuggestions = true });
            all[b.Id] = plan.Suggestions.Where(s => s.Kind != "Feat" && s.Kind != "Subclass").Select(s => new { level = s.Level, kind = s.Kind, what = s.What, id = s.Chosen, name = s.ChosenName, reason = s.Reason }).ToList();
        }
        File.WriteAllText(path, JsonSerializer.Serialize(all, new JsonSerializerOptions { WriteIndented = true }));
    }
}
