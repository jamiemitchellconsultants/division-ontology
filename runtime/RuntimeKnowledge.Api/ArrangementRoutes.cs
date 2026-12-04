using System.Security.Claims;
using System.Text.Json;
using RuntimeKnowledge.Contracts;
using RuntimeKnowledge.Store;

namespace RuntimeKnowledge.Api;

/// <summary>Save, read, rename, delete and open graph arrangements (ADR 0049, ADR 0050; B8–B10, B14, B16).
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
                var saved = await store.CreateAsync(Identity.GetActor(user), CanManage(user), draft, token);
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
                var saved = await store.SaveAsync(Identity.GetActor(user), CanManage(user), id, changes, token);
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
                    request.Name, token);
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
    }

    private static bool CanManage(ClaimsPrincipal user) => user.HasClaim(Identity.Capability, "manage");

    private static WorkspaceException NotFound() => new("arrangementNotFound", "The arrangement was not found.");
}
