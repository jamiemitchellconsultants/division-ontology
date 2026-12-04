using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Bunit;
using Bunit.TestDoubles;
using Microsoft.Extensions.DependencyInjection;
using RuntimeKnowledge.Contracts;
using RuntimeKnowledge.Web.Components;
using RuntimeKnowledge.Web.Pages;
using RuntimeKnowledge.Web.Services;
using Xunit;
using static RuntimeKnowledge.Tests.GraphExplorerNavigationTests;

namespace RuntimeKnowledge.Tests;

// Task 12 (B12, B14): opening a saved arrangement in the explorer, page by page.
// Task 13 (B8, B9, B10, B12, Q5): saving, renaming, deleting and linking to arrangements from the explorer.
public sealed partial class GraphExplorerArrangementTests
{
    private static readonly Guid ArrangementId = Guid.Parse("0b6f4f3e-8f7a-4c1e-9d55-2a7f0c1d9e01");
    private static readonly PublishedKey Hub = new("fixture/ecommerce", "concept", "https://example.test/ecommerce#Hub");
    private static readonly PublishedKey A = new("fixture/ecommerce", "concept", "https://example.test/ecommerce#A");
    private static readonly PublishedKey B = new("fixture/warehouse", "node", "https://example.test/warehouse#B");
    private static readonly PublishedKey C = new("fixture/warehouse", "node", "https://example.test/warehouse#C");
    private static readonly Actor Owner = new("https://issuer.test", "owner");
    private static readonly ArrangementViewport Viewport = new(10, 20, 1.25);

    private static readonly ArrangementRecord Record = new(ArrangementId, 1, "Ordering view", "personal", Owner, Hub, "outgoing",
        Viewport, [new(Hub, 0, 0), new(A, 10, 0), new(B, 20, 0), new(C, 30, 0)], "snapshot",
        Owner, Owner, DateTimeOffset.Parse("2026-12-01T10:00:00Z"), false, true);

    private static ArrangementOpenPage PageOne(string? next = "cursor-1", ArrangementRecord? record = null) =>
        new("snapshot", record ?? Record, [Entity(Hub), Entity(A)], [Step(Hub, A, "hands off")], [], next);

    private static ArrangementOpenPage PageTwo() =>
        new("snapshot", null, [Entity(B), Entity(C)], [Step(Hub, B, "ships"), Step(A, C, "bills")], [], null);

    [Fact]
    public void OpeningByIdReadsPageOneThenPageTwoWithItsCursorAndHeadsWithTheFocus()
    {
        var api = new ArrangementHandler(_ => Json(PageOne()), _ => Json(PageTwo()));
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupDiagram(context);

        var graph = RenderArrangement(context);

        graph.WaitForAssertion(() => Assert.Equal(2, api.Opens.Count));
        Assert.Equal(new string?[] { null, "cursor-1" }, api.Opens.Select(open => open.Cursor));
        Assert.All(api.OpenPaths, path => Assert.Equal($"/api/arrangements/{ArrangementId:D}/open", path));
        graph.WaitForAssertion(() => Assert.Equal("Hub · fixture/ecommerce", graph.Find("h1").TextContent));
        graph.WaitForAssertion(() =>
        {
            var exploration = graph.FindComponent<GraphDiagram>().Instance.Exploration;
            Assert.Equal(new[] { Hub, A, B, C }, exploration.Arrival);
            Assert.Equal(new[] { "hands off", "ships", "bills" }, exploration.Edges.Select(edge => edge.Step.Label));
            Assert.Equal("outgoing", exploration.Direction);
        });
    }

    [Fact]
    public void TheFirstRenderHoldsEverySavedPositionAndCarriesTheSavedViewAndDirection()
    {
        var api = new ArrangementHandler(_ => Json(PageOne()), _ => Json(PageTwo()));
        using var context = GraphTestContext.Create(api);
        var canvas = GraphTestContext.SetupDiagram(context);

        var graph = RenderArrangement(context);

        graph.WaitForAssertion(() => Assert.NotEmpty(GraphTestContext.Invocations(context, canvas, "render")));
        var model = Model(context, canvas, 0);
        var held = model.GetProperty("held");
        Assert.Equal(4, held.EnumerateObject().Count());
        foreach (var position in Record.Positions)
        {
            var point = held.GetProperty(WorkspaceLinks.GraphNodeId(position.Key));
            Assert.Equal(position.X, point.GetProperty("x").GetDouble());
            Assert.Equal(position.Y, point.GetProperty("y").GetDouble());
        }
        var view = model.GetProperty("view");
        Assert.Equal(10, view.GetProperty("centreX").GetDouble());
        Assert.Equal(20, view.GetProperty("centreY").GetDouble());
        Assert.Equal(1.25, view.GetProperty("zoom").GetDouble());
        Assert.Equal(WorkspaceLinks.GraphNodeId(Hub), model.GetProperty("focus").GetString());
        graph.WaitForAssertion(() => Assert.Equal("outgoing", graph.Find("select[aria-label=Direction]").GetAttribute("value")));

        // R10: the saved view wins, so no captured viewport is restored over it, and later renders don't send it again.
        graph.WaitForAssertion(() => Assert.Equal(2, api.Opens.Count));
        Assert.Empty(GraphTestContext.Invocations(context, canvas, "captureViewport"));
        Assert.Empty(GraphTestContext.Invocations(context, canvas, "restoreViewport"));
        graph.WaitForAssertion(() => Assert.True(GraphTestContext.Invocations(context, canvas, "render").Length > 1));
        Assert.Equal(JsonValueKind.Null, Model(context, canvas, GraphTestContext.Invocations(context, canvas, "render").Length - 1).GetProperty("view").ValueKind);
    }

    [Fact]
    public void AStaleCursorMarksTheViewOutOfDateAndReloadOpensFromPageOneAgain()
    {
        var api = new ArrangementHandler(_ => Json(PageOne()), _ => Problem(HttpStatusCode.Conflict, "staleCursor"));
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupDiagram(context);
        var graph = RenderArrangement(context);

        graph.WaitForAssertion(() => Assert.Equal("These graph results have changed.", Status(graph)));
        Assert.Empty(api.Requests);

        Button(graph, "Reload").Click();

        graph.WaitForAssertion(() => Assert.Equal(4, api.Opens.Count));
        Assert.Equal(new string?[] { null, "cursor-1", null, "cursor-1" }, api.Opens.Select(open => open.Cursor));
    }

    [Fact]
    public void ADeletedArrangementSaysSoAndOffersSearchWithoutOpeningAnotherGraph()
    {
        var api = new ArrangementHandler(_ => Problem(HttpStatusCode.NotFound, "arrangementNotFound"), _ => Json(PageTwo()));
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupDiagram(context);

        var graph = RenderArrangement(context);

        graph.WaitForAssertion(() => Assert.Contains("This arrangement no longer exists.", graph.Markup));
        Assert.NotNull(graph.Find("a[href='./']"));
        Assert.Single(api.Opens);
        Assert.Empty(api.Requests);
        Assert.Empty(graph.FindAll("[data-graph-diagram]"));
        Assert.Equal("Knowledge graph", graph.Find("h1").TextContent);
    }

    [Fact]
    public void APageOverTheResponseBudgetShowsAnErrorAndCanBeRetried()
    {
        var api = new ArrangementHandler(_ => Json(PageOne()), _ => Problem(HttpStatusCode.UnprocessableEntity, "responseBudgetExceeded"));
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupDiagram(context);

        var graph = RenderArrangement(context);

        graph.WaitForAssertion(() => Assert.Contains("Could not load the arrangement.", graph.Markup));
        Assert.Contains("responseBudgetExceeded", graph.Markup);
        Assert.Empty(api.Requests);
        graph.Find("button[data-graph-retry]").Click();
        graph.WaitForAssertion(() => Assert.Equal(new string?[] { null, "cursor-1", null, "cursor-1" }, api.Opens.Select(open => open.Cursor)));
    }

    [Fact]
    public void RestoredEntitiesCountTowardsTheCapAndExpansionStartsOnlyAfterTheLastPage()
    {
        var api = new ArrangementHandler(_ => Json(PageOne()), _ => Json(PageTwo()));
        using var context = GraphTestContext.Create(api);
        context.Services.AddSingleton(new GraphExpansionOptions(LoadedNodeCap: 3));
        GraphTestContext.SetupDiagram(context);

        var graph = RenderArrangement(context);

        graph.WaitForAssertion(() => Assert.Equal("The graph has reached its size limit.", Status(graph)));
        Assert.Equal(2, api.Opens.Count);
        Assert.Empty(api.Requests);
    }

    [Fact]
    public void BelowTheCapExpansionStartsAtTheSavedFocusAndDirectionAfterTheLastPage()
    {
        var lastPage = new ManualResetEventSlim();
        var api = new ArrangementHandler(_ => Json(PageOne()), _ => { lastPage.Wait(TimeSpan.FromSeconds(10)); return Json(PageTwo()); },
            (request, _) => Task.FromResult(Json(new TraversalResult("snapshot", [], [], false, [Entity(request.Start)]))));
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupDiagram(context);

        var graph = RenderArrangement(context);

        // Nothing renders while page two is outstanding, so wait on the handler rather than on a render.
        Assert.True(SpinWait.SpinUntil(() => api.Opens.Count == 2, TimeSpan.FromSeconds(5)));
        Assert.Empty(api.Requests);
        lastPage.Set();
        graph.WaitForAssertion(() => Assert.Single(api.Requests));
        Assert.Equal(new TraversalRequest(Hub, "outgoing", 1, false), api.Requests.Single());
    }

    [Fact]
    public void AnUnavailableFocusStillShowsTheArrangementsOtherEntities()
    {
        var page = new ArrangementOpenPage("snapshot", Record, [Entity(A), Entity(B)], [Step(A, B, "ships")], [Hub], null);
        var api = new ArrangementHandler(_ => Json(page), _ => throw new InvalidOperationException("No second page"));
        using var context = GraphTestContext.Create(api);
        var canvas = GraphTestContext.SetupDiagram(context);

        var graph = RenderArrangement(context);

        graph.WaitForAssertion(() => Assert.NotEmpty(GraphTestContext.Invocations(context, canvas, "render")));
        var ids = Model(context, canvas, 0).GetProperty("nodes").EnumerateArray().Select(node => node.GetProperty("id").GetString());
        Assert.Equal([WorkspaceLinks.GraphNodeId(A), WorkspaceLinks.GraphNodeId(B)], ids);
        Assert.Contains(Hub.Identifier, graph.Find("h1").TextContent);
        Assert.DoesNotContain("Could not load", graph.Markup);
        Assert.Empty(api.Requests);
    }

    [Fact]
    public async Task TheClientMapsEachArrangementOperationToItsRoute()
    {
        var calls = new List<(HttpMethod Method, string Path, string? Body)>();
        var saved = new ArrangementSaved(ArrangementId, 2, 9);
        var handler = new RecordingHandler(async request =>
        {
            calls.Add((request.Method, request.RequestUri!.AbsolutePath,
                request.Content is null ? null : await request.Content.ReadAsStringAsync()));
            return request.RequestUri!.AbsolutePath switch
            {
                _ when request.RequestUri.AbsolutePath.EndsWith("/delete", StringComparison.Ordinal) => new HttpResponseMessage(HttpStatusCode.NoContent),
                _ when request.Method == HttpMethod.Get => Json(Record),
                _ when request.RequestUri.AbsolutePath.EndsWith("/open", StringComparison.Ordinal) => Json(PageTwo()),
                _ => Json(saved, request.Method == HttpMethod.Post && request.RequestUri.AbsolutePath == "/api/arrangements"
                    ? HttpStatusCode.Created : HttpStatusCode.OK)
            };
        });
        using var client = new WorkspaceClient(new HttpClient(handler) { BaseAddress = new Uri("https://workspace.test") });
        var draft = new ArrangementDraft("View", "personal", Hub, "both", Viewport, []);
        var changes = new ArrangementChanges(1, Hub, "both", Viewport, []);

        Assert.Equal(saved, await client.CreateArrangement(draft));
        Assert.Equal(Record.Id, (await client.GetArrangement(ArrangementId)).Id);
        Assert.Equal(saved, await client.SaveArrangement(ArrangementId, changes));
        Assert.Equal(saved, await client.RenameArrangement(ArrangementId, new RenameArrangementRequest(2, "New")));
        await client.DeleteArrangement(ArrangementId, new DeleteArrangementRequest(3));
        Assert.Null((await client.OpenArrangement(ArrangementId, "cursor-1", CancellationToken.None)).NextCursor);

        var id = ArrangementId.ToString("D");
        Assert.Equal(new[]
        {
            (HttpMethod.Post, "/api/arrangements"), (HttpMethod.Get, $"/api/arrangements/{id}"),
            (HttpMethod.Put, $"/api/arrangements/{id}"), (HttpMethod.Post, $"/api/arrangements/{id}/rename"),
            (HttpMethod.Post, $"/api/arrangements/{id}/delete"), (HttpMethod.Post, $"/api/arrangements/{id}/open")
        }, calls.Select(call => (call.Method, call.Path)));
        Assert.Contains("\"cursor\":\"cursor-1\"", calls[^1].Body);
        Assert.Contains("\"expectedVersion\":3", calls[^2].Body);
    }

    [Fact]
    public async Task FollowThenBackWhileLaterPagesLoadStillMergesThemAndStartsExpansion()
    {
        var lastPage = new ManualResetEventSlim();
        var api = new ArrangementHandler(_ => Json(PageOne()), _ => { lastPage.Wait(TimeSpan.FromSeconds(10)); return Json(PageTwo()); },
            Traverse);
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupDiagram(context);
        var graph = RenderArrangement(context);
        Assert.True(SpinWait.SpinUntil(() => api.Opens.Count == 2, TimeSpan.FromSeconds(5)));
        graph.WaitForAssertion(() => Assert.Contains("Loading the arrangement…", graph.Markup));

        await Follow(graph, A);
        graph.WaitForAssertion(() => Assert.StartsWith("A ·", graph.Find("h1").TextContent));
        Button(graph, "Back").Click();
        graph.WaitForAssertion(() => Assert.StartsWith("Hub ·", graph.Find("h1").TextContent));
        Assert.Empty(api.Requests);
        lastPage.Set();

        graph.WaitForAssertion(() => Assert.Equal(new[] { Hub, A, B, C },
            graph.FindComponent<GraphDiagram>().Instance.Exploration.Arrival));
        Assert.True(SpinWait.SpinUntil(() => api.Requests.Any(request => request.Start == Hub), TimeSpan.FromSeconds(5)));
        graph.WaitForAssertion(() => Assert.DoesNotContain("Loading the arrangement…", graph.Markup));
        Assert.Equal(2, api.Opens.Count);
    }

    [Fact]
    public async Task ReloadAfterAFollowReloadsTheFollowedFocus()
    {
        var api = new ArrangementHandler(_ => Json(PageOne()), _ => Json(PageTwo()), StaleAtTheHub);
        using var context = GraphTestContext.Create(api);
        var canvas = GraphTestContext.SetupDiagram(context);
        var graph = RenderArrangement(context);
        graph.WaitForAssertion(() => Assert.Equal("These graph results have changed.", Status(graph)));
        var arrangementGeneration = graph.FindComponent<GraphDiagram>().Instance.Exploration.Generation;

        await Follow(graph, A);
        graph.WaitForAssertion(() => Assert.StartsWith("A ·", graph.Find("h1").TextContent));
        await Move(graph, B, 900, 40);
        Button(graph, "Reload").Click();

        graph.WaitForAssertion(() => Assert.Contains(api.Requests, request => request == new TraversalRequest(A, "outgoing", 1, false)));
        graph.WaitForAssertion(() => Assert.StartsWith("A ·", graph.Find("h1").TextContent));
        Assert.Equal(2, api.Opens.Count);
        // B6: held positions survive the restart, and the new exploration's first render carries them.
        Assert.Equal(new HeldPoint(900, 40), graph.FindComponent<GraphDiagram>().Instance.Memory!.Held[B]);
        graph.WaitForAssertion(() => Assert.Equal(900, FirstRenderAfter(context, canvas, arrangementGeneration)
            .GetProperty("held").GetProperty(WorkspaceLinks.GraphNodeId(B)).GetProperty("x").GetDouble()));
    }

    [Fact]
    public async Task ReloadAfterAFollowOpensTheArrangementAgainWhenItsPagingWentStale()
    {
        var api = new ArrangementHandler(_ => Json(PageOne()), _ => Problem(HttpStatusCode.Conflict, "staleCursor"), Traverse);
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupDiagram(context);
        var graph = RenderArrangement(context);
        graph.WaitForAssertion(() => Assert.Equal("These graph results have changed.", Status(graph)));

        await Follow(graph, A);
        graph.WaitForAssertion(() => Assert.StartsWith("A ·", graph.Find("h1").TextContent));
        Button(graph, "Reload").Click();

        graph.WaitForAssertion(() => Assert.Equal(new string?[] { null, "cursor-1", null, "cursor-1" }, api.Opens.Select(open => open.Cursor)));
        graph.WaitForAssertion(() => Assert.StartsWith("Hub ·", graph.Find("h1").TextContent));
        Assert.Empty(api.Requests);
    }

    [Fact]
    public async Task RetryAfterALaterPageFailsKeepsTheReadersMoves()
    {
        var api = new ArrangementHandler(_ => Json(PageOne()), _ => Problem(HttpStatusCode.UnprocessableEntity, "responseBudgetExceeded"));
        using var context = GraphTestContext.Create(api);
        var canvas = GraphTestContext.SetupDiagram(context);
        var graph = RenderArrangement(context);
        graph.WaitForAssertion(() => Assert.Contains("Could not load the arrangement.", graph.Markup));
        var firstGeneration = graph.FindComponent<GraphDiagram>().Instance.Exploration.Generation;
        // Only page one's entities are drawn, so the reader moves one of those.
        await Move(graph, A, 900, 40);

        graph.Find("button[data-graph-retry]").Click();

        graph.WaitForAssertion(() => Assert.Equal(new string?[] { null, "cursor-1", null, "cursor-1" }, api.Opens.Select(open => open.Cursor)));
        Assert.Equal(new HeldPoint(900, 40), graph.FindComponent<GraphDiagram>().Instance.Memory!.Held[A]);
        graph.WaitForAssertion(() =>
        {
            var held = FirstRenderAfter(context, canvas, firstGeneration).GetProperty("held").GetProperty(WorkspaceLinks.GraphNodeId(A));
            Assert.Equal(900, held.GetProperty("x").GetDouble());
            Assert.Equal(40, held.GetProperty("y").GetDouble());
        });
    }

    // The first render model sent for an exploration newer than the given generation.
    private static JsonElement FirstRenderAfter(BunitContext context, BunitJSModuleInterop canvas, long generation) =>
        Enumerable.Range(0, GraphTestContext.Invocations(context, canvas, "render").Length).Select(index => Model(context, canvas, index))
            .First(model => model.GetProperty("generation").GetInt64() > generation);

    [Fact]
    public async Task ANoteSavedOnAFollowedNodeKeepsThatFocusAndOffersTheSavedNote()
    {
        var api = new ArrangementHandler(_ => Json(PageOne()), _ => Json(PageTwo()), Traverse) { CanManage = true };
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupDiagram(context);
        var graph = RenderArrangement(context);
        graph.WaitForAssertion(() => Assert.Equal(new[] { Hub, A, B, C }, graph.FindComponent<GraphDiagram>().Instance.Exploration.Arrival));
        graph.WaitForAssertion(() => Assert.DoesNotContain("Loading the arrangement…", graph.Markup));

        await Follow(graph, A);
        graph.WaitForElement("button[data-graph-inspect-focus]").Click();
        graph.WaitForElement("button[data-graph-editor='add-note']").Click();
        graph.WaitForElement("form textarea").Change("Check the hand-off.");
        graph.Find("form").Submit();

        graph.WaitForElement("button[data-graph-saved-record]");
        Assert.Equal(A, Assert.Single(api.Notes).Target);
        Assert.StartsWith("A ·", graph.Find("h1").TextContent);
        Assert.Equal(2, api.Opens.Count);
    }

