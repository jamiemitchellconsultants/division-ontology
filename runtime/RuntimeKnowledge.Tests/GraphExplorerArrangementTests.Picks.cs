using System.Net;
using Bunit;
using RuntimeKnowledge.Contracts;
using Xunit;
using static RuntimeKnowledge.Tests.GraphExplorerNavigationTests;

namespace RuntimeKnowledge.Tests;

// R57: a view picked in the picker that fails to open leaves the view on screen as it was, and says so plainly.
public sealed partial class GraphExplorerArrangementTests
{
    private const string PickInterrupted = "Your current view is kept. Reload to finish loading it.";

    // The first open is the arrangement by link; the second is the view picked, answered by `picked`; later ones by `then`.
    private static Func<OpenArrangementRequest, HttpResponseMessage> PickAnswers(Func<HttpResponseMessage> picked,
        Func<HttpResponseMessage>? then = null)
    {
        var opened = 0;
        return _ => Interlocked.Increment(ref opened) switch
        {
            1 => Json(PageOne()),
            2 => picked(),
            _ => (then ?? (() => Json(PageOne())))()
        };
    }

    [Fact]
    public void ASaveStillRunningWhenAPickFailsStillAppliesToTheViewKept()                       // R49, R57
    {
        using var gate = new ManualResetEventSlim();
        var gone = Summary(Record with { Id = SavedId, Name = "Gone view" });
        var api = new ArrangementHandler(PickAnswers(() => Problem(HttpStatusCode.NotFound, "arrangementNotFound")),
            _ => Json(PageTwo()), Traverse)
        {
            List = ListOf(Summary(Record), gone),
            Save = changes =>
            {
                gate.Wait(TimeSpan.FromSeconds(10));
                return Json(new ArrangementSaved(ArrangementId, changes.ExpectedVersion + 1, 1));
            }
        };
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), (Hub, 0, 0), (A, 10, 0), (B, 20, 0), (C, 30, 0));
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);
        graph.WaitForAssertion(() => Assert.Equal("Ordering view · 2 views", graph.Find("details[data-view-picker] > summary").TextContent.Trim()));

        Button(graph, "Save").Click();
        graph.WaitForAssertion(() => Assert.Single(api.Saves));
        graph.Find("details[data-view-picker] > summary").Click();
        PickerEntry(graph, "Gone view").Click();
        graph.WaitForAssertion(() => Assert.Equal("That view no longer exists.", graph.Find("[data-graph-arrangement-notice]").TextContent.Trim()));
        gate.Set();

        // The pick never replaced the view, so the save belongs to the arrangement still open, and its new version is kept.
        graph.WaitForAssertion(() => Assert.Equal(2, OpenRecord(graph)?.Version));
        Assert.Equal(ArrangementId, OpenRecord(graph)?.Id);
        graph.WaitForAssertion(() => Assert.Equal("Saved “Ordering view”.", ArrangementStatus(graph)));
        Button(graph, "Save").Click();
        graph.WaitForAssertion(() => Assert.Equal(2, api.Saves.Count));
        Assert.Equal(2, api.Saves.Last().Changes.ExpectedVersion);
    }

    [Fact]
    public void ASaveStillRunningWhenAPickOpensOnlySaysWhatHappened()                            // R49, R57
    {
        using var gate = new ManualResetEventSlim();
        var other = Record with { Id = SavedId, Name = "Other view", Version = 7 };
        var api = new ArrangementHandler(PickAnswers(() => Json(PageOne(null, other))), _ => Json(PageTwo()), Traverse)
        {
            List = ListOf(Summary(Record), Summary(other)),
            Save = changes =>
            {
                gate.Wait(TimeSpan.FromSeconds(10));
                return Json(new ArrangementSaved(ArrangementId, changes.ExpectedVersion + 1, 1));
            }
        };
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), (Hub, 0, 0), (A, 10, 0), (B, 20, 0), (C, 30, 0));
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);
        graph.WaitForAssertion(() => Assert.Equal("Ordering view · 2 views", graph.Find("details[data-view-picker] > summary").TextContent.Trim()));

        Button(graph, "Save").Click();
        graph.WaitForAssertion(() => Assert.Single(api.Saves));
        graph.Find("details[data-view-picker] > summary").Click();
        PickerEntry(graph, "Other view").Click();
        graph.WaitForAssertion(() => Assert.Equal(SavedId, OpenRecord(graph)?.Id));
        gate.Set();

        graph.WaitForAssertion(() => Assert.Equal("Saved “Ordering view”.", ArrangementStatus(graph)));
        Assert.Equal(SavedId, OpenRecord(graph)?.Id);
        Assert.Equal(7, OpenRecord(graph)?.Version);
        Assert.EndsWith($"graph/arrangement/{SavedId:D}", Navigation(context).Uri);
    }

    [Fact]
    public void APickThatFailsWhileTheOpenOnesPagesLoadSaysTheViewIsKeptAndWhichActionDoesWhat() // B9, R57
    {
        var lastPage = new ManualResetEventSlim();
        var other = Record with { Id = SavedId, Name = "Other view" };
        var api = new ArrangementHandler(PickAnswers(() => Problem(HttpStatusCode.InternalServerError, "unavailable"),
                () => Json(PageOne(null, other))),
            _ =>
            {
                lastPage.Wait(TimeSpan.FromSeconds(10));
                return Json(PageTwo());
            }, Traverse) { List = ListOf(Summary(Record), Summary(other)) };
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupDiagram(context);
        var graph = RenderArrangement(context);
        Assert.True(SpinWait.SpinUntil(() => api.Opens.Count == 2, TimeSpan.FromSeconds(5)));
        graph.WaitForAssertion(() => Assert.Equal("Ordering view · 2 views", graph.Find("details[data-view-picker] > summary").TextContent.Trim()));
        graph.Find("details[data-view-picker] > summary").Click();

        PickerEntry(graph, "Other view").Click();

        graph.WaitForAssertion(() => Assert.Equal(PickInterrupted, Status(graph)));
        Assert.Contains("Could not open “Other view”.", graph.Markup);
        Assert.Equal("Try opening “Other view” again", graph.Find("button[data-graph-retry]").TextContent.Trim());
        Assert.DoesNotContain("Retry", Offered(graph));
        Assert.Contains("Reload", Offered(graph));
        Assert.Equal(ArrangementId, OpenRecord(graph)?.Id);
        lastPage.Set();

        graph.InvokeAsync(() => graph.Find("button[data-graph-retry]").Click()).GetAwaiter().GetResult();

        graph.WaitForAssertion(() => Assert.Equal(SavedId, OpenRecord(graph)?.Id));
        Assert.Equal($"/api/arrangements/{SavedId:D}/open", api.OpenPaths.Last());
        graph.WaitForAssertion(() => Assert.NotEqual(PickInterrupted, Status(graph)));
    }

    [Fact]
    public void APickThatFailsAfterTheOpenOneFinishedOffersOnlyToTryItAgain()                   // R57
    {
        var other = Record with { Id = SavedId, Name = "Other view" };
        var api = new ArrangementHandler(PickAnswers(() => Problem(HttpStatusCode.InternalServerError, "unavailable")),
            _ => Json(PageTwo()), Traverse) { List = ListOf(Summary(Record), Summary(other)) };
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupDiagram(context);
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);
        graph.WaitForAssertion(() => Assert.Equal("Ordering view · 2 views", graph.Find("details[data-view-picker] > summary").TextContent.Trim()));
        graph.Find("details[data-view-picker] > summary").Click();

        PickerEntry(graph, "Other view").Click();

        graph.WaitForAssertion(() => Assert.Equal("Try opening “Other view” again", graph.Find("button[data-graph-retry]").TextContent.Trim()));
        Assert.DoesNotContain("Reload", Offered(graph));
        Assert.NotEqual(PickInterrupted, Status(graph));
        Assert.Equal(ArrangementId, OpenRecord(graph)?.Id);
    }
}
