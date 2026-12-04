using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Components.WebAssembly.Authentication;
using RuntimeKnowledge.Contracts;

namespace RuntimeKnowledge.Web.Services;

public sealed class WorkspaceClient(HttpClient http) : IDisposable
{
    public Task<WorkspaceSession> Session(CancellationToken cancellationToken = default) =>
        Send<WorkspaceSession>(HttpMethod.Get, "api/session", cancellationToken: cancellationToken);
    public Task<InventoryPage> Inventory(string? cursor = null, IReadOnlyCollection<string>? kinds = null)
    {
        var query = (kinds ?? []).Select(kind => $"kind={Uri.EscapeDataString(kind)}").ToList();
        if (cursor is not null) query.Insert(0, $"cursor={Uri.EscapeDataString(cursor)}");
        return Get<InventoryPage>(query.Count == 0 ? "api/inventory" : $"api/inventory?{string.Join('&', query)}");
    }
    public Task<EntityDetail> Entity(PublishedKey key, CancellationToken cancellationToken = default) =>
        Post<EntityDetail>("api/entities/detail", new EntityDetailRequest(key), cancellationToken);
    public Task<RelationshipDetail> Relationship(RelationshipDetailRequest request, CancellationToken cancellationToken = default) =>
        Post<RelationshipDetail>("api/relationships/detail", request, cancellationToken);
    public Task<TraversalResult> Traverse(TraversalRequest request, CancellationToken cancellationToken = default) =>
        Post<TraversalResult>("api/traverse", request, cancellationToken);
    public Task<ContributionPage> ContributionCollection(ContributionCollectionRequest request,
        CancellationToken cancellationToken = default) =>
        Post<ContributionPage>("api/contributions/read/collection", request, cancellationToken);
    public Task<ContributionRecordPart> ContributionPart(ContributionRecordRequest request,
        CancellationToken cancellationToken = default) =>
        Post<ContributionRecordPart>("api/contributions/read/record", request, cancellationToken);
    public Task<SearchResult> Search(string query) => Post<SearchResult>("api/search", new SearchRequest(query));
    public Task<ImpactSearchResult> ImpactSearch(ImpactSearchRequest request) => Post<ImpactSearchResult>("api/impact/search", request);
    public Task<ImpactPathsResult> ImpactPaths(ImpactPathsRequest request) => Post<ImpactPathsResult>("api/impact/paths", request);
    public Task<C4ViewResult> ImpactView(ImpactViewRequest request) => Post<C4ViewResult>("api/impact/views", request);
    public Task<AssessmentPreview> PreviewAssessment(AssessmentDraftRequest request) => Post<AssessmentPreview>("api/assessments/preview", request);
    public Task<AssessmentSaved> SaveAssessment(AssessmentDraftRequest request) => Post<AssessmentSaved>("api/assessments", request);
    public Task<SavedAssessment> GetAssessment(Guid id) => Get<SavedAssessment>($"api/assessments/{id:D}");
    public Task<AssessmentPage> ListAssessments(string? cursor = null) =>
        Get<AssessmentPage>(cursor is null ? "api/assessments" : $"api/assessments?cursor={Uri.EscapeDataString(cursor)}");
    public Task<AssessmentRevisionPage> Revisions(Guid id, string? cursor = null) =>
        Get<AssessmentRevisionPage>(cursor is null ? $"api/assessments/{id:D}/revisions" : $"api/assessments/{id:D}/revisions?cursor={Uri.EscapeDataString(cursor)}");
    public Task<AssessmentRevision> Revision(Guid id, int version) => Get<AssessmentRevision>($"api/assessments/{id:D}/revisions/{version}");
    public Task<AssessmentSuccessor> Successor(Guid id) => Post<AssessmentSuccessor>($"api/assessments/{id:D}/successor", new { });
    public Task<AssessmentSaved> EditAssessment(Guid id, AssessmentEditRequest request) =>
        Send<AssessmentSaved>(HttpMethod.Put, $"api/assessments/{id:D}", request);
    public Task<HistoryPage> History(Guid? id, string? cursor = null)
    {
        var filters = new List<string>();
        if (id is not null) filters.Add($"contributionId={id:D}");
        if (cursor is not null) filters.Add($"cursor={Uri.EscapeDataString(cursor)}");
        return Get<HistoryPage>(filters.Count == 0 ? "api/history" : $"api/history?{string.Join('&', filters)}");
    }
    public Task<ContributionResult> Annotate(CreateAnnotation request) =>
        Post<ContributionResult>("api/contributions/annotations", request);
    public Task<ContributionResult> Connect(CreateRelationship request) =>
        Post<ContributionResult>("api/contributions/relationships", request);
    public Task<ContributionResult> Edit(Guid id, EditContributionRequest request) =>
        Send<ContributionResult>(HttpMethod.Put, $"api/contributions/{id:D}", request);
    public Task<ContributionResult> Remove(Guid id, int version) =>
        Post<ContributionResult>($"api/contributions/{id:D}/remove", new RemoveContributionRequest(version));
    public Task<ContributionResult> Associate(Guid id, int version, PublishedKey key) =>
        Post<ContributionResult>($"api/contributions/{id:D}/codifications", new CodificationRequest(version, key));
    public Task<ArrangementSaved> CreateArrangement(ArrangementDraft draft, CancellationToken cancellationToken = default) =>
        Post<ArrangementSaved>("api/arrangements", draft, cancellationToken);
    public Task<ArrangementRecord> GetArrangement(Guid id, CancellationToken cancellationToken = default) =>
        Send<ArrangementRecord>(HttpMethod.Get, $"api/arrangements/{id:D}", cancellationToken: cancellationToken);
    public Task<ArrangementSaved> SaveArrangement(Guid id, ArrangementChanges changes, CancellationToken cancellationToken = default) =>
        Send<ArrangementSaved>(HttpMethod.Put, $"api/arrangements/{id:D}", changes, cancellationToken);
    public Task<ArrangementSaved> RenameArrangement(Guid id, RenameArrangementRequest request, CancellationToken cancellationToken = default) =>
        Post<ArrangementSaved>($"api/arrangements/{id:D}/rename", request, cancellationToken);
    // A deletion answers 204 with no body.
    public Task DeleteArrangement(Guid id, DeleteArrangementRequest request, CancellationToken cancellationToken = default) =>
        Exchange(HttpMethod.Post, $"api/arrangements/{id:D}/delete", request, (_, _) => Task.FromResult(true), cancellationToken);
    // B18: marking and clearing a default answer 204 with no body, and marking leaves the arrangement's version as it was.
    public Task MarkDefaultArrangement(Guid id, int expectedVersion, CancellationToken cancellationToken = default) =>
        Exchange(HttpMethod.Post, $"api/arrangements/{id:D}/default", new MarkDefaultRequest(expectedVersion),
            (_, _) => Task.FromResult(true), cancellationToken);
    // R34: a clear names the default the page shows, so it never clears one another manager marked since.
    public Task ClearDefaultArrangement(PublishedKey focus, Guid arrangementId, CancellationToken cancellationToken = default) =>
        Exchange(HttpMethod.Post, "api/arrangements/defaults/clear", new ClearDefaultRequest(focus, arrangementId),
            (_, _) => Task.FromResult(true), cancellationToken);
    public Task<ArrangementOpenPage> OpenArrangement(Guid id, string? cursor, CancellationToken cancellationToken) =>
        Post<ArrangementOpenPage>($"api/arrangements/{id:D}/open", new OpenArrangementRequest(cursor), cancellationToken);
    // B13, B28: the entity's best view (the caller's newest own arrangement, else its default) with every view of it.
    public Task<ArrangementOpenPage> OpenForEntity(PublishedKey focus, CancellationToken cancellationToken) =>
        Post<ArrangementOpenPage>("api/arrangements/open", new OpenForEntityRequest(focus), cancellationToken);
    // B11, R46: the focus filter is the key's storage form, escaped like every other query value.
    public Task<ArrangementPage> ListArrangements(string? q = null, PublishedKey? focus = null, string? cursor = null,
        int? limit = null, CancellationToken cancellationToken = default)
    {
        var filters = new List<string>();
        if (q is not null) filters.Add($"q={Uri.EscapeDataString(q)}");
        if (focus is not null) filters.Add($"focus={Uri.EscapeDataString(focus.StorageKey)}");
        if (cursor is not null) filters.Add($"cursor={Uri.EscapeDataString(cursor)}");
        if (limit is { } count) filters.Add($"limit={count}");
        return Send<ArrangementPage>(HttpMethod.Get, filters.Count == 0 ? "api/arrangements" : $"api/arrangements?{string.Join('&', filters)}",
            cancellationToken: cancellationToken);
    }

