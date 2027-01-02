using Bg3Editor.Core;
using Xunit;
using static Bg3Editor.Core.LevelUpChoiceRules;
using ChoiceGroup = Bg3Editor.Core.LevelUpChoiceRules.ChoiceGroup;
using ChoiceLevel = Bg3Editor.Core.LevelUpChoiceRules.ChoiceLevel;
using Evidence = Bg3Editor.Core.LevelUpRules.Evidence;

namespace Bg3Editor.Tests;



/// <summary>The hand-made list copies from the levels-to-12 revision (oracle for the generated table).</summary>
public static class HandListData
{
    public static readonly IReadOnlyDictionary<string, string[]> Lists = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
    {
        // Wizard cantrips (Intelligence) (GustavX__Public_GustavX)
        ["3cae2e56-9871-4cef-bba6-96845ea765fa"] = new[] { "Projectile_AcidSplash", "Target_BoomingBlade_ClassSpell", "Target_BurstingSinew", "Target_ChillTouch", "Projectile_FireBolt", "Projectile_PoisonSpray", "Projectile_RayOfFrost", "Target_ShockingGrasp", "Shout_BladeWard", "Target_Friends", "Target_DancingLights", "Target_Light", "Target_MageHand", "Target_MinorIllusion", "Target_TollTheDead", "Target_TrueStrike" },
        // Wizard SLevel 1 expanded (Shared__Public_SharedDev)
        ["11f331b0-e8b7-473b-9d1f-19e8e4178d7d"] = new[] { "Zone_BurningHands", "Target_CharmPerson", "Projectile_ChromaticOrb", "Zone_ColorSpray", "Shout_DisguiseSelf", "Shout_ExpeditiousRetreat", "Shout_FalseLife", "Shout_FeatherFall", "Target_FindFamiliar", "Target_FogCloud", "Target_Grease", "Projectile_IceKnife", "Target_Jump", "Target_Longstrider", "Target_MageArmor", "Projectile_MagicMissile", "Target_ProtectionFromEvilAndGood", "Projectile_RayOfSickness", "Shout_Shield_Wizard", "Target_Sleep", "Target_HideousLaughter", "Zone_Thunderwave", "Projectile_WitchBolt" },
        // Wizard SLevel 2 expanded (GustavX__Public_GustavX)
        ["80c6b070-c3a6-4864-84ca-e78626784eb4"] = new[] { "Target_ArcaneLock", "Target_Blindness", "Shout_Blur", "Target_CloudOfDaggers", "Target_CrownOfMadness", "Target_Darkness", "Target_Darkvision", "Shout_DetectThoughts", "Target_EnlargeReduce", "Target_FlamingSphere", "Zone_GustOfWind", "Target_HoldPerson", "Target_Invisibility", "Target_Knock", "Target_MagicWeapon", "Projectile_AcidArrow", "Shout_MirrorImage", "Target_MistyStep", "Target_PhantasmalForce", "Projectile_RayOfEnfeeblement", "Projectile_ScorchingRay", "Shout_SeeInvisibility", "Shout_ShadowBlade_Class", "Target_Shatter", "Target_Web", "Zone_BurningHands", "Target_CharmPerson", "Projectile_ChromaticOrb", "Zone_ColorSpray", "Shout_DisguiseSelf", "Shout_ExpeditiousRetreat", "Shout_FalseLife", "Shout_FeatherFall", "Target_FindFamiliar", "Target_FogCloud", "Target_Grease", "Projectile_IceKnife", "Target_Jump", "Target_Longstrider", "Target_MageArmor", "Projectile_MagicMissile", "Target_ProtectionFromEvilAndGood", "Projectile_RayOfSickness", "Shout_Shield_Wizard", "Target_Sleep", "Target_HideousLaughter", "Zone_Thunderwave", "Projectile_WitchBolt" },
        // Wizard SLevel 3 (GustavX__Public_GustavX)
        ["22755771-ca11-49f4-b772-13d8b8fecd93"] = new[] { "Target_AnimateDead", "Target_BestowCurse", "Shout_Blink", "Target_Counterspell", "Zone_Fear", "Target_FeignDeath", "Projectile_Fireball", "Target_Fly", "Target_GaseousForm", "Target_GlyphOfWarding", "Target_Haste", "Target_HypnoticPattern", "Zone_LightningBolt", "Target_ProtectionFromEnergy", "Target_RemoveCurse", "Target_SleetStorm", "Target_Slow", "Target_StinkingCloud", "Target_VampiricTouch", "Target_ArcaneLock", "Target_Blindness", "Shout_Blur", "Target_CloudOfDaggers", "Target_CrownOfMadness", "Target_Darkness", "Target_Darkvision", "Shout_DetectThoughts", "Target_EnlargeReduce", "Target_FlamingSphere", "Zone_GustOfWind", "Target_HoldPerson", "Target_Invisibility", "Target_Knock", "Target_MagicWeapon", "Projectile_AcidArrow", "Shout_MirrorImage", "Target_MistyStep", "Target_PhantasmalForce", "Projectile_RayOfEnfeeblement", "Projectile_ScorchingRay", "Shout_SeeInvisibility", "Shout_ShadowBlade_Class", "Target_Shatter", "Target_Web", "Zone_BurningHands", "Target_CharmPerson", "Projectile_ChromaticOrb", "Zone_ColorSpray", "Shout_DisguiseSelf", "Shout_ExpeditiousRetreat", "Shout_FalseLife", "Shout_FeatherFall", "Target_FindFamiliar", "Target_FogCloud", "Target_Grease", "Projectile_IceKnife", "Target_Jump", "Target_Longstrider", "Target_MageArmor", "Projectile_MagicMissile", "Target_ProtectionFromEvilAndGood", "Projectile_RayOfSickness", "Shout_Shield_Wizard", "Target_Sleep", "Target_HideousLaughter", "Zone_Thunderwave", "Projectile_WitchBolt" },
        // Wizard SLevel 4 (GustavX__Public_GustavX)
        ["820b1220-0385-426d-ae15-458dc8a6f5c0"] = new[] { "Target_Banishment", "Target_Blight", "Target_Confusion", "Target_ConjureElementals_Minor_Container", "Teleportation_DimensionDoor", "Target_BlackTentacles", "Shout_FireShield", "Target_Invisibility_Greater", "Target_IceStorm", "Target_ResilientSphere", "Target_PhantasmalKiller", "Target_Polymorph", "Target_Stoneskin", "Wall_WallOfFire", "Target_AnimateDead", "Target_BestowCurse", "Shout_Blink", "Target_Counterspell", "Zone_Fear", "Target_FeignDeath", "Projectile_Fireball", "Target_Fly", "Target_GaseousForm", "Target_GlyphOfWarding", "Target_Haste", "Target_HypnoticPattern", "Zone_LightningBolt", "Target_ProtectionFromEnergy", "Target_RemoveCurse", "Target_SleetStorm", "Target_Slow", "Target_StinkingCloud", "Target_VampiricTouch", "Target_ArcaneLock", "Target_Blindness", "Shout_Blur", "Target_CloudOfDaggers", "Target_CrownOfMadness", "Target_Darkness", "Target_Darkvision", "Shout_DetectThoughts", "Target_EnlargeReduce", "Target_FlamingSphere", "Zone_GustOfWind", "Target_HoldPerson", "Target_Invisibility", "Target_Knock", "Target_MagicWeapon", "Projectile_AcidArrow", "Shout_MirrorImage", "Target_MistyStep", "Target_PhantasmalForce", "Projectile_RayOfEnfeeblement", "Projectile_ScorchingRay", "Shout_SeeInvisibility", "Shout_ShadowBlade_Class", "Target_Shatter", "Target_Web", "Zone_BurningHands", "Target_CharmPerson", "Projectile_ChromaticOrb", "Zone_ColorSpray", "Shout_DisguiseSelf", "Shout_ExpeditiousRetreat", "Shout_FalseLife", "Shout_FeatherFall", "Target_FindFamiliar", "Target_FogCloud", "Target_Grease", "Projectile_IceKnife", "Target_Jump", "Target_Longstrider", "Target_MageArmor", "Projectile_MagicMissile", "Target_ProtectionFromEvilAndGood", "Projectile_RayOfSickness", "Shout_Shield_Wizard", "Target_Sleep", "Target_HideousLaughter", "Zone_Thunderwave", "Projectile_WitchBolt" },
        // Wizard SLevel 5 (GustavX__Public_GustavX)
        ["f781a25e-d288-43b4-bf5d-3d8d98846687"] = new[] { "Target_Cloudkill", "Zone_ConeOfCold", "Target_ConjureElemental_Container", "Target_DominatePerson", "Target_HoldMonster", "Target_PlanarBinding", "Target_Seeming", "Throw_Telekinesis", "Wall_WallOfStone", "Target_Banishment", "Target_Blight", "Target_Confusion", "Target_ConjureElementals_Minor_Container", "Teleportation_DimensionDoor", "Target_BlackTentacles", "Shout_FireShield", "Target_Invisibility_Greater", "Target_IceStorm", "Target_ResilientSphere", "Target_PhantasmalKiller", "Target_Polymorph", "Target_Stoneskin", "Wall_WallOfFire", "Target_AnimateDead", "Target_BestowCurse", "Shout_Blink", "Target_Counterspell", "Zone_Fear", "Target_FeignDeath", "Projectile_Fireball", "Target_Fly", "Target_GaseousForm", "Target_GlyphOfWarding", "Target_Haste", "Target_HypnoticPattern", "Zone_LightningBolt", "Target_ProtectionFromEnergy", "Target_RemoveCurse", "Target_SleetStorm", "Target_Slow", "Target_StinkingCloud", "Target_VampiricTouch", "Target_ArcaneLock", "Target_Blindness", "Shout_Blur", "Target_CloudOfDaggers", "Target_CrownOfMadness", "Target_Darkness", "Target_Darkvision", "Shout_DetectThoughts", "Target_EnlargeReduce", "Target_FlamingSphere", "Zone_GustOfWind", "Target_HoldPerson", "Target_Invisibility", "Target_Knock", "Target_MagicWeapon", "Projectile_AcidArrow", "Shout_MirrorImage", "Target_MistyStep", "Target_PhantasmalForce", "Projectile_RayOfEnfeeblement", "Projectile_ScorchingRay", "Shout_SeeInvisibility", "Shout_ShadowBlade_Class", "Target_Shatter", "Target_Web", "Zone_BurningHands", "Target_CharmPerson", "Projectile_ChromaticOrb", "Zone_ColorSpray", "Shout_DisguiseSelf", "Shout_ExpeditiousRetreat", "Shout_FalseLife", "Shout_FeatherFall", "Target_FindFamiliar", "Target_FogCloud", "Target_Grease", "Projectile_IceKnife", "Target_Jump", "Target_Longstrider", "Target_MageArmor", "Projectile_MagicMissile", "Target_ProtectionFromEvilAndGood", "Projectile_RayOfSickness", "Shout_Shield_Wizard", "Target_Sleep", "Target_HideousLaughter", "Zone_Thunderwave", "Projectile_WitchBolt" },
        // Wizard SLevel 6 (GustavX__Public_GustavX)
        ["bc917f22-7f71-4a25-9a77-7d2f91a96a65"] = new[] { "Teleportation_ArcaneGate", "Projectile_ChainLightning", "Target_CircleOfDeath", "Target_CreateUndead", "Projectile_Disintegrate", "Target_Eyebite", "Target_FleshToStone", "Target_GlobeOfInvulnerability", "Target_FreezingSphere", "Target_IrresistibleDance", "Zone_Sunbeam", "Wall_WallOfIce", "Target_Cloudkill", "Zone_ConeOfCold", "Target_ConjureElemental_Container", "Target_DominatePerson", "Target_HoldMonster", "Target_PlanarBinding", "Target_Seeming", "Throw_Telekinesis", "Wall_WallOfStone", "Target_Banishment", "Target_Blight", "Target_Confusion", "Target_ConjureElementals_Minor_Container", "Teleportation_DimensionDoor", "Target_BlackTentacles", "Shout_FireShield", "Target_Invisibility_Greater", "Target_IceStorm", "Target_ResilientSphere", "Target_PhantasmalKiller", "Target_Polymorph", "Target_Stoneskin", "Wall_WallOfFire", "Target_AnimateDead", "Target_BestowCurse", "Shout_Blink", "Target_Counterspell", "Zone_Fear", "Target_FeignDeath", "Projectile_Fireball", "Target_Fly", "Target_GaseousForm", "Target_GlyphOfWarding", "Target_Haste", "Target_HypnoticPattern", "Zone_LightningBolt", "Target_ProtectionFromEnergy", "Target_RemoveCurse", "Target_SleetStorm", "Target_Slow", "Target_StinkingCloud", "Target_VampiricTouch", "Target_ArcaneLock", "Target_Blindness", "Shout_Blur", "Target_CloudOfDaggers", "Target_CrownOfMadness", "Target_Darkness", "Target_Darkvision", "Shout_DetectThoughts", "Target_EnlargeReduce", "Target_FlamingSphere", "Zone_GustOfWind", "Target_HoldPerson", "Target_Invisibility", "Target_Knock", "Target_MagicWeapon", "Projectile_AcidArrow", "Shout_MirrorImage", "Target_MistyStep", "Target_PhantasmalForce", "Projectile_RayOfEnfeeblement", "Projectile_ScorchingRay", "Shout_SeeInvisibility", "Shout_ShadowBlade_Class", "Target_Shatter", "Target_Web", "Zone_BurningHands", "Target_CharmPerson", "Projectile_ChromaticOrb", "Zone_ColorSpray", "Shout_DisguiseSelf", "Shout_ExpeditiousRetreat", "Shout_FalseLife", "Shout_FeatherFall", "Target_FindFamiliar", "Target_FogCloud", "Target_Grease", "Projectile_IceKnife", "Target_Jump", "Target_Longstrider", "Target_MageArmor", "Projectile_MagicMissile", "Target_ProtectionFromEvilAndGood", "Projectile_RayOfSickness", "Shout_Shield_Wizard", "Target_Sleep", "Target_HideousLaughter", "Zone_Thunderwave", "Projectile_WitchBolt" },
        // Cleric cantrips (Wisdom) (GustavX__Public_GustavX)
        ["2f43a103-5bf1-4534-b14f-663decc0c525"] = new[] { "Shout_BladeWard", "Target_BurstingSinew", "Target_Guidance", "Target_Light", "Shout_ProduceFlame", "Target_Resistance", "Target_SacredFlame", "Shout_Thaumaturgy", "Target_TollTheDead" },
        // Rogue (Arcane Trickster) spells (Shared__Public_Shared)
        ["4b629bbb-203b-4382-9786-755bf897567f"] = new[] { "Target_CharmPerson", "Zone_ColorSpray", "Shout_DisguiseSelf", "Target_HideousLaughter", "Target_Sleep" },
        // Rogue Arcane Trickster SLevel 2 (Shared__Public_SharedDev)
        ["f9fd64f1-f417-4544-94a9-51d8876d68df"] = new[] { "Shout_Blur", "Target_CrownOfMadness", "Target_HoldPerson", "Target_Invisibility", "Shout_MirrorImage", "Target_PhantasmalForce", "Target_HideousLaughter", "Target_CharmPerson", "Zone_ColorSpray", "Shout_DisguiseSelf", "Target_Sleep" },
        // Fighter, Arcane Archer 3 (GustavX__Public_GustavX)
        ["ca17da37-65bc-4d00-96d1-61e48fcfb51d"] = new[] { "Projectile_ArcaneShot_BanishingArrow", "Projectile_ArcaneShot_BeguilingArrow", "Projectile_ArcaneShot_BurstingArrow", "Projectile_ArcaneShot_EnfeeblingArrow", "Projectile_ArcaneShot_GraspingArrow", "Projectile_ArcaneShot_SeekingArrow", "Projectile_ArcaneShot_ShadowArrow", "Zone_ArcaneShot_PiercingArrow" },
        // Fighter, Arcane Archer Cantrip (GustavX__Public_GustavX)
        ["a8a358c4-d5d5-4cf8-baa1-0ac682aebd0a"] = new[] { "Target_Guidance", "Target_Light", "Target_TrueStrike" },
        // Fighter fighting style (Shared__Public_Shared)
        ["da3203d8-750a-4de1-b8eb-1eccfccddf46"] = new[] { "FightingStyle_Archery", "FightingStyle_Defense", "FightingStyle_Dueling", "FightingStyle_GreatWeaponFighting", "FightingStyle_Protection", "FightingStyle_TwoWeaponFighting" },
        // Paladin Fighting Styles (Shared__Public_Shared)
        ["f8ebba38-932a-4c64-ae55-3df23e2f60fa"] = new[] { "FightingStyle_Defense", "FightingStyle_Dueling", "FightingStyle_GreatWeaponFighting", "FightingStyle_Protection" },
    };