    [Fact]
    public async Task ReloadAtTheArrangementsFocusOpensItAgainAndKeepsTheReadersMoves()
    {
        var api = new ArrangementHandler(_ => Json(PageOne()), _ => Json(PageTwo()), StaleAtTheHub);
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupDiagram(context);
        var graph = RenderArrangement(context);
        graph.WaitForAssertion(() => Assert.Equal("These graph results have changed.", Status(graph)));
        await Move(graph, B, 900, 40);

        Button(graph, "Reload").Click();

        graph.WaitForAssertion(() => Assert.Equal(new string?[] { null, "cursor-1", null, "cursor-1" }, api.Opens.Select(open => open.Cursor)));
        graph.WaitForAssertion(() => Assert.Equal(4, graph.FindComponent<GraphDiagram>().Instance.Exploration.Arrival.Count));
        var memory = graph.FindComponent<GraphDiagram>().Instance.Memory!;
        Assert.Equal(new HeldPoint(900, 40), memory.Held[B]);
        Assert.Equal(new HeldPoint(10, 0), memory.Held[A]);
    }

    [Fact]
    public async Task OpeningThroughTheLinkAgainAfterAnotherGraphReplacesTheReadersMoves()
    {
        var api = new ArrangementHandler(_ => Json(PageOne()), _ => Json(PageTwo()), Traverse);
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupDiagram(context);
        var graph = RenderArrangement(context);
        graph.WaitForAssertion(() => Assert.DoesNotContain("Loading the arrangement…", graph.Markup));
        graph.WaitForAssertion(() => Assert.Equal(4, graph.FindComponent<GraphDiagram>().Instance.Exploration.Arrival.Count));
        await Move(graph, B, 900, 40);

        graph.Render(args => args.Add(component => component.Key, WorkspaceLinks.Encode(C)));
        graph.WaitForAssertion(() => Assert.StartsWith("C ·", graph.Find("h1").TextContent));
        graph.Render(args => args.Add(component => component.Id, ArrangementId));

        graph.WaitForAssertion(() => Assert.Equal(4, api.Opens.Count));
        graph.WaitForAssertion(() => Assert.Equal(new HeldPoint(20, 0), graph.FindComponent<GraphDiagram>().Instance.Memory!.Held[B]));
    }

    // ---- Task 13: save, save as, rename, delete and copy link ----

    private static readonly Guid SavedId = Guid.Parse("6a1c2b3d-4e5f-4a7b-8c9d-0e1f2a3b4c5d");
    private static readonly ArrangementViewport CapturedView = new(5, 6, 0.8);

    [Fact]
    public async Task SaveAsPostsEveryDrawnPositionWithHeldOnesWinningAndTheCapturedView()
    {
        var api = new ArrangementHandler(_ => Json(PageOne()), _ => Json(PageTwo()), TraverseHub);
        using var context = GraphTestContext.Create(api);
        var canvas = GraphTestContext.SetupDiagram(context);
        FakeDrawing(canvas, (Hub, 1, 1), (A, 2, 2), (B, 3, 3));
        var graph = context.Render<GraphExplorer>(args => args.Add(component => component.Key, WorkspaceLinks.Encode(Hub)));
        graph.WaitForAssertion(() => Assert.Equal(3, graph.FindComponent<GraphDiagram>().Instance.Exploration.Nodes.Count));
        graph.WaitForAssertion(() => Assert.NotEmpty(GraphTestContext.Invocations(context, canvas, "render")));
        await Move(graph, A, 500, 60);
        // Nothing is open yet, so there is nothing to save over, rename, delete or link to.
        Assert.Empty(graph.FindAll("button[data-arrangement-save]"));
        Assert.Empty(graph.FindAll("button[data-arrangement-copy-link]"));

        Button(graph, "Save as").Click();
        graph.WaitForAssertion(() => Assert.Contains(GraphTestContext.Invocations(context), call => call.Identifier == "graphExplorer.showDialog"));
        graph.Find("dialog[data-arrangement-name-dialog] input").Change("My view");
        graph.Find("dialog[data-arrangement-name-dialog] form").Submit();

        graph.WaitForAssertion(() => Assert.Single(api.Drafts));
        var draft = api.Drafts.Single();
        Assert.Equal("My view", draft.Name);
        Assert.Equal("personal", draft.Scope);
        Assert.Equal(Hub, draft.Focus);
        Assert.Equal("both", draft.Direction);
        Assert.Equal(CapturedView, draft.Viewport);
        Assert.False(draft.ReplaceExisting);
        // Every drawn node, at its model position unless the reader holds it somewhere else.
        Assert.Equal(3, draft.Positions.Count);
        Assert.Equal(new HeldPosition(Hub, 1, 1), draft.Positions.Single(position => position.Key == Hub));
        Assert.Equal(new HeldPosition(A, 500, 60), draft.Positions.Single(position => position.Key == A));
        Assert.Equal(new HeldPosition(B, 3, 3), draft.Positions.Single(position => position.Key == B));

        // B8: the new arrangement becomes the open one, with every entity it holds held, and its link can be copied.
        graph.WaitForElement("button[data-arrangement-copy-link]");
        Assert.Equal($"/api/arrangements/{SavedId:D}", Assert.Single(api.Fetches));
        Assert.Equal(3, graph.FindComponent<GraphDiagram>().Instance.Memory!.Held.Count);
        Assert.Equal(new HeldPoint(1, 1), graph.FindComponent<GraphDiagram>().Instance.Memory!.Held[Hub]);
        Button(graph, "Copy link").Click();
        graph.WaitForAssertion(() => Assert.Equal(Link(context, SavedId),
            Assert.Single(GraphTestContext.Invocations(context, "graphExplorer.copyText")).Arguments[0]));
        graph.WaitForAssertion(() => Assert.Contains(GraphTestContext.Invocations(context), call => call.Identifier == "graphExplorer.closeDialog"));
    }

    [Fact]
    public void SaveSendsTheOpenVersionThenTheVersionItSaved()
    {
        var api = new ArrangementHandler(_ => Json(PageOne()), _ => Json(PageTwo()), Traverse);
        using var context = GraphTestContext.Create(api);
        var canvas = GraphTestContext.SetupDiagram(context);
        FakeDrawing(canvas, (Hub, 1, 1), (A, 2, 2), (B, 3, 3), (C, 4, 4));
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);

        Button(graph, "Save").Click();

        graph.WaitForAssertion(() => Assert.Single(api.Saves));
        var (path, changes) = api.Saves.Single();
        Assert.Equal($"/api/arrangements/{ArrangementId:D}", path);
        Assert.Equal(1, changes.ExpectedVersion);
        Assert.Equal(Hub, changes.Focus);
        Assert.Equal("outgoing", changes.Direction);
        Assert.Equal(CapturedView, changes.Viewport);
        // The opened arrangement holds every saved entity, so its held positions win over the model's.
        Assert.Equal(Record.Positions.OrderBy(position => position.X), changes.Positions.OrderBy(position => position.X));

