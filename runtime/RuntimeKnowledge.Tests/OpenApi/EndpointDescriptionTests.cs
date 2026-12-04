using RuntimeKnowledge.Api;
using Xunit;

namespace RuntimeKnowledge.Tests.OpenApi;

[Trait("Category", "OpenApi")]
public sealed class EndpointDescriptionTests
{
    const string Read = "ReadKnowledgeGraph", Manage = "ManageKnowledgeGraph";

    public static TheoryData<string, string, string, string, string, string, string?, string[]> Routes => new()
    {
        // method, path, summary, tag, role, success "status schema", request schema (null if none), codes
        { "get", "/health", "Report readiness", "Health", "none", "200 HealthStatus", null, [] },
        { "get", "/api/session", "Show the caller's workspace access", "Reading", Read, "200 WorkspaceSession", null, [] },
        { "get", "/api/inventory", "List published entities, relationship types and relationships", "Reading", Read, "200 InventoryPage", null,
            ["invalidLimit", "invalidCursor", "invalidKind", "staleCursor", "snapshotUnavailable"] },
        { "post", "/api/entities/detail", "Get one published entity and the first page of its annotations", "Reading", Read, "200 EntityDetail", "EntityDetailRequest",
            ["entityNotFound", "snapshotUnavailable", "responseBudgetExceeded"] },
        { "post", "/api/relationships/detail", "Get one published or runtime relationship", "Reading", Read, "200 RelationshipDetail", "RelationshipDetailRequest",
            ["invalidRelationship", "relationshipNotFound", "snapshotUnavailable", "responseBudgetExceeded"] },
        { "post", "/api/contributions/read/collection", "Continue an annotation or codification collection", "Reading", Read, "200 ContributionPage", "ContributionCollectionRequest",
            ["invalidCursor", "staleCursor", "snapshotUnavailable", "responseBudgetExceeded"] },
        { "post", "/api/contributions/read/record", "Open or resume one protected contribution revision", "Reading", Read, "200 ContributionRecordPart", "ContributionRecordRequest",
            ["invalidCursor", "staleCursor", "snapshotUnavailable", "responseBudgetExceeded"] },
        { "post", "/api/search", "Search published entities and annotations by meaning", "Reading", Read, "200 SearchResult", "SearchRequest",
            ["invalidSearch", "searchUnavailable", "snapshotUnavailable"] },
        { "post", "/api/traverse", "Traverse relationships from a published entity", "Reading", Read, "200 TraversalResult", "TraversalRequest",
            ["invalidTraversal", "entityNotFound", "snapshotUnavailable", "invalidCursor", "staleCursor", "responseBudgetExceeded"] },
        { "get", "/api/history", "List contribution history", "Reading", Read, "200 HistoryPage", null, ["invalidLimit", "invalidCursor"] },
        { "post", "/api/impact/search", "Search the active snapshot for impact leads", "Impact", Read, "200 ImpactSearchResult", "ImpactSearchRequest",
            ["invalidImpactRequest", "invalidCursor", "snapshotChanged", "impactUnavailable", "snapshotUnavailable"] },
        { "post", "/api/impact/paths", "Trace impact paths from supported leads", "Impact", Read, "200 ImpactPathsResult", "ImpactPathsRequest",
            ["invalidImpactRequest", "snapshotChanged", "impactUnavailable", "snapshotUnavailable"] },
        { "post", "/api/impact/views", "Project a C4 view of a mapped node", "Impact", Read, "200 C4ViewResult", "ImpactViewRequest",
            ["invalidImpactRequest", "snapshotChanged", "impactUnavailable", "snapshotUnavailable"] },
        { "post", "/api/assessments/preview", "Preview an assessment draft without saving it", "Assessments", Read, "200 AssessmentPreview", "AssessmentDraftRequest",
            ["invalidAssessment", "approvalNotSupported", "snapshotChanged", "impactUnavailable", "snapshotUnavailable"] },
        { "post", "/api/assessments", "Save an assessment", "Assessments", Manage, "201 AssessmentSaved", "AssessmentDraftRequest",
            ["invalidAssessment", "approvalNotSupported", "assessmentNotFound", "snapshotChanged", "impactUnavailable", "snapshotUnavailable", "writesPaused"] },
        { "get", "/api/assessments", "List saved assessments, newest first", "Assessments", Read, "200 AssessmentPage", null,
            ["invalidLimit", "invalidCursor", "snapshotUnavailable"] },
        { "get", "/api/assessments/{id}", "Open a saved assessment", "Assessments", Read, "200 SavedAssessment", null, ["assessmentNotFound"] },
        { "post", "/api/assessments/{id}/successor", "Start a new assessment from a saved one", "Assessments", Manage, "200 AssessmentSuccessor", null,
            ["assessmentNotFound", "impactUnavailable", "snapshotUnavailable"] },
        { "get", "/api/assessments/{id}/revisions", "List a saved assessment's revisions, oldest first", "Assessments", Read, "200 AssessmentRevisionPage", null,
            ["invalidLimit", "invalidCursor", "assessmentNotFound"] },
        { "get", "/api/assessments/{id}/revisions/{version}", "Open one revision of a saved assessment", "Assessments", Read, "200 AssessmentRevision", null, ["assessmentNotFound"] },
        { "get", "/api/assessments/{id}/markdown", "Download a saved assessment's Markdown", "Assessments", Read, "200 text/markdown", null, ["assessmentNotFound"] },
        { "put", "/api/assessments/{id}", "Edit a saved assessment", "Assessments", Manage, "200 AssessmentSaved", "AssessmentEditRequest",
            ["invalidAssessment", "approvalNotSupported", "assessmentNotFound", "versionConflict", "snapshotMismatch", "snapshotChanged", "impactUnavailable", "snapshotUnavailable", "writesPaused"] },
        { "post", "/api/arrangements", "Save a new graph arrangement", "Arrangements", Read, "201 ArrangementSaved", "ArrangementDraft",
            ["invalidArrangement", "arrangementNotAllowed", "arrangementNameTaken", "snapshotUnavailable", "writesPaused"] },
        { "get", "/api/arrangements/{id}", "Read a saved graph arrangement", "Arrangements", Read, "200 ArrangementRecord", null, ["arrangementNotFound"] },
        { "put", "/api/arrangements/{id}", "Save over a graph arrangement", "Arrangements", Read, "200 ArrangementSaved", "ArrangementChanges",
            ["invalidArrangement", "arrangementNotFound", "arrangementNotAllowed", "versionConflict", "snapshotUnavailable", "writesPaused"] },
        { "post", "/api/arrangements/{id}/rename", "Rename a graph arrangement", "Arrangements", Read, "200 ArrangementSaved", "RenameArrangementRequest",
            ["invalidArrangement", "arrangementNotFound", "arrangementNotAllowed", "versionConflict", "arrangementNameTaken", "snapshotUnavailable", "writesPaused"] },
        { "post", "/api/arrangements/{id}/delete", "Delete a graph arrangement", "Arrangements", Read, "204 none", "DeleteArrangementRequest",
            ["arrangementNotFound", "arrangementNotAllowed", "versionConflict", "snapshotUnavailable", "writesPaused"] },
        { "post", "/api/arrangements/{id}/default", "Make a shared arrangement its entity's default", "Arrangements", Manage, "204 none", "MarkDefaultRequest",
            ["invalidArrangement", "arrangementNotFound", "versionConflict", "snapshotUnavailable", "writesPaused"] },
        { "post", "/api/arrangements/defaults/clear", "Leave an entity with no default arrangement", "Arrangements", Manage, "204 none", "ClearDefaultRequest",
            ["invalidArrangement", "snapshotUnavailable", "writesPaused"] },
        { "post", "/api/arrangements/{id}/open", "Open a graph arrangement one page at a time", "Arrangements", Read, "200 ArrangementOpenPage", "OpenArrangementRequest",
            ["arrangementNotFound", "invalidCursor", "staleCursor", "snapshotUnavailable", "responseBudgetExceeded"] },
        { "get", "/api/arrangements", "List the graph arrangements you can see", "Arrangements", Read, "200 ArrangementPage", null,
            ["invalidLimit", "invalidCursor", "invalidArrangement", "snapshotUnavailable"] },
        { "post", "/api/arrangements/open", "Open an entity on its best saved arrangement", "Arrangements", Read, "200 ArrangementOpenPage", "OpenForEntityRequest",
            ["invalidArrangement", "snapshotUnavailable", "responseBudgetExceeded"] },
        { "post", "/api/contributions/annotations", "Create an annotation", "Contributions", Manage, "201 ContributionResult", "CreateAnnotation",
            ["invalidAnnotation", "endpointUnavailable", "snapshotUnavailable", "writesPaused"] },
        { "post", "/api/contributions/relationships", "Create a runtime relationship", "Contributions", Manage, "201 ContributionResult", "CreateRelationship",
            ["endpointUnavailable", "invalidMeaning", "snapshotUnavailable", "writesPaused"] },
        { "put", "/api/contributions/{id}", "Edit an annotation or runtime relationship", "Contributions", Manage, "200 ContributionResult", "EditContributionRequest",
            ["invalidCommand", "invalidAnnotation", "endpointUnavailable", "invalidMeaning", "contributionNotFound", "versionConflict", "snapshotUnavailable", "writesPaused"] },
        { "post", "/api/contributions/{id}/remove", "Remove a contribution", "Contributions", Manage, "200 ContributionResult", "RemoveContributionRequest",
            ["contributionNotFound", "versionConflict", "snapshotUnavailable", "writesPaused"] },
        { "post", "/api/contributions/{id}/codifications", "Associate a runtime relationship with its codifying published relationship", "Contributions", Manage,
            "200 ContributionResult", "CodificationRequest",
            ["invalidCommand", "invalidAssociation", "associationExists", "contributionNotFound", "versionConflict", "snapshotUnavailable", "writesPaused"] },
    };

