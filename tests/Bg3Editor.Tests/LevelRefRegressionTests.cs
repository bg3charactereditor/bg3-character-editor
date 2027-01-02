using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Bg3Editor.Core;
using Xunit;

namespace Bg3Editor.Tests;

/// <summary>
/// Levels 1 to 12 (2027-01-01 reference saves, research/levelrefs): for every level the game made, the editor takes the
/// game's "before" save plus the same choices and must store exactly what the game stored (LevelUpCanonical: every
/// stored byte of both record copies, every selector they point to, the class list and the level).
/// The one accepted difference: the game keeps the spells prepared on its level-up screen on the level records
/// (@80 list) until the save is loaded again; the editor writes those lists empty, as a freshly loaded save has them.
/// Saves are read from BG3_LEVELREFS or research/levelrefs/saves (never committed); the tests skip when absent.
/// </summary>
[Trait("Category", "LevelRefs")]
public sealed class LevelRefRegressionTests
{
    public static IEnumerable<object[]> Levels() => new[]
    {
        new object[] { "Paladin 2", "Ref Base L1", "Ref Paladin 2 - After", "throwaway campaign", new[] { "Paladin:::FightingStyle_Defense" } },
        new object[] { "Paladin 3", "Ref Paladin 2 - After", "Ref Paladin 3 - After", "throwaway campaign", new[] { "Paladin" } },
        new object[] { "Paladin 4", "Ref Paladin 3 - After", "Ref Paladin 4 - After", "throwaway campaign", new[] { "Paladin::Alert" } },
        new object[] { "Paladin 5", "Ref Paladin 4 - After", "Ref Paladin 5 - After", "throwaway campaign", new[] { "Paladin" } },
        new object[] { "Paladin 6", "Ref Paladin 5 - After", "Ref Paladin 6 - After", "throwaway campaign", new[] { "Paladin" } },
        new object[] { "Paladin 7", "Ref Paladin 6 - After", "Ref Paladin 7 - After", "throwaway campaign", new[] { "Paladin" } },
        new object[] { "Paladin 8", "Ref Paladin 7 - After", "Ref Paladin 8 - After", "throwaway campaign", new[] { "Paladin::Ability Improvement::Str+Str" } },
        new object[] { "Paladin 9", "Ref Paladin 8 - After", "Ref Paladin 9 - After", "throwaway campaign", new[] { "Paladin" } },
        new object[] { "Paladin 10", "Ref Paladin 9 - After", "Ref Paladin 10 - After", "throwaway campaign", new[] { "Paladin" } },
        new object[] { "Paladin 11", "Ref Paladin 10 - After", "Ref Paladin 11 - After", "throwaway campaign", new[] { "Paladin" } },
        new object[] { "Paladin 12", "Ref Paladin 11 - After", "Ref Paladin 12 - After", "throwaway campaign", new[] { "Paladin::Great Weapon Master" } },
        new object[] { "Cleric 2", "Ref Paladin 12 - After", "Ref Cleric 2 - After", "Shadowheart", new[] { "Cleric" } },
        new object[] { "Cleric 3", "Ref Cleric 2 - After", "Ref Cleric 3 - After", "Shadowheart", new[] { "Cleric" } },
        new object[] { "Cleric 4", "Ref Cleric 3 - After", "Ref Cleric 4 - After", "Shadowheart", new[] { "Cleric::Ability Improvement:Shout_BladeWard:Wis+Wis" } },
        new object[] { "Cleric 5", "Ref Cleric 4 - After", "Ref Cleric 5 - After", "Shadowheart", new[] { "Cleric" } },
        new object[] { "Cleric 6", "Ref Cleric 5 - After", "Ref Cleric 6 - After", "Shadowheart", new[] { "Cleric" } },
        new object[] { "Cleric 7", "Ref Cleric 6 - After", "Ref Cleric 7 - After", "Shadowheart", new[] { "Cleric" } },
        new object[] { "Cleric 8", "Ref Cleric 7 - After", "Ref Cleric 8 - After", "Shadowheart", new[] { "Cleric::Ability Improvement::Wis+Con" } },
        new object[] { "Cleric 9", "Ref Cleric 8 - After", "Ref Cleric 9 - After", "Shadowheart", new[] { "Cleric" } },
        new object[] { "Cleric 10", "Ref Cleric 9 - After", "Ref Cleric 10 - After", "Shadowheart", new[] { "Cleric:::Target_BurstingSinew" } },
        new object[] { "Cleric 11", "Ref Cleric 10 - After", "Ref Cleric 11 - After", "Shadowheart", new[] { "Cleric" } },
        new object[] { "Cleric 12", "Ref Cleric 11 - After", "Ref Cleric 12 - After", "Shadowheart", new[] { "Cleric::Lucky" } },
        new object[] { "Wizard 2", "Ref Cleric 12 - After", "Ref Wizard 2 - After", "Gale", new[] { "Wizard:Evocation::Zone_BurningHands+Projectile_ChromaticOrb" } },
        new object[] { "Wizard 3", "Ref Wizard 2 - After", "Ref Wizard 3 - After", "Gale", new[] { "Wizard:::Target_FlamingSphere+Target_HoldPerson" } },
        new object[] { "Wizard 4", "Ref Wizard 3 - After", "Ref Wizard 4 - After", "Gale", new[] { "Wizard::Ability Improvement:Projectile_AcidSplash+Target_ArcaneLock+Target_Blindness:Int+Int" } },
        new object[] { "Wizard 5", "Ref Wizard 4 - After", "Ref Wizard 5 - After", "Gale", new[] { "Wizard:::Target_AnimateDead+Target_Counterspell" } },
        new object[] { "Wizard 6", "Ref Wizard 5 - After", "Ref Wizard 6 - After", "Gale", new[] { "Wizard:::Target_BestowCurse+Shout_Blink" } },
        new object[] { "Wizard 7", "Ref Wizard 6 - After", "Ref Wizard 7 - After", "Gale", new[] { "Wizard:::Target_Banishment+Target_Blight" } },
        new object[] { "Wizard 8", "Ref Wizard 7 - After", "Ref Wizard 8 - After", "Gale", new[] { "Wizard::Ability Improvement:Target_Confusion+Target_ConjureElementals_Minor_Container:Int+Con" } },
        new object[] { "Wizard 9", "Ref Wizard 8 - After", "Ref Wizard 9 - After", "Gale", new[] { "Wizard:::Target_Cloudkill+Zone_ConeOfCold" } },
        new object[] { "Wizard 10", "Ref Wizard 9 - After", "Ref Wizard 10 - After", "Gale", new[] { "Wizard:::Target_BoomingBlade_ClassSpell+Target_ConjureElemental_Container+Target_DominatePerson" } },
        new object[] { "Wizard 11", "Ref Wizard 10 - After", "Ref Wizard 11 - After", "Gale", new[] { "Wizard:::Teleportation_ArcaneGate+Projectile_ChainLightning" } },
        new object[] { "Wizard 12", "Ref Wizard 11 - After", "Ref Wizard 12 - After", "Gale", new[] { "Wizard::Lucky:Target_CircleOfDeath+Target_CreateUndead" } },
        new object[] { "Rogue 2", "Ref Wizard 12 - After", "Ref Rogue 2 - After", "Astarion", new[] { "Rogue" } },
        new object[] { "Rogue 3", "Ref Rogue 2 - After", "Ref Rogue 3 - After", "Astarion", new[] { "Rogue:Arcane Trickster::Projectile_AcidSplash+Target_BoomingBlade_ClassSpell+Target_CharmPerson+Target_Sleep+Zone_BurningHands" } },
        new object[] { "Rogue 4", "Ref Rogue 3 - After", "Ref Rogue 4 - After", "Astarion", new[] { "Rogue::Ability Improvement:Shout_DisguiseSelf:Dex+Dex" } },
        new object[] { "Rogue 5", "Ref Rogue 4 - After", "Ref Rogue 5 - After", "Astarion", new[] { "Rogue" } },
        new object[] { "Rogue 6", "Ref Rogue 5 - After", "Ref Rogue 6 - After", "Astarion", new[] { "Rogue:::Deception+Persuasion" } },
        new object[] { "Rogue 7", "Ref Rogue 6 - After", "Ref Rogue 7 - After", "Astarion", new[] { "Rogue:::Target_Invisibility" } },
        new object[] { "Rogue 8", "Ref Rogue 7 - After", "Ref Rogue 8 - After", "Astarion", new[] { "Rogue::Ability Improvement:Target_ArcaneLock:Dex+Con" } },
        new object[] { "Rogue 9", "Ref Rogue 8 - After", "Ref Rogue 9 - After", "Astarion", new[] { "Rogue" } },
        new object[] { "Rogue 10", "Ref Rogue 9 - After", "Ref Rogue 10 - After", "Astarion", new[] { "Rogue::Lucky:Shout_Blur+Target_ChillTouch" } },
        new object[] { "Rogue 11", "Ref Rogue 10 - After", "Ref Rogue 11 - After", "Astarion", new[] { "Rogue:::Target_CrownOfMadness" } },
        new object[] { "Rogue 12", "Ref Rogue 11 - After", "Ref Rogue 12 - After", "Astarion", new[] { "Rogue::Ability Improvement::Con+Con" } },
        new object[] { "WizFighter 4", "Ref Wizard 3 - After", "Ref Wiz Fighter 4 - After", "Gale", new[] { "Fighter:::FightingStyle_Defense" } },
        new object[] { "WizFighter 5", "Ref Wiz Fighter 4 - After", "Ref Wiz Fighter 5 - After", "Gale", new[] { "Fighter" } },
        new object[] { "WizFighter 6", "Ref Wiz Fighter 5 - After", "Ref Wiz Fighter 6 - After", "Gale", new[] { "Fighter:Arcane Archer::Target_Guidance+Projectile_ArcaneShot_BanishingArrow+Projectile_ArcaneShot_BurstingArrow+Projectile_ArcaneShot_SeekingArrow" } },
        new object[] { "WizFighter 7", "Ref Wiz Fighter 6 - After", "Ref Wiz Fighter 7 - After", "Gale", new[] { "Fighter::Ability Improvement::Int+Int" } },
        new object[] { "WizFighter 8", "Ref Wiz Fighter 7 - After", "Ref Wiz Fighter 8 - After", "Gale", new[] { "Fighter" } },
        new object[] { "WizFighter 9", "Ref Wiz Fighter 8 - After", "Ref Wiz Fighter 9 - After", "Gale", new[] { "Fighter::Ability Improvement::Int+Con" } },
        new object[] { "WizFighter 10", "Ref Wiz Fighter 9 - After", "Ref Wiz Fighter 10 - After", "Gale", new[] { "Fighter:::Projectile_ArcaneShot_BeguilingArrow" } },
        new object[] { "WizFighter 11", "Ref Wiz Fighter 10 - After", "Ref Wiz Fighter 11 - After", "Gale", new[] { "Fighter::Lucky" } },
        new object[] { "WizFighter 12", "Ref Wiz Fighter 11 - After", "Ref Wiz Fighter 12 - After", "Gale", new[] { "Fighter" } },
        new object[] { "Barbarian 2", "Ref Barbarian 1 - Before", "Ref Barbarian 2 - After", "Tav", new[] { "Barbarian" } },
        new object[] { "Barbarian 3", "Ref Barbarian 2 - After", "Ref Barbarian 3 - After", "Tav", new[] { "Barbarian:Berserker" } },
        new object[] { "Barbarian 4", "Ref Barbarian 3 - After", "Ref Barbarian 4 - After", "Tav", new[] { "Barbarian::Ability Improvement::Str+Str" } },
        new object[] { "Barbarian 5", "Ref Barbarian 4 - After", "Ref Barbarian 5 - After", "Tav", new[] { "Barbarian" } },
        new object[] { "Barbarian 6", "Ref Barbarian 5 - After", "Ref Barbarian 6 - After", "Tav", new[] { "Barbarian" } },
        new object[] { "Barbarian 7", "Ref Barbarian 6 - After", "Ref Barbarian 7 - After", "Tav", new[] { "Barbarian" } },
        new object[] { "Barbarian 8", "Ref Barbarian 7 - After", "Ref Barbarian 8 - After", "Tav", new[] { "Barbarian::Ability Improvement::Str+Con" } },
        new object[] { "Barbarian 9", "Ref Barbarian 8 - After", "Ref Barbarian 9 - After", "Tav", new[] { "Barbarian" } },
        new object[] { "Barbarian 10", "Ref Barbarian 9 - After", "Ref Barbarian 10 - After", "Tav", new[] { "Barbarian" } },
        new object[] { "Barbarian 11", "Ref Barbarian 10 - After", "Ref Barbarian 11 - After", "Tav", new[] { "Barbarian" } },
        new object[] { "Barbarian 12", "Ref Barbarian 11 - After", "Ref Barbarian 12 - After", "Tav", new[] { "Barbarian::Ability Improvement::Con+Con" } },
        new object[] { "Fighter 2", "Ref Fighter 1 - Before", "Ref Fighter 2 - After", "Tav", new[] { "Fighter" } },
        new object[] { "Fighter 3", "Ref Fighter 2 - After", "Ref Fighter 3 - After", "Tav", new[] { "Fighter:Champion" } },
        new object[] { "Fighter 4", "Ref Fighter 3 - After", "Ref Fighter 4 - After", "Tav", new[] { "Fighter::Ability Improvement::Str+Str" } },
        new object[] { "Fighter 5", "Ref Fighter 4 - After", "Ref Fighter 5 - After", "Tav", new[] { "Fighter" } },
        new object[] { "Fighter 6", "Ref Fighter 5 - After", "Ref Fighter 6 - After", "Tav", new[] { "Fighter::Ability Improvement::Str+Con" } },
        new object[] { "Fighter 7", "Ref Fighter 6 - After", "Ref Fighter 7 - After", "Tav", new[] { "Fighter" } },
        new object[] { "Fighter 8", "Ref Fighter 7 - After", "Ref Fighter 8 - After", "Tav", new[] { "Fighter::Ability Improvement::Con+Con" } },
        new object[] { "Fighter 9", "Ref Fighter 8 - After", "Ref Fighter 9 - After", "Tav", new[] { "Fighter" } },
        new object[] { "Fighter 10", "Ref Fighter 9 - After", "Ref Fighter 10 - After", "Tav", new[] { "Fighter:::FightingStyle_GreatWeaponFighting" } },
        new object[] { "Fighter 11", "Ref Fighter 10 - After", "Ref Fighter 11 - After", "Tav", new[] { "Fighter" } },
        new object[] { "Fighter 12", "Ref Fighter 11 - After", "Ref Fighter 12 - After", "Tav", new[] { "Fighter::Ability Improvement::Con+Con" } },
        // 2027-01-01 Part B: kinds unlocked in the unlock-refused revision (each against the game's own before/after saves).
        new object[] { "Ranger Hunter 3 (Hunter's Prey)", "Ref Ranger 3 - Before", "Ref Ranger Hunter 3 - After", "Tav", new[] { "Ranger:Hunter::Projectile_EnsnaringStrike_Container+ColossusSlayer" } },
        new object[] { "Ranger Hunter 7 (Defensive Tactics)", "Ref Ranger Hunter 7 - Before", "Ref Ranger Hunter 7 - After", "Tav", new[] { "Ranger:::Target_Darkvision+SteelWill" } },
        new object[] { "Ranger Swarmkeeper 3 (swarm)", "Ref Ranger 3 - Before", "Ref Ranger Swarmkeeper 3 - After", "Tav", new[] { "Ranger:Swarmkeeper::Projectile_EnsnaringStrike_Container+Swarmkeeper_Jellyfish" } },
        new object[] { "Swarmkeeper 4 (swarm swap)", "Ref Ranger Swarmkeeper 4 Change Swarm", "Ref Swarm 4 Bees - After", "Tav", new[] { "Ranger::Alert:Swarmkeeper_Jellyfish>Swarmkeeper_Bee" } },
        new object[] { "Ranger 6 (Favoured Enemy, Natural Explorer, no swap)", "Ref Ranger 6 - Before/Ref Ranger 6 - Before", "Ref Ranger 6 - After/Ref Ranger 6 - After", "Tav", new[] { "Ranger:::FavoredEnemy_KeeperOfTheVeil+NaturalExplorer_BeastTamer" } },
        new object[] { "Wildheart 3 (Animal Heart)", "Ref Wildheart 3 - Before", "Ref Wildheart 3 - After", "Tav", new[] { "Barbarian:Wildheart::TotemSpirit_Bear" } },
        new object[] { "Wildheart 4 (heart swap, Charger)", "Ref Wildheart 3 - After", "Ref Wildheart 4 - After", "Tav", new[] { "Barbarian::Charger:TotemSpirit_Bear>TotemSpirit_Eagle" } },
        new object[] { "Wildheart 6 (Aspect, no swap)", "Ref Wildheart 6 - Before/Ref Wildheart 6 - Before", "Ref Wildheart 6 - After/Ref Wildheart 6 - After", "Tav", new[] { "Barbarian:::AspectOfTheBeast_Bear" } },
        new object[] { "Land Druid 2", "Ref Land Druid 2 - Before", "Ref Land Druid 2 - After", "Tav", new[] { "Druid:CircleOfTheLand::Target_Guidance" } },
        new object[] { "Land Druid 3 (Circle of the Land)", "Ref Land Druid 2 - After", "Ref Land Druid 3 - After", "Tav", new[] { "Druid:::Land_Forest" } },
        new object[] { "Bard Lore 3 (skills)", "Ref Bard Lore 3 - Before", "Ref Bard Lore 3 - After", "Tav", new[] { "Bard:Lore::Target_Blindness+Performance+Deception+Athletics+Acrobatics+Sleight of Hand" } },
        new object[] { "Warlock 10 (Archfey: cantrip and spell)", "Ref Warlock 10 - Before", "Ref Warlock 10 - After", "Tav", new[] { "Warlock:::Target_ChillTouch+Target_HoldMonster" } },
        new object[] { "Warlock 11 (Archfey: Mystic Arcanum 6th level and spell)", "Ref Warlock 11 - Before", "Ref Warlock 11 - After", "Tav", new[] { "Warlock:::Target_CircleOfDeath+Target_Seeming" } },
        new object[] { "Wizard Bladesinging 2 (weapon)", "Ref Wizard Blade 2 - Before", "Ref Wizard Blade 2 - After", "Tav", new[] { "Wizard:Bladesinging::WPN_Dagger+Zone_BurningHands+Target_CharmPerson" } },
        new object[] { "Multiclass Cleric 1 (Death Domain)", "Ref Wizard Blade 2 - After", "Ref Multi Cleric 1 - After", "Tav", new[] { "Cleric:Death Domain::Medicine+History+Target_Resistance+Target_Guidance+Target_SacredFlame+Target_TollTheDead" } },
        new object[] { "Monk Four Elements 3", "Ref Monk 4E 3 - Before", "Ref Monk 4E 3 - After", "Tav", new[] { "Monk:Four Elements::Projectile_BladeOfTheRime+Projectile_RayOfFrost_Monk+Projectile_FangsOfTheFireSnake" } },
        // 2027-01-01 afternoon: the blocked picks, each against the game's own before/after saves.
        new object[] { "Multiclass Cleric 1 (Knowledge Domain, Expertise from its list)", "Ref Wizard Blade 2 - After", "Ref Multi Cleric Knowledge 1 - After", "Tav", new[] { "Cleric:Knowledge Domain::Medicine+History+Target_Resistance+Target_Guidance+Target_SacredFlame+Arcana+History" } },
        new object[] { "Multiclass Sorcerer 1 (Draconic Bloodline, Red)", "Ref Multi Cleric Knowledge 1 - After", "Ref Multi Sorcerer Draconic 1 - After", "Tav", new[] { "Sorcerer:Draconic Bloodline::Target_ChillTouch+Projectile_AcidSplash+Target_TrueStrike+Target_Light+Projectile_ChromaticOrb+Projectile_MagicMissile+DraconicAncestry_Red" } },
        new object[] { "Feat Magic Initiate: Wizard", "Ref Multi Cleric Knowledge 1 - After", "Ref Feat Magic Initiate Wizard - Afte", "Tav", new[] { "Bard::Magic Initiate Wizard:Target_MageHand+Target_CalmEmotions+Projectile_AcidSplash+Target_BoomingBlade_ClassSpell+Zone_BurningHands" } },
        new object[] { "Feat Athlete (Strength)", "Ref Multi Cleric Knowledge 1 - After", "Ref Feat Athlete - After", "Tav", new[] { "Bard::Athlete:Target_MageHand+Target_CalmEmotions:Str" } },
        new object[] { "Feat Resilient (Constitution)", "Ref Multi Cleric Knowledge 1 - After", "Ref Feat Resilient - After", "Tav", new[] { "Bard::Resilient:Target_MageHand+Target_CalmEmotions+Resilient_Constitution" } },
        new object[] { "Feat Skilled (three skills)", "Ref Multi Cleric Knowledge 1 - After", "Ref Feat Skilled - After", "Tav", new[] { "Bard::Skilled:Target_MageHand+Target_CalmEmotions+Stealth+Intimidation+Survival" } },
        new object[] { "Feat Elemental Adept (Fire)", "Ref Multi Cleric Knowledge 1 - After", "Ref Feat Elemental Adept - After", "Tav", new[] { "Bard::Elemental Adept:Target_MageHand+Target_CalmEmotions+ElementalAdept_Fire" } },
        new object[] { "Feat Martial Adept (two manoeuvres)", "Ref Multi Cleric Knowledge 1 - After", "Tav-7112721019__Ref Feat Martial Adept - After/Ref Feat Martial Adept - After", "Tav", new[] { "Bard::Martial Adept:Target_MageHand+Target_CharmPerson+CommanderStrike_Maneuver+DisarmingAttack" } },
        new object[] { "Feat Weapon Master (Strength, four weapons)", "Ref Multi Cleric Knowledge 1 - After", "Tav-14112721053__Ref Feat Weapon Master - After/Ref Feat Weapon Master - After", "Tav", new[] { "Bard::Weapon Master:Target_MageHand+Target_CharmPerson+Proficiency_Glaives+Proficiency_Greataxe+Proficiency_Halberds+Proficiency_HeavyCrossbows:Str" } },
        new object[] { "Feat Ritual Caster (two rituals)", "Ref Multi Cleric Knowledge 1 - After", "Ref Feat Ritual Caster - After", "Tav", new[] { "Bard::Ritual Caster:Target_MageHand+Target_CharmPerson+Target_SpeakWithDead+Target_FindFamiliar" } },
        new object[] { "Feat Spell Sniper (cantrip)", "Ref Multi Cleric Knowledge 1 - After", "Ref Feat Spell Sniper - After", "Tav", new[] { "Bard::Spell Sniper:Target_MageHand+Target_CharmPerson+Projectile_FireBolt" } },
        new object[] { "Feat Lightly Armoured (Strength)", "Ref Multi Cleric Knowledge 1 - After", "Ref Feat Lightly Armoured - After", "Tav", new[] { "Bard::Lightly Armoured:Target_MageHand+Target_CharmPerson:Str" } },
        new object[] { "Feat Moderately Armoured (Strength)", "Ref Multi Cleric Knowledge 1 - After", "Ref Feat Moderately Armoured - After", "Tav", new[] { "Bard::Moderately Armoured:Target_MageHand+Target_CharmPerson:Str" } },
        new object[] { "Feat Heavily Armoured (no pick)", "Ref Multi Cleric Knowledge 1 - After", "Ref Feat Heavily Armoured - After", "Tav", new[] { "Bard::Heavily Armoured:Target_MageHand+Target_CharmPerson" } },
        new object[] { "Feat Tavern Brawler (Strength)", "Ref Multi Cleric Knowledge 1 - After", "Ref Feat Tavern Brawler - After", "Tav", new[] { "Bard::Tavern Brawler:Target_MageHand+Target_CharmPerson:Str" } },
    };

