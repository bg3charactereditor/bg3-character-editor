namespace Bg3Editor.Core;

/// <summary>
/// Turns a stored feat GUID or internal name into the name the game shows.
/// A raw UUID is never returned.
/// </summary>
public static class FeatNames
{
    public const string Unknown = "Unknown feat";

    private static readonly VanillaFeat[] Vanilla =
    {
        new("d215b9ad-9753-4d74-8ff9-24bf1dce53d6", "AbilityScoreIncrease", ""),
        new("cdcbc538-883b-401c-a8ed-1373fb6d1720", "Actor", "Actor"),
        new("f57bd72c-be64-4855-9e3a-bb7d7665e656", "Alert", "Alert"),
        new("d674aa33-8633-4b67-8623-b6788f0d5fc4", "Athlete", "Athlete_StandUp"),
        new("eab25714-15d6-4e26-b809-3fad832d0484", "Charger", "Charger"),
        new("94a78b4c-a8f2-404f-8cdc-2d454c13cb97", "CrossbowExpert", "CrossbowExpert_PointBlank;CrossbowExpert_Wounding"),
        new("661eee63-ff91-4f29-9f21-3a974c9d6fe5", "DefensiveDuelist", "DefensiveDuelist"),
        new("f692f7b5-ffd5-4942-91a1-a71ebb2f5e7c", "DualWielder", "DualWielder_BonusAC;DualWielder_PassiveBonuses"),
        new("71b65667-0eac-4e62-b878-fa862e88ebbf", "DungeonDelver", "DungeonDelver_Perception;DungeonDelver_ResistTraps"),
        new("56c3c247-35cf-4ffd-86dd-7d249cc1808f", "Durable", "Durable"),
        new("cec2d95b-451c-40f8-8e17-9e547d363e8e", "ElementalAdept", ""),
        new("c09815f7-282b-4ccf-bd89-a51caa1b550f", "GreatWeaponMaster", "GreatWeaponMaster_BonusAttack;GreatWeaponMaster_BonusDamage"),
        new("7bc235ac-7eeb-49d3-8249-c3313d87af75", "HeavilyArmored", "HeavilyArmored"),
        new("0de08fff-ab18-442f-a0b1-f53e7be04c03", "HeavyArmorMaster", "HeavyArmorMaster"),
        new("b441c722-e4d4-4702-861a-039bfd77c124", "LightlyArmored", "LightlyArmored"),
        new("d84c7f36-8c5b-4b17-b95a-e1da725f9004", "Lucky", "Lucky;Lucky_Unlock"),
        new("a533fde7-ee0a-46ce-92e2-9763201a54d2", "MageSlayer", "MageSlayer_Advantage;MageSlayer_AttackCaster;MageSlayer_BreakConcentration"),
        new("4f744a6e-8589-4a46-89ab-a95415a73245", "MagicInitiateBard", "MagicInitiate_Bard"),
        new("28e5fed3-bd41-4b74-ab48-b8e824ad3443", "MagicInitiateCleric", "MagicInitiate_Cleric"),
        new("1e1a9a4d-38f4-4a05-b080-d32c2b872250", "MagicInitiateDruid", "MagicInitiate_Druid"),
        new("93d41226-d7af-495c-b023-08a6af077962", "MagicInitiateSorcerer", "MagicInitiate_Sorcerer"),
        new("1e0ac3c4-5bb5-42d7-941c-9de58d919732", "MagicInitiateWarlock", "MagicInitiate_Warlock"),
        new("26c6990b-d9f0-41a2-8108-209789fafc18", "MagicInitiateWizard", "MagicInitiate_Wizard"),
        new("455fc2d5-1c77-40e7-a010-0b51044ae74b", "MartialAdept", "MartialAdept"),
        new("17ac3605-9a8a-41f3-9504-ffc17fffa03e", "MediumArmorMaster", "MediumArmorMaster"),
        new("0a3b07bf-a806-4c77-9c8f-6e7c0965f9dd", "Mobile", "Mobile_PassiveBonuses;Mobile_CounterAttackOfOpportunity;Mobile_DashAcrossDifficultTerrain"),
        new("681d5307-f0ed-4c94-8cf0-db0c51116f56", "ModeratelyArmored", "ModeratelyArmored"),
        new("60dfd716-3ba8-4611-90ee-018b59775b1d", "Performer", "Performer"),
        new("fdf0be80-cc1e-4501-bd2e-7a1ea737362c", "PolearmMaster", "PolearmMaster_AttackOfOpportunity;PolearmMaster_BonusAttack"),
        new("b13c4744-1d45-42da-b92c-e09f598ab1c3", "Resilient", ""),
        new("f3370916-6b35-4c5b-af36-19ca888cb43e", "RitualCaster", "RitualCaster_FreeSpells"),
        new("e061a323-3430-4cff-88d3-5eae7a1779a4", "SavageAttacker", "SavageAttacker"),
        new("816b1554-9384-49e9-aaa0-05dd622e60f7", "Sentinel", "Sentinel_Attack;Sentinel_ZeroSpeed;Sentinel_OpportunityAdvantage"),
        new("010f717e-c6e2-45cf-bbf9-298a72db4cad", "Sharpshooter", "Sharpshooter_AllIn;Sharpshooter_Bonuses"),
        new("3fe71254-d1b2-44c7-886c-927552fe5f2e", "ShieldMaster", "ShieldMaster_PassiveBonuses;ShieldMaster_Block"),
        new("019564a0-f136-4139-94ea-040f94bbaf19", "Skilled", "Skilled"),
        new("c02f22c9-9a06-4001-b917-4d5cf09be399", "SpellSniper", "SpellSniper_Critical"),
        new("be0889d2-f9aa-472d-b942-592bff0f1ef3", "TavernBrawler", "TavernBrawler"),
        new("e8d1e7f6-d841-48ff-a83c-f1aaa16597ff", "Tough", "Tough"),
        new("ed4e367d-d136-4285-abac-077147e84cf2", "WarCaster", "WarCaster_Bonuses;WarCaster_OpportunitySpell"),
        new("b153e75c-27a2-4412-95cd-60b477121679", "WeaponMaster", "WeaponMaster")
    };

