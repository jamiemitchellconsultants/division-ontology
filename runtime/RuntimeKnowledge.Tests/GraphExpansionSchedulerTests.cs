using System.Net;
using RuntimeKnowledge.Contracts;
using RuntimeKnowledge.Web.Services;
using Xunit;

namespace RuntimeKnowledge.Tests;

public sealed class GraphExpansionSchedulerTests
{
    private static readonly PublishedKey A = Key("a");
    private static readonly PublishedKey B = Key("b");
    private static readonly PublishedKey C = Key("c");
    private static readonly PublishedKey D = Key("d");
    private static readonly PublishedKey E = Key("e");
    private static readonly PublishedKey F = Key("f");
    private static readonly PublishedKey G = Key("g");

    [Fact]
    public async Task AtMostFourReadsRunAtOnceNearestFirstWithOneHopRequests()
    {
        var api = new FakeApi();
        var scheduler = Scheduler(api);
        var graph = new GraphExploration(A, "outgoing", 1);
        await scheduler.Start(graph, A);
        Assert.Equal(new[] { A }, api.Pending.Select(r => r.Request.Start));
        api.Reply(A, Page(A, B, C, D, E, F));
        await scheduler.OfferCandidates(1, graph.Revision, [B, C, D, E, F], true);
        await scheduler.OfferCandidates(1, graph.Revision, [B, C, D, E, F], true);
        Assert.Equal(new[] { B, C, D, E }, api.Pending.Select(r => r.Request.Start));
        Assert.All(api.Pending, r => Assert.Equal(new TraversalRequest(r.Request.Start, "outgoing", 1, false), r.Request));
        Assert.Equal(5, api.Started.Count);
    }

    [Fact]
    public async Task ACloserNodeStartsBeforeAFartherOne()
    {
        var api = new FakeApi();
        var scheduler = Scheduler(api, concurrency: 1);
        var graph = new GraphExploration(A, "outgoing", 1);
        await scheduler.Start(graph, A);
        api.Reply(A, Page(A, B, F));
        await scheduler.OfferCandidates(1, graph.Revision, [B, F], true);
        api.Reply(B, Page(B, G));
        await scheduler.OfferCandidates(1, graph.Revision, [G, F], true);
        Assert.Equal(F, api.Pending.Single().Request.Start);
        api.Reply(F, Page(F));
        Assert.Equal(G, api.Pending.Single().Request.Start);
        Assert.Equal(new[] { A, B, F, G }, api.Started);
    }

    [Fact]
    public async Task ANodeSeenThroughAnotherParentIsRequestedOnce()
    {
        var api = new FakeApi();
        var scheduler = Scheduler(api, concurrency: 1);
        var graph = new GraphExploration(A, "both", 1);
        await scheduler.Start(graph, A);
        api.Reply(A, Page(A, B, C));
        await scheduler.OfferCandidates(1, graph.Revision, [B, C], true);
        api.Reply(B, Page(B, C));
        await scheduler.OfferCandidates(1, graph.Revision, [C], true);
        api.Reply(C, Page(C, B));
        await scheduler.OfferCandidates(1, graph.Revision, [B, C], true);
        Assert.Equal(new[] { A, B, C }, api.Started);
    }

    [Fact]
    public async Task ACoveredStopResumesForNewlyExposedNodesAndRevisitsIssueNoRequests()
    {
        var api = new FakeApi();
        var scheduler = Scheduler(api);
        var graph = new GraphExploration(A, "outgoing", 1);
        await scheduler.Start(graph, A);
        api.Reply(A, Page(A, B, C));
        await scheduler.OfferCandidates(1, graph.Revision, [B], true);
        api.Reply(B, Page(B));
        await scheduler.OfferCandidates(1, graph.Revision, [B], true);
        Assert.Equal(ExpansionStop.Covered, scheduler.Stop);
        await scheduler.OfferCandidates(1, graph.Revision, [C], true);
        Assert.Equal(C, api.Pending.Single().Request.Start);
        Assert.False(scheduler.Running is false);
        api.Reply(C, Page(C));
        Assert.Equal(ExpansionStop.AllReachable, scheduler.Stop);
        var log = api.Started.ToList();
        await scheduler.OfferCandidates(1, graph.Revision, [A, B, C], true);
        Assert.Equal(log, api.Started);
        Assert.Equal(1, api.Started.Count(key => key == C));
    }