    public static IEnumerable<object[]> WholeChains() => new[]
    {
        new object[] { "Wildheart 3-6", "Ref Wildheart 3 - Before", "Ref Wildheart 6 - After/Ref Wildheart 6 - After", "Tav", new[] { "Barbarian:Wildheart::TotemSpirit_Bear", "Barbarian::Charger:TotemSpirit_Bear>TotemSpirit_Eagle", "Barbarian", "Barbarian:::AspectOfTheBeast_Bear" } },
        new object[] { "Swarmkeeper 3-6", "Ref Ranger 3 - Before", "Ref Ranger 6 - After/Ref Ranger 6 - After", "Tav", new[] { "Ranger:Swarmkeeper::Projectile_EnsnaringStrike_Container+Swarmkeeper_Jellyfish", "Ranger::Alert:Swarmkeeper_Jellyfish>Swarmkeeper_Bee", "Ranger:::Target_Barkskin", "Ranger:::FavoredEnemy_KeeperOfTheVeil+NaturalExplorer_BeastTamer" } },
        new object[] { "Hunter 3-7", "Ref Ranger 3 - Before", "Ref Ranger Hunter 7 - After", "Tav", new[] { "Ranger:Hunter::Projectile_EnsnaringStrike_Container+ColossusSlayer", "Ranger::Ability Improvement::Dex+Dex", "Ranger:::Target_Barkskin", "Ranger:::FavoredEnemy_KeeperOfTheVeil+NaturalExplorer_BeastTamer", "Ranger:::Target_Darkvision+SteelWill" } },
        new object[] { "Land Druid 2-3", "Ref Land Druid 2 - Before", "Ref Land Druid 3 - After", "Tav", new[] { "Druid:CircleOfTheLand::Target_Guidance", "Druid:::Land_Forest" } },
        new object[] { "Bard Lore 3 to Monk Four Elements 3 (four classes)", "Ref Bard Lore 3 - Before", "Ref Monk 4E 3 - After", "Tav", new[] { "Bard:Lore::Target_Blindness+Performance+Deception+Athletics+Acrobatics+Sleight of Hand", "Wizard:::Target_MageHand+Projectile_RayOfFrost+Projectile_PoisonSpray+Target_MageArmor+Target_FogCloud+Target_Grease+Zone_Thunderwave+Target_Sleep+Projectile_MagicMissile", "Wizard:Bladesinging::WPN_Dagger+Zone_BurningHands+Target_CharmPerson", "Cleric:Death Domain::Medicine+History+Target_Resistance+Target_Guidance+Target_SacredFlame+Target_TollTheDead", "Monk", "Monk", "Monk:Four Elements::Projectile_BladeOfTheRime+Projectile_RayOfFrost_Monk+Projectile_FangsOfTheFireSnake" } },
        new object[] { "Paladin all", "Ref Base L1", "Ref Paladin 12 - After", "throwaway campaign", new[] { "Paladin:::FightingStyle_Defense", "Paladin", "Paladin::Alert", "Paladin", "Paladin", "Paladin", "Paladin::Ability Improvement::Str+Str", "Paladin", "Paladin", "Paladin", "Paladin::Great Weapon Master" } },
        new object[] { "Cleric all", "Ref Paladin 12 - After", "Ref Cleric 12 - After", "Shadowheart", new[] { "Cleric", "Cleric", "Cleric::Ability Improvement:Shout_BladeWard:Wis+Wis", "Cleric", "Cleric", "Cleric", "Cleric::Ability Improvement::Wis+Con", "Cleric", "Cleric:::Target_BurstingSinew", "Cleric", "Cleric::Lucky" } },
        new object[] { "Wizard all", "Ref Cleric 12 - After", "Ref Wizard 12 - After", "Gale", new[] { "Wizard:Evocation::Zone_BurningHands+Projectile_ChromaticOrb", "Wizard:::Target_FlamingSphere+Target_HoldPerson", "Wizard::Ability Improvement:Projectile_AcidSplash+Target_ArcaneLock+Target_Blindness:Int+Int", "Wizard:::Target_AnimateDead+Target_Counterspell", "Wizard:::Target_BestowCurse+Shout_Blink", "Wizard:::Target_Banishment+Target_Blight", "Wizard::Ability Improvement:Target_Confusion+Target_ConjureElementals_Minor_Container:Int+Con", "Wizard:::Target_Cloudkill+Zone_ConeOfCold", "Wizard:::Target_BoomingBlade_ClassSpell+Target_ConjureElemental_Container+Target_DominatePerson", "Wizard:::Teleportation_ArcaneGate+Projectile_ChainLightning", "Wizard::Lucky:Target_CircleOfDeath+Target_CreateUndead" } },
        new object[] { "Rogue all", "Ref Wizard 12 - After", "Ref Rogue 12 - After", "Astarion", new[] { "Rogue", "Rogue:Arcane Trickster::Projectile_AcidSplash+Target_BoomingBlade_ClassSpell+Target_CharmPerson+Target_Sleep+Zone_BurningHands", "Rogue::Ability Improvement:Shout_DisguiseSelf:Dex+Dex", "Rogue", "Rogue:::Deception+Persuasion", "Rogue:::Target_Invisibility", "Rogue::Ability Improvement:Target_ArcaneLock:Dex+Con", "Rogue", "Rogue::Lucky:Shout_Blur+Target_ChillTouch", "Rogue:::Target_CrownOfMadness", "Rogue::Ability Improvement::Con+Con" } },
        new object[] { "WizFighter all", "Ref Wizard 3 - After", "Ref Wiz Fighter 12 - After", "Gale", new[] { "Fighter:::FightingStyle_Defense", "Fighter", "Fighter:Arcane Archer::Target_Guidance+Projectile_ArcaneShot_BanishingArrow+Projectile_ArcaneShot_BurstingArrow+Projectile_ArcaneShot_SeekingArrow", "Fighter::Ability Improvement::Int+Int", "Fighter", "Fighter::Ability Improvement::Int+Con", "Fighter:::Projectile_ArcaneShot_BeguilingArrow", "Fighter::Lucky", "Fighter" } },
        new object[] { "Barbarian all", "Ref Barbarian 1 - Before", "Ref Barbarian 12 - After", "Tav", new[] { "Barbarian", "Barbarian:Berserker", "Barbarian::Ability Improvement::Str+Str", "Barbarian", "Barbarian", "Barbarian", "Barbarian::Ability Improvement::Str+Con", "Barbarian", "Barbarian", "Barbarian", "Barbarian::Ability Improvement::Con+Con" } },
        new object[] { "Fighter all", "Ref Fighter 1 - Before", "Ref Fighter 12 - After", "Tav", new[] { "Fighter", "Fighter:Champion", "Fighter::Ability Improvement::Str+Str", "Fighter", "Fighter::Ability Improvement::Str+Con", "Fighter", "Fighter::Ability Improvement::Con+Con", "Fighter", "Fighter:::FightingStyle_GreatWeaponFighting", "Fighter", "Fighter::Ability Improvement::Con+Con" } },
    };

