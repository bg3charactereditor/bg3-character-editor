using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Bg3Editor.Core;

namespace Bg3Editor.App;

/// <summary>Level-up choices (1.3.0-dev, experimental): take levels in the editor instead of the game's level-up screen.</summary>
public partial class MainWindow
{
    private readonly Dictionary<string, List<LevelUpPick>> _pendingLevelUps = new(StringComparer.OrdinalIgnoreCase);
    private ComboBox? _levelUpClassBox;
    private ComboBox? _levelUpChoiceBox;
    private StackPanel? _levelUpPickPanel;
    private ComboBox? _levelUpOptionBox;
    private LevelUpChoiceRules.ChoiceLevel? _levelUpOptionLevel;
    private HashSet<string> _levelUpKnown = new(StringComparer.Ordinal);
    private Dictionary<string, HashSet<string>> _levelUpKnownByClass = new(StringComparer.OrdinalIgnoreCase);
    private string _levelUpStepClass = "";
    private HashSet<string> _levelUpHeld = new(StringComparer.Ordinal);
    private int? _levelUpOffered;

    /// <summary>
    /// The level the game will offer after this session's edits: the Level box as typed (pending, not yet saved),
    /// then a kept edit, then the save's own level.
    /// </summary>
    private int OfferedLevel(PartyMember member)
    {
        if (int.TryParse(LevelBox.Text, out int typed) && typed >= 1 && typed <= 12) return typed;
        return _pending.GetValueOrDefault(member.EntityId)?.Level ?? Math.Max(member.Level, member.EntitledLevel);
    }

    /// <summary>Redraws the level-up section when the pending Level (or Experience) changes what can be taken.</summary>
    private void RefreshLevelUpsForPendingLevel(bool force = false)
    {
        if (_selected == null || _loaded == null) return;
        if (!force && _levelUpOffered == OfferedLevel(_selected)) return;
        ShowLevelUps(_selected);
    }