    public void Dispose() => http.Dispose();

    private Task<T> Get<T>(string path) => Send<T>(HttpMethod.Get, path);
    private Task<T> Post<T>(string path, object body, CancellationToken cancellationToken = default) =>
        Send<T>(HttpMethod.Post, path, body, cancellationToken);

    private Task<T> Send<T>(HttpMethod method, string path, object? body = null, CancellationToken cancellationToken = default) =>
        Exchange(method, path, body, async (response, token) =>
            (await response.Content.ReadFromJsonAsync<T>(WorkspaceJson.Options, token))!, cancellationToken);

    private async Task<T> Exchange<T>(HttpMethod method, string path, object? body,
        Func<HttpResponseMessage, CancellationToken, Task<T>> read, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
            request.Content = JsonContent.Create(body, options: WorkspaceJson.Options);
        try
        {
            using var response = await http.SendAsync(request, cancellationToken);
            if (response.IsSuccessStatusCode)
                return await read(response, cancellationToken);
            Problem? problem = null;
            try
            {
                problem = await response.Content.ReadFromJsonAsync<Problem>(WorkspaceJson.Options, cancellationToken);
            }
            catch (Exception error) when (error is JsonException or NotSupportedException)
            {
                // Authentication challenges and gateway failures can have no JSON body.
            }

            throw new WorkspaceApiException(response.StatusCode, problem?.Code, problem?.Detail ?? problem?.Title, problem?.Current);
        }
        catch (AccessTokenNotAvailableException)
        {
            throw new WorkspaceApiException(HttpStatusCode.Unauthorized);
        }
        catch (HttpRequestException)
        {
            throw new WorkspaceApiException(HttpStatusCode.ServiceUnavailable, detail: "The workspace could not be reached.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new WorkspaceApiException(HttpStatusCode.ServiceUnavailable, detail: "The workspace request timed out.");
        }
    }

    private sealed record Problem(string? Code, string? Detail, string? Title, RuntimeContribution? Current);
}

public sealed class WorkspaceApiException(HttpStatusCode status, string? code = null, string? detail = null,
    RuntimeContribution? current = null) : Exception(detail ?? $"Workspace request failed ({(int)status}).")
{
    public HttpStatusCode Status { get; } = status;
    public string? Code { get; } = code;
    public RuntimeContribution? Current { get; } = current;
}