        graph.WaitForAssertion(() => Assert.Equal("Saved “Ordering view”.", ArrangementStatus(graph)));
        Button(graph, "Save").Click();
        graph.WaitForAssertion(() => Assert.Equal(2, api.Saves.Count));
        Assert.Equal(2, api.Saves.Last().Changes.ExpectedVersion);
        Assert.Empty(api.Drafts);
        Assert.Empty(Navigation(context).History);
    }

    [Fact]
    public void AReaderWhoCannotChangeTheArrangementIsOfferedOnlySaveAsAndCopyLink()
    {
        var readOnly = Record with { CanChange = false };
        var api = new ArrangementHandler(_ => Json(PageOne(record: readOnly)), _ => Json(PageTwo()), Traverse);
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupDiagram(context);

        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);

        Assert.NotNull(Button(graph, "Save as"));
        Assert.NotNull(Button(graph, "Copy link"));
        var offered = graph.FindAll("button").Select(button => button.TextContent.Trim()).ToArray();
        Assert.DoesNotContain("Save", offered);
        Assert.DoesNotContain("Rename", offered);
        Assert.DoesNotContain("Delete", offered);
    }

    [Fact]
    public void ANameClashOffersPickAnotherNameOrReplace()
    {
        var api = new ArrangementHandler(_ => Json(PageOne()), _ => Json(PageTwo()), Traverse)
        {
            Create = draft => draft.Name == "Ordering view" ? Problem(HttpStatusCode.Conflict, "arrangementNameTaken") : Created()
        };
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), (Hub, 1, 1));
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);

        SaveAs(graph, "Ordering view");

        graph.WaitForElement("button[data-arrangement-replace]");
        Assert.Equal("Replace", graph.Find("button[data-arrangement-replace]").TextContent.Trim());
        Assert.Equal("Pick another name", graph.Find("button[data-arrangement-pick-another]").TextContent.Trim());
        Assert.Contains("You already have an arrangement called “Ordering view”.", graph.Find("[data-arrangement-dialog-status]").TextContent);

        graph.Find("button[data-arrangement-pick-another]").Click();

        graph.WaitForAssertion(() => Assert.Empty(graph.FindAll("button[data-arrangement-replace]")));
        graph.Find("dialog[data-arrangement-name-dialog] input").Change("Ordering view, by warehouse");
        graph.Find("dialog[data-arrangement-name-dialog] form").Submit();
        graph.WaitForAssertion(() => Assert.Equal("Saved “Ordering view, by warehouse”.", ArrangementStatus(graph)));
        Assert.Equal(new[] { "Ordering view", "Ordering view, by warehouse" }, api.Drafts.Select(draft => draft.Name));
        Assert.All(api.Drafts, draft => Assert.False(draft.ReplaceExisting));
    }

    [Fact]
    public void ReplaceSendsTheSameDraftAgainWithReplaceExisting()
    {
        var api = new ArrangementHandler(_ => Json(PageOne()), _ => Json(PageTwo()), Traverse)
        {
            Create = draft => draft.ReplaceExisting ? Created() : Problem(HttpStatusCode.Conflict, "arrangementNameTaken")
        };
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), (Hub, 1, 1), (A, 2, 2));
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);

        SaveAs(graph, "Ordering view");
        graph.WaitForElement("button[data-arrangement-replace]").Click();

        graph.WaitForAssertion(() => Assert.Equal(2, api.Drafts.Count));
        var (first, second) = (api.Drafts.First(), api.Drafts.Last());
        Assert.True(second.ReplaceExisting);
        Assert.Equal(first with { ReplaceExisting = true }, second with { Positions = first.Positions });
        Assert.Equal(first.Positions, second.Positions);
        graph.WaitForAssertion(() => Assert.Equal("Saved “Ordering view”.", ArrangementStatus(graph)));
        Assert.Empty(graph.FindAll("button[data-arrangement-replace]"));
    }

    [Fact]
    public void DeletingKeepsTheViewAsItIsAndNoArrangementStaysOpen()
    {
        var api = new ArrangementHandler(_ => Json(PageOne()), _ => Json(PageTwo()), Traverse);
        using var context = GraphTestContext.Create(api);
        var canvas = GraphTestContext.SetupDiagram(context);
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);
        var exploration = graph.FindComponent<GraphDiagram>().Instance.Exploration;

        Button(graph, "Delete").Click();
        graph.WaitForElement("button[data-arrangement-confirm-delete]").Click();

        graph.WaitForAssertion(() => Assert.Equal("Deleted “Ordering view”.", ArrangementStatus(graph)));
        var (path, request) = Assert.Single(api.Deletes);
        Assert.Equal($"/api/arrangements/{ArrangementId:D}/delete", path);
        Assert.Equal(1, request.ExpectedVersion);
        // B10: the drawn graph stays exactly as it was, with no new exploration or open request.
        Assert.Same(exploration, graph.FindComponent<GraphDiagram>().Instance.Exploration);
        Assert.Equal(new[] { Hub, A, B, C }, exploration.Arrival);
        Assert.All(Enumerable.Range(0, GraphTestContext.Invocations(context, canvas, "render").Length),
            index => Assert.Equal(exploration.Generation, Model(context, canvas, index).GetProperty("generation").GetInt64()));
        Assert.Equal(2, api.Opens.Count);
        Assert.NotEmpty(graph.FindAll("[data-graph-diagram]"));
        var offered = graph.FindAll("button").Select(button => button.TextContent.Trim()).ToArray();
        Assert.Contains("Save as", offered);
        Assert.DoesNotContain("Copy link", offered);
        Assert.DoesNotContain("Rename", offered);
        Assert.DoesNotContain("Delete", offered);
        Assert.DoesNotContain("Save", offered);
    }

    [Fact]
    public void CopyLinkWritesTheArrangementsAddressAndSaysSo()
    {
        var api = new ArrangementHandler(_ => Json(PageOne()), _ => Json(PageTwo()), Traverse);
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupDiagram(context);
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);

        Button(graph, "Copy link").Click();

        graph.WaitForAssertion(() => Assert.Equal("Link copied", ArrangementStatus(graph)));
        var copy = Assert.Single(GraphTestContext.Invocations(context, "graphExplorer.copyText"));
        Assert.Equal(Link(context, ArrangementId), copy.Arguments[0]);
        Assert.EndsWith($"/graph/arrangement/{ArrangementId:D}", (string)copy.Arguments[0]!);
    }

    [Fact]
    public void SaveAndRenameResultsAreAnnouncedPolitely()
    {
        var api = new ArrangementHandler(_ => Json(PageOne()), _ => Json(PageTwo()), Traverse);
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), (Hub, 1, 1));
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);
        var status = graph.Find("[data-arrangement-status]");
        Assert.Equal("status", status.GetAttribute("role"));
        Assert.Equal("polite", status.GetAttribute("aria-live"));

        Button(graph, "Save").Click();
        graph.WaitForAssertion(() => Assert.Equal("Saved “Ordering view”.", ArrangementStatus(graph)));

        Button(graph, "Rename").Click();
        var input = graph.WaitForElement("dialog[data-arrangement-name-dialog] input");
        Assert.Equal("Ordering view", input.GetAttribute("value"));
        input.Change("Hand-offs");
        graph.Find("dialog[data-arrangement-name-dialog] form").Submit();

        graph.WaitForAssertion(() => Assert.Equal("Renamed to “Hand-offs”.", ArrangementStatus(graph)));
        var (path, rename) = Assert.Single(api.Renames);
        Assert.Equal($"/api/arrangements/{ArrangementId:D}/rename", path);
        Assert.Equal(new RenameArrangementRequest(2, "Hand-offs"), rename);
        Assert.Equal("polite", graph.Find("[data-arrangement-status]").GetAttribute("aria-live"));
    }

    [Fact]
    public void ARefusedSaveSaysToUseSaveAsAndKeepsTheViewAndHeldPositions()
    {
        var api = new ArrangementHandler(_ => Json(PageOne()), _ => Json(PageTwo()), Traverse)
        {
            Save = _ => Problem(HttpStatusCode.Forbidden, "arrangementNotAllowed")
        };
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), (Hub, 1, 1));
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);
        var exploration = graph.FindComponent<GraphDiagram>().Instance.Exploration;

        Button(graph, "Save").Click();

        graph.WaitForAssertion(() => Assert.Equal(NotAllowed, ArrangementStatus(graph)));
        Assert.Same(exploration, graph.FindComponent<GraphDiagram>().Instance.Exploration);
        Assert.NotNull(Button(graph, "Copy link"));
        Assert.Equal(new HeldPoint(10, 0), graph.FindComponent<GraphDiagram>().Instance.Memory!.Held[A]);
    }

    // ---- Task 13 fix round 1: focus after the dialogs (Q5), late results (R19, B8) and the address (R19) ----

    [Fact]
    public void FocusGoesBackToTheOpenerAfterSaveAsRenameAndCancelAndToSaveAsAfterADelete()
    {
        var api = new ArrangementHandler(_ => Json(PageOne()), _ => Json(PageTwo()), Traverse);
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), (Hub, 1, 1));
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);

        SaveAs(graph, "Second view");
        graph.WaitForAssertion(() => Assert.Equal("Saved “Second view”.", ArrangementStatus(graph)));
        AssertFocusedLast(context, graph, "button[data-arrangement-save-as]");

        Button(graph, "Rename").Click();
        graph.WaitForElement("dialog[data-arrangement-name-dialog] input").Change("Third view");
        graph.Find("dialog[data-arrangement-name-dialog] form").Submit();
        graph.WaitForAssertion(() => Assert.Equal("Renamed to “Third view”.", ArrangementStatus(graph)));
        AssertFocusedLast(context, graph, "button[data-arrangement-rename]");

        Button(graph, "Delete").Click();
        graph.WaitForElement("dialog[data-arrangement-delete-dialog] button[data-arrangement-cancel]").Click();
        AssertFocusedLast(context, graph, "button[data-arrangement-delete]");
        graph.WaitForAssertion(() => Assert.Empty(graph.FindAll("button[data-arrangement-confirm-delete]")));

        Button(graph, "Delete").Click();
        graph.WaitForElement("button[data-arrangement-confirm-delete]").Click();
        graph.WaitForAssertion(() => Assert.Equal("Deleted “Third view”.", ArrangementStatus(graph)));
        // The Delete button has gone with the arrangement, so focus lands on Save as rather than the page.
        AssertFocusedLast(context, graph, "button[data-arrangement-save-as]");
    }

    [Fact]
    public void FocusGoesBackToSaveAsAfterReplace()
    {
        var api = new ArrangementHandler(_ => Json(PageOne()), _ => Json(PageTwo()), Traverse)
        {
            Create = draft => draft.ReplaceExisting ? Created() : Problem(HttpStatusCode.Conflict, "arrangementNameTaken")
        };
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), (Hub, 1, 1));
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);

        SaveAs(graph, "Ordering view");
        // The submit button that had focus gives way to the clash's choices, so focus moves to the first of them.
        graph.WaitForElement("button[data-arrangement-pick-another]");
        AssertFocusedLast(context, graph, "button[data-arrangement-pick-another]");
        graph.Find("button[data-arrangement-replace]").Click();

        graph.WaitForAssertion(() => Assert.Equal("Saved “Ordering view”.", ArrangementStatus(graph)));
        AssertFocusedLast(context, graph, "button[data-arrangement-save-as]");
    }

    [Fact]
    public void EscapeClosingADialogResetsItsState()
    {
        var api = new ArrangementHandler(_ => Json(PageOne()), _ => Json(PageTwo()), Traverse)
        {
            Create = _ => Problem(HttpStatusCode.Conflict, "arrangementNameTaken")
        };
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), (Hub, 1, 1));
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);
        SaveAs(graph, "Ordering view");
        graph.WaitForElement("button[data-arrangement-replace]");

        // The browser closes a modal dialog on Escape and reports it with a close event.
        graph.Find("dialog[data-arrangement-name-dialog]").TriggerEvent("onclose", EventArgs.Empty);

        graph.WaitForAssertion(() => Assert.Empty(graph.Find("dialog[data-arrangement-name-dialog]").Children));
        AssertFocusedLast(context, graph, "button[data-arrangement-save-as]");
        Button(graph, "Save as").Click();
        var input = graph.WaitForElement("dialog[data-arrangement-name-dialog] input");
        Assert.True(string.IsNullOrEmpty(input.GetAttribute("value")));
        Assert.Empty(graph.FindAll("button[data-arrangement-replace]"));
        Assert.Equal("", graph.Find("[data-arrangement-dialog-status]").TextContent.Trim());
        Assert.Single(api.Drafts);
    }

    [Fact]
    public void ASaveThatFailsAfterItsDialogClosedIsStillReported()
    {
        var answer = new ManualResetEventSlim();
        var api = new ArrangementHandler(_ => Json(PageOne()), _ => Json(PageTwo()), Traverse)
        {
            Create = _ => { answer.Wait(TimeSpan.FromSeconds(10)); return Problem(HttpStatusCode.Conflict, "arrangementNameTaken"); }
        };
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), (Hub, 1, 1));
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);

        SaveAs(graph, "Ordering view");
        Assert.True(SpinWait.SpinUntil(() => api.Drafts.Count == 1, TimeSpan.FromSeconds(5)));
        // While the request runs, Escape is refused and no opener is disabled, so focus always has somewhere to return.
        graph.WaitForAssertion(() => Assert.Equal("true", graph.Find("dialog[data-arrangement-name-dialog]").GetAttribute("data-arrangement-busy")));
        Assert.All(graph.FindAll("[data-arrangement-controls] button"), button => Assert.False(button.HasAttribute("disabled")));
        graph.Find("dialog[data-arrangement-name-dialog]").TriggerEvent("onclose", EventArgs.Empty);
        answer.Set();

        graph.WaitForAssertion(() => Assert.Equal(
            "“Ordering view” was not saved: you already have an arrangement with that name. Choose Save as to pick another name.",
            ArrangementStatus(graph)));
        Assert.Empty(graph.FindAll("button[data-arrangement-replace]"));
    }

    [Fact]
    public async Task SaveAsOnAGraphPutsTheSavedArrangementInTheAddressAndKeepsTheView()
    {
        var api = new ArrangementHandler(_ => Json(PageOne()), _ => Json(PageTwo()), TraverseHub);
        using var context = GraphTestContext.Create(api);
        var canvas = GraphTestContext.SetupDiagram(context);
        FakeDrawing(canvas, (Hub, 1, 1), (A, 2, 2), (B, 3, 3));
        var graph = context.Render<GraphExplorer>(args => args.Add(component => component.Key, WorkspaceLinks.Encode(Hub)));
        graph.WaitForAssertion(() => Assert.Equal(3, graph.FindComponent<GraphDiagram>().Instance.Exploration.Nodes.Count));
        graph.WaitForAssertion(() => Assert.NotEmpty(GraphTestContext.Invocations(context, canvas, "render")));
        await Move(graph, A, 500, 60);

        SaveAs(graph, "My view");
        graph.WaitForAssertion(() => Assert.Equal("Saved “My view”.", ArrangementStatus(graph)));

        AssertAddressReplacedWithoutReopening(context, graph, api, opens: 0);
    }

    [Fact]
    public void SaveAsOnAnArrangementPutsTheNewArrangementInTheAddressAndKeepsTheView()
    {
        var api = new ArrangementHandler(_ => Json(PageOne()), _ => Json(PageTwo()), Traverse);
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), (Hub, 1, 1), (A, 2, 2), (B, 3, 3), (C, 4, 4));
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);

        SaveAs(graph, "My view");
        graph.WaitForAssertion(() => Assert.Equal("Saved “My view”.", ArrangementStatus(graph)));

        AssertAddressReplacedWithoutReopening(context, graph, api, opens: 2);
    }

    // The address names the saved arrangement and replaces the old history entry. When the router then arrives at it,
    // the explorer keeps its view, its held positions and the open arrangement instead of opening it again.
    private static void AssertAddressReplacedWithoutReopening(BunitContext context, IRenderedComponent<GraphExplorer> graph,
        ArrangementHandler api, int opens)
    {
        var navigation = Navigation(context);
        Assert.Equal(Link(context, SavedId), navigation.Uri);
        Assert.True(Assert.Single(navigation.History).Options.ReplaceHistoryEntry);
        var diagram = graph.FindComponent<GraphDiagram>().Instance;
        var exploration = diagram.Exploration;
        var held = diagram.Memory!.Held.ToDictionary();
        var revision = diagram.Memory.Revision;
        var traversals = api.Requests.Count;

        graph.Render(args => args.Add(component => component.Id, SavedId));

        Assert.Equal(opens, api.Opens.Count);
        Assert.Equal(traversals, api.Requests.Count);
        Assert.Same(exploration, graph.FindComponent<GraphDiagram>().Instance.Exploration);
        Assert.Equal(revision, diagram.Memory.Revision);
        Assert.Equal(held, diagram.Memory.Held.ToDictionary());
        Button(graph, "Copy link").Click();
        graph.WaitForAssertion(() => Assert.Equal(Link(context, SavedId),
            GraphTestContext.Invocations(context, "graphExplorer.copyText").Last().Arguments[0]));
        Assert.NotEmpty(graph.FindAll("button[data-arrangement-save]"));
    }

    // ---- Whole-increment review: unfinished paging (B9), late results, R24 and the address after a delete ----

    [Fact]
    public void AStaleLaterPageWithholdsSaveUntilReloadFinishesOpeningTheArrangement()           // B9
    {
        var api = new ArrangementHandler(_ => Json(PageOne()), StaleOnce(), Traverse);
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), (Hub, 1, 1), (A, 2, 2), (B, 3, 3), (C, 4, 4));
        var graph = RenderArrangement(context);
        graph.WaitForAssertion(() => Assert.Equal("These graph results have changed.", Status(graph)));

        AssertSaveWithheld(graph, "Reload to finish opening the arrangement before saving.");

        Button(graph, "Reload").Click();
        WaitUntilOpened(graph);
        AssertSaveOffered(graph);
        Button(graph, "Save").Click();
        graph.WaitForAssertion(() => Assert.Single(api.Saves));
        Assert.Equal(4, api.Saves.Single().Changes.Positions.Count);
    }

    [Fact]
    public void AFailedLaterPageWithholdsSaveUntilRetryFinishesOpeningTheArrangement()           // B9
    {
        var failures = 0;
        var api = new ArrangementHandler(_ => Json(PageOne()),
            _ => Interlocked.Increment(ref failures) == 1 ? Problem(HttpStatusCode.ServiceUnavailable, "unavailable") : Json(PageTwo()),
            Traverse);
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), (Hub, 1, 1), (A, 2, 2));
        var graph = RenderArrangement(context);
        graph.WaitForAssertion(() => Assert.Contains("Could not load the arrangement.", graph.Markup));

        AssertSaveWithheld(graph, "Retry to finish opening the arrangement before saving.");

        graph.Find("button[data-graph-retry]").Click();
        WaitUntilOpened(graph);
        AssertSaveOffered(graph);
    }

    [Fact]
    public void AFailedDirectionChangeOnAnUnfinishedArrangementOffersReloadToFinishOpeningIt()   // B9, #353
    {
        var failures = 0;
        var api = new ArrangementHandler(_ => Json(PageOne()),
            _ => Interlocked.Increment(ref failures) == 1 ? Problem(HttpStatusCode.ServiceUnavailable, "unavailable") : Json(PageTwo()),
            (request, token) => request.Direction == "incoming"
                ? Task.FromResult(Problem(HttpStatusCode.ServiceUnavailable, "unavailable"))
                : Traverse(request, token));
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), (Hub, 1, 1), (A, 2, 2));
        var graph = RenderArrangement(context);
        AssertSaveWithheld(graph, "Retry to finish opening the arrangement before saving.");

        graph.Find("select[aria-label=Direction]").Change("incoming");

        // The Retry on offer now retries the direction change, so the status names Reload, which is offered with it.
        graph.WaitForAssertion(() => Assert.Contains("Return to current view", Offered(graph)));
        AssertSaveWithheld(graph, "Reload to finish opening the arrangement before saving.");
        Button(graph, "Return to current view").Click();
        AssertSaveWithheld(graph, "Reload to finish opening the arrangement before saving.");

        Button(graph, "Reload").Click();
        WaitUntilOpened(graph);
        AssertSaveOffered(graph);
    }

    [Fact]
    public async Task BackAfterALaterPageFailsKeepsRetrySoTheArrangementCanStillFinishOpening()  // B9
    {
        var lastPage = new ManualResetEventSlim();
        var failures = 0;
        var api = new ArrangementHandler(_ => Json(PageOne()), _ =>
        {
            if (Interlocked.Increment(ref failures) > 1) return Json(PageTwo());
            lastPage.Wait(TimeSpan.FromSeconds(10));
            return Problem(HttpStatusCode.ServiceUnavailable, "unavailable");
        }, Traverse);
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), (Hub, 1, 1), (A, 2, 2));
        var graph = RenderArrangement(context);
        Assert.True(SpinWait.SpinUntil(() => api.Opens.Count == 2, TimeSpan.FromSeconds(5)));
        await Follow(graph, A);
        graph.WaitForAssertion(() => Assert.StartsWith("A ·", graph.Find("h1").TextContent));
        lastPage.Set();
        graph.WaitForElement("button[data-graph-retry]");

        Button(graph, "Back").Click();

        graph.WaitForAssertion(() => Assert.StartsWith("Hub ·", graph.Find("h1").TextContent));
        Assert.NotNull(graph.Find("button[data-graph-retry]"));
        AssertSaveWithheld(graph, "Retry to finish opening the arrangement before saving.");
        graph.Find("button[data-graph-retry]").Click();
        WaitUntilOpened(graph);
        AssertSaveOffered(graph);
        Assert.Equal(new string?[] { null, "cursor-1", null, "cursor-1" }, api.Opens.Select(open => open.Cursor));
    }

    [Fact]
    public void ASaveAsThatFinishesAfterTheRouteChangedOpensNothingAndLeavesTheAddress()
    {
        var answer = new ManualResetEventSlim();
        var api = new ArrangementHandler(_ => Json(PageOne()), _ => Json(PageTwo()), Traverse)
        {
            Create = _ => { answer.Wait(TimeSpan.FromSeconds(10)); return Created(); }
        };
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), (Hub, 1, 1), (A, 2, 2));
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);
        SaveAs(graph, "Late view");
        Assert.True(SpinWait.SpinUntil(() => api.Drafts.Count == 1, TimeSpan.FromSeconds(5)));

        graph.Render(args => args.Add(component => component.Key, WorkspaceLinks.Encode(C)));
        graph.WaitForAssertion(() => Assert.StartsWith("C ·", graph.Find("h1").TextContent));
        var diagram = graph.FindComponent<GraphDiagram>().Instance;
        var held = diagram.Memory!.Held.ToDictionary();
        var revision = diagram.Memory.Revision;
        answer.Set();

        graph.WaitForAssertion(() => Assert.Equal("Saved “Late view”.", ArrangementStatus(graph)));
        Assert.Empty(Navigation(context).History);
        Assert.Empty(api.Fetches);
        Assert.Equal(revision, diagram.Memory.Revision);
        Assert.Equal(held, diagram.Memory.Held.ToDictionary());
        Assert.Null(graph.FindComponent<ArrangementControls>().Instance.Open);
        Assert.Empty(graph.FindAll("button[data-arrangement-copy-link]"));
    }

    [Fact]
    public void ASaveAsThatFinishesAfterTheReaderLeftTheExplorerChangesNothing()
    {
        var answer = new ManualResetEventSlim();
        var responded = new ManualResetEventSlim();
        var api = new ArrangementHandler(_ => Json(PageOne()), _ => Json(PageTwo()), Traverse)
        {
            Create = _ => { answer.Wait(TimeSpan.FromSeconds(10)); responded.Set(); return Created(); }
        };
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), (Hub, 1, 1), (A, 2, 2));
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);
        var memory = graph.FindComponent<GraphDiagram>().Instance.Memory!;
        var held = memory.Held.ToDictionary();
        Assert.NotEmpty(held);
        SaveAs(graph, "Late view");
        Assert.True(SpinWait.SpinUntil(() => api.Drafts.Count == 1, TimeSpan.FromSeconds(5)));

        context.Renderer.DisposeComponents();
        answer.Set();

        Assert.True(responded.Wait(TimeSpan.FromSeconds(5)));
        // Nothing should follow the answer, so give a late continuation the chance to run before looking.
        SpinWait.SpinUntil(() => api.Fetches.Count > 0 || Navigation(context).History.Count > 0, TimeSpan.FromMilliseconds(500));
        Assert.Empty(Navigation(context).History);
        Assert.Empty(api.Fetches);
        Assert.Equal(held, memory.Held.ToDictionary());
    }

    [Fact]
    public async Task AnArrangementDeletedElsewhereWhileOpenKeepsTheViewOnReload()                // R24
    {
        var opens = 0;
        var hubReads = 0;
        var api = new ArrangementHandler(
            _ => Interlocked.Increment(ref opens) == 1 ? Json(PageOne()) : Problem(HttpStatusCode.NotFound, "arrangementNotFound"),
            _ => Json(PageTwo()),
            (request, token) => request.Start == Hub && Interlocked.Increment(ref hubReads) == 1
                ? Task.FromResult(Problem(HttpStatusCode.Conflict, "staleCursor"))
                : Traverse(request, token));
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupDiagram(context);
        var graph = RenderArrangement(context);
        graph.WaitForAssertion(() => Assert.Equal("These graph results have changed.", Status(graph)));
        await Move(graph, B, 900, 40);

        Button(graph, "Reload").Click();

        graph.WaitForAssertion(() => Assert.Equal("This arrangement was deleted. Your view is kept.",
            graph.Find("[data-graph-arrangement-notice]").TextContent.Trim()));
        var notice = graph.Find("[data-graph-arrangement-notice]");
        Assert.Equal("status", notice.GetAttribute("role"));
        Assert.Equal("polite", notice.GetAttribute("aria-live"));
        graph.WaitForAssertion(() => Assert.Contains(api.Requests, request => request == new TraversalRequest(Hub, "outgoing", 1, false) &&
            hubReads >= 2));
        Assert.DoesNotContain("no longer exists", graph.Markup);
        Assert.DoesNotContain("Could not load", graph.Markup);
        Assert.NotEmpty(graph.FindAll("[data-graph-diagram]"));
        Assert.StartsWith("Hub ·", graph.Find("h1").TextContent);
        Assert.Equal(new HeldPoint(900, 40), graph.FindComponent<GraphDiagram>().Instance.Memory!.Held[B]);
        Assert.Null(graph.FindComponent<ArrangementControls>().Instance.Open);
        Assert.Empty(graph.FindAll("button[data-arrangement-copy-link]"));
        Assert.Equal(3, api.Opens.Count);
    }

    [Fact]
    public async Task AnArrangementDeletedBeforeItsLinkFinishesOpeningClearsTheViewAndItsHistory()  // B12, R24
    {
        var lastPage = new ManualResetEventSlim();
        var api = new ArrangementHandler(_ => Json(PageOne()), _ =>
        {
            lastPage.Wait(TimeSpan.FromSeconds(10));
            return Problem(HttpStatusCode.NotFound, "arrangementNotFound");
        }, Traverse);
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupDiagram(context);
        var graph = RenderArrangement(context);
        Assert.True(SpinWait.SpinUntil(() => api.Opens.Count == 2, TimeSpan.FromSeconds(5)));
        await Follow(graph, A);
        graph.WaitForAssertion(() => Assert.Contains(graph.FindAll("button"), button => button.TextContent.Trim() == "Back"));

        lastPage.Set();

        graph.WaitForAssertion(() => Assert.Contains("This arrangement no longer exists.", graph.Markup));
        Assert.Empty(graph.FindAll("[data-graph-diagram]"));
        Assert.DoesNotContain(graph.FindAll("button"), button => button.TextContent.Trim() == "Back");
        Assert.Equal("", graph.Find("[data-graph-arrangement-notice]").TextContent.Trim());
    }

    [Fact]
    public void DeletingPutsTheGraphOnScreenInTheAddressAndKeepsTheView()                         // B10
    {
        var api = new ArrangementHandler(_ => Json(PageOne()), _ => Json(PageTwo()), Traverse);
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupDiagram(context);
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);
        var exploration = graph.FindComponent<GraphDiagram>().Instance.Exploration;

        Button(graph, "Delete").Click();
        graph.WaitForElement("button[data-arrangement-confirm-delete]").Click();
        graph.WaitForAssertion(() => Assert.Equal("Deleted “Ordering view”.", ArrangementStatus(graph)));

        var navigation = Navigation(context);
        Assert.Equal($"{navigation.BaseUri}{WorkspaceLinks.Graph(Hub)}?direction=outgoing", navigation.Uri);
        Assert.True(Assert.Single(navigation.History).Options.ReplaceHistoryEntry);
        // Arriving at that address keeps the view rather than opening the graph again. The direction comes from the query.
        var traversals = api.Requests.Count;
        graph.Render(args => args.Add(component => component.Key, WorkspaceLinks.Encode(Hub)));
        Assert.Equal("outgoing", graph.Instance.ResumeDirection);
        Assert.Same(exploration, graph.FindComponent<GraphDiagram>().Instance.Exploration);
        Assert.Equal(traversals, api.Requests.Count);
        Assert.Equal(2, api.Opens.Count);
        Assert.Contains("Deleted “Ordering view”.", ArrangementStatus(graph));
    }

    [Fact]
    public void ButtonsThatRefuseClicksWhileARequestRunsSayTheyAreUnavailableButKeepFocus()      // Q5
    {
        var answer = new ManualResetEventSlim();
        var api = new ArrangementHandler(_ => Json(PageOne()), _ => Json(PageTwo()), Traverse)
        {
            Create = draft =>
            {
                if (!draft.ReplaceExisting) return Problem(HttpStatusCode.Conflict, "arrangementNameTaken");
                answer.Wait(TimeSpan.FromSeconds(10));
                return Created();
            }
        };
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), (Hub, 1, 1));
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);
        Assert.All(graph.FindAll("[data-arrangement-controls] button"), button => Assert.False(button.HasAttribute("aria-disabled")));
        SaveAs(graph, "Ordering view");
        graph.WaitForElement("button[data-arrangement-replace]").Click();
        Assert.True(SpinWait.SpinUntil(() => api.Drafts.Count == 2, TimeSpan.FromSeconds(5)));

        graph.WaitForAssertion(() => Assert.Equal("true", graph.Find("button[data-arrangement-pick-another]").GetAttribute("aria-disabled")));
        foreach (var selector in new[] { "save", "save-as", "rename", "delete" })
        {
            var button = graph.Find($"button[data-arrangement-{selector}]");
            Assert.Equal("true", button.GetAttribute("aria-disabled"));
            Assert.False(button.HasAttribute("disabled"));
        }
        // Pick another name is refused while Replace runs, so the clash's choices stay as they are.
        graph.Find("button[data-arrangement-pick-another]").Click();
        Assert.NotNull(graph.Find("button[data-arrangement-replace]"));
        answer.Set();

        graph.WaitForAssertion(() => Assert.Equal("Saved “Ordering view”.", ArrangementStatus(graph)));
        graph.WaitForAssertion(() =>
            Assert.All(graph.FindAll("[data-arrangement-controls] button"), button => Assert.False(button.HasAttribute("aria-disabled"))));
    }

    // ---- Task 17 (B16-B19, Q5): share and default controls, refusals and the parked R32 items ----

    private const string NotAllowed = "You can't change this arrangement. Use Save as to keep your own copy.";
    private static readonly ArrangementRecord SharedRecord = Record with { Scope = "shared" };
    private static readonly ArrangementRecord DefaultRecord = SharedRecord with { IsDefault = true };
    private static readonly string[] ManagerControls = ["Save as shared", "Mark as default", "Clear default"];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AReaderIsOfferedNoneOfTheManagerControls(bool isDefault)                         // B19
    {
        var record = (isDefault ? DefaultRecord : SharedRecord) with { CanChange = false };
        var api = new ArrangementHandler(_ => Json(PageOne(record: record)), _ => Json(PageTwo()), Traverse);
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), (Hub, 1, 1));
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);

        Assert.NotNull(Button(graph, "Save as"));
        Assert.DoesNotContain(Offered(graph), ManagerControls.Contains);
    }

    [Fact]
    public void AManagerWithNothingOpenIsOfferedSaveAsSharedButNoDefaultMarking()               // B16
    {
        var api = new ArrangementHandler(_ => Json(PageOne()), _ => Json(PageTwo()), TraverseHub) { CanManage = true };
        using var context = GraphTestContext.Create(api);
        var canvas = GraphTestContext.SetupDiagram(context);
        FakeDrawing(canvas, (Hub, 1, 1), (A, 2, 2), (B, 3, 3));
        var graph = context.Render<GraphExplorer>(args => args.Add(component => component.Key, WorkspaceLinks.Encode(Hub)));
        graph.WaitForAssertion(() => Assert.NotEmpty(GraphTestContext.Invocations(context, canvas, "render")));

        Assert.NotNull(Button(graph, "Save as shared"));
        Assert.DoesNotContain("Mark as default", Offered(graph));
        Assert.DoesNotContain("Clear default", Offered(graph));
    }

    [Fact]
    public void AManagerIsNotOfferedDefaultMarkingOnTheirPersonalArrangement()                  // B18
    {
        var api = new ArrangementHandler(_ => Json(PageOne()), _ => Json(PageTwo()), Traverse) { CanManage = true };
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), (Hub, 1, 1));
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);

        Assert.NotNull(Button(graph, "Save as shared"));
        Assert.DoesNotContain("Mark as default", Offered(graph));
        Assert.DoesNotContain("Clear default", Offered(graph));
    }

    [Fact]
    public void SaveAsSharedPostsASharedDraftAndOpensTheNewSharedArrangement()                  // B16
    {
        var api = new ArrangementHandler(_ => Json(PageOne()), _ => Json(PageTwo()), Traverse) { CanManage = true };
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), (Hub, 1, 1), (A, 2, 2), (B, 3, 3), (C, 4, 4));
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);

        Button(graph, "Save as shared").Click();
        graph.WaitForElement("dialog[data-arrangement-name-dialog] input").Change("Team view");
        graph.Find("dialog[data-arrangement-name-dialog] form").Submit();

        graph.WaitForAssertion(() => Assert.Equal("Saved “Team view”.", ArrangementStatus(graph)));
        var draft = Assert.Single(api.Drafts);
        Assert.Equal("shared", draft.Scope);
        Assert.Equal("Team view", draft.Name);
        Assert.Equal(4, draft.Positions.Count);
        // The new shared arrangement is the open one, so a manager may mark it as the default.
        Assert.NotNull(Button(graph, "Mark as default"));
        AssertAddressReplacedWithoutReopening(context, graph, api, opens: 2);
        AssertFocusedLast(context, graph, "button[data-arrangement-save-as-shared]");
    }

    [Fact]
    public void ASharedNameClashOffersReplaceAndSendsTheSharedDraftAgain()                      // B16
    {
        var api = new ArrangementHandler(_ => Json(PageOne()), _ => Json(PageTwo()), Traverse)
        {
            CanManage = true,
            Create = draft => draft.ReplaceExisting ? Created() : Problem(HttpStatusCode.Conflict, "arrangementNameTaken")
        };
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), (Hub, 1, 1));
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);

        Button(graph, "Save as shared").Click();
        graph.WaitForElement("dialog[data-arrangement-name-dialog] input").Change("Team view");
        graph.Find("dialog[data-arrangement-name-dialog] form").Submit();
        graph.WaitForElement("button[data-arrangement-replace]");
        Assert.Contains("There is already a shared arrangement called “Team view”.", graph.Find("[data-arrangement-dialog-status]").TextContent);
        graph.Find("button[data-arrangement-replace]").Click();

        graph.WaitForAssertion(() => Assert.Equal("Saved “Team view”.", ArrangementStatus(graph)));
        Assert.Equal(new[] { ("shared", false), ("shared", true) }, api.Drafts.Select(draft => (draft.Scope, draft.ReplaceExisting)));
    }

    [Fact]
    public void MarkAsDefaultPostsTheOpenVersionAndTheToolbarOffersClearDefault()               // B18
    {
        var api = new ArrangementHandler(_ => Json(PageOne(record: SharedRecord)), _ => Json(PageTwo()), Traverse) { CanManage = true };
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), (Hub, 1, 1));
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);
        Assert.DoesNotContain("Clear default", Offered(graph));

        Button(graph, "Mark as default").Click();

        graph.WaitForAssertion(() => Assert.Equal("Marked “Ordering view” as the default for Hub · fixture/ecommerce.", ArrangementStatus(graph)));
        var (path, mark) = Assert.Single(api.Marks);
        Assert.Equal($"/api/arrangements/{ArrangementId:D}/default", path);
        Assert.Equal(new MarkDefaultRequest(1), mark);
        // R34: the toolbar shows what the server says after the mark, not what the page assumed.
        Assert.Contains($"/api/arrangements/{ArrangementId:D}", api.Fetches);
        Assert.NotNull(Button(graph, "Clear default"));
        Assert.DoesNotContain("Mark as default", Offered(graph));
        // The same button changes its action, so focus stays where the reader left it (Q5).
        Assert.Single(graph.FindAll("button[data-arrangement-default]"));
        // Marking does not change the version, so the next save still sends the opened one.
        Button(graph, "Save").Click();
        graph.WaitForAssertion(() => Assert.Single(api.Saves));
        Assert.Equal(1, api.Saves.Single().Changes.ExpectedVersion);
    }

    [Fact]
    public void ClearDefaultPostsTheFocusAndTheToolbarOffersMarkAsDefaultAgain()                // B18, R34
    {
        var api = new ArrangementHandler(_ => Json(PageOne(record: DefaultRecord)), _ => Json(PageTwo()), Traverse)
        {
            CanManage = true, ServerDefault = true
        };
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), (Hub, 1, 1));
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);
        Assert.DoesNotContain("Mark as default", Offered(graph));

        Button(graph, "Clear default").Click();

        graph.WaitForAssertion(() => Assert.Equal("“Ordering view” is no longer the default for Hub · fixture/ecommerce.", ArrangementStatus(graph)));
        // R34: the clear names the default the manager can see, so it cannot clear one marked since.
        Assert.Equal(new ClearDefaultRequest(Hub, ArrangementId), Assert.Single(api.Clears));
        Assert.Contains($"/api/arrangements/{ArrangementId:D}", api.Fetches);
        Assert.NotNull(Button(graph, "Mark as default"));
        Assert.DoesNotContain("Clear default", Offered(graph));
    }

    [Theory]
    [InlineData(false, "“Ordering view” is no longer the default for Hub · fixture/ecommerce.", "Mark as default")]
    [InlineData(true, "“Ordering view” is still the default for Hub · fixture/ecommerce.", "Clear default")]
    public void ClearDefaultOnAStalePageSaysWhatTheServerNowHolds(bool stillDefault, string said, string offered)  // B18, R34
    {
        // Another manager changed the default after this page opened, so the clear may have changed nothing. The answer
        // has no body either way, so the toolbar and the status follow a fresh read of the arrangement.
        var api = new ArrangementHandler(_ => Json(PageOne(record: DefaultRecord)), _ => Json(PageTwo()), Traverse)
        {
            CanManage = true,
            Fetch = () => Task.FromResult(Json(DefaultRecord with { IsDefault = stillDefault }))
        };
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), (Hub, 1, 1));
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);

        Button(graph, "Clear default").Click();

        graph.WaitForAssertion(() => Assert.Equal(said, ArrangementStatus(graph)));
        Assert.Equal(new ClearDefaultRequest(Hub, ArrangementId), Assert.Single(api.Clears));
        Assert.NotNull(Button(graph, offered));
        Assert.Single(graph.FindAll("button[data-arrangement-default]"));
    }

    [Fact]
    public async Task SavingADefaultWithANewFocusWarnsFirstAndThenNoLongerOffersClearDefault()  // B18
    {
        var api = new ArrangementHandler(_ => Json(PageOne(record: DefaultRecord)), _ => Json(PageTwo()), Traverse)
        {
            CanManage = true, ServerDefault = true
        };
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), (Hub, 1, 1), (A, 2, 2), (B, 3, 3), (C, 4, 4));
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);
        await Follow(graph, A);
        graph.WaitForAssertion(() => Assert.StartsWith("A ·", graph.Find("h1").TextContent));

        Button(graph, "Save").Click();

        var warning = graph.WaitForElement("dialog[data-arrangement-refocus-dialog] [data-arrangement-refocus-warning]");
        Assert.Equal("This will stop being the default for Hub · fixture/ecommerce.", warning.TextContent.Trim());
        graph.WaitForAssertion(() => Assert.Contains(GraphTestContext.Invocations(context), call => call.Identifier == "graphExplorer.showDialog"));
        Assert.Empty(api.Saves);

        graph.Find("button[data-arrangement-confirm-save]").Click();

        graph.WaitForAssertion(() => Assert.Equal("Saved “Ordering view”.", ArrangementStatus(graph)));
        Assert.Equal(A, Assert.Single(api.Saves).Changes.Focus);
        graph.WaitForAssertion(() => Assert.Contains(GraphTestContext.Invocations(context), call => call.Identifier == "graphExplorer.closeDialog"));
        Assert.NotNull(Button(graph, "Mark as default"));
        Assert.DoesNotContain("Clear default", Offered(graph));
        // Saved again at the same focus, it is no longer the default, so there is nothing to warn about.
        Button(graph, "Save").Click();
        graph.WaitForAssertion(() => Assert.Equal(2, api.Saves.Count));
        Assert.Empty(graph.Find("dialog[data-arrangement-refocus-dialog]").Children);
    }

    [Fact]
    public async Task TheRefocusWarningNamesTheFocusTheDefaultHasNow()                           // B18, R35, #355
    {
        // Since the reader opened it, another manager saved it with C as its focus, where it is still the default.
        var api = new ArrangementHandler(_ => Json(PageOne(record: DefaultRecord)), _ => Json(PageTwo()), Traverse)
        {
            CanManage = true,
            Fetch = () => Task.FromResult(Json(DefaultRecord with { Version = 2, Focus = C }))
        };
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), (Hub, 1, 1), (A, 2, 2), (B, 3, 3), (C, 4, 4));
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);
        await Follow(graph, A);
        graph.WaitForAssertion(() => Assert.StartsWith("A ·", graph.Find("h1").TextContent));

        Button(graph, "Save").Click();

        var warning = graph.WaitForElement("dialog[data-arrangement-refocus-dialog] [data-arrangement-refocus-warning]");
        Assert.Equal("This will stop being the default for C · fixture/warehouse.", warning.TextContent.Trim());
        Assert.Empty(api.Saves);
    }

    [Fact]
    public async Task CancellingTheRefocusWarningSendsNothing()                                  // B18
    {
        var api = new ArrangementHandler(_ => Json(PageOne(record: DefaultRecord)), _ => Json(PageTwo()), Traverse)
        {
            CanManage = true, ServerDefault = true
        };
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), (Hub, 1, 1), (A, 2, 2), (B, 3, 3), (C, 4, 4));
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);
        await Follow(graph, A);
        graph.WaitForAssertion(() => Assert.StartsWith("A ·", graph.Find("h1").TextContent));

        Button(graph, "Save").Click();
        graph.WaitForElement("dialog[data-arrangement-refocus-dialog] button[data-arrangement-cancel]").Click();

        graph.WaitForAssertion(() => Assert.Empty(graph.Find("dialog[data-arrangement-refocus-dialog]").Children));
        Assert.Empty(api.Saves);
        Assert.NotNull(Button(graph, "Clear default"));
        AssertFocusedLast(context, graph, "button[data-arrangement-save]");
    }

    [Fact]
    public void AHeldRefocusSaveConfirmedAfterTheRouteChangedOpensNothing()                    // B18, R19
    {
        // In the explorer a new route entry removes the controls, so they are rendered on their own here to move the entry
        // while the warning is still open.
        var api = new ArrangementHandler(_ => Json(PageOne()), _ => Json(PageTwo()), Traverse) { CanManage = true, ServerDefault = true };
        using var context = GraphTestContext.Create(api);
        var saved = new List<ArrangementRecord>();
        var parts = new ArrangementDraftParts(A, "outgoing", CapturedView, [new HeldPosition(A, 1, 1)]);
        var controls = context.Render<ArrangementControls>(args => args
            .Add(component => component.Open, DefaultRecord)
            .Add(component => component.CanManage, true)
            .Add(component => component.CanSave, true)
            .Add(component => component.Entry, 1L)
            .Add(component => component.Capture, () => Task.FromResult<ArrangementDraftParts?>(parts))
            .Add(component => component.OnSaved, record => saved.Add(record)));

        controls.Find("button[data-arrangement-save]").Click();
        controls.WaitForElement("button[data-arrangement-confirm-save]");
        controls.Render(args => args.Add(component => component.Entry, 2L));
        controls.Find("button[data-arrangement-confirm-save]").Click();

        // The reader confirmed the save, so it is sent and reported, but it opens nothing over the route they moved to.
        controls.WaitForAssertion(() => Assert.Equal("Saved “Ordering view”.", controls.Find("[data-arrangement-status]").TextContent.Trim()));
        Assert.Equal(A, Assert.Single(api.Saves).Changes.Focus);
        Assert.Empty(saved);
    }

    [Fact]
    public async Task ARefocusingSaveWarnsWhenTheServerSaysItIsNowTheDefault()                   // B18, R35
    {
        // Another manager marked it as the default after this page opened it.
        var api = new ArrangementHandler(_ => Json(PageOne(record: SharedRecord)), _ => Json(PageTwo()), Traverse)
        {
            CanManage = true, ServerDefault = true
        };
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), (Hub, 1, 1), (A, 2, 2), (B, 3, 3), (C, 4, 4));
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);
        Assert.NotNull(Button(graph, "Mark as default"));
        await Follow(graph, A);
        graph.WaitForAssertion(() => Assert.StartsWith("A ·", graph.Find("h1").TextContent));

        Button(graph, "Save").Click();

        var warning = graph.WaitForElement("dialog[data-arrangement-refocus-dialog] [data-arrangement-refocus-warning]");
        Assert.Equal("This will stop being the default for Hub · fixture/ecommerce.", warning.TextContent.Trim());
        Assert.Equal($"/api/arrangements/{ArrangementId:D}", Assert.Single(api.Fetches));
        Assert.Empty(api.Saves);
        // The page's record now says what the server does.
        Assert.NotNull(Button(graph, "Clear default"));

        graph.Find("button[data-arrangement-confirm-save]").Click();
        graph.WaitForAssertion(() => Assert.Equal("Saved “Ordering view”.", ArrangementStatus(graph)));
        Assert.Equal((1, A), (Assert.Single(api.Saves).Changes.ExpectedVersion, api.Saves.Single().Changes.Focus));
        Assert.NotNull(Button(graph, "Mark as default"));
    }

    [Fact]
    public async Task ARefocusingSaveDoesNotWarnWhenTheServerSaysItIsNoLongerTheDefault()       // B18, R35
    {
        // Another manager cleared the default, or marked another one, after this page opened it.
        var api = new ArrangementHandler(_ => Json(PageOne(record: DefaultRecord)), _ => Json(PageTwo()), Traverse)
        {
            CanManage = true, ServerDefault = false
        };
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), (Hub, 1, 1), (A, 2, 2), (B, 3, 3), (C, 4, 4));
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);
        await Follow(graph, A);
        graph.WaitForAssertion(() => Assert.StartsWith("A ·", graph.Find("h1").TextContent));

        Button(graph, "Save").Click();

        graph.WaitForAssertion(() => Assert.Equal("Saved “Ordering view”.", ArrangementStatus(graph)));
        Assert.Equal(A, Assert.Single(api.Saves).Changes.Focus);
        Assert.Empty(graph.Find("dialog[data-arrangement-refocus-dialog]").Children);
        graph.WaitForAssertion(() => Assert.DoesNotContain(GraphTestContext.Invocations(context), call => call.Identifier == "graphExplorer.showDialog"));
        Assert.NotNull(Button(graph, "Mark as default"));
    }

    [Fact]
    public async Task ARefocusingSaveFallsBackToThePagesRecordWhenTheReadFails()                // B18, R35
    {
        var api = new ArrangementHandler(_ => Json(PageOne(record: DefaultRecord)), _ => Json(PageTwo()), Traverse)
        {
            CanManage = true,
            Fetch = () => Task.FromResult(Problem(HttpStatusCode.ServiceUnavailable, "unavailable"))
        };
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), (Hub, 1, 1), (A, 2, 2), (B, 3, 3), (C, 4, 4));
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);
        await Follow(graph, A);
        graph.WaitForAssertion(() => Assert.StartsWith("A ·", graph.Find("h1").TextContent));

        Button(graph, "Save").Click();

        graph.WaitForElement("dialog[data-arrangement-refocus-dialog] [data-arrangement-refocus-warning]");
        Assert.Empty(api.Saves);
        graph.Find("button[data-arrangement-confirm-save]").Click();
        graph.WaitForAssertion(() => Assert.Equal("Saved “Ordering view”.", ArrangementStatus(graph)));
        Assert.Equal(A, Assert.Single(api.Saves).Changes.Focus);
    }

    [Fact]
    public async Task ARefusedRefocusingSaveSaysToUseSaveAsAndKeepsTheView()                     // B18, B19
    {
        var api = new ArrangementHandler(_ => Json(PageOne(record: DefaultRecord)), _ => Json(PageTwo()), Traverse)
        {
            CanManage = true, ServerDefault = true,
            Save = _ => Problem(HttpStatusCode.Forbidden, "arrangementNotAllowed")
        };
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), (Hub, 1, 1), (A, 2, 2), (B, 3, 3), (C, 4, 4));
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);
        await Follow(graph, A);
        graph.WaitForAssertion(() => Assert.StartsWith("A ·", graph.Find("h1").TextContent));
        await Move(graph, B, 900, 40);
        var diagram = graph.FindComponent<GraphDiagram>().Instance;
        var exploration = diagram.Exploration;
        var held = diagram.Memory!.Held.ToDictionary();

        Button(graph, "Save").Click();
        graph.WaitForElement("button[data-arrangement-confirm-save]").Click();

        graph.WaitForAssertion(() => Assert.Equal(NotAllowed, ArrangementStatus(graph)));
        Assert.Equal(A, Assert.Single(api.Saves).Changes.Focus);
        Assert.Empty(graph.Find("dialog[data-arrangement-refocus-dialog]").Children);
        Assert.Same(exploration, graph.FindComponent<GraphDiagram>().Instance.Exploration);
        Assert.Equal(held, diagram.Memory.Held.ToDictionary());
        Assert.StartsWith("A ·", graph.Find("h1").TextContent);
        AssertFocusedLast(context, graph, "button[data-arrangement-save-as]");
    }

    [Fact]
    public void ARefocusReadThatFinishesAfterTheRouteChangedNeitherWarnsNorSaves()             // B18, R35
    {
        var answer = new ManualResetEventSlim();
        var api = new ArrangementHandler(_ => Json(PageOne()), _ => Json(PageTwo()), Traverse)
        {
            CanManage = true,
            Fetch = () => Task.Run(() =>
            {
                answer.Wait(TimeSpan.FromSeconds(10));
                return Json(DefaultRecord);
            })
        };
        using var context = GraphTestContext.Create(api);
        var parts = new ArrangementDraftParts(A, "outgoing", CapturedView, [new HeldPosition(A, 1, 1)]);
        var controls = context.Render<ArrangementControls>(args => args
            .Add(component => component.Open, DefaultRecord)
            .Add(component => component.CanManage, true)
            .Add(component => component.CanSave, true)
            .Add(component => component.Entry, 1L)
            .Add(component => component.Capture, () => Task.FromResult<ArrangementDraftParts?>(parts)));

        controls.Find("button[data-arrangement-save]").Click();
        Assert.True(SpinWait.SpinUntil(() => api.Fetches.Count == 1, TimeSpan.FromSeconds(5)));
        controls.Render(args => args.Add(component => component.Entry, 2L));
        answer.Set();

        controls.WaitForAssertion(() => Assert.Null(controls.Find("button[data-arrangement-save]").GetAttribute("aria-disabled")));
        Assert.Empty(controls.Find("dialog[data-arrangement-refocus-dialog]").Children);
        Assert.Empty(api.Saves);
    }

    [Fact]
    public void SavingADefaultAtItsOwnFocusDoesNotWarn()                                         // B18
    {
        var api = new ArrangementHandler(_ => Json(PageOne(record: DefaultRecord)), _ => Json(PageTwo()), Traverse) { CanManage = true };
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), (Hub, 1, 1), (A, 2, 2), (B, 3, 3), (C, 4, 4));
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);

        Button(graph, "Save").Click();

        graph.WaitForAssertion(() => Assert.Equal("Saved “Ordering view”.", ArrangementStatus(graph)));
        Assert.Single(api.Saves);
        Assert.NotNull(Button(graph, "Clear default"));
    }

    [Fact]
    public async Task ARefusedChangeHidesTheManagerControlsKeepsTheWorkAndLeavesSaveAsUsable()  // B19
    {
        var api = new ArrangementHandler(_ => Json(PageOne(record: SharedRecord)), _ => Json(PageTwo()), Traverse)
        {
            CanManage = true,
            Mark = _ => Problem(HttpStatusCode.Forbidden, "roleRequired")
        };
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), (Hub, 1, 1), (A, 2, 2), (B, 3, 3), (C, 4, 4));
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);
        await Move(graph, B, 900, 40);
        var diagram = graph.FindComponent<GraphDiagram>().Instance;
        var exploration = diagram.Exploration;
        var held = diagram.Memory!.Held.ToDictionary();

        Button(graph, "Mark as default").Click();

        graph.WaitForAssertion(() => Assert.Equal(NotAllowed, ArrangementStatus(graph)));
        Assert.Same(exploration, graph.FindComponent<GraphDiagram>().Instance.Exploration);
        Assert.Equal(held, diagram.Memory.Held.ToDictionary());
        var offered = Offered(graph);
        Assert.DoesNotContain(offered, ManagerControls.Contains);
        Assert.DoesNotContain("Save", offered);
        Assert.DoesNotContain("Rename", offered);
        Assert.DoesNotContain("Delete", offered);
        Assert.Contains("Copy link", offered);
        AssertFocusedLast(context, graph, "button[data-arrangement-save-as]");

        SaveAs(graph, "My copy");

        graph.WaitForAssertion(() => Assert.Equal("Saved “My copy”.", ArrangementStatus(graph)));
        Assert.Equal("personal", Assert.Single(api.Drafts).Scope);
        // The personal copy is the reader's own, so it can be saved, but nothing manager-only comes back.
        Assert.NotNull(Button(graph, "Save"));
        Assert.DoesNotContain(Offered(graph), ManagerControls.Contains);
    }

    [Fact]
    public void ARefusedSaveAsSharedClosesItsDialogAndSaysToUseSaveAs()                        // B19
    {
        var api = new ArrangementHandler(_ => Json(PageOne()), _ => Json(PageTwo()), Traverse)
        {
            CanManage = true,
            Create = draft => draft.Scope == "shared" ? Problem(HttpStatusCode.Forbidden, "arrangementNotAllowed") : Created()
        };
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), (Hub, 1, 1));
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);

        Button(graph, "Save as shared").Click();
        graph.WaitForElement("dialog[data-arrangement-name-dialog] input").Change("Team view");
        graph.Find("dialog[data-arrangement-name-dialog] form").Submit();

        graph.WaitForAssertion(() => Assert.Equal(NotAllowed, ArrangementStatus(graph)));
        Assert.Empty(graph.Find("dialog[data-arrangement-name-dialog]").Children);
        Assert.DoesNotContain("Save as shared", Offered(graph));
        AssertFocusedLast(context, graph, "button[data-arrangement-save-as]");
    }

    [Fact]
    public void DialogButtonsThatRefuseClicksWhileARequestRunsSayTheyAreUnavailable()           // R32, Q5
    {
        var answer = new ManualResetEventSlim();
        var api = new ArrangementHandler(_ => Json(PageOne()), _ => Json(PageTwo()), Traverse)
        {
            Create = draft =>
            {
                answer.Wait(TimeSpan.FromSeconds(10));
                return draft.ReplaceExisting ? Created() : Problem(HttpStatusCode.Conflict, "arrangementNameTaken");
            },
            Delete = _ => { answer.Wait(TimeSpan.FromSeconds(10)); return new HttpResponseMessage(HttpStatusCode.NoContent); }
        };
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), (Hub, 1, 1));
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);
        Assert.DoesNotContain(graph.FindAll("button"), button => button.HasAttribute("aria-disabled"));

        SaveAs(graph, "Ordering view");
        Assert.True(SpinWait.SpinUntil(() => api.Drafts.Count == 1, TimeSpan.FromSeconds(5)));
        graph.WaitForAssertion(() => Assert.Equal("true",
            graph.Find("dialog[data-arrangement-name-dialog] button[type=submit]").GetAttribute("aria-disabled")));
        answer.Set();
        graph.WaitForElement("button[data-arrangement-replace]");
        Assert.False(graph.Find("button[data-arrangement-replace]").HasAttribute("aria-disabled"));
        answer.Reset();
        graph.Find("button[data-arrangement-replace]").Click();
        graph.WaitForAssertion(() => Assert.Equal("true", graph.Find("button[data-arrangement-replace]").GetAttribute("aria-disabled")));
        answer.Set();
        graph.WaitForAssertion(() => Assert.Empty(graph.FindAll("button[data-arrangement-replace]")));

        answer.Reset();
        Button(graph, "Delete").Click();
        graph.WaitForElement("button[data-arrangement-confirm-delete]").Click();
        Assert.True(SpinWait.SpinUntil(() => api.Deletes.Count == 1, TimeSpan.FromSeconds(5)));
        graph.WaitForAssertion(() => Assert.Equal("true", graph.Find("button[data-arrangement-confirm-delete]").GetAttribute("aria-disabled")));
        Assert.False(graph.Find("button[data-arrangement-confirm-delete]").HasAttribute("disabled"));
        answer.Set();
        graph.WaitForAssertion(() => Assert.StartsWith("Deleted", ArrangementStatus(graph)));
    }

    [Fact]
    public void DeleteIsUnavailableWhileLaterPagesAreStillLoading()                              // R32
    {
        var lastPage = new ManualResetEventSlim();
        var api = new ArrangementHandler(_ => Json(PageOne()), _ => { lastPage.Wait(TimeSpan.FromSeconds(10)); return Json(PageTwo()); },
            Traverse);
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), (Hub, 1, 1));
        var graph = RenderArrangement(context);
        Assert.True(SpinWait.SpinUntil(() => api.Opens.Count == 2, TimeSpan.FromSeconds(5)));
        graph.WaitForAssertion(() => Assert.Contains("Loading the arrangement…", graph.Markup));

        var delete = graph.WaitForElement("button[data-arrangement-delete]");
        Assert.True(delete.HasAttribute("disabled"));
        delete.Click();
        Assert.Empty(graph.Find("dialog[data-arrangement-delete-dialog]").Children);

        lastPage.Set();
        WaitUntilOpened(graph);
        graph.WaitForAssertion(() => Assert.False(graph.Find("button[data-arrangement-delete]").HasAttribute("disabled")));
    }

    [Fact]
    public async Task AnArrangementDeletedElsewhereLeavesTheGraphOnScreenInTheAddress()         // R24, R32
    {
        var opens = 0;
        var hubReads = 0;
        var api = new ArrangementHandler(
            _ => Interlocked.Increment(ref opens) == 1 ? Json(PageOne()) : Problem(HttpStatusCode.NotFound, "arrangementNotFound"),
            _ => Json(PageTwo()),
            (request, token) => request.Start == Hub && Interlocked.Increment(ref hubReads) == 1
                ? Task.FromResult(Problem(HttpStatusCode.Conflict, "staleCursor"))
                : Traverse(request, token));
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupDiagram(context);
        var graph = RenderArrangement(context);
        graph.WaitForAssertion(() => Assert.Equal("These graph results have changed.", Status(graph)));
        await Move(graph, B, 900, 40);

        Button(graph, "Reload").Click();
        graph.WaitForAssertion(() => Assert.Equal("This arrangement was deleted. Your view is kept.",
            graph.Find("[data-graph-arrangement-notice]").TextContent.Trim()));
        graph.WaitForAssertion(() => Assert.True(hubReads >= 2));

        var navigation = Navigation(context);
        Assert.Equal($"{navigation.BaseUri}{WorkspaceLinks.Graph(Hub)}?direction=outgoing", navigation.Uri);
        Assert.True(Assert.Single(navigation.History).Options.ReplaceHistoryEntry);
        // Arriving at that address keeps the view rather than opening the graph again.
        graph.WaitForAssertion(() => Assert.DoesNotContain("Loading Hub", graph.Markup));
        var exploration = graph.FindComponent<GraphDiagram>().Instance.Exploration;
        var traversals = api.Requests.Count;
        graph.Render(args => args.Add(component => component.Key, WorkspaceLinks.Encode(Hub)));
        Assert.Same(exploration, graph.FindComponent<GraphDiagram>().Instance.Exploration);
        Assert.Equal(traversals, api.Requests.Count);
        Assert.Equal(new HeldPoint(900, 40), graph.FindComponent<GraphDiagram>().Instance.Memory!.Held[B]);
        Assert.Contains("This arrangement was deleted. Your view is kept.", graph.Find("[data-graph-arrangement-notice]").TextContent);
    }

    [Fact]
    public async Task TheClientPostsDefaultMarkingAndClearingToTheirRoutes()                    // R31
    {
        var calls = new List<(HttpMethod Method, string Path, string? Body)>();
        var handler = new RecordingHandler(async request =>
        {
            calls.Add((request.Method, request.RequestUri!.AbsolutePath,
                request.Content is null ? null : await request.Content.ReadAsStringAsync()));
            return request.RequestUri!.AbsolutePath.EndsWith("/default", StringComparison.Ordinal) && calls.Count > 1
                ? Problem(HttpStatusCode.Forbidden, "roleRequired")
                : new HttpResponseMessage(HttpStatusCode.NoContent);
        });
        using var client = new WorkspaceClient(new HttpClient(handler) { BaseAddress = new Uri("https://workspace.test") });

        await client.MarkDefaultArrangement(ArrangementId, 4);
        await client.ClearDefaultArrangement(Hub, ArrangementId);
        var refused = await Assert.ThrowsAsync<WorkspaceApiException>(() => client.MarkDefaultArrangement(ArrangementId, 4));

        Assert.Equal(new[]
        {
            (HttpMethod.Post, $"/api/arrangements/{ArrangementId:D}/default"), (HttpMethod.Post, "/api/arrangements/defaults/clear"),
            (HttpMethod.Post, $"/api/arrangements/{ArrangementId:D}/default")
        }, calls.Select(call => (call.Method, call.Path)));
        Assert.Contains("\"expectedVersion\":4", calls[0].Body);
        Assert.Equal(new ClearDefaultRequest(Hub, ArrangementId),
            JsonSerializer.Deserialize<ClearDefaultRequest>(calls[1].Body!, WorkspaceJson.Options));
        Assert.Equal(HttpStatusCode.Forbidden, refused.Status);
        Assert.Equal("roleRequired", refused.Code);
    }

    // ---- Task 19: open an entity on its best view (B13, B28, R42, R43) ----

    private static readonly Guid DefaultId = Guid.Parse("3c4d5e6f-7a8b-4c9d-8e0f-1a2b3c4d5e6f");
    private static readonly PublishedKey Late = new("fixture/ecommerce", "concept", "https://example.test/ecommerce#Late");
    private static readonly string NoViewsLoaded = "The saved views for this entity couldn't be loaded.";

    private static ArrangementSummary Summary(ArrangementRecord record, PublishedKey? focus = null) =>
        new(record.Id, record.Name, record.Scope, focus ?? record.Focus, "Hub", record.LastSavedBy, record.SavedAt,
            record.IsDefault, true, true, false);

    // Open-for-entity's answer when it chooses `record`: its page one, with the views in picker order.
    private static ArrangementOpenPage Chosen(ArrangementRecord record, string? next = "cursor-1") =>
        PageOne(next, record) with { Views = [Summary(record)], Chosen = record.Id };

    private static Func<OpenForEntityRequest, CancellationToken, Task<HttpResponseMessage>> Choose(ArrangementOpenPage page) =>
        (_, _) => Task.FromResult(Json(page));

    private static Func<string, CancellationToken, Task<HttpResponseMessage>> ListOf(params ArrangementSummary[] views) =>
        (_, _) => Task.FromResult(Json(new ArrangementPage(views, null)));

    private static IRenderedComponent<GraphExplorer> RenderEntity(BunitContext context, PublishedKey? key = null) =>
        context.Render<GraphExplorer>(args => args.Add(component => component.Key, WorkspaceLinks.Encode(key ?? Hub)));

    private static ArrangementSession Session(IRenderedComponent<GraphExplorer> graph) =>
        (ArrangementSession)typeof(GraphExplorer).GetField("arrangements",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(graph.Instance)!;

    private static ArrangementRecord? OpenRecord(IRenderedComponent<GraphExplorer> graph) =>
        graph.FindComponent<ArrangementControls>().Instance.Open;

    // The focus of each views list the explorer asked for, in order.
    private static PublishedKey[] ListedFocuses(ReadHandler api) =>
        api.Listed.Select(query => System.Web.HttpUtility.ParseQueryString(query)["focus"] is { } focus
            ? JsonSerializer.Deserialize<string[]>(focus) is [var source, var kind, var identifier] ? new PublishedKey(source, kind, identifier) : null!
            : null!).ToArray();

    [Fact]
    public void AnEntityWithNoViewsIsDrawnFromOneTraversalAndOpensNoArrangement()                // B13
    {
        var api = new ArrangementHandler(_ => throw new InvalidOperationException("No open by id"),
            _ => throw new InvalidOperationException("No later page"), TraverseHub);
        using var context = GraphTestContext.Create(api);
        var canvas = GraphTestContext.SetupDiagram(context);

        var graph = RenderEntity(context);

        graph.WaitForAssertion(() => Assert.NotEmpty(GraphTestContext.Invocations(context, canvas, "render")));
        Assert.Equal(new OpenForEntityRequest(Hub), Assert.Single(api.ForEntity));
        Assert.Single(api.Requests, request => request.Start == Hub);
        var model = Model(context, canvas, 0);
        Assert.Empty(model.GetProperty("held").EnumerateObject());
        Assert.Equal(JsonValueKind.Null, model.GetProperty("view").ValueKind);
        Assert.Equal(new[] { Hub, A, B }.Select(WorkspaceLinks.GraphNodeId),
            model.GetProperty("nodes").EnumerateArray().Select(node => node.GetProperty("id").GetString()));
        Assert.Empty(api.Opens);
        Assert.Null(OpenRecord(graph));
        // The picker offers only automatic placement: the answer said there are no views, so none are listed again.
        Assert.Empty(Session(graph).Views);
        Assert.Equal(Hub, Session(graph).ViewsFocus);
        Assert.Empty(api.Listed);
    }

    [Fact]
    public void AnEntityWithItsOwnArrangementOpensItAndNeverMergesTheTraversal()                // B13, B14
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var answered = new ManualResetEventSlim();
        var api = new ArrangementHandler(_ => throw new InvalidOperationException("Page one came with the entity"),
            _ => Json(PageTwo()), async (request, token) =>
            {
                if (request.Direction != "both") return await Traverse(request, token);
                await release.Task;
                answered.Set();
                return Json(new TraversalResult("snapshot", [new TraversalPath([Step(Hub, Late, "late")])], [], false,
                    [Entity(Hub), Entity(Late)]));
            })
        { OpenBest = Choose(Chosen(Record)) };
        using var context = GraphTestContext.Create(api);
        var canvas = GraphTestContext.SetupDiagram(context);

        var graph = RenderEntity(context);

        // Both start together: the traversal is asked for even though the arrangement wins.
        Assert.True(SpinWait.SpinUntil(() => api.Requests.Any(request => request is { Start: var start, Direction: "both" } && start == Hub),
            TimeSpan.FromSeconds(5)));
        WaitUntilOpened(graph);
        Assert.Equal(new string?[] { "cursor-1" }, api.Opens.Select(open => open.Cursor));
        Assert.All(api.OpenPaths, path => Assert.Equal($"/api/arrangements/{ArrangementId:D}/open", path));
        Assert.Equal(ArrangementId, OpenRecord(graph)?.Id);
        var model = Model(context, canvas, 0);
        Assert.Equal(4, model.GetProperty("held").EnumerateObject().Count());
        Assert.Equal(1.25, model.GetProperty("view").GetProperty("zoom").GetDouble());
        Assert.Equal(new[] { Summary(Record) }, Session(graph).Views);
        Assert.Empty(api.Listed);
        // The reader asked for the entity, so the address still names it.
        Assert.Empty(Navigation(context).History);

        release.SetResult();
        Assert.True(answered.Wait(TimeSpan.FromSeconds(5)));
        Assert.False(SpinWait.SpinUntil(() => GraphTestContext.OnRenderer(context, () => graph.FindComponent<GraphDiagram>().Instance.Exploration.Nodes.ContainsKey(Late)),
            TimeSpan.FromMilliseconds(300)));
        var exploration = graph.FindComponent<GraphDiagram>().Instance.Exploration;
        Assert.Equal(new[] { Hub, A, B, C }, exploration.Arrival);
        Assert.DoesNotContain(Late, exploration.Nodes.Keys);
        Assert.DoesNotContain("late", graph.Markup);
    }

    [Fact]
    public void AnEntityWithOnlyADefaultOpensTheDefault()                                       // B13
    {
        var shared = DefaultRecord with { Id = DefaultId };
        var api = new ArrangementHandler(_ => throw new InvalidOperationException("Page one came with the entity"),
            _ => Json(PageTwo()), TraverseHub) { OpenBest = Choose(Chosen(shared)) };
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupDiagram(context);

        var graph = RenderEntity(context);

        WaitUntilOpened(graph);
        Assert.Equal((DefaultId, "shared", true), OpenRecord(graph) is { } open ? (open.Id, open.Scope, open.IsDefault) : default);
        Assert.Equal($"/api/arrangements/{DefaultId:D}/open", Assert.Single(api.OpenPaths));
    }

    [Fact]
    public void TheChosenArrangementsDirectionWinsOverTheEntitysDirection()                     // B14
    {
        var incoming = Record with { Direction = "incoming" };
        var api = new ArrangementHandler(_ => throw new InvalidOperationException("Page one came with the entity"),
            _ => Json(PageTwo()), TraverseHub) { OpenBest = Choose(Chosen(incoming)) };
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupDiagram(context);

        var graph = RenderEntity(context);

        WaitUntilOpened(graph);
        Assert.Contains(api.Requests, request => request == new TraversalRequest(Hub, "both", 1, false));
        Assert.Equal("incoming", graph.FindComponent<GraphDiagram>().Instance.Exploration.Direction);
        graph.WaitForAssertion(() => Assert.Equal("incoming", graph.Find("select[aria-label=Direction]").GetAttribute("value")));
    }

    [Fact]
    public async Task TheChosenArrangementsLaterPagesKeepLoadingAcrossFollowAndBack()           // B14
    {
        var lastPage = new ManualResetEventSlim();
        var api = new ArrangementHandler(_ => throw new InvalidOperationException("Page one came with the entity"),
            _ => { lastPage.Wait(TimeSpan.FromSeconds(10)); return Json(PageTwo()); }, Traverse)
        { OpenBest = Choose(Chosen(Record)) };
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupDiagram(context);
        var graph = RenderEntity(context);
        Assert.True(SpinWait.SpinUntil(() => api.Opens.Count == 1, TimeSpan.FromSeconds(5)));
        graph.WaitForAssertion(() => Assert.Contains("Loading the arrangement…", graph.Markup));

        await Follow(graph, A);
        graph.WaitForAssertion(() => Assert.StartsWith("A ·", graph.Find("h1").TextContent));
        Button(graph, "Back").Click();
        graph.WaitForAssertion(() => Assert.StartsWith("Hub ·", graph.Find("h1").TextContent));
        lastPage.Set();

        graph.WaitForAssertion(() => Assert.Equal(new[] { Hub, A, B, C },
            graph.FindComponent<GraphDiagram>().Instance.Exploration.Arrival));
        graph.WaitForAssertion(() => Assert.DoesNotContain("Loading the arrangement…", graph.Markup));
        Assert.Empty(graph.FindAll("[data-arrangement-unfinished]"));
        Assert.Single(api.Opens);
        Assert.Single(api.ForEntity);
    }

    [Fact]
    public async Task FollowingListsTheNewFocussViewsWithoutOpeningOrMovingAnything()          // B13, R43
    {
        var summary = Summary(Record with { Id = SavedId, Name = "A view", Focus = A });
        var api = new ArrangementHandler(_ => throw new InvalidOperationException("No open by id"),
            _ => throw new InvalidOperationException("No later page"), TraverseHub) { List = ListOf(summary) };
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupDiagram(context);
        var graph = RenderEntity(context);
        graph.WaitForAssertion(() => Assert.Equal(3, graph.FindComponent<GraphDiagram>().Instance.Exploration.Nodes.Count));
        await Move(graph, B, 500, 60);
        var memory = graph.FindComponent<GraphDiagram>().Instance.Memory!;
        var held = memory.Held.ToDictionary();
        Assert.NotEmpty(held);

        await Follow(graph, A);

        graph.WaitForAssertion(() => Assert.Equal(new[] { summary }, Session(graph).Views));
        Assert.Equal(A, Session(graph).ViewsFocus);
        Assert.Equal($"?focus={Uri.EscapeDataString(A.StorageKey)}&limit=100", Assert.Single(api.Listed));
        Assert.Equal(held, memory.Held.ToDictionary());
        Assert.Single(api.ForEntity);
        Assert.Empty(api.Opens);
        Assert.Null(OpenRecord(graph));
    }

    [Fact]
    public void WhenViewsCannotBeLoadedTheTraversalIsUsedAndAStatusSaysSo()                    // B13
    {
        var api = new ArrangementHandler(_ => throw new InvalidOperationException("No open by id"),
            _ => throw new InvalidOperationException("No later page"), TraverseHub)
        {
            OpenBest = (_, _) => Task.FromResult(Problem(HttpStatusCode.ServiceUnavailable, "snapshotUnavailable"))
        };
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupDiagram(context);

        var graph = RenderEntity(context);

        graph.WaitForAssertion(() => Assert.Equal(3, graph.FindComponent<GraphDiagram>().Instance.Exploration.Nodes.Count));
        graph.WaitForAssertion(() => Assert.Equal(NoViewsLoaded, graph.Find("[data-graph-arrangement-notice]").TextContent.Trim()));
        Assert.Equal("status", graph.Find("[data-graph-arrangement-notice]").GetAttribute("role"));
        Assert.DoesNotContain("Could not load", graph.Markup);
        Assert.Null(OpenRecord(graph));
        Assert.Empty(Session(graph).Views);
    }

    [Fact]
    public async Task BackListsTheEarlierFocussViewsAgain()                                     // R43
    {
        var api = new ArrangementHandler(_ => throw new InvalidOperationException("No open by id"),
            _ => throw new InvalidOperationException("No later page"), TraverseHub);
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupDiagram(context);
        var graph = RenderEntity(context);
        graph.WaitForAssertion(() => Assert.Equal(3, graph.FindComponent<GraphDiagram>().Instance.Exploration.Nodes.Count));

        await Follow(graph, A);
        graph.WaitForAssertion(() => Assert.Equal(A, Session(graph).ViewsFocus));
        Button(graph, "Back").Click();

        graph.WaitForAssertion(() => Assert.Equal(new[] { A, Hub }, ListedFocuses(api)));
        graph.WaitForAssertion(() => Assert.Equal(Hub, Session(graph).ViewsFocus));
        Assert.Single(api.ForEntity);
        Assert.Empty(api.Opens);
    }

    [Fact]
    public async Task AnArrangementOpenedByLinkListsItsFocussViewsAndAReloadAtItsFocusListsThemAgain()  // R43
    {
        var api = new ArrangementHandler(_ => Json(PageOne()), _ => Problem(HttpStatusCode.Conflict, "staleCursor"), Traverse)
        {
            List = ListOf(Summary(Record))
        };
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupDiagram(context);
        var graph = RenderArrangement(context);
        graph.WaitForAssertion(() => Assert.Equal(new[] { Summary(Record) }, Session(graph).Views));
        Assert.Equal(new[] { Hub }, ListedFocuses(api));

        await Follow(graph, A);
        graph.WaitForAssertion(() => Assert.Equal(new[] { Hub, A }, ListedFocuses(api)));
        Button(graph, "Reload").Click();

        graph.WaitForAssertion(() => Assert.Equal(new[] { Hub, A, Hub }, ListedFocuses(api)));
        graph.WaitForAssertion(() => Assert.Equal(Hub, Session(graph).ViewsFocus));
        Assert.Empty(api.ForEntity);
    }

    [Fact]
    public void SavingRenamingAndDeletingListTheViewsAgain()                                    // R43
    {
        var api = new ArrangementHandler(_ => Json(PageOne()), _ => Json(PageTwo()), Traverse) { List = ListOf(Summary(Record)) };
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), (Hub, 1, 1));
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);
        graph.WaitForAssertion(() => Assert.Single(api.Listed));

        Button(graph, "Save").Click();
        graph.WaitForAssertion(() => Assert.Equal(2, api.Listed.Count));
        Button(graph, "Rename").Click();
        graph.WaitForElement("dialog[data-arrangement-name-dialog] input").Change("Hand-offs");
        graph.Find("dialog[data-arrangement-name-dialog] form").Submit();
        graph.WaitForAssertion(() => Assert.Equal(3, api.Listed.Count));
        Button(graph, "Delete").Click();
        graph.WaitForElement("button[data-arrangement-confirm-delete]").Click();

        graph.WaitForAssertion(() => Assert.Equal(4, api.Listed.Count));
        Assert.All(ListedFocuses(api), focus => Assert.Equal(Hub, focus));
        Assert.Equal(2, api.Opens.Count);
    }

    [Fact]
    public void MarkingAndClearingTheDefaultListTheViewsAgain()                                 // R43
    {
        var api = new ArrangementHandler(_ => Json(PageOne(record: SharedRecord)), _ => Json(PageTwo()), Traverse)
        {
            CanManage = true, List = ListOf(Summary(SharedRecord))
        };
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), (Hub, 1, 1));
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);
        graph.WaitForAssertion(() => Assert.Single(api.Listed));

        Button(graph, "Mark as default").Click();
        graph.WaitForAssertion(() => Assert.Equal(2, api.Listed.Count));
        Button(graph, "Clear default").Click();

        graph.WaitForAssertion(() => Assert.Equal(3, api.Listed.Count));
        Assert.Equal(2, api.Opens.Count);
    }

    [Fact]
    public async Task ALateListForAFocusNoLongerShownIsDropped()                                // R43
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var summary = Summary(Record with { Id = SavedId, Focus = A });
        var api = new ArrangementHandler(_ => throw new InvalidOperationException("No open by id"),
            _ => throw new InvalidOperationException("No later page"), TraverseHub)
        {
            List = async (_, _) => { await release.Task; return Json(new ArrangementPage([summary], null)); }
        };
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupDiagram(context);
        var graph = RenderEntity(context);
        graph.WaitForAssertion(() => Assert.Equal(3, graph.FindComponent<GraphDiagram>().Instance.Exploration.Nodes.Count));

        await Follow(graph, A);
        graph.WaitForAssertion(() => Assert.Single(api.Listed));
        Button(graph, "Back").Click();
        graph.WaitForAssertion(() => Assert.StartsWith("Hub ·", graph.Find("h1").TextContent));
        release.SetResult();

        Assert.False(SpinWait.SpinUntil(() => GraphTestContext.OnRenderer(context, () => Session(graph).ViewsFocus == A), TimeSpan.FromMilliseconds(500)));
        Assert.Empty(Session(graph).Views);
        Assert.Equal(Hub, Session(graph).ViewsFocus);
    }

    [Fact]
    public void AFailedListKeepsTheViewsAndNeverErrorsTheExplorer()                             // R43
    {
        var lists = 0;
        var api = new ArrangementHandler(_ => Json(PageOne()), _ => Json(PageTwo()), Traverse)
        {
            List = (_, _) => Task.FromResult(Interlocked.Increment(ref lists) == 1
                ? Json(new ArrangementPage([Summary(Record)], "more"))
                : Problem(HttpStatusCode.ServiceUnavailable, "snapshotUnavailable"))
        };
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), (Hub, 1, 1));
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);
        graph.WaitForAssertion(() => Assert.True(Session(graph).MoreViews));

        Button(graph, "Save").Click();

        graph.WaitForAssertion(() => Assert.Equal(2, api.Listed.Count));
        graph.WaitForAssertion(() => Assert.Equal("Saved “Ordering view”.", ArrangementStatus(graph)));
        Assert.False(SpinWait.SpinUntil(() => GraphTestContext.OnRenderer(context, () => Session(graph).Views.Count == 0), TimeSpan.FromMilliseconds(300)));
        Assert.Equal(new[] { Summary(Record) }, Session(graph).Views);
        Assert.True(Session(graph).MoreViews);
        Assert.DoesNotContain("Could not load", graph.Markup);
        Assert.Empty(graph.FindAll("[role=alert]"));
    }

    [Fact]
    public void AnEntityAnswerThatArrivesAfterTheRouteChangedOpensNothing()                     // R42
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var api = new ArrangementHandler(_ => throw new InvalidOperationException("No open by id"),
            _ => Json(PageTwo()), TraverseHub)
        {
            OpenBest = async (request, _) =>
            {
                if (request.Focus != Hub) return Json(ReadHandler.NoViews);
                await release.Task;
                return Json(Chosen(Record));
            }
        };
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupDiagram(context);
        var graph = RenderEntity(context);
        Assert.True(SpinWait.SpinUntil(() => api.ForEntity.Count == 1, TimeSpan.FromSeconds(5)));

        graph.Render(args => args.Add(component => component.Key, WorkspaceLinks.Encode(C)));
        graph.WaitForAssertion(() => Assert.StartsWith("C ·", graph.Find("h1").TextContent));
        release.SetResult();

        Assert.False(SpinWait.SpinUntil(() => !api.Opens.IsEmpty, TimeSpan.FromMilliseconds(500)));
        Assert.StartsWith("C ·", graph.Find("h1").TextContent);
        Assert.Null(OpenRecord(graph));
        Assert.Equal(C, Session(graph).ViewsFocus);
    }

    [Fact]
    public void AnEditorResumedOnAnEntityStaysOpenOverItsChosenArrangement()
    {
        var api = new ArrangementHandler(_ => throw new InvalidOperationException("Page one came with the entity"),
            _ => Json(PageTwo()), Traverse) { CanManage = true, OpenBest = Choose(Chosen(Record)) };
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupDiagram(context);
        Navigation(context).NavigateTo(WorkspaceLinks.GraphResume(Hub, "both", "add-note", null));

        var graph = RenderEntity(context);

        WaitUntilOpened(graph);
        Assert.Equal(ArrangementId, OpenRecord(graph)?.Id);
        graph.WaitForElement("form textarea");
    }

    [Fact]
    public void AutomaticPlacementForgetsTheArrangementWithoutAskingForTheBestViewAgain()       // R42
    {
        var api = new ArrangementHandler(_ => throw new InvalidOperationException("Page one came with the entity"),
            _ => Json(PageTwo()), Traverse) { OpenBest = Choose(Chosen(Record)) };
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupDiagram(context);
        var graph = RenderEntity(context);
        WaitUntilOpened(graph);
        var arranged = graph.FindComponent<GraphDiagram>().Instance.Exploration;

        graph.Find("details[data-view-picker] > summary").Click();
        Button(graph, "Automatic placement").Click();

        graph.WaitForAssertion(() => Assert.NotSame(arranged, graph.FindComponent<GraphDiagram>().Instance.Exploration));
        Assert.Single(api.ForEntity);
        Assert.Null(OpenRecord(graph));
        Assert.Empty(graph.FindComponent<GraphDiagram>().Instance.Memory!.Held);
        Assert.Equal("outgoing", graph.FindComponent<GraphDiagram>().Instance.Exploration.Direction);
        Assert.Equal(new[] { Summary(Record) }, Session(graph).Views);
        Assert.Equal("Automatic placement · 1 view", graph.Find("details[data-view-picker] > summary").TextContent.Trim());
        Assert.EndsWith($"{WorkspaceLinks.Graph(Hub)}?direction=outgoing", Navigation(context).Uri);
    }

    [Fact]
    public void AViewsListStillRunningWhenAutomaticPlacementStartsIsAskedForAgain()              // R43, R44
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var lists = 0;
        var saved = Summary(Record with { Id = SavedId, Name = "My view" });
        var api = new ArrangementHandler(_ => Json(PageOne()), _ => Json(PageTwo()), Traverse)
        {
            List = async (_, token) =>
            {
                var call = Interlocked.Increment(ref lists);
                if (call == 1) return Json(new ArrangementPage([Summary(Record)], null));
                // The list a save asks for is still running when the reader leaves for automatic placement.
                if (call == 2) await release.Task.WaitAsync(token);
                return Json(new ArrangementPage([Summary(Record), saved], null));
            }
        };
        using var context = GraphTestContext.Create(api);
        FakeDrawing(GraphTestContext.SetupDiagram(context), (Hub, 1, 1), (A, 2, 2), (B, 3, 3), (C, 4, 4));
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);
        graph.WaitForAssertion(() => Assert.Single(Session(graph).Views));
        SaveAs(graph, "My view");
        graph.WaitForAssertion(() => Assert.Equal("Saved “My view”.", ArrangementStatus(graph)));
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref lists) == 2, TimeSpan.FromSeconds(5)));

        graph.Find("details[data-view-picker] > summary").Click();
        Button(graph, "Automatic placement").Click();
        release.SetResult();

        graph.WaitForAssertion(() => Assert.Equal(new[] { Summary(Record), saved }, Session(graph).Views));
        Assert.Null(OpenRecord(graph));
        graph.WaitForAssertion(() => Assert.Equal("Automatic placement · 2 views",
            graph.Find("details[data-view-picker] > summary").TextContent.Trim()));
    }

    private const string DeletedKept = "This arrangement was deleted. Your view is kept.";

    [Fact]
    public void AChosenViewDeletedBeforeItsLaterPagesLoadKeepsTheViewAsAReloadWould()          // B13, R24, R49
    {
        var api = new ArrangementHandler(_ => throw new InvalidOperationException("Page one came with the entity"),
            _ => Problem(HttpStatusCode.NotFound, "arrangementNotFound"), Traverse)
        { OpenBest = Choose(Chosen(Record)) };
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupDiagram(context);

        var graph = RenderEntity(context);

        graph.WaitForAssertion(() => Assert.Equal(DeletedKept, graph.Find("[data-graph-arrangement-notice]").TextContent.Trim()));
        graph.WaitForAssertion(() => Assert.Contains(api.Requests, request => request == new TraversalRequest(Hub, "outgoing", 1, false)));
        graph.WaitForAssertion(() => Assert.DoesNotContain("Loading the arrangement…", graph.Markup));
        Assert.DoesNotContain("Could not load", graph.Markup);
        Assert.DoesNotContain("no longer exists", graph.Markup);
        Assert.NotEmpty(graph.FindAll("[data-graph-diagram]"));
        Assert.StartsWith("Hub ·", graph.Find("h1").TextContent);
        Assert.Null(OpenRecord(graph));
        Assert.Equal(new HeldPoint(10, 0), graph.FindComponent<GraphDiagram>().Instance.Memory!.Held[A]);
        Assert.EndsWith($"{WorkspaceLinks.Graph(Hub)}?direction=outgoing", Navigation(context).Uri);
    }

    [Fact]
    public void APickedViewDeletedBeforeItsLaterPagesLoadKeepsTheViewAsAReloadWould()          // R24, R49
    {
        var other = Record with { Id = SavedId, Name = "Other view" };
        // The open by link has one page; the picked view's page one names a later page that is gone.
        var opened = 0;
        var api = new ArrangementHandler(_ => Json(Interlocked.Increment(ref opened) == 1 ? PageOne(null) : PageOne("cursor-1", other)),
            _ => Problem(HttpStatusCode.NotFound, "arrangementNotFound"), Traverse) { List = ListOf(Summary(Record), Summary(other)) };
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupDiagram(context);
        var graph = RenderArrangement(context);
        graph.WaitForAssertion(() => Assert.Equal("Ordering view · 2 views", graph.Find("details[data-view-picker] > summary").TextContent.Trim()));
        graph.Find("details[data-view-picker] > summary").Click();

        PickerEntry(graph, "Other view").Click();

        graph.WaitForAssertion(() => Assert.Equal(DeletedKept, graph.Find("[data-graph-arrangement-notice]").TextContent.Trim()));
        Assert.Equal(new[] { $"/api/arrangements/{ArrangementId:D}/open", $"/api/arrangements/{SavedId:D}/open", $"/api/arrangements/{SavedId:D}/open" },
            api.OpenPaths);
        Assert.DoesNotContain("Could not load", graph.Markup);
        Assert.DoesNotContain("no longer exists", graph.Markup);
        Assert.NotEmpty(graph.FindAll("[data-graph-diagram]"));
        Assert.Null(OpenRecord(graph));
        graph.WaitForAssertion(() => Assert.EndsWith($"{WorkspaceLinks.Graph(Hub)}?direction=outgoing", Navigation(context).Uri));
    }

    [Fact]
    public void AViewGoneWhenPickedWhileTheOpenOnesPagesLoadLeavesReloadToFinishOpeningIt()   // B9, R49
    {
        var lastPage = new ManualResetEventSlim();
        var opened = 0;
        var gone = Summary(Record with { Id = SavedId, Name = "Gone view" });
        var api = new ArrangementHandler(
            _ => Interlocked.Increment(ref opened) == 2 ? Problem(HttpStatusCode.NotFound, "arrangementNotFound") : Json(PageOne()),
            _ =>
            {
                lastPage.Wait(TimeSpan.FromSeconds(10));
                return Json(PageTwo());
            }, Traverse) { List = ListOf(Summary(Record), gone) };
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupDiagram(context);
        var graph = RenderArrangement(context);
        Assert.True(SpinWait.SpinUntil(() => api.Opens.Count == 2, TimeSpan.FromSeconds(5)));
        graph.WaitForAssertion(() => Assert.Equal("Ordering view · 2 views", graph.Find("details[data-view-picker] > summary").TextContent.Trim()));
        graph.Find("details[data-view-picker] > summary").Click();

        PickerEntry(graph, "Gone view").Click();

        graph.WaitForAssertion(() => Assert.Equal("That view no longer exists.", graph.Find("[data-graph-arrangement-notice]").TextContent.Trim()));
        Assert.Equal(ArrangementId, OpenRecord(graph)?.Id);
        // Choosing the view stopped the open arrangement's later pages, so Reload finishes opening it before it can be saved.
        AssertSaveWithheld(graph, "Reload to finish opening the arrangement before saving.");
        lastPage.Set();
        Button(graph, "Reload").Click();
        WaitUntilOpened(graph);
        AssertSaveOffered(graph);
        Assert.Equal(ArrangementId, OpenRecord(graph)?.Id);
    }

    // B7: Reset layout with undo pending, then a replaced held map, leaves nothing to undo.
    private IRenderedComponent<GraphExplorer> ResetOnAnOpenArrangement(BunitContext context, ArrangementHandler api)
    {
        GraphTestContext.SetupDiagram(context);
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);
        Button(graph, "Reset layout").Click();
        Button(graph, "Undo reset");
        return graph;
    }

    [Fact]
    public void PickingAViewAfterAResetForgetsTheUndoAndResetLayoutStillClearsHeld()
    {
        var other = Record with { Id = SavedId, Name = "Other view" };
        var opened = 0;
        var api = new ArrangementHandler(_ => Json(Interlocked.Increment(ref opened) == 1 ? PageOne() : PageOne(null, other)), _ => Json(PageTwo()), Traverse) { List = ListOf(Summary(Record), Summary(other)) };
        using var context = GraphTestContext.Create(api);
        var graph = ResetOnAnOpenArrangement(context, api);
        var memory = graph.FindComponent<GraphDiagram>().Instance.Memory!;
        graph.Find("details[data-view-picker] > summary").Click();

        PickerEntry(graph, "Other view").Click();
        // The reset left the open arrangement's positions unheld, so leaving it asks first (B15).
        graph.WaitForElement("dialog[data-graph-unsaved-dialog] button[data-graph-unsaved-discard]").Click();

        graph.WaitForAssertion(() => Assert.Equal(SavedId, OpenRecord(graph)?.Id));
        graph.WaitForAssertion(() => Assert.DoesNotContain(graph.FindAll("button"), b => b.TextContent.Trim() == "Undo reset"));
        Button(graph, "Reset layout").Click();
        graph.WaitForAssertion(() => Assert.Empty(memory.Held));
    }

    [Fact]
    public void AutomaticPlacementAfterAResetForgetsTheUndo()
    {
        var api = new ArrangementHandler(_ => Json(PageOne()), _ => Json(PageTwo()), Traverse) { List = ListOf(Summary(Record)) };
        using var context = GraphTestContext.Create(api);
        var graph = ResetOnAnOpenArrangement(context, api);
        graph.Find("details[data-view-picker] > summary").Click();

        Button(graph, "Automatic placement").Click();
        // The reset left the open arrangement's positions unheld, so leaving it asks first (B15).
        graph.WaitForElement("dialog[data-graph-unsaved-dialog] button[data-graph-unsaved-discard]").Click();

        graph.WaitForAssertion(() => Assert.Null(OpenRecord(graph)));
        Assert.DoesNotContain(graph.FindAll("button"), b => b.TextContent.Trim() == "Undo reset");
    }

    [Fact]
    public void ResetLayoutKeepsTheOpenArrangementItsAddressAndCallsNoArrangementRoute()
    {
        var api = new ArrangementHandler(_ => Json(PageOne()), _ => Json(PageTwo()), Traverse) { List = ListOf(Summary(Record), Summary(Record with { Id = SavedId })) };
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupDiagram(context);
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);
        var uri = Navigation(context).Uri;
        var opens = api.OpenPaths.Count;
        var listed = api.Listed.Count;

        Button(graph, "Reset layout").Click();
        Button(graph, "Undo reset");

        Assert.Equal(ArrangementId, OpenRecord(graph)?.Id);
        Assert.Equal(uri, Navigation(context).Uri);
        Assert.Equal(opens, api.OpenPaths.Count);
        Assert.Equal(listed, api.Listed.Count);
        Assert.Empty(api.Saves);
    }

    [Fact]
    public async Task ASaveAnsweringAfterAResetStillAppliesItsVersionAndTheResetWinsOnScreen()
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
        FakeDrawing(GraphTestContext.SetupDiagram(context), (Hub, 1, 1), (A, 2, 2), (B, 3, 3), (C, 4, 4));
        var graph = RenderArrangement(context);
        WaitUntilOpened(graph);
        var memory = graph.FindComponent<GraphDiagram>().Instance.Memory!;

        Button(graph, "Save").Click();
        graph.WaitForAssertion(() => Assert.Single(api.Saves));
        Button(graph, "Reset layout").Click();
        graph.WaitForAssertion(() => Assert.Empty(memory.Held));
        gate.Set();

        graph.WaitForAssertion(() => Assert.Equal(2, OpenRecord(graph)?.Version));
        Assert.Empty(memory.Held);
        gate.Set();
        Button(graph, "Save").Click();
        graph.WaitForAssertion(() => Assert.Equal(2, api.Saves.Count));
        Assert.Equal(2, api.Saves.Last().Changes.ExpectedVersion);
        await Task.CompletedTask;
    }

    private static AngleSharp.Dom.IElement PickerEntry(IRenderedComponent<GraphExplorer> graph, string name)
    {
        graph.WaitForElement("details[data-view-picker][open]");
        return graph.FindAll("details[data-view-picker] ul[role=list] > li > button")
            .Single(button => (button.QuerySelector("[data-view-name]")?.TextContent ?? button.TextContent.Trim()) == name);
    }

    [Fact]
    public async Task TheClientOpensAnEntityAndListsArrangementsOnTheirRoutes()                 // R46
    {
        var calls = new List<(HttpMethod Method, string PathAndQuery, string? Body)>();
        var handler = new RecordingHandler(async request =>
        {
            calls.Add((request.Method, request.RequestUri!.PathAndQuery,
                request.Content is null ? null : await request.Content.ReadAsStringAsync()));
            return request.Method == HttpMethod.Get ? Json(new ArrangementPage([], "next")) : Json(Chosen(Record));
        });
        using var client = new WorkspaceClient(new HttpClient(handler) { BaseAddress = new Uri("https://workspace.test") });

        Assert.Equal(ArrangementId, (await client.OpenForEntity(Hub, CancellationToken.None)).Chosen);
        Assert.Equal("next", (await client.ListArrangements(focus: A, limit: 100)).NextCursor);
        await client.ListArrangements("team view", cursor: "c/1");
        await client.ListArrangements();

        Assert.Equal((HttpMethod.Post, "/api/arrangements/open"), (calls[0].Method, calls[0].PathAndQuery));
        Assert.Equal(new OpenForEntityRequest(Hub), JsonSerializer.Deserialize<OpenForEntityRequest>(calls[0].Body!, WorkspaceJson.Options));
        Assert.Equal(new[]
        {
            $"/api/arrangements?focus={Uri.EscapeDataString(A.StorageKey)}&limit=100",
            "/api/arrangements?q=team%20view&cursor=c%2F1",
            "/api/arrangements"
        }, calls.Skip(1).Select(call => call.PathAndQuery));
        Assert.All(calls.Skip(1), call => Assert.Equal(HttpMethod.Get, call.Method));
    }

    // ---- Task 22: the change notice and an unavailable focus (B24, B30, R53) ----

    private const string EntitiesChanged = "This arrangement's entities have changed since it was saved.";
    private const string FocusGone = "This arrangement's focus is no longer available.";

    private static string ChangeNotice(IRenderedComponent<GraphExplorer> graph) =>
        graph.Find("[data-graph-arrangement-change]").TextContent.Trim();

    private static ArrangementOpenPage LastPage(ArrangementChange? change) => PageTwo() with { Change = change };

    // Page one of an arrangement whose focus is gone: the record, nothing to draw, and no later page (B24).
    private static ArrangementOpenPage FocusUnavailablePage(ArrangementRecord? record = null) =>
        new("snapshot", record ?? Record, [], [], [], null, Change: new(true, 1), FocusUnavailable: true);

    [Theory]
    [InlineData(true, 2, EntitiesChanged + " 2 saved entities are no longer available.")]
    [InlineData(true, 1, EntitiesChanged + " 1 saved entity is no longer available.")]
    [InlineData(true, 0, EntitiesChanged)]
    [InlineData(false, 0, "")]
    public void TheLastPageSaysWhetherTheArrangementsEntitiesChanged(bool changed, int unavailable, string expected) // B30, R53
    {
        var lastPage = new ManualResetEventSlim();
        var api = new ArrangementHandler(_ => Json(PageOne() with { Change = null }), _ =>
        {
            lastPage.Wait(TimeSpan.FromSeconds(10));
            return Json(LastPage(new(changed, unavailable)));
        }, Traverse);
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupDiagram(context);

        var graph = RenderArrangement(context);

        // Page one is drawn, but only the last page says what changed.
        graph.WaitForAssertion(() => Assert.NotEmpty(graph.FindAll("[data-graph-diagram]")));
        Assert.Equal("", ChangeNotice(graph));
        lastPage.Set();
        WaitUntilOpened(graph);
        graph.WaitForAssertion(() => Assert.Equal(expected, ChangeNotice(graph)));
        var notice = graph.Find("[data-graph-arrangement-change]");
        Assert.Equal("status", notice.GetAttribute("role"));
        Assert.Equal("polite", notice.GetAttribute("aria-live"));
        // Its own line: the arrangement notice beside it is untouched.
        Assert.Equal("", graph.Find("[data-graph-arrangement-notice]").TextContent.Trim());
        Assert.Empty(graph.FindAll("[data-graph-focus-unavailable]"));
    }

    [Fact]
    public void AnEntitysBestViewAndAPickedViewEachSayWhetherTheyChanged()                     // B30, R53
    {
        var other = Record with { Id = SavedId, Name = "Other view" };
        var api = new ArrangementHandler(_ => Json(PageOne(null, other) with { Change = new(true, 1) }),
            _ => throw new InvalidOperationException("No later page"), TraverseHub)
        {
            OpenBest = Choose(Chosen(Record, next: null) with { Views = [Summary(Record), Summary(other)], Change = new(true, 3) }),
            List = ListOf(Summary(Record), Summary(other))
        };
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupDiagram(context);

        var graph = RenderEntity(context);

        graph.WaitForAssertion(() => Assert.Equal($"{EntitiesChanged} 3 saved entities are no longer available.", ChangeNotice(graph)));
        graph.WaitForAssertion(() => Assert.Equal("Ordering view · 2 views", graph.Find("details[data-view-picker] > summary").TextContent.Trim()));
        graph.Find("details[data-view-picker] > summary").Click();
        PickerEntry(graph, "Other view").Click();

        graph.WaitForAssertion(() => Assert.Equal(SavedId, OpenRecord(graph)?.Id));
        graph.WaitForAssertion(() => Assert.Equal($"{EntitiesChanged} 1 saved entity is no longer available.", ChangeNotice(graph)));
    }

    [Fact]
    public void ReloadOpensTheArrangementAgainAndSaysAfreshWhetherItChanged()                   // B30, R53
    {
        var opened = 0;
        var api = new ArrangementHandler(
            _ => Json(PageOne(null) with { Change = Interlocked.Increment(ref opened) == 1 ? new(true, 2) : new(false, 0) }),
            _ => throw new InvalidOperationException("No later page"), StaleAtTheHub);
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupDiagram(context);
        var graph = RenderArrangement(context);
        graph.WaitForAssertion(() => Assert.Equal($"{EntitiesChanged} 2 saved entities are no longer available.", ChangeNotice(graph)));
        graph.WaitForAssertion(() => Assert.Equal("These graph results have changed.", Status(graph)));

        Button(graph, "Reload").Click();

        graph.WaitForAssertion(() => Assert.Equal(2, api.Opens.Count));
        graph.WaitForAssertion(() => Assert.Equal("", ChangeNotice(graph)));
    }

    [Theory]
    [InlineData("follow")]
    [InlineData("direction")]
    [InlineData("automatic")]
    [InlineData("save")]
    public async Task TheChangeNoticeStaysUntilTheReaderLeavesTheSavedView(string leave)          // B30, R53
    {
        var api = new ArrangementHandler(_ => Json(PageOne(null) with { Change = new(true, 2) }),
            _ => throw new InvalidOperationException("No later page"), Traverse) { List = ListOf(Summary(Record)) };
        using var context = GraphTestContext.Create(api);
        var canvas = GraphTestContext.SetupDiagram(context);
        FakeDrawing(canvas, (Hub, 0, 0), (A, 10, 0));
        var graph = RenderArrangement(context);
        graph.WaitForAssertion(() => Assert.Equal($"{EntitiesChanged} 2 saved entities are no longer available.", ChangeNotice(graph)));
        graph.WaitForAssertion(() => Assert.NotNull(OpenRecord(graph)));

        switch (leave)
        {
            case "follow":
                await Follow(graph, A);
                break;
            case "direction":
                graph.Find("select[aria-label=Direction]").Change("incoming");
                break;
            case "automatic":
                graph.Find("details[data-view-picker] > summary").Click();
                PickerEntry(graph, "Automatic placement").Click();
                break;
            case "save":
                Button(graph, "Save").Click();
                break;
        }

        graph.WaitForAssertion(() => Assert.Equal("", ChangeNotice(graph)));
    }

    [Fact]
    public async Task ALastPageLandingAfterAFollowDoesNotSayTheChanges()                          // B30, R53
    {
        var lastPage = new ManualResetEventSlim();
        var api = new ArrangementHandler(_ => Json(PageOne()),
            _ => { lastPage.Wait(TimeSpan.FromSeconds(10)); return Json(LastPage(new(true, 0))); }, Traverse);
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupDiagram(context);
        var graph = RenderArrangement(context);
        Assert.True(SpinWait.SpinUntil(() => api.Opens.Count == 2, TimeSpan.FromSeconds(5)));
        await Follow(graph, A);
        graph.WaitForAssertion(() => Assert.StartsWith("A ·", graph.Find("h1").TextContent));

        lastPage.Set();

        graph.WaitForAssertion(() => Assert.Equal(new[] { Hub, A, B, C },
            graph.FindComponent<GraphDiagram>().Instance.Exploration.Arrival));
        var lifecycle = typeof(GraphExplorer).GetField("lifecycle",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(graph.Instance)!;
        var paged = lifecycle.GetType().GetProperty("ArrangementPaged")!;
        Assert.True(SpinWait.SpinUntil(() => GraphTestContext.OnRenderer(context, () => (bool)paged.GetValue(lifecycle)!),
            TimeSpan.FromSeconds(5)));
        await Task.Delay(200);
        Assert.Equal("", ChangeNotice(graph));
    }

    [Fact]
    public void AnArrangementDeletedElsewhereForgetsTheChangeNotice()                       // B30, R24, R53
    {
        var opens = 0;
        var api = new ArrangementHandler(
            _ => Interlocked.Increment(ref opens) == 1 ? Json(PageOne(null) with { Change = new(true, 2) })
                : Problem(HttpStatusCode.NotFound, "arrangementNotFound"),
            _ => throw new InvalidOperationException("No later page"),
            StaleAtTheHub) { List = ListOf(Summary(Record)) };
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupDiagram(context);
        var graph = RenderArrangement(context);
        graph.WaitForAssertion(() => Assert.Equal($"{EntitiesChanged} 2 saved entities are no longer available.", ChangeNotice(graph)));
        graph.WaitForAssertion(() => Assert.Equal("These graph results have changed.", Status(graph)));

        Button(graph, "Reload").Click();

        graph.WaitForAssertion(() => Assert.Equal(DeletedKept, graph.Find("[data-graph-arrangement-notice]").TextContent.Trim()));
        Assert.Equal("", ChangeNotice(graph));
    }

    [Fact]
    public void AnArrangementWhoseFocusIsGoneSaysSoDrawsNothingAndOffersDelete()                // B24
    {
        var api = new ArrangementHandler(_ => Json(FocusUnavailablePage()), _ => throw new InvalidOperationException("No later page"))
            { List = ListOf(Summary(Record)) };
        using var context = GraphTestContext.Create(api);
        var canvas = GraphTestContext.SetupDiagram(context);

        var graph = RenderArrangement(context);

        graph.WaitForAssertion(() => Assert.Equal(FocusGone, graph.Find("[data-graph-focus-unavailable]").TextContent.Trim()));
        Assert.Equal("alert", graph.Find("[data-graph-focus-unavailable]").GetAttribute("role"));
        Assert.Empty(graph.FindAll("[data-graph-diagram]"));
        Assert.Empty(GraphTestContext.Invocations(context, canvas, "render"));
        Assert.Empty(api.Requests);
        Assert.Single(api.Opens);
        // The focus message covers it: no change notice as well.
        Assert.Equal("", ChangeNotice(graph));
        Assert.NotNull(graph.Find("a[href='./']"));
        Assert.Empty(graph.FindAll("button[data-graph-retry]"));
        // The arrangement is open, so whoever may change it can delete it; there is no graph to save.
        Assert.Equal(ArrangementId, OpenRecord(graph)?.Id);
        var offered = Offered(graph);
        Assert.Contains("Delete", offered);
        Assert.DoesNotContain("Save", offered);
        Assert.DoesNotContain("Save as", offered);
        Assert.DoesNotContain("Reload", offered);
        Assert.False(graph.Find("button[data-arrangement-delete]").HasAttribute("disabled"));
        // The picker still lists the views of its focus.
        graph.WaitForAssertion(() => Assert.Equal("Ordering view · 1 view", graph.Find("details[data-view-picker] > summary").TextContent.Trim()));
        Assert.Equal(new[] { Hub }, ListedFocuses(api));

        Button(graph, "Delete").Click();
        graph.WaitForElement("button[data-arrangement-confirm-delete]").Click();

        graph.WaitForAssertion(() => Assert.Equal("Deleted “Ordering view”.", ArrangementStatus(graph)));
        Assert.Equal($"/api/arrangements/{ArrangementId:D}/delete", Assert.Single(api.Deletes).Path);
        Assert.Null(OpenRecord(graph));
        Assert.Empty(GraphTestContext.Invocations(context, canvas, "render"));
    }

    // The picker's summary was the last element given focus.
    private static void AssertPickerSummaryFocused(BunitContext context, IRenderedComponent<GraphExplorer> graph)
    {
        var picker = graph.FindComponent<ViewPicker>().Instance;
        var expected = ((Microsoft.AspNetCore.Components.ElementReference)typeof(ViewPicker)
            .GetField("summary", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(picker)!).Id;
        Assert.False(string.IsNullOrEmpty(expected));
        graph.WaitForAssertion(() => Assert.Equal(expected, GraphTestContext.LastFocused(context)));
    }

    [Fact]
    public void DeletingAnArrangementWhoseFocusIsGoneKeepsFocusOnThePickerAndTheAddressLoadable() // B24, Q5
    {
        var api = new ArrangementHandler(_ => Json(FocusUnavailablePage()), _ => throw new InvalidOperationException("No later page"))
            { List = ListOf(Summary(Record)) };
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupDiagram(context);
        var graph = RenderArrangement(context);
        graph.WaitForAssertion(() => Assert.Equal(FocusGone, graph.Find("[data-graph-focus-unavailable]").TextContent.Trim()));

        Button(graph, "Delete").Click();
        graph.WaitForElement("button[data-arrangement-confirm-delete]").Click();

        graph.WaitForAssertion(() => Assert.Equal("Deleted “Ordering view”.", ArrangementStatus(graph)));
        // Q5: with no Save as to take it, focus goes to the picker rather than the page body.
        AssertPickerSummaryFocused(context, graph);
        // The alert described the arrangement, which is gone; search is still offered.
        Assert.Empty(graph.FindAll("[data-graph-focus-unavailable]"));
        Assert.NotNull(graph.Find("a[href='./']"));
        // The address is left as it was rather than naming a graph that cannot load.
        Assert.Empty(Navigation(context).History);
    }

    [Fact]
    public void WithoutAGraphThePickerOffersNoAutomaticPlacement()                               // B24
    {
        var api = new ArrangementHandler(_ => Json(FocusUnavailablePage()), _ => throw new InvalidOperationException("No later page"))
            { List = ListOf(Summary(Record)) };
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupDiagram(context);
        var graph = RenderArrangement(context);
        graph.WaitForAssertion(() => Assert.Equal("Ordering view · 1 view", graph.Find("details[data-view-picker] > summary").TextContent.Trim()));

        graph.Find("details[data-view-picker] > summary").Click();

        graph.WaitForElement("details[data-view-picker][open]");
        Assert.DoesNotContain("Automatic placement", graph.FindAll("details[data-view-picker] ul[role=list] button").Select(button => button.TextContent.Trim()));
        Assert.Empty(api.Requests);
    }

    [Fact]
    public void APickedViewWhoseFocusIsGoneMovesFocusToThePickerAndHoldsItsOwnPositions()       // B24, Q5
    {
        var other = Record with { Id = SavedId, Name = "Other view", Positions = [new(Hub, 5, 5), new(B, 7, 7)] };
        var opened = 0;
        var api = new ArrangementHandler(
            _ => Json(Interlocked.Increment(ref opened) == 1 ? PageOne(null) : FocusUnavailablePage(other)),
            _ => throw new InvalidOperationException("No later page"), Traverse) { List = ListOf(Summary(Record), Summary(other)) };
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupDiagram(context);
        var graph = RenderArrangement(context);
        graph.WaitForAssertion(() => Assert.Equal("Ordering view · 2 views", graph.Find("details[data-view-picker] > summary").TextContent.Trim()));
        graph.Find("details[data-view-picker] > summary").Click();

        PickerEntry(graph, "Other view").Click();

        graph.WaitForAssertion(() => Assert.Equal(FocusGone, graph.Find("[data-graph-focus-unavailable]").TextContent.Trim()));
        Assert.Equal(SavedId, OpenRecord(graph)?.Id);
        AssertPickerSummaryFocused(context, graph);
        // As any open does, the held positions are the open arrangement's own (B14).
        var memory = (LayoutMemory)typeof(GraphExplorer).GetField("memory",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(graph.Instance)!;
        Assert.Equal(new Dictionary<PublishedKey, HeldPoint> { [Hub] = new(5, 5), [B] = new(7, 7) }, memory.Held.ToDictionary());
    }

    [Fact]
    public void ReloadingWhileMaximisedIntoAGoneFocusLeavesTheFrameWithoutSayingTheGraphWasRestored() // B24, Q5
    {
        var opened = 0;
        var api = new ArrangementHandler(
            _ => Json(Interlocked.Increment(ref opened) == 1 ? PageOne(null) : FocusUnavailablePage()),
            _ => throw new InvalidOperationException("No later page"), StaleAtTheHub) { List = ListOf(Summary(Record)) };
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupDiagram(context);
        var graph = RenderArrangement(context);
        graph.WaitForAssertion(() => Assert.Equal("These graph results have changed.", Status(graph)));
        Button(graph, "Maximise").Click();
        graph.WaitForAssertion(() => Assert.Equal("true", graph.Find(".graph-explorer").GetAttribute("data-graph-maximised")));

        Button(graph, "Reload").Click();

        graph.WaitForAssertion(() => Assert.Equal(FocusGone, graph.Find("[data-graph-focus-unavailable]").TextContent.Trim()));
        graph.WaitForAssertion(() => Assert.Equal("false", graph.Find(".graph-explorer").GetAttribute("data-graph-maximised")));
        Assert.Equal("", graph.Find("[data-graph-frame-status]").TextContent.Trim());
        // The Reload button that had focus has gone, so focus moves to the picker rather than the page body.
        AssertPickerSummaryFocused(context, graph);
    }

    [Fact]
    public void AnArrangementWhoseFocusIsGoneOnlyOffersDeleteToWhoeverMayChangeIt()            // B24
    {
        var api = new ArrangementHandler(_ => Json(FocusUnavailablePage(SharedRecord with { CanChange = false })),
            _ => throw new InvalidOperationException("No later page"));
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupDiagram(context);

        var graph = RenderArrangement(context);

        graph.WaitForAssertion(() => Assert.Equal(FocusGone, graph.Find("[data-graph-focus-unavailable]").TextContent.Trim()));
        Assert.DoesNotContain("Delete", Offered(graph));
        Assert.DoesNotContain("Save as", Offered(graph));
    }

    [Fact]
    public void AViewGoneWhenPickedBesideAnUnavailableFocusKeepsThatArrangementOpen()          // B24, R49
    {
        var gone = Summary(Record with { Id = SavedId, Name = "Gone view" });
        var opened = 0;
        var api = new ArrangementHandler(
            _ => Interlocked.Increment(ref opened) == 1 ? Json(FocusUnavailablePage()) : Problem(HttpStatusCode.NotFound, "arrangementNotFound"),
            _ => throw new InvalidOperationException("No later page")) { List = ListOf(Summary(Record), gone) };
        using var context = GraphTestContext.Create(api);
        GraphTestContext.SetupDiagram(context);
        var graph = RenderArrangement(context);
        graph.WaitForAssertion(() => Assert.Equal("Ordering view · 2 views", graph.Find("details[data-view-picker] > summary").TextContent.Trim()));
        graph.Find("details[data-view-picker] > summary").Click();

        PickerEntry(graph, "Gone view").Click();

        graph.WaitForAssertion(() => Assert.Equal("That view no longer exists.", graph.Find("[data-graph-arrangement-notice]").TextContent.Trim()));
        Assert.Equal(ArrangementId, OpenRecord(graph)?.Id);
        Assert.Equal(FocusGone, graph.Find("[data-graph-focus-unavailable]").TextContent.Trim());
        Assert.DoesNotContain("This arrangement no longer exists.", graph.Markup);
        Assert.Contains("Delete", Offered(graph));
        Assert.Empty(Navigation(context).History);
    }

    [Fact]
    public async Task ReloadingAnArrangementWhoseFocusHasGoneClearsTheGraphAndKeepsTheHeldPositions() // B24
    {
        var opened = 0;
        var api = new ArrangementHandler(
            _ => Json(Interlocked.Increment(ref opened) == 1 ? PageOne(null) with { Change = new(true, 2) } : FocusUnavailablePage()),
            _ => throw new InvalidOperationException("No later page"), StaleAtTheHub);
        using var context = GraphTestContext.Create(api);
        var canvas = GraphTestContext.SetupDiagram(context);
        var graph = RenderArrangement(context);
        graph.WaitForAssertion(() => Assert.Equal("These graph results have changed.", Status(graph)));
        await Move(graph, A, 99, 98);
        var renders = GraphTestContext.Invocations(context, canvas, "render").Length;

        Button(graph, "Reload").Click();

        graph.WaitForAssertion(() => Assert.Equal(FocusGone, graph.Find("[data-graph-focus-unavailable]").TextContent.Trim()));
        Assert.Empty(graph.FindAll("[data-graph-diagram]"));
        Assert.Equal(renders, GraphTestContext.Invocations(context, canvas, "render").Length);
        Assert.Equal("", ChangeNotice(graph));
        Assert.Contains("Delete", Offered(graph));
        Assert.DoesNotContain("Back", Offered(graph));
        var memory = (LayoutMemory)typeof(GraphExplorer).GetField("memory",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(graph.Instance)!;
        Assert.Equal(new HeldPoint(99, 98), memory.Held[A]);
        Assert.Equal(new HeldPoint(0, 0), memory.Held[Hub]);
    }

    private static string[] Offered(IRenderedComponent<GraphExplorer> graph) =>
        graph.FindAll("button").Select(button => button.TextContent.Trim()).ToArray();

    // Save and Save as are offered but refuse, and the reason says how to finish opening the arrangement.
    private static void AssertSaveWithheld(IRenderedComponent<GraphExplorer> graph, string reason)
    {
        graph.WaitForAssertion(() => Assert.Equal(reason, graph.Find("[data-arrangement-unfinished]").TextContent.Trim()));
        Assert.True(graph.Find("button[data-arrangement-save]").HasAttribute("disabled"));
        Assert.True(graph.Find("button[data-arrangement-save-as]").HasAttribute("disabled"));
    }

    private static void AssertSaveOffered(IRenderedComponent<GraphExplorer> graph)
    {
        graph.WaitForAssertion(() => Assert.Empty(graph.FindAll("[data-arrangement-unfinished]")));
        Assert.False(graph.Find("button[data-arrangement-save]").HasAttribute("disabled"));
        Assert.False(graph.Find("button[data-arrangement-save-as]").HasAttribute("disabled"));
    }

    // Page two is stale the first time it is asked for, and fine after a Reload.
    private static Func<OpenArrangementRequest, HttpResponseMessage> StaleOnce()
    {
        var calls = 0;
        return _ => Interlocked.Increment(ref calls) == 1 ? Problem(HttpStatusCode.Conflict, "staleCursor") : Json(PageTwo());
    }

    // The last element given focus through ElementReference.FocusAsync is the controls' button the selector names, and it
    // can take focus (it is not disabled). bUnit leaves the reference id off elements kept from an earlier render, so the
    // reference is read from the component. Focus is given after a render and nothing renders after it, so this polls.
    private static void AssertFocusedLast(BunitContext context, IRenderedComponent<GraphExplorer> graph, string selector)
    {
        var field = selector switch
        {
            "button[data-arrangement-save-as]" => "saveAsButton",
            "button[data-arrangement-save-as-shared]" => "saveAsSharedButton",
            "button[data-arrangement-save]" => "saveButton",
            "button[data-arrangement-rename]" => "renameButton",
            "button[data-arrangement-delete]" => "deleteButton",
            "button[data-arrangement-pick-another]" => "pickAnotherButton",
            _ => throw new ArgumentException(selector)
        };
        var controls = graph.FindComponent<ArrangementControls>().Instance;
        var expected = ((Microsoft.AspNetCore.Components.ElementReference)typeof(ArrangementControls)
            .GetField(field, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(controls)!).Id;
        Assert.False(string.IsNullOrEmpty(expected));
        graph.WaitForAssertion(() => Assert.Equal(expected, GraphTestContext.LastFocused(context)));
        Assert.False(graph.Find(selector).HasAttribute("disabled"));
    }

    private static void SaveAs(IRenderedComponent<GraphExplorer> graph, string name)
    {
        Button(graph, "Save as").Click();
        graph.WaitForElement("dialog[data-arrangement-name-dialog] input").Change(name);
        graph.Find("dialog[data-arrangement-name-dialog] form").Submit();
    }

    private static void WaitUntilOpened(IRenderedComponent<GraphExplorer> graph)
    {
        graph.WaitForAssertion(() => Assert.Equal(4, graph.FindComponent<GraphDiagram>().Instance.Exploration.Arrival.Count));
        graph.WaitForAssertion(() => Assert.DoesNotContain("Loading the arrangement…", graph.Markup));
    }

    private static string ArrangementStatus(IRenderedComponent<GraphExplorer> graph) =>
        graph.Find("[data-arrangement-status]").TextContent.Trim();

    private static BunitNavigationManager Navigation(BunitContext context) =>
        Assert.IsType<BunitNavigationManager>(context.Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>());

    private static string Link(BunitContext context, Guid id) =>
        $"{context.Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().BaseUri}graph/arrangement/{id:D}";

    // The diagram module's model positions and centred view, as the renderer would report them.
    private static void FakeDrawing(BunitJSModuleInterop canvas, params (PublishedKey Key, double X, double Y)[] drawn)
    {
        canvas.Setup<Dictionary<string, GraphDiagram.GraphPoint>>("modelPositions")
            .SetResult(drawn.ToDictionary(node => WorkspaceLinks.GraphNodeId(node.Key), node => new GraphDiagram.GraphPoint(node.X, node.Y)));
        canvas.Setup<ArrangementViewport>("captureView").SetResult(CapturedView);
    }

    private static HttpResponseMessage Created() => Json(new ArrangementSaved(SavedId, 1, 1), HttpStatusCode.Created);

    private static Task<HttpResponseMessage> TraverseHub(TraversalRequest request, CancellationToken token) =>
        request.Start == Hub
            ? Task.FromResult(Json(new TraversalResult("snapshot",
                [new TraversalPath([Step(Hub, A, "hands off")]), new TraversalPath([Step(Hub, B, "ships")])], [], false,
                [Entity(Hub), Entity(A), Entity(B)])))
            : Traverse(request, token);

    private static Task<HttpResponseMessage> Traverse(TraversalRequest request, CancellationToken _) =>
        Task.FromResult(Json(new TraversalResult("snapshot", [], [], false, [Entity(request.Start)])));

    // Expansion of the hub after the last page finds the results changed, so the view is out of date and offers Reload.
    private static Task<HttpResponseMessage> StaleAtTheHub(TraversalRequest request, CancellationToken token) =>
        request.Start == Hub ? Task.FromResult(Problem(HttpStatusCode.Conflict, "staleCursor")) : Traverse(request, token);

    private static Task Follow(IRenderedComponent<GraphExplorer> graph, PublishedKey key)
    {
        var diagram = graph.FindComponent<GraphDiagram>().Instance;
        return graph.InvokeAsync(() => diagram.FollowGraphNode(WorkspaceLinks.GraphNodeId(key)));
    }

    private static Task Move(IRenderedComponent<GraphExplorer> graph, PublishedKey key, double x, double y)
    {
        var diagram = graph.FindComponent<GraphDiagram>().Instance;
        return graph.InvokeAsync(() => diagram.NodesMoved([new GraphDiagram.MovedNode(WorkspaceLinks.GraphNodeId(key), x, y)]));
    }

    private static IRenderedComponent<GraphExplorer> RenderArrangement(BunitContext context) =>
        context.Render<GraphExplorer>(args => args.Add(component => component.Id, ArrangementId));

    private static string Status(IRenderedComponent<GraphExplorer> graph) => graph.Find("[data-graph-expansion]").TextContent;

    private static JsonElement Model(BunitContext context, BunitJSModuleInterop canvas, int index) =>
        JsonSerializer.SerializeToElement(GraphTestContext.Invocations(context, canvas, "render")[index].Arguments[0], new JsonSerializerOptions(JsonSerializerDefaults.Web));

    private static TraversalEntity Entity(PublishedKey key) =>
        new(key, key.Identifier[(key.Identifier.IndexOf('#') + 1)..], Provenance(key), true, ContributionPage.Empty);

    private static Provenance Provenance(PublishedKey key) => new(key, "commit", "snapshot", null, []);

    private static TraversalStep Step(PublishedKey from, PublishedKey to, string label)
    {
        PublishedKey edge = new(from.SourceId, "assertion", $"https://example.test/edges/{label.Replace(' ', '-')}");
        return new(edge, null, from, to, label, "outgoing", "published", Provenance(edge));
    }

    // Answers the first open request with `first` and each later one with `next`; a Reload starts from `first` again.
    private sealed class ArrangementHandler(
        Func<OpenArrangementRequest, HttpResponseMessage> first,
        Func<OpenArrangementRequest, HttpResponseMessage> next,
        Func<TraversalRequest, CancellationToken, Task<HttpResponseMessage>>? traverse = null)
        : ReadHandler(traverse ?? ((request, _) => throw new InvalidOperationException($"Unexpected traversal of {request.Start}")))
    {
        public ConcurrentQueue<OpenArrangementRequest> Opens { get; } = new();
        public ConcurrentQueue<string> OpenPaths { get; } = new();
        public ConcurrentQueue<CreateAnnotation> Notes { get; } = new();
        public ConcurrentQueue<ArrangementDraft> Drafts { get; } = new();
        public ConcurrentQueue<string> Fetches { get; } = new();
        public ConcurrentQueue<(string Path, ArrangementChanges Changes)> Saves { get; } = new();
        public ConcurrentQueue<(string Path, RenameArrangementRequest Request)> Renames { get; } = new();
        public ConcurrentQueue<(string Path, DeleteArrangementRequest Request)> Deletes { get; } = new();
        public bool CanManage { get; init; }
        public Func<ArrangementDraft, HttpResponseMessage> Create { get; init; } = _ => Created();
        public Func<ArrangementChanges, HttpResponseMessage> Save { get; init; } =
            changes => Json(new ArrangementSaved(ArrangementId, changes.ExpectedVersion + 1, 1));
        public ConcurrentQueue<(string Path, MarkDefaultRequest Request)> Marks { get; } = new();
        public ConcurrentQueue<ClearDefaultRequest> Clears { get; } = new();
        public Func<MarkDefaultRequest, HttpResponseMessage> Mark { get; init; } = _ => new HttpResponseMessage(HttpStatusCode.NoContent);
        public Func<ClearDefaultRequest, HttpResponseMessage> Clear { get; init; } = _ => new HttpResponseMessage(HttpStatusCode.NoContent);
        public Func<DeleteArrangementRequest, HttpResponseMessage> Delete { get; init; } = _ => new HttpResponseMessage(HttpStatusCode.NoContent);
        public Func<RenameArrangementRequest, HttpResponseMessage> Rename { get; init; } =
            rename => Json(new ArrangementSaved(ArrangementId, rename.ExpectedVersion + 1, 1));
        // Whether the server holds the opened arrangement as its focus's default: a successful mark or clear changes it.
        public bool ServerDefault { get; set; }
        // Answers a read of the opened arrangement in place of a shared record with ServerDefault.
        public Func<Task<HttpResponseMessage>>? Fetch { get; init; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/api/session")
                return Json(new WorkspaceSession(true, CanManage));
            // Opening an entity on its best view, not an arrangement by id (Task 19).
            if (path == "/api/arrangements/open")
                return await base.SendAsync(request, token);
            if (path == "/api/arrangements" && request.Method == HttpMethod.Post)
            {
                var draft = (await request.Content!.ReadFromJsonAsync<ArrangementDraft>(WorkspaceJson.Options, token))!;
                Drafts.Enqueue(draft);
                return await Task.Run(() => Create(draft), token);
            }
            if (path == "/api/arrangements/defaults/clear" && request.Method == HttpMethod.Post)
            {
                var clear = (await request.Content!.ReadFromJsonAsync<ClearDefaultRequest>(WorkspaceJson.Options, token))!;
                Clears.Enqueue(clear);
                var cleared = await Task.Run(() => Clear(clear), token);
                if (cleared.IsSuccessStatusCode) ServerDefault = false;
                return cleared;
            }
            if (path.StartsWith("/api/arrangements/", StringComparison.Ordinal) && !path.EndsWith("/open", StringComparison.Ordinal))
            {
                if (request.Method == HttpMethod.Get)
                {
                    Fetches.Enqueue(path);
                    if (path == $"/api/arrangements/{ArrangementId:D}")
                        return Fetch is { } fetch ? await fetch() : Json(SharedRecord with { IsDefault = ServerDefault });
                    var last = Drafts.Last();
                    return Json(Record with { Id = SavedId, Name = last.Name, Scope = last.Scope, Focus = last.Focus,
                        Direction = last.Direction, Viewport = last.Viewport, Positions = last.Positions });
                }
                if (path.EndsWith("/default", StringComparison.Ordinal))
                {
                    var mark = (await request.Content!.ReadFromJsonAsync<MarkDefaultRequest>(WorkspaceJson.Options, token))!;
                    Marks.Enqueue((path, mark));
                    var marked = await Task.Run(() => Mark(mark), token);
                    if (marked.IsSuccessStatusCode) ServerDefault = true;
                    return marked;
                }
                if (request.Method == HttpMethod.Put)
                {
                    var changes = (await request.Content!.ReadFromJsonAsync<ArrangementChanges>(WorkspaceJson.Options, token))!;
                    Saves.Enqueue((path, changes));
                    return await Task.Run(() => Save(changes), token);
                }
                if (path.EndsWith("/rename", StringComparison.Ordinal))
                {
                    var rename = (await request.Content!.ReadFromJsonAsync<RenameArrangementRequest>(WorkspaceJson.Options, token))!;
                    Renames.Enqueue((path, rename));
                    return await Task.Run(() => Rename(rename), token);
                }
                if (path.EndsWith("/delete", StringComparison.Ordinal))
                {
                    var delete = (await request.Content!.ReadFromJsonAsync<DeleteArrangementRequest>(WorkspaceJson.Options, token))!;
                    Deletes.Enqueue((path, delete));
                    return await Task.Run(() => Delete(delete), token);
                }
            }
            if (path == "/api/contributions/annotations")
            {
                Notes.Enqueue((await request.Content!.ReadFromJsonAsync<CreateAnnotation>(WorkspaceJson.Options, token))!);
                return Json(new ContributionResult(Guid.Parse("2d9e15cf-fc79-4bc6-98e3-4def28e95432"), 1, Notes.Count));
            }
            if (request.Method != HttpMethod.Post || !path.StartsWith("/api/arrangements/", StringComparison.Ordinal) ||
                !path.EndsWith("/open", StringComparison.Ordinal))
                return await base.SendAsync(request, token);
            var open = (await request.Content!.ReadFromJsonAsync<OpenArrangementRequest>(WorkspaceJson.Options, token))!;
            Opens.Enqueue(open);
            OpenPaths.Enqueue(path);
            return await Task.Run(() => open.Cursor is null ? first(open) : next(open), token);
        }
    }

    private sealed class RecordingHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => respond(request);
    }
}
