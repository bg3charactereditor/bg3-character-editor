using System.Collections.ObjectModel;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using Bg3Editor.Core;

namespace Bg3Editor.App;

public partial class MainWindow : Window
{
    private readonly SaveService _service = new();
    private readonly Dictionary<string, CharacterEdit> _pending = new(StringComparer.OrdinalIgnoreCase);
    private LoadedSave? _loaded;
    private PartyMember? _selected;
    private bool _switchingCharacter;
    private string _storyFolder = SavePaths.DefaultStoryFolder();
    private string _gameFolder = ItemCatalog.DefaultGameFolder();
    private ItemCatalog? _catalog;
    private GameFeatCatalog? _featCatalog;
    private GameFeatCatalog? _resourceCatalog;
    private bool _featCatalogLoading;
    private bool _resourceCatalogLoading;
    private GameFeatCatalog? NameCatalog => _featCatalog ?? _resourceCatalog;
    private readonly Dictionary<string, List<ItemAddition>> _pendingAdds = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<string>> _pendingFeats = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<string>> _pendingBonusFeats = new(StringComparer.OrdinalIgnoreCase);
    private int? _pendingInspiration;
    private int? _pendingTadpoles;
    private bool? _pendingHonour;
    private string? _pendingDifficulty;
    private int? _pendingPlayHours;
    private int? _pendingPlayMinutes;
    private bool _pendingSyncHeader;
    private int _shownPlayHours;
    private int _shownPlayMinutes;
    private readonly Dictionary<string, List<string>> _pendingPassiveAdds = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<string>> _pendingPassiveRemoves = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<string>> _pendingTagAdds = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<string>> _pendingTagRemoves = new(StringComparer.OrdinalIgnoreCase);
    private readonly ObservableCollection<SaveRow> _saveRows = new();
    // True while the save box is set to the open save in code, so that does not open the save again.
    private bool _showingOpenSave;
    private int _listGeneration;
    private bool _catalogLoading;
    private int _catalogGeneration;
    private readonly UiSettings _uiSettings = UiSettings.Load();
    private string _itemCategory = "All";
    private List<string> _carriedRows = new();
    private List<string> _spellRows = new();
    private bool _placementApplied;

    public MainWindow()
    {
        InitializeComponent();
        // The title and header show the assembly version, so they cannot drift from the project version.
        Title = EditorUiText.WindowTitle;
        HeaderTitleText.Text = EditorUiText.WindowTitle;
        Width = _uiSettings.Width;
        Height = _uiSettings.Height;
        FolderText.Text = "Looking in: " + _storyFolder;
        BackupNoteText.Text = EditorUiText.BackupNote;
        HeaderHealthText.Text = EditorUiText.HeaderHealth(null);
        PendingSummaryText.Text = EditorUiText.PendingSummary(Array.Empty<string>());
        SaveList.ItemsSource = _saveRows;
        ItemSearchBox.PropertyChanged += (_, e) =>
        {
            if (e.Property.Name == nameof(TextBox.Text)) RefreshItemResults();
        };
        ItemSearchBox.GotFocus += (_, _) =>
        {
            EnsureCatalog();
            RefreshItemResults();
        };
        CarriedSearchBox.PropertyChanged += (_, e) =>
        {
            if (e.Property.Name == nameof(TextBox.Text)) ApplyCarriedFilter();
        };
        FeatSearchBox.PropertyChanged += (_, e) =>
        {
            if (e.Property.Name == nameof(TextBox.Text)) ApplyFeatFilter();
        };
        SpellSearchBox.PropertyChanged += (_, e) =>
        {
            if (e.Property.Name == nameof(TextBox.Text)) ApplySpellFilter();
        };
        BuildCategoryChips();
        WireFieldHighlights();
        ScrollPassThrough.Attach(this);
        KeyDown += OnWindowKeyDown;
        SizeChanged += (_, _) => ApplyInventoryLayout();
        EditorPanel.SelectionChanged += (_, _) => ApplyInventoryLayout();
        StatusText.Text = "Looking for saves...";
        UpdateThemeButton();
        Opened += OnOpened;
        InstallGearSetsUi();
        InstallBuildPresetsUi();
        InstallHonourBackupUi();
        Closing += (_, _) => SaveUiSettings();
    }

    private void OnOpened(object? sender, EventArgs e)
    {
        ApplyWindowPlacement();
        StartHonourBackupScan();
        RefreshSaves();
    }

