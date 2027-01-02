using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Bg3Editor.Core;

namespace Bg3Editor.App;

/// <summary>What the build window hands back: the pieces the main window queues as pending changes.</summary>
public sealed class BuildPresetResult
{
    public required BuildPreset Build { get; init; }
    public AbilityScores? BaseAbilities { get; set; }
    public int? Level { get; set; }
    public bool LevelUpsChosen { get; set; }
    public List<LevelUpPick> LevelUps { get; set; } = new();
    public string? NewBackgroundId { get; set; }
    public List<SkillChange> SkillChanges { get; set; } = new();
    public bool SkillsChosen { get; set; }
    public List<string> RacialPassives { get; set; } = new();
    public List<ItemAddition> Additions { get; set; } = new();
    public string StageLabel { get; set; } = "";
    public bool Equip { get; set; }
    public int EquippedCount { get; set; }
    public List<string> EquipKeepTemplates { get; set; } = new();
    public List<string> EquipWarnings { get; set; } = new();
    public List<string> LeftForGame { get; set; } = new();
}

/// <summary>Everything the build window needs about the character.</summary>
public sealed class BuildPresetContext
{
    public required PartyMember Member { get; init; }
    public LevelUpWriter.State? State { get; init; }
    public GameFeatCatalog? Catalog { get; init; }
    public GearCharacterContext? Gear { get; init; }
    public int OfferedLevel { get; init; }
    public string? QueuedBackgroundId { get; init; }
}

/// <summary>
/// Preview of one build for one character: ability scores, level-by-level picks, background, skills, race and gear
/// by act. Nothing is queued until "Queue these changes" and its confirmation; nothing is written until Save Edited Copy.
/// </summary>
public sealed class BuildPresetWindow : Window
{
    private readonly BuildPreset _build;
    private readonly BuildPresetContext _ctx;
    private BuildPlan _plan;
    private bool _inRender;
    private bool _skillsAutoOff;
    private readonly CheckBox _scoresBox = new() { Name = "BuildScoresOption", Content = "Set the ability scores", IsChecked = true };
    private readonly CheckBox _levelsBox = new() { Name = "BuildLevelsOption", Content = "Take the level-ups the editor can write", IsChecked = true };
    private readonly CheckBox _to12Box = new() { Name = "BuildTo12Option", Content = "Level up to 12", IsChecked = false };
    private readonly CheckBox _backgroundBox = new() { Name = "BuildBackgroundOption", Content = "Change the background", IsChecked = true };
    private readonly CheckBox _skillsBox = new() { Name = "BuildSkillsOption", Content = "Change skill picks", IsChecked = true };
    private readonly StackPanel _scoresPanel = new() { Name = "BuildScoresPanel", Spacing = 2 };
    private readonly StackPanel _levelsPanel = new() { Name = "BuildLevelsPanel", Spacing = 2 };
    private readonly StackPanel _suggestPanel = new() { Name = "BuildSuggestionsPanel", Spacing = 4 };
    private readonly Dictionary<string, string> _overrides = new(StringComparer.Ordinal);
    private bool _renderingSuggestions;
    private readonly StackPanel _backgroundPanel = new() { Name = "BuildBackgroundPanel", Spacing = 2 };
    private readonly StackPanel _skillsPanel = new() { Name = "BuildSkillsPanel", Spacing = 2 };
    private readonly StackPanel _racePanel = new() { Name = "BuildRacePanel", Spacing = 2 };
    private readonly StackPanel _leftPanel = new() { Name = "BuildLeftPanel", Spacing = 2 };
    private readonly RadioButton _noGear = new() { Name = "BuildGearNone", Content = "No gear", GroupName = "BuildGear", IsChecked = true };
    private readonly RadioButton _act1 = new() { Name = "BuildGearAct1", Content = "Early (Act 1)", GroupName = "BuildGear" };
    private readonly RadioButton _act2 = new() { Name = "BuildGearAct2", Content = "Mid (Act 2)", GroupName = "BuildGear" };
    private readonly RadioButton _act3 = new() { Name = "BuildGearAct3", Content = "Late (Act 3)", GroupName = "BuildGear" };
    private readonly StackPanel _gearRows = new() { Name = "BuildGearRows", Spacing = 4 };
    private readonly CheckBox _equipBox = new() { Name = "BuildEquipOption", Content = "Equip it for me", IsChecked = false };
    private readonly StackPanel _equipDetail = new() { Name = "BuildEquipPreview", Spacing = 2, Margin = new Thickness(18, 0, 0, 0) };
    private readonly TextBlock _status = new() { Name = "BuildStatus", TextWrapping = TextWrapping.Wrap };
    private readonly Button _queueButton = new() { Name = "BuildQueueButton", Content = "Queue these changes...", Padding = new Thickness(12, 6) };
    private readonly List<CheckBox> _racialBoxes = new();
    private GearPreview? _gear;
    private int _gearAct;

