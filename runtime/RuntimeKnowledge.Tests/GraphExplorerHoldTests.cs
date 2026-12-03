using System.Text.Json;
using Bunit;
using Microsoft.AspNetCore.Components.Web;
using RuntimeKnowledge.Contracts;
using RuntimeKnowledge.Web.Pages;
using RuntimeKnowledge.Web.Components;
using RuntimeKnowledge.Web.Services;
using Xunit;
using static RuntimeKnowledge.Tests.GraphExplorerNavigationTests;

namespace RuntimeKnowledge.Tests;

public sealed class GraphExplorerHoldTests
{
    private static readonly PublishedKey Ecommerce = new("fixture/ecommerce", "concept", "https://example.test/ecommerce#Order");
    private static readonly PublishedKey Warehouse = new("fixture/warehouse", "node", "https://example.test/warehouse#Order");
    private static readonly string WarehouseId = WorkspaceLinks.GraphNodeId(Warehouse);

    private static ReadHandler Api() => new((request, _) => Task.FromResult(Json(Page(request.Start, label: request.Direction))));

    private static JsonElement Model(BunitJSModuleInterop canvas, int index) =>
        JsonSerializer.SerializeToElement(canvas.Invocations["render"][index].Arguments[0], new JsonSerializerOptions(JsonSerializerDefaults.Web));

    private static JsonElement Held(JsonElement model) => model.GetProperty("held");

    private static Task Move(IRenderedComponent<GraphExplorer> graph, string id, double x, double y)
    {
        var instance = graph.FindComponent<GraphDiagram>().Instance;
        return graph.InvokeAsync(() => instance.NodesMoved([new GraphDiagram.MovedNode(id, x, y)]));
    }

    [Fact]
    public async Task ADragIsHeldAndTheNextRenderCarriesIt()
    {
        using var context = GraphTestContext.Create(Api());
        var canvas = GraphTestContext.SetupDiagram(context);
        var graph = Render(context);
        graph.WaitForAssertion(() => Assert.Single(canvas.Invocations["render"]));
        Assert.Empty(Held(Model(canvas, 0)).EnumerateObject());

        await Move(graph, WarehouseId, 900, 40);

        graph.WaitForAssertion(() => Assert.Equal(2, canvas.Invocations["render"].Count));
        var point = Held(Model(canvas, 1)).GetProperty(WarehouseId);
        Assert.Equal(900, point.GetProperty("x").GetDouble());
        Assert.Equal(40, point.GetProperty("y").GetDouble());
    }

    [Fact]
    public async Task ADirectionChangeSendsTheWholeHeldMapOnTheNewGeneration()
    {
        using var context = GraphTestContext.Create(Api());
        var canvas = GraphTestContext.SetupDiagram(context);
        var graph = Render(context);
        graph.WaitForAssertion(() => Assert.Single(canvas.Invocations["render"]));
        await Move(graph, WarehouseId, 900, 40);
        graph.WaitForAssertion(() => Assert.Equal(2, canvas.Invocations["render"].Count));
        var firstGeneration = Model(canvas, 0).GetProperty("generation").GetInt64();

        graph.Find("select[aria-label=Direction]").Change("incoming");

        graph.WaitForAssertion(() =>
        {
            var last = Model(canvas, canvas.Invocations["render"].Count - 1);
            Assert.NotEqual(firstGeneration, last.GetProperty("generation").GetInt64());
            Assert.Equal(900, Held(last).GetProperty(WarehouseId).GetProperty("x").GetDouble());
            Assert.Equal(40, Held(last).GetProperty(WarehouseId).GetProperty("y").GetDouble());
        });
    }

