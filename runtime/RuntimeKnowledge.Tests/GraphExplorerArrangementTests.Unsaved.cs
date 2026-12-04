using System.Net;
using Bunit;
using RuntimeKnowledge.Contracts;
using RuntimeKnowledge.Web.Components;
using RuntimeKnowledge.Web.Pages;
using RuntimeKnowledge.Web.Services;
using Xunit;
using static RuntimeKnowledge.Tests.GraphExplorerNavigationTests;

namespace RuntimeKnowledge.Tests;

// Task 25 (B15, Q5, R60): the explorer says when the layout has unsaved changes, and asks before a view, a reset or
// leaving the explorer would lose them.
public sealed partial class GraphExplorerArrangementTests
{
    private const string UnsavedDialog = "dialog[data-graph-unsaved-dialog]";

    private static LayoutMemory HeldOf(params (PublishedKey Key, double X, double Y)[] held)
    {
        var memory = new LayoutMemory();
        memory.Hold(held.Select(entry => (entry.Key, new HeldPoint(entry.X, entry.Y))));
        return memory;
    }

    private static readonly (PublishedKey, double, double)[] SavedPositions = [(Hub, 0, 0), (A, 10, 0), (B, 20, 0), (C, 30, 0)];

    [Fact]
    public void HeldPositionsWithinHalfAUnitOfTheOpenRecordAreNotUnsaved()                       // B15
    {
        var session = new ArrangementSession();
        session.Opened(Record);

        Assert.False(session.HasUnsavedChanges(HeldOf(SavedPositions), Hub, "outgoing"));
        Assert.False(session.HasUnsavedChanges(HeldOf((Hub, 0, 0), (A, 10.3, 0.3), (B, 20, 0), (C, 30, 0)), Hub, "outgoing"));
        Assert.True(session.HasUnsavedChanges(HeldOf((Hub, 0, 0), (A, 15, 0), (B, 20, 0), (C, 30, 0)), Hub, "outgoing"));
        // A key the record holds that is no longer held, or one held that the record does not hold, is a change.
        Assert.True(session.HasUnsavedChanges(HeldOf((Hub, 0, 0), (A, 10, 0), (B, 20, 0)), Hub, "outgoing"));
        Assert.True(session.HasUnsavedChanges(HeldOf([.. SavedPositions, (Late, 1, 1)]), Hub, "outgoing"));
        // So are another focus and another direction.
        Assert.True(session.HasUnsavedChanges(HeldOf(SavedPositions), A, "outgoing"));
        Assert.True(session.HasUnsavedChanges(HeldOf(SavedPositions), Hub, "both"));
    }

    [Fact]
    public void UnsavedPositionsIgnoreTheFocusAndDirection()                                     // R68, #349
    {
        var session = new ArrangementSession();
        session.Opened(Record);

        Assert.False(session.HasUnsavedPositions(HeldOf(SavedPositions)));
        Assert.False(session.HasUnsavedPositions(HeldOf((Hub, 0, 0), (A, 10.3, 0.3), (B, 20, 0), (C, 30, 0))));
        Assert.True(session.HasUnsavedPositions(HeldOf((Hub, 0, 0), (A, 15, 0), (B, 20, 0), (C, 30, 0))));
        Assert.True(session.HasUnsavedPositions(HeldOf((Hub, 0, 0), (A, 10, 0), (B, 20, 0))));
        Assert.True(session.HasUnsavedPositions(HeldOf([.. SavedPositions, (Late, 1, 1)])));
    }

    [Fact]
    public void WithNoArrangementOpenAnyHeldPositionIsUnsaved()                                    // B15
    {
        var session = new ArrangementSession();

        Assert.False(session.HasUnsavedChanges(new LayoutMemory(), Hub, "both"));
        Assert.True(session.HasUnsavedChanges(HeldOf((A, 1, 1)), Hub, "both"));
        Assert.False(session.HasUnsavedPositions(new LayoutMemory()));
        Assert.True(session.HasUnsavedPositions(HeldOf((A, 1, 1))));
    }

    private static string UnsavedMarker(IRenderedComponent<GraphExplorer> graph) => graph.Find("[data-graph-unsaved]").TextContent.Trim();

    private static string[] LeaveChoices(IRenderedComponent<GraphExplorer> graph) =>
        graph.FindAll($"{UnsavedDialog} button").Select(button => button.TextContent.Trim()).ToArray();

    private static AngleSharp.Dom.IElement LeaveChoice(IRenderedComponent<GraphExplorer> graph, string text)
    {
        graph.WaitForAssertion(() => Assert.Contains(text, LeaveChoices(graph)));
        return graph.FindAll($"{UnsavedDialog} button").Single(button => button.TextContent.Trim() == text);
    }

