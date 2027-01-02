using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

public class ActionResourceNameTests
{
    [Fact, Trait("Category", "Core")]
    public void Missing_game_data_shows_spaced_internal_names_and_never_a_uuid()
    {
        ActionResourceCatalog.ForgetMemoryCache();
        GameFeatCatalog.ForgetMemoryCache();
        Assert.Equal("Lay On Hands Charge", ActionResourceNames.Display("c2d059f8-7369-4701-9a4c-f85c55d04db3", null));
        Assert.Equal("Channel Divinity", ActionResourceNames.Display("028304ef-e4b7-4dfb-a7ec-cd87865cdb16", null));
        Assert.Equal("Channel Oath", ActionResourceNames.Display("c0503ecf-c3cd-4719-9cfd-05460a1db95a", null));
        Assert.Equal("Rage", ActionResourceNames.Display("6740f9f4-125d-4321-89e0-771fccd64622", null));
        Assert.Equal("Sneak Attack Charge", ActionResourceNames.Display("1531b6ec-4ba8-4b0d-8411-422d8f51855f", null));
        Assert.Equal("Interrupt Legendary Infernal Resistance", ActionResourceNames.Display("67581067-020c-4e0d-814f-963714479f8a", null));
        Assert.Equal("Action Point", ActionResourceNames.Display("734cbcfb-8922-4b6d-8330-b2a7e4c14b6a", null));
        Assert.Equal("Spell slots", ActionResourceNames.Display(ActionResourceStore.SpellSlotId, null));
        Assert.Equal("Warlock pact slots", ActionResourceNames.Display(ActionResourceStore.WarlockSlotId, null));
        Assert.Equal("Ki Point", ActionResourceNames.Display("46d3d228-04e0-4a43-9a2e-78137e858c14", null));
        Assert.Equal("Sorcery Point", ActionResourceNames.Display("46886ba5-6505-4875-a747-ac14118e1e08", null));
        Assert.Equal("Bardic Inspiration", ActionResourceNames.Display("46bbeb43-9973-40fb-a11f-e386bc425a8e", null));
        Assert.Equal("Superiority Die", ActionResourceNames.Display("f82e9e53-1391-4555-95b3-ad52c3b8e259", null));
        Assert.Equal("Wild Shape", ActionResourceNames.Display("68542019-178b-4f43-b9d3-51ab8e7b286b", null));
        Assert.Equal("Unknown resource", ActionResourceNames.Display("11111111-2222-3333-4444-555555555555", null));
        Assert.DoesNotContain("11111111-2222-3333-4444-555555555555", ActionResourceNames.Display("11111111-2222-3333-4444-555555555555", null));
        Assert.Equal("Sneak Attack Charge", ActionResourceNames.Spaced("SneakAttack_Charge"));
    }

    [Fact, Trait("Category", "Core")]
    public void Before_alert_save_resource_names_are_not_uuids()
    {
        var lsv = FindBeforeAlertSave();
        if (lsv == null) return;

        var loaded = new SaveService().Load(lsv);
        AssertNoRawResourceIds(loaded);

        var tav = loaded.Characters.Single(c => c.DisplayName == "Tav Test");
        var karlach = loaded.Characters.Single(c => c.DisplayName == "Karlach");
        var shadowheart = loaded.Characters.Single(c => c.DisplayName == "Shadowheart");
        var gale = loaded.Characters.Single(c => c.DisplayName == "Gale");
        Assert.Contains(tav.Resources, r => r.Name == "Lay On Hands Charge");
        Assert.Contains(tav.Resources, r => r.Name == "Channel Oath");
        Assert.Contains(karlach.Resources, r => r.Name == "Rage");
        Assert.Contains(shadowheart.Resources, r => r.Name == "Channel Divinity");
        Assert.Contains(gale.Resources, r => r.Name == "Arcane Recovery Point");

        var sorted = ActionResourceNames.Sort(tav.Resources, null);
        Assert.Equal(ActionResourceStore.SpellSlotId, sorted[0].ResourceId);
        Assert.True(sorted.FindIndex(r => r.ResourceId == "c2d059f8-7369-4701-9a4c-f85c55d04db3")
            < sorted.FindIndex(r => r.ResourceId == "734cbcfb-8922-4b6d-8330-b2a7e4c14b6a"));
        Assert.True(ActionResourceNames.IsBottomResource("734cbcfb-8922-4b6d-8330-b2a7e4c14b6a", null));
        Assert.True(ActionResourceNames.IsBottomResource("d6b2369d-84f0-4ca4-a3a7-62d2d192a185", null));
        Assert.False(ActionResourceNames.IsBottomResource("c2d059f8-7369-4701-9a4c-f85c55d04db3", null));
    }

