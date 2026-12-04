using System.Net;
using RuntimeKnowledge.Contracts;

namespace RuntimeKnowledge.Web.Services;

public enum ExpansionStop { None, Covered, AllReachable, CapReached, HopLimit, Failed, OutOfDate }

public sealed class GraphExpansionScheduler(GraphExpansionOptions options,
    Func<TraversalRequest, CancellationToken, Task<TraversalResult>> fetch)
{
    private sealed record Operation(PublishedKey Node, string? Cursor);

    private sealed record Report(long Revision, HashSet<PublishedKey> Inside, bool FullyDrawn);

    private sealed class Run(GraphExploration exploration, PublishedKey focus, int? hops)
    {
        public GraphExploration Exploration { get; } = exploration;
        public PublishedKey Focus { get; set; } = focus;
        // Nodes this many hops or more from the focus are drawn but not expanded automatically. Null is no limit.
        public int? Hops { get; } = hops;
        public CancellationTokenSource Cancellation { get; } = new();
        public HashSet<PublishedKey> Active { get; } = [];
        public Queue<Operation> Retries { get; } = new();
        public Queue<Operation> Manual { get; } = new();
        public List<Operation> Failures { get; } = [];
        public Report? Report { get; set; }
        public bool OutOfDate { get; set; }
        public ExpansionStop Stop { get; set; }
    }

    private readonly object gate = new();
    private Run? run;

    public event Action<ExpansionStop>? Changed;

    public bool Running
    {
        get { lock (gate) return run is { Stop: ExpansionStop.None }; }
    }

    public ExpansionStop Stop
    {
        get { lock (gate) return run?.Stop ?? ExpansionStop.None; }
    }

    public Task Start(GraphExploration exploration, PublishedKey focus, int? hops = null)
    {
        Run started;
        lock (gate)
        {
            run?.Cancellation.Cancel();
            started = run = new Run(exploration, focus, hops);
            // A restored arrangement can reach the cap on its own: it is all drawn, and expansion stops there (B14).
            if (exploration.Expansion[exploration.Entry] == NodeExpansion.Unexpanded && !CapReached(started))
                Dispatch(started, new Operation(exploration.Entry, null));
            else
                Advance(started);
        }
        Raise(started);
        return Task.CompletedTask;
    }

    public void SetFocus(PublishedKey focus)
    {
        Run? current;
        lock (gate)
        {
            if ((current = run) is null) return;
            current.Focus = focus;
            Advance(current);
        }
        Raise(current);
    }

    public Task OfferCandidates(long generation, long revision, IReadOnlyCollection<PublishedKey> insideArea, bool fullyDrawn)
    {
        Run? current;
        lock (gate)
        {
            if ((current = run) is null || current.Exploration.Generation != generation) return Task.CompletedTask;
            current.Report = new Report(revision, [.. insideArea], fullyDrawn);
            Advance(current);
        }
        Raise(current);
        return Task.CompletedTask;
    }

    public Task Retry()
    {
        Run? current;
        lock (gate)
        {
            if ((current = run) is null || current.OutOfDate || current.Failures.Count == 0) return Task.CompletedTask;
            foreach (var operation in current.Failures)
                current.Retries.Enqueue(operation);
            current.Failures.Clear();
            Advance(current);
        }
        Raise(current);
        return Task.CompletedTask;
    }

    public Task LoadMore(PublishedKey node)
    {
        Run? current;
        lock (gate)
        {
            if ((current = run) is null || current.OutOfDate ||
                !current.Exploration.BusyCursors.TryGetValue(node, out var cursor) ||
                current.Active.Contains(node) || current.Manual.Any(operation => operation.Node == node))
                return Task.CompletedTask;
            current.Failures.RemoveAll(operation => operation.Node == node);
            current.Manual.Enqueue(new Operation(node, cursor));
            Advance(current);
        }
        Raise(current);
        return Task.CompletedTask;
    }

    public Task Expand(PublishedKey node)
    {
        Run? current;
        lock (gate)
        {
            if ((current = run) is null || current.OutOfDate ||
                !current.Exploration.Expansion.TryGetValue(node, out var state) || state != NodeExpansion.Unexpanded ||
                current.Active.Contains(node) || current.Manual.Any(operation => operation.Node == node))
                return Task.CompletedTask;
            current.Manual.Enqueue(new Operation(node, null));
            Advance(current);
        }
        Raise(current);
        return Task.CompletedTask;
    }

    public void Cancel()
    {
        lock (gate)
        {
            run?.Cancellation.Cancel();
            run = null;
        }
    }

    private void Raise(Run? raised)
    {
        ExpansionStop stop;
        lock (gate)
        {
            if (raised is null || raised != run) return;
            stop = raised.Stop;
        }
        Changed?.Invoke(stop);
    }

    private bool CapReached(Run current) => current.Exploration.Nodes.Count >= options.LoadedNodeCap;

    private int InFlight(Run current) => current.Active.Count;

    private void Advance(Run current)
    {
        if (current.OutOfDate)
        {
            current.Stop = ExpansionStop.OutOfDate;
            return;
        }

        while (InFlight(current) < options.Concurrency)
        {
            if (current.Manual.TryDequeue(out var manual))
                Dispatch(current, manual);
            else if (current.Failures.Count == 0 && current.Retries.TryDequeue(out var retry))
                Dispatch(current, retry);
            else if (current.Failures.Count == 0 && !CapReached(current) && NextCandidate(current) is { } candidate)
                Dispatch(current, new Operation(candidate, null));
            else
                break;
        }
        current.Stop = Evaluate(current);
    }

    private PublishedKey? NextCandidate(Run current)
    {
        if (current.Report is not { } report) return null;
        var states = current.Exploration.Expansion;
        var eligible = report.Inside.Where(key =>
            states.TryGetValue(key, out var state) && state == NodeExpansion.Unexpanded && !current.Active.Contains(key)).ToList();
        if (eligible.Count == 0) return null;
        var distances = current.Exploration.HopDistances(current.Focus);
        if (current.Hops is { } hops)
            eligible.RemoveAll(key => distances.GetValueOrDefault(key, int.MaxValue) >= hops);
        if (eligible.Count == 0) return null;
        var arrival = current.Exploration.Arrival.Select((key, index) => (key, index)).ToDictionary(pair => pair.key, pair => pair.index);
        return eligible
            .OrderBy(key => distances.GetValueOrDefault(key, int.MaxValue))
            .ThenBy(key => arrival.GetValueOrDefault(key, int.MaxValue))
            .First();
    }

    private ExpansionStop Evaluate(Run current)
    {
        if (InFlight(current) > 0 || current.Manual.Count > 0 || current.Retries.Count > 0) return ExpansionStop.None;
        if (current.Failures.Count > 0) return ExpansionStop.Failed;
        var states = current.Exploration.Expansion.Values;
        if (states.All(state => state == NodeExpansion.Expanded)) return ExpansionStop.AllReachable;
        if (CapReached(current)) return ExpansionStop.CapReached;
        if (current.Hops is { } hops && WithinHopsExpanded(current, hops)) return ExpansionStop.HopLimit;
        if (current.Report is { FullyDrawn: true } report && report.Revision == current.Exploration.Revision &&
            NextCandidate(current) is null)
            return ExpansionStop.Covered;
        return ExpansionStop.None;
    }

    private static bool WithinHopsExpanded(Run current, int hops)
    {
        var distances = current.Exploration.HopDistances(current.Focus);
        return current.Exploration.Expansion.All(pair => pair.Value != NodeExpansion.Unexpanded ||
            distances.GetValueOrDefault(pair.Key, int.MaxValue) >= hops);
    }

    private void Dispatch(Run current, Operation operation)
    {
        if (!current.Active.Add(operation.Node)) return;
        current.Exploration.MarkExpanding(operation.Node);
        _ = Execute(current, operation);
    }

    private async Task Execute(Run current, Operation operation)
    {
        TraversalResult? page = null;
        Exception? problem = null;
        try
        {
            var request = current.Exploration.QueryFor(operation.Node).ToRequest(operation.Cursor);
            page = await fetch(request, current.Cancellation.Token);
        }
        catch (Exception exception)
        {
            problem = exception;
        }

        lock (gate)
        {
            if (run != current || current.Cancellation.IsCancellationRequested) return;
            current.Active.Remove(operation.Node);
            if (current.OutOfDate) return;

            if (problem is not null)
            {
                if (problem is WorkspaceApiException { Code: "staleCursor" or "invalidCursor" })
                    GoOutOfDate(current);
                else
                {
                    current.Exploration.MarkFailed(operation.Node);
                    current.Failures.Add(operation);
                }
            }
            else if (current.Exploration.Merge(operation.Node, page!) == MergeResult.SnapshotChanged)
            {
                GoOutOfDate(current);
            }
            Advance(current);
        }
        Raise(current);
    }

    private static void GoOutOfDate(Run current)
    {
        current.OutOfDate = true;
        current.Exploration.MarkOutOfDate();
        current.Cancellation.Cancel();
    }
}
