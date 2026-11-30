namespace RuntimeKnowledge.Impact.Engine;

/// <summary>Records temporary spill high-water for an explicitly measured request.</summary>
public sealed class ImpactReadMeasurement : IDisposable
{
    private static readonly AsyncLocal<ImpactReadMeasurement?> Current = new();
    private readonly ImpactReadMeasurement? _previous;

    public ImpactReadMeasurement()
    {
        _previous = Current.Value;
        Current.Value = this;
    }

    public long SpillBytes { get; private set; }

    internal static void ObserveSpill(long bytes)
    {
        if (Current.Value is { } sample) sample.SpillBytes = Math.Max(sample.SpillBytes, bytes);
    }

    public void Dispose() => Current.Value = _previous;
}