    public BuildPresetResult? Result { get; private set; }
    public BuildPlan Plan => _plan;
    public GearPreview? Gear => _gear;

    public BuildPresetWindow(BuildPreset build, BuildPresetContext ctx)
    {
        _build = build;
        _ctx = ctx;
        Name = "BuildPresetWindow";
        Title = "Build: " + build.Name;
        Width = 980;
        Height = 700;
        MinWidth = 760;
        MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        this[!BackgroundProperty] = new DynamicResourceExtension("WindowBackgroundBrush");
        _plan = MakePlan();

        var header = new StackPanel { Spacing = 2, Margin = new Thickness(0, 0, 0, 8) };
        header.Children.Add(Text(build.Name + " for " + ctx.Member.DisplayName, 16, FontWeight.Bold));
        header.Children.Add(Text("Starts as " + build.StartingClass + ". " + build.SplitText + ". Popularity rank " + build.Rank + " of the " + build.StartingClass + " builds.", 12, FontWeight.Normal));
        header.Children.Add(Text("Review everything below. Nothing is queued until you press Queue these changes and confirm, and nothing is written until you choose Save Edited Copy. Your original save is never changed.", 12, FontWeight.Normal, true));

        var body = new StackPanel { Spacing = 10, Margin = new Thickness(0, 0, 16, 0) };
        body.Children.Add(Card(Section("Ability scores", _scoresBox, _scoresPanel)));
        _to12Box.Margin = new Thickness(18, 0, 0, 0);
        var levels = Section("Levels", _levelsBox, _to12Box, _levelsPanel, _suggestPanel);
        body.Children.Add(Card(levels));
        body.Children.Add(Card(Section("Background", _backgroundBox, _backgroundPanel)));
        body.Children.Add(Card(Section("Skills and Expertise", _skillsBox, _skillsPanel)));
        body.Children.Add(Card(Section("Race", null, _racePanel)));
        var acts = new WrapPanel();
        foreach (var r in new[] { _noGear, _act1, _act2, _act3 }) { r.Margin = new Thickness(0, 0, 14, 0); acts.Children.Add(r); }
        body.Children.Add(Card(Section("Gear by act (optional)", null, Text("Pick one act to queue its gear. The ticked items go into the bags; tick Equip it for me to wear them.", 12, FontWeight.Normal, true), acts, _gearRows, _equipBox, _equipDetail)));
        body.Children.Add(Card(Section("Left for the game's level-up screen", null, _leftPanel)));
        var credits = string.Join("  ", build.Sources.Take(6));
        body.Children.Add(Text("Sources: " + credits + (build.Sources.Count > 6 ? " (and " + (build.Sources.Count - 6) + " more)" : "") + ". Full credits in the editor's docs (BUILD-PRESETS.md).", 11, FontWeight.Normal, true));

        var scroller = new ScrollViewer { Content = body, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };
        var cancel = new Button { Content = "Cancel", IsCancel = true, Padding = new Thickness(12, 6), Margin = new Thickness(8, 0, 0, 0) };
        cancel.Click += (_, _) => Close(null);
        _queueButton.Click += async (_, _) => await OnQueue();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
        buttons.Children.Add(_queueButton);
        buttons.Children.Add(cancel);
        var bottom = new StackPanel { Spacing = 4 };
        bottom.Children.Add(_status);
        bottom.Children.Add(buttons);

        var root = new DockPanel { Margin = new Thickness(12) };
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(header);
        root.Children.Add(bottom);
        root.Children.Add(scroller);
        Content = root;

        _to12Box.IsCheckedChanged += (_, _) => { _plan = MakePlan(); Render(); };
        // Skills and level-up Expertise depend on which background the character ends up with, so replan when it is (un)ticked.
        _backgroundBox.IsCheckedChanged += (_, _) => { if (_inRender) return; _plan = MakePlan(); Render(); };
        foreach (var r in new[] { _noGear, _act1, _act2, _act3 }) r.IsCheckedChanged += (_, _) => { if (r.IsChecked == true) ChooseAct(r == _act1 ? 1 : r == _act2 ? 2 : r == _act3 ? 3 : 0); };
        _equipBox.IsCheckedChanged += (_, _) => RenderEquip();
        Render();
        ChooseAct(0);
    }

