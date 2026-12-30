using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Bg3Editor.Core;

namespace Bg3Editor.App;

public partial class MainWindow
{
    private Button? _gearSetsButton;
    /// <summary>"Equip it for me": per character, templates of the chosen set the character already wears and keeps.</summary>
    private readonly Dictionary<string, List<string>> _equipKeep = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>"Equip it for me": per character, proficiency warnings to confirm before saving.</summary>
    private readonly Dictionary<string, List<string>> _equipWarnings = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Adds the Build gear sets entry to the Inventory tab, under the item library buttons.</summary>
    internal void InstallGearSetsUi()
    {
        if (_gearSetsButton != null) return;
        // Put the button on the "Item library" header line, right-aligned, so the
        // library list keeps exactly the space it had before. (A bar added after
        // the list became the DockPanel's fill child and squeezed the list.)
        if (ItemResults.Parent is not DockPanel library) return;
        var header = library.Children.OfType<TextBlock>().FirstOrDefault(t => t.Text == "Item library");
        if (header == null) return;
        _gearSetsButton = new Button
        {
            Name = "GearSetsButton",
            Content = "Build gear sets...",
            Padding = new Thickness(10, 1),
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            IsEnabled = false
        };
        ToolTip.SetTip(_gearSetsButton, "Pick a build and early, mid or late game, review the gear, and queue it as pending items for this character. Adds a build's recommended gear to this character's inventory.");
        _gearSetsButton.Click += async (_, _) => await OpenGearSetsAsync();
        int index = library.Children.IndexOf(header);
        var dock = DockPanel.GetDock(header);
        library.Children.RemoveAt(index);
        var line = new DockPanel { Name = "GearSetsBar", LastChildFill = true };
        DockPanel.SetDock(line, dock);
        DockPanel.SetDock(_gearSetsButton, Dock.Right);
        line.Children.Add(_gearSetsButton);
        line.Children.Add(header);
        library.Children.Insert(index, line);
        CharacterList.SelectionChanged += (_, _) => UpdateGearSetsButton();
        UpdateGearSetsButton();
    }

    private void UpdateGearSetsButton()
    {
        if (_gearSetsButton != null) _gearSetsButton.IsEnabled = _selected != null && _loaded != null;
    }

    internal GearCharacterContext BuildGearContext(PartyMember member)
    {
        var ctx = new GearCharacterContext
        {
            Name = member.DisplayName,
            ClassName = member.ClassName ?? "",
            Level = member.Level,
            EntitledLevel = member.EntitledLevel,
            BaseAbilities = member.BaseAbilities.ToArray(),
            AbilityBonuses = member.AbilityBonuses.ToArray(),
            OwnedNames = member.CarriedItems.ToList()
        };
        if (_loaded != null)
        {
            var (templates, stats) = GearInventoryReader.Carried(_loaded, member);
            ctx.OwnedTemplates = templates;
            ctx.OwnedStats = stats;
            var byTemplate = new Dictionary<string, CatalogItem>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in BuiltInItemCatalog.All) byTemplate.TryAdd(item.Template, item);
            ctx.OwnedNames = templates.Select(t => byTemplate.GetValueOrDefault(t)?.DisplayName ?? "").Where(n => n.Length > 0)
                .Concat(stats.Select(ItemCatalog.Friendly)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }
        if (_pendingAdds.TryGetValue(member.EntityId, out var queued))
            ctx.QueuedTemplates = queued.Select(q => q.Template).ToList();
        try { ctx.Equip = _loaded == null ? null : GearEquipSetup.Character(_loaded, member); }
        catch { ctx.Equip = null; }
        if (ReferenceEquals(member, _selected) && int.TryParse(LevelBox.Text, out int typed) && typed != ctx.ShownLevel)
            ctx.PendingLevel = typed;
        return ctx;
    }

    internal async Task OpenGearSetsAsync()
    {
        if (_selected == null || _loaded == null)
        {
            StatusText.Text = "Choose a save and a character first.";
            return;
        }
        var member = _selected;
        var window = new GearSetsWindow(BuildGearContext(member));
        var result = await window.ShowDialog<GearSetsResult?>(this);
        if (result == null) return;
        ApplyGearSetsResult(member, result);
    }

    /// <summary>Queues the chosen gear through the same pending list that Add selected items fills.</summary>
    internal void ApplyGearSetsResult(PartyMember member, GearSetsResult result)
    {
        if (result.Equip)
        {
            // Only one set can be worn: a new set with Equip it for me replaces the earlier choice.
            // Items queued earlier stay queued, but go into the bags only.
            if (_pendingAdds.TryGetValue(member.EntityId, out var earlier))
                foreach (var add in earlier.Where(a => a.EquipGearSlot.Length > 0))
                {
                    add.EquipGearSlot = "";
                    add.EquipNote = "Bags only (another set is being equipped)";
                }
            _equipKeep[member.EntityId] = result.EquipKeepTemplates.ToList();
            _equipWarnings[member.EntityId] = result.EquipWarnings.ToList();
        }
        if (result.Additions.Count > 0)
        {
            if (!_pendingAdds.TryGetValue(member.EntityId, out var list))
            {
                list = new List<ItemAddition>();
                _pendingAdds[member.EntityId] = list;
            }
            foreach (var add in result.Additions) list.Add(add);
        }
        if (ReferenceEquals(member, _selected))
        {
            if (result.BaseAbilities is { } b)
            {
                BaseStrBox.Text = b.Strength.ToString();
                BaseDexBox.Text = b.Dexterity.ToString();
                BaseConBox.Text = b.Constitution.ToString();
                BaseIntBox.Text = b.Intelligence.ToString();
                BaseWisBox.Text = b.Wisdom.ToString();
                BaseChaBox.Text = b.Charisma.ToString();
            }
            if (result.Level is int level) LevelBox.Text = level.ToString();
            ShowPendingAdds(member.EntityId);
            HighlightModifiedFields();
        }
        string what = result.Additions.Count + " item(s) from " + result.BuildName + ", " + result.StageLabel;
        var extras = new List<string>();
        if (result.BaseAbilities != null) extras.Add("recommended base ability scores");
        if (result.Level != null) extras.Add("level " + result.Level);
        StatusText.Text = what + " queued as pending items" + (extras.Count > 0 ? ", with " + string.Join(" and ", extras) : "")
            + (result.Equip
                ? ". Equip it for me is on: " + result.EquippedCount + " will be put on when you save, " + (result.Additions.Count - result.EquippedCount) + " go into the bags. Only this set is worn."
                : ". Nothing is equipped automatically.")
            + " They are written only when you save an edited copy; the original save stays as it is.";
    }
}
