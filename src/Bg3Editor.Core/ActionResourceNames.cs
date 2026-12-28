namespace Bg3Editor.Core;

/// <summary>
/// Turns a stored action-resource GUID into the name the game shows.
/// A raw UUID is never returned.
/// </summary>
public static class ActionResourceNames
{
    public const string Unknown = "Unknown resource";

    private static readonly Dictionary<string, VanillaResource> Vanilla = new(StringComparer.OrdinalIgnoreCase)
    {
        ["734cbcfb-8922-4b6d-8330-b2a7e4c14b6a"] = new("ActionPoint", Turn: true, Hidden: false),
        ["420c8df5-45c2-4253-93c2-7ec44e127930"] = new("BonusActionPoint", Turn: true, Hidden: false),
        ["45ff0f48-b210-4024-972f-b64a44dc6985"] = new("ReactionActionPoint", Turn: true, Hidden: false),
        ["d6b2369d-84f0-4ca4-a3a7-62d2d192a185"] = new("Movement", Turn: true, Hidden: false),
        ["d136c5d9-0ff0-43da-acce-a74a07f8d6bf"] = new("SpellSlot", Turn: false, Hidden: false),
        ["e9127b70-22b7-42a1-b172-d02f828f260a"] = new("WarlockSpellSlot", Turn: false, Hidden: false),
        ["77fcde9b-9cda-4fbc-8806-393e26b2f3e1"] = new("ShadowSpellSlot", Turn: false, Hidden: false),
        ["028304ef-e4b7-4dfb-a7ec-cd87865cdb16"] = new("ChannelDivinity", Turn: false, Hidden: false),
        ["c0503ecf-c3cd-4719-9cfd-05460a1db95a"] = new("ChannelOath", Turn: false, Hidden: false),
        ["c2d059f8-7369-4701-9a4c-f85c55d04db3"] = new("LayOnHandsCharge", Turn: false, Hidden: false),
        ["6740f9f4-125d-4321-89e0-771fccd64622"] = new("Rage", Turn: false, Hidden: false),
        ["46d3d228-04e0-4a43-9a2e-78137e858c14"] = new("KiPoint", Turn: false, Hidden: false),
        ["46886ba5-6505-4875-a747-ac14118e1e08"] = new("SorceryPoint", Turn: false, Hidden: false),
        ["46bbeb43-9973-40fb-a11f-e386bc425a8e"] = new("BardicInspiration", Turn: false, Hidden: false),
        ["f82e9e53-1391-4555-95b3-ad52c3b8e259"] = new("SuperiorityDie", Turn: false, Hidden: false),
        ["68542019-178b-4f43-b9d3-51ab8e7b286b"] = new("WildShape", Turn: false, Hidden: false),
        ["74737a08-7a77-457b-9740-ae363be2b80f"] = new("ArcaneRecoveryPoint", Turn: false, Hidden: false),
        ["d1abb9dc-817c-4a4c-8044-d86c6670b937"] = new("NaturalRecoveryPoint", Turn: false, Hidden: false),
        ["1531b6ec-4ba8-4b0d-8411-422d8f51855f"] = new("SneakAttack_Charge", Turn: true, Hidden: true),
        ["666eed8f-adb0-4805-a6a8-abd90ae5c7f1"] = new("Interrupt_DivineStrike", Turn: true, Hidden: true),
        ["8052b721-3a96-4baf-82c0-6dfa27da6c05"] = new("Interrupt_Indomitable", Turn: false, Hidden: true),
        ["67581067-020c-4e0d-814f-963714479f8a"] = new("Interrupt_Legendary_InfernalResistance", Turn: false, Hidden: true),
        ["a24ca5e2-01e1-48fd-a4c8-79b8817f0a18"] = new("ShortRestPoint", Turn: false, Hidden: false),
        ["a9c98304-08e7-44b5-aaf9-da2ef5a50672"] = new("InspirationPoint", Turn: false, Hidden: false),
        ["8b047f9c-ed68-4e00-87e0-c7eded6dcf09"] = new("TadpolePowerPoint", Turn: false, Hidden: false)
    };

