using System.Text.Json;
using Bunit;
using RuntimeKnowledge.Contracts;
using RuntimeKnowledge.Web.Components;
using RuntimeKnowledge.Web.Pages;
using RuntimeKnowledge.Web.Services;
using Xunit;
using static RuntimeKnowledge.Tests.GraphExplorerNavigationTests;

namespace RuntimeKnowledge.Tests;

// B22, Q5: after an arrangement reopens with its entities changed (B30), what expansion places that the arrangement does
// not hold is marked as new to it, in the diagram and in the list of neighbours, until the reader dismisses the marks,
// saves or follows an entity.
public sealed partial class GraphExplorerArrangementTests
{
    private const string DismissMarks = "button[data-graph-dismiss-marks]";
    private const string LateNew = "Late · fixture/ecommerce (new)";

    // Expanding the hub finds Late, a neighbour the arrangement does not hold.
    private static Task<HttpResponseMessage> TraverseToLate(TraversalRequest request, CancellationToken token) =>
        request.Start == Hub
            ? Task.FromResult(Json(new TraversalResult("snapshot", [new TraversalPath([Step(Hub, Late, "late")])], [], false,
                [Entity(Hub), Entity(Late)])))
            : Traverse(request, token);

    private static ArrangementHandler LateHandler(bool changed) =>
        new(_ => Json(PageOne(null) with { Change = new(changed, 0) }), _ => throw new InvalidOperationException("No later page"),
            TraverseToLate) { List = ListOf(Summary(Record)) };

    // The node ids of the newest render that carried the marks, or null when none did.
    private static string[]? SentMarks(BunitContext context, BunitJSModuleInterop canvas)
    {
        foreach (var call in GraphTestContext.Invocations(context, canvas, "render").Reverse())
        {
            var marks = JsonSerializer.SerializeToElement(call.Arguments[0], new JsonSerializerOptions(JsonSerializerDefaults.Web))
                .GetProperty("newToArrangement");
            if (marks.ValueKind == JsonValueKind.Array) return marks.EnumerateArray().Select(id => id.GetString()!).ToArray();
        }
        return null;
    }

    private static string Neighbours(IRenderedComponent<GraphExplorer> graph) =>
        graph.Find("section[aria-label='Graph neighbours']").TextContent;

    private static IRenderedComponent<GraphExplorer> MarkedLate(BunitContext context, BunitJSModuleInterop canvas)
    {
        var graph = RenderArrangement(context);
        graph.WaitForAssertion(() => Assert.Equal(new[] { WorkspaceLinks.GraphNodeId(Late) }, SentMarks(context, canvas)));
        graph.WaitForAssertion(() => Assert.Contains(LateNew, Neighbours(graph)));
        return graph;
    }

    [Fact]
    public void AnOpenWhoseEntitiesChangedMarksWhatExpansionPlacesThatTheArrangementDoesNotHold()  // B22, Q5
    {
        var api = LateHandler(changed: true);
        using var context = GraphTestContext.Create(api);
        var canvas = GraphTestContext.SetupDiagram(context);

        var graph = MarkedLate(context, canvas);

        // Only Late: the saved entities the arrangement holds are not new to it.
        Assert.DoesNotContain("A · fixture/ecommerce (new)", Neighbours(graph));
        Assert.DoesNotContain("Hub · fixture/ecommerce (new)", graph.Markup);
        // The list of neighbours names the mark, so it reaches assistive technology too.
        Assert.NotNull(graph.Find($"button[aria-label='Follow {LateNew}']"));
        // Dismiss marks is on the toolbar, which the maximised frame shows as well.
        var dismiss = graph.Find($".graph-stage .actions {DismissMarks}");
        Assert.Equal("Dismiss marks", dismiss.TextContent.Trim());
        Assert.Equal("Entities marked (new) are new to this arrangement.",
            graph.Find($"#{dismiss.GetAttribute("aria-describedby")}").TextContent.Trim());
        Button(graph, "Maximise").Click();
        graph.WaitForAssertion(() => Assert.Equal("true", graph.Find(".graph-explorer").GetAttribute("data-graph-maximised")));
        Assert.NotNull(graph.Find($".graph-stage .actions {DismissMarks}"));
    }

