namespace Bg3Editor.Tests;

internal static class SampleSaves
{
    public const string NautiloidPath = "/tmp/sample-saves/nautiloid-0h08m.lsv";

    public static string? FindNautiloidSave()
    {
        var configured = Environment.GetEnvironmentVariable("BG3_SAMPLE_SAVE");
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured))
            return configured;
        return File.Exists(NautiloidPath) ? NautiloidPath : null;
    }
}
