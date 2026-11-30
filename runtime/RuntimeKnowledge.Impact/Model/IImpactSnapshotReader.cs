namespace RuntimeKnowledge.Impact.Model;

public sealed record ImpactSnapshotIdentity(Guid Generation, string SnapshotId, short Format);

public static class ImpactReaderLimits
{
    public const int BlockBytes = 256 * 1024;
    public const int WindowBytes = 1024 * 1024;
    public const int RequestBufferBytes = 16 * 1024 * 1024;
    public const int WindowRows = 1024;
}

public enum ImpactRowOrder { Original, Key, Forward, Reverse }

public sealed record ImpactRowQuery(string Kind, string? SourceId = null, string? ItemKey = null,
    string? From = null, string? To = null, ImpactRowOrder Order = ImpactRowOrder.Original,
    string[]? ItemKeys = null, bool PageCitationsOnly = false, int WindowBytes = ImpactReaderLimits.WindowBytes);

public sealed record ImpactRowCursor(long Ordinal, byte[] KeyOrder, byte[] EndpointOrder);

/// <summary>A null body marks a single oversized row. Read it sequentially using its ordinal.</summary>
public sealed record ImpactRow(long Ordinal, string SourceId, string ItemKey, string? From, string? To, string? Body);

public sealed record ImpactRowWindow(IReadOnlyList<ImpactRow> Rows, ImpactRowCursor? Next, int DecodedBytes);

public interface IImpactBlockLease : IDisposable
{
    ReadOnlyMemory<byte> Content { get; }
    int DecodedBytes => Content.Length;
}

/// <summary>Reads one immutable view of the impact data for the lifetime of a calculation.</summary>
public interface IImpactSnapshotReader : IAsyncDisposable
{
    ImpactSnapshotIdentity Identity { get; }
    Task<ImpactRowWindow> ReadWindowAsync(ImpactRowQuery query, ImpactRowCursor? after, CancellationToken token);
    Task<T> ReadLargeRowAsync<T>(long ordinal, Func<TextReader, CancellationToken, Task<T>> consume, CancellationToken token);
    ValueTask<IImpactBlockLease> ReadBlockAsync(string digest, long fileBytes, int ordinal, CancellationToken token);
}