    [Fact, Trait("Category", "Core")]
    public void Forest_v2_resource_names_are_not_uuids()
    {
        var lsv = FindForestV2Save();
        if (lsv == null) return;
        AssertNoRawResourceIds(new SaveService().Load(lsv));
    }

    [Fact, Trait("Category", "Core")]
    public void Game_definitions_and_english_localization_upgrade_resource_names()
    {
        using var dir = new TempDir();
        var game = WriteResourceGame(dir.Path);
        ActionResourceCatalog.ForgetMemoryCache();
        GameFeatCatalog.ForgetMemoryCache();

        var resources = ActionResourceCatalog.Read(game);
        Assert.Equal("Channel Divinity", resources["028304ef-e4b7-4dfb-a7ec-cd87865cdb16"].DisplayName);
        Assert.Equal("Lay on Hands Charge(s)", resources["c2d059f8-7369-4701-9a4c-f85c55d04db3"].DisplayName);
        Assert.Equal("Rage Charge", resources["6740f9f4-125d-4321-89e0-771fccd64622"].DisplayName);
        Assert.Equal("Action", resources["734cbcfb-8922-4b6d-8330-b2a7e4c14b6a"].DisplayName);
        Assert.Equal("Interrupt Divine Strike", resources["666eed8f-adb0-4805-a6a8-abd90ae5c7f1"].DisplayName);
        Assert.True(resources["734cbcfb-8922-4b6d-8330-b2a7e4c14b6a"].ReplenishType == "Turn");
        Assert.True(resources["67581067-020c-4e0d-814f-963714479f8a"].Hidden);

        var catalog = GameFeatCatalog.Read(game);
        Assert.Equal("Channel Divinity", ActionResourceNames.Display("028304ef-e4b7-4dfb-a7ec-cd87865cdb16", catalog));
        Assert.Equal("Lay on Hands Charge(s)", ActionResourceNames.Display("c2d059f8-7369-4701-9a4c-f85c55d04db3", catalog));
        Assert.Equal("Rage Charge", ActionResourceNames.Display("6740f9f4-125d-4321-89e0-771fccd64622", catalog));
        Assert.Equal("Infernal Resistance", ActionResourceNames.Display("67581067-020c-4e0d-814f-963714479f8a", catalog));
        Assert.Equal("Unknown resource", ActionResourceNames.Display("11111111-2222-3333-4444-555555555555", catalog));

        string cacheRoot = Path.Combine(
            UserFolders.Get(Environment.SpecialFolder.LocalApplicationData),
            "BG3 Character Editor",
            "item-cache");
        Assert.True(Directory.Exists(cacheRoot));
        Assert.Contains(Directory.GetFiles(cacheRoot, "*.json"), path => File.ReadAllText(path).Contains("Channel Divinity", StringComparison.Ordinal));

        var lsv = FindBeforeAlertSave();
        if (lsv == null) return;
        var tav = new SaveService().Load(lsv).Characters.Single(c => c.DisplayName == "Tav Test");
        var sorted = ActionResourceNames.Sort(tav.Resources, catalog);
        var labels = sorted.Select(r => ActionResourceNames.Label(r, catalog)).ToList();
        Assert.Equal("Spell slots 1", labels[0]);
        Assert.Contains("Lay on Hands Charge(s)", labels);
        Assert.Contains("Channel Oath Charge", labels);
        Assert.True(labels.IndexOf("Lay on Hands Charge(s)") < labels.IndexOf("Action"));
        Assert.DoesNotContain(labels, label => FeatNames.LooksLikeGuid(label.Split(' ')[0]));
        foreach (var label in labels)
            Assert.False(label.Contains('-') && Guid.TryParse(label, out _), label);
    }

