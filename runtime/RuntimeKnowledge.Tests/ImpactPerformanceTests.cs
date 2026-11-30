using System.Diagnostics;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using RuntimeKnowledge.Api;
using RuntimeKnowledge.Contracts;
using RuntimeKnowledge.Tests.Impact;
using Xunit;
using Xunit.Abstractions;

namespace RuntimeKnowledge.Tests;

[CollectionDefinition("Impact performance", DisableParallelization = true)]
public sealed class ImpactPerformanceCollection;

/// <summary>Q1, measured on demand on the reference container. The test server stands in for "at the API".</summary>
[Collection("Impact performance")]
[Trait("Category", "Performance")]
public sealed class ImpactPerformanceTests(ITestOutputHelper output)
{
    [Fact]
    public async Task Search_and_paths_meet_Q1_at_the_95th_percentile()
    {
        string? snapshot = null;
        await using var api = await ApiFixture.OpenAsync("Keycloak", async scenario =>
        {
            var (manifest, blobs) = LargeModel.Bundle();
            snapshot = scenario.Bundles.Add(manifest, blobs);
            await scenario.Store.StageAsync(snapshot, CancellationToken.None);
            await scenario.Store.ActivateAsync(snapshot, CancellationToken.None);
        });
        var reader = api.ClientWithToken(["ReadKnowledgeGraph"]);
        var search = new ImpactSearchRequest("claim 4", null);
        var paths = new ImpactPathsRequest(snapshot!, [new ImpactKey(LargeModel.SourceId, LargeModel.Base + "n00042")], 4);

        async Task<double> TimeAsync(string route, object body)
        {
            var watch = Stopwatch.StartNew();
            using var response = await reader.PostAsJsonAsync(route, body);
            await response.Content.ReadAsByteArrayAsync();
            watch.Stop();
            response.EnsureSuccessStatusCode();
            return watch.Elapsed.TotalMilliseconds;
        }

        await TimeAsync("api/impact/search", search);                                  // warm-up
        api.Service<ImpactBlockCache>().Clear();
        var coldLoad = await TimeAsync("api/impact/search", search);

        static double P95(List<double> samples) => samples.Order().ElementAt((int)Math.Ceiling(samples.Count * 0.95) - 1);
        using var firstPage = await reader.PostAsJsonAsync("api/impact/search", search);
        firstPage.EnsureSuccessStatusCode();
        var cursor = (await firstPage.Content.ReadFromJsonAsync<ImpactSearchResult>(WorkspaceJson.Options))!.NextCursor;
        Assert.NotNull(cursor);
        foreach (var concurrency in new[] { 1, 4 })
        {
            var searchP95 = P95(await SamplesAsync("api/impact/search", search, concurrency));
            var nextP95 = P95(await SamplesAsync("api/impact/search", search with { Cursor = cursor }, concurrency));
            var pathsP95 = P95(await SamplesAsync("api/impact/paths", paths, concurrency));
            output.WriteLine(JsonSerializer.Serialize(new
            {
                environment = "local", snapshot, concurrency, coldLoad, searchP95, nextP95, pathsP95,
                cacheBytes = api.Service<ImpactBlockCache>().PeakBytes
            }, WorkspaceJson.Options));
            Assert.True(searchP95 <= 2000, $"search p95 {searchP95:F0} ms exceeds 2000 ms");
            Assert.True(nextP95 <= 2000, $"later-page p95 {nextP95:F0} ms exceeds 2000 ms");
            Assert.True(pathsP95 <= 5000, $"paths p95 {pathsP95:F0} ms exceeds 5000 ms");
        }

        async Task<List<double>> SamplesAsync(string route, object body, int concurrency)
        {
            List<double> samples = [];
            while (samples.Count < 100)
                samples.AddRange(await Task.WhenAll(Enumerable.Range(0, concurrency).Select(_ => TimeAsync(route, body))));
            return samples;
        }
    }

