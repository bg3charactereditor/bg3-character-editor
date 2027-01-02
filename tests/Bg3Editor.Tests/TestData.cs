namespace Bg3Editor.Tests;

/// <summary>
/// Where the tests look for their sample saves. Sample saves are not part of this repository; set
/// BG3_TEST_SAVES_ROOT to the folder that holds them (default: bg3-test-data in the temp folder).
/// </summary>
internal static class TestData
{
    public static string Root =>
        Environment.GetEnvironmentVariable("BG3_TEST_SAVES_ROOT") is { Length: > 0 } root
            ? root
            : Path.Combine(Path.GetTempPath(), "bg3-test-data");

    public static string P(string relative) => Path.Combine(Root, relative);
}
