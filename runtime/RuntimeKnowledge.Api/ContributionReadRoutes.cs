using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.WebUtilities;
using Npgsql;
using RuntimeKnowledge.Contracts;
using RuntimeKnowledge.Store;
using static RuntimeKnowledge.Store.WorkspaceSql;

namespace RuntimeKnowledge.Api;

internal static class ContributionReadRoutes
{
    private const int PageSize = 50;
    private const int CursorVersion = 1;
    private const int MaxTokenLength = 32768;
    internal static readonly JsonSerializerOptions WireOptions = new(new Microsoft.AspNetCore.Http.Json.JsonOptions().SerializerOptions)
    {
        Converters = { new InlineContributionConverter() }
    };

    internal static Task<IResult> EntityAsync(EntityDetailRequest request, Db db, HttpContext context,
        CancellationToken token) => WithReadViewAsync(db, token, async (tx, state, head) =>
    {
        var detail = await GraphQueries.EntityDetailAsync(tx, state, request.Key, token);
        WorkspaceLinks.Append(context, WorkspaceLinks.EntityDetail);
        var owner = await ReadOwnerAsync(tx, state, head, "annotations", detail.Entity.Key, Guid.Empty, token);
        return await WritePageAsync(tx, detail with { AnnotationPage = owner.Page }, [owner], context, "detail", token);
    });

    internal static Task<IResult> RelationshipAsync(RelationshipDetailRequest request, Db db, HttpContext context,
        CancellationToken token) => WithReadViewAsync(db, token, async (tx, state, head) =>
    {
        var detail = await GraphQueries.RelationshipDetailAsync(tx, state, request, token);
        WorkspaceLinks.Append(context, WorkspaceLinks.RelationshipDetail);
        if (detail.Relationship.Key is not { } key)
        {
            ContributionResponseBudget.PrepareHeaders(context);
            return BoundedJson(JsonSerializer.SerializeToUtf8Bytes(detail, WireOptions), context, "detail");
        }
        var owner = await ReadOwnerAsync(tx, state, head, "codifications", key, Guid.Empty, token);
        detail = detail with { Relationship = detail.Relationship with { CodificationPage = owner.Page } };
        return await WritePageAsync(tx, detail, [owner], context, "detail", token);
    });

    internal static Task<IResult> TraverseAsync(TraversalRequest request, Db db, HttpContext context,
        CancellationToken token) => WithReadViewAsync(db, token, async (tx, state, head) =>
    {
        var traversal = await GraphQueries.TraverseAsync(tx, state, head, request, token);
        WorkspaceLinks.Append(context, WorkspaceLinks.Traverse);
        if (traversal.NextCursor is not null) WorkspaceLinks.Append(context, WorkspaceLinks.TraverseNext);
        var owners = new List<OwnerPage>();
        var entities = new List<TraversalEntity>();
        foreach (var entity in traversal.Entities)
        {
            var owner = await ReadOwnerAsync(tx, state, head, "annotations", entity.Key, Guid.Empty, token);
            owners.Add(owner);
            entities.Add(entity with { AnnotationPage = owner.Page });
        }
        var codifications = new List<TraversalCodification>();
        foreach (var key in traversal.Paths.SelectMany(path => path.Steps).Select(step => step.Key).OfType<PublishedKey>().Distinct())
        {
            var owner = await ReadOwnerAsync(tx, state, head, "codifications", key, Guid.Empty, token);
            owners.Add(owner);
            codifications.Add(new TraversalCodification(key, owner.Page));
        }
        return await WritePageAsync(tx, traversal with { Entities = entities, Codifications = codifications },
            owners, context, "traversal", token);
    });

    internal static Task<IResult> CollectionAsync(ContributionCollectionRequest request, Db db, HttpContext context,
        CancellationToken token)
    {
        var cursor = Decode<CollectionCursor>(request.Cursor);
        if (cursor.Version != CursorVersion || !ValidOwner(request.Kind, request.Target) ||
            cursor.Kind != request.Kind || cursor.Owner != request.Target)
            throw InvalidCursor();
        ValidatePin(cursor.Pin);
        return WithReadViewAsync(db, token, async (tx, state, head) =>
        {
            CheckPin(cursor.Pin, state, head);
            var owner = await ReadOwnerAsync(tx, state, head, request.Kind, request.Target, cursor.After, token);
            return await WritePageAsync(tx, owner.Page, [owner], context, "collection", token);
        });
    }

