namespace Bg3Editor.Core;

/// <summary>
/// Drops templates that the game cannot use as a normal carried item.
/// Twelve DONOTUSE templates that already loaded in game stay available.
/// Fourteen cut or unwanted templates stay out of the catalog.
/// </summary>
public static class ItemCatalogFilter
{
    public const string TollCollectorTemplate = "def9e410-c2a3-4132-a38c-f7dc436679ad";

    private static readonly HashSet<string> WorkingDoNotUse = new(StringComparer.OrdinalIgnoreCase)
    {
        "0df06118-c4c3-4521-a6f5-f94ead4abb6c",
        "17f828a4-5684-42dd-9f08-ff99ba43358a",
        "1ada79f3-5993-4be2-908e-d397c395905a",
        "5314d1eb-5771-47b5-80a7-2ee093ef4618",
        "58142e85-57d4-4bdf-b7f1-04f5804bcce6",
        "5d2e1c40-e85e-4027-aefe-b9731a2de2c9",
        "71efff8a-d8fe-4aeb-8ea6-22d076021fca",
        "7c74470b-1c17-41cb-9c2d-b41b49638085",
        "98ed535a-269e-42a9-a488-e57976729319",
        "bc5c0bcf-144f-46ed-bcde-e6bd1225efb9",
        "ce8a15ef-be30-4af1-9ecb-ebfcf8b637a9",
        "f75e153a-e357-49f9-9f51-0bfeffb8e00f"
    };

    private static readonly HashSet<string> DroppedTemplates = new(StringComparer.OrdinalIgnoreCase)
    {
        "11ae855e-c30b-4cb1-b1c7-9f71d9252f5d",
        "82d1c904-861b-4c76-8df6-2643b46dbb81",
        "fb08eef6-f6a0-454e-ab14-c1470f3ba18d",
        "5557cbf6-ce24-48de-beed-3be1a77e1c82",
        "e292c502-b116-4a46-a232-dd53f7838f6f",
        "d31af642-ae35-4f22-b7a6-100f3048be33",
        "f746397f-c489-4121-8499-40017981e290",
        "25fea821-5ec1-4052-bd6c-60c249e72a79",
        "db1675d9-5147-4201-b243-a9ee9540cbb8",
        "8cc1c07f-398c-42fb-9cdf-76ef052bdaa6",
        "2f900203-cbe9-4b6c-8d63-1a9a873a13ff",
        "5ffe11b1-4949-47cd-ab49-80053db261f9",
        "1fd5d25c-806e-44ea-9f52-20df63a44e98",
        "10b6acda-aa4e-46b1-aa9a-e45ab914a28d"
    };

    public static bool IsExcluded(string template, string stats, string displayName, string slot = "", string templateName = "")
    {
        if (DroppedTemplates.Contains(template)) return true;
        if (ItemShapeData.IsRefused(template)) return true;
        if (template.Equals(TollCollectorTemplate, StringComparison.OrdinalIgnoreCase)) return true;
        if (stats.Equals("TWN_TollCollector_ArmorPart_Arm_L", StringComparison.OrdinalIgnoreCase)) return true;

        if (ContainsDoNotUse(template) || ContainsDoNotUse(stats) || ContainsDoNotUse(displayName) || ContainsDoNotUse(templateName))
            return !WorkingDoNotUse.Contains(template);

        if (IsBelt(stats, displayName, slot, templateName)) return true;
        if (IsUnimplementedDartOrSling(stats, templateName)) return true;
        if (IsUnimplementedCoin(stats, displayName, templateName)) return true;
        return false;
    }

    public static bool IsExcluded(CatalogItem item) =>
        IsExcluded(item.Template, item.Stats, item.DisplayName, item.Slot);

    public static void RefuseIfExcluded(CatalogItem item)
    {
        if (!IsExcluded(item)) return;
        throw new SaveFormatException($"{item.DisplayName} is not an item this editor can add.");
    }

    private static bool ContainsDoNotUse(string value) =>
        !string.IsNullOrWhiteSpace(value) && value.Contains("DONOTUSE", StringComparison.OrdinalIgnoreCase);

    private static bool IsBelt(string stats, string displayName, string slot, string templateName)
    {
        if (slot.Equals("Belt", StringComparison.OrdinalIgnoreCase)) return true;
        if (stats.StartsWith("ARM_Belt", StringComparison.OrdinalIgnoreCase)) return true;
        if (templateName.StartsWith("ARM_Belt", StringComparison.OrdinalIgnoreCase)) return true;
        return displayName.Equals("Belt", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsUnimplementedDartOrSling(string stats, string templateName) =>
        IsDartOrSling(stats) || IsDartOrSling(templateName);

    private static bool IsDartOrSling(string value) =>
        value.StartsWith("WPN_Dart", StringComparison.OrdinalIgnoreCase)
        || value.StartsWith("WPN_Sling", StringComparison.OrdinalIgnoreCase);

    private static bool IsUnimplementedCoin(string stats, string displayName, string templateName)
    {
        string text = stats + " " + displayName + " " + templateName;
        if (!text.Contains("Coin", StringComparison.OrdinalIgnoreCase)) return false;
        return text.Contains("Copper", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Silver", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Electrum", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Platinum", StringComparison.OrdinalIgnoreCase);
    }
}
