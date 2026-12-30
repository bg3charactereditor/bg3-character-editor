namespace Bg3Editor.Core;

/// <summary>
/// The current user's folders that the editor reads and writes (local app data, Documents, user profile).
/// Tests can point all of them at a sandbox so a test run never reads real saves or writes real settings,
/// caches or backups. With no sandbox set, this is exactly Environment.GetFolderPath.
/// </summary>
internal static class UserFolders
{
    /// <summary>Test hook. When set, LocalApplicationData, MyDocuments and UserProfile resolve inside this folder.</summary>
    internal static string? SandboxRootForTests { get; set; }

    internal static string Get(Environment.SpecialFolder folder)
    {
        string? sandbox = SandboxRootForTests;
        if (!string.IsNullOrWhiteSpace(sandbox))
        {
            string? name = folder switch
            {
                Environment.SpecialFolder.LocalApplicationData => "LocalAppData",
                Environment.SpecialFolder.MyDocuments => "Documents",
                Environment.SpecialFolder.UserProfile => "UserProfile",
                _ => null
            };
            if (name != null)
            {
                string path = Path.Combine(sandbox, name);
                Directory.CreateDirectory(path);
                return path;
            }
        }
        return Environment.GetFolderPath(folder);
    }
}
