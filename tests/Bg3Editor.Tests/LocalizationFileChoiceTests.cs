using System.Reflection;
using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

/// <summary>
/// English.pak in the installed game also contains small gender-variant files whose names end in
/// "english.loca" (for example Localization/English/Gender/Female/english.loca). They come before the
/// real Localization/English/english.loca and are empty, so picking the first match lost every
/// translated name: items showed names like "MAG Infernal Metal Boots" and searching "Helldusk Boots"
/// found nothing.
/// </summary>
public class LocalizationFileChoiceTests
{
    private const BindingFlags All = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

    private static string WriteLoca(string dir, string name, params (string Key, string Text)[] entries)
    {
        string path = Path.Combine(dir, name);
        var loca = new LSLib.LS.LocaResource
        {
            Entries = entries.Select(e => new LSLib.LS.LocalizedText { Key = e.Key, Version = 1, Text = e.Text }).ToList()
        };
        LSLib.LS.LocaUtils.Save(loca, path, LSLib.LS.LocaFormat.Loca);
        return path;
    }

    private static string WriteGameData(string root)
    {
        string data = Path.Combine(root, "Data");
        string locaDir = Path.Combine(data, "Localization");
        Directory.CreateDirectory(locaDir);
        string empty = WriteLoca(root, "empty.loca");
        string real = WriteLoca(root, "real.loca", ("hHellduskBoots", "Helldusk Boots"), ("hPotionHealing", "Potion of Healing"));
        var build = new LSLib.LS.PackageBuildData
        {
            Version = LSLib.LS.Enums.PackageVersion.V18,
            Compression = LSLib.LS.CompressionMethod.LZ4
        };
        // Same order as the installed game: the gender-variant files first, the real file last.
        build.Files.Add(LSLib.LS.PackageBuildInputFile.CreateFromFilesystem(empty, "Localization/English/english_to_F.loca"));
        build.Files.Add(LSLib.LS.PackageBuildInputFile.CreateFromFilesystem(empty, "Localization/English/Gender/Female/english.loca"));
        build.Files.Add(LSLib.LS.PackageBuildInputFile.CreateFromFilesystem(real, "Localization/English/english.loca"));
        using var writer = LSLib.LS.PackageWriterFactory.Create(build, Path.Combine(locaDir, "English.pak"));
        writer.Write();
        return data;
    }

    [Theory, Trait("Category", "Core")]
    [InlineData(typeof(GameItemCatalog))]
    [InlineData(typeof(GameFeatCatalog))]
    [InlineData(typeof(ActionResourceCatalog))]
    public void English_localization_reads_the_main_file_not_an_empty_gender_variant(Type catalogType)
    {
        string root = Path.Combine(Path.GetTempPath(), "bg3-loca-choice-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string data = WriteGameData(root);
            var read = catalogType.GetMethod("ReadLocalization", All)!;
            var map = (System.Collections.IDictionary)read.Invoke(null, new object[] { data })!;
            Assert.Equal("Helldusk Boots", map["hHellduskBoots"]);
            Assert.Equal("Potion of Healing", map["hPotionHealing"]);
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }
}
