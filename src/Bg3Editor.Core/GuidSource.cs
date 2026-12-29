namespace Bg3Editor.Core;

/// <summary>
/// v1.0.3: every new identifier and handle comes from here. Tests can supply a
/// fixed sequence so two edits of the same save can be compared byte for byte.
/// The app never sets it, so saves get fresh random identifiers.
/// </summary>
internal static class GuidSource
{
    private static readonly AsyncLocal<Func<Guid>?> TestSourceValue = new();

    internal static Func<Guid>? TestSource
    {
        get => TestSourceValue.Value;
        set => TestSourceValue.Value = value;
    }

    internal static Guid Next() => TestSourceValue.Value?.Invoke() ?? Guid.NewGuid();
}