    [Fact]
    public async Task MovementAloneCannotResumeFailedCappedOrOutOfDateStops()
    {
        var failing = new FakeApi();
        var scheduler = Scheduler(failing);
        var graph = new GraphExploration(A, "outgoing", 1);
        await scheduler.Start(graph, A);
        failing.Reply(A, Page(A, B, C));
        await scheduler.OfferCandidates(1, graph.Revision, [B], true);
        failing.Fail(B, new WorkspaceApiException(HttpStatusCode.ServiceUnavailable));
        Assert.Equal(ExpansionStop.Failed, scheduler.Stop);
        await scheduler.OfferCandidates(1, graph.Revision, [C], true);
        Assert.Empty(failing.Pending);

        var capped = new FakeApi();
        var capScheduler = Scheduler(capped, cap: 3);
        var capGraph = new GraphExploration(A, "outgoing", 1);
        await capScheduler.Start(capGraph, A);
        capped.Reply(A, Page(A, B, C));
        await capScheduler.OfferCandidates(1, capGraph.Revision, [B], true);
        Assert.Empty(capped.Pending);
        Assert.Equal(ExpansionStop.CapReached, capScheduler.Stop);

        var stale = new FakeApi();
        var staleScheduler = Scheduler(stale);
        var staleGraph = new GraphExploration(A, "outgoing", 1);
        await staleScheduler.Start(staleGraph, A);
        stale.Reply(A, Page(A, B, C));
        await staleScheduler.OfferCandidates(1, staleGraph.Revision, [B], true);
        stale.Reply(B, Page(B) with { SnapshotId = "s2" });
        await staleScheduler.OfferCandidates(1, staleGraph.Revision, [C], true);
        Assert.Empty(stale.Pending);
        Assert.Equal(ExpansionStop.OutOfDate, staleScheduler.Stop);
    }

    [Fact]
    public async Task DispatchReadsTheLatestEligibleSetWhenASlotFrees()
    {
        var api = new FakeApi();
        var scheduler = Scheduler(api, concurrency: 1);
        var graph = new GraphExploration(A, "outgoing", 1);
        await scheduler.Start(graph, A);
        api.Reply(A, Page(A, B, C, D));
        await scheduler.OfferCandidates(1, graph.Revision, [B], true);
        await scheduler.OfferCandidates(1, graph.Revision, [C], true);
        await scheduler.OfferCandidates(1, graph.Revision, [D], true);
        api.Reply(B, Page(B));
        Assert.Equal(D, api.Pending.Single().Request.Start);
        Assert.DoesNotContain(C, api.Started);
    }

    [Fact]
    public async Task ExpandLoadsAnUnexpandedNodeOnceWithoutGeometry()
    {
        var api = new FakeApi();
        var scheduler = Scheduler(api);
        var graph = new GraphExploration(A, "outgoing", 1);
        graph.Merge(A, Page(A, B));
        await scheduler.Start(graph, A);
        await scheduler.Expand(B);
        await scheduler.Expand(B);
        Assert.Equal(B, api.Pending.Single().Request.Start);
        api.Reply(B, Page(B));
        await scheduler.Expand(B);
        Assert.Single(api.Started);
    }

    [Fact]
    public async Task AStartWithTheEntryAlreadyMergedSendsNoEntryRequest()
    {
        var api = new FakeApi();
        var scheduler = Scheduler(api);
        var graph = new GraphExploration(A, "outgoing", 1);
        graph.Merge(A, Page(A, B, C));
        await scheduler.Start(graph, A);
        Assert.Empty(api.Started);
        await scheduler.OfferCandidates(1, graph.Revision, [B, C], true);
        Assert.Equal(new[] { B, C }, api.Pending.Select(r => r.Request.Start));
    }

