namespace Bg3Editor.Core;

/// <summary>
/// Groups items by the kind of object the game creates. A new item is copied
/// from a real item of the same kind, or from the built-in library record for
/// that kind when the save has no such item.
/// </summary>
public static class ItemKind
{
    public static readonly string[] WeaponFamilies =
    {
        "Greatsword", "Longsword", "Shortsword", "Scimitar", "Rapier", "Dagger",
        "Greataxe", "Battleaxe", "Handaxe", "Warhammer", "Maul", "Mace", "Morningstar",
        "Spear", "Pike", "Halberd", "Glaive", "Trident", "Javelin", "Quarterstaff",
        "Club", "Greatclub", "Flail", "Sickle", "Warpick", "WarPick", "LightHammer",
        "Longbow", "Shortbow", "LightCrossbow", "HeavyCrossbow", "HandCrossbow", "Crossbow",
        "Staff"
    };

    public static string Of(CatalogItem item)
    {
        // Three templates were listed with containers, but a game-made spawn
        // does not give them a private inventory.
        bool plainItem = ItemShapeData.IsPlainContainerItem(item.Template);
        if (!plainItem && (item.InventoryType || item.ContainerAutoAddOnPickup || ItemShapeData.IsCarriedContainer(item.Template)))
            return "container";
        string kind = Of(item.Stats, item.Slot, item.StatsType, item.Icon, item.ProficiencyGroup, item.ItemUseType, item.ObjectCategory, item.Shield, item.ArmorType, item.ItemGroup);
        if (!plainItem && kind.Equals("container", StringComparison.OrdinalIgnoreCase))
            return "container";
        if (ItemShapeData.IsCarriedContainer(item.Template))
            return "container";
        // A template verified in a game-made spawn uses that spawn's component
        // shape. Stats names alone are not enough: several quest items share a
        // stats name and still use different components.
        if (!string.IsNullOrWhiteSpace(item.Template) && ItemShapeData.IsRefused(item.Template))
            return "unverified";
        if (!string.IsNullOrWhiteSpace(item.Template) && ItemShapeData.TryKind(item.Template, out string verified))
            return verified;
        return kind;
    }

    public static bool IsContainer(CatalogItem item) =>
        Of(item).Equals("container", StringComparison.OrdinalIgnoreCase);

    public static string Of(string stats, string slot, string statsType, string icon) =>
        Of(stats, slot, statsType, icon, "", "", "", "", "", "");

    public static string Of(string stats, string slot, string statsType, string icon, string proficiency, string itemUseType, string objectCategory, string shield, string armorType) =>
        Of(stats, slot, statsType, icon, proficiency, itemUseType, objectCategory, shield, armorType, "");

