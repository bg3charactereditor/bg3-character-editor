using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Bg3Editor.Core;

/// <summary>A spell slot an item grants while it is worn, from the game's stat data.</summary>
public sealed class EquipSpellSlot
{
    [JsonPropertyName("resource")] public string Resource { get; set; } = "";
    [JsonPropertyName("amount")] public string Amount { get; set; } = "";
    [JsonPropertyName("level")] public int Level { get; set; }
}

/// <summary>
/// Slot, handedness, proficiency and bonus facts for one item stats entry, generated from the base
/// game's stat files (see GearEquipData.json "source"). The editor works without the game installed,
/// so these facts are shipped with it.
/// </summary>
public sealed class EquipItemInfo
{
    [JsonPropertyName("slot")] public string Slot { get; set; } = "";
    [JsonPropertyName("type")] public string Type { get; set; } = "";
    [JsonPropertyName("weaponProperties")] public List<string> WeaponProperties { get; set; } = new();
    [JsonPropertyName("proficiency")] public List<string> Proficiency { get; set; } = new();
    [JsonPropertyName("armorType")] public string ArmorType { get; set; } = "";
    [JsonPropertyName("shield")] public bool Shield { get; set; }
    [JsonPropertyName("instrument")] public string Instrument { get; set; } = "";
    [JsonPropertyName("grantsProficiency")] public List<string> GrantsProficiency { get; set; } = new();
    [JsonPropertyName("selfProficient")] public bool SelfProficient { get; set; }
    [JsonPropertyName("spellSlots")] public List<EquipSpellSlot> SpellSlots { get; set; } = new();
    [JsonPropertyName("deferredResources")] public List<string> DeferredResources { get; set; } = new();
    [JsonPropertyName("complete")] public bool Complete { get; set; }
    [JsonPropertyName("from")] public string From { get; set; } = "";

    private bool Has(string p) => WeaponProperties.Any(w => w.Equals(p, StringComparison.OrdinalIgnoreCase));
    [JsonIgnore] public bool IsWeapon => Type.Equals("Weapon", StringComparison.OrdinalIgnoreCase);
    [JsonIgnore] public bool IsTwoHanded => IsWeapon && Has("Twohanded");
    [JsonIgnore] public bool IsVersatile => IsWeapon && Has("Versatile");
    [JsonIgnore] public bool IsLight => IsWeapon && Has("Light");
    [JsonIgnore] public bool IsMeleeWeapon => IsWeapon && Slot.Equals("Melee Main Weapon", StringComparison.OrdinalIgnoreCase);
    [JsonIgnore] public bool IsRangedWeapon => IsWeapon && Slot.Equals("Ranged Main Weapon", StringComparison.OrdinalIgnoreCase);
    [JsonIgnore] public bool IsShield => Shield || (!IsWeapon && Slot.Equals("Melee Offhand Weapon", StringComparison.OrdinalIgnoreCase));
    [JsonIgnore] public bool GrantsSpellSlot => SpellSlots.Count > 0;
}

public sealed class GearEquipDocument
{
    [JsonPropertyName("source")] public string Source { get; set; } = "";
    [JsonPropertyName("items")] public Dictionary<string, EquipItemInfo> Items { get; set; } = new();
    [JsonPropertyName("gearTemplates")] public Dictionary<string, string> GearTemplates { get; set; } = new();
}

public static class GearEquipData
{
    private static readonly Lazy<GearEquipDocument> Loaded = new(() =>
    {
        var assembly = typeof(GearEquipData).Assembly;
        string resource = assembly.GetManifestResourceNames().First(n => n.EndsWith("GearEquipData.json", StringComparison.OrdinalIgnoreCase));
        using var stream = assembly.GetManifestResourceStream(resource)!;
        var doc = JsonSerializer.Deserialize<GearEquipDocument>(stream) ?? new GearEquipDocument();
        doc.Items = new Dictionary<string, EquipItemInfo>(doc.Items, StringComparer.OrdinalIgnoreCase);
        doc.GearTemplates = new Dictionary<string, string>(doc.GearTemplates, StringComparer.OrdinalIgnoreCase);
        return doc;
    });

    public static GearEquipDocument Document => Loaded.Value;

    /// <summary>Facts for a stats id, or null when the shipped stat data has no complete entry for it.</summary>
    public static EquipItemInfo? Find(string? stats)
    {
        if (string.IsNullOrWhiteSpace(stats)) return null;
        return Loaded.Value.Items.TryGetValue(stats.Trim(), out var info) && info.Complete ? info : null;
    }

    /// <summary>Facts for an item, by its stats id first and then by its gear-set template.</summary>
    public static EquipItemInfo? Find(string? stats, string? template)
    {
        var info = Find(stats);
        if (info != null) return info;
        if (!string.IsNullOrWhiteSpace(template) && Loaded.Value.GearTemplates.TryGetValue(template, out var s)) return Find(s);
        return null;
    }
}