    public static string[] Get(string listId) =>
        Lists.TryGetValue(listId, out var list) ? list : throw new SaveFormatException("The editor has no copy of game list " + listId + ".");
}


/// <summary>
/// The hand-coded level tables from the levels-to-12 revision, each level copied from a game-made save
/// (Ref before/after pairs and the 23 earlier reference saves). Kept only as the oracle the generated
/// table (LevelUpTable) must reproduce.
/// </summary>
public static class HandLevelTables
{
    private static ChoiceGroup Spell(long ownerType, string owner, int index, string text, string list, int count, bool replace = false) =>
        new("Spell", ownerType, owner, index, text, list, count, replace, HandListData.Get(list));

    private static ChoiceGroup Style(long ownerType, string owner, string list) =>
        new("Passive", ownerType, owner, 0, "FightingStyle", list, 1, false, HandListData.Get(list));
    private static ChoiceLevel L(string cls, int lvl, string sub, bool feat, string evidence, params ChoiceGroup[] groups) =>
        new(cls, lvl, sub, false, false, feat, groups, evidence);

    public static IEnumerable<ChoiceLevel> Build()
    {
        const string E = LevelUpRecords.EmptyGuid;
        // Round 2 (Ref 2 -> Ref 3, Ref 3 -> Ref 4).
        yield return new(Wizard, 2, EvocationSchool, true, false, false, new[] { Spell(4, EvocationSchool, 0, " ", WizardLevel1List, 2) }, "Ref 2 to Ref 3; Ref Wizard 2");
        yield return new(Fighter, 1, E, false, true, false, new[] { Style(3, Fighter, FighterStyleList) }, "Ref 3 to Ref 4; Ref Wiz Fighter 4");

        // Paladin, Oath of the Ancients (Ref Paladin 2).
        yield return L(Paladin, 2, Ancients, false, "Ref Paladin 2", Style(3, Paladin, PaladinStyleList));

        // Cleric, Trickery Domain (Ref Cleric 4 and 10): a class cantrip.
        yield return L(Cleric, 4, TrickeryDomain, true, "Ref Cleric 4", Spell(3, Cleric, 0, "", ClericCantrips, 1));
        yield return L(Cleric, 10, TrickeryDomain, false, "Ref Cleric 10", Spell(3, Cleric, 0, "", ClericCantrips, 1));

        // Wizard, Evocation School (Ref Wizard 3-12): the school's progression picks, owner = the school.
        string[] wizardList = { "", "", WizardLevel1List, WizardLevel2List, WizardLevel2List, WizardLevel3List, WizardLevel3List,
            WizardLevel4List, WizardLevel4List, WizardLevel5List, WizardLevel5List, WizardLevel6List, WizardLevel6List };
        for (int lvl = 3; lvl <= 12; lvl++)
        {
            bool cantrip = lvl == 4 || lvl == 10;
            var groups = cantrip
                ? new[] { Spell(4, EvocationSchool, 0, "", WizardCantrips, 1), Spell(4, EvocationSchool, 1, " ", wizardList[lvl], 2) }
                : new[] { Spell(4, EvocationSchool, 0, " ", wizardList[lvl], 2) };
            yield return L(Wizard, lvl, EvocationSchool, lvl is 4 or 8 or 12, "Ref Wizard " + lvl, groups);
        }

        // Rogue, Arcane Trickster (Ref Rogue 3-12).
        const string A = ArcaneTrickster;
        yield return new(Rogue, 3, A, true, false, false, new[]
        {
            Spell(4, A, 0, "", WizardCantrips, 2), Spell(4, A, 1, "ArcaneTricksterIlluEnch", TricksterLevel1List, 2),
            Spell(4, A, 2, "ArcaneTricksterAny", WizardLevel1List, 1)
        }, "Ref Rogue 3");
        yield return L(Rogue, 4, A, true, "Ref Rogue 4", Spell(4, A, 0, "ArcaneTricksterIlluEnch", TricksterLevel1List, 1), Spell(4, A, 1, "ArcaneTricksterAny", WizardLevel1List, 0, true));
        yield return L(Rogue, 5, A, false, "Ref Rogue 5", Spell(4, A, 0, "ArcaneTricksterAny", WizardLevel1List, 0, true));
        yield return L(Rogue, 6, A, false, "Ref Rogue 6",
            new ChoiceGroup("Expertise", 3, Rogue, 0, "", ExpertiseList, 2, false, SkillNamesInGameOrder),
            Spell(4, A, 0, "ArcaneTricksterAny", WizardLevel1List, 0, true));
        yield return L(Rogue, 7, A, false, "Ref Rogue 7", Spell(4, A, 0, "ArcaneTricksterIlluEnch", TricksterLevel2List, 1), Spell(4, A, 1, "ArcaneTricksterAny", WizardLevel2List, 0, true));
        yield return L(Rogue, 8, A, true, "Ref Rogue 8", Spell(4, A, 0, "ArcaneTricksterAny", WizardLevel2List, 1, true));
        yield return L(Rogue, 9, A, false, "Ref Rogue 9", Spell(4, A, 0, "ArcaneTricksterAny", WizardLevel2List, 0, true));
        yield return L(Rogue, 10, A, true, "Ref Rogue 10", Spell(4, A, 0, "ArcaneTricksterIlluEnch", TricksterLevel2List, 1), Spell(4, A, 1, " ", WizardCantrips, 1));
        yield return L(Rogue, 11, A, false, "Ref Rogue 11", Spell(4, A, 0, "ArcaneTricksterIlluEnch", TricksterLevel2List, 1));
        yield return L(Rogue, 12, A, true, "Ref Rogue 12", Spell(4, A, 0, "ArcaneTricksterAny", WizardLevel2List, 0, true));

        // Fighter, Champion 10: a second fighting style, owner = the subclass (Ref Fighter 10).
        yield return L(Fighter, 10, Champion, false, "Ref Fighter 10", Style(4, Champion, FighterStyleList));

        // Fighter, Arcane Archer (Ref Wiz Fighter 6-12: Fighter levels 3-9 after Wizard 3).
        const string AA = ArcaneArcher;
        yield return new(Fighter, 3, AA, true, false, false, new[] { Spell(4, AA, 0, "", ArcaneArcherCantrips, 1), Spell(4, AA, 1, "ArcaneShot", ArcaneShotList, 3) }, "Ref Wiz Fighter 6");
        yield return L(Fighter, 4, AA, true, "Ref Wiz Fighter 7", Spell(4, AA, 0, "ArcaneShot", ArcaneShotList, 0, true));
        yield return L(Fighter, 5, AA, false, "Ref Wiz Fighter 8", Spell(4, AA, 0, "ArcaneShot", ArcaneShotList, 0, true));
        yield return L(Fighter, 6, AA, true, "Ref Wiz Fighter 9", Spell(4, AA, 0, "ArcaneShot", ArcaneShotList, 0, true));
        yield return L(Fighter, 7, AA, false, "Ref Wiz Fighter 10", Spell(4, AA, 0, "ArcaneShot", ArcaneShotList, 1));
        yield return L(Fighter, 8, AA, true, "Ref Wiz Fighter 11", Spell(4, AA, 0, "ArcaneShot", ArcaneShotList, 0, true));
        yield return L(Fighter, 9, AA, false, "Ref Wiz Fighter 12", Spell(4, AA, 0, "ArcaneShot", ArcaneShotList, 0, true));
    }