    [Fact, Trait("Category", "Core")]
    public void Item_cache_stores_action_resource_names_with_the_item_data()
    {
        using var dir = new TempDir();
        var game = WriteItemAndResourceGame(dir.Path);
        GameItemCatalog.ForgetMemoryCache();
        ActionResourceCatalog.ForgetMemoryCache();

        var items = GameItemCatalog.Read(game);
        Assert.Contains(items, item => item.Stats == "WPN_Editor_Test_Blade");
        Assert.Equal("Channel Divinity", ActionResourceCatalog.Find("028304ef-e4b7-4dfb-a7ec-cd87865cdb16")?.DisplayName);

        string cacheRoot = Path.Combine(
            UserFolders.Get(Environment.SpecialFolder.LocalApplicationData),
            "BG3 Character Editor",
            "item-cache");
        var itemCache = Directory.GetFiles(cacheRoot, "*.json")
            .Select(File.ReadAllText)
            .FirstOrDefault(text => text.Contains("WPN_Editor_Test_Blade", StringComparison.Ordinal)
                && text.Contains("Channel Divinity", StringComparison.Ordinal));
        Assert.NotNull(itemCache);
        Assert.Contains("Lay on Hands Charge(s)", itemCache);
    }

    private static void AssertNoRawResourceIds(LoadedSave loaded)
    {
        foreach (var character in loaded.Characters)
        {
            foreach (var resource in character.Resources)
            {
                Assert.False(FeatNames.LooksLikeGuid(resource.Name), character.DisplayName + " showed a resource id.");
                Assert.DoesNotContain(resource.ResourceId, resource.Name, StringComparison.OrdinalIgnoreCase);
                string display = ActionResourceNames.Display(resource.ResourceId, null);
                Assert.False(FeatNames.LooksLikeGuid(display), character.DisplayName + " resolved a resource id.");
            }
        }
    }

    private static string WriteResourceGame(string root)
    {
        string game = Path.Combine(root, "game");
        string data = Path.Combine(game, "Data");
        string src = Path.Combine(data, "src");
        Directory.CreateDirectory(src);
        WriteFeatFiles(src);
        PackShared(data, src, includeItems: false);
        WriteEnglish(data, src);
        return game;
    }

    private static string WriteItemAndResourceGame(string root)
    {
        string game = Path.Combine(root, "game");
        string data = Path.Combine(game, "Data");
        string src = Path.Combine(data, "src");
        Directory.CreateDirectory(src);
        WriteFeatFiles(src);
        File.WriteAllText(Path.Combine(src, "Weapon.txt"), """
            new entry "WPN_Editor_Test_Blade"
            type "Weapon"
            data "Rarity" "Rare"
            """);
        WriteRootTemplates(Path.Combine(src, "_merged.lsf"));
        PackShared(data, src, includeItems: true);
        WriteEnglish(data, src);
        return game;
    }