    internal static Task<IResult> RecordAsync(ContributionRecordRequest request, Db db, HttpContext context,
        CancellationToken token)
    {
        var cursor = Decode<RecordCursor>(request.Token);
        if (cursor.Version != CursorVersion || !ValidOwner(request.Kind, request.Target) ||
            cursor.Kind != request.Kind || cursor.Owner != request.Target || cursor.Id == Guid.Empty ||
            cursor.Id != request.Id || cursor.Revision < 1 || cursor.Revision != request.Revision || cursor.Ordinal < 0)
            throw InvalidCursor();
        ValidatePin(cursor.Pin);
        return WithReadViewAsync(db, token, async (tx, state, head) =>
        {
            CheckPin(cursor.Pin, state, head);
            if (!await ContributionReadStore.IsMemberAsync(tx, state.Generation, CollectionKind(request.Kind),
                    request.Target, request.Id, request.Revision, token))
                throw InvalidCursor();
            var part = await ContributionReadStore.ReadPartAsync(tx, state.Generation, request.Id, request.Revision,
                cursor.Ordinal, token);
            if (part is null || cursor.Ordinal >= part.PartCount) throw InvalidCursor();
            var next = cursor.Ordinal + 1 < part.PartCount ? Encode(cursor with { Ordinal = cursor.Ordinal + 1 }) : null;
            var body = JsonSerializer.SerializeToUtf8Bytes(
                new ContributionRecordPart(part.Ordinal, part.Bytes, part.TotalBytes, part.Sha256, next), WireOptions);
            ContributionResponseBudget.PrepareHeaders(context);
            return BoundedJson(body, context, "record");
        });
    }

    private static async Task<IResult> WithReadViewAsync(Db db, CancellationToken token,
        Func<NpgsqlTransaction, ProjectionState, long, Task<IResult>> action)
    {
        await using var connection = await db.OpenAsync(token);
        await using var tx = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        return await action(tx, await ReadStateAsync(tx, token), await GraphQueries.ReadJournalPositionAsync(tx, token));
    }

    private static async Task<OwnerPage> ReadOwnerAsync(NpgsqlTransaction tx, ProjectionState state, long head,
        string kind, PublishedKey key, Guid after, CancellationToken token)
    {
        var pin = new ViewPin(state.Generation, state.RequireSnapshot(), head);
        var descriptors = await ContributionReadStore.ReadDescriptorsAsync(tx, pin.Generation, CollectionKind(kind), key,
            after == Guid.Empty ? null : after, token);
        return new OwnerPage(new CollectionCursor(CursorVersion, kind, key, pin, after), descriptors);
    }

