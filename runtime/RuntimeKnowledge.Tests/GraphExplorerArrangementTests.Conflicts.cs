using System.Net;
using Bunit;
using RuntimeKnowledge.Contracts;
using RuntimeKnowledge.Web.Components;
using RuntimeKnowledge.Web.Pages;
using RuntimeKnowledge.Web.Services;
using Xunit;
using static RuntimeKnowledge.Tests.GraphExplorerNavigationTests;

namespace RuntimeKnowledge.Tests;

// Task 26 (B20, Q5): a save refused because the arrangement was saved again since it was opened says so, and offers Save
// as, Open newer and Replace after a confirmation.
public sealed partial class GraphExplorerArrangementTests
{
    private const string ConflictDialog = "dialog[data-arrangement-conflict-dialog]";
    private const string ChangedSinceOpened = "This arrangement has changed since you opened it.";

    // What the server holds after someone else saved P1 again: version 3, with A moved to (40, 40). A property, since the
    // static fields of the other parts of this class may not be initialised before this part's.
    private static ArrangementRecord Newer => Record with
        { Version = 3, Positions = [new(Hub, 0, 0), new(A, 40, 40), new(B, 20, 0), new(C, 30, 0)] };

    // P1 (version 1) opens first and Newer on any later open; the first `conflicts` saves are refused as stale.
    private static ArrangementHandler Conflicting(int conflicts = 1, Func<Task<HttpResponseMessage>>? fetch = null)
    {
        var opened = 0;
        var saved = 0;
        return new ArrangementHandler(_ => Json(Interlocked.Increment(ref opened) == 1 ? PageOne() : PageOne(null, Newer)),
            _ => Json(PageTwo()), Traverse)
        {
            List = ListOf(Summary(Record), Summary(S1)),
            Fetch = fetch ?? (() => Task.FromResult(Json(Newer))),
            Save = changes => Interlocked.Increment(ref saved) <= conflicts
                ? Problem(HttpStatusCode.Conflict, "versionConflict")
                : Json(new ArrangementSaved(ArrangementId, changes.ExpectedVersion + 1, 1))
        };
    }

    private static string[] ConflictChoices(IRenderedComponent<GraphExplorer> graph) =>
        graph.FindAll($"{ConflictDialog} button").Select(button => button.TextContent.Trim()).ToArray();

    private static string ConflictHeading(IRenderedComponent<GraphExplorer> graph) =>
        graph.FindAll($"{ConflictDialog} h2").SingleOrDefault()?.TextContent.Trim() ?? "";

    private static Microsoft.AspNetCore.Components.ElementReference ConflictCancel(IRenderedComponent<GraphExplorer> graph) =>
        Field<SaveConflict>(graph.FindComponent<SaveConflict>().Instance, "cancel");

    private IRenderedComponent<GraphExplorer> SavedIntoAConflict(BunitContext context, ArrangementHandler api)
    {
        var graph = MovedOnP1(context, api);
        Button(graph, "Save").Click();
        graph.WaitForAssertion(() => Assert.Equal(ChangedSinceOpened, ConflictHeading(graph)));
        return graph;
    }

    [Fact]
    public void ASaveRefusedForANewerVersionSaysSoAndOffersSaveAsOpenNewerAndReplace()           // B20, Q5
    {
        var api = Conflicting();
        using var context = GraphTestContext.Create(api);

        var graph = SavedIntoAConflict(context, api);

        Assert.Equal(["Save as", "Open newer", "Replace", "Cancel"], ConflictChoices(graph));
        var dialog = graph.Find(ConflictDialog);
        Assert.Equal("arrangement-conflict-title", dialog.GetAttribute("aria-labelledby"));
        Assert.Contains("Ordering view", graph.Find($"#{dialog.GetAttribute("aria-describedby")}").TextContent);
        // A native modal dialog, shown by the page script, whose Cancel takes focus first so Enter loses nothing (Q5).
        var element = Field<SaveConflict>(graph.FindComponent<SaveConflict>().Instance, "dialog");
        graph.WaitForAssertion(() => Assert.Contains(context.JSInterop.Invocations.ToArray(), call =>
            call.Identifier == "graphExplorer.showDialog" && call.Arguments[0] is Microsoft.AspNetCore.Components.ElementReference shown &&
            shown.Id == element.Id));
        Assert.True(graph.Find($"{ConflictDialog} button[data-arrangement-cancel]").HasAttribute("autofocus"));
        // Nothing was saved, so the reader's layout stays theirs and unsaved, on the version they opened.
        Assert.Equal(new HeldPoint(15, 0), graph.FindComponent<GraphDiagram>().Instance.Memory!.Held[A]);
        Assert.Equal(1, OpenRecord(graph)?.Version);
        Assert.Equal("Unsaved changes", UnsavedMarker(graph));
        Assert.Empty(api.Fetches);

        graph.Find($"{ConflictDialog} button[data-arrangement-cancel]").Click();

        graph.WaitForAssertion(() => Assert.Empty(ConflictChoices(graph)));
        AssertFocusedLast(context, graph, "button[data-arrangement-save]");
        Assert.Single(api.Saves);
        Assert.Equal(1, OpenRecord(graph)?.Version);
        Assert.Equal("Unsaved changes", UnsavedMarker(graph));
    }