    public static string Of(string stats, string slot, string statsType, string icon, string proficiency, string itemUseType, string objectCategory, string shield, string armorType, string itemGroup)
    {
        if (IsShield(stats, slot, icon, proficiency, shield, armorType))
            return "shield";

        string fromSlot = FromSlot(slot);
        if (fromSlot == "weapon") return WeaponKind(stats, slot, icon, proficiency);
        if (fromSlot == "body") return BodyKind(stats, icon, proficiency, armorType);
        if (fromSlot.Length > 0) return fromSlot;

        string text = (stats + " " + icon).Replace('-', '_');
        if (Contains(text, "Cloak")) return "cloak";
        if (Contains(text, "Helmet") || Contains(text, "Hat") || Contains(text, "Cap") || Contains(text, "Mask") || Contains(text, "Tricorn") || Contains(text, "Circlet"))
            return "helmet";
        if (Contains(text, "Glove") || Contains(text, "Bracer") || Contains(itemGroup, "Glove")) return "gloves";
        if (Contains(text, "Boot") || Contains(text, "Shoe")) return "boots";
        if (Contains(text, "Amulet") || Contains(text, "Necklace")) return "amulet";
        if (IsRing(text)) return "ring";
        if (Contains(text, "Shield")) return "shield";
        if (Contains(text, "MusicalInstrument") || Contains(text, "Lute") || Contains(text, "Drum") || Contains(text, "Flute") || Contains(text, "Violin"))
            return "instrument";
        if (IsBook(stats, icon) || Contains(objectCategory, "Book")) return "book";
        if (IsKey(stats, icon)) return "key";
        if (IsContainer(stats, icon)) return "container";
        if (IsCamp(stats, icon)) return "camp";
        if (IsFood(stats, icon)) return "food";
        if (IsClothing(stats, icon)) return "clothing";
        if (IsBody(stats, icon) || statsType.Equals("Armor", StringComparison.OrdinalIgnoreCase) || stats.StartsWith("ARM_", StringComparison.OrdinalIgnoreCase) || Contains(stats, "Armor"))
            return BodyKind(stats, icon, proficiency, armorType);
        if (stats.StartsWith("WPN_", StringComparison.OrdinalIgnoreCase) || statsType.Equals("Weapon", StringComparison.OrdinalIgnoreCase) || icon.Contains("Item_WPN_", StringComparison.OrdinalIgnoreCase) || icon.Contains("_WPN_", StringComparison.OrdinalIgnoreCase) || WeaponFamily(stats, icon).Length > 0)
            return WeaponKind(stats, slot, icon, proficiency);
        if (IsConsumable(stats, icon)) return "consumable";
        if (itemUseType.Equals("Potion", StringComparison.OrdinalIgnoreCase) || Contains(text, "Potion") || statsType.Equals("Potion", StringComparison.OrdinalIgnoreCase)) return "potion";
        if (itemUseType.Equals("Scroll", StringComparison.OrdinalIgnoreCase) || Contains(text, "Scroll")) return "scroll";
        if (itemUseType.Equals("Arrow", StringComparison.OrdinalIgnoreCase) || Contains(text, "Arrow") || Contains(text, "Bolt")) return "arrow";
        if (itemUseType.Equals("Grenade", StringComparison.OrdinalIgnoreCase) || Contains(text, "Grenade") || Contains(text, "Bomb") || Contains(text, "FireBottle") || Contains(icon, "GRN_")) return "grenade";
        if (IsGold(stats, icon) || Contains(objectCategory, "Gold")) return "gold";
        if (IsTool(stats, icon)) return "tool";
        if (statsType.Equals("Object", StringComparison.OrdinalIgnoreCase) || stats.StartsWith("OBJ_", StringComparison.OrdinalIgnoreCase))
            return "object";
        return "item";
    }

    /// <summary>
    /// Gold piles use their own item flags. They are not a pattern for a kit,
    /// a potion, or any other ordinary item.
    /// </summary>
    public static bool IsGold(string stats, string icon) =>
        stats.Equals("OBJ_GoldPile", StringComparison.OrdinalIgnoreCase)
        || Contains(stats, "GoldPile")
        || Contains(icon, "Gold_Pile")
        || Contains(icon, "COINS_Gold");

    public static bool IsGold(CatalogItem item) => IsGold(item.Stats, item.Icon);

    /// <summary>
    /// Trap kits, thieves' tools, and other tool kits. These share the tool
    /// icon family and must not be copied from gold or from unrelated objects.
    /// </summary>
    public static bool IsTool(string stats, string icon)
    {
        // Lutes and other instruments use the tool icon family.
        if (Contains(stats, "Instrument") || Contains(stats, "Lute") || Contains(icon, "Music_") || Contains(icon, "Lute") || Contains(icon, "Drum") || Contains(icon, "Flute") || Contains(icon, "Violin"))
            return false;
        return Contains(stats, "OBJ_Kit_")
            || Contains(stats, "TOOL_")
            || Contains(icon, "Item_TOOL_")
            || Contains(icon, "_TOOL_");
    }

