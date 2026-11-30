using System.Data;
using System.Security.Cryptography;
using System.Text;
using Npgsql;
using RuntimeKnowledge.Contracts;
using RuntimeKnowledge.Impact.Model;
using static RuntimeKnowledge.Store.WorkspaceSql;

namespace RuntimeKnowledge.Store;

public sealed record ImpactBlockKey(ImpactSnapshotIdentity Identity, string Digest, int Ordinal);

public interface IImpactBlockLeaseProvider
{
    ValueTask<IImpactBlockLease> AcquireAsync(ImpactBlockKey key, int expectedBytes,
        Func<CancellationToken, ValueTask<byte[]>> fill, CancellationToken token);
}

public sealed class ImpactSnapshotReader(Db db, IImpactBlockLeaseProvider? blocks = null)
{
    public async Task<IImpactSnapshotReader> OpenAsync(string? expectedSnapshot, CancellationToken token)
    {
        var connection = await db.OpenAsync(token);
        try
        {
            var tx = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
            try
            {
                var state = await ReadStateAsync(tx, token);
                var snapshot = state.RequireSnapshot();
                if (expectedSnapshot is not null && expectedSnapshot != snapshot)
                    throw new WorkspaceException("snapshotChanged", "The workspace snapshot changed. Start again from a new search.");
                if (await ImpactProjectionWriter.ReadDigestAsync(tx, state.Generation, snapshot, token) is null)
                    throw Unavailable();
                return new Pinned(connection, tx, new(state.Generation, snapshot, ImpactProjectionWriter.Format), blocks);
            }
            catch
            {
                await tx.DisposeAsync();
                throw;
            }
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    private static WorkspaceException Unavailable() =>
        new("impactUnavailable", "This snapshot has no impact model. Publish a new bundle.");

    private sealed class Pinned(NpgsqlConnection connection, NpgsqlTransaction tx,
        ImpactSnapshotIdentity identity, IImpactBlockLeaseProvider? blocks) : IImpactSnapshotReader
    {
        private const string RowsTable = "workspace_projection.impact_projection_rows";
        private const string Scope = "generation = $1 AND snapshot_id = $2 AND format = $3";
        public ImpactSnapshotIdentity Identity => identity;

        public async Task<ImpactRowWindow> ReadWindowAsync(ImpactRowQuery query, ImpactRowCursor? after, CancellationToken token)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(query.WindowBytes);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(query.WindowBytes, ImpactReaderLimits.WindowBytes);
            var indexedEdge = query.Kind is "assertion" or "edge";
            var endpoint = query.Order switch
            {
                ImpactRowOrder.Forward when indexedEdge => "to_order",
                ImpactRowOrder.Reverse when indexedEdge || query.Kind == "citation" => "from_order",
                ImpactRowOrder.Forward => "coalesce(to_order, ''::bytea)",
                ImpactRowOrder.Reverse => "coalesce(from_order, ''::bytea)",
                _ => "''::bytea"
            };
            var (inputOrder, batchOrder, outputOrder) = query.Order switch
            {
                ImpactRowOrder.Original => ("ordinal", "ordinal", "page.ordinal"),
                ImpactRowOrder.Key => ("key_order, ordinal", "key_order, ordinal", "page.key_order, page.ordinal"),
                _ => ($"substring({endpoint} for 192), {endpoint}, substring(key_order for 192), key_order, ordinal", "endpoint_order, key_order, ordinal",
                    "page.endpoint_order, page.key_order, page.ordinal")
            };

            List<object?> values = [identity.Generation, identity.SnapshotId, identity.Format, query.Kind];
            var conditions = new List<string>();
            AddFilter("source_id", query.SourceId);
            AddFilter("item_key", query.ItemKey);
            AddFilter("from_key", query.From);
            AddFilter("to_key", query.To);
            if (query.ItemKeys is { } itemKeys)
            {
                values.Add(itemKeys);
                conditions.Add($"item_key = ANY(${values.Count}::text[])");
                // Hashes bound the index tuple and are only used to select candidates. The full key is still compared.
                values.Add(itemKeys.Select(key => Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(key)))).ToArray());
                conditions.Add($"md5(item_key) = ANY(${values.Count}::text[])");
            }
            if (query.PageCitationsOnly)
                conditions.Add("""
                    EXISTS (
                        SELECT 1 FROM workspace_projection.impact_projection_rows AS evidence
                        WHERE evidence.generation = $1 AND evidence.snapshot_id = $2 AND evidence.format = $3
                          AND evidence.kind = 'evidence' AND evidence.source_id = item.source_id
                          AND evidence.item_key = item.from_key
                          AND md5(evidence.source_id) = md5(item.source_id)
                          AND md5(evidence.item_key) = md5(item.from_key)
                          AND evidence.from_key = 'selected-document'
                    )
                    """);
            if (after is not null)
            {
                var start = values.Count + 1;
                switch (query.Order)
                {
                    case ImpactRowOrder.Original:
                        conditions.Add($"ordinal > ${start}");
                        break;
                    case ImpactRowOrder.Key:
                        conditions.Add($"(key_order, ordinal) > (${start}, ${start + 1})");
                        values.Add(after.KeyOrder);
                        break;
                    default:
                        conditions.Add($"({endpoint}, key_order, ordinal) > (${start}, ${start + 1}, ${start + 2})");
                        values.Add(after.EndpointOrder);
                        values.Add(after.KeyOrder);
                        break;
                }
                values.Add(after.Ordinal);
            }
            var where = string.Join("", conditions.Select(condition => " AND " + condition));
            // Charge a conservative UTF-16 bound before returning text to Npgsql. Only the first row
            // can be represented by its descriptor alone, and the next key always advances past it.
            // Carry the stored text through the candidate window to avoid a second table lookup per row.
            await using var command = Command(tx, $"""
                WITH candidates AS MATERIALIZED (
                    SELECT ordinal, source_id, item_key, from_key, to_key, key_order, body, {endpoint} AS endpoint_order,
                        128::bigint + 2::bigint * (octet_length(source_id) + octet_length(item_key)
                            + coalesce(octet_length(from_key), 0) + coalesce(octet_length(to_key), 0))
                            + octet_length(key_order) + octet_length({endpoint}) AS descriptor,
                        2::bigint * octet_length(body) AS payload
                    FROM {RowsTable} AS item
                    WHERE {Scope} AND kind = $4 {where}
                    ORDER BY {inputOrder}
                    LIMIT {ImpactReaderLimits.WindowRows + 1}
                ), ranked AS (
                    SELECT *, row_number() OVER batch AS position,
                        sum(descriptor + payload) OVER batch AS used
                    FROM candidates
                    WINDOW batch AS (ORDER BY {batchOrder} ROWS UNBOUNDED PRECEDING)
                )
                SELECT page.ordinal, page.source_id, page.item_key, page.from_key, page.to_key,
                    page.key_order, page.endpoint_order,
                    CASE WHEN page.used <= {query.WindowBytes} THEN page.body END,
                    CASE WHEN page.used <= {query.WindowBytes} THEN page.descriptor + page.payload ELSE page.descriptor END,
                    page.position < (SELECT count(*) FROM candidates)
                FROM ranked AS page
                WHERE page.position <= {ImpactReaderLimits.WindowRows} AND
                    (page.used <= {query.WindowBytes} OR page.position = 1)
                ORDER BY {outputOrder}
                """, values.ToArray());
            await using var result = await command.ExecuteReaderAsync(CommandBehavior.SequentialAccess, token);
            List<ImpactRow> rows = [];
            var decoded = 0;
            ImpactRowCursor? next = null;
            while (await result.ReadAsync(token))
            {
                var ordinal = result.GetInt64(0);
                var source = result.GetString(1);
                var key = result.GetString(2);
                var from = result.IsDBNull(3) ? null : result.GetString(3);
                var to = result.IsDBNull(4) ? null : result.GetString(4);
                var keyOrder = result.GetFieldValue<byte[]>(5);
                var endpointOrder = result.GetFieldValue<byte[]>(6);
                var body = await result.IsDBNullAsync(7, token) ? null : await result.GetFieldValueAsync<string>(7, token);
                decoded += checked((int)result.GetInt64(8));
                if (decoded > query.WindowBytes)
                    throw new WorkspaceException("impactTooLarge", "An impact key exceeds the reader window.");
                rows.Add(new(ordinal, source, key, from, to, body));
                next = result.GetBoolean(9) ? new(ordinal, keyOrder, endpointOrder) : null;
            }
            return new(rows, next, decoded);

            void AddFilter(string column, string? value)
            {
                if (value is null) return;
                values.Add(value);
                conditions.Add($"{column} = ${values.Count} AND md5({column}) = md5(${values.Count})");
            }
        }

