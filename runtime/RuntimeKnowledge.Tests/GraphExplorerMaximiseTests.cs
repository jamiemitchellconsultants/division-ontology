using Bunit;
using Microsoft.AspNetCore.Components.Web;
using RuntimeKnowledge.Web.Pages;
using Xunit;
using static RuntimeKnowledge.Tests.GraphExplorerNavigationTests;

namespace RuntimeKnowledge.Tests;

public sealed class GraphExplorerMaximiseTests
{
    private static ReadHandler Api() => new((request, _) => Task.FromResult(Json(Page(request.Start, label: request.Direction))));

    private static string Frame(IRenderedComponent<GraphExplorer> graph) =>
        graph.Find(".graph-explorer").GetAttribute("data-graph-maximised")!;

    private static string Status(IRenderedComponent<GraphExplorer> graph) => graph.Find("[data-graph-frame-status]").TextContent.Trim();

    private static IRenderedComponent<GraphExplorer> Maximised(BunitContext context)
    {
        GraphTestContext.SetupDiagram(context);
        var graph = Render(context);
        Button(graph, "Maximise").Click();
        graph.WaitForAssertion(() => Assert.Equal("true", Frame(graph)));
        return graph;
    }

    private static int Focuses(BunitContext context) =>
        context.JSInterop.Invocations.Count(call => call.Identifier.EndsWith("domWrapper.focus"));

    [Fact]
    public void MaximiseTogglesTheFrameTheLabelAndTheStatus()
    {
        using var context = GraphTestContext.Create(Api());
        GraphTestContext.SetupDiagram(context);
        var graph = Render(context);
        Assert.Equal("false", Frame(graph));
        Assert.Equal("polite", graph.Find("[data-graph-frame-status]").GetAttribute("aria-live"));

        Button(graph, "Maximise").Click();

        graph.WaitForAssertion(() =>
        {
            Assert.Equal("true", Frame(graph));
            Assert.Equal("Graph maximised", Status(graph));
            Assert.DoesNotContain(graph.FindAll("button"), button => button.TextContent.Trim() == "Maximise");
        });
        Button(graph, "Restore").Click();
        graph.WaitForAssertion(() =>
        {
            Assert.Equal("false", Frame(graph));
            Assert.Equal("Graph restored", Status(graph));
            Button(graph, "Maximise");
        });
    }

    [Fact]
    public void EscapeRestoresTheGraphAndFocusesMaximiseAndTheScroll()
    {
        using var context = GraphTestContext.Create(Api());
        context.JSInterop.Setup<double>("graphExplorer.scrollY").SetResult(240);
        var graph = Maximised(context);
        var focuses = Focuses(context);

        graph.Find(".graph-explorer").KeyDown(new KeyboardEventArgs { Key = "Escape" });

        graph.WaitForAssertion(() =>
        {
            Assert.Equal("false", Frame(graph));
            Assert.Equal("Graph restored", Status(graph));
            Assert.Equal(focuses + 1, Focuses(context));
            Assert.Equal(240.0, Assert.Single(context.JSInterop.Invocations["graphExplorer.scrollTo"]).Arguments[0]);
        });
    }

    [Fact]
    public void RestoreReturnsFocusToMaximise()
    {
        using var context = GraphTestContext.Create(Api());
        var graph = Maximised(context);
        var focuses = Focuses(context);

        Button(graph, "Restore").Click();

        graph.WaitForAssertion(() => Assert.Equal(focuses + 1, Focuses(context)));
    }

    [Fact]
    public void EscapeDoesNotRestoreWhileAnEditorFormIsOpen()
    {
        using var context = GraphTestContext.Create(Api());
        context.JSInterop.Setup<bool>("graphExplorer.formOpen").SetResult(true);
        var graph = Maximised(context);

        graph.Find(".graph-explorer").KeyDown(new KeyboardEventArgs { Key = "Escape" });

        graph.WaitForAssertion(() => Assert.Single(context.JSInterop.Invocations["graphExplorer.formOpen"]));
        Assert.Equal("true", Frame(graph));
    }

    [Fact]
    public void EscapeDoesNotRestoreWhileADialogIsOpen()
    {
        using var context = GraphTestContext.Create(Api());
        context.JSInterop.Setup<bool>("graphExplorer.dialogOpen").SetResult(true);
        var graph = Maximised(context);

        graph.Find(".graph-explorer").KeyDown(new KeyboardEventArgs { Key = "Escape" });

        graph.WaitForAssertion(() => Assert.Single(context.JSInterop.Invocations["graphExplorer.dialogOpen"]));
        Assert.Equal("true", Frame(graph));
    }

