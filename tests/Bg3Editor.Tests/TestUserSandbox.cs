using System.Runtime.CompilerServices;
using Bg3Editor.Core;

namespace Bg3Editor.Tests;

/// <summary>
/// When BG3_TEST_USER_SANDBOX is set, every test process uses that folder instead of the real user's
/// local app data, Documents and profile, so tests never touch real saves, settings, caches or backups.
/// </summary>
internal static class TestUserSandbox
{
    [ModuleInitializer]
    internal static void Init()
    {
        string? root = Environment.GetEnvironmentVariable("BG3_TEST_USER_SANDBOX");
        if (!string.IsNullOrWhiteSpace(root)) UserFolders.SandboxRootForTests = root;

        // Optional check for runs on another computer: where the tests' "/tmp/..." sample paths resolve to.
        string? probe = Environment.GetEnvironmentVariable("BG3_TEST_PATH_PROBE");
        if (!string.IsNullOrWhiteSpace(probe))
        {
            try
            {
                File.AppendAllText(probe, Environment.CurrentDirectory + " | /tmp -> " + Path.GetFullPath("/tmp")
                    + " exists=" + Directory.Exists("/tmp") + " | user sandbox=" + (root ?? "(none)") + Environment.NewLine);
            }
            catch (IOException) { }
        }
    }
}
