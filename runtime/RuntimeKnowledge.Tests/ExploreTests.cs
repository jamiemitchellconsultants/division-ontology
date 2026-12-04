using System.Collections.Concurrent;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using RuntimeKnowledge.Contracts;
using RuntimeKnowledge.Web.Pages;
using Xunit;
using static RuntimeKnowledge.Tests.GraphExplorerNavigationTests;

namespace RuntimeKnowledge.Tests;

public sealed class ExploreTests
{
    private static readonly PublishedKey Concept = new("fixture/ecommerce", "concept", "https://example.test/ecommerce#Order");
    private static readonly PublishedKey Node = new("fixture/warehouse", "node", "https://example.test/warehouse#Order");

    [Fact]
    public void ALinkWithKindsListsOnlyThoseKindsAndTicksThem()
    {
        var api = new InventoryHandler();
        using var context = GraphTestContext.Create(api);
        context.Services.GetRequiredService<NavigationManager>().NavigateTo("?kind=node&kind=bogus");
        var explore = context.Render<Explore>();

        explore.WaitForAssertion(() => Assert.Contains("Warehouse order", explore.Markup));
        Assert.Equal("/api/inventory?kind=node", api.Requests.Single());
        Assert.True(Box(explore, "node").HasAttribute("checked"));
        Assert.False(Box(explore, "concept").HasAttribute("checked"));
        Assert.DoesNotContain("Ecommerce order", explore.Markup);
    }

    [Fact]
    public void TickingAKindPutsItInTheAddressAndReloadsFromTheFirstPage()
    {
        var api = new InventoryHandler();
        using var context = GraphTestContext.Create(api);
        var navigation = context.Services.GetRequiredService<NavigationManager>();
        var explore = context.Render<Explore>();
        explore.WaitForAssertion(() => Assert.Contains("Ecommerce order", explore.Markup));
        Assert.Equal("/api/inventory", api.Requests.Single());

        Box(explore, "concept").Change(true);
        Assert.EndsWith("?kind=concept", navigation.Uri);
        explore.WaitForAssertion(() => Assert.Equal("/api/inventory?kind=concept", api.Requests.Last()));
        explore.WaitForAssertion(() => Assert.DoesNotContain("Warehouse order", explore.Markup));

        Box(explore, "concept").Change(false);
        Assert.DoesNotContain("kind=", navigation.Uri);
    }

    [Fact]
    public void NextPageKeepsTheKinds()
    {
        var api = new InventoryHandler { NextCursor = "page-2" };
        using var context = GraphTestContext.Create(api);
        context.Services.GetRequiredService<NavigationManager>().NavigateTo("?kind=concept");
        var explore = context.Render<Explore>();
        explore.WaitForAssertion(() => Assert.Contains("Ecommerce order", explore.Markup));

        explore.FindAll("button").Single(button => button.TextContent == "Next page").Click();
        explore.WaitForAssertion(() => Assert.Equal("/api/inventory?cursor=page-2&kind=concept", api.Requests.Last()));
    }

    private static AngleSharp.Dom.IElement Box(IRenderedComponent<Explore> explore, string kind) =>
        explore.Find($"input[data-explore-kind='{kind}']");

    private sealed class InventoryHandler : HttpMessageHandler
    {
        public ConcurrentQueue<string> Requests { get; } = new();
        public string? NextCursor { get; init; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var target = request.RequestUri!.PathAndQuery;
            Requests.Enqueue(target);
            var kinds = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query).GetValues("kind") ?? [];
            var entities = new[] { Entity(Concept, "Ecommerce order"), Entity(Node, "Warehouse order") }
                .Where(entity => kinds.Length == 0 || kinds.Contains(entity.Key.Kind)).ToList();
            return Task.FromResult(Json(new InventoryPage("snapshot", entities, [], [], NextCursor, [])));
        }

        private static PublishedEntity Entity(PublishedKey key, string label) =>
            new(key, label, null, [], new Provenance(key, "commit", "snapshot", null, []));
    }
}
