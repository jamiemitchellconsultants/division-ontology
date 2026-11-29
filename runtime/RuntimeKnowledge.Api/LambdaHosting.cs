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

    protected override void PostMarshallResponseFeature(IHttpResponseFeature responseFeature,
        APIGatewayHttpApiV2ProxyResponse response, ILambdaContext context)
    {
        if (response.StatusCode is < 200 or >= 300 || responseFeature is not IItemsFeature items ||
            !items.Items.TryGetValue(ContributionResponseBudget.CoveredResponse, out var route))
            return;

        var bytes = ContributionResponseBudget.Measure(response);
        if (bytes > ContributionResponseBudget.MaxBytes)
        {
            response.StatusCode = StatusCodes.Status500InternalServerError;
            response.Headers = new Dictionary<string, string> { ["Content-Type"] = ContributionResponseBudget.JsonContentType };
            response.IsBase64Encoded = false;
            response.Cookies = null;
            response.Body = """{"code":"responseBudgetExceeded","status":500,"title":"Contribution response exceeded its byte budget."}""";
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
