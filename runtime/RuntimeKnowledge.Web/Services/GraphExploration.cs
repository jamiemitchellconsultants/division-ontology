using RuntimeKnowledge.Contracts;

namespace RuntimeKnowledge.Web.Services;

public sealed record GraphQuery(PublishedKey Focus, string Direction)
{
    public TraversalRequest ToRequest(string? cursor = null) =>
        new(Focus, Direction, MaxDepth: 1, IncludeUnavailable: false, Cursor: cursor);
}

public sealed record GraphEdge(string Id, TraversalStep Step);

public enum NodeExpansion { Unexpanded, Expanding, Expanded, Busy, Failed }

public enum MergeResult { Merged, SnapshotChanged, Ignored }

public sealed class GraphExploration(PublishedKey entry, string direction, long generation)
{
    private readonly Dictionary<PublishedKey, TraversalEntity> nodes = [];
    private readonly List<PublishedKey> arrival = [entry];
    private readonly Dictionary<PublishedKey, NodeExpansion> expansion = new() { [entry] = NodeExpansion.Unexpanded };
    private readonly Dictionary<PublishedKey, string> busyCursors = [];
    private readonly HashSet<PublishedKey> truncated = [];
    private readonly List<GraphEdge> edges = [];
    private readonly HashSet<string> edgeIds = new(StringComparer.Ordinal);
    private readonly List<PublishedKey> changes = [];
    private List<CoverageGap> gaps = [];

    public PublishedKey Entry { get; } = entry;
    public string Direction { get; } = direction;
    public long Generation { get; } = generation;
    public long Revision { get; private set; }
    public string? SnapshotId { get; private set; }
    public bool OutOfDate { get; private set; }

    public IReadOnlyDictionary<PublishedKey, TraversalEntity> Nodes => nodes;
    public IReadOnlyList<PublishedKey> Arrival => arrival;
    public IReadOnlyList<GraphEdge> Edges => edges;
    // Keys whose entity or expansion state changed, oldest first, so a reader can catch up from where it left off.
    public IReadOnlyList<PublishedKey> Changes => changes;
    public IReadOnlyDictionary<PublishedKey, NodeExpansion> Expansion => expansion;
    public IReadOnlyDictionary<PublishedKey, string> BusyCursors => busyCursors;
    public IReadOnlyCollection<PublishedKey> TruncatedNodes => truncated;
    public IReadOnlyList<CoverageGap> Gaps => gaps;
    public IReadOnlyList<CoverageGap> RelevantGaps { get; private set; } = [];
    public IReadOnlyList<CoverageGap> OtherGaps { get; private set; } = [];

    public GraphQuery QueryFor(PublishedKey focus) => new(focus, Direction);

    public MergeResult Merge(PublishedKey expanded, TraversalResult page)
    {
        if (!expansion.ContainsKey(expanded))
            return MergeResult.Ignored;
        if (SnapshotId is not null && page.SnapshotId != SnapshotId)
            return MergeResult.SnapshotChanged;
        SnapshotId ??= page.SnapshotId;

        foreach (var entity in page.Entities)
            AddEntity(entity);

        foreach (var path in page.Paths)
            AddEdge(path.Steps.Single());

        gaps = gaps.Concat(page.Gaps).Distinct().ToList();
        ScopeGaps();

        if (page.Truncated)
            truncated.Add(expanded);
        else
            truncated.Remove(expanded);

        if (page.NextCursor is { } cursor)
        {
            busyCursors[expanded] = cursor;
            expansion[expanded] = NodeExpansion.Busy;
        }
        else
        {
            busyCursors.Remove(expanded);
            expansion[expanded] = NodeExpansion.Expanded;
        }
        changes.Add(expanded);
        Revision++;
        return MergeResult.Merged;
    }

    /// <summary>Adds one page of an opened arrangement: its entities arrive unexpanded and its relationships are edges with
    /// the same ids as a traversal's, so automatic expansion later merges into the same nodes and edges.</summary>
    public MergeResult MergeSaved(ArrangementOpenPage page)
    {
        if (SnapshotId is not null && page.SnapshotId != SnapshotId)
            return MergeResult.SnapshotChanged;
        SnapshotId ??= page.SnapshotId;

        foreach (var entity in page.Entities)
            AddEntity(entity);

        foreach (var step in page.Relationships)
            AddEdge(step);

        Revision++;
        return MergeResult.Merged;
    }

    public void MarkExpanding(PublishedKey node) => Mark(node, NodeExpansion.Expanding);

    public void MarkFailed(PublishedKey node) => Mark(node, NodeExpansion.Failed);

    public void MarkOutOfDate()
    {
        OutOfDate = true;
        Revision++;
    }

    public IReadOnlyDictionary<PublishedKey, int> HopDistances(PublishedKey focus)
    {
        var adjacency = new Dictionary<PublishedKey, List<PublishedKey>>();
        foreach (var edge in edges)
        {
            Link(edge.Step.From, edge.Step.To);
            Link(edge.Step.To, edge.Step.From);
        }
        var distances = new Dictionary<PublishedKey, int> { [focus] = 0 };
        var queue = new Queue<PublishedKey>([focus]);
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (!adjacency.TryGetValue(current, out var neighbours))
                continue;
            foreach (var neighbour in neighbours)
                if (distances.TryAdd(neighbour, distances[current] + 1))
                    queue.Enqueue(neighbour);
        }
        return distances;

        void Link(PublishedKey from, PublishedKey to)
        {
            if (!adjacency.TryGetValue(from, out var list))
                adjacency[from] = list = [];
            list.Add(to);
        }
    }

    public IEnumerable<GraphEdge> DirectEdges(PublishedKey focus) =>
        edges.Where(edge => edge.Step.From == focus || edge.Step.To == focus);

    private void AddEntity(TraversalEntity entity)
    {
        if (expansion.TryAdd(entity.Key, NodeExpansion.Unexpanded))
            arrival.Add(entity.Key);
        nodes[entity.Key] = entity;
        changes.Add(entity.Key);
    }

    private void AddEdge(TraversalStep step)
    {
        var id = step.RuntimeId is { } runtimeId ? $"r:{runtimeId:D}" : $"p:{WorkspaceLinks.Encode(step.Key!)}";
        if (edgeIds.Add(id))
            edges.Add(new GraphEdge(id, step));
    }

    private void Mark(PublishedKey node, NodeExpansion state)
    {
        if (!expansion.ContainsKey(node))
            return;
        expansion[node] = state;
        changes.Add(node);
        Revision++;
    }

    private void ScopeGaps()
    {
        var keys = nodes.Keys.Append(Entry).ToList();
        var sources = keys.Select(key => key.SourceId).ToHashSet(StringComparer.Ordinal);
        var identifiers = keys.Select(key => key.Identifier).ToHashSet(StringComparer.Ordinal);
        var relevant = new List<CoverageGap>();
        var other = new List<CoverageGap>();
        foreach (var gap in gaps)
        {
            if (gap.SourceId is { } source && sources.Contains(source) &&
                (gap.NodeIri is null || identifiers.Contains(gap.NodeIri)))
                relevant.Add(gap);
            else
                other.Add(gap);
        }
        RelevantGaps = relevant.AsReadOnly();
        OtherGaps = other.AsReadOnly();
    }
}
