using Bg3Editor.Core;

namespace Bg3Editor.App;

internal static class CommandLine
{
    public static int Run(string[] args)
    {
        try
        {
            if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
            {
                PrintHelp();
                return args.Length == 0 ? 1 : 0;
            }

            string command = args[0].ToLowerInvariant();
            var options = Parse(args.Skip(1).ToArray());
            return command switch
            {
                "list" => List(options),
                "tags" => Tags(options),
                "skills" => Skills(options),
                "racial-traits" => RacialTraits(options),
                "gear-builds" => GearSetsCommandLine.ListBuilds(options),
                "gear-set" => GearSetsCommandLine.ShowSet(options),
                "gear-apply" => GearSetsCommandLine.ApplySet(options),
                "search" => Search(options),
                "edit" => Edit(options),
                "restore-honour" => RestoreHonour(options),
                "library-capture" => LibraryCapture(options),
                "stats-dump" => StatsDump(options),
                "repair-check" => RepairCheck(options),
                "repair" => Repair(options),
                _ => Fail("Unknown command. Use list, skills, tags, racial-traits, search, edit, restore-honour, library-capture, stats-dump, repair-check, or repair.")
            };
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    private static int List(Dictionary<string, List<string>> options)
    {
        var loaded = new SaveService().Load(Required(options, "save"));
        var catalog = TryCatalog(options);
        Console.WriteLine(loaded.SaveName + "  ·  " + loaded.GameVersion);
        Console.WriteLine("Party gold: " + loaded.PartyGold);
        Console.WriteLine("Inspiration: " + loaded.Inspiration);
        Console.WriteLine("Unspent Illithid Tadpoles: " + loaded.Tadpoles);
        Console.WriteLine("Difficulty: " + CampaignRules.FriendlyDifficulty(loaded.Campaign));
        Console.WriteLine("Playtime: " + SaveHeader.FormatPlaytime(loaded.Header.PlaySeconds));
        if (loaded.Header.Issues.Count == 0)
            Console.WriteLine("Save header: matches");
        else
        {
            foreach (var issue in loaded.Header.Issues)
                Console.WriteLine("Save header: " + issue.Message);
        }
        Console.WriteLine("Game session: " + (string.IsNullOrWhiteSpace(loaded.Campaign.GameSessionId) ? "(not recorded)" : loaded.Campaign.GameSessionId));
        foreach (var character in loaded.Characters)
        {
            Console.WriteLine(character.DisplayName);
            Console.WriteLine("  Gold: " + character.Gold);
            Console.WriteLine("  Approval: " + (character.Approval?.ToString() ?? "(none)"));
            Console.WriteLine("  Where: " + character.Role);
            Console.WriteLine("  Race: " + Blank(character.Race));
            Console.WriteLine("  Class: " + Blank(character.ClassName));
            Console.WriteLine("  Subclass: " + Blank(character.Subclass));
            Console.WriteLine("  Background: " + FormatBackground(character, Optional(options, "game") ?? GameInstall.Find()));
            Console.WriteLine("  Level: " + character.Level);
            Console.WriteLine("  Level the game should offer: " + character.EntitledLevel);
            Console.WriteLine("  Experience: " + character.Experience);
            var scores = character.Abilities;
            var bases = character.BaseAbilities;
            Console.WriteLine($"  Final: Strength {scores.Strength}, Dexterity {scores.Dexterity}, Constitution {scores.Constitution}, Intelligence {scores.Intelligence}, Wisdom {scores.Wisdom}, Charisma {scores.Charisma}");
            Console.WriteLine($"  Base: Strength {bases.Strength}, Dexterity {bases.Dexterity}, Constitution {bases.Constitution}, Intelligence {bases.Intelligence}, Wisdom {bases.Wisdom}, Charisma {bases.Charisma}");
            Console.WriteLine($"  Bonuses: Strength {character.AbilityBonuses[0]}, Dexterity {character.AbilityBonuses[1]}, Constitution {character.AbilityBonuses[2]}, Intelligence {character.AbilityBonuses[3]}, Wisdom {character.AbilityBonuses[4]}, Charisma {character.AbilityBonuses[5]}");
            Console.WriteLine("  Level history: " + FormatLevelHistory(loaded, character, catalog));
            Console.WriteLine("  Feats: " + FormatFeats(character, catalog));
            Console.WriteLine("  Bonus feats: " + FormatBonusFeats(character, catalog));
            Console.WriteLine("  Known spells: " + FormatSpells(character));
            Console.WriteLine("  Script passives: " + FormatPassives(character));
            Console.WriteLine("  Story tags: " + FormatTags(character, TagNames(options)));
            Console.WriteLine("  Resources: " + FormatResources(character, catalog));
        }
        return 0;
    }

    private static string FormatBackground(PartyMember character, string? game)
    {
        var list = BackgroundCatalog.Load(game);
        var info = BackgroundCatalog.Find(character.BackgroundId, list);
        string text = info == null ? (character.BackgroundId.Length == 0 ? "(none)" : character.BackgroundId) : $"{info.DisplayName} ({info.SkillText})";
        string? blocked = BackgroundCatalog.BlockReason(character.BackgroundRole, character.DisplayName);
        return blocked == null ? text : text + " - cannot be changed";
    }

    private static GameFeatCatalog? TryCatalog(Dictionary<string, List<string>> options)
    {
        string? game = Optional(options, "game") ?? GameInstall.Find();
        if (string.IsNullOrWhiteSpace(game)) return null;
        try { return GameFeatCatalog.Read(game); }
        catch
        {
            try { return GameFeatCatalog.ReadActionResources(game); }
            catch { return null; }
        }
    }

    private static string FormatLevelHistory(LoadedSave loaded, PartyMember character, GameFeatCatalog? catalog)
    {
        if (loaded.CharacterData == null) return "(not read)";
        try
        {
            var entries = LevelUpRecords.Read(loaded.CharacterData, character.EntityIndex);
            if (entries.Count == 0) return "(none)";
            return string.Join(Environment.NewLine + "    ", new[] { "" }.Concat(entries.Select(e => LevelUpRecords.Describe(e, catalog))));
        }
        catch (SaveFormatException ex) { return "(" + ex.Message + ")"; }
    }

    private static string FormatFeats(PartyMember character, GameFeatCatalog? catalog)
    {
        if (character.Feats.Count == 0) return "(none)";
        return string.Join(", ", character.Feats.Select(feat =>
            FeatNames.Display(feat, catalog) + " (level " + feat.CharacterLevel + ")"));
    }

    private static string FormatBonusFeats(PartyMember character, GameFeatCatalog? catalog)
    {
        var bonus = FeatNames.MatchBonusFeats(character.ScriptPassives, character.Feats, catalog);
        if (bonus.Count == 0) return "(none)";
        return string.Join(", ", bonus.Select(feat => FeatNames.Display(feat, catalog)));
    }

    private static string FormatSpells(PartyMember character)
    {
        if (!string.IsNullOrWhiteSpace(character.SpellNote)) return character.SpellNote;
        if (character.KnownSpells.Count == 0) return "(none)";
        return string.Join(", ", character.KnownSpells.Select(spell => spell.Name + (spell.Prepared ? " (prepared)" : "")));
    }

    private static int Skills(Dictionary<string, List<string>> options)
    {
        var loaded = new SaveService().Load(Required(options, "save"));
        string? name = Optional(options, "character");
        var characters = loaded.Characters.Where(c => name == null
            || c.DisplayName.Equals(name, StringComparison.OrdinalIgnoreCase)
            || c.EntityId.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        if (characters.Count == 0) return Fail("No character with that name is in this save.");
        foreach (var character in characters)
        {
            var sheet = character.Skills;
            Console.WriteLine($"{character.DisplayName} ({character.EntityId})");
            if (sheet == null) { Console.WriteLine("  Skills could not be read."); continue; }
            if (sheet.BackgroundName.Length > 0) Console.WriteLine($"  Background: {sheet.BackgroundName}");
            if (sheet.RaceName.Length > 0) Console.WriteLine($"  Race skills from: {sheet.RaceName}");
            foreach (var row in sheet.Rows)
            {
                string status = row.Status.Length == 0 ? "-" : row.Status;
                Console.WriteLine($"  {row.Name,-16} {row.Ability,-12} {status,-10} {string.Join("; ", row.Sources)}");
            }
            if (sheet.Choices.Count > 0)
            {
                Console.WriteLine("  Picks that can be changed (--set-skill <pick>=<skill>):");
                foreach (var choice in sheet.Choices)
                {
                    var options2 = SkillProficiencyService.Options(sheet, choice.Key).Where(s => s != choice.Skill).Select(SkillNames.Name);
                    Console.WriteLine($"    {choice.Key,-10} {SkillProficiencyService.ChoiceLabel(choice)}: {SkillNames.Name(choice.Skill)}  (could be: {string.Join(", ", options2)})");
                }
            }
            if (sheet.Note.Length > 0) Console.WriteLine("  " + sheet.Note);
        }
        return 0;
    }

    private static int RacialTraits(Dictionary<string, List<string>> options)
    {
        var catalog = TryCatalog(options);
        PartyMember? member = null;
        if (Optional(options, "save") is string save)
        {
            var loaded = new SaveService().Load(save);
            string name = Required(options, "character");
            member = loaded.Characters.FirstOrDefault(c => c.DisplayName.Equals(name, StringComparison.OrdinalIgnoreCase))
                ?? throw new SaveFormatException("No character named " + name + " in that save.");
            Console.WriteLine(member.DisplayName + ": " + SaveService.RaceOf(member).Display);
        }
        foreach (var group in RacialTraitCatalog.GroupOrder)
        {
            var traits = RacialTraitCatalog.All.Where(t => t.Group == group).ToList();
            if (traits.Count == 0) continue;
            Console.WriteLine(group + ":");
            foreach (var trait in traits)
            {
                string name = RacialTraitCatalog.DisplayName(trait, catalog);
                string status;
                if (!trait.CanAdd) status = "cannot be added (" + (trait.Kind == RacialTraitKind.Spell ? "racial spell" : "not a passive") + ")";
                else if (member == null) status = "can be added";
                else
                {
                    var (refuse, _) = RacialTraitCatalog.Check(trait, member.DisplayName, SaveService.RaceOf(member), member.ScriptPassives, Array.Empty<string>(), catalog);
                    status = refuse.Length == 0 ? "can be added" : "not available: " + refuse;
                }
                Console.WriteLine($"  {name}{(trait.Id.Length > 0 && trait.Kind == RacialTraitKind.Passive ? " (" + trait.Id + ")" : "")} - {trait.GivenTo}. {trait.Description} [{status}]");
            }
        }
        Console.WriteLine("Racial spells and features that are not passives are listed for reference; the editor does not write them.");
        return 0;
    }

    private static int Tags(Dictionary<string, List<string>> options)
    {
        string filter = Optional(options, "search") ?? "";
        bool Match(CharacterTag tag) => filter.Length == 0
            || tag.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
            || tag.DisplayName.Contains(filter, StringComparison.OrdinalIgnoreCase);
        Console.WriteLine("Safe tags:");
        foreach (var tag in TagCatalog.Addable.Where(Match))
            Console.WriteLine($"  {tag.DisplayName} ({tag.Name}): {tag.Description}" + (tag.WikiLink.Length > 0 ? " " + tag.WikiLink : ""));
        Console.WriteLine("Story tags (can affect quests) - saving needs --confirm-story-tags:");
        foreach (var tag in TagCatalog.Story.Where(Match))
            Console.WriteLine($"  {tag.DisplayName} ({tag.Name}): {tag.Description}" + (tag.WikiLink.Length > 0 ? " " + tag.WikiLink : ""));
        return 0;
    }

    private static IReadOnlyDictionary<string, string>? _tagNames;
    private static IReadOnlyDictionary<string, string> TagNames(Dictionary<string, List<string>> options) =>
        _tagNames ??= TagCatalog.ReadGameNames(Optional(options, "game") ?? GameInstall.Find());

    private static string FormatTags(PartyMember character, IReadOnlyDictionary<string, string> names)
    {
        if (!character.CanEditTags) return "(not readable)";
        if (character.StoryTags.Count == 0) return "(none)";
        return string.Join(", ", character.StoryTags.Select(id => TagCatalog.Display(id, names)));
    }

    private static string FormatPassives(PartyMember character)
    {
        if (character.ScriptPassives.Count == 0) return "(none)";
        return string.Join(", ", character.ScriptPassives.Select(PassiveNames.Display));
    }

    private static string FormatResources(PartyMember character, GameFeatCatalog? catalog)
    {
        if (character.Resources.Count == 0) return "(none)";
        return string.Join(", ", ActionResourceNames.Sort(character.Resources, catalog).Select(resource =>
            ActionResourceNames.Label(resource, catalog) + " " + FormatCount(resource.Current) + "/" + FormatCount(resource.Max)));
    }

    private static string FormatCount(double value) =>
        Math.Abs(value - Math.Round(value)) < 0.001 ? ((int)Math.Round(value)).ToString() : value.ToString("0.##");

    private static int Search(Dictionary<string, List<string>> options)
    {
        string save = Required(options, "save");
        string query = Required(options, "query");
        string? game = Optional(options, "game") ?? GameInstall.Find();
        var package = LspkPackage.Read(SavePaths.ResolveLsv(save));
        var globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
        var blob = NewAgeBlob.FromGlobals(globals);
        var catalog = ItemCatalog.FromSave(globals, blob, game);
        Console.WriteLine(catalog.SourceNote);
        var hits = catalog.Search(query, 40).ToList();
        if (hits.Count == 0)
        {
            Console.WriteLine("No items matched.");
            return 1;
        }
        foreach (var item in hits)
        {
            Console.WriteLine($"{item.DisplayName} | {item.Stats} | {item.Template} | {Blank(item.Rarity)} | {(item.Stackable ? "stack" : "one item")}");
        }
        return 0;
    }

    private static int Edit(Dictionary<string, List<string>> options)
    {
        string save = Required(options, "save");
        var service = new SaveService();
        var loaded = service.Load(save);
        ItemLibrary.ForceLibrary = options.ContainsKey("force-library");
        var request = new SaveEditRequest { GameFolder = Optional(options, "game") ?? GameInstall.Find() };
        string? characterName = Optional(options, "character");
        bool partyOnly = string.IsNullOrWhiteSpace(characterName)
            && !options.ContainsKey("experience") && !options.ContainsKey("level")
            && !options.ContainsKey("abilities") && !options.ContainsKey("base-abilities")
            && !options.ContainsKey("add") && !options.ContainsKey("remove-starting-items")
            && !options.ContainsKey("add-feat") && !options.ContainsKey("add-bonus-feat") && !options.ContainsKey("level-up")
            && !options.ContainsKey("set-slot") && !options.ContainsKey("gold")
            && !options.ContainsKey("approval") && !options.ContainsKey("party-gold")
            && !options.ContainsKey("background")
            && !options.ContainsKey("add-passive") && !options.ContainsKey("remove-passive")
            && !options.ContainsKey("add-racial-trait") && !options.ContainsKey("remove-racial-trait")
            && !options.ContainsKey("add-tag") && !options.ContainsKey("remove-tag")
            && !options.ContainsKey("add-spell") && !options.ContainsKey("remove-spell")
            && !options.ContainsKey("set-skill");
        var targets = string.IsNullOrWhiteSpace(characterName)
            ? loaded.Characters.Where(c => c.InParty).ToList()
            : loaded.Characters.Where(c => c.DisplayName.Equals(characterName, StringComparison.OrdinalIgnoreCase) || c.EntityId.Equals(characterName, StringComparison.OrdinalIgnoreCase)).ToList();
        if (!string.IsNullOrWhiteSpace(characterName) && targets.Count == 0)
        {
            // Origin characters used to be listed as "Party member" or "Companion"; still accept that name.
            targets = loaded.Characters.Where(c => c.FallbackName.Length > 0 && c.FallbackName.Equals(characterName, StringComparison.OrdinalIgnoreCase)).ToList();
        }
        if (!partyOnly && targets.Count != 1)
            return Fail("Choose one character with --character.");

        var edit = new CharacterEdit { EntityId = partyOnly ? loaded.Characters[0].EntityId : targets[0].EntityId };
        if (options.TryGetValue("gold", out var goldValues))
        {
            if (!int.TryParse(goldValues[0], out int gold))
                return Fail("Gold must be a whole number.");
            edit.Gold = gold;
        }
        if (options.TryGetValue("party-gold", out var partyGoldValues))
        {
            if (!int.TryParse(partyGoldValues[0], out int partyGold) || partyGold < 0)
                return Fail("Party gold must be a whole number.");
            int others = loaded.Characters.Where(c => c.InParty && c.EntityId != edit.EntityId).Sum(c => c.Gold);
            if (partyGold < others)
                return Fail("Party gold cannot be lower than the gold already carried by the other party members.");
            edit.Gold = partyGold - others;
        }
        if (options.TryGetValue("approval", out var approvalValues))
        {
            if (!int.TryParse(approvalValues[0], out int approval))
                return Fail("Approval must be a whole number.");
            edit.Approval = approval;
        }
        if (options.TryGetValue("inspiration", out var inspirationValues))
        {
            if (!int.TryParse(inspirationValues[0], out int inspiration))
                return Fail("Inspiration must be a whole number from 0 to 4.");
            request.Inspiration = inspiration;
        }
        if (options.TryGetValue("tadpoles", out var tadpoleValues))
        {
            if (!int.TryParse(tadpoleValues[0], out int tadpoles))
                return Fail("Unspent Illithid Tadpoles must be a whole number.");
            request.Tadpoles = tadpoles;
        }
        if (options.TryGetValue("honour-ruleset", out var honourValues))
        {
            string honour = honourValues[0];
            if (honour is not ("on" or "off"))
                return Fail("Honour Ruleset must be on or off.");
            request.HonourRuleset = honour == "on";
        }
        if (options.TryGetValue("difficulty", out var difficultyValues))
            request.Difficulty = difficultyValues[0];
        if (options.TryGetValue("set-skill", out var skillValues))
        {
            foreach (var value in skillValues)
            {
                int eq = value.IndexOf('=');
                if (eq <= 0 || eq == value.Length - 1)
                    return Fail("Use --set-skill <pick>=<skill>, for example --set-skill L1:P0:0=History. The skills command lists each pick.");
                edit.SkillChanges.Add(new SkillChange(value[..eq].Trim(), SkillNames.Parse(value[(eq + 1)..])));
            }
        }
        if (options.TryGetValue("experience", out var experienceValues))
        {
            if (!int.TryParse(experienceValues[0], out int experience))
                return Fail("Experience must be a whole number.");
            edit.Experience = experience;
        }
        if (options.TryGetValue("level", out var levelValues))
        {
            if (!int.TryParse(levelValues[0], out int level))
                return Fail("Level must be a whole number from 1 to 12.");
            edit.Level = level;
        }

        if (options.ContainsKey("abilities") && options.ContainsKey("base-abilities"))
            return Fail("Use either --abilities or --base-abilities, not both.");
        if (options.TryGetValue("abilities", out var abilityValues))
        {
            if (!TryScores(abilityValues[0], out var finalScores, out string? error))
                return Fail(error!);
            edit.Abilities = finalScores;
        }
        if (options.TryGetValue("base-abilities", out var baseValues))
        {
            if (!TryScores(baseValues[0], out var baseScores, out _))
                return Fail("Base abilities must be six numbers: Strength,Dexterity,Constitution,Intelligence,Wisdom,Charisma.");
            edit.BaseAbilities = baseScores;
        }

        if (options.TryGetValue("add", out var adds))
        {
            var package = LspkPackage.Read(loaded.SourcePath);
            var globals = LsfDocument.Read(package.Require("Globals.lsf").Uncompressed);
            var blob = NewAgeBlob.FromGlobals(globals);
            var catalog = ItemCatalog.FromSave(globals, blob, request.GameFolder);
            edit.AddedItems = new List<ItemAddition>();
            foreach (var add in adds)
            {
                int split = add.LastIndexOf(':');
                string key = split > 0 ? add[..split] : add;
                int amount = 1;
                if (split > 0 && !int.TryParse(add[(split + 1)..], out amount))
                    return Fail("An item add must look like STATS:quantity or TEMPLATE-GUID:quantity.");
                var item = catalog.Find(key)
                    ?? throw new SaveFormatException(key + " is not an item this editor can add.");
                edit.AddedItems.Add(new ItemAddition
                {
                    Stats = item.Stats,
                    Template = item.Template,
                    DisplayName = item.DisplayName,
                    Amount = amount
                });
            }
        }

        if (options.ContainsKey("remove-starting-items"))
            edit.RemoveStartingItems = true;

        if (options.TryGetValue("add-feat", out var featAdds))
            edit.AddedFeats = featAdds.ToList();

        if (options.TryGetValue("add-bonus-feat", out var bonusAdds))
            edit.AddedBonusFeats = bonusAdds.ToList();

        if (options.TryGetValue("level-up", out var levelUps))
        {
            var levelCatalog = TryCatalog(options);
            edit.LevelUps = levelUps.Select(text => LevelUpRules.ParsePick(text, levelCatalog)).ToList();
        }

        if (options.TryGetValue("add-spell", out var spellAdds))
            edit.AddedSpells = spellAdds.ToList();
        if (options.TryGetValue("remove-spell", out var spellRemoves))
            edit.RemovedSpells = spellRemoves.ToList();
        if (options.TryGetValue("add-passive", out var passiveAdds))
            edit.AddedPassives = passiveAdds.ToList();
        if (options.TryGetValue("remove-passive", out var passiveRemoves))
            edit.RemovedPassives = passiveRemoves.ToList();
        if (options.TryGetValue("add-racial-trait", out var racialAdds))
        {
            foreach (var text in racialAdds)
            {
                var trait = RacialTraitCatalog.FindPassive(text);
                if (trait == null)
                {
                    var other = RacialTraitCatalog.FindAny(text);
                    return Fail(other != null ? other.Name + ": " + other.RefuseReason : text + " is not a racial trait the editor knows. Use racial-traits to list them.");
                }
                edit.AddedPassives.Add(trait.Id);
            }
        }
        if (options.TryGetValue("remove-racial-trait", out var racialRemoves))
            edit.RemovedPassives.AddRange(racialRemoves.Select(text => RacialTraitCatalog.FindPassive(text)?.Id ?? text));
        edit.ConfirmRacialTraits = options.ContainsKey("confirm-racial-traits");
        if (edit.AddedPassives.Any(p => RacialTraitCatalog.FindPassive(p) != null))
        {
            if (targets.Count != 1)
                return Fail("Racial traits are added to one character at a time. Use --character.");
            var racialWarnings = SaveService.CheckRacialTraits(targets[0], edit.AddedPassives, edit.RemovedPassives, TryCatalog(options));
            Console.WriteLine("Racial traits for " + targets[0].DisplayName + " (" + SaveService.RaceOf(targets[0]).Display + "):");
            foreach (var warning in racialWarnings)
                Console.WriteLine("  " + warning);
            if (!edit.ConfirmRacialTraits)
                return Fail("Nothing was saved. Add --confirm-racial-traits to save these racial traits.");
        }
        if (options.TryGetValue("add-tag", out var tagAdds))
            edit.AddedTags = tagAdds.ToList();
        if (options.TryGetValue("remove-tag", out var tagRemoves))
            edit.RemovedTags = tagRemoves.ToList();
        edit.ConfirmStoryTags = options.ContainsKey("confirm-story-tags");
        var storyWarnings = TagCatalog.StoryWarnings(edit.AddedTags, edit.RemovedTags, (targets.Count == 1 ? targets[0].StoryTags : new List<string>()));
        if (storyWarnings.Count > 0)
        {
            Console.WriteLine("Story tags (can affect quests):");
            foreach (var warning in storyWarnings)
                Console.WriteLine("  Warning: " + warning);
            if (!edit.ConfirmStoryTags)
                return Fail("Nothing was saved. Add --confirm-story-tags to save these story tag changes anyway.");
        }
        if (options.TryGetValue("background", out var backgroundValues))
        {
            edit.NewBackground = backgroundValues[0];
            edit.ConfirmBackgroundChange = options.ContainsKey("confirm-background");
            if (string.IsNullOrWhiteSpace(characterName) || targets.Count != 1)
                return Fail("--background needs --character <name> for one character.");
            var member = targets[0];
            if (!edit.ConfirmBackgroundChange)
            {
                try
                {
                    var (from, to) = BackgroundChanger.Resolve(member, edit, request.GameFolder);
                    Console.WriteLine($"Background change for {member.DisplayName}: {from.DisplayName} to {to.DisplayName}");
                    foreach (var warning in BackgroundCatalog.Warnings(member.DisplayName, member.BackgroundRole, from, to).Concat(SaveService.BackgroundSkillNotes(member, edit)))
                        Console.WriteLine("  Warning: " + warning);
                }
                catch (SaveFormatException ex) { return Fail(ex.Message); }
                return Fail("Nothing was saved. Add --confirm-background to save this background change anyway.");
            }
        }
        if (options.TryGetValue("playtime", out var playtimeValues))
        {
            if (!TryPlaytime(playtimeValues[0], out int hours, out int minutes))
                return Fail("Playtime must look like 4:52, with hours and minutes.");
            request.PlayHours = hours;
            request.PlayMinutes = minutes;
        }
        if (options.ContainsKey("repair-header"))
            request.SyncHeader = true;

        if (options.TryGetValue("set-slot", out var slotEdits))
        {
            foreach (var slot in slotEdits)
                edit.ResourceEdits.Add(ParseSlot(slot));
        }

        if (edit.Abilities == null && edit.BaseAbilities == null && edit.Experience == null && edit.Level == null && edit.Gold == null && edit.Approval == null && (edit.AddedItems == null || edit.AddedItems.Count == 0) && !edit.RemoveStartingItems && edit.AddedFeats.Count == 0 && edit.AddedBonusFeats.Count == 0 && edit.AddedPassives.Count == 0 && edit.RemovedPassives.Count == 0 && edit.AddedTags.Count == 0 && edit.RemovedTags.Count == 0 && edit.AddedSpells.Count == 0 && edit.RemovedSpells.Count == 0 && edit.ResourceEdits.Count == 0 && edit.LevelUps.Count == 0 && edit.NewBackground == null && edit.SkillChanges.Count == 0 && request.Inspiration == null && request.Tadpoles == null && request.HonourRuleset == null && string.IsNullOrWhiteSpace(request.Difficulty) && request.PlayHours == null && !request.SyncHeader)
            return Fail("Nothing to change. Use --level, --experience, --abilities, --base-abilities, --gold, --party-gold, --approval, --inspiration, --tadpoles, --honour-ruleset, --difficulty, --playtime, --repair-header, --add, --add-feat, --add-bonus-feat, --add-passive, --remove-passive, --add-tag, --remove-tag, --add-spell, --remove-spell, --set-slot, --set-skill, --background, --level-up, or --remove-starting-items.");

        if (!partyOnly || edit.NewBackground != null || edit.Gold != null || edit.Approval != null || edit.Experience != null || edit.AddedPassives.Count > 0 || edit.RemovedPassives.Count > 0 || edit.AddedTags.Count > 0 || edit.RemovedTags.Count > 0 || edit.AddedSpells.Count > 0 || edit.RemovedSpells.Count > 0)
            request.Characters.Add(edit);
        request.NewSaveName = Optional(options, "name");
        var result = service.Export(loaded.SourcePath, request, Optional(options, "backup-folder"), Optional(options, "story-folder"));
        var written = Path.Combine(result.NewSaveFolder, result.NewSaveName + ".lsv");
        var editedSave = service.Load(written);
        Console.WriteLine("Wrote a new save. The original was not changed.");
        Console.WriteLine("Backup: " + result.BackupFolder);
        Console.WriteLine("New save: " + written);
        if (result.ItemsRequested > 0)
            Console.WriteLine($"Items added: {result.ItemsAdded} of {result.ItemsRequested}.");
        foreach (var line in result.BackgroundReport)
            Console.WriteLine("Background: " + line);
        if (result.SkippedItems.Count > 0)
        {
            Console.WriteLine(RefusedItems.Summary(result));
            foreach (var line in RefusedItems.Lines(result))
                Console.WriteLine("  Skipped: " + line);
        }
        Console.WriteLine("Party gold: " + editedSave.PartyGold);
        Console.WriteLine("Inspiration: " + editedSave.Inspiration);
        Console.WriteLine("Unspent Illithid Tadpoles: " + editedSave.Tadpoles);
        Console.WriteLine("Difficulty: " + CampaignRules.FriendlyDifficulty(editedSave.Campaign));
        Console.WriteLine("Playtime: " + SaveHeader.FormatPlaytime(editedSave.Header.PlaySeconds));
        if (partyOnly && edit.Gold == null && edit.Approval == null && edit.AddedPassives.Count == 0 && edit.RemovedPassives.Count == 0 && edit.AddedSpells.Count == 0 && edit.RemovedSpells.Count == 0)
            return 0;
        var again = editedSave.Characters.Single(c => c.EntityId == edit.EntityId);
        Console.WriteLine("Gold now: " + again.Gold);
        Console.WriteLine("Approval now: " + (again.Approval?.ToString() ?? "(none)"));
        var scores = again.Abilities;
        var bases = again.BaseAbilities;
        Console.WriteLine($"Final ability scores now: Strength {scores.Strength}, Dexterity {scores.Dexterity}, Constitution {scores.Constitution}, Intelligence {scores.Intelligence}, Wisdom {scores.Wisdom}, Charisma {scores.Charisma}");
        Console.WriteLine($"Base ability scores now: Strength {bases.Strength}, Dexterity {bases.Dexterity}, Constitution {bases.Constitution}, Intelligence {bases.Intelligence}, Wisdom {bases.Wisdom}, Charisma {bases.Charisma}");
        Console.WriteLine($"Level now: {again.Level}. Level the game should offer: {again.EntitledLevel}. Experience now: {again.Experience}.");
        var featCatalog = TryCatalog(options);
        Console.WriteLine("Feats: " + FormatFeats(again, featCatalog));
        Console.WriteLine("Bonus feats: " + FormatBonusFeats(again, featCatalog));
        Console.WriteLine("Known spells: " + FormatSpells(again));
        Console.WriteLine("Script passives: " + FormatPassives(again));
        Console.WriteLine("Background now: " + FormatBackground(again, request.GameFolder));
        Console.WriteLine("Story tags: " + FormatTags(again, TagNames(options)));
        Console.WriteLine("Resources: " + FormatResources(again, featCatalog));
        Console.WriteLine("Carried items: " + string.Join(", ", again.CarriedItems));
        if (edit.ResourceEdits.Count > 0)
            Console.WriteLine("The game may restore a maximum from the character's class when the save loads. The stored counts were written and read back.");
        if (edit.LevelUps.Count > 0)
        {
            Console.WriteLine("Level history now:");
            foreach (var entry in LevelUpRecords.Read(editedSave.CharacterData!, again.EntityIndex))
                Console.WriteLine("  " + LevelUpRecords.Describe(entry, featCatalog));
            Console.WriteLine("The level-ups were written the way the game stores a finished level-up (experimental). The game rebuilds hit points, the spellbook, passives and class resources from them when the save loads; prepare spells and check the character sheet in game.");
        }
        if (edit.AddedFeats.Count > 0)
            Console.WriteLine("The feat was written on both level-up records. Whether the game grants the feat's passives on load still needs an in-game check.");
        if (edit.AddedTags.Count > 0 || edit.RemovedTags.Count > 0)
            Console.WriteLine("The tag list was written the way the game stores a story script tag. Whether the game keeps it on load still needs an in-game check.");
        if (edit.AddedPassives.Any(p => RacialTraitCatalog.FindPassive(p) != null))
            Console.WriteLine("The racial traits were written to the script passive list, the same way the game stores a console-granted passive. The character's race and looks were not changed.");
        if (edit.AddedBonusFeats.Count > 0)
            Console.WriteLine("The bonus feat's passive names were written to the script passive list, matching the Alert grant. Whether the game shows the feat on load still needs an in-game check.");
        return 0;
    }

    private static int RestoreHonour(Dictionary<string, List<string>> options)
    {
        string save = Required(options, "save");
        string profile = Optional(options, "profile") ?? HonourProfile.DefaultPath();
        var loaded = new SaveService().Load(save);
        string backup = HonourProfile.Restore(profile, loaded.Campaign.GameSessionId);
        Console.WriteLine("Removed this save's failed Honour Mode session from profile8.lsf.");
        Console.WriteLine("Backup: " + backup);
        Console.WriteLine("Profile: " + profile);
        return 0;
    }

    private static ResourceEdit ParseSlot(string text)
    {
        // SpellSlot:1:current=3,max=4
        var parts = text.Split(':', StringSplitOptions.TrimEntries);
        if (parts.Length != 3)
            throw new SaveFormatException("A slot change must look like SpellSlot:1:current=3,max=4.");
        if (!int.TryParse(parts[1], out int level) || level < 0 || level > 9)
            throw new SaveFormatException("A slot level must be a whole number from 0 to 9.");
        var edit = new ResourceEdit { ResourceId = parts[0], Level = level };
        foreach (var piece in parts[2].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            int split = piece.IndexOf('=');
            if (split <= 0) throw new SaveFormatException("A slot change must look like SpellSlot:1:current=3,max=4.");
            string key = piece[..split];
            if (!double.TryParse(piece[(split + 1)..], out double value))
                throw new SaveFormatException("A slot count must be a number.");
            if (key.Equals("current", StringComparison.OrdinalIgnoreCase)) edit.Current = value;
            else if (key.Equals("max", StringComparison.OrdinalIgnoreCase)) edit.Max = value;
            else throw new SaveFormatException("A slot change can set current and max.");
        }
        if (edit.Current == null && edit.Max == null)
            throw new SaveFormatException("A slot change must set current, max, or both.");
        return edit;
    }

    private static Dictionary<string, List<string>> Parse(string[] args)
    {
        var options = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal))
                throw new SaveFormatException("Unexpected argument: " + args[i]);
            string name = args[i][2..];
            if (name.Equals("remove-starting-items", StringComparison.OrdinalIgnoreCase)
                || name.Equals("force-library", StringComparison.OrdinalIgnoreCase)
                || name.Equals("repair-header", StringComparison.OrdinalIgnoreCase)
                || name.Equals("confirm-story-tags", StringComparison.OrdinalIgnoreCase)
                || name.Equals("confirm-background", StringComparison.OrdinalIgnoreCase)
                || name.Equals("confirm-racial-traits", StringComparison.OrdinalIgnoreCase)
                || name.Equals("header", StringComparison.OrdinalIgnoreCase)
                || name.Equals("clear-level-cache", StringComparison.OrdinalIgnoreCase)
                || name.Equals("include-consumables", StringComparison.OrdinalIgnoreCase)
                || name.Equals("include-owned", StringComparison.OrdinalIgnoreCase)
                || name.Equals("equip", StringComparison.OrdinalIgnoreCase)
                || name.Equals("confirm-proficiency", StringComparison.OrdinalIgnoreCase)
                || name.Equals("set-scores", StringComparison.OrdinalIgnoreCase)
                || name.Equals("confirm-lower-scores", StringComparison.OrdinalIgnoreCase)
                || name.Equals("raise-level", StringComparison.OrdinalIgnoreCase))
            {
                options[name] = new List<string> { "true" };
                continue;
            }
            if (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal))
                throw new SaveFormatException("Missing value for --" + name);
            if (!options.TryGetValue(name, out var list))
            {
                list = new List<string>();
                options[name] = list;
            }
            list.Add(args[++i]);
        }
        return options;
    }

    private static int LibraryCapture(Dictionary<string, List<string>> options)
    {
        string before = Required(options, "before");
        string after = Required(options, "after");
        string output = Required(options, "out");
        var document = ItemLibrary.Capture(before, after);
        ItemLibrary.FillMissingTemplates(document, after, CaptureTemplates);
        ItemLibrary.RequireNoIdentity(document);
        ItemLibrary.Write(output, document);
        Console.WriteLine("Wrote " + document.Records.Count + " library records to " + output);
        foreach (var record in document.Records)
            Console.WriteLine(record.Kind + (record.Stacked ? " stacked" : ""));
        return 0;
    }

    private static readonly string[] CaptureTemplates =
    [
        "1c3c9c74-34a1-4685-989e-410dc080be6f",
        "e32a200c-5b63-414d-ae57-00e7b38f125b",
        "22c74b5e-bef2-41b1-b9ed-f4acc766d4ee",
        "d47006e9-8a51-453d-b200-9e0d42e9bbab",
        "c69fb092-2f4f-4688-82b6-7d92405626b1",
        "945cd4f0-991b-4663-b72e-790d49fee27e",
        "e8bbe73a-e1dc-4d2e-910f-318db7aee382",
        "398e7328-ce90-4c02-94a2-93341fac499a",
        "9a142fae-bcea-4e88-a407-16d3b27468b9",
        "0b1aa718-fe45-4e4c-8811-ced51c581075",
        "6cbbe9f6-c346-4d6c-b1f1-4cbe6aaf99ef",
        "ecfb9f69-5bc3-402e-acd8-c91d57e28403",
        "1865323f-b428-4791-a0a9-578841e57463",
        "467ddb4f-6791-41fa-99f7-ee8620d63bbe",
        "868217db-9dcb-414c-bb88-e321ab3e0349",
        "7061f489-4b13-4982-aa09-cf0ad961e75f",
        "569b0f3d-abcd-4b01-aaf0-979091288163",
        "d5712e24-ce9e-42ce-8fad-6e049b62c28c",
        "a086b825-8f17-4f0e-855b-178f8cdc515a",
        "46b64a36-8446-45bd-98e8-ee81e3136baa",
        "6b17998d-2e79-405d-8b1f-beb53658312f",
        "5487ceb4-b009-46ae-8ed6-cd3baaf0a18d",
        "3186796d-3ab3-4d49-bfc2-cba1aff0cf5a",
        "26a9fba6-1a60-4691-84ea-da7ffcb304e0",
        "9f0f1c0e-012d-44e1-9b29-86c64d2bf675",
        "baa5b139-42ad-40fd-b6c3-6b52b092c48e",
        "f928a70d-5b23-4605-9cae-5342f9ed206e",
        "99f3b2d9-e03d-4cd5-9a67-5435a95682da",
        "d3807461-7c32-44ae-9aba-49ef4d3bf35e",
        "0a7adc8d-b561-4f81-a8f2-ec07b5d54955",
        "96e2abaf-78ff-4dcb-a6a3-a5f0c348bd9f",
        "d9c87013-1f41-4c17-b71d-f353ec0d64e8",
        "19ce6720-03b6-4d22-bf35-4963b510d1da",
        "9eadef92-5dd0-408e-9b55-1cf791cafe9d",
        "50d677ed-3a0e-40e9-8291-ee6823af5672",
        "a088775a-8f75-42f2-aa74-76a3f80701fa",
        "494f21ac-5a1b-4e91-bd30-551b79532516",
        "049173ec-636a-487e-a9ed-bfafeadf6bb7",
        "c5403c1d-f372-43e1-927a-9189e9e3545d",
        "43b7fbf5-7f6e-4e9e-bce7-c679eea44593",
        "04622e3d-5b3f-4f2c-a0db-513a717d911f",
        "a5d843ab-c3af-4e60-a925-bb2e15828938",
        "c069f1f2-1040-4c71-b796-5a95eecfa711",
        "02ae5d88-8044-43df-8363-02a2900776db",
        "ca0aafad-0f1e-4d76-8e3b-925397bb436b",
        "b973e3cb-c18d-4514-ba01-ebcabbf26968",
        "95b4e2c4-759a-4d33-a2d1-4e0ee6ed4f29",
        "f369f4fa-2da7-4693-a147-16cfaf02bca5",
        "c58a1f91-ec1b-49c8-96ab-d94d4be4b584",
        "602f62dd-0fba-4438-ad68-b846f17ac538",
        "8e34fd76-8b6d-48a5-89e3-942289bec31e",
        "969bab00-b269-46a5-a7e9-dd4887814719",
        "338848e7-b2c6-4f97-879b-cb3439b4f959",
        "1352a999-76cc-46c5-a67a-26edc2011911",
        "8f98a7e7-c773-4b58-9127-5cf79b9206e9",
        "fab86448-9438-47dc-a035-1735012efda9",
        "47805d79-88f1-4933-86eb-f78f67cbc33f"
    ];

    private static int StatsDump(Dictionary<string, List<string>> options)
    {
        string game = Required(options, "game");
        string output = Required(options, "out");
        var items = GameItemCatalog.Read(game)
            .GroupBy(item => item.Template, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
        var lines = new List<string>
        {
            "BG3 capture stats dump",
            "Game: " + Path.GetFullPath(game),
            "This command only reads the game folder. It does not change a save.",
            ""
        };
        int missing = 0;
        foreach (var uuid in CaptureTemplates)
        {
            lines.Add("UUID: " + uuid);
            if (!items.TryGetValue(uuid, out var item))
            {
                missing++;
                lines.Add("  Missing from the game catalog.");
                lines.Add("");
                continue;
            }

            var catalogItem = new CatalogItem
            {
                Stats = item.Stats,
                Template = item.Template,
                DisplayName = item.DisplayName,
                Stackable = item.Stackable,
                FromGame = true,
                Slot = item.Slot,
                StatsType = item.StatsType,
                Icon = item.Icon,
                ProficiencyGroup = item.ProficiencyGroup,
                ItemUseType = item.ItemUseType,
                ObjectCategory = item.ObjectCategory,
                ItemGroup = item.ItemGroup,
                Shield = item.Shield,
                ArmorType = item.ArmorType,
                InventoryType = item.InventoryType,
                ContainerAutoAddOnPickup = item.ContainerAutoAddOnPickup
            };
            lines.Add("  Name: " + item.DisplayName);
            lines.Add("  Stats: " + item.Stats);
            lines.Add("  StatsType: " + Blank(item.StatsType));
            lines.Add("  Slot: " + Blank(item.Slot));
            lines.Add("  Proficiency Group: " + Blank(item.ProficiencyGroup));
            lines.Add("  ItemGroup: " + Blank(item.ItemGroup));
            lines.Add("  ObjectCategory: " + Blank(item.ObjectCategory));
            lines.Add("  ItemUseType: " + Blank(item.ItemUseType));
            lines.Add("  Shield: " + Blank(item.Shield));
            lines.Add("  ArmorType: " + Blank(item.ArmorType));
            lines.Add("  Kind: " + ItemKind.Of(catalogItem));
            lines.Add("");
        }
        lines.Add("Templates: " + CaptureTemplates.Length + ". Missing: " + missing + ".");
        File.WriteAllLines(output, lines);
        Console.WriteLine("Wrote " + CaptureTemplates.Length + " capture templates to " + output);
        return missing == 0 ? 0 : 1;
    }

    private static string Required(Dictionary<string, List<string>> options, string name) =>
        Optional(options, name) ?? throw new SaveFormatException("Missing --" + name + ".");

    private static string? Optional(Dictionary<string, List<string>> options, string name) =>
        options.TryGetValue(name, out var values) ? values[0] : null;

    private static bool TryPlaytime(string text, out int hours, out int minutes)
    {
        hours = 0;
        minutes = 0;
        var parts = text.Split(':', StringSplitOptions.TrimEntries);
        return parts.Length == 2 && int.TryParse(parts[0], out hours) && int.TryParse(parts[1], out minutes);
    }

    private static bool TryScores(string text, out AbilityScores scores, out string? error)
    {
        scores = new AbilityScores();
        error = null;
        var parts = text.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length != 6 || parts.Any(p => !int.TryParse(p, out _)))
        {
            error = "Abilities must be six numbers: Strength,Dexterity,Constitution,Intelligence,Wisdom,Charisma.";
            return false;
        }
        scores = new AbilityScores
        {
            Strength = int.Parse(parts[0]),
            Dexterity = int.Parse(parts[1]),
            Constitution = int.Parse(parts[2]),
            Intelligence = int.Parse(parts[3]),
            Wisdom = int.Parse(parts[4]),
            Charisma = int.Parse(parts[5])
        };
        return true;
    }

    private static string Blank(string value) => string.IsNullOrWhiteSpace(value) ? "(not recorded)" : value;

    private static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        return 1;
    }

    private static int RepairCheck(Dictionary<string, List<string>> options)
    {
        var report = SaveRepair.Check(Required(options, "save"));
        Console.WriteLine("Repair (Beta) health check");
        foreach (var check in report.Checks)
            Console.WriteLine(check.Severity.ToString().ToUpperInvariant() + "  " + check.Name + ": " + check.Detail);
        foreach (var mod in report.Mods)
            Console.WriteLine((mod.BaseGame ? "Base game: " : "User mod: ") + (string.IsNullOrWhiteSpace(mod.Name) ? mod.Folder : mod.Name));
        return report.HasError ? 1 : 0;
    }

    private static int Repair(Dictionary<string, List<string>> options)
    {
        var request = new SaveRepairRequest
        {
            RepairHeader = options.ContainsKey("header") || options.ContainsKey("repair-header"),
            ClearLevelCache = options.ContainsKey("clear-level-cache")
        };
        if (options.TryGetValue("playtime", out var playtime) && playtime.Count > 0)
        {
            var parts = playtime[0].Split(':');
            if (parts.Length != 2 || !int.TryParse(parts[0], out int hours) || !int.TryParse(parts[1], out int minutes))
                throw new SaveFormatException("Playtime must look like 4:52.");
            request.PlayHours = hours;
            request.PlayMinutes = minutes;
            request.RepairHeader = true;
        }
        if (options.TryGetValue("remove-mod", out var mods))
            request.RemoveMods.AddRange(mods);

        var result = SaveRepair.Repair(Required(options, "save"), request);
        Console.WriteLine("Repair (Beta) wrote " + result.NewSaveName);
        Console.WriteLine("Backup: " + result.BackupFolder);
        Console.WriteLine("The original save was not changed.");
        return 0;
    }

    private static void PrintHelp()
    {
        Console.WriteLine("BG3 Character Editor");
        Console.WriteLine("  list --save <save.lsv> [--game <folder>]");
        Console.WriteLine("  search --save <save.lsv> --query <name> [--game <folder>]");
        Console.WriteLine("  skills --save <save.lsv> [--character <name>]   shows skill proficiencies and Expertise with where each comes from, and the picks that can be changed");
        Console.WriteLine("  racial-traits [--save <save.lsv> --character <name>] [--game <folder>]   lists racial traits by race; with a save, shows which ones that character can get");
        Console.WriteLine("  tags [--search <text>]   lists the tags the editor can add: safe tags, then story tags that can affect quests");
        Console.WriteLine("  edit --save <save.lsv> --character <name> [--level 12] [--experience 100000] [--abilities 20,20,20,20,20,20] [--base-abilities 20,20,20,20,20,20] [--gold 500] [--party-gold 500] [--approval 40] [--inspiration 2] [--tadpoles 1] [--honour-ruleset on] [--difficulty Balanced] [--playtime 4:52] [--repair-header] [--add <stats-or-guid>:<quantity>] [--add-feat <name>] [--add-bonus-feat <name>] [--add-passive <name>] [--remove-passive <name>] [--add-racial-trait <name>] [--remove-racial-trait <name>] [--confirm-racial-traits] [--add-tag Faithwarden] [--remove-tag Faithwarden] [--confirm-story-tags] [--background Sage --confirm-background] [--name <new save name>] [--story-folder <folder>] [--backup-folder <folder>] [--add-spell <name>] [--remove-spell <name>] [--set-slot SpellSlot:1:current=3,max=4] [--set-skill L1:P0:0=History] [--level-up <Class>[:<Subclass>][:<Feat>][:<Spell>+<Spell>]] [--remove-starting-items] [--force-library] [--game <folder>]");
        Console.WriteLine("  restore-honour --save <save.lsv> [--profile <profile8.lsf>]");
        Console.WriteLine("  library-capture --before <save.lsv> --after <save.lsv> --out <library.json>");
        Console.WriteLine("  stats-dump --game <folder> --out <file>");
        Console.WriteLine("  repair-check --save <save.lsv>");
        Console.WriteLine("  repair --save <save.lsv> [--header] [--playtime 4:52] [--clear-level-cache] [--remove-mod <name-or-uuid>]");
        Console.WriteLine("  --level sets the level the game should offer. The current level stays as it is, and the game should offer the level-ups when the save loads.");
        Console.WriteLine("  --level-up (experimental) takes one level the way the game's level-up screen would, and can be given once per level, in order. Example: --level-up Barbarian --level-up Barbarian:Berserker --level-up Barbarian::\"Great Weapon Master\". Spell and fighting style picks go in the fourth part, joined with +: --level-up \"Wizard:Evocation::Burning Hands+Chromatic Orb\" (Wizard 2 with Evocation School and two spells) or --level-up Fighter:::Duelling (start Fighter as a new class). A level the editor cannot write yet is refused with the reason, and that level is chosen in the game. Spells are prepared in the game. The new level cannot go above the offered level; use --level to raise that in the same edit.");
        Console.WriteLine("  --experience sets the experience total. Changing experience alone does not make the game offer a level-up.");
        Console.WriteLine("  gear-builds [--search <text>] lists the build gear sets. gear-set --build <id> --stage early|mid|late [--slot-choice slot=item] shows one set. gear-apply --save <save.lsv> --character <name> --build <id> --stage <stage> [--slot-choice slot=item] [--include-consumables] [--include-owned] [--equip [--confirm-proficiency]] [--set-scores] [--confirm-lower-scores] [--raise-level] [--name <new save name>] [--story-folder <folder>] [--backup-folder <folder>] writes a new save with the set added. --equip also puts the set on (\"Equip it for me\"): items that replace worn gear move the worn gear into the same character's bags, and items with an extra spell slot or other long-rest charge stay in the bags to equip in game.");
        Console.WriteLine("  --abilities sets the final scores the character sheet shows. --base-abilities sets the scores before racial and background bonuses.");
        Console.WriteLine("  --gold sets the chosen character's gold, adding a gold stack when that character has none. --party-gold sets the party total by changing the chosen character. --approval sets companion approval from -50 to 100. --inspiration sets party Inspiration from 0 to 4. --tadpoles sets unspent Illithid Tadpoles. --honour-ruleset on or off switches the Honour Ruleset. --difficulty Balanced or Tactician switches the verified difficulty ruleset.");
        Console.WriteLine("  --background changes a custom or origin character's background (for example --background Sage) together with its skills, story tag and Inspiration goals. It needs --confirm-background. The Dark Urge and the Haunted One background cannot be changed.");
        Console.WriteLine("  restore-honour removes this save's session from profile8.lsf when that file lists the session under DisabledSingleSaveSessions. A backup of profile8.lsf is made first.");
        Console.WriteLine("  --add-feat adds a feat into an empty feat choice already recorded in the save. --add-bonus-feat adds a passive feat the way the game stores a console grant. --set-slot changes a stored spell slot, pact slot, or class resource.");
        Console.WriteLine("  list prints known spells and script passives by readable names. --add-spell and --remove-spell are refused, because the spell side records are not fully verified. --add-passive and --remove-passive change a script passive already stored in the save. Story buffs that need a status, tag, or ability change are refused.");
        Console.WriteLine("  --add-racial-trait gives a racial passive (such as Superior Darkvision or Dwarven Resilience) without changing race or looks, the same way the game stores a console-granted passive. It needs --confirm-racial-traits after reading the warnings. Racial spells and racial skill, speed or hit-point bonuses are refused. --remove-racial-trait removes one the editor or console added; a trait from the character's own race cannot be removed.");
        Console.WriteLine("  --playtime 4:52 sets playtime in hours and minutes. --repair-header copies the game version, level, and difficulty from the save header into the save summary when those labels differ.");
        Console.WriteLine("  --set-skill changes one recorded skill or Expertise pick to another skill from the same list the game offered. The number of picks never changes. Skills from background, race and class features are re-added by the game and cannot be removed.");
        Console.WriteLine("  Feat names are the names shown in the game, such as Alert or Great Weapon Master.");
        Console.WriteLine("  Resource names are the names shown in the game, such as Channel Divinity or Rage Charge.");
        Console.WriteLine("The original save is never changed. A backup is made first, and the result is a new Edited save.");
        Console.WriteLine("  Repair (Beta) writes a new save named with Repaired and the next free number. repair-check only reads the save.");
    }
}
