using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Npgsql;
using RuntimeKnowledge.Contracts;
using RuntimeKnowledge.Impact;
using RuntimeKnowledge.Impact.Json;
using RuntimeKnowledge.Impact.Model;
using static RuntimeKnowledge.Store.WorkspaceSql;

namespace RuntimeKnowledge.Store;

internal sealed class PreparedImpactProjection(string snapshotId, BundleManifest manifest, string spoolPath, string digest)
    : IAsyncDisposable
{
    public string SnapshotId { get; } = snapshotId;
    public IReadOnlyList<SourceRevision> SourceRevisions => manifest.Sources;
    internal IEnumerable<BundleFile> ContentFiles => manifest.Files.Where(file => file.Role is "graphEvidence" or "inspectedSource");
    internal string SpoolPath { get; } = spoolPath;
    internal string RowsPath => Path.Combine(SpoolPath, "rows.jsonl");
    public string Digest { get; } = digest;

    public ValueTask DisposeAsync()
    {
        if (Directory.Exists(SpoolPath)) Directory.Delete(SpoolPath, recursive: true);
        return ValueTask.CompletedTask;
    }
}

internal sealed class ImpactProjectionWriter(IBundleObjects objects)
{
    internal const short Format = 2;
    internal const int BlockBytes = ImpactReaderLimits.BlockBytes;
    private readonly BundleReader _reader = new(objects);

