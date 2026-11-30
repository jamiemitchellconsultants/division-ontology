using RuntimeKnowledge.Impact.Engine;

namespace RuntimeKnowledge.Api;

internal static class ImpactQualification
{
    private const string Header = "X-Workspace-Measurement-Id";
    internal static readonly object ResponseSample = new();

    internal static string? RequestId(string path, IHeaderDictionary headers) =>
        IsMeasuredRoute(path) && headers.TryGetValue(Header, out var id) && id.Count == 1
            && Guid.TryParseExact(id[0], "N", out var parsed) ? parsed.ToString("N") : null;

    private static bool IsMeasuredRoute(string path) =>
        path is "/api/impact/search" or "/api/impact/paths" or "/api/assessments/preview";

    internal static IApplicationBuilder MeasureImpact(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            var id = RequestId(context.Request.Path.Value ?? "", context.Request.Headers);
            if (id is null || context.User.Identity?.IsAuthenticated != true)
            {
                await next(context);
                return;
            }

            using var measurement = new ImpactReadMeasurement();
            try { await next(context); }
            finally
            {
                context.Items[ResponseSample] = new Sample(id, context.Request.Path.Value!, measurement.SpillBytes,
                    context.RequestServices.GetRequiredService<ImpactBlockCache>().PeakBytes);
            }
        });

    internal sealed record Sample(string RequestId, string Route, long SpillBytes, int CacheBytes);
}
