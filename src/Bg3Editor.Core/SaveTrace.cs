using System.Diagnostics;

namespace Bg3Editor.Core;

/// <summary>
/// Optional phase timings for a save. Off unless SAVE_PROFILE is set.
/// </summary>
internal static class SaveTrace
{
    private static readonly object Gate = new();
    private static readonly Dictionary<string, long> Totals = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, int> Counts = new(StringComparer.Ordinal);

    public static bool Enabled { get; } =
        !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("SAVE_PROFILE"));

    public static IDisposable Measure(string phase) => Enabled ? new Scope(phase) : Noop.Instance;

    public static void Reset()
    {
        lock (Gate)
        {
            Totals.Clear();
            Counts.Clear();
        }
    }

    public static void Report(string label)
    {
        if (!Enabled) return;
        lock (Gate)
        {
            Console.WriteLine("profile " + label);
            foreach (var pair in Totals.OrderByDescending(p => p.Value))
                Console.WriteLine($"  {pair.Key} {pair.Value / (double)Stopwatch.Frequency:F3}s x{Counts[pair.Key]}");
        }
    }

    private static void Add(string phase, long ticks)
    {
        lock (Gate)
        {
            Totals[phase] = Totals.GetValueOrDefault(phase) + ticks;
            Counts[phase] = Counts.GetValueOrDefault(phase) + 1;
        }
    }

    private sealed class Scope : IDisposable
    {
        private readonly string _phase;
        private readonly long _start = Stopwatch.GetTimestamp();

        public Scope(string phase) => _phase = phase;

        public void Dispose() => Add(_phase, Stopwatch.GetTimestamp() - _start);
    }

    private sealed class Noop : IDisposable
    {
        public static readonly Noop Instance = new();
        public void Dispose() { }
    }
}