    private BuildPlan MakePlan() => BuildPlanner.Plan(_build, _ctx.Member, _ctx.State, _ctx.Catalog,
        new BuildPlanOptions { LevelTo12 = _to12Box.IsChecked == true, OfferedLevel = _ctx.OfferedLevel, QueuedBackgroundId = _ctx.QueuedBackgroundId, KeepBackground = _backgroundBox.IsChecked != true, Overrides = new Dictionary<string, string>(_overrides, StringComparer.Ordinal) });

    /// <summary>Changes one suggested pick (as the drop-down does) and replans.</summary>
    public void ChooseSuggestion(string key, string option)
    {
        _overrides[key] = option;
        _plan = MakePlan();
        Render();
    }

    private void RenderSuggestions(BuildPlan p)
    {
        _renderingSuggestions = true;
        try
        {
            _suggestPanel.Children.Clear();
            if (p.Suggestions.Count == 0) return;
            _suggestPanel.Children.Add(Text("Picks the guide does not name (" + p.Suggestions.Count + "): each one is filled with a suggested choice. Change any of them here before you queue the build.", 12, FontWeight.SemiBold, true));
            foreach (var s in p.Suggestions)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Name = "BuildSuggestionRow" };
                row.Children.Add(new TextBlock { Text = "Level " + s.Level + " " + s.ClassName + ", " + s.What + ":", VerticalAlignment = VerticalAlignment.Center, FontSize = 12, MinWidth = 260 });
                var box = new ComboBox { Name = "BuildSuggestionChoice", Tag = s.Key, MinWidth = 220, FontSize = 12 };
                foreach (var o in s.Options) box.Items.Add(new ComboBoxItem { Content = BuildSuggestion.OptionLabel(s.Kind, o), Tag = o });
                box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag! == s.Chosen);
                box.SelectionChanged += (_, _) =>
                {
                    if (_renderingSuggestions || box.SelectedItem is not ComboBoxItem it || it.Tag is not string opt) return;
                    var key = (string)box.Tag!;
                    Avalonia.Threading.Dispatcher.UIThread.Post(() => ChooseSuggestion(key, opt));
                };
                row.Children.Add(box);
                var tag = new Border
                {
                    Background = s.Overridden ? Brushes.LightGray : Brushes.LightSkyBlue, CornerRadius = new CornerRadius(3), Padding = new Thickness(5, 1),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock { Text = s.Overridden ? "your choice" : "suggested", FontSize = 10, Name = "BuildSuggestedTag" }
                };
                row.Children.Add(tag);
                row.Children.Add(new TextBlock { Text = s.Reason, FontSize = 11, Foreground = Brushes.Gray, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 420 });
                _suggestPanel.Children.Add(row);
            }
        }
        finally { _renderingSuggestions = false; }
    }

    private void Render()
    {
        _inRender = true;
        try { RenderCore(); }
        finally { _inRender = false; }
    }

    private void RenderCore()
    {
        var p = _plan;
        _scoresPanel.Children.Clear();
        _scoresPanel.Children.Add(Text(string.Join(",  ", p.Scores.Select(s => s.Ability + " " + s.CurrentShown + (s.NewShown != s.CurrentShown ? " → " + s.NewShown : ""))), 13, FontWeight.SemiBold));
        foreach (var n in p.ScoreNotes) _scoresPanel.Children.Add(Text(n, 12, FontWeight.Normal, true));
        _scoresBox.IsEnabled = p.ScoresChange;
        if (!p.ScoresChange) _scoresBox.IsChecked = false;

        _levelsPanel.Children.Clear();
        _to12Box.IsEnabled = p.CurrentLevel < 12 && (p.OfferedLevel < 12 || p.RaiseLevelTo != null);
        _to12Box.Content = p.OfferedLevel >= 12 ? "Level up to 12 (the game already offers level 12)" : "Level up to 12 (raises the offered level from " + p.OfferedLevel + " to 12, like typing 12 in the Level box)";
        if (p.OfferedLevel >= 12) _to12Box.IsEnabled = false;
        _levelsPanel.Children.Add(Text(_ctx.Member.DisplayName + " is level " + p.CurrentLevel + "; the game offers level " + p.OfferedLevel + ". Levels up to " + p.TargetLevel + " are planned.", 12, FontWeight.Normal, true));
        if (p.Conflict.Length > 0) _levelsPanel.Children.Add(Warn(p.Conflict));
        foreach (var n in p.LevelNotes) _levelsPanel.Children.Add(Text(n, 12, FontWeight.Normal, true));
        foreach (var l in p.Levels)
        {
            string tag = l.Status switch { "apply" => "written by the editor", "left" => "left for the game's level-up screen", "later" => "later", _ => "" };
            var line = Text("Level " + l.Level + "  " + l.ClassName + (tag.Length > 0 ? "  (" + tag + ")" : "") + ":  " + l.Text, 12,
                l.Status == "apply" ? FontWeight.SemiBold : FontWeight.Normal, l.Status is "taken" or "later");
            if (l.Status == "left") line.Foreground = Brushes.DarkOrange;
            line.Name = "BuildLevelLine";
            _levelsPanel.Children.Add(line);
        }
        RenderSuggestions(p);
        _levelsBox.IsEnabled = p.LevelUps.Count > 0 || p.RaiseLevelTo != null;
        _levelsBox.Content = p.LevelUps.Count > 0 ? "Take the " + p.LevelUps.Count + " level-up(s) the editor can write" : "No level-ups can be written";
        if (!_levelsBox.IsEnabled) _levelsBox.IsChecked = false;

        _backgroundPanel.Children.Clear();
        _backgroundPanel.Children.Add(Text(p.BackgroundNote, 12, FontWeight.Normal));
        _backgroundBox.IsEnabled = p.NewBackgroundId != null;
        if (p.NewBackgroundId == null) _backgroundBox.IsChecked = false;

        _skillsPanel.Children.Clear();
        _skillsPanel.Children.Add(Text("The build's skills: " + (_build.Skills.Count > 0 ? string.Join(", ", _build.Skills) : "none named") + (_build.Expertise.Count > 0 ? ". Expertise: " + string.Join(", ", _build.Expertise) : "") + ".", 12, FontWeight.Normal));
        foreach (var s in p.SkillLines) _skillsPanel.Children.Add(Text(s, 12, FontWeight.Normal, true));
        _skillsBox.IsEnabled = p.SkillChanges.Count > 0;
        if (p.SkillChanges.Count == 0) { if (_skillsBox.IsChecked == true) _skillsAutoOff = true; _skillsBox.IsChecked = false; }
        else if (_skillsAutoOff) { _skillsBox.IsChecked = true; _skillsAutoOff = false; }

        _racePanel.Children.Clear();
        _racialBoxes.Clear();
        _racePanel.Children.Add(Text(p.RaceNote, 12, FontWeight.Normal));
        foreach (var t in p.RacialOffers)
        {
            var box = new CheckBox { Name = "BuildRacialOption", Content = "Add " + RacialTraitCatalog.DisplayName(t, _ctx.Catalog) + ": " + t.Description, Tag = t.Id, IsChecked = false };
            _racialBoxes.Add(box);
            _racePanel.Children.Add(box);
        }
        foreach (var n in p.RacialNotes) _racePanel.Children.Add(Text(n, 11, FontWeight.Normal, true));

        _leftPanel.Children.Clear();
        if (p.LeftForGame.Count == 0 && p.Conflict.Length == 0)
            _leftPanel.Children.Add(Text("Nothing: every level up to " + p.TargetLevel + " is written as the build says.", 12, FontWeight.Normal));
        foreach (var x in p.LeftForGame) _leftPanel.Children.Add(Warn(x));
        foreach (var g in p.GearNotes) _leftPanel.Children.Add(Text(g, 11, FontWeight.Normal, true));
    }

    private void ChooseAct(int act)
    {
        _gearAct = act;
        _gearRows.Children.Clear();
        _gear = null;
        _equipBox.IsEnabled = act > 0 && _ctx.Gear?.Equip != null;
        if (act == 0 || BuildPresetGear.Act(_build, act) == null) { RenderEquip(); return; }
        _gear = BuildPresetGear.Preview(_build, act, _ctx.Gear);
        foreach (var row in _gear.Rows.Where(r => !r.Empty))
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            var check = new CheckBox { Name = "BuildGearRowCheck", IsChecked = row.Checked, IsEnabled = row.Available, Content = row.SlotLabel, MinWidth = 150, Tag = row };
            var r0 = row;
            check.IsCheckedChanged += (_, _) => { r0.Checked = check.IsChecked == true; RenderEquip(); };
            var choices = GearPreviewBuilder.VisibleChoices(_gear, row);
            var combo = new ComboBox { Name = "BuildGearRowChoice", ItemsSource = choices.Select(c => c.Label).ToList(), SelectedIndex = Math.Max(0, choices.FindIndex(c => ReferenceEquals(c.Item, row.Selected))), MinWidth = 340 };
            combo.SelectionChanged += (_, _) =>
            {
                if (combo.SelectedIndex < 0 || combo.SelectedIndex >= choices.Count) return;
                GearPreviewBuilder.Choose(_gear, r0, choices[combo.SelectedIndex].Item, _ctx.Gear);
                check.IsChecked = r0.Checked;
                RenderEquip();
            };
            line.Children.Add(check);
            line.Children.Add(combo);
            if (row.Notes.Count > 0) line.Children.Add(Text(string.Join(" ", row.Notes), 11, FontWeight.Normal, true));
            _gearRows.Children.Add(line);
        }
        foreach (var m in _gear.Messages) _gearRows.Children.Add(Text(m, 11, FontWeight.Normal, true));
        RenderEquip();
    }

    private (List<ItemAddition> Additions, EquipPlan? Equip, List<string> Keep) GearAdditions() =>
        _gear == null ? (new List<ItemAddition>(), null, new List<string>()) : BuildPresetGear.Additions(_gear, _equipBox.IsChecked == true, _ctx.Gear?.Equip);

    private void RenderEquip()
    {
        _equipDetail.Children.Clear();
        if (_gear == null || _equipBox.IsChecked != true) return;
        var (_, plan, _) = GearAdditions();
        if (plan == null) { _equipDetail.Children.Add(Text("This character's equipment could not be read, so the items go into the bags.", 12, FontWeight.Normal, true)); return; }
        foreach (var line in plan.PreviewLines()) _equipDetail.Children.Add(Text(line, 12, FontWeight.Normal));
        foreach (var w in plan.ProficiencyWarnings)
            _equipDetail.Children.Add(new TextBlock { Name = "BuildEquipWarning", Text = "Proficiency warning: " + w, FontSize = 12, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DarkOrange });
    }

    /// <summary>The result the checked options give (also used by the UI tests).</summary>
    public BuildPresetResult BuildResult()
    {
        var p = _plan;
        var r = new BuildPresetResult { Build = _build, LeftForGame = p.LeftForGame.ToList() };
        if (_scoresBox.IsChecked == true && p.ScoresChange) r.BaseAbilities = AbilityScores.FromArray(p.Scores.Select(s => s.NewBase).ToArray());
        if (_levelsBox.IsChecked == true)
        {
            r.LevelUpsChosen = true;
            r.LevelUps = p.LevelUps.ToList();
            r.Level = p.RaiseLevelTo;
        }
        if (_backgroundBox.IsChecked == true) r.NewBackgroundId = p.NewBackgroundId;
        if (_skillsBox.IsChecked == true && p.SkillChanges.Count > 0) { r.SkillsChosen = true; r.SkillChanges = p.SkillChanges.ToList(); }
        r.RacialPassives = _racialBoxes.Where(b => b.IsChecked == true).Select(b => (string)b.Tag!).ToList();
        if (_gear != null)
        {
            var (adds, plan, keep) = GearAdditions();
            r.Additions = adds;
            r.StageLabel = _gear.Set.StageLabel;
            r.Equip = _equipBox.IsChecked == true && plan != null;
            r.EquippedCount = plan?.Equipped.Count() ?? 0;
            r.EquipKeepTemplates = r.Equip ? keep : new List<string>();
            r.EquipWarnings = plan?.ProficiencyWarnings.ToList() ?? new List<string>();
        }
        return r;
    }

    /// <summary>Plain-English list of what will be queued, for the confirmation.</summary>
    public List<string> Summary(BuildPresetResult r)
    {
        var lines = new List<string>();
        if (r.BaseAbilities != null)
            lines.Add("Base ability scores: " + string.Join(", ", _plan.Scores.Select(s => s.Ability + " " + s.NewBase)) + " (sheet: " + string.Join(", ", _plan.Scores.Select(s => s.NewShown)) + ").");
        if (r.Level is int lv) lines.Add("Offered level raised to " + lv + ".");
        foreach (var (pick, i) in r.LevelUps.Select((x, i) => (x, i)))
            lines.Add("Level " + (_plan.CurrentLevel + i + 1) + ": " + LevelUpRules.ClassName(pick.ClassId, _ctx.Catalog) + ", " + BuildPlanner.Describe(pick, _ctx.Catalog) + ".");
        if (r.LevelUpsChosen && r.LevelUps.Count > 0)
            lines.Add("These replace any level-ups already queued for " + _ctx.Member.DisplayName + ".");
        if (r.NewBackgroundId != null) lines.Add("Background: " + BackgroundCatalog.NameOf(r.NewBackgroundId) + ".");
        foreach (var s in r.SkillsChosen ? _plan.SkillLines : new List<string>()) lines.Add("Skills: " + s);
        foreach (var id in r.RacialPassives) lines.Add("Racial passive: " + (RacialTraitCatalog.FindPassive(id)?.Name ?? id) + ".");
        if (r.Additions.Count > 0)
            lines.Add(r.Additions.Count + " item(s) from " + r.StageLabel + (r.Equip ? ", " + r.EquippedCount + " equipped for you" : ", into the bags") + ": " + string.Join(", ", r.Additions.Select(a => a.DisplayName)) + ".");
        foreach (var w in r.EquipWarnings) lines.Add("Proficiency warning: " + w);
        foreach (var x in r.LeftForGame) lines.Add("Left for the game's level-up screen: " + x);
        return lines;
    }

    private async Task OnQueue()
    {
        var r = BuildResult();
        var lines = Summary(r);
        bool anything = r.BaseAbilities != null || r.Level != null || r.LevelUps.Count > 0 || r.NewBackgroundId != null || r.SkillChanges.Count > 0 || r.RacialPassives.Count > 0 || r.Additions.Count > 0;
        if (!anything) { _status.Text = "Nothing is ticked that would change this character, so nothing was queued."; return; }
        var confirm = new BuildConfirmWindow(lines);
        bool ok = await confirm.ShowDialog<bool>(this);
        if (!ok) { _status.Text = "Nothing was queued."; return; }
        Result = r;
        Close(r);
    }

    private static Control Section(string title, CheckBox? toggle, params Control[] children)
    {
        var panel = new StackPanel { Spacing = 4 };
        panel.Children.Add(Text(title, 14, FontWeight.Bold));
        if (toggle != null) panel.Children.Add(toggle);
        foreach (var c in children) panel.Children.Add(c);
        return panel;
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

    private static TextBlock Warn(string text) => new() { Text = text, FontSize = 12, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DarkOrange };

    internal static TextBlock Text(string text, double size, FontWeight weight, bool secondary = false)
    {
        var block = new TextBlock { Text = text, FontSize = size, FontWeight = weight, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        block[!TextBlock.ForegroundProperty] = new DynamicResourceExtension(secondary ? "SecondaryTextBrush" : "PrimaryTextBrush");
        return block;
    }
}

/// <summary>Last check before a build is queued: lists every change. "Queue changes" returns true.</summary>
public sealed class BuildConfirmWindow : Window
{
    public BuildConfirmWindow(IReadOnlyList<string> lines)
    {
        Name = "BuildConfirmWindow";
        Title = "Queue this build?";
        Width = 680;
        Height = 480;
        MinWidth = 420;
        MinHeight = 280;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        CanResize = true;
        this[!BackgroundProperty] = new DynamicResourceExtension("WindowBackgroundBrush");
        var list = new StackPanel { Spacing = 6 };
        list.Children.Add(BuildPresetWindow.Text("These changes will be queued. They are written only when you choose Save Edited Copy, into a new save; your original save is never changed and a backup is made first.", 13, FontWeight.SemiBold));
        foreach (var l in lines)
        {
            var t = BuildPresetWindow.Text("• " + l, 12, FontWeight.Normal);
            if (l.StartsWith("Proficiency warning", StringComparison.Ordinal) || l.StartsWith("Left for the game", StringComparison.Ordinal)) t.Foreground = Brushes.DarkOrange;
            list.Children.Add(t);
        }
        var ok = new Button { Name = "BuildConfirmOk", Content = "Queue changes", Margin = new Thickness(0, 0, 8, 0) };
        ok.Click += (_, _) => Close(true);
        var cancel = new Button { Content = "Go back", IsDefault = true, IsCancel = true };
        cancel.Click += (_, _) => Close(false);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        var root = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        root.Children.Add(new ScrollViewer { Content = list, Padding = new Thickness(0, 0, 14, 0) });
        Content = root;
    }
}