    [Fact]
    public async Task ACursorBearingNodeStaysBusyAndIsNeverRequestedAutomatically()
    {
        var api = new FakeApi();
        var scheduler = Scheduler(api);
        var graph = new GraphExploration(A, "outgoing", 1);
        var stops = new List<ExpansionStop>();
        scheduler.Changed += stops.Add;
        await scheduler.Start(graph, A);
        api.Reply(A, Page(A, B, C));
        await scheduler.OfferCandidates(1, graph.Revision, [B, C], true);
        api.Reply(B, Page(B, cursor: "c1"));
        api.Reply(C, Page(C));
        await scheduler.OfferCandidates(1, graph.Revision, [B, C], true);
        Assert.Equal(ExpansionStop.Covered, scheduler.Stop);
        Assert.DoesNotContain(api.Started.Skip(3), key => key == B);

        await scheduler.LoadMore(B);
        await scheduler.LoadMore(B);
        var request = Assert.Single(api.Pending).Request;
        Assert.Equal(new TraversalRequest(B, "outgoing", 1, false, "c1"), request);
        Assert.Equal(NodeExpansion.Expanding, graph.Expansion[B]);
        api.Reply(B, Page(B));
        Assert.Equal(NodeExpansion.Expanded, graph.Expansion[B]);
        await scheduler.OfferCandidates(1, graph.Revision, [B, C], true);
        Assert.Equal(ExpansionStop.AllReachable, scheduler.Stop);
    }

    [Fact]
    public async Task NoUnexpandedNodesAtAllIsAllReachable()
    {
        var api = new FakeApi();
        var scheduler = Scheduler(api);
        var graph = new GraphExploration(A, "outgoing", 1);
        await scheduler.Start(graph, A);
        api.Reply(A, Page(A));
        Assert.Equal(ExpansionStop.AllReachable, scheduler.Stop);
        Assert.False(scheduler.Running);
    }

    [Fact]
    public async Task ReachingTheCapStopsNewReadsButKeepsEveryInFlightPage()
    {
        var api = new FakeApi();
        var scheduler = Scheduler(api, cap: 7);
        var graph = new GraphExploration(A, "outgoing", 1);
        await scheduler.Start(graph, A);
        api.Reply(A, Page(A, B, C, D, E, F));
        await scheduler.OfferCandidates(1, graph.Revision, [B, C, D, E, F], true);
        api.Reply(B, Page(B, G));
        Assert.Equal(7, graph.Nodes.Count);
        await scheduler.OfferCandidates(1, graph.Revision, [F, G], true);
        api.Reply(E, Page(E, Key("e1")));
        api.Reply(D, Page(D, Key("d1")));
        api.Reply(C, Page(C, Key("c1")));
        Assert.Equal(10, graph.Nodes.Count);
        Assert.Equal(ExpansionStop.CapReached, scheduler.Stop);
        Assert.DoesNotContain(F, api.Started);
        Assert.DoesNotContain(G, api.Started);
        await scheduler.OfferCandidates(1, graph.Revision, [F, G], true);
        Assert.Empty(api.Pending);
        Assert.Equal(ExpansionStop.CapReached, scheduler.Stop);
    }

    [Fact]
    public async Task FailuresPauseWithFailedAndRetryResumesEachOnce()
    {
        var api = new FakeApi();
        var scheduler = Scheduler(api);
        var graph = new GraphExploration(A, "outgoing", 1);
        await scheduler.Start(graph, A);
        api.Reply(A, Page(A, B, C, D));
        await scheduler.OfferCandidates(1, graph.Revision, [B, C, D], true);
        api.Fail(B, new WorkspaceApiException(HttpStatusCode.ServiceUnavailable));
        api.Fail(C, new WorkspaceApiException(HttpStatusCode.ServiceUnavailable));
        Assert.Equal(ExpansionStop.None, scheduler.Stop);
        api.Reply(D, Page(D, Key("d1")));
        Assert.Equal(ExpansionStop.Failed, scheduler.Stop);
        Assert.Equal(NodeExpansion.Failed, graph.Expansion[B]);
        Assert.Contains(Key("d1"), graph.Nodes.Keys);
        await scheduler.OfferCandidates(1, graph.Revision, [Key("d1")], true);
        Assert.Empty(api.Pending);

        await scheduler.Retry();
        await scheduler.Retry();
        Assert.Equal(new[] { B, C, Key("d1") }, api.Pending.Select(r => r.Request.Start));
        Assert.Equal(2, api.Started.Count(key => key == B));
        Assert.Equal(2, api.Started.Count(key => key == C));
        api.Reply(B, Page(B));
        api.Reply(C, Page(C));
        api.Reply(Key("d1"), Page(Key("d1")));
        Assert.Equal(2, api.Started.Count(key => key == B));
    }

