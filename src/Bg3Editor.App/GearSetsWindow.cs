using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Bg3Editor.Core;

namespace Bg3Editor.App;

/// <summary>What the gear window hands back to the main window.</summary>
public sealed class GearSetsResult
{
    public List<ItemAddition> Additions { get; set; } = new();
    public AbilityScores? BaseAbilities { get; set; }
    public int? Level { get; set; }
    public string BuildName { get; set; } = "";
    public string StageLabel { get; set; } = "";
    /// <summary>"Equip it for me" was ticked: additions carry their gear slot.</summary>
    public bool Equip { get; set; }
    public int EquippedCount { get; set; }
    public List<string> EquipKeepTemplates { get; set; } = new();
    public List<string> EquipWarnings { get; set; } = new();
    public List<string> EquipPreview { get; set; } = new();
}

/// <summary>
/// Build gear sets: pick a build and a stage, review one row per slot (checkbox plus dropdown of options),
/// optionally set recommended base ability scores or raise the level, then queue the checked items.
/// </summary>
public sealed class GearSetsWindow : Window
{
    private readonly GearCharacterContext _character;
    private readonly GearSetDocument _doc = GearSetCatalog.Document;
    private readonly ListBox _buildList = new() { Name = "GearBuildList" };
    private readonly TextBox _search = new() { Name = "GearBuildSearch", Watermark = "Filter builds" };
    private readonly RadioButton _early = new() { Name = "GearStageEarly", Content = "Early (Act 1)", GroupName = "GearStage" };
    private readonly RadioButton _mid = new() { Name = "GearStageMid", Content = "Mid (Act 2)", GroupName = "GearStage" };
    private readonly RadioButton _late = new() { Name = "GearStageLate", Content = "Late (Act 3)", GroupName = "GearStage" };
    private readonly CheckBox _actFilter = new() { Name = "GearActFilter", Content = "Only show gear from this act or earlier", IsChecked = false };
    private readonly StackPanel _rowsPanel = new() { Name = "GearRowsPanel", Spacing = 6 };
    private readonly TextBlock _messages = new() { Name = "GearMessages", TextWrapping = TextWrapping.Wrap };
    private readonly CheckBox _scoresBox = new() { Name = "GearScoresOption", Content = "Also set the recommended ability scores", IsChecked = false };
    private readonly CheckBox _levelBox = new() { Name = "GearLevelOption", Content = "Also raise to level 5", IsChecked = false };
    private readonly CheckBox _confirmLower = new() { Name = "GearConfirmLower", Content = "I understand some ability scores will go down", IsChecked = false, IsVisible = false };
    private readonly StackPanel _optionsDetail = new() { Name = "GearOptionsDetail", Spacing = 2 };
    private readonly CheckBox _equipBox = new() { Name = "GearEquipOption", Content = "Equip it for me", IsChecked = false };
    private readonly StackPanel _equipDetail = new() { Name = "GearEquipPreview", Spacing = 2, Margin = new Thickness(18, 0, 0, 0) };
    private EquipPlan? _equipPlan;
    private string _equipAcknowledged = "";
    private readonly TextBlock _guidance = new() { Name = "GearGuidance", TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _suggestion = new() { Name = "GearSuggestion", TextWrapping = TextWrapping.Wrap };
    private readonly Button _addButton = new() { Name = "GearAddButton", Content = "Add checked items to pending items", Padding = new Thickness(12, 6) };
    private readonly TextBlock _status = new() { Name = "GearStatus", TextWrapping = TextWrapping.Wrap };
    private GearBuild? _build;
    private GearPreview? _preview;
    private bool _updating;
    private readonly List<(string Group, GearBuild Build, string Prefix)> _entries = new();

    public GearSetsResult? Result { get; private set; }
    public GearPreview? Preview => _preview;
    public GearBuild? SelectedBuild => _build;

    public GearSetsWindow(GearCharacterContext character)
    {
        _character = character;
        Title = "Build gear sets";
        Width = 1040;
        Height = 660;
        MinWidth = 820;
        MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        this[!BackgroundProperty] = new DynamicResourceExtension("WindowBackgroundBrush");

        BuildEntries();
        var root = new DockPanel { Margin = new Thickness(12) };

        var header = new StackPanel { Spacing = 2, Margin = new Thickness(0, 0, 0, 8) };
        header.Children.Add(Text("Build gear sets for " + character.Name, 16, FontWeight.Bold));
        header.Children.Add(Text("Pick a build and a stage. The checked items are queued as pending items and written only when you save an edited copy. Items go into the inventory only; nothing is equipped automatically unless you tick Equip it for me below. Your original save is never changed.", 12, FontWeight.Normal));
        if (GearSetCatalog.LoadErrors.Count > 0)
            header.Children.Add(Text("The build gear data has problems: " + string.Join("; ", GearSetCatalog.LoadErrors.Take(3)), 12, FontWeight.SemiBold));
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);

        var bottom = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        var close = new Button { Name = "GearCloseButton", Content = "Close", Padding = new Thickness(12, 6), IsCancel = true };
        close.Click += (_, _) => Close(null);
        _addButton.Click += (_, _) => OnAdd();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        buttons.Children.Add(_addButton);
        buttons.Children.Add(close);
        DockPanel.SetDock(buttons, Dock.Right);
        bottom.Children.Add(buttons);
        bottom.Children.Add(_status);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);