    [Fact]
    public async Task ReloadWithAnUnchangedFocusRestoresTheCapturedViewportAfterTheFirstRender()
    {
        var api = new ReadHandler((request, _) => Task.FromResult(Json(request.Start == Warehouse
            ? Page(Warehouse) with { SnapshotId = "newer" }
            : Page(Ecommerce, label: "Handoff"))));
        using var context = GraphTestContext.Create(api);
        var canvas = GraphTestContext.SetupDiagram(context);
        var viewport = new GraphDiagram.GraphViewport(new(30, 50), 1.75);
        canvas.Setup<GraphDiagram.GraphViewport>("captureViewport").SetResult(viewport);
        var graph = Render(context);
        graph.WaitForAssertion(() => Assert.Contains("Handoff", graph.Markup));
        graph.Find("button[data-graph-follow]").Click();
        graph.WaitForAssertion(() => Assert.Contains(Warehouse.SourceId, graph.Find("h1").TextContent));
        var instance = graph.FindComponent<GraphDiagram>().Instance;
        await graph.InvokeAsync(() => instance.ExpansionCandidates(instance.Exploration.Generation, instance.Exploration.Revision, [WarehouseId], true));
        Button(graph, "Reload");
        var captures = canvas.Invocations["captureViewport"].Count;
        var renders = canvas.Invocations["render"].Count;
        var reads = api.Requests.Count;

        Button(graph, "Reload").Click();

        graph.WaitForAssertion(() => Assert.Single(canvas.Invocations["restoreViewport"]));
        Assert.Equal(captures + 1, canvas.Invocations["captureViewport"].Count);
        Assert.Equal(viewport, canvas.Invocations["restoreViewport"][0].Arguments[0]);
        Assert.Equal(renders + 1, canvas.Invocations["render"].Count);
        Assert.True(Model(canvas, renders).GetProperty("generation").GetInt64() > Model(canvas, renders - 1).GetProperty("generation").GetInt64());
        Assert.True(api.Requests.Count > reads);
    }

    [Fact]
    public async Task FollowThenBackWithoutAReloadLeavesTheHeldMapAlone()
    {
        var api = new ReadHandler((request, _) => Task.FromResult(Json(request.Start == Warehouse
            ? Page(Warehouse) : Page(Ecommerce, label: "Handoff"))));
        using var context = GraphTestContext.Create(api);
        var canvas = GraphTestContext.SetupDiagram(context);
        var graph = Render(context);
        graph.WaitForAssertion(() => Assert.Single(canvas.Invocations["render"]));
        await Move(graph, WarehouseId, 900, 40);
        graph.WaitForAssertion(() => Assert.Equal(2, canvas.Invocations["render"].Count));
        var memoryPoints = graph.FindComponent<GraphDiagram>().Instance.Memory!.Held.ToDictionary();
        var generation = Model(canvas, 1).GetProperty("generation").GetInt64();

        graph.Find("button[data-graph-follow]").Click();
        graph.WaitForAssertion(() => Assert.Contains(Warehouse.SourceId, graph.Find("h1").TextContent));
        Button(graph, "Back").Click();
        graph.WaitForAssertion(() => Assert.Contains(Ecommerce.SourceId, graph.Find("h1").TextContent));

        var renders = canvas.Invocations["render"].Count;
        for (var i = 0; i < renders; i++)
            Assert.Equal(generation, Model(canvas, i).GetProperty("generation").GetInt64());
        Assert.Equal(memoryPoints, graph.FindComponent<GraphDiagram>().Instance.Memory!.Held.ToDictionary());
        Assert.DoesNotContain(Held(Model(canvas, renders - 1)).EnumerateObject(),
            entry => entry.Name == WarehouseId && entry.Value.GetProperty("x").GetDouble() != 900);
    }

    [Fact]
    public async Task AnIdThatIsNotANodeHoldsNothing()
    {
        using var context = GraphTestContext.Create(Api());
        var canvas = GraphTestContext.SetupDiagram(context);
        var graph = Render(context);
        graph.WaitForAssertion(() => Assert.Single(canvas.Invocations["render"]));

        await Move(graph, "n:not-a-node", 1, 2);

        Assert.Empty(graph.FindComponent<GraphDiagram>().Instance.Memory!.Held);
        Assert.Single(canvas.Invocations["render"]);
    }

