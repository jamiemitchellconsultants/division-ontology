using Npgsql;
using RuntimeKnowledge.Contracts;
using RuntimeKnowledge.Providers;
using RuntimeKnowledge.Store;

namespace RuntimeKnowledge.Api;

public partial class ApiProgram
{
    public static void Main(string[] args) => Build(args).Run();

    public static WebApplication Build(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        ConfigureServices(builder.Services);
        var app = builder.Build();
        Configure(app);
        return app;
    }

    internal static void ConfigureServices(IServiceCollection services)
    {
        services.AddWorkspaceIdentity();
        services.AddProblemDetails();
        services.AddWorkspaceOpenApi();
        services.AddSingleton<NpgsqlDataSource>(provider =>
        {
            var configuration = provider.GetRequiredService<IConfiguration>();
            var database = DatabaseSecrets.ResolveAsync(configuration.GetConnectionString("Workspace"),
                configuration["Workspace:Database:SecretArn"], configuration["Workspace:Database:Host"],
                configuration["Workspace:Database:MaximumPoolSize"], CancellationToken.None).GetAwaiter().GetResult();
            return NpgsqlDataSource.Create(database);
        });
        services.AddSingleton<Db>();
        services.AddSingleton<GraphQueries>();
        services.AddSingleton<ContributionStore>();
        services.AddSingleton<ImpactBlockCache>();
        services.AddSingleton<IImpactBlockLeaseProvider>(provider => provider.GetRequiredService<ImpactBlockCache>());
        services.AddSingleton<ImpactSnapshotReader>();
        services.AddSingleton<AssessmentStore>(provider => new AssessmentStore(provider.GetRequiredService<Db>()));
        services.AddSingleton<ArrangementStore>(provider => new ArrangementStore(provider.GetRequiredService<Db>()));
        services.AddSingleton<IEmbeddingProvider>(provider =>
        {
            var config = provider.GetRequiredService<IConfiguration>().GetSection("Workspace:Embeddings");
            return EmbeddingAdapters.Create(config["Provider"], config["Endpoint"], config["Region"]);
        });
        services.AddSingleton<SearchStore>(provider =>
        {
            var settings = provider.GetRequiredService<IConfiguration>();
            return new SearchStore(provider.GetRequiredService<Db>(), provider.GetRequiredService<IEmbeddingProvider>(),
                settings.GetValue("Workspace:Embeddings:MinimumSimilarity", 0.35));
        });
    }

    internal static void Configure(IApplicationBuilder app)
    {
        app.UseExceptionHandler(exceptionApp => exceptionApp.Run(ProblemResponses.WriteAsync));
        app.UseRefusalResponses();
        app.UseWorkspaceDocsUi();
        app.UseRouting();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MeasureImpact();
        app.UseEndpoints(endpoints =>
        {
            endpoints.MapGet("/health", async (Db db, HttpContext context, CancellationToken token) =>
            {
                await using var connection = await db.OpenAsync(token);
                WorkspaceLinks.Append(context, WorkspaceLinks.Health);
                return TypedResults.Ok(new HealthStatus("ready"));
            }).AllowAnonymous().WithSummary("Report readiness").WithTags("Health");
            endpoints.MapWorkspaceRoutes();
            endpoints.MapImpactRoutes();
            endpoints.MapAssessmentRoutes();
            endpoints.MapSuccessorRoute();
            endpoints.MapArrangementRoutes();
            endpoints.MapOpenApi("/api/openapi/{documentName}.json").AllowAnonymous();
        });
    }
}

/// <summary>The health check's body: <c>{"status":"ready"}</c>.</summary>
public sealed record HealthStatus(string Status);
