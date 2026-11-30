using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Amazon.Lambda.Serialization.SystemTextJson;
using RuntimeKnowledge.Api;
using RuntimeKnowledge.Contracts;
using RuntimeKnowledge.Store;
using Xunit;
using Xunit.Abstractions;

namespace RuntimeKnowledge.Tests;

[Trait("Category", "Database")]
public sealed class ContributionPagingTests(ITestOutputHelper output)
{
    private const string Collection = "/api/contributions/read/collection";
    private static readonly CancellationToken None = CancellationToken.None;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DetailAndContinuationReturnEveryAnnotationInIdOrder(bool wide)
    {
        await using var api = await ApiFixture.OpenAsync("Keycloak");
        var s = api.Scenario;
        var ids = await SeedAsync(s, s.A, 123, wide ? new string('x', 128 * 1024) : "Small note");
        using var reader = api.ClientWithToken(["ReadKnowledgeGraph"]);
        var detail = await PostAsync(reader, "/api/entities/detail", new { key = s.A });
        var first = detail.GetProperty("annotationPage");
        var pages = await CollectAsync(reader, s.A, first);
        if (wide) Assert.InRange(first.GetProperty("entries").GetArrayLength(), 1, 49);
        else Assert.Equal(new[] { 50, 50, 23 }, pages.Select(page => page.GetProperty("entries").GetArrayLength()));
        Assert.Equal(ids, pages.SelectMany(Ids));
        Assert.All(pages.SelectMany(page => page.GetProperty("entries").EnumerateArray()), entry =>
            Assert.Equal(s.A, entry.GetProperty("contribution").GetProperty("annotation")
                .GetProperty("targetProvenance").GetProperty("key").Deserialize<PublishedKey>(WorkspaceJson.Options)));

        var cursor = Cursor(first)!;
        var lambda = api.CreateLambdaHost();
        await AssertMeasuredAsync(lambda, reader, "/api/entities/detail", new EntityDetailRequest(s.A), detail, output);
        await AssertMeasuredAsync(lambda, reader, Collection, new ContributionCollectionRequest("annotations", s.A, cursor),
            pages[1], output);
        await CountRefusalAsync(api.CreateClient(), s.A, cursor, HttpStatusCode.Unauthorized, "authenticationRequired");
        await CountRefusalAsync(api.ClientWithToken([]), s.A, cursor, HttpStatusCode.Forbidden, "roleRequired");
        await new ContributionStore(s.Db).ApplyAsync(s.Actor, new CreateAnnotation(s.A, "businessExplanation", "Change"), None);
        await CountRefusalAsync(api.ClientWithToken(["ReadKnowledgeGraph"]), s.B, cursor, HttpStatusCode.UnprocessableEntity, "invalidCursor");
        await CountRefusalAsync(api.ClientWithToken(["ReadKnowledgeGraph"]), s.A, cursor, HttpStatusCode.Conflict, "staleCursor");
    }

    [Fact]
    public async Task PublishedRelationshipDetailAndContinuationReturnEveryCodification()
    {
        await using var api = await ApiFixture.OpenAsync("Keycloak");
        var s = api.Scenario;
        var writes = new ContributionStore(s.Db);
        var ids = new List<Guid>();
        for (var index = 0; index < 123; index++)
        {
            var edge = await writes.ApplyAsync(s.Actor,
                new CreateRelationship(s.A, s.B, RelationshipMeaning.Published(Scenario.KeyType)), None);
            await writes.ApplyAsync(s.Actor, new AssociateCodification(edge.Id, edge.Version, s.PublishedEdge), None);
            ids.Add(edge.Id);
        }
        using var reader = api.ClientWithToken(["ReadKnowledgeGraph"]);
        var detail = await PostAsync(reader, "/api/relationships/detail", new { key = s.PublishedEdge });
        var pages = await CollectAsync(reader, s.PublishedEdge, detail.GetProperty("relationship").GetProperty("codificationPage"),
            "codifications");
        Assert.Equal(new[] { 50, 50, 23 }, pages.Select(page => page.GetProperty("entries").GetArrayLength()));
        Assert.Equal(ids.Order(), pages.SelectMany(Ids));
    }

