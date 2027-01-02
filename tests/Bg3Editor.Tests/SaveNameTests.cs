using System.Text.Json;
using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

public class SaveNameTests
{
    [Theory, Trait("Category", "Core")]
    [InlineData("Underdark - 6h 09m", "Underdark - 6h 09m")]
    [InlineData("Underdark - 6h 09m - Edited 2026-12-25 070546", "Underdark - 6h 09m")]
    [InlineData("Underdark - 6h 09m - Edited 1", "Underdark - 6h 09m")]
    [InlineData("Underdark - 6h 09m - Edited 12", "Underdark - 6h 09m")]
    [InlineData("Underdark - 6h 09m - Edited 2026-12-25 070546 - Edited 2026-12-25 080102", "Underdark - 6h 09m")]
    [InlineData("Underdark - 6h 09m - Edited 2026-12-25 070546 - Edited 2", "Underdark - 6h 09m")]
    [InlineData("Camp - Edited", "Camp")]
    public void Old_edited_suffixes_are_stripped_to_the_base_name(string current, string expected)
    {
        Assert.Equal(expected, SaveNames.BaseName(current));
    }

    [Fact, Trait("Category", "Core")]
    public void Repeated_edits_use_the_next_short_number()
    {
        using var dir = new TempDir();
        string story = Path.Combine(dir.Path, "story");
        string source = Path.Combine(story, "Tav__Underdark - 6h 09m");
        string lsv = SyntheticSave.Write(source, zlib: false, fileName: "Underdark - 6h 09m.lsv");
        File.WriteAllText(Path.Combine(source, "Underdark - 6h 09m.webp"), "picture");
        var service = new SaveService();

        var first = service.Export(lsv, new SaveEditRequest(), Path.Combine(dir.Path, "backups"), story);
        Assert.Equal("Underdark - 6h 09m - Edited 1", first.NewSaveName);
        Assert.Equal("Tav__Underdark - 6h 09m - Edited 1", Path.GetFileName(first.NewSaveFolder));
        AssertNamedSave(first, "Underdark - 6h 09m - Edited 1");

        string firstLsv = Path.Combine(first.NewSaveFolder, first.NewSaveName + ".lsv");
        var second = service.Export(firstLsv, new SaveEditRequest(), Path.Combine(dir.Path, "backups"), story);
        Assert.Equal("Underdark - 6h 09m - Edited 2", second.NewSaveName);
        AssertNamedSave(second, "Underdark - 6h 09m - Edited 2");

        string oldStyle = Path.Combine(story, "Tav__Underdark - 6h 09m - Edited 2026-12-25 070546 - Edited 2026-12-25 080102");
        string oldLsv = SyntheticSave.Write(oldStyle, zlib: false, fileName: "Underdark - 6h 09m - Edited 2026-12-25 070546 - Edited 2026-12-25 080102.lsv");
        var third = service.Export(oldLsv, new SaveEditRequest(), Path.Combine(dir.Path, "backups"), story);
        Assert.Equal("Underdark - 6h 09m - Edited 3", third.NewSaveName);
        AssertNamedSave(third, "Underdark - 6h 09m - Edited 3");
        Assert.True(File.Exists(lsv));
        Assert.True(File.Exists(firstLsv));
    }

    [Fact, Trait("Category", "Core")]
    public void A_taken_edited_number_is_skipped_and_nothing_is_overwritten()
    {
        using var dir = new TempDir();
        string story = Path.Combine(dir.Path, "story");
        string source = Path.Combine(story, "Tav__Camp");
        string lsv = SyntheticSave.Write(source, zlib: false, fileName: "Camp.lsv");
        string taken = Path.Combine(story, "Tav__Camp - Edited 1");
        Directory.CreateDirectory(taken);
        File.WriteAllText(Path.Combine(taken, "Camp - Edited 1.lsv"), "already here");
        var before = File.ReadAllBytes(lsv);

        var result = new SaveService().Export(lsv, new SaveEditRequest(), Path.Combine(dir.Path, "backups"), story);

        Assert.Equal("Camp - Edited 2", result.NewSaveName);
        Assert.Equal("already here", File.ReadAllText(Path.Combine(taken, "Camp - Edited 1.lsv")));
        Assert.Equal(before, File.ReadAllBytes(lsv));
        AssertNamedSave(result, "Camp - Edited 2");
    }

    [Fact, Trait("Category", "Core")]
    public void Backup_folders_stay_unique_when_the_same_timestamp_is_reused()
    {
        using var dir = new TempDir();
        string story = Path.Combine(dir.Path, "story");
        string source = Path.Combine(story, "Tav__Camp");
        string lsv = SyntheticSave.Write(source, zlib: false, fileName: "Camp.lsv");
        string backups = Path.Combine(dir.Path, "backups");
        var service = new SaveService();

        var first = service.Export(lsv, new SaveEditRequest(), backups, story);
        var second = service.Export(lsv, new SaveEditRequest(), backups, story);

        Assert.NotEqual(first.BackupFolder, second.BackupFolder);
        Assert.True(Directory.Exists(first.BackupFolder));
        Assert.True(Directory.Exists(second.BackupFolder));
        Assert.Equal("Camp - Edited 1", first.NewSaveName);
        Assert.Equal("Camp - Edited 2", second.NewSaveName);
    }

    private static void AssertNamedSave(ExportResult result, string expected)
    {
        Assert.Equal(expected, result.NewSaveName);
        Assert.True(File.Exists(Path.Combine(result.NewSaveFolder, expected + ".lsv")));
        if (File.Exists(Path.Combine(result.NewSaveFolder, expected + ".webp"))
            || Directory.GetFiles(result.NewSaveFolder, "*.webp").Length > 0
            || Directory.GetFiles(result.NewSaveFolder, "*.WebP").Length > 0)
        {
            Assert.True(
                File.Exists(Path.Combine(result.NewSaveFolder, expected + ".webp"))
                || File.Exists(Path.Combine(result.NewSaveFolder, expected + ".WebP")));
        }

        var package = LspkPackage.Read(Path.Combine(result.NewSaveFolder, expected + ".lsv"));
        using var info = JsonDocument.Parse(package.Require("SaveInfo.json").Uncompressed);
        Assert.Equal(expected, info.RootElement.GetProperty("Save Name").GetString());
        Assert.Equal(expected, new SaveService().Load(Path.Combine(result.NewSaveFolder, expected + ".lsv")).SaveName);
    }
}