    public static string Display(string? featId, GameFeatCatalog? catalog)
    {
        if (string.IsNullOrWhiteSpace(featId)) return Unknown;
        var known = catalog?.Find(featId);
        if (known != null)
        {
            if (IsReadable(known.DisplayName)) return known.DisplayName;
            if (IsReadable(known.Name)) return Spaced(known.Name);
        }

        var vanilla = FindVanilla(featId);
        if (vanilla != null) return Spaced(vanilla.Name);
        if (IsReadable(featId) && !LooksLikeGuid(featId)) return Spaced(featId);
        return Unknown;
    }

    public static string Display(CharacterFeat feat, GameFeatCatalog? catalog) =>
        Display(feat.Id, catalog);

    public static string Spaced(string internalName)
    {
        if (string.IsNullOrWhiteSpace(internalName) || LooksLikeGuid(internalName)) return Unknown;
        var chars = new List<char>(internalName.Length + 8);
        for (int i = 0; i < internalName.Length; i++)
        {
            char c = internalName[i];
            if (c is '_' or '-')
            {
                if (chars.Count > 0 && chars[^1] != ' ') chars.Add(' ');
                continue;
            }
            if (i > 0 && char.IsUpper(c) && chars.Count > 0 && chars[^1] != ' '
                && (char.IsLower(internalName[i - 1]) || (i + 1 < internalName.Length && char.IsLower(internalName[i + 1]))))
            {
                chars.Add(' ');
            }
            chars.Add(c);
        }
        string spaced = new string(chars.ToArray()).Trim();
        return spaced.Length == 0 ? Unknown : spaced;
    }

    public static List<CharacterFeat> MatchBonusFeats(
        IReadOnlyList<string> scriptPassives,
        IReadOnlyList<CharacterFeat> chosen,
        GameFeatCatalog? catalog)
    {
        var owned = new HashSet<string>(chosen.Select(feat => feat.Id), StringComparer.OrdinalIgnoreCase);
        var present = new HashSet<string>(scriptPassives, StringComparer.OrdinalIgnoreCase);
        var result = new List<CharacterFeat>();
        foreach (var feat in BonusCandidates(catalog))
        {
            if (owned.Contains(feat.Id)) continue;
            var passives = SplitPassives(feat.PassivesAdded);
            if (passives.Length == 0) continue;
            if (!passives.All(present.Contains)) continue;
            result.Add(new CharacterFeat
            {
                Id = feat.Id,
                Name = Display(feat.Id, catalog),
                CharacterLevel = 0,
                Description = feat.Description,
                Bonus = true
            });
        }
        return result;
    }

    public static string[] SplitPassives(string? passivesAdded)
    {
        if (string.IsNullOrWhiteSpace(passivesAdded)) return Array.Empty<string>();
        return passivesAdded.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    public static bool LooksLikeGuid(string? value) =>
        !string.IsNullOrWhiteSpace(value) && Guid.TryParse(value, out _);

    public static string MissingFeatMessage(string requested)
    {
        if (LooksLikeGuid(requested))
            return "That feat was not found in the game data.";
        return requested + " is not a feat in the game data.";
    }

    private static IEnumerable<GameFeat> BonusCandidates(GameFeatCatalog? catalog)
    {
        if (catalog != null)
        {
            foreach (var feat in catalog.Feats)
                yield return feat;
            yield break;
        }

        foreach (var feat in Vanilla)
        {
            yield return new GameFeat
            {
                Id = feat.Id,
                Name = feat.Name,
                DisplayName = Spaced(feat.Name),
                Description = "",
                PassivesAdded = feat.PassivesAdded
            };
        }
    }

    private static VanillaFeat? FindVanilla(string featId)
    {
        foreach (var feat in Vanilla)
        {
            if (feat.Id.Equals(featId, StringComparison.OrdinalIgnoreCase)
                || feat.Name.Equals(featId, StringComparison.OrdinalIgnoreCase))
                return feat;
        }
        return null;
    }

    private static bool IsReadable(string? value) =>
        !string.IsNullOrWhiteSpace(value) && !LooksLikeGuid(value);

    private sealed record VanillaFeat(string Id, string Name, string PassivesAdded);
}