    [Fact]
    public void EscapeOnTheConflictDialogKeepsTheLayoutAsCancelDoes()                              // B20, Q5
    {
        var api = Conflicting();
        using var context = GraphTestContext.Create(api);
        var graph = SavedIntoAConflict(context, api);

        graph.Find(ConflictDialog).TriggerEvent("onclose", EventArgs.Empty);

        graph.WaitForAssertion(() => Assert.Empty(ConflictChoices(graph)));
        AssertFocusedLast(context, graph, "button[data-arrangement-save]");
        Assert.Equal(new HeldPoint(15, 0), graph.FindComponent<GraphDiagram>().Instance.Memory!.Held[A]);
    }

    [Fact]
    public void OpenNewerOpensTheArrangementAgainByIdWithoutAskingAboutTheUnsavedLayout()         // B20, B15, Q5
    {
        var api = Conflicting();
        using var context = GraphTestContext.Create(api);
        var graph = SavedIntoAConflict(context, api);
        var opens = api.OpenPaths.Count;

        graph.Find($"{ConflictDialog} button[data-arrangement-conflict-open-newer]").Click();

        graph.WaitForAssertion(() => Assert.Equal(3, OpenRecord(graph)?.Version));
        Assert.Equal($"/api/arrangements/{ArrangementId:D}/open", api.OpenPaths.Skip(opens).First());
        // The newer version's positions replace the reader's, which is what they chose, so nothing asks first.
        graph.WaitForAssertion(() => Assert.Equal(new HeldPoint(40, 40), graph.FindComponent<GraphDiagram>().Instance.Memory!.Held[A]));
        Assert.Empty(LeaveChoices(graph));
        Assert.Empty(ConflictChoices(graph));
        graph.WaitForAssertion(() => Assert.Equal("", UnsavedMarker(graph)));
        Assert.EndsWith($"graph/arrangement/{ArrangementId:D}", Navigation(context).Uri);
        AssertFocusedLast(context, graph, "button[data-arrangement-save]");

        // The next save is of the newer version.
        Move(graph, A, 50, 50).GetAwaiter().GetResult();
        Button(graph, "Save").Click();
        graph.WaitForAssertion(() => Assert.Equal(2, api.Saves.Count));
        Assert.Equal(3, api.Saves.Last().Changes.ExpectedVersion);
    }

    [Fact]
    public void SaveAsFromTheConflictAsksForANameAndSavesTheLayoutAsANewArrangement()             // B20, B8, Q5
    {
        var api = Conflicting();
        using var context = GraphTestContext.Create(api);
        var graph = SavedIntoAConflict(context, api);

        graph.Find($"{ConflictDialog} button[data-arrangement-conflict-save-as]").Click();

        graph.WaitForElement("dialog[data-arrangement-name-dialog] input");
        Assert.Empty(ConflictChoices(graph));
        // The browser reports the conflict dialog's close after the name dialog has opened, which leaves the name dialog.
        graph.Find(ConflictDialog).TriggerEvent("onclose", EventArgs.Empty);
        graph.WaitForElement("dialog[data-arrangement-name-dialog] input").Change("My copy");
        Assert.Equal("Save as a new arrangement", graph.Find("dialog[data-arrangement-name-dialog] h2").TextContent.Trim());
        graph.Find("dialog[data-arrangement-name-dialog] form").Submit();

        graph.WaitForAssertion(() => Assert.Equal(SavedId, OpenRecord(graph)?.Id));
        var draft = Assert.Single(api.Drafts);
        Assert.Equal(("My copy", "personal"), (draft.Name, draft.Scope));
        Assert.Contains(new HeldPosition(A, 15, 0), draft.Positions);
        Assert.Single(api.Saves);
        AssertFocusedLast(context, graph, "button[data-arrangement-save-as]");
    }

