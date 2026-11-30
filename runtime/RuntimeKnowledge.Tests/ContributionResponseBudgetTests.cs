using System.Text;
using System.Text.Json;
using Amazon.Lambda.APIGatewayEvents;
using Amazon.Lambda.AspNetCoreServer;
using Amazon.Lambda.Core;
using Amazon.Lambda.Serialization.SystemTextJson;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using RuntimeKnowledge.Api;
using Xunit;

namespace RuntimeKnowledge.Tests;

public sealed class ContributionResponseBudgetTests
{
    [Fact]
    public void ContainerAndLambdaAdmitTheSameRecordAtTheExactThreshold()
    {
        var container = new DefaultHttpContext();
        var lambda = new DefaultHttpContext();
        lambda.Items[AbstractAspNetCoreFunction.LAMBDA_CONTEXT] = new FixtureContext(Guid.NewGuid().ToString("D"));
        ContributionResponseBudget.PrepareHeaders(container);
        ContributionResponseBudget.PrepareHeaders(lambda);
        var capacity = ContributionResponseBudget.BodyCapacity(lambda.Response.Headers, 200);
        var sizeWithoutPadding = ContributionResponseBudget.EscapedBytes(Body(""));
        var longest = Body(new string('x', checked((int)(capacity - sizeWithoutPadding))));
        Assert.Equal(capacity, ContributionResponseBudget.EscapedBytes(longest));
        Assert.True(ContributionResponseBudget.Fits(longest, lambda.Response.Headers, 200));
        Assert.True(ContributionResponseBudget.Fits(longest, container.Response.Headers, 200));
        var over = Body(new string('x', checked((int)(capacity - sizeWithoutPadding + 1))));
        Assert.False(ContributionResponseBudget.Fits(over, lambda.Response.Headers, 200));
        Assert.False(ContributionResponseBudget.Fits(over, container.Response.Headers, 200));
    }

    [Fact]
    public async Task AdmissionMatchesTheActualLambdaEnvelopeAtAndAboveFiveMiB()
    {
        var headers = new Dictionary<string, string>
        {
            ["Content-Type"] = "application/json; charset=utf-8",
            ["Link"] = "<https://workspace.test/next?cursor=quote%22%5C>; rel=\"next\"",
            ["Set-Cookie"] = "fixture=cookie; HttpOnly"
        };
        var body = Body(new string('x', 5 * 1024 * 1024 - 512));
        var host = Host(async context =>
        {
            foreach (var (key, value) in headers) context.Response.Headers[key] = value;
            await context.Response.Body.WriteAsync(body);
        });
        async Task<int> ActualSizeAsync()
        {
            var response = await host.FunctionHandlerAsync(Request(), new FixtureContext());
            Assert.Equal(200, response.StatusCode);
            Assert.False(response.IsBase64Encoded);
            Assert.Equal(Encoding.UTF8.GetString(body), response.Body);
            using var output = new MemoryStream();
            new DefaultLambdaJsonSerializer().Serialize(response, output);
            return checked((int)output.Length);
        }

        const int expected = 5 * 1024 * 1024;
        var padding = body.Length - Body("").Length + expected - await ActualSizeAsync();
        body = Body(new string('x', padding));
        Assert.Equal(expected, await ActualSizeAsync());
        var budget = new ContributionResponseBudget();
        Assert.Equal(expected, ContributionResponseBudget.MaxBytes);
        Assert.True(budget.Fits(body, headers, 200));
        body = Body(new string('x', padding + 1));
        Assert.Equal(expected + 1, await ActualSizeAsync());
        Assert.True(body.Length < expected);
        Assert.False(budget.Fits(body, headers, 200));
    }

    [Fact]
    public async Task LambdaMeasuresCoveredResponsesAndRefusesAnOversizedSuccess()
    {
        var body = Body("short");
        var host = Host(async context =>
        {
            ContributionResponseBudget.PrepareHeaders(context);
            ContributionResponseBudget.MarkCovered(context, "collection");
            await context.Response.Body.WriteAsync(body);
        });
        var context = new FixtureContext();
        var response = await host.FunctionHandlerAsync(Request(), context);
        Assert.Equal(200, response.StatusCode);
        Assert.Equal(context.AwsRequestId, response.Headers[ContributionResponseBudget.InvocationHeader]);
        var log = Assert.Single(context.Messages);
        Assert.Contains("collection", log);
        Assert.Contains("fixture-request", log);
        Assert.DoesNotContain("short", log);
        using var output = new MemoryStream();
        new DefaultLambdaJsonSerializer().Serialize(response, output);
        Assert.Contains(output.Length.ToString(), log);

        body = Body(new string('x', 5 * 1024 * 1024));
        response = await host.FunctionHandlerAsync(Request(), new FixtureContext());
        Assert.Equal(422, response.StatusCode);
        Assert.Equal("application/problem+json", response.Headers["Content-Type"]);
        using var problem = JsonDocument.Parse(response.Body);
        Assert.Equal("responseBudgetExceeded", problem.RootElement.GetProperty("code").GetString());
        Assert.Equal(422, problem.RootElement.GetProperty("status").GetInt32());
    }

    private static byte[] Body(string padding) => JsonSerializer.SerializeToUtf8Bytes(
        new { text = "Quote \" and backslash \\ with café and 𐐷 " + padding, nextCursor = "cursor\\sample" },
        new JsonSerializerOptions(JsonSerializerDefaults.Web));

    private static LambdaHosting Host(RequestDelegate handler) => new(builder =>
    {
        builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["Workspace:Identity:Provider"] = "Entra",
                ["Workspace:Identity:Issuer"] = "https://issuer.test",
                ["Workspace:Identity:Audience"] = "urn:fixture"
            }));
        builder.Configure(app => app.Run(handler));
    });

    internal static APIGatewayHttpApiV2ProxyRequest Request(string path = "/fixture", string? body = null, string? bearer = null) => new()
    {
        Version = "2.0",
        RawPath = path,
        Body = body,
        Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Content-Type"] = ContributionResponseBudget.JsonContentType, ["Authorization"] = bearer ?? ""
        },
        RequestContext = new APIGatewayHttpApiV2ProxyRequest.ProxyRequestContext
        {
            DomainName = "workspace.test",
            Http = new APIGatewayHttpApiV2ProxyRequest.HttpDescription
            {
                Method = "POST", Path = path, Protocol = "HTTP/1.1", SourceIp = "127.0.0.1"
            }
        }
    };

    internal sealed class FixtureContext(string requestId = "fixture-request") : ILambdaContext
    {
        public List<string> Messages { get; } = [];
        public string AwsRequestId => requestId;
        public IClientContext ClientContext => null!;
        public string FunctionName => "fixture";
        public string FunctionVersion => "1";
        public ICognitoIdentity Identity => null!;
        public string InvokedFunctionArn => "fixture";
        public ILambdaLogger Logger => new FixtureLogger(Messages);
        public string LogGroupName => "fixture";
        public string LogStreamName => "fixture";
        public int MemoryLimitInMB => 1024;
        public TimeSpan RemainingTime => TimeSpan.FromSeconds(30);
    }

    private sealed class FixtureLogger(List<string> messages) : ILambdaLogger
    {
        public void Log(string message) => messages.Add(message);
        public void LogLine(string message) => messages.Add(message);
    }
}