    /// <summary>
    /// Levels seen in game-made saves with no recorded choices besides the subclass and a feat.
    /// SubclassId is the subclass the character had (or picked) at that level; "" means none yet.
    /// FeatLevel means the game recorded a feat on that level.
    /// </summary>
    public static readonly IReadOnlyList<Evidence> NoChoiceLevels = new Evidence[]
    {
        new("114e7aee-d1d4-4371-8d90-8a2080592faf", 11, "f013d01b-3310-43f7-81bf-a51130442b5e", false, false), // Cleric 11 TrickeryDomain n=8
        new("114e7aee-d1d4-4371-8d90-8a2080592faf", 12, "f013d01b-3310-43f7-81bf-a51130442b5e", false, true), // Cleric 12 TrickeryDomain n=8
        new("114e7aee-d1d4-4371-8d90-8a2080592faf", 2, "4b5da2f5-b999-4623-8bff-a63df5560fb3", false, false), // Cleric 2 LifeDomain n=2
        new("114e7aee-d1d4-4371-8d90-8a2080592faf", 2, "89bacf1b-8f15-4972-ada7-bf59c7c78441", false, false), // Cleric 2 TempestDomain n=1
        new("114e7aee-d1d4-4371-8d90-8a2080592faf", 2, "f013d01b-3310-43f7-81bf-a51130442b5e", false, false), // Cleric 2 TrickeryDomain n=12
        new("114e7aee-d1d4-4371-8d90-8a2080592faf", 3, "4b5da2f5-b999-4623-8bff-a63df5560fb3", false, false), // Cleric 3 LifeDomain n=2
        new("114e7aee-d1d4-4371-8d90-8a2080592faf", 3, "89bacf1b-8f15-4972-ada7-bf59c7c78441", false, false), // Cleric 3 TempestDomain n=1
        new("114e7aee-d1d4-4371-8d90-8a2080592faf", 3, "f013d01b-3310-43f7-81bf-a51130442b5e", false, false), // Cleric 3 TrickeryDomain n=12
        new("114e7aee-d1d4-4371-8d90-8a2080592faf", 5, "4b5da2f5-b999-4623-8bff-a63df5560fb3", false, false), // Cleric 5 LifeDomain n=2
        new("114e7aee-d1d4-4371-8d90-8a2080592faf", 5, "89bacf1b-8f15-4972-ada7-bf59c7c78441", false, false), // Cleric 5 TempestDomain n=1
        new("114e7aee-d1d4-4371-8d90-8a2080592faf", 5, "f013d01b-3310-43f7-81bf-a51130442b5e", false, false), // Cleric 5 TrickeryDomain n=12
        new("114e7aee-d1d4-4371-8d90-8a2080592faf", 6, "4b5da2f5-b999-4623-8bff-a63df5560fb3", false, false), // Cleric 6 LifeDomain n=2
        new("114e7aee-d1d4-4371-8d90-8a2080592faf", 6, "f013d01b-3310-43f7-81bf-a51130442b5e", false, false), // Cleric 6 TrickeryDomain n=12
        new("114e7aee-d1d4-4371-8d90-8a2080592faf", 7, "4b5da2f5-b999-4623-8bff-a63df5560fb3", false, false), // Cleric 7 LifeDomain n=2
        new("114e7aee-d1d4-4371-8d90-8a2080592faf", 7, "f013d01b-3310-43f7-81bf-a51130442b5e", false, false), // Cleric 7 TrickeryDomain n=12
        new("114e7aee-d1d4-4371-8d90-8a2080592faf", 8, "f013d01b-3310-43f7-81bf-a51130442b5e", false, true), // Cleric 8 TrickeryDomain n=12
        new("114e7aee-d1d4-4371-8d90-8a2080592faf", 9, "f013d01b-3310-43f7-81bf-a51130442b5e", false, false), // Cleric 9 TrickeryDomain n=12
        new("721dfac3-92d4-41f5-b773-b7072a86232f", 11, "0a01dc6b-ab1a-4c0e-8a5e-4787fe1f2caf", false, false), // Fighter 11 Champion n=8
        new("721dfac3-92d4-41f5-b773-b7072a86232f", 12, "0a01dc6b-ab1a-4c0e-8a5e-4787fe1f2caf", false, true), // Fighter 12 Champion n=8
        new("721dfac3-92d4-41f5-b773-b7072a86232f", 2, "", false, false), // Fighter 2  n=21
        new("721dfac3-92d4-41f5-b773-b7072a86232f", 3, "0a01dc6b-ab1a-4c0e-8a5e-4787fe1f2caf", true, false), // Fighter 3 Champion (subclass chosen) n=14
        new("721dfac3-92d4-41f5-b773-b7072a86232f", 4, "0a01dc6b-ab1a-4c0e-8a5e-4787fe1f2caf", false, true), // Fighter 4 Champion n=8
        new("721dfac3-92d4-41f5-b773-b7072a86232f", 4, "e668c6f1-5149-4b10-ab7e-3637ed444066", false, true), // Fighter 4 BattleMaster n=3
        new("721dfac3-92d4-41f5-b773-b7072a86232f", 5, "0a01dc6b-ab1a-4c0e-8a5e-4787fe1f2caf", false, false), // Fighter 5 Champion n=8
        new("721dfac3-92d4-41f5-b773-b7072a86232f", 5, "e668c6f1-5149-4b10-ab7e-3637ed444066", false, false), // Fighter 5 BattleMaster n=3
        new("721dfac3-92d4-41f5-b773-b7072a86232f", 6, "0a01dc6b-ab1a-4c0e-8a5e-4787fe1f2caf", false, true), // Fighter 6 Champion n=8
        new("721dfac3-92d4-41f5-b773-b7072a86232f", 6, "e668c6f1-5149-4b10-ab7e-3637ed444066", false, true), // Fighter 6 BattleMaster n=3
        new("721dfac3-92d4-41f5-b773-b7072a86232f", 7, "0a01dc6b-ab1a-4c0e-8a5e-4787fe1f2caf", false, false), // Fighter 7 Champion n=8
        new("721dfac3-92d4-41f5-b773-b7072a86232f", 8, "0a01dc6b-ab1a-4c0e-8a5e-4787fe1f2caf", false, true), // Fighter 8 Champion n=8
        new("721dfac3-92d4-41f5-b773-b7072a86232f", 9, "0a01dc6b-ab1a-4c0e-8a5e-4787fe1f2caf", false, false), // Fighter 9 Champion n=8
        new("c4598bdb-fc07-40dd-a62c-90cc138bd76f", 2, "", false, false), // Monk 2  n=1
        new("c4598bdb-fc07-40dd-a62c-90cc138bd76f", 3, "2a5e3097-384c-4d29-8d6e-054fdfd26b80", true, false), // Monk 3 OpenHand (subclass chosen) n=1
        new("c4598bdb-fc07-40dd-a62c-90cc138bd76f", 4, "2a5e3097-384c-4d29-8d6e-054fdfd26b80", false, true), // Monk 4 OpenHand n=1
        new("c4598bdb-fc07-40dd-a62c-90cc138bd76f", 5, "2a5e3097-384c-4d29-8d6e-054fdfd26b80", false, false), // Monk 5 OpenHand n=1
        new("c4598bdb-fc07-40dd-a62c-90cc138bd76f", 6, "2a5e3097-384c-4d29-8d6e-054fdfd26b80", false, false), // Monk 6 OpenHand n=1
        new("d8cadb42-0ff9-4049-afaf-e5d78d06a399", 2, "", false, false), // Barbarian 2  n=9
        new("d8cadb42-0ff9-4049-afaf-e5d78d06a399", 3, "32eee7d8-1b2f-4de5-b9ee-78fbd286c6ef", true, false), // Barbarian 3 BerserkerPath (subclass chosen) n=9
        new("d8cadb42-0ff9-4049-afaf-e5d78d06a399", 4, "32eee7d8-1b2f-4de5-b9ee-78fbd286c6ef", false, true), // Barbarian 4 BerserkerPath n=8
        new("d8cadb42-0ff9-4049-afaf-e5d78d06a399", 5, "32eee7d8-1b2f-4de5-b9ee-78fbd286c6ef", false, false), // Barbarian 5 BerserkerPath n=8
        new("d8cadb42-0ff9-4049-afaf-e5d78d06a399", 6, "32eee7d8-1b2f-4de5-b9ee-78fbd286c6ef", false, false), // Barbarian 6 BerserkerPath n=2
        new("d8cadb42-0ff9-4049-afaf-e5d78d06a399", 7, "32eee7d8-1b2f-4de5-b9ee-78fbd286c6ef", false, false), // Barbarian 7 BerserkerPath n=1
        new("e8b1eab0-ef11-40a2-8a0b-cee8d062bf2a", 10, "b53a8061-f31d-4985-adfe-d4d691a918d9", false, true), // Rogue 10 Assassin n=8
        new("e8b1eab0-ef11-40a2-8a0b-cee8d062bf2a", 11, "b53a8061-f31d-4985-adfe-d4d691a918d9", false, false), // Rogue 11 Assassin n=8
        new("e8b1eab0-ef11-40a2-8a0b-cee8d062bf2a", 12, "b53a8061-f31d-4985-adfe-d4d691a918d9", false, true), // Rogue 12 Assassin n=8
        new("e8b1eab0-ef11-40a2-8a0b-cee8d062bf2a", 2, "", false, false), // Rogue 2  n=19
        new("e8b1eab0-ef11-40a2-8a0b-cee8d062bf2a", 3, "32c7b8df-a6ec-4848-a9db-c0dce781beb9", true, false), // Rogue 3 Thief (subclass chosen) n=6
        new("e8b1eab0-ef11-40a2-8a0b-cee8d062bf2a", 3, "b53a8061-f31d-4985-adfe-d4d691a918d9", true, false), // Rogue 3 Assassin (subclass chosen) n=8
        new("e8b1eab0-ef11-40a2-8a0b-cee8d062bf2a", 4, "32c7b8df-a6ec-4848-a9db-c0dce781beb9", false, true), // Rogue 4 Thief n=6
        new("e8b1eab0-ef11-40a2-8a0b-cee8d062bf2a", 4, "b53a8061-f31d-4985-adfe-d4d691a918d9", false, true), // Rogue 4 Assassin n=8
        new("e8b1eab0-ef11-40a2-8a0b-cee8d062bf2a", 5, "b53a8061-f31d-4985-adfe-d4d691a918d9", false, false), // Rogue 5 Assassin n=8
        new("e8b1eab0-ef11-40a2-8a0b-cee8d062bf2a", 7, "b53a8061-f31d-4985-adfe-d4d691a918d9", false, false), // Rogue 7 Assassin n=8
        new("e8b1eab0-ef11-40a2-8a0b-cee8d062bf2a", 8, "b53a8061-f31d-4985-adfe-d4d691a918d9", false, true), // Rogue 8 Assassin n=8
        new("e8b1eab0-ef11-40a2-8a0b-cee8d062bf2a", 9, "b53a8061-f31d-4985-adfe-d4d691a918d9", false, false), // Rogue 9 Assassin n=8
        new("ff4d9497-023c-434a-bd14-82fc367e991c", 10, "b36d247e-d39f-4ae9-9476-3ec315c55789", false, false), // Paladin 10 Ancients n=8
        new("ff4d9497-023c-434a-bd14-82fc367e991c", 3, "3cc3d397-c47d-4966-87ae-88827f73f645", false, false), // Paladin 3 Vengeance n=1
        new("ff4d9497-023c-434a-bd14-82fc367e991c", 3, "b36d247e-d39f-4ae9-9476-3ec315c55789", false, false), // Paladin 3 Ancients n=14
        new("ff4d9497-023c-434a-bd14-82fc367e991c", 4, "3cc3d397-c47d-4966-87ae-88827f73f645", false, true), // Paladin 4 Vengeance n=1
        new("ff4d9497-023c-434a-bd14-82fc367e991c", 4, "b36d247e-d39f-4ae9-9476-3ec315c55789", false, true), // Paladin 4 Ancients n=14
        new("ff4d9497-023c-434a-bd14-82fc367e991c", 5, "3cc3d397-c47d-4966-87ae-88827f73f645", false, false), // Paladin 5 Vengeance n=1
        new("ff4d9497-023c-434a-bd14-82fc367e991c", 5, "b36d247e-d39f-4ae9-9476-3ec315c55789", false, false), // Paladin 5 Ancients n=14
        new("ff4d9497-023c-434a-bd14-82fc367e991c", 6, "3cc3d397-c47d-4966-87ae-88827f73f645", false, false), // Paladin 6 Vengeance n=1
        new("ff4d9497-023c-434a-bd14-82fc367e991c", 6, "b36d247e-d39f-4ae9-9476-3ec315c55789", false, false), // Paladin 6 Ancients n=14
        new("ff4d9497-023c-434a-bd14-82fc367e991c", 7, "b36d247e-d39f-4ae9-9476-3ec315c55789", false, false), // Paladin 7 Ancients n=8
        new("ff4d9497-023c-434a-bd14-82fc367e991c", 8, "b36d247e-d39f-4ae9-9476-3ec315c55789", false, true), // Paladin 8 Ancients n=8
        new("ff4d9497-023c-434a-bd14-82fc367e991c", 9, "b36d247e-d39f-4ae9-9476-3ec315c55789", false, false), // Paladin 9 Ancients n=8
        // 2027-01-01 reference saves (research/levelrefs): Ref Paladin 11-12, Ref Barbarian 8-12.
        new("ff4d9497-023c-434a-bd14-82fc367e991c", 11, "b36d247e-d39f-4ae9-9476-3ec315c55789", false, false), // Paladin 11 Ancients
        new("ff4d9497-023c-434a-bd14-82fc367e991c", 12, "b36d247e-d39f-4ae9-9476-3ec315c55789", false, true), // Paladin 12 Ancients (Great Weapon Master)
        new("d8cadb42-0ff9-4049-afaf-e5d78d06a399", 8, "32eee7d8-1b2f-4de5-b9ee-78fbd286c6ef", false, true), // Barbarian 8 BerserkerPath (Ability Improvement)
        new("d8cadb42-0ff9-4049-afaf-e5d78d06a399", 9, "32eee7d8-1b2f-4de5-b9ee-78fbd286c6ef", false, false), // Barbarian 9 BerserkerPath
        new("d8cadb42-0ff9-4049-afaf-e5d78d06a399", 10, "32eee7d8-1b2f-4de5-b9ee-78fbd286c6ef", false, false), // Barbarian 10 BerserkerPath
        new("d8cadb42-0ff9-4049-afaf-e5d78d06a399", 11, "32eee7d8-1b2f-4de5-b9ee-78fbd286c6ef", false, false), // Barbarian 11 BerserkerPath
        new("d8cadb42-0ff9-4049-afaf-e5d78d06a399", 12, "32eee7d8-1b2f-4de5-b9ee-78fbd286c6ef", false, true), // Barbarian 12 BerserkerPath (Ability Improvement)
    };
}