    public static bool IsTool(CatalogItem item) => IsTool(item.Stats, item.Icon);

    public static string WeaponFamily(string stats, string icon)
    {
        string text = stats + " " + icon;
        string best = "";
        foreach (var family in WeaponFamilies)
        {
            if (!text.Contains(family, StringComparison.OrdinalIgnoreCase)) continue;
            if (family.Length <= best.Length) continue;
            best = family.Equals("WarPick", StringComparison.OrdinalIgnoreCase) ? "warpick"
                : family.Equals("Staff", StringComparison.OrdinalIgnoreCase) ? "quarterstaff"
                : family.ToLowerInvariant();
        }
        return best;
    }

    /// <summary>
    /// Melee, ranged, or thrown. Game stats use slots such as "Melee Main Weapon"
    /// and "Ranged Main Weapon". A javelin is a thrown melee weapon.
    /// </summary>
    public static string WeaponRole(string stats, string slot, string icon)
    {
        string key = string.IsNullOrWhiteSpace(slot)
            ? ""
            : slot.Trim().Replace(" ", "", StringComparison.Ordinal).ToLowerInvariant();
        if (key.Contains("ranged", StringComparison.Ordinal)) return "ranged";
        if (key.Contains("melee", StringComparison.Ordinal)) return "melee";

        string family = WeaponFamily(stats, icon);
        if (family is "longbow" or "shortbow" or "lightcrossbow" or "heavycrossbow" or "handcrossbow" or "crossbow")
            return "ranged";
        if (family == "javelin" || Contains(stats + " " + icon, "Javelin"))
            return "thrown";
        if (family.Length > 0 || stats.StartsWith("WPN_", StringComparison.OrdinalIgnoreCase) || icon.Contains("WPN_", StringComparison.OrdinalIgnoreCase))
            return "melee";
        return "";
    }

    public static string WeaponKind(string stats, string slot, string icon) =>
        WeaponKind(stats, slot, icon, "");

    public static string WeaponKind(string stats, string slot, string icon, string proficiency)
    {
        string family = WeaponFamily(stats, icon);
        if (family.Length == 0) family = FamilyFromProficiency(proficiency);
        if (family.Length > 0) return "weapon-" + family;
        string role = WeaponRole(stats, slot, icon);
        return role == "ranged" ? "weapon-ranged" : "weapon-melee";
    }

    /// <summary>
    /// A named weapon such as the Duergar King's Knife does not carry its
    /// weapon family in the stats name. The proficiency group does.
    /// </summary>
    private static string FamilyFromProficiency(string proficiency)
    {
        if (string.IsNullOrWhiteSpace(proficiency)) return "";
        foreach (var family in WeaponFamilies)
        {
            if (family.Equals("Staff", StringComparison.OrdinalIgnoreCase) || family.Equals("Crossbow", StringComparison.OrdinalIgnoreCase) || family.Equals("WarPick", StringComparison.OrdinalIgnoreCase))
                continue;
            if (proficiency.Contains(family + "s", StringComparison.OrdinalIgnoreCase) || proficiency.Contains(family, StringComparison.OrdinalIgnoreCase))
                return family.Equals("WarPick", StringComparison.OrdinalIgnoreCase) ? "warpick" : family.ToLowerInvariant();
        }
        if (proficiency.Contains("Quarterstaff", StringComparison.OrdinalIgnoreCase)) return "quarterstaff";
        if (proficiency.Contains("Warpick", StringComparison.OrdinalIgnoreCase) || proficiency.Contains("War Pick", StringComparison.OrdinalIgnoreCase)) return "warpick";
        return "";
    }