    [Fact]
    public async Task BackAfterARestartStillSendsTheHeldMapOnTheNewGeneration()
    {
        var api = new ReadHandler((request, _) => Task.FromResult(Json(request.Start == Warehouse
            ? Page(Warehouse) : Page(Ecommerce, label: request.Direction))));
        using var context = GraphTestContext.Create(api);
        var canvas = GraphTestContext.SetupDiagram(context);
        var graph = Render(context);
        graph.WaitForAssertion(() => Assert.Single(canvas.Invocations["render"]));
        await Move(graph, WarehouseId, 900, 40);
        graph.WaitForAssertion(() => Assert.Equal(2, canvas.Invocations["render"].Count));
        graph.Find("button[data-graph-follow]").Click();
        graph.WaitForAssertion(() => Assert.Contains(Warehouse.SourceId, graph.Find("h1").TextContent));
        graph.Find("select[aria-label=Direction]").Change("incoming");
        graph.WaitForAssertion(() => Assert.Equal("incoming", api.Requests.Last().Direction));
        graph.WaitForAssertion(() => Assert.Equal(WarehouseId, Model(canvas, canvas.Invocations["render"].Count - 1).GetProperty("focus").GetString()));
        var renders = canvas.Invocations["render"].Count;
        var generation = Model(canvas, renders - 1).GetProperty("generation").GetInt64();

        Button(graph, "Back").Click();

        graph.WaitForAssertion(() =>
        {
            Assert.Contains(Ecommerce.SourceId, graph.Find("h1").TextContent);
            var last = Model(canvas, canvas.Invocations["render"].Count - 1);
            Assert.NotEqual(generation, last.GetProperty("generation").GetInt64());
            Assert.Equal(900, Held(last).GetProperty(WarehouseId).GetProperty("x").GetDouble());
            Assert.Equal(40, Held(last).GetProperty(WarehouseId).GetProperty("y").GetDouble());
        });
    }

    private static string Status(IRenderedComponent<GraphExplorer> graph) => graph.Find("[data-graph-move-status]").TextContent.Trim();

    private static string Inspect(IRenderedComponent<GraphExplorer> graph)
    {
        var button = graph.WaitForElement("button[data-graph-inspect-node]");
        var id = button.GetAttribute("data-graph-inspect-node")!;
        button.Click();
        graph.WaitForAssertion(() => Assert.Equal("true", graph.Find("button[data-graph-inspect-node]").GetAttribute("aria-pressed")));
        return id;
    }

    [Theory]
    [InlineData("ArrowRight", false, 10, 0)]
    [InlineData("ArrowLeft", false, -10, 0)]
    [InlineData("ArrowDown", false, 0, 10)]
    [InlineData("ArrowUp", true, 0, -50)]
    [InlineData("ArrowLeft", true, -50, 0)]
    public void ArrowKeysNudgeTheInspectedNode(string key, bool shift, double dx, double dy)
    {
        using var context = GraphTestContext.Create(Api());
        var canvas = GraphTestContext.SetupDiagram(context);
        var graph = Render(context);
        var id = Inspect(graph);
        var diagram = graph.WaitForElement("[data-graph-diagram]");
        Assert.Equal("0", diagram.GetAttribute("tabindex"));

        diagram.KeyDown(new KeyboardEventArgs { Key = key, ShiftKey = shift });

        graph.WaitForAssertion(() =>
        {
            var call = Assert.Single(canvas.Invocations["moveBy"]);
            Assert.Equal([id, dx, dy], call.Arguments.ToArray());
        });
    }

    [Fact]
    public void ArrowKeysWithNothingInspectedMoveNothing()
    {
        using var context = GraphTestContext.Create(Api());
        var canvas = GraphTestContext.SetupDiagram(context);
        var graph = Render(context);
        var diagram = graph.WaitForElement("[data-graph-diagram]");

        diagram.KeyDown(new KeyboardEventArgs { Key = "ArrowRight" });
        diagram.KeyDown(new KeyboardEventArgs { Key = "a" });

        Assert.Empty(canvas.Invocations["moveBy"]);
    }