    private static readonly HashSet<string> TurnNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "ActionPoint", "BonusActionPoint", "ReactionActionPoint", "Movement", "SneakAttack_Charge"
    };

    public static string Display(string? resourceId, GameFeatCatalog? catalog)
    {
        if (string.IsNullOrWhiteSpace(resourceId)) return Unknown;

        var known = Lookup(resourceId, catalog);
        if (known != null)
        {
            if (IsReadable(known.DisplayName) && known.DisplayName != "%%% EMPTY")
                return known.DisplayName;
            if (IsReadable(known.Name))
                return SlotDisplay(known.Name) ?? Spaced(known.Name);
        }

        string? fromCatalog = catalog?.ResourceName(resourceId);
        if (IsReadable(fromCatalog) && fromCatalog != "%%% EMPTY")
            return fromCatalog!;

        if (Vanilla.TryGetValue(resourceId, out var vanilla))
            return SlotDisplay(vanilla.Name) ?? Spaced(vanilla.Name);
        if (IsReadable(resourceId) && !FeatNames.LooksLikeGuid(resourceId))
            return SlotDisplay(resourceId) ?? Spaced(resourceId);
        return Unknown;
    }

    public static string InternalName(string? resourceId, GameFeatCatalog? catalog)
    {
        if (string.IsNullOrWhiteSpace(resourceId)) return "";
        var known = Lookup(resourceId, catalog);
        if (known != null && IsReadable(known.Name)) return known.Name;
        if (Vanilla.TryGetValue(resourceId, out var vanilla)) return vanilla.Name;
        return FeatNames.LooksLikeGuid(resourceId) ? "" : resourceId;
    }

    public static bool IsSpellSlot(string resourceId, GameFeatCatalog? catalog)
    {
        string name = InternalName(resourceId, catalog);
        return name is "SpellSlot" or "WarlockSpellSlot" or "ShadowSpellSlot"
            || resourceId.Equals(ActionResourceStore.SpellSlotId, StringComparison.OrdinalIgnoreCase)
            || resourceId.Equals(ActionResourceStore.WarlockSlotId, StringComparison.OrdinalIgnoreCase)
            || resourceId.Equals(ActionResourceStore.ShadowSlotId, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsBottomResource(string resourceId, GameFeatCatalog? catalog)
    {
        var known = Lookup(resourceId, catalog);
        if (known != null)
        {
            if (known.Hidden || !known.ShowOnActionResourcePanel) return true;
            if (known.ReplenishType.Equals("Turn", StringComparison.OrdinalIgnoreCase)) return true;
        }

        if (Vanilla.TryGetValue(resourceId, out var vanilla) && (vanilla.Turn || vanilla.Hidden))
            return true;

        string name = InternalName(resourceId, catalog);
        return TurnNames.Contains(name)
            || name.StartsWith("Interrupt_", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("Interupt_", StringComparison.OrdinalIgnoreCase);
    }

    public static List<ActionResourceValue> Sort(IEnumerable<ActionResourceValue> resources, GameFeatCatalog? catalog)
    {
        return resources
            .OrderBy(resource => Group(resource, catalog))
            .ThenBy(resource => SlotOrder(resource, catalog))
            .ThenBy(resource => Display(resource.ResourceId, catalog), StringComparer.OrdinalIgnoreCase)
            .ThenBy(resource => resource.Level)
            .ToList();
    }

    public static string Label(ActionResourceValue resource, GameFeatCatalog? catalog)
    {
        string name = Display(resource.ResourceId, catalog);
        return resource.Level > 0 ? name + " " + resource.Level : name;
    }

    public static string Spaced(string internalName)
    {
        if (string.IsNullOrWhiteSpace(internalName) || FeatNames.LooksLikeGuid(internalName)) return Unknown;
        string spaced = FeatNames.Spaced(internalName);
        return spaced == FeatNames.Unknown ? Unknown : spaced;
    }

    private static GameActionResource? Lookup(string resourceId, GameFeatCatalog? catalog) =>
        catalog?.Resource(resourceId);

    private static int Group(ActionResourceValue resource, GameFeatCatalog? catalog)
    {
        if (IsSpellSlot(resource.ResourceId, catalog)) return 0;
        if (IsBottomResource(resource.ResourceId, catalog)) return 2;
        return 1;
    }

    private static int SlotOrder(ActionResourceValue resource, GameFeatCatalog? catalog)
    {
        string name = InternalName(resource.ResourceId, catalog);
        if (name == "SpellSlot" || resource.ResourceId.Equals(ActionResourceStore.SpellSlotId, StringComparison.OrdinalIgnoreCase)) return 0;
        if (name == "WarlockSpellSlot" || resource.ResourceId.Equals(ActionResourceStore.WarlockSlotId, StringComparison.OrdinalIgnoreCase)) return 1;
        if (name == "ShadowSpellSlot" || resource.ResourceId.Equals(ActionResourceStore.ShadowSlotId, StringComparison.OrdinalIgnoreCase)) return 2;
        return 3;
    }

    private static string? SlotDisplay(string name) => name switch
    {
        "SpellSlot" => "Spell slots",
        "WarlockSpellSlot" => "Warlock pact slots",
        "ShadowSpellSlot" => "Shadow spell slots",
        _ => null
    };

    private static bool IsReadable(string? value) =>
        !string.IsNullOrWhiteSpace(value) && !FeatNames.LooksLikeGuid(value);

    private sealed record VanillaResource(string Name, bool Turn, bool Hidden);
}
