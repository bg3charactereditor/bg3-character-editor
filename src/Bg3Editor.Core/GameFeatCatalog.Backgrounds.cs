using System.Xml.Linq;
using LSLib.LS;

namespace Bg3Editor.Core;

public sealed partial class GameFeatCatalog
{
    /// <summary>
    /// Reads the backgrounds the installed game lists (Public/*/Backgrounds/Backgrounds.lsx or .lsf):
    /// id, English name, passive and tags. Later packages override earlier ones, as in the game.
    /// </summary>
    public static List<GameBackground> ReadBackgrounds(string gameFolder)
    {
        if (!GameInstall.LooksLikeGameFolder(gameFolder))
            throw new SaveFormatException("That folder does not look like a Baldur's Gate 3 install.");
        string data = GameInstall.DataFolder(gameFolder);
        var loca = ReadLocalization(data);
        var found = new Dictionary<string, GameBackground>(StringComparer.OrdinalIgnoreCase);
        foreach (var pak in PackageOrder(data))
        {
            try
            {
                using var package = new PackageReader().Read(pak);
                foreach (var file in package.Files)
                {
                    string name = file.Name.Replace('\\', '/');
                    string leaf = Path.GetFileNameWithoutExtension(name);
                    if (!name.Contains("/Backgrounds/", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!leaf.Equals("Backgrounds", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!name.EndsWith(".lsx", StringComparison.OrdinalIgnoreCase) && !name.EndsWith(".lsf", StringComparison.OrdinalIgnoreCase)) continue;
                    byte[] bytes;
                    try { bytes = ReadFile(file); }
                    catch { continue; }
                    foreach (var background in ParseBackgrounds(bytes, name, loca))
                        found[background.Id] = background;
                }
            }
            catch
            {
                // A package that cannot be read is skipped.
            }
        }
        return found.Values.ToList();
    }

    internal static List<GameBackground> ParseBackgrounds(byte[] bytes, string name, Dictionary<string, string> loca)
    {
        var result = new List<GameBackground>();
        if (name.EndsWith(".lsx", StringComparison.OrdinalIgnoreCase) || LooksLikeXml(bytes))
        {
            try
            {
                var doc = XDocument.Parse(DecodeText(bytes));
                foreach (var node in doc.Descendants("node"))
                {
                    if (!string.Equals((string?)node.Attribute("id"), "Background", StringComparison.OrdinalIgnoreCase)) continue;
                    string Attr(string id) => node.Elements("attribute").FirstOrDefault(a => (string?)a.Attribute("id") == id) is { } a ? ((string?)a.Attribute("value") ?? "") : "";
                    string Handle(string id) => node.Elements("attribute").FirstOrDefault(a => (string?)a.Attribute("id") == id) is { } a ? ((string?)a.Attribute("handle") ?? "") : "";
                    string uuid = Attr("UUID");
                    if (!LooksLikeGuid(uuid)) continue;
                    var tags = node.Descendants("node")
                        .Where(n => string.Equals((string?)n.Attribute("id"), "Tags", StringComparison.OrdinalIgnoreCase))
                        .SelectMany(n => n.Elements("attribute").Where(a => (string?)a.Attribute("id") == "Object"))
                        .Select(a => ((string?)a.Attribute("value") ?? "").ToLowerInvariant())
                        .Where(LooksLikeGuid)
                        .ToList();
                    result.Add(new GameBackground
                    {
                        Id = uuid.ToLowerInvariant(),
                        DisplayName = Localized(Attr("DisplayName"), Handle("DisplayName"), loca, ""),
                        Passives = Attr("Passives"),
                        Tags = tags
                    });
                }
            }
            catch
            {
                // A file that is not readable XML is skipped.
            }
            return result;
        }

        try
        {
            using var stream = new MemoryStream(bytes);
            using var reader = new LSLib.LS.LSFReader(stream);
            var resource = reader.Read();
            var settings = new NodeSerializationSettings();
            foreach (var region in resource.Regions.Values)
                CollectBackgrounds(region, settings, loca, result);
        }
        catch
        {
            // A file that is not readable LSF is skipped.
        }
        return result;
    }

    private static void CollectBackgrounds(Node node, NodeSerializationSettings settings, Dictionary<string, string> loca, List<GameBackground> result)
    {
        if (node.Name == "Background")
        {
            string Value(string id)
            {
                if (!node.Attributes.TryGetValue(id, out var attribute)) return "";
                try
                {
                    return attribute.Type == AttributeType.UUID ? attribute.AsGuid(false).ToString() : attribute.AsString(settings).Trim();
                }
                catch { return ""; }
            }
            string handle = node.Attributes.TryGetValue("DisplayName", out var display) && display.Value is TranslatedString translated ? translated.Handle ?? "" : "";
            string uuid = Value("UUID");
            if (LooksLikeGuid(uuid))
            {
                var tags = new List<string>();
                if (node.Children.TryGetValue("Tags", out var tagNodes))
                {
                    foreach (var tagNode in tagNodes)
                    {
                        if (!tagNode.Attributes.TryGetValue("Object", out var obj)) continue;
                        try
                        {
                            string id = obj.Type == AttributeType.UUID ? obj.AsGuid(false).ToString() : obj.AsString(settings).Trim();
                            if (LooksLikeGuid(id)) tags.Add(id.ToLowerInvariant());
                        }
                        catch { }
                    }
                }
                result.Add(new GameBackground
                {
                    Id = uuid.ToLowerInvariant(),
                    DisplayName = Localized(Value("DisplayName"), handle, loca, ""),
                    Passives = Value("Passives"),
                    Tags = tags
                });
            }
        }
        foreach (var children in node.Children.Values)
            foreach (var child in children)
                CollectBackgrounds(child, settings, loca, result);
    }
}