        var left = new DockPanel { Width = 290, Margin = new Thickness(0, 0, 10, 0) };
        DockPanel.SetDock(_search, Dock.Top);
        _search.Margin = new Thickness(0, 0, 0, 6);
        left.Children.Add(_search);
        left.Children.Add(_buildList);
        DockPanel.SetDock(left, Dock.Left);
        root.Children.Add(left);

        var right = new DockPanel();
        var top = new StackPanel { Spacing = 4, Margin = new Thickness(0, 0, 22, 6) };
        top.Children.Add(_suggestion);
        var stages = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
        stages.Children.Add(Text("Stage:", 13, FontWeight.SemiBold));
        stages.Children.Add(_early);
        stages.Children.Add(_mid);
        stages.Children.Add(_late);
        top.Children.Add(stages);
        var tools = new DockPanel();
        var back = new Button { Name = "GearBackToTopButton", Content = "Back to top picks", Padding = new Thickness(10, 4), Margin = new Thickness(8, 0, 0, 0) };
        back.Click += (_, _) =>
        {
            if (_preview == null) return;
            GearPreviewBuilder.BackToTopPicks(_preview, _character);
            RenderRows();
            RenderOptions();
        };
        DockPanel.SetDock(back, Dock.Right);
        tools.Children.Add(back);
        tools.Children.Add(_actFilter);
        top.Children.Add(tools);
        top.Children.Add(_messages);
        DockPanel.SetDock(top, Dock.Top);
        right.Children.Add(top);

