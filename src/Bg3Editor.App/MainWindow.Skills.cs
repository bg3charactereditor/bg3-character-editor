using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Bg3Editor.Core;

namespace Bg3Editor.App;

/// <summary>
/// The Skills tab: shows the 18 skills the way the in-game sheet does and lets the player change a
/// recorded skill pick (proficiency or Expertise) to another skill from the same in-game list.
/// All rules live in SkillProficiencyService; this file only shows them.
/// </summary>
public partial class MainWindow
{
    // entity id -> (pick key -> new skill id)
    private readonly Dictionary<string, Dictionary<string, int>> _pendingSkills = new(StringComparer.OrdinalIgnoreCase);

    private static List<SkillChange> SkillChangeList(Dictionary<string, int>? map) =>
        map == null ? new List<SkillChange>() : map.Select(p => new SkillChange(p.Key, p.Value)).ToList();

    private List<SkillChange> ReadSkillChanges(PartyMember member) =>
        SkillChangeList(_pendingSkills.GetValueOrDefault(member.EntityId));

    private bool SkillsHavePending() => _pendingSkills.Values.Any(map => map.Count > 0);

    private void ShowSkills(PartyMember member)
    {
        SkillTablePanel.Children.Clear();
        SkillPickPanel.Children.Clear();
        SkillCheckPanel.Children.Clear();
        var savedSheet = member.Skills;
        if (savedSheet == null)
        {
            SkillHint.Text = "Skills could not be read for this character.";
            return;
        }
        var changes = ReadSkillChanges(member);
        // v1.3 merge: background-locked and passive-locked skills follow a queued background change or racial trait.
        var sheet = SaveService.QueuedSkillSheet(member, QueuedEditForSkills(member)) ?? savedSheet;
        var shown = changes.Count > 0 ? SkillProficiencyService.Preview(sheet, changes) : sheet;

        string bg = sheet.BackgroundName.Length > 0 ? sheet.BackgroundName : "unknown background";
        if (!sheet.BackgroundId.Equals(savedSheet.BackgroundId, StringComparison.OrdinalIgnoreCase))
            bg = (savedSheet.BackgroundName.Length > 0 ? savedSheet.BackgroundName : "unknown") + " → " + bg
                + " (queued on the Character tab; the locked background skills below are the new background's, which the game adds when the new save loads)";
        string race = sheet.RaceName.Length > 0 ? sheet.RaceName : "unknown race";
        SkillHint.Text = "Background: " + bg + ". Race: " + race + ". " +
            (sheet.CanEdit ? "The game rebuilds skills from the picks below each time the save loads." : sheet.Note);

        var header = SkillRow("Skill", "Ability", "Status", "Comes from", true);
        SkillTablePanel.Children.Add(header);
        foreach (var row in shown.Rows)
        {
            string status = row.Expertise ? "Expertise" : row.Proficient ? "Proficient" : "-";
            string sources = row.Sources.Count == 0 ? "" : string.Join("; ", row.Sources);
            if (row.HasFixedSource) sources = "🔒 " + sources;
            var before = savedSheet.Row(row.Skill);
            bool changed = before != null && (before.Proficient != row.Proficient || before.Expertise != row.Expertise);
            var grid = SkillRow(row.Name, row.Ability, status + (changed ? "  (changed)" : ""), sources, false);
            if (changed)
                foreach (var tb in grid.Children.OfType<TextBlock>()) tb.FontWeight = FontWeight.SemiBold;
            ToolTip.SetTip(grid, row.HasFixedSource
                ? "Locked: this comes from the character's class, race or background and is added again by the game every time the save loads."
                : row.Status);
            SkillTablePanel.Children.Add(grid);
        }

        if (!sheet.CanEdit || sheet.Choices.Count == 0)
        {
            SkillPickPanel.Children.Add(new TextBlock
            {
                Text = sheet.Choices.Count == 0 && sheet.CanEdit ? "No skill picks are recorded for this character." : sheet.Note,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brushes.DimGray
            });
            return;
        }

        foreach (var choice in sheet.Choices.OrderBy(c => c.CharacterLevel).ThenBy(c => c.Kind).ThenBy(c => c.Key, StringComparer.Ordinal))
        {
            int current = changes.FirstOrDefault(c => c.Key == choice.Key)?.NewSkill ?? choice.Skill;
            var options = SkillProficiencyService.Options(sheet, choice.Key, changes.Where(c => c.Key != choice.Key).ToList());
            var items = new List<SkillOption> { new(choice.Skill, SkillNames.Name(choice.Skill) + " (as saved)") };
            foreach (int skill in options.Where(s => s != choice.Skill).OrderBy(SkillNames.Name))
                items.Add(new SkillOption(skill, SkillNames.Name(skill)));
            if (current != choice.Skill && items.All(i => i.Skill != current))
                items.Add(new SkillOption(current, SkillNames.Name(current) + " (not allowed now)"));
            var combo = new ComboBox
            {
                ItemsSource = items,
                SelectedItem = items.First(i => i.Skill == current),
                MinWidth = 220,
                Tag = choice.Key,
                IsEnabled = items.Count > 1
            };
            ToolTip.SetTip(combo, items.Count > 1
                ? "Choose another skill from the same list the game offered for this pick."
                : "No other skill on this list can be chosen without wasting the pick.");
            string entity = member.EntityId;
            string key = choice.Key;
            int saved = choice.Skill;
            combo.SelectionChanged += (_, _) =>
            {
                if (combo.SelectedItem is not SkillOption picked) return;
                if (!_pendingSkills.TryGetValue(entity, out var map)) _pendingSkills[entity] = map = new Dictionary<string, int>(StringComparer.Ordinal);
                if (picked.Skill == saved) map.Remove(key); else map[key] = picked.Skill;
                if (map.Count == 0) _pendingSkills.Remove(entity);
                if (_selected != null && _selected.EntityId == entity)
                {
                    TryKeepChanges();
                    Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (_selected?.EntityId == entity) ShowSkills(_selected); });
                }
            };
            var line = new Grid { ColumnDefinitions = new ColumnDefinitions("260,*"), Margin = new Avalonia.Thickness(0, 2) };
            line.Children.Add(new TextBlock { Text = SkillProficiencyService.ChoiceLabel(choice), VerticalAlignment = VerticalAlignment.Center });
            Grid.SetColumn(combo, 1);
            line.Children.Add(combo);
            SkillPickPanel.Children.Add(line);
        }

        foreach (var note in SkillProficiencyService.QueuedChangeNotes(member.DisplayName, savedSheet, sheet, changes))
            SkillCheckPanel.Children.Add(new TextBlock { Text = "⚠ " + note, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DarkOrange });
        if (changes.Count > 0)
        {
            var check = SkillProficiencyService.Check(sheet, changes);
            foreach (var error in check.Errors)
                SkillCheckPanel.Children.Add(new TextBlock { Text = "✖ " + error, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.IndianRed });
            foreach (var line in check.Summary)
                SkillCheckPanel.Children.Add(new TextBlock { Text = "✔ " + line, TextWrapping = TextWrapping.Wrap });
            foreach (var warning in check.Warnings)
                SkillCheckPanel.Children.Add(new TextBlock { Text = "⚠ " + warning, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DarkOrange });
            var undo = new Button { Content = "Undo skill changes", Margin = new Avalonia.Thickness(0, 6, 0, 0) };
            undo.Click += (_, _) =>
            {
                _pendingSkills.Remove(member.EntityId);
                TryKeepChanges();
                ShowSkills(member);
            };
            SkillCheckPanel.Children.Add(undo);
        }
    }

    private static Grid SkillRow(string skill, string ability, string status, string sources, bool bold)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("150,100,150,*"), Margin = new Avalonia.Thickness(0, 1) };
        string[] cells = { skill, ability, status, sources };
        for (int i = 0; i < cells.Length; i++)
        {
            var tb = new TextBlock { Text = cells[i], TextWrapping = TextWrapping.Wrap, FontWeight = bold ? FontWeight.Bold : FontWeight.Normal };
            Grid.SetColumn(tb, i);
            grid.Children.Add(tb);
        }
        return grid;
    }

    /// <summary>Plain-English lines for the save confirmation, one block per character with skill changes.</summary>
    private List<string> SkillConfirmLines(out List<string> errors)
    {
        var lines = new List<string>();
        errors = new List<string>();
        if (_loaded == null) return lines;
        foreach (var edit in _pending.Values.Where(e => e.SkillChanges.Count > 0))
        {
            var member = _loaded.Characters.FirstOrDefault(c => c.EntityId.Equals(edit.EntityId, StringComparison.OrdinalIgnoreCase));
            if (member?.Skills == null) continue;
            var check = SkillProficiencyService.Check(SaveService.QueuedSkillSheet(member, edit)!, edit.SkillChanges);
            foreach (var e in check.Errors) errors.Add(member.DisplayName + ": " + e);
            foreach (var s in check.Summary) lines.Add(member.DisplayName + ": " + s);
            foreach (var w in check.Warnings)
                if (!lines.Contains(w)) lines.Add(w);
        }
        return lines;
    }

    /// <summary>v1.3 merge: the queued background and passive changes for a character, for the Skills tab.</summary>
    private CharacterEdit QueuedEditForSkills(PartyMember member)
    {
        var saved = _pending.GetValueOrDefault(member.EntityId);
        bool current = _selected != null && _selected.EntityId.Equals(member.EntityId, StringComparison.OrdinalIgnoreCase);
        return new CharacterEdit
        {
            EntityId = member.EntityId,
            NewBackground = (current ? SelectedBackgroundChange() : null) ?? saved?.NewBackground,
            AddedPassives = _pendingPassiveAdds.TryGetValue(member.EntityId, out var adds) ? adds.ToList() : saved?.AddedPassives ?? new List<string>(),
            RemovedPassives = _pendingPassiveRemoves.TryGetValue(member.EntityId, out var removes) ? removes.ToList() : saved?.RemovedPassives ?? new List<string>()
        };
    }

    private sealed record SkillOption(int Skill, string Label)
    {
        public override string ToString() => Label;
    }
}