    [Fact]
    public void ReplaceAsksForConfirmationThenSavesTheLayoutOverTheNewerVersion()                 // B20, Q5
    {
        var api = Conflicting();
        using var context = GraphTestContext.Create(api);
        var graph = SavedIntoAConflict(context, api);
        var cancelFocused = Focuses(context, ConflictCancel(graph));

        graph.Find($"{ConflictDialog} button[data-arrangement-conflict-replace]").Click();

        graph.WaitForAssertion(() => Assert.Equal("Replace the newer version with your layout?", ConflictHeading(graph)));
        Assert.Equal(["Replace", "Cancel"], ConflictChoices(graph));
        Assert.Empty(api.Fetches);
        Assert.Single(api.Saves);
        // The Replace button that had focus has gone, so the confirmation's Cancel takes it (Q5).
        graph.WaitForAssertion(() => Assert.True(Focuses(context, ConflictCancel(graph)) > cancelFocused));

        graph.Find($"{ConflictDialog} button[data-arrangement-confirm-replace]").Click();

        graph.WaitForAssertion(() => Assert.Equal("Saved “Ordering view”.", ArrangementStatus(graph)));
        Assert.Equal([$"/api/arrangements/{ArrangementId:D}"], api.Fetches);
        Assert.Equal(2, api.Saves.Count);
        var (path, changes) = api.Saves.Last();
        Assert.Equal($"/api/arrangements/{ArrangementId:D}", path);
        Assert.Equal(3, changes.ExpectedVersion);
        Assert.Contains(new HeldPosition(A, 15, 0), changes.Positions);
        Assert.Empty(ConflictChoices(graph));
        graph.WaitForAssertion(() => Assert.Equal(4, OpenRecord(graph)?.Version));
        Assert.Equal(new HeldPoint(15, 0), graph.FindComponent<GraphDiagram>().Instance.Memory!.Held[A]);
        graph.WaitForAssertion(() => Assert.Equal("", UnsavedMarker(graph)));
        AssertFocusedLast(context, graph, "button[data-arrangement-save]");
    }

    [Fact]
    public void CancellingTheReplaceConfirmationReplacesNothing()                                  // B20, Q5
    {
        var api = Conflicting();
        using var context = GraphTestContext.Create(api);
        var graph = SavedIntoAConflict(context, api);
        graph.Find($"{ConflictDialog} button[data-arrangement-conflict-replace]").Click();
        graph.WaitForAssertion(() => Assert.Equal(["Replace", "Cancel"], ConflictChoices(graph)));

        graph.Find($"{ConflictDialog} button[data-arrangement-cancel]").Click();

        graph.WaitForAssertion(() => Assert.Empty(ConflictChoices(graph)));
        AssertFocusedLast(context, graph, "button[data-arrangement-save]");
        Assert.Empty(api.Fetches);
        Assert.Single(api.Saves);
        Assert.Equal(1, OpenRecord(graph)?.Version);
        Assert.Equal("Unsaved changes", UnsavedMarker(graph));
    }

    [Fact]
    public void ASecondConflictWhileReplacingShowsTheConflictAgain()                              // B20, Q5
    {
        var api = Conflicting(conflicts: 2);
        using var context = GraphTestContext.Create(api);
        var graph = SavedIntoAConflict(context, api);
        graph.Find($"{ConflictDialog} button[data-arrangement-conflict-replace]").Click();
        graph.WaitForAssertion(() => Assert.Equal(["Replace", "Cancel"], ConflictChoices(graph)));
        var confirmationCancel = ConflictCancel(graph);

        graph.Find($"{ConflictDialog} button[data-arrangement-confirm-replace]").Click();

        graph.WaitForAssertion(() => Assert.Equal(ChangedSinceOpened, ConflictHeading(graph)));
        Assert.Equal(["Save as", "Open newer", "Replace", "Cancel"], ConflictChoices(graph));
        Assert.Contains("saved again while you were replacing it", graph.Find($"{ConflictDialog} [data-arrangement-dialog-status]").TextContent);
        // The confirmation's buttons have gone, so the choices' Cancel takes focus.
        Assert.NotEqual(confirmationCancel.Id, ConflictCancel(graph).Id);
        graph.WaitForAssertion(() => Assert.Equal(1, Focuses(context, ConflictCancel(graph))));
        Assert.Equal(2, api.Saves.Count);
        Assert.Equal(1, OpenRecord(graph)?.Version);

        graph.Find($"{ConflictDialog} button[data-arrangement-conflict-replace]").Click();
        graph.WaitForAssertion(() => Assert.Equal(["Replace", "Cancel"], ConflictChoices(graph)));
        graph.Find($"{ConflictDialog} button[data-arrangement-confirm-replace]").Click();

        graph.WaitForAssertion(() => Assert.Equal(4, OpenRecord(graph)?.Version));
        Assert.Equal(3, api.Saves.Count);
        Assert.Empty(ConflictChoices(graph));
    }

