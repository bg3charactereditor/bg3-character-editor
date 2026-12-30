using Bg3Editor.Core;

namespace Bg3Editor.App;

/// <summary>
/// Short labels for the always-visible bars. These strings do not change a save.
/// </summary>
public static class EditorUiText
{
    /// <summary>The version shown in the window title and header, taken from the app assembly so it cannot drift.</summary>
    public static string VersionText
    {
        get
        {
            // Title, header and assembly version always agree. A private label such as a revision suffix
            // lives only in the informational version (file properties), so it cannot drift from them.
            var v = typeof(EditorUiText).Assembly.GetName().Version;
            return v == null ? "" : v.Major + "." + v.Minor + "." + Math.Max(v.Build, 0);
        }
    }

    /// <summary>Window title and header text, for example "Baldur's Gate 3 Character Editor v1.1.0".</summary>
    public static string WindowTitle => "Baldur's Gate 3 Character Editor v" + VersionText;

    public const string BackupNote = "Backups are written to Documents\\BG3 Editor Backups before a new save is kept. The original save is never changed.";

    public static string HeaderHealth(SaveHeaderState? header)
    {
        if (header == null) return "No save open";
        if (header.Issues.Count == 0 && !header.PlaytimeOverflow)
            return "Header looks healthy";
        if (header.PlaytimeOverflow)
            return "Header needs repair: playtime overflowed";
        return "Header needs repair";
    }

    public static string PendingSummary(IReadOnlyList<string> parts)
    {
        if (parts.Count == 0) return "No pending changes.";
        return "Pending: " + string.Join(" · ", parts);
    }

    public static int PendingCount(IReadOnlyList<string> parts) => parts.Count;

    public static string RepairPill(RepairSeverity severity) => severity switch
    {
        RepairSeverity.Pass => "PASS",
        RepairSeverity.Warn => "WARN",
        _ => "FAIL"
    };
}
