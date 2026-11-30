using System.Diagnostics;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RuntimeKnowledge.Contracts;
using RuntimeKnowledge.Impact.Json;
using RuntimeKnowledge.Web.Services;
using Xunit;
using Xunit.Abstractions;

namespace RuntimeKnowledge.Tests.Impact;

/// <summary>A synthetic workspace bundle sized for Q1: one source with 10,000 nodes and 50,000 assertions.</summary>
internal static class LargeModel
{
    public const string SourceId = "fixture/large";
    public const string Base = "https://example.test/large/graph#";
    public static IReadOnlyList<(int Nodes, int Assertions)> BaselineSizes { get; } =
        Array.AsReadOnly(new[] { (10_000, 50_000), (20_000, 100_000) });

    private static readonly string[] Words =
    [
        "alpha", "bravo", "charlie", "delta", "echo", "foxtrot", "golf", "hotel", "india", "juliet",
        "kilo", "lima", "mike", "november", "oscar", "papa", "quebec", "romeo", "sierra", "tango",
        "uniform", "victor", "whiskey", "xray", "yankee", "zulu", "amber", "birch", "cedar", "dune",
        "ember", "fjord", "glade", "heath", "isle", "jade", "knoll", "loch", "moor", "nook",
        "oak", "pine", "quay", "ridge", "shore", "tarn", "vale", "weald", "yew", "zephyr"
    ];

    public const int Hub = 42;
    public const string CitedPath = "src/claims.txt";
    public const string UncitedPath = "src/uncited.txt";
    public const string LateCitation = "Verified citation in the last block.";