    private static void WriteFeatFiles(string src)
    {
        File.WriteAllText(Path.Combine(src, "Feats.lsx"), """
            <?xml version="1.0" encoding="UTF-8"?>
            <save>
              <region id="Feats">
                <node id="root">
                  <children>
                    <node id="Feat">
                      <attribute id="Name" type="FixedString" value="Alert"/>
                      <attribute id="DisplayName" type="TranslatedString" value="Alert"/>
                      <attribute id="Description" type="TranslatedString" value="You gain +5 to initiative."/>
                      <attribute id="PassivesAdded" type="LSString" value="Alert"/>
                      <attribute id="UUID" type="guid" value="f57bd72c-be64-4855-9e3a-bb7d7665e656"/>
                    </node>
                  </children>
                </node>
              </region>
            </save>
            """);
        File.WriteAllText(Path.Combine(src, "ActionResourceDefinitions.lsx"), """
            <?xml version="1.0" encoding="UTF-8"?>
            <save>
              <region id="ActionResourceDefinitions">
                <node id="root">
                  <children>
                    <node id="ActionResourceDefinition">
                      <attribute id="Name" type="FixedString" value="SpellSlot"/>
                      <attribute id="DisplayName" type="TranslatedString" value="Spell slots"/>
                      <attribute id="UUID" type="guid" value="d136c5d9-0ff0-43da-acce-a74a07f8d6bf"/>
                    </node>
                    <node id="ActionResourceDefinition">
                      <attribute id="Name" type="FixedString" value="WarlockSpellSlot"/>
                      <attribute id="DisplayName" type="TranslatedString" value="Warlock pact slots"/>
                      <attribute id="UUID" type="guid" value="e9127b70-22b7-42a1-b172-d02f828f260a"/>
                    </node>
                    <node id="ActionResourceDefinition">
                      <attribute id="Name" type="FixedString" value="ChannelDivinity"/>
                      <attribute id="DisplayName" type="TranslatedString" handle="hChannelDivinityDisplay" value="ChannelDivinity"/>
                      <attribute id="ReplenishType" type="FixedString" value="ShortRest"/>
                      <attribute id="UUID" type="guid" value="028304ef-e4b7-4dfb-a7ec-cd87865cdb16"/>
                    </node>
                    <node id="ActionResourceDefinition">
                      <attribute id="Name" type="FixedString" value="LayOnHandsCharge"/>
                      <attribute id="DisplayName" type="TranslatedString" value="Lay on Hands Charge(s)"/>
                      <attribute id="ReplenishType" type="FixedString" value="Rest"/>
                      <attribute id="UUID" type="guid" value="c2d059f8-7369-4701-9a4c-f85c55d04db3"/>
                    </node>
                    <node id="ActionResourceDefinition">
                      <attribute id="Name" type="FixedString" value="ChannelOath"/>
                      <attribute id="DisplayName" type="TranslatedString" value="Channel Oath Charge"/>
                      <attribute id="UUID" type="guid" value="c0503ecf-c3cd-4719-9cfd-05460a1db95a"/>
                    </node>
                    <node id="ActionResourceDefinition">
                      <attribute id="Name" type="FixedString" value="Rage"/>
                      <attribute id="DisplayName" type="TranslatedString" value="Rage Charge"/>
                      <attribute id="UUID" type="guid" value="6740f9f4-125d-4321-89e0-771fccd64622"/>
                    </node>
                    <node id="ActionResourceDefinition">
                      <attribute id="Name" type="FixedString" value="ActionPoint"/>
                      <attribute id="DisplayName" type="TranslatedString" value="Action"/>
                      <attribute id="ReplenishType" type="FixedString" value="Turn"/>
                      <attribute id="UUID" type="guid" value="734cbcfb-8922-4b6d-8330-b2a7e4c14b6a"/>
                    </node>
                    <node id="ActionResourceDefinition">
                      <attribute id="Name" type="FixedString" value="Movement"/>
                      <attribute id="DisplayName" type="TranslatedString" value="Movement Speed"/>
                      <attribute id="ReplenishType" type="FixedString" value="Turn"/>
                      <attribute id="UUID" type="guid" value="d6b2369d-84f0-4ca4-a3a7-62d2d192a185"/>
                    </node>
                    <node id="ActionResourceDefinition">
                      <attribute id="Name" type="FixedString" value="Interrupt_Legendary_InfernalResistance"/>
                      <attribute id="DisplayName" type="TranslatedString" value="Infernal Resistance"/>
                      <attribute id="IsHidden" type="bool" value="True"/>
                      <attribute id="UUID" type="guid" value="67581067-020c-4e0d-814f-963714479f8a"/>
                    </node>
                    <node id="ActionResourceDefinition">
                      <attribute id="Name" type="FixedString" value="Interrupt_DivineStrike"/>
                      <attribute id="DisplayName" type="TranslatedString" value="%%% EMPTY"/>
                      <attribute id="IsHidden" type="bool" value="True"/>
                      <attribute id="ReplenishType" type="FixedString" value="Turn"/>
                      <attribute id="UUID" type="guid" value="666eed8f-adb0-4805-a6a8-abd90ae5c7f1"/>
                    </node>
                  </children>
                </node>
              </region>
            </save>
            """);
    }

    private static void PackShared(string data, string src, bool includeItems)
    {
        var build = new LSLib.LS.PackageBuildData
        {
            Version = LSLib.LS.Enums.PackageVersion.V18,
            Compression = LSLib.LS.CompressionMethod.LZ4
        };
        build.Files.Add(LSLib.LS.PackageBuildInputFile.CreateFromFilesystem(Path.Combine(src, "Feats.lsx"), "Public/Shared/Feats/Feats.lsx"));
        build.Files.Add(LSLib.LS.PackageBuildInputFile.CreateFromFilesystem(Path.Combine(src, "ActionResourceDefinitions.lsx"), "Public/Shared/ActionResourceDefinitions/ActionResourceDefinitions.lsx"));
        if (includeItems)
        {
            build.Files.Add(LSLib.LS.PackageBuildInputFile.CreateFromFilesystem(Path.Combine(src, "Weapon.txt"), "Public/Shared/Stats/Generated/Data/Weapon.txt"));
            build.Files.Add(LSLib.LS.PackageBuildInputFile.CreateFromFilesystem(Path.Combine(src, "_merged.lsf"), "Public/Shared/RootTemplates/_merged.lsf"));
        }
        using var writer = LSLib.LS.PackageWriterFactory.Create(build, Path.Combine(data, "Shared.pak"));
        writer.Write();
    }

