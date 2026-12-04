using System.Net;
using System.Net.Http.Json;
using RuntimeKnowledge.Contracts;
using Xunit;

namespace RuntimeKnowledge.Tests;

public sealed class InventoryApiTests
{
    private static readonly string[] Read = ["ReadKnowledgeGraph"];

    [Fact]
    public async Task TheKindFilterNarrowsThePageAndTheNextLinkKeepsIt()
    {
        await using var api = await ApiFixture.OpenAsync("Keycloak", scenario => scenario.ActivateAsync("initial"));
        var client = api.ClientWithToken(Read);

        using var first = await client.GetAsync("/api/inventory?kind=node&kind=concept&limit=1");
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var page = (await first.Content.ReadFromJsonAsync<InventoryPage>(WorkspaceJson.Options))!;
        Assert.All(page.Entities, entity => Assert.Contains(entity.Key.Kind, new[] { "node", "concept" }));
        Assert.Empty(page.Relationships);
        Assert.NotNull(page.NextCursor);
        var links = first.Headers.TryGetValues("Link", out var values) ? string.Join(",", values) : "";
        Assert.Contains($"</api/inventory?cursor={Uri.EscapeDataString(page.NextCursor!)}&limit=1&kind=node&kind=concept>; rel=\"next\"", links);

        using var unknown = await client.GetAsync("/api/inventory?kind=assertion");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, unknown.StatusCode);
        Assert.Contains("invalidKind", await unknown.Content.ReadAsStringAsync());
    }
}