    [Fact]
    public async Task RuntimeRelationshipDetailIsMeasuredAndRefusedOverTheBudgetOnBothHosts()
    {
        await using var api = await ApiFixture.OpenAsync("Keycloak");
        var s = api.Scenario;
        var writes = new ContributionStore(s.Db);
        var small = await writes.ApplyAsync(s.Actor, new CreateRelationship(s.A, s.B,
            RelationshipMeaning.Custom("Feeds", "Small explanation.")), None);
        var large = await writes.ApplyAsync(s.Actor, new CreateRelationship(s.A, s.B,
            RelationshipMeaning.Custom("Feeds", new string('"', 3 * 1024 * 1024))), None);
        using var reader = api.ClientWithToken(["ReadKnowledgeGraph"]);
        var lambda = api.CreateLambdaHost();

        var detail = await PostAsync(reader, "/api/relationships/detail", new { runtimeId = small.Id });
        await AssertMeasuredAsync(lambda, reader, "/api/relationships/detail", new RelationshipDetailRequest(RuntimeId: small.Id),
            detail, output);

        using (var response = await reader.PostAsJsonAsync("/api/relationships/detail", new { runtimeId = large.Id }))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
            using var body = await response.Content.ReadFromJsonAsync<JsonDocument>();
            Assert.Equal("responseBudgetExceeded", body!.RootElement.GetProperty("code").GetString());
        }
        var gatewayRequest = ContributionResponseBudgetTests.Request("/api/relationships/detail",
            JsonSerializer.Serialize(new RelationshipDetailRequest(RuntimeId: large.Id), WorkspaceJson.Options),
            reader.DefaultRequestHeaders.Authorization?.ToString());
        var refused = await lambda.FunctionHandlerAsync(gatewayRequest, new ContributionResponseBudgetTests.FixtureContext());
        Assert.Equal(422, refused.StatusCode);
        Assert.Contains("responseBudgetExceeded", refused.Body);
    }

    [Fact]
    public async Task GraphUsesOneBudgetAndAnIndependentCursorForADeferredOwner()
    {
        await using var api = await ApiFixture.OpenAsync("Keycloak", async s =>
        {
            var snapshot = s.Bundles.AddSnapshot("initial", publishedEdgeCount: 105);
            await s.Store.StageAsync(snapshot, None);
            await s.Store.ActivateAsync(snapshot, None);
        });
        var s = api.Scenario;
        await SeedAsync(s, s.A, 50, new string('x', 35 * 1024) + new string('\\', 35 * 1024));
        var expectedDeferred = await SeedAsync(s, s.B, 50, new string('"', 70 * 1024));
        using var reader = api.ClientWithToken(["ReadKnowledgeGraph"]);
        var request = new TraversalRequest(s.A);
        var graph = await PostAsync(reader, "/api/traverse", request);
        await AssertMeasuredAsync(api.CreateLambdaHost(), reader, "/api/traverse", request, graph, output);
        var secondOwner = Assert.Single(graph.GetProperty("entities").EnumerateArray(), entity =>
            entity.GetProperty("key").Deserialize<PublishedKey>(WorkspaceJson.Options) == s.B);
        var deferred = secondOwner.GetProperty("annotationPage");
        Assert.Empty(Ids(deferred));
        Assert.NotNull(Cursor(deferred));
        Assert.Equal(100, graph.GetProperty("paths").GetArrayLength());
        var graphCursor = graph.GetProperty("nextCursor").GetString();
        Assert.NotNull(graphCursor);
        Assert.Equal(expectedDeferred, (await CollectAsync(reader, s.B, deferred)).SelectMany(Ids));
        var originalGraph = await PostAsync(reader, "/api/traverse", request);
        Assert.Equal(graphCursor, originalGraph.GetProperty("nextCursor").GetString());
        var nextGraph = await PostAsync(reader, "/api/traverse", request with { Cursor = graphCursor });
        Assert.Equal(5, nextGraph.GetProperty("paths").GetArrayLength());
        await s.ActivateAsync("changed");
        await CountRefusalAsync(api.ClientWithToken(["ReadKnowledgeGraph"]), s.B, Cursor(deferred)!, HttpStatusCode.Conflict, "staleCursor");
    }

    private static async Task<Guid[]> SeedAsync(Scenario s, PublishedKey key, int count, string text)
    {
        var writes = new ContributionStore(s.Db);
        var ids = new List<Guid>();
        for (var i = 0; i < count; i++)
            ids.Add((await writes.ApplyAsync(s.Actor, new CreateAnnotation(key, "businessExplanation", text), None)).Id);
        return ids.OrderBy(id => id.ToString("D"), StringComparer.Ordinal).ToArray();
    }

    internal static async Task<JsonElement> PostAsync(HttpClient client, string route, object request)
    {
        using var response = await client.PostAsJsonAsync(route, request, WorkspaceJson.Options);
        response.EnsureSuccessStatusCode();
        var bytes = await response.Content.ReadAsByteArrayAsync();
        var headers = response.Headers.Concat(response.Content.Headers)
            .Where(header => !header.Key.Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(header => header.Key, header => string.Join(",", header.Value), StringComparer.OrdinalIgnoreCase);
        Assert.True(new ContributionResponseBudget().Fits(bytes, headers, (int)response.StatusCode));
        using var json = JsonDocument.Parse(bytes);
        return json.RootElement.Clone();
    }

    [Theory]
    [InlineData("UPDATE workspace_projection.contribution_wire_parts SET bytes = overlay(bytes PLACING '\\x20'::bytea FROM 1 FOR 1)")]
    [InlineData("DELETE FROM workspace_projection.contribution_wire_parts WHERE ordinal = 0")]
    [InlineData("UPDATE workspace_projection.contribution_wire_records SET sha256 = repeat('0', 64)")]
    [InlineData("UPDATE workspace_projection.contribution_wire_records SET part_count = part_count + 1")]
    public async Task DetailRefusesAnInlineRecordThatFailsItsIntegrityCheck(string damage)
    {
        await using var api = await ApiFixture.OpenAsync("Keycloak");
        var s = api.Scenario;
        await SeedAsync(s, s.A, 1, "Small note");
        using var reader = api.ClientWithToken(["ReadKnowledgeGraph"]);
        await PostAsync(reader, "/api/entities/detail", new { key = s.A });
        await using (var db = await s.Db.OpenAsync(None))
        await using (var command = new Npgsql.NpgsqlCommand(damage, db))
            Assert.Equal(1, await command.ExecuteNonQueryAsync(None));
        using var response = await reader.PostAsJsonAsync("/api/entities/detail", new { key = s.A });
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.DoesNotContain("Small note", await response.Content.ReadAsStringAsync());
    }

    internal static async Task AssertMeasuredAsync(LambdaHosting host, HttpClient reader, string route, object request,
        JsonElement expected, ITestOutputHelper output)
    {
        var invocation = new ContributionResponseBudgetTests.FixtureContext(Guid.NewGuid().ToString("D"));
        var gatewayRequest = ContributionResponseBudgetTests.Request(route, JsonSerializer.Serialize(request, WorkspaceJson.Options),
            reader.DefaultRequestHeaders.Authorization?.ToString());
        var response = await host.FunctionHandlerAsync(gatewayRequest, invocation);
        Assert.Equal(200, response.StatusCode);
        Assert.Equal(invocation.AwsRequestId, response.Headers[ContributionResponseBudget.InvocationHeader]);
        using var marshalled = new MemoryStream();
        new DefaultLambdaJsonSerializer().Serialize(response, marshalled);
        using var metadata = JsonDocument.Parse(Assert.Single(invocation.Messages));
        var measured = metadata.RootElement;
        Assert.Equal(invocation.AwsRequestId, measured.GetProperty("requestId").GetString());
        Assert.Equal(response.StatusCode, measured.GetProperty("statusCode").GetInt32());
        Assert.Equal(marshalled.Length, measured.GetProperty("envelopeBytes").GetInt64());
        Assert.InRange(marshalled.Length, 1, ContributionResponseBudget.MaxBytes);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(response.Body), JsonNode.Parse(expected.GetRawText())));
        output.WriteLine(JsonSerializer.Serialize(new
        {
            environment = "local",
            transport = "lambda",
            simulated = true,
            measurement = measured,
            parityDigest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(response.Body)))
        }, WorkspaceJson.Options));
    }

    private static async Task<IReadOnlyList<JsonElement>> CollectAsync(HttpClient client, PublishedKey target,
        JsonElement first, string kind = "annotations")
    {
        var pages = new List<JsonElement> { first };
        var seen = new HashSet<string>();
        while (Cursor(pages[^1]) is { } cursor)
        {
            Assert.True(seen.Add(cursor));
            pages.Add(await PostAsync(client, Collection, new { kind, target, cursor }));
            Assert.NotEmpty(Ids(pages[^1]));
        }
        return pages;
    }

    private static IEnumerable<Guid> Ids(JsonElement page) =>
        page.GetProperty("entries").EnumerateArray().Select(entry => entry.GetProperty("id").GetGuid());
    private static string? Cursor(JsonElement page) =>
        page.TryGetProperty("nextCursor", out var cursor) ? cursor.GetString() : null;

    private static async Task CountRefusalAsync(HttpClient client, PublishedKey target, string cursor,
        HttpStatusCode expected, string code)
    {
        using (client)
        using (var response = await client.PostAsJsonAsync(Collection, new { kind = "annotations", target, cursor }))
        {
            Assert.Equal(expected, response.StatusCode);
            using var body = await response.Content.ReadFromJsonAsync<JsonDocument>();
            Assert.Equal(code, body!.RootElement.GetProperty("code").GetString());
            Assert.False(body.RootElement.TryGetProperty("entries", out _));
        }
    }
}