    [Fact]
    public void ReplacingANewerDefaultWithAnotherFocusWarnsBeforeSendingAnything()                // B20, B18
    {
        // Since the reader opened it, it was saved with A as its focus and marked as A's default; the reader's focus is Hub.
        var api = Conflicting(conflicts: 2,
            fetch: () => Task.FromResult(Json(Newer with { Scope = "shared", IsDefault = true, Focus = A })));
        using var context = GraphTestContext.Create(api);
        var graph = SavedIntoAConflict(context, api);
        graph.Find($"{ConflictDialog} button[data-arrangement-conflict-replace]").Click();
        graph.WaitForAssertion(() => Assert.Equal(["Replace", "Cancel"], ConflictChoices(graph)));

        graph.Find($"{ConflictDialog} button[data-arrangement-confirm-replace]").Click();

        graph.WaitForAssertion(() => Assert.StartsWith("This will stop being the default for A",
            graph.Find("[data-arrangement-refocus-warning]").TextContent.Trim()));
        Assert.Single(api.Saves);
        Assert.Empty(ConflictChoices(graph));

        graph.Find("button[data-arrangement-confirm-save]").Click();

        // Saved again after Replace read it: the conflict is shown again and says so.
        graph.WaitForAssertion(() => Assert.Equal(ChangedSinceOpened, ConflictHeading(graph)));
        Assert.Contains("saved again while you were replacing it", graph.Find($"{ConflictDialog} [data-arrangement-dialog-status]").TextContent);
        Assert.Equal(2, api.Saves.Count);
        Assert.Equal(3, api.Saves.Last().Changes.ExpectedVersion);
    }

    [Fact]
    public void AReplaceWhoseDialogClosesWhileItReadsSendsNothing()                                // B20, B18
    {
        using var read = new ManualResetEventSlim();
        var api = Conflicting(fetch: () => Task.Run(() =>
        {
            read.Wait(TimeSpan.FromSeconds(10));
            return Json(Newer);
        }));
        using var context = GraphTestContext.Create(api);
        var graph = SavedIntoAConflict(context, api);
        graph.Find($"{ConflictDialog} button[data-arrangement-conflict-replace]").Click();
        graph.WaitForAssertion(() => Assert.Equal(["Replace", "Cancel"], ConflictChoices(graph)));
        graph.Find($"{ConflictDialog} button[data-arrangement-confirm-replace]").Click();
        Assert.True(SpinWait.SpinUntil(() => api.Fetches.Count == 1, TimeSpan.FromSeconds(5)));

        graph.Find($"{ConflictDialog} button[data-arrangement-cancel]").Click();
        read.Set();

        graph.WaitForAssertion(() => Assert.Equal("“Ordering view” was not replaced.", ArrangementStatus(graph)));
        Assert.Single(api.Saves);
        Assert.Equal(1, OpenRecord(graph)?.Version);
        Assert.Equal("Unsaved changes", UnsavedMarker(graph));
    }

    [Fact]
    public void ReplacingAnArrangementDeletedSinceSaysSoAndOffersSaveAs()                         // B20
    {
        var api = Conflicting(fetch: () => Task.FromResult(Problem(HttpStatusCode.NotFound, "arrangementNotFound")));
        using var context = GraphTestContext.Create(api);
        var graph = SavedIntoAConflict(context, api);
        graph.Find($"{ConflictDialog} button[data-arrangement-conflict-replace]").Click();
        graph.WaitForAssertion(() => Assert.Equal(["Replace", "Cancel"], ConflictChoices(graph)));

        graph.Find($"{ConflictDialog} button[data-arrangement-confirm-replace]").Click();

        graph.WaitForAssertion(() => Assert.Contains("no longer exists", graph.Find($"{ConflictDialog} [data-arrangement-dialog-status]").TextContent));
        Assert.Single(api.Saves);
        Assert.Equal(1, OpenRecord(graph)?.Version);
    }