    public static (byte[] Manifest, IReadOnlyDictionary<string, byte[]> Blobs) Bundle(int nodes = 10_000,
        int assertions = 50_000, int fanout = 0, int evidenceMiB = 0, string? variant = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(fanout);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(fanout, Math.Min(assertions, nodes - 1));
        ArgumentOutOfRangeException.ThrowIfNegative(evidenceMiB);
        var commit = variant is null ? new string('7', 40) : GitBlob.Sha1Hex(Encoding.UTF8.GetBytes(variant));
        var primary = Encoding.UTF8.GetBytes("Synthetic claims lead to other claims.\n");
        var citedBytes = evidenceMiB == 0 ? primary.Length : checked(evidenceMiB * 256 * 1024);
        var evidenceBytes = citedBytes == primary.Length ? primary : Expanded(primary, citedBytes);
        var citedLine = 1;
        if (evidenceMiB != 0)
        {
            var excerpt = Encoding.UTF8.GetBytes(LateCitation);
            var start = evidenceBytes.Length - excerpt.Length - 1;
            evidenceBytes[start - 1] = (byte)'\n';
            excerpt.CopyTo(evidenceBytes.AsSpan(start));
            evidenceBytes[^1] = (byte)'\n';
            citedLine += evidenceBytes.AsSpan(0, start).Count((byte)'\n');
        }
        var uncitedLength = checked(evidenceMiB * 1024 * 1024) - citedBytes;
        var uncited = uncitedLength > 0 ? Expanded("An uncited document with verified provenance.\n"u8, uncitedLength) : null;
        var evidence = new JsonObject
        {
            ["iri"] = Base + "evidence", ["path"] = CitedPath, ["startLine"] = citedLine, ["endLine"] = citedLine,
            ["blobId"] = GitBlob.Sha1Hex(evidenceBytes), ["role"] = "implementation"
        };
        var nodeArray = new JsonArray();
        for (var i = 0; i < nodes; i++)
            nodeArray.Add(new JsonObject
            {
                ["iri"] = Base + $"n{i:00000}", ["kind"] = "https://example.test/kinds#record",
                ["label"] = $"Claim {i} {Words[i % Words.Length]}"
            });
        var evidenceRecords = new JsonArray(evidence);
        if (uncited is not null)
        {
            evidenceRecords.Add(new JsonObject
            {
                ["iri"] = Base + "uncited", ["path"] = UncitedPath, ["startLine"] = 1, ["endLine"] = 1,
                ["blobId"] = GitBlob.Sha1Hex(uncited), ["role"] = "implementation"
            });
            nodeArray[0]!["evidenceIris"] = new JsonArray(Base + "uncited");
        }
        var assertionArray = new JsonArray();
        for (var j = 0; j < assertions; j++)
        {
            var from = j % nodes;
            var to = (int)(((long)j * 7919 + 1) % nodes);
            if (fanout != 0)
            {
                if (j < fanout) (from, to) = (Hub, j < Hub ? j : j + 1);
                else if (from == Hub) from = (Hub + 1) % nodes;
            }
            assertionArray.Add(new JsonObject
            {
                ["iri"] = Base + $"a{j}", ["subject"] = Base + $"n{from:00000}",
                ["object"] = Base + $"n{to:00000}",
                ["relationship"] = $"https://example.test/rel#r{j % 20}", ["basis"] = "direct",
                ["evidenceIris"] = new JsonArray(Base + "evidence")
            });
        }

        var input = new JsonObject
        {
            ["schemaVersion"] = 1,
            ["snapshotId"] = new JsonObject
            {
                ["catalogCommit"] = new string('8', 40), ["catalogSha256"] = new string('9', 64),
                ["sources"] = new JsonArray(new JsonObject { ["id"] = SourceId, ["commit"] = commit })
            },
            ["sources"] = new JsonArray(new JsonObject
            {
                ["id"] = SourceId, ["commit"] = commit,
                ["graph"] = new JsonObject
                {
                    ["status"] = "available", ["schemaVersion"] = 2, ["nodes"] = nodeArray, ["assertions"] = assertionArray,
                    ["evidence"] = evidenceRecords, ["coverage"] = new JsonArray()
                }
            }),
            ["catalog"] = new JsonObject { ["concepts"] = new JsonArray() },
            ["reviewedLinks"] = new JsonArray(),
            ["registry"] = null
        };

        var blobs = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        BundleFile Add(string role, string sourceId, string path, byte[] bytes)
        {
            var digest = Convert.ToHexStringLower(SHA256.HashData(bytes));
            blobs[digest] = bytes;
            return new BundleFile(role, sourceId, path, digest, bytes.Length);
        }
        var files = new List<BundleFile>
        {
            Add("catalog", "division-core", "dist/catalog.json", JsonSerializer.SerializeToUtf8Bytes(new { schemaVersion = 1 })),
            Add("nquads", "division-core", "dist/combined.nq", []),
            Add("sourceInventory", "division-core", "sources.json", JsonSerializer.SerializeToUtf8Bytes(new { sources = Array.Empty<string>() })),
            Add("projection", "division-core", "projection.json", JsonSerializer.SerializeToUtf8Bytes(new PublishedProjection([], [], [], []), WorkspaceJson.Options)),
            Add("impactInput", "division-core", "impact-input.json", Encoding.UTF8.GetBytes(EcmaJson.Stringify(input) + "\n")),
            Add("graphEvidence", SourceId, CitedPath, evidenceBytes)
        };
        if (uncited is not null) files.Add(Add("graphEvidence", SourceId, UncitedPath, uncited));
        var manifest = new BundleManifest(1, new string('8', 40), files[0].Sha256,
            [new SourceRevision(SourceId, commit, 2, "available")], null, files);
        return (JsonSerializer.SerializeToUtf8Bytes(manifest, WorkspaceJson.Options), blobs);
    }
    private static byte[] Expanded(ReadOnlySpan<byte> firstLine, int size)
    {
        var bytes = new byte[size];
        firstLine.CopyTo(bytes);
        Array.Fill(bytes, (byte)'x', firstLine.Length, size - firstLine.Length);
        for (var index = firstLine.Length + 79; index < size; index += 80)
            bytes[index] = (byte)'\n';
        return bytes;
    }

}