    // ADR 0035: preview re-traces every listed trace, so its worst case is 5 traces of 20 starts each at depth 6. It
    // must finish within the 30 s API Gateway allows on AWS, inside a 1 GiB Lambda.
    [Fact]
    public async Task Preview_with_five_traces_of_twenty_starts_stays_within_the_gateway_limit()
    {
        string? snapshot = null;
        await using var api = await ApiFixture.OpenAsync("Keycloak", async scenario =>
        {
            var (manifest, blobs) = LargeModel.Bundle();
            snapshot = scenario.Bundles.Add(manifest, blobs);
            await scenario.Store.StageAsync(snapshot, CancellationToken.None);
            await scenario.Store.ActivateAsync(snapshot, CancellationToken.None);
        });
        var reader = api.ClientWithToken(["ReadKnowledgeGraph"]);
        var search = await (await reader.PostAsJsonAsync("api/impact/search", new ImpactSearchRequest("claim 4", null)))
            .Content.ReadFromJsonAsync<ImpactSearchResult>(WorkspaceJson.Options);
        var draft = new RuntimeKnowledge.Web.Services.AssessmentDraft();
        draft.Start(snapshot!, "CR-42", "Five traces", "Analyst A", RuntimeKnowledge.Web.Services.AssessmentDraft.Pins(search!));
        var traces = new System.Text.Json.Nodes.JsonArray();
        for (var t = 0; t < 5; t++)
            traces.Add(new System.Text.Json.Nodes.JsonObject
            {
                ["starts"] = new System.Text.Json.Nodes.JsonArray(Enumerable.Range(0, 20).Select(s => (System.Text.Json.Nodes.JsonNode)
                    new System.Text.Json.Nodes.JsonObject { ["sourceId"] = LargeModel.SourceId, ["nodeIri"] = LargeModel.Base + $"n{t * 20 + s:D5}" }).ToArray()),
                ["maxDepth"] = 6
            });
        draft.Record!["traces"] = traces;
        var start = new ImpactKey(LargeModel.SourceId, LargeModel.Base + "n00080");
        using var pathResponse = await reader.PostAsJsonAsync("api/impact/paths", new ImpactPathsRequest(snapshot!, [start], 1));
        pathResponse.EnsureSuccessStatusCode();
        var path = (await pathResponse.Content.ReadFromJsonAsync<ImpactPathsResult>(WorkspaceJson.Options))!.Paths[0];
        draft.AddImpact(path.Steps[0].Object!, "Cited path from the fifth trace", [path.Id], path.Steps[0].EvidenceIris!);

        var times = new List<double>();
        for (var i = 0; i < 3; i++)
        {
            var watch = Stopwatch.StartNew();
            using var response = await reader.PostAsJsonAsync("api/assessments/preview", new AssessmentDraftRequest(snapshot!, draft.Record));
            await response.Content.ReadAsByteArrayAsync();
            watch.Stop();
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            times.Add(watch.Elapsed.TotalMilliseconds);
        }
        var heap = GC.GetGCMemoryInfo().HeapSizeBytes;
        output.WriteLine($"{{\"preview_5x20_depth6_max_ms\":{times.Max():F0},\"heap_mb\":{heap / 1048576}}}");
        Assert.True(heap < 1024L * 1048576, $"heap {heap / 1048576} MB exceeds 1 GiB");
        Assert.True(times.Max() <= 30000, $"preview {times.Max():F0} ms exceeds the 30 s gateway limit");
    }

    // B40: one trace at the deepest supported depth stays within the AWS response limit and the Q1 time.
    [Fact]
    public async Task A_bounded_depth_6_trace_fits_the_response_limit()
    {
        string? snapshot = null;
        await using var api = await ApiFixture.OpenAsync("Keycloak", async scenario =>
        {
            var (manifest, blobs) = LargeModel.Bundle();
            snapshot = scenario.Bundles.Add(manifest, blobs);
            await scenario.Store.StageAsync(snapshot, CancellationToken.None);
            await scenario.Store.ActivateAsync(snapshot, CancellationToken.None);
        });
        var reader = api.ClientWithToken(["ReadKnowledgeGraph"]);
        var request = new ImpactPathsRequest(snapshot!, [new ImpactKey(LargeModel.SourceId, LargeModel.Base + "n00042")], 6);
        var watch = Stopwatch.StartNew();
        using var response = await reader.PostAsJsonAsync("api/impact/paths", request);
        var body = await response.Content.ReadAsByteArrayAsync();
        watch.Stop();
        response.EnsureSuccessStatusCode();
        output.WriteLine($"{{\"paths_depth6_ms\":{watch.ElapsedMilliseconds},\"paths_depth6_bytes\":{body.Length}}}");
        Assert.Contains("paths-truncated", System.Text.Encoding.UTF8.GetString(body));
        Assert.True(body.Length < 6 * 1048576, $"response {body.Length} bytes exceeds 6 MiB");
        Assert.True(watch.ElapsedMilliseconds <= 5000, $"depth 6 trace {watch.ElapsedMilliseconds} ms exceeds 5000 ms");
    }
}


