using System.Diagnostics;
using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

public class SaveListTests
{
    [Fact, Trait("Category", "Core")]
    public void Save_list_reads_150_saves_from_folder_names_and_headers()
    {
        using var dir = new TempDir();
        string story = Path.Combine(dir.Path, "story");
        for (int i = 1; i <= 150; i++)
        {
            string folder = Path.Combine(story, $"Hero__Save {i:000}");
            SyntheticSave.Write(folder, zlib: false, fileName: $"Save {i:000}.lsv");
        }

        var service = new SaveService();
        var cheapWatch = Stopwatch.StartNew();
        var cheap = service.ListSaveFolders(story);
        cheapWatch.Stop();

        Assert.Equal(150, cheap.Count);
        Assert.All(cheap, item =>
        {
            Assert.StartsWith("Save ", item.SaveName);
            Assert.Equal("Reading...", item.Leader);
            Assert.False(item.DetailsLoaded);
        });

        var detailWatch = Stopwatch.StartNew();
        var listed = service.ListSaves(story);
        detailWatch.Stop();

        Assert.Equal(150, listed.Count);
        Assert.All(listed, item =>
        {
            Assert.True(item.Supported);
            Assert.True(item.DetailsLoaded);
            Assert.Equal("4.1.1.7209685", item.GameVersion);
            Assert.Equal("Custom character", item.Leader);
            Assert.StartsWith("Save ", item.SaveName);
        });

        // Folder names and file times should be ready immediately. Header reads
        // of 150 small saves should stay well under the old full-package scan.
        Assert.True(cheapWatch.Elapsed < TimeSpan.FromSeconds(2), $"Cheap list took {cheapWatch.Elapsed.TotalMilliseconds:F0} ms.");
        Assert.True(detailWatch.Elapsed < TimeSpan.FromSeconds(10), $"Header list took {detailWatch.Elapsed.TotalSeconds:F2} s.");
    }

    [Fact, Trait("Category", "Core")]
    public void Header_list_item_matches_the_opened_save_summary()
    {
        using var dir = new TempDir();
        string folder = Path.Combine(dir.Path, "Hero__Camp");
        string lsv = SyntheticSave.Write(folder, zlib: false, fileName: "Camp.lsv");
        var service = new SaveService();
        var item = service.ReadListItem(folder, lsv);
        var loaded = service.Load(lsv);

        Assert.Equal(loaded.SaveName, item.SaveName);
        Assert.Equal(loaded.GameVersion, item.GameVersion);
        Assert.Equal(loaded.Leader, item.Leader);
        Assert.True(item.Supported);
        Assert.Null(item.UnsupportedReason);
    }

    [Fact, Trait("Category", "Core")]
    public void Header_list_still_refuses_a_save_from_before_patch_8()
    {
        using var dir = new TempDir();
        string folder = Path.Combine(dir.Path, "Hero__Old");
        string lsv = SyntheticSave.Write(folder, zlib: true, fileName: "Old.lsv");
        var item = new SaveService().ReadListItem(folder, lsv);

        Assert.False(item.Supported);
        Assert.Contains("before Patch 8", item.UnsupportedReason);
        var error = Assert.Throws<SaveFormatException>(() => new SaveService().Load(lsv));
        Assert.Contains("before Patch 8", error.Message);
    }

    [Fact, Trait("Category", "Core")]
    public void Opening_a_save_still_checks_the_package_checksum()
    {
        using var dir = new TempDir();
        string folder = Path.Combine(dir.Path, "Hero__Camp");
        string lsv = SyntheticSave.Write(folder, zlib: false, fileName: "Camp.lsv");
        var bytes = File.ReadAllBytes(lsv);
        bytes[64] ^= 0xff;
        File.WriteAllBytes(lsv, bytes);

        var item = new SaveService().ReadListItem(folder, lsv);
        Assert.True(item.DetailsLoaded);

        var error = Assert.Throws<SaveFormatException>(() => new SaveService().Load(lsv));
        Assert.True(
            error.Message.Contains("checksum", StringComparison.OrdinalIgnoreCase)
            || error.Message.Contains("unpack", StringComparison.OrdinalIgnoreCase)
            || error.Message.Contains("damaged", StringComparison.OrdinalIgnoreCase),
            error.Message);
    }

    [Fact, Trait("Category", "Core")]
    public void Game_item_catalog_is_reused_from_the_disk_cache()
    {
        string? source = FindSyntheticGame();
        if (source == null) return;

        using var dir = new TempDir();
        string game = Path.Combine(dir.Path, "Baldurs Gate 3");
        CopyDirectory(source, game);

        GameItemCatalog.ForgetMemoryCache();
        int before = GameItemCatalog.UncachedReads;
        var first = GameItemCatalog.Read(game);
        Assert.NotEmpty(first);
        Assert.Equal(before + 1, GameItemCatalog.UncachedReads);

        GameItemCatalog.ForgetMemoryCache();
        var second = GameItemCatalog.Read(game);
        Assert.Equal(first.Count, second.Count);
        Assert.Equal(first[0].Template, second[0].Template);
        Assert.Equal(before + 1, GameItemCatalog.UncachedReads);
    }

    private static string? FindSyntheticGame()
    {
        const string fallback = "/tmp/forest-build/game";
        return Directory.Exists(fallback) ? fallback : null;
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var directory in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(destination, Path.GetRelativePath(source, directory)));
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            File.Copy(file, Path.Combine(destination, Path.GetRelativePath(source, file)));
    }
}