    private void ShowLevelUps(PartyMember member)
    {
        LevelHistoryPanel.Children.Clear();
        LevelUpPanel.Children.Clear();
        _levelUpClassBox = null;
        _levelUpChoiceBox = null;
        _levelUpPickPanel = null;
        _levelUpOptionBox = null;
        _levelUpOptionLevel = null;
        LevelUpAddButton.IsEnabled = false;
        var blob = _loaded?.CharacterData;
        if (blob == null)
        {
            LevelUpHint.Text = "The character data was not read, so level-up choices are not available.";
            LevelUpUndoButton.IsEnabled = false;
            return;
        }

        var state = LevelUpWriter.ReadState(blob, member.EntityIndex);
        _levelUpState = state;
        foreach (var entry in state.History)
            LevelHistoryPanel.Children.Add(Line(LevelUpRecords.Describe(entry, _featCatalog), false));

        var picks = _pendingLevelUps.GetValueOrDefault(member.EntityId) ?? new List<LevelUpPick>();
        for (int i = 0; i < picks.Count; i++)
            LevelUpPanel.Children.Add(Line("New level " + (state.Level + i + 1) + ": " + DescribePick(picks[i]) + "  (not written yet)", true));
        LevelUpUndoButton.IsEnabled = picks.Count > 0;
        _levelUpKnown = new HashSet<string>(state.History.SelectMany(h => h.Choices).SelectMany(c => c.Values).Concat(picks.SelectMany(p => p.Choices)), StringComparer.Ordinal);
        _levelUpHeld = LevelUpWriter.HeldPassives(state, picks);
        _levelUpKnown.UnionWith(_levelUpHeld);
        _levelUpKnownByClass = state.History.Select(h => (h.ClassId, Values: h.Choices.SelectMany(c => c.Values)))
            .Concat(picks.Select(p => (p.ClassId, Values: p.Choices.AsEnumerable())))
            .GroupBy(x => x.ClassId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(x => x.Key, x => new HashSet<string>(x.SelectMany(y => y.Values), StringComparer.Ordinal), StringComparer.OrdinalIgnoreCase);

        LevelUpHint.Text = "Experimental. Takes a level the way the game's level-up screen does. Levels checked against game-made saves can be taken here, with their subclass, feat "
            + "(including Ability Improvement), spell, cantrip, fighting style, passive, skill, Expertise and weapon picks; other levels are left to the game. "
            + "Hit points, the spellbook, passives and class resources are rebuilt by the game when the save loads, and spells are prepared in the game.";
        if (state.Problem.Length > 0)
        {
            LevelUpPanel.Children.Add(Line(state.Problem, true));
            return;
        }

        int offered = OfferedLevel(member);
        _levelUpOffered = offered;
        int nextLevel = state.Level + picks.Count + 1;
        if (nextLevel > 12)
        {
            LevelUpPanel.Children.Add(Line("Level 12 is the highest level.", true));
            return;
        }
        if (nextLevel > offered)
        {
            LevelUpPanel.Children.Add(Line($"Level {nextLevel} is not offered yet. To take it here, set Level at the top of this tab to {nextLevel} or higher; this section updates as soon as you do. "
                + "Experience alone does not offer a level. The editor only takes levels the game would offer.", true));
            return;
        }

        var classIds = state.Classes.Select(c => c.ClassId).ToList();
        foreach (var extra in picks.Select(p => p.ClassId).Concat(LevelUpChoiceRules.Levels.Where(l => l.Multiclass).Select(l => l.ClassId)))
            if (!classIds.Contains(extra, StringComparer.OrdinalIgnoreCase)) classIds.Add(extra);
        var steps = classIds.Select(id => LevelUpWriter.NextStep(state, picks, id, _featCatalog)).ToList();
        if (classIds.Count > 1)
        {
            _levelUpClassBox = new ComboBox
            {
                MinWidth = 240,
                ItemsSource = steps.Select(s => s.ClassName + " " + s.ClassLevel + (s.NewClass ? " (new class)" : "")).ToList(),
                SelectedIndex = 0
            };
            _levelUpClassBox.SelectionChanged += (_, _) => ShowNextStep(steps[Math.Max(0, _levelUpClassBox.SelectedIndex)]);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            row.Children.Add(new TextBlock { Text = "Class for level " + nextLevel + ":", VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(_levelUpClassBox);
            LevelUpPanel.Children.Add(row);
        }
        LevelUpPanel.Children.Add(new StackPanel { Name = "LevelUpStepPanel", Spacing = 4 });
        ShowNextStep(steps[0]);
    }

    private void ShowNextStep(LevelUpStep step)
    {
        _levelUpStepClass = step.ClassId;
        var panel = LevelUpPanel.Children.OfType<StackPanel>().LastOrDefault(p => p.Name == "LevelUpStepPanel");
        if (panel == null) return;
        panel.Children.Clear();
        _levelUpChoiceBox = null;
        _levelUpOptionBox = null;
        _levelUpOptionLevel = null;
        _levelUpGroups.Clear();
        _levelUpPickPanel = new StackPanel { Spacing = 4 };
        panel.Children.Add(Line("Level " + step.CharacterLevel + ": " + step.Reason, !step.Writable));
        if (!step.Writable)
        {
            LevelUpAddButton.IsEnabled = false;
            panel.Children.Add(Line("Leave this level to the game: keep Level above at the level you want, and the game offers this level-up when the save loads.", false));
            return;
        }
        if (step.NeedsSubclass)
        {
            _levelUpChoiceBox = new ComboBox { MinWidth = 260, ItemsSource = step.SubclassChoices.Select(s => s.DisplayName).ToList(), Tag = step };
            _levelUpChoiceBox.SelectionChanged += (_, _) =>
            {
                int index = _levelUpChoiceBox.SelectedIndex;
                ShowPicks(index < 0 ? new List<LevelUpChoiceRules.ChoiceGroup>() : step.GroupsFor(step.SubclassChoices[index].Id, null));
            };
            panel.Children.Add(_levelUpChoiceBox);
        }
        else if (step.NeedsFeat)
        {
            _levelUpChoiceBox = new ComboBox { MinWidth = 260, ItemsSource = step.FeatChoices.Select(f => f.Name).ToList(), Tag = step };
            _levelUpChoiceBox.SelectionChanged += (_, _) =>
            {
                int index = _levelUpChoiceBox.SelectedIndex;
                ShowPicks(step.GroupsFor(null, index < 0 ? null : step.FeatChoices[index].Id));
            };
            panel.Children.Add(_levelUpChoiceBox);
            if (_featCatalog == null)
                panel.Children.Add(Line("The game folder was not found, so only feats already checked against game-made saves are listed.", false));
        }
        panel.Children.Add(_levelUpPickPanel);
        ShowPicks(step.GroupsFor(null, null));
        LevelUpAddButton.Tag = step;
        LevelUpAddButton.IsEnabled = true;
    }

    private readonly List<(LevelUpChoiceRules.ChoiceGroup Group, List<string> Options, List<Control> Controls)> _levelUpGroups = new();
    private LevelUpWriter.State? _levelUpState;

    /// <summary>Shows the pick controls for every group the level asks for: a list for one pick, check boxes for several, two lists for Ability Improvement.</summary>
    private void ShowPicks(List<LevelUpChoiceRules.ChoiceGroup> groups)
    {
        if (_levelUpPickPanel == null) return;
        _levelUpPickPanel.Children.Clear();
        _levelUpGroups.Clear();
        _levelUpOptionBox = null;
        foreach (var g in groups)
        {
            if (g.PassiveSwap)
            {
                // Optional swap (Wildheart's Animal Heart, Swarmkeeper's swarm): keep the current one, or pick another.
                var current = g.Options.Where(_levelUpHeld.Contains).ToList();
                var swapControls = new List<Control>();
                var swapOptions = new List<string>();
                if (current.Count == 1)
                {
                    swapOptions.Add("");
                    swapOptions.AddRange(g.Options.Where(id => !_levelUpHeld.Contains(id)).Select(id => current[0] + ">" + id));
                    _levelUpPickPanel.Children.Add(Line("Optionally swap " + LevelUpChoiceRules.OptionName(current[0]) + " (" + (g.Label ?? "").Replace("swap ", "") + "):", false));
                    var box = new ComboBox { MinWidth = 260, SelectedIndex = 0,
                        ItemsSource = swapOptions.Select(s => s.Length == 0 ? "Keep " + LevelUpChoiceRules.OptionName(current[0]) : "Change to " + LevelUpChoiceRules.OptionName(s[(s.IndexOf('>') + 1)..])).ToList() };
                    swapControls.Add(box);
                    _levelUpPickPanel.Children.Add(box);
                }
                else _levelUpPickPanel.Children.Add(Line("This level offers a swap of your " + (g.Label ?? "").Replace("swap ", "") + "; the editor keeps your current one.", false));
                _levelUpGroups.Add((g, swapOptions, swapControls));
                continue;
            }
            if (g.Count == 0)
            {
                if (g.Replace) _levelUpPickPanel.Children.Add(Line("Swapping a known " + (g.ListId.Equals(LevelUpChoiceRules.ArcaneShotList, StringComparison.OrdinalIgnoreCase) ? "Arcane Shot" : "spell") + " on this level is left to the game; the editor keeps your current ones.", false));
                _levelUpGroups.Add((g, new List<string>(), new List<Control>()));
                continue;
            }
            List<string> options = g.Kind switch
            {
                "Ability" => g.Options.ToList(),
                // Same rule as the writer (LevelUpWriter.ExpertiseRefusal): a proficient skill without Expertise.
                "Expertise" => _levelUpState == null ? new List<string>() : g.Options.Where(id => LevelUpWriter.ExpertiseRefusal(_levelUpState, g, id, _levelUpKnown, _levelUpKnown, "") == null).ToList(),
                "Skill" => g.Options.Where(id => _levelUpState?.Proficient?.Contains(id) != true && !_levelUpKnown.Contains(id)).ToList(),
                // Class spells are only "known" within that class (same rule as LevelUpWriter.Validate).
                "Spell" when g.OwnerType == 5 => g.Options.ToList(), // a feat's spells are its own (the game allows ones known from a class)
                "Spell" => g.Options.Where(id => !(_levelUpKnownByClass.GetValueOrDefault(_levelUpStepClass)?.Contains(id) ?? false)).ToList(),
                _ => g.Options.Where(id => !_levelUpKnown.Contains(id)).ToList()
            };
            var controls = new List<Control>();
            if (g.Kind == "Ability")
            {
                _levelUpPickPanel.Children.Add(Line(g.Count == 2 && g.AllowRepeat ? "Choose two ability increases (the same ability twice gives +2; 20 is the highest):" : "Choose " + g.What + " (+1; 20 is the highest):", false));
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                for (int n = 0; n < g.Count; n++)
                {
                    var box = new ComboBox { MinWidth = 160, ItemsSource = options };
                    controls.Add(box);
                    row.Children.Add(box);
                }
                _levelUpPickPanel.Children.Add(row);
            }
            else if (g.Count == 1)
            {
                _levelUpPickPanel.Children.Add(Line("Choose " + g.What + ":", false));
                var box = new ComboBox { MinWidth = 260, ItemsSource = options.Select(LevelUpChoiceRules.OptionName).ToList() };
                controls.Add(box);
                _levelUpOptionBox ??= box; // the first single pick (a fighting style, for example)
                _levelUpPickPanel.Children.Add(box);
            }
            else
            {
                _levelUpPickPanel.Children.Add(Line("Choose " + g.What + ":", false));
                var wrap = new WrapPanel();
                foreach (var id in options)
                {
                    var check = new CheckBox { Content = LevelUpChoiceRules.OptionName(id), Tag = id, Margin = new Avalonia.Thickness(0, 0, 12, 2), MinWidth = 200 };
                    controls.Add(check);
                    wrap.Children.Add(check);
                }
                _levelUpPickPanel.Children.Add(wrap);
            }
            _levelUpGroups.Add((g, options, controls));
        }
    }

    /// <summary>Reads the picks: Choices in group order, and the two Ability Improvement picks. Returns an error text when something is missing.</summary>
    private (List<string> Choices, List<string> Abilities, List<(string Old, string New)> Swaps, string Error) ReadPicks()
    {
        var choices = new List<string>();
        var abilities = new List<string>();
        var swaps = new List<(string Old, string New)>();
        foreach (var (g, options, controls) in _levelUpGroups)
        {
            if (g.PassiveSwap)
            {
                if (controls.OfType<ComboBox>().FirstOrDefault() is { SelectedIndex: > 0 } sb)
                {
                    var s = options[sb.SelectedIndex];
                    swaps.Add((s[..s.IndexOf('>')], s[(s.IndexOf('>') + 1)..]));
                }
                continue;
            }
            if (g.Count == 0) continue;
            var got = new List<string>();
            if (g.Kind == "Ability" || g.Count == 1)
            {
                foreach (var box in controls.OfType<ComboBox>())
                    if (box.SelectedIndex >= 0) got.Add(options[box.SelectedIndex]);
            }
            else got = controls.OfType<CheckBox>().Where(c => c.IsChecked == true).Select(c => (string)c.Tag!).ToList();
            int want = g.Count;
            if (got.Count != want) return (choices, abilities, swaps, $"Choose {g.What} for this level first (now {got.Count}).");
            if (g.Kind == "Ability") abilities.AddRange(got); else choices.AddRange(got);
        }
        return (choices, abilities, swaps, "");
    }

    private void OnLevelUpAdd(object? sender, RoutedEventArgs e)
    {
        if (_selected == null || LevelUpAddButton.Tag is not LevelUpStep step || !step.Writable) return;
        string? sub = null, feat = null;
        if (step.NeedsSubclass || step.NeedsFeat)
        {
            int index = _levelUpChoiceBox?.SelectedIndex ?? -1;
            if (index < 0)
            {
                StatusText.Text = step.NeedsSubclass ? "Choose a subclass for this level first." : "Choose a feat for this level first.";
                return;
            }
            if (step.NeedsSubclass) sub = step.SubclassChoices[index].Id;
            else feat = step.FeatChoices[index].Id;
        }
        var (chosen, abilities, swaps, error) = ReadPicks();
        if (error.Length > 0) { StatusText.Text = error; return; }
        if (!_pendingLevelUps.TryGetValue(_selected.EntityId, out var list))
            _pendingLevelUps[_selected.EntityId] = list = new List<LevelUpPick>();
        list.Add(new LevelUpPick { ClassId = step.ClassId, SubclassId = sub, FeatId = feat, Choices = chosen, Abilities = abilities, Swaps = swaps });
        TryKeepChanges();
        ShowLevelUps(_selected);
    }

    private void OnLevelUpUndo(object? sender, RoutedEventArgs e)
    {
        if (_selected == null || !_pendingLevelUps.TryGetValue(_selected.EntityId, out var list) || list.Count == 0) return;
        list.RemoveAt(list.Count - 1);
        if (list.Count == 0) _pendingLevelUps.Remove(_selected.EntityId);
        TryKeepChanges();
        ShowLevelUps(_selected);
    }

    private string DescribePick(LevelUpPick pick)
    {
        string text = LevelUpRules.ClassName(pick.ClassId, _featCatalog);
        if (_selected != null && _loaded?.CharacterData != null
            && !LevelUpRecords.ReadClasses(_loaded.CharacterData, _selected.EntityIndex).Any(c => c.ClassId.Equals(pick.ClassId, StringComparison.OrdinalIgnoreCase)))
            text += " (new class)";
        if (!string.IsNullOrWhiteSpace(pick.SubclassId)) text += ", subclass " + LevelUpRules.SubclassName(pick.SubclassId);
        if (!string.IsNullOrWhiteSpace(pick.FeatId)) text += ", feat " + FeatNames.Display(pick.FeatId, _featCatalog);
        if (pick.Abilities.Count > 0) text += " (" + string.Join(", ", pick.Abilities.GroupBy(a => a).Select(g => g.Key + " +" + g.Count())) + ")";
        var styles = pick.Choices.Where(c => c.StartsWith("FightingStyle_", StringComparison.Ordinal)).ToList();
        var others = pick.Choices.Where(c => !c.StartsWith("FightingStyle_", StringComparison.Ordinal)).ToList();
        if (styles.Count > 0)
            text += ", fighting style " + string.Join(", ", styles.Select(c => StripFightingStyle(LevelUpChoiceRules.OptionName(c))));
        if (others.Count > 0)
            text += ", picks " + string.Join(", ", others.Select(LevelUpChoiceRules.OptionName));
        foreach (var (o, n) in pick.Swaps)
            text += ", swaps " + LevelUpChoiceRules.OptionName(o) + " for " + LevelUpChoiceRules.OptionName(n);
        return text;
    }

    // "Fighting Style: Dueling" from the game's names would read "fighting style Fighting Style Dueling".
    private static string StripFightingStyle(string name)
    {
        foreach (var prefix in new[] { "Fighting Style: ", "Fighting Style - ", "Fighting Style " })
            if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return name.Substring(prefix.Length);
        return name;
    }

    /// <summary>Plain-English list shown before saving when level-ups are queued.</summary>
    private List<string> LevelUpWarnings()
    {
        var lines = new List<string>();
        if (_loaded == null) return lines;
        foreach (var edit in _pending.Values.Where(e => e.LevelUps.Count > 0))
        {
            var member = _loaded.Characters.First(c => c.EntityId == edit.EntityId);
            for (int i = 0; i < edit.LevelUps.Count; i++)
                lines.Add($"{member.DisplayName} becomes level {member.Level + i + 1}: {DescribePick(edit.LevelUps[i])}.");
        }
        if (lines.Count > 0)
        {
            lines.Add("These level-ups are written the way the game stores a finished level-up. The game rebuilds hit points, the spellbook, passives and class resources from them when the save loads. Prepare spells in the game afterwards.");
            lines.Add("This is experimental: load the new save and check the character sheet before playing on with it. Your original save is not changed, and a backup is made first.");
        }
        return lines;
    }

    private static TextBlock Line(string text, bool emphasis)
    {
        var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontWeight = emphasis ? FontWeight.SemiBold : FontWeight.Normal };
        block[!TextBlock.ForegroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("PrimaryTextBrush");
        return block;
    }
}