    [Fact]
    public async Task ASnapshotChangeStopsOutOfDateWithoutMerging()
    {
        var api = new FakeApi();
        var scheduler = Scheduler(api);
        var graph = new GraphExploration(A, "outgoing", 1);
        await scheduler.Start(graph, A);
        api.Reply(A, Page(A, B, C));
        await scheduler.OfferCandidates(1, graph.Revision, [B, C], true);
        api.Reply(B, Page(B, Key("x")) with { SnapshotId = "s2" });
        Assert.Equal(ExpansionStop.OutOfDate, scheduler.Stop);
        Assert.True(graph.OutOfDate);
        Assert.DoesNotContain(Key("x"), graph.Nodes.Keys);
        api.Reply(C, Page(C, Key("y")));
        Assert.DoesNotContain(Key("y"), graph.Nodes.Keys);
        await scheduler.OfferCandidates(1, graph.Revision, [B, C], true);
        Assert.Empty(api.Pending);
    }

    [Fact]
    public async Task AStaleCursorOnManualPagingGoesOutOfDate()
    {
        var api = new FakeApi();
        var scheduler = Scheduler(api);
        var graph = new GraphExploration(A, "outgoing", 1);
        await scheduler.Start(graph, A);
        api.Reply(A, Page(A, cursor: "c1"));
        await scheduler.LoadMore(A);
        api.Fail(A, new WorkspaceApiException(HttpStatusCode.Conflict, "staleCursor"));
        Assert.Equal(ExpansionStop.OutOfDate, scheduler.Stop);
    }

    [Fact]
    public async Task CompletionsFromAnOlderGenerationAreDropped()
    {
        var api = new FakeApi();
        var scheduler = Scheduler(api);
        var first = new GraphExploration(A, "outgoing", 1);
        await scheduler.Start(first, A);
        api.Reply(A, Page(A, B));
        await scheduler.OfferCandidates(1, first.Revision, [B], true);
        var old = api.Pending.Single();
        var second = new GraphExploration(A, "incoming", 2);
        await scheduler.Start(second, A);
        old.Complete(Page(B, Key("late")));
        Assert.DoesNotContain(Key("late"), first.Nodes.Keys);
        Assert.DoesNotContain(Key("late"), second.Nodes.Keys);
        Assert.Equal(ExpansionStop.None, scheduler.Stop);
        Assert.Equal("incoming", api.Pending.Last().Request.Direction);
        await scheduler.OfferCandidates(1, first.Revision, [B], true);
        Assert.Equal(2, api.Started.Count(key => key == A));
    }

    [Fact]
    public async Task ACandidateReportStillDispatchesWhenTheDiagramIsAheadOfTheRevision()
    {
        var api = new FakeApi();
        var scheduler = Scheduler(api);
        var graph = new GraphExploration(A, "outgoing", 1);
        await scheduler.Start(graph, A);
        api.Reply(A, Page(A, B));
        await scheduler.OfferCandidates(1, graph.Revision - 1, [B], false);
        Assert.Equal(B, api.Pending.Single().Request.Start);
        api.Reply(B, Page(B));
        await scheduler.OfferCandidates(1, graph.Revision - 1, [B], true);
        Assert.NotEqual(ExpansionStop.Covered, scheduler.Stop);
        await scheduler.OfferCandidates(1, graph.Revision, [B], true);
        Assert.Equal(ExpansionStop.AllReachable, scheduler.Stop);
    }

    [Theory]
    [InlineData(null, null, 1500, 4)]
    [InlineData("0", "-3", 1500, 4)]
    [InlineData("many", "x", 1500, 4)]
    [InlineData("200", "2", 200, 2)]
    [InlineData("200", "9", 200, 4)]
    public void OptionsFallBackToDefaultsAndClampConcurrency(string? cap, string? concurrency, int expectedCap, int expectedConcurrency) =>
        Assert.Equal(new GraphExpansionOptions(expectedCap, expectedConcurrency), GraphExpansionOptions.FromValues(cap, concurrency));

    [Fact]
    public async Task AHopLimitExpandsOnlyNodesCloserThanTheLimitAndStopsThere()
    {
        var api = new FakeApi();
        var scheduler = Scheduler(api, concurrency: 1);
        var graph = new GraphExploration(A, "outgoing", 1);
        await scheduler.Start(graph, A, hops: 2);
        api.Reply(A, Page(A, B, C));
        await scheduler.OfferCandidates(1, graph.Revision, [B, C], true);
        api.Reply(B, Page(B, D));
        await scheduler.OfferCandidates(1, graph.Revision, [C, D], true);
        api.Reply(C, Page(C, E));
        await scheduler.OfferCandidates(1, graph.Revision, [D, E], true);
        Assert.Equal(new[] { A, B, C }, api.Started);
        Assert.Equal(ExpansionStop.HopLimit, scheduler.Stop);
    }

