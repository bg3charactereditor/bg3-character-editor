using Bg3Editor.Core;

namespace Bg3Editor.App;

/// <summary>
/// Short labels for the always-visible bars. These strings do not change a save.
/// </summary>
public static class EditorUiText
{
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