    private static bool IsShield(string stats, string slot, string icon, string proficiency, string shield, string armorType)
    {
        if (shield.Equals("Yes", StringComparison.OrdinalIgnoreCase)) return true;
        if (Contains(proficiency, "Shield")) return true;
        if (armorType.Equals("Shield", StringComparison.OrdinalIgnoreCase)) return true;
        string key = slot.Trim().Replace(" ", "", StringComparison.Ordinal).ToLowerInvariant();
        if (key is "meleeoffhandweapon" or "shield" or "offhand") return true;
        string text = (stats + " " + icon).Replace('-', '_');
        return Contains(text, "Shield") && !Contains(text, "ShieldRiposte");
    }

    private static string BodyKind(string stats, string icon, string proficiency = "", string armorType = "")
    {
        string text = (stats + " " + icon + " " + armorType + " " + proficiency).Replace('-', '_');
        if (IsClothing(stats, icon)) return "clothing";
        if (Contains(text, "Plate") && !Contains(text, "Breastplate") && !Contains(text, "HalfPlate") && !Contains(text, "Half_Plate"))
            return "armor-heavy";
        if (Contains(text, "ChainMail") || Contains(text, "Chain_Mail") || Contains(text, "Splint") || Contains(text, "RingMail") || Contains(text, "Ring_Mail"))
            return "armor-heavy";
        if (Contains(text, "ScaleMail") || Contains(text, "Scale_Mail") || Contains(text, "Breastplate") || Contains(text, "HalfPlate") || Contains(text, "Half_Plate") || Contains(text, "ChainShirt") || Contains(text, "Chain_Shirt") || Contains(text, "Hide"))
            return "armor-medium";
        if (Contains(text, "Leather") || Contains(text, "Padded") || Contains(text, "Studded"))
            return "armor-light";
        return "armor";
    }

    private static bool IsBody(string stats, string icon)
    {
        string text = (stats + " " + icon).Replace('-', '_');
        return Contains(text, "_Body") || Contains(text, "Plate") || Contains(text, "Breastplate") || Contains(text, "ChainMail") || Contains(text, "ChainShirt") || Contains(text, "Leather_Armor") || Contains(text, "Hide_Armor") || Contains(text, "ScaleMail") || Contains(text, "Padded_Armor");
    }

    private static bool IsClothing(string stats, string icon)
    {
        string text = (stats + " " + icon).Replace('-', '_');
        return Contains(text, "Camp_Body") || Contains(text, "ARM_Camp") || Contains(text, "Clothing") || Contains(text, "Outfit") || Contains(text, "Vanity_Body") || Contains(text, "Robe") || Contains(icon, "CLT_");
    }

    private static bool IsBook(string stats, string icon) =>
        stats.StartsWith("BOOK_", StringComparison.OrdinalIgnoreCase)
        || Contains(stats, "BOOK_")
        || Contains(icon, "Item_BOOK_")
        || Contains(icon, "_BOOK_");

    private static bool IsKey(string stats, string icon) =>
        Contains(stats, "KEY_")
        || stats.EndsWith("_Key", StringComparison.OrdinalIgnoreCase)
        || Contains(stats, "_Key_")
        || Contains(icon, "Item_KEY_")
        || Contains(icon, "_Key_");

    private static bool IsContainer(string stats, string icon) =>
        Contains(stats, "Backpack")
        || Contains(stats, "Pouch")
        || Contains(stats, "Keychain")
        || Contains(stats, "KeyRing")
        || Contains(stats, "Key_Ring")
        || Contains(stats, "CampSupplies")
        || Contains(stats, "CampSupply")
        || Contains(stats, "OBJ_Bag")
        || Contains(stats, "OBJ_Sack")
        || Contains(stats, "Chest")
        || Contains(stats, "Crate")
        || Contains(stats, "Barrel")
        || Contains(stats, "Bucket")
        || Contains(stats, "Container")
        || Contains(stats, "CONT_")
        || Contains(icon, "Backpack")
        || Contains(icon, "CONT_")
        || Contains(icon, "Pouch")
        || Contains(icon, "KeyRing")
        || Contains(icon, "CampSupply");

