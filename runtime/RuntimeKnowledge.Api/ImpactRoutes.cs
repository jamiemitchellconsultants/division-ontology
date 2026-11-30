using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RuntimeKnowledge.Contracts;
using RuntimeKnowledge.Impact;
using RuntimeKnowledge.Impact.Engine;
using RuntimeKnowledge.Impact.Json;
using RuntimeKnowledge.Impact.Model;
using RuntimeKnowledge.Impact.Render;
using RuntimeKnowledge.Store;

namespace RuntimeKnowledge.Api;

/// <summary>Signed-in impact search, path traces and C4 views over the active snapshot's model (B15, B16, Q2).</summary>
internal static class ImpactRoutes
{
    private const string Impact = "Impact";
    private const int PageSize = 100;

    public static void MapImpactRoutes(this IEndpointRouteBuilder app)
    {
        var impact = app.MapGroup("/api/impact").RequireAuthorization(Identity.ReadPolicy);
        impact.MapPost("/search", async (ImpactSearchRequest request, ImpactSnapshotReader readers, HttpContext context, CancellationToken token) =>
            {
                var result = await SearchAsync(request, readers, token);
                WorkspaceLinks.Append(context, WorkspaceLinks.ImpactSearch);
                if (result.NextCursor is not null) WorkspaceLinks.Append(context, WorkspaceLinks.ImpactSearchNext);
                return result;
            })
            .WithSummary("Search the active snapshot for impact leads").WithTags(Impact)
            .ProducesWorkspaceErrors("invalidImpactRequest", "invalidCursor", "snapshotChanged", "impactUnavailable", "snapshotUnavailable")
            .WithMetadata(new RequestExamples([("firstPage", OpenApiExamples.ImpactSearch), ("nextPage", OpenApiExamples.ImpactSearchNextPage)]));
        impact.MapPost("/paths", async (ImpactPathsRequest request, ImpactSnapshotReader readers, HttpContext context, CancellationToken token) =>
            {
                await using var reader = await readers.OpenAsync(request.SnapshotId, token);
                var starts = (request.Starts ?? []).Select(k => (k.SourceId, k.NodeIri)).ToList();
                var result = await EngineAsync(() => Paths.TraceAsync(reader, starts, request.MaxDepth ?? 4, token, includeOrdinaryLines: true));
                WorkspaceLinks.Append(context, WorkspaceLinks.ImpactPaths);
                return Map<ImpactPathsResult>(result, reader.Identity.SnapshotId);
            })
            .WithSummary("Trace impact paths from supported leads").WithTags(Impact)
            .ProducesWorkspaceErrors("invalidImpactRequest", "snapshotChanged", "impactUnavailable", "snapshotUnavailable")
            .WithMetadata(new RequestExample(OpenApiExamples.ImpactPaths));
        impact.MapPost("/views", async (ImpactViewRequest request, ImpactSnapshotReader readers, HttpContext context, CancellationToken token) =>
            {
                await using var reader = await readers.OpenAsync(request.SnapshotId, token);
                if (request.Focus is null || string.IsNullOrWhiteSpace(request.Level))
                    throw new WorkspaceException("invalidImpactRequest", "focus and level required");
                var view = await EngineAsync(() => Views.ProjectAsync(reader, (request.Focus.SourceId, request.Focus.NodeIri), request.Level, null, token));
                var (_, markdown) = ViewMarkdown.Render(view);
                WorkspaceLinks.Append(context, WorkspaceLinks.ImpactViews);
                return new C4ViewResult(reader.Identity.SnapshotId, view, markdown);
            })
            .WithSummary("Project a C4 view of a mapped node").WithTags(Impact)
            .ProducesWorkspaceErrors("invalidImpactRequest", "snapshotChanged", "impactUnavailable", "snapshotUnavailable")
            .WithMetadata(new RequestExample(OpenApiExamples.ImpactView));
    }

    private static async Task<ImpactSearchResult> SearchAsync(ImpactSearchRequest request, ImpactSnapshotReader readers, CancellationToken token)
    {
        var query = request.Query ?? "";
        var queryDigest = EcmaJson.Sha256Hex(query + "\u0000" + (request.ExactIri ?? ""));
        var after = request.Cursor is null ? null : DecodeCursor(request.Cursor, queryDigest);
        await using var reader = await readers.OpenAsync(after?.Snapshot ?? request.SnapshotId, token);
        var snapshotId = reader.Identity.SnapshotId;

        var page = await EngineAsync(() => Candidates.FindPageAsync(reader, query, request.ExactIri, after?.Key, PageSize, token));
        var pins = await Assessments.PinsAsync(reader, token);
        page.Result["masterList"] = pins["masterList"]?.DeepClone();
        var registry = pins["registry"]?.AsObject();
        return Map<ImpactSearchResult>(page.Result, snapshotId) with
        {
            Registry = registry is null ? null : new RegistryDigests((string)registry["commit"]!,
                (string)registry["digests"]!["mappings"]!, (string)registry["digests"]!["bindings"]!),
            NextCursor = page.NextKey is null ? null : EncodeCursor(snapshotId, queryDigest, page.NextKey)
        };
    }

    private const int CursorVersion = 2;
    private sealed record SearchCursor(string Snapshot, ImpactLeadSortKey Key);

    private static string EncodeCursor(string snapshotId, string queryDigest, ImpactLeadSortKey key)
    {
        var body = EcmaJson.Stringify(new JsonObject
        {
            ["v"] = CursorVersion, ["s"] = snapshotId, ["q"] = queryDigest,
            ["k"] = new JsonArray(key.Rank, key.SourceId, key.NodeIri, key.Kind, key.Ordinal)
        });
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(body)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    // A cursor is bound to its query; a malformed one or one for another query is refused (ADRs 0019, 0020).
    private static SearchCursor DecodeCursor(string cursor, string queryDigest)
    {
        try
        {
            var base64 = cursor.Replace('-', '+').Replace('_', '/');
            base64 = base64.PadRight(base64.Length + (4 - base64.Length % 4) % 4, '=');
            var body = JsonNode.Parse(Convert.FromBase64String(base64))!.AsObject();
            var k = body["k"]!.AsArray();
            if (body["v"]!.GetValue<int>() != CursorVersion || body["q"]!.GetValue<string>() != queryDigest || k.Count != 5)
                throw new FormatException();
            return new SearchCursor(body["s"]!.GetValue<string>(), new ImpactLeadSortKey(k[0]!.GetValue<int>(),
                k[1]!.GetValue<string>(), k[2]!.GetValue<string>(), k[3]!.GetValue<string>(), k[4]!.GetValue<long>()));
        }
        catch (Exception ex) when (ex is FormatException or JsonException or InvalidOperationException or NullReferenceException or ArgumentException)
        {
            throw new WorkspaceException("invalidCursor", "The cursor is not valid for this search. Start again from the first page.");
        }
    }

    private static T Map<T>(JsonObject engineResult, string snapshotId)
    {
        var pinned = engineResult["snapshotId"];
        engineResult.Remove("snapshotId");
        engineResult["snapshotId"] = snapshotId;
        engineResult["pinned"] = pinned;
        engineResult["masterList"] ??= new JsonObject { ["status"] = "none" };
        engineResult["notFollowed"] ??= new JsonArray();
        return engineResult.Deserialize<T>(WorkspaceJson.Options)!;
    }

    private static async Task<T> EngineAsync<T>(Func<Task<T>> run)
    {
        try { return await run(); }
        catch (ImpactException ex) { throw new WorkspaceException("invalidImpactRequest", ex.Message, ex); }
    }
}
