namespace Bg3Editor.Core;

/// <summary>
/// Turns a stored spell prototype into a label a person can read.
/// A raw UUID is never returned. When the game folder is not loaded, the
/// prototype prefix is dropped and the remaining words are spaced.
/// </summary>
public static class SpellNames
{
    public const string Unknown = "Unknown spell";

    private static readonly string[] Prefixes =
    {
        "Target_", "Projectile_", "Shout_", "Zone_", "Throw_", "Rush_",
        "Wall_", "Teleportation_", "ProjectileJump_"
    };

    public static string Display(string? prototype)
    {
        if (string.IsNullOrWhiteSpace(prototype) || FeatNames.LooksLikeGuid(prototype))
            return Unknown;
        string text = prototype.Trim();
        foreach (var prefix in Prefixes)
        {
            if (text.StartsWith(prefix, StringComparison.Ordinal))
            {
                text = text[prefix.Length..];
                break;
            }
        }
        string spaced = FeatNames.Spaced(text);
        return spaced == FeatNames.Unknown ? Unknown : spaced;
    }

    public static bool LooksLikePrototype(string? text) =>
        !string.IsNullOrWhiteSpace(text)
        && text.Length <= 120
        && !FeatNames.LooksLikeGuid(text)
        && text.All(c => char.IsLetterOrDigit(c) || c == '_');
}