    internal async Task<PreparedImpactProjection?> PrepareAsync(string manifestId, CancellationToken token)
    {
        var directory = Directory.CreateTempSubdirectory("workspace-impact-");
        var keep = false;
        try
        {
            var manifest = await _reader.SpoolImpactAsync(manifestId, directory.FullName, token);
            var input = manifest.Files.Where(file => file.Role == "impactInput").ToArray();
            if (input.Length == 0) return null;
            if (input is not [{ SourceId: "division-core", Path: "impact-input.json" }])
                throw new ImpactException("expected one division-core impact input");
            var rowsPath = Path.Combine(directory.FullName, "rows.jsonl");
            using (var rows = new StreamWriter(rowsPath, false, new UTF8Encoding(false)) { NewLine = "\n" })
                WriteProjection(rows, manifest, directory.FullName, input[0].Sha256, token);
            await using var stream = File.OpenRead(rowsPath);
            var digest = Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, token));
            keep = true;
            return new PreparedImpactProjection(manifestId, manifest, directory.FullName, digest);
        }
        catch (Exception error) when (error is JsonException or ImpactException or InvalidOperationException or
            KeyNotFoundException or FormatException or OverflowException)
        {
            throw new WorkspaceException("invalidBundle", "Impact projection input is invalid.", error);
        }
        finally
        {
            if (!keep) directory.Delete(recursive: true);
        }
    }

    internal async Task<bool> PublishAsync(NpgsqlTransaction tx, Guid generation, PreparedImpactProjection prepared,
        CancellationToken token)
    {
        // Only competing publications of this exact generation/snapshot need to serialize.
        if (await ScalarAsync(tx, """
            SELECT 1 FROM workspace_projection.snapshots
            WHERE generation = $1 AND snapshot_id = $2 FOR NO KEY UPDATE
            """, token, generation, prepared.SnapshotId) is null)
            throw new WorkspaceException("snapshotNotStaged", "Stage this snapshot before publishing its impact projection.");
        if (await ReadDigestAsync(tx, generation, prepared.SnapshotId, token) is { } current)
        {
            if (current != prepared.Digest)
                throw new WorkspaceException("invalidBundle", "Existing impact projection digest differs from verified input.");
            return false;
        }

        await CopyRowsAsync(tx.Connection!, generation, prepared, token);
        await CopyBlocksAsync(tx.Connection!, generation, prepared, token);
        await ExecuteAsync(tx, """
            INSERT INTO workspace_projection.impact_projection_ready (generation, snapshot_id, format, projection_digest)
            VALUES ($1, $2, $3, $4)
            """, token, generation, prepared.SnapshotId, Format, prepared.Digest);
        return true;
    }

    internal static async Task<string?> ReadDigestAsync(NpgsqlTransaction tx, Guid generation, string snapshotId, CancellationToken token) =>
        (string?)await ScalarAsync(tx, """
            SELECT projection_digest FROM workspace_projection.impact_projection_ready
            WHERE generation = $1 AND snapshot_id = $2 AND format = $3
            """, token, generation, snapshotId, Format);

    private static void WriteProjection(StreamWriter rows, BundleManifest manifest, string spool, string inputDigest,
        CancellationToken token)
    {
        var revisions = manifest.Sources.ToDictionary(source => source.Id, StringComparer.Ordinal);
        var seenSources = new HashSet<string>(StringComparer.Ordinal);
        foreach (var revision in manifest.Sources)
            Append(new("revision", revision.Id, revision.Id, Json(revision)));

        int? version = null;
        JsonElement snapshot = default;
        JsonElement master = default;
        long conceptSequence = 0;
        using var input = File.OpenRead(Path.Combine(spool, inputDigest));
        var reader = new ImpactInputStream(input, token);
        reader.Object(member =>
        {
            switch (member)
            {
                case "schemaVersion": version = reader.Value().GetInt32(); break;
                case "snapshotId": snapshot = reader.Value(); break;
                case "masterList": master = reader.Value(); break;
                case "sources":
                    reader.Expect(JsonTokenType.StartArray);
                    while (reader.Peek() != JsonTokenType.EndArray) ReadSource();
                    reader.Expect(JsonTokenType.EndArray);
                    break;
                case "catalog":
                    reader.Object(name =>
                    {
                        if (name == "concepts") reader.Array(item =>
                        {
                            var source = Required(item, "source");
                            var iri = Required(item, "iri");
                            Append(new("concept", source, iri, item.GetRawText()));
                            var definition = item.TryGetProperty("definition", out var value) ? value.GetString() : null;
                            foreach (var lead in LeadRows("lead-concept", source, iri, Required(item, "label"), definition, conceptSequence++))
                                Append(lead);
                        });
                        else reader.Skip();
                    });
                    break;
                case "reviewedLinks":
                    reader.Array(item =>
                    {
                        var local = Required(item, "local");
                        Append(new("link", Required(item, "source"), local, item.GetRawText(), local, Required(item, "shared")));
                    });
                    break;
                case "registry": ReadRegistry(); break;
                default: reader.Skip(); break;
            }
        });
        if (reader.Peek() != JsonTokenType.None || version != 1 || snapshot.ValueKind != JsonValueKind.Object ||
            Required(snapshot, "catalogCommit") != manifest.DivisionCommit)
            throw new ImpactException("invalid impact snapshot identity");
        if (snapshot.TryGetProperty("sources", out var pins))
            foreach (var pin in pins.EnumerateArray())
                RequireRevision(Required(pin, "id"), Required(pin, "commit"));
        Append(new("snapshot", "", "", snapshot.GetRawText()));

        if (master.ValueKind == JsonValueKind.Object)
        {
            var file = manifest.Files.SingleOrDefault(file => file.Role == "relationshipMasterList" &&
                file.SourceId == "division-core" && file.Path == MasterList.Path)
                ?? throw new ImpactException("invalid impact bundle: master list digest");
            var rules = MasterList.ReadVerified(JsonNode.Parse(master.GetRawText())!.AsObject(),
                File.ReadAllBytes(Path.Combine(spool, file.Sha256)));
            Append(new("master", "", "", master.GetRawText()));
            foreach (var (iri, direction) in rules.Directions)
                Append(new("direction", "", iri, Json(direction)));
            foreach (var (key, rule) in rules.Rules)
                Append(new("relationship", "", key, rule.ToJson().ToJsonString()));
            foreach (var (name, iri) in rules.Names)
                Append(new("relationship-name", "", name, Json(iri)));
        }

        foreach (var file in manifest.Files.Where(file => file.Role is "graphEvidence" or "inspectedSource"))
        {
            token.ThrowIfCancellationRequested();
            using var content = File.OpenRead(Path.Combine(spool, file.Sha256));
            var description = file.Role == "graphEvidence" ? EvidenceText.Describe(content, file.Path, token) : null;
            Append(new(file.Role, file.SourceId, file.Path, Json(new { file.Sha256, file.Bytes, description })));
        }

        void Append(ProjectionRow row) => rows.WriteLine(Json(row));

        void RequireRevision(string id, string commit)
        {
            if (!revisions.TryGetValue(id, out var revision) || revision.Commit != commit)
                throw new ImpactException("impact source revision differs from the manifest");
        }

        void ReadSource()
        {
            string? id = null, commit = null;
            var metadata = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            var sourceRows = Path.Combine(spool, "source-rows.jsonl");
            long nodeSequence = 0;
            using (var source = new StreamWriter(sourceRows, false, new UTF8Encoding(false)) { NewLine = "\n" })
                reader.Object(member =>
                {
                    switch (member)
                    {
                        case "id": id = reader.Value().GetString(); break;
                        case "commit": commit = reader.Value().GetString(); break;
                        case "evidenceSelectors": metadata[member] = reader.Value(); break;
                        case "relationshipNamespace" or "relationshipDeclaration": metadata[member] = reader.Value(); break;
                        case "graph":
                            reader.Object(name =>
                            {
                                switch (name)
                                {
                                    case "status" or "reason" or "schemaVersion": metadata[name] = reader.Value(); break;
                                    case "nodes": reader.Array(item => NodeRows(source, item, nodeSequence++)); break;
                                    case "assertions": reader.Array(item => AssertionRows(source, item)); break;
                                    case "evidence":
                                        reader.Array(item => Write(source, new("evidence", "", Required(item, "iri"), item.GetRawText(),
                                            item.TryGetProperty("role", out var role) ? role.GetString() : null)));
                                        break;
                                    case "coverage":
                                        reader.Array(item => Write(source, new("coverage", "", "", item.GetRawText())));
                                        break;
                                    default: reader.Skip(); break;
                                }
                            });
                            break;
                        default: reader.Skip(); break;
                    }
                });
            if (id is null || commit is null || !seenSources.Add(id))
                throw new ImpactException("missing or repeated impact source revision");
            RequireRevision(id, commit);
            if (!metadata.TryGetValue("status", out var status) || status.GetString() != revisions[id].GraphStatus)
                throw new ImpactException("impact source availability differs from the manifest");
            metadata["commit"] = JsonSerializer.SerializeToElement(commit);
            Append(new("source", id, id, Json(metadata)));
            foreach (var line in File.ReadLines(sourceRows))
            {
                token.ThrowIfCancellationRequested();
                Append(ReadJson<ProjectionRow>(line) with { Source = id });
            }
            File.Delete(sourceRows);
        }

        void ReadRegistry()
        {
            if (reader.Peek() == JsonTokenType.Null) { reader.Expect(JsonTokenType.Null); return; }
            var metadata = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            reader.Object(member =>
            {
                switch (member)
                {
                    case "mappings":
                        reader.Array(item =>
                        {
                            var parent = item.TryGetProperty("parent", out var value) && value.ValueKind == JsonValueKind.Object;
                            Append(new("mapping", Required(item, "sourceId"), Required(item, "nodeIri"), item.GetRawText(),
                                parent ? Required(value, "nodeIri") : null, parent ? Required(value, "sourceId") : null));
                        });
                        break;
                    case "bindings":
                        reader.Array(item => Append(new("binding", Required(item, "fromSourceId"), Required(item, "externalNodeIri"),
                            item.GetRawText(), Required(item, "externalNodeIri"), Required(item, "targetNodeIri"))));
                        break;
                    case "gaps": reader.Array(item => Append(new("registry-gap", "", "", item.GetRawText()))); break;
                    case "commit" or "mappingSha256" or "bindingSha256": metadata[member] = reader.Value(); break;
                    default: reader.Skip(); break;
                }
            });
            Append(new("registry", "", "", Json(metadata)));
        }
    }

    private static void NodeRows(StreamWriter rows, JsonElement item, long sequence)
    {
        var iri = Required(item, "iri");
        Write(rows, new("node", "", iri, item.GetRawText()));
        foreach (var lead in LeadRows("lead-node", "", iri, Required(item, "label"), null, sequence))
            Write(rows, lead);
        if (item.TryGetProperty("denotes", out var term) && term.GetString() is { } denoted)
            Write(rows, new("term", "", iri, "null", denoted, iri));
        Citations(rows, item, iri, null);
    }

    private static IEnumerable<ProjectionRow> LeadRows(string kind, string source, string iri, string label, string? definition,
        long sequence)
    {
        var body = Json(new { label, definition });
        var parts = ImpactLeadText.NeedsParts(body) ? sequence.ToString(CultureInfo.InvariantCulture) : null;
        yield return new(kind, source, iri, body, parts);
        if (parts is null) yield break;
        foreach (var part in ImpactLeadText.Parts(label, definition))
            yield return new(kind + "-text", source, iri, Json(part), parts);
    }

    private static void AssertionRows(StreamWriter rows, JsonElement item)
    {
        var subject = Required(item, "subject");
        var target = Required(item, "object");
        var iri = Required(item, "iri");
        Write(rows, new("assertion", "", iri, item.GetRawText(), subject, target));
        Write(rows, new("edge", "", iri, Json(new
        {
            iri, subject, @object = target, relationship = Required(item, "relationship"), basis = Required(item, "basis"),
            evidenceIris = item.GetProperty("evidenceIris")
        }), subject, target));
        Citations(rows, item, subject, target == subject ? null : target);
    }

    private static void Citations(StreamWriter rows, JsonElement item, string owner, string? other)
    {
        if (!item.TryGetProperty("evidenceIris", out var evidence) || evidence.ValueKind != JsonValueKind.Array) return;
        foreach (var iri in evidence.EnumerateArray())
        {
            var key = iri.GetString();
            if (key is null) continue;
            Write(rows, new("citation", "", owner, "null", key));
            if (other is not null) Write(rows, new("citation", "", other, "null", key));
        }
    }

    private static void Write(StreamWriter rows, ProjectionRow row) => rows.WriteLine(Json(row));

    private static string Required(JsonElement item, string property) =>
        item.GetProperty(property).GetString() ?? throw new ImpactException($"missing impact {property}");

    // PostgreSQL byte comparison over big-endian UTF-16 code units implements StringComparer.Ordinal,
    // including the order of supplementary characters against BMP characters.
    internal static byte[] OrdinalKey(string value)
    {
        var key = new byte[value.Length * 2];
        for (var index = 0; index < value.Length; index++)
            BinaryPrimitives.WriteUInt16BigEndian(key.AsSpan(index * 2, 2), value[index]);
        return key;
    }

    internal static string TargetKey(string sourceId, string nodeIri) =>
        EcmaJson.Stringify(new JsonObject { ["sourceId"] = sourceId, ["nodeIri"] = nodeIri });

    private static async Task CopyRowsAsync(NpgsqlConnection connection, Guid generation,
        PreparedImpactProjection prepared, CancellationToken token)
    {
        await using var copy = await connection.BeginBinaryImportAsync("""
            COPY workspace_projection.impact_projection_rows
            (generation, snapshot_id, format, ordinal, kind, source_id, item_key, key_order, from_key, to_key, from_order, to_order, body)
            FROM STDIN (FORMAT BINARY)
            """, token);
        using var rows = File.OpenText(prepared.RowsPath);
        long ordinal = 0;
        while (await rows.ReadLineAsync(token) is { } line)
        {
            var row = ReadJson<ProjectionRow>(line);
            await copy.StartRowAsync(token);
            await copy.WriteAsync(generation, token);
            await copy.WriteAsync(prepared.SnapshotId, token);
            await copy.WriteAsync(Format, token);
            await copy.WriteAsync(ordinal++, token);
            await copy.WriteAsync(row.Kind, token);
            await copy.WriteAsync(row.Source, token);
            await copy.WriteAsync(row.Key, token);
            await copy.WriteAsync(OrdinalKey(row.Key), token);
            await copy.WriteAsync(row.From, token);
            await copy.WriteAsync(row.To, token);
            await copy.WriteAsync(row.From is { } from ? OrdinalKey(TargetKey(row.Source, from)) : null, token);
            await copy.WriteAsync(row.To is { } to ? OrdinalKey(TargetKey(row.Source, to)) : null, token);
            await copy.WriteAsync(row.Body, token);
        }
        await copy.CompleteAsync(token);
    }

    private static async Task CopyBlocksAsync(NpgsqlConnection connection, Guid generation,
        PreparedImpactProjection prepared, CancellationToken token)
    {
        await using var copy = await connection.BeginBinaryImportAsync("""
            COPY workspace_projection.impact_projection_blocks (generation, snapshot_id, format, object_sha256, ordinal, content)
            FROM STDIN (FORMAT BINARY)
            """, token);
        var buffer = new byte[BlockBytes];
        foreach (var file in prepared.ContentFiles.DistinctBy(file => file.Sha256))
        {
            await using var stream = File.OpenRead(Path.Combine(prepared.SpoolPath, file.Sha256));
            for (var ordinal = 0; ; ordinal++)
            {
                var read = await stream.ReadAtLeastAsync(buffer, buffer.Length, false, token);
                if (read == 0) break;
                await copy.StartRowAsync(token);
                await copy.WriteAsync(generation, token);
                await copy.WriteAsync(prepared.SnapshotId, token);
                await copy.WriteAsync(Format, token);
                await copy.WriteAsync(file.Sha256, token);
                await copy.WriteAsync(ordinal, token);
                await copy.WriteAsync(buffer.AsMemory(0, read), token);
            }
        }
        await copy.CompleteAsync(token);
    }

    private sealed record ProjectionRow(string Kind, string Source, string Key, string Body, string? From = null, string? To = null);
}