    internal static string? Dir()
    {
        foreach (var d in new[] { Environment.GetEnvironmentVariable("BG3_LEVELREFS"), TestData.P("research/levelrefs/saves") })
            if (!string.IsNullOrWhiteSpace(d) && Directory.Exists(d)) return d;
        return null;
    }

    private static readonly Regex Tail = new("tail=list[0-9A-F]+", RegexOptions.Compiled);
    private static List<string> Normal(IEnumerable<string> lines) => lines.Select(l => Tail.Replace(l, "tail=FF")).ToList();

    internal static (List<string> Mine, List<string> Theirs, List<string> OthersMine, List<string> OthersTheirs) Rebuild(string beforeName, string afterName, string who, string[] picks)
    {
        var dir = Dir()!;
        string src = Path.Combine(dir, beforeName + ".lsv"), game = Path.Combine(dir, afterName + ".lsv");
        var tmp = Path.Combine(Path.GetTempPath(), "bg3-levelref-" + Guid.NewGuid().ToString("N"));
        try
        {
            var folder = Path.Combine(tmp, "story", "Tav__" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(folder);
            var copy = Path.Combine(folder, "save.lsv");
            File.Copy(src, copy);
            var hash = SHA256.HashData(File.ReadAllBytes(copy));
            var loaded = new SaveService().Load(copy);
            var member = loaded.Characters.Single(c => c.DisplayName == who);
            var reference = new SaveService().Load(game);
            var real = reference.Characters.Single(c => c.DisplayName == who);
            var edit = new CharacterEdit { EntityId = member.EntityId, Level = member.EntitledLevel < real.Level ? real.Level : null };
            foreach (var p in picks) edit.LevelUps.Add(LevelUpRules.ParsePick(p, null));
            var result = new SaveService().Export(copy, new SaveEditRequest { Characters = { edit } }, Path.Combine(tmp, "backups"), Path.Combine(tmp, "story"));
            Assert.Equal(hash, SHA256.HashData(File.ReadAllBytes(copy)));
            var written = Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv");
            var edited = new SaveService().Load(written);
            var again = edited.Characters.Single(c => c.DisplayName == who);
            Assert.Equal(real.Level, again.Level);
            Assert.Equal("", LevelUpWriter.ReadState(edited.CharacterData!, again.EntityIndex).Problem);
            var package = LspkPackage.Read(written);
            var blob = NewAgeBlob.FromGlobals(LsfDocument.Read(package.Require("Globals.lsf").Uncompressed));
            blob.VerifyChecksum();
            blob.VerifyGameLayout();
            var othersMine = new List<string>();
            var othersBefore = new List<string>();
            foreach (var c in edited.Characters.Where(c => c.DisplayName != who))
            {
                var o = loaded.Characters.FirstOrDefault(x => x.EntityId == c.EntityId);
                if (o == null) continue;
                othersMine.AddRange(Normal(LevelUpCanonical.Lines(edited.CharacterData!, c.EntityIndex)).Select(l => c.DisplayName + " " + l));
                othersBefore.AddRange(Normal(LevelUpCanonical.Lines(loaded.CharacterData!, o.EntityIndex)).Select(l => c.DisplayName + " " + l));
            }
            return (Normal(LevelUpCanonical.Lines(edited.CharacterData!, again.EntityIndex)),
                    Normal(LevelUpCanonical.Lines(reference.CharacterData!, real.EntityIndex)), othersMine, othersBefore);
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }
    }

    [Theory, Trait("Category", "Core")]
    [MemberData(nameof(Levels))]
    public void Editor_level_matches_the_games_level(string label, string before, string after, string who, string[] picks)
    {
        if (Dir() == null) return;
        var (mine, theirs, othersMine, othersBefore) = Rebuild(before, after, who, picks);
        Assert.True(theirs.SequenceEqual(mine), label + " differs:\n" + string.Join("\n", Diff(theirs, mine)));
        Assert.Equal(othersBefore, othersMine);
    }

    [Theory, Trait("Category", "Release")] // every level 1-12 in one edit: heavy combination run
    [MemberData(nameof(WholeChains))]
    public void Every_level_in_one_edit_matches_the_games_last_save(string label, string before, string after, string who, string[] picks)
    {
        if (Dir() == null) return;
        var (mine, theirs, _, _) = Rebuild(before, after, who, picks);
        Assert.True(theirs.SequenceEqual(mine), label + " differs:\n" + string.Join("\n", Diff(theirs, mine)));
    }

    internal static IEnumerable<string> Diff(List<string> theirs, List<string> mine) =>
        theirs.Except(mine).Select(l => "game:   " + l).Concat(mine.Except(theirs).Select(l => "editor: " + l)).Take(12);
}
