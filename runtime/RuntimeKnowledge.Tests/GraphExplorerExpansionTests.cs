using System.Net;
using Bunit;
using RuntimeKnowledge.Contracts;
using RuntimeKnowledge.Web.Components;
using RuntimeKnowledge.Web.Pages;
using RuntimeKnowledge.Web.Services;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static RuntimeKnowledge.Tests.GraphExplorerNavigationTests;

namespace RuntimeKnowledge.Tests;

public sealed class GraphExplorerExpansionTests
{
    private static readonly PublishedKey Ecommerce = new("fixture/ecommerce", "concept", "https://example.test/ecommerce#Order");
    private static readonly PublishedKey Warehouse = new("fixture/warehouse", "node", "https://example.test/warehouse#Order");

    [Fact]
    public async Task OpenDrawsTheFirstPageThenExpandsOneHopWithNoClick()
    {
        var held = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var api = new ReadHandler((request, _) => request.Start == Warehouse ? held.Task
            : Task.FromResult(Json(Page(Ecommerce, label: "Handoff"))));
        using var context = GraphTestContext.Create(api);
        var graph = Render(context);
        graph.WaitForAssertion(() => Assert.Contains("Handoff", graph.Find("li[data-graph-edge]").TextContent));
        Assert.Single(api.Requests);
        Assert.Equal("Filling in the graph…", graph.Find("[data-graph-expansion]").TextContent);

        await Offer(graph, Warehouse);
        graph.WaitForAssertion(() => Assert.Contains(api.Requests, request => request == new TraversalRequest(Warehouse, "both", 1, false)));
        Assert.Contains("Handoff", graph.Find("li[data-graph-edge]").TextContent);
        held.SetResult(Json(Page(Warehouse)));
        graph.WaitForAssertion(() => Assert.Equal("Everything reachable from here is loaded.", graph.Find("[data-graph-expansion]").TextContent));
    }

    [Fact]
    public async Task EachStopStateIsAnnouncedInTheStatusRegion()
    {
        using var context = GraphTestContext.Create(new ReadHandler((request, _) => Task.FromResult(Json(Page(Ecommerce, label: "Handoff")))));
        var graph = Render(context);
        graph.WaitForAssertion(() => Assert.Contains("Handoff", graph.Markup));
        await Offer(graph);
        graph.WaitForAssertion(() => Assert.Equal("The visible area is loaded. Zoom out or pan to see more.", Status(graph)));
        Assert.Equal("polite", graph.Find("[data-graph-expansion]").GetAttribute("aria-live"));
        Assert.Equal("status", graph.Find("[data-graph-expansion]").GetAttribute("role"));
    }

    [Fact]
    public async Task ReachingTheCapShowsTheSizeLimit()
    {
        var api = new ReadHandler((request, _) => Task.FromResult(Json(Page(request.Start, label: "Handoff"))));
        using var context = GraphTestContext.Create(api);
        context.Services.AddSingleton(new GraphExpansionOptions(LoadedNodeCap: 2));
        var graph = Render(context);
        graph.WaitForAssertion(() => Assert.Contains("Handoff", graph.Markup));
        await Offer(graph, Warehouse);
        graph.WaitForAssertion(() => Assert.Equal("The graph has reached its size limit.", Status(graph)));
    }

    [Fact]
    public async Task AFailedExpansionOffersRetryAndRecovers()
    {
        var fail = true;
        var api = new ReadHandler((request, _) => Task.FromResult(request.Start == Warehouse
            ? fail ? Problem(HttpStatusCode.ServiceUnavailable, "unavailable") : Json(Page(Warehouse))
            : Json(Page(Ecommerce, label: "Handoff"))));
        using var context = GraphTestContext.Create(api);
        var graph = Render(context);
        graph.WaitForAssertion(() => Assert.Contains("Handoff", graph.Markup));
        await Offer(graph, Warehouse);
        graph.WaitForAssertion(() => Assert.Equal("Some of the graph could not be loaded.", Status(graph)));
        fail = false;
        Button(graph, "Retry").Click();
        graph.WaitForAssertion(() => Assert.Equal("Everything reachable from here is loaded.", Status(graph)));
        Assert.Equal(2, api.Requests.Count(request => request.Start == Warehouse));
    }

    [Fact]
    public async Task ASnapshotChangeOffersReload()
    {
        var api = new ReadHandler((request, _) => Task.FromResult(Json(request.Start == Warehouse
            ? Page(Warehouse) with { SnapshotId = "newer" }
            : Page(Ecommerce, label: "Handoff"))));
        using var context = GraphTestContext.Create(api);
        var graph = Render(context);
        graph.WaitForAssertion(() => Assert.Contains("Handoff", graph.Markup));
        await Offer(graph, Warehouse);
        graph.WaitForAssertion(() => Assert.Equal("These graph results have changed.", Status(graph)));
        Button(graph, "Reload").Click();
        graph.WaitForAssertion(() => Assert.Equal(2, api.Requests.Count(request => request.Start == Ecommerce)));
    }

