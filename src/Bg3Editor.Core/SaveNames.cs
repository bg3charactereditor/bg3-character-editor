using System.Text.RegularExpressions;

namespace Bg3Editor.Core;

/// <summary>
/// Builds short edited-save names. Old names such as
/// "Underdark - 6h 09m - Edited 2026-12-25 070546" become
/// "Underdark - 6h 09m - Edited 1".
/// </summary>
public static class SaveNames
{
    private static readonly Regex EditedSuffix = new(
        @"\s+-\s+Edited(?:\s+.*)?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex RepairedSuffix = new(
        @"\s+-\s+Repaired(?:\s+.*)?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex NumberedEdit = new(
        @"^(?<base>.*) - Edited (?<n>\d+)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex NumberedRepair = new(
        @"^(?<base>.*) - Repaired (?<n>\d+)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static string BaseName(string saveName)
    {
        string name = (saveName ?? "").Trim();
        while (EditedSuffix.IsMatch(name) || RepairedSuffix.IsMatch(name))
        {
            name = EditedSuffix.Replace(name, "").Trim();
            name = RepairedSuffix.Replace(name, "").Trim();
        }
        return string.IsNullOrWhiteSpace(name) ? "Save" : name;
    }

    public static string EditedName(string baseName, int number) =>
        BaseName(baseName) + " - Edited " + number;

    public static int NextNumber(string storyFolder, string baseName)
    {
        string root = BaseName(baseName);
        var used = new HashSet<int>();
        if (Directory.Exists(storyFolder))
        {
            foreach (var folder in Directory.GetDirectories(storyFolder))
            {
                Collect(used, root, SaveNameFromFolder(folder));
                foreach (var lsv in Directory.GetFiles(folder, "*.lsv"))
                    Collect(used, root, Path.GetFileNameWithoutExtension(lsv));
            }
        }

        int number = 1;
        while (used.Contains(number) || NameTaken(storyFolder, EditedName(root, number)))
            number++;
        return number;
    }

    public static string NextEditedName(string storyFolder, string currentSaveName) =>
        EditedName(currentSaveName, NextNumber(storyFolder, currentSaveName));

    public static string RepairedName(string baseName, int number) =>
        BaseName(baseName) + " - Repaired " + number;

    public static int NextRepairNumber(string storyFolder, string baseName)
    {
        string root = BaseName(baseName);
        var used = new HashSet<int>();
        if (Directory.Exists(storyFolder))
        {
            foreach (var folder in Directory.GetDirectories(storyFolder))
            {
                CollectRepair(used, root, SaveNameFromFolder(folder));
                foreach (var lsv in Directory.GetFiles(folder, "*.lsv"))
                    CollectRepair(used, root, Path.GetFileNameWithoutExtension(lsv));
            }
        }

        int number = 1;
        while (used.Contains(number) || NameTaken(storyFolder, RepairedName(root, number)))
            number++;
        return number;
    }

    public static string NextRepairedName(string storyFolder, string currentSaveName) =>
        RepairedName(currentSaveName, NextRepairNumber(storyFolder, currentSaveName));

    public static bool NameTaken(string storyFolder, string saveName)
    {
        if (!Directory.Exists(storyFolder)) return false;
        foreach (var folder in Directory.GetDirectories(storyFolder))
        {
            if (SaveNameFromFolder(folder).Equals(saveName, StringComparison.OrdinalIgnoreCase))
                return true;
            if (Path.GetFileName(folder).Equals(saveName, StringComparison.OrdinalIgnoreCase))
                return true;
            foreach (var lsv in Directory.GetFiles(folder, "*.lsv"))
            {
                if (Path.GetFileNameWithoutExtension(lsv).Equals(saveName, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }
        return false;
    }

    private static void Collect(HashSet<int> used, string baseName, string candidate)
    {
        var match = NumberedEdit.Match(candidate.Trim());
        if (!match.Success) return;
        if (!BaseName(match.Groups["base"].Value).Equals(baseName, StringComparison.OrdinalIgnoreCase))
            return;
        if (int.TryParse(match.Groups["n"].Value, out int number) && number > 0)
            used.Add(number);
    }

    private static void CollectRepair(HashSet<int> used, string baseName, string candidate)
    {
        var match = NumberedRepair.Match(candidate.Trim());
        if (!match.Success) return;
        if (!BaseName(match.Groups["base"].Value).Equals(baseName, StringComparison.OrdinalIgnoreCase))
            return;
        if (int.TryParse(match.Groups["n"].Value, out int number) && number > 0)
            used.Add(number);
    }

    private static string SaveNameFromFolder(string folder)
    {
        string name = Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        int split = name.IndexOf("__", StringComparison.Ordinal);
        if (split >= 0 && split + 2 < name.Length) return name[(split + 2)..];
        return name;
    }
}
