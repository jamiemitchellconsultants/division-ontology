using System.Text.Json;
using Bunit;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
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
    private static readonly string EcommerceId = WorkspaceLinks.GraphNodeId(Ecommerce);

    private static ReadHandler Api() => new((request, _) => Task.FromResult(Json(Page(request.Start, label: request.Direction))));

    private static JsonElement Model(BunitContext context, BunitJSModuleInterop canvas, int index) =>
        JsonSerializer.SerializeToElement(GraphTestContext.Invocations(context, canvas, "render")[index].Arguments[0], new JsonSerializerOptions(JsonSerializerDefaults.Web));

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
        graph.WaitForAssertion(() => Assert.Single(GraphTestContext.Invocations(context, canvas, "render")));
        Assert.Empty(Held(Model(context, canvas, 0)).EnumerateObject());

        await Move(graph, WarehouseId, 900, 40);

        graph.WaitForAssertion(() => Assert.Equal(2, GraphTestContext.Invocations(context, canvas, "render").Length));
        var point = Held(Model(context, canvas, 1)).GetProperty(WarehouseId);
        Assert.Equal(900, point.GetProperty("x").GetDouble());
        Assert.Equal(40, point.GetProperty("y").GetDouble());
    }

    [Fact]
    public async Task ADirectionChangeSendsTheWholeHeldMapOnTheNewGeneration()
    {
        using var context = GraphTestContext.Create(Api());
        var canvas = GraphTestContext.SetupDiagram(context);
        var graph = Render(context);
        graph.WaitForAssertion(() => Assert.Single(GraphTestContext.Invocations(context, canvas, "render")));
        await Move(graph, WarehouseId, 900, 40);
        graph.WaitForAssertion(() => Assert.Equal(2, GraphTestContext.Invocations(context, canvas, "render").Length));
        var firstGeneration = Model(context, canvas, 0).GetProperty("generation").GetInt64();

        graph.Find("select[aria-label=Direction]").Change("incoming");

        graph.WaitForAssertion(() =>
        {
            var last = Model(context, canvas, GraphTestContext.Invocations(context, canvas, "render").Length - 1);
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
        var captures = GraphTestContext.Invocations(context, canvas, "captureViewport").Length;
        var renders = GraphTestContext.Invocations(context, canvas, "render").Length;
        var reads = api.Requests.Count;

        Button(graph, "Reload").Click();

        graph.WaitForAssertion(() => Assert.Single(GraphTestContext.Invocations(context, canvas, "restoreViewport")));
        Assert.Equal(captures + 1, GraphTestContext.Invocations(context, canvas, "captureViewport").Length);
        Assert.Equal(viewport, GraphTestContext.Invocations(context, canvas, "restoreViewport")[0].Arguments[0]);
        Assert.Equal(renders + 1, GraphTestContext.Invocations(context, canvas, "render").Length);
        Assert.True(Model(context, canvas, renders).GetProperty("generation").GetInt64() > Model(context, canvas, renders - 1).GetProperty("generation").GetInt64());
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
        graph.WaitForAssertion(() => Assert.Single(GraphTestContext.Invocations(context, canvas, "render")));
        await Move(graph, WarehouseId, 900, 40);
        graph.WaitForAssertion(() => Assert.Equal(2, GraphTestContext.Invocations(context, canvas, "render").Length));
        var memoryPoints = graph.FindComponent<GraphDiagram>().Instance.Memory!.Held.ToDictionary();
        var generation = Model(context, canvas, 1).GetProperty("generation").GetInt64();

        graph.Find("button[data-graph-follow]").Click();
        graph.WaitForAssertion(() => Assert.Contains(Warehouse.SourceId, graph.Find("h1").TextContent));
        Button(graph, "Back").Click();
        graph.WaitForAssertion(() => Assert.Contains(Ecommerce.SourceId, graph.Find("h1").TextContent));

        var renders = GraphTestContext.Invocations(context, canvas, "render").Length;
        for (var i = 0; i < renders; i++)
            Assert.Equal(generation, Model(context, canvas, i).GetProperty("generation").GetInt64());
        Assert.Equal(memoryPoints, graph.FindComponent<GraphDiagram>().Instance.Memory!.Held.ToDictionary());
        Assert.DoesNotContain(Held(Model(context, canvas, renders - 1)).EnumerateObject(),
            entry => entry.Name == WarehouseId && entry.Value.GetProperty("x").GetDouble() != 900);
    }

    [Fact]
    public async Task AnIdThatIsNotANodeHoldsNothing()
    {
        using var context = GraphTestContext.Create(Api());
        var canvas = GraphTestContext.SetupDiagram(context);
        var graph = Render(context);
        graph.WaitForAssertion(() => Assert.Single(GraphTestContext.Invocations(context, canvas, "render")));

        await Move(graph, "n:not-a-node", 1, 2);

        Assert.Empty(graph.FindComponent<GraphDiagram>().Instance.Memory!.Held);
        Assert.Single(GraphTestContext.Invocations(context, canvas, "render"));
    }

    [Fact]
    public async Task BackAfterARestartStillSendsTheHeldMapOnTheNewGeneration()
    {
        var api = new ReadHandler((request, _) => Task.FromResult(Json(request.Start == Warehouse
            ? Page(Warehouse) : Page(Ecommerce, label: request.Direction))));
        using var context = GraphTestContext.Create(api);
        var canvas = GraphTestContext.SetupDiagram(context);
        var graph = Render(context);
        graph.WaitForAssertion(() => Assert.Single(GraphTestContext.Invocations(context, canvas, "render")));
        await Move(graph, WarehouseId, 900, 40);
        graph.WaitForAssertion(() => Assert.Equal(2, GraphTestContext.Invocations(context, canvas, "render").Length));
        graph.Find("button[data-graph-follow]").Click();
        graph.WaitForAssertion(() => Assert.Contains(Warehouse.SourceId, graph.Find("h1").TextContent));
        graph.Find("select[aria-label=Direction]").Change("incoming");
        graph.WaitForAssertion(() => Assert.Equal("incoming", api.Requests.Last().Direction));
        graph.WaitForAssertion(() => Assert.Equal(WarehouseId, Model(context, canvas, GraphTestContext.Invocations(context, canvas, "render").Length - 1).GetProperty("focus").GetString()));
        var renders = GraphTestContext.Invocations(context, canvas, "render").Length;
        var generation = Model(context, canvas, renders - 1).GetProperty("generation").GetInt64();

        Button(graph, "Back").Click();

        graph.WaitForAssertion(() =>
        {
            Assert.Contains(Ecommerce.SourceId, graph.Find("h1").TextContent);
            var last = Model(context, canvas, GraphTestContext.Invocations(context, canvas, "render").Length - 1);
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
            var call = Assert.Single(GraphTestContext.Invocations(context, canvas, "moveBy"));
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

        Assert.Empty(GraphTestContext.Invocations(context, canvas, "moveBy"));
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
            Assert.Equal([id], Assert.Single(GraphTestContext.Invocations(context, canvas, "armMove")).Arguments.ToArray());
            Assert.StartsWith("Click where to put ", Status(graph));
            Assert.EndsWith(", or press Escape to cancel.", Status(graph));
            Assert.Contains(Warehouse.SourceId, Status(graph));
        });
        var label = Status(graph)["Click where to put ".Length..^", or press Escape to cancel.".Length];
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
            Assert.Single(GraphTestContext.Invocations(context, canvas, "disarm"));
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
        var before = GraphTestContext.Focused(context).Length;

        Button(graph, "Move").Click();

        graph.WaitForAssertion(() =>
            Assert.Equal(before + 1, GraphTestContext.Focused(context).Length));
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

        Assert.Empty(GraphTestContext.Invocations(context, canvas, "disarm"));
        Assert.StartsWith("Moved ", Status(graph));
    }

    private static void Arm(IRenderedComponent<GraphExplorer> graph)
    {
        Button(graph, "Move").Click();
        graph.WaitForAssertion(() => Assert.StartsWith("Click where", Status(graph)));
    }

    [Fact]
    public void SelectingSomethingElseCancelsTheMove()
    {
        using var context = GraphTestContext.Create(Api());
        var canvas = GraphTestContext.SetupDiagram(context);
        var graph = Render(context);
        Inspect(graph);
        Arm(graph);

        Button(graph, "Inspect focus").Click();

        graph.WaitForAssertion(() =>
        {
            Assert.Single(GraphTestContext.Invocations(context, canvas, "disarm"));
            Assert.Equal("", Status(graph));
        });
        graph.Find("[data-graph-diagram]").KeyDown(new KeyboardEventArgs { Key = "Escape" });
        Assert.Single(GraphTestContext.Invocations(context, canvas, "disarm"));
    }

    [Fact]
    public async Task AKeyboardMoveOfAnotherNodeCancelsTheMoveFirst()
    {
        using var context = GraphTestContext.Create(Api());
        var canvas = GraphTestContext.SetupDiagram(context);
        var graph = Render(context);
        var id = Inspect(graph);
        var other = id == WarehouseId ? EcommerceId : WarehouseId;
        var instance = graph.FindComponent<GraphDiagram>().Instance;
        await graph.InvokeAsync(() => instance.ArmMoveAsync(other).AsTask());

        graph.Find("[data-graph-diagram]").KeyDown(new KeyboardEventArgs { Key = "ArrowRight" });

        graph.WaitForAssertion(() =>
        {
            Assert.Single(GraphTestContext.Invocations(context, canvas, "disarm"));
            Assert.Equal([id, 10.0, 0.0], Assert.Single(GraphTestContext.Invocations(context, canvas, "moveBy")).Arguments.ToArray());
        });
        await Move(graph, other, 1, 1);
        Assert.DoesNotContain("Moved", Status(graph));
        await Move(graph, id, 10, 0);
        graph.WaitForAssertion(() => Assert.StartsWith("Moved ", Status(graph)));
    }

    [Fact]
    public void ClosingTheInspectorCancelsTheMove()
    {
        using var context = GraphTestContext.Create(Api());
        var canvas = GraphTestContext.SetupDiagram(context);
        var graph = Render(context);
        Inspect(graph);
        Arm(graph);

        graph.Find("button[data-graph-close-inspector]").Click();

        graph.WaitForAssertion(() =>
        {
            Assert.Single(GraphTestContext.Invocations(context, canvas, "disarm"));
            Assert.Equal("", Status(graph));
        });
    }

    [Fact]
    public void ANewExplorationCancelsTheMove()
    {
        using var context = GraphTestContext.Create(Api());
        var canvas = GraphTestContext.SetupDiagram(context);
        var graph = Render(context);
        Inspect(graph);
        Arm(graph);
        var firstGeneration = Model(context, canvas, 0).GetProperty("generation").GetInt64();

        graph.Find("select[aria-label=Direction]").Change("incoming");

        graph.WaitForAssertion(() =>
        {
            Assert.NotEqual(firstGeneration, Model(context, canvas, GraphTestContext.Invocations(context, canvas, "render").Length - 1).GetProperty("generation").GetInt64());
            Assert.Equal("", Status(graph));
        });
        var disarms = GraphTestContext.Invocations(context, canvas, "disarm").Length;
        graph.Find("[data-graph-diagram]").KeyDown(new KeyboardEventArgs { Key = "Escape" });
        Assert.Equal(disarms, GraphTestContext.Invocations(context, canvas, "disarm").Length);
    }

    [Fact]
    public void ADiagramFailureClearsTheMoveStatus()
    {
        using var context = GraphTestContext.Create(Api());
        var canvas = GraphTestContext.SetupDiagram(context);
        canvas.SetupVoid(invocation => invocation.Identifier == "armMove").SetException(new JSException("lost"));
        var graph = Render(context);
        Inspect(graph);

        Button(graph, "Move").Click();

        graph.WaitForAssertion(() =>
        {
            Assert.Contains("The diagram is unavailable", graph.Markup);
            Assert.DoesNotContain("Click where", graph.Markup);
        });
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public void AnArrowWithAltCtrlOrMetaMovesNothing(bool alt, bool ctrl, bool meta)
    {
        using var context = GraphTestContext.Create(Api());
        var canvas = GraphTestContext.SetupDiagram(context);
        var graph = Render(context);
        Inspect(graph);

        graph.Find("[data-graph-diagram]").KeyDown(new KeyboardEventArgs { Key = "ArrowLeft", AltKey = alt, CtrlKey = ctrl, MetaKey = meta });

        Assert.Empty(GraphTestContext.Invocations(context, canvas, "moveBy"));
    }

    [Fact]
    public async Task ADropReportedJustAfterANewExplorationStartsIsStillHeld()
    {
        var api = new ReadHandler((request, _) => Task.FromResult(Json(request.Direction == "incoming"
            ? Page(Ecommerce) : Page(Ecommerce, label: "Handoff"))));
        using var context = GraphTestContext.Create(api);
        var canvas = GraphTestContext.SetupDiagram(context);
        var graph = Render(context);
        graph.WaitForAssertion(() => Assert.Contains("Handoff", graph.Markup));
        graph.Find("select[aria-label=Direction]").Change("incoming");
        graph.WaitForAssertion(() => Assert.DoesNotContain(graph.FindComponent<GraphDiagram>().Instance.Exploration.Nodes.Keys, key => key == Warehouse));

        await Move(graph, WarehouseId, 900, 40);

        Assert.Equal(new HeldPoint(900, 40), graph.FindComponent<GraphDiagram>().Instance.Memory!.Held[Warehouse]);
    }

    [Fact]
    public void TheDiagramIsAnApplicationWithInstructionsAndTheMoveButtonHasAHint()
    {
        using var context = GraphTestContext.Create(Api());
        GraphTestContext.SetupDiagram(context);
        var graph = Render(context);
        var diagram = graph.WaitForElement("[data-graph-diagram]");

        Assert.Equal("application", diagram.GetAttribute("role"));
        Assert.Equal("graph", diagram.GetAttribute("aria-roledescription"));
        var instructions = graph.Find($"#{diagram.GetAttribute("aria-describedby")}");
        Assert.Equal("Arrow keys move the selected entity; hold Shift for larger steps. Escape cancels Move.", instructions.TextContent.Trim());
        Assert.Contains("visually-hidden", instructions.ClassList);

        Inspect(graph);
        var move = graph.Find("button[data-graph-move]");
        var hint = graph.Find($"#{move.GetAttribute("aria-describedby")}");
        Assert.False(string.IsNullOrWhiteSpace(hint.TextContent));
        Assert.DoesNotContain("visually-hidden", hint.ClassList);
    }

    // B7, Q5: Reset layout and Undo reset.
    private static bool HasButton(IRenderedComponent<GraphExplorer> graph, string text) =>
        graph.FindAll("button").Any(button => button.TextContent.Trim() == text);

    // The positions moved here are held by no arrangement, so Reset layout asks first and Discard lets it go on (B15).
    private static void ResetDiscarding(IRenderedComponent<GraphExplorer> graph)
    {
        Button(graph, "Reset layout").Click();
        graph.WaitForElement("dialog[data-graph-unsaved-dialog] button[data-graph-unsaved-discard]").Click();
    }

    [Fact]
    public async Task ResetLayoutIsOfferedOnlyWhileSomethingIsHeld()
    {
        using var context = GraphTestContext.Create(Api());
        GraphTestContext.SetupDiagram(context);
        var graph = Render(context);
        Inspect(graph);
        Assert.False(HasButton(graph, "Reset layout"));
        Assert.False(HasButton(graph, "Undo reset"));

        await Move(graph, WarehouseId, 900, 40);

        graph.WaitForAssertion(() => Assert.True(HasButton(graph, "Reset layout")));
    }

    [Fact]
    public async Task ResetLayoutClearsHeldStartsAFirstReadAndUndoResetBringsThemBack()
    {
        var api = Api();
        using var context = GraphTestContext.Create(api);
        var canvas = GraphTestContext.SetupDiagram(context);
        var graph = Render(context);
        Inspect(graph);
        await Move(graph, WarehouseId, 900, 40);
        var memory = graph.FindComponent<GraphDiagram>().Instance.Memory!;
        var renders = GraphTestContext.Invocations(context, canvas, "render").Length;
        var reads = api.Requests.Count;
        var firstGeneration = Model(context, canvas, renders - 1).GetProperty("generation").GetInt64();

        ResetDiscarding(graph);

        graph.WaitForAssertion(() =>
        {
            Assert.True(api.Requests.Count > reads);
            var last = Model(context, canvas, GraphTestContext.Invocations(context, canvas, "render").Length - 1);
            Assert.True(last.GetProperty("generation").GetInt64() > firstGeneration);
            Assert.Empty(Held(last).EnumerateObject());
            Assert.True(HasButton(graph, "Undo reset"));
            Assert.False(HasButton(graph, "Reset layout"));
            Assert.Equal("Layout reset", Status(graph));
        });
        Assert.Empty(memory.Held);
        reads = api.Requests.Count;
        var resetRenders = GraphTestContext.Invocations(context, canvas, "render").Length;

        Button(graph, "Undo reset").Click();

        graph.WaitForAssertion(() =>
        {
            Assert.True(api.Requests.Count > reads);
            var last = Model(context, canvas, GraphTestContext.Invocations(context, canvas, "render").Length - 1);
            Assert.True(GraphTestContext.Invocations(context, canvas, "render").Length > resetRenders);
            Assert.Equal(900, Held(last).GetProperty(WarehouseId).GetProperty("x").GetDouble());
            Assert.False(HasButton(graph, "Undo reset"));
            Assert.True(HasButton(graph, "Reset layout"));
            Assert.Equal("Layout restored", Status(graph));
        });
    }

    [Fact]
    public async Task AMoveAfterTheResetHidesUndoReset()
    {
        using var context = GraphTestContext.Create(Api());
        GraphTestContext.SetupDiagram(context);
        var graph = Render(context);
        Inspect(graph);
        await Move(graph, WarehouseId, 900, 40);
        ResetDiscarding(graph);
        Button(graph, "Undo reset");

        await Move(graph, WarehouseId, 10, 10);

        graph.WaitForAssertion(() => Assert.False(HasButton(graph, "Undo reset")));
        Assert.False(graph.FindComponent<GraphDiagram>().Instance.Memory!.CanUndoReset);
    }

    [Fact]
    public async Task LeavingTheExplorerForgetsTheUndo()
    {
        using var context = GraphTestContext.Create(Api());
        GraphTestContext.SetupDiagram(context);
        var graph = Render(context);
        Inspect(graph);
        await Move(graph, WarehouseId, 900, 40);
        ResetDiscarding(graph);
        Button(graph, "Undo reset");
        var memory = graph.FindComponent<GraphDiagram>().Instance.Memory!;

        graph.Render();
        await graph.Instance.DisposeAsync();

        Assert.False(memory.CanUndoReset);
    }

    [Fact]
    public async Task ResetLayoutNeverCallsAnArrangementRoute()
    {
        var api = Api();
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupDiagram(context);
        var graph = Render(context);
        Inspect(graph);
        await Move(graph, WarehouseId, 900, 40);
        var opens = api.ForEntity.Count;
        var listed = api.Listed.Count;

        ResetDiscarding(graph);
        Button(graph, "Undo reset").Click();
        Button(graph, "Reset layout");

        Assert.Equal(opens, api.ForEntity.Count);
        Assert.Equal(listed, api.Listed.Count);
    }

    [Fact]
    public async Task FocusMovesToUndoResetAfterAResetAndBackToResetLayoutAfterTheUndo()
    {
        using var context = GraphTestContext.Create(Api());
        GraphTestContext.SetupDiagram(context);
        var graph = Render(context);
        Inspect(graph);
        await Move(graph, WarehouseId, 900, 40);
        string? Target(string field) => ((Microsoft.AspNetCore.Components.ElementReference)typeof(GraphExplorer)
            .GetField(field, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(graph.Instance)!).Id;
        string? Focused() => GraphTestContext.LastFocused(context);

        ResetDiscarding(graph);
        Button(graph, "Undo reset");
        graph.WaitForAssertion(() => Assert.Equal(Target("undoButton"), Focused()));

        Button(graph, "Undo reset").Click();
        Button(graph, "Reset layout");
        graph.WaitForAssertion(() => Assert.Equal(Target("resetButton"), Focused()));
        Assert.NotEqual(Target("undoButton"), Target("resetButton"));
    }
}