    private static void WriteEnglish(string data, string src)
    {
        string locaDir = Path.Combine(data, "Localization");
        Directory.CreateDirectory(locaDir);
        string locaPath = Path.Combine(src, "english.loca");
        var loca = new LSLib.LS.LocaResource
        {
            Entries = new List<LSLib.LS.LocalizedText>
            {
                new() { Key = "hChannelDivinityDisplay", Version = 1, Text = "Channel Divinity" }
            }
        };
        LSLib.LS.LocaUtils.Save(loca, locaPath, LSLib.LS.LocaFormat.Loca);
        var build = new LSLib.LS.PackageBuildData
        {
            Version = LSLib.LS.Enums.PackageVersion.V18,
            Compression = LSLib.LS.CompressionMethod.LZ4
        };
        build.Files.Add(LSLib.LS.PackageBuildInputFile.CreateFromFilesystem(locaPath, "Localization/English/english.loca"));
        using var writer = LSLib.LS.PackageWriterFactory.Create(build, Path.Combine(locaDir, "English.pak"));
        writer.Write();
    }

    private static void WriteRootTemplates(string path)
    {
        var resource = new LSLib.LS.Resource();
        resource.Metadata.MajorVersion = 4;
        resource.Metadata.MinorVersion = 1;
        var region = new LSLib.LS.Region { Name = "Templates", RegionName = "Templates" };
        var node = new LSLib.LS.Node { Name = "GameObjects" };
        node.Attributes["MapKey"] = new LSLib.LS.NodeAttribute(LSLib.LS.AttributeType.FixedString) { Value = "aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0001" };
        node.Attributes["Type"] = new LSLib.LS.NodeAttribute(LSLib.LS.AttributeType.FixedString) { Value = "item" };
        node.Attributes["CanBePickedUp"] = new LSLib.LS.NodeAttribute(LSLib.LS.AttributeType.Bool) { Value = true };
        node.Attributes["Stats"] = new LSLib.LS.NodeAttribute(LSLib.LS.AttributeType.FixedString) { Value = "WPN_Editor_Test_Blade" };
        node.Attributes["DisplayName"] = new LSLib.LS.NodeAttribute(LSLib.LS.AttributeType.TranslatedString)
        {
            Value = new LSLib.LS.TranslatedString { Handle = "hEditorTestBlade", Value = "Editor Test Blade" }
        };
        node.Parent = region;
        region.AppendChild(node);
        resource.Regions["Templates"] = region;
        using var output = File.Create(path);
        var writer = new LSLib.LS.LSFWriter(output)
        {
            Version = LSLib.LS.Enums.LSFVersion.VerBG3Patch3,
            MetadataFormat = LSLib.LS.LSFMetadataFormat.None2,
            Compression = LSLib.LS.CompressionMethod.None
        };
        writer.Write(resource);
    }

    private static string? FindBeforeAlertSave()
    {
        var lsv = Environment.GetEnvironmentVariable("BG3_BEFORE_ALERT_SAVE");
        if (!string.IsNullOrWhiteSpace(lsv) && File.Exists(lsv)) return lsv;
        return File.Exists("/tmp/alert-pair/before/before-alert.lsv") ? "/tmp/alert-pair/before/before-alert.lsv" : null;
    }

    private static string? FindForestV2Save()
    {
        var lsv = Environment.GetEnvironmentVariable("BG3_FOREST_V2_SAVE");
        if (!string.IsNullOrWhiteSpace(lsv) && File.Exists(lsv)) return lsv;
        foreach (var candidate in new[] { "/tmp/forest-v2b/forest-3h19m-v2.lsv", "/tmp/forest-v2/forest-3h19m-v2.lsv" })
        {
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }
}