    // How many times the element was given focus through ElementReference.FocusAsync.
    private static int Focuses(BunitContext context, Microsoft.AspNetCore.Components.ElementReference element) =>
        GraphTestContext.Invocations(context).Count(call => call.Identifier.EndsWith("domWrapper.focus", StringComparison.Ordinal) &&
            call.Arguments[0] is Microsoft.AspNetCore.Components.ElementReference focused && focused.Id == element.Id);

    private static Microsoft.AspNetCore.Components.ElementReference Field<T>(object instance, string name) =>
        (Microsoft.AspNetCore.Components.ElementReference)typeof(T).GetField(name,
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(instance)!;

    private static bool[] UnloadGuards(BunitContext context) =>
        GraphTestContext.Invocations(context).Where(call => call.Identifier == "graphExplorer.guardUnload")
            .Select(call => (bool)call.Arguments[0]!).ToArray();

    // P1 is open by its link and moved by 5 units; S1 is another view of the same focus.
    private static readonly ArrangementRecord S1 = Record with
        { Id = Guid.Parse("9e8d7c6b-5a49-4382-a716-1f2e3d4c5b6a"), Name = "S1", Scope = "shared" };

    private IRenderedComponent<GraphExplorer> MovedOnP1(BunitContext context, ArrangementHandler api)
    {
        FakeDrawing(GraphTestContext.SetupDiagram(context), SavedPositions);
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);
        graph.WaitForAssertion(() => Assert.Equal("Ordering view · 2 views", graph.Find("details[data-view-picker] > summary").TextContent.Trim()));
        Move(graph, A, 15, 0).GetAwaiter().GetResult();
        graph.WaitForAssertion(() => Assert.Equal("Unsaved changes", UnsavedMarker(graph)));
        return graph;
    }

    private static ArrangementHandler P1AndS1(Func<ArrangementChanges, HttpResponseMessage>? save = null)
    {
        var opened = 0;
        return new ArrangementHandler(_ => Json(Interlocked.Increment(ref opened) == 1 ? PageOne() : PageOne(null, S1)),
            _ => Json(PageTwo()), Traverse)
        {
            List = ListOf(Summary(Record), Summary(S1)),
            Save = save ?? (changes => Json(new ArrangementSaved(ArrangementId, changes.ExpectedVersion + 1, 1)))
        };
    }

    private static void PickS1(IRenderedComponent<GraphExplorer> graph)
    {
        graph.Find("details[data-view-picker] > summary").Click();
        PickerEntry(graph, "S1").Click();
    }