    [Fact]
    public void TheInspectorNamesAnEntityNewToTheArrangement()                                    // B22, Q5
    {
        var api = LateHandler(changed: true);
        using var context = GraphTestContext.Create(api);
        var canvas = GraphTestContext.SetupDiagram(context);
        var graph = MarkedLate(context, canvas);
        var diagram = graph.FindComponent<GraphDiagram>().Instance;

        graph.InvokeAsync(() => diagram.InspectGraphItem(WorkspaceLinks.GraphNodeId(Late))).GetAwaiter().GetResult();
        // The test server describes every entity as "Order".
        graph.WaitForAssertion(() => Assert.Equal("Order · fixture/ecommerce (new)", graph.Find("section[aria-label='Graph details'] h3").TextContent.Trim()));

        // The focus is saved in the arrangement, so it is not new to it.
        graph.InvokeAsync(() => diagram.InspectGraphItem(WorkspaceLinks.GraphNodeId(Hub))).GetAwaiter().GetResult();
        graph.WaitForAssertion(() => Assert.Equal("Order · fixture/ecommerce", graph.Find("section[aria-label='Graph details'] h3").TextContent.Trim()));
    }

    [Fact]
    public void AnOpenWhoseEntitiesDidNotChangeMarksNothing()                                    // B22
    {
        var api = LateHandler(changed: false);
        using var context = GraphTestContext.Create(api);
        var canvas = GraphTestContext.SetupDiagram(context);

        var graph = RenderArrangement(context);

        graph.WaitForAssertion(() => Assert.Contains("Late · fixture/ecommerce", Neighbours(graph)));
        Assert.Null(SentMarks(context, canvas));
        Assert.DoesNotContain("(new)", graph.Markup);
        Assert.Empty(graph.FindAll(DismissMarks));
    }

    [Theory]
    [InlineData("dismiss")]
    [InlineData("save")]
    [InlineData("save as")]
    [InlineData("follow")]
    [InlineData("automatic")]
    [InlineData("direction")]
    public async Task TheMarksGoWhenTheReaderDismissesThemSavesFollowsOrLeavesTheArrangement(string action) // B22
    {
        var api = LateHandler(changed: true);
        using var context = GraphTestContext.Create(api);
        var canvas = GraphTestContext.SetupDiagram(context);
        FakeDrawing(canvas, (Hub, 0, 0), (A, 10, 0), (B, 20, 0), (C, 30, 0), (Late, 40, 0));
        var graph = MarkedLate(context, canvas);

        switch (action)
        {
            case "dismiss":
                graph.Find(DismissMarks).Click();
                break;
            case "save":
                Button(graph, "Save").Click();
                break;
            case "save as":
                SaveAs(graph, "Copy");
                break;
            case "follow":
                await Follow(graph, A);
                break;
            case "automatic":
                graph.Find("details[data-view-picker] > summary").Click();
                PickerEntry(graph, "Automatic placement").Click();
                break;
            case "direction":
                graph.Find("select[aria-label=Direction]").Change("incoming");
                break;
        }

        graph.WaitForAssertion(() => Assert.Empty(graph.FindAll(DismissMarks)));
        graph.WaitForAssertion(() => Assert.DoesNotContain("(new)", graph.Markup));
        // Within the same exploration the diagram is told to drop the marks; a new exploration starts without any.
        if (action is "dismiss" or "save" or "save as" or "follow")
            graph.WaitForAssertion(() => Assert.Equal(Array.Empty<string>(), SentMarks(context, canvas)));
    }

    [Fact]
    public void DismissingTheMarksMovesFocusToInspectFocus()                                     // B22, Q5
    {
        var api = LateHandler(changed: true);
        using var context = GraphTestContext.Create(api);
        var canvas = GraphTestContext.SetupDiagram(context);
        var graph = MarkedLate(context, canvas);
        var inspectFocus = Field<GraphExplorer>(graph.Instance, "focusDetails");

        graph.Find(DismissMarks).Click();

        graph.WaitForAssertion(() => Assert.Equal(1, Focuses(context, inspectFocus)));
        // The change notice is not a mark: it stays until the reader leaves the saved view.
        Assert.Equal(EntitiesChanged, ChangeNotice(graph));
    }
}