[Collection("Impact performance")]
[Trait("Category", "Performance")]
public sealed class ImpactQualificationFixtureTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(100, 0)]
    [InlineData(1000, 0)]
    [InlineData(10000, 0)]
    [InlineData(0, 1)]
    [InlineData(0, 8)]
    [InlineData(0, 32)]
    public async Task SweepsFanoutAndEvidenceIndependently(int fanout, int evidenceMiB)
    {
        var (manifestBytes, blobs) = LargeModel.Bundle(20_000, 100_000, fanout, evidenceMiB);
        var snapshot = Convert.ToHexStringLower(SHA256.HashData(manifestBytes));
        var manifest = JsonSerializer.Deserialize<BundleManifest>(manifestBytes, WorkspaceJson.Options)!;
        var evidence = manifest.Files.Where(file => file.Role == "graphEvidence").ToArray();
        if (evidenceMiB != 0)
        {
            Assert.Equal(evidenceMiB * 1024L * 1024, evidence.Sum(file => file.Bytes));
            Assert.Contains(evidence, file => file.Path == LargeModel.CitedPath);
            Assert.Contains(evidence, file => file.Path == LargeModel.UncitedPath);
        }
        if (fanout != 0)
        {
            var input = Assert.Single(manifest.Files, file => file.Role == "impactInput");
            using var graph = JsonDocument.Parse(blobs[input.Sha256]);
            Assert.Equal(fanout, graph.RootElement.GetProperty("sources")[0].GetProperty("graph").GetProperty("assertions")
                .EnumerateArray().Count(assertion => assertion.GetProperty("subject").GetString() == LargeModel.Base + "n00042"));
        }

        await using var api = await ApiFixture.OpenAsync("Keycloak", async scenario =>
        {
            Assert.Equal(snapshot, scenario.Bundles.Add(manifestBytes, blobs));
            await scenario.Store.StageAsync(snapshot, CancellationToken.None);
            await scenario.Store.ActivateAsync(snapshot, CancellationToken.None);
        });
        using var client = api.ClientWithToken(["ReadKnowledgeGraph"]);
        var start = new ImpactKey(LargeModel.SourceId, LargeModel.Base + "n00042");
        var paths = new ImpactPathsRequest(snapshot, [start], 6);
        var route = "api/impact/paths";
        object body = paths;
        if (evidenceMiB != 0)
        {
            using var search = await client.PostAsJsonAsync("api/impact/search", new ImpactSearchRequest(null, start.NodeIri, snapshot));
            var lead = await search.Content.ReadFromJsonAsync<ImpactSearchResult>(WorkspaceJson.Options);
            using var response = await client.PostAsJsonAsync(route, paths with { MaxDepth = 1 });
            var traced = await response.Content.ReadFromJsonAsync<ImpactPathsResult>(WorkspaceJson.Options);
            var path = traced!.Paths[0];
            Assert.Equal(LargeModel.LateCitation, Assert.Single(Assert.Single(path.Steps[0].Evidence!).Lines!));
            var draft = new RuntimeKnowledge.Web.Services.AssessmentDraft();
            draft.Start(snapshot, "CR-evidence", "Evidence sweep", "Fixture analyst",
                RuntimeKnowledge.Web.Services.AssessmentDraft.Pins(lead!));
            draft.Confirm(start);
            draft.UsePaths(traced.Paths, [start], 1);
            draft.AddImpact(path.Steps[0].Object!, "Cited evidence", [path.Id], path.Steps[0].EvidenceIris!);
            route = "api/assessments/preview";
            body = new AssessmentDraftRequest(snapshot, draft.Record!);
        }

        foreach (var concurrency in new[] { 1, 4 })
        {
            var samples = await Task.WhenAll(Enumerable.Range(0, concurrency).Select(async _ =>
            {
                var requestId = Guid.NewGuid().ToString("N");
                using var request = new HttpRequestMessage(HttpMethod.Post, route) { Content = JsonContent.Create(body) };
                request.Headers.Add("X-Workspace-Measurement-Id", requestId);
                var watch = Stopwatch.StartNew();
                using var response = await client.SendAsync(request);
                var bytes = await response.Content.ReadAsByteArrayAsync();
                return new
                {
                    requestId, status = (int)response.StatusCode, responseBytes = bytes.Length, elapsedMs = watch.Elapsed.TotalMilliseconds,
                    resultDigest = Convert.ToHexStringLower(SHA256.HashData(bytes))
                };
            }));
            var peakCache = api.Service<ImpactBlockCache>().PeakBytes;
            if (evidenceMiB != 0)
                Assert.Equal(evidence.Single(file => file.Path == LargeModel.CitedPath).Bytes, peakCache);
            output.WriteLine(JsonSerializer.Serialize(new
            {
                environment = "local", runId = Guid.NewGuid().ToString("N"), snapshot, fanout, evidenceMiB, concurrency, samples,
                observedTestHostManagedBytes = GC.GetTotalMemory(false), cacheBytes = peakCache
            }, WorkspaceJson.Options));
            Assert.All(samples, sample => Assert.Equal(200, sample.status));
            Assert.Single(samples.Select(sample => sample.resultDigest).Distinct(StringComparer.Ordinal));
        }
    }

    [Fact]
    public async Task TurnsOverBetweenTwoDoubledSnapshotsWithoutReusingCachedBlocks()
    {
        string? older = null;
        await using var api = await ApiFixture.OpenAsync("Keycloak", async scenario =>
        {
            var (manifest, blobs) = LargeModel.Bundle(20_000, 100_000);
            older = scenario.Bundles.Add(manifest, blobs);
            await scenario.Store.StageAsync(older, CancellationToken.None);
            await scenario.Store.ActivateAsync(older, CancellationToken.None);
        });
        using var client = api.ClientWithToken(["ReadKnowledgeGraph"]);
        var query = new ImpactSearchRequest("claim 4", null);
        var start = new ImpactKey(LargeModel.SourceId, LargeModel.Base + "n00042");
        using var first = await client.PostAsJsonAsync("api/impact/search", query);
        first.EnsureSuccessStatusCode();
        using var beforePaths = await client.PostAsJsonAsync("api/impact/paths", new ImpactPathsRequest(older!, [start], 1));
        beforePaths.EnsureSuccessStatusCode();
        var olderCacheBytes = api.Service<ImpactBlockCache>().PeakBytes;
        Assert.True(olderCacheBytes > 0);
        var (manifest, blobs) = LargeModel.Bundle(20_000, 100_000, variant: "turnover");
        var replacement = api.Scenario.Bundles.Add(manifest, blobs);
        Assert.NotEqual(older, replacement);
        await api.Scenario.Store.StageAsync(replacement, CancellationToken.None);
        await api.Scenario.Store.ActivateAsync(replacement, CancellationToken.None);
        using var second = await client.PostAsJsonAsync("api/impact/search", query);
        second.EnsureSuccessStatusCode();
        var result = await second.Content.ReadFromJsonAsync<ImpactSearchResult>(WorkspaceJson.Options);
        Assert.Equal(replacement, result!.SnapshotId);
        using var afterPaths = await client.PostAsJsonAsync("api/impact/paths", new ImpactPathsRequest(replacement, [start], 1));
        afterPaths.EnsureSuccessStatusCode();
        Assert.Equal(olderCacheBytes * 2, api.Service<ImpactBlockCache>().PeakBytes);
        output.WriteLine(JsonSerializer.Serialize(new { environment = "local", before = older, after = replacement, result.SnapshotId }));
    }
}