    private static async Task<IResult> WritePageAsync<T>(NpgsqlTransaction tx, T result, IReadOnlyList<OwnerPage> owners,
        HttpContext context, string route, CancellationToken token)
    {
        ContributionResponseBudget.PrepareHeaders(context);
        var headers = context.Response.Headers;
        var capacity = ContributionResponseBudget.BodyCapacity(headers, StatusCodes.Status200OK);
        var baseBytes = JsonSerializer.SerializeToUtf8Bytes(result, WireOptions);
        var remaining = capacity - ContributionResponseBudget.EscapedBytes(baseBytes, capacity);
        if (remaining < 0)
        {
            // The traversal budget covers attachments when the graph metadata already fits (U11).
            if (route == "traversal") return new BufferedJson(baseBytes);
            throw BudgetExceeded();
        }
        var freshHeaders = new HeaderDictionary { ["Content-Type"] = ContributionResponseBudget.JsonContentType };
        if (headers.TryGetValue(ContributionResponseBudget.InvocationHeader, out var invocation))
            freshHeaders[ContributionResponseBudget.InvocationHeader] = invocation;
        var freshCapacity = ContributionResponseBudget.BodyCapacity(freshHeaders, StatusCodes.Status200OK);
        var emptyPageBytes = PageShellBytes(null);

        foreach (var owner in owners)
        {
            if (owner.Descriptors.Count == 0) continue;
            var continuationBytes = PageShellBytes(owner.Page.NextCursor) - emptyPageBytes;
            for (var index = 0; index < Math.Min(PageSize, owner.Descriptors.Count); index++)
            {
                var descriptor = owner.Descriptors[index];
                var last = index + 1 == owner.Descriptors.Count;
                var cursorCost = last ? continuationBytes : 0;
                var maximumEntry = freshCapacity - emptyPageBytes - (last ? 0 : continuationBytes);
                var entry = new ContributionEntry(descriptor.Id, descriptor.Revision, descriptor.Kind);
                var cost = long.MaxValue;
                if (descriptor.WireBytes <= maximumEntry)
                {
                    entry = entry with { WireRecord = await ReadWireAsync(tx, owner.Cursor.Pin.Generation, descriptor, token) };
                    cost = EntryBytes(entry, maximumEntry);
                }
                if (cost > maximumEntry)
                {
                    entry = entry with
                    {
                        WireRecord = null,
                        OpenToken = Encode(new RecordCursor(CursorVersion, owner.Cursor.Kind, owner.Cursor.Owner,
                            owner.Cursor.Pin, descriptor.Id, descriptor.Revision, 0))
                    };
                    cost = EntryBytes(entry, maximumEntry);
                }
                var added = cost + (index == 0 ? 0 : 1) - cursorCost;
                if (added > remaining) break;
                owner.Entries.Add(entry);
                owner.Page.NextCursor = last ? null : Encode(owner.Cursor with { After = descriptor.Id });
                remaining -= added;
            }
            if (route == "collection" && owner.Entries.Count == 0) throw BudgetExceeded();
        }

        var body = JsonSerializer.SerializeToUtf8Bytes(result, WireOptions);
        return BoundedJson(body, context, route);
    }

    /// <summary>Writes a serialized 2xx body if it fits the response budget (ADR 0042), and marks it covered so the Lambda
    /// adapter checks the final envelope too; otherwise refuses it whole with <c>responseBudgetExceeded</c>.</summary>
    internal static IResult BoundedJson(byte[] body, HttpContext context, string route)
    {
        if (!ContributionResponseBudget.Fits(body, context.Response.Headers, StatusCodes.Status200OK)) throw BudgetExceeded();
        ContributionResponseBudget.MarkCovered(context, route);
        return new BufferedJson(body);
    }

    private static long EntryBytes(ContributionEntry entry, long maximum) =>
        ContributionResponseBudget.EscapedBytes(JsonSerializer.SerializeToUtf8Bytes(entry, WireOptions), maximum);

    private static long PageShellBytes(string? cursor) =>
        ContributionResponseBudget.EscapedBytes(JsonSerializer.SerializeToUtf8Bytes(new ContributionPage([], cursor), WireOptions));

    private static async Task<byte[]> ReadWireAsync(NpgsqlTransaction tx, Guid generation,
        ContributionDescriptor descriptor, CancellationToken token)
    {
        var wire = new byte[checked((int)descriptor.WireBytes)];
        var position = 0;
        var ordinal = 0;
        ContributionPart? part = null;
        while (position < wire.Length)
        {
            part = await ContributionReadStore.ReadPartAsync(tx, generation, descriptor.Id, descriptor.Revision, ordinal, token);
            if (part is null || part.Bytes.Length > wire.Length - position) throw IncompleteWire();
            part.Bytes.CopyTo(wire, position);
            position += part.Bytes.Length;
            ordinal++;
        }
        if (part is null || part.TotalBytes != wire.Length || part.PartCount != ordinal ||
            !string.Equals(Convert.ToHexStringLower(SHA256.HashData(wire)), part.Sha256, StringComparison.Ordinal))
            throw IncompleteWire();
        return wire;
    }