    private void RefreshSaves(string? finishedMessage = null)
    {
        int generation = ++_listGeneration;
        StatusText.Text = "Looking for saves...";
        Task.Run(() =>
        {
            try
            {
                var cheap = _service.ListSaveFolders(_storyFolder);
                Dispatcher.UIThread.Post(() =>
                {
                    if (generation != _listGeneration) return;
                    _saveRows.Clear();
                    foreach (var item in cheap)
                        _saveRows.Add(SaveRow.From(item));
                    // Clearing the list drops the selection, so show the open save again.
                    ShowOpenSaveInList();
                    StatusText.Text = cheap.Count == 0
                        ? "No saves were found in the usual folder. Use Browse... and choose a .lsv file."
                        : $"Found {cheap.Count} save(s). Reading save details...";
                });

                foreach (var item in cheap)
                {
                    if (generation != _listGeneration) return;
                    SaveListItem detail;
                    try
                    {
                        detail = _service.ReadListItem(item.FolderPath, item.LsvPath);
                    }
                    catch
                    {
                        detail = new SaveListItem
                        {
                            FolderPath = item.FolderPath,
                            LsvPath = item.LsvPath,
                            SaveName = Path.GetFileName(item.FolderPath),
                            Leader = "Could not read",
                            SavedAt = item.SavedAt,
                            GameVersion = "",
                            Supported = false,
                            UnsupportedReason = "This save could not be read.",
                            DetailsLoaded = true
                        };
                    }

                    Dispatcher.UIThread.Post(() =>
                    {
                        if (generation != _listGeneration) return;
                        var row = _saveRows.FirstOrDefault(r => r.LsvPath == detail.LsvPath);
                        row?.Apply(detail);
                    });
                }

                Dispatcher.UIThread.Post(() =>
                {
                    if (generation != _listGeneration) return;
                    if (!string.IsNullOrWhiteSpace(finishedMessage))
                        StatusText.Text = finishedMessage;
                    else if (_saveRows.Count > 0)
                        StatusText.Text = $"Found {_saveRows.Count} save(s). Choose one to open it.";
                });
            }
            catch (Exception ex)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (generation != _listGeneration) return;
                    StatusText.Text = "Could not list saves. " + ex.Message;
                });
            }
        });
    }

    private void OnRefresh(object? sender, RoutedEventArgs e) => RefreshSaves();

    private void OnReload(object? sender, RoutedEventArgs e)
    {
        RefreshSaves();
        if (_loaded == null)
        {
            StatusText.Text = "The save list was reloaded.";
            return;
        }
        string path = _loaded.SourcePath;
        OpenSave(path);
        if (_loaded != null)
            StatusText.Text = "The open save was reloaded. Unwritten changes were discarded. The original save was not changed.";
    }

    private void OnDiscard(object? sender, RoutedEventArgs e)
    {
        if (_loaded == null)
        {
            StatusText.Text = "There is no open save to reset.";
            return;
        }
        OpenSave(_loaded.SourcePath);
        if (_loaded != null)
            StatusText.Text = "Pending changes were discarded. The open save was read again, and the original file was not changed.";
    }

    private async void OnBrowse(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose a Baldur's Gate 3 save",
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Baldur's Gate 3 save") { Patterns = new[] { "*.lsv" } }
            }
        });
        if (files.Count == 0) return;
        var path = files[0].TryGetLocalPath();
        if (path == null) return;
        OpenSave(path);
    }

    private void OnSaveSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (_showingOpenSave) return;
        if (SaveList.SelectedItem is not SaveRow row) return;
        if (!row.DetailsLoaded)
        {
            StatusText.Text = "Reading that save...";
            string path = row.LsvPath;
            string folder = row.FolderPath;
            int generation = _listGeneration;
            Task.Run(() =>
            {
                SaveListItem detail;
                try
                {
                    detail = _service.ReadListItem(folder, path);
                }
                catch
                {
                    detail = new SaveListItem
                    {
                        FolderPath = folder,
                        LsvPath = path,
                        SaveName = row.SaveName,
                        Leader = "Could not read",
                        SavedAt = DateTime.Now,
                        GameVersion = "",
                        Supported = false,
                        UnsupportedReason = "This save could not be read.",
                        DetailsLoaded = true
                    };
                }

                Dispatcher.UIThread.Post(() =>
                {
                    if (generation != _listGeneration) return;
                    row.Apply(detail);
                    if (SaveList.SelectedItem != row) return;
                    if (!row.Supported)
                    {
                        StatusText.Text = row.Note;
                        return;
                    }
                    OpenSave(row.LsvPath);
                });
            });
            return;
        }
        if (!row.Supported)
        {
            StatusText.Text = row.Note;
            return;
        }
        OpenSave(row.LsvPath);
    }

    private void OpenSave(string path)
    {
        try
        {
            _loaded = _service.Load(path);
            _pending.Clear();
            _pendingAdds.Clear();
            _equipKeep.Clear();
            _equipWarnings.Clear();
            _pendingFeats.Clear();
            _pendingLevelUps.Clear();
            _pendingBonusFeats.Clear();
            _pendingSkills.Clear();
            _pendingInspiration = null;
            _pendingTadpoles = null;
            _pendingHonour = null;
            _pendingDifficulty = null;
            _pendingPlayHours = null;
            _pendingPlayMinutes = null;
            _pendingSyncHeader = false;
            _pendingPassiveAdds.Clear();
            _pendingPassiveRemoves.Clear();
            _pendingTagAdds.Clear();
            _pendingTagRemoves.Clear();
            _selected = null;
            _catalog = null;
            _catalogGeneration++;
            _catalogLoading = false;
            CatalogNote.Text = "Search for an item to load the list.";
            CharacterList.ItemsSource = _loaded.Characters;
            SaveTitle.Text = _loaded.SaveName + "  ·  " + _loaded.GameVersion + "  ·  " + _loaded.Leader;
            HeaderHealthText.Text = EditorUiText.HeaderHealth(_loaded.Header);
            ShowParty();
            SaveButton.IsEnabled = true;
            EditorPanel.IsEnabled = true;
            CharacterTitle.Text = "Choose a character";
            RefreshPendingSummary();
            RefreshRepairPanel();
            StatusText.Text = "Save opened. Choose a character, make changes, then save an edited copy. The original stays as it is.";
            UpdateHonourReplaceUi();
            ShowOpenSaveInList();
            if (_loaded.Characters.Count > 0)
            {
                CharacterList.SelectedIndex = 0;
                if (CharacterList.SelectedItem is PartyMember member)
                {
                    _selected = member;
                    ShowMember(member);
                }
            }
        }
        catch (Exception ex)
        {
            _loaded = null;
            SaveButton.IsEnabled = false;
            PartyPanel.IsEnabled = false;
            EditorPanel.IsEnabled = false;
            CharacterList.ItemsSource = null;
            HeaderHealthText.Text = EditorUiText.HeaderHealth(null);
            RefreshPendingSummary();
            UpdateHonourReplaceUi();
            StatusText.Text = ex.Message;
        }
    }

    /// <summary>
    /// Makes the save box show the open save: selects it when it is in the list, otherwise adds a row for it.
    /// Does not open the save again, so pending changes stay.
    /// </summary>
    private void ShowOpenSaveInList()
    {
        if (_loaded == null) return;
        string path = _loaded.SourcePath;
        var row = _saveRows.FirstOrDefault(r => SamePath(r.LsvPath, path));
        if (row == null)
        {
            row = new SaveRow
            {
                FolderPath = _loaded.SourceFolder,
                LsvPath = path,
                SavedAtText = "",
                SaveName = _loaded.SaveName,
                Leader = _loaded.Leader,
                Supported = true,
                DetailsLoaded = true,
                Note = ""
            };
            _saveRows.Insert(0, row);
        }
        if (ReferenceEquals(SaveList.SelectedItem, row)) return;
        _showingOpenSave = true;
        try { SaveList.SelectedItem = row; }
        finally { _showingOpenSave = false; }
    }

    private static bool SamePath(string a, string b)
    {
        try
        {
            return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }
    }

    private void OnCharacterSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (_switchingCharacter) return;
        if (_selected != null && EditorPanel.IsEnabled && CharacterList.SelectedItem is PartyMember next && next.EntityId != _selected.EntityId)
        {
            var previous = _selected;
            if (!TryKeepChanges())
            {
                _switchingCharacter = true;
                CharacterList.SelectedItem = previous;
                _switchingCharacter = false;
                return;
            }
        }
        if (CharacterList.SelectedItem is not PartyMember member) return;
        _selected = member;
        ShowMember(member);
    }

    private void ShowMember(PartyMember member)
    {
        EditorPanel.IsEnabled = true;
        string identity = string.Join(" ", new[] { member.Race, member.ClassName, member.Subclass }.Where(s => !string.IsNullOrWhiteSpace(s)));
        CharacterTitle.Text = member.DisplayName + "  ·  " + member.Role + (identity.Length == 0 ? "" : "  ·  " + identity);
        var edit = _pending.GetValueOrDefault(member.EntityId);
        XpBox.Text = (edit?.Experience ?? member.Experience).ToString();
        XpBox.IsEnabled = member.InParty;
        int shownLevel = edit?.Level ?? Math.Max(member.Level, member.EntitledLevel);
        LevelBox.Text = shownLevel.ToString();
        LevelHint.Text = member.EntitledLevel > member.Level
            ? $"This character is level {member.Level}. The game should offer a level-up toward level {member.EntitledLevel} the next time you load. Changing experience alone does not do that."
            : "Raising level asks the game for a level-up the next time you load. Changing experience alone does not.";
        var abilities = edit?.Abilities ?? member.Abilities;
        var bases = edit?.BaseAbilities ?? member.BaseAbilities;
        if (edit?.BaseAbilities != null)
        {
            var shown = bases.ToArray();
            for (int i = 0; i < 6; i++) shown[i] += member.AbilityBonuses[i];
            abilities = AbilityScores.FromArray(shown);
        }
        StrBox.Text = abilities.Strength.ToString();
        DexBox.Text = abilities.Dexterity.ToString();
        ConBox.Text = abilities.Constitution.ToString();
        IntBox.Text = abilities.Intelligence.ToString();
        WisBox.Text = abilities.Wisdom.ToString();
        ChaBox.Text = abilities.Charisma.ToString();
        BaseStrBox.Text = bases.Strength.ToString();
        BaseDexBox.Text = bases.Dexterity.ToString();
        BaseConBox.Text = bases.Constitution.ToString();
        BaseIntBox.Text = bases.Intelligence.ToString();
        BaseWisBox.Text = bases.Wisdom.ToString();
        BaseChaBox.Text = bases.Charisma.ToString();
        AbilityBonusHint.Text = "Base scores are the points before racial and background bonuses. "
            + $"This character's bonuses are Strength {Bonus(member.AbilityBonuses[0])}, Dexterity {Bonus(member.AbilityBonuses[1])}, "
            + $"Constitution {Bonus(member.AbilityBonuses[2])}, Intelligence {Bonus(member.AbilityBonuses[3])}, "
            + $"Wisdom {Bonus(member.AbilityBonuses[4])}, Charisma {Bonus(member.AbilityBonuses[5])}. "
            + "Change either the final scores or the base scores, not both at once.";
        GoldBox.Text = (edit?.Gold ?? member.Gold).ToString();
        GoldBox.IsEnabled = member.CanEditGold;
        GoldHint.Text = member.Gold > 0
            ? "This is the gold this character is carrying. Party gold is the total carried by characters in the party."
            : "This character is not carrying gold. Setting gold adds a gold stack through the same safe item path used by Add item.";
        ApprovalBox.Text = (edit?.Approval ?? member.Approval)?.ToString() ?? "";
        ApprovalBox.IsEnabled = member.CanEditApproval;
        ShowBackground(member, edit);
        ApprovalHint.Text = member.CanEditApproval
            ? "How much this companion likes your character."
            : "This character has no approval rating to change.";

        StackPanel.Children.Clear();
        foreach (var stack in member.Stacks)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,80"), Margin = new Avalonia.Thickness(0, 0, 0, 4) };
            row.Children.Add(new TextBlock { Text = StackDisplayName(stack), Tag = stack, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center });
            var box = new TextBox
            {
                Text = (edit?.StackAmounts != null && edit.StackAmounts.TryGetValue(stack.ItemEntity, out var amount) ? amount : stack.Amount).ToString(),
                Tag = stack.ItemEntity
            };
            Grid.SetColumn(box, 1);
            row.Children.Add(box);
            StackPanel.Children.Add(row);
        }
        if (member.Stacks.Count == 0)
            StackPanel.Children.Add(new TextBlock { Text = "No stacked items with a count were found for this character.", Foreground = Avalonia.Media.Brushes.DimGray });

        ShowCarried(member);
        ShowResources(member, edit);
        ShowLevelUps(member);
        ShowFeats(member);
        ShowSkills(member);
        ShowSpells(member);
        ShowPassives(member);
        ShowRacialTraits(member);
        ShowTags(member);
        EnsureFeatCatalog();
        EnsureResourceCatalog();
        ShowPendingAdds(member.EntityId);
        HighlightModifiedFields();
        if (_catalog != null) RefreshItemResults();
        else
        {
            ItemResults.ItemsSource = null;
            ItemResults.Tag = null;
        }
    }

    private void EnsureCatalog()
    {
        if (_loaded == null || _catalog != null || _catalogLoading) return;
        _catalogLoading = true;
        int generation = ++_catalogGeneration;
        string savePath = _loaded.SourcePath;
        var loadedGlobals = _loaded.Globals;
        var loadedBlob = _loaded.CharacterData;
        string gameFolder = _gameFolder;
        CatalogNote.Text = "Reading the item list...";
        Task.Run(() =>
        {
            ItemCatalog? catalog = null;
            string note;
            try
            {
                var globals = loadedGlobals;
                var blob = loadedBlob;
                if (globals == null || blob == null)
                {
                    var package = LspkPackage.Read(savePath);
                    globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
                    blob = NewAgeBlob.FromGlobals(globals);
                }
                catalog = ItemCatalog.FromSave(globals, blob, gameFolder);
                note = catalog.SourceNote + " Search by the name shown in the game.";
            }
            catch (Exception ex)
            {
                note = "The item list could not be read. " + ex.Message;
            }

            Dispatcher.UIThread.Post(() =>
            {
                if (generation != _catalogGeneration) return;
                _catalogLoading = false;
                _catalog = catalog;
                CatalogNote.Text = note;
                RefreshCarriedNames();
                RefreshItemResults();
                RefreshResourceNames();
            });
        });
    }

    private void RefreshItemResults()
    {
        if (_catalog == null)
        {
            if (!string.IsNullOrWhiteSpace(ItemSearchBox.Text) || _catalogLoading)
                EnsureCatalog();
            ItemResults.ItemsSource = null;
            return;
        }
        var hits = FilterCatalog(ItemSearchBox.Text ?? "", ItemCategory.FilterKey(_itemCategory)).ToList();
        ItemResults.ItemsSource = hits.Select(ItemResultRow.From).ToList();
        ItemResults.Tag = hits;
    }

    private async void OnFindGame(object? sender, RoutedEventArgs e)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Choose the Baldur's Gate 3 game folder",
            AllowMultiple = false
        });
        if (folders.Count == 0) return;
        var path = folders[0].TryGetLocalPath();
        if (path == null) return;
        string? resolved = GameInstall.ResolveGameFolder(path);
        if (resolved == null)
        {
            StatusText.Text = "That folder does not look like a Baldur's Gate 3 install.";
            return;
        }
        try { GameInstall.RememberGameFolder(resolved); }
        catch (Exception ex) { StatusText.Text = ex.Message; }
        _gameFolder = resolved;
        _catalog = null;
        _featCatalog = null;
        _resourceCatalog = null;
        _featCatalogLoading = false;
        _resourceCatalogLoading = false;
        _catalogGeneration++;
        _catalogLoading = false;
        if (_selected != null)
        {
            ShowResources(_selected, _pending.GetValueOrDefault(_selected.EntityId));
            ShowFeats(_selected);
        }
        EnsureFeatCatalog();
        EnsureResourceCatalog();
        CatalogNote.Text = "Search for an item to load the list.";
        if (!string.IsNullOrWhiteSpace(ItemSearchBox.Text))
            EnsureCatalog();
        else
            RefreshItemResults();
    }

    private void OnAddItem(object? sender, RoutedEventArgs e)
    {
        if (_catalog == null)
        {
            EnsureCatalog();
            StatusText.Text = "The item list is still loading. Search again in a moment.";
            return;
        }
        if (_selected == null || ItemResults.Tag is not List<CatalogItem> items) return;
        var chosen = ItemResults.SelectedItems?.OfType<ItemResultRow>().Select(row => row.Item).ToList() ?? new List<CatalogItem>();
        if (chosen.Count == 0 && ItemResults.SelectedIndex >= 0 && ItemResults.SelectedIndex < items.Count)
            chosen.Add(items[ItemResults.SelectedIndex]);
        if (chosen.Count == 0)
        {
            StatusText.Text = "Choose one or more items from the list first.";
            return;
        }
        if (!int.TryParse(ItemAmountBox.Text, out int amount))
        {
            StatusText.Text = "Quantity must be a whole number.";
            return;
        }
        if (amount < 1 || amount > 9999)
        {
            StatusText.Text = "Quantity must be between 1 and 9,999.";
            return;
        }
        foreach (var item in chosen)
        {
            if (!item.Stackable && amount != 1)
            {
                StatusText.Text = item.DisplayName + " is not a stack, so the quantity must be 1.";
                return;
            }
        }
        if (!_pendingAdds.TryGetValue(_selected.EntityId, out var list))
        {
            list = new List<ItemAddition>();
            _pendingAdds[_selected.EntityId] = list;
        }
        foreach (var item in chosen)
            list.Add(new ItemAddition { Stats = item.Stats, Template = item.Template, DisplayName = item.DisplayName, Amount = amount });
        ShowPendingAdds(_selected.EntityId);
        HighlightModifiedFields();
        StatusText.Text = chosen.Count == 1
            ? $"{chosen[0].DisplayName} will be added when you save an edited copy. The original save stays as it is."
            : $"{chosen.Count} items will be added when you save an edited copy. The original save stays as it is.";
    }

    private void ShowPendingAdds(string entityId)
    {
        if (_pendingAdds.TryGetValue(entityId, out var list) && list.Count > 0)
        {
            QueuedItemsList.ItemsSource = list.Select((item, index) => new QueuedItemRow { Index = index, Label = item.DisplayName + " x" + item.Amount + (item.EquipNote.Length > 0 ? "  ·  " + item.EquipNote : "") }).ToList();
            QueuedItemsList.IsVisible = true;
        }
        else
        {
            QueuedItemsList.ItemsSource = null;
            QueuedItemsList.IsVisible = false;
        }
        RefreshPendingSummary();
    }

    private void OnRemoveQueuedItem(object? sender, RoutedEventArgs e)
    {
        if (_selected == null) return;
        if (!_pendingAdds.TryGetValue(_selected.EntityId, out var list) || list.Count == 0)
        {
            StatusText.Text = "There is no queued item to remove.";
            return;
        }
        int index = QueuedItemsList.SelectedItem is QueuedItemRow row ? row.Index : list.Count - 1;
        if (index < 0 || index >= list.Count) index = list.Count - 1;
        string name = list[index].DisplayName;
        list.RemoveAt(index);
        if (list.Count == 0) _pendingAdds.Remove(_selected.EntityId);
        ShowPendingAdds(_selected.EntityId);
        StatusText.Text = name + " was removed from the queued items.";
    }

    private void OnKeepChanges(object? sender, RoutedEventArgs e)
    {
        // The level-up section follows the kept Level, so "Take this level" is available without saving first.
        if (TryKeepChanges()) RefreshLevelUpsForPendingLevel(force: true);
    }

    private bool TryKeepChanges()
    {
        if (_selected == null) return true;
        try
        {
            var edit = new CharacterEdit { EntityId = _selected.EntityId };
            if (_selected.InParty)
            {
                int xp = ReadInt(XpBox.Text, "Experience");
                if (xp != _selected.Experience) edit.Experience = xp;
            }
            int level = ReadInt(LevelBox.Text, "Level");
            int shownLevel = Math.Max(_selected.Level, _selected.EntitledLevel);
            if (level != shownLevel) edit.Level = level;
            var abilities = new AbilityScores
            {
                Strength = ReadInt(StrBox.Text, "Strength"),
                Dexterity = ReadInt(DexBox.Text, "Dexterity"),
                Constitution = ReadInt(ConBox.Text, "Constitution"),
                Intelligence = ReadInt(IntBox.Text, "Intelligence"),
                Wisdom = ReadInt(WisBox.Text, "Wisdom"),
                Charisma = ReadInt(ChaBox.Text, "Charisma")
            };
            var bases = new AbilityScores
            {
                Strength = ReadInt(BaseStrBox.Text, "Base Strength"),
                Dexterity = ReadInt(BaseDexBox.Text, "Base Dexterity"),
                Constitution = ReadInt(BaseConBox.Text, "Base Constitution"),
                Intelligence = ReadInt(BaseIntBox.Text, "Base Intelligence"),
                Wisdom = ReadInt(BaseWisBox.Text, "Base Wisdom"),
                Charisma = ReadInt(BaseChaBox.Text, "Base Charisma")
            };
            bool finalChanged = !abilities.ToArray().SequenceEqual(_selected.Abilities.ToArray());
            bool baseChanged = !bases.ToArray().SequenceEqual(_selected.BaseAbilities.ToArray());
            if (finalChanged && baseChanged)
                throw new InvalidOperationException("Change either the final ability scores or the base ability scores, not both.");
            if (finalChanged) edit.Abilities = abilities;
            if (baseChanged) edit.BaseAbilities = bases;
            if (_selected.CanEditGold)
            {
                int gold = ReadInt(GoldBox.Text, "Gold");
                if (gold < 0 || gold > 9_999_999)
                    throw new InvalidOperationException("Gold must be between 0 and 9,999,999.");
                if (gold != _selected.Gold) edit.Gold = gold;
            }
            if (_selected.CanEditApproval)
            {
                int approval = ReadInt(ApprovalBox.Text, "Approval");
                if (approval != _selected.Approval) edit.Approval = approval;
            }

            var stacks = new Dictionary<string, int>();
            foreach (var child in StackPanel.Children)
            {
                if (child is Grid grid)
                {
                    var box = grid.Children.OfType<TextBox>().FirstOrDefault();
                    if (box?.Tag is string entity)
                    {
                        int amount = ReadInt(box.Text, "Item count");
                        var original = _selected.Stacks.First(s => s.ItemEntity == entity);
                        if (amount != original.Amount) stacks[entity] = amount;
                    }
                }
            }
            if (stacks.Count > 0) edit.StackAmounts = stacks;
            if (_pendingAdds.TryGetValue(_selected.EntityId, out var adds) && adds.Count > 0)
                edit.AddedItems = adds.ToList();
            edit.EquipKeepTemplates = _equipKeep.TryGetValue(_selected.EntityId, out var keepNow) ? keepNow.ToList() : new List<string>();
            edit.ResourceEdits = ReadResourceEdits(_selected);
            edit.AddedFeats = ReadFeatAdds(_selected);
            edit.AddedBonusFeats = ReadBonusFeatAdds(_selected);
            edit.SkillChanges = ReadSkillChanges(_selected);
            if (_pendingLevelUps.TryGetValue(_selected.EntityId, out var levelUps))
                edit.LevelUps = levelUps.ToList();
            if (_pendingPassiveAdds.TryGetValue(_selected.EntityId, out var passiveAdds))
                edit.AddedPassives = passiveAdds.ToList();
            if (_pendingPassiveRemoves.TryGetValue(_selected.EntityId, out var passiveRemoves))
                edit.RemovedPassives = passiveRemoves.ToList();
            if (_pendingTagAdds.TryGetValue(_selected.EntityId, out var tagAdds))
                edit.AddedTags = tagAdds.ToList();
            if (_pendingTagRemoves.TryGetValue(_selected.EntityId, out var tagRemoves))
                edit.RemovedTags = tagRemoves.ToList();

            string? newBackground = SelectedBackgroundChange();
            if (newBackground != null) edit.NewBackground = newBackground;

            ValidateLocal(edit, _selected);
            if (HasAnyChange(edit))
            {
                _pending[_selected.EntityId] = edit;
                StatusText.Text = $"Changes for {_selected.DisplayName} are ready. They are not written until you choose Save Edited Copy.";
            }
            else
            {
                _pending.Remove(_selected.EntityId);
            }
            RefreshPendingSummary();
            return true;
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
            return false;
        }
    }

    private static bool HasAnyChange(CharacterEdit edit) =>
        edit.Experience.HasValue || edit.Level.HasValue || edit.Abilities != null || edit.BaseAbilities != null || edit.Gold.HasValue
        || edit.Approval.HasValue || (edit.StackAmounts != null && edit.StackAmounts.Count > 0)
        || (edit.AddedItems != null && edit.AddedItems.Count > 0)
        || edit.AddedFeats.Count > 0
        || edit.AddedBonusFeats.Count > 0
        || edit.AddedPassives.Count > 0
        || edit.RemovedPassives.Count > 0
        || edit.AddedTags.Count > 0
        || edit.RemovedTags.Count > 0
        || edit.ResourceEdits.Count > 0
        || edit.NewBackground != null
        || edit.SkillChanges.Count > 0
        || edit.LevelUps.Count > 0;

    private static readonly List<BackgroundInfo> ChoosableBackgrounds = BackgroundCatalog.BuiltIn.Where(b => !b.DarkUrgeOnly).ToList();
    private bool _showingBackground;

    /// <summary>Fills the Background card: the current background and its skills, and the choices, or why it cannot change.</summary>
    private void ShowBackground(PartyMember member, CharacterEdit? edit)
    {
        _showingBackground = true;
        try
        {
            var current = BackgroundCatalog.Find(member.BackgroundId);
            BackgroundCurrentText.Text = current == null
                ? "Current background: " + (member.BackgroundId.Length == 0 ? "not recorded in this save" : "not a base-game background")
                : $"Current background: {current.DisplayName} (skills: {current.SkillText})";
            string? blocked = BackgroundCatalog.BlockReason(member.BackgroundRole, member.DisplayName);
            if (blocked == null && !member.CanChangeBackground)
                blocked = $"{member.DisplayName}'s own id could not be found in this save, so the background cannot be changed.";
            if (blocked != null)
            {
                BackgroundBox.ItemsSource = current == null ? new List<string>() : new List<string> { current.DisplayName };
                BackgroundBox.SelectedIndex = current == null ? -1 : 0;
                BackgroundBox.IsEnabled = false;
                BackgroundHint.Text = blocked;
                return;
            }
            var names = ChoosableBackgrounds.Select(b => b.DisplayName).ToList();
            BackgroundBox.ItemsSource = names;
            var shown = BackgroundCatalog.Find(edit?.NewBackground) ?? current;
            BackgroundBox.SelectedIndex = shown == null ? -1 : names.IndexOf(shown.DisplayName);
            BackgroundBox.IsEnabled = true;
            BackgroundHint.Text = "Changing the background swaps its two skills, its story tag and its Inspiration goals together. You confirm it with a warning when you save. The Skills tab shows the new background's skills as soon as you pick one."
                + (member.BackgroundRole == BackgroundRole.Origin
                    ? $" {member.DisplayName} is an origin character: their own story scenes were written for their usual background."
                    : "");
        }
        finally
        {
            _showingBackground = false;
        }
    }

    /// <summary>The id of the background chosen on the Background card, or null when it is unchanged.</summary>
    private string? SelectedBackgroundChange()
    {
        if (_selected == null || !BackgroundBox.IsEnabled || BackgroundBox.SelectedItem is not string name) return null;
        var chosen = BackgroundCatalog.Find(name);
        if (chosen == null || chosen.Id.Equals(_selected.BackgroundId, StringComparison.OrdinalIgnoreCase)) return null;
        return chosen.Id;
    }

    private async void OnSaveCopy(object? sender, RoutedEventArgs e)
    {
        if (_loaded == null || !SaveButton.IsEnabled) return;
        if (_selected != null && !TryKeepChanges())
            return;

        foreach (var pair in _pendingAdds)
        {
            var edit = _pending.Values.FirstOrDefault(c => c.EntityId == pair.Key);
            if (edit == null)
            {
                edit = new CharacterEdit { EntityId = pair.Key };
                _pending[pair.Key] = edit;
            }
            edit.AddedItems = pair.Value.ToList();
            edit.EquipKeepTemplates = _equipKeep.TryGetValue(pair.Key, out var keep) ? keep.ToList() : new List<string>();
        }
        foreach (var pair in _pendingSkills.Where(p => p.Value.Count > 0))
        {
            var edit = _pending.Values.FirstOrDefault(c => c.EntityId == pair.Key);
            if (edit == null)
            {
                edit = new CharacterEdit { EntityId = pair.Key };
                _pending[pair.Key] = edit;
            }
            edit.SkillChanges = SkillChangeList(pair.Value);
        }
        if (!TryKeepPartyChanges())
        {
            SaveButton.IsEnabled = true;
            EditorPanel.IsEnabled = _selected != null;
            return;
        }
        var storyWarnings = new List<string>();
        foreach (var edit in _pending.Values)
        {
            var stored = _loaded?.Characters.FirstOrDefault(c => c.EntityId == edit.EntityId)?.StoryTags ?? new List<string>();
            foreach (var warning in TagCatalog.StoryWarnings(edit.AddedTags, edit.RemovedTags, stored))
                if (!storyWarnings.Contains(warning)) storyWarnings.Add(warning);
        }
        foreach (var edit in _pending.Values) edit.ConfirmStoryTags = false;
        var racialWarnings = new List<string>();
        foreach (var edit in _pending.Values)
        {
            edit.ConfirmRacialTraits = false;
            if (!edit.AddedPassives.Any(p => RacialTraitCatalog.FindPassive(p) != null)) continue;
            var member = _loaded?.Characters.FirstOrDefault(c => c.EntityId == edit.EntityId);
            if (member == null) continue;
            try
            {
                foreach (var w in SaveService.CheckRacialTraits(member, edit.AddedPassives, edit.RemovedPassives, NameCatalog))
                    if (!racialWarnings.Contains(w)) racialWarnings.Add(w);
            }
            catch (Exception ex)
            {
                StatusText.Text = "Nothing was saved. " + ex.Message;
                SaveButton.IsEnabled = true;
                EditorPanel.IsEnabled = _selected != null;
                return;
            }
        }
        if (racialWarnings.Count > 0)
        {
            bool confirmedRacial = await new ConfirmStoryTagsWindow(racialWarnings, "Racial traits",
                "These racial traits will be added. The characters keep their own race and looks. Your original save is never changed.")
                .ShowDialog<bool>(this);
            if (!confirmedRacial)
            {
                StatusText.Text = "Nothing was saved. Racial traits need Save anyway in the confirmation window, or remove them from the queue.";
                SaveButton.IsEnabled = true;
                EditorPanel.IsEnabled = _selected != null;
                return;
            }
            foreach (var edit in _pending.Values)
                if (edit.AddedPassives.Any(p => RacialTraitCatalog.FindPassive(p) != null)) edit.ConfirmRacialTraits = true;
        }
        if (storyWarnings.Count > 0)
        {
            bool confirmed = await new ConfirmStoryTagsWindow(storyWarnings).ShowDialog<bool>(this);
            if (!confirmed)
            {
                StatusText.Text = "Nothing was saved. Story tag changes need Save anyway in the confirmation window.";
                SaveButton.IsEnabled = true;
                EditorPanel.IsEnabled = _selected != null;
                return;
            }
            foreach (var edit in _pending.Values) edit.ConfirmStoryTags = true;
        }
        var backgroundWarnings = new List<string>();
        foreach (var edit in _pending.Values)
        {
            edit.ConfirmBackgroundChange = false;
            if (edit.NewBackground == null) continue;
            var member = _loaded?.Characters.FirstOrDefault(c => c.EntityId == edit.EntityId);
            var from = BackgroundCatalog.Find(member?.BackgroundId);
            var to = BackgroundCatalog.Find(edit.NewBackground);
            if (member == null || from == null || to == null) continue;
            backgroundWarnings.AddRange(BackgroundCatalog.Warnings(member.DisplayName, member.BackgroundRole, from, to));
            backgroundWarnings.AddRange(SaveService.BackgroundSkillNotes(member, edit));
        }
        if (backgroundWarnings.Count > 0)
        {
            bool go = await new ConfirmStoryTagsWindow(backgroundWarnings, "Change background",
                "Changing a background changes the character's two background skills, the story tag dialogue checks, and which Inspiration goals they can complete. The editor changes all of these together in the new copy. Your original save is never changed.")
                .ShowDialog<bool>(this);
            if (!go)
            {
                StatusText.Text = "Nothing was saved. A background change needs Save anyway in the confirmation window.";
                SaveButton.IsEnabled = true;
                EditorPanel.IsEnabled = _selected != null;
                return;
            }
            foreach (var edit in _pending.Values)
                if (edit.NewBackground != null) edit.ConfirmBackgroundChange = true;
        }
        var equipWarnings = new List<string>();
        foreach (var edit in _pending.Values)
            if (edit.AddedItems != null && edit.AddedItems.Any(a => a.EquipGearSlot.Length > 0) && _equipWarnings.TryGetValue(edit.EntityId, out var ws))
                equipWarnings.AddRange(ws);
        if (equipWarnings.Count > 0)
        {
            bool go = await new ConfirmStoryTagsWindow(equipWarnings, "Proficiency warning",
                "Equip it for me will put on gear these characters are not proficient with. In the game that means disadvantage, and no spellcasting in armour or with a shield they are not proficient with. The editor only places the items; you can change them in the game. Your original save is never changed.")
                .ShowDialog<bool>(this);
            if (!go)
            {
                StatusText.Text = "Nothing was saved. The proficiency warning needs Save anyway, or remove the queued items.";
                SaveButton.IsEnabled = true;
                EditorPanel.IsEnabled = _selected != null;
                return;
            }
        }
        var skillLines = SkillConfirmLines(out var skillErrors);
        if (skillErrors.Count > 0)
        {
            StatusText.Text = "Nothing was saved. " + skillErrors[0];
            SaveButton.IsEnabled = true;
            EditorPanel.IsEnabled = _selected != null;
            return;
        }
        if (skillLines.Count > 0)
        {
            bool go = await new ConfirmStoryTagsWindow(skillLines, "Skill changes",
                "These skill picks will be changed in the new copy, in both places the game records them. The in-game sheet and rolls should show them after loading. Your original save is never changed.")
                .ShowDialog<bool>(this);
            if (!go)
            {
                StatusText.Text = "Nothing was saved. Skill changes need Save anyway in the confirmation window.";
                SaveButton.IsEnabled = true;
                EditorPanel.IsEnabled = _selected != null;
                return;
            }
        }
        var levelUpLines = LevelUpWarnings();
        if (levelUpLines.Count > 0)
        {
            bool go = await new ConfirmStoryTagsWindow(levelUpLines, "Level-up choices",
                "The editor will take these levels for you instead of the game's level-up screen:")
                .ShowDialog<bool>(this);
            if (!go)
            {
                StatusText.Text = "Nothing was saved. Queued level-ups need Save anyway, or remove them.";
                SaveButton.IsEnabled = true;
                EditorPanel.IsEnabled = _selected != null;
                return;
            }
        }
        var request = new SaveEditRequest
        {
            Characters = _pending.Values.ToList(),
            Inspiration = _pendingInspiration,
            Tadpoles = _pendingTadpoles,
            HonourRuleset = _pendingHonour,
            Difficulty = _pendingDifficulty,
            PlayHours = _pendingPlayHours,
            PlayMinutes = _pendingPlayMinutes,
            SyncHeader = _pendingSyncHeader,
            GameFolder = _gameFolder
        };
        string sourcePath = _loaded.SourcePath;
        SaveButton.IsEnabled = false;
        EditorPanel.IsEnabled = false;
        SaveProgress.IsVisible = true;
        StatusText.Text = "Saving a new copy. The window stays usable while this finishes.";
        var progress = new Progress<string>(message => StatusText.Text = message);
        try
        {
            var result = await Task.Run(() => _service.Export(sourcePath, request, progress: progress));
            var message =
                "Done. Your original save was not changed. A backup is in " + result.BackupFolder +
                ". The new save is called \"" + result.NewSaveName + "\" and should appear in the game's Load menu. " +
                "If Steam Cloud is on, it may copy this new save too.";
            if (result.SkippedItems.Count > 0)
                message = RefusedItems.Summary(result) + " " + message;
            if (result.EquipReport.Count > 0)
                message += " Equip it for me: " + result.ItemsEquipped + " item(s) put on and checked in the new save. " + string.Join(" ", result.EquipReport);
            RefreshSaves(message);
            if (result.SkippedItems.Count > 0)
                await new RefusedItemsWindow(result).ShowDialog(this);
        }
        catch (Exception ex)
        {
            StatusText.Text = "Nothing was written to your original save. " + ex.Message;
        }
        finally
        {
            SaveProgress.IsVisible = false;
            SaveButton.IsEnabled = _loaded != null;
            EditorPanel.IsEnabled = _selected != null;
        }
    }

    private void ShowParty()
    {
        if (_loaded == null)
        {
            PartyPanel.IsEnabled = false;
            return;
        }
        PartyPanel.IsEnabled = true;
        PartyGoldText.Text = "Party gold: " + _loaded.PartyGold.ToString("N0") + ". Change a character's gold on this tab to change that total.";
        InspirationBox.Text = (_pendingInspiration ?? _loaded.Inspiration).ToString();
        InspirationBox.IsEnabled = _loaded.CanEditInspiration;
        TadpoleBox.Text = (_pendingTadpoles ?? _loaded.Tadpoles).ToString();
        TadpoleBox.IsEnabled = _loaded.CanEditTadpoles;
        PartyResourceHint.Text = _loaded.CanEditInspiration
            ? "Inspiration is capped at 4. Unspent Illithid Tadpoles are the party's Tadpole Power Points. A save that has not earned either one yet stores 0, and setting a value adds that party record."
            : "This save has no party action resources, so Inspiration and Illithid Tadpoles cannot be changed.";
        DifficultyBox.ItemsSource = new[] { "Balanced", "Tactician" };
        string difficulty = _pendingDifficulty ?? FriendlyDifficultyChoice(_loaded.Campaign.DifficultyLabel);
        DifficultyBox.SelectedItem = difficulty is "Balanced" or "Tactician" ? difficulty : null;
        DifficultyBox.IsEnabled = _loaded.Campaign.CanEditRuleset;
        HonourBox.IsChecked = _pendingHonour ?? _loaded.Campaign.HonourRuleset;
        HonourBox.IsEnabled = _loaded.Campaign.CanEditRuleset;
        DifficultyHint.Text = _loaded.Campaign.CanEditRuleset
            ? CampaignRules.FriendlyDifficulty(_loaded.Campaign) + ". Custom difficulty modifier values were empty on the inspected saves, so those options are shown only when a save already stores them, and they are not rewritten."
            : CampaignRules.FriendlyDifficulty(_loaded.Campaign) + ". This save's difficulty rules are not one of the verified Patch 8 pairs, so they are left unchanged.";
        if (_loaded.Campaign.HasCustomValues)
            DifficultyHint.Text += " This save stores custom difficulty values, and those values are left as they are.";
        ShowHeader();
        RefreshPendingSummary();
    }

    private void ShowHeader()
    {
        if (_loaded == null) return;
        var header = _loaded.Header;
        uint? seconds = header.PlaySeconds;
        HeaderText.Text = "Playtime: " + SaveHeader.FormatPlaytime(seconds)
            + ". The save name can keep an older playtime from when that slot was first named.";
        if (header.Issues.Count == 0)
            HeaderText.Text += " The save header matches.";
        else
            HeaderText.Text += " " + string.Join(" ", header.Issues.Select(issue => issue.Message));
        int hours = _pendingPlayHours ?? (int)((seconds ?? 0) / 3600);
        int minutes = _pendingPlayMinutes ?? (int)(((seconds ?? 0) % 3600) / 60);
        if (header.PlaytimeOverflow && _pendingPlayHours == null)
        {
            hours = 0;
            minutes = 0;
        }
        _shownPlayHours = hours;
        _shownPlayMinutes = minutes;
        PlayHoursBox.Text = hours.ToString();
        PlayMinutesBox.Text = minutes.ToString();
        PlayHoursBox.IsEnabled = header.TimeStamp != null && header.CurrentGameTime != null;
        PlayMinutesBox.IsEnabled = PlayHoursBox.IsEnabled;
        HeaderHint.Text = "Repair writes the hours and minutes into both playtime fields, and copies mismatched summary labels from the save header. Nothing is written until Save Edited Copy.";
    }

    private void OnRepairHeader(object? sender, RoutedEventArgs e)
    {
        if (_loaded == null) return;
        try
        {
            int hours = ReadInt(PlayHoursBox.Text, "Playtime hours");
            int minutes = ReadInt(PlayMinutesBox.Text, "Playtime minutes");
            if (hours < 0 || hours > 9999 || minutes < 0 || minutes > 59)
                throw new InvalidOperationException("Playtime must be 0 to 9999 hours and 0 to 59 minutes.");
            if (_loaded.Header.TimeStamp == null || _loaded.Header.CurrentGameTime == null)
                throw new InvalidOperationException("This save has no verified playtime field, so playtime was left unchanged.");
            _pendingPlayHours = hours;
            _pendingPlayMinutes = minutes;
            _pendingSyncHeader = _loaded.Header.Issues.Any(issue => issue.CanSync);
            _shownPlayHours = hours;
            _shownPlayMinutes = minutes;
            StatusText.Text = "The save header repair is ready. It is not written until you choose Save Edited Copy.";
            RefreshPendingSummary();
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
        }
    }

    private void ShowSpells(PartyMember member)
    {
        _spellRows = member.KnownSpells.Select(spell =>
            spell.Name + (spell.Prepared ? " (prepared)" : "")).ToList();
        ApplySpellFilter();
        SpellHint.Text = string.IsNullOrWhiteSpace(member.SpellNote)
            ? member.KnownSpells.Count + " known spells and actions. Names are the stored spell names in spaced words. Adding or removing a known spell is refused, because each spell record points at character-specific side records whose layout is not fully verified."
            : member.SpellNote;
    }

    private void ShowPassives(PartyMember member)
    {
        PassivePanel.Children.Clear();
        PassivePanel.Children.Add(new TextBlock
        {
            Text = "Editable script passives",
            FontWeight = Avalonia.Media.FontWeight.Bold,
            Margin = new Avalonia.Thickness(0, 0, 0, 4)
        });
        var removed = _pendingPassiveRemoves.GetValueOrDefault(member.EntityId) ?? new List<string>();
        var added = _pendingPassiveAdds.GetValueOrDefault(member.EntityId) ?? new List<string>();
        foreach (var passive in member.ScriptPassives)
        {
            if (removed.Contains(passive, StringComparer.OrdinalIgnoreCase)) continue;
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Avalonia.Thickness(0, 0, 0, 4) };
            row.Children.Add(new TextBlock
            {
                Text = PassiveNames.Display(passive),
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                TextWrapping = Avalonia.Media.TextWrapping.Wrap
            });
            var button = new Button { Content = "Remove", Tag = passive };
            button.Click += OnRemovePassive;
            Grid.SetColumn(button, 1);
            row.Children.Add(button);
            PassivePanel.Children.Add(row);
        }
        foreach (var passive in added)
        {
            var pendingRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Avalonia.Thickness(0, 2, 0, 2) };
            pendingRow.Children.Add(new TextBlock
            {
                Text = PassiveNames.Display(passive) + (RacialTraitCatalog.IsRacialPassive(passive) ? " (racial trait)" : "") + " will be added.",
                Foreground = Avalonia.Media.Brushes.DimGray,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
            });
            var undo = new Button { Content = "Undo", Tag = passive, Margin = new Avalonia.Thickness(8, 0, 0, 0) };
            undo.Click += OnUndoPassiveAdd;
            Grid.SetColumn(undo, 1);
            pendingRow.Children.Add(undo);
            PassivePanel.Children.Add(pendingRow);
        }
        if (member.ScriptPassives.Count == 0 && added.Count == 0)
            PassivePanel.Children.Add(new TextBlock { Text = "No script passives are stored for this character.", Foreground = Avalonia.Media.Brushes.DimGray });
        foreach (var toggled in member.ToggledPassives)
        {
            PassivePanel.Children.Add(new TextBlock
            {
                Text = toggled.Name + (toggled.Enabled ? " is on." : " is off."),
                FontSize = 12,
                Foreground = Avalonia.Media.Brushes.DimGray
            });
        }
        PassivePanel.Children.Add(new TextBlock
        {
            Text = "Read-only story buffs",
            FontWeight = Avalonia.Media.FontWeight.Bold,
            Margin = new Avalonia.Thickness(0, 8, 0, 4)
        });
        foreach (var story in PassiveNames.Story)
        {
            bool present = member.ScriptPassives.Any(id => id.Equals(story.Id, StringComparison.OrdinalIgnoreCase));
            string state = present
                ? "stored as a script passive."
                : story.Storage == "script"
                    ? "not stored as a script passive on this character."
                    : "not stored as a script passive. " + story.Description + " It is left unchanged.";
            PassivePanel.Children.Add(new TextBlock
            {
                Text = story.Name + ": " + state,
                FontSize = 12,
                TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                Foreground = Avalonia.Media.Brushes.DimGray
            });
        }
        PassiveHint.Text = "Script passives can be added only when that passive is already stored on someone in this save. Story buffs that need a status, tag, ability change, or quest flag are shown and left unchanged.";
    }

    private sealed record TagChoice(CharacterTag Tag)
    {
        public override string ToString() => TagCatalog.Readable(Tag.DisplayName) + " (" + Tag.Name + ")";
    }

    private static TextBlock TagText(string text, bool secondary = false)
    {
        var block = new TextBlock
        {
            Text = text,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            TextWrapping = Avalonia.Media.TextWrapping.Wrap
        };
        if (secondary) block.Classes.Add("secondary");
        else block[!TextBlock.ForegroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("PrimaryTextBrush");
        return block;
    }

    private static Grid TagRow(Control left, Control? right)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Avalonia.Thickness(0, 0, 0, 4) };
        row.Children.Add(left);
        if (right != null)
        {
            Grid.SetColumn(right, 1);
            row.Children.Add(right);
        }
        return row;
    }

    /// <summary>Lists every tag in the selected character's saved story tag list, with Remove or Undo.</summary>
    private void ShowTags(PartyMember member)
    {
        string identity = string.Join(" ", new[] { member.Race, member.ClassName, member.Subclass }.Where(s => !string.IsNullOrWhiteSpace(s)));
        TagsCharacterTitle.Text = "Editing tags for " + member.DisplayName + "  ·  " + member.Role + (identity.Length == 0 ? "" : "  ·  " + identity);
        TagPanel.Children.Clear();
        var removed = _pendingTagRemoves.GetValueOrDefault(member.EntityId) ?? new List<string>();
        var added = _pendingTagAdds.GetValueOrDefault(member.EntityId) ?? new List<string>();
        if (!member.CanEditTags)
            TagPanel.Children.Add(TagText("This character has no readable story tag list in this save.", true));
        foreach (var id in member.StoryTags)
        {
            var stored = TagCatalog.StoredTag(id);
            bool pendingRemoval = removed.Any(n => TagCatalog.ResolveRemovable(n, member.StoryTags).Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            string label = TagCatalog.Display(id);
            string? game = TagCatalog.GameName(id);
            if (game != null && TagCatalog.FindAddable(id) == null) label += "  (" + game + ")";
            if (stored.Group == TagGroup.Story && TagCatalog.FindAddable(id) != null) label += "  (story tag)";
            var text = new StackPanel { VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
            var name = TagText(label + (pendingRemoval ? "  -  will be removed" : ""));
            if (pendingRemoval) name.TextDecorations = Avalonia.Media.TextDecorations.Strikethrough;
            text.Children.Add(name);
            // One note per tag: origin and background tags say where they came from, other tags the
            // editor cannot add say the game set them, and tags the editor can add say "(story tag)".
            string? note = TagNote(stored);
            if (note != null) text.Children.Add(TagText(note, true));
            Button button;
            if (pendingRemoval)
            {
                button = new Button { Content = "Undo", Tag = id };
                button.Click += OnUndoTagRemoval;
            }
            else
            {
                button = new Button { Content = "Remove", Tag = id };
                button.Click += OnRemoveTag;
            }
            button.IsEnabled = member.CanEditTags;
            TagPanel.Children.Add(TagRow(text, button));
        }
        foreach (var addedName in added)
        {
            var undo = new Button { Content = "Undo", Tag = addedName };
            undo.Click += OnUndoTagAddition;
            TagPanel.Children.Add(TagRow(TagText(TagCatalog.Readable(TagCatalog.Resolve(addedName).DisplayName) + " will be added.", true), undo));
        }
        if (member.CanEditTags && member.StoryTags.Count == 0 && added.Count == 0)
            TagPanel.Children.Add(TagText("No story tags are stored for this character.", true));
        if (SafeTagBox.ItemCount == 0)
        {
            SafeTagBox.ItemsSource = TagCatalog.Addable.Select(t => new TagChoice(t)).ToList();
            FillStoryTags("");
        }
        TagHint.Text = "These are the tags saved in this character's story tag list, including tags the game added itself. Remove takes a tag off in a new copy of the save; Undo takes back a change you have not saved yet. Class, race and origin tags that the game rebuilds from character data are kept in other parts of the save and are not in this list, so they cannot be removed here. In the game, Faithwarden, Druid and Pet Pal added this way were kept after loading and saving.";
    }

    /// <summary>Note shown under a stored tag that the editor cannot add.</summary>
    internal const string GameSetNote = "Set by the game itself; removing it can break things";

    /// <summary>
    /// Background and origin (REALLY_) tags are written into the saved list at game start.
    /// Nothing found shows the game putting them back on load, so they can be removed;
    /// the note says where they came from without claiming they return.
    /// </summary>
    internal static string? TagNote(CharacterTag stored)
    {
        string? game = TagCatalog.GameName(stored.Id);
        if (game != null && game.StartsWith("REALLY_", StringComparison.Ordinal) && stored.DisplayName.StartsWith("Origin:", StringComparison.Ordinal))
            return "Set by the game at the start from this character's origin; removing it can break things.";
        if (stored.DisplayName.StartsWith("Background:", StringComparison.Ordinal) || game == "ACOLYTE")
            return "Set by the game at the start from this character's background; removing it can break things.";
        // Tags the editor would not let you add were put there by the game itself.
        if (TagCatalog.FindAddable(stored.Id) == null) return GameSetNote;
        return null;
    }

    private void FillStoryTags(string search)
    {
        string wanted = (search ?? "").Trim();
        var matches = TagCatalog.Story
            .Where(t => wanted.Length == 0
                || TagCatalog.Readable(t.DisplayName).Contains(wanted, StringComparison.OrdinalIgnoreCase)
                || t.DisplayName.Contains(wanted, StringComparison.OrdinalIgnoreCase)
                || t.Name.Contains(wanted, StringComparison.OrdinalIgnoreCase))
            .OrderBy(t => TagCatalog.Readable(t.DisplayName), StringComparer.OrdinalIgnoreCase)
            .Select(t => new TagChoice(t))
            .ToList();
        StoryTagBox.ItemsSource = matches;
        StoryTagCountText.Text = wanted.Length == 0
            ? matches.Count + " story tags."
            : matches.Count + " of " + TagCatalog.Story.Length + " story tags match.";
        if (matches.Count == 0) StoryTagWarningBox.IsVisible = false;
    }

    private void OnStoryTagSearchChanged(object? sender, TextChangedEventArgs e) => FillStoryTags(StoryTagSearchBox.Text ?? "");

    private void OnTagChoiceChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox box || box.SelectedItem is not TagChoice choice) return;
        if (choice.Tag.Group == TagGroup.Story)
        {
            StoryTagWarningText.Text = "Warning: " + TagCatalog.Readable(choice.Tag.DisplayName) + " (" + choice.Tag.Name + "): " + choice.Tag.Description
                + " Saving this change will ask you to confirm.";
            StoryTagWarningBox.IsVisible = true;
        }
        else
        {
            SafeTagNote.Text = choice.Tag.Description;
        }
    }

    private void OnAddSafeTag(object? sender, RoutedEventArgs e) => AddTag(SafeTagBox.SelectedItem as TagChoice);

    private void OnAddStoryTag(object? sender, RoutedEventArgs e) => AddTag(StoryTagBox.SelectedItem as TagChoice);

    private void AddTag(TagChoice? choice)
    {
        if (_selected == null) return;
        if (choice == null) { StatusText.Text = "Choose a tag first."; return; }
        try
        {
            var tag = choice.Tag;
            if (!_selected.CanEditTags)
                throw new InvalidOperationException(_selected.DisplayName + " has no readable story tag list in this save.");
            bool pendingRemove = _pendingTagRemoves.GetValueOrDefault(_selected.EntityId)?.Contains(tag.Name, StringComparer.OrdinalIgnoreCase) ?? false;
            if (pendingRemove)
                _pendingTagRemoves[_selected.EntityId].RemoveAll(n => n.Equals(tag.Name, StringComparison.OrdinalIgnoreCase));
            else
            {
                if (_selected.StoryTags.Contains(tag.Id, StringComparer.OrdinalIgnoreCase))
                    throw new InvalidOperationException(_selected.DisplayName + " already has " + TagCatalog.Readable(tag.DisplayName) + ".");
                if (!_pendingTagAdds.TryGetValue(_selected.EntityId, out var adds))
                    _pendingTagAdds[_selected.EntityId] = adds = new List<string>();
                if (!adds.Contains(tag.Name, StringComparer.OrdinalIgnoreCase)) adds.Add(tag.Name);
            }
            ShowTags(_selected);
            StatusText.Text = TagCatalog.Readable(tag.DisplayName) + " is ready to add. Choose Keep these changes, then Save Edited Copy." + (tag.Group == TagGroup.Story ? " This is a story tag, so saving will ask you to confirm." : "");
            RefreshPendingSummary();
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
        }
    }

    private void OnRemoveTag(object? sender, RoutedEventArgs e)
    {
        if (_selected == null || sender is not Button button || button.Tag is not string id) return;
        if (!_pendingTagRemoves.TryGetValue(_selected.EntityId, out var removed))
            _pendingTagRemoves[_selected.EntityId] = removed = new List<string>();
        if (!removed.Contains(id, StringComparer.OrdinalIgnoreCase)) removed.Add(id);
        ShowTags(_selected);
        var stored = TagCatalog.StoredTag(id);
        StatusText.Text = TagCatalog.Display(id) + " is ready to remove. Choose Keep these changes, then Save Edited Copy."
            + (stored.Group == TagGroup.Story ? " This removal can affect quests, so saving will ask you to confirm." : "");
        RefreshPendingSummary();
    }

    private void OnUndoTagRemoval(object? sender, RoutedEventArgs e)
    {
        if (_selected == null || sender is not Button button || button.Tag is not string id) return;
        if (_pendingTagRemoves.TryGetValue(_selected.EntityId, out var removed))
            removed.RemoveAll(n => TagCatalog.ResolveRemovable(n, _selected.StoryTags).Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        ShowTags(_selected);
        StatusText.Text = "The removal of " + TagCatalog.Display(id) + " was undone.";
        RefreshPendingSummary();
    }

    private void OnUndoTagAddition(object? sender, RoutedEventArgs e)
    {
        if (_selected == null || sender is not Button button || button.Tag is not string name) return;
        _pendingTagAdds.GetValueOrDefault(_selected.EntityId)?.RemoveAll(n => n.Equals(name, StringComparison.OrdinalIgnoreCase));
        ShowTags(_selected);
        StatusText.Text = "The addition of " + TagCatalog.Readable(TagCatalog.Resolve(name).DisplayName) + " was undone.";
        RefreshPendingSummary();
    }
    private void OnAddSpell(object? sender, RoutedEventArgs e) => RefuseSpellEdit();

    private void OnRemoveSpell(object? sender, RoutedEventArgs e) => RefuseSpellEdit();

    private bool _racialGroupsFilled;

    private void ShowRacialTraits(PartyMember member)
    {
        if (!_racialGroupsFilled)
        {
            _racialGroupsFilled = true;
            RacialGroupBox.ItemsSource = RacialTraitCatalog.GroupOrder.Where(g => RacialTraitCatalog.All.Any(t => t.Group == g)).ToList();
        }
        var race = SaveService.RaceOf(member);
        RacialHint.Text = member.DisplayName + " is " + race.Display + ". Racial traits are added the same way the game stores a console-granted passive: the character's race, looks and dialogue stay the same. "
            + "A trait their own race gives can't be added again or removed. Racial spells and racial skill, speed or hit-point bonuses are shown for reference and can't be added. Added traits appear under Passives and story buffs, where they can be removed again.";
        if (RacialGroupBox.SelectedItem == null) RacialGroupBox.SelectedIndex = 0;
        else FillRacialPanel(member);
    }

    private void OnRacialGroupChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_selected != null) FillRacialPanel(_selected);
    }

    private void FillRacialPanel(PartyMember member)
    {
        RacialPanel.Children.Clear();
        if (RacialGroupBox.SelectedItem is not string group) return;
        var catalog = NameCatalog;
        var race = SaveService.RaceOf(member);
        var removed = _pendingPassiveRemoves.GetValueOrDefault(member.EntityId) ?? new List<string>();
        var added = _pendingPassiveAdds.GetValueOrDefault(member.EntityId) ?? new List<string>();
        var stored = member.ScriptPassives.Where(p => !removed.Contains(p, StringComparer.OrdinalIgnoreCase)).ToList();
        foreach (var trait in RacialTraitCatalog.All.Where(t => t.Group == group))
        {
            string name = RacialTraitCatalog.DisplayName(trait, catalog);
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Avalonia.Thickness(0, 2, 0, 2) };
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = name + (trait.Kind == RacialTraitKind.Spell ? " (racial spell)" : trait.Kind == RacialTraitKind.Feature ? " (race feature)" : ""), FontWeight = Avalonia.Media.FontWeight.SemiBold, TextWrapping = Avalonia.Media.TextWrapping.Wrap });
            text.Children.Add(new TextBlock { Text = trait.GivenTo + ". " + trait.Description, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Foreground = Avalonia.Media.Brushes.DimGray, FontSize = 12 });
            string reason;
            bool pending = trait.Kind == RacialTraitKind.Passive && added.Contains(trait.Id, StringComparer.OrdinalIgnoreCase);
            if (pending) reason = "";
            else if (!trait.CanAdd) reason = trait.RefuseReason;
            else reason = RacialTraitCatalog.Check(trait, member.DisplayName, race, stored, added, catalog).Refuse;
            if (reason.Length > 0)
                text.Children.Add(new TextBlock { Name = "RacialRefuse", Text = reason, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Foreground = Avalonia.Media.Brushes.DarkOrange, FontSize = 12 });
            row.Children.Add(text);
            var button = new Button
            {
                Content = pending ? "Queued" : "Add",
                IsEnabled = !pending && reason.Length == 0 && member.CanAddBonusFeats,
                Tag = trait.Id,
                Margin = new Avalonia.Thickness(8, 0, 0, 0),
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top
            };
            if (trait.Kind == RacialTraitKind.Passive) button.Click += OnAddRacialTrait;
            else button.IsVisible = false;
            Grid.SetColumn(button, 1);
            row.Children.Add(button);
            RacialPanel.Children.Add(row);
        }
    }

    private void OnAddRacialTrait(object? sender, RoutedEventArgs e)
    {
        if (_loaded == null || _selected == null || sender is not Button { Tag: string id }) return;
        try
        {
            var trait = RacialTraitCatalog.FindPassive(id) ?? throw new InvalidOperationException("That racial trait is not known.");
            if (!_pendingPassiveAdds.TryGetValue(_selected.EntityId, out var adds))
            {
                adds = new List<string>();
                _pendingPassiveAdds[_selected.EntityId] = adds;
            }
            var removed = _pendingPassiveRemoves.GetValueOrDefault(_selected.EntityId) ?? new List<string>();
            var stored = _selected.ScriptPassives.Where(p => !removed.Contains(p, StringComparer.OrdinalIgnoreCase)).ToList();
            var (refuse, _) = RacialTraitCatalog.Check(trait, _selected.DisplayName, SaveService.RaceOf(_selected), stored, adds, NameCatalog);
            if (refuse.Length > 0) throw new InvalidOperationException(refuse);
            if (!adds.Contains(trait.Id, StringComparer.OrdinalIgnoreCase)) adds.Add(trait.Id);
            ShowPassives(_selected);
            ShowSkills(_selected);
            FillRacialPanel(_selected);
            StatusText.Text = RacialTraitCatalog.DisplayName(trait, NameCatalog) + " is ready to add. You'll see what it does and confirm when you save. Choose Keep these changes, then Save Edited Copy.";
            RefreshPendingSummary();
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
        }
    }

    private void RefuseSpellEdit()
    {
        try { SpellBookStore.RefuseEdit(); }
        catch (Exception ex) { StatusText.Text = ex.Message; }
    }

    private void OnAddPassive(object? sender, RoutedEventArgs e)
    {
        if (_loaded == null || _selected == null) return;
        try
        {
            string id = SaveService.ResolveScriptPassive(_loaded, PassiveNameBox.Text ?? "");
            if (_selected.ScriptPassives.Contains(id, StringComparer.OrdinalIgnoreCase)
                && !(_pendingPassiveRemoves.GetValueOrDefault(_selected.EntityId)?.Contains(id, StringComparer.OrdinalIgnoreCase) ?? false))
                throw new InvalidOperationException(_selected.DisplayName + " already has " + PassiveNames.Display(id) + ".");
            if (!_pendingPassiveAdds.TryGetValue(_selected.EntityId, out var adds))
            {
                adds = new List<string>();
                _pendingPassiveAdds[_selected.EntityId] = adds;
            }
            if (!adds.Contains(id, StringComparer.OrdinalIgnoreCase)) adds.Add(id);
            _pendingPassiveRemoves.GetValueOrDefault(_selected.EntityId)?.RemoveAll(name => name.Equals(id, StringComparison.OrdinalIgnoreCase));
            ShowPassives(_selected);
            ShowSkills(_selected);
            StatusText.Text = PassiveNames.Display(id) + " is ready to add. Choose Keep these changes, then Save Edited Copy.";
            RefreshPendingSummary();
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
        }
    }

    private void OnUndoPassiveAdd(object? sender, RoutedEventArgs e)
    {
        if (_selected == null || sender is not Button { Tag: string passive }) return;
        _pendingPassiveAdds.GetValueOrDefault(_selected.EntityId)?.RemoveAll(name => name.Equals(passive, StringComparison.OrdinalIgnoreCase));
        ShowPassives(_selected);
        ShowSkills(_selected);
        FillRacialPanel(_selected);
        StatusText.Text = PassiveNames.Display(passive) + " is no longer queued.";
        RefreshPendingSummary();
    }

    private void OnRemovePassive(object? sender, RoutedEventArgs e)
    {
        if (_selected == null || sender is not Button button || button.Tag is not string passive) return;
        if (!_pendingPassiveRemoves.TryGetValue(_selected.EntityId, out var removed))
        {
            removed = new List<string>();
            _pendingPassiveRemoves[_selected.EntityId] = removed;
        }
        if (!removed.Contains(passive, StringComparer.OrdinalIgnoreCase)) removed.Add(passive);
        _pendingPassiveAdds.GetValueOrDefault(_selected.EntityId)?.RemoveAll(name => name.Equals(passive, StringComparison.OrdinalIgnoreCase));
        ShowPassives(_selected);
        ShowSkills(_selected);
        FillRacialPanel(_selected);
        StatusText.Text = PassiveNames.Display(passive) + " is ready to remove. Choose Keep these changes, then Save Edited Copy.";
        RefreshPendingSummary();
    }

    private static string FriendlyDifficultyChoice(string label) => label switch
    {
        "DifficultyMedium" => "Balanced",
        "DifficultyHard" => "Tactician",
        _ => label
    };

    private bool TryKeepPartyChanges()
    {
        if (_loaded == null) return false;
        try
        {
            if (_loaded.CanEditInspiration)
            {
                int inspiration = ReadInt(InspirationBox.Text, "Inspiration");
                if (inspiration < 0 || inspiration > 4)
                    throw new InvalidOperationException("Inspiration must be between 0 and 4.");
                _pendingInspiration = inspiration != _loaded.Inspiration ? inspiration : null;
            }
            if (_loaded.CanEditTadpoles)
            {
                int tadpoles = ReadInt(TadpoleBox.Text, "Unspent Illithid Tadpoles");
                if (tadpoles < 0 || tadpoles > 99)
                    throw new InvalidOperationException("Unspent Illithid Tadpoles must be between 0 and 99.");
                _pendingTadpoles = tadpoles != _loaded.Tadpoles ? tadpoles : null;
            }
            if (_loaded.Campaign.CanEditRuleset)
            {
                bool honour = HonourBox.IsChecked == true;
                _pendingHonour = honour != _loaded.Campaign.HonourRuleset ? honour : null;
                string? difficulty = DifficultyBox.SelectedItem as string;
                string current = FriendlyDifficultyChoice(_loaded.Campaign.DifficultyLabel);
                _pendingDifficulty = difficulty != null && difficulty != current ? difficulty : null;
            }
            if (_loaded.Header.TimeStamp != null && _loaded.Header.CurrentGameTime != null)
            {
                int hours = ReadInt(PlayHoursBox.Text, "Playtime hours");
                int minutes = ReadInt(PlayMinutesBox.Text, "Playtime minutes");
                if (hours < 0 || hours > 9999 || minutes < 0 || minutes > 59)
                    throw new InvalidOperationException("Playtime must be 0 to 9999 hours and 0 to 59 minutes.");
                if (hours != _shownPlayHours || minutes != _shownPlayMinutes)
                {
                    _pendingPlayHours = hours;
                    _pendingPlayMinutes = minutes;
                }
            }
            return true;
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
            return false;
        }
    }

    private async void OnRestoreHonour(object? sender, RoutedEventArgs e)
    {
        if (_loaded == null) return;
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Choose profile8.lsf",
                AllowMultiple = false,
                FileTypeFilter = new[] { new FilePickerFileType("BG3 profile") { Patterns = new[] { "profile8.lsf", "*.lsf" } } }
            });
            if (files.Count == 0) return;
            string? path = files[0].TryGetLocalPath();
            if (string.IsNullOrWhiteSpace(path))
                throw new InvalidOperationException("That profile file could not be opened.");
            string backup = HonourProfile.Restore(path, _loaded.Campaign.GameSessionId);
            StatusText.Text = "The failed Honour Mode flag was removed from profile8.lsf. A backup is at " + backup + ". The save file itself was not changed.";
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
        }
    }

    private void ShowResources(PartyMember member, CharacterEdit? edit)
    {
        ResourcePanel.Children.Clear();
        ResourceHint.Text = member.Resources.Count == 0
            ? "No spell slots or class resources were found for this character."
            : "Current and maximum counts are the values stored in the save. The game may restore a maximum from the class when the save loads. A slot level the save does not already have cannot be added. Spell slots are listed first, then class resources, then per-turn resources.";
        bool bottomHeading = false;
        foreach (var resource in ActionResourceNames.Sort(member.Resources, NameCatalog))
        {
            if (!bottomHeading && ActionResourceNames.IsBottomResource(resource.ResourceId, NameCatalog))
            {
                ResourcePanel.Children.Add(new TextBlock
                {
                    Text = "Per turn",
                    FontWeight = Avalonia.Media.FontWeight.Bold,
                    Margin = new Avalonia.Thickness(0, 8, 0, 4)
                });
                bottomHeading = true;
            }
            var pending = edit?.ResourceEdits.FirstOrDefault(r => r.ResourceId.Equals(resource.ResourceId, StringComparison.OrdinalIgnoreCase) && r.Level == resource.Level);
            string label = ActionResourceNames.Label(resource, NameCatalog);
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,70,70"), Margin = new Avalonia.Thickness(0, 0, 0, 4) };
            row.Children.Add(new TextBlock { Text = label, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, TextWrapping = Avalonia.Media.TextWrapping.Wrap });
            var current = new TextBox { Text = FormatCount(pending?.Current ?? resource.Current), Tag = resource.ResourceId + "|" + resource.Level + "|current", IsEnabled = member.CanEditResources };
            var max = new TextBox { Text = FormatCount(pending?.Max ?? resource.Max), Tag = resource.ResourceId + "|" + resource.Level + "|max", IsEnabled = member.CanEditResources };
            Grid.SetColumn(current, 1);
            Grid.SetColumn(max, 2);
            row.Children.Add(current);
            row.Children.Add(max);
            ResourcePanel.Children.Add(row);
        }
    }

    private void ShowFeats(PartyMember member)
    {
        FeatPanel.Children.Clear();
        FeatHint.Text = member.FeatNote;
        var owned = new HashSet<string>(member.Feats.Select(f => f.Id), StringComparer.OrdinalIgnoreCase);
        var bonusOwned = FeatNames.MatchBonusFeats(member.ScriptPassives, member.Feats, _featCatalog);
        var pending = _pendingFeats.GetValueOrDefault(member.EntityId) ?? _pending.GetValueOrDefault(member.EntityId)?.AddedFeats ?? new List<string>();
        var pendingBonus = _pendingBonusFeats.GetValueOrDefault(member.EntityId) ?? _pending.GetValueOrDefault(member.EntityId)?.AddedBonusFeats ?? new List<string>();
        if (_featCatalog == null)
        {
            if (member.Feats.Count == 0 && member.BonusFeats.Count == 0)
                FeatPanel.Children.Add(new TextBlock { Text = "No feats are recorded for this character.", Foreground = Avalonia.Media.Brushes.DimGray });
            foreach (var feat in member.Feats)
            {
                FeatPanel.Children.Add(new CheckBox
                {
                    Content = FeatNames.Display(feat, null) + " (level " + feat.CharacterLevel + ")",
                    IsChecked = true,
                    IsEnabled = false
                });
            }
            foreach (var feat in member.BonusFeats)
            {
                FeatPanel.Children.Add(new CheckBox
                {
                    Content = FeatNames.Display(feat, null) + " (bonus feat)",
                    IsChecked = true,
                    IsEnabled = false
                });
            }
            FeatHint.Text = member.FeatNote + " The full feat list loads from the game folder.";
            ApplyFeatFilter();
            return;
        }

        foreach (var feat in member.Feats)
        {
            FeatPanel.Children.Add(new CheckBox
            {
                Content = FeatNames.Display(feat, _featCatalog) + " (level " + feat.CharacterLevel + ")",
                IsChecked = true,
                IsEnabled = false
            });
        }
        foreach (var feat in bonusOwned)
        {
            FeatPanel.Children.Add(new CheckBox
            {
                Content = FeatNames.Display(feat, _featCatalog) + " (bonus feat)",
                IsChecked = true,
                IsEnabled = false
            });
        }

        FeatPanel.Children.Add(new TextBlock
        {
            Text = "Add into an empty feat choice",
            FontWeight = Avalonia.Media.FontWeight.Bold,
            Margin = new Avalonia.Thickness(0, 8, 0, 4)
        });
        foreach (var feat in _featCatalog.Feats)
        {
            bool has = owned.Contains(feat.Id) || bonusOwned.Any(bonus => bonus.Id.Equals(feat.Id, StringComparison.OrdinalIgnoreCase));
            bool chosen = pending.Any(id => SameFeat(id, feat));
            bool canAdd = member.CanEditFeats && member.FreeFeatSlots > pending.Count && feat.CanAdd && (!has || feat.CanTakeMultiple);
            string text = FeatNames.Display(feat.Id, _featCatalog);
            if (!string.IsNullOrWhiteSpace(feat.Description)) text += " — " + feat.Description;
            if (!feat.CanAdd) text += " (needs an extra choice)";
            var box = new CheckBox
            {
                Content = text,
                IsChecked = has || chosen,
                IsEnabled = !has && canAdd,
                Tag = feat.Id
            };
            box.IsCheckedChanged += (_, _) => RememberFeatTicks(member.EntityId);
            FeatPanel.Children.Add(box);
        }

        FeatPanel.Children.Add(new TextBlock
        {
            Text = "Add as bonus feat",
            FontWeight = Avalonia.Media.FontWeight.Bold,
            Margin = new Avalonia.Thickness(0, 8, 0, 4)
        });
        FeatPanel.Children.Add(new TextBlock
        {
            Text = "A bonus feat writes the feat's passive names, the same way the game stored Alert after a console grant. Feats that need an extra choice stay disabled.",
            FontSize = 12,
            Foreground = Avalonia.Media.Brushes.DimGray,
            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
            Margin = new Avalonia.Thickness(0, 0, 0, 4)
        });
        foreach (var feat in _featCatalog.Feats)
        {
            bool has = owned.Contains(feat.Id) || bonusOwned.Any(bonus => bonus.Id.Equals(feat.Id, StringComparison.OrdinalIgnoreCase));
            bool chosen = pendingBonus.Any(id => SameFeat(id, feat));
            bool canAdd = member.CanAddBonusFeats && feat.CanAddBonus && !has;
            string text = "Add " + FeatNames.Display(feat.Id, _featCatalog) + " as bonus feat";
            if (!feat.CanAdd) text += " (needs an extra choice)";
            else if (!feat.CanAddBonus) text += " (no passive to write)";
            var box = new CheckBox
            {
                Content = text,
                IsChecked = has || chosen,
                IsEnabled = canAdd,
                Tag = "bonus:" + feat.Id
            };
            box.IsCheckedChanged += (_, _) => RememberFeatTicks(member.EntityId);
            FeatPanel.Children.Add(box);
        }
        ApplyFeatFilter();
    }

    private static bool SameFeat(string id, GameFeat feat) =>
        id.Equals(feat.Id, StringComparison.OrdinalIgnoreCase)
        || id.Equals(feat.Name, StringComparison.OrdinalIgnoreCase)
        || id.Equals(feat.DisplayName, StringComparison.OrdinalIgnoreCase);

    private void RememberFeatTicks(string entityId)
    {
        var chosen = new List<string>();
        var bonus = new List<string>();
        foreach (var child in FeatPanel.Children)
        {
            if (child is not CheckBox box || !box.IsEnabled || box.IsChecked != true || box.Tag is not string id)
                continue;
            if (id.StartsWith("bonus:", StringComparison.Ordinal))
                bonus.Add(id["bonus:".Length..]);
            else
                chosen.Add(id);
        }
        if (chosen.Count == 0) _pendingFeats.Remove(entityId);
        else _pendingFeats[entityId] = chosen;
        if (bonus.Count == 0) _pendingBonusFeats.Remove(entityId);
        else _pendingBonusFeats[entityId] = bonus;
        RefreshPendingSummary();
    }

    private void ShowCarried(PartyMember member)
    {
        var rows = new List<string>();
        try
        {
            if (_loaded?.Globals != null && _loaded.CharacterData != null)
            {
                var blob = _loaded.CharacterData;
                foreach (var item in ItemAdder.ReadFactoryItems(_loaded.Globals))
                {
                    if (!blob.EntityIndex.TryGetValue(item.EntityId, out int entity)) continue;
                    if (!OwnsItem(blob, entity, member.EntityIndex)) continue;
                    if (item.IsGoldName()) continue;
                    // Real placement decides the label. A Wielded mark only records the last
                    // wearer of an item that is now carried in the bags.
                    string name = CarriedNames().Resolve(item.Template, item.Stats);
                    rows.Add(name + "  ·  " + ItemEquipper.PlacementLabel(blob, entity));
                }
                rows.Sort(StringComparer.OrdinalIgnoreCase);
            }
            else
            {
                rows.AddRange(member.CarriedItems.Select(stats => CarriedNames().Resolve(null, stats)));
            }
        }
        catch
        {
            rows.Clear();
            rows.AddRange(member.CarriedItems.Select(stats => CarriedNames().Resolve(null, stats)));
        }

        _carriedRows = rows;
        ApplyCarriedFilter();
        CarriedText.Text = rows.Count == 0
            ? "No carried items were found."
            : rows.Count + " equipped or carried items. Names are the readable item names, not identifiers.";
    }

    private static bool OwnsItem(NewAgeBlob blob, int itemEntity, int character)
    {
        int current = itemEntity;
        for (int depth = 0; depth < 8; depth++)
        {
            if (!blob.TryOwnerRow("game.inventory.v0.MemberComponent", current, out int memberRow))
                return false;
            ulong memberPtr = blob.ReadU64("game.inventory.v0.MemberComponent", memberRow, 0);
            int memberAt = blob.DataOffset(memberPtr);
            ulong inventoryPtr = BinaryUtil.U64(blob.Bytes, memberAt);
            int inventoryAt = blob.DataOffset(inventoryPtr);
            string inventoryId = new LarianGuid(blob.Bytes.AsSpan(inventoryAt, 16).ToArray()).ToText();
            if (!blob.EntityIndex.TryGetValue(inventoryId, out int inventory))
                return false;
            if (!blob.TryOwnerRow("game.inventory.v1.IsOwnedComponent", inventory, out int ownedRow))
                return false;
            ulong ownerPtr = blob.ReadU64("game.inventory.v1.IsOwnedComponent", ownedRow, 0);
            int ownerAt = blob.DataOffset(ownerPtr);
            string ownerId = new LarianGuid(blob.Bytes.AsSpan(ownerAt, 16).ToArray()).ToText();
            if (!blob.EntityIndex.TryGetValue(ownerId, out int owner))
                return false;
            if (owner == character) return true;
            current = owner;
        }
        return false;
    }

    private void RefreshPendingSummary()
    {
        var parts = new List<string>();
        if (_loaded == null)
        {
            PendingSummaryText.Text = EditorUiText.PendingSummary(parts);
            UpdatePendingChrome(parts);
            return;
        }

        foreach (var edit in _pending.Values)
        {
            string name = _loaded.Characters.FirstOrDefault(character => character.EntityId.Equals(edit.EntityId, StringComparison.OrdinalIgnoreCase))?.DisplayName ?? "Character";
            parts.Add(name);
        }
        int queuedAdds = _pendingAdds.Values.Sum(list => list.Count);
        if (queuedAdds > 0) parts.Add(queuedAdds + " item add(s)");
        int featAdds = _pendingFeats.Values.Sum(list => list.Count) + _pendingBonusFeats.Values.Sum(list => list.Count);
        if (featAdds > 0) parts.Add(featAdds + " feat change(s)");
        int passiveAdds = _pendingPassiveAdds.Values.Sum(list => list.Count) + _pendingPassiveRemoves.Values.Sum(list => list.Count);
        if (passiveAdds > 0) parts.Add(passiveAdds + " passive change(s)");
        int levelUpCount = _pendingLevelUps.Values.Sum(list => list.Count);
        if (levelUpCount > 0) parts.Add(levelUpCount + " level-up(s)");
        int tagChanges = _pendingTagAdds.Values.Sum(list => list.Count) + _pendingTagRemoves.Values.Sum(list => list.Count);
        if (tagChanges > 0) parts.Add(tagChanges + " tag change(s)");
        int skillChanges = _pendingSkills.Values.Sum(map => map.Count);
        if (skillChanges > 0) parts.Add(skillChanges + " skill change(s)");

        if (_loaded.CanEditInspiration && int.TryParse(InspirationBox.Text, out int inspiration) && inspiration != _loaded.Inspiration)
            parts.Add("Inspiration");
        if (_loaded.CanEditTadpoles && int.TryParse(TadpoleBox.Text, out int tadpoles) && tadpoles != _loaded.Tadpoles)
            parts.Add("Illithid Tadpoles");
        if (_loaded.Campaign.CanEditRuleset)
        {
            if ((HonourBox.IsChecked == true) != _loaded.Campaign.HonourRuleset) parts.Add("Honour Ruleset");
            string current = FriendlyDifficultyChoice(_loaded.Campaign.DifficultyLabel);
            if (DifficultyBox.SelectedItem is string difficulty && difficulty != current) parts.Add("Difficulty");
        }
        if (_pendingPlayHours != null || _pendingPlayMinutes != null || _pendingSyncHeader)
            parts.Add("Save header repair");
        else if (int.TryParse(PlayHoursBox.Text, out int hours) && int.TryParse(PlayMinutesBox.Text, out int minutes)
            && (hours != _shownPlayHours || minutes != _shownPlayMinutes))
            parts.Add("Save header repair");

        var distinct = parts.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        PendingSummaryText.Text = EditorUiText.PendingSummary(distinct);
        UpdatePendingChrome(distinct);
        HighlightModifiedFields();
    }

    private void EnsureFeatCatalog()
    {
        if (_featCatalog != null || _featCatalogLoading) return;
        string gameFolder = _gameFolder;
        if (string.IsNullOrWhiteSpace(gameFolder) || !GameInstall.LooksLikeGameFolder(gameFolder))
        {
            FeatHint.Text = (FeatHint.Text + " Find the game folder to show every feat with its name and description.").Trim();
            return;
        }
        _featCatalogLoading = true;
        Task.Run(() =>
        {
            GameFeatCatalog? catalog = null;
            string? error = null;
            try { catalog = GameFeatCatalog.Read(gameFolder); }
            catch (Exception ex) { error = ex.Message; }
            Dispatcher.UIThread.Post(() =>
            {
                _featCatalogLoading = false;
                _featCatalog = catalog;
                if (catalog == null && error != null)
                    FeatHint.Text = "The feat list could not be read. " + error;
                if (_selected != null)
                {
                    ShowFeats(_selected);
                    ShowResources(_selected, _pending.GetValueOrDefault(_selected.EntityId));
                }
            });
        });
    }

    private void EnsureResourceCatalog()
    {
        if (_resourceCatalog != null || _resourceCatalogLoading) return;
        string gameFolder = _gameFolder;
        if (string.IsNullOrWhiteSpace(gameFolder) || !GameInstall.LooksLikeGameFolder(gameFolder))
            return;
        _resourceCatalogLoading = true;
        Task.Run(() =>
        {
            GameFeatCatalog? catalog = null;
            try { catalog = GameFeatCatalog.ReadActionResources(gameFolder); }
            catch { /* spaced internal names stay until the game data can be read */ }
            Dispatcher.UIThread.Post(() =>
            {
                _resourceCatalogLoading = false;
                _resourceCatalog = catalog;
                RefreshResourceNames();
            });
        });
    }

    private void RefreshResourceNames()
    {
        if (_selected == null) return;
        ShowResources(_selected, _pending.GetValueOrDefault(_selected.EntityId));
    }

    private List<ResourceEdit> ReadResourceEdits(PartyMember member)
    {
        var edits = new List<ResourceEdit>();
        foreach (var child in ResourcePanel.Children)
        {
            if (child is not Grid grid) continue;
            var boxes = grid.Children.OfType<TextBox>().ToList();
            if (boxes.Count != 2 || boxes[0].Tag is not string currentTag) continue;
            var parts = currentTag.Split('|');
            if (parts.Length != 3) continue;
            var original = member.Resources.First(r => r.ResourceId.Equals(parts[0], StringComparison.OrdinalIgnoreCase) && r.Level.ToString() == parts[1]);
            if (!double.TryParse(boxes[0].Text, out double current) || !double.TryParse(boxes[1].Text, out double max))
                throw new InvalidOperationException("A spell slot or resource count must be a number.");
            if (Math.Abs(current - original.Current) < 0.001 && Math.Abs(max - original.Max) < 0.001) continue;
            edits.Add(new ResourceEdit
            {
                ResourceId = original.ResourceId,
                Level = original.Level,
                Current = current,
                Max = max
            });
        }
        return edits;
    }

    private List<string> ReadFeatAdds(PartyMember member)
    {
        RememberFeatTicks(member.EntityId);
        return _pendingFeats.GetValueOrDefault(member.EntityId)?.ToList() ?? new List<string>();
    }

    private List<string> ReadBonusFeatAdds(PartyMember member)
    {
        RememberFeatTicks(member.EntityId);
        return _pendingBonusFeats.GetValueOrDefault(member.EntityId)?.ToList() ?? new List<string>();
    }

    private static string FormatCount(double value) =>
        Math.Abs(value - Math.Round(value)) < 0.001 ? ((int)Math.Round(value)).ToString() : value.ToString("0.##");

    private static void ValidateLocal(CharacterEdit edit, PartyMember member)
    {
        if (edit.Experience is < 0 or > 10_000_000)
            throw new InvalidOperationException("Experience must be between 0 and 10,000,000.");
        if (edit.Level is int level && (level < 1 || level > 12))
            throw new InvalidOperationException("Level must be between 1 and 12.");
        if (edit.Level is int wanted && wanted < member.Level)
            throw new InvalidOperationException("Level can be raised, but not lowered.");
        if (edit.Abilities != null && edit.Abilities.ToArray().Any(v => v < 1 || v > 30))
            throw new InvalidOperationException("Each ability score must be between 1 and 30.");
        if (edit.BaseAbilities != null && edit.BaseAbilities.ToArray().Any(v => v < 8 || v > 30))
            throw new InvalidOperationException("Each base ability score must be between 8 and 30.");
        if (edit.Gold is < 0)
            throw new InvalidOperationException("Gold cannot be negative.");
        if (edit.Approval is < -50 or > 100)
            throw new InvalidOperationException("Approval must be between -50 and 100.");
        if (edit.StackAmounts != null && edit.StackAmounts.Values.Any(v => v < 1 || v > 9999))
            throw new InvalidOperationException("An item count must be between 1 and 9,999.");
    }

    private static string Bonus(int value) => value > 0 ? "+" + value : value.ToString();

    private static int ReadInt(string? text, string label)
    {
        if (!int.TryParse(text, out int value))
            throw new InvalidOperationException(label + " must be a whole number.");
        return value;
    }

    private CarriedItemNames? _carriedNames;
    private ItemCatalog? _carriedNamesCatalog;

    /// <summary>Display-only in-game names for items the character already has.</summary>
    private CarriedItemNames CarriedNames()
    {
        if (_carriedNames == null || !ReferenceEquals(_carriedNamesCatalog, _catalog))
        {
            _carriedNamesCatalog = _catalog;
            try { _carriedNames = CarriedItemNames.FromCatalog(_catalog); }
            catch { _carriedNames = CarriedItemNames.BuiltIn; }
        }
        return _carriedNames;
    }

    /// <summary>Redraws the carried list and "Item counts" names after the item list loads, without touching typed counts.</summary>
    private void RefreshCarriedNames()
    {
        if (_selected != null) ShowCarried(_selected);
        foreach (var child in StackPanel.Children)
        {
            if (child is not Grid row) continue;
            foreach (var cell in row.Children)
                if (cell is TextBlock label && label.Tag is InventoryStack stack)
                    label.Text = StackDisplayName(stack);
        }
    }

    /// <summary>In-game name for an "Item counts" row. The row stores the stats name, so the template comes from the item factory.</summary>
    private string StackDisplayName(InventoryStack stack)
    {
        string? template = null;
        try
        {
            if (_loaded?.Globals != null)
            {
                foreach (var item in ItemAdder.ReadFactoryItems(_loaded.Globals))
                {
                    if (item.EntityId.Equals(stack.ItemEntity, StringComparison.OrdinalIgnoreCase))
                    {
                        template = item.Template;
                        break;
                    }
                }
            }
        }
        catch { template = null; }
        return CarriedNames().Resolve(template, stack.Name);
    }

    private static string FriendlyItemName(string stats)
    {
        var name = stats.Replace("OBJ_", "").Replace("CONS_", "").Replace('_', ' ');
        return string.IsNullOrWhiteSpace(name) ? "Item" : name;
    }

    private void RefreshRepairPanel()
    {
        RepairModPanel.Children.Clear();
        if (_loaded == null)
        {
            RepairHealthList.ItemsSource = null;
            RepairHealthText.Text = "Open a save to run Repair (Beta).";
            return;
        }

        try
        {
            var report = SaveRepair.Check(_loaded.SourcePath);
            ShowRepairPills(report);
            RepairHealthText.Text = "";
            foreach (var mod in report.Mods)
            {
                if (mod.BaseGame)
                {
                    RepairModPanel.Children.Add(new TextBlock
                    {
                        Text = "Base game: " + ModLabel(mod),
                        TextWrapping = Avalonia.Media.TextWrapping.Wrap
                    });
                    continue;
                }

                RepairModPanel.Children.Add(new CheckBox
                {
                    Content = "User mod: " + ModLabel(mod),
                    Tag = string.IsNullOrWhiteSpace(mod.Uuid) ? mod.Name : mod.Uuid
                });
            }
            if (report.Mods.Count == 0)
                RepairModPanel.Children.Add(new TextBlock { Text = "No modules were listed in meta.lsf." });
        }
        catch (Exception ex)
        {
            RepairHealthList.ItemsSource = null;
            RepairHealthText.Text = ex.Message;
        }
    }

    private void OnRepairHealthCheck(object? sender, RoutedEventArgs e)
    {
        if (_loaded == null)
        {
            StatusText.Text = "Open a save before running Repair (Beta).";
            return;
        }
        RefreshRepairPanel();
        StatusText.Text = "Repair (Beta) health check finished. The save was not changed.";
    }

    private void OnRepairHeaderCopy(object? sender, RoutedEventArgs e) =>
        WriteRepair(request =>
        {
            request.RepairHeader = true;
            if (!string.IsNullOrWhiteSpace(RepairPlayHoursBox.Text) || !string.IsNullOrWhiteSpace(RepairPlayMinutesBox.Text))
            {
                request.PlayHours = ReadInt(RepairPlayHoursBox.Text, "Playtime hours");
                request.PlayMinutes = ReadInt(RepairPlayMinutesBox.Text, "Playtime minutes");
            }
        });

    private void OnRepairLevelCache(object? sender, RoutedEventArgs e) =>
        WriteRepair(request => request.ClearLevelCache = true);

    private void OnRepairMods(object? sender, RoutedEventArgs e) =>
        WriteRepair(request =>
        {
            foreach (var child in RepairModPanel.Children)
            {
                if (child is CheckBox box && box.IsChecked == true && box.Tag is string id)
                    request.RemoveMods.Add(id);
            }
            if (request.RemoveMods.Count == 0)
                throw new InvalidOperationException("Tick a user mod to remove. Base-game modules stay in the save.");
        });

    private void WriteRepair(Action<SaveRepairRequest> fill)
    {
        if (_loaded == null)
        {
            StatusText.Text = "Open a save before running Repair (Beta).";
            return;
        }

        try
        {
            var request = new SaveRepairRequest();
            fill(request);
            var result = SaveRepair.Repair(_loaded.SourcePath, request);
            StatusText.Text = "Repair (Beta) wrote " + result.NewSaveName + ". The original save was not changed. Backup: " + result.BackupFolder;
            RefreshRepairPanel();
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
        }
    }

    private static string FormatHealth(SaveHealthReport report)
    {
        var lines = new List<string>();
        foreach (var check in report.Checks)
            lines.Add(check.Severity.ToString().ToUpperInvariant() + "  " + check.Name + ": " + check.Detail);
        return string.Join(Environment.NewLine, lines);
    }

    private static string ModLabel(SaveModEntry mod)
    {
        string name = string.IsNullOrWhiteSpace(mod.Name) ? mod.Folder : mod.Name;
        if (string.IsNullOrWhiteSpace(mod.Uuid)) return name;
        return name + " (" + mod.Uuid + ")";
    }

    private void OnToggleTheme(object? sender, RoutedEventArgs e)
    {
        _uiSettings.Theme = UiSettings.ToggleTheme(_uiSettings.Theme);
        ApplyTheme(_uiSettings.Theme);
        UpdateThemeButton();
        _uiSettings.Save();
    }

    private void UpdateThemeButton()
    {
        ThemeToggleButton.Content = UiSettings.NormalizeTheme(_uiSettings.Theme) == "Dark" ? "Light" : "Dark";
    }

    private static void ApplyTheme(string theme)
    {
        if (Application.Current == null) return;
        Application.Current.RequestedThemeVariant = UiSettings.NormalizeTheme(theme) == "Dark"
            ? ThemeVariant.Dark
            : ThemeVariant.Light;
    }

    private void ApplyWindowPlacement()
    {
        if (_placementApplied) return;
        _placementApplied = true;
        var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
        if (screen == null) return;
        var desired = _uiSettings.ToBounds();
        var area = WorkArea(screen);
        if (desired.HasPosition && !OnAnyScreen(desired))
            desired.HasPosition = false;
        else if (desired.HasPosition)
        {
            foreach (var candidate in Screens.All)
            {
                var candidateArea = WorkArea(candidate);
                if (WindowPlacement.Intersects(desired, candidateArea))
                {
                    screen = candidate;
                    area = candidateArea;
                    break;
                }
            }
        }

        var clamped = WindowPlacement.Clamp(desired, area);
        MinWidth = clamped.MinWidth;
        MinHeight = clamped.MinHeight;
        if (WindowState != WindowState.Maximized)
        {
            Width = clamped.Width;
            Height = clamped.Height;
        }
        double scale = screen.Scaling <= 0 ? 1 : screen.Scaling;
        Position = new PixelPoint((int)Math.Round(clamped.X * scale), (int)Math.Round(clamped.Y * scale));
        WindowStartupLocation = WindowStartupLocation.Manual;
        if (_uiSettings.IsMaximized)
            WindowState = WindowState.Maximized;
    }

    private bool OnAnyScreen(WindowBounds bounds)
    {
        foreach (var screen in Screens.All)
        {
            if (WindowPlacement.Intersects(bounds, WorkArea(screen)))
                return true;
        }
        return false;
    }

    private static ScreenWorkArea WorkArea(Avalonia.Platform.Screen screen) =>
        WindowPlacement.FromPixels(screen.WorkingArea.X, screen.WorkingArea.Y, screen.WorkingArea.Width, screen.WorkingArea.Height, screen.Scaling);

    private void SaveUiSettings()
    {
        var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
        double scale = screen == null || screen.Scaling <= 0 ? 1 : screen.Scaling;
        _uiSettings.IsMaximized = WindowState == WindowState.Maximized;
        if (WindowState != WindowState.Maximized)
        {
            _uiSettings.Width = Width;
            _uiSettings.Height = Height;
            _uiSettings.X = Position.X / scale;
            _uiSettings.Y = Position.Y / scale;
            _uiSettings.HasPosition = true;
        }
        _uiSettings.Save();
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.F)
        {
            FocusActiveSearch();
            e.Handled = true;
        }
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.S)
        {
            OnSaveCopy(this, new RoutedEventArgs());
            e.Handled = true;
        }
    }

    private void FocusActiveSearch()
    {
        if (EditorPanel.SelectedItem == InventoryTab)
        {
            EnsureCatalog();
            ItemSearchBox.Focus();
        }
        else if (EditorPanel.SelectedItem == FeatsTab)
        {
            if (SpellSearchBox.IsFocused) SpellSearchBox.Focus();
            else FeatSearchBox.Focus();
        }
    }

    private void BuildCategoryChips()
    {
        CategoryChipPanel.Children.Clear();
        foreach (string chip in ItemCategory.Chips)
        {
            var button = new Button
            {
                Content = chip,
                Tag = chip,
                Classes = { "chip" }
            };
            if (chip == _itemCategory) button.Classes.Add("selected");
            button.Padding = new Thickness(6, 1);
            button.Margin = new Thickness(0, 0, 4, 0);
            button.FontSize = 11;
            button.Click += (_, _) =>
            {
                _itemCategory = chip;
                foreach (var child in CategoryChipPanel.Children.OfType<Button>())
                {
                    child.Classes.Remove("selected");
                    if (Equals(child.Tag, _itemCategory)) child.Classes.Add("selected");
                }
                EnsureCatalog();
                RefreshItemResults();
            };
            CategoryChipPanel.Children.Add(button);
        }
    }

    private IEnumerable<CatalogItem> FilterCatalog(string query, string category)
    {
        if (_catalog == null) return Array.Empty<CatalogItem>();
        IEnumerable<CatalogItem> items = _catalog.Items.Where(item => ItemCategory.Matches(item, category));
        if (!string.IsNullOrWhiteSpace(query))
        {
            var words = query.Replace("+", " ", StringComparison.Ordinal)
                .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(word => word.Length > 1 && word is not ("of" or "the" or "and"))
                .ToArray();
            if (words.Length > 0)
            {
                items = items.Where(item => words.All(word =>
                    item.DisplayName.Contains(word, StringComparison.OrdinalIgnoreCase)
                    || item.Stats.Contains(word, StringComparison.OrdinalIgnoreCase)
                    || item.Template.Contains(word, StringComparison.OrdinalIgnoreCase)));
            }
        }
        else if (category.Equals("All", StringComparison.OrdinalIgnoreCase))
        {
            return _catalog.Search("");
        }
        return items.Take(80);
    }

    private void ApplyCarriedFilter()
    {
        string query = CarriedSearchBox.Text ?? "";
        CarriedList.ItemsSource = string.IsNullOrWhiteSpace(query)
            ? _carriedRows
            : _carriedRows.Where(row => row.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    private void ApplySpellFilter()
    {
        string query = SpellSearchBox.Text ?? "";
        SpellList.ItemsSource = string.IsNullOrWhiteSpace(query)
            ? _spellRows
            : _spellRows.Where(row => row.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    private void ApplyFeatFilter()
    {
        string query = FeatSearchBox.Text ?? "";
        foreach (var child in FeatPanel.Children)
        {
            if (string.IsNullOrWhiteSpace(query))
            {
                child.IsVisible = true;
                continue;
            }
            string text = child switch
            {
                CheckBox box => box.Content?.ToString() ?? "",
                TextBlock block => block.Text ?? "",
                _ => ""
            };
            child.IsVisible = text.Contains(query, StringComparison.OrdinalIgnoreCase)
                || child is TextBlock;
        }
    }

    private void ApplyInventoryLayout()
    {
        Dispatcher.UIThread.Post(FitInventoryLists, DispatcherPriority.Loaded);
        bool narrow = Bounds.Width < 1000;
        if (narrow)
        {
            InventoryLayout.ColumnDefinitions = new ColumnDefinitions("*");
            InventoryLayout.RowDefinitions = new RowDefinitions("*,Auto,*");
            Grid.SetColumn(CarriedCard, 0);
            Grid.SetRow(CarriedCard, 0);
            Grid.SetColumn(InventorySplitter, 0);
            Grid.SetRow(InventorySplitter, 1);
            InventorySplitter.Width = double.NaN;
            InventorySplitter.Height = 6;
            Grid.SetColumn(LibraryCard, 0);
            Grid.SetRow(LibraryCard, 2);
        }
        else
        {
            InventoryLayout.RowDefinitions = new RowDefinitions("*");
            InventoryLayout.ColumnDefinitions = new ColumnDefinitions("*,6,*");
            Grid.SetRow(CarriedCard, 0);
            Grid.SetColumn(CarriedCard, 0);
            Grid.SetRow(InventorySplitter, 0);
            Grid.SetColumn(InventorySplitter, 1);
            InventorySplitter.Height = double.NaN;
            InventorySplitter.Width = 6;
            Grid.SetRow(LibraryCard, 0);
            Grid.SetColumn(LibraryCard, 2);
        }
        FitInventoryLists();
    }

    private void FitInventoryLists()
    {
        double panel = EditorPanel.Bounds.Height;
        if (panel < 160) return;
        double layoutHeight = Math.Max(160, panel - 92);
        InventoryLayout.MaxHeight = layoutHeight;
        CarriedCard.MinHeight = layoutHeight;
        LibraryCard.MinHeight = layoutHeight;
        if (CarriedCard.Child is DockPanel carriedDock)
            carriedDock.Height = Math.Max(120, layoutHeight - 20);
        if (LibraryCard.Child is DockPanel libraryDock)
            libraryDock.Height = Math.Max(120, layoutHeight - 20);
        CarriedList.ClearValue(HeightProperty);
        ItemResults.ClearValue(HeightProperty);
        CarriedList.ClearValue(MaxHeightProperty);
        ItemResults.ClearValue(MaxHeightProperty);
    }

    private void UpdatePendingChrome(IReadOnlyList<string> parts)
    {
        int count = EditorUiText.PendingCount(parts);
        PendingBadge.IsVisible = count > 0;
        PendingBadgeText.Text = count.ToString();
        CharacterPendingDot.IsVisible = CharacterHasPending();
        InventoryPendingDot.IsVisible = InventoryHasPending();
        FeatsPendingDot.IsVisible = FeatsHavePending();
        TagsPendingDot.IsVisible = TagsHavePending();
        SkillsPendingDot.IsVisible = SkillsHavePending();
        PartyPendingDot.IsVisible = parts.Any(part => part is "Inspiration" or "Illithid Tadpoles" or "Honour Ruleset" or "Difficulty" or "Save header repair")
            || ApprovalPending();
    }

    private bool CharacterHasPending()
    {
        if (_selected == null) return _pending.Values.Any(edit => edit.Experience.HasValue || edit.Level.HasValue || edit.Abilities != null || edit.BaseAbilities != null || edit.ResourceEdits.Count > 0 || edit.NewBackground != null);
        if (_pending.TryGetValue(_selected.EntityId, out var edit)
            && (edit.Experience.HasValue || edit.Level.HasValue || edit.Abilities != null || edit.BaseAbilities != null || edit.ResourceEdits.Count > 0 || edit.NewBackground != null))
            return true;
        return SelectedBackgroundChange() != null
            || FieldChanged(XpBox, _selected.InParty ? _selected.Experience.ToString() : XpBox.Text)
            || FieldChanged(LevelBox, Math.Max(_selected.Level, _selected.EntitledLevel).ToString())
            || FieldChanged(StrBox, _selected.Abilities.Strength.ToString())
            || FieldChanged(BaseStrBox, _selected.BaseAbilities.Strength.ToString());
    }

    private bool InventoryHasPending()
    {
        if (_pendingAdds.Values.Any(list => list.Count > 0)) return true;
        if (_pending.Values.Any(edit => edit.Gold.HasValue || (edit.StackAmounts != null && edit.StackAmounts.Count > 0) || (edit.AddedItems != null && edit.AddedItems.Count > 0)))
            return true;
        return _selected != null && _selected.CanEditGold && FieldChanged(GoldBox, _selected.Gold.ToString());
    }

    private bool FeatsHavePending() =>
        _pendingFeats.Values.Any(list => list.Count > 0)
        || _pendingBonusFeats.Values.Any(list => list.Count > 0)
        || _pendingPassiveAdds.Values.Any(list => list.Count > 0)
        || _pendingPassiveRemoves.Values.Any(list => list.Count > 0);

    private bool TagsHavePending() =>
        _pendingTagAdds.Values.Any(list => list.Count > 0)
        || _pendingTagRemoves.Values.Any(list => list.Count > 0);

    private bool ApprovalPending() =>
        _selected != null && _selected.CanEditApproval && FieldChanged(ApprovalBox, _selected.Approval?.ToString() ?? "");

    private void WireFieldHighlights()
    {
        BackgroundBox.SelectionChanged += (_, _) =>
        {
            if (!_showingBackground)
            {
                RefreshPendingSummary();
                if (_selected != null) ShowSkills(_selected); // v1.3 merge: Skills tab follows the queued background
            }
        };
        foreach (var box in new[] { XpBox, LevelBox, StrBox, DexBox, ConBox, IntBox, WisBox, ChaBox, BaseStrBox, BaseDexBox, BaseConBox, BaseIntBox, BaseWisBox, BaseChaBox, GoldBox, ApprovalBox, InspirationBox, TadpoleBox, PlayHoursBox, PlayMinutesBox })
        {
            box.PropertyChanged += (_, e) =>
            {
                if (e.Property.Name == nameof(TextBox.Text))
                    RefreshPendingSummary();
            };
        }
        // Level-up choices follow the Level typed in this session (as you type and when the box loses focus).
        foreach (var box in new[] { LevelBox, XpBox })
        {
            box.PropertyChanged += (_, e) =>
            {
                if (e.Property.Name == nameof(TextBox.Text)) RefreshLevelUpsForPendingLevel();
            };
            box.LostFocus += (_, _) => RefreshLevelUpsForPendingLevel();
        }
    }

    private void HighlightModifiedFields()
    {
        if (_selected == null) return;
        Mark(XpBox, _selected.InParty && FieldChanged(XpBox, _selected.Experience.ToString()));
        Mark(LevelBox, FieldChanged(LevelBox, Math.Max(_selected.Level, _selected.EntitledLevel).ToString()));
        Mark(StrBox, FieldChanged(StrBox, ShownFinal(0)));
        Mark(DexBox, FieldChanged(DexBox, ShownFinal(1)));
        Mark(ConBox, FieldChanged(ConBox, ShownFinal(2)));
        Mark(IntBox, FieldChanged(IntBox, ShownFinal(3)));
        Mark(WisBox, FieldChanged(WisBox, ShownFinal(4)));
        Mark(ChaBox, FieldChanged(ChaBox, ShownFinal(5)));
        Mark(BaseStrBox, FieldChanged(BaseStrBox, ShownBase(0)));
        Mark(BaseDexBox, FieldChanged(BaseDexBox, ShownBase(1)));
        Mark(BaseConBox, FieldChanged(BaseConBox, ShownBase(2)));
        Mark(BaseIntBox, FieldChanged(BaseIntBox, ShownBase(3)));
        Mark(BaseWisBox, FieldChanged(BaseWisBox, ShownBase(4)));
        Mark(BaseChaBox, FieldChanged(BaseChaBox, ShownBase(5)));
        Mark(GoldBox, _selected.CanEditGold && FieldChanged(GoldBox, (_pending.GetValueOrDefault(_selected.EntityId)?.Gold ?? _selected.Gold).ToString()) || FieldChanged(GoldBox, _selected.Gold.ToString()));
        if (_selected.CanEditApproval)
            Mark(ApprovalBox, FieldChanged(ApprovalBox, _selected.Approval?.ToString() ?? ""));
        if (_loaded != null)
        {
            Mark(InspirationBox, FieldChanged(InspirationBox, _loaded.Inspiration.ToString()));
            Mark(TadpoleBox, FieldChanged(TadpoleBox, _loaded.Tadpoles.ToString()));
            Mark(PlayHoursBox, FieldChanged(PlayHoursBox, _shownPlayHours.ToString()));
            Mark(PlayMinutesBox, FieldChanged(PlayMinutesBox, _shownPlayMinutes.ToString()));
        }
    }

    private string ShownFinal(int index)
    {
        if (_selected == null) return "";
        var edit = _pending.GetValueOrDefault(_selected.EntityId);
        var abilities = edit?.Abilities ?? _selected.Abilities;
        return abilities.ToArray()[index].ToString();
    }

    private string ShownBase(int index)
    {
        if (_selected == null) return "";
        var edit = _pending.GetValueOrDefault(_selected.EntityId);
        var bases = edit?.BaseAbilities ?? _selected.BaseAbilities;
        return bases.ToArray()[index].ToString();
    }

    private static bool FieldChanged(TextBox box, string? original) =>
        !string.Equals(box.Text ?? "", original ?? "", StringComparison.Ordinal);

    private static void Mark(TextBox box, bool modified)
    {
        if (modified) box.Classes.Add("modified");
        else box.Classes.Remove("modified");
    }

    private void ShowRepairPills(SaveHealthReport report)
    {
        var rows = new List<Control>();
        foreach (var check in report.Checks)
        {
            string pill = EditorUiText.RepairPill(check.Severity);
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var badge = new Border
            {
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(8, 2),
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Background = PillBrush(check.Severity),
                Child = new TextBlock
                {
                    Text = pill,
                    FontWeight = FontWeight.Bold,
                    FontSize = 11,
                    Foreground = PillTextBrush(check.Severity)
                }
            };
            DockPanel.SetDock(badge, Dock.Left);
            row.Children.Add(badge);
            row.Children.Add(new TextBlock
            {
                Text = check.Name + ": " + check.Detail,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center
            });
            rows.Add(row);
        }
        RepairHealthList.ItemsSource = rows;
    }

    private IBrush PillBrush(RepairSeverity severity)
    {
        string key = severity switch
        {
            RepairSeverity.Pass => "PassPillBrush",
            RepairSeverity.Warn => "WarnPillBrush",
            _ => "FailPillBrush"
        };
        if (this.TryFindResource(key, ActualThemeVariant, out var value) && value is IBrush brush)
            return brush;
        return Brushes.Gray;
    }

    private IBrush PillTextBrush(RepairSeverity severity)
    {
        if (ActualThemeVariant == Avalonia.Styling.ThemeVariant.Dark
            && this.TryFindResource("PillTextBrush", ActualThemeVariant, out var value) && value is IBrush brush)
            return brush;
        return Brushes.White;
    }
}

public sealed class SaveRow : INotifyPropertyChanged
{
    private string _saveName = "";
    private string _leader = "";
    private string _note = "";
    private bool _supported = true;
    private bool _detailsLoaded;

    public required string FolderPath { get; init; }
    public required string LsvPath { get; init; }
    public required string SavedAtText { get; init; }

    public string SaveName
    {
        get => _saveName;
        set { _saveName = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SaveName))); }
    }

    public string Leader
    {
        get => _leader;
        set { _leader = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Leader))); }
    }

    public bool Supported
    {
        get => _supported;
        set { _supported = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Supported))); }
    }

    public bool DetailsLoaded
    {
        get => _detailsLoaded;
        set { _detailsLoaded = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DetailsLoaded))); }
    }

    public string Note
    {
        get => _note;
        set { _note = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Note))); }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public override string ToString() => SaveName;

    public static SaveRow From(SaveListItem item)
    {
        var row = new SaveRow
        {
            FolderPath = item.FolderPath,
            LsvPath = item.LsvPath,
            SavedAtText = item.SavedAt.ToString("g"),
            SaveName = item.SaveName,
            Leader = item.Leader,
            Supported = item.Supported,
            DetailsLoaded = item.DetailsLoaded,
            Note = item.DetailsLoaded && !item.Supported ? (item.UnsupportedReason ?? "This save cannot be edited.") : ""
        };
        return row;
    }

    public void Apply(SaveListItem item)
    {
        SaveName = item.SaveName;
        Leader = item.Leader;
        Supported = item.Supported;
        DetailsLoaded = item.DetailsLoaded;
        Note = item.Supported ? "" : (item.UnsupportedReason ?? "This save cannot be edited.");
    }
}

public sealed class ItemResultRow
{
    public required CatalogItem Item { get; init; }
    public string DisplayName => Item.DisplayName;
    public string StackLabel => Item.Stackable ? "stack" : "one item";

    public static ItemResultRow From(CatalogItem item) => new() { Item = item };

    public override string ToString() => DisplayName + "  ·  " + StackLabel;
}

public sealed class QueuedItemRow
{
    public required int Index { get; init; }
    public required string Label { get; init; }
    public override string ToString() => Label;
}