    [Theory, MemberData(nameof(Routes))]
    public async Task OperationMatchesTheRouteTable(string method, string path, string summary, string tag, string role,
        string success, string? request, string[] codes)
    {
        await using var host = OpenApiHost.Start();
        var op = (await host.SpecAsync())["paths"]![path]![method]!;
        Assert.Equal(summary, (string)op["summary"]!);
        Assert.Equal($"[\"{tag}\"]", op["tags"]!.ToJsonString());
        Assert.Equal(role, (string)op["x-workspace-role"]!);
        var (status, schema) = (success.Split(' ')[0], success.Split(' ')[1]);
        if (schema == "none")
            Assert.Null(op["responses"]![status]!["content"]);   // no body, as 204 No Content
        else if (schema.Contains('/'))
            Assert.Equal("string", (string)op["responses"]![status]!["content"]![schema]!["schema"]!["type"]!);   // a non-JSON media type
        else
            Assert.Equal($"#/components/schemas/{schema}", (string)op["responses"]![status]!["content"]!["application/json"]!["schema"]!["$ref"]!);
        Assert.Equal(request is null ? null : $"#/components/schemas/{request}",
            (string?)op["requestBody"]?["content"]?["application/json"]?["schema"]?["$ref"]);
        var expected = codes.Select(c => ProblemResponses.StatusFor(c).ToString())
            .Append(status).Append("500")
            .Concat(path.StartsWith("/api/") ? ["401", "403"] : [])
            .Concat(op["requestBody"] is not null || op["parameters"] is not null ? ["400"] : [])
            .Distinct().Order(StringComparer.Ordinal);
        Assert.Equal(expected, op["responses"]!.AsObject().Select(r => r.Key));
        // A refusal shares its status with any declared code of that status, so it is listed beside them; it is never declared.
        var refusals = ProblemResponses.Refusals.Values.Select(refusal => refusal.Code).ToHashSet(StringComparer.Ordinal);
        Assert.Equal(codes.Order(StringComparer.Ordinal),
            op["responses"]!.AsObject().SelectMany(r => r.Value!["x-workspace-codes"]?.AsArray().Select(n => (string)n!) ?? [])
                .Where(code => !refusals.Contains(code)).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task EveryArrangementRouteIsTaggedArrangements()
    {
        await using var host = OpenApiHost.Start();
        var paths = (await host.SpecAsync())["paths"]!;
        foreach (var (path, method) in new[] { ("/api/arrangements", "post"), ("/api/arrangements/{id}", "get"),
                     ("/api/arrangements/{id}", "put"), ("/api/arrangements/{id}/rename", "post"),
                     ("/api/arrangements/{id}/delete", "post"), ("/api/arrangements/{id}/open", "post"),
                     ("/api/arrangements/{id}/default", "post"), ("/api/arrangements/defaults/clear", "post"),
                     ("/api/arrangements", "get"), ("/api/arrangements/open", "post") })
            Assert.Equal("[\"Arrangements\"]", paths[path]?[method]?["tags"]?.ToJsonString());
        Assert.Equal(10, paths.AsObject().Where(p => p.Key.StartsWith("/api/arrangements", StringComparison.Ordinal))
            .Sum(p => p.Value!.AsObject().Count));
    }

    [Fact]
    public async Task A_declared_403_code_is_listed_beside_roleRequired()
    {
        await using var host = OpenApiHost.Start();
        var forbidden = (await host.SpecAsync())["paths"]!["/api/arrangements/{id}"]!["put"]!["responses"]!["403"]!;
        Assert.Equal("[\"arrangementNotAllowed\",\"roleRequired\"]", forbidden["x-workspace-codes"]!.ToJsonString());
        Assert.Equal("#/components/schemas/WorkspaceProblem",
            (string)forbidden["content"]!["application/problem+json"]!["schema"]!["$ref"]!);
        Assert.Contains(ProblemResponses.Refusals[403].Title, (string)forbidden["description"]!);
    }

    [Fact]
    public async Task An_arrangement_403_names_both_causes_and_a_409_carries_no_current_record()
    {
        await using var host = OpenApiHost.Start();
        var paths = (await host.SpecAsync())["paths"]!;
        var forbidden = (string)paths["/api/arrangements/{id}"]!["put"]!["responses"]!["403"]!["description"]!;
        Assert.Contains("role", forbidden);
        Assert.Contains("may not change this arrangement", forbidden);
        foreach (var (path, method) in new[] { ("/api/arrangements/{id}", "put"), ("/api/arrangements/{id}/rename", "post"),
                     ("/api/arrangements/{id}/delete", "post"), ("/api/arrangements/{id}/default", "post") })
            Assert.Equal("#/components/schemas/WorkspaceProblem",
                (string)paths[path]![method]!["responses"]!["409"]!["content"]!["application/problem+json"]!["schema"]!["$ref"]!);
        Assert.Equal("#/components/schemas/WorkspaceConflictProblem",
            (string)paths["/api/contributions/{id}"]!["put"]!["responses"]!["409"]!["content"]!["application/problem+json"]!["schema"]!["$ref"]!);
    }

    [Fact]
    public async Task The_default_routes_declare_only_the_role_refusal()  // B19
    {
        // The manage policy and the store check the same role, so these routes refuse a caller only for lacking it.
        await using var host = OpenApiHost.Start();
        var paths = (await host.SpecAsync())["paths"]!;
        foreach (var (path, method) in new[] { ("/api/arrangements/{id}/default", "post"), ("/api/arrangements/defaults/clear", "post") })
        {
            var op = paths[path]![method]!;
            Assert.Equal("#/components/responses/forbidden", (string)op["responses"]!["403"]!["$ref"]!);
            var description = (string)op["description"]!;
            Assert.Contains("403 roleRequired", description);
            Assert.DoesNotContain("arrangementNotAllowed", description);
            Assert.Contains("422 invalidArrangement", description);
        }
    }

    [Fact]
    public async Task TheTableCoversEveryOperation()
    {
        await using var host = OpenApiHost.Start();
        var operations = (await host.SpecAsync())["paths"]!.AsObject().Sum(p => p.Value!.AsObject().Count);
        Assert.Equal(Routes.Count, operations);
    }
}
