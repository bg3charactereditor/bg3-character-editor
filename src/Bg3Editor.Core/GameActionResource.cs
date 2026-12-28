namespace Bg3Editor.Core;

public sealed class GameActionResource
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string DisplayName { get; init; }
    public string ReplenishType { get; init; } = "";
    public bool Hidden { get; init; }
    public bool ShowOnActionResourcePanel { get; init; } = true;
}
