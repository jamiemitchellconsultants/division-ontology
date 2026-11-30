using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.WebUtilities;
using RuntimeKnowledge.Contracts;
using RuntimeKnowledge.Store;
using Xunit;
using Xunit.Abstractions;
using static RuntimeKnowledge.Store.WorkspaceSql;

namespace RuntimeKnowledge.Tests;

[Trait("Category", "Database")]
public sealed class ContributionRecordReadTests(ITestOutputHelper output)
{
    private const string Route = "/api/contributions/read/record";
    private static readonly CancellationToken None = CancellationToken.None;

    [Fact]
    public async Task OversizedAnnotationResumesAtTheSamePartAndRetainsOneRevision()
    {
        await using var api = await ApiFixture.OpenAsync("Keycloak");
        var s = api.Scenario;
        var store = new ContributionStore(s.Db);
        var original = await store.ApplyAsync(s.Actor,
            new CreateAnnotation(s.A, "businessExplanation", "split-marker"), None);
        int prefix;
        await using (var connection = await s.Db.OpenAsync(None))
        await using (var tx = await connection.BeginTransactionAsync(None))
        {
            var state = await ReadStateAsync(tx, None);
            var part = await ContributionReadStore.ReadPartAsync(tx, state.Generation, original.Id, original.Version, 0, None);
            prefix = part!.Bytes.AsSpan().IndexOf("split-marker"u8);
            Assert.True(prefix >= 0);
        }
        var text = new string('x', 256 * 1024 - prefix - 1) + "é" + new string('x', 5 * 1024 * 1024);
        var edited = await store.ApplyAsync(s.Actor,
            new EditAnnotation(original.Id, original.Version, "businessExplanation", text), None);
        var authoritative = await store.FindAsync(edited.Id, None);
        await store.ApplyAsync(s.Actor, new CreateAnnotation(s.A, "businessExplanation", "A second entry"), None);

        using var reader = api.ClientWithToken(["ReadKnowledgeGraph"]);
        using var anonymous = api.CreateClient();
        using var noRole = api.ClientWithToken([]);
        var detail = await ContributionPagingTests.PostAsync(reader, "/api/entities/detail", new EntityDetailRequest(s.A));
        var entries = detail.GetProperty("annotationPage").GetProperty("entries").EnumerateArray().ToArray();
        Assert.Equal(2, entries.Length);
        var reference = Assert.Single(entries, entry => entry.GetProperty("id").GetGuid() == edited.Id);
        Assert.False(reference.TryGetProperty("contribution", out _));
        var request = new ContributionRecordRequest("annotations", s.A, edited.Id, edited.Version,
            reference.GetProperty("openToken").GetString()!);
        await RefusedAsync(anonymous, request, HttpStatusCode.Unauthorized, "authenticationRequired");
        await RefusedAsync(noRole, request, HttpStatusCode.Forbidden, "roleRequired");
        await RefusedAsync(reader, request with { Revision = 1 }, HttpStatusCode.UnprocessableEntity, "invalidCursor");
        await RefusedAsync(reader, request with { Target = s.B }, HttpStatusCode.UnprocessableEntity, "invalidCursor");
        await RefusedAsync(reader, request with { Token = ChangeOrdinal(request.Token, 1000) },
            HttpStatusCode.UnprocessableEntity, "invalidCursor");

        using var reconstructed = new MemoryStream();
        var first = await ReadAsync(request);
        Assert.Equal(0, first.Ordinal);
        Assert.Equal(256 * 1024, first.Base64.Length);
        Assert.Equal(0xC3, first.Base64[^1]);
        await reconstructed.WriteAsync(first.Base64);
        var secondRequest = request with { Token = first.NextToken! };
        await RefusedAsync(anonymous, secondRequest, HttpStatusCode.Unauthorized, "authenticationRequired");
        await RefusedAsync(noRole, secondRequest, HttpStatusCode.Forbidden, "roleRequired");
        var second = await ReadAsync(secondRequest);
        await ContributionPagingTests.AssertMeasuredAsync(api.CreateLambdaHost(), reader, Route, secondRequest,
            JsonSerializer.SerializeToElement(second, WorkspaceJson.Options), output);
        var retry = await ReadAsync(secondRequest);
        Assert.Equal(1, retry.Ordinal);
        Assert.Equal(second.Base64, retry.Base64);
        Assert.Equal(0xA9, retry.Base64[0]);
        var partRead = retry;
        var ordinal = 1;
        while (true)
        {
            Assert.Equal(ordinal++, partRead.Ordinal);
            await reconstructed.WriteAsync(partRead.Base64);
            if (partRead.NextToken is not { } next) break;
            partRead = await ReadAsync(request with { Token = next });
        }
        var wire = reconstructed.ToArray();
        Assert.Equal(first.TotalBytes, wire.LongLength);
        var reconstructedDigest = Convert.ToHexStringLower(SHA256.HashData(wire));
        Assert.Equal(first.Sha256, reconstructedDigest);
        Assert.True(JsonNode.DeepEquals(JsonSerializer.SerializeToNode(authoritative, WorkspaceJson.Options), JsonNode.Parse(wire)));
        output.WriteLine(JsonSerializer.Serialize(new
        {
            environment = "local", simulated = true, family = "oversized-record",
            totalBytes = wire.LongLength, reconstructedDigest, partCount = ordinal
        }, WorkspaceJson.Options));

        await s.ActivateAsync("changed");
        await RefusedAsync(reader, secondRequest, HttpStatusCode.Conflict, "staleCursor");
        var reloaded = await ContributionPagingTests.PostAsync(reader, "/api/entities/detail", new EntityDetailRequest(s.A));
        var reopened = Assert.Single(reloaded.GetProperty("annotationPage").GetProperty("entries").EnumerateArray(),
            entry => entry.GetProperty("id").GetGuid() == edited.Id);
        var newRequest = request with { Token = reopened.GetProperty("openToken").GetString()! };
        Assert.NotEqual(request.Token, newRequest.Token);
        Assert.Equal(first.Base64, (await ReadAsync(newRequest)).Base64);
        await store.ApplyAsync(s.Actor, new EditAnnotation(edited.Id, edited.Version, "businessExplanation", "New revision"), None);
        await RefusedAsync(reader, newRequest, HttpStatusCode.Conflict, "staleCursor");
        var current = await ContributionPagingTests.PostAsync(reader, "/api/entities/detail", new EntityDetailRequest(s.A));
        var newer = Assert.Single(current.GetProperty("annotationPage").GetProperty("entries").EnumerateArray(),
            entry => entry.GetProperty("id").GetGuid() == edited.Id);
        Assert.Equal(edited.Version + 1, newer.GetProperty("revision").GetInt32());

        async Task<ContributionRecordPart> ReadAsync(ContributionRecordRequest part) =>
            (await ContributionPagingTests.PostAsync(reader, Route, part)).Deserialize<ContributionRecordPart>(WorkspaceJson.Options)!;
    }

    private static string ChangeOrdinal(string token, int ordinal)
    {
        var cursor = JsonNode.Parse(WebEncoders.Base64UrlDecode(token))!.AsObject();
        cursor["ordinal"] = ordinal;
        return WebEncoders.Base64UrlEncode(JsonSerializer.SerializeToUtf8Bytes(cursor));
    }

    private static async Task RefusedAsync(HttpClient reader, ContributionRecordRequest request, HttpStatusCode status, string code)
    {
        using var response = await reader.PostAsJsonAsync(Route, request);
        Assert.Equal(status, response.StatusCode);
        using var problem = await response.Content.ReadFromJsonAsync<JsonDocument>();
        Assert.Equal(code, problem!.RootElement.GetProperty("code").GetString());
        Assert.False(problem.RootElement.TryGetProperty("base64", out _));
    }
}