    [Fact]
    public async Task MoveArmsTheNodeAnnouncesItAndAClickPlacementIsAnnouncedAndHeld()
    {
        using var context = GraphTestContext.Create(Api());
        var canvas = GraphTestContext.SetupDiagram(context);
        var graph = Render(context);
        var id = Inspect(graph);
        Assert.DoesNotContain("Click where", graph.Markup);

        Button(graph, "Move").Click();

        graph.WaitForAssertion(() =>
        {
            Assert.Equal([id], Assert.Single(canvas.Invocations["armMove"]).Arguments.ToArray());
            Assert.StartsWith("Click where to put ", Status(graph));
            Assert.Contains(Warehouse.SourceId, Status(graph));
        });
        var label = Status(graph)["Click where to put ".Length..];
        await Move(graph, id, 300, 400);

        graph.WaitForAssertion(() => Assert.Equal($"Moved {label}", Status(graph)));
        Assert.Equal(300, graph.FindComponent<GraphDiagram>().Instance.Memory!.Held.Single().Value.X);
    }

    [Fact]
    public async Task ADragIsNotAnnounced()
    {
        using var context = GraphTestContext.Create(Api());
        GraphTestContext.SetupDiagram(context);
        var graph = Render(context);
        Inspect(graph);

        await Move(graph, WarehouseId, 10, 10);

        Assert.DoesNotContain("Moved", graph.Markup);
    }

    [Fact]
    public async Task AKeyboardMoveIsAnnounced()
    {
        using var context = GraphTestContext.Create(Api());
        GraphTestContext.SetupDiagram(context);
        var graph = Render(context);
        var id = Inspect(graph);

        graph.Find("[data-graph-diagram]").KeyDown(new KeyboardEventArgs { Key = "ArrowRight" });
        await Move(graph, id, 10, 10);

        graph.WaitForAssertion(() => Assert.StartsWith("Moved ", Status(graph)));
    }

    [Fact]
    public void EscapeDisarmsAPendingMove()
    {
        using var context = GraphTestContext.Create(Api());
        var canvas = GraphTestContext.SetupDiagram(context);
        var graph = Render(context);
        Inspect(graph);
        Button(graph, "Move").Click();
        graph.WaitForAssertion(() => Assert.StartsWith("Click where", Status(graph)));

        graph.Find("[data-graph-diagram]").KeyDown(new KeyboardEventArgs { Key = "Escape" });

        graph.WaitForAssertion(() =>
        {
            Assert.Single(canvas.Invocations["disarm"]);
            Assert.DoesNotContain("Click where", graph.Markup);
        });
    }

    [Fact]
    public void AnEdgeSelectionHasNoMoveButton()
    {
        using var context = GraphTestContext.Create(Api());
        GraphTestContext.SetupDiagram(context);
        var graph = Render(context);
        graph.WaitForElement("button[data-graph-inspect-edge]").Click();
        graph.WaitForAssertion(() => Assert.Equal("true", graph.Find("button[data-graph-inspect-edge]").GetAttribute("aria-pressed")));

        Assert.DoesNotContain(graph.FindAll("button"), button => button.TextContent.Trim() == "Move");
    }

    [Fact]
    public void ArmingMovesFocusToTheDiagramSoEscapeReachesIt()
    {
        using var context = GraphTestContext.Create(Api());
        GraphTestContext.SetupDiagram(context);
        var graph = Render(context);
        Inspect(graph);
        var before = context.JSInterop.Invocations.Count(call => call.Identifier.EndsWith("domWrapper.focus"));

        Button(graph, "Move").Click();

        graph.WaitForAssertion(() =>
            Assert.Equal(before + 1, context.JSInterop.Invocations.Count(call => call.Identifier.EndsWith("domWrapper.focus"))));
    }

    [Fact]
    public async Task AMoveOfTheArmedNodeEndsTheArmingSoEscapeDoesNotDisarmAgain()
    {
        using var context = GraphTestContext.Create(Api());
        var canvas = GraphTestContext.SetupDiagram(context);
        var graph = Render(context);
        var id = Inspect(graph);
        Button(graph, "Move").Click();
        graph.WaitForAssertion(() => Assert.StartsWith("Click where", Status(graph)));

        await Move(graph, id, 5, 5);
        graph.WaitForAssertion(() => Assert.StartsWith("Moved ", Status(graph)));
        graph.Find("[data-graph-diagram]").KeyDown(new KeyboardEventArgs { Key = "Escape" });

        Assert.Empty(canvas.Invocations["disarm"]);
        Assert.StartsWith("Moved ", Status(graph));
    }
}
