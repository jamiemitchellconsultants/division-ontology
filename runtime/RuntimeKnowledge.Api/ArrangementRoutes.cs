using System.Security.Claims;
using System.Text.Json;
using RuntimeKnowledge.Contracts;
using RuntimeKnowledge.Store;

namespace RuntimeKnowledge.Api;

/// <summary>Save, read, rename, delete, open, list and find graph arrangements (ADR 0049, ADR 0050; B8–B11, B13, B14,
/// B16, B28).
/// Any reader may read and open any arrangement. Only the owner may change a personal arrangement, and only a manager
/// a shared one; the store refuses everyone else with <c>arrangementNotAllowed</c> (Review focus 2).</summary>
internal static class ArrangementRoutes
{
    private const string Arrangements = "Arrangements";

    public static void MapArrangementRoutes(this IEndpointRouteBuilder app)
    {
        var read = app.MapGroup("/api/arrangements").RequireAuthorization(Identity.ReadPolicy);

        app.MapPost("/api/arrangements", async (ArrangementDraft draft, ClaimsPrincipal user, ArrangementStore store, HttpContext context,
                CancellationToken token) =>
            {
                var saved = await store.CreateAsync(Identity.GetActor(user), CanManage(user), draft, token,
                    Identity.GetActorName(user));
                WorkspaceLinks.Append(context, WorkspaceLinks.Arrangement(saved.Id));
                return Results.Created($"/api/arrangements/{saved.Id:D}", saved);
            })
            .RequireAuthorization(Identity.ReadPolicy)
            .WithSummary("Save a new graph arrangement").WithTags(Arrangements)
            .Produces<ArrangementSaved>(StatusCodes.Status201Created)
            .ProducesWorkspaceErrors("invalidArrangement", "arrangementNotAllowed", "arrangementNameTaken",
                "snapshotUnavailable", "writesPaused")
            .WithMetadata(new RequestExample(OpenApiExamples.ArrangementDraft));

        read.MapGet("/{id:guid}", async (Guid id, ClaimsPrincipal user, ArrangementStore store, HttpContext context,
                CancellationToken token) =>
            {
                var record = await store.GetAsync(Identity.GetActor(user), CanManage(user), id, token) ?? throw NotFound();
                WorkspaceLinks.Append(context, WorkspaceLinks.Arrangement(id));
                return record;
            })
            .WithSummary("Read a saved graph arrangement").WithTags(Arrangements)
            .ProducesWorkspaceErrors("arrangementNotFound");

        read.MapPut("/{id:guid}", async (Guid id, ArrangementChanges changes, ClaimsPrincipal user, ArrangementStore store,
                HttpContext context, CancellationToken token) =>
            {
                var saved = await store.SaveAsync(Identity.GetActor(user), CanManage(user), id, changes, token,
                    Identity.GetActorName(user));
                WorkspaceLinks.Append(context, WorkspaceLinks.Arrangement(id));
                return saved;
            })
            .WithSummary("Save over a graph arrangement").WithTags(Arrangements)
            .ProducesWorkspaceErrors("invalidArrangement", "arrangementNotFound", "arrangementNotAllowed", "versionConflict",
                "snapshotUnavailable", "writesPaused")
            .WithMetadata(new RequestExample(OpenApiExamples.ArrangementChanges));

        read.MapPost("/{id:guid}/rename", async (Guid id, RenameArrangementRequest request, ClaimsPrincipal user,
                ArrangementStore store, HttpContext context, CancellationToken token) =>
            {
                var saved = await store.RenameAsync(Identity.GetActor(user), CanManage(user), id, request.ExpectedVersion,
                    request.Name, token, Identity.GetActorName(user));
                WorkspaceLinks.Append(context, WorkspaceLinks.Arrangement(id));
                return saved;
            })
            .WithSummary("Rename a graph arrangement").WithTags(Arrangements)
            .ProducesWorkspaceErrors("invalidArrangement", "arrangementNotFound", "arrangementNotAllowed", "versionConflict",
                "arrangementNameTaken", "snapshotUnavailable", "writesPaused")
            .WithMetadata(new RequestExample(OpenApiExamples.RenameArrangement));

        read.MapPost("/{id:guid}/delete", async (Guid id, DeleteArrangementRequest request, ClaimsPrincipal user,
                ArrangementStore store, CancellationToken token) =>
            {
                await store.DeleteAsync(Identity.GetActor(user), CanManage(user), id, request.ExpectedVersion, token);
                return Results.NoContent();
            })
            .WithSummary("Delete a graph arrangement").WithTags(Arrangements)
            .Produces(StatusCodes.Status204NoContent)
            .ProducesWorkspaceErrors("arrangementNotFound", "arrangementNotAllowed", "versionConflict",
                "snapshotUnavailable", "writesPaused")
            .WithMetadata(new RequestExample(OpenApiExamples.DeleteArrangement));

        app.MapPost("/api/arrangements/{id:guid}/default", async (Guid id, MarkDefaultRequest request, ClaimsPrincipal user,
                ArrangementStore store, CancellationToken token) =>
            {
                await store.MarkDefaultAsync(Identity.GetActor(user), CanManage(user), id, request.ExpectedVersion, token);
                return Results.NoContent();
            })
            .RequireAuthorization(Identity.ManagePolicy)
            .WithSummary("Make a shared arrangement its entity's default").WithTags(Arrangements)
            .Produces(StatusCodes.Status204NoContent)
            // The manage policy checks the role the store checks, so the only 403 is the policy's roleRequired. The store
            // still refuses arrangementNotAllowed, in case the two ever differ.
            .ProducesWorkspaceErrors("invalidArrangement", "arrangementNotFound", "versionConflict", "snapshotUnavailable",
                "writesPaused")
            .WithMetadata(new RequestExample(OpenApiExamples.MarkDefault));

        app.MapPost("/api/arrangements/defaults/clear", async (ClearDefaultRequest request, ClaimsPrincipal user,
                ArrangementStore store, CancellationToken token) =>
            {
                await store.ClearDefaultAsync(Identity.GetActor(user), CanManage(user), request.Focus,
                    request.ArrangementId, token);
                return Results.NoContent();
            })
            .RequireAuthorization(Identity.ManagePolicy)
            .WithSummary("Leave an entity with no default arrangement").WithTags(Arrangements)
            .Produces(StatusCodes.Status204NoContent)
            .ProducesWorkspaceErrors("invalidArrangement", "snapshotUnavailable", "writesPaused")
            .WithMetadata(new RequestExample(OpenApiExamples.ClearDefault));

        read.MapPost("/{id:guid}/open", async (Guid id, OpenArrangementRequest request, ClaimsPrincipal user,
                ArrangementStore store, HttpContext context, CancellationToken token) =>
            {
                var page = await store.OpenAsync(Identity.GetActor(user), CanManage(user), id, request.Cursor, token)
                    ?? throw NotFound();
                if (page.Arrangement is not null) WorkspaceLinks.Append(context, WorkspaceLinks.Arrangement(id));
                WorkspaceLinks.Append(context, WorkspaceLinks.ArrangementOpenNext(id, page.NextCursor));
                // A page is refused whole when it exceeds the response budget, so no cursor advances past it (ADR 0042, ADR 0050).
                ContributionResponseBudget.PrepareHeaders(context);
                return ContributionReadRoutes.BoundedJson(
                    JsonSerializer.SerializeToUtf8Bytes(page, ContributionReadRoutes.WireOptions), context, "arrangementOpen");
            })
            .WithSummary("Open a graph arrangement one page at a time").WithTags(Arrangements)
            .Produces<ArrangementOpenPage>()
            .ProducesWorkspaceErrors("arrangementNotFound", "invalidCursor", "staleCursor", "snapshotUnavailable",
                "responseBudgetExceeded")
            .WithMetadata(new RequestExamples([("firstPage", OpenApiExamples.OpenArrangement),
                ("nextPage", OpenApiExamples.OpenArrangementNextPage)]));

        app.MapGet("/api/arrangements", async (string? q, string? focus, string? cursor, int? limit, ClaimsPrincipal user,
                ArrangementStore store, HttpContext context, CancellationToken token) =>
            {
                var page = await store.ListAsync(Identity.GetActor(user), q, ParseFocus(focus), cursor, limit ?? 50, token);
                WorkspaceLinks.Append(context, WorkspaceLinks.ArrangementListNext(page.NextCursor, q, focus, limit));
                return page;
            })
            .RequireAuthorization(Identity.ReadPolicy)
            .WithSummary("List the graph arrangements you can see").WithTags(Arrangements)
            .ProducesWorkspaceErrors("invalidLimit", "invalidCursor", "invalidArrangement", "snapshotUnavailable");

        read.MapPost("/open", async (OpenForEntityRequest request, ClaimsPrincipal user, ArrangementStore store,
                HttpContext context, CancellationToken token) =>
            {
                var page = await store.OpenForEntityAsync(Identity.GetActor(user), CanManage(user), request.Focus, token);
                if (page.Chosen is { } chosen)
                {
                    WorkspaceLinks.Append(context, WorkspaceLinks.Arrangement(chosen));
                    WorkspaceLinks.Append(context, WorkspaceLinks.ArrangementOpenNext(chosen, page.NextCursor));
                }
                ContributionResponseBudget.PrepareHeaders(context);
                return ContributionReadRoutes.BoundedJson(
                    JsonSerializer.SerializeToUtf8Bytes(page, ContributionReadRoutes.WireOptions), context, "arrangementOpen");
            })
            .WithSummary("Open an entity on its best saved arrangement").WithTags(Arrangements)
            .Produces<ArrangementOpenPage>()
            .ProducesWorkspaceErrors("invalidArrangement", "snapshotUnavailable", "responseBudgetExceeded")
            .WithMetadata(new RequestExample(OpenApiExamples.OpenForEntity));
    }

    /// <summary>A focus in a query string is its storage form, the JSON array <c>[sourceId, kind, identifier]</c>,
    /// percent-encoded. An empty one is no filter; any other that is not three strings is refused.</summary>
    private static PublishedKey? ParseFocus(string? focus)
    {
        if (string.IsNullOrEmpty(focus)) return null;
        try
        {
            if (JsonSerializer.Deserialize<string?[]>(focus) is [{ } source, { } kind, { } identifier])
                return new PublishedKey(source, kind, identifier);
        }
        catch (JsonException)
        {
        }
        throw new WorkspaceException("invalidArrangement",
            "Give focus as the entity's key: the JSON array [sourceId, kind, identifier], percent-encoded.");
    }

    private static bool CanManage(ClaimsPrincipal user) => user.HasClaim(Identity.Capability, "manage");

    private static WorkspaceException NotFound() => new("arrangementNotFound", "The arrangement was not found.");
}
