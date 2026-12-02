using System.Globalization;
using Microsoft.Extensions.Configuration;

namespace RuntimeKnowledge.Web.Services;

public sealed record GraphExpansionOptions(int LoadedNodeCap = 1500, int Concurrency = 4)
{
    public const int MaxConcurrency = 4;

    public static GraphExpansionOptions FromValues(string? loadedNodeCap, string? concurrency)
    {
        var defaults = new GraphExpansionOptions();
        return new(Positive(loadedNodeCap, defaults.LoadedNodeCap),
            Math.Min(Positive(concurrency, defaults.Concurrency), MaxConcurrency));
    }

    public static GraphExpansionOptions FromConfiguration(IConfiguration configuration) =>
        FromValues(configuration["GraphExpansion:LoadedNodeCap"], configuration["GraphExpansion:Concurrency"]);

    private static int Positive(string? value, int fallback) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) && number > 0
            ? number
            : fallback;
}
