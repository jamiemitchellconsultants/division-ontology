using System.Text;
using System.Text.Json;
using Amazon.Lambda.APIGatewayEvents;
using Amazon.Lambda.AspNetCoreServer;
using Amazon.Lambda.Core;
using Amazon.Lambda.Serialization.SystemTextJson;
using Microsoft.AspNetCore.Http.Features;
using RuntimeKnowledge.Contracts;

[assembly: LambdaSerializer(typeof(DefaultLambdaJsonSerializer))]

namespace RuntimeKnowledge.Api;

public sealed class LambdaHosting : APIGatewayHttpApiV2ProxyFunction
{
    private readonly Action<IWebHostBuilder>? _configure;

    public LambdaHosting() : this(null) { }

    public LambdaHosting(Action<IWebHostBuilder>? configure) : base(StartupMode.FirstRequest) =>
        _configure = configure;

    protected override void Init(IWebHostBuilder builder)
    {
        builder.ConfigureServices(ApiProgram.ConfigureServices);
        builder.Configure(ApiProgram.Configure);
        _configure?.Invoke(builder);
    }

    protected override void PostMarshallRequestFeature(IHttpRequestFeature feature,
        APIGatewayHttpApiV2ProxyRequest request, ILambdaContext context)
    {
        if (ImpactQualification.RequestId(feature.Path, feature.Headers) is not { } sampleId) return;
        context.Logger.LogLine(JsonSerializer.Serialize(new
        {
            operation = "impactInvocation",
            requestId = sampleId,
            invocationId = context.AwsRequestId,
            gatewayRequestId = request.RequestContext?.RequestId,
            instanceId = context.LogStreamName,
            functionVersion = context.FunctionVersion
        }, WorkspaceJson.Options));
    }

    protected override void PostMarshallResponseFeature(IHttpResponseFeature responseFeature,
        APIGatewayHttpApiV2ProxyResponse response, ILambdaContext context)
    {
        if (responseFeature is IItemsFeature measured &&
            measured.Items.TryGetValue(ImpactQualification.ResponseSample, out var sample) &&
            sample is ImpactQualification.Sample impact)
        {
            context.Logger.LogLine(JsonSerializer.Serialize(new
            {
                operation = "impactResponse",
                impact.RequestId,
                invocationId = context.AwsRequestId,
                status = response.StatusCode,
                responseBytes = Encoding.UTF8.GetByteCount(response.Body ?? ""),
                impact.Route,
                impact.SpillBytes,
                impact.CacheBytes
            }, WorkspaceJson.Options));
        }

        if (response.StatusCode is < 200 or >= 300 || responseFeature is not IItemsFeature items ||
            !items.Items.TryGetValue(ContributionResponseBudget.CoveredResponse, out var route))
            return;

        var bytes = ContributionResponseBudget.Measure(response);
        if (bytes > ContributionResponseBudget.MaxBytes)
        {
            response.StatusCode = ProblemResponses.StatusFor("responseBudgetExceeded");
            response.Headers = new Dictionary<string, string> { ["Content-Type"] = "application/problem+json" };
            response.IsBase64Encoded = false;
            response.Cookies = null;
            response.Body = JsonSerializer.Serialize(new
            {
                type = "https://tools.ietf.org/html/rfc4918#section-11.2",
                title = "The contribution response could not fit its byte budget.",
                status = response.StatusCode,
                code = "responseBudgetExceeded"
            }, WorkspaceJson.Options);
        }
        context.Logger.LogLine(JsonSerializer.Serialize(new
        {
            operation = "contributionEnvelope",
            requestId = context.AwsRequestId,
            route,
            statusCode = response.StatusCode,
            envelopeBytes = bytes
        }, WorkspaceJson.Options));
    }
}
