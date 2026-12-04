using Bunit;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using RuntimeKnowledge.Contracts;
using RuntimeKnowledge.Web.Services;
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

    private static IReadOnlyList<bool> FrameCalls(BunitContext context) =>
        context.JSInterop.Invocations["graphExplorer.setMaximised"].Select(call => (bool)call.Arguments[0]!).ToList();

    // What graph-navigation-mark.js does for an Escape keydown anywhere in the document while maximised.
    private static Task PressEscape(BunitContext context, bool moveArmed = false, bool dialogOpen = false, bool formFocused = false,
        bool pickerOpen = false)
    {
        var call = context.JSInterop.Invocations["graphExplorer.setMaximised"].Last(call => call.Arguments[0] is true);
        var callbacks = Assert.IsType<DotNetObjectReference<GraphExplorer>>(call.Arguments[1]);
        return callbacks.Value.EscapePressed(new GraphExplorer.EscapeContext(moveArmed, dialogOpen, formFocused, pickerOpen));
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
    public async Task EscapeRestoresTheGraphAndFocusesMaximiseAndTheScroll()
    {
        using var context = GraphTestContext.Create(Api());
        context.JSInterop.Setup<double>("graphExplorer.scrollY").SetResult(240);
        var graph = Maximised(context);
        var focuses = Focuses(context);

        await PressEscape(context);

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
    public async Task EscapeDoesNotRestoreWhileAnEditorFormIsOpen()
    {
        using var context = GraphTestContext.Create(Api());
        var graph = Maximised(context);

        // Focus is inside the editor's form, so Escape belongs to it.
        await PressEscape(context, formFocused: true);

        Assert.Equal("true", Frame(graph));
        // With focus outside the form, the same Escape restores.
        await PressEscape(context);
        graph.WaitForAssertion(() => Assert.Equal("false", Frame(graph)));
    }

    [Fact]
    public async Task EscapeDoesNotRestoreWhileADialogIsOpen()
    {
        using var context = GraphTestContext.Create(Api());
        var graph = Maximised(context);

        await PressEscape(context, dialogOpen: true);

        Assert.Equal("true", Frame(graph));
    }

    [Fact]
    public async Task EscapeWhileAMoveIsArmedOnlyCancelsTheMove()
    {
        using var context = GraphTestContext.Create(Api());
        var canvas = GraphTestContext.SetupDiagram(context);
        var graph = Render(context);
        var inspect = graph.WaitForElement("button[data-graph-inspect-node]");
        inspect.Click();
        Button(graph, "Maximise").Click();
        Button(graph, "Move").Click();
        graph.WaitForAssertion(() => Assert.Single(canvas.Invocations["armMove"]));
        // The page script reads this mark when Escape goes down, before the diagram disarms.
        graph.WaitForAssertion(() => Assert.Equal("true", graph.Find("[data-graph-diagram]").GetAttribute("data-graph-move-armed")));

        graph.Find("[data-graph-diagram]").KeyDown(new KeyboardEventArgs { Key = "Escape" });
        await PressEscape(context, moveArmed: true);

        graph.WaitForAssertion(() => Assert.Single(canvas.Invocations["disarm"]));
        Assert.Equal("true", Frame(graph));
        graph.WaitForAssertion(() => Assert.False(graph.Find("[data-graph-diagram]").HasAttribute("data-graph-move-armed")));
        // The move is over, so the next Escape restores.
        graph.Find("[data-graph-diagram]").KeyDown(new KeyboardEventArgs { Key = "Escape" });
        await PressEscape(context);
        graph.WaitForAssertion(() => Assert.Equal("false", Frame(graph)));
    }

    private static AngleSharp.Dom.IElement Picker(IRenderedComponent<GraphExplorer> graph) => graph.Find("details[data-view-picker]");

    private static void OpenPicker(IRenderedComponent<GraphExplorer> graph)
    {
        graph.WaitForElement("details[data-view-picker] > summary").Click();
        graph.WaitForAssertion(() => Assert.True(Picker(graph).HasAttribute("open")));
    }

    // The picker's summary was the last element given focus.
    private static void AssertPickerSummaryFocused(BunitContext context, IRenderedComponent<GraphExplorer> graph)
    {
        var picker = graph.FindComponent<RuntimeKnowledge.Web.Components.ViewPicker>().Instance;
        var expected = ((Microsoft.AspNetCore.Components.ElementReference)typeof(RuntimeKnowledge.Web.Components.ViewPicker)
            .GetField("summary", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(picker)!).Id;
        Assert.False(string.IsNullOrEmpty(expected));
        graph.WaitForAssertion(() => Assert.Equal(expected, context.JSInterop.Invocations
            .Where(call => call.Identifier.EndsWith("domWrapper.focus", StringComparison.Ordinal))
            .Select(call => call.Arguments[0]).OfType<Microsoft.AspNetCore.Components.ElementReference>().LastOrDefault().Id));
    }

    [Fact]
    public void EscapeInAnOpenPickerClosesItAndFocusesItsSummary()                              // R8, B28
    {
        using var context = GraphTestContext.Create(Api());
        GraphTestContext.SetupDiagram(context);
        var graph = Render(context);
        OpenPicker(graph);

        Picker(graph).KeyDown(new KeyboardEventArgs { Key = "Escape" });

        graph.WaitForAssertion(() => Assert.False(Picker(graph).HasAttribute("open")));
        AssertPickerSummaryFocused(context, graph);
        Assert.Equal("false", Frame(graph));
    }

    [Fact]
    public async Task WhileMaximisedAnOpenPickerTakesEscapeFirstAndTheNextEscapeRestores()     // R8, B28
    {
        using var context = GraphTestContext.Create(Api());
        var graph = Maximised(context);
        OpenPicker(graph);

        // The page script reports the open picker as the key goes down, and the picker, holding focus, closes itself.
        Picker(graph).KeyDown(new KeyboardEventArgs { Key = "Escape" });
        await PressEscape(context, pickerOpen: true);

        graph.WaitForAssertion(() => Assert.False(Picker(graph).HasAttribute("open")));
        AssertPickerSummaryFocused(context, graph);
        Assert.Equal("true", Frame(graph));

        await PressEscape(context);
        graph.WaitForAssertion(() => Assert.Equal("false", Frame(graph)));
    }

    [Fact]
    public async Task WhileMaximisedEscapeClosesAnOpenPickerEvenWithFocusOutsideIt()          // R8, B28
    {
        using var context = GraphTestContext.Create(Api());
        var graph = Maximised(context);
        OpenPicker(graph);

        await PressEscape(context, pickerOpen: true);

        graph.WaitForAssertion(() => Assert.False(Picker(graph).HasAttribute("open")));
        AssertPickerSummaryFocused(context, graph);
        Assert.Equal("true", Frame(graph));
    }

    [Fact]
    public async Task WhileMaximisedAnArmedMoveTakesEscapeBeforeAnOpenPicker()                 // R8, B28
    {
        using var context = GraphTestContext.Create(Api());
        var canvas = GraphTestContext.SetupDiagram(context);
        var graph = Render(context);
        graph.WaitForElement("button[data-graph-inspect-node]").Click();
        Button(graph, "Maximise").Click();
        OpenPicker(graph);
        Button(graph, "Move").Click();
        graph.WaitForAssertion(() => Assert.Equal("true", graph.Find("[data-graph-diagram]").GetAttribute("data-graph-move-armed")));
        var focuses = Focuses(context);

        // One key, one action: the Escape the diagram takes to disarm the Move leaves the picker open, and focus where it is.
        graph.Find("[data-graph-diagram]").KeyDown(new KeyboardEventArgs { Key = "Escape" });
        await PressEscape(context, moveArmed: true, pickerOpen: true);

        graph.WaitForAssertion(() => Assert.Single(canvas.Invocations["disarm"]));
        Assert.True(Picker(graph).HasAttribute("open"));
        Assert.Equal(focuses, Focuses(context));
        Assert.Equal("true", Frame(graph));

        // The next Escape closes the picker, and only that.
        await PressEscape(context, pickerOpen: true);
        graph.WaitForAssertion(() => Assert.False(Picker(graph).HasAttribute("open")));
        AssertPickerSummaryFocused(context, graph);
        Assert.Equal("true", Frame(graph));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task WhileMaximisedAnOpenDialogOrAFocusedFormTakesEscapeBeforeAnOpenPicker(bool dialogOpen, bool formFocused) // R8
    {
        using var context = GraphTestContext.Create(Api());
        var graph = Maximised(context);
        OpenPicker(graph);
        var focuses = Focuses(context);

        await PressEscape(context, dialogOpen: dialogOpen, formFocused: formFocused, pickerOpen: true);

        Assert.True(Picker(graph).HasAttribute("open"));
        Assert.Equal(focuses, Focuses(context));
        Assert.Equal("true", Frame(graph));

        // Once the dialog has closed or the form let go of focus, Escape closes the picker.
        await PressEscape(context, pickerOpen: true);
        graph.WaitForAssertion(() => Assert.False(Picker(graph).HasAttribute("open")));
        AssertPickerSummaryFocused(context, graph);
        Assert.Equal("true", Frame(graph));
    }

    [Fact]
    public async Task EscapeRestoresAfterTheDirectionWasChanged()
    {
        using var context = GraphTestContext.Create(Api());
        var graph = Maximised(context);
        graph.Find("select[aria-label=Direction]").Change("incoming");
        graph.WaitForAssertion(() => Assert.Contains("incoming", graph.Markup));

        await PressEscape(context);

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
    public void MaximiseMakesThePageBehindInertAndRestoreReleasesIt()
    {
        using var context = GraphTestContext.Create(Api());
        var graph = Maximised(context);
        graph.WaitForAssertion(() => Assert.Equal([true], FrameCalls(context)));

        Button(graph, "Restore").Click();

        graph.WaitForAssertion(() => Assert.Equal([true, false], FrameCalls(context)));
    }

    [Fact]
    public async Task LeavingThePageWhileMaximisedReleasesThePageBehind()
    {
        using var context = GraphTestContext.Create(Api());
        var graph = Maximised(context);
        graph.WaitForAssertion(() => Assert.Equal([true], FrameCalls(context)));

        await context.DisposeComponentsAsync();

        Assert.Equal([true, false], FrameCalls(context));
    }

    [Fact]
    public void FollowingALinkToAnotherGraphWhileMaximisedReleasesThePageBehind()
    {
        using var context = GraphTestContext.Create(Api());
        var graph = Maximised(context);
        graph.WaitForAssertion(() => Assert.Equal([true], FrameCalls(context)));

        graph.Render(args => args.Add(component => component.Key, WorkspaceLinks.Encode(new PublishedKey("fixture/warehouse", "node", "https://example.test/warehouse#Order"))));

        graph.WaitForAssertion(() =>
        {
            Assert.Equal("false", Frame(graph));
            Assert.Equal([true, false], FrameCalls(context));
        });
    }

    [Fact]
    public void NoKeyHandlerWrapsTheExplorer()
    {
        using var context = GraphTestContext.Create(Api());
        var graph = Maximised(context);

        // A wrapper handler re-rendered the whole explorer on every keystroke; Escape now reaches .NET from the page script.
        Assert.Throws<MissingEventHandlerException>(() => graph.Find(".graph-explorer").KeyDown(new KeyboardEventArgs { Key = "Escape" }));
        Assert.Throws<MissingEventHandlerException>(() => graph.Find(".graph-stage").KeyDown(new KeyboardEventArgs { Key = "a" }));
    }

    [Fact]
    public void TheFrameStatusIsAnnouncedButNotShown()
    {
        using var context = GraphTestContext.Create(Api());
        var graph = Maximised(context);
        var status = graph.Find("[data-graph-frame-status]");

        Assert.Contains("visually-hidden", status.ClassList);
        Assert.Equal("polite", status.GetAttribute("aria-live"));
        Assert.Equal("Graph maximised", status.TextContent.Trim());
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