    [Fact]
    public async Task ABusyNodeLoadsMoreFromItsOwnCursorAndKeepsTheFocus()
    {
        var api = new ReadHandler((request, _) => Task.FromResult(Json(request.Start == Warehouse
            ? Page(Warehouse, request.Cursor is null ? "w1" : null)
            : Page(Ecommerce, label: "Handoff"))));
        using var context = GraphTestContext.Create(api);
        var graph = Render(context);
        graph.WaitForAssertion(() => Assert.Contains("Handoff", graph.Markup));
        await Offer(graph, Warehouse);
        graph.WaitForAssertion(() => Assert.Equal(2, api.Requests.Count));
        graph.WaitForElement("button[data-graph-inspect-node]").Click();
        var nodes = graph.FindAll("button[data-graph-inspect-node]");
        var instance = graph.FindComponent<GraphDiagram>().Instance;
        await graph.InvokeAsync(() => instance.InspectGraphItem(WorkspaceLinks.GraphNodeId(Warehouse)));
        graph.WaitForAssertion(() => Assert.NotNull(graph.Find("button[data-graph-load-more-node]")));
        graph.Find("button[data-graph-load-more-node]").Click();
        graph.WaitForAssertion(() => Assert.Contains(api.Requests, request => request == new TraversalRequest(Warehouse, "both", 1, false, "w1")));
        Assert.Contains(Ecommerce.SourceId, graph.Find("h1").TextContent);
    }

    [Fact]
    public async Task ADirectionChangeDropsALateCompletion()
    {
        var held = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var api = new ReadHandler((request, _) => request.Start == Warehouse ? held.Task
            : Task.FromResult(Json(Page(Ecommerce, label: request.Direction))));
        using var context = GraphTestContext.Create(api);
        var graph = Render(context);
        graph.WaitForAssertion(() => Assert.Contains("both", graph.Find("li[data-graph-edge]").TextContent));
        await Offer(graph, Warehouse);
        graph.WaitForAssertion(() => Assert.Equal(2, api.Requests.Count));
        graph.Find("select").Change("incoming");
        graph.WaitForAssertion(() => Assert.Contains("incoming", graph.Find("li[data-graph-edge]").TextContent));
        held.SetResult(Json(Page(Warehouse, label: "Late")));
        await Task.Delay(100);
        Assert.DoesNotContain("Late", graph.Markup);
        Assert.Equal(3, api.Requests.Count);
    }

    [Fact]
    public async Task WithTheDiagramUnavailableTheListShowsTheFirstPageAndNothingElseIsRequested()
    {
        var api = new ReadHandler((request, _) => Task.FromResult(Json(Page(request.Start, label: "Handoff"))));
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupUnavailableDiagram(context);
        var graph = Render(context);
        graph.WaitForAssertion(() => Assert.Equal("The diagram is unavailable. Use the list of connections.", Status(graph)));
        Assert.Contains("Handoff", graph.Find("li[data-graph-edge]").TextContent);
        await Task.Delay(100);
        Assert.Single(api.Requests);
    }

    [Fact]
    public async Task AfterFollowTheStatusSaysFillingUntilTheNewViewReports()
    {
        var api = new ReadHandler((request, _) => Task.FromResult(Json(request.Start == Ecommerce
            ? Chain(Ecommerce, (Ecommerce, Warehouse))
            : Chain(Warehouse, (Ecommerce, Warehouse), (Warehouse, Carrier)))));
        using var context = GraphTestContext.Create(api);
        var diagram = GraphTestContext.SetupDiagram(context);
        diagram.Setup<GraphDiagram.GraphViewport>("captureViewport").SetResult(new(new(0, 0), 1));
        var graph = Render(context);
        graph.WaitForAssertion(() => Assert.Single(graph.FindAll("li[data-graph-edge]")));
        await Offer(graph, Warehouse);
        graph.WaitForAssertion(() => Assert.Contains(api.Requests, request => request.Start == Warehouse));
        await Offer(graph);
        graph.WaitForAssertion(() => Assert.Equal("The visible area is loaded. Zoom out or pan to see more.", Status(graph)));
        var requests = api.Requests.Count;

        graph.Find($"button[data-graph-follow='{WorkspaceLinks.GraphNodeId(Warehouse)}']").Click();
        graph.WaitForAssertion(() => Assert.Contains(Warehouse.SourceId, graph.Find("h1").TextContent));
        Assert.Equal("Filling in the graph…", Status(graph));
        await Offer(graph);
        graph.WaitForAssertion(() => Assert.Equal("The visible area is loaded. Zoom out or pan to see more.", Status(graph)));

        graph.Find($"button[data-graph-follow='{WorkspaceLinks.GraphNodeId(Ecommerce)}']").Click();
        graph.WaitForAssertion(() => Assert.Contains(Ecommerce.SourceId, graph.Find("h1").TextContent));
        Assert.Equal("Filling in the graph…", Status(graph));
        Button(graph, "Back").Click();
        graph.WaitForAssertion(() => Assert.Contains(Warehouse.SourceId, graph.Find("h1").TextContent));
        Assert.Equal("The visible area is loaded. Zoom out or pan to see more.", Status(graph));
        Assert.Equal(requests, api.Requests.Count);
    }