    [Fact]
    public async Task OneHopExpandsOnlyTheFocusAndCountsFromTheFollowedFocus()
    {
        var api = new FakeApi();
        var scheduler = Scheduler(api, concurrency: 1);
        var graph = new GraphExploration(A, "outgoing", 1);
        await scheduler.Start(graph, A, hops: 1);
        api.Reply(A, Page(A, B, C));
        await scheduler.OfferCandidates(1, graph.Revision, [B, C], true);
        Assert.Equal(new[] { A }, api.Started);
        Assert.Equal(ExpansionStop.HopLimit, scheduler.Stop);

        scheduler.SetFocus(B);
        await scheduler.Expand(B);
        api.Reply(B, Page(B, D));
        await scheduler.OfferCandidates(1, graph.Revision, [C, D], true);
        Assert.Equal(new[] { A, B }, api.Started);
        Assert.Equal(ExpansionStop.HopLimit, scheduler.Stop);
    }

    [Fact]
    public async Task WithoutAHopLimitExpansionCarriesOnPastTwoHops()
    {
        var api = new FakeApi();
        var scheduler = Scheduler(api, concurrency: 1);
        var graph = new GraphExploration(A, "outgoing", 1);
        await scheduler.Start(graph, A);
        api.Reply(A, Page(A, B));
        await scheduler.OfferCandidates(1, graph.Revision, [B], true);
        api.Reply(B, Page(B, C));
        await scheduler.OfferCandidates(1, graph.Revision, [C], true);
        Assert.Equal(new[] { A, B, C }, api.Started);
    }

    private static GraphExpansionScheduler Scheduler(FakeApi api, int cap = 1500, int concurrency = 4) =>
        new(new GraphExpansionOptions(cap, concurrency), api.Fetch);

    private static PublishedKey Key(string name) => new("fixture/x", "node", "urn:" + name);

    private static TraversalResult Page(PublishedKey expanded, params PublishedKey[] neighbours) =>
        Page(expanded, null, neighbours);

    private static TraversalResult Page(PublishedKey expanded, string? cursor, params PublishedKey[] neighbours)
    {
        var steps = neighbours.Where(key => key != expanded).Select(key => new TraversalStep(
            new PublishedKey("fixture/x", "assertion", $"urn:{expanded.Identifier}>{key.Identifier}"),
            null, expanded, key, "contains", "outgoing", "published", null)).ToArray();
        var entities = steps.Select(step => step.To).Prepend(expanded).Distinct()
            .Select(key => new TraversalEntity(key, key.Identifier,
                new Provenance(key, "commit", "s1", null, []), true, ContributionPage.Empty)).ToArray();
        return new("s1", steps.Select(step => new TraversalPath([step])).ToArray(), [], cursor is not null, entities, cursor);
    }

    private sealed class FakeApi
    {
        public sealed class Call(TraversalRequest request)
        {
            public TraversalRequest Request { get; } = request;
            // Synchronous continuations make the scheduler process a reply before Reply or Fail returns.
            public TaskCompletionSource<TraversalResult> Source { get; } = new();
            public void Complete(TraversalResult page) => Source.SetResult(page);
        }

        private readonly List<Call> calls = [];
        public List<PublishedKey> Started { get; } = [];
        public IReadOnlyList<Call> Pending => calls.Where(call => !call.Source.Task.IsCompleted).ToList();

        public Task<TraversalResult> Fetch(TraversalRequest request, CancellationToken token)
        {
            var call = new Call(request);
            calls.Add(call);
            Started.Add(request.Start);
            return call.Source.Task;
        }

        public void Reply(PublishedKey node, TraversalResult page) => Settle(node, call => call.Source.SetResult(page));

        public void Fail(PublishedKey node, Exception exception) => Settle(node, call => call.Source.SetException(exception));

        private void Settle(PublishedKey node, Action<Call> settle)
        {
            settle(Pending.First(candidate => candidate.Request.Start == node));
        }
    }
}
