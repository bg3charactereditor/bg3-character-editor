using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

[Collection("GameInstall")]
public class GameInstallTests
{
    [Fact, Trait("Category", "Core")]
    public void Custom_steam_libraryfolders_are_parsed_from_any_drive_or_folder()
    {
        var modern = GameInstall.ParseLibraryFolders("""
            "libraryfolders"
            {
                "0" { "path" "C:\\Program Files (x86)\\Steam" }
                "1" { "path" "H:\\Games\\SteamLibrary" }
                "2" { "path" "/mnt/games/SteamLibrary" }
            }
            """);
        Assert.Contains(@"C:\Program Files (x86)\Steam", modern);
        Assert.Contains(@"H:\Games\SteamLibrary", modern);
        Assert.Contains("/mnt/games/SteamLibrary", modern);

        var older = GameInstall.ParseLibraryFolders("""
            "LibraryFolders"
            {
                "TimeNextStatsReport" "123"
                "1" "G:\\CustomSteam"
                "2" "/opt/steam-library"
            }
            """);
        Assert.Contains(@"G:\CustomSteam", older);
        Assert.Contains("/opt/steam-library", older);
        Assert.DoesNotContain("123", older);
    }

    [Fact, Trait("Category", "Core")]
    public void A_custom_steam_library_on_disk_is_found_from_libraryfolders()
    {
        using var dir = new TempDir();
        string steam = Path.Combine(dir.Path, "Steam");
        string library = Path.Combine(dir.Path, "OtherDrive", "SteamLibrary");
        string game = Path.Combine(library, "steamapps", "common", "Baldurs Gate 3");
        WriteSyntheticGame(game);
        Directory.CreateDirectory(Path.Combine(steam, "steamapps"));
        File.WriteAllText(Path.Combine(steam, "steamapps", "libraryfolders.vdf"), $$"""
            "libraryfolders"
            {
                "0" { "path" "{{steam.Replace(@"\", @"\\")}}" }
                "1" { "path" "{{library.Replace(@"\", @"\\")}}" }
            }
            """);
        File.WriteAllText(Path.Combine(library, "steamapps", "appmanifest_1086940.acf"), """
            "AppState"
            {
                "appid" "1086940"
                "installdir" "Baldurs Gate 3"
            }
            """);

        using var isolation = new InstallIsolation(steamRoot: steam);
        Assert.Contains(Path.GetFullPath(library), GameInstall.SteamLibraries());
        Assert.Equal(Path.GetFullPath(game), GameInstall.Find());
    }

    [Fact, Trait("Category", "Core")]
    public void A_gog_install_folder_is_found_when_steam_is_absent()
    {
        using var dir = new TempDir();
        string game = Path.Combine(dir.Path, "GOG Galaxy", "Games", "Baldur's Gate 3");
        WriteSyntheticGame(game);

        using var isolation = new InstallIsolation(settings: Path.Combine(dir.Path, "settings"), gogFolder: game);
        Assert.Equal(Path.GetFullPath(game), GameInstall.Find());
    }

    [Fact, Trait("Category", "Core")]
    public void A_saved_custom_game_folder_is_remembered_and_reused()
    {
        using var dir = new TempDir();
        string game = Path.Combine(dir.Path, "Custom Install", "Baldurs Gate 3");
        WriteSyntheticGame(game);

        using var isolation = new InstallIsolation(settings: Path.Combine(dir.Path, "settings"));
        Assert.Null(GameInstall.Find());
        GameInstall.RememberGameFolder(game);
        Assert.Equal(Path.GetFullPath(game), GameInstall.ReadSavedGameFolder());
        Assert.Equal(Path.GetFullPath(game), GameInstall.Find());
        Assert.True(File.Exists(GameInstall.SavedGameFolderFile()));
    }

    [Fact, Trait("Category", "Core")]
    public void A_missing_game_folder_falls_back_without_throwing()
    {
        using var dir = new TempDir();
        using var isolation = new InstallIsolation(settings: Path.Combine(dir.Path, "settings"));
        Assert.Null(GameInstall.Find());
        Assert.Null(GameInstall.Find(Path.Combine(dir.Path, "no-game")));
        Assert.Equal("", ItemCatalog.DefaultGameFolder());
        Assert.False(GameInstall.LooksLikeGameFolder(Path.Combine(dir.Path, "no-game")));
    }

    [Fact, Trait("Category", "Core")]
    public void Save_embedded_items_are_listed_when_the_game_folder_is_missing()
    {
        var lsv = SampleSaves.FindNautiloidSave();
        if (lsv == null) return;

        using var dir = new TempDir();
        using var isolation = new InstallIsolation(settings: Path.Combine(dir.Path, "settings"));
        var loaded = new SaveService().Load(lsv);
        var catalog = ItemCatalog.FromSave(loaded.Globals!, loaded.CharacterData!, Path.Combine(dir.Path, "no-game"));
        Assert.NotEmpty(catalog.Items);
        Assert.Contains("built-in base-game item library", catalog.SourceNote, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(catalog.Items, item => item.FromGame && item.Stats == "OBJ_Potion_Healing");
        Assert.Equal("Potion of Healing", catalog.Find("OBJ_Potion_Healing")!.DisplayName);
    }

    [Fact, Trait("Category", "Core")]
    public void Story_folder_candidates_use_the_current_user_folders()
    {
        var folders = SavePaths.CandidateStoryFolders();
        Assert.NotEmpty(folders);
        Assert.Contains(folders, folder => folder.Contains("Larian Studios", StringComparison.Ordinal)
            && folder.Contains("Savegames", StringComparison.Ordinal)
            && folder.Contains("Story", StringComparison.Ordinal));
        string local = UserFolders.Get(Environment.SpecialFolder.LocalApplicationData);
        Assert.Contains(folders, folder => folder.StartsWith(local, StringComparison.OrdinalIgnoreCase));
        Assert.False(string.IsNullOrWhiteSpace(SavePaths.DefaultStoryFolder()));

        using var dir = new TempDir();
        Assert.Empty(new SaveService().ListSaveFolders(Path.Combine(dir.Path, "missing-story")));
    }

    private static void WriteSyntheticGame(string game)
    {
        string data = Path.Combine(game, "Data");
        Directory.CreateDirectory(data);
        File.WriteAllBytes(Path.Combine(data, "Shared.pak"), [1, 2, 3, 4]);
    }

    private sealed class InstallIsolation : IDisposable
    {
        public InstallIsolation(string? steamRoot = null, string? settings = null, string? gogFolder = null)
        {
            Monitor.Enter(GameInstall.Gate);
            GameInstall.SkipRegistry = true;
            GameInstall.SteamRootOverride = steamRoot == null ? Array.Empty<string>() : [steamRoot];
            GameInstall.GogFolderOverride = gogFolder == null ? Array.Empty<string>() : [gogFolder];
            GameInstall.SettingsDirectoryOverride = settings;
        }

        public void Dispose()
        {
            GameInstall.SkipRegistry = false;
            GameInstall.SteamRootOverride = null;
            GameInstall.GogFolderOverride = null;
            GameInstall.SettingsDirectoryOverride = null;
            Monitor.Exit(GameInstall.Gate);
        }
    }
}
