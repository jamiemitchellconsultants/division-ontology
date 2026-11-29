using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using RuntimeKnowledge.Contracts;
using RuntimeKnowledge.Web.Components;
using RuntimeKnowledge.Web.Services;
using Xunit;

namespace RuntimeKnowledge.Tests;

public sealed class ContributionRecordViewTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APartFailureRetriesTheSameTokenAndStalenessDiscardsTheRecord(bool stale)
    {
        var target = new PublishedKey("fixture", "concept", "https://example.test/item");
        var id = Guid.NewGuid();
        var provenance = new Provenance(target, "commit", "snapshot", null, []);
        var record = new RuntimeContribution(id, 2, "annotation", new Actor("issuer", "reader"),
            DateTimeOffset.UnixEpoch, "snapshot", false,
            new AnnotationData(target, "businessExplanation", "Recovered café note", provenance), null, []);
        var wire = JsonSerializer.SerializeToUtf8Bytes(record, new JsonSerializerOptions(WorkspaceJson.Options)
            { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        var split = Array.IndexOf(wire, (byte)0xC3) + 1;
        Assert.True(split > 0);
        var digest = Convert.ToHexStringLower(SHA256.HashData(wire));
        var seen = new List<string>();
        using var handler = new FixtureHandler();
        handler.Respond = request =>
        {
            Assert.Equal(target, request.Target);
            Assert.Equal(id, request.Id);
            seen.Add(request.Token);
            if (seen.Count == 2)
                return new HttpResponseMessage(stale ? HttpStatusCode.Conflict : HttpStatusCode.ServiceUnavailable)
                {
                    Content = JsonContent.Create(new { code = stale ? "staleCursor" : "unavailable" })
                };
            var part = request.Token == "open"
                ? new ContributionRecordPart(0, wire[..split], wire.LongLength, digest, "next")
                : new ContributionRecordPart(1, wire[split..], wire.LongLength, digest);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(part) };
        };
        using var context = new BunitContext();
        context.Services.AddSingleton(new WorkspaceClient(new HttpClient(handler) { BaseAddress = new Uri("https://workspace.test") }));
        var view = context.Render<ContributionRecordView>(parameters => parameters
            .Add(component => component.Target, target)
            .Add(component => component.Kind, "annotations")
            .Add(component => component.Entry, new ContributionEntry(id, 2, "annotation", OpenToken: "open")));
        view.Find("button").Click();
        if (stale)
        {
            view.WaitForAssertion(() => Assert.Contains("Reopen the record", view.Markup));
            Assert.DoesNotContain("Recovered café note", view.Markup);
            Assert.Equal(new[] { "open", "next" }, seen);
        }
        else
        {
            view.WaitForAssertion(() => Assert.Contains("Resume record", view.Markup));
            view.FindAll("button").Single(button => button.TextContent.Contains("Resume record")).Click();
            view.WaitForAssertion(() => Assert.Contains("Recovered café note", view.Markup));
            Assert.Equal(new[] { "open", "next", "next" }, seen);
        }
    }

    private sealed class FixtureHandler : HttpMessageHandler
    {
        public Func<ContributionRecordRequest, HttpResponseMessage> Respond { get; set; } = default!;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.Equal("/api/contributions/read/record", request.RequestUri!.AbsolutePath);
            return Respond((await request.Content!.ReadFromJsonAsync<ContributionRecordRequest>(WorkspaceJson.Options, token))!);
        }
    }
}
