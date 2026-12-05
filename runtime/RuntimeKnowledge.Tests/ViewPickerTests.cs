using System.Collections.Concurrent;
using System.Net;
using Bunit;
using Bunit.TestDoubles;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using RuntimeKnowledge.Contracts;
using RuntimeKnowledge.Web.Components;
using RuntimeKnowledge.Web.Pages;
using RuntimeKnowledge.Web.Services;
using Xunit;
using static RuntimeKnowledge.Tests.GraphExplorerNavigationTests;

namespace RuntimeKnowledge.Tests;

// Task 20 (B11, B28, Q5): the view picker for the current focus, and the arrangements list across every focus.
public sealed class ViewPickerTests
{
    private static readonly PublishedKey Hub = new("fixture/ecommerce", "concept", "https://example.test/ecommerce#Hub");
    private static readonly PublishedKey Elsewhere = new("fixture/warehouse", "node", "https://example.test/warehouse#Elsewhere");
    private static readonly Actor Manager = new("https://issuer.test", "manager");
    private static readonly Actor Reader = new("https://issuer.test", "reader");
    private static readonly DateTimeOffset Earlier = DateTimeOffset.Parse("2026-11-30T09:15:00Z");
    private static readonly DateTimeOffset Later = DateTimeOffset.Parse("2026-12-01T10:00:00Z");

    private static readonly ArrangementSummary S1 = new(Guid.Parse("11111111-1111-4111-8111-111111111111"), "S1", "shared", Hub,
        "Hub", Manager, Earlier, IsDefault: true, FocusAvailable: true, Mine: false, NewOrChanged: false,
        LastSavedByName: "Mo Manager");
    private static readonly ArrangementSummary P1 = new(Guid.Parse("22222222-2222-4222-8222-222222222222"), "P1", "personal", Hub,
        "Hub", Reader, Later, IsDefault: false, FocusAvailable: true, Mine: true, NewOrChanged: false);
    private static readonly ArrangementSummary S2 = new(Guid.Parse("33333333-3333-4333-8333-333333333333"), "S2", "shared", Elsewhere,
        "Elsewhere", Manager, Earlier, IsDefault: false, FocusAvailable: true, Mine: false, NewOrChanged: false);
    // Someone else's personal arrangement: unlisted, so it is never offered, even if a list ever carried it (B11, U5).
    private static readonly ArrangementSummary TheirsPersonal = new(Guid.Parse("44444444-4444-4444-8444-444444444444"), "Theirs",
        "personal", Hub, "Hub", Manager, Later, IsDefault: false, FocusAvailable: true, Mine: false, NewOrChanged: false);

    // ---- The picker on its own (B28, R41, R44, R48) ----

    private sealed record Calls
    {
        public List<Guid> Chosen { get; } = [];
        public int Automatic { get; set; }
        public int Retries { get; set; }
    }

    private static IRenderedComponent<ViewPicker> Picker(BunitContext context, Calls calls, IReadOnlyList<ArrangementSummary> views,
        ArrangementSummary? open = null, bool more = false, bool unknown = false, bool loading = false) =>
        context.Render<ViewPicker>(args => args
            .Add(picker => picker.Views, views)
            .Add(picker => picker.Focus, Hub)
            .Add(picker => picker.More, more)
            .Add(picker => picker.Unknown, unknown)
            .Add(picker => picker.Loading, loading)
            .Add(picker => picker.OpenId, open?.Id)
            .Add(picker => picker.OpenName, open?.Name)
            .Add(picker => picker.OnChoose, (Guid id) => calls.Chosen.Add(id))
            .Add(picker => picker.OnAutomatic, () => calls.Automatic++)
            .Add(picker => picker.OnRetry, () => calls.Retries++));