        var body = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 22, 0) };
        body.Children.Add(_rowsPanel);
        var options = new StackPanel { Spacing = 4 };
        options.Children.Add(Text("Optional changes (off by default)", 13, FontWeight.Bold));
        options.Children.Add(_scoresBox);
        options.Children.Add(_levelBox);
        options.Children.Add(_optionsDetail);
        ToolTip.SetTip(_equipBox, "Puts the checked items on this character when you save. What they replace goes into the same character's bags. Only one set can be worn.");
        options.Children.Add(_equipBox);
        options.Children.Add(_equipDetail);
        _confirmLower.Margin = new Thickness(18, 0, 0, 0);
        options.Children.Add(_confirmLower);
        body.Children.Add(Card(options));
        var guide = new StackPanel { Spacing = 4 };
        guide.Children.Add(Text("Build guidance", 13, FontWeight.Bold));
        guide.Children.Add(_guidance);
        body.Children.Add(Card(guide));
        var scroll = new ScrollViewer { Name = "GearScroll", Content = body, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };
        right.Children.Add(scroll);
        root.Children.Add(right);
        Content = root;

        _search.PropertyChanged += (_, e) => { if (e.Property.Name == nameof(TextBox.Text)) FillBuildList(); };
        _buildList.SelectionChanged += (_, _) =>
        {
            if (_updating) return;
            if (_buildList.SelectedItem is ListBoxItem { Tag: GearBuild b }) SelectBuild(b);
        };
        foreach (var rb in new[] { _early, _mid, _late })
            // Use the radio that was just checked: while the stage changes, the
            // previously checked radio can still read as checked, which rebuilt
            // the old stage.
            rb.IsCheckedChanged += (_, _) => { if (!_updating && rb.IsChecked == true) RebuildPreview(rb == _late ? "late" : rb == _mid ? "mid" : "early"); };
        _actFilter.IsCheckedChanged += (_, _) =>
        {
            if (_preview == null) return;
            _preview.OnlyThisActOrEarlier = _actFilter.IsChecked == true;
            RenderRows();
        };
        _scoresBox.IsCheckedChanged += (_, _) => RenderOptions();
        _levelBox.IsCheckedChanged += (_, _) => RenderOptions();
        _equipBox.IsCheckedChanged += (_, _) => RenderOptions();
        _confirmLower.IsCheckedChanged += (_, _) => RenderOptions();

        _early.IsChecked = true;
        FillBuildList();
        var first = _entries.FirstOrDefault();
        if (first.Build != null) SelectBuildInList(first.Build);
    }

    private void BuildEntries()
    {
        var companion = GearSetCatalog.CompanionFor(_character.Name);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (companion != null)
        {
            var rec = _doc.Builds.FirstOrDefault(b => b.Id.Equals(companion.BuildId, StringComparison.OrdinalIgnoreCase));
            if (rec != null)
            {
                _entries.Add(("Suggested for " + companion.Companion, rec, "Suggested: "));
                used.Add(rec.Id);
            }
            foreach (var alt in companion.Alternatives)
            {
                var b = _doc.Builds.FirstOrDefault(x => x.Id.Equals(alt, StringComparison.OrdinalIgnoreCase));
                if (b != null && used.Add(b.Id)) _entries.Add(("Suggested for " + companion.Companion, b, "Also fits: "));
            }
        }
        foreach (var b in _doc.Builds.Where(b => b.Kind == "single-class")) _entries.Add(("Single-class builds", b, ""));
        foreach (var b in _doc.Builds.Where(b => b.Kind != "single-class" && b.Kind != "multiclass")) _entries.Add(("Single-class builds", b, ""));
        foreach (var b in _doc.Builds.Where(b => b.Kind == "multiclass")) _entries.Add(("Multiclass builds", b, ""));
    }

    private void FillBuildList()
    {
        string filter = (_search.Text ?? "").Trim();
        _updating = true;
        _buildList.Items.Clear();
        string? group = null;
        foreach (var (g, b, prefix) in _entries)
        {
            if (filter.Length > 0 && !b.DisplayName.Contains(filter, StringComparison.OrdinalIgnoreCase)
                && !b.Classes.Any(c => c.Contains(filter, StringComparison.OrdinalIgnoreCase))
                && !b.Id.Contains(filter, StringComparison.OrdinalIgnoreCase)) continue;
            if (g != group)
            {
                group = g;
                _buildList.Items.Add(new ListBoxItem { Content = Text(g, 12, FontWeight.Bold), IsEnabled = false, Focusable = false });
            }
            _buildList.Items.Add(new ListBoxItem { Content = Text(prefix + b.DisplayName, 13, FontWeight.Normal), Tag = b });
        }
        _updating = false;
        if (_build != null) SelectBuildInList(_build, keepIfMissing: true);
    }

    private void SelectBuildInList(GearBuild b, bool keepIfMissing = false)
    {
        foreach (var item in _buildList.Items.OfType<ListBoxItem>())
            if (item.Tag is GearBuild x && x.Id == b.Id)
            {
                _updating = true;
                _buildList.SelectedItem = item;
                _updating = false;
                break;
            }
        if (!keepIfMissing || _build == null) SelectBuild(b);
    }

    private void SelectBuild(GearBuild b)
    {
        _build = b;
        var companion = GearSetCatalog.CompanionFor(_character.Name);
        _suggestion.Text = companion == null ? "" :
            companion.Companion + "'s recommended build: " + (_doc.Builds.FirstOrDefault(x => x.Id == companion.BuildId)?.DisplayName ?? companion.BuildId)
            + (companion.Note.Length > 0 ? ". " + companion.Note : "");
        _suggestion.IsVisible = companion != null;
        RebuildPreview();
    }

    private string Stage => _late.IsChecked == true ? "late" : _mid.IsChecked == true ? "mid" : "early";

    private void RebuildPreview(string? stage = null)
    {
        if (_build == null) return;
        var set = _build.Set(stage ?? Stage);
        if (set == null) return;
        _preview = GearPreviewBuilder.Build(_build, set, _character);
        _preview.OnlyThisActOrEarlier = _actFilter.IsChecked == true;
        _confirmLower.IsChecked = false;
        RenderRows();
        RenderOptions();
    }

    private void RenderRows()
    {
        if (_preview == null) return;
        _rowsPanel.Children.Clear();
        _messages.Text = string.Join(Environment.NewLine, _preview.Messages);
        _messages.IsVisible = _preview.Messages.Count > 0;
        foreach (var row in _preview.Rows)
        {
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("150,30,*,Auto") };
            grid.Children.Add(Text(row.SlotLabel, 13, FontWeight.SemiBold));
            if (row.Empty)
            {
                var empty = Text("Left empty on purpose", 12, FontWeight.Normal);
                Grid.SetColumn(empty, 2);
                grid.Children.Add(empty);
                _rowsPanel.Children.Add(grid);
                continue;
            }
            var check = new CheckBox { IsChecked = row.Checked, IsEnabled = row.Available, Tag = row, VerticalAlignment = VerticalAlignment.Center, Name = "GearCheck_" + row.Slot };
            check.IsCheckedChanged += (_, _) =>
            {
                if (_updating || _preview == null) return;
                row.Checked = check.IsChecked == true;
                GearPreviewBuilder.Refresh(_preview, _character, resetTicks: false);
                RenderRows();
                RenderOptions();
            };
            Grid.SetColumn(check, 1);
            grid.Children.Add(check);

            var right = new StackPanel { Spacing = 1 };
            if (row.Choices.Count > 1)
            {
                var combo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, Tag = row, Name = "GearChoice_" + row.Slot };
                var visible = GearPreviewBuilder.VisibleChoices(_preview, row);
                foreach (var choice in visible)
                    combo.Items.Add(new ComboBoxItem { Content = choice.Label, Tag = choice.Item });
                combo.SelectedItem = combo.Items.OfType<ComboBoxItem>().FirstOrDefault(i => ReferenceEquals(i.Tag, row.Selected));
                combo.SelectionChanged += (_, _) =>
                {
                    if (_updating || _preview == null) return;
                    if (combo.SelectedItem is ComboBoxItem { Tag: GearItem item })
                    {
                        GearPreviewBuilder.Choose(_preview, row, item, _character);
                        RenderRows();
                        RenderOptions();
                    }
                };
                right.Children.Add(combo);
            }
            else
            {
                var only = row.Selected!;
                string label = only.GameName + (only.IsBeyondStage || only.ActFound > _preview.Set.Act ? "  ·  normally Act " + only.ActFound : "");
                right.Children.Add(Text(label, 13, FontWeight.Normal));
            }
            // A later-act option already gets one "Normally found in Act N, later than this stage" note below.
            bool later = row.Selected!.IsBeyondStage || row.Selected.ActFound > _preview.Set.Act;
            string rarityText = row.Selected.Rarity.Length > 0 && row.Selected.Rarity != "Unknown" ? GearPreviewBuilder.RarityDisplay(row.Selected.Rarity) : "";
            string actLine = later ? rarityText : "Normally found in Act " + row.Selected.ActFound + (rarityText.Length > 0 ? "  ·  " + rarityText : "");
            var act = Text(actLine, 11, FontWeight.Normal, secondary: true);
            act.IsVisible = actLine.Length > 0;
            right.Children.Add(act);
            foreach (var note in row.Notes)
                right.Children.Add(Text(note, 12, FontWeight.Normal, secondary: !note.StartsWith("Already", StringComparison.Ordinal) && !note.Contains("not be proficient") && !note.Contains("two-handed")));
            Grid.SetColumn(right, 2);
            Grid.SetColumnSpan(right, 2);
            grid.Children.Add(right);
            _rowsPanel.Children.Add(grid);
        }
    }

    private GearOptionsPlan? _plan;
    public GearOptionsPlan? Plan => _plan;

    private void RenderOptions()
    {
        if (_preview == null || _build == null) return;
        var set = _preview.Set;
        _plan = GearOptionsPlanner.Plan(_build, set, _character, _scoresBox.IsChecked == true, _levelBox.IsChecked == true, _confirmLower.IsChecked == true, _preview);
        _levelBox.Content = _plan.LevelOptionText;
        _levelBox.IsEnabled = _plan.LevelOptionEnabled;
        _optionsDetail.Children.Clear();
        if (_scoresBox.IsChecked == true)
        {
            foreach (var c in _plan.ScoreChanges)
                _optionsDetail.Children.Add(Text(c.Ability + ": base " + c.CurrentBase + " to " + c.NewBase + " (shown " + c.CurrentShown + " to " + c.NewShown + ")" + (c.Lowers ? "  - goes down" : ""), 12, c.Lowers ? FontWeight.SemiBold : FontWeight.Normal));
        }
        foreach (var w in _plan.Warnings) _optionsDetail.Children.Add(Text("Warning: " + w, 12, FontWeight.SemiBold));
        foreach (var n in _plan.Notes) _optionsDetail.Children.Add(Text(n, 12, FontWeight.Normal, secondary: true));
        _confirmLower.IsVisible = _plan.NeedsLoweringConfirmation;
        _guidance.Text = GearOptionsPlanner.Guidance(_build, set);
        int count = GearPreviewBuilder.CheckedAdditions(_preview).Count;
        RenderEquip();
        _status.Text = _equipBox.IsChecked == true && _equipPlan != null
            ? count + " item(s) checked. " + _equipPlan.Equipped.Count() + " will be equipped, " + (count - _equipPlan.Equipped.Count()) + " go into the bags."
            : count + " item(s) checked. Nothing is equipped automatically.";
    }

    /// <summary>Per-slot preview for "Equip it for me": what goes on, what comes off, what stays in the bags and why.</summary>
    private void RenderEquip()
    {
        _equipDetail.Children.Clear();
        _equipPlan = null;
        if (_equipBox.IsChecked != true || _preview == null) return;
        _equipDetail.Children.Add(Text("Only one set can be worn. This set, " + _build?.DisplayName + " · " + _preview.Set.StageLabel
            + ", is the one that will be worn. Adding another set later with this option replaces this choice; the earlier items then go into the bags.", 12, FontWeight.SemiBold));
        _equipDetail.Children.Add(Text("Only where items sit is changed. Scores, hit points, spells and resources are left for the game to work out when the save loads.", 12, FontWeight.Normal, secondary: true));
        if (_character.Equip == null)
        {
            _equipDetail.Children.Add(Text("The editor could not read this character's equipment, so every item will go into the bags.", 12, FontWeight.SemiBold));
            return;
        }
        var additions = GearEquipSetup.CheckedAdditions(_preview, equip: true);
        _equipPlan = GearEquipSetup.Plan(_character.Equip, additions, GearEquipSetup.KeepTemplates(_preview));
        foreach (var line in _equipPlan.PreviewLines())
            _equipDetail.Children.Add(Text(line, 12, FontWeight.Normal));
        foreach (var w in _equipPlan.ProficiencyWarnings)
            _equipDetail.Children.Add(new TextBlock { Name = "GearEquipWarning", Text = "Proficiency warning: " + w, FontSize = 12, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DarkOrange });
    }

    private void OnAdd()
    {
        if (_preview == null || _build == null) return;
        RenderOptions();
        var plan = _plan!;
        if (plan.NeedsLoweringConfirmation && _confirmLower.IsChecked != true)
        {
            _status.Text = "Some ability scores would go down. Tick the confirmation to allow that, or untick the ability scores option.";
            _confirmLower.BringIntoView();
            return;
        }
        bool equip = _equipBox.IsChecked == true && _character.Equip != null;
        var additions = GearEquipSetup.CheckedAdditions(_preview, equip);
        EquipPlan? equipPlan = null;
        if (equip)
        {
            equipPlan = GearEquipSetup.Plan(_character.Equip!, additions, GearEquipSetup.KeepTemplates(_preview));
            string signature = string.Join("|", equipPlan.ProficiencyWarnings);
            if (equipPlan.ProficiencyWarnings.Count > 0 && _equipAcknowledged != signature)
            {
                _equipAcknowledged = signature;
                _status.Text = "Proficiency warning for " + _character.Name + ": " + equipPlan.ProficiencyWarnings.Count + " item(s), shown in orange above. Press Add again to queue the set anyway.";
                _equipDetail.BringIntoView();
                return;
            }
        }
        else if (_equipBox.IsChecked == true)
        {
            foreach (var a in additions) a.EquipNote = "Bags only (equipment could not be read)";
        }
        bool scores = GearOptionsPlanner.ScoresAllowed(plan, _confirmLower.IsChecked == true);
        if (additions.Count == 0 && !scores && plan.NewLevel == null)
        {
            _status.Text = "Nothing is checked, so nothing was queued.";
            return;
        }
        Result = new GearSetsResult
        {
            Additions = additions,
            BaseAbilities = scores ? GearOptionsPlanner.BaseScores(plan) : null,
            Level = plan.NewLevel,
            BuildName = _build.DisplayName,
            StageLabel = _preview.Set.StageLabel,
            Equip = equip,
            EquippedCount = equipPlan?.Equipped.Count() ?? 0,
            EquipKeepTemplates = equip ? GearEquipSetup.KeepTemplates(_preview) : new List<string>(),
            EquipWarnings = equipPlan?.ProficiencyWarnings.ToList() ?? new List<string>(),
            EquipPreview = equipPlan?.PreviewLines().ToList() ?? new List<string>()
        };
        Close(Result);
    }

    private static Border Card(Control content) => new()
    {
        Child = content,
        Padding = new Thickness(8),
        CornerRadius = new CornerRadius(6),
        BorderThickness = new Thickness(1),
        [!Border.BackgroundProperty] = new DynamicResourceExtension("CardBackgroundBrush"),
        [!Border.BorderBrushProperty] = new DynamicResourceExtension("BottomBarBrush")
    };

    private static TextBlock Text(string text, double size, FontWeight weight, bool secondary = false)
    {
        var block = new TextBlock { Text = text, FontSize = size, FontWeight = weight, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        block[!TextBlock.ForegroundProperty] = new DynamicResourceExtension(secondary ? "SecondaryTextBrush" : "PrimaryTextBrush");
        return block;
    }
}