    private static readonly PublishedKey Carrier = new("fixture/carrier", "node", "https://example.test/carrier#Parcel");

    private static TraversalResult Chain(PublishedKey start, params (PublishedKey From, PublishedKey To)[] links) =>
        new("snapshot", [.. links.Select(link => new TraversalPath([new TraversalStep(
                new PublishedKey(link.From.SourceId, "assertion", $"https://example.test/edges/{link.From.SourceId}-{link.To.SourceId}"),
                null, link.From, link.To, "Handoff", link.From == start ? "outgoing" : "incoming", "published",
                Origin(link.From))]))],
            [], false,
            [.. links.SelectMany(link => new[] { link.From, link.To }).Prepend(start).Distinct()
                .Select(key => new TraversalEntity(key, key.SourceId, Origin(key), true, ContributionPage.Empty))], null);

    private static Provenance Origin(PublishedKey key) => new(key, "commit", "snapshot", null, []);

    [Fact]
    public async Task AHopCountInTheLinkStopsExpansionAtThatDepth()
    {
        var api = new ReadHandler((request, _) => Task.FromResult(Json(Page(Ecommerce, label: "Handoff"))));
        using var context = GraphTestContext.Create(api);
        var graph = RenderWithHops(context, "1");
        graph.WaitForAssertion(() => Assert.Contains("Handoff", graph.Markup));
        Assert.Equal("1", graph.Find("select[data-graph-hops]").GetAttribute("value"));
        await Offer(graph, Warehouse);
        graph.WaitForAssertion(() => Assert.Equal("Everything within 1 hop of the focus is loaded.", Status(graph)));
        Assert.DoesNotContain(api.Requests, request => request.Start == Warehouse);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("0")]
    [InlineData("9")]
    [InlineData("two")]
    public async Task ALinkWithoutAValidHopCountHasNoLimit(string? value)
    {
        var api = new ReadHandler((request, _) => Task.FromResult(Json(Page(request.Start, label: "Handoff"))));
        using var context = GraphTestContext.Create(api);
        var graph = RenderWithHops(context, value);
        graph.WaitForAssertion(() => Assert.Contains("Handoff", graph.Markup));
        Assert.Equal("", graph.Find("select[data-graph-hops]").GetAttribute("value"));
        await Offer(graph, Warehouse);
        graph.WaitForAssertion(() => Assert.Contains(api.Requests, request => request.Start == Warehouse));
    }

    [Fact]
    public async Task ChoosingAHopCountRestartsTheGraphAndPutsTheCountInTheAddress()
    {
        var api = new ReadHandler((request, _) => Task.FromResult(Json(Page(Ecommerce, label: "Handoff"))));
        using var context = GraphTestContext.Create(api);
        var navigation = context.Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>();
        var graph = Render(context);
        graph.WaitForAssertion(() => Assert.Contains("Handoff", graph.Markup));
        var reads = api.Requests.Count(request => request.Start == Ecommerce);

        graph.Find("select[data-graph-hops]").Change("1");
        graph.WaitForAssertion(() => Assert.Equal(reads + 1, api.Requests.Count(request => request.Start == Ecommerce)));
        Assert.Contains("hops=1", navigation.Uri);
        await Offer(graph, Warehouse);
        graph.WaitForAssertion(() => Assert.Equal("Everything within 1 hop of the focus is loaded.", Status(graph)));

        graph.Find("select[data-graph-hops]").Change("");
        graph.WaitForAssertion(() => Assert.DoesNotContain("hops=", navigation.Uri));
    }

    private static IRenderedComponent<GraphExplorer> RenderWithHops(BunitContext context, string? hops)
    {
        var navigation = context.Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>();
        var address = WorkspaceLinks.Graph(Ecommerce);
        navigation.NavigateTo(hops is null ? address : $"{address}?hops={Uri.EscapeDataString(hops)}");
        return Render(context);
    }

    private static string Status(IRenderedComponent<GraphExplorer> graph) => graph.Find("[data-graph-expansion]").TextContent;

    private static async Task Offer(IRenderedComponent<GraphExplorer> graph, params PublishedKey[] inside)
    {
        var instance = graph.FindComponent<GraphDiagram>().Instance;
        var exploration = instance.Exploration;
        var ids = inside.Select(WorkspaceLinks.GraphNodeId).ToArray();
        await graph.InvokeAsync(() => instance.ExpansionCandidates(exploration.Generation, exploration.Revision, ids, true));
    }
}