    private static BunitContext PickerContext()
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        return context;
    }

    private static string Summary(IRenderedComponent<ViewPicker> picker) => picker.Find("details[data-view-picker] > summary").TextContent.Trim();

    private static void OpenPicker(IRenderedComponent<ViewPicker> picker)
    {
        picker.Find("details[data-view-picker] > summary").Click();
        Assert.True(picker.Find("details[data-view-picker]").HasAttribute("open"));
    }

    private static AngleSharp.Dom.IElement Entry(IRenderedComponent<ViewPicker> picker, string name) =>
        picker.FindAll("ul[role=list] > li > button").Single(button => button.QuerySelector("[data-view-name]")?.TextContent == name ||
            button.TextContent.Trim() == name);

    [Fact]
    public void WithoutAGraphThePickerOffersNoAutomaticPlacement()                               // B24
    {
        using var context = PickerContext();
        var calls = new Calls();
        var picker = context.Render<ViewPicker>(args => args
            .Add(p => p.Views, new[] { P1 })
            .Add(p => p.Focus, Hub)
            .Add(p => p.OpenId, P1.Id)
            .Add(p => p.OpenName, P1.Name)
            .Add(p => p.CanAutomatic, false)
            .Add(p => p.OnAutomatic, () => calls.Automatic++));

        OpenPicker(picker);

        Assert.Equal(new[] { "P1" }, picker.FindAll("ul[role=list] > li > button").Select(button =>
            button.QuerySelector("[data-view-name]")?.TextContent ?? button.TextContent.Trim()));
        Assert.Equal(0, calls.Automatic);
    }

    [Fact]
    public void WithNothingOpenAndNoAutomaticPlacementThePickerSaysNoViewIsOpen()               // B24
    {
        using var context = PickerContext();
        var picker = context.Render<ViewPicker>(args => args
            .Add(p => p.Views, new[] { P1 })
            .Add(p => p.Focus, Hub)
            .Add(p => p.CanAutomatic, false));

        Assert.Equal("No view open · 1 view", Summary(picker));
    }

    [Fact]
    public void ThePickerNamesTheOpenViewAndListsTheFocussViewsInOrderThenAutomaticPlacement()
    {
        using var context = PickerContext();
        var calls = new Calls();
        var picker = Picker(context, calls, [S1, P1, S2], open: P1);

        Assert.Equal("P1 · 2 views", Summary(picker));
        Assert.False(picker.Find("details[data-view-picker]").HasAttribute("open"));
        OpenPicker(picker);

        var entries = picker.FindAll("ul[role=list] > li > button");
        Assert.Equal(new[] { "S1", "P1", "Automatic placement" },
            entries.Select(button => button.QuerySelector("[data-view-name]")?.TextContent ?? button.TextContent.Trim()));
        Assert.All(entries, button => Assert.Equal("button", button.GetAttribute("type")));
        Assert.Equal("true", Entry(picker, "P1").GetAttribute("aria-current"));
        Assert.Null(Entry(picker, "S1").GetAttribute("aria-current"));
        Assert.Null(Entry(picker, "Automatic placement").GetAttribute("aria-current"));
        var shared = Entry(picker, "S1").TextContent;
        Assert.Contains("Default", shared);
        Assert.Contains("Shared", shared);
        Assert.Contains($"Saved by Mo Manager on {Earlier:u}", shared);
        Assert.Contains("Personal", Entry(picker, "P1").TextContent);
        // #358: a save recorded without a name still names its saver, by sign-in subject.
        Assert.Contains($"Saved by {P1.LastSavedBy.Subject} on {Later:u}", Entry(picker, "P1").TextContent);
        Assert.DoesNotContain("Default", Entry(picker, "P1").TextContent);
        Assert.Equal("graph/arrangements", picker.Find("a[data-view-picker-all]").GetAttribute("href"));
        Assert.Equal("All arrangements", picker.Find("a[data-view-picker-all]").TextContent.Trim());
    }

    [Fact]
    public void TheSummaryCountsOneViewAHundredOrMoreAndSaysWhenTheViewsAreUnknown()  // R41, R48
    {
        using var context = PickerContext();
        var calls = new Calls();

        Assert.Equal("Automatic placement · 1 view", Summary(Picker(context, calls, [S1])));
        Assert.Equal("Automatic placement · 0 views", Summary(Picker(context, calls, [])));
        Assert.Equal("S1 · 100+ views", Summary(Picker(context, calls, [S1, P1], open: S1, more: true)));
        var unknown = Picker(context, calls, [], unknown: true);
        Assert.Equal("Automatic placement · views unavailable", Summary(unknown));

        OpenPicker(unknown);

        Assert.Equal(1, calls.Retries);
        Assert.Contains("couldn't be loaded", unknown.Find("[data-view-picker-unavailable]").TextContent);
        Assert.NotNull(Entry(unknown, "Automatic placement"));
    }

    [Fact]
    public void WhileTheFocussViewsAreLoadingThePickerGivesNoCountAndOffersOnlyAutomaticPlacement()  // B28
    {
        using var context = PickerContext();
        var calls = new Calls();
        // Views of the focus left behind are still held until the new focus's list arrives.
        var picker = Picker(context, calls, [S1, P1], open: P1, loading: true);

        Assert.Equal("P1 · loading views", Summary(picker));
        OpenPicker(picker);

        Assert.Equal("Loading views…", picker.Find("[data-view-picker-loading]").TextContent.Trim());
        Assert.Equal(new[] { "Automatic placement" }, picker.FindAll("ul[role=list] > li > button").Select(button => button.TextContent.Trim()));
        Assert.Equal(0, calls.Retries);
    }

    [Fact]
    public void ChoosingAViewTakesOneActivationThenClosesThePickerAndFocusesItsSummary()  // B28, R44, Q5
    {
        using var context = PickerContext();
        var calls = new Calls();
        var picker = Picker(context, calls, [S1, P1], open: P1);
        OpenPicker(picker);
        var s1 = Entry(picker, "S1");
        // A native button: Enter and Space activate it with one click event, so the keyboard needs no handler of its own,
        // and no key handler can choose it a second time.
        Assert.Equal("BUTTON", s1.TagName);
        Assert.False(s1.HasAttribute("onkeydown"));

        s1.Click();

        Assert.Equal(new[] { S1.Id }, calls.Chosen);
        Assert.False(picker.Find("details[data-view-picker]").HasAttribute("open"));
        Assert.Empty(picker.FindAll("ul[role=list]"));
        AssertSummaryFocused(context, picker);
    }

    [Fact]
    public void ChoosingTheOpenViewOnlyClosesThePicker()                                     // R44
    {
        using var context = PickerContext();
        var calls = new Calls();
        var picker = Picker(context, calls, [S1, P1], open: P1);
        OpenPicker(picker);

        Entry(picker, "P1").Click();

        Assert.Empty(calls.Chosen);
        Assert.False(picker.Find("details[data-view-picker]").HasAttribute("open"));
        AssertSummaryFocused(context, picker);
    }

    [Fact]
    public void ChoosingAutomaticPlacementStartsItUnlessItIsAlreadyTheOpenView()
    {
        using var context = PickerContext();
        var calls = new Calls();
        var arranged = Picker(context, calls, [S1, P1], open: P1);
        OpenPicker(arranged);
        Entry(arranged, "Automatic placement").Click();
        Assert.Equal(1, calls.Automatic);
        Assert.Empty(calls.Chosen);

        var automatic = Picker(context, calls, [S1, P1]);
        OpenPicker(automatic);
        Assert.Equal("true", Entry(automatic, "Automatic placement").GetAttribute("aria-current"));
        Entry(automatic, "Automatic placement").Click();
        Assert.Equal(1, calls.Automatic);
        Assert.False(automatic.Find("details[data-view-picker]").HasAttribute("open"));
    }

    [Fact]
    public void OtherReadersPersonalViewsAreNeverOffered()                                    // B11, B28
    {
        using var context = PickerContext();
        var picker = Picker(context, new Calls(), [S1, TheirsPersonal, P1]);

        Assert.Equal("Automatic placement · 2 views", Summary(picker));
        OpenPicker(picker);
        Assert.DoesNotContain("Theirs", picker.Markup);
    }

    [Fact]
    public void ANewOrChangedSharedViewIsMarkedInTheSummaryAndItsEntryInWords()                 // B29, Q5
    {
        using var context = PickerContext();
        var calls = new Calls();
        var fresh = S1 with { NewOrChanged = true };
        var picker = Picker(context, calls, [fresh, P1], open: P1);

        Assert.Equal("P1 · 2 views · new or changed", Summary(picker));
        OpenPicker(picker);
        Assert.Equal("· New or changed", Entry(picker, "S1").QuerySelector("[data-view-new]")!.TextContent.Trim());
        Assert.Null(Entry(picker, "P1").QuerySelector("[data-view-new]"));
        Assert.DoesNotContain("New or changed", Entry(picker, "P1").TextContent);

        Assert.Equal("P1 · 2 views", Summary(Picker(context, calls, [S1, P1], open: P1)));
        Assert.Equal("P1 · 100+ views · new or changed", Summary(Picker(context, calls, [fresh, P1], open: P1, more: true)));
        Assert.Equal("No view open · 1 view · new or changed", Summary(context.Render<ViewPicker>(args => args
            .Add(p => p.Views, new[] { fresh }).Add(p => p.Focus, Hub).Add(p => p.CanAutomatic, false))));
        // Only a view the picker offers can be new or changed to the reader, and a personal one never is.
        Assert.Equal("Automatic placement · 1 view",
            Summary(Picker(context, calls, [P1 with { NewOrChanged = true }, S2 with { NewOrChanged = true }])));
        Assert.Equal("P1 · loading views", Summary(Picker(context, calls, [fresh, P1], open: P1, loading: true)));
        Assert.Equal("Automatic placement · views unavailable", Summary(Picker(context, calls, [fresh], unknown: true)));
    }

    private static void AssertSummaryFocused(BunitContext context, IRenderedComponent<ViewPicker> picker)
    {
        var expected = ((ElementReference)typeof(ViewPicker).GetField("summary",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(picker.Instance)!).Id;
        Assert.False(string.IsNullOrEmpty(expected));
        picker.WaitForAssertion(() => Assert.Equal(expected, GraphTestContext.LastFocused(context)));
    }

    // ---- The picker in the explorer (B13, B28, R42, R44, R48) ----

    private static ArrangementRecord RecordOf(ArrangementSummary view) => new(view.Id, 1, view.Name, view.Scope, view.LastSavedBy,
        view.Focus, "outgoing", new ArrangementViewport(1, 2, 1), [new HeldPosition(view.Focus, 7, 8)], "snapshot",
        view.LastSavedBy, view.LastSavedBy, view.SavedAt, view.IsDefault, view.Mine);

    private static Func<OpenForEntityRequest, CancellationToken, Task<HttpResponseMessage>> Offering(params ArrangementSummary[] views) =>
        (_, _) => Task.FromResult(Json(ReadHandler.NoViews with { Views = views }));

    private static IRenderedComponent<GraphExplorer> RenderHub(BunitContext context) =>
        context.Render<GraphExplorer>(args => args.Add(component => component.Key, WorkspaceLinks.Encode(Hub)));

    private static string ExplorerSummary(IRenderedComponent<GraphExplorer> graph) =>
        graph.Find(".graph-stage details[data-view-picker] > summary").TextContent.Trim();

    private static void OpenExplorerPicker(IRenderedComponent<GraphExplorer> graph)
    {
        graph.WaitForElement("details[data-view-picker] > summary").Click();
        graph.WaitForAssertion(() => Assert.True(graph.Find("details[data-view-picker]").HasAttribute("open")));
    }

    private static AngleSharp.Dom.IElement ExplorerEntry(IRenderedComponent<GraphExplorer> graph, string name) =>
        graph.FindAll("details[data-view-picker] ul[role=list] > li > button")
            .Single(button => (button.QuerySelector("[data-view-name]")?.TextContent ?? button.TextContent.Trim()) == name);

    private static BunitNavigationManager Navigation(BunitContext context) =>
        Assert.IsType<BunitNavigationManager>(context.Services.GetRequiredService<NavigationManager>());

    [Fact]
    public void ChoosingAViewInTheExplorerOpensItAsItsLinkWouldAndPutsItInTheAddress()       // B28, R44
    {
        var api = new PickerApi { OpenBest = Offering(S1, P1), List = (_, _) => Task.FromResult(Json(new ArrangementPage([S1, P1], null))) };
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupDiagram(context);
        var graph = RenderHub(context);
        graph.WaitForAssertion(() => Assert.Equal("Automatic placement · 2 views", ExplorerSummary(graph)));
        Assert.Empty(api.Listed);
        OpenExplorerPicker(graph);

        ExplorerEntry(graph, "S1").Click();

        graph.WaitForAssertion(() => Assert.Equal("S1 · 2 views", ExplorerSummary(graph)));
        Assert.Equal(new[] { $"/api/arrangements/{S1.Id:D}/open" }, api.OpenPaths);
        Assert.Single(api.ForEntity);
        // R43: the focus is the same, but a view opened from the picker lists the focus's views again.
        graph.WaitForAssertion(() => Assert.Equal($"?focus={Uri.EscapeDataString(Hub.StorageKey)}&limit=100", Assert.Single(api.Listed)));
        var diagram = graph.FindComponent<GraphDiagram>().Instance;
        Assert.Equal(new HeldPoint(7, 8), diagram.Memory!.Held[Hub]);
        // As after Save as, the address names the open arrangement in place of the entity's, so Back leaves the explorer
        // rather than reopening the view the reader left.
        var navigation = Navigation(context);
        Assert.EndsWith($"graph/arrangement/{S1.Id:D}", navigation.Uri);
        Assert.True(Assert.Single(navigation.History).Options.ReplaceHistoryEntry);
        Assert.False(graph.Find("details[data-view-picker]").HasAttribute("open"));
        // Arriving at that address keeps the view rather than opening the arrangement again.
        var exploration = diagram.Exploration;
        graph.Render(args => args.Add(component => component.Id, S1.Id));
        Assert.Single(api.OpenPaths);
        Assert.Same(exploration, graph.FindComponent<GraphDiagram>().Instance.Exploration);
        OpenExplorerPicker(graph);
        Assert.Equal("true", ExplorerEntry(graph, "S1").GetAttribute("aria-current"));
    }

    [Fact]
    public void ThePickerStaysInTheToolbarWhenTheExplorerIsMaximised()                         // B28, B25
    {
        var api = new PickerApi { OpenBest = Offering(S1) };
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupDiagram(context);
        var graph = RenderHub(context);
        graph.WaitForAssertion(() => Assert.Equal("Automatic placement · 1 view", ExplorerSummary(graph)));

        Button(graph, "Maximise").Click();

        graph.WaitForAssertion(() => Assert.Equal("true", graph.Find(".graph-explorer").GetAttribute("data-graph-maximised")));
        Assert.Equal("Automatic placement · 1 view", ExplorerSummary(graph));
        OpenExplorerPicker(graph);
        Assert.NotNull(ExplorerEntry(graph, "S1"));
    }

    [Fact]
    public async Task AfterAFollowThePickerSaysItIsLoadingUntilTheNewFocussViewsArrive()     // B13, B28, R43
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var api = new PickerApi
        {
            OpenBest = Offering(S1, P1),
            List = async (_, token) =>
            {
                await release.Task.WaitAsync(token);
                return Json(new ArrangementPage([S2], null));
            }
        };
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupDiagram(context);
        var graph = RenderHub(context);
        graph.WaitForAssertion(() => Assert.Contains(Elsewhere, graph.FindComponent<GraphDiagram>().Instance.Exploration.Nodes.Keys));
        graph.WaitForAssertion(() => Assert.Equal("Automatic placement · 2 views", ExplorerSummary(graph)));

        var diagram = graph.FindComponent<GraphDiagram>().Instance;
        await graph.InvokeAsync(() => diagram.FollowGraphNode(WorkspaceLinks.GraphNodeId(Elsewhere)));

        graph.WaitForAssertion(() => Assert.Equal("Automatic placement · loading views", ExplorerSummary(graph)));
        OpenExplorerPicker(graph);
        Assert.NotEmpty(graph.FindAll("[data-view-picker-loading]"));
        Assert.Equal(new[] { "Automatic placement" },
            graph.FindAll("details[data-view-picker] ul[role=list] > li > button").Select(button => button.TextContent.Trim()));

        release.SetResult();

        graph.WaitForAssertion(() => Assert.Equal("Automatic placement · 1 view", ExplorerSummary(graph)));
        Assert.Empty(graph.FindAll("[data-view-picker-loading]"));
        Assert.NotNull(ExplorerEntry(graph, "S2"));
    }

    [Fact]
    public void ViewsThatCouldNotBeListedSayUnavailableAndOpeningThePickerListsThemAgain()   // R48
    {
        var api = new PickerApi
        {
            OpenBest = (_, _) => Task.FromResult(Problem(HttpStatusCode.ServiceUnavailable, "snapshotUnavailable")),
            List = (_, _) => Task.FromResult(Json(new ArrangementPage([S1], null)))
        };
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupDiagram(context);
        var graph = RenderHub(context);
        graph.WaitForAssertion(() => Assert.Equal("Automatic placement · views unavailable", ExplorerSummary(graph)));
        Assert.Empty(api.Listed);
        graph.WaitForAssertion(() => Assert.Equal(ViewsNotLoaded, Notice(graph)));

        OpenExplorerPicker(graph);

        graph.WaitForAssertion(() => Assert.Equal("Automatic placement · 1 view", ExplorerSummary(graph)));
        Assert.Single(api.Listed);
        Assert.NotNull(ExplorerEntry(graph, "S1"));
        // The views are known now, so the notice that they couldn't be loaded no longer describes them.
        graph.WaitForAssertion(() => Assert.Equal("", Notice(graph)));
    }

    private const string ViewsNotLoaded = "The saved views for this entity couldn't be loaded.";

    private static string Notice(IRenderedComponent<GraphExplorer> graph) =>
        graph.Find("[data-graph-arrangement-notice]").TextContent.Trim();

    // An entity whose best view is P1 opens on it, and the picker offers S1 and P1.
    private static ArrangementOpenPage OpensP1 => ReadHandler.NoViews with
    {
        Arrangement = RecordOf(P1), Entities = [Entity(Hub, "Hub")], Views = [S1, P1], Chosen = P1.Id
    };

    [Fact]
    public async Task AViewDeletedSinceThePickerListedItKeepsTheOpenViewAndSaysSo()             // R49, R24
    {
        var lists = 0;
        var api = new PickerApi
        {
            OpenBest = (_, _) => Task.FromResult(Json(OpensP1)),
            List = (query, _) => Task.FromResult(Json(new ArrangementPage(
                query.Contains(Uri.EscapeDataString(Elsewhere.StorageKey), StringComparison.Ordinal) && Interlocked.Increment(ref lists) == 1
                    ? [S2] : [], null))),
            Answer = view => view == S2 ? Problem(HttpStatusCode.NotFound, "arrangementNotFound") : null
        };
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupDiagram(context);
        var graph = RenderHub(context);
        graph.WaitForAssertion(() => Assert.Equal("P1 · 2 views", ExplorerSummary(graph)));
        graph.WaitForAssertion(() => Assert.Contains(Elsewhere, graph.FindComponent<GraphDiagram>().Instance.Exploration.Nodes.Keys));
        var diagram = graph.FindComponent<GraphDiagram>().Instance;
        await graph.InvokeAsync(() => diagram.FollowGraphNode(WorkspaceLinks.GraphNodeId(Elsewhere)));
        graph.WaitForAssertion(() => Assert.Equal("P1 · 1 view", ExplorerSummary(graph)));
        var exploration = diagram.Exploration;
        var held = diagram.Memory!.Held.ToDictionary();
        var address = Navigation(context).Uri;
        var heading = graph.Find("h1").TextContent;
        Assert.EndsWith("fixture/warehouse", heading);
        OpenExplorerPicker(graph);

        ExplorerEntry(graph, "S2").Click();
        // Following moved the focus away from P1's, which is a change P1 does not hold, so choosing asks first (B15).
        graph.WaitForElement("dialog[data-graph-unsaved-dialog] button[data-graph-unsaved-discard]").Click();

        graph.WaitForAssertion(() => Assert.Equal("That view no longer exists.", Notice(graph)));
        Assert.Equal("polite", graph.Find("[data-graph-arrangement-notice]").GetAttribute("aria-live"));
        // The views are listed again, and S2 has gone from them.
        graph.WaitForAssertion(() => Assert.Equal("P1 · 0 views", ExplorerSummary(graph)));
        Assert.Equal(2, api.Listed.Count);
        Assert.Equal(new[] { $"/api/arrangements/{S2.Id:D}/open" }, api.OpenPaths);
        // Nothing the reader had is lost: the frame, its explorer history, the held positions, the open view and the address.
        Assert.Empty(graph.FindAll("[role=alert]"));
        Assert.DoesNotContain("Back to search", graph.Markup);
        Assert.DoesNotContain("Could not load", graph.Markup);
        Assert.Equal(heading, graph.Find("h1").TextContent);
        Assert.Same(exploration, graph.FindComponent<GraphDiagram>().Instance.Exploration);
        Assert.Equal(held, graph.FindComponent<GraphDiagram>().Instance.Memory!.Held.ToDictionary());
        Assert.Equal(P1.Id, graph.FindComponent<ArrangementControls>().Instance.Open?.Id);
        Assert.Contains(graph.FindAll("button"), button => button.TextContent.Trim() == "Back");
        Assert.Equal(address, Navigation(context).Uri);
        Assert.Empty(Navigation(context).History);
        Assert.False(graph.Find("details[data-view-picker]").HasAttribute("open"));
    }

    [Fact]
    public void APickThatFailsLeavesTheOpenViewAndTheAddressAndRetryOpensIt()                 // R49
    {
        var fails = 1;
        var api = new PickerApi
        {
            OpenBest = (_, _) => Task.FromResult(Json(OpensP1)),
            List = (_, _) => Task.FromResult(Json(new ArrangementPage([S1, P1], null))),
            Answer = view => view == S1 && Interlocked.Exchange(ref fails, 0) == 1
                ? Problem(HttpStatusCode.ServiceUnavailable, "snapshotUnavailable") : null
        };
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupDiagram(context);
        var graph = RenderHub(context);
        graph.WaitForAssertion(() => Assert.Equal("P1 · 2 views", ExplorerSummary(graph)));
        var address = Navigation(context).Uri;
        OpenExplorerPicker(graph);

        ExplorerEntry(graph, "S1").Click();

        graph.WaitForAssertion(() => Assert.Contains("Could not open “S1”.", graph.Markup));
        Assert.Equal(address, Navigation(context).Uri);
        Assert.Empty(Navigation(context).History);
        Assert.Equal(P1.Id, graph.FindComponent<ArrangementControls>().Instance.Open?.Id);
        Assert.Equal("P1 · 2 views", ExplorerSummary(graph));
        Assert.NotEmpty(graph.FindAll("[data-graph-diagram]"));

        graph.Find("button[data-graph-retry]").Click();

        graph.WaitForAssertion(() => Assert.Equal("S1 · 2 views", ExplorerSummary(graph)));
        Assert.EndsWith($"graph/arrangement/{S1.Id:D}", Navigation(context).Uri);
        Assert.True(Assert.Single(Navigation(context).History).Options.ReplaceHistoryEntry);
        Assert.DoesNotContain("Could not open", graph.Markup);
    }

    [Fact]
    public void AFailedListForAFocusWithNoKnownViewsSaysTheyAreUnavailable()                 // R48
    {
        var session = new ArrangementSession();
        var failing = new WorkspaceClient(new HttpClient(new PickerApi
        {
            List = (_, _) => Task.FromResult(Problem(HttpStatusCode.ServiceUnavailable, "snapshotUnavailable"))
        }) { BaseAddress = new Uri("https://workspace.test") });

        Assert.True(session.RefreshViews(failing, Hub, _ => true).GetAwaiter().GetResult());
        Assert.True(session.ViewsUnknown);
        Assert.Equal(Hub, session.ViewsFocus);
        Assert.Empty(session.Views);

        session.ShowViews(Hub, [S1], false);
        Assert.False(session.ViewsUnknown);
        session.ShowUnknownViews(Hub);
        Assert.True(session.ViewsUnknown);
        Assert.Empty(session.Views);
    }

    // Answers an arrangement's open by id with its only page, as the link route would read it, unless Answer says otherwise.
    private sealed class PickerApi() : ReadHandler(HubToElsewhere)
    {
        public ConcurrentQueue<string> OpenPaths { get; } = new();
        public Func<ArrangementSummary, HttpResponseMessage?> Answer { get; init; } = _ => null;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (request.Method != HttpMethod.Post || path == "/api/arrangements/open" ||
                !path.StartsWith("/api/arrangements/", StringComparison.Ordinal) || !path.EndsWith("/open", StringComparison.Ordinal))
                return await base.SendAsync(request, token);
            OpenPaths.Enqueue(path);
            var view = new[] { S1, P1, S2 }.Single(view => path == $"/api/arrangements/{view.Id:D}/open");
            return Answer(view) ?? Json(new ArrangementOpenPage("snapshot", RecordOf(view), [Entity(view.Focus, view.FocusLabel)], [], [], null));
        }
    }

    private static TraversalEntity Entity(PublishedKey key, string label) =>
        new(key, label, new Provenance(key, "commit", "snapshot", null, []), true, ContributionPage.Empty);

    private static Task<HttpResponseMessage> HubToElsewhere(TraversalRequest request, CancellationToken _)
    {
        if (request.Start != Hub) return Task.FromResult(Json(Page(request.Start)));
        PublishedKey edge = new(Hub.SourceId, "assertion", "https://example.test/edges/ships");
        var step = new TraversalStep(edge, null, Hub, Elsewhere, "ships", "outgoing", "published",
            new Provenance(edge, "commit", "snapshot", null, []));
        return Task.FromResult(Json(new TraversalResult("snapshot", [new TraversalPath([step])], [], false,
            [Entity(Hub, "Hub"), Entity(Elsewhere, "Elsewhere")])));
    }

    // ---- The arrangements list (B11) ----

    private static readonly ArrangementSummary Gone = new(Guid.Parse("55555555-5555-4555-8555-555555555555"), "Team gone", "shared",
        Elsewhere, "https://example.test/warehouse#Elsewhere", Manager, Earlier, IsDefault: false, FocusAvailable: false,
        Mine: false, NewOrChanged: false);

    private sealed class ListApi(Func<string, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        public ConcurrentQueue<string> Queries { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("/api/arrangements", request.RequestUri!.AbsolutePath);
            Queries.Enqueue(request.RequestUri.Query);
            return respond(request.RequestUri.Query);
        }
    }

    private static BunitContext ListContext(ListApi api)
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddSingleton(_ => new WorkspaceClient(new HttpClient(api) { BaseAddress = new Uri("https://workspace.test") }));
        return context;
    }

    private static readonly TimeSpan Debounced = TimeSpan.FromSeconds(5);

    private static string[] Names(IRenderedComponent<Arrangements> page) =>
        page.FindAll("[data-arrangement-row] a").Select(link => link.TextContent.Trim()).ToArray();

    [Fact]
    public void TheListShowsEachArrangementAndFiltersByWhatIsTyped()                          // B11
    {
        var api = new ListApi(query => Task.FromResult(Json(query.Contains("q=team", StringComparison.Ordinal)
            ? new ArrangementPage([S1 with { Name = "Team view" }, Gone], null)
            : new ArrangementPage([S1, P1, S2], null))));
        using var context = ListContext(api);
        var page = context.Render<Arrangements>();
        page.WaitForAssertion(() => Assert.Equal(new[] { "S1", "P1", "S2" }, Names(page)));
        Assert.Equal(new[] { "" }, api.Queries);
        var first = page.Find($"[data-arrangement-row='{S1.Id:D}']");
        Assert.Equal($"graph/arrangement/{S1.Id:D}", first.QuerySelector("a")!.GetAttribute("href"));
        Assert.Contains("Hub · fixture/ecommerce", first.TextContent);
        Assert.Contains("Shared", first.TextContent);
        Assert.Contains("Default", first.TextContent);
        Assert.Contains(Earlier.ToString("u"), first.TextContent);
        Assert.Contains("Personal", page.Find($"[data-arrangement-row='{P1.Id:D}']").TextContent);
        Assert.DoesNotContain("Default", page.Find($"[data-arrangement-row='{P1.Id:D}']").TextContent);
        var search = page.Find("label input[type=search]");
        Assert.Contains("Search arrangements", search.ParentElement!.TextContent);

        search.Input("team");

        page.WaitForAssertion(() => Assert.Equal(new[] { "Team view", "Team gone" }, Names(page)), Debounced);
        Assert.Equal(new[] { "", "?q=team" }, api.Queries);
        Assert.Equal($"graph/arrangement/{Gone.Id:D}", page.Find($"[data-arrangement-row='{Gone.Id:D}'] a").GetAttribute("href"));
        Assert.Contains("Focus unavailable", page.Find($"[data-arrangement-row='{Gone.Id:D}']").TextContent);
        Assert.DoesNotContain("Focus unavailable", page.Find($"[data-arrangement-row='{S1.Id:D}']").TextContent);
    }

    [Fact]
    public void TypingWaitsForAPauseAndALateAnswerForEarlierTextIsDropped()                 // B11
    {
        var slow = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var api = new ListApi(async query =>
        {
            if (query == "?q=s") await slow.Task;
            return Json(new ArrangementPage(query switch
            {
                "?q=s" => [S2],
                "?q=p1" => [P1],
                _ => [S1, P1, S2]
            }, null));
        });
        using var context = ListContext(api);
        var page = context.Render<Arrangements>();
        page.WaitForAssertion(() => Assert.Equal(3, Names(page).Length));
        var search = page.Find("input[type=search]");

        search.Input("p");
        search.Input("s");
        Assert.True(SpinWait.SpinUntil(() => api.Queries.Contains("?q=s"), Debounced));
        search.Input("p1");
        page.WaitForAssertion(() => Assert.Equal(new[] { "P1" }, Names(page)), Debounced);
        slow.SetResult();

        Assert.False(SpinWait.SpinUntil(() => Names(page) is not ["P1"], TimeSpan.FromMilliseconds(400)));
        // "p" was replaced before the pause, so it was never asked for.
        Assert.Equal(new[] { "", "?q=s", "?q=p1" }, api.Queries);
    }

    [Fact]
    public void LoadMoreDuringThePauseNeverMixesTheEarlierFiltersRowsIntoTheNewOnes()       // B11
    {
        var lateCursor = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var api = new ListApi(async query =>
        {
            if (query.Contains("cursor=", StringComparison.Ordinal))
            {
                await lateCursor.Task;
                return Json(new ArrangementPage([S2], null));
            }
            return Json(query == "?q=team"
                ? new ArrangementPage([S1 with { Name = "Team view" }], null)
                : new ArrangementPage([S1, P1], "next/1"));
        });
        using var context = ListContext(api);
        var page = context.Render<Arrangements>();
        page.WaitForAssertion(() => Assert.Equal(new[] { "S1", "P1" }, Names(page)));

        page.Find("input[type=search]").Input("team");
        var loadMore = page.FindAll("button").Single(button => button.TextContent.Trim() == "Load more");
        Assert.True(loadMore.HasAttribute("disabled"));
        loadMore.Click();

        page.WaitForAssertion(() => Assert.Equal(new[] { "Team view" }, Names(page)), Debounced);
        lateCursor.SetResult();
        Assert.False(SpinWait.SpinUntil(() => Names(page) is not ["Team view"], TimeSpan.FromMilliseconds(400)));
        Assert.Equal(new[] { "", "?q=team" }, api.Queries);
        Assert.DoesNotContain(page.FindAll("button"), button => button.TextContent.Trim() == "Load more");
    }

    [Fact]
    public void TryAgainAfterAFailedLoadMoreListsAFilterTypedSince()                        // B11
    {
        var api = new ListApi(query => Task.FromResult(query switch
        {
            "?q=team" => Json(new ArrangementPage([S1 with { Name = "Team view" }], null)),
            "" => Json(new ArrangementPage([S1, P1], "next/1")),
            _ => Problem(HttpStatusCode.ServiceUnavailable, "snapshotUnavailable")
        }));
        using var context = ListContext(api);
        var page = context.Render<Arrangements>();
        page.WaitForAssertion(() => Assert.Equal(new[] { "S1", "P1" }, Names(page)));
        page.FindAll("button").Single(button => button.TextContent.Trim() == "Load more").Click();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("[role=alert]")));

        page.Find("input[type=search]").Input("team");
        page.FindAll("button").Single(button => button.TextContent.Trim() == "Try again").Click();

        page.WaitForAssertion(() => Assert.Equal(new[] { "Team view" }, Names(page)), Debounced);
        Assert.Empty(page.FindAll("[role=alert]"));
        Assert.Equal(new[] { "", "?cursor=next%2F1", "?q=team" }, api.Queries);
    }

    [Fact]
    public void LoadMoreAppendsTheNextPageFromTheCursor()                                     // B11
    {
        var api = new ListApi(query => Task.FromResult(Json(query == "?cursor=next%2F1"
            ? new ArrangementPage([S2], null)
            : new ArrangementPage([S1, P1], "next/1"))));
        using var context = ListContext(api);
        var page = context.Render<Arrangements>();
        page.WaitForAssertion(() => Assert.Equal(new[] { "S1", "P1" }, Names(page)));

        page.FindAll("button").Single(button => button.TextContent.Trim() == "Load more").Click();

        page.WaitForAssertion(() => Assert.Equal(new[] { "S1", "P1", "S2" }, Names(page)));
        Assert.DoesNotContain(page.FindAll("button"), button => button.TextContent.Trim() == "Load more");
    }

    [Fact]
    public void AFailedLoadCanBeTriedAgainAndAnEmptyResultSaysSo()                           // B11
    {
        var fail = true;
        var api = new ListApi(_ => Task.FromResult(fail
            ? Problem(HttpStatusCode.ServiceUnavailable, "snapshotUnavailable")
            : Json(new ArrangementPage([], null))));
        using var context = ListContext(api);
        var page = context.Render<Arrangements>();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("[role=alert]")));
        Assert.Empty(page.FindAll("[data-arrangements-empty]"));

        fail = false;
        page.FindAll("button").Single(button => button.TextContent.Trim() == "Try again").Click();

        page.WaitForAssertion(() => Assert.Equal("No arrangements have been saved yet.", page.Find("[data-arrangements-empty]").TextContent.Trim()));
        Assert.Empty(page.FindAll("[role=alert]"));
        Assert.Equal(2, api.Queries.Count);
    }

    private static string ListStatus(IRenderedComponent<Arrangements> page) =>
        page.Find("[data-arrangements-status]").TextContent.Trim();

    [Fact]
    public void AStatusSaysTheListIsLoadingThenHowManyArrangementsItShows()                  // B11, Q5
    {
        var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var filtered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var api = new ListApi(async query =>
        {
            switch (query)
            {
                case "":
                    await first.Task;
                    return Json(new ArrangementPage([S1, P1, S2], null));
                case "?q=p":
                    await filtered.Task;
                    return Json(new ArrangementPage([P1], null));
                case "?q=s":
                    return Json(new ArrangementPage([S1, S2], "next/1"));
                default:
                    return Json(new ArrangementPage([], null));
            }
        });
        using var context = ListContext(api);
        var page = context.Render<Arrangements>();
        var status = page.Find("[data-arrangements-status]");
        Assert.Equal("status", status.GetAttribute("role"));
        Assert.Equal("polite", status.GetAttribute("aria-live"));
        Assert.Equal("Loading arrangements…", ListStatus(page));

        first.SetResult();
        page.WaitForAssertion(() => Assert.Equal("3 arrangements", ListStatus(page)));

        page.Find("input[type=search]").Input("p");
        page.WaitForAssertion(() => Assert.Equal("Loading arrangements…", ListStatus(page)), Debounced);
        filtered.SetResult();
        page.WaitForAssertion(() => Assert.Equal("1 arrangement", ListStatus(page)));

        page.Find("input[type=search]").Input("s");
        page.WaitForAssertion(() => Assert.Equal("2 arrangements shown, more available", ListStatus(page)), Debounced);

        page.Find("input[type=search]").Input("zzz");
        page.WaitForAssertion(() => Assert.Equal("No arrangements match “zzz”.", ListStatus(page)), Debounced);
        Assert.Equal("No arrangements match “zzz”.", page.Find("[data-arrangements-empty]").TextContent.Trim());
    }

    [Fact]
    public void OtherReadersPersonalArrangementsNeverAppearInTheList()                        // B11
    {
        var api = new ListApi(_ => Task.FromResult(Json(new ArrangementPage([S1, TheirsPersonal, P1], null))));
        using var context = ListContext(api);
        var page = context.Render<Arrangements>();

        page.WaitForAssertion(() => Assert.Equal(new[] { "S1", "P1" }, Names(page)));
        Assert.DoesNotContain("Theirs", page.Markup);
    }

    [Fact]
    public void TheWorkspaceNavigationLinksToTheArrangementsList()                            // B11
    {
        using var context = new BunitContext();
        context.AddAuthorization();
        context.Services.AddScoped<DraftState>();
        context.JSInterop.Mode = JSRuntimeMode.Loose;

        var layout = context.Render<WorkspaceLayout>();

        Assert.Contains(layout.FindAll("nav[aria-label='Workspace navigation'] a"),
            link => link.GetAttribute("href") == "graph/arrangements" && link.TextContent.Trim() == "Arrangements");
    }
}
