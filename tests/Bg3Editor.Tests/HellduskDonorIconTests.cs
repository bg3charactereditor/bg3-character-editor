using System.Security.Cryptography;
using Bg3Editor.Core;
using LSLib.LS;
using Xunit;

namespace Bg3Editor.Tests;

/// <summary>
/// The game-made Blighted Village save has four Helldusk Boots whose visual
/// record points its icon at unrelated text, while their icon record carries
/// the real icon. Copying one of them unchanged made the icon safety check
/// refuse the new boots. Those copies must not be used as exact donors.
/// </summary>
public class HellduskDonorIconTests
{
    private const string TavTest = "/tmp/bg3-test-saves/tavtest.lsv";
    private const string Wyll = "/tmp/bg3-test-saves/wyll-story-tags.lsv";
    private const string Boots = "bc82f909-ade5-4ada-9b94-cec7ca1d4a68";
    private const string BootsIcon = "Generated_MAG_Infernal_Metal_Boots_Magic";

    [Fact, Trait("Category", "Core")]
    public void Helldusk_boots_add_to_the_Tav_Test_save_with_the_catalog_icon()
    {
        foreach (var character in new[] { "Gale", "Lae'zel" })
            CheckBootsFor(character);
    }

    private void CheckBootsFor(string character)
    {
        if (!File.Exists(TavTest)) return;
        var (before, after, added) = AddBoots(TavTest, character);
        Assert.True(before.Count(v => v != BootsIcon) >= 1, "the source save should hold a boots copy with the odd visual icon");
        Assert.Single(added);
        Assert.Equal(BootsIcon, added[0]);
        // The existing copies are left exactly as they were.
        foreach (var v in before) Assert.Contains(v, after);
        Assert.Equal(before.Count + 1, after.Count);
    }

    [Fact, Trait("Category", "Core")]
    public void Helldusk_boots_still_add_to_the_Wyll_save()
    {
        if (!File.Exists(Wyll)) return;
        var (before, _, added) = AddBoots(Wyll, "Wyll");
        Assert.All(before, v => Assert.Equal(BootsIcon, v));
        Assert.Single(added);
        Assert.Equal(BootsIcon, added[0]);
    }

    private static (List<string> Before, List<string> After, List<string> Added) AddBoots(string source, string character)
    {
        using var dir = new TempDir();
        var folder = Path.Combine(dir.Path, "story", "Source");
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, Path.GetFileName(source));
        File.Copy(source, copy);
        var hash = SHA256.HashData(File.ReadAllBytes(copy));
        var before = BootsVisualIcons(copy, out var beforeIds);

        var loaded = new SaveService().Load(copy);
        var hero = loaded.Characters.Single(c => c.DisplayName == character);
        var result = new SaveService().Export(copy, new SaveEditRequest
        {
            NewSaveName = "Helldusk Donor Test",
            Characters =
            {
                new CharacterEdit
                {
                    EntityId = hero.EntityId,
                    AddedItems = new() { new ItemAddition { Stats = "MAG_Infernal_Metal_Boots", Template = Boots, DisplayName = "Helldusk Boots", Amount = 1 } }
                }
            }
        }, Path.Combine(dir.Path, "backups"), Path.Combine(dir.Path, "story-out"));

        Assert.Empty(result.SkippedItems);
        Assert.Equal(1, result.ItemsAdded);
        Assert.Equal(hash, SHA256.HashData(File.ReadAllBytes(copy)));
        var edited = Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv");
        var after = BootsVisualIcons(edited, out var afterIds);
        var added = afterIds.Where(kv => !beforeIds.ContainsKey(kv.Key)).Select(kv => kv.Value).ToList();
        return (before, after, added);
    }

    private static List<string> BootsVisualIcons(string save, out Dictionary<string, string> byEntity)
    {
        var package = LspkPackage.Read(save);
        var globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
        var blob = NewAgeBlob.FromGlobals(globals);
        byEntity = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in ItemAdder.ReadFactoryItems(globals))
        {
            if (!item.Template.Equals(Boots, StringComparison.OrdinalIgnoreCase)) continue;
            if (!blob.EntityIndex.TryGetValue(item.EntityId, out int entity)) continue;
            if (!blob.TryOwnerRow("game.visual.v5.GameObjectVisualComponent", entity, out int row)) continue;
            var visual = blob.Row("game.visual.v5.GameObjectVisualComponent", row);
            uint length = BinaryUtil.U32(visual, 40);
            byEntity[item.EntityId] = System.Text.Encoding.ASCII.GetString(blob.ReadData(BinaryUtil.U64(visual, 32), (int)length));
        }
        return byEntity.Values.ToList();
    }
}
