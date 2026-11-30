using System.Text;

namespace RuntimeKnowledge.Impact.Engine;

internal sealed class ImpactSpillBudget(long limit = 128L * 1024 * 1024, int bufferBytes = 1024 * 1024) : IDisposable
{
    private DirectoryInfo? _directory;
    private long _bytes;

    public int BufferBytes { get; } = bufferBytes;
    public long PeakBytes { get; private set; }
    public IReadOnlyList<string> RemainingFiles => _directory is null ? [] : Directory.GetFiles(_directory.FullName);

    public string Reserve(long bytes)
    {
        if (bytes > limit - _bytes) throw new ImpactException("Impact diagnostics exceed the request spill capacity.");
        _directory ??= Directory.CreateTempSubdirectory("workspace-impact-read-");
        _bytes += bytes;
        PeakBytes = Math.Max(_bytes, PeakBytes);
        ImpactReadMeasurement.ObserveSpill(_bytes);
        return Path.Combine(_directory.FullName, Path.GetRandomFileName());
    }

    public void Remove(string path, long bytes)
    {
        File.Delete(path);
        _bytes -= bytes;
    }

    public void Dispose()
    {
        if (_directory is { Exists: true }) _directory.Delete(recursive: true);
        _directory = null;
    }
}

/// <summary>Reduces repeated ordinal facts through sorted runs. Disk space is charged to the request.</summary>
internal sealed class ImpactDiagnosticReducer(ImpactSpillBudget spill) : IDisposable
{
    private readonly SortedSet<string> _pending = new(StringComparer.Ordinal);
    private readonly List<(string Path, long Bytes)> _runs = [];
    private int _bytes;

    public void Add(string fact, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (_pending.Add(fact))
            _bytes += checked(80 + fact.Length * sizeof(char));
        if (_bytes >= spill.BufferBytes) Flush(token);
    }

    public IEnumerable<string> Read(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (_runs.Count == 0)
        {
            foreach (var fact in _pending)
            {
                token.ThrowIfCancellationRequested();
                yield return fact;
            }
            yield break;
        }

        Flush(token);
        var readers = new List<StreamReader>();
        var heads = new PriorityQueue<StreamReader, string>(StringComparer.Ordinal);
        try
        {
            foreach (var run in _runs)
            {
                token.ThrowIfCancellationRequested();
                var reader = File.OpenText(run.Path);
                readers.Add(reader);
                Advance(reader);
            }
            string? previous = null;
            while (heads.TryDequeue(out var reader, out var fact))
            {
                token.ThrowIfCancellationRequested();
                if (fact != previous) yield return fact;
                previous = fact;
                Advance(reader);
            }
        }
        finally
        {
            foreach (var reader in readers) reader.Dispose();
        }

        void Advance(StreamReader reader)
        {
            if (reader.ReadLine() is { } next) heads.Enqueue(reader, next);
        }
    }

    private void Flush(CancellationToken token)
    {
        if (_pending.Count == 0) return;
        var length = _pending.Sum(fact => (long)Encoding.UTF8.GetByteCount(fact) + 1);
        var path = spill.Reserve(length);
        _runs.Add((path, length));
        using var writer = new StreamWriter(path, false, new UTF8Encoding(false)) { NewLine = "\n" };
        foreach (var fact in _pending)
        {
            token.ThrowIfCancellationRequested();
            writer.WriteLine(fact);
        }
        _pending.Clear();
        _bytes = 0;
    }

    public void Dispose()
    {
        foreach (var (path, bytes) in _runs) spill.Remove(path, bytes);
        _runs.Clear();
    }
}