    [Fact]
    public async Task MovingAnEntityByLessThanHalfAUnitLeavesNoUnsavedMarkerAndFiveUnitsShowsIt() // B15, Q5
    {
        var api = P1AndS1();
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), SavedPositions);
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);
        var marker = graph.Find("[data-graph-unsaved]");
        Assert.Equal("status", marker.GetAttribute("role"));
        Assert.Equal("polite", marker.GetAttribute("aria-live"));

        await Move(graph, A, 10.4, 0);
        graph.WaitForAssertion(() => Assert.Equal(new HeldPoint(10.4, 0), graph.FindComponent<GraphDiagram>().Instance.Memory!.Held[A]));
        Assert.Equal("", UnsavedMarker(graph));
        Assert.DoesNotContain(true, UnloadGuards(context));

        await Move(graph, A, 15, 0);

        graph.WaitForAssertion(() => Assert.Equal("Unsaved changes", UnsavedMarker(graph)));
        graph.WaitForAssertion(() => Assert.Equal([true], UnloadGuards(context)));

        // Once the explorer has gone, leaving the page no longer asks.
        await graph.Instance.DisposeAsync();
        Assert.Equal([true, false], UnloadGuards(context));
    }

    [Fact]
    public void ChoosingAnotherViewWithUnsavedChangesAsksAndCancelKeepsTheViewOpen()               // B15, Q5
    {
        var api = P1AndS1();
        using var context = GraphTestContext.Create(api);
        var graph = MovedOnP1(context, api);
        var opens = api.OpenPaths.Count;

        PickS1(graph);

        graph.WaitForAssertion(() => Assert.Equal(["Save", "Save as", "Discard", "Cancel"], LeaveChoices(graph)));
        Assert.Contains(GraphTestContext.Invocations(context), call => call.Identifier == "graphExplorer.showDialog");
        Assert.Contains("“Ordering view” has unsaved changes.", graph.Find(UnsavedDialog).TextContent);
        var summary = Field<ViewPicker>(graph.FindComponent<ViewPicker>().Instance, "summary");
        var focused = Focuses(context, summary);
        LeaveChoice(graph, "Cancel").Click();

        graph.WaitForAssertion(() => Assert.Empty(LeaveChoices(graph)));
        // Q5: focus goes back to the picker, whose entry that asked has gone.
        graph.WaitForAssertion(() => Assert.Equal(focused + 1, Focuses(context, summary)));
        Assert.Equal(opens, api.OpenPaths.Count);
        Assert.Equal(ArrangementId, OpenRecord(graph)?.Id);
        Assert.Equal(new HeldPoint(15, 0), graph.FindComponent<GraphDiagram>().Instance.Memory!.Held[A]);
        Assert.Equal("Unsaved changes", UnsavedMarker(graph));
    }

    [Fact]
    public void EscapeOnTheUnsavedDialogStaysAsCancelDoes()                                         // B15, Q5
    {
        var api = P1AndS1();
        using var context = GraphTestContext.Create(api);
        var graph = MovedOnP1(context, api);
        var opens = api.OpenPaths.Count;
        PickS1(graph);
        LeaveChoice(graph, "Cancel");

        // The browser closes a modal dialog on Escape and reports it with a close event.
        graph.Find(UnsavedDialog).TriggerEvent("onclose", EventArgs.Empty);

        graph.WaitForAssertion(() => Assert.Empty(LeaveChoices(graph)));
        Assert.Equal(opens, api.OpenPaths.Count);
        Assert.Equal(ArrangementId, OpenRecord(graph)?.Id);
    }

    [Fact]
    public void DiscardOpensTheChosenView()                                                          // B15
    {
        var api = P1AndS1();
        using var context = GraphTestContext.Create(api);
        var graph = MovedOnP1(context, api);
        PickS1(graph);

        LeaveChoice(graph, "Discard").Click();

        graph.WaitForAssertion(() => Assert.Equal(S1.Id, OpenRecord(graph)?.Id));
        Assert.Empty(api.Saves);
        Assert.Empty(LeaveChoices(graph));
        graph.WaitForAssertion(() => Assert.Equal("", UnsavedMarker(graph)));
        graph.WaitForAssertion(() => Assert.Equal([true, false], UnloadGuards(context)));
    }

    [Fact]
    public void SaveSavesTheOpenArrangementThenOpensTheChosenView()                                // B15
    {
        var api = P1AndS1();
        using var context = GraphTestContext.Create(api);
        var graph = MovedOnP1(context, api);
        PickS1(graph);

        LeaveChoice(graph, "Save").Click();

        graph.WaitForAssertion(() => Assert.Equal(S1.Id, OpenRecord(graph)?.Id));
        var (path, changes) = Assert.Single(api.Saves);
        Assert.Equal($"/api/arrangements/{ArrangementId:D}", path);
        Assert.Contains(changes.Positions, position => position == new HeldPosition(A, 15, 0));
        Assert.Equal($"/api/arrangements/{S1.Id:D}/open", api.OpenPaths.Last());
    }

    [Fact]
    public void AFailedSaveStaysOnTheOpenArrangement()                                              // B15
    {
        var api = P1AndS1(_ => Problem(HttpStatusCode.InternalServerError, "unavailable"));
        using var context = GraphTestContext.Create(api);
        var graph = MovedOnP1(context, api);
        var opens = api.OpenPaths.Count;
        PickS1(graph);

        LeaveChoice(graph, "Save").Click();

        graph.WaitForAssertion(() => Assert.StartsWith("Could not save “Ordering view”.", ArrangementStatus(graph)));
        Assert.Equal(opens, api.OpenPaths.Count);
        Assert.Equal(ArrangementId, OpenRecord(graph)?.Id);
        Assert.Equal("Unsaved changes", UnsavedMarker(graph));
    }

    [Fact]
    public void SaveAsAsksForANameSavesThenOpensTheChosenViewAndCancellingItStays()                // B15
    {
        var api = P1AndS1();
        using var context = GraphTestContext.Create(api);
        var graph = MovedOnP1(context, api);
        var opens = api.OpenPaths.Count;
        PickS1(graph);
        LeaveChoice(graph, "Save as").Click();
        graph.WaitForElement("dialog[data-arrangement-name-dialog] input");
        graph.Find("dialog[data-arrangement-name-dialog] button[data-arrangement-cancel]").Click();
        graph.WaitForAssertion(() => Assert.Empty(graph.FindAll("dialog[data-arrangement-name-dialog] input")));
        Assert.Equal(opens, api.OpenPaths.Count);
        Assert.Equal(ArrangementId, OpenRecord(graph)?.Id);

        PickS1(graph);
        LeaveChoice(graph, "Save as").Click();
        graph.WaitForElement("dialog[data-arrangement-name-dialog] input").Change("My copy");
        graph.Find("dialog[data-arrangement-name-dialog] form").Submit();

        graph.WaitForAssertion(() => Assert.Equal(S1.Id, OpenRecord(graph)?.Id));
        Assert.Equal("My copy", Assert.Single(api.Drafts).Name);
        Assert.Equal($"/api/arrangements/{S1.Id:D}/open", api.OpenPaths.Last());
    }

    [Fact]
    public void AutomaticPlacementWithUnsavedChangesAsks()                                          // B15
    {
        var api = P1AndS1();
        using var context = GraphTestContext.Create(api);
        var graph = MovedOnP1(context, api);
        graph.Find("details[data-view-picker] > summary").Click();
        Button(graph, "Automatic placement").Click();
        LeaveChoice(graph, "Cancel").Click();
        graph.WaitForAssertion(() => Assert.Empty(LeaveChoices(graph)));
        Assert.Equal(ArrangementId, OpenRecord(graph)?.Id);

        graph.Find("details[data-view-picker] > summary").Click();
        Button(graph, "Automatic placement").Click();
        LeaveChoice(graph, "Discard").Click();

        graph.WaitForAssertion(() => Assert.Null(OpenRecord(graph)));
        Assert.Empty(graph.FindComponent<GraphDiagram>().Instance.Memory!.Held);
    }

    [Fact]
    public async Task ResetLayoutWithHeldPositionsNoArrangementHoldsAsksWithoutSave()            // B7, B15
    {
        var api = new ArrangementHandler(_ => Json(PageOne()), _ => Json(PageTwo()), TraverseHub);
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), (Hub, 0, 0), (A, 10, 0), (B, 20, 0));
        var graph = RenderEntity(context);
        graph.WaitForAssertion(() => Assert.NotEmpty(graph.FindAll("[data-graph-diagram]")));
        await Move(graph, A, 50, 50);
        graph.WaitForAssertion(() => Assert.Equal("Unsaved changes", UnsavedMarker(graph)));

        Button(graph, "Reset layout").Click();

        graph.WaitForAssertion(() => Assert.Equal(["Save as", "Discard", "Cancel"], LeaveChoices(graph)));
        Assert.Contains("aren't saved in an arrangement", graph.Find(UnsavedDialog).TextContent);
        var reset = Field<GraphExplorer>(graph.Instance, "resetButton");
        var focused = Focuses(context, reset);
        LeaveChoice(graph, "Cancel").Click();
        graph.WaitForAssertion(() => Assert.Empty(LeaveChoices(graph)));
        graph.WaitForAssertion(() => Assert.Equal(focused + 1, Focuses(context, reset)));
        Assert.Single(graph.FindComponent<GraphDiagram>().Instance.Memory!.Held);

        Button(graph, "Reset layout").Click();
        LeaveChoice(graph, "Discard").Click();

        graph.WaitForAssertion(() => Assert.Empty(graph.FindComponent<GraphDiagram>().Instance.Memory!.Held));
        // Undo reset brings the positions back without asking.
        Button(graph, "Undo reset").Click();
        graph.WaitForAssertion(() => Assert.Single(graph.FindComponent<GraphDiagram>().Instance.Memory!.Held));
        Assert.Empty(LeaveChoices(graph));
    }

    [Fact]
    public void LeavingTheExplorerWithUnsavedChangesAsksThroughTheLocationChangingHandler()       // B15, R60
    {
        var api = P1AndS1();
        using var context = GraphTestContext.Create(api);
        var graph = MovedOnP1(context, api);
        var address = Navigation(context).Uri;

        graph.InvokeAsync(() => Navigation(context).NavigateTo("graph/arrangements")).GetAwaiter().GetResult();

        graph.WaitForAssertion(() => Assert.Equal(["Save", "Save as", "Discard", "Cancel"], LeaveChoices(graph)));
        Assert.Equal(address, Navigation(context).Uri);
        LeaveChoice(graph, "Cancel").Click();
        graph.WaitForAssertion(() => Assert.Empty(LeaveChoices(graph)));
        Assert.Equal(address, Navigation(context).Uri);

        graph.InvokeAsync(() => Navigation(context).NavigateTo("graph/arrangements")).GetAwaiter().GetResult();
        LeaveChoice(graph, "Discard").Click();

        graph.WaitForAssertion(() => Assert.EndsWith("/graph/arrangements", Navigation(context).Uri));
        graph.WaitForAssertion(() => Assert.False(UnloadGuards(context).LastOrDefault(true)));
    }

    [Fact]
    public void SavingBeforeLeavingTheExplorerSavesThenLeaves()                                    // B15, R60
    {
        var api = P1AndS1();
        using var context = GraphTestContext.Create(api);
        var graph = MovedOnP1(context, api);

        graph.InvokeAsync(() => Navigation(context).NavigateTo("./")).GetAwaiter().GetResult();
        LeaveChoice(graph, "Save").Click();

        graph.WaitForAssertion(() => Assert.Equal(Navigation(context).BaseUri, Navigation(context).Uri));
        Assert.Single(api.Saves);
    }

    [Fact]
    public void WithoutUnsavedChangesTheExplorerIsLeftWithoutAsking()                              // B15
    {
        var api = P1AndS1();
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), SavedPositions);
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);

        graph.InvokeAsync(() => Navigation(context).NavigateTo("graph/arrangements")).GetAwaiter().GetResult();

        graph.WaitForAssertion(() => Assert.EndsWith("/graph/arrangements", Navigation(context).Uri));
        Assert.Empty(LeaveChoices(graph));
    }

    [Fact]
    public void SaveAsFromAnEntityNamesTheArrangementInTheAddressWithoutAsking()                   // B15, R60
    {
        var api = new ArrangementHandler(_ => Json(PageOne()), _ => Json(PageTwo()), TraverseHub);
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), (Hub, 0, 0), (A, 10, 0), (B, 20, 0));
        var graph = RenderEntity(context);
        graph.WaitForAssertion(() => Assert.NotEmpty(graph.FindAll("[data-graph-diagram]")));
        Move(graph, A, 50, 50).GetAwaiter().GetResult();
        graph.WaitForAssertion(() => Assert.Equal("Unsaved changes", UnsavedMarker(graph)));

        SaveAs(graph, "Mine");

        graph.WaitForAssertion(() => Assert.EndsWith($"graph/arrangement/{SavedId:D}", Navigation(context).Uri));
        Assert.Empty(LeaveChoices(graph));
        graph.WaitForAssertion(() => Assert.Equal("", UnsavedMarker(graph)));
        graph.WaitForAssertion(() => Assert.Equal([true, false], UnloadGuards(context)));
    }

    [Fact]
    public async Task FollowingAndChangingDirectionMarkTheArrangementUnsavedWithoutAsking()        // B15
    {
        var api = P1AndS1();
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), SavedPositions);
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);

        await Follow(graph, A);

        graph.WaitForAssertion(() => Assert.Equal("Unsaved changes", UnsavedMarker(graph)));
        Assert.Empty(LeaveChoices(graph));
        Button(graph, "Back").Click();
        graph.WaitForAssertion(() => Assert.Equal("", UnsavedMarker(graph)));

        graph.Find("select[aria-label=Direction]").Change("both");

        graph.WaitForAssertion(() => Assert.Equal("both", graph.FindComponent<GraphDiagram>().Instance.Exploration.Direction));
        graph.WaitForAssertion(() => Assert.Equal("Unsaved changes", UnsavedMarker(graph)));
        Assert.Empty(LeaveChoices(graph));
        Assert.Equal(ArrangementId, OpenRecord(graph)?.Id);
    }

    [Fact]
    public void AFailedPicksRetryAsksAgainWhenThereAreUnsavedChanges()                             // B15, R57
    {
        var opened = 0;
        var api = new ArrangementHandler(_ => Interlocked.Increment(ref opened) switch
            {
                1 => Json(PageOne()),
                2 => Problem(HttpStatusCode.InternalServerError, "unavailable"),
                _ => Json(PageOne(null, S1))
            }, _ => Json(PageTwo()), Traverse) { List = ListOf(Summary(Record), Summary(S1)) };
        using var context = GraphTestContext.Create(api);
        var graph = MovedOnP1(context, api);
        PickS1(graph);
        LeaveChoice(graph, "Discard").Click();
        graph.WaitForAssertion(() => Assert.Equal("Try opening “S1” again", graph.Find("button[data-graph-retry]").TextContent.Trim()));
        var opens = api.OpenPaths.Count;

        graph.InvokeAsync(() => graph.Find("button[data-graph-retry]").Click()).GetAwaiter().GetResult();

        LeaveChoice(graph, "Cancel").Click();
        graph.WaitForAssertion(() => Assert.Empty(LeaveChoices(graph)));
        Assert.Equal(opens, api.OpenPaths.Count);
        graph.InvokeAsync(() => graph.Find("button[data-graph-retry]").Click()).GetAwaiter().GetResult();
        LeaveChoice(graph, "Discard").Click();
        graph.WaitForAssertion(() => Assert.Equal(S1.Id, OpenRecord(graph)?.Id));
    }

    // ---- Review fixes (R63, Q5) ----

    private static Microsoft.AspNetCore.Components.ElementReference PickerSummary(IRenderedComponent<GraphExplorer> graph) =>
        Field<ViewPicker>(graph.FindComponent<ViewPicker>().Instance, "summary");

    [Fact]
    public void SavingAnArrangementWithAGoneEntityLeavesNothingUnsaved()                          // B15, B30, R63
    {
        // The record still holds a position for an entity that is no longer available, so it is held but never drawn.
        var withGone = Record with { Positions = [.. Record.Positions, new HeldPosition(Late, 40, 0)] };
        var api = new ArrangementHandler(_ => Json(PageOne(record: withGone)), _ => Json(PageTwo()), Traverse);
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), SavedPositions);
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);
        Assert.Equal("", UnsavedMarker(graph));
        Move(graph, A, 15, 0).GetAwaiter().GetResult();
        graph.WaitForAssertion(() => Assert.Equal("Unsaved changes", UnsavedMarker(graph)));

        Button(graph, "Save").Click();

        graph.WaitForAssertion(() => Assert.Equal(2, OpenRecord(graph)?.Version));
        graph.WaitForAssertion(() => Assert.Equal("", UnsavedMarker(graph)));
        Assert.DoesNotContain(Late, graph.FindComponent<GraphDiagram>().Instance.Memory!.Held.Keys);
        graph.WaitForAssertion(() => Assert.False(UnloadGuards(context).LastOrDefault(true)));
    }

    [Fact]
    public void SavingAsAfterADirectionChangeHidesAMovedEntityLeavesNothingUnsaved()             // B15, R63
    {
        // Both directions draw A; incoming draws only the hub, so A stays held but is not drawn when the save is made.
        Task<HttpResponseMessage> ByDirection(TraversalRequest request, CancellationToken token) =>
            request.Start == Hub && request.Direction == "both" ? TraverseHub(request, token) : Traverse(request, token);
        var api = new ArrangementHandler(_ => Json(PageOne()), _ => Json(PageTwo()), ByDirection);
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), (Hub, 0, 0));
        var graph = RenderEntity(context);
        graph.WaitForAssertion(() => Assert.Contains(A, graph.FindComponent<GraphDiagram>().Instance.Exploration.Nodes.Keys));
        Move(graph, A, 50, 50).GetAwaiter().GetResult();
        graph.Find("select[aria-label=Direction]").Change("incoming");
        graph.WaitForAssertion(() => Assert.Equal("incoming", graph.FindComponent<GraphDiagram>().Instance.Exploration.Direction));
        Assert.Equal("Unsaved changes", UnsavedMarker(graph));

        SaveAs(graph, "Mine");

        graph.WaitForAssertion(() => Assert.Equal(SavedId, OpenRecord(graph)?.Id));
        graph.WaitForAssertion(() => Assert.Equal("", UnsavedMarker(graph)));
        Assert.Equal([Hub], graph.FindComponent<GraphDiagram>().Instance.Memory!.Held.Keys);
    }

    [Fact]
    public void DiscardingFromThePickerPutsFocusBackOnItsSummary()                                 // B15, Q5
    {
        var api = P1AndS1();
        using var context = GraphTestContext.Create(api);
        var graph = MovedOnP1(context, api);
        PickS1(graph);
        LeaveChoice(graph, "Discard");
        var focused = Focuses(context, PickerSummary(graph));

        LeaveChoice(graph, "Discard").Click();

        graph.WaitForAssertion(() => Assert.Equal(S1.Id, OpenRecord(graph)?.Id));
        graph.WaitForAssertion(() => Assert.True(Focuses(context, PickerSummary(graph)) > focused));
    }

    [Fact]
    public void DiscardingFromAutomaticPlacementPutsFocusBackOnThePickerSummary()                 // B15, Q5
    {
        var api = P1AndS1();
        using var context = GraphTestContext.Create(api);
        var graph = MovedOnP1(context, api);
        graph.Find("details[data-view-picker] > summary").Click();
        Button(graph, "Automatic placement").Click();
        LeaveChoice(graph, "Discard");
        var focused = Focuses(context, PickerSummary(graph));

        LeaveChoice(graph, "Discard").Click();

        graph.WaitForAssertion(() => Assert.Null(OpenRecord(graph)));
        graph.WaitForAssertion(() => Assert.True(Focuses(context, PickerSummary(graph)) > focused));
    }

    [Fact]
    public void AFailedSaveFromTheDialogPutsFocusBackOnThePickerSummary()                         // B15, Q5
    {
        var api = P1AndS1(_ => Problem(HttpStatusCode.InternalServerError, "unavailable"));
        using var context = GraphTestContext.Create(api);
        var graph = MovedOnP1(context, api);
        PickS1(graph);
        LeaveChoice(graph, "Save");
        var focused = Focuses(context, PickerSummary(graph));

        LeaveChoice(graph, "Save").Click();

        graph.WaitForAssertion(() => Assert.StartsWith("Could not save “Ordering view”.", ArrangementStatus(graph)));
        graph.WaitForAssertion(() => Assert.True(Focuses(context, PickerSummary(graph)) > focused));
        Assert.Equal(ArrangementId, OpenRecord(graph)?.Id);
    }

    [Fact]
    public void ANewArrangementEntryDoesNotSayUnsavedWhileItsHeldPositionsAreAboutToBeReplaced()  // B14, B15
    {
        using var firstPage = new ManualResetEventSlim();
        var api = new ArrangementHandler(_ =>
        {
            firstPage.Wait(TimeSpan.FromSeconds(10));
            return Json(PageOne());
        }, _ => Json(PageTwo()), TraverseHub);
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), SavedPositions);
        var graph = RenderEntity(context);
        graph.WaitForAssertion(() => Assert.NotEmpty(graph.FindAll("[data-graph-diagram]")));
        Move(graph, A, 50, 50).GetAwaiter().GetResult();
        graph.WaitForAssertion(() => Assert.Equal("Unsaved changes", UnsavedMarker(graph)));

        graph.Render(parameters => parameters.Add(component => component.Id, ArrangementId));

        Assert.True(SpinWait.SpinUntil(() => api.Opens.Count == 1, TimeSpan.FromSeconds(5)));
        graph.WaitForAssertion(() => Assert.Equal("", UnsavedMarker(graph)));
        firstPage.Set();
        WaitUntilOpened(graph);
        Assert.Equal("", UnsavedMarker(graph));
    }

    [Fact]
    public void WhenNothingCanBeSavedNowTheDialogSaysSoAndOffersOnlyDiscardAndCancel()             // B9, B15
    {
        using var lastPage = new ManualResetEventSlim();
        var api = new ArrangementHandler(_ => Json(PageOne()), _ =>
        {
            lastPage.Wait(TimeSpan.FromSeconds(10));
            return Json(PageTwo());
        }, Traverse);
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), SavedPositions);
        var graph = RenderArrangement(context);
        Assert.True(SpinWait.SpinUntil(() => api.Opens.Count == 2, TimeSpan.FromSeconds(5)));
        graph.WaitForAssertion(() => Assert.Contains(A, graph.FindComponent<GraphDiagram>().Instance.Exploration.Nodes.Keys));
        Move(graph, A, 15, 0).GetAwaiter().GetResult();

        Button(graph, "Reset layout").Click();

        graph.WaitForAssertion(() => Assert.Equal(["Discard", "Cancel"], LeaveChoices(graph)));
        Assert.Contains("can't be saved right now", graph.Find(UnsavedDialog).TextContent);
        Assert.DoesNotContain("Save them", graph.Find(UnsavedDialog).TextContent);
        LeaveChoice(graph, "Cancel").Click();
        lastPage.Set();
    }

    [Fact]
    public void AnUnavailableFocusWithAnUnknownSavedDirectionIsNotUnsaved()                       // B15, B24
    {
        var api = new ArrangementHandler(_ => Json(FocusUnavailablePage(Record with { Direction = "sideways" })),
            _ => throw new InvalidOperationException("No later page"));
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupDiagram(context);

        var graph = RenderArrangement(context);

        graph.WaitForAssertion(() => Assert.Equal(ArrangementId, OpenRecord(graph)?.Id));
        Assert.Equal("", UnsavedMarker(graph));
    }

    // ---- Final wave (R68, R69, B15 leaving to another explorer route, B29 re-listing) ----

    private static void SaveANoteOnTheFocus(IRenderedComponent<GraphExplorer> graph)
    {
        graph.WaitForElement("button[data-graph-inspect-focus]").Click();
        graph.WaitForElement("button[data-graph-editor='add-note']").Click();
        graph.WaitForElement("form textarea").Change("Check the hand-off.");
        graph.Find("form").Submit();
        graph.WaitForElement("button[data-graph-saved-record]");
    }

    // P1 opens at version 1; every later open finds `newer`, saved and renamed elsewhere. A save is refused unless it names
    // the version the server holds.
    private static ArrangementHandler ReopensNewer(ArrangementRecord newer)
    {
        var opened = 0;
        return new ArrangementHandler(_ => Json(Interlocked.Increment(ref opened) == 1 ? PageOne() : PageOne(null, newer)),
            _ => Json(PageTwo()), Traverse)
        {
            CanManage = true,
            List = ListOf(Summary(Record), Summary(S1)),
            Fetch = () => Task.FromResult(Json(newer)),
            Save = changes => changes.ExpectedVersion == newer.Version
                ? Json(new ArrangementSaved(ArrangementId, changes.ExpectedVersion + 1, 1))
                : Problem(HttpStatusCode.Conflict, "versionConflict")
        };
    }

    private static readonly ArrangementRecord RenamedNewer = Record with
        { Version = 2, Name = "Ordering view (team)", IsDefault = true, Positions = [new(Hub, 0, 0), new(A, 40, 40), new(B, 20, 0), new(C, 30, 0)] };

    private static void WaitUntilReopened(IRenderedComponent<GraphExplorer> graph, ArrangementHandler api)
    {
        graph.WaitForAssertion(() => Assert.Equal(2, api.Opens.Count(open => open.Cursor is null)));
        graph.WaitForAssertion(() => Assert.DoesNotContain("Loading the arrangement…", graph.Markup));
    }

    [Fact]
    public void AReloadThatFindsANewerVersionKeepsUnsavedPositionsAndTheOpenedVersionForSaving()  // B15, B20, R68
    {
        var api = ReopensNewer(RenamedNewer);
        using var context = GraphTestContext.Create(api);
        var graph = MovedOnP1(context, api);
        var memory = graph.FindComponent<GraphDiagram>().Instance.Memory!;

        // A contribution saved here reloads the open arrangement (B6), which someone else has saved and renamed since.
        SaveANoteOnTheFocus(graph);
        WaitUntilReopened(graph, api);

        Assert.Equal(new HeldPoint(15, 0), memory.Held[A]);
        Assert.Equal("Unsaved changes", UnsavedMarker(graph));
        Assert.Equal((1, "Ordering view (team)", true), (OpenRecord(graph)!.Version, OpenRecord(graph)!.Name, OpenRecord(graph)!.IsDefault));
        Assert.Empty(LeaveChoices(graph));

        Button(graph, "Save").Click();

        graph.WaitForAssertion(() => Assert.Equal(ChangedSinceOpened, ConflictHeading(graph)));
        Assert.Equal(1, Assert.Single(api.Saves).Changes.ExpectedVersion);
        Assert.Equal(new HeldPoint(15, 0), memory.Held[A]);
    }

    [Fact]
    public void AReloadThatFindsANewerVersionWithNothingUnsavedOpensTheNewerVersion()              // B14, R68
    {
        var api = ReopensNewer(RenamedNewer);
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), SavedPositions);
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);
        var memory = graph.FindComponent<GraphDiagram>().Instance.Memory!;

        SaveANoteOnTheFocus(graph);
        WaitUntilReopened(graph, api);

        graph.WaitForAssertion(() => Assert.Equal(2, OpenRecord(graph)?.Version));
        Assert.Equal(new HeldPoint(40, 40), memory.Held[A]);
        Assert.Equal("", UnsavedMarker(graph));
    }

    [Fact]
    public void AMoveMadeWhileASaveIsInFlightSurvivesTheSaveAndStaysUnsaved()                    // B15, R63, R69
    {
        using var gate = new ManualResetEventSlim();
        var api = new ArrangementHandler(_ => Json(PageOne()), _ => Json(PageTwo()), Traverse)
        {
            Save = changes =>
            {
                gate.Wait(TimeSpan.FromSeconds(10));
                return Json(new ArrangementSaved(ArrangementId, changes.ExpectedVersion + 1, 1));
            }
        };
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), SavedPositions);
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);
        var memory = graph.FindComponent<GraphDiagram>().Instance.Memory!;

        Button(graph, "Save").Click();
        graph.WaitForAssertion(() => Assert.Single(api.Saves));
        Move(graph, A, 15, 0).GetAwaiter().GetResult();
        gate.Set();

        graph.WaitForAssertion(() => Assert.Equal(2, OpenRecord(graph)?.Version));
        Assert.Equal(new HeldPoint(15, 0), memory.Held[A]);
        graph.WaitForAssertion(() => Assert.Equal("Unsaved changes", UnsavedMarker(graph)));
    }

    [Fact]
    public void DiscardingToAnotherEntitysGraphLeavesNoHeldPositionsBehind()                      // B6, B15, R60
    {
        var api = P1AndS1();
        using var context = GraphTestContext.Create(api);
        var graph = MovedOnP1(context, api);
        var memory = graph.FindComponent<GraphDiagram>().Instance.Memory!;

        graph.InvokeAsync(() => Navigation(context).NavigateTo(WorkspaceLinks.Graph(C))).GetAwaiter().GetResult();
        LeaveChoice(graph, "Discard").Click();
        graph.WaitForAssertion(() => Assert.EndsWith(WorkspaceLinks.Graph(C), Navigation(context).Uri));
        // The router gives the same explorer the new route's values.
        graph.Render(args => args.Add(component => component.Key, WorkspaceLinks.Encode(C)));

        graph.WaitForAssertion(() => Assert.StartsWith("C ·", graph.Find("h1").TextContent));
        Assert.Empty(memory.Held);
        Assert.Null(OpenRecord(graph));
        graph.WaitForAssertion(() => Assert.Equal("", UnsavedMarker(graph)));
    }

    [Fact]
    public void ReopeningTheOpenSharedViewListsItsViewsAgainSoItsNewMarkGoes()                     // B29
    {
        var opened = 0;
        var api = new ArrangementHandler(_ =>
            {
                Interlocked.Increment(ref opened);
                return Json(PageOne(record: SharedRecord));
            }, _ => Json(PageTwo()), Traverse)
        {
            CanManage = true,
            // The server marks the view seen when it is opened again.
            List = (_, _) => Task.FromResult(Json(new ArrangementPage(
                [Summary(SharedRecord) with { NewOrChanged = Volatile.Read(ref opened) < 2 }], null)))
        };
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), SavedPositions);
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);
        graph.WaitForAssertion(() => Assert.True(Assert.Single(Session(graph).Views).NewOrChanged));

        SaveANoteOnTheFocus(graph);
        WaitUntilReopened(graph, api);

        graph.WaitForAssertion(() => Assert.False(Assert.Single(Session(graph).Views).NewOrChanged));
    }
}
