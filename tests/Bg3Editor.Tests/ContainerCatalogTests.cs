using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

public class ContainerCatalogTests
{
    [Fact, Trait("Category", "Core")]
    public void Root_templates_inherit_container_flags_from_their_parent()
    {
        using var dir = new TempDir();
        string game = Path.Combine(dir.Path, "Baldurs Gate 3");
        WriteContainerGame(game);
        GameItemCatalog.ForgetMemoryCache();

        var items = GameItemCatalog.Read(game);
        var inherited = Assert.Single(items, item => item.Template == "aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0202");
        Assert.Equal("OBJ_GenericLootItem", inherited.Stats);
        Assert.True(inherited.InventoryType);
        Assert.False(inherited.ContainerAutoAddOnPickup);
        Assert.Equal("container", ItemKind.Of(new CatalogItem
        {
            Stats = inherited.Stats,
            Template = inherited.Template,
            DisplayName = inherited.DisplayName,
            Stackable = inherited.Stackable,
            FromGame = true,
            Icon = inherited.Icon,
            InventoryType = inherited.InventoryType,
            ContainerAutoAddOnPickup = inherited.ContainerAutoAddOnPickup
        }));

        var autoAdd = Assert.Single(items, item => item.Template == "aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0204");
        Assert.Equal("OBJ_GenericLootItem", autoAdd.Stats);
        Assert.False(autoAdd.InventoryType);
        Assert.True(autoAdd.ContainerAutoAddOnPickup);
        Assert.Equal("container", ItemKind.Of(new CatalogItem
        {
            Stats = autoAdd.Stats,
            Template = autoAdd.Template,
            DisplayName = autoAdd.DisplayName,
            Stackable = autoAdd.Stackable,
            FromGame = true,
            InventoryType = autoAdd.InventoryType,
            ContainerAutoAddOnPickup = autoAdd.ContainerAutoAddOnPickup
        }));

        var ordinary = Assert.Single(items, item => item.Template == "aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0205");
        Assert.Equal("OBJ_GenericLootItem", ordinary.Stats);
        Assert.False(ordinary.InventoryType);
        Assert.False(ordinary.ContainerAutoAddOnPickup);
        Assert.Equal("object", ItemKind.Of(ordinary.Stats, "", "Object", ordinary.Icon));

        var overridden = Assert.Single(items, item => item.Template == "aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0206");
        Assert.False(overridden.InventoryType);
        Assert.Equal("object", ItemKind.Of(new CatalogItem
        {
            Stats = overridden.Stats,
            Template = overridden.Template,
            DisplayName = overridden.DisplayName,
            Stackable = overridden.Stackable,
            FromGame = true,
            InventoryType = overridden.InventoryType
        }));
    }

    private static void WriteContainerGame(string gameFolder)
    {
        string data = Path.Combine(gameFolder, "Data");
        Directory.CreateDirectory(data);
        string src = Path.Combine(data, "src");
        Directory.CreateDirectory(src);

        string statsPath = Path.Combine(src, "Object.txt");
        File.WriteAllText(statsPath, """
            new entry "OBJ_GenericLootItem"
            type "Object"
            data "Rarity" "Common"
            data "MaxStackAmount" "1"
            """);

        string lsfPath = Path.Combine(data, "_merged.lsf");
        var resource = new LSLib.LS.Resource();
        resource.Metadata.MajorVersion = 4;
        resource.Metadata.MinorVersion = 1;
        var region = new LSLib.LS.Region { Name = "Templates", RegionName = "Templates" };

        var inventoryParent = Template("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0201", "", "", inventoryType: true);
        var inventoryChild = Template("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0202", "aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0201", "OBJ_GenericLootItem");
        var autoParent = Template("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0203", "", "", autoAdd: true);
        var autoChild = Template("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0204", "aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0203", "OBJ_GenericLootItem");
        var ordinary = Template("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0205", "", "OBJ_GenericLootItem");
        var overridden = Template("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0206", "aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0201", "OBJ_GenericLootItem", inventoryType: false);
        foreach (var node in new[] { inventoryParent, inventoryChild, autoParent, autoChild, ordinary, overridden })
        {
            node.Parent = region;
            region.AppendChild(node);
        }
        resource.Regions["Templates"] = region;

        using (var output = File.Create(lsfPath))
        {
            var writer = new LSLib.LS.LSFWriter(output)
            {
                Version = LSLib.LS.Enums.LSFVersion.VerBG3Patch3,
                MetadataFormat = LSLib.LS.LSFMetadataFormat.None2,
                Compression = LSLib.LS.CompressionMethod.None
            };
            writer.Write(resource);
        }

        var build = new LSLib.LS.PackageBuildData
        {
            Version = LSLib.LS.Enums.PackageVersion.V18,
            Compression = LSLib.LS.CompressionMethod.LZ4
        };
        build.Files.Add(LSLib.LS.PackageBuildInputFile.CreateFromFilesystem(statsPath, "Public/Shared/Stats/Generated/Data/Object.txt"));
        build.Files.Add(LSLib.LS.PackageBuildInputFile.CreateFromFilesystem(lsfPath, "Public/Shared/RootTemplates/_merged.lsf"));
        using var pack = LSLib.LS.PackageWriterFactory.Create(build, Path.Combine(data, "Shared.pak"));
        pack.Write();
    }

    private static LSLib.LS.Node Template(string mapKey, string parent, string stats, bool? inventoryType = null, bool? autoAdd = null)
    {
        var node = new LSLib.LS.Node { Name = "GameObjects" };
        node.Attributes["MapKey"] = new LSLib.LS.NodeAttribute(LSLib.LS.AttributeType.FixedString) { Value = mapKey };
        node.Attributes["Type"] = new LSLib.LS.NodeAttribute(LSLib.LS.AttributeType.FixedString) { Value = "item" };
        node.Attributes["CanBePickedUp"] = new LSLib.LS.NodeAttribute(LSLib.LS.AttributeType.Bool) { Value = true };
        if (!string.IsNullOrWhiteSpace(parent))
            node.Attributes["ParentTemplateId"] = new LSLib.LS.NodeAttribute(LSLib.LS.AttributeType.FixedString) { Value = parent };
        if (!string.IsNullOrWhiteSpace(stats))
            node.Attributes["Stats"] = new LSLib.LS.NodeAttribute(LSLib.LS.AttributeType.FixedString) { Value = stats };
        if (inventoryType != null)
            node.Attributes["InventoryType"] = new LSLib.LS.NodeAttribute(LSLib.LS.AttributeType.Bool) { Value = inventoryType.Value };
        if (autoAdd != null)
            node.Attributes["ContainerAutoAddOnPickup"] = new LSLib.LS.NodeAttribute(LSLib.LS.AttributeType.Bool) { Value = autoAdd.Value };
        return node;
    }
}