    [Fact]
    public void AConflictOnASaveFromTheUnsavedDialogAbandonsThePickAndShowsTheConflict()          // B20, B15, Q5
    {
        var api = Conflicting();
        using var context = GraphTestContext.Create(api);
        var graph = MovedOnP1(context, api);
        var opens = api.OpenPaths.Count;
        PickS1(graph);
        LeaveChoice(graph, "Save");
        var pickerFocused = Focuses(context, PickerSummary(graph));

        LeaveChoice(graph, "Save").Click();

        graph.WaitForAssertion(() => Assert.Equal(ChangedSinceOpened, ConflictHeading(graph)));
        Assert.Empty(LeaveChoices(graph));
        Assert.Equal(opens, api.OpenPaths.Count);
        Assert.Equal(ArrangementId, OpenRecord(graph)?.Id);
        Assert.Equal("Unsaved changes", UnsavedMarker(graph));

        graph.Find($"{ConflictDialog} button[data-arrangement-cancel]").Click();

        graph.WaitForAssertion(() => Assert.Empty(ConflictChoices(graph)));
        // The conflict dialog had focus, not the picker behind it; once it closes, focus goes to Save.
        AssertFocusedLast(context, graph, "button[data-arrangement-save]");
        Assert.Equal(pickerFocused, Focuses(context, PickerSummary(graph)));
        Assert.Equal(opens, api.OpenPaths.Count);
        Assert.Equal(ArrangementId, OpenRecord(graph)?.Id);
    }