[Collection("Impact performance")]
[Trait("Category", "Performance")]
public sealed class LargeModelBaselineTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(10_000, 50_000)]
    [InlineData(20_000, 100_000)]
    public async Task CapturesDeterministicSizesAndSignedInImpactResults(int nodes, int assertions)
    {
        Assert.Contains((nodes, assertions), LargeModel.BaselineSizes);
        var (manifest, blobs) = LargeModel.Bundle(nodes, assertions);
        var (secondManifest, _) = LargeModel.Bundle(nodes, assertions);
        Assert.Equal(Digest(manifest), Digest(secondManifest));

        var bundle = JsonSerializer.Deserialize<BundleManifest>(manifest, WorkspaceJson.Options)!;
        var input = Assert.Single(bundle.Files, file => file.Role == "impactInput");
        var evidenceBytes = bundle.Files.Where(file => file.Role == "graphEvidence").Sum(file => file.Bytes);
        using (var parsed = JsonDocument.Parse(blobs[input.Sha256]))
        {
            var graph = parsed.RootElement.GetProperty("sources")[0].GetProperty("graph");
            Assert.Equal(nodes, graph.GetProperty("nodes").GetArrayLength());
            Assert.Equal(assertions, graph.GetProperty("assertions").GetArrayLength());
        }

        var snapshot = Digest(manifest);
        var execution = Guid.NewGuid().ToString("N");
        var parameters = new BaselineParameters(nodes, assertions, evidenceBytes, snapshot);
        var cancellation = CancellationToken.None;
        await using var api = await ApiFixture.OpenAsync("Keycloak", async scenario =>
        {
            Assert.Equal(snapshot, scenario.Bundles.Add(manifest, blobs));
            await scenario.Store.StageAsync(snapshot, cancellation);
            await scenario.Store.ActivateAsync(snapshot, cancellation);
        });
        using var reader = api.ClientWithToken(["ReadKnowledgeGraph"]);
        var searchRequest = new ImpactSearchRequest("claim 4", null, snapshot);
        var (firstPage, firstSample) = await ReadAsync<ImpactSearchResult>("api/impact/search", "lead-first", searchRequest);
        Assert.Equal(snapshot, firstPage.SnapshotId);
        Assert.NotNull(firstPage.NextCursor);
        var (secondPage, secondSample) = await ReadAsync<ImpactSearchResult>("api/impact/search", "lead-next",
            searchRequest with { Cursor = firstPage.NextCursor });
        Assert.NotEmpty(secondPage.Leads);

        var start = new ImpactKey(LargeModel.SourceId, LargeModel.Base + "n00042");
        var (trace, traceSample) = await ReadAsync<ImpactPathsResult>("api/impact/paths", "trace-depth-four",
            new ImpactPathsRequest(snapshot, [start], 4));
        Assert.Equal(snapshot, trace.SnapshotId);
        var firstPath = trace.Paths[0];
        var step = Assert.Single(firstPath.Steps);

        var draft = new AssessmentDraft();
        draft.Start(snapshot, "CR-baseline", "Synthetic approval review", "Fixture Assessor", AssessmentDraft.Pins(firstPage));
        draft.Confirm(start);
        Assert.True(draft.UsePaths(trace.Paths, [start], 4));
        draft.AddImpact(step.Object!, "The asserted relationship is affected", [firstPath.Id], step.EvidenceIris!);
        var (preview, previewSample) = await ReadAsync<AssessmentPreview>("api/assessments/preview", "preview-cited",
            new AssessmentDraftRequest(snapshot, draft.Record!));
        Assert.Equal(snapshot, preview.SnapshotId);
        Assert.Contains(firstPath.Id, preview.Frozen.ToJsonString());

        output.WriteLine(JsonSerializer.Serialize(new
        {
            environment = "local",
            fixtureDigest = snapshot,
            execution,
            nodes,
            assertions,
            evidenceBytes,
            workloads = new[] { firstSample, secondSample, traceSample, previewSample },
            gapsDigest = Digest(JsonSerializer.SerializeToUtf8Bytes(trace.Gaps, WorkspaceJson.Options)),
            markdownDigest = Digest(Encoding.UTF8.GetBytes(preview.Markdown))
        }, WorkspaceJson.Options));

        async Task<(T, BaselineSample)> ReadAsync<T>(string route, string name, object request)
        {
            var watch = Stopwatch.StartNew();
            using var response = await reader.PostAsJsonAsync(route, request, cancellation);
            var body = await response.Content.ReadAsByteArrayAsync(cancellation);
            watch.Stop();
            response.EnsureSuccessStatusCode();
            return (JsonSerializer.Deserialize<T>(body, WorkspaceJson.Options)!,
                new BaselineSample($"{execution}-{name}", name, 1, (int)response.StatusCode,
                    watch.Elapsed.TotalMilliseconds, Digest(body), snapshot, parameters));
        }
    }

    private static string Digest(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private sealed record BaselineSample(string RequestId, string Case, int Concurrency, int Status,
        double ElapsedMs, string ResultDigest, string FixtureDigest, BaselineParameters Parameters);

    private sealed record BaselineParameters(int Nodes, int Assertions, long EvidenceBytes, string FixtureDigest);
}
