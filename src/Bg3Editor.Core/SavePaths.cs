namespace Bg3Editor.Core;

public static class SavePaths
{
    public static string DefaultStoryFolder()
    {
        foreach (var folder in CandidateStoryFolders())
        {
            if (Directory.Exists(folder))
                return folder;
        }

        return CandidateStoryFolders().FirstOrDefault()
            ?? Path.Combine(".", "Savegames", "Story");
    }

    public static IReadOnlyList<string> CandidateStoryFolders()
    {
        var folders = new List<string>();
        void Add(string? root, params string[] parts)
        {
            if (string.IsNullOrWhiteSpace(root)) return;
            string path = Path.Combine(new[] { root }.Concat(parts).ToArray());
            if (!folders.Contains(path, StringComparer.OrdinalIgnoreCase))
                folders.Add(path);
        }

        string[] story = ["Larian Studios", "Baldur's Gate 3", "PlayerProfiles", "Public", "Savegames", "Story"];
        Add(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), story);

        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Add(profile, "AppData", "Local", "Larian Studios", "Baldur's Gate 3", "PlayerProfiles", "Public", "Savegames", "Story");
        Add(profile, ".local", "share", "Larian Studios", "Baldur's Gate 3", "PlayerProfiles", "Public", "Savegames", "Story");
        Add(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), story);
        Add(profile, "Documents", "Larian Studios", "Baldur's Gate 3", "PlayerProfiles", "Public", "Savegames", "Story");
        return folders;
    }

    public static string DefaultBackupRoot()
    {
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (string.IsNullOrWhiteSpace(documents))
        {
            var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            documents = Path.Combine(string.IsNullOrWhiteSpace(profile) ? "." : profile, "Documents");
        }
        Directory.CreateDirectory(documents);
        return Path.Combine(documents, "BG3 Editor Backups");
    }

    public static string ResolveLsv(string path)
    {
        if (File.Exists(path) && path.EndsWith(".lsv", StringComparison.OrdinalIgnoreCase))
            return path;
        if (Directory.Exists(path))
        {
            var files = Directory.GetFiles(path, "*.lsv");
            if (files.Length == 1) return files[0];
            if (files.Length > 1)
                throw new SaveFormatException("That folder has more than one save file. Open the .lsv file itself.");
        }
        throw new SaveFormatException("Could not find a Baldur's Gate 3 save at that location.");
    }

    public static string FolderOf(string lsvPath) =>
        Path.GetDirectoryName(Path.GetFullPath(lsvPath))
        ?? throw new SaveFormatException("The save file has no folder.");
}
