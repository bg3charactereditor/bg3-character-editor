namespace Bg3Editor.Core;

/// <summary>A progress sink that reports on the calling thread.</summary>
internal sealed class InlineProgress<T> : IProgress<T>
{
    private readonly Action<T> _report;
    public InlineProgress(Action<T> report) => _report = report;
    public void Report(T value) => _report(value);
}
