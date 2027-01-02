using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Bg3Editor.Core;

namespace Bg3Editor.App;

/// <summary>Build presets: a per-character Build dropdown (popular builds by starting class) with a preview window.</summary>
public partial class MainWindow
{
    private ComboBox? _buildPresetBox;
    private Button? _buildPresetButton;
    private TextBlock? _buildPresetHint;
    private bool _showingBuildPreset;
    /// <summary>The build chosen in the dropdown, per character (entity id -> build id).</summary>
    private readonly Dictionary<string, string> _buildChoice = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Adds the Build card to the top of the Character tab, under the character's name.</summary>
    internal void InstallBuildPresetsUi()
    {
        if (_buildPresetBox != null || CharacterTitle.Parent is not StackPanel panel) return;
        var items = new List<ComboBoxItem>();
        foreach (var (cls, builds) in BuildPresetCatalog.Groups())
        {
            items.Add(new ComboBoxItem { Content = cls + " builds (start as " + cls + ")", IsEnabled = false, FontWeight = FontWeight.Bold, Name = "BuildPresetGroup" });
            foreach (var b in builds)
                items.Add(new ComboBoxItem { Content = "    " + b.DropdownLabel, Tag = b, Name = "BuildPresetItem" });
        }
        _buildPresetBox = new ComboBox { Name = "BuildPresetBox", ItemsSource = items, MinWidth = 460, MaxDropDownHeight = 480, PlaceholderText = "Choose a build" };
        _buildPresetButton = new Button { Name = "BuildPresetPreviewButton", Content = "Preview and apply...", IsEnabled = false, Padding = new Thickness(10, 2) };
        ToolTip.SetTip(_buildPresetButton, "Shows everything the build would change for this character: ability scores, level-ups, feats, skills, spells, background and gear. Nothing is queued until you confirm.");
        _buildPresetHint = new TextBlock { Name = "BuildPresetHint", TextWrapping = TextWrapping.Wrap, Classes = { "secondary" },
            Text = "The 10 most popular builds for each starting class (98 in all). Choose one to see what it would change for this character." };
        _buildPresetBox.SelectionChanged += (_, _) => OnBuildPresetChosen();
        _buildPresetButton.Click += async (_, _) => await OpenBuildPresetAsync();
        var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        line.Children.Add(_buildPresetBox);
        line.Children.Add(_buildPresetButton);
        var card = new Border { Name = "BuildPresetCard", Classes = { "card" } };
        var stack = new StackPanel { Spacing = 6 };
        stack.Children.Add(new TextBlock { Text = "Build (popular builds)", FontWeight = FontWeight.Bold, FontSize = 14,
            [!TextBlock.ForegroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("PrimaryTextBrush") });
        stack.Children.Add(line);
        stack.Children.Add(_buildPresetHint);
        card.Child = stack;
        panel.Children.Insert(panel.Children.IndexOf(CharacterTitle) + 1, card);
        CharacterList.SelectionChanged += (_, _) => ShowBuildPresetFor(_selected);
        ShowBuildPresetFor(_selected);
    }

    private BuildPreset? SelectedBuildPreset() => (_buildPresetBox?.SelectedItem as ComboBoxItem)?.Tag as BuildPreset;

    private void ShowBuildPresetFor(PartyMember? member)
    {
        if (_buildPresetBox == null) return;
        _showingBuildPreset = true;
        try
        {
            var items = (List<ComboBoxItem>)_buildPresetBox.ItemsSource!;
            string? id = member == null ? null : _buildChoice.GetValueOrDefault(member.EntityId);
            _buildPresetBox.SelectedItem = id == null ? null : items.FirstOrDefault(i => i.Tag is BuildPreset b && b.Id == id);
            _buildPresetBox.IsEnabled = member != null && _loaded != null;
        }
        finally { _showingBuildPreset = false; }
        UpdateBuildPresetHint();
    }

    private void OnBuildPresetChosen()
    {
        if (!_showingBuildPreset && _selected != null)
        {
            if (SelectedBuildPreset() is { } b) _buildChoice[_selected.EntityId] = b.Id;
            else _buildChoice.Remove(_selected.EntityId);
        }
        UpdateBuildPresetHint();
    }

    private void UpdateBuildPresetHint()
    {
        if (_buildPresetHint == null || _buildPresetButton == null) return;
        var b = SelectedBuildPreset();
        _buildPresetButton.IsEnabled = b != null && _selected != null && _loaded != null;
        if (b == null)
        {
            _buildPresetHint.Text = "The 10 most popular builds for each starting class (98 in all), ranked by how often the big build guides and r/BG3Builds recommend them. Choose one to see what it would change for this character.";
            return;
        }
        var parts = new List<string> { "Starts as " + b.StartingClass + ".", b.Description + "." };
        if (b.IsMulticlass) parts.Add("Multiclass: " + b.SplitText + ".");
        if (b.Level1ClassIfRespec.Length > 0) parts.Add("The guide later respecs to make " + b.Level1ClassIfRespec + " level 1.");
        parts.Add("Race in the guide: " + b.Race + " (race is never changed).");
        _buildPresetHint.Text = string.Join(" ", parts);
    }

    internal BuildPresetContext BuildPresetContextFor(PartyMember member)
    {
        LevelUpWriter.State? state = null;
        if (_loaded?.CharacterData != null)
            try { state = LevelUpWriter.ReadState(_loaded.CharacterData, member.EntityIndex); } catch (SaveFormatException) { state = null; }
        bool current = ReferenceEquals(member, _selected);
        return new BuildPresetContext
        {
            Member = member,
            State = state,
            Catalog = _featCatalog,
            Gear = BuildGearContext(member),
            OfferedLevel = OfferedLevel(member),
            QueuedBackgroundId = (current ? SelectedBackgroundChange() : null) ?? _pending.GetValueOrDefault(member.EntityId)?.NewBackground
        };
    }

    internal async Task OpenBuildPresetAsync()
    {
        if (_selected == null || _loaded == null || SelectedBuildPreset() is not { } build)
        {
            StatusText.Text = "Choose a save, a character and a build first.";
            return;
        }
        if (!TryKeepChanges()) return;
        var member = _selected;
        var window = new BuildPresetWindow(build, BuildPresetContextFor(member));
        var result = await window.ShowDialog<BuildPresetResult?>(this);
        if (result == null) return;
        ApplyBuildPresetResult(member, result);
    }

    /// <summary>Queues a confirmed build through the same pending lists the other tabs fill. Nothing is written until Save Edited Copy.</summary>
    internal void ApplyBuildPresetResult(PartyMember member, BuildPresetResult r)
    {
        var edit = _pending.GetValueOrDefault(member.EntityId) ?? new CharacterEdit { EntityId = member.EntityId };
        if (r.BaseAbilities != null) { edit.BaseAbilities = r.BaseAbilities; edit.Abilities = null; }
        if (r.Level is int level) edit.Level = level;
        if (r.NewBackgroundId != null) edit.NewBackground = r.NewBackgroundId;
        if (r.LevelUpsChosen)
        {
            if (r.LevelUps.Count > 0) _pendingLevelUps[member.EntityId] = r.LevelUps.ToList();
            else _pendingLevelUps.Remove(member.EntityId);
            edit.LevelUps = r.LevelUps.ToList();
        }
        if (r.SkillsChosen)
        {
            var map = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var c in r.SkillChanges) map[c.Key] = c.NewSkill;
            _pendingSkills[member.EntityId] = map;
            edit.SkillChanges = r.SkillChanges.ToList();
        }
        if (r.RacialPassives.Count > 0)
        {
            if (!_pendingPassiveAdds.TryGetValue(member.EntityId, out var adds)) _pendingPassiveAdds[member.EntityId] = adds = new List<string>();
            foreach (var id in r.RacialPassives) if (!adds.Contains(id, StringComparer.OrdinalIgnoreCase)) adds.Add(id);
            edit.AddedPassives = adds.ToList();
        }
        _pending[member.EntityId] = edit;
        if (r.Additions.Count > 0)
            ApplyGearSetsResult(member, new GearSetsResult
            {
                Additions = r.Additions, BuildName = r.Build.Name, StageLabel = r.StageLabel, Equip = r.Equip, EquippedCount = r.EquippedCount,
                EquipKeepTemplates = r.EquipKeepTemplates, EquipWarnings = r.EquipWarnings
            });
        if (ReferenceEquals(member, _selected)) ShowMember(member);
        RefreshPendingSummary();
        var done = new List<string>();
        if (r.BaseAbilities != null) done.Add("ability scores");
        if (r.LevelUps.Count > 0) done.Add(r.LevelUps.Count + " level-up(s)");
        if (r.NewBackgroundId != null) done.Add("background");
        if (r.SkillChanges.Count > 0) done.Add("skills");
        if (r.RacialPassives.Count > 0) done.Add(r.RacialPassives.Count + " racial passive(s)");
        if (r.Additions.Count > 0) done.Add(r.Additions.Count + " item(s)");
        StatusText.Text = r.Build.Name + " queued for " + member.DisplayName + ": " + string.Join(", ", done) + "."
            + (r.LeftForGame.Count > 0 ? " Some picks are left for the game's level-up screen (listed in the build window)." : "")
            + " Nothing is written until you choose Save Edited Copy.";
    }
}