    [Fact]
    public void EscapeWhileAMoveIsArmedOnlyCancelsTheMove()
    {
        using var context = GraphTestContext.Create(Api());
        var canvas = GraphTestContext.SetupDiagram(context);
        var graph = Render(context);
        var inspect = graph.WaitForElement("button[data-graph-inspect-node]");
        inspect.Click();
        Button(graph, "Maximise").Click();
        Button(graph, "Move").Click();
        graph.WaitForAssertion(() => Assert.Single(canvas.Invocations["armMove"]));

        graph.Find("[data-graph-diagram]").KeyDown(new KeyboardEventArgs { Key = "Escape" });

        graph.WaitForAssertion(() => Assert.Single(canvas.Invocations["disarm"]));
        Assert.Equal("true", Frame(graph));
        // The move is over, so the next Escape restores.
        graph.Find("[data-graph-diagram]").KeyDown(new KeyboardEventArgs { Key = "Escape" });
        graph.WaitForAssertion(() => Assert.Equal("false", Frame(graph)));
    }

    [Fact]
    public void EscapeRestoresAfterTheDirectionWasChanged()
    {
        using var context = GraphTestContext.Create(Api());
        var graph = Maximised(context);
        graph.Find("select[aria-label=Direction]").Change("incoming");
        graph.WaitForAssertion(() => Assert.Contains("incoming", graph.Markup));

        graph.Find(".graph-explorer").KeyDown(new KeyboardEventArgs { Key = "Escape" });

        graph.WaitForAssertion(() => Assert.Equal("false", Frame(graph)));
    }

    [Fact]
    public void TheToolbarComesBeforeTheDiagramInsideTheFrame()
    {
        using var context = GraphTestContext.Create(Api());
        var graph = Maximised(context);
        var frame = graph.Find(".graph-explorer");
        var stage = graph.Find(".graph-explorer > .graph-stage");
        var children = stage.Children.ToList();

        var heading = children.FindIndex(child => child.LocalName == "h1");
        var toolbar = children.FindIndex(child => child.ClassList.Contains("actions"));
        var diagram = children.FindIndex(child => child.HasAttribute("data-graph-diagram"));

        Assert.True(heading >= 0 && toolbar > heading && diagram > toolbar);
        Assert.Contains(frame.QuerySelectorAll(".actions button"), button => button.TextContent.Trim() == "Restore");
    }

    [Fact]
    public void TheNeighbourListFollowsTheStageSoTheFrameScrollsToIt()
    {
        using var context = GraphTestContext.Create(Api());
        var graph = Maximised(context);
        var children = graph.Find(".graph-explorer").Children.ToList();

        var stage = children.FindIndex(child => child.ClassList.Contains("graph-stage"));
        var list = children.FindIndex(child => child.GetAttribute("aria-label") == "Graph neighbours");

        Assert.True(stage >= 0 && list > stage);
        Assert.Empty(graph.FindAll(".graph-stage section[aria-label='Graph neighbours']"));
    }

    [Fact]
    public void ANewRenderOfThePageStartsNormal()
    {
        using var context = GraphTestContext.Create(Api());
        var graph = Maximised(context);
        graph.Dispose();

        var again = Render(context);

        Assert.Equal("false", Frame(again));
    }

    [Fact]
    public void MaximisingIssuesNoTraversalAndKeepsTheExplorationGeneration()
    {
        var api = Api();
        using var context = GraphTestContext.Create(api);
        var canvas = GraphTestContext.SetupDiagram(context);
        var graph = Render(context);
        graph.WaitForAssertion(() => Assert.Single(canvas.Invocations["render"]));
        var requests = api.Requests.Count;

        Button(graph, "Maximise").Click();
        graph.WaitForAssertion(() => Assert.Equal("true", Frame(graph)));
        Button(graph, "Restore").Click();
        graph.WaitForAssertion(() => Assert.Equal("false", Frame(graph)));

        Assert.Equal(requests, api.Requests.Count);
        Assert.All(canvas.Invocations["render"], call => Assert.Equal(
            System.Text.Json.JsonSerializer.SerializeToElement(canvas.Invocations["render"][0].Arguments[0], new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)).GetProperty("generation").GetInt64(),
            System.Text.Json.JsonSerializer.SerializeToElement(call.Arguments[0], new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)).GetProperty("generation").GetInt64()));
    }
}
