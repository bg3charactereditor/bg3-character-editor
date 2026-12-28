using LSLib.LS;
using LSLib.LS.Enums;

namespace Bg3Editor.Core;

/// <summary>
/// Failed Honour Mode recovery reads profile8.lsf. A write happens only when
/// that real file contains DisabledSingleSaveSessions and a child whose stored
/// text matches the save's GameSessionID. No profile8.lsf was available while
/// this editor was built, so a file that does not match that shape is refused.
/// </summary>
public static class HonourProfile
{
    public const string SessionsNode = "DisabledSingleSaveSessions";

    public static string DefaultPath()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string windows = Path.Combine(local, "Larian Studios", "Baldur's Gate 3", "PlayerProfiles", "Public", "profile8.lsf");
        if (File.Exists(windows)) return windows;
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string linux = Path.Combine(home, ".local", "share", "Larian Studios", "Baldur's Gate 3", "PlayerProfiles", "Public", "profile8.lsf");
        if (File.Exists(linux)) return linux;
        string mac = Path.Combine(home, "Documents", "Larian Studios", "Baldur's Gate 3", "PlayerProfiles", "Public", "profile8.lsf");
        return File.Exists(mac) ? mac : windows;
    }

    public static ProfileSessions Read(string profilePath)
    {
        if (!File.Exists(profilePath))
            throw new SaveFormatException("profile8.lsf was not found. Choose the file from PlayerProfiles\\Public.");
        byte[] bytes = File.ReadAllBytes(profilePath);
        var resource = ReadLsf(bytes);
        var found = new ProfileSessions { Path = profilePath };
        var settings = new NodeSerializationSettings();
        foreach (var region in resource.Regions.Values)
            Collect(region, found, settings);
        if (!found.HasSessionsNode)
            throw new SaveFormatException("This profile8.lsf has no DisabledSingleSaveSessions list, so a failed Honour Mode flag cannot be restored from it.");
        return found;
    }

    public static string Restore(string profilePath, string gameSessionId, string? backupRoot = null)
    {
        if (string.IsNullOrWhiteSpace(gameSessionId))
            throw new SaveFormatException("This save has no GameSessionID to match in profile8.lsf.");
        var before = Read(profilePath);
        var matches = before.Sessions.Where(s => s.Equals(gameSessionId, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count == 0)
            throw new SaveFormatException("profile8.lsf does not list this save's session as a failed Honour Mode run.");

        backupRoot ??= SavePaths.DefaultBackupRoot();
        Directory.CreateDirectory(backupRoot);
        string stamp = DateTime.Now.ToString("yyyy-MM-dd HHmmss");
        string backup = Path.Combine(backupRoot, stamp + " profile8.lsf");
        File.Copy(profilePath, backup, overwrite: false);

        byte[] original = File.ReadAllBytes(profilePath);
        var resource = ReadLsf(original);
        var settings = new NodeSerializationSettings();
        int removed = 0;
        foreach (var region in resource.Regions.Values)
            removed += RemoveSession(region, gameSessionId, settings);
        if (removed != matches.Count)
            throw new SaveFormatException("The failed Honour Mode entry could not be removed, so profile8.lsf was left unchanged.");

        using var output = new MemoryStream();
        var writer = new LSFWriter(output);
        writer.Version = (LSFVersion)BinaryUtil.U32(original, 4);
        writer.Compression = LSLib.LS.CompressionMethod.Zstd;
        writer.Write(resource);
        string temp = profilePath + ".bg3edit-tmp";
        File.WriteAllBytes(temp, output.ToArray());
        File.Copy(temp, profilePath, overwrite: true);
        File.Delete(temp);

        var after = Read(profilePath);
        if (after.Sessions.Any(s => s.Equals(gameSessionId, StringComparison.OrdinalIgnoreCase)))
        {
            File.Copy(backup, profilePath, overwrite: true);
            throw new SaveFormatException("profile8.lsf still listed the failed session after the write, so the backup was restored.");
        }
        return backup;
    }

    private static void Collect(Node node, ProfileSessions found, NodeSerializationSettings settings)
    {
        if (node.Name == SessionsNode || node.KeyAttribute == SessionsNode)
            found.HasSessionsNode = true;
        if (node.Name == SessionsNode)
        {
            foreach (var children in node.Children.Values)
            {
                foreach (var child in children)
                {
                    string? id = SessionText(child, settings);
                    if (!string.IsNullOrWhiteSpace(id)) found.Sessions.Add(id);
                }
            }
        }
        foreach (var children in node.Children.Values)
        {
            foreach (var child in children)
                Collect(child, found, settings);
        }
    }

    private static int RemoveSession(Node node, string gameSessionId, NodeSerializationSettings settings)
    {
        int removed = 0;
        if (node.Name == SessionsNode)
        {
            foreach (var pair in node.Children.ToList())
            {
                int before = pair.Value.Count;
                pair.Value.RemoveAll(child => gameSessionId.Equals(SessionText(child, settings), StringComparison.OrdinalIgnoreCase));
                removed += before - pair.Value.Count;
            }
        }
        foreach (var children in node.Children.Values)
        {
            foreach (var child in children)
                removed += RemoveSession(child, gameSessionId, settings);
        }
        return removed;
    }

    private static string? SessionText(Node node, NodeSerializationSettings settings)
    {
        foreach (var attribute in node.Attributes.Values)
        {
            string text = attribute.AsString(settings);
            if (Guid.TryParse(text, out _)) return text;
        }
        return null;
    }

    private static Resource ReadLsf(byte[] bytes)
    {
        if (bytes.Length < 64 || bytes[0] != (byte)'L' || bytes[1] != (byte)'S' || bytes[2] != (byte)'O' || bytes[3] != (byte)'F')
            throw new SaveFormatException("That file is not an LSF profile.");
        using var input = new MemoryStream(bytes);
        using var reader = new LSFReader(input);
        return reader.Read();
    }
}

public sealed class ProfileSessions
{
    public required string Path { get; init; }
    public bool HasSessionsNode { get; set; }
    public List<string> Sessions { get; } = new();
}