    /// <summary>
    /// Pickup containers that share one kind still keep separate shapes.
    /// A pouch is not copied from a backpack, and a camp supply sack is not a backpack.
    /// </summary>
    public static string ContainerFamily(string stats, string icon)
    {
        string text = stats + " " + icon;
        if (Contains(text, "CampSupplies") || Contains(text, "CampSupply")) return "camp-sack";
        if (Contains(text, "Backpack")) return "backpack";
        if (Contains(text, "Keychain") || Contains(text, "KeyRing") || Contains(text, "Key_Ring")) return "keychain";
        if (Contains(text, "Pouch")) return "pouch";
        if (Contains(text, "Sack")) return "sack";
        if (Contains(text, "Bag")) return "bag";
        if (Contains(text, "Chest")) return "chest";
        if (Contains(text, "Crate")) return "crate";
        if (Contains(text, "Barrel")) return "barrel";
        if (Contains(text, "Bucket")) return "bucket";
        return "container";
    }

    public static string ContainerFamily(CatalogItem item) => ContainerFamily(item.Stats, item.Icon);

    private static bool IsCamp(string stats, string icon) =>
        Contains(stats, "Camp_Pack")
        || Contains(icon, "Camp_Pack")
        || Contains(icon, "Supply_Pack");

    private static bool IsFood(string stats, string icon) =>
        stats.StartsWith("CONS_FOOD_", StringComparison.OrdinalIgnoreCase)
        || Contains(stats, "FOOD_")
        || Contains(icon, "FOOD_")
        || Contains(icon, "Item_FOOD_");

    private static bool IsConsumable(string stats, string icon) =>
        Contains(stats, "Elixir")
        || Contains(stats, "CONS_Potion")
        || stats.StartsWith("OBJ_Potion_Of_", StringComparison.OrdinalIgnoreCase)
        || Contains(icon, "ELX_")
        || Contains(icon, "CONS_Elixir")
        || Contains(icon, "Hill_Giant")
        || (stats.StartsWith("CONS_", StringComparison.OrdinalIgnoreCase) && !IsFood(stats, icon) && !Contains(stats, "Scroll") && !Contains(stats, "Arrow"));

    private static string FromSlot(string slot)
    {
        if (string.IsNullOrWhiteSpace(slot)) return "";
        string key = slot.Trim().Replace(" ", "", StringComparison.Ordinal).ToLowerInvariant();
        if (key is "meleeoffhandweapon" or "shield" or "offhand")
            return "shield";
        if (key.Contains("weapon", StringComparison.Ordinal) || key is "melee" or "ranged")
            return "weapon";
        return key switch
        {
            "helmet" or "hat" => "helmet",
            "breast" or "body" or "armor" => "body",
            "cloak" => "cloak",
            "gloves" => "gloves",
            "boots" or "shoes" => "boots",
            "amulet" => "amulet",
            "ring" or "ring2" => "ring",
            "musicalinstrument" or "instrument" => "instrument",
            "vanitybody" or "vanityboots" => "clothing",
            "underwear" => key,
            _ => key
        };
    }

    /// <summary>
    /// A ring name is a separate word. "StrongString" contains the letters
    /// Ring, and that bow is not a ring.
    /// </summary>
    private static bool IsRing(string text)
    {
        if (Contains(text, "RingMail") || Contains(text, "Ring_Mail")) return false;
        for (int i = 0; i + 4 <= text.Length; i++)
        {
            if (!text.AsSpan(i, 4).Equals("Ring", StringComparison.OrdinalIgnoreCase)) continue;
            bool start = i == 0 || !char.IsLetter(text[i - 1]);
            bool end = i + 4 == text.Length || !char.IsLetter(text[i + 4]);
            if (start && end) return true;
        }
        return false;
    }

    private static bool Contains(string text, string part) =>
        text.Contains(part, StringComparison.OrdinalIgnoreCase);
}
