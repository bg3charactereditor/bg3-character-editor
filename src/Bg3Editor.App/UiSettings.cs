using System.Text.Json;

namespace Bg3Editor.App;

/// <summary>
/// Window bounds and theme preference. This file does not store save data.
/// </summary>
public sealed class UiSettings
{
    public double Width { get; set; } = WindowPlacement.DefaultWidth;
    public double Height { get; set; } = WindowPlacement.DefaultHeight;
    public double X { get; set; }
    public double Y { get; set; }
    public bool HasPosition { get; set; }
    public bool IsMaximized { get; set; }
    public string Theme { get; set; } = "Light";

    public static string DefaultPath()
    {
        string root = Bg3Editor.Core.UserFolders.Get(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(root))
            root = Path.GetTempPath();
        return Path.Combine(root, "BG3 Character Editor", "ui-settings.json");
    }

    public static UiSettings Load(string? path = null)
    {
        path ??= DefaultPath();
        try
        {
            if (!File.Exists(path)) return new UiSettings();
            var loaded = JsonSerializer.Deserialize<UiSettings>(File.ReadAllText(path));
            if (loaded == null) return new UiSettings();
            loaded.Theme = NormalizeTheme(loaded.Theme);
            if (loaded.Width <= 0) loaded.Width = WindowPlacement.DefaultWidth;
            if (loaded.Height <= 0) loaded.Height = WindowPlacement.DefaultHeight;
            return loaded;
        }
        catch (Exception)
        {
            return new UiSettings();
        }
    }

    public void Save(string? path = null)
    {
        path ??= DefaultPath();
        Theme = NormalizeTheme(Theme);
        string? folder = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(folder))
            Directory.CreateDirectory(folder);
        var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(path, json);
    }

    public WindowBounds ToBounds() => new()
    {
        Width = Width,
        Height = Height,
        X = X,
        Y = Y,
        HasPosition = HasPosition,
        IsMaximized = IsMaximized
    };

    public void ApplyBounds(WindowBounds bounds)
    {
        Width = bounds.Width;
        Height = bounds.Height;
        X = bounds.X;
        Y = bounds.Y;
        HasPosition = bounds.HasPosition;
        IsMaximized = bounds.IsMaximized;
    }

    public static string NormalizeTheme(string? theme) =>
        string.Equals(theme, "Dark", StringComparison.OrdinalIgnoreCase) ? "Dark" : "Light";

    public static string ToggleTheme(string? theme) =>
        NormalizeTheme(theme) == "Dark" ? "Light" : "Dark";
}