    private static ContributionCollectionKind CollectionKind(string kind) => kind == "annotations"
        ? ContributionCollectionKind.Annotations : ContributionCollectionKind.Codifications;

    private static bool ValidOwner(string kind, PublishedKey? key) =>
        key is not null && !string.IsNullOrWhiteSpace(key.SourceId) && !string.IsNullOrWhiteSpace(key.Identifier) &&
        (kind, key.Kind) is ("annotations", "node" or "concept" or "relationshipType") or
            ("codifications", "assertion" or "reviewedLink" or "denotation" or "c4Binding");

    private static T Decode<T>(string? value) where T : class
    {
        if (string.IsNullOrEmpty(value) || value.Length > MaxTokenLength) throw InvalidCursor();
        try { return JsonSerializer.Deserialize<T>(WebEncoders.Base64UrlDecode(value), WorkspaceJson.Options) ?? throw InvalidCursor(); }
        catch (Exception error) when (error is FormatException or JsonException) { throw InvalidCursor(); }
    }

    private static string Encode<T>(T value) =>
        WebEncoders.Base64UrlEncode(JsonSerializer.SerializeToUtf8Bytes(value, WorkspaceJson.Options));

    private static void ValidatePin(ViewPin? pin)
    {
        if (pin is null || pin.Generation == Guid.Empty || pin.Head <= 0 ||
            pin.Snapshot is not { Length: 64 } || !pin.Snapshot.All(Uri.IsHexDigit))
            throw InvalidCursor();
    }

    private static void CheckPin(ViewPin pin, ProjectionState state, long head)
    {
        if (pin.Generation != state.Generation || pin.Snapshot != state.SnapshotId || pin.Head != head)
            throw new WorkspaceException("staleCursor", "The workspace changed. Reopen this contribution collection or record.");
    }

    private static WorkspaceException InvalidCursor() => new("invalidCursor", "The contribution cursor does not match this request.");
    private static InvalidOperationException IncompleteWire() => new("The contribution wire record failed its integrity check.");
    private static WorkspaceException BudgetExceeded() => new("responseBudgetExceeded", "The contribution response could not fit its byte budget.");

    private sealed record ViewPin(Guid Generation, string Snapshot, long Head);
    private sealed record CollectionCursor(int Version, string Kind, PublishedKey Owner, ViewPin Pin, [property: JsonRequired] Guid After);
    private sealed record RecordCursor(int Version, string Kind, PublishedKey Owner, ViewPin Pin, Guid Id, int Revision,
        [property: JsonRequired] int Ordinal);

    private sealed class OwnerPage
    {
        public OwnerPage(CollectionCursor cursor, IReadOnlyList<ContributionDescriptor> descriptors)
        {
            Cursor = cursor;
            Descriptors = descriptors;
            Page = new ContributionPage(Entries, descriptors.Count == 0 ? null : Encode(cursor));
        }
        public CollectionCursor Cursor { get; }
        public IReadOnlyList<ContributionDescriptor> Descriptors { get; }
        public List<ContributionEntry> Entries { get; } = [];
        public ContributionPage Page { get; }
    }

    private sealed class BufferedJson(byte[] bytes) : IResult
    {
        public Task ExecuteAsync(HttpContext context) =>
            context.Response.Body.WriteAsync(bytes, context.RequestAborted).AsTask();
    }

    private sealed class InlineContributionConverter : JsonConverter<ContributionEntry>
    {
        public override ContributionEntry Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
            throw new NotSupportedException();

        public override void Write(Utf8JsonWriter writer, ContributionEntry entry, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            writer.WriteString("id", entry.Id);
            writer.WriteNumber("revision", entry.Revision);
            writer.WriteString("kind", entry.Kind);
            if (entry.WireRecord is { } wire)
            {
                writer.WritePropertyName("contribution");
                writer.WriteRawValue(wire, skipInputValidation: true);
            }
            else writer.WriteString("openToken", entry.OpenToken);
            writer.WriteEndObject();
        }
    }
}