    [Fact]
    public void ARenameRefusedForANewerVersionSaysSoAndKeepsTheOpenedVersion()                    // B20, B10, Q5
    {
        var revised = Newer with { Name = "Ordering, revised" };
        var api = new ArrangementHandler(ThenNewer(Record, revised), _ => Json(PageTwo()), Traverse)
        {
            Rename = _ => Problem(HttpStatusCode.Conflict, "versionConflict"),
            Fetch = () => Task.FromResult(Json(revised))
        };
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), SavedPositions);
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);

        Button(graph, "Rename").Click();
        graph.WaitForElement("dialog[data-arrangement-name-dialog] input").Change("Hand-offs");
        graph.Find("dialog[data-arrangement-name-dialog] form").Submit();

        graph.WaitForAssertion(() => Assert.Equal(
            "“Ordering, revised” has changed since you opened it, so it was not renamed. Open the newer version, then try again.",
            ArrangementStatus(graph)));
        Assert.Empty(graph.FindAll("dialog[data-arrangement-name-dialog] input"));
        Assert.Equal([$"/api/arrangements/{ArrangementId:D}"], api.Fetches);
        // The read names it as it is now, but the version stays the one opened, so a save over the newer one is refused.
        Assert.Equal(("Ordering, revised", 1), OpenRecord(graph) is { } open ? (open.Name, open.Version) : default);
        AssertFocusedLast(context, graph, "button[data-arrangement-rename]");
        var opens = api.OpenPaths.Count;

        // R64: the message offers Open newer, which with nothing unsaved opens the newer version by id straight away.
        graph.Find("button[data-arrangement-open-newer]").Click();

        graph.WaitForAssertion(() => Assert.Equal(3, OpenRecord(graph)?.Version));
        Assert.Equal($"/api/arrangements/{ArrangementId:D}/open", api.OpenPaths.Skip(opens).First());
        Assert.Empty(LeaveChoices(graph));
        graph.WaitForAssertion(() => Assert.Empty(graph.FindAll("button[data-arrangement-open-newer]")));
        // Focus goes back to the button the reader was using, so they can try again.
        AssertFocusedLast(context, graph, "button[data-arrangement-rename]");
    }

    [Fact]
    public void OpenNewerAfterARefusedRenameAsksAboutUnsavedChangesFirst()                       // B20, B15, R64, Q5
    {
        var api = new ArrangementHandler(ThenNewer(Record, Newer), _ => Json(PageTwo()), Traverse)
        {
            List = ListOf(Summary(Record), Summary(S1)),
            Rename = _ => Problem(HttpStatusCode.Conflict, "versionConflict"),
            Fetch = () => Task.FromResult(Json(Newer))
        };
        using var context = GraphTestContext.Create(api);
        var graph = MovedOnP1(context, api);
        Button(graph, "Rename").Click();
        graph.WaitForElement("dialog[data-arrangement-name-dialog] input").Change("Hand-offs");
        graph.Find("dialog[data-arrangement-name-dialog] form").Submit();
        graph.WaitForAssertion(() => Assert.EndsWith("Open the newer version, then try again.", ArrangementStatus(graph)));
        var opens = api.OpenPaths.Count;
        var openNewer = Field<ArrangementControls>(graph.FindComponent<ArrangementControls>().Instance, "openNewerButton");
        var focused = Focuses(context, openNewer);

        graph.Find("button[data-arrangement-open-newer]").Click();

        // Here the reader has not chosen to drop their layout, so the unsaved dialog asks first, and Cancel keeps it all.
        graph.WaitForAssertion(() => Assert.Equal(["Save", "Save as", "Discard", "Cancel"], LeaveChoices(graph)));
        LeaveChoice(graph, "Cancel").Click();
        graph.WaitForAssertion(() => Assert.Empty(LeaveChoices(graph)));
        graph.WaitForAssertion(() => Assert.Equal(focused + 1, Focuses(context, openNewer)));
        Assert.Equal(opens, api.OpenPaths.Count);
        Assert.Equal(1, OpenRecord(graph)?.Version);
        Assert.Equal(new HeldPoint(15, 0), graph.FindComponent<GraphDiagram>().Instance.Memory!.Held[A]);
        Assert.Equal("Unsaved changes", UnsavedMarker(graph));
        Assert.NotEmpty(graph.FindAll("button[data-arrangement-open-newer]"));

        graph.Find("button[data-arrangement-open-newer]").Click();
        LeaveChoice(graph, "Discard").Click();

        graph.WaitForAssertion(() => Assert.Equal(3, OpenRecord(graph)?.Version));
        Assert.Equal(new HeldPoint(40, 40), graph.FindComponent<GraphDiagram>().Instance.Memory!.Held[A]);
        Assert.Equal($"/api/arrangements/{ArrangementId:D}/open", api.OpenPaths.Skip(opens).First());
    }

    [Fact]
    public void ADeleteRefusedForANewerVersionSaysSoAndDeletesNothing()                           // B20, B10, Q5
    {
        var api = new ArrangementHandler(_ => Json(PageOne()), _ => Json(PageTwo()), Traverse)
        {
            Delete = _ => Problem(HttpStatusCode.Conflict, "versionConflict"),
            Fetch = () => Task.FromResult(Json(Newer))
        };
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), SavedPositions);
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);

        Button(graph, "Delete").Click();
        graph.WaitForElement("button[data-arrangement-confirm-delete]").Click();

        graph.WaitForAssertion(() => Assert.Equal("“Ordering view” has changed since you opened it, so it was not deleted. Open the newer version, then try again.",
            ArrangementStatus(graph)));
        Assert.NotNull(Button(graph, "Open newer"));
        Assert.Empty(graph.FindAll("button[data-arrangement-confirm-delete]"));
        Assert.Equal((ArrangementId, 1), OpenRecord(graph) is { } open ? (open.Id, open.Version) : default);
        AssertFocusedLast(context, graph, "button[data-arrangement-delete]");
    }

    [Fact]
    public void ADefaultMarkingRefusedForANewerVersionSaysSo()                                     // B20, B18
    {
        var api = new ArrangementHandler(_ => Json(PageOne(record: SharedRecord)), _ => Json(PageTwo()), Traverse)
        {
            CanManage = true,
            Mark = _ => Problem(HttpStatusCode.Conflict, "versionConflict"),
            Fetch = () => Task.FromResult(Json(Newer with { Scope = "shared" }))
        };
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), SavedPositions);
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);

        Button(graph, "Mark as default").Click();

        graph.WaitForAssertion(() => Assert.Equal("“Ordering view” has changed since you opened it, so it was not marked as the default. Open the newer version, then try again.",
            ArrangementStatus(graph)));
        Assert.Equal((1, false), OpenRecord(graph) is { } open ? (open.Version, open.IsDefault) : default);
        Assert.NotNull(Button(graph, "Mark as default"));
        Assert.NotNull(Button(graph, "Open newer"));
    }

    // Opens `first` (with a later page) on the first open, and `newer` on every open after it.
    private static Func<OpenArrangementRequest, HttpResponseMessage> ThenNewer(ArrangementRecord first, ArrangementRecord newer)
    {
        var opened = 0;
        return _ => Json(Interlocked.Increment(ref opened) == 1 ? PageOne(record: first) : PageOne(null, newer));
    }
}