        public async Task<T> ReadLargeRowAsync<T>(long ordinal, Func<TextReader, CancellationToken, Task<T>> consume,
            CancellationToken token)
        {
            await using var command = Command(tx, $"""
                SELECT body FROM {RowsTable} WHERE {Scope} AND ordinal = $4
                """, identity.Generation, identity.SnapshotId, identity.Format, ordinal);
            await using var row = await command.ExecuteReaderAsync(CommandBehavior.SequentialAccess | CommandBehavior.SingleRow, token);
            if (!await row.ReadAsync(token)) throw Unavailable();
            using var text = row.GetTextReader(0);
            return await consume(text, token);
        }

        public async ValueTask<IImpactBlockLease> ReadBlockAsync(string digest, long fileBytes, int ordinal,
            CancellationToken token)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(ordinal);
            var remaining = fileBytes - (long)ordinal * ImpactReaderLimits.BlockBytes;
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(remaining);
            var length = (int)Math.Min(ImpactReaderLimits.BlockBytes, remaining);
            return blocks is null
                ? new OwnedBlock(await LoadAsync(token))
                : await blocks.AcquireAsync(new(identity, digest, ordinal), length, LoadAsync, token);

            async ValueTask<byte[]> LoadAsync(CancellationToken fillToken)
            {
                await using var command = Command(tx, $"""
                    SELECT content FROM workspace_projection.impact_projection_blocks
                    WHERE {Scope} AND object_sha256 = $4 AND ordinal = $5 AND octet_length(content) = $6
                    """, identity.Generation, identity.SnapshotId, identity.Format, digest, ordinal, length);
                await using var result = await command.ExecuteReaderAsync(CommandBehavior.SequentialAccess | CommandBehavior.SingleRow, fillToken);
                if (!await result.ReadAsync(fillToken)) throw Unavailable();
                return await result.GetFieldValueAsync<byte[]>(0, fillToken);
            }
        }

        public async ValueTask DisposeAsync()
        {
            try { await tx.DisposeAsync(); }
            finally { await connection.DisposeAsync(); }
        }

        private sealed class OwnedBlock(byte[] content) : IImpactBlockLease
        {
            private byte[]? _content = content;
            public ReadOnlyMemory<byte> Content => _content ?? throw new ObjectDisposedException(nameof(OwnedBlock));
            public void Dispose() => _content = null;
        }
    }
}