/// <summary>The generated level-up table must reproduce every level the game-made reference saves show.</summary>
public sealed class GeneratedLevelTableTests
{
    private static string Key(ChoiceLevel c) => $"{c.ClassId}|{c.ClassLevel}|{(c.Multiclass && !c.ChoosesSubclass ? "" : c.SubclassId)}|{c.ChoosesSubclass}|{c.Multiclass}".ToLowerInvariant();

    private static string Describe(ChoiceGroup g) =>
        $"{g.Kind}/{g.OwnerType}/{g.OwnerId.ToLowerInvariant()}/{g.BaseIndex}/'{g.BaseText}'/{g.ListId.ToLowerInvariant()}/{g.Count}/{g.Replace}/{(g.Replace ? g.SwapCount : 0)}/{g.ProficientOnly}/[{string.Join(",", g.Options)}]";

    [Fact, Trait("Category", "Core")]
    public void Generated_picks_match_every_reference_level()
    {
        var generated = LevelUpChoiceRules.Levels.ToDictionary(Key);
        var problems = new List<string>();
        foreach (var hand in HandLevelTables.Build())
        {
            // Arcane Archer levels were checked on Fighter levels taken after Wizard; the rule is the same level.
            if (!generated.TryGetValue(Key(hand), out var gen)) { problems.Add("missing " + Key(hand) + " (" + hand.Evidence + ")"); continue; }
            if (gen.FeatLevel != hand.FeatLevel) problems.Add("feat differs " + Key(hand));
            var a = hand.Groups.Select(Describe).ToList();
            var b = gen.Groups.Select(Describe).ToList();
            if (!a.SequenceEqual(b)) problems.Add(hand.Evidence + ": hand " + string.Join(" ; ", a) + " | generated " + string.Join(" ; ", b));
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact, Trait("Category", "Core")]
    public void Generated_no_choice_levels_cover_every_observed_level()
    {
        var problems = new List<string>();
        foreach (var e in HandLevelTables.NoChoiceLevels)
        {
            var gen = LevelUpRules.Find(e.ClassId, e.ClassLevel, e.SubclassId, e.ChoosesSubclass);
            if (gen == null) problems.Add($"missing {LevelUpRules.ClassName(e.ClassId)} {e.ClassLevel} {LevelUpRules.SubclassName(e.SubclassId)} chooses={e.ChoosesSubclass}");
            else if (gen.FeatLevel != e.FeatLevel) problems.Add($"feat differs {LevelUpRules.ClassName(e.ClassId)} {e.ClassLevel}");
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact, Trait("Category", "Core")]
    public void Generated_lists_match_the_hand_copies()
    {
        foreach (var (id, items) in HandListData.Lists)
            Assert.Equal(items, LevelUpTable.ListItems(id));
    }

    [Fact, Trait("Category", "Core")]
    public void Table_has_every_class_and_subclass_and_each_level_once()
    {
        Assert.Equal(12, LevelUpTable.Classes.Count);
        Assert.Equal(58, LevelUpTable.Subclasses.Count);
        foreach (var s in LevelUpTable.Subclasses)
        {
            Assert.NotNull(LevelUpTable.Class(s.Parent!));
            Assert.NotEqual("Unknown subclass", LevelUpRules.SubclassName(s.Id));
        }
        foreach (var c in LevelUpTable.Classes)
            for (int level = 1; level <= 12; level++)
                Assert.Single(c.Rows, r => r.Level == level && !r.Multiclass);
        // Each (class, level, subclass) has one plan; writable levels are either no-choice or picks, never both.
        var keys = LevelUpTable.AllLevels().Select(p => $"{p.ClassId}|{p.ClassLevel}|{p.SubclassId}|{p.Multiclass}").ToList();
        Assert.Equal(keys.Count, keys.Distinct().Count());
        foreach (var e in LevelUpRules.NoChoiceLevels)
            Assert.Null(LevelUpChoiceRules.Find(e.ClassId, e.ClassLevel, e.SubclassId, e.ChoosesSubclass, false));
    }

    [Fact, Trait("Category", "Core")]
    public void Kinds_the_editor_cannot_write_are_refused_in_plain_english()
    {
        const string Sorcerer = "784001e2-c96d-4153-beb6-2adbef5abc92";
        const string Bladesinging = "8047cf29-2c79-4f12-a4bf-d965a023be63";
        const string Lore = "d21368ac-c776-465c-9dcf-6123dd52734f";
        const string Bard = "92cd50b6-eb1b-4824-8adb-853e90c34c90";
        // Unlocked from game-made pairs: Bladesinging 2 (weapon pick), Lore 3 (skills), multiclass with a level 1 subclass.
        Assert.Null(LevelUpRules.Refusal(LevelUpChoiceRules.Wizard, 2, Bladesinging, true));
        Assert.Null(LevelUpRules.Refusal(Bard, 3, Lore, true));
        Assert.Null(LevelUpRules.Refusal(Sorcerer, 1, "", false, true));
        Assert.Null(LevelUpChoiceRules.NewClass(Sorcerer));
        Assert.NotNull(LevelUpChoiceRules.NewClassWithSubclass(Sorcerer));
        // Unlocked 2027-01-01 from Ref Multi Cleric Knowledge 1 and Ref Multi Sorcerer Draconic 1 (every colour: one
        // list, one passive pick). Whatever is still refused says why in plain English.
        var still = LevelUpTable.AllLevels().Where(p => p.Refusal.Length > 0 && p.Refusal != "no multiclass level in the game data").ToList();
        Assert.DoesNotContain(still, p => LevelUpRules.SubclassName(p.SubclassId).Contains("Draconic"));
        Assert.DoesNotContain(still, p => LevelUpRules.SubclassName(p.SubclassId).Contains("Knowledge"));
        Assert.All(still, p => Assert.Matches("^[a-z]", p.Refusal));
    }

    /// <summary>
    /// Levels checked against level records the game itself wrote (saves on the build computer; tools/history-vs-table.py).
    /// Format per group: kind,owner type,owner,index,'base text',list,count,swap entries.
    /// </summary>
    [Theory, Trait("Category", "Core")]
    [InlineData("b4225a4b-4bbe-4d97-9e3c-4719dbd1487c", 2, "8866db28-7dda-4fd6-93ed-20eca16314f0", false,
        "Passive,3,b4225a4b-4bbe-4d97-9e3c-4719dbd1487c,0,'WarlockInvocations',333fb1b0-9398-4ca8-953e-6c0f9a59bbed,2,0;Spell,4,8866db28-7dda-4fd6-93ed-20eca16314f0,0,'',4823a292-f584-4f7f-8434-6630c72e5411,1,2")] // Warlock 2 (Fiend)
    [InlineData("784001e2-c96d-4153-beb6-2adbef5abc92", 3, "36286b0a-26f9-4b4e-9311-fd1404301d20", false,
        "Passive,3,784001e2-c96d-4153-beb6-2adbef5abc92,0,'Metamagic',c3506532-36eb-4d18-823e-497a537a9619,1,0;Spell,3,784001e2-c96d-4153-beb6-2adbef5abc92,0,'SorcererSpell',f80396e2-cb76-4694-b0db-5c34da61a478,1,2")] // Sorcerer 3
    [InlineData("721dfac3-92d4-41f5-b773-b7072a86232f", 3, "e668c6f1-5149-4b10-ab7e-3637ed444066", true,
        "Passive,4,e668c6f1-5149-4b10-ab7e-3637ed444066,0,'Maneuvers',e51a2ef5-3663-43f9-8e74-5e28520323f1,3,0")] // Battle Master 3 (two identical rows, one selector)
    [InlineData("92cd50b6-eb1b-4824-8adb-853e90c34c90", 3, "c4bd5252-d68a-4330-9431-5e8ab24c5f29", true,
        "Spell,3,92cd50b6-eb1b-4824-8adb-853e90c34c90,0,'BardSpells',7ea8f476-97a1-4256-8f10-afa76a845cce,1,1;Expertise,3,92cd50b6-eb1b-4824-8adb-853e90c34c90,0,'',f974ebd6-3725-4b90-bb5c-2b647d41615d,2,0;Passive,4,c4bd5252-d68a-4330-9431-5e8ab24c5f29,0,'FightingStyle',11f3b209-eb13-42d2-9fec-46dfc68fe619,1,0")] // Bard 3 (Swords)
    public void Plans_match_level_records_the_game_wrote(string cls, int level, string sub, bool choosing, string expected)
    {
        var plan = LevelUpTable.Plan(cls, level, sub, choosing, false);
        Assert.Equal("", plan.Refusal);
        Assert.Equal(expected, string.Join(";", plan.Groups.Select(g => $"{g.Kind},{g.OwnerType},{g.OwnerId},{g.BaseIndex},'{g.BaseText}',{g.ListId},{g.Count},{(g.Replace ? g.SwapCount : 0)}")));
    }
}
